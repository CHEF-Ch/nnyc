using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace NnycHost;

internal sealed partial record EasyTierRoute(string InterfaceName, IPAddress Address, string Subnet)
{
    [GeneratedRegex(@"^et_[0-9]+_[a-z0-9]{4}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DefaultAdapterName();

    internal static EasyTierRoute? Create(string name, string description, IPAddress address, int prefix)
    {
        bool recognized = description.Contains("EasyTier", StringComparison.OrdinalIgnoreCase) ||
            description.Contains("Wintun", StringComparison.OrdinalIgnoreCase) &&
            (name.Equals("EasyTier", StringComparison.OrdinalIgnoreCase) || DefaultAdapterName().IsMatch(name));
        if (!recognized || address.AddressFamily != AddressFamily.InterNetwork || prefix is < 16 or > 30) return null;

        byte[] bytes = address.GetAddressBytes();
        bool privateAddress = bytes[0] == 10 ||
            bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
            bytes[0] == 192 && bytes[1] == 168;
        if (!privateAddress) return null;
        string subnet = FirewallAccess.NormalizePeers(FormattableString.Invariant($"{address}/{prefix}"));
        return new EasyTierRoute(name, address, subnet);
    }

    internal static EasyTierRoute? Find(IPAddress? preferred = null)
    {
        var candidates = new List<EasyTierRoute>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up) continue;
            try
            {
                foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.DuplicateAddressDetectionState != DuplicateAddressDetectionState.Preferred) continue;
                    if (Create(adapter.Name, adapter.Description, unicast.Address, unicast.PrefixLength) is { } route)
                        candidates.Add(route);
                }
            }
            catch (NetworkInformationException) { }
        }

        if (preferred != null)
        {
            var matching = candidates.Where(route => route.Address.Equals(preferred)).ToArray();
            if (matching.Length == 1) return matching[0];
        }
        return candidates.Count == 1 ? candidates[0] : null;
    }
}
