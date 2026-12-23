// Benchmark MAUS, ville : bibliothèque des matériaux (asphalte mouillé, briques, béton, métal rouillé, verre, néons).
//
// Pour s'en servir : côté C#, VilleMaterialBank.Acquire(load) dans Load, bank.Bind(cmd) avant de dessiner, bank.Dispose() à la fin.
// Côté shader : #include "ville_materials.hlsli", appeler un Mat...() puis PackMaterial() (passe 4) ou KitMirrorColor() et MirrorShade (passe 3).
// Registres t2 à t7 pris ici ; les modules gardent t0 et t1 ; t14 et t15 restent à la route.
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
Texture2D<float4> MatBrickMap : register(t5);       // RG normale, B hauteur (joints sous 0,45), A teinte de chaque brique ; 3,6 m
Texture2D<float4> MatRustMap : register(t6);        // RG normale, B écailles, A ordre d'apparition de la rouille ; 1,5 m
Texture2D<float4> MatStreetMap : register(t7);      // R creux en rang (0-1), G bords des rapiéçages en distance, B rapiéçages, A usure ; 16 × 580 m

static const float MatAsphaltTile = 2.0;
static const float MatConcreteTile = 3.0;
static const float MatBrickTile = 3.6;
static const float MatRustTile = 1.5;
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

float3 MatDetailNormal(MatFrame f, float2 packed, float strength)
{
    float2 xy = (packed * 2.0 - 1.0) * strength;
    return normalize(f.Along * xy.x + f.Up * xy.y + f.N * sqrt(saturate(1.0 - dot(xy, xy))));
}

// Une ligne fine d'après sa distance : garde son énergie au loin, quand elle devient plus fine qu'un pixel, au lieu de scintiller.
float MatLine(float distanceToLine, float width)
{
    float blur = max(fwidth(distanceToLine), 0.0006);
    return (1.0 - smoothstep(width - blur, width + blur, distanceToLine)) * min(1.0, width / blur);
}

// Taille de la trace d'un pixel, en texels de la texture (log2). Au loin, le relief devenu trop fin pour être vu devient de la rugosité.
float MatFootprint(float2 uv, float texels)
{
    float2 dx = ddx(uv) * texels;
    float2 dy = ddy(uv) * texels;
    return 0.5 * log2(max(max(dot(dx, dx), dot(dy, dy)), 1e-6));
}

