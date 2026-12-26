// Benchmark MAUS, ville : les murs (briques, béton, enduit, carrelage), leur relief et leur vieillesse. Inclus par ville_materials.hlsli.
//
// Un mur se fait par couches : le support, ce qui le couvre encore (enduit, ciment du pied, peinture, reprises, affiches), puis ce que
// l'eau et la ville y ont laissé. Chaque immeuble a sa recette, choisie en C# (VilleWallRecipe) : sa photo, celle des briques rapportées,
// son âge, sa peinture. L'usure n'est pas semée partout : elle monte au pied du mur, à ses coins, sous la descente d'eau et par grandes
// taches ; ailleurs, le mur tient.
//
// Aucune photo ne se répète à l'œil. Les briques changent de morceau par bandes de quelques rangs, coupées dans les joints ; l'enduit et le
// béton lisent trois morceaux de la même photo et gardent celui qui tient encore, ou celui qui est tombé, selon l'usure voulue là.
#ifndef MAUS_VILLE_WALLS_HLSLI
#define MAUS_VILLE_WALLS_HLSLI

// Familles : mêmes numéros que MAT_BRICK à MAT_TILE (ville_kit.hlsli).
#define WALL_BRICK 0
#define WALL_CONCRETE 1
#define WALL_PLASTER 2
#define WALL_TILE 3

// Ce qui couvre le support, d'après la recette.
#define WALL_COAT_NONE 0
#define WALL_COAT_GROUND 1      // rez-de-chaussée peint
#define WALL_COAT_RENDER 2      // vieil enduit sur les briques, tombé par plaques
#define WALL_COAT_PAINT 3       // façade peinte en entier

// Colliers de la descente d'eau (m) : le premier, puis un tous les… Mêmes valeurs que VilleBuildingParts.
static const float WallCollarFirst = 0.9;
static const float WallCollarStep = 2.1;

// Lampe qui éclaire le mur de près, posée par le shader de la ruelle (xyz = place, w = force de son ombre). Sans elle, le lampadaire le plus
// proche.
static float4 WallLamp = float4(0.0, 0.0, 0.0, 0.0);

float4 WallMainLight(float3 world)
{
    if (WallLamp.w <= 0.0)
    {
        return MatMainLight(world);
    }

    float3 toLamp = WallLamp.xyz - world;
    return float4(toLamp / max(length(toLamp), 1e-3), WallLamp.w);
}

struct WallRecipe
{
    int Skin;           // photo des briques, coffrage du béton, enduit, format des carreaux
    int Other;          // photo des briques rapportées, dessin du carrelage
    int Coat;           // WALL_COAT_
    int Paint;          // couleur de la peinture
    float Wear;         // 0 sain, 1 en ruine
    float Dirt;         // 0 lavé, 1 noir de suie
    float PipeAtEnd;    // descente d'eau : 0 au début de la façade, 1 à la fin
    float Posters;      // affiches arrachées au rez-de-chaussée
    float Base;         // pied du mur refait au ciment
    float FacesZ;       // façade d'une rue transversale
    float Alone;        // pièce isolée (balcon, poteau) : coulée d'un seul tenant, sans joint de coffrage
};

// La recette voyage dans Trim.a : les réglages dans la partie entière, la saleté dans la fraction (VilleWallRecipe.Code). Partie entière
// nulle (balcon, poteau, fond de ville) : tout se déduit du tirage de la pièce.
WallRecipe WallReadRecipe(float code, float seed)
{
    float dirt = frac(max(code, 0.0));
    uint bits = (uint)max(code, 0.0);
    float alone = bits == 0u ? 1.0 : 0.0;
    if (bits == 0u)
    {
        bits = (HashU(asuint(seed) ^ 0x5E3Du) & 63u) | ((1u + (uint)(dirt * 5.0)) << 8);
    }

    WallRecipe w;
    w.Skin = (int)(bits & 7u);
    w.Other = (int)((bits >> 3) & 7u);
    w.Coat = (int)((bits >> 6) & 3u);
    w.Wear = ((bits >> 8) & 7u) / 7.0;
    w.Paint = (int)((bits >> 11) & 7u);
    w.PipeAtEnd = (bits >> 14) & 1u;
    w.Posters = (bits >> 15) & 1u;
    w.Base = (bits >> 16) & 1u;
    w.FacesZ = (bits >> 17) & 1u;
    w.Alone = alone;
    w.Dirt = dirt;
    return w;
}

// Cinq photos de briques, cinq coffrages, trois enduits : un tirage de 0 à 7 y retombe toujours.
int WallAmong(int pick, uint count)
{
    return (int)((uint)pick % count);
}

// Où est ce point sur sa façade : ce qui décide de l'eau, des chocs et de l'abri.
struct WallSite
{
    float Known;        // 1 si la pièce porte la grille de sa façade (MatReadOpenings) et regarde la rue
    float Top;          // haut du mur (m)
    float Ground;       // plancher du premier étage (m)
    float Edge;         // distance au bout de la façade (m)
    float Pipe;         // place par rapport à la descente d'eau (m, signée)
    float Corner;       // distance à l'arête verticale la plus proche de la pièce (m)
    float4 Span;        // bords de la pièce sur le mur (m) : x0, y0, x1, y1 ; très loin s'ils sont inconnus
    MatOpenings Openings;
};

WallSite WallSiteUnknown(float top)
{
    WallSite s;
    s.Known = 0.0;
    s.Top = top;
    s.Ground = 4.0;
    s.Edge = 50.0;
    s.Pipe = 50.0;
    s.Corner = 50.0;
    s.Span = float4(-1e5, -1e5, 1e5, 1e5);
    s.Openings = (MatOpenings)0;
    return s;
}

// trim, extra : ce que porte la pièce (voir MatReadOpenings).
WallSite WallReadSite(float3 world, float3 n, float3 trim, float2 extra, float top, WallRecipe w)
{
    WallSite s = WallSiteUnknown(top);
    MatOpenings g;
    bool grid = MatReadOpenings(trim, extra, g);
    s.Openings = g;
    bool facesX = abs(n.x) >= abs(n.z);
    if (grid && abs(n.y) < 0.5 && facesX == (w.FacesZ < 0.5))
    {
        // La façade déborde de 0,6 m de part et d'autre de ses travées (VilleBuildings) ; la descente d'eau est à 14 cm d'un bout.
        float u = ((facesX ? world.z : world.x) - g.Origin) * g.Direction + 0.6;
        float width = g.Bays * g.Pitch + 1.2;
        s.Known = 1.0;
        s.Ground = g.Ground;
        // Un flanc (pas négatif) ou un mur sans nombre de travées n'a ni bout connu ni descente d'eau.
        bool front = trim.r > 0.0 && g.Bays > 0.5;
        s.Edge = front ? min(u, width - u) : 50.0;
        s.Pipe = front ? u - (w.PipeAtEnd > 0.5 ? width - 0.14 : 0.14) : 50.0;
    }

    return s;
}

// Une ligne fine d'après sa distance (m), comme MatLine, avec la taille du pixel déjà connue : permise dans une branche.
float WallLine(float distanceToLine, float width, float pixel)
{
    float blur = max(pixel, 0.0006);
    return (1.0 - smoothstep(width - blur, width + blur, distanceToLine)) * min(1.0, width / blur);
}

// Tirage de 0 à 1 le long d'une suite de nombres entiers, bien étalé et bon marché.
float WallPick(float a, float b)
{
    return frac(a * 0.75487766 + b * 0.56984029);
}

// L'usure à cet endroit, de 0 à 1 : le pied prend les chocs et l'eau qui rebondit, les coins s'écornent, une descente percée ronge le mur
// autour d'elle ; le reste vient par grandes taches.
float WallWorn(float2 p, WallRecipe w, WallSite s, float large, float medium)
{
    float foot = smoothstep(1.5, 0.15, p.y);
    float leak = exp(-abs(s.Pipe) * 3.2) * smoothstep(0.35, 0.75, WallPick(floor(p.y / 2.4), s.Top));
    float crown = smoothstep(1.6, 0.0, s.Top - p.y);
    float place = foot * 0.34 + leak * 0.75 + crown * 0.2 + smoothstep(0.3, 0.0, s.Corner) * 0.18 + smoothstep(0.8, 0.0, s.Edge) * 0.15;
    float cloud = smoothstep(0.42, 0.8, large * 0.62 + medium * 0.38);
    return saturate(w.Wear * (cloud * 0.95 + place * 0.9 + 0.08) + place * 0.12);
}

// ---------------------------------------------------------------------------------------------------------------
// Les briques.
// ---------------------------------------------------------------------------------------------------------------

// Rangs de chaque photo de briques et place de ses joints, mesurés dessus ; hauteur d'un rang au mur, joint compris (m) ; couleur de son
// mortier. À l'échelle de leur photo, trois de ces murs auraient des rangs de neuf centimètres : une vraie brique en fait à peine sept.
static const float WallRows[5] = { 21.0, 20.0, 22.0, 30.0, 19.0 };
static const float WallCourse[5] = { 0.071, 0.07, 0.0705, 0.067, 0.078 };
static const float WallPhase[5] = { 0.023, 0.117, 0.93, 0.117, 0.055 };
static const float3 WallMortar[5] =
{
    float3(0.19, 0.095, 0.052), float3(0.25, 0.186, 0.127), float3(0.196, 0.16, 0.124), float3(0.38, 0.29, 0.21), float3(0.2, 0.13, 0.078),
};

struct WallBricks
{
    int Scan;           // photo lue ici
    float Zoom;         // mètres de photo par mètre de mur
    float2 Shift;       // place dans la photo : p × Zoom + Shift
    float4 Box;         // bords du morceau (m) : x0, y0, x1, y1 ; ce sont des joints
    float Tone;         // cuisson du morceau
    float Sunk;         // brique enfoncée ou rongée (m)
    float Hole;         // brique absente : profondeur du trou (m)
    float Deep;         // profondeur du relief, à l'échelle du mur (m)
    float Fill;         // part du relief gardée : 1, moins si les joints sont refaits à ras
};

