// Benchmark MAUS, ville : bibliothèque des matériaux (asphalte mouillé, briques, béton, métal rouillé, verre, néons).
//
// Pour s'en servir : côté C#, VilleMaterialBank.Acquire(load) dans Load, bank.Bind(cmd) avant de dessiner, bank.Dispose() à la fin.
// Côté shader : #include "ville_materials.hlsli", appeler un Mat...() puis PackMaterial() (passe 4) ou KitMirrorColor() et MirrorShade (passe 3).
// Registres t2 à t7 pris ici ; les modules gardent t0 et t1 ; t14 et t15 restent à la route.
// Ce fichier porte ce qui est commun à toutes les matières ; chaque famille a le sien : ville_scans.hlsli (les photographies),
// ville_wet.hlsli (la pluie sur les murs et les objets), ville_walls.hlsli, ville_metals.hlsli et ville_ground.hlsli.
//
// Une matière s'évalue aussi sur un point touché par un rayon (MAUS_RAYS) : les dérivées de l'écran n'y ont pas de sens. Aucune matière
// n'appelle donc ddx, ddy, fwidth ni Sample : elles passent par MatGrad, MatWidth et les lectures Mat...At, qui prennent alors la trace
// du rayon (MatRayFootprint).
// Le sol : les flaques et les rides se lisent seulement par ville_water.hlsli (WaterDepth, PuddleAmount, RippleSlope).
//
// Règles physiques suivies partout :
//   - albédos dans les valeurs mesurées : asphalte de 0,03 à 0,15, béton de 0,20 à 0,40, brique de 0,08 à 0,35 ;
//   - métal = 1 seulement pour du métal nu : la rouille et la peinture ne sont pas du métal ;
//   - la pluie n'ajoute aucune lumière : elle assombrit ce qui est poreux et lisse la surface (S. Lagarde et A. Zanuttini,
//     « Water drop 2 », 2013) ; au-delà d'un certain niveau d'eau, la surface devient celle de l'eau.
//
// Canal « mouillé » du G-buffer, lu par le module des reflets :
//   0 = sec ; autour de 0,3 à 0,6 = film d'eau (reflet flou, le flou vient de la rugosité) ; 1 = eau qui stagne (miroir).
// Sur un mur ou une vitre, ce canal dit la force du reflet de la même façon.
//
// Tout ne dépend que du temps de la scène et de la place dans le monde : rien à garder d'une image à l'autre.
#ifndef MAUS_VILLE_MATERIALS_HLSLI
#define MAUS_VILLE_MATERIALS_HLSLI
#include "ville_common.hlsli"
#include "ville_water.hlsli"

// VilleMaterialBake.cs : RVBA 8 bits, niveaux de détail complets. Les A de MatConcreteMap servent de grand bruit à tous les matériaux.
Texture2D<float4> MatCrackMap : register(t2);       // R faïençage en distance, G longues fissures en distance, BA variations ; 12 m
Texture2D<float4> MatAsphaltMap : register(t3);     // RG normale, B hauteur, A cailloux clairs ; 2 m
Texture2D<float4> MatConcreteMap : register(t4);    // RG normale, B hauteur, A taches en nuages ; 3 m
Texture2D<float4> MatStreetMap : register(t7);      // R creux en rang (0-1), G bords des rapiéçages en distance, B rapiéçages, A usure ; 16 × 580 m

static const float MatAsphaltTile = 2.0;
static const float MatConcreteTile = 3.0;
static const float MatCrackTile = 12.0;
static const float2 MatStreetSize = float2(16.0, 580.0);
static const float MatStreetStartZ = -60.0;
static const float MatRoadHalf = 4.5;   // VilleLayout.RoadHalfWidth : bord de la chaussée, pied de la bordure
static const float MatGutterWidth = 0.3;  // caniveau contre la bordure (m) : VilleCpuGround.GutterWidth
static const float MatSlabSize = 1.2;     // côté d'une dalle du trottoir (m) : VilleCpuGround.SlabSize
static const float MatCrackRange = 0.06;

struct VilleMaterial
{
    float3 Albedo;
    float Roughness;
    float3 Normal;
    float Wet;
    float Metallic;
    float3 Emissive;
};

// Repère de la surface : P en mètres, le long du mur et vers le haut, ou x et z au sol.
struct MatFrame
{
    float3 N;
    float3 Along;
    float3 Up;
    float2 P;
    float3 World;   // point de la pièce, pour la direction de vue
};

