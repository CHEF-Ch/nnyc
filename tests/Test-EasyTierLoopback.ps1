#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$CoreFolder,
    [string]$TempRoot = [IO.Path]::GetTempPath()
)

$ErrorActionPreference = 'Stop'
$runtime = (Resolve-Path -LiteralPath $CoreFolder).Path
$core = Join-Path $runtime 'easytier-core.exe'
$cli = Join-Path $runtime 'easytier-cli.exe'
if (!(Test-Path -LiteralPath $core -PathType Leaf) -or !(Test-Path -LiteralPath $cli -PathType Leaf)) {
    throw 'Pass an EasyTier Windows runtime containing both easytier-core.exe and easytier-cli.exe.'
}
$parent = (Get-Item -LiteralPath $TempRoot).FullName.TrimEnd('\')
$fixture = New-Item -ItemType Directory -Path (Join-Path $parent ('nnyc-easytier-loopback-' + [guid]::NewGuid().ToString('N')))
$loopback = [Net.IPAddress]::Loopback
$hostIp = '10.138.238.1'
$clientIp = '10.138.238.2'
$network = 'nnyc-test-' + [guid]::NewGuid().ToString('N')
$secret = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$timeout = [TimeSpan]::FromSeconds(6)
$processes = [Collections.Generic.List[Diagnostics.Process]]::new()
$sockets = [Collections.Generic.List[IDisposable]]::new()

function Start-TestCore([string]$Role, [int]$RpcPort, [string]$Config) {
    $path = Join-Path $fixture.FullName "$Role.toml"
    [IO.File]::WriteAllText($path, $Config)
    $start = [Diagnostics.ProcessStartInfo]::new($core)
    $start.WorkingDirectory = $runtime
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($value in @('--rpc-portal', "127.0.0.1:$RpcPort", '--config-file', $path)) {
        $start.ArgumentList.Add($value)
    }
    $process = [Diagnostics.Process]::Start($start)
    $processes.Add($process)
    $process.BeginOutputReadLine()
    $process.BeginErrorReadLine()
    $process
}

function Write-TestConfig([string]$Role, [string]$Address, [string]$Listeners, [string]$Routes) {
    @"
instance_name = "$Role"
ipv4 = "$Address/24"
listeners = [$Listeners]
stun_servers = []
stun_servers_v6 = []
[network_identity]
network_name = "$network"
network_secret = "$secret"
$Routes
[flags]
no_tun = true
bind_device = false
private_mode = true
p2p_only = true
enable_ipv6 = false
"@
}

function Get-ReservedTcpPorts([int]$Count) {
    $reservations = [Collections.Generic.List[Net.Sockets.TcpListener]]::new()
    try {
        for ($i = 0; $i -lt $Count; $i++) {
            $reservation = [Net.Sockets.TcpListener]::new($loopback, 0)
            $reservations.Add($reservation)
            $reservation.Start()
            $reservation.LocalEndpoint.Port
        }
    } finally {
        foreach ($reservation in $reservations) { $reservation.Stop() }
    }
}

$tcpReceiver = [Net.Sockets.TcpListener]::new($loopback, 0)
try {
    $tcpReceiver.Start()
    $tcpTarget = $tcpReceiver.LocalEndpoint.Port
    $udpReceiver = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new($loopback, 0))
    $sockets.Add($udpReceiver)
    $udpTarget = $udpReceiver.Client.LocalEndPoint.Port
    $ingress, $hostRpc, $clientRpc, $tcpBind = Get-ReservedTcpPorts 4
    $udpReservation = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new($loopback, 0))
    try { $udpBind = $udpReservation.Client.LocalEndPoint.Port }
    finally { $udpReservation.Dispose() }
    $routes = @"
