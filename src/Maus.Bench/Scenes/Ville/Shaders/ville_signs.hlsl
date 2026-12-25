// Benchmark MAUS, ville : enseignes et néons (module VilleSigns). Caissons rétroéclairés et panneaux de néon ; textes inventés, lus dans
// une carte de distance au tracé des signes (VilleSignFont), sans police reprise. Une enseigne est une ligne de SignTable (VilleSignGpu en
// C#, même ordre). Matière d'un sommet : partie + 8 × source + 512 × enseigne (VilleSigns.Material).
// Échelle de lumière (PLAN.md) : caisson de 1 à 2,4 de luminance pour un fond blanc chaud, un fond coloré reste sous 1,2 pour garder sa
// couleur ; tube de 6 à 14, jamais sous 1,4. Le clignotement est celui de VilleSignFlicker : le panneau, sa lumière et son reflet ensemble.
#include "ville_kit.hlsli"
#include "ville_enseignes_texte.hlsli"

#define SIGN_FACE 0
#define SIGN_FRAME 1
#define SIGN_TUBE 2
#define SIGN_DARK 3
#define SIGN_IRON 4

#define SIGN_SOURCE_SUB 16
#define SIGN_SOURCE_BORDER 40

#define SIGN_LIGHTBOX 0
#define SIGN_NEON 1

struct SignInfo
{
    uint4 Text;         // 16 signes de 8 bits, le premier dans les bits de poids faible
    uint4 Sub;
    float4 Face;        // x largeur, y hauteur (m), z genre, w tirage (le même que le clignotement)
    float4 Main;        // xy centre de la première case sur la face (m), z côté d'une case, w pas
    float4 SubLine;
    float4 Style;       // x nombre de signes, y de la petite ligne, z texte vertical, w inclinaison
    float4 Ink;         // rvb, a puissance d'un tube
    float4 Ground;      // rvb filtre ou peinture du fond, a luminance d'un caisson (0 : éteint)
    float4 Accent;      // rvb, a puissance
    float4 Wear;        // x jaunissement, y saleté, z âge, w lettres éteintes (masque)
    float4 Stroke;      // x demi-épaisseur des lettres ou rayon du tube (m), y encre passée au soleil, z lettre qui grésille, w tube mort (-1 : aucun)
    float4 Paint;       // rvb peinture du cadre, a épaisseur
    float4 Band;        // xy bande (m), z retrait du cadre (0 : aucun), w allumée
};

#ifdef MAUS_RAYS
// Vue par un rayon : la table est dans le tampon des rayons (VilleRayScene), qui tient le registre t0.
SignInfo ReadSign(uint sign)
{
    uint at = RayData[1].x + sign * 13u;
    SignInfo s;
    s.Text = RayData[at];
    s.Sub = RayData[at + 1u];
    s.Face = asfloat(RayData[at + 2u]);
    s.Main = asfloat(RayData[at + 3u]);
    s.SubLine = asfloat(RayData[at + 4u]);
    s.Style = asfloat(RayData[at + 5u]);
    s.Ink = asfloat(RayData[at + 6u]);
    s.Ground = asfloat(RayData[at + 7u]);
    s.Accent = asfloat(RayData[at + 8u]);
    s.Wear = asfloat(RayData[at + 9u]);
    s.Stroke = asfloat(RayData[at + 10u]);
    s.Paint = asfloat(RayData[at + 11u]);
    s.Band = asfloat(RayData[at + 12u]);
    return s;
}
#else
StructuredBuffer<SignInfo> SignTable : register(t0);

SignInfo ReadSign(uint sign)
{
    return SignTable[sign];
}
#endif

Texture2D<float4> GlyphMap : register(t1);

struct SignPart
{
    uint Sign;
    uint Part;
    uint Source;
};

SignPart DecodePart(float material)
{
    uint m = (uint)(material + 0.5);
    SignPart s;
    s.Sign = m / 512u;
    s.Part = m & 7u;
    s.Source = (m / 8u) & 63u;
    return s;
}

