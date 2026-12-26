# Ville sous la pluie, la nuit : note technique

Benchmark 2.0, 96 s. Au catalogue (`BenchmarkSuite`) : en démonstration, sans score, dans la suite livrée (`Former`) ; notée dans la suite
nouvelle (`New`), avec une référence encore provisoire ; ou seule, par `--scene ville`. Dans les deux suites, elle est la dernière des
scènes : c'est la plus lourde, et une mémoire pleine arrête la passe. Murs, métaux et sols partent de seize matières photographiées (CC0,
`Assets/`, 34 Mo) ; tout le reste est calculé, au chargement ou dans les shaders. Longueurs en mètres.

Cette note porte aussi les **règles** et les **options de capture** communes aux six scènes du Benchmark 2.0 : ville, trou noir, Terre,
désert, montagne et gouttes. « (test) » : un essai automatique vérifie la phrase. « Leçons » dit ce qui a été essayé et ne marche pas.

## Ce que la scène montre

Un lent plan à hauteur d'épaule, sous une grosse averse : environ 127 m en 96 s, sans coupe.

| Temps | Image |
|---|---|
| 0 à 32 s | La rue, depuis la chaussée ; le trottoir aux enseignes remplit la gauche de l'image |
| 32 à 48 s | La caméra traverse la chaussée en biais, vers ce trottoir |
| 48 à 72 s | Le trottoir, sous trois enseignes en drapeau ; un distributeur de boissons au bord du cadre |
| 72 à 88 s | Le coin, en un seul panoramique, et l'entrée de la ruelle |
| 88 à 96 s | La ruelle, étroite et sombre |

- **Rien de faux à l'image** : aucune marque réelle, ni personnage, ni silhouette, ni voiture garée ou détaillée. Textes et motifs des
  enseignes et des déchets sont inventés, en français, japonais ou anglais simples. La vie de la rue vient des feux de voitures lointains et
  flous, et des faisceaux de leurs phares (`VilleTraffic`).
- **Une ville usée** : chaque immeuble a son mur et son âge, chaque métal sa rouille ; la chaussée et le trottoir ont des trous pleins
  d'eau, des dalles cassées et des déchets. L'usure suit une cause : l'eau, le passage, le pied d'un mur, une descente d'eau.
- **Des reflets partout où c'est mouillé**, par des rayons lancés dans la vraie rue avec les unités de calcul ordinaires de la carte : ni
  DXR, ni unité dédiée, donc le même travail sur toutes les cartes.
