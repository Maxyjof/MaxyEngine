#Requires -Version 7.0
# Run after Develop.ps1 -BuildOnly. All requests target a freshly launched loopback Player.
param(
    [string]$Player = "$PSScriptRoot/../src/Maxy.Player/bin/Release/net10.0/win-x64/Maxy.Player.exe",
    [string]$Project = "$PSScriptRoot/../src/Maxy.Studio/bin/Release/net10.0/win-x64/Projects/Sandbox"
)
$ErrorActionPreference = 'Stop'
$projectPath = (Resolve-Path -LiteralPath $Project).Path
$playerPath = (Resolve-Path -LiteralPath $Player).Path
$original = (Get-FileHash -LiteralPath "$projectPath/Main.scene").Hash
$token = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
$port = Get-Random -Minimum 18000 -Maximum 30000
$base = "http://127.0.0.1:$port"
$headers = @{ Authorization = "Bearer $token" }
function Start-TestPlayer([bool]$enabled) {
    $info = [Diagnostics.ProcessStartInfo]::new($playerPath)
    $info.WindowStyle = 'Hidden'
    $info.UseShellExecute = $false
    $info.Environment['MAXY_DEBUG_TOKEN'] = $token
    $info.ArgumentList.Add('--project')
    $info.ArgumentList.Add($projectPath)
    $info.ArgumentList.Add('--debug-port')
    $info.ArgumentList.Add("$port")
    if ($enabled) { $info.ArgumentList.Add('--debug-web') }
    [Diagnostics.Process]::Start($info)
}
function Close-TestPlayer($process) {
    if (!$process.HasExited) {
        if (!$process.CloseMainWindow() -or !$process.WaitForExit(3500)) {
            $process.Kill()
            $process.WaitForExit()
        }
    }
    $process.Dispose()
}
function Get-DebugState {
    Invoke-RestMethod -Uri "$base/api/state" -Headers $headers -NoProxy -TimeoutSec 4
}
function Send-TestRequest($path, $body, $status) {
    $reply = Invoke-WebRequest -Uri "$base/api/$path" -Method Post -Body ($body | ConvertTo-Json -Compress) -Headers $headers -NoProxy -ContentType 'application/json' -SkipHttpErrorCheck -TimeoutSec 4
    if ($reply.StatusCode -ne $status) { throw "Unexpected status $($reply.StatusCode) for $path" }
}
$playerProcess = Start-TestPlayer $false
try {
    Start-Sleep -Seconds 2
    if ($playerProcess.HasExited) { throw 'Player failed to start' }
    $socket = [Net.Sockets.TcpClient]::new()
    try {
        try { $socket.Connect('127.0.0.1',$port) } catch [Net.Sockets.SocketException] {}
        if ($socket.Connected) { throw 'Listener active without --debug-web' }
    } finally { $socket.Dispose() }
    "PASS no listener without --debug-web"
} finally { Close-TestPlayer $playerProcess }

$playerProcess = Start-TestPlayer $true
try {
    $state = $null
    for ($i = 0; $i -lt 15; $i++) {
        if ($playerProcess.HasExited) { throw 'Player closed before debugging' }
        try { $state = Get-DebugState } catch { Start-Sleep -Milliseconds 200 }
        if ($state.frame -ge 3) { break }
        Start-Sleep -Milliseconds 200
    }
    if ($state.frame -lt 3 -or !$state.objects.Count -or $state.fps -le 0) { throw 'Missing live scene or frame stats' }
    $page = Invoke-WebRequest "$base/" -NoProxy
    if (!$page.Content.Contains('/api/') -or $page.Content.Contains($token)) { throw 'Invalid embedded debug UI' }
    $denied = Invoke-WebRequest "$base/api/state" -NoProxy -SkipHttpErrorCheck
    if ($denied.StatusCode -ne 401) { throw 'Anonymous API access should fail' }
    "PASS embedded page, authenticated live state, $($state.objects.Count) objects, $($state.fps) FPS"
    Send-TestRequest pause @{paused=$true} 200
    if (!(Get-DebugState).paused) { throw 'Pause failed' }
    $node = $state.objects[0]
    $old = ($node.components.fields | Where-Object key -eq x).value
    $updated = [math]::Round($old + 0.25, 3)
    Send-TestRequest edit @{id=$node.id;key='x';value=$updated} 200
    Send-TestRequest edit @{id=$node.id;key='x';value=20000} 400
    Send-TestRequest edit @{id=$node.id;key='notAField';value=1} 400
    $after = Get-DebugState
    $position = ($after.objects[0].components.fields | Where-Object key -eq x).value
    if ([math]::Abs($position - $updated) -gt 0.001 -or $after.logs.Count -lt 3) { throw 'Temporary edit or log failed' }
    Send-TestRequest pause @{paused=$false} 200
    Start-Sleep -Milliseconds 250
    $resumed = Get-DebugState
    if ($resumed.paused -or $resumed.frame -le $after.frame) { throw 'Resume failed' }
    "PASS pause, live edit x=$position, reject invalid value and unknown field, log, resume"
} finally { Close-TestPlayer $playerProcess }
if ((Get-FileHash -LiteralPath "$projectPath/Main.scene").Hash -ne $original) { throw 'Project scene changed on disk' }
'PASS project scene unchanged'
