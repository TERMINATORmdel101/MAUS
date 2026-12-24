// Benchmark MAUS, ville : les murs (briques, béton, enduit, carrelage) et leur relief. Inclus par ville_materials.hlsli.
#ifndef MAUS_VILLE_WALLS_HLSLI
#define MAUS_VILLE_WALLS_HLSLI

// La photo de briques d'un immeuble, tirée une fois pour toutes : SCAN_BRICKBROKEN à SCAN_BRICKPATCHED.
int MatBrickScan(float seed)
{
    return (int)min(floor(frac(seed * 0.7549 + 0.13) * 5.0), 4.0);
}

// Briques : la hauteur de la photo. k.xy = décalage (m), k.z = numéro de la photo, k.w = profondeur du relief (m).
float MatBrickDepth(float2 p, float pixel, float4 k)
{
    return (1.0 - ScanHeight((int)k.z, p + k.xy, pixel)) * k.w;
}

// Fissures en creux d'un mur : uv de MatCrackMap pour le béton et l'enduit, la même que leur teinte.
float2 MatWallCrackUV(float2 p, float4 k)
{
    return p / 9.0 + k.xy * 0.5 + 0.17;
}

// Béton ou enduit : pores et piqûres, fissures en creux. k.xy = décalage, k.z = taille de la texture (m), k.w = part des fissures.
float MatWallDepth(float2 p, float pixel, float4 k)
{
    float h = MatConcreteMap.SampleLevel(AnisoWrap, p / k.z + k.xy, MatLodFor(pixel, k.z / 1024.0)).b;
    float depth = (1.0 - h) * 0.0035;
    if (k.w > 0.0)
    {
        float4 c = MatCrackMap.SampleLevel(AnisoWrap, MatWallCrackUV(p, k), MatLodFor(pixel, 9.0 / 2048.0));
        float open = (1.0 - c.g) * MatCrackRange;
        float width = max(0.0012 + 0.0025 * c.b, pixel * 0.5);
        float fine = (1.0 - c.r) * MatCrackRange;
        depth += k.w * (saturate(1.0 - open / width) * step(0.001, c.g) * 0.006 + saturate(1.0 - fine / max(0.0007, pixel * 0.5)) * 0.0015);
    }

    return depth;
}

// Carrelage : joints creusés, carreaux bombés sur leur bord, chacun un peu de travers. k.z = tirage.
float MatTileDepth(float2 p, float pixel, float4 k)
{
    float2 q = float2(p.x / 0.2, p.y / 0.065);
    q.x += fmod(floor(q.y), 2.0) * 0.5;
    float2 cell = floor(q);
    float2 c = frac(q) - 0.5;
    float edge = min((0.5 - abs(c.x)) * 0.2, (0.5 - abs(c.y)) * 0.065);
    float3 h = Hash33(float3(cell, k.z));
    float joint = 1.0 - smoothstep(0.0012, 0.003 + pixel, edge);
    float pillow = 1.0 - smoothstep(0.0, 0.008 + pixel, edge);
    return joint * 0.0024 + pillow * pillow * 0.0008 + 0.0006 + dot(c, h.xy - 0.5) * 0.0012 + h.z * 0.0004;
}

// Le relief d'un mur, d'après son genre (RELIEF_KIND_, de 0 à 9).
float MatWallRelief(int kind, float2 p, float pixel, float4 k)
{
    if (kind == RELIEF_KIND_BRICK)
    {
        return MatBrickDepth(p, pixel, k);
    }
    else if (kind == RELIEF_KIND_TILE)
    {
        return MatTileDepth(p, pixel, k);
    }

    return MatWallDepth(p, pixel, k);
}

// ---------------------------------------------------------------------------------------------------------------
// Les murs.
// ---------------------------------------------------------------------------------------------------------------

