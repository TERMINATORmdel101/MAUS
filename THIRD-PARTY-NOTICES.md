# Composants tiers

MAUS (GPL-3.0-only) utilise les bibliothèques libres suivantes, sans les modifier. Leurs licences sont compatibles avec la GPL-3.0 ; leur code source est disponible aux adresses indiquées. Quelques fichiers de Microsoft livrés avec .NET ont une autre licence : ils sont nommés sous le tableau.

| Composant | Version | Licence | Source | Usage dans MAUS |
|---|---|---|---|---|
| LibreHardwareMonitorLib | 0.9.6 | MPL-2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor | Capteurs avancés (température, tension et puissance du processeur, carte mère) par le pilote PawnIO, seulement s'il est installé |
| DiskInfoToolkit | 1.1.2 | MPL-2.0 | https://github.com/Blacktempel/DiskInfoToolkit | Dépendance de LibreHardwareMonitorLib |
| RAMSPDToolkit-NDD | 1.4.2 | MPL-2.0 | https://github.com/Blacktempel/RAMSPDToolkit | Dépendance de LibreHardwareMonitorLib ; MAUS s'en sert aussi directement pour lire les puces SPD des barrettes |
| BlackSharp.Core | 1.0.7 | MPL-2.0 | https://github.com/Blacktempel/BlackSharp | Dépendance de DiskInfoToolkit et RAMSPDToolkit |
| HidSharp | 2.6.4 | Apache-2.0 | https://software.seekye.com/hidsharp | Dépendance de LibreHardwareMonitorLib |
| Mono.Posix.NETStandard | 1.0.0 | MIT | https://github.com/mono/mono | Dépendance de LibreHardwareMonitorLib |
| System.Management, System.Diagnostics.EventLog et autres paquets .NET | 10.x | MIT | https://github.com/dotnet/runtime | WMI, journaux d'événements |
| Runtime .NET et WPF (Microsoft.NETCore.App, Microsoft.WindowsDesktop.App) | 10.x | MIT, sauf six fichiers nommés sous le tableau | https://github.com/dotnet/dotnet | Livrés avec MAUS (application autonome) : exécution du programme et interface |
| Vortice.DirectX, Vortice.Direct3D11, Direct3D12, DXGI, D3DCompiler, Direct2D1 (DirectWrite, WIC) | 3.8.3 | MIT (Copyright (c) Amer Koleci and Contributors) | https://github.com/amerkoleci/Vortice.Windows | Benchmark visuel : accès à Direct3D 11 et 12, compilation des shaders, police de l'interface, images PNG |
| Vortice.Mathematics | 2.1.0 | MIT (Copyright (c) Amer Koleci and Contributors) | https://github.com/amerkoleci/Vortice.Mathematics | Dépendance de Vortice |
| SharpGen.Runtime, SharpGen.Runtime.COM | 2.4.2-beta | MIT ((c) 2010-2017 Alexandre Mutel, 2017-2023 Jeremy Koritzinsky, 2023-2024 Amer Koleci) | https://github.com/SharpGenTools/SharpGenTools | Dépendance de Vortice |

