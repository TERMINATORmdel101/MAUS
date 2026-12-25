// Benchmark MAUS, ville : immeubles (module VilleBuildings). Pièces du Kit, matières par KitMaterial. Derrière chaque vitre, une pièce
// tracée par le shader (murs, sol, plafond, meubles, rideaux, vue en parallaxe) ; derrière chaque vitrine, une boutique. Au loin, la façade
// est une boîte peinte qui reprend les mêmes fenêtres allumées : rien ne change d'aspect quand l'immeuble change de niveau de détail.
#include "ville_kit.hlsli"
#include "ville_rooms.hlsli"
#include "ville_diner.hlsli"

// Encres d'emballage les plus courantes, comme les rendent des tubes fluorescents : blancs, crème, rouges, verts de thé, bleus, jaune, bruns, noir.
static const float3 ShelfInk[12] =
{
    float3(0.74, 0.74, 0.7), float3(0.62, 0.54, 0.4), float3(0.5, 0.05, 0.045), float3(0.58, 0.21, 0.05),
    float3(0.08, 0.22, 0.08), float3(0.26, 0.38, 0.11), float3(0.04, 0.1, 0.33), float3(0.14, 0.33, 0.46),
    float3(0.66, 0.45, 0.07), float3(0.2, 0.09, 0.045), float3(0.05, 0.05, 0.055), float3(0.54, 0.22, 0.28),
};

// Aménagements d'un magasin, d'après son tirage : supérette, armoires réfrigérées, droguerie, épicerie ; et les bouteilles d'un bar.
#define SHELF_MIXED 0
#define SHELF_FRIDGE 1
#define SHELF_DRUGS 2
#define SHELF_BAGS 3
#define SHELF_BAR 4

int ShelfArrangement(float seed)
{
    return (int)(Hash31(float3(seed, 271.0, 5.0)) * 3.999);
}

// Écart de deux planches (m) : elles vont de 12 cm à 2,05 m du sol.
static const float ShelfPitch[5] = { 0.386, 0.3217, 0.2757, 0.386, 0.4825 };

// Demi-largeur d'un produit à la hauteur t (0 à 1), pour une largeur de 1. Formes : 0 bouteille, 1 boîte, 2 canette ou pot, 3 sachet, 4 bol.
float ShelfReach(int shape, float t, float crease)
{
    float bottle = lerp(0.48, 0.17, smoothstep(0.6, 0.8, t)) + 0.03 * step(0.89, t);
    float bag = 0.47 - 0.05 * t * t + 0.012 * sin(t * 31.0 + crease);
    float bowl = lerp(0.37, 0.48, t) + 0.015 * step(0.92, t);
    return shape == 0 ? bottle : (shape == 3 ? bag : (shape == 4 ? bowl : (shape == 2 ? 0.48 - 0.05 * smoothstep(0.93, 1.0, t) : 0.495)));
}

// Un signe sans alphabet dans une case de 1 sur 1 : quelques traits droits tirés au sort. blur : taille du pixel dans la case.
float ShelfSign(float2 f, float3 h, float2 blur)
{
    f.x += (f.y - 0.5) * 0.16;
    float3 across = saturate((0.085 - abs(f.y - float3(0.1, 0.5, 0.9))) / blur.y + 0.5) * step(float3(0.3, 0.35, 0.45), frac(h.x * float3(1.0, 7.3, 17.9)));
    float2 along = saturate((0.09 - abs(f.x - float2(0.3, 0.68))) / blur.x + 0.5) * step(float2(h.z * 0.6, 0.2), 1.0 - f.y) * step(0.4, frac(h.y * float2(1.0, 9.1)));
    float within = step(0.1, f.x) * step(f.x, 0.88);
    return saturate(max(max(across.x, across.y), across.z) * within + max(along.x, along.y)) * step(0.0, f.y) * step(f.y, 1.0);
}

