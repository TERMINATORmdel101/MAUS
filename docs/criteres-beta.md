# Ce que la 1.0.0 bêta doit réussir

Douze critères, et quinze essais à faire sur un vrai Windows. Faites un essai à la fois, puis changez la dernière colonne de sa ligne, avec la date et la version de MAUS. Chaque ligne d'essai finit par « marche », « refusé avec un message clair », « défaut » ou « jamais essayé ».

## Les douze critères

La règle prévue : la 1.0.0 sort quand chaque ligne est tenue, ou marquée « non tenu » dans les notes de version, et les lignes 1, 2, 5 et 7 doivent être tenues.
**L'auteur a choisi de la publier le 27/12/2026 sans attendre.** Il l'a essayée lui-même et n'a pas signalé de problème, mais le détail de ses essais n'a pas été noté. Les états ci-dessous ne changent donc pas : une seule ligne est tenue, la 9. Les autres restent à faire après la sortie, et les notes de version le disent.

- **Version candidate** : celle qui sortira si rien ne la bloque.
- **À faire** : rien ne le prouve encore, ou pas en entier.
- **En simulation** : un essai automatique du dépôt, où les réglages de Windows et le matériel sont imités, passe. Il aide, mais ne remplace pas un essai en vrai : la ligne n'est pas encore tenue.
- **Vu sur GitHub** : un programme a ouvert le vrai MAUS sur une machine virtuelle neuve de GitHub, a cliqué à votre place, puis a relu les réglages dans Windows ([essai-reparation.ps1](../tools/essai-reparation.ps1)). Ces machines ont Windows 11 25H2, avec un processeur ARM, ou Windows Server 2025. Elles donnent les droits administrateur sans montrer la demande de Windows, et rien n'y a été redémarré. C'est plus qu'une simulation, mais ce n'est ni un PC de tous les jours, ni une personne : la ligne n'est pas encore tenue.
- **Tenu** : quelqu'un l'a vu, et la ligne dit où et quand. Sinon, à la sortie : **non tenu**, avec la raison.
- **Les durées** sont des estimations : personne ne les a encore chronométrées.

