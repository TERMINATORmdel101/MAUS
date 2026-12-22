# CLAUDE.md — mémoire du projet MAUS

Mémoire de Claude entre les sessions : à lire en entier avant de travailler. Garde-le juste et court (moins de 20 000 octets) : après une session importante, mets à jour « État » ; le contenu des versions va dans `CHANGELOG.md`.

**À ne jamais ouvrir en entier** (150 Ko à 1 Mo : chercher dedans) : `src/Maus.Core/Localization/i18n/*.json`, `src/Maus.App/MainWindow.xaml`, `docs/store-security-design.md`, `CHANGELOG.md`.

**Ce dépôt est public** : n'y écris ni faille, ni contenu privé, ni détail personnel. Les analyses privées restent hors dépôt : demande au porteur où elles sont avant toute session sur la sécurité ou l'architecture.

## Le porteur du projet

- Réponds **en français**, simplement, sans jargon inutile, en disant pourquoi. Numérote les questions et les choix.
- Partout où c'est possible, **le choix revient à l'utilisateur final**, avec une valeur recommandée pré-cochée.
- MAUS est gratuit et libre : **ne propose aucun outil ni service payant**. Il **assume d'être fabriqué par une IA**.
- **Commite souvent, en local ; aucun `git push`, même d'une branche, sans son accord.**
- C'est lui qui écrit à la communauté et qui soumet au Store : **jamais à sa place** (préparer les textes pour Microsoft = oui).

## Le projet

**MAUS** (Maintenance · Audit · Updates · Sécurité) audite, répare, met à jour et optimise un PC Windows 11.

Principes non négociables :
1. **Audit d'abord, action ensuite** : lecture seule, rapport vert / bleu / orange / rouge / gris, puis corrections choisies.
2. **Annulable, sauf mention contraire** (jamais « tout est annulable ») : journal des valeurs d'origine, bouton « Annuler », point de restauration recommandé.
3. **Tout est expliqué** en français clair : effet, gain, risque, retour arrière.
4. **Rien de dangereux en automatique** : BIOS, XMP/EXPO, overclocking sont guidés, jamais exécutés.
5. **Aucune télémétrie**, donc pas de comparaison en ligne avec d'autres PC.
6. **Honnêteté sur les gains** : gains réalistes (« gain faible », « aucun gain de performance »), jamais +10 % ; ne jamais retirer une fonction importante de Windows ni une protection pour gagner en vitesse.
7. **Aucune donnée inventée** : chaque seuil, limite, décalage de registre ou affirmation technique vient d'une source publiée et citée. **Pas de source = pas de seuil ni d'alarme**, sauf un seuil de jugement annoncé « choisi par MAUS » (`ThresholdNotes`) ; une valeur non vérifiée est dite telle. Registres mémoire : une seule source = `"confidence": "single"` ; sources en désaccord = champ écarté.