// Lumière d'un signe de néon : éteint (masque), qui grésille, ou un peu plus faible qu'un autre selon l'usure de son tube.
float LetterLight(SignInfo s, float index, float time)
{
    if (index < 0.0 || index > 15.5)
    {
        return 1.0;
    }

    uint i = (uint)index;
    if ((((uint)s.Wear.w) >> i) & 1u)
    {
        return 0.0;
    }

    uint seed = (uint)s.Face.w;
    float tired = 1.0 - 0.25 * s.Wear.z * (HashU(seed * 31u + i * 7u) & 255u) / 255.0;
    if (abs(index - s.Stroke.z) < 0.5)
    {
        // Un tube qui grésille décroche par saccades, plusieurs fois par seconde, sans jamais suivre un rythme régulier.
        uint h = HashU(seed * 131u + i * 17u + (uint)floor(time * 23.0) * 2654435761u);
        float r = (h & 255u) / 255.0;
        return tired * (r < 0.3 ? 0.06 + r : (r < 0.45 ? 0.62 : 1.0));
    }

    return tired;
}

// Lumière d'un tube d'après la distance à son axe (0 = axe, 1 = bord du verre) : le gaz garde sa couleur, à peine blanchi au cœur.
// Plus saturée que MatNeonRadiance : la teinte ne se perd que dans la courbe de l'image, pour les tubes fins seulement.
float3 SignNeonRadiance(float3 color, float power, float distance01)
{
    float inside = saturate(1.0 - distance01 * distance01);
    float3 gas = pow(max(color, 1e-3), 1.3);
    return power * (gas * (0.55 + 0.45 * inside) + 0.05 * inside * inside * inside);
}

// Un tube éteint au milieu de tubes allumés n'est jamais noir : son verre garde un reste de la lueur des voisins et le gaz y rougeoie à
// peine. Assez pour qu'on lise la lettre morte, pas assez pour la croire allumée.
static const float SignGhost = 0.035;

// Un tube peint sur la face, d'après sa distance d (m) : lumière sur la tôle tout autour (d'après around, qui ne s'arrête pas à la case du
// texte), et le tube lui-même quand il n'est plus en relief (paintCore), élargi au pixel avec la même énergie au loin pour ne pas scintiller.
void PaintTube(float d, float around, float radius, float3 color, float power, float on, float lit, float meter, float paintCore, inout float3 light, inout float dead)
{
    float3 gas = pow(max(color, 1e-3), 1.3);
    float reach = max(0.014, meter);
    light += gas * power * on * (0.07 * exp(-max(around - radius, 0.0) / reach) * (0.014 / reach) + 0.008 * exp(-around / 0.06));

    float width = max(radius, meter * 0.7);
    float x = d / width;
    float edge = saturate((width - d) / max(meter, 1e-4) + 0.5);
    light += SignNeonRadiance(color, power * radius / width, saturate(x)) * edge * paintCore * (on + SignGhost * lit * (1.0 - on));
    dead = max(dead, edge * (1.0 - on) * paintCore);
}

// Distance au cadre rectangulaire placé à « inset » du bord.
float FrameDistance(float2 uv, float2 size, float inset)
{
    float2 c = abs(uv - size * 0.5) - (size * 0.5 - inset);
    return abs(max(c.x, c.y) > 0.0 ? length(max(c, 0.0)) : max(c.x, c.y));
}

