// Benchmark MAUS, ville : le métal (peint, galvanisé, nu, aluminium), les rideaux de fer et la tôle ondulée. Inclus par
// ville_materials.hlsli.
//
// Deux objets de métal n'ont pas la même vie : chacun a sa famille, son âge et sa peinture. La rouille part toujours de quelque part : une
// arête, une soudure, le pied où l'eau reste, un éclat de peinture ; de là, elle coule.
#ifndef MAUS_VILLE_METALS_HLSLI
#define MAUS_VILLE_METALS_HLSLI

#define METAL_PAINTED 0
#define METAL_GALVANIZED 1
#define METAL_BARE 2
#define METAL_ALUMINIUM 3

// Fleurage du zinc : des facettes anguleuses d'un à deux centimètres, découpées par trois familles de droites.
float MatSpangle(float2 p)
{
    float a = Hash31(float3(floor(float2(p.x, p.y * 0.8 + p.x * 0.3)), 3.0));
    float b = Hash31(float3(floor(float2(p.x * 0.5 + p.y * 0.87, p.y * 0.5 - p.x * 0.87) * 0.9), 7.0));
    float c = Hash31(float3(floor(float2(p.x * 0.5 - p.y * 0.87, p.y * 0.5 + p.x * 0.87) * 1.1), 11.0));
    return frac(a + b + c);
}