Décisions prises :
- Windows 11 uniquement, à partir de 23H2 (build 22631). Licence **GPL-3.0-only** + conditions additionnelles article 7(c) et 7(e) : nom et logo non cédés (`TRADEMARKS.md`).
- Distribution : Microsoft Store (`9NXNPZX2LFQF`, accepté le 10/11/2026 avec `allowElevation`), GitHub, winget. Signature gratuite SignPath refusée le 03/10 : à redemander plus tard. Pas de vérification de mise à jour dans MAUS.
- **Choix laissés à l'utilisateur** : portable = question après le premier audit avec les droits administrateur ; Ryzen X3D à deux CCD = Utilisation normale + Game Bar recommandées ; pilotes par Windows Update jamais bloqués par défaut (M09) ; anti-triche (Vanguard, FACEIT) = avertissement renforcé en M13, pas de blocage ; Copilot, Recall, OneDrive au choix ; profils en un clic, chaque réglage modifiable.
- **MAUS ne propose jamais** : nettoyeur de registre, « libérer la RAM », supprimer le fichier d'échange, réglages TCP « gaming », résolution du minuteur, options `bcdedit` de débogage, couper les atténuations CPU, Defender, SmartScreen, UAC ou Windows Update, désinstaller Edge, WebView2 ou le Store, forcer le mode MSI, supprimer dans WinSxS, couper des services en masse, bloquer la télémétrie par `hosts`, images allégées, « driver updaters », overclocking automatique. M01 signale ce qu'il en trouve.
- **BitLocker** : MAUS ne le suspend ni ne le désactive jamais et n'en fait ni correction ni entrée de profil. Il peut dire, sans décrire de faiblesse, que le désactiver est un choix de l'utilisateur, ce que cela retire et la procédure de Microsoft.
- **Pilote PawnIO** : jamais livré avec MAUS, installé par winget si la personne clique sur son bouton, dans l'Atelier ; jamais depuis l'accueil simple, ni avec autre chose.
- **Numéros de version** : corrections et améliorations (même nombreuses) = **dernier chiffre**, ou un quatrième pour une petite version entre deux ; **seulement les modifications majeures** = chiffre du milieu ; dans le doute, **demander au porteur** ; le premier chiffre reste **0** tant que MAUS est une alpha.
- Légal : aucune clause ne retire ses droits à un consommateur ; marques de tiers en texte seul, sans logo.

## Architecture (C# / .NET 10, WPF)

Dossiers : `README.md`, « Organisation du code ».

| Dossier | Rôle |
|---|---|
| `src/Maus.Core/Platform` | Lecteurs **en lecture seule** (commandes par `ReadOnlyCommandRunner` et sa liste blanche) et ce qui agit (`ProcessHardening`, tâches planifiées, pilotes graphiques ; `VisibleConsole` et winget, sans droits). `UserData.Folder` : seule adresse des données de la personne (`%LOCALAPPDATA%\MAUS`), que les tests remplacent |
| `src/Maus.Core/Engine/Broker` | Moteur administrateur : `IMausEngine` (liste fermée de 31 opérations), canal nommé signé ; détail : `docs/store-security-design.md` |
| `src/Maus.Core/Preferences` | Deux `preferences.json` : affichage (`UserData.Folder\settings`) ; choix qui guident l'audit et les corrections (`%ProgramData%\MAUS\settings`, protégé, lu et écrit par le moteur) |
| `src/Maus.App` | Interface WPF (thème Fluent + `Themes/Maus.xaml`, textes fixes dans `Ui.cs`), manifeste **`asInvoker`**, **aucun moteur au démarrage** : `EngineHost.cs` lance `MAUS.exe --engine` (`runas`) à la première action administrateur. Plantages : `%LOCALAPPDATA%\MAUS\logs`, ou `%ProgramData%\MAUS\logs` pour un processus élevé |
| `tests/` | `Maus.Core.Tests` : xUnit avec faux (`Fakes.cs`, `TestContext.Create`). `Maus.App.Tests` : interface sur un vrai fil WPF (`TestBench.cs` : `UiThread.Run`, `FakeEngine`). `Maus.App.Pages.Tests` : chaque page et chaque fenêtre construites sans rien montrer (`HiddenMaus.cs`, `PagesTests.cs` : y ajouter toute nouvelle fenêtre) |
| `assets/logo/` | `maus-logo.jpg` : logo du porteur (hors GPL, ne pas le redessiner) |

