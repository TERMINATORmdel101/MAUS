# Trou noir : note technique

Benchmark 2.0, 96 s. Hors de la passe normale : `--scene trounoir` seulement, sans score, sans référence, sans texte traduit. Tout
est calculé, aucun fichier n'est repris.

## Ce que la scène montre

Un trou noir et son disque d'accrétion, vus d'une orbite lente de 115° qui se rapproche de 34 à 12,5 rayons de Schwarzschild et
monte de 6 à 16° au-dessus du disque (`TrouNoirCamera`). Le trou reste décalé du centre, avec un léger roulis ; la caméra ne
touche jamais le disque (test). Bord intérieur blanc-jaune, puis orange, puis rouge sombre vers l'extérieur et du côté qui
s'éloigne. L'exposition ne dépend que du temps : 1,2 au début, 0,75 à la fin, quand le disque remplit le cadre.

Unités : rayon de Schwarzschild rs = 1. Le gaz fait une orbite en 9 s au bord intérieur.

## Route d'une image (`TrouNoirScene`)

1. Reprise de la dernière grille du processeur, sans attente pendant une mesure ; envoi à la carte si elle est neuve.
2. `TrouNoirPS` (`trounoir_geodesic.hlsl`) : plein écran en 16 bandes (une commande trop longue ferait arrêter la carte par
   Windows). Pas de lancer de rayons matériel. Pas d'anticrénelage temporel : le mouvement d'un point vu à travers la lentille n'a
   pas de formule simple ; les rayons par pixel le remplacent.
3. `TrouNoirLensFilm` (voile, reflets internes, grain), puis halo et courbe communs.

### Lumière courbée

- Chaque rayon remonte une géodésique nulle de Schwarzschild dans son plan d'orbite (équation de Binet u'' = 3/2 u² − u), en
  Runge-Kutta d'ordre 4 à pas adaptés, 900 au plus : part du rayon loin du disque, part de son épaisseur dedans, plus fins près de
  la sphère des photons, jamais par-dessus le disque.
- Il traverse le disque autant de fois que sa courbe le croise : images secondaires, anneau de photons et ombre viennent seuls.
- Au-delà de 80 rs (ou deux fois la distance de la caméra), il lit le ciel dans sa direction finale, corrigée de la déviation qui
  reste. Il s'arrête quand 97 % de sa lumière est prise.
- 4 rayons par pixel (suite R2), plus 2 là où le trou n'en prend qu'une partie : bord de l'ombre et anneau de photons.

### Disque (`trounoir_disk.hlsli`)

- Profil Σ ∝ r^-0,6 de 3 rs (dernière orbite stable) à 14 rs, gaz mince qui tombe dessous ; demi-épaisseur 0,03 r, évasée.
- Densité = profil × grille du processeur × turbulence (texture 2048² de `TrouNoirNoise`, étirée le long de l'orbite : volutes,
  filaments chauds, bandes froides, grain). Deux couches tournent à la vitesse képlérienne et se relaient, chacune née puis
  effacée en `DiskLife` = 4,5 s.
- Température de Shakura et Sunyaev, relevée par le chauffage des particules ; décalages Doppler et gravitationnel g = √(1 − 1/r)
  / (γ(1 − β cos α)) ; couleur et éclat du corps noir vu à g·T, dynamique comprimée. Table du corps noir dans `TrouNoirSpectrum` :
  Planck sur les fonctions CIE 1931 (Wyman, Sloan et Shirley 2013), 800 à 60 000 K.
- Réglages en tête du fichier : `DiskGlow` 4,5, `DiskContrast` 0,75, `DiskKelvin` 0,68 (part de `DiskLight.x`, 6 600 K),
  `DiskOpacity` 2,2. `DiskLight` vient de `TrouNoirLook.Disk` ; sa troisième valeur (`DiskLight.z`) n'est plus lue.

### Ciel (`trounoir_sky.hlsli`)

Étoiles à trois échelles, plus denses dans la bande d'une galaxie inventée ; nébuleuse, poussière, étoiles non résolues en grain.
La lentille filtre le ciel : l'empreinte du pixel vient de l'écart de direction finale avec le voisin. Une étoile reste un point
d'un pixel, plus vive où la lentille grossit (9 fois au plus), fondue en lueur moyenne où elle rapetisse.

## Répartition des fichiers

