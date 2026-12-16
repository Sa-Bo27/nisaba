# Nisaba

Agent local qui surveille les dépôts Git du profil utilisateur, détecte les changements
et les historise dans SQLite. Il fonctionne sans droits administrateur, sans service
Windows et en **lecture seule** sur les dépôts.

## Prérequis

- .NET SDK 10
- Git (accessible dans le `PATH` ou configuré via `gitExecutable`)
- Pour le packaging : Windows 10/11 et PowerShell utilisateur

## Structure

Architecture en couches (DDD) : les dépendances vont toujours vers le domaine, ce que les références
entre projets imposent à la compilation (voir D26 dans `docs/decisions.md`).

| Projet | Rôle |
|---|---|
| `ChangeIntelligence.Domain` | Modèle du domaine et logique pure : snapshots, événements, risque, règles (aucune dépendance Git/SQLite/Windows) |
| `ChangeIntelligence.Application` | Cas d'usage (cycle de scan, rapports), ports (interfaces) et modèles de lecture |
| `ChangeIntelligence.Infrastructure.Git` | Adaptateur Git : découverte des dépôts, commandes en lecture seule, contrôles de sécurité |
| `ChangeIntelligence.Infrastructure.Persistence` | Adaptateur SQLite et migrations |
| `ChangeIntelligence.Agent` | Hôte : composition, configuration, API locale, commandes `--diagnostics` / `--report`, spécificités Windows |
| `tests/*` | Tests xUnit (les tests `Agent` sont des tests d'intégration) |
| `Change.intelligence.AppHost` | Orchestration Aspire pour le développement uniquement (agent + `ng serve`) |
| `frontend` | Interface web Angular, servie par l'agent depuis `wwwroot` (voir `frontend/README.md`) |

## Commandes

```sh
cd src
dotnet build
dotnet test
dotnet run --project ChangeIntelligence.Agent      # agent seul
aspire run                                         # agent + server + frontend via Aspire
```

## Données locales

- Configuration : `%LOCALAPPDATA%\Nisaba\config.json`
- Base : `%LOCALAPPDATA%\Nisaba\data\changes.db`
- Logs : `%LOCALAPPDATA%\Nisaba\logs\agent-AAAAMMJJ.log` (un fichier par jour)

Voir [docs/decisions.md](docs/decisions.md) pour les choix techniques.

## Base de données

SQLite en mode WAL : `changes.db` est accompagné de `changes.db-wal` et `changes.db-shm` pendant
que l'agent tourne. Le schéma est migré automatiquement au démarrage (`PRAGMA user_version`) ;
un agent plus ancien refuse d'ouvrir une base plus récente.

Tables : `Repository`, `RepositorySnapshot`, `ChangeEvent`, `AgentRun`. Aucun contenu de fichier,
diff, secret ou jeton n'est stocké. Les bilans de cycle (`AgentRun`) sont conservés 30 jours.

### Sauvegarde

Arrêter l'agent, puis copier `data\changes.db` (les fichiers `-wal`/`-shm` disparaissent à l'arrêt).
Sans arrêter l'agent, utiliser la commande de sauvegarde de SQLite, qui produit une copie cohérente :

```sh
sqlite3 changes.db ".backup changes-backup.db"
```

### Restauration

Arrêter l'agent, supprimer `changes.db`, `changes.db-wal` et `changes.db-shm` s'ils existent,
copier la sauvegarde sous le nom `changes.db`, puis relancer l'agent.

### Consulter l'historique

```sh
sqlite3 changes.db "SELECT DetectedAtUtc, Type, Summary FROM ChangeEvent ORDER BY Id DESC LIMIT 20;"
```

`--diagnostics` affiche aussi la version du schéma, les volumes et le dernier cycle.

### Rapport (pilote)

```sh
dotnet run --project ChangeIntelligence.Agent -- --report             # dernières 24 h
dotnet run --project ChangeIntelligence.Agent -- --report --hours 8   # dernières 8 h
```

Cycles (statuts, durées moyenne / p95 / max, interruptions de plus de 3 intervalles), événements
par type et par dépôt, fichiers « modifiés à nouveau » en rafale (faux positifs probables), échecs
de collecte, volumes de la base et des logs, dernière mesure de ressources, 20 derniers événements,
puis une liste de points d'attention. Lecture seule : utilisable pendant que l'agent tourne, sans
`sqlite3`. Copie dans `report.txt`.

## Packaging et installation (Windows)

```powershell
cd src\scripts
.\publish-windows.ps1 -Version 0.1.0
```

Produit `artifacts\Nisaba-0.1.0-win-x64\` (et son `.zip`) : `Nisaba.exe`
(autonome, sans .NET à installer, sans fenêtre console), `e_sqlite3.dll`, les scripts
`install-user-startup.ps1` / `uninstall-user-startup.ps1` et `INSTALL.txt` pour l'utilisateur.
La publication peut aussi être faite depuis macOS avec la commande `dotnet publish` du script.

L'installation copie l'agent dans `%LOCALAPPDATA%\Nisaba\bin` et crée un raccourci dans
`shell:startup` : aucun service, aucune élévation. Un seul agent tourne par dossier de données
(verrou `agent.lock`) ; une seconde instance s'arrête avec le code 4.

Codes de sortie de l'agent : 0 arrêt normal, 1 erreur inattendue, 2 configuration invalide,
3 base illisible, 4 agent déjà lancé.
