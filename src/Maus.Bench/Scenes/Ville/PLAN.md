# Ville sous la pluie, la nuit : note technique

Benchmark 2.0, 96 s. Au catalogue (`BenchmarkSuite`) : en démonstration, sans score, dans la suite livrée (`Former`) ; notée dans la
suite nouvelle (`New`), avec une référence encore provisoire ; ou seule, par `--scene ville`. Ni image ni modèle embarqué : tout est
calculé, au chargement ou dans les shaders. Longueurs en mètres.

Cette note porte aussi les **règles** et les **options de capture** communes aux six scènes du Benchmark 2.0 : ville, trou noir,
Terre, désert, montagne et gouttes.

## Ce que la scène montre

Un lent plan à hauteur d'épaule, sous une grosse averse : environ 135 m en 96 s, sans coupe.

| Temps | Image |
|---|---|
| 0 à 32 s | La rue, depuis la chaussée ; le trottoir aux enseignes remplit la gauche de l'image |
| 32 à 48 s | La caméra traverse la chaussée en biais, vers ce trottoir |
| 48 à 72 s | Le trottoir, sous trois enseignes en drapeau ; un distributeur de boissons au bord du cadre |
| 72 à 88 s | Le coin, en un seul panoramique, et l'entrée de la ruelle |
| 88 à 96 s | La ruelle, étroite et sombre |

- **Rien de faux à l'image** : aucune marque réelle, ni personnage, ni silhouette, ni voiture
  garée ou détaillée, ni déchet. Enseignes inventées, en français, japonais ou anglais simples. La vie de la rue vient des feux de
  voitures lointains et flous, et des faisceaux de leurs phares (`VilleTraffic`).
- **Un seul lieu fictif**, à la palette dominée par le blanc chaud (60 % des enseignes), pas une rue toute en néons.
- **Tout dépend du temps seul** : caméra, pluie, vent, lumières, exposition. Jamais d'un compteur d'images ni de la vitesse du
  processeur : mêmes images sur tous les PC, et une capture peut sauter d'un instant à l'autre.
- **Coût visé** : plus de 33 ms de carte par image (moins de 30 images/s) sur RTX 2080 Ti en 1440p, par un surcoût qui se voit,
  jamais une charge factice ; au-delà de 50 ms, alléger. Autres plafonds : 8 millions de triangles par vue, 3 Go de mémoire vidéo,
  20 s de chargement. Le mode léger vise les cartes intégrées.

## Règles

Communes aux six scènes du Benchmark 2.0 :

- Elles ne changent ni les scènes, ni les références, ni les scores existants. La ville, la Terre et la montagne sont au catalogue
  (`BenchmarkSuite`) ; le trou noir, le désert et les gouttes ne viennent que par leur nom (`--scene`).
- `T(` dans leurs dossiers : seulement le titre et le sous-titre d'une scène du catalogue, avec leurs quatre traductions. Pas
  d'`unsafe` (test de sécurité).
- Nom de shader unique dans tout le benchmark : les fichiers sont embarqués à plat (`ville_<module>_xxx.hlsl`). Un bloc de
  constantes a le même ordre de champs en C# et en HLSL.
- Tout fichier repris est libre (CC0 ou domaine public) et noté dans `THIRD-PARTY-NOTICES.md`. Calculer de préférence ; 50 Mo
  ajoutés au plus en tout.
- Limites de l'interface de la carte : seuls les tampons s'écrivent en calcul, pas les textures ; une texture s'envoie au
  chargement, pas pendant une image ; deux blocs de constantes de 4 Ko ; 16 textures ; 8 sorties ; ni texture 3D, ni dessin
  indirect, ni stencil ; modèle 5.0, pour que Direct3D 11 et 12 marchent tous les deux.
- Une commande trop longue fait arrêter la carte par Windows : `cmd.Flush()` entre les gros envois, `DrawFullscreenInBands` en
  plein écran.
- Un rendu se juge sur une capture regardée en pleine taille : une image réduite fabrique des halos « en escalier » qui ne sont
  pas dans le rendu.

Propres à la ville :

- **Un module qui appelle un `Mat*` ou `KitMaterial` pose la banque des matières** : `VilleMaterialBank.Acquire` dans `Load`,
  `Bind` avant de dessiner, `Dispose` à la fin. Sans elle, il lit des textures vides, sans aucune erreur.
- L'eau du sol se lit seulement par `ville_water.hlsli` ; la lumière des enseignes, par `VilleLightList.LitSigns` et
  `VilleSignFlicker` ; la place d'une enseigne, par `HalfExtents`.
- Calcul à plusieurs fils : `VilleCpuPool.Run` ; ni `Task`, ni `ThreadPool` ; `Parallel.For` au chargement seulement
  (`VilleMaterialBake`).

## Compiler et regarder

```
dotnet build src/Maus.Cli/Maus.Cli.csproj -c Release
cd src/Maus.Cli/bin/Release/net10.0-windows10.0.22621.0
.\maus.exe --benchmark --scene ville --capture DOSSIER --times 5,30,60,90 --resolution 1440p --size 2560x1440 --lang fr
```

- **Jamais le plein écran pour un simple essai** : il bloque le PC. `--capture` rend sans fenêtre et écrit des PNG
  (`{scène}-{api}-{temps}.png`). Elle est refusée avec les droits administrateur ou avec `--output`.
- `--times 5,30` : instants. `--size LxH` : taille. `--resolution 720p|1080p|1440p|4k` (1080p par défaut ; moins de 1 080
  lignes = mode léger, `MAUS_LIGHT` dans les shaders). `--api d3d11|d3d12` (d3d12 par défaut). `--lang`, `--duration-scale X`,
  `--raytracing off`, `--only gpu|cpu|demo`.
- `--sequence N` : N images de suite à chaque instant, dans le même historique (`-000`, `-001`…) : c'est ainsi qu'on voit un
  scintillement.