- **Un seul lieu fictif**, à la palette dominée par le blanc chaud (60 % des enseignes), pas une rue toute en néons.
- **Tout dépend du temps seul** : caméra, pluie, vent, lumières, exposition. Rien ne suit la vitesse du PC : mêmes images partout, et une
  capture peut sauter d'un instant à l'autre. Seul le tirage du bruit (rayons, ombres douces, marche dans l'air) suit le rang de l'image
  (`FrameIndex`), pour que l'anticrénelage et l'historique de l'air en réunissent plusieurs.
- **Coût visé** : 50 à 75 ms de carte par image (13 à 20 images/s) sur RTX 2080 Ti en 1440p, par un surcoût qui se voit, jamais une charge
  factice ; au-delà, alléger. Autres plafonds : 3 Go de mémoire vidéo en 1440p, 8 millions de triangles par vue, 20 s de chargement. Le mode
  léger vise les cartes intégrées.

## Règles

Communes aux six scènes du Benchmark 2.0 :

- Ces scènes ne changent rien aux autres : ni leur image, ni leurs références, ni leurs scores. La ville, la Terre et la montagne sont au
  catalogue (`BenchmarkSuite`) ; le trou noir, le désert et les gouttes ne viennent que par leur nom (`--scene`).
- `T(` dans leurs dossiers : seulement le titre et le sous-titre d'une scène du catalogue, avec leurs quatre traductions, et le pourcentage
  `T("{0} %")`, qu'un essai impose. Pas d'`unsafe` (test).
- Nom de shader unique dans tout le benchmark : les fichiers sont embarqués à plat (`ville_<module>_xxx.hlsl`). Un bloc de constantes a le
  même ordre de champs en C# et en HLSL.
- Tout fichier repris est libre (CC0 ou domaine public) et noté dans `THIRD-PARTY-NOTICES.md`. Calculer de préférence : les images de la
  ville, de la Terre et de la montagne pèsent déjà 84 Mo.
- Limites de l'interface de la carte : seuls les tampons s'écrivent en calcul (u0 à u7), pas les textures ; une texture s'envoie au
  chargement, pas pendant une image ; deux blocs de constantes de 4 Ko ; seize places de lecture (t0 à t15) ; huit images de sortie ; ni
  texture 3D, ni dessin indirect, ni stencil ; modèle 5.0, pour que Direct3D 11 et 12 marchent tous les deux.
- Une commande trop longue fait arrêter la carte par Windows : `cmd.Flush()` entre les gros envois, `DrawFullscreenInBands` en plein écran.
- Un rendu se juge sur une capture regardée en pleine taille : une image réduite fabrique des halos « en escalier » qui ne sont pas dans le
  rendu.

Propres à la ville :

- **Un module qui appelle un `Mat*` ou `KitMaterial` pose la banque des matières** : `VilleMaterialBank.Acquire` dans `Load`, `Bind` avant
  de dessiner, `Dispose` à la fin. Sans elle, il lit des textures vides, sans aucune erreur.
- **Une matière sert à l'image et aux rayons** : `MatGrad`, `MatWidth` et les fonctions `Mat…At` à la place de `ddx`, `ddy`, `fwidth` et
  `Sample`, qui n'existent pas dans un calcul. Sous `MAUS_RAYS`, la taille du pixel est `MatRayFootprint` et il n'y a pas de relief creusé.
- **Un module ne recopie jamais la place d'un autre** : les trous se lisent dans `VilleGroundDamage.Holes`, ce qui est posé dans la ruelle
  dans `VilleAlley.Clutter`. Déplacer l'un ne doit pas laisser l'autre en l'air.
- L'eau du sol se lit seulement par `ville_water.hlsli` ; la place d'une enseigne, par `HalfExtents` ; sa lumière, par
  `VilleLightList.LitSigns` et `VilleSignFlicker`, dans la rue comme dans la brume et la pluie : sinon une enseigne éteinte éclaire encore
  l'air.
- **Calcul à plusieurs fils** : pendant les images, `VilleCpuPool.Run` seulement ; jamais `Task`, `ThreadPool` ni `Parallel.For`. Au
  chargement, `Parallel.For`, ou la file de `VilleMaterialBank` pour une texture longue : elle se calcule sur ses propres fils, au dernier
  rang, pendant que les modules se chargent. `Task` n'y sert qu'à cette file et à demander les shaders des rayons tous à la fois.

## Compiler et regarder

```
dotnet build src/Maus.Cli/Maus.Cli.csproj -c Release
cd src/Maus.Cli/bin/Release/net10.0-windows10.0.22621.0
.\maus.exe --benchmark --scene ville --capture DOSSIER --times 5,30,60,90 --resolution 1440p --size 2560x1440 --lang fr
```

- **Jamais le plein écran pour un simple essai** : il bloque le PC. `--capture` rend sans fenêtre et écrit des PNG
  (`{scène}-{api}-{temps}.png`, temps arrondi à la seconde : deux instants de la même seconde s'écrasent). Elle est refusée avec les droits
  administrateur ou avec `--output`.
- `--times 5,30` : instants. `--size LxH` : taille. `--resolution 720p|1080p|1440p|4k` (1080p par défaut ; moins de 1 080 lignes = mode
  léger, `MAUS_LIGHT` dans les shaders). `--api d3d11|d3d12` (d3d12 par défaut). `--card NOM` : carte à employer, en capture seulement ;
  `--card warp` = rendu logiciel, sans carte. `--lang`, `--duration-scale X`, `--raytracing off`, `--only gpu|cpu|demo`.
- `--sequence N` : N images de suite à chaque instant, à 1/60 s l'une de l'autre, dans le même historique (`-000`, `-001`…) : c'est ainsi
  qu'on voit un scintillement.
- `--camera x,y,z,cibleX,cibleY,cibleZ[,champ]` impose une caméra, sans flou d'objectif ; champ de 60° par défaut.
- Chaque image vient après 16 images de préchauffage, soit un quart de seconde de simulation. Le temps affiché est la médiane de 11 images,
  chacune attendue jusqu'à la fin de la carte.
- En capture, chaque image attend le pas exact du processeur : mêmes fichiers d'un lancement à l'autre avec la même liste d'instants, mais
  **le temps affiché compte cette attente**. Si la console écrit « partie sans son pas exact », refaire l'image, ne pas la juger.
- **Comparer deux captures** : toujours avec la même liste d'instants. L'eau et la brume partent de l'instant d'avant : deux listes
  différentes donnent jusqu'à 0,9 niveau d'écart moyen sur 255, sans rien d'autre de changé.
- **Coût d'un module** : comparer avec et sans lui, `attente` enlevée des deux côtés, processeur présent, plusieurs lancements alternés,
  rien d'autre sur la carte. Ne jamais enlever `processeur` pour cela : couronnes, champs d'eau et rides partiraient avec lui.
- **Une seule capture à la fois** sur un PC, pour les six scènes : un verrou (`VilleDevelopment.TakeCaptureTurn`) fait attendre les autres,
  et la console le dit. Après 10 minutes, la capture part quand même : ses temps sont alors sans valeur.
- **Shaders compilés en fabriquant MAUS** (`tools/ShaderPack`, liste dans `Gpu/ShaderManifest.cs`) : une erreur HLSL arrête la compilation
  et donne le fichier et le point d'entrée. Un shader est refait dès que son texte change, commentaires et fichiers inclus compris : toucher
  un fichier commun de la ville coûte plusieurs minutes. Un nouveau point d'entrée s'ajoute à la liste ; oublié, il est compilé au lancement
  et noté au journal, et `ShaderManifestTests` le dit. Refaire une capture après chaque changement, pour voir l'image.

## Réglages d'essai

Variables d'environnement, lues au lancement ; absentes, elles ne changent rien.

- `MAUS_VILLE_SANS=pluie,brume` enlève des modules : `rue`, `immeubles`, `mobilier`, `debris`, `enseignes`, `lumieres`, `ruelle`, `reflets`,
  `brume` (la lueur des enseignes part avec elle), `flou`, `pluie`, `film`, `processeur`. Aussi :
  - `miroir` : la passe 3 entière (mode léger) ; `volume` : la lumière volumique ; `vapeur` : les panaches ;
  - `attente` : capture sans attente du pas exact, pour le chronomètre seulement (images non reproductibles).
- `MAUS_VILLE_LUMIERES_SANS=douces,contact,cones` : ombres douces, ombres de contact, lampes de la ruelle dans sa pluie.
- `MAUS_VILLE_RAYONS=1`, `2` ou `4` : rayons par pixel (1 livré ; toujours 1 sur l'eau calme et les vitres propres).
- `MAUS_VILLE_RAYONS_SANS=sol,immeubles,mobilier,enseignes,ruelle,debris,rebond,reunion` : étapes des rayons retirées, pour les
  chronométrer. Les six premières sont l'éclairage d'une famille de points touchés ; `rebond`, le second rayon ; `reunion`, la lecture des
  voisins.
- `MAUS_VILLE_RAYONS_VUE=camera|boites|touche` remplace l'image, avec des pourcentages dans la console : `camera` compare les rayons de la
  caméra à la profondeur dessinée ; `boites` montre le nombre de nœuds de l'arbre lus ; `touche`, ce que touche le premier rayon.
- `MAUS_VILLE_PLUIE_SANS=stries,voiles,rideaux,couronnes,gouttelettes,anneaux,ruissellement`.
- `MAUS_VILLE_STATS=1` : au chargement, la taille de l'arbre des rayons et sa durée ; à la fin, pour les immeubles, le mobilier, les débris,
  les enseignes et la ruelle, le nombre de pièces, puis les triangles et les dessins de leur dernière vue.

**Mode léger** (`--resolution 720p`) :

- Aucun rayon : une image symétrique dans le sol, en demi-résolution, et une marche dans l'image (voir « Les reflets »).
- Ni lumière volumique, ni vapeur, ni ombres douces ou de contact, ni relief des surfaces, ni creux marchés dans le sol.
- Photos de 512 au lieu de 2048 ; 235 débris au lieu de 854 ; 27 500 gouttes au lieu de 396 500 ; 16 sources par case au plus, au lieu
  de 64.
- **Une autre rue** : le tirage n'y met qu'une enseigne par parcelle, ce qui décale tous les tirages suivants. Deux longues boutiques du
  trottoir filmé y sont toujours ouvertes (`AlwaysOpenLight`, test) : des armoires réfrigérées à z = 42, un restaurant à z = 115. Fermées,
  elles laissaient noir le bord de l'image. Les déchets les croient encore fermées, pour ne pas bouger.
- Même travail du processeur, donc même eau au sol.

## Route de rendu (`VilleRoute`)

| Passe | Interface | Rôle |
|---|---|---|
| 0 | | `SetInput` et `Acquire` : dernier résultat du processeur, sans attente pendant une mesure |
| 1 | `IVilleCompute` | `VilleWaterFields` envoie les champs d'eau, puis calculs des modules |
| 2 | `IVilleShadowSource`, `IVilleShadowCaster` | Une boucle par vue d'ombre |
| 3 | `IVilleMirrored` | Mode léger seulement. Image dans le sol (`Mirror`, `MirrorDepth`) : la ville symétrique par rapport à y = 0 |
| 3 bis | `IVilleMirroredResolve` | Mode léger seulement. Ciel et brume de cette image ; t8 = `MirrorDepth` |
| 3 ter | la route | Mode léger seulement. `VilleMirrorChain` : niveaux flous de `Mirror`, pour les vitres |
| 4 | `IVilleOpaque` | G-buffer : lumière propre, mouvement, albédo, normale, profondeur (`PackSurface`) |
| 5, 6, 7 | `IVilleResolve` | Dans cet ordre : lumières, ruelle (mode léger seulement), reflets (par rayons, sauf en mode léger), atmosphère. La lueur des enseignes est dessinée à la fin de la passe 7, par `VilleAtmosphere` |
| | | Anticrénelage temporel commun (`PostProcess`) |
| 8 | `IVilleGroundOverlay`, puis `IVilleOverlay` | L'eau au sol et sur les murs (`VilleRain`) ; puis flou de l'objectif, pluie, film : pas de traînée dans l'historique |
| | | Halo et image finale communs |

- **Modules**, dans l'ordre du tableau de `VilleScene.Load`, qui est aussi celui des appels dans une passe : `VilleStreet`,
  `VilleBuildings`, `VilleProps`, `VilleDebris`, `VilleSigns`, `VilleLighting`, `VilleAlley`, `VilleReflections`, `VilleAtmosphere`,
  `VilleLensBlur`, `VilleRain`, `VilleLensFilm`.
- **Géométrie des rayons** (`BuildRays`), une seule fois, après le `Load` de tous : les lots de pièces que chaque module montre par
  `IVilleTraced`. La copie en mémoire des autres lots est rendue.
- **Ajouter un module** : une classe qui porte `IVilleModule` et les interfaces des passes où elle dessine, inscrite dans ce tableau. La route
  la trouve d'après ses interfaces. Pour qu'il se reflète hors de l'image : `IVilleTraced`.
- **Une matière à lui, vue par un rayon** : une sorte de plus, en C# (`VilleRaySurface`, `VilleRaySort`, son cas dans `VilleRayGeometry`) et
  dans `ville_rays_list.hlsli` (`SORT_*`, `SORT_COUNT`), puis un `ville_rays_<nom>.hlsl` lancé par `VilleRayReflections.Shade`. Douze sortes
  servent (0 à 11) ; 14 est la dernière libre, car la place 15 du tampon des comptes sert aux seconds rebonds.
- La route pose la cible avant chaque passe et vide t0 à t13 après. Un module qui change de cible remet lui-même celle qui est attendue, et
  ne laisse pas de `SetStorageBuffer` en place.
- En passe 8, un module qui met ses propres constantes en b1 y remet `frame.Shared` ensuite : la route ne le fait pas. La profondeur est
  attachée à la cible : pour la lire en t8, la détacher d'abord (`SetRenderTarget(target)`).
- **Registres** : b0 `FrameConstants` ; b1 `VilleShared` (`Module0` à `Module3` par `SetModuleConstants`, juste avant de dessiner) ; t0 à t7
  au module (t2 à t7 à la banque des matières) ; t8 profondeur ; t9 sources, t10 zones, t11 sources par zone, t12 vues d'ombre (six lignes
  chacune), t13 atlas ; t14 grille d'eau, t15 ondulations. Dans les shaders de rayons, t0 est l'arbre avec ses triangles, et t8 la liste des
  points touchés pendant l'éclairage des familles.
- **G-buffer** : `Albedo` = racine carrée de l'albédo, rugosité ; `Normal` = normale octaédrique, mouillé, métal. La lumière propre va droit
  dans l'image HDR. Tout objet opaque écrit son mouvement. « Mouillé » : 0 sec, 0,3 à 0,6 film d'eau, 1 eau qui stagne. Sur le sol,
  « métal » ne veut pas dire métal : c'est la noirceur de l'eau d'un trou, que la passe 5 ne doit pas éclairer.
- Pipelines et formats en un seul endroit (`VilleLoad`). `Mirrored` écarte les faces avant (`CullMode.Front`) : le miroir retourne le sens des
  triangles.

## Le chargement (`VilleScene.Load`)

- **Le plus long se calcule à côté** du fil du rendu, dès le début : les textures des matières (`VilleMaterialBank`) et l'état établi de
  l'eau (`VilleCpuThread`). Les modules se chargent pendant ce temps.
- **Un seul fil envoie les textures à la carte**, celui du rendu : un calcul fini lui laisse son envoi. `VilleScene.Load` fait les envois
  prêts entre deux modules, puis attend le reste. Un module chargé seul finit la file dans `Bind`.
- **La file a ses propres fils** (`VilleLoadQueue`, 16 au plus), au dernier rang, puis au rang normal quand le rendu n'a plus qu'à attendre.
  Sur les fils partagés de .NET, les boucles des modules attendaient derrière elle.
- **Le programme passe un cran devant les autres** pendant le chargement et le départ (`VilleLoadRank`, test) ; un rang déjà choisi, comme
  celui d'une capture, reste. Le ramasse-miettes arrête tous les fils avant de travailler : quand un autre programme prend tous les cœurs,
  ceux d'un rang réduit n'en ont plus aucun pour s'arrêter, et le chargement prenait deux minutes au lieu de 8 s. Donc pas de fil sous le
  rang normal pendant un chargement sans `VilleLoadRank`. Désert, gouttes, montagne, Terre et trou noir ont aussi de tels fils : dans ce
  cas, les quitter peut prendre dix secondes (déduit du code, pas mesuré).
- **Six calculs tenus à la fois**, envoi en attente compris : une photo prend une centaine de Mo.
- **Shaders** : en Direct3D 12, `CreatePipeline` rend la main aussitôt et le pilote les finit tous ensemble, sur d'autres fils
  (`D3D12PipelineBuilds`). Un shader refusé par le pilote sort à la fin du chargement (`WaitIdle`) en Direct3D 12, à la création en
  Direct3D 11. Aucun ne se prépare pendant une mesure.
- Ce qui ne sert qu'au mode léger n'est créé que là.
- Les pas du processeur ne partent qu'à la fin (`HeldWorkload`) : le chargement n'entre pas dans leur bilan.
- Durées : « Mesures ».

## Répartition des fichiers

| Fichier | Rôle |
|---|---|
| `VilleScene.cs` | Modules, constantes de l'image, fil du processeur ; `VilleDevelopment` (essais, verrou) |
| `VilleRoute.cs`, `VilleContracts.cs` | Ordre des passes ; interfaces, `VilleShared`, `VilleFrame`, `VilleLoad` |
| `VilleTargets.cs`, `VilleMirrorChain.cs` | Cibles ; niveaux flous de l'image dans le sol (mode léger) |
| `VilleLayout.cs` | Plan commun : parcelles, enseignes, lampadaires, boutiques, distributeurs, lanternes |
| `VilleCamera.cs`, `VilleLook.cs` | Trajet, mise au point, météo (`VilleWeather`) ; exposition, étalonnage, film, flou de l'air |
| `VilleScans.cs`, `Assets/` | Seize matières photographiées, rangées en deux tableaux de textures |
| `VilleMaterialBake.cs`, `VilleMaterialBank.cs` | Textures des matières, calculées sur des fils à part pendant que les modules se chargent (`VilleLoadQueue`) ; posées en t2 à t7 |
| `VilleGroundDamage.cs`, `VilleGroundShape.cs` | Les trous ; la forme du sol, lue par la carte des dégâts **et** par l'eau du processeur |
| `VilleBoxBatch.cs`, `ville_boxes.hlsli` | Boîtes simples : ne servent plus qu'au sol |
| `Modules/VilleStreet` | Chaussée, trottoirs, marquages (`ville_street.hlsl`) |
| `Modules/VilleKit`, `VilleBuildings`, `VilleBuildingParts` | Pièces par instances et numéros de matière ; façades |
| `Modules/VilleProps`, `VillePropMeshes` | Mobilier : lampadaires, bordures, plaques d'égout et avaloirs, distributeurs, poteaux, lanternes, vélos garés… |
| `Modules/VilleDebris`, `VilleDebrisMeshes` | Déchets et débris : où ils se posent, leurs formes (`ville_debris.hlsl`, matières dans `.hlsli`) |
| `Modules/VilleSigns`, `VilleSignDesign`, `VilleSignFont` | Enseignes : pièces et lueur (`Halos`), dessin et textes, police tracée trait par trait |
| `Modules/VilleLighting`, `VilleTraffic` | Sources, zones, ombres ; feux et phares des voitures |
| `Modules/VilleAlley`, `VilleAlleyBuilder`, `VilleAlleyMeshes`, `VilleAlleySigns` | Ruelle : module, ce qu'elle contient, formes, enseignes |
| `Modules/VilleAlleyBacking` | Trois plans noirs derrière les murs de la ruelle : ce qu'ils cachent n'est plus calculé |
| `Modules/VilleReflections`, `VilleMirrorReflections` | Reflets : aiguillage et petites sources vives ; image dans le sol du mode léger |
| `Rays/VilleRayGeometry`, `VilleRayTree`, `VilleRayScene`, `VilleRayReflections` | Rayons : géométrie aplatie, arbre de boîtes, tampon, passes |
| `Modules/VilleAtmosphere`, `VilleBlueNoise` | Ciel, brume, vapeur, lueur des enseignes ; bruit bleu, qui décale la marche dans l'air |
| `Modules/VilleRain`, `VilleRainAssets` | Pluie ; abris, rideaux d'eau, gouttes des bords, lumière dans l'air |
| `Modules/VilleLensBlur`, `VilleLensFilm` | Flou de l'objectif et de l'air, objets proches et flous posés à part ; voile, reflets internes, grain, netteté |
| `Cpu/VilleCpuThread`, `VilleCpuExchange`, `VilleCpuLoad` | Fil, échange de trois tampons, bilan |
| `Cpu/VilleCpuWorkload`, `VilleCpuWater`, `VilleCpuRain`, `VilleCpuNoise` | Eau de la rue, gouttes et ondes ; tirages reproductibles |
| `Cpu/VilleCpuFrame`, `VilleWaterFields` | Résultat publié et ses tailles (`VilleWaterSpec`) ; envoi à la carte |
| `Shaders/` | 64 fichiers `ville_*`, au nom de leur module ; communs : `common`, `kit`, `lights`, `materials`, `water` |
| `Shaders/`, matières | `scans` (photos), `walls`, `metals`, `wet` (eau sur ce qui est debout), `ground*` (sol), `goods` (bois, plastique, autocollants), `diner` et `rooms` (intérieurs) |
| `Shaders/ville_rays*`, lancers | `ville_rays.hlsli` (marche dans l'arbre, sol en plans) ; `surface` (qui réfléchit, lobe, tirage), `trace`, `bounce`, `follow` ; `sort` et `list` (tri) |
| `Shaders/ville_rays*`, suite | `shade` et un fichier par famille de matières (éclairage) ; `resolve` (voisins, pose) ; `view` (vue d'essai, hors de `ShaderManifest` exprès) |

- Tests : `tests/Maus.Core.Tests/Workshop/Ville*Tests.cs`. Ils tiennent les valeurs écrites deux fois, en C# et en HLSL (grilles, matières,
  clignotement, ruelle), le trajet, le plan, l'eau et le fil du processeur, les murs, les déchets, l'arbre des rayons, leur marche dans les
  shaders comparée à celle du C# (Direct3D 11 et 12), la vapeur, les voiles de pluie, l'objectif, le chargement.
- **D'autres scènes du Benchmark 2.0 se servent de ce code** : un changement les touche aussi. Il s'agit de `VilleDevelopment`,
  `VilleCpuPool`, `VilleCpuExchange<T>`, `VilleCpuThread.DefaultWorkers`, `VilleCpuClock`, `VilleCpuLoad`, `VilleKeys`, `FilmLook`,
  `ville_lens_film.hlsl` et, pour le désert, `VilleCpuView`, `VilleCpuReport`, `LensLook`, `ville_lens_blur.hlsl` et
  `VilleAtmosphere.NoiseTile`. La montagne ne prend que `VilleDevelopment` et `VilleCpuThread.DefaultWorkers`.

## Pour ajouter quelque chose

Les règles sont dans la section de chaque partie. Ensuite : les essais de la ville, qui prennent quelques minutes, puis des captures aux plans
de contrôle (« Caméra »), en mode normal et en mode léger.

```
dotnet test tests/Maus.Core.Tests -c Release --filter "FullyQualifiedName~Ville|FullyQualifiedName~ShaderManifest|FullyQualifiedName~SceneFiles"
```

| Ajouter | Où | Essais les plus concernés |
|---|---|---|
| Une enseigne | Dans `VilleLayout.cs`. Trottoir filmé : une ligne de `SidewalkBlades`, dont le texte est tiré au sort. En face : une ligne de `FacingSigns` (six au plus, test), dont un `VilleSignChoice` donne le texte et la petite ligne, pris dans `VilleSignDesign.Trades`. Un caractère nouveau se trace dans `VilleSignFont` | `VilleEnseignesTests`, `VilleNeonsTests`, `VilleSceneTests`, `VilleCameraTests` |
| Un trou, une dalle cassée | Une ligne de `VilleGroundDamage.Placed` (chaussée) ou de `VilleGroundShape.Chosen` (trottoir) | `VilleSolTests`, `VilleNeonsTests`, `VilleDebrisTests` |
| Un déchet | Sa forme dans `VilleDebrisMeshes`. Dans `VilleDebris.cs`, `Solid` ou `Flat` la déclare ; `Put` la pose à la main (`Passage`, `Opening`) ; pour les amas, un nom de plus dans `Throw`, cité ensuite dans leurs listes. Matière nouvelle : `VilleDebrisMat`, puis `DEBRIS_*`, une ligne dans chacune des trois tables et un cas de `DebrisLook` (`ville_debris.hlsli`) | `VilleDebrisTests`, `VilleRayonsTests` |
| Une matière | « Pièces et matières », dernier point | `VilleShaderTests`, `VilleMursTests`, `VilleRayonsTests` |
| Une photo | Trois images dans `Assets/` (`<nom>_couleur.jpg`, `_forme.jpg`, `_rugosite.jpg`) ; une ligne de `VilleScans.All` ; `SCAN_*`, `ScanSize` et `ScanDepth` dans `ville_scans.hlsli` ; pour une brique, aussi `WallRows`, `WallCourse`, `WallPhase` et `WallMortar` dans `ville_walls.hlsli`, rangés par numéro de photo | `VilleShaderTests`, `VilleMursTests`, `SceneFilesTests` |
| Un module | « Route de rendu ». Son nom s'ajoute à la liste que tient `VilleSceneTests` | `VilleSceneTests`, `ShaderManifestTests` |
| Une passe | Le plus souvent, un dessin de plus dans la passe d'un module. Un moment nouveau de l'image : une interface dans `VilleContracts.cs`, sa boucle dans `VilleRoute.cs` | `ShaderManifestTests` |
| Un shader | Un fichier `Shaders/ville_<module>_xxx.hlsl`, demandé dans `Load`, jamais en dessinant ; son point d'entrée dans `Gpu/ShaderManifest.cs` | `ShaderManifestTests` |

## Plan commun (`VilleLayout`)

- **Repère** : y vers le haut, chaussée à y = 0, rue le long de z, caméra vers les z croissants ; **x positif est à gauche de l'image**.
  Chaussée |x| < 4,5 ; trottoirs de 3,5 m, hauts de 0,14 ; façades à |x| = 8 ; rue de z = −60 à 520 ; rues transversales de 16 m en z = 168
  et 340. Aucune pièce sous y = 0 (test) : l'image dans le sol du mode léger la montrerait ; les creux du sol sont dessinés par le shader.
- **Tirages fixes**, mêmes valeurs à chaque lancement. Les enseignes ont un tirage à part (`staging`) et chaque boutique le sien : les
  retoucher ne déplace ni parcelles ni lampadaires.
- **Tirages sur 20 bits** (`SeedMask`) : ils passent par un nombre à virgule des sommets, relu en entier. Plus grands, le panneau et sa
  lumière ne clignoteraient plus ensemble (test).
- **Une seule ruelle** (`VilleAlley`), côté x positif, z de 119,1 à 123,45. `CutLots` et `CutSigns` passent avant tout tirage qui numérote
  les parcelles : sinon `VilleShop.Lot` se décale.
- **Enseignes** : 45 % en drapeau, un quart des parcelles sans aucune. Un même texte revient trois fois au plus dans la rue (test).
  `Across` = en drapeau, perpendiculaire à la façade : `Size.X` va alors en travers de la rue, d'où `HalfExtents`.
- **Trois enseignes en drapeau** placées à la main sur le trottoir (`SidewalkBlades`, z = 79,5, 91,2 et 104,8) : la caméra passe dessous entre
  t = 50 et 75. Toute enseigne en drapeau tirée de ce côté à moins de 1 m est retirée.
- **Lampadaires** : 45 en quinconce, tous les 26 m de chaque côté, tête à 6,4 m ; trois familles (diodes blanc froid, sodium orangé, blanc
  chaud). Quatre distributeurs (z = 41,5, 86,4, 98,2 et 131,8), feux aux carrefours, lanternes devant les restaurants et les bars.
- **Voitures** (`VilleTraffic`) : on roule à gauche ; aucun feu à moins de z = 158, donc jamais sur le trajet de la caméra.

**Six enseignes choisies en face** (`FacingSigns`, x négatif, z de 105 à 151), là où le tirage du mode normal n'en met aucune : c'est ce que
la chaussée reflète de t = 27 à 75. Elles sont basses, pour que leur image traverse la rue jusqu'à la caméra, avec du noir entre elles.

- `VilleSignChoice` écrit leur genre, leur texte, leur teinte, leur âge et leurs pannes ; le reste vient du tirage.
- Toujours **après** les enseignes tirées, comme leurs gouttes (`CreateChosenDripSources`, test) : le rang d'une enseigne sert aux lumières,
  aux phases et aux textes, et celui des tirées ne doit pas bouger.
- Une enseigne, choisie ou tirée, éclaire la rue de la couleur **qu'on voit sur elle** (`LitSigns`, test) : les tubes d'un néon ; le fond
  d'un caisson, mêlé d'un dixième de ses lettres. Son emplacement (`VilleSignSlot`) ne donne que la force.
- Une enseigne choisie ne se pose que si elle ne touche aucune enseigne tirée (`VilleSignSlot.Touches`, test dans les deux modes) : les six
  en mode normal ; quatre en mode léger, où le tirage est une autre rue (ni カラオケ ni DARTS).
- Les façades leur cèdent la place, descente d'eau et balcon compris (`VilleBuildings.Blocked`).
- Chacune se lit dans l'eau d'un trou au passage de la caméra (test). Déplacer une enseigne ou un trou du tableau casse ce reflet.

| Enseigne | Genre, couleur | Place (y ; z), taille | Cadre (t) | Trou |
|---|---|---|---|---|
| カラオケ 2F | néon rouge, à plat | 4,45 ; 107,4 ; 4,4 × 1,5 m | 25 à 62 | 21 s ; (2,2 ; 83,2) 47 à 50, (2,25 ; 90,3) 53 à 55 |
| DARTS 2F | néon vert encadré, drapeau, cligne rarement | 4,9 ; 112,8 ; 0,95 × 3 m | 31 à 65 | 29 s ; (2,2 ; 83,2) 46 à 49, (2,25 ; 90,3) 51 à 55 |
| BAR | petit caisson ivoire au-dessus d'une porte | 2,92 ; 118,4 ; 1,15 × 0,42 m | 35 à 67 | 15 s ; (0,4 ; 102,4) 60 à 63 |
| ★ スナック 小川 ★ | caisson blanc, encre rose | 3,95 ; 122,5 ; 4,8 × 0,85 m | 37 à 69 | 23 s ; (1,95 ; 94,8) 53 à 57, (1,4 ; 100,5) 58 à 62 |
| ゲーム 24H | caisson bleu, drapeau, un tube mort | 6,6 ; 139,25 ; 1 × 4,4 m | 53 à 72 | 41 s ; (2,6 ; 103) 58 à 63, (1,75 ; 108,5) 63 à 67 |
| ヤキトリ 生ビール | néon ambre encadré, à plat | 4,65 ; 149,5 ; 3,6 × 1,3 m | 59 à 73 | 39 s ; (1,95 ; 94,8) 46 à 51, (1,75 ; 108,5) 59 à 64 |

« Cadre » : instants où une partie de l'enseigne est dans l'image, à moins de 60 m de profondeur. « Trou » : durée totale où un point au moins
de son image tombe dans l'eau d'un creux de la chaussée, puis les trous (x ; z) qui la portent le plus longtemps et leurs instants. Calculé
sur le trajet, en mode normal, sans regarder si un objet la cache.

## Caméra (`VilleCamera`)

- Treize poses, une toutes les 8 s : régulières, elles évitent les à-coups. Hauteur de 1,51 à 1,74 m. Champ de 33° (34 mm) dans la rue, 38°
  (29 mm) dans la ruelle ; il s'ouvre pendant le panoramique du coin (t = 72 à 88, 75°, 9° par seconde au plus).
- Point de fuite hors du centre : vers 70 % de la largeur au départ, vers 30 % à t = 60, vers 38 % dans la ruelle. Il ne passe au centre que
  pendant que la caméra tourne, vers t = 46 puis t = 71.
- Mise au point selon le temps (environ 12,5 m vers t = 61, sur l'enseigne en drapeau de z = 104,8), ouverture 1,4, pose de 1/48 s.
- Plans de contrôle : **t = 5, 30, 60, 90**. La caméra passe près de tout : un détail proche doit tenir à 2 m. `VilleCameraTests` tient le
  cadrage, la distance aux murs, aux mâts et à tout le mobilier (0,5 m au moins, dans les deux modes ; `VilleProps.Signs` refuse un poteau
  plus près), la vitesse des panoramiques.

## Échelle de lumière

Valeurs linéaires dans l'image HDR, avant exposition (luminance d'une surface vue directement). Elles ne sont pas mesurées sur des
photographies : c'est un choix de cohérence entre les modules.

| Source | Plage | Remarque |
|---|---|---|
| Ciel de nuit | 0,01 à 0,08 | Éclairé par la ville, plus clair à l'horizon |
| Façade éclairée | 0,03 à 0,25 | Jamais au-dessus du seuil du halo |
| Fenêtre allumée | 0,1 à 0,4 en moyenne | Jusqu'à 1 environ près de la lampe de la pièce |
| Vitrine | 0,05 à 0,3 dans la salle, 0,8 à 4 pour ses lampes | Ses sources font la lumière de la rue ; peinte sur les façades lointaines, 1,2 à 2,4 |
| Caisson lumineux | 1 à 2,4 | Fond blanc chaud ou jaune, plus faible s'il est vieux ; un fond coloré reste sous 1,2, car au-dessus la courbe de l'image le délave en pastel |
| Néon | 6 à 14 dans sa couleur la plus vive | Le tube seul ; sa luminance n'est **jamais sous 1,4**, même en rouge ou en bleu profond (test) |
| Lampe | 34 pour une tête de lampadaire, 15 dans la ruelle, 7 au-dessus d'une porte | La source nue, avant sa teinte |

- **Halo** : seuil en luminance de 1,0, force 0,55 (`VilleLook`). Il prend les néons colorés et laisse les façades.
- **Exposition**, selon le temps seul (`ExposureAt`) : 1,1 dans la rue, 0,85 sous les enseignes, 1,55 au coin, 1,85 au fond de la ruelle.
  Contraste (`ContrastAt`) de 1,15, puis 1,05 dans la ruelle.
- **Étalonnage** : la balance des blancs (`FilmLook.WhiteBalance`) ramène le blanc chaud vers le neutre ; aucun gain teinté, sinon l'image
  devient sépia.
- **Clignotement** : `VilleSignFlicker(seed, time)` et `VilleSignLight.Flicker`, même formule (test).

## Lumières et ombres (`VilleLighting`)

- Sources triées au chargement dans une grille du sol de 18 × 152 cases de 4 m, 64 au plus par case (16 en mode léger). Un lampadaire vaut
  70, portée 24 m.
- **Murs** (`StreetGate`) : derrière les façades, la lumière de la rue n'entre que par les rues transversales et la ruelle.
- **Ombres fixes** : 109 vues dessinées à la première image, puis aucune (45 lampadaires, 57 vitrines les plus proches du trajet, 7 pour la
  ruelle), dans un atlas de 8192 à lui : 1024 texels par lampadaire, 512 par vitrine ; un atlas de 4096 laisserait 3 cm par texel sous un
  lampadaire. En mode léger : l'atlas commun de 2048, lampadaires seulement.
- La matrice de la lumière passe **dans b0** (`BeginShadowView`, `ShadowConstants`), jamais dans `Module0` à `Module3` : un objet dessine
  son ombre avec son `ViewProj` ordinaire. La route remet la caméra après la passe.
- Pénombre selon la distance de l'obstacle (`SoftShadow`) ; contacts assombris (`ville_contact.hlsli`, réutilisable).
- **Ombres de contact** dans la profondeur : 12 pas, 5 sources au plus, jusqu'à 36 m. La marche prend tout objet pour épais de 35 cm : 0,7 m
  de portée dans la rue, 0,2 m dans la ruelle, où une gaine fine assombrissait une large bande de mur.
- **Sol mouillé** (`WetSpecular`) : la passe 5 n'y garde que 55 % de la brillance, 12 % dans l'eau profonde, élargie ; le reflet net vient
  de la passe 6, et une source ne doit pas briller deux fois. Murs, poteaux et tôles gardent toute la leur ; les rayons y ajoutent l'image
  des enseignes, 15 à 25 % de plus (calculé). C'est voulu : la retirer éteignait des brillances utiles (rideau de fer, chaussée).
- **Éclat d'une source** : celui d'une face lumineuse s'élargit selon sa taille vue de l'endroit éclairé, son pic baissé d'autant
  (`PanelRoughness`, test), dans la rue et dans la ruelle : prise pour un point, une enseigne proche posait un rond blanc sur le mur, et la
  lampe de la ruelle faisait de la brique un papier froissé. Une enseigne éclaire de toute sa longueur (0,3 à 1,2 m de rayon), pas de son
  petit côté, qui brûlait le mur d'à côté. La tôle d'un néon est mate (rugosité 0,7 au moins).
- **Vitres des façades**, en mode normal : elles ne gardent que 10 % de l'éclat de toute source (`GlassGloss`), car les rayons y montrent
  déjà la lampe. `IsGlass` les reconnaît à leur aspect, poussière comprise (test) : la revoir si `MatGlass` change.
- **Vitrines et portes** (`OpeningPass`, test) : en hauteur, leur lumière passe entre le bas et le haut de l'ouverture, au plan de la vitre ;
  en largeur, entre les deux piliers du mur, qui l'arrêtent jusqu'à la face de la façade (|x| = 7,97). Une lampe de porte éclaire la porte
  et son seuil (test) ; en mode léger, il n'y en a que de z = −10 à 140.
- **Source d'une enseigne** : 0,3 m dessous, tournée vers le trottoir, sinon elle éclaire sa propre face. Sa lumière sur le mur part de 8 cm
  du mur, en retrait de la face, sinon une limite d'ombre en biais la traverse.
- Feux et phares des voitures : dessins additifs de la passe 5. En `IVilleOpaque`, dont le pipeline est opaque, ils auraient un bord dur.

## Pièces et matières (`VilleKit`, `KitMaterial`)

**Pièces**, dessinées par instances :

- `KitVS` tire la profondeur de w, avec `Proj._33` et `Proj._43`, pour qu'elle soit juste jusqu'à ses derniers chiffres (test) : sinon deux
  faces à quelques millimètres l'une de l'autre se croisent dès vingt mètres. Toute caméra passée à `KitVS` a donc un `Proj` qui va avec son
  `ViewProj`.
- Dans un maillage de loin, au moins 9 mm entre deux matières (test) : plus près, elles sautent d'une image à l'autre.
- Une petite géométrie régulière (barreaux, nervures) de la taille d'un pixel saute avec l'anticrénelage. Elle se dessine dans le shader,
  avec sa part exacte sur la largeur du pixel (`IronPlate`).
- Sur la matière Trim, `Params.z` = 9, 10 et 11 sont la plaque d'égout, l'avaloir et le regard, dessinés ainsi sur un simple plat. Leur
  centre (x ; z) est dans `Params.w` et `Params.x`. Un rayon n'y voit qu'un métal uni.

**Numéros** : `VilleMat` (C#) et `MAT_` (`ville_kit.hlsli`) ont les mêmes (test). `KitMaterial` est le seul pont entre la géométrie et la
bibliothèque `ville_materials.hlsli` ; `KitMirrorColor` en tire la couleur de la passe 3. Une pièce lit sa matière par sommet, ou celle de
l'instance (`VilleMat.Own`).

| Fonction | Matières (numéro) |
|---|---|
| `KitWall`, puis `MatWall` | 0 Brick, 1 Concrete, 2 Plaster, 3 Tile |
| `KitMetal`, puis `MatMetal` | 5 Zinc, 7 Iron, 8 Galvanized, 19 Door, 20 Louvre, 23 RoadSign ; 13 Trim si `Trim.a` dépasse 0 |
| `MatShutter`, `MatCanvas`, `MatCurb`, `MatWood` | 16 Shutter ; 17 Awning ; 4 Stone ; 11 Wood |
| `MatPlastic` | 9 Plastic ; 13 Trim si `Trim.a` vaut 0 |
| `MatGlass` | 14 Glass (derrière = `Color`), 15 ShopGlass (derrière = `Trim`) |
| `KitFlat`, teinte unie, pluie sur le dessus | 6 Curtain, 10 Void, 12 Felt, 21 Proxy, 29 Foliage ; 26 VendingCase et 28 VendingPanel, dessinés dans `ville_props.hlsl` |
| `KitFlat`, avec sa lumière propre (`Color`) | 18 Emissive, 24 Signal ; 22 Blink, × `VilleSignFlicker` ; 25 Vending et 27 VendingSample, dessinés dans `ville_props.hlsl` |
| `DebrisMaterial` (`ville_debris.hlsli`) | 30 papier, 31 carton, 32 sa tranche, 33 emballage, 34 tôle nue, 35 plastique, 36 film noir, 37 sac de caisse |
| suite | 38 plastique clair, 39 verre, 40 feuille morte, 41 mégot, 42 bitume cassé, 43 gravats, 44 bois, 45 toile |

- **Photos** (`VilleScans`, `ville_scans.hlsli`) : seize matières dans deux tableaux de textures ; t5, couleur et rugosité ; t6, normale,
  hauteur et ordre d'usure. `ScanRead` garde le motif (briques, carreaux) ; `ScanReadHex` cache la répétition (bitume, béton, rouille),
  trois fois plus lourd. L'**ordre d'usure** est un rang : garder ce qui dépasse 0,7 garde 30 % de la surface, au même endroit d'une image à
  l'autre ; une même photo vieillit donc plus ou moins. Numéros, côtés et profondeurs sont écrits en C# et en HLSL (test).
- **Albédos** dans les valeurs mesurées : asphalte de 0,03 à 0,15, béton de 0,20 à 0,40, brique de 0,08 à 0,35.
- **Recette de mur** (`VilleWallRecipe`) : `VilleBuildings.ChooseWall` choisit pour chaque immeuble une photo, une seconde photo pour les
  briques rapportées, une couche (peinture, vieil enduit), une usure et une teinte ; deux voisins ne sont jamais pareils (test). Elle voyage
  dans `Trim.a` : la partie entière est la recette, la fraction la saleté. Sans recette (balcon, poteau), ni joints de coffrage ni trous.
- **Un mur se fait par couches** : le support, ce qui le couvre encore, puis ce que l'eau et la ville y ont laissé. L'usure monte au pied,
  aux coins et sous la descente d'eau ; ailleurs, le mur tient. Il porte les coulures des appuis de fenêtre, et la rouille et l'algue des
  climatiseurs (`WallUnitTrails`) : la règle est celle qui les pose, mais le shader ne connaît ni les enseignes, ni les balcons, ni les
  escaliers : une centaine de traces restent sans appareil dans la ville. Un carreau vieillit seul (`WallTileOdd` : fendu, écorné, changé ou
  décollé), sauf sur la photo de carrelage ; de loin, ces défauts s'effacent.
- **Métal** : quatre familles (0 peint, 1 galvanisé, 2 nu, 3 aluminium) et un âge, dans la partie entière et la fraction de `Trim.a`.
  `KitEdge` donne la distance aux arêtes, où la peinture part d'abord ; `KitRadius`, les pièces rondes. La rouille et la peinture ne sont
  pas du métal.
- **Tôles du mobilier** (`ville_props.hlsl`) : un distributeur s'use par éclats isolés (`SheetChips`) et bords mordus (`VendingSheet`). Sur
  un panneau, la rouille n'entre que par le bord et les boulons : ses chiffres restent lisibles (`SignSheet`, test).
- **Eau sur ce qui est debout** (`ville_wet.hlsli`) : film, filets, coulures sous les appuis de fenêtre, gouttes. La pluie n'ajoute aucune
  lumière : elle assombrit ce qui est poreux et lisse la surface. `WallLite` = 1 (image dans le sol, rayons) saute le détail fin qu'un reflet
  efface. Le bord de l'eau suit le grain du mur. Un mur mouillé, sauf le carrelage, reste plus mat dans les joints et les creux, et un peu
  par larges places (11 m) : une rugosité égale partout le fait passer pour de la tôle. S'il boit l'eau, son relief s'adoucit d'un quart au
  plus : gardé entier, il ressemble à du papier d'aluminium.
- **Un mur ne dépasse jamais 0,5 dans le canal mouillé** : à partir de 0,55, les reflets le prennent pour une vitre.
- **Intérieurs** : rayons des magasins (`ville_buildings.hlsl`), salles des restaurants (`ville_diner.hlsli`), pièces vues par une fenêtre
  (`ville_rooms.hlsli`). Un rayon voit la vraie pièce, depuis la surface qui la reflète.
- **Étagères des magasins** (`ShelfAlbedo`) : une seule calculée par pixel. Quatre aménagements tirés (`ShelfArrangement`) : supérette,
  armoires réfrigérées, droguerie, épicerie ; en mode normal, deux magasins de suite sur le trottoir filmé diffèrent (test). Un tirage par
  meuble, jamais selon le regard : sinon, une couture coupe le mur du fond. Au loin, le détail s'éteint, pas la lumière (test).
- **Fenêtres peintes au loin** (`PaintFacade`) : `PaintedBay` compte l'angle de vue, le retrait de la vitre, le cadre, le montant et le verre ;
  `PaintedRoom`, le rideau. Le retrait, plus 0,25 si un montant coupe la vitre, voyage dans les dernières décimales du code de la façade
  (`VilleBuildings.Encode`). Changer une fenêtre (`VilleBuildingParts.Window`), `MatGlass`, `RoomRadiance` ou `RoomAverage` oblige à revoir
  ces deux-là (test). Les vitrines peintes s'éteignent peu à peu dans les trente mètres d'avant le passage (`PaintedFrom` suit
  `VilleBuildings.MidDistance`, test) ; sous un rayon, elles gardent leur éclat, car un immeuble n'y change jamais de maillage. Le fond de
  la ville, jamais remplacé, garde la moyenne `RoomAverage`, deux à trois fois plus claire.
- **Relief creusé**, de près seulement : joints des briques (`WallBrickRelief`), sol (`GroundLook`), bordures (`MatParallax`).
- **Ajouter une matière** : un numéro dans `VilleMat` et dans `MAT_`, son cas dans `KitMaterial`, puis sa sorte pour les rayons dans
  `VilleRayGeometry.Sort` : sinon un numéro au-dessus de 29 va au shader des déchets, qui ne la connaît pas. Le préfixe `MAT_` est réservé à
  ces numéros, que le test compare : les genres de relief s'appellent `RELIEF_KIND_*`.

## La ruelle (`VilleAlley`)

- `VilleAlleyBuilder` pose murs, baies, tuyaux, machines, lampes et enseignes, dans des lots de pièces comme le reste de la rue ;
  `VilleAlley.Build` fait le sol, dans un lot à part. Les traces (rouille sous une pièce, coulures) et les traits des néons vont dans un
  tampon que les rayons lisent aussi (`VilleKitBatch.Table`).
- `VilleAlley.Clutter` : tout ce qui touche son sol, pieds des descentes d'eau compris.
- `VilleAlley.HidesStreet` : quand la caméra y est et que rien de la rue ne peut se voir, immeubles et mobilier ne sont pas dessinés
  (test) : leur matière serait calculée derrière les murs, pour rien.
- **Ses lumières** (`VilleAlley.Lights`, 11) sont en fin de t9, avec leurs ombres, **hors des zones du sol** : seuls les shaders qui les
  demandent les voient (`NearAlley` : surfaces, points touchés par un rayon, vapeur). La brume et la pluie les prennent ailleurs : lampes de
  mur calculées une à une et grille de lumière à part pour la brume, liste à elle pour la pluie. Les lire des deux côtés les compterait deux
  fois. En mode léger, `ville_alley.hlsl` les éclaire seul ; seule la benne y porte une ombre.
- **Devant la porte du bar** (x > 23,4 m), l'eau monte d'un centimètre. Dès 91 s, le reflet du néon sort par le bas de l'image :
  `AlleyGlint` ajoute peu à peu au sol sa traînée et celle du hublot, sans tirage. Ses constantes suivent `VilleAlley.Lights` et la porte
  (test).

## Les déchets (`VilleDebris`)

- 854 pièces (235 en mode léger) : 411 à plat, 443 en volume. **Tout est calculé**, motifs compris. Le mode léger ne pose qu'une pièce
  tentée sur cinq : y déplacer un meuble change des déchets dans toute la rue. En volume, forme détaillée jusqu'à 24 m (14 en mode léger).
- **Placement par amas**, chacun avec son tirage : une pièce est posée ou refusée ; les principales, et celles posées à la main, cherchent une
  place jusqu'à un mètre autour. La pose applique elle-même les règles que les essais vérifient, sur les vrais points des formes (`IsClear`,
  `Drop`) : distance au trajet de la caméra, rien au-dessus d'un trou ni au travers d'un meuble ou d'une descente d'eau, jamais deux fois la
  même forme dans le même sens. Déplacer un trou ou un meuble ne casse donc rien ; une règle vraie par chance casserait dès qu'un autre module
  bouge. Le pied de gaine coupé, devant les poteaux électriques, garde leur emprise au sol : le retirer déplacerait des mégots et des
  feuilles.
- **Le trottoir filmé est posé à la main** : `Passage` (z de 72 à 128) et `Opening` (début du trajet), pour qu'il y ait toujours quelque
  chose à voir (test).
- Papiers et sacs sont plus clairs que le sol mouillé, le bitume cassé n'est jamais noir (test) : la nuit, un papier plus sombre que le sol
  ne se voit pas, et une motte trop noire devient un trou.
- Hauteurs du sol : chaussée 0, trottoir 0,14, ruelle 0,002. Ce qui est à plat reste hors de l'arbre des rayons.
- Instance : `Color` = teinte et hauteur de l'origine ; `Trim` = rotation (quaternion) ; `Params` = style × 1024 + tirage, matière, x, z.

## Le sol et ses trous

- **Dégâts** : 137 trous dans la chaussée (47 de plus de 3 cm), 26 dalles vides ou cassées, fissures, rapiéçages, tranchées.
  `VilleGroundDamage` en tient la liste ; `Placed` = les 38 posés à la main devant la caméra, avec leur niveau d'eau (0 = tiré).
- **Placer un trou devant une vitrine ou une enseigne** : sans rien à refléter, il ne se voit pas. Le point d'eau qui renvoie une enseigne
  de hauteur h vers un œil à 1,7 m est, depuis l'œil, à la fraction 1,7 / (1,7 + h) du chemin. Vu de si bas, il faut 2 à 3 m d'eau dans la
  longueur pour y lire une enseigne entière. Les dix derniers de `Placed` suivent le chemin des reflets des six enseignes d'en face.
- **Une seule forme** (`VilleGroundShape.At(x, z)`) pour la carte des dégâts et pour l'eau du processeur. Carte en t3, 2048 × 16384 (512 ×
  4096 en mode léger), x de −8 à 8, z de −2 à 150, environ 179 Mo : profondeur, niveau d'eau, distance à la fissure, saleté. t7, plan de la
  rue : nuages et état des dalles, bord des rapiéçages, âge, usure.
- **Règle de l'eau** : un creux qui a un niveau dessine sa propre eau, 12 à 24 mm sous la rue pour que la berge se voie ; un sur cinq, à 6 à
  11 mm, déborde ; 45 mm au plus, sinon la carte dirait « pas d'eau ». Elle est retirée de l'eau publiée. Un creux sans niveau (1 cm au
  plus) garde l'eau au plan de la rue. Toute dalle enfoncée doit avoir un niveau.
- **Les trous finissent de se remplir pendant le trajet**, de 3 mm en 96 s : même rythme dans le shader (`GroundFillDrop`, `GroundFillTime`)
  et au processeur (`FillAt`).
- **Marche dans les creux** : 6 à 36 pas, seulement depuis un point déjà creusé, avec l'ombre du trou vers le lampadaire le plus proche ; ni
  en mode léger, ni dans un rayon.
- Fichiers : `ville_ground_damage` (creux, parois, eau), `_road`, `_walk`, `_street` (marquages, plaques et grilles, sol tiède
  des bouches ; `StreetMaterial`, l'entrée des rayons seulement : l'image appelle `MatSidewalk`, `MatAsphaltPainted`, `StreetFixtures` et
  `MatCurb`).
- **L'eau suit la pente** : la chaussée est bombée (2,2 %) et le trottoir penche vers sa bordure ; tous deux s'égouttent. Hors des trous,
  l'eau libre reste dans un filet de 30 cm au pied des bordures, dans quelques ornières et quelques dalles affaissées. Le reste est mouillé,
  pas noyé. Autour des bouches qui fument (`VilleStreet.WarmSpots`), bitume et dalles sont presque secs.
- **Seul le reflet bouge** : les rides inclinent la normale de l'eau et le rayon réfléchi (`RippledNormal`). Déplacer le sol lui-même
  (marquages, bordures, pieds des poteaux) le montre comme sous une eau profonde : la rue a l'air inondée. Au loin, une ride plus fine qu'un
  pixel élargit le reflet, elle ne se dessine pas.
- **L'eau est un miroir que la pluie dérange** : les ondes du processeur ne font que la bercer (`RippleSlopeAniso`, celles de plus de 30 cm,
  force 0,32). Plus fort, les lettres d'une enseigne reflétée se coupent en morceaux. Nu, le champ (150 gouttes par mètre carré et par
  seconde, dans des cases de 2 cm) découpait le reflet en petites briques. Les ronds des gouttes sont dessinés un à un, dans « La pluie ».
  L'eau d'un trou n'est calmée que d'un cinquième. Dans le caniveau de la rue, les rides sont basses et deux fois et demie plus longues que
  dans celui de la ruelle : sinon, elles froissent la traînée d'un lampadaire comme du papier.