// Reflets stables : la variation de la normale d'un pixel à l'autre s'ajoute à la rugosité (Kaplanyan et Hill, 2016), sinon la route
// scintille. limit : ce que cette variation peut ajouter au plus (en alpha²).
float MatStableRoughnessLimited(float3 n, float roughness, float limit)
{
    float3 dx = ddx(n);
    float3 dy = ddy(n);
    float variance = 0.25 * (dot(dx, dx) + dot(dy, dy));
    float a = roughness * roughness;
    float a2 = saturate(a * a + min(2.0 * variance, limit));
    return sqrt(sqrt(a2));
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

// Genre de relief (hors du préfixe MAT_, réservé à la table des matières que vérifie VilleShaderTests).
#define RELIEF_KIND_BRICK 0
#define RELIEF_KIND_WALL 1
#define RELIEF_KIND_TILE 2
#define RELIEF_KIND_ASPHALT 3
#define RELIEF_KIND_SLAB 4
#define RELIEF_KIND_CURB 5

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

// Nid-de-poule : x = profondeur (m), y = hauteur d'eau au fond (m). Un sur six cases de 6 m environ, sur la chaussée seulement ; bord cassé,
// ovale tiré, paroi raide. Le disque d'influence, plus la portée du décalage, reste dans sa case.
float2 MatPothole(float2 p)
{
    float2 cell = floor(p / 6.0);
    float3 h = Hash33(float3(cell, 77.0));
    float3 h2 = Hash33(float3(cell, 78.0));
    float2 center = (cell + 0.2 + 0.6 * h.xy) * 6.0;
    float present = step(0.83, h2.x) * step(abs(center.x), 3.6) * step(MatStreetStartZ + 2.0, center.y);
    float2 d = (p - center) * float2(1.0, lerp(0.65, 1.5, h2.z));
    float r = length(d);
    float angle = atan2(d.y, d.x);
    float radius = lerp(0.16, 0.48, h.z) * (1.0 + 0.16 * sin(angle * 3.0 + h2.y * TAU) + 0.08 * sin(angle * 7.0 + h.x * TAU) + 0.04 * sin(angle * 13.0 + h.y * 9.0));
    float wall = smoothstep(radius, radius - 0.03, r) * present;
    float deep = lerp(0.02, 0.045, frac(h2.y * 7.3));
    // Le fond garde de l'eau sous la pluie, plus ou moins selon le trou : la surface de l'eau reste sous le bord.
    float water = deep * lerp(0.35, 0.85, frac(h.z * 5.1)) * Weather.y;
    return float2(wall * deep, water * present);
}

// Vrai si un nid-de-poule peut se montrer dans la portée du décalage autour de p (reach, en mètres).
float MatPotholeNear(float2 p, float reach)
{
    float2 cell = floor(p / 6.0);
    float3 h = Hash33(float3(cell, 77.0));
    float3 h2 = Hash33(float3(cell, 78.0));
    float2 center = (cell + 0.2 + 0.6 * h.xy) * 6.0;
    float present = step(0.83, h2.x) * step(abs(center.x), 3.6) * step(MatStreetStartZ + 2.0, center.y);
    return present * step(length(p - center), 0.9 + reach);
}

// Éclat d'une brique près de son arête, 0-1 : d'après un bruit fin, plus nombreux sur une brique sur trois. local : place dans la brique
// (-0,5 à 0,5) ; r : tirage de la brique.
float MatBrickChip(float2 p, float2 local, float3 r, float pixel, float seed)
{
    float edge = min((0.5 - abs(local.x)) * 0.225, (0.5 - abs(local.y)) * 0.075);
    float noise = MatConcreteMap.SampleLevel(AnisoWrap, p / 0.53 + seed * 0.31, MatLodFor(pixel, 0.53 / 1024.0)).b;
    float reach = lerp(0.008, 0.022, step(0.66, frac(r.x * 7.31)));
    return smoothstep(lerp(0.6, 0.45, step(0.66, frac(r.x * 7.31))), 0.75, 1.0 - noise) * saturate(1.0 - edge / reach);
}

// Brique sous p : x, y = place dans la brique (-0,5 à 0,5), z = rang, w = colonne. uv : coordonnées de MatBrickMap.
float4 MatBrickCell(float2 uv)
{
    float row = uv.y * 48.0;
    float course = floor(row);
    float shifted = uv.x * 16.0 + abs(fmod(course, 2.0)) * 0.5;
    return float4(frac(shifted) - 0.5, frac(row) - 0.5, course, floor(shifted));
}

// Briques : joints creusés d'un centimètre, briques qui avancent, reculent et penchent de quelques millimètres, faces bombées ou creusées
// à la cuisson, arêtes écornées. k.xy = décalage de la texture, k.z = tirage de l'immeuble.
float MatBrickDepth(float2 p, float pixel, float4 k)
{
    float2 uv = p / MatBrickTile + k.xy;
    float lod = MatLodFor(pixel, MatBrickTile / 2048.0);
    float h = MatBrickMap.SampleLevel(AnisoWrap, uv, lod).b;
    float face = saturate((h - 0.42) / 0.2);
    float4 cell = MatBrickCell(uv);
    float3 r = Hash33(float3(cell.w, cell.z, k.z));
    float2 local = cell.xy;
    float lean = local.x * (r.y - 0.5) * 0.007 + local.y * (r.z - 0.5) * 0.005 + r.x * r.x * 0.005;
    float warp = (r.z - 0.4) * 0.003 * (1.0 - 4.0 * local.x * local.x);
    float chip = MatBrickChip(p, local, r, pixel, k.z);
    return max(0.95 - h, 0.0) * 0.016 + face * (max(lean + warp, -0.0025) + 0.0025 + chip * 0.008);
}

// Fissures en creux d'un mur : uv de MatCrackMap pour le béton et l'enduit, la même que leur teinte.
float2 MatWallCrackUV(float2 p, float4 k)
{
    return p / 9.0 + k.xy * 0.5 + 0.17;
}

// Béton ou enduit : pores et piqûres, fissures en creux. k.xy = décalage, k.z = taille de la texture (m), k.w = part des fissures.
float MatWallDepth(float2 p, float pixel, float4 k)
{
    float h = MatConcreteMap.SampleLevel(AnisoWrap, p / k.z + k.xy, MatLodFor(pixel, k.z / 1024.0)).b;
    float depth = (1.0 - h) * 0.0035;
    if (k.w > 0.0)
    {
        float4 c = MatCrackMap.SampleLevel(AnisoWrap, MatWallCrackUV(p, k), MatLodFor(pixel, 9.0 / 2048.0));
        float open = (1.0 - c.g) * MatCrackRange;
        float width = max(0.0012 + 0.0025 * c.b, pixel * 0.5);
        float fine = (1.0 - c.r) * MatCrackRange;
        depth += k.w * (saturate(1.0 - open / width) * step(0.001, c.g) * 0.006 + saturate(1.0 - fine / max(0.0007, pixel * 0.5)) * 0.0015);
    }

    return depth;
}

// Carrelage : joints creusés, carreaux bombés sur leur bord, chacun un peu de travers. k.z = tirage.
float MatTileDepth(float2 p, float pixel, float4 k)
{
    float2 q = float2(p.x / 0.2, p.y / 0.065);
    q.x += fmod(floor(q.y), 2.0) * 0.5;
    float2 cell = floor(q);
    float2 c = frac(q) - 0.5;
    float edge = min((0.5 - abs(c.x)) * 0.2, (0.5 - abs(c.y)) * 0.065);
    float3 h = Hash33(float3(cell, k.z));
    float joint = 1.0 - smoothstep(0.0012, 0.003 + pixel, edge);
    float pillow = 1.0 - smoothstep(0.0, 0.008 + pixel, edge);
    return joint * 0.0024 + pillow * pillow * 0.0008 + 0.0006 + dot(c, h.xy - 0.5) * 0.0012 + h.z * 0.0004;
}

// Bitume : granulats qui dépassent du liant, fissures ouvertes, nids-de-poule avec leur eau. k.x = part du second grain, k.y = un nid
// est à portée, k.z = part des longues fissures, k.w = part du faïençage.
float MatAsphaltDepth(float2 p, float pixel, float4 k)
{
    float2 uv = p / MatAsphaltTile;
    float lod = MatLodFor(pixel, MatAsphaltTile / 2048.0);
    float hA = MatAsphaltMap.SampleLevel(AnisoWrap, uv, lod).b;
    float hB = MatAsphaltMap.SampleLevel(AnisoWrap, float2(uv.y, -uv.x) * 0.83 + 0.29, lod).b;
    float depth = (0.88 - lerp(hA, hB, k.x)) * 0.008;
    if (k.z + k.w > 0.0)
    {
        float4 c = MatCrackMap.SampleLevel(AnisoWrap, p / MatCrackTile, MatLodFor(pixel, MatCrackTile / 2048.0));
        float open = (1.0 - c.g) * MatCrackRange;
        float fine = (1.0 - c.r) * MatCrackRange;
        depth += k.z * saturate(1.0 - open / max(0.003 + 0.005 * c.b, pixel * 0.5)) * step(0.001, c.g) * 0.009;
        depth += k.w * saturate(1.0 - fine / max(0.0015 + 0.003 * c.a, pixel * 0.5)) * 0.004;
    }

    if (k.y > 0.0)
    {
        float2 hole = MatPothole(p);
        float ground = max(depth, hole.x + depth * 1.6);
        depth = hole.y > 0.0 ? min(ground, max(hole.x - hole.y, depth)) : ground;
    }

    return depth;
}

// Gravillons du béton mis à nu par les pas : x = hauteur des cailloux (0-1), y = part où la peau de ciment est partie. Plus au milieu
// d'une dalle et par plaques ; r = tirage de la dalle.
float2 MatSlabStones(float2 p, float2 f, float3 r, float pixel)
{
    float stones = MatAsphaltMap.SampleLevel(AnisoWrap, (p + r.yx * 5.0) / 0.7, MatLodFor(pixel, 0.7 / 2048.0)).b;
    float patches = MatConcreteMap.SampleLevel(AnisoWrap, p / 2.3 + r.zx, MatLodFor(pixel, 2.3 / 1024.0)).a;
    float middle = 1.0 - smoothstep(0.25, 0.5, max(abs(f.x - 0.5), abs(f.y - 0.5)));
    return float2(stones, saturate(smoothstep(0.35, 0.75, patches) * 0.8 + middle * 0.35) * lerp(0.4, 1.0, r.z));
}

// Arêtes écornées d'une dalle : des éclats le long du joint, d'après un bruit fin, plus nombreux sur une dalle sur trois (0-1).
float MatSlabChip(float2 p, float edge, float3 r, float pixel)
{
    float noise = MatConcreteMap.SampleLevel(AnisoWrap, p / 0.41 + r.xy, MatLodFor(pixel, 0.41 / 1024.0)).b;
    float reach = lerp(0.012, 0.035, step(0.66, r.y)) * smoothstep(0.35, 0.7, noise);
    return saturate(1.0 - edge / max(reach, 1e-4)) * smoothstep(0.42, 0.62, noise);
}

// Dalles du trottoir : chacune penchée, plus haute ou plus basse que sa voisine, joint creusé à bord chanfreiné, arêtes écornées,
// pores du béton et gravillons mis à nu.
float MatSlabDepth(float2 p, float pixel, float4 k)
{
    float2 slabs = p / MatSlabSize;
    float2 id = floor(slabs);
    float2 f = frac(slabs);
    float3 r = Hash33(float3(id, 5.0));
    float2 toEdge = min(f, 1.0 - f) * MatSlabSize;
    float edge = min(toEdge.x, toEdge.y);
    float joint = 1.0 - smoothstep(0.003, 0.01 + pixel, edge);
    float lean = dot(f - 0.5, r.xy - 0.5) * 0.012 + r.z * r.z * 0.006;
    float h = MatConcreteMap.SampleLevel(AnisoWrap, (p + r.xy * 3.0) / MatConcreteTile, MatLodFor(pixel, MatConcreteTile / 1024.0)).b;
    float2 stones = MatSlabStones(p, f, r, pixel);
    float chip = MatSlabChip(p, edge, r, pixel);
    return 0.003 + lean + (1.0 - h) * 0.004 + (0.75 - stones.x) * 0.0022 * stones.y + chip * 0.006 + joint * joint * 0.008;
}

// Bordure : pierre piquée, joints entre les blocs de 90 cm, arête du haut écornée (k.x = hauteur de cette arête, négative sans arête).
float MatCurbDepth(float2 p, float pixel, float4 k)
{
    float h = MatConcreteMap.SampleLevel(AnisoWrap, p / 1.1, MatLodFor(pixel, 1.1 / 1024.0)).b;
    float distance = abs(frac(p.x / 0.9) - 0.5) * 0.9;
    float joint = smoothstep(0.441 - pixel, 0.447, distance);
    float depth = (1.0 - h) * 0.004 + joint * 0.007;
    if (k.x > 0.0)
    {
        float below = k.x - p.y;
        float noise = MatConcreteMap.SampleLevel(AnisoWrap, float2(p.x / 0.31, 0.37), MatLodFor(pixel, 0.31 / 1024.0)).a;
        float wear = lerp(0.008, 0.03, smoothstep(0.3, 0.8, noise));
        depth += saturate(1.0 - below / wear) * 0.01 * (0.5 + noise);
    }

    return depth;
}

float MatReliefDepth(int kind, float2 p, float pixel, float4 k)
{
    if (kind == RELIEF_KIND_BRICK)
    {
        return MatBrickDepth(p, pixel, k);
    }
    else if (kind == RELIEF_KIND_WALL)
    {
        return MatWallDepth(p, pixel, k);
    }
    else if (kind == RELIEF_KIND_TILE)
    {
        return MatTileDepth(p, pixel, k);
    }
    else if (kind == RELIEF_KIND_ASPHALT)
    {
        return MatAsphaltDepth(p, pixel, k);
    }
    else if (kind == RELIEF_KIND_SLAB)
    {
        return MatSlabDepth(p, pixel, k);
    }

    return MatCurbDepth(p, pixel, k);
}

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
    float2 gx = ddx(f.P);
    float2 gy = ddy(f.P);
    float lx = length(gx);
    float ly = length(gy);
    r.P = f.P;
    r.Shift = 0.0;
    r.Depth = 0.0;
    r.Shadow = 1.0;
    r.Slope = 0.0;
    r.Pixel = sqrt(max(lx * ly, 1e-12));
    r.Detail = 0.0;
#ifndef MAUS_LIGHT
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

// Gouttes sur une vitre, une tôle, une caisse : x, y = pente de l'eau ; z = masque. Elles glissent par colonnes et laissent une trace derrière elles.
float3 MatDropLayer(float2 p, float time, float cell, float layer)
{
    const float stretch = 2.6;
    float2 q = float2(p.x / cell, p.y / (cell * stretch));
    float column = floor(q.x);
    float3 c = Hash33(float3(column, layer, 41.0));
    q.y += (time * (0.05 + 0.3 * c.x) + c.y * 5.0) / (cell * stretch);
    float2 id = floor(q);
    float2 f = frac(q) - 0.5;
    float3 r = Hash33(float3(id, layer));
    float2 center = float2((r.x - 0.5) * 0.5 + sin(q.y * 4.0 + r.z * TAU) * 0.06, (r.y - 0.5) * 0.5);
    float2 d = (f - center) * float2(1.0, stretch * 0.62);
    // Une case sur quatre environ reste sèche : sa goutte est retirée par le masque, jamais par un rayon nul (smoothstep à bornes égales
    // divise par zéro et peut donner une pente immense, cause probable de points noirs sur les vitres vues en rasant).
    float present = step(0.28, r.x);
    float radius = lerp(0.09, 0.24, r.z);
    float drop = smoothstep(radius, radius * 0.55, length(d)) * present;
    float trail = smoothstep(0.06, 0.012, abs(f.x - center.x)) * smoothstep(center.y, center.y + 0.45, f.y) * present * 0.45;
    float2 slope = d / radius * drop;
    slope.x += (f.x - center.x) * trail * 4.0;
    return float3(slope * 0.42, saturate(drop + trail));
}

// Filets d'eau sur une face verticale, le long d'une coordonnée a du monde (m) : colonnes de 7 cm qui serpentent, une sur deux
// environ, coupées par endroits, chacune avec une perle qui glisse. Plus fins qu'un pixel, ils deviennent une humidité moyenne au lieu
// de scintiller. Rend la part couverte (x) et la pente en travers du filet (y).
float2 MatRivuletColumns(float a, float y, float salt, float time)
{
    float meander = sin(y * 2.3 + a * 1.7) * 0.01 + sin(y * 7.1 + a * 3.3) * 0.003;
    float place = (a + meander) / 0.07 + salt;
    float id = floor(place);
    float f = frac(place) - 0.5;
    float3 r = Hash33(float3(id, salt, 17.0));
    float half0 = lerp(0.07, 0.2, r.y);
    float across = f - (r.z - 0.5) * (0.9 - 2.0 * half0);
    float profile = smoothstep(half0, 0.0, abs(across));
    float speed = 0.35 + r.y * 0.9;
    float run = ValueNoise(float3(id * 3.7, (y + time * speed * 0.35) * 1.6, salt));
    float active = step(0.45, r.x) * smoothstep(0.35, 0.55, run);
    float pulse = frac((y + time * speed) / (0.3 + r.x * 0.5) + r.z * 5.0);
    float bead = pulse * pulse;
    bead *= bead;
    bead *= bead;
    float seen = saturate(1.5 - fwidth(place) * 2.5);
    float cover = profile * active * (0.6 + 0.4 * bead);
    float tilt = (across >= 0.0 ? 1.0 : -1.0) * profile * (1.0 - profile) * 4.0 * active;
    return float2(lerp(0.12, cover, seen), tilt * seen);
}

// Eau fraîche sur une face verticale (mobilier, poteau, caisse, panneau, tôle) : un film brillant partout, des filets qui coulent avec
// leurs perles, un pied plus sombre et plus mouillé jusqu'où la pluie rebondit du sol. Les lectures le long de z et de x se mêlent selon
// la normale : pas de couture sur un poteau rond. porosity : 0 = peinture, plastique, métal ; 1 = béton, rouille épaisse.
void MatFreshWater(inout VilleMaterial m, float3 world, float porosity)
{
    float3 n = m.Normal;
    float wz = n.x * n.x;
    float wx = n.z * n.z;
    float2 riv = (MatRivuletColumns(world.z, world.y, 0.0, Time) * wz + MatRivuletColumns(world.x, world.y, 7.3, Time) * wx) / max(wz + wx, 1e-4);
    float3 tangent = float3(-n.z, 0.0, n.x) * rsqrt(max(n.x * n.x + n.z * n.z, 1e-4));
    float edge = lerp(0.35, 0.85, ValueNoise(float3((world.x + world.z) * 2.1, 0.5, 4.0)));
    float foot = smoothstep(edge, edge * 0.2, world.y) * Weather.y;

    // Perles sur ce qui ne boit pas l'eau : de petites lentilles qui accrochent chaque lampe ; plus fines qu'un pixel, elles s'effacent.
    float a = abs(n.x) >= abs(n.z) ? world.z : world.x;
    float3 beads = MatDropLayer(float2(a, world.y), Time * 0.3, 0.02, 4.0);
    float beaded = saturate(1.5 - fwidth(a) / 0.005) * (1.0 - porosity) * Weather.y;

    // Une peinture ou un plastique mouillés paraissent plus sombres et plus francs : le film d'eau garde une part de la lumière diffuse
    // et lave la poussière ; un filet, plus épais, plus encore.
    float3 deep = lerp(Luminance(m.Albedo).xxx, m.Albedo, 1.25) * 0.82;
    m.Albedo = lerp(m.Albedo, max(deep, 0.0), Weather.y * (1.0 - porosity));
    MatDampen(m, Weather.y * 0.85, porosity, lerp(0.2, 0.34, porosity));
    MatDampen(m, Weather.y * riv.x, porosity, 0.07);
    m.Albedo *= lerp(1.0, 0.72, riv.x * Weather.y * (1.0 - porosity));
    // Le pied, sali par l'eau qui rebondit du trottoir chargée de poussière, et trempé.
    m.Albedo *= lerp(1.0, lerp(0.66, 0.52, porosity), foot);
    m.Roughness = lerp(m.Roughness, min(m.Roughness, 0.14), foot * 0.7);
    m.Normal = normalize(m.Normal + tangent * riv.y * 0.25 + (tangent * beads.x + float3(0.0, beads.y, 0.0)) * beaded * 1.6);
    m.Roughness = lerp(m.Roughness, 0.05, beads.z * beaded);
    // Une perle renvoie surtout le ciel et la rue sombres : un point plus sombre, avec son éclat.
    m.Albedo *= lerp(1.0, 0.7, beads.z * beaded);
    m.Wet = max(m.Wet, Weather.y * (lerp(0.4, 0.3, porosity) + 0.4 * riv.x) + 0.2 * foot);
}

// Tout ce qui regarde vers le haut retient l'eau : à appeler sur n'importe quel objet (rebords, mobilier, toits, enseignes). Une face
// verticale reçoit l'eau fraîche qui ruisselle (MatFreshWater).
void MatRainOnTop(inout VilleMaterial m, float3 world, float porosity)
{
    if (abs(m.Normal.y) < 0.35)
    {
        MatFreshWater(m, world, porosity);
        return;
    }

    float up = saturate((m.Normal.y - 0.25) / 0.6);
    float side = 0.22 + 0.2 * saturate(1.0 - world.y / 2.5);
    MatDampen(m, Weather.y * lerp(side, 1.0, up), porosity, lerp(0.42, 0.2, up));

    // Sur le dessus, une fine couche d'eau qui stagne, par endroits.
    if (up > 0.5)
    {
        float patches = MatConcreteMap.SampleLevel(AnisoWrap, world.xz / 1.7, 2.0).a;
        m.Wet = max(m.Wet, up * Weather.y * smoothstep(0.35, 0.75, patches) * 0.8);
    }
}

// Bandes d'eau qui coulent le long d'un mur : trois tailles de colonnes qui serpentent, avec des renflements qui descendent.
struct MatRunoff
{
    float Film;     // eau qui coule (0-1)
    float Stain;    // trace laissée par des années de coulures (0-1)
    float Tilt;     // pente du filet, en travers
};

MatRunoff MatWallRunoff(float along, float up, float top, float seed, float time)
{
    MatRunoff o;
    o.Film = 0.0;
    o.Stain = 0.0;
    o.Tilt = 0.0;
    float meander = sin(up * 0.83 + along * 0.31) * 0.018 + sin(up * 3.1 + along * 1.7) * 0.004;
#ifdef MAUS_LIGHT
    const int layers = 2;
#else
    const int layers = 3;
#endif
    for (int layer = 0; layer < layers; layer++)
    {
        float width = layer == 0 ? 0.61 : (layer == 1 ? 0.27 : 0.113);
        float place = (along + meander * (1.0 + layer)) / width + layer * 7.3 + seed * 0.37;
        float id = floor(place);
        float f = frac(place) - 0.5;
        float3 r = Hash33(float3(id, seed, layer));
        float half0 = lerp(0.09, 0.3, r.y);
        float center = (r.z - 0.5) * (0.9 - 2.0 * half0);
        float across = f - center;
        float profile = smoothstep(half0, 0.0, abs(across));
        profile *= profile;

        // Chaque filet naît à sa propre hauteur.
        float start = top * lerp(0.2, 1.0, frac(r.z * 7.3));
        float below = smoothstep(start + 0.05, start - 0.6, up);
        float active = step(lerp(0.62, 0.8, layer * 0.5), r.x) * below;

        float speed = 0.7 + r.y * 0.9;
        float spacing = 0.7 + r.x * 0.9;
        float pulse = frac((up + time * speed) / spacing + r.y * 5.0);
        float bead = pulse * pulse * pulse * pulse * pulse * pulse;

        o.Film += profile * active * (0.55 + 0.3 * bead) * (layer == 0 ? 0.6 : 0.8);
        // La trace ancienne part du haut du mur (corniche, couronnement) et s'éteint plus ou moins bas : jamais deux fois la même.
        float fromTop = top - lerp(0.05, 0.9, frac(r.x * 5.3)) - up;
        float reach = lerp(0.6, 4.5, frac(r.y * 3.7));
        float trace = step(0.0, fromTop) * saturate(1.0 - fromTop / reach);
        o.Stain += profile * trace * sqrt(trace) * step(0.45, r.x) * (layer == 0 ? 0.55 : 0.35);
        o.Tilt += active * profile * (1.0 - profile) * 4.0 * (across >= 0.0 ? 1.0 : -1.0);
    }

    o.Film = saturate(o.Film);
    o.Stain = saturate(o.Stain);
    return o;
}

// Un mur sous la pluie : humide partout, plus bas où ça éclabousse, abîmé par les coulures anciennes, parcouru par les bandes d'eau.
// top : hauteur du mur ; dirt : saleté (0-1). Reprend le grand bruit pour que rien ne soit uniforme.
void MatRainOnWall(inout VilleMaterial m, MatFrame f, float3 world, float top, float seed, float porosity, float dirt)
{
    float time = Time;
    float large = MatConcreteMap.Sample(AnisoWrap, f.P / 19.0 + seed * 0.13).a;
    // Pied du mur : la pluie qui rebondit du trottoir le trempe jusqu'à 45 cm à 1,1 m selon l'endroit, bord irrégulier.
    float splashTop = lerp(0.45, 1.1, MatConcreteMap.Sample(AnisoWrap, float2(f.P.x / 2.7, 0.3) + seed * 0.21).a);
    float splash = smoothstep(splashTop, splashTop * 0.15, world.y) * (0.7 + 0.3 * large);
    float damp = saturate(0.45 + 0.4 * large * large + splash);

    MatRunoff run = MatWallRunoff(f.P.x, world.y, top, seed, time);

    // La trace : plus sombre, et jamais plus sale qu'elle ne l'est vraiment.
    float grime = saturate(run.Stain * (0.45 + 0.55 * large) * (0.35 + dirt));
    m.Albedo *= lerp(1.0, 0.56, grime);
    m.Albedo *= lerp(1.0, float3(0.6, 0.58, 0.55), splash * 0.85);

    // Coulures fraîches : l'eau qui court assombrit encore ce qu'elle mouille et brille, lisse, dans la lumière des enseignes.
    MatDampen(m, Weather.y * damp, porosity, lerp(0.34, 0.22, splash));
    MatDampen(m, Weather.y * run.Film * 0.65, porosity, 0.14);
    m.Normal = normalize(m.Normal + f.Along * run.Tilt * 0.35);
    m.Wet = max(m.Wet, Weather.y * (run.Film * 0.65 + splash * 0.25));
}

// La pluie selon l'orientation : ce qui regarde vers le haut retient l'eau, ce qui regarde vers le bas reste presque sec, un mur ruisselle.
void MatRainOnFace(inout VilleMaterial m, MatFrame f, float3 world, float top, float seed, float porosity, float dirt)
{
    if (f.N.y > 0.5)
    {
        MatRainOnTop(m, world, porosity);
    }
    else if (f.N.y < -0.5)
    {
        MatDampen(m, Weather.y * 0.15, porosity, 0.6);
    }
    else
    {
        MatRainOnWall(m, f, world, top, seed, porosity, dirt);
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Les coulures sous les baies.
// ---------------------------------------------------------------------------------------------------------------

// Grille des baies d'une façade, telle que VilleBuildings la donne à ses pièces (même codage que la façade peinte de ville_buildings.hlsl) :
// trim = pas, hauteur d'étage, travées × 10 + rez-de-chaussée ; extra.x = origine le long du mur (+10 000 si le sens est inverse) ;
// |extra.y| = 100 + largeur × 10 + hauteur / 10. Un extra.y négatif donne la grille seule, sans peindre de baies.
struct MatOpenings
{
    float Pitch;
    float FloorHeight;
    float Ground;
    float Bays;
    float Origin;
    float Direction;
    float Width;
    float Height;
    float Sill;
};

// Faux si la pièce ne porte pas de grille.
bool MatReadOpenings(float3 trim, float2 extra, out MatOpenings g)
{
    float code = abs(extra.y) - 100.0;
    float wi = floor(code + 0.001);
    g.Pitch = abs(trim.r);
    g.FloorHeight = trim.g;
    g.Bays = floor(trim.b / 10.0 + 0.001);
    g.Ground = trim.b - g.Bays * 10.0;
    g.Width = wi / 10.0;
    g.Height = round((code - wi) * 100.0) / 10.0;
    g.Origin = extra.x > 5000.0 ? extra.x - 10000.0 : extra.x;
    g.Direction = extra.x > 5000.0 ? -1.0 : 1.0;
    g.Sill = max(0.25, (g.FloorHeight - g.Height) * 0.6);
    return code > 0.5 && g.Pitch > 0.5 && g.FloorHeight > 1.5 && g.Width > 0.05;
}

// Une coulure : part de x0 sous l'appui, serpente, s'élargit en descendant et s'éteint avec un bout irrégulier. pixel : taille d'un pixel
// le long du mur ; une coulure plus fine qu'un pixel garde son poids au lieu de scintiller.
float MatDrip(float x, float below, float x0, float width, float reach, float seed, float pixel)
{
    float wobble = sin(below * 5.3 + seed * 37.0) * 0.012 * below + sin(below * 17.0 + seed * 11.0) * 0.004;
    float w = width * (1.0 + below * 0.45);
    float seen = max(w, pixel);
    float profile = smoothstep(seen, seen * 0.25, abs(x - x0 - wobble)) * (w / seen);
    float tip = reach * (0.85 + 0.15 * sin(seed * 91.0 + x * 40.0));
    float fade = saturate(1.0 - below / max(tip, 0.01)) * step(0.0, below);
    return profile * fade * sqrt(fade);
}

// Coulures de saleté sous chaque appui de fenêtre : aux deux coins surtout, quelques filets au milieu, un voile juste sous l'appui ;
// longueur, force et nombre tirés par fenêtre, donc jamais deux fois pareilles. Grisâtres, plus sombres, mouillées quand il pleut :
// l'eau suit les mêmes chemins. top : haut de la façade ; dirt : saleté de l'immeuble (0-1).
float MatOpeningGrime(float a, float y, MatOpenings g, float seed, float top, float pixel)
{
    float s = (a - g.Origin) * g.Direction / g.Pitch;
    float j = floor(s);
    float x = (s - j - 0.5) * g.Pitch;
    float inBays = g.Bays > 0.0 ? step(0.0, j) * step(j, g.Bays - 1.0) : 1.0;
    float half0 = g.Width * 0.5 + 0.035;

    float grime = 0.0;
    float k0 = ceil((y - g.Ground - g.Sill) / g.FloorHeight);
    [unroll]
    for (int i = 0; i < 2; i++)
    {
        float k = k0 + i;
        float sill = g.Ground + k * g.FloorHeight + g.Sill;
        float below = sill - y;
        float exists = step(0.0, k) * step(sill + g.Height, top - 0.6);
        float3 h = Hash33(float3(seed, k * 17.0 + 3.0, j * 29.0 + 5.0));
        float3 h2 = Hash33(float3(seed + 7.0, k * 13.0 + 1.0, j * 31.0 + 9.0));
        float strength = lerp(0.12, 1.0, h.x * h.x);
        float reach = g.FloorHeight * lerp(0.2, 1.6, h.y * h.y);

        float d = MatDrip(x, below, -half0 + (h2.x - 0.5) * 0.05, lerp(0.018, 0.05, h2.y), reach * lerp(0.5, 1.2, h2.z), h.z, pixel) * step(0.2, h2.z);
        d += MatDrip(x, below, half0 + (h2.y - 0.5) * 0.05, lerp(0.018, 0.05, h2.z), reach * lerp(0.5, 1.2, h2.x), h.y, pixel) * step(0.25, h2.x);
        [unroll]
        for (int q = 0; q < 3; q++)
        {
            float3 r = Hash33(float3(seed + q * 3.1, k * 7.0 + q, j * 5.0 + 2.0));
            d += MatDrip(x, below, (r.x - 0.5) * g.Width * 0.9, lerp(0.008, 0.028, r.y), reach * lerp(0.15, 0.85, r.z), r.x + q, pixel) * step(0.4, r.z) * lerp(0.35, 0.9, r.y);
        }

        // Voile sous l'appui, sur sa largeur : plus ou moins haut.
        float wash = smoothstep(half0 + 0.03, half0 - 0.06, abs(x)) * exp(-max(below, 0.0) / lerp(0.05, 0.3, h2.x)) * step(0.0, below) * lerp(0.25, 0.7, h.z);
        grime += (d + wash) * strength * exists;
    }

    return grime * inBays;
}

void MatOpeningStreaks(inout VilleMaterial m, float3 world, float3 n, MatOpenings g, float seed, float top, float dirt)
{
    bool facesX = abs(n.x) >= abs(n.z);
    float a = facesX ? world.z : world.x;
    float pixel = max(fwidth(a), 1e-4);
    float mottle = MatConcreteMap.SampleLevel(AnisoWrap, float2(a / 0.7, world.y / 2.3) + seed * 0.07, 3.0).a;
    float scale = lerp(0.5, 1.3, mottle) * (1.2 + 2.0 * dirt);
    float raw = MatOpeningGrime(a, world.y, g, seed, top, pixel);
    float grime = saturate(raw * scale);

#ifndef MAUS_LIGHT
    // Épaisseur : une coulure ancienne est un dépôt de suie et de calcaire, à peine en relief (1 mm au plus), qui accroche la lumière
    // rasante sur son bord. Pente lue sur 3 mm ou un pixel.
    [branch]
    if (raw > 0.001 && pixel < 0.01)
    {
        float e = max(pixel, 0.003);
        float ga = saturate(MatOpeningGrime(a + e, world.y, g, seed, top, pixel) * scale) - grime;
        float gy = saturate(MatOpeningGrime(a, world.y + e, g, seed, top, pixel) * scale) - grime;
        float3 along = facesX ? float3(0.0, 0.0, 1.0) : float3(1.0, 0.0, 0.0);
        along = normalize(along - n * dot(along, n));
        float fade = saturate(2.0 - pixel / 0.005);
        m.Normal = normalize(m.Normal - (along * ga + float3(0.0, gy, 0.0)) / e * 0.001 * fade);
    }
#endif

    float3 grey = Luminance(m.Albedo) * float3(0.9, 0.91, 0.93);
    m.Albedo = lerp(m.Albedo, lerp(m.Albedo, grey, 0.5) * 0.45, grime);
    m.Roughness = lerp(m.Roughness, saturate(m.Roughness + 0.04), grime);
    MatDampen(m, Weather.y * grime * 0.45, 0.8, 0.35);
    m.Wet = max(m.Wet, grime * 0.3 * Weather.y);
}

// ---------------------------------------------------------------------------------------------------------------
// Le sol.
// ---------------------------------------------------------------------------------------------------------------

float2 MatStreetUV(float2 p)
{
    return float2((p.x + MatStreetSize.x * 0.5) / MatStreetSize.x, (p.y - MatStreetStartZ) / MatStreetSize.y);
}

// Taille d'un pixel au sol, en mètres : allongée quand le regard rase.
float MatGroundFootprint(float3 world)
{
    float2 dx = ddx(world.xz);
    float2 dy = ddy(world.xz);
    return sqrt(max(dot(dx, dx), dot(dy, dy)));
}

// Surface d'une flaque sous la pluie. Dans la fenêtre du processeur et là où il fait vivre les ondes (RippleLive), les anneaux sont
// ceux de ses impacts ; ailleurs dans une flaque vue (plus loin, ou eau plus mince que son seuil), des anneaux procéduraux. Ce que le
// pixel ne peut plus montrer devient de la rugosité, qui monte aussi avec la distance : au loin, une flaque n'est jamais un miroir
// parfait. depth : hauteur d'eau (m) ; grad : dérivées de p à l'écran (ddx, ddy), prises hors de toute branche.
float3 MatWaterNormal(float2 p, float3 world, float time, float depth, float4 grad, out float roughness)
{
    float distance = length(CameraPos - world);

    // Taille du pixel au sol, entre son petit côté et le grand, que le regard rasant allonge. Mesurée au petit côté seul, elle laissait des
    // anneaux bien plus fins qu'un pixel en hauteur : les flaques lointaines se couvraient de vaguelettes en bandes, comme un canal. Les
    // ondes du processeur s'effacent de 8 à 17 m en 1440p (plus près en 1080p, plus loin en 4K) : le bord de leur fenêtre, vers 17 m, ne fait
    // plus de trait en travers de l'eau.
    float footprint = sqrt(length(grad.xy) * length(grad.zw));
    float readable = saturate(1.5 - footprint / 0.015);
    float live = RippleWindowWeight(p) * RippleLive(depth);
    float3 rings = RainRingSlope(p, time, footprint);
    float2 slope = RippleSlopeAniso(p, grad.xy, grad.zw) * readable + rings.xy * (1.0 - live) * Weather.x;
    // Ce que le pixel ne montre plus étale le reflet autant que les rides visibles le hachent : sans cela, l'eau redevenait un miroir calme
    // d'un seul coup, à la distance où les rides s'effacent.
    float hidden = lerp(1.0 - readable, rings.z, 1.0 - live);
    float agitation = hidden + saturate(length(slope) * 2.0) * 0.3;
    roughness = 0.035 + Weather.x * (0.01 + 0.045 * saturate(agitation) + 0.05 * hidden) + saturate((distance - 8.0) / 60.0) * 0.04;
    return normalize(float3(-slope.x, 1.0, -slope.y));
}

// Eau qui court dans un caniveau : rides étirées dans le sens du courant, emportées à sa vitesse, en deux tailles ; deux lectures à
// une demi-période d'écart, mêlées en triangle, pour que le motif ne s'étire jamais. downstream : sens du courant le long de z (+1
// ou -1) ; speed : m/s. Rend la pente de l'eau (x, z).
float2 MatFlowSlope(float2 p, float time, float speed, float downstream)
{
    const float period = 1.3;
    float cycle = frac(time / period);
    float2 flowA = float2(0.0, downstream * speed * period * cycle);
    float2 flowB = float2(0.0, downstream * speed * period * frac(cycle + 0.5));
    // Le grain lu (180 cailloux par carreau) donne des rides de 4 cm sur 30 et de 1,5 cm sur 10.
    float2 coarse = float2(1.0 / 7.0, 1.0 / 54.0);
    float2 fine = float2(1.0 / 2.7, 1.0 / 18.0);
    float2 a = MatAsphaltMap.Sample(AnisoWrap, (p - flowA) * coarse).rg + MatAsphaltMap.Sample(AnisoWrap, (p - flowA * 1.35) * fine + 0.41).rg * 0.6;
    float2 b = MatAsphaltMap.Sample(AnisoWrap, (p - flowB) * coarse + 0.53).rg + MatAsphaltMap.Sample(AnisoWrap, (p - flowB * 1.35) * fine + 0.17).rg * 0.6;
    float2 slope = (lerp(a, b, abs(cycle - 0.5) * 2.0) - 0.8) * 1.25;
    // Le courant couche les rides : plus de pente en travers que dans le sens du flot.
    return slope * float2(1.0, 0.55);
}

// Normale d'une lecture du grain tournée d'un quart de tour (u' = v, v' = -u) : ramenée dans le repère du sol.
float2 MatTurnedSlope(float2 packed)
{
    float2 xy = packed * 2.0 - 1.0;
    return float2(-xy.y, xy.x);
}

// Ce qui reste d'eau près d'une bouche chaude (warmth, 1 contre elle, 0 loin d'elle). Le sol sèche dans l'ordre d'un vrai : l'eau libre part
// d'abord (standing), puis le film, qui fait le reflet (wet), et en dernier l'humidité des pores, qui le rend sombre et lisse (soaked). Le
// reflet s'éteint par proportions égales : baissé en ligne droite, celui des phares, bien plus clair que l'écran, restait blanc jusqu'au
// bout et s'arrêtait net. De loin, le regard rase le sol et même un bitume sec renvoie les phares : le reflet y baisse moins, sinon la zone
// sèche fait un trou noir dans la traînée.
void MatDry(float3 world, float warmth, out float wet, out float soaked, out float standing)
{
    float dry = warmth * lerp(1.0, 0.4, smoothstep(9.0, 26.0, length(world - CameraPos)));
    wet = Weather.y * exp(-3.4 * dry);
    soaked = Weather.y * (1.0 - 0.9 * smoothstep(0.2, 0.9, dry));
    standing = 1.0 - smoothstep(0.1, 0.5, dry);
}

// Asphalte mouillé. paint : marquage au sol (rgb = albédo, a = couverture), posé sur l'asphalte et moins poreux que lui.
// Rien n'est uniforme : grain à deux lectures, nuages de 23 m, plaques de 4 m, taches de 1 m, bandes polies par les pneus, rapiéçages neufs
// ou vieux, taches d'huile, joints de goudron, fissures. Le film d'eau suit ces variations : le sol porte des reflets flous et inégaux,
// pas un miroir ; les flaques seules restent presque nettes, avec un passage progressif par une bordure saturée d'eau. channel : x = sens
// du courant dans le caniveau, le long de z (+1 ou -1), vers la grille la plus proche ; y = 1 là où il y a un caniveau (pas dans les
// carrefours). warmth : 1 contre une bouche qui fume, dont la chaleur sèche le sol, 0 loin d'elle.
VilleMaterial MatAsphaltPainted(float3 world, float time, float4 paint, float2 channel, float warmth)
{
    float wet;
    float soaked;
    float standing;
    MatDry(world, warmth, wet, soaked, standing);
    float2 p = world.xz;
    float4 grad = float4(ddx(p), ddy(p));
    float4 plan = MatStreetMap.Sample(AnisoWrap, MatStreetUV(p));
    float medium = MatConcreteMap.Sample(AnisoWrap, p / 4.3 + 0.57).a;
    float zone = MatConcreteMap.Sample(AnisoWrap, p / 37.0 + 0.3).a;
    float sealedZone = MatConcreteMap.Sample(AnisoWrap, p / 41.0).a;
    float patched = step(0.05, plan.b);
    float sealed = smoothstep(0.62, 0.68, sealedZone);
    MatFrame f = MatMakeFrame(world, float3(0.0, 1.0, 0.0));

    // Deux grains mêlés par un bruit de 4 m : la répétition de 2 m disparaît.
    float mixB = smoothstep(0.35, 0.65, medium);

    // Le relief : granulats, fissures ouvertes, nids-de-poule. Rien sous une flaque, dont la surface est celle de l'eau. Un nid à portée
    // demande une marche plus profonde.
    float drowned = PuddleAmount(WaterDepth(p) * standing);
    float pothole = MatPotholeNear(p, 0.5);
    float4 k = float4(mixB, pothole, (1.0 - patched) * (1.0 - sealed), smoothstep(0.66, 0.8, zone) * (1.0 - patched));
    MatRelief relief = MatParallax(RELIEF_KIND_ASPHALT, f, world, pothole > 0.0 ? 0.075 : 0.012, k, 1.0 - drowned);
    MatApplyRelief(f, world, relief);
    p = world.xz;
    float2 hole = pothole > 0.0 ? MatPothole(p) : 0.0;
    float inHole = saturate(hole.x / 0.012);
    float holeWater = hole.y > 0.0 ? smoothstep(hole.x - hole.y - 0.0015, hole.x - hole.y - 0.0003, relief.Depth) * inHole * relief.Detail * standing : 0.0;

    float2 uv = p / MatAsphaltTile;
    float4 grainA = MatAsphaltMap.Sample(AnisoWrap, uv);
    float4 grainB = MatAsphaltMap.Sample(AnisoWrap, float2(uv.y, -uv.x) * 0.83 + 0.29);
    float large = MatConcreteMap.Sample(AnisoWrap, p / 23.0).a;
    float small = MatConcreteMap.Sample(AnisoWrap, p / 0.93 + 0.13).a;
    float spots = MatConcreteMap.Sample(AnisoWrap, p * float2(0.59, 0.31) + 0.71).a;
    float4 cracks = MatCrackMap.Sample(AnisoWrap, p / MatCrackTile);
    float lod = MatFootprint(uv, 2048.0);
    float footprint = sqrt(min(dot(grad.xy, grad.xy), dot(grad.zw, grad.zw)));
    float near = saturate(1.0 - lod / 7.0);
    float4 grain = lerp(grainA, grainB, mixB);
    float2 slopeXY = lerp(grainA.rg * 2.0 - 1.0, MatTurnedSlope(grainB.rg), mixB);

    // Couleur : un liant noir quand il est neuf, gris en vieillissant ; des cailloux de granit, quelques-uns plus chauds.
    float age = lerp(0.85, plan.b, patched);
    float3 binder = lerp(float3(0.022, 0.022, 0.024), float3(0.062, 0.061, 0.059), age);
    float3 stone = lerp(float3(0.125, 0.123, 0.118), float3(0.2, 0.188, 0.168), small) * lerp(0.55, 1.0, age);
    float3 albedo = lerp(binder, stone, grain.a * lerp(0.55, 1.0, age));
    albedo *= lerp(0.72, 1.2, large) * lerp(0.84, 1.14, medium) * lerp(0.9, 1.08, small) * lerp(0.7, 1.25, plan.a);

    // Bandes polies par les pneus (ornières de StreetHollow, à 1,35 et 3,15 m de l'axe), huile entre elles, au milieu des voies.
    float ax = abs(p.x);
    float tracks = exp(-(ax - 1.35) * (ax - 1.35) / 0.1) + exp(-(ax - 3.15) * (ax - 3.15) / 0.1);
    float lane = saturate(1.0 - abs(ax - 2.25) / 0.55);
    float oil = smoothstep(0.6, 0.78, spots) * lane * (1.0 - patched);
    float polished = saturate(max(tracks * lerp(0.5, 1.0, large), 1.0 - plan.a * 1.6));
    albedo *= lerp(1.0, 0.55, oil) * lerp(1.0, 1.08, tracks * (1.0 - oil));

    // Bord de la chaussée : sable et gravillons que l'eau pousse vers le caniveau.
    float verge = smoothstep(3.7, 4.35, ax);
    albedo = lerp(albedo, albedo * float3(1.25, 1.2, 1.12) + 0.012, verge * smoothstep(0.4, 0.7, small) * 0.6);

    // Marquage usé : les cailloux qui dépassent l'ont perdu les premiers.
    paint.a *= lerp(1.0, 1.0 - smoothstep(0.42, 0.72, grain.b), 0.7 * near) * lerp(0.75, 1.0, small);

    VilleMaterial m;
    m.Albedo = lerp(albedo, paint.rgb * (0.72 + 0.28 * grain.b) * lerp(0.8, 1.05, medium), paint.a);
    m.Roughness = saturate(lerp(0.9, 0.74, grain.a) - 0.18 * polished + (large - 0.5) * 0.16);
    float2 xy = slopeXY * lerp(1.0, 0.6, soaked);
    float3 textured = normalize(f.Along * xy.x + f.Up * xy.y + f.N * sqrt(saturate(1.0 - dot(xy, xy))));
    // Le relief : l'eau de pluie remplit le liant entre les granulats (normale de l'eau, plate), les granulats percent et accrochent la
    // lumière rasante ; le sable fin de près.
    float filled = smoothstep(0.0035, 0.0055, relief.Depth) * wet * (1.0 - inHole);
    m.Normal = MatReliefNormal(f, relief, textured);
    m.Normal = normalize(lerp(m.Normal, f.N, filled * 0.75 * relief.Detail));
    m.Normal = MatLayerNormal(m.Normal, f, MatAsphaltMap.Sample(AnisoWrap, uv * 4.7 + 0.61).rg, 0.25 * MatFineSeen(relief.Pixel, 0.0011) * (1.0 - filled));
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.008, 0.9);
    // Le nid-de-poule : paroi cassée plus claire (granulats à vif), fond de gravillons sombres et trempés.
    m.Albedo *= lerp(1.0, lerp(1.25, 0.6, saturate((relief.Depth - 0.01) / 0.02)), inHole * relief.Detail);

    // Niveau d'eau, celui du processeur : les plus hauts cailloux dépassent, ce qui donne un bord de flaque découpé, pas une courbe lisse.
    // Dans le caniveau, la grille de 12,5 cm moyenne l'eau sur sa case ; elle se rassemble en fait contre la bordure, sur 10 à 28 cm
    // selon l'endroit, et y court.
    float curb = MatRoadHalf - ax;
    float streamWidth = lerp(0.1, 0.28, MatConcreteMap.SampleLevel(AnisoWrap, float2(0.37, p.y / 6.0), 2.0).a);
    float stream = smoothstep(streamWidth, streamWidth * 0.55, curb) * step(0.0, curb) * channel.y * wet;
    float depth = max(WaterDepth(p), stream * PuddleFull * 1.5) * standing - (grain.b - 0.45) * 0.0005 * near;
    depth = max(depth, holeWater * PuddleFull * 2.0);
    float flood = PuddleAmount(depth);
    float shore = ShoreAmount(depth);

    // Film d'eau partout, inégal : plus lisse sur les bandes polies, l'huile, le liant neuf ; plus rugueux sur les cailloux à vif, dont le
    // reflet s'étire en longues traînées : le contraste avec le miroir des flaques. Près des flaques, une bordure saturée d'eau, plus
    // lisse : le passage du bitume humide à la flaque.
    float filmRoughness = 0.33 + (large - 0.5) * 0.16 + (medium - 0.5) * 0.12 + (small - 0.5) * 0.07;
    filmRoughness += -0.1 * polished - 0.08 * oil - 0.06 * patched * (1.0 - plan.b) + 0.05 * verge;
    filmRoughness += smoothstep(0.45, 0.8, grain.b) * 0.16 * near;
    filmRoughness = lerp(clamp(filmRoughness, 0.2, 0.5), 0.13, shore);
    MatDampen(m, soaked * (0.88 + 0.12 * shore), lerp(0.75, 0.25, paint.a), lerp(filmRoughness, min(filmRoughness, 0.22), paint.a));

    // Là où il sèche, le bitume garde un reflet large et terne : sans lui, la traînée des phares s'arrête sur un trou noir.
    m.Roughness = min(m.Roughness, lerp(0.62, 0.5, saturate(warmth * 5.0)));

    // Force du reflet : la même eau, moins franche sur les cailloux qui la percent ; plus franche près des flaques et sur l'huile.
    float pierce = smoothstep(0.45, 0.8, grain.b) * near;
    m.Wet = wet * saturate(lerp(0.5, 0.68, polished) + (medium - 0.5) * 0.2 + 0.15 * oil + 0.3 * shore * shore - 0.22 * pierce);

    // Au loin, les cailloux invisibles élargissent le reflet vers l'observateur : ce sont les longues traînées d'une rue mouillée. Peu :
    // MatStableRoughness élargit déjà, et au-delà de 0,6 le reflet s'éteint (StreakKeep), là où le Fresnel le rend le plus fort.
    m.Roughness += saturate((lod - 1.0) / 7.0) * 0.03;

    // Joints de goudron : la couture longitudinale de la chaussée, des joints transversaux de loin en loin, les bords des rapiéçages et des
    // fissures rebouchées. Du bitume pur, noir et brillant, un peu en relief.
    float bend = sin(p.y * 0.043) * 0.09 + sin(p.y * 0.31) * 0.012;
    float seamCenter = MatLine(abs(p.x + 0.42 + bend), lerp(0.012, 0.022, small)) * step(0.3, zone);
    float jointZ = abs(frac(p.y / 47.0 + 0.37) - 0.5) * 47.0;
    float seamCross = MatLine(jointZ + sin(p.x * 1.7) * 0.01, 0.014) * step(ax, 4.4) * step(0.45, Hash31(float3(floor(p.y / 47.0 + 0.37), 7.0, 3.0)));
    float seamPatch = MatLine((1.0 - plan.g) * MatCrackRange, 0.016) * step(0.001, plan.g);
    float sealedCrack = MatLine((1.0 - cracks.g) * MatCrackRange, 0.011 + 0.008 * cracks.b) * step(0.001, cracks.g) * sealed * (1.0 - patched);
    float tar = saturate(max(max(seamCenter, seamCross), max(seamPatch, sealedCrack)) * (1.0 - paint.a));
    m.Albedo = lerp(m.Albedo, float3(0.014, 0.014, 0.015), tar);
    m.Roughness = lerp(m.Roughness, 0.2, tar);
    m.Wet = max(m.Wet, tar * 0.55 * wet);

    // Fissures ouvertes : de l'eau noire au fond ; un faïençage par plaques, de longues fissures ailleurs.
    float fine = MatLine((1.0 - cracks.r) * MatCrackRange, 0.0012 + 0.0032 * cracks.a) * smoothstep(0.66, 0.8, zone) * (1.0 - patched);
    float longer = MatLine((1.0 - cracks.g) * MatCrackRange, 0.002 + 0.005 * cracks.b) * step(0.001, cracks.g) * (1.0 - patched) * (1.0 - sealed);
    float crack = max(fine, longer);
    m.Albedo = lerp(m.Albedo, float3(0.009, 0.009, 0.01), crack * (1.0 - paint.a * 0.5));
    m.Roughness = lerp(m.Roughness, 0.14, crack);
    m.Normal = normalize(lerp(m.Normal, float3(0.0, 1.0, 0.0), crack * 0.8 * (1.0 - relief.Detail)));
    m.Wet = max(m.Wet, crack * 0.7 * wet);

    // Flaque, avec les anneaux de pluie. Dans le caniveau, que VilleCpuGround creuse vers chaque grille, l'eau court vers la
    // grille la plus proche à la vitesse que donne le processeur : rides couchées par le courant, emportées, et les anneaux moins nets.
    float3 water = float3(0.0, 1.0, 0.0);
    float waterRoughness = 0.06;
    float gutter = max(stream, (1.0 - smoothstep(MatGutterWidth, MatGutterWidth + 0.45, curb)) * channel.y);
    if (flood > 0.0)
    {
        water = MatWaterNormal(p, world, time, depth, grad, waterRoughness);
        if (gutter > 0.0)
        {
            float speed = max(WaterSpeed(p), 0.12);
            // Une lame de quelques millimètres amortit les ondes de la pluie : le courant y dessine surtout de longues rides douces.
            float2 flow = MatFlowSlope(p, time, speed, channel.x) * lerp(0.04, 0.11, saturate(speed / 0.5));
            float seen = saturate(1.5 - sqrt(length(grad.xy) * length(grad.zw)) / 0.05);
            water = normalize(lerp(water, float3(0.0, 1.0, 0.0), gutter * 0.9) + float3(-flow.x, 0.0, -flow.y) * gutter * seen);
            waterRoughness = lerp(waterRoughness, max(waterRoughness, 0.09 + 0.06 * (1.0 - seen)), gutter);
        }
    }

    MatFlood(m, flood, water);
    m.Roughness = lerp(m.Roughness, waterRoughness, flood);
    return m;
}

VilleMaterial MatAsphalt(float3 world, float time)
{
    return MatAsphaltPainted(world, time, float4(0.0, 0.0, 0.0, 0.0), float2(-1.0, 0.0), 0.0);
}

// Trottoir : dalles de béton de 1,2 m, chacune un peu penchée et d'une teinte à elle ; une sur six, affaissée, garde de l'eau à son coin
// bas. Quelques dalles fendues, des taches sombres, du sable dans les joints. warmth : voir MatDry.
VilleMaterial MatSidewalk(float3 world, float time, float warmth)
{
    float wet;
    float soaked;
    float standing;
    MatDry(world, warmth, wet, soaked, standing);
    float2 p = world.xz;
    float4 grad = float4(ddx(p), ddy(p));
    MatFrame frame = MatMakeFrame(world, float3(0.0, 1.0, 0.0));
    MatRelief relief = MatParallax(RELIEF_KIND_SLAB, frame, world, 0.028, 0.0, 1.0 - PuddleAmount(WaterDepth(p) * standing));
    MatApplyRelief(frame, world, relief);
    p = world.xz;
    float2 slabs = p / MatSlabSize;
    float2 id = floor(slabs);
    float2 f = frac(slabs);
    float3 r = Hash33(float3(id, 5.0));
    float2 uv = (p + r.xy * 3.0) / MatConcreteTile;
    float4 tile = MatConcreteMap.Sample(AnisoWrap, uv);
    float4 plan = MatStreetMap.Sample(AnisoWrap, MatStreetUV(p));
    float large = MatConcreteMap.Sample(AnisoWrap, p / 19.0 + 0.4).a;
    float blotch = MatConcreteMap.Sample(AnisoWrap, p * float2(0.83, 0.61) + 0.17).a;
    float4 cracks = MatCrackMap.Sample(AnisoWrap, p / 7.0 + r.xy);

    float2 toEdge = min(f, 1.0 - f) * MatSlabSize;
    float distance = min(toEdge.x, toEdge.y);
    float blur = max(fwidth(distance), 0.001);
    float joint = (1.0 - smoothstep(0.004 - blur, 0.007 + blur, distance)) * min(1.0, 0.007 / blur);

    VilleMaterial m;
    float tone = lerp(0.2, 0.32, r.z) * lerp(0.78, 1.12, tile.a) * lerp(0.85, 1.1, large);
    m.Albedo = float3(1.0, 0.98, 0.94) * tone * lerp(0.75, 1.08, plan.a);

    // Taches sombres et grises (pas uniformes), dalles fendues.
    float stain = smoothstep(0.58, 0.78, blotch) * lerp(0.4, 1.0, r.x);
    m.Albedo *= lerp(1.0, 0.62, stain);

    // Gravillons mis à nu, plus clairs ou plus sombres que le ciment ; éclats des arêtes, béton frais plus clair et plus rêche.
    float2 stones = MatSlabStones(p, f, r, relief.Pixel);
    float chip = MatSlabChip(p, distance, r, relief.Pixel);
    float seen = MatFineSeen(relief.Pixel, 0.0015);
    m.Albedo *= lerp(1.0, lerp(0.72, 1.3, smoothstep(0.45, 0.85, stones.x)), stones.y * seen);
    m.Albedo *= lerp(1.0, 1.25, chip * relief.Detail);
    float split = MatLine((1.0 - cracks.g) * MatCrackRange, 0.0018) * step(0.001, cracks.g) * step(0.7, r.y);
    m.Albedo = lerp(m.Albedo, float3(0.02, 0.02, 0.019), max(joint, split));
    m.Roughness = lerp(0.86, 0.96, max(joint, chip));
    m.Normal = MatReliefNormal(frame, relief, normalize(MatDetailNormal(frame, tile.rg, 0.6) + float3(r.x - 0.5, 0.0, r.y - 0.5) * 0.012));
    m.Normal = MatLayerNormal(m.Normal, frame, MatConcreteMap.Sample(AnisoWrap, p / 0.55 + r.yx).rg, 0.3 * MatFineSeen(relief.Pixel, 0.0012));
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.012, 0.8);

    // Le trottoir penche vers la bordure et s'égoutte : ses dalles sont mouillées, pas noyées. Il ne garde que des flaques minces, le long
    // des joints où l'eau du processeur bute et au coin bas d'une dalle affaissée sur six.
    float slope = dot(f - 0.5, normalize(r.xy - 0.5)) + 0.5;
    float sunken = smoothstep(0.82, 0.9, Hash31(float3(id, 17.0)));
    float depth = (WaterDepth(p) + (slope - 0.55) * 0.0024 * sunken) * standing - (tile.b - 0.5) * 0.0006 - 0.0001;
    float flood = PuddleAmount(depth);
    float shore = smoothstep(0.0, 0.0006, depth);
    float filmRoughness = lerp(0.29 + (large - 0.5) * 0.12 + stain * -0.06, 0.15, shore);
    MatDampen(m, saturate(0.92 + 0.08 * shore) * soaked, 0.9, filmRoughness);
    m.Wet = wet * saturate(0.5 + (large - 0.5) * 0.2 + 0.4 * shore + 0.1 * stain);
    m.Wet = max(m.Wet, max(joint, split) * 0.6 * wet);

    float3 water = float3(0.0, 1.0, 0.0);
    float waterRoughness = 0.06;
    if (flood > 0.0)
    {
        water = MatWaterNormal(p, world, time, depth, grad, waterRoughness);
    }

    MatFlood(m, flood, water);
    m.Roughness = lerp(m.Roughness, waterRoughness, flood);
    return m;
}

// Fonte d'une plaque ou d'une grille : métal usé et poli là où passent les pneus, rouille noire et terre dans les creux.
// relief : 1 sur ce qui dépasse, 0 au fond ; hole : 1 sur une ouverture (noir, de l'eau qui tombe dans le vide).
void MatCastIron(inout VilleMaterial m, float cover, float relief, float hole, float3 slope, float seed)
{
    if (cover <= 0.0)
    {
        return;
    }

    float worn = saturate(relief);
    float3 iron = lerp(float3(0.05, 0.045, 0.04), float3(0.3, 0.3, 0.31), worn);
    float metal = worn * 0.85;
    float rough = lerp(0.62, 0.3, worn);
    float wet = lerp(0.75, 0.45, worn) * Weather.y;

    // Les ouvertures : un trou noir, sans reflet propre.
    iron = lerp(iron, float3(0.004, 0.004, 0.004), hole);
    metal *= 1.0 - hole;
    rough = lerp(rough, 0.9, hole);
    wet *= 1.0 - hole;

    float3 n = normalize(float3(0.0, 1.0, 0.0) + slope * (1.0 - hole));
    m.Albedo = lerp(m.Albedo, iron * lerp(0.85, 1.1, seed), cover);
    m.Metallic = lerp(m.Metallic, metal, cover);
    m.Roughness = lerp(m.Roughness, rough * lerp(1.0, 0.8, Weather.y), cover);
    m.Normal = normalize(lerp(m.Normal, n, cover));
    m.Wet = lerp(m.Wet, wet, cover);
}

// Bordure de trottoir : pierre taillée, usée, le pied dans l'eau.
VilleMaterial MatCurb(float3 world, float3 n, float time)
{
    MatFrame f = MatMakeFrame(world, n);
    // L'arête du haut d'une bordure de la rue (face verticale sous le trottoir) est écornée ; une pierre du mobilier n'en a pas ici.
    float edge = abs(n.y) < 0.5 && abs(world.x) < StreetShape.x + 0.3 && world.y < StreetShape.y + 0.01 ? StreetShape.y : -1.0;
    MatRelief relief = MatParallax(RELIEF_KIND_CURB, f, world, 0.016, float4(edge, 0.0, 0.0, 0.0), 1.0);
    MatApplyRelief(f, world, relief);
    float4 tile = MatConcreteMap.Sample(AnisoWrap, f.P / 1.1);
    float stones = floor(f.P.x / 0.9);
    float r = Hash31(float3(stones, 3.0, 9.0));
    VilleMaterial m;
    m.Albedo = float3(0.22, 0.22, 0.215) * lerp(0.62, 1.08, r) * lerp(0.75, 1.1, tile.a);
    m.Roughness = 0.72;
    m.Normal = MatReliefNormal(f, relief, MatDetailNormal(f, tile.rg, 1.0));
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteMap.Sample(AnisoWrap, f.P / 0.5 + 0.37).rg, 0.3 * MatFineSeen(relief.Pixel, 0.0012));
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.008, 0.9);
    MatDampen(m, Weather.y * lerp(0.75, 1.0, saturate(n.y)), 0.55, lerp(0.3, 0.2, saturate(n.y)));
    float distance = abs(frac(f.P.x / 0.9) - 0.5) * 0.9;
    float blur = max(fwidth(f.P.x), 0.001);
    float joint = smoothstep(0.45 - 0.004 - blur, 0.45 - 0.002 + blur, distance);
    m.Albedo = lerp(m.Albedo, float3(0.012, 0.012, 0.012), joint);
    float stream = smoothstep(0.03, 0.0, world.y) * (0.6 + 0.4 * sin(world.z * 4.0 + time * 3.0));
    m.Wet = max(m.Wet, stream);
    return m;
}