- `--camera x,y,z,cibleX,cibleY,cibleZ[,champ]` impose une caméra, sans flou d'objectif. Si la première valeur est négative,
  mettre une espace en tête, dans les guillemets : sinon elle est lue comme une option.
- Chaque image vient après 16 images de préchauffage. Le temps affiché est la médiane de 11 images, chacune attendue jusqu'à la
  fin de la carte.
- **Une seule capture à la fois** sur un PC, pour les six scènes : un verrou (`VilleDevelopment.TakeCaptureTurn`) fait attendre
  les autres, et la console le dit. Après 10 minutes, la capture part quand même : ses temps sont alors sans valeur.
- **Shaders compilés en fabriquant MAUS** (`tools/ShaderPack`, liste dans `Gpu/ShaderManifest.cs`) : une erreur HLSL arrête la
  compilation et donne le fichier et le point d'entrée. Seuls les shaders changés sont refaits ; changer un fichier commun de la ville
  coûte plusieurs minutes. Un nouveau point d'entrée s'ajoute à la liste ; oublié, il est compilé au lancement et noté au journal, et
  `ShaderManifestTests` le dit. Refaire une capture après chaque changement, pour voir l'image.
- En capture, chaque image attend le pas exact du processeur : mêmes fichiers d'un lancement à l'autre avec la même liste
  d'instants (vérifié à t = 30 et 60 ; une autre liste change les images, cause non cherchée), mais **le temps affiché compte
  cette attente**. Si la console écrit « partie sans son pas exact », refaire l'image, ne pas la juger.
- **Coût d'un module** : comparer avec et sans lui, `attente` enlevée des deux côtés, processeur présent, plusieurs
  lancements alternés, rien d'autre sur la carte. Ne jamais enlever `processeur` pour cela : couronnes, champs d'eau et rides
  partiraient avec lui.

## Réglages d'essai

- `MAUS_VILLE_SANS=pluie,brume` enlève des modules : `rue`, `immeubles`, `mobilier`, `enseignes`, `lumieres`, `ruelle`, `reflets`,
  `brume`, `flou`, `pluie`, `film`, `processeur`. Aussi :
  - `miroir` : la passe 3 entière ; `volume` : la lumière volumique ; `vapeur` : les panaches ;
  - `attente` : capture sans attente du pas exact, pour le chronomètre seulement (images non reproductibles).
- `MAUS_VILLE_LUMIERES_SANS=douces,contact,cases,cones` : ombres douces, ombres de contact, sources en plus par case (32 au lieu
  de 64), lampes de la ruelle dans sa pluie.
- `MAUS_VILLE_REFLETS_SANS=garde,affinage` : bord de garde, traînées affinées en travers.
- `MAUS_VILLE_PLUIE_SANS=stries,voiles,rideaux,couronnes,gouttelettes,anneaux,ruissellement`.
- `MAUS_VILLE_STATS=1` : à la fin, nombre de pièces des immeubles, du mobilier et des enseignes, triangles et dessins de leur
  dernière vue.
- Mode léger (`--resolution 720p`) : image dans le sol en demi-résolution, sans bord de garde ; ni lumière volumique, ni vapeur,
  ni ombres douces ou de contact, ni relief des surfaces ; 16 sources par case ; 27 500 gouttes au lieu de 396 500. Le travail du
  processeur ne change pas : même sol.

## Route de rendu (`VilleRoute`)

| Passe | Interface | Rôle |
|---|---|---|
| 0 | | `SetInput` et `Acquire` : dernier résultat du processeur, sans attente pendant une mesure |
| 1 | `IVilleCompute` | `VilleWaterFields` envoie les champs d'eau, puis calculs des modules |
| 2 | `IVilleShadowSource`, `IVilleShadowCaster` | Une boucle par vue d'ombre |
| 3 | `IVilleMirrored` | Image dans le sol (`Mirror`, `MirrorDepth`) : la ville symétrique par rapport à y = 0 |
| 3 bis | `IVilleMirroredResolve` | Ciel et brume de cette image ; t8 = `MirrorDepth` |
| 3 ter | la route | `VilleMirrorChain` : niveaux flous de `Mirror`, pour les vitres |
| 4 | `IVilleOpaque` | G-buffer : lumière propre, mouvement, albédo, normale, profondeur (`PackSurface`) |
| 5, 6, 7 | `IVilleResolve` | Lumières, ruelle (mode léger seulement), reflets, atmosphère, dans cet ordre |
| | | Anticrénelage temporel commun (`PostProcess`) |
| 8 | `IVilleOverlay` | Halo des tubes, flou de l'objectif, pluie, film : pas de traînée dans l'historique |
| | | Halo et image finale communs |

- **Modules**, dans l'ordre du tableau de `VilleScene.Load`, qui est aussi celui des appels dans une passe : `VilleStreet`,
  `VilleBuildings`, `VilleProps`, `VilleSigns`, `VilleLighting`, `VilleAlley`, `VilleReflections`, `VilleAtmosphere`,
  `VilleLensBlur`, `VilleRain`, `VilleLensFilm`.
- **Ajouter un module** : une classe qui porte `IVilleModule` et les interfaces des passes où elle dessine, inscrite dans ce
  tableau. La route la trouve d'après ses interfaces.
- La route pose la cible avant chaque passe et vide t0 à t13 après. Un module qui change de cible remet lui-même celle qui est
  attendue, et ne laisse pas de `SetStorageBuffer` en place.
- En passe 8, un module qui met ses propres constantes en b1 y remet `frame.Shared` ensuite : la route ne le fait pas. La
  profondeur est attachée à la cible : pour la lire en t8, la détacher d'abord (`SetRenderTarget(target)`).
