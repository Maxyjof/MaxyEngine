param([string]$Destination = "artifacts/Maxy-$(Get-Date -Format yyyyMMdd-HHmmss)")
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if (Test-Path $Destination) { throw "请选择新目录，避免覆盖已有场景和构建产物。" }
    dotnet publish src/Maxy.Studio -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o $Destination
    if ($LASTEXITCODE) { throw 'Publish failed' }
    foreach ($symbol in 'libHarfBuzzSharp.pdb','libSkiaSharp.pdb') {
        $path = Join-Path $Destination $symbol
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    Copy-Item LICENSE,THIRD-PARTY.txt -Destination $Destination
    $assets = Get-Content src/Maxy.Studio/obj/project.assets.json -Raw | ConvertFrom-Json
    $pack = $assets.libraries.PSObject.Properties.Name | Where-Object { $_ -like 'Microsoft.NETCore.App.Runtime.win-x64/*' } | Select-Object -First 1
    $cache = $assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
    if (!$pack) {
        $version = $assets.project.frameworks.'net10.0'.downloadDependencies | Where-Object name -eq 'Microsoft.NETCore.App.Runtime.win-x64'
        $pack = 'Microsoft.NETCore.App.Runtime.win-x64/' + ($version.version.Trim('[',']').Split(',')[0])
    }
    $runtime=Join-Path $cache $pack
    Copy-Item "$runtime/LICENSE.TXT" "$Destination/DotNet-LICENSE.txt"
    Copy-Item "$runtime/THIRD-PARTY-NOTICES.TXT" "$Destination/DotNet-NOTICES.txt"
    Get-ChildItem -LiteralPath $Destination -File | Where-Object Name -ne 'Main.scene' |
        Select-Object -ExpandProperty Name | Set-Content "$Destination/runtime.txt" -Encoding utf8
    Write-Host "Maxy editor: $Destination/Maxy.exe"
} finally { Pop-Location }
