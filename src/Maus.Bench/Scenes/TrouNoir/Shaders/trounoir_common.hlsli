// Benchmark MAUS, trou noir : constantes et ressources communes (TrouNoirConstants en C#, même ordre).
// Unités : rayon de Schwarzschild rs = 1 (M = 1/2) ; temps en secondes de la scène.
#ifndef TROUNOIR_COMMON_HLSLI
#define TROUNOIR_COMMON_HLSLI

#include "common.hlsli"

cbuffer TrouNoirConstants : register(b1)
{
    float4 DiskShape;   // x = bord intérieur, y = bord extérieur, z = H / r, w = GM du potentiel de Paczyński et Wiita
    float4 DiskLight;   // x = température au maximum (K), y = éclat, z = puissance du facteur Doppler, w = opacité
    float4 March;       // x = pas loin du disque (part du rayon), y = pas dans le disque (part de H), z = pas au plus, w = rayons par pixel
    float4 GridInfo;    // x = anneaux, y = secteurs, z = log du rayon minimal, w = 1 / étendue du log
    float4 SimInfo;     // x = âge de la grille (s), y = 1 si grille, z = rayon d'échappement, w = angle d'un pixel (rad)
    float4 SkyInfo;     // x = étoiles, y = nébuleuse, z = poussière, w = rotation lente du ciel
    float4 SpectrumInfo; // x = log de la température minimale, y = 1 / étendue du log, z = entrées
    float4 NoiseInfo;   // x = tours de texture autour du disque, y = texels par unité de log r (en tours), z = niveaux, w = texels
};

StructuredBuffer<uint2> DiskGrid : register(t0);
StructuredBuffer<float4> Spectrum : register(t1);
Texture2D<float4> DiskNoise : register(t2);

// Vitesse angulaire képlérienne du potentiel de Paczyński et Wiita (même formule que TrouNoirDisk.Omega).
float KeplerOmega(float r)
{
    return sqrt(DiskShape.w / r) / max(r - 1.0, 0.2);
}

float DiskHalfThickness(float r)
{
    return DiskShape.z * r * (1.0 + 0.3 * smoothstep(6.0, 16.0, r));
}

// Couleur de luminance 1 du corps noir à la température vue (rgb), et sa luminance relative à 6 500 K (w).
float4 BlackBody(float kelvin)
{
    float x = saturate((log(max(kelvin, 1.0)) - SpectrumInfo.x) * SpectrumInfo.y) * (SpectrumInfo.z - 1.0);
    uint i = min((uint)x, (uint)SpectrumInfo.z - 2u);
    float f = x - i;
    return lerp(Spectrum[i], Spectrum[i + 1u], f);
}

#endif