- **Registres** : b0 `FrameConstants` ; b1 `VilleShared` (`Module0` à `Module3` par `SetModuleConstants`, juste avant de
  dessiner) ; t0 à t7 au module (t2 à t7 à la banque des matières) ; t8 profondeur ; t9 sources, t10 zones, t11 sources par zone,
  t12 vues d'ombre (six lignes chacune), t13 atlas ; t14 grille d'eau, t15 ondulations.
- **G-buffer** : `Albedo` = racine carrée de l'albédo, rugosité ; `Normal` = normale octaédrique, mouillé, métal. La lumière
  propre va droit dans l'image HDR. Tout objet opaque écrit son mouvement.
- Pipelines et formats en un seul endroit (`VilleLoad`). `Mirrored` dessine les faces `Front` : le miroir retourne le sens des
  triangles.

## Répartition des fichiers

| Fichier | Rôle |
|---|---|
| `VilleScene.cs` | Modules, constantes de l'image, fil du processeur ; `VilleDevelopment` (essais, verrou) |
| `VilleRoute.cs`, `VilleContracts.cs` | Ordre des passes ; interfaces, `VilleShared`, `VilleFrame`, `VilleLoad` |
| `VilleTargets.cs`, `VilleMirrorChain.cs` | Cibles et bord de garde ; niveaux flous de l'image dans le sol |
| `VilleLayout.cs` | Plan commun : parcelles, enseignes, lampadaires, boutiques, distributeurs, lanternes |
| `VilleCamera.cs`, `VilleLook.cs` | Trajet, mise au point, météo (`VilleWeather`) ; exposition, étalonnage, film, flou de l'air |
| `VilleMaterialBake.cs`, `VilleMaterialBank.cs` | Textures des matières calculées au chargement ; posées en t2 à t7 |
| `VilleBoxBatch.cs`, `ville_boxes.hlsli` | Boîtes simples : ne servent plus qu'au sol |
| `Modules/VilleStreet` | Chaussée, trottoirs, marquages, plaques, grilles (`ville_street.hlsl`) |
| `Modules/VilleKit`, `VilleBuildings`, `VilleBuildingParts` | Pièces par instances et numéros de matière ; façades |
| `Modules/VilleProps`, `VillePropMeshes` | Mobilier : lampadaires, bordures, distributeurs, poteaux, lanternes, vélos garés… |
| `Modules/VilleSigns`, `VilleSignDesign`, `VilleSignFont` | Enseignes : dessin, textes, police, halo des tubes |
| `Modules/VilleLighting`, `VilleTraffic` | Sources, zones, ombres ; feux et phares des voitures |
| `Modules/VilleAlley`, `VilleReflections`, `VilleAtmosphere` | Ruelle ; sol mouillé et vitres ; ciel, brume, vapeur |
| `Modules/VilleRain`, `VilleRainAssets` | Pluie ; abris, rideaux d'eau, gouttes des bords, lumière dans l'air |
| `Modules/VilleLensBlur`, `VilleLensFilm` | Flou de l'objectif et de l'air ; voile, reflets internes, grain, netteté |
| `Cpu/VilleCpuThread`, `VilleCpuExchange`, `VilleCpuLoad` | Fil, échange de trois tampons, bilan |
| `Cpu/VilleCpuWorkload`, `VilleCpuWater`, `VilleCpuRain`, `VilleCpuNoise` | Eau de la rue, gouttes et ondes ; tirages reproductibles |
| `Cpu/VilleCpuFrame`, `VilleWaterFields` | Résultat publié et ses tailles (`VilleWaterSpec`) ; envoi à la carte |
| `Shaders/` | 34 fichiers `ville_*`, au nom de leur module ; communs : `common`, `kit`, `lights`, `materials`, `water` |

- Tests : `tests/Maus.Core.Tests/Workshop/Ville*Tests.cs`. Ils tiennent les valeurs écrites deux fois, en C# et en HLSL (grilles,
  matières, clignotement, ruelle), le trajet, le plan, l'eau et le fil du processeur.
- **D'autres scènes du Benchmark 2.0 se servent de ce code** : un changement les touche aussi. Il s'agit de `VilleDevelopment`,
  `VilleCpuPool`, `VilleCpuExchange<T>`, `VilleCpuThread.DefaultWorkers`, `VilleCpuClock`, `VilleKeys`, `ville_lens_film.hlsl` et,
  pour le désert, `ville_lens_blur.hlsl`, `VilleAtmosphere.NoiseTile` et `VilleCpuView`.

## Plan commun (`VilleLayout`)

- **Repère** : y vers le haut, chaussée à y = 0, rue le long de z, caméra vers les z croissants ; **x positif est à gauche de
  l'image**. Chaussée |x| < 4,5 ; trottoirs de 3,5 m, hauts de 0,14 ; façades à |x| = 8 ; rue de z = −60 à 520 ; rues
  transversales de 16 m en z = 168 et 340. Rien sous y = 0 : l'image dans le sol le montrerait.
- **Tirages fixes**, mêmes valeurs à chaque lancement. Les enseignes ont un tirage à part (`staging`) et chaque boutique le sien :
  les retoucher ne déplace ni parcelles ni lampadaires.
- **Tirages sur 20 bits** (`SeedMask`) : ils passent par un nombre à virgule des sommets, relu en entier. Plus grands, le panneau
  et sa lumière ne clignoteraient plus ensemble (test).
- **Une seule ruelle** (`VilleAlley`), côté x positif, z de 119,1 à 123,45. `CutLots` et `CutSigns` passent avant tout tirage qui
  numérote les parcelles : sinon `VilleShop.Lot` se décale.
- **Enseignes** : 45 % en drapeau, un quart des parcelles sans aucune. `Across` = en drapeau, perpendiculaire à la façade :
  `Size.X` va alors en travers de la rue, d'où `HalfExtents`.
