#Requires -Version 7.0
param(
    [string]$ClientBin = "$PSScriptRoot/../src/Maxy.Server/bin/Release/net10.0",
    [string]$Server = "$ClientBin/Maxy.Server.exe"
)
$ErrorActionPreference = 'Stop'
if ([Environment]::Version.Major -lt 10) { throw 'Use pwsh on .NET 10+.' }
foreach ($assembly in 'Maxy.Core','LiteNetLib','Maxy.Networking') {
    Add-Type -LiteralPath (Join-Path $ClientBin "$assembly.dll")
}
$folder = [IO.Directory]::CreateTempSubdirectory('Maxy-Profile-').FullName
$file = Join-Path $folder 'traffic.json'
$ready = Join-Path $folder 'port'
$start = [Diagnostics.ProcessStartInfo]::new((Resolve-Path -LiteralPath $Server).Path)
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
foreach ($option in '--ticks','180','--ready',$ready,'--profile',$file) { $start.ArgumentList.Add($option) }
$process = $null
$client = $null
try {
    $process = [Diagnostics.Process]::Start($start)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (!(Test-Path -LiteralPath $ready)) {
        if ($process.HasExited -or $timer.Elapsed.TotalSeconds -gt 12) { throw 'Profiler server did not start.' }
        Start-Sleep -Milliseconds 10
    }
    $client = [Maxy.Networking.GameClient]::new('127.0.0.1',[int][IO.File]::ReadAllText($ready),'Maxy',0,0)
    while (!$process.HasExited) {
        $client.Step([Numerics.Vector2]::Zero,$true)
        if ($client.Connected) { $owner = $client.Owner }
        if ($timer.Elapsed.TotalSeconds -gt 20) { throw 'Profiler server failed to stop.' }
        Start-Sleep -Milliseconds 16
    }
    $report = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
    if ($process.ExitCode -ne 0 -or !$owner -or $report.Tick -ne 180 -or $report.Seconds -le 0 -or
        $report.WireSent -le 0 -or $report.WireReceived -le 0) { throw 'Invalid final sample.' }
    foreach ($check in @(
        @('Join', $false, 17, ''), @('Welcome', $true, 33, ''),
        @('Move', $false, 17, 'NetworkPawn'), @('Action', $false, 3, 'NetworkPawn'),
        @('Snapshot', $true, 19, ''), @('Snapshot', $true, 36, 'NetworkPawn')
    )) {
        $name, $outbound, $size, $component = $check
        $row = @($report.Rows | Where-Object { $_.Message -eq $name -and $_.Outbound -eq $outbound -and $_.Component -eq $component })
        if ($row.Count -ne 1 -or $row[0].Count -lt 1 -or $row[0].Bytes -ne $size * $row[0].Count -or
            ($component -and [guid]$row[0].ObjectId -ne $owner)) { throw "Unexpected $name $component counts. $row" }
        "PASS $name $component $($row[0].Count) x $size = $($row[0].Bytes) bytes"
    }
    if ($report.WireSentPerSecond -le 0 -or $report.WireReceivedPerSecond -le 0) { throw 'Missing wire rate.' }
    "PASS tick $($report.Tick), sent $($report.WireSent), received $($report.WireReceived)"
}
finally {
    if ($client) { $client.Dispose() }
    if ($process) {
        if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
        $process.Dispose()
    }
    foreach ($path in $ready,$file) { [IO.File]::Delete($path) }
    [IO.Directory]::Delete($folder)
}