// Une photo posée au rang voulu : ses joints tombent sur ceux du mur (rows : rangs de décalage).
void WallLay(inout WallBricks c, int scan, float course, float phase, float2 pick)
{
    float own = ScanSize[scan] / WallRows[scan];
    c.Scan = scan;
    c.Zoom = own / course;
    c.Deep = ScanDepth[scan] / c.Zoom;
    c.Shift = float2(pick.x * ScanSize[scan], (phase - WallPhase[scan] + floor(pick.y * WallRows[scan])) * own);
}

// Le morceau de photo qui couvre un point du mur. Des bandes de quatre à huit rangs, coupées tous les 1,3 m environ en harpe (chaque rang
// avance ou recule de quelques demi-briques) : aucune coupe ne passe à travers une brique sans un joint, ni ne se lit comme une ligne. Une
// seconde photo prend le relais par taches (un mur ouvert puis rebouché) ; quelques briques isolées ont été changées, se sont enfoncées ou
// manquent. span : bords de la pièce, où rien de cela n'a la place de tenir.
WallBricks WallBricksAt(float2 p, WallRecipe w, float4 span, float seed, float salt, float worn)
{
    int first = WallAmong(w.Skin, 5u);
    int second = WallAmong(w.Other, 5u);
    float course = WallCourse[first];
    float length = course * 3.15;
    float phase = WallPhase[first];
    float r = p.y / course + phase;
    float row = floor(r);
    float odd = row - 2.0 * floor(row * 0.5);

    float band = floor(row / 6.0);
    float low = band * 6.0 + floor(WallPick(band, salt) * 3.0);
    band -= row < low ? 1.0 : 0.0;
    float y0 = band * 6.0 + floor(WallPick(band, salt) * 3.0);
    float y1 = band * 6.0 + 6.0 + floor(WallPick(band + 1.0, salt) * 3.0);

    float tooth = (odd * 0.5 + floor(WallPick(row, salt + 3.0) * 2.99)) * length + (WallPick(row, salt + 5.0) - 0.5) * 0.03;
    float slide = WallPick(band, salt + 7.0);
    float x = (p.x - tooth) / 1.3 + slide;
    float column = floor(x);
    column -= x - column < 0.4 * WallPick(column, band) ? 1.0 : 0.0;
    float x0 = column + 0.4 * WallPick(column, band);
    float x1 = column + 1.0 + 0.4 * WallPick(column + 1.0, band);

    WallBricks c = (WallBricks)0;
    float3 k = Hash33(float3(column, band, seed + 3.0));
    float patch = MatConcreteMap.SampleLevel(AnisoWrap, float2(column * 0.137, band * 0.071) + salt, 2.0).a;
    WallLay(c, patch > lerp(0.86, 0.6, w.Wear) ? second : first, course, phase, k.xy);
    c.Box = float4((x0 - slide) * 1.3 + tooth, (y0 - phase) * course, (x1 - slide) * 1.3 + tooth, (y1 - phase) * course);
    c.Tone = lerp(0.86, 1.12, k.z);
    c.Sunk = 0.0;
    c.Hole = 0.0;
    c.Fill = 1.0;

    // Une brique à part : plus souvent là où le mur souffre, jamais sur une pile étroite ni coupée par l'arête de la pièce.
    float b = (p.x - tooth) / length + WallPick(row, salt + 1.0);
    float brick = floor(b);
    float3 u = Hash33(float3(brick, row, seed + 11.0));
    float x2 = (brick - WallPick(row, salt + 1.0)) * length + tooth;
    float4 box = float4(x2, (row - phase) * course, x2 + length, (row + 1.0 - phase) * course);
    bool whole = span.z - span.x > 0.62 && all(box.xy > span.xy + 0.012) && all(box.zw < span.zw - 0.012);
    if (WallLite < 0.5 && whole && u.x < 0.012 + 0.085 * worn)
    {
        c.Box = box;
        float3 q = Hash33(float3(brick, row, seed + 19.0));
        if (u.y < 0.56)
        {
            WallLay(c, u.z < 0.6 ? second : first, course, phase, q.xy);
            c.Tone = lerp(0.66, 1.2, q.z);
        }
        else if (u.y < 0.8 || worn < 0.3)
        {
            c.Sunk = lerp(0.002, 0.007, q.x);
            c.Tone = lerp(0.7, 1.0, q.z);
        }
        else
        {
            c.Hole = lerp(0.045, 0.09, q.x);
        }
    }

    return c;
}

// Joint dessiné au bord d'un morceau, au creux du relief de la photo : de la largeur des autres, et comme eux jamais tiré au cordeau. Les
// deux morceaux qu'il sépare le voient serpenter ensemble.
float WallSeam(float2 p, WallBricks c, float height)
{
    float2 stray = sin(p.yx * float2(61.0, 47.0) + p * 9.0) * 0.002;
    float4 e = abs(float4(p - c.Box.xy - stray, c.Box.zw + stray - p));
    return 1.0 - smoothstep(0.002, 0.006, min(min(e.x, e.y), min(e.z, e.w)) + (height - 0.75) * 0.01);
}

float WallBrickDepth(float2 p, float pixel, WallBricks c)
{
    float h = ScanHeight(c.Scan, p * c.Zoom + c.Shift, pixel * c.Zoom);
    float depth = c.Deep * c.Fill;
    return max((1.0 - h) * depth, WallSeam(p, c, h) * min(depth * 0.45, 0.009)) + c.Sunk;
}

// Le regard descend dans le relief des briques jusqu'à le toucher (même principe que MatParallax, avec une seule lecture par pas), puis
// remonte vers le lampadaire le plus proche pour l'ombre des arêtes. bare : 0 sous un enduit, où il n'y a rien à voir.
MatRelief WallBrickRelief(MatFrame f, float3 world, float pixel, WallBricks c, float bare)
{
    MatRelief r;
    r.P = f.P;
    r.Shift = 0.0;
    r.Depth = 0.0;
    r.Shadow = 1.0;
    r.Slope = 0.0;
    r.Pixel = pixel;
    r.Detail = 0.0;
#if !defined(MAUS_LIGHT) && !defined(MAUS_RAYS)
    r.Detail = WallLite > 0.5 || bare <= 0.0 ? 0.0 : saturate(1.7 - pixel / 0.006);
    [branch]
    if (r.Detail > 0.0)
    {
        float most = c.Deep * c.Fill + c.Sunk;
        float3 v = normalize(world - CameraPos);
        float2 slope = float2(dot(v, f.Along), dot(v, f.Up)) / max(-dot(v, f.N), 0.09);
        float spanned = most * length(slope) / pixel;
        float march = saturate((spanned - 0.4) / 0.8);
        float2 p = f.P;
        float surface = WallBrickDepth(p, pixel, c);
        [branch]
        if (march > 0.0)
        {
            float steps = clamp(ceil(spanned * 0.75), 5.0, 15.0);
            float stepDepth = most / steps;
            float d = 0.0;
            float2 before = p;
            float gap = surface;
            float s = surface;
            [loop]
            for (float i = 0.0; i < steps && s > d; i += 1.0)
            {
                before = p;
                gap = s - d;
                p += slope * stepDepth;
                d += stepDepth;
                s = WallBrickDepth(p, pixel, c);
            }

            // Une reprise par sécante entre le dernier pas au-dessus et le premier en dessous.
            float under = s - d;
            float w = saturate(gap / max(gap - under, 1e-6));
            float2 mid = lerp(before, p, w);
            float middle = d - stepDepth * (1.0 - w);
            float left = WallBrickDepth(mid, pixel, c) - middle;
            float2 a = left > 0.0 ? mid : before;
            float2 z = left > 0.0 ? p : mid;
            float ga = left > 0.0 ? left : gap;
            float gz = left > 0.0 ? under : left;
            p = lerp(f.P, lerp(a, z, saturate(ga / max(ga - gz, 1e-6))), march);
        }

        // Quatre lectures autour du point vu : leur moyenne est sa profondeur, leurs écarts sa pente.
        float e = max(pixel, 0.0012);
        float4 around = float4(WallBrickDepth(p + float2(e, 0.0), pixel, c), WallBrickDepth(p - float2(e, 0.0), pixel, c),
            WallBrickDepth(p + float2(0.0, e), pixel, c), WallBrickDepth(p - float2(0.0, e), pixel, c));
        surface = dot(around, 0.25);
        r.P = p;
        r.Shift = p - f.P;
        r.Depth = surface;
        r.Slope = (around.xz - around.yw) / (2.0 * e) * r.Detail;

        float4 light = WallMainLight(world);
        float3 lt = float3(dot(light.xyz, f.Along), dot(light.xyz, f.Up), dot(light.xyz, f.N));
        [branch]
        if (lt.z > 0.03 && light.w > 0.0 && surface > 0.0008)
        {
            float2 toward = lt.xy / lt.z;
            toward *= min(1.0, 5.0 / max(length(toward), 1e-4));
            float blocked = 0.0;
            [loop]
            for (float s = 1.0; s <= 4.0; s += 1.0)
            {
                float rise = surface * s / 4.0;
                blocked = max(blocked, saturate((surface - rise - WallBrickDepth(p + toward * rise, pixel, c)) / (most * 0.12)) * (1.0 - 0.13 * s));
            }

            r.Shadow = 1.0 - blocked * light.w * r.Detail;
        }
    }
#endif
    return r;
}

// Le trou d'une brique absente, tracé comme une petite chambre : place vue, normale, ombre du fond. box : bords du trou.
struct WallHole
{
    float2 P;
    float3 Normal;
    float Dark;
};

