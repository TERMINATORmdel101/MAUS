// Benchmark MAUS, ville : voile, reflets internes, grain (module VilleLensFilm).
// Reflets internes d'après l'image retournée autour du centre (principe présenté par J. Chapman, « Pseudo Lens Flare », 2013 ;
// implémentation écrite pour MAUS). Tout reste discret : l'image doit paraître filmée, pas décorée.
#include "common.hlsli"

cbuffer FilmConstants : register(b1)
{
    float4 SourceSize;  // largeur, hauteur, 1/largeur, 1/hauteur de la texture lue
    float4 Flare;       // x = seuil, y = taches, z = traînée, w = anneau
    float4 Film;        // x = grain, y = netteté, z = voile, w = grain des ombres
    float4 Extra;       // x = mélange des couleurs entre elles, y = saturation des surfaces, z = froid des ombres, w = saturation des sources
    float4 Balance;     // rgb = balance des blancs (luminance 1), w = halo rouge des hautes lumières
};

Texture2D<float4> Source : register(t0);
Texture2D<float4> Second : register(t1);
Texture2D<float4> Veil : register(t2);
Texture2D<float4> VeilWide : register(t3);

// ---------------------------------------------------------------------------------------------------------------
// Réductions. La première pondère chaque lecture par l'inverse de sa luminance : un point très brillant ne scintille pas.
// ---------------------------------------------------------------------------------------------------------------

float4 DownFirstPS(FullscreenOut input) : SV_Target
{
    float2 t = SourceSize.zw;
    float3 sum = 0.0;
    float total = 0.0;
    float2 offsets[4] = { float2(-1.0, -1.0), float2(1.0, -1.0), float2(-1.0, 1.0), float2(1.0, 1.0) };
    for (int i = 0; i < 4; i++)
    {
        float3 c = Source.SampleLevel(LinearClamp, input.UV + offsets[i] * t, 0).rgb;
        float w = 1.0 / (1.0 + Luminance(c) * 0.25);
        sum += c * w;
        total += w;
    }

    return float4(sum / total, 1.0);
}

float4 DownNextPS(FullscreenOut input) : SV_Target
{
    float2 t = SourceSize.zw;
    float3 sum = Source.SampleLevel(LinearClamp, input.UV + t * float2(-1.0, -1.0), 0).rgb
        + Source.SampleLevel(LinearClamp, input.UV + t * float2(1.0, -1.0), 0).rgb
        + Source.SampleLevel(LinearClamp, input.UV + t * float2(-1.0, 1.0), 0).rgb
        + Source.SampleLevel(LinearClamp, input.UV + t * float2(1.0, 1.0), 0).rgb;
    return float4(sum * 0.25, 1.0);
}

// ---------------------------------------------------------------------------------------------------------------
// Reflets internes : taches retournées autour du centre, anneau pâle, traînée horizontale très courte.
// ---------------------------------------------------------------------------------------------------------------

float3 Bright(float3 c)
{
    float l = Luminance(c);
    return c * saturate((l - Flare.x) / max(l, 1e-3)) / (1.0 + l * 0.12);
}

float EdgeFade(float2 uv)
{
    float2 inside = saturate(min(uv, 1.0 - uv) * 6.0);
    return inside.x * inside.y;
}

// Chaque tache : sa place le long de l'axe passant par le centre, sa teinte (traitements de surface des lentilles).
#define GHOSTS { \
    float4(1.00, 0.55, 0.40, 0.80), \
    float4(1.42, 0.30, 0.55, 0.90), \
    float4(0.62, 0.85, 0.60, 0.35), \
    float4(1.85, 0.75, 0.42, 0.30), \
    float4(0.30, 0.40, 0.65, 1.00), \
    float4(-0.45, 0.65, 0.50, 0.45), \
}

// Traînée : l'éblouissement sur la lentille frontale, légèrement froid.
float3 Streak(float2 at)
{
    float3 streak = 0.0;
    for (int i = -8; i <= 8; i++)
    {
        float2 uv = at + float2(i * 2.5 * SourceSize.z, 0.0);
        float w = exp(-(i * i) / 22.0);
        streak += Bright(Source.SampleLevel(LinearClamp, uv, 0).rgb) * w;
    }

    return streak * float3(0.72, 0.84, 1.0) * Flare.z / 8.0;
}

