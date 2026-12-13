using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using QRCoder;

namespace NnycHost;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is [PrivacyCursor.RecoveryArgument]) return PrivacyCursor.RecoverOnParentExit();

        if (args.Length == 3 && args[0] == "--export-qr" &&
            IPAddress.TryParse(args[1], out IPAddress? address))
        {
            File.WriteAllBytes(args[2], HostCode.Render(address));
            return 0;
        }

        if (args is ["--setup-service", var sid, var firewall])
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            if (!SetupInstall.BundlePresent || identity.User?.Value != sid ||
                firewall != "no-firewall" && !Path.IsPathFullyQualified(firewall))
                return 5;
            string? helper = firewall == "no-firewall" ? null : firewall;
            try { return SetupInstall.RunMsiAsync(helper).GetAwaiter().GetResult(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
                or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException
                or System.Runtime.InteropServices.COMException or OperationCanceledException)
            {
                return 1603;
            }
        }

        if (args is ["--repair-firewall", var account, var mode, var local, var peers])
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            string? helper = Environment.ProcessPath;
            if (identity.User?.Value != account || helper == null || mode is not ("private-lan" or "peers" or "easytier")) return 5;
            try
            {
                if (mode == "private-lan") FirewallAccess.ApplyPrivateLan(helper);
                else if (!IPAddress.TryParse(local, out IPAddress? localAddress)) return 87;
                else if (mode == "easytier") FirewallAccess.ApplyEasyTier(helper, localAddress);
                else FirewallAccess.ApplyPeers(helper, localAddress, peers);
                return 0;
            }
            catch (ArgumentException) { return 87; }
            catch (Exception error) when (error is System.Runtime.InteropServices.COMException or
                IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
            { return error.HResult; }
        }

        if (args is ["--setup-easytier", var easytierUser, var easytierFolder])
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            if (!EasyTierSetup.BundlePresent || identity.User?.Value != easytierUser) return 5;
            try { return EasyTierSetup.InstallAsync(easytierFolder).GetAwaiter().GetResult(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
                or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException)
            { return 1603; }
        }

        if (args is ["--prepare-easytier-core", var easytierCoreRoot])
        {
            if (!Path.IsPathFullyQualified(easytierCoreRoot) || easytierCoreRoot.Contains('"')) return 87;
            try { EasyTierCoreBundle.Prepare(easytierCoreRoot); return 0; }
            catch (ArgumentException) { return 87; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
                or System.Security.Cryptography.CryptographicException or System.ComponentModel.Win32Exception)
            { return 1603; }
        }

        if (args is ["--verify-easytier-bundle"])
            return EasyTierSetup.BundlePresent && EasyTierSetup.VerifyBundle() ? 0 : 3;
        if (args is ["--verify-easytier-core-bundle"])
            return EasyTierCoreBundle.VerifyBundle() ? 0 : 3;
        if (args is ["--verify-campus-bundle"])
            return FirewallAccess.ReadCampusPreset() != null && StarterScreensaverCount() == 2 ? 0 : 3;
        if (args is ["--verify-bundle"])
            return SetupInstall.VerifyBundle() && DesktopEngine.VerifyBundle() && EasyTierSetup.VerifyBundle() ? 0 : 3;
        if (args is ["--check-existing-service"]) return SetupInstall.ServicePresent ? 0 : 3;
        if (args is ["--host"] or ["--host", "--existing-login"])
        {
            ApplicationConfiguration.Initialize();
            return DesktopWindowLifetime.Run("host", () => new HostWindow(existingLogin: args.Length == 2));
        }

        bool isSetup = SetupInstall.BundlePresent && (args is ["--install"] || (args.Length == 0 &&
            !string.Equals(Path.GetFileName(Environment.ProcessPath), "nnyc-host.exe", StringComparison.OrdinalIgnoreCase)));
        if (args.Length != 0 && !isSetup) return 2;

        ApplicationConfiguration.Initialize();
        return isSetup ? DesktopWindowLifetime.Run("setup", () => new SetupWindow())
            : DesktopWindowLifetime.Run("app", () => new RoleWindow());
    }

    private static int StarterScreensaverCount() => typeof(PrivacyScreensavers).Assembly.GetManifestResourceNames()
        .Count(name => name.StartsWith(PrivacyScreensavers.StarterPrefix, StringComparison.Ordinal));
}

internal static partial class HostCode
{
    private const string Ipv4Octet = @"(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])";
    private const string DnsLabel = @"[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?";

