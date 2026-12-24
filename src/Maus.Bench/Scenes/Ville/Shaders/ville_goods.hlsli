// Benchmark MAUS, ville : le bois, le plastique, et ce que les gens collent sur ce qui tient debout. Inclus par ville_kit.hlsli.
//
// Rien de neuf dehors : le bois grise et se fend dans son fil, le plastique blanchit et se raye, et tout ce qui passe à portée de main porte
// des restes d'autocollants. Comme dans le reste de la bibliothèque, toutes les lectures passent par MatGrad : un rayon peut les appeler.
#ifndef MAUS_VILLE_GOODS_HLSLI
#define MAUS_VILLE_GOODS_HLSLI

float GoodsPixel(float4 grad)
{
    return sqrt(max(length(grad.xy) * length(grad.zw), 1e-12));
}

// Bois d'une planche. uv : mètres, v le long du fil. Le fil ondule et contourne un nœud de loin en loin. age : 0 verni, 1 laissé dehors des années.
VilleMaterial MatWood(float2 uv, float3 world, float3 n, float seed, float3 tint, float age)
{
    float4 grad = MatGrad(uv);
    float salt = MatSalt(seed);
    float seen = saturate(1.5 - GoodsPixel(grad) / 0.004);
    float broad = MatSlide(uv, grad, float2(0.37, 3.1), salt).a;

    // Un nœud par place de 19 cm sur 61, une fois sur trois : le fil s'écarte autour.
    const float2 place = float2(0.19, 0.61);
    float2 at = uv / place + salt * 0.37;
    float3 h = Hash33(float3(floor(at), 5.0));
    float2 k = (frac(at) - 0.25 - 0.5 * h.xy) * place;
    float there = step(0.66, h.z);
    float knot = there * exp(-dot(k / float2(0.011, 0.02), k / float2(0.011, 0.02)));
    float around = there * exp(-dot(k / float2(0.03, 0.09), k / float2(0.03, 0.09)));
    float2 p = uv + float2((broad - 0.5) * 0.05 - around * 0.018 * (k.x < 0.0 ? -1.0 : 1.0), 0.0);

    float4 vein = MatSlide(p, grad, float2(0.13, 2.7), salt * 1.3);
    float fibre = MatSlide(p, grad, float2(0.043, 1.3), salt * 0.7).a;
    float split = smoothstep(0.72, 0.78, MatSlide(p, grad, float2(0.23, 5.3), salt * 2.1).a) * saturate(age * 1.4 - 0.2) * seen;

    float3 color = tint * lerp(1.0, lerp(0.55, 1.45, vein.a) * lerp(0.82, 1.18, fibre), seen);
    color = lerp(color, tint * float3(0.36, 0.26, 0.18), knot * seen);
    // Le soleil et la pluie mangent la couleur : un gris un peu chaud, par plages.
    float grey = saturate(age * (0.5 + 1.2 * (broad - 0.35)));
    color = lerp(color, Luminance(color) * float3(1.16, 1.12, 1.03) + 0.01, grey * 0.85);
    color *= lerp(1.0, 0.25, split);
    color *= lerp(1.0, 0.5, smoothstep(0.35, 0.0, world.y - 0.14) * 0.8 * age);

    MatFrame f = MatMakeFrame(world, n);
    VilleMaterial m;
    m.Albedo = color;
    m.Roughness = lerp(0.5, 0.85, saturate(age + 0.3 * grey));
    m.Normal = MatLayerNormal(n, f, vein.rg, 0.3 * seen);
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatRainOnTop(m, world, lerp(0.35, 0.8, age));
    return m;
}

// Plastique d'un casier, d'un bac, d'un cône, d'un capot : blanchi par le soleil, rayé par ce qu'on y traîne, gris de crasse dans le bas.
// edge : distance à l'arête la plus proche (m, 50 sans). age : 0 neuf.
VilleMaterial MatPlastic(float3 world, float3 n, float seed, float3 color, float age, float edge)
{
    float4 grad;
    MatFrame f = MatObjectFrame(world, n, grad);
    float salt = MatSalt(seed);
    float seen = saturate(1.6 - GoodsPixel(grad) / 0.003);
    float4 broad = MatSlide(f.P, grad, 1.1, salt);
    float fine = MatSlide(f.P, grad, 0.23, salt * 1.7).a;

    float faded = saturate(age * 0.8 + (broad.a - 0.5) * 0.9);
    float3 c = lerp(color, Luminance(color) * 0.6 + color * 0.58 + 0.012, faded * 0.65);
    // Rayures plus claires que la teinte, couchées et debout, là où ça frotte.
    float scratch = max(smoothstep(0.66, 0.76, MatSlide(f.P, grad, float2(2.9, 0.11), salt * 2.3).a), smoothstep(0.68, 0.78, MatSlide(f.P, grad, float2(0.09, 2.3), salt * 3.1).a));
    scratch *= seen * saturate(age * 1.7) * smoothstep(0.35, 0.6, fine);
    scratch = max(scratch, smoothstep(0.004, 0.0005, edge + (fine - 0.5) * 0.004) * saturate(age * 1.4) * 0.8);
    c = lerp(c, c * 1.35 + 0.02, scratch * 0.75);
    float low = smoothstep(0.45, 0.02, world.y - 0.14 + (fine - 0.5) * 0.25);
    float grime = saturate(low * 0.75 + smoothstep(0.55, 0.28, broad.a) * 0.55) * lerp(0.3, 1.0, age);
    c = lerp(c, Luminance(c) * float3(0.52, 0.48, 0.42) + 0.003, grime * 0.65);

    VilleMaterial m;
    m.Albedo = c * lerp(0.9, 1.08, fine);
    m.Roughness = lerp(0.3, 0.62, saturate(faded * 0.6 + grime * 0.6 + scratch * 0.4));
    m.Normal = MatLayerNormal(n, f, broad.rg, 0.05);
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatRainOnTop(m, world, 0.05 + 0.25 * grime);
    return m;
}

