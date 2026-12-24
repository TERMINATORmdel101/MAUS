// Benchmark MAUS, ville : la ruelle où finit le trajet (module VilleAlley). Ses murs, son métal et ses fenêtres prennent la bibliothèque
// commune (KitMaterial) ; ici, ce qui n'est qu'à elle : son sol de ciment défoncé, ses enseignes, ses verres allumés, et les traces que chaque
// pièce accrochée a laissées sur son mur.
// Hors du mode léger, ses lumières sont dans le tampon du module Lumières (t9, fin du tampon) : la passe 5 de ce module les éclaire avec
// leurs ombres, et MirrorShade dans l'image du sol. En mode léger, LightAt, MirrorPS et ResolvePS les éclairent ici, sans ombre portée.
#include "ville_rooms.hlsli"
#include "ville_contact.hlsli"

struct AlleyLight
{
    float4 PositionRadius;
    float4 ColorIntensity;
    float4 Info;            // x = 1 si elle n'éclaire que la ruelle, y = tirage du scintillement (négatif : lumière stable), z = 1 pour une lampe murale
};

// OpaquePS, GroundPS, MirrorPS : la banque des matières prend t2 à t7. AlleyData (VilleAlley.Build) : les lampes de mur, la table des traces,
// les traces, puis les traits des néons.
StructuredBuffer<float4> AlleyData : register(t0);
StructuredBuffer<AlleyLight> AlleyMirrorLights : register(t1);

// ResolvePS, en mode léger.
Texture2D<float4> GAlbedo : register(t0);
Texture2D<float4> GNormal : register(t1);
StructuredBuffer<AlleyLight> AlleyLights : register(t2);

// Module0 : x = nombre de lumières, y = mur sud, z = mur nord, w = mur du fond. Module1 et Module2 : coins de la boîte où elles portent
// (xyz). Module3 : centre de la boîte qui porte l'ombre de la benne (xyz) ; ses demi-tailles en Module1.w, Module2.w et Module3.w.

static const int AlleyLampCount = 4;            // VilleAlley.WallLamps
static const int AlleyTraceCells = 16;          // VilleAlley.TraceCells
static const float AlleyTraceCell = 1.6;        // VilleAlley.TraceCell (m)

#define TRACE_RUST 0
#define TRACE_DAMP 1
#define TRACE_SOOT 2

// Couleurs des néons : mêmes numéros que Palette dans VilleAlleySigns.cs.
float3 NeonColor(int index)
{
    float3 colors[6] =
    {
        float3(1.0, 0.1, 0.32), float3(0.08, 0.72, 1.0), float3(1.0, 0.5, 0.1), float3(0.35, 1.0, 0.5), float3(0.65, 0.25, 1.0), float3(1.0, 0.16, 0.08),
    };
    return colors[clamp(index, 0, 5)];
}

// Tension du secteur, et de temps en temps un tube qui hésite. Ne dépend que du temps.
float Flicker(float seed)
{
    if (seed < 0.0)
    {
        return 1.0;
    }

    float hum = 0.965 + 0.035 * sin(Time * (41.0 + seed * 17.0));
    float tick = floor(Time * 9.0 + seed * 91.0);
    float stutter = Hash31(float3(tick, seed * 113.0, 3.0));
    return hum * (stutter > 0.985 ? 0.3 : (stutter > 0.97 ? 0.75 : 1.0));
}

// ---------------------------------------------------------------------------------------------------------------
// Ce qui éclaire.
// ---------------------------------------------------------------------------------------------------------------

// Tubes de néon sur fond de caisson : une ligne brillante, une lueur sur le fond, le tout d'après la distance au trait le plus proche.
// Trim.xy = demi-tailles de la face, Extra = premier trait + 1 et nombre, Color.a = couleur et tirage.
float3 SignRadiance(KitPixel p)
{
    float2 local = (p.UV * 2.0 - 1.0) * p.Trim.xy;
    float reach = max(max(fwidth(local.x), fwidth(local.y)), 1e-4);
    float nearest = 1e6;
    int first = (int)(p.Extra.x + 0.5) - 1;
    int count = (int)(p.Extra.y + 0.5);
    [loop]
    for (int i = first; i < first + count; i++)
    {
        float4 s = AlleyData[i];
        float2 a = s.xy;
        float2 ab = s.zw - a;
        float t = saturate(dot(local - a, ab) / max(dot(ab, ab), 1e-6));
        float2 d = local - (a + ab * t);
        nearest = min(nearest, dot(d, d));
    }

    nearest = sqrt(nearest);
    float color = p.Color.a;
    float3 tube = NeonColor((int)floor(color)) * Flicker(frac(color));

    // Tube de 2 cm de rayon. De loin il tient dans moins d'un pixel : on garde sa lumière totale, pas sa largeur.
    const float Radius = 0.016;
    float width = max(Radius, reach * 0.7);
    float core = 1.0 - smoothstep(width * 0.65, width + reach * 0.5, nearest);
    float energy = Radius / width;
    float white = saturate(1.0 - nearest / (Radius * 0.55));
    float3 lit = lerp(tube * 15.0, tube * 9.0 + 12.0, white) * core * energy;
    float glow = exp(-nearest * 14.0) * 0.55 + exp(-nearest * 3.2) * 0.05;
    return lit + tube * glow;
}

