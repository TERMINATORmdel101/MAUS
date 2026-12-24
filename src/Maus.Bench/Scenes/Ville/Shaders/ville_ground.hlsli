// Benchmark MAUS, ville : le sol (bitume, trottoir, bordures, fonte) et son relief. Inclus par ville_materials.hlsli.
#ifndef MAUS_VILLE_GROUND_HLSLI
#define MAUS_VILLE_GROUND_HLSLI

// Nid-de-poule : x = profondeur (m), y = hauteur d'eau au fond (m). Un sur six cases de 6 m environ, sur la chaussée seulement ; bord cassé,
// ovale tiré, paroi raide. Le disque d'influence, plus la portée du décalage, reste dans sa case.
float2 MatPothole(float2 p)
{
    float2 cell = floor(p / 6.0);
    float3 h = Hash33(float3(cell, 77.0));
    float3 h2 = Hash33(float3(cell, 78.0));
    float2 center = (cell + 0.2 + 0.6 * h.xy) * 6.0;
    float present = step(0.83, h2.x) * step(abs(center.x), 3.6) * step(MatStreetStartZ + 2.0, center.y);
    float2 d = (p - center) * float2(1.0, lerp(0.65, 1.5, h2.z));
    float r = length(d);
    float angle = atan2(d.y, d.x);
    float radius = lerp(0.16, 0.48, h.z) * (1.0 + 0.16 * sin(angle * 3.0 + h2.y * TAU) + 0.08 * sin(angle * 7.0 + h.x * TAU) + 0.04 * sin(angle * 13.0 + h.y * 9.0));
    float wall = smoothstep(radius, radius - 0.03, r) * present;
    float deep = lerp(0.02, 0.045, frac(h2.y * 7.3));
    // Le fond garde de l'eau sous la pluie, plus ou moins selon le trou : la surface de l'eau reste sous le bord.
    float water = deep * lerp(0.35, 0.85, frac(h.z * 5.1)) * Weather.y;
    return float2(wall * deep, water * present);
}

// Vrai si un nid-de-poule peut se montrer dans la portée du décalage autour de p (reach, en mètres).
float MatPotholeNear(float2 p, float reach)
{
    float2 cell = floor(p / 6.0);
    float3 h = Hash33(float3(cell, 77.0));
    float3 h2 = Hash33(float3(cell, 78.0));
    float2 center = (cell + 0.2 + 0.6 * h.xy) * 6.0;
    float present = step(0.83, h2.x) * step(abs(center.x), 3.6) * step(MatStreetStartZ + 2.0, center.y);
    return present * step(length(p - center), 0.9 + reach);
}

// Bitume : granulats qui dépassent du liant, fissures ouvertes, nids-de-poule avec leur eau. k.x = part du second grain, k.y = un nid
// est à portée, k.z = part des longues fissures, k.w = part du faïençage.
float MatAsphaltDepth(float2 p, float pixel, float4 k)
{
    float2 uv = p / MatAsphaltTile;
    float lod = MatLodFor(pixel, MatAsphaltTile / 2048.0);
    float hA = MatAsphaltMap.SampleLevel(AnisoWrap, uv, lod).b;
    float hB = MatAsphaltMap.SampleLevel(AnisoWrap, float2(uv.y, -uv.x) * 0.83 + 0.29, lod).b;
    float depth = (0.88 - lerp(hA, hB, k.x)) * 0.008;
    if (k.z + k.w > 0.0)
    {
        float4 c = MatCrackMap.SampleLevel(AnisoWrap, p / MatCrackTile, MatLodFor(pixel, MatCrackTile / 2048.0));
        float open = (1.0 - c.g) * MatCrackRange;
        float fine = (1.0 - c.r) * MatCrackRange;
        depth += k.z * saturate(1.0 - open / max(0.003 + 0.005 * c.b, pixel * 0.5)) * step(0.001, c.g) * 0.009;
        depth += k.w * saturate(1.0 - fine / max(0.0015 + 0.003 * c.a, pixel * 0.5)) * 0.004;
    }

    if (k.y > 0.0)
    {
        float2 hole = MatPothole(p);
        float ground = max(depth, hole.x + depth * 1.6);
        depth = hole.y > 0.0 ? min(ground, max(hole.x - hole.y, depth)) : ground;
    }

    return depth;
}

// Gravillons du béton mis à nu par les pas : x = hauteur des cailloux (0-1), y = part où la peau de ciment est partie. Plus au milieu
// d'une dalle et par plaques ; r = tirage de la dalle.
float2 MatSlabStones(float2 p, float2 f, float3 r, float pixel)
{
    float stones = MatAsphaltMap.SampleLevel(AnisoWrap, (p + r.yx * 5.0) / 0.7, MatLodFor(pixel, 0.7 / 2048.0)).b;
    float patches = MatConcreteMap.SampleLevel(AnisoWrap, p / 2.3 + r.zx, MatLodFor(pixel, 2.3 / 1024.0)).a;
    float middle = 1.0 - smoothstep(0.25, 0.5, max(abs(f.x - 0.5), abs(f.y - 0.5)));
    return float2(stones, saturate(smoothstep(0.35, 0.75, patches) * 0.8 + middle * 0.35) * lerp(0.4, 1.0, r.z));
}

