# Gouttes d'eau : note technique

Benchmark 2.0, 96 s. Hors de la passe normale : `--scene gouttes` seulement, sans score, sans référence, sans texte traduit. Tout
est calculé, aucun fichier n'est repris. Longueurs en centimètres, temps physique en secondes.

## Ce que la scène montre

Un objectif macro devant un bassin peu profond (2,4 cm), puis devant une vitre plantée dedans et penchée de 20°, sous la pluie.

| Temps | Image |
|---|---|
| 0 à 38 s | L'eau, ralentie 20 fois, nette à 13 cm : goutte, cratère, couronne, éclats, jet, anneaux ; galets et caustiques |
| 38 à 54 s | La caméra glisse de côté, le bord poli de la vitre passe, le ralenti revient à 4 fois |
| 54 à 80 s | Les gouttes de la vitre, nettes à 9 cm : elles grossissent, fusionnent, glissent et laissent un sillon |
| 80 à 96 s | La mise au point traverse la vitre (87 s) : l'eau derrière est nette, les gouttes sont des disques flous |

Au loin, une rive sombre au crépuscule et ses lumières en disques de flou. Chaque goutte de la vitre montre ce fond renversé (le
bassin en haut, les lumières en bas) et un seul petit reflet net, celui d'une lampe derrière le photographe.

Tout ne dépend que du temps : pose, champ (22 à 25°), mise au point et pupille dans `GouttesCamera`, ralenti dans `GouttesWorld`
(le temps physique en est l'intégrale exacte), exposition dans `GouttesLook` (1,5 sur l'eau, 0,95 sur la vitre, 1,1 après 88 s).

## Route d'une image (`GouttesScene`)

1. Reprise du dernier état du processeur, sans attente pendant une mesure. S'il est neuf : envoi à la carte, puis
   `GouttesUnpackPS` déplie la grille d'eau (hauteur, pentes, dérivées secondes).
2. `GouttesBoxesPS` : boîtes des impacts pour la pose de cette image.
3. `GouttesPS` : **le fond**, plein écran en 16 bandes (une commande trop longue ferait arrêter la carte par Windows). La vitre y
   est du verre nu. Alpha = rayon du flou en pixels.