// ---------------------------------------------------------------------------------------------------------------
// Les murs.
// ---------------------------------------------------------------------------------------------------------------

// Briques. seed : un tirage par immeuble (teinte, décalage) ; top : hauteur du mur ; dirt : saleté, 0 à 1.
VilleMaterial MatBrick(float3 world, float3 n, float seed, float top, float dirt)
{
    MatFrame f = MatMakeFrame(world, n);
    float2 offset = frac(seed * 0.1371) * float2(7.0, 3.0);
    MatRelief relief = MatParallax(RELIEF_KIND_BRICK, f, world, 0.03, float4(offset, seed, 0.0), 1.0);
    MatApplyRelief(f, world, relief);
    float2 uv = f.P / MatBrickTile + offset;
    float4 tile = MatBrickMap.Sample(AnisoWrap, uv);
    float large = MatConcreteMap.Sample(AnisoWrap, f.P / 23.0 + seed * 0.37).a;
    float mortar = 1.0 - smoothstep(0.42, 0.52, tile.b);
    float tone = frac(seed * 0.618034);
    float4 cell = MatBrickCell(uv);
    float chip = MatBrickChip(f.P, cell.xy, Hash33(float3(cell.w, cell.z, seed)), relief.Pixel, seed) * (1.0 - mortar) * relief.Detail;

    // Terre cuite : du rouge orangé au brun foncé selon l'immeuble ; un peu plus sombre ou plus cuite selon la brique.
    float3 fired = tone < 0.5 ? lerp(float3(0.27, 0.11, 0.07), float3(0.2, 0.09, 0.065), tone * 2.0) : lerp(float3(0.17, 0.085, 0.06), float3(0.13, 0.08, 0.065), tone * 2.0 - 1.0);
    float3 burnt = fired * float3(0.42, 0.4, 0.42);
    float3 light = fired * float3(1.32, 1.28, 1.2) + 0.012;
    float3 brick = tile.a < 0.5 ? lerp(burnt, fired, tile.a * 2.0) : lerp(fired, light, tile.a * 2.0 - 1.0);
    float3 joints = float3(0.27, 0.26, 0.24) * lerp(0.55, 1.05, large);

    // Salpêtre dans les joints et sur les briques, du bas du mur vers le haut.
    float salt = smoothstep(2.4, 0.25, world.y) * smoothstep(0.45, 0.8, large);
    brick = lerp(brick, float3(0.36, 0.35, 0.33), salt * 0.22);

    // Suie de la ville : un voile brun gris, plus fort dans les grandes taches et vers le haut, qui éteint l'orangé des briques propres.
    float soot = saturate(dirt * (0.55 + 0.6 * (1.0 - large)) + smoothstep(top * 0.4, top, world.y) * 0.25);
    brick = lerp(brick, Luminance(brick) * float3(1.05, 0.95, 0.88), soot * 0.45);

    VilleMaterial m;
    m.Albedo = lerp(brick, joints, mortar) * lerp(0.6, 1.1, large);
    m.Albedo *= lerp(1.0, 0.55, soot);
    // Un éclat montre la terre cuite à vif, plus claire et plus rêche que la face patinée.
    m.Albedo = lerp(m.Albedo, fired * 1.35 + 0.01, chip * 0.7);
    m.Roughness = lerp(0.8, 0.94, max(mortar, chip)) - tile.a * 0.05;
    m.Normal = MatReliefNormal(f, relief, MatDetailNormal(f, tile.rg, 1.0));
    // Grain de la terre cuite et ondulation du mur.
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteMap.Sample(AnisoWrap, f.P / 0.45 + seed * 0.19).rg, 0.3 * MatFineSeen(relief.Pixel, 0.0012));
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteMap.Sample(AnisoWrap, f.P / 9.0 + seed * 0.41).rg, 0.05);
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.012, 1.0);
    MatRainOnFace(m, f, world, top, seed, lerp(0.8, 1.0, mortar), dirt);
    return m;
}