// Briques. seed : un tirage par immeuble (photo, cuisson, décalage) ; top : hauteur du mur ; dirt : saleté, 0 à 1.
VilleMaterial MatBrick(float3 world, float3 n, float seed, float top, float dirt)
{
    MatFrame f = MatMakeFrame(world, n);
    int scan = MatBrickScan(seed);
    float4 grad = MatGrad(f.P);
    float2 offset = frac(seed * float2(0.1371, 0.0719)) * ScanSize[scan];
    MatRelief relief = MatParallax(RELIEF_KIND_BRICK, f, world, ScanDepth[scan], float4(offset, scan, ScanDepth[scan]), 1.0);
    MatApplyRelief(f, world, relief);
    ScanTexel photo = ScanRead(scan, f.P + offset, grad);
    float large = MatConcreteAt(f.P / 23.0 + seed * 0.37, 1.0 / 23.0).a;
    float tone = frac(seed * 0.618034);
    float hollow = smoothstep(0.35, 0.05, photo.Order);

    // Chaque immeuble a sa cuisson : la même photo, plus sombre ou plus claire, plus rouge ou plus grise.
    float3 brick = lerp(photo.Color, Luminance(photo.Color) * float3(1.12, 0.97, 0.86), 0.45 * frac(seed * 0.4142)) * lerp(0.5, 0.95, tone);

    // Salpêtre du bas du mur vers le haut ; suie de la ville, plus forte dans les grandes taches, vers le haut et dans les creux.
    float salt = smoothstep(2.4, 0.25, world.y) * smoothstep(0.45, 0.8, large);
    brick = lerp(brick, float3(0.36, 0.35, 0.33), salt * 0.22);
    float soot = saturate(dirt * (0.55 + 0.6 * (1.0 - large)) + smoothstep(top * 0.4, top, world.y) * 0.25 + hollow * 0.3);
    brick = lerp(brick, Luminance(brick) * float3(1.05, 0.95, 0.88), soot * 0.45);

    VilleMaterial m;
    m.Albedo = brick * lerp(0.6, 1.1, large) * lerp(1.0, 0.5, soot);
    m.Roughness = photo.Rough;
    m.Normal = MatReliefNormal(f, relief, MatTiltNormal(f, photo.Tilt, 1.0));
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteAt(f.P / 9.0 + seed * 0.41, 1.0 / 9.0).rg, 0.05);
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, ScanDepth[scan] * 0.7, 1.0);
    MatRainOnFace(m, f, world, top, seed, 0.9, dirt);
    return m;
}

// Béton taché. Reprises de coulée horizontales tous les 1,2 m environ, taches de rouille et d'eau.
VilleMaterial MatConcrete(float3 world, float3 n, float seed, float top, float dirt)
{
    MatFrame f = MatMakeFrame(world, n);
    float2 offset = frac(seed * 0.0931) * float2(3.0, 7.0);
    float large = MatConcreteAt(f.P / 17.0 + seed * 0.53, 1.0 / 17.0).a;
    float4 k = float4(offset, MatConcreteTile, smoothstep(0.55, 0.75, large));
    MatRelief relief = MatParallax(RELIEF_KIND_WALL, f, world, 0.009, k, 1.0);
    MatApplyRelief(f, world, relief);
    float2 uv = f.P / MatConcreteTile + offset;
    float4 tile = MatConcreteAt(uv, 1.0 / MatConcreteTile);
    float tone = frac(seed * 0.381966);
    float4 cracks = MatCrackAt(MatWallCrackUV(f.P, k), 1.0 / 9.0);
    float crack = MatLine((1.0 - cracks.g) * MatCrackRange, 0.0012 + 0.0025 * cracks.b) * step(0.001, cracks.g) * k.w;

    float lift = abs(frac(f.P.y / 1.2 + seed * 0.11) - 0.5) * 1.2;
    float blur = max(MatWidth(f.P.y, 1.0), 0.001);
    float pour = smoothstep(0.6 - 0.008 - blur, 0.6 - 0.003 + blur, lift);

    float3 base = lerp(float3(0.29, 0.285, 0.27), float3(0.37, 0.36, 0.335), tone);
    float mottled = lerp(0.68, 1.08, tile.a) * lerp(0.6, 1.08, large);

    VilleMaterial m;
    m.Albedo = base * mottled * lerp(1.0, 0.52, pour) * lerp(1.0, 0.6, dirt * saturate(1.0 - large));
    m.Albedo = lerp(m.Albedo, m.Albedo * 0.4, crack);
    m.Roughness = lerp(0.86, 0.94, tile.a);
    m.Normal = MatReliefNormal(f, relief, MatDetailNormal(f, tile.rg, 1.0));
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteAt(f.P / 0.7 + seed * 0.23, 1.0 / 0.7).rg, 0.35 * MatFineSeen(relief.Pixel, 0.0015));
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteAt(f.P / 7.0 + seed * 0.37, 1.0 / 7.0).rg, 0.04);
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.005, 1.0);
    MatRainOnFace(m, f, world, top, seed, 0.9, dirt);
    return m;
}

