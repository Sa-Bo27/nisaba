# Configuration

La configuration se trouve dans `%LOCALAPPDATA%\Nisaba\config.json`. Le fichier est créé au premier
lancement avec toutes les valeurs par défaut. Ouvrez-le avec le Bloc-notes ou tout éditeur de texte.

## Règles générales

- Une clé absente garde sa valeur par défaut : vous pouvez supprimer celles que vous ne changez pas.
- Une clé inconnue ou une valeur hors bornes **empêche l'agent de démarrer**. Le message exact est dans les journaux
  et dans `--diagnostics`, qui vérifie aussi la configuration.
- Les commentaires `//` et une virgule en fin de liste sont acceptés.
- Dans les chemins, `%USERPROFILE%`, `%LOCALAPPDATA%`… et `~` sont remplacés par leur valeur. Dans le JSON, une
  barre oblique inverse s'écrit en double : `"%USERPROFILE%\\source"`.
- **Après toute modification, redémarrez l'agent** (voir [Dépannage](06-depannage.md)).
- L'agent n'écrit jamais dans ce fichier après l'avoir créé : une mise à jour conserve vos réglages.

## Surveillance

| Clé | Défaut | Bornes | Rôle |
| --- | --- | --- | --- |
| `scanIntervalSeconds` | 20 | 5 à 3600 | Intervalle entre deux examens des dépôts |
| `discoveryIntervalMinutes` | 10 | 1 à 1440 | Intervalle entre deux recherches de nouveaux dépôts |
| `roots` | `source`, `repos`, `Projects`, `Documents\Git` du profil (Mac : `~/Developer`, `~/Projects`, `~/code`, `~/dev`, `~/src`, `~/repos`, `~/Documents/GitHub`) | au moins un | Dossiers où chercher les dépôts |
| `excludedDirectoryNames` | `node_modules`, `bin`, `obj`, `.vs`, `.idea`, `.cache`, `packages` | | Noms de dossiers jamais parcourus |
| `excludedPaths` | aucun | | Dossiers précis jamais parcourus |
| `maxDepth` | 6 | 0 à 32 | Profondeur de recherche sous chaque racine |
| `trustedRepositories` | aucun | | Dépôts (ou dossiers parents) autorisés à déclarer leurs propres filtres Git |
| `gitExecutable` | `git` | non vide | Commande Git, ou chemin complet de `git.exe` |
| `maxConcurrentRepositories` | 2 | 1 à 16 | Dépôts examinés en même temps |
| `commandTimeoutSeconds` | 10 | 1 à 300 | Délai maximal d'une commande Git |
| `fetchRemotes` | false | doit rester false | Réservé : l'agent ne contacte jamais les serveurs Git |

**Dépôts refusés.** Git peut lancer des programmes déclarés dans la configuration d'un dépôt (filtres
`filter.<nom>.clean`, `smudge`, `process`). Comme l'agent examine vos dépôts seul, sans vous, il refuse un dépôt qui
déclare un tel filtre dans `.git/config` : celui-ci apparaît en « Collecte en échec ». Si le filtre est le vôtre
(git-crypt, `git lfs install --local`), ajoutez le dépôt ou un dossier parent à `trustedRepositories`. Un dépôt dont
les fichiers `.git` pointent vers un partage réseau (`\\serveur\partage`) est toujours refusé : y accéder enverrait
vos identifiants Windows à ce serveur.

## Interface et journaux

| Clé | Défaut | Bornes | Rôle |
| --- | --- | --- | --- |
| `uiEnabled` | true | | Interface web locale ; false : l'agent surveille sans rien exposer |
| `uiPort` | 47820 | 0, ou 1024 à 65535 | Port de l'interface (un port libre est choisi s'il est occupé ; 0 : toujours un port libre) |
| `uiBrowser` | `default` | `default`, `chrome`, `edge`, `firefox` | Navigateur ouvert par le menu Démarrer et `--open` |
| `logLevel` | `Information` | `Verbose`, `Debug`, `Information`, `Warning`, `Error`, `Fatal` | Détail des journaux |
| `logRetentionDays` | | 1 à 365 | Ancienne clé, remplacée par `retention.logDays` |

## Règles d'alerte

| Clé | Défaut | Rôle |
| --- | --- | --- |
| `rules.protectedBranches.enabled` | true | Alerte sur un commit arrivé directement sur une branche protégée |
| `rules.protectedBranches.branches` | `main`, `master` | Branches protégées |
| `rules.sensitiveFiles.enabled` | true | Alerte critique quand un fichier sensible est ajouté ou modifié |
| `rules.sensitiveFiles.patterns` | `.env`, `.env.*`, `*.env`, `*.pem`, `*.key`, `*.pfx`, `*.p12`, `*.keystore`, `*.jks`, `*.kdbx`, `id_rsa*`, `id_ecdsa*`, `id_ed25519*`, `secrets.json`, `credentials*.json`, `.npmrc`, `.pypirc` | Motifs façon `.gitignore`, sans distinction de casse ; un motif sans `/` s'applique au nom de fichier partout |
| `rules.mergeConflicts.enabled` | true | Alerte sur un conflit de fusion |
| `rules.collectionFailures.enabled` | true | Alerte quand un dépôt reste illisible |
| `rules.collectionFailures.afterMinutes` | 30 (1 à 1440) | Durée d'échec avant l'alerte |
| `rules.highRisk.enabled` | true | Alerte quand un changement atteint le seuil de risque élevé |

