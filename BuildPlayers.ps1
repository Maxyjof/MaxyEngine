# Build isolated Player variants once for the editor. Never recompile during a game export.
param([Parameter(Mandatory)][string]$Destination, [switch]$SelfContained)
$ErrorActionPreference = 'Stop'
$destinationPath = [IO.Path]::GetFullPath($Destination)
$runtime = $SelfContained.IsPresent.ToString().ToLowerInvariant()
$assets = Join-Path $destinationPath 'Players/Assets'
New-Item -ItemType Directory -Force "$assets/Shaders","$assets/DebugWeb" | Out-Null
Copy-Item "$PSScriptRoot/src/Maxy.Player/DebugWeb/index.html" "$assets/DebugWeb" -Force
foreach ($shader in 'probe.comp','screen.comp','denoise.comp','compose.comp','geometry.comp','hardware.frag','software.frag') {
    Copy-Item "$PSScriptRoot/src/Maxy.Graphics.Vulkan/Shaders/$shader.spv" "$assets/Shaders" -Force
}
foreach ($variant in 'Core','Network','Web','NetworkWeb') {
    $net = $variant.Contains('Network').ToString().ToLowerInvariant()
    $web = $variant.Contains('Web').ToString().ToLowerInvariant()
    $cache = Join-Path $PSScriptRoot "work/player-packages/$runtime/$variant"
    $target = New-Item -ItemType Directory -Force -Path "$destinationPath/Players/$variant"
    dotnet publish "$PSScriptRoot/src/Maxy.Player/Maxy.Player.csproj" -c Release -r win-x64 -m:2 -nr:false --artifacts-path $cache --self-contained $runtime -p:MaxyExternalShaders=true -p:MaxyExternalWeb=true -p:MaxyNetwork=$net -p:MaxyWeb=$web -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o "$cache/out"
    if ($LASTEXITCODE) { throw "Player package failed: $variant" }
    Copy-Item -LiteralPath "$cache/out/Maxy.Player.exe" -Destination $target.FullName -Force
}