| N° | Ce qui doit être vrai | État | Ce qui manque, par qui, en combien de temps |
|---|---|---|---|
| 1 | **Le chemin complet marche en vrai** : tester, réparer, redémarrer, annuler. Une fois avec l'installateur, une fois avec la version du Microsoft Store. À la fin, les réglages ont retrouvé leur valeur du départ (essais 1 et 2). | **vu sur GitHub** le 26/12/2026, sur Windows 11 25H2 et Windows Server 2025, avec l'installateur : tester, réparer (une seule panne, posée exprès), annuler, puis optimiser, fermer MAUS, le rouvrir, annuler. Les réglages corrigés ont retrouvé leur valeur du départ, y compris sur un disque qui a gardé les droits posés par un formatage. Restent **à faire** : répondre « Oui » à la demande de Windows, redémarrer, et la version du Store. Sur un vrai PC, vu une seule fois, avec la 0.8.9 : tester, optimiser, annuler, sans redémarrer, sans l'installateur ni le Store. | L'auteur, sur son PC : essai 1 (20 minutes), puis essai 2 (30 minutes, une fois la version validée par Microsoft). |
| 2 | **Quand une réparation ne peut pas aller au bout, une phrase claire le dit** : autorisation refusée, point de restauration impossible, MAUS fermé ou PC éteint au milieu (essais 3, 9, 10 et 11). | **vu sur GitHub** en partie, le 26/12/2026, sur Windows 11 25H2. Une règle du PC refuse les droits : MAUS le dit et ne change rien. Pas de point de restauration : MAUS demande avant de continuer ; après « Non », rien n'est changé ; après « Oui », la correction se fait, puis s'annule. MAUS fermé pendant les corrections : il prévient, et ne laisse rien à moitié. MAUS arrêté d'un coup entre deux écritures : l'Historique nomme la correction interrompue, et MAUS vérifie sa valeur. Son moteur arrêté avant la fenêtre, comme Windows peut le faire quand le PC s'éteint : MAUS le dit tout de suite. Les trois fois, l'accueil l'a dit à la réouverture, et tout ce qui était fait s'est annulé. Restent **à faire** : « Non » à la demande de Windows (**en simulation** : [SimpleRepairTests.cs](../tests/Maus.App.Tests/SimpleRepairTests.cs)), et un PC qui s'éteint vraiment. | L'auteur, sur son PC : essai 3 (5 minutes). Dans une machine virtuelle : essais 9, 10 et 11 (1 heure). |
| 3 | **Les autres comptes de Windows** : MAUS est essayé avec un compte standard, sans droits administrateur. La « Protection de l'administrateur » de Windows 11 est essayée aussi, ou reste « jamais essayé » (essais 5 et 15). | **vu sur GitHub** en partie, le 26/12/2026. La session est celle d'un premier compte, et MAUS y est ouvert avec un autre. Avec un compte standard à qui une règle du PC refuse les droits (Windows 11 25H2), MAUS le dit et ne change rien. Avec un second compte administrateur (Windows Server 2025), il laisse de côté les réglages du profil et ne corrige que ceux du PC. Restent **à faire** : MAUS ouvert dans la session d'un compte standard, et le mot de passe d'un administrateur donné depuis ce compte. | L'auteur, sur son PC, avec un compte standard qu'il crée : essai 5 (30 minutes). L'essai 15 peut rester « jamais essayé ». |
| 4 | **Trois proches essaient MAUS, seuls**, avec trois demandes : « teste ton PC », « ton PC est lent, trouve pourquoi », « remets ce que tu as changé hier ». Chaque demande est réussie par deux d'entre eux au moins. | **à faire** | Trois personnes choisies par l'auteur : 30 minutes chacune, sur deux jours. |
| 5 | **Aucune erreur grave connue** : pas de « Conforme » affiché à tort, pas de réglage perdu (essais 7 et 12). Les autres défauts connus sont publiés, en une courte liste, en bas de cette page. | **vu sur GitHub** en partie, le 26/12/2026, sur Windows 11 25H2 : un pare-feu allumé, puis coupé, par un réglage imposé à Windows : MAUS a dit les deux fois ce que Windows appliquait vraiment. Et un journal de Windows vidé : MAUS a affiché « Info », pas « Conforme », et dit depuis quel jour Windows a des traces. Le reste **en simulation** : [PowerModuleTests.cs](../tests/Maus.Core.Tests/Modules/M05Power/PowerModuleTests.cs) (économiseur d'énergie), [DisplayModuleTests.cs](../tests/Maus.Core.Tests/Modules/M14Display/DisplayModuleTests.cs) (écran « Dynamique ») et [EverythingRefusedTests.cs](../tests/Maus.Core.Tests/Engine/EverythingRefusedTests.cs) (ce qui n'est pas lu n'est jamais dit conforme). | L'essai 7, dans Windows Sandbox (20 minutes), et l'essai 12, dans une machine virtuelle (10 minutes). |
| 6 | **Sur un Windows neuf, aucune affaire de goût n'est cochée d'avance** : animations, ombres, transparence, Widgets… (essai 8). | **vu sur GitHub** en partie, le 26/12/2026, sur Windows 11 25H2 : dans la liste « Optimiser » de l'accueil, aucune n'est cochée d'avance. Sur Windows Server 2025, quatre effets visuels y sont cochés, parce que ce Windows les coupe et que MAUS conseille de les garder ; il ne les compte pas comme affaires de goût. La page « Corrections » n'a pas été regardée, et ces Windows ont été préparés par GitHub. Aussi **en simulation** : [ChoicesTests.cs](../tests/Maus.Core.Tests/Fixes/ChoicesTests.cs) | Dans une machine virtuelle : essai 8 (1 h 30, installation de Windows comprise). |
| 7 | **Une correction faite avec la 0.8.8 s'annule avec la 1.0.0** (essai 4). | **vu sur GitHub** le 26/12/2026, sur Windows 11 25H2 : 40 valeurs changées par la 0.8.8, et 37 par la 0.9.1 sur une autre machine. La 1.0.0, installée par-dessus, les a toutes remises, et elles ont été relues dans Windows. Aussi **en simulation** : [JournalStoreTests.cs](../tests/Maus.Core.Tests/Fixes/JournalStoreTests.cs), avec un journal (le fichier des valeurs d'origine) de la 0.8.8.1 | L'auteur, sur son PC, avant d'installer la version candidate : essai 4 (15 minutes). |
| 8 | **GitHub installe, ouvre et désinstalle le fichier à publier**, sur une machine neuve. Chaque contrôle de la fabrication a été mis en échec exprès, une fois, pour vérifier qu'il prévient. | **à faire** avec le fichier à publier. Essayé le 26/12/2026 avec un installateur fabriqué par GitHub à partir du code de ce jour-là, sur Windows Server 2025 : installé, ouvert et désinstallé ([essai-installation.ps1](../tools/essai-installation.ps1)), puis posé par-dessus la 0.9.1. Sur Windows 11, la désinstallation n'a pas été essayée. Les deux pannes provoquées ont fait échouer cet essai, comme il faut. Le travail « reparation », plus récent, n'a pas été mis en échec exprès : il a échoué de lui-même, sur un vrai défaut corrigé ensuite. `tools/verifier-publication.ps1` ne trouve aucun ÉCHEC avec la 0.8.8.1, et deux avec la 0.8.5. | L'auteur, ou l'IA avec son accord, le jour de la sortie : lire un par un les travaux « essai » et « reparation » du passage « Installateur » qui a fabriqué le fichier (1 heure au plus). Tous réussissent. Attention : un échec de ces travaux ne met pas le passage en rouge. |
| 9 | **Le projet peut être repris** : trois petites tâches sont faites par une IA moins puissante, seule, puis relues sans défaut grave. | **tenu** le 26/12/2026 : trois tâches faites par une IA moins puissante, puis relues par une plus puissante. Aucun défaut grave, mais il a fallu compléter les trois : essais, documents, traductions. [Les guides](guides) disent maintenant ce qui avait manqué. | Rien : ces trois tâches et leurs guides sont dans cette version. |
| 10 | **Benchmark** : une scène notée a sa référence (sa mesure sur le PC qui sert de repère), et ne change plus. La page donne, en chiffre, l'écart normal entre deux mesures. Une scène sans référence reste une démonstration, sans score, et MAUS le dit. | **à faire**. Références et démonstrations : contrôlées par [BenchmarkSuiteTests.cs](../tests/Maus.Core.Tests/Workshop/BenchmarkSuiteTests.cs). L'écart manque : la page dit « quelques pour cent ». | L'auteur, sur son PC, sans rien d'autre ouvert : six passes (1 h 15). L'écart mesuré s'écrit ensuite sur la page. |
| 11 | **On peut écrire à l'auteur sans compte GitHub.** | **en simulation** : bouton « Par e-mail, sans compte », qui ouvre le site d'aide, [SmallViewModelsTests.cs](../tests/Maus.App.Tests/SmallViewModelsTests.cs) | L'auteur : écrire un message par ce bouton, depuis une autre adresse que la sienne, et vérifier qu'il arrive (10 minutes). |
| 12 | **La version candidate passe quatorze jours sans nouveau défaut de la ligne 5.** Elle part ensuite, la même semaine, sur GitHub, winget (l'outil de Windows qui installe des logiciels) et le Microsoft Store. On écrit « envoyée », pas « publiée » : winget et le Store la valident d'abord. | **à faire** | L'auteur et ses proches se servent de la version candidate pendant quatorze jours. Si elle sort plus tôt, ses notes disent « non tenu », avec la raison. |

### Le chemin le plus court

Les lignes 1, 2, 5 et 7 demandent neuf essais, dans cet ordre :

1. **Sur le PC de l'auteur** : essais 4, 1 et 3, environ 40 minutes, dont un redémarrage.
2. **Dans Windows Sandbox et une machine virtuelle** : essais 7, 9, 10, 11 et 12, environ 1 h 30. Il faut d'abord activer l'un et l'autre dans Windows, une seule fois, puis installer Windows dans la machine virtuelle.
3. **Avec le Microsoft Store** : essai 2, environ 30 minutes, après la validation de Microsoft, dont le délai ne dépend pas de MAUS.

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
| 1 | **Le chemin complet, avec l'installateur** (critère 1)<br>1. Testez. Choisissez un point à réparer, et notez sa ligne « Constaté : ».<br>2. Réparez ce point, avec une seule ligne cochée.<br>3. « Redémarrer le PC », dans MAUS : lisez la question, puis « Oui ». Pas de bouton ? Redémarrez par le menu Démarrer. Puis rouvrez MAUS.<br>4. « Voir l'Historique », « Voir mes corrections », « Annuler cette séance », « Oui ».<br>5. Revenez à l'accueil et testez de nouveau. | « C'est fait » et « 1 réparation faite. » (ou « 1 optimisation faite. »). Après le redémarrage, l'accueil rappelle « Dernières corrections », avec la date. À la fin, la correction est dite « annulée », et la ligne « Constaté : » est la même qu'au départ. | jamais essayé |
| 2 | **Le même chemin, avec la version du Microsoft Store** (critère 1)<br>1. Désinstallez la version de l'installateur.<br>2. Installez la version candidate depuis le Microsoft Store. Avant sa sortie, elle n'y est que pour un [groupe d'essai](https://learn.microsoft.com/windows/apps/publish/package-flights) où l'auteur est seul : les autres gardent la version publiée.<br>3. Refaites l'essai 1 en entier. | Comme à l'essai 1. | jamais essayé |
| 3 | **Autorisation refusée** (critère 2)<br>1. Fermez MAUS, rouvrez-le et testez.<br>2. « Réparer », puis « Non » à la demande de Windows. | MAUS revient au résultat du test et écrit : « Les droits n'ont pas été ouverts : rien n'a été changé. » | jamais essayé |
| 4 | **Une correction d'une ancienne version** (critère 7)<br>1. Avec la 0.8.8.1 ou la 0.8.9, faites une correction et notez-la.<br>2. Fermez MAUS, puis installez la version candidate par-dessus.<br>3. Annulez cette correction depuis l'Historique.<br>4. Testez. | La correction est dans la liste, puis « annulée ». Le réglage a repris sa valeur d'origine. | jamais essayé |
| 5 | **Un compte Windows standard** (critère 3)<br>1. Ouvrez une session avec un compte sans droits administrateur, puis MAUS.<br>2. Testez.<br>3. « Réparer » : donnez à Windows le mot de passe d'un administrateur.<br>4. S'il reste des lignes, « Réparer maintenant », puis annulez depuis l'Historique.<br>5. Fermez MAUS. | MAUS dit que Windows lui a donné les droits « sous un autre compte administrateur que le vôtre ». Il ne propose pas les réglages de votre profil (confidentialité, par exemple). Les autres corrections se font et s'annulent. | jamais essayé |

### Dans Windows Sandbox

| N° | Essai et étapes | Ce qu'on doit voir | Résultat |
|---|---|---|---|
| 6 | **Installer, mettre à jour, désinstaller**<br>1. Installez la 0.9.1, puis la version candidate par-dessus.<br>2. Ouvrez MAUS, cochez la case des avertissements, « Continuer ». Ouvrez « À propos de MAUS », puis « Plus d'outils » et « Toutes les fonctionnalités ». Refermez MAUS.<br>3. Désinstallez par Paramètres > Applications > Applications installées. À la dernière question, « Non ».<br>4. Réinstallez, puis, dans PowerShell : `winget uninstall TERMINATORmdel101.MAUS`. Windows Sandbox n'a pas winget : [installez-le d'abord](https://learn.microsoft.com/windows/package-manager/winget/).<br>5. Réinstallez, puis la même commande, avec `--interactive` à la fin. | « À propos de MAUS » donne la version de la candidate. Les trois fois, MAUS disparaît de la liste des applications. Aux étapes 3 et 5, la dernière question propose de supprimer les sauvegardes de pilotes, les journaux de diagnostic et les fichiers temporaires. Elle ne vient que si MAUS a déjà eu les droits administrateur (étape 2). À l'étape 4, elle n'apparaît pas. | jamais essayé |
| 7 | **Pare-feu allumé par un réglage imposé à Windows** (critère 5)<br>1. Coupez le pare-feu du réseau public, puis allumez-le par une stratégie (un réglage imposé à Windows).<br>2. Testez, « Voir tout le détail », et cherchez « pare-feu ».<br>3. Faites l'inverse : une stratégie qui coupe ce pare-feu. Testez de nouveau. | D'abord, « Pare-feu Windows » est « Conforme » : « activé pour tous les réseaux ». Ensuite, la ligne dit « coupé pour : », avec « réseau public (café, hôtel) » et « (réglage imposé à Windows) ». | jamais essayé |

### Dans une machine virtuelle

Faites l'essai 11 juste après le 9, protection du système encore coupée : sans point de restauration à attendre, les corrections commencent dès votre « Oui ».

| N° | Essai et étapes | Ce qu'on doit voir | Résultat |
|---|---|---|---|
| 8 | **Un Windows neuf** (critère 6)<br>1. Installez Windows 11 sans rien régler, puis MAUS.<br>2. Testez, puis ouvrez chaque liste proposée (« Réparer », « Optimiser ») : lisez les lignes, puis « Pas maintenant ».<br>3. « Plus d'outils », page « Corrections » : regardez toutes les cases, et ouvrez le lien « Voir … autres corrections ». Aucune case ? « Toutes les fonctionnalités », puis testez de nouveau. | Aucune case cochée pour les animations, les ombres, la transparence, les Widgets, la Vue des tâches ou les captures de jeu. | jamais essayé |
| 9 | **Point de restauration impossible** (critère 2)<br>1. Coupez la protection du système de Windows : sans elle, pas de point de restauration (un retour en arrière prévu par Windows).<br>2. Réparez. Répondez « Non » à « Protection du système coupée », puis « Non » à « Point de restauration impossible ».<br>3. Recommencez, avec « Non », puis « Oui ».<br>4. Annulez depuis l'Historique. | D'abord : « Aucune correction n'a été appliquée. » Ensuite, la réparation se fait sans point de restauration, et s'annule quand même. | jamais essayé |
| 10 | **MAUS fermé en pleine réparation** (critère 2)<br>1. Réparez, avec plusieurs lignes cochées. « Protection du système coupée » s'affiche ? « Oui ».<br>2. Tant que « Corrections en cours… » est à l'écran, fermez la fenêtre. Lisez la question « Fermer MAUS ? », puis « Oui ».<br>3. Rouvrez MAUS, « Voir l'Historique », « Voir mes corrections ».<br>4. « Annuler cette séance », « Oui ». | La question dit que la correction commencée ira au bout, et que les suivantes ne seront peut-être pas faites. À la réouverture, l'accueil dit que MAUS s'est arrêté avant la fin. L'Historique montre ce qui a été fait, et l'annule. Rien de nouveau dans la liste ? MAUS a été fermé avant la première correction : recommencez, en répondant « Oui » un peu plus tard. L'accueil n'en dit rien, et tout est dans la liste ? Les corrections étaient déjà finies : recommencez, en répondant plus tôt. | jamais essayé |
| 11 | **PC éteint en pleine réparation** (critère 2)<br>1. Réparez, avec le plus de lignes cochées possible : « Non », puis « Oui », comme à l'essai 9.<br>2. Dès ce « Oui », éteignez d'un coup la machine virtuelle.<br>3. Rallumez-la, ouvrez MAUS et lisez l'accueil, puis « Voir l'Historique », « Voir mes corrections ».<br>4. Ouvrez « Corrections de cette séance », puis « Annuler cette correction », « Oui ». | L'accueil dit que MAUS ou le PC s'est arrêté avant la fin des corrections. Celles déjà faites sont dans la liste, et s'annulent. Celle qui a été coupée est dite « interrompue » : MAUS vérifie sa valeur, et remet celle d'origine si besoin. Aucune ligne « interrompue » ? La coupure est tombée avant ou après une écriture : recommencez. | jamais essayé |
| 12 | **Journal de Windows vidé** (critère 5)<br>1. Videz le journal « Système » dans l'Observateur d'événements de Windows.<br>2. Testez, « Voir tout le détail », et cherchez « écrans bleus ». | « Écrans bleus (arrêts sur erreur système) » est marqué « Info », pas « Conforme ». Le texte dit depuis quel jour Windows a des traces. | jamais essayé |
| 13 | **Petit écran, 1366 × 768**<br>1. Réglez l'écran sur 1366 × 768.<br>2. Testez, « Réparer », puis « Pas maintenant ».<br>3. « Plus d'outils » : ouvrez chaque page de la barre de gauche.<br>4. Ouvrez « Paramètres », puis « À propos de MAUS ». | Chaque fenêtre tient dans l'écran. Aucun texte n'est coupé, aucun bouton n'est hors de portée. | jamais essayé |
| 14 | **Bureau à distance** (l'écran d'un PC, vu depuis un autre)<br>1. Ouvrez la machine virtuelle par le Bureau à distance de Windows.<br>2. Testez, « Réparer », acceptez la demande de Windows, puis « Pas maintenant ». | Tout s'affiche, la demande de Windows aussi. Le fond de l'accueil peut rester immobile : c'est voulu. | jamais essayé |
| 15 | **« Protection de l'administrateur » de Windows 11** (critère 3), en dernier : elle donne les droits à un compte à part<br>1. Activez-la dans Windows, puis redémarrez (et non « Arrêter »).<br>2. Avec la version de l'installateur : testez, « Réparer », acceptez la demande de Windows.<br>3. Désinstallez, installez la version du Microsoft Store, et recommencez. | Le même avis qu'à l'essai 5, sans réglage de votre profil dans la liste. Si MAUS ne peut pas continuer, une phrase claire dit pourquoi. | jamais essayé |

Sans machine virtuelle, les essais 8 et 12 à 15 restent « jamais essayé ».
Les essais 9, 10 et 11 se font alors sur le PC de l'auteur, avec son accord. Sinon, le critère 2 n'est pas tenu.
Sauvegardez d'abord ce PC : couper la protection du système efface ses points de restauration, et l'essai 11 l'éteint d'un coup.

## Défauts connus

Voici les principaux, au 27/12/2026. Les petites limites d'une nouveauté sont dites avec elle, dans [CHANGELOG.md](../CHANGELOG.md).

### Ce que MAUS fait mal, ou ne sait pas

- **Mode de gestion de l'alimentation créé par vous, un logiciel ou le fabricant du PC** : MAUS n'en connaît que le nom, et peut conseiller d'en changer sans bonne raison.
- **Windows en édition « N »** : MAUS dit comment remettre la Game Bar, mais pas que l'enregistrement des jeux demande aussi les fonctions multimédias, que Microsoft fournit à part.
- **Vitesse d'un disque** : Windows traite les demandes de ce test une par une. Un SSD rapide peut donc afficher moins que ce qu'annonce son fabricant, sans avoir de défaut. Lu dans le code, pas mesuré.
- **« Taille du texte » de Windows** (Accessibilité) : MAUS ne la suit pas. Changez « Taille de l'affichage » dans ses Paramètres.
- **Écran réglé sur la fréquence « Dynamique » de Windows 11** : la fiche du matériel et les conseils sur les images par seconde peuvent n'en donner que la plus basse. Si une version d'avant la 1.0.0 l'a remplacée par une fréquence fixe (« Essayer la fréquence maximale », puis « Garder »), l'Historique ne la remet pas : choisissez-la de nouveau dans les Paramètres de Windows. Lu dans le code, pas encore vu en vrai.
- L'installateur n'a pas encore de signature : Windows affiche « éditeur inconnu ».
- Version du Microsoft Store : chaque mise à jour de MAUS arrête l'audit automatique de la semaine, et l'accueil propose de le remettre en place. Désactivez-le avant de désinstaller : sa tâche n'est pas retirée.
- Quand Windows donne les droits sous un autre compte que le vôtre, MAUS ne corrige pas les réglages de votre profil. Il dit pourquoi.
- Changer de langue efface deux résultats : celui de « Pourquoi mon PC est lent ? » et le bilan d'un relevé dans la fenêtre de surveillance. MAUS demande avant.
- Les traductions n'ont pas encore été relues par des personnes dont c'est la langue.

### Ce qui n'a pas encore été essayé en vrai

- **Cette version** : sur un vrai PC, seul son audit a tourné, sans droits administrateur et sans rien changer. Sur des machines virtuelles neuves de GitHub, un programme l'a installée, mise à jour et désinstallée ; il lui a aussi fait faire, puis annuler, des corrections. Aucune personne ne l'a encore fait.
- Sur un vrai PC, le bouton « Réparer » de l'accueil, et la plupart des nouveautés et des corrections écrites depuis la 0.8.8.
- La réparation de Windows (DISM puis SFC, deux outils de Microsoft), une mise à jour de logiciel par winget menée jusqu'au bout, une action sur le pilote graphique, l'annulation de corrections après avoir réinstallé MAUS.
- Ni avec la 0.8.9, ni avec cette version, sur un vrai PC : plusieurs corrections à la fois, un compte Windows standard, un PC géré par une organisation, un portable, un vrai dossier OneDrive, un lecteur d'écran.
- Matériel jamais essayé : cartes graphiques AMD dédiées et Intel, santé d'un disque dur ou d'un SSD SATA, vrai PC à processeur ARM (MAUS a seulement tourné sur une machine virtuelle ARM de GitHub).
- L'économiseur d'énergie de Windows actif sur un PC branché : MAUS l'a seulement lu éteint, sur un seul PC.
- Un écran réglé sur la fréquence « Dynamique » de Windows 11 : MAUS le reconnaît d'après la documentation de Microsoft et des réponses simulées.
- Le benchmark complet en 1080p et en 720p.

Le détail est dans [README.md](../README.md), sous « Pas encore essayé en vrai ».

Une faille de sécurité ne s'écrit jamais ici : signalez-la en privé, comme l'explique [SECURITY.md](../SECURITY.md).
