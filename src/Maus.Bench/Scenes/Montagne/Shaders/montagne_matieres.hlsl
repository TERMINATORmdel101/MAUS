// Benchmark MAUS 2.0, « Aube en montagne » : les matières du relief, incluses par montagne.hlsl après la forêt. Code original (GPL-3.0).
// Chaque point reçoit un mélange de matières d'après l'altitude, la pente, l'exposition (adret ou ubac), les croupes et les creux,
// la paroi qui le domine, l'ombre d'une journée, la neige en amont, et des bruits lents qui font que deux versants ne se
// ressemblent pas : roche en place (granite clair, gneiss, schiste sombre ; strates ocre, rouille et sombres, filons clairs, bande
// pâle des hautes parois ; coulures mouillées sous les névés et dans les couloirs ; lichens jaune-vert et orangés), éboulis fins
// triés en stries et gros blocs au pied des coulées, lits de torrent secs, moraine et terre, pelouse alpine (pré vert des creux,
// pelouse sèche olive puis paille, pelouse à affleurements au contact de la roche), lande en touffes, neige fraîche en haut,
// vieille et salie au bord des névés, glace bleutée des faces raides.
// Les champs lents (bruits de 150 m à 6 km, formes du relief) sont calculés une fois par la carte dans la carte du sol (t15,
// GroundBakePS) : la marche ne paie que trois lectures. Les photographies (t1 à t6) : la roche et les éboulis donnent leur grain,
// les trois pelouses leur dessin et une part de leur couleur ; toutes posées sans grille, à une taille qui double quand la
// distance double.

Texture2D Ground : register(t15);

struct Surface
{
    float3 Albedo;
    float3 Normal;
    float Roughness;
    float Snow;
    float Forest;
    float Canopy;
};

// Couleurs des matières (lumière linéaire).
static const float3 Granite = float3(0.275, 0.255, 0.23);
static const float3 Gneiss = float3(0.18, 0.155, 0.13);
static const float3 Schist = float3(0.070, 0.070, 0.078);
static const float3 Ochre = float3(0.30, 0.18, 0.085);
static const float3 Rust = float3(0.23, 0.105, 0.055);
static const float3 PaleBand = float3(0.40, 0.33, 0.21);
static const float3 ScreeGrey = float3(0.265, 0.25, 0.23);
static const float3 Gravel = float3(0.29, 0.275, 0.25);
static const float3 Moraine = float3(0.195, 0.17, 0.14);
static const float3 Earth = float3(0.115, 0.085, 0.058);
static const float3 TurfGreen = float3(0.060, 0.086, 0.032);
static const float3 TurfOlive = float3(0.115, 0.112, 0.046);
static const float3 TurfStraw = float3(0.235, 0.172, 0.074);
static const float3 TurfRust = float3(0.17, 0.095, 0.045);
static const float3 HeathDark = float3(0.062, 0.075, 0.040);
static const float3 HeathRust = float3(0.110, 0.068, 0.040);
static const float3 OldSnow = float3(0.80, 0.76, 0.70);
static const float3 Ice = float3(0.40, 0.52, 0.60);

// Moyennes des photographies (lumière linéaire). Neige : la photographie « Snow 02 » ne sert plus que par ses normales.
static const float3 SnowMean = float3(0.379, 0.379, 0.389);
static const float4 TurfMean = float4(0.171, 0.123, 0.028, 1.0);
static const float4 OutcropMean = float4(0.136, 0.090, 0.031, 1.0);
static const float4 MeadowMean = float4(0.083, 0.078, 0.014, 1.0);

// Côté d'une photographie sur le relief à moins de PhotoNear de la caméra (mètres) ; il double ensuite avec la distance.
static const float PhotoNear = 600.0;
static const float StoneTile = 44.0;
static const float TurfTile = 60.0;
static const float OutcropTile = 90.0;
static const float MeadowTile = 100.0;
static const float SnowTile = 6.0;

// Normales des photographies : seulement à moins de cette distance (mètres).
static const float DetailFar = 3500.0;

// Aucune pelouse au-dessus de cette altitude : ses photographies n'y sont pas lues.
static const float TurfTop = 5800.0;

// Neige : altitude de la ligne, et part de l'altitude au plus (au-delà de 70° environ, la neige ne tient à aucune altitude).
static const float SnowLineBase = 5650.0;
static const float SnowSteepCap = 0.40;

// ---------------------------------------------------------------------------------------------------------------
// Carte du sol : douze champs lents sur la grille du relief (16,9 m), en trois parts côte à côte, calculés une fois.
// Première part : grand bruit (2,6 km), provinces de roche (6 km), bruit moyen (380 m), croupe ou couloir (relief moins sa
// moyenne sur 270 m). Deuxième : paroi qui domine le point, raideur du relief lissé (sans les bosses du détail), plaques
// fines (150 à 37 m), stries le long de la ligne de pente. Troisième : neige en amont (eau de fonte), ravine (creux en travers
// de la pente), plaques de lande (240 m), ombre d'une journée.
// ---------------------------------------------------------------------------------------------------------------

static const float GroundNoiseRange = 0.6;
static const float GroundCrestRange = 200.0;

// Côté d'une part de la carte, en points : celui du relief (MontagneRelief.Size).
static const float GroundSize = 2048.0;

