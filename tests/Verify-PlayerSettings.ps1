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

$custom = Test-PlayerSettings 'Custom' '{"TargetFrameRate":30,"MaxRenderHeight":540,"Resizable":false,"AllowFullscreenSwitch":false,"ShowHints":false,"RunInBackground":true,"Width":1280,"Height":720}'
if ($custom.TargetFrameRate -ne 30 -or $custom.target -notmatch '^960,\s*540$' -or
    $custom.CanResize -or $custom.AllowFullscreenSwitch -or $custom.showHints -or !$custom.RunInBackground) {
    throw 'The Player did not apply project settings.'
}
$legacy = Test-PlayerSettings 'Legacy' '{"Width":1280,"Height":800,"ShowHud":true}'
if ($legacy.TargetFrameRate -ne 60 -or $legacy.MaxRenderHeight -ne 1080 -or
    !$legacy.CanResize -or !$legacy.AllowFullscreenSwitch -or !$legacy.showHints -or $legacy.RunInBackground) {
    throw 'Existing project settings did not retain the default player behavior.'
}
Write-Output "PASS Player quality settings and legacy defaults. Mean scheduling intervals $($custom.timerInterval.meanMs) ms and $($legacy.timerInterval.meanMs) ms."
