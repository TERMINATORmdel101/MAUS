# Désert et tempête de sable : note technique

Benchmark 2.0, 96 s. Hors de la passe normale : `--scene desert` seulement, sans score, sans référence, sans texte traduit. Tout
est calculé, aucun fichier n'est repris. Longueurs en mètres ; x positif est à gauche de l'image, z avance vers la tempête.

## Ce que la scène montre

Un lent travelling au ras des dunes, vers un mur de sable (haboob) qui avance, passe sur la caméra et l'engloutit.

| Temps | Image |
|---|---|
| 0 à 40 s | Couloir entre de grandes dunes à crêtes vives, sable qui court au sol ; au loin, le mur ocre en volutes |
| 40 à 80 s | Le mur accélère (1,3 km à t = 60) ; panaches sur les crêtes ; soleil réduit à un disque voilé, lumière qui tombe |
| 80 à 84 s | Tête sombre qui roule à quelques dizaines de mètres |
| 84 à 96 s | Dedans : on voit à 20 ou 40 m, bouffées d'un orange sombre emportées par le vent, grains qui filent, soleil éteint |

- **Caméra** (`DesertCamera`), une seule, fonction du temps : couloir entre deux crêtes cherché une fois (`PathOffset`) ; 1,45 m/s
  vers le mur ; départ à 7 m à droite du pied de la grande face d'avalanche, dont elle s'écarte de 0,2 m/s ; 1,25 m au-dessus du
  point le plus haut à 3 m, lissé, jamais à moins de 0,9 m du sol. Regard levé de 2,5 à 5°, champ de 38 à 33°, T4, pose de 1/48 s,
  mise au point de 60 à 40 m.
- **Tempête** (`DesertStorm`), fonction du temps seul, jamais du processeur : front à 3 300 m, 31,5 m/s, puis il accélère dès
  t = 40 et passe sur la caméra vers t = 84, à 54 m/s ; mur de 950 à 1 250 m ; force = exp(−distance du front / 1 400), qui règle
  le vent (6 à 20 m/s), la brume et les voiles.
- **Exposition** (`DesertLook`) : 0,85 au début, 0,9 à t = 40, 1,05 à 70, 1,2 à 84, 1,6 à la fin. Elle ne rattrape qu'une partie
  de la lumière qui tombe.

## Route d'une image (`DesertScene`)

1. Reprise du dernier état du processeur, sans attente pendant une mesure, puis `DesertAir.SendVeils` : ses voiles vont dans une
   texture (`CopyVeilPS`, t13).
2. `DesertGround` (`desert_ground.hlsl`) : sol et ciel, plein écran en 6 bandes (une commande trop longue ferait arrêter la carte
   par Windows). Écrit la lumière, le mouvement et la profondeur (`SV_Depth`).
3. `DesertAir.Draw` (`desert_air.hlsl`) : marche dans l'air aux 3/4 de la définition, en 4 bandes (`MarchPS`), historique
   reprojeté et borné, gardé à 0,9 (`SettlePS`), pose en pleine résolution qui suit les bords (`ComposePS`).
4. Anticrénelage temporel commun.
5. `DesertLens` : profondeur de champ, flou de l'air qui grandit avec la distance et la tempête, flou de mouvement. Avec
   `--camera`, l'image reste nette.
6. `DesertGrains` : les grains du processeur devant l'objectif, un par un. Ils portent leur propre flou.
7. `DesertFilm` (voile, reflets internes, balance, grain), puis halo et courbe communs.

Pas de lancer de rayons matériel. Registres : b0 = `FrameConstants`, dont `Params0` à `Params2` viennent de
`DesertStorm.Constants` ; b1 = `DesertShared` (fenêtre des voiles, puis `Module0` à `Module3`, propres à chaque passe). Textures
communes (`BindCommon`) : t10 champs proches, t11 champs lointains, t12 bruit, t13 voiles ; t8 profondeur, t14 volutes du mur.

### Le sol (`DesertTerrain`, `desert_common.hlsli`, `desert_ground.hlsl`)

- Grandes dunes transverses (150 m), dunes secondaires tournées de 58° sur leur dos (41 m), fond lent. Seuls les champs lents
  (déformation de la phase, hauteur, fond) sont cuits au chargement : deux grilles de 2048², 4 km à 2 m près et 32 km à 16 m près.
- Le profil d'une dune (dos bombé, crête vive, face d'avalanche à 32°, creux arrondi) se calcule à chaque lecture, d'après une
  phase jamais filtrée : crêtes nettes à toute distance, et rien ne se répète.
- Marche de 260 pas au plus vers le sol, 56 vers le soleil. Sable : une teinte par dune, veines et bandes, rides du vent cassées
  en tronçons et nouées en Y, famille plus ancienne qui les croise, coulées de la face, grain à toute distance, paillettes de
  près.
