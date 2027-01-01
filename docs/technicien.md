# MAUS pour un technicien

Pour dépanner le PC d'un client avec MAUS, dans l'ordre où vous en avez besoin. Le reste est dans le [README](../README.md).

MAUS est en version bêta et fourni sans garantie : assurez-vous d'abord que les données du client sont sauvegardées.

## Avant de commencer

Il faut Windows 11 et un processeur x64. .NET est inclus. MAUS s'installe à partir de la 23H2. Sur un vrai PC, il n'a été essayé qu'en 26H2, et jamais avec un processeur ARM.

1. **Mettez l'installateur sur votre clé USB** : `MAUS-<version>-installation.exe`, pris sur la page des [Releases](https://github.com/TERMINATORmdel101/MAUS/releases/latest).
2. **Vérifiez son empreinte.** Dans PowerShell, depuis le dossier du fichier : `Get-FileHash .\MAUS-<version>-installation.exe`. Elle doit être celle écrite dans `MAUS-<version>-installation.exe.sha256`, sur la même page.
3. **Installez MAUS sur le PC** ; ne lancez pas une copie de MAUS gardée sur la clé. Installé, il est dans Program Files, que seul un administrateur peut modifier. Une copie sur une clé peut être modifiée par d'autres programmes : MAUS vous prévient alors, et vous demande votre accord avant de demander les droits administrateur. Depuis la clé, il refuse aussi de programmer l'audit de la semaine : la clé retirée, l'audit ne se ferait plus.

À savoir :

- **« Éditeur inconnu »** : c'est attendu, l'installateur n'a pas encore de signature. Si Windows le bloque sans proposer « Exécuter quand même », prenez la version du Microsoft Store. Ne coupez pas une protection de Windows pour installer MAUS.
- **Installer sans fenêtre ni question** : fermez MAUS s'il est ouvert, puis lancez `.\MAUS-<version>-installation.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART`. Il faut quand même les droits administrateur. MAUS ne s'ouvre pas à la fin.
- **winget et le Microsoft Store** : une nouvelle version paraît d'abord sur GitHub, puis à ces deux endroits, après leur validation. Vous pouvez donc y trouver encore la version d'avant. `winget install TERMINATORmdel101.MAUS` prend le fichier de GitHub, sans signature ; `winget install 9NXNPZX2LFQF --source msstore` prend la version signée du Store, dont il faut accepter les conditions.

## Chez le client

1. **D'abord sans droits** : ouvrez MAUS depuis la session du client, sans « Exécuter en tant qu'administrateur », et cliquez sur « Tester mon PC ». Environ une minute, sans changer aucun réglage. Certains contrôles restent gris.
2. **Puis avec les droits** : « Plus d'outils » fait apparaître le menu de gauche et, en haut de la fenêtre, « Toutes les fonctionnalités ». Cliquez dessus, acceptez la demande de Windows, puis cliquez sur « Refaire le test ». Les droits se referment après 15 minutes sans utilisation, ou avec « Refermer les droits ».
3. **Mode technicien** : « Paramètres » (la roue dentée), onglet « Comportement », « Afficher partout les détails techniques ». Les détails sont alors dépliés : identifiant du constat, valeur lue et attendue, clé écrite, message d'origine de Windows. S'y ajoutent l'accueil complet (le test s'y appelle « Lancer l'audit » ou « Relancer l'audit »), les actions avancées du pilote graphique et, dans l'Atelier, tous les capteurs et d'autres tests.
4. **Fiche du PC** : Atelier > Mon PC > Fiche du PC. « Copier la fiche » la copie en texte ; le nom d'utilisateur, le nom du PC et les e-mails y sont masqués.
5. **La mémoire** : Atelier > Mon PC > Mémoire, « Lire la mémoire » (il faut les droits et le pilote facultatif PawnIO) : timings et horloges appliqués, et pour chaque barrette DDR5 qui les donne, sa température, ses tensions réglées et le type de ses puces. Plus bas, « Toutes les puces connues » dit ce que vaut une puce DDR3, DDR4 ou DDR5 d'après des essais publiés. C'est un repère : deux barrettes de même puce peuvent monter différemment.
6. **Régler la carte graphique** : sur la fiche de la carte (Atelier > Mon PC > Fiche du PC), « Régler cette carte avec MSI Afterburner ». Le guide se lit après avoir coché « J'ai lu et j'accepte », et la case est redemandée à chaque fois. MAUS explique, il ne règle rien. La partie « Aller plus loin, à vos risques » dit ce que sont le BIOS de la carte et MorePowerTool, et pourquoi MAUS les déconseille : une carte peut être détruite, et la garantie perdue. Chez un client, n'y touchez pas.
7. **Le PC a planté ?** Page Suivi, « Mon PC a planté », « Lire les 30 derniers jours » : écrans bleus, arrêts non expliqués, mises à jour et pilotes sur une seule liste. « Copier pour un réparateur » la copie. Deux événements qui se suivent ne prouvent pas que l'un cause l'autre.

