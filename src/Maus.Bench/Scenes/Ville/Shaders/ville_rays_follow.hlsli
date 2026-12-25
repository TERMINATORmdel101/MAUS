// Benchmark MAUS, ville : suivre un rayon jusqu'à ce qu'il touche, et en rapporter ce que l'image en sait (module VilleRayReflections).
#ifndef MAUS_VILLE_RAYS_FOLLOW_HLSLI
#define MAUS_VILLE_RAYS_FOLLOW_HLSLI
#include "ville_rays_list.hlsli"

Texture2D<float4> Lit : register(t3);       // image éclairée avant tout reflet, avec ses niveaux flous

struct TraceOut
{
    float4 Hit : SV_Target0;
    float4 Light : SV_Target1;      // lumière qui arrive par ce rayon ; a = densité du tirage (log2)
    float4 Path : SV_Target2;       // direction du rayon (longueur : ce qu'il compte dans l'image), distance parcourue
};

// La lumière du point touché, lue dans l'image s'il s'y voit : face tournée vers la caméra, profondeur concordante. Près du bord de
// l'image, un tirage passe peu à peu la main à l'éclairage du point lui-même : pas de couture.
bool ReadOnScreen(float3 at, float3 normal, float3 along, float width, float pick, out float3 light)
{
    light = 0.0;
    float4 clip = mul(float4(at, 1.0), ViewProj);
    float facing = dot(normal, normalize(CameraPos - at));
    if (clip.w < 0.1 || facing <= 0.0)
    {
        return false;
    }

    float2 uv = clip.xy / clip.w * float2(0.5, -0.5) + 0.5;
    float2 edge = min(uv, 1.0 - uv);
    if (min(edge.x, edge.y) <= 0.03 * pick)
    {
        return false;
    }

    // Écart permis : quelques centimètres, et ce que la profondeur change d'un pixel à l'autre sur une façade vue de biais.
    float seen = LinearDepth(SceneDepth.Load(int3(uv * Resolution, 0)));
    float pixelSize = clip.w * PixelAngle();
    if (abs(seen - clip.w) > 0.03 + 0.002 * clip.w + 1.5 * pixelSize / max(facing, 0.03))
    {
        return false;
    }

    // Un faisceau long et étroit : huit lectures d'un bout à l'autre de ce qu'il couvre. Rond : une seule.
    float2 reach = ProjectUV(at + along) - uv;
    float level = max(log2(width / pixelSize), 0.0);
    int reads = any(along != 0.0) ? 8 : 1;
    [loop]
    for (int i = 0; i < reads; i++)
    {
        light += Lit.SampleLevel(LinearClamp, uv + reach * ((i * 2.0 + 1.0) / reads - 1.0), level).rgb;
    }

    light /= reads;
    return true;
}

// Lance un rayon et range ce qu'il rapporte. C'est un faisceau, qui s'élargit avec la distance : spread, sa largeur par mètre ; along, la
// moitié de sa longueur par mètre, 0 s'il est rond ; before, le trajet déjà fait par le regard. calm : la surface de départ est lisse, elle
// montre même les petites sources.
TraceOut Follow(float3 origin, float3 direction, float3 along, float before, float spread, float density, bool calm, float2 pixel)
{
    TraceOut o;
    RayHit hit = RayCast(origin, direction, RayFar);
    float3 at = origin + direction * hit.Distance;
    float width = (before + hit.Distance) * PixelAngle() + spread * hit.Distance;
    float3 light = 0.0;
    bool lit = true;
    uint what = 0u;
    if (hit.Triangle == RAY_NOTHING)
    {
        light = RaySky(direction);
    }
    else
    {
        float3 normal = float3(0.0, 1.0, 0.0);
        uint marks = 0u;
        what = 1u;
        if (hit.Triangle != RAY_GROUND)
        {
            uint i = RayData[0].y + hit.Triangle * 3u;
            normal = normalize(cross(asfloat(RayData[i + 1u].xyz), asfloat(RayData[i + 2u].xyz)));
            marks = RayData[i + 2u].w;
            what = 2u + hit.Triangle;
        }

        // Une vasque : reflétée à part sur le sol, noyée dans la brillance d'une surface rugueuse ; une vitre la montre. Une fenêtre : l'image
        // montre sa pièce vue de la caméra, le reflet la montre vue d'ici ; elle est toujours éclairée à part.
        lit = (marks & RAY_LAMP) != 0u && !calm;
        [branch]
        if ((marks & (RAY_LAMP | RAY_GLASS)) == 0u)
        {
            lit = ReadOnScreen(at, normal, along * hit.Distance, width, InterleavedNoise(pixel), light);
        }
    }

    o.Hit = float4(at, PackHit(what, width, lit));
    o.Light = float4(lit ? RayMist(light, origin, at) : 0.0.xxx, log2(max(density, 1e-6)));
    o.Path = float4(direction, hit.Distance);
    return o;
}

#endif
