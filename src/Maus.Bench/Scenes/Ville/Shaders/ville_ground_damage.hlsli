// Benchmark MAUS, ville : le sol abîmé. Lit la carte des dégâts (VilleMaterialBake.Damage, forme de VilleGroundShape), marche dans son
// relief jusqu'au sol ou à l'eau d'un trou, et porte ce que la chaussée et le trottoir partagent : photo sans répétition, sable, eau.
//
// La marche ne part que d'un pixel dont le point d'entrée est déjà creusé : rien ne dépasse du plan de la rue, un sol intact ne coûte
// donc qu'une lecture. Ni marche ni ombre en mode léger et dans un rayon (MAUS_RAYS) : la carte y est lue à plat, les trous gardent leur
// couleur, leur paroi et leur eau.
#ifndef MAUS_VILLE_GROUND_DAMAGE_HLSLI
#define MAUS_VILLE_GROUND_DAMAGE_HLSLI

Texture2D<float4> GroundDamageMap : register(t3);   // R profondeur en racine, G niveau de l'eau, B fissure en distance, A saleté

// Mêmes valeurs que VilleGroundShape (VilleSolTests) : coin de la carte et sa taille (x, z), portée de chaque canal.
static const float4 GroundMapPlace = float4(-8.0, -2.0, 16.0, 152.0);
static const float GroundDepthRange = 0.1;
static const float GroundLevelRange = 0.05;
static const float GroundEdgeRange = 0.36;
#ifdef MAUS_LIGHT
static const float GroundTexel = 0.034;     // la carte du mode léger est quatre fois plus grossière
#else
static const float GroundTexel = 0.0085;
#endif

// Un trou finit de se remplir pendant le trajet, au même rythme que l'eau du processeur (VilleCpuStreetWater.FillAt).
static const float GroundFillDrop = 0.003;
static const float GroundFillTime = 96.0;

// Hors de la carte, son bord, qui est neutre : le filtre qui répète ne doit rien ramener de l'autre bout de la rue.
float2 GroundUv(float2 p)
{
    return clamp((p - GroundMapPlace.xy) / GroundMapPlace.zw, float2(0.0004, 0.0016), float2(0.9996, 0.9984));
}

float GroundDepthOf(float r)
{
    return r * r * GroundDepthRange;
}

// Niveau de l'eau sous le plan de la rue (m) ; 1 là où le sol ne retient rien.
float GroundLevelOf(float g, float drop)
{
    return g > 0.02 ? (1.0 - g) * GroundLevelRange + drop : 1.0;
}

float GroundEdgeOf(float b)
{
    return (1.0 - b) * (1.0 - b) * GroundEdgeRange;
}

// Le point de la carte vu par ce pixel.
struct GroundHit
{
    float2 P;           // place vue, décalée par le relief (m)
    float Depth;        // profondeur du sol, sous l'eau s'il y en a (m)
    float Water;        // eau au-dessus du sol (m) ; négative : hauteur du sol au-dessus de l'eau voisine ; -1 : pas d'eau autour
    float Edge;         // distance à la fissure la plus proche (m)
    float Dirt;         // sable (0 à 1), ou filet qui lave la chaussée et mousse des joints (0 à -1)
    float2 Slope;       // pente de la profondeur (x, z), sur une case au moins
    float Shadow;       // 1 éclairé par le lampadaire le plus proche, 0 dans l'ombre du trou
    float Detail;       // 1 de près, 0 quand un trou est plus fin qu'un pixel
    float Pixel;        // taille d'un pixel au sol (m), moyenne de ses deux côtés
    float Long;         // son grand côté, que le regard rasant allonge (m)
};

// Gravats au fond d'un trou : leurs pierres font partie du relief. Rend la profondeur, pierres comprises.
static const float GroundRubbleScale = 1.7;
static const float GroundRubbleRise = 0.02;

