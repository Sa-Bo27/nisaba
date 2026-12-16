<#
.SYNOPSIS
  Installe Nisaba pour l'utilisateur courant, sans droits administrateur.

.DESCRIPTION
  - copie l'agent dans %LOCALAPPDATA%\Nisaba\bin ;
  - crée un raccourci dans le dossier Démarrage (shell:startup) : l'agent démarre à chaque connexion ;
  - crée un raccourci « Nisaba » dans le menu Démarrer, qui ouvre l'interface ;
  - affiche les diagnostics puis lance l'agent.
  Aucun service Windows, aucune clé de registre machine, aucune élévation (UAC).

  Mise à jour : relancer ce script depuis la nouvelle version. L'historique est conservé ; la version
  installée est gardée dans bin.previous (retour arrière : rollback-user-startup.ps1) et l'agent sauvegarde
  la base avant de la mettre à niveau. Une version plus ancienne que celle installée est refusée, sauf
  avec -AllowDowngrade. Réinstaller la même version répare l'installation.

.PARAMETER NoStart
  Installe sans lancer l'agent tout de suite (il démarrera à la prochaine connexion).

.PARAMETER AllowDowngrade
  Accepte d'installer une version plus ancienne que celle installée. Préférer rollback-user-startup.ps1,
  qui remet aussi la base dans l'état que cette version sait lire.

.PARAMETER RollbackOnFailure
  Si les diagnostics échouent après une mise à jour, revient automatiquement à la version précédente.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File .\install-user-startup.ps1
#>
[CmdletBinding()]
param(
    [switch]$NoStart,
    [switch]$AllowDowngrade,
    [switch]$RollbackOnFailure
)

$ErrorActionPreference = 'Stop'

$exeName = 'Nisaba.exe'
$sourceDirectory = $PSScriptRoot
$installRoot = Join-Path $env:LOCALAPPDATA 'Nisaba'
$binDirectory = Join-Path $installRoot 'bin'
$previousDirectory = Join-Path $installRoot 'bin.previous'
$installFile = Join-Path $installRoot 'install.json'
$exePath = Join-Path $binDirectory $exeName
$shortcutPath = Join-Path ([Environment]::GetFolderPath('Startup')) 'Nisaba.lnk'
$menuShortcutPath = Join-Path ([Environment]::GetFolderPath('Programs')) 'Nisaba.lnk'
$guideShortcutPath = Join-Path ([Environment]::GetFolderPath('Programs')) 'Guide Nisaba.lnk'

if (-not (Test-Path (Join-Path $sourceDirectory $exeName))) {
    throw "$exeName introuvable dans $sourceDirectory. Lancer ce script depuis le dossier publié."
}

# Authenticité du paquet, vérifiée avant de modifier quoi que ce soit. Un binaire signé dont la signature
# ne correspond plus a été modifié après sa construction : l'installation s'arrête. Un binaire non signé
# est seulement signalé (paquets actuels) : l'archive doit alors avoir été vérifiée avant extraction
# (SHA256SUMS.txt ou gh attestation verify, voir INSTALL.txt).
$unsigned = @()
foreach ($binary in Get-ChildItem -Path $sourceDirectory -File | Where-Object { $_.Extension -in '.exe', '.dll' }) {
    $signature = Get-AuthenticodeSignature -FilePath $binary.FullName
    if ($signature.Status -eq 'NotSigned') {
        $unsigned += $binary.Name
    }
    elseif ($signature.Status -ne 'Valid') {
        throw "Signature de $($binary.Name) invalide ($($signature.Status)) : fichier modifié ou éditeur non reconnu. Installation annulée."
    }
}
if ($unsigned.Count -gt 0) {
    Write-Warning "Fichiers non signés : $($unsigned -join ', '). Installez uniquement une archive dont vous avez vérifié l'empreinte SHA-256 ou l'attestation (voir INSTALL.txt)."
}

# Version X.Y.Z (sans métadonnées de build) d'un texte comme « Nisaba 1.0.0 » ou « 1.0.0+abc ».
function Get-CoreVersion([string]$text) {
    if ($text -match '(\d+)\.(\d+)\.(\d+)') { return [version]"$($Matches[1]).$($Matches[2]).$($Matches[3])" }
    return $null
}

# Lance l'agent (application sans console) et renvoie ses lignes de sortie. « $x = & agent.exe » ne capture rien :
# PowerShell n'attend pas une application Windows et ne redirige pas sa sortie. Start-Process le fait, via un fichier.
function Invoke-Agent([string]$exe, [string[]]$arguments) {
    $outputFile = [IO.Path]::GetTempFileName()
    try {
        $process = Start-Process -FilePath $exe -ArgumentList $arguments -RedirectStandardOutput $outputFile -NoNewWindow -Wait -PassThru
        return [pscustomobject]@{ ExitCode = $process.ExitCode; Lines = @(Get-Content $outputFile -Encoding UTF8) }
    }
    finally {
        Remove-Item $outputFile -Force -ErrorAction SilentlyContinue
    }
}

