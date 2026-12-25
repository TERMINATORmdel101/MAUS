// Benchmark MAUS, ville : mobilier (module VilleProps). Pièces du Kit, matières par KitMaterial : lampadaires, bordures, câbles, plaques,
// panneaux, feux, distributeurs, vélos, casiers, plantes, cônes, chevalets. La vasque d'un lampadaire, les feux et la vitrine d'un
// distributeur sont des matières allumées (KitLit) ; leur lumière sur la rue vient du module Lumières. Les textes sont de vrais signes
// (ville_kit_text.hlsli, carte posée en t1 par VilleProps), jamais de faux caractères.
#include "ville_kit.hlsli"
#include "ville_kit_text.hlsli"

// Lignes de la carte des textes : mêmes numéros que VilleProps.Labels.
static const float LabelDigits = 0.0;   // 0123456789
static const float LabelHot = 1.0;      // ホット
static const float LabelCoffee = 2.0;   // コーヒー
static const float LabelCoffeeV = 3.0;  // コーヒー, vertical
static const float LabelSakeV = 4.0;    // 酒, vertical
static const float LabelRamenV = 5.0;   // ラーメン, vertical
static const float LabelBarV = 6.0;     // バー, vertical
static const float LabelYen = 7.0;      // 円
static const float LabelCake = 8.0;     // ケーキ
static const float LabelHours = 9.0;    // 8-20
static const float LabelRamen = 10.0;   // ラーメン

// Dessins peints d'après Params.z (Extra.x) sur la matière RoadSign.
static const float PaintSign = 1.0;     // panneau rond : Extra.y dit lequel (SignInk)
static const float PaintHours = 2.0;
static const float PaintMenu = 3.0;
static const float PaintGuard = 4.0;    // gaine jaune et noire au pied d'un poteau

// Même nombre, sur la matière Trim : les fontes posées au sol (VilleProps.Face). Les cerclages d'une lanterne, en Trim aussi, portent 1.
static const float IronManhole = 9.0;   // tampon d'égout
static const float IronDrain = 10.0;    // avaloir du caniveau
static const float IronCover = 11.0;    // regard du trottoir

// Ce qu'un panneau garde toujours de son encre, sous la crasse et la pluie : illisible, il n'avertirait plus personne.
static const float SignKept = 0.6;

// Distributeur : bas des rangées d'échantillons (VillePropMeshes.VendingRows), largeur d'une case.
static const float3 VendingRows = float3(0.87, 1.132, 1.394);
static const float VendingSlot = 0.11;

float RoundRect(float2 p, float2 lo, float2 hi, float radius)
{
    float2 c = (lo + hi) * 0.5;
    float2 e = (hi - lo) * 0.5 - radius;
    float2 d = abs(p - c) - e;
    float dist = length(max(d, 0.0)) + min(max(d.x, d.y), 0.0) - radius;
    float blur = max(fwidth(dist), 1e-4);
    return saturate(0.5 - dist / blur);
}

// Distance d'un point au bord d'un rectangle, nulle dedans (m).
float RectDistance(float2 p, float2 lo, float2 hi)
{
    return length(max(max(lo - p, p - hi), 0.0));
}

// Boisson d'une case : x = famille (0 café, 1 thé, 2 eau, 3 soda, 4 boisson sportive), y et z = tirages, w = chaude (rangée du bas).
float4 VendingDrink(float seed, float index)
{
    float3 h = Hash33(float3(seed, index, 17.0));
    float row = floor(index / 8.0);
    float family = row == 0.0 ? (h.x < 0.7 ? 0.0 : 1.0) : floor(h.x * 4.999);
    return float4(family, h.y, h.z, row == 0.0 ? 1.0 : 0.0);
}

// Couleurs d'une étiquette : fond (rgb), bande (rgb).
void DrinkColors(float4 drink, out float3 baseColor, out float3 band)
{
    float pick = drink.y;
    if (drink.x == 0.0)
    {
        baseColor = pick < 0.4 ? float3(0.12, 0.07, 0.04) : (pick < 0.7 ? float3(0.75, 0.6, 0.35) : float3(0.08, 0.1, 0.2));
        band = pick < 0.4 ? float3(0.8, 0.62, 0.3) : float3(0.95, 0.93, 0.88);
    }
    else if (drink.x == 1.0)
    {
        baseColor = pick < 0.5 ? float3(0.2, 0.45, 0.15) : float3(0.75, 0.82, 0.55);
        band = float3(0.92, 0.9, 0.8);
    }
    else if (drink.x == 2.0)
    {
        baseColor = float3(0.75, 0.85, 0.95);
        band = pick < 0.5 ? float3(0.1, 0.35, 0.8) : float3(0.2, 0.6, 0.85);
    }
    else if (drink.x == 3.0)
    {
        baseColor = pick < 0.35 ? float3(0.8, 0.08, 0.06) : (pick < 0.65 ? float3(0.95, 0.5, 0.05) : float3(0.95, 0.85, 0.15));
        band = float3(0.95, 0.95, 0.92);
    }
    else
    {
        baseColor = float3(0.15, 0.4, 0.85);
        band = float3(0.92, 0.94, 0.96);
    }
}

// Échantillon allumé : étiquette (fond, bande, motif clair), bouteille transparente au-dessus, bouchon, couvercle de métal. Éclairé par les
// tubes de la vitrine, plus fort en face, avec le reflet étroit du tube sur la courbe.
float3 VendingSampleColor(KitPixel p)
{
    float u = p.UV.x;
    float index = floor(u / 4.0);
    float piece = fmod(floor(u), 4.0);
    float around = frac(u);
    float4 drink = VendingDrink(p.Seed, index);
    float3 baseColor;
    float3 band;
    DrinkColors(drink, baseColor, band);
    // Tour : 0 regarde la vitre (axe z de la machine).
    float facing = 0.5 + 0.5 * saturate(cos(around * TAU));
    float glint = exp(-pow((frac(around - 0.09 + 0.5) - 0.5) / 0.025, 2.0));
    float3 color;
    if (piece == 0.0)
    {
        // Corps : étiquette avec une bande et une forme claire (fruit, feuille, goutte), sans texte ni marque.
        float v = p.UV.y;
        float bandMask = smoothstep(0.004, 0.0, abs(v - lerp(0.045, 0.08, drink.z)) - 0.012);
        float2 spot = float2((frac(around + 0.5) - 0.5) * 6.0, (v - 0.06) * 18.0);
        float shape = smoothstep(1.0, 0.85, length(spot)) * step(0.5, drink.z);
        color = lerp(baseColor, band, saturate(bandMask + shape * 0.7));
        color = drink.x == 2.0 ? lerp(color, float3(0.85, 0.92, 1.0), 0.4) : color;
    }
    else if (piece == 1.0)
    {
        // Épaule d'une bouteille (plastique clair sur la boisson) ou bord embouti d'une canette.
        color = drink.x == 2.0 || drink.x == 4.0 ? float3(0.7, 0.8, 0.9) : lerp(baseColor, 0.6.xxx, 0.5);
    }
    else if (piece == 2.0)
    {
        color = lerp(baseColor * 0.6, float3(0.8, 0.85, 0.9), 0.5);
    }
    else
    {
        color = drink.x == 3.0 ? band : (drink.x == 0.0 ? float3(0.55, 0.55, 0.57) : lerp(band, float3(0.9, 0.9, 0.9), 0.5));
    }

    return color * facing + glint * 0.35;
}

