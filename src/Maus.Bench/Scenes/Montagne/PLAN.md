# Aube en montagne : note technique

Benchmark 2.0, 96 s. Au catalogue (`BenchmarkSuite`) : en démonstration, sans score, dans la suite livrée ; notée dans la suite
nouvelle, avec une référence encore provisoire ; ou seule, par `--scene montagne`. Un relief réel et neuf photographies libres sont livrés à côté de MAUS.exe, dans `Assets/Montagne` (14,0 Mo, sources dans `THIRD-PARTY-NOTICES.md`) ; tout le reste est
calculé. Longueurs en mètres : x vers l'est, z vers le nord, y l'altitude.

## Ce que la scène montre

Un lent survol, environ 50 m/s, d'une vallée de haute montagne vers un massif de plus de 8 000 m, de la nuit bleue au lever du
soleil. La caméra passe de 5 080 à 5 560 m, environ 500 m au-dessus des crêtes proches.

| Temps | Image |
|---|---|
| 0 à 20 s | Nuit bleue, étoiles, mer de nuages sombre dans les vallées |
| 23 à 50 s | Le plus haut sommet s'allume, puis la lumière rose descend ; voile d'altitude rose, vallées encore bleues |
| vers 60 s | Lumière orangée sur les pentes proches, ombres longues des crêtes, mer de nuages qui se défait |
| vers 90 s | Massif blanc sous un ciel clair, nuages presque fondus |

- **Soleil** (`MontagneSky`), fonction du temps seul : de −5,5° à +5°, azimut 112° ; chauffage des pentes et vent en découlent.
  Les fonds de vallée restent à l'ombre des crêtes jusqu'à la fin.
- **Trajet et étalonnage** (`MontagneScene.Path`, `GradeAt`) : champ de 42 à 40°, exposition de 9 à 1,6.

## Route d'une image (`MontagneScene`)

1. Reprise du dernier état du processeur, sans attente pendant une mesure, et envoi à la carte (t7, 4 Mo).
2. À la première image seulement, `GroundBakePS` : la carte du sol, en 6 bandes (son calcul marche dans le relief : une carte
   graphique lente ne doit pas rester sans répondre).
3. `ForestBaseCS` : le pied de chaque arbre sur le relief tel que la marche le verra de cette caméra (t14).
4. `AmbientPS` : lumière du ciel, une fois, dans une cible de 1 × 1 (t8).
5. `MountainPS` (`montagne.hlsl`), plein écran en 12 bandes (6 en mode léger) : tout ce qui suit.
6. Anticrénelage temporel commun, puis flou du lointain (`montagne_lens.hlsl` : net jusqu'à 12 km), halo et courbe communs.

Ce que fait `MountainPS` pour un pixel :

- **Relief** : 300 pas, puis dichotomie. Sous 7 km, un bruit l'affine (moins de 40 m), calculé seulement à moins de 45 m de la
  surface.
- **Forêt** : dès qu'il passe à moins de 75 m du sol, le rayon traverse les cases qui portent des arbres, jusqu'à 12 km (voir
  « Arbres visibles »).
- **Matières** (`Material`), puis lumière : ombre vers le soleil marchée dans le relief avec la courbure de la Terre (36 pas) ;
  transmission de l'air jusqu'au soleil, éteinte quand le disque passe sous l'horizon vu de cette altitude (les sommets s'allument
  avant les vallées) ; scintillement de la neige.
- **Air** devant le relief : diffusion simple de Rayleigh et de Mie avec l'ozone, ombre des crêtes (rayons du matin), grain qui
  casse le voile. Au-delà du relief : ciel, étoiles, voile d'altitude à 10,5 km.
- **Mer de nuages** en volume sous 4 450 m (28 pas, ombre des crêtes) et panaches de **neige soufflée** (12 pas), d'après l'état
  du processeur.

Les seize emplacements de texture sont pris : t0 relief, t1 à t6 photographies, t7 air, t8 lumière du ciel, t9 à t12 forêt (pages,
cases, numéros, arbres), t13 couverture de la forêt, t14 pied des arbres, t15 carte du sol. Pas de lancer de rayons matériel.

### Les matières (`montagne_matieres.hlsl`)

- **Carte du sol** (t15, 6 144 × 2 048, 48 Mo) : douze champs lents sur la grille du relief, en trois parts côte à côte. Bruits de
  150 m à 6 km, croupe ou couloir, paroi qui domine, raideur du relief lissé, stries de la pente, neige en amont, ravine, plaques
  de lande, ombre d'une journée. La marche ne paie que trois lectures.
