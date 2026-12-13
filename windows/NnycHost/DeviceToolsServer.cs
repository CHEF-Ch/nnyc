using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace NnycHost;

internal sealed class DeviceToolsServer : IDisposable
{
    internal const int DefaultPort = 48091;
    internal const int ListingPageSize = 40;
    private const int MaxHeader = 64 * 1024;
    private readonly TcpListener listener;
    private readonly X509Certificate2 certificate;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim slots = new(4);
    private readonly Func<string, string?, CancellationToken, Task<string>> privacy;
    private readonly PrivacyScreensavers? screensavers;
    private readonly Func<X509Certificate, bool> isPairedClient;
    private bool disposed;
    // Swapped as one reference so a folder change cannot tear the path against its creation rule.
    private volatile ShareScope? scope;
    private readonly Func<string, CancellationToken, Task<string>>? changeFolder;
    private sealed record ShareScope(string FullPath, bool CreateAllowed);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record Request(string? Operation, string? Name, long Size, string? Sha256, string? Session,
        int? Offset, string? Directory, string? ExpectedRoot);
    private sealed record Entry(string Name, string Kind, long Size);

    internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    internal string? Folder => scope?.FullPath;

    /// <summary>
    /// Retargets the served folder in place. The listener, the open TLS sessions and the privacy
    /// curtain keep running, so switching folders never interrupts a privacy screen.
    /// </summary>
    internal void UpdateFolder(string folder, bool createAllowed) =>
        scope = new ShareScope(Path.GetFullPath(folder), createAllowed);

    internal DeviceToolsServer(IPAddress address, string? folder, Func<string, string?, CancellationToken, Task<string>> privacy,
        X509Certificate2 certificate, Func<X509Certificate, bool> isPairedClient, int port = DefaultPort,
        PrivacyScreensavers? screensavers = null, bool createFolder = false,
        Func<string, CancellationToken, Task<string>>? changeFolder = null)
    {
        // The share folder is resolved and validated per file operation instead of at startup, so a
        // detached, renamed or unreadable folder cannot stop device tools, the tunnel or privacy.
        // Only the built-in folder may be created on demand; a chosen folder is never recreated.
        scope = folder == null ? null : new ShareScope(Path.GetFullPath(folder), createFolder);
        this.privacy = privacy;
        this.changeFolder = changeFolder;
        this.screensavers = screensavers;
        this.certificate = certificate;
        this.isPairedClient = isPairedClient;
        listener = new TcpListener(address, port);
        try { listener.Start(8); }
        catch { lifetime.Dispose(); slots.Dispose(); throw; }
        _ = AcceptAsync(lifetime.Token);
    }

