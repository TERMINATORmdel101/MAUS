// Benchmark MAUS, ville : pièces de géométrie (VilleKit en C#). Sommet : place, normale, coordonnées, matière ; instance : trois axes, deux
// couleurs, paramètres. KitMaterial relie un numéro de matière (VilleMat en C#, mêmes numéros) à la bibliothèque des matériaux : table dans PLAN.md.
// Murs : Couleur.rgb = teinte, Couleur.a = hauteur (top), Trim.a = recette de l'immeuble et saleté (VilleWallRecipe). Métaux : Trim.a = âge.
// Paramètres : x = tirage, y = matière, z et w libres.
#ifndef MAUS_VILLE_KIT_HLSLI
#define MAUS_VILLE_KIT_HLSLI
#include "ville_common.hlsli"
#include "ville_lights.hlsli"
#include "ville_materials.hlsli"
#include "ville_goods.hlsli"

#define MAT_BRICK 0
#define MAT_CONCRETE 1
#define MAT_PLASTER 2
#define MAT_TILE 3
#define MAT_STONE 4
#define MAT_ZINC 5
#define MAT_CURTAIN 6
#define MAT_IRON 7
#define MAT_GALVANIZED 8
#define MAT_PLASTIC 9
#define MAT_VOID 10
#define MAT_WOOD 11
#define MAT_FELT 12
#define MAT_TRIM 13
#define MAT_GLASS 14
#define MAT_SHOPGLASS 15
#define MAT_SHUTTER 16
#define MAT_AWNING 17
#define MAT_EMISSIVE 18
#define MAT_DOOR 19
#define MAT_LOUVRE 20
#define MAT_PROXY 21
#define MAT_BLINK 22
#define MAT_ROADSIGN 23
#define MAT_SIGNAL 24
#define MAT_VENDING 25
#define MAT_VENDINGCASE 26
#define MAT_VENDINGSAMPLE 27
#define MAT_VENDINGPANEL 28
#define MAT_FOLIAGE 29

struct KitVertex
{
    float3 Position : POSITION;
    float3 Normal : NORMAL;
    float2 UV : TEXCOORD0;
    float Material : TEXCOORD1;     // -1 : la matière de l'instance
    float4 AxisX : TEXCOORD2;       // w : translation
    float4 AxisY : TEXCOORD3;
    float4 AxisZ : TEXCOORD4;
    float4 Color : TEXCOORD5;
    float4 Trim : TEXCOORD6;
    float4 Params : TEXCOORD7;
};

struct KitPixel
{
    float4 Position : SV_Position;
    float3 World : TEXCOORD0;
    float3 Normal : TEXCOORD1;
    float2 UV : TEXCOORD2;
    nointerpolation float Material : TEXCOORD3;
    nointerpolation float Seed : TEXCOORD4;
    nointerpolation float4 Color : COLOR0;
    nointerpolation float4 Trim : COLOR1;
    nointerpolation float2 Extra : TEXCOORD5;   // Params.zw de l'instance : libres pour le module qui dessine
};

float3 KitWorld(KitVertex v)
{
    return float3(
        v.Position.x * v.AxisX.x + v.Position.y * v.AxisY.x + v.Position.z * v.AxisZ.x + v.AxisX.w,
        v.Position.x * v.AxisX.y + v.Position.y * v.AxisY.y + v.Position.z * v.AxisZ.y + v.AxisY.w,
        v.Position.x * v.AxisX.z + v.Position.y * v.AxisY.z + v.Position.z * v.AxisZ.z + v.AxisZ.w);
}

KitPixel KitVS(KitVertex v)
{
    KitPixel o;
    o.World = KitWorld(v);
    o.Position = mul(float4(o.World, 1.0), ViewProj);
    // La profondeur se tire de la distance (w) : sommées chacune de leur côté, les deux s'arrondissent différemment, et deux faces à quelques
    // millimètres l'une de l'autre se croisent dès vingt mètres.
    o.Position.z = Proj._43 - Proj._33 * o.Position.w;
    float3 x = v.AxisX.xyz / max(dot(v.AxisX.xyz, v.AxisX.xyz), 1e-6);
    float3 y = v.AxisY.xyz / max(dot(v.AxisY.xyz, v.AxisY.xyz), 1e-6);
    float3 z = v.AxisZ.xyz / max(dot(v.AxisZ.xyz, v.AxisZ.xyz), 1e-6);
    o.Normal = normalize(v.Normal.x * x + v.Normal.y * y + v.Normal.z * z);
    o.UV = v.UV;
    o.Material = v.Material < 0.0 ? v.Params.y : v.Material;
    o.Seed = v.Params.x;
    o.Color = v.Color;
    o.Trim = v.Trim;
    o.Extra = v.Params.zw;
    return o;
}