// Tôle d'une famille et d'un âge (0 presque neuve, 1 tout abîmée). paint : sa peinture. edge : distance à l'arête la plus proche (m, 50 sans) ;
// foot : 1 au ras du sol, 0 plus haut que le genou.
VilleMaterial MatMetal(float3 world, float3 n, float seed, int family, float age, float3 paint, float edge, float foot)
{
    float4 grad;
    MatFrame f = MatObjectFrame(world, n, grad);
    float pixel = sqrt(max(length(grad.xy) * length(grad.zw), 1e-12));
    float salt = MatSalt(seed);
    float large = MatSlide(f.P, grad, 3.1, salt).a;
    float fine = WallLite > 0.5 ? 0.5 : MatSlide(f.P, grad, 0.43, salt * 1.7).a;
    float rim = smoothstep(0.028, 0.0, edge + (fine - 0.45) * 0.035);
    float worn = saturate(age * 0.75 + (large - 0.5) * 0.7 * saturate(age * 2.0) + foot * 0.42 * saturate(age + 0.35) + rim * 0.35 * age);
    // Une peinture presque neuve est lisse : ni écailles, ni apprêt.
    float flakes = smoothstep(0.03, 0.26, max(worn, age * 0.75));

    // La photo d'une tôle à moitié écaillée, par morceaux : ceux qui tiennent encore, ou ceux qui sont rongés.
    ScanTexel t = WallPieces(SCAN_METALPEELING, f.P, grad, seed, lerp(-16.0, 16.0, smoothstep(0.18, 0.85, worn)));
    float light = Luminance(t.Color);
    // Rouille de la photo : toute, quand l'objet est vieux ; ses seuls cœurs de tache, quand il tient encore.
    float cut = lerp(0.86, 0.42, smoothstep(0.08, 0.45, worn));
    float photo = smoothstep(cut, cut + 0.13, t.Order);
    float eaten = saturate(photo * smoothstep(0.02, 0.3, worn) + ScanWorn(t.Order, saturate(rim * age * 1.2 + foot * age * 0.5), 0.1));
    float3 oxide = lerp(float3(0.11, 0.041, 0.017) * (0.6 + light * 2.2), t.Color, photo);
    oxide = lerp(oxide, float3(0.21, 0.082, 0.028), smoothstep(0.55, 0.85, fine) * 0.45);

    VilleMaterial m;
    m.Emissive = 0.0;
    m.Wet = 0.0;
    float porous = 0.0;
    float grain = clamp(light / 0.2, 0.55, 1.25);
    if (family == METAL_PAINTED)
    {
        // La peinture blanchit au soleil, se raye, et laisse voir l'apprêt au bord des éclats.
        float chalk = saturate(age * 0.55 + (large - 0.5) * 0.5);
        float3 coat = lerp(paint, Luminance(paint) * 0.6 + paint * 0.55 + 0.018, chalk * 0.6) * lerp(1.0, grain, lerp(0.3, 0.7, flakes) * (1.0 - photo));
        float lip = smoothstep(0.3, 0.42, t.Order) * (1.0 - photo) * saturate(age * 2.0) * flakes;
        coat = lerp(coat, float3(0.2, 0.17, 0.14), lip * 0.55);
        m.Albedo = lerp(coat, oxide, eaten);
        m.Roughness = lerp(lerp(0.3, 0.62, chalk), 0.85, eaten);
        m.Metallic = 0.0;
        porous = lerp(0.04 + 0.2 * chalk, 0.85, eaten);
        // Arête usée jusqu'au métal par les mains et les sacs : un trait clair, court.
        float bright = smoothstep(0.004, 0.0008, edge + (fine - 0.5) * 0.008) * (1.0 - eaten) * saturate(age * 1.5) * smoothstep(2.1, 1.4, world.y);
        // Rayures couchées, à portée de main : un vélo, un cadenas, une caisse. Fraîches, elles brillent ; vieilles, elles rouillent.
        [branch]
        if (WallLite < 0.5 && world.y < 1.9 && pixel < 0.0045)
        {
            float scratch = smoothstep(0.67, 0.75, MatSlide(f.P, grad, float2(3.7, 0.13), salt * 2.9).a) * smoothstep(0.42, 0.6, fine) * smoothstep(1.9, 1.3, world.y) * saturate(age * 2.2) * saturate(1.5 - pixel / 0.003);
            m.Albedo = lerp(m.Albedo, lerp(0.34.xxx, oxide * 1.3, saturate(age * 1.3 - 0.2)), scratch * (1.0 - eaten) * 0.75);
        }

        m.Albedo = lerp(m.Albedo, 0.42.xxx, bright * 0.7);
        m.Metallic = bright * 0.6;
    }
    else if (family == METAL_GALVANIZED)
    {
        // Zinc : un fleurage terne, des taches blanches là où l'eau reste, la rouille seulement quand il est percé.
        float bloom = saturate(1.5 - pixel / 0.007);
        float spangle = lerp(0.5, MatSpangle(f.P / 0.023 + salt), bloom);
        float white = smoothstep(0.52, 0.85, MatSlide(f.P, grad, float2(1.3, 3.1), salt * 2.1).a * 0.7 + MatSlide(f.P, grad, float2(0.37, 1.1), salt * 0.9).a * 0.35 + foot * 0.2) * saturate(0.35 + age);
        float3 zinc = lerp(float3(0.36, 0.37, 0.375), float3(0.24, 0.245, 0.25), saturate(age * 0.8 + (large - 0.5))) * lerp(0.86, 1.12, spangle);
        float pierced = eaten * smoothstep(0.42, 0.75, worn + rim * 0.2);
        m.Albedo = lerp(lerp(zinc, float3(0.42, 0.42, 0.4), white * 0.7), oxide, pierced);
        m.Roughness = lerp(lerp(0.4, 0.55, spangle * 0.6 + 0.4 * large), 0.85, max(white * 0.7, pierced));
        // Vieux, le zinc se couvre d'une patine mate et grise : il ne fait plus miroir, il prend la lumière.
        m.Metallic = (1.0 - white * 0.8) * (1.0 - pierced) * lerp(0.72, 0.22, smoothstep(0.1, 0.8, age));
        porous = max(white * 0.5, pierced * 0.85);
    }
    else if (family == METAL_ALUMINIUM)
    {
        // Aluminium : étiré, piqué de points gris, terni par la suie.
        float draw = MatSlide(f.P, grad, float2(0.071, 1.7), salt).a;
        float pitted = smoothstep(0.62, 0.8, fine) * age;
        m.Albedo = lerp(paint, paint * 0.55, pitted) * lerp(0.86, 1.08, draw) * lerp(1.0, 0.7, saturate(age * large * 1.4));
        m.Roughness = lerp(0.3, 0.55, saturate(age * 0.7 + pitted * 0.4)) + (draw - 0.5) * 0.08;
        m.Metallic = lerp(0.85, 0.4, age);
        porous = 0.1;
        eaten = 0.0;
    }
    else
    {
        // Fer nu, fonte : bruns presque noirs, poli là où l'on passe.
        float3 iron = lerp(float3(0.075, 0.068, 0.062), float3(0.045, 0.042, 0.04), large);
        m.Albedo = lerp(iron, oxide * 0.8, eaten);
        m.Roughness = lerp(0.42, 0.88, eaten);
        m.Metallic = (1.0 - eaten) * 0.5;
        porous = lerp(0.2, 0.9, eaten);
    }

    // La rouille suit l'eau : des coulures partent des taches et descendent.
    float runs = MatSlide(f.P, grad, float2(0.53, 7.1), salt * 0.7).a;
    float drip = smoothstep(0.56, 0.86, runs) * smoothstep(0.12, 0.6, worn) * (1.0 - eaten) * (family == METAL_ALUMINIUM ? 0.25 : 1.0);
    m.Albedo = lerp(m.Albedo, m.Albedo * float3(0.62, 0.4, 0.25) + float3(0.022, 0.007, 0.0), drip * 0.6);
    m.Metallic *= 1.0 - drip * 0.7;

    // Crasse : au pied et par voiles.
    float grime = saturate(foot * 0.55 + smoothstep(0.55, 0.2, large) * 0.35);
    m.Albedo *= lerp(1.0, 0.55, grime);
    float bump = family == METAL_PAINTED ? lerp(0.55 * flakes, 1.25, eaten) : family == METAL_BARE ? lerp(0.55, 1.25, eaten) : lerp(0.2, 1.1, eaten);
    m.Normal = MatTiltNormal(f, clamp(t.Tilt * bump, -0.9, 0.9), 1.0);
    // Une tôle n'est jamais plane : une main de large, elle ondule, et les reflets avec elle.
    if (WallLite < 0.5)
    {
        m.Normal = MatLayerNormal(m.Normal, f, MatSlide(f.P, grad, 1.7, salt).rg, 0.07);
    }

    // Sous la pluie : la rouille boit, la peinture et le zinc perlent ; sur une face verticale, l'eau fraîche ruisselle.
    if (abs(f.N.y) < 0.35)
    {
        MatFreshWater(m, world, porous);
    }
    else
    {
        MatDampen(m, Weather.y * lerp(0.55, 0.9, porous), porous, lerp(0.16, 0.42, porous));
    }

    return m;
}

