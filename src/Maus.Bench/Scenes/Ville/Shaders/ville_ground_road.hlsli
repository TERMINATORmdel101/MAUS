// Benchmark MAUS, ville : la chaussée. Une rue refaite dix fois : une voie ancienne et grise contre une voie plus jeune, des tranchées et des
// rapiéçages bordés de goudron, un caniveau de béton ensablé, des traces de roues polies, du faïençage, des trous et leur eau.
// Inclus par ville_street.hlsl, après ville_materials.hlsli et ville_ground_damage.hlsli.
#ifndef MAUS_VILLE_GROUND_ROAD_HLSLI
#define MAUS_VILLE_GROUND_ROAD_HLSLI

// Part d'eau libre du dernier sol calculé : MatPackGround n'y laisse pas la variation de la normale flouter le reflet.
static float GroundFlood = 0.0;

// Pente du grain lue dans la photo des gravats, étirée : les rides d'une eau qui court.
float2 GroundFlowGrain(float2 p, float2 scale, float4 grad)
{
    return ScanShapeMap.SampleGrad(AnisoWrap, float3(p * scale, SCAN_RUBBLE), grad.xy * scale, grad.zw * scale).rg - 0.5;
}

// Eau qui court dans un caniveau : rides étirées dans le sens du courant, emportées à sa vitesse, en deux tailles ; deux lectures à
// une demi-période d'écart, mêlées en triangle, pour que le motif ne s'étire jamais. downstream : sens du courant le long de z (+1
// ou -1) ; speed : m/s. Rend la pente de l'eau (x, z).
float2 MatFlowSlope(float2 p, float time, float speed, float downstream, float4 grad)
{
    const float period = 1.3;
    float cycle = frac(time / period);
    float2 flowA = float2(0.0, downstream * speed * period * cycle);
    float2 flowB = float2(0.0, downstream * speed * period * frac(cycle + 0.5));
    const float2 coarse = float2(0.5, 0.067);
    const float2 fine = float2(1.3, 0.2);
    float2 a = GroundFlowGrain(p - flowA, coarse, grad) + GroundFlowGrain(p - flowA * 1.35 + 0.41, fine, grad) * 0.6;
    float2 b = GroundFlowGrain(p - flowB + 0.53, coarse, grad) + GroundFlowGrain(p - flowB * 1.35 + 0.17, fine, grad) * 0.6;

    // Le courant couche les rides : plus de pente en travers que dans le sens du flot.
    return lerp(a, b, abs(cycle - 0.5) * 2.0) * float2(1.6, 0.9);
}

// Traces de freinage : deux bandes de gomme de la largeur d'un essieu, de loin en loin, qui dévient un peu et s'éteignent.
float GroundSkid(float2 p, float torn, float near)
{
    float2 cell = float2(floor(p.y / 17.0), step(0.0, p.x));
    float3 h = Hash33(float3(cell, 83.0));
    float reach = lerp(3.0, 8.5, h.z);
    float along = (p.y - (cell.x + 0.05 + 0.4 * h.y) * 17.0) / reach;
    float center = (cell.y * 2.0 - 1.0) * (2.25 + (h.z - 0.5) * 0.3) + (h.y - 0.5) * 0.7 * along * along;
    float off = abs(abs(p.x - center) - 0.74);
    float band = 1.0 - smoothstep(0.085, 0.125, off + (torn - 0.5) * 0.05);
    float grooves = lerp(1.0, 0.55, step(0.62, frac(off / 0.045)) * near);
    return band * grooves * smoothstep(0.0, 0.25, along) * (1.0 - smoothstep(0.75, 1.0, along)) * step(h.x, 0.62);
}

// Taches d'huile sous les voitures arrêtées, au milieu des voies : x = part couverte, y = épaisseur du film (0 à 1), qui l'irise.
float2 GroundOil(float2 p, float torn)
{
    float2 cell = float2(floor(p.y / 9.0), step(0.0, p.x));
    float3 h = Hash33(float3(cell, 89.0));
    float3 h2 = Hash33(float3(cell, 90.0));
    float2 center = float2((cell.y * 2.0 - 1.0) * (2.05 + 0.4 * h.y), (cell.x + 0.2 + 0.6 * h.z) * 9.0);
    float r = length((p - center) * float2(1.0, 0.7)) / lerp(0.18, 0.5, h2.x) + (torn - 0.5) * 1.1;
    return float2(1.0 - smoothstep(0.55, 1.0, r), saturate(1.0 - r)) * step(h.x, 0.55);
}