WallHole WallLookInto(MatFrame f, float3 world, float4 box, float depth)
{
    WallHole o;
    float3 v = normalize(world - CameraPos);
    float3 t = float3(dot(v, f.Along), dot(v, f.Up), -dot(v, f.N));
    t.z = max(t.z, 0.05);
    float2 wall = float2(t.x > 0.0 ? box.z : box.x, t.y > 0.0 ? box.w : box.y);
    float2 reach = abs(wall - f.P) / max(abs(t.xy), 1e-4);
    float back = depth / t.z;
    float hit = min(min(reach.x, reach.y), back);
    o.P = f.P + t.xy * hit;
    float deep = saturate(hit * t.z / depth);
    o.Normal = hit == back ? f.N : (reach.x < reach.y ? f.Along * (t.x > 0.0 ? -1.0 : 1.0) : f.Up * (t.y > 0.0 ? -1.0 : 1.0));
    o.Normal = normalize(o.Normal + f.N * 0.35);
    // Il fait noir au fond, et plus encore dans les angles.
    float2 e = min(o.P - box.xy, box.zw - o.P);
    float corner = hit == back ? smoothstep(0.0, 0.035, min(e.x, e.y)) : 0.7;
    o.Dark = lerp(0.75, 0.2, deep) * lerp(0.45, 1.0, corner);
    return o;
}

// Fissure en escalier : elle monte le long des joints, une demi-brique à la fois. Rend sa largeur couverte (0-1). Une par morceau de mur de
// 4,3 m, là où il y en a une.
float WallStairCrack(float2 p, float course, float phase, float seed, float salt, float worn, float pixel)
{
    float cell = floor(p.x / 4.3 + salt);
    float3 h = Hash33(float3(cell, seed, 47.0));
    float r = p.y / course + phase;
    float row = floor(r);
    float lean = h.x < 0.5 ? -1.0 : 1.0;
    float2 way = row.xx + float2(0.0, 1.0);
    float foot = (cell - salt + 0.25 + 0.5 * h.y) * 4.3;
    // Le chemin : une demi-brique par rang, avec des paliers où il monte tout droit.
    float2 x = foot + lean * (way - 12.0 - 40.0 * h.z) * course + (float2(WallPick(way.x, h.x), WallPick(way.y, h.x)) - 0.5) * 0.2;
    float upright = abs(p.x - x.x);
    float edge = r - row;
    float across = p.x > min(x.x, x.y) && p.x < max(x.x, x.y) ? (1.0 - edge) * course : 1.0;
    float width = 0.0035 * saturate(worn * 2.2 - 0.35) * lerp(0.5, 1.5, WallPick(row, h.y));
    float seen = max(width, pixel * 0.6);
    return smoothstep(seen, seen * 0.3, min(upright, across)) * saturate(width / seen) * step(0.0008, width) * step(0.4, h.y);
}

// ---------------------------------------------------------------------------------------------------------------
// Les photos sans motif, par morceaux : enduit, béton.
// ---------------------------------------------------------------------------------------------------------------

// Trois morceaux de la même photo, droits ; prefer choisit entre eux d'après leur rang d'usure : négatif, celui qui tient encore ; positif,
// celui qui est tombé. On ne voit donc jamais qu'un vrai morceau de photo, avec l'usure voulue à cet endroit.
ScanTexel WallPieces(int scan, float2 p, float4 grad, float seed, float prefer)
{
    ScanHex h = ScanHexAt(p, ScanSize[scan] * 0.55, seed, 0.0);
    if (WallLite > 0.5)
    {
        // Le morceau le plus proche, seul ; son rang d'usure glisse d'autant que le choix entre trois l'aurait déplacé.
        float2 nearest = h.Weight.x >= max(h.Weight.y, h.Weight.z) ? h.A : (h.Weight.y >= h.Weight.z ? h.B : h.C);
        ScanTexel one = ScanRead(scan, nearest, grad);
        one.Order = saturate(one.Order + clamp(prefer * 0.025, -0.35, 0.35));
        return one;
    }

    // La forme des trois d'abord : elle porte leur rang d'usure. La couleur, seulement de ceux qu'on verra, un ou deux le plus souvent.
    float4 g = float4(grad.x, -grad.y, grad.z, -grad.w) / ScanSize[scan];
    float3x3 place = float3x3(ScanPlace(scan, h.A), ScanPlace(scan, h.B), ScanPlace(scan, h.C));
    float3x4 shape = float3x4(ScanShapeMap.SampleGrad(AnisoWrap, place[0], g.xy, g.zw), ScanShapeMap.SampleGrad(AnisoWrap, place[1], g.xy, g.zw), ScanShapeMap.SampleGrad(AnisoWrap, place[2], g.xy, g.zw));
    float3 w = h.Weight * exp2(float3(shape[0].a, shape[1].a, shape[2].a) * prefer);
    w /= max(w.x + w.y + w.z, 1e-6);
    w = max(w - 0.03, 0.0);
    w /= max(w.x + w.y + w.z, 1e-6);
    float4 color = 0.0;
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        [branch]
        if (w[i] > 0.0)
        {
            color += ScanColorMap.SampleGrad(AnisoWrap, place[i], g.xy, g.zw) * w[i];
        }
    }

    return ScanUnpack(color, mul(w, shape));
}

// Le rang d'usure seul, une lecture : la photo est tordue de quelques décimètres pour ne pas montrer son retour.
float WallOrder(int scan, float2 p, float4 grad, float salt, float2 bend)
{
    float2 q = p + (bend - 0.5) * 0.7 + salt * float2(0.731, 0.417);
    float3 place = ScanPlace(scan, q);
    float4 g = float4(grad.x, -grad.y, grad.z, -grad.w) / ScanSize[scan];
    return ScanShapeMap.SampleGrad(AnisoWrap, place, g.xy, g.zw).a;
}

// Une surface à matière en cours : ce que chaque couche recouvre ou laisse voir.
struct WallFace
{
    float3 Color;
    float Rough;
    float2 Tilt;        // normale dans le repère du mur
    float Porous;       // 1 boit la pluie, 0 la laisse perler
    float Hollow;       // 1 au fond d'un joint ou d'un creux : la saleté y reste
};

// Ciment : gris, plus ou moins beige, avec le grain et les taches de la photo de béton.
WallFace WallCement(float2 p, float4 grad, float seed, float3 tone)
{
    ScanTexel t = WallPieces(SCAN_CONCRETEDIRTY, p, grad, seed, -9.0);
    WallFace c;
    c.Color = tone * clamp(t.Color / float3(0.257, 0.235, 0.195), 0.45, 1.6);
    c.Rough = t.Rough;
    // Le relief de cette photo est celui d'une dalle : sur un mur éclairé en rasant, tout entier, il ferait de l'écorce.
    c.Tilt = t.Tilt * 0.5;
    c.Porous = 0.9;
    c.Hollow = 0.0;
    return c;
}

// ---------------------------------------------------------------------------------------------------------------
// Le béton.
// ---------------------------------------------------------------------------------------------------------------

// Empreinte du coffrage. xy : numéro du panneau, z : distance à son bord (m), w : distance au trou de banche le plus proche (m).
float4 WallForm(float2 p, int skin, float salt)
{
    float2 size = skin == 1 ? float2(2.4, 0.135) : (skin == 2 ? float2(3.1, 1.28) : (skin == 3 ? float2(0.4, 0.2) : (skin == 4 ? float2(1.2, 2.45) : float2(1.82, 0.91))));
    float2 q = p / size + float2(WallPick(salt, 1.0), WallPick(salt, 2.0));
    float row = floor(q.y);
    q.x += skin == 1 ? WallPick(row, salt) * 3.0 : (skin == 3 ? 0.5 * (row - 2.0 * floor(row * 0.5)) : 0.0);
    float2 cell = floor(q);
    float2 c = (q - cell - 0.5) * size;
    float2 e = size * 0.5 - abs(c);
    float2 tie = float2(abs(abs(c.x) - 0.45), abs(c.y) - 0.23);
    float hole = skin == 0 ? length(tie) : 1.0;
    return float4(cell, min(e.x, e.y), hole);
}

// Béton brut. skin : 0 panneaux et trous de banche, 1 planches, 2 levées, 3 parpaings, 4 et plus gravillons lavés.
WallFace WallConcrete(float2 p, float4 grad, float pixel, WallRecipe w, float seed, float salt, float3 tint)
{
    int skin = WallAmong(w.Skin, 5u);
    float4 form = w.Alone > 0.5 ? float4(0.0, 0.0, 9.0, 1.0) : WallForm(p, skin, salt);
    float3 h = Hash33(float3(form.xy, seed));
    float3 tone = tint * lerp(float3(0.27, 0.262, 0.245), float3(0.36, 0.35, 0.325), WallPick(salt, 5.0));
    WallFace c = WallCement(p + h.xy * (skin == 3 ? 7.0 : 1.7), grad, seed, tone);
    float seen = saturate(1.6 - pixel / 0.012);

    // Chaque panneau a pris sa couleur : le ciment, l'huile du coffrage, le jour où il a été coulé.
    c.Color *= lerp(1.0, lerp(0.74, 1.14, h.z), skin == 3 ? 0.8 : (skin == 1 ? 0.55 : 0.4)) * lerp(0.95.xxx, float3(1.03, 1.0, 0.93), h.x);
    float groove = WallLine(form.z, skin == 3 ? 0.0055 : 0.003, pixel);
    c.Color *= lerp(1.0, skin == 3 ? 0.62 : 0.42, groove * (skin == 1 ? 0.6 : 1.0));
    c.Hollow = groove;

    if (skin == 1 && WallLite < 0.5)
    {
        // Planches : le fil du bois est resté dans le ciment.
        float grain = MatConcreteGrad(float2(p.x * 0.35, p.y * 5.0 + h.x * 3.0), grad, float2(0.35, 5.0)).a;
        c.Color *= lerp(1.0, lerp(0.8, 1.14, grain), seen);
        c.Tilt.y += (h.y - 0.5) * 0.06 * seen + (grain - 0.5) * 0.16 * saturate(1.5 - pixel / 0.004);
    }
    else if (skin == 4)
    {
        // Gravillons lavés : la photo des gravats, trois fois plus petite, sur le ciment.
        ScanTexel stones = ScanRead(SCAN_RUBBLE, p * 3.4 + h.xy * 5.0, grad * 3.4);
        c.Color = lerp(tone * 0.9, stones.Color * tint * 1.05, 0.85) * lerp(0.8, 1.1, h.z);
        c.Tilt = stones.Tilt * 0.8;
        c.Rough = 0.8;
        c.Hollow = max(c.Hollow, smoothstep(0.35, 0.05, stones.Order) * seen);
        c.Color *= lerp(1.0, 0.5, groove);
    }

    // Trous de banche : trois centimètres, noirs, quelques-uns rebouchés d'un mortier plus clair qui a coulé un peu.
    float hole = smoothstep(0.0155 + pixel * 0.7, 0.0135 - pixel * 0.7, form.w) * saturate(0.016 / max(pixel, 1e-4));
    hole *= 1.0 - w.Alone;
    float plug = step(0.45, WallPick(floor(p.x / 0.9) * 3.0 + floor(p.y / 0.455), salt));
    c.Color = lerp(c.Color, plug > 0.5 ? c.Color * 1.22 + 0.02 : 0.012.xxx, hole * (plug > 0.5 ? 0.7 : 0.95));
    float halo = smoothstep(0.06, 0.015, form.w) * (1.0 - hole);
    c.Color *= lerp(1.0, 0.86, halo * seen);
    return c;
}