MatFrame MatMakeFrame(float3 world, float3 n)
{
    MatFrame f;
    float3 a = abs(n);
    float3 along;
    float3 up;
    if (a.y >= max(a.x, a.z))
    {
        along = float3(1.0, 0.0, 0.0);
        up = float3(0.0, 0.0, 1.0);
        f.P = world.xz;
    }
    else if (a.x >= a.z)
    {
        along = float3(0.0, 0.0, 1.0);
        up = float3(0.0, 1.0, 0.0);
        f.P = world.zy;
    }
    else
    {
        along = float3(1.0, 0.0, 0.0);
        up = float3(0.0, 1.0, 0.0);
        f.P = world.xy;
    }

    f.N = n;
    f.World = world;
    f.Along = normalize(along - n * dot(along, n));
    f.Up = normalize(up - n * dot(up, n));
    return f;
}

// Normale d'une photo ou d'une texture, posée sur la surface : tilt va de -1 à 1, packed de 0 à 1.
float3 MatTiltNormal(MatFrame f, float2 tilt, float strength)
{
    float2 xy = tilt * strength;
    return normalize(f.Along * xy.x + f.Up * xy.y + f.N * sqrt(saturate(1.0 - dot(xy, xy))));
}

float3 MatDetailNormal(MatFrame f, float2 packed, float strength)
{
    return MatTiltNormal(f, packed * 2.0 - 1.0, strength);
}

// Taille d'un pixel au point touché par un rayon, en mètres : posée par le shader des rayons (MAUS_RAYS) avant d'appeler une matière.
static float MatRayFootprint = 0.01;

// Dérivées d'une place sur la surface (mètres par pixel : x et y selon l'écran en x, z et w en y), à prendre hors de toute branche.
float4 MatGrad(float2 p)
{
#ifdef MAUS_RAYS
    return float4(MatRayFootprint, 0.0, 0.0, MatRayFootprint);
#else
    return float4(ddx(p), ddy(p));
#endif
}

// Variation d'une valeur d'un pixel à l'autre. scale : unités de cette valeur par mètre sur la surface.
float MatWidth(float value, float scale)
{
#ifdef MAUS_RAYS
    return MatRayFootprint * scale;
#else
    return fwidth(value);
#endif
}

float2 MatWidth(float2 value, float2 scale)
{
#ifdef MAUS_RAYS
    return MatRayFootprint * scale;
#else
    return fwidth(value);
#endif
}

// Lectures des textures fabriquées, à la place de Sample. scale : coordonnées de texture par mètre.
float4 MatReadMap(Texture2D<float4> map, float2 uv, float texelsPerMetre)
{
#ifdef MAUS_RAYS
    return map.SampleLevel(AnisoWrap, uv, max(log2(max(MatRayFootprint * texelsPerMetre, 1e-6)), 0.0));
#else
    return map.Sample(AnisoWrap, uv);
#endif
}

float4 MatCrackAt(float2 uv, float scale)
{
    return MatReadMap(MatCrackMap, uv, scale * 2048.0);
}

float4 MatAsphaltAt(float2 uv, float scale)
{
    return MatReadMap(MatAsphaltMap, uv, scale * 2048.0);
}

float4 MatConcreteAt(float2 uv, float scale)
{
    return MatReadMap(MatConcreteMap, uv, scale * 1024.0);
}

float4 MatStreetAt(float2 p)
{
    return MatReadMap(MatStreetMap, float2((p.x + MatStreetSize.x * 0.5) / MatStreetSize.x, (p.y - MatStreetStartZ) / MatStreetSize.y), 64.0);
}

// Une ligne fine d'après sa distance (m) : garde son énergie au loin, quand elle devient plus fine qu'un pixel, au lieu de scintiller.
float MatLine(float distanceToLine, float width)
{
    float blur = max(MatWidth(distanceToLine, 1.0), 0.0006);
    return (1.0 - smoothstep(width - blur, width + blur, distanceToLine)) * min(1.0, width / blur);
}

// Taille de la trace d'un pixel, en texels (log2), d'après grad = MatGrad(p). Au loin, le relief devenu trop fin pour être vu devient de
// la rugosité.
float MatFootprint(float4 grad, float texelsPerMetre)
{
    return log2(max(sqrt(max(dot(grad.xy, grad.xy), dot(grad.zw, grad.zw))) * texelsPerMetre, 1e-3));
}