// Arêtes écornées d'une dalle : des éclats le long du joint, d'après un bruit fin, plus nombreux sur une dalle sur trois (0-1).
float MatSlabChip(float2 p, float edge, float3 r, float pixel)
{
    float noise = MatConcreteMap.SampleLevel(AnisoWrap, p / 0.41 + r.xy, MatLodFor(pixel, 0.41 / 1024.0)).b;
    float reach = lerp(0.012, 0.035, step(0.66, r.y)) * smoothstep(0.35, 0.7, noise);
    return saturate(1.0 - edge / max(reach, 1e-4)) * smoothstep(0.42, 0.62, noise);
}

// Dalles du trottoir : chacune penchée, plus haute ou plus basse que sa voisine, joint creusé à bord chanfreiné, arêtes écornées,
// pores du béton et gravillons mis à nu.
float MatSlabDepth(float2 p, float pixel, float4 k)
{
    float2 slabs = p / MatSlabSize;
    float2 id = floor(slabs);
    float2 f = frac(slabs);
    float3 r = Hash33(float3(id, 5.0));
    float2 toEdge = min(f, 1.0 - f) * MatSlabSize;
    float edge = min(toEdge.x, toEdge.y);
    float joint = 1.0 - smoothstep(0.003, 0.01 + pixel, edge);
    float lean = dot(f - 0.5, r.xy - 0.5) * 0.012 + r.z * r.z * 0.006;
    float h = MatConcreteMap.SampleLevel(AnisoWrap, (p + r.xy * 3.0) / MatConcreteTile, MatLodFor(pixel, MatConcreteTile / 1024.0)).b;
    float2 stones = MatSlabStones(p, f, r, pixel);
    float chip = MatSlabChip(p, edge, r, pixel);
    return 0.003 + lean + (1.0 - h) * 0.004 + (0.75 - stones.x) * 0.0022 * stones.y + chip * 0.006 + joint * joint * 0.008;
}

// Bordure : pierre piquée, joints entre les blocs de 90 cm, arête du haut écornée (k.x = hauteur de cette arête, négative sans arête).
float MatCurbDepth(float2 p, float pixel, float4 k)
{
    float h = MatConcreteMap.SampleLevel(AnisoWrap, p / 1.1, MatLodFor(pixel, 1.1 / 1024.0)).b;
    float distance = abs(frac(p.x / 0.9) - 0.5) * 0.9;
    float joint = smoothstep(0.441 - pixel, 0.447, distance);
    float depth = (1.0 - h) * 0.004 + joint * 0.007;
    if (k.x > 0.0)
    {
        float below = k.x - p.y;
        float noise = MatConcreteMap.SampleLevel(AnisoWrap, float2(p.x / 0.31, 0.37), MatLodFor(pixel, 0.31 / 1024.0)).a;
        float wear = lerp(0.008, 0.03, smoothstep(0.3, 0.8, noise));
        depth += saturate(1.0 - below / wear) * 0.01 * (0.5 + noise);
    }

    return depth;
}

// Le relief du sol, d'après son genre (RELIEF_KIND_, à partir de 10).
float MatGroundRelief(int kind, float2 p, float pixel, float4 k)
{
    if (kind == RELIEF_KIND_ASPHALT)
    {
        return MatAsphaltDepth(p, pixel, k);
    }
    else if (kind == RELIEF_KIND_SLAB)
    {
        return MatSlabDepth(p, pixel, k);
    }

    return MatCurbDepth(p, pixel, k);
}

// ---------------------------------------------------------------------------------------------------------------
// Le sol.
// ---------------------------------------------------------------------------------------------------------------

// Taille d'un pixel au sol, en mètres : allongée quand le regard rase.
float MatGroundFootprint(float3 world)
{
    float4 grad = MatGrad(world.xz);
    return sqrt(max(dot(grad.xy, grad.xy), dot(grad.zw, grad.zw)));
}

