# Builds the package: dist\NetcubeTerm-<version>.zip with one self-contained exe and the license notices
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot 'dist\NetcubeTerm'
if (Test-Path "$out\data") { throw "$out\data holds sessions; move it first." }
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet build "$PSScriptRoot\src\NetcubeTerm" -c Release --nologo -v q
if ($LASTEXITCODE) { throw 'Build failed' }
New-Item $out -ItemType Directory | Out-Null
Copy-Item "$PSScriptRoot\src\NetcubeTerm\bin\Release\net48\NetcubeTerm.exe", "$PSScriptRoot\THIRD-PARTY-NOTICES.txt", "$PSScriptRoot\LICENSE" $out
$version = (Get-Item "$out\NetcubeTerm.exe").VersionInfo.FileVersion -replace '\.0$', ''
$zip = "$PSScriptRoot\dist\NetcubeTerm-$version.zip"
Compress-Archive "$out\*" $zip -Force
'{0}  {1:0.0} MB (exe {2:0.0} MB)' -f $zip, ((Get-Item $zip).Length / 1MB), ((Get-Item "$out\NetcubeTerm.exe").Length / 1MB)