// Vitrine, bandeau, réglettes, afficheur, boutons : tout ce qui est allumé sur la face. uv = coordonnées de la machine (décalées, voir
// VillePropMeshes.Vending). light = lumière de la vitrine, ink = couleur de la caisse.
float3 VendingLitColor(KitPixel p, float3 ink)
{
    float2 uv = p.UV;
    float3 h = Hash33(float3(p.Seed, 3.0, 5.0));
    if (uv.x >= 39.5)
    {
        // Bouton d'une case : bleu pour le froid, rouge pour le chaud ; un sur dix éteint (épuisé).
        float index = floor((uv.x - 40.0) * 8.0);
        float4 drink = VendingDrink(p.Seed, index);
        float off = step(Hash31(float3(p.Seed, index, 61.0)), 0.1);
        float3 lamp = drink.w > 0.5 ? float3(1.0, 0.2, 0.12) : float3(0.25, 0.55, 1.0);
        return lerp(lamp * 1.2, float3(0.04, 0.04, 0.045), off);
    }

    if (uv.x >= 29.5)
    {
        // Afficheur à cristaux : vert sombre, le crédit à zéro en chiffres clairs.
        float2 q = (uv - float2(30.821, 0.804)) / 0.024;
        float digits = KitInk(KitNumberDistance(q, LabelDigits, 0.0, 3.0, 0.5), q, 0.05);
        return lerp(float3(0.02, 0.05, 0.03), float3(0.35, 1.0, 0.45), digits) * 0.6;
    }

    if (uv.x >= 19.5)
    {
        // Réglette d'une rangée : fond gris clair, étiquette blanche et prix noir sous chaque case, bande « ホット » rouge sous les chaudes.
        float mu = uv.x - 20.0;
        float row = uv.y < VendingRows.y - 0.06 ? 0.0 : (uv.y < VendingRows.z - 0.06 ? 1.0 : 2.0);
        float y0 = row == 0.0 ? VendingRows.x : (row == 1.0 ? VendingRows.y : VendingRows.z);
        float slot = clamp(floor((mu - 0.06) / VendingSlot), 0.0, 7.0);
        float index = row * 8.0 + slot;
        float4 drink = VendingDrink(p.Seed, index);
        float lx = mu - 0.06 - slot * VendingSlot;
        float ly = uv.y - (y0 - 0.058);
        float3 color = float3(0.55, 0.56, 0.58);
        float label = RoundRect(float2(lx, ly), float2(0.012, 0.03), float2(0.098, 0.058), 0.003);
        float price = drink.w > 0.5 ? 130.0 : (drink.x == 2.0 ? 110.0 : (drink.x == 3.0 ? 160.0 : 150.0));
        float2 q = (float2(lx, ly) - float2(0.03, 0.033)) / 0.024;
        float digits = KitInk(KitNumberDistance(q, LabelDigits, price, 3.0, 0.5), q, 0.055);
        float3 tag = drink.w > 0.5 ? float3(0.9, 0.12, 0.08) : float3(0.95, 0.95, 0.93);
        color = lerp(color, tag, label);
        color = lerp(color, drink.w > 0.5 ? float3(1.0, 0.95, 0.9) : float3(0.05, 0.05, 0.06), digits * label);
        return color;
    }

    if (uv.y >= 1.645)
    {
        // Bandeau allumé (et tube au plafond du creux) : dégradé de la couleur de la caisse, vague claire, pastilles ; sans texte ni marque.
        float y = (uv.y - 1.655) / 0.145;
        if (uv.y < 1.656)
        {
            return float3(1.1, 1.12, 1.15);
        }

        float3 tint = lerp(ink, float3(0.95, 0.95, 0.92), 0.08);
        float wave = smoothstep(0.035, 0.0, abs(y - 0.45 - 0.18 * sin(uv.x * 9.0 + h.x * 6.0)) - 0.04);
        return (lerp(tint * 0.6, tint, y) + wave * 0.5) * 0.6;
    }

    // Fond de la vitrine : plaque blanche éclairée par un tube en haut de chaque rangée, ombre portée sous chaque tablette.
    float y = uv.y;
    float row = y < VendingRows.y ? 0.0 : (y < VendingRows.z ? 1.0 : 2.0);
    float top = row == 0.0 ? VendingRows.y : (row == 1.0 ? VendingRows.z : 1.645);
    float bottom = row == 0.0 ? VendingRows.x : (row == 1.0 ? VendingRows.y : VendingRows.z);
    float rise = saturate((y - bottom) / max(top - bottom, 0.01));
    float3 back = lerp(float3(0.22, 0.24, 0.27), float3(0.62, 0.63, 0.66), rise * rise);
    back *= lerp(0.7, 1.0, saturate(1.0 - abs(uv.x - 0.5) * 1.6));

    // Reflet de la rue dans la vitre : une large bande oblique plus claire, à peine.
    float sheen = smoothstep(0.0, 0.12, 0.1 - abs(frac(uv.x * 0.8 + uv.y * 0.9 + h.z) - 0.5));
    return back + sheen * 0.04;
}

// Une tôle peinte du mobilier : son dessin, et où elle s'use. PropMaterial les donne toutes au même appel de MatMetal, que le compilateur
// recopierait sinon pour chacune.
struct PropSheet
{
    float3 Coat;
    float Age;
    float Edge;         // distance à l'arête la plus proche (m), 50 sans
    float Foot;
    float Kept;         // part de l'encre que rien n'efface
    float Smooth;       // rugosité la plus forte sous un film imprimé
    float Wet;
};

// Les chocs d'une tôle peinte : un éclat par-ci par-là, de 2 à 15 mm, son bord mangé, l'apprêt autour, et la rouille qui en a coulé.
// at : place sur la face (m) ; often : part des cases qui en portent un ; pixel : sa taille (m). La coulure tient dans la case du choc.
float3 SheetChips(float3 coat, float2 at, float seed, float often, float pixel)
{
    const float2 cell = float2(0.13, 0.31);
    float column = floor(at.x / cell.x);
    float2 q = float2(at.x / cell.x, at.y / cell.y + Hash31(float3(column, seed, 31.0)));
    float3 h = Hash33(float3(column, floor(q.y), seed + 57.0));
    float3 k = Hash33(float3(column, floor(q.y), seed + 91.0));
    float2 d = (frac(q) - float2(0.14 + 0.72 * h.x, 0.56 + 0.36 * h.y)) * cell;
    float seen = step(k.y, often) * saturate(1.6 - pixel / 0.005);
    float size = lerp(0.002, 0.014, k.x * k.x);
    float away = size - length(d * float2(1.0, 0.7 + 0.6 * h.z)) + (ValueNoise(float3(at * 240.0, seed)) - 0.5) * size * 1.3;
    float blur = max(pixel, 0.0006);
    float down = -d.y;
    float run = smoothstep(0.004 + pixel, 0.0008, abs(d.x + 0.0025 * sin(down * 90.0 + seed))) * saturate(1.0 - down / lerp(0.03, 0.17, k.z)) * step(0.0, down);
    coat = lerp(coat, coat * float3(0.5, 0.33, 0.2) + float3(0.022, 0.008, 0.002), run * seen * saturate(size / 0.006) * 0.85);
    coat = lerp(coat, float3(0.3, 0.29, 0.27), saturate((away + 0.0022) / blur + 0.5) * seen * 0.8);
    return lerp(coat, float3(0.1, 0.037, 0.014) * (0.6 + 0.8 * h.y), saturate(away / blur + 0.5) * seen);
}

