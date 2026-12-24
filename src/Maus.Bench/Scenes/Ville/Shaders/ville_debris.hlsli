// Benchmark MAUS, ville : matières des déchets et des débris mouillés (VilleDebris.cs, mêmes numéros dans VilleDebrisMat).
// Inclus après ville_kit.hlsli, dont il prend KitPixel et la bibliothèque des matières.
//
// Une pièce porte sa place et sa rotation (Color.a et Extra : son origine ; Trim : sa rotation, en quaternion) : le grain, les plis et la
// saleté se lisent dans le repère de la pièce et tournent avec elle. Aucune dérivée d'écran : une matière vaut aussi pour un point touché
// par un rayon (MAUS_RAYS). Ce qui devient plus fin qu'un pixel s'efface et devient de la rugosité.
#ifndef MAUS_VILLE_DEBRIS_HLSLI
#define MAUS_VILLE_DEBRIS_HLSLI

// Hors du préfixe MAT_, réservé à la table de ville_kit.hlsli ; VilleDebrisTests compare ces numéros à ceux du C#.
#define DEBRIS_FIRST 30
#define DEBRIS_PAPER 30
#define DEBRIS_CARD 31
#define DEBRIS_CARDEDGE 32
#define DEBRIS_PRINT 33
#define DEBRIS_METAL 34
#define DEBRIS_PLASTIC 35
#define DEBRIS_FILM 36
#define DEBRIS_BAG 37
#define DEBRIS_CLEAR 38
#define DEBRIS_GLASS 39
#define DEBRIS_LEAF 40
#define DEBRIS_BUTT 41
#define DEBRIS_ASPHALT 42
#define DEBRIS_MASONRY 43
#define DEBRIS_WOOD 44
#define DEBRIS_CLOTH 45
#define DEBRIS_LAST 45

// Ce qui ne dépend que de la matière, dans l'ordre des numéros : trois tailles de plis (m) et leur force, puis la saleté, la taille d'une case
// de perles de pluie (m) et leur part.
static const float3 DebrisFoldSize[16] =
{
    { 0.034, 0.011, 1.0 }, { 0.09, 0.021, 1.0 }, { 1.0, 1.0, 1.0 }, { 0.03, 1.0, 1.0 },
    { 0.012, 1.0, 1.0 }, { 0.05, 1.0, 1.0 }, { 0.085, 0.031, 0.012 }, { 0.042, 0.015, 0.006 },
    { 0.022, 1.0, 1.0 }, { 1.0, 1.0, 1.0 }, { 0.016, 1.0, 1.0 }, { 1.0, 1.0, 1.0 },
    { 1.0, 1.0, 1.0 }, { 1.0, 1.0, 1.0 }, { 1.0, 1.0, 1.0 }, { 0.11, 0.034, 1.0 },
};
static const float3 DebrisFoldForce[16] =
{
    { 0.13, 0.1, 0.0 }, { 0.09, 0.055, 0.0 }, { 0.0, 0.0, 0.0 }, { 0.03, 0.0, 0.0 },
    { 0.05, 0.0, 0.0 }, { 0.05, 0.0, 0.0 }, { 0.13, 0.12, 0.075 }, { 0.17, 0.16, 0.1 },
    { 0.16, 0.0, 0.0 }, { 0.0, 0.0, 0.0 }, { 0.09, 0.0, 0.0 }, { 0.0, 0.0, 0.0 },
    { 0.0, 0.0, 0.0 }, { 0.0, 0.0, 0.0 }, { 0.0, 0.0, 0.0 }, { 0.1, 0.075, 0.0 },
};
static const float3 DebrisWear[16] =
{
    { 0.45, 0.01, 0.0 }, { 0.35, 0.01, 0.0 }, { 0.3, 0.01, 0.0 }, { 0.55, 0.0085, 0.8 },
    { 0.6, 0.008, 0.6 }, { 0.55, 0.0085, 0.8 }, { 0.3, 0.011, 1.0 }, { 0.5, 0.009, 0.9 },
    { 0.3, 0.009, 0.7 }, { 0.2, 0.008, 0.5 }, { 0.35, 0.01, 0.0 }, { 0.4, 0.01, 0.0 },
    { 0.15, 0.01, 0.0 }, { 0.35, 0.01, 0.0 }, { 0.45, 0.01, 0.0 }, { 0.35, 0.0095, 1.0 },
};

struct DebrisPoint
{
    float3 World;
    float3 Local;       // place dans la pièce (m), sans sa rotation
    float3 Normal;      // normale de la surface, dans le monde
    float4 Turn;        // rotation de la pièce
    float2 UV;
    float3 Tint;
    float3 Random;      // trois tirages de la pièce (0-1)
    float Seed;
    float Style;        // motif, choisi par VilleDebris
    float Pixel;        // taille d'un pixel sur la surface (m)
    float Low;          // 1 au ras du sol, 0 à 7 cm : l'eau sale du pavé
    float Cloud;        // taches en nuages (0-1), dans le repère de la pièce : eau bue, saleté
};

float3 DebrisTurn(float4 q, float3 v)
{
    return v + 2.0 * cross(q.xyz, cross(q.xyz, v) + q.w * v);
}

float3 DebrisTurnBack(float4 q, float3 v)
{
    return DebrisTurn(float4(-q.xyz, q.w), v);
}

