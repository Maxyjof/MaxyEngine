#Requires -Version 7.0
# Run after Develop.ps1 -BuildOnly. Produces a fresh playable game and network captures.
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$Studio = "$PSScriptRoot/../src/Maxy.Studio/bin/Release/net10.0/win-x64"
)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Choose a new output directory.' }
$target = (New-Item -ItemType Directory $OutputDirectory).FullName
$project = Join-Path $target 'NetworkChest'
$sample = Join-Path $PSScriptRoot '../samples/NetworkChest'
$cli = "$Studio/Tools/Cli/Maxy.Cli.exe"
& $cli new --project $project --editor-root $Studio
if ($LASTEXITCODE) { throw 'CLI creation failed.' }
Copy-Item "$sample/NetworkPrefabs" $project -Recurse
Copy-Item "$sample/Code/Chest.cs" "$project/Code"
Copy-Item "$sample/ChestSession.cs.template" "$project/Code/ChestSession.cs"
dotnet build "$project/Code/Game.csproj" -c Release -m:1 -v:q
if ($LASTEXITCODE) { throw 'Project compilation failed.' }
& $cli validate --project $project
if ($LASTEXITCODE) { throw 'CLI validation failed.' }

$children = @()
try {
    $children += Start-Process -FilePath "$Studio/Tools/Server/Maxy.Server.exe" -WindowStyle Hidden -PassThru -ArgumentList @(
        '--project', ('"' + $project + '"'), '--port', 0, '--ready', ('"' + $target + '/ready"'), '--parent-pid', $PID
    ) -RedirectStandardError "$target/server.err" -RedirectStandardOutput "$target/server.log"
    for ($i=0; $i -lt 200 -and !(Test-Path "$target/ready") -and !$children[0].HasExited; ++$i) { Start-Sleep -Milliseconds 50 }
    if (!(Test-Path "$target/ready")) { throw "Server failed. See $target/server.err" }
    $port = (Get-Content "$target/ready" -Raw).Trim()
    foreach ($index in 1,2) {
        $children += Start-Process -FilePath "$Studio/Tools/Player/Maxy.Player.exe" -WindowStyle Hidden -PassThru -ArgumentList @(
            '--project', ('"' + $project + '"'), '--verify-dir', ('"' + $target + '"'),
            '--verify','--join','127.0.0.1','--port',$port,'--player-index',$index,
            '--players','2','--expect-players','2','--parent-pid',$PID
        )
    }
    foreach ($index in 1,2) {
        if (!$children[$index].WaitForExit(60000) -or $children[$index].ExitCode) { throw "Player $index failed" }
        $state = (Get-Content "$target/network-$index.json" -Raw | ConvertFrom-Json).network
        if (!$state.connected -or $state.peakPlayers -ne 2 -or $state.peakPrefabs -ne 1) { throw "Missing live prefab in Player $index" }
        "PASS Player $index, players=$($state.peakPlayers), prefabs=$($state.peakPrefabs), tick=$($state.tick)"
    }
} finally {
    foreach ($child in $children) {
        if (!$child.HasExited) { $child.Kill(); $child.WaitForExit() }
        $child.Dispose()
    }
}