| Fichier | Rôle |
|---|---|
| `TrouNoirScene.cs` | Route d'une image, constantes b1, réglages de travail et d'essai |
| `TrouNoirCamera.cs`, `TrouNoirLook.cs` | Orbite, visée, champ ; exposition, étalonnage, éclat du disque et du ciel, film |
| `TrouNoirDisk.cs` | Unités et dimensions du disque, grille polaire |
| `TrouNoirNoise.cs`, `TrouNoirSpectrum.cs` | Texture de turbulence et table du corps noir, calculées au chargement |
| `TrouNoirLensFilm.cs` | Objectif et film |
| `Cpu/TrouNoirDiskSim.cs`, `Cpu/TrouNoirCpuThread.cs` | Particules du gaz et grille publiée ; fil du processeur |
| `Shaders/trounoir_common.hlsli` | Constantes, ressources, unités |
| `Shaders/trounoir_geodesic.hlsl` | Intégrateur, pas, rayons par pixel ; inclut `trounoir_disk.hlsli` et `trounoir_sky.hlsli` |

Ailleurs : `CreateScenes` (`BenchmarkProgram.cs`), deux lignes de `Maus.Bench.csproj`,
`tests/Maus.Core.Tests/Workshop/TrouNoirSceneTests.cs`.

## Règles

- `TrouNoirConstants` et le cbuffer de `trounoir_common.hlsli` restent dans le même ordre. La rotation képlérienne et l'épaisseur
  du disque sont écrites deux fois (`TrouNoirDisk` et `trounoir_common.hlsli`) : changer les deux.
- Pas de `T(` (un test exigerait les traductions) ni de `unsafe`. Nom d'un shader unique dans tout le benchmark.

## Le processeur

- `TrouNoirDiskSim` : 786 432 particules en orbite dans le potentiel de Paczyński et Wiita (même dernière orbite stable que
  Schwarzschild), pas fixes de 1/60 s ; turbulence en modes spiraux qui naissent et meurent ; viscosité vers l'orbite képlérienne
  (le gaz chauffe et tombe) ; recyclage en amas chauds qui s'étirent en arcs.
- À chaque publication : grille polaire 192 × 512 (densité relative, chauffage, hauteur, épaisseur), sommes en entiers, donc même
  résultat à tout nombre de fils (test). La carte la fait tourner du retard de la simulation.
- `TrouNoirCpuThread` : priorité abaissée, tous les cœurs sauf deux. Le rendu ne l'attend jamais, sauf en capture (`AcquireExact`,
  images reproductibles). Au-delà d'une seconde de retard, la simulation saute, avec 2 s de mise en route. Son bilan s'affiche à
  la fin.

## Réglages d'essai

- `MAUS_TROUNOIR_SANS=processeur,film` enlève ces parties ; `attente` : capture sans attente du pas exact du processeur, pour le
  chronomètre seulement (images non reproductibles).
- `MAUS_TROUNOIR_RAYONS=n` (1 à 16) impose le nombre de rayons par pixel.
- Mode léger (`--resolution 720p`, `MAUS_LIGHT`) : 1 rayon, 350 pas au plus, grille 96 × 256, 65 536 particules. Jamais capturé.
- `TrouNoirSceneTests` vérifie aussi, sans carte graphique : grille plausible, blanc du spectre, scène absente de la passe
  normale.

## Compiler et regarder

```
dotnet build src/Maus.Cli/Maus.Cli.csproj -c Release
cd src/Maus.Cli/bin/Release/net10.0-windows10.0.22621.0
.\maus.exe --benchmark --scene trounoir --capture DOSSIER --times 5,30,60,90 --resolution 1440p --size 2560x1440 --lang fr
```

Jamais le plein écran pour un simple essai : il bloque le PC. `--capture` rend sans fenêtre et écrit des PNG ; autres options et
règles communes dans `Scenes/Ville/PLAN.md`. Les shaders sont compilés en fabriquant MAUS (`dotnet build`, plusieurs minutes si un fichier commun change) : après chaque
changement, refaire une capture.

## Mesures

Release, 2560 × 1440, Direct3D 12, RTX 2080 Ti, 4 rayons, capture hors écran avec `MAUS_TROUNOIR_SANS=attente`, trois lancements,
(un autre travail se servait de la carte : indicatif) : 60,3 ms à t = 5, 65,6 à 30, 68,9 à 60, 76,4 à 90 (13,1 à
16,6 images/s). Un lancement en fin de vol : 73,5 ms à t = 85, 70,6 à 93, 68,4 à 96. Le coût grandit avec l'approche.

- La scène ne doit pas descendre sous 12 images/s : marge de 6,6 ms à t = 90. Tout ajout au disque proche se paie ailleurs.
- Une capture qui attend le processeur affiche plus : ce n'est pas une mesure.
- Huit images de suite à t = 30 et 90 : écart moyen d'une image à la suivante 1,35 niveau, ni quadrillage ni voile vus.
- Processeur, 10 fils sur 12 : 48 à 77 millions de particules-pas par seconde pour 47 nécessaires, marge faible ; publication au
  plus 13 à 16 ms, saut 1,1 s.

