// Benchmark MAUS, ville : niveaux flous de l'image dans le sol (VilleMirrorChain, juste après la passe 3). Même filtre de 13
// lectures que le halo (post.hlsl) ; à la première réduction, moyenne pondérée et plafond : un néon d'un pixel ne clignote pas.
#include "ville_common.hlsli"

Texture2D<float4> Finer : register(t0);     // Module0 : largeur, hauteur, 1/largeur, 1/hauteur du niveau lu

static const float BrightLimit = 40.0;

float3 Limited(float3 c)
{
    return c * min(1.0, BrightLimit / max(Luminance(c), 1e-4));
}

float3 Weighted(float3 a, float3 b, float3 c, float3 d)
{
    float wa = 1.0 / (1.0 + Luminance(a));
    float wb = 1.0 / (1.0 + Luminance(b));
    float wc = 1.0 / (1.0 + Luminance(c));
    float wd = 1.0 / (1.0 + Luminance(d));
    return (a * wa + b * wb + c * wc + d * wd) / (wa + wb + wc + wd);
}

float4 Reduce(float2 uv, bool first)
{
    float2 t = Module0.zw;
    float3 a = Finer.SampleLevel(LinearClamp, uv + t * float2(-2, -2), 0).rgb;
    float3 b = Finer.SampleLevel(LinearClamp, uv + t * float2(0, -2), 0).rgb;
    float3 c = Finer.SampleLevel(LinearClamp, uv + t * float2(2, -2), 0).rgb;
    float3 d = Finer.SampleLevel(LinearClamp, uv + t * float2(-2, 0), 0).rgb;
    float3 e = Finer.SampleLevel(LinearClamp, uv, 0).rgb;
    float3 f = Finer.SampleLevel(LinearClamp, uv + t * float2(2, 0), 0).rgb;
    float3 g = Finer.SampleLevel(LinearClamp, uv + t * float2(-2, 2), 0).rgb;
    float3 h = Finer.SampleLevel(LinearClamp, uv + t * float2(0, 2), 0).rgb;
    float3 i = Finer.SampleLevel(LinearClamp, uv + t * float2(2, 2), 0).rgb;
    float3 j = Finer.SampleLevel(LinearClamp, uv + t * float2(-1, -1), 0).rgb;
    float3 k = Finer.SampleLevel(LinearClamp, uv + t * float2(1, -1), 0).rgb;
    float3 l = Finer.SampleLevel(LinearClamp, uv + t * float2(-1, 1), 0).rgb;
    float3 m = Finer.SampleLevel(LinearClamp, uv + t * float2(1, 1), 0).rgb;
    float3 result;
    if (first)
    {
        result = Weighted(j, k, l, m) * 0.5
            + Weighted(a, b, d, e) * 0.125 + Weighted(b, c, e, f) * 0.125
            + Weighted(d, e, g, h) * 0.125 + Weighted(e, f, h, i) * 0.125;
        result = Limited(result);
    }
    else
    {
        result = (j + k + l + m) * 0.125 + (a + c + g + i) * 0.03125 + (b + d + f + h) * 0.0625 + e * 0.125;
    }

    return float4(max(result, 0.0), 1.0);
}

float4 FirstDownPS(FullscreenOut input) : SV_Target
{
    return Reduce(input.UV, true);
}

float4 DownPS(FullscreenOut input) : SV_Target
{
    return Reduce(input.UV, false);
}
