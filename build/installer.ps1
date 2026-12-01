<#
 Construit l'installateur Inno Setup (par utilisateur). Non signé sauf si -CertificateThumbprint est fourni.
 Prérequis : Inno Setup 6 (https://jrsoftware.org/isdl.php) ; build/publish.ps1 est lancé si le publish est absent.
 Usage : pwsh build/installer.ps1 [-CertificateThumbprint <empreinte SHA1>] [-TimestampUrl <url>]
#>
param(
  [string]$CertificateThumbprint,
  [string]$TimestampUrl = 'http://timestamp.digicert.com'
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot\..").Path
$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
  Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { $c = Get-Command ISCC.exe -ErrorAction SilentlyContinue; if ($c) { $iscc = $c.Source } }
if (-not $iscc) {
  Write-Host "ISCC.exe introuvable. Installez Inno Setup 6 (https://jrsoftware.org/isdl.php, ou : winget install JRSoftware.InnoSetup), puis relancez ce script."
  exit 0
}
$publish = "$repo\artifacts\publish\LammeCAD"
if (-not (Test-Path "$publish\LammeCAD.exe")) { & "$PSScriptRoot\publish.ps1" }
$version = ([xml](Get-Content "$repo\src\LammeCAD.UI\LammeCAD.UI.csproj" -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$out = "$repo\artifacts\installer"
$isccArgs = @("/DAppVersion=$version", "/DSourceDir=$publish", "/DOutputDir=$out")

if ($CertificateThumbprint) {
  $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1
  if (-not $signtool) { throw 'signtool.exe introuvable (Windows SDK requis pour signer).' }
  $isccArgs += "/Smysign=`"$($signtool.FullName)`" sign /sha1 $CertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 `$f"
  $isccArgs += "/DSign=1"
} else {
  Write-Host 'Installateur NON SIGNE (aucun -CertificateThumbprint).'
}
& $iscc @isccArgs "$PSScriptRoot\installer\LammeCAD.iss"
if ($LASTEXITCODE) { throw 'ISCC a échoué' }
Write-Host "Installateur dans $out"
