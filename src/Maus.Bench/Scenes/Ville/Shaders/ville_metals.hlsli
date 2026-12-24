// Benchmark MAUS, ville : le métal peint, nu ou rouillé, et la tôle ondulée. Inclus par ville_materials.hlsli.
#ifndef MAUS_VILLE_METALS_HLSLI
#define MAUS_VILLE_METALS_HLSLI

// ---------------------------------------------------------------------------------------------------------------
// Le métal.
// ---------------------------------------------------------------------------------------------------------------

// Métal rouillé. age : 0 = presque neuf, 1 = tout rouillé. paint : albédo de la peinture, a = 0 pour de l'acier nu sans peinture.
// La photo montre une tôle à moitié écaillée ; son ordre d'usure (ScanWorn) fait grandir ou reculer ses taches selon l'âge.
VilleMaterial MatRustedMetal(float3 world, float3 n, float seed, float age, float4 paint)
{
    MatFrame f = MatMakeFrame(world, n);
    ScanTexel photo = ScanReadHex(SCAN_METALPEELING, f.P, MatGrad(f.P), seed, 0.0);
    float large = MatConcreteAt(f.P / 7.0 + seed * 0.71, 1.0 / 7.0).a;

    // Le niveau de rouille monte vers le bas, où l'eau reste.
    float share = saturate(age * 0.9 + (large - 0.5) * 0.5 + smoothstep(1.6, 0.0, world.y) * 0.12);
    float rust = ScanWorn(photo.Order, share, 0.05);
    float bare = ScanWorn(photo.Order, saturate(share + 0.06), 0.03) * (1.0 - rust) * 0.6;

    // Rouille : celle de la photo ; là où la photo porte encore sa peinture, la même teinte sur son grain. L'acier mis à nu autour d'une
    // tache est terni, jamais un liseré clair.
    float light = Luminance(photo.Color);
    float3 oxide = lerp(float3(0.13, 0.048, 0.02) * (0.5 + light * 2.0), photo.Color, smoothstep(0.4, 0.55, photo.Order));
    float3 steel = lerp(float3(0.56, 0.57, 0.58), float3(0.3, 0.29, 0.28), bare);

    VilleMaterial m;
    float painted = paint.a * (1.0 - rust) * (1.0 - bare);
    float3 coat = paint.rgb * lerp(1.0, clamp(light / 0.3, 0.6, 1.2), smoothstep(0.55, 0.4, photo.Order));
    m.Albedo = lerp(lerp(steel, coat, painted), oxide, rust);

    // La rouille suit l'eau : des coulures verticales et fines partent des taches et descendent sur la peinture.
    float runs = MatConcreteAt(float2(f.P.x * 0.9, f.P.y * 0.05) + seed * 0.27, 0.9).a;
    float drip = smoothstep(0.58, 0.9, runs) * saturate(age * 1.5 + 0.2) * (1.0 - rust) * (0.5 + 0.5 * large);
    m.Albedo = lerp(m.Albedo, m.Albedo * float3(0.62, 0.42, 0.28) + float3(0.03, 0.01, 0.0), drip * 0.55);
    m.Metallic = saturate(1.0 - painted - rust);
    m.Roughness = lerp(lerp(0.42 + 0.2 * large, 0.34, painted), max(photo.Rough, 0.7), rust);
    m.Normal = MatTiltNormal(f, photo.Tilt, lerp(0.5, 1.2, rust));
    m.Wet = 0.0;
    m.Emissive = 0.0;

    // Sous la pluie : la rouille boit, la peinture et l'acier perlent ; sur une face verticale, l'eau fraîche ruisselle.
    if (abs(m.Normal.y) < 0.35)
    {
        MatFreshWater(m, world, rust * 0.9);
    }
    else
    {
        MatDampen(m, Weather.y * lerp(0.55, 0.9, rust), rust * 0.9, lerp(0.22, 0.42, rust));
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
        float steps = clamp(ceil(spanned * 2.0), 6.0, 32.0);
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

        float4 light = MatMainLight(f.World);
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
