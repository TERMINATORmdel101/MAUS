# Entretien de MAUS

Ce qu'il faut revérifier, quand, et comment. Pour l'IA (ou la personne) qui reprend MAUS.
Les listes et .NET sont livrés **dans** MAUS, qui ne les télécharge jamais : seule une nouvelle version les met à jour chez les gens.

Trois règles :

1. **Une valeur non lue ne se devine pas.** Page fermée ou muette : garde l'ancienne valeur et son ancienne date.
2. Une date de vérification change seulement quand **tout** ce qu'elle couvre a été relu.
3. Rien n'est publié sans l'accord de l'auteur (`CLAUDE.md`, « Publier une version »).

## Calendrier

| Quand | Quoi |
|---|---|
| Chaque version | Relire les pilotes le jour même (`tools/verifier-publication.ps1 -Dossier …` le contrôle avant la page). Passé 45 jours après `checkedOn`, MAUS ne dit plus « à jour ». Une fois la version publiée, l'ajouter au travail « reparation » de `build-installer.yml`, avec son empreinte, à la place de la plus récente : la suivante devra savoir annuler ses corrections |
| Chaque mois, de préférence entre le 9 et le 15 | Suivre le ticket que GitHub ouvre le 1er (voir « Le mois ») |
| Janvier, avril, juillet, octobre | Les liens ; les bibliothèques de lecture de la mémoire ; les processeurs AMD du catalogue ; le microcode Intel ; les chiffres du matériel ; une copie du dépôt hors du PC |
| Février | Les nouvelles cartes graphiques |
| Juin | Les programmes inconnus : `processes.json` et `m12-startup-catalog.json` |
| Septembre à novembre | La nouvelle version de Windows 11 |
| 14/08/2027 | La 25H2 Famille et Pro passe à l'orange dans MAUS, à moins de 60 jours de sa fin (12/10/2027) |
| 15/01/2028 | La 26H1 Famille et Pro passe à l'orange (fin le 14/03/2028) |
| 12/08/2028 | La 26H2 Famille et Pro passe à l'orange (fin le 10/10/2028) |
| Janvier à octobre 2028 | Passer à .NET 12 (voir « .NET ») |

Publier plus vite, avec l'accord de l'auteur : un défaut grave, une faille, ou un correctif de .NET qui touche ce que MAUS utilise (WPF, Windows Desktop, lecture de JSON, de XML, d'images, d'archives ou des journaux). Un correctif qui ne vise qu'ASP.NET Core, Linux ou QUIC attend la version suivante. Un doute : demande à l'auteur.

**Pas de ticket le 3 ?** GitHub lance parfois ses tâches planifiées avec presque un jour de retard (en décembre 2026, le ticket est arrivé le 2). Après 60 jours sans activité, il les coupe : onglet « Actions » du dépôt, « Enable workflow », pour « Rappel du catalogue des pilotes » et pour CodeQL. Pas de bouton « Enable workflow » : « Run workflow » ouvre le ticket.

## Le mois

1. **Pilotes** : `src/Maus.Core/Catalog/m09-gpu-drivers.json`. Seules les pages d'AMD demandent un vrai navigateur. Le ticket donne aussi l'adresse du service de recherche de NVIDIA (non documentée : si elle se tait, la page ordinaire).
   - NVIDIA : https://www.nvidia.com/fr-fr/drivers/ (trois pilotes, chacun avec son numéro et sa date : les séries récentes ; la série 10 ; les Quadro M, P et GV).
   - AMD : https://www.amd.com/fr/support/download/drivers.html (la version « Recommended », pas « Optional »).
   - Intel : les adresses `downloadUrl` du catalogue.
   - Change la version, sa date et le commentaire des sources. `checkedOn` seulement si **toutes** les branches ont été lues.
   - Aucun essai à toucher. Une carte change de branche chez son fabricant : adapte aussi `GpuParsersTests`.