- **Photographies** (`MontagneImages`) : neuf images rangées en mémoire dans six textures. La roche et les éboulis ne donnent que
  leur grain ; les trois pelouses, leur dessin et une part de leur couleur. Elles sont posées sans grille (un bruit lent choisit
  deux décalages qui se fondent), à une taille qui double quand la distance double.
- **Règle** (couleurs et altitudes en tête du fichier) : roche en place au-delà de 43° environ, de trois familles, avec strates,
  coulures et lichens ; éboulis de 27 à 45° sous les parois et dans les couloirs ; pelouse jusqu'à 5 200 m environ, verte dans les
  creux humides, paille sur les croupes sèches ; lande sous 5 100 m ; neige au-dessus de 5 650 m environ, plus bas au nord,
  jusqu'à 70° de pente ; glace bleutée là où les hautes faces se redressent. Chaque matière a sa brillance.

## Répartition et règles

| Fichier | Rôle |
|---|---|
| `MontagneScene.cs` | Trajet, étalonnage, route d'une image, envoi de la forêt, réglages d'essai |
| `MontagneSky.cs` | Soleil, chauffage des pentes, vent, d'après le temps |
| `MontagneRelief.cs` | Relief réel, 2 048 × 2 048 altitudes à 16,9 m (34,6 km de côté), replié en miroir au bord |
| `MontagneImages.cs`, `Assets/` | Neuf photographies en six textures ; fichiers lus et contrôlés par `Render/SceneFiles.cs` |
| `Cpu/MontagneAir.cs`, `Cpu/MontagneCpuThread.cs` | Mer de nuages et neige soufflée ; fil du processeur |
| `Cpu/MontagneForest.cs`, `Cpu/MontagneSoil.cs` | Forêt placée arbre par arbre ; le sol du shader, refait sur le processeur |
| `Shaders/montagne.hlsl` | Toutes les passes, sauf le flou du lointain ; inclut les deux suivants |
| `Shaders/montagne_foret.hlsl`, `montagne_matieres.hlsl` | Traversée et couleurs des arbres ; carte du sol et matières |
| `Shaders/montagne_lens.hlsl` | Flou du lointain |

Ailleurs : `CreateScenes` (`BenchmarkProgram.cs`), `Maus.Bench.csproj`, `THIRD-PARTY-NOTICES.md`,
`tests/Maus.Core.Tests/Workshop/MontagneSceneTests.cs`.

- Mêmes valeurs en C# et en HLSL : constantes de la forêt (`MontagneForest`, `montagne_foret.hlsl` ; vérifié par un test), sol
  (`MontagneSoil` ; `DetailHeight`, `SnowLineBase` et `SnowSteepCap` des shaders). Changer la forme du sol dans un shader déplace
  le pied des arbres : refaire les deux.
- Toute retouche de `MountainPS`, de `Material` ou de la forêt **se mesure**, même d'une ligne (voir plus bas).
- Une photographie de plus demande de libérer une texture ou une place dans l'une des six.
- `T(` : seulement le titre et le sous-titre de la scène, avec leurs quatre traductions. Pas d'`unsafe`. Nom d'un shader unique dans tout le benchmark. Aucun texte ni
  aucune marque dans l'image.

## Échelle de lumière

Unités de l'image HDR, avant exposition : soleil 20 au-dessus de l'air (blanc : c'est l'air qui le colore), son disque 2 000 fois
plus vif, étoiles 0,03 au plus ; seuil du halo 1,4. Albédo : neige fraîche 0,5 environ, aiguilles 0,05.

## Le processeur

- **`MontagneAir`**, pas de 1/30 s, 512 × 512 cases de 67 m : la mer de nuages (haut vers 4 020 m) suit le vent et la brise des
  pentes chauffées, s'écoule vers le bas sans rien créer ni perdre, puis fond par le haut, plus vite au soleil. La neige est
  arrachée aux crêtes exposées au-dessus de 5 400 m, par rafales. Même résultat à tout nombre de fils (test).
- **`MontagneCpuThread`** : priorité abaissée. Le rendu ne l'attend jamais, sauf en capture (`AcquireExact`, images
  reproductibles). Au-delà d'une seconde de retard, il rattrape à pas doublés. Il calcule 92 à 95 millions de cases par seconde
  avec 10 fils ; le temps réel en demande 7,9. Son bilan s'affiche à la fin.