// Le même métal pour les modules qui n'en connaissent que l'âge et la peinture (paint.a = 0 : sans peinture, donc zingué).
VilleMaterial MatRustedMetal(float3 world, float3 n, float seed, float age, float4 paint)
{
    return MatMetal(world, n, seed, paint.a > 0.5 ? METAL_PAINTED : METAL_GALVANIZED, saturate(age + 0.25), paint.rgb, 50.0, 0.0);
}

// ---------------------------------------------------------------------------------------------------------------
// Les rideaux de fer.
// ---------------------------------------------------------------------------------------------------------------

// Une lame de la photo : hauteur (m) et place de son creux, mesurées dessus.
static const float ShutterSlat = 1.8 / 23.0;

// Profil d'une lame, 0 sur la nervure, 1 au fond : celui de la photo.
float MatShutterProfile(float y)
{
    float s = frac(-y / ShutterSlat);
    return 1.0 - smoothstep(0.34, 0.46, s) * smoothstep(0.84, 0.72, s);
}

// Décalage d'un morceau de la photo, ramené à un nombre entier de lames.
float2 MatShutterPiece(float2 shift)
{
    return float2(shift.x, floor(shift.y / ShutterSlat + 0.5) * ShutterSlat);
}

// Rideau de fer : la photo d'un vieux rideau par morceaux posés à la lame près, repeinte à la couleur de la boutique. Cabossé, bosselé,
// plus rongé au pied et sur les bords. edge : distance aux bords du rideau (m). age : 0 à 1.
VilleMaterial MatShutter(float3 world, float3 n, float seed, float age, float3 paint, float2 edge)
{
    MatFrame f = MatMakeFrame(world, n);
    float4 grad = MatGrad(f.P);
    float pixel = sqrt(max(length(grad.xy) * length(grad.zw), 1e-12));
    float salt = MatSalt(seed);
    float2 p = f.P;
    float4 dent = MatSlide(p, grad, 2.3, salt);
    float large = MatSlide(p, grad, 2.1, salt * 1.9).a;

    // Les lames ont pris des coups : elles ondulent de quelques millimètres, plus bas qu'un genou surtout.
    float hit = smoothstep(1.5, 0.2, world.y);
    p.y += (dent.a - 0.5) * lerp(0.007, 0.018, hit) + sin(p.x * 1.3 + salt) * 0.002;
    float shadow = 1.0;
#if !defined(MAUS_LIGHT) && !defined(MAUS_RAYS)
    [branch]
    if (pixel < 0.012 && WallLite < 0.5)
    {
        // Le regard passe par-dessus une nervure et n'en voit pas le dessous.
        float3 v = normalize(world - CameraPos);
        float rise = dot(v, f.Up) / max(-dot(v, f.N), 0.12);
        const float depth = 0.014;
        float d = 0.0;
        float surface = MatShutterProfile(p.y) * depth;
        [loop]
        for (float i = 0.0; i < 10.0 && surface > d; i += 1.0)
        {
            d += depth * 0.1;
            surface = MatShutterProfile(p.y + rise * d) * depth;
        }

        p.y += rise * min(d, surface);
        float4 lamp = WallMainLight(world);
        float lz = dot(lamp.xyz, f.N);
        float toward = clamp(dot(lamp.xyz, f.Up) / max(lz, 0.03), -4.0, 4.0);
        float here = MatShutterProfile(p.y) * depth;
        float blocked = 0.0;
        [unroll]
        for (int k = 1; k <= 4; k++)
        {
            float up = here * k / 4.0;
            blocked = max(blocked, saturate((here - up - MatShutterProfile(p.y + toward * up) * depth) / 0.003));
        }

        shadow = 1.0 - blocked * lamp.w * step(0.03, lz) * 0.75;
    }
#endif

    // Trois morceaux de la photo, décalés d'un nombre entier de lames : les nervures se suivent d'un morceau à l'autre.
    ScanHex h = ScanHexAt(p, 1.05, seed, 0.0);
    float2 ra = MatShutterPiece(h.A - p);
    float2 rb = MatShutterPiece(h.B - p);
    float2 rc = MatShutterPiece(h.C - p);
    ScanTexel ta = ScanRead(SCAN_SHUTTERRUSTED, p + ra, grad);
    ScanTexel tb = ta;
    ScanTexel tc = ta;
    if (WallLite < 0.5)
    {
        tb = ScanRead(SCAN_SHUTTERRUSTED, p + rb, grad);
        tc = ScanRead(SCAN_SHUTTERRUSTED, p + rc, grad);
    }

    float side = min(edge.x, 0.6);
    float worn = saturate(age * 0.8 + (large - 0.5) * 0.8 * saturate(age * 1.6) + smoothstep(0.75, 0.05, world.y) * 0.4 * saturate(age + 0.3) + smoothstep(0.35, 0.0, side) * 0.2 * age);
    float3 w = h.Weight * exp2(float3(ta.Order, tb.Order, tc.Order) * lerp(-15.0, 15.0, smoothstep(0.2, 0.85, worn)));
    w /= max(w.x + w.y + w.z, 1e-6);
    float3 color = ta.Color * w.x + tb.Color * w.y + tc.Color * w.z;
    float order = dot(w, float3(ta.Order, tb.Order, tc.Order));
    order = WallLite > 0.5 ? saturate(order + lerp(-0.34, 0.39, smoothstep(0.2, 0.85, worn))) : order;
    float2 tilt = ta.Tilt * w.x + tb.Tilt * w.y + tc.Tilt * w.z;

    // La photo est bleu nuit et rouille : sa peinture prend la couleur du rideau, sa rouille reste.
    float light = Luminance(color);
    float rust = smoothstep(0.5, 0.68, order) * smoothstep(0.0, 0.25, worn);
    float chalk = saturate(0.25 + age * 0.5 + (large - 0.5) * 0.7);
    float3 coat = lerp(paint, Luminance(paint) * 0.55 + paint * 0.6, chalk * 0.7) * clamp(light / 0.032, 0.45, 1.5);
    float3 oxide = lerp(color * 2.6, float3(0.15, 0.058, 0.022) * clamp(light / 0.028, 0.4, 1.8), 0.4);

    VilleMaterial m;
    m.Albedo = lerp(coat, oxide, rust);

    // Coulures de rouille et de crasse, d'une lame à l'autre, depuis les taches et le caisson.
    float runs = MatSlide(p, grad, float2(0.47, 6.7), salt).a;
    float streak = smoothstep(0.55, 0.85, runs);
    m.Albedo = lerp(m.Albedo, m.Albedo * float3(0.62, 0.45, 0.32) + float3(0.012, 0.004, 0.0), streak * (1.0 - rust) * (0.25 + 0.55 * age));
    float soot = smoothstep(0.6, 0.25, large) * 0.4 + smoothstep(0.5, 0.0, world.y) * 0.45;
    m.Albedo *= lerp(1.0, 0.5, soot) * lerp(1.0, 0.55, smoothstep(0.03, 0.0, side));
    float profile = MatShutterProfile(p.y);
    float seen = saturate(1.6 - pixel * 3.0 / ShutterSlat);
    m.Albedo *= lerp(1.0, shadow, seen) * lerp(1.0, lerp(1.06, 0.72, profile), seen);
    m.Roughness = lerp(lerp(0.34, 0.6, chalk), 0.85, rust);
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    m.Wet = 0.0;
    m.Normal = MatTiltNormal(f, clamp(tilt * 1.15, -0.9, 0.9), lerp(0.35, 1.0, seen));
    // Bosses : larges et molles, plus fortes au pied ; quelques-unes franches, comme d'un pare-chocs.
    m.Normal = MatLayerNormal(m.Normal, f, dent.rg, lerp(0.12, 0.3, hit));
    float2 kick = MatSlide(p, grad, 1.1, salt * 2.7).rg;
    m.Normal = MatLayerNormal(m.Normal, f, kick, 0.2 * hit * saturate(age * 1.5));
    MatFreshWater(m, world, lerp(0.12, 0.8, rust));
    return m;
}