// Surface d'une flaque sous la pluie. Dans la fenêtre du processeur et là où il fait vivre les ondes (RippleLive), les anneaux sont
// ceux de ses impacts ; ailleurs dans une flaque vue (plus loin, ou eau plus mince que son seuil), des anneaux procéduraux. Ce que le
// pixel ne peut plus montrer devient de la rugosité, qui monte aussi avec la distance : au loin, une flaque n'est jamais un miroir
// parfait. depth : hauteur d'eau (m) ; grad : dérivées de p à l'écran (ddx, ddy), prises hors de toute branche.
float3 MatWaterNormal(float2 p, float3 world, float time, float depth, float4 grad, out float roughness)
{
    float distance = length(CameraPos - world);

    // Taille du pixel au sol, entre son petit côté et le grand, que le regard rasant allonge. Mesurée au petit côté seul, elle laissait des
    // anneaux bien plus fins qu'un pixel en hauteur : les flaques lointaines se couvraient de vaguelettes en bandes, comme un canal. Les
    // ondes du processeur s'effacent de 8 à 17 m en 1440p (plus près en 1080p, plus loin en 4K) : le bord de leur fenêtre, vers 17 m, ne fait
    // plus de trait en travers de l'eau.
    float footprint = sqrt(length(grad.xy) * length(grad.zw));
    float readable = saturate(1.5 - footprint / 0.015);
    float live = RippleWindowWeight(p) * RippleLive(depth);
    float3 rings = RainRingSlope(p, time, footprint);
    float2 slope = RippleSlopeAniso(p, grad.xy, grad.zw) * readable + rings.xy * (1.0 - live) * Weather.x;
    // Ce que le pixel ne montre plus étale le reflet autant que les rides visibles le hachent : sans cela, l'eau redevenait un miroir calme
    // d'un seul coup, à la distance où les rides s'effacent.
    float hidden = lerp(1.0 - readable, rings.z, 1.0 - live);
    float agitation = hidden + saturate(length(slope) * 2.0) * 0.3;
    roughness = 0.035 + Weather.x * (0.01 + 0.045 * saturate(agitation) + 0.05 * hidden) + saturate((distance - 8.0) / 60.0) * 0.04;
    return normalize(float3(-slope.x, 1.0, -slope.y));
}

// Eau qui court dans un caniveau : rides étirées dans le sens du courant, emportées à sa vitesse, en deux tailles ; deux lectures à
// une demi-période d'écart, mêlées en triangle, pour que le motif ne s'étire jamais. downstream : sens du courant le long de z (+1
// ou -1) ; speed : m/s. Rend la pente de l'eau (x, z).
float2 MatFlowSlope(float2 p, float time, float speed, float downstream)
{
    const float period = 1.3;
    float cycle = frac(time / period);
    float2 flowA = float2(0.0, downstream * speed * period * cycle);
    float2 flowB = float2(0.0, downstream * speed * period * frac(cycle + 0.5));
    // Le grain lu (180 cailloux par carreau) donne des rides de 4 cm sur 30 et de 1,5 cm sur 10.
    float2 coarse = float2(1.0 / 7.0, 1.0 / 54.0);
    float2 fine = float2(1.0 / 2.7, 1.0 / 18.0);
    float2 a = MatAsphaltAt((p - flowA) * coarse, coarse.x).rg + MatAsphaltAt((p - flowA * 1.35) * fine + 0.41, fine.x).rg * 0.6;
    float2 b = MatAsphaltAt((p - flowB) * coarse + 0.53, coarse.x).rg + MatAsphaltAt((p - flowB * 1.35) * fine + 0.17, fine.x).rg * 0.6;
    float2 slope = (lerp(a, b, abs(cycle - 0.5) * 2.0) - 0.8) * 1.25;
    // Le courant couche les rides : plus de pente en travers que dans le sens du flot.
    return slope * float2(1.0, 0.55);
}

// Normale d'une lecture du grain tournée d'un quart de tour (u' = v, v' = -u) : ramenée dans le repère du sol.
float2 MatTurnedSlope(float2 packed)
{
    float2 xy = packed * 2.0 - 1.0;
    return float2(-xy.y, xy.x);
}

// Ce qui reste d'eau près d'une bouche chaude (warmth, 1 contre elle, 0 loin d'elle). Le sol sèche dans l'ordre d'un vrai : l'eau libre part
// d'abord (standing), puis le film, qui fait le reflet (wet), et en dernier l'humidité des pores, qui le rend sombre et lisse (soaked). Le
// reflet s'éteint par proportions égales : baissé en ligne droite, celui des phares, bien plus clair que l'écran, restait blanc jusqu'au
// bout et s'arrêtait net. De loin, le regard rase le sol et même un bitume sec renvoie les phares : le reflet y baisse moins, sinon la zone
// sèche fait un trou noir dans la traînée.
void MatDry(float3 world, float warmth, out float wet, out float soaked, out float standing)
{
    float dry = warmth * lerp(1.0, 0.4, smoothstep(9.0, 26.0, length(world - CameraPos)));
    wet = Weather.y * exp(-3.4 * dry);
    soaked = Weather.y * (1.0 - 0.9 * smoothstep(0.2, 0.9, dry));
    standing = 1.0 - smoothstep(0.1, 0.5, dry);
}

