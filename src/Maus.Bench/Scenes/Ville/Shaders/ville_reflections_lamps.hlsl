// Benchmark MAUS, ville : reflet des petites sources vives dans le sol mouillé (module VilleReflections), calculé et non lu dans une image
// ni tiré au hasard : vasques des lampadaires et feux des voitures lointaines. Vues dans le sol, ces sources tiennent dans un pixel
// ou moins : elles y apparaîtraient ou non selon le décalage de l'anticrénelage, et leur traînée clignoterait d'une image à
// l'autre. Ici, une tache par source, à la place de son
// image sous le sol, déformée par les rides comme le reste du reflet, étirée en traînée selon la rugosité, avec le même Fresnel que
// le reste du sol. Chaque source dessine un rectangle d'écran qui couvre sa traînée la plus longue. Hors mode léger, un rayon vérifie que
// le sol voit la source : un poteau, un auvent, un distributeur coupe la traînée.
#include "ville_reflections_common.hlsli"
#ifndef MAUS_LIGHT
#include "ville_rays.hlsli"
#endif

// Une source : même ordre que VilleCarLamp en C# (struct CarLamp de ville_lumieres_feux.hlsl).
struct ReflectedLamp
{
    float4 PositionSize;    // position ; w = demi-taille du feu, ou demi-largeur de la vasque
    float4 Color;           // luminance au centre ; w = 0 phare, 1 feu arrière, 2 vasque tournée vers le bas
    float4 Direction;       // sens où la source éclaire ; w = demi-profondeur de la vasque (0 pour un feu, rond)
};

#ifdef MAUS_LIGHT
Texture2D<float4> GAlbedo : register(t0);
#else
Texture2D<float4> GAlbedo : register(t3);   // la rue des rayons est en t0
#endif
Texture2D<float4> GNormal : register(t1);
StructuredBuffer<ReflectedLamp> Lamps : register(t2);

// Brume au ras du sol entre le point reflétant et la source : la passe 7 ne compte que le trajet de la caméra au sol. Ordre de grandeur
// de la brume de VilleAtmosphere près du sol (0,005 par mètre, profil 1,3).
static const float ReflectedMist = 0.0065;

// Luminance vraie d'un feu de voiture, rapportée à celle que l'image lui donne. Le point vif d'un phare (38 à 46) est déjà blanc à
// l'écran : un vrai phare est des dizaines de fois plus lumineux qu'un néon, et l'image ne peut pas le montrer. Son reflet, étalé sur
// des dizaines de pixels, le montre : sans ce rapport, la traînée d'un phare serait plus faible que celle d'une enseigne. Les vasques
// ont déjà leur luminance vraie (VilleReflections.LampSources).
static const float TrueBrightness = 6.0;

// Rugosité au-delà de laquelle le rectangle d'une source ne suit plus la traînée : au-dessus, StreakKeep l'a presque éteinte.
static const float WidestRoughness = 0.5;

struct LampPixel
{
    float4 Position : SV_Position;
    nointerpolation float3 Lamp : TEXCOORD0;     // position réelle de la source
    nointerpolation float2 Center : TEXCOORD1;   // son image sous le sol, en coordonnées d'écran
    nointerpolation float3 Color : TEXCOORD2;    // luminance au centre de la tache nette
    nointerpolation float4 Sizes : TEXCOORD3;    // écarts types de la tache (le long, en travers), écart du halo (pixels), force du halo
    nointerpolation float2 Half : TEXCOORD4;     // demi-largeur et demi-profondeur de la source (m)
};

static const float2 Corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };

LampPixel LampVS(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    ReflectedLamp lamp = Lamps[instance];
    float3 center = lamp.PositionSize.xyz;
    float4 clip = mul(float4(center.x, -center.y, center.z, 1.0), ViewProj);

    LampPixel o = (LampPixel)0;
    o.Position = float4(2.0, 2.0, 0.5, 1.0);
    if (clip.w < 0.5 || dot(lamp.Color.rgb, lamp.Color.rgb) <= 0.0)
    {
        return o;
    }

    // La source est vue depuis la caméra symétrique : c'est le trajet de la lumière reflétée.
    float distance = clip.w;
    float toPixels = Proj._22 * Resolution.y * 0.5 / distance;
    float3 mirrorCamera = float3(CameraPos.x, -CameraPos.y, CameraPos.z);
    float3 toViewer = normalize(mirrorCamera - center);
    float facing = dot(lamp.Direction.xyz, toViewer);

    // Taille vraie de la tache (écarts types, mètres) : un feu est rond ; une vasque plate est une boîte, large en travers et vue de
    // biais en hauteur. Puis au moins 0,7 pixel de chaque côté, à énergie égale : une tache plus fine ne serait plus lue juste.
    float2 size = lamp.Direction.w > 0.0
        ? float2(lamp.Direction.w * saturate(facing), lamp.PositionSize.w) / sqrt(3.0)
        : (lamp.PositionSize.w * 0.6).xx;
    float2 sigma = max(size * toPixels, 0.7);
    float energy = size.x * size.y * toPixels * toPixels / (sigma.x * sigma.y);

    // Comme le feu lui-même (ville_lumieres_feux.hlsl) : phare surtout vu de face, feu arrière plus large, pluie sur le trajet, halo.
    // La vasque garde sa luminance vue de biais : sa surface apparente rapetisse déjà.
    float kind = lamp.Color.w;
    float beam = kind < 0.5 ? 0.05 + 0.95 * pow(saturate(facing), 4.0) : (kind < 1.5 ? 0.12 + 0.88 * saturate(facing) : step(0.0, facing));
    float bright = kind < 1.5 ? TrueBrightness : 1.0;
    float halo = (max(sigma.x, sigma.y) * 3.5) + 0.004 * distance * toPixels;

    float2 uv = clip.xy / clip.w * float2(0.5, -0.5) + 0.5;
    o.Lamp = center;
    o.Half = float2(lamp.PositionSize.w, lamp.Direction.w);
    o.Center = uv;
    o.Color = lamp.Color.rgb * beam * exp(-distance / 350.0) * energy * bright;
    o.Sizes = float4(sigma, halo, 0.006 / max(energy, 1e-4));

    // Rectangle d'écran : trois écarts types de la traînée la plus longue (queue comprise), plus le halo et ce que les rides déplacent.
    float longest = 3.0 * StreakSigmaPixels(WidestRoughness, Resolution.y);
    float sinE = saturate(-ViewRayDirection(uv).y);
    float slack = 0.02 * Resolution.y;
    float2 extent = float2(3.0 * (halo + longest * sinE), 3.0 * (halo + longest)) + slack;
    float2 corner = uv * Resolution + Corners[vertex] * extent;
    o.Position = float4(corner * InvResolution * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.5, 1.0);
    return o;
}

struct LampOut
{
    float4 Color : SV_Target0;
#ifndef MAUS_LIGHT
    float4 Motion : SV_Target1;     // mouvement du reflet x sa lumière, puis cette lumière : ComposePS (ville_rays_resolve.hlsl) en fait la moyenne
#endif
};

LampOut LampPS(LampPixel input)
{
    LampOut o = (LampOut)0;
    int3 pixel = int3(input.Position.xy, 0);
    float2 uv = input.Position.xy * InvResolution;
    WetGround ground;
    if (!ReadWetGround(GAlbedo, GNormal, pixel, uv, ground))
    {
        return o;
    }

#ifdef MAUS_LIGHT
    // Rien ne vérifie ici qu'un mur cache la source : un sol au-delà des façades (la ruelle) ne reflète pas une source de la rue.
    if (abs(ground.World.x) > StreetShape.w + 0.05 && abs(input.Lamp.x) < StreetShape.w)
    {
        return o;
    }
#endif

    // Le vrai rayon réfléchi par la normale vue, prolongé jusqu'à la distance de la source : sans ride, c'est le pixel lui-même.
    float reach = length(input.Lamp - ground.World);
    float3 target = ground.World + reflect(-ground.View, ground.Normal) * reach;
    float2 offset = (ProjectUV(float3(target.x, -target.y, target.z)) - input.Center) * Resolution;

    // Le long de la traînée (vers le point de fuite des verticales) et en travers, comme StreakPS ; la queue, trois fois plus longue.
    float2 along = StreakDirection(uv, NadirPoint(), Resolution);
    float2 local = float2(dot(offset, along), dot(offset, float2(-along.y, along.x)));
    float sigma = StreakSigmaPixels(ground.Roughness, Resolution.y);
    float sinE = saturate(-ViewRayDirection(uv).y);
    float tail = StreakTail(ground.Roughness);
    float spot = (1.0 - tail) * StreakSpot(local, input.Sizes.xy, sigma, sigma * sinE)
        + tail * StreakSpot(local, input.Sizes.xy, 3.0 * sigma, 3.0 * sigma * sinE);
    float glow = StreakSpot(local, input.Sizes.zz, sigma, sigma * sinE) * input.Sizes.w;

    float3 color = input.Color * (spot + glow) * GroundReflectance(ground) * exp(-ReflectedMist * reach);

#ifndef MAUS_LIGHT
    // Le trajet du sol à un point tiré sur la source, sans sa coque ; au bord d'un poteau, l'historique de l'image en fait une pénombre.
    [branch]
    if (max(color.r, max(color.g, color.b)) > 0.002)
    {
        float turn = InterleavedNoise(input.Position.xy);
        float2 place = float2(turn, frac(turn * 11.0 + 0.5)) * 2.0 - 1.0;
        float3 from = ground.World + float3(0.0, 0.01, 0.0) + ground.View * (0.01 + 0.0005 * reach);
        float3 toLamp = input.Lamp + float3(place.x * input.Half.x, 0.0, place.y * input.Half.y) - from;
        float away = length(toLamp);
        if (RayBlocked(from, toLamp / away, away - 0.4))
        {
            return o;
        }
    }

    // L'anticrénelage cherche la traînée où elle était, comme le reste du reflet : dans une flaque avec la source, sur le bitume avec lui.
    o.Motion = float4(ReflectedVelocity(ground.World, ground.View, reach, ground.Roughness), 1.0, 0.0) * Luminance(color);
#endif

    o.Color = float4(color, 0.0);
    return o;
}
