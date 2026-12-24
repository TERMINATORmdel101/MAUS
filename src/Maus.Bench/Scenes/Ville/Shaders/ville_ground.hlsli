// Benchmark MAUS, ville : ce que le sol partage avec les autres modules : surface de l'eau, séchage, fonte, bordures. Inclus par
// ville_materials.hlsli. La chaussée et le trottoir eux-mêmes sont dans ville_ground_road.hlsli et ville_ground_walk.hlsli.
#ifndef MAUS_VILLE_GROUND_HLSLI
#define MAUS_VILLE_GROUND_HLSLI

// Bordure : pierre piquée, joints entre les blocs de 90 cm, arête du haut écornée (k.x = hauteur de cette arête, négative sans arête).
float MatCurbDepth(float2 p, float pixel, float4 k)
{
    float h = MatConcreteMap.SampleLevel(AnisoWrap, p / 1.1, MatLodFor(pixel, 1.1 / 1024.0)).b;
    float distance = abs(frac(p.x / 0.9) - 0.5) * 0.9;
    float joint = smoothstep(0.441 - pixel, 0.447, distance);
    float depth = (1.0 - h) * 0.004 + joint * 0.007;
    if (k.x > 0.0)
    {
        // Chaque bloc a son rang dans le bruit : le même liseré ne revient pas tous les 31 cm.
        float below = k.x - p.y;
        float row = frac(floor(p.x / 0.9) * 0.381);
        float noise = MatConcreteMap.SampleLevel(AnisoWrap, float2(p.x / 0.7, row), MatLodFor(pixel, 0.7 / 1024.0)).a;
        float wear = lerp(0.008, 0.03, smoothstep(0.3, 0.8, noise));
        depth += saturate(1.0 - below / wear) * 0.01 * (0.5 + noise);

        // De loin en loin, un éclat franc : une roue ou une pelle l'a emporté.
        float knock = MatConcreteMap.SampleLevel(AnisoWrap, float2(p.x / 2.3, row + 0.44), MatLodFor(pixel, 2.3 / 1024.0)).a;
        depth += smoothstep(0.6, 0.68, knock) * saturate(1.6 - below / (0.03 + 0.03 * noise)) * 0.013;
    }

    return depth;
}

// Le relief du sol qui passe par MatParallax : la bordure seule. La chaussée et le trottoir ont leur propre marche (GroundLook).
float MatGroundRelief(int kind, float2 p, float pixel, float4 k)
{
    return MatCurbDepth(p, pixel, k);
}

// ---------------------------------------------------------------------------------------------------------------
// Le sol.
// ---------------------------------------------------------------------------------------------------------------

// Surface d'une flaque sous la pluie. Dans la fenêtre du processeur et là où il fait vivre les ondes (RippleLive), les anneaux sont
// ceux de ses impacts ; ailleurs dans une flaque vue (plus loin, ou eau plus mince que son seuil), des anneaux procéduraux. Ce que le
// pixel ne peut plus montrer devient de la rugosité, qui monte aussi avec la distance : au loin, une flaque n'est jamais un miroir
// parfait. depth : hauteur d'eau (m) ; grad : dérivées de p à l'écran (ddx, ddy), prises hors de toute branche.
float3 MatWaterNormal(float2 p, float3 world, float time, float depth, float4 grad, out float roughness)
{
#ifdef MAUS_RAYS
    // Vue dans un reflet, l'eau n'a pas ses rides : elles y seraient plus fines que ce que le rayon peut montrer.
    roughness = 0.07;
    return float3(0.0, 1.0, 0.0);
#else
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
#endif
}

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

// La même, là où personne n'a encore pris les dérivées de p.
float2 MatFlowSlope(float2 p, float time, float speed, float downstream)
{
    return MatFlowSlope(p, time, speed, downstream, MatGrad(p));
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
    float stones = floor(f.P.x / 0.9);
    float3 r = Hash33(float3(stones, 3.0, 9.0));

    // Chaque bloc a sa place dans la photo, sa teinte, et la crasse qui monte du caniveau.
    float4 grad = MatGrad(f.P);
    ScanTexel stone = ScanRead(SCAN_CONCRETEDIRTY, f.P * 1.7 + r.xy * 9.0, grad * 1.7);
    float grime = MatConcreteAt(f.P / 0.83 + 0.21, 1.0 / 0.83).a;
    float foot = saturate(1.0 - world.y / 0.1) * step(abs(n.y), 0.5);
    VilleMaterial m;
    m.Albedo = clamp(stone.Color / ScanMean(SCAN_CONCRETEDIRTY), 0.3, 2.2) * float3(0.2, 0.198, 0.19) * lerp(0.55, 1.15, r.z);
    m.Albedo *= lerp(1.0, 0.42, saturate(foot * 0.7 + smoothstep(0.5, 0.72, grime) * 0.7));
    m.Roughness = lerp(0.82, 0.66, stone.Height);

    // Une pierre foulée depuis des années est lisse ; au loin, le grain de la photo y coupait le reflet en barreaux d'échelle.
    float bump = lerp(0.08, 0.42, saturate(1.5 - max(length(grad.xy), length(grad.zw)) / 0.022));
    m.Normal = MatReliefNormal(f, relief, f.N);
    m.Normal = normalize(m.Normal + (f.Along * stone.Tilt.x + f.Up * stone.Tilt.y) * bump);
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
