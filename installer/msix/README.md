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
(0.8.7.2 → 0.8.702.0, 0.8.9 → 0.8.900.0, 0.9.1 → 0.9.100.0, 1.0.0 → 1.0.0.0) ; MAUS affiche toujours son propre numéro (« 0.8.7.2 »).
Les outils `makeappx` et `makepri` viennent du paquet NuGet officiel `Microsoft.Windows.SDK.BuildTools`
(`msix-tools.csproj`) ; ils ne sont pas livrés avec MAUS. Il faut aussi le SDK .NET 10 et Visual C++ (voir « Compiler » dans le `README.md` du dépôt) : sans Visual C++, la fabrication échoue.

Le script ne fabrique le paquet que si tout compile sans avertissement et si tous les tests passent, avec exactement les
bibliothèques des `packages.lock.json`. Il refuse d'écraser un paquet de la même version (`-Overwrite` pour passer outre).

**Fabriquer sur GitHub le paquet à soumettre au Store** : onglet Actions, « Paquet du Store » (lancé aussi à
chaque version publiée) : même script, à partir du code public, avec une attestation de provenance vérifiable par
`gh attestation verify MAUS-<version>.msix -R TERMINATORmdel101/MAUS`.

**Avant d'envoyer ce paquet au Store** : son `MAUS-<version>-programme.sha256` doit être identique à celui de l'installateur publié sur GitHub. S'il diffère, les deux ne viennent sans doute pas du même commit, et « Vérifier mon installation » donnerait aux personnes du Store une autre empreinte que celle de la page de la version. Lancé par la publication, le paquet est fait à partir de l'étiquette : la poser sur le commit de l'installateur, avec son identifiant complet (`gh release create <version> --target <commit>`).

Images de la fiche du Store (carré 1:1 de 2160 × 2160, affiche 2:3 de 1440 × 2160) : `make-listing-images.ps1 -Out publish\store-<version>`.

Différences avec l'installateur classique :
- le dossier de MAUS change à chaque mise à jour (le numéro de version en fait partie) : entre la mise à jour et la
  remise en place de la tâche (un clic, voir ci-dessous), l'audit de la semaine ne se fait plus, car la tâche cherche encore l'ancien dossier. À l'ouverture, MAUS le
  voit (`ScheduledAudit.IsOlderStoreFolder`) et le dit dans une carte de l'accueil, avec un bouton « Remettre en place ».
  Seul ce bouton recrée la tâche, après une question de MAUS ; la lecture faite à l'ouverture ne change rien, et Windows demande son autorisation à ce clic si le moteur est arrêté ;
- la désinstallation par Windows ne retire pas la tâche de l'audit de la semaine (l'installateur classique, lui, la retire) :
  la retirer avant (Paramètres de MAUS, onglet « Comportement », « Audit automatique chaque semaine » : « Désactivé » ; il faut avoir ouvert les droits administrateur) ; une tâche oubliée échoue sans rien faire ;
- le paquet n'exécute rien à la désinstallation : restent aussi `%ProgramData%\MAUS` (`journal`, `pilotes`, `logs`,
  `settings`, `tasks`, et `benchmark` si le benchmark a déjà été lancé par le moteur : ce dossier reste vide en temps normal), `%LOCALAPPDATA%\MAUS`, le dossier `\MAUS` du Planificateur et le pilote PawnIO s'il a été
  installé. La fiche du Store le dit à partir de la 0.8.9 : paragraphe « Avant de désinstaller MAUS » des descriptions ci-dessous.

## Textes à coller dans la soumission (en anglais)

Ces textes sont écrits pour la 1.0.0, envoyée quand le Store a la 0.9.1 (en ligne depuis le 26/12/2026) : vérifier d'abord, sur la fiche du Store, que c'est bien elle qui s'y trouve. Avant de coller : remplacer `COMMIT` par le commit soumis, ou par un commit suivant qui n'a corrigé que des documents, pour que le lien du document de sécurité ne bouge plus, et ouvrir ce lien.

### Restricted capabilities notes (« Notes sur les fonctionnalités restreintes »)

Le texte long d'`allowElevation` ci-dessous sert de référence : son champ, dans le Partner Center, coupe vers 500 caractères (constaté en octobre 2026). Si ce champ est redemandé (en général, il ne l'est pas pour une mise à jour sans nouvelle capacité), y coller ce résumé :

```text
UPDATE TO MAUS 1.0.0. Detailed report answering your ten points one by one: https://github.com/TERMINATORmdel101/MAUS/blob/COMMIT/docs/store-security-design.md Why: MAUS opens without admin rights. A separate engine (closed list of 31 operations) is elevated only after a user click and accepted UAC, to read admin-only data and run the fixes, repairs and driver actions the user confirms.
```