    private async Task AcceptAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(token);
                if (!slots.Wait(0)) { client.Dispose(); continue; }
                _ = HandleAsync(client, token);
            }
        }
        catch (Exception e) when (token.IsCancellationRequested && e is SocketException or ObjectDisposedException or OperationCanceledException) { }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken lifetimeToken)
    {
        using (client)
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken))
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            var token = deadline.Token;
            try
            {
                using var stream = new SslStream(client.GetStream());
                await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = certificate,
                    ClientCertificateRequired = true,
                    AllowTlsResume = false,
                    RemoteCertificateValidationCallback = (_, peer, _, _) => peer != null && isPairedClient(peer),
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
                }, token);
                try
                {
                    Request request = await ReadRequestAsync(stream, token);
                    if (request.Operation is "upload" or "download" or "download-nested" or "privacy-upload")
                        deadline.CancelAfter(TimeSpan.FromMinutes(8));
                    await ExecuteAsync(stream, request, token);
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or
                    JsonException or FormatException or ArgumentException or System.ComponentModel.Win32Exception)
                {
                    string message = e is InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                        ? e.Message : HostText.Get("ToolsRequestFailed");
                    await WriteAsync(stream, new { ok = false, error = message }, token);
                }
            }
            catch (Exception e) when (e is IOException or SocketException or AuthenticationException or
                OperationCanceledException or ObjectDisposedException or System.Security.Cryptography.CryptographicException) { }
            finally { slots.Release(); }
        }
    }

    private async Task ExecuteAsync(SslStream stream, Request request, CancellationToken token)
    {
        if (request.Operation is "status" or "privacy-on" or "privacy-on-lock" or "privacy-renew" or "privacy-test" or
            "privacy-keep" or "privacy-off" or "privacy-end" or "privacy-lock-on" or "privacy-lock-off")
        {
            string state = await privacy(request.Operation, request.Session, token);
            await WriteAsync(stream, new { ok = true, state, direct = ManagedNetwork.Current.DirectAddress?.ToString(), canSwitchFolder = changeFolder != null, easyTierRunning = ManagedNetwork.Current.Running }, token);
            return;
        }

        // Same paired connection as listing and transfer. The host window owns persistence
        // and changes both listeners together, including when the old share is unavailable.
        if (request.Operation == "share-folders" && changeFolder != null)
        {
            await WriteAsync(stream, new { ok = true, current = Folder ?? "", folders = ShareFolderRules.Shortcuts() }, token);
            return;
        }
        if (request.Operation == "share-switch" && changeFolder != null)
        {
            if (!ShareFolderRules.TryValidate(request.Name, out string reason))
                throw new InvalidDataException(reason);
            string current = await changeFolder(Path.GetFullPath(request.Name!), token);
            await WriteAsync(stream, new { ok = true, current }, token);
            return;
        }
        if (request.Operation == "network-enroll")
        {
            var client = stream.RemoteCertificate!.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256);
            var response = await ManagedNetwork.Current.EnrollAsync(request.Session, client, token);
            await WriteAsync(stream, response, token);
            return;
        }
        if (request.Operation == "privacy-thumbnail")
        {
            var library = screensavers ?? throw new InvalidOperationException(HostText.Get("UpdateHostForScreensavers"));
            byte[] preview = library.Thumbnail(request.Name ?? "");
            await WriteAsync(stream, new { ok = true, size = preview.Length }, token);
            await stream.WriteAsync(preview, token);
            return;
        }

        if (request.Operation is "privacy-list" or "privacy-select" or "privacy-upload")
        {
            var library = screensavers ?? throw new InvalidOperationException(HostText.Get("UpdateHostForScreensavers"));
            if (request.Operation == "privacy-select")
            {
                library.Select(request.Name ?? "");
                await privacy("privacy-refresh", null, token);
            }
            if (request.Operation == "privacy-upload")
            {
                string name = request.Name ?? "";
                library.ValidateNew(name, request.Size);
                byte[] hash = Convert.FromHexString(request.Sha256 ?? "");
                if (hash.Length != 32) throw new InvalidDataException(HostText.Get("InvalidPictureHash"));
                await WriteAsync(stream, new { ok = true }, token);
                await library.ImportAsync(name, request.Size, hash, stream, token);
            }
            var state = await privacy("status", null, token);
            await WriteAsync(stream, new { ok = true, state, selected = library.Selected, files = library.List() }, token);
            return;
        }

        if (request.Operation is not ("list" or "upload" or "download" or "download-nested"))
            throw new InvalidDataException(HostText.Get("UnknownToolOperation"));
        DirectoryInfo root = ShareRoot(request.Operation is "list" or "upload");
        // A second device may have changed the root since the controller listed these files.
        if (request.ExpectedRoot != null && !string.Equals(request.ExpectedRoot, root.FullName, StringComparison.Ordinal))
            throw new InvalidDataException(HostText.Get("ShareFolderChanged"));
        if (request.Operation == "list")
        {
            if (request.Offset.HasValue || !string.IsNullOrEmpty(request.Directory))
                await WriteListingAsync(stream, request, root, token);
            else
            {
                // Old clients ask for the root without paging and expect only files.
                var files = root.EnumerateFiles().Where(IsShareable).Take(120)
                    .Select(file => new { name = file.Name, size = file.Length }).ToArray();
                await WriteAsync(stream, new { ok = true, files }, token);
            }
            return;
        }

        if (request.Name == null)
            throw new InvalidDataException(HostText.Get("UnknownToolOperation"));
        TransferInbox.ValidateName(request.Name);
        if (request.Operation == "upload")
        {
            if (request.Size is < 0 or > TransferInbox.MaxFileBytes || request.Sha256?.Length != 64)
                throw new InvalidDataException(HostText.Get("InvalidSizeOrHash"));
            if (File.Exists(Path.Combine(root.FullName, request.Name)))
                throw new InvalidDataException(HostText.Get("SharedFileExists"));
            byte[] hash = Convert.FromHexString(request.Sha256);
            await WriteAsync(stream, new { ok = true }, token);
            await TransferInbox.ReceiveAsync(root.FullName, request.Name, request.Size, hash, stream, token, requireEndOfStream: false);
            await WriteAsync(stream, new { ok = true }, token);
            return;
        }

        SharedPath? nested = null;
        string path = Path.Combine(root.FullName, request.Name);
        if (request.Operation == "download-nested")
        {
            if (string.IsNullOrEmpty(request.Directory))
                throw new InvalidDataException(HostText.Get("InvalidSharePath"));
            nested = SharedPath.Resolve(root.FullName, request.Directory);
            path = Path.Combine(nested.FullPath, request.Name);
        }
        var file = new FileInfo(path);
        if (!file.Exists || !IsShareable(file)) throw new InvalidDataException(HostText.Get("FileNotDownloadable"));
        await using var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        nested?.Revalidate();
        if (input.Length > TransferInbox.MaxFileBytes) throw new InvalidDataException(HostText.Get("FileTooLarge"));
        byte[] fileHash = await SHA256.HashDataAsync(input, token);
        input.Position = 0;
        await WriteAsync(stream, new { ok = true, size = input.Length, sha256 = Convert.ToHexString(fileHash) }, token);
        await input.CopyToAsync(stream, token);
    }

    private async Task WriteListingAsync(SslStream stream, Request request, DirectoryInfo root, CancellationToken token)
    {
        int offset = request.Offset ?? 0;
        if (offset < 0) throw new InvalidDataException(HostText.Get("InvalidSharePath"));
        SharedPath target = SharedPath.Resolve(root.FullName, request.Directory);
        Entry[] all = ListEntries(target);
        Entry[] entries = all.Skip(offset).Take(ListingPageSize).ToArray();
        int next = offset + entries.Length < all.Length ? offset + entries.Length : -1;
        await WriteAsync(stream, new { ok = true, entries, root = root.FullName, nextOffset = next < 0 ? (int?)null : next }, token);
    }

    private static Entry[] ListEntries(SharedPath target)
    {
        var location = new DirectoryInfo(target.FullPath);
        var directories = location.EnumerateDirectories()
            .Where(IsShareableDirectory)
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .Select(item => new Entry(item.Name, "directory", 0));
        var files = location.EnumerateFiles()
            .Where(IsShareable)
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .Select(item => new Entry(item.Name, "file", item.Length));
        return directories.Concat(files).ToArray();
    }

    private DirectoryInfo ShareRoot(bool create)
    {
        ShareScope current = scope ?? throw new InvalidDataException(HostText.Get("ShareFolderUnavailable"));
        // Files are only served from a real directory. A reparse point would let a link widen
        // access outside the chosen folder, so it is refused rather than followed.
        var directory = new DirectoryInfo(current.FullPath);
        if (create && current.CreateAllowed && !directory.Exists)
        {
            if (!ShareFolderRules.SafeParents(directory))
                throw new InvalidDataException(HostText.Get("ShareFolderUnavailable"));
            try { directory.Create(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                throw new InvalidDataException(HostText.Get("ShareFolderUnavailable"), e);
            }
        }
        if (!ShareFolderRules.TryValidate(directory.FullName, out _))
            throw new InvalidDataException(HostText.Get("ShareFolderUnavailable"));
        return directory;
    }

    private static bool IsShareable(FileInfo file)
    {
        if ((file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0 ||
            file.Length > TransferInbox.MaxFileBytes) return false;
        try { TransferInbox.ValidateName(file.Name); return true; }
        catch (InvalidDataException) { return false; }
    }

    private static bool IsShareableDirectory(DirectoryInfo directory) => directory.Exists &&
        (directory.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) == 0 &&
        IsBrowsableName(directory.Name);

    private static bool IsBrowsableName(string name)
    {
        try { TransferInbox.ValidateName(name); return true; }
        catch (InvalidDataException) { return false; }
    }

    private static async Task<Request> ReadRequestAsync(Stream stream, CancellationToken token)
    {
        byte[] prefix = new byte[4];
        await stream.ReadExactlyAsync(prefix, token);
        int size = BinaryPrimitives.ReadInt32BigEndian(prefix);
        if (size is < 1 or > MaxHeader) throw new InvalidDataException(HostText.Get("InvalidRequestLength"));
        byte[] data = new byte[size];
        await stream.ReadExactlyAsync(data, token);
        return JsonSerializer.Deserialize<Request>(data, Json) ?? throw new InvalidDataException(HostText.Get("InvalidRequest"));
    }

    private static async Task WriteAsync(Stream stream, object value, CancellationToken token)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        if (data.Length > MaxHeader) throw new InvalidDataException(HostText.Get("ResponseTooLong"));
        byte[] prefix = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(prefix, data.Length);
        await stream.WriteAsync(prefix, token);
        await stream.WriteAsync(data, token);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        listener.Stop();
        certificate.Dispose();
        lifetime.Dispose();
    }
}