// Asphalte mouillé. paint : marquage au sol (rgb = albédo, a = couverture), posé sur l'asphalte et moins poreux que lui.
// Rien n'est uniforme : grain à deux lectures, nuages de 23 m, plaques de 4 m, taches de 1 m, bandes polies par les pneus, rapiéçages neufs
// ou vieux, taches d'huile, joints de goudron, fissures. Le film d'eau suit ces variations : le sol porte des reflets flous et inégaux,
// pas un miroir ; les flaques seules restent presque nettes, avec un passage progressif par une bordure saturée d'eau. channel : x = sens
// du courant dans le caniveau, le long de z (+1 ou -1), vers la grille la plus proche ; y = 1 là où il y a un caniveau (pas dans les
// carrefours). warmth : 1 contre une bouche qui fume, dont la chaleur sèche le sol, 0 loin d'elle.
VilleMaterial MatAsphaltPainted(float3 world, float time, float4 paint, float2 channel, float warmth)
{
    float wet;
    float soaked;
    float standing;
    MatDry(world, warmth, wet, soaked, standing);
    float2 p = world.xz;
    float4 grad = MatGrad(p);
    float4 plan = MatStreetAt(p);
    float medium = MatConcreteAt(p / 4.3 + 0.57, 1.0 / 4.3).a;
    float zone = MatConcreteAt(p / 37.0 + 0.3, 1.0 / 37.0).a;
    float sealedZone = MatConcreteAt(p / 41.0, 1.0 / 41.0).a;
    float patched = step(0.05, plan.b);
    float sealed = smoothstep(0.62, 0.68, sealedZone);
    MatFrame f = MatMakeFrame(world, float3(0.0, 1.0, 0.0));

    // Deux grains mêlés par un bruit de 4 m : la répétition de 2 m disparaît.
    float mixB = smoothstep(0.35, 0.65, medium);

    // Le relief : granulats, fissures ouvertes, nids-de-poule. Rien sous une flaque, dont la surface est celle de l'eau. Un nid à portée
    // demande une marche plus profonde.
    float drowned = PuddleAmount(WaterDepth(p) * standing);
    float pothole = MatPotholeNear(p, 0.5);
    float4 k = float4(mixB, pothole, (1.0 - patched) * (1.0 - sealed), smoothstep(0.66, 0.8, zone) * (1.0 - patched));
    MatRelief relief = MatParallax(RELIEF_KIND_ASPHALT, f, world, pothole > 0.0 ? 0.075 : 0.012, k, 1.0 - drowned);
    MatApplyRelief(f, world, relief);
    p = world.xz;
    float2 hole = pothole > 0.0 ? MatPothole(p) : 0.0;
    float inHole = saturate(hole.x / 0.012);
    float holeWater = hole.y > 0.0 ? smoothstep(hole.x - hole.y - 0.0015, hole.x - hole.y - 0.0003, relief.Depth) * inHole * relief.Detail * standing : 0.0;

    float2 uv = p / MatAsphaltTile;
    float4 grainA = MatAsphaltAt(uv, 1.0 / MatAsphaltTile);
    float4 grainB = MatAsphaltAt(float2(uv.y, -uv.x) * 0.83 + 0.29, 0.83 / MatAsphaltTile);
    float large = MatConcreteAt(p / 23.0, 1.0 / 23.0).a;
    float small = MatConcreteAt(p / 0.93 + 0.13, 1.0 / 0.93).a;
    float spots = MatConcreteAt(p * float2(0.59, 0.31) + 0.71, 0.59).a;
    float4 cracks = MatCrackAt(p / MatCrackTile, 1.0 / MatCrackTile);
    float lod = MatFootprint(grad, 2048.0 / MatAsphaltTile);
    float footprint = sqrt(min(dot(grad.xy, grad.xy), dot(grad.zw, grad.zw)));
    float near = saturate(1.0 - lod / 7.0);
    float4 grain = lerp(grainA, grainB, mixB);
    float2 slopeXY = lerp(grainA.rg * 2.0 - 1.0, MatTurnedSlope(grainB.rg), mixB);

    // Couleur : un liant noir quand il est neuf, gris en vieillissant ; des cailloux de granit, quelques-uns plus chauds.
    float age = lerp(0.85, plan.b, patched);
    float3 binder = lerp(float3(0.022, 0.022, 0.024), float3(0.062, 0.061, 0.059), age);
    float3 stone = lerp(float3(0.125, 0.123, 0.118), float3(0.2, 0.188, 0.168), small) * lerp(0.55, 1.0, age);
    float3 albedo = lerp(binder, stone, grain.a * lerp(0.55, 1.0, age));
    albedo *= lerp(0.72, 1.2, large) * lerp(0.84, 1.14, medium) * lerp(0.9, 1.08, small) * lerp(0.7, 1.25, plan.a);

    // Bandes polies par les pneus (ornières de StreetHollow, à 1,35 et 3,15 m de l'axe), huile entre elles, au milieu des voies.
    float ax = abs(p.x);
    float tracks = exp(-(ax - 1.35) * (ax - 1.35) / 0.1) + exp(-(ax - 3.15) * (ax - 3.15) / 0.1);
    float lane = saturate(1.0 - abs(ax - 2.25) / 0.55);
    float oil = smoothstep(0.6, 0.78, spots) * lane * (1.0 - patched);
    float polished = saturate(max(tracks * lerp(0.5, 1.0, large), 1.0 - plan.a * 1.6));
    albedo *= lerp(1.0, 0.55, oil) * lerp(1.0, 1.08, tracks * (1.0 - oil));

    // Bord de la chaussée : sable et gravillons que l'eau pousse vers le caniveau.
    float verge = smoothstep(3.7, 4.35, ax);
    albedo = lerp(albedo, albedo * float3(1.25, 1.2, 1.12) + 0.012, verge * smoothstep(0.4, 0.7, small) * 0.6);

    // Marquage usé : les cailloux qui dépassent l'ont perdu les premiers.
    paint.a *= lerp(1.0, 1.0 - smoothstep(0.42, 0.72, grain.b), 0.7 * near) * lerp(0.75, 1.0, small);

    VilleMaterial m;
    m.Albedo = lerp(albedo, paint.rgb * (0.72 + 0.28 * grain.b) * lerp(0.8, 1.05, medium), paint.a);
    m.Roughness = saturate(lerp(0.9, 0.74, grain.a) - 0.18 * polished + (large - 0.5) * 0.16);
    float2 xy = slopeXY * lerp(1.0, 0.6, soaked);
    float3 textured = normalize(f.Along * xy.x + f.Up * xy.y + f.N * sqrt(saturate(1.0 - dot(xy, xy))));
    // Le relief : l'eau de pluie remplit le liant entre les granulats (normale de l'eau, plate), les granulats percent et accrochent la
    // lumière rasante ; le sable fin de près.
    float filled = smoothstep(0.0035, 0.0055, relief.Depth) * wet * (1.0 - inHole);
    m.Normal = MatReliefNormal(f, relief, textured);
    m.Normal = normalize(lerp(m.Normal, f.N, filled * 0.75 * relief.Detail));
    m.Normal = MatLayerNormal(m.Normal, f, MatAsphaltAt(uv * 4.7 + 0.61, 4.7 / MatAsphaltTile).rg, 0.25 * MatFineSeen(relief.Pixel, 0.0011) * (1.0 - filled));
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.008, 0.9);
    // Le nid-de-poule : paroi cassée plus claire (granulats à vif), fond de gravillons sombres et trempés.
    m.Albedo *= lerp(1.0, lerp(1.25, 0.6, saturate((relief.Depth - 0.01) / 0.02)), inHole * relief.Detail);

    // Niveau d'eau, celui du processeur : les plus hauts cailloux dépassent, ce qui donne un bord de flaque découpé, pas une courbe lisse.
    // Dans le caniveau, la grille de 12,5 cm moyenne l'eau sur sa case ; elle se rassemble en fait contre la bordure, sur 10 à 28 cm
    // selon l'endroit, et y court.
    float curb = MatRoadHalf - ax;
    float streamWidth = lerp(0.1, 0.28, MatConcreteMap.SampleLevel(AnisoWrap, float2(0.37, p.y / 6.0), 2.0).a);
    float stream = smoothstep(streamWidth, streamWidth * 0.55, curb) * step(0.0, curb) * channel.y * wet;
    float depth = max(WaterDepth(p), stream * PuddleFull * 1.5) * standing - (grain.b - 0.45) * 0.0005 * near;
    depth = max(depth, holeWater * PuddleFull * 2.0);
    float flood = PuddleAmount(depth);
    float shore = ShoreAmount(depth);

    // Film d'eau partout, inégal : plus lisse sur les bandes polies, l'huile, le liant neuf ; plus rugueux sur les cailloux à vif, dont le
    // reflet s'étire en longues traînées : le contraste avec le miroir des flaques. Près des flaques, une bordure saturée d'eau, plus
    // lisse : le passage du bitume humide à la flaque.
    float filmRoughness = 0.33 + (large - 0.5) * 0.16 + (medium - 0.5) * 0.12 + (small - 0.5) * 0.07;
    filmRoughness += -0.1 * polished - 0.08 * oil - 0.06 * patched * (1.0 - plan.b) + 0.05 * verge;
    filmRoughness += smoothstep(0.45, 0.8, grain.b) * 0.16 * near;
    filmRoughness = lerp(clamp(filmRoughness, 0.2, 0.5), 0.13, shore);
    MatDampen(m, soaked * (0.88 + 0.12 * shore), lerp(0.75, 0.25, paint.a), lerp(filmRoughness, min(filmRoughness, 0.22), paint.a));

    // Là où il sèche, le bitume garde un reflet large et terne : sans lui, la traînée des phares s'arrête sur un trou noir.
    m.Roughness = min(m.Roughness, lerp(0.62, 0.5, saturate(warmth * 5.0)));

    // Force du reflet : la même eau, moins franche sur les cailloux qui la percent ; plus franche près des flaques et sur l'huile.
    float pierce = smoothstep(0.45, 0.8, grain.b) * near;
    m.Wet = wet * saturate(lerp(0.5, 0.68, polished) + (medium - 0.5) * 0.2 + 0.15 * oil + 0.3 * shore * shore - 0.22 * pierce);

    // Au loin, les cailloux invisibles élargissent le reflet vers l'observateur : ce sont les longues traînées d'une rue mouillée. Peu :
    // MatStableRoughness élargit déjà, et au-delà de 0,6 le reflet s'éteint (StreakKeep), là où le Fresnel le rend le plus fort.
    m.Roughness += saturate((lod - 1.0) / 7.0) * 0.03;

    // Joints de goudron : la couture longitudinale de la chaussée, des joints transversaux de loin en loin, les bords des rapiéçages et des
    // fissures rebouchées. Du bitume pur, noir et brillant, un peu en relief.
    float bend = sin(p.y * 0.043) * 0.09 + sin(p.y * 0.31) * 0.012;
    float seamCenter = MatLine(abs(p.x + 0.42 + bend), lerp(0.012, 0.022, small)) * step(0.3, zone);
    float jointZ = abs(frac(p.y / 47.0 + 0.37) - 0.5) * 47.0;
    float seamCross = MatLine(jointZ + sin(p.x * 1.7) * 0.01, 0.014) * step(ax, 4.4) * step(0.45, Hash31(float3(floor(p.y / 47.0 + 0.37), 7.0, 3.0)));
    float seamPatch = MatLine((1.0 - plan.g) * MatCrackRange, 0.016) * step(0.001, plan.g);
    float sealedCrack = MatLine((1.0 - cracks.g) * MatCrackRange, 0.011 + 0.008 * cracks.b) * step(0.001, cracks.g) * sealed * (1.0 - patched);
    float tar = saturate(max(max(seamCenter, seamCross), max(seamPatch, sealedCrack)) * (1.0 - paint.a));
    m.Albedo = lerp(m.Albedo, float3(0.014, 0.014, 0.015), tar);
    m.Roughness = lerp(m.Roughness, 0.2, tar);
    m.Wet = max(m.Wet, tar * 0.55 * wet);

    // Fissures ouvertes : de l'eau noire au fond ; un faïençage par plaques, de longues fissures ailleurs.
    float fine = MatLine((1.0 - cracks.r) * MatCrackRange, 0.0012 + 0.0032 * cracks.a) * smoothstep(0.66, 0.8, zone) * (1.0 - patched);
    float longer = MatLine((1.0 - cracks.g) * MatCrackRange, 0.002 + 0.005 * cracks.b) * step(0.001, cracks.g) * (1.0 - patched) * (1.0 - sealed);
    float crack = max(fine, longer);
    m.Albedo = lerp(m.Albedo, float3(0.009, 0.009, 0.01), crack * (1.0 - paint.a * 0.5));
    m.Roughness = lerp(m.Roughness, 0.14, crack);
    m.Normal = normalize(lerp(m.Normal, float3(0.0, 1.0, 0.0), crack * 0.8 * (1.0 - relief.Detail)));
    m.Wet = max(m.Wet, crack * 0.7 * wet);

    // Flaque, avec les anneaux de pluie. Dans le caniveau, que VilleCpuGround creuse vers chaque grille, l'eau court vers la
    // grille la plus proche à la vitesse que donne le processeur : rides couchées par le courant, emportées, et les anneaux moins nets.
    float3 water = float3(0.0, 1.0, 0.0);
    float waterRoughness = 0.06;
    float gutter = max(stream, (1.0 - smoothstep(MatGutterWidth, MatGutterWidth + 0.45, curb)) * channel.y);
    if (flood > 0.0)
    {
        water = MatWaterNormal(p, world, time, depth, grad, waterRoughness);
        if (gutter > 0.0)
        {
            float speed = max(WaterSpeed(p), 0.12);
            // Une lame de quelques millimètres amortit les ondes de la pluie : le courant y dessine surtout de longues rides douces.
            float2 flow = MatFlowSlope(p, time, speed, channel.x) * lerp(0.04, 0.11, saturate(speed / 0.5));
            float seen = saturate(1.5 - sqrt(length(grad.xy) * length(grad.zw)) / 0.05);
            water = normalize(lerp(water, float3(0.0, 1.0, 0.0), gutter * 0.9) + float3(-flow.x, 0.0, -flow.y) * gutter * seen);
            waterRoughness = lerp(waterRoughness, max(waterRoughness, 0.09 + 0.06 * (1.0 - seen)), gutter);
        }
    }

    MatFlood(m, flood, water);
    m.Roughness = lerp(m.Roughness, waterRoughness, flood);
    return m;
}