// Béton taché. Reprises de coulée horizontales tous les 1,2 m environ, taches de rouille et d'eau.
VilleMaterial MatConcrete(float3 world, float3 n, float seed, float top, float dirt)
{
    MatFrame f = MatMakeFrame(world, n);
    float2 offset = frac(seed * 0.0931) * float2(3.0, 7.0);
    float large = MatConcreteMap.Sample(AnisoWrap, f.P / 17.0 + seed * 0.53).a;
    float4 k = float4(offset, MatConcreteTile, smoothstep(0.55, 0.75, large));
    MatRelief relief = MatParallax(RELIEF_KIND_WALL, f, world, 0.009, k, 1.0);
    MatApplyRelief(f, world, relief);
    float2 uv = f.P / MatConcreteTile + offset;
    float4 tile = MatConcreteMap.Sample(AnisoWrap, uv);
    float tone = frac(seed * 0.381966);
    float4 cracks = MatCrackMap.Sample(AnisoWrap, MatWallCrackUV(f.P, k));
    float crack = MatLine((1.0 - cracks.g) * MatCrackRange, 0.0012 + 0.0025 * cracks.b) * step(0.001, cracks.g) * k.w;

    float lift = abs(frac(f.P.y / 1.2 + seed * 0.11) - 0.5) * 1.2;
    float blur = max(fwidth(f.P.y), 0.001);
    float pour = smoothstep(0.6 - 0.008 - blur, 0.6 - 0.003 + blur, lift);

    float3 base = lerp(float3(0.29, 0.285, 0.27), float3(0.37, 0.36, 0.335), tone);
    float mottled = lerp(0.68, 1.08, tile.a) * lerp(0.6, 1.08, large);

    VilleMaterial m;
    m.Albedo = base * mottled * lerp(1.0, 0.52, pour) * lerp(1.0, 0.6, dirt * saturate(1.0 - large));
    m.Albedo = lerp(m.Albedo, m.Albedo * 0.4, crack);
    m.Roughness = lerp(0.86, 0.94, tile.a);
    m.Normal = MatReliefNormal(f, relief, MatDetailNormal(f, tile.rg, 1.0));
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteMap.Sample(AnisoWrap, f.P / 0.7 + seed * 0.23).rg, 0.35 * MatFineSeen(relief.Pixel, 0.0015));
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteMap.Sample(AnisoWrap, f.P / 7.0 + seed * 0.37).rg, 0.04);
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.005, 1.0);
    MatRainOnFace(m, f, world, top, seed, 0.9, dirt);
    return m;
}