// Face d'un caisson : plastique translucide éclairé par ses tubes fluorescents, film coloré, lettres, usure et pluie.
VilleMaterial LightboxFace(KitPixel p, SignInfo s, float2 dx, float2 dy, float flicker)
{
    float2 size = s.Face.xy;
    float2 uv = p.UV;
    float2 e = saturate(uv / size);
    float seed = s.Face.w;
    float meter = max(length(dx), length(dy));
    float aa = max(meter * 0.7, 2e-4);

    // Usure : le plastique jaunit au soleil, la crasse se dépose en bas et coule du haut, des insectes morts s'entassent au fond.
    float grime = saturate(0.5 + 0.9 * Fbm(float3(uv * 2.6, seed * 0.0131), 3));

    // Film : fond, bande, lettres, petite ligne, filet du cadre. Sur un vieux caisson, l'encre a passé au soleil, inégalement.
    bool band = uv.y > s.Band.x && uv.y < s.Band.y;
    float3 filter = band ? s.Accent.rgb : s.Ground.rgb;
    float fade = saturate(s.Stroke.y * (0.55 + 0.6 * grime));
    float3 inkColor = lerp(s.Ink.rgb, 0.25 + 0.75 * s.Ground.rgb, fade);
    TextHit main = TextDistance(GlyphMap, uv, s.Main, s.Text, s.Style.x, s.Style.z > 0.5, s.Style.w, dx, dy);
    float ink = 1.0 - smoothstep(s.Stroke.x - aa, s.Stroke.x + aa, main.Distance);
    TextHit sub = TextDistance(GlyphMap, uv, s.SubLine, s.Sub, s.Style.y, false, 0.0, dx, dy);
    float subStroke = s.Stroke.x * 1.2 * s.SubLine.z / max(s.Main.z, 1e-3);
    float subInk = 1.0 - smoothstep(subStroke - aa, subStroke + aa, sub.Distance);
    float border = s.Band.z > 0.0 ? 1.0 - smoothstep(0.01 - aa, 0.01 + aa, FrameDistance(uv, size, s.Band.z)) : 0.0;
    filter = lerp(filter, inkColor, ink);
    filter = lerp(filter, band ? s.Ground.rgb : s.Accent.rgb, subInk);
    filter = lerp(filter, s.Accent.rgb, border);

    filter *= lerp(1.0.xxx, float3(1.0, 0.85, 0.56), saturate(s.Wear.x * (0.6 + 0.6 * grime)));
    float streak = ValueNoise(float3(uv.x * 16.0, uv.y * 0.7, seed * 0.37));
    float dirt = saturate(s.Wear.y * (0.18 + 0.4 * grime + 0.55 * smoothstep(0.35, 0.0, e.y) * streak + 0.35 * smoothstep(0.88, 1.0, e.y) * streak));
    float bugs = 0.0;
    if (s.Wear.y > 0.35)
    {
        float2 cell = Cellular(float3(uv * 30.0, seed * 0.173));
        bugs = smoothstep(0.16, 0.07, cell.x) * smoothstep(0.1, 0.01, e.y) * saturate(s.Wear.y * 1.4 - 0.3);
    }

    // Tubes fluorescents derrière le plastique, dans la longueur. Un diffuseur bon marché laisse voir des bandes, plus ou moins
    // selon le caisson ; chaque tube a son âge (plus faible, un peu plus chaud), ses bouts noircissent, un côté du caisson est plus
    // clair que l'autre, et parfois un tube est mort. Aucun caisson n'est un aplat uni.
    float h1 = Hash11(seed * 0.71 + 3.0);
    float h2 = Hash11(seed * 1.37 + 5.0);
    bool wide = size.x >= size.y;
    float across = wide ? e.y : e.x;
    float tubes = max(1.0, round((wide ? size.y : size.x) / lerp(0.26, 0.45, h1)));
    float t = across * tubes;
    float tubeIndex = min(floor(t), tubes - 1.0);
    float tubeAge = Hash11(seed * 0.37 + tubeIndex * 13.1);
    float stripe = pow(0.5 + 0.5 * cos(TAU * (frac(t) - 0.5)), 1.6);
    float diffusion = lerp(0.22, 0.45, h2);
    float backlight = (1.0 - diffusion + diffusion * stripe) * lerp(0.8, 1.04, tubeAge);
    float3 tubeTint = lerp(float3(1.0, 0.94, 0.86), 1.0.xxx, tubeAge);
    if (s.Stroke.w >= 0.0)
    {
        float dead = fmod(s.Stroke.w, tubes) + 0.5;
        backlight *= lerp(1.0, 0.22, exp(-(t - dead) * (t - dead) * 4.0));
    }

    float alongE = wide ? e.x : e.y;
    float ends = min(alongE, 1.0 - alongE) * (wide ? size.x : size.y);
    backlight *= lerp(lerp(0.75, 0.4, s.Wear.z), 1.0, smoothstep(0.0, 0.35, ends));
    backlight *= 1.0 - 0.22 * h1 * (h2 > 0.5 ? alongE : 1.0 - alongE);
    float edge = min(min(uv.x, size.x - uv.x), min(uv.y, size.y - uv.y));
    backlight *= lerp(0.55, 1.0, smoothstep(0.0, 0.16, edge));

    // Grain du plastique diffuseur, à peine visible de près.
    backlight *= 1.0 + 0.04 * (ValueNoise(float3(uv * 90.0, seed)) - 0.5) * saturate(1.0 - meter * 60.0);

    // Plastique fendu sur un vieux caisson sur deux : une fêlure sombre qui court sur une partie de la face.
    float crack = 0.0;
    if (s.Wear.z > 0.6 && h2 < 0.5)
    {
        float2 c = Cellular(float3(uv * 1.6, seed * 0.11));
        float gap = sqrt(c.y) - sqrt(c.x);
        float region = smoothstep(0.55, 0.7, ValueNoise(float3(uv * 0.9, seed * 0.23)));
        crack = (1.0 - smoothstep(0.0, 0.025 + meter * 2.5, gap)) * region * saturate(1.0 - meter * 40.0);
    }

    float transmit = (1.0 - 0.7 * dirt) * (1.0 - 0.9 * bugs);
    MatFrame f = MatMakeFrame(p.World, p.Normal);
    float3 drops = MatDropLayer(uv + seed * 0.013, Time, 0.032, 3.0);

    VilleMaterial m;
    transmit *= 1.0 - 0.75 * crack;
    m.Albedo = filter * lerp(0.55, 0.22, dirt) * (1.0 - 0.8 * bugs) * (1.0 - 0.6 * crack);
    m.Roughness = lerp(0.1, 0.5, dirt) * (1.0 - 0.6 * drops.z);
    m.Normal = normalize(f.N + (f.Along * drops.x + f.Up * drops.y) * Weather.x);
    m.Wet = Weather.y * lerp(0.3, 0.6, drops.z);
    m.Metallic = 0.0;
    // Au droit d'un tube, le plastique laisse passer un peu de tout le spectre : la couleur pâlit vers le blanc du tube, comme le cœur
    // d'un caisson vif sur une photo. Entre deux tubes et sous la crasse, elle reste pleine.
    float3 lit = lerp(filter, 1.0.xxx, 0.16 * stripe * stripe * (1.0 - dirt) * saturate(backlight));
    m.Emissive = lit * tubeTint * backlight * transmit * s.Ground.a * flicker * (1.0 + 0.2 * drops.z * Weather.x);
    return m;
}