// Un distributeur qui marche est entretenu : sa peinture ne s'écaille qu'au pied, aux angles et autour des trappes, plus loin par endroits.
// Ailleurs, des chocs isolés ; l'eau sale descend des joints et des trappes, la boue remonte du trottoir. at : place sur la face (m) ; edge :
// distance à l'arête ou à la trappe la plus proche (m) ; below : ce qui sépare ce point du joint d'où l'eau descend (m) ; keep : 1 sur ce qui
// doit rester lisible.
PropSheet VendingSheet(KitPixel p, float3 coat, float2 at, float edge, float below, float keep)
{
    float old = lerp(0.3, 1.0, frac(p.Trim.a));
    float pixel = 0.5 * (MatWidth(p.World.x, 1.0) + MatWidth(p.World.y, 1.0) + MatWidth(p.World.z, 1.0));
    float fine = saturate(1.6 - pixel / 0.006);
    float ragged = ValueNoise(p.World * 7.0 + p.Seed) * 0.6 + ValueNoise(p.World * 23.0 + p.Seed) * 0.4;
    float foot = smoothstep(0.34, 0.03, p.World.y - 0.14);
    // La rouille mord les bords par endroits, d'un coup : des bouts d'arête sains, d'autres mangés sur trois doigts.
    float bite = max(foot, smoothstep(0.08, 0.0, edge)) * lerp(0.3, 1.05, ValueNoise(p.World * 2.7 + p.Seed + 5.0)) + ragged * 0.7;

    float runs = ValueNoise(float3(at.x * 83.0, at.y * 1.7, p.Seed + 4.0)) * 0.6 + ValueNoise(float3(at.x * 31.0, at.y * 2.9, p.Seed + 8.0)) * 0.4;
    runs = lerp(0.22, smoothstep(0.46, 0.76, runs), fine) * smoothstep(0.5 * ragged + 0.12, 0.0, below);
    coat = lerp(coat, coat * float3(0.52, 0.42, 0.32) + float3(0.012, 0.006, 0.002), runs * old * (1.0 - 0.6 * keep));
    coat = SheetChips(coat, at, p.Seed, 0.5 * old * (1.0 - keep), pixel);
    float mud = smoothstep(0.34, 0.0, p.World.y - 0.14 - (ragged - 0.4) * 0.35);
    coat = lerp(coat, float3(0.043, 0.036, 0.028), mud * 0.5 * old);

    PropSheet s;
    s.Coat = coat;
    s.Age = lerp(0.05, 0.25 + 0.65 * old, smoothstep(0.76, 0.96, bite) * saturate(old * 1.4) * (1.0 - 0.7 * keep));
    s.Edge = edge;
    s.Foot = foot * 0.7;
    s.Kept = 0.0;
    s.Smooth = 1.0;
    s.Wet = 0.5;
    return s;
}

// Bas de la porte, peint : laque de la caisse, réclame (vague et « コーヒー »), pastille des pièces acceptées, autocollants usés à demi
// arrachés, rayures, crasse du pied. uv = coordonnées de la machine.
PropSheet VendingPanelSheet(KitPixel p)
{
    float2 uv = p.UV;
    float3 h = Hash33(float3(p.Seed, 7.0, 3.0));
    float3 lacquer = p.Trim.rgb;
    float3 accent = h.x < 0.5 ? float3(0.85, 0.42, 0.06) : float3(0.08, 0.18, 0.5);
    float3 color = lacquer;
    bool front = abs(p.Normal.y) < 0.5 && uv.x > 0.0 && uv.x < 1.0;
    if (front)
    {
        // Réclame : une large vague de la couleur d'accent sur la moitié gauche, au-dessus de la trappe.
        float wave = 0.5 + 0.06 * sin(uv.x * 7.0 + h.y * 6.0);
        float band = saturate((uv.y - wave) / max(fwidth(uv.y), 1e-4) + 0.5) * saturate((0.82 - uv.y) / max(fwidth(uv.y), 1e-4) + 0.5) * step(uv.x, 0.72);
        color = lerp(color, accent, band);
        float2 q = (uv - float2(0.08, 0.66)) / 0.1;
        float word = KitLabelInk(q, LabelCoffee, 4.0, 1.0, false, 0.07) * band;
        color = lerp(color, float3(0.96, 0.95, 0.9), word);

        // Pièces acceptées : pastille blanche, quatre ronds (10, 50, 100, 500) au-dessus du monnayeur.
        float sticker = RoundRect(uv, float2(0.76, 0.42), float2(0.93, 0.48), 0.008);
        color = lerp(color, float3(0.9, 0.9, 0.86), sticker);
        [unroll]
        for (int k = 0; k < 4; k++)
        {
            float2 c = float2(0.785 + k * 0.04, 0.45);
            float coin = RoundRect(uv, c - 0.016, c + 0.016, 0.016);
            float3 metal = k == 0 ? float3(0.6, 0.35, 0.2) : float3(0.62, 0.62, 0.6);
            color = lerp(color, metal, coin * sticker);
            float value = k == 0 ? 10.0 : (k == 1 ? 50.0 : (k == 2 ? 100.0 : 500.0));
            float n = k < 2 ? 2.0 : 3.0;
            float2 dq = (uv - c + float2((1.0 + n) * 0.0045, 0.009)) / 0.018;
            color = lerp(color, float3(0.1, 0.1, 0.1), KitInk(KitNumberDistance(dq, LabelDigits, value, n, 0.5), dq, 0.06) * coin);
        }

        // Autocollants usés : rectangles pâlis, bords déchirés, l'un arraché à moitié (colle grise).
        float2 s0 = float2(0.06 + 0.12 * h.y, 0.39);
        float tear = ValueNoise(float3(uv * 24.0, p.Seed));
        float paper = RoundRect(uv, s0, s0 + float2(0.16, 0.07), 0.004) * step(0.3 + 0.4 * saturate((uv.x - s0.x) / 0.16), tear + 0.35);
        color = lerp(color, float3(0.82, 0.8, 0.7), paper * 0.85);
        float2 s1 = float2(0.6, 0.6 + 0.08 * h.z);
        float glue = RoundRect(uv, s1, s1 + float2(0.1, 0.06), 0.004) * smoothstep(0.3, 0.7, tear);
        color = lerp(color, lerp(color, float3(0.55, 0.53, 0.5), 0.45), glue * 0.7);
        float hot = RoundRect(uv, float2(0.6, 0.72), float2(0.72, 0.775), 0.01);
        color = lerp(color, float3(0.8, 0.07, 0.05), hot);
        float2 hq = (uv - float2(0.606, 0.7295)) / 0.036;
        color = lerp(color, float3(0.97, 0.95, 0.9), KitLabelInk(hq, LabelHot, 3.0, 1.0, false, 0.08) * hot);
    }

    // Les bords de la porte, et ceux des deux trappes et du monnayeur (VillePropMeshes.Vending). L'eau descend du joint de la vitrine, et de
    // sous le monnayeur.
    float edge = 50.0;
    float below = 50.0;
    float keep = 0.0;
    if (front)
    {
        edge = min(min(uv.x, 1.0 - uv.x), uv.y - 0.05);
        edge = min(edge, RectDistance(uv, float2(0.09, 0.12), float2(0.71, 0.38)) + 0.02);
        edge = min(edge, RectDistance(uv, float2(0.78, 0.16), float2(0.91, 0.27)) + 0.02);
        edge = min(edge, RectDistance(uv, float2(0.77, 0.5), float2(0.92, 0.79)) + 0.03);
        below = uv.y < 0.5 && abs(uv.x - 0.845) < 0.075 ? 0.5 - uv.y : 0.845 - uv.y;
        keep = RoundRect(uv, float2(0.75, 0.41), float2(0.94, 0.49), 0.01);
    }

    return VendingSheet(p, color, uv, max(edge, 0.0), below, keep);
}