// Reflets stables : la variation de la normale d'un pixel à l'autre s'ajoute à la rugosité (Kaplanyan et Hill, 2016), sinon la route
// scintille. limit : ce que cette variation peut ajouter au plus (en alpha²).
float MatStableRoughnessLimited(float3 n, float roughness, float limit)
{
#ifdef MAUS_RAYS
    return roughness;
#else
    float3 dx = ddx(n);
    float3 dy = ddy(n);
    float variance = 0.25 * (dot(dx, dx) + dot(dy, dy));
    float a = roughness * roughness;
    float a2 = saturate(a * a + min(2.0 * variance, limit));
    return sqrt(sqrt(a2));
#endif
}

float MatStableRoughness(float3 n, float roughness)
{
    return MatStableRoughnessLimited(n, roughness, 0.18);
}

GBufferOut PackMaterial(VilleMaterial m, float3 world)
{
    return PackSurface(m.Albedo, MatStableRoughness(m.Normal, m.Roughness), m.Normal, m.Wet, m.Metallic, m.Emissive, world);
}

// Le sol : sur une flaque, les rides déforment le reflet (le module des reflets relit la normale) au lieu de le flouter ; la variation
// de la normale n'y ajoute donc presque rien à la rugosité, sinon les anneaux effaceraient le miroir. flood : part de flaque (0-1).
GBufferOut MatPackGround(VilleMaterial m, float3 world, float flood)
{
    float roughness = MatStableRoughnessLimited(m.Normal, m.Roughness, lerp(0.18, 0.006, saturate(flood)));
    return PackSurface(m.Albedo, roughness, m.Normal, m.Wet, m.Metallic, m.Emissive, world);
}

// ---------------------------------------------------------------------------------------------------------------
// Le relief : parallaxe à occlusion, ombres propres du relief, normales tirées du relief.
// ---------------------------------------------------------------------------------------------------------------
//
// Chaque matière donne une profondeur sous le plan de la pièce (m, 0 = le plus haut). Le rayon de la caméra descend dans ce relief
// jusqu'à le toucher : nombre de pas selon le nombre de pixels que le décalage traverse (angle et distance), puis deux reprises par
// sécante. Du point touché, un second rayon remonte vers la lumière principale (le lampadaire le plus proche) : ombre propre du
// relief. La normale vient de la pente de cette même profondeur, sur la taille d'un pixel au moins : au loin, elle se moyenne au lieu de
// scintiller. Rien en mode léger, rien dans l'image du sol (caméra symétrique sous y = 0), où la passe 3 n'a pas de quoi le voir.

// Genre de relief (hors du préfixe MAT_, réservé à la table des matières que vérifie VilleShaderTests) : 0 à 9 pour les murs
// (MatWallRelief, ville_walls.hlsli), à partir de 10 pour le sol (MatGroundRelief, ville_ground.hlsli).
#define RELIEF_KIND_BRICK 0
#define RELIEF_KIND_WALL 1
#define RELIEF_KIND_TILE 2
#define RELIEF_KIND_ASPHALT 10
#define RELIEF_KIND_SLAB 11
#define RELIEF_KIND_CURB 12

static const float MatReliefMaxSteps = 64.0;
static const float MatShadowSteps = 16.0;

// Lampadaires (VilleLayout, vérifié par VilleMateriauxTests) : un tous les 13 m, côté x négatif pour k pair, tête à 6,4 m au-dessus de la
// chaussée ; un mât qui tomberait dans une rue transversale recule au trottoir du coin.
static const float MatLampFirstZ = -60.0;
static const float MatLampStep = 13.0;
static const float MatLampX = 3.7;
static const float MatLampHeight = 6.4;
static const float2 MatLampCrossings = float2(168.0, 340.0);
static const float MatLampCrossShift = 4.9;
static const float MatLampCrossBack = 5.7;

float3 MatLampHead(float k)
{
    float z = MatLampFirstZ + k * MatLampStep;
    float c = abs(z - MatLampCrossings.x) < abs(z - MatLampCrossings.y) ? MatLampCrossings.x : MatLampCrossings.y;
    z = abs(z - c) < MatLampCrossShift ? c + (z < c ? -MatLampCrossBack : MatLampCrossBack) : z;
    return float3((fmod(k, 2.0) < 0.5 ? -1.0 : 1.0) * MatLampX, MatLampHeight, z);
}

