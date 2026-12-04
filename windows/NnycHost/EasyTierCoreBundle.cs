using System.IO.Compression;
using System.Security.Cryptography;

namespace NnycHost;

internal static class EasyTierCoreBundle
{
    private const string Payload = "Nnyc.EasyTierCore.Windows.x64.zip";
    private const string PayloadSha256 = "27AF91E270E554709B048BD32327FEFD2DFCE5062AE1E8701AF7550C6F525F84";
    private const string ArchivePrefix = "easytier-windows-x86_64/";
    private static readonly string[] Members =
        ["easytier-core.exe", "easytier-cli.exe", "wintun.dll", "WinDivert64.sys", "Packet.dll"];

    internal static bool VerifyBundle()
    {
        using var input = typeof(EasyTierCoreBundle).Assembly.GetManifestResourceStream(Payload);
        return input != null && MatchesArchive(input);
    }

    internal static string Prepare(string installRoot)
    {
        string root = SetupInstall.ResolveInstallFolder(installRoot);
        string destination = Path.Combine(root, "easytier-core-2.6.4-x64");
        using var payload = typeof(EasyTierCoreBundle).Assembly.GetManifestResourceStream(Payload)
            ?? throw new FileNotFoundException("EasyTier core is missing from the installer.");
        if (!MatchesArchive(payload))
            throw new InvalidDataException("The bundled EasyTier core failed verification.");
        payload.Position = 0;
        using var archive = new ZipArchive(payload, ZipArchiveMode.Read);
        ZipArchiveEntry[] entries = Members.Select(name => archive.GetEntry(ArchivePrefix + name)
            ?? throw new InvalidDataException("The bundled EasyTier core is incomplete.")).ToArray();

        if (!Directory.Exists(destination))
        {
            Directory.CreateDirectory(root);
            string stage = Path.Combine(root, ".nnyc-easytier-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                foreach (ZipArchiveEntry entry in entries)
                    entry.ExtractToFile(Path.Combine(stage, entry.Name));
                try { Directory.Move(stage, destination); }
                catch (IOException) when (Directory.Exists(destination))
                { /* Another installer published the cache first. */ }
            }
            finally
            {
                if (Directory.Exists(stage))
                {
                    var folder = new DirectoryInfo(stage);
                    if ((folder.Attributes & FileAttributes.ReparsePoint) == 0)
                    {
                        foreach (string name in Members) File.Delete(Path.Combine(stage, name));
                        folder.Delete();
                    }
                }
            }
        }

        // Refuse to run from a redirected directory or one with unexpected binaries beside the core.
        var installed = new DirectoryInfo(destination);
        if ((installed.Attributes & FileAttributes.ReparsePoint) != 0 ||
            !installed.EnumerateFileSystemInfos().Select(file => file.Name).ToHashSet(StringComparer.OrdinalIgnoreCase)
                .SetEquals(Members))
            throw new InvalidDataException("The EasyTier core cache contains unexpected files.");

        foreach (ZipArchiveEntry entry in entries)
        {
            var file = new FileInfo(Path.Combine(destination, entry.Name));
            if (!file.Exists || file.Length != entry.Length || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The EasyTier core cache failed verification.");
            using var reference = entry.Open();
            using var extracted = file.OpenRead();
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(reference), SHA256.HashData(extracted)))
                throw new InvalidDataException("The EasyTier core cache failed verification.");
        }
        return Path.Combine(destination, Members[0]);
    }

    private static bool MatchesArchive(Stream payload) =>
        Convert.ToHexString(SHA256.HashData(payload)) == PayloadSha256;
}