- **Trois enseignes en drapeau** placées à la main sur le trottoir (`SidewalkBlades`, z = 79,5, 91,2 et 104,8) : la caméra passe
  dessous entre t = 50 et 75. Toute enseigne tirée à moins de 1 m est retirée.
- **Lampadaires** : 45 en quinconce, tous les 26 m de chaque côté, tête à 6,4 m ; trois familles (diodes blanc froid, sodium
  orangé, blanc chaud). Quatre distributeurs (z = 41,5, 86,4, 98,2 et 131,8), feux aux carrefours, lanternes devant les
  restaurants et les bars.
- **Voitures** (`VilleTraffic`) : on roule à gauche ; aucun feu à moins de z = 158, donc jamais sur le trajet de la caméra.

## Caméra (`VilleCamera`)

- Treize poses, une toutes les 8 s : régulières, elles évitent les à-coups. Hauteur de 1,5 à 1,7 m. Champ de 33° (34 mm) dans la
  rue, 38° (29 mm) dans la ruelle ; il s'ouvre pendant le panoramique du coin (t = 72 à 88, 75°, 10° par seconde au plus).
- Point de fuite hors du centre : vers 70 % de la largeur au départ, au premier tiers à t = 60, vers 40 % dans la ruelle ; il ne
  passe au centre que vers t = 44.
- Mise au point selon le temps (13 m à t = 60, sur l'enseigne en drapeau de z = 104,8), ouverture 1,4, pose de 1/48 s.
- Plans de contrôle : **t = 5, 30, 60, 90**. La caméra passe près de tout : un détail proche doit tenir à 2 m. `VilleCameraTests`
  tient le cadrage, la distance aux murs et aux mâts, la vitesse des panoramiques.

## Échelle de lumière

Valeurs linéaires dans l'image HDR, avant exposition (luminance d'une surface vue directement). Elles ne sont pas mesurées sur des
photographies : c'est un choix de cohérence entre les modules.

| Source | Plage | Remarque |
|---|---|---|
| Ciel de nuit | 0,01 à 0,05 | Éclairé par la ville, plus clair à l'horizon |
| Façade éclairée | 0,03 à 0,25 | Jamais au-dessus du seuil du halo |
| Fenêtre allumée | 0,4 à 1,2 | Beaucoup à 0,4 |
| Vitrine | 1,5 à 4 | Blanc chaud : c'est elle qui fait la rue |
| Caisson lumineux | 1,5 à 5 | 3 pour un caisson blanc chaud ; un fond coloré reste sous 1,2 pour garder sa couleur |
| Néon | 6 à 16 | Le tube seul, **jamais sous 1,4**, même en rouge ou en bleu profond |
| Ampoule, tête de lampadaire | 20 à 60 | La source nue |

- **Halo** : seuil en luminance de 1,0, force 0,55 (`VilleLook`). Il prend les néons colorés et laisse les façades.
- **Exposition**, selon le temps seul (`ExposureAt`) : 1,1 dans la rue, 0,85 sous les enseignes, 1,55 au coin, 1,85 au fond de la
  ruelle. Contraste (`ContrastAt`) de 1,15, puis 1,05 dans la ruelle.
- **Étalonnage** : la balance des blancs (`FilmLook.WhiteBalance`) ramène le blanc chaud vers le neutre ; aucun gain teinté, sinon
  l'image devient sépia.
- **Flou de l'air** (`LensLook.AirBlur`) : rien avant 18 m, deux tiers à 108 m, ajouté au flou de l'objectif.
- **Clignotement** : `VilleSignFlicker(seed, time)` et `VilleSignLight.Flicker`, même formule (test), pour tout ce qui montre la
  lumière d'une enseigne.

## Lumières et ombres (`VilleLighting`)

- Sources triées au chargement dans une grille du sol de 18 × 152 cases de 4 m : 64 par case (16 en mode léger). Un lampadaire
  vaut 70, portée 24 m.
- **Murs** (`StreetGate`) : derrière les façades, la lumière de la rue n'entre que par les rues transversales et la ruelle.
- **Ombres fixes** : 109 vues dessinées à la première image, puis aucune (45 lampadaires, 57 vitrines les plus proches du trajet,
  7 pour la ruelle), dans un atlas de 8192 à lui : 1024 texels par lampadaire, 512 par vitrine. En mode léger : l'atlas commun de
  2048, lampadaires seulement.
- La matrice de la lumière passe **dans b0** (`BeginShadowView`, `ShadowConstants`), jamais dans `Module0` à `Module3` : un objet
  dessine son ombre avec son `ViewProj` ordinaire. La route remet la caméra après la passe.
- Pénombre selon la distance de l'obstacle (`SoftShadow`), ombres de contact dans la profondeur (12 pas, 0,7 m, 5 sources au plus,
  jusqu'à 36 m), contacts assombris (`ville_contact.hlsli`, réutilisable).
- **Sol mouillé** (`WetSpecular`) : la passe 5 n'y garde que 55 % de la brillance, élargie ; le reflet net vient de la passe 6.
  Les murs et les poteaux gardent toute la leur.
- Feux et phares des voitures : dessins additifs de la passe 5. En `IVilleOpaque`, dont le pipeline est opaque, ils auraient un
  bord dur.

## Matières (`KitMaterial`)

