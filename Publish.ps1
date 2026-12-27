param(
    [string]$Destination = 'artifacts/Maxy-0.3.9',
    [switch]$ProjectsOnly
)

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if (Test-Path -LiteralPath $Destination) {
        throw "Destination already exists. Choose a new -Destination to keep previous builds and scenes intact."
    }
    $Destination = [IO.Path]::GetFullPath($Destination, $PSScriptRoot)
    $scratch = Join-Path $PSScriptRoot ('work/publish-' + [Guid]::NewGuid().ToString('N'))

    function Publish-MaxyModule([string]$Name) {
        $source = Join-Path $PSScriptRoot "samples/$Name"
        $output = Join-Path $scratch $Name
        $project = Join-Path $Destination "Projects/$Name"
        $manifest = Get-Content -LiteralPath "$source/Game.maxy" -Raw | ConvertFrom-Json
        if ($manifest.Module -ne $Name -or $manifest.Scene -ne 'Main.scene') {
            throw "Project manifest does not match $Name"
        }
        dotnet publish "$source/$Name.csproj" -c Release -r win-x64 --self-contained false -p:DebugType=None -o $output
        if ($LASTEXITCODE) { throw "Failed to build $Name" }
        New-Item "$project/Bin" -ItemType Directory -Force | Out-Null
        Copy-Item -LiteralPath "$source/Game.maxy","$source/Main.scene" -Destination $project
        # Share contracts, Vulkan and .NET with the host. Only plugin-private libraries belong here.
        $libraries = @("$Name.dll")
        if ($Name -eq 'CubeRun') { $libraries += 'Maxy.Physics3D.Jolt.dll' }
        if ($Name -in 'CubeRun','PhysicsPlayground') { $libraries += 'JoltPhysicsSharp.dll','joltc.dll' }
        foreach ($library in $libraries) {
            Copy-Item -LiteralPath "$output/$library" -Destination "$project/Bin"
        }
    }

    function Publish-MaxyHost([string]$Name, [string]$ExeName, [string]$Target) {
        $output = Join-Path $scratch $Name
        dotnet publish "src/$Name/$Name.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o $output
        if ($LASTEXITCODE) { throw "Failed to publish $Name" }
        New-Item $Target -ItemType Directory -Force | Out-Null
        Copy-Item -LiteralPath "$output/$ExeName.exe" -Destination $Target
    }

    foreach ($name in 'CubeRun','Sandbox','PhysicsPlayground') { Publish-MaxyModule $name }
    New-Item "$Destination/Projects/Sandbox/Startup.project" -ItemType File | Out-Null
    $template = Join-Path $Destination 'Templates/Sandbox'
    New-Item "$template/Bin" -ItemType Directory -Force | Out-Null
    Copy-Item -LiteralPath "$Destination/Projects/Sandbox/Bin/Sandbox.dll" -Destination "$template/Bin"
    Copy-Item -LiteralPath "$Destination/Projects/Sandbox/Game.maxy" -Destination $template
    Copy-Item -LiteralPath 'samples/Sandbox/Main.scene' "$template/Gallery.scene"
    Copy-Item -LiteralPath 'samples/Sandbox/RayGallery.scene' "$template/RayGallery.scene"
    Copy-Item -LiteralPath 'samples/Sandbox/Empty.scene' -Destination "$template/Main.scene"
    New-Item "$template/Code/SDK" -ItemType Directory -Force | Out-Null
    Copy-Item -LiteralPath 'samples/Sandbox/GameModule.cs' -Destination "$template/Code"
    Copy-Item -LiteralPath 'Templates/Game.csproj.template' -Destination "$template/Code/Game.csproj"
    Copy-Item -Path "$scratch/Sandbox/Maxy.*.dll" -Destination "$template/Code/SDK"
    dotnet build src/Maxy.Server -c Release -nr:false
    if ($LASTEXITCODE) { throw "Failed to build networking SDK" }
    Copy-Item 'src/Maxy.Server/bin/Release/net10.0/Maxy.Networking.dll','src/Maxy.Server/bin/Release/net10.0/LiteNetLib.dll' "$template/Code/SDK"
    Copy-Item -LiteralPath 'Templates/Orbit.cs.template' -Destination "$template/Code/Orbit.cs"
    Copy-Item -LiteralPath 'Templates/NetworkArena.cs.template' -Destination "$template/NetworkArena.cs.template"
    Copy-Item -LiteralPath 'Templates/Sway.cs.template' -Destination "$template/Code/Sway.cs"
    Copy-Item 'src/Maxy.Generators/bin/Release/*/Maxy.Generators.dll' "$template/Code/SDK"
    dotnet build "$template/Code/Game.csproj" -c Release -p:BaseIntermediateOutputPath="$scratch/template-obj/" -p:OutputPath="$scratch/template-bin/"
    if ($LASTEXITCODE) { throw "Failed to compile starter code" }
    dotnet build src/Maxy.Editor -c Release -nr:false
    if ($LASTEXITCODE) { throw "Failed to build editor SDK" }
    New-Item "$template/Editor/SDK" -ItemType Directory -Force | Out-Null
    Copy-Item 'src/Maxy.Editor/bin/Release/net10.0/Maxy.Editor.dll' "$template/Editor/SDK"
    Copy-Item 'Templates/Editor.csproj.template' "$template/Editor/Editor.csproj"
    Copy-Item 'Templates/OrbitTools.cs.template' "$template/Editor/OrbitTools.cs"
    & "$PSScriptRoot/BuildFlatTemplate.ps1" -Template $template -Scratch $scratch
    if ($ProjectsOnly) {
        Write-Host "Maxy projects: $Destination/Projects"
        return
    }

    foreach ($tool in 'Cli','Mcp','Server','Relay') {
        dotnet publish "src/Maxy.$tool/Maxy.$tool.csproj" -c Release -r win-x64 --self-contained false -o "$Destination/Tools/$tool"
        if ($LASTEXITCODE) {throw "Failed to publish Maxy.$tool"}
    }
    Publish-MaxyHost 'Maxy.Player' 'Maxy.Player' "$Destination/Tools/Player"
    & "$PSScriptRoot/BuildPlayers.ps1" -Destination $Destination -SelfContained
    Publish-MaxyHost 'Maxy.Studio' 'Maxy' $Destination
    Copy-Item -LiteralPath 'LICENSE','THIRD-PARTY.txt' -Destination $Destination
    $assets = Get-Content 'src/Maxy.Studio/obj/project.assets.json' -Raw | ConvertFrom-Json
    $pack = $assets.libraries.PSObject.Properties.Name | Where-Object { $_ -like 'Microsoft.NETCore.App.Runtime.win-x64/*' } | Select-Object -First 1
    if (!$pack) {
        $version = $assets.project.frameworks.'net10.0'.downloadDependencies | Where-Object name -eq 'Microsoft.NETCore.App.Runtime.win-x64'
        $pack = 'Microsoft.NETCore.App.Runtime.win-x64/' + ($version.version.Trim('[',']').Split(',')[0])
    }
    $runtime = $assets.packageFolders.PSObject.Properties.Name | ForEach-Object { Join-Path $_ $pack } |
        Where-Object { Test-Path -LiteralPath "$_/LICENSE.TXT" } | Select-Object -First 1
    if (!$runtime) { throw 'Unable to locate .NET runtime license' }
    Copy-Item -LiteralPath "$runtime/LICENSE.TXT" -Destination "$Destination/DotNet-LICENSE.txt"
    Copy-Item -LiteralPath "$runtime/THIRD-PARTY-NOTICES.TXT" -Destination "$Destination/DotNet-NOTICES.txt"
    Write-Host "Maxy editor: $Destination/Maxy.exe"
} finally {
    Pop-Location
}