// Stries le long de la ligne de pente (coulures, tri des éboulis, langues de neige) : un bruit étiré dans le sens de la pente.
// La direction est ramenée à huit directions fixes, les deux voisines mélangées : le motif ne glisse pas quand la pente tourne.
float FallLines(float2 xz, float2 down, float across, float along)
{
    float a = atan2(down.y, down.x) * (4.0 / PI) + 8.0;
    float i = floor(a);
    float a0 = fmod(i, 8.0) * (PI / 4.0);
    float a1 = fmod(i + 1.0, 8.0) * (PI / 4.0);
    float2 d0 = float2(cos(a0), sin(a0));
    float2 d1 = float2(cos(a1), sin(a1));
    float n0 = Noise2(float2(dot(xz, float2(-d0.y, d0.x)) / across + a0 * 31.0, dot(xz, d0) / along));
    float n1 = Noise2(float2(dot(xz, float2(-d1.y, d1.x)) / across + a1 * 31.0, dot(xz, d1) / along));
    return lerp(n0, n1, a - i);
}

// Neige en un point du relief lissé, comme dans Material mais sans le grain : positive là où elle tient.
float BakeSnowHold(float2 q, float big)
{
    float e = Params3.w * 2.0;
    float3 nn = normalize(float3(MapHeight(q - float2(e, 0.0), 1.0) - MapHeight(q + float2(e, 0.0), 1.0), 2.0 * e,
        MapHeight(q - float2(0.0, e), 1.0) - MapHeight(q + float2(0.0, e), 1.0)));
    float snowLine = SnowLineBase + big * 550.0 - nn.z * 300.0;
    return nn.y - 0.74 + min((MapHeight(q, 1.0) - snowLine) / 2200.0, SnowSteepCap);
}

// Ombre d'une journée : part de trois soleils (sud-est et sud-ouest à 23°, sud à 37°) que le relief cache, de 0 (plein soleil) à 1.
float BakeShade(float2 xz)
{
    static const float3 suns[3] = { float3(0.78, -0.62, 0.42), float3(0.0, -1.0, 0.75), float3(-0.78, -0.62, 0.42) };
    float h0 = MapHeight(xz, 1.0) + 12.0;
    float shade = 0.0;
    for (int d = 0; d < 3; d++)
    {
        float lit = 1.0;
        float s = 50.0;
        for (int k = 0; k < 14; k++)
        {
            lit = min(lit, (h0 + s * suns[d].z - MapHeight(xz + suns[d].xy * s, 1.0 + k * 0.2)) / (s * 0.22));
            s *= 1.36;
        }
        shade += 1.0 - saturate(lit);
    }
    return shade / 3.0;
}

float4 GroundBakePS(FullscreenOut input) : SV_Target
{
    float part = floor(input.UV.x * 3.0);
    float2 uv = float2(input.UV.x * 3.0 - part, input.UV.y);
    float side = 2.0 * Params3.z;
    float2 xz = float2((uv.x - 0.5) * side, (0.5 - uv.y) * side);
    float big = Fbm2(xz / 2600.0, 4);
    if (part < 0.5)
    {
        float geo = Fbm2(xz / 6100.0 + 41.0, 3);
        float mid = Fbm2(xz / 380.0, 3);
        float crest = MapHeight(xz, 0.0) - MapHeight(xz, 4.0);
        return saturate(float4(float3(big, geo, mid) * GroundNoiseRange, crest / GroundCrestRange) + 0.5);
    }
    // Pente du relief lissé (34 m) : son sens donne l'amont et les stries.
    float e = Params3.w * 2.0;
    float2 slope = float2(MapHeight(xz - float2(e, 0.0), 1.0) - MapHeight(xz + float2(e, 0.0), 1.0),
        MapHeight(xz - float2(0.0, e), 1.0) - MapHeight(xz + float2(0.0, e), 1.0));
    float2 down = slope / max(length(slope), 1e-3);
    float here2 = MapHeight(xz, 2.0);
    if (part < 1.5)
    {
        float steep = 1.0 - 2.0 * e / length(float3(slope.x, 2.0 * e, slope.y));
        float here3 = MapHeight(xz, 3.0);
        float above = max((MapHeight(xz - down * 160.0, 2.0) - here2) / 160.0, (MapHeight(xz - down * 420.0, 3.0) - here3) / 420.0);
        float wall = smoothstep(0.7, 1.1, above);
        float patch = Fbm2(xz / 150.0 + 7.0, 3);
        float lines = FallLines(xz, down, 55.0, 700.0) + 0.6 * FallLines(xz + 900.0, down, 130.0, 1500.0);
        return saturate(float4(wall, steep * 2.0, float2(patch, lines * 0.6) * GroundNoiseRange + 0.5));
    }
    // Neige en amont, le long de la ligne de pente, jusqu'à 270 m : l'eau de fonte y mouille la roche et verdit la pelouse.
    float wet = 0.0;
    for (int k = 1; k <= 6; k++)
    {
        float d = 45.0 * k;
        wet = max(wet, smoothstep(-0.02, 0.05, BakeSnowHold(xz - down * d, big)) * (1.0 - d / 320.0));
    }
    // Ravine : le relief se creuse en travers de la pente (à 34 m et à 68 m).
    float2 across = float2(-down.y, down.x);
    float hollow1 = (MapHeight(xz + across * e, 1.0) + MapHeight(xz - across * e, 1.0) - 2.0 * MapHeight(xz, 1.0)) / e;
    float hollow2 = (MapHeight(xz + across * e * 2.0, 2.0) + MapHeight(xz - across * e * 2.0, 2.0) - 2.0 * here2) / (e * 2.0);
    float channel = smoothstep(0.06, 0.30, max(hollow1, hollow2));
    float clump = Fbm2(xz / 240.0 + 13.0, 3);
    return saturate(float4(wet, channel, clump * GroundNoiseRange + 0.5, BakeShade(xz)));
}

