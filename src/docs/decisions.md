# Décisions techniques

Spécification de référence : `Plan_developpement_Change_Intelligence.docx` (document interne, hors du dépôt public depuis D33).

## D1 — Conserver la solution Aspire existante (2026-10-22)
Les projets de l'agent sont ajoutés à `Change.intelligence.sln` à côté du scaffold Aspire.
L'AppHost lance l'agent en développement. **Le livrable reste un exécutable autonome win-x64** :
Aspire n'est jamais requis en production.

## D2 — Redis retiré (2026-10-22)
Le scaffold incluait Redis pour l'output cache du Server ; inutile pour un agent local.
Le Server utilise l'output cache en mémoire.

## D3 — Frontend Angular en V0.2 (2026-10-22)
Le frontend React/Vite généré par le template sera remplacé par Angular lors de la V0.2.
Aucun travail frontend pendant le MVP.

## D4 — Lecture seule stricte
Seules les commandes Git `rev-parse`, `branch --show-current` et `status --porcelain=v1 -z`
(plus `fetch` si `fetchRemotes` est activé) peuvent être exécutées, via
`ProcessStartInfo.ArgumentList`. Jamais `commit`, `push`, `reset`, `clean` ou `checkout`.

## D5 — Développement multiplateforme, cible Windows
Le code et les tests tournent sous macOS/Linux ; packaging, démarrage via `shell:startup`
et validation finale se font sous Windows.

## D6 — Paramètres de build communs
`src/Directory.Build.props` applique `net10.0`, `Nullable` et `TreatWarningsAsErrors`
aux seuls projets `ChangeIntelligence.*`.

## D7 — Empreinte de fichier sans lecture de contenu (2026-10-22)
Pour chaque entrée de `git status`, l'agent lit **date de modification et taille** dans les
métadonnées du fichier (jamais son contenu). Cela détecte un fichier déjà modifié puis modifié
à nouveau, que le statut Git seul ne distingue pas. Faux positif accepté : un enregistrement sans
changement réel produit un événement. Les dossiers non suivis (`dir/`) et fichiers supprimés n'ont
pas d'empreinte. Évolutions prévues : `git diff --numstat` (ampleur, V0.4), diff à la demande (V0.5).

## D8 — Git sans verrou ni effet de bord (mis à jour à l'étape 7)
Chaque commande est lancée avec `--no-optional-locks`, `-c core.fsmonitor=false`,
`GIT_TERMINAL_PROMPT=0`, `LC_ALL=C` : `git status` ne réécrit pas l'index et ne crée pas
`index.lock`, ce qui évite de gêner l'utilisateur pendant qu'il travaille ; les messages d'erreur
sont en anglais quelle que soit la langue du poste.

## D9 — Configuration stricte, logs journaliers (2026-10-22)
`config.json` est lu avec System.Text.Json : clé absente = valeur par défaut, clé inconnue = erreur
(faute de frappe détectée), commentaires autorisés. Le fichier est créé avec les valeurs par défaut
s'il manque ; une configuration invalide empêche le démarrage (code 2) avec un message explicite
dans le log. Un changement de configuration nécessite un redémarrage de l'agent.
Logs Serilog : `logs/agent-AAAAMMJJ.log`, un fichier par jour, 10 Mo max, rétention `logRetentionDays`.
`CHANGEINTELLIGENCE_HOME` permet de déplacer toutes les données (tests, développement).

## D10 — Orchestration
Découverte au démarrage puis toutes les `discoveryIntervalMinutes` (10 min) ; scan toutes les
`scanIntervalSeconds`. Les cycles sont séquentiels : un même dépôt n'est jamais scanné deux fois
en parallèle, sans verrou supplémentaire. Un snapshot n'est enregistré que s'il produit au moins
un événement. Un échec de collecte produit un seul `ProbeFailed` par épisode et conserve le dernier
snapshot valide. Le stockage est en mémoire jusqu'à l'étape 6 (SQLite).

## D11 — SQLite sans ORM (2026-10-23)
`Microsoft.Data.Sqlite` (moteur natif embarqué pour Windows et macOS), SQL explicite, migrations
par scripts embarqués `Migrations/NNN_nom.sql` et `PRAGMA user_version`. Mode WAL, une connexion
par opération (pool), une transaction par écriture, clés étrangères actives. Dates ISO 8601 UTC
avec 7 décimales : l'aller-retour est exact, ce qui évite de faux « modifié à nouveau » au redémarrage.
Le statut d'un snapshot est stocké en JSON (chemins, statuts, empreintes date/taille).
Unicité des dépôts par `PathKey` (chemin en majuscules sous Windows). Bilans de cycle purgés après 30 jours.