`VilleMat` (C#) et `MAT_` (`ville_kit.hlsli`) ont les mêmes numéros (test). `KitMaterial` est le seul pont entre la géométrie et
la bibliothèque `ville_materials.hlsli` ; `KitMirrorColor` donne la passe 3. Une pièce lit sa matière par sommet, ou celle de
l'instance (`VilleMat.Own`).

| Fonction | Matières (numéro) |
|---|---|
| `MatBrick`, `MatConcrete` | 0 Brick, 1 Concrete (`Color.a` = hauteur du mur, `Trim.a` = saleté) |
| `MatPlaster`, `MatTile` | 2 Plaster, 3 Tile, teintés par `Color` |
| `MatCurb` | 4 Stone |
| `MatRustedMetal` | 5 Zinc et 8 Galvanized, nus ; 7 Iron, peint de `Color` |
| `MatRustedMetal` et `MatCorrugate` | 16 Shutter, 20 Louvre |
| `MatGlass` | 14 Glass (derrière = `Color`), 15 ShopGlass (derrière = `Trim`) |
| `KitFlat` (rugosité) | 6 Curtain (0,8), 9 Plastic et 23 RoadSign (0,35), 11 Wood et 19 Door (0,55), 17 Awning (0,7) |
| `KitFlat`, suite | 10 Void et 12 Felt (0,9), 13 Trim (0,5, couleur `Trim`), 21 Proxy (0,8, fond de ville), 29 Foliage (0,45) |
| `KitFlat`, dessin dans `ville_props.hlsl` | 26 VendingCase, 28 VendingPanel (0,3) |
| `KitLit` | 18 Emissive, 24 Signal, 25 Vending, 27 VendingSample ; 22 Blink, × `VilleSignFlicker` |

- `KitFlat` : teinte unie, avec la pluie sur le dessus, pour toute matière sans fonction à elle.
- **Ajouter une matière** : un numéro dans `VilleMat` et dans `MAT_`, puis son cas dans `KitMaterial`. Le préfixe `MAT_` est
  réservé à ces numéros, que le test compare : les genres de relief s'appellent `RELIEF_KIND_*`.
- **Relief** par parallaxe (`MatParallax`) : 12 à 64 pas, trois par pixel traversé ; il s'efface quand un pixel couvre de 5 à
  14 mm. Ombre propre vers le lampadaire le plus proche, en 16 pas.
- Albédos dans les valeurs mesurées ; la pluie n'ajoute aucune lumière : elle assombrit ce qui est poreux et lisse la surface. La
  rouille et la peinture ne sont pas du métal.

## Le sol mouillé

C'est la partie qui décide de l'image.

- **Pas de lancer de rayons** : une image symétrique pour le sol, des reflets à l'écran pour les vitres. Le sol est plat, l'image
  symétrique montre ce qui est hors champ et marche aussi en Direct3D 11.
- **Ce que ce choix laisse de côté** : pas de reflet de reflet ; pas de reflet juste sur ce qui n'est pas horizontal ; déformation
  par l'eau approchée ; ni pluie ni sol dans l'image du sol ; sur les vitres, ce que l'image ne montre pas est relu dans l'image
  du sol, une approximation floutée.
- **Passe 3** : ni G-buffer ni lumières résolues. Chaque module y éclaire lui-même par `MirrorShade` (`ville_lights.hlsli`), avec
  la place et la normale de l'objet **réel** : 32 sources (8 en mode léger), sans ombre.
- **Taille** : celle de l'image, plus un bord de garde (5 % de chaque côté, 12,5 % en bas : 2816 × 1620 en 1440p). `GuardMirror`
  élargit la caméra, `MirrorWindow` passe de l'écran à cette image.
- **Passe 6** (`VilleReflections`) : image éclairée ; quatre traînées de plus en plus longues, tirées du **niveau 0** de
  `Mirror` ; le sol ; les vitres et les murs ruisselants, par une marche dans l'image (64 pas, 8 moitiés ; 12 et 5 en mode
  léger) ; vasques des lampadaires et feux des voitures, source par source.

| Surface | Rugosité | Reflet |
|---|---|---|
| Flaque calme | 0,04 à 0,08 | Presque net : le texte d'une enseigne reste lisible |
| Flaque agitée, film d'eau | 0,08 à 0,15, jusqu'à 0,18 au loin | Déformé par les ondulations, traînée courte |
| Bitume mouillé | 0,15 à 0,35 | Traînée verticale : 4 à 12 % de la hauteur de l'image, un huitième de large au plus |
| Bitume humide | 0,35 à 0,6 | Longue trace faible, sans forme |
| Sec | au-dessus de 0,6 | Rien |

- **Lois** (`ville_reflections_common.hlsli`) : écart type d'une traînée = 0,1 × (rugosité − 0,045) de la hauteur de l'image, donc
  4 % de long à 0,15 et 12 % à 0,35, presque net sous 0,08 ; le reflet s'efface entre 0,42 et 0,62 ; Fresnel exact de l'eau ;
  luminance lue plafonnée à 40.
- Seul ce qui regarde le ciel, sous y = 0,3, lit l'image du sol : ni toits, ni rebords, ni mobilier.
- **Trottoir**, à 14 cm du plan du miroir : `GroundPS` suit le rayon réfléchi jusqu'à la distance lue dans `MirrorDepth` et
  projette le symétrique du point. C'est exact pour la chaussée ; pour le trottoir, l'erreur ne vient que de la distance lue.
- **Mouvement** : celui d'un reflet n'est pas celui du sol. La passe 6 ajoute au mouvement l'écart vers le point reflété, à
  proportion de la part du reflet dans la lumière du pixel.
- **L'eau suit la pente** : la chaussée est bombée (2,2 %) et le trottoir penche vers sa bordure ; tous deux s'égouttent. L'eau
  libre reste dans un filet de 30 cm au pied des bordures, dans quelques ornières usées et quelques dalles affaissées. Le reste
  est mouillé, pas noyé. Autour des bouches qui fument (`VilleStreet.WarmSpots`), bitume et dalles sont presque secs.
- **Seul le reflet bouge** : les rides inclinent la normale de l'eau et, sur le bitume et les dalles mouillés, le rayon réfléchi
  (`RippledNormal`). Les anneaux de `RingPS` déplacent l'image dans une flaque seulement, à moins de 16 m. Déplacer le sol lui-même
  (marquages, bordures, pieds des poteaux) le montre comme sous une eau profonde : la rue a l'air inondée. Au loin, une ride plus
  fine qu'un pixel élargit le reflet, elle ne se dessine pas.

