// Benchmark MAUS, ville : ce que partagent les shaders de la pluie (module VilleRain).
#ifndef MAUS_VILLE_RAIN_COMMON_HLSLI
#define MAUS_VILLE_RAIN_COMMON_HLSLI
#include "ville_common.hlsli"

// Lumière dans l'air : grille calculée au chargement (VilleRainAssets), rangée en tranches dans une texture 2D : une tranche par
// hauteur, z en largeur, x en hauteur, un texel vide entre deux tranches. Mêmes valeurs qu'en C#. Côté x positif, elle couvre la
// ruelle et ses lumières (VilleAlley.Lights), jusqu'à AirXMax.
static const float AirXMin = -12.0;
static const float AirXStep = 0.75;
static const float AirXCount = 59.0;
static const float AirXMax = AirXMin + (AirXCount - 1.0) * AirXStep;
static const float AirYStep = 1.0;
static const float AirYCount = 25.0;
static const float AirZMin = -70.0;
static const float AirZStep = 1.0;
static const float AirZCount = 601.0;
static const float AirAtlasHeight = 1500.0;  // (AirXCount + 1) * AirYCount

float RainRandom(uint id, uint salt)
{
    return HashU(id * 2654435761u ^ salt * 40503u) * (1.0 / 4294967296.0);
}

// Part d'eau libre d'une surface, d'après son canal mouillé, plein dans une flaque seulement (MatFlood). La rugosité ne le dirait pas seule :
// les rides de la pluie la font monter jusqu'à 0,28.
float OpenWater(float wet, float roughness)
{
    return smoothstep(0.95, 1.0, wet) * (1.0 - smoothstep(0.28, 0.34, roughness));
}

// La même, dormante seulement : un trou, une dalle affaissée. L'eau qui court dans un caniveau est plus rugueuse (MatAsphaltPainted), celle d'un
// trou n'y arrive qu'à 40 m.
static const float StillWaterFrom = 0.078;
static const float StillWaterTo = 0.09;

float StillWater(float wet, float roughness)
{
    return OpenWater(wet, roughness) * (1.0 - smoothstep(StillWaterFrom, StillWaterTo, roughness));
}

float2 AirUV(float3 world, float slice)
{
    float x = clamp((world.x - AirXMin) / AirXStep, 0.0, AirXCount - 1.0);
    float z = clamp((world.z - AirZMin) / AirZStep, 0.0, AirZCount - 1.0);
    return float2((z + 0.5) / AirZCount, (slice * (AirXCount + 1.0) + x + 0.5) / AirAtlasHeight);
}

// Part de la grille en un point : 1 dedans, 0 au-delà de ses bords en x, où la dernière colonne ne se prolonge pas.
float AirInside(float x)
{
    float edge = x < 0.0 ? -AirXMin : AirXMax;
    return 1.0 - smoothstep(edge - 2.0, edge + 1.0, abs(x));
}

// Deux lectures : le filtrage de la carte fait x et z, la hauteur se mélange ici. Au-delà de la grille, la lumière s'éteint en
// trois mètres.
float3 ReadAirLight(Texture2D<float4> atlas, float3 world)
{
    float y = clamp(world.y / AirYStep, 0.0, AirYCount - 1.001);
    float slice = floor(y);
    float3 low = atlas.SampleLevel(LinearClamp, AirUV(world, slice), 0.0).rgb;
    float3 high = atlas.SampleLevel(LinearClamp, AirUV(world, slice + 1.0), 0.0).rgb;
    return lerp(low, high, y - slice) * AirInside(world.x);
}

// Carte des abris (VilleRainAssets.CreateShelter) : hauteur du dessous de la plus haute pièce en saillie au-dessus d'un point, zéro à
// découvert. Mêmes valeurs qu'en C#.
static const float ShelterXMin = -8.5;
static const float ShelterZMin = -62.0;
static const float ShelterStep = 0.25;
static const float2 ShelterSize = float2(68.0, 2336.0);

