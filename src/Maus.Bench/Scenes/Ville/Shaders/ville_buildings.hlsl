// Benchmark MAUS, ville : immeubles (module VilleBuildings). Pièces du Kit, matières par KitMaterial. Derrière chaque vitre, une pièce
// tracée par le shader (murs, sol, plafond, meubles, rideaux, vue en parallaxe) ; derrière chaque vitrine, une boutique. Au loin, la façade
// est une boîte peinte qui reprend les mêmes fenêtres allumées : rien ne change d'aspect quand l'immeuble change de niveau de détail.
#include "ville_kit.hlsli"

static const float3 KitUp = float3(0.0, 1.0, 0.0);

// État d'une pièce, le même de près et de loin : x = sorte (0 noire, 1 allumée, 2 télévision), y = intensité, z = rideau (0 à 3), w = teinte.
float4 RoomState(float seed, float level, float bay)
{
    float3 h = Hash33(float3(seed, level * 37.0 + 11.0, bay * 53.0 + 7.0));
    float kind = h.x < 0.36 ? 1.0 : (h.x < 0.41 ? 2.0 : 0.0);
    return float4(kind, lerp(0.3, 1.2, h.y), floor(h.z * 3.999), frac(h.z * 13.7));
}

// Lampes de la ville : ampoules à 2 700 K, blancs neutres, tubes fluorescents un peu verts vers 4 000 K, diodes froides vers 5 000 K.
float3 RoomTone(float pick)
{
    return pick < 0.45 ? float3(1.0, 0.66, 0.38) : (pick < 0.65 ? float3(1.0, 0.8, 0.6) : (pick < 0.85 ? float3(0.8, 0.95, 0.74) : float3(0.78, 0.88, 1.0)));
}

// Lumière d'une pièce vue de loin : la moyenne de ce que montre RoomRadiance.
float3 RoomAverage(float4 state)
{
    float curtain = state.z == 2.0 ? 0.8 : 1.0;
    if (state.x == 1.0)
    {
        return RoomTone(state.w) * state.y * 0.36 * curtain;
    }

    return state.x == 2.0 ? float3(0.05, 0.07, 0.13) : float3(0.004, 0.0045, 0.006);
}

// Plus proche des plans d'une boîte, depuis o dans la direction dir (dir.z > 0) : t et numéro du plan (0 côté, 1 sol ou plafond, 2 fond).
float2 RoomTrace(float3 o, float3 dir, float halfWidth, float floorY, float ceilY, float depth)
{
    float sx = dir.x >= 0.0 ? 1.0 : -1.0;
    float sy = dir.y >= 0.0 ? 1.0 : -1.0;
    float tx = (sx * halfWidth - o.x) / (sx * max(abs(dir.x), 1e-4));
    float ty = ((sy > 0.0 ? ceilY : floorY) - o.y) / (sy * max(abs(dir.y), 1e-4));
    float tz = (depth - o.z) / max(dir.z, 1e-4);
    float t = min(min(tx, ty), tz);
    return float2(t, t == tx ? 0.0 : (t == ty ? 1.0 : 2.0));
}

// Rectangle d'après sa distance, adouci sur la taille d'un pixel : pas de scintillement au loin.
float RectMask(float2 p, float2 lo, float2 hi)
{
    float2 blur = max(fwidth(p), 1e-4);
    float2 inside = saturate((min(p - lo, hi - p)) / blur + 0.5);
    return inside.x * inside.y;
}