Champs d'eau, publiés par le processeur dans chaque `VilleCpuFrame` (tailles dans `VilleWaterSpec`) :

- `Water` : grille fixe de 128 × 2048 cases de 12,5 cm, de façade à façade, z de −2 à 254 ; hauteur d'eau et vitesse.
- `Ripples` : pentes de la surface, carte torique de 1024 × 1024 cases de 2 cm, centrée 8 m devant la caméra, **issues de tous les
  impacts**. Avec `--camera`, la fenêtre suit la caméra imposée, regard vers z.
- `Impacts` : 1 008 impacts à dessiner, un échantillon des mêmes.
- `VilleWaterFields` les envoie **à chaque image**, résultat neuf ou non, pour que le coût de la carte ne dépende pas de la
  vitesse du processeur : un tampon, puis une recopie par un dessin.
- **Lecture** (`ville_water.hlsli`) : une flaque commence à 0,25 mm d'eau, pleine à 0,7 mm. Hors de la fenêtre des ondulations,
  anneaux procéduraux. Sans processeur ou hors de la grille, flaques procédurales immobiles, avec un fondu sans couture. La grille
  s'arrête à x = 8 : la ruelle a ses flaques à elle.
- `RippleLive` (HLSL) et `DampLine` (C#) suivent la même courbe : la changer des deux côtés.

## Le processeur

Un fil à part (`VilleCpuThread`), à priorité abaissée, sur tous les cœurs logiques sauf deux (4 au plus en mode léger). **Il ne
bloque jamais le rendu pendant une mesure** : deux échanges de trois tampons sans verrou, un dans chaque sens. Il dort quand le sol
est à jour, et se réveille à chaque image du rendu.

Son travail, identique sur tous les PC et calculé par pas de 1/120 s, nourrit le sol : eau peu profonde de la rue (caniveaux,
ornières, grilles), 512 impacts par pas, ondes. L'ancienne « charge de mesure », sans effet sur l'image, a été retirée : le
processeur a ses propres tests notés.

Contrat (`IVilleCpuWorkload`), en deux parties séparées, avancer et publier :

- `Prepare` : réserve tout et calcule l'état établi, le même en mode léger. `Reset(tick, view)` : retour à cet état, nettement sous
  la seconde.
- `Advance(tick, view)` : **un** pas fixe, jamais de durée groupée. La caméra du pas vient de `VilleCamera.At(tick / 120.0)`.
- `Publish(tick, output)` : réécrit **tout** l'exemplaire, car les trois tampons tournent.
- Aucune allocation dans `Advance` ni `Publish` : un ramasse-miettes arrêterait aussi le rendu. Mêmes pas, même résultat, avec 1, 2
  ou 8 fils (test d'empreinte).
- Ce travail ne lit ni les parcelles ni les enseignes, qui changent en mode léger : même sol dans les deux modes (test).

Fonctionnement :

- **Attentes**, toutes hors mesure : au chargement et après un saut du temps (`AcquireAfterJump`, 20 s au plus) ; en capture, le
  pas exact (`AcquireExact`).
- **Saut ou retard** : `TimeJumps` compte les sauts de la scène, `LateSkips` les retards de plus d'une seconde du processeur, qui
  doivent rester à 0.
- **Pannes** : une panne, un manque de mémoire ou un pas de plus de 5 s vont dans le bilan ; le rendu continue avec le dernier
  résultat ou le repli.
- **Bilan**, une ligne à la fin : pas faits, plus grand retard du sol, temps de processeur, et toute panne.
- Une capture ne montre qu'un quart de seconde de simulation avant l'image : la tenue de l'eau dans la durée se vérifie par
  `VilleProcesseurTests`, pas par une capture.

## La pluie (`VilleRain`)

- Passe 8, d'après le temps seul, sur la carte : 396 500 gouttes en trois groupes (0,5 à 8,6 m, 6,5 à 33 m, 26 à 100 m), de 0,7 à
  5,5 mm, à leur vitesse limite. Une strie est le chemin de la goutte pendant la pose.
- **Lumière d'une goutte** (`RainPhase`) : une sphère d'eau, qui transmet 90 % de la lumière dans un cône de 82° et en réfléchit 2
  à 4 % ailleurs. Seuls gains d'image : `DropLightScale` = 4, et un gain de 2,5 à moins de 50 cm de l'objectif, qui disparaît à
  4 m. Une face lumineuse compte pour 0,4.
- **Impacts** : 40 000 dans un carré de 16 m devant la caméra, posés sur ce qu'ils touchent (`VisibleTop`), 16 000 dans la rue et
  la ruelle, et ceux du processeur. Couronnes de 0,8 à 5 cm, 0,14 s, 45 % montrées ; leur lumière est d'abord le reflet que l'eau
  renvoie à cet endroit. Pétillement par cases de 4 cm (`ImpactFizz`).
- Anneaux des flaques proches, filets sur les façades, voiles, rideaux d'eau sous les stores, gouttes des bords. Il ne pleut pas
  sous ce qui dépasse des façades (carte des abris).
- Pas de gouttes sur l'objectif : la mise au point est sur la rue, une vraie goutte sur le verre ne serait qu'une tache floue.

## Brume, vapeur et ruelle (`VilleAtmosphere`)

- **Lumière volumique** (hors mode léger) : marche en demi-résolution (`MarchScale`), 28 pas jusqu'à 48 m, 12 jusqu'à 260 m, 4
  au-delà, éclairée par les sources de t9 avec l'ombre des lampadaires. La brume diffuse vers l'avant (halos), la pluie aussi de
  côté (cônes). Historique reprojeté, puis pose en pleine résolution selon la profondeur.
- **Image dans le sol et mode léger** (`ResolvePS`) : lampes une à une et grille de lumière faite au chargement. Dans le sol, seul
  compte le trajet du sol à l'objet ; la passe 7 ajoute celui de la caméra au sol.
- **Brume** (`MistDensity`, 0,005 par mètre au sol) : amas, nappes basses au ras du sol, écharpes de 0,6 à 7,5 m qui s'effacent
  sous les têtes des lampadaires.
- **Vapeur** (`PlumeSources`) : sept panaches, huit au plus, chacun sur une bouche dessinée : trois plaques d'égout (z de 40 à
  130), un avaloir, la fenêtre de cuisine et deux climatiseurs de la ruelle. La montée est à vitesse constante : la hauteur donne
  l'âge, donc le jet, le vent, le lacet et la matière. Mêmes formules en C# (`Fill`, `PlumeEnvelope`) et dans `PlumeDensity`. Sans
  `mobilier` ou sans `ruelle`, leurs panaches partent avec leurs bouches.
- **Les lumières de la ruelle** (`VilleAlley.Lights`, 11) sont en fin de t9, avec leurs ombres, **hors des zones du sol** : seuls
  les shaders qui les demandent les voient (`NearAlley` : éclairage des surfaces et `MirrorShade`). La brume et la pluie les
  prennent ailleurs : lampes de mur calculées une à une et grille de lumière à part pour la brume, liste à elle pour la pluie. Les
  lire des deux côtés les compterait deux fois. En mode léger, `ville_alley.hlsl` les éclaire seul, sans ombre portée.

## Mesures

RTX 2080 Ti, Release, Direct3D 12, capture hors écran, carte libre, deux lancements. Elles ont été faites sans la charge de mesure du
processeur (retirée depuis) et sans l'attente du pas exact (`MAUS_VILLE_SANS=charge,attente` ; aujourd'hui, `attente` suffit) :

