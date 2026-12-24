// Benchmark MAUS, ville : immeubles vus par un rayon (ville_rays_shade.hlsli), avec leurs pièces et leurs boutiques derrière les vitres.
#include "ville_rays_shade.hlsli"
#include "ville_buildings.hlsl"

[numthreads(64, 1, 1)]
void TouchedCS(uint3 id : SV_DispatchThreadID)
{
    uint4 row;
    if (ReadLine(id, SORT_BUILDING_FIRST, SORT_BUILDING_LAST, row))
    {
        KitPixel p = ReadTouched(row);
        LightTouched(row, BuildingMaterial(p), p.World);
    }
}