// Une pièce derrière une vitre. size = taille du verre (m), uv = mètres depuis son coin bas. Rideaux juste derrière le verre.
float3 RoomRadiance(KitPixel p, float2 uv, float2 size, float depth, float level, float bay)
{
    float4 state = RoomState(p.Seed, level, bay);
    float3 h2 = Hash33(float3(p.Seed, level * 37.0 + 3.0, bay * 53.0 + 29.0));
    float3 h3 = Hash33(float3(p.Seed + 17.0, level * 37.0 + 5.0, bay * 53.0 + 31.0));
    float3 n = normalize(p.Normal);
    float3 along = normalize(cross(KitUp, n));
    float3 view = normalize(p.World - CameraPos);
    float3 dir = float3(dot(view, along), dot(view, KitUp), max(-dot(view, n), 0.03));
    float2 local = uv - size * 0.5;

    float halfWidth = size.x * 0.5 + 0.55 + h2.x * 0.9;
    float floorY = -size.y * 0.5 - (size.y > 1.9 ? 0.25 : 0.9);
    float ceilY = floorY + 2.6 + 0.3 * h2.z;
    float3 o = float3(local, 0.0);
    float2 trace = RoomTrace(o, dir, halfWidth, floorY, ceilY, depth);
    float t = trace.x;
    float3 hit = o + dir * t;

    // Teinte des murs : blancs cassés surtout, quelques couleurs.
    float3 wall = lerp(float3(0.6, 0.56, 0.48), float3(0.76, 0.73, 0.66), h2.y);
    wall = h2.z > 0.72 ? lerp(float3(0.42, 0.5, 0.52), float3(0.62, 0.48, 0.38), frac(h2.z * 7.3)) : wall;
    float3 albedo = wall;
    if (trace.y == 1.0)
    {
        albedo = dir.y < 0.0 ? float3(0.2, 0.12, 0.07) * lerp(0.7, 1.2, h3.x) : float3(0.82, 0.8, 0.76);
    }
    else if (trace.y == 2.0)
    {
        // Meuble haut contre le fond (bibliothèque, armoire) et un cadre.
        float x0 = lerp(-halfWidth, halfWidth - 1.6, h3.y);
        float shelf = RectMask(hit.xy, float2(x0, floorY), float2(x0 + 0.9 + h3.z, floorY + 1.7 + 0.5 * h3.x));
        float rows = step(0.82, frac((hit.y - floorY) / 0.38));
        albedo = lerp(albedo, lerp(float3(0.16, 0.1, 0.06), float3(0.05, 0.04, 0.035), rows), shelf);
        float px = lerp(-halfWidth + 0.3, halfWidth - 1.0, frac(h3.y * 5.1));
        float frame = RectMask(hit.xy, float2(px, floorY + 1.35), float2(px + 0.55, floorY + 1.85)) * step(0.4, h2.x);
        albedo = lerp(albedo, lerp(float3(0.3, 0.32, 0.36), float3(0.5, 0.3, 0.2), h3.z), frame);
    }

    // Canapé ou table, entre la vitre et le fond : la parallaxe le décale du mur.
    float zs = depth * (0.42 + 0.3 * h3.x);
    float ts = zs / dir.z;
    float2 sofa = o.xy + dir.xy * ts;
    float sx0 = lerp(-halfWidth, halfWidth - 2.0, frac(h3.z * 3.7));
    float sofaHit = ts < t ? RectMask(sofa, float2(sx0, floorY), float2(sx0 + 1.9, floorY + 0.8)) : 0.0;
    albedo = lerp(albedo, lerp(float3(0.1, 0.09, 0.08), float3(0.25, 0.12, 0.08), h2.y), sofaHit);
    hit = lerp(hit, float3(sofa, zs), sofaHit);

    // Coins de la pièce plus sombres.
    float edge = min(min(halfWidth - abs(hit.x), min(hit.y - floorY, ceilY - hit.y)), depth - hit.z);
    float occlusion = lerp(0.55, 1.0, saturate(edge / 0.45));

    float3 radiance;
    if (state.x == 1.0)
    {
        float3 tone = RoomTone(state.w) * state.y;
        float3 lamp = float3(lerp(-0.6, 0.6, h3.y) * halfWidth * 0.5, ceilY - 0.35, depth * (0.4 + 0.25 * h2.x));
        float3 toLamp = lamp - hit;
        // Une seule lampe : flaque de lumière sous elle, murs qui s'assombrissent en s'éloignant, plafond éclairé par le sol.
        float d2 = dot(toLamp, toLamp);
        float facing = trace.y == 1.0 ? (dir.y > 0.0 ? 0.35 : 1.0) : 0.8;
        float lit = 0.1 + 2.6 * facing / (1.0 + d2 * 0.9);
        radiance = albedo * tone * lit * occlusion;

        // L'abat-jour, vu au plafond quand le regard monte.
        float2 shade = hit.xz - lamp.xz;
        radiance += (trace.y == 1.0 && dir.y > 0.0) ? tone * 5.0 * exp(-dot(shade, shade) / 0.035) : 0.0;
    }
    else if (state.x == 2.0)
    {
        // Écran hors champ : lueur bleue qui bouge, plus forte vers le fond.
        float flicker = 0.65 + 0.35 * sin(Time * 6.1 + h2.x * 40.0) * sin(Time * 2.3 + h3.y * 9.0);
        radiance = albedo * float3(0.42, 0.5, 0.72) * 0.22 * flicker * occlusion * saturate(0.3 + hit.z / depth);
    }
    else
    {
        // Pièce éteinte : presque noire, mais une porte ouverte sur une pièce allumée dessine parfois un rectangle au fond.
        radiance = albedo * float3(0.008, 0.0085, 0.011) * occlusion;
        float dx = lerp(-halfWidth + 0.5, halfWidth - 1.4, h3.z);
        float door = trace.y == 2.0 ? RectMask(hit.xy, float2(dx, floorY), float2(dx + 0.85, floorY + 2.05)) * step(0.62, h2.y) : 0.0;
        radiance += door * RoomTone(h3.x) * lerp(0.12, 0.3, h2.x);
    }

    // Rideaux, voilage, store, à 6 cm derrière le verre.
    float2 cp = local + dir.xy * (0.06 / dir.z);
    float3 behind = state.x == 1.0 ? RoomTone(state.w) * state.y : (state.x == 2.0 ? float3(0.06, 0.08, 0.16) : float3(0.003, 0.003, 0.004));
    float3 fabricTint = lerp(float3(0.75, 0.68, 0.55), float3(0.6, 0.25, 0.18), step(0.7, h3.x));
    if (state.z == 1.0)
    {
        float open = lerp(0.2, 0.75, h3.y) * size.x * 0.5;
        float blur = max(fwidth(cp.x), 1e-4);
        float drape = saturate((abs(cp.x) - open) / blur + 0.5);
        float folds = 0.72 + 0.28 * sin(cp.x * 38.0 + h2.x * 6.0);
        radiance = lerp(radiance, behind * fabricTint * 0.45 * folds, drape);
    }
    else if (state.z == 2.0)
    {
        // Voilage : la lumière de la lampe le traverse en tache douce, plus sombre vers les bords.
        float2 spot = (cp - float2(lerp(-0.3, 0.3, h3.y) * size.x, 0.2 * size.y)) / max(size, 0.3.xx);
        float glow = 0.18 + 1.25 * exp(-dot(spot, spot) * 4.0);
        float folds = 0.78 + 0.22 * sin(cp.x * 42.0 + h2.x * 6.0) * sin(cp.x * 17.0 + h3.z * 4.0);
        radiance = lerp(radiance, behind * float3(0.85, 0.82, 0.76) * 0.5 * glow * folds, 0.65);
    }
    else if (state.z == 3.0)
    {
        float raised = lerp(-0.2, 0.8, h2.z) * size.y * 0.5;
        float slats = frac(cp.y / 0.05);
        float fine = saturate(1.0 - fwidth(cp.y) / 0.05);
        float blind = lerp(0.85, step(0.25, slats), fine) * saturate((raised - cp.y) / max(fwidth(cp.y), 1e-4) + 0.5);
        radiance = lerp(radiance, behind * float3(0.7, 0.68, 0.64) * 0.35, blind);
    }

    return radiance;
}

