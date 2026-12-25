// Benchmark MAUS, ville : profondeur de champ et flou de mouvement (module VilleLensBlur).
// Disque de confusion rassemblé sur une spirale d'or, en demi-résolution (principe publié par D. Gustafsson, « Bokeh depth of field
// in a single pass », 2018 ; implémentation écrite pour MAUS). Tout est en lumière réelle : un néon flou garde toute sa lumière.
#include "common.hlsli"

cbuffer LensConstants : register(b1)
{
    float4x4 ShutterOpen;
    float4x4 ShutterClose;
    float4 Lens;        // x = mise au point (m), y = rayon à l'infini (pixels de la demi-image), z et w = plans proche et lointain
    float4 Sizes;       // x = rayon maximal, y = pas de la spirale, zw = 1/taille de la demi-image
    float4 Air;         // x = flou de l'air au plus loin (pixels de la demi-image), y = distance de départ (m), z = 1/distance d'échelle
};

Texture2D<float4> Sharp : register(t0);
Texture2D<float4> Blurred : register(t1);
Texture2D<float4> Prefiltered : register(t2);
Texture2D<float4> NearImage : register(t3);     // objets proches et flous : couleur multipliée par la part couverte, part couverte
Texture2D<float2> NearBlocks : register(t4);    // par bloc : plus grand rayon proche des alentours (0 : aucun), 1 / distance du plus proche
Texture2D<float> SceneDepth : register(t8);

static const float GoldenAngle = 2.39996323;

// Plus long filé, en pixels : un objet qui frôle l'objectif reste flou sans s'étaler sur tout l'écran.
#define LONGEST_SMEAR 48.0

// Vrai pendant que StreetPS compose le décor près d'un objet proche et flou : cet objet est posé à part, le filé du décor ne le reprend pas.
static bool WithoutNear = false;

float LinearDepth(float depth)
{
    return Lens.z * Lens.w / (Lens.w - depth * (Lens.w - Lens.z));
}

// Flou de l'air : la pluie et la brume diffusent vers l'avant, chaque point s'étale d'autant plus que le trajet dans l'air est long.
float AirRadius(float z)
{
    return Air.x * (1.0 - exp(-max(z - Air.y, 0.0) * Air.z));
}

// Rayon signé du flou d'un point à la distance z, en pixels de la demi-image (négatif en avant du plan net). Derrière le plan net, le
// flou de l'objectif et celui de l'air s'ajoutent comme deux étalements indépendants.
float BlurRadius(float z)
{
    float lens = Lens.y * (z - Lens.x) / z;
    float air = AirRadius(z);
    float radius = lens < 0.0 ? lens : sqrt(lens * lens + air * air);
    return clamp(radius, -Sizes.x, Sizes.x);
}

// Rayon du flou devant le plan net (pixels de la demi-image), d'après la profondeur, pour quatre points : l'air ne floute rien d'aussi proche.
float4 NearRadius(float4 depth)
{
    return Lens.y * (Lens.x * (Lens.w - depth * (Lens.w - Lens.z)) / (Lens.z * Lens.w) - 1.0);
}

// Part d'un point posée avec les objets proches et flous, d'après ce rayon : elle monte peu à peu quand un objet approche. Seuils en part
// du plus grand flou, donc aux mêmes distances à toute définition : 3,5 m environ dans la rue. Le trottoir en bas de l'image reste à 0,264.
float4 NearShare(float4 radius)
{
    return smoothstep(0.265, 0.305, radius / Sizes.x);
}

// Part d'un point ôtée du décor. Un objet ne le quitte qu'une fois tout entier posé par-dessus : sinon, on verrait la rue au travers.
float4 NearGone(float4 radius)
{
    return smoothstep(0.305, 0.33, radius / Sizes.x);
}

// Demi-image : couleur moyenne, rayon signé du flou d'après le point le plus proche.
float4 PrefilterPS(FullscreenOut input) : SV_Target
{
    float2 t = InvResolution;
    float3 color = Sharp.SampleLevel(LinearClamp, input.UV + t * float2(-1.0, -1.0), 0).rgb
        + Sharp.SampleLevel(LinearClamp, input.UV + t * float2(1.0, -1.0), 0).rgb
        + Sharp.SampleLevel(LinearClamp, input.UV + t * float2(-1.0, 1.0), 0).rgb
        + Sharp.SampleLevel(LinearClamp, input.UV + t * float2(1.0, 1.0), 0).rgb;
    int2 pixel = int2(input.Position.xy) * 2;
    float depth = min(min(SceneDepth.Load(int3(pixel, 0)), SceneDepth.Load(int3(pixel + int2(1, 0), 0))),
        min(SceneDepth.Load(int3(pixel + int2(0, 1), 0)), SceneDepth.Load(int3(pixel + int2(1, 1), 0))));
    return float4(color * 0.25, BlurRadius(LinearDepth(depth)));
}

