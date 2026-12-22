// Benchmark MAUS, ville : lumière des lampes de la ruelle dans sa pluie (module VilleLighting, passe 5, additif dans l'image HDR).
// La lumière volumique de la brume (VilleAtmosphere) ne met pas de pluie dans la ruelle (RainSigma s'arrête aux façades), et garde ses
// lampes de mur à part, sans ombre, pour la brume seule : ici, la diffusion par les gouttes seulement, lampes murales du tampon (t9, fin)
// avec leurs ombres. C'est elle qui dessine le cône sous une lampe murale, coupé par son capot, la benne, les climatiseurs et les câbles.
// Une marche le long du rayon, dans la boîte de la ruelle seulement, décalée à chaque image par un bruit sans motif (le bruit entrelacé
// laissait des rayures en biais que l'anticrénelage ne fondait pas) : l'anticrénelage la fond.
#include "ville_lights.hlsli"

// Boîte de l'air de la ruelle (VilleAlleyLighting.AirMin et AirMax en C#).
static const float3 AlleyAirMin = float3(7.9, 0.0, 119.1);
static const float3 AlleyAirMax = float3(31.0, 8.0, 123.45);

// Mêmes valeurs que la lumière volumique de la rue (VilleAtmosphere) : diffusion par la pluie (RainScatter, par mètre), part des sources
// (VolumeScale, déjà divisée par trois), et pas de voile près de l'objectif, où la pluie dessine ses gouttes
// une à une. Les lampes murales seules : les enseignes et les impostes n'y compteraient que pour un dixième (RainPanelScale), moins
// d'un niveau sur 255 à l'image, pour près des deux tiers du coût.
static const float AlleyRainScatter = 0.008;
static const float AlleyVolumeScale = 0.55;
static const int AlleyAirSteps = 10;

float AlleyHenyeyGreenstein(float cosAngle, float g)
{
    float d = max(1.0 + g * g - 2.0 * g * cosAngle, 1e-4);
    return (1.0 - g * g) / (4.0 * PI * d * sqrt(d));
}

// Diffusion par les gouttes, en moyenne sur un pas (même loi que RainPhase de ville_atmosphere.hlsl) : lobe avant large et une part
// renvoyée dans toutes les directions.
float AlleyRainPhase(float cosAngle)
{
    return 0.7 * AlleyHenyeyGreenstein(cosAngle, 0.6) + 0.3 / (4.0 * PI);
}

// Ombre d'une source en un point de l'air : une lecture comparée dans sa case de l'atlas. Hors de la case : éclairé.
float AlleyAirShadow(uint view, float3 p)
{
    float4 tile = ShadowRows[view * ShadowRowsPerView + 4];
    float4 c = ShadowProject(view, p);
    if (c.w <= tile.w)
    {
        return 1.0;
    }

    float3 uvz = c.xyz / c.w;
    float2 local = (uvz.xy - tile.xy) / tile.z;
    if (any(local <= 0.0) || any(local >= 1.0) || uvz.z >= 1.0)
    {
        return 1.0;
    }

    return ShadowAtlas.SampleCmpLevelZero(ShadowCompare, uvz.xy, uvz.z - 0.00004);
}

float4 AirPS(FullscreenOut input) : SV_Target
{
    if (Light || LightInfo.x < AlleyLightCount + 0.5)
    {
        return 0.0;
    }

    float depth = SceneDepth.Load(int3(input.Position.xy, 0));
    float3 direction = ViewRayDirection(input.UV);
    float span = depth >= 1.0 ? 1e4 : distance(WorldFromDepth(input.UV, depth), CameraPos);

    // Morceau du rayon dans la boîte, jusqu'à la surface vue.
    float3 inverse = 1.0 / (abs(direction) > 1e-5 ? direction : 1e-5);
    float3 t0 = (AlleyAirMin - CameraPos) * inverse;
    float3 t1 = (AlleyAirMax - CameraPos) * inverse;
    float3 lo = min(t0, t1);
    float3 hi = max(t0, t1);
    float a = max(max(lo.x, lo.y), max(lo.z, 0.0));
    float b = min(min(hi.x, hi.y), min(hi.z, span));
    if (b <= a)
    {
        return 0.0;
    }

    float stepLength = (b - a) / AlleyAirSteps;
    float jitter = Hash31(float3(input.Position.xy, FrameIndex));
    uint first = AlleyLightFirst();
    float3 sum = 0.0;
    [loop]
    for (int i = 0; i < AlleyAirSteps; i++)
    {
        float t = a + (i + jitter) * stepLength;
        float veil = smoothstep(4.0, 16.0, t);
        if (veil <= 0.0)
        {
            continue;
        }

        float3 p = CameraPos + direction * t;
        float3 light = 0.0;
        [loop]
        for (uint k = 0; k < AlleyLightCount; k++)
        {
            // Lampes murales seulement : celles dont le sens principal est posé (VilleAlleyLighting).
            VilleLight source = Lights[first + k];
            if (dot(source.Direction.xyz, source.Direction.xyz) < 0.5)
            {
                continue;
            }

            float3 l;
            float3 reach = AlleyLightReach(source, p, l);
            if (dot(reach, reach) <= 1e-12)
            {
                continue;
            }

            float shade = source.Kind.y >= 0.0 ? AlleyAirShadow((uint)source.Kind.y, p) : 1.0;
            light += reach * (shade * AlleyRainPhase(dot(l, direction)));
        }

        sum += light * veil;
    }

    return float4(sum * (stepLength * AlleyRainScatter * AlleyVolumeScale), 0.0);
}