// Normale lissée rangée dans les coordonnées (DebrisSurface.Pack en C#) : u = 16 × face du cube + 8 + a, v = b.
float3 DebrisSmooth(float2 uv)
{
    float face = floor(uv.x / 16.0);
    float2 ab = float2(uv.x - face * 16.0 - 8.0, uv.y);
    float side = fmod(face, 2.0) < 0.5 ? 1.0 : -1.0;
    float axis = floor(face * 0.5);
    float3 n = axis < 0.5 ? float3(side, ab) : (axis < 1.5 ? float3(ab.y, side, ab.x) : float3(ab, side));
    return normalize(n);
}

// Bruit de valeur et sa pente exacte : xyz = pente (par unité de p), w = valeur (0-1).
float4 DebrisNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = p - i;
    float3 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float3 du = 30.0 * f * f * (f * (f - 2.0) + 1.0);
    float a = Hash31(i);
    float b = Hash31(i + float3(1.0, 0.0, 0.0));
    float c = Hash31(i + float3(0.0, 1.0, 0.0));
    float d = Hash31(i + float3(1.0, 1.0, 0.0));
    float e = Hash31(i + float3(0.0, 0.0, 1.0));
    float g = Hash31(i + float3(1.0, 0.0, 1.0));
    float h = Hash31(i + float3(0.0, 1.0, 1.0));
    float k = Hash31(i + float3(1.0, 1.0, 1.0));
    float3 one = float3(b, c, e) - a;
    float xy = a - b - c + d;
    float yz = a - c - e + h;
    float zx = a - b - e + g;
    float all = b + c + e - a - d - g - h + k;
    float4 o;
    o.xyz = du * (one + float3(xy * u.y + zx * u.z, yz * u.z + xy * u.x, zx * u.x + yz * u.y) + all * u.yzx * u.zxy);
    o.w = a + dot(one, u) + xy * u.x * u.y + yz * u.y * u.z + zx * u.z * u.x + all * u.x * u.y * u.z;
    return o;
}

// Plis : le bruit replié sur lui-même, l'arête à peine arrondie (vive, elle dessinerait un réseau de traits). xyz = pente pour une hauteur
// d'un pli par taille de pli, w = 1 sur l'arête.
float4 DebrisCrease(float3 p, float size)
{
    float4 n = DebrisNoise(p / size);
    return float4(n.xyz * (2.0 * clamp((0.5 - n.w) * 11.0, -1.0, 1.0)), 1.0 - abs(2.0 * n.w - 1.0));
}

struct DebrisRelief
{
    float3 Slope;   // pente dans le repère de la pièce
    float Lost;     // relief devenu plus fin qu'un pixel : de la rugosité
    float Ridge;    // 1 sur les arêtes
};

// Le bruit est lu de biais : dans l'axe de la pièce, ses cases feraient des marches sur une feuille à plat.
static const float3x3 DebrisSkew = { 0.0, 0.8, 0.6, -0.8, 0.36, -0.48, -0.6, -0.48, 0.64 };

void DebrisFold(inout DebrisRelief r, DebrisPoint s, float size, float strength, float salt)
{
    float4 crease = DebrisCrease(mul(DebrisSkew, s.Local) + salt + s.Random * 7.0, size);
    float seen = MatFineSeen(s.Pixel, size * 0.3);
    r.Slope += mul(crease.xyz, DebrisSkew) * (strength * seen);
    r.Lost += strength * (1.0 - seen);
    r.Ridge = max(r.Ridge, crease.w * seen);
}

float3 DebrisBump(DebrisPoint s, float3 slope)
{
    float3 g = DebrisTurn(s.Turn, slope);
    return normalize(s.Normal - (g - s.Normal * dot(g, s.Normal)));
}

VilleMaterial DebrisMake(float3 albedo, float roughness, float3 normal, float wet)
{
    VilleMaterial m;
    m.Albedo = albedo;
    m.Roughness = roughness;
    m.Normal = normal;
    m.Wet = wet * Weather.y;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    return m;
}

// Perles de pluie sur ce qui ne boit pas l'eau : une par case d'une grille dans l'espace, de taille au hasard. Trop fines pour l'image,
// elles s'effacent.
void DebrisBeads(inout VilleMaterial m, DebrisPoint s, float cell, float amount)
{
    float seen = MatFineSeen(s.Pixel, cell * 0.35) * amount * Weather.y;
    [branch]
    if (seen > 0.02)
    {
        float3 q = s.World / cell + s.Random * 13.0;
        float3 r = Hash33(q);
        float radius = lerp(0.13, 0.34, r.x * r.x);
        float3 d = frac(q) - 0.5 - (r.yzx - 0.5) * 0.3;
        float bead = (1.0 - smoothstep(radius * 0.72, radius, length(d))) * step(0.35, r.z) * seen;
        float3 across = d - m.Normal * dot(d, m.Normal);
        m.Normal = normalize(m.Normal + across / radius * (1.1 * bead));
        m.Roughness = lerp(m.Roughness, 0.05, bead);
        m.Wet = max(m.Wet, 0.6 * bead);
        m.Albedo *= 1.0 - 0.25 * bead;
    }
}

// Ce que la rue a mis dessus : un voile de saleté par taches, et l'eau grise du pavé sur les premiers centimètres.
void DebrisGrime(inout VilleMaterial m, DebrisPoint s, float amount)
{
    float dirt = saturate(amount * smoothstep(0.35, 0.95, s.Cloud + 0.35 * s.Low) + 0.55 * s.Low * amount);
    m.Albedo = lerp(m.Albedo, float3(0.036, 0.032, 0.027), dirt);
    m.Roughness = lerp(m.Roughness, max(m.Roughness, 0.36), dirt * 0.6);
    m.Metallic *= 1.0 - dirt;
}

