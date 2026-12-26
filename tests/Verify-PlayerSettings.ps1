# Run after Develop.ps1 -BuildOnly on a Windows machine with Vulkan 1.3.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$player = Join-Path $root 'src/Maxy.Player/bin/Release/net10.0/win-x64'
$sandbox = Join-Path $root 'src/Maxy.Studio/bin/Release/net10.0/win-x64/Projects/Sandbox/Bin/Sandbox.dll'
function Test-PlayerSettings([string]$name, [string]$json) {
    $dir = Join-Path $player "Verification/Settings/$name"
    New-Item "$dir/Bin" -ItemType Directory -Force | Out-Null
    Copy-Item -LiteralPath $sandbox -Destination "$dir/Bin"
    Copy-Item -LiteralPath "$root/samples/Sandbox/Game.maxy","$root/samples/Sandbox/Main.scene" -Destination $dir
    Set-Content -LiteralPath "$dir/ProjectSettings.json" -Value $json -Encoding utf8
    $app = Start-Process "$player/Maxy.Player.exe" -WindowStyle Hidden -PassThru -ArgumentList '--verify','--project',('"' + $dir + '"')
    if (!$app.WaitForExit(60000) -or $app.ExitCode) { throw "Player failed in $dir. See $player/Maxy.Player-error.log" }
    Get-Content -LiteralPath "$dir/performance.json" -Raw | ConvertFrom-Json
}

$custom = Test-PlayerSettings 'Custom' '{"Lighting":{"RealtimeGI":false},"TargetFrameRate":30,"MaxRenderHeight":540,"Resizable":false,"AllowFullscreenSwitch":false,"ShowHints":false,"RunInBackground":true,"Width":1280,"Height":720}'
if ($custom.TargetFrameRate -ne 30 -or $custom.target -notmatch '^960,\s*540$' -or
    $custom.CanResize -or $custom.AllowFullscreenSwitch -or $custom.showHints -or !$custom.RunInBackground) {
    throw 'The Player did not apply project settings.'
}
$lit = Test-PlayerSettings 'Cascades' '{"Width":1280,"Height":720,"MaxRenderHeight":720,"Lighting":{"RealtimeGI":true,"SkyPreset":1,"SunElevation":24,"Exposure":1.2}}'
if ($lit.ScreenHistoryLength -lt 8 -or $custom.ScreenHistoryLength -ne 0 -or !$lit.RealtimeGI -or $lit.NearProbeWrites -lt 16384 -or $lit.FarProbeWrites -lt 16384 -or
    $custom.RealtimeGI -or $custom.NearProbeWrites -ne 0 -or $custom.FarProbeWrites -ne 0) {
    throw 'Expected two active GI levels and no probe work in lightweight mode on a compute-capable Vulkan device.'
}
Write-Output "PASS Player GI near $($lit.NearProbeWrites), far $($lit.FarProbeWrites), p95 $($lit.meshVulkanAndReadback.p95Ms) ms"
Write-Output "PASS Player quality settings. Mean scheduling intervals $($custom.timerInterval.meanMs) ms and $($lit.timerInterval.meanMs) ms."
