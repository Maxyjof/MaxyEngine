param([Parameter(Mandatory)][string]$Project, [switch]$Single)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$studio = "$root/src/Maxy.Studio/bin/Release/net10.0/win-x64"
$cli = "$studio/Tools/Cli/Maxy.Cli.exe"
if (Test-Path -LiteralPath $Project) { throw '请指定一个尚不存在的新项目目录。' }
& $cli new --project $Project
if ($LASTEXITCODE) { throw '创建项目失败。' }
$target = (Resolve-Path -LiteralPath $Project).Path
Copy-Item -LiteralPath "$PSScriptRoot/SculptureGallery.cs" -Destination "$target/Code"
$game = "$target/Code/GameModule.cs"
$source = [IO.File]::ReadAllText($game)
$floor = 'floor = new Mesh().Create("Floor");'
if (!$source.Contains($floor)) { throw '请检查 Sandbox 模板的地面生成代码。' }
if ($Single) {
    $source=$source.Replace($floor, 'floor = []; models["Sculpture"] = Maxy.Samples.SculptureGallery.Create(single: true);')
    $source=$source.Replace('new("Cube","方块"', 'new("Sculpture","结形雕塑",1.88f,2.4f), new("Cube","方块"')
} else {
    $source=$source.Replace($floor, 'floor = Maxy.Samples.SculptureGallery.Create();')
}
[IO.File]::WriteAllText($game, $source)
$settings = Get-Content -LiteralPath "$target/ProjectSettings.json" -Raw | ConvertFrom-Json
$settings.Lighting.VirtualGeometry = $true
$settings.Lighting.GeometryError = if ($Single) {12} else {4}
$settings.Lighting.GeometryPages = 2304
$settings.Lighting.Shadows = $false
$settings.Lighting.Fog = 0
$settings.Lighting.SunAzimuth = 320
$settings.Lighting.SunElevation = 38
$settings.Lighting.Ambient = .8
$settings.Lighting.SunIntensity = 1.1
$settings | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$target/ProjectSettings.json" -Encoding utf8
'{"Items":[{"Id":"10000000-0000-0000-0000-000000000001","Name":"访客","Kind":"Visitor","X":-2.4,"Z":3.2}]}' |
    Set-Content -LiteralPath "$target/Main.scene" -Encoding utf8
if ($Single) {
    '{"Items":[{"Id":"10000000-0000-0000-0000-000000000001","Name":"结形雕塑","Kind":"Sculpture"}]}' |
        Set-Content -LiteralPath "$target/Main.scene" -Encoding utf8
}
dotnet build "$target/Code/Game.csproj" -c Release -nr:false
if ($LASTEXITCODE) { throw '编译展厅失败。' }
& $cli validate --project $target
if ($LASTEXITCODE) { throw '验证展厅失败。' }
