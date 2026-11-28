<#
.SYNOPSIS
  Builds, tests and packages narrative.models for Windows (x64, self-contained, per-user installer).
.EXAMPLE
  ./release.ps1 -Version 1.0.0
  ./release.ps1 -Version 1.0.1 -CertificateThumbprint ABCD1234... -TimestampUrl http://timestamp.digicert.com
#>
param(
  [Parameter(Mandatory = $true)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
  [string]$CertificateThumbprint = $env:NARRATIVE_SIGN_CERT_THUMBPRINT,
  [string]$TimestampUrl = 'http://timestamp.digicert.com',
  [switch]$SkipFullReleaseTest
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$artifacts = Join-Path $PSScriptRoot 'artifacts'
$publish = Join-Path $artifacts 'publish'
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
New-Item -ItemType Directory -Force $artifacts | Out-Null

$signed = [bool]$CertificateThumbprint
$label = if ($signed) { 'signed' } else { 'internal-unsigned' }
$state = if ($signed) { 'Signed studio build' } else { 'Internal build - unsigned' }

Write-Host '== Restore (locked) and test'
dotnet restore NarrativeModels.sln --locked-mode
if ($LASTEXITCODE) { throw 'restore failed' }
$filter = if ($SkipFullReleaseTest) { 'Category!=FullRelease' } else { 'Category!=None' }
dotnet test tests/NarrativeModels.Tests -c Release --filter $filter --logger 'trx;LogFileName=test-results.trx' --results-directory $artifacts
if ($LASTEXITCODE) { throw 'tests failed' }

Write-Host '== Icon from the shipped mark'
dotnet run --project tools/IconGen -c Release -- src/NarrativeModels.App/Brand.xaml src/NarrativeModels.App/Assets/narrative-models.ico
if ($LASTEXITCODE) { throw 'icon generation failed' }

Write-Host '== Publish self-contained win-x64'
dotnet publish src/NarrativeModels.App -c Release -r win-x64 --self-contained true "-p:Version=$Version" "-p:SigningState=$state" -o $publish
if ($LASTEXITCODE) { throw 'publish failed' }

Write-Host '== Dependency manifest'
dotnet list NarrativeModels.sln package --include-transitive --format json | Out-File -Encoding utf8 (Join-Path $artifacts 'dependency-manifest.json')
dotnet --info | Select-Object -First 12 | Out-File -Encoding utf8 (Join-Path $artifacts 'build-environment.txt')

$signtool = $null
if ($signed) {
  $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue | Where-Object FullName -match '\\x64\\' | Select-Object -Last 1
  if (-not $signtool) { throw 'signtool.exe not found (install the Windows SDK) but a certificate was supplied.' }
  & $signtool.FullName sign /sha1 $CertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 (Join-Path $publish 'NarrativeModels.exe')
  if ($LASTEXITCODE) { throw 'signing the app failed' }
}

Write-Host '== Installer'
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) not found. Install it with: winget install JRSoftware.InnoSetup' }
& $iscc "/DAppVersion=$Version" "/DSourceDir=$publish" "/DOutputDir=$artifacts" "/DBuildLabel=$label" installer/NarrativeModels.iss
if ($LASTEXITCODE) { throw 'installer build failed' }
$setup = Join-Path $artifacts "narrative.models-$Version-win-x64-$label-setup.exe"
if ($signed) {
  & $signtool.FullName sign /sha1 $CertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $setup
  if ($LASTEXITCODE) { throw 'signing the installer failed' }
}
$hash = (Get-FileHash -Algorithm SHA256 $setup).Hash.ToLower()
"$hash  $(Split-Path $setup -Leaf)" | Out-File -Encoding ascii "$setup.sha256"
Write-Host "Installer: $setup"
Write-Host "SHA-256:   $hash"
Write-Host "Signing:   $state"