// Toile d'un store, mouillée : unie ou rayée, passée en haut, noircie où l'eau s'arrête, piquée de moisi. v : 0 au mur, 1 au bord, puis le
// lambrequin ; plus de 1,5 dessous. age : 0 à 1.
VilleMaterial MatCanvas(float3 world, float3 n, float seed, float age, float3 dye, float v)
{
    bool under = v > 1.4;
    v = under ? v - 1.5 : v;
    MatFrame f = MatMakeFrame(world, abs(n.y) > 0.35 ? normalize(float3(n.x, 0.0, n.z)) : n);
    float4 grad = MatGrad(f.P);
    float salt = MatSalt(seed);
    float large = MatSlide(f.P, grad, 2.7, salt).a;
    float fine = MatSlide(f.P, grad, 0.37, salt * 1.3).a;
    // Ce qui coule sur la toile suit sa pente : la hauteur, étirée.
    float runs = MatSlide(float2(f.P.x, v), grad, float2(0.41, 3.1), salt * 0.7).a;

    VilleMaterial m;
    float bands = frac(f.P.x / 0.42 + 0.25);
    float cream = step(0.5, bands) * step(0.62, frac(salt * 7.7));
    float3 cloth = lerp(dye, float3(0.42, 0.39, 0.32), cream);
    // Le soleil a mangé la couleur du dessus, plus en haut qu'au bord.
    cloth = lerp(cloth, Luminance(cloth) * 0.7 + cloth * 0.45 + 0.02, saturate((0.35 + 0.5 * age) * (1.0 - 0.6 * v) + (large - 0.5)) * (under ? 0.0 : 0.75));
    float grime = saturate(smoothstep(0.62, 1.0, v) * smoothstep(1.27, 1.0, v) * 0.55 + smoothstep(0.52, 0.75, runs) * 0.5 + smoothstep(0.16, 0.0, v) * 0.4) * lerp(0.35, 1.0, age);
    float mould = smoothstep(0.62, 0.72, fine) * smoothstep(0.45, 0.7, large) * age;
    m.Albedo = cloth * lerp(1.0, 0.36, grime) * lerp(1.0, 0.45, mould) * lerp(0.9, 1.08, fine) * (under ? 0.7 : 1.0);
    m.Roughness = 0.8;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    m.Wet = 0.0;
    // Plis : larges, tirés d'un bras à l'autre.
    m.Normal = MatLayerNormal(n, f, MatSlide(f.P, grad, float2(1.3, 0.7), salt * 2.1).rg, under ? 0.12 : 0.22);
    if (under)
    {
        MatDampen(m, Weather.y * 0.35 * smoothstep(0.4, 0.75, large + grime * 0.3), 0.8, 0.5);
    }
    else
    {
        // La pluie glisse dessus en nappe et goutte au bord.
        MatDampen(m, Weather.y * 0.9, 0.5, lerp(0.34, 0.16, smoothstep(0.45, 0.65, runs)));
        m.Wet = Weather.y * lerp(0.3, 0.6, smoothstep(0.45, 0.65, runs));
    }

    return m;
}

