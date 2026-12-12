using NnycHost;
using System.Net;
using System.Diagnostics;
using System.Text.RegularExpressions;

// Opt-in hardware check against an already paired tablet, never auto-approve a new client.
internal static class TunnelAcceptance
{
    internal static async Task RunAsync(string serial, string mode)
    {
        const string pkg="io.github.chefch.nnyc.debug";
        async Task<string> Adb(string args,string? input=null) {
            var start=new ProcessStartInfo(Path.GetFullPath("AndroidDev/sdk/platform-tools/adb.exe"),"-s "+serial+" "+args) {
                UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true,
                RedirectStandardInput=input!=null, RedirectStandardError=true
            };
            using var p=Process.Start(start)!;
            if(input!=null) {await p.StandardInput.WriteLineAsync(input); p.StandardInput.Close();}
            string text=await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            if(p.ExitCode!=0) throw new IOException("ADB command failed.");
            return text;
        }
        Task<string> Test(string action)=>Adb($"shell am instrument -w -e mode {action} {pkg}.test/com.limelight.TunnelAcceptance");
        var identity=Regex.Match(await Test("identity"),@"identity=([0-9A-F]{64})").Groups[1].Value;
        if(identity.Length!=64) throw new Exception("Pad identity unavailable");
        string fingerprint=SunshinePairingApi.GetFingerprint();
        Console.WriteLine("PASS read local public identities");
        using var network=ManagedNetwork.Current;
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(mode=="endurance" ? 200 : 130));
        await network.StartAsync(ManagedNetwork.Discovery,deadline.Token);
        Console.WriteLine("PASS started managed host with "+network.Members.Length+" grants");
        network.DirectAddress=HostAddresses.Read().First(o=>o.Address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork).Address;
        if (mode=="revoke-test") {
            var member=network.Members.Single(m=>m.Client==identity);
            await network.RemoveAsync(member,deadline.Token);
            if(network.Members.Any(m=>m.Client==identity)) throw new Exception("Member retained after removal");
            Console.WriteLine("PASS removed tablet grant and restarted core");
            mode="revoked";
        }
        var state=DeviceToolsIdentity.SunshineStatePath();
        var share=Path.Combine(AppContext.BaseDirectory, "pad-acceptance-empty");
        DeviceToolsServer ForPad(IPAddress address) => new DeviceToolsServer(address,share,
            (op,session,token)=>Task.FromResult("off"),DeviceToolsIdentity.LoadHostCertificate(),
            peer=>peer.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256)==identity &&
                DeviceToolsIdentity.IsPairedClient(state,peer));
        using var tools=ForPad(IPAddress.Loopback);
        using var lan=mode=="combined" ? ForPad(network.DirectAddress!) : null;
        await using var ticket=mode is "join" or "handoff" or "combined" ?
            await network.InviteAsync(fingerprint, deadline.Token, mode=="combined" ? network.DirectAddress : null) : null;
        await Adb($"shell \"run-as {pkg} sh -c 'cat > cache/validation-invite'\"",ticket==null?fingerprint:Convert.ToBase64String(HostCode.Render(ticket.Code,4)));
        Console.WriteLine("PASS staged private inputs");
        var test=Test(mode);
        string last="";
        while(!test.IsCompleted) {
            if(mode!="combined" && ticket!=null && network.Waiting(ticket)==identity[..12] && !ticket.Approved) {
                ticket.MarkApproved();
                Console.WriteLine("PASS verified existing Pad and approved");
            }
            string now=await network.StatusAsync(deadline.Token);
            if(now!=last) Console.WriteLine(last=now);
            await Task.Delay(1000,deadline.Token);
        }
        var result=Regex.Match(await test,@"stage=([-\w]+)").Groups[1].Value;
        Console.WriteLine(result);
        if(mode=="combined" && (ticket==null || ticket.Approved || network.Waiting(ticket)!=identity[..12]))
            throw new Exception("Expected an authenticated request with no new grant");
        if(!result.StartsWith("PASS-"+mode,StringComparison.Ordinal)) throw new Exception("Pad acceptance failed");
        if (mode == "endurance") {
            // Treat a running but badly degraded video stream as a test failure.
            var samples = Regex.Matches(result, @"frames-(\d+)-received-(\d+)-lost-(\d+)-elapsedMs-(\d+)");
            if (samples.Count != 2 || int.Parse(samples[0].Groups[4].Value) < 60000)
                throw new Exception("Missing sustained stream and reconnect samples");
            foreach (Match sample in samples) {
                var received = long.Parse(sample.Groups[2].Value);
                var lost = long.Parse(sample.Groups[3].Value);
                if (lost * 20 > received + lost) throw new Exception("More than 5% of video frames missing");
            }
            Console.WriteLine("PASS sustained playback and direct reconnect within the 5% frame loss limit");
        }
        Console.WriteLine(await network.StatusAsync(deadline.Token));
    }
}
