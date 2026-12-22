# La Terre vue de l'orbite : note technique

Benchmark 2.0, 96 s. Au catalogue (`BenchmarkSuite`) : en démonstration, sans score, dans la suite livrée ; notée dans la suite
nouvelle, avec une référence encore provisoire ; ou seule, par `--scene terre`. Quatre images de la NASA (domaine public) sont livrées à
côté de MAUS.exe, dans `Assets/Terre` ; tout le reste est calculé.

## Ce que la scène montre

Orbite basse à 400 km, en accéléré comme les films des stations : 0,55° de trace au sol par seconde, environ 120 fois le vrai. La
trace part de l'Atlantique (20° N, 35° O, plus 4,4° d'avance : `TrackLead`), cap au nord-est, vers la Méditerranée.

| Temps | Image |
|---|---|
| 0 à 24 s | Jour : on regarde en arrière, vers le soleil, son reflet sur la mer et les nuages |
| vers 30 s | Coucher : le soleil touche le bord de la Terre, couches orange et bleues de l'air |
| 32 à 68 s | Nuit sous la lune, regard vers l'avant : villes du Maroc, d'Espagne et d'Italie, lueur de l'air, éclairs |
| vers 70 s | Lever, devant la caméra : nuages roses |
| 76 à 96 s | Jour revenu, reflet du soleil devant |

Tout ne dépend que du temps : soleil, regard, plongée, champ et roulis sont des tables de `TerreCamera`, l'exposition une table de
`TerreLook` (1 de jour, 45 de t = 39,5 à 63).

## Route d'une image (`TerreScene`)

1. Reprise du dernier état du processeur, sans attente pendant une mesure ; envoi des éclairs, et du vent s'il est neuf.
2. `TerreFlowPS` : le tampon du vent devient une texture filtrée, seulement quand le vent a avancé.
3. `TerrePS` (`terre_orbit.hlsl`) : plein écran en 16 bandes (une commande trop longue ferait arrêter la carte par Windows),
   5 rayons par pixel en suite R2. Pas d'anticrénelage temporel : éclairs et nuages laisseraient des traînées.
4. `TerreLensFilm` (voile, reflets internes, grain), puis halo et courbe communs.

Ce que calcule un rayon :

- **Air** : 64 pas tramés ; Rayleigh et Mie en diffusion simple, ozone, diffusion multiple approchée au crépuscule ; transmittance
  vers le soleil lue dans une table faite au chargement (`TerreAtmosphere`, paramétrage de Bruneton 2017) ; ombre de la Terre avec
  la pénombre du disque solaire ; ombre des nuages dans l'air sous 10 km environ.
- **Nuages en volume** : couverture de l'image de la NASA lue là où le vent l'a poussée, plus les enclumes des orages ; de 1,2 à
  16 km, sommet qui monte avec la couverture ; 96 pas au plus, extinction 4,5 par km, quatre lectures vers le soleil jusqu'à
  5,5 km, diffusion multiple par octaves (Wrenninge), effet « poudre ».
- **Sol** : surface de juillet, relief exagéré trois fois pour la lumière rasante, détail calculé qui casse le flou de près, ombre
  des nuages sur quatre lectures ; mer : reflet du soleil de Cox et Munk à vent variable, Fresnel, ciel.
- **Nuit** : villes orangées, plus blanches au cœur, et base des nuages orangée au-dessus d'elles ; éclairs dans les nuages ;
  lueur de l'oxygène à 97 km (couche de ± 2 km) ; étoiles ; clair de lune sur nuages, mer, terres et air.
- **Soleil** : disque assombri au bord ; le rayon rasant est courbé vers la Terre (réfraction, 1,2° au plus), ce qui l'aplatit.

Unités : kilomètres, centre de la Terre à l'origine, pôle nord en +y, longitude 0 en +x, est vers −z.

## Répartition des fichiers

