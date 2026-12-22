// Benchmark MAUS, désert : grains de sable en l'air devant l'objectif (module DesertGrains), un à un, tels que le processeur les a calculés.
// Chacun s'étire sur son trajet pendant la pose (flou de mouvement), s'élargit en disque flou hors du plan net (profondeur de champ de
// l'objectif) et garde sa lumière : plus il s'étale, plus il pâlit. Éclairé par le soleil voilé, il brille quand on regarde vers le soleil
// (diffraction vers l'avant). Après le flou de l'objectif, avant le film : il n'est pas flouté deux fois.
#include "desert_common.hlsli"

// Module0 : x = diamètre du flou à l'infini (pixels), y = mise au point (m), z = temps de pose (s), w = force.

struct Grain
{
    float3 Position;
    float Radius;
    float3 Velocity;
    float Seed;
};

StructuredBuffer<Grain> Grains : register(t0);

struct GrainVertex
{
    float4 Position : SV_Position;
    float2 Local : TEXCOORD0;      // le long du trait (x, de 0 à la longueur) et en travers (y), en pixels
    float3 Shape : TEXCOORD1;      // x = longueur du trait, y = demi-largeur, z = part de lumière par pixel
    float3 Color : TEXCOORD2;
};

float2 ToPixels(float4 clip)
{
    return (clip.xy / clip.w * float2(0.5, -0.5) + 0.5) * Resolution;
}

GrainVertex GrainVS(uint vertexId : SV_VertexID, uint instance : SV_InstanceID)
{
    GrainVertex o = (GrainVertex)0;
    Grain g = Grains[instance];
    float shutterHalf = Module0.z * 0.5;
    float4 a = mul(float4(g.Position - g.Velocity * shutterHalf, 1.0), ViewProjNoJitter);
    float4 b = mul(float4(g.Position + g.Velocity * shutterHalf, 1.0), ViewProjNoJitter);
    float4 center = mul(float4(g.Position, 1.0), ViewProjNoJitter);
    if (a.w < 0.05 || b.w < 0.05)
    {
        o.Position = float4(0.0, 0.0, -1.0, 1.0);
        return o;
    }

    float2 pa = ToPixels(a);
    float2 pb = ToPixels(b);
    float z = center.w;

    // Taille du grain et disque de confusion, en pixels.
    float size = g.Radius * 2.0 * Proj[1][1] * Resolution.y * 0.5 / z;
    float blur = Module0.x * abs(z - Module0.y) / z;
    float radius = max(max(size, blur) * 0.5, 0.6);
    float2 axis = pb - pa;
    float span = max(sqrt(dot(axis, axis)), 1e-3);
    float2 along = axis / span;
    float2 across = float2(-along.y, along.x);

    uint corner = vertexId % 6u;
    float2 local = float2(corner == 1u || corner == 2u || corner == 4u ? 1.0 : 0.0, corner == 2u || corner == 4u || corner == 5u ? 1.0 : 0.0);
    float2 at = pa + along * (local.x * (span + 2.0 * radius) - radius) + across * ((local.y * 2.0 - 1.0) * (radius + 1.0));
    float2 ndc = at / Resolution * float2(2.0, -2.0) + float2(-1.0, 1.0);
    o.Position = float4(ndc * center.w, center.z, center.w);
    o.Local = float2(local.x * (span + 2.0 * radius) - radius, (local.y * 2.0 - 1.0) * (radius + 1.0));

    // Lumière du grain répartie sur sa trace : la surface du grain à l'écran, divisée par celle du trait.
    float area = 3.14159 * max(size * 0.5, 0.5) * max(size * 0.5, 0.5);
    float spread = (span + 2.0 * radius) * 2.0 * radius;
    // Dans le mur, la poussière entre le grain et l'objectif l'efface en quelques mètres, et il ne reçoit plus que la lumière sombre du
    // cœur de la tempête.
    float wall = WallShape(g.Position);
    float veil = exp(-(HazeSigma(g.Position) + 0.04 * wall) * z);
    o.Shape = float3(span, radius, saturate(area / spread) * Module0.w * veil);

    float3 view = normalize(g.Position - CameraPos);
    float forward = pow(saturate(dot(view, SunDir)), 5.0);
    float3 albedo = lerp(float3(0.62, 0.42, 0.26), float3(0.78, 0.62, 0.45), g.Seed);
    float3 sun = SunColor * SunTransmittance(g.Position);
    // Dans la tempête, le grain baigne dans la lumière que la poussière renvoie de partout : il reste plus clair que le sable posé.
    o.Color = albedo * (sun * (0.3 + 3.0 * forward) + SkyAmbient(g.Position) * (0.8 + 2.0 * StormStrength())) * (1.0 - 0.3 * wall);
    return o;
}

float4 GrainPS(GrainVertex input) : SV_Target
{
    // Distance au segment du trait, en pixels : bord adouci d'un pixel.
    float x = clamp(input.Local.x, 0.0, input.Shape.x);
    float d = length(float2(input.Local.x - x, input.Local.y));
    float cover = saturate(input.Shape.y + 0.5 - d) * input.Shape.z;
    return float4(input.Color * cover, cover * 0.85);
}
