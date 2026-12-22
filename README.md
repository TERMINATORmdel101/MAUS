<p align="center"><img src="assets/logo/maus-logo-800.jpg" alt="MAUS" width="420"></p>

# MAUS

**Maintenance · Audit · Updates · Sécurité** — l'utilitaire qui audite, répare et optimise Windows 11 en toute transparence.

[In English](#in-english)

> MAUS est conçu et codé avec Claude, une IA d'Anthropic, sous la direction de son auteur, technicien de maintenance en informatique.

**Gratuit · Libre (GPL-3.0) · Aucune donnée collectée · Version alpha 0.8.8.1**

> **Nouveau, la 0.8.8 (16 décembre 2026) :** un accueil simple. Un grand bouton « Tester mon PC », qui ne change aucun réglage, puis « À réparer » et « À optimiser » avec un bouton chacun. Rien n'est modifié sans votre accord.
>
> *New in 0.8.8 (December 16, 2026): a simple home screen. One big “Test my PC” button that changes no setting, then “To repair” and “To optimize” with one button each. Nothing is changed without your consent.* ([Screenshot in English](docs/captures/accueil-en.png))

**Disponible sur le [Microsoft Store](https://apps.microsoft.com/detail/9NXNPZX2LFQF)** depuis novembre 2026. Ou avec winget :

```powershell
winget install TERMINATORmdel101.MAUS
```

Ou téléchargez l'installateur dans les [Releases](https://github.com/TERMINATORmdel101/MAUS/releases/latest) (voir [Installer](#installer), aussi pour l'avertissement « éditeur inconnu » de Windows). Windows 11 23H2 ou plus récent. Aide et questions : [site d'aide de MAUS](https://sites.google.com/view/maus-help/accueil).

## En bref

1. **Cliquez sur « Tester mon PC »** : MAUS lit votre PC sans changer aucun réglage et vous dit, en français clair, ce qui va, ce qui peut être amélioré et ce qui pose problème.
2. **Choisissez vos corrections** : chacune dit ce qu'elle change ; la page Corrections y ajoute son gain et ses risques, quand ils sont connus. Point de restauration vérifié (option recommandée), et bouton « Annuler » qui remet les valeurs d'origine, sauf si autre chose a modifié une valeur entre-temps.
3. **Allez plus loin dans l'Atelier et sur la page Benchmark** (bouton « Plus d'outils » de l'accueil) : fiche du matériel, températures en direct, tests du processeur, de la mémoire et de la carte graphique, benchmark visuel.

## In English

MAUS is a free, open-source Windows 11 utility. Click “Test my PC”: it first runs a **read-only audit** (updates, privacy, startup, drivers, hardware health…) and explains every finding in plain language, then lets you choose **fixes that are reversible unless a fix says otherwise** (a verified restore point as a recommended option, original values logged, and an undo button that puts them back unless something else has changed a value in the meantime). It opens without administrator rights and asks Windows for permission only when an action needs it; the audit also works without them, and a Follow-up page shows what changed over time. No telemetry, no exaggerated performance claims.

Available in English, French, Spanish, German and Brazilian Portuguese (the last two are new translations, made with Claude: please report a mistake in an [issue](https://github.com/TERMINATORmdel101/MAUS/issues)). Alpha version, designed and coded with Claude, an AI by Anthropic, under the direction of its author, an IT maintenance technician. Help: [MAUS help site](https://sites.google.com/view/maus-help/accueil).

**Install.** The easiest way is the [Microsoft Store](https://apps.microsoft.com/detail/9NXNPZX2LFQF): that version is signed by Microsoft and updates itself. Or run `winget install TERMINATORmdel101.MAUS` in a terminal, or download `MAUS-<version>-installation.exe` from the [latest release](https://github.com/TERMINATORmdel101/MAUS/releases/latest). You need Windows 11 23H2 or later and an x64 processor; .NET is included. MAUS opens in the language of Windows, or in English if it does not have that language. It is an alpha version: try it first on a PC whose data is backed up.

<details>
<summary><b>“Unknown publisher” warning, update, uninstall</b></summary>

**Windows says “unknown publisher”?** This is expected: the installer is not signed yet. winget uses the same file and checks its fingerprint itself. Your browser may also warn you when you download it, for the same reason. Before you continue, check the file: it must come from the [Releases](https://github.com/TERMINATORmdel101/MAUS/releases) page of this repository, and `Get-FileHash .\MAUS-<version>-installation.exe` in PowerShell must give the value written in `MAUS-<version>-installation.exe.sha256`, on the same page. If Windows SmartScreen shows “Windows protected your PC”, choose “More info”, then “Run anyway”. Windows then asks for its usual permission, with “Publisher: Unknown”, as it does later each time MAUS needs administrator rights. If Windows blocks the file without offering “Run anyway” (Smart App Control, active on some PCs), use the Microsoft Store version, signed by Microsoft; it can be one version behind. Do not turn off a Windows protection to install MAUS.

**Update.** The Microsoft Store updates its own version. With winget, close MAUS, then run `winget upgrade TERMINATORmdel101.MAUS`; if MAUS stays open, the update fails. With the downloaded installer: in MAUS, “About” > “Is there a new version?” opens the latest release page; close MAUS, then run the new installer.

**Uninstall.** To get your original values back, undo your fixes first: “More tools” on the home screen, History page, “All features”, “Refresh”, then “Undo everything” or “Undo all of today”. Then go to Settings > Apps > Installed apps > MAUS > Uninstall. Your choices, the score history and the log of original values stay in `%ProgramData%\MAUS` and `%LOCALAPPDATA%\MAUS`: delete these two folders if you no longer need them. The PawnIO driver, if you installed it, stays too: remove it from MAUS or from the list of installed apps. With the Microsoft Store version, the weekly audit task is not removed: if you use it, turn it off first (after an audit, with “All features”: Fixes page > “Other tools and settings” > “Your choices”); otherwise it fails every week, without doing anything.

</details>

The rest of this page is in French, except the [code signing policy](#code-signing-policy). [PRIVACY](PRIVACY) and the way to report a vulnerability ([SECURITY.md](SECURITY.md)) are also in English.

## Captures d'écran

**Accueil simple** (depuis la 0.8.8) : un bouton pour savoir si votre PC va bien. Les constats montrés ici sont des exemples.

![Nouvel accueil de MAUS : « On vérifie votre PC ? », un grand bouton « Tester mon PC », environ une minute, sans rien changer](docs/captures/accueil.png)

| Le test lit votre PC | Le constat, en clair |
|---|---|
| ![Test en cours : Windows et ses mises à jour, le démarrage, les disques, la sécurité, le matériel](docs/captures/accueil-test.png) | ![Constat : score, carte « À réparer » et carte « À optimiser », avec un bouton chacune](docs/captures/accueil-constat.png) |
| **Vous choisissez (tout est coché d'avance), rien n'est modifié sans votre accord** | **C'est fait, et annulable, sauf mention contraire** |
| ![Feuille de confirmation : chaque réparation est cochée d'avance, peut être décochée et porte la mention « annulable »](docs/captures/accueil-reparer.png) | ![Réparations faites, avec les boutons « Refaire le test » et « Annuler ces réparations »](docs/captures/accueil-fait.png) |

« Plus d'outils » ouvre le reste de MAUS.

**Suivi** : ce qui a bougé sur ce PC au fil du temps, d'après ce que MAUS a déjà relevé ici. Rien ne part du PC.

![Page Suivi de MAUS : « Windows a-t-il défait mes réglages ? » et « Qu'est-ce qui a changé ? », avec des données d'exemple](docs/captures/suivi.png)

| Atelier > Tests | Benchmark |
|---|---|
| ![Page Tests de l'Atelier : processeur, mémoire, carte graphique, disque, réseau, écran et périphériques, avec « Tout tester »](docs/captures/atelier-tests.png) | ![Page Benchmark : tests, DirectX 11 ou 12, résolution, lancer de rayons, avec un résultat d'exemple](docs/captures/benchmark.png) |
| Processeur, mémoire vive et mémoire vidéo testés à fond, avec arrêt automatique en cas de surchauffe quand la température et sa limite sont lisibles. | Benchmark visuel en plein écran : cinq scènes, un test de lancer de rayons, le processeur. |

<p align="center"><img src="docs/captures/surveillance.png" alt="Fenêtre de surveillance : images par seconde, erreurs matérielles et de Windows, températures, consommation et fréquences en direct" width="360"></p>

**Fenêtre de surveillance** : images par seconde au-dessus du jeu, erreurs matérielles, températures et fréquences en direct. (Capture de la 0.8.6 ; depuis, les réglages du compteur sont dans le mode technicien.)

## Principes

- **Audit d'abord, action ensuite.** Un scan en lecture seule produit un rapport (vert, bleu, orange, rouge) avant toute modification.
- **Réversible, sauf ce qu'une correction signale.** Les valeurs d'origine sont notées avant chaque changement. Le point de restauration vérifié, créé avant une séance de corrections, est une option recommandée, que vous pouvez décocher sur la page Corrections (l'accueil simple essaie toujours d'en créer un) ; s'il échoue, MAUS vous demande s'il faut continuer.
- **Tout est expliqué.** Chaque correction dit ce qu'elle change et comment revenir en arrière ; son gain et ses risques sont écrits quand ils sont connus.
- **Rien de dangereux en automatique.** BIOS, XMP/EXPO et overclocking sont guidés, jamais exécutés.
- **Honnête sur les gains.** Dans les jeux, le gain des réglages de Windows est faible, souvent impossible à mesurer : MAUS le dit, et ne coupe jamais une protection ou une fonction utile de Windows pour gratter un chiffre.
- **Aucune donnée inventée.** Chaque limite de sécurité du matériel (température, tension) cite sa source publiée, ou porte la mention « valeur non vérifiée » quand la fiche du fabricant n'est plus en ligne ; un seuil de jugement sans source est annoncé comme choisi par MAUS.
- **Aucune télémétrie.** MAUS n'envoie rien à ses auteurs, et n'utilise le réseau que pour une action que vous lancez (voir [PRIVACY](PRIVACY)).

## Ce que fait MAUS

- **Audit** de 20 domaines de Windows 11 (modifications risquées, réparation, mises à jour, confidentialité, alimentation, effets visuels, Game Bar, BIOS, carte graphique, mémoire, santé du matériel, démarrage, sécurité, écran, overclocking, atelier, périphériques, réseau, sauvegardes, logiciels à mettre à jour), résumé par un **score de santé** et les quatre familles **M·A·U·S**. L'audit se fait aussi sans autorisation administrateur (voir [Droits administrateur](#droits-administrateur)). Il dit aussi si le disque est chiffré par BitLocker, avec un encadré avant une mise à jour du BIOS (MAUS ne lit jamais la clé et ne suspend rien lui-même), quelle mise à jour échoue et avec quel code, si Microsoft retient une nouvelle version de Windows, et ce que Microsoft dit des mises à jour et pilotes facultatifs.
- **Corrections réversibles, sauf ce qu'elles signalent**, choisies ligne par ligne ou par profil, avec point de restauration vérifié, journal des valeurs d'origine et bouton **Annuler** (séance entière ou une seule correction).
- **Page Suivi** : ce que Windows a défait de vos corrections, ce qui a changé entre deux audits, carnet de santé du PC, plantages des 30 derniers jours (écran bleu, bouton, arrêt non expliqué, mise à jour et arrêt demandé sont distingués), démarrages avant et après une séance, pièce changée, bilan après montage, audits de la semaine et dossier du PC à imprimer pour une revente ou une réparation. Sans prédiction, sans coupable désigné, et tout reste sur le PC.
- **Atelier matériel** : fiche d'identité du PC (dont type de barrette, rangs et vitesses de la mémoire, version du BIOS de la carte graphique et limite de puissance des cartes NVIDIA, lus sans droits quand Windows ou le pilote les donne), jauges de sécurité (températures, tensions), mesures en direct, gestionnaire des tâches qui explique les processus courants et signale les autres, « Pourquoi mon PC est lent ? » (avec le dernier vrai redémarrage), capacité passée de la batterie sur un clic (depuis le début réel des données de Windows), tests du processeur (dont, en mode technicien, un programme complet pour valider un Curve Optimizer ou un undervolt), de la mémoire vive et de la mémoire vidéo. Un test s'arrête de lui-même si la carte graphique atteint son seuil de ralentissement (NVIDIA seulement) ou si le processeur dépasse sa limite de 5 °C ou plus ; sur les modèles dont la lecture ne la dépasse pas (Intel, Ryzen 7000 et 9000 de bureau), il s'arrête après 10 minutes à cette limite. La température du processeur demande le pilote PawnIO : sans elle, ou sans limite connue, pas d'arrêt sur ce critère, et MAUS le dit avant le test.
- **Mémoire en détail** (avec le pilote libre PawnIO, installé seulement si vous le voulez) : en mode technicien, puce SPD de chaque barrette (profils JEDEC, XMP, EXPO), timings réels sur Ryzen et Intel Core, FCLK / UCLK / MCLK sur Ryzen (timings comparés à CPU-Z sur un seul processeur, un Core i7-8700K ; pas encore sur les autres générations d'Intel, ni sur Ryzen) ; pour tous, vraie température, tension et consommation du processeur.
- **Images par seconde** au-dessus du jeu, **relevé pendant une partie** (températures, goulots d'étranglement, bilan clair, export CSV) et **vos résultats précédents** (page Tests) pour voir l'effet d'un réglage.
- **Benchmark visuel** (DirectX 11 et 12, lancer de rayons, processeur), avec arrêt de sécurité si la carte graphique atteint son seuil de ralentissement (NVIDIA seulement) ou si le processeur dépasse de 5 °C ou plus sa limite connue (pas sur Intel, dont la lecture s'arrête à cette limite), et comparaison avec un ami. Une passe dure une douzaine de minutes.
- **Audit automatique chaque semaine** (au choix ; après un audit et avec « Toutes les fonctionnalités », page Corrections > « Autres outils et réglages » > « Vos choix ») : MAUS se signale selon votre choix (par défaut : seulement un problème rouge). Avec la version du Microsoft Store, chaque mise à jour de MAUS l'arrête : à l'ouverture suivante, l'accueil propose de le remettre en place.
- **Stockage** : ce qui prend de la place sur le disque (sans rien supprimer, les dossiers de Windows sont expliqués) et test de vitesse du disque.
- **Autres tests** (Atelier > Tests) : refroidissement, vraie capacité d'une clé USB, latence des pilotes, écran, clavier et souris, haut-parleurs, batterie, signal Wi-Fi. « Enregistrer le contrôle technique » réunit le dernier audit et les résultats des tests sur une page.
- **Image de votre PC à partager** (Atelier > Mon PC, et page Benchmark) : vos pièces, votre version de Windows et votre dernier score du benchmark, sans nom ni numéro de série. MAUS n'envoie rien.
- **Réparation officielle** des fichiers de Windows (DISM puis SFC, avec leur progression dans MAUS) et **mise à jour des logiciels** choisis (winget, dans une fenêtre de commande visible).
- **Test de connexion**, **rapport HTML** avant/après (il s'imprime depuis le navigateur), et **« Demander de l'aide »** : un résumé de votre PC à coller sur un forum, relu par vous : MAUS en retire le nom d'utilisateur, le nom du PC, le dossier du profil, l'adresse e-mail, le numéro de série, l'adresse MAC, le domaine Windows et l'identifiant du compte. Un nom complet ou une adresse IP ne sont pas reconnus : c'est à vous de les retirer.
- **Cinq langues** : français, anglais, espagnol, allemand et portugais du Brésil (ces deux dernières depuis la 0.8.8 : traductions nouvelles, faites avec Claude ; une erreur peut se signaler dans une [issue](https://github.com/TERMINATORmdel101/MAUS/issues)).

## Droits administrateur

MAUS s'ouvre **sans** les droits administrateur, et sans fenêtre d'autorisation de Windows. Sur l'accueil simple, Windows ne demande votre autorisation que lorsqu'une action en a besoin (réparer, optimiser). MAUS a deux modes (si vous activez le mode technicien, Paramètres > Comportement, il vous laisse choisir à l'ouverture) :

- **Mode limité**, sans droits administrateur : votre matériel, les mesures en direct, les processus, l'espace disque et l'audit, toujours en lecture seule. Cet audit est partiel : certains contrôles restent gris, et rien n'est gardé dans l'historique (sauf, page Suivi, le carnet de santé et la fiche du matériel). Les options qui ont besoin des droits administrateur (corrections, réparation, fiche mémoire…) sont grisées ; après « Plus d'outils », un bandeau en haut de la fenêtre propose « Toutes les fonctionnalités ».
- **Toutes les fonctionnalités**, avec les droits administrateur : toute l'application est disponible, après l'autorisation de Windows.

Ces droits ne sont donnés qu'à un **moteur** séparé : il n'accepte qu'une liste fermée d'opérations, par un canal privé réservé à votre compte et à la fenêtre de MAUS. Il s'arrête seul après 15 minutes sans demande (jamais pendant un test ou un benchmark) ou à la fermeture de MAUS, et les options redeviennent grises. Le détail est dans [SECURITY.md](SECURITY.md).

## État du projet

Version actuelle : **0.8.8.1** (21 décembre 2026, sur GitHub : une petite correction de textes de la 0.8.8, qui reste la version de winget et du Microsoft Store), en **alpha** : à essayer d'abord sur un PC dont les données sont sauvegardées. Elle passe plus de 4 000 tests automatiques, avec registre, WMI et matériel simulés.

**Essayé en vrai sur les PC Windows du porteur du projet** : pendant la préparation de la 0.8.6, l'audit avec et sans droits administrateur, une correction appliquée puis annulée, un point de restauration, la page Suivi, la fenêtre de confirmation du moteur, « Refermer les droits », le benchmark complet en 1440p et en 4K (processeur Intel) ; pour la 0.8.7, l'audit sans droits administrateur sur un PC AMD Ryzen 9 9900X3D avec de la mémoire DDR5, une carte NVIDIA et une puce graphique AMD ; pour la 0.8.7.2, sans droits administrateur, « La barre des tâches ne répond plus », les notes du carnet de santé, le bilan après montage et la date du dernier vrai redémarrage.

**Pas encore essayé en vrai** : le nouvel accueil simple de bout en bout (test, réparation en un bouton, annulation) et la plupart des autres nouveautés de la 0.8.8, la réparation DISM puis SFC avec sa progression, une action sur le pilote graphique, une mise à jour de logiciel menée jusqu'au bout par winget, PawnIO installé ou retiré sans droits, le bouton « Remettre en place », une passe du benchmark lancée avec les droits administrateur, le benchmark complet en 1080p et en 720p depuis son nouveau barème (0.8.6), la capacité passée de la batterie sur un vrai portable, la fiche mémoire détaillée et le test Curve Optimizer sur un processeur AMD, les cartes graphiques AMD dédiées et Intel. Ces parcours ne sont vérifiés que par les tests simulés et la lecture du code.

Dernières versions (le détail de toutes les versions est dans [CHANGELOG.md](CHANGELOG.md)) :

| Version | Nouveautés |
|---|---|
| **0.8.8.1** | Petite correction : les constats portent un nom neutre (« Identifiant de publicité » au lieu de « Identifiant de publicité désactivé », qui pouvait se lire à l'envers) ; sur l'accueil, les lignes de « À réparer » et « À optimiser » disent l'état constaté et l'état attendu, puis, une fois l'autorisation de Windows donnée, ce que MAUS va faire (« Couper l'identifiant de publicité ») |
| **0.8.8** | Nouvel accueil simple « Tester mon PC » ; fiches de la mémoire et de la carte graphique plus complètes ; outils de passionnés rangés dans le mode technicien ; image de votre PC à partager ; allemand et portugais du Brésil ; tests du processeur et de la mémoire plus justes ; catalogue des pilotes revérifié le 16/12/2026 |
| **0.8.7.3** | Petite version d'entretien : le rapport texte de la ligne de commande masque le compte et le nom du PC, comme les autres rapports ; tests et CodeQL à jour |
| **0.8.7.2** | Petite version de nouveautés : « La barre des tâches ne répond plus » sur l'accueil (redémarrer l'Explorateur, sans droits administrateur), vos propres notes dans le carnet de santé, carte « Bilan après montage » (écran resté à 60 Hz, mémoire sans XMP/EXPO…) |

À venir : signature du code, et d'autres essais sur de vrais PC.

## Installer

Configuration requise : Windows 11 23H2 (build 22631) ou plus récent, processeur x64.

**Le plus simple : le [Microsoft Store](https://apps.microsoft.com/detail/9NXNPZX2LFQF)**. Ouvrez la fiche de MAUS (ou cherchez « MAUS » dans le Store), puis « Obtenir ». Le paquet du Store est signé par Microsoft : Windows n'affiche pas l'avertissement SmartScreen, et le Store installe les mises à jour.

**Ou avec winget**, le gestionnaire de logiciels intégré à Windows 11. Dans PowerShell ou le Terminal :

```powershell
winget install TERMINATORmdel101.MAUS
```

Avant d'entrer dans le catalogue de winget, une version passe la validation de Microsoft (analyse antivirus et installation d'essai) ; les petites versions publiées seulement sur GitHub n'y sont pas. Mise à jour : **fermez MAUS**, puis `winget upgrade TERMINATORmdel101.MAUS`. Si MAUS reste ouvert, son installateur refuse de continuer et la mise à jour échoue.

**Ou à la main :** téléchargez `MAUS-<version>-installation.exe` dans la [dernière version](https://github.com/TERMINATORmdel101/MAUS/releases/latest) et lancez-le. MAUS s'installe dans `Program Files`, avec un raccourci dans le menu Démarrer ; .NET est inclus, rien d'autre à installer. Mise à jour : dans MAUS, « À propos » > « Y a-t-il une nouvelle version ? » ouvre la page de la dernière version ; fermez MAUS, puis lancez le nouvel installateur. Une fois MAUS installé, « À propos » > « Vérifier mon installation » donne une empreinte à comparer au fichier `MAUS-<version>-programme.sha256` publié avec cette version. Chaque installateur est fabriqué par GitHub à partir du code public (vérifiable avec `gh attestation verify MAUS-<version>-installation.exe -R TERMINATORmdel101/MAUS`).

**Windows dit « éditeur inconnu » ?** C'est attendu : l'installateur n'a pas encore de signature (voir *Code signing policy* ci-dessous). winget utilise le même fichier, dont il vérifie lui-même l'empreinte. Votre navigateur peut aussi prévenir au téléchargement, pour la même raison. Avant de continuer, vérifiez le fichier :

- il vient de la page des [Releases](https://github.com/TERMINATORmdel101/MAUS/releases) de ce dépôt ;
- son empreinte est celle écrite dans `MAUS-<version>-installation.exe.sha256`, sur la même page. Pour la lire, dans PowerShell, depuis le dossier du téléchargement : `Get-FileHash .\MAUS-<version>-installation.exe`.

Si Windows SmartScreen affiche « Windows a protégé votre ordinateur », cliquez sur « Informations complémentaires », puis sur « Exécuter quand même ». Windows demande ensuite son autorisation habituelle, avec « Éditeur : Inconnu », comme il le fera chaque fois que MAUS aura besoin des droits administrateur.

Si Windows bloque le fichier sans proposer « Exécuter quand même » (Contrôle intelligent des applications, actif sur certains PC), prenez la version du Microsoft Store, signée par Microsoft ; elle peut avoir une version de retard. Ne coupez pas une protection de Windows pour installer MAUS.

**Désinstaller :** pour retrouver vos réglages d'origine, annulez d'abord vos corrections : « Plus d'outils » sur l'accueil, page Historique, « Toutes les fonctionnalités », « Actualiser », puis « Tout annuler » ou « Tout annuler d'aujourd'hui ». Ensuite : Paramètres > Applications > Applications installées > MAUS > Désinstaller. Avec l'installateur ou winget, la tâche de l'audit automatique est retirée aussi, et une question propose de supprimer les sauvegardes de pilotes, les journaux de diagnostic et les fichiers temporaires (par défaut, ils restent). Vos choix, l'historique des scores et le journal des corrections, qui contient les valeurs d'origine, restent dans `%ProgramData%\MAUS` et `%LOCALAPPDATA%\MAUS` : supprimez ces deux dossiers si vous n'en avez plus besoin. Le pilote PawnIO, s'il a été installé, se retire à part, dans la même liste d'applications.

**Version du Microsoft Store :** la désinstallation ne pose pas cette question et ne retire pas la tâche de l'audit automatique. Si vous utilisez cet audit, désactivez-le d'abord (après un audit, avec « Toutes les fonctionnalités » : page Corrections > « Autres outils et réglages » > « Vos choix ») ; sinon sa tâche échoue ensuite chaque semaine, sans rien faire. Les deux dossiers et le pilote PawnIO restent aussi. Pour passer d'une version à l'autre (Store ou installateur), désinstallez d'abord la première, puis programmez de nouveau l'audit automatique si vous l'utilisiez.

## Aide et signalements

- **Aide, questions** : [site d'aide de MAUS](https://sites.google.com/view/maus-help/accueil).
- **Un défaut, une idée** : ouvrez une [issue](https://github.com/TERMINATORmdel101/MAUS/issues) (le bouton « Signaler sur GitHub » de MAUS prépare le texte). Le résumé « Demander de l'aide » de MAUS peut y être collé.
- **Une faille de sécurité** : en privé seulement, voir [SECURITY.md](SECURITY.md).

## Code signing policy

MAUS has applied for free code signing by [SignPath.io](https://about.signpath.io), with a certificate from the [SignPath Foundation](https://signpath.org).

**Status:** the application was **declined for now** (October 2026: the project is still too new and not yet widely known); it will be submitted again later. Current releases on GitHub and winget are **not signed**; the Microsoft Store package is signed by Microsoft as part of Store distribution. If a new application is accepted, only installers built by the project's own build from this repository's source code will be signed.

Team roles:

- Committers and reviewers: [TERMINATORmdel101](https://github.com/TERMINATORmdel101) (maintainer; code written with Claude, an AI by Anthropic, and reviewed by the maintainer)
- Approvers: [TERMINATORmdel101](https://github.com/TERMINATORmdel101)

Privacy policy: this program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. MAUS has no telemetry. Network access happens only for actions the user starts; the full list is in [PRIVACY](PRIVACY).

*En français :* MAUS a demandé une signature du code gratuite à SignPath.io, avec un certificat de la SignPath Foundation. La demande a été **refusée pour l'instant** (octobre 2026 : projet encore trop récent et peu connu) ; elle sera refaite plus tard. Les versions actuelles sur GitHub et winget ne sont **pas signées** ; le paquet du Microsoft Store est signé par Microsoft. MAUS n'envoie aucune information sur le réseau sans une action de l'utilisateur.

## Compiler

Prérequis : SDK .NET 10. Pour fabriquer l'installateur ou le paquet du Store : Visual C++ (composant Visual Studio `VC.Tools.x86.x64`) avec un SDK Windows, pour compiler le lanceur `MAUS.exe`, et [Inno Setup 7](https://jrsoftware.org/isinfo.php) pour l'installateur.

```bash
dotnet build Maus.slnx
dotnet test Maus.slnx
```

Audit en ligne de commande (outil à compiler, pas livré avec MAUS ; lecture seule ; certains contrôles demandent une invite de commandes administrateur) :

```bash
dotnet run --project src/Maus.Cli -- --module M06
dotnet run --project src/Maus.Cli -- --lang en --html rapport.html
dotnet run --project src/Maus.Cli -- --summary
dotnet run --project src/Maus.Cli -- --version
```

Corrections en ligne de commande (invite de commandes **administrateur**) : `--plan` affiche les corrections proposées sans rien modifier, `--apply ID...` ou `--apply-recommended` les applique après confirmation (point de restauration vérifié d'abord, sauf avec `--without-restore-point` ; s'il échoue, rien n'est appliqué), `--journal` liste les séances et `--revert SEANCE` remet les valeurs d'origine.

L'application graphique (`src/Maus.App`) s'ouvre sans droits administrateur et lance son moteur (`MAUS.exe --engine`) à la demande. Installateur : `installer\build-installer.ps1` ; paquet du Microsoft Store : `installer\msix\build-msix.ps1` (voir [installer/msix/README.md](installer/msix/README.md)).

## Organisation du code

| Dossier | Rôle |
|---|---|
| `src/Maus.Core/Abstractions` | Contrat des modules (`IAuditModule`), constats, verdicts |
| `src/Maus.Core/Platform` | Lecture du registre, de WMI et de commandes système (liste fermée de commandes en lecture seule) |
| `src/Maus.Core/Engine` | Audit (modules en parallèle) et moteur administrateur (`Broker` : liste fermée d'opérations, canal privé, lancement à la demande) |
| `src/Maus.Core/Fixes` | Corrections réversibles : journal, point de restauration vérifié, Apply / Verify / Revert, profils |
| `src/Maus.Core/Hardware` | Profil matériel commun (fixe ou portable, CPU, GPU) |
| `src/Maus.Core/Rules` et `Catalog` | Règles de registre et catalogues en JSON, chaque seuil avec sa source |
| `src/Maus.Core/Modules` | Un dossier par module d'audit (M01 à M20) |
| `src/Maus.Core/Workshop` | Atelier matériel : inventaire, capteurs, processus, mémoire, tests |
| `src/Maus.Core/Follow` | Page Suivi : comparaisons de relevés déjà gardés, carnet de santé, fiche du matériel, dossier du PC |
| `src/Maus.Core/Localization` | Traductions (le français est la langue source) |
| `src/Maus.Core/Reporting` | Score de santé, rapports texte, JSON et HTML |
| `src/Maus.Core/Simple` | Constat de l'accueil simple : à réparer, à optimiser, à faire vous-même |
| `src/Maus.Core/Preferences` | Vos choix : ceux de l'affichage dans votre profil, ceux qui guident l'audit et les corrections dans un dossier protégé |
| `src/Maus.Core/Diagnostics` | Journal des erreurs imprévues, gardé sur le PC, jamais envoyé ; messages d'erreur en clair |
| `src/Maus.Core/Legal` | Avertissements du premier lancement et rappels avant une action |
| `src/Maus.Bench` | Benchmark visuel (Direct3D 11 et 12) |
| `src/Maus.Cli` | Audit et corrections en ligne de commande |
| `src/Maus.App` | Interface WPF |
| `src/Maus.App/Host` | Lanceur natif du `MAUS.exe` publié (C++) |
| `tests` | Tests automatiques avec registre, WMI et matériel simulés |
| `installer` | Installateur (Inno Setup), paquet du Microsoft Store (MSIX) ; les fiches winget sont dans [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs/tree/master/manifests/t/TERMINATORmdel101/MAUS) |
| `tools` | Outil des traductions, images de l'application |
| `docs` | Captures d'écran et document de conception de la sécurité du moteur |
| `assets` | Logo |
| `licenses` | Texte de la LGPL-2.1 (modules PawnIO) |
| `.github` | Fabrication de l'installateur et du paquet du Store, tests, analyse CodeQL, rappel mensuel des catalogues, Dependabot, modèles de tickets |
| `third-party` | PresentMon (outil d'Intel, licence MIT, qui mesure les images par seconde) et sa licence, livrés avec MAUS |

## Contribuer

Les suggestions d'amélioration sont les bienvenues : ouvrez une *issue* ou proposez une *pull request*. Lisez aussi [TRADEMARKS.md](TRADEMARKS.md) : le nom MAUS est réservé à la version officielle.

## Licence

MAUS est un logiciel libre distribué sous licence **GNU GPL version 3** (GPL-3.0-only, texte complet dans [LICENSE](LICENSE)), avec les conditions additionnelles de l'article 7 décrites dans [TRADEMARKS.md](TRADEMARKS.md). Il est fourni sans aucune garantie.

MAUS est un logiciel indépendant. Il n'est affilié ni à Microsoft, NVIDIA, AMD, Intel ou Anthropic, ni approuvé par eux. Windows et Xbox sont des marques du groupe Microsoft ; les autres marques citées appartiennent à leurs propriétaires respectifs.