// Un verre éclairé de l'intérieur. Extra.y : 0 armé (impostes des portes), 1 dépoli, 2 embué (la cuisine), où l'eau a coulé et dessiné des
// traînées claires. Derrière un verre dépoli, ce qui est posé sur l'appui n'est plus qu'une ombre.
float3 PaneRadiance(KitPixel p)
{
    MatFrame f = MatMakeFrame(p.World, p.Normal);
    float4 grad = MatGrad(f.P);
    float pixel = sqrt(max(length(grad.xy) * length(grad.zw), 1e-12));
    float salt = MatSalt(p.Seed);
    float cloud = MatConcreteGrad(f.P / 0.83 + salt, grad, 1.0 / 0.83).a;
    float runs = MatSlide(f.P, grad, float2(0.13, 1.1), salt * 0.7).a;
    float light = lerp(0.6, 1.3, cloud);
    if (p.Extra.y > 0.5)
    {
        // Bouteilles et bidons rangés derrière, hauts de 9 à 26 cm, flous.
        float column = floor(f.P.x / 0.083);
        float3 h = Hash33(float3(column, salt, 5.0));
        float across = abs(frac(f.P.x / 0.083) - 0.5) * 0.083;
        float tall = lerp(0.09, 0.26, h.x);
        float neck = smoothstep(tall * 0.62, tall * 0.74, p.UV.y);
        float half0 = lerp(lerp(0.024, 0.037, h.y), 0.011, neck);
        float shape = smoothstep(0.012, -0.004, across - half0) * smoothstep(0.016, -0.006, p.UV.y - tall) * step(0.28, h.z);
        light *= lerp(1.0, lerp(0.22, 0.6, h.y), shape);
    }

    if (p.Extra.y > 1.5)
    {
        light *= lerp(0.8, 1.45, smoothstep(0.56, 0.68, runs));
    }
    else if (p.Extra.y < 0.5)
    {
        // Fils du verre armé, tous les 2 cm : trop fins pour être vus un à un de loin, ils gardent leur part d'ombre.
        float2 toWire = abs(frac(f.P / 0.0205) - 0.5) * 0.0205;
        float blur = max(pixel, 0.0004);
        float2 wire = saturate((0.0009 - (0.01025 - toWire)) / blur + 0.5) * min(1.0, 0.0018 / blur);
        light *= 1.0 - 0.75 * saturate(wire.x + wire.y);
    }

    return p.Color.rgb * light * lerp(1.0, 0.7, smoothstep(0.5, 0.75, runs) * step(p.Extra.y, 1.5));
}

// ---------------------------------------------------------------------------------------------------------------
// Les traces des pièces sur les murs.
// ---------------------------------------------------------------------------------------------------------------

// Rouille sous une patte, eau verte sous un bac, suie autour d'une bouche. Chacune a sa cause, dans VilleAlleyBuilder ; la table range les
// traces par case de 1,6 m, un pixel n'en lit que quelques-unes.
void AlleyStains(inout VilleMaterial m, KitPixel p)
{
    float3 n = p.Normal;
    bool back = p.World.x > Module0.w - 0.3;
    if (back ? n.x > -0.5 : abs(n.z) < 0.5)
    {
        return;
    }

    int wall = back ? 2 : (n.z > 0.0 ? 0 : 1);
    float at = back ? p.World.z : p.World.x;
    float y = p.World.y;
    float4 grad = MatGrad(float2(at, y));
    float pixel = max(sqrt(length(grad.xy) * length(grad.zw)), 1e-4);
    int cell = clamp((int)((at - (back ? 119.0 : 7.0)) / AlleyTraceCell), 0, AlleyTraceCells - 1);
    float2 range = AlleyData[AlleyLampCount + wall * AlleyTraceCells + cell].xy;
    float3 stain = 0.0;
    int count = (int)range.y;
    [loop]
    for (int i = 0; i < count; i++)
    {
        float4 a = AlleyData[(int)range.x + i * 2];
        float4 b = AlleyData[(int)range.x + i * 2 + 1];
        float below = a.y - y;
        float across = at - a.x;
        if (below < 0.0 || below > b.y * 1.15 || abs(across) > b.x * 2.0 + 0.1)
        {
            continue;
        }

        int kind = (int)(a.z / 4.0 + 0.01);
        if (kind == TRACE_SOOT)
        {
            float2 d = float2(across / b.x, (below - b.y * 0.55) / (b.y * 0.55));
            stain.z = max(stain.z, b.z * saturate(1.15 - dot(d, d)));
        }
        else
        {
            // Une coulure principale, et deux filets qui s'en écartent.
            float run = MatDrip(across, below, 0.0, b.x, b.y, a.w, pixel);
            run += MatDrip(across, below, b.x * (0.9 + a.w), b.x * 0.35, b.y * (0.45 + 0.4 * a.w), a.w + 0.31, pixel) * 0.8;
            run += MatDrip(across, below, -b.x * (1.5 - a.w * 0.6), b.x * 0.28, b.y * (0.75 - 0.4 * a.w), a.w + 0.67, pixel) * 0.7;
            if (kind == TRACE_RUST)
            {
                stain.x = max(stain.x, saturate(run) * b.z);
            }
            else
            {
                stain.y = max(stain.y, saturate(run * 1.3) * b.z);
            }
        }
    }

    [branch]
    if (dot(stain, 1.0) <= 0.0)
    {
        return;
    }

    // Le grain du mur retient la trace par endroits : jamais un dégradé lisse.
    float4 g = MatConcreteGrad(float2(at, y) / float2(0.47, 0.9) + 0.31, grad, float2(1.0 / 0.47, 1.0 / 0.9));
    float torn = saturate(0.35 + 1.3 * g.a) * lerp(0.75, 1.15, g.b);
    stain = saturate(stain * torn * float3(1.15, 1.2, 1.25));
    float shade = Luminance(m.Albedo);
    m.Albedo = lerp(m.Albedo, m.Albedo * float3(0.95, 0.5, 0.26) + float3(0.03, 0.009, 0.002), stain.x * 0.85);
    m.Albedo = lerp(m.Albedo, float3(0.55, 0.66, 0.34) * shade * 0.62, stain.y * 0.8);
    m.Albedo *= lerp(1.0, 0.24, stain.z * 0.85);
    m.Roughness = lerp(m.Roughness, 0.2, stain.y * 0.7 * Weather.y);
    m.Wet = max(m.Wet, max(stain.y * 0.62, stain.x * 0.35) * Weather.y);
}