// Éclat de béton : la peau est partie sur deux à trois centimètres, les fers rouillés se voient au fond et saignent en dessous.
void WallSpall(inout WallFace c, float2 p, float4 grad, float salt, float share, float2 bend, float2 slope)
{
    float order = WallOrder(SCAN_PLASTERFALLEN, p * 1.35, grad * 1.35, salt + 4.0, bend);
    float open = ScanWorn(order, share, 0.012);
    [branch]
    if (open > 0.0)
    {
        // Vue décalée au fond de l'éclat ; là où elle repasse sous la peau, on voit sa tranche, plus claire.
        float2 q = p + slope * 0.022;
        float behind = ScanWorn(WallOrder(SCAN_PLASTERFALLEN, q * 1.35, grad * 1.35, salt + 4.0, bend), share, 0.03);
        ScanTexel stones = ScanRead(SCAN_RUBBLE, q * 2.6 + salt, grad * 2.6);
        float3 inside = Luminance(stones.Color) * float3(1.08, 1.0, 0.88) * lerp(0.75, 1.1, stones.Height);
        float2 tilt = stones.Tilt * 1.3;

        // Les fers : verticaux tous les 18 cm, un horizontal de temps en temps, gonflés par la rouille.
        float2 bar = float2(abs(frac(q.x / 0.18 + WallPick(salt, 8.0)) - 0.5) * 0.18, abs(frac(q.y / 0.31 + WallPick(salt, 9.0)) - 0.5) * 0.31);
        float round = saturate(1.0 - min(bar.x, bar.y) / 0.0075);
        float iron = smoothstep(0.0, 0.25, round);
        float flake = MatConcreteGrad(q * 6.0, grad, 6.0).a;
        inside = lerp(inside, lerp(float3(0.085, 0.028, 0.011), float3(0.24, 0.092, 0.034), flake), iron);
        inside = lerp(inside, inside * float3(0.9, 0.55, 0.34), smoothstep(0.05, 0.0, min(bar.x, bar.y)) * 0.6);
        float3 flank = c.Color * 1.18;
        c.Color = lerp(c.Color, lerp(flank, inside * lerp(0.55, 1.0, behind), behind), open);
        c.Rough = lerp(c.Rough, 0.95, open);
        c.Tilt = lerp(c.Tilt, tilt, open);
        c.Hollow = lerp(c.Hollow, 0.5, open);
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Le carrelage.
// ---------------------------------------------------------------------------------------------------------------

// Formats, joint compris : largeur, hauteur, décalage d'un rang sur deux, joint (m). Le dernier est celui de la photo.
static const float4 WallTiles[8] =
{
    float4(0.233, 0.066, 0.5, 0.007), float4(0.1, 0.05, 0.0, 0.005), float4(0.05, 0.05, 0.0, 0.005), float4(0.066, 0.233, 0.0, 0.007),
    float4(0.115, 0.066, 0.5, 0.0065), float4(0.1015, 0.1015, 0.0, 0.0035), float4(0.3, 0.15, 0.5, 0.005), float4(0.10048, 0.05024, 0.0, 0.0),
};

// Ce que le temps a fait à un carreau tout seul : fendu, écorné, changé, sorti du rang.
struct WallTileFate
{
    float3 Tint;
    float Crack;        // trait de la fente
    float Chip;         // coin parti : la terre cuite se voit
    float Loose;        // 1 : il a bougé, son joint est ouvert
    float2 Tilt;
};

// c : place dans le carreau depuis son milieu (m) ; often : combien de carreaux y passent (1 en vingt environ pour 1) ; k et r : ses tirages.
WallTileFate WallTileOdd(float2 c, float2 size, float often, float pixel, float3 k, float3 r)
{
    WallTileFate o;
    o.Tint = 1.0;
    o.Crack = 0.0;
    o.Chip = 0.0;
    o.Loose = 0.0;
    o.Tilt = 0.0;
    if (r.y < 0.045 * often)
    {
        // Fendu d'un bord à l'autre : les deux morceaux ne sont plus tout à fait à plat.
        float2 across = float2(cos(r.x * PI), sin(r.x * PI));
        float side = dot(c, across) - (k.z - 0.5) * 0.5 * min(size.x, size.y) + 0.0012 * sin(dot(c, float2(-across.y, across.x)) * 420.0);
        o.Crack = WallLine(abs(side), 0.0007, pixel);
        o.Tilt = across * (side > 0.0 ? 0.012 : -0.012);
        o.Tint = side > 0.0 ? 0.9 : 1.0;
    }
    else if (r.y < 0.1 * often)
    {
        float2 corner = size * 0.5 * float2(k.x < 0.5 ? -1.0 : 1.0, k.y < 0.5 ? -1.0 : 1.0);
        float2 d = c - corner;
        float away = length(d * float2(1.0, 0.7 + 0.7 * r.x)) + 0.0015 * sin(d.x * 1300.0 + 9.0 * k.z) - lerp(0.006, 0.02, k.z * k.z);
        o.Chip = saturate(0.5 - away / max(pixel, 0.0006));
    }

    if (r.z < 0.04 * often)
    {
        // Changé par un autre, faute d'avoir retrouvé le même : plus clair et plus froid, ou d'une cuisson plus sombre.
        o.Tint *= k.z < 0.45 ? float3(1.45, 1.42, 1.34) : float3(0.6, 0.58, 0.6);
    }
    else if (r.z < 0.11 * often)
    {
        // Penché à peine : trempé, il renverrait sinon toute la lampe voisine, tout blanc à côté de voisins presque noirs.
        o.Loose = 1.0;
        o.Tilt += (k.xy - 0.5) * 0.045;
    }

    return o;
}

// Carrelage : émail lisse ou grès, chaque carreau un peu de travers et d'une autre cuisson. Des groupes entiers sont tombés et montrent le
// mortier ; d'autres ont été remplacés sans retrouver la teinte. Posé à la main : les rangs ondulent, aucun joint n'a tout à fait la largeur
// du suivant, et par-ci par-là un carreau seul manque, s'est fendu, écorné ou décollé.
WallFace WallTiling(float2 p, float4 grad, float pixel, WallRecipe w, WallSite s, float seed, float salt, float3 tint, float medium)
{
    float4 shape = WallTiles[w.Skin];
    bool photo = w.Skin == 7;
    p += photo ? 0.0 : float2(0.0024 * sin(p.y * 1.7 + salt * 1.3), 0.003 * sin(p.x * 1.9 + salt) + 0.0016 * sin(p.x * 4.7 + salt * 2.0));
    float2 q = p / shape.xy;
    float row = floor(q.y);
    q.x += shape.z * (row - 2.0 * floor(row * 0.5));
    float2 cell = floor(q);
    float2 c = (q - cell - 0.5) * shape.xy;
    float2 at = p - c;
    float3 h = Hash33(float3(cell, seed));
    float3 k = Hash33(float3(cell, seed + 71.0));
    float3 r = Hash33(float3(cell, seed + 113.0));
    c -= (k.xy - 0.5) * shape.w * 0.5;
    float2 e = shape.xy * 0.5 - abs(c);
    float edge = min(e.x, e.y);
    float seen = saturate(1.7 - pixel * 2.4 / min(shape.x, shape.y));

    // L'usure se lit au milieu du carreau : il tient ou il est tombé, jamais à moitié.
    float2 slipped = float2(at.x, at.y + at.x * 0.381966);
    float cluster = MatConcreteMap.SampleLevel(AnisoWrap, slipped / 5.3 + salt, 4.0).a;
    float tight = MatConcreteMap.SampleLevel(AnisoWrap, slipped / 1.9 + salt, 2.0).a;
    float worn = WallWorn(at, w, s, cluster, tight);
    float loose = worn * 0.52 + (tight - 0.5) * 0.62 + (h.x - 0.5) * 0.24;
    // Un carreau seul tombe aussi, ou un petit paquet de quatre : la colle a lâché derrière eux.
    float often = photo ? 0.0 : lerp(0.9, 1.8, worn) * saturate(shape.x * shape.y / 0.0045);
    float pack = Hash31(float3(floor(cell * 0.5), seed + 151.0));
    bool fallen = loose > 0.52 || r.x < 0.009 * often * seen || (pack < 0.006 * often * seen && h.y < 0.8);
    WallTileFate fate = WallTileOdd(c, shape.xy, often * step(WallLite, 0.5) * step(0.01, seen), pixel, k, r);

    // Remplacés : une bande de mur reprise d'un coup, dans la teinte du marchand d'à côté.
    float2 repair = floor(at / float2(2.3, 1.7) + WallPick(salt, 3.0));
    float3 fix = Hash33(float3(repair, seed + 23.0));
    float2 inner = frac(at / float2(2.3, 1.7) + WallPick(salt, 3.0));
    bool replaced = fix.x < 0.07 + 0.2 * w.Wear && all(inner > fix.yz * 0.45) && all(inner < 0.55 + fix.zy * 0.45);

    WallFace o;
    float joint = 1.0 - smoothstep(shape.w * 0.5 - max(pixel, 0.0004), shape.w * 0.5 + max(pixel, 0.0009), edge);
    joint = lerp(shape.w / min(shape.x, shape.y) * 1.6, joint, seen);
    float3 glaze = tint;
    if (photo)
    {
        // Le carrelage de la photo : noir, brun et crème par bandes, avec ses éclats. Chaque mur en lit une autre bande.
        ScanTexel t = ScanRead(SCAN_FACADETILES, p + floor(float2(WallPick(salt, 1.0), WallPick(salt, 2.0)) * 20.0) * shape.xy, grad);
        o.Color = lerp(t.Color, Luminance(t.Color).xxx * tint * 1.6, 0.35);
        o.Rough = lerp(0.3, 0.8, smoothstep(0.35, 0.1, t.Order));
        o.Tilt = t.Tilt;
        o.Porous = smoothstep(0.35, 0.1, t.Order);
        o.Hollow = o.Porous;
        joint = 0.0;
    }
    else
    {
        // Dessin de la façade : uni, cuisson flammée, bandes sombres, ou deux teintes mêlées.
        // Les carreaux d'une même caisse se suivent : la teinte change par groupes, peu d'un carreau à l'autre.
        int design = w.Other & 3;
        float batch = saturate((tight - 0.5) * 1.6 + 0.5);
        float fire = design == 1 ? lerp(0.8, 1.12, saturate(batch * 0.7 + (h.x - 0.35) * 0.6)) : lerp(0.92, 1.07, h.x) * lerp(0.92, 1.06, batch);
        glaze *= lerp(1.0, fire, seen);
        float stripe = design == 2 ? step(frac(row * shape.y / 1.32), 0.21) : (design == 3 ? smoothstep(0.55, 0.62, batch * 0.6 + h.y * 0.45) * seen : 0.0);
        glaze = lerp(glaze, tint * float3(0.55, 0.53, 0.5), stripe);
        glaze *= WallLite > 0.5 ? 0.98 : lerp(1.0, lerp(0.84, 1.12, MatConcreteGrad(p * 1.9 + h.xy * 7.0, grad, 1.9).a), seen);
        o.Color = glaze;
        o.Rough = lerp(w.Skin == 6 || w.Skin == 3 ? 0.5 : 0.2, 0.42, h.y * 0.7 + 0.3 * medium);
        o.Tilt = (h.xz - 0.5) * 0.02 * seen;
        o.Porous = 0.12;
        o.Hollow = 0.0;
    }

    if (replaced)
    {
        o.Color = lerp(Luminance(o.Color).xxx, o.Color, 0.55) * lerp(0.6, 1.45, fix.z);
        o.Rough = lerp(o.Rough, 0.25, 0.6);
    }

    o.Color *= lerp(1.0, fate.Tint, seen);
    o.Tilt += fate.Tilt * seen;
    o.Color = lerp(o.Color, float3(0.36, 0.23, 0.15) * lerp(0.7, 1.15, medium), fate.Chip * seen);
    o.Rough = lerp(o.Rough, 0.9, fate.Chip * seen);
    o.Porous = lerp(o.Porous, 0.9, max(fate.Chip, fate.Crack) * seen);
    o.Color *= lerp(1.0, 0.22, fate.Crack * seen);

    // Bord bombé : il accroche une ligne de lumière au ras du joint.
    float2 bevel = smoothstep(0.006, 0.0005, e - shape.w * 0.5) * sign(c) * saturate(1.5 - pixel / 0.003);
    o.Tilt += bevel * (photo ? 0.0 : 0.45);

    // Le joint : noir de suie par endroits, et la suie déborde sur le bord des carreaux ; ailleurs, blanchi par la chaux qui en sort. Celui d'un
    // carreau décollé s'est ouvert.
    float3 bed = float3(0.33, 0.32, 0.3) * lerp(0.62, 1.1, medium);
    float3 grout = lerp(bed, tint * 0.6, 0.25) * lerp(0.35, 0.85, saturate(1.15 - w.Dirt));
    float black = photo ? 0.0 : smoothstep(0.46, 0.64, medium * 0.7 + tight * 0.3);
    grout = lerp(grout * lerp(1.0, 0.2, max(black, fate.Loose * 0.8)), float3(0.4, 0.4, 0.38), photo ? 0.0 : smoothstep(0.4, 0.26, medium) * 0.4);
    o.Color *= 1.0 - 0.45 * black * smoothstep(0.013, 0.0, edge - shape.w * 0.5) * seen;
    o.Color = lerp(o.Color, grout, joint);
    o.Rough = lerp(o.Rough, 0.9, joint);
    o.Porous = lerp(o.Porous, 0.95, joint);
    o.Hollow = max(o.Hollow, joint * 0.8);

    [branch]
    if (fallen)
    {
        // Le lit de mortier, un centimètre plus bas : l'empreinte de chaque carreau, entre des bourrelets restés debout.
        float4 box = float4(at - shape.xy * 0.5, at + shape.xy * 0.5);
        ScanTexel mortar = ScanRead(SCAN_CONCRETEDIRTY, p * 1.7 + salt, grad * 1.7);
        float bead = 1.0 - smoothstep(shape.w * 0.4, shape.w * 0.9 + pixel, edge);
        float3 print = float3(0.43, 0.405, 0.355) * lerp(0.75, 1.1, h.z);
        o.Color = print * clamp(Luminance(mortar.Color) / 0.236, 0.5, 1.5) * lerp(1.0, 1.35, bead * seen);
        // Trempé, il luit comme le béton d'à côté : tout à fait mat au milieu de l'émail, il se lirait comme un trou noir découpé aux ciseaux.
        o.Rough = 0.46;
        o.Tilt = mortar.Tilt * 1.2 - bevel * 0.35;
        o.Porous = 0.6;
        // Ombre des carreaux qui restent : le long du bord d'en haut et des côtés.
        float shade = smoothstep(0.016, 0.0, box.w - p.y) * 0.5 + smoothstep(0.01, 0.0, e.x) * 0.15;
        o.Hollow = shade;
        o.Color *= 1.0 - shade * seen;
    }

    // Fentes qui traversent les carreaux sans les suivre : le mur a bougé derrière.
    if (WallLite < 0.5)
    {
        float4 cracks = MatCrackGrad(p / 7.0 + salt, grad, 1.0 / 7.0);
        float crack = WallLine((1.0 - cracks.g) * MatCrackRange, 0.0008 + 0.0014 * cracks.b, pixel) * step(0.001, cracks.g) * smoothstep(0.35, 0.6, worn);
        o.Color *= lerp(1.0, 0.3, crack);
    }

    return o;
}

// ---------------------------------------------------------------------------------------------------------------
// Ce que le temps laisse sur un mur.
// ---------------------------------------------------------------------------------------------------------------

// Peintures des rez-de-chaussée et des façades peintes (Paint de la recette).
static const float3 WallPaints[8] =
{
    float3(0.42, 0.4, 0.36), float3(0.055, 0.075, 0.07), float3(0.22, 0.045, 0.035), float3(0.05, 0.12, 0.13),
    float3(0.36, 0.25, 0.1), float3(0.075, 0.08, 0.1), float3(0.14, 0.2, 0.15), float3(0.5, 0.46, 0.4),
};

// Ce qu'une affiche montre encore : un fond en dégradé ou du papier pâle, une grande forme, des lignes d'écriture que la pluie a réduites à des
// traits. Rien qui se lise. Le soleil mange d'abord le rouge et le jaune : tout vire au bleu gris. uv : 0 à 1 dans l'affiche ; h : son tirage.
float3 WallPrint(float2 uv, float3 h, float2 size, float pixel)
{
    float3 a = 0.5 + 0.5 * cos(TAU * (h.x * 1.7 + float3(0.0, 0.33, 0.67)));
    float3 b = 0.5 + 0.5 * cos(TAU * (h.x * 1.7 + 0.3 + 0.35 * h.y + float3(0.0, 0.33, 0.67)));
    bool notice = h.z < 0.42;
    float3 c = notice ? float3(0.5, 0.47, 0.39) : lerp(a, b, smoothstep(0.1, 0.95, uv.y + (h.y - 0.5) * uv.x)) * lerp(0.22, 0.5, h.x);

    // Une grande forme : un disque, une bouteille, une bande de biais.
    float2 q = (uv - float2(lerp(0.36, 0.64, h.y), 0.64)) * size;
    float disc = length(q) - 0.15;
    float tall = max(abs(q.x) - lerp(0.075, 0.03, smoothstep(0.02, 0.1, q.y)), abs(q.y) - 0.19);
    float slant = abs(q.x * 0.8 + q.y * 0.6) - 0.06;
    float shape = h.x < 0.35 ? disc : (h.x < 0.7 ? tall : slant);
    c = lerp(c, lerp(b, 0.75.xxx, 0.3) * (notice ? 0.45 : 0.75), saturate(0.5 - shape / max(pixel, 0.004)) * 0.85);

    // Écriture : un titre et des lignes, par mots.
    float2 m = uv * size;
    float row = m.y / 0.031;
    float title = step(abs(uv.y - 0.36), 0.035) * step(abs(uv.x - 0.5), 0.36);
    float3 line3 = Hash33(float3(floor(row), h.xy * 900.0));
    float words = step(uv.y, 0.29) * step(0.06, uv.y) * step(0.3, frac(row)) * step(frac(row), 0.72) * step(0.1, uv.x) * step(uv.x, lerp(0.35, 0.92, line3.x));
    // Des mots de toutes les longueurs, et dans chacun des lettres plus ou moins hautes.
    float letter = m.x / 0.0052 + line3.y * 40.0;
    words *= step(0.2, Hash31(float3(floor(letter / lerp(2.0, 6.0, line3.z)), floor(row), h.y * 700.0)));
    float drawn = step(frac(row), lerp(0.5, 0.75, Hash31(float3(floor(letter), floor(row), h.x * 500.0)))) * step(0.22, frac(letter));
    words *= lerp(0.62, drawn, saturate(1.5 - pixel / 0.0024));
    title *= step(0.2, Hash31(float3(floor(m.x / 0.0185), h.z * 500.0, 3.0)));
    c = lerp(c, notice ? float3(0.07, 0.06, 0.06) : float3(0.55, 0.53, 0.46), max(words * saturate(1.5 - pixel / 0.006), title) * 0.75);
    return lerp(c, Luminance(c) * float3(0.84, 0.97, 1.08) + 0.03, 0.5);
}

// Reste d'affiches collées les unes sur les autres puis arrachées : du papier blanc aux bords déchirés, l'image passée de la dernière, celle de
// dessous dans les trous. Rend le masque (0-1) ; paper : sa couleur.
float WallPosters(float2 p, float seed, float salt, float pixel, out float3 paper, out float lift)
{
    paper = 0.0;
    lift = 0.0;
    float2 size = float2(0.62, 0.86);
    float2 q = float2(p.x, p.y - 0.95) / size + float2(WallPick(salt, 4.0), 0.0);
    float2 cell = floor(q);
    float3 h = Hash33(float3(cell, seed + 31.0));
    if (cell.y < 0.0 || cell.y > 1.0 || h.x < 0.34)
    {
        return 0.0;
    }

    float2 c = (q - cell - 0.5) * size;
    c = float2(c.x + c.y * (h.y - 0.5) * 0.06, c.y - c.x * (h.y - 0.5) * 0.06);
    float2 e = size * lerp(0.4, 0.485, h.yz) - abs(c);
    float inside = saturate(min(e.x, e.y) / max(pixel, 0.0008) + 0.5);
    float tear = MatConcreteMap.SampleLevel(AnisoWrap, p * float2(0.9, 0.62) + h.xy, MatLodFor(pixel, 0.0012)).a;
    float fine = MatConcreteMap.SampleLevel(AnisoWrap, p * 5.3 + h.yz, MatLodFor(pixel, 0.0002)).a;
    float torn = tear * 0.75 + fine * 0.25;
    float left = lerp(0.3, 0.62, h.z);
    float kept = inside * smoothstep(left - 0.012, left + 0.012, torn);

    // La couche du dessus garde son image par lambeaux ; autour, le papier déchiré est blanc sale, et l'affiche d'avant ressort par endroits.
    float print = smoothstep(left + 0.045, left + 0.07, torn);
    float3 g = frac(h.zxy * float3(7.3, 5.9, 3.7));
    float before = smoothstep(0.55, 0.6, MatConcreteMap.SampleLevel(AnisoWrap, p * 1.7 + h.zx, MatLodFor(pixel, 0.0006)).a);
    float3 bourre = float3(0.44, 0.42, 0.37) * lerp(0.75, 1.05, fine);
    float3 color = lerp(WallPrint(c / size + 0.5, h, size, pixel), WallPrint(frac(c / size + float2(0.63, 0.41)), g, size, pixel), before);
    paper = lerp(bourre, color, print * 0.92) * lerp(0.72, 1.06, tear) * lerp(0.85, 1.06, fine);
    lift = kept * (1.0 - kept) * 4.0;
    return kept * lerp(0.75, 0.95, h.x);
}

// Mousse et algues : là où l'eau reste, au pied, sous une fuite, dans les joints d'abord.
void WallMoss(inout WallFace c, float amount, float hollow, float fine)
{
    float grown = smoothstep(0.5, 0.95, amount + hollow * 0.35 + (fine - 0.5) * 0.7);
    float3 moss = lerp(float3(0.028, 0.034, 0.014), float3(0.07, 0.085, 0.026), fine);
    c.Color = lerp(c.Color, moss, grown * 0.82);
    c.Rough = lerp(c.Rough, 0.95, grown);
    c.Porous = lerp(c.Porous, 1.0, grown);
}

// Ce qui coule d'une pièce de métal ou d'un tuyau : rouille, algues et humidité, suie, chacune de 0 à 1. Le grain du mur retient la trace par
// endroits : jamais un dégradé lisse. a, y : place le long du mur et en hauteur (m).
void WallStain(inout VilleMaterial m, float2 at, float4 grad, float3 stain)
{
    float4 g = MatConcreteGrad(at / float2(0.47, 0.9) + 0.31, grad, float2(1.0 / 0.47, 1.0 / 0.9));
    float torn = saturate(0.35 + 1.3 * g.a) * lerp(0.75, 1.15, g.b);
    stain = saturate(stain * torn * float3(1.15, 1.2, 1.25));
    float shade = Luminance(m.Albedo);
    m.Albedo = lerp(m.Albedo, m.Albedo * float3(0.95, 0.5, 0.26) + float3(0.03, 0.009, 0.002), stain.x * 0.85);
    m.Albedo = lerp(m.Albedo, float3(0.55, 0.66, 0.34) * shade * 0.62, stain.y * 0.8);
    m.Albedo *= lerp(1.0, 0.24, stain.z * 0.85);
    m.Roughness = lerp(m.Roughness, 0.2, stain.y * 0.7 * Weather.y);
    m.Wet = max(m.Wet, max(stain.y * 0.62, stain.x * 0.35) * Weather.y);
}

// Le tirage de VilleBuildings (Hash01), au bit près.
float WallHash01(uint seed, uint a, uint b, uint salt)
{
    uint x = seed * 0x9E3779B1u;
    uint3 v = uint3(a, b, salt);
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        x ^= v[i] + 0x7F4A7C15u + (x << 6) + (x >> 2);
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        x ^= x >> 16;
    }

    return (x & 0xFFFFFFu) / 16777216.0;
}

// Sous un climatiseur, le mur porte ce qu'il a perdu en vingt ans : la rouille de ses deux équerres, l'algue que son eau nourrit. Mêmes places
// et même tirage que VilleBuildings.Outgrowths : dans la fenêtre pour la brique et l'enduit, au mur ailleurs, sous la baie ou à côté. Le mur ne
// connaît que sa matière : un immeuble moderne en brique ou en enduit fait exception. top : haut du mur (m).
float2 WallUnitTrails(MatOpenings g, int family, float a, float y, float seed, float top, float pixel)
{
    float u = (a - g.Origin) * g.Direction;
    bool outside = family == WALL_CONCRETE || family == WALL_TILE;
    bool wide = outside && g.Pitch - g.Width > 1.05;
    float odds = family == WALL_BRICK ? 0.16 : (family == WALL_PLASTER ? 0.04 : (family == WALL_CONCRETE ? 0.22 : 0.3));
    float2 trail = 0.0;
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        // Deux étages (celui-ci et celui du dessus), deux places (dans l'axe d'une baie, au milieu d'une pile).
        bool beside = i >= 2;
        float j = beside ? floor(u / g.Pitch - 0.5) : floor(u / g.Pitch);
        float k = floor((y - g.Ground) / g.FloorHeight) + (i & 1);
        // Mêmes refus aussi : ni dans une baie étroite, ni sous un appui trop bas, ni au-dessus du dernier étage.
        bool fits = (outside ? beside || g.Sill > 0.95 : g.Width >= 0.85) && g.Ground + k * g.FloorHeight + g.Sill + g.Height < top - 0.6;
        [branch]
        if (k >= 0.0 && j >= 0.0 && j < g.Bays && (wide || !beside) && fits && WallHash01((uint)seed, (uint)k, (uint)j, 11u) <= odds)
        {
            bool aside = wide && WallHash01((uint)seed, (uint)k, (uint)j, 12u) < 0.5;
            float x = u - (j + (beside ? 1.0 : 0.5)) * g.Pitch;
            float from = g.Ground + k * g.FloorHeight + (outside ? (beside ? g.Sill - 0.15 : 0.02) : g.Sill - 0.02);
            float below = from - y;
            if (aside == beside && below > 0.0)
            {
                float3 h = Hash33(float3(seed, k * 19.0 + 1.0, j * 23.0 + 7.0));
                trail.x += MatDrip(x, below, -0.335, 0.022, lerp(0.4, 1.7, h.x), h.y, pixel) + MatDrip(x, below, 0.335, 0.018, lerp(0.3, 1.5, h.y), h.z, pixel);
                trail.y += MatDrip(x, below, 0.1 + 0.2 * h.x, 0.055, lerp(0.7, 2.6, h.z), h.x, pixel) + MatDrip(x, below, 0.02 + 0.2 * h.y, 0.02, lerp(0.5, 1.8, h.x), h.y, pixel);
            }
        }
    }

    return saturate(trail);
}