// Rassemble le disque de confusion. Un point lointain ne déborde pas sur un plan plus net ; un point proche, lui, passe devant.
float4 GatherPS(FullscreenOut input) : SV_Target
{
    float4 center = Sharp.Load(int3(input.Position.xy, 0));
    float centerRadius = abs(center.a);
    float3 color = center.rgb;
    float total = 1.0;
    float nearCover = 0.0;

    // Spirale décalée d'un pixel à l'autre, d'un motif fixe. Le grain du film le recouvre, sauf au bord d'une lampe très vive (SmoothPS).
    float2 p = input.Position.xy;
    float angle = TAU * frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715))));
    float radius = Sizes.y;
    [loop]
    while (radius < Sizes.x)
    {
        float2 offset = float2(cos(angle), sin(angle)) * radius * Sizes.zw;
        float4 s = Sharp.SampleLevel(PointClamp, input.UV + offset, 0);
        float reach = abs(s.a);
        if (s.a > center.a)
        {
            reach = min(reach, centerRadius * 2.0);
        }

        float covers = smoothstep(radius - 0.5, radius + 0.5, reach);
        color += lerp(color / total, s.rgb, covers);
        total += 1.0;
        if (s.a < 0.0)
        {
            nearCover += covers;
        }

        angle += GoldenAngle;
        radius += Sizes.y / radius;
    }

    // alpha : rayon dont tient compte la composition ; un plan proche flou recouvre aussi les pixels nets autour de lui.
    return float4(color / total, max(centerRadius, Sizes.x * saturate(nearCover / total * 3.0)));
}

// Image rassemblée, adoucie. Au bord d'une lampe très vive, une seule lecture de la spirale l'atteint, ou aucune, selon l'angle du pixel :
// des dents blanches. Moyenne des voisins de même flou (alpha de l'image préparée) : rien ne déborde sur un objet plus net, ni de lui.
// Cinq en largeur : d'un pixel au suivant, la spirale tourne de 5/9 de tour, et trois laisseraient des trous. Trois en hauteur, où elle
// tourne d'un tiers environ. L'alpha reste celui du pixel : la composition s'en sert. Le désert, qui partage ce fichier, n'a pas cette passe.
float4 SmoothPS(FullscreenOut input) : SV_Target
{
    int2 pixel = int2(input.Position.xy);
    int2 last = int2(1.0 / Sizes.zw + 0.5) - 1;
    float own = Prefiltered.Load(int3(pixel, 0)).a;
    float3 sum = 0.0;
    float total = 0.0;
    [unroll]
    for (int k = 0; k < 15; k++)
    {
        int3 beside = int3(clamp(pixel + int2(k % 5 - 2, k / 5 - 1), int2(0, 0), last), 0);
        float same = abs(Prefiltered.Load(beside).a - own) < 0.5 ? 1.0 : 0.0;
        sum += Sharp.Load(beside).rgb * same;
        total += same;
    }

    return float4(sum / total, Sharp.Load(int3(pixel, 0)).a);
}

// Petit flou à pleine définition : un disque approché par huit lectures bilinéaires sur un cercle et le centre. La demi-image
// rassemblée, trop grossière et trop bruitée à ces rayons, y dessinerait des bords en pointillé.
float3 SmallDisc(float2 uv, float radius)
{
    float3 sum = Sharp.SampleLevel(LinearClamp, uv, 0).rgb;
    float2 ring = InvResolution * radius * 0.7;
    [unroll]
    for (int i = 0; i < 8; i++)
    {
        float angle = i * (TAU / 8.0) + 0.3927;
        sum += Sharp.SampleLevel(LinearClamp, uv + float2(cos(angle), sin(angle)) * ring, 0).rgb;
    }

    return sum / 9.0;
}

