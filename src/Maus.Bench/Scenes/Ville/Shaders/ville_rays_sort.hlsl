// Benchmark MAUS, ville : range les points touchés par sorte de matière (ville_rays_list.hlsli). Dans l'ordre : compter chaque sorte et
// dresser la liste des rayons qui repartent (PlanCS, puis BounceCS les lance et compte ce qu'ils touchent), en déduire où chaque sorte
// commence (StartCS), et écrire chaque point à sa place (ListCS, ListBounceCS). Les groupes travaillent sans ordre fixe, et la liste change
// donc d'une image à l'autre ; mais chaque ligne dit à quel rayon rendre sa lumière : l'image, elle, est toujours la même.
#include "ville_rays_list.hlsli"

Texture2D<float4> FirstHits : register(t1);
Texture2D<float4> FirstPaths : register(t2);
StructuredBuffer<uint4> BounceRows : register(t3);  // points touchés au second rebond, dans l'ordre des rayons
RWStructuredBuffer<uint4> List : register(u0);
RWStructuredBuffer<uint> Bounces : register(u0);    // pixels dont le rayon repart
RWStructuredBuffer<uint> Counts : register(u1);
RWStructuredBuffer<uint> Shaded : register(u2);     // lumière rendue à chaque rayon

// Module0 : largeur et hauteur des images de rayons, lignes de la liste, premier groupe de cette bande (calculs sur une liste).

// Une case de plus que les sortes : les rayons qui repartent.
groupshared uint GroupCount[SORT_COUNT + 1u];
groupshared uint GroupStart[SORT_COUNT + 1u];

[numthreads(8, 8, 1)]
void PlanCS(uint3 id : SV_DispatchThreadID, uint local : SV_GroupIndex)
{
    if (local <= SORT_COUNT)
    {
        GroupCount[local] = 0u;
    }

    GroupMemoryBarrierWithGroupSync();
    bool again = false;
    uint place = 0u;
    uint pixel = id.y * (uint)Module0.x + id.x;
    if (all(id.xy < (uint2)Module0.xy))
    {
        Shaded[pixel * 2u] = 0u;
        Shaded[pixel * 2u + 1u] = 0u;
        float4 hit = FirstHits.Load(int3(id.xy, 0));
        uint sort = SortOf(hit);
        if (sort < SORT_COUNT)
        {
            InterlockedAdd(GroupCount[sort], 1u);
        }

        float3 normal;
        float spread;
        again = SecondBounce(HitWhat(hit.w), FirstPaths.Load(int3(id.xy, 0)).xyz, normal, spread) > 0.0;
        if (again)
        {
            InterlockedAdd(GroupCount[SORT_COUNT], 1u, place);
        }
    }

    GroupMemoryBarrierWithGroupSync();
    if (local < SORT_COUNT && GroupCount[local] > 0u)
    {
        InterlockedAdd(Counts[local], GroupCount[local]);
    }

    if (local == SORT_COUNT && GroupCount[SORT_COUNT] > 0u)
    {
        InterlockedAdd(Counts[COUNT_BOUNCES], GroupCount[SORT_COUNT], GroupStart[SORT_COUNT]);
    }

    GroupMemoryBarrierWithGroupSync();
    if (again)
    {
        Bounces[GroupStart[SORT_COUNT] + place] = pixel;
    }
}

[numthreads(1, 1, 1)]
void StartCS()
{
    uint start = 0u;
    [loop]
    for (uint i = 0u; i < SORT_COUNT; i++)
    {
        Counts[COUNT_START + i] = start;
        Counts[COUNT_NEXT + i] = start;
        start += Counts[i];
    }

    Counts[COUNT_START + SORT_COUNT] = start;
}

// Place d'un point dans sa sorte : son rang dans le groupe, puis la part de liste que le groupe a prise.
void OpenGroup(uint local)
{
    if (local < SORT_COUNT)
    {
        GroupCount[local] = 0u;
        GroupStart[local] = 0u;
    }
}

void TakePlaces(uint local)
{
    if (local < SORT_COUNT && GroupCount[local] > 0u)
    {
        InterlockedAdd(Counts[COUNT_NEXT + local], GroupCount[local], GroupStart[local]);
    }
}

[numthreads(8, 8, 1)]
void ListCS(uint3 id : SV_DispatchThreadID, uint local : SV_GroupIndex)
{
    OpenGroup(local);
    GroupMemoryBarrierWithGroupSync();
    uint sort = SORT_COUNT;
    uint place = 0u;
    float4 hit = 0.0;
    if (all(id.xy < (uint2)Module0.xy))
    {
        hit = FirstHits.Load(int3(id.xy, 0));
        sort = SortOf(hit);
        if (sort < SORT_COUNT)
        {
            InterlockedAdd(GroupCount[sort], 1u, place);
        }
    }

    GroupMemoryBarrierWithGroupSync();
    TakePlaces(local);
    GroupMemoryBarrierWithGroupSync();
    if (sort < SORT_COUNT && GroupStart[sort] + place < (uint)Module0.z)
    {
        List[GroupStart[sort] + place] = PackLine(hit, FirstPaths.Load(int3(id.xy, 0)), (id.y * (uint)Module0.x + id.x) * 2u, 1.0);
    }
}

[numthreads(64, 1, 1)]
void ListBounceCS(uint3 id : SV_DispatchThreadID, uint local : SV_GroupIndex)
{
    OpenGroup(local);
    GroupMemoryBarrierWithGroupSync();
    uint sort = SORT_COUNT;
    uint place = 0u;
    uint4 row = 0u;
    uint i = id.x + (uint)Module0.w * 64u;
    if (i < Counts[COUNT_BOUNCES])
    {
        row = BounceRows[i];
        sort = LineSort(row);
        if (sort < SORT_COUNT)
        {
            InterlockedAdd(GroupCount[sort], 1u, place);
        }
    }

    GroupMemoryBarrierWithGroupSync();
    TakePlaces(local);
    GroupMemoryBarrierWithGroupSync();
    if (sort < SORT_COUNT && GroupStart[sort] + place < (uint)Module0.z)
    {
        List[GroupStart[sort] + place] = row;
    }
}
