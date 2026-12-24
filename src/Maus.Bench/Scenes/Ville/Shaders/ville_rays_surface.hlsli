// Benchmark MAUS, ville : ce que les passes des rayons ont en commun (module VilleRayReflections) : quels pixels lancent des rayons, le
// lobe de leur reflet, le tirage, et la façon de ranger un point touché dans une texture.
#ifndef MAUS_VILLE_RAYS_SURFACE_HLSLI
#define MAUS_VILLE_RAYS_SURFACE_HLSLI
#include "ville_reflections_common.hlsli"

// Module0 : x = numéro du rayon de ce pixel, y = rayons par pixel.

// Largeur du lobe d'un sol mouillé (alpha, pente des microfacettes) par unité de rugosité au-dessus de l'eau lisse. La rugosité du
// G-buffer sert aussi à l'éclairage, où elle donne une brillance large ; élevée au carré, elle ferait des traînées de la moitié de
// l'image. Celle-ci donne au coeur du lobe la force de la traînée de la table de PLAN.md (StreakSpread et sa queue, ville_reflections_common).
static const float GroundLobe = 0.045;
static const float LobeLeast = 0.0004;

// En dessous, une eau calme ou une vitre : un seul rayon, celui du miroir, élargi à tout le lobe. Aucun bruit, donc rien à débruiter.
static const float LobeCalm = 0.002;

// En dessous, un reflet ne se voit pas.
static const float ReflectanceLeast = 0.004;

// Un point de l'image qui réfléchit : sol mouillé, mur ruisselant, tôle, vitre, poteau, vélo.
struct RaySurface
{
    float3 World;
    float3 Normal;          // normale vue, rides et grain compris
    float3 View;            // vers la caméra
    float NoV;
    float Distance;         // à la caméra
    float Roughness;
    float2 Alpha;           // lobe : dans le plan du regard, puis en travers
    float3 Tangent;         // repère du lobe : dans le plan du regard, puis en travers
    float3 Bitangent;
    float3 Reflectance;     // part de la lumière réfléchie qui revient vers la caméra
    bool Ground;
};

bool ReadRaySurface(Texture2D<float4> albedoMap, Texture2D<float4> normalMap, int3 pixel, float2 uv, out RaySurface s)
{
    s = (RaySurface)0;
    float depth = SceneDepth.Load(pixel);
    float4 a = albedoMap.Load(pixel);
    float keep = StreakKeep(a.a);
    if (depth >= 1.0 || keep <= 0.0)
    {
        return false;
    }

    float4 g = normalMap.Load(pixel);
    s.World = WorldFromDepth(uv, depth);
    s.Normal = DecodeNormal(g.xy);
    s.Roughness = a.a;
    float3 toCamera = CameraPos - s.World;
    s.Distance = length(toCamera);
    s.View = toCamera / s.Distance;
    s.Ground = s.Normal.y >= 0.5 && s.World.y <= 0.3;
    if (s.Ground)
    {
        s.Normal = RippledNormal(s.Normal, s.World, s.Roughness);
    }

    // Le relief peut montrer une normale qui tourne le dos à la caméra : ramenée au bord de ce qui se voit.
    float NoV = dot(s.Normal, s.View);
    if (NoV < 0.02)
    {
        s.Normal = normalize(s.Normal + s.View * (0.02 - NoV));
        NoV = max(dot(s.Normal, s.View), 0.01);
    }

    s.NoV = NoV;
    if (s.Ground)
    {
        float along = max(GroundLobe * (s.Roughness - 0.045), LobeLeast);
        // Vue en rasant, une traînée est étroite d'elle-même ; vue de haut, elle deviendrait une tache : un huitième de sa longueur au plus.
        s.Alpha = float2(along, max(along * min(1.0, 0.125 / max(s.View.y, 0.01)), LobeLeast));
        s.Reflectance = WaterReflectance(NoV, saturate(s.View.y), s.Roughness, WaterIndex) * g.z * keep;
    }
    else
    {
        // Le reste : un film d'eau ou du verre là où c'est mouillé, le métal par sa couleur. Une vitre est un miroir : la rugosité qu'elle
        // déclare sert à l'éclairage, comme celle du sol, et prise au mot elle la dépolirait. Sale ou couverte de gouttes, elle floute.
        bool glass = g.z >= 0.55;
        float mirror = max(GroundLobe * (s.Roughness - 0.045), LobeLeast);
        s.Alpha = max(lerp(mirror, s.Roughness * s.Roughness, glass ? smoothstep(0.14, 0.3, s.Roughness) : 1.0), LobeLeast);
        float film = FresnelDielectric(NoV, glass ? GlassIndex : WaterIndex) * saturate(g.z / 0.55);
        float3 metal = FresnelSchlick(NoV, a.rgb * a.rgb);
        s.Reflectance = lerp(film.xxx, metal, g.w) * SmithMasking(s.Roughness, NoV) * keep;
    }

    // Le repère suit le regard : c'est dans le plan d'incidence qu'une traînée s'allonge.
    float3 t = s.View - s.Normal * NoV;
    float t2 = dot(t, t);
    s.Tangent = t2 > 1e-7 ? t * rsqrt(t2) : normalize(cross(s.Normal, float3(0.31, 0.12, 0.94)));
    s.Bitangent = cross(s.Normal, s.Tangent);
    return max(s.Reflectance.r, max(s.Reflectance.g, s.Reflectance.b)) >= ReflectanceLeast;
}