## Leçons

- **Vie d'une couche de turbulence** : la même à tous les rayons. Quand elle dépendait du rayon, l'écart de phase entre anneaux
  voisins grandissait ; de t = 60 à 90, le motif était cisaillé en travers de l'orbite (peigne, voile orangé).
- **Tramage** : bruit blanc par pixel, réparti en quarts de pas entre les rayons. Le nombre d'or laissait deux fois plus de grain
  d'une image à l'autre ; le bruit entrelacé dessinait un quadrillage en diagonale.
- **Arrêt du rayon** : à 99,7 % de lumière prise, 7 à 12 ms de plus de t = 60 à 90 pour une différence invisible ; 97 % rend
  encore 1,5 à 2 ms sur 98 %.
- **Bandes froides** : à −30 % de température, une crevasse noire aux bords nets (l'éclat suit T⁴ environ) ; à −15 % (filaments à
  +15 %), non.
- **Vu par la tranche** : chaque hauteur lit un autre endroit de la texture, sinon on voit des colonnes. Ce glissement vaut 0,03
  (à 0,04 : rides concentriques) et change de sens d'un endroit à l'autre (sens unique : dents et chevrons) ; les seuils
  s'élargissent de biais. En rasant, dessus et dessous sont lus à deux endroits éloignés (sinon ils se répondent en miroir), et
  plus flous en rayon. Des étages de hauteur indépendants donnaient un sol rocheux et 12 ms de plus à t = 90 : écartés.
- **Vu de haut**, la couche reste d'un seul tenant en hauteur, sinon un voile couvre le gaz.
- **Empreinte de lecture** de deux texels au moins : gaz proche doux, plus de cailloux, et un peu de temps gagné.
- **Grille du processeur** lue en bilinéaire : un lissage en S dessinait des marches. Cases à peu près carrées : allongées, elles
  se voient en traînées de près.
- **Bord extérieur** : profil nul avant 1,25 fois ce rayon, où la marche cesse de lire le disque ; sinon le gaz est coupé net.
- **Vides du gaz** presque transparents (0,08) : formes plus franches, mais 5 ms de plus à t = 5.
- **Grain** : il venait du film plus que du tramage (grain ramené de 0,022 à 0,011, netteté de 0,3 à 0,2).
- **Rayons en plus au bord des images secondaires** du disque : abandonnés, 20 à 35 ms.

## Repris de la ville, à mettre en commun

- Appelés tels quels : `VilleCpuPool`, `VilleCpuExchange<T>`, `VilleCpuLoad`, `VilleCpuClock`, `VilleCpuThread.DefaultWorkers`,
  `VilleKeys.Smooth`, `FilmLook`, `VilleDevelopment` (`IsCapture`, `TakeCaptureTurn`), shader `ville_lens_film.hlsl`.
- **À mettre en commun plus tard** : `TrouNoirLensFilm` est une copie du pilote de `VilleLensFilm`, qui dépend de `VilleLoad`, de
  `VilleFrame`, de `VilleTargets.HalfA` et du réglage figé `VilleLook.Film`. Un `LensFilm(SceneContext, FilmLook)` commun
  servirait à toutes les scènes. De même un fil de processeur générique : `VilleCpuThread` est lié à `VilleLayout`,
  `VilleCpuFrame` et `VilleCamera`.

## Ce qui manque (par ordre d'effet sur l'image)

1. À t = 85, quelques dents sombres courtes au bord lointain, à gauche.
2. Les amas chauds du processeur se voient peu (grille lissée, densité relative) : ils devraient faire des arcs lumineux.
3. Trou en rotation (métrique de Kerr) : ombre asymétrique, entraînement du disque.
4. Lumière du disque sur lui-même, couronne chaude, jets. Une couronne serait une lueur douce sur le disque, proche du voile qu'on
   a ôté, et la marge de temps est faible.
5. Pas de flou de mouvement ni de profondeur de champ (`VilleLensBlur` est lié à `VilleCamera`).
6. Étoiles 10 % moins vives sans grossissement de la lentille.

## Non vérifié

- Passe continue de 96 s, où le rendu prend aussi des cœurs ; mode léger ; `MAUS_TROUNOIR_RAYONS=3` ; Direct3D 11 (aucune capture
  notée) ; RTX 5080 (estimation : sous 60 images/s à 4 rayons).
- Tremblement : cette scène lit encore `RayDirection`, alors que les cinq autres sont passées à `ViewRayDirection`
  (`common.hlsli`), qui évite un saut d'image dû aux arrondis (voir la note de la Terre). Rien n'a été mesuré ici.
