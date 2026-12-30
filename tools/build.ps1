[CmdletBinding()]
param(
    [string]$DotNet = 'dotnet',
    [switch]$Tests,
    [switch]$Portable
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path -LiteralPath (Join-Path $root 'SandVisor.root') -PathType Leaf)) {
    throw 'Missing SandVisor.root'
}
$destination = Join-Path $root 'app'
if ($Portable) { $destination = Join-Path $root 'out\self-contained' }
$targets = @('Desktop', 'Cli')
foreach ($name in $targets) {
    $project = Join-Path $root "src\$name\$name.csproj"
    $buildFlags = @('publish', $project, '--configuration', 'Release', '--nologo',
        '-p:UseSharedCompilation=false', '--output', $destination)
    if ($Portable) { $buildFlags += @('-r', 'win-x64', '--self-contained', 'true') }
    else { $buildFlags += @('--self-contained', 'false') }
    & $DotNet @buildFlags
    if ($LASTEXITCODE -ne 0) { throw "Could not publish $name" }
}
if ($Tests) {
    & $DotNet build (Join-Path $root 'src\Tests\Tests.csproj') -c Release -p:UseSharedCompilation=false --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Could not build the test project.' }
}
Write-Output "SandVisor published to $destination"
