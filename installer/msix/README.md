# Paquet MSIX pour le Microsoft Store

Identité réservée dans le Partner Center (07/10/2026) :

| Champ | Valeur |
|---|---|
| Nom du produit | MAUS - Maintenance Audit Updates Security |
| Package/Identity/Name | `TERMINATEURmdel101.MAUS-MaintenanceAuditUpdatesSec` |
| Package/Identity/Publisher | `CN=6B0C0F7F-C76C-4C86-B80A-B15B69E93EBB` |
| PublisherDisplayName | `TERMINATEURmdel101` |
| Store ID | `9NXNPZX2LFQF` (https://apps.microsoft.com/detail/9NXNPZX2LFQF) |

`TERMINATEURmdel101` est l'identité réservée au Partner Center ; le compte GitHub et le paquet winget s'écrivent `TERMINATORmdel101`.

## Pourquoi un paquet MSIX

Un installateur .exe ou .msi n'entre au Store que signé par un certificat reconnu par Microsoft : impossible tant que MAUS n'est pas signé. Un paquet MSIX est signé gratuitement par le Store, mais l'élévation demande la capacité restreinte `allowElevation` (accordée sous conditions strictes) et les écritures dans HKCU n'atteignent les vrais réglages qu'avec `unvirtualizedResources`. Vérifié le 22/10/2026 avec le paquet installé : le moteur s'élève depuis `WindowsApps` ; l'API DISM y échoue (remplacée par `dism.exe /CheckHealth`). Pas vérifié : le fonctionnement sans `allowElevation`.

Les textes ci-dessous renvoient au document de sécurité, `docs/store-security-design.md`.

## Fabriquer le paquet

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File installer\msix\make-store-images.ps1   # seulement si le logo change
powershell -NoProfile -ExecutionPolicy Bypass -File installer\msix\build-msix.ps1
```

Résultat : `artifacts\msix\MAUS-<version>.msix`, non signé (le Store le signe après la certification), son empreinte (`MAUS-<version>.msix.sha256`) et celle du programme (`MAUS-<version>-programme.sha256` : l'empreinte de `MAUS.dll`, celle qu'affiche « Vérifier mon installation »).
Numéro du paquet : le Store veut x.y.z.0. Depuis la 0.8.7.2, la 3e partie vaut z × 100 + w pour une version x.y.z.w
(0.8.7.2 → 0.8.702.0, 0.8.8 → 0.8.800.0) ; MAUS affiche toujours son propre numéro (« 0.8.7.2 »).
Les outils `makeappx` et `makepri` viennent du paquet NuGet officiel `Microsoft.Windows.SDK.BuildTools`
(`msix-tools.csproj`) ; ils ne sont pas livrés avec MAUS.

Le script ne fabrique le paquet que si tout compile sans avertissement et si tous les tests passent, avec exactement les
bibliothèques des `packages.lock.json`. Il refuse d'écraser un paquet de la même version (`-Overwrite` pour passer outre).

**À partir de la 0.8.6, fabriquer le paquet à soumettre sur GitHub**, onglet Actions, « Paquet du Store » (lancé aussi à
chaque version publiée) : même script, à partir du code public, avec une attestation de provenance vérifiable par
`gh attestation verify MAUS-<version>.msix -R TERMINATORmdel101/MAUS`.

Images de la fiche du Store (zone 1:1, affiche 9:16) : `make-listing-images.ps1 -Out publish\store-<version>`.

Différences avec l'installateur classique :
- le dossier de MAUS change à chaque mise à jour (le numéro de version en fait partie) : entre la mise à jour et la
  prochaine ouverture de MAUS, la tâche de l'audit de la semaine ne trouve plus l'ancien dossier. À l'ouverture, MAUS le
  voit (`ScheduledAudit.IsOlderStoreFolder`) et le dit dans une carte de l'accueil, avec un bouton « Remettre en place ».
  Seul ce bouton recrée la tâche, après la question de MAUS ; le lire ne change rien, et Windows demande son autorisation à ce clic si le moteur est arrêté ;
- la désinstallation par Windows ne retire pas la tâche de l'audit de la semaine (l'installateur classique, lui, la retire) :
  la retirer avant (Vos choix > « Désactivé ») ; une tâche oubliée échoue sans rien faire ;
- le paquet n'exécute rien à la désinstallation : restent aussi `%ProgramData%\MAUS` (`journal`, `pilotes`, `logs`,
  `settings`, `tasks`, et `benchmark` si le benchmark a déjà été lancé par le moteur : ce dossier reste vide en temps normal), `%LOCALAPPDATA%\MAUS`, le dossier `\MAUS` du Planificateur et le pilote PawnIO s'il a été
  installé. À reprendre sur la fiche du Store.

## Textes à coller dans la soumission (en anglais)

### Restricted capabilities notes (« Notes sur les fonctionnalités restreintes »)

> **runFullTrust** — MAUS is a WPF desktop application (.NET 10) that runs as a full-trust packaged desktop app.
>
> **allowElevation** — Since version 0.8.1, MAUS opens without administrator rights and without any UAC prompt. In this limited mode, the read-only audit stays available without rights (with a partial score), and the options that need administrator rights are greyed out (applying or undoing a fix, the history of fixes, Windows repair with DISM/SFC, graphics driver actions and driver backups, restore points (list and creation), the protected choices (for example marking a finding as wanted or choosing the audited modules), memory module details (Workshop > My PC > Memory, shown in technician mode since 0.8.8), driver latency measurement, the frame counter, the optional weekly audit task; reading sensors through the optional PawnIO driver also needs the rights, installing it from MAUS does not), except the few made to ask for them when clicked, listed next. Only when the user clicks "All features" (the banner at the top of the window or, in technician mode, the window shown at opening), "Repair" or "Optimize" on the simple home screen (since 0.8.8), "Enable advanced sensors", or "Put back in place" on the notice of the home page (shown only for a weekly task left by an earlier version, after MAUS's own question) does MAUS start a separate "engine" process: the same MAUS.exe with the `--engine` argument, through ShellExecute "runas", which shows the standard UAC prompt (if the engine has stopped while one of its actions was open, that action starts it again, with the same prompt: §7 of the report). If the user declines, only that action is cancelled and MAUS stays usable without rights. Only the engine runs elevated, together with the programs it starts itself, all fixed in code (Windows tools such as DISM and SFC, and MAUS's own benchmark when it is started while the engine runs; §6 of the report): the engine accepts a closed list of operations from the window that started it, over a private named pipe restricted to the current user (closed to the network; Windows checks the process on each side; since 0.8.4 every request is signed with a per-launch secret key and can be used only once; since 0.8.4 the engine itself shows its own confirmation, which a non-elevated program cannot answer, before the most sensitive actions: terminating a process, graphics driver actions, marking a finding as wanted and, since 0.8.6, unticking an audit module, choosing to be told nothing after the weekly audit, undoing a fix when that would put a value back in a setting that starts a program or carries a security policy, and a fix that stops a security program from starting with Windows; §8 of the report), and it exits when the window closes, when the user clicks "Close administrator rights" or after 15 minutes without a request (the options are then greyed out again). Elevation is needed because MAUS audits and repairs Windows: the audit reads data that is only available to administrators (component store health through `dism.exe /CheckHealth`, system event logs, some WMI classes, hardware sensors), and the fixes, which are only applied after the user confirms them (a Yes/No dialog on the Fixes page; on the simple home screen, a checked list where each fix can be unticked), create a system restore point (recommended; the Fixes page lets the user untick it) and write machine-wide settings (HKLM, including Group Policy values: most are written on Pro, Enterprise and Education editions only, a few on every edition, such as the diagnostic data level and activity history; §3.1 of the report). The engine also creates the optional weekly read-only audit task, when the user chooses it.
>
> **New in this submission (0.8.8).** The version now in the Store is 0.8.7. The 31 engine operations, the commands and the registry allowlist are the same. The engine is stricter: only Administrators can create another instance of its pipe, its own confirmation checks that no window of another program covers it, and the .NET diagnostic channel is closed in an elevated process (marked "since 0.8.8" in the report); a "wanted" mark rewritten in another language and an engine running under another administrator's account are handled more strictly (marked "since 0.8.7.1"). In the interface: a simple home screen whose "Repair" and "Optimize" buttons can start the engine, with the usual UAC prompt, then show a checked list that is the interface's confirmation (§7, §8); the choice of mode at opening only in technician mode (§7); German and Brazilian Portuguese; an image of the PC that the user can save (§3.2). The complete design is in `docs/store-security-design.md`, which says what was checked against the 0.8.8 source: https://github.com/TERMINATORmdel101/MAUS/blob/main/docs/store-security-design.md. It gives, in this order: the exact allowlist of the 31 engine operations (§1); the commands, APIs, executables, arguments and targets of each (§2); the complete registry, file, folder, service, task, driver and configuration scope (§3); per-operation inputs, permitted values and validation (§4); pipe authentication, authorization, process verification and anti-replay (§5); why arbitrary commands, scripts, paths, arguments and executable launches are impossible (§6); elevation timing and engine termination per workflow (§7); pre-change confirmation and the declined-UAC behaviour (§8); restore-point failure, partial failure, cancellation, logging and undo (§9); the separation of read-only audit from privileged modification (§10).
>
> **unvirtualizedResources** (RegistryWriteVirtualization and FileSystemWriteVirtualization disabled) — many fixes are user settings stored under HKEY_CURRENT_USER (visual effects, privacy options, Game Bar, startup apps). With write virtualization, these changes would only go to a private copy and would not change Windows' actual settings, so the fixes would silently have no effect. Changes are logged with their original values and can be undone from the app.

### Notes for certification (« Notes pour la certification »)

> Please see the restricted capabilities notes above for runFullTrust, allowElevation and unvirtualizedResources.
>
> How to test:
>
> 1. Launch MAUS. It opens without administrator rights and shows no UAC prompt. A single MAUS window summarizes the warnings ("Read the full text of the warnings" shows all of them): tick the box, then click "Continue". MAUS follows the language of Windows; the language selector is at the top right of the simple home screen shown at opening (at the bottom of the left bar once "More tools" has shown that bar).
> 2. On the home page, click "Test my PC": the test runs without administrator rights and changes no setting. It then shows up to two cards, "To repair" and "To optimize", and what is left for the user to do.
> 3. Click "Repair" or "Optimize" (shown when there is something to fix, and never on a PC managed by an organization): Windows shows a UAC prompt for MAUS; accept it. This starts the MAUS engine (the same MAUS.exe, with administrator rights), MAUS runs the test again with these rights, then shows a checked list of the fixes. Nothing has been changed at this point: "Not now" closes the list. "Repair now" (or "Optimize now") asks Windows for a restore point first (if it fails, MAUS asks whether to continue), then applies the checked fixes. "Undo these repairs" puts the original values back, after a question.
> 4. If the UAC prompt is declined, nothing runs and the screen says so: MAUS stays open without administrator rights, and the button can be clicked again later.
> 5. "More tools" shows the left bar with all the other pages (Findings, Fixes, History, Workshop, Benchmark...) and a banner with the "All features" button, which also starts the engine after a UAC prompt. Without it, the options of these pages that need administrator rights are greyed out. The "Fixes" page lists the suggested changes; nothing is changed until the user confirms in a Yes/No dialog (default No); the restore point is pre-checked there and can be unticked. Applied fixes can be undone from the "History" page, unless a fix says otherwise beforehand or something else has changed a value since.
> 6. The engine stops by itself after 15 minutes without a request, when "Close administrator rights" is clicked, and when the MAUS window is closed; the next action that needs it shows the UAC prompt again.
>
> No account, no sign-in and no internet connection are needed. An audit started by the user asks Windows Update for pending updates and lists available software upgrades with winget (offline, both simply report that they could not check); the optional weekly audit uses no network; everything else that uses the network is started by the user (Windows repair, where DISM can download from Windows Update; software upgrades and the optional PawnIO driver through winget; links and web searches opened in the browser; the ping test). MAUS collects no data.
>
> The optional visual benchmark (Benchmark page) runs in full screen for about twelve minutes and can be stopped at any time with Esc.
>
> Security design of the elevated engine (answers to the ten points of the 10.6.3 review, for this version, 0.8.8): https://github.com/TERMINATORmdel101/MAUS/blob/main/docs/store-security-design.md
>
> Source code (GPL-3.0): https://github.com/TERMINATORmdel101/MAUS

### Nouveautés de la version (« Nouveautés de cette version », 0.8.8)

Le Store passe de la 0.8.7 à la 0.8.8 : les textes reprennent aussi ce que les 0.8.7.1 à 0.8.7.3 avaient apporté.

> **Français** — Nouvel accueil simple : un seul grand bouton, « Tester mon PC ». Le test ne change aucun réglage. MAUS dit ensuite en clair ce qui est à réparer, ce qu'on peut optimiser et ce qui reste à faire vous-même. Avant toute réparation, une liste montre chaque changement : vous décochez ce que vous ne voulez pas. MAUS essaie d'abord de créer un point de restauration et vous prévient s'il n'y arrive pas. Les corrections sont annulables, sauf mention contraire. « Plus d'outils » rouvre tout le reste.
>
> Deux langues de plus : allemand et portugais du Brésil (traductions nouvelles, faites avec Claude ; une erreur peut se signaler sur la page GitHub du projet).
>
> Aussi : Mon PC en dit plus sur la mémoire et la carte graphique ; une image de votre PC à partager, sans rien de privé ; vos propres notes dans le carnet de santé ; un bilan après montage ; des tests du processeur, de la mémoire vive et de la clé USB plus justes. Les outils de passionnés sont rangés dans le mode technicien. Du 24 décembre au 31 janvier, une carte de l'accueil dit merci pour les 3 mois de MAUS. Le moteur administrateur garde ses 31 opérations.
>
> **English** — New simple home page: one big button, "Test my PC". The test does not change any setting. MAUS then says in plain words what to repair, what can be optimized and what is left for you to do. Before any repair, a list shows every change: untick what you do not want. MAUS first tries to create a restore point and tells you if it cannot. Fixes can be undone, unless stated otherwise. "More tools" brings back everything else.
>
> Two more languages: German and Brazilian Portuguese (new translations, made with Claude; an error can be reported on the project's GitHub page).
>
> Also: My PC tells more about memory and the graphics card; an image of your PC to share, with nothing private; your own notes in the health log; an after-build review; fairer tests of the processor, the RAM and USB sticks. Enthusiast tools are now in technician mode. From December 24 to January 31, a Home card says thank you for 3 months of MAUS. The administrator engine keeps its 31 operations.
>
> **Español** — Nuevo inicio sencillo: un solo botón grande, «Probar mi PC». La prueba no cambia ningún ajuste. Después, MAUS dice con palabras claras qué hay que reparar, qué se puede optimizar y qué queda por hacer por su cuenta. Antes de cualquier reparación, una lista muestra cada cambio: desmarque lo que no quiera. MAUS intenta primero crear un punto de restauración y le avisa si no lo consigue. Las correcciones se pueden deshacer, salvo que se indique lo contrario. «Más herramientas» recupera todo lo demás.
>
> Dos idiomas más: alemán y portugués de Brasil (traducciones nuevas, hechas con Claude; puede señalar un error en la página GitHub del proyecto).
>
> Además: Mi PC dice más sobre la memoria y la tarjeta gráfica; una imagen de su PC para compartir, sin nada privado; sus propias notas en el registro de salud; un balance tras el montaje; pruebas más justas del procesador, de la memoria RAM y de las memorias USB. Las herramientas para entusiastas pasan al modo técnico. Del 24 de diciembre al 31 de enero, una tarjeta de Inicio da las gracias por los 3 meses de MAUS. El motor de administrador conserva sus 31 operaciones.
>
> **Deutsch** — Neue einfache Startseite: ein einziger großer Button, „PC testen“. Der Test ändert keine Einstellung. Danach sagt MAUS in klaren Worten, was zu reparieren ist, was sich optimieren lässt und was Sie selbst tun können. Vor jeder Reparatur zeigt eine Liste jede Änderung: Entfernen Sie das Häkchen bei allem, was Sie nicht möchten. MAUS versucht zuerst, einen Wiederherstellungspunkt zu erstellen, und sagt Ihnen, wenn das nicht gelingt. Korrekturen lassen sich rückgängig machen, sofern nicht anders angegeben. „Weitere Werkzeuge“ öffnet alles andere wieder.
>
> Zwei neue Sprachen: Deutsch und brasilianisches Portugiesisch (neue Übersetzungen, mit Claude erstellt; Fehler können Sie auf der GitHub-Seite des Projekts melden).
>
> Außerdem: „Mein PC“ zeigt mehr zum Arbeitsspeicher und zur Grafikkarte; ein Bild Ihres PCs zum Teilen, ohne private Daten; eigene Notizen im Gesundheitsprotokoll; ein Überblick nach dem Zusammenbau; genauere Tests für Prozessor, Arbeitsspeicher und USB-Sticks. Die Werkzeuge für Enthusiasten befinden sich jetzt im Technikermodus. Vom 24. Dezember bis 31. Januar sagt eine Karte auf der Startseite Danke für 3 Monate MAUS. Die Administrator-Engine behält ihre 31 Vorgänge.
>
> **Português (Brasil)** — Novo início simples: um único botão grande, “Testar meu PC”. O teste não altera nenhuma configuração. Depois, o MAUS diz com palavras claras o que precisa ser reparado, o que pode ser otimizado e o que fica para você fazer. Antes de qualquer reparo, uma lista mostra cada alteração: desmarque o que você não quiser. O MAUS tenta primeiro criar um ponto de restauração e avisa se não conseguir. As correções podem ser desfeitas, salvo indicação em contrário. “Mais ferramentas” traz de volta todo o resto.
>
> Dois idiomas a mais: alemão e português do Brasil (traduções novas, feitas com o Claude; você pode relatar erros na página do projeto no GitHub).
>
> Também: Meu PC mostra mais sobre a memória e a placa de vídeo; uma imagem do seu PC para compartilhar, sem nada privado; suas próprias notas na caderneta de saúde; uma revisão após a montagem; testes mais precisos do processador, da memória RAM e de pendrives. As ferramentas para entusiastas ficam agora no modo técnico. De 24 de dezembro a 31 de janeiro, um cartão no Início agradece pelos 3 meses do MAUS. O mecanismo de administrador mantém as suas 31 operações.

#### 0.8.7 (pour mémoire)

> **Français** — Accueil plus simple : une seule entrée vers les outils (« Que se passe-t-il ? ») et moins de boutons en double. « Internet rame » et « Le son craque » ouvrent le bon test. Catalogues revérifiés le 24/11/2026 : derniers pilotes NVIDIA, AMD et Intel, et Windows 11 26H2 avec ses dates de fin de maintenance. Le moteur administrateur et ses 31 opérations ne changent pas.
>
> **English** — Simpler home page: one way into the tools ("What's going on?") and fewer duplicate buttons. "The Internet is slow" and "Sound crackles" open the right test. Catalogs rechecked on 24 November 2026: latest NVIDIA, AMD and Intel drivers, and Windows 11 26H2 with its end-of-servicing dates. The administrator engine and its 31 operations are unchanged.
>
> **Español** — Inicio más sencillo: una sola entrada a las herramientas («¿Qué pasa?») y menos botones repetidos. «Internet va lento» y «El sonido cruje» abren la prueba correcta. Catálogos revisados el 24/11/2026: últimos controladores de NVIDIA, AMD e Intel, y Windows 11 26H2 con sus fechas de fin de mantenimiento. El motor de administrador y sus 31 operaciones no cambian.

#### 0.8.6 (pour mémoire)

> **Français** — Nouvelle page Suivi : ce que Windows a défait, ce qui a changé entre deux audits, carnet de santé, plantages des 30 derniers jours, avant et après une séance, dossier du PC à imprimer. L'audit marche aussi sans autorisation administrateur. Il dit si BitLocker chiffre le disque (MAUS ne lit jamais la clé), avec un encadré avant une mise à jour du BIOS, quelle mise à jour échoue, et si Microsoft retient une nouvelle version. « Mon PC a planté » distingue les causes notées par Windows, et le dernier vrai redémarrage est indiqué. Plus de sécurité : le moteur refuse toute clé de registre hors de sa liste, et l'audit de la semaine tourne sans droits ni réseau. Document de sécurité : https://github.com/TERMINATORmdel101/MAUS/blob/main/docs/store-security-design.md
>
> **English** — New Follow-up page: what Windows undid, what changed between two audits, health log, crashes of the last 30 days, before and after a session, a PC file to print. The audit also works without administrator permission. It says whether BitLocker encrypts the disk (MAUS never reads the key), with a box before a BIOS update, which update fails, and whether Microsoft is holding back a new version. "My PC crashed" separates the causes noted by Windows, and the last real restart is shown. More security: the engine refuses any registry key outside its list, and the weekly audit runs without rights or network. Security design: https://github.com/TERMINATORmdel101/MAUS/blob/main/docs/store-security-design.md
>
> **Español** — Nueva página Seguimiento: lo que Windows ha deshecho, lo que ha cambiado entre dos auditorías, registro de salud, bloqueos de los últimos 30 días, antes y después de una sesión, expediente del PC para imprimir. La auditoría también funciona sin autorización de administrador. Indica si BitLocker cifra el disco (MAUS nunca lee la clave), con un recuadro antes de una actualización de la BIOS, qué actualización falla y si Microsoft retiene una nueva versión. «Mi PC se ha bloqueado» distingue las causas anotadas por Windows, y se indica el último reinicio real. Más seguridad: el motor rechaza cualquier clave del registro fuera de su lista, y la auditoría semanal funciona sin derechos ni red. Documento de seguridad: https://github.com/TERMINATORmdel101/MAUS/blob/main/docs/store-security-design.md

Nouveautés des versions précédentes : `CHANGELOG.md`.

## Fiche du Store

- **Catégorie** : Utilitaires et outils (Utilities & tools).
- **Prix** : gratuit. **Marchés** : tous.
- **Politique de confidentialité** : https://github.com/TERMINATORmdel101/MAUS/blob/main/PRIVACY
- **Site web** : https://sites.google.com/view/maus-help/accueil
- **Contact d'assistance** : https://sites.google.com/view/maus-help/accueil
- **Captures** : `docs/captures` (nouvel accueil simple en premier : `accueil.png`, `accueil-test.png`, `accueil-constat.png`,
  `accueil-reparer.png`, `accueil-fait.png` ; puis Suivi, Atelier > Tests, Benchmark, encore en 0.8.6). La capture de la fenêtre de surveillance est en
  hauteur ; le Store demande des captures d'ordinateur d'au moins 1366 × 768 : la garder pour GitHub seulement.
- **Classification par âge** : questionnaire du Partner Center (aucun contenu sensible, pas d'achats, pas de discussion
  entre utilisateurs).

### Description (français)

> MAUS (Maintenance · Audit · Updates · Sécurité) vérifie votre PC Windows 11 sans rien modifier, puis vous propose des corrections que vous choisissez vous-même. Pour commencer, un seul bouton : « Tester mon PC ».
>
> Chaque constat est expliqué en français clair. Chaque correction dit ce qu'elle change, avec le gain attendu et les risques connus. Avant d'appliquer vos corrections, MAUS crée un point de restauration vérifié (option recommandée, que vous pouvez décocher dans la page Corrections ; s'il échoue, MAUS vous demande s'il faut continuer) et note les valeurs d'origine : un bouton « Annuler » les rétablit, sauf si autre chose a modifié une valeur entre-temps.
>
> La page Suivi garde sur votre PC de quoi voir ce qui change avec le temps : ce que Windows a défait de vos corrections, ce qui diffère entre deux audits, un carnet de santé (disques, batterie, démarrage), les plantages récents. L'audit marche aussi sans droits administrateur (score partiel).
>
> L'Atelier va plus loin : fiche complète du matériel, températures et fréquences en direct, tests de stabilité du processeur, de la mémoire vive et de la mémoire de la carte graphique, avec arrêt automatique en cas de surchauffe quand la température et sa limite sont lisibles (la température du processeur demande le pilote facultatif PawnIO). Un benchmark visuel mesure la carte graphique (DirectX 11 et 12, lancer de rayons) et le processeur.
>
> Aucune donnée collectée, aucune publicité. Gratuit et libre (GPL-3.0). En français, anglais, espagnol, allemand et portugais du Brésil.
>
> MAUS est conçu et codé avec Claude, une IA d'Anthropic, sous la direction de son auteur. Version alpha : sauvegardez vos données avant d'appliquer des corrections.

### Description (English)

> MAUS (Maintenance · Audit · Updates · Security) checks your Windows 11 PC without changing anything, then suggests fixes that you choose yourself. To start, a single button: "Test my PC".
>
> Every finding is explained in plain language. Each fix says what it changes, with its expected benefit and any known risk. Before applying your fixes, MAUS creates a verified restore point (a recommended option you can untick on the Fixes page; if it fails, MAUS asks whether to continue) and logs the original values: an "Undo" button restores them, unless something else has changed a value since.
>
> The Follow-up page keeps on your PC what you need to see what changes over time: what Windows undid among your fixes, what differs between two audits, a health log (disks, battery, startup), recent crashes. The audit also works without administrator rights (partial score).
>
> The Workshop goes further: full hardware details, live temperatures and clocks, stability tests for the processor, the RAM and the graphics card's memory, with automatic stop on overheating when the temperature and its limit can be read (the processor temperature needs the optional PawnIO driver). A visual benchmark measures the graphics card (DirectX 11 and 12, ray tracing) and the processor.
>
> No data collected, no ads. Free and open source (GPL-3.0). In English, French, Spanish, German and Brazilian Portuguese.
>
> MAUS is designed and coded with Claude, an AI by Anthropic, under the direction of its author. Alpha version: back up your data before applying fixes.

### Description (español)

> MAUS (Mantenimiento · Auditoría · Updates · Seguridad) revisa su PC con Windows 11 sin modificar nada y luego le propone correcciones que usted mismo elige. Para empezar, un solo botón: «Probar mi PC».
>
> Cada resultado se explica con claridad. Cada corrección indica qué cambia, con la ganancia esperada y los riesgos conocidos. Antes de aplicar sus correcciones, MAUS crea un punto de restauración verificado (opción recomendada que puede desmarcar en la página Correcciones; si falla, MAUS le pregunta si desea continuar) y anota los valores originales: un botón «Deshacer» los restablece, salvo si otra cosa ha cambiado un valor después.
>
> La página Seguimiento guarda en el PC lo necesario para ver qué cambia con el tiempo: lo que Windows ha deshecho de las correcciones, lo que difiere entre dos auditorías, un registro de salud (discos, batería, inicio) y los bloqueos recientes. La auditoría también funciona sin derechos de administrador (puntuación parcial).
>
> El Taller va más allá: ficha completa del hardware, temperaturas y frecuencias en directo, pruebas de estabilidad del procesador, de la memoria RAM y de la memoria de la tarjeta gráfica, con parada automática por sobrecalentamiento cuando la temperatura y su límite se pueden leer (la temperatura del procesador requiere el controlador opcional PawnIO). Un benchmark visual mide la tarjeta gráfica (DirectX 11 y 12, trazado de rayos) y el procesador.
>
> Sin recopilación de datos y sin publicidad. Gratuito y libre (GPL-3.0). En español, francés, inglés, alemán y portugués de Brasil.
>
> MAUS está diseñado y programado con Claude, una IA de Anthropic, bajo la dirección de su autor. Versión alfa: haga una copia de seguridad de sus datos antes de aplicar correcciones.