// Largeur d'un pixel comptée dans un motif dont une unité vaut size mètres.
float DebrisStep(float edge, float x, float pixel, float size)
{
    float w = max(pixel / size * 0.75, 1e-4);
    return smoothstep(edge - w, edge + w, x);
}

// ---------------------------------------------------------------------------------------------------------------
// Papier et carton.
// ---------------------------------------------------------------------------------------------------------------

float DebrisLine(float2 p, float2 a, float2 b)
{
    float2 d = b - a;
    return length(p - a - d * saturate(dot(p - a, d) / dot(d, d)));
}

// Un mot qui n'existe pas : des signes de trois ou quatre traits tirés au hasard, d'aucune écriture. q : place depuis le bas du premier signe,
// en hauteurs de signe ; w : largeur d'un pixel dans la même unité. Rend la part d'encre ; au loin, sa moyenne.
float DebrisWord(float2 q, float count, float seed, float w)
{
    float letter = floor(q.x / 0.74);
    float2 c = float2(q.x - letter * 0.74 - 0.37, q.y - 0.5);
    float3 r = Hash33(float3(letter, seed, 21.0));
    float3 k = Hash33(float3(letter, seed, 37.0));
    float d = r.x > 0.35 ? DebrisLine(c, float2(-0.24, -0.4), float2(-0.24, 0.4 - 0.35 * step(0.7, r.y))) : 1.0;
    d = min(d, DebrisLine(c, float2(lerp(-0.1, 0.24, k.x), -0.4), float2(lerp(0.24, -0.05, k.y), 0.4)));
    d = min(d, DebrisLine(c, float2(-0.24, lerp(-0.05, 0.36, r.z)), float2(0.24, lerp(-0.1, 0.4, k.z))));
    d = r.y > 0.45 ? min(d, DebrisLine(c, float2(-0.24, -0.38), float2(0.22, -0.38 + 0.2 * k.x))) : d;
    float inside = step(0.0, letter) * step(letter, count - 1.0) * step(0.0, q.y) * step(q.y, 1.0);
    return inside * lerp(0.42, 1.0 - smoothstep(0.085 - w, 0.085 + w, d), saturate(1.4 - 4.0 * w));
}

// Une photo imprimée, réduite à ses masses (0-1) ; lue de biais, elle ne montre pas la grille du bruit.
float DebrisPhoto(float2 p, float seed)
{
    float3 q = mul(DebrisSkew, float3(p, 0.0)) + seed * 0.37;
    return smoothstep(0.25, 0.78, ValueNoise(q * 31.0) * 0.62 + ValueNoise(q.yzx * 83.0) * 0.38);
}

// Une page : colonnes, titres, images et lignes de faux mots. Rien ne s'y lit : des tirets de longueurs au hasard. Rend la part d'encre ;
// au loin, sa moyenne.
float DebrisInk(float2 p, float seed, float pixel)
{
    const float column = 0.047;
    float story = floor(p.x / column);
    float fx = p.x - story * column;
    float block = lerp(0.05, 0.09, Hash31(float3(story, 5.0, seed)));
    float tale = floor(p.y / block);
    float fy = p.y - tale * block;
    float3 r = Hash33(float3(story, tale, seed));
    float inside = smoothstep(0.001, 0.003, fx) * (1.0 - smoothstep(column - 0.003, column - 0.001, fx));
    float ink;
    if (r.x > 0.86)
    {
        // Une image : des masses grises.
        ink = (0.3 + 0.6 * DebrisPhoto(p * 1.8, seed)) * smoothstep(0.002, 0.004, fy) * (1.0 - smoothstep(block - 0.006, block - 0.004, fy));
    }
    else
    {
        float title = r.y > 0.55 ? 0.018 : 0.0;
        bool large = fy < title;
        float pitch = large ? 0.009 : 0.0032;
        float row = floor(fy / pitch);
        float y = fy / pitch - row;
        float letters = floor(p.x / (pitch * 0.55));
        float word = step(0.24, Hash31(float3(letters * 0.34, row + tale * 40.0 + (large ? 500.0 : 0.0), seed)));
        float stroke = lerp(0.55, 1.0, Hash31(float3(letters, row, seed + 3.0)));
        float drawn = smoothstep(0.2, 0.3, y) * (1.0 - smoothstep(0.72, 0.82, y)) * word * stroke;
        ink = lerp(large ? 0.4 : 0.27, drawn * (large ? 0.95 : 0.75), MatFineSeen(pixel, pitch * 0.45));
    }

    return ink * inside;
}

// Un prospectus délavé : un titre dans un aplat, une photo aux masses confuses, du faux texte.
float3 DebrisFlyer(float2 p, DebrisPoint s, float3 paper)
{
    float head = 0.03 + 0.05 * s.Random.x;
    float3 tint = lerp(s.Tint, Luminance(s.Tint).xxx, 0.35);
    float3 c = lerp(paper, lerp(tint, paper * 0.5, 0.35), 1.0 - DebrisStep(head, p.y, s.Pixel, 1.0));
    float title = DebrisWord((p - float2(0.018, 0.25 * head)) / (0.5 * head), 6.0, s.Seed, s.Pixel / (0.5 * head));
    c = lerp(c, paper * 0.9, title * 0.8);

    float2 inside = min(p - float2(0.012, head + 0.01), float2(0.198, head + 0.095) - p);
    float3 photo = lerp(tint * 0.12 + 0.01, lerp(tint, paper, 0.5) * 0.7, DebrisPhoto(p, s.Seed));
    c = lerp(c, photo, DebrisStep(0.0, min(inside.x, inside.y), s.Pixel, 1.0));

    float words = p.y > head + 0.1 && p.y < 0.27 ? DebrisInk(p, s.Seed, s.Pixel) : 0.0;
    c = lerp(c, 0.02, words);

    // L'eau a emporté une partie de l'encre.
    return lerp(c, paper * 0.75, 0.45 * smoothstep(0.35, 0.8, ValueNoise(float3(p * 19.0, s.Seed + 8.0))));
}

