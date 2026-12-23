# Cortex Companion

[English](README.md) | Français

Cortex Companion est l'application Windows de Cortex.
Elle cherche dans vos documents : un dossier de votre ordinateur et, si vous en ajoutez, des pages Confluence.
Vous n'avez besoin ni d'un terminal ni d'un fichier de configuration.
Vous mettez la recherche à jour avec un bouton, ou à heure fixe.
Elle peut connecter vos outils d'IA aux mêmes documents.

## Installer

L'installeur de Cortex installe Companion : suivez [Installation sous Windows](https://github.com/VBlackJack/Cortex/blob/main/docs/fr/installation-windows.md).
Lancez l'installeur depuis l'Explorateur de fichiers.

## Première utilisation

Ouvrez **Cortex Companion** depuis le menu Démarrer.

L'installeur a choisi votre dossier de documents et connecté vos outils d'IA.
**Accueil** dit **Vos documents ne sont pas encore prêts pour la recherche**.
Faites une seule chose : mettez à jour vos documents.

### 1. Mettre à jour vos documents

1. Mettez vos documents dans votre dossier. Cortex lit les fichiers Markdown (`.md`) et PDF.
2. Sur **Accueil**, choisissez **Mettre à jour mes documents**. Companion ouvre **Synchronisation**.
3. Attendez **Vos documents sont à jour**.

La première mise à jour peut prendre du temps. Vous pouvez continuer à travailler.
Si vous lisez **Aucun document n'a été trouvé dans ce dossier**, le dossier ne contient aucun fichier Markdown ou PDF.
Aucun dossier choisi, ou un autre voulu ? Dans **Réglages**, sous **Dossier de documents**, choisissez **Parcourir**, puis **Enregistrer le dossier**.

### 2. Redémarrer vos outils d'IA

Fermez vos outils d'IA, puis rouvrez-les. Pour un outil installé ensuite :

1. Sur **Accueil**, choisissez **Connecter un outil d'IA**.
2. Choisissez **Connecter mes outils d'IA**.
3. Redémarrez les outils d'IA que Companion nomme.

### Rechercher

1. Ouvrez **Recherche**, ou utilisez le champ de **Accueil**.
2. Tapez votre question dans **Question ou mots-clés**.
3. Appuyez sur `Entrée`.
4. Choisissez un résultat pour lire son aperçu.
5. Choisissez **Ouvrir la source**, ou double-cliquez sur le résultat.

**Copier l'extrait et sa référence** copie le texte et sa provenance.
**Filtres** resserre la recherche.
Si vous modifiez la question, les résultats restent jusqu'à la recherche suivante.

### Mettre à jour automatiquement

1. Ouvrez **Planification**.
2. Choisissez **Tous les jours** ou **Toutes les heures** sous **Fréquence**.
3. Réglez **Heure de début (HH:mm, par exemple 12:30)**.
4. Choisissez **Activer la mise à jour automatique**.

Elle s'exécute quand votre session Windows est ouverte.
Elle lit d'abord les nouvelles pages Confluence, puis votre dossier de documents.
Confluence est lu environ une fois par jour, et plus tôt après un changement de vos sources, même avec **Toutes les heures**.
Pour l'arrêter, choisissez **Désactiver la mise à jour automatique** sur la même page, puis confirmez.

## Les sept pages

- **Accueil** : l'état de vos documents, une action principale, un champ de recherche et **À regarder**.
- **Recherche** : votre question, les résultats et un aperçu.
- **Mes sources** : votre dossier de documents et vos pages Confluence.
- **Synchronisation** : les étapes de la mise à jour en cours, et la dernière.
- **Historique** : ce que chaque mise à jour a fait, et pourquoi quelque chose a échoué.
- **Planification** : la mise à jour automatique.
- **Réglages** : dossier, outils d'IA, apparence et langue, connexion à Cortex.

## Pages Confluence

1. Ouvrez **Mes sources**.
2. Choisissez **Ajouter des pages Confluence** (ou **Ajouter des pages** si vous en avez déjà).
3. Collez l'adresse d'une page ou d'un espace dans **Lien Confluence**.
4. Si **Type de documents** s'affiche sous le lien, choisissez-le maintenant. L'espace garde ce choix.
5. Choisissez **Voir les documents à ajouter**. Si Companion demande la **Clé de l'espace**, tapez-la sous le lien et choisissez de nouveau le bouton.
6. Si Companion demande votre accès, remplissez **Date d'expiration du jeton d'accès** et **Jeton d'accès Confluence**, puis choisissez **Enregistrer et continuer**.
7. Dans la fenêtre qui s'ouvre, choisissez **Cette page seule**, **Cette page et ses sous-pages**, ou tout l'espace.
8. Vérifiez le nombre de pages, puis choisissez **Enregistrer et mettre à jour**.