// Passe 2 : b0 porte la matrice de la lumière.
float4 KitShadowVS(KitVertex v) : SV_Position
{
    return mul(float4(KitWorld(v), 1.0), ViewProj);
}

// Une matière sans fonction à elle dans la bibliothèque : teinte unie, avec la pluie sur ce qui regarde vers le haut.
VilleMaterial KitFlat(KitPixel p, float3 albedo, float roughness, float metallic, float porosity)
{
    VilleMaterial m;
    m.Albedo = albedo;
    m.Roughness = roughness;
    m.Normal = p.Normal;
    m.Wet = 0.3 * Weather.y;
    m.Metallic = metallic;
    m.Emissive = 0.0;
    MatRainOnTop(m, p.World, porosity);
    return m;
}

VilleMaterial KitLit(KitPixel p, float3 emissive)
{
    VilleMaterial m = KitFlat(p, 0.02.xxx, 0.4, 0.0, 0.0);
    m.Emissive = emissive;
    return m;
}

// Trait d'un faux caractère : 1 dans le trait, bord adouci sur la taille d'un pixel (blur, dans les mêmes unités).
float KitStroke(float distance, float halfWidth, float blur)
{
    return saturate((halfWidth - distance) / max(blur, 1e-4) + 0.5);
}

// Distance d'un point aux bords de sa face (m), le long de u puis de v. Une boîte étirée porte des coordonnées de 0 à 1 ; les autres pièces
// les portent en mètres, et seul leur bord zéro est connu. 50 sur une surface courbe, sans coordonnées et sous un rayon : pas d'arête à user.
float2 KitEdge(KitPixel p)
{
#ifdef MAUS_RAYS
    return 50.0;
#else
    // Gradient des coordonnées le long de la surface, d'après ceux de l'écran (M. Mikkelsen, « Bump mapping unparametrized surfaces », 2010).
    float3 wx = ddx(p.World);
    float3 wy = ddy(p.World);
    float3 n = p.Normal;
    float3 r1 = cross(wy, n);
    float3 r2 = cross(n, wx);
    float2 ux = ddx(p.UV);
    float2 uy = ddy(p.UV);
    float area = max(abs(dot(wx, r1)), 1e-12);
    float2 rate = max(float2(length(ux.x * r1 + uy.x * r2), length(ux.y * r1 + uy.y * r2)) / area, 1e-3);
    float2 low = rate < 1.5e-3 ? 50.0 : p.UV / rate;
    float2 high = abs(rate - 1.0) < 0.004 ? 50.0 : (1.0 - p.UV) / rate;
    bool flat = dot(fwidth(n), 1.0) < 1e-3;
    return flat ? max(min(low, high), 0.0) : 50.0;
#endif
}

// Les bords d'une face debout dans les coordonnées de son mur (MatMakeFrame) : x0, y0, x1, y1, en mètres ; très loin là où KitEdge ne les
// connaît pas non plus.
float4 KitSpan(KitPixel p)
{
#ifdef MAUS_RAYS
    return float4(-1e5, -1e5, 1e5, 1e5);
#else
    float2 at = float2(abs(p.Normal.x) >= abs(p.Normal.z) ? p.World.z : p.World.x, p.World.y);
    float4 d = float4(ddx(at), ddy(at));
    float2 ux = ddx(p.UV);
    float2 uy = ddy(p.UV);
    float area = d.x * d.w - d.y * d.z;
    area = abs(area) < 1e-14 ? 1e-14 : area;
    float2 rate = float2(ux.x * d.w - uy.x * d.y, uy.y * d.x - ux.y * d.z) / area;
    rate = abs(rate) < 1e-4 ? 1e-4 : rate;
    float2 a = at - p.UV / rate;
    float2 b = at + (abs(abs(rate) - 1.0) < 0.004 ? sign(rate) * 1e5 : (1.0 - p.UV) / rate);
    return float4(min(a, b), max(a, b));
#endif
}

