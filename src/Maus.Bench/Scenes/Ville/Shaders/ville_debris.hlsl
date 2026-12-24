// Benchmark MAUS, ville : déchets et débris mouillés posés par VilleDebris. Passe 4 (G-buffer) et passe 3 (image dans le sol) ; la passe 2
// (ombres) prend KitShadowVS.
#include "ville_kit.hlsli"
#include "ville_debris.hlsli"

GBufferOut OpaquePS(KitPixel input)
{
    VilleMaterial m = DebrisMaterial(input);
    return PackMaterial(m, input.World);
}

float4 MirrorPS(KitPixel input) : SV_Target
{
    VilleMaterial m = DebrisMaterial(input);
    return float4(KitMirrorColor(m, input.World), 1.0);
}