// Flou moyen, de trois à sept pixels de rayon : le même disque, sur deux cercles, lu dans la demi-image préparée (moyenne de quatre
// pixels, sans bruit), dont chaque lecture couvre déjà quatre pixels de large : pas de trous entre les lectures.
float3 MediumDisc(float2 uv, float radius)
{
    float3 sum = Prefiltered.SampleLevel(LinearClamp, uv, 0).rgb;
    float2 inner = InvResolution * radius * 0.5;
    float2 outer = InvResolution * radius * 0.88;
    [unroll]
    for (int i = 0; i < 8; i++)
    {
        float angle = i * (TAU / 8.0);
        float2 d = float2(cos(angle), sin(angle));
        float2 e = float2(cos(angle + 0.3927), sin(angle + 0.3927));
        sum += Prefiltered.SampleLevel(LinearClamp, uv + d * inner, 0).rgb + Prefiltered.SampleLevel(LinearClamp, uv + e * outer, 0).rgb;
    }

    return sum / 17.0;
}

// Demi-image floue autour d'un point de l'image entière, à la façon d'un agrandissement bilinéaire, sans reprendre la couleur d'un objet
// plus proche et plus net : sinon chaque bord net se découperait en marches de deux pixels. Un objet plus flou qui passe devant (flou
// d'avant-plan, ou recouvrement trouvé par le rassemblement) déborde, lui : son rayon s'impose. Rend la couleur et le rayon (demi-image).
float4 HalfLens(float2 uv, float z, float own)
{
    float2 halfSize = 1.0 / Sizes.zw;
    float2 p = uv * halfSize - 0.5;
    float2 base = floor(p);
    float2 f = p - base;
    float3 sum = 0.0;
    float total = 0.0;
    float spill = 0.0;
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        int2 o = int2(i & 1, i >> 1);
        int2 texel = clamp(int2(base) + o, int2(0, 0), int2(halfSize) - 1);
        float4 s = Blurred.Load(int3(texel, 0));
        float w = (o.x == 1 ? f.x : 1.0 - f.x) * (o.y == 1 ? f.y : 1.0 - f.y);
        float sz = LinearDepth(SceneDepth.Load(int3(texel * 2, 0)));
        bool covered = s.a > abs(BlurRadius(sz)) + 0.25;
        bool nearer = sz < z * 0.9;
        if (covered || (nearer && s.a > own))
        {
            spill += w * s.a;
        }
        else if (nearer)
        {
            w *= 0.02;
        }

        sum += s.rgb * w;
        total += w;
    }

    return float4(sum / max(total, 1e-4), max(own, spill));
}

// Image vue à travers l'objectif : nette, puis petit flou à pleine définition, flou moyen d'après la demi-image préparée, et la demi-image
// rassemblée au-delà de sept pixels de rayon, là où ses nombreuses lectures la rendent lisse.
float3 ThroughLens(float2 uv, float z)
{
    float4 blurred = HalfLens(uv, z, abs(BlurRadius(z)));

    // Rayon en pixels de l'image entière.
    float radius = blurred.a * 2.0;
    [branch]
    if (radius < 0.35)
    {
        return Sharp.SampleLevel(LinearClamp, uv, 0).rgb;
    }

    float3 color = SmallDisc(uv, min(radius, 3.5));
    [branch]
    if (radius > 2.5)
    {
        color = lerp(color, MediumDisc(uv, min(radius, 7.5)), smoothstep(2.5, 3.5, radius));
    }

    return lerp(color, blurred.rgb, smoothstep(6.0, 7.5, radius));
}

// La même, plus simple, pour les lectures du flou de mouvement : le filé masque les bords, la lecture complète coûterait trop.
float3 ThroughLensMoving(float2 uv)
{
    float4 blurred = Blurred.SampleLevel(LinearClamp, uv, 0);
    float3 sharp = Sharp.SampleLevel(LinearClamp, uv, 0).rgb;
    return lerp(sharp, blurred.rgb, smoothstep(1.25, 3.75, blurred.a));
}