VilleMaterial DebrisPaper(DebrisPoint s, DebrisRelief r)
{
    // Détrempé, le papier devient gris et laisse voir le sol ; ses plis gardent un peu de blanc, ses creux un film d'eau.
    float3 paper = lerp(float3(0.31, 0.3, 0.27), float3(0.24, 0.215, 0.17), s.Random.z);
    float3 color = paper;
    if (s.Style < 0.5)
    {
        color = lerp(paper * 0.86, float3(0.025, 0.025, 0.028), DebrisInk(s.UV, s.Seed, s.Pixel));
    }
    else if (s.Style < 1.5)
    {
        color = DebrisFlyer(s.UV, s, paper);
    }
    else if (s.Style < 2.5)
    {
        // Kraft d'un sac en papier, ou serviette brune.
        color = float3(0.2, 0.135, 0.078) * lerp(0.8, 1.15, s.Random.x);
    }

    float under = smoothstep(0.35, 0.75, s.Cloud + 0.25 * s.Low);
    color *= lerp(0.92, 0.42, under);
    color = lerp(color, float3(0.05, 0.046, 0.04), 0.35 * under);
    color *= 1.0 + 0.25 * smoothstep(0.75, 1.0, r.Ridge);

    // À plat, la feuille colle au sol : ses facettes et ses plis se fondent ; un coin relevé ou une boule gardent les leurs.
    float3 up = DebrisTurn(s.Turn, float3(0.0, 1.0, 0.0));
    float flat = smoothstep(0.82, 0.97, dot(s.Normal, up));
    s.Normal = normalize(lerp(s.Normal, up, 0.8 * flat));
    float3 slope = r.Slope * lerp(1.0, 0.45, under) * lerp(1.0, 0.5, flat);
    VilleMaterial m = DebrisMake(color, saturate(lerp(0.36, 0.23, under) + 0.4 * r.Lost), DebrisBump(s, slope), lerp(0.36, 0.55, under));
    return m;
}

VilleMaterial DebrisCard(DebrisPoint s, DebrisRelief r)
{
    // Kraft mouillé : brun sombre par nappes au bord net, cannelures devinées, traces de ruban et d'impressions.
    float2 p = s.UV;
    float outside = step(p.x, 5.0);
    p.x -= p.x > 5.0 ? 10.0 : 0.0;
    float fibre = DebrisNoise(float3(p.x * 260.0, p.y * 40.0, s.Seed)).w;
    float soaked = smoothstep(0.42, 0.52, s.Cloud + 0.45 * s.Low + 0.12 * (fibre - 0.5));
    float3 kraft = lerp(float3(0.26, 0.17, 0.098), float3(0.2, 0.142, 0.092), s.Random.x) * lerp(0.86, 1.1, fibre);
    float3 color = kraft * lerp(0.82, 0.4, soaked);

    // Au bord d'une nappe d'eau, un liseré plus sombre.
    color *= 1.0 - 0.3 * smoothstep(0.1, 0.0, abs(s.Cloud + 0.45 * s.Low - 0.47)) * (1.0 - soaked);

    // Imprimé dehors : une bande et deux pictogrammes simples, passés.
    float print = 0.0;
    if (s.Random.z > 0.35)
    {
        float2 q = p - float2(0.1 + 0.1 * s.Random.y, 0.07);
        float box = max(abs(q.x), abs(q.y)) - 0.032;
        print = 1.0 - DebrisStep(0.0025, abs(box), s.Pixel, 1.0);
        print = max(print, (1.0 - DebrisStep(0.004, abs(q.x), s.Pixel, 1.0)) * (1.0 - DebrisStep(0.02, abs(q.y), s.Pixel, 1.0)));
        print = max(print, (1.0 - DebrisStep(0.009, abs(p.y - 0.17), s.Pixel, 1.0)) * step(0.4, s.Random.x));
    }

    color = lerp(color, s.Tint * 0.35, print * outside * 0.75 * smoothstep(0.1, 0.5, fibre + 0.2));

    // Cannelures : de légères vagues tous les 7 mm.
    float flute = cos(p.x * TAU / 0.0075) * MatFineSeen(s.Pixel, 0.0025);
    color *= 1.0 + 0.05 * flute;

    // Ruban adhésif brun, resté collé le long d'un pli : lisse et tendu.
    float tape = (1.0 - DebrisStep(0.024, abs(p.x - 0.24 - 0.12 * s.Random.y), s.Pixel, 1.0)) * outside * step(0.3, s.Random.y);
    color = lerp(color, float3(0.105, 0.066, 0.034), tape * 0.85);
    VilleMaterial m = DebrisMake(color, saturate(lerp(lerp(0.44, 0.24, soaked), 0.13, tape) + 0.3 * r.Lost), DebrisBump(s, r.Slope), lerp(lerp(0.3, 0.55, soaked), 0.6, tape));
    return m;
}