VilleMaterial MatAsphalt(float3 world, float time)
{
    return MatAsphaltPainted(world, time, float4(0.0, 0.0, 0.0, 0.0), float2(-1.0, 0.0), 0.0);
}

// Trottoir : dalles de béton de 1,2 m, chacune un peu penchée et d'une teinte à elle ; une sur six, affaissée, garde de l'eau à son coin
// bas. Quelques dalles fendues, des taches sombres, du sable dans les joints. warmth : voir MatDry.
VilleMaterial MatSidewalk(float3 world, float time, float warmth)
{
    float wet;
    float soaked;
    float standing;
    MatDry(world, warmth, wet, soaked, standing);
    float2 p = world.xz;
    float4 grad = MatGrad(p);
    MatFrame frame = MatMakeFrame(world, float3(0.0, 1.0, 0.0));
    MatRelief relief = MatParallax(RELIEF_KIND_SLAB, frame, world, 0.028, 0.0, 1.0 - PuddleAmount(WaterDepth(p) * standing));
    MatApplyRelief(frame, world, relief);
    p = world.xz;
    float2 slabs = p / MatSlabSize;
    float2 id = floor(slabs);
    float2 f = frac(slabs);
    float3 r = Hash33(float3(id, 5.0));
    float2 uv = (p + r.xy * 3.0) / MatConcreteTile;
    float4 tile = MatConcreteAt(uv, 1.0 / MatConcreteTile);
    float4 plan = MatStreetAt(p);
    float large = MatConcreteAt(p / 19.0 + 0.4, 1.0 / 19.0).a;
    float blotch = MatConcreteAt(p * float2(0.83, 0.61) + 0.17, 0.83).a;
    float4 cracks = MatCrackAt(p / 7.0 + r.xy, 1.0 / 7.0);

    float2 toEdge = min(f, 1.0 - f) * MatSlabSize;
    float distance = min(toEdge.x, toEdge.y);
    float blur = max(MatWidth(distance, 1.0), 0.001);
    float joint = (1.0 - smoothstep(0.004 - blur, 0.007 + blur, distance)) * min(1.0, 0.007 / blur);

    VilleMaterial m;
    float tone = lerp(0.2, 0.32, r.z) * lerp(0.78, 1.12, tile.a) * lerp(0.85, 1.1, large);
    m.Albedo = float3(1.0, 0.98, 0.94) * tone * lerp(0.75, 1.08, plan.a);

    // Taches sombres et grises (pas uniformes), dalles fendues.
    float stain = smoothstep(0.58, 0.78, blotch) * lerp(0.4, 1.0, r.x);
    m.Albedo *= lerp(1.0, 0.62, stain);

    // Gravillons mis à nu, plus clairs ou plus sombres que le ciment ; éclats des arêtes, béton frais plus clair et plus rêche.
    float2 stones = MatSlabStones(p, f, r, relief.Pixel);
    float chip = MatSlabChip(p, distance, r, relief.Pixel);
    float seen = MatFineSeen(relief.Pixel, 0.0015);
    m.Albedo *= lerp(1.0, lerp(0.72, 1.3, smoothstep(0.45, 0.85, stones.x)), stones.y * seen);
    m.Albedo *= lerp(1.0, 1.25, chip * relief.Detail);
    float split = MatLine((1.0 - cracks.g) * MatCrackRange, 0.0018) * step(0.001, cracks.g) * step(0.7, r.y);
    m.Albedo = lerp(m.Albedo, float3(0.02, 0.02, 0.019), max(joint, split));
    m.Roughness = lerp(0.86, 0.96, max(joint, chip));
    m.Normal = MatReliefNormal(frame, relief, normalize(MatDetailNormal(frame, tile.rg, 0.6) + float3(r.x - 0.5, 0.0, r.y - 0.5) * 0.012));
    m.Normal = MatLayerNormal(m.Normal, frame, MatConcreteAt(p / 0.55 + r.yx, 1.0 / 0.55).rg, 0.3 * MatFineSeen(relief.Pixel, 0.0012));
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.012, 0.8);

    // Le trottoir penche vers la bordure et s'égoutte : ses dalles sont mouillées, pas noyées. Il ne garde que des flaques minces, le long
    // des joints où l'eau du processeur bute et au coin bas d'une dalle affaissée sur six.
    float slope = dot(f - 0.5, normalize(r.xy - 0.5)) + 0.5;
    float sunken = smoothstep(0.82, 0.9, Hash31(float3(id, 17.0)));
    float depth = (WaterDepth(p) + (slope - 0.55) * 0.0024 * sunken) * standing - (tile.b - 0.5) * 0.0006 - 0.0001;
    float flood = PuddleAmount(depth);
    float shore = smoothstep(0.0, 0.0006, depth);
    float filmRoughness = lerp(0.29 + (large - 0.5) * 0.12 + stain * -0.06, 0.15, shore);
    MatDampen(m, saturate(0.92 + 0.08 * shore) * soaked, 0.9, filmRoughness);
    m.Wet = wet * saturate(0.5 + (large - 0.5) * 0.2 + 0.4 * shore + 0.1 * stain);
    m.Wet = max(m.Wet, max(joint, split) * 0.6 * wet);

    float3 water = float3(0.0, 1.0, 0.0);
    float waterRoughness = 0.06;
    if (flood > 0.0)
    {
        water = MatWaterNormal(p, world, time, depth, grad, waterRoughness);
    }

    MatFlood(m, flood, water);
    m.Roughness = lerp(m.Roughness, waterRoughness, flood);
    return m;
}

