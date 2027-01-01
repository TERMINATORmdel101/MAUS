# Journal des versions

Les versions sont testées avec des simulations (faux registre, faux WMI, faux registres de contrôleur mémoire…). Depuis la 0.3.3-alpha, une partie des fonctions est aussi essayée sur le PC Windows du porteur ; pour la 0.8.7, l'audit sans droits administrateur a aussi tourné sur un second PC. C'est très peu de PC, et pas toutes les fonctions (pour la 0.8.6 et la 0.8.7, voir « Essais sur un vrai PC » ; pour les versions suivantes, leurs paragraphes « Essais »).

Les versions 0.8.3, 0.7.1, 0.6.1, 0.6.0, 0.5.3, 0.5.1 et toutes celles d'avant n'ont pas été publiées seules : leur contenu est dans la version publiée suivante. La première version publiée sur GitHub est la 0.5.2 (02/10/2026) ; sa page et celle de la 0.6.2 ont été retirées depuis.

## 1.0.2 — 01/01/2027 — un guide pour régler la carte graphique

- **Régler sa carte graphique avec MSI Afterburner** : Atelier, « Mon PC », « Fiche du PC », sur la fiche de la carte. Un guide en six étapes, proposé à tous et lisible après avoir coché une case (« j'agis à mes risques »), pour les GeForce (GTX 900 à RTX 5000) et les Radeon : où prendre le logiciel, noter son point de départ, baisser d'abord la tension, avancer à petits pas, tester, revenir en arrière. Un bouton ouvre la page officielle de MSI. MAUS n'a aucun lien avec MSI, ne télécharge rien et ne règle rien lui-même. La fiche d'une puce graphique intégrée au processeur ne le montre pas.
- **« Aller plus loin, à vos risques »** : une partie cachée explique ce que sont le BIOS de la carte (VBIOS, NVFlash) et MorePowerTool (MPT), pour quelles cartes, et leurs dangers. Elle ne se montre qu'après un second avertissement et une seconde case à cocher, à chaque fois. MAUS ne la conseille pas, et ne donne pour cela ni fichier, ni lien, ni mode d'emploi.

## 1.0.1 — la fiche Mémoire de nouveau visible par tous

Pas publiée seule : tout ce qui suit est arrivé avec la 1.0.2, le 01/01/2027.

- **La fiche Mémoire est de retour pour tout le monde** : Atelier, « Mon PC », « Mémoire ». Depuis la 0.8.8, il fallait cocher le mode technicien pour la voir. Elle montre la vitesse appliquée et la tension déclarée par le BIOS, les timings réels, les horloges de la mémoire et la puce de chaque barrette, avec la comparaison entre deux lectures. Pour tout voir, il faut toujours « Toutes les fonctionnalités » et le pilote libre PawnIO, que MAUS propose d'installer. Les autres outils de passionnés (test cœur par cœur, Curve Optimizer, charge combinée, tous les capteurs) restent dans le mode technicien.
- **Un seul tableau pour tout voir** : le processeur, la carte mère, le BIOS et la version d'AGESA, puis les horloges, les réglages, les tensions et tous les timings en colonnes. Sur un Ryzen, trois valeurs s'ajoutent : la tension VDD MISC (Zen 4 et Zen 5 de bureau, Threadripper), et en DDR5 le mode Nitro et le mélange des banques (« Bank hashing », que ZenTimings appelle BGS). Comparées aux octets relevés le 23/12/2026 sur un Ryzen 9 9900X3D, elles sont les mêmes que dans ZenTimings. Survoler une ligne dit ce qu'elle mesure, et dix timings de plus ont leur explication.
- **Un tableau quadrillé** : chaque groupe a son cadre, son titre en couleur et des lignes séparées.
- **Chaque barrette DDR5 dans le tableau** : sa marque, le fabricant et le type de ses puces (« SK Hynix », « H-die », « 8 Gbit »), et ce que valent ces puces d'après des essais publiés. En DDR4, le type est lu de la même façon, ou dans la référence d'une barrette d'origine Samsung, SK Hynix, Micron ou Crucial. Il vient de ce que le fabricant de la barrette a écrit dans sa puce SPD : s'il n'a rien écrit, MAUS ne devine pas.
- **Toutes les puces connues** : une liste de 159 puces DDR3, DDR4 et DDR5, de la meilleure à la moins bonne, avec le résultat publié et sa source (Igor's Lab, TechPowerUp, Tom's Hardware, MemTestHelper, r/overclocking, XtremeSystems, « Ultimate DDR3 Guide » d'Eden, catalogue KITS 5.01, liste i4memory, fiches des fabricants). En DDR4, les notes suivent les rangs du guide MemTestHelper ; en DDR3 et en DDR5, MAUS les déduit des résultats publiés. 46 puces restent « non connues », faute d'essai assez solide. La DDR3 est là pour consultation : MAUS ne lit pas la puce SPD de ces barrettes.
- **Les vraies tensions des barrettes DDR5** (VDD, VDDQ et VPP), telles qu'elles sont réglées dans leur puce d'alimentation, à côté des tensions du processeur, maintenant nommées comme telles. Sur certaines barrettes, le code lu peut vouloir dire deux tensions : quand rien ne permet de trancher, MAUS donne les deux. Barrettes à puce PMIC5100 seulement, les plus courantes sur un PC de bureau.
- **La température de chaque barrette DDR5**, quand elle a un capteur. Comme les tensions, elle est lue à chaque « Lire la mémoire », jamais en continu.
- **Ce que ZenTimings montre et que MAUS ne lit pas** : la tension mesurée par la puce d'alimentation de chaque barrette (il faut écrire dans cette puce pour l'obtenir, et MAUS se l'interdit : il donne la tension réglée, qui peut différer un peu), la tension VDDIO, la version du SMU, et les résistances (ProcODT, Rtt…).

## 1.0.0 — 27/12/2026 — la première bêta : un accueil qui dit par quoi commencer, et une aide pour un souci précis

**La première bêta de MAUS.** Le programme est écrit et relu, mais il a été essayé en vrai sur très peu de PC : sauvegardez vos données avant de corriger quoi que ce soit. Le mot « bêta » n'est pas dans le numéro, qui est 1.0.0 : il se lit dans « À propos » (« Version bêta 1.0.0 »), dans le README et sur le Microsoft Store. La version finale aura un numéro plus grand. [Ce que la bêta doit réussir](docs/criteres-beta.md) donne les essais qui restent à faire et les défauts connus. Le moteur administrateur garde ses 31 opérations.

**Essais** : les tests automatiques passent (plus de 8 900). Le 23/12/2026, avant les dernières retouches, l'audit de cette version a tourné sur le PC du porteur, dans les cinq langues, sans droits administrateur et sans rien changer ; son rapport a été imprimé en français et en allemand. Les pages ont été regardées en images, hors écran. Le 26/12/2026, sur des machines virtuelles neuves de GitHub (Windows 11 25H2 sur un processeur ARM, et Windows Server 2025), un programme a installé MAUS, l'a ouvert, puis a testé, réparé, optimisé et annulé : chaque réglage corrigé, relu dans Windows, avait retrouvé sa valeur. Des corrections faites par la 0.8.8 et par la 0.9.1 y ont été annulées par cette version, et la mise à jour depuis la 0.9.1 a gardé les audits et la liste des corrections. Réparer, optimiser et annuler y marchent aussi quand le disque a gardé les droits posés par un formatage, là où la 0.9.0 refusait tout. Sur Windows 11 25H2, le programme a aussi refusé le point de restauration, fermé MAUS pendant les corrections, l'a arrêté d'un coup au milieu de l'une d'elles, et a arrêté son moteur seul : MAUS l'a dit chaque fois, et tout ce qui était fait s'est annulé. Ces machines donnent les droits administrateur sans montrer la demande de Windows, et rien n'y a été redémarré. Le 27/12/2026, l'auteur a essayé cette version lui-même et n'a pas signalé de problème ; le détail n'a pas été noté. **Pas encore de résultat noté sur un vrai PC** avec cette version : une correction et son annulation, un test avec les droits administrateur, l'installation, la mise à jour et la désinstallation, un portable, un PC géré, un compte standard, un lecteur d'écran. Ce qui restait à essayer avec la 0.9.0 l'est toujours.

### L'accueil

- **Le titre dit combien de points sont à voir, et combien MAUS peut en réparer** : « 6 points à voir, MAUS peut en réparer 1 », au lieu de « 6 choses à réparer, 2 à optimiser ». Avant l'autorisation de Windows, ce n'est qu'une estimation : « MAUS devrait pouvoir en réparer 1 ». Si MAUS ne peut en réparer aucun, le titre dit « à voir par vous-même ».
- **MAUS n'annonce plus une réparation que votre choix écarte.** Avant l'autorisation de Windows, le test oubliait votre profil Game Bar et votre choix d'alimentation du portable : il pouvait annoncer une réparation, demander l'autorisation, puis répondre « MAUS n'a rien à réparer seul pour l'instant ». Il suit maintenant ces deux choix. Et si une réparation annoncée tombe quand même après l'autorisation, l'accueil dit pourquoi, point par point : rien à changer, marqué « voulu », ou à voir par vous-même. Vu avec la 0.9.0, sur le PC du porteur, le 26/12/2026.
- **Le grand rond n'est rouge que si un point est un vrai problème.** Il est doré quand il n'y a que des points à surveiller.
- La page Constats donne les mêmes nombres que l'accueil : « À traiter d'abord (6 points à voir, 2 à optimiser) ».
- **« Ouvrir MAUS », dans l'alerte de l'audit de la semaine, mène à l'accueil** même si MAUS était déjà ouvert sur une autre page. Si une mesure, un audit, une correction ou une question est en cours, la page ne bouge pas.
- **La carte « Dernier audit » suit vos marques « voulu »** : un constat marqué après un audit n'y revient plus quand vous rouvrez MAUS, et il y revient si vous retirez la marque. En affichage complet, elle montre aussi l'audit de la semaine quand il est plus récent que celui fait dans la fenêtre.
- Une explication trop longue s'arrête après un mot entier.
- **Le lendemain d'une réparation, l'accueil simple rappelle « Dernières corrections »** avec leur date, et « Voir l'Historique » ouvre la page où elles s'annulent. La ligne disparaît quand il n'y a plus rien à annuler.
- **MAUS ou le PC s'est arrêté pendant des corrections ? L'accueil le dit à l'ouverture suivante**, et l'Historique montre ce qui a été fait et ce qui s'annule. Il fallait jusqu'ici aller le chercher soi-même. Sur l'accueil simple, « Voir l'Historique » y mène. Et la question « Fermer MAUS ? », pendant des corrections, ne promet plus que les suivantes ne seront pas faites : elles ne le seront « peut-être pas ».
- **Quand un redémarrage est nécessaire, MAUS dit de choisir « Redémarrer », et non « Arrêter »** : avec le démarrage rapide de Windows, éteindre puis rallumer le PC ne suffit pas. L'accueil simple et le constat du test le rappellent aussi, tant que ce n'est pas fait.
- **« Redémarrer le PC », depuis MAUS** : un bouton là où MAUS dit qu'un redémarrage est attendu (accueil simple, constat, fin d'une réparation, Corrections, Historique), y compris après « Réparer les fichiers de Windows » et à côté de la réponse de « C'est fait, vérifiez ». Les points « Redémarrage en attente » et « État du volume système » l'ont aussi. MAUS pose d'abord une question, et la réponse par défaut est Non. Il ne ferme aucun programme de force, et refuse tant qu'un audit, une correction, une annulation, une mesure ou une réparation est en cours.
- **La question prévient de ce qui n'est pas fini** : une mise à jour de logiciels lancée par MAUS, peut-être encore en cours dans sa fenêtre de commande, une annulation gardée, que ce redémarrage oublierait, et Windows Update quand il attend aussi. Un redémarrage simple n'installe pas toujours ses mises à jour : MAUS nomme « Mettre à jour et redémarrer », dans le menu de Windows, et le point « Redémarrage en attente » ouvre alors la page de Windows Update.
- **Un point à faire vous-même a le bouton de son outil**, quand il en existe un : « Mettre à jour les logiciels », « Réparer les fichiers de Windows », « Voir ce qui prend la place », « Ouvrir le Moniteur de fiabilité », « Ouvrir la Sauvegarde Windows ». La mise à jour et la réparation gardent leur question habituelle.
- **L'écran de fin nomme ce que MAUS a changé** : « Ce que MAUS a changé (3) », avec le même compte que « 3 réparations faites ». La liste est repliée au-delà de cinq lignes.
- **Après un écran bleu ou un arrêt brutal, MAUS le dit à son ouverture suivante** : une carte donne la date, ce que cela peut être (une piste, pas une preuve), la première chose à faire et un bouton vers le bon outil. « J'ai compris » la retire jusqu'au prochain plantage. Elle ne change ni le score ni le nombre de points à voir, et MAUS ne tourne pas en arrière-plan pour cela.
- **Le bloc rouge a ses boutons** : chaque ligne de « À faire vous-même en priorité » mène tout droit, quand il y en a une, à la correction, à la page de Windows ou à la page web citée. Un point à lire avant d'agir (BitLocker avant une mise à jour du BIOS) mène d'abord à son avertissement.
- **« C'est fait, vérifiez »**, sur chaque point de « À faire vous-même » que vous pouvez régler : MAUS relit ce point et ceux qui parlent de la même chose, sans rien changer, et répond en une phrase. « C'est réglé » n'est dit que si MAUS lit un état conforme ; sinon il dit ce qu'il voit encore, ou pourquoi il n'a pas pu relire. Après un test sans droits, la relecture se fait sans droits. Quand elle attend Windows Update, MAUS prévient que cela peut prendre jusqu'à trois minutes. Un point qui compte des événements du passé, comme un ancien écran bleu, n'a pas ce bouton.
- **Une page ne descend plus toute seule** quand on clique sur son nom, à gauche. Et si le constat a changé entre-temps (une annulation depuis l'Historique, par exemple), l'accueil le montre depuis son titre.
- **Une seule correction se dit au singulier** : « Annuler cette réparation », et l'avis sur les stratégies de Windows parle de cette correction.
- **Après un test avec les droits administrateur, l'accueil simple rappelle combien de points vous avez marqués « voulu »** : ils ne comptent pas dans le score.
- **« Voir le constat »** : dans « À faire vous-même », une ligne qui n'avait aucun bouton a maintenant celui-ci, qui ouvre la page Constats au bon endroit.
- **« Pourquoi ce score ? » mène à chaque constat** qui retire des points, avec le même bouton. Chaque ligne dit dans quelle partie des Constats la chercher, au lieu d'un code comme « M13.cpu-mitigations », qui reste en mode technicien.
- **Avant de réparer ou d'optimiser, chaque ligne dit ce qu'elle apporte**, sous sa raison : « Gain : Plus de confidentialité, sans gain de vitesse. », par exemple. Il fallait jusqu'ici le chercher dans la page Corrections, sous « Plus de détails ». Un lecteur d'écran le dit aussi.
- **Sur un compte Windows tout neuf, MAUS pouvait mélanger le clair et le sombre**, avec du texte blanc sur des cartes claires. Tant qu'aucun des deux n'a été choisi dans Windows, MAUS s'affiche maintenant en clair, comme les applications de Windows. Votre choix dans les Paramètres de MAUS passe toujours avant.

### Droits administrateur et annulation

- **MAUS dit pourquoi il ne touche pas à votre profil** quand Windows lui donne les droits administrateur sous un autre compte que le vôtre (mot de passe d'un autre administrateur, ou « Protection de l'administrateur » de Windows 11). Il ne laisse plus croire que le rouvrir suffira.
- Si un réglage de votre profil ne peut pas être annulé pour cette raison, MAUS dit la valeur d'avant, le nom du réglage et comment revenir en arrière dans Paramètres.
- Fenêtre de confirmation du moteur administrateur : Page précédente et Page suivante font défiler une question longue, et la fenêtre dit que, sans réponse au bout de 2 minutes, la réponse est Non.
- **Après trois « Non » en dix minutes dans cette fenêtre, MAUS n'y pose plus de question pendant dix minutes** : l'action n'est pas faite, l'écran dit pourquoi et combien de minutes il reste.
- Deux tâches de démarrage au nom presque identique, rangées dans deux dossiers, ne peuvent plus être confondues au moment de corriger.
- Les textes qui renvoient à un bouton pour défaire une correction donnent son vrai nom : « Annuler cette correction », dans l'Historique.
- Marquer un point « voulu » alors que les droits administrateur s'étaient refermés : MAUS dit qu'il refait d'abord son contrôle, et que cela peut prendre une minute.
- **Une règle du PC interdit les droits administrateur à ce compte ?** MAUS le dit et explique quoi faire, au lieu de conseiller de réessayer ou de redémarrer.

### Changer de langue

- **Changer de langue n'efface plus vos résultats** : les tests de l'Atelier, le bilan d'un relevé pendant un jeu, l'analyse de l'espace disque et les corrections faites depuis l'ouverture de MAUS restent. « Enregistrer le rapport » et « Enregistrer le contrôle technique » marchent sans rien refaire. Le texte des tests déjà faits reste dans la langue d'origine, et la page le dit.
- Deux résultats ne peuvent pas être repris : celui de « Pourquoi mon PC est lent ? » et le bilan d'un relevé dans la fenêtre de surveillance. MAUS demande avant de les effacer ; si vous répondez Non, la langue ne change pas.
- Quand un relevé vient de s'arrêter, MAUS attend que son bilan soit complet avant de changer de langue.
- L'alerte de l'audit de la semaine restée sans réponse ne disparaît plus si vous changez de langue avant d'avoir fait un audit.
- Le changement de langue attend aussi la fin de « C'est fait, vérifiez » et de la recherche des mises à jour de logiciels, pour que leur réponse ne se perde pas.

### Audit et constats

- **Un disque interne que l'Explorateur ne montre pas** est maintenant signalé, comme simple information, avec la raison : jamais initialisé, hors connexion, sans volume, sans lettre, ou avec seulement des partitions de démarrage ou de récupération. MAUS rappelle d'abord qu'initialiser ou formater un disque efface tout, et n'en prépare aucun lui-même.
- **Pare-feu allumé par un réglage imposé à Windows** (PC géré, modèle de sécurité) : MAUS ne l'annonce plus coupé quand seul le réglage local est sur « coupé ». Un réseau vraiment coupé reste signalé, et rien ne change sur Windows Famille.
- **Origine de l'image de Windows** : si MAUS n'a pas pu lire l'environnement de récupération (sans droits administrateur, par exemple), il dit « Indéterminé » et non plus « Conforme ».
- **PC géré par une organisation** : un serveur de mises à jour sans adresse, ou dont l'adresse est celle du PC lui-même, est maintenant signalé. MAUS conseille de voir avec le service informatique et ne corrige rien.
- **Audit sans droits administrateur** : les conseils sur les résultats web, Recall et les programmes au démarrage disent la même chose qu'avec les droits, y compris l'avertissement sur les instantanés de Recall supprimés. Pour les tâches planifiées, MAUS ne parle que de ce qu'il a pu lire.
- **Mises à jour** : quand vous avez marqué « voulu » le blocage des mises à jour automatiques, la carte Windows Update n'annonce plus que MAUS peut le retirer.
- **Machine virtuelle chiffrée par BitLocker** : MAUS explique comment garder sa clé et suspendre BitLocker avant de changer un réglage de démarrage.
- **Textes plus clairs** : ce que vous perdez en désactivant un programme au démarrage, les tâches planifiées, les événements des 30 derniers jours. Quand MAUS n'a pas vérifié ou mesuré quelque chose, il le dit simplement.
- **Pause de Windows Update : MAUS juge maintenant sa durée.** Cinq semaines au plus, le maximum que propose Windows : simple information, sans point retiré. Au-delà : conseil calme de reprendre les mises à jour, en orange. Plus de six mois (seuil choisi par MAUS) : en rouge, avec le conseil de les reprendre maintenant. Un PC géré par une organisation garde sa règle d'avant.
- Une durée de pause allongée par un outil, sans pause de plus de six mois en cours, est signalée en orange et non plus en rouge. Si votre pause ne dépasse pas cinq semaines, MAUS conseille seulement de remettre la durée prévue par Windows.
- Si la date de fin d'une pause est illisible, « Installation automatique des mises à jour » dit « Indéterminé » et non plus « Conforme ».
- **« Dernier correctif Windows installé » parle du correctif de sécurité du mois** : une mise à jour de .NET plus récente ne suffit plus à garder la ligne « Conforme ». Si MAUS ne reconnaît pas ce correctif avec certitude, il garde la date la plus récente et précise qu'elle peut être celle d'une autre mise à jour. Votre marque « C'est voulu » sur cette ligne tient maintenant d'un jour à l'autre.
- **Portable avec un utilitaire du constructeur** (Armoury Crate, Lenovo Vantage…), déjà en « Haute performance » ou en « Économie d'énergie » : le retour à « Utilisation normale » est proposé, mais n'est plus coché d'avance.
- **Économiseur d'énergie de Windows actif alors que le PC est branché** : le mode d'alimentation n'est plus dit « Conforme ». MAUS dit que l'économiseur est actif et où le désactiver, comme une simple information : c'est peut-être votre choix. Sur batterie, rien ne change.
- **Écran réglé sur la fréquence « Dynamique » de Windows 11**, où Windows passe de lui-même d'une fréquence à l'autre : MAUS reconnaît ce réglage et donne les deux fréquences. Si la plus haute est le maximum de l'écran, ou presque, c'est une simple information : il ne dit plus à tort que l'écran tourne en dessous. « Essayer la fréquence maximale » n'est plus proposé pour cet écran, car MAUS ne saurait pas remettre « Dynamique ». Pas encore vu sur un vrai écran réglé ainsi.
- « La batterie se vide vite » n'apparaît plus sur un PC fixe dont la « batterie » est un onduleur USB, ni quand Windows ne sait pas dire s'il y a une batterie. La mesure d'autonomie ne s'arrête plus à tort dans ce dernier cas.
- Après l'ajout d'un disque, la carte « Nouvelle pièce » dit pourquoi l'Explorateur ne le montre peut-être pas encore.
- **Pare-feu coupé par une ancienne stratégie** : quand elle est seule, elle coupe le réseau public en plus du réseau privé, et le constat cite maintenant les deux.
- « Pourquoi mon PC est lent ? » le dit quand une partie des programmes lancés avec Windows n'a pas pu être lue.
- L'Historique ne dit plus « Windows n'en tient pas compte » d'une correction en place que le dernier audit trouve conforme.
- **Un « voulu » posé ou retiré pendant un audit n'est plus oublié à la fin de cet audit.** MAUS le dit tout de suite, garde sa réponse affichée, puis relit ce seul point. Si l'audit est parti sans les droits administrateur, il dit que le choix compte à partir du prochain. Même chose pour le profil Game Bar et le choix du portable.
- Marquer « voulu » un point pendant que MAUS le corrige ne fait plus dire « Confirmé » à une correction qui n'a pas pris.
- Si le moteur administrateur s'arrête juste après un « voulu », MAUS le dit dans la page, sans fenêtre d'erreur. Le choix reste enregistré.
- **Aides pour voir, lire et écrire** : au démarrage, MAUS reconnaît des lecteurs d'écran, des loupes, des logiciels de dictée et d'aide à l'écriture (NVDA, JAWS, ZoomText, Fusion, SuperNova, Dragon, Read&Write, ClaroRead, Antidote, Grammarly). Il dit ce que l'on perd en les coupant et ne les coche pas d'avance, sauf si le programme n'existe plus.
- Pause de Windows Update : si une date de fin ne se lit pas, MAUS le dit, même quand une autre date, déjà passée, est lisible.
- **Sur un écran large, les constats et les corrections se rangent côte à côte**, sur deux à quatre colonnes, au lieu d'une seule à gauche. « Que se passe-t-il ? » garde la largeur des cartes de l'accueil : chaque bouton reste près de sa phrase.
- **Ce qui réveille le PC** : la liste des appareils autorisés à réveiller le PC s'affiche maintenant sans droits administrateur, avec les noms du Gestionnaire de périphériques. Avant, MAUS pouvait la dire « illisible » même avec ces droits : il ne la demandait pas de la bonne façon à Windows.
- **Les noms lus dans le Registre de Windows sont maintenant sous « Détails techniques »** : l'explication d'un constat est plus courte et ne dit que l'essentiel. Le rapport les garde.
- « Mon PC a planté » montre la liste des plantages tout de suite après l'avertissement ; les remarques et les pages de Microsoft viennent après.
- **MAUS dit si Windows peut ouvrir ses outils de réparation quand il ne démarre plus** (« Secours si Windows ne démarre plus », avec les droits administrateur). S'ils sont désactivés, il explique comment les remettre. Si rien d'autre n'est anormal, il ne met plus en doute l'origine de votre Windows pour cela.
- **MAUS nomme les pilotes que Windows a refusés, ou pourrait refuser**, depuis le dernier redémarrage, à cause de sa nouvelle règle sur les anciens pilotes, et dit où en chercher une version récente. Cette ligne n'apparaît qu'à partir de Windows 11 24H2.
- **MAUS signale les extensions qu'un logiciel ou un script impose à Edge ou à Chrome**, et que vous ne pouvez pas retirer depuis le navigateur. Il donne leurs identifiants et n'y touche pas.
- **Utilitaire du constructeur (Armoury Crate, Lenovo Vantage…)** : tant que vous n'avez rien choisi dans MAUS, il ne conseille plus le profil « Performance » de cet utilitaire. Il vous laisse choisir, comme pour le mode d'alimentation d'un portable.
- **Les boutons d'un constat passent à la ligne** quand l'affichage de Windows est agrandi. Avant, le premier pouvait sortir de la carte et ne plus se voir. Un titre de volet ou un libellé de bouton plus long que sa place passe aussi à la ligne, au lieu d'être coupé.
- **La marque « voulu » sur « Dernière recherche automatique de mises à jour » ne saute plus le lendemain.** Elle tient jusqu'à une nouvelle recherche de Windows, ou jusqu'à ce que son âge ait doublé.
- **Quand Windows refuse une lecture alors que MAUS a déjà les droits administrateur, MAUS le dit.** Il ne demande plus de le relancer en administrateur.
- **Un même plantage n'est plus compté à la fois comme écran bleu et comme arrêt brutal.** Plusieurs plantages rapprochés sont comptés chacun une fois, comme sur la page Suivi.
- **Cinq codes d'écran bleu de plus sont expliqués**, d'après les pages de Microsoft. Si vous avez gardé le bouton d'alimentation appuyé et que Windows l'a noté par un code, MAUS le dit, même dans le résumé « Je veux demander de l'aide » ; une seule fois et sans autre signe, ce n'est plus qu'une information. Si Windows ne trouve plus son disque au démarrage (0x7B), MAUS conseille aussi de remettre l'ancien réglage du BIOS, si vous l'avez changé depuis peu.
- **Les mots techniques d'un constat (TPM, BIOS, SFC…) sont aussi expliqués sous « Détails techniques »**, sans avoir à passer la souris dessus.
- La recherche et les filtres des Constats ne se confondent plus : MAUS ne propose plus de changer le filtre quand c'est la recherche qui ne trouve rien, et inversement. La recherche trouve aussi un constat réuni avec un autre sur la même carte.

### Quand Windows ne répond pas

Windows rend parfois une liste vide, sans erreur, à une question qui a toujours une réponse. MAUS ne la prend plus pour « aucun », « désactivé » ou « 0 » : il dit « indéterminé », et l'accueil n'annonce plus que tout a été vérifié.

- **Réglages et démarrage** : services, tâches planifiées, fonctionnalités facultatives de Windows (SMB 1, Recall, hyperviseur), exclusions de Microsoft Defender, points de restauration, barrettes sans référence, TRIM quand le type d'un disque est inconnu.
- **Sans droits administrateur**, les tâches lancées à l'ouverture de session et celles de Windows Update ne sont plus dites conformes sur une liste qui peut être partielle : MAUS nomme celles qu'il voit, sans parler des autres.
- **Réseau** : si Windows ne donne aucune carte réseau, MAUS demande à une seconde source avant de dire qu'aucune carte n'est connectée.
- **Écrans bleus** : MAUS compte aussi ceux dont Windows n'a gardé qu'une partie de l'enregistrement, ou rien du tout. Quand le code manque, il le dit au lieu d'écrire « aucun ».
- **Correctifs installés** : un correctif sans date lisible ne fait plus dire que Windows Update est en panne.
- **Réveils du PC en veille moderne** : MAUS dit qu'il ne les compte pas, au lieu d'écrire « 0 réveil(s) ».
- **La carte « Dernier audit » dit quand l'audit de la semaine s'est fait sans aller sur Internet** : les mises à jour en attente sont alors celles de la dernière recherche de Windows.
- **Batterie, puce TPM, débit réseau, charge de la carte graphique** : une mesure absente se dit, au lieu de « 0 » ou « aucune ». Un portable dont Windows ne dit pas s'il a une batterie est signalé.
- **Pilote graphique** : MAUS vérifie qu'aucune carte graphique n'est en erreur ou sans pilote avant de dire que chacune a le pilote de son fabricant.
- **Audit de la semaine** : quand MAUS ne voit aucune mise à jour facultative ni aucun pilote, il précise que ce résultat vient de la dernière recherche faite par Windows.
- **Tâches planifiées** : si Windows n'en donne pas la liste, MAUS le dit. Il n'écrit plus « aucune tâche ne réveille le PC » ni « tâches absentes ».
- **Applications au démarrage** : quand un dossier Démarrage ne peut pas être lu à cause d'une erreur du disque, MAUS donne la raison de Windows au lieu de demander les droits administrateur.
- L'icône de Sécurité Windows, ou celle d'un antivirus, n'est plus présentée comme la protection elle-même : ne plus la lancer au démarrage fait surtout perdre l'icône et ses alertes. MAUS ne propose toujours pas de la désactiver.
- **Un disque lu en partie n'est plus annoncé « non lu » sur l'accueil** : la carte écrit « Lu en partie », et le constat dit ce que Windows ne donne pas. « Le dossier du PC » écrit les valeurs lues ou, à défaut, « Indéterminé ».
- **Un audit fait pendant que l'écran est en veille** : Windows donne alors une liste de résolutions fausse. MAUS dit de refaire un audit, écran allumé, avant de parler de redémarrage ou de pilote graphique.

### Atelier

- **Bilan d'un relevé pendant un jeu** : MAUS ne dit « aucun signe de surchauffe » que d'une pièce dont il a lu la température et la limite pendant presque tout le relevé. Sinon, il nomme ce qui manque et donne la part vérifiée.
- **Charge combinée** : quand le test réussit, MAUS rappelle que la carte graphique n'a fait que des copies de mémoire. Pour l'éprouver, il faut aussi lancer le benchmark.
- **Mes résultats précédents** : les courbes de température maximale du processeur et de la carte graphique sont retirées. Elles mélangeaient des moments de repos et de jeu, et ne permettaient aucune conclusion. L'usure et la température des disques et la capacité de la batterie gardent leur courbe.
- **Fiche mémoire d'un Ryzen, canaux différents** : MAUS nomme les timings que les canaux n'ont pas tous pareil, avec la valeur de chacun ; il n'en comparait que quelques-uns, sans dire lesquels. Ceux que la carte mère trouve elle-même au démarrage (tPHYRDL, tPHYWRL, tPHYWRD) sont à part, sans alerte.
- **Profils des barrettes DDR5** : les délais sont comptés comme le demande la norme (un tRFC de 884 et non 885, par exemple), et une note prévient quand un profil XMP n'autorise pas la latence CL pour laquelle il est prévu : CPU-Z et ZenTimings peuvent alors en afficher une autre. Le tRC écrit par le fabricant est affiché tel quel, même s'il est plus court que la règle habituelle.
- **Un test de la mémoire vive de plusieurs heures**, en mode technicien : 1, 4 ou 8 heures au lieu d'un seul passage, pour vérifier un profil XMP ou EXPO, qui peut ne se tromper qu'après un long moment. Chaque passage essaie d'autres valeurs, et le test s'arrête à la fin de celui qui trouve une erreur. Le bilan complet garde un seul passage. Avant un test d'une heure ou plus sur un PC portable, MAUS dit de laisser le chargeur branché et l'écran ouvert.
- **Test cœur par cœur et programme Curve Optimizer** : sur un PC très occupé, un cœur sain pouvait être déclaré instable, ou figé, à cause d'un temps de repos mal calculé. C'est corrigé.
- **« Tout tester » dit où il en est** : « Étape 2 sur 4 · Mémoire vive ». Le test long du processeur dit aussi laquelle de ses deux parties tourne.
- **« Pourquoi mon PC est lent ? » nomme un programme qui occupe le processeur presque sans arrêt**, même s'il n'en prend qu'un cœur, et dit ce que c'est quand MAUS le connaît. MAUS le cite seulement si rien d'autre n'explique la lenteur, et ne propose pas de l'arrêter.
- **La fiche d'un « svchost.exe » nomme les services de Windows qu'il fait tourner**, et « Pourquoi mon PC est lent ? » les nomme aussi quand c'est lui le plus gourmand. Si MAUS n'est pas sûr que c'est bien le même processus, il n'en dit rien.
- Processus : la ligne choisie se lit bien dans les deux thèmes, et le titre « Lecture/écriture » n'est plus coupé.
- **Stockage : chaque dossier connu commence par une consigne** : « Ne pas toucher », « Windows s'en occupe » ou « À vous de voir ». Un dossier que MAUS ne connaît pas n'en a pas.
- **Stockage : le modèle d'intelligence artificielle de Chrome est expliqué**, il peut prendre jusqu'à 4 Go. Si vous le supprimez, Chrome peut le télécharger de nouveau tant que l'IA sur l'appareil reste activée dans ses paramètres.
- Stockage : MAUS ne dit plus que l'Assistant Stockage de Windows supprime « sans risque ». Il demande de lire ce qu'il propose avant de cocher. Si un fichier de la liste n'est plus là, « Emplacement » ouvre le dossier où il était.
- **Un onduleur n'est plus pris pour une batterie dans l'Atelier** : la mesure de l'autonomie n'est plus proposée sur un PC fixe, comme sur l'accueil. Un portable dont Windows ne décrit pas la batterie garde sa carte « Batterie ».
- **Mon PC : des profils XMP / EXPO que le BIOS empêche de lire sont dits « non lus »**, et non plus « aucun ».
- **Fiche mémoire (mode technicien)** : FCLK, UCLK et MCLK sur les Threadripper 7000 et 9000 et sur plusieurs portables Ryzen récents. Les valeurs que la source ne garantit pas sont affichées « à vérifier ».
- **Relevé pendant un jeu** : MAUS attend qu'il ait démarré avant de changer de langue. Il demande aussi avant de se fermer si le relevé démarre ou si son bilan n'est pas fini.
- **Portable** : si vous répondez « plus tard » à la question sur l'alimentation, elle ne revient plus après un changement de langue.
- La courbe d'usure d'un disque rappelle que certains SSD comptent à l'envers.

### Corrections et Historique

- **L'Historique se lit plus vite** : sous chaque correction, le chemin du registre et les valeurs sont repliés sous « Détails techniques ». En mode technicien, ils restent dépliés.
- **Historique et Suivi plus justes** : quand le dernier audit ne permet pas de savoir si une correction tient encore, MAUS le dit, au lieu d'écrire « en place » ou « n'est plus en place ». Après un changement de profil de jeu, le verrou d'enregistrement des jeux n'est plus dit retiré alors qu'il est encore là ; posé un jour et retiré un autre, il n'est plus dit « en place » dans les deux séances. Et si MAUS vous le propose de nouveau, il ne dit plus que Windows l'a défait alors que vous l'aviez retiré.
- **Le résultat d'une réparation de Windows reste lisible après le redémarrage** : la page Corrections garde les derniers messages de DISM et de SFC, avec leur date, pour les trois dernières réparations.
- **Pendant une réparation, la fenêtre dit depuis combien de minutes elle est en cours** et de quand date le dernier message de l'outil.
- Quand la liste des logiciels à mettre à jour est très longue, MAUS annonce le nombre vraiment lancé, et non le nombre coché.
- **Des gains plus justes** : réactiver le Mode Jeu, couper les captures ou rendre la Game Bar disponible dit maintenant ce que cela apporte. Pour les effets visuels, la ligne ne commence plus par « Gain : Gain », et réactiver le lissage des polices ne promet plus un Windows plus réactif.
- **« Désactiver les Widgets » prévient d'avance** que Windows peut refuser ce changement, même avec les droits administrateur : c'est le cas sur un Windows 11 25H2 (build 26200). MAUS vous le dit alors, et rien n'est changé.
- **« Annuler », cliqué pendant un travail, n'est plus perdu** : dans l'Historique, une annulation demandée pendant un audit, des corrections ou une autre annulation est gardée. MAUS le dit, puis pose sa question habituelle dès qu'il a fini : rien n'est annulé sans votre « Oui ». Seule la dernière demande est gardée ; elle est oubliée si vous quittez la page, refermez les droits, fermez MAUS ou redémarrez le PC depuis MAUS. Et si le journal n'a pas pu être relu en entier, MAUS dit que rien n'a été annulé, et comment réessayer.

### Suivi

- **Le carnet de santé suit aussi la place libre du disque de Windows.** À partir de trois relevés sur au moins 14 jours, il dit si elle a nettement baissé ou augmenté ; en cas de baisse, un bouton ouvre l'analyse du disque.
- **Les courbes du carnet de santé montrent ce qui s'est passé** : un trait marque vos notes, vos corrections, une pièce changée ou une nouvelle version de Windows. Passez la souris sur la courbe pour lire les dates, ou ouvrez la liste sous les courbes ; quand le jour exact n'est pas connu, MAUS dit « Entre le … et le … », et ne trace pas de trait si des mesures ont été prises entre ces deux dates. Il ne dit pas que l'un explique l'autre. S'il n'a pas pu lire vos corrections, la carte le dit.
- **Un onduleur n'est plus pris pour une batterie** dans le carnet de santé, ni dans « Le dossier du PC ».
- Un bouton qui mène à un constat conforme le montre vraiment : MAUS coche « Afficher aussi ce qui est conforme ».
- **L'audit de la semaine ne se programme plus depuis une clé USB ou une carte mémoire** (un lecteur que Windows dit amovible) : une fois la clé retirée, il ne se ferait plus. MAUS dit pourquoi, et qu'il faut d'abord installer MAUS sur le PC ; « Remettre en place » suit la même règle, et « Désactivé » reste toujours accepté. Depuis un autre dossier que Program Files ou celui du Microsoft Store, disque externe compris, la question prévient que l'audit ne se fera plus si ce dossier est déplacé ou supprimé.

### Rapport

- **Le rapport avant/après survit au redémarrage.** Quand une correction demande de redémarrer, MAUS retrouve ensuite les corrections du jour dans son journal et compare le PC avec l'audit d'avant la première. Le contrôle technique fait de même. Une correction faite par un autre compte du PC n'y entre pas ; sans audit complet du même jour, rien n'est comparé.
- **Une correction qui n'est plus en place est dite telle** dans le rapport, au lieu d'« Appliqué ».
- **Le score d'avant est écrit sous le nouveau** (« avant : 64/100 »), seulement quand les deux chiffres se comparent vraiment.
- Un rapport enregistré après un audit sans droits administrateur dit que des corrections du jour manquent peut-être, et comment les y mettre. Rien n'est demandé à Windows. Si le journal n'a pas pu être lu, il suffit d'enregistrer de nouveau : MAUS le relit.
- **« Afficher dans le dossier »** : après l'enregistrement d'un rapport ou du contrôle technique, un bouton ouvre l'Explorateur sur le fichier. S'il a été déplacé, MAUS ouvre le dossier où il était, ou dit qu'il ne le retrouve plus. Si MAUS est lancé en administrateur, il n'y a pas de bouton : la réponse donne l'emplacement.
- **Le rapport montre aussi les réparations de Windows faites et les mises à jour de logiciels lancées depuis le jour de l'audit**, dans une partie à part, après les corrections. Si l'une d'elles a fini après l'audit, il dit que ses constats datent d'avant. Pour les logiciels, il ne montre que les mises à jour lancées depuis l'ouverture de MAUS, et dit que MAUS n'en connaît pas le résultat.
- **Au bout de chaque ligne de module, le mot est écrit avec le nombre** (« Problème : 2 »), et plus seulement la couleur. Un lecteur d'écran peut passer d'un constat au suivant.
- « avant : N » n'est écrit sous les compteurs que si les deux audits ont vérifié les mêmes modules. Quand seul un choix fait dans MAUS explique une différence, le rapport, l'accueil, les Constats et Suivi le disent, au lieu d'un simple « aucun changement ».
- **À l'impression**, un titre ne reste plus seul en bas d'une page, et un module trop long pour une page commence sur la page en cours. À l'écran comme sur papier, un guillemet ou un deux-points reste avec son mot.
- **Un long emplacement de fichier reste dans sa carte.** Il sortait du bord sur le papier et, sur un téléphone, il obligeait à faire glisser la page de côté pour lire le rapport.

### Ce qui n'est plus compté comme un défaut

- **Une affaire de goût n'est pas un défaut.** Les animations, les ombres, la transparence, les Widgets, le bouton Vue des tâches et l'aperçu du Bureau ne retirent plus de point au score et ne sont plus dans les cartes de l'accueil. Leurs corrections restent sur la page Corrections, décochées. Le lissage des polices et les trois autres effets que MAUS conseille de garder restent signalés s'ils sont coupés.
- **Captures de jeu** : MAUS ne coche plus d'avance leur coupure parce que l'app Xbox n'est pas installée. Il ne les juge que si vous avez choisi vous-même le profil « je n'utilise ni l'app Xbox ni le Game Pass ». Même chose pour l'ouverture de la Game Bar par la manette. Changer de profil de jeu remet les cases de la page Corrections d'accord avec ce profil.
- **Alimentation** : « Utilisation normale » sur un PC fixe ordinaire et le démarrage rapide de Windows sont de simples informations. Un mode plus rapide reste proposé, décoché. MAUS dit que couper le démarrage rapide n'apporte aucun gain de vitesse et peut ralentir un peu l'allumage. « Économie d'énergie » et « Meilleure efficacité énergétique » restent signalés.
- **Portables** : si un utilitaire du constructeur (Armoury Crate, Lenovo Vantage…) peut régler le mode d'alimentation et que vous n'avez rien choisi dans MAUS, un mode différent est une simple information. Sur un portable Ryzen X3D à deux groupes de cœurs, MAUS ne propose plus « Meilleures performances » sur secteur tant que vous n'avez rien choisi : son intérêt reste à valider.
- Le profil « Joueur » de la page Corrections ne touche plus aux effets visuels : il règle la sécurité, la Game Bar et la carte graphique.
- Vos marques « voulu » déjà posées sur ces réglages restent valables ; leur bouton s'appelle maintenant « Retirer la marque ».
- **Votre score peut monter sans que votre PC ait changé.** MAUS le dit, et ne l'annonce pas comme une hausse.
- **Vos choix ne passent plus pour un changement du PC** : répondre à la question sur le portable ou choisir un profil de jeu n'est plus compté comme « aggravé » ou « amélioré » entre deux audits faits à partir de cette version.

### Un souci précis

- **« Un souci précis ? »** : ce bouton, sur le constat, à la fin d'une réparation et sur l'accueil d'un PC déjà testé, mène tout droit à la liste « Que se passe-t-il ? » (PC lent, démarrage long, plantage…).
- **La liste répond à quatre plaintes de plus** : une mise à jour de Windows qui ne s'installe pas, le son, le Bluetooth ou un appareil qui ne marche plus, un PC qui chauffe ou souffle fort, une batterie qui se vide vite (cette ligne n'apparaît que si le PC a une batterie).
- **« Mon PC est lent » dit par quoi commencer** : une seule action en tête, dans un ordre choisi par MAUS et annoncé comme tel.
- Pendant la minute de mesure, MAUS rappelle ce que le dernier test a vu et qui peut expliquer un PC lent : état des disques, place libre, disque dur, démarrage. Il donne l'heure du test et dit ce qui n'a pas été lu. Avec deux disques du même modèle, il dit lequel est en cause.
- Mémoire presque pleine : MAUS sépare les programmes réglés pour se lancer avec Windows, ceux qui sont installés à côté d'eux, et ceux que vous avez sans doute ouverts.
- MAUS le dit aussi : couper les réglages de vie privée ne rend pas le PC plus rapide.
- **À côté d'un numéro de mise à jour (KB…), un bouton « Lire la page de Microsoft »** l'ouvre dans votre navigateur. Dans le Suivi, la carte « Mon PC a planté » ouvre aussi les problèmes connus de votre version de Windows. MAUS ne lit pas ces pages : il ne sait pas si votre problème y figure.
- **« Je n'ai plus de place : par où commencer ? »**, dans l'Atelier, onglet Stockage : cinq endroits, du plus simple au plus délicat (Corbeille, Téléchargements, fichiers temporaires et ancienne version de Windows, vos plus gros fichiers, programmes installés). Chaque ligne dit d'abord ce que vous perdriez, puis la taille quand MAUS peut la lire ; un bouton ouvre l'endroit où vous décidez, ou lance l'analyse pour vos plus gros fichiers. MAUS ne supprime rien et ne promet aucun total. « Je n'ai plus de place sur le disque », dans « Un souci précis ? », y mène.

### Lire et entendre MAUS

- **Des lignes plus courtes** : les cartes des Constats et des Corrections ne dépassent plus une largeur facile à lire. Les plus petits textes grandissent un peu (de 11 à 12). Le risque, la note « peut revenir » et le conseil ne sont plus en italique.
- **Ctrl avec « + » ou « - »** change la taille de l'affichage, comme Ctrl + molette. « Taille de l'affichage » propose aussi 150 %.
- **Lecteur d'écran** : la touche H du Narrateur va de titre en titre ; les boutons qui se répètent (« Corriger », « C'est voulu », « Annuler »…) disent de quoi ils parlent ; « Détails techniques » est annoncé « développé » ou « réduit ».
- **Affichage à 150 %** : l'accueil complet, la page Stockage, la liste des modules et le classement du benchmark passent à la ligne au lieu de couper les mots.
- **Lecteur d'écran, suite** : « Détails techniques », « Plus de détails » et chaque séance de l'Historique disent de quoi ils parlent. L'avancement du test et des réparations peut être lu, et une recherche ou un filtre qui ne montre rien est annoncé.
- Le test du clavier et de la souris dit comment fermer sa fenêtre au clavier : Alt + F4.
- Les icônes de la vue « Par module » et les barres du processeur dans la liste des processus se voient mieux.

