# CLAUDE.md — mémoire du projet MAUS

Mémoire de Claude entre les sessions : à lire en entier avant de travailler. Garde-le juste et court (moins de 20 000 octets) : après une session importante, mets à jour « État » ; le contenu des versions va dans `CHANGELOG.md`.

**À ne jamais ouvrir en entier** (150 Ko à 1 Mo : chercher dedans) : `src/Maus.Core/Localization/i18n/*.json`, `src/Maus.App/MainWindow.xaml`, `docs/store-security-design.md`, `CHANGELOG.md`.

**Ce dépôt est public** : n'y écris ni faille, ni contenu privé, ni détail personnel. Les analyses privées restent hors dépôt : demande au porteur où elles sont avant toute session sur la sécurité ou l'architecture.

**Guides pas à pas**, à lire avant le travail correspondant : [ajouter une correction](docs/guides/ajouter-une-correction.md), [ajouter une règle](docs/guides/ajouter-une-regle.md) (constat, module), [changer un texte](docs/guides/changer-un-texte.md), [traduire](docs/guides/traduire.md), [relire les pages en images](docs/guides/images-des-pages.md), [benchmark](docs/guides/benchmark.md), [entretien](docs/entretien.md) (chaque mois, chaque trimestre, liens, nouveau processeur, .NET). Ici les règles, là-bas les détails : garder les deux justes.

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
2. **Annulable, sauf mention contraire** (jamais « tout est annulable ») : journal des valeurs d'origine, bouton « Annuler cette correction », point de restauration recommandé.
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
- **Numéros de version** : corrections et améliorations (même nombreuses) = **dernier chiffre**, ou un quatrième pour une petite version entre deux ; **seulement les modifications majeures** = chiffre du milieu ; dans le doute, **demander au porteur**. **Bêta** = 1.0.x ; la version finale aura un numéro plus grand (1.1.0 conseillé, à confirmer par le porteur), car ni le Store ni winget ne reviennent en arrière. « bêta » se dit dans les textes et « À propos » (`AppVersion.IsBeta`), **jamais dans le numéro**.
- Légal : aucune clause ne retire ses droits à un consommateur ; marques de tiers en texte seul, sans logo.

## Architecture (C# / .NET 10, WPF)

Dossiers : `README.md`, « Organisation du code ».

| Dossier | Rôle |
|---|---|
| `src/Maus.Core/Platform` | Lecteurs **en lecture seule** (commandes par `ReadOnlyCommandRunner` et sa liste blanche) et ce qui agit (`ProcessHardening`, tâches planifiées, pilotes graphiques ; `VisibleConsole` et winget, sans droits). `UserData.Folder` : seule adresse des données de la personne (`%LOCALAPPDATA%\MAUS`), que les tests remplacent |
| `src/Maus.Core/Engine/Broker` | Moteur administrateur : `IMausEngine` (liste fermée de 31 opérations), canal nommé signé ; détail : `docs/store-security-design.md` |
| `src/Maus.Core/Preferences` | Deux `preferences.json` : affichage (`UserData.Folder\settings`) ; choix qui guident l'audit et les corrections (`%ProgramData%\MAUS\settings`, protégé, lu et écrit par le moteur). Choix nouveau : liste `Display` ou `Protected` de `SplitPreferencesStoreTests` |
| `src/Maus.App` | Interface WPF (thème Fluent + `Themes/Maus.xaml`, textes fixes dans `Ui.cs`), manifeste **`asInvoker`**, **aucun moteur au démarrage** : `EngineHost.cs` lance `MAUS.exe --engine` (`runas`) à la première action administrateur. Plantages : `%LOCALAPPDATA%\MAUS\logs`, ou `%ProgramData%\MAUS\logs` pour un processus élevé |
| `tests/` | `Maus.Core.Tests` : xUnit avec faux (`Fakes.cs`, `TestContext.Create`). `Maus.App.Tests` : interface sur un vrai fil WPF (`TestBench.cs` : `UiThread.Run`, `FakeEngine` ; PC fixe par défaut, `Snapshot`). `Maus.App.Pages.Tests` : chaque page et chaque fenêtre construites sans rien montrer (`HiddenMaus.cs`, `PagesTests.cs` : y ajouter toute nouvelle fenêtre), et dessinées (sauf quelques fenêtres) si `MAUS_PAGES_IMAGES` donne un dossier (`PagesTests.Images.cs`, même ajout) |
| `assets/logo/` | `maus-logo.jpg` : logo du porteur (hors GPL, ne pas le redessiner) |