Champs d'eau, publiés par le processeur dans chaque `VilleCpuFrame` (tailles dans `VilleWaterSpec`) :

- `Water` : grille fixe de 128 × 2048 cases de 12,5 cm, de façade à façade, z de −2 à 254 ; hauteur d'eau et vitesse.
- `Ripples` : pentes de la surface, carte torique de 1024 × 1024 cases de 2 cm, centrée 8 m devant la caméra, **issues de tous les
  impacts**. Avec `--camera`, la fenêtre suit la caméra imposée, regard vers z.
- `Impacts` : 1 008 impacts à dessiner, un échantillon des mêmes.
- `VilleWaterFields` les envoie **à chaque image**, résultat neuf ou non, pour que le coût de la carte ne dépende pas de la vitesse du
  processeur : un tampon, puis une recopie par un dessin.
- **Lecture** (`ville_water.hlsli`) : une flaque commence à 0,25 mm d'eau, pleine à 0,7 mm. Sans processeur ou hors de la grille, flaques
  procédurales immobiles, avec un fondu sans couture. La grille s'arrête à x = 8 : la ruelle a ses flaques à elle.

## Les reflets (`VilleRayReflections`)

C'est la partie qui décide de l'image. **Tout ce qui est mouillé ou lisse montre la vraie rue**, même ce qui est hors de l'image : flaques,
bitume, vitres, tôles, poteaux, murs humides. Ce qui suit vaut pour le mode normal ; le mode léger est à la fin de la section.

