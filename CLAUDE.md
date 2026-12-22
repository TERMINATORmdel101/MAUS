# CLAUDE.md — mémoire du projet MAUS

Ce fichier est la mémoire de Claude entre les sessions. Lis-le en entier avant de travailler. Garde-le court (moins de 20 Ko) et juste : à la fin d'une session importante, mets à jour « État » en quelques lignes ; le contenu des versions va dans `CHANGELOG.md`.

**À ne jamais ouvrir en entier** (chercher dedans, lire par morceaux) : `src/Maus.Core/Localization/i18n/*.json` (quatre fichiers de 800 Ko), `src/Maus.App/MainWindow.xaml` (290 Ko), `docs/store-security-design.md` et `CHANGELOG.md` (150 Ko chacun).

**Ce dépôt est public** : n'y écris ni faille, ni contenu privé, ni détail personnel. Les analyses privées restent hors dépôt : demande au porteur où elles sont avant toute session sur la sécurité ou l'architecture.

## Le porteur du projet

- Réponds **en français**, simplement, sans jargon inutile, en expliquant le « pourquoi ». Numérote les questions et les choix.
- Il veut garder la main : partout où c'est possible, **le choix revient à l'utilisateur final**, avec une valeur recommandée pré-cochée.
- MAUS est gratuit et libre : **ne propose aucun outil ni service payant**. Il **assume d'être fabriqué par une IA**.
- **Commite souvent**.
- C'est lui qui écrit à la communauté (forums, messages) ; textes pour Microsoft = oui. C'est lui qui soumet au Store : **ne jamais soumettre à sa place**. Publication GitHub et winget : seulement avec son accord.

## Le projet

**MAUS** (Maintenance · Audit · Updates · Sécurité) : utilitaire Windows 11 qui audite, répare, met à jour et optimise le PC en toute transparence.

Principes non négociables :
1. **Audit d'abord, action ensuite** : lecture seule, rapport vert / bleu / orange / rouge / gris, puis corrections choisies.
2. **Annulable, sauf mention contraire** (jamais « tout est annulable ») : journal des valeurs d'origine, bouton « Annuler », point de restauration vérifié (recommandé).
3. **Tout est expliqué** en français clair : ce que fait le réglage, le gain, le risque, le retour arrière.
4. **Rien de dangereux en automatique** : BIOS, XMP/EXPO, overclocking sont guidés (liens officiels, tutoriels), jamais exécutés.
5. **Aucune télémétrie** de l'outil. Donc pas de comparaison en ligne avec d'autres PC (le code de partage du benchmark se passe à la main).
6. **Honnêteté sur les gains** : gains réalistes (« quelques pour cent », « gain faible », « aucun gain de performance »), jamais +10 % ; ne jamais retirer une fonction importante de Windows ni une protection pour un gain de performance.
7. **Aucune donnée inventée** : chaque seuil, limite, décalage de registre ou affirmation technique vient d'une source publiée (citée dans le catalogue, le commentaire ou l'ancienne fiche). **Pas de source = pas de seuil ni d'alarme**, sauf un seuil de jugement annoncé « choisi par MAUS » (`ThresholdNotes`) ; une valeur non vérifiée s'affiche comme telle, jamais comme un fait. Registres mémoire (`intel-memory-controller.json`) : un champ n'entre qu'avec ses sources ; une seule = `"confidence": "single"` ; sources en désaccord = champ écarté.

