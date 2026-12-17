# Mise à jour et retour arrière

L'outil ne cherche jamais de nouvelle version sur Internet : vous décidez quand mettre à jour, à partir d'une
archive que vous avez vérifiée.

## Mettre à jour

1. Téléchargez et **vérifiez** la nouvelle archive comme pour une première installation (voir
   [Installation](01-installation.md)).
2. Extrayez-la, puis lancez son script d'installation depuis son dossier :

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\install-user-startup.ps1
   ```

Le script arrête l'agent, installe la nouvelle version et la relance. Il affiche par exemple
`Mise à jour : 0.5.0 -> 1.0.0`. Votre historique et votre configuration sont conservés.

- Une version **plus ancienne** que celle installée est refusée : utilisez plutôt le retour arrière ci-dessous.
  L'option `-AllowDowngrade` force l'installation, mais la base devra alors être restaurée à la main.
- Réinstaller **la même version** répare l'installation (fichiers manquants ou abîmés).
- Avec `-RollbackOnFailure`, le script revient automatiquement à la version précédente si la nouvelle échoue à
  ses diagnostics.

Pour connaître la version installée :

```powershell
& "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe" --version | Out-Host
```

## Ce que la mise à jour conserve

- **L'ancienne version du programme**, dans `bin.previous`. Une seule est gardée : celle d'avant la mise à jour.
- **Une sauvegarde de la base.** Quand une nouvelle version doit faire évoluer la structure de la base, elle la
  copie d'abord dans `data\backups` (par exemple `changes-v7-20261111T090000Z.db`). Les trois sauvegardes les plus
  récentes sont gardées. Si la copie est impossible (disque plein), la base n'est pas modifiée et l'agent ne démarre
  pas : libérez de la place, puis relancez-le.
- **Votre configuration** : l'agent n'écrit jamais dans `config.json` après l'avoir créé. Les fichiers créés par
  les versions précédentes restent valides.

## Revenir à la version précédente

Si la nouvelle version pose problème :

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Nisaba\rollback-user-startup.ps1"
```

Le script annonce ce qu'il va faire et demande de taper `OUI`. Puis il :

1. arrête l'agent ;
2. si la mise à jour a fait évoluer la base, la remet dans son état **juste avant la mise à jour**. Les changements
   détectés depuis sont perdus ; la base actuelle est gardée à part, dans `data\changes-replaced-….db` ;
3. remet l'ancienne version du programme en place et relance l'agent.

Options : `-Force` (sans confirmation), `-NoStart` (sans relancer l'agent). Un seul retour arrière est possible :
la version d'avant la précédente n'est pas conservée. Pour réessayer la mise à jour plus tard, relancez le script
d'installation de la nouvelle version.

## Sauvegardes de la base

Les commandes utilisées par le retour arrière sont aussi disponibles directement :

```powershell
$agent = "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe"
& $agent --list-backups | Out-Host                 # sauvegardes, de la plus récente à la plus ancienne
& $agent --backup "D:\sauvegardes\changes.db" | Out-Host   # copie manuelle, agent en marche ou non
& $agent --restore-backup latest | Out-Host        # restaure la plus récente
& $agent --restore-backup "C:\…\changes-v7-….db" | Out-Host
```

La restauration n'est possible que **quand l'agent est arrêté**. Elle vérifie d'abord que la sauvegarde est intacte
et lisible par cette version ; sinon, rien n'est modifié. La base remplacée est toujours gardée à part.

Pour une sauvegarde de votre historique (avant un changement de poste, par exemple), utilisez `--backup` : la copie
est cohérente même pendant que l'agent tourne. Ne copiez pas `changes.db` à la main pendant que l'agent tourne : les
dernières écritures sont encore dans le fichier journal `changes.db-wal`. Pour retrouver aussi votre configuration,
copiez `config.json`.

## Sur un Mac

Téléchargez et vérifiez la nouvelle version comme à l'installation, puis lancez son `install.sh`. Les options sont
les mêmes que sous Windows, en minuscules : `--no-start`, `--allow-downgrade`, `--rollback-on-failure`. Pour revenir
à la version précédente :

```sh
bash ~/Library/Application\ Support/Nisaba/rollback.sh
```

`rollback.sh` accepte `--force` (sans confirmation) et `--no-start`.