> **runFullTrust** — MAUS is a WPF desktop application (.NET 10) that runs as a full-trust packaged desktop app.
>
> **allowElevation** — Since version 0.8.1, MAUS opens without administrator rights and without any UAC prompt. In this limited mode, the read-only audit stays available without rights (with a partial score), and the options that need administrator rights are greyed out (applying or undoing a fix, the history of fixes, Windows repair with DISM/SFC, graphics driver actions and driver backups, restore points (list and creation), the protected choices (for example marking a finding as wanted or choosing the audited modules), memory module details (Workshop > My PC > Memory, shown in technician mode since 0.8.8), driver latency measurement, the frame counter, the optional weekly audit task; reading sensors through the optional PawnIO driver also needs the rights, installing it from MAUS does not), except the few made to ask for them when clicked, listed next. Only when the user clicks "All features" (the banner at the top of the window, a card of the Follow-up page or, in technician mode, the window shown at opening), "Repair" or "Optimize" on the simple home screen (since 0.8.8), "Check these points too" on the same screen (since 0.8.9; it only runs the audit again), "See my fixes" on the History page (since 0.8.9; it only reads the list of fixes), "Enable advanced sensors", "Repair Windows files" on the home page (since 1.0.0, after MAUS's own question; on the card shown after some blue screens and on the line that says the files of Windows are damaged and can be repaired), or "Put back in place" on the notice of the home page (shown only for a weekly task left by an earlier version, after MAUS's own question) does MAUS start a separate "engine" process: the same MAUS.exe with the `--engine` argument, through ShellExecute "runas", which shows the standard UAC prompt (if the engine has stopped while one of its actions was open, that action starts it again, with the same prompt: §7 of the report). If the user declines, only that action is cancelled and MAUS stays usable without rights. Only the engine runs elevated, together with the programs it starts itself, all fixed in code (Windows tools such as DISM and SFC, and MAUS's own benchmark when it is started while the engine runs; §6 of the report): the engine accepts a closed list of operations from the window that started it, over a private named pipe restricted to the current user (closed to the network; Windows checks the process on each side; since 0.8.4 every request is signed with a per-launch secret key and can be used only once; since 0.8.4 the engine itself shows its own confirmation, which a non-elevated program cannot answer, before the most sensitive actions: terminating a process, graphics driver actions, marking a finding as wanted ("It's intentional" in the English interface) and, since 0.8.6, unticking an audit module, choosing to be told nothing after the weekly audit, undoing a fix when that would put a value back in a setting that starts a program or carries a security policy, and a fix that stops a security program from starting with Windows; §8 of the report), and it exits when the window closes (a fix being written, an undo, a restore point or the removal and new detection of a graphics card already started gets up to 90 seconds to finish; the fixes not yet started when it sees the window has closed are not made), when the user clicks "Close administrator rights" or after 15 minutes without a request (the options are then greyed out again). Elevation is needed because MAUS audits and repairs Windows: the audit reads data that is only available to administrators (component store health through `dism.exe /CheckHealth`, the Windows startup performance log, some WMI classes, hardware sensors), and the fixes, which are only applied after the user confirms them (a Yes/No dialog on the Fixes page; on the simple home screen, a checked list where each fix can be unticked), create a system restore point (recommended; the Fixes page lets the user untick it) and write machine-wide settings (HKLM, including Group Policy values: most are written on Pro, Enterprise and Education editions only, a few on every edition, such as the diagnostic data level; §3.1 of the report). The engine also creates the optional weekly read-only audit task, when the user chooses it.
>
> **New in this submission (1.0.0).** The version now in the Store is 0.9.1. This is the first beta version: a clearer home page, a new button, "A specific problem?", that leads to the right tool, and a card on the home page about the last crash that Windows noted. The 31 engine operations, their commands and the capabilities are the same, and nothing was added to the registry allowlist. The interface gains one command, without administrator rights: `shutdown.exe /r /t 0` restarts the PC, on a click and after MAUS's own question (§2.3, §8). What changes around the engine: one more button can start it, "Repair Windows files", on that card (shown only when the stop code points to the files of Windows) and on the line of the home page that says these files are damaged and can be repaired, after MAUS's own question and the usual UAC prompt (§1, §7); the engine asks one question at a time and, after three "No" answers within 10 minutes, asks nothing more for 10 minutes, and what these questions protect stays refused (§8); `module` reads the hardware, the Windows version and the time again before it runs (§2.5); fixes that answer a matter of taste are no longer ticked in advance (§3.1, §8); the weekly audit can no longer be scheduled when MAUS was started from a removable drive (§7). The new readings are read-only and listed in §2.6, and MAUS writes two more small files in the user profile (§3.2). The complete design is in `docs/store-security-design.md`: https://github.com/TERMINATORmdel101/MAUS/blob/COMMIT/docs/store-security-design.md. It gives, in this order: the exact allowlist of the 31 engine operations (§1); the commands, APIs, executables, arguments and targets of each (§2); the complete registry, file, folder, service, task, driver and configuration scope (§3); per-operation inputs, permitted values and validation (§4); pipe authentication, authorization, process verification and anti-replay (§5); why arbitrary commands, scripts, paths, arguments and executable launches are impossible (§6); elevation timing and engine termination per workflow (§7); pre-change confirmation and the declined-UAC behaviour (§8); restore-point failure, partial failure, cancellation, logging and undo (§9); the separation of read-only audit from privileged modification (§10).
>
> **unvirtualizedResources** (RegistryWriteVirtualization and FileSystemWriteVirtualization disabled) — many fixes are user settings stored under HKEY_CURRENT_USER (visual effects, privacy options, Game Bar, startup apps). With write virtualization, these changes would only go to a private copy and would not change Windows' actual settings, so the fixes would silently have no effect. Changes are logged with their original values and can be undone from the app.

### Notes for certification (« Notes pour la certification »)

Microsoft demande des notes courtes. **Texte court à coller** (1930 caractères). D'après l'aide de Microsoft lue le 22/12/2026, cette case est maintenant sur la page du produit (« additional testing info »), et non plus dans les options de la soumission :

```text
DETAILED REPORT for allowElevation (public, no sign-in): https://github.com/TERMINATORmdel101/MAUS/blob/COMMIT/docs/store-security-design.md
Source code (GPL-3.0): https://github.com/TERMINATORmdel101/MAUS

UPDATE from 0.9.1 to 1.0.0 (package 1.0.0.0), the first beta version: a clearer home page, a new button "A specific problem?", a card about the last crash, and new read-only readings (section 2.6). Same 31 engine operations, same engine commands, nothing added to the registry allowlist. The interface gains one command, without admin rights: shutdown.exe /r /t 0 restarts the PC, after a question. One more button can start the engine: "Repair Windows files", on the home page card shown after some blue screens and on the line that says these files are damaged (MAUS's question, then UAC).

Optional third-party driver: MAUS does not include or require any driver. In the Workshop, the user can choose to install PawnIO, an open-source signed sensor driver, through winget, in a visible console; the same screen removes it. All main features work without it. See section 2.2 of the report.

How to test: 1. Launch: no UAC. Tick the box under the warnings, then "Continue". 2. "Test my PC": read-only, no admin rights. 3. "Repair" or "Optimize" (shown if there is something to fix): accept UAC; MAUS tests again, then shows a checked list. "Not now" changes nothing. "Repair now" first asks Windows for a restore point (if it fails, MAUS asks), then applies. "Undo these repairs" puts the values back. 4. UAC declined: nothing runs, the screen says so. 5. "More tools" opens the other pages and the "All features" button (UAC). "Fixes" asks Yes/No, default No. "History" undoes; its "See my fixes" button asks UAC, then only shows the list. Domain or MDM PCs: no fixes. 6. The engine stops after 15 minutes without a request, on "Close administrator rights" or when the window closes. No account needed. No data collected.
```

Texte de référence, plus complet (environ 4 700 caractères) :

> Please see the restricted capabilities notes above for runFullTrust, allowElevation and unvirtualizedResources.
>
> How to test:
>
> 1. Launch MAUS. It opens without administrator rights and shows no UAC prompt. A single MAUS window summarizes the warnings ("Read the full text of the warnings" shows all of them): tick the box, then click "Continue". MAUS follows the language of Windows; the language selector is at the top right of the simple home screen shown at opening (at the bottom of the left bar once "More tools" has shown that bar).
> 2. On the home page, click "Test my PC": the test runs without administrator rights and changes no setting. It then shows up to two cards, "To repair" and "To optimize", and what is left for the user to do. If there is nothing to repair or optimize but some points need these rights to be read, "Check these points too" asks for them (UAC) and only runs the test again.
> 3. Click "Repair" or "Optimize" (shown when there is something to fix, and never on a PC managed by an organization): Windows shows a UAC prompt for MAUS; accept it. This starts the MAUS engine (the same MAUS.exe, with administrator rights), MAUS runs the test again with these rights, then shows a checked list of the fixes. Nothing has been changed at this point: "Not now" closes the list, and the button of the card then gives the number of fixes ("Make 3 repairs", for example). "Repair now" (or "Optimize now") asks Windows for a restore point first (if it fails, MAUS asks whether to continue), then applies the checked fixes. "See what is left" goes back to the updated results without another test. "Undo these repairs" ("Undo this repair" when there is only one) puts the original values back, after a question.
> 4. If the UAC prompt is declined, nothing runs and the screen says so: MAUS stays open without administrator rights, and the button can be clicked again later.
> 5. "More tools" shows the left bar with all the other pages (Findings, Fixes, History, Workshop, Benchmark...) and a banner with the "All features" button, which also starts the engine after a UAC prompt. Without it, the options of these pages that need administrator rights are greyed out. The "Fixes" page lists the suggested changes; nothing is changed until the user confirms in a Yes/No dialog (default No); the restore point is pre-checked there and can be unticked. Applied fixes can be undone from the "History" page (without administrator rights, its "See my fixes" button shows the UAC prompt, then the list), unless a fix says otherwise beforehand or something else has changed a value since.
> 6. When Windows has noted a recent blue screen or sudden stop (in the last 7 days at the very first opening, in the last 30 days afterwards), the home page shows a card about it; "Got it" removes it. When the stop code points to the files of Windows, the button of this card, "Repair Windows files", asks a question, shows the UAC prompt, then runs DISM and SFC.
> 7. The engine stops by itself after 15 minutes without a request, when "Close administrator rights" is clicked, and when the MAUS window is closed; the next action that needs it shows the UAC prompt again.
>
> No account, no sign-in and no internet connection are needed. An audit started by the user asks Windows Update for pending updates and lists available software upgrades with winget (offline, both simply report that they could not check); the optional weekly audit uses no network; everything else that uses the network is started by the user (Windows repair, where DISM can download from Windows Update; software upgrades and the optional PawnIO driver through winget; links and web searches opened in the browser; the "Leave a review on the Store" button of the "About MAUS" window, which opens the Microsoft Store app; the ping test; the Wi-Fi walk, which only pings the router). MAUS collects no data.
>
> Optional third-party driver: MAUS does not include or require any driver. In the Workshop, the user can choose to install PawnIO, an open-source signed sensor driver, through winget, in a visible console; the same screen removes it. All main features work without it. See section 2.2 of the report.
>
> The optional visual benchmark (Benchmark page) runs in full screen for about twelve minutes and can be stopped at any time with Esc. On the same page, "Watch the new scenes" (since 0.9.0) shows three scenes in full screen for about five minutes, without a score; Esc stops it too.
>
> Security design of the elevated engine (answers to the ten points of the 10.6.3 review, for this version, 1.0.0): https://github.com/TERMINATORmdel101/MAUS/blob/COMMIT/docs/store-security-design.md
>
> Source code (GPL-3.0): https://github.com/TERMINATORmdel101/MAUS

### Nouveautés de la version (« Nouveautés de cette version », 1.0.0)

Le Store passe de la 0.9.1 à la 1.0.0. 1 500 caractères au plus par langue, sans le nom de la langue.

> **Français** — La première version bêta de MAUS : le programme est écrit et relu, mais il a été essayé en vrai sur très peu de PC. Sauvegardez vos données avant de corriger quoi que ce soit.
>
> Accueil : il dit combien de points sont à voir, combien MAUS peut en réparer et ce que chaque réparation apporte. Les affaires de goût, comme les animations de Windows, ne comptent plus comme des défauts : votre score peut monter sans que votre PC ait changé.
>
> « Un souci précis ? » : ce nouveau bouton part de ce que vous constatez (PC lent ou qui chauffe, plantage, mise à jour qui ne s'installe pas, disque plein…) et ouvre le bon outil. Après un écran bleu ou un arrêt brutal, MAUS vous le dit quand vous le rouvrez, avec la première chose à faire.
>
> « C'est fait, vérifiez » : quand vous avez réglé un point vous-même, MAUS le relit et vous répond.
>
> « Redémarrer le PC » : ce bouton apparaît quand un redémarrage est nécessaire. MAUS vous pose d'abord la question.
>
> Des réponses plus exactes : quand Windows ne répond pas à une question, MAUS dit « Indéterminé », et n'annonce plus que tout a été vérifié.
>
> Rapport : il garde les corrections du jour, même après un redémarrage.
>
> Les corrections sont annulables, sauf mention contraire. Le moteur administrateur garde ses 31 opérations.
>
> **English** — The first beta version of MAUS: the program is written and reviewed, but it has been tried for real on very few PCs. Back up your data before fixing anything.
>
> Home page: it says how many points there are to look at, how many of them MAUS can repair and what each repair brings. Matters of taste, such as the animations of Windows, no longer count as defects: your score may go up although your PC has not changed.
>
> "A specific problem?": this new button starts from what you notice (a slow or hot PC, a crash, an update that won't install, no disk space left…) and opens the right tool. After a blue screen or an abrupt shutdown, MAUS tells you about it the next time you open it, and says what to do first.
>
> "Done, check it": when you have dealt with a point yourself, MAUS reads it again and answers.
>
> "Restart the PC": this button appears when a restart is needed. MAUS asks you first.
>
> More accurate answers: when Windows does not answer a question, MAUS says "Undetermined", and no longer says that everything has been checked.
>
> Report: it keeps the fixes made that day, even after a restart.
>
> Fixes can be undone, unless stated otherwise. The administrator engine keeps its 31 operations.
>
> **Español** — La primera versión beta de MAUS: el programa está escrito y revisado, pero se ha probado de verdad en muy pocos PC. Haga una copia de seguridad de sus datos antes de corregir nada.
>
> Página Inicio: dice cuántos puntos hay que revisar, cuántos puede reparar MAUS y qué aporta cada reparación. Las cuestiones de gusto, como las animaciones de Windows, ya no cuentan como defectos: su puntuación puede subir sin que su PC haya cambiado.
>
> «¿Un problema concreto?»: este nuevo botón parte de lo que usted nota (un PC lento o que se calienta, un bloqueo, una actualización que no se instala, falta de espacio en el disco…) y abre la herramienta adecuada. Después de una pantalla azul o de un apagado brusco, MAUS le avisa cuando vuelve a abrirlo y le dice qué hacer primero.
>
> «Hecho, compruébelo»: cuando usted mismo ha resuelto un punto, MAUS lo vuelve a leer y le responde.
>
> «Reiniciar el PC»: este botón aparece cuando hace falta reiniciar. MAUS le pregunta antes.
>
> Respuestas más exactas: cuando Windows no responde a una pregunta, MAUS dice «Indeterminado» y ya no anuncia que todo se ha comprobado.
>
> Informe: conserva las correcciones del día, incluso después de reiniciar.
>
> Las correcciones se pueden deshacer, salvo que se indique lo contrario. El motor de administrador conserva sus 31 operaciones.
>
> **Deutsch** — Die erste Beta-Version von MAUS: Das Programm ist geschrieben und durchgesehen, wurde aber erst auf sehr wenigen PCs wirklich ausprobiert. Sichern Sie Ihre Daten, bevor Sie etwas korrigieren.
>
> Startseite: Sie sagt, wie viele Punkte anzusehen sind, wie viele davon MAUS reparieren kann und was jede Reparatur bringt. Geschmackssachen wie die Animationen von Windows zählen nicht mehr als Mängel: Ihre Punktzahl kann steigen, ohne dass sich Ihr PC verändert hat.
>
> „Ein bestimmtes Problem?“: Diese neue Schaltfläche geht von dem aus, was Sie bemerken (ein langsamer oder heißer PC, ein Absturz, ein Update, das sich nicht installieren lässt, kein Speicherplatz mehr…), und öffnet das richtige Werkzeug. Nach einem Bluescreen oder einer plötzlichen Abschaltung weist MAUS Sie beim nächsten Öffnen darauf hin und sagt Ihnen, was zuerst zu tun ist.
>
> „Erledigt, bitte prüfen“: Wenn Sie einen Punkt selbst erledigt haben, liest MAUS ihn erneut und antwortet Ihnen.
>
> „PC neu starten“: Diese Schaltfläche erscheint, wenn ein Neustart nötig ist. MAUS fragt Sie vorher.
>
> Genauere Antworten: Wenn Windows auf eine Frage nicht antwortet, sagt MAUS „Unbestimmt“ und meldet nicht mehr, dass alles geprüft wurde.
>
> Bericht: Er behält die Korrekturen des Tages, auch nach einem Neustart.
>
> Korrekturen lassen sich rückgängig machen, sofern nicht anders angegeben. Die Administrator-Engine behält ihre 31 Vorgänge.
>
> **Português (Brasil)** — A primeira versão beta do MAUS: o programa está escrito e revisado, mas foi testado de verdade em pouquíssimos PCs. Faça backup dos seus dados antes de corrigir qualquer coisa.
>
> Página Início: ela diz quantos pontos há para ver, quantos deles o MAUS pode reparar e o que cada reparo traz. Questões de gosto, como as animações do Windows, não contam mais como defeitos: a sua pontuação pode subir sem que o seu PC tenha mudado.
>
> “Um problema específico?”: este novo botão parte do que você percebe (um PC lento ou que esquenta, um travamento, uma atualização que não é instalada, falta de espaço no disco…) e abre a ferramenta certa. Depois de uma tela azul ou de um desligamento abrupto, o MAUS avisa quando você o abre de novo e diz o que fazer primeiro.
>
> “Feito, verifique”: quando você mesmo resolveu um ponto, o MAUS o lê de novo e responde.
>
> “Reiniciar o PC”: este botão aparece quando é preciso reiniciar. O MAUS pergunta antes.
>
> Respostas mais exatas: quando o Windows não responde a uma pergunta, o MAUS diz “Indeterminado” e não anuncia mais que tudo foi verificado.
>
> Relatório: ele guarda as correções do dia, mesmo depois de reiniciar o PC.
>
> As correções podem ser desfeitas, salvo indicação em contrário. O mecanismo de administrador mantém as suas 31 operações.

Nouveautés des versions précédentes : `CHANGELOG.md`.

## Fiche du Store

- **Catégorie** : Utilitaires et outils (Utilities & tools).
- **Prix** : gratuit. **Marchés** : tous.
- **Politique de confidentialité** : https://github.com/TERMINATORmdel101/MAUS/blob/main/PRIVACY (l'adresse, pas une copie du texte : elle est dans la fiche depuis le 23/12/2026 et suit le dépôt, rien n'est à recoller)
- **Site web** : https://sites.google.com/view/maus-help/accueil
- **Contact d'assistance** : l'adresse e-mail de support, la même que sur le site d'aide
- **Captures** : huit par langue, en 1920 × 1080, dans la langue de la fiche. D'abord les cinq écrans de l'accueil simple (en français, dans `docs/captures` : `accueil.png`, `accueil-test.png`, `accueil-constat.png`,
  `accueil-reparer.png`, `accueil-fait.png`), puis Atelier > Tests et Benchmark, toujours dans la version soumise. Les sept ont été refaites le 22/12/2026 pour la 0.8.9, dans les cinq langues, avec des constats et un résultat d'exemple. Refaites le 27/12/2026 pour la 1.0.0 : l'accueil a changé (« 6 points à voir… », « Un souci précis ? », le gain de chaque ligne, « Ce que MAUS a changé »), Benchmark aussi (« Voir les nouvelles scènes », depuis la 0.9.0), et la barre de gauche porte le numéro de version. L'exemple « À optimiser » ne montre plus d'animations : ce sont maintenant des affaires de goût. La huitième (`nouvelles-scenes.jpg`, les trois nouvelles scènes), la même pour toutes les langues, ne change pas. À gauche de l'écran, une phrase courte suffit : Microsoft demande des captures sans message publicitaire. La capture de la fenêtre de surveillance est en
  hauteur ; le Store demande des captures d'ordinateur d'au moins 1366 × 768 : la garder pour GitHub seulement.
- **Légendes** : une par image et par langue (voir plus bas), à coller en dernier : changer l'ordre des images efface les légendes.
- **Classification par âge** : questionnaire du Partner Center (aucun contenu sensible, pas d'achats, pas de discussion
  entre utilisateurs).
- **Fonctionnalités du produit** : dix lignes par langue, déjà dans le Partner Center ; les relire à chaque soumission.
- **Description courte** et **mots de recherche** : textes ci-dessous. Ni prix ni mot « gratuit », ni nom d'un autre logiciel (règle 10.1.3 du Store). La case « mots de recherche » est dans le Partner Center (remplie le 23/12/2026) : sept au plus par langue.

### Description courte (moins de 270 signes)

> **Français** — Votre PC Windows 11 va bien ? MAUS le lit sans changer un réglage, dit en clair ce qu'il a trouvé, puis vous laisse choisir quoi corriger. Chaque correction est annulable, sauf mention contraire. Logiciel libre, sans compte, sans publicité, aucune donnée collectée.
>
> **English** — Is your Windows 11 PC OK? MAUS reads it without changing a setting, says in plain words what it found, then lets you choose what to fix. Fixes can be undone, unless stated otherwise. Open source, no account, no ads, no data collected.
>
> **Español** — ¿Su PC con Windows 11 está bien? MAUS lo lee sin cambiar ningún ajuste, dice con claridad qué ha encontrado y le deja elegir qué corregir. Las correcciones se pueden deshacer, salvo indicación contraria. Código abierto, sin cuenta, publicidad ni recogida de datos.
>
> **Deutsch** — Ist Ihr Windows-11-PC in Ordnung? MAUS liest ihn aus, ohne eine Einstellung zu ändern, sagt klar, was es gefunden hat, und lässt Sie wählen. Korrekturen lassen sich rückgängig machen, sofern nicht anders angegeben. Quelloffen, ohne Konto, Werbung und Datenerfassung.
>
> **Português (Brasil)** — Seu PC com Windows 11 está bem? O MAUS o lê sem mudar nenhuma configuração, diz com clareza o que encontrou e deixa você escolher o que corrigir. As correções podem ser desfeitas, salvo indicação em contrário. Código aberto, sem conta, anúncios ou coleta de dados.

### Mots de recherche (sept par langue)

- **Français** : tester pc · diagnostic pc · réparer windows · santé du pc · confidentialité · température processeur · benchmark
- **English** : pc test · check my pc · windows repair · privacy settings · cpu temperature · stability test · gpu benchmark
- **Español** : probar pc · diagnóstico pc · reparar windows · salud del pc · privacidad · temperatura procesador · benchmark
- **Deutsch** : pc testen · pc diagnose · windows reparieren · pc zustand · datenschutz · cpu temperatur · benchmark
- **Português (Brasil)** : testar pc · diagnóstico pc · reparar windows · saúde do pc · privacidade · temperatura processador · benchmark

### Légendes des captures (200 signes au plus, dans l'ordre des images)

**Français**

1. L'accueil de MAUS : un seul grand bouton, « Tester mon PC ».
2. Le test lit votre PC sans changer un réglage.
3. Le constat : ce qui est à réparer, ce qu'on peut optimiser et ce qui reste à faire vous-même. Constats d'exemple.
4. Avant toute réparation, une liste montre chaque changement : vous décochez ce que vous ne voulez pas.
5. À la fin, MAUS dit ce qui a été fait. Vous pouvez l'annuler, sauf mention contraire.
6. L'Atelier teste le processeur, la mémoire vive, la carte graphique, le disque, le réseau, l'écran et les périphériques.
7. Le benchmark mesure la carte graphique et le processeur, en plein écran. Résultat d'exemple.
8. Trois nouvelles scènes à regarder dans le benchmark, sans score : une ville sous la pluie, la Terre vue de l'orbite, une aube en montagne.

**English**

1. The MAUS home page: one big button, "Test my PC".
2. The test reads your PC without changing a setting.
3. The result: what to repair, what can be optimized and what is left for you to do. Example findings.
4. Before any repair, a list shows every change: untick what you do not want.
5. At the end, MAUS says what was done. You can undo it, unless stated otherwise.
6. The Workshop tests the processor, the RAM, the graphics card, the disk, the network, the screen and devices.
7. The benchmark measures the graphics card and the processor, in full screen. Example result.
8. Three new scenes to watch in the benchmark, without a score: a city in the rain, Earth from orbit, dawn in the mountains.

**Español**

1. La página Inicio de MAUS: un solo botón grande, «Probar mi PC».
2. La prueba lee su PC sin cambiar ningún ajuste.
3. El resultado: qué hay que reparar, qué se puede optimizar y qué queda por hacer por su cuenta. Hallazgos de ejemplo.
4. Antes de cualquier reparación, una lista muestra cada cambio: desmarque lo que no quiera.
5. Al final, MAUS dice lo que se ha hecho. Puede deshacerlo, salvo que se indique lo contrario.
6. El Taller prueba el procesador, la memoria RAM, la tarjeta gráfica, el disco, la red, la pantalla y los periféricos.
7. El benchmark mide la tarjeta gráfica y el procesador, a pantalla completa. Resultado de ejemplo.
8. Tres escenas nuevas para ver en el benchmark, sin puntuación: una ciudad bajo la lluvia, la Tierra vista desde la órbita, un amanecer en la montaña.

**Deutsch**

1. Die Startseite von MAUS: ein einziger großer Button, „PC testen“.
2. Der Test liest Ihren PC aus, ohne eine Einstellung zu ändern.
3. Das Ergebnis: was zu reparieren ist, was sich optimieren lässt und was Sie selbst tun können. Beispielbefunde.
4. Vor jeder Reparatur zeigt eine Liste jede Änderung: Entfernen Sie das Häkchen bei allem, was Sie nicht möchten.
5. Am Ende sagt MAUS, was getan wurde. Sie können es rückgängig machen, sofern nicht anders angegeben.
6. Die Werkstatt testet Prozessor, Arbeitsspeicher, Grafikkarte, Datenträger, Netzwerk, Bildschirm und Geräte.
7. Der Benchmark misst Grafikkarte und Prozessor im Vollbild. Beispielergebnis.
8. Drei neue Szenen zum Ansehen im Benchmark, ohne Punktzahl: eine Stadt im Regen, die Erde aus dem Orbit, eine Morgendämmerung in den Bergen.

**Português (Brasil)**

1. A página Início do MAUS: um único botão grande, “Testar meu PC”.
2. O teste lê o seu PC sem alterar nenhuma configuração.
3. O resultado: o que precisa ser reparado, o que pode ser otimizado e o que fica para você fazer. Constatações de exemplo.
4. Antes de qualquer reparo, uma lista mostra cada alteração: desmarque o que você não quiser.
5. No fim, o MAUS diz o que foi feito. Você pode desfazer, salvo indicação em contrário.
6. A Oficina testa o processador, a memória RAM, a placa de vídeo, o disco, a rede, a tela e os periféricos.
7. O benchmark mede a placa de vídeo e o processador, em tela cheia. Resultado de exemplo.
8. Três novas cenas para ver no benchmark, sem pontuação: uma cidade sob a chuva, a Terra vista da órbita, um amanhecer na montanha.

### Description (français)

> MAUS (Maintenance · Audit · Updates · Sécurité) vérifie votre PC Windows 11 sans rien modifier, puis vous propose des corrections que vous choisissez vous-même. Pour commencer, un seul bouton : « Tester mon PC ».
>
> Chaque constat est expliqué en français clair. Chaque correction dit ce qu'elle change, avec le gain attendu et les risques connus. Avant d'appliquer vos corrections, MAUS crée un point de restauration vérifié (option recommandée, que vous pouvez décocher dans la page Corrections ; s'il échoue, MAUS vous demande s'il faut continuer) et note les valeurs d'origine : dans l'Historique, « Annuler cette correction » les rétablit, sauf mention contraire ou si autre chose a modifié une valeur entre-temps.
>
> La page Suivi garde sur votre PC de quoi voir ce qui change avec le temps : ce que Windows a défait de vos corrections, ce qui diffère entre deux audits, un carnet de santé (disques, batterie, démarrage), les plantages récents. L'audit marche aussi sans droits administrateur (score partiel).
>
> L'Atelier va plus loin : fiche complète du matériel, températures et fréquences en direct, tests de stabilité du processeur, de la mémoire vive et de la mémoire de la carte graphique, avec arrêt automatique en cas de surchauffe quand la température et sa limite sont lisibles (la température du processeur demande le pilote facultatif PawnIO). Un benchmark visuel mesure la carte graphique (DirectX 11 et 12, lancer de rayons) et le processeur. Il montre aussi trois scènes à regarder, sans score : la Terre vue de l'orbite, une aube en montagne et une ville sous la pluie.
>
> Aucune donnée collectée, aucune publicité. Gratuit et libre (GPL-3.0). En français, anglais, espagnol, allemand et portugais du Brésil.
>
> MAUS s'ouvre sans droits administrateur. Windows vous demande votre accord seulement quand vous lancez une réparation ou un outil qui en a besoin : c'est la raison des autorisations affichées sur cette page.
>
> Avant de désinstaller MAUS, annulez vos corrections (« Plus d'outils » > Historique) si vous voulez retrouver vos réglages d'origine, et désactivez l'audit de la semaine si vous l'avez activé (Paramètres de MAUS, onglet « Comportement »). La désinstallation ne le fait pas à votre place ; elle laisse aussi les dossiers MAUS de %ProgramData% et de %LOCALAPPDATA%, et le pilote PawnIO si vous l'avez installé.
>
> MAUS est conçu et codé avec Claude, une IA d'Anthropic, sous la direction de son auteur, technicien de maintenance en informatique. Version bêta : sauvegardez vos données avant d'appliquer des corrections.

### Description (English)

> MAUS (Maintenance · Audit · Updates · Security) checks your Windows 11 PC without changing anything, then suggests fixes that you choose yourself. To start, a single button: "Test my PC".
>
> Every finding is explained in plain language. Each fix says what it changes, with its expected benefit and any known risk. Before applying your fixes, MAUS creates a verified restore point (a recommended option you can untick on the Fixes page; if it fails, MAUS asks whether to continue) and logs the original values: on the History page, "Undo this fix" restores them, unless stated otherwise or something else has changed a value since.
>
> The Follow-up page keeps on your PC what you need to see what changes over time: what Windows undid among your fixes, what differs between two audits, a health log (disks, battery, startup), recent crashes. The audit also works without administrator rights (partial score).
>
> The Workshop goes further: full hardware details, live temperatures and clocks, stability tests for the processor, the RAM and the graphics card's memory, with automatic stop on overheating when the temperature and its limit can be read (the processor temperature needs the optional PawnIO driver). A visual benchmark measures the graphics card (DirectX 11 and 12, ray tracing) and the processor. It also shows three scenes to watch, without a score: Earth from orbit, dawn in the mountains and a city in the rain.
>
> No data collected, no ads. Free and open source (GPL-3.0). In English, French, Spanish, German and Brazilian Portuguese.
>
> MAUS opens without administrator rights. Windows asks for your permission only when you start a repair or a tool that needs it: this is the reason for the permissions shown on this page.
>
> Before uninstalling MAUS, undo your fixes ("More tools" > History) if you want your original settings back, and turn off the weekly audit if you turned it on (MAUS Settings, "Behavior" tab). Uninstalling does not do it for you; it also leaves the MAUS folders in %ProgramData% and %LOCALAPPDATA%, and the PawnIO driver if you installed it.
>
> MAUS is designed and coded with Claude, an AI by Anthropic, under the direction of its author, an IT maintenance technician. Beta version: back up your data before applying fixes.

### Description (español)

> MAUS (Mantenimiento · Auditoría · Updates · Seguridad) revisa su PC con Windows 11 sin modificar nada y luego le propone correcciones que usted mismo elige. Para empezar, un solo botón: «Probar mi PC».
>
> Cada resultado se explica con claridad. Cada corrección indica qué cambia, con la ganancia esperada y los riesgos conocidos. Antes de aplicar sus correcciones, MAUS crea un punto de restauración verificado (opción recomendada que puede desmarcar en la página Correcciones; si falla, MAUS le pregunta si desea continuar) y anota los valores originales: en el Historial, «Deshacer esta corrección» los restablece, salvo que se indique lo contrario o que otra cosa haya cambiado un valor después.
>
> La página Seguimiento guarda en el PC lo necesario para ver qué cambia con el tiempo: lo que Windows ha deshecho de las correcciones, lo que difiere entre dos auditorías, un registro de salud (discos, batería, inicio) y los bloqueos recientes. La auditoría también funciona sin permisos de administrador (puntuación parcial).
>
> El Taller va más allá: ficha completa del hardware, temperaturas y frecuencias en directo, pruebas de estabilidad del procesador, de la memoria RAM y de la memoria de la tarjeta gráfica, con parada automática por sobrecalentamiento cuando la temperatura y su límite se pueden leer (la temperatura del procesador requiere el controlador opcional PawnIO). Un benchmark visual mide la tarjeta gráfica (DirectX 11 y 12, trazado de rayos) y el procesador. También muestra tres escenas para ver, sin puntuación: la Tierra vista desde la órbita, un amanecer en la montaña y una ciudad bajo la lluvia.
>
> Sin recopilación de datos y sin publicidad. Gratuito y libre (GPL-3.0). En español, francés, inglés, alemán y portugués de Brasil.
>
> MAUS se abre sin permisos de administrador. Windows le pide su autorización solo cuando inicia una reparación o una herramienta que la necesita: por eso aparecen los permisos indicados en esta página.
>
> Antes de desinstalar MAUS, deshaga sus correcciones («Más herramientas» > Historial) si quiere recuperar sus ajustes originales, y desactive la auditoría semanal si la activó (Configuración de MAUS, pestaña «Comportamiento»). La desinstalación no lo hace por usted; también deja las carpetas MAUS de %ProgramData% y %LOCALAPPDATA%, y el controlador PawnIO si lo instaló.
>
> MAUS está diseñado y programado con Claude, una IA de Anthropic, bajo la dirección de su autor, técnico de mantenimiento informático. Versión beta: haga una copia de seguridad de sus datos antes de aplicar correcciones.

### Description (Deutsch)

> MAUS (Maintenance · Audit · Updates · Sicherheit) prüft Ihren Windows-11-PC, ohne etwas zu verändern, und schlägt Ihnen dann Korrekturen vor, die Sie selbst auswählen. Zum Start genügt ein Button: „PC testen“.
>
> Jeder Befund wird in verständlicher Sprache erklärt. Jede Korrektur sagt, was sie ändert, mit dem erwarteten Nutzen und den bekannten Risiken. Bevor Ihre Korrekturen angewendet werden, erstellt MAUS einen geprüften Wiederherstellungspunkt (empfohlene Option, die Sie auf der Seite „Korrekturen“ abwählen können; schlägt er fehl, fragt MAUS, ob fortgefahren werden soll) und speichert die ursprünglichen Werte: Im Verlauf lassen sich die Korrekturen rückgängig machen und diese Werte wiederherstellen, sofern nicht anders angegeben ist oder etwas anderes einen Wert inzwischen geändert hat.
>
> Die Seite „Nachverfolgung“ speichert auf Ihrem PC, was Sie brauchen, um Veränderungen im Lauf der Zeit zu sehen: was Windows von Ihren Korrekturen rückgängig gemacht hat, was sich zwischen zwei Audits unterscheidet, ein Gesundheitsprotokoll (Datenträger, Akku, Systemstart) und die letzten Abstürze. Das Audit funktioniert auch ohne Administratorrechte (unvollständige Punktzahl).
>
> Die Werkstatt geht noch weiter: vollständiger Hardware-Steckbrief, Temperaturen und Taktraten live, Stabilitätstests für Prozessor, Arbeitsspeicher und Grafikspeicher, mit automatischem Abbruch bei Überhitzung, wenn die Temperatur und ihr Grenzwert gelesen werden können (die Prozessortemperatur erfordert den optionalen PawnIO-Treiber). Ein visueller Benchmark misst die Grafikkarte (DirectX 11 und 12, Raytracing) und den Prozessor. Er zeigt auch drei Szenen zum Ansehen, ohne Punktzahl: die Erde aus dem Orbit, eine Morgendämmerung in den Bergen und eine Stadt im Regen.
>
> Keine Datenerfassung, keine Werbung. Kostenlos und quelloffen (GPL-3.0). Auf Deutsch, Englisch, Französisch, Spanisch und brasilianischem Portugiesisch. Die deutsche Übersetzung ist neu und wurde mit Claude erstellt: Fehler können Sie auf der GitHub-Seite des Projekts melden.
>
> MAUS öffnet sich ohne Administratorrechte. Windows fragt Sie nur dann um Erlaubnis, wenn Sie eine Reparatur oder ein Werkzeug starten, das sie braucht: Das ist der Grund für die auf dieser Seite angezeigten Berechtigungen.
>
> Bevor Sie MAUS deinstallieren, machen Sie Ihre Korrekturen rückgängig („Weitere Werkzeuge“ > Verlauf), wenn Sie Ihre ursprünglichen Einstellungen zurückhaben möchten, und schalten Sie das wöchentliche Audit aus, falls Sie es eingeschaltet haben (Einstellungen von MAUS, Registerkarte „Verhalten“). Die Deinstallation erledigt das nicht für Sie; sie lässt auch die MAUS-Ordner in %ProgramData% und %LOCALAPPDATA% zurück sowie den Treiber PawnIO, falls Sie ihn installiert haben.
>
> MAUS wird mit Claude, einer KI von Anthropic, unter der Leitung seines Autors, eines IT-Wartungstechnikers, entworfen und programmiert. Beta-Version: Sichern Sie Ihre Daten, bevor Sie Korrekturen anwenden.

### Description (português do Brasil)

> O MAUS (Manutenção · Auditoria · Updates · Segurança) verifica o seu PC com Windows 11 sem alterar nada e depois sugere correções que você mesmo escolhe. Para começar, um único botão: “Testar meu PC”.
>
> Cada constatação é explicada em linguagem simples. Cada correção diz o que muda, com o ganho esperado e os riscos conhecidos. Antes de aplicar as suas correções, o MAUS cria um ponto de restauração verificado (opção recomendada, que você pode desmarcar na página Correções; se ele falhar, o MAUS pergunta se deve continuar) e anota os valores originais: no Histórico, você pode desfazer as correções e restaurar esses valores, salvo indicação em contrário ou se outra coisa tiver alterado um valor nesse meio-tempo.
>
> A página Acompanhamento guarda no seu PC o que você precisa para ver o que muda com o tempo: o que o Windows desfez das suas correções, o que difere entre duas auditorias, uma caderneta de saúde (discos, bateria, inicialização) e os travamentos recentes. A auditoria também funciona sem permissões de administrador (pontuação parcial).
>
> A Oficina vai mais longe: ficha completa do hardware, temperaturas e frequências ao vivo, testes de estabilidade do processador, da memória RAM e da memória de vídeo, com parada automática em caso de superaquecimento quando a temperatura e o seu limite podem ser lidos (a temperatura do processador exige o driver opcional PawnIO). Um benchmark visual mede a placa de vídeo (DirectX 11 e 12, ray tracing) e o processador. Ele também mostra três cenas para ver, sem pontuação: a Terra vista da órbita, um amanhecer na montanha e uma cidade sob a chuva.
>
> Nenhum dado coletado, nenhuma publicidade. Gratuito e de código aberto (GPL-3.0). Em português do Brasil, inglês, francês, espanhol e alemão. A tradução em português é nova e foi feita com o Claude: você pode relatar erros na página do projeto no GitHub.
>
> O MAUS abre sem permissões de administrador. O Windows pede a sua autorização somente quando você inicia um reparo ou uma ferramenta que precisa dela: esse é o motivo das permissões mostradas nesta página.
>
> Antes de desinstalar o MAUS, desfaça as suas correções (“Mais ferramentas” > Histórico) se quiser recuperar as suas configurações originais, e desative a auditoria semanal se você a ativou (Configurações do MAUS, guia “Comportamento”). A desinstalação não faz isso por você; ela também deixa as pastas do MAUS em %ProgramData% e %LOCALAPPDATA%, e o driver PawnIO, se você o instalou.
>
> O MAUS é projetado e programado com o Claude, uma IA da Anthropic, sob a direção do seu autor, técnico de manutenção em informática. Versão beta: faça backup dos seus dados antes de aplicar correções.

