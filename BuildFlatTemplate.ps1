# Build a separate assembly so the 2D sample code never enters a 3D project.
param([Parameter(Mandatory)][string]$Template,[Parameter(Mandatory)][string]$Scratch)
$ErrorActionPreference = 'Stop'
$flat = Join-Path (Split-Path $Template) 'Island'
New-Item "$flat/Bin" -ItemType Directory -Force | Out-Null
Copy-Item "$Template/Game.maxy","$PSScriptRoot/Templates/Flat.scene" $flat
Copy-Item "$Template/Code","$Template/Editor" $flat -Recurse -Force
Copy-Item "$PSScriptRoot/Templates/Flat.cs.template" "$flat/Code/GameModule.cs"
dotnet build "$flat/Code/Game.csproj" -c Release -nr:false "-p:BaseIntermediateOutputPath=$Scratch/flat-obj/" "-p:OutputPath=$Scratch/flat-bin/"
if ($LASTEXITCODE) { throw 'Failed to compile 2D template' }
