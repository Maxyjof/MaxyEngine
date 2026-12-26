param([Parameter(Mandatory)][string]$Project)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Project) { throw '请选择不存在的目录。' }
$studio = (Resolve-Path "$PSScriptRoot/../../src/Maxy.Studio/bin/Release/net10.0/win-x64").Path
& "$studio/Tools/Cli/Maxy.Cli.exe" new --template gallery --project $Project
if ($LASTEXITCODE) { throw '模板创建失败。' }
$root = (Resolve-Path -LiteralPath $Project).Path
Copy-Item "$PSScriptRoot/UI.layout.json","$PSScriptRoot/UI" $root -Recurse
$game = "$root/Code/GameModule.cs"
$code = [IO.File]::ReadAllText($game)
$members = [IO.File]::ReadAllText("$PSScriptRoot/Guide.cs.txt")
$members += [IO.File]::ReadAllText("$PSScriptRoot/Console.cs.txt")
$step = 'public void Step\(Vector2 input\)\s*\{'
if ($code -notmatch $step) { throw '找不到模拟步。' }
$code = $code -replace $step, ('$0' + "`n            motion?.Tick(1d / 60);")
$pattern = 'class Tour : ILiveEditSession, ILookInput\s*\{'
if ($code -notmatch $pattern) { throw '找不到展厅游戏会话。' }
[IO.File]::WriteAllText($game, ($code -replace $pattern, $members))
dotnet build "$root/Code/Game.csproj" -c Release
if ($LASTEXITCODE) { throw '示例编译失败。' }