// Enduit peint, sans reprises de coulée : grain fin à la taloche, reprises d'enduit plus claires ou plus grises, faïençage par endroits,
// peinture passée vers le bas. tint : teinte de l'enduit (VilleBuildings, StuccoTints).
VilleMaterial MatPlaster(float3 world, float3 n, float seed, float top, float dirt, float3 tint)
{
    MatFrame f = MatMakeFrame(world, n);
    float2 offset = frac(seed * 0.0731) * float2(5.0, 3.0);
    float large = MatConcreteAt(f.P / 13.0 + seed * 0.29, 1.0 / 13.0).a;
    float4 k = float4(offset, 1.9, smoothstep(0.6, 0.78, large));
    MatRelief relief = MatParallax(RELIEF_KIND_WALL, f, world, 0.008, k, 1.0);
    MatApplyRelief(f, world, relief);
    float4 tile = MatConcreteAt(f.P / 1.9 + offset, 1.0 / 1.9);
    float repair = MatConcreteAt(f.P * float2(0.21, 0.33) + seed * 0.61, 0.33).a;
    float4 cracks = MatCrackAt(MatWallCrackUV(f.P, k), 1.0 / 9.0);
    float tone = frac(seed * 0.381966);

    float3 base = tint * lerp(0.36, 0.46, tone);
    float patchy = smoothstep(0.62, 0.66, repair);
    float3 patched = lerp(base * 1.08, Luminance(base).xxx * 0.95, 0.35);
    float faded = smoothstep(4.0, 0.5, world.y) * 0.25;

    VilleMaterial m;
    m.Albedo = lerp(base, patched, patchy) * lerp(0.82, 1.06, tile.a) * lerp(0.74, 1.08, large);
    m.Albedo = lerp(m.Albedo, Luminance(m.Albedo).xxx * 0.9, faded);
    m.Albedo *= lerp(1.0, 0.62, dirt * saturate(1.0 - large));
    float craze = MatLine((1.0 - cracks.r) * MatCrackRange, 0.0009 + 0.0012 * cracks.a) * k.w;
    float split = MatLine((1.0 - cracks.g) * MatCrackRange, 0.0012 + 0.0025 * cracks.b) * step(0.001, cracks.g) * k.w;
    m.Albedo = lerp(m.Albedo, m.Albedo * 0.45, max(craze, split));
    m.Roughness = lerp(0.84, 0.93, tile.a);
    m.Normal = MatReliefNormal(f, relief, MatDetailNormal(f, tile.rg, lerp(0.55, 0.8, patchy)));
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteAt(f.P / 0.6 + seed * 0.13, 1.0 / 0.6).rg, 0.3 * MatFineSeen(relief.Pixel, 0.0012));
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteAt(f.P / 6.0 + seed * 0.53, 1.0 / 6.0).rg, 0.045);
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.004, 1.0);
    MatRainOnFace(m, f, world, top, seed, 0.85, dirt);
    return m;
}

