// Benchmark MAUS 2.0, « Aube en montagne » : flou du lointain (choix d'image : un lointain granuleux et flou). Une demi-image
// floutée, puis posée sur l'image d'après la distance de chaque pixel : net jusqu'à 12 km, de plus en plus doux au-delà. Code original (GPL-3.0).
#include "common.hlsli"

Texture2D Source : register(t0);
Texture2D<float> Distance : register(t1);

// Réduction : tente de 4 × 4 texels de l'image entière, décalée d'un demi-texel, vers la demi-image.
float4 ReducePS(FullscreenOut input) : SV_Target
{
    float2 texel = InvResolution;
    float3 sum = 0.0;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            float w = (x == 0 ? 2.0 : 1.0) * (y == 0 ? 2.0 : 1.0);
            sum += Source.SampleLevel(LinearClamp, input.UV + float2(x, y) * texel * 2.0, 0).rgb * w;
        }
    }
    return float4(sum / 16.0, 1.0);
}

// Pose : la demi-image lue en croix (flou un peu plus large), opacité d'après la distance.
float4 ComposePS(FullscreenOut input) : SV_Target
{
    float d = Distance.Load(int3(input.Position.xy, 0));
    float2 texel = InvResolution * 2.0;
    float3 blur = Source.SampleLevel(LinearClamp, input.UV, 0).rgb * 0.4;
    blur += Source.SampleLevel(LinearClamp, input.UV + float2(texel.x, 0), 0).rgb * 0.15;
    blur += Source.SampleLevel(LinearClamp, input.UV - float2(texel.x, 0), 0).rgb * 0.15;
    blur += Source.SampleLevel(LinearClamp, input.UV + float2(0, texel.y), 0).rgb * 0.15;
    blur += Source.SampleLevel(LinearClamp, input.UV - float2(0, texel.y), 0).rgb * 0.15;
    float amount = d > 5e5 ? 0.25 : saturate((d - 12000.0) / 30000.0) * 0.65;
    return float4(blur, amount);
}
