using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using NnycHost;

internal static class HostFeatureTests
{
    internal static async Task RunAsync()
    {
        if (FirewallAccess.NormalizePeers("172.19.56.46/255.255.255.255\r\n172.26.28.63/255.255.0.0,172.19.56.46") !=
            "172.19.56.46,172.26.0.0/16" || FirewallAccess.NormalizePeers("fd00::42/64") != "fd00::/64")
            throw new Exception("Firewall scopes were not normalized consistently with Windows readback.");
        foreach (string invalid in new[] { "", "Any", "LocalSubnet", "0.0.0.0/0", "::/0", "172.26.28.63/255.0.255.0", "Name=Other" })
            await MustFail<ArgumentException>(() => Task.FromResult(FirewallAccess.NormalizePeers(invalid)));
        await MustFail<ArgumentException>(() => Task.FromResult(FirewallAccess.NormalizePeers("fd00::42",
            System.Net.Sockets.AddressFamily.InterNetwork)));

        const string campus = "192.0.2.20,192.0.2.30";
        if (FirewallAccess.MergeCampusPeers("", campus) != campus ||
            FirewallAccess.MergeCampusPeers("198.51.100.11;192.0.2.20/32", campus) !=
            "198.51.100.11,192.0.2.20,192.0.2.30")
            throw new Exception("The campus preset did not preserve and deduplicate existing peers.");
        await MustFail<ArgumentException>(() => Task.FromResult(FirewallAccess.MergeCampusPeers("Any", campus)));

        var knownRoute = EasyTierRoute.Create("et_23_abcd", "Wintun Userspace Tunnel",
            System.Net.IPAddress.Parse("10.144.144.7"), 24);
        if (knownRoute?.Subnet != "10.144.144.0/24" ||
            EasyTierRoute.Create("Tailscale", "Wintun Userspace Tunnel", System.Net.IPAddress.Parse("10.144.144.7"), 24) != null ||
            EasyTierRoute.Create("EasyTier", "Wintun Userspace Tunnel", System.Net.IPAddress.Parse("10.144.144.7"), 8) != null ||
            EasyTierRoute.Create("EasyTier", "Wintun Userspace Tunnel", System.Net.IPAddress.Parse("8.8.8.8"), 24) != null)
            throw new Exception("EasyTier firewall scope includes a non-EasyTier or public route.");
        string autoQr = HostCode.Pairing(System.Net.IPAddress.Parse("172.18.38.145"), "1234", new string('a', 24),
            new string('b', 64), 2000000000, knownRoute.Address);
        if (!autoQr.Contains("/v3?", StringComparison.Ordinal) || !autoQr.EndsWith("&backup=10.144.144.7:47989", StringComparison.Ordinal))
            throw new Exception("The pairing invitation lacks its EasyTier backup address.");

        await TestEasyTierInvitationAsync();
        await TestEasyTierCredentialClientAsync();

        var pinRequest = new Uri("https://localhost:47990/api/pin");
        foreach (var (status, location) in new (int, Uri?)[] {
            (302, new Uri("/welcome", UriKind.Relative)),
            (303, new Uri("https://localhost:47990/welcome/", UriKind.Absolute)),
            (307, new Uri("/welcome?from=setup", UriKind.Relative)) })
            if (!SetupInstall.IsWelcomeRedirect(pinRequest, status, location))
                throw new Exception($"Expected {location} to be recognized as the welcome redirect.");
        foreach (var (status, location) in new (int, Uri?)[] {
            (200, new Uri("/welcome", UriKind.Relative)), (304, new Uri("/welcome", UriKind.Relative)),
            (302, null), (302, new Uri("/login", UriKind.Relative)),
            (302, new Uri("http://localhost:47990/welcome", UriKind.Absolute)),
            (302, new Uri("https://localhost:47991/welcome", UriKind.Absolute)),
            (302, new Uri("https://name@localhost:47990/welcome", UriKind.Absolute)),
            (302, new Uri("https://example.test:47990/welcome", UriKind.Absolute)) })
            if (SetupInstall.IsWelcomeRedirect(pinRequest, status, location))
                throw new Exception($"Unexpected welcome redirect acceptance: {status} {location}.");

        TestInstallerUpgrade();

        var virtualTarget = Guid.NewGuid();
        var profile = PrivacyDisplayProfile.Build(virtualTarget, new HashSet<Guid> { virtualTarget });
        if (profile["output_name"] != virtualTarget.ToString("B") ||
            profile["dd_configuration_option"] != "ensure_only_display" ||
            profile["dd_config_revert_on_disconnect"] != "enabled")
            throw new Exception("Privacy profile did not preserve the display and restore policy.");
        await MustFail<InvalidOperationException>(() => Task.FromResult(
            PrivacyDisplayProfile.Build(Guid.NewGuid(), new HashSet<Guid> { virtualTarget })));

        DirectoryInfo directory = Directory.CreateTempSubdirectory("nnyc-inbox-test-");
        try
        {
            byte[] data = [1, 2, 3];
            byte[] hash = SHA256.HashData(data);
            Task<string> Receive(string name, long length, byte[] digest, CancellationToken token = default) =>
                TransferInbox.ReceiveAsync(directory.FullName, name, length, digest, new MemoryStream(data), token);

            string received = await Receive("接收测试.txt", data.Length, hash);
            if (!File.ReadAllBytes(received).SequenceEqual(data)) throw new Exception("Received file differed.");
            await MustFail<IOException>(() => Receive("接收测试.txt", data.Length, hash));
            await MustFail<InvalidDataException>(() => Receive(@"..\outside.txt", data.Length, hash));
            await MustFail<InvalidDataException>(() => Receive("COM¹.txt", data.Length, hash));
            await MustFail<EndOfStreamException>(() => Receive("short.txt", data.Length + 1, hash));
            await MustFail<InvalidDataException>(() => Receive("long.txt", data.Length - 1, hash));
            await MustFail<InvalidDataException>(() => Receive("checksum.txt", data.Length, new byte[32]));
            await MustFail<OperationCanceledException>(() => Receive("cancel.txt", data.Length, hash, new CancellationToken(true)));
            if (directory.GetFiles().Length != 1) throw new Exception("A failed transfer left a file behind.");
        }
        finally
        {
            foreach (FileInfo file in directory.GetFiles()) file.Delete();
            directory.Delete();
        }
        Console.WriteLine("PASS scoped firewall inputs, normalized /welcome redirects, verified virtual display policy and bounded transfer inbox with rollback on failure.");
    }