// Habillage d'un flanc, comme une photo publicitaire sans marque : fond en dégradé avec la lumière du studio, une grande canette
// ombrée (reflets du métal, couvercle, gouttes de condensation), « コーヒー » en vertical, une pastille de prix. s : mètres dans l'image
// (0,58 × 1,12), lu de gauche à droite vu de dehors.
float3 VendingPrint(float2 s, float seed, float3 inkA, float3 inkB, float blur)
{
    float3 color = lerp(inkA * 0.3, inkA * 1.05, saturate(s.y / 1.12));
    color += inkA * 0.7 * exp(-dot(s - float2(0.34, 0.6), s - float2(0.34, 0.6)) / 0.05);
    [unroll]
    for (int i = 0; i < 5; i++)
    {
        float3 h = Hash33(float3(seed, i, 21.0));
        float2 c = float2(h.x * 0.58, 0.3 + h.y * 0.75);
        float r = lerp(0.04, 0.09, h.z);
        color += lerp(float3(0.9, 0.9, 0.85), inkB, 0.6) * 0.07 * saturate((r - length(s - c)) / 0.03) * step(0.4, h.z);
    }

    const float cx = 0.36;
    const float hw = 0.13;
    const float bottom = 0.2;
    const float top = 0.8;
    float u = (s.x - cx) / hw;
    if (abs(u) < 1.0)
    {
        float bulge = sqrt(saturate(1.0 - u * u));
        float e = 0.032 * bulge;
        float shade = 0.28 + 0.72 * bulge;
        float spec = exp(-pow((u + 0.48) / 0.09, 2.0)) * 0.85 + exp(-pow((u - 0.64) / 0.05, 2.0)) * 0.3;
        if (s.y > bottom - e && s.y < top - e)
        {
            float3 can = inkB;
            float wave = 0.47 + 0.045 * sin(u * 2.3 + seed);
            can = lerp(can, float3(0.92, 0.92, 0.88), KitStroke(abs(s.y - wave), 0.022, blur));
            float metal = step(top - e - 0.03, s.y) + step(s.y, bottom - e + 0.025);
            can = lerp(can, float3(0.55, 0.56, 0.58), saturate(metal));
            can = can * shade + spec;
            float n = ValueNoise(float3(s * 95.0, seed + 5.0));
            float drop = smoothstep(0.74, 0.8, n);
            can = lerp(can, can * 0.85, drop) + smoothstep(0.84, 0.9, n) * 0.3;
            color = can;
        }
        else if (abs(s.y - top) < e)
        {
            float back = (s.y - top) / max(e, 1e-4);
            float3 lid = lerp(float3(0.62, 0.63, 0.64), float3(0.32, 0.33, 0.35), back * 0.5 + 0.5);
            float ring = KitStroke(abs(length(float2(u, back)) - 0.78), 0.06, 0.08);
            color = lerp(lid, lid * 0.6, ring);
        }
    }

    // « コーヒー » en vertical, grand, à gauche de la canette ; pastille de prix ronde en bas à droite, « 130 ».
    float2 q = float2((s.x - 0.04) / 0.13, (1.06 - s.y) / 0.13);
    color = lerp(color, float3(0.97, 0.96, 0.92), KitLabelInk(q, LabelCoffeeV, 4.0, 1.0, true, 0.065));
    float badge = KitStroke(length(s - float2(0.48, 0.12)), 0.07, blur);
    color = lerp(color, float3(0.85, 0.08, 0.06), badge);
    float2 pq = (s - float2(0.432, 0.096)) / 0.048;
    color = lerp(color, float3(0.97, 0.95, 0.9), badge * KitInk(KitNumberDistance(pq, LabelDigits, 130.0, 3.0, 0.5), pq, 0.07));
    return color;
}

// Trappe en plastique fumé (u au-delà de 50) ou inox brossé (au-delà de 60) : stries fines dans un sens, un peu de crasse dans les creux.
VilleMaterial VendingFitting(KitPixel p)
{
    bool steel = p.UV.x >= 59.5;
    float brush = ValueNoise(float3(p.World.x * 3.0 + p.World.z * 3.0, p.World.y * 900.0, p.Seed));
    VilleMaterial m = KitFlat(p, steel ? lerp(0.42, 0.62, brush).xxx : float3(0.035, 0.035, 0.04), steel ? lerp(0.22, 0.34, brush) : 0.12, steel ? 1.0 : 0.0, 0.0);
    m.Wet = max(m.Wet, 0.5 * Weather.y);
    return m;
}

// Caisse : tôle laquée (Trim). Flancs : habillage imprimé, étiquette de consignes pâlie (lignes sans texte lisible), crasse au pied ;
// l'usure de la tôle passe par-dessus l'habillage (flancs de 0,55 m : la porte est à part). u au-delà de 10 : laque nue (montants).
PropSheet VendingCaseSheet(KitPixel p)
{
    float3 coat = p.Trim.rgb;
    float printed = 0.0;
    float edge = 50.0;
    float2 q = p.UV;
    if (abs(p.Normal.y) < 0.5 && q.x < 5.0)
    {
        float3 h = Hash33(float3(p.Seed, 5.0, 9.0));
        float3 inkA = h.x < 0.34 ? float3(0.05, 0.08, 0.2) : (h.x < 0.67 ? float3(0.04, 0.14, 0.42) : float3(0.05, 0.22, 0.1));
        float3 inkB = h.y < 0.5 ? float3(0.9, 0.42, 0.04) : (h.y < 0.8 ? float3(0.75, 0.06, 0.08) : float3(0.1, 0.55, 0.85));
        float2 blur2 = max(fwidth(q), 1e-4);
        float blur = max(blur2.x, blur2.y);
        float2 inside2 = saturate((min(q - float2(0.04, 0.62), float2(0.51, 1.74) - q)) / blur2 + 0.5);
        float inside = inside2.x * inside2.y;
        float3 print = VendingPrint((q - float2(0.04, 0.62)) * float2(1.234, 1.0), p.Seed, inkA, inkB, blur * 1.234);
        print *= 0.9 + 0.1 * ValueNoise(float3(q * 70.0, p.Seed));
        print = lerp(print, Luminance(print).xxx * 1.05, 0.12 * saturate(q.y - 0.8));
        // Le film imprimé se décolle par les coins, puis par les bords, plus avec l'âge ; deux tailles d'accrocs qui ne se répètent pas.
        float2 border = min(q - float2(0.04, 0.62), float2(0.51, 1.74) - q);
        float peel = ValueNoise(float3(q * 6.1, p.Seed + 1.0)) * 0.6 + ValueNoise(float3(q * 27.0, p.Seed + 2.0)) * 0.4;
        float corner = min(border.x, border.y) + 0.35 * max(border.x, border.y);
        float kept = smoothstep(0.0, 0.004, corner + 0.045 - frac(p.Trim.a) * 0.17 * smoothstep(0.35, 0.8, peel));
        printed = inside * kept;
        coat = lerp(lerp(coat, coat * 0.6 + 0.05, inside), print, printed);
        edge = min(min(q.x, 0.555 - q.x), min(q.y - 0.05, 1.83 - q.y));

        // Étiquette de consignes, pâlie par le soleil : lignes grises floues, pictogramme rond du tri.
        float label = RoundRect(q, float2(0.1, 0.28), float2(0.42, 0.44), 0.006);
        float lines = step(0.5, frac((q.y - 0.29) / 0.03)) * step(0.3, q.y) * step(q.y, 0.42) * step(q.x, 0.36 - 0.1 * step(q.y, 0.33)) * step(0.12, q.x);
        float fade = ValueNoise(float3(q * 40.0, p.Seed + 9.0));
        float3 paper = lerp(float3(0.62, 0.6, 0.52), float3(0.35, 0.35, 0.35), lines * 0.6 * fade);
        coat = lerp(coat, paper, label * smoothstep(0.2, 0.35, fade + 0.15));
        float recycle = KitStroke(abs(length(q - float2(0.47, 0.36)) - 0.04), 0.008, blur);
        coat = lerp(coat, float3(0.6, 0.6, 0.56), recycle);
    }

    // Un montant de la vitrine : sa hauteur part de son pied, ses deux bords sont à 17 cm sur le flanc.
    float below = q.x < 5.0 ? 1.83 - q.y : 50.0;
    if (abs(p.Normal.y) < 0.5 && q.x > 9.5)
    {
        q.x -= 10.0;
        edge = min(min(q.x, q.x > 0.07 ? 0.174 - q.x : 50.0), min(q.y, 0.83 - q.y));
        below = 0.83 - q.y;
    }

    PropSheet s = VendingSheet(p, coat, q, max(edge, 0.0), below, 0.0);
    s.Smooth = lerp(1.0, 0.2, printed);
    return s;
}

