# Confidentialité et données

## Ce qui ne quitte jamais votre poste

- **L'historique** reste dans `%LOCALAPPDATA%\Nisaba\data\changes.db` (sur un Mac : `~/Library/Application Support/Nisaba/data/changes.db`). Aucun serveur, aucun compte en
  ligne, aucune télémétrie : même les mesures de fiabilité restent locales.
- **L'interface** n'écoute que sur l'adresse locale `127.0.0.1` : elle n'est pas joignable depuis le réseau. Les
  autres comptes du poste ne peuvent pas lire votre jeton d'accès, donc pas votre historique.
- **L'IA** fonctionne sur votre poste (Ollama). L'adresse configurée doit être locale : une adresse réseau est
  refusée au démarrage. Le modèle ne lit que ce que vous avez vu dans l'aperçu.
- **Les emails** sont envoyés par vous, depuis votre client mail. L'agent ne connaît aucun serveur de messagerie
  ni aucun mot de passe.
- **Vos dépôts** sont lus, jamais modifiés, et l'agent ne contacte jamais les serveurs Git (pas de `fetch`).

## Ce qui est enregistré

| Donnée | Contenu | Durée par défaut |
| --- | --- | --- |
| Dépôts | Chemin et nom | Tant qu'ils existent |
| États des dépôts | Branche, dernier commit, liste des fichiers en cours avec date et taille | 30 jours (le dernier est toujours gardé) |
| Événements | Type, fichier concerné ; pour les commits : message, auteur (nom), date | 365 jours |
| Analyse de risque | Note, raisons, noms de fichiers et nombres de lignes | Avec l'événement |
| Alertes | Règle, fichier ou commit concerné, date d'acquittement | Ouvertes : toujours ; acquittées : 180 jours |
| Cycles d'examen | Heure, durée, nombre d'échecs | 30 jours |
| Mesures de fiabilité | Sessions de l'agent, santé des dépôts par heure, taille de la base | 90 jours |
| Rapports d'activité | Texte du rapport (brouillon et version corrigée), empreinte de ce qui a été envoyé au modèle | 90 jours |
| Adresses email | Adresses utilisées, par dépôt (si `digest.rememberRecipients`) | Jusqu'à leur suppression |
| Journaux | Activité de l'agent, erreurs | 14 jours |

**Jamais enregistré :** le contenu de vos fichiers, les diffs, les secrets, le texte envoyé au modèle (seule son
empreinte est gardée). Seule exception : pendant la génération d'un rapport, le texte à envoyer au modèle est gardé
pour pouvoir reprendre après un redémarrage, puis effacé dès la fin.

## Durées de conservation

Une fois par jour, l'agent supprime ce qui dépasse les durées de la section `retention` (voir
[Configuration](04-configuration.md)), puis rend la place libérée au disque. Ce qui reste utile n'est jamais
supprimé : le dernier état de chaque dépôt, les alertes non acquittées et les événements qu'elles concernent.

L'écran **Santé > Conservation** affiche les durées effectives, le nombre de lignes par table et la date de la
dernière purge.

## Supprimer ses données

- **Une adresse email mémorisée** : la croix à côté de la suggestion, dans l'écran de relecture d'un rapport.
- **Un rapport** : bouton *Supprimer* de l'écran de relecture.
- **Tout l'historique** : désinstallez avec `-RemoveData` et confirmez (voir [Installation](01-installation.md)), ou
  arrêtez l'agent et supprimez le dossier `%LOCALAPPDATA%\Nisaba\data`. Les sauvegardes
  (`data\backups`) et les bases mises de côté (`data\changes-replaced-*.db`) sont dans ce même dossier.

## Points à connaître

- Les comptes rendus contiennent les noms des auteurs des commits et le résumé de leur travail. Dans certaines
  organisations, un tel suivi doit être présenté aux représentants du personnel ou au délégué à la protection des
  données : renseignez-vous avant de diffuser des rapports qui concernent d'autres personnes que vous.
- Les fichiers `diagnostics.txt`, `report.txt` et les journaux contiennent les chemins et noms de vos dépôts.
- Le fichier `ui-token` donne accès à votre historique : ne le partagez pas.