// Panneau d'un néon : tôle peinte sombre, rouillée selon l'âge, éclairée par ses tubes ; au loin, les tubes y sont peints.
VilleMaterial NeonFace(KitPixel p, SignInfo s, float2 dx, float2 dy, float flicker, float paintCore)
{
    // Tôle peinte, mate : sur les vieux panneaux, des coulures de rouille et de crasse descendent des fixations et du haut.
    float2 uv = p.UV;
    float seed = s.Face.w;
    float grime = saturate(0.5 + 0.8 * Fbm(float3(uv * 3.1, seed * 0.0173), 3));
    float runs = ValueNoise(float3(uv.x * 9.0, uv.y * 0.6, seed * 0.29)) * smoothstep(0.0, 0.6, uv.y / max(s.Face.y, 0.1));
    float rust = saturate((runs * 1.6 - 0.75) * 2.0) * s.Wear.z;
    float3 paint = s.Ground.rgb * lerp(1.0, 0.7, grime * s.Wear.y);
    VilleMaterial m = KitFlat(p, lerp(paint, float3(0.14, 0.06, 0.025), rust), lerp(0.5, 0.75, max(grime * s.Wear.y, rust)), 0.0, 0.15);
    // Peinture mate : l'eau l'assombrit sans en faire un miroir, une lampe voisine n'y pose jamais un éclat sur les lettres.
    m.Roughness = max(m.Roughness, 0.7);
    float meter = max(length(dx), length(dy));
    float on = flicker * s.Band.w;
    float3 light = 0.0;
    float dead = 0.0;

    TextHit main = TextDistance(GlyphMap, uv, s.Main, s.Text, s.Style.x, s.Style.z > 0.5, s.Style.w, dx, dy);
    PaintTube(main.Distance, main.Around, s.Stroke.x, s.Ink.rgb, s.Ink.a, on * LetterLight(s, main.Index, Time), s.Band.w, meter, paintCore, light, dead);
    TextHit sub = TextDistance(GlyphMap, uv, s.SubLine, s.Sub, s.Style.y, false, 0.0, dx, dy);
    PaintTube(sub.Distance, sub.Around, min(s.Stroke.x, 0.0045), s.Accent.rgb, s.Accent.a, on, s.Band.w, meter, paintCore, light, dead);
    if (s.Band.z > 0.0)
    {
        float frame = FrameDistance(uv, s.Face.xy, s.Band.z);
        PaintTube(frame, frame, min(s.Stroke.x, 0.005), s.Accent.rgb, s.Accent.a, on, s.Band.w, meter, paintCore, light, dead);
    }

    m.Albedo = lerp(m.Albedo, 0.22.xxx, dead * 0.6);
    m.Emissive = light;
    return m;
}

