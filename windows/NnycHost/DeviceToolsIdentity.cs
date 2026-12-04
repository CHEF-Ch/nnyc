using Microsoft.Win32;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace NnycHost;

internal static class DeviceToolsIdentity
{
    private const string Subject = "CN=nnyc Device Tools";

    internal static X509Certificate2 LoadHostCertificate()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        X509Certificate2? match = null;
        foreach (X509Certificate2 item in store.Certificates)
        {
            if (match == null && item.Subject == Subject && item.HasPrivateKey && item.NotAfter > DateTime.Now)
                match = item;
            else
                item.Dispose();
        }
        if (match != null) return match;

        using RSA rsa = RSA.Create(2048);
        var request = new CertificateRequest(Subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var issued = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(10));
        byte[] pfx = issued.Export(X509ContentType.Pfx);
        try
        {
            using var persisted = new X509Certificate2(pfx, (string?)null,
                X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.PersistKeySet);
            store.Add(persisted);
            return new X509Certificate2(persisted);
        }
        finally { CryptographicOperations.ZeroMemory(pfx); }
    }

    internal static string SunshineStatePath()
    {
        using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SunshineService");
        string? command = service?.GetValue("ImagePath") as string;
        if (command != null)
        {
            int end = command.IndexOf("sunshinesvc.exe", StringComparison.OrdinalIgnoreCase);
            if (end >= 0)
            {
                string program = command[..(end + "sunshinesvc.exe".Length)].TrimStart('"');
                string? install = Path.GetDirectoryName(Path.GetDirectoryName(program));
                if (install != null) return Path.Combine(install, "config", "sunshine_state.json");
            }
        }
        throw new InvalidOperationException(HostText.Get("SunshineServiceNotInstalled"));
    }

    internal static bool IsPairedClient(string path, X509Certificate peer)
    {
        try
        {
            using var state = JsonDocument.Parse(File.ReadAllText(path));
            if (!state.RootElement.TryGetProperty("root", out var root) ||
                !root.TryGetProperty("named_devices", out var devices) || devices.ValueKind != JsonValueKind.Array)
                return false;

            byte[] fingerprint = peer.GetCertHash(HashAlgorithmName.SHA256);
            bool matched = false;
            foreach (var device in devices.EnumerateArray())
            {
                if (!device.TryGetProperty("cert", out var pem) || pem.ValueKind != JsonValueKind.String) continue;
                using var paired = X509Certificate2.CreateFromPem(pem.GetString());
                if (!fingerprint.AsSpan().SequenceEqual(paired.GetCertHash(HashAlgorithmName.SHA256))) continue;
                if (matched || (device.TryGetProperty("enabled", out var enabled) &&
                    enabled.ValueKind != JsonValueKind.True &&
                    !(enabled.ValueKind == JsonValueKind.String &&
                      (enabled.GetString() == "1" || bool.TryParse(enabled.GetString(), out bool value) && value))))
                    return false;
                matched = true;
            }
            return matched;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or CryptographicException)
        {
            return false;
        }
    }
}