### Écrire à l'auteur

- **Sans compte GitHub** : « Demander de l'aide » a un bouton « Par e-mail, sans compte ». Il copie le résumé que vous avez relu et ouvre le site d'aide, où se trouve l'adresse. MAUS n'envoie rien lui-même. L'autre bouton s'appelle maintenant « Sur GitHub (compte nécessaire) ».
- Version du Microsoft Store : « À propos » a un bouton « Donner un avis sur le Store ». MAUS ne le demande jamais de lui-même.
- **Message d'erreur** : un bouton « Copier le texte » (ou Ctrl + C) copie l'erreur pour demander de l'aide. Votre nom d'utilisateur et le nom du PC sont masqués.
- **« À propos » dit quels dossiers MAUS laisse sur le PC** et ce qu'il faut faire avant de les supprimer. Deux boutons les montrent dans l'Explorateur.

### Documents et fabrication

- **[MAUS pour un technicien](docs/technicien.md)** : une page pour dépanner le PC de quelqu'un d'autre, de l'installation au rapport à remettre.
- **[Critères de la bêta](docs/criteres-beta.md)** : ce qu'elle doit réussir, les essais en vrai et leur résultat, et les défauts connus.
- **README** : la commande winget qui installe la version signée du Microsoft Store, et la limite des PC à processeur ARM (jamais essayé sur un vrai PC).
- **Pour qui veut modifier MAUS** : deux guides de plus, [écrire un essai](docs/guides/ecrire-un-essai.md) et [relire les pages en images](docs/guides/images-des-pages.md).
- **Chaque nouvel installateur est essayé sur des machines neuves de GitHub** ([essai-reparation.ps1](tools/essai-reparation.ps1)) : un programme ouvre le vrai MAUS, teste, répare, optimise et annule, puis relit chaque réglage dans Windows. Il vérifie aussi que cette version annule les corrections d'une version publiée avant elle, et qu'elle corrige quand la racine du disque de Windows a gardé les droits d'un formatage, là où la 0.9.0 refusait tout. Il refuse aussi le point de restauration, ferme MAUS, l'arrête d'un coup ou arrête son moteur seul en pleine correction : MAUS doit le dire, et tout doit s'annuler. Il impose un réglage du pare-feu et vide un journal de Windows : MAUS doit dire ce qu'il en est.

## 0.9.1 — 26/12/2026 — petite version de correction : sur certains PC, aucune correction n'était appliquée

Une petite version de correction, parue le même jour que la 0.9.0. Aucune vérification, aucune correction et aucun seuil ne change ; le moteur administrateur garde ses 31 opérations.

**Essais** : les tests automatiques passent (plus de 7 400). Le refus a été reproduit sur deux machines neuves de GitHub (Windows 11 et Windows Server) : avec les mêmes droits à la racine du disque, la 0.9.0 y refusait tout ; la version corrigée a appliqué les corrections conseillées, puis les a annulées, et un nouvel audit a retrouvé les valeurs d'origine. C'est l'outil en ligne de commande qui a servi, pas la fenêtre. Pas encore essayé sur un vrai PC qui avait ce défaut.

### Correction

- **« MAUS refuse d'y garder ses fichiers » : sur certains PC, toutes les corrections étaient refusées.** Avant de corriger, MAUS vérifie les droits des dossiers où il garde de quoi annuler. À la racine du disque de Windows (`C:\`), il comptait comme un danger le droit « Supprimer » donné aux utilisateurs du PC. C'est le formatage qui pose ce droit, et certains PC l'ont gardé. Or la racine d'un disque ne peut être ni supprimée, ni renommée, ni déplacée : ce droit n'y donne rien. MAUS ne le compte plus à cet endroit. Partout ailleurs, et pour tous les autres droits, le contrôle reste le même. Le défaut existait depuis la 0.8.6.
- **Un refus plus clair.** Quand un autre compte peut vraiment déplacer un dossier de Windows ou en changer les droits, MAUS refuse toujours, et il nomme maintenant ce compte. Pour le disque de Windows, il dit aussi le geste qui débloque, dans les propriétés de sécurité du disque.

## 0.9.0 — 26/12/2026 — trois nouvelles scènes à regarder dans le benchmark, et la santé des disques mieux lue

Trois nouvelles scènes entrent dans le benchmark, **à regarder seulement** : elles ne donnent pas de score. Les tests notés et leurs références n'ont pas changé : un score de la 0.8.9 se compare à un score de la 0.9.0. Le benchmark démarre plus vite et dit mieux pourquoi il s'est arrêté. Ailleurs, MAUS demande autrement à Windows la santé des disques durs et des SSD SATA, qu'il ne recevait pas. Le moteur administrateur garde ses 31 opérations.

**Le téléchargement est nettement plus gros que celui de la 0.8.9** (environ 170 Mo au lieu de 90) : les images des nouvelles scènes sont livrées avec MAUS.

**Essais** : les tests automatiques passent (plus de 7 400). Sur une machine neuve de GitHub, un installateur fabriqué à partir du même code a été posé par-dessus la 0.8.9 : MAUS s'est ouvert, les données de l'utilisateur étaient toujours là, et la désinstallation a marché. Sur le PC du porteur (GeForce RTX 2080 Ti), les tests notés, calculés hors écran, donnent les mêmes images que la 0.8.9, à la même vitesse (à 3 % près) ; les trois nouvelles scènes ont été regardées en entier et en plein écran, les 23 et 24/12. La ville a été refaite depuis : sa nouvelle version n'a été vue qu'en images, hors écran. En « 720p léger », les trois scènes ont aussi été calculées par la petite puce graphique AMD d'un Ryzen 9 9900X3D. **Pas encore essayé sur un vrai PC** avec cette version : le bouton « Voir les nouvelles scènes » ; ces scènes sur une carte AMD dédiée, une carte Intel ou un portable ; un benchmark arrêté par une mise en veille, une mémoire pleine ou un pilote manquant ; la santé d'un vrai disque dur ou d'un vrai SSD SATA ; Resizable BAR sur une vraie carte AMD ou Intel Arc. Ce qui restait à essayer avec la 0.8.9 l'est toujours.

### Le benchmark

- **« Voir les nouvelles scènes »** : ce bouton de la page Benchmark montre en plein écran la Terre vue de l'orbite, une aube en montagne et une ville sous la pluie, l'une après l'autre. Comptez environ cinq minutes ; Échap arrête tout. C'est une démonstration : pas de score, et rien n'est ajouté à l'historique.
- **Elles sont faites pour être lourdes.** Avec une puce graphique intégrée ou une carte de moins de 3 Go, choisissez d'abord « 720p léger » ; l'image peut quand même saccader. L'arrêt de sécurité sur la chaleur est le même que pour les tests notés.
- **La Terre** est dessinée à partir d'images de la NASA. **La montagne** reprend le vrai relief du massif de l'Everest.
- **La ville** : ses briques, son béton, son bitume, son crépi et sa tôle partent de vraies photos libres de droits (Poly Haven, CC0), usés et salis selon l'endroit. La chaussée a des trous pleins d'eau et des déchets, et tout ce qui est mouillé reflète la rue. Ces reflets sont calculés par des rayons lancés avec les unités de calcul ordinaires de la carte, sans ses unités dédiées au lancer de rayons. En « 720p léger », le reflet du sol est une image plus simple, sans rayons.
- **Le benchmark démarre plus vite.** Ses programmes pour la carte graphique (shaders) sont préparés en fabriquant MAUS, au lieu d'être compilés sur votre PC ; avec « Toutes les fonctionnalités », ils l'étaient à chaque passe. Il reste la préparation faite par le pilote de la carte, répartie sur plusieurs cœurs avec DirectX 12 ; pour les nouvelles scènes, elle peut être longue la première fois, et l'écran le dit. Sur un PC lent, Windows ne devrait plus afficher « Ne répond pas » pendant un chargement.
- **Il dit pourquoi il s'est arrêté**, et garde les tests déjà finis :
  - PC mis en veille pendant une mesure ou une démonstration : MAUS le dit et propose de relancer, au lieu de parler de température. Le test interrompu n'est pas compté. Après une veille pendant le chargement ou la mise en route d'une scène, la passe reprend : MAUS attend seulement que la température soit relue ;
  - mémoire pleine : MAUS le dit et conseille de fermer des programmes ou de choisir une résolution plus basse, aussi pendant une démonstration.
- **Il vérifie avant de commencer**, et la page dit quoi faire :
  - aucune carte graphique utilisable (pilote manquant, par exemple) : MAUS conseille d'installer le pilote de la carte. Avant, il pouvait donner un score qui était celui du processeur ;
  - images du benchmark manquantes ou abîmées : elles sont contrôlées avant de commencer, au lieu d'arrêter une passe au milieu.
- **La durée annoncée est calculée** d'après les tests choisis, sur la page comme sur l'écran de présentation.
- **Comparer deux résultats** : MAUS rappelle qu'un écart de quelques pour cent d'une mesure à l'autre est normal.
- **Lecteur d'écran** : les tuiles du benchmark disent leur score, et les boutons « Comparer à la dernière » et « Corriger » disent de quoi il s'agit.
- **La touche « é »** éblouit l'écran pendant une scène : une image blanche d'un coup, puis la vue revient en une seconde et demie. **N'y touchez pas si les éclairs de lumière vous gênent.** Pendant une vraie mesure, elle n'agit qu'au tout début de chaque scène, avant la mesure : le score n'en dépend pas.
- **Plus de shaders compilés dans votre profil.** Le dossier `%LOCALAPPDATA%\MAUS\bench-shaders` des versions précédentes est vidé à la première passe enregistrée, puis retiré s'il ne contient rien d'autre.

