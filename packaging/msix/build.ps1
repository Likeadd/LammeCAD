<#
 Construit le paquet MSIX de développement (NON SIGNÉ, NON INSTALLÉ). Aucun certificat créé, aucune modification du système.
 Usage : pwsh packaging/msix/build.ps1 [-Out <dossier hors dépôt>]
#>
param(
  [string]$Out = (Join-Path (Resolve-Path "$PSScriptRoot\..\..").Path "artifacts\msix"),
  [string]$Sdk = "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.0.26100.0\x64"
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path
$makeappx = Join-Path $Sdk 'makeappx.exe'; $makepri = Join-Path $Sdk 'makepri.exe'
foreach ($t in $makeappx, $makepri) { if (-not (Test-Path $t)) { throw "Outil manquant : $t (lot arrêté, pas de contournement)" } }
$version = '0.1.0.0'
$stage = Join-Path $Out 'stage'
if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
New-Item -ItemType Directory $stage, "$stage\Assets" | Out-Null

# 1. Publication autonome win-x64
dotnet publish "$repo\src\LammeCAD.UI\LammeCAD.UI.csproj" -c Release -r win-x64 --self-contained -o "$stage\app" | Out-Host
if ($LASTEXITCODE) { throw 'publish UI' }
dotnet publish "$repo\src\LammeCAD.Cli\LammeCAD.Cli.csproj" -c Release -r win-x64 --self-contained -o "$stage\cli" | Out-Host
if ($LASTEXITCODE) { throw 'publish CLI' }

Copy-Item "$repo\THIRD-PARTY-NOTICES.txt" "$stage\THIRD-PARTY-NOTICES.txt"
if (Test-Path "$stage\app\assets\articles-catalogue\*.json") { throw 'assets\articles-catalogue : aucun catalogue fabricant dans un paquet livré' }

# 2. Logos : dessin vectoriel propre (éclair sur fond uni), aucun asset tiers
function New-Logo($name, $w, $h) {
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.SmoothingMode = 'AntiAlias'
  $g.Clear([System.Drawing.Color]::FromArgb(255, 20, 60, 120))
  $s = [Math]::Min($w, $h)
  $pts = @(0.55,0.10, 0.25,0.55, 0.47,0.55, 0.40,0.90, 0.75,0.42, 0.52,0.42, 0.62,0.10) 
  $poly = for ($i = 0; $i -lt $pts.Count; $i += 2) { New-Object System.Drawing.PointF(($w/2 + ($pts[$i]-0.5)*$s), ($h/2 + ($pts[$i+1]-0.5)*$s)) }
  $g.FillPolygon([System.Drawing.Brushes]::Gold, [System.Drawing.PointF[]]$poly)
  $g.Dispose(); $bmp.Save("$stage\Assets\$name", [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}
New-Logo 'StoreLogo.png' 50 50; New-Logo 'Square44x44Logo.png' 44 44; New-Logo 'Square150x150Logo.png' 150 150

# 3. Manifeste + ressources (PRI)
(Get-Content "$PSScriptRoot\AppxManifest.xml" -Raw -Encoding UTF8).Replace('@VERSION@', $version) |
  Set-Content "$stage\AppxManifest.xml" -Encoding UTF8
& $makepri createconfig /cf "$Out\priconfig.xml" /dq fr-FR /pv 10.0.0 /o | Out-Host; if ($LASTEXITCODE) { throw 'makepri createconfig' }
& $makepri new /pr $stage /cf "$Out\priconfig.xml" /mn "$stage\AppxManifest.xml" /of "$stage\resources.pri" /o | Out-Host; if ($LASTEXITCODE) { throw 'makepri new' }

# 4. Empaquetage (validation du manifeste par makeappx). Pas de signature, pas d'installation.
$pkg = Join-Path $Out "LammeCAD_$version`_x64_UNSIGNED.msix"
& $makeappx pack /d $stage /p $pkg /o | Out-Host; if ($LASTEXITCODE) { throw 'makeappx pack' }

# 5. Contrôle : dépaquetage et présence des éléments attendus
$chk = Join-Path $Out 'unpacked'
& $makeappx unpack /p $pkg /d $chk /o | Out-Host; if ($LASTEXITCODE) { throw 'makeappx unpack' }
$need = 'app\LammeCAD.exe','cli\lammecad.exe','resources.pri','AppxManifest.xml','Assets\StoreLogo.png','THIRD-PARTY-NOTICES.txt','app\THIRD-PARTY-NOTICES.txt',
        'app\assets\symbols','app\assets\articles','app\assets\plc','cli\assets\symbols','app\docs\user\fr\index.md'
$miss = $need | Where-Object { -not (Test-Path (Join-Path $chk $_)) }
if (-not (Get-ChildItem "$chk\app" -Directory | Where-Object Name -eq 'en')) { $miss += 'app\en (satellites)' }
if ($miss) { throw "Éléments absents du paquet : $($miss -join ', ')" }
# 6. La CLI répond hors paquet
$v = & "$stage\cli\lammecad.exe" --version; if ($LASTEXITCODE) { throw 'lammecad --version' }
"OK : $pkg ; lammecad --version = $v"
