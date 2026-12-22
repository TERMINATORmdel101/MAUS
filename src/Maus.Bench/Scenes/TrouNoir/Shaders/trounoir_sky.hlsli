// Benchmark MAUS, trou noir : le fond, lu dans la direction où le rayon s'échappe (donc déformé par la lentille). Étoiles à trois
// échelles, couleur du corps noir, éclat en loi de puissance, plus nombreuses dans la bande d'une galaxie inventée et autour de son
// bulbe ; nébuleuse d'émission en volutes et filaments fins, bandes de poussière, poussière d'étoiles non résolues en grain non uniforme.
// Filtré par l'empreinte du pixel sur le ciel (jacobien lu entre pixels voisins) : une étoile reste un point de la taille d'un pixel,
// plus brillante là où la lentille grossit, et se fond en lueur moyenne là où elle rapetisse ; rien ne scintille. Écrit pour MAUS.
#ifndef TROUNOIR_SKY_HLSLI
#define TROUNOIR_SKY_HLSLI

#include "trounoir_common.hlsli"

// Repère de la galaxie du fond : sa bande coupe le plan du disque en biais ; son bulbe est vers +x.
static const float3x3 GalaxyFrame = float3x3(
    0.8660, 0.4330, -0.2500,
    -0.5000, 0.7500, -0.4330,
    0.0000, 0.5000, 0.8660);

// Étoile sans lentille : écart type de 0,65 pixel à l'écran ; aire de référence 2π × 0,75² (éclat du socle à grossissement 1).
static const float StarSigma = 0.65;
static const float StarArea = 3.5343;

// Couches d'étoiles : cases par face, chance d'une étoile par case (avant la densité de la bande), éclat, numéro (sel du hasard).
static const float4 StarLayers[3] =
{
    float4(384.0, 0.5, 0.9, 1.0),
    float4(160.0, 0.6, 6.0, 2.0),
    float4(56.0, 0.5, 40.0, 3.0),
};

// Empreinte d'un pixel sur le ciel : jacobien (radians de ciel par pixel d'écran) dans le repère tangent (t1, t2) de la direction.
struct SkyFootprint
{
    float3 t1;
    float3 t2;
    float2 jx;
    float2 jy;
    float size;
};

SkyFootprint MakeFootprint(float3 d, float3 dx, float3 dy, bool known)
{
    SkyFootprint f;
    f.t1 = normalize(cross(abs(d.y) < 0.99 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0), d));
    f.t2 = cross(d, f.t1);
    // Inconnue (voisin capturé par le trou, ou rayon d'un second passage) : très réduite, donc lueur moyenne.
    float3 ux = known ? dx : f.t1 * 0.05;
    float3 uy = known ? dy : f.t2 * 0.05;
    f.jx = float2(dot(ux, f.t1), dot(ux, f.t2));
    f.jy = float2(dot(uy, f.t1), dot(uy, f.t2));
    f.size = max(max(length(f.jx), length(f.jy)), SimInfo.w * 0.5);
    return f;
}

float3 FaceDirection(uint face, float2 uv)
{
    float s = (face & 1u) == 0u ? 1.0 : -1.0;
    return face < 2u ? float3(s, uv.x, uv.y) : face < 4u ? float3(uv.x, s, uv.y) : float3(uv.x, uv.y, s);
}

// Une couche d'étoiles sur les faces d'un cube : au plus une par case, placée au hasard loin des bords.
float3 StarLayer(float3 d, SkyFootprint f, float cells, float chance, float bright, uint salt)
{
    float3 a = abs(d);
    float2 uv;
    uint face;
    if (a.x >= a.y && a.x >= a.z)
    {
        face = d.x > 0.0 ? 0u : 1u;
        uv = d.yz / a.x;
    }
    else if (a.y >= a.z)
    {
        face = d.y > 0.0 ? 2u : 3u;
        uv = d.xz / a.y;
    }
    else
    {
        face = d.z > 0.0 ? 4u : 5u;
        uv = d.xy / a.z;
    }

    // Angle solide d'une case (la projection sur le cube rapetisse vers les coins) et sa taille rapportée à l'empreinte du pixel.
    float stretch = 1.0 + dot(uv, uv);
    float cellSolid = (4.0 / (cells * cells)) / (stretch * sqrt(stretch));
    float toAverage = smoothstep(0.15, 0.5, f.size * rsqrt(cellSolid));

    // Lueur moyenne de la couche (couleur d'un corps noir vers 5 200 K) : la lentille garde la brillance de surface, donc le
    // grossissement n'y entre pas.
    float pixelSolid = SimInfo.w * SimInfo.w;
    float3 average = float3(1.1, 0.98, 0.82) * (chance * bright * 0.1 * StarArea * pixelSolid / cellSolid);

    float3 single = 0.0;
    float2 g = (uv * 0.5 + 0.5) * cells;
    float2 cell = floor(g);
    uint h = HashU((uint)cell.x * 73856093u ^ (uint)cell.y * 19349663u ^ face * 83492791u ^ salt);
    if (toAverage < 1.0 && (h & 0xFFFFu) <= (uint)(chance * 65535.0))
    {
        uint h1 = HashU(h);
        uint h2 = HashU(h1 ^ 0x68E31DA4u);
        float2 star = cell + 0.2 + 0.6 * float2(h1 >> 8, h2 >> 8) * (1.0 / 16777216.0);
        float3 toStar = normalize(FaceDirection(face, star / cells * 2.0 - 1.0)) - d;
        float2 delta = float2(dot(toStar, f.t1), dot(toStar, f.t2));

        // Écart à l'écran par l'inverse du jacobien J : |J⁻¹ δ|² = δᵀ (J Jᵀ)⁻¹ δ. Un plancher (un tiers de pixel) sur J Jᵀ borne le
        // grossissement à 9 près des caustiques, où J s'écrase : l'étoile reste un point, plus brillante, jamais une tache.
        float floor2 = pixelSolid / 9.0;
        float na = f.jx.x * f.jx.x + f.jy.x * f.jy.x + floor2;
        float nb = f.jx.x * f.jx.y + f.jy.x * f.jy.y;
        float nc = f.jx.y * f.jx.y + f.jy.y * f.jy.y + floor2;
        float nd = na * nc - nb * nb;
        float distance2 = (nc * delta.x * delta.x - 2.0 * nb * delta.x * delta.y + na * delta.y * delta.y) / nd;
        float gain = pixelSolid * rsqrt(nd);
        float psf = exp(-0.5 * distance2 / (StarSigma * StarSigma)) / (TAU * StarSigma * StarSigma);

        uint h3 = HashU(h2);
        float level = (h3 >> 8) * (1.0 / 16777216.0);
        float kelvin = 2600.0 + 14000.0 * pow((HashU(h3) >> 8) * (1.0 / 16777216.0), 2.4);
        float3 tint = max(lerp(1.0.xxx, BlackBody(kelvin).rgb, 1.4), 0.0);
        single = tint * (bright * pow(level, 9.0) * StarArea * gain * psf);
    }

    return lerp(single, average, toAverage);
}

