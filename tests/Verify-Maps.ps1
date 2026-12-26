#Requires -Version 7.0
# Run after a Release build. This test only starts its own loopback server and two Players.
param(
    [string]$OutputDirectory,
    [string]$PlayerPath, [string]$ServerPath, [string]$ModulePath
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$sample = "$root/samples/Sandbox"
$temp = New-Item -ItemType Directory "$PSScriptRoot/Maxy.Networking.MapChecks/obj/$([Guid]::NewGuid().ToString('N'))"
$bin = New-Item -ItemType Directory "$temp/Bin"
if (!$ModulePath) { $ModulePath = "$sample/bin/Release/net10.0/Sandbox.dll" }
Copy-Item -LiteralPath $ModulePath -Destination $bin
Copy-Item "$sample/Game.maxy","$sample/Main.scene" -Destination $temp
$garden = Get-Content "$temp/Main.scene" -Raw | ConvertFrom-Json
$garden.Items = @($garden.Items | Where-Object { $_.Name -notlike '海岸*' -and $_.Name -notlike '山谷*' })
$garden | ConvertTo-Json -Depth 30 | Set-Content "$temp/Garden.scene"
$player = if ($PlayerPath) { $PlayerPath } else { "$root/src/Maxy.Player/bin/Release/net10.0/win-x64/Maxy.Player.exe" }
$server = if ($ServerPath) { $ServerPath } else { "$root/src/Maxy.Server/bin/Release/net10.0/Maxy.Server.exe" }
$processes = @()
try {
    $hostProcess = Start-Process -FilePath $server -WindowStyle Hidden -ArgumentList @(
        '--project', ('"' + $temp + '"'), '--ready', ('"' + $temp + '/ready"'),
        '--maps','Main,Garden,Garden,Garden','--map-ticks','80','--parent-pid',$PID
    ) -PassThru -RedirectStandardError "$temp/server.err" -RedirectStandardOutput "$temp/server.log"
    $processes += $hostProcess
    for ($i = 0; $i -lt 200 -and !(Test-Path "$temp/ready") -and !$hostProcess.HasExited; $i++) { Start-Sleep -Milliseconds 50 }
    if (!(Test-Path "$temp/ready")) { throw "Server failed. $(Get-Content "$temp/server.err")" }
    $port = Get-Content "$temp/ready"
    foreach ($index in 1,2) {
        $processes += Start-Process -FilePath $player -WindowStyle Hidden -PassThru -ArgumentList @(
            '--project', ('"' + $temp + '"'), '--verify-dir', ('"' + $temp + '"'),
            '--verify','--join','127.0.0.1','--port',$port,'--player-index',$index,
            '--players','2','--expect-players','2','--parent-pid',$PID
        )
    }
    foreach ($index in 1,2) {
        if (!$processes[$index].WaitForExit(45000) -or $processes[$index].ExitCode) { throw "Player $index failed. See $temp" }
        $n = (Get-Content "$temp/network-$index.json" -Raw | ConvertFrom-Json).network
        if (!$n.connected -or !$n.mapReady -or $n.map -ne 'Garden' -or $n.mapRevision -lt 2 -or $n.players.Count -ne 2) {
            throw "Player $index did not switch maps. See $temp"
        }
        if ($n.mapPrefetchHits -lt 1) { throw "Player $index missed every prefetch. See $temp" }
        "PASS player $index reached $($n.map) revision $($n.mapRevision) tick $($n.tick), prefetch hits $($n.mapPrefetchHits)"
    }
    if ($OutputDirectory) {
        $out = New-Item -ItemType Directory -Force $OutputDirectory
        Copy-Item "$temp/network-*" -Destination $out
    }
}
finally {
    foreach ($p in $processes) { if (!$p.HasExited) { $p.Kill(); $p.WaitForExit() }; $p.Dispose() }
}
