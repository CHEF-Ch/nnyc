using System.Net;
using System.Net.NetworkInformation;
using NnycHost;

if (args.SequenceEqual(new[] { "--list" }))
{
    foreach (var option in HostAddresses.Read())
        Console.WriteLine(option);
    return;
}

static void Check(bool pass, string scenario)
{
    if (!pass) throw new InvalidOperationException(scenario);
    Console.WriteLine($"PASS {scenario}");
}

var lan = new AddressOption("wired", "LAN", IPAddress.Parse("192.0.2.5"), true, true, true, true);
var wifi = lan with { InterfaceId = "wifi", Name = "Wi-Fi", Address = IPAddress.Parse("198.51.100.15"), Wired = false, PreferredSource = false };
var ipv6 = lan with { Address = IPAddress.Parse("2001:db8::4") };
var vpn = lan with { InterfaceId = "vpn", Name = "VPN", Address = IPAddress.Parse("100.64.0.7"), PhysicalLan = false };
var hostOnly = vpn with { InterfaceId = "host-only", HasGateway = false, PreferredSource = false };
var ordered = HostAddresses.Order([hostOnly, ipv6, vpn, wifi, lan]);
Check(ordered[0] == lan && ordered.Contains(ipv6) && ordered.Contains(vpn), "dual-stack LAN with VPN and VM");
Check(HostAddresses.Order([wifi with { PreferredSource = true }, lan with { PreferredSource = false }])[0].Name == wifi.Name, "Windows prefers Wi-Fi with lower routing cost");
Check(HostAddresses.Order([vpn, ipv6])[0] == ipv6, "IPv6-only physical LAN");
Check(HostAddresses.Order([hostOnly, vpn])[0] == vpn, "overlay-only machine");
Check(HostAddresses.Order([vpn, wifi with { PhysicalLan = false }])[0] == vpn, "route fallback without hardware hints");
Check(HostAddresses.SelectedIndex(ordered, ipv6) == Array.IndexOf(ordered, ipv6), "keep chosen IPv6 on refresh");
Check(HostAddresses.SelectedIndex([wifi], ipv6) == 0 && HostAddresses.SelectedIndex([], ipv6) == -1, "selected network disappears");
foreach (string invalid in new[] { "0.0.0.0", "127.0.0.1", "169.254.2.3", "224.0.0.1", "255.255.255.255", "fe80::4", "ff02::1", "::", "::1" })
    Check(!HostAddresses.IsUsable(IPAddress.Parse(invalid), DuplicateAddressDetectionState.Preferred), $"exclude {invalid}");
Check(!HostAddresses.IsUsable(lan.Address, DuplicateAddressDetectionState.Tentative), "exclude tentative address");
Check(HostAddresses.IsUsable(ipv6.Address, DuplicateAddressDetectionState.Preferred), "offer usable IPv6");

string temporaryTarget = "nnyc/tests/" + Guid.NewGuid().ToString("N");
string fingerprint = new string('a', 64);
var loginStore = new SunshineLoginStore(temporaryTarget);
try
{
    Check(loginStore.Read(fingerprint) == null, "no inferred login for a new user target");
    loginStore.Save(fingerprint, new NetworkCredential("nnyc-test", "fixture-凭据-001"));
    var saved = new SunshineLoginStore(temporaryTarget).Read(fingerprint);
    Check(saved?.UserName == "nnyc-test" && saved.Password == "fixture-凭据-001",
        "credential manager preserves credentials across store instances");
    Check(loginStore.Read(new string('b', 64)) == null, "a different Sunshine certificate cannot reuse the stored login");
    Check(loginStore.Forget() && loginStore.Read(fingerprint) == null && !loginStore.Forget(),
        "forget login deletes only the specified Windows credential");
}
finally
{
    loginStore.Forget();
}
