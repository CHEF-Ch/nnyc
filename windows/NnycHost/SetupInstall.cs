using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;

namespace NnycHost;

internal static class SetupInstall
{
    internal const string Payload = "Nnyc.Sunshine.Windows.x64.msi";
    internal const string PayloadSha256 = "1D7FED8BEECD5889DC7FF14CF9F42D6D38F37C3066C13C6C2A5F4E91847E0CCF";
    private static string PendingSetup => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "nnyc", "sunshine-setup-pending");

    internal static bool BundlePresent => typeof(SetupInstall).Assembly.GetManifestResourceInfo(Payload) != null;
    internal static bool VerifyBundle()
    {
        using var payload = typeof(SetupInstall).Assembly.GetManifestResourceStream(Payload);
        return payload != null && string.Equals(Convert.ToHexString(SHA256.HashData(payload)), PayloadSha256, StringComparison.Ordinal);
    }

    internal static bool ServicePresent
    {
        get
        {
            using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SunshineService");
            return service?.GetValue("ImagePath") is string;
        }
    }

    internal static async Task<int> RunMsiAsync(bool allowPrivateLan)
    {
        // Only a setup that created a pending marker may prepare a certificate for an existing service.
        bool present = ServicePresent;
        if (present && !NeedsCertificateExport()) return 0;
        if (!present && Process.GetProcessesByName("sunshine") is { Length: > 0 })
            throw new InvalidOperationException(HostText.Get("StandaloneSunshineFound"));

        using var user = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
            throw new UnauthorizedAccessException(HostText.Get("SunshineAdminRequired"));
        if (present)
        {
            await ExportPublicCertificateAsync();
            return 0;
        }

        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        foreach (var principal in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
        {
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(principal, null),
                FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
        }
        var scratch = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "nnyc-install-" + Guid.NewGuid().ToString("N")));
        scratch.Create(security);
        string msi = Path.Combine(scratch.FullName, "Sunshine.msi");
        try
        {
            using (var contents = typeof(SetupInstall).Assembly.GetManifestResourceStream(Payload)
                ?? throw new FileNotFoundException(HostText.Get("SunshinePayloadMissing")))
            using (var output = new FileStream(msi, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                contents.CopyTo(output);

            using (var input = File.OpenRead(msi))
            {
                if (!string.Equals(Convert.ToHexString(SHA256.HashData(input)), PayloadSha256, StringComparison.Ordinal))
                    throw new CryptographicException(HostText.Get("SunshinePayloadChecksumFailed"));
            }

            var run = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true
            };
            foreach (string arg in new[] { "/i", msi, "/qn", "/norestart", "REMOVE=CM_C_firewall" })
                run.ArgumentList.Add(arg);
            using var installer = Process.Start(run) ?? throw new IOException(HostText.Get("MsiStartFailed"));
            await installer.WaitForExitAsync();
            if (installer.ExitCode is not (0 or 3010)) return installer.ExitCode;
            if (!ServicePresent) throw new IOException(HostText.Get("SunshineAfterInstallMissing"));

            Directory.CreateDirectory(Path.GetDirectoryName(PendingSetup)!);
            File.WriteAllText(PendingSetup, "pending");
            if (installer.ExitCode == 0)
                await ExportPublicCertificateAsync();

            if (allowPrivateLan)
                AddPrivateLanRules();
            return installer.ExitCode;
        }
        finally
        {
            File.Delete(msi);
            scratch.Delete();
        }
    }

    private static async Task ExportPublicCertificateAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (true)
        {
            try
            {
                using var cert = SunshinePairingApi.ReadCertificate(false);
                File.WriteAllText(SunshinePairingApi.UserCertificatePath, cert.ExportCertificatePem());
                return;
            }
            catch (IOException) when (!timeout.IsCancellationRequested)
            {
                await Task.Delay(500, timeout.Token);
            }
        }
    }

    private static void AddPrivateLanRules()
    {
        string application = SunshinePairingApi.GetServiceApplicationPath();
        var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2", throwOnError: true)!;
        var ruleType = Type.GetTypeFromProgID("HNetCfg.FWRule", throwOnError: true)!;
        dynamic policy = Activator.CreateInstance(policyType)!;
        foreach (var spec in new[] { (Name: "TCP", Protocol: 6, Ports: "47984,47989,48010"),
                                      (Name: "UDP", Protocol: 17, Ports: "47998,47999,48000") })
        {
            string name = "nnyc Sunshine Private LAN " + spec.Name;
            try { policy.Rules.Item(name); continue; }
            catch (System.Runtime.InteropServices.COMException e) when ((uint)e.ErrorCode == 0x80070002) { }
            dynamic rule = Activator.CreateInstance(ruleType)!;
            rule.Name = name;
            rule.Description = "nnyc installer: Sunshine streaming on private local subnets.";
            rule.ApplicationName = application;
            rule.Protocol = spec.Protocol;
            rule.LocalPorts = spec.Ports;
            rule.RemoteAddresses = "LocalSubnet";
            rule.Direction = 1; // inbound
            rule.Action = 1; // allow
            rule.Profiles = 2; // private
            rule.Enabled = true;
            policy.Rules.Add(rule);
        }
    }

    internal static async Task<bool> FinishFirstLoginAsync()
    {
        if (!File.Exists(PendingSetup)) return false;

        string fingerprint = await Task.Run(SunshinePairingApi.GetFingerprint);
        var store = new SunshineLoginStore();
        var existing = await Task.Run(() => store.Read(fingerprint));
        if (existing != null)
        {
            using var previous = new SunshinePairingApi(existing, fingerprint);
            try
            {
                await previous.ReadPendingAsync(CancellationToken.None);
                File.Delete(PendingSetup);
                return true;
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Unauthorized ||
                e.StatusCode is not null && (int)e.StatusCode >= 300 && (int)e.StatusCode < 400) { }
        }

        using var client = SunshinePairingApi.CreateLocalClient(fingerprint);
        using var status = await client.GetAsync("api/pin");
        if ((int)status.StatusCode < 300 || (int)status.StatusCode >= 400 ||
            status.Headers.Location?.OriginalString != "/welcome")
            throw new InvalidOperationException(HostText.Get("ExistingSunshineLoginPreserved"));

        var credentials = existing ?? new NetworkCredential("nnyc", Convert.ToHexString(RandomNumberGenerator.GetBytes(24)));
        // Save before the request so the same account can recover from a lost response.
        store.Save(fingerprint, credentials);
        using var response = await client.PostAsJsonAsync("api/password", new
        {
            currentUsername = "", currentPassword = "", newUsername = credentials.UserName,
            newPassword = credentials.Password, confirmNewPassword = credentials.Password
        });
        response.EnsureSuccessStatusCode();
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if (!result.RootElement.TryGetProperty("status", out var saved) || saved.ValueKind != JsonValueKind.True)
            throw new IOException(HostText.Get("SunshineBootstrapFailed"));

        using var verified = new SunshinePairingApi(credentials, fingerprint);
        await verified.ReadPendingAsync(CancellationToken.None);
        File.Delete(PendingSetup);
        return true;
    }

    private static bool NeedsCertificateExport() =>
        File.Exists(PendingSetup) && !File.Exists(SunshinePairingApi.UserCertificatePath);

    internal const int ElevationCancelled = 1223;
    internal const int MsiCancelled = 1602;

    internal static async Task<int> EnsureServiceAsync(bool allowPrivateLan, Action? requestElevation = null)
    {
        if (ServicePresent && !NeedsCertificateExport()) return 0;
        using var user = WindowsIdentity.GetCurrent();
        var run = new ProcessStartInfo(Environment.ProcessPath ?? throw new IOException(HostText.Get("InstallerMissing")))
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
        };
        run.ArgumentList.Add("--setup-service");
        run.ArgumentList.Add(user.User?.Value ?? throw new IOException(HostText.Get("WindowsUserUnknown")));
        run.ArgumentList.Add(allowPrivateLan ? "private-lan" : "no-firewall");
        requestElevation?.Invoke();
        try
        {
            using var installer = Process.Start(run) ?? throw new IOException(HostText.Get("SunshineInstallStartFailed"));
            await installer.WaitForExitAsync();
            return installer.ExitCode;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ElevationCancelled)
        {
            return ElevationCancelled;
        }
    }

    internal static string SuggestedFolder()
    {
        string fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "nnyc");
        try {
            string menu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            foreach (string name in new[] { "nnyc.lnk", "nnyc 主机.lnk" }) {
                string path = Path.Combine(menu, name);
                if (!File.Exists(path)) continue;
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
                string target = shell.CreateShortcut(path).TargetPath;
                if (Path.IsPathFullyQualified(target) && File.Exists(target)
                        && string.Equals(Path.GetFileName(target), "nnyc-host.exe", StringComparison.OrdinalIgnoreCase))
                    return Path.GetDirectoryName(target)!;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { }
        return fallback;
    }

    internal static string ResolveInstallFolder(string folder)
    {
        if (!Path.IsPathFullyQualified(folder)) throw new IOException(HostText.Get("AbsoluteInstallPathRequired"));
        string root = Path.GetFullPath(folder);
        if (new DriveInfo(Path.GetPathRoot(root)!).DriveType != DriveType.Fixed)
            throw new IOException(HostText.Get("FixedInstallDriveRequired"));
        return root;
    }

    private static string InstallHelper(string folder)
    {
        string root = ResolveInstallFolder(folder);
        Directory.CreateDirectory(root);
        string source = Environment.ProcessPath ?? throw new IOException(HostText.Get("InstallerMissing"));
        string destination = Path.Combine(root, "nnyc-host.exe");
        if (!string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
        {
            string staged = Path.Combine(root, "nnyc-host-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.Copy(source, staged);
                File.Move(staged, destination, true);
            }
            finally { File.Delete(staged); }
        }

        string menu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
        dynamic shortcut = shell.CreateShortcut(Path.Combine(menu, "nnyc.lnk"));
        shortcut.TargetPath = destination;
        shortcut.WorkingDirectory = root;
        shortcut.Save();
        return destination;
    }

    internal static Task<string> InstallHelperAsync(string folder) =>
        Task.Run(() => InstallHelper(folder));
}
