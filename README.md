<p align="center"><img src="assets/logo/maus-logo-800.jpg" alt="MAUS" width="420"></p>

# MAUS

**Maintenance · Audit · Updates · Sécurité** — l'utilitaire qui audite, répare et optimise Windows 11 en toute transparence.

[In English](#in-english)

> MAUS est conçu et codé avec Claude, une IA d'Anthropic, sous la direction de son auteur, technicien de maintenance en informatique.

**Gratuit · Libre (GPL-3.0) · Aucune donnée collectée · Version bêta 1.0.2**

> **Nouveau, la 1.0.2 (1er janvier 2027) :** la fiche de la carte graphique a un guide pour la régler avec MSI Afterburner, pas à pas. MAUS explique et ne règle rien lui-même.
>
> **Aussi dans cette version (numéro 1.0.1, pas publiée seule) :** la fiche Mémoire, avec les horloges, les tensions et tous les timings dans un seul tableau, est de nouveau visible par tous : Atelier, « Mon PC », « Mémoire ». En DDR5, elle donne aussi la température et les tensions réglées de chaque barrette. Et une liste de 159 puces DDR3, DDR4 et DDR5 dit ce qu'elles valent, avec la source de chaque résultat.
>
> **La 1.0.0 (27 décembre 2026), première version bêta de MAUS :** l'accueil dit combien de points sont à voir, combien MAUS peut en réparer et ce que chaque réparation apporte. Le bouton « Un souci précis ? » part de ce que vous constatez (un PC lent, un plantage, un disque plein) et ouvre le bon outil. Les affaires de goût, comme les animations de Windows, ne comptent plus comme des défauts : votre score peut monter sans que votre PC ait changé. Cette version a été essayée en vrai sur très peu de PC : sauvegardez d'abord vos données.
>
> *New in 1.0.2 (January 1, 2027): the graphics card sheet has a step-by-step guide to tuning the card with MSI Afterburner. MAUS explains and tunes nothing itself.*
>
> *Also in this version (numbered 1.0.1, not released on its own): the memory details, with the clocks, voltages and all the timings in a single table, are visible to everyone again: Workshop, “My PC”, “Memory”. On DDR5, they also give the temperature and the set voltages of each module. And a list of 159 DDR3, DDR4 and DDR5 chips says how good they are, with the source of each result.*
>
> *1.0.0 (December 27, 2026), the first beta version of MAUS: the home page says how many points there are to look at, how many of them MAUS can repair and what each repair brings. The “A specific problem?” button starts from what you notice (a slow PC, a crash, a full disk) and opens the right tool. Matters of taste, such as the animations of Windows, no longer count as defects: your score may go up although your PC has not changed. This version has been tried for real on very few PCs: back up your data first.*

**Disponible sur le [Microsoft Store](https://apps.microsoft.com/detail/9NXNPZX2LFQF)** depuis novembre 2026. Ou avec winget :

```powershell
winget install TERMINATORmdel101.MAUS
```

Ou téléchargez l'installateur dans les [Releases](https://github.com/TERMINATORmdel101/MAUS/releases/latest) (voir [Installer](#installer), aussi pour l'avertissement « éditeur inconnu » de Windows). Une nouvelle version y paraît d'abord ; winget et le Microsoft Store ne la donnent qu'après l'avoir validée. Pour Windows 11 (essayé sur la 26H2). Aide et questions : [site d'aide de MAUS](https://sites.google.com/view/maus-help/accueil).

## En bref

1. **Cliquez sur « Tester mon PC »** : MAUS lit votre PC sans changer aucun réglage et vous dit, en français clair, ce qui va, ce qui peut être amélioré et ce qui pose problème.
2. **Choisissez vos corrections** : chacune dit ce qu'elle change et, quand ils sont connus, son gain et ses risques. Avant de les appliquer, MAUS essaie de créer un point de restauration et vous prévient s'il n'y arrive pas (recommandé ; décochable dans la page Corrections).
3. **Pour revenir en arrière** : sur l'accueil, « Voir l'Historique », à côté de « Dernières corrections » et de leur date (ou « Plus d'outils », page Historique), « Voir mes corrections », puis « Tout annuler » ou « Tout annuler d'aujourd'hui » (si un bouton n'est pas affiché, passez au suivant). MAUS remet les valeurs d'origine, sauf mention contraire ; une valeur changée depuis est laissée telle quelle.
4. **Pour aller plus loin** (« Plus d'outils ») : l'Atelier (fiche du matériel, températures en direct, tests), la page Suivi et le benchmark visuel. Un PC lent, un démarrage long, un plantage ? Le bouton « Un souci précis ? » mène à la liste des réponses. Après un écran bleu ou un arrêt brutal, l'accueil le dit de lui-même à l'ouverture suivante de MAUS, avec une piste et la première chose à faire.

## In English

MAUS is a free, open-source Windows 11 utility. Click “Test my PC” ([screenshot](docs/captures/accueil-en.png)): it first runs a **read-only audit** (updates, privacy, startup, drivers, hardware health…) and explains every finding in plain language, then lets you choose **fixes that can be undone, unless stated otherwise**. “More tools” opens the rest: the Workshop (hardware details, live temperatures, stress tests), the Follow-up page (what changed over time) and a visual benchmark. MAUS opens without administrator rights and asks Windows for permission only when an action needs it. No telemetry, no exaggerated performance claims.

**Undo your fixes.** “More tools”, History page, “See my fixes”, then “Undo everything” or “Undo all of today” (if a button is not shown, go on to the next one). MAUS puts the original values back, unless stated otherwise; a value that has changed since is left as it is. Before the fixes, MAUS tries to create a restore point and tells you if it cannot (recommended; you can untick it on the Fixes page).

Available in English, French, Spanish, German and Brazilian Portuguese; the translations are made with Claude and have not been checked by native speakers yet. Beta version, designed and coded with Claude, an AI by Anthropic, under the direction of its author, an IT maintenance technician. A problem, or a mistake in a text? Open an [issue](https://github.com/TERMINATORmdel101/MAUS/issues) (free GitHub account needed) or, without an account, write to the address given on the [MAUS help site](https://sites.google.com/view/maus-help/accueil), with your MAUS version. If MAUS stopped on an error, attach the latest `erreur-…` file from `%LocalAppData%\MAUS\logs`; read it first, issues are public.

**Install.** The easiest way is the [Microsoft Store](https://apps.microsoft.com/detail/9NXNPZX2LFQF): that version is signed by Microsoft and updates itself. In a terminal, `winget install 9NXNPZX2LFQF --source msstore` installs the same one, once you accept the terms of the Store. Or run `winget install TERMINATORmdel101.MAUS`, or download `MAUS-<version>-installation.exe` from the [latest release](https://github.com/TERMINATORmdel101/MAUS/releases/latest). A new version appears there first; winget and the Microsoft Store offer it only after their own validation. In the Store, the publisher is named TERMINATEURmdel101; the GitHub account and the winget package use the name TERMINATORmdel101: it is the same author. You need an x64 processor; .NET is included. Since 0.9.0 the download is clearly larger (about 170 MB): it contains the pictures of the new benchmark scenes ([screenshot](docs/captures/nouvelles-scenes.jpg)). Tried on Windows 11 26H2. Installs from 23H2, a version Microsoft no longer maintains. On a PC with an ARM64 processor, Windows can run MAUS through emulation: tried only on 25H2, on virtual machines of GitHub, never on a real PC. MAUS opens in the display language of Windows, or in English if it does not have that language. Try it first on a PC whose data is backed up.

**Tried on the author's Windows PCs**, with 1.0.0 before its last changes for the first line, 0.8.9 for the next two, 0.9.0 before its last changes for the fourth, and versions 0.8.6 to 0.8.7.2 for the others:

- the audit without administrator rights, in the five languages, and its report printed in French and in German;
- the simple home screen: the PC test, one optimization with administrator rights and its restore point, the check that follows, then the undo from the History page;
- the detailed memory reading on an AMD Ryzen 9 9900X3D (DDR5): current timings, clocks and voltages identical to those of ZenTimings;
- the three new benchmark scenes, watched in full screen on a GeForce RTX 2080 Ti (the city has been remade since: its new version has only been seen in images);
- the audit with and without administrator rights, a fix applied then undone, a restore point, the Follow-up page;
- the full benchmark in 1440p and 4K (Intel processor);
- the audit without administrator rights on an AMD Ryzen 9 9900X3D PC (DDR5, NVIDIA card, AMD integrated graphics);
- without administrator rights: restarting a frozen taskbar, health log notes, the check after building a PC, the date of the last real restart.

**Seen on new virtual machines of GitHub**, with 1.0.0. Nobody is in front of the screen: a program clicks in MAUS, then reads the settings again in Windows. These machines give administrator rights without the usual permission question from Windows, and nothing was restarted there.

- “Repair” (a single fault, set on purpose: the Windows Update service turned off) and “Optimize”, then their undo, on Windows 11 25H2 (ARM processor) and Windows Server 2025;
- the same on Windows 11 25H2 with a drive that has kept the permissions set by a format: 0.9.0 refused every fix there;
- the undo of fixes made by 0.8.8 and 0.9.1, on these two versions of Windows;
- on Windows 11 25H2: the restore point refused, MAUS closed during the fixes, MAUS stopped dead in the middle of one of them, and its administrator engine stopped on its own. MAUS says so each time, and what was done is undone;
- without any window or question: installing and updating from 0.9.1, on these two versions of Windows, and uninstalling, on Windows Server only.

The author also tried 1.0.0 before its release and reported no problem, but the details were not written down.

**Not tried on a real PC yet, or tried with no written result** (only checked by simulated tests, by reading the code or on these machines of GitHub):

- the "Repair" button of the simple home screen, and most of what is new or corrected since 0.8.8;
- with this version: a test with administrator rights, a fix and its undo, installing, updating and uninstalling (installer, winget, Microsoft Store), and the winget command that installs the Store version;
- the Windows repair (DISM, then SFC), a complete software update through winget, actions on the graphics driver, installing or removing PawnIO, undoing fixes after reinstalling MAUS;
- the "Watch the new scenes" button of the benchmark, and these scenes on a dedicated AMD card, an Intel card or a laptop;
- the benchmark with administrator rights, or complete in 1080p and 720p, or stopped by sleep, full memory or a missing graphics driver;
- battery wear history on a real laptop, memory details on other AMD processors, the Curve Optimizer test on AMD, dedicated AMD and Intel graphics cards and their Resizable BAR, the health counters of a hard drive or a SATA SSD;
- the information about an internal disk that File Explorer does not show (never initialized, offline or without a drive letter).

<details>
<summary><b>“Unknown publisher” warning, update, uninstall</b></summary>

**Windows says “unknown publisher”?** This is expected: the installer is not signed yet; your browser may warn you too. winget uses the same file and checks its fingerprint itself. Check the file first: it must come from the [Releases](https://github.com/TERMINATORmdel101/MAUS/releases) page of this repository, and in PowerShell, from the download folder, `Get-FileHash .\MAUS-<version>-installation.exe` must give the value written in `MAUS-<version>-installation.exe.sha256`, on the same page. If Windows SmartScreen shows “Windows protected your PC”, choose “More info”, then “Run anyway”. Windows then asks for its usual permission, with “Publisher: Unknown”. If Windows blocks the file without offering “Run anyway” (Smart App Control), use the Microsoft Store version; it can be one version behind. Do not turn off a Windows protection to install MAUS.

**Update.** The Microsoft Store updates its own version. Otherwise, close MAUS first, then run `winget upgrade TERMINATORmdel101.MAUS`, or the new installer (“About” > “Is there a new version?” opens its page).

**Uninstall.** To get your original values back, undo your fixes first (see “Undo your fixes” above). Then go to Settings > Apps > Installed apps > MAUS > Uninstall; a question offers to delete the driver backups, diagnostic logs and temporary files. With `winget uninstall`, it only appears with `--interactive`. Your choices, the score history and the log of original values stay in `%ProgramData%\MAUS` and `%LOCALAPPDATA%\MAUS`: you can delete them, but without the first one MAUS can no longer undo anything. The PawnIO driver, if you installed it, stays too: remove it from the list of installed apps. The Microsoft Store version asks no question and leaves the weekly audit task: if you use it, turn it off first (with “All features”: MAUS Settings > “Behavior” tab > “Automatic audit every week”); otherwise it fails every week. To go from the Microsoft Store version to the installer, or the reverse, uninstall the first version, install the other, then turn this audit on again.

**Already uninstalled, or MAUS no longer opens?** As long as `%ProgramData%\MAUS` is there, reinstall MAUS (same version or newer): it reads its log again, and the History page lets you undo. If a restore point was created before the fixes, Windows System Restore can also go back to it, with other settings, drivers and programs of that date.

</details>

The rest of this page is in French, except the [code signing policy](#code-signing-policy). [PRIVACY](PRIVACY) and the way to report a vulnerability ([SECURITY.md](SECURITY.md)) are also in English.

## Captures d'écran

**Accueil simple** : un bouton pour savoir si votre PC va bien. Les constats montrés ici sont des exemples.

![Accueil de MAUS : « On vérifie votre PC ? », un grand bouton « Tester mon PC », environ une minute, sans rien changer, et la carte « Envie d'aller plus loin ? »](docs/captures/accueil.png)

| Le test lit votre PC | Le constat, en clair |
|---|---|
| ![Test en cours : Windows et ses mises à jour, le démarrage, les disques, la sécurité, le matériel](docs/captures/accueil-test.png) | ![Constat : score, carte « À réparer » et carte « À optimiser », avec un bouton chacune](docs/captures/accueil-constat.png) |
| **Vous choisissez (tout est coché d'avance), rien n'est modifié sans votre accord** | **C'est fait, et annulable, sauf mention contraire** |
| ![Feuille de confirmation : chaque réparation est cochée d'avance, peut être décochée et porte la mention « annulable »](docs/captures/accueil-reparer.png) | ![Réparations faites, avec les boutons « Voir ce qu'il reste », « Refaire le test », « Annuler ces réparations » et « Enregistrer le rapport »](docs/captures/accueil-fait.png) |

**Suivi** : ce qui a bougé sur ce PC au fil du temps. Rien ne part du PC.

![Page Suivi de MAUS : « Windows a-t-il défait mes réglages ? » et « Qu'est-ce qui a changé ? », avec des données d'exemple](docs/captures/suivi.png)

| Atelier > Tests | Benchmark |
|---|---|
| ![Onglet Tests de l'Atelier : processeur, mémoire, carte graphique, disque, réseau, écran et périphériques, avec « Tout tester »](docs/captures/atelier-tests.png) | ![Page Benchmark : bouton « Voir les nouvelles scènes », tests, DirectX 11 ou 12, résolution, avec un résultat d'exemple](docs/captures/benchmark.png) |
| Processeur, mémoire vive et mémoire vidéo testés à fond, avec arrêt automatique en cas de surchauffe quand la température et sa limite sont lisibles. | Benchmark visuel en plein écran : cinq scènes, un test de lancer de rayons, le processeur. Et trois nouvelles scènes à regarder, sans score. |

**Atelier > Mon PC > Mémoire** (depuis la 1.0.2) : tout dans un seul tableau, ici avec des valeurs d'exemple.

![Fiche Mémoire de l'Atelier : horloges, tensions, timings et une colonne par barrette, avec le type et la qualité de ses puces (valeurs d'exemple)](docs/captures/memoire.png)

**Les trois nouvelles scènes du benchmark** (0.9.0), calculées par MAUS sur une GeForce RTX 2080 Ti en 1440p : la ville sous la pluie, la Terre vue de l'orbite, l'aube en montagne.

![Trois images du benchmark : une rue commerçante la nuit sous la pluie, la Terre et les lumières des villes vues de l'orbite, une montagne enneigée à l'aube](docs/captures/nouvelles-scenes.jpg)

<p align="center"><img src="docs/captures/surveillance.png" alt="Fenêtre de surveillance : images par seconde, erreurs matérielles et de Windows, températures, consommation et fréquences en direct" width="360"></p>

**Fenêtre de surveillance** : images par seconde au-dessus du jeu, erreurs matérielles, températures, fréquences et ventilateurs en direct. (Image de la 0.8.6 : la taille, l'opacité et la position du compteur se règlent maintenant dans le mode technicien.)

## Principes

- **Audit d'abord, action ensuite.** Un scan en lecture seule produit un rapport (vert, bleu, orange, rouge) avant toute modification.
- **Annulable, sauf mention contraire.** Les valeurs d'origine sont notées avant chaque changement. Un point de restauration vérifié est recommandé avant les corrections ; s'il échoue, MAUS vous demande s'il faut continuer.
- **Tout est expliqué.** Chaque correction dit ce qu'elle change et comment revenir en arrière ; son gain et ses risques sont écrits quand ils sont connus.
- **Rien de dangereux en automatique.** BIOS, XMP/EXPO et overclocking sont guidés, jamais exécutés.
- **Honnête sur les gains.** Dans les jeux, le gain des réglages de Windows est faible, souvent impossible à mesurer : MAUS le dit, et ne coupe jamais une protection ou une fonction utile de Windows pour gratter un chiffre.
- **Aucune donnée inventée.** Chaque limite de sécurité du matériel (température, tension) cite sa source publiée ; un seuil de jugement sans source est annoncé comme choisi par MAUS.
- **Aucune télémétrie.** MAUS n'envoie rien à ses auteurs, et n'utilise le réseau que pour une action que vous lancez (voir [PRIVACY](PRIVACY)).

## Ce que fait MAUS

- **Audit** de 20 domaines de Windows 11 (modifications risquées, réparation, mises à jour, confidentialité, alimentation, effets visuels, Game Bar, BIOS, carte graphique, mémoire, santé du matériel, démarrage, sécurité, écran, overclocking, atelier, périphériques, réseau, sauvegardes, logiciels à mettre à jour), résumé par un **score de santé**. Il dit aussi si le disque est chiffré par BitLocker (avec les droits administrateur), avec un encadré avant une mise à jour du BIOS (MAUS ne lit jamais la clé et ne suspend rien lui-même), quelle mise à jour échoue et avec quel code, et si Microsoft retient une nouvelle version de Windows.
- **Corrections annulables, sauf mention contraire**, choisies ligne par ligne ou par profil, avec point de restauration vérifié et, dans l'Historique, les boutons « Annuler cette séance » et « Annuler cette correction ». Quand un redémarrage est attendu, MAUS a le bouton « Redémarrer le PC » : il pose d'abord une question et ne ferme aucun programme de force.
- **Page Suivi** : ce que Windows a défait de vos corrections, ce qui a changé entre deux audits, carnet de santé du PC, plantages des 30 derniers jours, démarrages avant et après une séance, pièce changée, bilan après montage, audits de la semaine et dossier du PC à imprimer pour une revente ou une réparation.
- **Atelier matériel** : fiche d'identité du PC (mémoire et carte graphique comprises), guide pour régler la carte graphique avec MSI Afterburner (MAUS explique, il ne règle rien), jauges de sécurité (températures, tensions), mesures en direct, gestionnaire des tâches qui explique les processus courants et signale les autres, « Pourquoi mon PC est lent ? » (une minute de mesures, ce que le dernier test a vu, et une seule action par quoi commencer), capacité passée de la batterie, tests du processeur (dont, en mode technicien, un programme complet pour valider un Curve Optimizer ou un undervolt), de la mémoire vive et de la mémoire vidéo. Un test s'arrête de lui-même si la carte graphique atteint son seuil de ralentissement (NVIDIA seulement), si le processeur dépasse sa limite de 5 °C ou plus, ou s'il reste 10 minutes à cette limite (Intel et la plupart des Ryzen de bureau depuis la série 2000). La température du processeur demande le pilote PawnIO : sans elle, ou sans limite connue, pas d'arrêt sur ce critère, et MAUS le dit avant le test.
- **Mémoire en détail** (avec le pilote libre PawnIO, installé seulement si vous le voulez) : puce SPD de chaque barrette (profils JEDEC, XMP, EXPO), timings réels sur Ryzen et Intel Core, FCLK / UCLK / MCLK sur Ryzen (timings comparés à d'autres outils sur deux processeurs seulement : CPU-Z sur un Core i7-8700K, ZenTimings sur un Ryzen 9 9900X3D), température et tensions réglées de chaque barrette DDR5 quand elle les donne, type et qualité de ses puces, vraie température, tension et consommation du processeur.
- **Images par seconde** au-dessus du jeu, **relevé pendant une partie** (températures, goulots d'étranglement, bilan clair, export CSV) et **vos résultats précédents** (Atelier, onglet Tests) pour voir l'effet d'un réglage.
- **Benchmark visuel** (DirectX 11 et 12, lancer de rayons, processeur), avec arrêt de sécurité si la carte graphique atteint son seuil de ralentissement (NVIDIA seulement, quand la carte donne ce seuil ; la chaleur du processeur n'arrête normalement pas une passe, ni sur Intel ni sur les Ryzen), et comparaison avec un ami. Une passe dure une douzaine de minutes. « Voir les nouvelles scènes » montre, pendant environ cinq minutes, la Terre vue de l'orbite, une aube en montagne et une ville sous la pluie : une démonstration sans score, faite pour être lourde (« 720p léger » d'abord avec une puce graphique intégrée ou une carte de moins de 3 Go).
- **Audit automatique chaque semaine** (au choix, avec « Toutes les fonctionnalités » : Paramètres de MAUS, onglet « Comportement ») : MAUS se signale selon votre choix (par défaut : seulement un problème rouge). Depuis une clé USB, MAUS refuse de le programmer : il faut d'abord installer MAUS sur le PC. Avec la version du Microsoft Store, chaque mise à jour de MAUS l'arrête : à l'ouverture suivante, l'accueil propose de le remettre en place.
- **Stockage** : ce qui prend de la place sur le disque (sans rien supprimer ni faire télécharger ; pour les dossiers connus, MAUS dit s'il ne faut pas y toucher, si Windows s'en occupe ou si c'est à vous de voir), « Je n'ai plus de place : par où commencer ? » (cinq endroits à regarder, avec ce que vous perdriez avant la taille) et test de vitesse du disque.
- **Autres tests** (Atelier > Tests) : refroidissement, vraie capacité d'une clé USB, latence des pilotes, écran, clavier et souris, haut-parleurs, batterie, signal Wi-Fi. « Enregistrer le contrôle technique » réunit sur une page le dernier audit, les résultats des tests et les corrections faites aujourd'hui ou depuis l'ouverture de MAUS.
- **Image de votre PC à partager** (Atelier > Mon PC, et page Benchmark) : vos pièces, votre version de Windows et votre dernier score du benchmark s'il a été fait avec ces pièces, sans nom ni numéro de série.
- **Réparation officielle** des fichiers de Windows (DISM puis SFC, avec leur progression dans MAUS) et **mise à jour des logiciels** choisis (winget, dans une fenêtre de commande visible).
- **Test de connexion**, **rapport HTML** avant/après (il garde les corrections du jour, même après un redémarrage), et **« Demander de l'aide »** : un résumé de votre PC à coller sur un forum, relu par vous : MAUS en retire, quand il les reconnaît, les noms du compte, du PC et du domaine, le dossier du profil, l'identifiant du compte, les adresses e-mail et MAC et les numéros de série. Un nom complet, un nom donné à un appareil ou à un partage réseau et une adresse IP ne sont pas reconnus : c'est à vous de les retirer.
- **Cinq langues** : français, anglais, espagnol, allemand et portugais du Brésil. MAUS s'ouvre dans la langue d'affichage de Windows, ou en anglais s'il ne la parle pas. Les traductions sont faites avec Claude, et pas encore relues par des personnes dont c'est la langue : [signalez une erreur](#aide-et-signalements).

## Droits administrateur

MAUS s'ouvre **sans** les droits administrateur. Sur l'accueil simple, Windows ne demande votre autorisation que lorsqu'une action en a besoin. MAUS a deux modes (si vous activez le mode technicien, Paramètres > Comportement, il vous laisse choisir à l'ouverture) :

- **Mode limité**, sans droits administrateur : le matériel, les mesures en direct, les processus, l'espace disque et l'audit. Cet audit est partiel : certains contrôles restent gris, et MAUS n'en garde que la date, le carnet de santé et la fiche du matériel (page Suivi). Les options qui ont besoin des droits administrateur (corrections, réparation, fiche mémoire…) sont grisées ; après « Plus d'outils », un bandeau en haut de la fenêtre propose « Toutes les fonctionnalités ».
- **Toutes les fonctionnalités** : toute l'application, avec les droits administrateur, après l'autorisation de Windows.

Ces droits ne sont donnés qu'à un **moteur** séparé : il n'accepte qu'une liste fermée d'opérations, par un canal privé réservé à votre compte et à la fenêtre de MAUS. Il s'arrête seul après 15 minutes sans demande (jamais pendant un test ou un benchmark) ou à la fermeture de MAUS. Le détail est dans [SECURITY.md](SECURITY.md).

## État du projet

Version actuelle : **1.0.2** (1er janvier 2027), en **bêta** : essayée en vrai sur très peu de PC. Commencez par un PC dont les données sont sauvegardées. Elle paraît d'abord sur GitHub, puis sur winget et le Microsoft Store, après leur validation. Elle passe plus de 8 900 tests automatiques, avec registre, WMI et matériel simulés. Ses [défauts connus](docs/criteres-beta.md#défauts-connus) sont publiés, avec ce qu'il reste à essayer.

**Essayé en vrai**, sur les PC Windows de l'auteur, avec la 1.0.0 avant ses dernières retouches pour la première ligne, la 0.8.9 pour les deux suivantes, la 0.9.0 avant ses dernières retouches pour la quatrième, et les versions 0.8.6 à 0.8.7.2 pour les autres :

- l'audit sans droits administrateur, dans les cinq langues, et son rapport imprimé en français et en allemand ;
- l'accueil simple : le test du PC, une optimisation avec les droits administrateur et son point de restauration, la vérification qui suit, puis l'annulation depuis l'Historique ;
- la lecture détaillée de la mémoire sur un AMD Ryzen 9 9900X3D (DDR5) : timings en cours, horloges et tensions identiques à ceux de ZenTimings ;
- les trois nouvelles scènes du benchmark, regardées en plein écran sur une GeForce RTX 2080 Ti (la ville a été refaite depuis : sa nouvelle version n'a été vue qu'en images) ;
- l'audit avec et sans droits administrateur, une correction appliquée puis annulée, un point de restauration, la page Suivi, la fenêtre de confirmation du moteur, « Refermer les droits » ;
- le benchmark complet en 1440p et en 4K (processeur Intel) ;
- l'audit sans droits administrateur sur un PC AMD Ryzen 9 9900X3D (mémoire DDR5, carte NVIDIA, puce graphique AMD) ;
- sans droits administrateur : « La barre des tâches ne répond plus », les notes du carnet de santé, le bilan après montage, la date du dernier vrai redémarrage.

**Vu sur des machines virtuelles neuves de GitHub**, avec la 1.0.0. Personne n'est devant l'écran : un programme clique dans MAUS, puis relit les réglages dans Windows. Ces machines donnent les droits administrateur sans montrer la demande d'autorisation de Windows, et rien n'y a été redémarré.

- « Réparer » (une seule panne, posée exprès : le service Windows Update désactivé) et « Optimiser », puis leur annulation, sur Windows 11 25H2 (processeur ARM) et Windows Server 2025 ;
- la même chose sur un Windows 11 25H2 dont le disque a gardé les droits posés par un formatage : la 0.9.0 y refusait toutes les corrections ;
- l'annulation de corrections faites par la 0.8.8 et la 0.9.1, sur ces deux Windows ;
- sur Windows 11 25H2 : le point de restauration refusé, MAUS fermé pendant les corrections, MAUS arrêté d'un coup au milieu de l'une d'elles, et son moteur administrateur arrêté seul. MAUS le dit chaque fois, et ce qui était fait s'annule ;
- sans fenêtre ni question : l'installation et la mise à jour depuis la 0.9.1, sur ces deux Windows, et la désinstallation, sur Windows Server seulement.

L'auteur a aussi essayé la 1.0.0 avant sa sortie et n'a pas signalé de problème, mais le détail n'a pas été noté.

**Pas encore essayé en vrai**, ou essayé sans résultat noté (vérifié seulement par les tests simulés, la lecture du code ou ces machines de GitHub) :

- le bouton « Réparer » de l'accueil simple, et la plupart des nouveautés et des corrections écrites depuis la 0.8.8 ;
- avec cette version : un test avec les droits administrateur, une correction et son annulation, l'installation, la mise à jour et la désinstallation (installateur, winget, Microsoft Store), et la commande winget qui installe celle du Store ;
- la réparation DISM puis SFC avec sa progression, une mise à jour de logiciel par winget menée jusqu'au bout, une action sur le pilote graphique, PawnIO installé ou retiré sans droits, le bouton « Remettre en place », l'annulation de corrections après avoir réinstallé MAUS ;
- le bouton « Voir les nouvelles scènes » du benchmark, et ces scènes sur une carte AMD dédiée, une carte Intel ou un portable ;
- une passe du benchmark lancée avec les droits administrateur, le benchmark complet en 1080p et en 720p, une passe arrêtée par une mise en veille, une mémoire pleine ou un pilote graphique manquant ;
- la capacité passée de la batterie sur un vrai portable, la fiche mémoire détaillée sur les autres processeurs AMD, le test Curve Optimizer sur un processeur AMD, les cartes graphiques AMD dédiées et Intel et leur Resizable BAR, les compteurs de santé d'un disque dur ou d'un SSD SATA ;
- l'économiseur d'énergie de Windows actif sur un PC branché (sur le PC de l'auteur, MAUS l'a seulement lu éteint), et un écran réglé sur la fréquence « Dynamique » de Windows 11 ;
- l'information sur un disque interne que l'Explorateur ne montre pas (jamais initialisé, hors connexion ou sans lettre).

Dernières versions (toutes sont dans [CHANGELOG.md](CHANGELOG.md)) :

| Version | Nouveautés |
|---|---|
| **1.0.2** | Guide pour régler la carte graphique avec MSI Afterburner ; explication des dangers du BIOS de la carte et de MPT, cachée derrière un avertissement |
| **1.0.1** | Pas publiée seule, arrivée avec la 1.0.2. La fiche Mémoire (horloges, tensions et timings réels dans un seul tableau, puces des barrettes) de nouveau visible par tous, sans mode technicien ; température et tensions réglées de chaque barrette DDR5 ; liste de 159 puces DDR3, DDR4 et DDR5 avec leurs sources |
| **1.0.0** | La première bêta : l'accueil dit combien de points sont à voir, combien MAUS peut en réparer et ce que chaque réparation apporte ; bouton « Un souci précis ? » ; après un écran bleu ou un arrêt brutal, la première chose à faire ; bouton « C'est fait, vérifiez » quand vous avez réglé un point vous-même ; bouton « Redémarrer le PC » quand Windows l'attend ; les affaires de goût ne comptent plus comme des défauts |
| **0.9.1** | Petite correction : sur certains PC, MAUS n'appliquait aucune correction à cause d'un droit sans danger sur le disque `C:` ; quand il doit vraiment refuser, il nomme le compte en cause |
| **0.9.0** | Trois nouvelles scènes à regarder dans le benchmark, sans score : la Terre vue de l'orbite, une aube en montagne, une ville sous la pluie ; benchmark plus rapide à démarrer, qui dit pourquoi il s'est arrêté ; santé des disques durs et des SSD SATA, et Resizable BAR des cartes AMD et Intel Arc, demandés autrement à Windows ; téléchargement plus gros |
| **0.8.9** | La version corrigée, plusieurs centaines de corrections : un même problème compté une seule fois, moins de fausses alertes, conseils en français courant, tests qui disent ce qu'ils n'ont pas pu mesurer, fin de réparation détaillée avec un rapport, bouton « Voir mes corrections » dans l'Historique |
| **0.8.8.1** | Petite correction : les constats portent un nom neutre, et l'accueil dit l'état constaté et l'état attendu, ou ce que MAUS va faire |
| **0.8.8** | Nouvel accueil simple « Tester mon PC » ; fiches de la mémoire et de la carte graphique plus complètes ; outils de passionnés rangés dans le mode technicien ; image de votre PC à partager ; allemand et portugais du Brésil |

## Installer

Configuration requise : Windows 11, processeur x64. Essayé sur Windows 11 26H2. S'installe à partir de 23H2 (build 22631), version que Microsoft n'entretient plus. Sur un PC à processeur ARM (ARM64), Windows peut lancer MAUS par émulation : essayé seulement en 25H2, sur des machines virtuelles de GitHub, jamais sur un vrai PC. Depuis la 0.9.0, le téléchargement est nettement plus gros (environ 170 Mo) : il contient les images des nouvelles scènes du benchmark.

**Le plus simple : le [Microsoft Store](https://apps.microsoft.com/detail/9NXNPZX2LFQF)**. Le paquet du Store est signé par Microsoft : Windows n'affiche pas l'avertissement SmartScreen, et le Store installe les mises à jour. Sur le Store, l'éditeur s'appelle TERMINATEURmdel101 ; le compte GitHub et le paquet winget portent le nom TERMINATORmdel101 : c'est le même auteur.

**Ou avec winget**, le gestionnaire de logiciels intégré à Windows 11 : `winget install TERMINATORmdel101.MAUS`. Mise à jour : **fermez MAUS**, sinon elle échoue, puis `winget upgrade TERMINATORmdel101.MAUS`. C'est le fichier de GitHub, sans signature. Pour la version signée du Microsoft Store : `winget install 9NXNPZX2LFQF --source msstore` ; winget vous demande d'accepter les conditions du Store, et cette version peut en avoir une de retard.

**Ou à la main :** téléchargez `MAUS-<version>-installation.exe` dans la [dernière version](https://github.com/TERMINATORmdel101/MAUS/releases/latest) et lancez-le. .NET est inclus. Mise à jour : dans MAUS, « À propos » > « Y a-t-il une nouvelle version ? » ouvre la page de la dernière version ; fermez MAUS, puis lancez le nouvel installateur. Ensuite, « À propos » > « Vérifier mon installation » donne une empreinte à comparer au fichier `MAUS-<version>-programme.sha256` publié avec cette version. Chaque installateur est fabriqué par GitHub à partir du code public (à vérifier avec l'outil [GitHub CLI](https://cli.github.com), connecté à un compte GitHub : `gh attestation verify MAUS-<version>-installation.exe -R TERMINATORmdel101/MAUS`).

**Windows dit « éditeur inconnu » ?** C'est attendu : l'installateur n'a pas encore de signature ; votre navigateur peut prévenir aussi. winget utilise le même fichier, dont il vérifie lui-même l'empreinte. Vérifiez d'abord le fichier :

- il vient de la page des [Releases](https://github.com/TERMINATORmdel101/MAUS/releases) de ce dépôt ;
- son empreinte est celle écrite dans `MAUS-<version>-installation.exe.sha256`, sur la même page. Pour la lire, dans PowerShell, depuis le dossier du téléchargement : `Get-FileHash .\MAUS-<version>-installation.exe`.

Si Windows SmartScreen affiche « Windows a protégé votre ordinateur », cliquez sur « Informations complémentaires », puis sur « Exécuter quand même ». Windows demande ensuite son autorisation habituelle, avec « Éditeur : Inconnu ».

Si Windows bloque le fichier sans proposer « Exécuter quand même » (Contrôle intelligent des applications), prenez la version du Microsoft Store ; elle peut avoir une version de retard. Ne coupez pas une protection de Windows pour installer MAUS.

**Pour dépanner le PC de quelqu'un d'autre :** [MAUS pour un technicien](docs/technicien.md) donne la marche à suivre, de l'installation au rapport à laisser au client.

**Désinstaller :** pour retrouver vos réglages d'origine, annulez d'abord vos corrections ([En bref](#en-bref), point 3). Ensuite : Paramètres > Applications > Applications installées > MAUS > Désinstaller. La tâche de l'audit automatique est retirée aussi. Une question propose de supprimer les sauvegardes de pilotes, les journaux de diagnostic et les fichiers temporaires (par défaut, ils restent) ; avec `winget uninstall`, elle n'apparaît qu'avec `--interactive`. Vos choix, l'historique des scores et le journal des corrections, qui contient les valeurs d'origine, restent dans `%ProgramData%\MAUS` et `%LOCALAPPDATA%\MAUS` : vous pouvez les supprimer, mais sans le premier, MAUS ne peut plus rien annuler. Le pilote PawnIO, s'il a été installé, se retire à part, dans la même liste d'applications.

**Version du Microsoft Store :** la désinstallation ne pose pas cette question et ne retire pas la tâche de l'audit automatique : si vous l'utilisez, désactivez-le d'abord (avec « Toutes les fonctionnalités » : Paramètres de MAUS, onglet « Comportement »), sinon sa tâche échoue chaque semaine. Pour passer du Store à l'installateur, ou l'inverse, désinstallez d'abord la première version, puis reprogrammez cet audit.

**Déjà désinstallé, ou MAUS ne s'ouvre plus ?** Tant que `%ProgramData%\MAUS` est là, réinstallez MAUS (même version ou plus récente) : il relit son journal, et la page Historique permet d'annuler. Si un point de restauration a été créé avant les corrections, la Restauration du système de Windows peut aussi y revenir ; elle ramène d'autres réglages, pilotes et programmes à cette date.

## Aide et signalements

- **Aide, questions** : [site d'aide de MAUS](https://sites.google.com/view/maus-help/accueil).
- **Un défaut, une idée** : ouvrez une [issue](https://github.com/TERMINATORmdel101/MAUS/issues) (compte GitHub gratuit nécessaire) ; le bouton « Sur GitHub (compte nécessaire) » de MAUS, dans « Demander de l'aide », copie un résumé de votre PC à y coller. Sans compte, le bouton « Par e-mail, sans compte » copie le même résumé et ouvre le site d'aide, où se trouve l'adresse ; indiquez votre version de MAUS.
- **MAUS s'est arrêté sur une erreur** : joignez le fichier `erreur-…` le plus récent (`interface-bloquee.txt` si MAUS s'était figé). Collez `%LocalAppData%\MAUS\logs` dans la barre d'adresse de l'Explorateur, ou suivez le chemin donné par le message de MAUS. Relisez ce fichier d'abord : une issue est publique.
- **Une faille de sécurité** : en privé seulement, voir [SECURITY.md](SECURITY.md).

## Code signing policy

MAUS has applied for free code signing by [SignPath.io](https://about.signpath.io), with a certificate from the [SignPath Foundation](https://signpath.org).

**Status:** the application was **declined for now** (October 2026: the project is still too new and not yet widely known); it will be submitted again later. Current releases on GitHub and winget are **not signed**; the Microsoft Store package is signed by Microsoft as part of Store distribution. If a new application is accepted, only installers built by the project's own build from this repository's source code will be signed.

Team roles:

- Committers and reviewers: [TERMINATORmdel101](https://github.com/TERMINATORmdel101) (maintainer; code written with Claude, an AI by Anthropic, and reviewed by the maintainer)
- Approvers: [TERMINATORmdel101](https://github.com/TERMINATORmdel101)

Privacy policy: this program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. MAUS has no telemetry. Network access happens only for actions the user starts; the full list is in [PRIVACY](PRIVACY).

*En français :* la demande de signature gratuite faite à SignPath a été **refusée pour l'instant** (octobre 2026 : projet encore trop récent et peu connu) ; elle sera refaite plus tard. Les versions actuelles sur GitHub et winget ne sont **pas signées** ; le paquet du Microsoft Store est signé par Microsoft.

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
| `src/Maus.Core/Fixes` | Corrections : journal, point de restauration vérifié, Apply / Verify / Revert, profils |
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
| `tools` | Vérification complète avant d'enregistrer (`verifier.ps1`), contrôles d'une publication (`verifier-publication.ps1`, `fiches-winget.ps1`, `essai-installation.ps1`, `essai-reparation.ps1`), outil des traductions, images de l'application, préparation des shaders du benchmark (`ShaderPack`, lancé par la compilation : plusieurs minutes la première fois) |
| `docs` | Document de conception de la sécurité du moteur, page pour un technicien (`docs/technicien.md`), essais de la 1.0.0 bêta, faits et à faire, et défauts connus (`docs/criteres-beta.md`), guides pour modifier MAUS (`docs/guides`), entretien (`docs/entretien.md`), captures d'écran |
| `assets` | Logo |
| `licenses` | Textes de la LGPL-2.1 (modules PawnIO) et de l'Apache-2.0 (HidSharp) |
| `.github` | Fabrication de l'installateur (puis essais sur des machines neuves : installer, ouvrir, réparer, annuler, désinstaller) et du paquet du Store, tests, analyse CodeQL, rappel mensuel de l'entretien (catalogues, .NET, outils), Dependabot, modèles de tickets |
| `third-party` | PresentMon (outil d'Intel, licence MIT, qui mesure les images par seconde) et sa licence, livrés avec MAUS |

## Contribuer

Les suggestions d'amélioration sont les bienvenues : ouvrez une *issue* ou proposez une *pull request*. Lisez aussi [TRADEMARKS.md](TRADEMARKS.md) : le nom MAUS est réservé à la version officielle.

## Licence

MAUS est un logiciel libre distribué sous licence **GNU GPL version 3** (GPL-3.0-only, texte complet dans [LICENSE](LICENSE)), avec les conditions additionnelles de l'article 7 décrites dans [TRADEMARKS.md](TRADEMARKS.md). Il est fourni sans aucune garantie.

MAUS est un logiciel indépendant. Il n'est affilié ni à Microsoft, NVIDIA, AMD, Intel ou Anthropic, ni approuvé par eux. Windows et Xbox sont des marques du groupe Microsoft ; les autres marques citées appartiennent à leurs propriétaires respectifs.
