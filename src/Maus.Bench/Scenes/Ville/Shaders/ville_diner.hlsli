// Benchmark MAUS, ville : la salle d'un petit restaurant, vue de la rue à travers sa vitrine. Inclus par ville_buildings.hlsl.
//
// La lumière vient des lampes basses au-dessus des tables, pas d'un plafond uniforme : des flaques chaudes sur le lambris, des coins qui
// restent bruns, et le blanc froid de la cuisine dans le passe-plat. Aucune dérivée ici : la taille du pixel est donnée, tout peut se brancher.
#ifndef MAUS_VILLE_DINER_HLSLI
#define MAUS_VILLE_DINER_HLSLI

// Bord d'une forme d'après sa distance (m, positive dedans), adouci sur un pixel.
float DinerEdge(float d, float blur)
{
    return saturate(d / blur + 0.5);
}

float DinerBox(float2 p, float2 lo, float2 hi, float blur)
{
    float2 d = min(p - lo, hi - p);
    return DinerEdge(min(d.x, d.y), blur);
}

// Mur : un lambris de planches sous une cimaise, un enduit que la cuisine a jauni, puis tous les 1,3 m un cadre, des bandes de papier où les
// plats du jour sont peints au pinceau (des taches, rien qui se lise) ou une étagère de bouteilles.
float3 DinerWall(float along, float rise, float seed, float blur)
{
    float plank = along / 0.12;
    float3 h = Hash33(float3(floor(plank), seed, 1.0));
    float seam = DinerEdge(0.004 - (0.5 - abs(frac(plank) - 0.5)) * 0.12, max(blur, 0.003)) * saturate(0.02 / blur);
    float grain = ValueNoise(float3(along * 45.0, rise * 3.0, seed));
    float3 wood = float3(0.21, 0.11, 0.052) * lerp(0.6, 1.25, h.x) * lerp(0.8, 1.15, grain) * (1.0 - 0.65 * seam);
    float smoke = ValueNoise(float3(along * 1.7, rise * 1.3, seed + 2.0));
    float3 plaster = float3(0.46, 0.355, 0.22) * lerp(0.62, 1.1, smoke) * lerp(1.0, 0.5, smoothstep(1.9, 2.9, rise));
    float3 c = lerp(wood, plaster, DinerEdge(rise - 1.08, blur));
    c = lerp(c, float3(0.1, 0.05, 0.025), DinerEdge(0.025 - abs(rise - 1.1), blur));

    float slot = along / 1.3 + frac(seed * 0.071);
    float3 k = Hash33(float3(floor(slot), seed, 9.0));
    float x = (frac(slot) - 0.5) * 1.3;
    if (k.x < 0.3)
    {
        float2 reach = float2(lerp(0.16, 0.3, k.y), lerp(0.2, 0.28, k.z));
        float2 q = float2(x, rise - 1.72);
        float d = min(reach.x - abs(q.x), reach.y - abs(q.y));
        float2 uv = q / reach;
        float3 a = 0.5 + 0.5 * cos(TAU * (k.y + float3(0.0, 0.33, 0.67)));
        float3 b = 0.5 + 0.5 * cos(TAU * (k.z + float3(0.1, 0.38, 0.62)));
        // Trente ans de fumée et de néon : la couleur s'en est allée.
        float3 picture = lerp(a, b, smoothstep(-0.8, 0.9, uv.y + uv.x * (k.z - 0.5)));
        picture = lerp(Luminance(picture) * float3(1.08, 1.0, 0.8), picture, 0.3) * 0.26;
        picture = lerp(picture, float3(0.5, 0.45, 0.36), DinerEdge(0.5 * reach.x - length(q - reach * float2(k.z - 0.5, 0.2)), max(blur, 0.01)) * 0.6);
        picture = lerp(float3(0.5, 0.46, 0.38), picture, DinerEdge(d - 0.05, blur));
        c = lerp(c, lerp(float3(0.03, 0.02, 0.015), picture, DinerEdge(d - 0.02, blur)), DinerEdge(d, blur));
    }
    else if (k.x < 0.72)
    {
        float s = x / 0.135;
        float3 g = Hash33(float3(floor(s), floor(slot), seed + 4.0));
        float2 q = float2((frac(s) - 0.5) * 0.135, rise - 1.76 + 0.03 * g.x);
        float d = min(0.045 - abs(q.x + q.y * (g.y - 0.5) * 0.12), 0.17 - abs(q.y));
        float3 sheet = g.z < 0.62 ? float3(0.6, 0.54, 0.42) : (g.z < 0.8 ? float3(0.6, 0.42, 0.11) : float3(0.46, 0.1, 0.07));
        float brush = smoothstep(0.42, 0.6, ValueNoise(float3(q.x * 95.0, q.y * 60.0, g.x * 50.0 + seed))) * DinerEdge(0.022 - abs(q.x), 0.006) * DinerEdge(0.14 - abs(q.y), 0.01);
        sheet = lerp(sheet, float3(0.03, 0.025, 0.02), brush * saturate(1.5 - blur / 0.012) * 0.85);
        c = lerp(c, sheet, DinerEdge(d, blur) * step(abs(x), 0.6) * step(g.y, 0.86));
    }
    else
    {
        float s = x / 0.095;
        float3 g = Hash33(float3(floor(s), floor(slot), seed + 6.0));
        float y = rise - 1.5;
        float tall = lerp(0.2, 0.31, g.x);
        float at = (frac(s) - 0.5) * 0.095;
        float reach = lerp(0.034, 0.012, smoothstep(0.55, 0.75, y / tall));
        float3 glass = g.y < 0.4 ? float3(0.03, 0.06, 0.03) : (g.y < 0.7 ? float3(0.1, 0.05, 0.016) : float3(0.3, 0.32, 0.3));
        glass = lerp(glass, float3(0.5, 0.45, 0.36), step(abs(y / tall - 0.3), 0.14));
        glass += 0.25 * exp(-pow((at + reach * 0.4) / 0.006, 2.0));
        c *= lerp(1.0, 0.65, DinerEdge(0.16 - abs(y - 0.12), 0.1) * step(abs(x), 0.55));
        c = lerp(c, glass, DinerEdge(min(reach - abs(at), min(y, tall - y)), blur) * step(abs(x), 0.52) * step(g.z, 0.88));
        c = lerp(c, float3(0.11, 0.06, 0.03), DinerEdge(min(0.014 - abs(y + 0.014), 0.55 - abs(x)), blur));
    }

    return c;
}

