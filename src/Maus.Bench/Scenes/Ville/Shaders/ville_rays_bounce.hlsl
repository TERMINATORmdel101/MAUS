// Benchmark MAUS, ville : le second rebond des reflets (module VilleRayReflections). Une vitre, le sol mouillé, vus dans un reflet, reflètent à
// leur tour. Un pixel sur six seulement en a un : les rayons qui repartent sont d'abord mis en liste (PlanCS), et la carte ne traite ici
// que des groupes pleins. Ce que l'image montre rend sa lumière aussitôt ; le reste devient une ligne, à ranger puis à éclairer.
#include "ville_rays_follow.hlsli"

Texture2D<float4> FirstHits : register(t4);     // ce que le premier rayon a touché, et d'où il venait
Texture2D<float4> FirstPaths : register(t5);
StructuredBuffer<uint> Bounces : register(t6);  // les pixels dont le rayon repart
RWStructuredBuffer<uint4> BounceRows : register(u0);
RWStructuredBuffer<uint> Counts : register(u1);
RWStructuredBuffer<uint> Shaded : register(u2);

// Module0 : comme pour ville_rays_sort.hlsl ; x = largeur des images de rayons, w = premier groupe de cette bande.
groupshared uint GroupCount[SORT_COUNT];

[numthreads(64, 1, 1)]
void BounceCS(uint3 id : SV_DispatchThreadID, uint local : SV_GroupIndex)
{
    if (local < SORT_COUNT)
    {
        GroupCount[local] = 0u;
    }

    GroupMemoryBarrierWithGroupSync();
    uint i = id.x + (uint)Module0.w * 64u;
    if (i < Counts[COUNT_BOUNCES])
    {
        uint pixel = Bounces[i];
        uint width = (uint)Module0.x;
        int3 at = int3(pixel % width, pixel / width, 0);
        float4 first = FirstHits.Load(at);
        float4 path = FirstPaths.Load(at);
        float3 normal;
        float spread;
        float part = SecondBounce(HitWhat(first.w), path.xyz, normal, spread);
        path.xyz = normalize(path.xyz);

        // La brume du premier trajet passe aussi sur cette lumière-là.
        float height = max(first.y - path.y * path.w, 0.0);
        part *= exp(-0.005 * (1.0 + 0.5 * exp(-height / 1.4)) * path.w);
        TraceOut second = Follow(first.xyz + normal * 0.012, reflect(path.xyz, normal), 0.0, HitWidth(first.w) / PixelAngle(), spread, 0.0, true, at.xy + 0.5);
        uint sort = SortOf(second.Hit);
        uint target = pixel * 2u + 1u;
        uint4 row = 0u;
        if (sort < SORT_COUNT)
        {
            row = PackLine(second.Hit, second.Path, target, part);
            InterlockedAdd(GroupCount[sort], 1u);
        }
        else
        {
            Shaded[target] = PackLight(CapMirror(second.Light.rgb) * part);
        }

        BounceRows[i] = row;
    }

    GroupMemoryBarrierWithGroupSync();
    if (local < SORT_COUNT && GroupCount[local] > 0u)
    {
        InterlockedAdd(Counts[local], GroupCount[local]);
    }
}