- **`MontagneForest`**, une fois au chargement (0,6 s) : écologie par pixel du relief (altitude, exposition, pente, creux et
  bosses), puis au plus un arbre par case de 4 m. Hasards entiers et opérations exactes : la même forêt sur tous les PC et à tout
  nombre de fils (test).

## Réglages d'essai

- `MAUS_MONTAGNE_SANS=objectif,processeur,foret` enlève le flou du lointain, le fil du processeur ou les arbres (la forêt est
  placée quand même) ; `attente` : capture sans attente du pas exact du processeur, pour le chronomètre seulement (images non
  reproductibles).
- Forêt vue de près, sans la mer de nuages : `MAUS_MONTAGNE_SANS=processeur` et `--camera " -5831,4020,-7774,-5431,3891,-7774,40"`
  (l'espace en tête évite que le signe moins passe pour une option).
- Mode léger (`--resolution 720p`, `MAUS_LIGHT`) : moitié moins de pas environ, arbres jusqu'à 6 km, photographies deux fois moins
  fines.
- `MontagneSceneTests` vérifie aussi, sans carte graphique : shaders préparés avec MAUS en mode normal et léger, images livrées, caméra à 200 m au moins
  au-dessus du relief et sans secousse, rayons à moins d'un centième de pixel du calcul en double, soleil sur les sommets avant
  les vallées, règles des arbres.

## Compiler et regarder

```
dotnet build src/Maus.Cli/Maus.Cli.csproj -c Release
cd src/Maus.Cli/bin/Release/net10.0-windows10.0.22621.0
.\maus.exe --benchmark --scene montagne --capture DOSSIER --times 10,40,55,80 --resolution 1440p --size 2560x1440 --lang fr
```

Jamais le plein écran pour un simple essai : il bloque le PC. `--capture` rend sans fenêtre et écrit des PNG ; autres options et
règles communes dans `Scenes/Ville/PLAN.md`. Les shaders sont compilés en fabriquant MAUS (`dotnet build`, plusieurs minutes si un fichier commun change) : après chaque
changement, refaire une capture. Chargement (Release, shaders livrés déjà compilés) : 1 à 2 s.

## Mesures

RTX 2080 Ti, Direct3D 12, capture hors écran avec `MAUS_MONTAGNE_SANS=attente`, compilation **Debug**, deux lancements :

| Instant | 1920 × 1080 | 2560 × 1440 |
|---|---|---|
| t = 10 | 21,1 ms | 32,8 à 32,9 ms |
| t = 40 | 31,9 à 32,0 ms | 49,0 à 49,4 ms |
| t = 55 | 32,6 à 32,9 ms | 50,9 ms |
| t = 80 | 31,2 à 31,3 ms | 47,6 à 47,8 ms |

- En Release et 1440p, dernière mesure faite avant les matières et les arbres épars : 28,0 à 28,2 / 44,6 à 45,9 / 43,9 à
  44,2 / 37,3 à 37,4 ms à t = 5 / 30 / 60 / 90. La nuit restait donc sous les 33 ms visés sur cette carte.
- Arbres épars : + 5 à + 7,5 %. Première forêt : + 1 à 3 ms environ.
- Six images de suite à t = 40 et 80 : la zone des arbres change de 3,1 à 4,6 niveaux sur 255 d'une image à la suivante, le relief
  sans arbre de 1,8 à 2,5. Aucun arbre n'apparaît ni ne disparaît sur les morceaux regardés.
- Mode léger (720p, Release) : 9 à 14 ms sur la RTX 2080 Ti, 123 à 198 ms sur la puce graphique d'un Ryzen 9 9900X3D, soit 5 à 8
  images/s : c'est la plus lourde des trois scènes livrées sur une carte intégrée.
- Direct3D 11 : une capture à t = 80 avant les arbres épars, sans erreur (écart moyen de 1,9 niveau avec Direct3D 12).

## Valeurs que le code compilé garde à la fois

Le coût de `MountainPS` ne suit pas seulement le travail fait : il suit surtout le nombre de valeurs que le code compilé garde à
la fois (registres temporaires, `dcl_temps`, lus avec `fxc /Fc`).

- Repères pris avant les arbres épars : 31 registres, 10 715 instructions, 56 lectures de texture. Un essai à 34
  registres coûtait 4 ms de plus par image, même quand le code des matières ne s'exécutait jamais.
- D'où la forme de `Material` : photographies réduites tout de suite à quelques nombres, une matière après l'autre, chacune avec
  son poids calculé juste avant de servir.
- **Ce que fait fxc, et la parade** :
  - il replie une multiplication dans les additions qui suivent, et garde ses facteurs en plus du produit : une valeur gardée
    longtemps est fixée par `Keep`, `saturate` ou `min` ;
  - il retire un `max` dont il prouve qu'il ne sert à rien, par exemple après un carré ;
  - il réunit deux calculs identiques, même éloignés, et garde le résultat entre les deux : `GroundWaveAt` lit un peu à côté du
    point, avec un décalage différent à chaque appel ;
  - une normale multipliée par l'inverse de sa longueur garde quatre valeurs : la normale du relief est divisée par sa longueur ;
  - ce qui ne sert qu'à la fin (pas du brouillard, lumière du ciel) se lit là où il sert.
- **Le résultat reste fragile.** Deux lignes de différence, les mêmes 31 registres : 48,2 à 48,3 ms ou 54,5 à 54,8 ms à t = 55 en
  1440p. Trois instructions jamais exécutées, ajoutées à la fin : 28,6 → 30,7 ms à t = 55 en 1080p, forêt éteinte. Les chiffres du
  compilateur ne le prédisent pas. Cause non établie, sans doute le compilateur du pilote.

## Arbres visibles

La forêt fermée s'arrête vers 4 030 m (± 90 m selon l'exposition), au fond de vallées couvertes par la mer de nuages : la caméra
ne la voit presque pas. Des **arbres épars** montent donc sur les pentes qu'elle survole.

