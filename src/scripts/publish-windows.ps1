<#
.SYNOPSIS
  Publie l'agent pour Windows x64 : exécutable autonome (aucun .NET à installer), interface web
  (Angular, construite au passage : Node.js requis) et scripts d'installation.

.PARAMETER SkipFrontendBuild
  Réutilise l'interface déjà construite (src/frontend/dist) au lieu de lancer npm (ex. en CI).

.EXAMPLE
  .\publish-windows.ps1 -Version 0.1.0
  Produit artifacts\Nisaba-0.1.0-win-x64\ et l'archive .zip correspondante.
#>
[CmdletBinding()]
param(
    [string]$Version = '1.0.0',
    [switch]$SkipFrontendBuild,
    [string]$ArtifactsDirectory = (Join-Path $PSScriptRoot '..\..\artifacts')
)

$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot '..\ChangeIntelligence.Agent\ChangeIntelligence.Agent.csproj'
$name = "Nisaba-$Version-win-x64"
$output = Join-Path $ArtifactsDirectory $name
$zip = "$output.zip"

if (Test-Path $output) { Remove-Item $output -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }

# Fichier unique, sauf la bibliothèque native SQLite (e_sqlite3.dll) laissée à côté de l'exécutable :
# l'extraire dans %TEMP% au lancement est souvent bloqué par les politiques de sécurité d'entreprise.
dotnet publish $project `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    --output $output `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=false `
    -p:DebugType=None `
    -p:Version=$Version `
    -p:BuildFrontend=$(if ($SkipFrontendBuild) { 'false' } else { 'true' })
if ($LASTEXITCODE -ne 0) { throw "dotnet publish a échoué (code $LASTEXITCODE)." }

Copy-Item (Join-Path $PSScriptRoot 'install-user-startup.ps1') $output
Copy-Item (Join-Path $PSScriptRoot 'uninstall-user-startup.ps1') $output
Copy-Item (Join-Path $PSScriptRoot 'rollback-user-startup.ps1') $output
Copy-Item (Join-Path $PSScriptRoot 'INSTALL.txt') $output

# Guide utilisateur (D32) : une page HTML autonome par langue, produite à partir de docs\guide (Node.js, sans dépendance).
& node (Join-Path $PSScriptRoot 'build-guide.mjs') $output
if ($LASTEXITCODE -ne 0) { throw "Construction du guide utilisateur impossible (code $LASTEXITCODE)." }

Compress-Archive -Path (Join-Path $output '*') -DestinationPath $zip

Write-Host ''
Write-Host "Publié : $output"
Write-Host "Archive : $zip"
Get-ChildItem $output | Format-Table Name, @{ Label = 'Taille (Mo)'; Expression = { '{0:N1}' -f ($_.Length / 1MB) } } -AutoSize
