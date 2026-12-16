<#
.SYNOPSIS
  Désinstalle Nisaba pour l'utilisateur courant, sans droits administrateur.

.DESCRIPTION
  Arrête l'agent, supprime le raccourci de démarrage et les fichiers du programme (y compris la version
  précédente gardée pour le retour arrière). L'historique (data\changes.db et ses sauvegardes data\backups),
  la configuration et les logs sont CONSERVÉS par défaut :
  leur suppression est demandée explicitement et doit être confirmée.

.PARAMETER KeepData
  Conserve l'historique sans poser la question.

.PARAMETER RemoveData
  Supprime aussi l'historique, la configuration et les logs (confirmation demandée).

.PARAMETER Force
  Avec -RemoveData : supprime sans demander de confirmation (usage scripté).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Nisaba\uninstall-user-startup.ps1"
#>
[CmdletBinding()]
param(
    [switch]$KeepData,
    [switch]$RemoveData,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

# Attention : les noms de variables PowerShell ne tiennent pas compte de la casse ;
# aucune variable locale ne doit reprendre le nom d'un paramètre ($RemoveData, $Force...).

if ($KeepData -and $RemoveData) { throw '-KeepData et -RemoveData sont incompatibles.' }

$installRoot = Join-Path $env:LOCALAPPDATA 'Nisaba'
$binDirectory = Join-Path $installRoot 'bin'
$previousDirectory = Join-Path $installRoot 'bin.previous'
$exePath = Join-Path $binDirectory 'Nisaba.exe'
$shortcutPath = Join-Path ([Environment]::GetFolderPath('Startup')) 'Nisaba.lnk'
$menuShortcutPath = Join-Path ([Environment]::GetFolderPath('Programs')) 'Nisaba.lnk'
$guideShortcutPath = Join-Path ([Environment]::GetFolderPath('Programs')) 'Guide Nisaba.lnk'

$running = Get-Process -Name 'Nisaba' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exePath }
foreach ($process in $running) {
    Write-Host "Arrêt de l'agent (PID $($process.Id))..."
    Stop-Process -Id $process.Id -Force
    $process.WaitForExit(10000) | Out-Null
}

if (Test-Path $shortcutPath) {
    Remove-Item $shortcutPath -Force
    Write-Host "Raccourci de démarrage supprimé."
}

if (Test-Path $menuShortcutPath) {
    Remove-Item $menuShortcutPath -Force
    Write-Host "Raccourci du menu Démarrer supprimé."
}

if (Test-Path $guideShortcutPath) {
    Remove-Item $guideShortcutPath -Force
}

if (Test-Path $binDirectory) {
    Remove-Item $binDirectory -Recurse -Force
    Write-Host "Programme supprimé : $binDirectory"
}

# Version précédente (retour arrière) et fichiers d'installation : ils appartiennent au programme.
if (Test-Path $previousDirectory) {
    Remove-Item $previousDirectory -Recurse -Force
    Write-Host "Version précédente supprimée : $previousDirectory"
}
foreach ($file in 'install.json', 'rollback-user-startup.ps1') {
    $path = Join-Path $installRoot $file
    if (Test-Path $path) { Remove-Item $path -Force }
}

$deleteData = $false
if ($RemoveData -and $Force) {
    $deleteData = $true
}
elseif ($RemoveData -or -not $KeepData) {
    Write-Host ''
    Write-Host "L'historique des changements, la configuration et les logs se trouvent dans $installRoot."
    $answer = Read-Host 'Les supprimer DÉFINITIVEMENT ? Tapez OUI pour confirmer (Entrée = conserver)'
    $deleteData = ($answer -ceq 'OUI')
}

if ($deleteData) {
    Remove-Item $installRoot -Recurse -Force
    Write-Host "Données supprimées : $installRoot"
}
else {
    Write-Host "Données conservées : $installRoot"
    Write-Host "(une réinstallation reprendra l'historique existant)"
}

Write-Host 'Désinstallation terminée.'
