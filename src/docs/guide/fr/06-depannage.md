# Dépannage

## Premier réflexe : les diagnostics

```powershell
& "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe" --diagnostics | Out-Host
```

Ils vérifient la configuration, Git, les dossiers surveillés (avec un examen d'essai de chaque dépôt), la base, la
dernière session de l'agent, les sauvegardes et l'IA locale. Le résultat est aussi écrit dans
`%LOCALAPPDATA%\Nisaba\diagnostics.txt`.

## Arrêter et redémarrer l'agent

- **Arrêter** : Gestionnaire des tâches > Détails > `Nisaba.exe` > Fin de tâche, ou dans PowerShell :

  ```powershell
  Get-Process Nisaba | Stop-Process
  ```

- **Démarrer** : double-cliquez le raccourci *Nisaba* du dossier Démarrage (`shell:startup` dans
  l'Explorateur), ou fermez puis rouvrez votre session Windows.

Un arrêt forcé est sans danger pour l'historique ; il apparaît seulement comme « arrêt non propre » dans
Santé > Fiabilité.

## L'interface ne s'ouvre pas

| Message | Cause et solution |
| --- | --- |
| « L'agent n'est pas lancé » | Démarrez l'agent (voir ci-dessus), puis rouvrez le raccourci |
| « Agent injoignable » dans le navigateur | L'agent s'est arrêté ou redémarre : attendez quelques secondes et rouvrez le raccourci |
| « Accès protégé » / session expirée | Rouvrez le raccourci du menu Démarrer : il crée une nouvelle session |
| Rien ne se passe | `uiEnabled` est peut-être à false, ou la configuration est invalide : lancez les diagnostics |

## L'agent ne démarre pas

Le code de sortie et les journaux (`logs\agent-AAAAMMJJ.log`) indiquent la raison :

| Code | Signification | Que faire |
| --- | --- | --- |
| 2 | Configuration invalide | Lisez le message des diagnostics, corrigez `config.json` |
| 3 | Base illisible | Voir « Base illisible » ci-dessous |
| 4 | Un agent tourne déjà | Normal : une seule instance par utilisateur |
| 5 | Interface indisponible (`--open`) | L'agent est arrêté ou en cours de démarrage |
| 6 | Sauvegarde ou restauration impossible (`--backup`, `--restore-backup`) | Base absente, fichier déjà existant, sauvegarde abîmée ou trop récente |

**Base illisible.** Si le message parle d'une base « plus récente que cet agent », elle a été mise à niveau par une
version plus récente : réinstallez cette version, ou restaurez une sauvegarde (voir
[Mise à jour](05-mise-a-jour.md)). Si la sauvegarde avant mise à niveau a échoué, libérez de la place sur le disque.

## Un dépôt n'apparaît pas ou est en échec

- **Absent** : son dossier n'est pas sous une des `roots`, est trop profond (`maxDepth`) ou dans un dossier exclu.
  La recherche de nouveaux dépôts a lieu toutes les 10 minutes.
- **« Collecte en échec »** : le détail de l'erreur est affiché dans l'événement. Causes fréquentes :
  - « dépôt refusé » : le dépôt déclare son propre filtre Git ; s'il est à vous, ajoutez-le à `trustedRepositories` ;
  - « délai dépassé » : disque lent, antivirus ou très gros dépôt ; augmentez `commandTimeoutSeconds` ;
  - « dossier introuvable » : le dépôt a été déplacé ou supprimé.
- **Fichiers modifiés en rafale** (Santé) : un outil réécrit sans cesse un fichier. Ajoutez son dossier à
  `excludedPaths`, ou ignorez-le dans le `.gitignore` du dépôt.

## Rapports d'activité

| Message | Que faire |
| --- | --- |
| « IA locale désactivée » | Activez la section `ai` (voir [Rapports](03-rapports.md)) et redémarrez l'agent |
| « Serveur Ollama injoignable » | Lancez Ollama (icône dans la zone de notification), puis rechargez la page |
| « Modèle non installé » | `ollama pull <modèle>`, et vérifiez que `ai.model` correspond exactement à `ollama list` |
| « délai dépassé » | Modèle trop lent pour ce poste : choisissez un modèle plus petit, ou augmentez `ai.stepTimeoutSeconds` |
| Résumé en anglais ou incomplet | Essayez un modèle plus grand ; vérifiez la langue choisie ; corrigez à la relecture |
| Aucun client mail ne s'ouvre | Téléchargez le brouillon `.eml` et ouvrez-le ; vérifiez l'application par défaut des fichiers `.eml` |

## Ce qu'il faut transmettre au support

- le fichier `diagnostics.txt` ;
- le journal du jour concerné (`logs\agent-AAAAMMJJ.log`) ;
- le bilan `report.txt` (produit par `--report`), si le problème concerne la détection.

Relisez-les avant de les envoyer : ils contiennent les chemins et les noms de vos dépôts, mais jamais le contenu de
vos fichiers. N'envoyez **jamais** le fichier `ui-token` : c'est la clé d'accès à votre historique.

## Sur un Mac

L'agent est lancé par launchd. Pour l'arrêter, le relancer ou voir son état, dans le Terminal :

```sh
launchctl bootout gui/$(id -u)/io.github.sa-bo27.nisaba
launchctl bootstrap gui/$(id -u) ~/Library/LaunchAgents/io.github.sa-bo27.nisaba.plist
launchctl print gui/$(id -u)/io.github.sa-bo27.nisaba | head -20
```

- **« Nisaba ne peut pas être ouvert »** : le programme est en quarantaine. Relancez `install.sh` depuis une archive
  vérifiée ; il propose de retirer la quarantaine.
- **L'agent ne démarre plus à l'ouverture de session** : dans *Réglages Système > Général > Ouverture*, vérifiez que
  Nisaba est autorisé à s'exécuter en arrière-plan. Les diagnostics indiquent si l'agent launchd est présent
  (ligne *Démarrage*).
- **Un dépôt manque** : il est peut-être hors des dossiers surveillés par défaut (voir [Installation](01-installation.md)).