float GroundRubble(float2 p, float depth, float pixel)
{
    float share = smoothstep(0.013, 0.03, depth);
    return share > 0.0 ? depth + (0.55 - ScanHeight(SCAN_RUBBLE, p * GroundRubbleScale, pixel * GroundRubbleScale)) * GroundRubbleRise * share : depth;
}

// x = profondeur du sol, y = ce que le regard touche en premier : l'eau ou le sol.
float2 GroundSurface(float2 p, float level, float pixel, float drop)
{
    float2 m = GroundDamageMap.SampleLevel(AnisoWrap, GroundUv(p), level).rg;
    float depth = GroundRubble(p, GroundDepthOf(m.x), pixel);
    return float2(depth, min(depth, GroundLevelOf(m.y, drop)));
}

// p : point du plan de la rue ; map : GroundDamageMap à ce point ; drowned : 1 sous une flaque, dont la surface cache tout.
GroundHit GroundLook(float2 p, float3 world, float4 grad, float4 map, float drowned)
{
    float lx = length(grad.xy);
    float ly = length(grad.zw);
    float drop = GroundFillDrop * (1.0 - saturate(Time / GroundFillTime));
    GroundHit h;
    h.P = p;
    h.Pixel = sqrt(max(lx * ly, 1e-12));
    h.Long = max(lx, ly);
    h.Depth = GroundDepthOf(map.r);
    h.Slope = 0.0;
    h.Shadow = 1.0;
    h.Detail = 0.0;
#if !defined(MAUS_LIGHT) && !defined(MAUS_RAYS)
    h.Detail = saturate(1.7 - h.Pixel / 0.05) * step(0.0, CameraPos.y) * (1.0 - drowned);
    [branch]
    if (h.Detail > 0.0 && h.Depth > 0.0016)
    {
        float3 v = world - CameraPos;
        float2 slope = v.xz / max(-v.y, 0.03 * length(v));
        float level = MatLodFor(h.Pixel, GroundTexel);

        // Un pas par centimètre parcouru au sol, ou un tiers de pixel ; trente-six au plus, donc un peu plus longs au-delà de six mètres. La
        // boucle s'arrête au premier contact : un creux léger ne coûte presque rien.
        float steps = clamp(ceil(GroundDepthRange * length(slope) / max(0.35 * max(lx, ly), 0.01)), 6.0, 36.0);
        float stepDepth = GroundDepthRange / steps;
        float2 q = p;
        float2 before = p;
        float depth = 0.0;
        float2 here = GroundSurface(p, level, h.Pixel, drop);
        float gapBefore = here.y;
        [loop]
        for (float i = 0.0; i < steps && here.y > depth; i += 1.0)
        {
            before = q;
            gapBefore = here.y - depth;
            q += slope * stepDepth;
            depth += stepDepth;
            here = GroundSurface(q, level, h.Pixel, drop);
        }

        // Deux reprises par sécante entre le dernier pas au-dessus et le premier en dessous.
        float2 a = before;
        float aGap = gapBefore;
        float aDepth = max(depth - stepDepth, 0.0);
        float bGap = min(here.y - depth, -1e-6);
        float bDepth = depth;
        [unroll]
        for (int j = 0; j < 2; j++)
        {
            float w = saturate(aGap / (aGap - bGap));
            float middle = lerp(aDepth, bDepth, w);
            here = GroundSurface(p + slope * middle, level, h.Pixel, drop);
            float gap = here.y - middle;
            if (gap > 0.0)
            {
                aGap = gap;
                aDepth = middle;
            }
            else
            {
                bGap = min(gap, -1e-6);
                bDepth = middle;
            }
        }

        depth = lerp(aDepth, bDepth, saturate(aGap / (aGap - bGap)));
        h.P = p + slope * depth * saturate(h.Detail * 2.0);
        here = GroundSurface(h.P, level, h.Pixel, drop);
        map = GroundDamageMap.SampleGrad(AnisoWrap, GroundUv(h.P), grad.xy / GroundMapPlace.zw, grad.zw / GroundMapPlace.zw);
        h.Depth = here.x;

        // Ombre propre : du point vu vers le lampadaire le plus proche, jusqu'au plan de la rue. Sous l'eau, celle de sa surface.
        float4 light = MatMainLight(world);
        float seen = here.y;
        [branch]
        if (seen > 0.004 && light.w > 0.0)
        {
            float2 toward = light.xz / max(light.y, 0.15);
            float blocked = 0.0;
            [loop]
            for (float s = 1.0; s <= 9.0; s += 1.0)
            {
                float rise = seen * s / 10.0;
                float above = seen - rise - GroundDepthOf(GroundDamageMap.SampleLevel(AnisoWrap, GroundUv(h.P + toward * rise), level).r);
                blocked = max(blocked, saturate(above / 0.007));
            }

            h.Shadow = 1.0 - blocked * light.w * h.Detail;
        }
    }
#endif

    // Pente du sol au point vu : elle fait briller le bord d'une dalle penchée, la paroi d'un trou.
    [branch]
    if (h.Depth > 0.0004 && drowned < 1.0)
    {
        float e = max(h.Pixel, GroundTexel * 1.3);
        float level = MatLodFor(e, GroundTexel);
        float left = GroundDepthOf(GroundDamageMap.SampleLevel(AnisoWrap, GroundUv(h.P - float2(e, 0.0)), level).r);
        float right = GroundDepthOf(GroundDamageMap.SampleLevel(AnisoWrap, GroundUv(h.P + float2(e, 0.0)), level).r);
        float near = GroundDepthOf(GroundDamageMap.SampleLevel(AnisoWrap, GroundUv(h.P - float2(0.0, e)), level).r);
        float far = GroundDepthOf(GroundDamageMap.SampleLevel(AnisoWrap, GroundUv(h.P + float2(0.0, e)), level).r);
        h.Slope = float2(right - left, far - near) / (2.0 * e);
    }

    float water = GroundLevelOf(map.g, drop);
    h.Water = water < 0.5 ? h.Depth - water : -1.0;
    h.Edge = GroundEdgeOf(map.b);
    h.Dirt = map.a * 2.0 - 1.0;
    return h;
}

