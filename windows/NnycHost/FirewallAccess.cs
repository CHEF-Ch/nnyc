using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Principal;

namespace NnycHost;

internal static class FirewallAccess
{
    private const string Group = "nnyc managed access";
    private const string CampusPreset = "Nnyc.Campus.FirewallPreset.txt";
    private const int Private = 2, AllProfiles = 7;

    internal static string? ReadCampusPreset()
    {
        using var stream = typeof(FirewallAccess).Assembly.GetManifestResourceStream(CampusPreset);
        if (stream == null) return null;
        using var reader = new StreamReader(stream);
        try { return NormalizePeers(reader.ReadToEnd(), AddressFamily.InterNetwork); }
        catch (ArgumentException) { return null; }
    }

    internal static string MergeCampusPeers(string edited, string preset)
    {
        string existing = string.IsNullOrWhiteSpace(edited) ? "" : NormalizePeers(edited, AddressFamily.InterNetwork);
        var sources = existing.Split(',', StringSplitOptions.RemoveEmptyEntries).Concat(preset.Split(',')).Distinct();
        return NormalizePeers(string.Join(',', sources), AddressFamily.InterNetwork);
    }

    internal static string NormalizePeers(string input, AddressFamily? family = null)
    {
        var addresses = new List<string>();
        foreach (string item in input.Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = item.Split('/');
            if (parts.Length > 2 || !IPAddress.TryParse(parts[0], out IPAddress? address) ||
                address.IsIPv4MappedToIPv6 || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ||
                address.Equals(IPAddress.Broadcast) || address.IsIPv6Multicast ||
                address.AddressFamily == AddressFamily.InterNetwork && (address.GetAddressBytes()[0] >= 224 || parts[0].Count(c => c == '.') != 3))
                throw new ArgumentException(HostText.Get("FirewallInvalidPeers"));
            if (family != null && address.AddressFamily != family) throw new ArgumentException(HostText.Get("FirewallAddressFamily"));
            int maximum = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            int prefix = parts.Length == 1 ? maximum : ReadPrefix(parts[1], maximum);
            if (prefix < 1 || prefix > maximum) throw new ArgumentException(HostText.Get("FirewallInvalidPeers"));
            byte[] bytes = address.GetAddressBytes();
            for (int index = prefix / 8; index < bytes.Length; index++)
                bytes[index] &= index == prefix / 8 ? (byte)(0xFF << (8 - prefix % 8)) : (byte)0;
            string network = new IPAddress(bytes).ToString();
            addresses.Add(prefix == maximum ? network : $"{network}/{prefix.ToString(CultureInfo.InvariantCulture)}");
        }
        if (addresses.Count == 0 || addresses.Count > 64) throw new ArgumentException(HostText.Get("FirewallInvalidPeers"));
        return string.Join(',', addresses.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private static int ReadPrefix(string value, int maximum)
    {
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int prefix)) return prefix;
        // Windows reports IPv4 firewall ranges with a dotted-decimal mask.
        if (maximum != 32 || value.Count(c => c == '.') != 3 || !IPAddress.TryParse(value, out IPAddress? mask)) return -1;
        uint bits = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(mask.GetAddressBytes());
        prefix = BitOperations.LeadingZeroCount(~bits);
        return prefix != 0 && bits == (uint.MaxValue << (32 - prefix)) ? prefix : -1;
    }

    private static string AddressText(IPAddress address) => new IPAddress(address.GetAddressBytes()).ToString();

    internal static void ApplyPrivateLan(string helperPath) => Apply(helperPath, "Private LAN", Private, "*", "LocalSubnet");

    internal static void ApplyPeers(string helperPath, IPAddress local, string remote)
    {
        string address = AddressText(local);
        if (!HostAddresses.Read().Any(option => AddressText(option.Address) == address))
            throw new ArgumentException(HostText.Get("FirewallAddressUnavailable"));
        Apply(helperPath, $"Peers {address}", AllProfiles, address, NormalizePeers(remote, local.AddressFamily));
    }

    internal static void ApplyEasyTier(string helperPath, IPAddress local)
    {
        EasyTierRoute? route = EasyTierRoute.Find(local);
        if (route == null || !route.Address.Equals(local))
            throw new ArgumentException(HostText.Get("EasyTierScopeUnavailable"));
        Apply(helperPath, $"EasyTier {AddressText(local)}", AllProfiles,
            AddressText(local), route.Subnet, route.InterfaceName);
    }

