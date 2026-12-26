param([switch]$Verify,[switch]$BuildOnly)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    # Framework-dependent development host. No dotnet publish or game export.
    dotnet build MaxyEngine.slnx -c Release -m:3 -nr:false
    if ($LASTEXITCODE) {throw 'Build failed'}
    $hostRoot=Join-Path $PSScriptRoot 'src/Maxy.Studio/bin/Release/net10.0/win-x64'
    $playerDir = Join-Path $hostRoot 'Tools/Player'
    New-Item $playerDir -ItemType Directory -Force | Out-Null
    Copy-Item "src/Maxy.Player/bin/Release/net10.0/win-x64/*" $playerDir -Recurse -Force -Exclude Verification
    foreach ($tool in 'Cli','Mcp','Server','Relay') {
        $dst=Join-Path $hostRoot "Tools/$tool"
        New-Item $dst -ItemType Directory -Force | Out-Null
        Copy-Item "src/Maxy.$tool/bin/Release/net10.0/*" $dst -Recurse -Force
    }
    $checks=Join-Path $PSScriptRoot 'tests/Maxy.Checks/bin/Release/net10.0'
    foreach ($name in 'Sandbox','CubeRun','PhysicsPlayground') {
        $project=Join-Path $hostRoot "Projects/$name"
        New-Item "$project/Bin" -ItemType Directory -Force | Out-Null
        foreach($file in 'Game.maxy','Main.scene') {
            if (!(Test-Path -LiteralPath "$project/$file")) {
                Copy-Item -LiteralPath "samples/$name/$file" -Destination $project
            }
        }
        Copy-Item -LiteralPath "$checks/$name.dll" -Destination "$project/Bin"
        if ($name -eq 'Sandbox') {
            New-Item "$project/Startup.project" -ItemType File -Force | Out-Null
        } else {
            Copy-Item -LiteralPath "$checks/JoltPhysicsSharp.dll","$checks/runtimes/win-x64/native/joltc.dll" -Destination "$project/Bin"
        }
        if ($name -eq 'CubeRun') {Copy-Item -LiteralPath "$checks/Maxy.Physics3D.Jolt.dll" -Destination "$project/Bin"}
    }
    $template=Join-Path $hostRoot 'Templates/Sandbox'
    New-Item "$template/Code/SDK","$template/Bin" -ItemType Directory -Force|Out-Null
    Copy-Item 'samples/Sandbox/Game.maxy' $template
    Copy-Item 'samples/Sandbox/Empty.scene' "$template/Main.scene"
    Copy-Item 'samples/Sandbox/GameModule.cs' "$template/Code"
    Copy-Item 'Templates/Game.csproj.template' "$template/Code/Game.csproj"
    Copy-Item 'Templates/Orbit.cs.template' "$template/Code/Orbit.cs"
    Copy-Item 'Templates/NetworkArena.cs.template' "$template/Code/NetworkArena.cs"
    Copy-Item 'Templates/Sway.cs.template' "$template/Code/Sway.cs"
    Copy-Item "$hostRoot/Maxy.*.dll" "$template/Code/SDK" -Exclude 'Maxy.Editor.dll'
    Copy-Item "$hostRoot/LiteNetLib.dll" "$template/Code/SDK"
    New-Item "$template/Editor/SDK" -ItemType Directory -Force | Out-Null
    Copy-Item "$hostRoot/Maxy.Editor.dll" "$template/Editor/SDK"
    Copy-Item 'Templates/Editor.csproj.template' "$template/Editor/Editor.csproj"
    Copy-Item 'Templates/OrbitTools.cs.template' "$template/Editor/OrbitTools.cs"
    Copy-Item 'src/Maxy.Generators/bin/Release/*/Maxy.Generators.dll' "$template/Code/SDK"
    dotnet build "$template/Code/Game.csproj" -c Release -nr:false "-p:BaseIntermediateOutputPath=$hostRoot/TemplateObj/" "-p:OutputPath=$hostRoot/TemplateBin/"
    if ($LASTEXITCODE) {throw 'Template failed'}
    $exe=Join-Path $hostRoot 'Maxy.exe'
    if ($Verify) {
        $process=Start-Process -FilePath $exe -ArgumentList '--verify-all','--inspect' -WindowStyle Hidden -PassThru
        if (!$process.WaitForExit(90000) -or $process.ExitCode) {throw "Studio verification failed. See $hostRoot"}
    } elseif (!$BuildOnly) {
        & $exe
    }
    Write-Output $exe
} finally {Pop-Location}
