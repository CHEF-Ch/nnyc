using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Principal;

namespace NnycHost;

internal static class EasyTierSetup
{
    private const string Payload = "Nnyc.EasyTier.Windows.x64.exe";
    internal const string PayloadSha256 = "0F92D378658FE5B5B150F6DBD06C0069B7E9C10E2DC127BCAC6149F5185B5678";
    private const string DownloadPage = "https://github.com/EasyTier/EasyTier/releases/tag/v2.6.4";
    private static string UiPath(string folder) => Path.Combine(folder, "EasyTier", "easytier-gui.exe");
    internal static bool IsInstalled(string folder) => File.Exists(UiPath(folder));
    internal static bool BundlePresent => typeof(EasyTierSetup).Assembly.GetManifestResourceInfo(Payload) != null;

    internal static bool VerifyBundle()
    {
        if (!BundlePresent) return true;
        using var input = typeof(EasyTierSetup).Assembly.GetManifestResourceStream(Payload);
        return input != null && Convert.ToHexString(SHA256.HashData(input)) == PayloadSha256;
    }

    internal static void Open(string folder)
    {
        string path = IsInstalled(folder) ? UiPath(folder) : DownloadPage;
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    }

    internal static async Task<int> EnsureInstalledAsync(string folder)
    {
        if (IsInstalled(folder)) return 0;
        if (!BundlePresent) throw new IOException(HostText.Get("EasyTierPackageUnavailable"));

        using var identity = WindowsIdentity.GetCurrent();
        var process = new ProcessStartInfo(Environment.ProcessPath ?? throw new IOException(HostText.Get("InstallerMissing")))
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
        };
        process.ArgumentList.Add("--setup-easytier");
        process.ArgumentList.Add(identity.User?.Value ?? throw new IOException(HostText.Get("WindowsUserUnknown")));
        process.ArgumentList.Add(folder);
        try
        {
            using var installer = Process.Start(process) ?? throw new IOException(HostText.Get("EasyTierPackageUnavailable"));
            await installer.WaitForExitAsync();
            return installer.ExitCode;
        }
        catch (Win32Exception error) when (error.NativeErrorCode == SetupInstall.ElevationCancelled)
        {
            return SetupInstall.ElevationCancelled;
        }
    }

    internal static async Task<int> InstallAsync(string folder)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
        if (!Path.IsPathFullyQualified(folder) || folder.Contains('"')) return 87;
        folder = SetupInstall.ResolveInstallFolder(folder);
        if (IsInstalled(folder)) return 0;
        string destination = Path.Combine(folder, "EasyTier");
        int code = await SetupInstall.RunBundledInstallerAsync(Payload, "EasyTierSetup.exe", PayloadSha256, path =>
            new ProcessStartInfo(path)
            {
                // NSIS requires /D to be the final argument, including any spaces in the path.
                Arguments = "/S /D=" + destination,
                UseShellExecute = false, CreateNoWindow = true
            });
        return code == 0 && !IsInstalled(folder) ? 1603 : code;
    }
}