// Enduit peint, sans reprises de coulée : grain fin à la taloche, reprises d'enduit plus claires ou plus grises, faïençage par endroits,
// peinture passée vers le bas. tint : teinte de l'enduit (VilleBuildings, StuccoTints).
VilleMaterial MatPlaster(float3 world, float3 n, float seed, float top, float dirt, float3 tint)
{
    MatFrame f = MatMakeFrame(world, n);
    float2 offset = frac(seed * 0.0731) * float2(5.0, 3.0);
    float large = MatConcreteMap.Sample(AnisoWrap, f.P / 13.0 + seed * 0.29).a;
    float4 k = float4(offset, 1.9, smoothstep(0.6, 0.78, large));
    MatRelief relief = MatParallax(RELIEF_KIND_WALL, f, world, 0.008, k, 1.0);
    MatApplyRelief(f, world, relief);
    float4 tile = MatConcreteMap.Sample(AnisoWrap, f.P / 1.9 + offset);
    float repair = MatConcreteMap.Sample(AnisoWrap, f.P * float2(0.21, 0.33) + seed * 0.61).a;
    float4 cracks = MatCrackMap.Sample(AnisoWrap, MatWallCrackUV(f.P, k));
    float tone = frac(seed * 0.381966);

    float3 base = tint * lerp(0.36, 0.46, tone);
    float patchy = smoothstep(0.62, 0.66, repair);
    float3 patched = lerp(base * 1.08, Luminance(base).xxx * 0.95, 0.35);
    float faded = smoothstep(4.0, 0.5, world.y) * 0.25;

    VilleMaterial m;
    m.Albedo = lerp(base, patched, patchy) * lerp(0.82, 1.06, tile.a) * lerp(0.74, 1.08, large);
    m.Albedo = lerp(m.Albedo, Luminance(m.Albedo).xxx * 0.9, faded);
    m.Albedo *= lerp(1.0, 0.62, dirt * saturate(1.0 - large));
    float craze = MatLine((1.0 - cracks.r) * MatCrackRange, 0.0009 + 0.0012 * cracks.a) * k.w;
    float split = MatLine((1.0 - cracks.g) * MatCrackRange, 0.0012 + 0.0025 * cracks.b) * step(0.001, cracks.g) * k.w;
    m.Albedo = lerp(m.Albedo, m.Albedo * 0.45, max(craze, split));
    m.Roughness = lerp(0.84, 0.93, tile.a);
    m.Normal = MatReliefNormal(f, relief, MatDetailNormal(f, tile.rg, lerp(0.55, 0.8, patchy)));
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteMap.Sample(AnisoWrap, f.P / 0.6 + seed * 0.13).rg, 0.3 * MatFineSeen(relief.Pixel, 0.0012));
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteMap.Sample(AnisoWrap, f.P / 6.0 + seed * 0.53).rg, 0.045);
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.004, 1.0);
    MatRainOnFace(m, f, world, top, seed, 0.85, dirt);
    return m;
}

