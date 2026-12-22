// Benchmark MAUS, ville : ce qui pose les objets au sol, partagé par l'éclairage de la rue et celui de la ruelle. Assombrissement des
// contacts d'après la profondeur, et ombre d'une boîte connue (benne, caisse) par une lumière ponctuelle. Réutilisable par toute scène qui
// éclaire un G-buffer en plein écran.
#ifndef MAUS_VILLE_CONTACT_HLSLI
#define MAUS_VILLE_CONTACT_HLSLI
#include "ville_common.hlsli"

// Bruit de pixel stable dans l'image et changeant d'une image à l'autre (Jimenez 2014) : l'anticrénelage fond les lectures tournées.
float PixelNoise(float2 pixel)
{
    pixel += FrameIndex * float2(47.0, 17.0) * 0.695;
    return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}

// Assombrissement des contacts : là où la surface voisine se referme sur le point (coin d'un mur et du trottoir, pied d'un mât, dessous
// d'une bordure, pied d'une benne). Huit lectures de la profondeur dans un disque de radius mètres du monde, dont la taille à l'écran
// suit la distance.
float ContactOcclusion(float2 pixel, float3 world, float3 n, float distance, float radius)
{
    int count = Light ? 4 : 8;
    float pixels = radius * Proj._22 * 0.5 * Resolution.y / max(distance, 0.1);
    if (pixels < 1.5)
    {
        return 1.0;
    }

    pixels = min(pixels, 120.0);
    float turn = PixelNoise(pixel) * TAU;
    float occlusion = 0.0;
    [loop]
    for (int i = 0; i < count; i++)
    {
        float a = turn + i * 2.39996;
        float r = sqrt((i + 0.5) / count) * pixels;
        float2 at = clamp(pixel + float2(cos(a), sin(a)) * r, 0.0, Resolution - 1.0);
        float depth = SceneDepth.Load(int3(at, 0));
        if (depth >= 1.0)
        {
            continue;
        }

        float3 other = WorldFromDepth((at + 0.5) * InvResolution, depth) - world;
        float d2 = dot(other, other);
        float rise = dot(other, n) - 0.01 - 0.0006 * distance;
        occlusion += saturate(rise / sqrt(d2 + 1e-4)) * saturate(1.0 - d2 / (radius * radius * 4.0));
    }

    return saturate(1.0 - 1.25 * occlusion / count);
}

// Ombre d'une boîte alignée sur les axes (centre, demi-tailles) pour le trajet d'un point vers une lumière (direction l, distance
// reach) : 0 dans l'ombre, 1 éclairé. Le bord s'adoucit là où le rayon ne fait qu'effleurer un coin, comme la pénombre d'une petite lampe.
float BoxShadow(float3 world, float3 l, float reach, float3 centre, float3 halfSize)
{
    float3 inverse = 1.0 / (abs(l) > 1e-5 ? l : 1e-5);
    float3 a = (centre - halfSize - world) * inverse;
    float3 b = (centre + halfSize - world) * inverse;
    float3 low = min(a, b);
    float3 high = max(a, b);
    float enter = max(max(low.x, low.y), max(low.z, 0.002));
    float leave = min(min(high.x, high.y), min(high.z, reach));
    return 1.0 - saturate((leave - enter) / 0.06);
}

#endif
