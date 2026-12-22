// Benchmark MAUS, ville : traînées des reflets (module VilleReflections), à la taille de l'image du sol (pleine résolution avec son bord
// de garde, demie en mode léger), avant le reflet du sol. Quatre niveaux
// de plus en plus longs, chacun tiré du précédent par un flou de Gauss le long de la verticale de l'écran (vers le point de fuite des
// verticales), à peine élargi en travers : la largeur d'un reflet rugueux vaut sa longueur fois le sinus de l'angle du regard sur le sol,
// un huitième au plus hors mode léger (table de PLAN.md).
// Rien n'est lu au-dessus de l'horizon (directions sous le sol) ni hors de l'image du sol : le poids se répartit sur le reste.
#include "ville_reflections_common.hlsli"

Texture2D<float4> Source : register(t0);    // niveau précédent, image dans le sol (niveau 0) pour le premier, image HDR pour la recopie
Texture2D<float4> Lit : register(t1);       // image éclairée, à la taille du cadre : sa luminance va dans l'alpha de chaque niveau

// Module0 : largeur, hauteur, 1 / largeur, 1 / hauteur de la cible. Module1 : x = écart type ajouté le long de la traînée (pixels),
// y = 1 pour le premier niveau, qui lit l'image du sol et la plafonne (CapMirror), z = largeur la plus grande rapportée à la longueur,
// w = 1 pour les quatre écarts en travers (sinon deux). Module2 : passage de l'écran à l'image du sol (MirrorFromScreen).

// En travers, deux lectures par pas le long de la traînée, à ±0,45 puis ±1,34 écart type d'un pas à l'autre : quatre points de variance 1,
// le même étalement qu'un flou de Gauss, sans le double contour de deux lectures à ±1 quand la traînée s'élargit.
static const float AcrossNear = 0.4472;
static const float AcrossFar = 1.3416;

#ifdef MAUS_LIGHT
static const int StreakTaps = 9;
#else
static const int StreakTaps = 15;
#endif

// Image éclairée (lumières, ruelle, objets), à la taille du cadre de l'image du sol : recopie exacte en pleine résolution ; en demi-résolution,
// une lecture au coin de quatre pixels en fait la moyenne exacte. Elle sert aux vitres (reflet à l'écran, sans reflet de reflet) et à
// la part du reflet dans le mouvement.
float4 CopyPS(FullscreenOut input) : SV_Target
{
    float3 c = Source.SampleLevel(LinearClamp, input.UV, 0).rgb;
    return float4(c, Luminance(c));
}

float4 StreakPS(FullscreenOut input) : SV_Target
{
    // uv : dans l'image du sol ; screen : le même point à l'écran, hors du cadre dans le bord de garde. Même densité de pixels.
    float4 window = Module2;
    float2 uv = input.UV;
    float2 screen = ScreenFromMirror(uv, window);
    float2 texel = Module0.zw;
    float2 frame = Module0.xy * window.xy;
    float sigma = Module1.x;

    float2 along = StreakDirection(screen, NadirPoint(), frame);
    float2 across = float2(-along.y, along.x);
    float3 horizon = HorizonLine(frame);

    // En travers : sinus de l'angle du regard sur le sol, borné (Module1.z). Au loin la traînée n'est pas plus large que la source ;
    // tout près, elle reste une traînée au lieu de devenir une tache.
    float sinE = min(saturate(-ViewRayDirection(screen).y), Module1.z);
    float2 side = across * sigma * sinE * texel;
    float2 stride = along * (sigma * 2.6 / ((StreakTaps - 1) / 2)) * texel;
    float near = lerp(1.0, AcrossNear, Module1.w);
    float far = lerp(1.0, AcrossFar, Module1.w);

    float3 sum = 0.0;
    float weight = 0.0;
    [unroll]
    for (int i = 0; i < StreakTaps; i++)
    {
        float k = i - (StreakTaps - 1) / 2;
        float2 p = uv + stride * k;
        float w = exp(-0.5 * (2.6 * k / ((StreakTaps - 1) / 2)) * (2.6 * k / ((StreakTaps - 1) / 2)));
        float below = dot(float3(ScreenFromMirror(p, window), 1.0), horizon) < -0.5 ? 1.0 : 0.0;
        float inside = all(p > 0.0) && all(p < 1.0) ? 1.0 : 0.0;
        w *= below * inside;
        float2 offset = side * ((i & 1) != 0 ? far : near);
        float3 a = Source.SampleLevel(LinearClamp, p + offset, 0).rgb;
        float3 b = Source.SampleLevel(LinearClamp, p - offset, 0).rgb;
        float3 c = Module1.y > 0.5 ? CapMirror(a) + CapMirror(b) : a + b;
        sum += c * (0.5 * w);
        weight += w;
    }

    float3 color = weight > 1e-4 ? sum / weight : 0.0;
    return float4(color, Lit.SampleLevel(LinearClamp, screen, 0).a);
}