2. **Windows** : https://learn.microsoft.com/en-us/windows/release-health/windows11-release-information. Compare avec `m03-windows-lifecycle.json`, change `reviewed`. Les dates et la dernière build sont aussi dans `WindowsUpdateModuleTests` : change les deux ensemble. Ouvre aussi les pages `knownIssues` du catalogue : si Microsoft renvoie vers la page générale, retire ce champ de la version concernée. Trois pages sont aussi écrites dans un essai : la 26H2 et la 23H2 dans `UpdatePagesTests`, la 25H2 dans `FollowCrashTimelineTests`. Pour l'une d'elles, corrige aussi l'essai : MAUS ouvre alors la page générale.
3. **.NET** : https://raw.githubusercontent.com/dotnet/core/main/release-notes/releases-index.json, bloc `"channel-version": "10.0"`. Le ticket recopie, sans conclure, les lignes « CVE- » des versions sorties jusqu'à son jour : regarde aussi celles sorties depuis, et trie comme ci-dessus. MAUS se fabrique toujours sur GitHub, qui prend le dernier .NET 10.
4. **Annonces de Windows** : fonctions abandonnées (https://learn.microsoft.com/en-us/windows/whats-new/deprecated-features) et retirées (https://learn.microsoft.com/en-us/windows/whats-new/removed-features), puis problèmes connus de la version en cours (https://learn.microsoft.com/en-us/windows/release-health/). MAUS en conseille-t-il encore une ? Cherche dans `src` chaque nom ajouté depuis le dernier ticket. N'ajoute à MAUS qu'une explication qui restera vraie, lue chez Microsoft.
5. **Outils** : Inno Setup, PresentMon, modules et pilote PawnIO (adresses dans le ticket). Note la dernière version ; ne change que pour une faille ou un défaut qui touche MAUS, avec l'accord de l'auteur, et refais les empreintes. Dependabot ne les suit pas.
6. **Signalements** : les tickets ouverts par les utilisateurs, et l'onglet « Security and quality » du dépôt.
7. Du nouveau : prépare une version, puis demande l'accord. Ferme le ticket une fois tout fait : ouvert, la liste du mois suivant s'y ajoute en commentaire.

Pour lire le texte d'un mois sans toucher aux tickets : onglet « Actions », « Rappel du catalogue des pilotes », « Run workflow », champ « mois » (01 à 12). Il s'écrit dans le résumé du travail.

## Les listes et leur dernière lecture (au 01/01/2027)

Toutes sont dans `src/Maus.Core/Catalog`. Mets à jour ce tableau quand tu en relis une.

| Fichier | Contenu | Dernière lecture |
|---|---|---|
| `m09-gpu-drivers.json` | Pilotes graphiques | 01/01/2027 (`checkedOn`) |
| `m03-windows-lifecycle.json` | Fins de maintenance de Windows 11 | 22/12/2026 (`reviewed`) |
| `m12-startup-catalog.json` | Programmes au démarrage | sources du 22/12/2026 |
| `processes.json` | Processus connus | en partie, 22/12/2026 |
| `hw-safety-limits.json` | Limites de température et de tension | 25/09/2026 ; Ryzen relus le 31/10 et le 22/12/2026 |
| `gpu-reference-power.json` | Puissance des cartes graphiques | 25/11/2026 (`checkedOn`) |
| `intel-memory-controller.json` | Lecture de la mémoire, Intel | date non notée partout ; source écrite pour chaque champ |
| `Workshop/Memory/DramChipCatalog.cs` (hors du dossier `Catalog`) | Puces de mémoire DDR3, DDR4 et DDR5 | 27/12/2026 |
| `m01-audit-rules.json`, `m04-privacy-rules.json`, `m06-visual-rules.json`, `m08-bios-vendors.json` | Règles de registre, sites des fabricants | date non notée |

## Vérifier les liens (chaque trimestre)

Dans Git Bash, à la racine du dépôt. Compte trois minutes : la commande demande une centaine de pages, une par une.

```bash
grep -rhoE 'https://[^][ "<>«»(){}\\,;…]+' src --include=*.cs --include=*.json --include=*.xaml --exclude-dir=i18n --exclude-dir=obj --exclude-dir=bin |
  sed 's/[.:]*$//' | sort -u | while read -r depart; do
    curl -sL -o /dev/null -m 30 -w "%{http_code} $depart -> %{url_effective}\n" "$depart"
  done > ../liens.txt
sed 's#/en-us/#/#g' ../liens.txt | awk '$1 != 200 || length($4) < length($2)'
```

La dernière ligne ne montre que ce qui est à lire :

- **404** : la page a disparu. Cherche la nouvelle sur le même site, et relis-la.
- **200, mais une arrivée plus courte que le départ** : lis la page. Soit elle a seulement changé d'adresse (fréquent chez Microsoft), soit elle n'existe plus et le site renvoie vers une page générale.
- **Une adresse avec `#`** : l'arrivée perd toujours ce qui suit. Vérifie que le titre visé existe encore dans la page.
- **403 ou 000** : le site refuse les robots (AMD, Acer, Dell, Gigabyte, HP, Lenovo, MSI…). Ouvre l'adresse à la main. Ce n'est pas un lien mort.
- Connus, rien à faire : les moteurs de recherche (`…?q=`, adresse complétée par MAUS), le lien « détail » du Store, et la page de la RTX 2080 Ti, qui renvoie vers la série 20 depuis le 22/12/2026. Garde sa puissance de 250 W, lue avant.

Une page déplacée se relit avant d'être remplacée : la valeur que MAUS en tire a pu changer.

## Un nouveau processeur

Rien ne presse : un processeur absent des listes s'affiche « inconnu », et MAUS renvoie vers CPU-Z. Une mauvaise valeur serait pire.

**Intel, lecture de la mémoire** : `src/Maus.Core/Catalog/intel-memory-controller.json`

1. Le modèle est-il lu par le module PawnIO ? Cherche `get_code_name` dans `IntelMCHBAR.p` (https://github.com/namazso/PawnIO.Modules). Absent : arrête-toi, on ne peut rien lire.
2. Trouve chaque registre dans une source publiée, et cite-la dans le champ. Une seule source : `"confidence": "single"`. Deux sources en désaccord : n'écris pas le champ.
3. Laisse `verifiedOnHardware` à `false`. Il passe à `true` après une comparaison avec CPU-Z sur un vrai PC.
4. Essais : `IntelMemoryControllerTests`.

**AMD, lecture de la mémoire** : `src/Maus.Core/Workshop/Memory/ZenMemoryController.cs`

1. Source : https://github.com/irusanov/ZenStates-Core, fichiers `PowerTable.cs` et `Ddr5Timings.cs`.
2. Recopie la ligne de la version de table, dans le même ordre de colonnes, et note la date du relevé.
3. La source dit « à vérifier », « candidat » ou « copié » : marque la ligne `ToCheck`.
4. Pas de position publiée : pas de ligne.
5. Essais : `MemoryDetailsTests`.

**Puces de mémoire** : `src/Maus.Core/Workshop/Memory/DramChipCatalog.cs`

1. Une ligne par puce : type, fabricant, capacité en gigabits, révision, note, résultat, source. La liste va de la meilleure à la moins bonne.
2. Une puce n'entre que si une source publiée dit qu'elle existe. « Présumée » ou « supposée » : pas de ligne.
3. La note suit les règles écrites en tête du fichier. Pas d'essai publié : `Unrated` (« non connue »). Jamais de note au jugé ni de chiffre sans source.
4. Mets à jour les nombres écrits dans `CHANGELOG.md` et `README.md`.
5. Essais : `DramChipTests`.

**Températures** : `src/Maus.Core/Catalog/hw-safety-limits.json`

1. AMD : tableau https://www.amd.com/en/products/specifications/processors.html, colonne de la température maximale.
2. Un Ryzen porte toujours `"heldAtLimit": true`. Mets `heldByDesign` seulement si AMD l'écrit pour ce modèle.
3. Essais : `ThermalWatchdogTests` et `CatalogFilesTests`.

**Modules PawnIO** (`src/Maus.Core/Workshop/Memory/PawnIo/*.bin`) : ne les change que si un processeur le demande, et avec l'accord de l'auteur. Lis avant ce que la nouvelle version sait écrire, puis mets à jour `docs/store-security-design.md` et les empreintes de `THIRD-PARTY-NOTICES.md` : l'essai `The_pawnio_modules_shipped_match_the_notices` tombe tant que les deux ne concordent pas. Au 22/12/2026, entre la 0.2.11 livrée et la 0.2.12, seul IntelMSR change, et il y gagne des écritures : rien ne presse.

## Une nouvelle carte graphique

Attends la fiche du fabricant. Cinq endroits :

1. `m09-gpu-drivers.json` : `namePattern`, la branche de pilotes.
2. Même fichier : `resizableBarCapable`.
3. Même fichier : `frameGenerationPattern`.
4. `gpu-reference-power.json` : la puissance, avec l'adresse de la page et sa date.
5. `GpuParsersTests` : le nom exact de la carte. Compare avec https://pci-ids.ucw.cz/v2.2/pci.ids.

**Le guide de réglage** : `src/Maus.App/ViewModels/Workshop/GpuTuningViewModel.cs` (sources dans `THIRD-PARTY-NOTICES.md`). À relire quand une génération sort : les cartes citées (GTX 900 à RTX 5000, Radeon), et ce que la partie cachée dit du BIOS des cartes NVIDIA et de MorePowerTool. Une information sans source sûre s'écrit « MAUS n'a trouvé aucune information sûre ». Ne jamais y mettre de fichier, de lien ni de mode d'emploi pour changer un BIOS, et garder les deux cases à cocher.

## Une nouvelle version de Windows 11 (chaque automne)

1. Attends la sortie officielle.
2. Ajoute-la en tête de `m03-windows-lifecycle.json` : numéro de build, version, date de sortie (`released`), deux dates de fin, et sa page de problèmes connus (`knownIssues`), de la forme `https://learn.microsoft.com/windows/release-health/status-windows-11-26h2`, avec le nom de la version en minuscules. Ouvre cette page avant de l'écrire. Sans ce champ, l'essai `The_newest_versions_of_the_catalog_have_their_page` échoue. Recopie les dates : ce sont d'habitude des deuxièmes mardis. Une version livrée seulement sur des PC neufs, comme la 26H1, porte aussi `"newDevicesOnly": true` : sinon, MAUS la conseille à tous.
3. Relis `enablementPackage`, `enablementTarget` et `enablementMinimumUbr` des **anciennes** versions (la 24H2 et la 25H2 au 22/12/2026) :
   - Microsoft publie un paquet d'activation vers la nouvelle version : change les trois champs des versions qu'il accepte, retire-les des autres.
   - Aucun paquet vers la nouvelle version : retire ces trois champs partout. Sinon, MAUS continue de conseiller l'ancienne version.
   - Une version réservée aux PC neufs ne change rien à ces champs.
4. Des essais de `WindowsUpdateModuleTests` tombent : ils nomment l'ancienne version. C'est normal. Relis la page de Microsoft, puis corrige l'essai, pas la liste. Plus aucun paquet dans la liste : `Enablement_package_leads_to_the_newest_version_offered_to_existing_pcs` tombe sur `Assert.NotEmpty`. Retire cette ligne de l'essai, garde les autres, et ne remets pas l'ancien paquet.
5. Dans Windows Sandbox, relis les dix services de `DefaultServiceStart` (`src/Maus.Core/Modules/M01Audit/RiskyChangesAuditModule.Fixes.cs`), et les réglages des Modules 1, 4 et 6 : leur valeur par défaut a pu changer.
6. Relis les noms de Windows que MAUS cite (pages de Paramètres, boutons), en français puis dans les quatre langues.

## .NET

- .NET 10 est corrigé jusqu'au **14/11/2028**. .NET 11 s'arrête **le même jour** : le sauter. Passer à .NET 12 entre janvier et octobre 2028 (dates lues le 22/12/2026 dans `releases-index.json` ; à relire).
- La version est écrite dans `global.json`, dans huit projets (`net10.0-windows…` : `src/Maus.Core`, `Maus.App`, `Maus.Bench`, `Maus.Cli`, les trois de `tests` et `tools/ShaderPack`), dans `installer/msix/msix-tools.csproj`, dans `dotnet-version` de `build-installer.yml`, `build-msix.yml`, `codeql.yml` et `tests.yml`, et dans les commandes des `PLAN.md` de `src/Maus.Bench/Scenes`.
- Suis dans l'ordre la marche à suivre écrite en tête de `Directory.Build.props` : elle ajoute la bibliothèque graphique du benchmark, ses scores de référence, les pages à regarder et les documents à changer. Après le changement : `dotnet restore Maus.slnx --force-evaluate`, puis `dotnet restore installer/msix/msix-tools.csproj --force-evaluate` (ce projet n'est pas dans la solution), contrôle complet, puis essai de l'installateur sur un PC propre. Le travail « essai » du workflow « Installateur » installe et ouvre déjà MAUS sur une machine de GitHub, mais il ne prouve que l'écran de bienvenue, sur Windows Server.
- `BenchmarkFreezeTests` échoue aussi, exprès : les tests du processeur du benchmark vont à la vitesse de .NET. Remesure leurs trois références, décide avec l'auteur d'une nouvelle édition ([guide](guides/benchmark.md)), puis écris la nouvelle version dans l'essai.

## Le reste, chaque trimestre

- **Mémoire** : du nouveau dans `PowerTable.cs` et `Ddr5Timings.cs` de ZenStates-Core, ou dans `get_code_name` de `IntelMCHBAR.p` ? Note-le, n'agis que pour un processeur demandé.
- **Processeurs AMD** : relis dans le tableau d'AMD ceux qui portent `heldAtLimit`.
- **Intel** : dernier microcode conseillé pour les 13e et 14e générations, https://www.intel.com/content/www/us/en/support/articles/000102331/processors.html (0x12F au 22/12/2026).
- **LibreHardwareMonitorLib** : reste en 0.9.6. La suite embarque un pilote Windows : en changer est une décision de l'auteur.
- **Chiffres du matériel** : températures et tensions (`hw-safety-limits.json`, source dans chaque entrée), vitesses de mémoire (`MemorySpeeds.cs`, normes JEDEC JESD79-3, -4 et -5), prises d'écran (`DisplayModule.cs`), Intel XTU. Sans le texte officiel lu dans un vrai navigateur, ne change rien.
- **Dependabot** : ses règles sont dans `.github/dependabot.yml`. Une demande se vérifie par le contrôle complet, jamais fusionnée d'office.
