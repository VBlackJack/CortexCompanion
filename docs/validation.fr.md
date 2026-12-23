# Guide de validation de Companion

Français | [English](validation.md)

[Retour au README](../README.fr.md)

## Contrôles automatiques

```powershell
dotnet restore CortexCompanion.sln --locked-mode
dotnet build CortexCompanion.sln -c Release --no-restore -warnaserror
dotnet test CortexCompanion.sln -c Release --no-build --no-restore
dotnet build tests/CortexCompanion.LockProbe/CortexCompanion.LockProbe.csproj --no-restore
Get-ChildItem tests/interop/*_proof.py | ForEach-Object { python $_.FullName }
```

Les preuves d'interopérabilité attendent un clone de Cortex avec ses dépendances dans `../Cortex` (ou `CORTEX_CHECKOUT`).
Le workflow `release-pair` les exécute sur deux commits exacts. Il ne certifie pas les octets d'un installeur.

## Test d'ensemble de la fenêtre

```powershell
$env:CORTEX_VISUAL_ARTIFACTS = Join-Path $PWD 'local/visual-validation'
dotnet test CortexCompanion.sln -c Release --no-restore --filter FullyQualifiedName~MainWindowSmokeTests
```

Il ouvre la vraie fenêtre avec une configuration temporaire et un contenu inventé.
Il exerce le bouton principal de l'accueil, la recherche et ses filtres, Mes sources et ses fenêtres, les réglages, l'historique, la planification et le bandeau d'échec.
Il enregistre des images à 100, 150 et 200 %. Ce sont des rendus, pas un changement d'échelle de Windows.

## Scénarios manuels

### Première utilisation et accueil

| Scénario | Résultat attendu |
|---|---|
| Démarrer sans dossier de documents | Le bandeau propose **Choisir mon dossier** ; sous **Premiers pas**, **1. Choisir votre dossier de documents** et **2. Préparer vos documents pour la recherche** sont à faire |
| Enregistrer un dossier qui contient un fichier Markdown ou PDF, puis choisir **Mettre à jour mes documents** | Le bandeau finit sur **Vos documents sont à jour** et les premiers pas disparaissent |
| Choisir **Actualiser** | **Vérification en cours...** s'affiche pendant le contrôle |
| Faire échouer un contrôle | L'accueil garde le dernier rapport et dit quand a eu lieu la dernière vérification réussie |
| Laisser la mise à jour automatique s'exécuter, fenêtre ouverte | L'accueil la suit tout seul |
| Une planification à enregistrer de nouveau | **À regarder** affiche **La mise à jour automatique doit être enregistrée de nouveau** avec **Ouvrir Planification** |
| Ouvrir **Versions et mises à jour**, choisir **Vérifier les mises à jour** hors ligne, puis en ligne | L'échec est dit ; la réussite affiche la version stable ; **Ouvrir le téléchargement officiel** ouvre le navigateur sans rien installer |
| Faire échouer une mise à jour après une réussite | L'accueil montre l'échec, pas l'ancienne réussite |
| Démarrer sans Cortex | Companion s'ouvre sur **Réglages**, avec **Connexion à Cortex** ouverte ; sur **Accueil**, le bandeau propose **Ouvrir les réglages**, qui mène au champ **Chemin de cortex.exe** |

### Recherche

| Scénario | Résultat attendu |
|---|---|
| Chercher, puis modifier la question | Les résultats restent et une ligne dit à quelle question ils répondent |
| Choisir un résultat, puis **Copier l'extrait et sa référence** | Une confirmation s'affiche ; le presse-papiers contient l'extrait, le titre et la source |
| Ouvrir **Filtres** | **Notes (.md)** et **Fichiers PDF et pages Confluence** ; méthodes **Automatique**, **Par le sens**, **Par le sens et les mots**, **La plus précise, plus lente** ; une liste de sections seulement si des sections choisies sont indexées |
| Ne rien trouver | Seules les offres utiles : **Effacer les filtres**, d'autres mots, ou **Mettre à jour mes documents** |
| Choisir **Arrêter** ou appuyer sur `Échap` pendant une recherche | La recherche s'arrête |
| Avec **Un seul Cortex partagé (recommandé)** et le service arrêté, ouvrir **Recherche** | Le service démarre en arrière-plan dès que la page s'affiche ; il s'arrête ensuite tout seul |
| Avec **Un Cortex par outil d'IA**, chercher deux fois | Le service démarre après la première réponse ; la suivante est plus rapide |
| Obtenir aucun résultat, un classement moins bon, un délai dépassé, un échec | Chacun a sa phrase ; un échec n'affiche aucun ancien résultat |
| Choisir un résultat dont le fichier a disparu ou dont la cible est refusée | Une phrase dit pourquoi il ne s'ouvre pas |
| Glisser la séparation entre résultats et aperçu, puis la déplacer au clavier | Les deux restent utilisables |

