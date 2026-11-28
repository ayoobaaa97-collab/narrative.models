<#
.SYNOPSIS
  Builds, tests and packages narrative.models for Windows (x64, self-contained, per-user installer).
.DESCRIPTION
  Signing (optional) uses PowerShell Authenticode signing with SHA-256 and an RFC 3161 timestamp:
    -CertificateThumbprint  a code-signing certificate in Cert:\CurrentUser\My, or
    -PfxPath                a .pfx file; its password is read from $env:NARRATIVE_SIGN_PFX_PASSWORD (never stored in the repo).
.EXAMPLE
  ./release.ps1 -Version 1.1.0
  ./release.ps1 -Version 1.1.0 -CertificateThumbprint 5C949443692A29C61EAEE022B73FC64CBDDF9AE9
  $env:NARRATIVE_SIGN_PFX_PASSWORD = '<password>'; ./release.ps1 -Version 1.1.0 -PfxPath "$env:USERPROFILE\Documents\NarrativeSigning\narrative-design-studio-codesign.pfx"
#>
param(
  [Parameter(Mandatory = $true)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
  [string]$CertificateThumbprint = $env:NARRATIVE_SIGN_CERT_THUMBPRINT,
  [string]$PfxPath = $env:NARRATIVE_SIGN_PFX,
  [string]$TimestampUrl = 'http://timestamp.digicert.com',
  [switch]$SkipFullReleaseTest
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$artifacts = Join-Path $PSScriptRoot 'artifacts'
$publish = Join-Path $artifacts 'publish'
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
New-Item -ItemType Directory -Force $artifacts | Out-Null

# ---- Signing identity ----
$cert = $null
if ($PfxPath) {
  if (-not $env:NARRATIVE_SIGN_PFX_PASSWORD) { throw 'Set $env:NARRATIVE_SIGN_PFX_PASSWORD for the .pfx (it is never stored in the repository).' }
  $cert = Get-PfxData -FilePath $PfxPath -Password (ConvertTo-SecureString $env:NARRATIVE_SIGN_PFX_PASSWORD -AsPlainText -Force) | Select-Object -ExpandProperty EndEntityCertificates | Select-Object -First 1
} elseif ($CertificateThumbprint) {
  $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object Thumbprint -eq $CertificateThumbprint | Select-Object -First 1
  if (-not $cert) { throw "Code-signing certificate $CertificateThumbprint not found in Cert:\CurrentUser\My" }
}
$signed = [bool]$cert
$selfSigned = $signed -and ($cert.Subject -eq $cert.Issuer)
$label = if (-not $signed) { 'internal-unsigned' } elseif ($selfSigned) { 'studio-signed' } else { 'signed' }
$state = if (-not $signed) { 'Internal build - unsigned' } elseif ($selfSigned) { 'Signed - Narrative Design Studio (self-signed studio certificate)' } else { 'Signed - ' + $cert.GetNameInfo('SimpleName', $false) }

function Set-StudioSignature([string]$file) {
  $r = Set-AuthenticodeSignature -FilePath $file -Certificate $cert -HashAlgorithm SHA256 -TimestampServer $TimestampUrl -IncludeChain NotRoot
  if (-not $r.SignerCertificate) { throw "Signing failed for $file : $($r.StatusMessage)" }
  Write-Host "   signed $(Split-Path $file -Leaf) ($($r.Status))"
}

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
if ($signed) { Set-StudioSignature (Join-Path $publish 'NarrativeModels.exe') }

Write-Host '== Dependency manifest'
dotnet list NarrativeModels.sln package --include-transitive --format json | Out-File -Encoding utf8 (Join-Path $artifacts 'dependency-manifest.json')
dotnet --info | Select-Object -First 12 | Out-File -Encoding utf8 (Join-Path $artifacts 'build-environment.txt')

Write-Host '== Installer'
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) not found. Install it with: winget install JRSoftware.InnoSetup' }
& $iscc "/DAppVersion=$Version" "/DSourceDir=$publish" "/DOutputDir=$artifacts" "/DBuildLabel=$label" installer/NarrativeModels.iss
if ($LASTEXITCODE) { throw 'installer build failed' }
$setup = Join-Path $artifacts "narrative.models-$Version-win-x64-$label-setup.exe"
if ($signed) { Set-StudioSignature $setup }
$hash = (Get-FileHash -Algorithm SHA256 $setup).Hash.ToLower()
"$hash  $(Split-Path $setup -Leaf)" | Out-File -Encoding ascii "$setup.sha256"
Write-Host "Installer: $setup"
Write-Host "SHA-256:   $hash"
Write-Host "Signing:   $state"
if ($signed) { Write-Host "Signer:    $($cert.Subject)  thumbprint $($cert.Thumbprint)" }