// ---------------------------------------------------------------------------------------------------------------
// Les pièces.
// ---------------------------------------------------------------------------------------------------------------

// La lampe de mur qui éclaire le plus ce point : c'est elle qui donne leur ombre aux joints et aux bosses.
void AlleyChooseLamp(float3 world, float3 n)
{
    float best = 0.0;
    WallLamp = 0.0;
    [unroll]
    for (int i = 0; i < AlleyLampCount; i++)
    {
        float3 toLamp = AlleyData[i].xyz - world;
        float d2 = dot(toLamp, toLamp);
        float score = saturate(dot(toLamp, n) * rsqrt(max(d2, 1e-4)) + 0.02) / (d2 + 0.3);
        if (score > best)
        {
            best = score;
            WallLamp = float4(AlleyData[i].xyz, saturate(1.4 - sqrt(d2) / 6.0));
        }
    }
}

VilleMaterial AlleyMaterial(KitPixel p)
{
    p.Normal = normalize(p.Normal);
    AlleyChooseLamp(p.World, p.Normal);
    int material = (int)(p.Material + 0.5);
    bool lit = material == MAT_EMISSIVE;
    bool sign = lit && p.Extra.x > 0.5;
    if (sign)
    {
        p.Color.rgb = SignRadiance(p);
    }
    else if (lit && p.Extra.x < -1.5)
    {
        p.Color = float4(PaneRadiance(p), 0.0);
        p.Material = MAT_GLASS;
    }
    else if (lit)
    {
        // Verre bombé d'une lampe : l'ampoule est au milieu.
        float facing = saturate(dot(p.Normal, normalize(CameraPos - p.World)));
        p.Color.rgb *= lerp(0.55, 1.7, facing * facing);
    }
    else if (material == MAT_GLASS)
    {
        p.Color.rgb = RoomRadiance(p, p.UV, p.Color.xy, p.Color.z, p.Extra.x, p.Extra.y);
    }

    VilleMaterial m = KitMaterial(p);
    if (material <= MAT_TILE)
    {
        AlleyStains(m, p);
    }
    else if (sign)
    {
        // Le fond du caisson : une tôle sombre, empoussiérée.
        m.Albedo = lerp(float3(0.022, 0.022, 0.026), float3(0.05, 0.045, 0.043), MatConcreteMap.SampleLevel(AnisoWrap, p.World.zy / 0.9, 2.0).a);
    }

    return m;
}

GBufferOut OpaquePS(KitPixel p)
{
    VilleMaterial m = AlleyMaterial(p);
    return PackMaterial(m, p.World);
}

// ---------------------------------------------------------------------------------------------------------------
// Le sol : deux rangs de dalles de ciment coulées sur place il y a longtemps, un caniveau au milieu, et tout ce qui les a défoncées.
// ---------------------------------------------------------------------------------------------------------------

static const float AlleyMiddle = 121.275;
static const float AlleyHalf = 2.175;
static const float AlleySlabLength = 2.4;
static const float AlleyGutter = 0.13;          // demi-largeur du caniveau (m)
static const float AlleyDeepest = 0.06;         // le plus creux du relief (m)