- **Règle** (`MontagneForest.Ecology` et `Place`) : arbres épars de 20 m au-dessus de la forêt jusque vers 5 200 m, à moins de
  12,5 km du trajet ; par bosquets, avec des arbres isolés autour, de plus en plus rares vers le haut.
- **Jamais sur le très raide** : 40° au plus au pied même, sur le relief comme sur le sol dessiné (42° pour la forêt). Rien près
  de la neige, sous une paroi, dans un couloir, une ravine ou un lit de torrent.
- **De grands arbres**, plus grands que ne le voudrait l'altitude : à plus d'un kilomètre, un arbre de dix mètres n'est qu'un
  point. Sapins de 13 à 42 m, pins de 10 à 36 m, genévriers de 6 à 20 m, bouleaux de 7 à 24 m.
- **En tout** : 302 578 arbres, dont 105 234 épars, 16 Mo sur la carte. Un arbre est rangé dans toutes les cases de 8 m que touche
  sa couronne.
- **Traversée** (`ForestTrace`) : de page en page (128 m), puis de case en case (128 au plus). Une page vide, ou survolée plus
  haut que ses arbres, est sautée d'un pas ; un bloc vide de 1 024 m aussi. Elle ne garde que la distance et le numéro de l'arbre
  touché ; sa surface est calculée une fois, après.
- **Un arbre** : un tronc, une enveloppe trouée (étages, touffes, rameaux) et un cœur plein. Il est éclairé comme le relief. Le
  sol est assombri sous sa couronne (`TreeFoot`). Au-delà de 12 km, la carte de couverture le remplace par une canopée.
- **Effet** : 1,4 à 4,0 % des pixels changent nettement de t = 25 à 90 ; arbres proches hauts de 11 à 14 pixels en médiane, en
  1080p.
- **Coût** : ne plus garder la direction du rayon ni l'arbre touché pendant le calcul des matières fait gagner 1,2 ms (31,7 →
  30,5 ms à t = 55, forêt éteinte). L'essentiel du surcoût vient de la forme du code, pas des arbres.

Essayé, puis abandonné :

- **Triangles** : à plusieurs kilomètres, ils seraient plus petits qu'un pixel. D'où des rayons.
- **Arbres traversés dans la boucle de la marche** : 47 à 69 ms. La forêt est traversée une fois, après elle.
- **Densités** : 264 000 arbres, presque invisibles ; 538 000, un tapis continu ; 387 134 de 6 à 10 pixels, presque des points.
  D'où moins d'arbres, plus grands.
- **Ombre portée de chaque arbre**, de trois façons : marche de case en case sur 96 m ; arbres rangés d'avance dans les cases que
  leur ombre traverse ; simple cône. L'image était meilleure, mais chacune coûte environ 5 ms dès qu'elle est là, quel que soit le
  travail fait : raccourcir la marche de 96 à 16 m ne rend que 1,0 à 1,6 ms.
