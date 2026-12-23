// Benchmark MAUS, la Terre vue de l'orbite : constantes et ressources communes (TerreConstants en C#, même ordre).
// Unités : kilomètres, centre de la Terre à l'origine, pôle nord en +y, longitude 0 en +x, est vers -z ; temps en secondes.
#ifndef TERRE_COMMON_HLSLI
#define TERRE_COMMON_HLSLI

#include "common.hlsli"

cbuffer TerreConstants : register(b1)
{
    float4 Planet;   // x = rayon du sol, y = haut de l'atmosphère, z = base des nuages (altitude), w = sommet le plus haut
    float4 March;    // x = pas dans l'air, y = pas de nuages au plus, z = rayons par pixel, w = extinction des nuages (par km)
    float4 Rayleigh; // xyz = diffusion au sol (par km), w = hauteur d'échelle
    float4 Mie;      // x = diffusion, y = extinction (par km), z = hauteur d'échelle, w = g
    float4 Ozone;    // xyz = absorption au maximum (par km), w = éclairement du soleil
    float4 Weather;  // x = 1 si carte du vent, y = éclairs, z = angle d'un pixel (rad), w = temps
    float4 Glow;     // x = lumières des villes, y = lueur de l'air, z = étoiles, w = éclairs
    float4 Grid;     // x, y = cases de la carte du vent, z = altitude d'un relief plein (km), w = seuil de la mer
    float4 Moon;     // xyz = direction de la lune (vers elle), w = éclairement de la lune (0 : pas de lune)
    float4 Wind;     // x = de combien prolonger la dernière carte du vent, en écarts entre les deux dernières
};

Texture2D<float4> Surface : register(t0);
Texture2D<float> Relief : register(t1);
Texture2D<float> Lights : register(t2);
Texture2D<float> Clouds : register(t3);
Texture2D<float4> Detail : register(t4);
Texture2D<float4> TransmittanceLut : register(t5);
Texture2D<float2> Flow : register(t6);
StructuredBuffer<uint3> FlowCells : register(t7);
StructuredBuffer<float4> Flashes : register(t8);
StructuredBuffer<uint3> FlowBefore : register(t9);
Texture2D<float2> Storms : register(t10);

static const float SunAngularRadius = 0.00465;
static const float Circumference = 40030.17;

// Teinte du clair de lune : gris-bleu, pour qu'il se distingue des lumières orangées des villes.
static const float3 MoonTint = float3(0.66, 0.8, 1.0);

// Entrée et sortie d'une sphère centrée à l'origine ; (-1, -1) si le rayon la manque.
float2 RaySphere(float3 ro, float3 rd, float radius)
{
    float b = dot(ro, rd);
    float c = dot(ro, ro) - radius * radius;
    float d = b * b - c;
    if (d < 0.0)
    {
        return float2(-1.0, -1.0);
    }

    float s = sqrt(d);
    return float2(-b - s, -b + s);
}

// Coordonnées de texture équirectangulaires (longitude -180° à gauche, nord en haut) d'un point du monde.
float2 LatLonUV(float3 p)
{
    float3 n = normalize(p);
    return float2(atan2(-n.z, n.x) / TAU + 0.5, 0.5 - asin(clamp(n.y, -1.0, 1.0)) / PI);
}

// Transmittance de r vers l'espace, direction de cosinus zénithal mu (rayon qui ne touche pas le sol). Même paramétrage que
// TerreAtmosphere.LutCoordinates (Bruneton 2017).
float3 AirTransmittance(float r, float mu)
{
    float rg = Planet.x;
    float rt = Planet.y;
    r = clamp(r, rg, rt);
    float h = sqrt(rt * rt - rg * rg);
    float rho = sqrt(max(r * r - rg * rg, 0.0));
    float d = max(0.0, -r * mu + sqrt(max(r * r * (mu * mu - 1.0) + rt * rt, 0.0)));
    float dMin = rt - r;
    float dMax = rho + h;
    float2 x = float2((d - dMin) / max(dMax - dMin, 1e-3), rho / h);
    float2 uv = (x * float2(255.0, 63.0) + 0.5) / float2(256.0, 64.0);
    return TransmittanceLut.SampleLevel(LinearClamp, uv, 0).rgb;
}

// Lumière du soleil qui arrive en p : transmittance de l'air, nulle dans l'ombre de la Terre, avec la part du disque solaire
// encore au-dessus de l'horizon (pénombre du terminateur).
float3 SunTransmittance(float3 p, float3 sun)
{
    float r = length(p);
    float mu = dot(p, sun) / r;
    float sinH = Planet.x / max(r, Planet.x);
    float muH = -sqrt(max(1.0 - sinH * sinH, 0.0));
    float visible = smoothstep(-SunAngularRadius, SunAngularRadius, (mu - muH) / max(sinH, 0.05));
    return visible > 0.0 ? AirTransmittance(r, max(mu, muH + 1e-4)) * visible : 0.0;
}

float RayleighPhase(float c)
{
    return 3.0 / (16.0 * PI) * (1.0 + c * c);
}

// Phase de Cornette et Shanks (aérosols, nuages).
float MiePhase(float c, float g)
{
    float g2 = g * g;
    return 3.0 / (8.0 * PI) * (1.0 - g2) * (1.0 + c * c) / ((2.0 + g2) * pow(max(1.0 + g2 - 2.0 * g * c, 1e-4), 1.5));
}

float HgPhase(float c, float g)
{
    float g2 = g * g;
    return (1.0 - g2) / (4.0 * PI * pow(max(1.0 + g2 - 2.0 * g * c, 1e-4), 1.5));
}

#endif