// Papier d'une lanterne (instance en matière Signal, Extra.x = 1) : côtes de bambou tous les 3,5 cm, papier plus épais et plus sombre
// vers les cerclages, un vrai mot peint de chaque côté, face au trottoir qui arrive et à celui qui part : « 酒 » en grand, ou « ラーメン »
// en colonne. Centre à 2,3 m (VilleLayout.Lanterns) ; UV.x fait le tour, 0 et 0,5 le long de la rue.
float LanternPaper(KitPixel p)
{
    float y = p.World.y - 2.3;
    float ribs = 0.8 + 0.2 * smoothstep(0.0, 0.35, abs(frac(y / 0.035) - 0.5));
    float glow = 0.55 + 0.45 * saturate(1.0 - (y * y) / 0.09);
    float around = (frac(p.UV.x * 2.0 + 0.5) - 0.5) * 0.63;
    bool sake = Hash31(float3(p.Seed, 2.0, 9.0)) < 0.55;
    float ink = sake
        ? KitLabelInk(float2(around / 0.3 + 0.5, (0.15 - y) / 0.3), LabelSakeV, 1.0, 1.0, true, 0.06)
        : KitLabelInk(float2(around / 0.125 + 0.5, (0.25 - y) / 0.125), LabelRamenV, 4.0, 1.0, true, 0.075);
    return ribs * glow * (1.0 - 0.9 * ink);
}

// Un panneau rond de 60 cm, peint d'un seul tenant : un anneau et des barres posés devant le disque se battaient avec lui dès trente mètres.
// at : place sur le disque (m), y vers le haut ; kind : 0 sens interdit, 1 arrêt interdit, 2 stationnement interdit, au-delà la vitesse.
float3 SignInk(float2 at, float kind, float blur)
{
    const float3 red = float3(0.42, 0.03, 0.03);
    const float3 white = float3(0.75, 0.75, 0.72);
    if (kind < 0.5)
    {
        float2 bar = float2(0.21, 0.045) - abs(at);
        return lerp(red, white, saturate(min(bar.x, bar.y) / blur + 0.5));
    }

    float3 field = float3(0.03, 0.1, 0.38);
    float lines = KitStroke(abs(length(at) - 0.252), 0.048, blur);
    if (kind > 2.5)
    {
        // Les chiffres font 25 cm de haut.
        float2 q = (at + float2(0.189, 0.126)) / 0.252;
        field = lerp(white, float3(0.03, 0.12, 0.45), KitInk(KitNumberDistance(q, LabelDigits, kind, 2.0, 0.5), q, 0.075));
    }
    else
    {
        lines = max(lines, KitStroke(abs(at.x + at.y) * 0.7071, 0.03, blur));
        lines = kind < 1.5 ? max(lines, KitStroke(abs(at.x - at.y) * 0.7071, 0.03, blur)) : lines;
    }

    return lerp(field, red, lines);
}

// Un panneau ou son panonceau : un film imprimé sur de la tôle. Il pâlit et se salit, mais la rouille n'y entre que par le bord et par les
// deux boulons, d'où elle coule un peu. bolts : hauteur des boulons de part et d'autre du milieu (m), 0 sans.
PropSheet SignSheet(KitPixel p, float3 ink, float2 at, float edge, float bolts)
{
    float old = frac(p.Trim.a);
    float ragged = ValueNoise(float3(at * 31.0, p.Seed)) * 0.6 + ValueNoise(float3(at * 90.0, p.Seed)) * 0.4;
    // La pluie y laisse des traînées ternes, plus longues avec l'âge.
    float stain = ValueNoise(float3(at.x * 41.0, at.y * 4.3, p.Seed + 6.0)) * 0.6 + ValueNoise(float3(at * 13.0, p.Seed + 7.0)) * 0.4;
    ink *= lerp(1.0.xxx, float3(0.66, 0.6, 0.53), smoothstep(0.42, 0.78, stain) * lerp(0.35, 0.9, old));

    // Un liseré, et des éclats de un à trois centimètres là où une échelle ou un rétroviseur l'ont touché : la rouille au milieu, l'apprêt autour.
    float rusty = smoothstep(lerp(0.004, 0.02, smoothstep(0.35, 0.85, ragged) * old), 0.0, edge);
    float bite = 0.036 * old * smoothstep(0.5, 0.74, ragged) - edge;
    float blur = max(0.5 * (MatWidth(at.x, 1.0) + MatWidth(at.y, 1.0)), 0.0006);
    ink = lerp(ink, float3(0.3, 0.29, 0.27), saturate(bite / blur + 0.5) * 0.8);
    float bare = saturate((bite - 0.003) / blur + 0.5);
    ink = lerp(ink, float3(0.13, 0.048, 0.018), bare);
    rusty = max(rusty, bare);
    if (bolts > 0.0)
    {
        float2 d = float2(at.x, abs(at.y) - bolts);
        float reach = length(d);
        rusty = max(rusty, smoothstep(0.011 + 0.014 * old * ragged, 0.008, reach));
        float2 run = float2(at.x + 0.006 * sin(at.y * 60.0 + p.Seed), (at.y > 0.0 ? bolts : -bolts) - at.y);
        float drip = smoothstep(0.008, 0.002, abs(run.x)) * smoothstep(0.03 + 0.07 * old, 0.0, run.y) * step(0.0, run.y);
        ink = lerp(ink, ink * float3(0.72, 0.62, 0.55) + float3(0.02, 0.008, 0.0), drip * old);
        ink = lerp(ink, 0.3.xxx, smoothstep(0.009, 0.007, reach));
    }

    PropSheet s;
    s.Coat = ink;
    s.Age = lerp(0.06 + 0.08 * old, 0.35 + 0.6 * old, rusty);
    s.Edge = edge;
    s.Foot = 0.0;
    s.Kept = SignKept * (1.0 - rusty);
    s.Smooth = 1.0;
    s.Wet = 0.5;
    return s;
}

// Faces peintes de la matière RoadSign (Extra.x) : panneau rond, panonceau d'horaires, gaine jaune et noire.
PropSheet PaintedSheet(KitPixel p)
{
    float code = p.Extra.x;
    float2 uv = p.UV;
    if (code == PaintGuard)
    {
        // Bandes en biais de 9 cm, qui font un nombre entier de fois le tour ; plastique épais, usé au pied.
        float along = uv.x * 6.0 + uv.y / 0.18;
        float band = (abs(frac(along) - 0.5) - 0.25) / max(fwidth(along), 1e-4);
        PropSheet s;
        s.Coat = lerp(float3(0.025, 0.025, 0.024), float3(0.5, 0.33, 0.02), saturate(0.5 + band));
        s.Age = frac(p.Trim.a);
        s.Edge = min(uv.y, 1.05 - uv.y);
        s.Foot = smoothstep(0.7, 0.1, p.World.y - 0.14);
        s.Kept = 0.0;
        s.Smooth = 1.0;
        s.Wet = 0.5;
        return s;
    }

    if (code == PaintHours)
    {
        // Panonceau de 42 × 16 cm (VilleProps.Signs).
        const float2 size = float2(0.42, 0.16);
        float2 rim = min(uv, 1.0 - uv) * size;
        float2 q = (uv * size - float2(0.06, 0.02)) / 0.12;
        float text = KitLabelInk(q, LabelHours, 4.0, 0.5, false, 0.06);
        return SignSheet(p, lerp(float3(0.78, 0.78, 0.75), float3(0.05, 0.05, 0.06), text), (uv - 0.5) * size, min(rim.x, rim.y), 0.0);
    }

    float2 at = (uv - 0.5) * 0.6;
    return SignSheet(p, SignInk(at, p.Extra.y, max(fwidth(at.y), 1e-4)), at, 0.3 - length(at), 0.252);
}