    internal static bool IsEasyTierAllowed(EasyTierRoute route)
    {
        try
        {
            dynamic policy = FirewallPolicy();
            foreach (string suffix in new[] { "Sunshine TCP", "Sunshine UDP" })
            {
                object? raw = FindRule(policy, $"nnyc EasyTier {AddressText(route.Address)} {suffix}");
                if (raw == null) return false;
                dynamic rule = raw;
                var interfaces = rule.Interfaces as Array;
                if (!(bool)rule.Enabled || NormalizePeers((string)rule.LocalAddresses) != AddressText(route.Address) ||
                    NormalizePeers((string)rule.RemoteAddresses) != route.Subnet ||
                    interfaces == null || interfaces.Length != 1 ||
                    !Equals(interfaces.GetValue(interfaces.GetLowerBound(0)), route.InterfaceName))
                    return false;
            }
            return true;
        }
        catch (Exception error) when (error is ArgumentException or System.Runtime.InteropServices.COMException)
        { return false; }
    }

    internal static string ReadPeers(IPAddress local)
    {
        string name = $"nnyc Peers {AddressText(local)} Sunshine TCP";
        object? rule = FindRule(FirewallPolicy(), name);
        return rule is null ? "" : ((dynamic)rule).RemoteAddresses;
    }

    internal static Task<int> RepairEasyTierAsync(IPAddress address) =>
        RunRepairAsync("easytier", address.ToString(), "");

    internal static Task<int> RepairAsync(IPAddress? local = null, string remote = "") =>
        local == null ? RunRepairAsync("private-lan", "", "")
            : RunRepairAsync("peers", local.ToString(), NormalizePeers(remote, local.AddressFamily));

    private static async Task<int> RunRepairAsync(string mode, string address, string remote)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new IOException(HostText.Get("InstallerMissing")))
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
        };
        foreach (string item in new[] { "--repair-firewall", identity.User?.Value ?? "", mode, address, remote })
            start.ArgumentList.Add(item);
        try
        {
            using var worker = Process.Start(start) ?? throw new IOException(HostText.Get("FirewallRepairFailed"));
            await worker.WaitForExitAsync();
            return worker.ExitCode;
        }
        catch (Win32Exception error) when (error.NativeErrorCode == SetupInstall.ElevationCancelled)
        { return SetupInstall.ElevationCancelled; }
    }

    private static void Apply(string helperPath, string scope, int profiles, string local, string remote,
        string? interfaceName = null)
    {
        if (!Path.IsPathFullyQualified(helperPath)) throw new ArgumentException(HostText.Get("AbsoluteInstallPathRequired"));
        string sunshine = SunshinePairingApi.GetServiceApplicationPath();
        dynamic policy = FirewallPolicy();
        Type ruleType = Type.GetTypeFromProgID("HNetCfg.FWRule", throwOnError: true)!;
        foreach (var spec in new[] { (Name: "Sunshine TCP", Program: sunshine, Protocol: 6, Ports: "47984,47989,48010"),
                                     (Name: "Sunshine UDP", Program: sunshine, Protocol: 17, Ports: "47998,47999,48000"),
                                     (Name: "Device Tools", Program: helperPath, Protocol: 6, Ports: DeviceToolsServer.DefaultPort.ToString(CultureInfo.InvariantCulture)) })
        {
            if (interfaceName != null && spec.Name == "Device Tools") continue;
            string name = profiles == Private && spec.Name.StartsWith("Sunshine ", StringComparison.Ordinal)
                ? $"nnyc Sunshine Private LAN {spec.Name[9..]}" : $"nnyc {scope} {spec.Name}";
            object? previous = FindRule(policy, name);
            dynamic rule = previous ?? Activator.CreateInstance(ruleType)!;
            rule.Name = name;
            rule.Description = "nnyc installer or host firewall repair";
            rule.Grouping = Group;
            rule.RemoteAddresses = remote;
            rule.LocalAddresses = local;
            rule.Profiles = profiles;
            rule.ApplicationName = spec.Program;
            rule.Protocol = spec.Protocol;
            rule.LocalPorts = spec.Ports;
            if (interfaceName != null) rule.Interfaces = new object[] { interfaceName };
            rule.Direction = 1; // inbound
            rule.Action = 1; // allow
            rule.Enabled = true;
            if (previous is null) policy.Rules.Add(rule);
        }
    }

    private static dynamic FirewallPolicy() => Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", throwOnError: true)!)!;

    private static object? FindRule(dynamic policy, string name)
    {
        try { return policy.Rules.Item(name); }
        catch (Exception error) when ((uint)error.HResult == 0x80070002) { return null; }
    }
}
