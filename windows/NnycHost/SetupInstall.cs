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

internal enum FirstLoginOutcome
{
    NoPending,
    Ready,
    ExistingLogin
}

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

    internal static async Task<int> RunMsiAsync(string? privateLanHelper)
    {
        // An existing service may need its public certificate provisioned for this Windows user
        // even when no pending account marker exists.
        bool present = ServicePresent;
        if (present && !NeedsCertificateExport() && privateLanHelper == null) return 0;
        if (!present && Process.GetProcessesByName("sunshine") is { Length: > 0 })
            throw new InvalidOperationException(HostText.Get("StandaloneSunshineFound"));

        using var user = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
            throw new UnauthorizedAccessException(HostText.Get("SunshineAdminRequired"));
        if (present)
        {
            if (NeedsCertificateExport()) await ExportPublicCertificateAsync();
            if (privateLanHelper != null) FirewallAccess.ApplyPrivateLan(privateLanHelper);
            return 0;
        }

        int code = await RunBundledInstallerAsync(Payload, "Sunshine.msi", PayloadSha256, msi =>
        {
            var run = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true
            };
            foreach (string arg in new[] { "/i", msi, "/qn", "/norestart", "REMOVE=CM_C_firewall" })
                run.ArgumentList.Add(arg);
            return run;
        });
        if (code is not (0 or 3010)) return code;
        if (!ServicePresent) throw new IOException(HostText.Get("SunshineAfterInstallMissing"));

        Directory.CreateDirectory(Path.GetDirectoryName(PendingSetup)!);
        File.WriteAllText(PendingSetup, "pending");
        if (code == 0) await ExportPublicCertificateAsync();
        if (privateLanHelper != null) FirewallAccess.ApplyPrivateLan(privateLanHelper);
        return code;
    }

    internal static async Task<int> RunBundledInstallerAsync(
        string payload, string fileName, string sha256, Func<string, ProcessStartInfo> launch)
    {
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
        string installerPath = Path.Combine(scratch.FullName, fileName);
        try
        {
            using (var contents = typeof(SetupInstall).Assembly.GetManifestResourceStream(payload)
                ?? throw new FileNotFoundException(fileName))
            using (var output = new FileStream(installerPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                contents.CopyTo(output);

            using (var input = File.OpenRead(installerPath))
            {
                if (!string.Equals(Convert.ToHexString(SHA256.HashData(input)), sha256, StringComparison.Ordinal))
                    throw new CryptographicException(fileName);
            }

            using var installer = Process.Start(launch(installerPath)) ?? throw new IOException(HostText.Get("MsiStartFailed"));
            await installer.WaitForExitAsync();
            return installer.ExitCode;
        }
        finally
        {
            File.Delete(installerPath);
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
                ExportPublicCertificate();
                return;
            }
            catch (IOException) when (!timeout.IsCancellationRequested)
            {
                await Task.Delay(500, timeout.Token);
            }
        }
    }

    private static void ExportPublicCertificate()
    {
        using var cert = SunshinePairingApi.ReadCertificate(false);
        string destination = SunshinePairingApi.UserCertificatePath;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllText(destination, cert.ExportCertificatePem());
    }

    private static bool TryExportPublicCertificate()
    {
        try
        {
            ExportPublicCertificate();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return false;
        }
    }

    internal static bool IsWelcomeRedirect(Uri requestUri, int statusCode, Uri? location)
    {
        if (location == null || statusCode is not (301 or 302 or 303 or 307 or 308)) return false;
        Uri target;
        try { target = location.IsAbsoluteUri ? location : new Uri(requestUri, location); }
        catch (UriFormatException) { return false; }
        // Only the local management origin may point at the exact welcome path; redirects are never followed.
        return string.Equals(target.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && string.Equals(target.Scheme, requestUri.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(target.Host, requestUri.Host, StringComparison.OrdinalIgnoreCase)
            && target.Port == requestUri.Port
            && target.UserInfo.Length == 0
            && string.Equals(target.AbsolutePath.TrimEnd('/'), "/welcome", StringComparison.Ordinal);
    }

    internal static async Task<FirstLoginOutcome> FinishFirstLoginAsync()
    {
        if (!File.Exists(PendingSetup)) return FirstLoginOutcome.NoPending;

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
                return FirstLoginOutcome.Ready;
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Unauthorized ||
                e.StatusCode is not null && (int)e.StatusCode >= 300 && (int)e.StatusCode < 400) { }
        }

        using var client = SunshinePairingApi.CreateLocalClient(fingerprint);
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/pin");
        using var status = await client.SendAsync(request);
        if (status.StatusCode == HttpStatusCode.Unauthorized)
        {
            // Sunshine already has an account without our credentials: keeping it is a normal state.
            File.Delete(PendingSetup);
            return FirstLoginOutcome.ExistingLogin;
        }
        if (!IsWelcomeRedirect(status.RequestMessage?.RequestUri ?? client.BaseAddress!, (int)status.StatusCode, status.Headers.Location))
            throw new InvalidOperationException(HostText.Format("SunshinePinUnexpectedResponse", (int)status.StatusCode));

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
        return FirstLoginOutcome.Ready;
    }

    private static bool NeedsCertificateExport() => !File.Exists(SunshinePairingApi.UserCertificatePath);

    internal const int ElevationCancelled = 1223;
    internal const int MsiCancelled = 1602;

    internal static async Task<int> EnsureServiceAsync(string? privateLanHelper, Action? requestElevation = null)
    {
        if (ServicePresent && !NeedsCertificateExport() && privateLanHelper == null) return 0;
        // A directly readable service certificate needs no elevation just to give this user a copy.
        if (ServicePresent && privateLanHelper == null && await Task.Run(TryExportPublicCertificate)) return 0;
        using var user = WindowsIdentity.GetCurrent();
        var run = new ProcessStartInfo(Environment.ProcessPath ?? throw new IOException(HostText.Get("InstallerMissing")))
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
        };
        run.ArgumentList.Add("--setup-service");
        run.ArgumentList.Add(user.User?.Value ?? throw new IOException(HostText.Get("WindowsUserUnknown")));
        run.ArgumentList.Add(privateLanHelper ?? "no-firewall");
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
                PublishImage(staged, destination);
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

    // Windows may allow renaming a mapped executable even when it cannot replace it directly.
    internal static void PublishImage(string staged, string destination)
    {
        try
        {
            File.Move(staged, destination, true);
            return;
        }
        catch (Exception error) when (IsOccupied(error) && File.Exists(destination)) { }

        string backups = Path.Combine(Path.GetDirectoryName(destination)!, "backup");
        string backup = Path.Combine(backups, $"nnyc-host-{DateTime.UtcNow:yyyyMMddTHHmmss}-{Guid.NewGuid():N}.bak");
        try
        {
            Directory.CreateDirectory(backups);
            File.Move(destination, backup);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new IOException(HostText.Format("HostImageOccupied", destination), error);
        }

        try
        {
            File.Move(staged, destination);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try { File.Move(backup, destination); }
            catch (Exception restore) when (restore is IOException or UnauthorizedAccessException)
            {
                throw new IOException(HostText.Format("HostImageBackupKept", destination, backup),
                    new AggregateException(error, restore));
            }
            throw new IOException(HostText.Format("HostImagePublishFailed", destination), error);
        }
    }

    private static bool IsOccupied(Exception error) => error switch
    {
        UnauthorizedAccessException => true,
        IOException io => (io.HResult & 0xFFFF) is 5 or 32,
        _ => false
    };

    internal static Task<string> InstallHelperAsync(string folder) =>
        Task.Run(() => InstallHelper(folder));
}