### Mes sources

| Scénario | Résultat attendu |
|---|---|
| Ouvrir sans dossier de documents | **Choisir mon dossier** vient en premier |
| Choisir **Ajouter des pages Confluence**, coller un mauvais lien, puis choisir **Voir les documents à ajouter** | L'erreur s'affiche sous **Lien Confluence** |
| Coller le lien d'une page ou d'un espace | **Voir les documents à ajouter** ne demande l'accès que s'il manque ou est refusé ; le lien reste |
| Choisir un périmètre et **Enregistrer pour plus tard** | Rien n'est téléchargé |
| Choisir un périmètre et **Enregistrer et mettre à jour** | Téléchargement d'abord, puis les documents ; un téléchargement raté n'est pas annoncé comme réussi |
| Coller une page qu'une source couvre déjà | La fenêtre de périmètre le dit, puis propose **Élargir la source** et **Remplacer la sélection** avec les documents ajoutés et retirés |
| Choisir **Modifier**, puis annuler | Rien n'est écrit |
| Pendant le chargement d'une arborescence, annuler ou appuyer sur `Échap` | La lecture s'arrête et vos choix restent |
| Retirer une source, puis **Annuler le dernier retrait** après un autre changement | La restauration est refusée |
| Faire échouer la lecture des sources | La dernière liste reste, avec **Réessayer** |
| Coller un lien sans clé d'espace, puis choisir **Voir les documents à ajouter** | Companion demande la **Clé de l'espace** |
| Annuler après **Voir les documents à ajouter** | Aucune source n'est ajoutée et le lien reste |
| **Charger les pages de cet espace**, puis chercher une page | Ses parents restent visibles et les pages cochées le restent |
| Changer une sélection | La confirmation montre les pages avant et après, et les documents réellement ajoutés ou retirés |
| Enregistrer un lien ajouté invalide, puis réessayer | Périmètre, pages et lien sont restaurés ; une configuration modifiée entre-temps ne restaure rien |
| Retirer une page qu'une autre sélection couvre | La confirmation dit qu'elle reste, ou que ce n'est pas vérifiable |
| Coller une page d'une source qui suit l'espace entier | Seul **Remplacer la sélection** peut être choisi |
| Retirer la dernière source, puis mettre à jour | Les originaux restent dans Confluence et la recherche suit |
| Choisir **Reconnecter Confluence** après un échec | Une date valide est exigée ; l'action échouée reprend sans deuxième source |
| Choisir **Ouvrir dans Confluence** avec des titres longs | Le navigateur ouvre la page ; les titres passent à la ligne |

### Synchronisation et fermeture

| Scénario | Résultat attendu |
|---|---|
| Mettre à jour sans Confluence | Pas d'étape de téléchargement |
| Mettre à jour avec Confluence | **Télécharger depuis Confluence**, puis **Ajouter les documents à la recherche** |
| Faire échouer le téléchargement | Les documents sont quand même mis à jour et la phrase du téléchargement reste |
| Choisir **Arrêter** sous l'étape en cours | Une question est posée ; **Laisser continuer** ne change rien ; une étape arrêtée affiche **Arrêté** |
| Ouvrir **Lancer une seule étape** | Seulement avec Confluence : **Télécharger depuis Confluence seulement** et **Ajouter les documents à la recherche seulement** |
| Fermer la fenêtre pendant un téléchargement dont l'étape des documents n'a pas commencé | **Une opération est en cours** demande **Rester** ou **Fermer** |
| Fermer la fenêtre pendant la dernière étape | Pas de question ; l'étape continue |
| Pendant une mise à jour, regarder **Accueil** | **Voir l'avancement** remplace **Mettre à jour mes documents** : une deuxième mise à jour ne peut pas y être lancée |
| Lancer `cortex sync` dans un terminal quand des documents attendent une mise à jour, puis choisir **Actualiser** sur **Accueil** | Le bandeau dit **Un autre programme s'en charge.** et propose **Voir l'avancement** |
| Laisser la mise à jour automatique s'exécuter, puis regarder **Accueil** et **Synchronisation** | Les deux disent **Vos documents sont en cours de mise à jour** ; aucun ne demande de mise à jour |
| Avec Confluence configuré, lancer `cortex sync` dans un terminal, puis aussitôt une étape sous **Lancer une seule étape** | L'étape ne démarre pas ; la page dit qu'une autre mise à jour est en cours, ou **Cette étape n'a pas démarré : une autre mise à jour était en cours. Réessayez dans quelques minutes.** quand plus aucune ne tourne |

