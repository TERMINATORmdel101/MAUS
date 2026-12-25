// Benchmark MAUS, ville : mobilier vu par un rayon (ville_rays_shade.hlsli) : distributeurs, feux, panneaux, feuillage. Carte des petits
// textes en t1, comme pour VilleProps.
#include "ville_rays_shade.hlsli"

// Ici n'arrivent que les matières propres au mobilier (SORT_PROP) : KitMaterial n'aurait que ces deux réponses à leur donner. Tout le
// reste de la bibliothèque, recopié à chaque appel, ferait un shader trois fois plus long.
VilleMaterial PropKitMaterial(KitPixel p)
{
    if ((int)(p.Material + 0.5) == MAT_ROADSIGN)
    {
        return KitFlat(p, p.Color.rgb, 0.35, 0.0, 0.0);
    }

    return KitLit(p, p.Color.rgb);
}

#define KitMaterial PropKitMaterial
#include "ville_props.hlsl"

[numthreads(64, 1, 1)]
void TouchedCS(uint3 id : SV_DispatchThreadID)
{
    uint4 row;
    if (ReadLine(id, SORT_PROP, SORT_PROP, row))
    {
        KitPixel p = ReadTouched(row);
        LightTouched(row, PropMaterial(p), p.World);
    }
}
