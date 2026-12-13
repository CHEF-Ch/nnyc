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
        if (mode=="share-switch") {
            // USB-only fixture. Leave the real host, listening ports and share selection untouched.
            var fixture=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,
                Guid.NewGuid().ToString("N"),"pad-share-fixture"));
            string from=fixture.CreateSubdirectory("before").FullName;
            string to=fixture.CreateSubdirectory("after").FullName;
            var settings=new ShareFolderSettings(fixture.FullName);
            if(!settings.Save(from)) throw new IOException();
            DeviceToolsServer? target=null;
            Task<string> Select(string path,CancellationToken token) {
                token.ThrowIfCancellationRequested();
                if(path!=to || !settings.Save(path)) throw new InvalidDataException();
                target!.UpdateFolder(path,false);
                return Task.FromResult(path);
            }
            string stateFile=DeviceToolsIdentity.SunshineStatePath();
            using (target=new DeviceToolsServer(IPAddress.Loopback,from,(_,_,_)=>Task.FromResult("off"),
                DeviceToolsIdentity.LoadHostCertificate(),
                peer=>peer.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256)==identity &&
                    DeviceToolsIdentity.IsPairedClient(stateFile,peer),port:0,changeFolder:Select)) {
                await Adb($"reverse --no-rebind tcp:48091 tcp:{target.Port}");
                try {
                    await Adb($"shell \"run-as {pkg} sh -c 'cat > cache/validation-invite'\"",fingerprint);
                    string outcome=Regex.Match(await Test(mode),@"stage=([-\w]+)").Groups[1].Value;
                    if(outcome!="PASS-share-switch" || settings.Load()!=to || target.Folder!=to)
                        throw new Exception("Pad switch failed: "+outcome);
                    string sample=Directory.EnumerateFiles(to,"probe-*.bin").Single();
                    if(new FileInfo(sample).Length!=131071 || Directory.EnumerateFiles(from).Any())
                        throw new IOException("Unexpected upload destination");
                    File.Delete(sample);
                    Console.WriteLine("PASS tablet share menu, saved choice, upload, download, exact bytes and history.");
                } finally { await Adb("reverse --remove tcp:48091"); }
            }
            return;
        }
        if (mode=="tools-status") {
            var address=HostAddresses.Read().First(o=>o.PhysicalLan &&
                o.Address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork).Address;
            await Adb($"shell \"run-as {pkg} sh -c 'cat > cache/validation-invite'\"",fingerprint+" "+address);
            var stage=Regex.Match(await Test(mode),@"stage=([-\w]+)").Groups[1].Value;
            if(stage!="PASS-tools-status") throw new Exception("Device tools status failed: "+stage);
            Console.WriteLine("PASS authenticated status and privacy menu on the running host.");
            return;
        }
        if (mode=="privacy") {
            // Isolate control-plane probes from the real desktop: offscreen covers only, no lock or share changes.
            var address=HostAddresses.Read().First(o=>o.PhysicalLan &&
                o.Address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork).Address;
            var clock=Stopwatch.StartNew();
            int renewals=0, attempts=0;
            bool ended=false, expired=false;
            var statePath=DeviceToolsIdentity.SunshineStatePath();
            var bounds=new Rectangle(-12000,-12000,80,80);
            using var curtain=new PrivacyCurtain(new PrivacyScreensavers(
                Path.Combine(AppContext.BaseDirectory,"fixture-screens")), virtualDisplays: () => [bounds]);
            using var timer=new System.Windows.Forms.Timer { Interval=500 };
            timer.Tick+=(_,_)=>curtain.CheckLease();
            timer.Start();
            using var probe=new DeviceToolsServer(IPAddress.Loopback, null,
                async (operation,session,token) => {
                    long now=clock.ElapsedMilliseconds/1000;
                    if (operation=="privacy-renew" && ++attempts<=3) {
                        Console.WriteLine($"{now}s rejected renewal {attempts}");
                        throw new InvalidOperationException("Probe unavailable");
                    }
                    if(operation is "privacy-on" or "privacy-on-lock") {
                        if(!Guid.TryParse(session,out _)) throw new InvalidOperationException();
                        operation="privacy-on"; // Never lock the test desktop.
                    }
                    string state=await curtain.DispatchAsync(operation,session,token);
                    if (operation=="privacy-renew") {
                        renewals++;
                        expired |= state!="on" || !Application.OpenForms.Cast<Form>()
                            .Any(form=>form.Bounds==bounds && form.Visible);
                    }
                    if (operation=="privacy-end") ended=state=="off";
                    Console.WriteLine($"{now}s {operation} {state}");
                    return state;
                },DeviceToolsIdentity.LoadHostCertificate(),
                peer=>peer.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256)==identity &&
                    DeviceToolsIdentity.IsPairedClient(statePath,peer),port:0);
            await Adb($"reverse --no-rebind tcp:48091 tcp:{probe.Port}");
            string response;
            try {
                await Adb($"shell \"run-as {pkg} sh -c 'cat > cache/validation-invite'\"",fingerprint+" "+address);
                response=await Test(mode);
            } finally { await Adb("reverse --remove tcp:48091"); }
            string stage=Regex.Match(response,@"stage=([-\w]+)").Groups[1].Value;
            Console.WriteLine($"{stage} renewals={renewals} expired={expired} ended={ended}");
            if(!stage.StartsWith("PASS-privacy") || renewals<10 || expired || !ended)
                throw new Exception("Pad privacy lease check failed");
            return;
        }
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