// Une ligne écrite à la main sur l'ardoise : à peine penchée, jamais tout à fait de la même taille. at : son début (m) ; size : hauteur d'un
// signe (m) ; h : tirage de la ligne.
float2 ChalkLine(float2 uv, float2 at, float size, float3 h)
{
    float2 d = uv - at - (h.xy - 0.5) * float2(0.02, 0.012);
    return float2(d.x, d.y - d.x * (h.z - 0.5) * 0.13) / (size * lerp(0.92, 1.08, h.x));
}

// Un prix à la craie, trois chiffres et « 円 ».
float ChalkPrice(float2 q, float price)
{
    return max(KitInk(KitNumberDistance(q, LabelDigits, price, 3.0, 0.5), q, 0.07), KitLabelInk(q - float2(1.64, 0.0), LabelYen, 1.0, 1.0, false, 0.07));
}

// Ardoise d'un chevalet : trois cartes selon la maison, ses prix à elle, un bol ou une tasse qui fume. La craie est mal effacée, et la pluie
// l'a fait couler.
float3 MenuBoard(KitPixel p)
{
    float2 uv = p.UV;
    float3 house = Hash33(float3(p.Seed, 164.0, 3.0));
    float3 a = Hash33(float3(p.Seed, 165.0, 3.0));
    float3 b = Hash33(float3(p.Seed, 166.0, 3.0));
    float kind = floor(house.x * 2.999);

    float3 slate = float3(0.035, 0.04, 0.038) * (0.8 + 0.4 * ValueNoise(float3(uv * 9.0, p.Seed)));
    float smear = smoothstep(0.55, 0.9, ValueNoise(float3(uv.x * 4.0, uv.y * 14.0, p.Seed + 3.0)));
    float run = smoothstep(0.6, 0.95, ValueNoise(float3(uv.x * 95.0, uv.y * 4.0, p.Seed + 4.0))) * saturate(1.4 - uv.y / 0.55);
    slate += (smear + run) * 0.05;
    float chalk = 0.6 + 0.4 * ValueNoise(float3(uv * 180.0, p.Seed));

    // 0 : ramen et saké ; 1 : gâteau et café ; 2 : café et boisson chaude.
    float2 first = kind == 0.0 ? float2(LabelRamen, 4.0) : kind == 1.0 ? float2(LabelCake, 3.0) : float2(LabelCoffee, 4.0);
    float2 second = kind == 0.0 ? float2(LabelSakeV, 1.0) : kind == 1.0 ? float2(LabelCoffee, 4.0) : float2(LabelHot, 3.0);
    float white = KitLabelInk(ChalkLine(uv, float2(0.05, 0.6), 0.095, a), first.x, first.y, 1.0, false, 0.07);
    white = max(white, KitLabelInk(ChalkLine(uv, float2(kind == 0.0 ? 0.17 : 0.06, 0.35), 0.08, b), second.x, second.y, 1.0, false, kind == 0.0 ? 0.035 : 0.07));
    float yellow = ChalkPrice(ChalkLine(uv, float2(0.16, 0.49), 0.07, a.zxy), 600.0 + 50.0 * floor(a.y * 6.0) - 150.0 * kind);
    yellow = max(yellow, ChalkPrice(ChalkLine(uv, float2(0.16, 0.25), 0.07, b.zxy), 300.0 + 30.0 * floor(b.y * 7.0)));

    // Le dessin : un bol, ou une tasse et son anse, sous trois filets de vapeur.
    float blur = max(fwidth(uv.y), 1e-4);
    float2 d = uv - float2(0.235 + (house.y - 0.5) * 0.1, 0.115);
    float round = kind == 0.0 ? 0.062 : 0.04;
    float side = d.y < 0.0 ? abs(length(d * float2(1.0, kind == 0.0 ? 1.15 : 0.75)) - round) : 1.0;
    side = min(side, max(abs(d.y), abs(d.x) - round));
    side = min(side, kind == 0.0 ? 1.0 : abs(length(d - float2(0.05, -0.02)) - 0.013));
    float steam = min(min(abs(d.x + 0.018 + 0.004 * sin(d.y * 160.0)), abs(d.x + 0.004 * sin(d.y * 160.0 + 1.0))), abs(d.x - 0.018 + 0.004 * sin(d.y * 160.0 + 2.0)));
    side = min(side, max(steam, abs(d.y - 0.027) - 0.015));
    white = max(white, KitStroke(side, 0.002, blur) * saturate(1.6 - blur / 0.004));
    white = max(white, KitStroke(abs(uv.y - 0.46 - 0.01 * (house.z - 0.5)), 0.0025, blur) * step(0.06, uv.x) * step(uv.x, 0.38));

    float3 color = lerp(slate, float3(0.85, 0.85, 0.8), white * chalk);
    return lerp(color, lerp(float3(0.9, 0.8, 0.35), float3(0.9, 0.5, 0.5), step(0.7, house.y)), yellow * chalk);
}

// Le dedans d'un buis : deux semis de feuilles couchées sur sa surface, la plus haute cache les autres, et du noir entre elles. Mat : l'eau
// reste sur celles de dehors. Plus fines que quelques pixels, il n'en reste que la teinte moyenne.
VilleMaterial FoliageCore(KitPixel p)
{
    float pixel = MatWidth(p.World.x, 1.0) + MatWidth(p.World.y, 1.0) + MatWidth(p.World.z, 1.0);
    float seen = saturate(1.8 - pixel / 0.007);
    float3 h = 0.5;
    float top = 0.0;
    float rib = 0.0;
    [branch]
    if (seen > 0.0)
    {
        [unroll]
        for (int i = 0; i < 16; i++)
        {
            float layer = i >> 3;
            float3 q = p.World / 0.024 + layer * 17.5;
            float3 cell = floor(q - 0.5) + float3(i & 1, (i >> 1) & 1, (i >> 2) & 1);
            float3 r = Hash33(cell);
            float3 axis = Hash33(cell + 57.0) - 0.5;
            axis = normalize(axis - p.Normal * dot(axis, p.Normal) + 1e-3);
            float3 d = q - cell - 0.15 - 0.7 * r;
            d -= p.Normal * dot(d, p.Normal) * 0.45;
            float along = dot(d, axis);
            float across = sqrt(max(dot(d, d) - along * along, 0.0));
            float width = 0.38 * (1.0 - along * along / 0.4);
            if (across < width && r.z > top)
            {
                top = r.z;
                h = r;
                rib = across / max(width, 1e-3);
            }
        }
    }

    float blade = top > 0.0 ? lerp(0.35, 1.0, top) * lerp(1.0, 0.55, rib * rib) : 0.04;
    VilleMaterial m;
    m.Albedo = p.Color.rgb * lerp(0.4, blade * lerp(0.7, 1.3, h.x), seen) * lerp(1.0.xxx, float3(1.4, 1.1, 0.75), h.y * 0.6 * seen);
    m.Roughness = 0.75;
    m.Normal = normalize(p.Normal + (h - 0.5) * 1.3 * seen);
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    return m;
}

