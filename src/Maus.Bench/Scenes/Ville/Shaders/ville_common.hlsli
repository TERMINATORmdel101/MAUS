// Benchmark MAUS, ville sous la pluie : déclarations communes aux modules (voir PLAN.md).
#ifndef MAUS_VILLE_COMMON_HLSLI
#define MAUS_VILLE_COMMON_HLSLI
#include "common.hlsli"

// Constantes communes (VilleShared en C#, même ordre). Les champs Module appartiennent au module qui dessine.
cbuffer VilleShared : register(b1)
{
    float4 Weather;         // x = pluie (0-1), y = mouillé général (0-1), zw = vent dans le plan du sol (m/s)
    float4 StreetShape;     // x = demi-largeur de la chaussée, y = hauteur du trottoir, z = largeur du trottoir, w = façades (x)
    float4 CpuInfo;         // x = impacts publiés, y = temps du résultat du processeur, z = champs d'eau valables (0 ou 1)
    float4 WaterWindow;     // grille d'eau : x et y = coin (x, z du monde), z et w = 1 / largeur, 1 / longueur
    float4 RippleWindow;    // ondulations : x et y = centre (x, z du monde), z = demi-côté, w = 1 / côté
    float4 LightInfo;       // x = nombre de lumières du tampon t9
    float4 Module0;
    float4 Module1;
    float4 Module2;
    float4 Module3;
};

// Registres réservés : t8 profondeur de la scène (celle du miroir en passe 3 bis), t9 à t13 lumières, t14 et t15 champs d'eau
// (ville_water.hlsli, posés par la route à chaque passe). t0 à t7 restent libres pour chaque module.
Texture2D<float> SceneDepth : register(t8);

// G-buffer (passe 4) : lumière propre vers l'image HDR, mouvement, albédo et rugosité, normale, mouillé et métal.
struct GBufferOut
{
    float4 Emissive : SV_Target0;
    float2 Velocity : SV_Target1;
    float4 Albedo : SV_Target2;
    float4 Normal : SV_Target3;
};

// Normale en deux nombres (projection octaédrique).
float2 EncodeNormal(float3 n)
{
    n /= abs(n.x) + abs(n.y) + abs(n.z);
    float2 folded = (1.0 - abs(n.zx)) * float2(n.x >= 0.0 ? 1.0 : -1.0, n.z >= 0.0 ? 1.0 : -1.0);
    return n.y >= 0.0 ? n.xz : folded;
}

float3 DecodeNormal(float2 e)
{
    float3 n = float3(e.x, 1.0 - abs(e.x) - abs(e.y), e.y);
    if (n.y < 0.0)
    {
        float2 folded = (1.0 - abs(n.zx)) * float2(n.x >= 0.0 ? 1.0 : -1.0, n.z >= 0.0 ? 1.0 : -1.0);
        n.x = folded.x;
        n.z = folded.y;
    }
    return normalize(n);
}

GBufferOut PackSurface(float3 albedo, float roughness, float3 normal, float wet, float metallic, float3 emissive, float3 world)
{
    GBufferOut o;
    o.Emissive = float4(emissive, 1.0);
    o.Velocity = ScreenVelocity(world);
    o.Albedo = float4(sqrt(saturate(albedo)), roughness);
    o.Normal = float4(EncodeNormal(normal), wet, metallic);
    return o;
}

// Clignotement d'une enseigne, même formule que VilleSignLight en C# : à lire par tout ce qui montre sa lumière (panneau, éclairage,
// reflets). La plupart restent stables, quelques-unes faiblissent par instants. Ne dépend que du tirage et du temps.
float VilleSignFlicker(uint seed, float time)
{
    uint sign = HashU(seed ^ 0x51ED270Bu);
    if (sign % 100u >= 14u)
    {
        return 1.0;
    }

    uint dip = HashU(sign ^ ((uint)floor(time * 12.0) * 2654435761u));
    return dip % 100u >= 7u ? 1.0 : 0.2 + 0.6 * float((dip >> 8) & 255u) / 255.0;
}

struct Surface
{
    float3 Albedo;
    float Roughness;
    float3 Normal;
    float Wet;
    float Metallic;
};

Surface UnpackSurface(float4 albedo, float4 normal)
{
    Surface s;
    s.Albedo = albedo.rgb * albedo.rgb;
    s.Roughness = albedo.a;
    s.Normal = DecodeNormal(normal.xy);
    s.Wet = normal.z;
    s.Metallic = normal.w;
    return s;
}

#endif
