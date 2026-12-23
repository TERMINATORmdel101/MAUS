# Ajouter une règle (un constat)

Pour l'IA (ou la personne) qui reprend MAUS. Une règle lit le PC et donne un constat. Elle ne change rien.
Exemple suivi jusqu'aux essais : `M02.disk-space`, « Place pour réparer Windows ».
S'il faut aussi corriger : lis ensuite [ajouter-une-correction.md](ajouter-une-correction.md).

## Choisir la forme

- **Une valeur de registre que MAUS sait aussi corriger**, dans le Module 1, 4 ou 6 : une entrée du catalogue (`src/Maus.Core/Catalog/m01-audit-rules.json`, `m04-privacy-rules.json` ou `m06-visual-rules.json`). Copie une entrée voisine, comme `M04.online-speech`. `expect` vaut `EqualTo`, `NotEqualTo` ou `Absent` ; `absentIsOk` dit si une valeur absente convient.
- **Tout le reste** : une méthode dans le module, comme `DetectFreeSpace` dans `src/Maus.Core/Modules/M02Repair/WindowsHealthModule.cs`.
- **Une valeur de registre que MAUS lit seulement** : une méthode aussi, même dans le Module 1, 4 ou 6. Modèle : `DetectLatestUpdatesToggle`, dans `src/Maus.Core/Modules/M03Updates/WindowsUpdateModule.cs`.

## Pas à pas

1. **Source.** Trouve la page officielle qui donne le seuil ou la bonne valeur, et note son adresse en commentaire. Sans source : une simple information, ou un seuil annoncé « seuil choisi par MAUS ».
2. **Lire.** Passe toujours par `AuditContext` (`context.Registry`, `context.Files`, `context.Cim`, `context.Commands`…). L'exemple lit la place libre par `context.Files`.
3. **Lecture impossible.** Rends `Finding.Unknown(id, titre, raison, catégorie)`, ou `Finding.AdminRequired` s'il manque les droits. Jamais un rouge, jamais un vert.
4. **Constat.** Remplis au moins `Id`, `Title`, `Category`, `Status`, `Severity`, `Current` (« Constaté »), `Expected` (« Attendu ») et `Explanation`. Mets un `Advice` seulement en cas d'écart. Ne mets `Fixable` que si une correction existe.
   **Une affaire de goût n'est pas un défaut** (animation, transparence, bouton de la barre des tâches) : construis le constat comme un écart, puis rends `finding.AsChoice()`, ou `finding.AsChoice(conseil)` pour un conseil à toi. Il devient une simple information, sans point retiré et hors de l'accueil ; « Constaté » ne change pas, donc les marques « voulu » tiennent. Dans un catalogue, `"taste": true` fait la même chose. Un réglage que la personne a choisi dans MAUS, puis contredit, reste un écart.
5. **Couleur.** Écart = `FindingStatusExtensions.ForDeviation(gravité)` : `Critical` et `High` en rouge, `Medium` en orange, `Low` en bleu.
6. **Seuil choisi par MAUS.** Ajoute une ligne dans `src/Maus.Core/Reporting/ThresholdNotes.cs` : `Chosen(…)` sans source, `Sourced(…)` avec une source. Un seuil est une constante nommée (`MinimumFreeBytes`), reprise dans le texte, jamais recopiée à la main.
7. **Identifiant.** `Mxx.nom-en-kebab`, définitif, écrit en entier dans le code, même calculé (`$"M11.disk-{numéro}-health"`) : les essais le cherchent en lisant le code. Un nouvel identifiant et ses textes « Constaté » s'ajoutent aux listes publiées par cette commande (PowerShell, racine du dépôt) :

   ```powershell
   $env:MAUS_NOTER_PUBLIES='1'; dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~Maus.Core.Tests.Published"; $env:MAUS_NOTER_PUBLIES=$null
   ```

   Relis ensuite `git diff tests/Maus.Core.Tests/Published` : des lignes en plus, aucune en moins.
8. **Un chiffre qui bouge seul** dans « Constaté » : remplis `State` avec un `WantedState`. Sans lui, une marque « C'est voulu » saute au premier changement. L'exemple utilise `WantedGap.Halved` : la marque tient tant qu'il reste plus de la moitié de la place.
9. **Même sujet dans deux modules** : ajoute la paire à `SameSubject`, dans `src/Maus.Core/Reporting/HealthScore.cs`, pour ne pas l'enlever deux fois du score. L'exemple y est avec `M11.free-space`.
10. **Textes** : `T("…")`, puis les quatre langues ([changer-un-texte.md](changer-un-texte.md), [traduire.md](traduire.md)).

## Les essais de l'exemple

Ils sont dans `tests/Maus.Core.Tests/Modules/M02Repair/WindowsHealthModuleTests.cs`. Aucun ne lit le vrai PC : `FakeFiles`, `FakeRegistry` et `FakeCim` (`tests/Maus.Core.Tests/Fakes.cs`) jouent son rôle.

- `Low_free_space_is_a_warning_and_missing_drive_is_unknown` : 12 Go libres → orange ; 200 Go → aucun conseil ; disque illisible → gris.
- `Marks_on_free_space_and_reliability_hold_until_it_gets_clearly_worse` : la marque « voulu » tient, puis saute quand la place fond.

Écris au moins ces quatre cas : juste sous le seuil, exactement au seuil, au-dessus, illisible.

