[CmdletBinding()]
param([string]$DotNet = 'dotnet', [string]$SevenZipDirectory = (Join-Path $env:ProgramFiles '7-Zip'))
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root '.work\packaging'
$payload = Join-Path $build 'payload'
if (Test-Path $build) { throw "Use a fresh packaging directory: $build" }
New-Item -ItemType Directory -Path (Join-Path $payload 'app'), (Join-Path $payload 'catalog'), (Join-Path $payload 'tools') -Force | Out-Null
& $DotNet publish (Join-Path $root 'src\Desktop\Desktop.csproj') -c Release -r win-x64 --self-contained true -o (Join-Path $payload 'app')
if ($LASTEXITCODE -ne 0) { throw 'Desktop publish failed.' }
Copy-Item (Join-Path $root 'SandVisor.root') $payload
Copy-Item (Join-Path $root 'catalog\compatibility.json') (Join-Path $payload 'catalog')
Copy-Item (Join-Path $root 'LICENSE') $payload
foreach ($file in @('7z.exe', '7z.dll', 'License.txt')) { Copy-Item (Join-Path $SevenZipDirectory $file) (Join-Path $payload 'tools') }
Compress-Archive -Path (Join-Path $payload '*') -DestinationPath (Join-Path $build 'payload.zip')
& $DotNet publish (Join-Path $root 'src\Bootstrap\Bootstrap.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o (Join-Path $build 'launcher')
if ($LASTEXITCODE -ne 0) { throw 'Launcher publish failed.' }
$release = Join-Path $root 'out\release'
New-Item -ItemType Directory -Path $release -Force | Out-Null
Copy-Item (Join-Path $build 'launcher\SandVisor-Setup.exe') (Join-Path $release 'SandVisor-Setup.exe')
Copy-Item (Join-Path $build 'launcher\SandVisor-Setup.exe') (Join-Path $release 'SandVisor-Portable.exe')
Get-FileHash (Join-Path $release '*.exe') -Algorithm SHA256 | ForEach-Object { "$($_.Hash.ToLower())  $([IO.Path]::GetFileName($_.Path))" } | Set-Content -Encoding ascii (Join-Path $release 'SHA256SUMS.txt')
Write-Output "Release files: $release"