Décisions prises :
- Windows 11 uniquement, à partir de 23H2 (build 22631). Windows 10 hors périmètre.
- Licence **GPL-3.0-only** + conditions additionnelles article 7(c) et 7(e) : le nom « MAUS » et son logo ne sont pas cédés (voir `TRADEMARKS.md`).
- Distribution : Microsoft Store (accepté le 10/11/2026, 0.8.5, avec `allowElevation` ; `9NXNPZX2LFQF`), GitHub, winget. Signature gratuite SignPath Foundation refusée le 03/10 : à redemander plus tard.
- **Choix laissés à l'utilisateur** : portable = question après le premier audit avec les droits administrateur ; Ryzen X3D à deux CCD = Utilisation normale + Game Bar recommandées ; pilotes par Windows Update jamais bloqués par défaut (blocage au choix, M09) ; anti-triche (Vanguard, FACEIT) = avertissement renforcé en M13, pas de blocage ; Copilot, Recall, OneDrive au choix ; profils en un clic + chaque réglage modifiable ligne par ligne.
- **MAUS ne propose jamais** : nettoyeur de registre, « libérer la RAM », supprimer le fichier d'échange, réglages TCP « gaming », résolution du minuteur, options `bcdedit` de débogage, couper les atténuations CPU, Defender, SmartScreen, UAC ou Windows Update, désinstaller Edge, WebView2 ou le Store, forcer le mode MSI, supprimer dans WinSxS, couper des services en masse, bloquer la télémétrie par `hosts`, images allégées, « driver updaters », overclocking automatique. M01 signale ce qu'il en trouve.
- **BitLocker** : MAUS ne le suspend ni ne le désactive jamais lui-même et n'en fait ni correction ni entrée de profil, mais il peut informer, sans décrire de faiblesse, que le désactiver est un choix de l'utilisateur, avec ce que cela retire et la procédure officielle de Microsoft (décision du porteur, 2/11/2026).
- Écartés : vérification de mise à jour dans MAUS (à cause du Store) ; arrêt du PC en cas d'attaque sur le moteur (une arme pour un programme malveillant).
- **Numéros de version** : corrections et améliorations (même nombreuses) = **dernier chiffre** (0.6.0 → 0.6.1), ou un quatrième pour une petite version entre deux (0.8.8 → 0.8.8.1) ; **seulement les modifications majeures** = chiffre du milieu (0.6.x → 0.7.0), et en cas de doute **demander au porteur** ; le premier chiffre reste **0** tant que MAUS est une alpha.
- Légal : une clause ne peut pas retirer ses droits à un consommateur (Code de la consommation, R212-1, 6°) ; marques de tiers en texte seul, sans logo.

## Architecture (C# / .NET 10, WPF)

Rôle de chaque dossier : `README.md`, « Organisation du code ». À savoir en plus :