// Fonte d'une plaque ou d'une grille : métal usé et poli là où passent les pneus, rouille noire et terre dans les creux.
// relief : 1 sur ce qui dépasse, 0 au fond ; hole : 1 sur une ouverture (noir, de l'eau qui tombe dans le vide).
void MatCastIron(inout VilleMaterial m, float cover, float relief, float hole, float3 slope, float seed)
{
    if (cover <= 0.0)
    {
        return;
    }

    float worn = saturate(relief);
    float3 iron = lerp(float3(0.05, 0.045, 0.04), float3(0.3, 0.3, 0.31), worn);
    float metal = worn * 0.85;
    float rough = lerp(0.62, 0.3, worn);
    float wet = lerp(0.75, 0.45, worn) * Weather.y;

    // Les ouvertures : un trou noir, sans reflet propre.
    iron = lerp(iron, float3(0.004, 0.004, 0.004), hole);
    metal *= 1.0 - hole;
    rough = lerp(rough, 0.9, hole);
    wet *= 1.0 - hole;

    float3 n = normalize(float3(0.0, 1.0, 0.0) + slope * (1.0 - hole));
    m.Albedo = lerp(m.Albedo, iron * lerp(0.85, 1.1, seed), cover);
    m.Metallic = lerp(m.Metallic, metal, cover);
    m.Roughness = lerp(m.Roughness, rough * lerp(1.0, 0.8, Weather.y), cover);
    m.Normal = normalize(lerp(m.Normal, n, cover));
    m.Wet = lerp(m.Wet, wet, cover);
}