4. Si la vitre est dans le cadre (`GouttesGlassWindow`) : `GouttesHeightPS` et `GouttesTopPS`, à chaque état neuf du processeur
   seulement (carte de hauteur de l'eau posée sur le verre, maxima par tuile de 16 texels) ; puis `GouttesGlassPS`, **la couche de
   la vitre**, et `GouttesLayerDownPS`, ses niveaux réduits.
5. `GouttesCompositePS` : filtre du fond, puis la couche de la vitre par-dessus.
6. `GouttesLensFilm` (voile, reflets internes, grain), puis halo et courbe communs.

Pas de lancer de rayons matériel. Pas d'anticrénelage temporel : rien ne suit le mouvement d'un point vu à travers une goutte.

Registres : b1 = `GouttesConstants` ; t0 et t1 eau dépliée, t2 impacts, t3 gouttes, t4 cases, t5 masque, t6 grille brute ; t7 à
t10, t12 et t13 lointain ; t11 boîtes des impacts ; t14 et t15 carte de hauteur et maxima. La composition a les siens (t0, t1).

### Le fond (`gouttes_scene.hlsl`, `gouttes_water.hlsli`)

- 4 rayons par pixel tirés sur une pupille ronde : profondeur de champ et flou de mouvement viennent du tracé. Si les deux
  premiers rapportent la même chose, les deux autres ne sont pas tirés. Tirage fixe par pixel, le même d'une image à l'autre.
- Snell-Descartes et Fresnel exact non polarisé, n = 1,33 (eau) et 1,5 (verre). Le rayon suit la réfraction ; la part réfléchie
  lit le lointain (pas de reflet de reflet). Dans l'eau, absorption de Beer-Lambert et diffusion légère.
- Surface : grille du processeur, plus la forme de chaque impact calculée à la carte (cratère, couronne à doigts, jet de
  Worthington ; gouttes et éclats en sphères balistiques). Marche prudente de 100 pas au plus, bornée par l'écart en hauteur et
  par la distance aux parois minces. Six impacts au plus par segment de rayon, 24 par image.
- Caustiques au fond : jacobien de la réfraction du soleil, 1 / |det(I − κ D H)|, H lue dans la grille.

### Le lointain (`gouttes_sky.hlsli`)

- Ciel, soleil bas, rive, lumières en disques de flou exacts (rayon = pupille / mise au point). Ce qui sort tout droit le lit une
  fois par pixel ; les reflets et les réfractions lisent une carte précalculée au chargement à six flous (0,0016 à 0,2 rad), du
  zénith à 69° sous l'horizon, où elle montre le bassin vu de la vitre (`PondFromGlass`).
- Le soleil n'est pas dans cette carte : `SunOnly` l'ajoute exactement, au flou demandé.

### L'eau de la vitre (`gouttes_glass.hlsli`, `gouttes_layer.hlsli`)

- Carte de hauteur R32F, un texel tous les 25 microns, sur la seule part du verre que la caméra voit (10 × 6 cm environ,
  3 988 × 2 438 en 16/9).
- **Une goutte** : calotte de sphère (angle de contact 36 à 56°), épaissie sur sa moitié avant (facteur 1 + β x², β ≤ 0,55),
  sommet des plus grosses à peine aplati ; pied arrondi sur 1,3 texel au moins ; contour accroché aux défauts du verre
  (harmoniques 2, 3 et 5, crans fins) ; queue quand elle glisse ; cerne sans buée autour.
- **Buée** : deux échelles de gouttelettes plates (17 à 32°) en nappes et clairières, et pour les plus fines un **voile**
  (`FogOnGlass`) rangé dans la même carte, sous le verre nu, en hauteur négative d'un dixième de micron (`FogDepth`).
- **La couche** : huit rayons par pixel issus du centre de la pupille, marche dans la carte depuis le maximum de la tuile, trois
  sécantes, normale par différences, réflexion totale suivie jusqu'à sa sortie. Ce que la goutte montre est lu dans le lointain au
  flou du cône de la pupille, plus l'étalement d'un pixel à travers la lentille : net et sans grain.
- Réglages : `FogScatter` 0,2 (part que le voile diffuse), `DropGlow` 0,07 (lumière diffusée dans la goutte), `DropAberration`
  0,035 (flou du bord), `LampDirection` (la lampe, hors de ce que le verre nu reflète dans le cadre).

### La composition (`gouttes_filter.hlsl`)

Le fond flou emprunte à 20 voisins en spirale, dans 0,3 fois son flou (9 pixels au plus). La vitre est floutée selon la distance
du verre en chaque pixel (objectif mince), par 48 prises dans les niveaux réduits. Plafond doux de l'éclat (48) avant le halo.

## Répartition des fichiers

| Fichier | Rôle |
|---|---|
| `GouttesScene.cs` | Route d'une image, constantes b1, lointain précalculé, réglages de travail et d'essai |
| `GouttesCamera.cs`, `GouttesLook.cs` | Pose, mise au point, pupille ; exposition, étalonnage, soleil, ciel, eau, buée, film |
| `GouttesWorld.cs` | Bassin, vitre, soleil, ralenti ; `GouttesImpact` : formes et instants d'un impact |
| `GouttesGlassWindow.cs` | Part de la vitre que la caméra voit |
| `GouttesLensFilm.cs` | Objectif et film |
| `Cpu/GouttesWater.cs`, `GouttesGlass.cs`, `GouttesRain.cs` | Surface de l'eau ; gouttes de la vitre ; pluie |
| `Cpu/GouttesCpuThread.cs` | Fil du processeur, état publié |
| `Shaders/gouttes_constants.hlsli`, `gouttes_common.hlsli` | Constantes et géométrie de la vitre ; ressources et optique |
| `Shaders/gouttes_scene.hlsl` | Fond, lointain précalculé, boîtes ; inclut les quatre suivants |
| `Shaders/gouttes_sky.hlsli`, `gouttes_water.hlsli` | Ciel, rive, soleil ; surface, impacts, fond du bassin |
| `Shaders/gouttes_glass.hlsli`, `gouttes_layer.hlsli` | Carte de hauteur (gouttes, buée, voile) ; couche de la vitre |
| `Shaders/gouttes_filter.hlsl` | Filtre du fond, niveaux réduits, composition |

Ailleurs : `CreateScenes` (`BenchmarkProgram.cs`), deux lignes de `Maus.Bench.csproj`,
`tests/Maus.Core.Tests/Workshop/GouttesSceneTests.cs`.

## Règles

- Mêmes valeurs en C# et en HLSL : `GouttesConstants` et son cbuffer (même ordre), les six flous du lointain (`EnvironmentBlur`,
  `EnvBlur`), la portée des gouttes (`ReachResting`, `ReachSliding`), les formes d'un impact (`GouttesImpact`,
  `gouttes_water.hlsli`).
- Pas de `T(` (un test exigerait les traductions) ni de `unsafe`. Nom d'un shader unique dans tout le benchmark.

## Échelle de lumière

Unités de l'image HDR, avant exposition : soleil 1 100 / 616 / 286 (rouge, vert, bleu), rayon de 0,016 rad ; ciel 0,36 ; lueur
autour du soleil 0,8 ; lumières de la rive 1,4 ; lampe 0,12. Un rayon est limité en douceur à 400 (`RayClamp`), l'image à 48.