// Lumière principale d'un point : le lampadaire le plus proche parmi trois. w = poids de son ombre, qui s'éteint avec sa portée (dans la
// ruelle, rien : ce n'est plus lui qui éclaire).
float4 MatMainLight(float3 world)
{
    float k = clamp(round((world.z - MatLampFirstZ) / MatLampStep), 1.0, 43.0);
    float3 best = MatLampHead(k);
    float3 a = MatLampHead(k - 1.0);
    float3 b = MatLampHead(k + 1.0);
    float3 d = world - best;
    best = dot(world - a, world - a) < dot(d, d) ? a : best;
    d = world - best;
    best = dot(world - b, world - b) < dot(d, d) ? b : best;
    float3 toLight = best - world;
    float distance = length(toLight);
    return float4(toLight / max(distance, 1e-3), saturate(1.4 - distance / 16.0) * step(world.x, 8.2));
}

float MatLodFor(float pixel, float texel)
{
    return max(log2(max(pixel, 1e-6) / texel), 0.0);
}

// Profondeur d'une matière sous le plan de sa pièce (m) ; définie plus bas, quand les murs et le sol sont connus.
float MatReliefDepth(int kind, float2 p, float pixel, float4 k);

struct MatRelief
{
    float2 P;           // place vue, décalée par le relief (m, repère de la surface)
    float2 Shift;       // décalage depuis la place de la pièce (m)
    float Depth;        // profondeur du point vu (m)
    float Shadow;       // 1 éclairé par la lumière principale, 0 dans l'ombre du relief
    float2 Slope;       // pente de la profondeur (le long, vers le haut), sur la taille d'un pixel au moins
    float Detail;       // 1 de près, 0 quand le relief est plus fin qu'un pixel
    float Pixel;        // taille d'un pixel sur la surface (m)
};

// fade : part du relief à garder (0 sous une flaque, par exemple), déjà connue avant la marche.
MatRelief MatParallax(int kind, MatFrame f, float3 world, float maxDepth, float4 k, float fade)
{
    MatRelief r;
    float4 grad = MatGrad(f.P);
    float lx = length(grad.xy);
    float ly = length(grad.zw);
    r.P = f.P;
    r.Shift = 0.0;
    r.Depth = 0.0;
    r.Shadow = 1.0;
    r.Slope = 0.0;
    r.Pixel = sqrt(max(lx * ly, 1e-12));
    r.Detail = 0.0;
#if !defined(MAUS_LIGHT) && !defined(MAUS_RAYS)
    r.Detail = saturate(1.6 - r.Pixel / 0.009) * step(0.0, CameraPos.y) * saturate(fade);
    [branch]
    if (r.Detail > 0.0)
    {
        float3 v = world - CameraPos;
        v /= max(length(v), 1e-4);
        float3 t = float3(dot(v, f.Along), dot(v, f.Up), dot(v, f.N));
        float2 slope = t.xy / max(-t.z, 0.07);
        float spanned = maxDepth * length(slope) / max(max(lx, ly), 1e-6);
        float march = saturate((spanned - 0.4) / 0.8);
        float2 p = f.P;
        float surface = MatReliefDepth(kind, p, r.Pixel, k);
        float d = 0.0;
        [branch]
        if (march > 0.0)
        {
            // Nombre de pas : trois par pixel traversé, entre 12 et 64.
            float steps = clamp(ceil(spanned * 3.0), 12.0, MatReliefMaxSteps);
            float stepDepth = maxDepth / steps;
            float2 stepP = slope * stepDepth;
            float2 prevP = p;
            float prevD = 0.0;
            float prevSurface = surface;
            [loop]
            for (float i = 0.0; i < steps && surface > d; i += 1.0)
            {
                prevP = p;
                prevD = d;
                prevSurface = surface;
                p += stepP;
                d += stepDepth;
                surface = MatReliefDepth(kind, p, r.Pixel, k);
            }

            // Deux reprises par sécante entre le dernier pas au-dessus et le premier en dessous.
            float2 aP = prevP;
            float aD = prevD;
            float aGap = prevSurface - prevD;
            float2 bP = p;
            float bD = d;
            float bGap = surface - d;
            [unroll]
            for (int j = 0; j < 2; j++)
            {
                float w = saturate(aGap / max(aGap - bGap, 1e-6));
                float2 mP = lerp(aP, bP, w);
                float mD = lerp(aD, bD, w);
                float mGap = MatReliefDepth(kind, mP, r.Pixel, k) - mD;
                if (mGap > 0.0)
                {
                    aP = mP;
                    aD = mD;
                    aGap = mGap;
                }
                else
                {
                    bP = mP;
                    bD = mD;
                    bGap = mGap;
                }
            }

            float w = saturate(aGap / max(aGap - bGap, 1e-6));
            p = lerp(f.P, lerp(aP, bP, w), march);
            surface = lerp(surface, lerp(aD, bD, w), march);
        }

        r.P = p;
        r.Shift = p - f.P;
        r.Depth = surface;

        // Pente du relief au point vu, sur un pixel au moins.
        float e = max(r.Pixel, 0.0012);
        float sx = MatReliefDepth(kind, p + float2(e, 0.0), r.Pixel, k) - MatReliefDepth(kind, p - float2(e, 0.0), r.Pixel, k);
        float sy = MatReliefDepth(kind, p + float2(0.0, e), r.Pixel, k) - MatReliefDepth(kind, p - float2(0.0, e), r.Pixel, k);
        r.Slope = float2(sx, sy) / (2.0 * e) * r.Detail;

        // Ombre propre : du point vu vers le lampadaire le plus proche, jusqu'au plan de la pièce. Douce, d'après la hauteur qui dépasse.
        float4 light = MatMainLight(world);
        float3 lt = float3(dot(light.xyz, f.Along), dot(light.xyz, f.Up), dot(light.xyz, f.N));
        [branch]
        if (lt.z > 0.03 && light.w > 0.0 && surface > 0.0003)
        {
            float2 toward = lt.xy / lt.z;
            toward *= min(1.0, 6.0 / max(length(toward), 1e-4));
            float blocked = 0.0;
            [loop]
            for (float s = 1.0; s <= MatShadowSteps; s += 1.0)
            {
                float rise = surface * s / MatShadowSteps;
                float ray = surface - rise;
                float above = ray - MatReliefDepth(kind, p + toward * rise, r.Pixel, k);
                blocked = max(blocked, saturate(above / (maxDepth * 0.12)) * (1.0 - 0.6 * s / MatShadowSteps));
            }

            r.Shadow = 1.0 - blocked * light.w * r.Detail;
        }
    }
#endif
    return r;
}

