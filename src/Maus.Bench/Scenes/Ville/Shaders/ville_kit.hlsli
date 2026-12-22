// Benchmark MAUS, ville : pièces de géométrie (VilleKit en C#). Sommet : place, normale, coordonnées, matière ; instance : trois axes, deux
// couleurs, paramètres. KitMaterial relie un numéro de matière (VilleMat en C#, mêmes numéros) à la bibliothèque des matériaux : table dans PLAN.md.
// Couleur.a = hauteur du mur (top), Trim.a = saleté (0-1), pour la brique et le béton. Paramètres : x = tirage, y = matière, z et w libres.
#ifndef MAUS_VILLE_KIT_HLSLI
#define MAUS_VILLE_KIT_HLSLI
#include "ville_common.hlsli"
#include "ville_lights.hlsli"
#include "ville_materials.hlsli"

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

// Le pont entre la géométrie et les matériaux : un seul endroit pour lire le numéro d'une matière.
VilleMaterial KitMaterial(KitPixel p)
{
    int material = (int)(p.Material + 0.5);
    float3 n = p.Normal;
    float3 world = p.World;
    float top = p.Color.a;
    float dirt = p.Trim.a;
    switch (material)
    {
        case MAT_BRICK:
            return MatBrick(world, n, p.Seed, top, dirt);
        case MAT_CONCRETE:
            return MatConcrete(world, n, p.Seed, top, dirt);
        case MAT_PLASTER:
            return MatPlaster(world, n, p.Seed, top, dirt, p.Color.rgb);
        case MAT_STONE:
            return MatCurb(world, n, Time);
        case MAT_ZINC:
            return MatRustedMetal(world, n, p.Seed, 0.15, 0.0.xxxx);
        case MAT_IRON:
            return MatRustedMetal(world, n, p.Seed, 0.6, float4(p.Color.rgb, 1.0));
        case MAT_GALVANIZED:
            return MatRustedMetal(world, n, p.Seed, 0.3, 0.0.xxxx);
        case MAT_SHUTTER:
        case MAT_LOUVRE:
        {
            VilleMaterial m = MatRustedMetal(world, n, p.Seed, material == MAT_SHUTTER ? -0.25 : 0.35, float4(p.Color.rgb, 0.9));
            MatCorrugate(m, MatMakeFrame(world, n), world.y, 0.09, 0.5, true);
            return m;
        }
        case MAT_GLASS:
            return MatGlass(world, n, p.Seed, p.Color.rgb, Time);
        case MAT_SHOPGLASS:
            return MatGlass(world, n, p.Seed, p.Trim.rgb, Time);
        case MAT_TILE:
            return MatTile(world, n, p.Seed, top, dirt, p.Color.rgb);
        case MAT_CURTAIN:
            return KitFlat(p, p.Color.rgb, 0.8, 0.0, 0.6);
        case MAT_PLASTIC:
        case MAT_ROADSIGN:
            return KitFlat(p, p.Color.rgb, 0.35, 0.0, 0.0);
        case MAT_VOID:
            return KitFlat(p, 0.005.xxx, 0.9, 0.0, 0.0);
        case MAT_WOOD:
        case MAT_DOOR:
            return KitFlat(p, p.Color.rgb, 0.55, 0.0, 0.3);
        case MAT_FELT:
            return KitFlat(p, 0.03.xxx, 0.9, 0.0, 0.8);
        case MAT_TRIM:
            return KitFlat(p, p.Trim.rgb, 0.5, 0.0, 0.2);
        case MAT_AWNING:
            return KitFlat(p, p.Color.rgb, 0.7, 0.0, 0.7);
        case MAT_PROXY:
            return KitFlat(p, p.Color.rgb, 0.8, 0.0, 0.5);
        case MAT_EMISSIVE:
        case MAT_SIGNAL:
        case MAT_VENDING:
        case MAT_VENDINGSAMPLE:
            return KitLit(p, p.Color.rgb);
        case MAT_VENDINGCASE:
        case MAT_VENDINGPANEL:
            // Le dessin des distributeurs est dans ville_props.hlsl ; ici, la tôle laquée seule.
            return KitFlat(p, p.Trim.rgb, 0.3, 0.0, 0.0);
        case MAT_FOLIAGE:
            return KitFlat(p, p.Color.rgb, 0.45, 0.0, 0.4);
        case MAT_BLINK:
            return KitLit(p, p.Color.rgb * VilleSignFlicker((uint)p.Seed, Time));
        default:
            return KitFlat(p, 0.2.xxx, 0.8, 0.0, 0.5);
    }
}

// Passe 3 : une pièce vue dans le sol, avec la lumière du module Lumières, jamais une ambiance à part.
float3 KitMirrorColor(VilleMaterial m, float3 world)
{
    return m.Emissive + MirrorShade(m.Albedo, m.Roughness, m.Metallic, m.Normal, world);
}

#endif
