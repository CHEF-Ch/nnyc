using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace NnycHost;

// Sunshine sends an entire video frame in a burst. The stock no-TUN UDP
// proxy can lose the tail before its Windows receive queue is drained.
// Give each ping source its own buffered, fixed-destination loopback socket.
internal sealed class VideoForwarder : IDisposable
{
    internal const int Port = 48198;
    private readonly UdpClient ingress;
    private readonly CancellationTokenSource stop = new();
    private readonly Task pump;

    internal VideoForwarder()
    {
        ingress = new UdpClient(new IPEndPoint(IPAddress.Loopback, Port));
        pump = RunAsync(stop.Token);
    }

    private async Task RunAsync(CancellationToken token)
    {
        var peers = new Dictionary<IPEndPoint, (UdpClient Socket, Task Worker)>();
        try
        {
            while (!token.IsCancellationRequested)
            {
                UdpReceiveResult ping;
                try { ping = await ingress.ReceiveAsync(token); }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset) { continue; }
                foreach (var pair in peers.Where(p => p.Value.Worker.IsCompleted).ToArray())
                    peers.Remove(pair.Key);
                if (!peers.TryGetValue(ping.RemoteEndPoint, out var entry))
                {
                    if (peers.Count >= 8) continue;
                    var upstream = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                    upstream.Client.ReceiveBufferSize = 2 * 1024 * 1024;
                    upstream.Connect(IPAddress.Loopback, 47998);
                    entry = (upstream, RelayAsync(upstream, ping.RemoteEndPoint, token));
                    peers.Add(ping.RemoteEndPoint, entry);
                }
                try { await entry.Socket.SendAsync(ping.Buffer, token); }
                catch (Exception e) when (e is ObjectDisposedException or SocketException) { }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { }
        finally { foreach (var entry in peers.Values) entry.Socket.Dispose(); }
    }

    private async Task RelayAsync(UdpClient source, IPEndPoint destination, CancellationToken token)
    {
        using (source)
        using (var idle = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            try
            {
                long next = 0;
                while (!token.IsCancellationRequested)
                {
                    idle.CancelAfter(TimeSpan.FromSeconds(25));
                    var packet = await source.ReceiveAsync(idle.Token);
                    // Only pace bursts. No wait between frames and no accumulated delay.
                    while (Stopwatch.GetTimestamp() < next) Thread.SpinWait(32);
                    await ingress.SendAsync(packet.Buffer, destination, token);
                    next = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 6000;
                }
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        ingress.Dispose();
        stop.Dispose();
    }
}