| Fichier | Rôle |
|---|---|
| `TerreScene.cs` | Route d'une image, constantes b1, réglages de travail et d'essai |
| `TerreCamera.cs`, `TerreLook.cs` | Orbite, soleil, lune et regard ; exposition, étalonnage, éclat des sources |
| `TerreAtmosphere.cs` | Coefficients de l'air, table de transmittance |
| `TerreTextures.cs`, `Assets/` | Images de la NASA et leurs niveaux, texture de détail calculée ; fichiers lus et contrôlés par `Render/SceneFiles.cs` |
| `TerreLensFilm.cs` | Objectif et film |
| `Cpu/TerreWeather.cs`, `Cpu/TerreCpuThread.cs` | Vent, orages, éclairs ; fil du processeur |
| `Shaders/terre_common.hlsli`, `terre_orbit.hlsl` | Constantes, ressources, lois de diffusion ; les deux passes |

Ailleurs : `CreateScenes` (`BenchmarkProgram.cs`), trois lignes de `Maus.Bench.csproj`, la section NASA de
`THIRD-PARTY-NOTICES.md`, `tests/Maus.Core.Tests/Workshop/TerreSceneTests.cs`.

## Règles

- `TerreConstants` et le cbuffer de `terre_common.hlsli` restent dans le même ordre ; les formules de l'air sont écrites deux fois
  (`TerreAtmosphere` et `terre_common.hlsli`) : changer les deux.
- `T(` : seulement le titre et le sous-titre de la scène, avec leurs quatre traductions. Pas d'`unsafe`. Nom d'un shader unique dans tout le benchmark.

## Échelle de lumière

Unités de l'image HDR, avant exposition : soleil 9, lune 0,045, villes 0,05, étoiles 0,004, éclairs 0,03, lueur de l'air 0,35e-5.

La vraie lune est 400 000 fois plus faible que le soleil. Avec une pose de nuit de × 45 seulement, elle est réglée pour que les
nuages et la mer se lisent en gris-bleu, bien sous les villes. Sa direction est fixe dans le monde (`MoonDirection`), devant la
caméra, à 38° au-dessus de l'horizontale au milieu de la nuit ; son disque, au-dessus du cadre, n'est pas dessiné. Rien n'est
calculé pour elle de jour.

## Le processeur

`TerreWeather` avance par pas de 1/60 s, avec le même résultat à 1 et 4 fils (test) :