// Feuillage. La partie entière d'UV.y dit la feuille : 0 une lame de dracéna, 1 le cœur d'un buis, 2 et plus une feuille de buis, chacune sa
// teinte ; quelques-unes ont roussi. UV.x : 0 à 1 d'un bord à l'autre, la nervure au milieu.
VilleMaterial FoliageMaterial(KitPixel p)
{
    float id = floor(p.UV.y + 1e-3);
    if (id == 1.0)
    {
        return FoliageCore(p);
    }

    float leaf = saturate(ValueNoise(p.World * 38.0 + p.Seed) * 0.6 + ValueNoise(p.World * 110.0 + p.Seed * 0.3) * 0.4);
    float3 h = Hash33(float3(id, p.Seed, 5.0));
    float3 albedo = p.Color.rgb * lerp(0.6, 1.15, leaf);
    if (id > 1.5)
    {
        albedo = p.Color.rgb * lerp(0.45, 1.25, h.x) * lerp(1.0.xxx, float3(1.5, 1.12, 0.7), h.y * 0.7);
        albedo = h.z > 0.95 ? float3(0.1, 0.05, 0.018) : albedo;
        // Le dessus reçoit la pluie et la poussière, le dedans reste sombre.
        albedo *= lerp(0.8, 1.1, leaf);
    }

    float vein = smoothstep(0.09, 0.0, abs(p.UV.x - 0.5)) * step(frac(p.UV.y), 0.95);
    albedo = lerp(albedo, albedo * 1.35 + 0.008, vein * 0.4);
    VilleMaterial m = KitFlat(p, albedo, lerp(0.6, 0.42, h.x), 0.0, 0.3);
    // Une feuille n'est jamais plate : l'éclat d'une lampe n'en prend qu'un bout.
    float3 bump = float3(ValueNoise(p.World * 60.0 + 3.0), ValueNoise(p.World * 60.0 + 11.0), ValueNoise(p.World * 60.0 + 23.0)) - 0.5;
    m.Normal = normalize(m.Normal + bump * 0.8);
    m.Wet = 0.25 * Weather.y;
    return m;
}

// Vitre d'un distributeur, devant l'affiche lumineuse et les échantillons : verre lisse, gouttes qui glissent. Mouillé à 0,6 au moins,
// c'est du verre pour la passe des reflets à l'écran, qui y pose la rue et le lampadaire selon l'angle (Fresnel du verre) : sans elle,
// la façade lumineuse faisait image imprimée.
VilleMaterial VendingGlass(KitPixel p)
{
    VilleMaterial m = KitLit(p, p.Color.rgb);
    MatFrame f = MatMakeFrame(p.World, p.Normal);
    float3 drops = MatDropLayer(f.P, Time, 0.03, 3.0);
    m.Roughness = lerp(0.04, 0.12, drops.z);
    m.Normal = normalize(f.N + (f.Along * drops.x + f.Up * drops.y) * Weather.x);
    m.Wet = lerp(0.6, 0.8, drops.z);
    // Une goutte sur la vitre fait loupe : la lumière derrière elle est un peu plus vive.
    m.Emissive *= 1.0 + 0.3 * drops.z * Weather.x;
    return m;
}

#ifndef MAUS_RAYS
// La fonte d'une pièce posée au sol : raised, 1 sur ce qui dépasse ; relief, ce que les roues et les pas en ont poli ; hole, le noir d'une
// ouverture. La rouille tient dans les creux. cloud et fine : deux lectures du béton, l'une large, l'autre fine.
VilleMaterial CastIronWorn(float raised, float relief, float hole, float3 lean, float seed, float cloud, float fine)
{
    VilleMaterial m = (VilleMaterial)0;
    MatCastIron(m, 1.0, relief, hole, lean, frac(seed));
    m.Albedo *= lerp(0.6, 1.2, fine);
    float rust = lerp(1.0, 0.25, raised) * smoothstep(0.42, 0.64, fine * 0.55 + (1.0 - cloud) * 0.45) * (1.0 - hole);
    m.Albedo = lerp(m.Albedo, float3(0.075, 0.031, 0.014), rust * 0.75);
    m.Metallic *= 1.0 - rust;
    m.Roughness = lerp(m.Roughness, 0.72, rust);
    return m;
}

// Un tampon d'égout et son cadre, dessinés sur un disque plat de 78 cm (VilleProps.ManholeMesh) : le cadre scellé au ras de la chaussée, le
// joint noir par où sort la vapeur, un anneau lisse, puis des couronnes de plots. Même fonte que les plaques peintes sur le sol
// (MatCastIron) : les pneus polissent les plots, la rouille et la terre restent entre eux. Son centre est en (Extra.y, Seed).
VilleMaterial ManholeCover(KitPixel p)
{
    const float joint = 0.342;
    const float row = 0.043;
    const float rows = 7.0;
    float2 d = p.World.xz - float2(p.Extra.y, p.Seed);
    float r = max(length(d), 1e-3);
    float2 away = d / r;
    // Largeur du pixel le long du rayon, puis en travers : vu en rasant, l'une vaut dix fois l'autre.
    float4 g = MatGrad(p.World.xz);
    float2 pixel = max(float2(abs(dot(g.xy, away)) + abs(dot(g.zw, away)), abs(g.x * away.y - g.y * away.x) + abs(g.z * away.y - g.w * away.x)), 3e-4);

    // Chaque couronne a son nombre de plots, d'environ 7 cm, décalés d'un demi d'une couronne à l'autre ; au milieu, un rond plein.
    float ring = floor(r / row);
    float around = TAU * (ring + 0.5) * row;
    float count = max(floor(around / 0.07 + 0.5), 1.0);
    float2 size = float2(row, around / count);
    float2 at = float2(r / row, (atan2(d.y, d.x) / TAU + 0.5) * count + 0.5 * ring);
    float2 seen = saturate(1.5 - 2.0 * pixel / size);
    // Les arêtes sont mangées : aucune rainure n'a la même largeur d'un bout à l'autre.
    float cloud = MatConcreteGrad(p.World.xz / 0.7, g, 1.0 / 0.7).a;
    float fine = MatConcreteGrad(p.World.xz / 0.17, g, 1.0 / 0.17).a;
    float2 studs = lerp(1.0 - 0.012 / size, saturate(((0.5 - abs(frac(at) - 0.5)) * size - 0.006 - (fine - 0.5) * 0.009) / pixel + 0.5), seen);
    float raised = studs.x * (ring < 0.5 ? 1.0 : studs.y);
    float plain = saturate((r - rows * row) / pixel.x + 0.5);
    raised = lerp(raised, 0.75, plain);

    // Deux trous de levage, face à face.
    float turn = p.Seed * 1.7;
    float2 axis = float2(cos(turn), sin(turn));
    float2 lift = float2(abs(dot(d, axis)) - 0.258, dot(d, float2(-axis.y, axis.x)));
    float blur = max(pixel.x, pixel.y);
    float hole = saturate((0.011 - max(abs(lift.x), abs(lift.y) * 0.5)) / blur + 0.5) * min(1.0, 0.022 / blur);
    hole = max(hole, WallLine(abs(r - joint), 0.0045, pixel.x));

    // Noire partout ; grise seulement où les roues passent.
    float relief = raised * lerp(0.08, 0.25, smoothstep(0.4, 0.7, cloud * 0.65 + fine * 0.35));
    // Aucun plot n'est resté tout à fait droit, mais de si peu que l'eau les couvre d'un seul reflet.
    float3 lean = (Hash33(float3(ring, floor(at.y), p.Seed)) - 0.5) * float3(0.04, 0.0, 0.04) * min(seen.x, seen.y) * (1.0 - plain);

    return CastIronWorn(raised, relief, hole, lean, p.Seed, cloud, fine);
}