// Carrelage de façade émaillé : carreaux de 20 × 6,5 cm en quinconce, chacun d'une teinte un peu à lui, quelques-uns remplacés ou
// ternis ; émail lisse, joints rugueux et poreux qui boivent la pluie. tint : teinte du carrelage (VilleBuildings, TileTints). Les joints
// s'effacent quand ils deviennent plus fins qu'un pixel.
VilleMaterial MatTile(float3 world, float3 n, float seed, float top, float dirt, float3 tint)
{
    MatFrame f = MatMakeFrame(world, n);
    MatRelief relief = MatParallax(RELIEF_KIND_TILE, f, world, 0.004, float4(0.0, 0.0, seed, 0.0), 1.0);
    MatApplyRelief(f, world, relief);
    float large = MatConcreteAt(f.P / 11.0 + seed * 0.43, 1.0 / 11.0).a;
    float2 q = float2(f.P.x / 0.2, f.P.y / 0.065);
    q.x += fmod(floor(q.y), 2.0) * 0.5;
    float2 cell = floor(q);
    float2 c = abs(frac(q) - 0.5);
    float2 fw = max(MatWidth(q, float2(1.0 / 0.2, 1.0 / 0.065)), 1e-4);
    float visible = saturate(1.5 - max(fw.x, fw.y) * 4.0);
    float joint = max(smoothstep(0.43 - fw.x, 0.47 + fw.x, c.x), smoothstep(0.38 - fw.y, 0.46 + fw.y, c.y)) * visible;
    float3 h = Hash33(float3(cell, seed));
    float replaced = step(0.985, h.z);

    float3 glaze = tint * lerp(0.86, 1.1, h.x) * lerp(0.8, 1.05, large);
    glaze = lerp(glaze, Luminance(glaze) * float3(1.0, 0.98, 0.95) * 0.9, replaced * 0.6);
    float3 grout = lerp(float3(0.24, 0.235, 0.22), tint * 0.5, 0.3) * lerp(0.7, 1.0, large);

    VilleMaterial m;
    m.Albedo = lerp(glaze, grout, joint * 0.7) * lerp(1.0, 0.8, dirt * saturate(1.0 - large));
    m.Roughness = lerp(lerp(0.2, 0.34, h.y) + replaced * 0.2, 0.85, joint);
    m.Normal = MatReliefNormal(f, relief, normalize(f.N + (f.Along * (h.x - 0.5) + f.Up * (h.y - 0.5)) * 0.03 * visible));
    // L'émail n'est jamais plan : une ondulation douce, qui fait onduler les reflets d'un carreau à l'autre.
    m.Normal = MatLayerNormal(m.Normal, f, MatConcreteAt(f.P / 0.9 + seed * 0.29, 1.0 / 0.9).rg, 0.06 * MatFineSeen(relief.Pixel, 0.003));
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, 0.0028, 0.8);
    MatRainOnFace(m, f, world, top, seed, lerp(0.15, 0.9, joint), dirt);
    return m;
}

// Traînée de rouille sur le support, sous une pièce de métal. below : mètres sous la pièce ; across : mètres en travers, depuis son axe.
void MatRustStain(inout VilleMaterial m, float across, float below, float halfWidth, float reach, float seed)
{
    if (below < 0.0 || below > reach)
    {
        return;
    }

    float noise = MatConcreteMap.SampleLevel(AnisoWrap, float2(across * 1.3 + seed, below * 0.1), 2.0).a;
    float width = halfWidth * lerp(0.5, 1.0, noise);
    float stain = smoothstep(width, width * 0.2, abs(across)) * smoothstep(reach, reach * 0.15, below) * lerp(0.35, 0.8, noise);
    m.Albedo = lerp(m.Albedo, m.Albedo * float3(0.8, 0.52, 0.32) + float3(0.04, 0.012, 0.0), stain);
}

#endif
