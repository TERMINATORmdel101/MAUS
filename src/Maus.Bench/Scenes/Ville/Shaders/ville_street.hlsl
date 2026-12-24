// Benchmark MAUS, ville : sol (module VilleStreet). Chaussée en asphalte mouillé avec ses marquages, ses plaques et ses grilles ; trottoirs
// en dalles de béton ; tranches en pierre. L'eau se lit par ville_water.hlsli (dans ville_materials.hlsli). Boîte 0 : la chaussée ; 1 : trottoirs.
#include "ville_boxes.hlsli"
#include "ville_materials.hlsli"
#include "ville_ground_damage.hlsli"
#include "ville_ground_road.hlsli"
#include "ville_ground_walk.hlsli"

// Mêmes valeurs que VilleLayout et VilleCpuGround (vérifié par VilleMateriauxTests) : rues transversales, demi-largeur de leur chaussée et
// bande où il n'y a pas de grille, grilles d'évacuation.
static const float2 StreetCrossings = float2(168.0, 340.0);
static const float StreetCrossHalf = 4.5;
static const float StreetCrossBand = 8.0;
static const float StreetDrainX = 4.25;
static const float StreetDrainFirst = 6.0;
static const float StreetDrainStep = 24.0;

static const float3 StreetPaintWhite = float3(0.6, 0.59, 0.55);

// Bande peinte d'après sa distance au bord, adoucie sur la taille d'un pixel.
float PaintBand(float inside)
{
    float blur = max(fwidth(inside), 1e-4);
    return saturate(inside / blur + 0.5);
}

// Marquages : ligne d'axe discontinue (3 m peints, 10 m vides), passages piétons aux carrefours, de part et d'autre, sur la rue et sur la
// rue transversale. a = couverture, déjà usée par endroits.
float4 StreetPaint(float2 p)
{
    float ax = abs(p.x);
    float nearest = abs(p.y - StreetCrossings.x) < abs(p.y - StreetCrossings.y) ? StreetCrossings.x : StreetCrossings.y;
    float dz = p.y - nearest;
    float adz = abs(dz);

    // Axe : interrompu dans les carrefours.
    float dash = abs(frac((p.y + 1.5) / 13.0) * 13.0 - 1.5);
    float axis = PaintBand(0.065 - ax) * PaintBand(1.5 - dash) * step(StreetCrossBand + 4.0, adz);

    // Passages piétons : bandes de 50 cm tous les mètres, dans le prolongement des trottoirs transversaux.
    float alongMain = PaintBand(min(adz - 5.0, 7.6 - adz)) * PaintBand(4.15 - ax);
    float stripeMain = PaintBand(0.25 - abs(frac(p.x + 0.5) - 0.5));
    float alongCross = PaintBand(min(ax - 5.0, 7.6 - ax)) * PaintBand(4.15 - adz);
    float stripeCross = PaintBand(0.25 - abs(frac(dz + 0.5) - 0.5));
    float zebra = max(alongMain * stripeMain, alongCross * stripeCross);

    // Usure : chaque bande à son âge ; les pneus l'effacent dans les ornières.
    float stripeId = alongMain > 0.0 ? floor(p.x + 0.5) : floor(dz + 0.5);
    float age = Hash31(float3(stripeId, sign(dz), 23.0));
    float worn = MatConcreteMap.Sample(AnisoWrap, p * float2(0.9, 0.7) + 0.23).a;
    float tracks = exp(-(ax - 1.35) * (ax - 1.35) / 0.1) + exp(-(ax - 3.15) * (ax - 3.15) / 0.1);
    float keep = saturate(1.25 - lerp(0.2, 0.75, age) - worn * 0.6 - tracks * 0.25 * age);
    return float4(StreetPaintWhite * lerp(0.8, 1.0, age), max(axis * saturate(keep + 0.25), zebra * keep));
}

// Caniveau : x = sens du courant le long de z, vers la grille la plus proche (le caniveau de VilleCpuGround descend vers chacune) ;
// y = 1 le long des bordures de la rue, 0 dans les carrefours, où il n'y a ni bordure ni grille.
float2 StreetChannel(float2 p)
{
    float adz = min(abs(p.y - StreetCrossings.x), abs(p.y - StreetCrossings.y));
    float w = frac((p.y - StreetDrainFirst) / StreetDrainStep) * StreetDrainStep;
    return float2(w < StreetDrainStep * 0.5 ? -1.0 : 1.0, step(StreetCrossBand, adz) * step(abs(p.x), StreetCrossHalf));
}

