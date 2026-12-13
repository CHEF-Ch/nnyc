using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Runtime.InteropServices;

namespace NnycHost;

// One private network per Windows user. Only a short grant is ever encoded in a QR.
// The replacement is delivered to a paired Sunshine client over mutual TLS.
internal sealed class ManagedNetwork : IDisposable
{
    internal static ManagedNetwork Current { get; private set; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "nnyc", "network"));
    internal static void BeginHostSession()
    {
        if (Current.disposed) Current = new ManagedNetwork(Current.root);
    }
    internal const string Discovery = "tcp://dreamlife.indevs.in:11010";
    private readonly string root;
    private readonly SemaphoreSlim gate = new(1);
    private Process? process;
    private nint job;
    private VideoForwarder? video;
    private EasyTierCredentialClient? cli;
    private string network = "", peer = "";
    private EasyTierPairingInvitation? pending;
    private int slot;
    private string? requester;
    private volatile bool disposed;
    private readonly object sync = new();
    internal sealed record Member(string Client, int Slot, string Id, DateTimeOffset Until);
    private readonly List<Member> members = [];
    internal ManagedNetwork(string directory) => root = directory;
    private string State => Path.Combine(root, "members.json");
    internal bool Enabled => File.Exists(State);
    internal bool Running => process is { HasExited: false };
    internal Member[] Members { get { lock (sync) return members.ToArray(); } }
    internal string Peer => peer;
    internal IPAddress? DirectAddress { get; set; }
    private static IPAddress Address(int n) => IPAddress.Parse("10.138.239." + n);
    private void Save()
    {
        File.WriteAllText(State + ".new", JsonSerializer.Serialize(members));
        File.Move(State + ".new", State, true);
    }

    internal async Task StartAsync(string seed, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (Running) return;
            Stop();
            string core = await Task.Run(() => EasyTierCoreBundle.Prepare(root), token);
            token.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(disposed, this);
            string config = Path.Combine(root, "host.toml");
            if (!File.Exists(config))
            {
                if (Enabled) throw new InvalidDataException("缺少原组网配置，无法恢复。");
                if (!HostCode.ValidPeer(seed)) throw new ArgumentException("请输入 tcp:// 或 udp:// 引导地址和端口。");
                string database = Path.Combine(root, "grants.json").Replace('\\', '/');
                using var key = ECDiffieHellman.Create(ECCurve.CreateFromFriendlyName("curve25519"));
                var keys = key.ExportParameters(true);
                string toml = $$"""
                    instance_name = "nnyc-host"
                    ipv4 = "{{Address(1)}}/24"
                    listeners = ["tcp://0.0.0.0:0", "udp://0.0.0.0:0"]
                    credential_file = "{{database}}"
                    [network_identity]
                    network_name = "nnyc-{{Guid.NewGuid():N}}"
                    network_secret = "{{Convert.ToHexString(RandomNumberGenerator.GetBytes(32))}}"
                    [[peer]]
                    uri = "{{seed}}"
                    [secure_mode]
                    enabled = true
                    local_private_key = "{{Convert.ToBase64String(keys.D!)}}"
                    local_public_key = "{{Convert.ToBase64String(keys.Q.X!)}}"
                    [flags]
                    no_tun = true
                    bind_device = false
                    private_mode = true
                    enable_encryption = true
                    disable_upnp = true
                    enable_ipv6 = false
                    p2p_only = true
                    """;
                File.WriteAllText(config + ".new", toml);
                File.Move(config + ".new", config);
            }
            string[] lines = File.ReadAllLines(config);
            string Field(string key) => lines.First(l => l.StartsWith(key + " = ", StringComparison.Ordinal)).Split('"')[1];
            network = Field("network_name");
            peer = Field("uri");
            members.Clear();
            if (Enabled) members.AddRange(JsonSerializer.Deserialize<Member[]>(File.ReadAllText(State))!
                .Where(m => m.Until > DateTimeOffset.UtcNow));
            var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            var portal = (IPEndPoint)socket.LocalEndpoint;
            socket.Stop();
            var start = new ProcessStartInfo(core)
            {
                WorkingDirectory = root,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            foreach (string a in new[]{"--config-file",config,"--rpc-portal",portal.ToString(),
                "--tcp-whitelist","47984","47989","48010","48091","--udp-whitelist",VideoForwarder.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),"47999","48000"})
                start.ArgumentList.Add(a);
            video = new VideoForwarder();
            process = Process.Start(start) ?? throw new IOException();
            Attach(process);
            _ = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
            _ = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            cli = new EasyTierCredentialClient(Path.Combine(Path.GetDirectoryName(core)!, "easytier-cli.exe"), portal);
            for (int i = 0; ; i++)
            {
                token.ThrowIfCancellationRequested();
                if (!Running) throw new IOException("EasyTier 核心停止，请检查版本和端口。");
                try { await cli.RoutesAsync(token); break; }
                catch (InvalidOperationException) when (i < 25) { await Task.Delay(200, token); }
            }
            Save();
        }
        catch { Stop(); throw; }
        finally { gate.Release(); }
    }

    internal async Task<EasyTierPairingInvitation> InviteAsync(string fingerprint, CancellationToken token, IPAddress? direct = null)
    {
        await gate.WaitAsync(token);
        try
        {
            if (!Running) throw new IOException("请先启动内嵌组网。");
            int next = Enumerable.Range(2, 253).First(i => !members.Any(m => m.Slot == i));
            var ticket = await EasyTierPairingInvitation.CreateAsync(cli!, Address(1), Address(next), network, peer, fingerprint, token, direct);
            lock (sync) { pending = ticket; slot = next; requester = null; }
            return ticket;
        }
        finally { gate.Release(); }
    }

    internal string? Waiting(EasyTierPairingInvitation ticket)
    {
        lock (sync) return pending == ticket && requester != null ? requester[..12] : null;
    }

    internal async Task<object> EnrollAsync(string? request, string client, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            EasyTierPairingInvitation ticket;
            lock (sync)
            {
                ticket = pending ?? throw new InvalidOperationException("邀请不存在");
                if (!Running || request != "nnyc-" + ticket.Request || !ticket.CanEnroll ||
                    (requester != null && requester != client)) throw new InvalidOperationException("请重新扫码");
                requester = client;
                if (!ticket.Approved) return new { ok = true, waiting = true };
                pending = null;
            }
            const int seconds = 365 * 86400;
            var grant = await cli!.IssueAsync(seconds, token);
            var member = new Member(client, slot, grant.Id, DateTimeOffset.UtcNow.AddSeconds(seconds));
            try
            {
                foreach (var old in members.Where(m => m.Client == client).ToArray())
                {
                    await cli.RevokeAsync(old.Id, token);
                    lock (sync) members.Remove(old);
                }
                lock (sync) members.Add(member);
                Save();
            }
            catch
            {
                lock (sync) members.Remove(member);
                await cli.RevokeAsync(grant.Id, CancellationToken.None);
                throw;
            }
            return new { ok = true, direct = DirectAddress?.ToString(), credential = grant.Secret, until = member.Until.ToUnixTimeSeconds() };
        }
        finally { gate.Release(); }
    }

    internal async Task RemoveAsync(Member member, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            if (!Running) throw new IOException();
            if (!members.Contains(member)) throw new InvalidOperationException("成员已更新，请刷新。");
            await cli!.RevokeAsync(member.Id, token);
            lock (sync) members.Remove(member);
            Save();
            Stop(); // drop any still-established tunnels
        }
        finally { gate.Release(); }
        await StartAsync(peer, token);
    }

    internal async Task PauseAsync(CancellationToken token)
    {
        await gate.WaitAsync(token);
        try { Stop(); }
        finally { gate.Release(); }
    }

    internal async Task<string> StatusAsync(CancellationToken token)
    {
        if (!Running) return "未启动。请确认引导节点后点击扫码组网。";
        var routes = await cli!.RoutesAsync(token);
        var lines = Members.Select(m => Address(m.Slot) + " " + routes.GetValueOrDefault(Address(m.Slot).ToString(), "未使用隧道"));
        return string.Join("  ", lines);
    }

    // Windows job closes the child even when the host is terminated unexpectedly.
    [DllImport("kernel32.dll")] private static extern nint CreateJobObjectW(nint attributes, nint name);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(nint job, int type, byte[] info, int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    private void Attach(Process child)
    {
        job = CreateJobObjectW(0, 0);
        var limits = new byte[Environment.Is64BitProcess ? 144 : 112];
        BitConverter.GetBytes(0x2000).CopyTo(limits, 16); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if (job == 0 || !SetInformationJobObject(job, 9, limits, limits.Length) || !AssignProcessToJobObject(job, child.Handle))
            throw new IOException("无法绑定 EasyTier 进程生命周期。");
    }
    private void Stop()
    {
        lock (sync) pending = null;
        video?.Dispose(); video = null;
        if (job != 0) { CloseHandle(job); job = 0; }
        if (process != null)
        {
            try { if (!process.HasExited) process.Kill(); process.WaitForExit(2500); } catch (InvalidOperationException) { }
            process.Dispose(); process = null;
        }
    }
    public void Dispose() { disposed = true; Stop(); }
}
