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
        Console.WriteLine("PASS scoped firewall inputs, verified virtual display policy and bounded transfer inbox with rollback on failure.");
    }

    private static async Task MustFail<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }
}
