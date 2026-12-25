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
Texture2D<float> SceneDepth : register(t8);

static const float GoldenAngle = 2.39996323;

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

    // Longueur plafonnée : un objet qui frôle l'objectif reste flou sans s'étaler sur tout l'écran.
    float2 inPixels = delta * Resolution;
    float pixels = length(inPixels);
    delta *= min(1.0, 48.0 / max(pixels, 1e-3));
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
        sum += ThroughLensMoving(uv) * w;
        weight += w;
    }

    return float4(weight > 0.0 ? sum / weight : ThroughLens(input.UV, z), 1.0);
}