VilleMaterial DebrisCardEdge(DebrisPoint s)
{
    // La tranche : deux feuilles et la vague entre elles ; de loin, une ligne sombre.
    float wave = 0.5 + 0.34 * sin(s.UV.x * TAU / 0.0075);
    float sheet = max(step(s.UV.y, 0.14), step(0.86, s.UV.y));
    float line0 = 1.0 - smoothstep(0.08, 0.2, abs(s.UV.y - wave));
    float solid = lerp(0.5, max(sheet, line0), MatFineSeen(s.Pixel, 0.002));
    VilleMaterial m = DebrisMake(lerp(float3(0.016, 0.011, 0.007), float3(0.14, 0.095, 0.055), solid) * lerp(1.0, 0.6, s.Low), 0.55, s.Normal, 0.25);
    return m;
}

// ---------------------------------------------------------------------------------------------------------------
// Emballages : imprimés, métal, plastiques.
// ---------------------------------------------------------------------------------------------------------------

// Motifs inventés d'une canette, d'un gobelet ou d'une étiquette. x : place sur le tour (m), y : hauteur (m).
float3 DebrisLabel(float2 p, DebrisPoint s)
{
    float3 pale = lerp(float3(0.5, 0.48, 0.43), float3(0.42, 0.33, 0.16), step(0.72, s.Random.y));
    float3 dark = s.Tint * 0.16 + 0.006;
    float3 second = s.Random.y < 0.45 ? pale : (s.Random.y < 0.75 ? dark : pale * float3(0.5, 0.8, 1.0));
    float3 c = s.Tint;
    float px = s.Pixel;

    // Le nom : en travers ou debout, deux fois sur le tour.
    float tall = lerp(0.017, 0.026, s.Random.z);
    float2 at = float2(frac(p.x / 0.1035) * 0.1035, p.y);
    float2 q = s.Random.x < 0.5 ? (at - float2(0.018, 0.048 - 0.5 * tall)) / tall : float2(at.y - 0.012, 0.07 - at.x) / tall;
    float word = DebrisWord(q, 4.0, s.Seed, px / tall);
    if (s.Style < 0.5)
    {
        // Vague et filet.
        float wave = p.y - 0.047 - 0.012 * sin(p.x * 42.0 + s.Random.x * 6.0) - 0.004 * sin(p.x * 97.0);
        c = lerp(c, second, DebrisStep(0.0, wave, px, 1.0));
        c = lerp(c, pale, 1.0 - DebrisStep(0.0016, abs(wave + 0.005), px, 1.0));
    }
    else if (s.Style < 1.5)
    {
        // Une large bande et le nom.
        float band = 1.0 - DebrisStep(0.6 * tall + 0.006, abs(p.y - 0.048), px, 1.0);
        c = s.Random.x < 0.5 ? lerp(c, second, band) : c;
        c = lerp(c, s.Random.x < 0.5 ? dark : pale, word);
    }
    else if (s.Style < 2.5)
    {
        // Biais.
        float t = frac((p.x + p.y * 1.2) / 0.052);
        c = lerp(c, second, DebrisStep(0.5, t, px, 0.052) * (1.0 - DebrisStep(0.94, t, px, 0.052)));
        c = lerp(c, pale, 1.0 - DebrisStep(0.0065, abs(p.y - 0.062), px, 1.0));
    }
    else
    {
        // Sobre : le nom sur la teinte, et un filet près du bas.
        c = lerp(c, s.Tint * 0.45, 1.0 - DebrisStep(0.019, p.y, px, 1.0));
        c = lerp(c, second, 1.0 - DebrisStep(0.0014, abs(p.y - 0.022), px, 1.0));
        c = lerp(c, pale, word);
    }

    // Petites lignes et code à barres au dos : gris de loin.
    float2 back = p - float2(0.128, 0.026);
    float card = step(abs(back.x), 0.014) * step(abs(back.y), 0.01);
    float bars = lerp(0.5, step(0.5, Hash31(float3(floor(back.x / 0.0007), 1.0, s.Seed))), MatFineSeen(px, 0.0008));
    c = lerp(c, lerp(float3(0.5, 0.5, 0.48), 0.02, bars * step(abs(back.y), 0.008)), card);
    float rows = step(0.05, p.x) * step(p.x, 0.1) * step(p.y, 0.014) * step(0.004, p.y);
    c = lerp(c, pale, rows * lerp(0.35, step(0.5, frac(p.y / 0.0022)), MatFineSeen(px, 0.001)) * 0.6);
    return c;
}

VilleMaterial DebrisPrint(DebrisPoint s, DebrisRelief r)
{
    float3 c = DebrisLabel(float2(s.UV.x * 0.207, s.UV.y), s);

    // Encre rayée et usée par le bitume : l'alu ou le carton dessous.
    float scratch = DebrisNoise(float3(s.Local.x * 240.0, s.Local.y * 60.0, s.Local.z * 240.0 + s.Seed)).w;
    float worn = smoothstep(0.72, 0.82, scratch) * MatFineSeen(s.Pixel, 0.004) * s.Random.x;
    c = lerp(c, float3(0.32, 0.32, 0.31), worn * 0.7);
    VilleMaterial m = DebrisMake(c * 0.8, 0.2 + 0.18 * worn, DebrisBump(s, r.Slope), 0.5);
    return m;
}