bool IsCalm(RaySurface s)
{
    return s.Alpha.x < LobeCalm;
}

// D'où partent les rayons d'un pixel : un peu au-dessus de sa surface, vers la caméra. Ce trajet-là est libre, et l'image montre parfois un
// autre niveau de détail que l'arbre. La réunion mesure ses directions du même point : à 1 m d'un reflet net, 2 cm d'écart le perdaient.
float3 RayStart(RaySurface s)
{
    return s.World + s.View * (0.01 + 0.002 * s.Distance) + (s.Ground ? float3(0.0, 1.0, 0.0) : s.Normal) * 0.008;
}

// Les rayons sont rangés en seize petites images, une par place du tirage dans le carré de 4 x 4 pixels : deux voisins y partent presque
// dans la même direction, touchent la même façade et la même matière, et la carte les traite ensemble. Mêlés comme à l'écran, ils
// coûtaient deux fois plus (L. Bavoil, « Deinterleaved Texturing », 2014).
int2 RayTile()
{
    return (int2)(Resolution + 3.0) / 4;
}

// Du rang au pixel de l'image, et l'inverse.
int2 PixelOfRay(int2 stored)
{
    int2 tile = RayTile();
    int2 which = (int2)((stored + 0.5) / tile);
    return (stored - which * tile) * 4 + which;
}

int2 RayOfPixel(int2 pixel)
{
    return pixel / 4 + (pixel & 3) * RayTile();
}

// Tirage : chaque carré de 8 x 8 pixels porte 64 places du lobe bien réparties (suite R2 de M. Roberts, en entiers : exacte), seize dans
// chacun de ses quarts, et chaque image en prend d'autres. La réunion relit plus d'un carré : elle a toujours un tirage complet du lobe.
float2 RayRandom(int2 pixel, uint ray)
{
    uint2 p = (uint2)pixel & 3u;
    uint2 block = ((uint2)pixel >> 2) & 1u;
    uint index = p.x + p.y * 4u + 16u * (block.x + block.y * 2u) + 64u * (ray + max((uint)Module0.y, 1u) * ((uint)FrameIndex & 1023u));
    uint2 u = index * uint2(3242174889u, 2447445414u) + 0x80000000u;
    return u * (1.0 / 4294967296.0);
}