Règles de code :
- **Detect et Plan = lecture seule absolue** : ni clé de registre ouverte en écriture, ni `Process.Start` hors `context.Commands`, ni appel qui modifie un réglage. Tout accès système passe par `AuditContext` ou par une interface interne au module, avec un faux dans les tests.
- **Écrire** : uniquement par le `FixEngine`, via `FixContext`. Un module corrigeable implémente `IFixableModule.Plan` et décrit ses corrections en `SettingWrite` ; le moteur note la valeur d'origine, relit, défait la correction entière si une écriture échoue, et sait l'annuler. Nouveau type de réglage = nouveau `SettingKind` + `SettingsAccessor` + faux + sa règle dans `SettingAllowlist`. Nouvelle valeur de registre : l'ajouter au §3.1 de `docs/store-security-design.md` et, si besoin, à `SettingAllowlist`.
- Stratégies (`Policies`) : restaurer = **supprimer** la valeur, jamais écrire la valeur « activée » (sauf l'UAC, M01). Sur Windows Famille, leur effet n'est pas garanti : l'audit juge l'état effectif et le plan le dit. `Recommended` (pré-coché) = sans danger connu ; `Advanced` = jamais dans un profil hors de son domaine ; `Warning` = avertissement renforcé.
- Test de chaque module corrigeable : `RoundTrip.AssertAsync` (Apply rend les constats conformes, Revert rend l'état initial). Une correction qui défait les autres se teste à part.
- `FixableMatchesPlanTests` garde l'empreinte du plan de chaque module corrigeable. Changement voulu : relire ligne par ligne le plan affiché par le test, puis recopier l'empreinte qu'il donne.
- Données illisibles → `Finding.Unknown` / `Finding.AdminRequired`, **jamais** un faux Problem ni un faux vert (`EverythingRefusedTests`).
- Écart → `FindingStatusExtensions.ForDeviation(severity)` : Critical/High = rouge, Medium = orange, Low = bleu.
- **Texte affiché** : à l'écran, il passe par `ShownText.For` (noms des modules, espaces insécables), ou `ShownText.WithSignsKept` s'il contient ce qui a été lu sur le PC. Le texte gardé, comparé ou écrit dans un fichier reste l'original.
- **Cinq langues (fr, en, es, de, pt-BR)** : tout texte affiché s'écrit en français dans `T("…")` ou `T("… {0}", valeur)`. `dotnet run tools/i18n.cs -- missing en` (et `es`, `de`, `pt-BR`) liste ce qui manque ; `merge <langue> fichier.json` ajoute, `prune <langue>` retire et affiche les traductions sans texte. `TranslationCoverageTests` et `TranslationQualityTests` échouent si un texte manque, est recopié du français, ou si un `{0}`, un nombre ou un nom de bouton diffère.
  - **Le texte français est la clé** de ses quatre traductions. Pour une petite retouche sans changement de sens : changer le code, puis `dotnet run tools/i18n.cs -- rename fichier.json` (`{"ancien texte": "nouveau"}`), **avant `prune`**, puis relire les traductions affichées. Si le sens change, retraduire.
  - Jamais `T(condition ? … : …)`, `T($"…")` ni `T("…" + valeur)` : le test les refuse. Dans une méthode générique `<T>`, écrire `Texts.T(…)`.
  - Un champ `static readonly` qui contient `T(…)` doit être une propriété calculée (`=>`), sinon sa langue ne change plus.
  - Catalogues JSON : traduire au moment de l'usage (`T(rule.Title)`) et déclarer les champs dans `tools/i18n.cs` (`CatalogTexts`) **et** dans `TranslationCoverageTests.Catalogs`.
  - Ne **jamais** passer par `T` un texte qui sert à reconnaître une sortie de Windows, ni faire dépendre une logique d'un texte affiché.
  - **Texte « Constaté »** (`Finding.Current`) : le changer, ou sa traduction, fait sauter les marques « voulu » (comparaison mot pour mot, `AcknowledgementFor`). Faire reconnaître aussi l'ancien, avec un test : `FormerCurrentTexts` (paire exacte par langue), ou `Finding.FormerCurrent` s'il se calcule. Un chiffre qui bouge seul : `Finding.State`. `tests/Maus.Core.Tests/Published` liste les textes et identifiants publiés : n'en retirer aucune ligne ; le message d'échec donne la commande qui ajoute les nouveaux.
- Interface WPF : toute liaison bidirectionnelle (`IsChecked`, `SelectedItem`, `Value`…) vers une propriété sans `set` porte `Mode=OneWay`, sinon la fenêtre plante ; `DynamicResource` pour les pinceaux Fluent ; une `StaticResource` vient du fichier lui-même, d'`App.xaml` ou de `Themes/Maus.xaml`. `XamlConsistencyTests` le vérifie, et `PagesTests` refuse une liaison vers une propriété absente.
- **Sécurité** : lancement de programme, `UseShellExecute = true`, `cmd.exe`, ouverture du registre, méthodes WMI, accès au réseau, dossier de la personne, mémoire réservée ou copiée à la main, code `unsafe` et `string.Format` ne sont permis que dans les fichiers listés par `SecurityGuardTests` ; tout programme lancé a System32 pour dossier de travail. Pages des Paramètres : `SettingsPages.IsValid`. Processus élevé : jamais winget, rien lu ni écrit dans le profil (benchmark : `BenchmarkOutput`).
- **Les tests de garde (registre, réseau, traductions, `ProjectGuardTests`…) ne se contournent pas** : si l'un tombe, corriger le code ou demander au porteur ; sans son accord, ni test sauté, ni avertissement masqué, ni liste de garde allongée.
- **0 avertissement**, espaces de noms `file-scoped`, accolades toujours. Identifiants de constats : `Mxx.nom-en-kebab`. Nouveau module : classe `public sealed` avec constructeur sans paramètre, `Order = N*10` ; l'ajouter à `HealthScore.Families`, `ModuleNames.Of`, `SimpleStepModules` et `EverythingRefusedTests`, et à `FixableScenarios` s'il corrige.

## Commandes

```bash
# avant d'enregistrer : compile tout, lance tous les tests, répond PRÊT ou PAS PRÊT avec les tests tombés
powershell -NoProfile -ExecutionPolicy Bypass -File tools/verifier.ps1
# un essai filtré : sur un seul projet, jamais sur la solution
dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~NomDuTest"
# « maus » (options : --help) :
dotnet run --project src/Maus.Cli -- --module M06
dotnet publish src/Maus.App -c Release -o publish/MAUS   # copie d'essai, sans le lanceur natif
```

- Dépôt : https://github.com/TERMINATORmdel101/MAUS. `main` = publication (un envoi qui touche les `paths` de `build-installer.yml` lance le workflow « Installateur ») ; travail sur une branche à part, fusionnée à la publication. Le porteur modifie parfois `main` sur GitHub.
- Identité Git des commits : `TERMINATORmdel101 <213405999+TERMINATORmdel101@users.noreply.github.com>`. Jamais d'adresse personnelle : GitHub refuse le push.
- **Ne jamais lancer MAUS élevé ni une commande qui modifie le PC du porteur sans son accord explicite** ; ne jamais fermer un MAUS qu'il a ouvert. Corrections, PawnIO, tâche planifiée et pilotes s'essaient d'abord dans **Windows Sandbox**. Sans accord particulier : compilation, tests, `maus` (audit), `maus --plan`, `maus --summary`.
- Tester l'interface : copie d'essai, lancée par `explorer.exe` (sans droits), puis lire les journaux de plantage. Elle écrit dans les vraies préférences : les sauver et les remettre.
- Jamais de `new App()` dans un test : il lancerait le vrai démarrage. Aucun test ne se sert de la vraie carte graphique (`GraphicsCardAccess`, refusée par `tests/UserDataOfTests.cs`) : dessiner avec `Warp` (`Maus.Core.Tests/Workshop/Warp.cs`, rendu logiciel de Windows), en petites tailles. Benchmark : préférer `maus --benchmark --capture DOSSIER --scene ID --times 5,30` (hors écran) aux passes en plein écran ; `--card AMD` ou `--card warp` y choisit la carte.
- **Bibliothèque NuGet** (verrouillée) : version dans le `.csproj`, `dotnet restore Maus.slnx --force-evaluate` (`installer/msix/msix-tools.csproj` à part), version dans `THIRD-PARTY-NOTICES.md`, contrôle, puis commiter avec les `packages.lock.json`. **Rester en LibreHardwareMonitorLib 0.9.6** : la suite embarque un pilote Windows, en changer est une décision du porteur. Demandes de Dependabot : voir `.github/dependabot.yml`.
- **Erreurs NU1901 à NU1904** : avis de sécurité sur une bibliothèque, pas une faute du code. Changer sa version ou demander au porteur, sans masquer l'alerte. Exception : le NU1903 de `tools/i18n.cs`, qui vient du SDK et abîme sa liste : `$env:NuGetAudit='false'` pour cette commande seulement.
- Sous Linux (cloud) : compilation seulement. N'y commite jamais `src/Maus.App/packages.lock.json`, qu'elle réécrit.

## Publier une version

GitHub et winget : seulement avec l'accord du porteur.

1. Numéro : `Directory.Build.props`, puis `CHANGELOG.md`, `README.md` (trois endroits) et « Quoi de neuf » (`Views/VersionNotes.cs`, le plus important d'abord : la carte montre trois lignes) : `ReleaseDocumentsTests` échoue si l'un des trois est oublié. Aucun test pour le reste : textes du Store (`installer/msix/README.md`), images de `docs/captures` si un écran montré a changé. Relire aussi le site d'aide. Le jour même, relire une dernière fois la liste des pilotes (« État »).
2. Fusion dans `main`. Attendre que « Installateur » réussisse (à lancer à la main si l'envoi ne touche aucun de ses `paths`). Un test échoue : chercher la cause, sans relancer en boucle.
3. `gh release create` demande une confirmation du porteur dans la conversation. `gh pr edit` échoue : passer par `gh api`.
4. Télécharger l'installateur du workflow (`gh run download`), vérifier SHA-256 et provenance (`gh attestation verify … -R TERMINATORmdel101/MAUS`), puis `gh release create X.Y.Z --draft` avec les trois fichiers (`MAUS-X.Y.Z-installation.exe`, son `.sha256`, et `MAUS-X.Y.Z-programme.sha256`, demandé par « Vérifier mon installation »), sans `--prerelease`. Contrôler les trois fichiers et leurs empreintes dans le brouillon, puis publier : `gh release edit X.Y.Z --draft=false --latest`. **Une version publiée est figée** : un fichier faux ou oublié se corrige par une nouvelle version. Retélécharger depuis la page publique et comparer.
   Texte de la page, en anglais, dans cet ordre : ce que c'est, en une phrase ; le Microsoft Store (« signed by Microsoft ») avec son lien, https://apps.microsoft.com/detail/9NXNPZX2LFQF, et la version qui s'y trouve si elle est plus ancienne ; l'installateur, « not signed yet » (mention exigée), avec « More info » puis « Run anyway » ; cinq nouveautés au plus ; empreintes et provenance.
5. winget, dans un clone de `winget-pkgs` : branche partie de `upstream/master` à jour, recopier les fiches de la dernière version en ligne (`manifests/t/TERMINATORmdel101/MAUS/<version>/`), changer version, date, adresses et SHA-256, `winget validate --manifest`, commit « New version: TERMINATORmdel101.MAUS version X.Y.Z », envoi sur le fork, `gh pr create -R microsoft/winget-pkgs`.
6. Store : voir `installer/msix/README.md` ; garder `docs/store-security-design.md` exact pour la version soumise. Ne pas le déplacer, ni les modèles de `.github/ISSUE_TEMPLATE` : le Store et les MAUS installés les ouvrent à cette adresse.
7. **Entretien** : .NET et les catalogues sont livrés dans MAUS, seule une nouvelle version les met à jour. Chaque mois, suivre le ticket ouvert par GitHub ; publier vite si un correctif de .NET touche MAUS. Toujours fabriquer sur GitHub, qui prend le dernier .NET 10.

## État (0.8.9, 25/12/2026)

- **Version de ce code** : 0.8.9. Avant elle : 0.8.8.1 (21/12/2026) sur GitHub seulement, 0.8.8 sur winget et au Store.
- **Prochaine version** : partir de `main` (`git fetch` d'abord). Si une branche locale non fusionnée est plus récente que `main`, hors `bench2/*`, demander au porteur avant de commencer.
- Catalogue `m09-gpu-drivers.json` : **à revérifier chaque mois** (`checkedOn` ; passé 45 jours, MAUS ne dit plus « à jour »). Changer une version ou une date ne touche aucun essai (`GpuDriverModuleTests` a sa propre liste). Si un fabricant change une carte de branche de pilotes, adapter aussi `GpuParsersTests`. `m03-windows-lifecycle.json` : dates et dernière build aussi dans `WindowsUpdateModuleTests`, à changer ensemble.
- Ticket du mois : le fermer une fois tout fait. Après 60 jours sans activité, GitHub coupe ce rappel et CodeQL : les réactiver dans l'onglet Actions.

À valider (en plus de `README.md`, « Pas encore essayé en vrai ») :
- Windows Sandbox : corrections réelles (`--apply-recommended`, point de restauration, journal, `--revert`). Fiche mémoire sur AMD (comparer avec ZenTimings), en DDR5 et sur les autres familles Intel (comparer avec CPU-Z, puis `verifiedOnHardware` à `true`) ; Wi-Fi, Recall.
- À l'écran : boutons regrisés après 15 minutes sans usage des droits, « Ouvrir MAUS » de l'alerte de la semaine. Traductions : relecture par des natifs.

Non codé : nommer le pilote probablement en cause d'un écran bleu (minidumps, dbgeng ; point dur : les symboles, sur le réseau) ; tensions VDD / VDDQ de la DDR5 (PMIC par le SMBus, **en lecture seule** ; ce ne sont que des consignes).

## Pièges encore utiles

- Anciennes fiches et leurs sources : commit `3899236`, `docs/`.
- **Git Bash** : un heredoc ou `perl -pi` peut casser les `\` : écrire le script avec l'outil d'écriture. `export MSYS_NO_PATHCONV=1` si un argument contient « / ».
- **PowerShell 5.1** : pas de `&&` ; lit un `.ps1` UTF-8 sans BOM comme de l'ANSI (l'enregistrer avec BOM). Chemins de plus de 260 caractères = erreurs.
- WPF : un pinceau rangé dans `Application.Resources` est figé (`Pastel.Apply` y met des copies). Le thème Fluent pose lui-même le fond de la fenêtre : ne pas faire `ClearValue` dessus.
- Ne jamais mettre `ThrowIfNull` sur un paramètre `T?` (`SettingsAccessor.Write(key, null)` = supprimer).
- Benchmark : nouveau point d'entrée HLSL (modèle 5.0) = une ligne dans `Gpu/ShaderManifest.cs` ; `tools/ShaderPack` le compile en fabriquant MAUS (`src/Maus.Bench/obj/dxbc`, seuls les shaders changés sont refaits ; la première fois, plusieurs minutes), et `ShaderManifestTests` donne les lignes qui manquent ou ne servent plus.
- Benchmark : `BenchmarkSuite.Chosen` est la seule ligne qui choisit la suite livrée. Scène ou référence changée = nouvelle édition dans la fiche de cette suite (`BenchmarkSuite.cs`). Une scène neuve reste dans `BenchReference.Provisional` jusqu'à ses quatre mesures : `BenchmarkSuiteTests` refuse de livrer une suite qui la note avant. Une scène prépare ses données dans `Load`, à l'intérieur d'une image ; en HLSL 2018, `a ? b : c` évalue b et c.
