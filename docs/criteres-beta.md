# Ce que la 1.0.0 bêta doit réussir avant de sortir

Ce fichier sert à décider quand publier cette version : douze critères, et quinze essais à faire sur un vrai Windows. Faites un essai à la fois, puis changez la dernière colonne de sa ligne, avec la date et la version de MAUS. Chaque ligne d'essai finit par « marche », « refusé avec un message clair », « défaut » ou « jamais essayé ».

## Les douze critères

La 1.0.0 sort quand chaque ligne est tenue, ou marquée « non tenu » dans les notes de version, avec la raison.
Les lignes 1, 2, 5 et 7 ne peuvent pas être « non tenues ».
L'état passe de « à faire » à « tenu » ou « non tenu ».

- **Version candidate** : celle qui sortira si rien ne la bloque.
- **En simulation** : un essai automatique du dépôt, où les réglages de Windows et le matériel sont imités. Il aide, mais ne remplace pas un essai en vrai.

| N° | Ce qui doit être vrai | État |
|---|---|---|
| 1 | **Le chemin complet marche en vrai** : tester, réparer, redémarrer, annuler. Une fois avec l'installateur, une fois avec la version du Microsoft Store. À la fin, les réglages ont retrouvé leur valeur du départ (essais 1 et 2). | à faire |
| 2 | **Quand une réparation ne peut pas aller au bout, une phrase claire le dit** : autorisation refusée, point de restauration impossible, MAUS fermé ou PC éteint au milieu (essais 3, 9, 10 et 11). | en simulation : prouvé par [SimpleRepairTests.cs](../tests/Maus.App.Tests/SimpleRepairTests.cs) (autorisation refusée) et [MainViewModelTests.cs](../tests/Maus.App.Tests/MainViewModelTests.cs) (point de restauration, fermeture, correction interrompue) ; en vrai : à faire |
| 3 | **Les autres comptes de Windows** : MAUS est essayé avec un compte standard, sans droits administrateur. La « Protection de l'administrateur » de Windows 11 est essayée aussi, ou reste « jamais essayé » (essais 5 et 15). | à faire |
| 4 | **Trois proches essaient MAUS, seuls**, avec trois demandes : « teste ton PC », « ton PC est lent, trouve pourquoi », « remets ce que tu as changé hier ». Chaque demande est réussie par deux d'entre eux au moins. | à faire |
| 5 | **Aucune erreur grave connue** : pas de « Conforme » affiché à tort, pas de réglage perdu (essais 7 et 12). Les autres défauts connus sont publiés, en une courte liste, en bas de cette page. | à faire |
| 6 | **Sur un Windows neuf, aucune affaire de goût n'est cochée d'avance** : animations, ombres, transparence, Widgets… (essai 8). | en simulation : prouvé par [ChoicesTests.cs](../tests/Maus.Core.Tests/Fixes/ChoicesTests.cs) ; en vrai : à faire |
| 7 | **Une correction faite avec la 0.8.8 s'annule avec la 1.0.0** (essai 4). | en simulation : prouvé par [JournalStoreTests.cs](../tests/Maus.Core.Tests/Fixes/JournalStoreTests.cs), avec un journal (le fichier des valeurs d'origine) de la 0.8.8.1 ; en vrai : à faire |
| 8 | **GitHub installe, ouvre et désinstalle le fichier à publier**, sur une machine neuve. Chaque contrôle de la fabrication a été mis en échec exprès, une fois, pour vérifier qu'il prévient. | à faire ; l'essai est écrit ([essai-installation.ps1](../tools/essai-installation.ps1)), mais il n'ouvre que l'écran de bienvenue, sur Windows Server et non sur Windows 11 |
| 9 | **Le projet peut être repris** : trois petites tâches sont faites par une IA moins puissante, seule, puis relues sans défaut grave. | à faire |
| 10 | **Benchmark** : une scène notée a sa référence (sa mesure sur le PC qui sert de repère), et ne change plus. La page donne, en chiffre, l'écart normal entre deux mesures. Une scène sans référence reste une démonstration, sans score, et MAUS le dit. | références et démonstrations : prouvé par [BenchmarkSuiteTests.cs](../tests/Maus.Core.Tests/Workshop/BenchmarkSuiteTests.cs) ; écart en chiffre (la page dit « quelques pour cent ») et scènes qui ne changent plus : à faire |
| 11 | **On peut écrire à l'auteur sans compte GitHub.** | bouton « Par e-mail, sans compte », qui ouvre le site d'aide : prouvé par [SmallViewModelsTests.cs](../tests/Maus.App.Tests/SmallViewModelsTests.cs) ; un message vraiment reçu : à faire |
| 12 | **La version candidate passe quatorze jours sans nouveau défaut de la ligne 5.** Elle part ensuite, la même semaine, sur GitHub, winget (l'outil de Windows qui installe des logiciels) et le Microsoft Store. On écrit « envoyée », pas « publiée » : winget et le Store la valident d'abord. | à faire |

## Les quinze essais en vrai

Prenez un PC dont les données sont sauvegardées.
Les corrections de MAUS sont annulables, sauf mention contraire : choisissez-en une marquée « annulable ».
Windows Sandbox est un Windows jetable. Une machine virtuelle est un second PC, dans une fenêtre.

Pour noter le résultat :

- « marche » : vous avez vu tout ce que dit la troisième colonne.
- « refusé avec un message clair » : MAUS n'a pas pu continuer, et une phrase à l'écran dit pourquoi.
- « défaut » : autre chose s'est passé. Ajoutez-le à « Défauts connus », en une phrase.

### Les gestes qui reviennent

Les boutons et les pages portent ici le texte exact de l'écran, en français. Un bouton n'est pas affiché ? Passez au suivant.

- **Tester** : sur l'accueil, « Tester mon PC », ou « Refaire le test » si un résultat est déjà affiché.
- **Réparer** : dans la carte « À réparer », « Réparer ». Acceptez la demande de Windows ; MAUS refait le test, environ une minute. Décochez ce que vous ne voulez pas, puis « Réparer maintenant ».
- **Rien à réparer ?** Faites de même dans la carte « À optimiser » : « Optimiser », puis « Optimiser maintenant ». Notez-le dans le résultat.
- **Autorisation déjà donnée ?** Windows ne redemande rien, et « Réparer » peut devenir « Faire 3 réparations », par exemple.
- **Annuler** : « Plus d'outils », page « Historique », « Voir mes corrections » (acceptez la demande de Windows), puis « Annuler cette séance » et « Oui ».
- **Lire un réglage** : après un test, « Voir tout le détail », puis un mot dans « Chercher un constat ». La ligne « Constaté : » dit ce que MAUS a lu.
- **Se repérer** : « Plus d'outils » montre la barre de gauche, avec toutes les pages : « Accueil », « Constats », « Corrections », « Historique »…
- **« Paramètres » et « À propos de MAUS »** : deux boutons ronds. Leur nom s'affiche quand la souris passe dessus.

### Sur le PC de l'auteur

Commencez par l'essai 4, qui part d'une ancienne version. Finissez par l'essai 2, qui remplace la version installée.

| N° | Essai et étapes | Ce qu'on doit voir | Résultat |
|---|---|---|---|
| 1 | **Le chemin complet, avec l'installateur** (critère 1)<br>1. Testez. Choisissez un point à réparer, et notez sa ligne « Constaté : ».<br>2. Réparez ce point, avec une seule ligne cochée.<br>3. Redémarrez le PC, puis rouvrez MAUS.<br>4. « Voir l'Historique », « Voir mes corrections », « Annuler cette séance », « Oui ».<br>5. Revenez à l'accueil et testez de nouveau. | « C'est fait » et « 1 réparation faite. » (ou « 1 optimisation faite. »). Après le redémarrage, l'accueil rappelle « Dernières corrections », avec la date. À la fin, la correction est dite « annulée », et la ligne « Constaté : » est la même qu'au départ. | jamais essayé |
| 2 | **Le même chemin, avec la version du Microsoft Store** (critère 1)<br>1. Désinstallez la version de l'installateur.<br>2. Installez la version candidate depuis le Microsoft Store.<br>3. Refaites l'essai 1 en entier. | Comme à l'essai 1. | jamais essayé |
| 3 | **Autorisation refusée** (critère 2)<br>1. Fermez MAUS, rouvrez-le et testez.<br>2. « Réparer », puis « Non » à la demande de Windows. | MAUS revient au résultat du test et écrit : « Les droits n'ont pas été ouverts : rien n'a été changé. » | jamais essayé |
| 4 | **Une correction d'une ancienne version** (critère 7)<br>1. Avec la 0.8.8.1 ou la 0.8.9, faites une correction et notez-la.<br>2. Fermez MAUS, puis installez la version candidate par-dessus.<br>3. Annulez cette correction depuis l'Historique.<br>4. Testez. | La correction est dans la liste, puis « annulée ». Le réglage a repris sa valeur d'origine. | jamais essayé |
| 5 | **Un compte Windows standard** (critère 3)<br>1. Ouvrez une session avec un compte sans droits administrateur, puis MAUS.<br>2. Testez.<br>3. « Réparer » : donnez à Windows le mot de passe d'un administrateur.<br>4. S'il reste des lignes, « Réparer maintenant », puis annulez depuis l'Historique.<br>5. Fermez MAUS. | MAUS dit que Windows lui a donné les droits « sous un autre compte administrateur que le vôtre ». Il ne propose pas les réglages de votre profil (confidentialité, par exemple). Les autres corrections se font et s'annulent. | jamais essayé |

### Dans Windows Sandbox

| N° | Essai et étapes | Ce qu'on doit voir | Résultat |
|---|---|---|---|
| 6 | **Installer, mettre à jour, désinstaller**<br>1. Installez la 0.9.0, une fois publiée, puis la version candidate par-dessus.<br>2. Ouvrez MAUS, cochez la case des avertissements, « Continuer ». Ouvrez « À propos de MAUS », puis « Plus d'outils » et « Toutes les fonctionnalités ». Refermez MAUS.<br>3. Désinstallez par Paramètres > Applications > Applications installées. À la dernière question, « Non ».<br>4. Réinstallez, puis, dans PowerShell : `winget uninstall TERMINATORmdel101.MAUS`. Windows Sandbox n'a pas winget : [installez-le d'abord](https://learn.microsoft.com/windows/package-manager/winget/).<br>5. Réinstallez, puis la même commande, avec `--interactive` à la fin. | « À propos de MAUS » donne la version de la candidate. Les trois fois, MAUS disparaît de la liste des applications. Aux étapes 3 et 5, la dernière question propose de supprimer les sauvegardes de pilotes, les journaux de diagnostic et les fichiers temporaires. Elle ne vient que si MAUS a déjà eu les droits administrateur (étape 2). À l'étape 4, elle n'apparaît pas. | jamais essayé |
| 7 | **Pare-feu allumé par un réglage imposé à Windows** (critère 5)<br>1. Coupez le pare-feu du réseau public, puis allumez-le par une stratégie (un réglage imposé à Windows).<br>2. Testez, « Voir tout le détail », et cherchez « pare-feu ».<br>3. Faites l'inverse : une stratégie qui coupe ce pare-feu. Testez de nouveau. | D'abord, « Pare-feu Windows » est « Conforme » : « activé pour tous les réseaux ». Ensuite, la ligne dit « coupé pour : », avec « réseau public (café, hôtel) » et « (réglage imposé à Windows) ». | jamais essayé |

### Dans une machine virtuelle

Faites l'essai 11 juste après le 9, protection du système encore coupée : sans point de restauration à attendre, les corrections commencent dès votre « Oui ».

| N° | Essai et étapes | Ce qu'on doit voir | Résultat |
|---|---|---|---|
| 8 | **Un Windows neuf** (critère 6)<br>1. Installez Windows 11 sans rien régler, puis MAUS.<br>2. Testez, puis ouvrez chaque liste proposée (« Réparer », « Optimiser ») : lisez les lignes, puis « Pas maintenant ».<br>3. « Plus d'outils », page « Corrections » : regardez toutes les cases, et ouvrez le lien « Voir … autres corrections ». Aucune case ? « Toutes les fonctionnalités », puis testez de nouveau. | Aucune case cochée pour les animations, les ombres, la transparence, les Widgets, la Vue des tâches ou les captures de jeu. | jamais essayé |
| 9 | **Point de restauration impossible** (critère 2)<br>1. Coupez la protection du système de Windows : sans elle, pas de point de restauration (un retour en arrière prévu par Windows).<br>2. Réparez. Répondez « Non » à « Protection du système coupée », puis « Non » à « Point de restauration impossible ».<br>3. Recommencez, avec « Non », puis « Oui ».<br>4. Annulez depuis l'Historique. | D'abord : « Aucune correction n'a été appliquée. » Ensuite, la réparation se fait sans point de restauration, et s'annule quand même. | jamais essayé |
| 10 | **MAUS fermé en pleine réparation** (critère 2)<br>1. Réparez, avec plusieurs lignes cochées. « Protection du système coupée » s'affiche ? « Oui ».<br>2. Tant que « Corrections en cours… » est à l'écran, fermez la fenêtre. Lisez la question « Fermer MAUS ? », puis « Oui ».<br>3. Rouvrez MAUS, « Voir l'Historique », « Voir mes corrections ».<br>4. « Annuler cette séance », « Oui ». | La question dit que la correction commencée ira au bout, et que les suivantes ne seront pas faites. L'Historique montre ce qui a été fait, et l'annule. Rien de nouveau dans la liste ? MAUS a été fermé avant la première correction : recommencez, en répondant « Oui » un peu plus tard. | jamais essayé |
| 11 | **PC éteint en pleine réparation** (critère 2)<br>1. Réparez, avec le plus de lignes cochées possible : « Non », puis « Oui », comme à l'essai 9.<br>2. Dès ce « Oui », éteignez d'un coup la machine virtuelle.<br>3. Rallumez-la, ouvrez MAUS, « Plus d'outils », « Historique », « Voir mes corrections ».<br>4. Ouvrez « Corrections de cette séance », puis « Annuler cette correction », « Oui ». | Les corrections déjà faites sont dans la liste, et s'annulent. Celle qui a été coupée est dite « interrompue » : MAUS vérifie sa valeur, et remet celle d'origine si besoin. Aucune ligne « interrompue » ? La coupure est tombée avant ou après une écriture : recommencez. | jamais essayé |
| 12 | **Journal de Windows vidé** (critère 5)<br>1. Videz le journal « Système » dans l'Observateur d'événements de Windows.<br>2. Testez, « Voir tout le détail », et cherchez « écrans bleus ». | « Écrans bleus (arrêts sur erreur système) » est marqué « Info », pas « Conforme ». Le texte dit depuis quel jour Windows a des traces. | jamais essayé |
| 13 | **Petit écran, 1366 × 768**<br>1. Réglez l'écran sur 1366 × 768.<br>2. Testez, « Réparer », puis « Pas maintenant ».<br>3. « Plus d'outils » : ouvrez chaque page de la barre de gauche.<br>4. Ouvrez « Paramètres », puis « À propos de MAUS ». | Chaque fenêtre tient dans l'écran. Aucun texte n'est coupé, aucun bouton n'est hors de portée. | jamais essayé |
| 14 | **Bureau à distance** (l'écran d'un PC, vu depuis un autre)<br>1. Ouvrez la machine virtuelle par le Bureau à distance de Windows.<br>2. Testez, « Réparer », acceptez la demande de Windows, puis « Pas maintenant ». | Tout s'affiche, la demande de Windows aussi. Le fond de l'accueil peut rester immobile : c'est voulu. | jamais essayé |
| 15 | **« Protection de l'administrateur » de Windows 11** (critère 3), en dernier : elle donne les droits à un compte à part<br>1. Activez-la dans Windows, puis redémarrez (et non « Arrêter »).<br>2. Avec la version de l'installateur : testez, « Réparer », acceptez la demande de Windows.<br>3. Désinstallez, installez la version du Microsoft Store, et recommencez. | Le même avis qu'à l'essai 5, sans réglage de votre profil dans la liste. Si MAUS ne peut pas continuer, une phrase claire dit pourquoi. | jamais essayé |

Sans machine virtuelle, les essais 8 et 12 à 15 restent « jamais essayé ».
Les essais 9, 10 et 11 se font alors sur le PC de l'auteur, avec son accord. Sinon, le critère 2 n'est pas tenu.
Sauvegardez d'abord ce PC : couper la protection du système efface ses points de restauration, et l'essai 11 l'éteint d'un coup.

## Défauts connus

Voici les principaux. Les autres sont dans [README.md](../README.md), sous « Pas encore essayé en vrai », et dans [CHANGELOG.md](../CHANGELOG.md).

- Pas encore essayés en vrai : le bouton « Réparer » de l'accueil, la plupart des nouveautés de la 0.8.8 et des corrections de la 0.8.9.
- Pas essayés en vrai non plus : la réparation de Windows (DISM puis SFC, deux outils de Microsoft), une mise à jour de logiciel par winget menée jusqu'au bout, une action sur le pilote graphique, l'annulation de corrections après avoir réinstallé MAUS.
- Pas essayés en vrai avec la 0.8.9 : plusieurs corrections à la fois, un compte Windows standard, un PC géré par une organisation, un portable, un vrai dossier OneDrive, un lecteur d'écran.
- Matériel jamais essayé : cartes graphiques AMD dédiées et Intel, santé d'un disque dur ou d'un SSD SATA.
- Le benchmark complet n'a pas été essayé en 1080p ni en 720p.
- L'installateur n'a pas encore de signature : Windows affiche « éditeur inconnu ».
- Version du Microsoft Store : chaque mise à jour de MAUS arrête l'audit automatique de la semaine, et l'accueil propose de le remettre en place. Désactivez-le avant de désinstaller : sa tâche n'est pas retirée.
- Quand Windows donne les droits sous un autre compte que le vôtre, MAUS ne corrige pas les réglages de votre profil. Il dit pourquoi.
- Changer de langue efface deux résultats : celui de « Pourquoi mon PC est lent ? » et le bilan d'un relevé dans la fenêtre de surveillance. MAUS demande avant.
- Les traductions n'ont pas encore été relues par des personnes dont c'est la langue.

Une faille de sécurité ne s'écrit jamais ici : signalez-la en privé, comme l'explique [SECURITY.md](../SECURITY.md).
