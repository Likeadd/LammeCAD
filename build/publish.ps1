<#
 Publication autonome win-x64 (NON SIGNÉE) + zip portable. Sortie : artifacts/publish/ (hors dépôt).
 Dossier (pas de fichier unique) : WPF + SkiaSharp/SQLite natifs + assets lus à côté de l'exe.
 Usage : pwsh build/publish.ps1 [-Out <dossier>] [-SkipCli]
#>
param(
  [string]$Out = (Join-Path (Resolve-Path "$PSScriptRoot\..").Path 'artifacts\publish'),
  [switch]$SkipCli
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot\..").Path
$ui = "$repo\src\LammeCAD.UI\LammeCAD.UI.csproj"
$version = ([xml](Get-Content $ui -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "Version introuvable dans $ui" }

$app = Join-Path $Out 'LammeCAD'
if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
New-Item -ItemType Directory $app | Out-Null

dotnet publish $ui -c Release -r win-x64 --self-contained true -o $app | Out-Host
if ($LASTEXITCODE) { throw 'publish UI' }
if (-not $SkipCli) {
  dotnet publish "$repo\src\LammeCAD.Cli\LammeCAD.Cli.csproj" -c Release -r win-x64 --self-contained true -o "$app\cli" | Out-Host
  if ($LASTEXITCODE) { throw 'publish CLI' }
}

# Assets et docs : déjà copiés par le .csproj (Content) ; copie de secours si absents du publish.
foreach ($d in 'assets\symbols', 'assets\articles-start', 'docs\user\fr') {
  $dst = Join-Path $app $d
  if (-not (Test-Path $dst) -and (Test-Path "$repo\$d")) { Copy-Item "$repo\$d" $dst -Recurse }
  if (-not (Test-Path $dst)) { Write-Warning "Dossier absent du paquet : $d" }
}

# Mentions des composants tiers : obligatoires dans tout paquet livré (licences MIT, Apache-2.0, Ms-PL, OFL).
$notices = 'THIRD-PARTY-NOTICES.txt'
Copy-Item "$repo\$notices" (Join-Path $app $notices) -Force
$runtime = (Get-Content "$app\LammeCAD.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App'
if ($runtime -and -not (Select-String "$repo\$notices" -Pattern $runtime.version -SimpleMatch -Quiet)) {
  Write-Warning "Runtime .NET publié : $($runtime.version), absent de $notices : mettre à jour build/licenses et ThirdPartyNotices.cs"
}
# Catalogues relevés sur des sites de fabricants : jamais livrés (droit des bases de données).
if (Test-Path "$app\assets\articles-catalogue\*.json") { throw 'assets\articles-catalogue : aucun catalogue fabricant dans un paquet livré' }

$zip = Join-Path $Out "LammeCAD-$version-win-x64-portable.zip"
Compress-Archive -Path "$app\*" -DestinationPath $zip -CompressionLevel Optimal
$mb = [math]::Round(((Get-ChildItem $app -Recurse -File | Measure-Object Length -Sum).Sum) / 1MB, 1)
Write-Host "Version $version ; dossier $app ($mb Mo) ; zip $zip ($([math]::Round((Get-Item $zip).Length/1MB,1)) Mo)"
