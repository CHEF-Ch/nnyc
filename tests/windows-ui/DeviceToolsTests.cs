using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using NnycHost;

internal static class DeviceToolsTests
{
    internal static async Task RunAsync()
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("nnyc-tools-test-");
        string share = folder.CreateSubdirectory("shared").FullName;
        string statePath = Path.Combine(folder.FullName, "state.json");
        try
        {
            string state = "off";
            using var hostCertificate = CreateCertificate("host");
            using var clientCertificate = CreateCertificate("pad");
            using var unrelated = CreateCertificate("unpaired");
            WritePairingState(statePath, clientCertificate, "true");
            string libraryFolder = folder.CreateSubdirectory("screensavers").FullName;
            const string testImage = "test-screen.png";
            using (var picture = new Bitmap(64, 36))
            {
                using (var paint = Graphics.FromImage(picture)) paint.Clear(Color.Coral);
                picture.Save(Path.Combine(libraryFolder, testImage), System.Drawing.Imaging.ImageFormat.Png);
            }
            string? lastSession = null;
            using var server = new DeviceToolsServer(IPAddress.Loopback, share, (operation, session, _) =>
            {
                lastSession = session;
                state = operation switch
                {
                    "privacy-test" => "trial",
                    "privacy-keep" or "privacy-on-lock" => "on",
                    "privacy-off" or "privacy-end" => "off",
                    _ => state
                };
                return Task.FromResult(state);
            }, new X509Certificate2(hostCertificate), peer => DeviceToolsIdentity.IsPairedClient(statePath, peer),
                port: 0, screensavers: new PrivacyScreensavers(libraryFolder));
            int port = server.Port;
            string pin = hostCertificate.GetCertHashString(HashAlgorithmName.SHA256);
            async Task<JsonElement> Request(object request) => await RequestAsync(port, pin, clientCertificate, request);
            Check(IsOk(await Request(new { operation = "list" })), "paired client can list without another approval");
            await CheckRejectedAsync(port, pin, unrelated);
            await CheckRejectedAsync(port, pin, null);
            var repeated = new { cert = clientCertificate.ExportCertificatePem(), enabled = "true" };
            File.WriteAllText(statePath, JsonSerializer.Serialize(new {
                root = new { named_devices = new[] { repeated, repeated } }
            }));
            var before = File.ReadAllBytes(statePath);
            string report = DeviceToolsIdentity.PairingReport(statePath);
            Check(report.Contains("2 条记录（重复）") && !report.Contains("BEGIN CERTIFICATE") &&
                before.SequenceEqual(File.ReadAllBytes(statePath)), "read-only duplicate certificate diagnostics");
            await CheckRejectedAsync(port, pin, clientCertificate);
            WritePairingState(statePath, clientCertificate, "false");
            Check(DeviceToolsIdentity.PairingReport(statePath).Contains("含已停用"), "disabled client diagnostics");
            await CheckRejectedAsync(port, pin, clientCertificate);
            WritePairingState(statePath, clientCertificate, "true");
            Check(!IsOk(await Request(new { operation = "download", name = "../other" })),
                "parent path must be rejected");
            Check((await Request(new { operation = "privacy-test" })).GetProperty("state").GetString() == "trial",
                "privacy preview is authorized");
            Check((await Request(new { operation = "privacy-off" })).GetProperty("state").GetString() == "off",
                "privacy recovery is reachable");
            string session = Guid.NewGuid().ToString();
            Check((await Request(new { operation = "privacy-on-lock", session })).GetProperty("state").GetString() == "on" &&
                lastSession == session, "privacy lock request carries the controller session");
            Check(IsOk(await Request(new { operation = "privacy-lock-off", session })), "privacy lock can be toggled");
            Check((await Request(new { operation = "privacy-end", session })).GetProperty("state").GetString() == "off" &&
                lastSession == session, "stream end is dispatched separately from closing the privacy screen");
            Check(!IsOk(await Request(new { operation = "privacy-thumbnail", name = "../" + testImage })),
                "thumbnails stay within the screensaver library");
            foreach (string name in new[] { "", testImage })
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                using var connection = await ConnectAsync(port, pin, clientCertificate, deadline.Token);
                await WriteAsync(connection, new { operation = "privacy-thumbnail", name }, deadline.Token);
                JsonElement reply = await ReadAsync(connection, deadline.Token);
                Check(IsOk(reply), "thumbnail response");
                byte[] jpeg = new byte[reply.GetProperty("size").GetInt32()];
                await connection.ReadExactlyAsync(jpeg, deadline.Token);
                using var preview = new Bitmap(new MemoryStream(jpeg));
                Check(preview.Width == 320 && preview.Height == 180, "preview dimensions");
                Color sampled = preview.GetPixel(30, 30);
                Check(name.Length == 0 ? sampled.R < 60 : sampled.R > 210,
                    "preview shows the actual default or selected image");
            }

