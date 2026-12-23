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

// Part des ondulations que le processeur fait vivre à cette hauteur d'eau : même courbe que l'amortissement de VilleCpuRipples
// (DampLine), nappe mince en dessous, flaque au-dessus. Ailleurs dans une flaque vue, les anneaux procéduraux prennent le relais.
static const float RippleLiveStart = 0.0002;
static const float RippleLiveRange = 0.0004;

float RippleLive(float depth)
{
    float t = saturate((depth - RippleLiveStart) / RippleLiveRange);
    return t * t * (3.0 - 2.0 * t);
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

// Une couche d'anneaux de pluie : un impact par case et par cycle, à une place nouvelle à chaque cycle. Rend la pente (xy) et
// l'agitation que le pixel ne peut plus montrer (z, de 0 à 1), à changer en rugosité. cell : côté d'une case (m) ; footprint : taille
// du pixel au sol (m), moyenne géométrique de son petit et de son grand côté (MatWaterNormal) : plus fin que lui, un anneau ne se dessine plus.
float3 RainRingLayer(float2 xz, float time, float cell, float salt, float footprint)
{
    float2 q = xz / cell;
    float2 id = floor(q);
    float2 f = frac(q) - 0.5;
    float3 h = Hash33(float3(id, salt));
    float t = time * (0.9 + 0.7 * h.z) + h.x * 7.0;
    float phase = frac(t);
    float3 place = Hash33(float3(id.x + floor(t) * 131.0, id.y, salt + 3.0));
    float2 d = f - (place.xy - 0.5) * 0.36;
    float r = length(d);

    // Un train de deux crêtes qui s'élargit et s'amortit, la seconde plus faible, derrière la première ; profil en dérivée de bosse.
    float width = 0.05 + 0.05 * phase;
    float front = phase * 0.34;
    float x = (r - front) / width;
    float x2 = (r - front * 0.62) / (width * 0.8);
    float amplitude = (1.0 - phase) * (1.0 - phase) * step(0.25, place.z) * lerp(0.6, 1.0, place.z);
    float seen = saturate(1.4 - footprint / (width * cell));
    // Pente au plus d'environ 0,3 sur la crête : une ride de pluie, pas une vague.
    float slope = (-2.0 * x * exp(-x * x) - 0.9 * x2 * exp(-x2 * x2)) * amplitude * 0.34;
    return float3(d / max(r, 1e-4) * slope * seen, amplitude * (1.0 - seen));
}

// Anneaux procéduraux : trois tailles de gouttes, des grosses espacées aux fines serrées. footprint : voir RainRingLayer.
float3 RainRingSlope(float2 xz, float time, float footprint)
{
    float3 a = RainRingLayer(xz, time, 0.29, 1.0, footprint);
    float3 b = RainRingLayer(xz + 0.11, time * 1.13, 0.19, 2.0, footprint);
    float3 c = RainRingLayer(xz + 0.37, time * 1.31, 0.13, 3.0, footprint);
    return float3(a.xy + b.xy + c.xy * 0.7, saturate(a.z + b.z + c.z * 0.7));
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

// Les mêmes pentes, lues avec le filtrage anisotrope d'après les dérivées de xz à l'écran (dx, dy, prises hors de toute branche) : en
// rasant, un anneau reste lisible en travers du regard, là où RippleSlope, qui suit la taille du pixel dans le sens du regard, l'efface.
float2 RippleSlopeAniso(float2 xz, float2 dx, float2 dy)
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

    return RippleField.SampleGrad(AnisoWrap, xz * RippleWindow.w, dx * RippleWindow.w, dy * RippleWindow.w) * fade;
}

#endif