// Une bosse vue du lobe GGX (J. Dupuy et A. Benyoub, 2023) : la bosse moyenne entre le regard et un point d'une calotte de la sphère.
float3 DrawFacet(RaySurface s, float2 u)
{
    float3 view = float3(sqrt(saturate(1.0 - s.NoV * s.NoV)), 0.0, s.NoV);
    float3 v = normalize(float3(view.xy * s.Alpha, view.z));
    float z = (1.0 - u.y) * (1.0 + v.z) - v.z;
    float around = TAU * u.x;
    float3 cap = float3(sqrt(saturate(1.0 - z * z)) * float2(cos(around), sin(around)), z);
    float3 h = cap + v;
    h = normalize(float3(h.xy * s.Alpha, max(h.z, 1e-6)));
    return s.Tangent * h.x + s.Bitangent * h.y + s.Normal * h.z;
}

float LobeMasking(float2 alpha, float3 local)
{
    float2 stretched = alpha * local.xy;
    float NoX = max(local.z, 1e-4);
    return 2.0 * NoX / (NoX + sqrt(dot(stretched, stretched) + NoX * NoX));
}

// Densité du tirage dans la direction l (par stéradian), et force du lobe dans cette direction (Fresnel à part).
float LobeDensity(RaySurface s, float3 l, out float force)
{
    float3 h = normalize(s.View + l);
    float3 local = float3(dot(h, s.Tangent) / s.Alpha.x, dot(h, s.Bitangent) / s.Alpha.y, dot(h, s.Normal));
    float q = dot(local, local);
    float d = 1.0 / (PI * s.Alpha.x * s.Alpha.y * q * q);
    float seen = LobeMasking(s.Alpha, float3(sqrt(saturate(1.0 - s.NoV * s.NoV)), 0.0, s.NoV));
    float density = seen * d / (4.0 * s.NoV);
    float NoL = dot(s.Normal, l);
    force = NoL <= 0.0 ? 0.0 : density * LobeMasking(s.Alpha, float3(dot(l, s.Tangent), dot(l, s.Bitangent), NoL));
    return density;
}

// Un point touché tient dans quatre nombres : sa place, et un code. Code : 16 x (0 ciel, 1 sol, 2 + numéro du triangle) + la largeur du
// rayon à cet endroit (0,5 mm x 2^n) ; négatif quand sa lumière est déjà connue ; 0 : ce pixel n'a pas lancé de rayon. Exact en float
// jusqu'à un million de triangles.
static const float RayWidthLeast = 0.0005;

float PackHit(uint what, float width, bool lit)
{
    float level = clamp(round(log2(max(width, RayWidthLeast) / RayWidthLeast)), 0.0, 15.0);
    float code = what * 16.0 + max(level, 1.0);
    return lit ? -code : code;
}

uint HitWhat(float code)
{
    return (uint)abs(code) / 16u;
}

float HitWidth(float code)
{
    return RayWidthLeast * exp2((float)((uint)abs(code) % 16u));
}

// Taille d'un pixel vue à une distance de 1 m.
float PixelAngle()
{
    return 2.0 / (Proj[1][1] * Resolution.y);
}

// Distance le long du regard d'une profondeur de l'image.
float LinearDepth(float depth)
{
    return Proj[3][2] / min(depth + Proj[2][2], -1e-7);
}

// Ciel de nuit vu par un rayon : celui de VilleAtmosphere (NightSky), nuages à leur moyenne.
float3 RaySky(float3 direction)
{
    float up = saturate(direction.y);
    float3 sky = lerp(float3(0.050, 0.044, 0.050), float3(0.021, 0.019, 0.025), sqrt(up)) + float3(0.048, 0.026, 0.030) * exp(-up * 7.0);
    return sky * lerp(1.0, 0.7, saturate(direction.y * 3.0));
}

// Brume entre la surface et ce qu'elle reflète : la passe 7 ne compte que le trajet de la caméra à la surface. Densité de VilleAtmosphere
// près du sol (0,005 par mètre), à la hauteur moyenne du trajet.
float3 RayMist(float3 light, float3 from, float3 to)
{
    float height = max((from.y + to.y) * 0.5, 0.0);
    float density = 0.005 * exp(-height / 32.0) * (1.0 + 0.5 * exp(-height / 1.4));
    float keep = exp(-density * distance(from, to));
    return light * keep + float3(0.033, 0.035, 0.044) * lerp(0.2, 0.5, saturate(height / 24.0)) * (1.0 - keep);
}

#endif
