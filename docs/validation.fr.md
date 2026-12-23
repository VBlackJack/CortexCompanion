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
| Enregistrer un dossier, puis choisir **Mettre à jour mes documents** | Le bandeau finit sur **Vos documents sont à jour** et les premiers pas disparaissent |
| Choisir **Actualiser** | **Vérification en cours...** s'affiche pendant le contrôle |
| Faire échouer un contrôle | L'accueil garde le dernier rapport et dit quand a eu lieu la dernière vérification réussie |
| Laisser la mise à jour automatique s'exécuter, fenêtre ouverte | L'accueil la suit tout seul |
| Une planification à enregistrer de nouveau | **À regarder** affiche **La mise à jour automatique doit être enregistrée de nouveau** avec **Ouvrir Planification** |
| Ouvrir **Versions et mises à jour**, choisir **Vérifier les mises à jour** hors ligne, puis en ligne | L'échec est dit ; la réussite affiche la version stable ; **Ouvrir le téléchargement officiel** ouvre le navigateur sans rien installer |
| Faire échouer une mise à jour après une réussite | L'accueil montre l'échec, pas l'ancienne réussite |
| Démarrer sans Cortex | Le bandeau propose **Ouvrir les réglages**, qui mène au champ **Chemin de cortex.exe** |

### Recherche

| Scénario | Résultat attendu |
|---|---|
| Chercher, puis modifier la question | Les résultats restent et une ligne dit à quelle question ils répondent |
| Choisir un résultat, puis **Copier l'extrait et sa référence** | Une confirmation s'affiche ; le presse-papiers contient l'extrait, le titre et la source |
| Ouvrir **Filtres** | **Notes (.md)** et **Fichiers PDF et pages Confluence** ; méthodes **Automatique**, **Par le sens**, **Par le sens et les mots**, **La plus précise, plus lente** ; une liste de sections seulement si des sections choisies sont indexées |
| Ne rien trouver | Seules les offres utiles : **Effacer les filtres**, d'autres mots, ou **Mettre à jour mes documents** |
| Choisir **Arrêter** ou appuyer sur `Échap` pendant une recherche | La recherche s'arrête |
| Chercher deux fois, service partagé arrêté | Le service démarre après la première réponse ; la suivante est plus rapide ; il s'arrête ensuite tout seul |
| Obtenir aucun résultat, un classement moins bon, un délai dépassé, un échec | Chacun a sa phrase ; un échec n'affiche aucun ancien résultat |
| Choisir un résultat dont le fichier a disparu ou dont la cible est refusée | Une phrase dit pourquoi il ne s'ouvre pas |
| Glisser la séparation entre résultats et aperçu, puis la déplacer au clavier | Les deux restent utilisables |

### Mes sources

| Scénario | Résultat attendu |
|---|---|
| Ouvrir sans dossier de documents | **Choisir mon dossier** vient en premier |
| Choisir **Ajouter des pages Confluence** et coller un mauvais lien | L'erreur s'affiche sous **Lien Confluence** |
| Coller le lien d'une page ou d'un espace | **Voir les documents à ajouter** ne demande l'accès que s'il manque ou est refusé ; le lien reste |
| Choisir un périmètre et **Enregistrer pour plus tard** | Rien n'est téléchargé |
| Choisir un périmètre et **Enregistrer et mettre à jour** | Téléchargement d'abord, puis les documents ; un téléchargement raté n'est pas annoncé comme réussi |
| Coller une page qu'une source couvre déjà | La fenêtre de périmètre le dit, puis propose **Élargir la source** et **Remplacer la sélection** avec les documents ajoutés et retirés |
| Choisir **Modifier**, puis annuler | Rien n'est écrit |
| Pendant le chargement d'une arborescence, annuler ou appuyer sur `Échap` | La lecture s'arrête et vos choix restent |
| Retirer une source, puis **Annuler le dernier retrait** après un autre changement | La restauration est refusée |
| Faire échouer la lecture des sources | La dernière liste reste, avec **Réessayer** |
| Coller un lien sans clé d'espace | Companion demande la **Clé de l'espace** |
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
| Choisir **Arrêter** sous l'étape en cours | Une question est posée ; **Laisser continuer** ne change rien ; une étape arrêtée affiche **Arrêtée** |
| Ouvrir **Lancer une seule étape** | Seulement avec Confluence : **Télécharger depuis Confluence seulement** et **Ajouter les documents à la recherche seulement** |
| Fermer la fenêtre pendant un téléchargement dont l'étape des documents n'a pas commencé | **Une opération est en cours** demande **Rester** ou **Fermer** |
| Fermer la fenêtre pendant la dernière étape | Pas de question ; l'étape continue |
| Lancer une deuxième mise à jour | Companion dit qu'une autre est en cours |