### Disques et cartes graphiques

- **Santé d'un disque dur ou d'un SSD SATA** : avec les droits administrateur, MAUS lit les erreurs, la température, les heures et l'usure que Windows tient pour ces disques. Il les demande maintenant disque par disque : la question posée jusqu'à la 0.8.9 reste sans réponse sous Windows 11.
  - Une seule erreur de lecture que le disque n'a pas pu corriger suffit à conseiller de sauvegarder et de prévoir son remplacement.
  - L'usure donnée par Windows est toujours écrite avec sa réserve, car certains SSD comptent à l'envers ; haute, elle n'est qu'une information.
  - Quand le disque ne donne pas ses erreurs de lecture, ou un SSD son usure, MAUS les dit « non lues », jamais « bonnes ». Sans le nombre d'erreurs de lecture, le constat reste indéterminé.
  - Pour un SSD NVMe dont le journal de santé est lu, rien ne change.
- **Resizable BAR sur une carte AMD ou Intel Arc** : MAUS lit la taille réelle de la fenêtre mémoire de la carte et sait de nouveau dire s'il est actif ou non. Dans un boîtier externe (Thunderbolt ou USB4), un Resizable BAR inactif n'est qu'une information, sans conseil de BIOS.
- **De nouveaux signalements sont possibles sans que votre PC ait changé**, et le score de santé peut bouger : un disque avec des erreurs de lecture passe en rouge, un Resizable BAR inactif en bleu.
- **Pilotes graphiques** : la liste livrée avec MAUS a été relue le 26/12/2026 sur les pages des fabricants ; aucune version n'a changé depuis la 0.8.9. Les NVIDIA Quadro M, P et GV sont maintenant comparées à leur propre pilote (582.99, du 21/10/2026), et non plus à celui des GeForce : MAUS pouvait leur dire « à jour » à tort.

### Documents et fabrication

- **Documents** : des guides pour modifier MAUS (`docs/guides`) et la marche à suivre de l'entretien mensuel (`docs/entretien.md`).
- **Fabrication** : les shaders sont compilés en fabriquant MAUS (`tools/ShaderPack`) ; la première compilation prend donc plusieurs minutes de plus.

## 0.8.9 — 23/12/2026 — la version corrigée : plusieurs centaines de corrections, dans toutes les pages

Pas de grande nouveauté : MAUS a été relu en entier par Claude (une IA d'Anthropic), page par page et contrôle par contrôle, et ce qui était faux, flou ou coupé a été corrigé. Trois idées reviennent partout : MAUS n'affirme que ce qu'il a lu, il dit ce qui s'est passé quand quelque chose échoue, et le même problème n'est compté qu'une fois. Si vous venez de la 0.8.8, les corrections de la 0.8.8.1 sont comprises. Le moteur administrateur garde ses 31 opérations.

**Essais** : les tests automatiques passent (plus de 6 800). Le 23/12, cette version a été essayée sur le PC du porteur par l'accueil simple : un test, une optimisation avec les droits administrateur (l'identifiant de publicité), le point de restauration et la vérification, puis l'annulation depuis l'Historique ; les deux valeurs d'origine sont revenues. L'audit sans droits administrateur et l'analyse d'un dossier du disque y ont tourné aussi ; la ligne de commande et le lancement direct du moteur y avaient été essayés avec les droits administrateur le 21/12, avant la plupart de ces corrections. Sur le même PC (Ryzen 9 9900X3D, DDR5), la lecture détaillée de la mémoire a été comparée à ZenTimings : timings en cours, horloges et tensions identiques. Les pages ont été regardées en images, hors écran. **Pas encore essayé sur un vrai PC** avec cette version : le bouton « Réparer » de l'accueil, plusieurs corrections à la fois, la réparation de Windows (DISM puis SFC), les actions sur le pilote graphique, un portable, un PC géré, un compte standard, un vrai dossier OneDrive, un lecteur d'écran, et la plupart des matériels cités plus bas.

### Ce que vous remarquerez d'abord

- **Vos marques « voulu » reviennent.** Celles que la 0.8.8.1 ne reconnaissait plus, parce qu'un texte avait changé, valent de nouveau si le réglage est resté le même. Celles posées avec la 0.8.8.1 valent aussi.
- **Une marque tient quand un chiffre bouge un peu** (place libre, usure d'un disque, indice de fiabilité, bridage du processeur, Wi-Fi), et tombe si la situation s'aggrave nettement. Pour ces constats, une marque plus ancienne peut être à poser une dernière fois.
- **Le score a changé d'échelle : un même PC peut avoir un autre score qu'avant**, plus haut ou plus bas.
  - Un disque que Windows ou le SSD dit défaillant limite le score à 49 sur 100 ; les erreurs de données d'un SSD NVMe comptent maintenant.
  - La place libre n'est plus comptée deux fois, et l'âge du BIOS ne retire plus de point.
  - La courbe repart de cette version. Sur l'accueil, une hausse ou une baisse n'est annoncée qu'entre deux audits faits par la même version de MAUS, avec autant de contrôles non lus.
- **De nouveaux signalements sont possibles sans que votre PC ait changé** : voir « Des vérifications plus larges ».
- **Ce qui a changé de nom** :
  - « Tester mon PC » ne désigne plus que le grand bouton de l'accueil ; les tests poussés de l'Atelier s'appellent « Tester le matériel » ;
  - « Créer une image à partager » devient « Créer la carte de mon PC » ;
  - le module 11 s'appelle « Santé du matériel » ; « Demande de confirmation de l'UAC » devient « Demande d'autorisation de Windows (UAC) » ;
  - une correction défaite depuis est dite « n'est plus en place » ; dans l'Historique, une séance est « annulable » au lieu d'« active » ; les modules sont cités par leur nom, plus par un code comme « M05 ».
- **Ce qui a changé de place** : le réglage de l'audit de la semaine est aussi dans Paramètres, onglet « Comportement » ; « Mon PC a planté » est la première carte de la page Suivi ; en mode technicien, « Redémarrer l'Explorateur » est sur l'accueil.
- **À vérifier de votre côté** :
  - si vous n'aviez jamais choisi de langue, MAUS s'ouvre maintenant dans la langue d'affichage de Windows, et non dans celle du format des dates : les marques posées dans une autre langue sont alors à refaire ;
  - si vous relisez l'export CSV des constats avec un autre outil, son séparateur suit maintenant le format régional de Windows (virgule ou point-virgule).

### Accueil simple

- **« Votre PC va bien » seulement si tout a été vérifié.** Sinon, MAUS écrit « Rien à réparer dans ce que MAUS a pu vérifier », et « Vérifier aussi ces points » refait le test avec votre autorisation, sans rien modifier.
- **Un problème grave que MAUS ne corrige pas d'office** est nommé en haut, sous « À faire vous-même en priorité », avec le premier geste à faire (sauvegarder, pour un disque).
- **« À faire vous-même »** montre l'état constaté, l'état attendu et le bouton qui ouvre la bonne page. Quand MAUS a une correction, « Voir la correction » y mène ; rien n'est appliqué sans votre accord. Ce que MAUS ne sait pas corriger seul (fin de support de Windows, définitions de Defender trop anciennes) n'est plus annoncé comme réparable.
- **Un problème, une ligne** : vu par deux contrôles (mises à jour bloquées, Secure Boot), il n'est montré et compté qu'une fois, de l'accueil au rapport. Le bouton d'une carte et la feuille qu'il ouvre annoncent le même nombre de corrections. La feuille dit pourquoi chacune est proposée et ce qu'elle peut changer pour vous ; si elle en compte plus que la carte n'a de lignes, elle l'explique : un même point peut demander plusieurs corrections.
- **À la fin**, chaque correction en échec ou sans effet est nommée avec sa raison, et le redémarrage à faire est rappelé. « Voir ce qu'il reste », l'annulation et un rapport avant et après sont à portée de main.
- **Pendant le test**, chaque étape se coche dès qu'elle est finie, et MAUS dit quand il attend la réponse de Windows Update ou votre autorisation. Sans droits administrateur, le test peut finir plus vite : MAUS n'interroge plus BitLocker, car Windows refuse toujours de répondre dans ce cas.
- **« Envie d'aller plus loin ? »** : après un premier test, une carte présente les autres outils et porte le bouton « Plus d'outils ». Elle laisse la place tant qu'il reste, à l'écran, des corrections à faire ou un problème urgent.

### Corrections, annulation et Historique

- **Correction interrompue** (panne de courant, arrêt du PC) : MAUS la nomme après l'audit et dit quel bouton la vérifie.
- **Fermer MAUS pendant des corrections** : la correction commencée va au bout, les suivantes ne sont pas faites, et la question le dit exactement. Pendant un test, un relevé ou un benchmark, MAUS demande aussi avant de se fermer.
- **« Annuler »** dit s'il faut redémarrer, rouvrir la session ou relancer l'Explorateur. « Tout annuler » laisse de côté les valeurs que vous avez changées vous-même depuis.
- **Page Historique** : la liste s'ouvre d'elle-même dès que les droits sont ouverts ; sans droits, un bouton « Voir mes corrections » les demande. Une liste vide ou illisible n'est plus présentée comme « rien n'a été modifié ».
- **« En place », « n'est plus en place », « non contrôlée »** : MAUS ne le dit que si un audit l'a vraiment relu, et une correction que vous avez annulée n'est plus dite défaite par Windows.
- **Page Corrections** : chaque carte dit d'abord si la correction est recommandée ou au choix. Les corrections repliées ne sont plus toutes dites « facultatives » : MAUS compte celles qui répondent à un problème.
- **Demande d'autorisation de Windows (UAC)** : si l'UAC et sa demande sont tous les deux coupés, MAUS dit qu'il faut les deux corrections pour que Windows demande de nouveau votre accord.
- **Des titres en français courant**, par exemple « Réactiver un service de Windows : son ». Le nom technique reste dans les détails.
- **Couper un antivirus, un gestionnaire de mots de passe ou un VPN au démarrage** demande toujours une confirmation de plus. MAUS ne le coche pas d'avance, sauf si le programme n'existe plus.
- **Compte d'un autre administrateur** : MAUS ne juge plus les réglages du profil de ce compte à la place des vôtres ; ils sont en gris, avec la raison. Les réglages communs au PC restent vérifiés.

### Des vérifications plus larges

- **Démarrage** : MAUS regarde aussi les dossiers Démarrage (programmes et scripts), les commandes lancées par les tâches planifiées et les programmes imposés par une stratégie. Un programme sans signature mais désactivé ne compte plus.
- **Disques** : une panne annoncée par le disque lui-même s'affiche en rouge, avec la sauvegarde en premier conseil. « Réponses trop tardives d'un disque » est un nouveau constat, et deux disques du même modèle se distinguent.
- **Sécurité** : MAUS signale aussi le Bureau à distance ouvert par un réglage imposé à Windows (une stratégie), le mot de passe d'ouverture automatique resté enregistré, davantage d'exclusions trop larges de Microsoft Defender, ses protections en partie coupées et les sites redirigés par le fichier hosts.
- **Programme qui porte le nom d'un composant de Windows** sans être à sa place : la liste des processus le dit et conseille une analyse avec votre antivirus.
- **Sauvegarde** : six logiciels de sauvegarde de plus sont reconnus. MAUS le dit en information, car il ne peut pas lire la date de la dernière copie.

### Ce que MAUS n'affirme plus à tort

- **« Indéterminé » au lieu d'un verdict** quand Windows refuse une lecture ou ne répond pas, par exemple pour la sauvegarde de vos fichiers ou les réglages imposés à Windows. Un journal de Windows vidé ou trop récent ne donne plus un vert.
- **Plus de vert sur une promesse** : les résultats web de la recherche sont dits « probablement désactivés » quand MAUS ne peut pas le relire, et la tension de la mémoire, déclarée par le BIOS et non mesurée, est une simple information. Un disque dur est dit « sain selon Windows », et MAUS précise que ses secteurs abîmés ne sont pas lus.
- **De simples informations désormais** : BIOS de plus de 12 mois, écran à 90 % ou plus de sa fréquence maximale, arrêt forcé au bouton isolé, exclusions de Defender derrière un autre antivirus, historique des activités à partir de Windows 11 24H2.
- **Moins d'alertes à tort** : microcode des Core i5 de bureau sans K de 13e et 14e génération (qu'Intel dit non touchés), ajout d'une barrette sur un processeur à un seul canal, « image de Windows modifiée » sans signe sûr, machines virtuelles.
- **Alimentation** : sur un PC fixe, « Utilisation normale » avec « Meilleures performances » vaut « Haute performance ». MAUS dit franchement que vous ne remarquerez peut-être aucune différence avec un mode plus rapide.
- **Des conseils sans jargon** : une vingtaine citaient des noms du Registre ; ils disent où aller dans Windows. MAUS n'annonce une correction que s'il peut la faire, jamais sur un PC géré par une organisation.
- **Resizable BAR sur une carte AMD ou Intel Arc** : MAUS pouvait le dire inactif, et conseiller d'aller dans le BIOS, alors qu'il était actif, car Windows ne lui montre pas les fenêtres mémoire de 4 Go et plus. Il dit maintenant qu'il ne sait pas. Pour une GeForce, la réponse vient de son pilote et reste juste. La vraie lecture viendra dans une prochaine version.
- **Usure, erreurs et température d'un disque dur ou d'un SSD SATA** : MAUS disait que le disque ne donne pas ces compteurs. C'est la question qu'il pose à Windows qui reste sans réponse, même avec les droits administrateur : il dit maintenant qu'il ne les a pas reçus, et que cela ne dit rien de l'état du disque. Il ne conseille plus de relancer avec ces droits pour les lire. Leur lecture sera corrigée dans une prochaine version. Un SSD NVMe n'est en général pas concerné : MAUS lit son journal de santé, sauf derrière un contrôleur RAID (Intel RST ou VMD) ou dans un boîtier USB.
- **BitLocker** : si Windows ne répond rien sur le disque du système, MAUS ne dit plus « aucun volume chiffrable trouvé » et garde le rappel de noter sa clé de récupération avant une mise à jour du BIOS.

### Mises à jour, BIOS et réparation de Windows

- **PC démarré en mode BIOS hérité (CSM)** : MAUS ne conseille plus un réglage qui empêcherait ce Windows de démarrer. Avant de toucher à Secure Boot ou à Resizable BAR, il rappelle de noter sa clé de récupération BitLocker.
- **Certificats Secure Boot 2023** : ce que cela change pour vous vient d'abord. MAUS reconnaît une attente de redémarrage, une attente due à BitLocker et une pause décidée par Microsoft pour votre modèle. S'il faut installer un BIOS, il rappelle d'abord la clé de récupération BitLocker.
- **Nouvelle version de Windows** : la 26H2 est conseillée aux PC en 24H2 et 25H2, sauf si Microsoft la retient pour votre PC. MAUS dit quand un réglage garde le PC sur une ancienne version.
- **Réparer les fichiers de Windows** : la fenêtre de suivi peut être fermée et rouverte, le PC ne se met pas en veille tout seul, et les derniers messages de DISM et de SFC restent lisibles à la fin.
- **Audit de la semaine** : interrompu, incomplet ou désactivé dans Windows, il est dit comme tel. Son alerte ne se pose plus par-dessus un jeu, un film ou une présentation.

### Atelier, tests et benchmark

- **Pas de coche verte sans preuve** : un test arrêté, partiel ou qui n'a rien pu lire est dit « incomplet ». Une erreur matérielle notée par Windows pendant le test compte, et la pièce à vérifier est nommée (processeur, mémoire, carte ou câble).
- **Arrêt sur la chaleur** : quand la température est lue, un test s'arrête aussi si le processeur reste 10 minutes à sa limite, une durée choisie par MAUS. Cela vaut maintenant pour tous les Ryzen de bureau sortis depuis 2018 dont AMD publie la limite. MAUS prévient quand il ne lit pas de seuil pour la carte graphique.
- **Charge du processeur** : MAUS compte le temps où le processeur est occupé, sans le gonfler quand il accélère. Les pourcentages peuvent être un peu différents d'avant.
- **Tests comparés seulement entre semblables** : même durée et même alimentation pour le processeur, sous la limite de température pour le refroidissement. Les anciens résultats, sans ces détails, sont gardés mais plus comparés.
- **Les mesures ne se faussent plus entre elles** : benchmark, analyse du disque, latence et tests de charge attendent leur tour.
- **« Pourquoi mon PC est lent ? »** additionne les processus d'un même programme, juge chaque disque et chaque carte graphique à part, et dit quand une mesure a manqué.
- **Clé USB** : MAUS dit quelle part a été testée. **Batterie** : l'autonomie est donnée en fourchette. **Connexion** : une seule réponse perdue n'accuse plus personne.
- **Espace du disque** : l'analyse va plus vite, entre dans les dossiers OneDrive gardés sur le PC sans rien faire télécharger, et compare la place comptée à celle que Windows dit occupée.
- **Benchmark** : ni les scènes ni l'échelle des points ne changent. Une panne donne sa vraie raison, une passe sur batterie ou interrompue le dit, et un changement de pièce est noté.
- **Carte graphique et mémoire** : beaucoup de cartes AMD et de puces Intel sont mieux reconnues, et leur pilote est comparé au bon. En mode technicien, la fiche mémoire des Ryzen dit pourquoi une valeur manque. Les versions de pilotes de référence ont été relues le 23/12/2026 sur les pages des fabricants : une seule a changé depuis la 0.8.8, celle des puces Intel de 7e à 10e génération (31.0.101.2146, sortie le 22/12).

### Page Suivi

- **« Qu'est-ce qui a changé ? »** compare d'office vos deux derniers audits lancés à la main, nomme aussi les pièces ajoutées ou retirées, et rappelle quand un verdict a pu changer avec MAUS plutôt qu'avec le PC.
- **Comparer plus loin** : en plus des 12 derniers audits, MAUS garde le dernier de chaque mois pendant 12 mois, et 13 audits de la semaine. Tout reste sur votre PC.
- **Carnet de santé** : il dit si les démarrages sont devenus plus courts ou plus longs, avec leurs dates, sans en donner la cause.
- Un écran, un disque ou une carte ne montre plus les résultats d'un autre au nom proche.

### Rapports et vie privée

- **Rapport HTML** : « À traiter » vient juste après le score, et le chemin complet pour annuler une correction y est écrit. Un constat marqué « voulu » reste signalé comme tel.
- **Contrôle technique** : le dernier audit, les tests avec leur date et les corrections faites, sur une seule page.
- **Noms masqués** : les textes disent exactement ce que MAUS retire quand il le reconnaît (nom et identifiant du compte, nom du PC) et ce qui peut rester, comme un nom donné à un appareil. Relisez avant de partager.

### Moteur administrateur et ligne de commande

- **Moteur** : ses contrôles sont plus stricts. Si Windows ne met pas en place une protection indispensable, MAUS n'ouvre pas les droits administrateur, dit pourquoi et reste en mode limité ; ouvert « en tant qu'administrateur », il le dit et se ferme.
- **Ligne de commande** : même règle, avec le code de sortie 11. Ctrl+C pendant une correction dit ce qui a été fait et ce qui ne l'a pas été. Le rapport texte donne le score, et `--help` ce qui est masqué.

### Affichage, accessibilité et langues

- **Petits écrans et affichage agrandi** : les fenêtres tiennent dans l'écran et leurs boutons restent visibles. « Constaté » et « Attendu » se lisent sous le titre de chaque constat, et les valeurs attendues n'ont presque plus de chiffres internes de Windows.
- **Thème clair** : les boutons grisés et ceux posés sur une carte grise se voient mieux.
- **Lecteur d'écran et clavier** : la fin d'un test, d'une correction ou d'une réparation est annoncée en une phrase ; l'élément choisi au clavier se voit mieux. Les contrastes sont corrigés en thème sombre et en contraste élevé.
- **Langues** : textes relus dans les cinq langues avec Claude, et noms des pages et des outils de Windows accordés à ceux que Windows affiche. Les quatre traductions n'ont toujours pas été relues par des personnes dont c'est la langue.

### Documents et fabrication

- **Documents** remis d'accord avec cette version. Les modèles de tickets de GitHub sont en français et en anglais, et le texte de la licence Apache 2.0 est livré avec MAUS.
- **Fabrication** : Inno Setup 7.1.1 pour l'installateur, CodeQL 4.39.7.

## 0.8.8.1 — 21/12/2026 — petite version de correction : des lignes de l'accueil se lisaient à l'envers

Une petite version de correction, publiée seulement sur GitHub le 21/12/2026 ; winget et le Microsoft Store restent à la 0.8.8. Cette version ne change aucune vérification, aucune correction, aucun seuil : seulement ce qui est écrit à l'écran et dans les documents. Une contrepartie : certains constats marqués « voulu » sont à marquer de nouveau (voir plus bas).

**Essais** : les 4 009 tests automatiques passent (341 pour l'application, 3 668 pour le cœur). La carte de l'accueil a été regardée en image, hors écran. Pas essayé sur un vrai PC.

### Correction

- **Des constats qui pouvaient se lire à l'envers.** Le titre d'un constat disait le but visé, par exemple « Identifiant de publicité désactivé ». Posé seul sous « À optimiser », il se lisait comme l'état actuel, comme si MAUS conseillait d'activer la publicité personnalisée, alors qu'il propose de la couper. Merci à la personne qui l'a signalé. Deux changements :
  - **76 titres de constats portent maintenant un nom neutre**, dans les cinq langues : « Identifiant de publicité », « Mode Jeu », « Démarrage rapide de Windows », « Liste de blocage des pilotes vulnérables »… L'état est dit par la ligne « Constaté : … · Attendu : … », comme avant dans l'interface complète et les rapports.
  - **Sur l'accueil simple**, chaque ligne de « À réparer » et « À optimiser » dit ce que MAUS va faire (« Couper l'identifiant de publicité ») dès que la correction est préparée. Avant l'autorisation, quand MAUS ne connaît pas encore ses corrections, la ligne donne le nom du constat, puis l'état constaté et l'état attendu (« Constaté : activé · Attendu : désactivé »). Elle garde ensuite cette forme quand la correction n'a pas de titre court (cinq réglages de confidentialité) ou quand il en faut plusieurs.
