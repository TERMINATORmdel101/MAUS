// Benchmark MAUS, ville : enseignes vues par un rayon (ville_rays_shade.hlsli) : leur vrai texte, leur couleur, leurs pannes. Carte des
// signes en t1, comme pour VilleSigns ; la table des enseignes est dans le tampon des rayons.
#include "ville_rays_shade.hlsli"
#include "ville_signs.hlsl"

[numthreads(64, 1, 1)]
void TouchedCS(uint3 id : SV_DispatchThreadID)
{
    uint4 row;
    if (ReadLine(id, SORT_SIGN, SORT_SIGN, row))
    {
        KitPixel p = ReadTouched(row);
        LightTouched(row, SignMaterial(p, float2(MatRayFootprint, 0.0), float2(0.0, MatRayFootprint), true), p.World);
    }
}