// Carrelage de façade émaillé : carreaux de 20 × 6,5 cm en quinconce, chacun d'une teinte un peu à lui, quelques-uns remplacés ou
// ternis ; émail lisse, joints rugueux et poreux qui boivent la pluie. tint : teinte du carrelage (VilleBuildings, TileTints). Les joints
// s'effacent quand ils deviennent plus fins qu'un pixel.
VilleMaterial MatTile(float3 world, float3 n, float seed, float top, float dirt, float3 tint)
{
    MatFrame f = MatMakeFrame(world, n);
    MatRelief relief = MatParallax(RELIEF_KIND_TILE, f, world, 0.004, float4(0.0, 0.0, seed, 0.0), 1.0);
    MatApplyRelief(f, world, relief);
    float large = MatConcreteMap.Sample(AnisoWrap, f.P / 11.0 + seed * 0.43).a;
    float2 q = float2(f.P.x / 0.2, f.P.y / 0.065);
    q.x += fmod(floor(q.y), 2.0) * 0.5;
    float2 cell = floor(q);
    float2 c = abs(frac(q) - 0.5);
    float2 fw = max(fwidth(q), 1e-4);
    float visible = saturate(1.5 - max(fw.x, fw.y) * 4.0);
    float joint = max(smoothstep(0.43 - fw.x, 0.47 + fw.x, c.x), smoothstep(0.38 - fw.y, 0.46 + fw.y, c.y)) * visible;
    float3 h = Hash33(float3(cell, seed));
    float replaced = step(0.985, h.z);

    float3 glaze = tint * lerp(0.86, 1.1, h.x) * lerp(0.8, 1.05, large);
    glaze = lerp(glaze, Luminance(glaze) * float3(1.0, 0.98, 0.95) * 0.9, replaced * 0.6);
    float3 grout = lerp(float3(0.24, 0.235, 0.22), tint * 0.5, 0.3) * lerp(0.7, 1.0, large);

    VilleMaterial m;
    m.Albedo = lerp(glaze, grout, joint * 0.7) * lerp(1.0, 0.8, dirt * saturate(1.0 - large));
    m.Roughness = lerp(lerp(0.2, 0.34, h.y) + replaced * 0.2, 0.85, joint);
    m.Normal = MatReliefNormal(f, relief, normalize(f.N + (f.Along * (h.x - 0.5) + f.Up * (h.y - 0.5)) * 0.03 * visible));
    // L'émail n'est jamais plan : une ondulation douce, qui fait onduler les reflets d'un carreau à l'autre.
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteMap.Sample(AnisoWrap, f.P / 0.9 + seed * 0.29).rg, 0.06 * MatFineSeen(relief.Pixel, 0.003));
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.0028, 0.8);
    MatRainOnFace(m, f, world, top, seed, lerp(0.15, 0.9, joint), dirt);
    return m;
}

