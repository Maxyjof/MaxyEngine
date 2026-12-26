#Requires -Version 7.0
# Exercise read-only inspection across a real map transition. Run after Develop.ps1 -BuildOnly.
param(
    [Parameter(Mandatory)][string]$Project,
    [string]$Player = "$PSScriptRoot/../src/Maxy.Player/bin/Release/net10.0/win-x64/Maxy.Player.exe"
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path $Project).Path
if (!(Test-Path "$root/Garden.scene")) { throw 'Expected Main.scene and Garden.scene in a Sandbox project.' }
$server = "$PSScriptRoot/../src/Maxy.Server/bin/Release/net10.0/Maxy.Server.exe"
$dir = [IO.Directory]::CreateTempSubdirectory('Maxy-WebCheck-').FullName
$ready = "$dir/ready"
$children = @()
try {
    $children += Start-Process $server -PassThru -WindowStyle Hidden -ArgumentList @(
        '--project', ('"' + $root + '"'), '--ready', ('"' + $ready + '"'), '--port', '0',
        '--maps', 'Main,Garden', '--map-ticks', '240', '--parent-pid', $PID)
    for ($i=0; $i -lt 200 -and !(Test-Path $ready); $i++) { Start-Sleep -Milliseconds 50 }
    $gamePort = (Get-Content $ready -Raw).Trim()
    $httpPort = Get-Random -Minimum 19000 -Maximum 30000
    $key = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    $info = [Diagnostics.ProcessStartInfo]::new((Resolve-Path $Player).Path)
    $info.WindowStyle = 'Hidden'
    $info.UseShellExecute = $false
    $info.Environment['MAXY_DEBUG_TOKEN'] = $key
    foreach ($arg in '--project',$root,'--join','127.0.0.1','--port',$gamePort,'--debug-web','--debug-port',$httpPort) {
        $info.ArgumentList.Add($arg)
    }
    $children += [Diagnostics.Process]::Start($info)
    $api = "http://127.0.0.1:$httpPort/api"
    $headers = @{Authorization="Bearer $key"}
    foreach ($name in 'Main.scene','Garden.scene') {
        $ok = $false
        for ($i=0; $i -lt 120; $i++) {
            if ($children[1].HasExited) { throw 'Player exited' }
            Start-Sleep -Milliseconds 100
            try { $state = Invoke-RestMethod "$api/state" -NoProxy -TimeoutSec 3 -Headers $headers }
            catch { continue }
            if ($state.scene -eq $name -and $state.objects.name -contains 'P1' -and $state.objects.Count -gt 1) {
                $ok = $true
                break
            }
        }
        if (!$ok -or $state.canPause -or $state.objects.components.fields.readOnly -contains $false) {
            throw "Invalid live state for $name"
        }
        $node = $state.objects[1]
        foreach ($action in 'pause','edit') {
            $body = @{id=$node.id;key='x';value=1;paused=$true} | ConvertTo-Json -Compress
            $response = Invoke-WebRequest "$api/$action" -NoProxy -Method Post -ContentType 'application/json' -Body $body -Headers $headers -SkipHttpErrorCheck
            if ($response.StatusCode -ne 400) { throw "Unexpected $action result" }
        }
        "PASS $name with $($state.objects.Count) objects, read-only, denied pause and edit"
    }
} finally {
    foreach ($child in $children) {
        if (!$child.HasExited -and (!$child.CloseMainWindow() -or !$child.WaitForExit(3000))) { $child.Kill(); $child.WaitForExit() }
        $child.Dispose()
    }
    if (Test-Path -LiteralPath $ready) { Remove-Item -LiteralPath $ready }
    [IO.Directory]::Delete($dir)
}