**Géométrie** (`VilleRayScene`), faite une fois au chargement :

- Environ 950 000 triangles aplatis : maillage fin à moins de 48 m du trajet, moyen à moins de 165 m, simple au-delà. Le sol est fait de
  plans calculés.
- Arbre de boîtes (SAH par cases) et triangles dans **un seul tampon**, en t0, car il n'y a que seize places de lecture : 80 Mo, 1 s.
- Au plus 1 048 574 triangles et 128 Mo : au-delà, le chargement s'arrête avec un message clair (test).

**Passe 6**, dans l'ordre (`VilleReflections.Resolve`) :

1. copie de l'image éclairée, sans les sources au-dessus de 24 de luminance, en huit niveaux, du net au plus flou ;
2. un rayon par pixel qui réfléchit, tiré dans le lobe de sa surface, en quatre bandes ; un second repart des vitres et du sol mouillé ;
3. rangement des points touchés par sorte de matière, un calcul par famille, puis réunion : chaque pixel relit les rayons de 127 pixels, lui
   compris, chacun pesé par son propre lobe. Sur l'eau calme et les vitres propres, son seul rayon suffit ;
4. vasques des lampadaires et feux des voitures, source par source (`LampPS`) : ils tiennent dans moins d'un pixel et clignoteraient dans
   les rayons. Un rayon vérifie que le sol voit la source ;
