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
// Elles bercent l'eau (RippleSlopeAniso) ; les ronds sont dessinés un à un (RainRingSlope).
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

// Une taille de ronds. Une case du monde porte un rond à la fois, né à une place et un instant nouveaux à chaque cycle ; un point lit les
// quatre cases voisines, plus loin qu'un rond ne va. Rend la pente de l'eau. ahead : sens du regard au sol ; pixel : taille du pixel dans ce
// sens, puis en travers (m) ; wave : longueur d'onde à la naissance et à la fin (m).
float2 RainRingLayer(float2 xz, float time, float cell, float cycle, float life, float share, float2 wave, uint salt, float2 ahead, float2 pixel)
{
    const float speed = 0.28;
    float2 first = floor(xz / cell - 0.5);
    float2 slope = 0.0;
    [unroll]
    for (uint k = 0u; k < 4u; k++)
    {
        float2 id = first + float2(k & 1u, k >> 1u);
        uint seed = HashU((uint)(int)id.x * 73856093u ^ (uint)(int)id.y * 19349663u ^ salt);
        float clock = time / cycle + (seed & 0xFFFFu) / 65536.0;
        float turn = floor(clock);
        uint drop = HashU(seed ^ (uint)turn * 2654435761u);
        float age = (clock - turn) * cycle / life;
        if (age >= 1.0 || (drop & 0xFFu) >= (uint)(share * 256.0))
        {
            continue;
        }

        float2 jitter = float2((drop >> 8) & 0xFFFu, drop >> 20) / 4095.0 - 0.5;
        float2 away = xz - (id + 0.5 + jitter * 0.8) * cell;
        float r = length(away);
        float2 outward = away / max(r, 1e-4);
        float behind = r - speed * life * age;

        // La crête de tête, raide devant, puis deux rides plus faibles derrière elle ; toutes s'allongent en s'éloignant du centre.
        float length_ = lerp(wave.x, wave.y, age);
        float reach = length_ * (behind > 0.0 ? 0.42 : 0.95);
        float shape = sin(behind / length_ * 6.28318) * exp(-behind * behind / (reach * reach));

        // Le pixel moyenne une ride plus fine que lui, dans le sens où il la coupe : très long dans le sens du regard, étroit en travers.
        float2 cut = float2(dot(outward, ahead), outward.x * ahead.y - outward.y * ahead.x) * pixel;
        float seen = exp(-3.0 * dot(cut, cut) / (length_ * length_));
        slope += outward * (shape * seen * (1.0 - age) * (1.0 - age) * saturate(r / 0.02));
    }

    return slope;
}

// Ronds de pluie dans une eau calme : elle fait miroir, et chaque goutte y pousse un rond qui s'élargit et meurt. Peu nombreux (trois vivants
// par mètre carré, un grand pour deux petits) : un miroir qu'on reconnaît, dérangé seulement là où une goutte vient de tomber. Rend la pente
// (xy) et ce que le pixel ne montre plus (z, de 0 à 1), à changer en rugosité. footprint : taille du pixel au sol (m), moyenne géométrique
// de son petit et de son grand côté.
float3 RainRingSlope(float2 xz, float time, float footprint)
{
    float2 toPoint = xz - CameraPos.xz;
    float flat2 = dot(toPoint, toPoint);
    float stretch = sqrt(clamp(abs(CameraPos.y) * rsqrt(flat2 + CameraPos.y * CameraPos.y), 0.03, 1.0));
    float2 pixel = float2(footprint / stretch, footprint * stretch);

    // Au loin, un rond n'est plus que deux tirets de côté : il s'efface entier, et l'eau devient un peu plus rugueuse, sans cesser d'être un miroir.
    float seen = saturate(1.4 - pixel.x / 0.06);
    float2 slope = 0.0;
    [branch]
    if (seen > 0.0)
    {
        float2 ahead = toPoint * rsqrt(max(flat2, 1e-4));
        slope = RainRingLayer(xz, time, 0.62, 1.9, 1.2, 0.6, float2(0.034, 0.066), 0x5BD1u, ahead, pixel) * 0.15
            + RainRingLayer(xz + 0.17, time, 0.31, 1.1, 0.55, 0.45, float2(0.026, 0.042), 0xA24Fu, ahead, pixel) * 0.12;
    }

    return float3(slope * seen, 0.25 * (1.0 - seen));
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
// sinon leur grille se voit dans une ligne droite. dx, dy : dérivées de xz à l'écran.
float2 RippleSlopeAniso(float2 xz, float2 dx, float2 dy)
{
    const float cells = 128.0;
    const float share = 0.55;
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
