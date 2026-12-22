// Benchmark MAUS, gouttes : ressources et formules communes ; les constantes sont dans gouttes_constants.hlsli.
// Unités : centimètres et secondes physiques (le ralenti est appliqué par le C#) ; l'eau au repos est le plan y = 0.
// Écrit pour MAUS ; formules citées là où elles servent (Snell-Descartes, Fresnel exact non polarisé, Beer-Lambert).
#ifndef GOUTTES_COMMON_HLSLI
#define GOUTTES_COMMON_HLSLI

#include "gouttes_constants.hlsli"

// Grille d'eau dépliée par la passe préalable : A = (hauteur, pente x, pente z), B = (dérivées secondes xx, zz, xz).
Texture2D<float4> WaterA : register(t0);
Texture2D<float4> WaterB : register(t1);
// Impacts : deux float4 par impact. 0 = (x, y, z du point d'impact, instant physique), 1 = (rayon de la goutte, sorte, tirage, vitesse de chute).
StructuredBuffer<float4> Impacts : register(t2);
// Gouttes de la vitre : deux float4 par goutte. 0 = (u, v, rayon de contact, angle de contact), 1 = (glisse, direction, tirage, vitesse).
StructuredBuffer<float4> Drops : register(t3);
// Cases de la vitre : places par case, numéro de goutte + 1 (0 = vide).
StructuredBuffer<uint> DropCells : register(t4);
// Brume balayée par les gouttes qui glissent (bas) et film de leur sillon (haut) : deux demi-flottants par mot.
StructuredBuffer<uint> WipeMask : register(t5);

static const float WaterIor = 1.33;
static const float GlassIor = 1.5;
static const float Gravity = 981.0;   // cm/s²
static const float NoHit = 1e9;

// Fresnel exact pour un dioptre sans polarisation (moyenne des deux polarisations). cosI > 0, eta = n1 / n2.
float FresnelDielectric(float cosI, float eta)
{
    float sin2T = eta * eta * (1.0 - cosI * cosI);
    if (sin2T >= 1.0)
    {
        return 1.0;
    }

    float cosT = sqrt(1.0 - sin2T);
    float rs = (eta * cosI - cosT) / (eta * cosI + cosT);
    float rp = (cosI - eta * cosT) / (cosI + eta * cosT);
    return 0.5 * (rs * rs + rp * rp);
}

// Réfraction de Snell-Descartes ; n tourné vers le rayon incident. Rend 0 en réflexion totale.
float3 RefractRay(float3 d, float3 n, float eta)
{
    float cosI = -dot(d, n);
    float k = 1.0 - eta * eta * (1.0 - cosI * cosI);
    return k < 0.0 ? 0.0 : eta * d + (eta * cosI - sqrt(k)) * n;
}

// Sphère : distances d'entrée et de sortie (x > y si manquée).
float2 SphereHit(float3 o, float3 d, float3 c, float r)
{
    float3 oc = o - c;
    float b = dot(oc, d);
    float q = dot(oc, oc) - r * r;
    float h = b * b - q;
    if (h < 0.0)
    {
        return float2(NoHit, -NoHit);
    }

    h = sqrt(h);
    return float2(-b - h, -b + h);
}

// Boîte alignée : distances d'entrée et de sortie.
float2 BoxHit(float3 o, float3 invD, float3 lo, float3 hi)
{
    float3 a = (lo - o) * invD;
    float3 b = (hi - o) * invD;
    float3 n = min(a, b);
    float3 f = max(a, b);
    return float2(max(max(n.x, n.y), n.z), min(min(f.x, f.y), f.z));
}

float2 Hash21(float2 p)
{
    uint h = HashU(asuint(int(floor(p.x))) * 1597334677u ^ HashU(asuint(int(floor(p.y))) * 3812015801u));
    return float2(h, HashU(h ^ 0x68E31DA4u)) * (1.0 / 4294967296.0);
}

float HashSeed(float seed, uint k)
{
    return HashU(asuint(seed) ^ (k * 0x9E3779B9u)) * (1.0 / 4294967296.0);
}

// Bruit cellulaire 2D (principe de Worley 1996) : distances au premier et au deuxième point (xy), tirage de la cellule (z).
float3 Cellular2(float2 p)
{
    float2 cell = floor(p);
    float2 f = p - cell;
    float d1 = 8.0, d2 = 8.0, id = 0.0;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            float2 o = float2(x, y);
            float2 h = Hash21(cell + o);
            float2 r = o + h - f;
            float dd = dot(r, r);
            if (dd < d1)
            {
                d2 = d1;
                d1 = dd;
                id = h.x;
            }
            else if (dd < d2)
            {
                d2 = dd;
            }
        }
    }

    return float3(sqrt(d1), sqrt(d2), id);
}

// Vecteur du point le plus proche vers p (longueur au plus 1 environ).
float2 Cellular2Offset(float2 p)
{
    float2 cell = floor(p);
    float2 f = p - cell;
    float best = 8.0;
    float2 offset = 0.0;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            float2 o = float2(x, y);
            float2 r = o + Hash21(cell + o) - f;
            float dd = dot(r, r);
            if (dd < best)
            {
                best = dd;
                offset = -r;
            }
        }
    }

    return offset;
}

#endif