// Hauteur sous laquelle un point est à l'abri de la pluie qui tombe à la verticale.
float ShelterHeight(Texture2D<float> shelter, float2 xz)
{
    float2 cell = float2(xz.x - ShelterXMin, xz.y - ShelterZMin) / ShelterStep;
    if (any(cell < 0.0) || any(cell >= ShelterSize))
    {
        return 0.0;
    }

    return shelter.Load(int3(int2(cell), 0));
}

// Direction du regard dans le plan du sol : les gouttes, les impacts et les voiles se placent devant la caméra, dans la rue comme
// dans la ruelle.
float2 ViewAhead()
{
    float3 forward = ViewRayDirection(float2(0.5, 0.5));
    float flat = length(forward.xz);
    return flat > 0.001 ? forward.xz / flat : float2(0.0, 1.0);
}

// Hauteur du sol sous un point : trottoir entre la chaussée et les façades, chaussée et ruelle à zéro.
float GroundHeight(float x)
{
    return abs(x) > StreetShape.x && abs(x) < StreetShape.w ? StreetShape.y : 0.0;
}

// Luminance qu'une goutte d'eau renvoie vers l'objectif, par unité d'éclairement reçu d'une source (optique géométrique d'une sphère
// d'eau, n = 1,33, section efficace comprise). Une goutte est une lentille : elle transmet 90 % de la lumière qui la traverse dans un
// large cône de 82 degrés autour du sens où va la lumière (deux réfractions), et n'en réfléchit que 2 à 4 % ailleurs. Lobe plat, sans
// pointe : vu sous 60 degrés, une goutte garde les deux tiers de ce qu'elle montre à contre-jour exact. C'est la règle des plateaux :
// la pluie ne se voit qu'à contre-jour, et une goutte devant un mur sombre ne se voit pas. L'ancienne loi (Henyey-Greenstein, g = 0,75)
// allumait ×75 toute goutte alignée sur une source et ×5 à 40 degrés : des barres grises sur toute façade portant une lampe.
// cosine : cosinus entre le sens où va la lumière et celui du regard vers la caméra (1 = source juste derrière la goutte, -1 = derrière
// la caméra).
float RainPhase(float cosine)
{
    // Transmission : 0,9 de la lumière sur 5,4 stéradians, soit 0,17 par stéradian en moyenne, un peu plus vers l'avant, fermée à 84 degrés.
    float lobe = smoothstep(0.10, 0.36, cosine) * (0.12 + 0.08 * cosine * cosine);
    // Réflexion sur la goutte et lumière détournée par ses bords : 2 à 4 %, un peu plus de côté et vers l'arrière (incidence rasante).
    // C'est ce fond qui montre les gouttes vues de côté sous un lampadaire : relevé d'un tiers pour l'image, la pluie des cônes.
    float mirror = 0.012 + 0.008 * (1.0 - cosine);
    // Fois deux : la section efficace d'une goutte vaut deux fois son disque (lumière transmise et lumière détournée).
    return 2.0 * (lobe + mirror);
}

// Même loi pour une source étendue (face d'une enseigne, d'un distributeur) : son lobe de 82 degrés voit toute la face, le résultat est
// la même moyenne. Gardée à part pour les lectures du code.
float RainPhaseWide(float cosine)
{
    return RainPhase(cosine);
}

// Même loi ramenée à l'échelle qu'avaient les voiles et la brume d'éclaboussures, réglés sur l'ancienne fonction : 0,65 de côté, 2,5 au
// plus à contre-jour.
float RainPhaseVeil(float cosine)
{
    return lerp(0.65, 2.5, saturate(RainPhase(cosine) / 0.42));
}

static const float2 RainQuad[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };

// Pixels par mètre à la distance donnée, sur l'axe de la caméra.
float PixelsPerMeter(float distance)
{
    return Proj._22 * 0.5 * Resolution.y / max(distance, 0.01);
}

#endif