## Le processeur

- `GouttesWater` : ondes avec capillarité et amortissement (∂²h/∂t² = c²∇²h − β∇⁴h − γ∂h/∂t), 1 024² sur 36 cm, sous-pas réglés
  sur la stabilité, bord absorbant, SIMD sur plusieurs fils. Un impact entre quand son cratère se referme, la goutte du jet quand
  elle retombe. Même résultat à tout nombre de fils (test).
- `GouttesGlass` : gouttes de la vitre en temps physique, un seul fil, ordre fixe. Dépôt par la pluie, condensation
  proportionnelle au rayon, fusions à volume gardé, glissade (1,2 à 10 cm/s) au-delà d'un rayon critique de 1,0 à 2,0 mm qui
  dépend d'un champ d'accroche fixe du verre. Une goutte qui glisse essuie un sillon large de 0,68 fois son rayon et y laisse une
  petite goutte tous les 0,9 à 3,9 mm. Au départ : 2 200 gouttes et 30 anciens sillons ; 4 000 gouttes au plus.
- `GouttesRain` : 300 impacts par seconde physique, tirés pas à pas et reproductibles ; 35 % près de la mise au point, 16 % en
  plus sur la vitre quand la caméra la regarde.
- `GouttesCpuThread` : priorité abaissée, tous les cœurs sauf deux. Le rendu ne l'attend jamais, sauf en capture (`AcquireExact`,
  images reproductibles). Au-delà d'une seconde de retard, la simulation saute : eau rejouée sur 0,4 s physique, vitre depuis le
  début. Son bilan s'affiche à la fin.

## Réglages d'essai

- `MAUS_GOUTTES_SANS=processeur,film,impacts` enlève ces parties ; `attente` : capture sans attente du pas exact du processeur,
  pour le chronomètre seulement (images non reproductibles).
- `MAUS_GOUTTES_RAYONS=n` (1 à 32) impose le nombre de rayons du fond.
- Mode léger (`--resolution 720p`, `MAUS_LIGHT`) : 2 rayons pour le fond et pour la vitre, 72 pas de marche, eau 512², carte de la
  vitre à 50 microns, lointain deux fois moins fin. Jamais capturé.
- `GouttesSceneTests` vérifie aussi, sans carte graphique : fusions et glissades, sillon semé de petites gouttes, six gouttes au
  moins qui glissent dans le cadre à t = 60, caméra devant la vitre et hors de l'eau, carte de la vitre qui couvre ce que la
  caméra voit.

## Compiler et regarder

```
dotnet build src/Maus.Cli/Maus.Cli.csproj -c Release
cd src/Maus.Cli/bin/Release/net10.0-windows10.0.22621.0
.\maus.exe --benchmark --scene gouttes --capture DOSSIER --times 5,30,60,90 --resolution 1440p --size 2560x1440 --lang fr
```

Jamais le plein écran pour un simple essai : il bloque le PC. `--capture` rend sans fenêtre et écrit des PNG ; autres options et
règles communes dans `Scenes/Ville/PLAN.md`. Les shaders sont compilés en fabriquant MAUS (`dotnet build`, plusieurs minutes si un fichier commun change) : après chaque
changement, refaire une capture.

## Mesures

Release, 2560 × 1440, Direct3D 12, RTX 2080 Ti, capture hors écran (médiane de onze images, attente du processeur comprise), deux
lancements aux images identiques :

| Instant | Temps |
|---|---|
| t = 5 (eau) | 52,9 et 53,3 ms |
| t = 30 (eau) | 62,5 et 61,5 ms |
| t = 60 (vitre nette) | 65,4 et 63,2 ms (15,3 à 15,8 images/s) |
| t = 90 (eau derrière la vitre) | 65,0 et 64,3 ms (15,4 à 15,6 images/s) |

- La vitre visait 12 à 13 images/s (75 à 83 ms) : il reste une dizaine de millisecondes, par exemple pour des rayons du fond.
- Direct3D 11 à t = 60 : même image, 63,1 ms.
- Huit rayons au lieu de quatre pour la vitre : de 62 à 74 ms à t = 60, avant que les gouttelettes les plus fines deviennent un
  voile. Ce voile a rendu environ 10 ms.
- À t = 60 : 2 300 gouttes sur la vitre, dont 13 glissent à plus de 1 cm/s dans le cadre.

## Leçons

- **Deux couches.** Tracée avec le fond par quatre rayons de la pupille, l'eau de la vitre faisait des gouttes métalliques et du
  grain dans tout ce qui est flou. Une couche à part, au flou calculé, est nette et sans grain.