// Trous : place (x, z), rayon, profondeur (m).
static const float4 AlleyHoles[9] =
{
    float4(11.35, 122.35, 0.36, 0.04), float4(14.2, 120.42, 0.44, 0.046), float4(17.35, 122.0, 0.4, 0.042), float4(19.6, 120.35, 0.5, 0.05), float4(21.7, 122.35, 0.62, 0.056),
    float4(23.7, 120.6, 0.4, 0.045), float4(25.7, 122.2, 0.48, 0.05), float4(27.3, 121.0, 0.36, 0.04), float4(28.9, 122.1, 0.52, 0.052),
};

// Une dalle : sa photo, son morceau, sa pente.
struct AlleySlab
{
    int Scan;
    float Scale;        // la photo est agrandie d'autant
    float Relief;       // profondeur de son relief (m)
    float2 Place;       // place dans la photo (m)
    float2 Turn;
    float2 Lean;        // pente de la dalle
    float Lift;         // enfoncement de son milieu (m)
    float2 From;        // place depuis son milieu (m)
    float Edge;         // distance au joint le plus proche (m)
    float3 R;
};

AlleySlab AlleySlabAt(float2 p)
{
    AlleySlab s;
    float side = p.y < AlleyMiddle ? 0.0 : 1.0;

    // Les joints n'ont pas été tirés au cordeau, et les deux rangs ne tombent pas en face l'un de l'autre.
    float place = (p.x + side * 1.1 + 0.03 * sin(p.y * 2.3 + p.x * 0.4)) / AlleySlabLength;
    float id = floor(place);
    s.R = Hash33(float3(id, side, 41.0));
    float3 r2 = Hash33(float3(id, side, 43.0));
    float inside = (place - id - 0.5) * AlleySlabLength;
    s.From = float2(inside, p.y - AlleyMiddle - (side - 0.5) * (AlleyHalf + AlleyGutter));
    s.Edge = min(AlleySlabLength * 0.5 - abs(inside), abs(p.y - AlleyMiddle) - AlleyGutter);

    // Trois photos : une dalle râpée, une autre salie, une troisième fendue en morceaux, agrandie pour des morceaux de la taille du pied.
    bool cracked = s.R.x > 0.62;
    bool dirty = s.R.x > 0.36 && !cracked;
    s.Scan = cracked ? SCAN_CONCRETECRACKED : (dirty ? SCAN_CONCRETEDIRTY : SCAN_SLABWORN);
    s.Scale = cracked ? 2.3 : (dirty ? 1.15 : 0.8);
    s.Relief = cracked ? 0.021 : (dirty ? 0.009 : 0.013);
    float quarter = floor(s.R.y * 4.0);
    s.Turn = quarter < 0.5 ? float2(1.0, 0.0) : (quarter < 1.5 ? float2(0.0, 1.0) : (quarter < 2.5 ? float2(-1.0, 0.0) : float2(0.0, -1.0)));
    s.Place = ScanTurn(s.From, s.Turn) / s.Scale + r2.xy * 13.0;
    s.Lean = (r2.zx - 0.5) * float2(0.009, 0.007);
    s.Lift = 0.0015 + 0.007 * s.R.z * s.R.z;
    return s;
}

// Ce qui ne change pas le long d'une marche dans le relief.
struct AlleySpot
{
    float4 Hole;        // le trou le plus proche
    float Pixel;        // taille d'un pixel au sol (m)
    float Level;        // profondeur de la surface de l'eau (m)
};

// Combien ce point est entré dans son trou (m, négatif dehors). Le bord a cassé par plaques.
float AlleyHoleRim(float2 p, AlleySpot s)
{
    float2 d = p - s.Hole.xy;
    float r = length(d * float2(0.86, 1.12));
    float broken = MatConcreteMap.SampleLevel(AnisoWrap, p / 1.9 + s.Hole.xy, MatLodFor(s.Pixel, 1.9 / 1024.0)).a;
    float chipped = MatConcreteMap.SampleLevel(AnisoWrap, p / 0.46, MatLodFor(s.Pixel, 0.46 / 1024.0)).b;
    return s.Hole.z * (0.55 + 0.9 * broken) + (chipped - 0.5) * 0.07 - r;
}

float AlleyDepth(float2 p, AlleySpot s)
{
    AlleySlab d = AlleySlabAt(p);
    float height = ScanHeight(d.Scan, d.Place, s.Pixel / d.Scale);
    float depth = d.Lift + dot(d.From, d.Lean) + 0.006 + (1.0 - height) * d.Relief;
    depth += 0.012 * (1.0 - smoothstep(0.003, 0.016 + s.Pixel, d.Edge));

    // Le caniveau, en V, d'un ciment plus fin.
    float across = abs(p.y - AlleyMiddle);
    float gutter = smoothstep(AlleyGutter + 0.006, AlleyGutter - 0.03, across);
    depth = lerp(depth, 0.03 + 0.012 * (1.0 - across / AlleyGutter), gutter);

    [branch]
    if (length(p - s.Hole.xy) < s.Hole.z * 1.8)
    {
        float rim = AlleyHoleRim(p, s);
        float rubble = ScanHeight(SCAN_RUBBLE, p * 1.5, s.Pixel * 1.5);
        float bottom = s.Hole.w * lerp(0.6, 1.0, saturate(rim / (s.Hole.z * 0.5))) - rubble * 0.016;
        depth = lerp(depth, max(depth, bottom), smoothstep(0.0, 0.022 + s.Pixel, rim));
    }

    return clamp(depth, 0.0, AlleyDeepest);
}