// Le repère et la place suivent le point vu.
void MatApplyRelief(inout MatFrame f, inout float3 world, MatRelief r)
{
    f.P = r.P;
    world += f.Along * r.Shift.x + f.Up * r.Shift.y;
}

// Normale de la pièce et pente du relief : la pente l'emporte de près, la normale des textures reste au loin.
float3 MatReliefNormal(MatFrame f, MatRelief r, float3 textured)
{
    float3 relief = normalize(f.N + f.Along * r.Slope.x + f.Up * r.Slope.y);
    return normalize(lerp(textured, relief, r.Detail));
}

// Ce que le relief garde de lumière diffuse : ombre propre et fond des creux. depthScale : profondeur d'un creux franc (m).
void MatReliefShade(inout VilleMaterial m, MatRelief r, float depthScale, float strength)
{
    float cavity = saturate(r.Depth / depthScale);
    m.Albedo *= lerp(1.0, r.Shadow * (1.0 - 0.45 * cavity * cavity), strength * r.Detail);
}

// Normales à d'autres échelles : l'ondulation d'un mur sur quelques mètres (lue surtout dans les reflets), le grain fin, qui s'efface quand
// il devient plus fin qu'un pixel.
float3 MatLayerNormal(float3 n, MatFrame f, float2 packed, float strength)
{
    float2 xy = (packed * 2.0 - 1.0) * strength;
    return normalize(n + f.Along * xy.x + f.Up * xy.y);
}

float MatFineSeen(float pixel, float size)
{
    return saturate(1.5 - pixel / size);
}

// ---------------------------------------------------------------------------------------------------------------
// La pluie sur une surface.
// ---------------------------------------------------------------------------------------------------------------

// Humide : l'eau remplit les pores (plus sombre) et couvre le relief (plus lisse). porosity : 0 = verre, peinture ; 1 = brique, béton.
void MatDampen(inout VilleMaterial m, float wet, float porosity, float filmRoughness)
{
    wet = saturate(wet);
    float absorbed = lerp(1.0, 0.42, saturate(porosity) * (1.0 - m.Metallic));
    m.Albedo *= lerp(1.0, absorbed, wet);
    m.Roughness = lerp(m.Roughness, min(m.Roughness, filmRoughness), wet);
    m.Wet = max(m.Wet, wet * (1.0 - filmRoughness) * 0.7);
}

// Sous l'eau : la surface visible est celle de l'eau, très lisse, avec sa propre normale ; l'albédo reste vu à travers.
void MatFlood(inout VilleMaterial m, float flood, float3 waterNormal)
{
    flood = saturate(flood);
    m.Normal = normalize(lerp(m.Normal, waterNormal, flood));
    m.Roughness = lerp(m.Roughness, 0.07, flood);
    m.Metallic *= 1.0 - flood;
    m.Albedo *= lerp(1.0, 0.8, flood);
    m.Wet = max(m.Wet, flood);
}