### Historique

| Scénario | Résultat attendu |
|---|---|
| Consulter des mises à jour réussies, partielles, en échec, arrêtées et inachevées | Chacune garde son résultat ; une preuve absente n'est jamais une réussite |
| Ouvrir **Ce qui s'est passé** | Les fichiers et les raisons en toutes lettres ; une longue liste finit par le nombre des autres |
| Regarder le résultat le plus récent | Un bouton au plus, comme **Réessayer** ou **Reconnecter** ; les résultats plus anciens n'en proposent pas, sauf le téléchargement de la même mise à jour quand il a échoué |
| Faire échouer le téléchargement pendant que les documents sont mis à jour, puis ouvrir **Historique** | Le téléchargement en échec a son bouton : **Réessayer**, **Reconnecter** pour un jeton refusé, ou **Ouvrir Mes sources** pour une source refusée |
| Choisir **Copier les détails techniques** | **Détails techniques copiés.** s'affiche à côté du bouton |
| Lire un enregistrement abîmé | Les autres restent lisibles |

### Planification

| Scénario | Résultat attendu |
|---|---|
| Choisir **Fréquence** et une heure, puis **Activer la mise à jour automatique** | **La mise à jour automatique est activée** avec la prochaine exécution |
| Changer la planification, puis **Enregistrer la planification** | La nouvelle heure est utilisée |
| L'exécuter avec le dossier de documents absent, ou vidé après une mise à jour qui avait trouvé des documents | L'exécution n'est pas une réussite |
| L'exécuter avec un téléchargement en échec | Les documents sont quand même mis à jour et la raison du téléchargement est gardée |
| Dans un terminal, donner à `CORTEX_KB_PATH` un autre dossier, puis lancer Companion depuis ce terminal | **Planification** nomme la variable, ne peut pas être enregistrée, et dit de fermer Companion puis de l'ouvrir depuis le menu Démarrer |
| Redémarrer Windows pendant la mise à jour automatique, puis ouvrir Companion | **Accueil** dit **La dernière mise à jour a été interrompue**, dans le bandeau ou sous **À regarder**, avec **Mettre à jour mes documents**. Sous une autre raison de mettre à jour, le bandeau ajoute **Le dernier essai a été interrompu.** |
| Choisir **Désactiver la mise à jour automatique** sans Cortex | Une question est d'abord posée, puis elle est désactivée |

### Réglages

| Scénario | Résultat attendu |
|---|---|
| Modifier le dossier de documents | **Enregistrer le dossier** et **Annuler** apparaissent ; `Ctrl+S` fonctionne depuis ce champ |
| Choisir **Connecter mes outils d'IA** | Les outils à redémarrer sont nommés ; un outil refusé est nommé et **Diagnostic** dit pourquoi |
| Un outil d'IA ne répond pas à temps | Sa connexion n'est pas proposée ; **Vérifier de nouveau** l'est |
| Choisir **Arrêter le service partagé** | Une question est d'abord posée et dit ce qui est en cours, ou que c'est inconnu |
| Changer le thème ou la langue, puis **Enregistrer apparence et langue** | La langue s'applique au prochain démarrage |
| Importer un fichier d'équipe qui change le serveur Confluence | La confirmation liste les anciennes et nouvelles valeurs |
| Seulement quand Cortex cherche dans des sections choisies (sinon **Réglages** n'affiche pas **Sections**) : monter une section ailleurs et confirmer, renommer ce dossier, actualiser | La section est signalée introuvable, aussi sur l'accueil ; **Monter ailleurs** répare ; **Utiliser l'emplacement par défaut** la ramène ; chaque bouton pose d'abord une question |

## Ce qui reste à vérifier à la main

La suite automatique ne prouve pas ceci :

- tout le parcours clavier, jusqu'à l'ouverture d'une source ;
- ce que le Narrateur annonce pour une recherche vide, dégradée ou en échec ;
- le déplacement de la fenêtre entre des écrans à 100, 150 et 200 % ;
- le redimensionnement avec des titres, extraits et messages longs ;
- un compte Confluence réel.
