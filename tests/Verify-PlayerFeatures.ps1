#Requires -Version 7.0
# Run on the actual output of BuildPlayers.ps1. No assembly from the tested binary is executed.
param([string]$Destination = "$PSScriptRoot/../src/Maxy.Studio/bin/Release/net10.0/win-x64")
$ErrorActionPreference = 'Stop'

$sdk = Join-Path (Split-Path (Get-Command dotnet).Source) ("sdk/" + (dotnet --version))
[void][Reflection.Assembly]::LoadFrom("$sdk/Microsoft.NET.HostModel.dll")

function Get-MaxyBundleContents([string]$Path) {
    [long]$header = 0
    if (![Microsoft.NET.HostModel.Bundle.Bundler]::IsBundle($Path, [ref]$header)) {
        throw "Expected a .NET single-file app at $Path"
    }

    $file = [IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try {
        # .NET 10 single-file manifest v6, emitted uncompressed by BuildPlayers.ps1.
        $file.BaseStream.Position = $header
        $major = $file.ReadUInt32()
        $minor = $file.ReadUInt32()
        if ($major -ne 6 -or $minor -ne 0) { throw "Unsupported bundle format $major.$minor" }
        $count = $file.ReadInt32()
        [void]$file.ReadString()  # Bundle ID
        $file.BaseStream.Position += 40 # deps.json and runtimeconfig offsets/sizes, then flags
        $entries = @{}
        for ($i = 0; $i -lt $count; $i++) {
            $offset = $file.ReadInt64()
            $length = $file.ReadInt64()
            $compressed = $file.ReadInt64()
            $kind = $file.ReadByte()
            $name = $file.ReadString()
            if ($kind -eq 1) { $entries.Add($name, @($offset, $length, $compressed)) }
        }

        $player = $entries['Maxy.Player.dll']
        if (!$player -or $player[2] -ne 0) { throw "Missing or compressed player assembly in $Path" }
        $file.BaseStream.Position = $player[0]
        $image = [IO.MemoryStream]::new($file.ReadBytes($player[1]), $false)
        $pe = [Reflection.PortableExecutable.PEReader]::new($image)
        try {
            $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            $types = foreach ($id in $metadata.TypeDefinitions) {
                $type = $metadata.GetTypeDefinition($id)
                if ($metadata.GetString($type.Namespace) -eq 'Maxy.Player') { $metadata.GetString($type.Name) }
            }
            $resources = foreach ($id in $metadata.ManifestResources) {
                $metadata.GetString($metadata.GetManifestResource($id).Name)
            }
            $references = foreach ($id in $metadata.AssemblyReferences) {
                $metadata.GetString($metadata.GetAssemblyReference($id).Name)
            }
            return [pscustomobject]@{
                Files = @($entries.Keys)
                Types = @($types)
                Resources = @($resources)
                References = @($references)
                PlayerBytes = $player[1]
            }
        }
        finally { $pe.Dispose() }
    }
    finally { $file.Dispose() }
}

foreach ($variant in 'Core', 'Network', 'Web', 'NetworkWeb') {
    $path = (Resolve-Path -LiteralPath "$Destination/Players/$variant/Maxy.Player.exe").Path
    $bundle = Get-MaxyBundleContents $path
    $net = $variant.Contains('Network')
    $web = $variant.Contains('Web')
    foreach ($name in 'Maxy.Networking', 'Maxy.Networking.Runtime', 'LiteNetLib') {
        if (($bundle.Files -contains "$name.dll") -ne $net) { throw "$variant has wrong assembly set for $name" }
        if (!$net -and $bundle.References -contains $name) { throw "$variant unexpectedly references $name" }
    }
    foreach ($name in 'NetworkSession', 'NetworkOptions') {
        if (($bundle.Types -contains $name) -ne $net) { throw "$variant has wrong type set for $name" }
    }
    foreach ($name in 'DebugWebHost', 'DebugWebOptions', 'DebugInspection') {
        if (($bundle.Types -contains $name) -ne $web) { throw "$variant has wrong type set for $name" }
    }
    if ($bundle.Resources -contains 'Maxy.DebugWeb.html') { throw "$variant has wrong web resources" }
    if ($bundle.Types -notcontains 'GameWindow' -or $bundle.Files -notcontains 'Maxy.Runtime.dll') {
        throw "$variant lacks core host types or runtime"
    }
    "PASS $variant network=$net web=$web bundledAssemblies=$($bundle.Files.Count) playerBytes=$($bundle.PlayerBytes) exeBytes=$((Get-Item -LiteralPath $path).Length)"
}