- **Trois autres textes qui pouvaient se lire de travers**, trouvés en faisant relire par Claude (une IA d'Anthropic) tous les textes des réparations et des optimisations, dans les cinq langues :
  - une règle de réglage non respectée dont la valeur n'existe pas dans le registre affichait « Constaté : absente », qui se comprenait « déjà retiré » ; elle affiche « Constaté : réglage de Windows par défaut » ;
  - le constat « Atténuations Spectre et Meltdown non désactivées » (double négation) s'appelle « Atténuations Spectre et Meltdown » ;
  - la correction « Télécharger les mises à jour depuis Microsoft uniquement (sans pair-à-pair) » s'appelle « Ne plus échanger les mises à jour avec d'autres PC (pair-à-pair) » : elle ne télécharge rien.
- **Contrepartie pour vos constats marqués « voulu »** : une marque ne tient que si le texte de « Constaté » est le même, mot pour mot. Là où cette version change ce texte, le constat est signalé une fois de plus et sa correction, s'il en a une, est de nouveau proposée, souvent cochée d'avance. Cela touche dix réglages de confidentialité et d'effets visuels dont la valeur n'existe pas dans le registre et, en anglais et en espagnol, d'autres constats dont la traduction a changé. Si c'est toujours voulu, marquez-le de nouveau avant d'appliquer des corrections.

### Textes

- La phrase de présentation dit maintenant que l'auteur de MAUS est technicien de maintenance en informatique : dans « À propos », au pied du rapport, dans le README et dans les textes prévus pour le Store.
- Les traductions n'ont toujours pas été relues par des personnes dont c'est la langue.

### Documents et fabrication

- **Documents** relus contre le code et corrigés : README, politique de confidentialité (`PRIVACY`), `SECURITY.md`, licences des composants, document de sécurité, guide du paquet du Store et modèles de tickets.
- **CodeQL** (l'analyse de sécurité du code sur GitHub) passe en 4.39.6, la mise à jour proposée par Dependabot.

## 0.8.8 — 16/12/2026 — le nouvel accueil simple

Publiée sur GitHub et sur winget le 16/12/2026, puis sur le Microsoft Store le 19/12/2026.

**Essais** : ces changements passent les tests automatiques (plus de 4 000). La vérification des pilotes graphiques a tourné sur un vrai PC ; la plupart des autres nouveautés n'y ont pas encore été essayées (test du processeur jusqu'à sa limite sur un Ryzen 9000, test de la mémoire, charge combinée avec une carte pleine, fenêtre de confirmation du moteur avec une autre fenêtre par-dessus, fiches mémoire et carte graphique sur des cartes NVIDIA, AMD et Intel, mode technicien activé et désactivé à chaud, carte « MAUS a 3 mois » et ses confettis à l'écran, image à partager enregistrée, copiée et collée dans un autre programme, nouvel accueil simple : test, réparation en un bouton, annulation, animations à l'écran).

### Nouvel accueil simple : « Tester mon PC »
- **Un seul grand bouton, « Tester mon PC »**. Le test ne change aucun réglage ; l'écran montre ses cinq étapes (Windows et ses mises à jour, le démarrage, les disques, la sécurité, le matériel), avec un bouton « Arrêter » tant que c'est possible.
- **Un constat en une phrase**, avec le score, puis deux cartes : **« À réparer »** (ce qui ne va pas) et **« À optimiser »** (ça marche, mais ça peut aller un peu mieux), chacune avec un seul bouton. Ce que MAUS ne fait pas seul est rangé à part, « à faire vous-même », avec la raison et ce que vous pouvez faire ; certains de ces points ont aussi une correction, à cocher vous-même dans l'onglet Corrections.
- **Rien n'est modifié sans votre accord** : avant toute réparation, une feuille liste chaque changement, déjà coché, avec la mention « annulable » quand il l'est ; MAUS essaie d'abord de créer un point de restauration de Windows et vous prévient s'il n'y arrive pas. Cette feuille est la seule confirmation : elle porte donc aussi l'avertissement de chaque correction qui en a un, le moment où son effet sera complet (après un redémarrage, par exemple), l'avis sur les stratégies de Windows et le rappel légal ; la fenêtre « Appliquer les corrections ? » n'est pas montrée une seconde fois. Dans l'onglet Corrections, cette fenêtre reste comme avant, et les questions que le moteur pose lui-même pour une action sensible restent aussi. À la fin : « Refaire le test » et, quand c'est possible, « Annuler ces réparations ».
- **Plus de question à l'ouverture, en mode simple** : MAUS ne demande plus « mode limité ou toutes les fonctionnalités » à l'ouverture, ni sur l'écran du premier lancement (il garde les avertissements, avec « Continuer » à la place des deux choix), ni dans la fenêtre qui suivait l'accueil. Ouvert normalement, MAUS démarre en mode limité, sans fenêtre d'autorisation de Windows ; sur l'accueil simple, cette autorisation est demandée au moment de réparer ou d'optimiser. En mode technicien, le choix est proposé comme avant, et son réglage dans les Paramètres le précise (« En mode technicien, à l'ouverture, me demander… »).
- **Sans les droits administrateur**, la liste est une première estimation, dite comme telle : après l'autorisation de Windows, MAUS refait le test et montre exactement ce qu'il peut faire seul. Trois constats du module « Mises à jour Windows » peuvent ainsi être annoncés réparables, puis passer dans « à faire vous-même » (fin de maintenance de la version de Windows, services de mise à jour désactivés, définitions de Defender trop anciennes).
- **PC géré par une organisation** (domaine d'entreprise, gestion à distance) : MAUS n'y applique aucune correction. L'accueil simple n'y propose donc ni « Réparer » ni « Optimiser », ne demande aucun droit, et dit pourquoi.
- **Dessin** : cartes en verre translucide avec une ombre, lumières douces aux couleurs du logo derrière elles, apparitions en cascade, confettis quand aucune correction n'a échoué. Les animations s'arrêtent quand la fenêtre n'est pas au premier plan ou quand elles sont coupées dans les réglages ; en contraste élevé, ni lumières ni ombres.
- **« Plus d'outils »** rouvre la barre de gauche et le reste de MAUS ; les outils de passionnés passent dans le mode technicien (voir plus bas). Le mode technicien garde son accueil complet.

### Nouveautés : fiches mémoire et carte graphique

- **Fiche de la mémoire** (Atelier > Mon PC) : pour chaque barrette, la marque et la référence, le type de barrette (DIMM ou SO-DIMM selon le BIOS ; UDIMM, CUDIMM, RDIMM… quand la puce de la barrette a été lue), le nombre de rangs (« simple face » ou « double face »), la vitesse annoncée et la vitesse appliquée. Ces valeurs sont lues sans droits administrateur quand Windows les donne, et la fiche dit d'où elles viennent (« selon le BIOS »). La carte mère indique combien de barrettes sont installées. Ce qui n'est pas lu est écrit « non lu ».
- **Fiche de la carte graphique** : la version du BIOS de la carte (lue par NVIDIA ou, pour les autres cartes, dans ce que le pilote inscrit dans Windows) et la limite de puissance appliquée (cartes NVIDIA ; pour les autres cartes, MAUS n'a pas de lecture sûre et écrit « non lue »).
- **En mode technicien** : le fabricant et la révision des puces de chaque barrette (le code brut de la barrette, sans nom commercial, faute de source publiée par les fabricants), les profils XMP / EXPO, et pour une carte NVIDIA les limites de puissance par défaut, appliquée et maximale. La limite maximale est comparée à la puissance de référence publiée par NVIDIA pour la puce (petit catalogue de 22 cartes, des RTX 2080 Ti aux RTX 5090, chaque ligne avec sa page officielle et sa date de lecture). Au-delà de 50 % de plus que la référence, un seuil choisi par MAUS et annoncé comme tel, une phrase neutre le dit : c'est le cas de certaines cartes d'usine haut de gamme comme d'un BIOS modifié, et MAUS ne peut pas savoir lequel. Une carte absente du catalogue n'est comparée à rien.
- **Guide sur la limite de puissance** (mode technicien) : ce que la relever apporte et n'apporte pas, les températures d'abord, de petits paliers, les tests, la mémoire vidéo qui peut refaire des transferts sans aucun message d'erreur, la tension abaissée, et l'usure, sans alarmisme. MAUS lit seulement : il ne règle rien, ne touche jamais au BIOS de la carte et ne propose aucun outil pour le faire.
- **Dossier du PC** : il donne aussi le format et les rangs de chaque barrette, et la version du BIOS de la carte graphique, quand ils sont lus.

### Outils de passionnés rangés dans le mode technicien

- La fiche **Mémoire** de l'Atelier (puces des barrettes, timings, horloges), le **test cœur par cœur** et le **programme Curve Optimizer**, la **charge combinée**, la liste **Tous les capteurs** et les **réglages du compteur au-dessus du jeu** (taille, opacité, coin) n'apparaissent plus qu'en mode technicien (Paramètres > Comportement). Rien n'est retiré : il suffit de cocher le mode une fois, et son texte dans les Paramètres dit ce qu'il montre. Le compteur lui-même reste pour tous.
- Le test cœur par cœur ne s'ouvre plus déplié d'office sur tous les PC AMD.
- Page **Pilotes** : elle commence par la carte graphique ; le tableau de tous les pilotes passe sous « Voir tous les pilotes », déplié d'office en mode technicien. « Voir les pilotes non signés » reste visible et ouvre la liste.
- Le **test de latence des pilotes** reste visible pour tous : la ligne « Le son craque ou les jeux saccadent » de l'accueil y mène.

### Atelier

- **Arrêt sur la chaleur des Ryzen 7000 et 9000** : en pleine charge, ces processeurs ralentissent pour ne pas dépasser leur limite de température. La température lue ne la dépasse donc pas, et l'arrêt automatique « au-delà de la limite » ne pouvait presque jamais jouer. Comme sur les processeurs Intel, un test s'arrête maintenant par prudence si le processeur reste à sa limite pendant 10 minutes, et la confirmation le dit avant de lancer le test. Sur les Ryzen 7000 sans 3D V-Cache, qu'AMD dit conçus pour rester à cette limite sans risque, cela peut arriver même sur un PC bien refroidi : MAUS le dit, et précise que ce n'est pas le signe d'une panne.
- **Test de la mémoire vive** : chaque motif est d'abord écrit sur toute la mémoire testée, puis relu, et le test se sert de tous les cœurs du processeur. Avant, chaque bloc était relu aussitôt écrit, sur un seul cœur, et la relecture pouvait venir en partie du cache du processeur (surtout avec la 3D V-Cache) plutôt que des barrettes. Le résultat rappelle aussi qu'un profil XMP ou EXPO poussé peut ne montrer d'erreur qu'après des heures, et que le Diagnostic de mémoire Windows teste toute la mémoire au redémarrage.
- **Charge combinée** : quand la carte graphique refuse le test de sa mémoire (Direct3D occupé, pilote réinitialisé, carte pleine), MAUS dit « mémoire vidéo non testée » et ne donne pas de verdict, au lieu de « Aucune erreur » ou d'« ERREURS » à tort. Il réessaie une fois, puis arrête de relancer ce test. La quantité testée (1 Go) est réduite sur une carte qui a peu de mémoire libre, pour tester la mémoire de la carte et non celle du PC.

### Catalogue des pilotes graphiques, revérifié le 16/12/2026

- NVIDIA Game Ready 621.47 (01/12), AMD Adrenalin 26.12.1 (version recommandée), Intel Arc 32.0.101.9261 (11/12) et Intel 11e à 14e génération 32.0.101.7095 (04/12). Le pilote de sécurité NVIDIA 582.78 et le pilote Intel 7e à 10e génération 31.0.101.2145 sont toujours les derniers.
- Radeon RX 400, RX 500 et Vega : le dernier pilote est la 26.12.1. Seule la version commerciale est comparée, car la version Windows de ce pilote est plus petite que celle du précédent.

### MAUS a 3 mois

- Le premier code de MAUS date du 24 septembre 2026. Du **24 décembre 2026 au 31 janvier 2027**, une carte de l'accueil dit simplement merci et fait le **bilan de ce PC** : depuis quand MAUS y garde des audits et combien, les constats réglés entre deux audits faits par la même version de MAUS (un verdict qui a changé avec une nouvelle version n'est pas compté, comme dans « Qu'est-ce qui a changé ? »), et les corrections de MAUS toujours en place au dernier audit, quand le journal des corrections a été lu. Pas de score, rien sur ce qui reste à faire. Tout est calculé sur le PC avec ce que MAUS y garde déjà : rien n'est lu dans Windows ni envoyé. Sans historique, la carte ne dit que merci. « Fermer » la retire pour de bon.
- La première fois qu'elle apparaît, quelques confettis tombent doucement sur la carte pendant moins de 2 secondes, sans clignotement ni son, et rien du tout si les animations sont coupées (Paramètres de MAUS ou de Windows).

### Image à partager

- **« Créer une image à partager »**, sur la fiche du PC (Atelier > Mon PC) et sous le dernier résultat du benchmark : une image de 1200 × 630 pixels (la taille des aperçus de liens) avec le processeur, la carte graphique, la mémoire (capacité, type et vitesse appliquée), la version de Windows, le dernier score complet du benchmark avec sa date, sa résolution et son interface, et « MAUS — gratuit et libre » avec l'adresse de la page du Microsoft Store, en texte. Claire ou sombre comme MAUS, dans sa langue.
- **Aperçu d'abord** : l'image s'affiche telle qu'elle sera ; « Enregistrer en PNG… » la range où vous voulez, « Copier l'image » la met dans le presse-papiers pour la coller dans Discord, un forum ou un message. MAUS n'envoie rien et ne garde rien.
- **Rien de privé** : ni nom d'utilisateur, ni nom du PC, ni numéro de série, ni adresse MAC, ni domaine ; les noms des pièces passent aussi par le filtre de confidentialité de « Demander de l'aide ». Pas de classement ni de comparaison avec d'autres PC.
- **Score de santé** : seulement si vous cochez la case (décochée par défaut), et toujours écrit avec ce qu'il veut dire : l'état de Windows et de ses réglages selon l'audit, pas une mesure de vitesse.
- Une passe arrêtée avant la fin ou faite avec une version précédente du benchmark ne va pas sur l'image : l'aperçu le dit et montre la dernière passe complète. Sans la fiche « Mon PC » déjà lue, la mémoire n'y est pas et l'aperçu dit comment l'ajouter ; MAUS ne lit rien de plus pour l'image.

### Deux langues de plus : allemand et portugais du Brésil

- MAUS parle maintenant **allemand** (« Sie ») et **portugais du Brésil** (« você »), en plus du français, de l'anglais et de l'espagnol : toute l'interface, les constats, les catalogues, la ligne de commande (`--lang de` ou `--lang pt-BR`), le benchmark, l'installateur et le paquet du Microsoft Store. Au premier lancement, MAUS prend la langue de Windows (le portugais du Portugal reçoit celui du Brésil) ; elle se change en haut à droite de l'accueil, ou en bas de la barre de gauche.
- **Traductions nouvelles, faites avec Claude** (une IA d'Anthropic), à partir du français, avec un glossaire commun et les noms de Windows tels que Microsoft les traduit (certains restent à vérifier sur un Windows allemand ou brésilien). Elles n'ont pas encore été relues par des personnes dont c'est la langue : une erreur, un mot qui sonne faux ou un nom de Windows différent du vôtre peut se signaler sur la page GitHub du projet. « Quoi de neuf » le dit aussi.
- Les familles M·A·U·S gardent leur lettre dans chaque langue : sur les tuiles de l'accueil, comme sous le logo, la famille U s'appelle maintenant « Updates » (aussi en français, en espagnol et en portugais), et la famille M « Maintenance » en allemand.

### Corrections de textes

- Le mode de Defender (« mode : … ») s'affichait en français dans toutes les langues ; il suit maintenant la langue de MAUS.
- Nombres : « 1 months » en anglais (âge du BIOS) devient « 1 month » (et « 1 mes », « 1 Monat », « 1 mês »), et l'anglais, l'espagnol et l'allemand mettent zéro au pluriel (« noch 0 Tage » au lieu de « noch 0 Tag » le dernier jour de maintenance d'une version de Windows).
- L'espace avant « : » n'existe qu'en français : elle disparaît dans les autres langues pour les titres et avertissements de la fenêtre de confirmation des corrections, les comptes rendus après une correction ou une annulation, les textes copiés (fiche du PC, pilotes, benchmark, « Qu'est-ce qui a changé ? »), le rapport texte de la ligne de commande et les noms lus par le lecteur d'écran ; de même pour « ; » dans le message d'une annulation ratée.

**Essais des langues** : les tests automatiques vérifient que chaque texte est traduit dans les quatre langues étrangères, avec les mêmes emplacements de nombres et de noms ; l'allemand et le portugais n'ont pas encore été regardés à l'écran (longueur des boutons, accords).

### Petites retouches (03/12)

- **Bilan après montage** : après un audit fait dans la fenêtre, une ligne « non lu » donne la raison lue par son module (par exemple « Fréquence actuelle de l'écran illisible. ») au lieu de « sans droits administrateur ou donnée indisponible », aussi dans « J'ai changé une pièce ». Sans audit dans la fenêtre, le bilan reprend le dernier audit gardé, daté ; un audit gardé ne garde pas ces raisons, et la phrase générale y reste. « Lancer l'audit » donne l'état actuel et permet d'ouvrir chaque constat.
- **Vos notes du carnet** : une liste propose aujourd'hui (par défaut), hier ou l'un des 29 jours d'avant ; la note se range à sa date.
- **Écran d'ouverture** (là où le choix du mode est proposé : en mode technicien) : « corrections (annulables, sauf mention contraire) » au lieu de « toujours annulables » ; la case « Ne plus me poser la question » dit que MAUS s'ouvrira ensuite en mode limité.
- **Historique** : pendant une annulation, un audit ou des corrections, un autre « Annuler » ou « Relancer l'audit » ne part pas (MAUS dit d'attendre) ; « Revenir à N Hz » ne fige plus la fenêtre.
- **Constats plus justes** :
  - lien PCIe réduit sur un PC fixe compté comme une optimisation, comme il s'affiche (bleu) ;
  - seuils choisis par MAUS dits comme tels (espace libre, indice de fiabilité, fin de maintenance, dernier correctif, dernière recherche, définitions Defender) ; indice de fiabilité bas en simple information quand un constat voisin signale déjà les plantages ; une seule erreur matérielle corrigée : information ;
  - entrée de démarrage sans guillemets (M01) ou commande entre guillemets sans « .exe » (M12) : MAUS cherche le programme comme Windows le lance, au lieu de le dire disparu (M12 ne la pré-coche plus pour la désactiver) ;
  - bcdedit dans une langue que MAUS ne lit pas, Bureau à distance illisible : « indéterminé » au lieu d'un vert ; Bureau à distance « ouvert » sur Windows Famille : « indéterminé » au lieu d'un point à surveiller ;
  - Resizable BAR d'une carte absente de la liste de MAUS : « MAUS ne sait pas » au lieu de « non pris en charge » ; serveur d'activation KMS décrit sans « non officiel » ;
  - mode d'alimentation personnalisé (peut-être celui du fabricant) : la correction qui le remplace n'est plus pré-cochée ; processeur non identifié : plus de conseil « Haute performance » ;
  - recherche Windows Update terminée avec des erreurs et sans résultat : indéterminée, plus « aucune mise à jour » ; Game Bar absente sur une édition LTSC : information ;
  - Wi-Fi ancien : cela peut venir de la box autant que de la carte ; sécurité du processeur : « non désactivées par le registre » au lieu de « actives », et « quelques pour cent » ; « Avant et après » : un lien « possible », plus « probable ».
- **Score** : avec les droits aussi, « N contrôles non lus ne comptent pas dans ce score » dans « Pourquoi ce score ? », les rapports et « Demander de l'aide ».
- **Page Suivi** : deux disques du même modèle portent leur numéro Windows dans le carnet et ne donnent plus de conclusion mêlée ; une pièce n'est dite « plus vue » qu'un jour après la première absence, et la date d'un changement donne l'intervalle connu ; la fiche du matériel n'est plus remplacée par une neuve quand un antivirus la tient un instant.
- **Rapports** : le rapport texte de la ligne de commande (`maus`) masque le profil, le compte et le nom du PC, comme les autres ; l'export JSON ne contient plus les listes de tâches et de pilotes gardées pour comparer deux audits.
- **Langues** : 26 « ; » et « : » à la française écrits en dur suivent la langue. Contrepartie : en anglais et en espagnol, un constat marqué « voulu » dont la valeur contient une liste sera signalé une fois de plus.
- **Fabrication** : CodeQL 4.39.5 ; deux tests du moteur qui échouaient au hasard sur GitHub Actions attendent l'événement au lieu d'un délai fixe.

**Essais** : 3 805 tests automatiques passent (03/12). Rien de ce paragraphe n'a encore été regardé à l'écran ni essayé sur un vrai matériel (deux disques identiques, Windows Famille, LTSC, bcdedit dans une autre langue).

### Moteur administrateur

- **Moteur durci à trois endroits**, sans opération nouvelle (il garde ses 31 opérations) : la fenêtre de confirmation du moteur ne prend pas un clic sur « Oui » si une fenêtre d'un autre programme est posée sur la question (la question repasse devant, nomme ce programme et attend de nouveau 2 secondes) ; le canal entre la fenêtre de MAUS et le moteur n'accepte de nouvelle entrée que d'un processus administrateur ; les outils de diagnostic de .NET restent fermés dans les processus administrateur de MAUS (moteur, fenêtre lancée en administrateur, benchmark).

## 0.8.7.3 — 03/12/2026 — petite version d'entretien

Une petite version d'entretien, publiée sur GitHub le 03/12/2026, puis sur winget ; le Microsoft Store est passé directement de la 0.8.7 à la 0.8.8. Cette version reprend trois corrections déjà prêtes pour la 0.8.8. Rien de nouveau n'est mesuré, aucun seuil n'est ajouté, et le moteur administrateur garde ses 31 opérations.

**Essais** : les 3 593 tests automatiques passent. Pas essayé sur un vrai PC : pour l'utilisateur, seul le rapport texte de la ligne de commande change.

### Correction

- **Rapport texte de la ligne de commande** (`maus`, à l'écran ou redirigé dans un fichier, par exemple `maus > rapport.txt`) : les chemins du profil, le nom du compte et le nom du PC sont masqués, comme avec `--json`, `--html` et `--summary`.

### Entretien

- **Tests** : deux tests du moteur qui échouaient parfois au hasard sur GitHub Actions attendent maintenant ce qu'ils vérifient, au lieu d'un délai fixe.
- **CodeQL** (l'analyse de sécurité du code sur GitHub) passe en 4.39.5, la mise à jour proposée par Dependabot ; l'empreinte a été vérifiée sur l'étiquette officielle.

## 0.8.7.2 — 01/12/2026 — petite version de nouveautés

Une petite version de nouveautés, publiée sur GitHub le 01/12/2026, puis sur winget, mais pas sur le Microsoft Store. Rien de nouveau n'est mesuré, aucun seuil n'est ajouté, et le moteur administrateur garde ses 31 opérations, sans changement.

**Essais** : les 3 591 tests automatiques passent. Essayé sur le PC du porteur le 01/12/2026, sans droits administrateur : la ligne « La barre des tâches ne répond plus » (l'Explorateur s'arrête, Windows le relance en une seconde, barre des tâches et Bureau revenus), l'ajout et la suppression d'une note du carnet, le bilan après montage avant et après un audit (« Voir le constat » ouvre le bon module), et la date du dernier vrai redémarrage dans « Mon PC est lent » (la même que celle de Windows). Pas encore regardé à l'écran : l'allure des nouvelles cartes.

### Nouveautés

- **« La barre des tâches ne répond plus »** (accueil simple, liste « Que se passe-t-il ? ») : le bouton « Redémarrer l'Explorateur », qui n'apparaissait qu'après certaines corrections, est maintenant là à tout moment. Avant, MAUS dit que la barre des tâches et le Bureau disparaissent quelques secondes, que les fenêtres de dossiers ouvertes se ferment, et que le retour de la barre des tâches ne prouve pas que le souci est réglé. MAUS arrête l'Explorateur de votre session et laisse Windows le relancer lui-même, comme après un plantage : il ne demande pas les droits administrateur, et ne fait rien si Windows est réglé pour ne pas relancer l'Explorateur. Le Gestionnaire des tâches (Ctrl+Maj+Échap) permet aussi de le faire.
- **« Mon PC est lent »** : la ligne de « Que se passe-t-il ? » dit maintenant que la mesure d'une minute donne aussi la date du dernier vrai redémarrage de Windows. Cette date est affichée depuis la 0.8.6 ; le code cite désormais les pages de Microsoft qui expliquent pourquoi l'essai proposé est « Redémarrer » et pas « Arrêter » quand le démarrage rapide est actif. Toujours aucun seuil, aucun gain promis, aucun lien affirmé avec la lenteur.
- **Vos notes dans le carnet de santé** (page Suivi) : vous pouvez noter ce que MAUS ne voit pas (« dépoussiéré », « pâte thermique changée »…). Chaque note est datée du jour où vous l'écrivez, marquée « noté par vous » (MAUS ne vérifie rien) et peut être supprimée, après confirmation. Une note tient sur une ligne de 200 caractères au plus ; le carnet en garde 200 au plus, et au-delà MAUS demande d'en supprimer une plutôt que d'effacer la plus ancienne. Les notes sont gardées dans `health-notes.json`, à côté du carnet, avec les mêmes précautions que les autres historiques. Elles n'entrent dans aucun rapport, ni dans le dossier du PC, ni dans « Demander de l'aide », et ne quittent jamais le PC.
- **Bilan après montage** (page Suivi, sous « J'ai changé une pièce ») : une carte qui s'ouvre d'un clic et réunit ce que l'audit de la fenêtre a déjà relevé après un montage ou un changement de pièce : écran branché sur la carte mère, écran sous sa plus haute fréquence (souvent resté à 60 Hz), mémoire à sa vitesse standard sans son profil XMP ou EXPO, mémoire en simple canal, carte graphique sur le pilote de base de Windows, lien PCIe réduit, Resizable BAR inactif. Ce qui est à voir vient d'abord ; chaque ligne reprend le verdict de son constat et ouvre les constats de son module. Sans audit, la carte le dit et propose de le lancer. MAUS ne connaît ni la qualité du câble ni le maximum de la carte mère : « rien à signaler » veut dire que l'audit n'a rien relevé, pas que tout est au mieux.

### Correction

- **Redémarrage de l'Explorateur** : si Windows refuse d'arrêter l'Explorateur, MAUS le dit avec la marche à suivre au lieu d'afficher une fenêtre d'erreur.

## 0.8.7.1 — 25/11/2026 — demi-version de corrections, sur GitHub seulement

Une version intermédiaire, publiée seulement sur GitHub. Elle reprend les corrections déjà prêtes de la 0.8.8. Le moteur administrateur garde ses 31 opérations ; il devient plus strict à deux endroits (marque « voulu » après un changement de langue, PC dépanné avec le compte d'un autre administrateur).

**Essais** : toutes ces corrections passent les 3 556 tests automatiques. Elles n'ont pas encore été essayées sur un vrai PC (vraie clé USB, compte standard, PC géré, Windows Famille).

### Corrections

- **Historiques gardés sur le PC** (carnet de santé, audits, pièces neuves, résultats du benchmark) : sur un PC lent, une écriture n'est plus refusée quand plusieurs passent en même temps.
- **Test de la clé USB (vraie capacité)** : la confirmation ne promet plus que vos fichiers ne sont pas touchés. MAUS n'ouvre pas vos fichiers, mais une clé contrefaite peut écrire par-dessus ce qu'elle contient déjà quand on remplit sa place libre : MAUS le dit, demande une clé vide ou sauvegardée, et, si la clé contient déjà des fichiers, le dit et pose la question à part.
- **Test de la clé USB, quand la clé répond par une erreur** : MAUS donne maintenant un verdict avec ce qu'il a mesuré (« la clé a refusé d'écrire au-delà de… », « erreur à la relecture après… »), au lieu de « Test interrompu » ou d'un message technique. Il rappelle qu'une clé retirée pendant le test donne la même erreur.
- **Fichiers « MAUS-capacite » restés sur une clé** (clé retirée ou PC éteint pendant le test) : le test suivant les retire d'abord, et leur place compte comme libre. Fermer MAUS pendant le test ne laisse plus de fichiers ; si un fichier ne peut pas être retiré, le résultat le dit.
- **Périphériques en erreur** : l'identifiant du constat ne contient plus le numéro de série d'un appareil USB ni l'adresse d'un appareil Bluetooth, et ne se retrouve donc plus dans « Demander de l'aide », l'export CSV ou le rapport JSON. Un appareil marqué « voulu » avec une version précédente le reste.
- **Comparaison entre deux audits** : le titre ne dit plus « Ce que la mise à jour de Windows a changé ». Il dit ce qui a changé depuis l'audit précédent et, comme un simple fait, que Windows a changé de build entre-temps : MAUS ne sait pas ce qui a causé chaque changement.
- **Nouvelle version de MAUS** : un verdict qui change en même temps que la version de MAUS n'est plus compté comme « aggravé » ou « amélioré », ni à l'accueil (ligne grise) ni dans la carte des audits de la semaine (mis à part, avec son nom) : c'est peut-être la règle de MAUS qui a changé, pas le PC.
- **Bouton « Annuler » des fenêtres de choix** (mise à jour des logiciels, réinstallation d'une sauvegarde de pilote) : en anglais et en espagnol, il dit « Cancel » et « Cancelar » ; « Undo » et « Deshacer » restent pour défaire une correction.
- **Après « Toutes les fonctionnalités »** : à l'accueil et dans Corrections, MAUS ne demande plus de cliquer sur ce bouton, qui a disparu ; il dit seulement de relancer l'audit pour voir tous les constats et les corrections.

### Corrections, annulation et changement de langue

- **Compte standard qui tape le mot de passe d'un autre administrateur** : MAUS ne bloque plus toutes les corrections. Un bandeau dit qu'il voit alors le profil de l'autre compte ; les réglages de profil à corriger (effets visuels, confidentialité, Game Bar, programmes de la session) passent en gris « Indéterminé » au lieu d'être présentés comme les vôtres, et ne sont pas proposés. Les corrections communes au PC (sécurité, mises à jour…) restent possibles.
- **Désactiver une tâche planifiée lancée à l'ouverture de session** : MAUS relit l'interrupteur de la tâche, et non son état « en cours ». Avant, désactiver la tâche d'un programme encore ouvert (un utilitaire de carte graphique, par exemple) échouait à chaque fois, avec un message qui accusait Windows.
- **Stratégies de Windows** : une correction qui pose une stratégie dit, sur sa ligne et dans la question avant d'appliquer, que Paramètres peut ensuite afficher « Certains de ces paramètres sont gérés par votre organisation », même sur un PC personnel, et ne plus laisser changer ce réglage. Données de diagnostic : l'interrupteur des données facultatives sera grisé, et le programme Windows Insider peut demander de l'activer. Widgets : ils ne reviennent pas par Paramètres tant que la stratégie est posée. Le profil « Recommandé » ne se dit plus « sans risque connu ».
- **« Sans effet » à tort** : quand un constat regroupe plusieurs éléments (par exemple deux programmes détournés) et qu'un seul est corrigé, MAUS ne dit plus que la correction est restée sans effet ; il dit que le constat reste signalé, sans savoir pour lequel.
- **Constat marqué « voulu », puis changement de langue** : la marque ne cache plus le constat sans pouvoir comparer la valeur, et n'est plus réécrite toute seule dans la nouvelle langue. Le constat revient, avec la raison ; s'il est toujours voulu, marquez-le de nouveau. Revenu à la langue d'origine, la marque vaut de nouveau.
- **Changer de langue pendant une opération** : pendant une réparation de Windows, une annulation ou la création d'un point de restauration, MAUS demande d'attendre la fin, au lieu de poser « Fermer MAUS ? » puis d'ouvrir une seconde fenêtre ou de perdre le résultat de l'opération.

### MAUS n'affirme que ce qu'il a lu

- **Certificats Secure Boot 2023 (journal Système)** : l'événement 1801 dit seulement que les nouveaux certificats attendent d'être appliqués. Ce n'est plus une alerte orange avec le conseil d'installer un BIOS, mais une information : installer les mises à jour, redémarrer, relancer l'audit. Les vrais échecs que Windows note (1795, 1796, 1802 « bloqué par un problème connu du firmware », 1803 « clé KEK introuvable ») sont maintenant lus et restent signalés, avec le conseil de Microsoft pour chacun.
- **Certificats Secure Boot 2023 (score)** : l'état du déploiement, le code d'erreur et le journal décrivent une seule cause. Ils ne retirent plus des points trois fois et ne font plus qu'une carte ; les clés par défaut du firmware restent à part, pour que leur conseil (ne pas les restaurer) reste visible.
- **Pilote graphique** : MAUS ne dit plus « Pilote à jour » ni ne met de vert quand il n'a rien pu comparer (carte absente de son catalogue, version installée illisible). Un pilote récent devient une information (« Pilote : … ») qui invite à vérifier sur la page du fabricant ; un pilote dont la date est illisible reste gris. À l'accueil, seuls les pilotes vraiment comparés comptent « à jour ».
- **Réveils du PC, sans droits administrateur** : Windows cache alors une partie des tâches planifiées (dont celles des mises à jour). MAUS dit que la liste est partielle et n'écrit plus « Aucune tâche planifiée… n'est réglée pour réveiller le PC ».
- **Windows Famille (confidentialité)** : l'historique des activités et les données de diagnostic ne passent plus au vert sur la seule présence de stratégies dont l'effet n'est pas garanti sur Famille. MAUS le dit en information, invite à vérifier l'interrupteur dans Paramètres, et ne prétend plus « relire l'état réel » ; après la correction, il dit « non vérifié » au lieu de « confirmé ».
- **PC géré par une entreprise ou une école** : une stratégie posée par l'organisation (mises à jour automatiques, SmartScreen, stratégie de Defender, pare-feu coupé par stratégie sur un profil) devient une information « relève du service informatique », sans couleur ni correction, au lieu d'un rouge qui plafonnait le score. Les réglages qui ne viennent pas d'une stratégie (UAC coupé, élévation sans demande, pause des mises à jour…) restent signalés : un programme peut aussi les avoir changés.
- **Programmes au démarrage** : MAUS n'écrit plus « tous signés » quand la signature d'un programme n'a pas pu être vérifiée (certificat expiré, fichier illisible…) ; il compte ces programmes à part, en information.
- **Comparaison entre deux audits** : un écran, un disque ou une carte graphique n'est plus comparé à un autre appareil qui occupait la même place dans l'audit précédent (écran branché ou débranché, disques renumérotés). MAUS le dit (« ce n'est plus le même appareil à cette place »), sans compter d'aggravation ni d'amélioration.
- **Santé des disques** : une seule lecture lente (plus de 10 secondes, par exemple un disque dur qui sort de veille) ne met plus le disque en rouge avec le conseil de le remplacer : c'est une information. La « limite » de température lue dans Windows peut être la plus haute température déjà atteinte : MAUS l'appelle « maximum indiqué par le disque » et, quand la température l'atteint, le dit en information. Les erreurs de lecture non corrigées et l'usure restent signalées comme avant, et l'alerte de température d'un SSD NVMe (donnée par le disque lui-même) aussi.

## 0.8.7 — 24/11/2026 — accueil plus simple, catalogues revérifiés

Publiée sur GitHub, sur winget et sur le Microsoft Store.

### Catalogues revérifiés (24/11/2026)

- **Pilotes graphiques** : NVIDIA Game Ready 621.40, AMD Adrenalin 26.11.2 (version recommandée ; la 26.11.1, facultative, n'est pas retenue), Intel Arc 32.0.101.9175 ; les autres branches n'ont pas changé. Les PC NVIDIA « RTX Spark » sont reconnus. MAUS dit le catalogue « à jour » jusqu'au 8 janvier 2027.
- **Windows 11** : la version 26H2 (build 26300) est ajoutée, avec ses dates de fin de maintenance publiées par Microsoft ; elle n'est plus dite « plus récente que le catalogue ».

### Essais sur un vrai PC

- **Processeur AMD et mémoire DDR5** : l'audit sans droits administrateur a tourné sur un second PC du porteur (AMD Ryzen 9 9900X3D, 2 × 16 Go de DDR5, carte NVIDIA et puce graphique AMD) : processeur, mémoire DDR5 (type, vitesse annoncée et appliquée, double canal), deux cartes graphiques et leurs pilotes lus correctement, aucun module en erreur. Pas encore essayés sur AMD : la fiche mémoire détaillée et le test Curve Optimizer (droits administrateur).

### Fabrication

- Outils de fabrication de GitHub mis à jour (setup-dotnet 6.1.0, upload-artifact 7.0.2, CodeQL 4.39.3), toujours épinglés sur leur empreinte exacte.

### Interface plus simple

Des boutons en double s'en vont et un chemin est réparé.

- **Accueil simple** : une seule façon d'entrer dans les outils, la liste « Que se passe-t-il ? ». « Mon PC est lent » n'y apparaît plus deux fois. Les cartes d'outils (« Pourquoi mon PC est lent ? », « Tester mon PC », « Mon matériel ») et les familles M·A·U·S restent sur l'accueil complet (mode technicien) ; les tests et la fiche du matériel restent dans l'Atelier. Un bouton « Voir les constats » remplace les quatre boutons des familles, qui menaient tous aux Constats. Le texte « Accueil » des Paramètres dit ce que montre vraiment l'accueil.
- **« Internet rame » et « Le son craque »** : MAUS ouvre la page Tests sur la bonne tuile (Réseau, Processeur). Avant, il ouvrait la page sur la tuile Processeur et disait « en bas de la page », alors que le test de connexion est sous la tuile Réseau.
- **Fenêtre de surveillance** : elle s'ouvre par le bouton rond de la barre de gauche et par la carte de sécurité des Tests ; les boutons en double des Capteurs et des Paramètres sont retirés. « Toujours au premier plan » se règle à un seul endroit, dans la fenêtre elle-même, et reste retenu.
- **« Historique »** ne désigne plus que la page des annulations : dans les Tests, « Historique des scores » devient « Mes résultats précédents ».
- **Aide** : « Site d'aide » n'est plus en double dans « À propos » (le bouton rond suffit) ; le résumé pour demander de l'aide garde « Copier le texte », sans « Copier pour un forum » (Markdown) ; « Y a-t-il une nouvelle version ? » est caché quand MAUS vient du Microsoft Store, qui fait lui-même les mises à jour.

## 0.8.6 — 10/11/2026 — page Suivi, BitLocker, audit sans droits, réparation suivie pas à pas

Publiée sur GitHub, sur winget et sur le Microsoft Store.

### Nouvelle page Suivi (Ctrl+7)

Ce qui donne une raison de revenir, sans inventer de problème. Tout reste sur le PC.

- **Windows a-t-il défait mes réglages ?** : compare vos corrections au dernier audit (en place, plus en place, non contrôlée), avec la date et le build de Windows, sans rien relancer ni réappliquer tout seul.
- **Qu'est-ce qui a changé ?** : compare deux audits gardés (programmes au démarrage, tâches, pilotes, build de Windows, constats), date chaque changement sans désigner de coupable, et dit « non comparable » plutôt que de faire passer un nouveau contrôle de MAUS ou un audit qui lit moins pour un changement du PC.
- **Carnet de santé** : une ligne datée à chaque audit, avec ce qu'il a pu lire (usure et erreurs des disques, batterie, temps de démarrage), et la chauffe à chaque test de refroidissement ; comparé à ce seul PC, sans prédiction ni seuil.
- **Mon PC a planté** : sur un bouton, les 30 derniers jours sur une seule liste, sans coupable, à copier masquée pour un réparateur.
- **Avant et après, en vrai** : les démarrages mesurés par Windows avant et après une séance de corrections, et MAUS dit franchement quand aucun effet n'est visible.
- **Les audits de la semaine** : combien d'audits depuis votre dernière visite et ce qui est apparu, ou que rien n'est nouveau, sans fenêtre ni relance.
- **J'ai changé une pièce** : fiche des modèles (sans numéro de série), ce qui a changé et depuis quand, ce que les constats disent de la nouvelle pièce.
- **Le dossier du PC** : une page à relire, puis imprimer ou enregistrer pour une revente, une réparation ou une garantie, sans nom, numéro de série ni adresse MAC.
- **Benchmark** : un repère sur la courbe quand le pilote ou le build change d'une passe à l'autre, sans en déduire de cause.

### BitLocker visible (module BIOS)

- **Disque vraiment chiffré ou partiellement** : l'audit administrateur lit l'avancement du chiffrement au lieu de « protection désactivée », qui pouvait aussi vouloir dire « partiellement chiffré ». Sans droits : « droits requis ».
- **Identifiant de la clé, à l'écran seulement** : jamais dans un rapport, un export ni le presse-papiers. MAUS ne lit jamais la clé et n'écrit jamais qu'elle est sauvegardée : « une clé existe, vérifiez que vous l'avez », avec la page officielle de Microsoft.
- **Encadré avant une mise à jour du BIOS** si BitLocker est actif ou si son état n'a pas pu être lu, plus net avec un PIN (TPM + PIN) : retrouver sa clé, suspendre comme l'indique Microsoft. MAUS ne suspend rien lui-même. L'encadré et la note ci-dessous figurent aussi dans les rapports HTML, texte et CSV.
- **Note factuelle sur le choix de désactiver BitLocker** : ce que ça retire et la procédure officielle de Microsoft, sans correction, sans profil et sans bouton qui agit.

### Accueil et ouverture

- **Audit sans autorisation administrateur** : l'audit marche en mode limité, sans aucune demande d'autorisation ni écriture dans Windows. Le score est dit partiel et n'entre ni dans les courbes ni dans l'historique (sur la page Suivi, seuls le carnet de santé et la fiche du matériel notent ce qui a pu être lu), et les corrections restent grisées.
- **Dernier audit retrouvé à l'ouverture** : carte « Dernier audit » datée, anneau gris, jamais présentée comme l'état actuel. L'audit de la semaine y laisse son résumé, à part des comparaisons, et le titre de sa notification y mène.
- **« Que se passe-t-il ? »** : à la place de « Plus d'outils » sur l'accueil simple, une liste par symptôme (PC lent, réveils la nuit, plantages, Internet, son…) qui ouvre l'outil existant. Sans audit, la ligne le dit et propose l'audit.
- **Parcours en trois étapes** : lancer l'audit, lire les constats, appliquer les corrections recommandées ; le bouton principal change à chaque étape. Pendant l'audit, un module par ligne avec son état et le temps écoulé.
- **Score sur l'accueil** : les trois corrections qui rapportent le plus de points ; après des corrections, l'anneau avance et la différence s'affiche (64 → 71) ; quand tout est vert, les quatre lettres s'allument. Sur l'accueil complet, l'état des pilotes graphiques en une ligne.
- **Première ouverture** : un seul écran (l'essentiel des avertissements en trois lignes, le texte complet à un clic, puis le choix du mode) au lieu de trois fenêtres. L'écran du logo se ferme au plus tard 2 secondes après l'ouverture de la fenêtre.
- **Droits administrateur** : le bandeau montre chaque étape dès le clic, la fenêtre ne se fige plus, l'Atelier relit ses données tout seul. Quand les droits sont ouverts, une bande le dit, et un bouton les referme sans fermer MAUS. Option : lancer l'audit dès que les droits sont accordés (désactivée par défaut, aucune demande d'autorisation de plus).
- **Comptes standard** : valider l'autorisation avec le mot de passe d'un administrateur relie enfin MAUS à son moteur.

### Audit et constats

- « Mon PC a planté » distingue écran bleu, bouton, arrêt non expliqué, mise à jour et arrêt demandé, avec le programme et le motif notés par Windows. « Pourquoi mon PC est lent » donne le dernier vrai redémarrage.
- Plusieurs phrases corrigées parce qu'elles affirmaient plus que ce que Windows permet de savoir, et davantage d'erreurs matérielles sont comptées.
- **Constats plus clairs** : « Pourquoi ça compte » d'abord, en langage courant ; valeurs lues, identifiant et détails sous « Détails techniques ». Recherche et filtres (rouges seulement, ce que MAUS peut corriger, par famille). Chaque état a un pictogramme et un mot, jamais la couleur seule.
- **Comparer deux audits** : MAUS garde le résumé des 12 derniers audits sur ce PC et montre ce qui s'est aggravé ou amélioré ; après une mise à jour de Windows, il le signale à l'ouverture et affiche ce que la mise à jour a changé. Passer de Conforme à Info n'est plus compté comme une aggravation, ni un réglage marqué « voulu » comme une amélioration.
- **Choix des modules audités** : un module décoché est dit non vérifié, le score devient partiel, le moteur demande confirmation, et l'audit de la semaine reste complet.
- **Seuils** : sous « Détails techniques », chaque constat dit d'où vient son seuil : sa source (35 jours de pause, 15 % d'espace libre : Microsoft) ou « choisi par MAUS, sans source publiée ». Le diagnostic de lenteur et les alarmes en direct le disent aussi. « Le PC chauffe trop » (zone de la carte mère à 90 °C, sans source) devient la limite du processeur ou de son fabricant. Plus de chiffre de gain sans source pour XMP/EXPO et Resizable BAR : le benchmark le mesure sur votre PC.
- **Score** : un même sujet vu par deux modules (services et pause de Windows Update) ne compte plus qu'une fois, et une panne de périphérique ne compte plus deux fois. Les scores d'avant ne se comparent plus : la courbe repart avec ce barème et le dit, au lieu d'annoncer un progrès du PC.
- **Audit plus juste** : winget reconnu à sa famille de paquet exacte, et sa liste illisible n'est plus lue comme « tout est à jour » ; une exclusion Defender de toutes les extensions (`*`) vue comme large ; un hyperviseur en marche (Hyper-V, WSL2) n'est plus pris pour une machine virtuelle, et la virtualisation s'y lit correctement ; plus d'orange permanent sur les Core de 13e et 14e génération ; Core de bureau du modèle 191 plus comparés à un repère qui ne les concerne pas ; température AMD lue sur Tdie avant Tctl ; éditions LTSC reconnues ; cartes Intel Arc Pro, Radeon Pro WX et RX Vega 56/64 reconnues comme dédiées ; les réglages posés par les corrections de confidentialité de MAUS ne sont plus signalés comme suspects ; un service WMI en panne ou un journal d'événements abîmé donnent un contrôle « indéterminé », plus un module entier en erreur ; le proxy se lit de la même façon quelle que soit la langue de Windows.
- **Mises à jour de Windows** : MAUS dit clairement qu'aucune mise à jour n'est tout à fait sans risque, avec le lien vers les problèmes connus publiés par Microsoft ; rappel du point de restauration et de la sauvegarde ; comment revenir au pilote précédent ; ce que coûte une longue pause. Carte « Avant une mise à jour » quand Windows Update propose quelque chose : point de restauration, sauvegarde, temps, pilote.
- **Mises à jour qui échouent** : quelle mise à jour, combien de fois, avec quel code, et si elle a réussi ensuite, d'après l'historique de Windows, sans droits ni réseau. MAUS cite le code sans l'expliquer et renvoie vers les outils de Microsoft ; pilotes et applications du Store sont à part ; le seuil d'échec répété est dit choisi par MAUS, les définitions de Microsoft Defender n'y comptent pas, et une mise à jour que Windows ne propose plus reste une information.
- **Retenue de Microsoft** : MAUS dit ce que Windows note quand Microsoft retient une nouvelle version : il suffit d'attendre, et le numéro se cherche dans les problèmes connus.
- **Mises à jour et pilotes facultatifs** : information reprise de Microsoft : le correctif de sécurité du mois suivant reprend le contenu de l'aperçu facultatif ; un pilote facultatif s'installe si un appareil pose problème, après un point de restauration.
- **Audit de la semaine sans réseau et sans droits administrateur** : il lit ce que Windows Update a déjà trouvé et ne demande pas la liste winget. Il signale ce qu'il peut lire sans droits, sans score (un score partiel paraîtrait trop bon). La tâche d'une version précédente est recréée sans droits : à son prochain lancement, qui n'audite rien cette fois-là, ou par le bouton « Remettre en place » de l'accueil. Une tâche d'un autre compte est signalée. Option : prévenir après cet audit (rouge seulement, à chaque audit, jamais) ; « ne plus jamais prévenir » est confirmé par le moteur.
- **Mon PC est lent** : chaque cause mène à ses constats, puis aux corrections ou aux tests.

### Corrections et Historique

- **Corrections plus légères** : les corrections recommandées d'emblée, sans rien à ouvrir ; le reste et les outils derrière de simples liens. Les avertissements restent toujours visibles, et rien de coché ne reste caché. Ligne du temps de la séance, rappel de redémarrage ; un profil dit combien de lignes il coche.
- **Historique** : « Tout annuler d'aujourd'hui », de la plus récente à la plus ancienne, qui s'arrête si une valeur n'a pas pu être remise. Une valeur « modifiée depuis » garde son bouton « Annuler », mais MAUS la laisse telle quelle tant qu'elle n'est pas celle qu'il avait écrite. Le résultat d'une annulation se lit sur la même page. Une correction annulée n'apparaît plus « confirmée » dans le rapport.
- **« Garder » une fréquence d'écran** n'est plus définitif : l'Historique propose de revenir à l'ancienne fréquence, sauf si elle a changé entre-temps.
- **Protection du système coupée** : avant de renoncer au point de restauration, MAUS propose de l'activer, sauf si une stratégie l'a coupée. Le point de restauration vise le lecteur de Windows, même sur D:.
- **Réparation et logiciels** : DISM, SFC et pnputil sont lancés directement et MAUS affiche leur progression et leur résultat ; plus aucune invite de commande administrateur ne reste ouverte. winget et l'installateur de PawnIO démarrent sans droits : chacun demande l'autorisation de Windows s'il en a besoin, et les boutons marchent aussi en mode limité. Une longue sélection de logiciels ne dépasse plus la limite de la ligne de commande.
- **Textes** : plus aucune promesse d'une correction qui n'existe pas.

### Atelier, tests et benchmark

- **Atelier en trois entrées** : Mon PC (fiche, stockage, mémoire, pilotes), En direct (capteurs, processus), Tests ; chaque entrée revient à sa dernière section.
- **Page des tests simplifiée** : six tuiles, test processeur Rapide, Normal ou Long, « Tout tester » avec une seule confirmation, panneau unique du test en cours, coche de fin.
- **Nouveaux tests** : refroidissement, charge combinée, vraie capacité d'une clé USB, écran, clavier et souris, haut-parleurs, batterie, balade Wi-Fi, contrôle technique du PC.
- **Courbes sur plusieurs semaines** (Atelier > Tests) : usure et température des disques, capacité de la batterie, températures maximales. **En direct** : courbe sous chaque valeur, repère qui glisse et couleur qui monte vers le seuil.
- **Page Benchmark** : cartes de score cliquables, avec le score qui monte et des barres qui se remplissent ; la carte de score à partager s'ouvre en grand dans MAUS ; mon classement, pour comparer deux réglages avec mes propres passes.
- **Mesure du benchmark plus juste** : l'image finale des scènes est calculée à la résolution de calcul, quelle que soit la définition de l'écran, et le test vectoriel colore son image sur tous les cœurs, quatre fois par seconde ; les scores de cette édition ne se comparent pas aux précédents. Une température suivie puis perdue pendant 15 secondes arrête aussi le benchmark.
- **Pendant le benchmark** : un écran entre chaque test, avec le test qui arrive, les images et les scores déjà obtenus. « Le plus rapide » et « le moins rapide » comparent chaque test à son propre composant : une carte graphique n'est plus désignée à tort parce que le processeur compte plus de points. Écran et PC restent éveillés. Échap affiche le bilan partiel, et une panne garde les résultats déjà mesurés.
- **Score du processeur recalé** : pour le processeur, 10 000 points valent de nouveau la machine de référence. Ses anciennes valeurs lui donnaient environ 4 fois trop de points et faussaient le score combiné. Les références de la carte graphique sont remesurées en 1440p et en 4K, pas encore en 1080p ni en 720p. Les scores d'avant la 0.8.6 ne se comparent plus aux nouveaux, et la page le dit.
- **Arrêt sur la chaleur** : sur les processeurs Intel, la température lue s'arrête à la limite du processeur. Un test de stabilité s'arrête désormais si le processeur reste à sa limite pendant 10 minutes, durée choisie par MAUS et annoncée à la confirmation ; le benchmark n'annonce plus d'arrêt sur ce critère.
- **Corrections** : le test de disque de 4 Go aboutit enfin ; en DirectX 11, la scène Galaxie enchaîne ses calculs comme en DirectX 12 ; le test de la mémoire vive part d'une mesure fraîche ; la mesure de latence retrouve les noms des pilotes sous Windows 11 24H2 ; plus de ligne vide ni de faux « Machine équilibrée » quand une passe compte moins de deux tests ; ralentissement de la carte signalé aussi pour le lancer de rayons ; un historique de benchmark illisible n'est ni écrasé ni élagué ; l'analyse d'un lecteur entier aboutit.
- **Capacité passée de la batterie** (Atelier > Mon PC, carte « Batterie ») : sur un clic, en français, sans droits et sans passer par le moteur, la courbe et les valeurs lues dans le rapport XML de Windows, avec le début réel des données (jamais « depuis l'achat »). Ni seuil de remplacement ni preuve pour une garantie ; le contenu du fichier n'étant pas documenté, tout écart donne « non lu ». Essayé seulement sur la forme du rapport d'un PC fixe et sur un exemple : aucun vrai rapport de portable lu à ce jour.

### Rapports, aide et installation

- **Rapport HTML plus soigné** : bandeau avec le logo, score dans un anneau de couleur, nombre de constats sur la ligne de chaque module, conseils mis en valeur, impression en clair. Toujours une seule page, sans script ni ressource externe. Aussi en JSON et CSV ; la page HTML s'imprime depuis le navigateur.
- **Noms masqués** : avant d'être coupés, valeur par valeur dans l'export JSON, et les dossiers des autres comptes aussi. Le nom du réseau Wi-Fi n'est plus jamais lu.
- **Demander de l'aide** : MAUS dit ce qu'il a retiré du résumé, et le copie en Markdown pour un forum.
- **Vérifier mon installation** (À propos) : dossier protégé, bibliothèques identiques à la compilation, empreinte du programme à comparer à celle publiée, journal réservé aux administrateurs ; la page dit que ce n'est pas une preuve absolue. **Sécurité dans « À propos »** : ce que fait le moteur, ce que MAUS ne touche jamais, lien vers le document complet.

### Confort, apparence et accessibilité

- Lecteurs d'écran : le bandeau du haut et la barre de gauche sont maintenant vus (« Toutes les fonctionnalités », « Refermer les droits », choix de la langue).
- **Paramètres en trois onglets** (Apparence, Comportement, Droits administrateur), chaque option avec son explication et sa valeur recommandée. **Mode technicien** : détails techniques dépliés partout, et les erreurs gardent leur message d'origine.
- **Taille de l'affichage** : de Compact à Très grand, en tête des Paramètres ; Ctrl + molette et Ctrl + 0 dans la fenêtre principale. **Apparence** : une seule échelle de tailles de texte, un seul jeu d'icônes.
- **Messages** : une phrase humaine et « que faire » à la place du texte brut de Windows (accès refusé, fichier introuvable, disque plein, délai dépassé, autorisation annulée…). Questions, avertissements et confirmations dans une seule fenêtre aux couleurs de MAUS, avec la même réponse par défaut qu'avant, et un seul gabarit pour les confirmations (ce qui va changer, à savoir, retour en arrière, rappel, Continuer ?). Seul le message d'erreur grave reste celui de Windows ; la confirmation du moteur a sa propre fenêtre (voir « Sécurité et fiabilité »).
- **Messages d'aide** : après deux secondes au survol, mots techniques expliqués, réglage pour les couper. Ce qui est grisé dit pourquoi.
- **Animations** : constats qui apparaissent un par un puis au fil du défilement, catégories et zones repliables qui s'ouvrent en douceur, grandes cartes qui s'agrandissent à peine au survol, marque du menu qui glisse, score qui monte avec un halo, arc pendant l'audit, changement de page plus ample, fondu au changement de thème. Tout s'arrête si les animations sont coupées (Paramètres, ou « Effets d'animation » de Windows).
- **Confort** : numéro de version dans le titre, raccourcis Ctrl+1 à Ctrl+7 en infobulle, fenêtre rouverte à sa place, sur l'Atelier ou le Benchmark si c'est là qu'on l'avait laissée. Logo affiché dès le début de l'ouverture. MAUS ne se ferme plus au lancement sur un petit écran (1080p à 200 %, bureau à distance).
- **Lecteurs d'écran** : tout a un nom (onglets principaux, boutons et cartes), et une garde l'exige. **Contraste élevé** : bouton d'arrêt, couleurs du logo et boutons principaux suivent les couleurs de Windows.
- **Traductions** : textes passés en anglais et en espagnol, ressources en espagnol livrées avec MAUS.

### Sécurité et fiabilité

- **Écritures** : protection renforcée des écritures du moteur, limitées à une liste fermée de clés de registre, à chaque écriture et à chaque annulation (voir le document de sécurité). Les « valeurs Windows » des effets visuels se limitent à trois clés ; une tâche de Windows lui-même n'est jamais touchée ; les valeurs sensibles demandent la confirmation du moteur et s'annulent une par une.
- **Moteur et lancement** : protection renforcée du lancement de MAUS (le `MAUS.exe` publié est un petit lanceur natif), des dossiers réservés de MAUS et de leurs journaux, des commandes lancées par MAUS, des entrées et de l'arrêt du moteur, et de la ligne de commande. Liste plus courte de commandes admises : `netsh`, `dsregcmd` et `manage-bde` n'en font plus partie.
- **Aucun processus administrateur dans vos fichiers** : winget n'est plus jamais lancé avec les droits administrateur (la liste des logiciels à mettre à jour est lue par la fenêtre, même quand le moteur fait l'audit ; l'opération du moteur qui la lisait est retirée et, avec celle qui referme les droits, ajoutée dans cette version, le moteur garde 31 opérations), et le benchmark lancé par le moteur garde la température du processeur mais n'écrit plus rien dans votre profil : il rend sa passe au moteur, et c'est la fenêtre, sans droits, qui la garde.
- **Confirmation du moteur** : la question du moteur administrateur s'affiche dans sa propre fenêtre, dont les boutons ne répondent qu'au bout de 2 secondes au premier plan, et de nouveau après chaque retour au premier plan ; aucun raccourci d'une seule touche, « Non » par défaut, et « Non » sans réponse au bout de 2 minutes.
- **Processus administrateur** : les programmes lancés par MAUS travaillent dans le dossier System32 ; sans dossier protégé, un processus administrateur n'écrit plus de journal de diagnostic dans votre profil ; une sauvegarde de pilote qu'un autre compte a pu modifier n'est plus proposée ni réinstallée.
- **Stockage et processus** : protection renforcée de l'analyse de l'espace disque (les profils des autres comptes ne sont jamais lus) et de l'arrêt d'un processus (ni un autre compte ni un processus vital). Une tâche qui n'est pas celle de MAUS n'est jamais reprise, et sa remise à jour après une mise à jour du Store demande confirmation.
- **Lecture des barrettes** : protection renforcée ; en DDR5 avec la protection d'écriture du BIOS, MAUS affiche le seul profil standard et le dit.
- **Résumés d'audit** : plus de valeurs lues gardées dans le profil. **Rapport de batterie** : une fenêtre lancée en administrateur le refuse et demande de rouvrir MAUS normalement.
- **Stabilité** : une erreur d'une opération du moteur (disque plein, fichier refusé) revient à l'écran au lieu d'un canal coupé ; les écritures de fichiers retentent quand un antivirus tient le fichier un instant ; un fichier de choix modifié à la main ne bloque plus MAUS ; le choix de langue et de thème n'est plus effacé au premier démarrage du moteur.

### Moins de choses à l'écran

- **Mode technicien, un seul interrupteur** : l'accueil complet n'est plus une option à part. « Retirer et redétecter », « Sauvegarder le pilote », « Supprimer le pilote », la liste des sauvegardes et « Réinstaller une sauvegarde » ne s'affichent plus qu'en mode technicien ; le moteur et ses vérifications ne changent pas, et les sauvegardes déjà faites restent accessibles ainsi.
- **Retirés** : la carte « Bienvenue » de l'accueil (l'écran d'ouverture et le parcours en trois étapes disent la même chose), le bandeau de surveillance et ses réglages (le compteur d'images par seconde reste), l'étalonnage de la tension de la mémoire (une carte mère qui décrit sa tension l'affiche toujours), le fond Mica (toutes les fenêtres gardent le fond normal), le bouton « Avec ma passe précédente » du benchmark (« Comparer à la dernière », dans « Mon classement », fait la même chose). Les anciens réglages restent dans le fichier de préférences et sont simplement ignorés.
- **Benchmark** : l'historique des passes est replié sous le classement.
- **Avertissements** : la relecture n'a plus qu'un bouton « Fermer », qui répond à Entrée et à Échap.

### Fabrication et ligne de commande

- **Fabrication** : le paquet du Store passe par tous les tests et se fabrique sur GitHub, avec attestation de provenance ; il refuse d'écraser un paquet de la même version. La publication demande désormais Visual C++.
- **Tests** : premiers tests de la ligne de commande et des écrans (rien n'est appliqué sans accord), plus de 3 300 tests au total.
- **Ligne de commande** : `--force`, conseillé après une annulation refusée, reprend bien la valeur ; `maus --revert` refuse `--change` sans identifiant au lieu d'annuler toute la séance ; `--module` signale un nom manquant ou inconnu.
- **Documents** : le principe « pas de source, pas de seuil » est précisé ; fiches d'origine et journal des sessions retirés du dépôt, gardés dans son historique.
- **Plus de deux cents petits défauts réglés** : messages plus justes quand une mesure manque ou qu'un plafond est atteint, code jamais lu retiré, le bon compte de corrections recommandées sur le bouton de l'accueil, meilleurs messages et affichages.

### Essais sur un vrai PC

- **Essayé sur le PC du porteur** : l'audit avec et sans droits administrateur, une correction appliquée puis annulée, un point de restauration, la page Suivi, « Refermer les droits », le benchmark complet en 1440p et en 4K ; avec l'installateur fabriqué par GitHub, la liste des logiciels lue par la fenêtre pendant un audit du moteur, la nouvelle fenêtre de confirmation du moteur, la liste des sauvegardes de pilotes, la console de winget ouverte sans droits et « Vérifier mon installation ».
- **Pas encore essayé sur un vrai PC** : la réparation DISM puis SFC avec sa progression, une action sur le pilote graphique, PawnIO installé ou retiré sans droits, le bouton « Remettre en place », le retour d'une passe du benchmark lancée par le moteur, le benchmark complet en 1080p et en 720p, les processeurs AMD, la mémoire DDR5, les cartes graphiques AMD et Intel. Ces parcours ne sont vérifiés que par les tests simulés et la lecture du code.

## 0.8.5 — 30/10/2026 — relecture complète du code, moteur plus strict, document du Store exact

Corrections (dernier chiffre, règle du porteur), à la suite d'une relecture complète du code (douze cartes par sous-système, quatre angles d'attaque) : le moteur administrateur et le document de sécurité du Microsoft Store sont rendus exacts l'un par rapport à l'autre. C'est la première version acceptée sur le Microsoft Store (10/11/2026).

- **Moteur administrateur** : le rapport de batterie n'est plus une opération du moteur (il est toujours fait sans droits par la fenêtre) ; une annulation « forcée » venue du canal est ignorée (une valeur changée depuis la correction est toujours laissée telle quelle ; seul l'outil en ligne de commande, lancé par un administrateur, offre `--force`) ; chaque action sur le pilote graphique est confirmée par le moteur lui-même (redémarrage et sauvegarde compris) ; la description du point de restauration et les notes de vérification sont bornées ; un jour de la semaine hors définition est refusé ; l'annulation et la vérification passent par le même verrou que l'application des corrections ; `schtasks` est arrêté s'il ne répond pas en une minute.
- **Fenêtre** : installer ou retirer PawnIO ne fige plus la fenêtre pendant la confirmation du moteur ; « Lancer l'audit » est inactif pendant les corrections, et un audit ne peut plus en doubler un autre ; la fiche mémoire ne redemande plus l'autorisation administrateur si le moteur s'est arrêté entre-temps (elle le dit) ; les erreurs imprévues de l'audit, des corrections, de l'annulation, de la fiche matériel et du test du processeur sont journalisées dans `%LOCALAPPDATA%\MAUS\logs`.
- **Démarrage (M12)** : une entrée `Run` au nom démesuré ou contenant des caractères de contrôle est signalée mais n'est plus proposée à la correction.
- **Langues** : profils de corrections traduits à chaque affichage (et « Joueur » enfin traduit) ; mode d'alimentation actif retrouvé en espagnol ; titres des effets visuels dans la langue courante ; atténuation « domaine seul » du pare-feu dans les trois langues.
- **Point de restauration** : la protection du système est jugée sur le lecteur demandé, et non sur n'importe quel volume protégé.
- **Garde-fous** : le test qui relit les lancements de programme reconnaît aussi `new Process`, `CreateProcess*` et `ShellExecute*`.
- **Documents** : `docs/store-security-design.md` corrigé sur une trentaine de points (réseau pendant l'audit, 31 opérations, cinq valeurs de confidentialité manquantes, essai de fréquence, confirmations, bornes, ce qui ne passe pas par le moteur) ; commentaires périmés du manifeste du Store, de l'installateur et du code corrigés.

## 0.8.4 — 29/10/2026 — nouvel accueil, confirmations par le moteur, bibliothèques verrouillées

Améliorations (dernier chiffre, règle du porteur ; le porteur a choisi de rester en 0.8.4). Contient aussi la 0.8.3, jamais publiée.

**Accueil plus léger et plus joli** (demande du porteur : « moins chargé, on garde le plus utile, plus joli, très protégé »)
- **Accueil simple par défaut** : le score, « Pourquoi ce score ? », la prochaine étape avec un seul bouton principal (« Lancer l'audit » ou « Corriger maintenant »), les familles M·A·U·S en une ligne (lettre et nombre de points à voir ; un clic ouvre les Constats) et trois outils (PC lent, Tester mon PC, Mon matériel). Le reste est dans « Plus d'outils », replié (l'état est gardé). L'ancien accueil reste au choix : Paramètres > « Accueil complet ». Rien n'est retiré.
- **« Votre PC en un coup d'œil »** : processeur, carte graphique, mémoire et disques, chacun avec la couleur des constats qui le concernent ; seulement ce que l'audit a déjà lu, aucun logo de marque.
- **Score qui se remplit** et compte jusqu'à sa valeur à la fin de l'audit (coupé si les animations sont désactivées dans MAUS ou dans Windows).
- **« Quoi de neuf » en carte** sur l'accueil (« Compris » la ferme), au lieu d'une fenêtre de plus à l'ouverture.
- **Fond Mica de Windows 11** (fond légèrement teinté par le fond d'écran), au choix dans les Paramètres. Il se coupe de lui-même si la transparence est désactivée dans Windows, en contraste élevé, en rendu logiciel ou avant Windows 11 22H2 (`DwmSetWindowAttribute`, Microsoft Learn ; seulement sur la fenêtre de MAUS).
- **Petits dessins** pour les écrans vides des Constats (« aucun audit », « tout va bien »), dessinés par MAUS lui-même : aucune image téléchargée.
- **Raccourcis clavier** Ctrl+1 à Ctrl+6 pour les six parties, et un contour bien visible autour de l'élément choisi au clavier.
- Le sens du nom (Maintenance · Audit · Updates · Sécurité) quitte la barre de gauche ; il reste dans « À propos ».
- Déjà présents, inchangés : couleur d'accentuation de Windows (Paramètres > Couleurs) et style pastel des fenêtres annexes.
- Sécurité : aucune nouvelle opération du moteur administrateur ; aucune fonction d'apparence ne demande les droits, le réseau ni ne lance de programme ; le garde-fou automatique vérifie en plus qu'aucun XAML n'est lu depuis le disque et qu'aucune image ou ressource ne vient de l'extérieur.

**Sécurité** (les deux derniers points du rapport de sécurité du 29/10, choisis par le porteur pour la 0.8.4)

- **Confirmation affichée par le moteur administrateur lui-même** pour les actions les plus sensibles : fermer un programme, supprimer ou retirer le pilote graphique, réinstaller une sauvegarde de pilote, installer ou retirer PawnIO, marquer un nouveau constat « voulu ». Elle s'ajoute à celle de la fenêtre (une confirmation de plus) : la fenêtre de MAUS tourne sans droits, et un programme malveillant pourrait s'y glisser ; il ne peut pas, en revanche, cliquer dans une fenêtre d'un programme administrateur (Windows l'en empêche). « Non » est le choix par défaut. MAUS lancé lui-même « en tant qu'administrateur » ne la montre pas (il n'y a alors pas de moteur séparé).
- **Bibliothèques verrouillées** : la version exacte et l'empreinte de chaque bibliothèque téléchargée pendant la fabrication de MAUS sont enregistrées (`packages.lock.json`) ; sur GitHub, la fabrication refuse une bibliothèque différente.

## 0.8.3 — 29/10/2026 (jamais publiée seule, comprise dans la 0.8.4) — sécurité du moteur administrateur

Corrections (dernier chiffre, règle du porteur), trouvées en vérifiant le document de sécurité demandé par le Microsoft Store.

- **Mode limité bien séparé** (demande du porteur) : sans droits administrateur, toutes les options qui en ont besoin sont **grisées** (audit, corrections, annulation, réparation, mises à jour des logiciels, PawnIO, actions et sauvegardes de pilotes, points de restauration, audit hebdomadaire, choix protégés, fiche mémoire, latence, compteur d'images), et un bandeau en haut de la fenêtre propose « Toutes les fonctionnalités ». La demande d'autorisation de Windows ne vient plus que de ce bouton (ou de la fenêtre d'ouverture, ou de « Activer les capteurs avancés ») ; le relevé de partie et le benchmark ne la déclenchent plus (sans images par seconde ni température du processeur en mode limité). Après 15 minutes sans utilisation, le moteur s'arrête et les options redeviennent grises.
- **Avertissement si MAUS n'est pas dans un dossier protégé** (demande du porteur : « une sécurité de plus ») : avant de demander les droits administrateur, MAUS vérifie qu'il est installé dans un dossier que seuls les administrateurs peuvent modifier (Program Files, WindowsApps). Sinon (copie dans Téléchargements, sur le Bureau, sur une clé USB…), un virus aurait pu remplacer MAUS.exe et recevoir les droits à sa place : MAUS prévient et demande s'il faut continuer (réponse par défaut : non). Installé dans Program Files, où le mettent l'installateur, winget et le Store, MAUS n'affiche pas cet avertissement.
- **Protections de Windows activées sur MAUS lui-même** (demande du porteur : « une sécurité de plus contre les pirates et les virus ») : la fenêtre, le moteur et l'audit planifié refusent les bibliothèques (DLL) venues d'un partage réseau ou d'un fichier « intégrité basse » ; le moteur administrateur et l'audit planifié cherchent en plus celles de Windows d'abord dans System32, coupent les anciens points d'injection de DLL, et ne suivent pas une jonction de dossier créée par un compte non administrateur (RedirectionGuard). `SetProcessMitigationPolicy`, documentation de Microsoft ; rien n'est changé dans le reste de Windows.
- **Coupure du moteur par sécurité** (demande du porteur) : au bout de 3 connexions refusées (autre programme, mauvaise clé, demande rejouée ou modifiée), le moteur s'arrête de lui-même et MAUS prévient l'utilisateur (« faites une analyse avec Sécurité Windows »). Rien d'autre n'est fait : un arrêt du PC, envisagé, a été écarté car un programme malveillant aurait pu s'en servir pour éteindre le PC à volonté.
- **Fenêtre d'ouverture plus simple** (demande du porteur) : « Comment utiliser MAUS ? » présente les deux façons d'utiliser MAUS : le **mode limité**, sans droits administrateur (matériel, mesures en direct, processus, espace disque ; les options qui demandent ces droits sont grisées), et **toutes les fonctionnalités**, avec les droits administrateur (toute l'application). Boutons « Toutes les fonctionnalités » et « Mode limité ». Même explication dans Paramètres > Droits administrateur.
- **Protection contre le rejeu sur le canal entre la fenêtre et le moteur administrateur** (demande du porteur, à la suite des questions du Microsoft Store) : à chaque lancement du moteur, la fenêtre tire une clé secrète au hasard. Seule son empreinte passe sur la ligne de commande du moteur ; la clé est présentée une fois par le canal privé. Chaque demande est ensuite signée (HMAC-SHA256) et porte un numéro qui ne sert qu'une fois ; chaque réponse est signée pour sa demande. Une demande copiée, rejouée ou modifiée est refusée sans réponse.
- **Outils de Windows pris dans System32 et nulle part ailleurs** : un outil absent de System32 (par exemple `nvidia-smi.exe` d'un ancien pilote NVIDIA) était cherché dans les dossiers du PATH, dont certains sont modifiables sans droits administrateur ; un programme du même nom déposé là aurait été lancé avec les droits du moteur. Il est maintenant « introuvable » (l'audit le dit, comme sans carte NVIDIA).
- **Mise à jour des logiciels par winget** : si la liste avait été lue avant le démarrage du moteur (ou plus de 15 minutes avant), la mise à jour répondait « aucun logiciel choisi ». Le moteur relit maintenant la liste lui-même avant d'ouvrir la fenêtre (il ne reprend jamais celle de l'interface).
- **Benchmark lancé avec les droits administrateur** (quand le moteur tourne, pour la température du processeur) : il prend maintenant les mêmes protections de Windows que le moteur, et il n'utilise plus son cache de shaders du profil (compilés en mémoire, démarrage un peu plus long) ; sans droits, rien ne change.
- **« Ouvrir MAUS » après l'audit de la semaine** : la fenêtre s'ouvre maintenant normalement, sans droits administrateur (comme un double-clic), et l'audit s'arrête ; avant, elle s'ouvrait avec les droits de la tâche. Pour corriger, « Toutes les fonctionnalités » demande l'autorisation comme d'habitude.
- **Rapport de batterie** : toujours fait sans droits administrateur, même quand le moteur tourne (il est écrit dans le profil de l'utilisateur).
- **PresentMon** : le fichier reste verrouillé (ni modifiable, ni renommable, ni supprimable) entre la vérification de son empreinte et son lancement.
- **Dossier des sauvegardes de pilotes** (`%ProgramData%\MAUS\pilotes`) : le moteur le réserve lui-même à SYSTEM et aux Administrateurs (et refuse un lien) avant de lister, de sauvegarder ou de réinstaller un pilote ; avant, il comptait sur la protection posée par le journal.
- Directives de sécurité du porteur (27/10) : tailles calculées en arithmétique vérifiée (benchmark, PawnIO, topologie des cœurs, compteurs PDH), garde-fou automatique `SecurityGuardTests` (lancement de programmes, `cmd.exe`, mémoire réservée à la main, code `unsafe` permis seulement dans les fichiers relus), adresses des pages des Paramètres vérifiées avant ouverture, analyse CodeQL sur GitHub.
- Document `docs/store-security-design.md` : réponse aux dix points de la certification du Microsoft Store (opérations du moteur, commandes, périmètre des modifications, contrôles du canal privé, retour arrière).

## 0.8.2 — 27/10/2026 — nouvelles explications, nouvelles corrections, aide

Améliorations (dernier chiffre, règle du porteur), suggestions acceptées par le porteur.

**Aide et nouveautés**
- **Bouton « ? »** en bas de la barre de navigation et dans « À propos » : ouvre le site d'aide de MAUS.
- **« Quoi de neuf »** : à la première ouverture d'une nouvelle version, les nouveautés en quelques lignes (jamais à la toute première installation).
- Catalogue des pilotes graphiques revérifié le 27/10/2026, avec un rappel mensuel automatique sur GitHub.

**Nouvelles explications (lecture seule)**
- **« Pourquoi mon PC démarre lentement ? »** (M12) : temps avant le bureau et après, 5 derniers démarrages, et ce que Windows accuse le plus de ralentir le démarrage, cinq éléments au plus (programmes, pilotes, services, périphériques, stratégies ; événements 101 à 110 du journal Diagnostics-Performance). Vérifié sur le PC du porteur.
- **« Pourquoi mon PC se réveille la nuit ? »** (M05) : réveils notés par Windows sur 30 jours, appareils autorisés à réveiller le PC, tâches planifiées réglées pour le réveiller. Le type de cause brut de Windows n'est pas interprété (aucune source publiée). Vérifié sur le PC du porteur.
- **Écrans bleus** (M02) : les 5 derniers, avec code, nom officiel et paramètres, lien vers la référence de Microsoft ; MAUS rappelle que seul WinDbg (`!analyze -v`) désigne le pilote en cause. Défaut corrigé : le tableau des codes restait dans la langue du premier affichage.
- **Batterie** (M16 et Atelier > Mon PC) : le seuil d'usure de 80 % est retiré (aucune source publiée ; principe « aucune donnée inventée ») ; cycles de charge ; bouton « Rapport de batterie de Windows » (`powercfg /batteryreport`).
- **Wi-Fi autour de vous** (M18) : réseaux voisins comptés par bande et par canal, sans leur nom (vie privée), sans jugement d'encombrement (aucun seuil publié) ; bande d'après la fréquence (distingue enfin 2,4 et 6 GHz). Défaut corrigé : depuis Windows 11 24H2, Windows refuse ces informations sans l'accès à la position, et MAUS parlait d'un service arrêté ; il explique maintenant le refus et ouvre la page Localisation. **Pas encore vérifié sur un PC équipé du Wi-Fi.**
- **Points de restauration de Windows** (Historique) : liste, état de la protection, espace utilisé ; créer un point (vérifié après création) ; ouvrir l'outil de Windows pour revenir à un point.

**Nouvelles corrections (annulables, sauf mention contraire ; jamais pré-cochées)**
- **Tâches planifiées lancées à l'ouverture de session** (M12) : une correction par tâche d'un autre éditeur, jamais une tâche de Windows ; « Annuler » la réactive. Plan vérifié en lecture seule sur le PC du porteur ; **écriture réelle pas encore essayée.**
- **Recall** (M04, Pro et plus) : bloquer les instantanés par la stratégie officielle `DisableAIDataAnalysis` ; avertissement renforcé (d'après Microsoft, les instantanés déjà enregistrés sont supprimés) ; « Annuler » retire la stratégie. Sur Famille : renvoi vers Paramètres.
- **Copilot** (M04) : n'est plus annoncée comme corrigeable, car aucune correction n'existait ; la stratégie de Microsoft qui la retire (`RemoveMicrosoftCopilotApp`) ne cite pas Famille, et sa page n'est pas claire pour Pro. Bouton vers Applications installées.
- **« Valeurs Windows » des effets visuels** (M06, option avancée) : chaque case de « Options de performances », sauf celle des miniatures, revient à la valeur que Windows déclare lui-même sur le PC (lue dans le registre, rien n'est codé en dur) ; la stratégie Widgets posée par MAUS est retirée. Plan vérifié en lecture seule sur le PC du porteur.
- **Fréquence de l'écran** (M14) : bouton « Essayer la fréquence maximale » sur le constat, sans changer la résolution ; essai sans enregistrement, fenêtre « Garder ? » et retour automatique après 15 secondes sans réponse. HDR : toujours aucune bascule automatique, liens vers Paramètres. **Pas encore essayé sur un vrai écran.**

**Petit mot** : une Radeon VII dans « Mon PC » reçoit un message, c'est la carte préférée du créateur de MAUS.

## 0.8.1 — 22/10/2026 — autorisation administrateur seulement quand il le faut, onglet Mémoire Intel

Améliorations et corrections (dernier chiffre, règle du porteur).

- **MAUS s'ouvre sans demander l'autorisation administrateur** (demande du porteur, pour le Microsoft Store qui a refusé la 0.8.0 au motif 10.6.3 sur `allowElevation`) : aucune fenêtre de Windows à l'ouverture, et aucun moteur lancé. Le moteur administrateur (même liste fermée d'opérations, même canal privé réservé à l'utilisateur et à la fenêtre qui l'a lancé) démarre seulement au premier clic sur une action qui en a besoin : audit, appliquer ou annuler une correction, historique des corrections, réparation de Windows, actions sur les pilotes, capteurs avancés PawnIO (nouveau bouton « Activer les capteurs avancés »), fiche mémoire, latence des pilotes, compteur d'images, audit de la semaine. Un refus n'annule que cette action : MAUS reste utilisable sans droits (Mon PC, mesures en direct sans pilote, processus, stockage, benchmark).
- **Le moteur s'arrête seul après 15 minutes sans demande** (jamais au milieu d'une demande), ou à la fermeture de la fenêtre : les droits administrateur ne restent pas ouverts inutilement. L'action suivante redemande l'autorisation ; avant de préparer des corrections, le nouveau moteur refait d'abord son propre audit (lecture seule).
- **À l'ouverture, une fenêtre de MAUS propose d'activer toutes les fonctionnalités** : « Oui » déclenche la demande d'autorisation de Windows ; « Non » laisse MAUS en lecture seule, et chaque action qui a besoin de ces droits les redemande au moment voulu. Une case évite de revoir cette fenêtre, et les Paramètres permettent de la remettre.
- **Benchmark** : si PawnIO est installé, l'autorisation de Windows est demandée avant de le lancer, pour surveiller aussi la température du processeur ; un refus ne l'empêche pas de partir, avec la seule surveillance de la carte graphique.
- **Paquet du Microsoft Store** : l'état des fichiers de Windows se lit maintenant avec l'outil `dism.exe` de Windows (`/CheckHealth`, lecture seule) ; l'ancienne méthode y échouait.
- **Choix de l'utilisateur en deux fichiers** : ceux de l'affichage (langue, thème, compteur d'images, moteur de recherche, avertissements acceptés) dans `%LOCALAPPDATA%\MAUS\settings`, lus et écrits sans droits ; ceux qui guident l'audit et les corrections (constats « voulus », profil Game Bar, alimentation du portable) restent dans le dossier réservé aux administrateurs et ne passent que par le moteur. À la première ouverture de la 0.8.1, la fenêtre des avertissements revient une fois ; les autres choix d'affichage sont repris dès la première action administrateur.
- Vérifié à l'écran sur le PC du porteur : aucune demande de Windows à l'ouverture, demande une seconde après le clic sur « Lancer l'audit », audit complet par le moteur.

D'après un essai sur un autre PC (Intel Coffee Lake, DDR4-4000) :

- **Horloge mémoire doublée** (Intel Core 6e à 10e génération) : MAUS affichait « Horloge mémoire 4000 MHz (8000 MT/s) » et « DDR4-8000 » pour une mémoire à 4000 MT/s (« DDR4-6400 » pour un kit 3200). Le calcul suit la fiche d'Intel et CoreFreq, et il est juste sur le PC du porteur (comparé à CPU-Z) : aucune source publiée n'explique l'écart. MAUS ne devine donc pas : il compare l'horloge avec la vitesse que le BIOS déclare à Windows. Même vitesse : confirmée. Exactement le double : divisée par deux, avec une note qui le dit. Autre écart : affichée, avec une note qui invite à comparer avec CPU-Z. La fiche copiée contient maintenant le rapport et la référence lus dans le registre, pour comprendre un écart futur.
- **Durées en nanosecondes** : elles suivent l'horloge corrigée (à 4000 MT/s : tRFC 700 = 350 ns, tREFI 15600 = 7800 ns) ; la latence CAS a maintenant sa durée (tCL 19 = 9,5 ns).
- **tRCD et tRP** : sur ces processeurs, le contrôleur n'a qu'une seule valeur pour les deux (fiche Intel, registre TC_PRE : « tRP (and tRCD) »). Ils s'affichent sur une ligne « tRCD / tRP », avec une note : un tRP réglé plus bas que tRCD dans le BIOS n'est pas appliqué.
- **tWR et tRTP** : affichés, marqués « déduit » (le contrôleur n'a pas de registre pour eux) : tWR = tWRPRE − tCWL − 4 et tRTP = tRDPRE, la relation que coreboot utilise pour programmer les contrôleurs Intel (norme JEDEC, rafales de 8).
- **Comparaison de deux fiches** : la vitesse s'appelle « Débit mémoire » et s'exprime en MT/s (avant : « Horloge mémoire 3200 → 4000 MHz », qui étaient en fait des MT/s). Une fiche enregistrée avant la 0.8.1 montre donc une fois l'ancienne ligne disparue et la nouvelle apparue.

## 0.8.0 — 12/10/2026 — interface sans droits administrateur, revue de sécurité

Modification majeure (chiffre du milieu, accord du porteur : « ok pour la 0.8.0 »). Suite d'une revue de sécurité et de stabilité en onze points (P0 à P2) : chaque point a d'abord été vérifié dans le code, puis corrigé s'il était réel.

- **L'interface tourne sans droits administrateur** (P0). Tout ce qui lit le système en profondeur ou le modifie est fait par un second processus, le **moteur** (`MAUS.exe --engine`), lancé avec la demande d'autorisation de Windows (le même écran qu'avant) et relié à l'interface par un canal privé :
  - canal au nom aléatoire, réservé au compte de l'utilisateur et refusé au réseau ; chaque côté vérifie par Windows l'identité du processus en face ;
  - le moteur n'accepte qu'une **liste fermée d'opérations** et ne reçoit jamais d'écriture ni de commande toute faite : les corrections sont désignées par leur identifiant et reprises dans son propre plan, les fenêtres de commande (DISM, winget, pnputil) sont construites par lui, un processus à arrêter est relu par lui, chaque identifiant, dossier et réglage est vérifié ;
  - le moteur s'arrête avec l'interface ; autorisation refusée : **mode limité** (audit sans droits, aucune correction), dit à l'ouverture ;
  - un navigateur, une boîte de dialogue ou une image ouverts par l'interface n'ont plus les droits administrateur.
- **Retours arrière incomplets** (P0) : une correction en échec dont la remise des valeurs d'origine échouait aussi était rangée « échec, origine remise », et la modification restait dans Windows sans bouton « Annuler ». Elle reste maintenant visible (« à reprendre »), « Annuler » réessaie, et MAUS le signale à l'ouverture.
- **Opérations qui survivaient à l'annulation** (P0) : la recherche Windows Update est interrompue dans Windows au délai ou à l'annulation (avant : abandonnée sur un fil, elle continuait) ; une commande lancée par MAUS (winget…) est arrêtée aussi quand l'utilisateur annule.
- **Arrêt de sécurité du benchmark** (P0) : arrêt si la carte graphique atteint son seuil de ralentissement ou si le processeur dépasse sa limite de plus de 5 °C (seuils donnés par les puces, mêmes règles que les tests de stabilité).
- **Faux « stable »** (P1) : le test cœur par cœur ne dit plus « tous les cœurs ont tenu, aucune erreur WHEA » si des cœurs n'ont pas été testés ou si le journal WHEA est illisible ; un test qui n'a rien vérifié n'a pas de verdict ; un test du processeur interrompu dans le benchmark n'est plus enregistré comme complet.
- **Confiance** (P1) : un programme lancé depuis un dossier de Windows modifiable par un simple utilisateur (C:\Windows\Temp, Tasks…) n'est plus « Composant de Windows » ; le fichier de la tâche de l'audit de la semaine n'est plus écrit dans le dossier temporaire de l'utilisateur (il pouvait y être remplacé avant sa lecture) mais dans un dossier réservé aux administrateurs.
- **Tests sur GitHub** (P1) : compilation sans avertissement et tous les tests à chaque envoi ; l'installateur n'est fabriqué que s'ils passent.
- **Comparaison des benchmarks** (P2) : édition du benchmark (scènes et étalonnage changés en 0.7.5), interface, passe interrompue et tests différents sont signalés ; score combiné comparé seulement entre mêmes tests ; « comparer avec la précédente » et la courbe ne prennent que des passes comparables.
- **Versions identifiables** (P2) : le commit de fabrication est affiché à côté du numéro (À propos, `maus --version`, journaux) ; l'installateur porte une attestation de provenance vérifiable (`gh attestation verify`).
- **Code plus simple à maintenir** (P2) : l'interface ne parle plus qu'au moteur (une seule interface d'opérations), au lieu d'appeler directement le registre, WMI, le journal et les outils de Windows.

- **Images hors de la mémoire pendant le benchmark** (demande du porteur) : les vignettes des scènes, qui servent à l'image du résultat, ne sont plus gardées en mémoire du début à la fin (environ 15 Mo) ; chacune est réduite tout de suite à 480 × 270 et rangée dans un fichier temporaire (`%TEMP%\MAUS-benchmark-…`), effacé à la fin.
- Page Benchmark : l'image du résultat est chargée à la taille de son affichage (800 pixels de large au plus) au lieu de 1920 × 1080.
- Sécurité du dépôt GitHub : fichier `SECURITY.md` (signalement privé des failles), alertes Dependabot, détection des secrets, branche `main` protégée.
- Moins de langages : plus de Python dans le projet (outil des traductions réécrit en C#).
- **Règles de la NASA pour un code sûr** (« Power of 10 », G. Holzmann, JPL), adaptées au C# (demande du porteur) :
  - **sécurité** : les bibliothèques de Windows appelées par MAUS ne sont cherchées que dans System32 (un fichier piégé du même nom ailleurs ne peut plus être chargé avec les droits administrateur) ;
  - **mémoire** : la requête de Windows qui liste les processus est rendue (elle fuyait à chaque programme Curve Optimizer et à la fermeture de l'Atelier) ;
  - **boucles et récursion bornées** : l'analyse de l'espace disque s'arrête à 256 niveaux de dossiers (un dossier imbriqué des milliers de fois fermait MAUS sans message), le calcul des chenilles des chars et les tirages au hasard du test processeur ne peuvent plus tourner sans fin ;
  - **paramètres vérifiés** : 199 paramètres de fonctions publiques refusent une valeur vide avec un message clair ;
  - **fonctions courtes** : plus aucune fonction de plus de 120 lignes (six découpées, comportement identique : tests, audit réel, image du benchmark identique au pixel près) ;
  - avertissements du compilateur : toujours 0 ; au niveau le plus strict de Microsoft, les avertissements restants sont des choix vérifiés (règles faites pour les bibliothèques, hasard non cryptographique du benchmark…). Les règles 3 (pas d'allocation de mémoire), 8 (préprocesseur) et 9 (pointeurs de fonction) ne s'appliquent pas au C#.

## 0.7.6 — 10/10/2026 — compteur d'images par seconde réactif, stabilité

Corrections (dernier chiffre, règle du porteur). Demande du porteur : « la fenêtre de surveillance par-dessus les jeux […] les FPS mettent 50 ans à calculer correctement », puis recherche de défauts et d'améliorations de stabilité.

- **Compteur d'images par seconde** (fenêtre de surveillance et compteur au-dessus du jeu), mesuré sur le PC du porteur avec une fenêtre d'essai à rythme imposé (60, puis 200, puis 90 images par seconde, une pause, puis 60) :
  - le chiffre en grand est celui de la **dernière seconde** (« En ce moment ») ; la moyenne des dix dernières secondes est écrite à côté. Un changement de rythme est suivi en 1 à 2 secondes, contre une dizaine avant (la moyenne de dix secondes traînait) ;
  - affichage rafraîchi deux fois par seconde ; chiffre affiché dès 20 images (1,3 s après le lancement du jeu au lieu de 3 s), le 1 % le plus lent à partir de 100 images seulement ;
  - **après une pause** du jeu (menu, fenêtre réduite, chargement), l'image qui contient la pause ne fausse plus le résultat : à la reprise, MAUS affichait 7 images par seconde au lieu de 60, et la moyenne restait faussée dix secondes ;
  - un jeu fermé ou en pause n'est plus affiché avec son dernier chiffre : retour à « en attente d'un jeu » après 3 secondes sans image ;
  - Windows livre les images à PresentMon par lots d'environ une seconde : c'est le retard minimal, mesuré ;
  - PresentMon ne suit plus le compositeur de Windows ni MAUS (moins de travail) ; s'il s'arrête de lui-même, MAUS le dit au lieu d'attendre indéfiniment.
- **Fermer la fenêtre de surveillance pendant la mesure figeait MAUS jusqu'à 8 secondes** (arrêt de PresentMon sur le fil de l'interface ; probablement le gel de 7 s noté le 07/10 sur le PC du porteur). PresentMon est maintenant arrêté tout de suite et sa session d'écoute refermée en arrière-plan ; à la fermeture de MAUS, cet arrêt est attendu pour ne jamais laisser de session ouverte. Vérifié dans l'interface : fermeture en 4 ms, aucun PresentMon ni session restants.
- **Benchmark** : un plantage du pilote graphique signalé par un appel ordinaire de Direct3D (carte retirée, bloquée, réinitialisée) est reconnu comme tel : les résultats déjà mesurés sont gardés et la page Benchmark l'explique, au lieu d'un arrêt sans message. Les autres refus de Direct3D ou de Windows sont expliqués aussi.
- **Stabilité** : une erreur imprévue dans l'action d'un bouton est notée dans le journal et expliquée, mais ne ferme plus tout MAUS.
- **M11** : un SSD NVMe dont le journal de santé est lu n'est plus signalé « ne transmet pas ses compteurs de fiabilité » (faux sur le PC du porteur) ; le texte des tests actifs dit que la température du processeur se lit dans l'Atelier avec PawnIO, à la demande.
- **M12** : une entrée de démarrage dont le programme a été effacé affiche « programme introuvable » au lieu de « éditeur inconnu ».

## 0.7.5 — 06/10/2026 — benchmark complété

Numéro choisi par le porteur. Suggestions acceptées par le porteur (« 1 ok 3 ok 4 ok 5 ok 6 ok 7 ok ») et demandes sur le champ de bataille.

- **Lancer de rayons : « Galerie des glaces »** (nouveau test, DirectX 12). Une galerie baroque de 40 m, inspirée de Versailles : dix fenêtres font face à dix arcades de miroirs, et deux grands miroirs aux extrémités se renvoient la salle à l'infini. Statues en or, en chrome, en verre et en marbre, six lustres de cristal, sol de marbre ciré, voûte peinte, jardins derrière les fenêtres.
  - Tout est calculé rayon par rayon par la carte (DirectX Raytracing 1.1) : reflets nets en cascade, réfraction du verre et du cristal, ombres douces du soleil, lumière renvoyée par les murs, rayons de soleil dans la poussière.
  - Il faut DirectX 12 et une carte qui gère le lancer de rayons matériel. MAUS le vérifie ; sinon il passe le test et dit pourquoi dans le bilan.
  - Son score est **compté à part**, hors score combiné : les cartes sans lancer de rayons restent comparables. Une case de la page Benchmark permet de l'écarter.
  - Ses shaders (modèle 6.5) sont compilés pendant la fabrication de MAUS par le compilateur DXC de Microsoft, qui n'est pas livré avec MAUS.
- **« Cabinet de curiosités »** (nouvelle scène, textures) : des objets scannés de Poly Haven (licence CC0 : buste, cheval, vases, lanterne, appareil photo, réveil, éléphant, service à thé, katana) sur une table en bois de rose vernie, un parquet en point de Hongrie. Lumière d'un vrai ciel HDR, reflets dans la table et le parquet, relief par parallaxe, ombres douces et ombres de contact, rayons de lumière dans la poussière, flamme de bougie, profondeur de champ. Les auteurs sont cités dans `THIRD-PARTY-NOTICES.md`.
- **Champ de bataille retravaillé** (demandes du porteur) : un vrai sol vallonné, calculé pixel par pixel avec l'ombre des collines, des dizaines de milliers de pierres et des traces de chenilles. Les chars sont plus beaux et posés sur le relief. Un obus perce un trou dans le blindage ; la tourelle arrachée retombe et se pose sur le sol sans le traverser ; le char brûlé ne noircit qu'autour des ouvertures. Fumée en volume.
- **Capteurs pendant la mesure** : température, fréquence et puissance de la carte graphique et du processeur, et ralentissements signalés par la carte (chaleur, protection matérielle), avec un conseil dans la page Benchmark.
- **Image du résultat à partager** : scores, vignettes des scènes prises pendant la mesure, matériel et capteurs, sans aucune donnée personnelle. Boutons Copier, Ouvrir et Afficher dans le dossier.
- **Comparer** avec le résultat d'un ami (une ligne « MAUS-BENCH-1 » dans le texte copié, relue sans serveur) ou avec sa passe précédente : écart test par test, avertissement si les résolutions diffèrent.
- **Mode 720p léger** pour les cartes intégrées et les petits portables : les mêmes scènes, allégées, avec leurs propres points.
- **Durées** : cinq scènes de 1 min 36 (8 minutes de carte graphique), une minute de lancer de rayons, deux minutes de processeur : une douzaine de minutes en tout, annoncées dans la page et sur l'écran d'accueil du benchmark.
- **Nouvel étalonnage** : toutes les références de la machine de référence (Core i7-8700K, GeForce RTX 2080 Ti) ont été remesurées en 720p, 1080p, 1440p et 4K, en passes à vitesse réelle.
- **Bilan simplifié** (demande du porteur) : les points n'annoncent plus la machine de référence (« 10 000 = … »), les processeurs récents la dépassent de loin. Le bilan montre le nom, les points et les images par seconde de chaque test ; deux fois plus de points = deux fois plus rapide, à résolution égale. Le détail (capteurs, 1 % des images les plus lentes) reste dans la page Benchmark.
- **Tests de la mémoire vive et de la mémoire vidéo au maximum** (Atelier > Tests, demande du porteur) : par défaut, toute la mémoire libre, quelle que soit la quantité installée (16, 24, 32, 64 Go…). MAUS laisse seulement une marge à Windows (1 Go, ou un seizième de la mémoire) et à l'affichage (256 Mo, d'après le budget de mémoire vidéo que Windows accorde à MAUS). Les tailles plus petites restent au choix, pour un test plus rapide.
- Bilan d'une passe partielle : le score du composant testé passe au premier plan. Bouton Benchmark sur l'accueil.
- **Pastel dans les dernières fenêtres annexes** : À propos, Demander de l'aide, mises à jour des logiciels, avertissement du premier lancement, choix du portable, notification.

## 0.7.1 — 06/10/2026 — benchmark visuel

Modification majeure, numéro choisi par le porteur.

- **Benchmark visuel** (demande du porteur), avec sa **page dans le menu de gauche** : environ dix minutes en plein écran, dans un processus séparé (un plantage du pilote graphique n'emporte pas MAUS). Interface graphique au choix : **DirectX 12** (recommandé) ou **DirectX 11**. Le même moteur sert aux deux, et les deux donnent la même image.
  - **Page Benchmark** : choix des tests (complet, carte graphique seule, processeur seul), de l'interface graphique et de la résolution, durée annoncée. Elle affiche le dernier résultat : score combiné, une carte par composant avec une barre par test, point fort et point faible. On y trouve aussi l'historique des passes avec sa courbe, et un bouton « Copier le résultat » pour un forum : seulement le matériel, aucune donnée personnelle. Le bilan est gardé dans `%LOCALAPPDATA%\MAUS\benchmark-history.json` ; les passes d'essai accélérées n'y vont pas.
  - **Mise en scène** : chaque scène s'ouvre sur un générique (sortie du noir, titre en grand pendant la mise en route non mesurée) et se ferme en fondu. Une courbe montre les temps des dernières images pendant la mesure. Le bilan est animé : le score défile, les barres se remplissent.
  - **Carte graphique**, quatre scènes de 2 minutes, chacune pousse une capacité à fond :
    - « Anneau de la géante » (géométrie) : 540 000 petits rochers taillés qui ne se touchent pas, plus de 100 millions de triangles par image avec les ombres du soleil, la planète géante presque toujours à l'image ;
    - « Champ de bataille » (effets, idée du porteur) : 24 chars explosent l'un après l'autre : boule de feu, tourelle projetée, éclats qui rebondissent, colonnes de fumée, des centaines de milliers de particules ;
    - « Collision galactique » (bande passante) : 5,5 millions d'étoiles et de nuages de gaz simulés par la carte et superposés à chaque image ;
    - « Forge fractale » (calcul pur) : une Mandelbox éclairée par un orbe, avec des rayons de lumière volumétriques.
  - **Résolution de calcul au choix** : 1080p natif (recommandé, demande du porteur), 1440p ou 4K (très exigeant). Chaque résolution a ses propres points de référence : les scores ne se comparent qu'à résolution égale.
  - **Test standard pour comparer toutes les cartes** (demande du porteur) : en 1080p, chaque scène tourne à plus de 24 images par seconde sur la machine de référence, pour qu'une carte modeste puisse le faire tourner correctement. La 4K reste là pour mettre les très grosses cartes à genoux.
  - **Chars détaillés** : vraies chenilles (92 maillons avec crampons de chaque côté), barbotin denté, galets, rouleaux, jupes, tourelleau, lance-pots fumigènes, antenne. Trois camouflages (désert, forêt, gris), panneaux de blindage, poussière et usure.
  - **Textures plus riches** : rochers fissurés avec veines minérales et glace, désert avec cailloux et traînées de vent, fractale aux reflets d'émeraude et de saphir.
  - **Animations, ombres et reflets** (demande du porteur) : les chars avancent en colonne, tiennent leur position, pivotent leur tourelle et tirent (flamme de bouche qui éclaire, traceur de l'obus) avant d'exploser ; la planète géante projette son ombre sur les rochers ; la glace reflète la planète et le ciel ; le métal des chars reflète le ciel du soir ; mirage tremblant au ras de l'horizon du désert ; le soleil tourne lentement autour de la fractale et ses ombres balaient la structure.
  - **Processeur** : rendu par lancer de rayons sur tous les cœurs (image en 1080p natif) puis sur un seul, et calcul vectoriel en double précision (ensemble de Mandelbrot, 2, 4 ou 8 calculs à la fois selon le processeur).
  - **Points** : 10 000 = la machine de référence (Core i7-8700K et GeForce RTX 2080 Ti, mesurée par le projet). Deux fois plus rapide = deux fois plus de points. Scores de la carte graphique, du processeur et combiné (moyenne qui pénalise le déséquilibre). Le bilan donne aussi le point fort et le point faible, et le 1 % des images les plus lentes.
  - Toutes les scènes sont calculées par formules, écrites pour MAUS. La bibliothèque Vortice (licence MIT) donne accès à DirectX (voir `THIRD-PARTY-NOTICES.md`).

## 0.6.2 — 06/10/2026

Nouvelles fonctions pour les joueurs et les connaisseurs (améliorations : dernier chiffre). Les calculs s'appuient sur des sources publiées.

- **Compteur d'images par seconde en direct** (demande du porteur), dans la fenêtre de surveillance, qui peut rester au-dessus du jeu. Il donne, sur les dix dernières secondes : la moyenne, le 1 % et le 0,1 % les plus lents, et la part de travail de la carte graphique. Il compare aussi à la fréquence de l'écran principal et explique ce qui limite.
  - **Carte graphique ou reste du PC** : MAUS compare le temps de travail de la carte graphique à la durée de chaque image (méthode « GPU Busy » d'Intel). Proche de 100 %, la carte graphique limite. Nettement en dessous, ce sont le processeur, la mémoire ou une limite d'images (V-Sync, limiteur du jeu) qui freinent.
  - **Fréquence de l'écran** : atteindre la fréquence de l'écran, c'est déjà bien. Au-delà, le gain est surtout la réactivité (latence, selon NVIDIA), utile dans les jeux compétitifs (CS2, Valorant), beaucoup moins dans un jeu d'aventure (Red Dead Redemption 2, Cyberpunk 2077).
  - Les bornes « proche » (95 %) et « nettement en dessous » (85 %) sont celles qu'utilise déjà le bilan du relevé de partie. Ce sont des repères de MAUS, pas des normes publiées.
- **Relevé de partie** : il mesure maintenant les images par seconde du jeu (moyenne, 1 % et 0,1 % les plus lents), avec la même explication. La mesure se fait avec **PresentMon** d'Intel (gratuit, licence MIT), livré avec MAUS. PresentMon ne fait qu'écouter les événements d'affichage de Windows. MAUS ne le lance que si le fichier est exactement celui signé par Intel, et l'arrête avec la mesure.
- **Santé des SSD NVMe** (module 11) : réserve de cellules et seuil du fabricant, alertes déclarées par le disque, usure estimée, heures d'utilisation, données écrites, erreurs. La lecture se fait sans droits administrateur et sans accès en écriture au disque. Les verdicts viennent uniquement de ce que déclare le disque.
- **Idées reçues que MAUS ne suit pas** (onglet Corrections) : nettoyeurs de registre, suppression du fichier d'échange, nombre de processeurs dans msconfig, horloge HPET et « dynamic tick », défragmentation des SSD. Chacune a sa source chez Microsoft et un bouton « Voir la source ».
- **Compteur au-dessus du jeu** (demande du porteur) : pendant la mesure, une petite fenêtre affiche les images par seconde par-dessus le jeu, avec le 1 % et le 0,1 % les plus lents et la part de travail de la carte graphique. Sa taille (60 à 250 %), son opacité (20 à 100 %) et son coin d'écran sont réglables et gardés en mémoire.
  - Les clics la traversent, et MAUS n'injecte rien dans le jeu : c'est précisément l'injection que surveillent les anti-triche.
  - Elle est visible en fenêtré et en plein écran fenêtré. En plein écran exclusif, Windows l'affiche grâce aux « optimisations du plein écran » (DirectX Developer Blog), dans la plupart des jeux récents mais pas dans tous.
- **Latence des pilotes** (Atelier > Tests), pour les craquements audio et les micro-saccades. MAUS écoute la trace du noyau de Windows (DPC et interruptions, définitions de Microsoft) pendant 10 s à 1 min, sans rien modifier, puis nomme les pilotes qui ont gardé le processeur le plus longtemps d'affilée. Aucun seuil n'est inventé. Administrateur requis. La mesure a été vérifiée sur le PC du porteur (carte réseau, affichage NVIDIA, son).
- **Pages plus découpées** (demande du porteur) :
  - Atelier > Pilotes est organisé en trois zones numérotées et colorées : la carte graphique, tous les pilotes, puis les outils rangés par usage (liste, sauvegardes, Windows Update). La note sur les dates anciennes passe dans un dépliant.
  - Atelier > En direct a trois zones séparées : les mesures, le relevé de partie et les capteurs avancés.
  - Dans la fenêtre de surveillance, les réglages du compteur sont repliés.
- Recherche « ce qui manque pour les experts ». Une seule piste reste en attente : nommer le pilote en cause d'un écran bleu. Elle ne peut pas être vérifiée sans un vrai vidage d'écran bleu, et il n'y en a aucun sur le PC du porteur.

## 0.6.1 — 05/10/2026

Améliorations proposées au porteur et acceptées (« tu peux tout faire ») : améliorations et corrections, dernier chiffre (règle du porteur).

- **« Corriger » sur chaque constat corrigeable** : le bouton coche la ou les corrections du constat, les remonte en tête de liste, les entoure et ouvre l'onglet Corrections. Rien n'est appliqué avant que vous cliquiez sur « Appliquer ».
- **Un seul constat par sujet** : Secure Boot, signalé par les modules 1 et 8, n'apparaît plus qu'une fois dans « À traiter d'abord », avec la mention « Aussi signalé par ».
- **Liens web** : une adresse écrite dans un conseil est réduite au nom du site (« www.msi.com »), et un bouton « Ouvrir la page web » ouvre l'adresse complète.
- **Voyant juste** : un module qui n'a que des constats conformes et des informations est vert, et non plus gris comme un module non vérifié (liste des modules, rapport HTML).
- **Phrases plus naturelles** : « 18 corrections proposées », « 0 problème · 4 à surveiller · 20 optimisations », « Score stable depuis le … » ou « En hausse de 6 points depuis le … ». La ligne d'état donne l'heure de l'audit au lieu de répéter les comptes. Le nom de la langue n'est plus coupé dans la barre de navigation.
- **Avant / après** : après les corrections, « Score de santé : 80 → 86 (+6). » en tête du compte rendu et sur l'accueil.
- **Récapitulatif avant d'appliquer** : la confirmation liste les corrections, regroupées selon le moment où leur effet sera complet (immédiat, Explorateur, prochaine session, redémarrage du PC).
- **Corrections rangées par module**, sous des titres repliables avec leur nombre.
- **Carte « Bienvenue »** au tout premier lancement : MAUS en trois étapes.
- **Pastel dans les fenêtres annexes** (Paramètres, surveillance, « Pourquoi ce score ? »).
- **Correction (signalée par le porteur)** : en passant en thème sombre pendant que MAUS était ouvert, les cartes restaient en pastel clair, avec un texte blanc illisible dessus. WPF figeait les couleurs rangées dans les ressources : elles sont maintenant remplacées par des copies neuves à chaque changement de thème.

## 0.6.0 — 05/10/2026

Nouvelle présentation, demandée par le porteur (modification moyenne : chiffre du milieu). Rien ne change dans ce que MAUS lit ou corrige.

- **Accueil plus simple** : une carte « prochaine étape » guide l'utilisateur. Avant l'audit, elle propose de le lancer. Dès la fin de l'audit, elle annonce le nombre de corrections proposées, avec un bouton **« Corriger maintenant »**. Les quatre familles M·A·U·S sont des tuiles colorées. Quatre outils restent en cartes (PC lent, tester, mon matériel, demander de l'aide), les autres deviennent de petits boutons.
- **Constats par importance** : par défaut, seulement ce qui demande une action (problèmes, points à surveiller, optimisations), du plus grave au plus léger, tous modules confondus, avec le module d'origine. Ce qui est conforme, les informations et les points illisibles se déplient à la demande (« Voir le reste »). La vue « Par module » existe toujours, sans les constats conformes sauf si on coche « Afficher aussi ce qui est conforme ». « Corriger maintenant » est aussi en haut de cette page.
- **Corrections allégée** : la liste des corrections occupe le centre de la page (elle était écrasée par les panneaux). « Appliquer » et le point de restauration restent visibles en bas. Les autres outils, vos choix et « Soyons honnêtes » sont sous la liste, séparés par de petites barres. Chaque correction est teintée selon sa nature : recommandée, au choix, avancée ou avec avertissement. Les détails techniques s'ouvrent par un simple lien.
- **Atelier > Tests** : trois parties titrées et séparées (Stabilité, Vitesse, Historique). Chaque test a sa carte de couleur et sa pastille. La sécurité et la fenêtre de surveillance sont réunies en une seule carte, et l'arrêt d'un test en cours apparaît dans une carte rose.
- **Couleurs pastel partout**, en thème clair comme en thème sombre (teintes sourdes et texte clair), avec un texte toujours bien contrasté. En contraste élevé, Windows garde ses propres couleurs. Fiches de « Mon PC », mesures « En direct » et Historique comprises.

## 0.5.3 — 05/10/2026

Corrections (règle du porteur : dernier chiffre). Sept défauts trouvés par une deuxième analyse complète, acceptés par le porteur (« OK pour TOUS »), corrigés puis relus.

- **Tests longs plus prudents** : pendant un test du processeur, de la mémoire ou de la carte graphique, MAUS s'arrête de lui-même si ses mesures ou la température cessent de répondre (sans elles, l'arrêt automatique en cas de surchauffe ne peut plus fonctionner). Les alarmes « carte graphique très chaude » (90 °C) et « zone thermique » (95 °C) sont retirées, faute de seuil publié (principe « aucune donnée inventée ») : seuls le seuil donné par la carte, celui du processeur et la mémoire pleine déclenchent encore une alarme.
- **Score honnête quand un module échoue** : un module en erreur ou en délai dépassé était compté comme « tout va bien ». Le score est maintenant dit « partiel », n'est pas gardé dans l'historique, et la famille concernée est marquée « non vérifiée ». Même chose pour les corrections dont l'effet n'a pas pu être relu.
- **Dates et nombres dans la langue choisie** : dates courtes, virgule ou point, « Go » ou « GB » suivent la langue de MAUS (avant : format français figé partout). Les exports CSV suivent le format régional de Windows (séparateur, virgule décimale), celui qu'attend Excel. Les messages des outils de Windows (schtasks, powercfg…) sont lus dans la bonne page de code : plus d'accents cassés.
- **Filet de sécurité complet** : une erreur sur un autre fil que celui de la fenêtre, ou dans une tâche lancée en arrière-plan, laisse maintenant une trace dans `%LOCALAPPDATA%\MAUS\logs` et un message sur place, au lieu de fermer MAUS sans explication ou de disparaître. La recherche Windows Update ne peut plus faire tomber MAUS (réponse inattendue = constat « indéterminé »).
- **Un seul MAUS à la fois, sans trou** : « Ouvrir » après l'audit hebdomadaire ramène le MAUS déjà ouvert au lieu d'en ouvrir un second, et montre les avertissements s'ils n'ont jamais été acceptés. L'outil en ligne de commande `maus` n'est jamais fermé par l'application.
- **Vos fichiers jamais écrasés par erreur** : un fichier de MAUS momentanément illisible (ouvert par un antivirus, une sauvegarde) était pris pour un fichier vide, puis réécrit : choix « voulus », accord des avertissements, historique des scores ou séance du journal pouvaient être perdus. MAUS retente maintenant la lecture, garde les choix en mémoire sans toucher au fichier s'il reste illisible, et garde une copie (`….illisible-AAAAMMJJ-HHMMSS`) d'un fichier abîmé avant de le remplacer. Toutes les écritures sont « tout ou rien » : une coupure laisse l'ancien fichier ou le nouveau, jamais un fichier à moitié écrit.

## 0.5.2 — 29/09/2026

Corrections et petites améliorations (règle du porteur : dernier chiffre). Trouvées par une analyse complète du logiciel (trois angles : vitesse, solidité, clarté pour l'utilisateur), chaque correction vérifiée par un agent chargé de la réfuter avant d'être faite.

- **Tests du matériel** : cliquer « Arrêter le test » pendant la préparation (tests de la mémoire vive, de la mémoire vidéo, du disque) fermait MAUS avec « erreur inattendue ». Le test s'arrête maintenant proprement, « interrompu ». Un historique des scores illisible ne remplace plus le verdict d'un test par « le test n'a pas pu se dérouler ».
- **Une correction interrompue reste annulable** : si MAUS est fermé (ou le PC coupé) pendant qu'une correction s'écrit, elle restait inscrite « en attente » dans le journal, et « Annuler » l'ignorait alors que la valeur avait peut-être changé. Elle est maintenant affichée dans l'Historique (« interrompue : peut-être appliquée ») et « Annuler » la remet si la nouvelle valeur est en place. Fermer MAUS pendant des corrections demande confirmation ; « Annuler » attend la fin des corrections en cours.
- **Heure réelle dans le journal** : les corrections et les annulations portaient l'heure du dernier audit, parfois vieille de plusieurs heures.
- **Rapport HTML** : il promettait « ni nom d'utilisateur, ni nom de PC » mais pouvait recopier des chemins comme `C:\Users\<nom>\Téléchargements` (exclusions de Defender). Nom d'utilisateur, dossier du profil, nom du PC et e-mails sont maintenant masqués dans tous ses textes.
- **Onglet Corrections** : les réponses de « Mettre à jour les logiciels », « Enregistrer le rapport » et des choix (audit automatique…) s'affichaient sur un autre onglet ; elles apparaissent maintenant sur place, avec une barre de progression pendant la recherche winget.
- **Honnêteté** : « Pilote à jour » passe en information quand le catalogue de versions de MAUS a plus de 45 jours (une version plus récente a pu sortir) ; le panneau « Ce que vous pouvez vraiment gagner » ne cite plus « 1 à 3 % » sans source.
- **Audit plus rapide** : le module 3 lit les correctifs installés, Defender et le registre pendant la recherche Windows Update (0,6 à 0,8 s gagnées en fin d'audit, mesurées).
- **Accessibilité** : la case de chaque correction, les listes déroulantes et les zones de saisie ont un nom pour les lecteurs d'écran (Narrateur) ; une règle des tests empêche d'en oublier.
- **« Ouvrir dans Windows »** sur beaucoup plus de constats : le bouton mène directement à la bonne page des Paramètres (adresses publiées par Microsoft), au lieu de décrire le chemin à suivre.
- **Installateur** (ajouté le 02/10, l'application ne change pas) : un seul fichier `MAUS-0.5.2-installation.exe` (Inno Setup 7) qui installe MAUS dans Program Files avec .NET inclus, un raccourci dans le menu Démarrer et une désinstallation propre (fichiers, raccourcis, tâche de l'audit automatique). Le README contient la section *Code signing policy* demandée par la SignPath Foundation pour une signature gratuite ; la demande, déposée ensuite, a été refusée pour l'instant (octobre 2026) et l'installateur n'est pas signé.

## 0.5.1 — 29/09/2026

Numéro choisi par le porteur, après la 0.4.2 (qui n'a pas été publiée seule : tout son contenu, ci-dessous, fait partie de la 0.5.1).

**Les pilotes vérifiés dans l'audit de base** (demande du porteur)

- **Module 3** : la recherche Windows Update porte aussi sur les pilotes, en une seule requête (pas d'attente supplémentaire). Nouveau constat « Mises à jour de pilotes proposées par Windows Update » : information seulement, car Windows les range dans les mises à jour facultatives et précise lui-même qu'elles servent surtout si un périphérique pose un problème précis. Bouton « Ouvrir dans Windows » vers la page des mises à jour facultatives (`ms-settings:windowsupdate-optionalupdates`, adresse documentée par Microsoft). Le module s'appelle maintenant « Mises à jour Windows ».
- **Module 17** : nouveau constat « Pilotes sans signature numérique » (information : la signature permet à Windows de vérifier l'éditeur et l'intégrité du pilote, Microsoft Learn « Driver Signing » ; son absence n'est pas une panne). Le résumé des périphériques en erreur ouvre aussi la page des mises à jour facultatives.
- Tout constat peut désormais proposer « Ouvrir dans Windows » vers la bonne page des Paramètres.
- **Mettre à jour les pilotes** : boutons « Mises à jour de pilotes (Windows Update) » dans Corrections et dans Atelier > Pilotes. MAUS ouvre la page de Windows où l'on coche soi-même ce qu'on installe : il n'installe aucun pilote de lui-même.

**Atelier > Pilotes**

- Colonne « Âge » et tri par date réelle ; résumé : nombre de pilotes, pilotes non signés (bouton « Voir les pilotes non signés »), pilote de fabricant le plus ancien. Aucun seuil « trop vieux » : aucune source n'en donne. Les pilotes de Microsoft datés du 21/06/2006 sont présentés comme une date de convention : Windows leur donne volontairement cette date pour que les pilotes des fabricants gardent la priorité ([Raymond Chen, Microsoft, The Old New Thing, 08/02/2017](https://devblogs.microsoft.com/oldnewthing/20170208-00/?p=95395)).
- « Supprimer le pilote… » crée d'abord un **point de restauration** de Windows, vérifié (même mécanisme que les corrections) ; s'il échoue, vous choisissez de continuer ou non (la sauvegarde du pilote est faite de toute façon).

**Relecture en parallèle (2 relecteurs, 2 vérificateurs) : 8 défauts confirmés, tous corrigés**

- Suppression du pilote : le code 3010 de pnputil (« réussi, redémarrage nécessaire ») était annoncé comme un échec. La fenêtre distingue maintenant : supprimé, supprimé avec redémarrage nécessaire, sauvegarde ratée (rien supprimé), suppression ratée (pilote toujours là). Codes : Microsoft Learn, « PnPUtil Return Values ». Vérifié pour de vrai dans l'interpréteur de commandes de Windows avec un faux pnputil.
- Réinstaller une sauvegarde : pnputil n'installe pas un pilote plus ancien par-dessus un plus récent (code 259) ; la fenêtre le dit, et les textes ne promettent plus un retour à l'ancien pilote dans tous les cas.
- Deux cartes graphiques qui partagent le même paquet de pilote : la confirmation de suppression les nomme toutes (la suppression les touche toutes).
- « Retirer et redétecter » n'est plus proposé pour un écran virtuel (Parsec, écran virtuel…) : Windows ne le recréerait pas.
- « Voir les sauvegardes » les liste dans MAUS : le dossier est réservé aux administrateurs et l'Explorateur ne l'ouvrait pas.
- « Pourquoi ce score ? » : phrase juste quand le score est plafonné.
- Date des pilotes (jour et mois inversés par la source WMI) et tri par date : déjà corrigés avant la fin de la relecture.

**Deuxième relecture (0.5.1) : 6 défauts confirmés, tous corrigés**

- Pilotes Intel datés du 18/07/1968 : date de fondation d'Intel, donnée volontairement à son « Chipset Device Software » pour qu'il passe après tout autre pilote ([Intel, article 000095169](https://www.intel.com/content/www/us/en/support/articles/000095169/processors.html)). Ils étaient annoncés comme « pilote le plus ancien, 58 ans » ; ils sont maintenant présentés comme une date de convention.
- Mises à jour de pilotes de Windows Update : les pilotes facultatifs (à choisir) et ceux que Windows installe automatiquement sont séparés ; seuls les premiers renvoient vers « Mises à jour facultatives ».
- Fenêtre de commande des pilotes : la dernière ligne s'affiche quel que soit le code de pnputil (vérifié dans cmd.exe).
- « 1 month » / « 1 mes » au lieu de « 1 months » / « 1 meses ».
- Point de restauration : une seule création à la fois dans MAUS (corrections et suppression d'un pilote), pour que le réglage de fréquence de Windows soit toujours remis.
- Texte du Module 3 passé par la traduction (règle des trois langues).

## 0.4.2 — 29/09/2026

Numéro choisi par le porteur : après la 4.0.0 vient la 0.4.2.

**Demandes du porteur du 29/09 : embellir, animer, plus d'informations sur la machine, aide et signalement sur GitHub.**

- **À propos de MAUS** (bouton « i » en bas de la barre de gauche) : grand logo, version, signification du nom, qui l'a fait, licence et marque, confidentialité, avertissements, composants tiers et sources ; boutons « Signaler un problème », « Page du projet », « Licences et sources ».
- **Écran de démarrage** avec le logo pendant que la fenêtre principale se prépare (pas pendant l'audit planifié, sans fenêtre).
- **Icône lisible** : la lettre M seule dans les petites tailles (barre des tâches, titre des fenêtres), le logo entier en grand. Images tirées du logo du porteur, recadrées, jamais redessinées (`tools/make-app-images.ps1`).
- **Rapport HTML** : le logo en tête du rapport, intégré au fichier (il reste un seul fichier, lisible hors connexion).
- **Signaler sur GitHub** (fenêtre « Demander de l'aide ») : le résumé, déjà relu et masqué (nom d'utilisateur, nom du PC, e-mails), est copié, puis la page de signalement du projet s'ouvre avec un modèle en français ; l'utilisateur colle et envoie lui-même. MAUS n'envoie rien. Le dépôt était alors privé, et seuls ses membres pouvaient ouvrir cette page ; il est public depuis le 02/10/2026.
- **Mon PC, beaucoup plus complet** : carte « Windows et ce PC » (modèle, fixe ou portable, version et build, architecture, date d'installation (qui peut être celle de la dernière mise à niveau majeure), dernier démarrage complet avec la remarque sur le démarrage rapide, UEFI ou BIOS hérité, Secure Boot, puce TPM en administrateur) ; une carte par écran (définition, fréquence, connecteur, carte graphique, HDR, bits par couleur) ; cartes Réseau (cartes physiques, état, débit du lien, sans adresse MAC ni IP) et Son ; emplacements mémoire utilisés et mémoire maximale déclarée par le BIOS. Tout en lecture seule, sans pilote.
- **Copier la fiche** : toute la fiche « Mon PC » en texte, pour un forum ou un signalement, avec nom d'utilisateur, nom du PC et e-mails masqués.
- **Animations** (coupées avec le réglage des animations ou celui de Windows) : les cartes de l'accueil se soulèvent au survol, les boutons s'enfoncent à l'appui, les fiches de « Mon PC » et les constats apparaissent en cascade, barre de progression animée pendant la lecture du matériel.
- **Accueil** : les quatre familles M·A·U·S sont présentées dès l'ouverture (« pas encore audité ») au lieu d'un cadre vide.
- **Score de santé selon la gravité** (demande du porteur : son PC tombait à 0/100 avec 3 problèmes et 12 points à surveiller). Chaque constat retire des points selon sa gravité (critique 20, importante 10, moyenne 4, faible 1 ; sans gravité précisée, sa couleur décide) ; les optimisations comptent au plus 10 points en tout ; le score baisse de moins en moins vite (100 × e^(−points/100)) ; un constat critique plafonne le score à 49, un constat important à 74, pour qu'un problème sérieux ne soit jamais qualifié de « bon » ; Secure Boot, contrôlé par les modules 1 et 8, ne compte qu'une fois. Même PC : 51/100 (« à améliorer »). C'est un barème de MAUS, présenté comme tel.
- **Atelier > Pilotes** (demande du porteur : « plus d'informations sur les composants, leur version, leur pilote ») : tous les pilotes installés (171 sur le PC du porteur), par famille (cartes graphiques, écrans, son, réseau, Bluetooth, stockage, USB, clavier et souris, caméras, chipset…), avec version, date, éditeur, paquet (.inf) et signature ; recherche ; « Copier la liste » (masquée). Date prise dans le Gestionnaire de périphériques (`DEVPKEY_Device_DriverDate`) : celle de la classe WMI `Win32_PnPSignedDriver` inversait le jour et le mois sur le PC du porteur.
- **Pilote de la carte graphique, à la main** (demande du porteur) : « Redémarrer le pilote » (`pnputil /restart-device`, écran noir quelques secondes), « Retirer et redétecter » (`/remove-device` puis `/scan-devices`), « Sauvegarder le pilote » (`/export-driver` dans `%ProgramData%\MAUS\pilotes`), « Supprimer le pilote… » (sauvegarde d'abord, suppression seulement si elle a réussi, `/delete-driver /uninstall`, jamais `/force`, jamais un pilote fourni par Windows), « Réinstaller une sauvegarde… » (`/add-driver /subdirs /install`) et « Page officielle du pilote » (catalogue du Module 9). pnputil est l'outil de Microsoft livré avec Windows (syntaxe : Microsoft Learn, « PnPUtil Command Syntax »). Chaque action demande votre accord, rappelle les avertissements et s'ouvre dans une fenêtre de commande visible ; identifiants et chemins sont vérifiés caractère par caractère.
- **Mon PC** : révision du microcode du processeur (lue comme le Module 8) et date du pilote graphique.
- **« Pourquoi ce score ? »** (bouton sous le score, et section repliable du rapport HTML) : chaque constat qui coûte des points, sa gravité, les optimisations, le plafond éventuel et le barème en clair. Les scores de l'ancien barème restent dans l'historique mais ne sont plus mélangés à la courbe de l'accueil.

**Constaté sur le PC du porteur le 29/09 et corrigé**

- Écran (M14) : ce matin-là, Windows annonçait pour l'AW3423DWF un « mode préféré » de 1024×768 et une liste de modes générique (jusqu'à 2560×1600 à 60 Hz) alors que l'écran affichait 3440×1440 à 165 Hz en HDR. MAUS concluait « résolution native attendue 1024×768 », « maximum 60 Hz » et « HDR non pris en charge ». Maintenant : mode affiché absent de la liste ou mode préféré plus petit que le mode affiché = constat **indéterminé** avec explication (et, si Windows ne propose plus les modes habituels, redémarrer le PC puis réinstaller le pilote graphique) ; un HDR actif compte comme pris en charge.
- Le même matin, toutes les fenêtres WPF (y compris une fenêtre de test sans rapport avec MAUS) restaient blanches dès qu'une deuxième fenêtre s'ouvrait, alors que tout fonctionnait la veille avec le même pilote : état passager de l'affichage de Windows, pas un défaut de MAUS. Les captures de contrôle sont faites en rendu logiciel.

## 4.0.0 — 28/09/2026

Numéro choisi par le porteur, après la 3.9.1 : nouveaux tests du processeur, programme de validation du Curve Optimizer, corrections issues de ses essais.

**Retours et demandes du porteur sur la 3.9.1**

- Lien PCIe des cartes graphiques : plus de fausse alerte sur les portables. Windows ne donne que le maximum de la carte, pas celui du slot, du processeur ou du câblage du portable (le port racine ne publie pas sa largeur, constaté sur le PC du porteur). Portable : largeur réduite = information, jamais de conseil de démontage ; carte NVIDIA : `nvidia-smi` (`pcie.link.width.max`) sert de référence, affiché comme « maximum annoncé par nvidia-smi » (sa documentation parle du maximum « possible avec cette carte et ce système », mais un relevé publié sur portable montre le maximum de la puce : sources en désaccord, rien n'en est conclu sur le PC) ; boîtier externe Thunderbolt / USB4 non jugé ; PC de bureau : « à améliorer », avec d'abord une vérification en charge (NVIDIA indique que la largeur peut baisser au repos).
- Test du processeur : pendant le test, la barre sous les cartes affiche la charge et la **température du processeur** (et non plus celle de la carte graphique) ; le test de la mémoire vidéo affiche celles de la carte graphique.
- Tests du processeur : sept charges au choix, seules celles que le processeur annonce étant proposées. **Automatique** (mélange SHA-256, matrices, nombres premiers, comme avant), **Entiers** (sans vecteurs), **SSE2** (128 bits), **AVX** (256 bits), **AVX2 + FMA** (256 bits, charge lourde), **AVX-512** (512 bits, la plus lourde), **Caches et mémoire** (tableau de 8 Mo par fil). Chaque charge est vérifiée contre une référence (toute erreur de calcul = instabilité), a son propre historique de score et affiche les instructions réellement utilisées. Les charges AVX, FMA et AVX-512 préviennent qu'elles chauffent davantage, et que sans PawnIO la température du processeur n'est pas lue. Même choix pour le test cœur par cœur.
- **Programme complet Curve Optimizer** (demande du porteur, 1 h ou 4 h) : phase 1, un cœur à la fois (fil épinglé), pic de charge d'une seconde, chute au repos d'une seconde, réveil vérifié (un calcul contrôlé doit revenir à temps), cœur suivant ; phase 2, un fil par processeur logique, rafales de 5 à 10 secondes libérées et arrêtées au même instant, 2 secondes de repos, en boucle. Barre d'avancement, phase, cœur, temps restant et erreurs au fil de l'eau ; bilan par cœur et pour les transitoires ; trace sur disque pour nommer la phase et le cœur après un gel ; erreurs WHEA ; arrêt en surchauffe. Grand avertissement : PC inutilisable pendant toute la durée, liste des programmes qui utilisent le processeur.
- Priorité : pendant le programme, MAUS passe en priorité **haute** et ses fils de calcul juste en dessous de sa surveillance. Pas de priorité « temps réel » ni de baisse des autres programmes en « inactive », contrairement à la demande initiale : Microsoft prévient qu'un processus temps réel qui calcule plus d'un instant peut empêcher le vidage des caches disque et bloquer la souris ([SetPriorityClass](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-setpriorityclass)), ce qui donnerait de faux plantages et risquerait des pertes de données ; en priorité haute, les programmes ordinaires cèdent déjà la place (ils sont presque à l'arrêt pendant les rafales, c'est voulu). MAUS ne ferme et ne suspend aucun autre programme.
- Tous les tests empêchent la mise en veille de Windows pendant qu'ils tournent (`SetThreadExecutionState`), pour qu'un test de plusieurs heures ne soit pas coupé par la veille programmée.

**Retours du porteur du 29/09**

- Accueil : les cartes « Tester mon PC », « En direct », « Qu'est-ce qui prend de la place ? » et « Pourquoi mon PC est lent ? » menaient toutes à « Mon PC » (la barre d'onglets de l'atelier revenait d'elle-même au premier onglet à son affichage). Chaque carte ouvre maintenant la bonne partie ; vérifié en cliquant chaque carte par UI Automation.
- **Avertissements** : au premier lancement, une fenêtre rappelle que MAUS est fourni sans garantie (licence GPL-3.0, articles 15 et 16), que les corrections, réparations et tests se lancent sous la responsabilité de l'utilisateur, même quand ils sont censés ne poser aucun problème, et que la responsabilité des auteurs est écartée dans toute la mesure permise par la loi ; il faut cocher la case pour continuer, « Quitter » ferme MAUS. Les droits des consommateurs restent préservés (le texte le dit). Un rappel figure dans chaque confirmation : corrections, réparation de Windows, Explorateur, mises à jour des logiciels, pilote PawnIO, tous les tests ; aussi en ligne de commande. Relecture possible depuis les Paramètres (« Avertissements »). « À propos » : « fourni sans garantie ».
- Logo : recadré plus serré sur les lettres (toujours sans rien redessiner), coins arrondis et ombre légère, barre aux quatre couleurs des lettres, et ce que veut dire le nom (Maintenance · Audit · Updates · Sécurité).

**Relecture en parallèle des ajouts du 28/09 (deux relecteurs, deux vérificateurs qui cherchent à réfuter)** : 9 défauts confirmés, tous corrigés.

- Texte de l'avertissement faux : il disait que MAUS « ne ralentit aucun autre programme », alors qu'en priorité haute les autres programmes sont presque à l'arrêt pendant les rafales. Le texte le dit maintenant, et conseille une courbe de ventilation réglée dans le BIOS plutôt que par un logiciel pour un test long.
- Deux tests pouvaient partir en même temps (bouton cliqué pendant la préparation du programme) : le premier fini coupait la surveillance de l'autre. Les tests sont maintenant « occupés » dès le clic.
- Fermer MAUS pendant un test laissait la trace de plantage : au lancement suivant, MAUS annonçait un gel qui n'avait pas eu lieu. La trace est effacée à la fermeture ; une erreur dans un fil de calcul compte comme une erreur au lieu de fermer MAUS.
- Avertissement « sans PawnIO » donné à tort quand les mesures n'avaient pas encore tourné, et absent pour les charges légères : il se base maintenant sur la présence du pilote et s'affiche pour toutes les charges (sans température du processeur, pas d'arrêt automatique sur ce critère).
- Message de fin : « aucune erreur WHEA » même quand le journal était illisible (maintenant dit clairement), épinglage refusé non signalé (ajouté), cœur en erreur compté deux fois pendant l'avancement (corrigé), heure du plantage affichée à la place de l'heure de lancement (le texte dit « lancé le »).
- Lien PCIe : la valeur de `nvidia-smi` n'est plus présentée comme le maximum du PC (voir plus haut).

## 3.9.1 — 28/09/2026

Numérotation choisie par le porteur : la 0.3.3-alpha est suivie de la 3.9.1.

**Mémoire : timings réels sur toutes les générations Intel Core depuis la 4e**, par les modules officiels PawnIO (lecture seule), chaque registre cité avec ses sources ; un champ sur lequel les sources se contredisent n'est pas affiché.

- Haswell et Broadwell (4e et 5e génération) : 26 timings, type de mémoire, command rate (Haswell). L'horloge mémoire n'est pas affichée : coreboot, memtest86+ et CoreFreq placent le bit de référence à trois endroits différents.
- Ice Lake et Rocket Lake (10e mobile, 11e de bureau), Tiger Lake (11e mobile) : timings primaires, secondaires et tertiaires (dont tRDRD / tRDWR / tWRRD / tWRWR sg, dg, dr, dd), gear 1 ou 2, command rate, horloge mémoire et ring.
- Alder Lake et Raptor Lake (12e à 14e génération) : mêmes timings en DDR4 et DDR5, gear 1, 2 ou 4, horloge d'après le relevé réel d'un i7-12700H publié.
- Core Ultra séries 1 et 2 (Meteor Lake, Arrow Lake, Lunar Lake) : timings ; horloge en gear 2 seulement (Intel et CoreFreq divergent en gear 4) ; rien de plus sur Lunar Lake tant que ses registres ne sont pas publiés.
- Second contrôleur mémoire absent (registres lus tout à un) : ignoré au lieu d'être compté comme canal.
- Chaque nouveau délai a sa description en clair.
- Ces générations ne sont pas encore comparées à CPU-Z sur un vrai processeur : l'application le dit, avec l'invitation à signaler tout écart.

**Mémoire AMD Ryzen**

- APU Ryzen Raven Ridge et Picasso (table d'énergie 0x1E0004) : FCLK, UCLK, MCLK et tension SoC.
- Renoir 0x370000 à 0x370002 : ZenStates-Core et RyzenAdj ne s'accordent pas sur la table ; lue avec la disposition générique de la famille et signalée « à vérifier ».
- UCLK plus haute que MCLK (impossible en fonctionnement normal) : signalée comme table probablement mal interprétée.

**Déjà livré depuis la 0.3.3-alpha**

- Comparer deux fiches mémoire : chaque lecture de l'onglet Mémoire est gardée (30 dernières, valeurs techniques seulement) et « Comparer avec une lecture précédente » liste ce qui a changé.
- Étalonnage de la tension de la mémoire sur les cartes mères que LibreHardwareMonitor ne décrit pas : vous tapez la tension réglée dans le BIOS, MAUS propose les entrées qui la mesurent, vous choisissez ; présenté comme « étalonné par vous ».
- Fenêtre de surveillance : mini-courbe par mesure, relevé (à la main ou pendant un test de stabilité) avec bilan et export CSV.

**Sécurité (revue des fonctions qui modifient le PC)**

- Corrections : une erreur imprévue de Windows pendant une écriture (clé de registre en cours de suppression, valeur refusée…) défait désormais toute la correction ; avant, elle pouvait laisser les premières écritures en place sans retour arrière.
- Test de la mémoire vive : arrêt automatique en cas de surchauffe, comme les tests du processeur et de la mémoire vidéo.
- Audit automatique chaque semaine : la tâche lance MAUS avec les droits administrateur ; elle n'est plus créée que si MAUS est dans Program Files ou installé par le Microsoft Store (depuis un dossier modifiable, un autre programme pourrait remplacer MAUS.exe). Une tâche existante qui pointe vers un dossier non protégé est signalée.
- Vérifié sans changement : lecture seule des commandes système (liste blanche), winget pris dans le dossier protégé de Windows, pilote PawnIO installé par winget (identifiant exact, fenêtre visible), lecture SPD filtrée, test de disque avec fichier supprimé à la fermeture, redémarrage de l'Explorateur seulement si Windows le relance, ligne de commande avec confirmation.

## 0.3.3-alpha — 28/09/2026 (testée sur le PC Windows du porteur)

- Icône lisible par Windows (plantage au démarrage corrigé) et logo complet à toutes les tailles.
- Fiche mémoire sans pilote : vitesse appliquée (d'après Windows) et tension déclarée par le BIOS ; quand la puce SPD est lue, la vitesse est comparée à ses profils (profil XMP activé, réglage manuel, standard JEDEC).
- « Mon PC » : profils XMP / EXPO sous la référence de chaque barrette.
- Timings réels sur Intel Core 6e à 10e génération (Skylake à Comet Lake), par les modules officiels PawnIO IntelMCHBAR et IntelMSR, en lecture seule : tCL, tRCD, tRP, tRAS, tCWL, tRDPRE, tWRPRE, tRFC, tREFI, type de mémoire, command rate, horloge mémoire, ring et agent système. Carte des registres sourcée (fiche Intel 336465-001), puis vérifiée sur un vrai processeur (voir plus bas).
- Timings réels sur Intel Core 2e et 3e génération (Sandy Bridge, Ivy Bridge), carte vérifiée par un second passage indépendant : seize timings, command rate et horloge mémoire.
- Onglet Mémoire : bouton « Installer PawnIO » quand le pilote manque.
- Paramètres (bouton engrenage) : thème comme Windows, clair ou sombre ; couleurs selon vos composants (teinte du processeur Intel ou AMD, touche de la carte graphique Nvidia ou AMD), couleur de Windows, bleu MAUS ou six teintes ; animations ; vitesse d'actualisation des mesures (0,5 à 5 s). Les couleurs des constats ne changent jamais ; contraste d'au moins 4,5:1 garanti.
- Animations discrètes : transitions de page, apparition des cartes, jauge du score (coupées si Windows ou vous les désactivez).
- Fenêtre de surveillance indépendante, façon HWMonitor simplifié : température, consommation, fréquence et charge de chaque composant (actuelles, minimales, maximales), erreurs matérielles WHEA (dont PCI Express) et erreurs de Windows depuis son ouverture, option « toujours au premier plan ».
- Les préférences ne s'écrasent plus entre fenêtres (écriture « lire, modifier, écrire »).
- Lecture de la mémoire qui ne se terminait jamais : un verrou du bus des barrettes laissé « abandonné » (MAUS fermé en pleine lecture) était gardé pour toujours par le MAUS suivant, et la lecture attendait 2 secondes par octet. Le verrou est maintenant récupéré puis rendu ; si un autre programme garde le bus plus de 10 secondes, MAUS le dit ; l'interface abandonne une lecture bloquée au bout de 90 secondes et un journal des étapes est écrit dans `%LOCALAPPDATA%\MAUS\logs\lecture-memoire.txt`. Même correction pour le verrou PCI (Ryzen).
- Une seule fenêtre de MAUS à la fois : le relancer ramène la fenêtre déjà ouverte.
- Mesures en direct figées une fois PawnIO installé : le pilote s'ouvre maintenant en arrière-plan, une lecture du pilote qui traîne laisse passer les mesures sans pilote, et une valeur du pilote de plus de 6 secondes n'est plus affichée. Les capteurs avancés n'ouvrent plus le bus des barrettes (lent et partagé). La lecture des puces est faite une seule fois par session et partagée entre « Mon PC » et « Mémoire ».
- Tension de la mémoire : celle donnée par Windows est maintenant présentée comme « déclarée par le BIOS » (chez le porteur : 1,25 V déclarés pour 1,45 V réglés). Avec PawnIO, la tension mesurée par la carte mère est affichée quand LibreHardwareMonitor sait quelle entrée la porte (« DRAM », « VDIMM », « DIMM ») ; sinon MAUS le dit, sans deviner.
- MAUS se termine vraiment quand sa fenêtre principale se ferme (un MAUS invisible gardait le bus des barrettes).
- Carte des registres Skylake à Comet Lake vérifiée sur un vrai processeur (i7-8700K du porteur, 26/09/2026).
- Thème sombre : tous les textes en blanc (certaines pages héritaient du noir par défaut de Windows, les textes secondaires étaient grisés).
- Lecture des puces SPD sans LibreHardwareMonitor : MAUS charge lui-même le module officiel PawnIO du bus SMBus (plus de détection concurrente en arrière-plan), avec un garde-fou qui ne laisse passer que les lectures et le choix de page SPD (MAUS ne peut ni modifier une barrette, ni toucher à son contrôleur d'alimentation DDR5), et une horloge système à 1 ms pendant la lecture.
- Garde de l'interface : si la fenêtre ne répond plus 5 secondes, les dernières actions sont écrites dans `%LOCALAPPDATA%\MAUS\logs\interface-bloquee.txt`.
- Un MAUS resté sans fenêtre (bloqué) n'empêche plus d'ouvrir MAUS : il est proposé de le fermer.
- Licences livrées avec l'application (dossier `licenses`).

## 0.3.2-alpha — 25/09/2026

**Aucune donnée inventée** (demande du porteur) : chaque valeur affichée comme une limite ou une référence cite sa source, sinon elle n'est pas affichée.

- Températures du processeur : une ligne par modèle vérifié (AMD, Intel ARK, presse) ; avec PawnIO, la limite est lue dans la puce (Intel « Distance to TjMax »). Modèle inconnu = pas de jauge ni d'alarme (fin de la limite par défaut à 100 °C).
- Tensions mémoire : DDR4 1,2 V nominal, « élevée » au-delà de 1,45 V, maximum absolu 1,50 V (JEDEC) ; DDR5 1,1 V nominal, « élevée » au-delà de 1,4 V (Samsung), aucun seuil « dangereux » publié donc aucun n'est fixé.
- Décodeur SPD corrigé : activation du profil EXPO 2, liste des latences CAS du XMP 2.0, timings secondaires du XMP 3.0, somme de contrôle de chaque profil XMP / EXPO.
- winget : l'encodage de la sortie n'est plus supposé (UTF-16, UTF-8 ou page de code OEM, choisi d'après les octets).
- Textes corrigés d'après la documentation : réinstallation par Windows Update (M02), pause de Windows Update (M01), recherche web du menu Démarrer (M04), versions des pilotes graphiques (M09).
- Version affichée dans « À propos », les rapports et `maus --version`.
- Nettoyage : suppression des questions initiales (toutes tranchées) et du fichier source de la maquette (l'interface réelle existe).

## Avant la 0.3.2-alpha (25/09/2026)

- Capteurs avancés par le pilote libre PawnIO (installé seulement à la demande) : vraie température, tension et consommation du processeur.
- Fiche mémoire complète : SPD de chaque barrette (JEDEC, XMP, EXPO), timings réels primaires / secondaires / tertiaires et FCLK / UCLK / MCLK sur Ryzen.
- Relevé pendant une partie (bilan, CSV), historique des scores, audit automatique chaque semaine.
- Licence GPL-3.0 (fichier `LICENSE`).
- Modules M17 à M20 (périphériques, réseau, sauvegardes, logiciels à mettre à jour), réparation DISM / SFC, stockage, test de disque, test de connexion, « Demander de l'aide », test cœur par cœur.
- V0.2 : corrections réversibles (journal, point de restauration vérifié, Annuler), atelier matériel, nouvelle interface, trois langues.
- V0.1 : socle et 15 modules d'audit en lecture seule (seule version testée sur Windows à cette date).