// Traînée de rouille sur le support, sous une pièce de métal. below : mètres sous la pièce ; across : mètres en travers, depuis son axe.
void MatRustStain(inout VilleMaterial m, float across, float below, float halfWidth, float reach, float seed)
{
    if (below < 0.0 || below > reach)
    {
        return;
    }

    float noise = MatRustMap.SampleLevel(AnisoWrap, float2(across * 2.6 + seed, below * 0.21), 2.0).a;
    float width = halfWidth * lerp(0.5, 1.0, noise);
    float stain = smoothstep(width, width * 0.2, abs(across)) * smoothstep(reach, reach * 0.15, below) * lerp(0.35, 0.8, noise);
    m.Albedo = lerp(m.Albedo, m.Albedo * float3(0.8, 0.52, 0.32) + float3(0.04, 0.012, 0.0), stain);
}

// ---------------------------------------------------------------------------------------------------------------
// Le métal.
// ---------------------------------------------------------------------------------------------------------------

// Hauteur du métal en un point (m) : couche de peinture intacte, écailles de rouille d'après leur épaisseur.
float MatRustHeight(float4 tile, float reach, float paint)
{
    float rust = smoothstep(reach - 0.1, reach + 0.08, tile.a);
    float intact = 1.0 - smoothstep(reach - 0.16, reach - 0.1, tile.a);
    return paint * intact * 0.00025 + rust * tile.b * 0.0006;
}