// Un mur : sa recette et sa saleté viennent de Trim.a, la grille de sa façade de Trim.rgb et d'Extra (ville_walls.hlsli).
VilleMaterial KitWall(KitPixel p, int material, float2 edge, float4 span)
{
    WallRecipe w = WallReadRecipe(p.Trim.a, p.Seed);
    WallSite s = WallReadSite(p.World, p.Normal, p.Trim.rgb, p.Extra, p.Color.a, w);
    bool known = p.Trim.a >= 1.0;
    if (known)
    {
        s.Corner = edge.x;
        s.Span = span;
    }

    float3 tint = known || material >= MAT_PLASTER ? p.Color.rgb : 1.0;
    return MatWall(material, p.World, p.Normal, p.Seed, w, s, tint);
}

// Un métal : family (METAL_), age et paint ; Trim.a dit l'âge dans sa fraction.
VilleMaterial KitMetal(KitPixel p, int family, float age, float3 paint, float2 edge)
{
    float foot = smoothstep(0.62, 0.02, p.World.y - 0.14);
    return MatMetal(p.World, p.Normal, p.Seed, family, age, paint, min(edge.x, edge.y), foot);
}

// État d'une pièce, le même de près et de loin : x = sorte (0 noire, 1 allumée, 2 télévision), y = intensité, z = rideau (0 à 3), w = teinte.
float4 RoomState(float seed, float level, float bay)
{
    float3 h = Hash33(float3(seed, level * 37.0 + 11.0, bay * 53.0 + 7.0));
    float kind = h.x < 0.36 ? 1.0 : (h.x < 0.41 ? 2.0 : 0.0);
    return float4(kind, lerp(0.3, 1.2, h.y), floor(h.z * 3.999), frac(h.z * 13.7));
}

// Lampes de la ville : ampoules à 2 700 K, blancs neutres, tubes fluorescents un peu verts vers 4 000 K, diodes froides vers 5 000 K.
float3 RoomTone(float pick)
{
    return pick < 0.45 ? float3(1.0, 0.66, 0.38) : (pick < 0.65 ? float3(1.0, 0.8, 0.6) : (pick < 0.85 ? float3(0.8, 0.95, 0.74) : float3(0.78, 0.88, 1.0)));
}

// Lumière d'une pièce vue de loin : la moyenne de ce que montre RoomRadiance.
float3 RoomAverage(float4 state)
{
    float curtain = state.z == 2.0 ? 0.8 : 1.0;
    if (state.x == 1.0)
    {
        return RoomTone(state.w) * state.y * 0.36 * curtain;
    }

    return state.x == 2.0 ? float3(0.05, 0.07, 0.13) : float3(0.004, 0.0045, 0.006);
}

// Rayon d'une pièce ronde (m), 0 pour les autres. Elle le range dans Extra.x (moins de 50 cm), et sa part d'autocollants dans Extra.y (moins
// de 1) ; ses faces planes, elles, ont des arêtes connues. Un mur range dans Extra la grille de ses fenêtres (WallReadSite), toujours hors de
// ces bornes : pris pour un poteau, il s'étirait en longues stries.
float KitRadius(float2 extra, float2 edge)
{
    return min(edge.x, edge.y) > 49.0 && extra.x < 0.5 && extra.y >= 0.0 && extra.y < 1.0 ? max(extra.x, 0.0) : 0.0;
}

