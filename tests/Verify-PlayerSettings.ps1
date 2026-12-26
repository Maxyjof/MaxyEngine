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
if ($custom.ReflectionsActive -ne $false -or $lit.ReflectionsActive -ne $false -or
    $custom.UsingHardwareRayTracing -ne $false -or $lit.UsingHardwareRayTracing -ne $false) {
    throw 'Reflections must be opt-in independently of GI.'
}
$software = Test-PlayerSettings 'SoftwareReflections' '{"Width":1280,"Height":720,"MaxRenderHeight":720,"Lighting":{"RealtimeGI":false,"Reflections":true,"HardwareRayTracing":false}}'
$preferred = Test-PlayerSettings 'PreferredReflections' '{"Width":1280,"Height":720,"MaxRenderHeight":720,"Lighting":{"RealtimeGI":false,"Reflections":true,"HardwareRayTracing":true}}'
foreach ($sample in $software, $preferred) {
    if (!$sample.Reflections -or !$sample.ReflectionsActive -or $sample.RealtimeGI -or $sample.ScreenHistoryLength -ne 0 -or
        $sample.NearProbeWrites -ne 0 -or $sample.FarProbeWrites -ne 0 -or $null -eq $sample.SupportsRayQuery) {
        throw 'Player must render reflections without enabling GI.'
    }
}
if ($software.HardwareRayTracing -ne $false -or $software.UsingHardwareRayTracing -ne $false -or
    !$preferred.HardwareRayTracing -or $preferred.UsingHardwareRayTracing -ne $preferred.SupportsRayQuery) {
    throw 'Player chose an unexpected reflection backend.'
}
if ($software.RayInstanceCount -ne 0 -or $software.RayBlasCount -ne 0 -or
    ($preferred.UsingHardwareRayTracing -and ($preferred.RayInstanceCount -lt 2 -or
    $preferred.RayBlasCount -lt 1 -or $preferred.RayBlasCount -gt $preferred.RayInstanceCount))) {
    throw 'Player did not supply object spans to the hardware reflection backend.'
}
foreach ($sample in $custom, $lit, $software, $preferred) {
    if ($sample.VirtualGeometry -ne $false -or $sample.Geometry.Active -ne $false -or $sample.Geometry.ResidentBytes -ne 0) {
        throw 'Disabled geometry streaming must keep ordinary drawing and allocate no page buffers.'
    }
}
$geometry = Test-PlayerSettings 'VirtualGeometry' '{"Width":1280,"Height":720,"MaxRenderHeight":720,"Lighting":{"VirtualGeometry":true,"GeometryError":0,"GeometryPages":8,"RealtimeGI":false,"Shadows":false}}'
$combined = Test-PlayerSettings 'GeometryLighting' '{"Width":1280,"Height":720,"MaxRenderHeight":720,"Lighting":{"VirtualGeometry":true,"GeometryError":1.5,"GeometryPages":64,"RealtimeGI":true,"Reflections":true,"HardwareRayTracing":true}}'
if ($geometry.RealtimeGI -or $geometry.ReflectionsActive -or $geometry.GeometryError -ne 0 -or $geometry.GeometryPages -ne 8 -or
    $combined.GeometryError -ne 1.5 -or $combined.GeometryPages -ne 64 -or !$combined.RealtimeGI -or !$combined.ReflectionsActive -or
    $combined.ScreenHistoryLength -lt 8 -or $combined.NearProbeWrites -lt 16384 -or $combined.FarProbeWrites -lt 16384 -or
    $combined.UsingHardwareRayTracing -ne $combined.SupportsRayQuery) {
    throw 'Geometry settings did not round-trip independently of lighting.'
}
foreach ($sample in $geometry, $combined) {
    $stats = $sample.Geometry
    if (!$sample.VirtualGeometry -or !$sample.SupportsVirtualGeometry -or !$stats.Active -or $stats.Visible -le 0 -or
        $stats.Meshlets -lt $stats.Visible -or $stats.DrawCalls -le 0 -or $stats.Triangles -le 0 -or
        $stats.Triangles -gt $sample.SourceTriangles -or $stats.ResidentPages -gt $sample.GeometryPages -or
        $stats.ResidentBytes -le 0) {
        throw 'Player did not submit valid GPU meshlet commands within budget.'
    }
    Write-Output "PASS Player geometry. GI $($sample.RealtimeGI), $($stats.Triangles)/$($sample.SourceTriangles) triangles, $($stats.DrawCalls) draws, $($stats.Visible)/$($stats.Meshlets) clusters, $($stats.ResidentPages) pages, $($stats.ResidentBytes) bytes, $($sample.PageMisses) misses, $($sample.PageUploads) uploads, $($sample.PageEvictions) evictions, p95 $($sample.meshVulkanAndReadback.p95Ms) ms."
}
if ($geometry.PageMisses -le 0 -or $geometry.PageUploads -le 0 -or $geometry.Geometry.ResidentPages -le 0) {
    throw 'Sandbox did not request and load any fine geometry at zero screen error.'
}
Write-Output "PASS Player reflections. Software p95 $($software.meshVulkanAndReadback.p95Ms) ms. Preferred p95 $($preferred.meshVulkanAndReadback.p95Ms) ms, hardware active $($preferred.UsingHardwareRayTracing), $($preferred.RayInstanceCount) instances, $($preferred.RayBlasCount) BLAS."
Write-Output "PASS Player GI near $($lit.NearProbeWrites), far $($lit.FarProbeWrites), p95 $($lit.meshVulkanAndReadback.p95Ms) ms"
Write-Output "PASS Player quality settings. Mean scheduling intervals $($custom.timerInterval.meanMs) ms and $($lit.timerInterval.meanMs) ms."