| Dossier | Rôle |
|---|---|
| `src/Maus.Core/Platform` | Lecteurs **en lecture seule** (commandes par `ReadOnlyCommandRunner` et sa liste blanche) et ce qui agit (`ProcessHardening`, tâches planifiées, pilotes graphiques ; `VisibleConsole` et winget, sans droits) |
| `src/Maus.Core/Engine/Broker` | Moteur administrateur : `IMausEngine` (liste fermée d'opérations), canal nommé signé ; description complète : `docs/store-security-design.md` |
| `src/Maus.Core/Preferences` | Deux `preferences.json` : affichage (`LastSeenVersion`…) dans `%LOCALAPPDATA%\MAUS\settings` ; choix qui guident l'audit et les corrections dans `%ProgramData%\MAUS\settings`, protégé, lu et écrit par le moteur |
| `src/Maus.Core/Workshop` | Atelier, sans pilote noyau embarqué (PawnIO en option) |
| `src/Maus.App` | Interface WPF (thème Fluent + `Themes/Maus.xaml`, textes fixes dans `Ui.cs`), manifeste **`asInvoker`**, **aucun moteur au démarrage** : `EngineHost.cs` lance `MAUS.exe --engine` (`runas`) à la première action administrateur. Plantages : `%LOCALAPPDATA%\MAUS\logs`, ou `%ProgramData%\MAUS\logs` pour un processus élevé |
| `tests/` | xUnit avec faux (`Fakes.cs`, `TestContext.Create`) ; interface sur un vrai fil WPF (`TestBench.cs` : `UiThread.Run`, `FakeEngine`) |
| `assets/logo/` | `maus-logo.jpg` : logo du porteur (hors GPL, ne pas le redessiner). `tools/make-app-images.ps1` en tire les images |

Règles de code :
- **Detect et Plan = lecture seule absolue** : jamais de clé de registre ouverte en écriture, jamais de `Process.Start` hors `context.Commands`, jamais d'appel qui modifie un réglage. Tout accès système passe par `AuditContext` ou par une interface interne au module (P/Invoke, COM) avec un faux dans les tests.
- **Écrire** : uniquement par le `FixEngine`, via `FixContext`. Un module corrigeable implémente `IFixableModule.Plan` et décrit ses corrections en `SettingWrite` ; le moteur journalise la valeur d'origine, relit, défait la correction entière si une écriture échoue, et sait l'annuler. Nouveau type de réglage = nouveau `SettingKind` + `SettingsAccessor` + faux + sa règle dans `SettingAllowlist` (un type sans règle est refusé). Nouvelle valeur de registre : l'ajouter au §3.1 de `docs/store-security-design.md` et, si besoin, à `SettingAllowlist` (sinon l'écriture est refusée).
- Stratégies (`Policies`) : restaurer = **supprimer** la valeur, jamais écrire la valeur « activée » (sauf l'UAC, M01). Sur Windows Famille, leur effet n'est pas garanti : l'audit juge l'état effectif et le plan le dit. Pré-coché (`Recommended`) = sans danger connu pour Windows ; `Advanced` = jamais dans un profil hors de son domaine ; `Warning` = avertissement renforcé.
- Test de chaque module corrigeable : `RoundTrip.AssertAsync` (après Apply les constats sont conformes, après Revert un nouveau Detect est identique à l'état initial). Il applique tout le plan : une correction qui défait les autres se teste à part.
- `FixableMatchesPlanTests` garde l'empreinte des corrections de M01, M04, M05 et M12 ; son « interdit par ce lot » vise un lot terminé. Changement voulu : relire le plan affiché ligne par ligne, puis remplacer l'empreinte par son SHA-256.
- Données illisibles → `Finding.Unknown` / `Finding.AdminRequired`, **jamais** un faux Problem.
- Écart → `FindingStatusExtensions.ForDeviation(severity)` : Critical/High = rouge, Medium = orange, Low = bleu (optimisation).
- Textes utilisateur en français clair ; identifiants `Mxx.nom-en-kebab`.
- **Cinq langues (fr, en, es, de, pt-BR)** : tout texte affiché s'écrit en français dans `T("…")` (ou `T("… {0}", valeur)` pour un texte à trous, jamais d'interpolation `$"…"` affichée) ; la traduction se fait au moment où le texte est produit. Puis `dotnet run tools/i18n.cs -- missing en` (et `es`, `de`, `pt-BR`) liste ce qui manque ; ajouter les traductions dans `src/Maus.Core/Localization/i18n/*.json` (`merge <langue> fichier.json`, `prune <langue>`). Le test `TranslationCoverageTests` échoue tant qu'un texte manque, ou si les `{0}` diffèrent.
  - Un champ `static readonly` qui contient `T(…)` doit être une propriété calculée (`=>`), sinon il resterait dans la langue du premier accès.
  - Catalogues JSON : traduire au moment de l'usage (`T(rule.Title)`, `Optional(rule.Advice)`) et déclarer les champs dans `tools/i18n.cs` (`CatalogTexts`) **et** dans `TranslationCoverageTests.Catalogs`.
  - Ne **jamais** passer par `T` un texte qui sert à reconnaître une sortie de Windows (`bcdedit`, `netsh`… en français ou en anglais), et ne jamais faire dépendre une logique d'un texte affiché.
  - Dans une méthode générique `<T>`, écrire `Texts.T(…)` (le paramètre de type masque la fonction).
  - **Le texte français est la clé** de ses quatre traductions : le corriger les fait perdre (`prune` les retire sans le dire). Les relever avant, les remettre par `merge` si le sens n'a pas changé. Jamais `T(condition ? … : …)` : ni l'outil ni le test ne le voient.
  - **Texte « Constaté »** (`Finding.Current`) : le changer, ou sa traduction, fait sauter les marques « voulu » (comparaison mot pour mot, `AcknowledgementFor`). Faire reconnaître aussi l'ancien texte, avec un test.
- Interface WPF : toute liaison bidirectionnelle (`IsChecked`, `SelectedItem`, `Value`, colonnes de `DataGrid`…) vers une propriété sans `set` doit porter `Mode=OneWay`, sinon la fenêtre plante au chargement ; `StaticResource` seulement pour des clés définies dans nos dictionnaires, `DynamicResource` pour les pinceaux Fluent. `XamlConsistencyTests` vérifie cela, mais accepte une clé définie dans une autre fenêtre.
- Style : espaces de noms `file-scoped`, accolades toujours, **0 avertissement** (analyseurs `latest-recommended`).
- **Sécurité** : lancement de programme, `UseShellExecute = true`, `cmd.exe`, mémoire réservée à la main, copie de mémoire brute, code `unsafe` et `string.Format` ne sont permis que dans les fichiers listés par `SecurityGuardTests` (relu avant tout ajout) ; tout programme lancé a System32 pour dossier de travail. Pages des Paramètres : `SettingsPages.IsValid`. Processus élevé : jamais winget, rien lu ni écrit dans le profil (benchmark : `BenchmarkOutput`).
- Nouveau module : classe `public sealed` avec constructeur sans paramètre (découverte automatique), `Order = N*10`.
- Changement de scène ou de référence du benchmark : augmenter `BenchmarkScoring.CurrentEdition`.

## Commandes

```bash
# contrôle avant commit, comme tests.yml :
dotnet build Maus.slnx -c Release -warnaserror --disable-build-servers
dotnet test Maus.slnx -c Release --no-build
# « maus » (options : --help) :
dotnet run --project src/Maus.Cli -- --module M06
dotnet publish src/Maus.App -c Release -o publish/MAUS   # copie d'essai, sans le lanceur natif
```

- Dépôt : https://github.com/TERMINATORmdel101/MAUS. `main` = publication (un envoi sur les chemins `paths` de `.github/workflows/build-installer.yml` lance le workflow « Installateur », après tous les tests) ; travail sur une branche à part, fusionnée dans `main` à la publication. Le porteur modifie parfois `main` sur GitHub : `git fetch` d'abord.
- Identité Git des commits : `TERMINATORmdel101 <213405999+TERMINATORmdel101@users.noreply.github.com>`. Jamais d'adresse personnelle : GitHub refuse le push.
- Sur le PC Windows : PowerShell 5.1 (pas de `&&`) ; chemins de plus de 260 caractères = erreurs.
- **Ne jamais lancer MAUS élevé ni une commande qui modifie le PC du porteur sans son accord explicite** ; ne jamais fermer un MAUS qu'il a ouvert. Corrections, PawnIO, tâche planifiée et actions sur les pilotes se testent d'abord dans **Windows Sandbox**. En lecture seule, sans accord particulier : `dotnet build`, `dotnet test`, `maus` (audit), `maus --plan`, `maus --summary`.
- Tester l'interface : copie d'essai (`dotnet publish` ci-dessus), puis vérifier `%LOCALAPPDATA%\MAUS\logs` et le journal « .NET Runtime ». Lancée en administrateur, une copie garde son moteur dans le même processus : pour l'essayer sans droits, passer par `explorer.exe`. Une copie d'essai écrit dans les vraies préférences (`LastSeenVersion`…) : les sauver et les remettre.
- **Contrôle avant commit** : tout doit passer, sans avertissement. Jamais de `new App()` dans un test.
- Benchmark : préférer `maus --benchmark --capture DOSSIER --scene ID --times 5,30` (hors écran) aux passes en plein écran.
- **Bibliothèque NuGet** (verrouillée) : version dans le `.csproj`, `dotnet restore Maus.slnx --force-evaluate` (`installer/msix/msix-tools.csproj` à part), version dans `THIRD-PARTY-NOTICES.md`, contrôle, puis commiter avec les `packages.lock.json`. Dependabot n'en propose pas encore (voir `.github/dependabot.yml`).
- **Bibliothèque NuGet** : version dans le `.csproj`, `dotnet restore Maus.slnx --force-evaluate` (`installer/msix/msix-tools.csproj` à part), version dans `THIRD-PARTY-NOTICES.md`, contrôle, puis commiter aussi les `packages.lock.json`.

### Dans le cloud (Linux)

SDK : `apt-get install -y dotnet-sdk-10.0`. WPF et API Windows n'y fonctionnent pas (les tests qui les appellent y échouent) ; `EnableWindowsTargeting` permet la **compilation**. Écrire le code et les tests avec les faux, puis valider sur le PC Windows.

**Sous Linux**, la compilation réécrit `src/Maus.App/packages.lock.json` : **ne jamais commiter ce changement** (`git checkout --` sur ce fichier).

## Publier une version

Seulement avec l'accord du porteur.

1. Numéro : `Directory.Build.props`, `AppVersionTests` (seul oubli signalé par un test), `CHANGELOG.md`, `README.md` (trois endroits), « Quoi de neuf » (`Views/VersionNotes.cs` : sans entrée, pas de carte), textes du Store (`installer/msix/README.md`), images de `docs/captures` si un écran montré a changé. Relire aussi le site d'aide.
2. Fusion dans `main`. Attendre que le workflow « Installateur » réussisse (à la main si l'envoi ne touche aucun des chemins qui le lancent, voir « Commandes »). Si un test échoue, lire son message dans l'onglet Actions et chercher la cause, sans relancer en boucle.
3. `gh pr edit` échoue, passer par `gh api`. `gh release create` demande une confirmation du porteur dans la conversation.
4. Télécharger l'installateur du workflow (`gh run download`), vérifier SHA-256 et provenance (`gh attestation verify … -R TERMINATORmdel101/MAUS`), notes en anglais (mention « non signé » exigée), `gh release create X.Y.Z` avec les trois fichiers (`MAUS-X.Y.Z-installation.exe`, son `.sha256`, et `MAUS-X.Y.Z-programme.sha256`, que « Vérifier mon installation » demande de comparer), version « Latest », sans `--prerelease`, puis retélécharger depuis la page publique et comparer le SHA-256.
5. winget, dans le clone `.worktrees\_winget` : `git fetch --depth 1 upstream master`, branche partie de `upstream/master`, recopier les fiches de la dernière version en ligne (`manifests/t/TERMINATORmdel101/MAUS/<version>/`), changer version, date, adresses et SHA-256, `winget validate --manifest`, commit « New version: TERMINATORmdel101.MAUS version X.Y.Z », envoi sur le fork, `gh pr create -R microsoft/winget-pkgs`.
6. Store : voir `installer/msix/README.md` ; garder `docs/store-security-design.md` exact pour la version soumise, et ne pas le déplacer (le Store le cite à ce chemin).
7. **Entretien** : .NET et les catalogues sont livrés dans MAUS, seule une nouvelle version les met à jour. Chaque mois, suivre le ticket ouvert par GitHub (pilotes, Windows, .NET) ; publier vite si un correctif de .NET touche une partie utilisée par MAUS. Toujours fabriquer sur GitHub, qui prend le dernier .NET 10.

## État (21/12/2026)

- **Publiée** : 0.8.8.1 (21/12/2026), sur GitHub seulement ; winget et le Store en sont à la 0.8.8 et attendent la version suivante (ne pas leur envoyer la 0.8.8.1). Les précédentes : `CHANGELOG.md`.
- **Branches locales, jamais envoyées** : `accueil-apres-0.8.8` (prochaine version : partir d'elle, pas de `main`) ; `bench2/*` (Benchmark 2.0, prévu pour la 0.9.0, pas prêt).
- Catalogue `m09-gpu-drivers.json` : **à revérifier chaque mois** (`checkedOn` ; passé 45 jours, MAUS ne dit plus « à jour »), avec les versions et les dates de `GpuDriverModuleTests` qui en dépendent. Le ticket du mois ne s'ouvre que si le précédent est fermé. Après 60 jours sans activité, GitHub coupe ce rappel et CodeQL ; les réactiver dans l'onglet Actions (« Enable workflow »).

À valider (en plus de `README.md`, « Pas encore essayé en vrai ») :
- Windows Sandbox : corrections réelles (`--apply-recommended`, point de restauration, journal, `--revert`).
- Autre matériel : fiche mémoire sur AMD (à comparer avec ZenTimings) et en DDR5 ; autres familles Intel (à comparer avec CPU-Z, puis `verifiedOnHardware` à `true`) ; Wi-Fi, Recall.
- À l'écran : score après un audit, retour au gris après 15 minutes, « Ouvrir MAUS » après l'audit de la semaine.

Non terminé :
- **Écrans bleus, nommer le pilote probablement en cause** : lire `C:\Windows\Minidump` avec dbgeng, en lecture seule. Point dur : les symboles de Microsoft (réseau). Dire « probable », jamais une certitude.
- **Vraies tensions VDD / VDDQ DDR5** : lire le PMIC par le SMBus, **en lecture seule**. Rien n'est codé. Source libre, à recouper : ZenStates-Core, `Pmic5100.cs`. En lecture seule, on n'a que les consignes, fausses si le mode « haute tension » n'est pas reconnu.
- Relecture des traductions anglaises, espagnoles, allemandes et portugaises par des locuteurs natifs.

## Documents

- Dans l'historique Git seulement (périmés), au commit `3899236` : `docs/fiche-technique/` (avec leurs sources), `docs/historique-claude.md`, `docs/pistes-experts.md`, `REPRISE.md`.

## Pièges encore utiles

Windows et outils :
- **Git Bash** : un heredoc Python casse les `\` et les longs scripts → écrire le script avec l'outil d'écriture, chaînes brutes `r"…"`. `perl -pi` abîme les chaînes C# contenant `\` suivi d'un chiffre. `export MSYS_NO_PATHCONV=1` si un argument contient « / ».
- **PowerShell 5.1** lit un `.ps1` UTF-8 sans BOM comme de l'ANSI : pas d'accents dans les motifs de recherche.

Code :
- WPF : un pinceau rangé dans `Application.Resources` est figé (`Pastel.Apply` y met des copies). Le thème Fluent pose lui-même le fond de la fenêtre : ne pas faire `ClearValue` dessus.
- Ne jamais mettre `ThrowIfNull` sur un paramètre `T?` (`SettingsAccessor.Write(key, null)` = supprimer). Pièges expliqués dans le code : API Wlan (`WifiSource.cs`), API DISM (`DismCommandImageHealthChecker.cs`), `Win32_PnPSignedDriver` (`DriverDateSource.cs`).
- Benchmark : une scène prépare ses données dans `Load`, à l'intérieur d'une image ; en HLSL 2018, `a ? b : c` évalue b et c.