1. Lance l'essai, et regarde-le échouer avant d'écrire la règle.
2. `dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~WindowsHealthModuleTests"`
3. Les gardes : `dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~EverythingRefusedTests|FullyQualifiedName~ThresholdNotesTests|FullyQualifiedName~CatalogFilesTests|FullyQualifiedName~SettingAllowlistTests|FullyQualifiedName~Published"`
4. Les quatre PC inventés : `dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~PcImaginaireTests"`. Ils tombent : c'est normal, la nouvelle règle dit quelque chose d'eux. Lance la commande du message, puis relis chaque ligne changée dans `tests/Maus.Core.Tests/Simple/Releves`. Une nouvelle question posée à Windows (WMI) doit recevoir une réponse dans `PcImaginaire.cs`, sinon ces PC la refusent.
5. Tout : `powershell -NoProfile -ExecutionPolicy Bypass -File tools/verifier.ps1`
6. En vrai, sans rien changer au PC : `dotnet run --project src/Maus.Cli -- --module M02`

## Un nouveau module

1. Classe `public sealed`, constructeur sans paramètre, dossier `src/Maus.Core/Modules/MxxNom`, `Order` = numéro × 10. MAUS la trouve tout seul.
2. Ajoute-la à `HealthScore.Families`, `ModuleNames.Of`, `SimpleStepModules` (`src/Maus.App/ViewModels/MainViewModel.SimpleHome.cs`) et `ModuleReaders.CreateModules` (`tests/Maus.Core.Tests/Simple/PcImaginaire.cs`, la seule fabrique des essais qui prennent tous les modules).
3. S'il corrige : ajoute aussi ses PC simulés ([ajouter-une-correction.md](ajouter-une-correction.md), point 12).

## Un programme lancé au démarrage

Tout est dans `src/Maus.Core/Catalog/m12-startup-catalog.json`. Le haut du fichier explique les champs et garde les sources : ajoute les tiennes.

1. **Un programme** : une ligne dans `apps`, avec une famille qui existe. `names` : un morceau du nom de l'entrée. `exactNames` : ce nom entier, pour un nom court que d'autres noms contiennent. `executables` : le nom exact du fichier, obligatoire dans une famille `Disable`. `packages` : le début du nom d'un paquet du Store. La première ligne qui correspond l'emporte.
2. **Une famille** : une entrée dans `families`. `advice` vaut `Disable` (coché d'avance), `DependsOnUse` (proposé, décoché), `BrowserSettings`, `KeepIfUsed`, `Keep` ou `AlwaysKeep` (aucune correction). `loses` complète « vous perdez : » : commence par un nom, pas par une phrase.
3. Traduis le nom du programme, même s'il reste le même, et les quatre textes de la famille ([traduire.md](traduire.md)).
4. Lance `dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~StartupAppsModuleTests"`. L'essai `Catalog_is_consistent_and_matches_known_apps` compte les familles : change le nombre si tu en ajoutes une. Ajoute-lui un exemple de ton programme.

## Pièges

- N'ajoute jamais une clé à `SettingAllowlist` pour un point que MAUS lit seulement : cette liste donne le droit d'écrire. `SettingAllowlistTests` la réclame pour chaque règle d'un catalogue, même sans bloc `fix` : sors alors la règle du catalogue, et écris une méthode.
- Un fabricant, une langue de Windows ou une édition que tu n'as pas prévue donne « indéterminé », pas un écart.
- Ne reconnais jamais une sortie de Windows par un texte passé dans `T` : il change avec la langue.
- Un champ ajouté à un catalogue JSON est refusé par `CatalogFilesTests` tant que le code ne le lit pas.
- Un constat laissé au choix pour une valeur et compté comme un écart pour une autre (modèle : `M05.power-plan`) s'ajoute à l'exception de `AuditComparison.Compare`, dans `src/Maus.Core/Reporting/AuditSnapshots.cs`. Sinon, un vrai changement du PC ne se verrait pas d'un audit à l'autre.
- Un constat tiré d'un journal court, où l'absence d'un fait ne prouve pas qu'il est réglé (modèle : `M17.driver-policy`), s'ajoute à l'exception de `AuditComparison.Compare`, dans `src/Maus.Core/Reporting/AuditSnapshots.cs`. Sinon, un événement effacé du journal serait annoncé comme une amélioration.
- Un constat qui compte des faits passés (journal de Windows, écrans bleus) s'ajoute à `PastFacts`, dans `src/Maus.Core/Simple/FindingRecheck.cs`. Sinon, il reçoit le bouton « C'est fait, vérifiez », dont la réponse ne changerait pas. Aucun essai ne le voit.
- Un champ de texte d'un catalogue se déclare à deux endroits : `CatalogTexts` dans `tools/i18n.cs`, et `Catalogs` dans `TranslationCoverageTests.cs`. Il se traduit au moment où il sert : `T(rule.Title)`.
- Un titre qui contient un nom lu sur le PC (`T("Santé du disque {0}", nom)`) s'ajoute à `WithName`, dans `src/Maus.Core/Localization/KeptTitles.cs`. Sinon, il reste dans l'ancienne langue dans les audits gardés. Aucun essai ne le voit.
- Dans un catalogue, `labels` donne un texte aux valeurs connues seulement. Une valeur inconnue s'affiche telle quelle.
- `Detect` ne lance aucun programme hors de `context.Commands`, et n'ouvre aucune clé en écriture : `SecurityGuardTests` le vérifie.
- Des pages Paramètres (`SettingsPage`) : l'adresse va dans ce champ, jamais dans un texte affiché.
