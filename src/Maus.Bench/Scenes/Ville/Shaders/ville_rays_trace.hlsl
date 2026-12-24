// Benchmark MAUS, ville : le lancer des reflets (module VilleRayReflections). Pour chaque pixel qui réfléchit, un rayon tiré dans le lobe
// de sa surface traverse la vraie géométrie de la rue (ville_rays.hlsli). Ce qu'il touche et que l'image montre prend la lumière de
// l'image, ombres et détails compris ; le reste sera éclairé par les passes suivantes (ville_rays_buildings, _props, _signs, _ground).
#include "ville_rays.hlsli"
#include "ville_rays_surface.hlsli"
#include "ville_rays_list.hlsli"

Texture2D<float4> GAlbedo : register(t1);
Texture2D<float4> GNormal : register(t2);
Texture2D<float4> Lit : register(t3);       // image éclairée avant tout reflet, avec ses niveaux flous
Texture2D<float4> FirstHits : register(t4); // second rebond : ce que le premier rayon a touché, et d'où il venait
Texture2D<float4> FirstPaths : register(t5);
Texture2D<float4> SecondHits : register(t1); // réunion des deux rebonds
Texture2D<float4> SecondLights : register(t2);
StructuredBuffer<uint> Shaded : register(t3); // lumière des points éclairés à part (PackLight), deux par pixel : premier et second rebond

// Luminance au-delà de laquelle une source est reflétée à part (vasques, phares : ville_reflections_lamps.hlsl) : moins d'un pixel, elle
// clignoterait. Les tubes des enseignes restent dessous.
static const float SourceCap = 24.0;

struct TraceOut
{
    float4 Hit : SV_Target0;
    float4 Light : SV_Target1;      // lumière qui arrive par ce rayon ; a = densité du tirage (log2), ou part transmise au second rebond
    float4 Path : SV_Target2;       // direction du rayon (longueur : ce qu'il compte dans l'image, premier rayon seulement), distance parcourue
};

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

// La lumière du point touché, lue dans l'image s'il s'y voit : face tournée vers la caméra, profondeur concordante. Près du bord de
// l'image, un tirage passe peu à peu la main à l'éclairage du point lui-même : pas de couture.
bool ReadOnScreen(float3 at, float3 normal, float width, float pick, out float3 light)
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

    light = Lit.SampleLevel(LinearClamp, uv, max(log2(width / pixelSize), 0.0)).rgb;
    return true;
}

// Lance un rayon et range ce qu'il rapporte. calm : la surface de départ est lisse, elle montre même les petites sources.
TraceOut Follow(float3 origin, float3 direction, float before, float spread, float a, bool calm, float2 pixel)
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
        bool lamp = false;
        what = 1u;
        if (hit.Triangle != RAY_GROUND)
        {
            uint i = RayData[0].y + hit.Triangle * 3u;
            normal = normalize(cross(asfloat(RayData[i + 1u].xyz), asfloat(RayData[i + 2u].xyz)));
            lamp = (RayData[i + 2u].w & RAY_LAMP) != 0u;
            what = 2u + hit.Triangle;
        }

        // Une vasque : reflétée à part sur le sol, noyée dans la brillance d'une surface rugueuse ; une vitre la montre.
        lit = lamp ? !calm : ReadOnScreen(at, normal, width, InterleavedNoise(pixel), light);
    }

    o.Hit = float4(at, PackHit(what, width, lit));
    o.Light = float4(lit ? RayMist(light, origin, at) : 0.0.xxx, a);
    o.Path = float4(direction, hit.Distance);
    return o;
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

    float3 h = DrawFacet(s, RayRandom(pixel.xy, ray));
    float3 direction = reflect(-s.View, h);

    // Un rayon ne part jamais dans la surface : le sol est plan, et une autre surface renvoie le rayon de son bon côté.
    float3 flat = s.Ground ? float3(0.0, 1.0, 0.0) : s.Normal;
    float rise = dot(direction, flat);
    direction = normalize(direction + flat * (rise < 0.002 ? abs(rise) - rise + 0.002 : 0.0));
    float force;
    float density = LobeDensity(s, direction, force);

    // Départ un peu au-dessus de la surface, vers la caméra : ce trajet-là est libre, et l'image montre parfois un autre niveau de détail.
    float3 origin = s.World + s.View * (0.01 + 0.002 * s.Distance) + flat * 0.008;

    // La part du lobe que ce tirage représente (seize pixels voisins se partagent le lobe) élargit le rayon : une lecture floue juste ce
    // qu'il faut remplace des dizaines de tirages.
    float share = sqrt(1.0 / (16.0 * max(Module0.y, 1.0) * max(density, 1e-3)));
    o = Follow(origin, direction, s.Distance, min(share, 0.3), log2(max(density, 1e-6)), !s.Ground && s.Roughness <= 0.2, input.Position.xy);
    o.Path.xyz *= max(s.Reflectance.r, max(s.Reflectance.g, s.Reflectance.b));
    return o;
}

