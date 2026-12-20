# Nisaba — interface locale

Angular 22 (composants autonomes, signaux, sans zone.js), servie par l'agent sur
`http://127.0.0.1:47820`. Lecture seule, bilingue français / anglais, thème « verre ».

```sh
npm ci
npm start          # ng serve sur http://localhost:4200, /api relayé vers l'agent (proxy.conf.json)
npm test           # Vitest
npm run build      # dist/change-intelligence-ui/browser
```

En développement, lancez l'agent (`dotnet run --project ../ChangeIntelligence.Agent`), puis ouvrez
`http://localhost:4200/#token=<contenu du fichier ui-token>` : le jeton est échangé contre le cookie
de session via le proxy.

Le code est rangé par fonctionnalité, comme le backend (D26) : chaque dossier de `features` regroupe
ses contrats (`*.models.ts`), son client d'API (`*.api.ts`), ses écrans, ses composants et sa mise en
forme. Une fonctionnalité peut utiliser les modèles et composants d'une autre (un événement porte
une analyse de risque, par exemple).

| Dossier | Contenu |
| --- | --- |
| `src/app/core/session` | Session (code de lancement ou jeton échangé contre un cookie), intercepteur |
| `src/app/core/agent` | État de l'agent (actif, en retard, en échec), partagé par le cadre et les écrans |
| `src/app/core/i18n` | Traductions (`fr.ts` fait référence) |
| `src/app/features/dashboard` | Tableau de bord |
| `src/app/features/repositories` | Dépôts et détail d'un dépôt |
| `src/app/features/events` | Événements : écran, chronologie, mise en forme des commits |
| `src/app/features/alerts` | Alertes : écran, liste, acquittement |
| `src/app/features/risk` | Analyse de risque : pastille, panneau détaillé |
| `src/app/features/health` | Santé et rapport : écran, graphiques |
| `src/app/features/digests` | Rapports d'activité : nouveau rapport (aperçu, génération), relecture, destinataires, export vers le client mail |
| `src/app/layout` | Cadre (navigation, état de l'agent, langue) et écrans d'accès |
| `src/app/shared` | Éléments communs à plusieurs écrans : sélecteur de période, icônes de statut (SVG), gabarit des écrans (`_page.scss`, chargé une fois par `styles.scss`) |
| `src/styles.scss` | Thème : variables (couleurs, statuts, tailles, rayons), fond, panneaux de verre, boutons, pastilles. Les composants n'utilisent que ces variables, sans couleur ni taille en dur |

La CSP de l'agent interdit tout script en ligne : l'injection du CSS critique est désactivée dans
`angular.json`, et aucune police n'est téléchargée (polices système).
