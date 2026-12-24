// Benchmark MAUS, ville : débris vus par un rayon (ville_rays_shade.hlsli) : mêmes matières que dans l'image (DebrisMaterial).
#include "ville_rays_shade.hlsli"
#include "ville_debris.hlsli"

[numthreads(64, 1, 1)]
void TouchedCS(uint3 id : SV_DispatchThreadID)
{
    uint4 row;
    if (ReadLine(id, SORT_DEBRIS, SORT_DEBRIS, row))
    {
        KitPixel p = ReadTouched(row);
        LightTouched(row, DebrisMaterial(p), p.World);
    }
}