struct GroundFields
{
    float Big;
    float Geo;
    float Mid;
    float Crest;   // mètres : croupe (> 0) ou couloir (< 0)
    float Wall;    // 1 : une paroi domine le point
    float Steep;   // 1 − cosinus de la pente du relief lissé (0,29 à 45°)
    float Patch;
    float Lines;
    float Wet;     // 1 : de la neige juste en amont
    float Channel; // 1 : fond de ravine
    float Clump;
    float Shade;   // 1 : à l'ombre du relief toute la journée
};

// Une valeur gardée longtemps est d'abord fixée par Keep (ou par saturate quand elle tient entre 0 et 1) : sans cela, le
// compilateur replie le calcul qui la donne dans chaque addition qui s'en sert, et garde vivants ses termes en plus d'elle.
float Keep(float x)
{
    return max(x, -1e4);
}

float4 Keep(float4 x)
{
    return max(x, -1e4);
}

GroundFields GroundAt(float2 xz)
{
    float2 uv = MirrorUV(MapUV(xz));
    float u = clamp(uv.x, 0.5 / GroundSize, 1.0 - 0.5 / GroundSize) / 3.0;
    float4 a = Keep((Ground.SampleLevel(LinearClamp, float2(u, uv.y), 0.0) - 0.5) * float4((1.0 / GroundNoiseRange).xxx, GroundCrestRange));
    float4 b = Keep(Ground.SampleLevel(LinearClamp, float2(u + 1.0 / 3.0, uv.y), 0.0) * float4(1.0, 0.5, (1.0 / GroundNoiseRange).xx)
        - float4(0.0, 0.0, 0.5 / GroundNoiseRange, 0.5 / GroundNoiseRange));
    float4 c = Keep(Ground.SampleLevel(LinearClamp, float2(u + 2.0 / 3.0, uv.y), 0.0) * float4(1.0, 1.0, 1.0 / GroundNoiseRange, 1.0)
        - float4(0.0, 0.0, 0.5 / GroundNoiseRange, 0.0));
    GroundFields g;
    g.Big = a.r;
    g.Geo = a.g;
    g.Mid = a.b;
    g.Crest = a.a;
    g.Wall = b.r;
    g.Steep = b.g;
    g.Patch = b.b;
    g.Lines = b.a / 0.6;
    g.Wet = c.r;
    g.Channel = c.g;
    g.Clump = c.b;
    g.Shade = c.a;
    return g;
}

// Grand bruit et bruit moyen seuls, lus un peu à côté du point (shift, en mètres) : une lecture à part, que le compilateur ne
// réunit pas à celle de GroundAt, pour que ces deux valeurs ne restent pas vivantes d'un bout à l'autre de la règle.
float2 GroundWaveAt(float2 xz, float shift)
{
    float2 uv = MirrorUV(MapUV(xz + shift));
    return (Ground.SampleLevel(LinearClamp, float2(clamp(uv.x, 0.5 / GroundSize, 1.0 - 0.5 / GroundSize) / 3.0, uv.y), 0.0).rb - 0.5) / GroundNoiseRange;
}

// ---------------------------------------------------------------------------------------------------------------
// Photographies posées sans grille : un bruit lent découpe le relief en plaques ; chaque plaque pose la photographie avec un
// autre décalage, et deux poses voisines se fondent là où le bruit passe de l'une à l'autre. La taille de la photographie double
// chaque fois que la distance double (elle garde à peu près la même taille à l'écran : jamais de petit carrelage au loin) ; deux
// niveaux voisins se fondent, chacun fixe sur le relief, le second tourné d'un quart de tour.
// ---------------------------------------------------------------------------------------------------------------

// Pose d'un niveau : peu de nombres à garder (les décalages sont recalculés à chaque photographie, chacune avec sa phase : deux
// photographies ne se répètent jamais ensemble).
struct PhotoPlace
{
    float Level;    // la photographie mesure 2 puissance Level fois sa taille de base
    float Index;    // numéro de la pose A ; la pose B est la suivante
    float Mix;      // part de la pose B
};

PhotoPlace PhotoPlaceAt(float2 xz, float level)
{
    PhotoPlace k;
    k.Level = level;
    float index = Noise2(xz / (110.0 * exp2(level)) + level * 17.0) * 4.0 + 8.0;
    k.Index = floor(index);
    k.Mix = smoothstep(0.2, 0.8, index - k.Index);
    return k;
}

// Le fondu de deux poses aplatit le contraste de la photographie : l'écart à la moyenne est regonflé en partie.
float4 Unflatten(float4 a, float4 b, float4 mean, float f)
{
    return mean + (lerp(a, b, f) - mean) / lerp(1.0, sqrt(f * f + (1.0 - f) * (1.0 - f)), 0.6);
}