// Part de paroi en un point : 1 sur la tranche d'un trou ou d'une dalle.
float GroundWall(GroundHit hit)
{
    return saturate(length(hit.Slope) * 1.1 - 0.45) * saturate(hit.Depth / 0.01);
}

// Où lire une photo : sur une paroi, la place avance aussi avec la profondeur, dans le sens de la descente. Sans cela, ou dans l'autre sens, une
// paroi vue de face lit toujours la même ligne de la photo, et son grain s'étire en code-barres.
float2 GroundPhoto(GroundHit hit, float wall)
{
    return hit.P + hit.Slope * (wall * hit.Depth / max(length(hit.Slope), 0.05));
}

// Trace du pixel sur ce qu'il voit : allongée par le regard rasant sur le sol, ronde sur une paroi, vue de face.
float4 GroundTrace(float4 grad, float wall)
{
    float2 sides = max(float2(length(grad.xy), length(grad.zw)), 1e-6);
    return grad * lerp(float4(1.0, 1.0, 1.0, 1.0), min(sides.x, sides.y) / sides.xxyy, wall);
}

// Pente qui tourne la normale : celle d'un sol affaissé, d'une arête douce. Une tranche cassée est rugueuse et renvoie la lumière comme le sol :
// sa pente vraie la tournait dos aux lampes, et chaque bord devenait un trait de feutre noir.
float2 GroundLean(GroundHit hit, float wall)
{
    return hit.Slope * (1.0 - wall);
}