// Composition et flou de mouvement : l'image vue à travers l'objectif, le long du trajet du point pendant la pose.
float4 ComposePS(FullscreenOut input) : SV_Target
{
    int2 pixel = int2(input.Position.xy);
    float depth = SceneDepth.Load(int3(pixel, 0));
    float3 world = WorldFromDepth(input.UV, depth);
    float4 open = mul(float4(world, 1.0), ShutterOpen);
    float4 close = mul(float4(world, 1.0), ShutterClose);
    float2 delta = 0.0;
    if (open.w > 0.01 && close.w > 0.01)
    {
        delta = (close.xy / close.w - open.xy / open.w) * float2(0.5, -0.5);
    }

    float2 inPixels = delta * Resolution;
    float pixels = length(inPixels);
    delta *= min(1.0, LONGEST_SMEAR / max(pixels, 1e-3));
    float z = LinearDepth(depth);
    if (pixels < 0.75)
    {
        return float4(ThroughLens(input.UV, z), 1.0);
    }

#ifdef MAUS_LIGHT
    static const int Samples = 5;
#else
    static const int Samples = 9;
#endif
    float noise = InterleavedNoise(input.Position.xy);
    float3 sum = 0.0;
    float weight = 0.0;
    [loop]
    for (int i = 0; i < Samples; i++)
    {
        float2 uv = input.UV + delta * (((i + noise) / Samples) - 0.5);
        float sampleZ = LinearDepth(SceneDepth.Load(int3(uv * Resolution, 0)));

        // Le fond ne vient pas se mêler à un objet plus proche : celui-ci garde ses bords.
        float w = sampleZ > z * 1.15 ? 0.0 : 1.0;
        if (WithoutNear)
        {
            w *= 1.0 - saturate(NearShare(-BlurRadius(sampleZ)).x - NearShare(-BlurRadius(z)).x);
        }

        sum += ThroughLensMoving(uv) * w;
        weight += w;
    }

    return float4(weight > 0.0 ? sum / weight : ThroughLens(input.UV, z), 1.0);
}

// ---------------------------------------------------------------------------------------------------------------
// Objets proches et flous, ville seulement. Leur bord fond dans le décor des deux côtés du contour, comme sur une photo : ôtés de la
// demi-image, où le décor voisin prend leur place, ils sont rassemblés à part avec la part qu'ils couvrent, puis posés par-dessus.
// ---------------------------------------------------------------------------------------------------------------

#define BLOCK_SIZE 16

// Jusqu'où un objet proche déborde de son contour (pixels de la demi-image) : son flou, et la moitié de son plus long filé.
float NearReach()
{
    return Sizes.x + LONGEST_SMEAR * 0.25 + 1.0;
}

// Demi-image de la ville : comme PrefilterPS, sauf au contour d'un objet proche et flou. Là, chaque point ne garde que les pixels de son
// côté, surtout ceux qui ne touchent pas l'autre, et les plus vifs comptent moins : une lampe derrière un poteau ne déteint pas sur lui.
float4 StreetPrefilterPS(FullscreenOut input) : SV_Target
{
    // Six pixels sur six, ligne par ligne : ce point couvre les quatre du milieu, sa couleur vient de seize, et chacun regarde ses voisins.
    float other[36];
    float4 least = 1e6;
    float4 most = -1e6;
    [unroll]
    for (int i = 0; i < 9; i++)
    {
        float2 at = input.UV + InvResolution * 2.0 * float2(i % 3 - 1, i / 3 - 1);
        float4 square = NearRadius(SceneDepth.GatherRed(PointClamp, at));
        int first = i / 3 * 12 + i % 3 * 2;
        other[first] = square.w;
        other[first + 1] = square.z;
        other[first + 6] = square.x;
        other[first + 7] = square.y;
        least = min(least, square);
        most = max(most, square);
    }

    float radius = max(max(other[14], other[15]), max(other[20], other[21]));
    float own = NearShare(radius.xxxx).x;
    float far = NearShare(min(min(least.x, least.y), min(least.z, least.w)).xxxx).x;
    float near = NearShare(max(max(most.x, most.y), max(most.z, most.w)).xxxx).x;
    float4 whole = PrefilterPS(input);
    whole.a = own > 0.0 ? -radius : whole.a;

    // Loin de tout contour, c'est-à-dire presque partout, rien d'autre à faire.
    [branch]
    if (max(own - far, near - own) > 0.5)
    {
        // Écart de chaque pixel avec ce point : 0 du même côté du contour, 1 de l'autre.
        [unroll]
        for (int k = 0; k < 36; k++)
        {
            other[k] = abs(NearShare(other[k].xxxx).x - own);
        }

        int2 corner = int2(input.Position.xy) * 2 - 1;
        float4 sum = 0.0;
        [unroll]
        for (int j = 0; j < 16; j++)
        {
            int2 at = int2(j & 3, j >> 2);
            float touching = 0.0;
            [unroll]
            for (int n = 0; n < 9; n++)
            {
                touching = max(touching, other[(at.y + n / 3) * 6 + at.x + n % 3]);
            }

            float3 c = Sharp.Load(int3(clamp(corner + at, int2(0, 0), int2(Resolution) - 1), 0)).rgb;
            float same = 1.0 - other[(at.y + 1) * 6 + at.x + 1];
            sum += float4(c, 1.0) * (same * (1.02 - touching) / (1.0 + Luminance(c)));
        }

        whole.rgb = sum.a > 0.0 ? sum.rgb / sum.a : whole.rgb;
    }

    return whole;
}