// Un rayon de produits, en vraie profondeur : la planche et sa réglette des prix, une première rangée posée 4 cm en retrait, une seconde
// derrière elle, le fond, et le dessous de la planche du dessus. Une famille de produits occupe 30 à 60 cm ; ses exemplaires se ressemblent
// sans se superposer : décalés, un peu tournés, empilés plus ou moins haut, parfois absents ou de travers. Au loin, chaque motif se fond dans
// sa moyenne. at : mètres le long du rayon et au-dessus du sol ; slope : glissement du regard par mètre de profondeur ; pixel : sa taille (m)
// le long des deux axes, donnée, pour que tout puisse se brancher.
float3 ShelfAlbedo(float2 at, float2 slope, float2 pixel, int style, float seed)
{
    const float deep = 0.4;
    const float front = 0.045;
    float pitch = ShelfPitch[style];
    float s = (at.y - 0.12) / pitch;
    float row = floor(s);
    float rail = style == SHELF_FRIDGE ? 0.022 : 0.034;
    float tallest = pitch - rail;
    float y0 = (s - row) * pitch - rail;

    // Où le regard touche la planche du dessus ou celle du dessous.
    float stop = min(slope.y > 0.0 ? (tallest - y0) / max(slope.y, 1e-3) : y0 / max(-slope.y, 1e-3), deep);
    float2 q = float2(at.x, y0) + slope * front;

    // La famille : une grille de bords tirés au sort.
    float spread = style == SHELF_DRUGS ? 0.3 : (style == SHELF_BAGS ? 0.6 : 0.42);
    float g = q.x / spread + 7.0 * Hash31(float3(row, seed, 3.0));
    float c = floor(g + 0.5);
    float jc = c + (Hash31(float3(c, row, seed + 1.0)) - 0.5) * 0.5;
    float other = g >= jc ? c + 1.0 : c - 1.0;
    float jo = other + (Hash31(float3(other, row, seed + 1.0)) - 0.5) * 0.5;
    float run = min(c, other);
    float room = abs(jo - jc) * spread;
    float x = (g - min(jc, jo)) * spread;
    float3 fam = Hash33(float3(run, row * 7.0 + 1.0, seed));
    float3 ink = Hash33(float3(run, row * 7.0 + 5.0, seed + 11.0));

    // Sa forme, puis sa taille (m).
    int shape = (int)(fam.y * 4.999);
    shape = style == SHELF_FRIDGE ? (fam.y < 0.62 ? 0 : (fam.y < 0.9 ? 2 : 1)) : shape;
    shape = style == SHELF_DRUGS ? (fam.y < 0.64 ? 1 : (fam.y < 0.86 ? 0 : 2)) : shape;
    shape = style == SHELF_BAGS ? (fam.y < 0.58 ? 3 : (fam.y < 0.84 ? 1 : 2)) : shape;
    shape = style == SHELF_BAR ? 0 : shape;
    float small = style == SHELF_DRUGS ? 0.75 : 1.0;
    float width = 0.1;
    float tall = 0.105;
    if (shape == 0)
    {
        width = lerp(0.062, 0.084, fam.z) * small;
        tall = lerp(0.21, 0.3, ink.x) * small;
    }
    else if (shape == 1)
    {
        width = lerp(0.07, 0.17, fam.z) * small;
        tall = lerp(0.08, 0.27, ink.x) * small;
    }
    else if (shape == 2)
    {
        width = lerp(0.064, 0.085, fam.z);
        tall = lerp(0.085, 0.125, ink.x);
    }
    else if (shape == 3)
    {
        width = lerp(0.15, 0.22, fam.z);
        tall = lerp(0.24, 0.32, ink.x);
    }

    width = min(width, room - 0.004);
    tall = min(tall, tallest - 0.03);
    float count = max(floor(room / (width + 0.004)), 1.0);
    float facing = room / count;
    float place = floor(x / facing);
    float u = x - (place + 0.5) * facing;
    float layers = shape == 0 || shape == 3 ? 1.0 : clamp(floor((tallest - 0.02) / tall), 1.0, 3.0);

    // L'exemplaire : absent, décalé, penché, plus ou moins haut empilé.
    float3 own = Hash33(float3(run * 37.0 + place, row, seed + 23.0));
    float layer = min(floor(max(q.y, 0.0) / tall), max(layers - 1.0 - floor(own.y * own.y * layers), 0.0));
    float3 one = Hash33(float3(run * 37.0 + place, row * 5.0 + layer, seed + 29.0));
    float tilt = layers > 1.0 ? 0.0 : (one.x - 0.5) * 0.07 + (own.z > 0.95 ? 0.2 : 0.0) - (own.z < 0.04 ? 0.2 : 0.0);
    float height = tall * (shape == 3 ? lerp(0.86, 1.0, one.z) : 1.0);
    float y = q.y - layer * tall;
    float t = saturate(y / height);
    float x1 = u - (one.y - 0.5) * (facing - width) - tilt * q.y;
    float half1 = ShelfReach(shape, t, one.x * 20.0) * width;
    float present = step(0.06, own.x) * step(front, stop);
    float cover = saturate((half1 - abs(x1)) / pixel.x + 0.5) * saturate(min(y, height - y) / pixel.y + 0.5) * present;

    // L'emballage : une encre de fond, une seconde, du blanc ou du noir pour les lettres ; un motif parmi quatre.
    float3 base = ShelfInk[style == SHELF_BAR ? (fam.x < 0.3 ? 4 : (uint)(7.0 + fam.x * 3.999)) : (uint)(fam.x * 11.999)];
    float3 second = ShelfInk[(uint)(frac(fam.x * 7.31 + ink.y) * 11.999)];
    float3 letters = Luminance(base) > 0.3 ? lerp(float3(0.03, 0.03, 0.035), second, 0.4) : float3(0.72, 0.71, 0.66);
    bool round = shape == 0 || shape == 2 || shape == 4;
    float lx = x1 / max(half1, 1e-3);
    float py = pixel.y / height;
    float label = round ? lx * (1.0 + 0.3 * lx * lx) + (one.z - 0.5) * 0.9 : lx;
    int motif = (int)(ink.z * 3.999);
    float edge = motif == 0 ? 0.36 + 0.1 * label * label - t
        : (motif == 1 ? 0.62 + 0.28 * label - t : (motif == 2 ? min(t - 0.12, 0.3 - t) : (-0.42 - label) * width / height));
    float3 color = lerp(base, second, saturate(edge / py + 0.5));

    // Une image ronde ou carrée, sur certains : un plat, un fruit.
    float2 middle = float2(label * 0.5 * width, (t - lerp(0.3, 0.42, ink.y)) * height);
    float disc = min(width * 0.32, height * 0.24) - (ink.x > 0.4 ? length(middle) : max(abs(middle.x), abs(middle.y)));
    float3 picture = lerp(ShelfInk[2 + (uint)(ink.x * 7.999)], float3(0.5, 0.3, 0.13), 0.35) * (0.8 + 7.0 * middle.y);
    color = lerp(color, picture, saturate(disc / pixel.x + 0.5) * step(0.4, fam.z));

    // Le nom : trois à cinq signes ; puis un paragraphe trop petit pour se lire.
    float signs = 3.0 + floor(ink.y * 2.999);
    float2 cell = float2((label * 0.62 + 0.5) * signs, (t - 0.62) / 0.2);
    float2 grain = float2(pixel.x * signs * 0.62 / max(half1, 0.01), py / 0.2);
    float mark = ShelfSign(float2(frac(cell.x), cell.y), Hash33(float3(floor(cell.x), run + row * 13.0, seed + 37.0)), grain);
    float inTitle = step(0.0, cell.x) * step(cell.x, signs) * saturate(min(cell.y, 1.0 - cell.y) / grain.y + 0.5);
    color = lerp(color, letters, lerp(0.4 * inTitle, mark * step(0.0, cell.x) * step(cell.x, signs), saturate(1.6 - grain.x * 2.5)) * 0.92);
    color = lerp(color, letters, step(abs(label), 0.66) * saturate(min(t - 0.08, 0.19 - t) / py + 0.5) * 0.28);

    // Le haut : capsule, opercule, bord d'alu, soudure du sachet. Une bouteille n'est couverte de papier qu'au milieu.
    if (shape == 0)
    {
        float3 glass = lerp(base, float3(0.3, 0.34, 0.34), ink.y * 0.7) * 0.6;
        color = lerp(glass, color, saturate(min(t - 0.1, 0.6 - t) / py + 0.5));
        color = lerp(color, second, saturate((t - 0.89) / py + 0.5));
    }
    else
    {
        float3 lid = shape == 3 ? base * 0.6 + 0.12 : (shape == 4 ? 0.62 : 0.42);
        float brim = shape == 4 ? t - 0.93 : (shape == 3 ? abs(t - 0.5) - 0.44 : (shape == 2 ? abs(t - 0.5) - 0.455 : -1.0));
        color = lerp(color, lid, saturate(brim / py + 0.5));
    }

    // Modelé : la lumière tombe du plafond, devant ; un cylindre tourne vers l'ombre, un sachet se froisse, un carton reste plat.
    float shade = round ? 0.4 + 0.66 * sqrt(saturate(1.0 - lx * lx)) : 1.0 - 0.3 * saturate((abs(lx) - 0.9) * 10.0);
    float glint = round ? exp(-pow((lx + 0.45) / 0.13, 2.0)) * 0.25 : 0.0;
    if (shape == 3)
    {
        float fold = sin(lx * 5.0 + one.x * 9.0 + 3.0 * t) * sin(t * 10.0 + one.y * 9.0 + lx * 2.0);
        shade = 0.82 + 0.3 * fold * (0.4 + 0.6 * abs(t - 0.5) * 2.0);
        glint = pow(saturate(fold), 6.0) * 0.3;
    }

    // Ombre de la planche du dessus et pied des produits.
    float over = tallest - q.y;
    float lit = style == SHELF_FRIDGE ? 0.95 : lerp(0.42, 1.12, smoothstep(-0.02, 0.12, over)) * lerp(0.8, 1.0, smoothstep(0.0, 0.04, q.y));
    float3 product = (color * lerp(0.88, 1.1, one.x) * shade + glint * saturate(1.4 - pixel.x / width * 6.0)) * lit;

    // Derrière : la rangée suivante, pleine et dans l'ombre, puis le fond.
    float back = front + (shape == 3 ? 0.07 : width);
    float2 q2 = float2(u + slope.x * (back - front), y0 + slope.y * back);
    q2.x -= facing * floor(q2.x / facing + 0.5);
    float layer2 = min(floor(max(q2.y, 0.0) / tall), layers - 1.0);
    float y2 = q2.y - layer2 * tall;
    float t2 = saturate(y2 / tall);
    float half2 = ShelfReach(shape, t2, 0.0) * width;
    float cover2 = saturate((half2 - abs(q2.x)) / pixel.x + 0.5) * saturate(min(y2, tall - y2) / pixel.y + 0.5) * step(back, stop);
    float dim = style == SHELF_FRIDGE ? 0.55 : lerp(0.16, 0.6, smoothstep(0.0, 0.22, tallest - q2.y));
    float turned = q2.x / max(half2, 1e-3);
    float3 behind = lerp(base, second, t2 < 0.36 ? 0.8 : 0.1) * dim * (round ? 0.35 + 0.65 * sqrt(saturate(1.0 - turned * turned)) : 0.8);

    // Le fond, le dessous de la planche du dessus, le dessus de celle où tout est posé.
    float3 metal = style == SHELF_BAGS ? float3(0.52, 0.42, 0.31) : (style == SHELF_BAR ? float3(0.08, 0.045, 0.025) : 0.5);
    float3 wall = metal * (style == SHELF_FRIDGE ? 0.5 : lerp(0.1, 0.42, smoothstep(0.0, 0.34, tallest - y0 - slope.y * deep)));
    wall = style == SHELF_BAR ? float3(0.6, 0.5, 0.36) * exp(-max(y0 + slope.y * deep, 0.0) / 0.14) : wall;
    wall = stop < deep ? metal * (slope.y > 0.0 ? 0.08 : lerp(0.6, 0.18, saturate(stop / 0.15))) : wall;
    wall = lerp(wall, behind, cover2);

    // Trop loin pour voir un exemplaire : la part qu'il couvre et sa teinte moyenne.
    float fine = saturate(1.6 - pixel.x / (0.4 * width));
    float upTo = tall * lerp(1.0, max(layers * 0.75, 1.0), step(1.5, layers));
    float wide = saturate(width * 0.9 / facing) * 0.94 * saturate(min(q.y, upTo - q.y) / pixel.y + 0.5) * step(front, stop);
    float3 far = lerp(lerp(base, second, 0.28), letters, 0.08) * 0.88 * lit;
    float3 albedo = lerp(lerp(wall, far, wide), lerp(wall, product, cover), fine);

    // La réglette : une étiquette par famille, son prix et son code-barres trop petits pour se lire ; quelques promotions pendent.
    float3 tags = Hash33(float3(run, row * 3.0, seed + 31.0));
    float3 strip = metal * (style == SHELF_FRIDGE ? 0.6 : 0.7) * lerp(0.7, 1.0, saturate((y0 + rail) / rail));
    float2 tag = float2(x - room * lerp(0.25, 0.6, tags.y), y0 + rail * 0.5);
    float slip = saturate((0.026 - abs(tag.x)) / pixel.x + 0.5) * saturate((rail * 0.42 - abs(tag.y)) / pixel.y + 0.5) * step(style == SHELF_BAR ? 1.0 : 0.12, tags.z);
    float3 card = tags.x < 0.7 ? float3(0.68, 0.68, 0.65) : (tags.x < 0.9 ? float3(0.72, 0.54, 0.05) : float3(0.55, 0.06, 0.05));
    float price = saturate((0.006 - abs(tag.y + 0.002)) / pixel.y + 0.5) * step(abs(tag.x), 0.019) * (tag.x < 0.004 ? 0.62 : 0.4);
    strip = lerp(strip, lerp(card, 0.05, price), slip);
    albedo = lerp(albedo, strip, saturate(-y0 / pixel.y + 0.5));

    // Portes vitrées des armoires réfrigérées : un cadre tous les 66 cm, sa poignée, et le tube qui éclaire depuis le montant.
    if (style == SHELF_FRIDGE)
    {
        float door = (frac(at.x / 0.66 + frac(seed * 0.37)) - 0.5) * 0.66;
        float side = 0.33 - abs(door);
        albedo *= 0.8 + 0.7 * exp(-side / 0.1);
        float frame = max(0.026 - side, max(at.y - 1.99, 0.17 - at.y));
        albedo = lerp(albedo, 0.09, saturate(frame / pixel.x + 0.5));
        float grip = min(0.008 - abs(door - 0.27), 0.24 - abs(at.y - 1.1));
        albedo = lerp(albedo, 0.38, saturate(grip / pixel.x + 0.5) * saturate(1.5 - pixel.x / 0.02));
    }

#ifdef MAUS_LIGHT
    albedo = lerp(Luminance(albedo).xxx, albedo, 0.66);
#endif
    // Un rayon reçoit les tubes de plus près que le sol et les murs.
    return albedo * 1.15;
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

    // Taille du pixel sur la vitre, et ce qu'elle gagne par mètre de profondeur : prises ici, hors de toute branche. Puis sa taille en face du
    // regard, et la distance de l'œil à la vitre : ce qui est derrière la voit grandir avec le chemin.
    float2 blur = float2(length(fwidth(local)), length(fwidth(dir.xy / dir.z))) * 0.7;
    float pixel = fwidth(local.y) * 0.8;
#ifdef MAUS_RAYS
    // Un reflet : le chemin a commencé bien avant l'eau d'où ce rayon repart.
    float eye = max(length(p.World - CameraPos), 6.0);
#else
    float eye = max(length(p.World - CameraPos), 0.05);
#endif
    [branch]
    if (kind == 1.0)
    {
        return DinerRadiance(o, dir, trace, halfWidth, floorY, ceilY, depth, tone, h, p.Seed, blur);
    }

    float3 albedo = bright ? float3(0.5, 0.5, 0.48) : float3(0.07, 0.05, 0.04);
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
    else if (!bright)
    {
        albedo = rise > 0.12 && rise < 2.05 ? float3(0.05, 0.035, 0.03) : albedo;
    }
    else if (rise <= 0.12)
    {
        // Le socle des rayons, sali par les balais.
        albedo = 0.13;
    }
    else if (rise >= 2.05)
    {
        // Au-dessus des rayons : le bandeau de couleur du magasin, puis un mur jauni que les tubes n'éclairent pas partout pareil.
        float3 hue = 0.5 + 0.5 * cos(TAU * (h.z + float3(0.0, 0.33, 0.67)));
        float soft = blur.x + blur.y * hit.z;
        float joint = DinerEdge(1.2 * abs(frac(across / 1.2) - 0.5) - 0.588, soft) * saturate(0.024 / soft);
        hue *= lerp(1.12, 0.78, abs(rise - 2.24) / 0.14) * (1.0 - 0.35 * joint);
        float band = DinerEdge(0.14 - abs(rise - 2.24), soft);
        float stripe = DinerEdge(0.02 - abs(rise - 2.17), soft);
        albedo = float3(0.4, 0.39, 0.35) * lerp(0.6, 1.0, ValueNoise(float3(across * 0.9, rise * 1.3, p.Seed)));
        albedo = lerp(albedo, lerp(Luminance(hue).xxx, hue, 0.5) * 0.42, band);
        albedo = lerp(albedo, 0.55.xxx, stripe);
    }

    // Chaque magasin a son aménagement. La gondole du milieu n'est jamais une armoire réfrigérée ; le mur du fond d'une supérette en porte.
    int layout = bright ? ShelfArrangement(p.Seed) : SHELF_BAR;
    int middle = layout == SHELF_FRIDGE ? SHELF_BAGS : layout;

    // Gondole ou comptoir : un plan entre la vitrine et le fond, pour la profondeur.
    float zs = depth * (0.3 + 0.15 * h.y);
    float ts = zs / dir.z;
    float2 slab = o.xy + dir.xy * ts;
    float x0 = -halfWidth + 0.4 + h.z * max(halfWidth - 1.6, 0.0);
    float slabHeight = bright ? 0.15 + ShelfPitch[middle] * floor(1.45 / ShelfPitch[middle]) : 1.05;
    float near = ts < trace.x ? RectMask(slab, float2(x0, floorY), float2(x0 + 2.4, floorY + slabHeight)) : 0.0;
    float3 slabAlbedo = bright ? float3(0.13, 0.13, 0.13) : float3(0.12, 0.08, 0.05);

    // Un seul rayon de produits par pixel : celui de la gondole, sinon celui du mur touché. Au bar, les bouteilles du fond, éclairées par-derrière.
    bool inSlab = near > 0.5;
    float up = inSlab ? slab.y - floorY : rise;
    [branch]
    if (up > 0.12 && (inSlab ? bright : trace.y != 1.0 && up < 2.084 && (bright || (trace.y == 2.0 && up > 1.085))))
    {
        bool sideWall = !inSlab && trace.y == 0.0;
        float facing = sideWall ? max(abs(dir.x), 0.03) : dir.z;
        float2 slope = (sideWall ? dir.zy : dir.xy) / facing;
        float far = pixel * (eye + (inSlab ? ts : trace.x)) / eye;
        int style = inSlab ? middle : (layout == SHELF_MIXED && trace.y == 2.0 ? SHELF_FRIDGE : layout);
        // Un tirage par meuble, le même d'où qu'on le regarde : la gondole, le fond, un mur de côté, l'autre.
        float which = inSlab ? 9.0 : (sideWall ? (dir.x > 0.0 ? 3.0 : 0.0) : 5.0);
        float3 shelf = ShelfAlbedo(float2(inSlab ? slab.x : across, up), slope, float2(far / facing, far), style, p.Seed + which);
        slabAlbedo = inSlab ? shelf : slabAlbedo;
        albedo = inSlab || !bright ? albedo : shelf;
        emit = inSlab || bright ? emit : tone * 0.5 * shelf;
    }

    albedo = lerp(albedo, slabAlbedo, near);
    emit *= 1.0 - near;
    hit = lerp(hit, float3(slab, zs), near);

    // Lumière : plus forte en haut et près de la vitrine ; les boutiques feutrées ont des flaques de lumière sous leurs suspensions.
    float height01 = saturate((hit.y - floorY) / 3.0);
    float light = bright ? lerp(0.55, 1.0, height01) * lerp(1.0, 0.7, saturate(hit.z / depth)) : lerp(0.3, 0.8, height01 * height01) + 0.6 * near;
    // Exposée un cran sous la vitrine : seuls les tubes du plafond saturent, les rayons gardent leur détail.
    float3 c = albedo * tone * 0.42 * light + emit;

    // Affichettes scotchées sur la vitre d'un magasin, en bas ou sous l'imposte : la lumière du dedans passe à travers le papier.
    [branch]
    if (bright)
    {
        float slot = local.x / 0.92 + h.x * 5.0;
        float3 g = Hash33(float3(floor(slot), p.Seed, 41.0));
        float2 reach = lerp(float2(0.13, 0.18), float2(0.21, 0.29), g.y);
        float2 q = float2((frac(slot) - 0.5) * 0.92 + (g.z - 0.5) * 0.3, local.y - (g.y > 0.4 ? -size.y * 0.5 + 0.42 + 0.2 * g.z : 0.3 + 0.12 * g.z));
        q = float2(q.x + q.y * (g.z - 0.5) * 0.05, q.y - q.x * (g.z - 0.5) * 0.05);
        float rim = min(reach.x - abs(q.x), reach.y - abs(q.y));
        float sheet = DinerEdge(rim, max(blur.x, 1e-3)) * step(g.x, 0.42);
        float3 print = lerp(WallPrint(q / reach * 0.5 + 0.5, g.zxy, reach * 2.0, blur.x), 0.6, DinerEdge(0.016 - rim, blur.x));
        c = lerp(c, print * tone * 0.3, sheet);
    }

    return c;
}