// Les deux poses d'un niveau, lues et fondues (sans regonfler). phase : propre à chaque photographie.
float4 PhotoRead(Texture2D tex, float2 xz, float tile, PhotoPlace k, float px, float soft, float phase, out float4 other)
{
    float size = tile * exp2(k.Level);
    float2 uv = xz / size;
    uv = fmod(k.Level, 2.0) > 0.5 ? float2(-uv.y, uv.x) : uv;
    float lod = log2(max(1.0, px * 1024.0 / size)) + soft;
    other = tex.SampleLevel(AnisoWrap, uv + frac(float2(0.7548777, 0.5698403) * (k.Index + 1.0) + phase), lod);
    return tex.SampleLevel(AnisoWrap, uv + frac(float2(0.7548777, 0.5698403) * k.Index + phase), lod);
}

float4 PhotoValue(Texture2D tex, float4 mean, float2 xz, float tile, PhotoPlace k, float px, float soft, float phase)
{
    float4 b;
    float4 a = PhotoRead(tex, xz, tile, k, px, soft, phase, b);
    return Unflatten(a, b, mean, k.Mix);
}

// share : part du second niveau.
float4 PhotoValue2(Texture2D tex, float4 mean, float2 xz, float tile, PhotoPlace k0, PhotoPlace k1, float share, float px, float soft, float phase)
{
    return max(Unflatten(PhotoValue(tex, mean, xz, tile, k0, px, soft, phase), PhotoValue(tex, mean, xz, tile, k1, px, soft, phase), mean, share), 0.0);
}

// Pentes lues dans une texture qui réunit deux images de normales (rouge et vert de l'une, bleu et alpha de l'autre ; vert vers
// le haut de l'image), ramenées dans le repère du relief (x, z).
float4 PhotoSlopes(Texture2D tex, float2 xz, float tile, PhotoPlace k, float px, float phase)
{
    float4 b;
    float4 v = PhotoRead(tex, xz, tile, k, px, 0.0, phase, b);
    v = lerp(v, b, k.Mix) * 2.0 - 1.0;
    v.yw = -v.yw;
    return fmod(k.Level, 2.0) > 0.5 ? float4(v.y, -v.x, v.w, -v.z) : v;
}

float4 PhotoSlopes2(Texture2D tex, float2 xz, float tile, PhotoPlace k0, PhotoPlace k1, float share, float px, float phase)
{
    return lerp(PhotoSlopes(tex, xz, tile, k0, px, phase), PhotoSlopes(tex, xz, tile, k1, px, phase), share);
}

// Une photographie de pelouse réduite à trois nombres : sa clarté rapportée à sa moyenne, sa part d'herbe (l'herbe, verte ou
// jaune, a plus de vert que de bleu ; la pierre est grise), et la chaleur de son herbe (rouge sur vert, rapporté à la moyenne).
float3 TurfPhoto(Texture2D tex, float4 mean, float2 xz, float tile, PhotoPlace k0, PhotoPlace k1, float share, float px, float soft, float phase, float2 greens)
{
    float3 c = PhotoValue2(tex, mean, xz, tile, k0, k1, share, px, soft, phase).rgb;
    return float3(dot(c, float3(0.3, 0.5, 0.2)) / dot(mean.rgb, float3(0.3, 0.5, 0.2)),
        smoothstep(greens.x, greens.y, (c.g - c.b) / (c.g + c.b + 0.02)), (c.r * mean.g) / (max(c.g, 1e-3) * mean.r));
}

// ---------------------------------------------------------------------------------------------------------------
// Règle des matières. Écrite pour que peu de valeurs vivent en même temps (le coût de toute la marche suit le nombre de
// valeurs que le code compilé garde à la fois, voir PLAN.md) : les bruits d'abord, puis les photographies, réduites tout de
// suite à quelques nombres, puis les champs lents ; ensuite une matière après l'autre, chacune avec son poids calculé sur
// place et aussitôt fondue dans la couleur, la rugosité et la pente du détail.
// ---------------------------------------------------------------------------------------------------------------