Si l'espace est déjà dans **Mes sources**, choisissez la même option qu'avant, ou tout l'espace : Companion refuse un mélange.
Si la page est déjà couverte, une deuxième fenêtre demande de choisir **Élargir la source** ou **Remplacer la sélection**.

**Enregistrer pour plus tard** garde votre choix sans rien télécharger.
Pour modifier un espace ensuite, utilisez **Modifier** ou **Retirer de Cortex**.
Après **Retirer de Cortex**, choisissez **Mettre à jour mes documents** : les pages quittent alors la recherche.
Rien n'est jamais modifié ni supprimé dans Confluence.

Où vont vos données :

- Votre jeton d'accès reste dans le Gestionnaire d'identification Windows. Cortex ne l'écrit dans aucun fichier et ne l'envoie qu'à votre serveur Confluence.
- Votre dossier de documents est lu sur place. Companion n'en envoie rien.
- L'index de recherche et les totaux d'activité restent sur votre ordinateur.
- Companion contacte GitHub seulement quand vous choisissez **Vérifier les mises à jour**, sous **Versions et mises à jour** dans **Accueil**.
- Un outil d'IA que vous connectez peut envoyer ce qu'il lit à son propre service.

## Quand quelque chose ne va pas

1. Lisez le bandeau de **Accueil**. Il dit ce qui ne va pas et propose un bouton.
2. Lisez **À regarder**. Chaque ligne a son bouton.
3. Un bandeau rouge avec **Ouvrir le dossier des journaux** signale qu'une action n'a pas abouti. Réessayez d'abord. Si cela se reproduit, choisissez **Ouvrir le dossier des journaux**.
4. Dans **Historique**, ouvrez **Ce qui s'est passé** sous une mise à jour en échec ou incomplète.

Détails techniques :

- **Détails techniques**, en bas de **Mes sources** et de **Synchronisation**.
- **Copier les détails techniques**, dans **Historique**, à l'intérieur de **Ce qui s'est passé**.
- **Copier le rapport d'aide**, sous **Diagnostic** dans **Réglages**. Choisissez d'abord **Vérifier** sous **Outils d'IA** : **Diagnostic** apparaît après la vérification. Le rapport ne contient aucun document.
- **Détails techniques de la tâche Windows**, dans **Planification**.

Les journaux sont dans `%LOCALAPPDATA%\CortexCompanion\logs`.

Si Cortex est introuvable ou répond trop lentement :

1. Ouvrez **Réglages**, puis **Connexion à Cortex**.
2. Vérifiez **Chemin de cortex.exe**. L'installeur le place dans `%LOCALAPPDATA%\Programs\Cortex\cortex.exe`. Si Cortex est trop lent, choisissez une durée plus longue dans **Temps laissé à Cortex pour répondre (secondes)**.
3. Choisissez **Enregistrer et connecter**.

## Clavier

| Touche | Action |
|---|---|
| `F5` | Actualiser la page (toutes les pages sauf Recherche). La touche marche dès qu'un bouton ou un champ de la page est actif ; juste après un clic dans le menu, choisissez plutôt **Actualiser** en haut de la page |
| `Entrée` | Valider le champ : question, lien, jeton, dossier, chemin du programme, heure. Sur un résultat, ouvrir sa source |
| `Flèche bas` | Aller de la question au premier résultat |
| `Ctrl+S` | Dans Réglages : enregistrer le dossier, ou enregistrer et connecter, depuis le champ du chemin concerné |
| `Tab` / `Maj+Tab` | Passer d'un contrôle à l'autre ; le contrôle actif est entouré |
| `Échap` | Arrêter une recherche ; dans Mes sources, arrêter la lecture des pages ou fermer le formulaire ; fermer une boîte de dialogue sans confirmer |

## Pour les développeurs

### Construire et tester

Prérequis : Windows et le SDK .NET 10.

