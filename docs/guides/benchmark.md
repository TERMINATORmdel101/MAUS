# Travailler sur le benchmark

Pour l'IA (ou la personne) qui reprend MAUS. Le dessin est dans `src/Maus.Bench`, les points et l'historique dans `src/Maus.Core/Workshop/Benchmark`, la page dans l'Atelier (`WorkshopViewModel.Benchmark.cs`).

## Ce qu'il ne faut pas faire

- Lancer une passe en plein écran sans l'accord du porteur : elle prend tout l'écran et occupe la carte pendant plusieurs minutes. Dis avant combien de temps elle dure.
- Écrire une référence inventée ou calculée. Une référence est une mesure faite sur la machine de référence, sinon la scène n'a pas de points.
- Changer une scène notée, une référence ou une durée sans changer d'édition : les anciens points se compareraient aux nouveaux. Un essai le voit, sauf dans le C# des scènes (« Geler », plus bas).
- Se servir de la vraie carte graphique dans un essai : `GraphicsCardAccess` la refuse. Dessine avec `Warp` (`tests/Maus.Core.Tests/Workshop/Warp.cs`, rendu logiciel de Windows), en petites tailles.

## Voir une scène sans plein écran

`maus --benchmark --capture DOSSIER --scene terre --times 5,30` écrit deux images dans le dossier, sans ouvrir de fenêtre.

- `--card AMD` ou `--card warp` choisit la carte. Cette option n'existe qu'avec `--capture`.
- `--resolution 720p` donne le mode léger, celui des cartes intégrées.
- Avant : regarde que la carte est libre (aucun jeu ouvert).

## Quelle suite est livrée

Une seule ligne le dit : `BenchmarkSuite.Chosen`, dans `BenchmarkSuite.cs`. `Former` est l'édition 4, `New` l'édition 5 : ce nombre est écrit au début de chaque suite, et `BenchmarkScoring.CurrentEdition` le suit. La page, la passe, les points et la durée annoncée la suivent.

Une scène neuve reste dans `BenchReference.Provisional` (`BenchmarkRunner.cs`) tant qu'elle n'a pas ses quatre mesures : 720p, 1080p, 1440p et 4K. Tant qu'elle y est, `BenchmarkSuiteTests` refuse de livrer une suite qui la note.

## Geler

`BenchmarkFreezeTests` compare les tests notés (ordre, durées, références), la formule des points, les shaders, leur compilation et les tests du processeur à un tableau, `tests/Maus.Core.Tests/Workshop/benchmark-gele.txt`. Le jour du gel, ce tableau se refait d'un seul geste :

1. Finis d'abord le reste : plus aucune retouche des scènes, `Chosen` sur la suite livrée, ses références mesurées dans les quatre tables de `BenchReference`, aucun de ses tests dans `Provisional`. `BenchmarkSuiteTests` doit être vert.
2. Dans PowerShell, à la racine du dépôt :

   ```powershell
   $env:MAUS_NOTER_GEL='1'; dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~BenchmarkFreezeTests"; $env:MAUS_NOTER_GEL=$null
   ```

   Arrêtée en plein milieu, elle laisse sa variable en place : ferme alors cette fenêtre, sinon chaque essai y referait le tableau sans rien dire.

3. Relis `git diff tests/Maus.Core.Tests/Workshop/benchmark-gele.txt` : la première ligne donne l'édition livrée, puis chaque ligne « test » sa durée et ses quatre références, sans aucun 0. Enregistre le tableau dans le même commit que les références.

Après ce jour, un échec de cet essai veut dire que les anciens points ne se comparent peut-être plus. Son message donne les deux cas et les lignes à recopier. Tranche avant de relancer la commande : elle rend l'essai vert dans les deux cas. Une nouvelle édition demande l'accord de l'auteur, un nouveau numéro dans `BenchmarkSuite.cs`, des références remesurées, puis ce même geste.

L'essai ne voit ni le C# des scènes et de la mesure, ni une image remplacée dans le dépôt : relis-les à la main.

## Ajouter une scène, ou un test

1. Sa fiche dans `BenchmarkSuite.cs`, en démonstration d'abord (`State = BenchmarkItemState.Demonstration`).
2. Une scène : sa classe dans `src/Maus.Bench/Scenes`, et sa ligne dans `AllScenes` (`BenchmarkProgram.cs`). Un calcul du processeur : sa classe dans `src/Maus.Bench/Cpu`, et sa place dans `CreateCpuTests` (même fichier).
3. Ses textes dans `BenchmarkTexts` et `ShareCard` (celui de `src/Maus.Bench`), puis les traductions.
4. Lance `dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~BenchmarkSuiteTests"` : il nomme ce qui manque. La liste des scènes, leur nombre, les éditions et la durée annoncée y sont écrits : mets-les à jour.

Une scène prépare ses données dans `Load`, à l'intérieur d'une image. Rien de long ailleurs : le temps passé serait compté dans la mesure.

## Shaders (`src/Maus.Bench/Shaders`)

- Ils sont compilés en fabriquant MAUS par `tools/ShaderPack`, et gardés dans `src/Maus.Bench/obj/dxbc`. La première fois prend plusieurs minutes ; ensuite, seuls les shaders changés sont refaits.
- Un nouveau point d'entrée (modèle 5.0) demande une ligne dans `Gpu/ShaderManifest.cs`. `ShaderManifestTests` donne celles qui manquent et celles qui ne servent plus.
- Une scène neuve range les siens dans `Scenes/<Nom>/Shaders`. Ce dossier demande ses lignes `EmbeddedResource` dans `Maus.Bench.csproj` (`*.hlsl`, et `*.hlsli` s'il y en a).
- En HLSL 2018, `a ? b : c` calcule b **et** c : pour éviter un calcul, écris un `if`.

## Images, modèles et relief

- Ce sont des fichiers, copiés dans `Assets`, à côté de `MAUS.exe`. MAUS n'emploie que ceux de sa liste, avec leur empreinte ; `Render/SceneFiles.cs` les contrôle avant la passe.
- Nouvelle image : son dossier est dans `Maus.Bench.csproj`, sur une ligne qui porte `SceneFile="true"`, et son nom dans `Files` de la scène. `SceneFilesTests` dit ce qui manque ou ce qui est de trop, et la publication échoue sur un oubli.
- Image retirée ou renommée : l'ancienne reste chez les personnes qui mettent MAUS à jour. Écris-la, par son nom, dans `[InstallDelete]` de `installer/MAUS.iss` (`Type: files`). Jamais un dossier entier : il peut contenir des fichiers de la personne, et `SceneFilesTests` le refuse.
- Licence libre seulement (domaine public ou CC0), sans marque ni texte dans l'image. Auteur, adresse et taille vont dans `THIRD-PARTY-NOTICES.md`.

## Codes de sortie

| Code | Ce qui s'est passé |
|---|---|
| 0 | la passe est finie, ou arrêtée par la personne |
| 2 | une option de la commande est refusée |
| 3 | la carte a cessé de répondre |
| 4 | une autre panne (DirectX, Windows) |
| 5 | arrêt de sécurité (température) |
| 6 | le PC s'est arrêté pendant la mesure (mise en veille) |
| 7 | aucune carte graphique utilisable |
| 8 | une image des scènes manque, est abîmée ou illisible |
| 9 | la mémoire est pleine, avant ou pendant la passe |

Un nouveau code demande sa phrase dans `WorkshopViewModel.EndText` et sa ligne dans `BenchmarkDetailTests`.