// Tube de néon en relief : le gaz brille dans tout le verre, le cœur tourne au blanc ; un tube éteint reste un verre blanchâtre.
VilleMaterial TubeMaterial(KitPixel p, SignInfo s, uint source, float flicker)
{
    bool text = source < SIGN_SOURCE_SUB;
    float3 color = text ? s.Ink.rgb : s.Accent.rgb;
    float power = text ? s.Ink.a : s.Accent.a;
    float on = flicker * s.Band.w * (text ? LetterLight(s, source, Time) : 1.0);
    float3 v = normalize(CameraPos - p.World);
    float c = dot(p.Normal, v);
    VilleMaterial m = MatNeon(p.Normal, 0.0.xxx, sqrt(saturate(1.0 - c * c)), color, power, on);
    float ghost = SignGhost * s.Band.w * (1.0 - on);
    m.Emissive = SignNeonRadiance(color, power, sqrt(saturate(1.0 - c * c))) * (on + ghost);
    m.Albedo = lerp(0.3.xxx, m.Albedo, saturate(on * 4.0));
    return m;
}

VilleMaterial SignMaterial(KitPixel p, float2 dx, float2 dy, bool mirror)
{
    SignPart part = DecodePart(p.Material);
    SignInfo s = ReadSign(part.Sign);
    float flicker = VilleSignFlicker((uint)s.Face.w, Time);
    float age = s.Wear.z;
    float paintCore = mirror ? 1.0 : smoothstep(28.0, Module0.y, distance(CameraPos, p.World));
    VilleMaterial m;
    switch (part.Part)
    {
        case SIGN_FACE:
            if (s.Face.z < 0.5)
            {
                m = LightboxFace(p, s, dx, dy, flicker);
            }
            else
            {
                m = NeonFace(p, s, dx, dy, flicker, paintCore);
            }
            break;
        case SIGN_TUBE:
            m = TubeMaterial(p, s, part.Source, flicker);
            break;
        case SIGN_DARK:
            m = KitFlat(p, 0.022.xxx, 0.32, 0.0, 0.0);
            break;
        case SIGN_IRON:
            m = MatRustedMetal(p.World, p.Normal, s.Face.w + 7.0, 0.2 + 0.7 * age, float4(s.Paint.rgb * 0.6, 1.0));
            MatRainOnTop(m, p.World, 0.2);
            break;
        default:
            m = MatRustedMetal(p.World, p.Normal, s.Face.w, age * 0.9 - 0.35, float4(s.Face.z < 0.5 ? s.Paint.rgb : s.Ground.rgb, 1.0));
            MatRainOnTop(m, p.World, 0.1);
            break;
    }

    return m;
}