// Reflets des autres scènes (Terre, désert, trou noir, gouttes), dont les sources sont petites et loin des bords : les taches lisent
// l'image la plus réduite (t1, au 1/32), telle quelle.
float4 FlarePS(FullscreenOut input) : SV_Target
{
    float aspect = SourceSize.x / SourceSize.y;
    float2 toCenter = 0.5 - input.UV;
    float4 ghosts[6] = GHOSTS;
    float3 flare = 0.0;
    for (int i = 0; i < 6; i++)
    {
        float2 uv = 0.5 + toCenter * ghosts[i].x;
        float radial = 1.0 - smoothstep(0.1, 0.72, length((uv - 0.5) * float2(aspect, 1.0) / aspect * 1.6));
        flare += Bright(Second.SampleLevel(LinearClamp, uv, 0).rgb) * ghosts[i].yzw * radial * EdgeFade(uv);
    }

    flare *= Flare.y;

    // Anneau : ce qui se trouve à l'opposé, sur un cercle centré, large et à peine irisé : un arc-en-ciel net ferait truqué.
    float2 centred = toCenter * float2(aspect, 1.0);
    float away = max(length(centred), 1e-3);
    float2 ringUV = 0.5 + centred / away / float2(aspect, 1.0) * 0.40;
    float3 irise = exp(-pow((away - float3(0.395, 0.40, 0.405)) / 0.04, 2.0));
    flare += Bright(Second.SampleLevel(LinearClamp, ringUV, 0).rgb) * irise * Flare.w * EdgeFade(ringUV);
    flare += Streak(input.UV);
    return float4(flare, 1.0);
}

// La ville : ses enseignes sont grandes, proches et coupées par le bord de l'image. Lues telles quelles, leurs taches gardaient la forme des
// panneaux, coins compris, et passaient sur un mur sombre pour une erreur de dessin. Les sources sont donc d'abord étalées, une fois, sur
// un rond de sept points de l'image au 1/32 ; ce qui approche du bord s'efface en rond ; une grande enseigne ne compte guère plus qu'une petite.
float4 GhostSourcePS(FullscreenOut input) : SV_Target
{
    float3 sum = 0.0;
    float total = 0.0;
    [unroll]
    for (int y = -3; y <= 3; y++)
    {
        [unroll]
        for (int x = -3; x <= 3; x++)
        {
            float weight = max(1.0 - (x * x + y * y) / 12.0, 0.0);
            float2 uv = input.UV + float2(x, y) * SourceSize.zw;
            float inside = 1.0 - smoothstep(0.12, 0.95, length(uv * 2.0 - 1.0));
            sum += Bright(Source.SampleLevel(LinearClamp, uv, 0).rgb) * (weight * inside);
            total += weight;
        }
    }

    sum /= total;
    return float4(sum / (1.0 + 0.6 * Luminance(sum)), 1.0);
}

// Lecture douce d'une très petite image (spline cubique en quatre lectures filtrées) : agrandie, elle ne montre ni losanges ni arêtes.
float3 SmoothSecond(float2 uv, float2 size)
{
    float2 at = uv * size - 0.5;
    float2 cell = floor(at);
    float2 f = at - cell;
    float2 w0 = (1.0 - f) * (1.0 - f) * (1.0 - f) / 6.0;
    float2 w1 = (4.0 - 6.0 * f * f + 3.0 * f * f * f) / 6.0;
    float2 w3 = f * f * f / 6.0;
    float2 first = w0 + w1;
    float2 low = (cell - 0.5 + w1 / first) / size;
    float2 high = (cell + 1.5 + w3 / (1.0 - first)) / size;
    return lerp(
        lerp(Second.SampleLevel(LinearClamp, high, 0).rgb, Second.SampleLevel(LinearClamp, float2(low.x, high.y), 0).rgb, first.x),
        lerp(Second.SampleLevel(LinearClamp, float2(high.x, low.y), 0).rgb, Second.SampleLevel(LinearClamp, low, 0).rgb, first.x), first.y);
}

float4 SoftFlarePS(FullscreenOut input) : SV_Target
{
    float2 size;
    Second.GetDimensions(size.x, size.y);
    float2 toCenter = 0.5 - input.UV;
    float4 ghosts[6] = GHOSTS;
    float3 flare = 0.0;
    for (int i = 0; i < 6; i++)
    {
        flare += SmoothSecond(0.5 + toCenter * ghosts[i].x, size) * ghosts[i].yzw;
    }

    flare *= Flare.y;

    // Le même anneau que FlarePS, lu dans les sources étalées.
    float aspect = SourceSize.x / SourceSize.y;
    float2 centred = toCenter * float2(aspect, 1.0);
    float away = max(length(centred), 1e-3);
    float3 irise = exp(-pow((away - float3(0.395, 0.40, 0.405)) / 0.04, 2.0));
    flare += SmoothSecond(0.5 + centred / away / float2(aspect, 1.0) * 0.40, size) * irise * Flare.w;
    return float4(flare + Streak(input.UV), 1.0);
}

// ---------------------------------------------------------------------------------------------------------------
// Image complète, en lumière réelle : la courbe de type ACES vient ensuite, dans la chaîne commune.
// ---------------------------------------------------------------------------------------------------------------