5. pose dans l'image, avec Fresnel et mouvement (`ComposePS`).

**Ce que montre un rayon** :

- Un point touché qui se voit à l'écran prend la couleur de l'image, sauf une vitre, toujours éclairée à part, vue de la surface qui la
  reflète. Les autres points sont éclairés avec leur vraie matière, les sources de leur zone, les ombres fixes et la brume.
- Ne se reflètent que s'ils sont visibles à l'écran : petits débris à plat, rampe du sol de la ruelle. Hors de l'image, le sol de la
  ruelle se reflète en dalles de trottoir, sans son caniveau, ses trous ni sa rampe. La vapeur ne se reflète jamais : elle est posée après
  les reflets.
- Pas de second rebond sur les métaux lisses.
- Un rayon isolé ne compte que pour quatre fois le suivant : relu par tous ses voisins, un tube touché une seule fois faisait une pastille
  de lumière.

**Réglages, et pourquoi** :

- **Un rayon par pixel, pas 2 ni 4** : comparé à une image à seize rayons, l'écart est de 0,06 à 0,21 niveau sur 255. Deux rayons coûtent
  20 ms de plus, pour un gain qui se mesure sans se voir.
- **Longueur des traînées** : alpha = 0,045 × (rugosité − 0,045) pour le sol et les vitres propres, tiré du tableau ci-dessous. La rugosité
  au carré les rendait 5 à 7 fois trop longues, et une enseigne illisible dans une vitre.
