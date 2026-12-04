using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace NnycHost;

internal static class DesktopEngine
{
    internal const string Payload = "Nnyc.Moonlight.x64.zip";
    internal const string Sha256 = "6F91D268B41ED5CA8066D9D7578DC403B8DB190991FF48F00B1700465F8F7EBF";
    private const string Folder = "moonlight-qt-6.2.0-x64";

    internal static bool VerifyBundle()
    {
        using var zip = typeof(DesktopEngine).Assembly.GetManifestResourceStream(Payload);
        return zip != null && Convert.ToHexString(SHA256.HashData(zip)) == Sha256;
    }

    internal static string Prepare(string root)
    {
        string destination = Path.Combine(root, Folder);
        string exe = Path.Combine(destination, "Moonlight.exe");
        if (File.Exists(exe)) return exe;
        Directory.CreateDirectory(root);
        string stage = Path.Combine(root, ".nnyc-engine-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            using var payload = typeof(DesktopEngine).Assembly.GetManifestResourceStream(Payload)
                ?? throw new IOException(HostText.Get("ClientEngineMissing"));
            if (Convert.ToHexString(SHA256.HashData(payload)) != Sha256)
                throw new InvalidDataException(HostText.Get("ClientEngineChecksum"));
            payload.Position = 0;
            using var archive = new ZipArchive(payload, ZipArchiveMode.Read);
            archive.ExtractToDirectory(stage);
            // Qt uses its normal per-user configuration when portable.dat is absent.
            File.Delete(Path.Combine(stage, "portable.dat"));
            if (!File.Exists(Path.Combine(stage, "Moonlight.exe"))) throw new InvalidDataException(HostText.Get("ClientBinaryMissing"));
            try { Directory.Move(stage, destination); }
            catch (IOException) when (File.Exists(exe)) { /* Another caller finished extraction first. */ }
            return exe;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true); }
    }

    internal static Process Launch(string exe, params string[] arguments)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (string arg in arguments) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new IOException(HostText.Get("ClientEngineStartFailed"));
    }
}
