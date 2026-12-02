using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace NnycHost;

internal sealed record PendingPairing(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("address")] string Address);

internal sealed class SunshinePairingApi : IDisposable
{
    private const string Endpoint = "api/pin";
    private readonly HttpClient client;
    public string Fingerprint { get; }

    public SunshinePairingApi(string username, string password)
    {
        using var certificate = ReadCertificate();
        var expected = certificate.GetCertHash(HashAlgorithmName.SHA256);
        Fingerprint = Convert.ToHexString(expected).ToLowerInvariant();

        client = new HttpClient(new HttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ServerCertificateCustomValidationCallback = (_, presented, _, _) =>
                presented != null && CryptographicOperations.FixedTimeEquals(
                    expected, presented.GetCertHash(HashAlgorithmName.SHA256))
        })
        {
            BaseAddress = new Uri("https://localhost:47990/"),
            Timeout = TimeSpan.FromSeconds(20)
        };
        var authorization = Convert.ToBase64String(Encoding.UTF8.GetBytes(username + ":" + password));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", authorization);
    }

    private static X509Certificate2 ReadCertificate()
    {
        using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SunshineService");
        string? command = service?.GetValue("ImagePath") as string;
        int exeEnd = command?.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) ?? -1;
        if (command == null || exeEnd < 0)
            throw new IOException("找不到 Sunshine Windows 服务。");

        string executable = Environment.ExpandEnvironmentVariables(command[..(exeEnd + 4)].Trim().Trim('"'));
        string? folder = Path.GetDirectoryName(executable);
        if (folder == null)
            throw new IOException("找不到 Sunshine 安装目录。");
        if (string.Equals(Path.GetFileName(folder), "tools", StringComparison.OrdinalIgnoreCase))
            folder = Directory.GetParent(folder)?.FullName;
        if (folder == null)
            throw new IOException("找不到 Sunshine 的配置目录。");
        string certificatePath = Path.Combine(folder, "config", "credentials", "cacert.pem");
        try
        {
            return X509Certificate2.CreateFromPem(File.ReadAllText(certificatePath));
        }
        catch (Exception e) when (e is UnauthorizedAccessException or FileNotFoundException or DirectoryNotFoundException)
        {
            // Some service installations restrict the directory containing both the certificate and private key.
            // The public certificate can be provisioned independently for this Windows user.
            string localCertificate = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "nnyc", "sunshine-public-cert.pem");
            if (!File.Exists(localCertificate))
                throw new IOException("无法读取 Sunshine 公开证书。请先配置公开证书副本，或使用手动配对。", e);
            return X509Certificate2.CreateFromPem(File.ReadAllText(localCertificate));
        }
    }

    public async Task<PendingPairing[]> ReadPendingAsync(CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(Endpoint, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new UnauthorizedAccessException("Sunshine 用户名或密码错误。");
        response.EnsureSuccessStatusCode();
        var pending = await response.Content.ReadFromJsonAsync<PendingResponse>(cancellationToken: cancellationToken);
        return pending?.Pairings ?? throw new IOException("此 Sunshine 版本未返回待配对列表。");
    }

    public async Task<bool> DecideAsync(string id, string? pin, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(pin == null ? HttpMethod.Delete : HttpMethod.Post, Endpoint);
        request.Content = pin == null ? JsonContent.Create(new { pairing_id = id })
            : JsonContent.Create(new { pairing_id = id, pin, name = "nnyc Android" });
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PairResponse>(cancellationToken: cancellationToken))?.Status == true;
    }

    public void Dispose() => client.Dispose();

    private sealed record PendingResponse([property: JsonPropertyName("pairings")] PendingPairing[] Pairings);
    private sealed record PairResponse([property: JsonPropertyName("status")] bool Status);
}
