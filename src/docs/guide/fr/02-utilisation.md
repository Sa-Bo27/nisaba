# Utilisation

L'interface s'ouvre par **menu Démarrer > Nisaba**. Elle ne fonctionne que si l'agent tourne. La
langue se choisit en bas du menu de gauche (français ou anglais).

## Accès à l'interface

Le raccourci du menu Démarrer ouvre une session sans mot de passe à saisir : il transmet au navigateur un code
à usage unique, valable deux minutes. La session prend fin après 8 heures sans activité, après 24 heures dans
tous les cas, quand vous cliquez sur *Se déconnecter*, ou quand l'agent redémarre. Il suffit alors de rouvrir
le raccourci.

Ne mettez pas l'adresse `http://127.0.0.1:47820` en favori : si ce port est occupé par un autre programme,
l'agent en choisit un autre, et seul le raccourci connaît la bonne adresse.

Pour choisir le navigateur : `Nisaba.exe --open --browser chrome` (ou `edge`, `firefox`),
ou la clé `uiBrowser` de la configuration.

## Tableau de bord

Les dernières 24 heures sur ce poste : l'état de l'agent (actif, en retard, en échec), les points d'attention,
les alertes ouvertes, l'activité de chaque dépôt et les derniers événements. C'est l'écran à regarder en premier.

## Dépôts

La liste des dépôts connus, avec leur branche, leur dernier commit, le nombre de fichiers en cours de
modification et leur activité récente. Un dépôt marqué « non trouvé à la dernière découverte » a été déplacé
ou supprimé : son historique reste consultable.

Cliquer sur un dépôt affiche son état fichier par fichier, son analyse de risque et ses derniers événements. Le
bouton **Inclure dans un rapport** prépare un compte rendu d'activité limité à ce dépôt.

## Événements

La chronologie complète de ce qui a été détecté, du plus récent au plus ancien :

| Événement | Signification |
| --- | --- |
| Première observation | Le dépôt vient d'être découvert : état de départ |
| Nouveau commit | Un ou plusieurs commits sont arrivés ; leurs messages, auteurs et dates sont affichés |
| Changement de branche | La branche courante a changé |
| Ajouté, Modifié, Supprimé, Renommé | Un fichier suivi par Git a changé |
| Non suivi | Un nouveau fichier n'est pas encore suivi par Git |
| Conflit | Un fichier est en conflit de fusion |
| Modification annulée | Un fichier est revenu à son état du dernier commit |
| Arbre propre | Plus aucune modification en cours |
| Collecte en échec | Le dépôt n'a pas pu être lu (voir [Dépannage](06-depannage.md)) |

Les filtres permettent de choisir un dépôt, des types d'événements, une période et de chercher un texte, y
compris dans les messages et auteurs des commits.

## Alertes

Les règles repèrent ce qui mérite votre attention :

| Règle | Gravité | Déclenchée quand |
| --- | --- | --- |
| Commit sur une branche protégée | Attention | Un commit arrive directement sur `main` ou `master` |
| Fichier sensible touché | Critique | Un fichier comme `.env`, `*.pem`, `id_rsa` est ajouté ou modifié |
| Conflit de fusion | Attention | Un fichier est en conflit |
| Collecte en échec | Attention | Un dépôt reste illisible plus de 30 minutes |
| Changement à risque élevé | Attention | Un commit ou des modifications en cours atteignent le seuil de risque élevé |

Une alerte reste **ouverte** tant que vous ne l'avez pas acquittée. Tant qu'elle est ouverte, la même situation
ne crée pas de nouvelle alerte. **Acquitter** signifie « vu » : l'alerte reste dans l'historique. Le bouton
*Tout acquitter* traite d'un coup toutes les alertes affichées. Les règles se règlent dans la configuration
(section `rules`).

## Analyse de risque

Chaque nouveau commit, et les modifications en cours, reçoivent une note de 0 à 100, calculée sans IA à partir
du nombre de lignes et de fichiers touchés, des catégories de fichiers (intégration continue, base de données,
infrastructure, sécurité, dépendances, configuration), des fichiers binaires, des grosses suppressions, de
l'absence de tests et des branches protégées. Le détail de chaque point est affiché : rien n'est caché.

Niveaux par défaut : faible en dessous de 30, moyen de 30 à 59, élevé à partir de 60. Seuls les noms de fichiers
et les nombres de lignes sont utilisés, jamais leur contenu.

## Santé

La régularité de l'agent : nombre et durée des cycles d'examen, interruptions (poste en veille, session fermée),
échecs de collecte, fichiers modifiés en rafale (souvent une sauvegarde automatique ou un outil de build).

La section **Fiabilité** suit l'agent dans la durée, sur 7, 30 ou 90 jours : démarrages, arrêts non propres
(plantage, arrêt forcé ou poste éteint sans fermer la session), santé de chaque dépôt, taille de l'historique et
versions installées. La section **Conservation** indique combien de temps chaque donnée est gardée et quand a eu
lieu la dernière purge (voir [Confidentialité](07-confidentialite.md)).

## Ligne de commande

Toutes les commandes s'utilisent avec `& "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe"`,
suivi de :

| Option | Effet |
| --- | --- |
| `--open [--browser chrome]` | Ouvre l'interface de l'agent en cours d'exécution |
| `--diagnostics` | Vérifie la configuration, Git, les dossiers, la base et l'IA (aussi écrit dans `diagnostics.txt`) |
| `--report [--hours N]` | Bilan des dernières 24 heures, ou N heures (aussi écrit dans `report.txt`) |
| `--version` | Version du programme et du schéma de base |
| `--list-backups` | Sauvegardes de la base |
| `--backup <fichier>` | Copie cohérente de la base dans un fichier (possible pendant que l'agent tourne) |
| `--restore-backup <fichier\|latest>` | Restaure une sauvegarde (agent arrêté) |

Ajoutez `| Out-Host` pour que PowerShell attende la fin de la commande et affiche son résultat.

## Sur un Mac

L'interface s'ouvre par *Applications* > **Nisaba**, ou en tapant « Nisaba » dans Spotlight (⌘ Espace). Les commandes
ci-dessus s'utilisent dans le Terminal avec le programme installé, sans `| Out-Host` :

```sh
"$HOME/Library/Application Support/Nisaba/bin/Nisaba" --diagnostics
"$HOME/Library/Application Support/Nisaba/bin/Nisaba" --open --browser firefox
```