Les motifs de fichiers sensibles servent aussi à exclure ces fichiers du code envoyé à l'IA.

## Analyse de risque

| Clé | Défaut | Rôle |
| --- | --- | --- |
| `risk.enabled` | true | Calcul de la note de risque des commits et des modifications en cours |
| `risk.mediumThreshold` | 30 | Note à partir de laquelle le risque est moyen (1 à 100, inférieur au suivant) |
| `risk.highThreshold` | 60 | Note à partir de laquelle le risque est élevé |
| `risk.categories` | `ci` 15, `database` 15, `infrastructure` 15, `security` 20, `dependencies` 10, `configuration` 8 | Catégories de fichiers ; un fichier appartient à la première catégorie dont un motif correspond |
| `risk.categories[].name` | | Nom de la catégorie, unique |
| `risk.categories[].weight` | 10 | Points ajoutés quand la catégorie est touchée |
| `risk.categories[].patterns` | | Motifs des fichiers de la catégorie (au moins un) |
| `risk.testPatterns` | `**/tests/**`, `*.spec.*`, `*Tests.cs`… | Fichiers reconnus comme des tests |
| `risk.codeExtensions` | `.cs`, `.ts`, `.py`, `.java`, `.go`… | Extensions de code : modifier du code sans test ajoute des points |

Remplacer `risk.categories` remplace toute la liste : recopiez les catégories par défaut que vous voulez garder.

## IA locale et rapports

| Clé | Défaut | Bornes | Rôle |
| --- | --- | --- | --- |
| `ai.enabled` | false | | Active les rapports d'activité |
| `ai.endpoint` | `http://127.0.0.1:11434` | adresse locale uniquement | Adresse d'Ollama |
| `ai.model` | `llama3.2:3b` | nom de modèle Ollama | Modèle utilisé, tel qu'affiché par `ollama list` |
| `ai.contextTokens` | 8192 | 2048 à 131072 | Taille du contexte demandée au modèle |
| `ai.maxOutputTokens` | 1024 | 128 à 8192 | Longueur maximale d'une réponse |
| `ai.stepTimeoutSeconds` | 180 | 10 à 1800 | Délai pour le résumé d'un dépôt |
| `ai.jobTimeoutSeconds` | 900 | 30 à 7200 | Délai pour un rapport complet |
| `ai.maxParallelRequests` | 1 | 1 à 4 | Dépôts résumés en même temps |
| `ai.maxCodeBytes` | 32768 | 0 à 262144 | Code envoyé au total quand « Inclure le code » est coché ; 0 : jamais |
| `ai.maxFileBytes` | 8192 | 256 à 65536 | Code envoyé au plus par fichier |
| `ai.maxCommitsPerRepository` | 200 | 10 à 2000 | Commits lus au plus par dépôt |
| `digest.rememberRecipients` | true | | Mémorise les adresses utilisées pour les proposer ensuite |
| `digest.subjectPrefix` | `[Nisaba]` | 40 caractères | Début de l'objet de l'email (vide : aucun) |
| `digest.retentionDays` | | 1 à 3650 | Ancienne clé, remplacée par `retention.digestDays` |

## Conservation des données

Combien de jours chaque donnée est gardée ; une purge a lieu chaque jour (voir [Confidentialité](07-confidentialite.md)).

| Clé | Défaut | Bornes | Données |
| --- | --- | --- | --- |
| `retention.eventDays` | 365 | 90 à 3650 | Événements (commits, branches, fichiers) |
| `retention.snapshotDays` | 30 | 7 à 3650 | États successifs des dépôts (le dernier de chaque dépôt est toujours gardé) |
| `retention.runDays` | 30 | 30 à 365 | Cycles d'examen (environ 4 300 par jour) |
| `retention.acknowledgedAlertDays` | 180 | 7 à 3650 | Alertes acquittées (une alerte ouverte n'est jamais supprimée) |
| `retention.digestDays` | 90 | 1 à 3650 | Rapports d'activité |
| `retention.logDays` | 14 | 1 à 365 | Fichiers journaux |
| `retention.reliabilityDays` | 90 | 30 à 365 | Mesures de fiabilité |

Les anciennes clés `logRetentionDays` et `digest.retentionDays` fonctionnent encore si la nouvelle clé est absente ;
`--diagnostics` vous invite alors à les déplacer. Si l'ancienne et la nouvelle clé ont des valeurs différentes,
l'agent refuse de démarrer.

## Historique Git

À la première observation d'un dépôt, l'agent importe ses commits récents (branches locales), datés de leur date
d'auteur : un rapport sur les semaines passées est complet dès l'installation. L'import a lieu une seule fois par
dépôt, un dépôt par cycle d'examen ; les commits importés ont leur analyse de risque mais ne déclenchent aucune alerte.

| Clé | Défaut | Bornes | Effet |
| --- | --- | --- | --- |
| `history.importDays` | 90 | 0 à 365, au plus `retention.eventDays` | Jours d'historique importés (0 : pas d'import) |
| `history.maxCommits` | 500 | 1 à 5000 | Commits importés au plus par dépôt, les plus récents |

## Exemple

Surveiller aussi `D:\dev`, examiner toutes les 60 secondes et activer les rapports :

```json
{
  "scanIntervalSeconds": 60,
  "roots": ["%USERPROFILE%\\source", "D:\\dev"],
  "ai": { "enabled": true, "model": "qwen2.5:latest" }
}
```
