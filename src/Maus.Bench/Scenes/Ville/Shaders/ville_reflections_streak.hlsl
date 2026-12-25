// Benchmark MAUS, ville : traînées des reflets en mode léger (VilleMirrorReflections), à la taille de l'image du sol (demi-image), avant le
// reflet du sol. Quatre niveaux de plus en plus longs, chacun tiré du précédent par un flou de Gauss le long de la verticale de l'écran
// (vers le point de fuite des verticales), à peine élargi en travers : la largeur d'un reflet rugueux vaut sa longueur fois le sinus de
// l'angle du regard sur le sol.
// Rien n'est lu au-dessus de l'horizon (directions sous le sol) ni hors de l'image du sol : le poids se répartit sur le reste.
#include "ville_reflections_common.hlsli"

Texture2D<float4> Source : register(t0);    // niveau précédent, image dans le sol (niveau 0) pour le premier, image HDR pour la recopie
Texture2D<float4> Lit : register(t1);       // image éclairée : sa luminance va dans l'alpha de chaque niveau

// Module0 : largeur, hauteur, 1 / largeur, 1 / hauteur de la cible. Module1 : x = écart type ajouté le long de la traînée (pixels),
// y = 1 pour le premier niveau, qui lit l'image du sol et la plafonne (CapMirror).

static const int StreakTaps = 9;

// Image éclairée (lumières, ruelle, objets) en demi-résolution : une lecture au coin de quatre pixels en fait la moyenne exacte. Elle sert
// aux vitres (reflet à l'écran, sans reflet de reflet) et à la part du reflet dans le mouvement.
float4 CopyPS(FullscreenOut input) : SV_Target
{
    float3 c = Source.SampleLevel(LinearClamp, input.UV, 0).rgb;
    return float4(c, Luminance(c));
}

float4 StreakPS(FullscreenOut input) : SV_Target
{
    float2 uv = input.UV;
    float2 texel = Module0.zw;
    float sigma = Module1.x;

    float2 along = StreakDirection(uv, NadirPoint(), Module0.xy);
    float2 across = float2(-along.y, along.x);
    float3 horizon = HorizonLine(Module0.xy);

    // En travers : sinus de l'angle du regard sur le sol. Au loin la traînée n'est pas plus large que la source.
    float2 side = across * sigma * saturate(-ViewRayDirection(uv).y) * texel;
    float2 stride = along * (sigma * 2.6 / ((StreakTaps - 1) / 2)) * texel;

    float3 sum = 0.0;
    float weight = 0.0;
    [unroll]
    for (int i = 0; i < StreakTaps; i++)
    {
        float k = i - (StreakTaps - 1) / 2;
        float2 p = uv + stride * k;
        float w = exp(-0.5 * (2.6 * k / ((StreakTaps - 1) / 2)) * (2.6 * k / ((StreakTaps - 1) / 2)));
        float below = dot(float3(p, 1.0), horizon) < -0.5 ? 1.0 : 0.0;
        float inside = all(p > 0.0) && all(p < 1.0) ? 1.0 : 0.0;
        w *= below * inside;
        float3 a = Source.SampleLevel(LinearClamp, p + side, 0).rgb;
        float3 b = Source.SampleLevel(LinearClamp, p - side, 0).rgb;
        float3 c = Module1.y > 0.5 ? CapMirror(a) + CapMirror(b) : a + b;
        sum += c * (0.5 * w);
        weight += w;
    }

    float3 color = weight > 1e-4 ? sum / weight : 0.0;
    return float4(color, Lit.SampleLevel(LinearClamp, uv, 0).a);
}