// Rayon de produits, comme dans une supérette : planches tous les 40 cm, et sur chacune des rangées de produits identiques côte à côte
// (trois à huit fois le même), puis un autre produit. Cinq formes : bouteille (épaule, bouchon), boîte (carton droit, bandeau), canette,
// sachet (haut froissé, brillant) et pot de nouilles (évasé, opercule). Ombre au-dessus des produits, réglette des prix au bord de la
// planche. across : mètres le long du rayon ; rise : hauteur au-dessus du sol. Au loin, tout se fond dans sa moyenne au lieu de scintiller.
float3 ShelfAlbedo(float across, float rise, float seed)
{
    float band = floor((rise - 0.12) / 0.4);
    float v = frac((rise - 0.12) / 0.4);
    float h = v * 0.4;

    // Une famille de produits occupe une longueur de 25 à 60 cm ; la case la découpe en exemplaires identiques.
    float run = floor(across / 0.42 + Hash31(float3(band, seed, 3.0)));
    float3 fam = Hash33(float3(run, band * 7.0 + 1.0, seed));
    float3 fam2 = Hash33(float3(run, band * 7.0 + 5.0, seed + 11.0));
    float shape = floor(fam.y * 4.999);
    float width = shape == 0.0 ? lerp(0.065, 0.085, fam.z) : (shape == 1.0 ? lerp(0.07, 0.15, fam.z) : (shape == 2.0 ? 0.066 : (shape == 3.0 ? lerp(0.13, 0.2, fam.z) : 0.1)));
    float height = shape == 0.0 ? lerp(0.2, 0.3, fam2.x) : (shape == 1.0 ? lerp(0.1, 0.28, fam2.x) : (shape == 2.0 ? 0.12 : (shape == 3.0 ? lerp(0.18, 0.26, fam2.x) : 0.11)));
    float u = frac(across / width);
    float fine = saturate(1.0 - fwidth(across) / width * 1.2);
    float fineV = saturate(1.0 - fwidth(h) / 0.02);

    // Emballage : une couleur franche ou du blanc, une couleur de bandeau, rabattues comme sous des tubes fluorescents.
    float3 hue = 0.5 + 0.5 * cos(TAU * (fam.x + float3(0.0, 0.33, 0.67)));
    hue = lerp(Luminance(hue).xxx, hue, lerp(0.45, 0.85, fam2.y)) * lerp(0.35, 0.9, fam2.z);
    hue = fam2.y < 0.22 ? float3(0.85, 0.84, 0.8) : hue;
    float3 accent = 0.5 + 0.5 * cos(TAU * (frac(fam.x + 0.4 + fam2.z * 0.3) + float3(0.0, 0.33, 0.67)));

    // Silhouette : la largeur du produit selon la hauteur.
    float y = h - 0.045;
    float t = saturate(y / height);
    float hw = 0.42;
    if (shape == 0.0)
    {
        hw = t < 0.62 ? 0.36 : (t < 0.82 ? lerp(0.36, 0.13, (t - 0.62) / 0.2) : 0.13);
    }
    else if (shape == 2.0)
    {
        hw = 0.4;
    }
    else if (shape == 3.0)
    {
        hw = 0.46 - 0.05 * smoothstep(0.85, 1.0, t) * (0.5 + 0.5 * sin(u * 40.0));
    }
    else if (shape == 4.0)
    {
        hw = lerp(0.34, 0.44, t);
    }

    float inside = step(0.0, y) * step(y, height) * step(abs(u - 0.5), hw);
    inside = lerp(saturate(height / 0.35) * 0.8, inside, fine * fineV);

    // Modelé : cylindre pour bouteilles, canettes et pots ; plat pour boîtes et sachets, avec un reflet des tubes.
    float x = (u - 0.5) / max(hw, 0.05);
    float shade = shape == 1.0 ? 0.92 + 0.08 * step(abs(x), 0.85) : 0.55 + 0.45 * sqrt(saturate(1.0 - x * x));
    float glint = shape == 1.0 ? 0.0 : exp(-pow((x + 0.45) / 0.12, 2.0)) * (shape == 3.0 ? 0.5 : 0.35);
    float3 color = hue;
    float stripe = smoothstep(0.02, 0.0, abs(t - lerp(0.35, 0.6, fam.z)) - lerp(0.05, 0.14, fam2.x));
    color = lerp(color, accent * 0.85, stripe * step(0.3, fam2.z));
    float panel = step(abs(x), 0.6) * step(abs(t - 0.5), 0.18) * step(fam.z, 0.6);
    color = lerp(color, float3(0.88, 0.86, 0.8), panel * 0.6);
    if (shape == 0.0)
    {
        color = t > 0.88 ? accent * 0.7 : (t > 0.62 ? lerp(hue, float3(0.75, 0.8, 0.82), 0.5) : color);
    }
    else if (shape == 2.0)
    {
        color = t > 0.92 ? float3(0.6, 0.6, 0.62) : color;
    }
    else if (shape == 4.0)
    {
        color = t > 0.93 ? float3(0.85, 0.84, 0.8) : color;
    }

    float3 product = (color * shade + glint) * lerp(0.75, 1.0, t);

    // Fond du rayon : tôle claire dans l'ombre de la planche du dessus, plus sombre entre les produits.
    float3 back = lerp(float3(0.05, 0.05, 0.055), float3(0.25, 0.25, 0.24), smoothstep(0.85, 0.35, v)) * lerp(0.6, 1.0, fine);
    float3 albedo = lerp(back, product, saturate(inside));

    // Planche et réglette des prix : liseré clair, étiquettes blanches ou jaunes sous chaque famille.
    float rail = 1.0 - smoothstep(0.035, 0.045, h);
    float tagU = frac(across / 0.42 + Hash31(float3(band, seed, 3.0)));
    float tag = step(0.05, tagU) * step(tagU, 0.22) * step(0.008, h) * step(h, 0.032);
    float3 strip = lerp(float3(0.55, 0.56, 0.56), fam2.x < 0.25 ? float3(0.95, 0.85, 0.2) : float3(0.95, 0.94, 0.9), tag * fine);
    return lerp(albedo, strip, rail);
}