Si Windows donne les droits sous un autre compte (mot de passe d'un autre administrateur, par exemple), MAUS voit le profil de cet autre compte, pas celui du client. Les réglages de profil à corriger (effets visuels, confidentialité, Game Bar, programmes lancés à l'ouverture de session) sont alors marqués « Indéterminé » et ne sont pas proposés : réglez-les dans les Paramètres de Windows. Les autres corrections restent possibles.

### Les tests (Atelier > Tests)

| Test | Où | Durée |
|---|---|---|
| « Tout tester » | En haut de la page | 1 minute pour le processeur, puis mémoire vive, mémoire vidéo et disque, sans durée annoncée |
| « Processeur : stabilité et performance » | Processeur | « Rapide » : 1 minute ; « Normal » : 5 ; « Long » : 15, puis 5 cœur par cœur |
| « Mémoire vive : recherche d'erreurs » | Mémoire | Un seul passage, sans durée annoncée ; en mode technicien, aussi 1, 4 ou 8 heures |
| « Refroidissement » | Processeur | 7 minutes 30 au plus ; il faut que MAUS lise la température du processeur |
| « Latence des pilotes (craquements audio, micro-saccades) » | Processeur | De 10 secondes à 1 minute, avec les droits administrateur |
| « Connexion : latence et stabilité » | Réseau | Une quinzaine de secondes |
| « Batterie : autonomie réelle » | Écran et périphériques | 10 minutes, chargeur débranché |
| « Clé USB : vraie capacité » | Disque | Peut durer longtemps ; prenez une clé vide ou sauvegardée |
| « Charge combinée » (mode technicien) | Carte graphique | 5 minutes |
| « Processeur : test cœur par cœur (Curve Optimizer, undervolt) » (mode technicien) | Processeur | De 5 minutes à 4 heures |
| « Benchmark » | Menu de gauche | Une douzaine de minutes en plein écran ; Échap arrête tout |

- Fermez les jeux et les programmes lourds avant un test, sauf pour la latence des pilotes.
- **Chaleur** : MAUS n'arrête un test au seuil de danger que s'il lit la température et connaît sa limite. Carte graphique : NVIDIA seulement. Processeur : il faut les droits et PawnIO, un pilote à part, que MAUS n'installe que si vous le demandez ; sinon, MAUS le dit avant un test du processeur.
- **Mémoire vive** : une erreur est un signal fort, l'absence d'erreur n'est pas une preuve absolue.
- **Portable** : pour un test d'une heure ou plus, laissez le chargeur branché et l'écran ouvert ; sinon, le PC peut se mettre en veille, ce qui arrêterait le test. Un score du processeur fait sur batterie ne se compare pas à un score fait sur secteur.

## Avant et après

1. **Corrigez** depuis la page Corrections, ou depuis l'accueil simple : « Réparer » ou « Optimiser » (après un test avec les droits, le bouton donne le nombre : « Faire 2 réparations »). Rien n'est appliqué avant votre accord. MAUS essaie d'abord de créer un point de restauration (décochable dans la page Corrections) et vous prévient s'il n'y arrive pas. À la fin, il refait le test.
2. **« Réparer les fichiers de Windows »** (page Corrections, « Autres outils et réglages ») prend 10 à 30 minutes. Gardez le PC branché et ne quittez pas MAUS avant la fin, puis cliquez sur « Redémarrer le PC » dans MAUS. Depuis le menu de Windows, choisissez « Redémarrer », et non « Arrêter » : avec le démarrage rapide, ce n'est pas la même chose.
3. **Après un redémarrage**, refaites un test avec les droits le même jour : le rapport ne reprend que les corrections du jour.
4. **Enregistrez le rapport** : page Corrections, « Autres outils et réglages », « Enregistrer le rapport (HTML) ». Ce bouton est aussi sur l'accueil simple, à la fin d'une réparation. Sur l'accueil complet, c'est « Un rapport à garder ».