[[peer]]
uri = "tcp://127.0.0.1:$ingress"
[[port_forward]]
proto = "tcp"
bind_addr = "127.0.0.1:$tcpBind"
dst_addr = "$($hostIp):$tcpTarget"
[[port_forward]]
proto = "udp"
bind_addr = "127.0.0.1:$udpBind"
dst_addr = "$($hostIp):$udpTarget"
"@
    $hostProcess = Start-TestCore 'nnyc-test-host' $hostRpc (Write-TestConfig 'nnyc-test-host' $hostIp ('"tcp://127.0.0.1:' + $ingress + '"') '')
    $clientProcess = Start-TestCore 'nnyc-test-client' $clientRpc (Write-TestConfig 'nnyc-test-client' $clientIp '' $routes)
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    $route = $null
    do {
        if ($hostProcess.HasExited -or $clientProcess.HasExited) { throw 'A test core exited before route readiness.' }
        $result = & $cli --rpc-portal "127.0.0.1:$clientRpc" --output json peer list 2>$null
        if (!$LASTEXITCODE -and $result) {
            $route = ($result | ConvertFrom-Json) | Where-Object { $_.ipv4 -eq $hostIp -and $_.cost -eq 'p2p' }
        }
        if (!$route) { Start-Sleep -Milliseconds 200 }
    } while (!$route -and $deadline.Elapsed.TotalSeconds -lt 15)
    if (!$route) { throw 'The two loopback cores did not establish a direct route.' }
    "PASS direct EasyTier route ($($route.tunnel_proto))"

    $tcp = [Net.Sockets.TcpClient]::new()
    $sockets.Add($tcp)
    $null = $tcp.ConnectAsync($loopback, $tcpBind).WaitAsync($timeout).GetAwaiter().GetResult()
    $tcpEcho = $tcpReceiver.AcceptTcpClientAsync().WaitAsync($timeout).GetAwaiter().GetResult()
    $sockets.Add($tcpEcho)
    $tcp.ReceiveTimeout = 6000
    $tcpEcho.ReceiveTimeout = 6000
    $payload = [Security.Cryptography.RandomNumberGenerator]::GetBytes(256)
    $back = [byte[]]::new($payload.Length)
    $tcp.GetStream().Write($payload, 0, $payload.Length)
    $tcpEcho.GetStream().ReadExactly($back, 0, $back.Length)
    $tcpEcho.GetStream().Write($back, 0, $back.Length)
    $tcp.GetStream().ReadExactly($back, 0, $back.Length)
    if ([Convert]::ToHexString($back) -cne [Convert]::ToHexString($payload)) { throw 'TCP echo bytes differ.' }
    'PASS TCP no-TUN forwarding'

    $udp = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new($loopback, 0))
    $sockets.Add($udp)
    $udp.Connect($loopback, $udpBind)
    $payload = [Security.Cryptography.RandomNumberGenerator]::GetBytes(1200)
    $null = $udp.Send($payload, $payload.Length)
    $packet = $udpReceiver.ReceiveAsync().WaitAsync($timeout).GetAwaiter().GetResult()
    $null = $udpReceiver.Send($packet.Buffer, $packet.Buffer.Length, $packet.RemoteEndPoint)
    $back = $udp.ReceiveAsync().WaitAsync($timeout).GetAwaiter().GetResult().Buffer
    if ([Convert]::ToHexString($back) -cne [Convert]::ToHexString($payload)) { throw 'UDP echo bytes differ.' }
    'PASS UDP no-TUN forwarding'
} finally {
    foreach ($socket in $sockets) { $socket.Dispose() }
    $tcpReceiver.Stop()
    foreach ($process in $processes) {
        if (!$process.HasExited) { Stop-Process -InputObject $process -ErrorAction SilentlyContinue }
        $null = $process.WaitForExit(3000)
        $process.Dispose()
    }
    $checked = Get-Item -LiteralPath $fixture.FullName
    if ($checked.Parent.FullName.TrimEnd('\') -eq $parent -and
        $checked.Name -match '^nnyc-easytier-loopback-[0-9a-f]{32}$' -and
        -not ($checked.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $checked.FullName -Recurse -Force
    }
}
