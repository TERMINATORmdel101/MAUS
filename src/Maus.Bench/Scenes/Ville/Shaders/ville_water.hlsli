// Benchmark MAUS, ville : lecture des champs d'eau publiés par le processeur (t14, t15, posés par la route à chaque passe).
#ifndef MAUS_VILLE_WATER_HLSLI
#define MAUS_VILLE_WATER_HLSLI
#include "ville_common.hlsli"

Texture2D<float2> WaterGrid : register(t14);    // hauteur d'eau (m), vitesse d'écoulement (m/s)
Texture2D<float2> RippleField : register(t15);  // pentes de la surface (dh/dx, dh/dz), carte torique, cinq niveaux

// Repli sans processeur, hors de la grille, ou avant le premier résultat : quelques flaques, immobiles, pas une rue inondée.
float ProceduralWaterDepth(float2 xz)
{
    return max(Fbm(float3(xz * 0.22, 1.7), 3) - 0.16, 0.0) * 0.02;
}

// Hauteur d'eau en mètres. Pas de couture entre la grille et le repli : au bout de la rue, le fondu prend les 8 derniers mètres de la grille ;
// sur les côtés (rues transversales) et derrière, où elle ne peut rien céder, ses bords se prolongent sur 6 m.
float WaterDepth(float2 xz)
{
    if (CpuInfo.z < 0.5)
    {
        return ProceduralWaterDepth(xz);
    }

    float2 uv = (xz - WaterWindow.xy) * WaterWindow.zw;
    float beyond = max(max(max(-uv.x, uv.x - 1.0) / WaterWindow.z, -uv.y / WaterWindow.w), 0.0);
    float grid = (1.0 - smoothstep(0.0, 6.0, beyond)) * smoothstep(0.0, 8.0, (1.0 - uv.y) / WaterWindow.w);
    if (grid <= 0.0)
    {
        return ProceduralWaterDepth(xz);
    }

    float depth = WaterGrid.SampleLevel(LinearClamp, uv, 0).x;
    return grid >= 1.0 ? depth : lerp(ProceduralWaterDepth(xz), depth, grid);
}

// Seuils de l'eau vue (mètres). La grille du processeur ne compte que l'eau au-dessus du grain du bitume : rien, ou moins de 0,25 mm, sur
// presque toute la rue ; plusieurs millimètres dans les caniveaux et les creux. Une flaque commence à 0,25 mm. En dessous, une bordure
// saturée d'eau, plus lisse que le bitume mouillé.
static const float PuddleStart = 0.00025;
static const float PuddleFull = 0.0007;
static const float ShoreStart = 0.0001;

// Passage progressif du bitume humide (0) à la flaque (1).
float PuddleAmount(float depth)
{
    return smoothstep(PuddleStart, PuddleFull, depth);
}

// Bordure d'une flaque (0 à 1), là où l'eau affleure sans couvrir le grain.
float ShoreAmount(float depth)
{
    return smoothstep(ShoreStart, PuddleStart, depth);
}

// Part des ronds de pluie que les ondes du processeur remplacent dans une flaque : aucune. Il y laisse tomber 150 gouttes par mètre carré et
// par seconde : leurs ondes se croisent en un clapot serré, lu dans des cases de 2 cm, qui hachait le reflet d'un trou en petites briques.
// Elles bercent l'eau (RippleSlopeAniso) ; les ronds sont dessinés un à un (WaterRings, ville_rain_ground.hlsl).
float RippleLive(float depth)
{
    return 0.0;
}

// Vitesse d'écoulement en m/s (0 à 0,4 dans les caniveaux, jusqu'à 2 près des grilles) : 0 sans processeur ou hors de la grille.
float WaterSpeed(float2 xz)
{
    if (CpuInfo.z < 0.5)
    {
        return 0.0;
    }

    float2 uv = (xz - WaterWindow.xy) * WaterWindow.zw;
    float inside = step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0);
    return WaterGrid.SampleLevel(LinearClamp, uv, 0).y * inside;
}

// Part du champ d'ondulations du processeur en ce point (0 hors de sa fenêtre et sans processeur) : le reste reçoit les anneaux procéduraux.
float RippleWindowWeight(float2 xz)
{
    if (CpuInfo.z < 0.5)
    {
        return 0.0;
    }

    return 1.0 - smoothstep(0.7, 1.0, length(xz - RippleWindow.xy) / RippleWindow.z);
}

// Ce que la pluie fait à une eau calme, en plus de la houle : pente (xy), et ce que le pixel ne montre plus (z, de 0 à 1), à changer en
// rugosité. Pente nulle : ses ronds courent trop vite pour l'anticrénelage, qui les effaçait, et sont posés après lui (WaterRings,
// ville_rain_ground.hlsl). Au loin, ils ne se dessinent plus : l'eau y devient un peu plus rugueuse, sans cesser d'être un miroir.
// footprint : taille du pixel au sol (m), moyenne géométrique de son petit et de son grand côté.
float3 RainRingSlope(float2 xz, float time, float footprint)
{
    return float3(0.0, 0.0, 0.25 * smoothstep(0.008, 0.024, footprint));
}

// Pentes de l'eau en un point du sol vu à cette distance : nulles hors de la fenêtre et sans processeur. Le niveau suit la taille
// du pixel au sol, allongée quand le regard rase, pour éviter le scintillement au loin.
float2 RippleSlope(float2 xz, float distance)
{
    if (CpuInfo.z < 0.5)
    {
        return 0.0;
    }

    float fade = RippleWindowWeight(xz);
    if (fade <= 0.0)
    {
        return 0.0;
    }

    uint width, height;
    RippleField.GetDimensions(width, height);
    float texel = 1.0 / (RippleWindow.w * width);
    float pixel = distance * 2.0 * InvResolution.y / Proj[1][1];
    float grazing = sqrt(max(distance / max(abs(CameraPos.y), 0.1), 1.0));
    float lod = clamp(log2(max(pixel * grazing / texel, 1.0)), 0.0, 4.0);
    return RippleField.SampleLevel(LinearWrap, xz * RippleWindow.w, lod) * fade;
}

// Houle d'une flaque : le même champ, dont on ne garde que les ondes de plus de 30 cm. Vent et pluie font respirer le reflet, une enseigne y
// ondule sans se défaire. Lu au niveau des cases de 16 cm, où la pente vaut 0,011 en moyenne ; le passage d'une case à l'autre est adouci,
// sinon leur grille se voit dans une ligne droite. Un tiers seulement : vu de si bas, la moitié coupait déjà les lettres en morceaux.
// dx, dy : dérivées de xz à l'écran.
float2 RippleSlopeAniso(float2 xz, float2 dx, float2 dy)
{
    const float cells = 128.0;
    const float share = 0.32;
    float fade = RippleWindowWeight(xz);
    if (fade <= 0.0)
    {
        return 0.0;
    }

    float2 at = xz * RippleWindow.w * cells - 0.5;
    float2 cell = floor(at);
    float2 f = at - cell;
    f = f * f * (3.0 - 2.0 * f);
    float2 pixel = max(abs(dx), abs(dy)) * RippleWindow.w * cells;
    return RippleField.SampleLevel(LinearWrap, (cell + f + 0.5) / cells, 3.0 + max(log2(max(pixel.x, pixel.y)), 0.0)) * fade * share;
}

#endif