```powershell
dotnet restore CortexCompanion.sln --locked-mode
dotnet list CortexCompanion.sln package --vulnerable --include-transitive
pwsh -NoProfile -File tools/ci-csharp-style.ps1
dotnet format CortexCompanion.sln --verify-no-changes --no-restore
dotnet build CortexCompanion.sln -c Release --no-restore -warnaserror
dotnet test CortexCompanion.sln -c Release --no-build --no-restore
```

- Les déclarations C# implicites `var` sont refusées. Activez la barrière de pre-push une fois par clone : `git config core.hooksPath .githooks`.
- Des tests gardent la mise en page, les couleurs, le contraste, les textes affichés, la typographie et les libellés cités dans la documentation.
- Le test d'ensemble ouvre la vraie fenêtre sur le bureau courant.

Voir le [guide de validation](docs/validation.fr.md) pour les contrôles manuels.

### Contrats avec Cortex

- Companion pilote `cortex.exe` par ses commandes JSON. Il n'accepte aucun Cortex plus ancien que celui avec lequel il est livré.
- `%LOCALAPPDATA%\CortexCompanion\settings.json` contient les réglages de Companion : le chemin de `cortex.exe`, le délai maximal, le thème et la langue.
- Le dossier de documents, les dossiers de section et le mode serveur sont lus et modifiés seulement par `cortex config`, en compare-and-swap.
- Les réglages Confluence sont dans `%APPDATA%\Cortex\confluence.toml`, écrits par un écrivain verrouillé, validé et atomique. Le jeton n'y figure jamais. Un `base_url` non `https` hors bouclage est refusé.
- Les mises à jour s'exécutent dans un processus séparé qui survit à la fenêtre. Un arrêt n'atteint qu'un processus dont l'identité enregistrée correspond encore.
- Retirer ou remplacer quelque chose demande d'abord une confirmation : pages, mode de collecte, dossier de section, mise à jour en cours, tâche planifiée.

### Preuves d'interopérabilité

Dix scripts Python sous `tests/interop/` vérifient ce que Companion et Cortex partagent.
Le workflow `interoperability` des deux dépôts les exécute à chaque push et pull request.
Il utilise la branche partenaire de même nom, sinon `main` ; le paramètre manuel `peer_ref` en choisit une autre.

| Script | Ce qu'il vérifie |
|---|---|
| `lock_interop_proof.py` | Chaque côté refuse le verrou de configuration tenu par l'autre |
| `renderer_differential_proof.py` | C# et Python écrivent les mêmes octets de réglages Confluence |
| `search_contract_proof.py` | Résultats et méthodes de recherche |
| `confluence_contract_proof.py` | Documents resolve, preview, pages, catalog et status |
| `daemon_and_server_contract_proof.py` | Mode serveur et état du service partagé |
| `stats_and_profile_contract_proof.py` | Totaux d'activité et réglages d'équipe |
| `status_contract_proof.py` | Rapports d'état de l'index |
| `doctor_and_clients_contract_proof.py` | Contrôles de santé et enregistrement des outils d'IA |
| `cli_surface_proof.py` | Cortex analyse chaque ligne de commande que Companion construit |
| `daemon_pipe_proof.py` | Recherche et annulation sur le vrai service partagé |

Pour les lancer localement, il faut `dotnet`, un Python avec les dépendances de Cortex, et un clone de Cortex dans `../Cortex` (ou `CORTEX_CHECKOUT`).

```powershell
dotnet build tests/CortexCompanion.LockProbe/CortexCompanion.LockProbe.csproj
Get-ChildItem tests/interop/*_proof.py | ForEach-Object { python $_.FullName }
```

Un script en échec sort avec un code différent de `0`.

Le workflow manuel `release-pair` vérifie une paire exacte de commits (`cortex_sha` et `companion_sha`). Il ne certifie pas un installeur.

### Empaquetage

L'installeur de Cortex utilise cette charge utile autonome :

```powershell
dotnet publish src/CortexCompanion/CortexCompanion.csproj `
  -c Release `
  --no-restore `
  -p:PublishProfile=win-x64 `
  -o artifacts/publish/win-x64
```

- `CortexCompanion.exe --version` écrit la version de build sur la sortie standard redirigée et sort avec `0`.
- `CortexCompanion.exe --uninstall-cleanup` supprime seulement la tâche planifiée de Companion. Il sort avec `0` et `cleanup=deleted`, `cleanup=absent` ou `cleanup=foreign-preserved`, et avec `1` et `cleanup=failed`.
- La charge utile contient les avis de licence. La publication échoue s'il en manque un.

Sous licence Apache 2.0.