VilleMaterial DebrisMetal(DebrisPoint s, DebrisRelief r)
{
    VilleMaterial m = DebrisMake(float3(0.56, 0.565, 0.57), 0.27 + 0.2 * r.Lost, DebrisBump(s, r.Slope), 0.45);
    m.Metallic = 1.0;
    return m;
}

VilleMaterial DebrisPlastic(DebrisPoint s, DebrisRelief r)
{
    // Couvercle, bouchon, paille, barquette : blanc sale, noir, ou la teinte de la pièce.
    float3 c = s.Random.z < 0.55 ? float3(0.36, 0.355, 0.34) : (s.Random.z < 0.88 ? float3(0.018, 0.018, 0.019) : s.Tint * 0.7);
    VilleMaterial m = DebrisMake(c, 0.24 + 0.3 * r.Lost, DebrisBump(s, r.Slope), 0.45);
    return m;
}

VilleMaterial DebrisClear(DebrisPoint s, DebrisRelief r)
{
    // Plastique transparent : presque la couleur de ce qu'il y a derrière, et surtout ses reflets.
    float3 v = normalize(CameraPos - s.World);
    float rim = 1.0 - saturate(dot(s.Normal, v));
    VilleMaterial m = DebrisMake(lerp(float3(0.022, 0.026, 0.028), float3(0.09, 0.1, 0.105), rim * rim), 0.09 + 0.3 * r.Lost, DebrisBump(s, r.Slope), 0.65);
    return m;
}

VilleMaterial DebrisGlass(DebrisPoint s)
{
    // Verre de bouteille : très sombre, le bord un peu plus clair que le milieu, comme une paroi vue par la tranche.
    float3 v = normalize(CameraPos - s.World);
    float rim = 1.0 - saturate(dot(s.Normal, v));
    float seen = MatFineSeen(s.Pixel, 0.009);
    VilleMaterial m = DebrisMake(s.Tint * lerp(0.16, 0.5, rim * rim), lerp(0.34, 0.07, seen), s.Normal, 0.7);
    return m;
}

VilleMaterial DebrisFilm(DebrisPoint s, DebrisRelief r)
{
    // Sac-poubelle : les plis tendus partent du nœud (axe y de la pièce) et s'effacent vers le bas ; le reste est froissé en tous sens.
    float3 q = s.Local;
    float reach = max(length(q.xz), 0.018);
    float2 d = q.xz / reach;
    float4 star = DebrisNoise(float3(d * 5.5, q.y * 5.0 + s.Random.x * 40.0));
    float side = star.w < 0.5 ? 2.0 : -2.0;
    float tight = smoothstep(0.08, 0.4, q.y);
    float3 pulled = (float3(-d.y, 0.0, d.x) * ((star.y * d.x - star.x * d.y) * 5.5 / reach) + float3(0.0, star.z * 5.0, 0.0)) * (side * 0.011 * tight);
    r.Slope += pulled / max(1.0, length(pulled) / 0.9);

    // Le film s'étire et blanchit à peine sur les arêtes.
    float stretch = smoothstep(0.7, 1.0, r.Ridge);
    float3 color = float3(0.0135, 0.0135, 0.0145) + 0.005 * stretch;
    VilleMaterial m = DebrisMake(color, saturate(0.15 + 0.45 * r.Lost + 0.05 * s.Random.y), DebrisBump(s, r.Slope), 0.56);
    return m;
}

VilleMaterial DebrisBag(DebrisPoint s, DebrisRelief r)
{
    // Sac de caisse : pâle, mince ; là où deux épaisseurs se touchent il est plus clair, collé au sol il en prend la couleur.
    float3 pale = lerp(float3(0.34, 0.325, 0.295), float3(0.24, 0.295, 0.31), s.Random.y) * lerp(0.6, 1.0, smoothstep(0.1, 0.5, Hash33(float3(s.Seed, 9.0, 13.0)).x));
    float thick = lerp(0.42, 1.0, smoothstep(0.3, 0.8, s.Cloud)) * lerp(1.0, 0.55, s.Low);
    float3 color = pale * thick * (1.0 + 0.3 * smoothstep(0.8, 1.0, r.Ridge));

    // Un aplat rond, passé : aucune marque.
    float2 q = s.Local.xz - (s.Random.xy - 0.5) * 0.08;
    float mark = (1.0 - DebrisStep(0.052, length(q * float2(1.0, 1.25)), s.Pixel, 1.0)) * step(s.Random.z, 0.5);
    color = lerp(color, s.Tint * 0.7 * thick, mark * 0.8);
    VilleMaterial m = DebrisMake(color, saturate(0.2 + 0.4 * r.Lost), DebrisBump(s, r.Slope), 0.5);
    return m;
}

VilleMaterial DebrisCloth(DebrisPoint s, DebrisRelief r)
{
    // Toile de parapluie : l'eau y perle ; plis mous entre les baleines.
    VilleMaterial m = DebrisMake(s.Tint, saturate(0.3 + 0.3 * r.Lost), DebrisBump(s, r.Slope), 0.42);
    return m;
}

// ---------------------------------------------------------------------------------------------------------------
// Feuilles, mégots, gravats, bois.
// ---------------------------------------------------------------------------------------------------------------