// Par bloc : l'objet proche qui peut l'atteindre, ou zéro : les passes suivantes laissent alors le bloc tel quel.
float2 NearBlockPS(FullscreenOut input) : SV_Target
{
    int reach = int(ceil(NearReach()));
    int2 from = int2(input.Position.xy) * BLOCK_SIZE - reach + 1;
    float most = 0.0;
    [loop]
    for (int y = 0; y < BLOCK_SIZE + 2 * reach; y += 2)
    {
        [loop]
        for (int x = 0; x < BLOCK_SIZE + 2 * reach; x += 2)
        {
            float4 radius = -Prefiltered.GatherAlpha(PointClamp, float2(from + int2(x, y)) * Sizes.zw);
            most = max(most, max(max(radius.x, radius.y), max(radius.z, radius.w)));
        }
    }

    return NearShare(most.xxxx).x > 0.0 ? float2(min(most, Sizes.x), (1.0 + most / Lens.y) / Lens.x) : 0.0;
}

struct NearOut
{
    float4 Near : SV_Target0;
    float4 Behind : SV_Target1;     // demi-image préparée, sans les objets proches et flous
};

NearOut NearPS(FullscreenOut input)
{
#ifdef MAUS_LIGHT
    static const int Samples = 24;
    static const int Around = 12;
#else
    static const int Samples = 48;
    static const int Around = 24;
#endif
    int2 pixel = int2(input.Position.xy);
    int2 last = int2(1.0 / Sizes.zw + 0.5) - 1;
    NearOut o;
    o.Near = 0.0;
    o.Behind = Prefiltered.Load(int3(pixel, 0));
    float most = NearBlocks.Load(int3(uint2(pixel) / BLOCK_SIZE, 0)).x;
    [branch]
    if (most > 0.0)
    {
        float turn = TAU * frac(52.9829189 * frac(dot(input.Position.xy, float2(0.06711056, 0.00583715))));
        float4 near = 0.0;
        float open = 0.0;
        [loop]
        for (int i = 0; i < Samples; i++)
        {
            float distance = most * sqrt((i + 0.5) / Samples);
            float angle = turn + i * GoldenAngle;

            // Le contour vient de la profondeur en pleine définition, dont on retire le décalage de l'anticrénelage : il avance sans trembler.
            float2 at = input.UV + float2(cos(angle), sin(angle)) * distance * Sizes.zw;
            int2 spot = clamp(int2(at * Resolution + Jitter), int2(0, 0), int2(Resolution) - 1);
            float radius = NearRadius(SceneDepth.Load(int3(spot, 0)).xxxx).x;
            float share = NearShare(radius.xxxx).x;

            // La couleur, elle, ne porte pas ce décalage : lue là où elle est, le dedans de l'objet ne tremble pas. Sauf si le contour passe
            // entre les deux : ce point est alors au décor, et l'objet, juste à côté.
            float4 color = Prefiltered.Load(int3(clamp(int2(at / Sizes.zw), int2(0, 0), last), 0));
            [branch]
            if (share > 0.0 && NearShare(-color.aaaa).x <= 0.0)
            {
                color = Prefiltered.Load(int3(min(spot >> 1, last), 0));
            }

            // Un point étale sa lumière sur son propre disque : plus il est petit, plus elle y est dense.
            radius = clamp(radius, 1.0, Sizes.x);
            float w = share * saturate(radius - distance + 1.0) * most * most / (radius * radius);
            near += float4(color.rgb, 1.0) * w;
            open += 1.0 - share;
        }

        o.Near = float4(near.rgb / max(near.a, 1e-4), 1.0) * (near.a / max(near.a + open, 1e-4));

        // Le décor caché, d'après celui des alentours : le plus près compte le plus, le plus vif le moins.
        float own = NearGone(-o.Behind.aaaa).x;
        [branch]
        if (own > 0.0)
        {
            float4 behind = 0.0;
            float total = 0.0;
            float farthest = log2(NearReach());
            [loop]
            for (int j = 0; j < Around; j++)
            {
                float distance = exp2(farthest * (j + 0.5) / Around);
                float angle = turn + j * GoldenAngle;
                int2 beside = pixel + int2(round(float2(cos(angle), sin(angle)) * distance));
                float4 s = Prefiltered.Load(int3(clamp(beside, int2(0, 0), last), 0));
                float dim = 1.0 / (1.0 + Luminance(s.rgb));
                float w = (1.0 - NearShare(-s.aaaa).x) * dim * dim / (distance * distance * distance * distance);
                behind += s * w;
                total += w;
            }

            o.Behind = total > 0.0 ? lerp(o.Behind, behind / total, own) : o.Behind;
        }
    }

    return o;
}