// Profondeur de la surface de l'eau sous le plan du sol : l'eau suit la pente vers le caniveau, reste où les dalles se sont affaissées et dans
// les trous ; rien sur la rampe de l'entrée.
float AlleyLevel(float2 p)
{
    float large = MatConcreteMap.SampleLevel(AnisoWrap, p / float2(11.0, 7.3) + 0.21, 2.0).a;
    float medium = MatConcreteMap.SampleLevel(AnisoWrap, p / 2.6 + 0.55, 2.0).a;
    float across = saturate(abs(p.y - AlleyMiddle) / AlleyHalf);
    float level = 0.0165 - (large - 0.5) * 0.05 - (medium - 0.5) * 0.018 + across * across * 0.006;
    level = max(level, 0.0035);
    return lerp(level, 0.034, smoothstep(10.2, 9.3, p.x)) + (1.0 - Weather.y) * 0.02;
}

VilleMaterial AlleyGround(float3 world, float3 n, out float flood)
{
    float2 p = world.xz;
    float4 grad = MatGrad(p);
    float lx = length(grad.xy);
    float ly = length(grad.zw);
    AlleySpot s;
    s.Pixel = sqrt(max(lx * ly, 1e-12));
    s.Level = AlleyLevel(p);
    s.Hole = AlleyHoles[0];
    float nearest = 1e6;
    [unroll]
    for (int i = 0; i < 9; i++)
    {
        float gap = length(p - AlleyHoles[i].xy) - AlleyHoles[i].z;
        if (gap < nearest)
        {
            nearest = gap;
            s.Hole = AlleyHoles[i];
        }
    }

    float depth = AlleyDepth(p, s);
    float detail = 0.0;
    float shadow = 1.0;
    float2 slope = 0.0;
    AlleyChooseLamp(world, n);
#ifndef MAUS_LIGHT
    detail = saturate(1.6 - s.Pixel / 0.011);
    [branch]
    if (detail > 0.0)
    {
        // Le regard descend jusqu'à ce qu'il touche le ciment, ou l'eau qui le couvre.
        float3 v = normalize(world - CameraPos);
        float2 drift = v.xz / max(-v.y, 0.09);
        float spanned = AlleyDeepest * length(drift) / max(max(lx, ly), 1e-6);
        float march = saturate((spanned - 0.5) / 0.8);
        float surface = min(depth, s.Level);
        float steps = clamp(ceil(spanned * 1.6), 8.0, 30.0);
        float stepDepth = AlleyDeepest / steps;
        float2 q = p;
        float d = 0.0;
        float before = surface;
        float2 previous = p;
        [loop]
        for (float k = 0.0; k < steps && surface > d; k += 1.0)
        {
            previous = q;
            before = surface - d;
            q += drift * stepDepth;
            d += stepDepth;
            surface = min(AlleyDepth(q, s), s.Level);
        }

        float over = saturate(before / max(before + d - surface, 1e-6));
        p = lerp(p, lerp(previous, q, over), march);
        depth = AlleyDepth(p, s);

        float e = max(s.Pixel, 0.002);
        slope = float2(AlleyDepth(p + float2(e, 0.0), s) - AlleyDepth(p - float2(e, 0.0), s), AlleyDepth(p + float2(0.0, e), s) - AlleyDepth(p - float2(0.0, e), s)) / (2.0 * e);

        // Ombre du relief : les lampes de mur sont basses, un bord de trou en jette une longue.
        float4 lamp = WallMainLight(world);
        [branch]
        if (lamp.w > 0.0 && lamp.y > 0.05 && depth > 0.004 && depth < s.Level + 0.004)
        {
            float2 toward = lamp.xz / lamp.y;
            toward *= min(1.0, 5.0 / max(length(toward), 1e-4));
            float blocked = 0.0;
            [loop]
            for (float j = 1.0; j <= 8.0; j += 1.0)
            {
                float rise = depth * j / 8.0;
                blocked = max(blocked, saturate((depth - rise - AlleyDepth(p + toward * rise, s)) / 0.006) * (1.0 - 0.07 * j));
            }

            shadow = 1.0 - blocked * lamp.w * detail;
        }
    }
#endif
    world.xz = p;

    AlleySlab slab = AlleySlabAt(p);
    ScanTexel t = ScanReadTurned(slab.Scan, slab.Place, grad / slab.Scale, slab.Turn);
    MatFrame f = MatMakeFrame(world, n);
    float across = abs(p.y - AlleyMiddle);
    float toWall = AlleyHalf - across;
    float large = MatConcreteGrad(p / 5.3 + 0.13, grad, 1.0 / 5.3).a;
    float medium = MatConcreteGrad(p / 1.35 + 0.47, grad, 1.0 / 1.35).a;
    float fine = MatConcreteGrad(p / 0.38 + 0.71, grad, 1.0 / 0.38).a;

    // Le ciment : la photo donne ses taches et ses éclats, la dalle sa teinte. Chacune a été coulée un autre jour.
    float3 photo = t.Color / ScanMean(slab.Scan);
    photo = lerp(Luminance(photo).xxx, photo, 0.45);
    float3 cement = lerp(float3(0.155, 0.152, 0.146), float3(0.24, 0.226, 0.2), slab.R.z) * lerp(0.72, 1.12, large);
    VilleMaterial m;
    m.Albedo = cement * lerp(1.0, clamp(photo, 0.25, 2.4), 0.85);
    m.Roughness = lerp(0.72, 0.95, t.Rough);
    float rough = t.Rough;
    float2 tilt = t.Tilt;

    // Le passage a râpé le milieu de chaque rang ; ailleurs, la crasse s'est mise.
    float trodden = smoothstep(0.75, 0.2, abs(across - 0.95) + (medium - 0.5) * 0.5);
    m.Albedo *= lerp(0.66, 1.06, trodden);

    // Caniveau de ciment lissé, noirci par ce qui y coule.
    float gutter = smoothstep(AlleyGutter + 0.004, AlleyGutter - 0.012, across + (fine - 0.5) * 0.02);
    m.Albedo = lerp(m.Albedo, float3(0.062, 0.06, 0.054) * lerp(0.6, 1.3, medium), gutter);

    // Une tranchée rebouchée au bitume, il y a dix ans : elle a pris l'eau elle aussi.
    float ragged = (medium - 0.5) * 0.09 + (fine - 0.5) * 0.05;
    float trench = min(min(p.x - 12.3, 20.7 - p.x), 0.3 - abs(p.y - 122.62 - 0.05 * sin(p.x * 0.8))) + ragged;
    float tarred = smoothstep(-0.004, 0.012 + s.Pixel, trench);
    [branch]
    if (tarred > 0.0)
    {
        ScanTexel a = ScanReadHex(SCAN_ASPHALTCRACKED, p, grad, 5.0, 1.0);
        float seam = smoothstep(0.045, 0.012, trench);
        float3 tar = lerp(a.Color * float3(0.62, 0.62, 0.64), float3(0.016, 0.016, 0.017), seam * 0.8);
        m.Albedo = lerp(m.Albedo, tar, tarred);
        m.Roughness = lerp(m.Roughness, lerp(a.Rough, 0.35, seam), tarred);
        rough = lerp(rough, a.Rough * 0.9, tarred);
        tilt = lerp(tilt, a.Tilt, tarred);
    }

    // Joints et fentes : terre noire, puis mousse là où personne ne marche.
    float joint = 1.0 - smoothstep(0.004, 0.013 + s.Pixel, slab.Edge + (fine - 0.5) * 0.008);
    joint *= (1.0 - tarred) * (1.0 - gutter) * min(1.0, 0.02 / max(s.Pixel, 1e-4));
    float4 cracks = MatCrackGrad(p / 8.5 + 0.23, grad, 1.0 / 8.5);
    float crack = (1.0 - cracks.g) * MatCrackRange * (8.5 / MatCrackTile);
    float split = smoothstep(0.005 + s.Pixel, 0.001, crack) * step(0.001, cracks.g) * min(1.0, 0.006 / max(s.Pixel, 1e-4)) * (1.0 - tarred);
    float open = max(joint, split * smoothstep(0.35, 0.55, large + slab.R.y * 0.3));
    m.Albedo = lerp(m.Albedo, float3(0.021, 0.018, 0.014), open * 0.9);

    // Le fond des trous : gravats, sable, et leur bord de ciment frais.
    float rim = -1.0;
    [branch]
    if (length(p - s.Hole.xy) < s.Hole.z * 1.8)
    {
        rim = AlleyHoleRim(p, s);
        float inHole = smoothstep(0.0, 0.02 + s.Pixel, rim);
        ScanTexel r = ScanRead(SCAN_RUBBLE, p * 1.5, grad * 1.5);
        m.Albedo = lerp(m.Albedo, m.Albedo * 1.45 + 0.02, smoothstep(-0.05, 0.0, rim) * (1.0 - inHole) * 0.6);
        m.Albedo = lerp(m.Albedo, r.Color * float3(0.5, 0.47, 0.43), inHole);
        m.Roughness = lerp(m.Roughness, 0.9, inHole);
        rough = lerp(rough, r.Rough, inHole);
        tilt = lerp(tilt, r.Tilt, inHole);
        open *= 1.0 - inHole;
    }

    // Au pied des murs et dans les coins : terre, feuilles et papiers détrempés, que l'eau pousse là ; puis la mousse.
    float corner = max(smoothstep(0.62, 0.02, toWall + (medium - 0.45) * 0.75), smoothstep(1.3, 0.1, Module0.w - p.x + (large - 0.5) * 1.2) * 0.8);
    corner = max(corner, smoothstep(0.24, 0.1, abs(across - AlleyGutter) + (medium - 0.3) * 0.35) * 0.5);
    [branch]
    if (corner > 0.02)
    {
        ScanTexel l = ScanReadHex(SCAN_ASPHALTWORN, p, grad, 9.0, 1.0);
        float litter = smoothstep(0.0, 0.18, corner * 1.25 + (l.Height - 1.0) * 0.8);
        m.Albedo = lerp(m.Albedo, l.Color * float3(0.8, 0.74, 0.64), litter);
        m.Roughness = lerp(m.Roughness, l.Rough, litter);
        rough = lerp(rough, l.Rough, litter);
        tilt = lerp(tilt, l.Tilt, litter);
    }

    float moss = saturate(max(open * 0.9, smoothstep(0.4, 0.03, toWall)) * smoothstep(0.42, 0.62, fine * 0.5 + large * 0.55) * (1.0 - trodden * 0.7));
    m.Albedo = lerp(m.Albedo, lerp(float3(0.016, 0.022, 0.008), float3(0.05, 0.062, 0.018), fine), moss * 0.8);

    // Huile et graisse : sous la benne, devant les portes de service, sous la gaine de la cuisine.
    float2 oily = min(length((p - float2(27.4, 119.85)) / float2(1.5, 0.75)), length((p - float2(19.7, 119.5)) / float2(0.55, 0.45))).xx;
    oily.y = min(length((p - float2(16.9, 122.95)) / float2(0.75, 0.6)), length((p - float2(25.0, 122.95)) / float2(0.8, 0.55)));
    float oil = smoothstep(1.15, 0.5, min(oily.x, oily.y) + (medium - 0.5) * 0.9);
    m.Albedo *= lerp(1.0, 0.42, oil);

    // Le relief de près, la photo plus loin.
    float3 textured = MatTiltNormal(f, tilt, 0.85);
    float3 relief = normalize(n + float3(slope.x, 0.0, slope.y));
    m.Normal = normalize(lerp(textured, normalize(relief + (textured - n) * 0.35), detail));
    m.Normal = normalize(m.Normal + float3(slab.Lean.x, 0.0, slab.Lean.y) * (1.0 - detail));
    m.Wet = 0.0;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    float cavity = saturate((depth - 0.008) / 0.03);
    m.Albedo *= lerp(1.0, shadow * (1.0 - 0.4 * cavity), detail);

    // Le film d'eau : lisse là où c'est usé et gras, rêche sur le ciment à vif. C'est lui qui tire les traînées des enseignes.
    float water = depth - s.Level;
    float shore = smoothstep(-0.0045, 0.0, water);
    float film = lerp(0.15, 0.34, saturate(rough * 0.55 + medium * 0.6 - 0.15));
    film = lerp(film, 0.14, max(oil, gutter * 0.6) * 0.8);
    film = lerp(film, 0.12, shore * 0.8);
    MatDampen(m, Weather.y * lerp(0.86, 1.0, shore), lerp(0.9, 0.35, oil), film);
    m.Wet = Weather.y * saturate(lerp(0.48, 0.68, saturate(1.0 - rough)) + (large - 0.5) * 0.25 + 0.3 * shore * shore + 0.15 * oil);

    // Grilles de fonte du caniveau.
    float2 grate = float2(p.x - (p.x < 18.0 ? 13.25 : 22.85), p.y - AlleyMiddle);
    float2 inside = float2(0.24, AlleyGutter + 0.012) - abs(grate);
    float cover = saturate(inside.x / max(s.Pixel, 1e-3) + 0.5) * saturate(inside.y / max(s.Pixel, 1e-3) + 0.5);
    float bars = saturate(1.6 - s.Pixel / 0.012);
    float slot = abs(frac(grate.x / 0.034) - 0.5) * 0.034;
    float frame = saturate(0.5 - (min(inside.x, inside.y) - 0.02) / max(s.Pixel, 1e-3));
    float hole = lerp(0.5, saturate((slot - 0.0075) / max(s.Pixel, 5e-4) + 0.5), bars) * (1.0 - frame);
    MatCastIron(m, cover, lerp(0.35, 0.8, frame), hole, 0.0, slab.R.x);

    // L'eau qui dort, et celle du caniveau, qui court vers sa grille.
    float running = gutter * (1.0 - cover);
    flood = max(smoothstep(0.0, 0.0022, water), running * smoothstep(0.25, 0.6, Weather.y)) * Weather.y * (1.0 - cover);
    float3 surface3 = float3(0.0, 1.0, 0.0);
    float surfaceRoughness = 0.06;
    [branch]
    if (flood > 0.0)
    {
        float3 rings = RainRingSlope(p, Time, s.Pixel);
        float2 ripple = rings.xy * Weather.x;
        if (running > 0.0)
        {
            float toGrate = p.x < 18.0 ? 13.25 - p.x : 22.85 - p.x;
            ripple += MatFlowSlope(p.yx, Time, 0.32, toGrate > 0.0 ? 1.0 : -1.0).yx * running * 0.3 * saturate(1.5 - s.Pixel / 0.014);
        }

        surface3 = normalize(float3(-ripple.x, 1.0, -ripple.y));
        float hidden = rings.z;
        float agitation = hidden + saturate(length(ripple) * 2.0) * 0.3;
        surfaceRoughness = 0.035 + Weather.x * (0.01 + 0.045 * saturate(agitation) + 0.05 * hidden) + saturate((length(CameraPos - world) - 8.0) / 60.0) * 0.04;
    }

    // Une eau sale : elle cache le fond dès deux centimètres.
    m.Albedo = lerp(m.Albedo, m.Albedo * 0.3 + float3(0.012, 0.0105, 0.008), flood * saturate(water / 0.025));
    MatFlood(m, flood, surface3);
    m.Roughness = lerp(m.Roughness, surfaceRoughness, flood);
    return m;
}

