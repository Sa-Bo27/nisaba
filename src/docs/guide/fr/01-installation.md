# Installation

Nisaba surveille les dépôts Git de votre poste et garde l'historique de ce qui s'y passe :
commits, changements de branche, fichiers modifiés. Il peut aussi rédiger, avec une IA installée sur votre
poste, un compte rendu de votre activité que vous relisez avant de l'envoyer.

## Ce que l'outil fait, et ce qu'il ne fait pas

**Il fait :**

- repérer les dépôts Git de votre profil (dossiers `source`, `repos`, `Projects`, `Documents\Git` par défaut) ;
- les examiner toutes les 20 secondes et enregistrer ce qui change, dans une base locale ;
- vous alerter quand une règle est déclenchée : commit sur `main`, fichier sensible (`.env`, clé privée) modifié,
  conflit de fusion, changement à risque élevé ;
- afficher tout cela dans une interface web locale, en français ou en anglais ;
- en option, préparer un brouillon de compte rendu d'activité, que vous relisez puis envoyez depuis Outlook.

**Il ne fait pas :**

- **modifier vos dépôts** : il les lit seulement. Il ne lance jamais `commit`, `checkout`, `reset`, `push` ni `fetch` ;
- **envoyer quoi que ce soit hors de votre poste** : pas de serveur, pas de télémétrie, pas de compte en ligne.
  L'interface n'est accessible que depuis votre poste (adresse `127.0.0.1`). L'IA, si vous l'activez, tourne
  elle aussi sur votre poste ;
- **stocker le contenu de vos fichiers** : seulement les noms, les tailles et les dates. Les seules exceptions
  sont le texte des comptes rendus et, pendant leur préparation, ce que vous avez accepté d'envoyer à l'IA locale
  (voir [Confidentialité](07-confidentialite.md)) ;
- **demander des droits administrateur** : tout s'installe dans votre profil, sans service Windows.

## Prérequis

- Windows 10 ou 11, avec un compte utilisateur ordinaire.
- [Git pour Windows](https://git-scm.com/download/win) installé (la commande `git` doit fonctionner).
- Pour les comptes rendus d'activité seulement : [Ollama](https://ollama.com) (voir [Rapports](03-rapports.md)).

Le programme contient tout ce dont il a besoin : il n'y a pas de .NET ni de Node.js à installer.

> Si une règle de votre entreprise bloque les scripts PowerShell ou les programmes téléchargés, demandez
> l'autorisation au service informatique. Ne contournez pas ces contrôles.

## Vérifier l'archive avant de l'installer

Téléchargez l'archive `Nisaba-<version>-win-x64.zip` **uniquement** depuis la page *Releases* du
projet sur GitHub, jamais depuis une copie transmise par quelqu'un. Avant de l'extraire, vérifiez son empreinte :

```powershell
Get-FileHash .\Nisaba-<version>-win-x64.zip -Algorithm SHA256
```

Le résultat doit être identique à la ligne correspondante du fichier `SHA256SUMS.txt`, publié sur la même page.
Avec GitHub CLI, vous pouvez aussi vérifier que l'archive a bien été construite par le projet :

```powershell
gh attestation verify .\Nisaba-<version>-win-x64.zip -R Sa-Bo27/nisaba
```

Si l'une de ces vérifications échoue, **n'installez pas**.

## Installer

1. Extrayez l'archive dans un dossier quelconque, par exemple *Téléchargements*.
2. Ouvrez PowerShell dans ce dossier (clic droit dans le dossier, *Ouvrir dans le terminal*), puis lancez :

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\install-user-startup.ps1
   ```

Le script :

- vérifie la signature des fichiers et s'arrête si l'un d'eux a été modifié ;
- copie le programme dans `%LOCALAPPDATA%\Nisaba\bin` ;
- crée un raccourci dans le dossier *Démarrage*, pour que l'agent démarre à chaque connexion ;
- crée deux raccourcis dans le menu Démarrer : **Nisaba** (l'interface) et **Guide Nisaba**
  (ce guide) ;
- affiche un diagnostic, puis lance l'agent. Aucune fenêtre ne reste ouverte : l'agent tourne en arrière-plan.

Options : `-NoStart` installe sans lancer l'agent (il démarrera à la prochaine connexion).

## Premier lancement

Ouvrez **menu Démarrer > Nisaba**. Votre navigateur affiche le tableau de bord. Au premier
passage, chaque dépôt trouvé apparaît avec un événement « Première observation » : c'est l'état de départ,
les changements suivants seront comparés à lui.

Si un dépôt manque, il se trouve sans doute hors des dossiers surveillés : ajoutez son dossier parent à `roots`
dans la configuration (voir [Configuration](04-configuration.md)), puis redémarrez l'agent.

Pour vérifier l'état de l'agent à tout moment :

```powershell
& "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe" --diagnostics | Out-Host
```

## Où sont les fichiers

Tout se trouve dans `%LOCALAPPDATA%\Nisaba` :

| Élément | Emplacement |
| --- | --- |
| Programme | `bin\` (version précédente : `bin.previous\`) |
| Configuration | `config.json` |
| Historique | `data\changes.db`, sauvegardes dans `data\backups\` |
| Journaux | `logs\agent-AAAAMMJJ.log` |
| Derniers diagnostics et bilan | `diagnostics.txt`, `report.txt` |
| Brouillons d'email | `outbox\` (supprimés après un jour) |

## Désinstaller

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Nisaba\uninstall-user-startup.ps1"
```

Le programme et les raccourcis sont supprimés. L'historique, la configuration et les journaux sont **conservés**,
sauf si vous tapez `OUI` à la question posée. Options : `-KeepData` (conserver sans question), `-RemoveData`
(supprimer, avec confirmation ; ajouter `-Force` pour ne pas la demander).