    [GeneratedRegex(@"\Apin=[0-9]{4}&request=[a-f0-9]{24}&cert=[a-f0-9]{64}&expires=[1-9][0-9]{9}\z")]
    private static partial Regex PairingFields();

    [GeneratedRegex(@"\A[A-Za-z0-9-]{1,50}\z")]
    private static partial Regex EasyTierNetwork();

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{42}[AEIMQUYcgkosw048]\z")]
    private static partial Regex EasyTierCredential();

    [GeneratedRegex(@"\A(?:tcp|udp)://(?:(?:" + Ipv4Octet + @"\.){3}" + Ipv4Octet +
        @"|(?:" + DnsLabel + @"\.)*[A-Za-z](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.?|\[[0-9A-Fa-f:.]+\]):[1-9][0-9]{0,4}\z")]
    private static partial Regex EasyTierPeer();

    internal static string Format(IPAddress address) =>
        $"nnyc://{(address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString())}:47989/v1";

    internal static string Pairing(IPAddress address, string pin, string request, string fingerprint, long expiry,
        IPAddress? backup = null)
    {
        string fields = FormattableString.Invariant($"pin={pin}&request={request}&cert={fingerprint}&expires={expiry}");
        return backup == null ? $"{Format(address)[..^2]}v2?{fields}"
            : $"{Format(address)[..^2]}v3?{fields}&backup={backup}:47989";
    }

    internal static string PairingWithEasyTier(IPAddress address, string pin, string request, string fingerprint,
        long expiry, string network, IPAddress client, string credential, string peer, string? relay = null, IPAddress? direct = null)
    {
        if (!VirtualHost(address) || !VirtualHost(client) || client.Equals(address) || !SameSubnet(address, client))
            throw new ArgumentException("EasyTier hosts must be usable, distinct addresses on one private /24.", nameof(client));
        if (!EasyTierNetwork().IsMatch(network))
            throw new ArgumentException("The EasyTier network is not a 1-50 character letters, digits or hyphen label.", nameof(network));
        if (!EasyTierCredential().IsMatch(credential))
            throw new ArgumentException("The EasyTier credential is not a 43 character base64url value.", nameof(credential));
        if (!ValidPeer(peer) || relay != null && !ValidPeer(relay))
            throw new ArgumentException("The EasyTier peer is not a tcp:// or udp:// host:port.", nameof(peer));
        string fields = FormattableString.Invariant($"pin={pin}&request={request}&cert={fingerprint}&expires={expiry}");
        if (!PairingFields().IsMatch(fields))
            throw new ArgumentException("Malformed PIN, request, certificate fingerprint or expiry.");
        string code = $"{Format(address)[..^2]}v4?{fields}&network={network}&client={client}&credential={credential}&peer={peer}";
        if (relay != null) code += $"&relay={relay}";
        if (direct?.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = direct.GetAddressBytes();
            if (bytes[0] is 0 or 127 or >= 224 || bytes[0] == 169 && bytes[1] == 254)
                throw new ArgumentException("Unusable direct address.", nameof(direct));
            string combined = code.Replace("/v4?", "/v5?", StringComparison.Ordinal) + $"&direct={direct}";
            if (combined.Length <= 512) code = combined;
        }
        if (code.Length > 512) throw new ArgumentException("The invitation exceeds the pairing QR payload.", nameof(peer));
        return code;
    }

    private static bool VirtualHost(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] bytes = address.GetAddressBytes();
        bool privateAddress = bytes[0] == 10 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
            bytes[0] == 192 && bytes[1] == 168;
        return privateAddress && bytes[3] is not (0 or 255);
    }

    private static bool SameSubnet(IPAddress left, IPAddress right)
    {
        byte[] a = left.GetAddressBytes(), b = right.GetAddressBytes();
        return a[0] == b[0] && a[1] == b[1] && a[2] == b[2];
    }

    internal static bool ValidPeer(string value) =>
        EasyTierPeer().IsMatch(value) && Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) &&
        uri.Host.Length != 0 && uri.Port is >= 1 and <= 65535;

    internal static byte[] Render(IPAddress address) => Render(Format(address));

    internal static byte[] Render(string content, int modulePixels = 9)
    {
        using var data = QRCodeGenerator.GenerateQrCode(content, QRCodeGenerator.ECCLevel.M);
        using var qr = new PngByteQRCode(data);
        return qr.GetGraphic(modulePixels);
    }
}
