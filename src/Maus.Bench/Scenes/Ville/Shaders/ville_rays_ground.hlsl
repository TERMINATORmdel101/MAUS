// Benchmark MAUS, ville : le sol vu par un rayon (ville_rays_shade.hlsli) : une vitre, un poteau, une tôle qui reflète la rue à ses pieds.
#include "ville_rays_shade.hlsli"

[numthreads(64, 1, 1)]
void TouchedCS(uint3 id : SV_DispatchThreadID)
{
    uint4 row;
    if (ReadLine(id, SORT_GROUND, SORT_GROUND, row))
    {
        float2 at = float2(row.y & 0x3FFFu, row.y >> 14) / GroundSteps * GroundSpan + GroundOrigin;
        float3 world = float3(at.x, 0.0, at.y);
        bool sidewalk = RayOnSidewalk(at);
        world.y = sidewalk ? StreetShape.y : 0.0;
        RayEye = world - UnpackUnit(row.z) * LineLength(row);
        VilleMaterial m;
        if (sidewalk)
        {
            m = MatSidewalk(world, Time, 0.0);
        }
        else
        {
            m = MatAsphaltPainted(world, Time, 0.0, 0.0, 0.0);
        }

        LightTouched(row, m, world);
    }
}
