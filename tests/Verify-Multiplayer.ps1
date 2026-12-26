# Run after Develop.ps1 -BuildOnly. Only launches loopback services owned by Studio.
param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$d = (Resolve-Path "$PSScriptRoot/../src/Maxy.Studio/bin/Release/net10.0/win-x64").Path
$reports = "$d/Verification/Sandbox"
foreach ($route in 'direct','relay','template') {
    $manifest = "$d/Projects/Sandbox/Game.maxy"
    if ($route -eq 'template') {
        $sample = Join-Path "$d/Verification" ([guid]::NewGuid().ToString("N") + "/NetworkGarden")
        & "$d/Tools/Cli/Maxy.Cli.exe" new --project $sample --template multiplayer
        if ($LASTEXITCODE) { throw 'Network template creation failed' }
        # Exercise the shipped scene and add the optional RPC example.
        Copy-Item "$d/Templates/Sandbox/NetworkArena.cs.template" "$sample/Code/NetworkArena.cs"
        dotnet build "$sample/Code/Game.csproj" -c Release -nr:false
        if ($LASTEXITCODE) { throw 'Network example compilation failed' }
        $manifest = "$sample/Game.maxy"
        & "$d/Tools/Cli/Maxy.Cli.exe" validate --project $sample
        if ($LASTEXITCODE) { throw 'Network template validation failed' }
    }
    $argv = @('--verify-network','--project',('"' + $manifest + '"'))
    if ($route -eq 'relay') { $argv += '--relay' }
    $proc = Start-Process "$d/Maxy.exe" -WindowStyle Hidden -ArgumentList $argv -PassThru
    if (!$proc.WaitForExit(90000)) {
        $proc.Kill($true)
        throw "Multiplayer $route timed out"
    }
    if ($proc.ExitCode) { throw "Multiplayer $route failed. See $d/verify-error.log" }
    $winner = $null
    $owners = @()
    $attempts = 0
    foreach ($i in 1,2) {
        $n = (Get-Content "$reports/network-$i.json" -Raw | ConvertFrom-Json).network
        if ($route -eq 'template' -and $n.projectStatus -ne "互动 $($n.pickupAttempts)") {
            throw 'Project RPC counter did not match the local player'
        }
        $owners += $n.owner
        $attempts += $n.pickupAttempts
        $scored = @($n.players | Where-Object score -eq 1)
        if (!$n.connected -or $n.coinAvailable -or $n.peakPlayers -ne 2 -or $n.sentBytes -le 0 -or
            $n.receivedBytes -le 0 -or $scored.Count -ne 1 -or ($winner -and $winner -ne $scored[0].id)) {
            throw "Inconsistent result for $route player $i"
        }
        $winner = $scored[0].id
        "PASS $route client $i tick $($n.tick), $($n.corrections) corrections, $($n.simulatedDrops) simulated drops"
    }
    if ($attempts -lt 1 -or $owners -notcontains $winner -or $owners[0] -eq $owners[1]) { throw 'Invalid contested pickup' }
    "PASS $route $attempts pickup requests, one shared winner"
    if ($OutputDirectory) {
        $out = New-Item -ItemType Directory -Force -Path (Join-Path $OutputDirectory $route)
        Copy-Item "$reports/network-*" -Destination $out
    }
}
