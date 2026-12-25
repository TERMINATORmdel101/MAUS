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
    { 0.2, 0.01, 0.0 }, { 0.25, 0.01, 0.0 }, { 0.2, 0.01, 0.0 }, { 0.5, 0.0085, 0.8 },
    { 0.4, 0.008, 0.6 }, { 0.4, 0.0085, 0.8 }, { 0.3, 0.011, 1.0 }, { 0.2, 0.009, 0.9 },
    { 0.12, 0.009, 0.7 }, { 0.2, 0.008, 0.5 }, { 0.3, 0.01, 0.0 }, { 0.3, 0.01, 0.0 },
    { 0.05, 0.01, 0.0 }, { 0.3, 0.01, 0.0 }, { 0.45, 0.01, 0.0 }, { 0.35, 0.0095, 1.0 },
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

// Papier et sac de caisse sont si minces que la lumière venue d'en haut les traverse : vue de côté, leur face n'est jamais noire. Leur normale se
// redresse d'une part. Jusqu'à 0,3, une face verticale reste sous la pente où le module des reflets la prendrait pour du sol ; au-delà, c'est à
// sa rugosité de l'en écarter.
float3 DebrisThin(float3 n, float share)
{
    return normalize(lerp(n, float3(0.0, 1.0, 0.0), share));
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
    float dirt = saturate(amount * smoothstep(0.35, 0.95, s.Cloud + 0.35 * s.Low) + 0.3 * s.Low * amount);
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

// Une page : colonnes, titres gras, images et lignes de faux mots, un blanc sous chaque article. Rien ne s'y lit : des tirets de longueurs au
// hasard, des signes inventés. Rend la part d'encre ; au loin, sa moyenne : les lignes font un gris, les titres et les images restent.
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
    [branch]
    if (r.x > 0.8)
    {
        // Une image : des masses grises.
        ink = (0.28 + 0.55 * DebrisPhoto(p * 1.8, seed)) * smoothstep(0.002, 0.004, fy) * (1.0 - smoothstep(block - 0.006, block - 0.004, fy));
    }
    else if (r.y > 0.5 && fy < 0.026)
    {
        // Un titre : deux rangées de signes, la seconde plus courte.
        float row = floor(fy / 0.013);
        ink = 0.95 * DebrisWord(float2(fx - 0.004, fy - row * 0.013 - 0.0015) / 0.0105, row < 0.5 ? 5.0 : 2.0 + floor(r.z * 3.0), seed + story * 7.0 + tale * 3.0 + row, pixel / 0.0105);
    }
    else
    {
        const float pitch = 0.0032;
        float row = floor(fy / pitch);
        float y = fy / pitch - row;
        float letters = floor(p.x / (pitch * 0.55));
        float word = step(0.24, Hash31(float3(letters * 0.34, row + tale * 40.0, seed)));
        float stroke = lerp(0.55, 1.0, Hash31(float3(letters, row, seed + 3.0)));
        float drawn = smoothstep(0.2, 0.3, y) * (1.0 - smoothstep(0.72, 0.82, y)) * word * stroke;
        ink = lerp(0.23, drawn * 0.75, MatFineSeen(pixel, pitch * 0.45)) * step(fy, block - 0.007);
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

// Une semelle sur une feuille : des barres de caoutchouc dans un pied. Une feuille sur deux ; au loin, un voile.
float DebrisSole(float2 p, DebrisPoint s)
{
    float2 turn;
    sincos(s.Random.x * TAU, turn.x, turn.y);
    float2 q = p - 0.11 - 0.1 * s.Random.yz;
    q = float2(q.x * turn.y + q.y * turn.x, q.y * turn.y - q.x * turn.x);
    float foot = smoothstep(0.004, -0.004, length(float2(q.x, max(abs(q.y) - 0.085, 0.0))) - 0.04) * step(0.016, abs(q.y - 0.03));
    float bars = lerp(0.55, smoothstep(0.2, 0.34, abs(frac((q.y + abs(q.x) * 0.5) / 0.012) - 0.5)), MatFineSeen(s.Pixel, 0.005));
    return foot * bars * smoothstep(0.3, 0.6, DebrisNoise(float3(p * 45.0, s.Seed)).w) * step(0.5, s.Random.y);
}

VilleMaterial DebrisPaper(DebrisPoint s, DebrisRelief r)
{
    // Même détrempé, le papier reste ce qu'il y a de plus clair sur un pavé mouillé : gris où l'eau l'a pris, presque blanc sur ses plis.
    float3 paper = lerp(float3(0.6, 0.585, 0.545), float3(0.5, 0.465, 0.39), s.Random.z);
    float3 color = paper;
    if (s.Style < 0.5)
    {
        color = lerp(paper, float3(0.03, 0.03, 0.033), DebrisInk(s.UV, s.Seed, s.Pixel));
    }
    else if (s.Style < 1.5)
    {
        color = DebrisFlyer(s.UV, s, paper);
    }
    else if (s.Style < 2.5)
    {
        // Kraft d'un sac en papier, ou serviette brune.
        color = float3(0.31, 0.215, 0.13) * lerp(0.85, 1.15, s.Random.x);
    }

    float under = smoothstep(0.35, 0.8, s.Cloud + 0.2 * s.Low);
    color *= lerp(1.0, 0.7, under) * (1.0 - 0.45 * DebrisSole(s.UV, s));
    color *= 1.0 + 0.25 * smoothstep(0.75, 1.0, r.Ridge);

    // À plat, la feuille colle au sol : ses facettes se fondent à demi ; un pli, un coin relevé ou une boule gardent les leurs.
    float3 up = DebrisTurn(s.Turn, float3(0.0, 1.0, 0.0));
    float flat = smoothstep(0.86, 0.985, dot(s.Normal, up));
    float3 n = normalize(lerp(s.Normal, up, 0.5 * flat));

    // Creux d'un paquet froissé, dessous d'une page : du papier blanc s'y éclaire de ses propres plis. Une face qui penche vers le bas compte
    // comme verticale, un peu plus sombre ; toute face raide est trop froissée pour refléter la rue.
    float below = 1.0 - smoothstep(-0.2, 0.0, n.y);
    float steep = 1.0 - smoothstep(0.5, 0.85, n.y);
    color *= lerp(1.0, 0.6, below);
    s.Normal = DebrisThin(normalize(lerp(n, float3(n.x, 0.1, n.z), below)), lerp(0.3, 0.5, steep));
    float3 slope = r.Slope * lerp(1.0, 0.6, under) * lerp(1.0, 0.75, flat);
    float rough = saturate(lerp(0.4, 0.27, under) + 0.4 * r.Lost);
    return DebrisMake(color, max(rough, 0.66 * steep), DebrisBump(s, slope), lerp(0.3, 0.5, under));
}

// Étiquette d'expédition : blanche, des lignes et un code à barres que personne ne peut lire, un coin arraché. x : sa couleur, y : sa part.
float2 DebrisTicket(float2 q, DebrisPoint s)
{
    float edge = max(abs(q.x) - 0.07, abs(q.y) - 0.05);
    float torn = q.x + q.y - 0.088 + 0.012 * DebrisNoise(float3(q * 160.0, s.Seed)).w;
    float share = 1.0 - DebrisStep(0.0, max(edge, torn), s.Pixel, 1.0);
    float bars = step(0.46, Hash31(float3(floor(q.x / 0.0013), 2.0, s.Seed)));
    float code = step(abs(q.y + 0.022), 0.015) * step(abs(q.x), 0.052) * lerp(0.54, bars, MatFineSeen(s.Pixel, 0.0013));
    float rows = step(0.004, q.y) * step(q.y, 0.04) * step(abs(q.x + 0.012), 0.046 - 0.02 * Hash31(float3(floor(q.y / 0.008), 4.0, s.Seed)));
    float lines = rows * lerp(0.3, step(0.62, frac(q.y / 0.008)), MatFineSeen(s.Pixel, 0.003));
    return float2(lerp(0.46, 0.03, max(code, lines * 0.8)), share);
}

VilleMaterial DebrisCard(DebrisPoint s, DebrisRelief r)
{
    // Kraft : brun clair où il tient encore, plus sombre et plus lisse par nappes où l'eau l'a pris ; des fibres courtes, sans direction.
    float2 p = s.UV;
    float outside = step(p.x, 5.0);
    p.x -= p.x > 5.0 ? 10.0 : 0.0;
    float fibre = lerp(0.5, 0.55 * DebrisNoise(float3(p * 230.0, s.Seed)).w + 0.45 * DebrisNoise(float3(p.yx * 74.0, s.Seed + 5.0)).w, MatFineSeen(s.Pixel, 0.004));
    float water = s.Cloud + 0.3 * s.Low + 0.14 * (DebrisNoise(float3(p * 26.0, s.Seed + 9.0)).w - 0.5);
    float soaked = smoothstep(0.56, 0.92, water);
    float3 color = lerp(float3(0.31, 0.212, 0.128), float3(0.25, 0.178, 0.112), s.Random.x) * lerp(0.86, 1.12, fibre) * lerp(1.0, 0.52, soaked);

    // Ce que la boîte avait d'imprimé : deux pictogrammes simples, passés.
    float2 q = float2(abs(p.x - 0.1) - 0.31, p.y - 0.26);
    float box = max(abs(q.x), abs(q.y)) - 0.03;
    float print = 1.0 - DebrisStep(0.0025, abs(box), s.Pixel, 1.0);
    print = max(print, (1.0 - DebrisStep(0.004, abs(q.x), s.Pixel, 1.0)) * (1.0 - DebrisStep(0.018, abs(q.y), s.Pixel, 1.0)));
    color = lerp(color, s.Tint * 0.3 + 0.02, print * outside * 0.7 * smoothstep(0.2, 0.6, fibre + 0.15) * step(0.35, s.Random.z));

    // Les rainures d'une boîte sont à u = 0, v = 0 et v = 0,35 (VilleDebrisMeshes) : le papier y casse, et les cannelures ne se devinent que là.
    float seam = min(abs(p.x), min(abs(p.y), abs(p.y - 0.35)));
    float crushed = exp(-seam * seam / 0.0005);
    float flute = cos(p.x * TAU / 0.0075) * MatFineSeen(s.Pixel, 0.0025);
    color *= (1.0 + 0.13 * flute * crushed) * (1.0 - 0.38 * (1.0 - smoothstep(0.0012, 0.0045, seam)) * MatFineSeen(s.Pixel, 0.002));
    color = lerp(color, float3(0.34, 0.25, 0.165), 0.35 * smoothstep(0.004, 0.008, seam) * (1.0 - smoothstep(0.008, 0.016, seam)) * fibre);

    // Un reste de ruban en travers d'une rainure, arraché : lisse, un peu plus sombre, des bulles dessous.
    float end = 0.05 + 0.08 * s.Random.y + 0.016 * DebrisNoise(float3(p.x * 170.0, 2.0, s.Seed)).w;
    float tape = (1.0 - DebrisStep(0.024, abs(p.x - 0.1 - 0.05 * s.Random.z), s.Pixel, 1.0)) * (1.0 - DebrisStep(end, p.y, s.Pixel, 1.0)) * outside * step(0.3, s.Random.y);
    float bubble = smoothstep(0.5, 0.75, DebrisNoise(float3(p * 95.0, s.Seed + 3.0)).w);
    color = lerp(color, lerp(float3(0.135, 0.085, 0.042), float3(0.25, 0.175, 0.105), bubble), tape * 0.8);

    float2 ticket = DebrisTicket(p - float2(0.12 + 0.03 * s.Random.y, 0.2), s);
    ticket.y *= outside * step(s.Random.z, 0.55);
    color = lerp(color, ticket.x * lerp(float3(1.0, 0.98, 0.92), float3(0.72, 0.7, 0.64), soaked), ticket.y);
    float rough = lerp(lerp(lerp(0.52, 0.27, soaked), 0.14, tape), 0.34, ticket.y);
    VilleMaterial m = DebrisMake(color, saturate(rough + 0.3 * r.Lost), DebrisBump(s, r.Slope * lerp(1.0, 1.7, crushed)), lerp(lerp(0.2, 0.5, soaked), 0.6, tape));
    return m;
}

VilleMaterial DebrisCardEdge(DebrisPoint s)
{
    // La tranche : deux feuilles et la vague entre elles ; de loin, une ligne sombre.
    float wave = 0.5 + 0.34 * sin(s.UV.x * TAU / 0.0075);
    float sheet = max(step(s.UV.y, 0.14), step(0.86, s.UV.y));
    float line0 = 1.0 - smoothstep(0.08, 0.2, abs(s.UV.y - wave));
    float solid = lerp(0.5, max(sheet, line0), MatFineSeen(s.Pixel, 0.002));
    VilleMaterial m = DebrisMake(lerp(float3(0.02, 0.014, 0.009), float3(0.26, 0.18, 0.108), solid) * lerp(1.0, 0.75, s.Low), 0.55, s.Normal, 0.25);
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

    // Passé au soleil, puis rayé et usé par le bitume jusqu'à l'alu ou au carton ; la boue en a gardé des traînées.
    c = lerp(c, Luminance(c).xxx, 0.3) * 0.92 + 0.012;
    float scratch = DebrisNoise(float3(s.Local.x * 240.0, s.Local.y * 60.0, s.Local.z * 240.0 + s.Seed)).w;
    float worn = smoothstep(0.68, 0.8, scratch) * MatFineSeen(s.Pixel, 0.004) * lerp(0.4, 1.0, s.Random.x);
    c = lerp(c, float3(0.32, 0.32, 0.31), worn * 0.7);
    float mud = smoothstep(0.5, 0.78, DebrisNoise(s.Local * 46.0 + s.Random * 9.0).w);
    c = lerp(c, float3(0.055, 0.048, 0.038), 0.55 * mud);
    VilleMaterial m = DebrisMake(c, 0.2 + 0.18 * worn + 0.16 * mud, DebrisBump(s, r.Slope), 0.5);
    return m;
}

VilleMaterial DebrisMetal(DebrisPoint s, DebrisRelief r)
{
    // De l'alu mat, voilé d'eau sale : la part qui diffuse le garde gris loin de tout reflet, là où du métal nu serait un trou noir.
    VilleMaterial m = DebrisMake(float3(0.5, 0.505, 0.51), 0.3 + 0.2 * r.Lost, DebrisBump(s, r.Slope), 0.45);
    m.Metallic = 0.6;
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
    // Plastique transparent : le pavé mouillé vu à travers, un peu éclairci ; ses bords et ses plis blanchis en dessinent la forme.
    float3 v = normalize(CameraPos - s.World);
    float rim = 1.0 - saturate(dot(s.Normal, v));
    float3 color = lerp(float3(0.1, 0.108, 0.112), float3(0.34, 0.36, 0.37), rim * rim);
    color = lerp(color, float3(0.42, 0.44, 0.45), 0.5 * smoothstep(0.7, 1.0, r.Ridge));
    VilleMaterial m = DebrisMake(color, 0.09 + 0.3 * r.Lost, DebrisBump(s, r.Slope), 0.65);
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
    // Sac de caisse : pâle, mince ; plus clair où deux épaisseurs se touchent, plus gris où ce qu'il y a derrière se devine.
    float3 pale = lerp(float3(0.52, 0.5, 0.46), float3(0.4, 0.47, 0.49), s.Random.y);
    float thick = lerp(0.62, 1.0, smoothstep(0.3, 0.8, s.Cloud));
    float3 color = pale * thick * (1.0 + 0.3 * smoothstep(0.8, 1.0, r.Ridge));

    // Un aplat rond, passé : aucune marque. Sur un sac vide seulement : au col d'un sac noué, ce serait une tache.
    float2 q = s.Local.xz - (s.Random.xy - 0.5) * 0.08;
    float mark = (1.0 - DebrisStep(0.052, length(q * float2(1.0, 1.25)), s.Pixel, 1.0)) * step(s.Random.z, 0.5) * step(s.Local.y, 0.08);
    color = lerp(color, s.Tint * 0.8 * thick + 0.02, mark * 0.75);
    s.Normal = DebrisThin(s.Normal, 0.3);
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

// Bitume cassé, sec : la cassure est fraîche, elle montre plus de cailloux que la route usée, et plus clairs ; un gravier sur trois est un de ces
// cailloux, seul. photo et mean : un point de la photo du bitume et sa moyenne.
float3 DebrisTar(float3 photo, float3 mean, DebrisPoint s)
{
    float light = clamp(Luminance(photo) / max(Luminance(mean), 0.01), 0.35, 2.2);
    float4 lump = DebrisNoise(s.Local * 34.0 + s.Seed);
    float3 granite = lerp(float3(0.165, 0.162, 0.158), float3(0.2, 0.178, 0.15), Hash31(floor(s.Local * 40.0) + s.Seed));
    float stone = max(smoothstep(1.05, 1.45, light), smoothstep(0.62, 0.7, lump.w));
    return lerp(float3(0.066, 0.065, 0.063) * lerp(0.8, 1.35, lump.w), granite, stone) * lerp(1.0, light, 0.45);
}

// Ce que le bitume cassé boit : presque rien, il est gras.
static const float DebrisTarPores = 0.2;

VilleMaterial DebrisAsphalt(DebrisPoint s)
{
    // Un film d'eau sur les faces du dessus, où les lampes accrochent.
    MatFrame f;
    ScanTexel t = DebrisScan(SCAN_ASPHALTWORN, s, f);
    float3 n = DebrisTurn(s.Turn, MatTiltNormal(f, t.Tilt, 1.4));
    VilleMaterial m = DebrisMake(DebrisTar(t.Color, ScanMean(SCAN_ASPHALTWORN), s), 0.62, n, 0.0);
    MatDampen(m, Weather.y * lerp(0.75, 1.0, saturate(s.Normal.y)), DebrisTarPores, lerp(0.34, 0.17, saturate(s.Normal.y)));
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

    // Une surface lisse porte sa normale dans ses coordonnées ; un plastique en tube, une feuille de papier ont de vraies coordonnées, sous 1,5.
    bool either = material == DEBRIS_PLASTIC || material == DEBRIS_PAPER;
    bool smoothed = material == DEBRIS_FILM || material == DEBRIS_BAG || material == DEBRIS_CLOTH || (either && p.UV.x > 1.5);
    s.Normal = normalize(p.Normal);
    if (smoothed)
    {
        float3 n = DebrisSmooth(p.UV);
        s.Normal = DebrisTurn(p.Trim, n);
        if (material == DEBRIS_PAPER)
        {
            // En boule, la page n'a plus de sens de lecture : son motif se lit dans le repère de la pièce, tourné d'un côté à l'autre.
            float3 q = s.Local;
            float3 side = abs(n);
            s.UV = 0.4 + (side.y > max(side.x, side.z) ? q.xz : side.x > side.z
                ? float2(0.8 * q.z + 0.6 * q.y, 0.8 * q.y - 0.6 * q.z)
                : float2(0.6 * q.x - 0.8 * q.y, 0.8 * q.x + 0.6 * q.y));
        }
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