// L'avaloir du caniveau (40 x 94 cm) et le regard du trottoir (60 cm de côté), dessinés eux aussi sur un plat (VilleProps.PlateMesh). En
// volume, leurs barreaux d'un ou deux centimètres tombaient entre les pixels dès quinze mètres : un motif noir et brun, qui sautait d'une
// image à l'autre. Centre en (Extra.y, Seed), grand côté le long de la rue.
VilleMaterial IronPlate(KitPixel p)
{
    bool drain = p.Extra.x == IronDrain;
    float2 side = drain ? float2(0.16, 0.43) : float2(0.27, 0.27);      // dans le cadre
    float2 bars = drain ? float2(0.0782, 0.024) : float2(0.054, 0.018); // pas et largeur des barreaux
    float2 d = p.World.xz - float2(p.Extra.y, p.Seed);
    float4 g = MatGrad(p.World.xz);
    float2 pixel = max(abs(g.xy) + abs(g.zw), 3e-4);
    float cloud = MatConcreteGrad(p.World.xz / 0.7, g, 1.0 / 0.7).a;
    float fine = MatConcreteGrad(p.World.xz / 0.17, g, 1.0 / 0.17).a;

    // La part exacte des barreaux sur la largeur du pixel, puis leur part moyenne dès qu'ils sont plus fins que lui.
    float duty = bars.y / bars.x;
    float width = max(pixel.y / bars.x, 1e-3);
    float at = (d.y + side.y + bars.y * 0.5 + (fine - 0.5) * 0.004) / bars.x;
    float2 ends = at + float2(-0.5, 0.5) * width;
    float2 sum = floor(ends) * duty + min(frac(ends), duty);
    float seen = 1.0 - smoothstep(0.35, 0.8, width);
    float bar = lerp(duty, saturate((sum.y - sum.x) / width), seen);
    float2 within = saturate((side - abs(d)) / pixel + 0.5);
    float inner = within.x * within.y;

    float raised;
    float hole;
    if (drain)
    {
        // Du noir entre les barreaux ; quelques fentes sont bouchées par la terre du caniveau, du côté de la bordure.
        float2 h = Hash33(float3(floor(at), p.Seed, 3.0)).xy;
        float outward = d.x * sign(p.Extra.y);
        float mud = seen * step(0.55, h.x) * smoothstep(-0.03, 0.03, outward - 0.16 + 0.3 * h.y + (fine - 0.5) * 0.12);
        raised = lerp(1.0, bar, inner);
        hole = inner * (1.0 - bar) * (1.0 - mud);
    }
    else
    {
        // Des nervures sur une plaque pleine, une marge lisse à leurs bouts, et le joint noir du cadre.
        raised = lerp(1.0, lerp(0.7, bar, saturate((0.235 - abs(d.x)) / pixel.x + 0.5)), inner);
        float2 edge = abs(abs(d) - side);
        float2 on = step(abs(d.yx), side.yx + 0.003);
        hole = max(WallLine(edge.x, 0.003, pixel.x) * on.x, WallLine(edge.y, 0.003, pixel.y) * on.y);
    }

    float relief = raised * lerp(0.08, drain ? 0.42 : 0.32, smoothstep(0.4, 0.7, cloud * 0.65 + fine * 0.35));
    // Le dessus d'un barreau est rond, et la plaque n'est jamais posée tout à fait droite.
    float3 lean = float3(Hash33(float3(p.Seed, 5.0, 2.0)).x - 0.5, 0.0, 0.0) * 0.04;
    float over = frac(at) / duty;
    lean.z = over < 1.0 ? (over - 0.5) * 0.3 * seen * inner : 0.0;
    return CastIronWorn(raised, relief, hole, lean, p.Seed, cloud, fine);
}
#endif

VilleMaterial PropMaterial(KitPixel input)
{
    KitPixel p = input;
    int material = (int)(input.Material + 0.5);
    bool painted = material == MAT_ROADSIGN && input.Extra.x > 0.5;
    bool sheet = true;
    PropSheet s;
    if (material == MAT_VENDINGPANEL)
    {
        s = VendingPanelSheet(input);
    }
    else if (material == MAT_VENDINGCASE && input.UV.x < 49.5)
    {
        s = VendingCaseSheet(input);
    }
    else if (painted && input.Extra.x != PaintMenu)
    {
        s = PaintedSheet(input);
    }
    else
    {
        s = (PropSheet)0;
        sheet = false;
    }

    [branch]
    if (sheet)
    {
        VilleMaterial m = MatMetal(input.World, input.Normal, input.Seed, METAL_PAINTED, s.Age, s.Coat, s.Edge, s.Foot);
        m.Albedo = max(m.Albedo, s.Coat * s.Kept);
        m.Roughness = min(m.Roughness, s.Smooth);
        m.Wet = max(m.Wet, s.Wet * Weather.y);
        return m;
    }

    if (material == MAT_VENDING)
    {
        p.Color.rgb = input.Color.rgb * VendingLitColor(input, input.Trim.rgb);
        return VendingGlass(p);
    }
    else if (material == MAT_VENDINGSAMPLE)
    {
        p.Color.rgb = input.Color.rgb * 0.55 * VendingSampleColor(input);
        return VendingGlass(p);
    }
    else if (material == MAT_VENDINGCASE)
    {
        return VendingFitting(input);
    }
    else if (material == MAT_FOLIAGE)
    {
        return FoliageMaterial(input);
    }
    else if (material == MAT_SIGNAL && input.Extra.x > 0.5)
    {
        p.Color.rgb = input.Color.rgb * LanternPaper(input);
    }
    else if (painted)
    {
        // L'ardoise et sa craie boivent l'eau et restent mates : l'éclat d'un lampadaire effacerait le texte.
        VilleMaterial menu = KitFlat(p, MenuBoard(input), 0.85, 0.0, 1.0);
        menu.Roughness = lerp(menu.Roughness, 0.8, 0.6);
        return menu;
    }
#ifndef MAUS_RAYS
    else if (material == MAT_TRIM && input.Extra.x >= IronManhole)
    {
        [branch]
        if (input.Extra.x == IronManhole)
        {
            return ManholeCover(input);
        }

        return IronPlate(input);
    }
#endif

    VilleMaterial m = KitMaterial(p);

    // Extra.y entre 0 et 1 : la part d'autocollants que porte la pièce ; Extra.x, son rayon si elle est ronde (m).
    [branch]
    if (input.Extra.y > 0.0 && input.Extra.y < 1.0 && material != MAT_VOID && material != MAT_EMISSIVE && WallLite < 0.5)
    {
        float around = input.Extra.x > 0.0 ? input.UV.x * TAU * input.Extra.x : input.UV.x;
        MatStickers(m, float2(around, input.World.y - 0.14), input.Seed, input.Extra.y);
    }

    return m;
}

GBufferOut OpaquePS(KitPixel input)
{
    VilleMaterial m = PropMaterial(input);
    return PackMaterial(m, input.World);
}

float4 MirrorPS(KitPixel input) : SV_Target
{
    WallLite = 1.0;
    VilleMaterial m = PropMaterial(input);

    // La vasque d'un lampadaire (seule pièce en matière Emissive du mobilier) ne rayonne pas dans l'image du sol : son reflet est fait
    // source par source en passe 6 (ville_reflections_lamps.hlsl), sinon elle se refléterait deux fois et clignoterait au loin.
    if ((int)(input.Material + 0.5) == MAT_EMISSIVE)
    {
        m.Emissive = 0.0;
    }

    return float4(KitMirrorColor(m, input.World), 1.0);
}
