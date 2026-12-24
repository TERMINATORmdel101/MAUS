// Benchmark MAUS, ville : le trottoir. Des dalles de béton posées une par une et jamais refaites ensemble : fendues, affaissées, remplacées,
// bouchées au bitume, manquantes ; joints herbus ou ensablés, taches, chewing-gums.
// Inclus par ville_street.hlsl, après ville_ground_road.hlsli.
#ifndef MAUS_VILLE_GROUND_WALK_HLSLI
#define MAUS_VILLE_GROUND_WALK_HLSLI

// État d'une dalle : VilleSlabState, même ordre, écrit par VilleMaterialBake.Street (VilleSolTests).
#define WALK_WHOLE 0
#define WALK_FRESH 1
#define WALK_SPLIT 2
#define WALK_CORNER 3
#define WALK_FALLEN 4
#define WALK_SUNKEN 5
#define WALK_ASPHALT 6
#define WALK_MISSING 7
#define WALK_SAND 8
static const float WalkStateStep = 28.0;

bool WalkVoid(int state)
{
    return state == WALK_FALLEN || state == WALK_MISSING || state == WALK_SAND;
}

int GroundSlabState(float2 id)
{
    float2 center = (id + 0.5) * MatSlabSize;
    float2 uv = float2(center.x / MatStreetSize.x + 0.5, (center.y - MatStreetStartZ) / MatStreetSize.y);
    float code = MatStreetMap.SampleLevel(PointClamp, uv, 0.0).r * 255.0 / WalkStateStep;
    return abs(center.x) > MatRoadHalf && abs(center.x) < 8.0 ? (int)(code + 0.5) : WALK_WHOLE;
}

// Chewing-gums écrasés : des ronds de un à trois centimètres, un par case au plus. density : part des cases qui en portent un.
// x = couverture, y = teinte (0 noirci par les pas, 1 encore clair).
float2 GroundGum(float2 p, float density, float pixel)
{
    float2 cell = floor(p / 0.27);
    float3 h = Hash33(float3(cell, 97.0));
    float3 h2 = Hash33(float3(cell, 98.0));
    float2 d = (frac(p / 0.27) - 0.5 - (h.xy - 0.5) * 0.7) * 0.27;
    float angle = atan2(d.y, d.x);
    float radius = lerp(0.008, 0.019, h2.x) * (1.0 + 0.16 * sin(angle * 2.0 + h2.y * TAU) + 0.1 * sin(angle * 5.0 + h2.z * TAU));
    float blur = max(pixel * 0.7, 0.0012);
    return float2((1.0 - smoothstep(radius - blur, radius + blur, length(d))) * min(1.0, radius / blur) * step(h.z, density), step(0.72, h2.y));
}