Surface Material(float3 p, float3 n, float t, float pixelAngle, float forestReach)
{
    Surface s;
    float alt = p.y;
    float2 xz = p.xz;
    float px = t * pixelAngle;                      // côté d'un pixel sur le relief, en mètres

    // Bruits de la règle : touffes de la lande (7 m, et 2,7 m de près) et bouquets de la forêt lointaine ; strates inclinées
    // et ondulées (bandes larges, moyennes et fines).
    float tuft = Keep(Noise2(xz / 7.0));
    float trees = saturate(0.4 + tuft * 1.4);
    {
        float bushes = saturate(1.6 - px / 2.2);
        if (bushes > 0.0)
        {
            tuft = Keep((tuft + 0.5 * Noise2(xz / 2.7 + 9.0)) * bushes);
        }
        else
        {
            tuft = 0.0;
        }
    }
    float3 bands;
    {
        float2 wave = GroundWaveAt(xz, 8.0);
        float layer = alt + dot(xz, float2(0.21, -0.13)) + wave.x * 420.0 + wave.y * 70.0;
        bands = Keep(float4(Noise2(float2(layer / 520.0, 1.3)), Noise2(float2(layer / 190.0, 3.7)), Noise2(float2(layer / 47.0, 9.1)) * saturate(1.6 - px / 12.0), 0.0)).xyz;
    }

    // Photographies (deux niveaux de taille d'après la distance ; vues de dessus : étirées dans les parois, elles y donnent les
    // stries de la pente). Roche et éboulis : une texture pour leur grain (clarté et chaleur de la roche, clarté et part
    // d'herbe des éboulis), une autre pour leurs deux pentes, lues seulement près. Pelouses : sous leur limite seulement.
    float4 grain;
    float4 stoneSlope = 0.0;
    float2 cragSlope = 0.0;
    float3 meadowPhoto = float3(1.0, 1.0, 1.0);
    float3 turfPhoto = float3(1.0, 1.0, 1.0);
    float3 cragPhoto = float3(1.0, 1.0, 1.0);
    {
        float soft = saturate(t / 24000.0) * 1.5;   // photographies plus floues au loin
        float level = max(0.0, log2(max(t, 1.0) / PhotoNear));
        float level0 = floor(level);
        float share = smoothstep(0.1, 0.9, level - level0);
        PhotoPlace k0 = PhotoPlaceAt(xz, level0);
        PhotoPlace k1 = PhotoPlaceAt(xz, level0 + 1.0);
        grain = PhotoValue2(Grains, Grains.SampleLevel(LinearWrap, 0.5.xx, 16.0), xz, StoneTile, k0, k1, share, px, soft, 0.0);
        if (t < DetailFar)
        {
            stoneSlope = PhotoSlopes2(StoneNormals, xz, StoneTile, k0, k1, share, px, 0.0);
        }
        if (alt < TurfTop)
        {
            meadowPhoto = TurfPhoto(MeadowColor, MeadowMean, xz, MeadowTile, k0, k1, share, px, soft, 0.31, float2(0.28, 0.48));
            turfPhoto = TurfPhoto(TurfColor, TurfMean, xz, TurfTile, k0, k1, share, px, soft, 0.57, float2(0.22, 0.48));
            cragPhoto = TurfPhoto(OutcropColor, OutcropMean, xz, OutcropTile, k0, k1, share, px, soft, 0.83, float2(0.24, 0.44));
            if (t < DetailFar)
            {
                cragSlope = PhotoSlopes2(SnowNormals, xz, OutcropTile, k0, k1, share, px, 0.83).zw;
            }
        }
    }
    float fine = min(grain.r * grain.r * 4.0 - 1.0, 3.0);   // grain de la roche : écart à sa clarté moyenne
    float warm = Keep((grain.g - 0.5) * 4.0);
    // La photographie des éboulis mêle des dalles et de la mousse : sa part verte sert de terre fine, le reste de blocs.
    // stone : clarté des éboulis, 1 pour un bloc clair.
    float stone = min(grain.b * grain.b / 0.22, 4.0);
    float mossy = saturate(smoothstep(0.18, 0.50, grain.a));

    // Champs lents de la carte du sol, bosse ou creux du détail, exposition (n.z > 0 : face tournée vers le nord).
    GroundFields g = GroundAt(xz);
    float bump = alt - MapHeight(xz, max(0.0, log2(max(1.0, px / Params3.w))));
    // Raideur : celle du relief lissé surtout (de grandes faces, pas une tache par bosse du détail), un peu celle du point.
    float steepMix = saturate(lerp(g.Steep, 1.0 - n.y, 0.35));
    float lines = Keep(g.Lines * saturate(length(n.xz) * 2.5));
    float moist = saturate(0.5 - g.Crest / 90.0 - bump / 28.0 + n.z * 0.4 + g.Mid * 0.5 + g.Shade * 0.4 + g.Wet * 0.4);
    float gully = saturate(-g.Crest / 50.0);
    float outcrop = saturate(g.Crest / 70.0 + bump / 18.0 + g.Patch * 1.4 - 0.55);
    float tone = Keep(1.0 + g.Big * 0.35 + g.Mid * 0.2);
    // Sécheresse de la pelouse : croupes, adret et altitude ; verte dans les creux, à l'ubac, à l'ombre et sous la neige.
    float dry = saturate(0.45 + (alt - 4700.0) / 1800.0 - n.z * 0.45 + g.Crest / 110.0 + bump / 25.0 - g.Mid * 0.6 + g.Big * 0.35 - g.Shade * 0.3 - g.Wet * 0.3);
    // Neige : ligne vers 5 650 m, plus basse sur les faces nord et dans l'ombre des parois ; elle tient sur les replats, dans
    // les creux et les couloirs, pas dans les parois (à aucune altitude au-delà de 70° environ) ni sur les bosses soufflées
    // (creux et bosses ne comptent que près de la ligne) ; bords déchiquetés par le grain et les stries de la pente.
    float hold;
    {
        float snowLine = SnowLineBase + g.Big * 550.0 - n.z * 300.0 - g.Shade * 220.0;
        hold = Keep(n.y - 0.74 + min((alt - snowLine) / 2200.0, SnowSteepCap) + g.Mid * 0.07 + g.Patch * 0.10 + fine * 0.12 + lines * 0.14
            - (clamp(g.Crest / 600.0, -0.10, 0.10) + bump * 0.004) * saturate(1.0 - (snowLine - alt) / 600.0));
    }
    // Lits de torrent secs : graviers clairs au fond des ravines, là où la pente le permet.
    float bed = saturate(g.Channel * smoothstep(0.30, 0.15, steepMix) * saturate(0.45 - bump / 5.0 + fine * 0.8) * 0.75);

    // Teinte de la roche : trois familles par grandes provinces (granite clair, gneiss, schiste sombre), zones patinées d'ocre.
    float province = Keep(g.Geo * 1.7 + g.Mid * 0.22);
    float3 rockTint = lerp(Gneiss, Granite, smoothstep(0.05, 0.40, province));
    rockTint = lerp(rockTint, Schist, smoothstep(-0.08, -0.40, province));
    rockTint = max(lerp(rockTint, Ochre, smoothstep(0.10, 0.45, g.Big * 0.9 - g.Geo * 0.6 + g.Mid * 0.25) * 0.4), 0.0);

    // Sol de pierres : blocs clairs et fin sombre d'après la photographie, terre brune en bas, moraine gris beige en haut.
    float3 albedo = lerp(Earth, Moraine, saturate((alt - 4800.0) / 500.0 + g.Mid * 1.2 + g.Geo)) * (0.8 + 0.4 * saturate(stone * 2.2));
    albedo = lerp((Moraine * 0.4 + rockTint * 0.6) * clamp(stone * 0.92, 0.5, 1.5), albedo, mossy) * tone;

    // Éboulis : pentes de 27 à 45° sous une paroi ou dans un couloir, en coulées le long de la pente, aux bords découpés par
    // les blocs et le grain des photographies (ni taches rondes, ni barres droites). Fins et clairs sous la paroi, triés
    // en stries ; gros blocs contrastés, mousse entre les blocs, là où la pente s'adoucit. Puis les graviers des lits de torrent.
    float scree = steepMix + (stone - 0.8) * 0.03 + lines * 0.03;
    scree = saturate(smoothstep(0.07, 0.14, scree) * smoothstep(0.36, 0.26, scree)
        * saturate((0.05 + g.Wall + gully * 0.6 + g.Mid * 0.4) * (0.45 + saturate(0.5 + lines * 1.5) * 1.1) + g.Patch * 0.25 + fine * 0.3 + (stone - 0.8) * 0.30 - 0.2));
    float2 slope;
    {
        float blocks = saturate(0.2 - g.Wall * 0.8 + (0.20 - steepMix) * 5.0 + g.Clump * 1.5 + stone * 0.6);
        float light = saturate(stone);
        albedo = lerp(albedo, (ScreeGrey * 0.65 + rockTint * 0.35)
            * ((0.83 + 0.17 * tone) * lerp((0.78 + 0.42 * light) * (1.0 + lines * 0.25), (0.45 + 0.85 * light) * (1.0 - 0.3 * mossy), blocks)), scree);
        albedo = lerp(albedo, Gravel * ((0.72 + 0.5 * light) * (0.4 + 0.6 * tone)), bed);
        slope = stoneSlope.zw * (1.0 + 0.6 * blocks * scree);
    }
    // Eau : coulures sous la neige (carte du sol) et suintements des couloirs sous les parois, en stries le long de la pente.
    float wet = saturate(max(g.Wet * (0.25 + lines * 1.8 + fine * 0.5 + g.Patch * 0.6), gully * g.Wall * (0.2 + lines * 2.0)) * 1.3);
    albedo *= 1.0 - 0.45 * wet;
    float rough = 0.9 - 0.55 * wet;

    // Pelouse alpine : dense en bas, par plaques vers sa limite (5 200 m environ, plus haut à l'adret), absente du raide. Trois
    // photographies, réunies en une seule d'après le lieu : pré vert à cailloux des creux humides et de l'ubac, pelouse sèche
    // des croupes, de l'adret et de l'altitude, pelouse à affleurements là où la pente se redresse vers la roche, sur les
    // croupes et les bosses décapées, et là où la pelouse est maigre.
    float cragRock;
    {
        float veg = saturate((5220.0 + g.Big * 240.0 + g.Geo * 140.0 - n.z * 160.0 - alt) / 450.0)
            * smoothstep(0.40, 0.25, steepMix) * (0.75 + 0.5 * moist) * (1.0 - max(scree, bed) * 0.8);
        float crag = saturate(max(outcrop * 1.6, (steepMix - 0.15) * 9.0) + (0.45 - veg) * 0.8);
        float pick = smoothstep(0.25, 0.50, dry + (turfPhoto.y - 0.5) * 0.1);
        cragRock = saturate(lerp(0.5, 1.0 - cragPhoto.y, crag));
        turfPhoto = lerp(lerp(meadowPhoto, turfPhoto, pick), cragPhoto, crag);
        float turfShare = smoothstep(0.42, 0.58, veg + (g.Patch * 0.55 + (mossy - 0.5) * 0.2 + (0.5 - cragRock) * 0.3) * 4.0 * veg * (1.0 - veg));
        // Les dalles de la photographie des éboulis percent la pelouse là où elle est maigre.
        turfShare *= 1.0 - (1.0 - mossy) * saturate(1.2 - 2.0 * veg);

        // Teinte de l'herbe : verte dans les creux humides et à l'ubac, olive, jaune paille sur les croupes sèches et en
        // altitude, plaques rousses ; un peu plus verte dans le pré, plus jaune dans la pelouse sèche. L'herbe de la
        // photographie prend cette teinte, à sa clarté, tirée comme elle vers le jaune ou le vert, avec le grain fin de la roche.
        float3 turf = lerp(TurfGreen, TurfOlive, smoothstep(0.0, 0.5, dry));
        turf = lerp(turf, TurfStraw, smoothstep(0.30, 0.80, dry));
        turf = lerp(turf, TurfRust, smoothstep(0.10, 0.40, g.Clump * 0.7 - g.Patch * 0.6 + g.Geo * 0.4) * 0.6);
        turf *= (float3(0.92, 1.06, 0.90) + (float3(0.18, -0.04, -0.10) * pick + float3(0.08, -0.06, 0.10) * crag)) * ((tone + 0.35 * g.Patch) * (1.0 + 0.3 * fine) * turfPhoto.x);
        turf.r *= 0.5 + 0.5 * turfPhoto.z;
        // Ses pierres prennent la couleur de la pierre du lieu : cailloux de moraine du pré, terre et gravier de la pelouse
        // sèche, roche des affleurements.
        float3 pebble = lerp(lerp(Moraine, rockTint, 0.62), Earth * 0.3 + Moraine * 0.35 + TurfStraw * 0.35, pick);
        pebble = lerp(pebble, rockTint, crag) * min(turfPhoto.x / (1.8 - 0.6 * pick * (1.0 - crag)), 1.6);
        turf = lerp(pebble, turf, turfPhoto.y);
        // Terre nue : griffures d'érosion le long de la pente et croupes pelées.
        turf = lerp(turf, Earth * (1.0 + 0.4 * fine),
            smoothstep(0.30, 0.55, steepMix * 1.6 + lines * 0.5 + g.Patch * 0.6 + g.Crest / 160.0 - moist * 0.3) * 0.8 * (1.0 - crag));
        albedo = lerp(albedo, turf, turfShare);
        rough = lerp(rough, 0.95, turfShare);
        // La pelouse est plus lisse que les pierres (ses mottes gardent une part du relief du sol), sauf ses affleurements.
        slope = lerp(slope, slope * 0.8 + cragSlope * (crag * 1.2), turfShare * 0.85);
    }

    // Roche en place : ce qui dépasse 43° environ, les côtes entre les couloirs, les croupes et les bosses décapées ; bords
    // tramés par les photographies (jamais un fondu gris entre l'herbe et la roche, jamais un trait net non plus).
    float rockShare = saturate(smoothstep(-0.05, 0.05, steepMix - 0.27 + lines * 0.05 + g.Patch * 0.05 + outcrop * 0.13 + (0.5 - mossy) * 0.05 + fine * 0.04 + (cragRock - 0.5) * 0.10)
        * (1.0 - scree * 0.85));
    {
        // Strates interrompues : bandes ocre ou rouille, bandes sombres, filons clairs dans les roches sombres, grande bande
        // pâle des hautes parois.
        float3 rock = lerp(rockTint, lerp(Ochre, Rust, saturate(0.5 + g.Clump * 2.0)),
            smoothstep(0.08, 0.38, bands.y + 0.45 * bands.z + g.Geo * 0.3 + bands.x * 0.4) * saturate(0.6 + g.Clump * 2.0) * 0.75);
        rock = lerp(rock, Schist, smoothstep(-0.10, -0.38, bands.y + 0.45 * bands.z) * saturate(0.5 - g.Patch * 2.0) * 0.6);
        rock = lerp(rock, Granite * 1.2, smoothstep(0.28, 0.40, bands.z) * saturate(0.6 - province * 2.0) * saturate(0.3 + g.Patch * 3.0) * 0.22);
        rock = lerp(rock, PaleBand, smoothstep(0.05, 0.30, bands.x + g.Mid * 0.2) * saturate((alt - 6000.0) / 700.0) * 0.7);
        // Grain de la photographie, coulures sombres le long de la pente, lichens des roches stables (jaune-vert à l'humide,
        // orangés par plaques), eau.
        rock *= (fine + 1.0) * (1.0 + 0.3 * bands.y) * (1.0 - 0.25 * saturate(lines * 1.6 + 0.1));
        rock += (rock * warm) * float3(0.16, -0.02, -0.19);
        rock *= 1.0 + float3(-0.20, -0.10, -0.52) * (smoothstep(-0.05, 0.25, g.Patch + fine * 0.5 + (moist - 0.5) * 0.5) * saturate((5500.0 - alt) / 600.0) * 0.55);
        rock *= 1.0 + float3(0.25, -0.18, -0.58) * (smoothstep(0.05, 0.35, g.Clump - g.Patch * 0.5 + fine * 0.4) * saturate((5300.0 - alt) / 500.0) * 0.45);
        rock *= (1.0 - 0.2 * saturate((5200.0 - alt) / 450.0)) * (1.0 - 0.45 * wet);
        albedo = lerp(albedo, rock, rockShare);
        rough = lerp(rough, 0.78 - 0.46 * wet, rockShare);
        slope = lerp(slope, stoneSlope.xy * 1.3, rockShare);
    }

    // Lande : nappes sombres sous 5 100 m environ, par zones, hors de la roche ; près de la forêt, celle de la carte du
    // processeur. Genévriers nains vert sombre à l'adret, rhododendrons roux à l'ubac et dans les creux. La nappe est pleine
    // en son milieu et se défait en touffes à son bord : contour des mousses de la photographie des éboulis et de deux bruits
    // (7 m et 2,7 m) ; au loin, il ne reste que la nappe.
    float4 cover = 0.0;
    if (ForestOn())
    {
        cover = ForestCoverAt(xz, max(0.0, log2(max(1.0, px / Params3.w))));
    }
    {
        float heath = saturate((5120.0 + g.Big * 220.0 + n.z * 100.0 - alt) / 250.0) * smoothstep(0.38, 0.24, steepMix) * (1.0 - scree * 0.8)
            * smoothstep(0.0, 0.22, (g.Clump * 1.3 + (moist - 0.5) * 0.4 + g.Mid * 0.3 - 0.16) * 1.2
                + g.Patch * 0.5 + tuft * 0.35 + (mossy - 0.45) * 0.25 + fine * 0.15 + lines * 0.1);
        heath = max(heath, saturate(cover.a) * saturate(0.3 + (trees - 0.4) * 0.9 + fine * 0.6)) * (1.0 - rockShare);
        albedo = lerp(albedo, lerp(HeathDark, HeathRust, smoothstep(0.0, 0.35, n.z * 0.6 + (moist - 0.5) * 0.5 + g.Clump * 0.5))
            * ((1.0 + 0.8 * fine) * (1.0 + 0.5 * tuft)), heath * 0.85);
        rough = lerp(rough, 0.95, heath);
    }

    // Neige : vieille, grise et salie au bord des névés et dans les névés bas ; glace bleutée, lisse, en cannelures le long de
    // la pente, là où les hautes faces se redressent.
    s.Snow = saturate(smoothstep(0.0, 0.07, hold));

    // Forêt : celle du processeur (carte de couverture) ; sans elle, l'ancienne règle (conifères sous 3 950 m, en bouquets).
    // Au-delà de la portée des rayons, elle est vue comme une canopée (bouleaux brun rose mêlés aux sapins) ; en deçà, c'est
    // le sol d'aiguilles et de mousse sous les arbres.
    float3 forest = lerp(float3(0.018, 0.028, 0.017), float3(0.04, 0.055, 0.03), trees);
    if (ForestOn())
    {
        s.Forest = saturate(cover.r) * (1.0 - s.Snow);
        s.Canopy = t > forestReach ? s.Forest : 0.0;
        float3 crowns = lerp(lerp(float3(0.020, 0.032, 0.022), float3(0.046, 0.060, 0.038), trees), float3(0.10, 0.076, 0.066), saturate(cover.b));
        forest = s.Canopy > 0.0 ? crowns : lerp(float3(0.052, 0.043, 0.031), float3(0.034, 0.040, 0.027), trees);
    }
    else
    {
        float treeLine = 3950.0 + GroundWaveAt(xz, 5.0).x * 220.0;
        float clumps = saturate(0.55 + Fbm2(xz / 90.0, 3) * 1.8);
        s.Forest = saturate((treeLine - alt) / 160.0) * smoothstep(0.62, 0.78, n.y) * clumps * (1.0 - s.Snow);
        s.Canopy = t > forestReach ? s.Forest : 0.0;
    }
    albedo = lerp(albedo, forest, s.Forest);
    rough = lerp(rough, 0.9, s.Forest);

    float ice = saturate(smoothstep(0.11, 0.24, steepMix) * saturate((alt - 5600.0) / 500.0) * saturate(0.15 + lines * 1.8 + g.Patch * 0.9));
    {
        float old = saturate(1.0 - hold / 0.20) * saturate((6000.0 - alt) / 600.0);
        // Fraîche : teintes de croûte de vent.
        float3 snow = lerp(SnowMean, 1.0.xxx, 0.35) * float3(0.93, 0.95, 0.98) * ((0.9 + 0.1 * g.Patch) * (1.0 + 0.04 * lines));
        snow *= 1.0 + (OldSnow - 1.0) * (old * saturate(0.6 + fine + g.Patch));
        snow = lerp(snow, Ice, ice * 0.5);
        albedo = lerp(albedo, snow, s.Snow);
        rough = lerp(rough, lerp(0.42 + 0.13 * old, 0.30, ice * 0.7), s.Snow);
    }

    // Normales des photographies, seulement près (au loin, le relief seul).
    float3 nd = n;
    if (t < DetailFar)
    {
        float2 ts = (SnowNormals.SampleLevel(AnisoWrap, xz / SnowTile, log2(max(1.0, px * 1024.0 / SnowTile)) + 1.0).xy * 2.0 - 1.0) * float2(0.7, -0.7);
        slope = lerp(slope, ts * (1.0 - 0.6 * ice), s.Snow);
        nd = normalize(lerp(n, normalize(float3(slope.x + n.x, n.y, slope.y + n.z)), (1.0 - t / DetailFar) * (1.0 - s.Forest * 0.7)));
    }
    s.Normal = nd;
    s.Albedo = albedo;
    s.Roughness = rough;
    return s;
}
