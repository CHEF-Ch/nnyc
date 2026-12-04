namespace NnycHost;

// Resolves a client-supplied '/'-separated folder path beneath the chosen share root.
// Clients are never trusted with separators, traversal segments or reparse points.
internal sealed class SharedPath
{
    internal const int MaxPathChars = 512;

    private readonly string root;
    private readonly string relative;

    private SharedPath(string root, string relative, string fullPath)
    {
        this.root = root;
        this.relative = relative;
        FullPath = fullPath;
    }

    internal string FullPath { get; }

    internal bool IsRoot => relative.Length == 0;

    internal static SharedPath Resolve(string root, string? directory)
    {
        root = Path.GetFullPath(root);
        string[] segments = Split(directory);
        string relative = string.Join('/', segments);
        string fullPath = segments.Length == 0
            ? root
            : Path.GetFullPath(Path.Combine(root, string.Join(Path.DirectorySeparatorChar, segments)));
        var result = new SharedPath(root, relative, fullPath);
        result.Revalidate();
        return result;
    }

    // Re-resolve at the moment a request opens the directory. The root and every intermediate
    // segment are checked again so a path that turned into a junction or vanished after the
    // initial check cannot expose another location.
    internal void Revalidate()
    {
        RequireRoot(root);
        string current = root;
        if (!IsRoot)
        {
            foreach (string segment in relative.Split('/'))
            {
                current = Path.Combine(current, segment);
                if (!IsUnderRoot(root, current))
                    throw new IOException(HostText.Get("ShareDirectoryUnavailable"));
                RequirePlainDirectory(current);
            }
        }
        if (!string.Equals(Path.GetFullPath(current), FullPath, StringComparison.OrdinalIgnoreCase))
            throw new IOException(HostText.Get("ShareDirectoryUnavailable"));
    }

    private static bool IsUnderRoot(string root, string path)
    {
        string prefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && path.Length > prefix.Length;
    }

    private static void RequireRoot(string root)
    {
        var info = new DirectoryInfo(root);
        if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException(HostText.Get("ShareFolderUnavailable"));
    }

    private static void RequirePlainDirectory(string path)
    {
        var info = new DirectoryInfo(path);
        if (!info.Exists || (info.Attributes &
            (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0)
            throw new IOException(HostText.Get("ShareDirectoryUnavailable"));
    }

    private static string[] Split(string? directory)
    {
        if (string.IsNullOrEmpty(directory)) return [];
        if (directory.Length > MaxPathChars || directory.Contains('\\') || directory[0] == '/' ||
            Path.IsPathRooted(directory) || directory.Contains(':'))
            throw new InvalidDataException(HostText.Get("InvalidSharePath"));
        string[] segments = directory.Split('/');
        foreach (string segment in segments)
        {
            if (segment.Length == 0 || segment is "." or "..")
                throw new InvalidDataException(HostText.Get("InvalidSharePath"));
            TransferInbox.ValidateName(segment);
        }
        return segments;
    }
}
