// Benchmark MAUS, ville : le lancer des reflets (module VilleRayReflections). Pour chaque pixel qui réfléchit, un rayon tiré dans le lobe
// de sa surface traverse la vraie géométrie de la rue (ville_rays.hlsli). Ce qu'il touche et que l'image montre prend la lumière de
// l'image, ombres et détails compris ; le reste sera éclairé par les passes suivantes (ville_rays_buildings, _props, _signs, _ground).
#include "ville_rays_follow.hlsli"

Texture2D<float4> GAlbedo : register(t1);
Texture2D<float4> GNormal : register(t2);
StructuredBuffer<uint> Shaded : register(t0);   // lumière rendue à chaque rayon (PackLight), deux par pixel : premier et second rebond

// Luminance au-delà de laquelle une source est reflétée à part (vasques, phares : ville_reflections_lamps.hlsl) : moins d'un pixel, elle
// clignoterait. Les tubes des enseignes restent dessous.
static const float SourceCap = 24.0;

// L'image éclairée, sans les sources reflétées à part.
float4 LitPS(FullscreenOut input) : SV_Target
{
    float3 c = Lit.Load(int3(input.Position.xy, 0)).rgb;
    float luminance = Luminance(c);
    return float4(luminance > SourceCap ? 0.0.xxx : c, luminance);
}

// Un niveau flou de plus : moyenne de quatre lectures filtrées, pondérées à la première pour qu'un tube d'un pixel ne scintille pas.
float4 LitDownPS(FullscreenOut input) : SV_Target
{
    float2 t = Module0.zw;
    float3 a = Lit.SampleLevel(LinearClamp, input.UV + t * float2(-0.75, -0.75), 0).rgb;
    float3 b = Lit.SampleLevel(LinearClamp, input.UV + t * float2(0.75, -0.75), 0).rgb;
    float3 c = Lit.SampleLevel(LinearClamp, input.UV + t * float2(-0.75, 0.75), 0).rgb;
    float3 d = Lit.SampleLevel(LinearClamp, input.UV + t * float2(0.75, 0.75), 0).rgb;
    return float4((a + b + c + d) * 0.25, 1.0);
}

TraceOut TracePS(FullscreenOut input)
{
    TraceOut o = (TraceOut)0;
    int3 pixel = int3(PixelOfRay((int2)input.Position.xy), 0);
    uint ray = (uint)Module0.x;
    RaySurface s;
    if (any(pixel.xy >= (int2)Resolution) || !ReadRaySurface(GAlbedo, GNormal, pixel, (pixel.xy + 0.5) * InvResolution, s) || (ray > 0u && IsCalm(s)))
    {
        return o;
    }

    bool calm = IsCalm(s);
    float3 direction = reflect(-s.View, calm ? s.Normal : DrawFacet(s, RayRandom(pixel.xy, ray)));

    // Un rayon ne part jamais dans la surface : le sol est plan, et une autre surface renvoie le rayon de son bon côté.
    float3 flat = s.Ground ? float3(0.0, 1.0, 0.0) : s.Normal;
    float rise = dot(direction, flat);
    direction = normalize(direction + flat * (rise < 0.002 ? abs(rise) - rise + 0.002 : 0.0));
    float force;
    float density = LobeDensity(s, direction, force);

    // Départ un peu au-dessus de la surface, vers la caméra : ce trajet-là est libre, et l'image montre parfois un autre niveau de détail.
    float3 origin = s.World + s.View * (0.01 + 0.002 * s.Distance) + flat * 0.008;

    // La part du lobe que ce tirage représente (seize pixels voisins se partagent le lobe, sauf sur l'eau calme) élargit le rayon : une
    // lecture floue juste ce qu'il faut remplace des dizaines de tirages.
    float share = sqrt(1.0 / ((calm ? 1.0 : 16.0 * max(Module0.y, 1.0)) * max(density, 1e-3)));
    o = Follow(origin, direction, s.Distance, min(share, 0.3), density, !s.Ground && s.Roughness <= 0.2, input.Position.xy);
    o.Path.xyz *= max(s.Reflectance.r, max(s.Reflectance.g, s.Reflectance.b));
    return o;
}

// Les points éclairés à part, et le second rebond, rejoignent la lumière de leur rayon.
float4 MergePS(FullscreenOut input) : SV_Target
{
    uint2 pixel = (uint2)input.Position.xy;
    uint target = (pixel.y * (uint)Module0.x + pixel.x) * 2u;
    return float4(UnpackLight(Shaded[target]) + UnpackLight(Shaded[target + 1u]), 0.0);
}