// Trajet à l'écran, pendant la pose, d'un point à la distance 1 / nearness ; plafonné comme dans ComposePS.
float2 Smear(float2 uv, float nearness)
{
    float3 world = WorldFromDepth(uv, Lens.w * (1.0 - Lens.z * nearness) / (Lens.w - Lens.z));
    float4 open = mul(float4(world, 1.0), ShutterOpen);
    float4 close = mul(float4(world, 1.0), ShutterClose);
    float2 delta = open.w > 0.01 && close.w > 0.01 ? (close.xy / close.w - open.xy / open.w) * float2(0.5, -0.5) : 0.0;
    return delta * min(1.0, LONGEST_SMEAR / max(length(delta * Resolution), 1e-3));
}

// Composition de la ville : le décor vu à travers l'objectif, puis les objets proches et flous par-dessus, étalés le long de leur filé.
float4 StreetPS(FullscreenOut input) : SV_Target
{
    int2 pixel = int2(input.Position.xy);
    float2 block = NearBlocks.Load(int3(uint2(pixel) / (BLOCK_SIZE * 2), 0));
    bool near = block.x > 0.0;
    float hidden = 0.0;
    float3 color = 0.0;
    [branch]
    if (near)
    {
        // Sous l'objet et tout contre son contour, où l'image mêle encore les deux, le décor vient de la demi-image : peu à peu, comme la
        // part de l'objet.
        float touch = 0.0;
        float most = 0.0;
        [unroll]
        for (int k = 0; k < 4; k++)
        {
            float2 at = input.UV + InvResolution * (Jitter + float2((k & 1) - 0.5, (k >> 1) - 0.5));
            float4 share = NearShare(NearRadius(SceneDepth.GatherRed(PointClamp, at)));
            touch += dot(share, 0.25);
            most = max(most, max(max(share.x, share.y), max(share.z, share.w)));
        }

        // Autour, le passage du net au flou est long, sinon il dessine un trait fin le long du contour. Il finit quelques pixels avant lui :
        // derrière un poteau qui file, l'anticrénelage y laisse des points de sa couleur.
        float covered = NearImage.SampleLevel(LinearClamp, input.UV, 0).a;
        hidden = max(min(touch, most), NearShare(block.xxxx).x * smoothstep(0.0, 0.35, covered));
        color = Blurred.SampleLevel(LinearClamp, input.UV, 0).rgb;
    }

    [branch]
    if (hidden < 1.0)
    {
        WithoutNear = near;
        color = lerp(ComposePS(input).rgb, color, hidden);
    }

    [branch]
    if (near)
    {
#ifdef MAUS_LIGHT
        static const uint Taps = 5;
#else
        static const uint Taps = 9;
#endif
        float depth = SceneDepth.Load(int3(pixel, 0));
        float own = NearShare(NearRadius(depth.xxxx)).x;
        float2 delta = Smear(input.UV, lerp(block.y, 1.0 / LinearDepth(depth), own));
        float2 around = Sizes.zw * block.x / 9.0;
        float4 over = 0.0;
        [loop]
        for (uint i = 0; i < Taps; i++)
        {
            // Lectures réparties le long du filé et tout autour du point, sans pencher d'un côté : elles effacent le grain de la spirale.
            float2 beside = float2(i * 2 % Taps, i * 4 % Taps) * 2.0 / (Taps - 1) - 1.0;
            float2 at = delta * ((i + 0.5) / Taps - 0.5) + around * beside;
            over += NearImage.SampleLevel(LinearClamp, input.UV + at, 0);
        }

        over /= Taps;
        color = color * (1.0 - over.a) + over.rgb;
    }

    return float4(color, 1.0);
}