- **Deux vents** : `DesertTerrain.DuneAxis` a formé les dunes (vers la droite de l'image) ; `DesertStorm.Wind`, venu du mur, mène
  les rides, les voiles et le processeur.

### L'air, le mur, les voiles (`desert_air.hlsl`)

- Le long d'un rayon : 44 pas jusqu'à 160 m, 14 jusqu'au mur, le mur, 6 après lui, 16 dans les 3 derniers mètres au-dessus du
  sable (voiles), puis la couche de saltation en une lecture (`SaltationSheet`).
- **Soleil voilé** (`SunDepth`) : intégrale exacte de la brume, plus cinq lectures du mur. Le bleu est arrêté davantage
  (`DustTint`). `WallGaps` : quelques trous dans le mur vers le soleil, lus au point où le rayon traverse la face, le même pour
  tout le rayon ; ce sont les rais, discrets. L'ombre des dunes est lue dans l'air (6 pas).
- **Mur** (`WallMarch`) : volutes cuites au chargement (`DesertBillows` : boules sur quatre échelles, tuile de 1024² lue à deux
  tailles, l'une tournée, qui montent à 5 et 9 m/s). Entrée cherchée en 40 pas puis resserrée ; ensuite 72 pas au plus, le double
  dans le mur, qui suivent la distance à la surface.
- **Lumière du mur** (`WallLight`) : liseré là où l'ombre propre vers le soleil s'ouvre, dessus des bourgeons éclairé par le ciel,
  dessous sombre, lueur qui descend du sommet. Dedans, bouffées de 5 à 40 m (`SwirlAt`).
- **Voiles** : près de la caméra, le compte de grains du processeur ; au loin, un champ de rafales calculé par la carte
  (`FarVeil`). La carte donne la forme fine : fils qui serpentent (`SandSnakes`), filets, panaches des crêtes.

## Répartition des fichiers

| Fichier | Rôle |
|---|---|
| `DesertScene.cs` | Route d'une image, fil du processeur, réglages d'essai |
| `DesertFrame.cs` | Constantes b1, ce que reçoit un module, cibles et textures communes |
| `DesertStorm.cs` | Front, vent, brume, soleil ; `DesertLook` : exposition, étalonnage, film, flou de l'air |
| `DesertCamera.cs` | Trajet, regard, champ, mise au point |
| `DesertTerrain.cs`, `DesertGround.cs` | Champ de dunes et grilles cuites ; passe du sol |
| `DesertAir.cs`, `DesertBillows.cs` | Envoi des voiles, marche, historique, pose ; volutes cuites |
| `DesertLens.cs`, `DesertGrains.cs`, `DesertFilm.cs` | Objectif ; grains ; film |
| `Cpu/DesertSand.cs`, `DesertCpuThread.cs`, `DesertCpuFrame.cs` | Vent et grains ; fil ; état publié |
| `Shaders/desert_common.hlsli` | Constantes, sol, tempête, ciel, lecture des voiles |
| `Shaders/desert_ground.hlsl`, `desert_air.hlsl`, `desert_grains.hlsl` | Sol et ciel ; air, mur, voiles ; grains |

Ailleurs : `CreateScenes` (`BenchmarkProgram.cs`), `Maus.Bench.csproj`, `tests/Maus.Core.Tests/Workshop/DesertSceneTests.cs` et
`DesertRayTests.cs`.

## Règles

- Mêmes formules en C# et en HLSL, à changer ensemble : `DuneProfile` et la hauteur du sol, les tailles et les axes des dunes,
  `DesertShared`, `DesertGrain`. La caméra et le processeur lisent le même sol que la carte.
- Les fichiers de `Scenes/Ville` servent aussi à la ville : les appeler, ne pas les changer pour cette scène seule.
- Pas de `T(` (un test exigerait les traductions) ni de `unsafe`. Nom d'un shader unique dans tout le benchmark.

## Échelle de lumière

Unités de l'image HDR, avant exposition : soleil (1 ; 0,9 ; 0,76) × 3,4 avant la poussière, son disque 9 000 fois plus vif ; ciel
clair 0,2 au zénith et 0,5 à l'horizon (luminance) ; lumière du ciel sur le sol 0,26, bleutée par temps clair, brune sous la
tempête ; seuil du halo 3. Soleil à 15° de hauteur, devant la caméra, un peu à droite.

## Le processeur

Pas fixe de 1/30 s. Tout le calcul sert l'image : il n'y a aucune charge de mesure.

- **Vent** : rafales sur une grille de 2 m (advection semi-lagrangienne, projection en 10 itérations de Jacobi), accélérées sur
  les pentes au vent (+60 % au plus) et abritées derrière les crêtes (−30 % au plus, si la crête est vue à plus de 20°, cherchée
  jusqu'à 60 m), puis grille de 1 m prête à lire. Six tourbillons de poussière.
- **Grains** : 2,1 millions, dont 1,5 dans la fenêtre des voiles (96 × 128 m, qui suit la caméra) et 0,6 dans une boîte devant
  l'objectif. Saltation (seuil de frottement 0,24 m/s, bonds freinés par l'air, rebond ou dépôt), suspension des plus fins
  (vitesse verticale de Langevin), retombée des panaches. Chaque grain ne dépend que de son numéro et du pas : même résultat à
  tout nombre de fils (test).
- **Publié** : par case de 50 cm, le nombre de grains en saltation et en suspension ; puis les grains en l'air de 12 cm à 14 m
  devant l'objectif, 65 536 au plus.
- **Fil** (`DesertCpuThread`) : priorité abaissée. Le rendu ne l'attend jamais, sauf en capture (`AcquireExact`, images
  reproductibles) et après un saut du temps. Au-delà d'une seconde de retard, la simulation saute. Sans assez de mémoire, la carte
  calcule seule ses voiles. Son bilan s'affiche à la fin.

## Réglages d'essai

- `MAUS_DESERT_SANS=sol,air,flou,grains,film,processeur` enlève ces parties ; `attente` : capture sans attente du pas exact du
  processeur, pour le chronomètre seulement (images non reproductibles).
- Mode léger (`--resolution 720p`, `MAUS_LIGHT`) : air à la moitié de la définition, 20, 24 et 6 pas au lieu de 44, 72 et 16, sol
  en 140 et 24 pas, sans paillettes, 0,21 million de grains. Jamais capturé.
- `DesertSceneTests` vérifie aussi, sans carte graphique : chaque shader préparé avec MAUS, en mode normal et léger, profil des dunes, grille cuite contre
  formule, caméra au-dessus du sable, tempête qui approche ; il affiche la durée d'un pas. `DesertRayTests` : rayons à moins d'un
  centième de pixel du calcul en double.

## Compiler et regarder

```
dotnet build src/Maus.Cli/Maus.Cli.csproj -c Release
cd src/Maus.Cli/bin/Release/net10.0-windows10.0.22621.0
.\maus.exe --benchmark --scene desert --capture DOSSIER --times 5,30,60,90 --resolution 1440p --size 2560x1440 --lang fr
```

Jamais le plein écran pour un simple essai : il bloque le PC. `--capture` rend sans fenêtre et écrit des PNG ; autres options et
règles communes dans `Scenes/Ville/PLAN.md`. Les shaders sont compilés en fabriquant MAUS (`dotnet build`, plusieurs minutes si un fichier commun change) : après chaque
changement, refaire une capture. Ajouter t = 80 et 95 aux instants : c'est là que la scène change le plus.

## Mesures

Release, 2560 × 1440, Direct3D 12, RTX 2080 Ti, capture hors écran avec `MAUS_DESERT_SANS=attente`, trois lancements à la suite :

| Instant | ms par image |
|---|---|
| t = 5 | 54,8 / 54,8 / 55,1 |
| t = 30 | 53,6 / 53,8 / 54,2 |
| t = 60 | 51,4 / 51,8 / 51,9 |
| t = 80 | 39,8 / 39,9 / 39,9 |
| t = 90 (dans le mur) | 45,9 / 46,0 / 46,2 |
| t = 95 (dans le mur) | 36,8 / 36,8 / 36,8 |

- La scène vise plus de 33 ms par image sur cette carte, par un surcoût qui se voit. D'où deux fois plus de pas dans le mur, qui
  coupe la marche très tôt.
- Le mur détaillé et les voiles élargis ont ajouté 3 à 8 ms. L'air aux 3/4 de la définition au lieu de la moitié en a ajouté
  environ 13, à t = 30. Avant ces deux changements, au même instant : air 13 ms, sol et chaîne commune 9, objectif, grains et film
  3,3.
- Processeur, 10 fils de travail sur 12 : 59,8, 56,6 et 60,3 s de calcul pour 13,5, 11,6 et 14,0 s de capture. Un pas : 18,4 ms
  pour 1,8 million de grains, pas remesuré à 2,1. Avant le mur détaillé : 3,5 à 5 cœurs occupés, 1 à 2 pas de retard au pire, 0,8
  à 3,3 s pour se remettre d'un saut du temps.
- Une capture qui attend le processeur affiche plus : ce n'est pas une mesure.

## Leçons

- **Tremblement** : avec un plan proche à 5 cm et un plan lointain à 30 km, `RayDirection` faisait sauter l'image d'environ un
  pixel et demi. Les rayons viennent de `ViewRayDirection` (`common.hlsli`, voir la note de la Terre).
- **Bandes sombres dans le sable**, à t = 90 : ce n'était pas une erreur de lumière, mais du sable nu entre deux traînées vues
  dans l'axe du vent (elles disparaissent sans le processeur). Remèdes, dans `BlownSand` : traînées élargies en travers du vent,
  fond de voile entre elles, part du champ lointain dans la fenêtre du processeur. Un fond de suspension trop fort (0,15) fait une
  nappe laiteuse : il est à 0,06.
- **Éventail de traits devant le mur** : la pente des volutes ne dépend que du travers et de la hauteur ; recopiée le long de
  l'amont dans les filets et le cœur, elle dessinait des traits vers le point de fuite. `WallLight` ne la garde qu'à la surface.
  Les traits en étoile qui restent sont des grains qui viennent droit sur l'objectif : c'est juste.
- **Flou de l'air devant le mur** : pour l'objectif, le mur compte comme l'infini ; à quelques dizaines de mètres, il était donc
  tout flou. Le flou retombe à 30 % quand le front est à moins de 500 m.
- **Soleil dans le mur** : il en restait un soupçon une fois la caméra engloutie. Il s'éteint, et la pose garde un plancher de
  transmission de 1e-9.
- **Grains devant l'objectif** : ils se détachaient mal du sable. Ils sont éclairés aussi par la poussière autour d'eux, effacés
  par celle qui les sépare de l'objectif, et un grain en suspension sur trois est dessiné en sable moyen.
- **Fils de sable** : de longs traits raides, presque blancs vus de biais. Ils sont cassés en bouts inégaux, moins blancs et moins
  opaques.
- **Rides** : l'espacement varie par une déformation de la phase, jamais par une longueur d'onde qui multiplierait la position,
  sinon la pente explose loin de l'origine. La déformation plus raide que les rides fait les jonctions en Y.
- **Air aux 3/4** et non à la moitié : les voiles sont des filets de quelques dizaines de centimètres, et le bord des volutes se
  découpe sur le ciel.
- **Capture sans attente** : à t = 60, l'écart entre deux images voisines double une fois sur deux, car le processeur avance à
  30 pas par seconde. Ce n'est pas un défaut de la carte.

## Repris d'autres scènes, à mettre en commun

- Appelés tels quels : `VilleCpuPool`, `VilleCpuExchange<T>`, `VilleCpuLoad`, `VilleCpuReport`, `VilleCpuView`, `VilleCpuClock`,
  `VilleCpuThread.DefaultWorkers`, `VilleKeys.Smooth`, `VilleAtmosphere.NoiseTile`, `FilmLook`, `LensLook`, `VilleDevelopment`
  (`IsCapture`, `TakeCaptureTurn`), shaders `ville_lens_blur.hlsl` et `ville_lens_film.hlsl`.
- **À mettre en commun plus tard** :
  - `DesertLens` est `VilleLensBlur` avec la caméra et les réglages en paramètre ;
  - `DesertFilm` est `VilleLensFilm` qui reçoit son `FilmLook` au lieu de lire celui de la ville ;
  - `DesertCpuThread` est `VilleCpuThread` sans charge de mesure, pour un autre type de résultat : une version commune
    `CpuThread<TFrame, TWork>` remplacerait les deux ;
  - `SettlePS` et `ComposePS` de `desert_air.hlsl` reprennent ceux de `ville_atmosphere.hlsl` ; `MarchPS` est propre à cette
    scène.

## Ce qui manque (par ordre d'effet sur l'image)

1. **Mur** : à t = 80 à 84, la tête reste douce, à contre-jour, sans liseré de près ; dedans, les bouffées se lisent mais restent
   floues.
2. **Voiles** : à t = 80, une tache plus sombre au centre bas (sable nu du processeur) et une nappe un peu laiteuse ; quelques
   fils font des boucles.
3. **Rides** : à t = 60, celles de la face restent un peu régulières ; ombres bleutées peu visibles sous la tempête.
4. **Composition** : aucune crête franchie sur ce chemin ; aucun repère au loin (poteaux, piste) pour donner l'échelle.
5. **Sable de près** : ni grain par grain, ni rides qui bougent sous le vent.
6. La version détaillée de `WallSigma` (`desert_common.hlsli`) n'est plus appelée : la marche du mur a sa propre densité
   (`WallDensity`).

## Non vérifié

- Passe continue de 96 s : le fil du processeur n'a tenu ses pas qu'en capture. Sur 6 cœurs, il prendrait sans doute du retard et
  sauterait (le bilan le compte).
- Le passage du front sur la caméra (t = 82 à 86), jamais vu en continu : il peut paraître brusque.
- Scintillement : seulement des suites de 8 images à t = 5, 30, 60 et 90, sans défaut vu.
- Mode léger et Direct3D 11 : les shaders compilent, aucune capture. RTX 5080 : aucune mesure.