// Somme d'octaves dont chacune s'efface avant de passer sous le pixel (blur : taille du pixel dans les unités de p).
float SkyFbm(float3 p, int octaves, float blur)
{
    float sum = 0.0;
    float amplitude = 0.5;
    float frequency = 1.0;
    [loop]
    for (int i = 0; i < octaves; i++)
    {
        sum += amplitude * GradientNoise(p) * saturate(2.0 - 4.0 * blur * frequency);
        p = mul(p, OctaveRotation) * 2.03;
        frequency *= 2.03;
        amplitude *= 0.5;
    }
    return sum;
}

// d : direction finale du rayon ; dx, dy : son écart d'un pixel à l'autre (known = faux si le voisin ne s'est pas échappé).
float3 SkyRadiance(float3 d, float3 dx, float3 dy, bool known)
{
    // Rotation lente du ciel entier (étoiles comprises), appliquée aussi aux écarts.
    float3 up = float3(0.0, 1.0, 0.0);
    float3 rd = RotateAxis(d, up, SkyInfo.w);
    SkyFootprint f = MakeFootprint(rd, RotateAxis(dx, up, SkyInfo.w), RotateAxis(dy, up, SkyInfo.w), known);
    float3 gdir = mul(rd, GalaxyFrame);
    float lat = gdir.y;
    float band = exp(-lat * lat / 0.05);
    float halo = exp(-lat * lat / 0.4);
    float bulge = exp(-(1.0 - gdir.x) / 0.06);

    // Nébuleuse : volutes déformées par un premier bruit, deux gaz (hydrogène rouge, oxygène bleu-vert), filaments fins, poussière par-dessus.
    int octaves = Light ? 3 : 5;
    float3 q = gdir * 2.3;
    float3 warp = float3(Fbm(q + 3.1, 3), Fbm(q + 7.7, 3), Fbm(q + 1.3, 3));
    float gas = SkyFbm(q * 1.6 + warp * 1.6, octaves, f.size * 3.7);
    float ridge = 1.0 - abs(SkyFbm(q * 3.4 + warp * 2.2 + 5.0, octaves, f.size * 7.8) * 2.0);
    float thin = pow(saturate(ridge), 8.0);
    float emission = saturate(gas * 1.6 + 0.2) * (0.25 + band) * (0.3 + 0.6 * ridge * ridge + 1.6 * thin);
    float3 hydrogen = float3(1.0, 0.25, 0.32);
    float3 oxygen = float3(0.22, 0.62, 0.85);
    float3 nebula = emission * emission * lerp(hydrogen, oxygen, saturate(warp.y * 2.2 + 0.45)) * SkyInfo.y;
    float dust = saturate(SkyFbm(q * 2.9 + warp * 2.4 + 11.0, octaves, f.size * 6.7) * 2.2 + 0.15) * (band * 0.9 + 0.1);

    // Étoiles non résolues : lueur de la bande et du bulbe, grain à deux échelles, non uniforme, effacé avant de passer sous le pixel.
    float fine = lerp(0.42, pow(ValueNoise(gdir * 520.0), 6.0) * 3.0 + 0.3, saturate((0.7 - f.size * 520.0) / 0.35));
    float clumps = lerp(0.5, ValueNoise(gdir * 140.0 + 17.0), saturate((0.7 - f.size * 140.0) / 0.35));
    float speckle = fine * (0.4 + 1.2 * clumps);
    float3 glow = float3(1.0, 0.86, 0.7) * (0.0035 * band + 0.0007 * halo + 0.008 * bulge * halo) * speckle * SkyInfo.x * (0.5 + saturate(gas + 0.5));

    // Trois couches l'une après l'autre (boucle, pas déroulée) : moins de registres pris, la marche des rayons garde son occupation.
    float density = min(0.3 + 0.7 * band + 0.6 * bulge, 1.5);
    float3 stars = 0.0;
    [loop]
    for (int layer = 0; layer < 3; layer++)
    {
        float4 setting = StarLayers[layer];
        float chance = setting.y * (layer < 2 ? density : 1.0);
        stars += StarLayer(rd, f, setting.x, chance, setting.z, (uint)setting.w * 0x9E3779B9u);
    }

    stars *= SkyInfo.x;

    return (nebula + glow + stars) * exp(-dust * 3.0 * SkyInfo.z);
}

#endif