Règles de code :
- **Detect et Plan = lecture seule absolue** : ni clé de registre ouverte en écriture, ni `Process.Start` hors `context.Commands`, ni appel qui modifie un réglage. Tout accès système passe par `AuditContext` ou par une interface interne au module, avec un faux dans les tests.
- **Écrire** : uniquement par le `FixEngine`, via `FixContext`. Un module corrigeable implémente `IFixableModule.Plan` et décrit ses corrections en `SettingWrite` ; le moteur note la valeur d'origine, relit, défait la correction entière si une écriture échoue, et sait l'annuler. Toute valeur écrite est dans `SettingAllowlist` et au §3.1 de `docs/store-security-design.md`. **Les douze points d'une correction** : son guide.
- Stratégies (`Policies`) : restaurer = **supprimer** la valeur, jamais écrire la valeur « activée » (sauf l'UAC, M01). Sur Windows Famille, leur effet n'est pas garanti : l'audit juge l'état effectif et le plan le dit. `Recommended` (pré-coché) = sans danger connu ; `Advanced` = jamais dans un profil hors de son domaine ; `Warning` = avertissement renforcé.
- Test de chaque module corrigeable : `RoundTrip.AssertAsync`, et l'empreinte de son plan (`FixableMatchesPlanTests`).
- Données illisibles → `Finding.Unknown` / `Finding.AdminRequired`, **jamais** un faux Problem ni un faux vert (`EverythingRefusedTests`).
- Écart → `FindingStatusExtensions.ForDeviation(severity)` : Critical/High = rouge, Medium = orange, Low = bleu.
- **Texte affiché** : à l'écran, il passe par `ShownText.For` (noms des modules, espaces insécables), ou `ShownText.WithSignsKept` s'il contient ce qui a été lu sur le PC. Le texte gardé, comparé ou écrit dans un fichier reste l'original.
- **Cinq langues (fr, en, es, de, pt-BR)** : tout texte affiché s'écrit en français dans `T("…")` ou `T("… {0}", valeur)`. **Le texte français est la clé** de ses quatre traductions : une retouche passe par `tools/i18n.cs` (`rename`, **avant `prune`**). Ne **jamais** passer par `T` un texte qui sert à reconnaître une sortie de Windows, ni faire dépendre une logique d'un texte affiché. Commandes, formes refusées, catalogues : guides « changer un texte » et « traduire ».
- **Texte « Constaté »** (`Finding.Current`) : le changer, ou sa traduction, fait sauter les marques « voulu » des utilisateurs. Faire reconnaître aussi l'ancien, avec un test (`FormerCurrentTexts` ou `Finding.FormerCurrent`) : guide « changer un texte ». `tests/Maus.Core.Tests/Published` liste les textes et identifiants publiés, et garde deux journaux écrits par la 0.8.8.1 : n'en retirer ni n'en changer aucune ligne.
- **PC inventés** (`tests/Maus.Core.Tests/Simple/Releves`) : tout ce que MAUS dit de quatre PC. Un essai rouge montre ce qu'un changement fait dire à MAUS, avant et après. Non voulu : corriger le code. Voulu : lancer la commande du message, puis relire **chaque** ligne changée, sinon ils ne protègent rien.
- Interface WPF : toute liaison bidirectionnelle (`IsChecked`, `SelectedItem`, `Value`…) vers une propriété sans `set` porte `Mode=OneWay`, sinon la fenêtre plante ; `DynamicResource` pour les pinceaux Fluent ; une `StaticResource` vient du fichier lui-même, d'`App.xaml` ou de `Themes/Maus.xaml`. `XamlConsistencyTests` le vérifie, et `PagesTests` refuse une liaison vers une propriété absente.
- **Sécurité** : lancement de programme, `UseShellExecute = true`, `cmd.exe`, ouverture du registre, méthodes WMI, accès au réseau, dossier de la personne, mémoire réservée ou copiée à la main, code `unsafe` et `string.Format` ne sont permis que dans les fichiers listés par `SecurityGuardTests` ; tout programme lancé a System32 pour dossier de travail. Pages des Paramètres : `SettingsPages.IsValid`. Processus élevé : jamais winget, rien lu ni écrit dans le profil (benchmark : `BenchmarkOutput`).
- **Les tests de garde (registre, réseau, traductions, `ProjectGuardTests`…) ne se contournent pas** : si l'un tombe, corriger le code ou demander au porteur ; sans son accord, ni test sauté, ni avertissement masqué, ni liste de garde allongée.
- **0 avertissement**, espaces de noms `file-scoped`, accolades toujours. Identifiants de constats : `Mxx.nom-en-kebab`, définitifs. Nouveau module : guide « ajouter une règle ».

## Commandes

```bash
# avant d'enregistrer : compile, lance tous les tests, répond PRÊT ou PAS PRÊT
powershell -NoProfile -ExecutionPolicy Bypass -File tools/verifier.ps1
# un essai filtré : sur un seul projet, jamais sur la solution
dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~NomDuTest"
# « maus » (options : --help) :
dotnet run --project src/Maus.Cli -- --module M06
# copie d'essai, sans le lanceur natif ; son numéro marque ses audits, gardés avec les vrais
dotnet publish src/Maus.App -c Release -o publish/MAUS -p:Version=1.0.2-essai
```

- Dépôt : https://github.com/TERMINATORmdel101/MAUS. `main` = publication (un envoi qui touche les `paths` de `build-installer.yml` lance le workflow « Installateur ») ; travail sur une branche à part, fusionnée à la publication. Le porteur modifie parfois `main` sur GitHub.
- Identité Git des commits : `TERMINATORmdel101 <213405999+TERMINATORmdel101@users.noreply.github.com>`. Jamais d'adresse personnelle : GitHub refuse le push.
- **Ne jamais lancer MAUS élevé ni une commande qui modifie le PC du porteur sans son accord explicite** ; ne jamais fermer un MAUS qu'il a ouvert. Corrections, PawnIO, tâche planifiée et pilotes s'essaient d'abord dans **Windows Sandbox**. Sans accord : compilation, tests, `maus` (audit), `--plan`, `--summary`.
- Tester l'interface : copie d'essai, lancée par `explorer.exe` (sans droits), puis lire les journaux de plantage. Elle écrit dans les vraies données : les sauver et les remettre.
- Jamais de `new App()` dans un test : il lancerait le vrai démarrage. Aucun test ne se sert de la vraie carte graphique (`GraphicsCardAccess`, refusée par `tests/UserDataOfTests.cs`) : dessiner avec `Warp` (`Maus.Core.Tests/Workshop/Warp.cs`, rendu logiciel de Windows), en petites tailles. Benchmark : préférer `maus --benchmark --capture DOSSIER --scene ID --times 5,30` (hors écran) aux passes en plein écran ; `--card AMD` ou `--card warp` y choisit la carte.
- **Bibliothèque NuGet** (verrouillée) : version dans le `.csproj`, `dotnet restore Maus.slnx --force-evaluate` (`installer/msix/msix-tools.csproj` à part), version dans `THIRD-PARTY-NOTICES.md`, contrôle, puis commiter avec les `packages.lock.json`. **Rester en LibreHardwareMonitorLib 0.9.6** : la suite embarque un pilote Windows, en changer est une décision du porteur. Demandes de Dependabot : voir `.github/dependabot.yml`.
- **Erreurs NU1901 à NU1904** : avis de sécurité sur une bibliothèque, pas une faute du code. Changer sa version ou demander au porteur, sans masquer l'alerte. Exception : le NU1903 de `tools/i18n.cs`, qui vient du SDK et abîme sa liste : `$env:NuGetAudit='false'` pour cette commande seulement.
- Sous Linux (cloud) : compilation seulement. N'y commite jamais `src/Maus.App/packages.lock.json`, qu'elle réécrit.

## Publier une version

GitHub et winget : seulement avec l'accord du porteur.

1. Numéro : `Directory.Build.props`, puis `CHANGELOG.md`, `README.md` (trois endroits) et « Quoi de neuf » (`Views/VersionNotes.cs`, le plus important d'abord : la carte montre trois lignes) : `ReleaseDocumentsTests` échoue si l'un des trois est oublié. Aucun test pour le reste : textes du Store (`installer/msix/README.md`), images de `docs/captures` si un écran montré a changé. Relire aussi le site d'aide. Le jour même, relire une dernière fois la liste des pilotes (`docs/entretien.md`).
2. Fusion dans `main`. Attendre que « Installateur » réussisse (à lancer à la main si l'envoi ne touche aucun de ses `paths`), et lire « essai » (installe, ouvre, désinstalle : `tools/essai-installation.ps1`) et « reparation » (corrige, annule, relit : `tools/essai-reparation.ps1`). Avec `continue-on-error`, leur échec ne met pas le passage en rouge. Un test échoue : chercher la cause, sans relancer en boucle.
3. `gh release create` demande une confirmation du porteur dans la conversation. `gh pr edit` échoue : passer par `gh api`.
4. Télécharger l'installateur du workflow (`gh run download`), puis `tools/verifier-publication.ps1 -Dossier <dossier>` (empreintes, numéro, provenance, pilotes relus ; ÉCHEC ou INDÉTERMINÉ : ne pas publier). `gh release create X.Y.Z --draft` avec les trois fichiers (`MAUS-X.Y.Z-installation.exe`, son `.sha256`, et `MAUS-X.Y.Z-programme.sha256`, demandé par « Vérifier mon installation »), sans `--prerelease`, même pour la bêta (`/releases/latest` montrerait l'ancienne). Contrôler les trois fichiers et leurs empreintes dans le brouillon, puis publier : `gh release edit X.Y.Z --draft=false --latest`. **Une version publiée est figée** : un fichier faux ou oublié se corrige par une nouvelle version. Puis `tools/verifier-publication.ps1 -Version X.Y.Z`, qui retélécharge depuis la page publique et compare.
   Texte de la page, en anglais, dans cet ordre : ce que c'est, en une phrase ; le Microsoft Store (« signed by Microsoft ») avec son lien et la version qui s'y trouve si elle est plus ancienne ; l'installateur, « not signed yet » (mention exigée), avec « More info » puis « Run anyway » ; cinq nouveautés au plus ; empreintes et provenance.
5. winget, dans un clone de `winget-pkgs` : branche partie de `upstream/master` à jour, recopier les fiches de la dernière version en ligne (`manifests/t/TERMINATORmdel101/MAUS/<version>/`), changer version, date, adresses et SHA-256, `tools/fiches-winget.ps1 -Fiches <dossier> -Precedente <dossier d'avant>`, `winget validate --manifest`, commit « New version: TERMINATORmdel101.MAUS version X.Y.Z », envoi sur le fork, `gh pr create -R microsoft/winget-pkgs`.
6. Store : voir `installer/msix/README.md` ; garder `docs/store-security-design.md` exact pour la version soumise. Ne pas le déplacer, ni `PRIVACY`, `SECURITY.md` et les modèles de `.github/ISSUE_TEMPLATE` : le Store et les MAUS installés les ouvrent à cette adresse (`PublicationFilesTests`).
7. **Entretien** : `docs/entretien.md`. .NET et les catalogues sont livrés dans MAUS, seule une nouvelle version les met à jour.

## État (1.0.2, 01/01/2027)

- **Version de ce code** : 1.0.2 (01/01/2027). Avant : 1.0.1 (jamais publiée seule), 1.0.0 (27/12/2026).
- **Prochaine version** : partir de `main` (`git fetch` d'abord). Si une branche locale non fusionnée est plus récente que `main`, hors `bench2/*`, demander au porteur avant de commencer.

À valider (en plus de `README.md`, « Pas encore essayé en vrai ») :
- Critères et essais de `docs/criteres-beta.md`.
- Fiche mémoire sur d'autres Ryzen (ZenTimings ; Ryzen 9000 en DDR5 : fait) et d'autres Intel, DDR5 comprise (CPU-Z, puis `verifiedOnHardware` à `true`) ; Resizable BAR (AMD, Arc) ; Wi-Fi, Recall.
- À l'écran : boutons regrisés après 15 minutes sans usage des droits, « Ouvrir MAUS » de l'alerte de la semaine.

Non codé : nommer le pilote en cause d'un écran bleu (minidumps, dbgeng ; point dur : les symboles, sur le réseau) ; tensions **mesurées** par le PMIC des barrettes DDR5 (il faudrait y écrire : `ReadOnlySpdModule` le refuse, ne pas l'assouplir ; les tensions réglées sont lues depuis la 1.0.1).

## Pièges encore utiles

- Anciennes fiches et leurs sources : commit `3899236`, `docs/`.
- **Git Bash** : un heredoc ou `perl -pi` peut casser les `\` : écrire le script avec l'outil d'écriture. `export MSYS_NO_PATHCONV=1` si un argument contient « / ».
- **PowerShell 5.1** : pas de `&&` ; lit un `.ps1` UTF-8 sans BOM comme de l'ANSI (l'enregistrer avec BOM). Chemins de plus de 260 caractères = erreurs.
- WPF : un pinceau rangé dans `Application.Resources` est figé (`Pastel.Apply` y met des copies). Le thème Fluent pose lui-même le fond de la fenêtre : ne pas faire `ClearValue` dessus.
- Ne jamais mettre `ThrowIfNull` sur un paramètre `T?` (`SettingsAccessor.Write(key, null)` = supprimer).
- **Benchmark** : le guide dit tout (suite livrée = `BenchmarkSuite.Chosen`, éditions, scène neuve, codes de sortie). Jamais de référence inventée : Terre, montagne et ville restent **sans score** tant qu'elles ne sont pas mesurées.