// En deçà de cette distance (m), de vraies baies remplacent la façade peinte (VilleBuildings.MidDistance, × 0,7 en mode léger).
#ifdef MAUS_LIGHT
static const float PaintedFrom = 115.5;
#else
static const float PaintedFrom = 165.0;
#endif

// Part de RoomAverage que montre une vraie pièce (RoomRadiance) vue de biais, puis de face : sans rideau, rideaux, voilage, store.
static const float2 PaintedRoom[4] = { float2(0.25, 0.41), float2(0.46, 0.47), float2(0.6, 0.8), float2(0.44, 0.59) };

// Part de RoomAverage qui sort d'une vraie baie (VilleBuildingParts.Window, MatGlass) vue sous le même angle. De biais, le tableau et le cadre
// cachent un bord de la vitre, le montant du milieu (post) un bout de la moitié suivante, et la vitre laisse passer bien moins de lumière.
// view : vers l'œil ; size : largeur et hauteur de la baie (m) ; recess : retrait de la vitre derrière le mur (m).
float3 PaintedBay(float4 state, float3 view, float3 n, float2 size, float recess, float post)
{
    float facing = clamp(dot(view, n), 0.02, 1.0);
    float2 slant = abs(float2(abs(n.x) >= abs(n.z) ? view.z : view.x, view.y)) / facing;
    float2 shade = max(recess * slant, 0.055 + 0.03 * slant);
    float before = max(size.x * 0.5 - 0.03 * post - shade.x, 0.0);
    float after = max(size.x - 0.055 - max(size.x * 0.5 + (0.03 + 0.05 * slant.x) * post, shade.x), 0.0);
    float glass = (before + after) * max(size.y - 0.055 - shade.y, 0.0) / (size.x * size.y);
    float2 room = state.x == 1.0 ? PaintedRoom[(uint)state.z] : (state.x == 2.0 ? float2(0.17, 0.31) : float2(0.42, 0.5));
    return float3(0.86, 0.9, 0.88) * (0.96 * (1.0 - pow(1.0 - facing, 5.0)) * lerp(room.x, room.y, facing) * glass);
}

