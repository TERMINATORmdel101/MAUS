// Échafaudage (VilleBoxBatch en C#) : des boîtes pour prouver la route. Chaque module le remplace par sa vraie géométrie.
#ifndef MAUS_VILLE_BOXES_HLSLI
#define MAUS_VILLE_BOXES_HLSLI
#include "ville_common.hlsli"

struct VilleBox
{
    float4 Center;      // centre (xyz), tirage (w)
    float4 HalfSize;
    float4 Color;       // albédo (rgb), rugosité (a)
    float4 Emissive;
};

StructuredBuffer<VilleBox> Boxes : register(t0);

struct BoxVertex
{
    float3 Position : POSITION;
    float3 Normal : NORMAL;
};

struct BoxPixel
{
    float4 Position : SV_Position;
    float3 World : TEXCOORD0;
    float3 Normal : TEXCOORD1;
    nointerpolation float4 Color : COLOR0;
    nointerpolation float4 Emissive : COLOR1;
    nointerpolation float Seed : COLOR2;
};

BoxPixel BoxVS(BoxVertex v, uint instance : SV_InstanceID)
{
    BoxPixel o;
    VilleBox box = Boxes[instance];
    o.World = box.Center.xyz + v.Position * box.HalfSize.xyz;
    o.Position = mul(float4(o.World, 1.0), ViewProj);
    o.Normal = v.Normal;
    o.Color = box.Color;
    o.Emissive = box.Emissive;
    o.Seed = box.Center.w;
    return o;
}

#endif
