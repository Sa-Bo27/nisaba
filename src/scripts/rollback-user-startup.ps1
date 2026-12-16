<#
.SYNOPSIS
  Revient à la version précédente de Nisaba (celle gardée dans bin.previous), sans droits administrateur.

.DESCRIPTION
  - arrête l'agent ;
  - si la mise à jour a fait évoluer la base, la remet dans l'état d'avant la mise à jour, à partir de la
    sauvegarde que l'agent crée automatiquement avant chaque mise à niveau (data\backups). Les changements
    détectés depuis la mise à jour sont alors perdus ; la base remplacée est gardée (data\changes-replaced-*.db) ;
  - remet le programme précédent en place, met à jour install.json et relance l'agent.
  Rien n'est modifié sans confirmation, sauf avec -Force. Un seul niveau de retour arrière : la version
  d'avant la précédente n'est pas conservée.

.PARAMETER Force
  Ne demande pas de confirmation (usage scripté, ou appel par install-user-startup.ps1 -RollbackOnFailure).

.PARAMETER NoStart
  Ne relance pas l'agent (il démarrera à la prochaine connexion).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Nisaba\rollback-user-startup.ps1"
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [switch]$NoStart
)

$ErrorActionPreference = 'Stop'

$installRoot = Join-Path $env:LOCALAPPDATA 'Nisaba'
$binDirectory = Join-Path $installRoot 'bin'
$previousDirectory = Join-Path $installRoot 'bin.previous'
$discardDirectory = Join-Path $installRoot 'bin.rolledback'
$installFile = Join-Path $installRoot 'install.json'
$exeName = 'Nisaba.exe'
$exePath = Join-Path $binDirectory $exeName
$backupDirectory = Join-Path $installRoot 'data\backups'

if (-not (Test-Path (Join-Path $previousDirectory $exeName))) {
    throw "Aucune version précédente dans $previousDirectory : rien à restaurer."
}
if (-not (Test-Path $installFile)) {
    throw "$installFile introuvable : impossible de savoir quelle mise à jour annuler."
}

$installed = Get-Content $installFile -Raw | ConvertFrom-Json
$previousVersion = if ($installed.previousVersion) { $installed.previousVersion } else { ((Get-Item (Join-Path $previousDirectory $exeName)).VersionInfo.ProductVersion -split '\+')[0] }

# Base à restaurer : la plus ancienne sauvegarde créée depuis l'installation de la version actuelle, c'est-à-dire
# l'état de la base juste avant que cette version la mette à niveau. Aucune : le schéma n'a pas changé.
$restore = $null
# PowerShell 7 convertit déjà les dates ISO de ConvertFrom-Json ; Windows PowerShell 5.1 les laisse en texte.
$installedAt = if ($installed.installedAtUtc -is [DateTime]) { $installed.installedAtUtc.ToUniversalTime() }
    else { [DateTime]::Parse($installed.installedAtUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AdjustToUniversal) }
if (Test-Path $backupDirectory) {
    $restore = Get-ChildItem -Path $backupDirectory -Filter 'changes-v*.db' -File |
        Where-Object { $_.Name -match '^changes-v\d+-(\d{8}T\d{6}Z)\.db$' } |
        ForEach-Object {
            $at = [DateTime]::ParseExact($Matches[1], "yyyyMMdd'T'HHmmss'Z'", [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal)
            [pscustomobject]@{ File = $_; At = $at }
        } |
        # Horodatage du nom à la seconde près : une seconde de marge avec l'heure d'installation.
        Where-Object { $_.At -ge $installedAt.AddSeconds(-1) } |
        Sort-Object At |
        Select-Object -First 1
}

Write-Host "Retour arrière : $($installed.version) -> $previousVersion"
if ($restore) {
    Write-Host "La base sera remise dans son état du $($restore.At.ToLocalTime()) (sauvegarde $($restore.File.Name))."
    Write-Host 'Les changements détectés depuis la mise à jour seront perdus (la base actuelle est gardée à part).'
}
else {
    Write-Host 'La base n''a pas changé de schéma depuis la mise à jour : elle est conservée telle quelle.'
}

if (-not $Force) {
    $answer = Read-Host 'Continuer ? Tapez OUI pour confirmer'
    if ($answer -cne 'OUI') {
        Write-Host 'Retour arrière annulé : rien n''a été modifié.'
        return
    }
}

$running = Get-Process -Name 'Nisaba' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exePath }
foreach ($process in $running) {
    Write-Host "Arrêt de l'agent (PID $($process.Id))..."
    Stop-Process -Id $process.Id -Force
    $process.WaitForExit(10000) | Out-Null
}

# Restauration faite par l'agent actuel : il connaît les sauvegardes et vérifie leur intégrité. L'agent
# précédent ne propose peut-être pas --restore-backup (0.5 et avant).
if ($restore) {
    & $exePath --restore-backup $restore.File.FullName | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Restauration de la base impossible (code $LASTEXITCODE) : programme et base inchangés."
    }
}

if (Test-Path $discardDirectory) { Remove-Item $discardDirectory -Recurse -Force }
Move-Item $binDirectory $discardDirectory
Move-Item $previousDirectory $binDirectory
Remove-Item $discardDirectory -Recurse -Force

[ordered]@{
    version                = $previousVersion
    schemaVersion          = $installed.previousSchemaVersion
    installedAtUtc         = if ($installed.previousInstalledAtUtc) { $installed.previousInstalledAtUtc } else { [DateTime]::UtcNow.ToString('o') }
    previousVersion        = $null
    previousSchemaVersion  = $null
    previousInstalledAtUtc = $null
} | ConvertTo-Json | Set-Content -Path $installFile -Encoding UTF8

if (-not $NoStart) {
    Start-Process -FilePath $exePath -WorkingDirectory $binDirectory
}

Write-Host "Version $previousVersion remise en place$(if ($NoStart) { '' } else { ' et relancée' })."
Write-Host 'Pour réessayer la mise à jour plus tard : relancer install-user-startup.ps1 depuis la nouvelle version.'