## D12 — Une seule commande Git par dépôt (2026-10-23)
Mesure : chaque lancement de processus Git coûte ~7 ms de CPU à l'agent, quelle que soit la commande.
La collecte utilise donc uniquement `git status --porcelain=v2 --branch -z --untracked-files=normal`,
qui fournit HEAD (`branch.oid`), la branche (`branch.head`) et le statut. Le chemin collecté doit
être la racine du dépôt (fournie par la découverte). Résultat sur 10 dépôts réels (macOS, Release) :
collecte 380 → 130 ms, CPU 0,36 → 0,17 s par cycle, soit < 1 % d'un cœur au rythme de 20 s ;
mémoire ~85 Mo (base d'un processus .NET). GC non concurrent et globalisation invariante.

## D13 — Robustesse vérifiée par les tests
Git absent ou lent (timeout, arrêt de l'arbre de processus), dépôt inaccessible ou supprimé,
base verrouillée par un autre processus (le cycle échoue, le changement est enregistré au cycle
suivant), disque plein (même chemin que la base verrouillée : exception d'écriture), arrêt pendant
une collecte (< 10 s, cycle marqué Cancelled), worktrees, submodules, dépôts imbriqués, conflits,
chemins accentués. Le faux Git des tests (`FakeGit`) existe en `.cmd` et `.sh` : ces scénarios
tournent aussi sous Windows. Restent propres à Unix : lien symbolique et accès refusé (chmod).
L'intégration continue (`.github/workflows/ci.yml`) exécute les tests sous Windows et macOS.

## D14 — Packaging Windows sans administrateur (2026-10-23)
Exécutable autonome win-x64 en fichier unique, `OutputType=WinExe` (aucune fenêtre console),
`e_sqlite3.dll` laissé à côté plutôt qu'extrait dans `%TEMP%` (souvent bloqué en entreprise).
`--diagnostics` se rattache à la console du terminal parent et écrit aussi `diagnostics.txt`.
Instance unique par **fichier verrou** `agent.lock` (FileShare.None, supprimé à la fermeture) plutôt
que par mutex nommé : protège exactement le dossier de données, se comporte de la même façon sous
Windows et macOS, ne laisse jamais de verrou orphelin, et évite l'affinité de thread d'un Mutex
avec un Main asynchrone. Scripts PowerShell compatibles 5.1 (UTF-8 avec BOM, CRLF). `Unblock-File`
retire uniquement la marque « Internet » des fichiers installés (pas de contournement de SmartScreen
ou AppLocker). La désinstallation conserve l'historique sauf confirmation explicite « OUI ».
Taille : ~76 Mo (runtime .NET inclus) ; réductible plus tard (compression du fichier unique).

## D15 — Rapport intégré plutôt que requêtes SQL (2026-10-24)
`--report [--hours N]` produit le bilan du pilote depuis la base, sans `sqlite3` (absent par défaut
sous Windows) : cycles et interruptions (écart > 3 intervalles, au moins 1 min), événements par type
et par dépôt, « modifié à nouveau » répété au moins 10 fois sur un même fichier (faux positif
probable), « premières observations » multiples (doublon), échecs de collecte, volumes, dernière
mesure de ressources. Lecture seule, compatible avec un agent en cours d'exécution.
La CI publie le paquet Windows (`0.1.0-ci.<n°>`) comme artefact téléchargeable, conservé 30 jours.

## D16 — Corrections issues du pilote macOS (2026-10-28)
Pilote de 4 jours sur 10 dépôts (3 796 cycles, 100 % réussis, aucun doublon, ~0,5 % d'un cœur,
42–90 Mo stables, base 0,5 Mo). Corrections :
- un dossier non suivi `dir/` remplacé par des entrées à l'intérieur (git add de son contenu)
  ne produit plus de faux `FileReverted` ;
- rapport : médiane au lieu de moyenne ; cycles plus longs que « timeout × vagues + 30 s » comptés
  comme allongés par une mise en veille et exclus des durées (cas réel : 591 s) ; taux de couverture
  au lieu de la liste brute des interruptions, point d'attention seulement sous 90 % ;
- log : la liste des dépôts surveillés n'est journalisée qu'à ses changements ;
- doc : sous macOS, `%LOCALAPPDATA%` est `~/Library/Application Support` (et non `~/.local/share`).

## D17 — Interface locale servie par l'agent (V0.2, 2026-10-29)
L'agent (SDK Web) expose une API en lecture seule et servira l'interface Angular. Un seul processus
démarre à la connexion. Kestrel écoute uniquement sur `127.0.0.1` (port `uiPort`, 47820, ou un port
libre s'il est pris ; adresse réelle publiée dans `ui.json`, supprimé à l'arrêt). `uiEnabled: false`
remplace le serveur par un serveur vide : aucun port ouvert.
Accès : jeton de 256 bits dans `ui-token` (droits 600 hors Windows, profil utilisateur sous Windows),
transmis par `--open` dans le fragment d'URL (jamais envoyé au serveur ni dans un Referer), échangé
contre un cookie `HttpOnly`/`SameSite=Strict` par `POST /api/session` (refusé depuis une autre
origine) ; `Authorization: Bearer` accepté pour les scripts. Comparaison en temps constant.
Défenses : en-tête `Host` limité aux noms locaux (DNS rebinding → 421), CSP stricte, `nosniff`,
`X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Cache-Control: no-store` sur l'API.

## D18 — Écrans Dépôts, Événements, Santé (V0.2, 2026-10-29)
- Agrégation côté serveur (`/api/health`) : 30 jours = plus de 100 000 cycles ; l'interface reçoit
  96 tranches (médiane et max des cycles plausibles, échecs) et toutes les interruptions.
- Graphiques en SVG maison (pas de bibliothèque), selon le guide de visualisation : couleur de série
  `#0f9fc0` validée par script sur la surface de verre (luminosité, saturation, contraste ≥ 3:1) ;
  palette de statuts réservée (vert / ambre / rouge + neutre), toujours avec icône et libellé ;
  série unique sans légende, valeur directe en bout de courbe, repère + infobulle au survol et au
  clavier, vue tableau, courbe coupée sur les tranches sans cycle, rendu précédent estompé pendant
  le rechargement. Les néons du thème restent réservés au décor.
- Écran Événements : filtres en une rangée (période, dépôt, recherche différée, types), synchronisés
  avec l'URL ; pagination par curseur au défilement (IntersectionObserver, bouton en secours).
- CSP : `base-uri 'self'` (et non `'none'`) — `'none'` bloquait `<base href="/">` et laissait une
  page vide sur toute adresse profonde (`/repositories/2`). Couvert par un test.

## D19 — Détail des commits (2026-10-30)
Sur un `NewCommit`, et seulement à ce moment, l'agent lance `git log` (liste blanche, SHA validés,
jamais une option) sur `ancien..nouveau` HEAD : au plus 20 commits (plus récents d'abord, drapeau
`truncated` au-delà), avec **message complet** (tronqué à 20 000 caractères), **nom** de l'auteur
(pas l'e-mail) et date ISO. Stockés en JSON dans `ChangeEvent.CommitsJson` (migration **v2**, appliquée
automatiquement ; les événements antérieurs restent sans détail). JSON sans échappement des accents
pour que la recherche porte aussi sur les messages. `reset` en arrière → liste vide ; Git en échec →
événement conservé sans détail. Coût : un processus par nouveau HEAD, négligeable.
Choix de l'utilisateur : message complet, auteur et date. Ces données restent locales.

## D20 — Packaging de l'interface et outillage de développement (2026-10-31)
- `dotnet build` copie le dernier build de l'interface (`frontend/dist`) dans `wwwroot` ;
  `dotnet publish` lance `npm ci` + `npm run build` avant (désactivable : `-p:BuildFrontend=false`,
  utilisé par la CI qui a déjà testé et construit l'interface). Node.js requis pour publier.
- Le script d'installation copie le dossier `wwwroot` (et non plus seulement les fichiers) et crée
  un raccourci « Change Intelligence » dans le menu Démarrer (`--open`) ; la désinstallation le retire.
- `--open --browser chrome|edge|firefox|default`, ou `uiBrowser` dans config.json ; repli sur le
  navigateur par défaut si celui demandé est introuvable.
- Projet `Change.intelligence.Server` supprimé (l'agent sert l'API). L'AppHost Aspire lance l'agent
  et `ng serve` ; il génère un jeton éphémère (`CHANGEINTELLIGENCE_UI_TOKEN`) placé dans les liens
  du tableau de bord ; le fichier `ui-token` de l'utilisateur n'est pas modifié.
- CI : Node 24, tests et build de l'interface sur Windows et macOS ; après installation Windows,
  vérification que l'interface est servie, que l'API refuse l'accès sans jeton (401) et l'accepte
  avec (schéma v2), et que le raccourci du menu Démarrer est créé puis supprimé.

## D21 — Règles et alertes (V0.3, 2026-11-01)
- Choix de l'utilisateur : règles « commit sur branche protégée », « fichier sensible touché »,
  « conflit » et « collecte en échec » ; configuration dans config.json (section `rules`, lue au
  démarrage, affichée en lecture seule dans l'interface) ; alertes **dans l'interface seulement**
  (pas de notification système).
- `RuleEngine` (Core) : logique pure ; motifs de fichiers façon .gitignore, insensibles à la casse.
  Par défaut : secrets et clés courants ; `appsettings*.json` exclu (trop souvent modifié légitimement).
- Gravités : critique (fichier sensible), attention (le reste), palette de statuts réservée avec icône.
- Anti-doublon en SQL : pas de nouvelle alerte tant qu'une alerte de même dépôt, règle et clé
  (fichier, SHA, « collection ») est ouverte. Une alerte « collecte en échec » par épisode d'échec.
- Table `Alert` (migration **v3**), reliée à l'événement d'origine (`ON DELETE SET NULL`).
- Premières écritures de l'API (acquitter) : session + en-tête `X-Change-Intelligence: 1` (un
  formulaire ne peut pas le poser ; un autre site déclencherait un preflight CORS refusé) + contrôle
  `Origin`. Correction au passage : port par défaut du schéma quand `Host` n'en précise pas.
- Limite : seuls les fichiers en cours sont vus ; un fichier sensible modifié puis commité dans le
  même intervalle de scan (20 s) n'alerte pas.

## D22 — Dépôts non fiables (2026-11-01)
L'agent lance Git sans action de l'utilisateur, y compris sur un dossier issu d'une archive : un
`.git/config` piégé ne doit ni exécuter de programme ni faire contacter un serveur.
- `RepositoryGuard.Inspect`, avant tout lancement de Git et sans l'exécuter : fichier `.git`,
  `commondir`, `objects/info/alternates` (récursif), liens symboliques (maillon par maillon, sans
  résolution système) et chemins de la configuration et de ses includes (lignes continuées,
  guillemets, échappements). Tout chemin réseau (`\\…`, `//…`) fait refuser le dépôt : sous Windows,
  y accéder enverrait le hash NTLM. Fichier vide jamais ouvert (tube nommé), fichier > 1 Mo refusé.
- `git config --list --show-scope -z` (lu par Git, sans écart d'interprétation) : un filtre
  clean/smudge/process de portée locale fait refuser le dépôt, sauf sous `trustedRepositories`.
  Résultat gardé tant que les fichiers de configuration sont inchangés, 10 min au plus : une seule
  commande Git par cycle en régime normal.
- `status --ignore-submodules=dirty` : pas de status dans les submodules (leurs filtres), chacun
  étant sondé comme un dépôt. Git suit malgré tout les marqueurs `.git` imbriqués : la découverte
  refuse un dépôt qui contient un marqueur réseau.
- Durcissement : `-c protocol.allow=never` et `GIT_NO_LAZY_FETCH=1` (pas de téléchargement à la
  demande, donc pas de `core.sshCommand`), `log --no-mailmap`.
- Limite : un marqueur imbriqué au-delà de `maxDepth`, dans un dossier exclu, ou apparu entre deux
  découvertes n'est pas vu ; bloquer SMB/NTLM sortant sur le poste ferme ce cas.

## D23 — Session distincte du jeton, code de lancement (2026-11-02)
Le cookie contenait le jeton maître, permanent ; or un cookie posé pour `127.0.0.1` part vers tous
les ports de la machine (un autre serveur local, ou celui d'un autre compte sur un poste partagé),
et `SameSite` ne distingue pas les ports. `--open` mettait aussi le jeton dans la ligne de commande
du navigateur, enregistrée par les EDR et l'audit Windows (événement 4688).
- `UiSessions` (en mémoire) : identifiant aléatoire de 256 bits dans le cookie, stocké sous forme
  d'empreinte SHA-256. Expiration après 8 h d'inactivité et 24 h au plus ; révocation à la
  déconnexion et à l'ouverture d'une nouvelle session dans le même navigateur ; 64 sessions au plus.
  Un redémarrage de l'agent ferme toutes les sessions.
- `--open` signe seul un code « nonce.secondes.HMAC-SHA256(jeton) » : aucun appel à l'agent, le
  jeton ne quitte pas le profil. Valable 2 min, à usage unique (nonces mémorisés jusqu'à expiration).
- `#token=` reste accepté (liens Aspire en développement), de même que `Bearer <jeton>` (scripts, CI).
- Port habituel occupé : avertissement dans le journal ; `--open` suit `ui.json`.
- Limite : un identifiant de session capté par un autre serveur local reste utilisable jusqu'à son
  expiration ou à la déconnexion.

## D24 — Chaîne d'approvisionnement (2026-11-02)
L'agent démarre à chaque connexion et lit tout le code de l'utilisateur : un paquet modifié serait une
porte dérobée persistante, installée en confiance. Le paquet ne doit donc venir que d'un build maîtrisé,
et chacun doit pouvoir le vérifier.
- Plus de paquet publié par une exécution de CI ordinaire : une PR, même d'un fork, exécute son propre
  workflow. Le job `release` ne tourne que pour un tag `vX.Y.Z` égal à `<Version>`, après les tests du
  même commit, et publie une GitHub Release : `.zip`, `SHA256SUMS.txt` (zip et exe), attestation de
  provenance (`actions/attest-build-provenance`, dépôt public uniquement sans Enterprise Cloud).
- `permissions: contents: read` par défaut ; écriture, `id-token` et `attestations` pour `release` seul.
  Checkout sans conserver le jeton (`persist-credentials: false`) ; tag passé par variable
  d'environnement, jamais inséré dans un script.
- Actions épinglées par SHA (tags `v4` actuels, sans changement de version) ; Dependabot (actions, npm,
  NuGet), hebdomadaire, avec 7 jours de délai sur chaque nouvelle version.
- `npm ci --ignore-scripts` en CI et à la publication : les 5 paquets qui déclarent un script
  (esbuild, lmdb, @parcel/watcher, msgpackr-extract, fsevents) livrent des binaires précompilés.
- NuGet : `packages.lock.json` et mode verrouillé en CI. `RuntimeIdentifiers=win-x64` et
  `EnableSingleFileAnalyzer` partout, pour qu'un seul fichier convienne au build et à la publication
  win-x64 en fichier unique.
- `install-user-startup.ps1` vérifie la signature Authenticode des .exe/.dll avant toute modification :
  signature invalide, arrêt ; absente, avertissement (binaires pas encore signés). Commentaire corrigé :
  `Unblock-File` empêche bien SmartScreen de vérifier la réputation des fichiers.
- Reste à décider : signature Authenticode (certificat).

## D25 — Analyse déterministe du risque (V0.4, 2026-11-07)
- Choix de l'utilisateur : commits **et** travail en cours ; règle d'alerte « risque élevé »
  désactivable ; catégories par défaut modifiables dans config.json (section `risk`).
- Données : `git diff --numstat -z` (liste blanche, SHA validés) avec `--no-ext-diff --no-textconv`
  — aucun programme de diff ni textconv déclaré par le dépôt n'est lancé ; Git compte les lignes,
  rien n'est lu ni stocké du contenu. Lancé seulement quand un dépôt change, après les contrôles de
  `RepositoryGuard`. Fichiers non suivis : comptés sans lignes (jamais pris pour des binaires).
- Score 0–100 = somme de facteurs expliqués (paliers d'ampleur et d'étendue, catégories sensibles
  plafonnées à 40, binaires, suppression massive, code sans test, branche protégée). Un fichier
  n'appartient qu'à sa **première** catégorie (ordre de la configuration, du spécifique au générique).
- Stockage : migration **v4** (`RiskJson` sur les événements NewCommit et les snapshots), JSON avec
  énumérations en texte (lisibles par `json_extract`).
- Alerte `highRiskChange` : clé = SHA pour un commit ; `working-tree:<commit de départ>` pour le
  travail en cours (après acquittement, pas de rappel à chaque fichier modifié).
- Interface : pastille de niveau (palette de statuts + icône), jauge avec seuils, raisons avec
  points, zones et fichiers impactés.
- Note : la CI épingle le SDK 10.0.403 (`global.json`, D24) ; en local, SDK installé dans `~/.dotnet`.

## D26 — Architecture en couches (DDD) (2026-11-07)
- Choix de l'utilisateur : cinq projets, backend et frontend réorganisés.
- `Domain` (ex-Core) : modèle et logique pure, rangés par notion — `Repositories`, `Changes`,
  `Monitoring`, `Risk`, `Rules`, `Common`. Aucune dépendance.
- `Application` (nouveau) : cas d'usage (`RepositoryMonitor`, rapports, état de l'agent), **ports**
  (`IChangeStore`, `IChangeHistory`, `IRepositoryProbe`, `ICommitLogReader`, `IChangeSetReader`,
  `IRepositoryDiscovery`) et modèles de lecture. Ne dépend que du domaine (et des abstractions de
  journalisation) : plus aucune référence à `SqliteChangeStore` ni aux classes Git.
- `Infrastructure.Git` et `Infrastructure.Persistence` (ex-Git, ex-Persistence) implémentent les ports.
  `Agent` est l'hôte : composition, configuration, API locale, commandes, spécificités Windows.
- Les références entre projets imposent le sens des dépendances à la compilation. Espaces de noms =
  projet + dossier.
- `MonitoringSettings` remplace `AgentOptions` (format de config.json) dans la couche application ;
  la mesure des fichiers (taille de la base et des logs) passe à l'hôte (`StorageVolumes`).
- `InMemoryChangeStore`, utilisé seulement par les tests, rejoint les tests. Les tests `Agent`
  restent des tests d'intégration (vrais dépôts Git temporaires).
- Frontend rangé par fonctionnalité (`features/*` : modèles, client d'API, écrans, composants) ;
  `models.ts` et `ApiService` découpés en un fichier par fonctionnalité. Routes et contrats inchangés.
- Sans changement visible : même exécutable, même API, même base, mêmes noms de fichiers produits.
  Seule différence : la catégorie des logs (ex. `ChangeIntelligence.Application.Monitoring.RepositoryMonitor`).

## D27 — Rapports d'activité par IA locale, envoyés par email (V0.5) (2026-11-08)
- Objectif recentré par l'utilisateur : résumer ce qui a été fait sur une **période** et sur **plusieurs
  dépôts**, faire relire et corriger ce résumé, puis l'envoyer par email aux personnes concernées.
- **IA locale uniquement** : Ollama, adresse forcément locale (`127.0.0.1`, `::1`, `localhost`), sans
  dérogation configurable. Le client HTTP n'utilise aucun proxy, ne suit aucune redirection et vérifie
  à chaque connexion que l'adresse résolue est locale. Section `ai` désactivée par défaut.
- **Microsoft Agent Framework** 1.26.0 (`Microsoft.Agents.AI`, `Microsoft.Agents.AI.Workflows`) et
  **OllamaSharp** 5.5.0 : versions stables exactes, publiées plus de deux semaines avant leur adoption,
  isolées dans le projet `Infrastructure.Ai` derrière le port `IDigestPipeline`. Domain et Application
  n'en dépendent pas (test d'architecture).
- **Workflow** : graphe `WorkflowBuilder` dont l'enchaînement est fixé par le code. `prepare` (code) →
  un agent **RepoSummarizer** par dépôt (fan-out) → `collect` (fan-in, code) qui valide les résumés,
  puis un agent **OverviewWriter** qui ne reçoit que ces résumés validés (objet et synthèse, seulement
  s'il y a au moins deux dépôts). Handoff, group chat et Magentic sont écartés : le modèle ne choisit
  jamais l'étape suivante.
- **Agents sans outils**, une conversation neuve à chaque appel, aucun point de reprise sur disque.
  Sortie JSON imposée par schéma, puis validée par le domaine (bornes, aucun retour à la ligne dans
  l'objet). Les données sont encadrées par `<<<DATA` et `DATA>>>` et neutralisées : les consignes
  disent qu'elles ne sont jamais des instructions. Les chiffres (commits, auteurs, fichiers, lignes,
  risque) sont calculés par le code, jamais par le modèle.
- **Consentement** : l'aperçu montre le texte exact envoyé au modèle, il est figé (usage unique,
  10 min) et la génération n'envoie que lui. Par défaut, seules les métadonnées déjà enregistrées sont
  lues (aucun appel Git). Le code n'est lu que sur choix explicite : fichiers sensibles
  (`rules.sensitiveFiles`), binaires et non suivis exclus, taille bornée par fichier et au total, et
  contrôles de sécurité du dépôt refaits avant chaque lecture. Les chemins sont passés à Git après `--`,
  lus littéralement (`GIT_LITERAL_PATHSPECS`).
- **Exécution en arrière-plan** dans le processus de l'agent (`Channel` borné + `DigestWorker`, un
  rapport à la fois, un seul par dépôt). `POST` renvoie 202 et l'interface suit l'avancement par
  polling. Un rapport interrompu par un redémarrage est perdu, sans état partiel.
- **Email** : l'agent écrit un brouillon `.eml` marqué `X-Unsent: 1` (sans `From`) et l'ouvre avec le
  client mail du poste. L'utilisateur vérifie puis envoie lui-même. Pas de SMTP ni de Graph : aucun
  identifiant stocké, aucun droit admin, et les contrôles de l'entreprise (DLP, signature,
  journalisation) s'appliquent. En-têtes validés (adresses seules, objet sans caractère de contrôle),
  HTML construit par gabarit avec tout le texte échappé. Brouillons supprimés après un jour.
- **Exception à « aucun contenu stocké »** : le texte des rapports (brouillon et version corrigée) est
  conservé pour la relecture et l'historique, puis supprimé après `digest.retentionDays` (90 jours).
  Le prompt n'est gardé que sous forme d'empreinte SHA-256, aucun diff n'est stocké. Les adresses
  utilisées sont mémorisées localement par dépôt (option `digest.rememberRecipients`) et peuvent être
  supprimées depuis l'interface. Migration **v5**.
- Limites : l'agent ne sait pas si l'email a été envoyé (statut « exporté ») ; Apple Mail ignore
  `X-Unsent` (le brouillon s'ouvre comme un message reçu, d'où le téléchargement de secours).

## D28 — Rapports : réessai, nouvelle langue, reprise après redémarrage, MimeKitLite (2026-11-09)
- **Réessai d'un dépôt** dont le résumé a échoué, depuis l'éditeur. Il reprend les paramètres du rapport
  (période, langue, code inclus ou non), pour ce seul dépôt. Comme pour un nouveau rapport, l'utilisateur
  voit l'aperçu exact avant de lancer, puis le job ne remplace que cette section. Le reste du rapport et la
  relecture, enregistrée avant le réessai, ne changent pas.
- **Refaire dans l'autre langue** : crée un **nouveau** rapport avec la même période exacte, les mêmes dépôts
  et le même choix pour le code, après un nouvel aperçu. Le texte envoyé au modèle change de langue, donc le
  consentement est redemandé. L'ancien rapport reste dans l'historique.
- **Reprise après redémarrage** : chaque job accepté est enregistré (migration **v6**, table `DigestJob`)
  avant d'être confié au worker. Au démarrage, les jobs non terminés reprennent depuis le début, avec les
  mêmes textes. **Exception assumée** à « aucun prompt stocké » : l'aperçu, qui peut contenir des extraits de
  diff si l'utilisateur les a demandés, reste en base le temps du job seulement. Il est effacé dès que le job
  se termine (contrainte `CHECK` en base), et les jobs terminés sont supprimés après un jour.
- **MimeKitLite** 4.18.1 remplace l'écriture manuelle du `.eml`. C'est la version sans S/MIME ni PGP, donc
  sans dépendance (pas de BouncyCastle). Version stable exacte, publiée plus de deux semaines avant son
  adoption. Le brouillon garde `X-Unsent: 1`, ni `From` (MimeKit en écrit un vide par défaut, retiré) ni
  `Message-Id` (il contiendrait le nom du poste). Corps encodés en 7 bits, fins de ligne CRLF. Les valeurs
  des en-têtes restent validées par le domaine puis revérifiées avant écriture.
- **Réflexion des modèles désactivée** pour les rapports (`think: false`, via `ReasoningOptions`) : sur un
  poste sans GPU, qwen3 dépassait le délai à force de réfléchir avant de répondre.

## D29 — Métriques de fiabilité locales (2026-11-10)
- **Objectif V1.0** : mesurer la fiabilité de l'agent dans la durée, sans télémétrie. Toutes les mesures
  restent dans la base locale, et ne sont lues que par l'interface, `--report` et `--diagnostics`.
- **Sessions** (table `AgentSession`) : une ligne par exécution, avec la version, le démarrage, un battement
  (au plus une écriture par minute) et la fin. Au démarrage, une session restée ouverte est close en
  **arrêt non propre**, à l'heure de son dernier battement. Un plantage, un arrêt forcé et un poste éteint
  sans fermeture de session ne se distinguent pas : on ne parle donc pas de « plantage ». Une seule instance
  tourne à la fois (verrou d'instance), donc une session ouverte au démarrage est forcément orpheline.
  L'historique des versions est déduit des sessions successives.
- **Santé par dépôt agrégée par heure** (table `RepositoryHealthHour`) : collectes, échecs, délais dépassés,
  durée totale et maximale. Une ligne par dépôt et par heure plutôt qu'une par collecte (environ 4 300
  cycles par jour et par dépôt). Les percentiles par dépôt ne sont donc pas disponibles : on donne la
  moyenne, le maximum et la plus longue suite d'heures entièrement en échec. Le délai dépassé est
  distingué de l'échec ordinaire (`GitExecutionException.TimedOut`).
- **Volume** (table `StorageSample`) : un relevé par jour (taille de la base, nombre de snapshots,
  d'événements et de cycles) pour suivre la croissance.
- **Points d'attention**, calculés par le code avec des seuils fixes : plus de 2 arrêts non propres sur
  la période, p95 des cycles supérieur à l'intervalle de scan, dépôt en échec plus de 20 % du temps (à
  partir de 30 collectes), base au-delà de 500 Mo.
- Une écriture de métrique qui échoue est journalisée et n'interrompt jamais la surveillance.
- Rétention : 90 jours par défaut (`retention.reliabilityDays`, D30), la session en cours n'est jamais
  supprimée. Migration **v7**.

## D30 — Politique de rétention unique (2026-11-11)
- **Problème** : seuls les cycles (30 jours, constante), les logs et les rapports étaient purgés. Les
  événements, les snapshots (un par changement d'état) et les alertes s'accumulaient sans limite.
- **Une section `retention`** dans config.json regroupe toutes les durées : événements 365 jours, snapshots
  30, cycles 30, alertes acquittées 180, rapports 90, logs 14, métriques de fiabilité 90. Chaque durée a des
  bornes. Les événements sont gardés au moins 90 jours, la période maximale d'un rapport, et les cycles au
  moins 30 jours, celle de la vue Santé : une durée plus courte viderait ces écrans sans explication.
- **Compatibilité** : `logRetentionDays` et `digest.retentionDays` restent acceptées tant que la nouvelle clé
  est absente, avec un avertissement dans les logs et dans `--diagnostics`. Si l'ancienne et la nouvelle clé
  ont des valeurs différentes, c'est une erreur de configuration : on ne devine pas laquelle croire. Un
  config.json neuf affiche toutes les durées, et plus les anciennes clés.
- **Ce qui n'est jamais supprimé** : le dernier snapshot de chaque dépôt (la base de comparaison du scan
  suivant ; sans lui, le redémarrage recréerait des « premières observations »), les alertes non acquittées
  et les événements qu'elles citent. Une alerte acquittée garde sa ligne quand son événement est purgé
  (`EventId` à NULL).
- **Exécution** : `RetentionService` (Application) remplace les purges éparses des workers. `RetentionWorker`
  la lance une fois par jour, la première fois 3 minutes après le démarrage. Les suppressions se font par
  lots de 5 000 lignes, une transaction par lot, pour ne pas bloquer les écritures des scans. L'échec d'une
  purge est journalisé et n'empêche pas les suivantes. Les brouillons d'email et les jobs terminés restent
  supprimés après un jour par `DigestWorker` : ce sont des fichiers temporaires, pas de l'historique.
- **Espace disque** : la première passe convertit une fois la base en `auto_vacuum = INCREMENTAL`, ce qui
  demande un `VACUUM` complet. Après chaque purge, `incremental_vacuum` rend les pages libres au disque, un
  point de contrôle vide le journal WAL et `PRAGMA optimize` met à jour les statistiques.
- Index `IX_Alert_Event` (migration **v8**) : sans lui, chaque événement supprimé ferait parcourir la table
  des alertes (vérification des alertes ouvertes et clé étrangère `ON DELETE SET NULL`).
- Visible dans Santé > Conservation et par `GET /api/storage` : durées effectives, lignes par table,
  dernière et prochaine purge.

## D31 — Mise à jour versionnée, sans droits admin ni réseau (2026-11-11)
- **Aucune vérification en ligne.** L'agent ne contacte jamais un serveur pour chercher une nouvelle version :
  l'utilisateur, ou son service informatique, choisit quand installer, à partir d'une archive vérifiée
  (empreinte SHA-256, attestation). On ne réintroduit pas d'accès réseau pour un confort secondaire.
- **Sauvegarde avant migration.** Avant de monter le schéma, `SchemaMigrator` copie la base avec `VACUUM INTO`
  dans `data/backups/changes-v{ancien}-{horodatage UTC}.db`. C'est une copie cohérente et compacte, faite sans
  arrêter les lecteurs. On garde les 3 plus récentes. Si la copie échoue (disque plein), aucune migration
  n'est appliquée et l'agent ne démarre pas, avec un message clair. Une base neuve ou déjà à jour n'est pas
  copiée. Cette sauvegarde est la condition du retour arrière : un agent refuse une base plus récente que
  lui, et son message indique maintenant `--restore-backup`.
- **Commandes** : `--version` (première ligne stable « Change Intelligence X.Y.Z », lue par les scripts, puis
  le schéma créé), `--list-backups`, `--backup <fichier>` et `--restore-backup <fichier|latest>`. `--backup` fait
  une copie cohérente par `VACUUM INTO`, même agent en marche. Une copie du fichier à la main, elle, manquerait
  les écritures encore dans le journal WAL. Elle n'écrase jamais un fichier existant. La restauration exige l'agent
  arrêté (verrou d'instance), vérifie `integrity_check`, les tables attendues et un schéma lisible par cet
  agent. Elle garde la base remplacée, avec son WAL, sous `changes-replaced-…` : rien n'est détruit.
  Code de sortie 6 si elle échoue.
- **Script d'installation** :
  - la version installée est lue dans `install.json` (nouveau), ou, pour une 0.5 et avant, dans la version de
    l'exécutable. L'ancien exécutable n'est jamais lancé : sans `--version`, il démarrerait l'agent ;
  - une version plus ancienne est refusée, sauf `-AllowDowngrade` ; la même version répare l'installation ;
  - lors d'un changement de version, l'ancien `bin` devient `bin.previous` (un seul niveau) ;
  - `install.json` enregistre la version, le schéma et l'heure d'installation, ainsi que ceux de la version
    précédente ;
  - `-RollbackOnFailure` revient en arrière si les diagnostics de la nouvelle version échouent.
- **Retour arrière** (`rollback-user-startup.ps1`) :
  - il cherche la plus ancienne sauvegarde créée depuis l'installation de la version actuelle, c'est-à-dire
    l'état de la base juste avant sa mise à niveau. S'il n'y en a pas, le schéma n'a pas changé et la base
    est gardée ;
  - la restauration est faite par l'agent **actuel**, avant l'échange des dossiers, parce que l'agent
    précédent peut ne pas connaître `--restore-backup` ;
  - un script ne lit pas la sortie de l'agent avec `$x = & agent.exe` : pour une application sans console,
    PowerShell n'attend pas sa fin et ne capture pas sa sortie. Il passe par `Start-Process -Wait` et un fichier
    de sortie, ou par un tube `| Out-Host`. Quand sa sortie est redirigée, l'agent écrit directement dedans, en
    UTF-8, sans se rattacher à la console ;
  - il demande une confirmation, sauf `-Force`. Les changements détectés depuis la mise à jour sont perdus,
    et c'est dit avant de confirmer.
- **Configuration** : l'agent n'écrit jamais `config.json` après sa création. La compatibilité ascendante
  est vérifiée par un test sur les fichiers que chaque version publiée (0.1 à 0.5) crée au premier
  lancement. Ces fichiers ont été obtenus en lançant ces versions.
- La CI Windows installe une « ancienne » version (même code, numéro 0.1.0), puis le paquet testé, et
  vérifie :
  - `bin.previous` et `install.json` ;
  - la réparation ;
  - le refus d'une version plus ancienne ;
  - le retour arrière avec restauration d'une sauvegarde faite par `--backup`, agent réellement démarré ;
  - la désinstallation complète.

## D32 — Guide utilisateur bilingue, synchronisé avec le code (2026-11-11)
- **Public visé** : la personne qui installe et utilise l'outil sur Windows, pas un développeur. Le README reste
  la documentation technique, en anglais.
- **Deux versions complètes**, `src/docs/guide/fr` (version de référence, comme pour les traductions de
  l'interface) et `src/docs/guide/en`. Elles ont les mêmes 7 pages, numérotées de la même façon :
  installation, utilisation, rapports, configuration, mise à jour, dépannage, confidentialité. Le guide reprend
  les libellés exacts de l'interface dans chaque langue. Les messages de l'agent et des scripts sont en français :
  le guide anglais les cite tels quels, avec leur traduction.
- **Synchronisation garantie par un test** (`UserGuideTests`) :
  - chaque option de `AgentOptions` est lue par réflexion (nom JSON, sections imbriquées, éléments de liste
    `risk.categories[].name`) et doit figurer entre accents graves dans la page de configuration des deux
    langues ;
  - les deux langues doivent avoir les mêmes pages, avec le même nombre de sections, de blocs de code et de
    lignes de tableau ;
  - les liens entre pages doivent viser une page existante.
- **Dans le paquet** : `scripts/build-guide.mjs` (Node.js, sans dépendance, lancé par `publish-windows.ps1`)
  produit `GUIDE.fr.html` et `GUIDE.en.html`, des pages autonomes sans script ni ressource externe, qui
  s'ouvrent hors ligne avec un thème clair ou sombre. Le convertisseur ne gère qu'un sous-ensemble de Markdown
  (titres, listes, tableaux, code, citations, liens), ce qui suffit au guide. L'installation crée le raccourci
  « Guide Change Intelligence » dans la langue de Windows, et l'anglais à défaut. `INSTALL.txt` renvoie au guide.

## D33 — Publication publique sous le nom Nisaba (2026-12-15)
- **Nom visible : Nisaba.** Le produit est publié en open source (licence MIT) dans un dépôt public neuf,
  `Sa-Bo27/nisaba`, avec un historique repartant de zéro. Ce qui est renommé est tout ce que l'utilisateur voit :
  exécutable `Nisaba.exe` (`AssemblyName`), `Product`, dossier de données `%LOCALAPPDATA%\Nisaba` (et
  `~/Library/Application Support/Nisaba` sous macOS), variables `NISABA_HOME` et `NISABA_UI_TOKEN`, raccourcis
  « Nisaba » et « Guide Nisaba », archive `Nisaba-<version>-win-x64.zip`, ligne `--version` « Nisaba X.Y.Z » lue
  par les scripts, préfixe d'objet `[Nisaba]`, pied des rapports, interface, guide, `INSTALL.txt`.
- **Conservé** : les projets, namespaces et dossiers `ChangeIntelligence.*` (invisibles pour l'utilisateur ; les
  renommer toucherait chaque fichier sans bénéfice), l'en-tête anti-CSRF `X-Change-Intelligence`, et les décisions
  précédentes, qui gardent l'ancien nom.
- **Pas de migration** depuis `%LOCALAPPDATA%\ChangeIntelligence` : aucune version n'a été diffusée publiquement.
  Un bêta-testeur désinstalle l'ancienne version, puis installe Nisaba. Une configuration existante qui contient
  encore `"subjectPrefix": "[Change Intelligence]"` reste valide.
- **Version 1.1.0** : le dossier d'installation change, ce qui n'est pas une simple correction.
- **Notes de Release en anglais**, pour un public international ; le guide reste bilingue. Avec un dépôt public,
  le job `release` produit l'attestation de provenance (gratuite seulement pour un dépôt public).

## D34 — macOS Apple Silicon (v1.2.0) (2026-12-17)
- **Cible** : Mac Apple Silicon uniquement (`osx-arm64`). Pas de version Intel : le CI ne peut plus la tester sur
  un vrai Mac Intel, et l'IA locale y serait lente. À reconsidérer si des utilisateurs la demandent.
- **Paquet** : `scripts/publish-macos.sh`, même publication que Windows (fichier unique autonome, `libe_sqlite3.dylib`
  à côté, interface, guide), archive `Nisaba-<version>-osx-arm64.tar.gz` (conserve les droits d'exécution, dossier
  racine compris). La publication doit se faire **sur un Mac** : le SDK .NET y signe l'exécutable (signature ad hoc,
  sans identité), sans laquelle macOS refuse de lancer un binaire arm64.
- **Scripts bash** (`scripts/macos/`, bash 3.2 fourni avec macOS, aucune dépendance) qui reprennent D31 à
  l'identique : `install.sh` (`--no-start`, `--allow-downgrade`, `--rollback-on-failure`), `rollback.sh` (`--force`,
  `--no-start`), `uninstall.sh` (`--keep-data`, `--remove-data`, `--force`), même `install.json` (lu avec `plutil`),
  `bin.previous`, refus d'une version plus ancienne, réparation. Avec `set -o pipefail`, aucune sortie n'est passée
  à `grep -q` ou `head` dans un tube (SIGPIPE ferait échouer le test au hasard) : elle est d'abord capturée.
- **Démarrage à l'ouverture de session** : agent launchd de l'utilisateur, `~/Library/LaunchAgents/
  io.github.sa-bo27.nisaba.plist`, chargé par `launchctl bootstrap gui/<uid>`. Ni `sudo` ni démon système (le script
  refuse d'être lancé en root). Pas de relance automatique (comme le raccourci Démarrage sous Windows), priorité basse
  (`ProcessType Background`), `PATH` complété par Homebrew, où Git est souvent installé. Si launchd refuse l'agent
  (session sans interface graphique), le script le lance directement et le dit.
- **Équivalent du menu Démarrer** : `~/Applications/Nisaba.app` (lance `Nisaba --open`) et `Guide Nisaba.app`, de
  petits lanceurs créés sur place par le script : sans quarantaine, Gatekeeper ne les bloque pas.
- **Gatekeeper** : le binaire n'est pas signé par un développeur Apple (compte payant, notarisation) : macOS refuse de
  lancer un fichier téléchargé par un navigateur (quarantaine). Le guide fait télécharger et vérifier l'archive dans le
  Terminal (`curl`, `shasum -c`, `gh attestation verify`), ce qui n'ajoute pas de quarantaine. Sinon, `install.sh`
  l'explique et ne retire la quarantaine que de ce paquet, après confirmation (`OUI`, ou `--yes`). Avant, il vérifie
  la signature de chaque binaire (`codesign --verify --strict` : un fichier modifié arrête l'installation). Une
  signature Developer ID et la notarisation supprimeront cette étape.
- **Dossiers surveillés par défaut** sous macOS : `~/Developer` (Xcode), `~/Projects`, `~/code`, `~/dev`, `~/src`,
  `~/repos`, `~/Documents/GitHub` (GitHub Desktop) ; Windows inchangé. `--diagnostics` indique sous macOS si l'agent
  launchd est présent (information seulement, sans effet sur l'état).
- **Tests** : `scripts/macos/test-install.sh` rejoue sur le runner macOS du CI les cycles testés sous Windows
  (installation réelle avec launchd, interface, instance unique, désinstallation, mise à jour, réparation, refus de
  rétrogradation, retour arrière avec restauration de sauvegarde). `NISABA_HOME`, `NISABA_LAUNCH_AGENTS_DIR` et
  `NISABA_APPLICATIONS_DIR` permettent de le lancer sur un poste de développement sans toucher à la session.
- **Release** : un job par paquet (le paquet macOS est construit sur un runner macOS), puis un job `release` qui
  calcule un seul `SHA256SUMS.txt`, signe l'attestation des deux archives et de leurs exécutables, et crée la Release.
- Apple Mail ignore `X-Unsent` : le guide indique *Message > Renvoyer* (⇧⌘D), qui ouvre un brouillon modifiable.
- **Fichiers de verrouillage NuGet** (corrigé le 2026-12-18) : `RuntimeIdentifiers` = `win-x64;osx-arm64` dans
  `Directory.Build.props`, sinon la restauration verrouillée du CI échoue (`NU1004`) : à la publication macOS si
  `osx-arm64` manque, au build si un fichier contient une cible que le projet ne déclare pas. Pour vérifier
  localement : `CI=true dotnet restore` **sans** `--force-evaluate` (qui réécrit les fichiers au lieu de les contrôler).

## D35 — Import de l'historique Git au premier passage (v1.3.0) (2026-12-17)
- **Problème** : l'agent n'enregistrait que ce qu'il voyait arriver. Après l'installation, un rapport sur la semaine
  ou le mois passés était vide : le premier usage décevait.
- **Import une fois par dépôt** : après chaque cycle d'examen, l'agent importe l'historique d'**un** dépôt en attente
  (colonne `Repository.HistoryImportedAtUtc`, migration **009** ; NULL = à importer). Un seul dépôt par cycle : le
  démarrage reste discret même avec beaucoup de dépôts. Les dépôts déjà suivis avant la mise à jour sont importés
  aussi. Seuls les dépôts acceptés par la surveillance (`RepositoryMonitor.IsHealthy` : collectés avec succès, donc
  passés par `RepositoryGuard`) sont lus.
- **Une commande Git en lecture seule** : `git log --branches HEAD --since=<date> -n <max>` (format fixe avec les
  parents, `--no-mailmap`, `--no-show-signature`), dans la liste blanche `GitCommand.CommitHistory`. La date est
  produite par le code. Puis une commande `diff --numstat` par commit pour le risque, comme pour un commit vu arriver.
- **Événements** : un `NewCommit` par commit, **daté de sa date d'auteur** (les rapports filtrent par date de
  détection), résumé « Importé de l'historique Git : <objet> », `BeforeValue` = premier parent, `AfterValue` = commit :
  la lecture du code pour un rapport fonctionne comme pour un commit vu arriver. Aucune alerte (faits passés), pas de
  bonus « branche protégée » (inconnu après coup). Les commits déjà enregistrés ne sont pas réimportés.
- **Tous les auteurs**, comme la capture en direct : un rapport décrit l'activité du dépôt.
- **Configuration** : section `history`, `importDays` (90 par défaut, la plus longue période d'un rapport ; 0 = pas
  d'import ; au plus `retention.eventDays`, sinon les commits seraient aussitôt purgés) et `maxCommits` (500).
- Historique illisible (dépôt sans commit) : le dépôt reste en attente, nouvel essai au prochain démarrage.

## D36 — Agent de développement séparé de la version installée (2026-12-18)
- **Problème** : depuis le renommage (D33), `dotnet run` et `aspire run` utilisaient le même dossier de données que
  la version installée (`%LOCALAPPDATA%\Nisaba`), qui tourne en permanence : l'agent de développement s'arrêtait
  aussitôt (code 4, « un agent tourne déjà »). Il visait aussi le même port (47820).
- **Dossier** : le profil de lancement (`launchSettings.json`) et l'AppHost Aspire fixent `NISABA_HOME` à
  `%LOCALAPPDATA%/Nisaba-dev` (`~/Library/Application Support/Nisaba-dev` sous macOS) : configuration, base et
  journaux de développement à part, l'installation n'est jamais modifiée.
- **Port** : nouvelle variable `NISABA_UI_PORT` (47821 en développement), qui remplace `uiPort` de `config.json` et
  passe par la même validation. Le proxy de `ng serve` (`proxy.conf.json`) et l'AppHost visent 47821.
- Réservé au développement : le guide utilisateur n'en parle pas ; le README (section Development) l'explique.
