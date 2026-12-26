$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Maxy.Networking.GeneratorChecks.csproj'
# An intentional bad compilation should fail only for the declarations in this fixture.
$PSNativeCommandUseErrorActionPreference = $false
$log = dotnet build $project -c Release -p:VerifyGeneratorDiagnostics=true -nr:false 2>&1
if (!$LASTEXITCODE) { throw 'Invalid declarations unexpectedly compiled' }
foreach ($id in 'MAXY101','MAXY102','MAXY103','MAXY104','MAXY105') {
    if (!($log -match "InvalidDeclarations.cs.txt.*$id")) { throw "Missing $id `n$log" }
}
if ($log -match '(CS|MSB|NU)\d{4}') { throw "Unexpected build diagnostics `n$log" }
Write-Output 'PASS MAXY101–105 replication diagnostics'