VilleMaterial DebrisLeaf(DebrisPoint s, DebrisRelief r)
{
    // u = 4 × numéro + 2 + travers (-1 à 1), v = 2 × sorte + 0,5 + longueur (0 à 1) : ovale, éventail, à lobes.
    float id = floor(s.UV.x / 4.0);
    float x = s.UV.x - id * 4.0 - 2.0;
    float kind = floor(s.UV.y / 2.0);
    float t = saturate(s.UV.y - kind * 2.0 - 0.5);
    float3 leaf = Hash33(float3(id, s.Seed, 9.0));
    float3 brown = lerp(float3(0.085, 0.045, 0.02), float3(0.17, 0.085, 0.03), leaf.x);
    float3 ochre = lerp(float3(0.24, 0.13, 0.028), float3(0.27, 0.18, 0.035), leaf.y);
    float3 color = kind > 0.5 && kind < 1.5 ? lerp(ochre, float3(0.3, 0.215, 0.05), leaf.z) : lerp(brown, ochre, smoothstep(0.62, 0.9, leaf.y));

    // Pourriture par le bord, nervures plus claires.
    float rot = DebrisNoise(float3(s.Local.xz * 85.0, id)).w;
    color = lerp(color, float3(0.028, 0.019, 0.012), smoothstep(0.35, 0.85, rot * 0.7 + 0.45 * abs(x) * leaf.z + 0.25 * leaf.x));
    float seen = MatFineSeen(s.Pixel, 0.0016);
    float main = kind > 0.5 && kind < 1.5 ? frac(x * 9.0) - 0.5 : x * 0.5;
    float sides = kind < 0.5 ? abs(frac(t * 7.0 - abs(x) * 1.6) - 0.5) : 0.5;
    float vein = max(1.0 - smoothstep(0.02, 0.07, abs(main)), (1.0 - smoothstep(0.03, 0.12, sides)) * 0.6);
    color *= 1.0 + 0.55 * vein * seen;
    VilleMaterial m = DebrisMake(color * 0.72, lerp(0.15, 0.28, leaf.z), DebrisBump(s, r.Slope), 0.55);
    return m;
}

VilleMaterial DebrisButt(DebrisPoint s)
{
    // v : mètres depuis le bout du filtre, long de 21 mm.
    float cork = Hash31(float3(floor(s.UV.x * 14.0), floor(s.UV.y / 0.0012), s.Seed));
    float3 filter = lerp(float3(0.3, 0.17, 0.065), float3(0.17, 0.09, 0.035), step(0.72, cork) * MatFineSeen(s.Pixel, 0.0014));
    float3 paper = float3(0.27, 0.26, 0.235);
    float3 color = lerp(filter, paper, step(0.021, s.UV.y));
    color = lerp(color, 0.018, smoothstep(0.03, 0.04, s.UV.y));
    VilleMaterial m = DebrisMake(color * 0.8, 0.4, s.Normal, 0.35);
    return m;
}

// Un éclat cassé pris dans une matière photographiée : la photo posée sur la face, dans le repère de la pièce.
ScanTexel DebrisScan(int scan, DebrisPoint s, out MatFrame f)
{
    float3 local = DebrisTurnBack(s.Turn, s.Normal);
    f = MatMakeFrame(s.Local, local);
    return ScanRead(scan, f.P + s.Random.xy * 5.0, float4(s.Pixel, 0.0, 0.0, s.Pixel));
}

VilleMaterial DebrisAsphalt(DebrisPoint s)
{
    // Bitume cassé : graviers pris dans un liant noir ; l'eau y laisse un film.
    MatFrame f;
    ScanTexel t = DebrisScan(SCAN_ASPHALTWORN, s, f);
    float tone = lerp(0.45, 1.15, DebrisNoise(s.Local * 34.0 + s.Seed).w);
    float3 n = DebrisTurn(s.Turn, MatTiltNormal(f, t.Tilt, 1.0));
    VilleMaterial m = DebrisMake(t.Color * tone * 0.75, 0.62, n, 0.0);
    MatDampen(m, Weather.y * lerp(0.75, 1.0, saturate(s.Normal.y)), 0.5, lerp(0.3, 0.2, saturate(s.Normal.y)));
    return m;
}

VilleMaterial DebrisMasonry(DebrisPoint s)
{
    // Miettes de mur : brique, mortier et plâtre selon la miette ; la teinte de la pièce est celle de la brique.
    MatFrame f;
    ScanTexel t = DebrisScan(SCAN_RUBBLE, s, f);
    float pick = ValueNoise(s.Local * 21.0 + s.Seed);
    float grain = Luminance(t.Color) / max(Luminance(ScanMean(SCAN_RUBBLE)), 0.01);
    float3 brick = s.Tint * lerp(0.7, 1.25, frac(pick * 7.0));
    float3 mortar = float3(0.24, 0.23, 0.21);
    float3 color = lerp(brick, mortar, smoothstep(0.58, 0.64, pick + 0.25 * (s.Style - 0.5)));
    float3 n = DebrisTurn(s.Turn, MatTiltNormal(f, t.Tilt, 0.8));
    VilleMaterial m = DebrisMake(color * clamp(grain, 0.55, 1.5), 0.8, n, 0.0);
    MatDampen(m, Weather.y * 0.9, 0.9, 0.34);
    return m;
}

