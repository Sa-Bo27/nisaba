# Rapports d'activité

L'écran **Rapports** prépare un compte rendu de ce qui a été fait sur vos dépôts pendant une période : un résumé
par dépôt et une synthèse globale. Il est rédigé par un modèle d'IA **installé sur votre poste**, relu et corrigé
par vous, puis ouvert en brouillon dans Outlook (ou votre client mail), où vous cliquez vous-même sur *Envoyer*.

Cette fonction est désactivée par défaut. Le reste de l'outil fonctionne sans elle.

## Installer l'IA locale (Ollama)

1. Installez [Ollama pour Windows](https://ollama.com/download). Il s'installe dans votre profil et démarre avec
   Windows ; si l'installation demande des droits administrateur sur votre poste, voyez avec le service
   informatique.
2. Téléchargez un modèle, dans PowerShell :

   ```powershell
   ollama pull qwen2.5
   ```

3. Vérifiez qu'il répond : `ollama run qwen2.5 "Bonjour"` doit afficher une réponse.

**Quel modèle choisir ?** Sur un poste avec une carte graphique récente, `qwen2.5` (environ 5 Go) écrit bien en
français et en anglais, en une quinzaine de secondes par dépôt. Sans carte graphique, préférez un modèle plus
petit comme `llama3.2:3b` (2 Go), plus rapide mais moins précis. Évitez les modèles qui « réfléchissent » longtemps
avant de répondre (par exemple `qwen3`) sur un poste sans carte graphique : ils dépassent souvent le délai.

## Activer les rapports

Dans `config.json`, renseignez la section `ai` avec le nom exact du modèle (tel qu'affiché par `ollama list`) :

```json
"ai": {
  "enabled": true,
  "model": "qwen2.5:latest"
}
```

Redémarrez l'agent (voir [Dépannage](06-depannage.md)), puis lancez `--diagnostics` : la section IA doit indiquer
que le serveur répond et que le modèle est installé. L'adresse d'Ollama est obligatoirement locale
(`127.0.0.1`, `localhost` ou `[::1]`) : une adresse réseau est refusée au démarrage.

## Préparer un rapport

Dans **Rapports > Nouveau rapport** :

1. choisissez la **période** (7, 14 ou 30 derniers jours, ou des dates précises, 90 jours au plus) ;
2. cochez les **dépôts** concernés ;
3. choisissez la **langue** du rapport (français ou anglais) ;
4. laissez **Inclure le code** décoché, sauf besoin particulier (voir ci-dessous) ;
5. cliquez sur **Aperçu**.

L'aperçu montre **exactement** le texte que le modèle lira, dépôt par dépôt. Rien n'est envoyé au modèle avant que
vous cliquiez sur **Générer**. La génération continue en arrière-plan si vous quittez la page, et reprend après un
redémarrage de l'agent ; l'avancement de chaque dépôt est affiché, et **Annuler** l'arrête.

**Ce que le modèle lit.** Par défaut, seulement ce que l'historique contient déjà : messages de commit, noms des
auteurs, dates, noms des fichiers modifiés avec le nombre de lignes, catégories de risque. Si vous cochez **Inclure
le code**, des extraits de diff sont ajoutés, sauf pour les fichiers sensibles (`.env`, clés…), les binaires et les
fichiers non suivis, dans une limite de taille. Le code n'apparaît jamais dans l'email.

Les chiffres du rapport (commits, auteurs, fichiers, lignes, risque) sont calculés par l'outil, pas par le modèle :
ils ne peuvent pas être inventés.

## Relire et corriger

Le rapport généré s'ouvre dans l'écran de relecture. Corrigez l'**objet**, la **synthèse** et, pour chaque dépôt, le
**résumé**, les **faits marquants** et les **points d'attention** (un élément par ligne). C'est ce texte, et lui
seul, qui sera envoyé. Cliquez sur **Enregistrer** : la mention « Modifications non enregistrées » reste affichée tant que ce n'est pas
fait.

- Si le modèle n'a pas pu résumer un dépôt, la section l'indique : **Réessayer** relance ce seul dépôt (après un
  nouvel aperçu), ou complétez le texte vous-même.
- **Refaire en anglais** (ou en français) crée un nouveau rapport, avec la même période et les mêmes dépôts ;
  l'ancien reste dans l'historique.

Les rapports sont conservés 90 jours par défaut (`retention.digestDays`), puis supprimés.

## Envoyer par email

Dans **Destinataires**, saisissez les adresses en **À** et en **Cc** (vous pouvez coller une liste séparée par des
virgules ou des points-virgules). Les adresses déjà utilisées pour ces dépôts sont proposées ; la croix à côté d'une
suggestion la retire définitivement.

**Ouvrir dans le client mail** crée un brouillon et l'ouvre dans votre client mail par défaut. Vérifiez-le, puis
cliquez sur *Envoyer*. L'agent n'envoie rien lui-même : pas de serveur de messagerie, pas de mot de passe, et les
règles de votre entreprise (signature, filtrage, archivage) s'appliquent comme pour tout email.

- Si aucun client mail ne s'ouvre, utilisez **Télécharger le brouillon (.eml)** puis ouvrez le fichier.
- L'outil ne peut pas savoir si l'email est réellement parti : le rapport est marqué « exporté ».

## Sur un Mac

Installez [Ollama pour macOS](https://ollama.com/download) : l'application tourne dans la barre des menus et démarre
avec la session. Les Mac Apple Silicon utilisent leur processeur graphique : `qwen2.5` y rédige un résumé en quelques
secondes. La configuration de la section `ai` est la même que sous Windows.

Apple Mail ignore la marque « brouillon » de l'email préparé et l'affiche comme un message reçu. Choisissez
*Message > Renvoyer* (⇧⌘D) : Mail ouvre un brouillon modifiable, avec l'objet, le texte et les destinataires.