// Couleurs d'un film mince : la phase tourne d'autant plus vite que l'onde est courte. Lavées d'un tiers : pures, elles font des taches
// vertes et roses au lieu d'un reflet d'huile.
float3 GroundIridescence(float thickness)
{
    float3 pure = 0.5 + 0.5 * cos(TAU * (thickness * float3(1.9, 2.3, 2.8) + float3(0.0, 0.1, 0.25)));
    return lerp(dot(pure, 0.333).xxx, pure, 0.66);
}

// Chaussée mouillée. paint : marquage au sol (rgb = albédo, a = couverture). channel : x = sens du courant dans le caniveau, le long de z (+1
// ou -1), vers la grille la plus proche ; y = 1 là où il y a un caniveau (pas dans les carrefours). warmth : 1 contre une bouche qui fume, dont
// la chaleur sèche le sol, 0 loin d'elle.
// Le film d'eau suit la matière : flou et inégal sur les cailloux qui percent, plus lisse où les roues ont poli, coupé net par les fissures.
// Seules les flaques et les trous pleins sont des miroirs.
VilleMaterial MatAsphaltPainted(float3 world, float time, float4 paint, float2 channel, float warmth)
{
    float wet;
    float soaked;
    float standing;
    MatDry(world, warmth, wet, soaked, standing);
    float2 p = world.xz;
    float4 grad = MatGrad(p);
    float plane = WaterDepth(p) * standing;
    GroundHit hit = GroundLook(p, world, grad, MatReadMap(GroundDamageMap, GroundUv(p), 1.0 / GroundTexel), PuddleAmount(plane));
    world.xz = hit.P;
    p = hit.P;
    float ax = abs(p.x);
    float4 plan = MatStreetAt(p);
    float large = GroundNoise(p, 23.0, hit.Long);
    float medium = GroundNoise(p + (large - 0.5) * 5.0, 4.3, hit.Long);
    float small = plan.r;
    float torn = GroundNoise(p, 0.41, hit.Long);
    float zone = GroundNoise(p, 37.0, hit.Long);
    float near = saturate(1.6 - hit.Pixel / 0.014);

    // Grandes masses : la couture du milieu et des joints en travers séparent des bitumes d'âges différents, l'ancien contre le récent.
    float seam = p.x + 0.42 + sin(p.y * 0.043) * 0.09 + sin(p.y * 0.31) * 0.012;
    float block = floor(p.y / 47.0 + 0.37);
    float lane = step(0.0, seam);
    float3 h = Hash33(float3(block, lane, 71.0));
    bool old = frac((block + lane) * 0.5) < 0.25;
    bool patched = plan.b > 0.05;
    float age = patched ? saturate((plan.b - 0.3) / 0.7) : old ? 1.0 : 0.6;

    // Caniveau : des dalles de béton de 60 cm coulées contre la bordure ; le bitume s'arrête dessus, déchiqueté.
    float edge = ax - 4.17 - (torn - 0.5) * 0.05 - (small - 0.5) * 0.04;
    bool apron = channel.y > 0.5 && edge > 0.0;
    float hole = smoothstep(0.012, 0.019, hit.Depth) * (apron ? 0.0 : 1.0);

    // Une seule photo par pixel : celle de la matière où il tombe. Sur une paroi, sa place suit la profondeur, sinon son grain s'étirerait.
    ScanTexel grain;
    int scan;
    [branch]
    if (hole > 0.5)
    {
        scan = SCAN_RUBBLE;
        grain = ScanRead(SCAN_RUBBLE, p * GroundRubbleScale, grad * GroundRubbleScale);
    }
    else
    {
        scan = apron ? SCAN_CONCRETEDIRTY : old && !patched ? SCAN_ASPHALTCRACKED : SCAN_ASPHALTWORN;
        grain = GroundScan(scan, p + float2(0.0, hit.Depth), grad, patched && !apron ? 1.6 : 1.0, 11.0 + block * 2.0 + lane);
    }

    // Teinte à sec : du liant noir d'un rapiéçage neuf au gris d'une voie de vingt ans.
    float base = patched ? lerp(0.03, 0.085, age) : old ? lerp(0.105, 0.14, h.y) : lerp(0.05, 0.075, h.y);
    float3 tint = lerp(float3(0.96, 0.985, 1.02), float3(1.03, 0.995, 0.93), age * lerp(0.5, 1.0, medium));
    base *= lerp(0.68, 1.28, large) * lerp(0.8, 1.18, medium) * lerp(0.88, 1.1, small) * lerp(0.7, 1.22, plan.a);
    if (apron)
    {
        base = 0.17 * lerp(0.7, 1.15, medium) * lerp(0.8, 1.15, Hash31(float3(floor(p.y / 0.6), sign(p.x), 5.0)));
        tint = float3(1.0, 0.98, 0.93);
    }

    float3 tone = GroundTone(scan, grain, hole > 0.5 ? 0.55 : 0.3);

    // Granulats à nu là où le liant est parti : les cailloux ressortent, clairs sur le creux noir.
    float bare = (patched || apron ? 0.0 : smoothstep(0.55, 0.75, zone * 0.5 + medium * 0.5)) * near;
    tone *= lerp(1.0, lerp(0.55, 1.6, grain.Height), bare * 0.8);

    // Fond d'un trou : la couche de surface partie laisse voir le bitume grossier d'en dessous ; plus bas, gravats et terre. La paroi montre
    // l'épaisseur du bitume, noire et piquée de cailloux.
    float wall = saturate(length(hit.Slope) * 1.1 - 0.45) * saturate(hit.Depth / 0.01);
    float3 bed = lerp(float3(0.062, 0.059, 0.054), float3(0.115, 0.1, 0.078), smoothstep(0.024, 0.042, hit.Depth)) * lerp(0.75, 1.15, small);
    float3 albedo = tone * lerp(base * tint, bed, hole);
    albedo = lerp(albedo, tone * 0.05, wall * (apron ? 0.0 : 1.0));

    // Bandes polies par les pneus (ornières de VilleCpuGround, à 1,35 et 3,15 m de l'axe), gomme des freinages, huile entre les roues.
    float tracks = exp(-(ax - 1.35) * (ax - 1.35) / 0.1) + exp(-(ax - 3.15) * (ax - 3.15) / 0.1);
    float whole = (1.0 - hole) * (apron ? 0.0 : 1.0);
    float skid = GroundSkid(p, torn, near) * whole * lerp(1.0, 0.6, grain.Height);
    float2 oil = GroundOil(p, small * 0.8 + torn * 0.2) * whole;
    float polished = saturate(max(tracks * lerp(0.4, 1.0, large), 1.0 - plan.a * 1.6)) * whole;
    albedo *= lerp(1.0, 0.42, skid) * lerp(1.0, 0.5, oil.x) * lerp(1.0, 1.1, tracks * whole * (1.0 - skid));

    // Marquage : usé par les plus hauts cailloux d'abord, coupé par ce qui a été refait ou cassé après lui.
    paint.a *= whole * (patched && age < 0.75 ? 0.0 : 1.0) * (1.0 - ScanWorn(grain.Order, saturate(0.18 + 0.5 * small + 0.25 * tracks), 0.14));
    paint.a *= 1.0 - smoothstep(0.004, 0.0, hit.Edge);
    albedo = lerp(albedo, paint.rgb * lerp(0.62, 1.0, medium) * lerp(0.8, 1.05, grain.Height), paint.a);

    // Joints de goudron : la couture du milieu, les joints en travers, le tour des rapiéçages. Du bitume pur, noir, lisse, coulé à la main.
    float jointZ = abs(frac(p.y / 47.0 + 0.37) - 0.5) * 47.0;
    float bead = lerp(0.7, 1.4, torn);
    float tar = MatLine(abs(seam), 0.014 * bead) * step(0.3, zone);
    tar = max(tar, MatLine(jointZ + sin(p.x * 1.7) * 0.01, 0.016 * bead) * step(ax, 4.4) * step(0.45, Hash31(float3(block, 7.0, 3.0))));
    tar = max(tar, MatLine((1.0 - plan.g) * MatCrackRange, 0.017 * bead) * step(0.001, plan.g));

    // Sur la voie ancienne, de vieilles fissures rebouchées à la lance : un serpent de goudron luisant.
    float4 cracks = MatCrackAt(p.yx / MatCrackTile + 0.31, 1.0 / MatCrackTile);
    float snake = MatLine((1.0 - cracks.g) * MatCrackRange, 0.012 + 0.012 * torn) * step(0.001, cracks.g);
    tar = max(tar, snake * (old && !patched ? 1.0 : 0.0) * smoothstep(0.44, 0.52, large));
    tar *= whole * (1.0 - paint.a);
    albedo = lerp(albedo, 0.013, tar);

    // Fissures : un trait noir qui coupe la couleur et le reflet ; au bord du caniveau, le joint du béton.
    float crack = MatLine(hit.Edge, 0.003) * (apron ? 0.0 : 1.0);
    float joint = max(MatLine(abs(edge), 0.006), apron ? MatLine(abs(frac(p.y / 0.6) - 0.5) * 0.6, 0.004) : 0.0) * channel.y;
    crack = max(crack, joint * (1.0 - hole));
    albedo = lerp(albedo, 0.008, crack * 0.9);

    // Sable, terre et gravillons, dans les creux d'abord ; un filet de trop-plein les emporte.
    float wash = saturate(-hit.Dirt);
    float sand = GroundSand(hit.Dirt, grain.Height * (1.0 - hole)) * (1.0 - paint.a * 0.5);
    albedo = lerp(albedo, float3(0.15, 0.122, 0.086) * lerp(0.72, 1.2, torn) * lerp(0.8, 1.15, grain.Height), sand * 0.82);

    VilleMaterial m;
    m.Albedo = albedo;
    m.Roughness = saturate(lerp(0.92, 0.76, grain.Height) - 0.16 * polished + (large - 0.5) * 0.14);
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    m.Wet = 0.0;

    // Des plaques où le film se referme par-dessus les grains, dans les traces de roues surtout : presque des miroirs, percés par les plus hauts
    // cailloux. C'est ce damier qui fait briller une rue mouillée ; le même film partout, elle semblait vernie.
    float sheet = small * 0.6 + medium * 0.25 + torn * 0.15 + 0.09 * tracks - 0.12 * sand - 0.1 * bare - (grain.Height - 0.4) * 0.3 * near;
    sheet = smoothstep(0.64, 0.8, sheet) * soaked * whole * (1.0 - paint.a) * lerp(0.6, 1.0, near);

    // Normale : la pente du sol abîmé, puis le grain de la photo, que l'eau comble dans ses creux.
    float filled = soaked * (1.0 - smoothstep(0.3, 0.7, grain.Height)) * whole;
    float2 tilt = grain.Tilt * lerp(0.9, 0.35, max(filled, sand * 0.6)) * lerp(1.0, 0.4, tar) * lerp(0.6, 1.0, saturate(1.6 - hit.Long / 0.06)) * lerp(1.0, 0.3, sheet);
    m.Normal = normalize(float3(tilt.x + hit.Slope.x, 1.0, tilt.y + hit.Slope.y));

    // Le trou est à l'ombre de ses bords ; peu de ciel y entre.
    float cavity = saturate(hit.Depth / 0.07);
    m.Albedo *= lerp(1.0, hit.Shadow, 0.9) * (1.0 - 0.45 * cavity * hole);

    // Niveau d'eau, celui du processeur : la photo et deux bruits découpent la rive. Dans le caniveau, la grille de 12,5 cm moyenne l'eau
    // sur sa case ; elle se rassemble en fait contre la bordure, sur 10 à 28 cm selon l'endroit, et y court.
    float curb = MatRoadHalf - ax;
    float streamWidth = lerp(0.1, 0.28, MatConcreteMap.SampleLevel(AnisoWrap, float2(0.37, p.y / 6.0), 2.0).a);
    float stream = smoothstep(streamWidth, streamWidth * 0.55, curb + (torn - 0.5) * 0.05) * step(0.0, curb) * channel.y * wet;
    float depth = max(plane, stream * PuddleFull * 1.5) - (grain.Height - 0.45) * 0.0009 * near - (torn - 0.5) * 0.0006 * (1.0 - stream);
    float held = hit.Water > -0.5 ? hit.Water : -1.0;
    float pool = smoothstep(0.0, 0.0009, held) * standing;
    float flood = max(PuddleAmount(depth), pool);
    float shore = max(ShoreAmount(depth), smoothstep(-0.006, 0.0, held) * standing);

    // Film d'eau, inégal : plus lisse sur les bandes polies, l'huile, le goudron ; plus rugueux sur les cailloux à vif, dont le reflet s'étire
    // en longues traînées. Autour de l'eau, un ourlet trempé, sombre et lisse.
    float film = 0.33 + (large - 0.5) * 0.18 + (medium - 0.5) * 0.14 + (small - 0.5) * 0.08 + (plan.a - 0.5) * 0.1 + (old ? 0.03 : -0.03);
    film += -0.1 * polished - 0.12 * oil.x - 0.06 * skid - (patched ? 0.07 * (1.0 - age) : 0.0) + 0.08 * sand + 0.06 * bare;
    film += (grain.Height - 0.5) * 0.24 * near;
    film = lerp(lerp(clamp(film, 0.18, 0.52), 0.15, sheet), 0.13, shore);
    film = lerp(film, 0.13, max(wash * 0.9, tar * 0.8));
    MatDampen(m, soaked * (0.86 + 0.14 * shore), lerp(0.75, 0.25, paint.a), lerp(film, min(film, 0.24), paint.a));
    m.Albedo *= lerp(1.0, 0.72, max(shore, wash) * (1.0 - flood));

    // Là où il sèche, le bitume garde un reflet large et terne : sans lui, la traînée des phares s'arrête sur un trou noir.
    m.Roughness = min(m.Roughness, lerp(0.62, 0.5, saturate(warmth * 5.0)));

    // Force du reflet : la même eau, moins franche sur les cailloux et le sable qui la percent, coupée par les fissures et au fond des trous.
    float strength = lerp(0.46, 0.68, polished) + (medium - 0.5) * 0.24 + (small - 0.5) * 0.14 - (plan.a - 0.5) * 0.16 + 0.18 * oil.x + 0.32 * shore * shore;
    strength -= smoothstep(0.45, 0.85, grain.Height) * 0.3 * near + 0.24 * sand + 0.35 * bare * grain.Height;
    strength = max(strength, max(max(wash * 0.85, tar * 0.62), sheet * 0.84));
    m.Wet = wet * saturate(strength) * (1.0 - 0.75 * crack) * (1.0 - 0.6 * hole * cavity) * (1.0 - 0.7 * wall);

    // Au loin, les cailloux invisibles élargissent le reflet vers l'observateur : ce sont les longues traînées d'une rue mouillée. Peu :
    // MatStableRoughness élargit déjà, et au-delà de 0,6 le reflet s'éteint (StreakKeep), là où le Fresnel le rend le plus fort.
    m.Roughness += saturate((MatFootprint(grad, 1024.0) - 1.0) / 7.0) * 0.03;

    // Huile : le film fait des anneaux de couleur, à peine, là où il s'amincit.
    m.Albedo += GroundIridescence(oil.y * 1.1 + small * 0.4) * 0.026 * oil.x * smoothstep(0.02, 0.35, oil.y) * (1.0 - flood);

    // Eau : trouble dans un trou, avec les anneaux de pluie. Dans le caniveau, que VilleCpuGround creuse vers chaque grille, elle court vers la
    // grille la plus proche à la vitesse que donne le processeur : rides couchées par le courant, emportées, et les anneaux moins nets.
    float3 water = float3(0.0, 1.0, 0.0);
    float waterRoughness = 0.06;
    [branch]
    if (flood > 0.0)
    {
        m.Albedo = lerp(m.Albedo, GroundMurk(m.Albedo, max(held, 0.0) + max(depth, 0.0)), flood);
        water = MatWaterNormal(p, world, time, max(depth, held), grad, waterRoughness);

        // Dans un trou, les ondes n'ont pas la place de grandir : son miroir est plus calme que celui d'une grande flaque.
        water = normalize(lerp(water, float3(0.0, 1.0, 0.0), 0.5 * pool));
        float gutter = max(stream, (1.0 - smoothstep(MatGutterWidth, MatGutterWidth + 0.45, curb)) * channel.y) * (1.0 - pool);
        if (gutter > 0.0)
        {
            // Une lame de quelques millimètres amortit les ondes de la pluie : le courant y dessine surtout de longues rides douces.
            float speed = max(WaterSpeed(p), 0.12);
            float2 flow = MatFlowSlope(p, time, speed, channel.x, grad) * lerp(0.04, 0.11, saturate(speed / 0.5));
            float seen = saturate(1.5 - hit.Pixel / 0.05);
            water = normalize(lerp(water, float3(0.0, 1.0, 0.0), gutter * 0.9) + float3(-flow.x, 0.0, -flow.y) * gutter * seen);
            waterRoughness = lerp(waterRoughness, max(waterRoughness, 0.09 + 0.06 * (1.0 - seen)), gutter);
        }
    }

    MatFlood(m, flood, water);
    m.Roughness = lerp(m.Roughness, waterRoughness, flood);
    GroundFlood = flood;
    return m;
}

// La même chaussée, sans marquage ni caniveau.
VilleMaterial MatAsphalt(float3 world, float time)
{
    return MatAsphaltPainted(world, time, 0.0, float2(-1.0, 0.0), 0.0);
}

#endif