// Second rebond : le premier rayon a touché une vitre ou le sol mouillé, et repart. a = part de cette lumière qui revient au premier point.
TraceOut BouncePS(FullscreenOut input)
{
    TraceOut o = (TraceOut)0;
    int3 pixel = int3(input.Position.xy, 0);
    float4 first = FirstHits.Load(pixel);
    uint what = HitWhat(first.w);
    if (what == 0u)
    {
        return o;
    }

    float4 path = FirstPaths.Load(pixel);
    float counts = length(path.xyz);
    path.xyz /= counts;
    float3 normal = float3(0.0, 1.0, 0.0);
    float spread = 0.0;
    float through;
    if (what == 1u)
    {
        // Le bitume mouillé, en moyenne : un film d'eau aux trois quarts, et une traînée douce.
        through = FresnelDielectric(-path.y, WaterIndex) * SmithMasking(0.25, -path.y) * 0.75 * Weather.y;
        spread = 0.03;
    }
    else
    {
        uint i = RayData[0].y + (what - 2u) * 3u;
        uint4 ac = RayData[i + 2u];
        if ((ac.w & RAY_GLASS) == 0u)
        {
            return o;
        }

        normal = normalize(cross(asfloat(RayData[i + 1u].xyz), asfloat(ac.xyz)));
        through = FresnelDielectric(-dot(path.xyz, normal), GlassIndex);
    }

    // Un reflet de reflet trop faible pour se voir s'arrête là.
    if (through < 0.03 || through * counts < 0.003)
    {
        return o;
    }

    float width = HitWidth(first.w);
    return Follow(first.xyz + normal * 0.012, reflect(path.xyz, normal), width / PixelAngle(), spread, through, true, input.Position.xy);
}

// Les points éclairés à part rejoignent la lumière de leur rayon ; puis celle du second rebond, brume du premier trajet comprise.
float4 MergePS(FullscreenOut input) : SV_Target
{
    int3 pixel = int3(input.Position.xy, 0);
    uint target = ((uint)pixel.y * (uint)Module0.x + (uint)pixel.x) * 2u;
    float4 first = FirstHits.Load(pixel);
    float3 light = first.w > 0.0 ? UnpackLight(Shaded[target]) : 0.0;
    float second = SecondHits.Load(pixel).w;
    if (second != 0.0)
    {
        float4 known = SecondLights.Load(pixel);
        float4 path = FirstPaths.Load(pixel);
        float height = max(first.y - normalize(path.xyz).y * path.w, 0.0);
        float keep = exp(-0.005 * (1.0 + 0.5 * exp(-height / 1.4)) * path.w);
        light += (second > 0.0 ? UnpackLight(Shaded[target + 1u]) : CapMirror(known.rgb)) * known.a * keep;
    }

    return float4(light, 0.0);
}
