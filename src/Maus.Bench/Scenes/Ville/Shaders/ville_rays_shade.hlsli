// Benchmark MAUS, ville : un point touché par un rayon et que l'image ne montre pas (module VilleRayReflections). La pièce est relue dans
// le tampon des rayons, comme si elle était dessinée là : même KitPixel, mêmes matières, mêmes lumières que dans l'image. Le regard part
// de la surface qui reflète (RayEye), pas de la caméra : la vue dans une pièce, la brillance d'une tôle sont celles que le reflet montre.
// Un calcul par famille de matières, sur sa part de la liste (ville_rays_list.hlsli) ; les registres des matières et des lumières sont ceux
// du dessin, la liste prend celui de la profondeur.
#ifndef MAUS_VILLE_RAYS_SHADE_HLSLI
#define MAUS_VILLE_RAYS_SHADE_HLSLI
#define MAUS_RAYS
#include "common.hlsli"

static float3 RayEye;
#define CameraPos RayEye
#include "ville_rays_list.hlsli"
#include "ville_kit.hlsli"

StructuredBuffer<uint4> Lines : register(t8);
RWStructuredBuffer<uint> Shaded : register(u0);     // lumière rendue à chaque rayon (PackLight)
RWStructuredBuffer<uint> Counts : register(u1);

// Module0 : comme pour ville_rays_sort.hlsl ; z = lignes que la liste peut contenir, w = bande (BandLine).

// Dérivées d'écran des shaders de pièces (fenêtres, textes, façades peintes) : elles n'ont pas de sens entre deux rayons voisins. La
// largeur du rayon les remplace ; toutes ces places sont en mètres.
float RayStep(float value)
{
    return MatRayFootprint;
}

float2 RayStep(float2 value)
{
    return MatRayFootprint;
}

float2 RayStepX(float2 value)
{
    return float2(MatRayFootprint, 0.0);
}

float2 RayStepY(float2 value)
{
    return float2(0.0, MatRayFootprint);
}

#define fwidth(value) RayStep(value)
#define ddx(value) RayStepX(value)
#define ddy(value) RayStepY(value)

// La ligne de ce fil, parmi les points des sortes first à last ; faux au bout de cette bande de la liste.
bool ReadLine(uint3 id, uint first, uint last, out uint4 row)
{
    row = 0u;
    uint start = Counts[COUNT_START + first];
    uint end = min(Counts[COUNT_START + last + 1u], (uint)Module0.z);
    uint place;
    if (!BandLine(id.x, max(end, start) - start, Module0.w, place))
    {
        return false;
    }

    row = Lines[start + place];
    MatRayFootprint = LineWidth(row);
    return true;
}

float3 InstancePart(uint at)
{
    return asfloat(RayData[at].xyz);
}

// La pièce touchée, comme KitVS l'aurait posée : la face du maillage (VilleRayFace), puis la pièce placée (VilleInstance).
KitPixel ReadTouched(uint4 row)
{
    uint4 header = RayData[0];
    uint i = header.y + (LineWhat(row) - 2u) * 3u;
    uint4 a = RayData[i];
    uint4 ab = RayData[i + 1u];
    float3 ac = asfloat(RayData[i + 2u].xyz);
    float u = (row.y & 0xFFFFu) / 65535.0;
    float v = (row.y >> 16) / 65535.0;
    float w = 1.0 - u - v;

    uint face = header.z + ab.w * 3u;
    uint piece = header.w + a.w * 6u;
    uint4 f0 = RayData[face];
    float4 f1 = asfloat(RayData[face + 1u]);
    float2 f2 = asfloat(RayData[face + 2u].xy);
    float3 n = UnpackUnit(f0.x) * w + UnpackUnit(f0.y) * u + UnpackUnit(f0.z) * v;
    float3 x = InstancePart(piece);
    float3 y = InstancePart(piece + 1u);
    float3 z = InstancePart(piece + 2u);
    float4 params = asfloat(RayData[piece + 5u]);
    float material = asfloat(f0.w);

    KitPixel p;
    p.World = asfloat(a.xyz) + asfloat(ab.xyz) * u + ac * v;
    p.Position = float4(row.w & 0xFFFu, LineTarget(row) >> 12, 0.0, 1.0);
    p.Normal = normalize(n.x * x / max(dot(x, x), 1e-6) + n.y * y / max(dot(y, y), 1e-6) + n.z * z / max(dot(z, z), 1e-6));
    p.UV = f1.xy * w + f1.zw * u + f2 * v;
    p.Material = material < 0.0 ? params.y : material;
    p.Seed = params.x;
    p.Color = asfloat(RayData[piece + 3u]);
    p.Trim = asfloat(RayData[piece + 4u]);
    p.Extra = params.zw;
    RayEye = p.World - UnpackUnit(row.z) * LineLength(row);
    return p;
}

// La lumière qui part de ce point vers la surface qui le reflète : l'éclairage de l'image (toutes les sources de sa zone, ombres fixes des
// lampadaires), puis la brume jusqu'à elle.
void LightTouched(uint4 row, VilleMaterial m, float3 world)
{
    float roughness;
    float specularKeep;
    WetSpecular(m.Roughness, m.Wet, m.Normal.y, roughness, specularKeep);
    float3 light = ShadeLightsFull(m.Albedo, roughness, m.Metallic, m.Normal, world, 0.9, HashU(LineTarget(row)) * (TAU / 4294967296.0), specularKeep);
    Shaded[LineTarget(row)] = PackLight(RayMist(CapMirror(m.Emissive + light), RayEye, world) * LinePart(row));
}

#endif