// Une boutique derrière sa vitrine. kind : 0 claire, 1 restaurant, 2 froide, 3 chaude et feutrée ; p.Trim.rgb = sa lumière.
float3 ShopRadiance(KitPixel p, float2 size, float kind)
{
    float3 tone = p.Trim.rgb;
    float3 h = Hash33(float3(p.Seed, 91.0, kind));
    float3 n = normalize(p.Normal);
    float3 along = normalize(cross(KitUp, n));
    float3 view = normalize(p.World - CameraPos);
    float3 dir = float3(dot(view, along), dot(view, KitUp), max(-dot(view, n), 0.03));
    float2 local = (p.UV - 0.5) * size;
    float halfWidth = size.x * 0.5 + 0.05;
    float floorY = -size.y * 0.5 - 0.28;
    float ceilY = floorY + 3.0;
    float depth = 6.0 + 3.0 * h.x;
    float3 o = float3(local, 0.0);
    float2 trace = RoomTrace(o, dir, halfWidth, floorY, ceilY, depth);
    float3 hit = o + dir * trace.x;
    bool bright = kind == 0.0 || kind == 2.0;

    float3 albedo = bright ? float3(0.5, 0.5, 0.48) : (kind == 1.0 ? float3(0.16, 0.1, 0.06) : float3(0.07, 0.05, 0.04));
    float3 emit = 0.0;
    float rise = hit.y - floorY;
    float across = trace.y == 0.0 ? hit.z : hit.x;
    if (trace.y == 1.0)
    {
        if (dir.y < 0.0)
        {
            // Sol : carrelage clair et brillant dans les boutiques claires, parquet sombre ailleurs.
            float2 cell = floor(hit.xz / (bright ? 0.6 : 0.15));
            albedo = (bright ? float3(0.36, 0.36, 0.35) : float3(0.12, 0.07, 0.04)) * lerp(0.82, 1.12, Hash31(float3(cell, 4.0)));
        }
        else
        {
            // Plafond : rangées de tubes, ou suspensions chaudes.
            albedo = bright ? float3(0.45, 0.45, 0.44) : float3(0.1, 0.08, 0.06);
            if (bright)
            {
                float rows = abs(frac(hit.z / 1.8 + h.y) - 0.5) * 1.8;
                emit = tone * 2.6 * RectMask(float2(rows, hit.x), float2(-0.08, -halfWidth + 0.5), float2(0.08, halfWidth - 0.5));
            }
            else
            {
                float2 spot = (frac(hit.xz / float2(1.6, 1.8) + h.yz) - 0.5) * float2(1.6, 1.8);
                emit = tone * 4.0 * exp(-dot(spot, spot) / 0.006);
            }
        }
    }
    else if (rise > 0.12 && rise < 2.05)
    {
        if (bright)
        {
            albedo = ShelfAlbedo(across, rise, p.Seed + trace.y);
        }
        else if (kind == 3.0)
        {
            // Bar : bouteilles éclairées par-derrière sur le mur du fond.
            float3 bottles = ShelfAlbedo(across * 1.6, rise, p.Seed + 3.0);
            albedo = float3(0.05, 0.035, 0.03);
            emit = trace.y == 2.0 && rise > 0.9 ? tone * 0.5 * bottles * bottles : 0.0;
        }
        else
        {
            // Restaurant : lambris bas, mur clair au-dessus, cadres.
            albedo = rise < 1.1 ? float3(0.12, 0.07, 0.04) : float3(0.3, 0.25, 0.19);
        }
    }

    // Gondole ou comptoir, puis tables : des plans entre la vitrine et le fond, pour la profondeur.
    float zs = depth * (0.3 + 0.15 * h.y);
    float ts = zs / dir.z;
    float2 slab = o.xy + dir.xy * ts;
    float x0 = -halfWidth + 0.4 + h.z * max(halfWidth - 1.6, 0.0);
    float slabHeight = bright ? 1.45 : (kind == 1.0 ? 0.76 : 1.05);
    float near = ts < trace.x ? RectMask(slab, float2(x0, floorY), float2(x0 + 2.4, floorY + slabHeight)) : 0.0;
    if (kind == 1.0)
    {
        // Salle : deux rangées de tables à pied central et leurs dossiers de chaises, la plus proche devant.
        near = 0.0;
        [unroll]
        for (int row = 1; row >= 0; row--)
        {
            float zr = depth * (0.28 + 0.3 * row) + 0.4 * h.y;
            float tr = zr / dir.z;
            float2 q = o.xy + dir.xy * tr;
            float cell = frac((q.x + h.z * 1.7 + row * 0.6) / 1.7) * 1.7 - 0.85;
            float y = q.y - floorY;
            float top = RectMask(float2(cell, y), float2(-0.42, 0.71), float2(0.42, 0.77));
            float leg = RectMask(float2(cell, y), float2(-0.035, 0.0), float2(0.035, 0.71));
            float chair = RectMask(float2(abs(cell), y), float2(0.6, 0.0), float2(0.66, 0.92)) + RectMask(float2(abs(cell), y), float2(0.48, 0.44), float2(0.66, 0.48));
            float table = saturate(top + leg + chair) * step(tr, trace.x);
            near = lerp(near, 1.0, table);
            slab = lerp(slab, q, table);
            zs = lerp(zs, zr, table);
        }
    }

    float3 slabAlbedo = bright ? ShelfAlbedo(slab.x, slab.y - floorY, p.Seed + 9.0) : (kind == 1.0 ? float3(0.07, 0.045, 0.03) : float3(0.12, 0.08, 0.05));
    albedo = lerp(albedo, slabAlbedo, near);
    emit *= 1.0 - near;
    hit = lerp(hit, float3(slab, zs), near);

    // Lumière : plus forte en haut et près de la vitrine ; les boutiques feutrées ont des flaques de lumière sous leurs suspensions.
    float height01 = saturate((hit.y - floorY) / 3.0);
    float light = bright ? lerp(0.55, 1.0, height01) * lerp(1.0, 0.7, saturate(hit.z / depth)) : lerp(0.3, 0.8, height01 * height01) + (kind == 1.0 ? 0.1 : 0.6) * near;
    // Exposée un cran sous la vitrine d'avant : seuls les tubes du plafond saturent, les rayons gardent leur détail.
    return albedo * tone * 0.42 * light + emit;
}