// Le pont entre la géométrie et les matériaux : un seul endroit pour lire le numéro d'une matière. Chaque famille n'y est appelée qu'une fois.
VilleMaterial KitMaterial(KitPixel p)
{
    int material = (int)(p.Material + 0.5);
    float3 n = p.Normal;
    float3 world = p.World;
    float2 edge = KitEdge(p);
    float4 span = KitSpan(p);
    float old = p.Trim.a > 0.0 ? frac(p.Trim.a) : 0.4;
#ifndef MAUS_RAYS
    MatRound = KitRadius(p.Extra, edge);
#endif
#ifdef MAUS_RAYS
    // Un rayon ne trace pas la pièce derrière une fenêtre : il en voit la lumière moyenne. Color porte alors ses mesures (VilleBuildings).
    if (material == MAT_GLASS && p.Color.a > 5.0)
    {
        p.Color.rgb = RoomAverage(RoomState(p.Seed, p.Extra.x, p.Extra.y));
    }
#endif

    // Trim, sans rien dans Trim.a : du plastique. Avec : du métal ; sa partie entière est la famille.
    bool dressed = material == MAT_TRIM && p.Trim.a > 0.0;
    int family = -1;
    float age = old;
    float3 paint = p.Color.rgb;
    if (material == MAT_ZINC)
    {
        family = p.Extra.x > 0.5 ? METAL_PAINTED : METAL_GALVANIZED;
        age = 0.3 + 0.65 * old;
    }
    else if (material == MAT_IRON)
    {
        family = METAL_PAINTED;
        age = 0.35 + 0.6 * old;
    }
    else if (material == MAT_GALVANIZED)
    {
        family = METAL_GALVANIZED;
        age = 0.2 + 0.6 * old;
    }
    else if (material == MAT_LOUVRE)
    {
        family = METAL_PAINTED;
    }
    else if (material == MAT_DOOR)
    {
        // Une porte d'immeuble : de la tôle ou du bois peints cent fois, le bas pris par les pieds.
        family = METAL_PAINTED;
        age = 0.3 + 0.5 * old;
    }
    else if (material == MAT_ROADSIGN)
    {
        family = METAL_PAINTED;
        age = 0.55 * old;
    }
    else if (dressed)
    {
        family = min((int)p.Trim.a, METAL_ALUMINIUM);
        paint = p.Trim.rgb;
    }

    VilleMaterial m;
    [branch]
    if (material <= MAT_TILE)
    {
        m = KitWall(p, material, edge, span);
    }
    else if (family >= 0)
    {
        m = KitMetal(p, family, age, paint, edge);
        if (material == MAT_LOUVRE)
        {
            MatCorrugate(m, MatMakeFrame(world, n), world.y, 0.09, 0.5, true);
        }
    }
    else if (material == MAT_SHUTTER)
    {
        m = MatShutter(world, n, p.Seed, old, p.Color.rgb, edge);
    }
    else if (material == MAT_AWNING)
    {
        m = MatCanvas(world, n, p.Seed, old, p.Color.rgb, p.UV.y);
    }
    else if (material == MAT_STONE)
    {
        m = MatCurb(world, n, Time);
    }
    else if (material == MAT_WOOD)
    {
        m = MatWood(p.UV, world, n, p.Seed, p.Color.rgb, old);
    }
    else if (material == MAT_PLASTIC || material == MAT_TRIM)
    {
        m = MatPlastic(world, n, p.Seed, material == MAT_TRIM ? p.Trim.rgb : p.Color.rgb, old, min(edge.x, edge.y));
    }
    else if (material == MAT_GLASS || material == MAT_SHOPGLASS)
    {
        m = MatGlass(world, n, p.Seed, material == MAT_GLASS ? p.Color.rgb : p.Trim.rgb, Time);
    }
    else
    {
        // Le reste n'a pas de matière à lui : une teinte, une rugosité, et la pluie.
        float3 albedo = p.Color.rgb;
        float roughness = 0.35;
        float porosity = 0.0;
        float3 light = 0.0;
        switch (material)
        {
            case MAT_CURTAIN:
                roughness = 0.8;
                porosity = 0.6;
                break;
            case MAT_VOID:
                albedo = 0.005;
                roughness = 0.9;
                break;
            case MAT_FELT:
                albedo = 0.03;
                roughness = 0.9;
                porosity = 0.8;
                break;
            case MAT_PROXY:
                roughness = 0.8;
                porosity = 0.5;
                break;
            case MAT_EMISSIVE:
            case MAT_SIGNAL:
            case MAT_VENDING:
            case MAT_VENDINGSAMPLE:
            case MAT_BLINK:
                albedo = 0.02;
                roughness = 0.4;
                light = p.Color.rgb * (material == MAT_BLINK ? VilleSignFlicker((uint)p.Seed, Time) : 1.0);
                break;
            case MAT_VENDINGCASE:
            case MAT_VENDINGPANEL:
                // Le dessin des distributeurs est dans ville_props.hlsl ; ici, la tôle laquée seule.
                albedo = p.Trim.rgb;
                roughness = 0.3;
                break;
            case MAT_FOLIAGE:
                roughness = 0.45;
                porosity = 0.4;
                break;
            default:
                albedo = 0.2;
                roughness = 0.8;
                porosity = 0.5;
                break;
        }

        m = KitFlat(p, albedo, roughness, 0.0, porosity);
        m.Emissive = light;
    }

    return m;
}

// Passe 3 : une pièce vue dans le sol, avec la lumière du module Lumières, jamais une ambiance à part.
float3 KitMirrorColor(VilleMaterial m, float3 world)
{
    return m.Emissive + MirrorShade(m.Albedo, m.Roughness, m.Metallic, m.Normal, world);
}

#endif