# Version du paquet : demandée à son agent (--version, première ligne stable ; troisième ligne : schéma de base).
$packageInfo = @((Invoke-Agent (Join-Path $sourceDirectory $exeName) @('--version')).Lines)
$packageVersionText = if ($packageInfo.Count -gt 0) { ($packageInfo[0] -replace '^Nisaba\s+', '').Trim() } else { '' }
$packageVersion = Get-CoreVersion $packageVersionText
if ($null -eq $packageVersion) { throw "Version du paquet illisible ($($packageInfo -join ' / '))." }
$packageSchema = $null
if (($packageInfo -join "`n") -match 'v(\d+)\s*$') { $packageSchema = [int]$Matches[1] }

# Version installée : install.json (depuis la 1.0), sinon la version inscrite dans l'exécutable (0.5 et avant).
# On ne lance jamais l'ancien exécutable : sans --version, il démarrerait l'agent.
$installed = $null
if (Test-Path $installFile) {
    $installed = Get-Content $installFile -Raw | ConvertFrom-Json
}
elseif (Test-Path $exePath) {
    $installed = [pscustomobject]@{
        version         = ((Get-Item $exePath).VersionInfo.ProductVersion -split '\+')[0]
        schemaVersion   = $null
        installedAtUtc  = $null
    }
}
$installedVersion = if ($installed) { Get-CoreVersion $installed.version } else { $null }