// Façade peinte (de loin, flancs, fond de ville) : baies d'après Trim.rgb (pas, étage, rez-de-chaussée et travées), Extra (origine, tailles).
// De près, de vraies baies prennent la place de celles d'un immeuble : à cet instant, les deux donnent la même lumière (VilleMursTests).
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

    // Dernières décimales du code (VilleBuildings.Encode) : le retrait de la vitre, plus 0,25 si un montant la coupe en deux. Le fond de la
    // ville (0 travée) reste peint à toute distance : ses fenêtres gardent la lumière moyenne de leurs pièces.
    float recess = max((code - wi) * 100.0 - h * 10.0, 0.0);
    float post = step(0.2475, recess);
    float4 state = RoomState(p.Seed, k, j);
    float3 light = RoomAverage(state)
        * (bays > 0.0 ? PaintedBay(state, normalize(CameraPos - p.World), n, float2(w, h), recess - 0.25 * post, post) : 0.9);

    // Rez-de-chaussée : une bande de vitrines, allumées ou fermées.
    float shopY = p.World.y;
    float cell = floor(a / 4.5);
    float3 hs = Hash33(float3(cell, p.Seed, 5.0));
    float shopBand = step(0.0, p.Trim.r) * saturate(min(shopY - 0.45, 2.8 - shopY) / by + 0.5) * saturate((abs(frac(a / 4.5) - 0.5) * 4.5 - 0.25) / bx + 0.5) * step(0.35, hs.x);
    float3 shopLight = lerp(float3(1.0, 0.75, 0.45), float3(0.85, 0.92, 1.0), step(0.6, hs.y)) * lerp(1.2, 2.4, hs.z);
#ifndef MAUS_RAYS
    // Vues d'aussi biais, les vraies vitrines se cachent derrière leurs piles : la bande s'éteint donc peu à peu, dans les trente derniers mètres
    // avant qu'elles ne la remplacent. Distance de l'œil au bout le plus proche de la façade, comme VilleKitBatch.SelectLevels ; sous un rayon,
    // un immeuble ne change jamais de niveau.
    float eye = abs(n.x) >= abs(n.z) ? CameraPos.z : CameraPos.x;
    float nearest = origin + direction * pitch * clamp((eye - origin) * direction / pitch, 0.0, bays);
    float away = length(float2(eye - nearest, dot(CameraPos - p.World, n)));
    shopLight *= bays > 0.0 ? smoothstep(PaintedFrom + 2.0, PaintedFrom + 32.0, away) : 1.0;
#endif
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
    WallLite = 1.0;
    VilleMaterial m = BuildingMaterial(input);
    return float4(KitMirrorColor(m, input.World), 1.0);
}