- **Largeur** : un huitième de la longueur au plus. Donnée par l'angle du regard, elle faisait des enseignes proches de larges taches.
- **Mouvement** : la moyenne de tout ce qui éclaire le pixel, pesée par sa lumière. Sur l'eau calme (rugosité sous 0,1) et les vitres, celui
  du point reflété ; sur le bitume (au-dessus de 0,2), celui du sol : suivre le point reflété étalait ses graviers en hachures (test).
- **Pas d'historique propre aux reflets** : il étalait les traînées de côté dès que la caméra bougeait.
- **Le lancer est un calcul** (`TraceCS`), pas un shader de pixels : 9 ms au lieu de 11 en Direct3D 12, 13 au lieu de 23 en Direct3D 11.
  `StorePS` remet son résultat en images.
- **Coût** (1440p, RTX 2080 Ti) : 8 à 14 ms par image de plus que sans rayons en Direct3D 12, 12 à 18 en Direct3D 11.

| Surface | Rugosité | Reflet |
|---|---|---|
| Flaque calme, eau d'un trou | 0,04 à 0,08 | Presque net : le texte d'une enseigne reste lisible |
| Flaque agitée, film d'eau | 0,08 à 0,15, jusqu'à 0,18 au loin | Déformé par les ondulations, traînée courte |
| Bitume mouillé | 0,15 à 0,35 | Traînée verticale : 4 à 12 % de la hauteur de l'image |
| Bitume humide | 0,35 à 0,6 | Longue trace faible, sans forme |
| Sec | au-dessus de 0,6 | Rien |

**Lois communes aux deux modes** (`ville_reflections_common.hlsli`, test) : Fresnel exact de l'eau et du verre ; le reflet s'efface entre
0,42 et 0,62 de rugosité (`StreakKeep`) ; une lumière lue ou touchée est plafonnée à 40 de luminance (`CapMirror`). Pour les petites sources
et le mode léger, l'écart type d'une traînée est 0,1 × (rugosité − 0,045) de la hauteur de l'image (`StreakSpread`) : c'est la longueur que
l'alpha des rayons reproduit, les deux se changent ensemble.

**Vérifier** :

- La géométrie, par `MAUS_VILLE_RAYONS_VUE=camera` : 95 à 99,7 % des pixels à la même distance que l'image dessinée. Les écarts :
  garde-corps et cadres de fenêtre au loin, câbles, débris à plat.
- Le fourmillement, contre la même suite d'images rendue à temps figé (chaque image reprise plusieurs fois au même instant, à programmer
  pour l'essai). Compter les pixels qui changent d'une image à l'autre prend un grain net qui défile pour du bruit.

**Mode léger** (`VilleMirrorReflections`) :

- La ville est redessinée symétrique par rapport au sol, chaque pièce éclairée par `MirrorShade` (8 sources, sans ombre) avec la place et la
  normale de l'objet **réel** ; la ruelle s'éclaire elle-même (`MirrorPS` de `ville_alley.hlsl`). Quatre traînées de plus en plus longues
  sont tirées du **niveau 0** de cette image : sa première réduction éteint les tubes fins.
- Seul ce qui regarde le ciel sous y = 0,3 lit cette image : ni toits, ni rebords, ni mobilier. Les vitres et les murs ruisselants font une
  marche dans l'image de la caméra (`GlassPS`, 12 pas), et prennent dans l'image du sol ce qui est hors du cadre.
- Trottoir, à 14 cm du plan du miroir : `GroundPS` suit le rayon réfléchi jusqu'à la distance lue dans `MirrorDepth`. Sans cette correction,
  son reflet se décale de 28 cm.

## Le processeur

Un fil à part (`VilleCpuThread`), à priorité abaissée, sur tous les cœurs logiques sauf deux (4 au plus en mode léger). **Il ne bloque
jamais le rendu pendant une mesure** : deux échanges de trois tampons sans verrou, un dans chaque sens. Il dort quand le sol est à jour, et
se réveille à chaque image du rendu.

Son travail, identique sur tous les PC et calculé par pas de 1/120 s, nourrit le sol : eau peu profonde de la rue (caniveaux, ornières,
grilles), 512 impacts par pas, ondes. Il n'y a aucune charge factice : le processeur a ses propres tests notés.

Contrat (`IVilleCpuWorkload`), en deux parties séparées, avancer et publier :

- `Prepare` : réserve tout et calcule l'état établi, le même en mode léger. `Reset(tick, view)` : retour à cet état, nettement sous la
  seconde.
- `Advance(tick, view)` : **un** pas fixe, jamais de durée groupée. La caméra du pas vient de `VilleCamera.At(tick / 120.0)`.
- `Publish(tick, output)` : réécrit **tout** l'exemplaire, car les trois tampons tournent.
- Aucune allocation dans `Advance` ni `Publish` : un ramasse-miettes arrêterait aussi le rendu. Mêmes pas, même résultat, avec 1, 2 ou 8
  fils (test d'empreinte).
- Ce travail ne lit ni les parcelles ni les enseignes, qui changent en mode léger : même sol dans les deux modes.

Fonctionnement :

- **Attentes**, toutes hors mesure : au chargement et après un saut du temps (`AcquireAfterJump`, 20 s au plus) ; en capture, le pas exact
  (`AcquireExact`).
- **Saut ou retard** : `TimeJumps` compte les sauts de la scène, `LateSkips` les retards de plus d'une seconde du processeur, qui doivent
  rester à 0.
- **Pannes** : une panne, un manque de mémoire ou un pas de plus de 5 s vont dans le bilan ; le rendu continue avec le dernier résultat ou
  le repli.
- **Bilan**, une ligne à la fin : pas faits, plus grand retard du sol, temps de processeur, et toute panne.
- Une capture ne simule qu'un quart de seconde avant l'image : la tenue de l'eau dans la durée se vérifie par `VilleProcesseurTests`, pas
  par une capture.

## La pluie (`VilleRain`)

- Passe 8, d'après le temps seul, sur la carte : 396 500 gouttes en trois groupes (0,6 à 8,6 m, 6,5 à 33 m, 26 à 100 m), de 0,7 à 5,5 mm, à
  leur vitesse limite. Une strie est le chemin de la goutte pendant la pose. Proche et floue, elle est bombée et fondue aux deux bouts : à
  bord net, c'était une baguette de verre.
- **Lumière d'une goutte** (`RainPhase`) : une sphère d'eau, qui transmet 90 % de la lumière dans un cône de 82° et en réfléchit 2 à 4 %
  ailleurs. Une face lumineuse compte pour 0,4.
- **Gains d'image** : `DropLightScale` = 4 (à 1, l'échelle physique, les gouttes sont presque invisibles à 1/48 s) ; 1,5 à moins de 80 cm de
  l'objectif, qui disparaît à 4 m ; 1,6 pour le groupe lointain.
- **Impacts** : 40 000 dans un carré de 16 m devant la caméra, posés sur ce qu'ils touchent (`VisibleTop`), 16 000 dans la rue et la ruelle,
  et ceux du processeur.
- **Couronnes** : 1 à 3 cm de rayon, 0,14 s, 45 % montrées, de taille et d'éclat très inégaux : toutes pareilles, elles font des paillettes.
  Leur lumière est celle des sources, à moitié teintée par le sol vu au travers, avec un peu du reflet que l'eau renvoie. Aucun trait plus
  fin qu'un pixel, et la lèvre de tout près seulement : plus loin, ses deux bords faisaient un signe d'écriture. Pas de couronne dans l'eau
  (`OnWater`) : là, une goutte fait un rond.
- **L'eau au sol passe avant l'objectif**, qui la floute avec ce qui la porte. Dessinée après lui, elle s'arrêtait net au contour d'un poteau
  proche, au milieu de son bord doux.