// Bordure de trottoir : pierre taillée, usée, le pied dans l'eau.
VilleMaterial MatCurb(float3 world, float3 n, float time)
{
    MatFrame f = MatMakeFrame(world, n);
    // L'arête du haut d'une bordure de la rue (face verticale sous le trottoir) est écornée ; une pierre du mobilier n'en a pas ici.
    float edge = abs(n.y) < 0.5 && abs(world.x) < StreetShape.x + 0.3 && world.y < StreetShape.y + 0.01 ? StreetShape.y : -1.0;
    MatRelief relief = MatParallax(RELIEF_KIND_CURB, f, world, 0.016, float4(edge, 0.0, 0.0, 0.0), 1.0);
    MatApplyRelief(f, world, relief);
    float4 tile = MatConcreteAt(f.P / 1.1, 1.0 / 1.1);
    float stones = floor(f.P.x / 0.9);
    float r = Hash31(float3(stones, 3.0, 9.0));
    VilleMaterial m;
    m.Albedo = float3(0.22, 0.22, 0.215) * lerp(0.62, 1.08, r) * lerp(0.75, 1.1, tile.a);
    m.Roughness = 0.72;
    m.Normal = MatReliefNormal(f, relief, MatDetailNormal(f, tile.rg, 1.0));
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteAt(f.P / 0.5 + 0.37, 1.0 / 0.5).rg, 0.3 * MatFineSeen(relief.Pixel, 0.0012));
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.008, 0.9);
    MatDampen(m, Weather.y * lerp(0.75, 1.0, saturate(n.y)), 0.55, lerp(0.3, 0.2, saturate(n.y)));
    float distance = abs(frac(f.P.x / 0.9) - 0.5) * 0.9;
    float blur = max(MatWidth(f.P.x, 1.0), 0.001);
    float joint = smoothstep(0.45 - 0.004 - blur, 0.45 - 0.002 + blur, distance);
    m.Albedo = lerp(m.Albedo, float3(0.012, 0.012, 0.012), joint);
    float stream = smoothstep(0.03, 0.0, world.y) * (0.6 + 0.4 * sin(world.z * 4.0 + time * 3.0));
    m.Wet = max(m.Wet, stream);
    return m;
}

#endif