            byte[] payload = [1, 3, 4, 9];
            string sha256 = Convert.ToHexString(SHA256.HashData(payload));
            const string target = "测试.txt";
            using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
            using (var connection = await ConnectAsync(port, pin, clientCertificate, deadline.Token))
            {
                await WriteAsync(connection, new { operation = "upload", name = target, size = payload.Length, sha256 }, deadline.Token);
                Check(IsOk(await ReadAsync(connection, deadline.Token)), "upload permission");
                await connection.WriteAsync(payload, deadline.Token);
                Check(IsOk(await ReadAsync(connection, deadline.Token)), "upload completion");
            }
            Check(!IsOk(await Request(new { operation = "upload", name = target, size = payload.Length, sha256 })),
                "duplicate upload cannot overwrite");
            using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
            using (var connection = await ConnectAsync(port, pin, clientCertificate, deadline.Token))
            {
                await WriteAsync(connection, new { operation = "download", name = target }, deadline.Token);
                var metadata = await ReadAsync(connection, deadline.Token);
                Check(IsOk(metadata) && metadata.GetProperty("sha256").GetString() == sha256, "download metadata");
                byte[] received = new byte[metadata.GetProperty("size").GetInt32()];
                await connection.ReadExactlyAsync(received, deadline.Token);
                Check(payload.SequenceEqual(received), "payload round-trip");
            }
            await CheckNestedShareAsync(folder, share, target, port, pin, clientCertificate);
            await CheckUnavailableShareAsync(folder);
            try
            {
                _ = await RequestAsync(port, new string('A', 64), clientCertificate, new { operation = "status" });
                throw new Exception("Accepted a wrong TLS certificate pin");
            }
            catch (AuthenticationException) { }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
        Console.WriteLine("PASS Sunshine pairing reuse, disabled/missing/unpaired client rejection, upload/download, multi-level browsing, host pinning, privacy dispatch and previews.");
    }

    private static async Task CheckNestedShareAsync(DirectoryInfo fixture, string share, string fileName,
        int port, string pin, X509Certificate2 certificate)
    {
        const string projects = "项目";
        const string nested = "项目/资料";
        string directory = Directory.CreateDirectory(Path.Combine(share, projects, "资料")).FullName;
        Directory.CreateDirectory(Path.Combine(share, projects, "空文件夹"));
        byte[] contents = [5, 8, 13];
        File.WriteAllBytes(Path.Combine(directory, fileName), contents);
        for (int index = 0; index < DeviceToolsServer.ListingPageSize + 1; index++)
            File.WriteAllText(Path.Combine(directory, $"page-{index:D2}.txt"), index.ToString());
        async Task<JsonElement> Request(object request) => await RequestAsync(port, pin, certificate, request);
        Task<JsonElement> List(string? path, int offset = 0) => Request(new { operation = "list", directory = path, offset });

        var legacy = await Request(new { operation = "list" });
        Check(legacy.GetProperty("files").EnumerateArray().Single().GetProperty("name").GetString() == fileName,
            "legacy listing only shows root files");
        var root = await List(null);
        Check(root.GetProperty("entries")[0].GetProperty("name").GetString() == projects &&
            root.GetProperty("entries")[0].GetProperty("kind").GetString() == "directory", "root folders appear before files");
        var subfolders = await List(projects);
        Check(subfolders.GetProperty("entries").GetArrayLength() == 2 &&
            (await List("项目/空文件夹")).GetProperty("entries").GetArrayLength() == 0, "subfolders and empty folders");
        var first = await List(nested);
        int nextOffset = first.GetProperty("nextOffset").GetInt32();
        var last = await List(nested, nextOffset);
        Check(nextOffset == DeviceToolsServer.ListingPageSize &&
            last.GetProperty("nextOffset").ValueKind == JsonValueKind.Null &&
            last.GetProperty("entries").EnumerateArray().Any(entry => entry.GetProperty("name").GetString() == fileName),
            "a later page includes the UTF-8 nested file");

        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
        using (var connection = await ConnectAsync(port, pin, certificate, deadline.Token))
        {
            await WriteAsync(connection, new { operation = "download-nested", directory = nested, name = fileName }, deadline.Token);
            var reply = await ReadAsync(connection, deadline.Token);
            Check(IsOk(reply) && reply.GetProperty("sha256").GetString() == Convert.ToHexString(SHA256.HashData(contents)),
                "nested download reports the hash of the file at the selected location");
            byte[] received = new byte[reply.GetProperty("size").GetInt32()];
            await connection.ReadExactlyAsync(received, deadline.Token);
            Check(contents.SequenceEqual(received), "nested download returns the selected file instead of its root namesake");
        }

        string outside = fixture.CreateSubdirectory("outside-share").FullName;
        File.WriteAllBytes(Path.Combine(outside, fileName), contents);
        string junction = Path.Combine(share, "linked-folder");
        using var create = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = $"/d /c mklink /j \"{junction}\" \"{outside}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true
        }) ?? throw new Exception("Cannot start junction fixture");
        await create.WaitForExitAsync();
        Check(create.ExitCode == 0, "create temporary junction");
        try
        {
            Check((await List(null)).GetProperty("entries").GetArrayLength() == 2 &&
                !IsOk(await List("linked-folder")) &&
                !IsOk(await Request(new { operation = "download-nested", directory = "linked-folder", name = fileName })),
                "junction excluded from listing and nested download");
            Check(!IsOk(await List("项目/../outside-share")) &&
                !IsOk(await List(nested, -1)), "out-of-scope folder and invalid page rejected");
        }
        finally { Directory.Delete(junction); }
    }

    private static async Task CheckUnavailableShareAsync(DirectoryInfo fixture)
    {
        using var hostCertificate = CreateCertificate("host-unavailable");
        using var clientCertificate = CreateCertificate("pad-unavailable");
        string statePath = Path.Combine(fixture.FullName, "unavailable-state.json");
        WritePairingState(statePath, clientCertificate, "true");
        string pin = hostCertificate.GetCertHashString(HashAlgorithmName.SHA256);
        string library = fixture.CreateSubdirectory("unavailable-library").FullName;

        DeviceToolsServer Serve(string shareFolder) => new(IPAddress.Loopback, shareFolder,
            (operation, _, _) => Task.FromResult(operation == "privacy-test" ? "trial" : "off"),
            new X509Certificate2(hostCertificate), peer => DeviceToolsIdentity.IsPairedClient(statePath, peer),
            port: 0, screensavers: new PrivacyScreensavers(library));
        async Task<JsonElement> Ask(DeviceToolsServer server, object request) =>
            await RequestAsync(server.Port, pin, clientCertificate, request);

        // A missing share folder must not stop authenticated tools, privacy or the embedded tunnel.
        string missing = Path.Combine(fixture.FullName, "detached", "shared");
        using (var server = Serve(missing))
        {
            Check(IsOk(await Ask(server, new { operation = "status" })),
                "authenticated tools start without a share folder");
            Check((await Ask(server, new { operation = "privacy-test" })).GetProperty("state").GetString() == "trial",
                "privacy still dispatches without a share folder");
            Check(!Directory.Exists(missing), "startup does not create the share folder");
            JsonElement firstListing = await Ask(server, new { operation = "list", offset = 0 });
            Check(IsOk(firstListing) && firstListing.GetProperty("entries").GetArrayLength() == 0,
                "the first file operation creates the missing share folder on demand");
            Check(Directory.Exists(missing), "the share folder exists only after a file operation asked for it");
        }

        // A path that is not a directory must report a clear error rather than a generic failure.
        string blocked = Path.Combine(fixture.FullName, "blocked-share");
        File.WriteAllText(blocked, "not a directory");
        using (var server = Serve(blocked))
        {
            Check(IsOk(await Ask(server, new { operation = "status" })), "tools start when the share path is a file");
            foreach (object request in new object[]
                {
                    new { operation = "list", offset = 0 },
                    new { operation = "upload", name = "blocked.txt", size = 1, sha256 = new string('a', 64) },
                    new { operation = "download", name = "blocked.txt" }
                })
            {
                JsonElement reply = await Ask(server, request);
                Check(!IsOk(reply) && reply.GetProperty("error").GetString() == HostText.Get("ShareFolderUnavailable"),
                    "an unusable share folder reports the share folder error");
            }
            Check(File.ReadAllText(blocked) == "not a directory", "an unusable share path is left untouched");
        }

        // A reparse point in place of the root is refused instead of being followed outside the folder.
        string outside = fixture.CreateSubdirectory("outside-root").FullName;
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "outside");
        string junction = Path.Combine(fixture.FullName, "linked-root");
        using (var create = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = $"/d /c mklink /j \"{junction}\" \"{outside}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true
        }) ?? throw new Exception("Cannot start junction fixture"))
        {
            await create.WaitForExitAsync();
            Check(create.ExitCode == 0, "create temporary root junction");
        }
        try
        {
            using var server = Serve(junction);
            Check(IsOk(await Ask(server, new { operation = "status" })),
                "tools start when the share root is a reparse point");
            JsonElement reply = await Ask(server, new { operation = "list", offset = 0 });
            Check(!IsOk(reply) && reply.GetProperty("error").GetString() == HostText.Get("ShareFolderUnavailable") &&
                !reply.ToString().Contains("secret.txt", StringComparison.Ordinal),
                "a reparse-point share root is rejected without browsing through it");
            Check(Directory.Exists(outside) && File.Exists(Path.Combine(outside, "secret.txt")),
                "the reparse target is left alone");
        }
        finally { Directory.Delete(junction, false); }
    }

    private static X509Certificate2 CreateCertificate(string name)
    {
        using RSA rsa = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var issued = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        return new X509Certificate2(issued.Export(X509ContentType.Pfx), (string?)null, X509KeyStorageFlags.UserKeySet);
    }

    private static void WritePairingState(string path, X509Certificate2 certificate, string enabled) =>
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            root = new { named_devices = new[] { new { cert = certificate.ExportCertificatePem(), enabled } } }
        }));

    private static async Task CheckRejectedAsync(int port, string pin, X509Certificate2? certificate)
    {
        try
        {
            _ = await RequestAsync(port, pin, certificate, new { operation = "list" });
            throw new Exception("An unpaired or disabled client could use device tools.");
        }
        catch (Exception e) when (e is IOException or AuthenticationException) { }
    }

    private static bool IsOk(JsonElement response) => response.GetProperty("ok").GetBoolean();
    private static void Check(bool ok, string action)
    {
        if (!ok) throw new Exception($"Device tools: {action}");
    }

    private static async Task<JsonElement> RequestAsync(int port, string pin, X509Certificate2? certificate, object request)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var stream = await ConnectAsync(port, pin, certificate, timeout.Token);
        await WriteAsync(stream, request, timeout.Token);
        return await ReadAsync(stream, timeout.Token);
    }

    private static async Task<SslStream> ConnectAsync(int port, string pin, X509Certificate2? certificate, CancellationToken token)
    {
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, token);
            var stream = new SslStream(client.GetStream(), false, (_, cert, _, _) => cert != null &&
                Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())) == pin);
            try
            {
                await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "localhost",
                    LocalCertificateSelectionCallback = (_, _, _, _, _) => certificate!,
                    ClientCertificates = certificate == null ? null : new X509CertificateCollection { certificate }
                }, token);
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