// Façade peinte (de loin, flancs, fond de ville) : baies d'après Trim.rgb (pas, étage, rez-de-chaussée et travées), Extra (origine, tailles).
void PaintFacade(inout VilleMaterial m, KitPixel p)
{
    if (p.Extra.y < 100.0 || abs(p.Normal.y) > 0.5)
    {
        return;
    }

    // Pas négatif : flanc sans vitrines au rez-de-chaussée.
    float pitch = abs(p.Trim.r);
    float floorHeight = p.Trim.g;
    float bays = floor(p.Trim.b / 10.0 + 0.001);
    float ground = p.Trim.b - bays * 10.0;
    float code = p.Extra.y - 100.0;
    float wi = floor(code + 0.001);
    float w = wi / 10.0;
    float h = round((code - wi) * 100.0) / 10.0;
    float origin = p.Extra.x;
    float direction = 1.0;
    if (origin > 5000.0)
    {
        origin -= 10000.0;
        direction = -1.0;
    }

    float3 n = normalize(p.Normal);
    float a = abs(n.x) >= abs(n.z) ? p.World.z : p.World.x;
    float s = (a - origin) * direction / pitch;
    float j = floor(s);
    float xl = (s - j - 0.5) * pitch;
    float y = p.World.y - ground;
    float k = floor(y / floorHeight);
    float yl = y - k * floorHeight;
    float sill = max(0.25, (floorHeight - h) * 0.6);
    float top = p.Color.a;
    float valid = step(0.0, k) * step(ground + k * floorHeight + sill + h, top - 0.6) * (bays > 0.0 ? step(0.0, j) * step(j, bays - 1.0) : 1.0);
    float bx = max(fwidth(a), 1e-4);
    float by = max(fwidth(p.World.y), 1e-4);
    float inside = saturate((w * 0.5 - abs(xl)) / bx + 0.5) * saturate(min(yl - sill, sill + h - yl) / by + 0.5) * valid;

    float3 light = RoomAverage(RoomState(p.Seed, k, j)) * 0.9;

    // Rez-de-chaussée : une bande de vitrines, allumées ou fermées.
    float shopY = p.World.y;
    float cell = floor(a / 4.5);
    float3 hs = Hash33(float3(cell, p.Seed, 5.0));
    float shopBand = step(0.0, p.Trim.r) * saturate(min(shopY - 0.45, 2.8 - shopY) / by + 0.5) * saturate((abs(frac(a / 4.5) - 0.5) * 4.5 - 0.25) / bx + 0.5) * step(0.35, hs.x);
    float3 shopLight = lerp(float3(1.0, 0.75, 0.45), float3(0.85, 0.92, 1.0), step(0.6, hs.y)) * lerp(1.2, 2.4, hs.z);
    float lit = max(inside, shopBand);
    light = inside > shopBand ? light : shopLight;

    m.Albedo = lerp(m.Albedo, float3(0.012, 0.013, 0.014), lit);
    m.Roughness = lerp(m.Roughness, 0.08, lit);
    m.Metallic *= 1.0 - lit;
    m.Normal = normalize(lerp(m.Normal, n, lit));
    m.Wet = lerp(m.Wet, 0.6, lit);
    m.Emissive += light * lit;
}