// Couleurs des autocollants : blanc cassé, jaune, rouge, bleu, noir, vert.
static const float3 GoodsInks[6] =
{
    float3(0.52, 0.5, 0.44), float3(0.5, 0.36, 0.05), float3(0.36, 0.045, 0.035), float3(0.05, 0.12, 0.3), float3(0.025, 0.025, 0.028), float3(0.05, 0.2, 0.1),
};

// Autocollants, étiquettes, bouts de ruban : collés les uns sur les autres à hauteur de main, délavés, déchirés, souvent réduits à la colle où
// la poussière s'est prise. Des aplats, des bandes, un rond : jamais un mot. q : mètres (autour de la pièce, au-dessus du sol) ; share : part des
// places prises.
void MatStickers(inout VilleMaterial m, float2 q, float seed, float share)
{
    float4 grad = MatGrad(q);
    float pixel = max(GoodsPixel(grad), 1e-5);
    [branch]
    if (pixel < 0.012 && q.y > 0.5 && q.y < 2.4)
    {
        const float2 cell = float2(0.145, 0.185);
        float4 wear = MatConcreteGrad(q / 0.31 + seed * 0.013, grad, 1.0 / 0.31);
        float hand = share * smoothstep(0.55, 1.15, q.y) * smoothstep(2.35, 1.9, q.y);
        float seen = saturate(2.0 - pixel / 0.006);
        [unroll]
        for (int layer = 0; layer < 2; layer++)
        {
            float2 at = q / cell + float2(0.37, 0.61) * layer + frac(seed * 0.0137);
            float2 id = floor(at);
            float3 h = Hash33(float3(id, seed + layer * 7.0));
            float3 g = Hash33(float3(id, seed + layer * 7.0 + 3.0));
            float2 lean;
            sincos((h.y - 0.5) * 0.45, lean.x, lean.y);
            float2 c = (frac(at) - 0.5) * cell;
            c = float2(c.x * lean.y - c.y * lean.x, c.x * lean.x + c.y * lean.y);
            float2 size = lerp(float2(0.02, 0.015), float2(0.054, 0.06), g.xy);
            bool disc = g.z > 0.78;
            float d = disc ? length(c) - size.x : max(abs(c.x) - size.x, abs(c.y) - size.y);
            float inside = saturate(0.5 - d / pixel) * step(h.x, hand) * seen;

            // Ce qui en reste : le papier, sa bourre blanche au bord des déchirures, puis la colle seule. Un coin part d'abord.
            float gone = frac(g.z * 5.3) * 1.15 - 0.25;
            float torn = wear.a * 0.8 + 0.35 * dot(c / size, float2(lean.y, -lean.x)) * (h.z - 0.3) + 0.12;
            float paper = smoothstep(gone, gone + 0.03, torn);
            float pulp = smoothstep(gone - 0.09, gone - 0.05, torn) * (1.0 - paper);

            int pick = (int)(h.z * 5.999);
            float3 ink = GoodsInks[pick];
            float mark = disc ? step(length(c), size.x * 0.55) : step(abs(c.y - size.y * (g.x - 0.5)), size.y * lerp(0.12, 0.4, g.y));
            ink = lerp(ink, GoodsInks[pick == 0 ? 2 : 0], mark * step(0.35, frac(h.z * 17.0)));
            ink = lerp(ink, Luminance(ink) * 0.8 + ink * 0.35 + 0.03, 0.55) * lerp(0.6, 1.1, wear.b);
            float3 left = lerp(lerp(m.Albedo, float3(0.075, 0.07, 0.06), 0.6 * smoothstep(0.35, 0.6, wear.a)), float3(0.36, 0.34, 0.3) * lerp(0.7, 1.05, wear.a), pulp);
            left = lerp(left, ink, paper);
            m.Albedo = lerp(m.Albedo, left, inside);
            m.Metallic *= 1.0 - inside * max(paper, pulp);
            m.Roughness = lerp(m.Roughness, max(m.Roughness, 0.42), inside * max(paper, pulp));
        }
    }
}

#endif