- **Ronds dans l'eau** (`WaterRings`), posés après l'anticrénelage, qui les effaçait : six vivants par mètre carré, le double dès 8,5 m et
  sur un reflet pâle. Quatre lectures par pixel (deux en mode léger) : vu d'aussi bas, un pixel couvre 2 cm d'eau, et une seule lecture
  faisait un damier. Au sol, seule l'eau d'une flaque déforme l'image (test) : au bord, le point lu reste dans l'eau.
- **Bord d'une flaque** (`SoftWater`) : la part d'eau de seize pixels, rien jusqu'à un quart, tout à partir de trois quarts. Prise dans l'eau
  seulement, elle laisse un liseré du reflet brut ; la moyenne de quelques points écartés dessine une étoile autour de chaque pixel isolé.
- **Un reflet pâle ne doit pas passer pour un panneau posé par terre.** Dans l'eau dormante seulement (`StillWater`, donc jamais un
  caniveau) :
  - une ride plus fine que 3,2 pixels s'élargit jusqu'à se voir, jusqu'à 24 m ;
  - une crête a un flanc sombre et un flanc clair (`WaterBent`) : déplacer du blanc donnait du blanc ;
  - les ondes du processeur bercent les bords, adoucies dans des cases de 8 cm au moins (`WaterChop`) ;
  - une traîne verticale pâle, coupée par le bord du trou, dit où est l'eau (`WaterTrail`) ;
  - un reflet pâle (blanc, gris, beige, brun, jaune) se fond en partie dans la traîne (`WaterPaleCore`) et s'assourdit d'autant plus qu'il
    est clair (`WaterPaleHalf`). Les ronds et le clapot le coupent davantage que le reste de l'eau (`WaterPaleRings`, `WaterPaleChop`,
    `WaterPaleCut`), surtout jusqu'à 11 m ; ils s'adoucissent jusqu'à 18 m (`WaterPaleFar`).
- **Pâle** (`PaleShare`, test), en part de la plus forte des trois couleurs : assez de rouge (0,6 à 0,75) et de vert (0,42 à 0,5), avec du
  bleu (0,13 à 0,17) ou beaucoup de vert (0,64 à 0,7). Entre les deux nombres, l'effet monte de rien à tout ; au-delà, il reste entier. Ne
  sont pas pâles : un néon de couleur, même mêlé de blanc ; des lettres blanches sur une couleur, cherchée à 14 pixels de chaque côté en
  1440p ; la vapeur devant l'eau ; la ruelle. Des lettres roses sur du blanc le sont (`PaleColumn`).
- La part d'eau dormante voyage dans l'alpha des images floues (`DownPS`, `VilleRain.Reduce`) : lue pixel par pixel, le bord du trou se
  répétait en échos. `open` épargne les flaques minces, qui devenaient un trait noir ; `veil` retranche le plus sombre de la colonne puis le
  rend, sinon un trou vu à travers la vapeur serait plus sombre qu'elle ; il efface aussi les ronds de pluie, qui paraissaient gravés dessus.
- **Pétillement** (`ImpactFizz`, cases de 4 cm) : sa lumière est le reflet que l'eau renvoie déjà. La traînée d'un néon bouillonne, le
  bitume sombre reste sombre. Chaque tache s'étale au moins sur son pixel, sinon le sol se sème de tirets.
- Filets sur les façades, voiles, rideaux d'eau sous les stores, gouttes des bords. Il ne pleut pas sous ce qui dépasse des façades (carte
  des abris).
- **Les voiles**, en demi-image, lisent les quatre profondeurs de chaque bloc : avec une seule, un câble s'y découpait en pointillés (test).
  La brume au ras du sol fait la moyenne des quatre trajets, pas des quatre distances : sinon le pied des mâts est cerné de sombre (test).
- Pas de gouttes sur l'objectif : la mise au point est sur la rue, une vraie goutte sur le verre ne serait qu'une tache floue.

## L'air : brume, vapeur, lueur des enseignes (`VilleAtmosphere`)

- **Lumière volumique** (hors mode léger) : marche en demi-résolution (`MarchScale`), 28 pas jusqu'à 48 m, 12 jusqu'à 260 m, 4 au-delà,
  éclairée par les sources de t9 avec l'ombre des lampadaires. La brume diffuse vers l'avant (halos), la pluie aussi de côté (cônes).
- **L'historique suit le fond, et la vapeur là où elle passe devant** : la marche écrit son mouvement dans une deuxième image. Pose en
  pleine résolution selon la profondeur.
- **Bruit bleu** (`VilleBlueNoise`, canal b de la tuile de bruit) pour décaler la marche ; les lampes de mur sont sommées sur six points
  fixes (`LampAt`), sans tirage. Un tirage simple laissait des hachures en biais dans la ruelle.
- **Mode léger** (`ResolvePS`), image dans le sol comprise : lampes une à une et grille de lumière faite au chargement. L'un et l'autre ne
  sont créés que sans lumière volumique : mode léger, ou `MAUS_VILLE_SANS=volume` (son shader se compile alors au lancement). Dans le sol, seul
  compte le trajet du sol à l'objet ; la passe 7 ajoute celui de la caméra au sol. Le cône d'un lampadaire (`LampScatter`) part de sa vasque,
  large de 30 cm : d'un point plus bas, on voyait une seconde ampoule.
- **Brume** (`MistDensity`, 0,005 par mètre au sol) : amas, nappes basses au ras du sol, écharpes de 0,6 à 7,5 m qui s'effacent sous les
  têtes des lampadaires.
- **Lueur des enseignes** : `VilleSigns` prépare une barre lumineuse par enseigne allumée, que `VilleAtmosphere` dessine jusqu'à la surface
  vue : un disque testé contre la profondeur était coupé net par le mur. Elle est nécessaire : au loin, la première réduction du halo commun
  plafonne un tube fin, qui y perd le sien. Sa quantité de lumière est fixée (test). Seule une enseigne à plat, haute et vue par la tranche
  en perd, peu à peu de 60 à 90 m ; au-delà, il n'en reste qu'un vingtième (`HaloShare`, test), sur le mur comme devant le ciel : serrée, sa
  lueur faisait une lune au bord du toit. La lueur d'un texte suit la lettre la plus proche, jusqu'à 0,35 m hors de sa case
  (`TextHit.Around`, test).

**Vapeur** (`PlumeSources`) : sept panaches, huit au plus, chacun sur une bouche dessinée : trois plaques d'égout (z de 40 à 130), un
avaloir, la fenêtre de cuisine et deux climatiseurs de la ruelle. Sans `mobilier` ou sans `ruelle`, leurs panaches partent avec leurs
bouches.

- `PlumeCenter` donne le milieu, l'âge et le rayon ; `PlumeSteam`, la matière. La montée est à vitesse constante : la hauteur donne l'âge,
  donc le jet, le vent, le lacet et, sauf de près, la matière.
- Les mêmes formules sont écrites en C# (`Fill`, `PlumeEnvelope`) pour la boîte de chaque panache : changer les deux, sinon la boîte coupe la
  vapeur net sur un côté. `The_steam_drawn_never_leaves_the_envelope_nor_the_box_that_csharp_gives_it` compare la vapeur dessinée aux deux.
- Au ras d'une plaque, elle fuit **par le joint seulement**, en filets, et ne se voit presque pas (test) : l'eau y est encore un gaz. Elle
  se condense en montant, se remplit, s'use par ses trous, puis se déchire. Ni bloc posé au sol, ni colonne à bords droits.
- Trois octaves de bruit montent à des vitesses différentes ; les panaches des plaques ont des bords plus fondus. Relief : la même volute,
  lue un peu plus loin vers la lumière principale du panache (`PlumeKeys`, calculée une fois). Rien n'apparaît contre l'objectif.
- **La caméra traverse un panache vers t = 37.** De 6 à 2 m de l'objectif, la vapeur d'une plaque change de matière : un bruit aussi fin en
  tout sens, porté d'un bloc par le vent et la montée. Les enseignes plus loin dans l'axe du regard l'éclairent aussi (`SteamSigns`). Elle se
  raréfie bien avant la limite du panache, qui se verrait sinon, de si près, comme une coupe droite. Le décalage de ce bruit, dans
  `PlumeSteam`, est réglé pour t = 36 à 37,5 : si le trajet ou une plaque change,
  `The_camera_goes_through_curls_and_holes_never_an_even_veil` le dit, et il est à rechoisir.

## L'objectif et le film (`VilleLensBlur`, `VilleLensFilm`)

- **Flou de l'air** (`LensLook.AirBlur`) : rien avant 18 m, deux tiers à 108 m, ajouté au flou de l'objectif.
- **Objets proches et flous** (`StreetPrefilterPS`, `NearBlockPS`, `NearPS`, `StreetPS`, ville seulement) : un poteau ou un store très flou
  est ôté de la demi-image, et le décor voisin y prend sa place. Il est flouté à part, puis posé par-dessus, étiré par son mouvement : son
  bord est doux des deux côtés (test). En approchant, il est d'abord posé (`NearShare`), puis ôté du décor (`NearGone`, test) : environ de 4
  à 3,4 m sur le trottoir et de 3,2 à 2,7 m dans la ruelle, selon la mise au point. Le sol reste juste sous le seuil : 0,264 du plus grand
  flou, pour 0,265.
- **Autour de lui**, sous le bord doux qui déborde, le décor passe peu à peu du net à la demi-image. Ce passage est long et finit quelques
  pixels avant le contour (test) : plus court, il dessine un trait fin ; plus près du contour, il laisse des points de la couleur du poteau.
  La profondeur porte le décalage de l'anticrénelage, la couleur non : lues au même endroit, elles font trembler le bord ou les motifs
  (tests). Ailleurs, l'image est celle de la chaîne commune (test).
- **Halo sans dents** (`SmoothPS`, ville seulement) : après le rassemblement, chaque pixel de la demi-image prend la moyenne de ses voisins
  de même flou, cinq en largeur et trois en hauteur (test). Trois en largeur laissent des trous : la spirale tourne de 5/9 de tour d'un
  pixel au suivant. Écart entre voisins sous les lampadaires, sans puis avec : 99 et 22 niveaux en 1440p, 97 et 17 en 1080p, 113 et 18 en
  4K, 51 et 26 en mode léger. En 1080p et en mode léger, ces dents n'existaient que quand la caméra se tourne vers le coin, de 66 à 76 s.
  Les petites ampoules lointaines en sortent un peu plus larges, à lumière égale. Le désert, qui partage le fichier, n'a ni cette passe ni
  celles des objets proches : il garde `PrefilterPS`, `GatherPS` et `ComposePS`.
- **Franges de couleur** (`Aberration`) : 0,0012 ; dans les coins, en 1440p, le rouge et le bleu s'écartent du vert de 0,9 pixel, chacun de
  son côté. À 0,0028, un fil d'eau se séparait en trois.
- La netteté est dans `VilleLensFilm` : le masque flou commun cernait les néons de noir.
- `ville_lens_film.hlsl` sert **aussi** à la Terre, au désert, au trou noir et aux gouttes : leur `FlarePS` ne bouge pas d'un octet. La
  ville a le sien (`GhostSourcePS`, `SoftFlarePS` : sources étalées sur un rond, bords effacés, spline cubique) : lues telles quelles, ses
  enseignes, grandes et coupées par le bord de l'image, y laissaient des panneaux fantômes à coins droits.

## Mesures

Release, capture hors écran, `MAUS_VILLE_SANS=attente`, rien d'autre sur la carte. Durée d'une image, en millisecondes :