**Fichiers de Microsoft sous une autre licence** : six fichiers de .NET et de WPF livrés avec MAUS ne sont pas sous licence MIT (liste de Microsoft : https://github.com/dotnet/core/blob/main/license-information-windows.md). Cinq sont sous la licence « .NET Library » (https://dotnet.microsoft.com/dotnet_library_license.htm) : `coreclr.dll`, `Microsoft.DiaSymReader.Native.amd64.dll`, `PresentationNative_cor3.dll`, `vcruntime140_cor3.dll` et `wpfgfx_cor3.dll`. Le sixième, `D3DCompiler_47_cor3.dll`, est sous la licence du SDK Windows (https://learn.microsoft.com/legal/windows-sdk/license). Deux autres fichiers donnent à .NET l'accès aux fonctions de Windows : `Microsoft.Windows.SDK.NET.dll` (10.0.22621.x) et `WinRT.Runtime.dll` (C#/WinRT 2.2.0, projet sous licence MIT, https://github.com/microsoft/CsWinRT). Ils viennent du paquet `Microsoft.Windows.SDK.NET.Ref`, qui renvoie à la licence du SDK Windows (https://aka.ms/WinSDKLicenseURL).

**Fichiers précompilés** : pour que MAUS s'ouvre plus vite, la fabrication compile à l'avance, pour Windows x64 (option ReadyToRun de .NET), LibreHardwareMonitorLib, ses dépendances et `WinRT.Runtime.dll`. Leur code n'est pas modifié, mais ces fichiers n'ont pas la même empreinte que ceux des paquets NuGet.

**Benchmark visuel** : les scènes « Anneau de la géante », « Champ de bataille » (chars compris), « Collision galactique » et « Forge fractale », les shaders et les tests du processeur sont écrits pour MAUS et calculés à partir de formules (aucun modèle 3D, aucune texture ni aucun code de démo tiers). La scène « Cabinet de curiosités » utilise des modèles scannés, des textures et un ciel HDR de Poly Haven (ci-dessous) ; le test de lancer de rayons « Galerie des glaces » reprend la forme de cinq de ces modèles pour ses statues (sans leurs textures) et construit tout le reste par le calcul (salle, miroirs, lustres, marbres, ciel, jardins). Leur code, leurs shaders et les lecteurs de fichiers glTF et HDR sont écrits pour MAUS. Les techniques publiées dont ils s'inspirent sont citées dans les commentaires du code (Mandelbox de T. Lowe, problème restreint à trois corps de Toomre et Toomre, anticrénelage temporel de B. Karis, halo de J. Jimenez, courbe filmique de K. Narkowicz, transformée en distance de Felzenszwalb et Huttenlocher, éclairage par harmoniques sphériques de Ramamoorthi et Hanrahan, environnement préfiltré de B. Karis et de Colbert et Křivánek, tangentes de E. Lengyel, relief par parallaxe de Brawley et Tatarchuk, ombres douces de R. Fernando, repère orthonormé de J. R. Frisvad corrigé par Duff et al., diffusion de Henyey et Greenstein, approximation de Fresnel de C. Schlick). La police Segoe UI de Windows est dessinée par DirectWrite sur le PC de l'utilisateur ; elle n'est pas redistribuée.

**Poly Haven** (https://polyhaven.com) : modèles, textures et ciel HDR publiés sous licence **CC0 1.0** (domaine public : utilisation, modification et redistribution libres, même commerciales, mention non obligatoire ; https://polyhaven.com/license). Les scènes « Cabinet de curiosités » et « Galerie des glaces » du benchmark utilisent les fichiers ci-dessous, sans les modifier, dans le dossier `Assets/PolyHaven` livré à côté de MAUS.exe (33 Mo). Leurs auteurs sont cités par reconnaissance :

| Fichiers | Contenu | Auteurs |
|---|---|---|
| `ballroom` (2K, HDR) | Ciel HDR d'une salle de bal (lumière et reflets de la scène) | Sergej Majboroda |
| `rosewood_veneer1` (2K) | Texture : plaqué de bois de rose (table) | Jenelle van Heerden |
| `herringbone_parquet` (1K) | Texture : parquet en point de Hongrie | Jenelle van Heerden (traitement), Sergej Majboroda (photographie) |
| `marble_bust_01` (2K) | Modèle : buste en marbre | Rico Cilliers |
| `horse_statue_01` (2K) | Modèle : statue de cheval | Rico Cilliers |
| `brass_vase_03` (1K) | Modèle : vase en laiton | Rico Cilliers |
| `antique_ceramic_vase_01` (1K) | Modèle : vase ancien en céramique | James Ray Cock |
| `tea_set_01` (1K) | Modèle : service à thé | Rico Cilliers (modélisation), James Ray Cock (textures), Jurita Burger (motifs) |
| `alarm_clock_01` (1K) | Modèle : réveil | James Ray Cock (modélisation et textures), Yann Kervran (armature) |
| `Lantern_01` (1K) | Modèle : lanterne | Rajil Jose Macatangay |
| `Camera_01` (1K) | Modèle : appareil photo | Rajil Jose Macatangay |
| `carved_wooden_elephant` (1K) | Modèle : éléphant en bois sculpté | Greg Zaal |
| `antique_katana_01` (1K) | Modèle : katana ancien | Tal Swicegood |

**Images de la Terre de la NASA** (domaine public : les images produites par la NASA ne sont pas protégées par le droit d'auteur aux États-Unis ; utilisation et redistribution libres, la NASA demande d'être citée comme source et que son nom ne serve pas à suggérer un soutien ; https://www.nasa.gov/nasa-brand-center/images-and-media/). La scène « La Terre vue de l'orbite » (benchmark 2.0, hors de la passe normale) utilise quatre images réduites et réencodées en JPEG, dans le dossier `Assets/Terre` livré à côté de MAUS.exe (36,2 Mo en tout), à partir de ces originaux, téléchargés le 4/11/2026 depuis les pages de Visible Earth et de NASA Earth Observatory, aujourd'hui servies par science.nasa.gov (les adresses visibleearth.nasa.gov et earthobservatory.nasa.gov y renvoient) :

| Fichier livré | Original (taille) | Source exacte | Crédit |
|---|---|---|---|
| `terre_surface.jpg` (16 384 × 8 192, 21,7 Mo) | `world.200407.3x21600x10800.jpg` (21 125 326 octets) | https://assets.science.nasa.gov/content/dam/science/esd/eo/images/bmng/bmng-base/july/world.200407.3x21600x10800.jpg | NASA Earth Observatory, Reto Stöckli, Blue Marble Next Generation (juillet 2004) |
| `terre_relief.jpg` (16 384 × 8 192, 10,5 Mo ; terres et fonds marins réunis) | `gebco_08_rev_elev_21600x10800.jpg` (14 107 764 octets) | https://assets.science.nasa.gov/content/dam/science/esd/eo/images/bmng/topography/gebco_08_rev_elev_21600x10800.jpg | NASA Earth Observatory, d'après GEBCO_08 (Blue Marble Next Generation, topographie) |
| (même fichier) | `gebco_08_rev_bath_5400x2700.jpg` (2 940 609 octets) | https://assets.science.nasa.gov/content/dam/science/esd/eo/images/bmng/bathymetry/gebco_08_rev_bath_5400x2700.jpg | NASA Earth Observatory, d'après GEBCO_08 (Blue Marble Next Generation, bathymétrie) |
| `terre_lumieres.jpg` (13 500 × 6 750, 3,1 Mo) | `BlackMarble_2016_3km_gray.jpg` (3 064 569 octets) | https://assets.science.nasa.gov/content/dam/science/esd/eo/images/imagerecords/144000/144897/BlackMarble_2016_3km_gray.jpg | NASA Earth Observatory, Joshua Stevens, d'après Suomi NPP VIIRS (Miguel Román, NASA GSFC), Black Marble 2016 |
| `terre_nuages.jpg` (2 048 × 1 024, 0,9 Mo) | `cloud_combined_2048.jpg` (829 367 octets) | https://assets.science.nasa.gov/content/dam/science/esd/eo/content-feature/bluemarble/images/cloud_combined_2048.jpg | NASA Goddard Space Flight Center, Reto Stöckli, Blue Marble (nuages, MODIS) |

Rien d'autre n'a été téléchargé (ni programme ni script). Le relief, la mer, les nuages en volume, l'atmosphère, la lueur de l'air, les étoiles et les éclairs sont calculés par MAUS (diffusion de Rayleigh et Mie de Bruneton et Neyret, paramétrage de la transmittance de Bruneton 2017, phase de Cornette et Shanks, diffusion multiple des nuages par octaves de Wrenninge, pentes de la mer de Cox et Munk, tourbillons de Lamb et Oseen).

**Benchmark 2.0, « Aube en montagne »** (`src/Maus.Bench/Scenes/Montagne/Assets`, livrés à côté de MAUS.exe dans `Assets/Montagne`, 14,0 Mo) : le code et les shaders sont écrits pour MAUS ; le relief et six matières viennent de sources libres, sans texte ni marque dans l'image.

| Fichier | Source et adresse | Licence |
|---|---|---|
| `montagne_relief.r16.gz` (5,3 Mo) | Altitudes du massif de l'Everest (Khumbu, Népal), 64 tuiles « Terrarium » de niveau 13 du jeu « Terrain Tiles » du registre AWS Open Data (https://registry.opendata.aws/terrain-tiles/), `https://s3.amazonaws.com/elevation-tiles-prod/terrarium/13/{x}/{y}.png` pour x de 6068 à 6075 et y de 3430 à 3437 (3,2 Mo téléchargés le 4 novembre 2026), décodées, assemblées en 2048 × 2048 altitudes au quart de mètre, puis compressées | Données d'altitude SRTM (NASA, USGS), GMTED2010 (USGS) et ETOPO1 (NOAA) : domaine public ; liste des sources par région : https://github.com/tilezen/joerd/blob/master/docs/attribution.md |
| `roche_couleur.jpg`, `roche_normale.jpg` | Poly Haven « Rock Face 03 » (Dario Barresi, photographie ; Rico Cilliers, traitement), `https://dl.polyhaven.org/file/ph-assets/Textures/jpg/1k/rock_face_03/rock_face_03_diff_1k.jpg` et `..._nor_gl_1k.jpg` | CC0 1.0 |
| `eboulis_couleur.jpg`, `eboulis_normale.jpg` | Poly Haven « Aerial Rocks 02 » (Rob Tuytel), `https://dl.polyhaven.org/file/ph-assets/Textures/jpg/1k/aerial_rocks_02/aerial_rocks_02_diff_1k.jpg` et `..._nor_gl_1k.jpg` | CC0 1.0 |
| `neige_normale.jpg` | Poly Haven « Snow 02 » (Rob Tuytel), `https://dl.polyhaven.org/file/ph-assets/Textures/jpg/1k/snow_02/snow_02_nor_gl_1k.jpg` | CC0 1.0 |
| `pelouse_couleur.jpg` | Poly Haven « Aerial Grass Rock » (Rob Tuytel), `https://dl.polyhaven.org/file/ph-assets/Textures/jpg/1k/aerial_grass_rock/aerial_grass_rock_diff_1k.jpg` | CC0 1.0 |
| `affleurements_couleur.jpg`, `affleurements_normale.jpg` | Poly Haven « Aerial Rocks 04 » (Rob Tuytel), `https://dl.polyhaven.org/file/ph-assets/Textures/jpg/1k/aerial_rocks_04/aerial_rocks_04_diff_1k.jpg` et `..._nor_dx_1k.jpg` | CC0 1.0 |
| `pre_couleur.jpg` | Poly Haven « Rocky Terrain 02 » (Amal Kumar), `https://dl.polyhaven.org/file/ph-assets/Textures/jpg/1k/rocky_terrain_02/rocky_terrain_02_diff_1k.jpg` | CC0 1.0 |

Les neuf images Poly Haven sont reprises sans modification (1 024 × 1 024, 8,7 Mo en tout) ; le programme les regroupe en mémoire au chargement, sans toucher aux fichiers. Les coefficients de l'air (Rayleigh, Mie, ozone) sont ceux publiés par Bruneton et Neyret (2008) et Hillaire (2020).

**DirectX Shader Compiler (DXC)** (Microsoft, paquet NuGet `Microsoft.Direct3D.DXC` 1.9.2609.5, https://github.com/microsoft/DirectXShaderCompiler) : utilisé seulement **pendant la fabrication** de MAUS, comme outil, pour compiler les shaders du lancer de rayons (modèle 6.5, que le compilateur de Windows ne connaît pas). Il n'est **pas** livré avec MAUS ; le code compilé (DXIL) embarqué dans `Maus.Bench.dll` vient des shaders de MAUS (GPL-3.0, `src/Maus.Bench/Shaders/Dxil`).

**Inno Setup 7** (Jordan Russell et Martijn Laan, https://jrsoftware.org/isinfo.php) : fabrique l'installateur publié sur GitHub, que winget utilise aussi. Son programme de désinstallation (`unins000.exe`) reste dans le dossier de MAUS. Le paquet du Microsoft Store n'en contient pas.

Le texte de la MPL-2.0 : https://mozilla.org/MPL/2.0/. Les fichiers couverts par la MPL-2.0 restent sous cette licence ; MAUS n'en modifie aucun. Le texte de l'Apache-2.0, licence de HidSharp (Copyright 2010-2025 James F. Bellinger), est dans `licenses/Apache-2.0.txt`, livré avec MAUS ; c'est le fichier `LICENSE.txt` du paquet HidSharp, sans modification.

**Pilote PawnIO** (namazso, https://github.com/namazso/PawnIO) : il n'est **pas** distribué avec MAUS. L'utilisateur l'installe s'il le souhaite, par winget (`namazso.PawnIO`), depuis l'Atelier, et peut le retirer de la même façon. Les modules PawnIO signés livrés avec MAUS sont les douze inclus dans LibreHardwareMonitorLib (même projet PawnIO.Modules et même licence LGPL-2.1-or-later que les suivants), plus les cinq modules officiels ci-dessous.

**Modules PawnIO.Modules 0.2.11** (namazso et contributeurs, LGPL-2.1-or-later, https://github.com/namazso/PawnIO.Modules, étiquette `0.2.11`) : MAUS inclut, sans les modifier, cinq modules compilés et signés de cette version, dans `Maus.Core.dll` (ressources `Maus.Core.PawnIo.*`). Ils ne servent qu'à lire les timings et horloges du contrôleur mémoire des processeurs Intel et les puces SPD des barrettes, si l'utilisateur a installé PawnIO et ouvert les droits administrateur.

| Module | Rôle dans MAUS | SHA-256 |
|---|---|---|
| `IntelMCHBAR.bin` | Lecture des registres du contrôleur mémoire (fenêtre MCHBAR) ; le module ne sait que lire et refuse toute adresse hors de la fenêtre | `3f82b832d99b4aac37d2a20fdb7c9baa2a3bc0488612c9019c9484eb0e8a6eae` |
| `IntelMSR.bin` | Lecture des MSR 0x620 et 0x621 (plage et fréquence du ring) ; le module sait aussi écrire quelques MSR de puissance, fonction que MAUS n'appelle jamais | `d6ed85d65ab17a22f813ef98207d6d537155ee2ded5976a21cb48413c9b92e5f` |
| `SmbusI801.bin` | Bus SMBus des chipsets Intel : lecture des puces SPD des barrettes. Le module sait écrire sur le bus ; MAUS filtre chaque transfert et ne laisse passer que le choix de page SPD (`Workshop/Memory/PawnIo/SpdBusDriver.cs`) | `a0f7d066e7efda28c0e754c1f52dbd8dc280d388ba8575b514a80cb67490530c` |
| `SmbusPIIX4.bin` | Bus SMBus des chipsets AMD, même usage et même filtre | `91f9b4b1c39e3d399ce48477a89d8f6bd3e58a2241064a4daec3a1513dff56e5` |
| `SmbusNCT6793.bin` | Bus SMBus de certaines puces Nuvoton, même usage et même filtre | `db068c6a87c0066ebfb7f691d88422fee8af350898e7a7f0db100fd6632bab17` |

Les cinq modules viennent de l'archive de la version 0.2.11 publiée sur GitHub (SHA-256 `43608cb89bc84247fef1368a139013f7d043e17db6d6c8dfc9b46bf0905a81f4`). Le code source de ces cinq modules (`IntelMCHBAR.p`, `IntelMSR.p`, `SmbusI801.p`, `SmbusPIIX4.p`, `SmbusNCT6793.p`) est disponible à l'adresse ci-dessus ; le texte de la LGPL-2.1 est dans `licenses/LGPL-2.1.txt`, livré avec MAUS. Vous pouvez remplacer ces modules par une version modifiée en recompilant MAUS avec vos fichiers `.bin` (dossier `src/Maus.Core/Workshop/Memory/PawnIo/`). Le pilote PawnIO officiel ne charge toutefois que des modules signés par son auteur.

**PresentMon 2.6.0** (Intel Corporation, licence MIT, https://github.com/GameTechDev/PresentMon, publication `v2.6.0`) : MAUS inclut, sans le modifier, l'outil en ligne de commande `PresentMon-2.6.0-x64.exe` de cette publication (signé par Intel ; SHA-256 `b2a706bc6ad475749e3b7e3409263aa1e6906d45bdcf993f6dbc0f660188f1af`), sous le nom `PresentMon.exe`, dans le dossier `PresentMon` de MAUS. Il sert uniquement à mesurer les images par seconde, pour le « Relevé pendant une partie » de l'Atelier et pour le compteur d'images par seconde de la fenêtre de surveillance, en écoutant les événements d'affichage de Windows : il ne touche ni aux jeux ni aux réglages. MAUS ne le lance que si son empreinte est exactement celle ci-dessus. Le texte de sa licence est livré dans `licenses/PresentMon-LICENSE.txt` de l'installation (dans le dépôt : `third-party/PresentMon/LICENSE.txt`) :

> Copyright (C) 2017-2024 Intel Corporation. Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions: The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software. THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

Ce même texte de la licence MIT, à partir de « Permission is hereby granted », vaut pour les autres composants sous licence MIT cités plus haut, avec ces mentions de droits d'auteur :

- .NET, WPF et paquets `System.*` : Copyright (c) .NET Foundation and Contributors ;
- Vortice : Copyright (c) Amer Koleci and Contributors ;
- SharpGen : (c) 2010-2017 Alexandre Mutel, 2017-2023 Jeremy Koritzinsky, 2023-2024 Amer Koleci ;
- C#/WinRT : Copyright (c) Microsoft Corporation ;
- Mono.Posix.NETStandard : © Microsoft Corporation ; mentions complètes, dont des parties sous licence BSD, dans https://github.com/mono/mono/blob/main/LICENSE.

.NET et WPF reprennent eux-mêmes d'autres composants libres, cités dans https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT et https://github.com/dotnet/wpf/blob/main/THIRD-PARTY-NOTICES.TXT.

## Sources de données techniques (non incluses comme code)

- **ZenStates-Core** (Ivan Rusanov, GPL-3.0, https://github.com/irusanov/ZenStates-Core) : emplacement et découpage des registres du contrôleur mémoire des Ryzen (UMC, bus SMN) et disposition des tables PM (FCLK, UCLK, MCLK, tensions). Pour les APU Raven Ridge et Picasso (table 0x1E0004), la disposition est recoupée avec ryzen_monitor_ng et TuxTimings ; pour Renoir (tables 0x370000 à 0x370002), ZenStates-Core et RyzenAdj divergent : MAUS n'utilise alors que la disposition générique de la famille, signalée « à vérifier ». Pour huit tables du Ryzen 7000 (0x540000 à 0x540003 et 0x540100 à 0x540103), ZenStates-Core dit elle-même que les positions ne sont pas vérifiées : MAUS les signale aussi « à vérifier ». La largeur des champs en DDR4 est recoupée avec CoreFreq (Cyril Courtiat, GPL-2.0, https://github.com/cyring/CoreFreq, fichier `x86_64/amd_reg.h`). Ce sont des faits matériels, relus par le code propre de MAUS (`Workshop/Memory/ZenMemoryController.cs`) ; MAUS étant lui aussi sous GPL-3.0, la reprise de ces tables est compatible, et la source est citée.
- **memtest86+** (GPL-2.0, https://github.com/memtest86plus/memtest86plus) : emplacements des octets SPD des profils XMP 2.0 (DDR4) et XMP 3.0 (DDR5), utilisés pour vérifier le décodeur de MAUS (`Workshop/Memory/SpdDecoder.cs`, code propre).
- **Normes JEDEC** JESD21-C (annexe L, DDR4) et JESD400-5 (DDR5) : structure générale des puces SPD.
- **Fiches techniques Intel** (volume 2, registres MCHBAR : documents 324642 et 326765 pour Sandy et Ivy Bridge, 328898, 329002 et 330835 pour Haswell et Broadwell, 336465 pour Skylake à Comet Lake, 341078, 636761 et 631122 pour Ice Lake, Rocket Lake et Tiger Lake, 655259 et les fiches 13e génération pour Alder et Raptor Lake, 795258, 835538, 844345 et 831649 pour les Core Ultra), **memtest86+** (GPL-2.0, `system/imc/x86/intel_*.c`), **coreboot** (GPL-2.0, initialisation mémoire native de Sandy Bridge et Haswell), **CoreFreq** (Cyril Courtiat, GPL-2.0, https://github.com/cyring/CoreFreq, structures `*_IMC_*` de `intel_reg.h`), un relevé réel publié dans les discussions de CoreFreq (i7-12700H) et le **noyau Linux** (GPL-2.0 : `intel-uncore-frequency`, `intel-family.h`, `igen6_edac`, `ie31200_edac`, `i915`) : emplacement et découpage des registres du contrôleur mémoire Intel, réunis dans `Catalog/intel-memory-controller.json`, où chaque champ cite ses sources. Ce sont des faits matériels relus par le code propre de MAUS (`Workshop/Memory/IntelMemoryController.cs`).