// L'eau d'un trou est sombre : le fond ne se devine que de près, au bord, où elle est mince. Éclairée comme le sol, elle avait la clarté de la
// boue d'à côté et ne se voyait que sous un néon. Metallic n'est ici qu'un moyen : il ôte à la passe 5 la lumière diffuse et la brillance du
// fond ; les passes de reflets, qui dessinent l'éclat de l'eau, ne le lisent pas sur le sol.
void GroundStill(inout VilleMaterial m, float3 world, float held, float pool)
{
    float through = 0.6 * (1.0 - pow(1.0 - saturate(normalize(CameraPos - world).y), 5.0));
    float dark = pool * (1.0 - through * exp(-max(held, 0.0) * 60.0));
    m.Albedo *= lerp(1.0, 0.5, dark);
    m.Metallic = 0.8 * dark;
}

// ---------------------------------------------------------------------------------------------------------------
// Les photos du sol.
// ---------------------------------------------------------------------------------------------------------------

// Bruit en nuages de côté size (m), qui s'efface avant que ses carreaux ne s'alignent. Loin, le regard rasant tasse la rue : un carreau d'un
// mètre y faisait des rangées serrées, comme des briques, dans chaque reflet. Tourné de 55° : couché sur la rue, il y faisait des traits.
// reach : grand côté du pixel (m). Ce qui doit rester au loin vient de l'image de la rue (MatStreetAt), qui ne se répète pas.
float GroundNoise(float2 p, float size, float reach)
{
    float2 q = float2(p.x * 0.5736 - p.y * 0.8192, p.x * 0.8192 + p.y * 0.5736) / size + size * 0.37;
    return lerp(0.5, MatConcreteAt(q, 1.0 / size).a, saturate(1.6 - reach / (size * 0.045)));
}

// ScanReadHex qui ne lit que les morceaux qui comptent : sur la moitié du sol, un seul des trois suffit. Un morceau qui entre part de zéro,
// son arrivée ne se voit pas. scale : agrandit (moins de 1) ou resserre (plus de 1) la photo.
ScanTexel GroundScan(int scan, float2 p, float4 grad, float scale, float seed)
{
    p *= scale;
    grad *= scale;
    ScanHex h = ScanHexAt(p, ScanSize[scan] * 0.55, seed, 1.0);
    float3 share = max(h.Weight - 0.03, 0.0);
    ScanTexel t = (ScanTexel)0;
    float sum = 0.0;
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        float w = i == 0 ? share.x : i == 1 ? share.y : share.z;
        [branch]
        if (w > 0.0)
        {
            ScanTexel piece = ScanReadTurned(scan, i == 0 ? h.A : i == 1 ? h.B : h.C, grad, i == 0 ? h.TurnA : i == 1 ? h.TurnB : h.TurnC);
            w *= exp2(piece.Height * 9.0);
            t.Color += piece.Color * w;
            t.Rough += piece.Rough * w;
            t.Tilt += piece.Tilt * w;
            t.Height += piece.Height * w;
            t.Order += piece.Order * w;
            sum += w;
        }
    }

    sum = 1.0 / max(sum, 1e-6);
    t.Color *= sum;
    t.Rough *= sum;
    t.Tilt *= sum;
    t.Height *= sum;
    t.Order *= sum;
    return t;
}

// Ce que la photo change à une teinte choisie : 1 en moyenne. chroma : part de ses couleurs propres.
float3 GroundTone(int scan, ScanTexel t, float chroma)
{
    float3 tone = t.Color / ScanMean(scan);
    return clamp(lerp(Luminance(tone).xxx, tone, chroma), 0.25, 2.4);
}

// ---------------------------------------------------------------------------------------------------------------
// Ce qui se dépose.
// ---------------------------------------------------------------------------------------------------------------

// Part couverte de sable : il remplit d'abord les creux de la matière ; les plus hauts grains percent.
float GroundSand(float dirt, float height)
{
    return smoothstep(0.0, 0.3, dirt * 1.3 - height * 0.75);
}

// L'eau d'un trou, trouble : le fond se perd en quelques centimètres.
float3 GroundMurk(float3 bottom, float thickness)
{
    float clear = exp(-max(thickness, 0.0) * 42.0);
    return lerp(float3(0.034, 0.03, 0.022), bottom, clear);
}

#endif