| Instant | Direct3D 12, 1440p | Direct3D 11, 1440p | Mode léger, 720p | Mode léger, 720p, puce AMD |
|---|---|---|---|---|
| t = 5 (rue) | 53,5 | 58,9 | 6,3 | 88 |
| t = 16 (rue) | 55,3 | 60,3 | 6,5 | 87 |
| t = 30 (rue) | 54,3 | 59,2 | 6,5 | 88 |
| t = 36 (vapeur traversée) | 55,8 | 61,8 | 5,1 | 89 |
| t = 48 (trottoir) | 52,7 | 58,1 | 5,2 | 92 |
| t = 60 (trottoir) | 55,7 | 60,7 | 5,3 | 96 |
| t = 69 (trottoir) | 55,2 | 60,5 | 5,2 | 92 |
| t = 76 (coin) | 48,4 | 52,9 | 4,7 | 83 |
| t = 84 (entrée de la ruelle) | 42,0 | 45,2 | 4,5 | 79 |
| t = 90 (ruelle) | 40,5 | 43,4 | 4,3 | 81 |

- Trois premières colonnes : RTX 2080 Ti. Dernière : puce graphique d'un Ryzen 9 9900X3D. Mode léger en Direct3D 12.
- Avant la refonte du sol, des murs et des reflets, sans rayons : 38 ms dans la rue en 1440p, le même jour.
- Chargement en 1440p, shaders livrés déjà compilés, 24 cœurs logiques : 3,1 à 3,2 s ; la toute première fois, où le pilote finit tous les
  shaders, 3,6 à 4,1 s ; en Direct3D 11, 2,6 à 2,8 s. Avant le découpage décrit dans « Le chargement » : 5,4 à 7,2 s, et 10,9 à 12,0 s la
  toute première fois.
- Mémoire vidéo en 1440p : environ 2,3 Go (compté). Postes comptés : matières environ 1 Go, dont 715 Mo de photos (75 Mo en tout en mode léger) ; rayons
  environ 0,55 Go ; atlas des ombres 0,27 Go.
- Lumière volumique : 7,5 à 9 ms dans la rue, 3 ms dans la ruelle (1440p, mesure d'avant la refonte).
- Direct3D 11 et 12 donnent la même image : 0,2 niveau d'écart moyen sur 255 au plus (25/12/2026, avant les passes des objets proches).
- Processeur : la durée d'un pas selon le nombre de fils est écrite en tête de `VilleCpuWorkload` (ordre de grandeur). L'essai
  `Cost_figures_are_written_for_the_notes` la refait et l'écrit dans sa sortie.

## Leçons

Rayons :

- `discard` n'arrête pas un gros shader : 8 % de pixels vivants coûtaient autant que 24 %. Les paquets de 32 pixels presque vides coûtent
  plein tarif : d'où le tri des points touchés en listes, une par matière.
- La réunion avec les voisins mesure ses directions depuis le départ du rayon, pas depuis la surface : 2 cm d'écart effacent un reflet net à
  1 m.
- L'anticrénelage pondère par la luminance : un signal bruité y perd de l'éclat. Plus de voisins = traînées plus fortes.
- Compilateur : une boucle avec un « pop » à l'intérieur donne X3551 ou X3557 ; `groupshared` dans un fichier de pixel shader donne X3579.
- Une constante globale de plus, ou `8u` au lieu de `8`, change le code compilé d'un shader. Pour prouver qu'un retrait ne change rien,
  comparer les fichiers compilés (`.dxbc`) par nom de shader.

Sol et reflets :

- À leur luminance entière (environ 800), les lampadaires couvrent les néons dans le sol : 0,35 (`LampReflectionShare`).
- Un bruit qui se répète fait des rangées de briques en vue rasante : il s'efface avant que ses carreaux ne s'alignent, et ce qui reste au
  loin vient d'une carte qui ne se répète pas. Un bruit de quelques centimètres dans la carte des dégâts fait du coton.
- La pente d'une paroi de trou mise dans la normale fait un trait de feutre noir. Une marche droite de 3 mm (bord d'un rapiéçage) fait une
  baguette dorée sous une lampe. La photo d'une paroi doit avancer avec la profondeur, sinon c'est un code-barres.
- L'ombre propre d'un trou est celle d'une seule lampe (0,65 environ), sinon c'est de l'encre.
- Une zone sèche sans aucun reflet, au milieu de la traînée des phares, passe pour un trou dans la route : de loin, où le regard rase le
  sol, le reflet y baisse moins (`MatDry`), et le bitume sec garde un reflet large et terne.
- Mode léger : mélanger l'image nette et la première traînée doublait les contours : `FineMirror` calcule le flou voulu. Deux lectures en
  travers à ± 1 écart type, comme dans `ville_reflections_streak.hlsl`, les doublent aussi quand la traînée s'élargit ; quatre l'évitent.

Matières et débris :

- Un gros shader de matières se compile en plusieurs minutes : pas de copies inutiles de `KitMaterial`, un seul chemin par famille.
- `MaxBy` dans une boucle de placement prenait un tiers du temps : une boucle simple donne les mêmes pièces.
- Le grain fin des murs (`fine` dans `MatWall`) revient tous les 53 cm : passé par un seuil net, il pose la même tache en rang sur toute la
  façade. Pour des taches, prendre `large` (11 m), et juger sur un grand morceau de mur.
- Un carreau trempé a un reflet d'environ 0,05 rad de large : penché davantage, il s'allume ou s'éteint tout seul. Les carreaux décollés
  restent à ± 0,0225 rad par axe, les fendus à 0,012 (`WallTileOdd`).
- `WallPick` donne une suite régulière : pour des longueurs de mots ou de lignes, prendre `Hash31` ou `Hash33`.

Pluie :

- Une loi de diffusion en pointe (Henyey-Greenstein, g = 0,75) allumait 75 fois toute goutte alignée sur une source : barres grises sur toute
  façade portant une lampe. Sans `stries`, elles disparaissent : c'est ainsi qu'on les reconnaît.
- Pétillement : diviser l'image par l'albédo prenait le reflet pour de la lumière reçue, multipliée par 17 : du sel blanc partout.
- Filets réguliers sous les stores : une grille de tirets.
- Une goutte de rayon nul (`smoothstep` à bornes égales) donne n'importe quoi : case sèche par un masque (`MatDropLayer`).
- Une goutte bombée de quelques pixels rendait la vitre rugueuse, et l'éclat d'un néon y passait en petits carrés : hors mode léger, la vitre
  reste plane sous ses gouttes (`MatGlass`, test).
- Un seuil sur la teinte se règle sur de vraies images : un néon à cœur blanc garde un peu des trois couleurs, et passait pour pâle.
- Couper un reflet pâle en lames trop sombres fait un zèbre, puis au loin un code-barres : mieux vaut une image adoucie et des rides fines.
- L'eau d'une rigole aux rides trop hautes met en pétales la traînée d'un néon : des rides basses, étirées dans le sens du courant.

Air :

- `VolumeScale` à 1,6 : cône trop fort et fond de rue laiteux ; d'où 0,55. Marche aux trois quarts au lieu de la demi-résolution : 11 ms de
  plus pour 0,05 niveau d'écart sur 255.
- Ruelle laiteuse : un petit surplus de brume y suffit (`MistAlleyExtra` reste à 0), comme la brume comptée deux fois dans les lampes de mur.
- Vapeur trop clairsemée et trop sombre : invisible. Une image de contrôle (boîtes en rouge, vapeur en vert plat) dit si la logique est
  juste. Trop de vent en hauteur : le panache couché devant une façade éclairée ne dit plus d'où il sort.
- Donner le mouvement de la vapeur à l'anticrénelage commun délave les enseignes vues à travers : essai abandonné, seul l'historique de
  l'air la suit.
- Une matière attachée aux tranches d'un panache couché par le vent s'étire le long de son axe : filets de loin, drap rayé de près.
- Un ciel plus clair ne doit pas éclaircir la brume : `AirSky` est à part.
- `AirShadow` lisait quatre lignes par vue d'ombre au lieu de six : seule la vue 0 était juste. Passer par `ShadowProject`.

Image et plan :

- Contraste de 1,3 : ciel et façades écrasés au noir. Exposition adaptative : abandonnée, elle ferait varier l'image.
- En mode léger, une parcelle coupée par la ruelle donnait une vitrine de largeur négative : `AddShops` la saute.
- Police : « ン » au trait trop droit se lit « ソ ».
- Un store sort de plus d'un mètre : à la vitrine qui touche la ruelle, sa tranche passait le coin du mur et s'arrêtait dans le vide. Cette
  vitrine n'en a jamais.
- Une petite face tournée droit vers l'entrée de la ruelle n'est qu'effleurée par les lampes : noire, elle passe pour un trou. Les appuis des
  petites fenêtres ont donc les bouts taillés en long biais (`VilleAlleyMeshes.Sill`).
- Objet proche et flou : une spirale fixe, et non tournée à chaque point, montre les lampes cachées en petites copies ; sans affaiblir les
  points vifs du remplissage, une lampe s'étale sous le poteau ; un seuil en pixels, et non en part du plus grand flou, laisse des bords
  coupés, surtout en mode léger.

## Ce qui manque

Par ordre d'effet sur l'image :

1. **Ruelle** : ses lumières n'ont pas d'ombre dans sa brume.
2. **Vitrines lointaines** sans ombre : l'atlas est plein.
3. **Lueur des enseignes** : la vapeur qui passe devant ne la cache pas.
4. **Fenêtres à plus de 165 m** (115 m en mode léger) : une lumière peinte sur la façade, pas une pièce. Quand l'immeuble passe sous cette
   distance, les vraies baies la remplacent d'un coup, avec la même lumière à un quart près (test) ; balcons, descentes d'eau et
   climatiseurs, eux, apparaissent.
5. **Seuil de mouvement de l'objectif** (`ComposePS`) : sous 0,75 pixel pendant la pose, le flou est calculé en pleine définition ;
   au-dessus, en demi-image. Au passage (t = 41, 54,5 et 65 s environ en 1440p), le halo des lampes change d'un coup. La ville a sa propre
   entrée (`StreetPS`, qui appelle `ComposePS`) : un drapeau comme `WithoutNear` permet de fondre ce passage sans changer le désert.
6. **Détails** : pas de coulures sous les balcons ; les rangs de briques ne tournent pas l'angle ; sacs lisses au-delà de 24 m ; affichettes
   des vitrines très simples ; police limitée à quelques signes ; le ciel n'écrit pas de mouvement ; de 4 à 6 m, un objet peu flou garde un
   bord coupé. En mode léger, l'entrée de la ruelle est sombre vers t = 76, et le palier de son escalier de secours change de forme vers
   t = 85,5.
7. **Code** : un retard du processeur de plus d'une seconde, lu d'un coup, est compté comme un saut ; les unités de `Publish` sont comptées
   avec celles des pas ; `Prepare` n'a pas de limite totale (60 s par calcul), alors que le chargement n'attend que 20 s.

## Non vérifié

- Le mode normal sur une autre carte que la RTX 2080 Ti : jamais lancé.
- La mémoire vidéo en 4K : environ 3,4 Go (comptée, pas mesurée), au-dessus du plafond, qui vise le 1440p. Le temps y est mesuré : 111 à
  118 ms dans la rue, 87 à 90 dans la ruelle.
- La ville entière, en plein écran, depuis sa refonte : vue en images seulement, hors écran (l'ancienne a été regardée en entier).
- Le temps par image et le retard du sol pendant une passe continue de 96 s.
- Le mode léger en mouvement : regardé image par image seulement.
- En mouvement : la rigole de la ruelle (t = 91 à 95) et les étagères au loin, regardées en suites de huit images seulement.
- Aucun essai n'empêche le retour des taches en rang sur les murs, ni celui d'une tôle de néon brillante.