    private static async Task TestEasyTierInvitationAsync()
    {
        const string token = "0a0a0a0a0a0a0a0a0a0a0a0a";
        const string peer = "tcp://bridge.example:11010";
        const string relay = "udp://[2001:db8::1]:11011";
        string cert = string.Concat(Enumerable.Repeat("ab", 32));
        string credential = new string('A', 43);
        string Invite(string seed = peer, string? backup = relay, string client = "10.138.239.2",
            string host = "10.138.239.1", string? key = null, string pin = "0387", string network = "nnyc-fixture") =>
            HostCode.PairingWithEasyTier(IPAddress.Parse(host), pin, token, cert, 1796245200, network,
                IPAddress.Parse(client), key ?? credential, seed, backup);

        string expected = $"nnyc://10.138.239.1:47989/v4?pin=0387&request={token}&cert={cert}&expires=1796245200" +
            $"&network=nnyc-fixture&client=10.138.239.2&credential={credential}&peer={peer}";
        var combined = HostCode.PairingWithEasyTier(IPAddress.Parse("10.138.239.1"), "0387", token, cert,
            1796245200, "nnyc-fixture", IPAddress.Parse("10.138.239.2"), credential, peer, relay,
            IPAddress.Parse("192.168.1.24"));
        if (combined != expected.Replace("/v4?", "/v5?") + $"&relay={relay}&direct=192.168.1.24")
            throw new Exception("Combined invitation differs from the Android test vector.");
        if (Invite() != expected + $"&relay={relay}" || Invite(backup: null) != expected)
            throw new Exception("The EasyTier invitation differs from the Android test vector.");
        if (!Invite(network: new string('n', 50)).Contains("&network=" + new string('n', 50), StringComparison.Ordinal))
            throw new Exception("The EasyTier invitation lacks the complete network label.");

        foreach (string invalid in new[] { peer + "/", peer + "?x=1", peer + "#a", "tcp://user@bridge.example:11010",
            "tcp://bridge.example:65536", "tcp://bridge.example:0", "tcp://bridge.example",
            "tcp://127.1:11010", "tcp://01.2.3.4:11010", "tcp://[::gg]:11010", "wss://bridge.example:11010" })
            await MustFail<ArgumentException>(() => Task.FromResult(Invite(seed: invalid)));
        foreach (string address in new[] { "10.138.239.1", "10.138.239.0", "10.138.239.255", "10.138.240.2", "192.0.2.2" })
            await MustFail<ArgumentException>(() => Task.FromResult(Invite(client: address)));
        await MustFail<ArgumentException>(() => Task.FromResult(Invite(host: "192.0.2.1")));
        await MustFail<ArgumentException>(() => Task.FromResult(Invite(key: new string('A', 42) + "B")));
        await MustFail<ArgumentException>(() => Task.FromResult(Invite(pin: "0387&route=0.0.0.0/0")));
        await MustFail<ArgumentException>(() => Task.FromResult(Invite(seed:
            "tcp://" + string.Concat(Enumerable.Repeat(new string('a', 60) + ".", 5)) + "example:11010")));
    }

