// Benchmark MAUS, ville : passe 1, champs d'eau du processeur (tampons) vers des textures que la carte peut filtrer.
// L'interface de la carte n'envoie pas de texture pendant une image : les données arrivent en tampon, recopiées ici par un dessin.
#include "ville_common.hlsli"

StructuredBuffer<uint> Packed : register(t0);   // deux entiers de 16 bits par case (VilleField2 en C#)
Texture2D<float2> Finer : register(t1);

// Module0 : x = largeur du champ, y et z = valeur d'une unité pour chacun des deux nombres.
float2 CopyPS(FullscreenOut input) : SV_Target
{
    uint2 cell = uint2(input.Position.xy);
    uint value = Packed[cell.y * (uint)Module0.x + cell.x];
    int low = int(value << 16) >> 16;
    int high = int(value) >> 16;
    return float2(low, high) * Module0.yz;
}

// Niveau suivant des ondulations : une lecture bilinéaire au centre de quatre cases, carte torique.
float2 DownPS(FullscreenOut input) : SV_Target
{
    return Finer.SampleLevel(LinearWrap, input.UV, 0);
}
