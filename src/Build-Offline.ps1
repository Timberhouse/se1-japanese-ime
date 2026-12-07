param(
    [Parameter(Mandatory)][string]$GameBin,
    [Parameter(Mandatory)][string]$LauncherBin,
    [Parameter(Mandatory)][string]$DesktopRuntime
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$referenceDir = (New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot 'obj\net10ref')).FullName
$referenceAssembly = Join-Path (Resolve-Path -LiteralPath $LauncherBin).Path 'Basic.Reference.Assemblies.Net100.dll'
$assembly = [Reflection.Assembly]::LoadFrom($referenceAssembly)
$resources = @($assembly.GetManifestResourceNames() | Where-Object { $_.StartsWith('net100.') })
if ($resources.Count -eq 0) { throw 'No net100 reference assemblies found in the launcher.' }

foreach ($name in $resources) {
    $source = $assembly.GetManifestResourceStream($name)
    try {
        $fileName = $name.Substring('net100.'.Length) + '.dll'
        $destination = [IO.File]::Create((Join-Path $referenceDir $fileName))
        try { $source.CopyTo($destination) } finally { $destination.Dispose() }
    } finally {
        $source.Dispose()
    }
}

$project = Join-Path $PSScriptRoot 'JapaneseIme.csproj'
dotnet build $project -c Release --disable-build-servers -p:UseSharedCompilation=false -p:NuGetAudit=false `
    "-p:GameBin=$GameBin" "-p:LauncherBin=$LauncherBin" "-p:OfflineCoreRefs=$referenceDir" "-p:OfflineDesktop=$DesktopRuntime"
if ($LASTEXITCODE -ne 0) { throw "dotnet build exited with code $LASTEXITCODE." }
