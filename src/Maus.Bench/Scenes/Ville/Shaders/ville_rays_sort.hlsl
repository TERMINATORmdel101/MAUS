// Benchmark MAUS, ville : range les points touchés par sorte de matière (ville_rays_list.hlsli). Trois calculs : compter chaque sorte,
// en déduire où chacune commence, puis écrire chaque point à sa place. Les groupes travaillent sans ordre fixe, et la liste change donc
// d'une image à l'autre ; mais chaque ligne dit à quel rayon rendre sa lumière : l'image, elle, est toujours la même.
#include "ville_rays_list.hlsli"

Texture2D<float4> FirstHits : register(t1);
Texture2D<float4> FirstPaths : register(t2);
Texture2D<float4> SecondHits : register(t3);
Texture2D<float4> SecondPaths : register(t4);
RWStructuredBuffer<uint4> List : register(u0);
RWStructuredBuffer<uint> Counts : register(u1);

// Module0 : largeur et hauteur des images de rayons, lignes de la liste.

groupshared uint GroupCount[SORT_COUNT];
groupshared uint GroupStart[SORT_COUNT];

// Sorte du point touché ; SORT_COUNT s'il n'a rien à éclairer.
uint SortOf(float4 hit)
{
    uint what = HitWhat(hit.w);
    if (hit.w <= 0.0 || what == 0u)
    {
        return SORT_COUNT;
    }

    return what == 1u ? SORT_GROUND : RayData[RayData[0].y + (what - 2u) * 3u + 2u].w >> 8;
}

[numthreads(8, 8, 1)]
void CountCS(uint3 id : SV_DispatchThreadID, uint local : SV_GroupIndex)
{
    if (local < SORT_COUNT)
    {
        GroupCount[local] = 0u;
    }

    GroupMemoryBarrierWithGroupSync();
    if (all(id.xy < (uint2)Module0.xy))
    {
        uint a = SortOf(FirstHits.Load(int3(id.xy, 0)));
        uint b = SortOf(SecondHits.Load(int3(id.xy, 0)));
        if (a < SORT_COUNT)
        {
            InterlockedAdd(GroupCount[a], 1u);
        }

        if (b < SORT_COUNT)
        {
            InterlockedAdd(GroupCount[b], 1u);
        }
    }

    GroupMemoryBarrierWithGroupSync();
    if (local < SORT_COUNT && GroupCount[local] > 0u)
    {
        InterlockedAdd(Counts[local], GroupCount[local]);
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

[numthreads(8, 8, 1)]
void ListCS(uint3 id : SV_DispatchThreadID, uint local : SV_GroupIndex)
{
    if (local < SORT_COUNT)
    {
        GroupCount[local] = 0u;
        GroupStart[local] = 0u;
    }

    GroupMemoryBarrierWithGroupSync();
    uint2 sorts = SORT_COUNT;
    uint2 places = 0u;
    float4 first = 0.0;
    float4 second = 0.0;
    if (all(id.xy < (uint2)Module0.xy))
    {
        first = FirstHits.Load(int3(id.xy, 0));
        second = SecondHits.Load(int3(id.xy, 0));
        sorts = uint2(SortOf(first), SortOf(second));
        if (sorts.x < SORT_COUNT)
        {
            InterlockedAdd(GroupCount[sorts.x], 1u, places.x);
        }

        if (sorts.y < SORT_COUNT)
        {
            InterlockedAdd(GroupCount[sorts.y], 1u, places.y);
        }
    }

    GroupMemoryBarrierWithGroupSync();
    if (local < SORT_COUNT && GroupCount[local] > 0u)
    {
        uint start;
        InterlockedAdd(Counts[COUNT_NEXT + local], GroupCount[local], start);
        GroupStart[local] = start;
    }

    GroupMemoryBarrierWithGroupSync();
    uint target = (id.y * (uint)Module0.x + id.x) * 2u;
    if (sorts.x < SORT_COUNT)
    {
        uint place = GroupStart[sorts.x] + places.x;
        if (place < (uint)Module0.z)
        {
            List[place] = PackLine(first, FirstPaths.Load(int3(id.xy, 0)), target);
        }
    }

    if (sorts.y < SORT_COUNT)
    {
        uint place = GroupStart[sorts.y] + places.y;
        if (place < (uint)Module0.z)
        {
            List[place] = PackLine(second, SecondPaths.Load(int3(id.xy, 0)), target + 1u);
        }
    }
}
