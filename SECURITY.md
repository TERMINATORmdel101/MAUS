# Sécurité / Security

## Signaler une faille (français)

Le moteur de MAUS fonctionne avec les droits administrateur : une faille peut avoir des conséquences sérieuses. **Ne la publiez pas dans un ticket public.**

Signalez-la en privé par GitHub : onglet **Security and quality** du dépôt, puis **Report a vulnerability** (https://github.com/TERMINATORmdel101/MAUS/security/advisories/new). Seul le responsable du projet voit le signalement.

Merci d'indiquer : la version de MAUS (fenêtre « À propos »), la version de Windows, ce qu'il faut faire pour reproduire le problème et ce qu'un attaquant pourrait obtenir.

MAUS est un projet bénévole en version alpha : nous répondons dès que possible, sans délai garanti. Une correction est publiée dans une nouvelle version, et le signalement est rendu public une fois la correction disponible, en vous citant si vous le souhaitez.

Seule la **dernière version** publiée reçoit des corrections de sécurité.

## Reporting a vulnerability (English)

The MAUS engine runs with administrator rights, so a vulnerability can have serious consequences. **Please do not report it in a public issue.**

Report it privately through GitHub: **Security and quality** tab of the repository, then **Report a vulnerability** (https://github.com/TERMINATORmdel101/MAUS/security/advisories/new). Only the project maintainer can see the report.

Please include: the MAUS version ("About" window), the Windows version, the steps to reproduce the problem and what an attacker could achieve.

MAUS is a volunteer alpha project: we answer as soon as we can, without a guaranteed delay. A fix is released in a new version, and the report is made public once the fix is available, with credit to you if you wish.

Only the **latest released version** receives security fixes.

## Ce que MAUS fait déjà pour se protéger / What MAUS already does

- La fenêtre de MAUS tourne sans droits administrateur (depuis la 0.8.0). Seul un moteur séparé les reçoit, avec l'autorisation de Windows et seulement quand une action en a besoin (0.8.1) : il n'accepte qu'une liste fermée d'opérations, par un canal privé réservé au compte de l'utilisateur et à la fenêtre qui l'a lancé (fermé au réseau, processus vérifié des deux côtés, chaque demande signée et utilisable une seule fois depuis la 0.8.4 ; coupure après 3 tentatives refusées ; protections de Windows contre l'injection de DLL et les jonctions de dossier), et s'arrête après 15 minutes sans demande. Il ne sert qu'une fenêtre qui est le même programme que lui, et il ne démarre pas s'il manque une protection de Windows indispensable : MAUS reste alors en mode limité et le dit. Depuis la 0.8.4, le moteur demande lui-même confirmation, dans sa propre fenêtre, avant les actions les plus sensibles (aujourd'hui : fermer un programme, pilote graphique, ne plus lancer au démarrage un logiciel de sécurité, un gestionnaire de mots de passe ou un VPN, constat « voulu », annulation d'un réglage sensible, ne plus rien signaler après l'audit de la semaine, ne plus auditer un module). Lancez MAUS normalement : si vous le lancez « en tant qu'administrateur », sa fenêtre garde ces droits et il n'y a pas de moteur séparé ; s'il manque une protection indispensable, elle le dit et se ferme.

  The MAUS window runs without administrator rights (since 0.8.0); only a separate engine gets them, with the Windows permission prompt and only when an action needs it (since 0.8.1). It accepts a closed list of operations over a private channel restricted to the user and to the window that started it (closed to the network, with the process checked on both sides; since 0.8.4, every request is signed and can be used only once, the engine stops after 3 refused attempts, and Windows process mitigations guard against DLL injection and junction redirection), and stops after 15 minutes without a request. It serves only a window that is the same program as itself, and it does not start if an essential Windows protection is missing: MAUS then stays in limited mode and says so. Since 0.8.4, the engine itself asks for confirmation, in its own window, before the most sensitive actions (today: terminating a process, graphics driver actions, no longer starting a security program, a password manager or a VPN at logon, marking a finding as intentional, undoing a sensitive setting, turning off the notification after the weekly audit, no longer auditing a module). Start MAUS normally: if you start it with "Run as administrator", its window keeps these rights and there is no separate engine; if an essential protection is missing, it says so and closes.
- Depuis la 0.8.6, l'audit peut se faire sans aucun droit, l'audit de la semaine tourne sans droits administrateur et sans réseau, le moteur n'écrit dans le registre que dans une liste fermée de clés, et un bouton referme les droits sans fermer MAUS.

  Since 0.8.6, the audit can run without any rights, the weekly audit runs without administrator rights or network, the engine writes to the registry only in a closed list of keys, and a button closes the rights without closing MAUS.
- Depuis la 0.8.6, l'audit dit l'état de BitLocker sans jamais lire la clé de récupération, et MAUS ne suspend ni ne désactive BitLocker lui-même : un test automatique refuse dans le code les méthodes de Windows qui liraient une clé ou changeraient la protection.

  Since 0.8.6, the audit reports the BitLocker state without ever reading the recovery key, and MAUS never suspends or turns off BitLocker itself: an automated test refuses in the code the Windows methods that would read a key or change the protection.
- L'audit est en lecture seule ; les corrections ne sont écrites qu'après un choix de l'utilisateur, avec un point de restauration vérifié (option recommandée ; s'il échoue, MAUS demande s'il faut continuer) et un journal qui permet d'annuler, sauf mention contraire ou si une valeur a changé entre-temps.

  The audit is read-only; fixes are written only after the user has chosen them, with a verified restore point (recommended option; if it fails, MAUS asks whether to continue) and a journal that allows undoing them, unless a fix says otherwise or a value has changed in the meantime.
- MAUS ne lance winget que depuis le dossier protégé des applications de Windows, et jamais avec les droits administrateur. PresentMon, livré dans le dossier de MAUS, n'est lancé que si son empreinte SHA-256 est exactement celle de la copie d'Intel ; ce dossier est un dossier protégé de Windows pour une installation normale (installateur, winget ou Microsoft Store), et MAUS avertit avant de demander les droits administrateur pour une copie lancée d'un autre dossier.

  MAUS starts winget only from the protected Windows apps folder, and never with administrator rights. PresentMon, delivered in the MAUS folder, is started only if its SHA-256 fingerprint is exactly that of Intel's copy; for a normal installation (installer, winget or Microsoft Store) this folder is a protected Windows folder, and MAUS warns before asking for administrator rights for a copy started from another folder.
- Le journal des corrections et les choix qui guident l'audit et les corrections (constats « voulus », modules non audités, profil Game Bar, alimentation du portable, signalement après l'audit de la semaine) sont rangés dans un dossier réservé aux administrateurs (`%ProgramData%\MAUS`) ; les choix d'affichage (langue, thème…) restent dans le profil de l'utilisateur.

  The journal of fixes and the choices that guide the audit and the fixes ("intentional" findings, modules not audited, Game Bar profile, laptop power, notification after the weekly audit) are kept in a folder reserved for administrators (`%ProgramData%\MAUS`); display choices (language, theme…) stay in the user's profile.
- Aucune télémétrie : rien n'est envoyé aux auteurs de MAUS, et le réseau ne sert qu'à une action lancée par l'utilisateur (voir [PRIVACY](PRIVACY)).

  No telemetry: nothing is sent to the authors of MAUS, and the network is used only for an action started by the user (see [PRIVACY](PRIVACY)).
- L'installateur et le paquet du Microsoft Store sont fabriqués par GitHub Actions à partir du code public, après le passage de tous les tests, avec une attestation de provenance vérifiable (`gh attestation verify`) ; l'empreinte SHA-256 de l'installateur est publiée avec chaque version. Depuis la 0.8.4, la version exacte et l'empreinte de chaque bibliothèque ajoutée à .NET, dépendances comprises, sont verrouillées (`packages.lock.json`) : la fabrication sur GitHub refuse une bibliothèque différente. Le code C# est aussi analysé par CodeQL, l'outil de GitHub, à chaque envoi sur `main` et chaque semaine.

  The installer and the Microsoft Store package are built by GitHub Actions from the public code, after all the tests have passed, with a verifiable provenance attestation (`gh attestation verify`); the SHA-256 fingerprint of the installer is published with each version. Since 0.8.4, the exact version and fingerprint of every library added to .NET, dependencies included, are locked (`packages.lock.json`): the build on GitHub refuses a different library. The C# code is also analysed by CodeQL, GitHub's tool, at every push to `main` and every week.
- Tout le détail, opération par opération, est dans le [document de sécurité](docs/store-security-design.md) (en anglais). / Full details, operation by operation: [security design](docs/store-security-design.md).
