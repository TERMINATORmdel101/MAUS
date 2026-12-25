// Benchmark MAUS, ville : la lumière que renvoie une goutte d'eau vers l'objectif (module VilleRain). Lue en passe 8, quand la route a
// posé les lumières de la rue (t9 à t11). Réutilisable pour toute eau en l'air vue de près : gouttes, filets, rideaux, éclaboussures.
#ifndef MAUS_VILLE_RAIN_LIGHT_HLSLI
#define MAUS_VILLE_RAIN_LIGHT_HLSLI
#include "ville_rain_common.hlsli"
#include "ville_lights.hlsli"

// Lumières de la ruelle (VilleAlley.Lights), hors du tampon des lumières de la rue : position (xyz), portée (w) ; couleur × intensité
// (rgb), sorte (w) : 1 si la lumière est enfermée dans la ruelle, plus 2 pour une applique, dont le capot cache le haut.
struct RainAlleyLight
{
    float4 PositionRadius;
    float4 ColorInside;
};

StructuredBuffer<RainAlleyLight> AlleyLights : register(t5);

// Part d'une lumière de la ruelle qui atteint un point : une lumière enfermée n'éclaire que la ruelle (même règle que LightAt de
// ville_alley.hlsl, élargie d'un demi-mètre).
float RainAlleyGate(float4 colorInside, float3 world)
{
    if (fmod(colorInside.w, 2.0) < 0.5)
    {
        return 1.0;
    }

    bool inside = world.x > LightFacadeX - 0.5 && world.z > LightAlley.x - 0.5 && world.z < LightAlley.y + 0.5;
    return inside ? 1.0 : 0.0;
}

// Lumière renvoyée vers la caméra par de l'eau en l'air au point donné, avec la forme de chaque source (cône des lampadaires, face des
// enseignes, vitrines qui ne passent que par le verre), son clignotement, et l'angle sous lequel on la voit. alleyCount : nombre de
// lumières de la ruelle. Sans unité : à multiplier par la part de l'image que couvre l'eau.
float3 RainLight(float3 world, uint alleyCount)
{
    float3 toCamera = normalize(CameraPos - world);
    float3 sum = 0.0;
    uint2 cell = LightCellAt(world);
    [loop]
    for (uint i = 0; i < cell.y; i++)
    {
        VilleLight light = Lights[CellLights[cell.x + i]];
        float3 l;
        float3 reach = LightReach(light, world, l);
        if (dot(reach, reach) > 1e-12)
        {
            float cosine = dot(-l, toCamera);
            // Une face lumineuse (caisson, distributeur) éclaire la pluie devant elle, mais sa force dans le tampon des lumières
            // (luminance 7 à 8 fois sa surface) dépasse ce qu'elle montre (1 à 2,4 pour un caisson) : ramenée à 0,4 pour la pluie, sinon toute
            // façade qui porte un caisson se zèbre de traits gris.
            float share = light.Kind.x > 0.5 && light.Kind.x < 1.5 ? 0.4 : 1.0;
            sum += reach * share * RainPhase(cosine);
        }
    }

    [loop]
    for (uint k = 0; k < alleyCount; k++)
    {
        RainAlleyLight light = AlleyLights[k];
        float3 toLight = light.PositionRadius.xyz - world;
        float d2 = max(dot(toLight, toLight), 1e-4);
        float radius = light.PositionRadius.w;
        if (d2 < radius * radius)
        {
            float ratio = d2 / (radius * radius);
            float window = saturate(1.0 - ratio * ratio);
            float3 l = toLight * rsqrt(d2);
            float hood = light.ColorInside.w > 1.5 ? lerp(0.05, 1.0, smoothstep(-0.2, 0.4, l.y)) : 1.0;
            sum += light.ColorInside.rgb * (window * window / (d2 + 0.04) * hood * RainAlleyGate(light.ColorInside, world) * RainPhase(dot(-l, toCamera)));
        }
    }

    return sum;
}

#endif
