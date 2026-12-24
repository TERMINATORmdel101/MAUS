// Benchmark MAUS, ville : la ruelle vue par un rayon (ville_rays_shade.hlsli) : ses murs et leurs traces, ses néons, ses verres allumés.
// Les lampes, les traces et les traits des néons (VilleAlley.Build) passent en t1 : t0 porte la géométrie des rayons.
#include "ville_rays_shade.hlsli"
#include "ville_rooms.hlsli"
#include "ville_contact.hlsli"

// Module0 sert à la liste ; la ruelle y lisait ses murs : sud, nord, fond (VilleAlley, vérifié par VilleRayonsTests).
static const float4 AlleyWalls = float4(0.0, 119.1, 123.45, 31.0);
#define Module0 AlleyWalls
#define t0 t1
#include "ville_alley.hlsl"

[numthreads(64, 1, 1)]
void TouchedCS(uint3 id : SV_DispatchThreadID)
{
    uint4 row;
    if (ReadLine(id, SORT_ALLEY, SORT_ALLEY, row))
    {
        KitPixel p = ReadTouched(row);
        LightTouched(row, AlleyMaterial(p), p.World);
    }
}
