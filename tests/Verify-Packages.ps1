#Requires -Version 7.0
# Run after Develop.ps1 -BuildOnly -WithPlayers. Only writes into a new test directory.
param([string]$OutputDirectory = "$PSScriptRoot/../work/check-$([Guid]::NewGuid().ToString('N'))")
$ErrorActionPreference='Stop'
$d=(Resolve-Path "$PSScriptRoot/../src/Maxy.Studio/bin/Release/net10.0/win-x64").Path
$o=(New-Item -ItemType Directory -Path $OutputDirectory).FullName
$cli="$d/Tools/Cli/Maxy.Cli.exe"
$project="$o/Garden"
function Invoke-ProjectCli([string]$command,[string[]]$options=@()) {
    $response = & $cli $command --project $project @options | ConvertFrom-Json
    if ($LASTEXITCODE -or !$response.ok) {throw "$command failed. $($response.error)"}
    $response.data
}
function Test-Export([string]$variant, [string]$name=$variant) {
    $plan=(Invoke-ProjectCli packages).plan
    $exe=(Invoke-ProjectCli export).executable
    $folder=Split-Path $exe
    if ((Get-FileHash $exe).Hash -ne (Get-FileHash "$d/Players/$variant/Maxy.Player.exe").Hash) {throw "Wrong runtime for $variant"}
    if ((Get-Content "$folder/Packages.txt" -First 1) -ne "Player=$variant") {throw 'Incorrect package report'}
    if ((Get-ChildItem "$folder/Bin" -File).Count -ne 1) {throw 'Unrelated DLL included'}
    foreach($asset in Get-ChildItem "$d/Players/Assets" -File -Recurse){
        $rel=[IO.Path]::GetRelativePath("$d/Players/Assets",$asset.FullName).Replace('\','/')
        if ((Test-Path "$folder/$rel") -ne ($plan.Assets -contains $rel)) {throw "$name mismatch $rel"}
    }
    $destination="$o/$name"
    Copy-Item -LiteralPath $folder -Destination $destination -Recurse
    $player=Start-Process "$destination/Sandbox.exe" -ArgumentList '--verify' -PassThru -WindowStyle Hidden
    if (!$player.WaitForExit(60000) -or $player.ExitCode) {throw "$variant failed to start"}
    $report=Get-Content "$destination/performance.json" -Raw | ConvertFrom-Json
    if ($report.showHud -or $report.showHints -or $report.projectUI -ne ($name -eq 'template-collect')) {throw "Unexpected UI in $name"}
    if ($name -eq 'template-ray-tracing' -and (!$report.RealtimeGI -or !$report.ReflectionsActive -or
        ($report.SupportsRayQuery -and (!$report.UsingHardwareRayTracing -or !$report.rayTracedShadows)))) {throw 'Incomplete lighting showcase'}
    "PASS $name export hash, dependency report and playback"
}
$recipes=(& $cli templates | ConvertFrom-Json).data
if ($recipes.Count -ne 7 -or @($recipes | Where-Object Category -eq '渲染').Count -ne 1 -or 'debug' -in $recipes.Id -or '2D' -notin $recipes.Dimension) {throw 'Missing templates'}
foreach ($recipe in $recipes) {
    $project="$o/$($recipe.Id)-sample"
    Invoke-ProjectCli new @('--template',$recipe.Id) | Out-Null
    $plan=(Invoke-ProjectCli packages).plan
    $items=(Get-Content "$project/Main.scene" -Raw | ConvertFrom-Json).Items
    if (($items.Count -eq 0) -ne ($recipe.Id -eq 'empty') -or
        (@($items | Where-Object Network).Count -gt 0) -ne ($recipe.Id -eq 'multiplayer') -or
        $plan.Variant -ne $recipe.Preview.Variant -or
        ($plan.Assets -join ',') -ne ($recipe.Preview.Assets -join ',')) {throw "Wrong recipe $($recipe.Id)"}
    Test-Export $plan.Variant "template-$($recipe.Id)"
}
$project="$o/Garden"
Invoke-ProjectCli new | Out-Null
if (Test-Path "$project/Code/NetworkArena.cs") {throw 'Network gameplay should be optional'}
if ((Invoke-ProjectCli packages).plan.Variant -ne 'Core') {throw 'Unexpected default'}
Copy-Item "$project/Code/SDK/LiteNetLib.dll" "$project/Bin"
Test-Export Core
Invoke-ProjectCli packages @('--web','true','--save') | Out-Null
Test-Export Web
$plan=(Invoke-ProjectCli packages @('--api-only','true','--gi','enabled','--screen','enabled','--geometry','enabled','--reflection','enabled','--ray','enabled','--save')).plan
if ($plan.Assets.Count -ne 7 -or $plan.Browser) {throw 'Shader pack or API-only mismatch'}
Test-Export Web 'AllShaders'
Invoke-ProjectCli packages @('--gi','disabled','--screen','disabled','--geometry','disabled','--reflection','disabled','--ray','disabled','--save') | Out-Null
Invoke-ProjectCli packages @('--web','false','--save') | Out-Null
Copy-Item "$PSScriptRoot/../samples/Sandbox/Main.scene" "$project/Garden.scene"
if ((Invoke-ProjectCli packages).plan.Variant -ne 'Network') {throw 'Secondary map not considered'}
Copy-Item "$PSScriptRoot/../samples/NetworkChest/NetworkPrefabs" $project -Recurse
Test-Export Network
if (!(Test-Path "$o/Network/NetworkPrefabs/Chest.prefab")) {throw 'Prefab missing'}
Invoke-ProjectCli packages @('--prefabs','disabled','--save') | Out-Null
if (!(Test-Path "$o/Network/Garden.scene")) {throw 'Map missing'}
Rename-Item "$project/Garden.scene" "Garden.disabled"
Copy-Item "$d/Templates/Sandbox/NetworkArena.cs.template" "$project/Code/NetworkArena.cs"
dotnet build "$project/Code/Game.csproj" -c Release -nr:false | Out-Null
if ($LASTEXITCODE) {throw 'Failed to build optional script'}
$plan=(Invoke-ProjectCli packages @('--web','true','--save')).plan
if ($plan.Variant -ne 'NetworkWeb' -or $plan.Reason -notmatch 'Sandbox.dll') {throw 'Script dependency missing'}
$denied = & $cli packages --project $project --network disabled --save | ConvertFrom-Json
if (!$LASTEXITCODE -or $denied.ok -or $denied.error -notmatch 'Sandbox.dll') {throw 'Missing dependency conflict'}
Test-Export NetworkWeb
if (Test-Path "$o/NetworkWeb/NetworkPrefabs") {throw 'Disabled prefab exported'}
'PASS changed-project dependency detection and conflicting save rejected'
