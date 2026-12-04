using System.Diagnostics;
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
