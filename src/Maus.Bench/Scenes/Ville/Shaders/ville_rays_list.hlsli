// Benchmark MAUS, ville : la liste des points touchés que l'image ne montre pas (module VilleRayReflections), rangés par sorte de matière.
// Voisins à l'écran, les rayons touchent chacun autre chose, et la carte, qui calcule par paquets de 32 ou 64, attendrait partout le
// plus lent ; rangés, un paquet entier fait la même brique ou la même vitre (S. Laine, T. Karras et T. Aila, 2013).
#ifndef MAUS_VILLE_RAYS_LIST_HLSLI
#define MAUS_VILLE_RAYS_LIST_HLSLI
#include "ville_rays.hlsli"
#include "ville_rays_surface.hlsli"

// Sortes de matière : mêmes numéros que VilleRaySort en C#.
#define SORT_GROUND 0u
#define SORT_BUILDING_FIRST 1u
#define SORT_BUILDING_LAST 7u
#define SORT_PROP 8u
#define SORT_SIGN 9u
#define SORT_DEBRIS 10u
#define SORT_COUNT 11u

// Tampon des comptes : combien de points de chaque sorte, où commence chaque sorte dans la liste (et la fin de la dernière), et la
// prochaine place libre pendant le rangement.
#define COUNT_START 16u
#define COUNT_NEXT 32u

// Place d'un point du sol : 14 bits en travers de la rue (4 mm), 18 bits en long (2,5 mm).
static const float2 GroundOrigin = float2(-32.0, -100.0);
static const float2 GroundSpan = float2(64.0, 650.0);
static const float2 GroundSteps = float2(16383.0, 262143.0);

uint PackUnit(float3 v)
{
    float2 o = saturate(EncodeNormal(v) * 0.5 + 0.5) * 65534.0 + 0.5;
    return (uint)o.x | ((uint)o.y << 16);
}

float3 UnpackUnit(uint packed)
{
    return DecodeNormal(float2(packed & 0xFFFFu, packed >> 16) * (2.0 / 65534.0) - 1.0);
}

// Une ligne de la liste, seize octets : ce qui est touché, la largeur et la longueur du rayon (3 % près) ; la place dans le triangle ou sur
// le sol ; la direction ; le rayon à qui rendre la lumière.
uint4 PackLine(float4 hit, float4 path, uint target)
{
    uint what = HitWhat(hit.w);
    uint length8 = (uint)(saturate(log2(path.w * 8.0 + 1.0) / 13.0) * 255.0 + 0.5);
    uint4 row;
    row.x = ((uint)abs(hit.w) & 0xFFFFFFu) | (length8 << 24);
    row.z = PackUnit(path.xyz);
    row.w = target;
    if (what == 1u)
    {
        float2 at = saturate((hit.xz - GroundOrigin) / GroundSpan) * GroundSteps + 0.5;
        row.y = (uint)at.x | ((uint)at.y << 14);
        return row;
    }

    // Poids du deuxième et du troisième sommet, d'après le point touché.
    uint i = RayData[0].y + (what - 2u) * 3u;
    float3 e1 = asfloat(RayData[i + 1u].xyz);
    float3 e2 = asfloat(RayData[i + 2u].xyz);
    float3 q = hit.xyz - asfloat(RayData[i].xyz);
    float d11 = dot(e1, e1);
    float d12 = dot(e1, e2);
    float d22 = dot(e2, e2);
    float q1 = dot(q, e1);
    float q2 = dot(q, e2);
    float scale = 1.0 / max(d11 * d22 - d12 * d12, 1e-20);
    float2 weight = saturate(float2(d22 * q1 - d12 * q2, d11 * q2 - d12 * q1) * scale) * 65535.0 + 0.5;
    row.y = (uint)weight.x | ((uint)weight.y << 16);
    return row;
}

uint LineWhat(uint4 row)
{
    return (row.x & 0xFFFFFFu) >> 4;
}

float LineWidth(uint4 row)
{
    return RayWidthLeast * exp2((float)(row.x & 15u));
}

float LineLength(uint4 row)
{
    return (exp2((row.x >> 24) * (13.0 / 255.0)) - 1.0) * 0.125;
}

// Lumière d'un rayon, 32 bits : trois fractions de neuf bits et leur exposant commun.
uint PackLight(float3 light)
{
    light = clamp(light, 0.0, 65000.0);
    float top = max(max(light.r, light.g), max(light.b, 1.6e-5));
    float exponent = floor(log2(top)) + 1.0;
    float scale = exp2(9.0 - exponent);
    uint3 parts = (uint3)min(light * scale + 0.5, 511.0);
    return parts.r | (parts.g << 9) | (parts.b << 18) | ((uint)(exponent + 15.0) << 27);
}

float3 UnpackLight(uint packed)
{
    float3 parts = float3(packed & 511u, (packed >> 9) & 511u, (packed >> 18) & 511u);
    return parts * exp2((float)(packed >> 27) - 24.0);
}

#endif
