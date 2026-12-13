using System.Text.Json;

namespace NnycHost;

/// <summary>
/// Per-Windows-user record of the folder used for file exchange. It lives under
/// %LOCALAPPDATA%\nnyc so a restart or an update keeps the user's choice, and it is written
/// atomically so an interrupted save cannot leave a half-written selection behind.
/// </summary>
internal sealed class ShareFolderSettings
{
    internal const string FileName = "share-folder.json";
    private const int CurrentVersion = 1;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string directory;

    internal sealed record Payload(int Version, string Folder);

    internal ShareFolderSettings() : this(DefaultDirectory) { }

    internal ShareFolderSettings(string directory)
    {
        this.directory = Path.GetFullPath(directory);
    }

    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "nnyc");

    internal string SettingsPath => Path.Combine(directory, FileName);

    // Only an absent record may select the built-in folder automatically.
    internal string? Load() => Load(out _);

    internal string? Load(out bool invalid)
    {
        invalid = false;
        try
        {
            Payload? payload = JsonSerializer.Deserialize<Payload>(File.ReadAllText(SettingsPath), Json);
            if (payload?.Version == CurrentVersion && !string.IsNullOrWhiteSpace(payload.Folder)
                && Path.IsPathFullyQualified(payload.Folder)) return payload.Folder;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
            or NotSupportedException or ArgumentException or System.Security.SecurityException) { }
        invalid = true;
        return null;
    }

    /// <summary>
    /// Atomically replaces the saved folder. Returns false and keeps the previous record when the
    /// write fails, so the caller can keep serving the folder it already uses.
    /// </summary>
    internal bool Save(string folder)
    {
        string temporary = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(temporary, JsonSerializer.Serialize(new Payload(CurrentVersion, folder), Json));
            File.Move(temporary, SettingsPath, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
            or NotSupportedException or ArgumentException or System.Security.SecurityException)
        {
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
}

/// <summary>
/// Decides which folder may be served. Disk roots, reparse points and unsafe paths are refused;
/// nothing here creates or opens a folder, so a restored choice can never expose another directory.
/// </summary>
internal static class ShareFolderRules
{
    /// <summary>The built-in folder next to the host. It is the only folder that may be created on demand.</summary>
    internal static string DefaultFolder => Path.Combine(AppContext.BaseDirectory, "shared");

    internal static bool IsDefault(string? path) =>
        !string.IsNullOrEmpty(path) && Same(path, DefaultFolder);

    // Convenience choices only. The same validation applies to a typed path.
    internal static string[] Shortcuts() => new[]
    {
        DefaultFolder,
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
    }.Where(path => TryValidate(path, out _)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal static bool SafeParents(DirectoryInfo directory)
    {
        for (var current = directory; current != null; current = current.Parent)
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return true;
    }

    /// <summary>True only for an existing, ordinary, fully qualified directory that is not a disk root.</summary>
    internal static bool TryValidate(string? path, out string reason)
    {
        reason = HostText.Get("ToolsFolderUnsafePath");
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return false;
        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOfAny(UnsafeChars) >= 0) return false;
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path.AsSpan(2).Contains(':') || HasUnsafeSegment(path)) return false;

        DirectoryInfo directory;
        try { directory = new DirectoryInfo(Path.GetFullPath(path)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException
            or System.Security.SecurityException)
        {
            return false;
        }
        if (IsDiskRoot(directory.FullName))
        {
            reason = HostText.Get("ToolsFolderDriveRoot");
            return false;
        }
        if (!directory.Exists)
        {
            reason = HostText.Get("ToolsFolderMissing");
            return false;
        }
        // A link would let the chosen folder reach a directory the user did not pick.
        if (!SafeParents(directory))
        {
            reason = HostText.Get("ToolsFolderReparsePoint");
            return false;
        }
        reason = "";
        return true;
    }

    private static readonly char[] UnsafeChars = ['*', '?', '"', '<', '>', '|'];

    private static bool IsDiskRoot(string fullPath)
    {
        string? root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root)) return true;
        return string.Equals(Path.TrimEndingDirectorySeparator(fullPath),
            Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasUnsafeSegment(string path)
    {
        foreach (string segment in path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment.EndsWith('.') || segment.EndsWith(' ')) return true;
        }
        return false;
    }

    private static bool Same(string first, string second) => string.Equals(
        Path.TrimEndingDirectorySeparator(first), Path.TrimEndingDirectorySeparator(second),
        StringComparison.OrdinalIgnoreCase);
}
