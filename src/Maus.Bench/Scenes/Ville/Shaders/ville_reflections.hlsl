// Benchmark MAUS, ville : reflet du sol mouillé (module VilleReflections). Pour chaque pixel du sol : le rayon réfléchi par la normale
// vue (rides comprises) jusqu'au point reflété, projeté dans l'image du sol ; puis, selon la rugosité, l'image nette (flaque calme) ou
// une traînée de plus en plus longue (bitume mouillé, puis humide), avec le Fresnel exact de l'eau. Le mouvement du reflet s'ajoute à
// celui du sol, à proportion de sa part dans la lumière du pixel (règles dans PLAN.md, « Le sol mouillé »).
#include "ville_reflections_common.hlsli"
#include "ville_water.hlsli"

Texture2D<float4> GAlbedo : register(t0);
Texture2D<float4> GNormal : register(t1);
Texture2D<float4> MirrorImage : register(t2);
Texture2D<float> MirrorDepth : register(t3);
Texture2D<float4> Streak1 : register(t4);     // alpha : luminance de l'image éclairée (CopyPS)
Texture2D<float4> Streak2 : register(t5);
Texture2D<float4> Streak3 : register(t6);
Texture2D<float4> Streak4 : register(t7);

// Module0 : largeur, hauteur, 1 / largeur, 1 / hauteur des traînées (taille de l'image du sol, bord de garde compris). Module1 : écart type
// de chaque niveau (pixels). Module2 : passage de l'écran à l'image du sol (MirrorFromScreen).

// Flou propre au niveau 0 lu par SharpMirror, en pixels de l'image du sol : en dessous, une flaque calme le lit seul, sans traînée.
static const float SharpSigma = 0.7;

// Niveau 0 de l'image dans le sol, lu par une cubique (Catmull-Rom, neuf lectures filtrées) au lieu d'une lecture bilinéaire : le rayon
// dévié par les rides tombe entre deux pixels, et une flaque calme garde le texte d'une enseigne net (pleine résolution ; en mode léger,
// lisible malgré la demi-résolution). Bornée par les quatre pixels voisins : pas d'anneau sombre autour d'un tube très vif.
float3 SharpMirror(float2 uv)
{
    float width;
    float height;
    MirrorImage.GetDimensions(width, height);
    float2 size = float2(width, height);
    float2 texel = 1.0 / size;
    float2 position = uv * size;
    float2 base = floor(position - 0.5) + 0.5;
    float2 f = position - base;
    float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
    float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
    float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
    float2 w3 = f * f * (-0.5 + 0.5 * f);
    float2 w12 = w1 + w2;
    float2 p0 = (base - 1.0) * texel;
    float2 p12 = (base + w2 / w12) * texel;
    float2 p3 = (base + 2.0) * texel;

    float3 c = 0.0;
    c += MirrorImage.SampleLevel(LinearClamp, float2(p0.x, p0.y), 0).rgb * (w0.x * w0.y);
    c += MirrorImage.SampleLevel(LinearClamp, float2(p12.x, p0.y), 0).rgb * (w12.x * w0.y);
    c += MirrorImage.SampleLevel(LinearClamp, float2(p3.x, p0.y), 0).rgb * (w3.x * w0.y);
    c += MirrorImage.SampleLevel(LinearClamp, float2(p0.x, p12.y), 0).rgb * (w0.x * w12.y);
    c += MirrorImage.SampleLevel(LinearClamp, float2(p12.x, p12.y), 0).rgb * (w12.x * w12.y);
    c += MirrorImage.SampleLevel(LinearClamp, float2(p3.x, p12.y), 0).rgb * (w3.x * w12.y);
    c += MirrorImage.SampleLevel(LinearClamp, float2(p0.x, p3.y), 0).rgb * (w0.x * w3.y);
    c += MirrorImage.SampleLevel(LinearClamp, float2(p12.x, p3.y), 0).rgb * (w12.x * w3.y);
    c += MirrorImage.SampleLevel(LinearClamp, float2(p3.x, p3.y), 0).rgb * (w3.x * w3.y);

    float2 center = (base + 0.5) * texel;
    float4 r = MirrorImage.GatherRed(PointClamp, center);
    float4 g = MirrorImage.GatherGreen(PointClamp, center);
    float4 b = MirrorImage.GatherBlue(PointClamp, center);
    float3 low = float3(min(min(r.x, r.y), min(r.z, r.w)), min(min(g.x, g.y), min(g.z, g.w)), min(min(b.x, b.y), min(b.z, b.w)));
    float3 high = float3(max(max(r.x, r.y), max(r.z, r.w)), max(max(g.x, g.y), max(g.z, g.w)), max(max(b.x, b.y), max(b.z, b.w)));
    return CapMirror(clamp(c, low, high));
}

// Traînée courte, plus courte que le premier niveau : flaque presque calme, film d'eau lisse. Un flou de Gauss de l'écart type voulu,
// lu directement dans le niveau 0 le long de la traînée (sept lectures plafonnées), au lieu d'un mélange de l'image nette et du premier
// niveau, qui doublait les contours. Rejoint SharpMirror sur le premier pixel de flou.
float3 FineMirror(float2 uv, float sigma, float2 texel)
{
    float3 sharp = SharpMirror(uv);
    float spread = sqrt(max(sigma * sigma - SharpSigma * SharpSigma, 0.0));
    float blend = saturate(spread);
    if (blend <= 0.0)
    {
        return sharp;
    }

    float2 along = StreakDirection(ScreenFromMirror(uv, Module2), NadirPoint(), Module0.xy * Module2.xy) * texel * (spread / 1.5);
    float3 sum = 0.0;
    float weight = 0.0;
    [unroll]
    for (int k = -3; k <= 3; k++)
    {
        float w = exp(-0.5 * (k / 1.5) * (k / 1.5));
        sum += CapMirror(MirrorImage.SampleLevel(LinearClamp, uv + along * k, 0).rgb) * w;
        weight += w;
    }

    return lerp(sharp, sum / weight, blend);
}

