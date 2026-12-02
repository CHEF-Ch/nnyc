using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security;
using Microsoft.Win32;

namespace NnycHost;

internal sealed record AddressOption(string InterfaceId, string Name, IPAddress Address,
    bool PhysicalLan, bool HasGateway, bool PreferredSource, bool Wired)
{
    public override string ToString() => $"{Name}  ·  {Address}";
}

internal static class HostAddresses
{
    internal static AddressOption[] Read()
    {
        var candidates = new List<AddressOption>();
        var hardware = ReadPhysicalAdapters();
        var preferredV4 = GetPreferredSource(IPAddress.Parse("192.0.2.1"));
        var preferredV6 = GetPreferredSource(IPAddress.Parse("2001:db8::1"));

        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up ||
                adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;

            try
            {
                var properties = adapter.GetIPProperties();
                var gateways = properties.GatewayAddresses.Select(g => g.Address)
                    .Where(ip => !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.IPv6Any))
                    .Select(ip => ip.AddressFamily).ToHashSet();
                bool wired = adapter.NetworkInterfaceType is NetworkInterfaceType.Ethernet or
                    NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetFx or
                    NetworkInterfaceType.FastEthernetT;
                bool physicalLan = (wired || adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                    && hardware.Contains(adapter.Id);
                foreach (var unicast in properties.UnicastAddresses)
                {
                    var ip = unicast.Address;
                    if (!IsUsable(ip, unicast.DuplicateAddressDetectionState)) continue;
                    candidates.Add(new AddressOption(adapter.Id, adapter.Name, ip, physicalLan,
                        gateways.Contains(ip.AddressFamily), ip.Equals(preferredV4) || ip.Equals(preferredV6), wired));
                }
            }
            catch (NetworkInformationException)
            {
                // An adapter may disappear between enumeration and reading its properties.
            }
        }

        return Order(candidates);
    }

    internal static AddressOption[] Order(IEnumerable<AddressOption> candidates) => candidates
        .OrderBy(option => !(option.PhysicalLan && option.HasGateway))
        .ThenBy(option => !option.PhysicalLan && !option.PreferredSource)
        .ThenBy(option => option.Address.AddressFamily != AddressFamily.InterNetwork)
        .ThenBy(option => !option.PreferredSource)
        .ThenBy(option => !option.HasGateway)
        .ThenBy(option => !option.Wired)
        .ThenBy(option => option.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(option => option.Address.ToString(), StringComparer.Ordinal)
        .ToArray();

    internal static int SelectedIndex(AddressOption[] options, AddressOption? manual)
    {
        if (manual != null)
        {
            int index = Array.FindIndex(options, item => item.InterfaceId == manual.InterfaceId &&
                item.Address.Equals(manual.Address));
            if (index >= 0) return index;
        }
        return options.Length == 0 ? -1 : 0;
    }

    internal static bool IsUsable(IPAddress ip, DuplicateAddressDetectionState state)
    {
        if (state != DuplicateAddressDetectionState.Preferred || IPAddress.IsLoopback(ip))
            return false;

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            return bytes[0] != 0 && bytes[0] < 224 && !(bytes[0] == 169 && bytes[1] == 254);
        }
        return ip.AddressFamily == AddressFamily.InterNetworkV6 && !ip.Equals(IPAddress.IPv6Any) &&
            !ip.IsIPv6LinkLocal && !ip.IsIPv6Multicast && !ip.IsIPv6Teredo && !ip.IsIPv4MappedToIPv6;
    }

    private static IPAddress? GetPreferredSource(IPAddress destination)
    {
        // Ask the local routing stack for its source address. No datagram is sent.
        try
        {
            using var socket = new Socket(destination.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(new IPEndPoint(destination, 9));
            return (socket.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    private static HashSet<string> ReadPhysicalAdapters()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Windows network class installers set NCF_PHYSICAL (0x4) for hardware adapters.
        const string networkClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(networkClass);
            if (root == null) return ids;
            foreach (var name in root.GetSubKeyNames())
            {
                if (!int.TryParse(name, out _)) continue;
                using var key = root.OpenSubKey(name);
                if (key?.GetValue("Characteristics") is int flags && (flags & 0x4) != 0 &&
                    key.GetValue("NetCfgInstanceId") is string id)
                    ids.Add(id);
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or SecurityException)
        {
            // The OS-selected source and gateway information remain available without the hardware hint.
        }
        return ids;
    }
}