- **Forme d'une goutte.** Un angle de contact qui varie d'un bord à l'autre fait un pli : deux reflets par goutte, un air de verre
  taillé. Épaissir par exp(β x) aplatit trop le haut : longs traits de lumière, intérieur laiteux. D'où 1 + β x² sur la moitié
  avant : la calotte reste bombée partout.
- **Buée.** Les gouttelettes les plus fines, tirées une à une, ressemblaient à du sucre et coûtaient cher : elles sont un voile.
- **Sillons.** Un film d'eau au fond faisait deux traits sombres : il n'est plus montré (le processeur le calcule encore, moitié
  haute du masque). Des petites gouttes laissées trop près de la grosse y refondaient aussitôt.
- **Condensation** à volume fixe par seconde : toutes les petites gouttes devenaient moyennes ; elle suit le rayon. Sous 1 cm/s,
  les gouttes qui glissent semblaient ramper.
- **Lumière des gouttes.** Le soleil est hors du cadre sur la vitre et reste, renversé, dans les gouttes ; il est exclu de la
  lumière diffusée dans la goutte, dont il faisait un lait. Le ciel monte lentement vers le zénith (puissance 1,5) : c'est lui que
  les gouttes renversent, et plus vite elles viraient au gris argent. Côté photographe, il est à demi caché, sinon la lumière
  piégée ressort bleu nuit.
- **Tache bleu nuit** dans les gouttes du bas : la carte du lointain s'arrêtait à 17° sous l'horizon et la lecture, enroulée en
  hauteur, y mêlait le zénith. Elle descend à 69° et la lecture reste à un demi-texel des bords.
- **Paliers autour du soleil** : un disque très vif lu entre deux flous voisins donne deux disques ; un halo nourri d'un soleil à
  plus de mille laisse une marche par niveau. D'où le soleil ajouté exactement et le plafond de 48.
- **Carrés dans les reflets** : flou large lu dans une carte trop grossière, ou niveaux réduits par simple moyenne. D'où une
  largeur de carte par flou et un filtre en tente.
- **Scintillement** : le tirage fixe par pixel ramène l'écart d'une image à la suivante, dans une zone floue, de 26,9 à
  5,4 niveaux sur 255.
- **Tremblement** : les rayons viennent de `ViewRayDirection` (`common.hlsli`), pas de `RayDirection`, dont la matrice inversée
  s'arrondit autrement à chaque image (voir la note de la Terre).
- **Rayon dispersé par une goutte floue** : il cherchait encore chaque impact et marchait finement (118 à 124 ms à t = 90 au tout
  début). `RayBlur` l'en empêchait ; depuis les deux couches, le fond ne traverse plus de goutte et `RayBlur` vaut toujours 0.
- **Caustiques des gouttes de la vitre** : elles tombent côté objectif, hors du cadre ; seule leur trace sur la poussière du verre
  est faite (`FrontCaustic`).

## Repris d'autres scènes, à mettre en commun

- Appelés tels quels : `VilleCpuPool`, `VilleCpuExchange<T>`, `VilleCpuLoad`, `VilleCpuClock`, `VilleCpuThread.DefaultWorkers`,
  `VilleKeys.Smooth`, `FilmLook`, `VilleDevelopment` (`IsCapture`, `TakeCaptureTurn`), shader `ville_lens_film.hlsl`.
- **À mettre en commun plus tard** : `GouttesLensFilm` est une copie de `TrouNoirLensFilm`, `GouttesCpuThread` suit
  `TrouNoirCpuThread`. Proposition dans la note du trou noir.

## Ce qui manque (par ordre d'effet sur l'image)

1. **Grosses gouttes** : pas encore photographiques. Leur bord est un liseré clair, pas l'anneau sombre des vraies gouttes à
   contre-jour ; le bas s'assombrit peu ; l'intérieur peut paraître gris. La forme exacte sur un verre penché (équation de
   Young-Laplace avec l'hystérésis de l'angle de contact) demanderait un vrai calcul ou des profils précalculés.
2. **Grain du fond** dans les disques de flou clairs : réduit par le filtre, encore visible de près. La marge de temps pourrait
   payer un ou deux rayons de plus.
3. **Petites gouttes des sillons** : à t = 90, vitre floue, elles font des guirlandes de disques un peu trop régulières.
4. **Sillons** : bandes sombres à bords nets dans le bas du cadre ; justes, mais à doser à l'œil en plein écran.
5. **Goutte du jet** : `GouttesImpact.JetLanding` la fait partir de plus haut (0,25 + 1,1) que `gouttes_water.hlsli` (0,18 + 0,8).
   Son anneau part donc un peu après sa chute à l'image. Lu dans le code, jamais mesuré.

## Non vérifié

Passe continue de 96 s ; mode léger ; Direct3D 11 ailleurs qu'à t = 60 ; toute autre carte que la RTX 2080 Ti.