GBufferOut OpaquePS(KitPixel input)
{
    float2 dx = ddx(input.UV);
    float2 dy = ddy(input.UV);
    VilleMaterial m = SignMaterial(input, dx, dy, false);
    return PackMaterial(m, input.World);
}

float4 MirrorPS(KitPixel input) : SV_Target
{
    float2 dx = ddx(input.UV);
    float2 dy = ddy(input.UV);
    VilleMaterial m = SignMaterial(input, dx, dy, true);
    return float4(KitMirrorColor(m, input.World), 1.0);
}

// ---------------------------------------------------------------------------------------------------------------
// Lueur d'une enseigne dans l'air mouillé (additif, à la fin de la passe 7) : ce que l'air renvoie vers l'œil le long du rayon, jusqu'à la
// surface vue. L'enseigne est une barre lumineuse, le long de son grand côté ; l'air est le même partout autour d'elle. La part de chaque
// point de la barre se calcule sans marche : atan((fin - a) / h) + atan(a / h), sur h, où h est sa distance au rayon et a la place du plus
// proche le long de lui. La surface arrête la lueur sans la couper : elle baisse en douceur quand un relief s'avance.
// ---------------------------------------------------------------------------------------------------------------

struct HaloInfo
{
    float4 CenterReach;     // xyz centre, w portée autour de la barre (m)
    float4 ColorSeed;       // rvb force, a tirage du clignotement
    float4 AxisSoft;        // xyz demi-barre, w épaisseur de la source (m) : la lueur n'a pas de pic
};

StructuredBuffer<HaloInfo> HaloTable : register(t0);

// Trois points de Gauss sur la barre (place, poids), dans une variable où chaque part envoie au rayon à peu près la même lumière. Écart
// avec la somme exacte, calculé sur 4 000 rayons : 0,06 % en moyenne.
static const float3 HaloAt = float3(0.1127017, 0.5, 0.8872983);
static const float3 HaloWeight = float3(0.2777778, 0.4444444, 0.2777778);

struct HaloPixel
{
    float4 Position : SV_Position;
    nointerpolation float3 Color : COLOR0;
    nointerpolation uint Sign : TEXCOORD0;
};

// Part de sa lueur que garde une enseigne. À plat en haut d'un immeuble et vue de loin, donc par la tranche, toute sa lueur se serrerait en une
// tache plus claire que l'enseigne, posée au bord du toit comme une lune : il n'en reste presque rien, sur le mur comme devant le ciel, pour
// qu'aucun bord ne la coupe. Basse à l'horizon, au bout de la rue où les lueurs se mêlent, ou debout, une enseigne garde toute la sienne.
float HaloShare(HaloInfo h, float3 toCenter)
{
    float away = length(toCenter);
    float edgeOn = abs(dot(toCenter, h.AxisSoft.xyz)) / (away * length(h.AxisSoft.xyz));
    return lerp(1.0, 0.05, smoothstep(0.7, 0.9, edgeOn) * smoothstep(60.0, 90.0, away) * smoothstep(0.1, 0.2, toCenter.y / away));
}