// Profondeur d'une lame de tôle (m) : bombée, avec un pli creux et étroit entre deux lames. coordinate et period : mètres.
float MatSlatDepth(float coordinate, float period, float amplitude)
{
    return amplitude * (1.0 - sqrt(max(sin(PI * frac(coordinate / period)), 0.0)));
}

// Tôle ondulée : relief calculé, sans géométrie, par parallaxe le long des ondes (vue d'en dessous, une lame cache le pli de la
// suivante) et ombre propre vers le lampadaire le plus proche. coordinate : mètres dans le sens des ondes ; period : mètres ;
// steep : pente la plus forte des flancs.
void MatCorrugate(inout VilleMaterial m, MatFrame f, float coordinate, float period, float steep, bool acrossUp)
{
    float3 axis = acrossUp ? f.Up : f.Along;
    float pixel = max(MatWidth(coordinate, 1.0), 1e-5);
    float visible = saturate(1.5 - pixel / period * 3.0);
    float amplitude = period * steep * 0.22;
    float c = coordinate;
    float shadow = 1.0;
#if !defined(MAUS_LIGHT) && !defined(MAUS_RAYS)
    [branch]
    if (visible > 0.0 && CameraPos.y > 0.0)
    {
        float3 v = normalize(f.World - CameraPos);
        float along = dot(v, axis) / max(-dot(v, f.N), 0.07);
        float spanned = amplitude * abs(along) / pixel;
        float steps = clamp(ceil(spanned * 2.0), 6.0, 24.0);
        float stepDepth = amplitude / steps;
        float d = 0.0;
        float surface = MatSlatDepth(c, period, amplitude);
        float prevC = c;
        float prevGap = surface;
        [loop]
        for (float i = 0.0; i < steps && surface > d; i += 1.0)
        {
            prevC = c;
            prevGap = surface - d;
            c += along * stepDepth;
            d += stepDepth;
            surface = MatSlatDepth(c, period, amplitude);
        }

        float gap = surface - d;
        c = lerp(prevC, c, saturate(prevGap / max(prevGap - gap, 1e-6)));
        c = lerp(coordinate, c, saturate(spanned - 0.3));

        float4 light = WallMainLight(f.World);
        float lz = dot(light.xyz, f.N);
        float depth = MatSlatDepth(c, period, amplitude);
        [branch]
        if (lz > 0.03 && light.w > 0.0 && depth > amplitude * 0.05)
        {
            float toward = clamp(dot(light.xyz, axis) / lz, -6.0, 6.0);
            float blocked = 0.0;
            [unroll]
            for (int s = 1; s <= 6; s++)
            {
                float rise = depth * s / 6.0;
                blocked = max(blocked, saturate((depth - rise - MatSlatDepth(c + toward * rise, period, amplitude)) / (amplitude * 0.15)));
            }

            shadow = 1.0 - blocked * light.w * 0.85;
        }
    }
#endif
    float e = max(pixel, period * 0.02);
    float slope = (MatSlatDepth(c + e, period, amplitude) - MatSlatDepth(c - e, period, amplitude)) / (2.0 * e);
    m.Normal = normalize(m.Normal + axis * clamp(slope, -1.5, 1.5) * visible);
    float groove = saturate(MatSlatDepth(c, period, amplitude) / amplitude);
    // Le pli garde la saleté et l'ombre ; une lame lointaine ne garde que sa teinte moyenne.
    m.Albedo *= lerp(0.88, lerp(1.0, 0.55, groove * groove) * lerp(1.0, shadow, 0.7), visible);
}

#endif