// Métal rouillé. age : 0 = presque neuf, 1 = tout rouillé. paint : albédo de la peinture, a = 0 pour de l'acier nu sans peinture.
VilleMaterial MatRustedMetal(float3 world, float3 n, float seed, float age, float4 paint)
{
    MatFrame f = MatMakeFrame(world, n);
    float2 uv = f.P / MatRustTile + frac(seed * 0.2719) * float2(5.0, 11.0);
    float4 tile = MatRustMap.Sample(AnisoWrap, uv);
    float large = MatConcreteMap.Sample(AnisoWrap, f.P / 7.0 + seed * 0.71).a;

    // Le niveau de rouille monte vers le bas, où l'eau reste.
    float wetFoot = smoothstep(1.6, 0.0, world.y) * 0.12;
    float reach = 1.0 - saturate(age + (large - 0.5) * 0.5 + wetFoot);
    float rust = smoothstep(reach - 0.1, reach + 0.08, tile.a);
    float bare = smoothstep(reach - 0.16, reach - 0.1, tile.a) * (1.0 - rust) * 0.6;

    // Rouille : mélange d'oxydes, du brun noir à l'orangé selon l'épaisseur des écailles. L'acier mis à nu autour d'une tache est
    // terni, jamais un liseré clair.
    float3 oxide = lerp(float3(0.1, 0.043, 0.022), float3(0.36, 0.16, 0.06), saturate(tile.b * 1.2));
    float3 steel = lerp(float3(0.56, 0.57, 0.58), float3(0.3, 0.29, 0.28), bare);

    VilleMaterial m;
    float painted = paint.a * (1.0 - rust) * (1.0 - bare);
    m.Albedo = lerp(lerp(steel, paint.rgb, painted), oxide, rust);

    // La rouille suit l'eau : des coulures verticales et fines partent des taches et descendent sur la peinture.
    float runs = MatRustMap.Sample(AnisoWrap, float2(uv.x * 1.3, uv.y * 0.07) + 3.7).a;
    float drip = smoothstep(0.58, 0.9, runs) * saturate(age * 1.5 + 0.2) * (1.0 - rust) * (0.5 + 0.5 * large);
    m.Albedo = lerp(m.Albedo, m.Albedo * float3(0.62, 0.42, 0.28) + float3(0.03, 0.01, 0.0), drip * 0.55);
    m.Metallic = saturate(1.0 - painted - rust);
    m.Roughness = lerp(lerp(0.42 + 0.2 * large, 0.34, painted), lerp(0.76, 0.96, tile.b), rust);
    m.Normal = MatDetailNormal(f, tile.rg, lerp(0.28, 1.2, rust));
#ifndef MAUS_LIGHT
    // Épaisseur : la peinture fait une marche d'un quart de millimètre à son bord, la rouille gonfle en cloques. Pente lue sur un
    // millimètre ou un pixel ; rien quand le pixel couvre plus de 4 mm.
    float pixel = max(length(fwidth(f.P)), 1e-5);
    float2 uvX = ddx(uv);
    float2 uvY = ddy(uv);
    [branch]
    if (pixel < 0.004 && CameraPos.y > 0.0)
    {
        float e = max(pixel, 0.001);
        float4 tx = MatRustMap.SampleGrad(AnisoWrap, uv + float2(e / MatRustTile, 0.0), uvX, uvY);
        float4 ty = MatRustMap.SampleGrad(AnisoWrap, uv + float2(0.0, e / MatRustTile), uvX, uvY);
        float h0 = MatRustHeight(tile, reach, paint.a);
        float2 slope = float2(MatRustHeight(tx, reach, paint.a) - h0, MatRustHeight(ty, reach, paint.a) - h0) / e;
        m.Normal = normalize(m.Normal - (f.Along * slope.x + f.Up * slope.y) * saturate(2.0 - pixel / 0.002));
    }
#endif
    m.Wet = 0.0;
    m.Emissive = 0.0;

    // Sous la pluie : la rouille boit, la peinture et l'acier perlent ; sur une face verticale, l'eau fraîche ruisselle.
    if (abs(m.Normal.y) < 0.35)
    {
        MatFreshWater(m, world, rust * 0.9);
    }
    else
    {
        MatDampen(m, Weather.y * lerp(0.55, 0.9, rust), rust * 0.9, lerp(0.22, 0.42, rust));
    }

    return m;
}

// Profondeur d'une lame de tôle (m) : bombée, avec un pli creux et étroit entre deux lames. coordinate et period : mètres.
float MatSlatDepth(float coordinate, float period, float amplitude)
{
    return amplitude * (1.0 - sqrt(max(sin(PI * frac(coordinate / period)), 0.0)));
}

// Tôle ondulée : relief calculé, sans géométrie, par parallaxe le long des ondes (vue d'en dessous, une lame cache le pli de la
// suivante) et ombre propre vers le lampadaire le plus proche. coordinate : mètres dans le sens des ondes ; period : mètres ;
// steep : pente la plus forte des flancs.
void MatCorrugate(inout VilleMaterial m, MatFrame f, float coordinate, float period, float steep, bool acrossUp)
{
    float3 axis = acrossUp ? f.Up : f.Along;
    float pixel = max(fwidth(coordinate), 1e-5);
    float visible = saturate(1.5 - pixel / period * 3.0);
    float amplitude = period * steep * 0.22;
    float c = coordinate;
    float shadow = 1.0;
#ifndef MAUS_LIGHT
    [branch]
    if (visible > 0.0 && CameraPos.y > 0.0)
    {
        float3 v = normalize(f.World - CameraPos);
        float along = dot(v, axis) / max(-dot(v, f.N), 0.07);
        float spanned = amplitude * abs(along) / pixel;
        float steps = clamp(ceil(spanned * 2.0), 6.0, 32.0);
        float stepDepth = amplitude / steps;
        float d = 0.0;
        float surface = MatSlatDepth(c, period, amplitude);
        float prevC = c;
        float prevGap = surface;
        [loop]
        for (float i = 0.0; i < steps && surface > d; i += 1.0)
        {
            prevC = c;
            prevGap = surface - d;
            c += along * stepDepth;
            d += stepDepth;
            surface = MatSlatDepth(c, period, amplitude);
        }

        float gap = surface - d;
        c = lerp(prevC, c, saturate(prevGap / max(prevGap - gap, 1e-6)));
        c = lerp(coordinate, c, saturate(spanned - 0.3));

        float4 light = MatMainLight(f.World);
        float lz = dot(light.xyz, f.N);
        float depth = MatSlatDepth(c, period, amplitude);
        [branch]
        if (lz > 0.03 && light.w > 0.0 && depth > amplitude * 0.05)
        {
            float toward = clamp(dot(light.xyz, axis) / lz, -6.0, 6.0);
            float blocked = 0.0;
            [unroll]
            for (int s = 1; s <= 6; s++)
            {
                float rise = depth * s / 6.0;
                blocked = max(blocked, saturate((depth - rise - MatSlatDepth(c + toward * rise, period, amplitude)) / (amplitude * 0.15)));
            }

            shadow = 1.0 - blocked * light.w * 0.85;
        }
    }
#endif
    float e = max(pixel, period * 0.02);
    float slope = (MatSlatDepth(c + e, period, amplitude) - MatSlatDepth(c - e, period, amplitude)) / (2.0 * e);
    m.Normal = normalize(m.Normal + axis * clamp(slope, -1.5, 1.5) * visible);
    float groove = saturate(MatSlatDepth(c, period, amplitude) / amplitude);
    // Le pli garde la saleté et l'ombre ; une lame lointaine ne garde que sa teinte moyenne.
    m.Albedo *= lerp(0.88, lerp(1.0, 0.55, groove * groove) * lerp(1.0, shadow, 0.7), visible);
}

// ---------------------------------------------------------------------------------------------------------------
// Le verre et les néons.
// ---------------------------------------------------------------------------------------------------------------

// behind : lumière qui vient de l'intérieur (déjà calculée par le module). La vitre la filtre et lui ajoute ce que la pluie y dessine.
VilleMaterial MatGlass(float3 world, float3 n, float seed, float3 behind, float time)
{
    MatFrame f = MatMakeFrame(world, n);
    float2 p = f.P + seed * 0.31;
    float3 drops = MatDropLayer(p, time, 0.045, 1.0);
#ifndef MAUS_LIGHT
    float3 small = MatDropLayer(p + 0.37, time * 0.6, 0.021, 2.0);
    drops = float3(drops.xy + small.xy * (1.0 - drops.z), saturate(drops.z + small.z));
#endif
    float dust = MatConcreteMap.Sample(AnisoWrap, f.P / 2.3).a;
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