- **Autres traversées** : garder toute la surface de l'arbre touché, pages à plusieurs niveaux, saut d'après la hauteur au-dessus
  du relief. Plus lourdes, ou des cimes coupées.

## Leçons

- **Tremblement** : avec un plan proche à 1 m et un lointain à 150 km, `RayDirection` faisait sauter l'image de 2,7 px (t = 30) et
  1,3 px (t = 60) au plus. Avec `ViewRayDirection` (`common.hlsli`, voir la note de la Terre) : 0,04 px.
- **Détail du relief** calculé à chaque pas de la marche : 80 à 155 ms par image. Il ne l'est plus qu'à moins de 45 m de la
  surface.
- **Pentes d'un seul brun** : la photographie de roche donnait sa couleur à tout. Elle ne donne plus que son grain ; la teinte
  vient du lieu.
- **Écailles en grille** au premier plan : photographies carrelées à 6, 16 et 22 m, vues à 10 ou 20 pixels par carreau sous un
  soleil rasant. D'où la pose sans grille et la taille qui suit la distance.
- **Projection triple** des photographies et bruits calculés dans la marche : + 14 à + 19 ms, abandonné. D'où la carte du sol
  calculée une fois.
- **Raideur lue au point**, avec les bosses du détail : taches de camouflage. Celle du relief lissé donne de grandes faces.
- **Herbe** : elle garde le grain fin de la roche et 80 % du petit relief du sol. Sans eux, elle paraissait floue.
- **Limite des arbres** : celle du Khumbu (vers 4 000 m), pas celle des Alpes (1 800 à 2 200 m). Le relief ne descend pas sous
  2 695 m.
- Une mesure ne vaut qu'en lancements alternés, avant et après, dans les mêmes conditions : les écarts cherchés sont de l'ordre de
  1 ms.

## Repris d'autres scènes, à mettre en commun

- Appelés tels quels : `VilleDevelopment` (`IsCapture`, `TakeCaptureTurn`), `VilleCpuThread.DefaultWorkers`, `ImageFile.LoadRgba`,
  `ImageAssets.MipChain`. Rien n'a été copié.
- **À mettre en commun plus tard** : `MontagneCpuThread` a son propre triple tampon, avec un verrou court ; les autres scènes ont
  `VilleCpuExchange<T>`.

## Ce qui manque (par ordre d'effet sur l'image)

1. **Arbres** : pas d'ombre portée, ils sont moins bien posés sur la pelouse au soleil. À t = 40 à 55, beaucoup de petits arbres
   au plan moyen ; à t = 80, arbres isolés semés trop régulièrement ; avant le lever, on les voit à peine. De près, formes
   stylisées. Piste pour la vallée boisée : une fin de trajet plus basse, ou une mer de nuages qui se retire plus tôt.
2. **Matières en vue large** : à t = 80, la lumière rasante et le flou du lointain écrasent les teintes. Roche rouille assez vive
   sur la crête du premier plan (t = 40 à 55).
3. **Neige et glace** : la glace se lit de loin comme de la roche ; des taches rondes de roche restent dans la neige des dômes
   (bosses du bruit de détail).
4. **Trame régulière** sur les parois à l'ombre, à 6 ou 8 km : sans doute les facettes de la grille du relief, là où le bruit du
   détail s'arrête.
5. **Détails rares** : strates peu lisibles à l'ombre, lits de torrent, lichens, bande pâle des hautes parois. Un trait ocre fin
   traverse la paroi du sommet de droite.
6. Pas de vent dans les arbres ; flou du lointain à régler à l'œil.

## Non vérifié

- Mesure d'une passe continue de 96 s : la scène a été regardée en entier en plein écran le 23/12/2026, mais sans mesure. Le fondu
  entre deux tailles de photographie pourrait se voir en mouvement : pas cherché image par image.
- Release depuis les matières et les arbres épars ; l'allure des arbres en 1440p (seul le temps y a été mesuré).
- Direct3D 11 depuis les arbres épars : les shaders compilent, aucune capture. Avant eux, deux captures en 720p sans erreur.
- La limite des arbres à 12 km (aucune coupure cherchée) ; les six bandes de la carte du sol sur une carte lente ; toute autre
  carte que la RTX 2080 Ti, sauf le mode léger sur une puce graphique intégrée (voir « Mesures »).
