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
    private const int MaxHeader = 64 * 1024;
    private readonly TcpListener listener;
    private readonly X509Certificate2 certificate;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim slots = new(4);
    private readonly object authorizationLock = new();
    private readonly string folder;
    private readonly Func<string, CancellationToken, Task<string>> privacy;
    private readonly DateTimeOffset expires = DateTimeOffset.UtcNow.AddMinutes(5);
    private byte[]? inviteKey = RandomNumberGenerator.GetBytes(32);
    private byte[]? clientKey;
    private bool disposed;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record Request(string? Operation, string? Key, string? Name, long Size, string? Sha256);

    internal string Invitation { get; }
    internal bool HasInvite
    {
        get { lock (authorizationLock) return inviteKey != null && DateTimeOffset.UtcNow < expires; }
    }
    internal bool HasClient
    {
        get { lock (authorizationLock) return clientKey != null; }
    }

    internal DeviceToolsServer(IPAddress address, string folder, Func<string, CancellationToken, Task<string>> privacy,
        int port = DefaultPort)
    {
        var directory = new DirectoryInfo(Path.GetFullPath(folder));
        if (!directory.Exists || (directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("请选择本机已存在的普通目录。");
        this.folder = directory.FullName;
        this.privacy = privacy;
        listener = new TcpListener(address, port);
        using RSA rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=nnyc Device Tools", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var issued = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(2));
        certificate = new X509Certificate2(issued.Export(X509ContentType.Pfx), (string?)null, X509KeyStorageFlags.UserKeySet);
        try { listener.Start(8); }
        catch { certificate.Dispose(); lifetime.Dispose(); slots.Dispose(); throw; }
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        string pin = Convert.ToHexString(certificate.GetCertHash(HashAlgorithmName.SHA256));
        Invitation = $"nnyc-tools://{endpoint}/v1?pin={pin}&invite={Convert.ToHexString(inviteKey)}";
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
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
                }, token);
                try
                {
                    Request request = await ReadRequestAsync(stream, token);
                    if (request.Operation == "pair")
                    {
                        string? key = Claim(request.Key);
                        if (key == null) throw new InvalidDataException("授权码已使用、过期或无效。");
                        await WriteAsync(stream, new { ok = true, key }, token);
                        return;
                    }
                    if (!IsAuthorized(request.Key)) throw new UnauthorizedAccessException("设备工具授权已失效，请重新扫码。");
                    if (request.Operation is "upload" or "download") deadline.CancelAfter(TimeSpan.FromMinutes(8));
                    await ExecuteAsync(stream, request, token);
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or
                    JsonException or FormatException or ArgumentException or System.ComponentModel.Win32Exception)
                {
                    string message = e is InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                        ? e.Message : "操作失败。请检查文件、同名冲突和本机目录权限。";
                    await WriteAsync(stream, new { ok = false, error = message }, token);
                }
            }
            catch (Exception e) when (e is IOException or SocketException or AuthenticationException or
                OperationCanceledException or ObjectDisposedException or System.Security.Cryptography.CryptographicException) { }
            finally { slots.Release(); }
        }
    }

    private string? Claim(string? presented)
    {
        lock (authorizationLock)
        {
            if (DateTimeOffset.UtcNow >= expires || !Matches(inviteKey, presented)) return null;
            CryptographicOperations.ZeroMemory(inviteKey!);
            inviteKey = null;
            clientKey = RandomNumberGenerator.GetBytes(32);
            return Convert.ToHexString(clientKey);
        }
    }

    private bool IsAuthorized(string? key)
    {
        lock (authorizationLock) return Matches(clientKey, key);
    }

    private static bool Matches(byte[]? expected, string? value)
    {
        if (expected == null || value?.Length != 64) return false;
        try { return CryptographicOperations.FixedTimeEquals(expected, Convert.FromHexString(value)); }
        catch (FormatException) { return false; }
    }

    private async Task ExecuteAsync(SslStream stream, Request request, CancellationToken token)
    {
        if (request.Operation is "status" or "privacy-test" or "privacy-keep" or "privacy-off")
        {
            string state = await privacy(request.Operation, token);
            await WriteAsync(stream, new { ok = true, state }, token);
            return;
        }

        var directory = new DirectoryInfo(folder);
        if (!directory.Exists || (directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("接收目录已不可用。");
        if (request.Operation == "list")
        {
            var files = directory.EnumerateFiles().Where(IsShareable).Take(120)
                .Select(file => new { name = file.Name, size = file.Length }).ToArray();
            await WriteAsync(stream, new { ok = true, files }, token);
            return;
        }

        if (request.Operation is not ("upload" or "download") || request.Name == null)
            throw new InvalidDataException("无法识别此设备工具操作。");
        TransferInbox.ValidateName(request.Name);
        if (request.Operation == "upload")
        {
            if (request.Size is < 0 or > TransferInbox.MaxFileBytes || request.Sha256?.Length != 64)
                throw new InvalidDataException("文件大小或校验信息无效。");
            if (File.Exists(Path.Combine(folder, request.Name)))
                throw new InvalidDataException("共享目录里已有同名文件。");
            byte[] hash = Convert.FromHexString(request.Sha256);
            await WriteAsync(stream, new { ok = true }, token);
            await TransferInbox.ReceiveAsync(folder, request.Name, request.Size, hash, stream, token, requireEndOfStream: false);
            await WriteAsync(stream, new { ok = true }, token);
        }
        else
        {
            var file = new FileInfo(Path.Combine(folder, request.Name));
            if (!file.Exists || !IsShareable(file)) throw new InvalidDataException("该文件不可下载。");
            await using var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (input.Length > TransferInbox.MaxFileBytes) throw new InvalidDataException("文件超过大小限制。");
            byte[] hash = await SHA256.HashDataAsync(input, token);
            input.Position = 0;
            await WriteAsync(stream, new { ok = true, size = input.Length, sha256 = Convert.ToHexString(hash) }, token);
            await input.CopyToAsync(stream, token);
        }
    }

    private static bool IsShareable(FileInfo file)
    {
        if ((file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0 ||
            file.Length > TransferInbox.MaxFileBytes) return false;
        try { TransferInbox.ValidateName(file.Name); return true; }
        catch (InvalidDataException) { return false; }
    }

    private static async Task<Request> ReadRequestAsync(Stream stream, CancellationToken token)
    {
        byte[] prefix = new byte[4];
        await stream.ReadExactlyAsync(prefix, token);
        int size = BinaryPrimitives.ReadInt32BigEndian(prefix);
        if (size is < 1 or > MaxHeader) throw new InvalidDataException("请求长度无效。");
        byte[] data = new byte[size];
        await stream.ReadExactlyAsync(data, token);
        return JsonSerializer.Deserialize<Request>(data, Json) ?? throw new InvalidDataException("请求无效。");
    }

    private static async Task WriteAsync(Stream stream, object value, CancellationToken token)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        if (data.Length > MaxHeader) throw new InvalidDataException("返回信息过长。");
        byte[] prefix = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(prefix, data.Length);
        await stream.WriteAsync(prefix, token);
        await stream.WriteAsync(data, token);
    }

    public void Dispose()
    {
        lock (authorizationLock)
        {
            if (disposed) return;
            disposed = true;
            if (inviteKey != null) CryptographicOperations.ZeroMemory(inviteKey);
            if (clientKey != null) CryptographicOperations.ZeroMemory(clientKey);
            inviteKey = clientKey = null;
        }
        lifetime.Cancel();
        listener.Stop();
        certificate.Dispose();
        lifetime.Dispose();
    }
}