VilleMaterial DebrisWood(DebrisPoint s)
{
    // Bois de palette, gris et brun, noir d'eau : fil le long de u, cernes aux bouts (u à partir de 100).
    float2 p = s.UV;
    float board = floor(p.y * 2.0);
    float grain;
    if (p.x > 99.0)
    {
        float ring = length(float2(p.x - 100.0 - 0.03, p.y + 0.05));
        grain = lerp(0.5, 0.5 + 0.5 * sin(ring * TAU / 0.004), MatFineSeen(s.Pixel, 0.0016)) * 0.7;
    }
    else
    {
        float wide = DebrisNoise(float3(p.x * 2.6, p.y * 62.0, board)).w;
        float fine = DebrisNoise(float3(p.x * 9.0, p.y * 330.0, board)).w;
        grain = lerp(wide, 0.5 * wide + 0.5 * fine, MatFineSeen(s.Pixel, 0.002));
    }

    float3 color = lerp(float3(0.21, 0.135, 0.075), float3(0.135, 0.12, 0.1), smoothstep(0.3, 0.7, s.Cloud)) * lerp(0.5, 1.2, grain);
    float3 n = DebrisBump(s, float3(0.0, 0.0, (grain - 0.5) * 0.25));
    VilleMaterial m = DebrisMake(color, 0.7, n, 0.0);
    MatDampen(m, Weather.y * lerp(0.8, 1.0, saturate(s.Normal.y)), 0.75, lerp(0.36, 0.24, saturate(s.Normal.y)));
    return m;
}

VilleMaterial DebrisLook(int material, DebrisPoint s, DebrisRelief r)
{
    [branch]
    switch (material)
    {
        case DEBRIS_PAPER: return DebrisPaper(s, r);
        case DEBRIS_CARD: return DebrisCard(s, r);
        case DEBRIS_CARDEDGE: return DebrisCardEdge(s);
        case DEBRIS_PRINT: return DebrisPrint(s, r);
        case DEBRIS_METAL: return DebrisMetal(s, r);
        case DEBRIS_PLASTIC: return DebrisPlastic(s, r);
        case DEBRIS_FILM: return DebrisFilm(s, r);
        case DEBRIS_BAG: return DebrisBag(s, r);
        case DEBRIS_CLEAR: return DebrisClear(s, r);
        case DEBRIS_GLASS: return DebrisGlass(s);
        case DEBRIS_LEAF: return DebrisLeaf(s, r);
        case DEBRIS_BUTT: return DebrisButt(s);
        case DEBRIS_ASPHALT: return DebrisAsphalt(s);
        case DEBRIS_MASONRY: return DebrisMasonry(s);
        case DEBRIS_WOOD: return DebrisWood(s);
        case DEBRIS_CLOTH: return DebrisCloth(s, r);
        default: return DebrisMake(float3(0.004, 0.004, 0.004), 0.9, s.Normal, 0.0);     // creux : ouverture d'une canette, goulot
    }
}

VilleMaterial DebrisMaterial(KitPixel p)
{
    DebrisPoint s;
    int material = (int)(p.Material + 0.5);
    s.World = p.World;
    s.Turn = p.Trim;
    s.UV = p.UV;
    s.Tint = p.Color.rgb;
    s.Local = DebrisTurnBack(p.Trim, p.World - float3(p.Extra.x, p.Color.a, p.Extra.y));
    s.Style = floor(p.Seed / 1024.0);
    s.Seed = p.Seed - s.Style * 1024.0;
    s.Random = Hash33(float3(s.Seed, 3.0, 57.0));

    // Une surface lisse porte sa normale dans ses coordonnées ; un plastique en tube a de vraies coordonnées, sous 1.
    bool smoothed = material == DEBRIS_FILM || material == DEBRIS_BAG || material == DEBRIS_CLOTH || (material == DEBRIS_PLASTIC && p.UV.x > 1.5);
    s.Normal = normalize(p.Normal);
    if (smoothed)
    {
        s.Normal = DebrisTurn(p.Trim, DebrisSmooth(p.UV));
    }

#ifdef MAUS_RAYS
    s.Pixel = MatRayFootprint;
#else
    float3 toEye = CameraPos - p.World;
    float distance = length(toEye);
    s.Pixel = distance * 2.0 / (Proj._22 * Resolution.y) / max(sqrt(abs(dot(s.Normal, toEye)) / max(distance, 1e-3)), 0.4);
#endif

    // Chaussée et ruelle à 0, trottoir à sa hauteur.
    float ground = abs(p.World.x) > StreetShape.x && abs(p.World.x) < StreetShape.w ? StreetShape.y : 0.0;
    s.Low = saturate(1.0 - (p.World.y - ground) / 0.07);
    s.Cloud = MatConcreteMap.SampleLevel(AnisoWrap, (s.Local.xz + s.Local.y * 0.7) / 0.52 + s.Random.xy * 5.0, MatLodFor(s.Pixel, 0.52 / 1024.0)).a;

    int known = clamp(material - DEBRIS_FIRST, 0, DEBRIS_LAST - DEBRIS_FIRST);
    DebrisRelief r = (DebrisRelief)0;
    DebrisPoint fold = s;
    [loop]
    for (int i = 0; i < (Light ? 1 : 3); i++)
    {
        if (DebrisFoldForce[known][i] > 0.0)
        {
            DebrisFold(r, fold, DebrisFoldSize[known][i], DebrisFoldForce[known][i], i * 2.0);

            // Un sac de caisse est froissé serré : ses petits plis suivent les grands, sinon leurs cases s'alignent en quadrillage.
            fold.Local = s.Local + r.Slope * (material == DEBRIS_BAG ? 1.2 * DebrisFoldSize[known][i] : 0.0);
        }
    }

    VilleMaterial m = DebrisLook(material, s, r);
    if (material >= DEBRIS_FIRST)
    {
        DebrisGrime(m, s, DebrisWear[known].x);
        DebrisBeads(m, s, DebrisWear[known].y, DebrisWear[known].z);
    }

    return m;
}

#endif