if ($installedVersion -and $packageVersion -lt $installedVersion -and -not $AllowDowngrade) {
    throw ("La version $($installed.version) est installée, ce paquet est la $packageVersionText (plus ancienne). " +
        "Pour revenir à la version précédente, utiliser rollback-user-startup.ps1 (il restaure aussi la base). " +
        "Sinon, relancer avec -AllowDowngrade : la base mise à niveau par la version récente devra alors être restaurée (--restore-backup).")
}
$isUpgrade = $installedVersion -and $packageVersion -ne $installedVersion

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if ((New-Object Security.Principal.WindowsPrincipal($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Warning "PowerShell est lancé en administrateur : ce n'est pas nécessaire. L'installation reste limitée à votre profil."
}

# Mise à jour : arrêter l'agent installé pour pouvoir remplacer ses fichiers.
# L'arrêt est brutal mais sans risque : SQLite (mode WAL) reste cohérent.
$running = Get-Process -Name 'Nisaba' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exePath }
foreach ($process in $running) {
    Write-Host "Arrêt de l'agent en cours (PID $($process.Id))..."
    Stop-Process -Id $process.Id -Force
    $process.WaitForExit(10000) | Out-Null
}

# Changement de version : la version installée est gardée telle quelle dans bin.previous (une seule).
# Même version : réparation, bin est simplement remplacé et bin.previous ne change pas.
if (Test-Path $binDirectory) {
    if ($isUpgrade) {
        if (Test-Path $previousDirectory) { Remove-Item $previousDirectory -Recurse -Force }
        Move-Item $binDirectory $previousDirectory
        Write-Host "Version $($installed.version) conservée dans $previousDirectory (retour arrière possible)."
    }
    else {
        Remove-Item $binDirectory -Recurse -Force
    }
}

New-Item -ItemType Directory -Path $binDirectory -Force | Out-Null
Get-ChildItem -Path $sourceDirectory -File |
    Where-Object { $_.Extension -ne '.ps1' -and $_.Name -ne 'INSTALL.txt' } |
    Copy-Item -Destination $binDirectory -Force
Copy-Item (Join-Path $sourceDirectory 'uninstall-user-startup.ps1') $installRoot -Force
Copy-Item (Join-Path $sourceDirectory 'rollback-user-startup.ps1') $installRoot -Force

# Interface web : copiée dans un bin neuf (les noms de fichiers changent à chaque version).
$webRoot = Join-Path $binDirectory 'wwwroot'
if (Test-Path (Join-Path $sourceDirectory 'wwwroot')) {
    Copy-Item (Join-Path $sourceDirectory 'wwwroot') $webRoot -Recurse -Force
}
else {
    Write-Warning "Dossier wwwroot absent du paquet : l'agent tournera sans interface web."
}

# Les fichiers extraits d'un .zip téléchargé portent la marque « provenant d'Internet » (Mark of the Web),
# qui ferait apparaître un avertissement de sécurité à chaque connexion. Unblock-File retire cette marque
# sur les fichiers copiés : SmartScreen ne vérifiera plus leur réputation au lancement. C'est pourquoi
# la signature est contrôlée plus haut, et l'archive doit avoir été vérifiée avant extraction.
# AppLocker, WDAC et l'antivirus ne sont pas concernés : ils s'appliquent toujours.
Get-ChildItem -Path $binDirectory -File -Recurse | Unblock-File

$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $exePath
$shortcut.WorkingDirectory = $binDirectory
$shortcut.WindowStyle = 7
$shortcut.Description = 'Nisaba - surveillance locale des dépôts Git (lecture seule)'
$shortcut.Save()

# Menu Démarrer : ouvre l'interface de l'agent en cours d'exécution (--open), dans le profil seulement.
$menuShortcut = $shell.CreateShortcut($menuShortcutPath)
$menuShortcut.TargetPath = $exePath
$menuShortcut.Arguments = '--open'
$menuShortcut.WorkingDirectory = $binDirectory
$menuShortcut.IconLocation = "$exePath,0"
$menuShortcut.Description = 'Ouvrir l''interface de Nisaba'
$menuShortcut.Save()

# Guide utilisateur, dans la langue de Windows (anglais si elle n'est pas le français) ; page locale, hors ligne.
$guideLanguage = if ((Get-UICulture).TwoLetterISOLanguageName -eq 'fr') { 'fr' } else { 'en' }
$guidePath = Join-Path $binDirectory "GUIDE.$guideLanguage.html"
if (Test-Path $guidePath) {
    $guideShortcut = $shell.CreateShortcut($guideShortcutPath)
    $guideShortcut.TargetPath = $guidePath
    $guideShortcut.Description = 'Guide d''utilisation de Nisaba'
    $guideShortcut.Save()
}

# Ce qui est installé, et ce qui l'était avant (retour arrière). Écrit avant les diagnostics : la mise à niveau
# de la base (et sa sauvegarde) a lieu à leur première ouverture par le nouvel agent, donc après installedAtUtc.
$record = [ordered]@{
    version                = $packageVersionText
    schemaVersion          = $packageSchema
    installedAtUtc         = [DateTime]::UtcNow.ToString('o')
    previousVersion        = $null
    previousSchemaVersion  = $null
    previousInstalledAtUtc = $null
}
if ($isUpgrade) {
    $record.previousVersion = $installed.version
    $record.previousSchemaVersion = $installed.schemaVersion
    $record.previousInstalledAtUtc = $installed.installedAtUtc
}
elseif ($installed -and (Test-Path $installFile)) {
    # Réparation : la version précédente (bin.previous) reste celle d'avant.
    $record.previousVersion = $installed.previousVersion
    $record.previousSchemaVersion = $installed.previousSchemaVersion
    $record.previousInstalledAtUtc = $installed.previousInstalledAtUtc
}
$record | ConvertTo-Json | Set-Content -Path $installFile -Encoding UTF8

Write-Host ''
Write-Host 'Diagnostics :'
# Le tube force PowerShell à attendre la fin de l'exécutable (application sans console).
& $exePath --diagnostics | Out-Host
if ($LASTEXITCODE -ne 0) {
    if ($isUpgrade -and $RollbackOnFailure) {
        Write-Warning 'Les diagnostics de la nouvelle version échouent : retour à la version précédente.'
        & (Join-Path $installRoot 'rollback-user-startup.ps1') -Force -NoStart:$NoStart
        throw "Mise à jour vers $packageVersionText annulée (voir $installRoot\diagnostics.txt)."
    }
    Write-Warning "Les diagnostics signalent un problème (voir ci-dessus, ou $installRoot\diagnostics.txt)."
    if ($isUpgrade) {
        Write-Warning "Pour revenir à la version $($installed.version) : powershell -NoProfile -ExecutionPolicy Bypass -File `"$installRoot\rollback-user-startup.ps1`""
    }
}

if (-not $NoStart) {
    Start-Process -FilePath $exePath -WorkingDirectory $binDirectory
}

Write-Host ''
if ($isUpgrade) { Write-Host "Mise à jour     : $($installed.version) -> $packageVersionText" }
else { Write-Host "Version         : $packageVersionText" }
Write-Host "Installé dans  : $binDirectory"
Write-Host "Démarrage auto : $shortcutPath"
Write-Host "Interface      : menu Démarrer > Nisaba (ou Nisaba.exe --open)"
if (Test-Path $guidePath) { Write-Host "Guide          : menu Démarrer > Guide Nisaba ($guidePath)" }
Write-Host "Configuration  : $installRoot\config.json (redémarrer l'agent après modification)"
Write-Host "Historique     : $installRoot\data\changes.db"
Write-Host "Logs           : $installRoot\logs"
if (Test-Path $previousDirectory) { Write-Host "Retour arrière : powershell -NoProfile -ExecutionPolicy Bypass -File `"$installRoot\rollback-user-startup.ps1`"" }
Write-Host "Désinstaller   : powershell -NoProfile -ExecutionPolicy Bypass -File `"$installRoot\uninstall-user-startup.ps1`""
if (-not $NoStart) { Write-Host 'Agent lancé.' } else { Write-Host 'Agent non lancé (-NoStart) : il démarrera à la prochaine connexion.' }