VilleMaterial BuildingMaterial(KitPixel input)
{
    KitPixel p = input;
    int material = (int)(input.Material + 0.5);
    if (material == MAT_GLASS)
    {
        p.Color.rgb = RoomRadiance(input, input.UV, input.Color.xy, input.Color.z, input.Extra.x, input.Extra.y);
    }
    else if (material == MAT_SHOPGLASS && input.Extra.y > 0.5 && input.Extra.y < 1.5)
    {
        p.Trim.rgb = ShopRadiance(input, input.Color.xy, input.Color.z);
    }

    VilleMaterial m = KitMaterial(p);

    // Coulures sous les appuis : murs de près (grille seule) et façades peintes de loin, les mêmes.
    MatOpenings openings;
    if (material <= MAT_TILE && abs(input.Normal.y) < 0.5 && MatReadOpenings(input.Trim.rgb, input.Extra, openings))
    {
        MatOpeningStreaks(m, input.World, input.Normal, openings, input.Seed, input.Color.a, input.Trim.a);
    }

    PaintFacade(m, input);
    return m;
}

GBufferOut OpaquePS(KitPixel input)
{
    VilleMaterial m = BuildingMaterial(input);
    return PackMaterial(m, input.World);
}

float4 MirrorPS(KitPixel input) : SV_Target
{
    VilleMaterial m = BuildingMaterial(input);
    return float4(KitMirrorColor(m, input.World), 1.0);
}