- vent de fond (alizés, vents d'ouest, Hadley) et 40 tourbillons de Lamb et Oseen qui naissent, dérivent et meurent ;
- déplacement des nuages sur toute la Terre (1 024 × 512), en semi-lagrangien, tous les 0,1 s : jusqu'à 600 km sur le film ;
- 44 orages avec leurs enclumes ; leurs éclairs sont une fonction du temps seul, tirée de façon reproductible, 32 au plus envoyés.
  Les orages 10 et 28 sont déplacés de 20° vers l'ouest après le tirage, hors du champ pendant tout le film : ils se rangeaient
  sur une même ligne au sud de la Sardaigne et leurs nuages se confondaient. Ne pas changer la graine : tous les orages bougeraient.

Le fil (`TerreCpuThread`) tourne à priorité abaissée, sur tous les cœurs sauf deux. Le rendu ne l'attend jamais, sauf en capture
(`AcquireExact`, images reproductibles). Pendant la mesure, un retard se rattrape par paquets de 12 pas au plus, publiés un à un ;
seule une capture saute d'un instant à l'autre. Son bilan s'affiche à la fin : retard le plus grand, nombre de fois où il a dépassé
une seconde, et toute panne du calcul (le rendu continue alors avec le dernier état).

## Images de la NASA

| Fichier | Contenu |
|---|---|
| `terre_surface.jpg` (21,7 Mo) | Blue Marble NG de juillet, réduite de 21 600 à 16 384 de large, qualité 95 |
| `terre_relief.jpg` (10,5 Mo) | GEBCO : 0 à 40 = profondeur de la mer, 72 à 255 = altitude, seuil de la côte 56, qualité 95 |
| `terre_lumieres.jpg` (3,1 Mo) | Black Marble 2016, 13 500 × 6 750 |
| `terre_nuages.jpg` (0,9 Mo) | Blue Marble, 2 048 × 1 024 |

Sources exactes : `THIRD-PARTY-NOTICES.md` (les adresses visibleearth et earthobservatory renvoient vers science.nasa.gov ; les
fichiers viennent de assets.science.nasa.gov, leur hébergement officiel). Le script de réduction (Pillow) n'est pas dans le dépôt.
Mémoire de la carte : environ 1 Go en pleine qualité, dont 683 Mo pour la surface.

## Réglages d'essai

- `MAUS_TERRE_SANS=processeur,film,lune` enlève ces parties ; `attente` : capture sans attente du pas exact du processeur, pour le
  chronomètre seulement (images non reproductibles).
- `MAUS_TERRE_RAYONS=n` (1 à 16) impose le nombre de rayons par pixel.
- Mode léger (`--resolution 720p`, `MAUS_LIGHT`) : 1 rayon, 16 pas d'air, 24 pas de nuages, surface et relief à 4 096 × 2 048,
  vent sur 256 × 128. Jamais capturé.
- `TerreSceneTests` vérifie aussi, sans carte graphique : transmittance plausible, coucher vers 30 s et lever vers 70 s, images
  sous 50 Mo, caméra sans secousse, rayons à moins d'un centième de pixel du calcul en double.

## Compiler et regarder

```
dotnet build src/Maus.Cli/Maus.Cli.csproj -c Release
cd src/Maus.Cli/bin/Release/net10.0-windows10.0.22621.0
.\maus.exe --benchmark --scene terre --capture DOSSIER --times 5,30,60,90 --resolution 1440p --size 2560x1440 --lang fr
```

Jamais le plein écran pour un simple essai : il bloque le PC. `--capture` rend sans fenêtre et écrit des PNG ; autres options et
règles communes dans `Scenes/Ville/PLAN.md`. Les shaders sont compilés en fabriquant MAUS (`dotnet build`, plusieurs minutes si un fichier commun change) : après chaque
changement, refaire une capture.

## Mesures

Release, 2560 × 1440, Direct3D 12, RTX 2080 Ti, capture hors écran avec `MAUS_TERRE_SANS=attente`, trois lancements, rien d'autre
sur la machine, **avant le clair de lune** : 56,0 ms à t = 5, 47,2 à 30, 42,4 à 60, 47,3 à 90 (18 à 24 images/s).

- Depuis le clair de lune, la nuit ne s'allège plus : en 1080p (Debug, indicatif), 47 ms de nuit comme de jour, 31 ms
  au coucher et au lever ; avant, 26 à 31 ms toute la nuit. Pas de nouvelle mesure en 1440p et Release.
- À 3 rayons et 40 pas d'air : 23,7 / 21,4 / 18,6 / 20,8 ms. La scène vise plus de 33 ms par image sur cette carte, par un surcoût
  qui se voit : d'où 5 rayons et 64 pas. L'ombre des nuages dans l'air coûte environ 3 ms à t = 5.
- Une capture qui attend le processeur affiche plus (jusqu'à 62 ms à t = 30) : ce n'est pas une mesure.
- Chargement (Release) : 2 s. Mode léger (720p, Release) : 1,6 à 2,1 ms sur la RTX 2080 Ti, 33 à 39 ms sur la puce graphique d'un
  Ryzen 9 9900X3D.
- Huit images de suite : écart moyen d'une image à la suivante 0,4 à 1,5 niveau à t = 30, 3,0 à 3,6 à t = 60 (grain, éclairs).
- Processeur, 10 fils sur 12 : un pas du vent environ 20 ms, 10 par seconde visés ; publication au plus 10 à 38 ms ; saut jusqu'à
  t = 90 en 3,7 s.

## Leçons

- **Tremblement** : la caméra était lisse, c'étaient les rayons. `RayDirection` passe par `InvViewProj`, inversée en float avec la
  caméra à 6 760 km et le plan lointain à 40 000 km : l'arrondi, différent à chaque image, faisait sauter l'image de 2,2 px
  (t = 30) et 3,8 px (t = 60). `ViewRayDirection` (`common.hlsli`) ne lit que la rotation de la vue et la projection : 0,04 et
  0,02 px (30 images, corrélation de phase).
- **Nuit presque noire** : sans lune, 87 à 98 % de pixels presque noirs de t = 30 à 90 ; avec elle, 41 % (le ciel étoilé). Le
  soleil passe aussi plus vite sous la Terre (nuit de 40 s au lieu de 50). Les nuages demandent une part diffuse : vus avec la
  lune dans le dos, ils étaient plus sombres que le désert.
- **Reflet du soleil** : un plafond par `min` le coupait d'un trait droit au terminateur (rectangle jaune au coucher et au
  lever) ; plafond en douceur et extinction progressive au soleil rasant.
- **Côte** : sans relief lissé sur un texel et fondu étroit entre mer et terre, elle dessine les marches de la texture.
- **Couleurs du crépuscule** : l'ozone vert est pris à 1,3e-3 au lieu de 1,881e-3 (sur trois couleurs seulement, la bande de
  Chappuis faisait virer le bord de la Terre au violet) ; la lumière diffuse porte sa couleur au lieu d'être filtrée par Rayleigh
  (du rouge sur du bleu virait au violet).