### Historique

| Scénario | Résultat attendu |
|---|---|
| Consulter des mises à jour réussies, partielles, en échec, arrêtées et inachevées | Chacune garde son résultat ; une preuve absente n'est jamais une réussite |
| Ouvrir **Ce qui s'est passé** | Les fichiers et les raisons en toutes lettres ; une longue liste finit par le nombre des autres |
| Regarder le résultat le plus récent | Au plus un bouton, comme **Réessayer** ou **Reconnecter** ; les plus anciens n'en ont pas, sauf **Reconnecter** sous une mise à jour des documents dont le téléchargement a été refusé |
| Choisir **Copier les détails techniques** | **Détails techniques copiés.** s'affiche à côté du bouton |
| Lire un enregistrement abîmé | Les autres restent lisibles |

### Planification

| Scénario | Résultat attendu |
|---|---|
| Choisir **Fréquence** et une heure, puis **Activer la mise à jour automatique** | **La mise à jour automatique est activée** avec la prochaine exécution |
| Changer la planification, puis **Enregistrer la planification** | La nouvelle heure est utilisée |
| L'exécuter avec le dossier de documents absent ou vide | L'exécution n'est pas une réussite |
| L'exécuter avec un téléchargement en échec | Les documents sont quand même mis à jour et la raison du téléchargement est gardée |
| Définir une variable Windows différente de la valeur enregistrée | Companion refuse et dit de le fermer puis de l'ouvrir depuis le menu Démarrer |
| Choisir **Désactiver la mise à jour automatique** sans Cortex | La désactivation reste possible |

### Réglages

| Scénario | Résultat attendu |
|---|---|
| Modifier le dossier de documents | **Enregistrer le dossier** et **Annuler** apparaissent ; `Ctrl+S` fonctionne depuis ce champ |
| Choisir **Connecter mes outils d'IA** | Les outils à redémarrer sont nommés ; un outil refusé est nommé et **Diagnostic** dit pourquoi |
| Un outil d'IA ne répond pas à temps | Sa connexion n'est pas proposée ; **Vérifier de nouveau** l'est |
| Choisir **Arrêter le service partagé** | Une question est d'abord posée et dit ce qui est en cours, ou que c'est inconnu |
| Changer le thème ou la langue, puis **Enregistrer apparence et langue** | La langue s'applique au prochain démarrage |
| Importer un fichier d'équipe qui change le serveur Confluence | La confirmation liste les anciennes et nouvelles valeurs |
| Monter une section ailleurs, renommer ce dossier, actualiser | La section est signalée introuvable, aussi sur l'accueil ; **Monter ailleurs** répare ; **Utiliser l'emplacement par défaut** la ramène |

## Ce qui reste à vérifier à la main

La suite automatique ne prouve pas ceci :

- tout le parcours clavier, jusqu'à l'ouverture d'une source ;
- ce que le Narrateur annonce pour une recherche vide, dégradée ou en échec ;
- le déplacement de la fenêtre entre des écrans à 100, 150 et 200 % ;
- le redimensionnement avec des titres, extraits et messages longs ;
- un compte Confluence réel.