// ---------------------------------------------------------------------------------------------------------------
// Le mur entier.
// ---------------------------------------------------------------------------------------------------------------

VilleMaterial MatWall(int family, float3 world, float3 n, float seed, WallRecipe w, WallSite s, float3 tint)
{
    float4 grad;
    MatFrame f = MatObjectFrame(world, n, grad);
    float pixel = sqrt(max(length(grad.xy) * length(grad.zw), 1e-12));
    float salt = MatSalt(seed);
    float3 v = normalize(world - CameraPos);
    float2 slope = float2(dot(v, f.Along), dot(v, f.Up)) / max(-dot(v, f.N), 0.2);
#ifdef MAUS_RAYS
    slope = 0.0;
#endif
    float4 swell = MatConcreteGrad(f.P / 11.0 + salt, grad, 1.0 / 11.0);
    float large = swell.a;
    float medium = MatSlide(f.P, grad, 2.9, salt * 1.7).a;
    bool lite = WallLite > 0.5;
    float fine = lite ? 0.5 : MatSlide(f.P, grad, 0.53, salt * 2.3).a;
    // Ce qui tord les photos d'enduit et de peinture tombés n'a pas de détail sous une dizaine de centimètres : plus fin, il étirerait chaque
    // écaille en filaments.
    float4 calm = abs(grad) + float4(0.06, 0.0, 0.0, 0.06);
    float2 bend = float2(MatSlide(f.P, calm, 2.9, salt * 1.7).a, MatSlide(f.P, calm, 3.7, salt * 3.1).a);
    float worn = WallWorn(f.P, w, s, large, medium);
    float seen = saturate(1.6 - pixel / 0.012);

    MatRelief relief;
    relief.P = f.P;
    relief.Shift = 0.0;
    relief.Depth = 0.0;
    relief.Shadow = 1.0;
    relief.Slope = 0.0;
    relief.Detail = 0.0;
    relief.Pixel = pixel;
    float3 bent = 0.0;          // normale du fond d'un trou, sinon zéro
    float cavity = 0.02;
    float dark = 1.0;
    if (abs(n.y) > 0.6)
    {
        // Le dessous d'un linteau, le dessus d'un appui : ni briques ni carreaux n'y vont, du ciment lissé.
        family = WALL_CONCRETE;
        w.Skin = 2;
        w.Coat = WALL_COAT_NONE;
        w.Base = 0.0;
        w.Posters = 0.0;
        tint = 0.85;
    }

    float mineral = family == WALL_TILE ? 0.2 : 1.0;

    // Vieil enduit ou ciment par-dessus le mur : il tient par plaques, plus bas que la ligne où il s'arrête. Lu d'abord : là où il tient, on ne
    // descend pas dans le relief des briques.
    float level = (w.Base > 0.5 ? 0.62 + 0.3 * WallPick(salt, 3.0) : -1.0) + (fine - 0.5) * 0.03;
    bool render = w.Coat == WALL_COAT_RENDER && family == WALL_BRICK;
    bool foot = f.P.y < level && family != WALL_TILE;
    bool coated = (render || foot) && s.Top > 5.0;
    float gone = 1.0;
    float under = 1.0;
    float scratch = 0.0;
    [branch]
    if (coated)
    {
        float share = render && !foot ? lerp(0.12, 1.02, smoothstep(0.12, 0.62, worn + (bend.x - 0.5) * 0.4)) : saturate(worn * 1.1 - 0.18);
        float order = WallOrder(SCAN_PLASTERFALLEN, f.P, grad, salt, bend);
        gone = ScanWorn(order, share, 0.012);
        // Entre l'enduit et la brique, le gobetis gris reste accroché.
        scratch = ScanWorn(order, share + 0.05, 0.015) * (1.0 - gone);
        [branch]
        if (!lite && gone > 0.0)
        {
            under = ScanWorn(WallOrder(SCAN_PLASTERFALLEN, f.P + slope * 0.014, grad, salt, bend), share, 0.02);
        }
    }

    WallFace c;
    [branch]
    if (family == WALL_BRICK)
    {
        WallBricks b = WallBricksAt(f.P, w, s.Span, seed, salt, worn);

        // Joints refaits par zones : un mortier plus clair, presque à ras.
        float pointed = smoothstep(0.6, 0.63, bend.y) * step(0.3, WallPick(salt, 6.0));
        b.Fill = lerp(1.0, 0.55, pointed);
        relief = WallBrickRelief(f, world, pixel, b, gone);
        ScanTexel t = ScanRead(b.Scan, relief.P * b.Zoom + b.Shift, grad * b.Zoom);
        float seam = WallSeam(f.P, b, t.Height) * saturate(1.5 - pixel / 0.008);
        float3 mortar = WallMortar[b.Scan] * lerp(0.75, 1.2, fine);
        c.Color = lerp(t.Color * b.Tone, mortar, seam);
        c.Rough = t.Rough;
        c.Tilt = t.Tilt;
        c.Porous = 0.9;
        c.Hollow = max(smoothstep(0.32, 0.06, t.Order), seam * 0.7);
        float3 fresh = WallPick(salt, 7.0) < 0.5 ? float3(0.34, 0.31, 0.26) : float3(0.2, 0.2, 0.195);
        c.Color = lerp(c.Color, fresh * lerp(0.8, 1.15, fine), pointed * c.Hollow * 0.85);
        cavity = b.Deep * 0.7;

        // La photo des briques mêlées en a quelques-unes presque blanches, dont l'œil retrouve la forme d'un morceau à l'autre : deux fois sur
        // trois, la suie les a prises.
        if (b.Scan == SCAN_BRICKMIXED)
        {
            float pale = smoothstep(0.28, 0.42, Luminance(t.Color)) * (1.0 - seam);
            float fate = WallPick(b.Box.x * 3.7, b.Box.y * 5.3);
            c.Color *= lerp(1.0, (fate < 0.34 ? 1.0 : (fate < 0.7 ? 0.36 : 0.17)) * float3(1.04, 0.98, 0.9), pale);
        }

        // Chaque immeuble a sa cuisson.
        c.Color = lerp(c.Color, Luminance(c.Color) * float3(1.1, 0.97, 0.88), 0.4 * WallPick(salt, 2.0)) * tint;

        [branch]
        if (b.Hole > 0.0 && pixel < 0.02)
        {
            WallHole hole = WallLookInto(f, world, b.Box + float4(0.006, 0.004, -0.006, -0.004), b.Hole);
            float2 rim = min(f.P - b.Box.xy, b.Box.zw - f.P) - 0.006 + (t.Height - 0.75) * 0.02;
            float open = smoothstep(-0.0015, 0.0015, min(rim.x, rim.y));
            float3 inside = ScanMean(WallAmong(w.Skin, 5u)) * lerp(0.16, 0.35, MatConcreteGrad(hole.P * 2.7, grad, 2.7).a) * tint;
            c.Color = lerp(c.Color, inside, open);
            c.Hollow = lerp(c.Hollow, 0.6, open);
            c.Tilt = lerp(c.Tilt, 0.0, open);
            bent = hole.Normal * open;
            dark = lerp(1.0, hole.Dark, open);
            relief.Detail *= 1.0 - open;
        }

        if (!lite)
        {
            int first = WallAmong(w.Skin, 5u);
            c.Color *= lerp(1.0, 0.16, WallStairCrack(f.P, WallCourse[first], WallPhase[first], seed, salt, worn, pixel));
        }
    }
    else if (family == WALL_CONCRETE)
    {
        c = WallConcrete(f.P, grad, pixel, w, seed, salt, tint);
        if (!lite)
        {
            float share = saturate((worn - 0.42) * 0.55);
            [branch]
            if (share > 0.0 && WallAmong(w.Skin, 5u) != 3)
            {
                WallSpall(c, f.P, grad, salt, share, bend, slope);
            }

            float4 cracks = MatCrackGrad(f.P / 9.0 + salt, grad, 1.0 / 9.0);
            float open = (1.0 - cracks.g) * MatCrackRange;
            float drawn = step(0.001, cracks.g) * smoothstep(0.25, 0.5, worn);
            c.Color = lerp(c.Color, c.Color * 1.5 + 0.05, smoothstep(0.02, 0.002, open) * drawn * smoothstep(0.45, 0.7, medium) * 0.4);
            c.Color *= lerp(1.0, 0.25, WallLine(open, 0.0008 + 0.0024 * cracks.b, pixel) * drawn);
        }
    }
    else if (family == WALL_PLASTER)
    {
        // Enduit : la photo du plâtre tombé, celle de l'enduit craquelé ou celle de la peinture qui s'écaille ; l'usure choisit ses morceaux.
        int skin = WallAmong(w.Skin, 3u);
        int scan = skin == 0 ? SCAN_PLASTERFALLEN : (skin == 1 ? SCAN_CONCRETECRACKED : SCAN_PAINTFLAKING);
        float lean = skin == 1 ? 10.0 : -14.0;
        ScanTexel t = WallPieces(scan, f.P, grad, seed, lerp(lean, -lean, smoothstep(0.3, 0.62, worn)));
        float3 mean = skin == 0 ? float3(0.33, 0.265, 0.21) : (skin == 1 ? float3(0.56, 0.49, 0.385) : float3(0.31, 0.146, 0.105));
        float bare = skin == 0 ? smoothstep(0.72, 0.8, t.Order) : (skin == 2 ? smoothstep(0.93, 0.97, t.Order) : 0.0);
        float3 coat = tint * 0.42 * clamp(t.Color / mean, 0.2, 1.7);
        c.Color = lerp(coat, t.Color * (skin == 2 ? 0.8 : 1.0), bare);
        c.Rough = max(t.Rough, 0.8);
        c.Tilt = t.Tilt * (skin == 2 ? 1.4 : 1.1);
        c.Porous = 0.85;
        c.Hollow = smoothstep(0.25, 0.05, t.Order) * 0.5;

        // Reprises d'enduit, jamais repeintes de la bonne couleur.
        float again = smoothstep(0.64, 0.655, bend.y + (fine - 0.5) * 0.03) * (1.0 - bare);
        c.Color = lerp(c.Color, lerp(Luminance(c.Color).xxx * float3(1.02, 1.0, 0.95), c.Color, 0.35) * lerp(0.75, 1.2, WallPick(salt, 6.0)), again * 0.8);
    }
    else
    {
        c = WallTiling(f.P, grad, pixel, w, s, seed, salt, tint, medium);
    }

    [branch]
    if (coated && gone * under < 1.0)
    {
        WallFace k = WallCement(f.P, grad, seed + 2.0, foot ? float3(0.25, 0.245, 0.23) : tint * float3(0.42, 0.39, 0.33));
        k.Color = lerp(k.Color, float3(0.2, 0.185, 0.16) * lerp(0.7, 1.2, fine), scratch * 0.85);
        float side = gone * (1.0 - under);
        c.Color = lerp(k.Color, lerp(c.Color * lerp(0.7, 1.0, under), k.Color * 1.1, side * seen), gone);
        c.Rough = lerp(k.Rough, c.Rough, gone);
        c.Tilt = lerp(k.Tilt, c.Tilt, gone);
        c.Hollow = lerp(0.0, c.Hollow, gone);
        relief.Detail *= gone;
        dark = lerp(1.0, dark, gone);
        bent *= gone;
    }

    // Peinture : sur tout le rez-de-chaussée, ou sur toute la façade. Elle part des arêtes et des bosses, et par plaques.
    float painted = w.Coat == WALL_COAT_PAINT ? 1.0 : (w.Coat == WALL_COAT_GROUND ? step(f.P.y, s.Ground - 0.2) : 0.0);
    [branch]
    if (painted > 0.0 && s.Top > 5.0)
    {
        // Le rang du plâtre tombé : la photo de peinture n'a que quelques trous, et passé un dixième son rang ne suit plus que des nuances, dont le
        // contour fait des veines de marbre. Celui du plâtre tient jusqu'à quatre dixièmes ; il reste toujours plus de peinture que de mur nu.
        float order = WallOrder(SCAN_PLASTERFALLEN, f.P * 1.35, grad * 1.35, salt + 7.0, bend.yx);
        float share = saturate(clamp(worn * 0.85 - 0.05, 0.0, 0.42) + smoothstep(0.03, 0.0, s.Corner) * 0.4);
        float off = ScanWorn(order, share, 0.02);
        float rim = ScanWorn(order, share + 0.025, 0.012) * (1.0 - off);
        float3 paint = WallPaints[w.Paint] * lerp(0.82, 1.12, medium) * clamp(0.55 + Luminance(c.Color) * 2.0, 0.7, 1.12);
        paint = lerp(paint, paint * 1.5 + 0.03, rim * 0.6);
        float keep = 1.0 - off;
        c.Color = lerp(c.Color, paint, keep);
        c.Rough = lerp(c.Rough, lerp(0.42, 0.65, medium), keep);
        // Sur la brique et le béton, elle a bu : elle ne brille pas sous l'eau comme sur une tôle.
        c.Porous = lerp(c.Porous, lerp(0.62, 0.8, saturate(share * 1.3)), keep);
        c.Tilt *= lerp(1.0, 0.55, keep);
    }

    // Affiches arrachées, à hauteur de main.
    [branch]
    if (w.Posters > 0.5 && f.P.y > 0.9 && f.P.y < 2.75 && pixel < 0.03)
    {
        float3 paper;
        float lift;
        float left = WallPosters(f.P, seed, salt, pixel, paper, lift);
        c.Color = lerp(c.Color, paper, left);
        c.Color *= 1.0 - 0.35 * lift;
        c.Rough = lerp(c.Rough, 0.75, left);
        // Mal collé, puis mouillé vingt fois : le papier plisse et se décolle par cloques.
        c.Tilt = lerp(c.Tilt, c.Tilt * 0.35 + (MatSlide(f.P, grad, float2(0.29, 0.61), salt * 1.3).rg * 2.0 - 1.0) * 0.55, left);
        c.Porous = lerp(c.Porous, 0.8, left);
        c.Hollow *= 1.0 - left;
        relief.Detail *= 1.0 - 0.7 * left;
    }

    // Salpêtre : le sel que l'eau du sol remonte dans le mur et laisse en séchant, sur une bande au-dessus du pied.
    float salts = smoothstep(0.2, 0.7, world.y) * smoothstep(1.9, 0.9, world.y) * smoothstep(0.52, 0.78, bend.y + (fine - 0.5) * 0.3) * mineral;
    c.Color = lerp(c.Color, float3(0.44, 0.43, 0.4), salts * 0.45 * saturate(0.3 + w.Wear));

    // Suie : dans les creux, vers le haut, et par grands nuages ; l'eau de pluie lave le reste.
    float soot = saturate(w.Dirt * (0.35 + 0.75 * (1.0 - large)) * (0.7 + 0.6 * medium) + smoothstep(s.Top * 0.45, s.Top, world.y) * 0.2 + c.Hollow * 0.28 * w.Dirt);
    float3 greyed = Luminance(c.Color) * float3(1.02, 0.97, 0.9);
    c.Color = lerp(c.Color, greyed, soot * 0.45) * lerp(1.0, 0.42, soot);
    c.Color *= lerp(0.82, 1.1, large);

    // L'eau d'une descente percée : une nappe qui serpente le long du tuyau, un étage sur deux environ, et la mousse qu'elle nourrit.
    float storey = floor(world.y / 2.4);
    float leaking = smoothstep(0.35, 0.75, WallPick(storey, s.Top)) * saturate(w.Wear * 1.6);
    float leak = exp(-abs(s.Pipe + (medium - 0.5) * 0.16) * 6.5) * leaking;
    float damp = smoothstep(0.42, 0.02, world.y) * lerp(0.5, 1.1, bend.x) + leak * 0.95;
    WallMoss(c, damp * lerp(0.5, 1.0, w.Wear), c.Hollow, fine);
    c.Color *= lerp(1.0, 0.7, leak * 0.6);

    if (!lite)
    {
        // Rouille sous les colliers de la descente d'eau, tous les 2,1 m.
        float under = 1.0 - frac((world.y - WallCollarFirst) / WallCollarStep);
        float bleed = smoothstep(0.075, 0.01, abs(s.Pipe) - 0.02) * smoothstep(0.62, 0.02, under) * smoothstep(0.3, 0.7, MatSlide(f.P, grad, float2(0.17, 2.5), salt).a);
        c.Color = lerp(c.Color, c.Color * float3(0.75, 0.42, 0.22) + float3(0.03, 0.009, 0.0), bleed * 0.75);

        // L'arête d'une pile s'écorne à hauteur d'épaule.
        float chip = smoothstep(0.022, 0.004, s.Corner + (fine - 0.4) * 0.05) * smoothstep(2.4, 1.2, world.y) * seen;
        c.Color = lerp(c.Color, c.Color * 1.25 + 0.025, chip * 0.6 * mineral);
    }

    VilleMaterial m;
    m.Albedo = max(c.Color * dark, 0.0);
    m.Roughness = saturate(c.Rough);
    m.Normal = MatReliefNormal(f, relief, MatTiltNormal(f, clamp(c.Tilt, -0.95, 0.95), 1.0));
    m.Normal = normalize(lerp(m.Normal, normalize(bent + n * 1e-3), saturate(dot(bent, bent))));
    // Aucun mur n'est plan : une houle de quelques mètres, lue surtout dans les reflets.
    m.Normal = MatLayerNormal(m.Normal, f, swell.rg, 0.05);
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    MatReliefShade(m, relief, cavity, 1.0);

    [branch]
    if (!lite && s.Known > 0.5)
    {
        MatOpeningStreaks(m, world, n, s.Openings, seed, s.Top, w.Dirt);
        [branch]
        if (pixel < 0.02 && s.Edge < 49.0 && world.y > s.Ground - 3.0)
        {
            float2 trail = WallUnitTrails(s.Openings, family, f.P.x, world.y, seed, s.Top, pixel);
            [branch]
            if (trail.x + trail.y > 0.0)
            {
                WallStain(m, f.P, grad, float3(trail, 0.0));
            }
        }
    }

    // À l'abri sous le bandeau des boutiques et sous la corniche : le mur y est resté sec et clair, bord irrégulier. Un flanc n'a ni l'un ni
    // l'autre (WallReadSite lui laisse Edge à 50).
    float band = s.Ground - 0.16 - world.y;
    float eave = s.Top - world.y;
    float shelter = s.Known * step(s.Edge, 49.0) * max(smoothstep(0.42, 0.08, band + (medium - 0.5) * 0.35) * step(0.0, band), smoothstep(0.7, 0.15, eave + (medium - 0.5) * 0.5));
    MatRainOnFace(m, f, grad, world, s.Top, salt, c.Porous, w.Dirt, shelter, leak);
    if (abs(n.y) < 0.6)
    {
        // Le grain d'un béton ou d'une brique perce le film d'eau : il traîne les lumières. Des carreaux de quelques pixels de côté, chacun un
        // peu de travers, feraient d'un reflet un damier : de loin, il s'étale sur tous. Les joints et les creux restent mats. Le reste sèche par
        // larges places, à peine : jamais selon le grain fin, qui revient tous les 53 cm et poserait la même tache en rang sur tout le mur.
        float across = min(WallTiles[w.Skin].x, WallTiles[w.Skin].y) / max(pixel, 1e-5);
        float dry = family == WALL_TILE || lite ? 0.0 : 0.1 * smoothstep(0.35, 0.7, large) + 0.25 * c.Hollow;
        m.Roughness = max(m.Roughness, family == WALL_TILE ? 0.25 * smoothstep(14.0, 5.0, across) : (family == WALL_CONCRETE ? 0.34 : 0.3) + dry);
        // L'eau comble le grain d'un mur qui la boit : trempé, il garde ses briques et ses creux, pas les mille éclats d'un papier froissé.
        m.Normal = normalize(lerp(m.Normal, f.N, 0.25 * saturate(m.Wet * 2.0) * smoothstep(0.5, 0.8, c.Porous)));
        // À partir de 0,55, la passe des reflets prendrait ce mur pour une vitre.
        m.Wet = min(m.Wet, 0.5);
    }

    return m;
}

#endif