GBufferOut GroundPS(KitPixel p)
{
    float flood;
    VilleMaterial m = AlleyGround(p.World, normalize(p.Normal), flood);
    return MatPackGround(m, p.World, flood);
}

// ---------------------------------------------------------------------------------------------------------------
// Les lumières de la ruelle, en mode léger.
// ---------------------------------------------------------------------------------------------------------------

// Une lumière vue d'un point : atténuation douce à son rayon, et rien hors de la ruelle pour celles qui y sont enfermées.
float3 LightAt(AlleyLight light, float3 world, out float3 toLight)
{
    toLight = light.PositionRadius.xyz - world;
    float d2 = dot(toLight, toLight);
    float radius = light.PositionRadius.w;
    if (d2 >= radius * radius)
    {
        return 0.0;
    }

    if (light.Info.x > 0.5 && (world.x < 7.9 || world.z < Module0.y - 0.3 || world.z > Module0.z + 0.3))
    {
        return 0.0;
    }

    float falloff = saturate(1.0 - d2 / (radius * radius));
    toLight /= sqrt(d2);
    return light.ColorIntensity.rgb * light.ColorIntensity.a * Flicker(light.Info.y) * falloff * falloff / (d2 + 1.0);
}

// Image dans le sol : une lumière simple suffit, l'eau la brouille. Hors du mode léger, celle du tampon des lumières (rue et ruelle).
float4 MirrorPS(KitPixel p) : SV_Target
{
    WallLite = 1.0;
    VilleMaterial m = AlleyMaterial(p);
#ifndef MAUS_LIGHT
    return float4(KitMirrorColor(m, p.World), 1.0);
#else
    float3 color = m.Emissive + m.Albedo * float3(0.02, 0.022, 0.03);
    uint count = (uint)Module0.x;
    [loop]
    for (uint i = 0; i < count; i++)
    {
        float3 l;
        float3 light = LightAt(AlleyMirrorLights[i], p.World, l);
        color += m.Albedo * light * saturate(dot(m.Normal, l)) / PI;
    }

    return float4(color, 1.0);
#endif
}

