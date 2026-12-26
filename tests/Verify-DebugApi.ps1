#Requires -Version 7.0
# Use an explicitly web-enabled Player and a trusted local Sandbox test project.
param(
    [string]$Player = "$PSScriptRoot/../src/Maxy.Player/bin/Release/net10.0/win-x64/Maxy.Player.exe",
    [string]$Project = "$PSScriptRoot/../src/Maxy.Studio/bin/Release/net10.0/win-x64/Projects/Sandbox",
    [string]$Cli = "$PSScriptRoot/../src/Maxy.Cli/bin/Release/net10.0/Maxy.Cli.exe",
    [string]$Mcp = "$PSScriptRoot/../src/Maxy.Mcp/bin/Release/net10.0/Maxy.Mcp.exe"
)
$ErrorActionPreference = 'Stop'
$port = Get-Random -Minimum 19000 -Maximum 30000
$endpoint = "http://127.0.0.1:$port"
$token = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
$original = (Get-FileHash "$Project/Main.scene").Hash

function Start-DebugChild([string]$file, [string[]]$options) {
    $info = [Diagnostics.ProcessStartInfo]::new((Resolve-Path $file).Path)
    $info.WindowStyle = 'Hidden'
    $info.CreateNoWindow = $true
    $info.UseShellExecute = $false
    $info.RedirectStandardInput = $info.RedirectStandardOutput = $true
    $info.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
    $info.StandardOutputEncoding = [Text.Encoding]::UTF8
    $info.Environment['MAXY_DEBUG_TOKEN'] = $token
    foreach ($opt in $options) { $info.ArgumentList.Add($opt) }
    [Diagnostics.Process]::Start($info)
}
function Stop-DebugChild($child) {
    if (!$child.HasExited) {
        $child.StandardInput.Close()
        if ($child.MainWindowHandle -ne 0) { $null = $child.CloseMainWindow() }
        if (!$child.WaitForExit(2000)) { $child.Kill(); $child.WaitForExit() }
    }
    $child.Dispose()
}
function Invoke-PlayerCli([string[]]$options, [bool]$reject = $false, [string]$address = $endpoint) {
    $child = Start-DebugChild $Cli ($options + @('--endpoint',$address))
    try {
        $json = $child.StandardOutput.ReadToEndAsync().WaitAsync([TimeSpan]::FromSeconds(10)).GetAwaiter().GetResult()
        if ($json.Contains($token)) { throw "Secret in CLI output" }
        $reply = $json | ConvertFrom-Json
        if (!$child.WaitForExit(2000) -or $reply.ok -eq $reject -or ($child.ExitCode -ne 0) -ne $reject) {
            throw "Unexpected CLI result for $($options[0]): $($reply.error)"
        }
        return $reply.data
    } finally { Stop-DebugChild $child }
}
function Invoke-PlayerMcp([bool]$write) {
    $options = @('--player',$endpoint)
    if ($write) { $options += '--player-write' }
    $child = Start-DebugChild $Mcp $options
    $sequence = [ref]0
    function Send-DebugRpc([string]$method, [hashtable]$parameters, [bool]$deny = $false) {
        $sequence.Value++
        $child.StandardInput.WriteLine((@{jsonrpc='2.0';id=$sequence.Value;method=$method;params=$parameters} | ConvertTo-Json -Compress -Depth 10))
        $json = $child.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(10)).GetAwaiter().GetResult()
        if (!$json -or $json.Contains($token)) { throw "Missing or unsafe MCP response" }
        $reply = $json | ConvertFrom-Json
        if ($reply.id -ne $sequence.Value -or ($null -ne $reply.error) -ne $deny -or $reply.result.isError) {
            throw "Unexpected MCP response for $method"
        }
        return $reply.result
    }
    try {
        $null = Send-DebugRpc initialize @{protocolVersion='2025-11-25';capabilities=@{};clientInfo=@{name='Maxy Check';version='1'}}
        $child.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
        $tools = (Send-DebugRpc tools/list @{}).tools
        if ($tools.Count -ne $(if ($write) { 8 } else { 5 }) -or $tools.name -contains 'maxy_save') { throw 'MCP tool scope' }
        $target = @{id=$id;field='x';value=0.75}
        $read = Send-DebugRpc tools/call @{name='maxy_debug_get';arguments=@{id=$id}}
        $obj = $read.content[0].text | ConvertFrom-Json
        if (($obj.components.fields | Where-Object key -eq 'x').value -ne 0.25) { throw 'MCP did not observe CLI edit' }
        if ($write) {
            $null = Send-DebugRpc tools/call @{name='maxy_debug_set';arguments=@{id=$id;field='x';value='0.75'}} $true
        }
        $null = Send-DebugRpc tools/call @{name='maxy_debug_set';arguments=$target} (!$write)
        if ($write) { $null = Send-DebugRpc tools/call @{name='maxy_debug_resume';arguments=@{}} }
    } finally { Stop-DebugChild $child }
}
$game = Start-DebugChild $Player @('--project',(Resolve-Path $Project).Path,'--debug-web','--debug-port',"$port")
try {
    for ($i=0; $i -lt 100; $i++) {
        if ($game.HasExited) { throw 'Player exited' }
        try { if ((Invoke-WebRequest "$endpoint/" -NoProxy -TimeoutSec 2).StatusCode -eq 200) { break } }
        catch { Start-Sleep -Milliseconds 100 }
    }
    $null = Invoke-PlayerCli @('debug-status') $true 'http://example.invalid:8731'
    $null = Invoke-PlayerCli @('debug-status') $true "$endpoint/other"
    $state = Invoke-PlayerCli @('debug-status')
    $items = Invoke-PlayerCli @('debug-tree')
    if ($items.Count -ne $state.count -or !$items.Count) { throw 'Tree mismatch' }
    $id = $items[0].id
    $scripts = Invoke-PlayerCli @('debug-scripts')
    if ($scripts.component.fields.key -contains 'component/Bob/Speed') {
        $script = $scripts | Where-Object { $_.component.fields.key -contains 'component/Bob/Speed' } | Select-Object -First 1
        $null = Invoke-PlayerCli @('debug-set','--id',$script.id,'--field','component/Bob/Speed','--value','1.75')
        $current = Invoke-PlayerCli @('debug-get','--id',$script.id)
        if (($current.components.fields | Where-Object key -eq 'component/Bob/Speed').value -ne 1.75) { throw 'Script edit failed' }
        'PASS live Bob.Speed parameter update'
    }
    "PASS CLI status, $($state.count) objects, scripts, invalid endpoints refused"
    $null = Invoke-PlayerCli @('debug-pause')
    $null = Invoke-PlayerCli @('debug-set','--id',$id,'--field','x','--value','0.25')
    $null = Invoke-PlayerCli @('debug-set','--id',$id,'--field','x','--value','20001') $true
    Invoke-PlayerMcp $false
    Invoke-PlayerMcp $true
    $object = Invoke-PlayerCli @('debug-get','--id',$id)
    if (($object.components.fields | Where-Object key -eq 'x').value -ne 0.75) { throw 'CLI did not observe MCP edit' }
    if ((Invoke-PlayerCli @('debug-status')).paused -or !(Invoke-PlayerCli @('debug-logs'))) { throw 'Resume or logs failed' }
    'PASS CLI pause and edit, MCP readback, read-only denial, opt-in MCP edit, CLI readback and logs'
} finally { Stop-DebugChild $game }
if ((Get-FileHash "$Project/Main.scene").Hash -ne $original) { throw 'Unexpected scene change' }
'PASS project scene unchanged'
