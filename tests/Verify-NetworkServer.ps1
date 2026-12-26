#Requires -Version 7.0
# Run after a Release build, or use -Server to exercise a published Native AOT binary.
# Optionally pass -ClientBin <managed Server output> to run two actual clients (pwsh on .NET 10+).
# Add -Relay <Maxy.Relay.exe> to route both clients through a local relay.
param(
    [string]$Server = "$PSScriptRoot/../src/Maxy.Server/bin/Release/net10.0/Maxy.Server.exe",
    [string]$ClientBin,
    [string]$Relay
)
if ($Relay -and !$ClientBin) { throw '-Relay requires -ClientBin.' }
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Server).Path
$folder = Join-Path (Split-Path $PSScriptRoot -Parent) ('src/Maxy.Server/obj/server check ' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $folder | Out-Null
$children = [System.Collections.Generic.List[Diagnostics.Process]]::new()

function Start-CheckProcess([string]$File, [string[]]$Arguments) {
    $info = [Diagnostics.ProcessStartInfo]::new($File)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($arg in $Arguments) { $info.ArgumentList.Add($arg) }
    $task = [Diagnostics.Process]::Start($info)
    $children.Add($task)
    return $task
}

function Wait-ServerPort([Diagnostics.Process]$Process, [string]$File) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (!(Test-Path -LiteralPath $File)) {
        if ($Process.HasExited) { throw "Server failed before readiness: $($Process.StandardError.ReadToEnd())" }
        if ($timer.Elapsed.TotalSeconds -gt 10) { throw 'Server did not signal readiness.' }
        Start-Sleep -Milliseconds 10
    }
    $raw = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($File))
    if ($raw -cnotmatch '\A[1-9][0-9]{0,4}\z' -or [int]$raw -gt 65535) { throw 'Invalid ready file.' }
    return [int]$raw
}

function Test-PortFree([int]$Port) {
    $probe = [Net.Sockets.UdpClient]::new()
    try {
        $probe.ExclusiveAddressUse = $true
        $probe.Client.Bind([Net.IPEndPoint]::new([Net.IPAddress]::Loopback, $Port))
        return $true
    }
    catch [Net.Sockets.SocketException] {
        if ($_.Exception.SocketErrorCode -notin 'AddressAlreadyInUse','AccessDenied') { throw }
        return $false
    }
    finally { $probe.Dispose() }
}

try {
    foreach ($invalid in @(@('--players','17'), @('--players','0'), @('--port','65536'), @('--ticks','0'), @('--room','--lan'))) {
        $bad = Start-CheckProcess $exe $invalid
        if (!$bad.WaitForExit(10000) -or $bad.ExitCode -ne 2) { throw "Expected usage error for $invalid" }
    }
    'PASS invalid arguments rejected'

    $file = Join-Path $folder 'ready port.txt'
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $serverProcess = Start-CheckProcess $exe @('--port','0','--room','Maxy','--players','16','--ready',$file,'--ticks','60')
    $port = Wait-ServerPort $serverProcess $file
    if (Test-PortFree $port) { throw 'Ready file published without an active UDP listener.' }
    if (!$serverProcess.WaitForExit(10000) -or $serverProcess.ExitCode -ne 0) { throw 'Timed server failed.' }
    $log = $serverProcess.StandardOutput.ReadToEnd()
    if ($log -notmatch "READY 127\.0\.0\.1:$port players=16 hz=60" -or $log -notmatch 'STOP tick=60 players=0' -or $timer.Elapsed.TotalMilliseconds -lt 950) {
        throw "Expected 60 paced ticks in an empty room. $log"
    }
    if (!(Test-PortFree $port)) { throw 'Timed server retained its UDP socket.' }
    'PASS readiness, UDP binding, 60 paced ticks and socket release'

    $owner = Start-CheckProcess (Join-Path $PSHOME 'pwsh.exe') @('-NoProfile','-Command','Start-Sleep -Seconds 30')
    $second = Join-Path $folder 'second.txt'
    $linked = Start-CheckProcess $exe @('--parent-pid',"$($owner.Id)",'--ready',$second,'--port',"$port",'--players','2')
    if ((Wait-ServerPort $linked $second) -ne $port -or $linked.HasExited) { throw 'Explicit port failed.' }
    if ($ClientBin) {
        if ([Environment]::Version.Major -lt 10) { throw 'Use pwsh with .NET 10+ when loading the managed client.' }
        foreach ($assembly in 'Maxy.Core','LiteNetLib','Maxy.Networking') {
            Add-Type -LiteralPath (Join-Path $ClientBin "$assembly.dll")
        }
        $destination = $port
        if ($Relay) {
            $relayFile = Join-Path $folder 'relay.txt'
            $via = Start-CheckProcess (Resolve-Path -LiteralPath $Relay).Path @('--parent-pid',"$($owner.Id)",'--ready',$relayFile,'--port',"$port")
            $destination = Wait-ServerPort $via $relayFile
        }
        $clients = @()
        try {
            foreach ($i in 1,2) {
                $clients += [Maxy.Networking.GameClient]::new('127.0.0.1',$destination,'Maxy',0,0)
            }
            $joining = [Diagnostics.Stopwatch]::StartNew()
            do {
                foreach ($client in $clients) {
                    $direction = [Numerics.Vector2]::Zero
                    if ($client.Players.Count -eq 2) {
                        $pawn = $client.Players | Where-Object Id -EQ $client.Owner
                        $direction = [Numerics.Vector2]::new(-[Math]::Sign($pawn.Position.X),0)
                    }
                    $client.Step($direction,$client.Players.Count -eq 2)
                }
                if ($joining.Elapsed.TotalSeconds -gt 8) { throw 'Two clients failed to converge on pickup.' }
                Start-Sleep -Milliseconds 16
            } until ($clients[0].Connected -and $clients[1].Connected -and
                     !$clients[0].CoinAvailable -and !$clients[1].CoinAvailable)
            if ($clients[0].Owner -eq $clients[1].Owner) { throw 'Duplicate player ownership.' }
            foreach ($client in $clients) {
                if ($client.Players.Count -ne 2 -or ($client.Players | Measure-Object Score -Sum).Sum -ne 1) {
                    throw 'Incorrect roster or duplicate pickup.'
                }
            }
            $winner = ($clients[0].Players | Where-Object Score -EQ 1).Id
            if ($winner -ne ($clients[1].Players | Where-Object Score -EQ 1).Id) { throw 'Divergent winner.' }
            "PASS two managed clients, movement, single pickup award, relay=$([bool]$Relay)"
        }
        finally { foreach ($client in $clients) { $client.Dispose() } }
    }
    $owner.Kill()
    if ($Relay -and (!$via.WaitForExit(5000) -or $via.ExitCode -ne 0)) { throw 'Relay did not exit.' }
    if (!$linked.WaitForExit(5000) -or $linked.ExitCode -ne 0 -or !(Test-PortFree $port)) {
        throw 'Server did not stop cleanly with its owner.'
    }
    'PASS port reuse and shutdown after parent exit'
}
finally {
    foreach ($task in $children) {
        if (!$task.HasExited) { $task.Kill(); $task.WaitForExit() }
        $task.Dispose()
    }
    foreach ($name in 'ready port.txt','second.txt','relay.txt') {
        $path = Join-Path $folder $name
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    [IO.Directory]::Delete($folder)
}
