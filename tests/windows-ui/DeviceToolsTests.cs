using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text.Json;
using NnycHost;

internal static class DeviceToolsTests
{
    internal static async Task RunAsync()
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("nnyc-tools-test-");
        try
        {
            string state = "off";
            using var server = new DeviceToolsServer(IPAddress.Loopback, folder.FullName, (operation, _) =>
            {
                state = operation switch { "privacy-test" => "trial", "privacy-keep" => "on", "privacy-off" => "off", _ => state };
                return Task.FromResult(state);
            }, port: 0);
            var invite = new Uri(server.Invitation);
            string[] parameters = invite.Query.TrimStart('?').Split('&');
            string pin = parameters[0]["pin=".Length..];
            string inviteKey = parameters[1]["invite=".Length..];
            Check(!IsOk(await RequestAsync(invite.Port, pin, new { operation = "list", key = inviteKey })),
                "an invitation cannot be used as an access key");
            JsonElement claimed = await RequestAsync(invite.Port, pin, new { operation = "pair", key = inviteKey });
            Check(IsOk(claimed), "claiming a valid invite");
            string key = claimed.GetProperty("key").GetString()!;
            Check(!IsOk(await RequestAsync(invite.Port, pin, new { operation = "pair", key = inviteKey })), "invite replay");
            Check(IsOk(await RequestAsync(invite.Port, pin, new { operation = "list", key })), "authorized list");
            Check(!IsOk(await RequestAsync(invite.Port, pin, new { operation = "download", key, name = "../other" })),
                "parent path must be rejected");
            Check((await RequestAsync(invite.Port, pin, new { operation = "privacy-test", key })).GetProperty("state").GetString() == "trial",
                "privacy preview is authorized");
            Check((await RequestAsync(invite.Port, pin, new { operation = "privacy-off", key })).GetProperty("state").GetString() == "off",
                "privacy recovery is reachable");

            byte[] payload = [1, 3, 4, 9];
            string sha256 = Convert.ToHexString(SHA256.HashData(payload));
            const string target = "测试.txt";
            using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
            using (var connection = await ConnectAsync(invite.Port, pin, deadline.Token))
            {
                await WriteAsync(connection, new { operation = "upload", key, name = target, size = payload.Length, sha256 }, deadline.Token);
                Check(IsOk(await ReadAsync(connection, deadline.Token)), "upload permission");
                await connection.WriteAsync(payload, deadline.Token);
                Check(IsOk(await ReadAsync(connection, deadline.Token)), "upload completion");
            }
            Check(!IsOk(await RequestAsync(invite.Port, pin, new { operation = "upload", key, name = target, size = payload.Length, sha256 })),
                "duplicate upload cannot overwrite");
            using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
            using (var connection = await ConnectAsync(invite.Port, pin, deadline.Token))
            {
                await WriteAsync(connection, new { operation = "download", key, name = target }, deadline.Token);
                var metadata = await ReadAsync(connection, deadline.Token);
                Check(IsOk(metadata) && metadata.GetProperty("sha256").GetString() == sha256, "download metadata");
                byte[] received = new byte[metadata.GetProperty("size").GetInt32()];
                await connection.ReadExactlyAsync(received, deadline.Token);
                Check(payload.SequenceEqual(received), "payload round-trip");
            }
            try
            {
                _ = await RequestAsync(invite.Port, new string('A', 64), new { operation = "status", key });
                throw new Exception("Accepted a wrong TLS certificate pin");
            }
            catch (AuthenticationException) { }
        }
        finally
        {
            foreach (FileInfo file in folder.GetFiles()) file.Delete();
            folder.Delete();
        }
        Console.WriteLine("PASS paired device tools over pinned loopback TLS, upload/download, replay and path rejection, privacy control dispatch.");
    }

    private static bool IsOk(JsonElement response) => response.GetProperty("ok").GetBoolean();
    private static void Check(bool ok, string action)
    {
        if (!ok) throw new Exception($"Device tools: {action}");
    }

    private static async Task<JsonElement> RequestAsync(int port, string pin, object request)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var stream = await ConnectAsync(port, pin, timeout.Token);
        await WriteAsync(stream, request, timeout.Token);
        return await ReadAsync(stream, timeout.Token);
    }

    private static async Task<SslStream> ConnectAsync(int port, string pin, CancellationToken token)
    {
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, token);
            var stream = new SslStream(client.GetStream(), false, (_, cert, _, _) => cert != null &&
                Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())) == pin);
            try
            {
                await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "localhost" }, token);
                return stream;
            }
            catch { stream.Dispose(); throw; }
        }
        catch { client.Dispose(); throw; }
    }

    private static async Task WriteAsync(Stream stream, object value, CancellationToken ct)
    {
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(value);
        byte[] prefix = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(prefix, content.Length);
        await stream.WriteAsync(prefix, ct);
        await stream.WriteAsync(content, ct);
    }

    private static async Task<JsonElement> ReadAsync(Stream stream, CancellationToken ct)
    {
        byte[] prefix = new byte[4];
        await stream.ReadExactlyAsync(prefix, ct);
        byte[] body = new byte[BinaryPrimitives.ReadInt32BigEndian(prefix)];
        await stream.ReadExactlyAsync(body, ct);
        using var json = JsonDocument.Parse(body);
        return json.RootElement.Clone();
    }
}