    private static async Task TestEasyTierCredentialClientAsync()
    {
        const string id = "b1f0c6de-8a4e-4f33-9b1a-0123456789ab";
        byte[] key = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();
        string padded = Convert.ToBase64String(key);
        string urlSafe = padded.TrimEnd('=').Replace('+', '-').Replace('/', '_');
        string output = $"{{\"credential_id\":\"{id}\",\"credential_secret\":\"{padded}\"}}";
        EasyTierCredential issued = EasyTierCredentialClient.ParseGenerated("\r\n" + output + "\n");
        if (issued.Id != id || issued.Secret != urlSafe)
            throw new Exception("A valid generated credential was not parsed and canonicalized.");
        string invitation = HostCode.PairingWithEasyTier(IPAddress.Parse("10.138.239.1"), "0387",
            new string('a', 24), new string('b', 64), 1796245200, "nnyc-fixture", IPAddress.Parse("10.138.239.2"),
            issued.Secret, "tcp://bridge.example:11010");
        if (!invitation.Contains("&credential=" + urlSafe, StringComparison.Ordinal))
            throw new Exception("The canonicalized credential is not usable in a pairing invitation.");

        foreach (string badId in new[] { "", "bad id", "-option", new string('a', 129), "caf\u00e9" })
            await MustFail<InvalidDataException>(() => Task.FromResult(
                EasyTierCredentialClient.ParseGenerated($"{{\"credential_id\":\"{badId}\",\"credential_secret\":\"{padded}\"}}")));
        foreach (string badKey in new[] { "", "not-base64", new string('A', 42) + "B=", urlSafe,
            Convert.ToBase64String(new byte[31]), Convert.ToBase64String(new byte[33]), padded[..^1] })
            await MustFail<InvalidDataException>(() => Task.FromResult(
                EasyTierCredentialClient.ParseGenerated($"{{\"credential_id\":\"{id}\",\"credential_secret\":\"{badKey}\"}}")));
        foreach (string malformed in new[] { "", "{", "[]", "{}",
            $"{{\"credential_id\":\"{id}\"}}", $"{{\"credential_secret\":\"{padded}\"}}" })
            await MustFail<InvalidDataException>(() => Task.FromResult(
                EasyTierCredentialClient.ParseGenerated(malformed)));

        string cli = Environment.ProcessPath ?? Path.Combine(Environment.SystemDirectory, "ping.exe");
        _ = new EasyTierCredentialClient(cli, new IPEndPoint(IPAddress.Loopback, 11010));
        _ = new EasyTierCredentialClient(cli, new IPEndPoint(IPAddress.IPv6Loopback, 11010));
        foreach (IPAddress remote in new[] { IPAddress.Parse("192.0.2.1"), IPAddress.Parse("10.0.0.1"), IPAddress.Parse("2001:db8::1") })
            await MustFail<ArgumentException>(() => Task.FromResult(
                new EasyTierCredentialClient(cli, new IPEndPoint(remote, 11010))));
        await MustFail<ArgumentException>(() => Task.FromResult(
            new EasyTierCredentialClient(cli, new IPEndPoint(IPAddress.Loopback, 0))));
        await MustFail<ArgumentException>(() => Task.FromResult(
            new EasyTierCredentialClient("easytier-cli.exe", new IPEndPoint(IPAddress.Loopback, 11010))));
    }

    private static void TestInstallerUpgrade()
    {
        DirectoryInfo install = Directory.CreateTempSubdirectory("nnyc-upgrade-test-");
        string destination = Path.Combine(install.FullName, "nnyc-host.exe");
        string staged = Path.Combine(install.FullName, "new.tmp");
        try
        {
            File.WriteAllText(destination, "previous");
            File.WriteAllText(staged, "updated");
            using (FileStream locked = File.Open(destination, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                try
                {
                    SetupInstall.PublishImage(staged, destination);
                    throw new Exception("The exclusively locked image was replaced.");
                }
                catch (IOException error) when (error.Message.Contains(destination, StringComparison.Ordinal)) { }
            }
            if (File.ReadAllText(destination) != "previous" || File.ReadAllText(staged) != "updated")
                throw new Exception("The failed update changed either image.");

            string ping = Path.Combine(Environment.SystemDirectory, "ping.exe");
            File.Copy(ping, destination, overwrite: true);
            using Process running = Process.Start(new ProcessStartInfo(destination, "-n 30 127.0.0.1")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            }) ?? throw new Exception("The running-image fixture did not start.");
            try
            {
                SetupInstall.PublishImage(staged, destination);
                string backup = Directory.GetFiles(Path.Combine(install.FullName, "backup"), "*.bak").Single();
                if (running.HasExited || File.ReadAllText(destination) != "updated" ||
                    !File.ReadAllBytes(backup).SequenceEqual(File.ReadAllBytes(ping)))
                    throw new Exception("The live update did not preserve the running image and publish the replacement.");
            }
            finally
            {
                if (!running.HasExited) running.Kill();
                running.WaitForExit();
            }
        }
        finally { install.Delete(true); }
    }

    private static async Task MustFail<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }
}
