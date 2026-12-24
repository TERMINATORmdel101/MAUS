// Benchmark MAUS, ville : sol (module VilleStreet). Chaussée en asphalte mouillé avec ses marquages, ses plaques et ses grilles ; trottoirs
// en dalles de béton ; tranches en pierre. L'eau se lit par ville_water.hlsli (dans ville_materials.hlsli). Boîte 0 : la chaussée ; 1 : trottoirs.
#include "ville_boxes.hlsli"
#include "ville_materials.hlsli"
#include "ville_ground_damage.hlsli"
#include "ville_ground_road.hlsli"
#include "ville_ground_walk.hlsli"
#include "ville_ground_street.hlsli"

GBufferOut OpaquePS(BoxPixel input)
{
    if (input.Normal.y < 0.5)
    {
        VilleMaterial side = MatCurb(input.World, input.Normal, Time);
        return PackMaterial(side, input.World);
    }

    float warmth = StreetWarmth(input.World.xz);
    if (input.Seed > 0.5)
    {
        VilleMaterial walk = MatSidewalk(input.World, Time, warmth);
        return MatPackGround(walk, input.World, GroundFlood);
    }

    VilleMaterial m = MatAsphaltPainted(input.World, Time, StreetPaint(input.World.xz), StreetChannel(input.World.xz), warmth);
    StreetFixtures(m, input.World.xz);
    return MatPackGround(m, input.World, GroundFlood);
}