- **Soleil couchant** : éclat plafonné selon la hauteur du rayon rasant (30 au ras du sol, 160 au-dessus de l'air) ; plus haut, il
  blanchit et son halo mange le bord.
- **Nuages** : cellules lues floues et détail fin un niveau plus flou que le pixel, sinon écailles et grain ; au soleil rasant,
  les deux lectures lointaines sont atténuées, sinon elles noircissent les dessus roses de l'aube.
- **Ombre des nuages** : d'en haut, la mer doit son bleu à l'air bas ; sans ombre dans cet air, elle ne se lit que dans le reflet.
- **Grain et pose de nuit** : le grain des ombres s'ajoute avant l'exposition ; × 45, il devient de la neige. Il est divisé par
  l'exposition (`TerreLook.FilmAt`). Même piège pour toute scène très sombre.
- **Lueur de l'air** : éclat ramené de 1,5e-5 à 0,35e-5 et couche amincie, pour un fil fin au-dessus du bord.

## Repris d'autres scènes, à mettre en commun

- Appelés tels quels : `VilleCpuPool`, `VilleCpuExchange<T>`, `VilleCpuLoad`, `VilleCpuClock`, `VilleCpuThread.DefaultWorkers`,
  `VilleKeys.Smooth`, `FilmLook`, `VilleDevelopment` (`IsCapture`, `TakeCaptureTurn`), shader `ville_lens_film.hlsl`,
  `ImageFile.LoadRgba` (la surface), `ImageFile.LoadGray` (relief, lumières et nuages, en gris 8 bits), `ImageAssets.MipChain`.
- **À mettre en commun plus tard** : `TerreLensFilm` est une copie de `TrouNoirLensFilm`, avec des réglages qui changent dans le
  temps (`Look`) ; `TerreCpuThread` suit `TrouNoirCpuThread`, sauf deux points : un retard pendant la mesure se
  rattrape par paquets au lieu de repartir de zéro, et toute panne du calcul est citée par `Stop()`. Proposition dans la note du
  trou noir.

## Ce qui manque (par ordre d'effet sur l'image)

1. **Nuages de jour** : à t = 5 on regarde vers le soleil, les ombres au sol tombent derrière les nuages et se lisent à peine ;
   pas de tours d'orage dans le champ. Pistes : cirrus en voile, vue plus de côté.
2. **Soleil couchant** : aplati et orangé-rose, pas franchement rouge ; la bande diffusée devant lui le délave, et la courbe ACES
   fait virer au rose les rouges vifs.
3. **Crépuscule** : diffusion multiple approchée ; une vraie table (Hillaire 2020) serait plus juste.
4. **Éclairs** : pas de filament visible sous le nuage.
5. Pas de lueur rouge plus haut, de disque de lune, de satellites ni d'aurores.
6. **Nuages de nuit** : sous la lune, le détail fin dessine de petites rides régulières sur les grandes nappes.
7. Le coucher (t = 24 à 31) et le lever (t = 68 à 73) restent sombres : un arc sur la Terre dans l'ombre, juste mais peu à voir.

## Non vérifié

Passe continue de 96 s ; mode léger ; Direct3D 11 (aucune capture notée) ; RTX 5080 (12 à 18 ms estimés).