#include "ville_scans.hlsli"
#include "ville_wet.hlsli"
#include "ville_walls.hlsli"
#include "ville_metals.hlsli"
#include "ville_ground.hlsli"

float MatReliefDepth(int kind, float2 p, float pixel, float4 k)
{
    if (kind < 10)
    {
        return MatWallRelief(kind, p, pixel, k);
    }

    return MatGroundRelief(kind, p, pixel, k);
}

// ---------------------------------------------------------------------------------------------------------------
// Le verre et les néons.
// ---------------------------------------------------------------------------------------------------------------

// behind : lumière qui vient de l'intérieur (déjà calculée par le module). La vitre la filtre et lui ajoute ce que la pluie y dessine.
VilleMaterial MatGlass(float3 world, float3 n, float seed, float3 behind, float time)
{
    MatFrame f = MatMakeFrame(world, n);
    float2 p = f.P + MatSalt(seed);
    float3 drops = MatDropLayer(p, time, 0.045, 1.0);
#ifndef MAUS_LIGHT
    float3 small = MatDropLayer(p + 0.37, time * 0.6, 0.021, 2.0);
    drops = float3(drops.xy + small.xy * (1.0 - drops.z), saturate(drops.z + small.z));
#endif
    float dust = MatConcreteAt(f.P / 2.3, 1.0 / 2.3).a;
    float3 v = normalize(CameraPos - world);
    float facing = saturate(dot(v, n));
    float fresnel = 0.04 + 0.96 * pow(1.0 - facing, 5.0);

    VilleMaterial m;
    m.Albedo = float3(0.01, 0.012, 0.012) + 0.03 * dust;
    m.Roughness = lerp(0.05, 0.14, dust * dust) * (1.0 - drops.z * 0.7);
    // Vue en rasant, une goutte bombée renverrait le trottoir sombre au lieu de la rue claire que reflète la vitre autour : des points
    // noirs, comme de la saleté. Sa pente y compte moins ; elle reste visible par sa lentille et sa brillance.
    m.Normal = normalize(f.N + (f.Along * drops.x + f.Up * drops.y) * Weather.x * lerp(0.3, 1.0, facing));
    m.Wet = lerp(0.75, 0.55, drops.z);
    m.Metallic = 0.0;

    // Une goutte est une petite lentille : elle retourne l'image et en ramasse la lumière au centre, clair, avec un fin bord sombre où
    // elle renvoie la rue. Elle garde l'énergie de ce qu'il y a derrière : jamais une tache noire devant une boutique éclairée.
    float rim = saturate(length(drops.xy) / 0.3);
    float3 lens = lerp(behind * 1.1 + Luminance(behind) * 0.12, behind * 0.62, rim * rim);
    float3 through = lerp(behind, lens, drops.z);
    m.Emissive = through * float3(0.86, 0.9, 0.88) * (1.0 - fresnel);
    return m;
}

// Lumière d'un tube, d'après la distance à son axe (0 = axe, 1 = bord du verre) : gaz coloré, cœur presque blanc.
float3 MatNeonRadiance(float3 color, float power, float distance01)
{
    float inside = saturate(1.0 - distance01 * distance01);
    float core = inside * inside * inside;
    float3 gas = pow(max(color, 1e-3), 1.3);
    return power * (gas * (0.5 + 0.5 * inside) + (gas * 0.5 + 0.5) * 0.3 * core);
}

// Un tube de néon. across : direction de la surface en travers du tube ; distance01 : voir MatNeonRadiance ; lit : 0 éteint, 1 allumé.
// Éteint, il reste un tube de verre teinté ou poudré de blanc, poussiéreux, qui ne rend que la lumière qu'il reçoit.
VilleMaterial MatNeon(float3 n, float3 across, float distance01, float3 color, float power, float lit)
{
    VilleMaterial m;
    m.Albedo = lerp(float3(0.16, 0.16, 0.17), saturate(color) * 0.28 + 0.07, 0.5);
    m.Roughness = 0.12;
    m.Normal = normalize(n + across * distance01 * 0.9);
    m.Wet = 0.5 * Weather.y;
    m.Metallic = 0.0;
    m.Emissive = MatNeonRadiance(color, power, distance01) * lit;
    return m;
}

#endif