float4 ResolvePS(FullscreenOut input) : SV_Target
{
    int3 pixel = int3(input.Position.xy, 0);
    float depth = SceneDepth.Load(pixel);
    if (depth >= 1.0)
    {
        return 0.0;
    }

    // Hors de la portée des lumières de la ruelle (Module1 et Module2), rien à ajouter : le G-buffer n'est pas lu.
    float3 world = WorldFromDepth(input.UV, depth);
    if (any(world < Module1.xyz) || any(world > Module2.xyz))
    {
        return 0.0;
    }

    Surface s = UnpackSurface(GAlbedo.Load(pixel), GNormal.Load(pixel));
    float3 v = normalize(CameraPos - world);
    float3 color = 0.0;
    float3 binCentre = Module3.xyz;
    float3 binHalf = float3(Module1.w, Module2.w, Module3.w);
    float3 start = world + s.Normal * 0.01;
    uint count = (uint)Module0.x;
    [loop]
    for (uint i = 0; i < count; i++)
    {
        float3 l;
        float3 light = LightAt(AlleyLights[i], world, l);
        if (dot(light, light) > 0.0)
        {
            // La benne porte son ombre : sans elle, elle flottait au-dessus d'un sol éclairé comme le reste.
            float reach = length(AlleyLights[i].PositionRadius.xyz - world);
            light *= BoxShadow(start, l, reach, binCentre, binHalf);
            color += ShadeDirect(s.Albedo, s.Metallic, s.Roughness, s.Normal, v, l, light);
        }
    }

    // Contacts : pied de la benne, des caisses, des murs. Ils assombrissent aussi la lumière directe, en partie, comme dans la rue.
    float occlusion = ContactOcclusion(input.Position.xy, world, s.Normal, length(CameraPos - world), 0.45);
    return float4(color * lerp(1.0, occlusion, 0.6), 1.0);
}