// Plaques d'égout au milieu des voies, une par tronçon de 29 m, d'un côté ou de l'autre ; grilles d'évacuation au pied des bordures.
// Sans branchement : les dérivées restent justes au bord des pièces, et MatCastIron ne fait rien hors d'elles.
void StreetFixtures(inout VilleMaterial m, float2 p)
{
    float adz = min(abs(p.y - StreetCrossings.x), abs(p.y - StreetCrossings.y));

    // Plaque : fonte ronde de 66 cm, cadre poli, quadrillage de plots, deux trous de levage.
    float cell = floor((p.y + 40.0) / 29.0);
    float3 h = Hash33(float3(cell, 61.0, 2.0));
    float2 center = float2((h.x < 0.5 ? -1.0 : 1.0) * lerp(1.9, 2.6, h.y), -40.0 + cell * 29.0 + 6.0 + h.z * 17.0);
    float2 d = p - center;
    float r = length(d);
    {
        float blur = max(fwidth(r), 1e-4);
        float cover = saturate((0.335 - r) / blur + 0.5) * step(0.15, h.z);
        float frame = saturate((r - 0.3) / blur + 0.5);
        float angle = h.x * TAU;
        float2 q = float2(d.x * cos(angle) - d.y * sin(angle), d.x * sin(angle) + d.y * cos(angle)) / 0.05;
        float2 g = abs(frac(q) - 0.5);
        float fine = saturate(1.5 - max(fwidth(q.x), fwidth(q.y)) * 2.0);
        float studs = lerp(0.5, step(g.x, 0.3) * step(g.y, 0.3), fine);
        float lift = length(d - float2(0.2, 0.0) * float2(cos(angle), sin(angle)));
        float lift2 = length(d + float2(0.2, 0.0) * float2(cos(angle), sin(angle)));
        float hole = saturate((0.014 - min(lift, lift2)) / blur + 0.5);
        float relief = lerp(lerp(0.15, 0.9, studs), 0.75, frame);
        float3 bevel = float3(d.x, 0.0, d.y) / max(r, 1e-4) * smoothstep(0.31, 0.335, r) * 0.25;
        MatCastIron(m, cover, relief, hole, bevel, h.y);
    }

    // Grille : fonte de 40 cm de côté, barreaux en travers du courant ; l'eau tombe dans le noir entre eux. Aucune dans les carrefours.
    float k = round((p.y - StreetDrainFirst) / StreetDrainStep);
    float2 local = float2(abs(p.x) - StreetDrainX, p.y - (StreetDrainFirst + k * StreetDrainStep));
    {
        float2 blur = max(fwidth(local), 1e-4);
        float cover = saturate((0.2 - abs(local.x)) / blur.x + 0.5) * saturate((0.2 - abs(local.y)) / blur.y + 0.5) * step(StreetCrossBand, adz);
        float inner = saturate((0.17 - abs(local.x)) / blur.x + 0.5) * saturate((0.17 - abs(local.y)) / blur.y + 0.5);
        float slot = abs(frac(local.y / 0.055) * 0.055 - 0.0275);
        float fine = saturate(1.5 - blur.y / 0.055 * 2.0);
        float hole = inner * lerp(0.55, saturate((0.016 - slot) / blur.y + 0.5), fine);
        float3 h2 = Hash33(float3(k, sign(p.x), 8.0));
        MatCastIron(m, cover, lerp(0.85, 0.6, inner), hole, 0.0, h2.x);
    }
}

// Sol tiédi autour d'une bouche qui fume (VilleStreet.WarmSpots : x, z, rayon sec en mètres dans Module0 à Module3) : la chaleur sort avec
// la vapeur et l'eau n'y tient pas. 1 contre la bouche, puis un long fondu jusqu'au sol mouillé ; trois bruits le déchirent, jamais un rond.
// Rien en mode léger, qui n'a pas de vapeur.
static const float WarmStart = 0.4;
static const float WarmEnd = 1.5;
static const float WarmTorn = 0.9;

float StreetWarmth(float2 p)
{
#ifdef MAUS_LIGHT
    return 0.0;
#else
    float4 spots[4] = { Module0, Module1, Module2, Module3 };
    float nearest = 1000.0;
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        if (spots[i].z > 0.0)
        {
            nearest = min(nearest, length((p - spots[i].xy) * float2(1.0, 0.82)) / spots[i].z);
        }
    }

    // Presque toute la rue est loin d'une bouche : ses bruits ne sont lus que là où ils peuvent changer quelque chose.
    float2 dx = ddx(p);
    float2 dy = ddy(p);
    [branch]
    if (nearest > WarmEnd + 0.5 * WarmTorn)
    {
        return 0.0;
    }

    float torn = MatConcreteMap.SampleGrad(AnisoWrap, p / 4.7 + 0.19, dx / 4.7, dy / 4.7).a * 0.6
        + MatConcreteMap.SampleGrad(AnisoWrap, p / 1.3 + 0.43, dx / 1.3, dy / 1.3).a * 0.25
        + MatConcreteMap.SampleGrad(AnisoWrap, p / 0.41 + 0.67, dx / 0.41, dy / 0.41).a * 0.15;
    return 1.0 - smoothstep(WarmStart, WarmEnd, nearest + (torn - 0.5) * WarmTorn);
#endif
}

GBufferOut OpaquePS(BoxPixel input)
{
    if (input.Normal.y < 0.5)
    {
        VilleMaterial side = MatCurb(input.World, input.Normal, Time);
        return PackMaterial(side, input.World);
    }

    float warmth = StreetWarmth(input.World.xz);
    if (input.Seed > 0.5)
    {
        VilleMaterial walk = MatSidewalk(input.World, Time, warmth);
        return MatPackGround(walk, input.World, GroundFlood);
    }

    VilleMaterial m = MatAsphaltPainted(input.World, Time, StreetPaint(input.World.xz), StreetChannel(input.World.xz), warmth);
    StreetFixtures(m, input.World.xz);
    return MatPackGround(m, input.World, GroundFlood);
}