// Ce que voit le regard parti de o (sur la vitre) dans la direction dir. trace : distance et numéro de la face touchée (RoomTrace) ;
// tone : lumière de la salle ; h : tirage ; blur : taille du pixel sur la vitre, puis ce qu'elle gagne par mètre de profondeur.
float3 DinerRadiance(float3 o, float3 dir, float2 trace, float halfWidth, float floorY, float ceilY, float depth, float3 tone, float3 h, float seed, float2 blur)
{
    float3 hit = o + dir * trace.x;
    float rise = hit.y - floorY;
    float pixel = max(blur.x + blur.y * hit.z, 5e-4);
    const float2 grid = float2(1.7, 1.9);
    float lampY = floorY + 1.98;

    float3 albedo;
    if (trace.y != 1.0)
    {
        albedo = DinerWall(trace.y == 0.0 ? hit.z + (dir.x > 0.0 ? 17.0 : 31.0) : hit.x + 50.0, rise, seed, pixel);
    }
    else if (dir.y < 0.0)
    {
        float plank = hit.x / 0.11;
        float cut = Hash31(float3(floor(plank), seed, 2.0));
        albedo = float3(0.15, 0.085, 0.045) * lerp(0.6, 1.2, Hash31(float3(floor(plank), floor(hit.z / 1.1 + cut), seed)));
    }
    else
    {
        albedo = lerp(float3(0.2, 0.145, 0.095), float3(0.06, 0.035, 0.02), DinerEdge(0.07 - (0.5 - abs(frac(hit.x / 0.95 + h.x) - 0.5)) * 0.95, pixel));
    }

    // La lampe la plus proche fait la lumière ; les angles de la pièce la reçoivent mal.
    float row = clamp(floor(hit.z / grid.y), 0.0, 2.0);
    float3 d = hit - float3((floor(hit.x / grid.x + h.y) + 0.5 - h.y) * grid.x, lampY, (row + 0.5) * grid.y);
    float light = 0.2 + 1.9 / (1.0 + 2.2 * dot(d, d));
    float3 gap = float3(trace.y == 0.0 ? 9.0 : halfWidth - abs(hit.x), trace.y == 1.0 ? 9.0 : min(rise, ceilY - hit.y), trace.y == 2.0 ? 9.0 : depth - hit.z);
    light *= lerp(0.5, 1.0, saturate(min(gap.x, min(gap.y, gap.z)) / 0.4));
    float3 lit = tone * 0.42;
    float3 c = albedo * lit * light;

    // Au fond, le passe-plat : le blanc froid de la cuisine, des louches pendues, des bols empilés ; un rideau court fendu au-dessus, le
    // comptoir devant.
    float open = step(0.3, h.z) * step(1.5, halfWidth);
    float at = (h.x - 0.5) * max(2.0 * halfWidth - 3.0, 0.0);
    if (open > 0.0)
    {
        if (trace.y == 2.0)
        {
            float2 q = float2(hit.x - at, rise);
            float3 kitchen = float3(0.75, 0.88, 1.0) * lerp(0.3, 0.75, saturate((q.y - 1.1) / 0.7)) * lerp(0.8, 1.1, Hash31(float3(floor(q / 0.1), seed)));
            float s = q.x / 0.12;
            float3 g = Hash33(float3(floor(s), seed, 12.0));
            float2 spoon = float2((frac(s) - 0.5) * 0.12, q.y - 1.82 + lerp(0.2, 0.42, g.x));
            float hung = max(DinerEdge(0.005 - abs(spoon.x), pixel) * step(0.0, spoon.y), DinerEdge(lerp(0.02, 0.045, g.y) - length(spoon), pixel)) * step(g.z, 0.65);
            float pile = DinerEdge(min(0.055 - abs(frac(q.x / 0.17) - 0.5) * 0.17, lerp(0.04, 0.24, Hash31(float3(floor(q.x / 0.17), seed, 13.0))) - (q.y - 1.1)), pixel);
            kitchen = lerp(kitchen, float3(0.3, 0.32, 0.33), pile * 0.8);
            c = lerp(c, kitchen * (1.0 - 0.88 * hung), DinerBox(q, float2(-0.85, 1.1), float2(0.85, 1.82), pixel));

            float fold = frac(q.x / 0.38) - 0.5;
            float slit = DinerEdge((0.5 - abs(fold)) * 0.38 - 0.012 * saturate((2.02 - q.y) / 0.2), pixel);
            float3 dye = (h.y < 0.5 ? float3(0.03, 0.05, 0.13) : float3(0.24, 0.032, 0.022)) * (0.85 + 0.3 * sin(q.x * 41.0 + h.x * 9.0));
            dye = lerp(dye, float3(0.5, 0.46, 0.38), DinerEdge(0.07 - length(float2(fold * 0.38, q.y - 1.88)), pixel) * 0.8);
            c = lerp(c, dye * lit * light * 1.6, DinerBox(q, float2(-0.95, 1.7 + 0.015 * sin(q.x * 13.0)), float2(0.95, 2.06), pixel) * slit);
        }

        float zc = depth - 1.0;
        if (zc / dir.z < trace.x)
        {
            float b = max(blur.x + blur.y * zc, 5e-4);
            float2 q = o.xy + dir.xy * (zc / dir.z) - float2(at, floorY);
            float3 front = float3(0.17, 0.085, 0.04) * lerp(0.65, 1.2, Hash31(float3(floor(q.x / 0.16), seed, 15.0))) * lerp(0.35, 1.0, saturate(q.y));
            front = lerp(front, float3(0.4, 0.24, 0.13), DinerEdge(q.y - 0.99, b));
            c = lerp(c, front * lit * 1.1, DinerBox(q, float2(-1.5, 0.0), float2(1.5, 1.04), b));
        }
    }

    // Deux rangées de tables à pied central, leurs chaises, et ce qui traîne dessus : bouteille de sauce, pot de baguettes, bol. Une table sur
    // quatre est débarrassée ; sur les autres, chaque chose a sa place et sa couleur, ou manque.
    [unroll]
    for (int r = 1; r >= 0; r--)
    {
        float zr = depth * (0.26 + 0.3 * r) + 0.4 * h.y;
        float tr = zr / dir.z;
        float b = max(blur.x + blur.y * zr, 5e-4);
        float2 q = o.xy + dir.xy * tr;
        float s = (q.x + h.z * 1.7 + r * 0.6) / 1.7;
        float3 g = Hash33(float3(floor(s), r, seed));
        float2 e = float2((frac(s) - 0.5) * 1.7, q.y - floorY);
        float side = abs(e.x);
        float seen = step(tr, trace.x) * step(abs(q.x), halfWidth - 0.1);
        float chair = max(DinerBox(float2(side, e.y), float2(0.61, 0.0), float2(0.645, 0.9), b), max(DinerBox(float2(side, e.y), float2(0.36, 0.43), float2(0.64, 0.465), b), DinerBox(float2(side, e.y), float2(0.365, 0.0), float2(0.39, 0.43), b)));
        c = lerp(c, float3(0.09, 0.045, 0.022) * lit * lerp(0.35, 1.0, saturate(e.y)), chair * seen);
        c = lerp(c, float3(0.02, 0.018, 0.016) * lit, DinerBox(e, float2(-0.03, 0.0), float2(0.03, 0.72), b) * seen);
        float3 set = Hash33(float3(floor(s), r + 5.0, seed + 3.0));
        float3 dye = Hash33(float3(floor(s), r + 9.0, seed + 8.0));
        float served = step(0.25, g.z) * seen;
        float2 f = float2(e.x - lerp(-0.32, 0.32, g.x), e.y - 0.755);
        float3 sauce = dye.x < 0.5 ? float3(0.05, 0.022, 0.014) : (dye.x < 0.8 ? float3(0.03, 0.075, 0.03) : float3(0.3, 0.2, 0.06));
        c = lerp(c, sauce * lit * 2.0, max(DinerBox(f, float2(-0.022, 0.0), float2(0.022, 0.12), b), DinerBox(f, float2(-0.01, 0.1), float2(0.01, 0.17), b)) * step(0.3, set.x) * served);
        f.x = e.x - lerp(-0.34, 0.34, set.y);
        float3 lacquer = dye.y < 0.35 ? float3(0.2, 0.034, 0.024) : (dye.y < 0.7 ? float3(0.035, 0.028, 0.025) : float3(0.24, 0.16, 0.08));
        c = lerp(c, lacquer * lit * 1.8, DinerBox(f, float2(-0.027, 0.0), float2(0.027, lerp(0.09, 0.13, dye.z)), b) * step(0.35, frac(set.x * 7.3)) * served);
        f.x = e.x - lerp(-0.3, 0.3, set.z);
        float lip = 0.02 * saturate(f.y / 0.06);
        float3 china = lerp(float3(0.52, 0.49, 0.42), dye.z < 0.5 ? float3(0.1, 0.14, 0.24) : float3(0.2, 0.08, 0.05), step(0.55, dye.x) * 0.75);
        c = lerp(c, china * lit * 1.8, DinerBox(f, float2(-0.06 - lip, 0.0), float2(0.06 + lip, 0.06), b) * step(0.4, g.y) * served);
        c = lerp(c, float3(0.24, 0.13, 0.065) * lit * lerp(0.7, 2.4, DinerEdge(e.y - 0.742, b)), DinerBox(e, float2(-0.42, 0.715), float2(0.42, 0.755), b) * seen);
    }

    // Les lampes : des globes de papier au bout d'un fil.
    [unroll]
    for (int k = 2; k >= 0; k--)
    {
        float zl = (k + 0.5) * grid.y;
        float tl = zl / dir.z;
        float2 q = o.xy + dir.xy * tl;
        float xl = (floor(q.x / grid.x + h.y) + 0.5 - h.y) * grid.x;
        float2 e = float2(q.x - xl, q.y - lampY);
        float b = max(blur.x + blur.y * zl, 5e-4);
        float seen = step(zl, depth - 0.4) * step(abs(xl), halfWidth - 0.3) * step(tl, trace.x);
        c *= 1.0 - 0.85 * seen * DinerEdge(0.004 - abs(e.x), max(b, 0.004)) * saturate(0.012 / b) * step(0.1, e.y);
        float r2 = dot(e, e) / 0.0225;
        float ribs = lerp(1.0, 0.85 + 0.15 * cos(e.y * 230.0), saturate(1.4 - b / 0.008));
        c = lerp(c, tone * (0.8 + 1.0 * sqrt(saturate(1.0 - r2))) * ribs, DinerEdge(0.15 - length(e), b) * seen);
        c += tone * 0.06 * seen * exp(-dot(e, e) / 0.07);
    }

    return c;
}

#endif
