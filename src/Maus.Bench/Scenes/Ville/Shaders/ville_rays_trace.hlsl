// Benchmark MAUS, ville : le lancer des reflets (module VilleRayReflections). Pour chaque pixel qui réfléchit, un rayon tiré dans le lobe
// de sa surface traverse la vraie géométrie de la rue (ville_rays.hlsli). Ce qu'il touche et que l'image montre prend la lumière de
// l'image, ombres et détails compris ; le reste sera éclairé par les passes suivantes (ville_rays_buildings, _props, _signs, _ground).
#include "ville_rays_follow.hlsli"

Texture2D<float4> GAlbedo : register(t1);
Texture2D<float4> GNormal : register(t2);
StructuredBuffer<uint> Shaded : register(t0);   // lumière rendue à chaque rayon (PackLight), deux par pixel : premier et second rebond
Texture2D<float4> Hits : register(t1);          // ce que TraceCS a rapporté, remis en images : points, lumières
Texture2D<float4> Lights : register(t2);

// Ce que TraceCS a rapporté, une ligne par rayon dans chaque tampon : le point touché ; la lumière et le trajet, en demi-précision.
RWStructuredBuffer<uint4> TracedHits : register(u0);
RWStructuredBuffer<uint4> TracedPaths : register(u1);
StructuredBuffer<uint4> StoredHits : register(t1);
StructuredBuffer<uint4> StoredPaths : register(t2);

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

// Le rayon rangé à cette place des images de rayons.
TraceOut TraceRay(int2 stored)
{
    TraceOut o = (TraceOut)0;
    int3 pixel = int3(PixelOfRay(stored), 0);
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

    // Un rayon porte une part du lobe, pas une ligne : la lecture floue de cette part remplace des dizaines de tirages. Sur un mur, elle est
    // ronde (64 voisins se partagent le lobe). Sur le sol vu en rasant, le lobe est dix fois plus long que large : le faisceau aussi, et
    // la traînée garde ses bords nets.
    float across = min(sqrt(1.0 / ((calm ? 1.0 : 64.0 * max(Module0.y, 1.0)) * max(density, 1e-3))), 0.3);
    float3 along = 0.0;
    if (s.Ground)
    {
        across = min(across, max(2.0 * s.Alpha.y * s.NoV, 1e-4));
        along = cross(s.Bitangent, direction) * (1.5 * s.Alpha.x);
    }

    o = Follow(RayStart(s), direction, along, s.Distance, across, density, !s.Ground && s.Roughness <= 0.2, stored + 0.5);
    o.Path.xyz *= max(s.Reflectance.r, max(s.Reflectance.g, s.Reflectance.b));
    return o;
}

// Le lancer est un calcul : en shader de pixels, le même code prenait 23 ms au lieu de 13 sous Direct3D 11, et 11 au lieu de 9 sous
// Direct3D 12 (1440p, RTX 2080 Ti). Module0 : rang du rayon, rayons par pixel, première ligne de la bande.
[numthreads(8, 8, 1)]
void TraceCS(uint3 id : SV_DispatchThreadID)
{
    int2 stored = int2(id.x, id.y + (uint)Module0.z);
    int2 size = RayTile() * 4;
    if (any(stored >= size))
    {
        return;
    }

    TraceOut o = TraceRay(stored);
    uint place = (uint)(stored.y * size.x + stored.x);
    TracedHits[place] = asuint(o.Hit);
    TracedPaths[place] = uint4(f32tof16(o.Light.xy) | (f32tof16(o.Light.zw) << 16), f32tof16(o.Path.xy) | (f32tof16(o.Path.zw) << 16));
}

// Ces rayons remis en images, comme les passes suivantes les lisent.
TraceOut StorePS(FullscreenOut input)
{
    int2 stored = (int2)input.Position.xy;
    uint place = (uint)(stored.y * RayTile().x * 4 + stored.x);
    uint4 path = StoredPaths[place];
    TraceOut o;
    o.Hit = asfloat(StoredHits[place]);
    o.Light = float4(f16tof32(path.xy), f16tof32(path.xy >> 16));
    o.Path = float4(f16tof32(path.zw), f16tof32(path.zw >> 16));
    return o;
}

struct SampleOut
{
    float4 Hit : SV_Target0;        // point touché ; densité du tirage (log2 + 64), 0 : pas de rayon
    float4 Light : SV_Target1;
};

// Le rayon de chaque pixel, complet : la lumière que l'image en sait, celle des points éclairés à part, le second rebond. Remis à la place
// de son pixel : la réunion relit des dizaines de voisins, qui doivent se suivre en mémoire.
SampleOut SamplePS(FullscreenOut input)
{
    SampleOut o;
    int3 stored = int3(RayOfPixel((int2)input.Position.xy), 0);
    uint target = ((uint)stored.y * (uint)Module0.x + (uint)stored.x) * 2u;
    float4 hit = Hits.Load(stored);
    float4 light = Lights.Load(stored);
    o.Hit = hit.w == 0.0 ? 0.0 : float4(hit.xyz, light.a + 64.0);
    o.Light = float4(CapMirror(light.rgb + UnpackLight(Shaded[target]) + UnpackLight(Shaded[target + 1u])), 1.0);
    return o;
}