// Grain de 1,5 pixel à 1440 lignes, renouvelé 24 fois par seconde : d'après le temps, jamais d'après le numéro de l'image.
float FilmGrain(float2 pixel)
{
    float2 cell = pixel * (1440.0 / Resolution.y) / 1.5;
    float2 whole = floor(cell);
    float2 f = cell - whole;
    f = f * f * (3.0 - 2.0 * f);
    float tick = floor(Time * 24.0);
    float a = Hash31(float3(whole, tick));
    float b = Hash31(float3(whole + float2(1.0, 0.0), tick));
    float c = Hash31(float3(whole + float2(0.0, 1.0), tick));
    float d = Hash31(float3(whole + float2(1.0, 1.0), tick));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y) * 2.0 - 1.0;
}

// Le canal le plus fort : borné, pour que sa valeur comprimée reste strictement sous 1.
float Peak(float3 c)
{
    return clamp(max(c.r, max(c.g, c.b)), 0.0, 1e4);
}

float Compress(float peak)
{
    return peak / (1.0 + peak);
}

// Netteté sur l'intensité comprimée, jamais canal par canal : un aplat ne change pas, un néon garde sa teinte et l'énergie qu'il donne au halo.
// Les bornes tiennent les extrêmes : un point isolé gagne au plus un tiers, un pixel voisin d'un tube perd au plus un quart.
float3 Sharpened(float3 color, float3 right, float3 left, float3 down, float3 up, float amount)
{
    float peak = Peak(color);
    float middle = Compress(peak);
    float around = (Compress(Peak(right)) + Compress(Peak(left)) + Compress(Peak(down)) + Compress(Peak(up))) * 0.25;
    float sharp = clamp(middle + (middle - around) * amount, middle * 0.75, middle + (1.0 - middle) * 0.25);
    return color * (sharp / (1.0 - sharp)) / max(peak, 1e-4);
}

float4 FilmPS(FullscreenOut input) : SV_Target
{
    int2 pixel = int2(input.Position.xy);
    float3 color = Source.Load(int3(pixel, 0)).rgb;

    if (Film.y > 0.0)
    {
        color = Sharpened(
            color,
            Source.Load(int3(pixel + int2(1, 0), 0)).rgb,
            Source.Load(int3(pixel + int2(-1, 0), 0)).rgb,
            Source.Load(int3(pixel + int2(0, 1), 0)).rgb,
            Source.Load(int3(pixel + int2(0, -1), 0)).rgb,
            Film.y);
    }

    // Voile : la lumière diffusée par les lentilles et la pluie sur le verre ; il soulève les noirs près des sources.
    float3 veil = Veil.SampleLevel(LinearClamp, input.UV, 0).rgb * 0.6 + VeilWide.SampleLevel(LinearClamp, input.UV, 0).rgb * 0.4;
    color += veil * Film.z + Second.SampleLevel(LinearClamp, input.UV, 0).rgb;

    // Balance des blancs de la caméra, réglée sur le blanc chaud de la rue : plus de dominante, la couleur vient des sources.
    color *= Balance.rgb;

    // Un peu de chaque couleur dans les autres, comme les filtres d'un capteur : un néon pur ne sature plus d'un seul coup.
    float keep = 1.0 - Extra.x * 2.0;
    color = float3(color.r * keep + (color.g + color.b) * Extra.x, color.g * keep + (color.r + color.b) * Extra.x, color.b * keep + (color.r + color.g) * Extra.x);

    // Couleurs de nuit : les surfaces peu éclairées gardent presque leur couleur et tirent un peu vers le bleu-vert froid ; les sources
    // sont renforcées, pour que la courbe commune, qui délave les couleurs vives, leur laisse leur éclat. La teinte froide garde la luminance.
    float lum = Luminance(color);
    float vivid = smoothstep(0.35, 2.0, lum);
    float shadow = 1.0 - smoothstep(0.01, 0.2, lum);
    color = max(lerp(lum.xxx, color, lerp(Extra.y, Extra.w, vivid)), 0.0);
    color *= lerp(1.0.xxx, float3(0.9, 1.0, 1.08) / 0.984, shadow * Extra.z);

    // Halo rouge des hautes lumières : seulement autour des sources fortes, lu dans l'image réduite au huitième.
    float glow = max(Luminance(Veil.SampleLevel(LinearClamp, input.UV, 0).rgb) - Flare.x, 0.0);
    color += glow * float3(1.0, 0.22, 0.06) * Balance.w;

    // Grain : proportionnel à la lumière, avec une petite part fixe dans les ombres.
    float grain = FilmGrain(input.Position.xy);
    color = max(color * (1.0 + grain * Film.x) + grain * Film.w, 0.0);
    return float4(color, 1.0);
}