// Trottoir. warmth : voir MatDry. Le trottoir penche vers la bordure et s'égoutte : mouillé, pas noyé ; l'eau reste dans les dalles
// affaissées ou manquantes, et le long des joints où celle du processeur bute.
VilleMaterial MatSidewalk(float3 world, float time, float warmth)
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
    float2 slabs = p / MatSlabSize;
    float2 id = floor(slabs);
    float2 f = slabs - id;
    float3 r = Hash33(float3(id, 5.0));
    float3 r2 = Hash33(float3(id, 12.0));
    int state = GroundSlabState(id);
    float4 plan = MatStreetAt(p);
    float large = GroundNoise(p, 19.0, hit.Long);
    float blotch = GroundNoise(p + (large - 0.5) * 3.0, 1.43, hit.Long);
    float torn = GroundNoise(p, 0.41, hit.Long);
    float near = saturate(1.6 - hit.Pixel / 0.014);

    float2 toEdge = min(f, 1.0 - f) * MatSlabSize;
    float inset = min(toEdge.x, toEdge.y);

    // La matière de cette dalle : gravats d'un vide, sable, bitume d'un bouchon, ou une des deux photos de béton, tournée à sa façon.
    float hole = smoothstep(0.014, 0.022, hit.Depth) * (state == WALK_FALLEN || state == WALK_MISSING ? 1.0 : 0.0);
    bool filled = state == WALK_SAND;
    bool plug = state == WALK_ASPHALT;
    bool fresh = state == WALK_FRESH;
    float wall = GroundWall(hit);
    float4 trace = GroundTrace(grad, wall);
    float2 photo = GroundPhoto(hit, wall);
    ScanTexel grain;
    int scan;
    [branch]
    if (hole > 0.5)
    {
        scan = SCAN_RUBBLE;
        grain = ScanRead(SCAN_RUBBLE, photo * GroundRubbleScale, trace * GroundRubbleScale);
    }
    else
    {
        // Une dalle est moulée d'un bloc : pas de raccord dans la photo, seulement une autre place et un autre quart de tour.
        scan = plug || filled ? SCAN_ASPHALTWORN : r2.x < 0.55 || fresh ? SCAN_CONCRETEDIRTY : SCAN_SLABWORN;
        float quarter = floor(r2.y * 4.0) * PI * 0.5;
        float2 turn = float2(cos(quarter), sin(quarter));
        float scale = plug || filled ? 2.5 : 1.0;
        grain = ScanReadTurned(scan, (ScanTurn(photo, turn) + r2.zx * 23.0) * scale, trace * scale, turn);
    }

    // Teinte : chaque dalle la sienne, et la même saleté qui passe par-dessus toutes.
    float base = lerp(0.14, 0.27, r.z * r.z * 0.6 + r2.z * 0.4);
    float3 tint = lerp(float3(1.03, 0.99, 0.9), float3(0.95, 0.99, 1.02), r.y);
    float chroma = 0.6;
    if (fresh)
    {
        base = 0.33;
        chroma = 0.25;
    }

    if (plug)
    {
        base = 0.045;
        tint = float3(0.97, 0.985, 1.0);
        chroma = 0.25;
    }

    float3 tone = GroundTone(scan, grain, hole > 0.5 ? 0.5 : chroma);
    float3 albedo = tone * tint * base * lerp(0.76, 1.12, large) * lerp(0.74, 1.08, plan.a);
    float whole = (1.0 - hole) * (filled ? 0.0 : 1.0);

    // Taches : coulures et boissons, plus sombres ; béton plus clair au milieu, là où l'on marche.
    float stain = smoothstep(0.56, 0.7, blotch + (torn - 0.5) * 0.16) * lerp(0.35, 1.0, r.x) * whole * (fresh ? 0.35 : 1.0);
    albedo *= lerp(1.0, 0.56, stain);
    float2 gum = GroundGum(p, 0.12 + 0.4 * smoothstep(0.4, 0.7, large) * (fresh ? 0.2 : 1.0), hit.Pixel);
    gum.x *= whole * (plug ? 0.0 : 1.0);
    albedo = lerp(albedo, lerp(float3(0.035, 0.034, 0.033), float3(0.3, 0.28, 0.27), gum.y), gum.x * 0.85);

    // Fond d'un vide : terre et gravats ; paroi : la tranche claire du béton.
    albedo = lerp(albedo, tone * float3(0.105, 0.09, 0.068) * lerp(0.75, 1.15, torn), hole);
    albedo = lerp(albedo, tone * 0.3, wall * (plug ? 0.0 : 0.8));

    // Joints, arêtes écornées, fissures. La dalle remplacée garde des arêtes vives.
    float blur = max(MatWidth(inset, 1.0), 0.001);
    float gap = lerp(0.0022, 0.0078, smoothstep(0.25, 0.75, torn)) * lerp(0.75, 1.2, r.x);
    float joint = (1.0 - smoothstep(gap - blur, gap + blur, inset)) * min(1.0, gap / blur) * (1.0 - hole);

    // Au bord d'un vide, plus de joint : l'arête cassée du béton, claire, au-dessus de l'eau. Une dalle affaissée ou fendue a aussi un niveau
    // d'eau, mais elle garde ses joints : il faut regarder la dalle d'à côté.
    float arris = 0.0;
    [branch]
    if (hit.Water > -0.5 && inset < 0.02)
    {
        float2 side = toEdge.x < toEdge.y ? float2(f.x < 0.5 ? -1.0 : 1.0, 0.0) : float2(0.0, f.y < 0.5 ? -1.0 : 1.0);
        arris = WalkVoid(state) || WalkVoid(GroundSlabState(id + side)) ? smoothstep(-0.006, -0.012, hit.Water) : 0.0;
    }

    joint *= state == WALK_MISSING || filled ? 0.0 : 1.0 - 0.85 * arris;
    albedo *= 1.0 + 0.7 * arris * whole * (1.0 - smoothstep(0.003, 0.016, inset));
    float chip = MatConcreteAt(p / 0.41 + r.xy, 1.0 / 0.41).b;
    chip = saturate(1.0 - inset / max(lerp(0.012, 0.034, step(0.6, r.y)) * smoothstep(0.35, 0.7, chip), 1e-4)) * smoothstep(0.42, 0.62, chip) * whole * (fresh || plug ? 0.0 : 1.0);
    // La marche entre deux morceaux montre la tranche du béton : noire elle aussi, elle avait l'air d'un bâton posé sur la dalle.
    float crack = MatLine(hit.Edge, 0.003) * whole * (1.0 - 0.75 * wall);
    albedo *= lerp(1.0, 1.3, chip * (1.0 - joint));
    albedo = lerp(albedo, 0.012, max(joint, crack * 0.9));

    // Ce qui s'y dépose : sable et terre, mousse des joints où personne ne marche.
    float sand = filled ? 1.0 - hole : GroundSand(hit.Dirt, grain.Height * (1.0 - hole) * (1.0 - joint));
    float moss = smoothstep(0.12, 0.45, -hit.Dirt * (0.55 + torn)) * (1.0 - hole);
    albedo = lerp(albedo, float3(0.17, 0.138, 0.096) * lerp(0.7, 1.2, torn) * lerp(0.75, 1.2, grain.Height), sand * 0.86);
    albedo = lerp(albedo, float3(0.03, 0.043, 0.014) * lerp(0.6, 1.5, torn), moss * 0.88);

    VilleMaterial m;
    m.Albedo = albedo;
    m.Roughness = lerp(lerp(0.9, 0.78, grain.Height), 0.96, max(max(joint, chip), max(sand, moss)));
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    m.Wet = 0.0;
    // Au loin, les creux et bosses de la photo hachaient le reflet en lignes : une dalle est plate, son reflet y redevient calme.
    float calm = saturate(1.6 - hit.Long / 0.05);
    float2 tilt = grain.Tilt * lerp(0.75, 0.35, max(sand * 0.7, soaked * (1.0 - smoothstep(0.35, 0.7, grain.Height)) * whole)) * lerp(0.35, 1.0, calm) * (plug ? 0.4 : 1.0);
    tilt += (float2(torn, chip) - 0.5) * 0.7 * moss * near;
    float2 lean = GroundLean(hit, wall);
    m.Normal = normalize(float3(tilt.x + lean.x, 1.0, tilt.y + lean.y));
    float cavity = saturate(hit.Depth / 0.05);
    // L'ombre est celle du seul lampadaire : les vitrines et les enseignes éclairent encore un peu la tranche des dalles.
    m.Albedo *= lerp(1.0, hit.Shadow, 0.7 - 0.5 * wall) * (1.0 - 0.4 * cavity * hole * (1.0 - wall)) * (1.0 - 0.35 * chip * (1.0 - joint) * (1.0 - r.z));

    // Eau : celle du processeur au-dessus du plan, et celle que la dalle garde sous lui. Le béton découpe la rive.
    float depth = plane - (grain.Height - 0.45) * 0.0008 * near - (torn - 0.5) * 0.0005;
    float held = hit.Water > -0.5 ? hit.Water - (grain.Height - 0.5) * 0.0014 * whole * near : -1.0;
    float pool = smoothstep(0.0, 0.0008, held) * standing;
    float flood = max(PuddleAmount(depth), pool);
    float shore = max(smoothstep(0.0, 0.0003, depth), smoothstep(-0.0035, 0.0, held) * standing);

    float film = 0.31 + (large - 0.5) * 0.14 + (torn - 0.5) * 0.08 + (plan.a - 0.5) * 0.12 + 0.04 * (1.0 - calm);
    film += (grain.Height - 0.5) * 0.18 * near - 0.07 * stain + 0.09 * sand + 0.12 * moss + (plug ? 0.05 : 0.0);
    film = lerp(clamp(film, 0.18, 0.52), 0.14, shore);
    MatDampen(m, saturate(0.86 + 0.14 * shore) * soaked, 0.85, film);
    m.Albedo *= lerp(1.0, 0.74, shore * (1.0 - flood));
    float strength = 0.44 + (large - 0.5) * 0.24 + (r2.z - 0.5) * 0.18 - (plan.a - 0.5) * 0.2 + 0.38 * shore + 0.14 * stain;
    strength -= 0.2 * sand + 0.3 * moss + (fresh ? 0.12 : 0.0);
    strength -= smoothstep(0.5, 0.9, grain.Height) * 0.2 * near;
    m.Wet = wet * saturate(strength) * (1.0 - 0.7 * max(joint, crack)) * (1.0 - 0.6 * hole * cavity) * (1.0 - 0.3 * wall);

    float3 water = float3(0.0, 1.0, 0.0);
    float waterRoughness = 0.06;
    [branch]
    if (flood > 0.0)
    {
        m.Albedo = lerp(m.Albedo, GroundMurk(m.Albedo, max(held, 0.0) + max(depth, 0.0)), flood);
        water = MatWaterNormal(p, world, time, max(depth, held), grad, waterRoughness);
        water = normalize(lerp(water, float3(0.0, 1.0, 0.0), 0.5 * pool));
    }

    MatFlood(m, flood, water);
    GroundStill(m, world, held, pool);
    m.Roughness = lerp(m.Roughness, waterRoughness, flood);
    GroundFlood = flood;
    return m;
}

#endif