// L'image dans le sol, lue à la longueur voulue : en dessous du premier niveau, FineMirror ; au-delà, les quatre traînées, mélangées
// entre deux niveaux ; plus une part de la traînée trois fois plus longue, qui fait la queue du lobe (un reflet rugueux n'a pas un bord
// net, il s'éteint lentement).
float3 MirrorAt(float2 uv, float sigma, float tail)
{
    float4 levels = Module1;
    float core = sigma <= levels.x ? saturate((sigma - SharpSigma) / (levels.x - SharpSigma)) : 1.0 + log2(sigma / levels.x) / log2(levels.y / levels.x);
    float far = core + 1.0;
    bool fine = sigma < levels.x;
    core = fine ? 1.0 : min(core, 4.0);
    far = min(far, 4.0);

    float w[5];
    [unroll]
    for (int k = 0; k < 5; k++)
    {
        w[k] = tail * saturate(1.0 - abs(far - k)) + (fine ? 0.0 : (1.0 - tail) * saturate(1.0 - abs(core - k)));
    }

    float3 c = fine ? FineMirror(uv, sigma, Module0.zw) * (1.0 - tail) : 0.0;
    c += Streak1.SampleLevel(LinearClamp, uv, 0).rgb * w[1];
    c += Streak2.SampleLevel(LinearClamp, uv, 0).rgb * w[2];
    c += Streak3.SampleLevel(LinearClamp, uv, 0).rgb * w[3];
    c += Streak4.SampleLevel(LinearClamp, uv, 0).rgb * w[4];
    return c;
}

// Frémissement du film d'eau sous les impacts, sur le bitume et les dalles mouillés : la part des ondes du processeur qui incline le
// rayon réfléchi, et sa borne (pente). La traînée d'un néon tremble ; le sol, lui, ne bouge pas. Dans une flaque, les rides sont déjà
// dans la normale de l'eau (MatWaterNormal).
static const float FilmRipple = 0.12;
static const float FilmRippleMost = 0.006;

float3 RippledNormal(WetGround ground)
{
    float film = smoothstep(0.1, 0.2, ground.Roughness);
    float2 slope = RippleSlope(ground.World.xz, length(CameraPos - ground.World)) * FilmRipple * film;
    slope = clamp(slope, -FilmRippleMost, FilmRippleMost);
    return normalize(ground.Normal - float3(slope.x, 0.0, slope.y));
}

SceneOut GroundPS(FullscreenOut input)
{
    SceneOut o = (SceneOut)0;
    int3 pixel = int3(input.Position.xy, 0);
    WetGround ground;
    if (!ReadWetGround(GAlbedo, GNormal, pixel, input.UV, ground))
    {
        return o;
    }

    float3 world = ground.World;
    float roughness = ground.Roughness;

    // Distance du point reflété : la profondeur de l'image du sol, au même endroit de l'écran, donne son image sous le sol. Le ciel et le
    // vide sont loin. Puis le vrai rayon réfléchi par la normale vue, prolongé de cette distance, et le symétrique de ce point par rapport
    // à y = 0, où l'image du sol a été calculée : exact pour la chaussée, et pour le trottoir à 14 cm (qui n'est pas dans le plan du
    // miroir) à la distance près. Sans ride et à y = 0, c'est le pixel lui-même.
    float2 here = MirrorFromScreen(input.UV, Module2);
    float mirrorDepth = MirrorDepth.SampleLevel(PointClamp, here, 0);
    float3 image = WorldFromDepth(input.UV, mirrorDepth);
    float3 reflected = float3(image.x, -image.y, image.z);
    float reach = mirrorDepth >= 1.0 ? 1000.0 : clamp(length(reflected - world), 0.05, 1000.0);
    float3 r = reflect(-ground.View, RippledNormal(ground));
    float3 target = world + r * reach;
    // Hors du cadre, jusqu'au bord de garde, l'image du sol montre encore ce qu'il faut : le reflet ne s'arrête plus au bas de l'image.
    float2 uv = MirrorFromScreen(ProjectUV(float3(target.x, -target.y, target.z)), Module2);

    // Longueur de la traînée : un angle, converti en pixels de l'image du sol avec l'objectif du moment (hauteur du cadre).
    float3 mirror = MirrorAt(uv, StreakSigmaPixels(roughness, Module0.y * Module2.y), StreakTail(roughness));
    float3 color = mirror * GroundReflectance(ground);
    o.Color = float4(color, 1.0);

    // Le reflet ne bouge pas comme le sol : là où il fait la lumière du pixel, l'historique suit le point reflété (son image sous le sol,
    // vue par la caméra normale). Ajouté au mouvement du sol écrit en passe 4.
    float lit = Streak1.SampleLevel(LinearClamp, here, 0).a;
    float share = Luminance(color) / (Luminance(color) + lit + 1e-3);
    o.Velocity = (ScreenVelocity(image) - ScreenVelocity(world)) * share;
    return o;
}