HaloPixel HaloVS(uint id : SV_VertexID, uint instance : SV_InstanceID)
{
    static const float2 Corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
    HaloInfo h = HaloTable[instance];
    float whole = h.CenterReach.w + length(h.AxisSoft.xyz);
    float3 toCenter = h.CenterReach.xyz - CameraPos;
    float away = length(toCenter);
    float2 c = Corners[id];

    // Le carré qui couvre la boule de la lueur ; toute l'image quand la caméra est dedans.
    HaloPixel o;
    o.Position = float4(c, 0.5, 1.0);
    if (away > whole * 1.05)
    {
        float3 f = toCenter / away;
        float3 right = normalize(cross(float3(0.0, 1.0, 0.0), f));
        float3 up = cross(f, right);
        float size = whole / sqrt(1.0 - whole * whole / (away * away));
        o.Position = mul(float4(h.CenterReach.xyz + (right * c.x + up * c.y) * size, 1.0), ViewProj);
    }

    // De tout près, elle s'efface : ce serait un voile sur toute l'image. La pluie l'épaissit.
    float near = smoothstep(whole * 0.55, whole * 1.7, away);
    o.Color = h.ColorSeed.rgb * VilleSignFlicker((uint)h.ColorSeed.w, Time) * near * lerp(0.5, 1.0, Weather.x) * HaloShare(h, toCenter);
    o.Sign = instance;
    return o;
}

float HaloAsinh(float x)
{
    return sign(x) * log(abs(x) + sqrt(x * x + 1.0));
}

// Lueur d'une barre de force 1 le long du rayon, de l'œil (origin) à la surface vue (end, en mètres).
float HaloGlow(HaloInfo h, float3 origin, float3 direction, float end)
{
    float halfLength = length(h.AxisSoft.xyz);
    float3 axis = h.AxisSoft.xyz / halfLength;
    float3 toCenter = h.CenterReach.xyz - origin;
    float along = dot(toCenter, direction);
    float3 aside = toCenter - direction * along;

    // Carré de la distance entre le rayon et le point x de la barre : bend * (x - middle)^2 + gap2.
    float slope = dot(axis, direction);
    float bend = max(1.0 - slope * slope, 1e-3);
    float lean = dot(aside, axis);
    float middle = -lean / bend;
    float gap2 = max(dot(aside, aside) - lean * lean / bend, 0.0);
    float past = clamp(middle, -halfLength, halfLength) - middle;
    float window = saturate(1.0 - (gap2 + bend * past * past) / (h.CenterReach.w * h.CenterReach.w));
    if (window <= 0.0)
    {
        return 0.0;
    }

    float soft = sqrt(gap2 + h.AxisSoft.w * h.AxisSoft.w);
    float root = sqrt(bend);
    float first = HaloAsinh(root * (-halfLength - middle) / soft);
    float last = HaloAsinh(root * (halfLength - middle) / soft);
    float3 e = exp(lerp(first, last, HaloAt));
    float3 near = soft * 0.5 * (e + 1.0 / e);
    float3 at = along + (middle + soft * 0.5 / root * (e - 1.0 / e)) * slope;

    // L'angle sous lequel chaque point voit le trajet, de l'œil à la surface.
    float air = dot(atan2(end * near, near * near - (end - at) * at), HaloWeight);
    return air * (last - first) / (root * 2.0 * halfLength * PI) * window * window;
}

float4 HaloPS(HaloPixel input) : SV_Target
{
    float2 uv = input.Position.xy * InvResolution;
    float depth = SceneDepth.Load(int3(input.Position.xy, 0));
    float end = depth >= 1.0 ? 1e4 : distance(WorldFromDepth(uv, depth), CameraPos);
    float glow = HaloGlow(HaloTable[input.Sign], CameraPos, ViewRayDirection(uv), end);
    if (glow <= 0.0)
    {
        discard;
    }

    return float4(input.Color * glow, 1.0);
}
