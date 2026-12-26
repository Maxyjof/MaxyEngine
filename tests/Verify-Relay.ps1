#Requires -Version 7.0
# Run after dotnet build src/Maxy.Relay -c Release, or pass a Native AOT build using -Relay.
param([string]$Relay = "$PSScriptRoot/../src/Maxy.Relay/bin/Release/net10.0/Maxy.Relay.exe")
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Relay).Path
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/../src/Maxy.Relay").Path
$ready = Join-Path $root ("obj/relay check " + [guid]::NewGuid().ToString("N") + ".txt")
$children = [Collections.Generic.List[Diagnostics.Process]]::new()
$sockets = [Collections.Generic.List[Net.Sockets.UdpClient]]::new()

function Start-RelayTestProcess([string] $File, [string[]] $Arguments) {
    $info = [Diagnostics.ProcessStartInfo]::new($File)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($arg in $Arguments) { $info.ArgumentList.Add($arg) }
    $proc = [Diagnostics.Process]::Start($info)
    $children.Add($proc)
    return $proc
}

function New-RelayTestSocket {
    $udp = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback, 0))
    $sockets.Add($udp)
    $udp.Client.ReceiveTimeout = 2500
    return $udp
}

function Send-RelayPacket($Udp, $To, [string]$Message) {
    $bytes = [Text.Encoding]::UTF8.GetBytes($Message)
    if ($Udp.Send($bytes, $bytes.Length, $To) -ne $bytes.Length) { throw 'Short UDP send.' }
}

function Receive-RelayPacket($Udp, [string]$Expected) {
    $sender = [Net.IPEndPoint]::new([Net.IPAddress]::Any, 0)
    $actual = [Text.Encoding]::UTF8.GetString($Udp.Receive([ref]$sender))
    if ($actual -cne $Expected) { throw "Incorrect data. Expected $Expected but received $actual" }
    return $sender
}

try {
    foreach ($invalid in @(
        @('--port','0'), @('--port','100','--listen','100'), @('--port','1','--capacity','65'),
        @('--port','1','--host','0.0.0.0','--lan'), @('--port','1','--host','203.0.113.8','--lan'),
        @('--port','1','--host','192.168.1.1'), @('--port','1','--host','10.0.0.255','--lan')
    )) {
        $bad = Start-RelayTestProcess $exe $invalid
        if (!$bad.WaitForExit(5000) -or $bad.ExitCode -ne 2) { throw "Invalid arguments accepted: $invalid" }
    }
    'PASS limits and upstream address policy'
    $server = New-RelayTestSocket
    $one = New-RelayTestSocket
    $two = New-RelayTestSocket
    $three = New-RelayTestSocket
    $parent = Start-RelayTestProcess (Join-Path $PSHOME 'pwsh.exe') @('-NoProfile','-Command','Start-Sleep -Seconds 40')
    $process = Start-RelayTestProcess $exe @('--host','127.0.0.1','--port',$server.Client.LocalEndPoint.Port,
        '--listen','0','--ready',$ready,'--capacity','2','--idle-seconds','2','--parent-pid',$parent.Id)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (!(Test-Path -LiteralPath $ready)) {
        if ($process.HasExited) { throw $process.StandardError.ReadToEnd() }
        if ($timer.Elapsed.TotalSeconds -gt 10) { throw 'Missing readiness signal.' }
        Start-Sleep -Milliseconds 10
    }
    $raw = [IO.File]::ReadAllText($ready)
    if ($raw -cnotmatch '\A[1-9][0-9]{0,4}\z' -or [int]$raw -gt 65535) { throw 'Invalid ready signal.' }
    $endpoint = [Net.IPEndPoint]::new([Net.IPAddress]::Loopback, [int]$raw)
    Send-RelayPacket $one $endpoint 'player-1'
    $first = Receive-RelayPacket $server 'player-1'
    Send-RelayPacket $two $endpoint 'player-2'
    $second = Receive-RelayPacket $server 'player-2'
    if ($first.Equals($second)) { throw 'Relay merged two client identities.' }
    Send-RelayPacket $server $second 'reply-b'
    Send-RelayPacket $server $first 'reply-a'
    if (!(Receive-RelayPacket $one 'reply-a').Equals($endpoint) -or
        !(Receive-RelayPacket $two 'reply-b').Equals($endpoint)) { throw 'Unexpected response source.' }
    Send-RelayPacket $one $endpoint 'still-1'
    if (!(Receive-RelayPacket $server 'still-1').Equals($first)) { throw 'Unstable upstream identity.' }
    'PASS two distinct client endpoints, stable mapping and reverse-order replies'
    Send-RelayPacket $three $endpoint 'full'
    Send-RelayPacket $two $endpoint ('z' * 2049)
    if ($server.Client.Poll(250000, [Net.Sockets.SelectMode]::SelectRead)) { throw 'Capacity or size limit failed.' }
    Start-Sleep -Milliseconds 2050
    Send-RelayPacket $three $endpoint 'available'
    $third = Receive-RelayPacket $server 'available'
    Send-RelayPacket $server $third 'reply-c'
    if (!(Receive-RelayPacket $three 'reply-c').Equals($endpoint)) { throw 'Unexpected post-expiry response.' }
    'PASS capacity, oversize rejection and idle expiration'
    $parent.Kill()
    if (!$process.WaitForExit(5000) -or $process.ExitCode -ne 0) { throw 'Parent shutdown failed.' }
    $log = $process.StandardOutput.ReadToEnd()
    if ($log -notmatch 'STOP forwarded=7 dropped=2 expired=2') { throw "Unexpected counters. $log" }
    $probe = [Net.Sockets.UdpClient]::new($endpoint)
    $probe.Dispose()
    'PASS parent shutdown, counters and listener release'
}
finally {
    foreach ($udp in $sockets) { $udp.Dispose() }
    foreach ($proc in $children) {
        if (!$proc.HasExited) { $proc.Kill(); $proc.WaitForExit() }
        $proc.Dispose()
    }
    if (Test-Path -LiteralPath $ready) { Remove-Item -LiteralPath $ready }
}