Le rapport est une page web en un seul fichier, lisible sans connexion. MAUS propose le dossier « Documents » la première fois, puis le dernier dossier choisi, votre clé par exemple. En bas de la même fenêtre, « Données JSON » et « Tableau CSV » donnent les constats, sans le score ni les corrections.

- **Dedans** : la date, la version de Windows, le processeur, la carte graphique, la mémoire, le score (et celui d'avant, si les deux se comparent), les corrections du jour avec la valeur avant et après, comment les annuler, la réparation de Windows faite ce jour-là, tous les constats.
- **Relisez-le avant de l'envoyer** : MAUS masque le nom d'utilisateur, le nom du PC, et les e-mails, adresses MAC et numéros de série qu'il reconnaît. Un nom complet, un nom donné à un appareil ou à un partage réseau, ou une adresse IP peuvent rester.
- **Deux autres pages à garder** : « Enregistrer le contrôle technique » (Atelier > Tests), après un test et « Tout tester », réunit leurs résultats et les corrections du jour. « Le dossier du PC » (page Suivi) s'imprime pour une revente, une réparation ou une garantie.
- **Vous revenez un autre jour ?** « Qu'est-ce qui a changé ? » (page Suivi) compare deux audits gardés sur le PC. Un audit sans droits n'est pas gardé.

## Avant de partir

- **Montrez au client comment annuler** : sur l'accueil, « Voir l'Historique » (ou « Plus d'outils », page Historique), « Voir mes corrections », puis « Tout annuler » ou « Tout annuler d'aujourd'hui ». Si un bouton n'est pas affiché, passez au suivant. Pour une seule : « Corrections de cette séance », puis « Annuler cette correction ». MAUS remet les valeurs d'origine, sauf mention contraire ; une valeur changée depuis est laissée telle quelle.
- **Corriger et annuler demandent un compte administrateur**, ou le mot de passe d'un administrateur. Sans droits, le client peut refaire un test partiel, voir son matériel et les mesures en direct. Un réglage de profil ne s'annule que depuis le compte où il a été corrigé.
- **Éteignez le mode technicien** : sinon, il reste allumé aux prochaines ouvertures.

Vous retirez MAUS du PC ?

- **La désinstallation ne remet aucun réglage** : les corrections restent. Pour retrouver les valeurs d'origine, annulez d'abord, désinstallez ensuite.
- **Deux dossiers restent** : `%ProgramData%\MAUS`, avec le journal des corrections, sans lequel MAUS ne peut plus rien annuler, et `%LOCALAPPDATA%\MAUS`, que vous pouvez supprimer.
- **PawnIO reste aussi**, s'il a été installé. Pour l'enlever : « Retirer PawnIO » (Atelier > En direct > Capteurs) ou la liste des applications de Windows. Gardez-le si un autre logiciel s'en sert.
- **Version du Microsoft Store** : si « Audit automatique chaque semaine » est activé, choisissez d'abord « Désactivé » (« Paramètres », onglet « Comportement », avec les droits). La désinstallation ne le retire pas.

## Ce que MAUS ne fait pas

- Toucher au BIOS, aux comptes, aux mots de passe ou aux règles du pare-feu.
- Régler XMP, EXPO ou un overclocking : il explique, il ne le fait pas à votre place.
- Couper une protection importante (antivirus, pare-feu, mises à jour, protections du processeur), ou suspendre BitLocker.
- Nettoyer le registre, « libérer » la mémoire, ou supprimer des fichiers pour faire de la place.
- Désigner le pilote responsable d'un écran bleu, ou corriger un PC géré par une organisation.
- Envoyer quoi que ce soit à ses auteurs.
- Promettre un gain : dans les jeux, celui des réglages de Windows est faible, souvent impossible à mesurer.

**Pas encore essayé sur un vrai PC**, entre autres : un portable, un compte standard, un PC géré, un processeur ARM, une carte graphique AMD dédiée ou Intel, les compteurs de santé d'un disque dur ou d'un SSD SATA, le bouton « Réparer » de l'accueil, plusieurs corrections à la fois, « Réparer les fichiers de Windows », une action sur le pilote graphique, PawnIO installé ou retiré sans droits, l'annulation après avoir réinstallé MAUS. Le détail est dans le [README](../README.md) et le [journal des versions](../CHANGELOG.md).