| Instant | 1920 × 1080 | 2560 × 1440 |
|---|---|---|
| t = 5 (rue) | 23,0 à 23,1 ms | 38,4 à 38,5 ms |
| t = 30 (rue) | 22,6 à 22,7 ms | 38,1 à 38,3 ms |
| t = 60 (trottoir) | 23,4 ms | 38,8 à 39,0 ms |
| t = 90 (ruelle) | 17,4 à 17,5 ms | 29,3 ms |

- La rue tient le coût visé ; la ruelle reste sous 33 ms (34 images/s).
- Eau ramenée au pied des bordures (23/12/2026, 1440p, trois lancements alternés avec l'ancienne) : 37,8 à 38,2 ms à t = 5, 30 et
  50, 39,2 à 39,3 ms à t = 68, soit 0,1 à 0,5 ms de moins. Sur 24 images de suite, le sol saute moins d'une image à l'autre (t = 30 et
  50). Direct3D 11 : même image, 0,15 % de points au plus à plus de 12 niveaux.
- Brume vivante et vapeur : + 6 à + 7,5 %, presque autant là où aucune vapeur ne se voit. La part de chacune n'a pas
  été mesurée.
- Lumière volumique (1440p) : 7,5 à 9 ms dans la rue, 3 ms dans la ruelle.
- L'attente du pas exact ajoutait environ 10 ms par image affichée dans la rue : ce n'est pas un coût de rendu.
- Processeur : la durée d'un pas selon le nombre de fils est écrite en tête de `VilleCpuWorkload` (ordre de grandeur). Le test
  `Cost_figures_are_written_for_the_notes` la refait et l'écrit dans sa sortie.
- Chargement (Release, shaders livrés déjà compilés) : 2 à 3 s ; 8 à 16 s la toute première fois, le temps que le pilote les
  finisse. Compilés sur place, il en fallait 292 à 799.
- Mode léger (720p, Release, sans attendre le processeur) : 4 ms par image sur la RTX 2080 Ti, 82 à 87 ms sur la puce graphique
  d'un Ryzen 9 9900X3D. Même image à l'œil sur les deux, en Direct3D 11 et 12.
- Mémoire (calculée, pas mesurée) : atlas d'ombres 256 Mo, matières environ 165 Mo ; en 1440p, 167 Mo pour les quatre traînées et
  l'image éclairée des reflets, 64 Mo pour `Mirror` et `MirrorDepth`.
- Image (1080p, sept instants) : hors des panaches, la brume vivante n'éclaircit pas l'image (+ 0,3 niveau sur 255 au
  plus). Dans les panaches, l'écart d'une image à la suivante est de 2,5 à 3,5 niveaux sur 8 images, sans aller-retour.
- Direct3D 11 (t = 30 et 90) : sans erreur, écart moyen de 0,33 et 0,65 niveau avec Direct3D 12. Mode léger (720p,
  mêmes instants) : sans erreur.

## Leçons

Sol et reflets :

- La première réduction de `Mirror` éteint les tubes fins : les traînées partent du niveau 0.
- Vasques et feux de voitures tiennent dans moins d'un pixel de l'image du sol : ils y clignotent, et le ciel recouvre les feux.
  D'où leur reflet source par source. À leur luminance entière (environ 800), les lampadaires couvrent les néons : 0,35
  (`LampReflectionShare`).
- Mélanger l'image nette et la première traînée doublait les contours : `FineMirror` calcule le flou voulu. Deux lectures en
  travers à ± 1 écart type les doublaient aussi : il en faut quatre.
- La largeur donnée par l'angle du regard faisait des enseignes proches de larges taches : un huitième de la longueur au plus.
- Sans bord de garde, les traînées du bas de l'image et les vitres du bord s'arrêtaient net.
- Une même source ne doit pas briller deux fois : passe 5 et passe 6 (`WetSpecular`). Mais la brillance réduite ne vaut que pour
  le sol : appliquée partout, elle éteignait murs et tôles.
- Des rides lues en passe 8 dans l'image déjà éclairée déplaçaient aussi les marquages, les bordures et les pieds des poteaux : la
  rue semblait sous une eau profonde. Elles n'inclinent plus que le reflet (passe 6) ; au sol, la passe 8 ne garde que le
  pétillement et les anneaux des flaques.
- Une zone sèche sans aucun reflet, au milieu de la traînée des phares, passe pour un trou dans la route : de loin, où le regard
  rase le sol, le reflet y baisse moins (`MatDry`), et le bitume sec garde un reflet large et terne.
- Sans la correction du trottoir, le reflet se décale de 28 cm, environ 27 pixels à 20 m en 1440p (calcul).

Pluie :

- Une loi de diffusion en pointe (Henyey-Greenstein, g = 0,75) allumait 75 fois toute goutte alignée sur une source : barres
  grises sur toute façade portant une lampe. Trouvé en enlevant `stries`.
- À l'échelle physique (1), les gouttes sont presque invisibles à 1/48 s ; d'où 4.
- Pétillement : diviser l'image par l'albédo prenait le reflet pour de la lumière reçue, multipliée par 17 : du sel blanc partout.
  Il prend maintenant le reflet de l'eau.
- Couronnes toutes pareilles : des paillettes. Tailles au carré du tirage, éclat propre, couleur du reflet.
- Gouttes floues à bord net : des baguettes de verre dans la ruelle. Filets réguliers sous les stores : une grille de tirets.
- Une goutte de rayon nul (`smoothstep` à bornes égales) donne n'importe quoi : case sèche par un masque (`MatDropLayer`).

Air :

- `VolumeScale` à 1,6 : cône trop fort et fond de rue laiteux ; d'où 0,55. Marche aux trois quarts au lieu de la demi-résolution :
  11 ms de plus pour 0,05 niveau d'écart sur 255.
- Ruelle laiteuse : un surplus de brume de 0,15 y suffisait (`MistAlleyExtra` est resté à 0) ; la brume comptée deux fois dans les
  lampes de mur aussi (luminance moyenne de 40 à 63 sur 255).
- Vapeur invisible aux premiers essais : une image de contrôle (boîtes en rouge, vapeur en vert plat) a montré que la logique
  était juste, mais les panaches trop clairsemés et trop sombres. Plus denses à la base, moins de vent en hauteur : sinon le
  panache couché devant une façade éclairée ne disait plus d'où il sortait.
- Un ciel plus clair ne doit pas éclaircir la brume : `AirSky` est à part.
- `AirShadow` lisait quatre lignes par vue d'ombre au lieu de six : seule la vue 0 était juste. Passer par `ShadowProject`.

Lumières et enseignes :

- L'atlas commun donnait 3 cm par texel sous un lampadaire : d'où l'atlas de 8192, dessiné une seule fois. L'atlas commun (`VilleTargets`)
  n'existe qu'en mode léger.
- Source d'une enseigne 0,3 m dessous, tournée vers le trottoir : sinon elle éclaire sa propre face. La lueur sur le mur part de
  8 cm du mur, en retrait de la face : sinon une limite d'ombre en biais la traverse.
- Au loin, la première réduction du halo commun plafonne un tube fin, qui perd le sien : `VilleSigns` le dessine donc lui-même, un
  disque par enseigne allumée.
- Une enseigne éteinte éclairait encore l'air : une seule règle, `LitSigns`, pour la rue, la brume et la pluie.
- Ombres de contact de la ruelle réduites à 0,2 m : la marche prend tout objet pour épais de 35 cm, une gaine fine assombrissait
  une large bande de mur.
- La courbe délave les fonds colorés de 1,5 à 5 en pastel : fonds sous 1,2, couleur des sources renforcée.

Image et plan :

- Contraste de 1,3 : ciel et façades écrasés au noir. Masque flou commun : néons cernés de noir ; la netteté est dans
  `VilleLensFilm`. Exposition adaptative : abandonnée, elle ferait varier l'image.
- En mode léger, une parcelle coupée par la ruelle donnait une vitrine de largeur négative : `AddShops` la saute.
- Police : « ン » au trait trop droit se lit « ソ ».

## Ce qui manque

Par ordre d'effet sur l'image :

1. **Ruelle** sous 33 ms ; ses lumières sans ombre dans sa brume (1 à 2 ms, estimé) ; reflets des appliques dans son sol, faibles.
2. **Vitrines lointaines** sans ombre : l'atlas est plein.
3. **Détails** : tous les rayons des boutiques sortent d'une seule fonction (`ShelfAlbedo`) ; fenêtres lointaines jamais revues
   (`RoomAverage`) ; coulures sous les appuis de fenêtre seulement, pas sous les balcons ni les climatiseurs ; police limitée à
   quelques signes.
4. **Cadrage à t = 60** : une enseigne et un lampadaire se touchent à l'image ; un déplacement le long de z ne suffit pas.
5. **Vapeur** absente de l'image dans le sol. Le ciel n'écrit pas de mouvement (aucune traînée vue sur 8 images).
6. **Code** : un retard d'une seconde lu d'un coup peut être compté comme un saut ; les unités de `Publish` sont comptées avec celles des pas ; `Prepare` n'a
   pas de limite totale, alors que le chargement n'attend que 20 s.

## Non vérifié

- Le temps par image et le retard du sol pendant une passe continue de 96 s : la scène a été regardée en entier et en plein écran le
  23/12/2026, sans incident mais sans mesure, avant la correction de l'eau.
- Toute autre carte que la RTX 2080 Ti ; la mémoire vidéo réelle ; le mode léger en mouvement ou sur une carte intégrée.
- L'anticrénelage sur les reflets, en mouvement. Le reflet dans la vitre du distributeur : rien de visible à t = 60, où il est vu
  presque de face.
- Une nappe de pluie grise à gauche du lampadaire, à t = 60, notée avant la loi de diffusion actuelle : pas revue depuis.
