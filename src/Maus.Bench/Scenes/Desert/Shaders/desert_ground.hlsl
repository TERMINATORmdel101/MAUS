// Benchmark MAUS, désert : le sol et le ciel en une passe plein écran (module DesertGround).
// Marche de rayon sur le champ de dunes, exacte à la crête (le profil se calcule à chaque pas d'après la phase, jamais filtré), affinée
// par dichotomie ; puis la matière du sable : rides du vent, coulées de la face d'avalanche, traces du vent, grain et paillettes de près ;
// lumière du soleil voilée par la poussière, ombre portée par une seconde marche vers le soleil, pénombre élargie par la poussière,
// lumière du ciel avec l'occultation par les dunes voisines. Écrit la lumière, le mouvement et la profondeur (SV_Depth).
#include "desert_common.hlsli"

// Module0 : x = pas au plus de la marche, y = pas au plus de l'ombre, z = force des paillettes, w = force des rides.

struct GroundOut
{
    float4 Color : SV_Target0;
    float2 Velocity : SV_Target1;
    float Depth : SV_Depth;
};

// Mètres couverts par un pixel à la distance t.
float Footprint(float t)
{
    return t * 2.0 / (Proj[1][1] * Resolution.y);
}

// Rayon de la caméra jusqu'au sol : pas d'après l'écart au sol, jamais moins qu'une part de la distance ; dichotomie au premier passage
// sous le sol. Rend la distance, ou -1 si le rayon part au ciel.
float MarchTerrain(float3 origin, float3 direction, float jitter)
{
    float t = 0.05;
    float previous = t;
    uint steps = (uint)Module0.x;
    [loop]
    for (uint i = 0; i < steps; i++)
    {
        float3 p = origin + direction * t;
        float gap = p.y - TerrainHeight(p.xz);
        if (gap < 0.0)
        {
            float a = previous;
            float b = t;
            [unroll]
            for (int k = 0; k < 8; k++)
            {
                float m = 0.5 * (a + b);
                float3 q = origin + direction * m;
                if (q.y - TerrainHeight(q.xz) < 0.0)
                {
                    b = m;
                }
                else
                {
                    a = m;
                }
            }

            return 0.5 * (a + b);
        }

        if ((direction.y >= 0.0 && p.y > TerrainCeiling) || t > SkyDistance)
        {
            return -1.0;
        }

        previous = t;
        t += max(gap * 0.5, 0.01 + t * 0.0032) * (i == 0 ? (0.5 + jitter) : 1.0);
    }

    return t;
}

// Ombre portée par les dunes : marche vers le soleil, pas qui s'allongent ; la pénombre vient de l'écart au sol rapporté à la distance,
// d'autant plus large que la poussière diffuse le disque du soleil.
float TerrainShadow(float3 p, float penumbra, float jitter)
{
    float3 l = SunDir;
    float shade = 1.0;
    float s = 0.08 + jitter * 0.1;
    uint steps = (uint)Module0.y;
    [loop]
    for (uint i = 0; i < steps; i++)
    {
        float3 q = p + l * s;
        if (q.y > TerrainCeiling)
        {
            break;
        }

        float gap = q.y - TerrainHeight(q.xz);
        shade = min(shade, saturate(gap / (s * penumbra) + 0.5));
        if (shade <= 0.001)
        {
            return 0.0;
        }

        s += max(gap * 0.6, 0.05 + s * 0.11);
    }

    return shade * shade * (3.0 - 2.0 * shade);
}

// Rides du vent : profil dissymétrique (dos au vent long, front raide), hauteur et pente le long de la ride.
float2 RippleProfile(float s)
{
    const float c = 0.7;
    if (s < c)
    {
        float x = s / c;
        return float2(x * x * (3.0 - 2.0 * x), 6.0 * x * (1.0 - x) / c);
    }

    float x = (s - c) / (1.0 - c);
    return float2(1.0 - x * x * (3.0 - 2.0 * x), -6.0 * x * (1.0 - x) / (1.0 - c));
}

// Une famille de rides : phase perpendiculaire à son vent ; l'espacement varie par la déformation, jamais par une longueur d'onde qui
// multiplierait la position (la pente de la phase exploserait loin de l'origine). Là où la déformation est plus raide que les rides
// elles-mêmes, la phase a des cols : les crêtes s'y rejoignent en Y ou s'y arrêtent.
float RipplePhase(float2 xz, float2 wind, float wavelength, float seed, float knots)
{
    float warp = TileNoise2(xz / 2.3 + seed) * 5.0 + TileNoise2(xz / 0.83 + 31.0 + seed) * 2.2 + TileNoise2(xz / 0.37 + 57.0 + seed) * 0.6
        + TileNoise2(xz / 9.0 + 3.0 + seed) * 14.0 + TileNoise2(xz / 0.52 + 73.0 + seed) * knots;
    return dot(xz, wind) / wavelength + warp;
}

// Relief des rides (m) en un point : la famille du vent de la tempête, coupée en tronçons ; par plaques, une famille plus ancienne
// laissée par l'autre vent la croise (rides en échelle) ; des plages lisses où le vent a tout aplani. y = part de creux, pour la teinte.
float2 RippleRelief(float2 xz)
{
    float2 down = Downwind();
    float2 across = float2(down.y, -down.x);

    // Plaques où les crêtes se nouent : la déformation y devient plus forte que l'espacement des rides.
    float knots = 4.2 * smoothstep(0.45, 0.75, TileNoise2(xz / 4.1 + 91.0));
    float h1 = RippleProfile(frac(RipplePhase(xz, down, 0.11, 0.0, knots))).x;

    // Tronçons : chaque crête s'interrompt au bout de quelques dizaines de centimètres à quelques mètres.
    float2 bq = float2(dot(xz, across) / 0.7, dot(xz, down) / 0.3);
    float pieces = lerp(0.25, 1.0, smoothstep(0.22, 0.48, TileNoise2(bq + 61.0) * 0.75 + TileNoise2(bq * 0.31 + 5.0) * 0.25));

    // Famille ancienne, tournée de 40 degrés, plus serrée, moins haute, qui survit par plaques.
    float2 old = float2(down.x * 0.766 - down.y * 0.643, down.x * 0.643 + down.y * 0.766);
    float h2 = RippleProfile(frac(RipplePhase(xz, old, 0.085, 23.0, 0.0))).x;
    float crossing = smoothstep(0.58, 0.8, TileNoise2(xz / 3.3 + 17.0) * 0.65 + TileNoise2(xz / 13.0 + 29.0) * 0.35);

    // Plages lisses, franches, et rides plus ou moins hautes.
    float patch = smoothstep(0.3, 0.52, TileNoise2(xz / 6.0 + 19.0) * 0.7 + TileNoise2(xz / 23.0 + 5.0) * 0.3);
    float height = h1 * pieces;
    height = lerp(height, max(height, h2 * 0.75), crossing);
    float amplitude = 0.011 * (0.06 + 0.94 * patch) * lerp(0.7, 1.25, TileNoise2(xz / 1.6 + 47.0));
    return float2(height * amplitude, (1.0 - height) * (0.3 + 0.7 * patch));
}

// Teinte d'une grande dune : chacune la sienne, qui change aussi le long de la crête ; fondue avec la voisine dans le creux.
float3 DuneTint(float index, float lateral)
{
    float a = TileNoise2(float2(index * 7.31 + 0.5, lateral / 310.0 + 11.0));
    float b = TileNoise2(float2(index * 3.17 + 40.5, lateral / 120.0 + 63.0));
    float3 pale = float3(0.66, 0.50, 0.33);
    float3 ochre = float3(0.58, 0.37, 0.21);
    float3 red = float3(0.55, 0.31, 0.17);
    float3 grey = float3(0.53, 0.42, 0.31);
    float3 tint = lerp(lerp(red, ochre, smoothstep(0.2, 0.55, a)), pale, smoothstep(0.55, 0.85, a));
    return lerp(tint, grey, smoothstep(0.6, 0.9, b) * 0.6);
}

struct SandSurface
{
    float3 Normal;
    float3 Albedo;
    float Cavity;   // creux des rides et des coulées, pour l'ombre de contact
    float Sparkle;  // part des paillettes
};

SandSurface Sand(float3 p, float3 macro, DunePoint dune, float footprint, float3 view)
{
    SandSurface s;
    float2 xz = p.xz;
    float2 down = Downwind();

    // Taille du pixel le long de la pente vue en biais : c'est elle qui décide de ce qui peut encore se dessiner sans moiré.
    footprint /= max(abs(dot(macro, view)), 0.12);
    float2 across = float2(down.y, -down.x);
    float crest = 1.0 - dune.Lee;
    float onLee = smoothstep(crest + 0.004, crest + 0.03, dune.Phase) * smoothstep(0.995, 0.96, dune.Phase);
    float nearCrest = 1.0 - smoothstep(0.0, 0.05, abs(dune.Phase - crest));
    float interdune = 1.0 - smoothstep(4.0, 10.0, dune.Amplitude);
    float trough = 1.0 - smoothstep(0.0, 0.16, min(dune.Phase, 1.0 - dune.Phase));
    float toe = smoothstep(0.9, 0.99, dune.Phase) * (1.0 - smoothstep(0.995, 1.0, dune.Phase)) + (1.0 - smoothstep(0.0, 0.04, dune.Phase));

    // Teinte de fond : chaque grande dune a la sienne (numéro de la période), fondue avec la précédente dans le creux.
    float4 fields = TerrainFields(xz);
    float index = floor(dot(xz, DuneAxis) / DuneWavelength + fields.x);
    float lateral = dot(xz, float2(DuneAxis.y, -DuneAxis.x));
    float3 albedo = lerp(DuneTint(index - 1.0, lateral), DuneTint(index, lateral), smoothstep(0.0, 0.22, dune.Phase));

    // Variations lentes, puis veines : bandes qui suivent les courbes de niveau (litages mis à nu par le vent), filets sombres de
    // minéraux lourds et filets clairs de sable fin, étirés dans le sens du vent et ondulés.
    float macroTint = TileNoise2(xz / 173.0) * 0.6 + TileNoise2(xz / 37.0 + 11.0) * 0.4;
    albedo *= lerp(0.88, 1.1, macroTint);
    float height01 = saturate((p.y - dune.Floor) / max(dune.Amplitude, 1.0));
    albedo *= lerp(0.9, 1.07, height01);
    albedo = lerp(albedo, albedo * float3(0.86, 0.80, 0.78), trough * 0.6 + interdune * 0.35);

    float layers = p.y / 1.35 + TileNoise2(xz / 31.0 + 7.0) * 2.4 + TileNoise2(xz / 8.0 + 2.0) * 0.6;
    float bed = smoothstep(0.6, 0.95, abs(frac(layers) * 2.0 - 1.0)) * smoothstep(0.45, 0.7, TileNoise2(xz / 47.0 + 83.0));
    albedo *= 1.0 - bed * 0.09 * (1.0 - onLee) * saturate(2.0 - footprint / 0.6);

    float2 veinQ = float2(dot(xz, down) / 26.0, dot(xz, across) / 3.2);
    veinQ += float2(TileNoise2(xz / 19.0 + 3.0), TileNoise2(xz / 11.0 + 71.0)) * float2(0.8, 2.6);
    float dark = pow(1.0 - abs(TileNoise2(veinQ) * 2.0 - 1.0), 7.0) * smoothstep(0.4, 0.7, TileNoise2(xz / 29.0 + 37.0));
    float light = pow(1.0 - abs(TileNoise2(veinQ * float2(0.7, 1.3) + 19.0) * 2.0 - 1.0), 5.0) * smoothstep(0.35, 0.65, TileNoise2(xz / 21.0 + 53.0));
    float veinFade = saturate(2.0 - footprint / 0.8);
    albedo = lerp(albedo, albedo * float3(0.68, 0.62, 0.62), dark * 0.55 * veinFade * (1.0 - onLee * 0.6));
    albedo = lerp(albedo, albedo * float3(1.12, 1.12, 1.08), light * 0.6 * veinFade);

    // Traces du vent : traînées longues dans le sens du vent (sables plus lourds ou plus fins), plus marquées entre les dunes.
    float2 streakQ = float2(dot(xz, down) / 14.0, dot(xz, across) / 0.9);
    float streak = TileNoise2(streakQ) * 0.6 + TileNoise2(streakQ * float2(0.37, 2.3) + 7.0) * 0.4;
    albedo *= 1.0 + (streak - 0.5) * lerp(0.1, 0.24, interdune) * (1.0 - onLee);

    // Crête : liseré de sable fin plus pâle ; pied de la face : sable grossier et plus rouge, roulé par les avalanches.
    albedo *= lerp(1.0, 1.07, nearCrest);
    albedo = lerp(albedo, albedo * float3(0.9, 0.82, 0.76), toe * 0.5);

    // La poussière de la tempête se dépose : voile fin, plus gris, d'abord dans les creux et les abris.
    float settle = smoothstep(0.35, 1.0, StormStrength()) * (0.25 + 0.5 * trough + 0.35 * onLee) * TileNoise2(xz / 17.0 + 97.0);
    albedo = lerp(albedo, float3(0.52, 0.42, 0.33), saturate(settle) * 0.35);

    float3 n = macro;
    float cavity = 0.0;

    // Rides : sur les dos et entre les dunes, jamais sur la face d'avalanche ; effacées quand un pixel couvre plus d'un tiers de ride.
    const float wavelength = 0.11;
    float rippleFade = saturate(1.5 - footprint / (0.2 * wavelength)) * (1.0 - onLee) * Module0.w;
    [branch]
    if (rippleFade > 0.0)
    {
        float2 relief = RippleRelief(xz);
        float e = 0.006;
        float2 grad = float2(RippleRelief(xz + float2(e, 0.0)).x - relief.x, RippleRelief(xz + float2(0.0, e)).x - relief.x) / e;
        float2 slope = grad * rippleFade * (1.0 - nearCrest * 0.7);
        n = normalize(n - float3(slope.x, 0.0, slope.y) * 1.0 / max(macro.y, 0.3));
        cavity = relief.y * rippleFade * 0.5;

        // Grains grossiers et minéraux sombres dans les creux des rides, grains clairs sur les crêtes.
        albedo *= lerp(1.0, lerp(1.05, 0.86, relief.y), rippleFade);
    }

    // Grandes rides grossières entre les dunes (60 cm à 1,2 m), visibles plus loin, tronçonnées.
    float megaFade = interdune * saturate(1.5 - footprint / 0.1) * (1.0 - onLee);
    [branch]
    if (megaFade > 0.0)
    {
        float phase = dot(xz, down) / 0.9 + TileNoise2(xz / 7.0 + 51.0) * 3.0 + TileNoise2(xz / 2.1 + 13.0) * 1.2;
        float2 r = RippleProfile(frac(phase));
        float keep = smoothstep(0.25, 0.55, TileNoise2(float2(dot(xz, across) / 3.0, dot(xz, down) / 1.5) + 33.0));
        float2 slope = down / 0.9 * r.y * 0.035 * megaFade * keep;
        n = normalize(n - float3(slope.x, 0.0, slope.y));
        albedo *= lerp(1.0, lerp(0.84, 1.03, r.x), megaFade * keep);
    }

    // Face d'avalanche : coulées en langues, dans le sens de la pente, sable frais plus clair et plus lisse.
    [branch]
    if (onLee > 0.0)
    {
        float2 fall = DuneAxis;
        float2 side2 = float2(fall.y, -fall.x);
        float2 flowQ = float2(dot(xz, fall) / 5.0, dot(xz, side2) / 0.8);
        float flow = TileNoise2(flowQ) * 0.65 + TileNoise2(flowQ * float2(0.5, 2.7) + 13.0) * 0.35;
        float tongue = smoothstep(0.35, 0.75, flow);
        albedo *= lerp(1.0, 1.04 + tongue * 0.05, onLee);
        float e = 0.05;
        float side = (TileNoise2(float2(dot(xz, fall) / 5.0, (dot(xz, side2) + e) / 0.8)) - TileNoise2(flowQ)) / e;
        float3 acrossWorld = float3(side2.x, 0.0, side2.y);
        n = normalize(n - acrossWorld * side * 0.02 * onLee * saturate(1.5 - footprint / 0.2));
        cavity = max(cavity, (1.0 - tongue) * 0.15 * onLee);
    }

    // Grain à toutes les échelles : chaque octave, du centimètre à quelques mètres, ne vit que tant qu'un pixel est plus petit qu'elle ;
    // de près on voit les amas de grains, au loin le sable reste granuleux à l'échelle du pixel, accroché au sol.
    float grainy = 0.0;
    float size = 0.006;
    [unroll]
    for (int k = 0; k < 7; k++)
    {
        float live = saturate(1.6 - footprint / size) * saturate(footprint / (size * 0.04) - 0.5);
        grainy += (TileNoise2(xz / size + k * 17.3) - 0.5) * live;
        size *= 3.0;
    }

    albedo *= 1.0 + grainy * 0.16;

    // Grain de près : chaque case de 3 mm a sa teinte, effacée dès qu'un pixel en couvre plusieurs ; quelques grains sombres.
    float grainFade = saturate(1.5 - footprint / 0.004);
    [branch]
    if (grainFade > 0.0)
    {
        float g = Hash31(float3(floor(xz / 0.003), 7.0));
        float g2 = Hash31(float3(floor(xz / 0.0011), 3.0));
        albedo *= 1.0 + ((g - 0.5) * 0.26 + (g2 - 0.5) * 0.16) * grainFade;
        albedo *= 1.0 - step(0.93, g2) * 0.45 * grainFade;
    }

    s.Normal = n;
    s.Albedo = saturate(albedo);
    s.Cavity = cavity;
    s.Sparkle = grainFade * Module0.z;
    return s;
}

// Paillettes : facettes de quartz qui renvoient le soleil, une par case de 1,4 mm, chacune tournée à sa façon. Leur part décroît avec
// la taille du pixel : vues de loin, elles se fondent dans le reflet moyen.
float Glints(float2 xz, float3 n, float3 halfVector)
{
    float2 cell = floor(xz / 0.0014);
    float3 h = Hash33(float3(cell, 19.0));
    float3 facet = normalize(n + (h - 0.5) * 1.1);
    float d = saturate(dot(facet, halfVector));
    return step(0.86, h.z) * pow(d, 900.0) * 60.0;
}

// Ombre de contact du ciel : hauteur du sol autour, à 2, 8 et 30 m, rapportée à la distance (horizon des dunes voisines).
float SkyOcclusion(float3 p)
{
    float occlusion = 0.0;
    [unroll]
    for (int i = 0; i < 6; i++)
    {
        float angle = i * (TAU / 6.0) + 0.4;
        float2 d = float2(cos(angle), sin(angle));
        [unroll]
        for (int k = 0; k < 3; k++)
        {
            float r = 2.0 * pow(4.0, k);
            float rise = TerrainHeight(p.xz + d * r) - p.y;
            occlusion += saturate(rise / r * 1.3) * (k == 2 ? 0.5 : 0.25);
        }
    }

    return saturate(1.0 - occlusion / 6.0);
}

// Sable : diffusion rugueuse (Oren et Nayar), retour vers la source et un reflet large et faible quand on regarde vers le soleil.
float3 SandBrdf(float3 albedo, float3 n, float3 v, float3 l)
{
    float nl = saturate(dot(n, l));
    float nv = saturate(dot(n, v));
    const float sigma2 = 0.25;
    float a = 1.0 - 0.5 * sigma2 / (sigma2 + 0.33);
    float b = 0.45 * sigma2 / (sigma2 + 0.09);
    float3 lp = normalize(l - n * dot(n, l));
    float3 vp = normalize(v - n * dot(n, v) + 1e-5);
    float cosPhi = max(dot(lp, vp), 0.0);
    float sinAlpha = sqrt(saturate(1.0 - min(nl, nv) * min(nl, nv)));
    float tanBeta = sqrt(saturate(1.0 - max(nl, nv) * max(nl, nv))) / max(max(nl, nv), 0.05);
    float diffuse = nl * (a + b * cosPhi * sinAlpha * tanBeta);
    float3 h = normalize(l + v);
    float spec = DistributionGGX(saturate(dot(n, h)), 0.62) * VisibilitySmith(nv, nl, 0.62) * nl;
    return albedo * diffuse + spec * 0.035;
}

GroundOut GroundPS(FullscreenOut input)
{
    GroundOut o;
    float3 direction = ViewRayDirection(input.UV);
    float3 origin = CameraPos;
    float jitter = InterleavedNoise(input.Position.xy);
    float t = MarchTerrain(origin, direction, jitter);

    [branch]
    if (t < 0.0)
    {
        o.Color = float4(ClearSky(direction) + SunDisc(direction), 1.0);
        o.Velocity = DirectionVelocity(direction);
        o.Depth = 1.0;
        return o;
    }

    float3 p = origin + direction * t;
    DunePoint dune = DuneAt(p.xz);
    p.y = dune.Height;
    float footprint = Footprint(t);

    // Normale du sol à l'échelle du pixel (deux ou trois pixels) : la crête reste vive, sans scintiller.
    float e = max(0.015, footprint * 1.5);
    float hx = TerrainHeight(p.xz + float2(e, 0.0)) - TerrainHeight(p.xz - float2(e, 0.0));
    float hz = TerrainHeight(p.xz + float2(0.0, e)) - TerrainHeight(p.xz - float2(0.0, e));
    float3 macro = normalize(float3(-hx, 2.0 * e, -hz));

    float3 v = -direction;
    SandSurface sand = Sand(p, macro, dune, footprint, v);
    float3 n = sand.Normal;
    float3 l = SunDir;

    // Soleil voilé par la poussière, pénombre élargie quand elle épaissit.
    float3 sun = SunColor * SunTransmittance(p);
    float penumbra = 0.012 + 0.06 * StormStrength();
    float shadow = dot(macro, l) > 0.0 ? TerrainShadow(p + macro * 0.03, penumbra, jitter) : 0.0;
    float microShadow = smoothstep(-0.04, 0.12, dot(n, l));
    float3 direct = SandBrdf(sand.Albedo, n, v, l) * sun * shadow * microShadow * (1.0 - sand.Cavity * 0.5);

    [branch]
    if (sand.Sparkle > 0.0 && shadow > 0.0)
    {
        direct += Glints(p.xz, macro, normalize(l + v)) * sand.Sparkle * sun * shadow;
    }

    // Ciel, plus le sable éclairé alentour, qui renvoie une lumière chaude dans les ombres.
    float occlusion = SkyOcclusion(p);
    float3 sky = SkyAmbient(p) * sand.Albedo * (0.55 + 0.45 * n.y) * occlusion * (1.0 - sand.Cavity * 0.6);

    // Tant que le ciel est clair, l'ombre ne reçoit que sa part bleue (le soleil et l'auréole sont cachés) : ombres froides au début.
    float clear = 1.0 - smoothstep(0.1, 0.6, StormStrength());
    sky *= lerp(1.0, float3(0.9, 0.98, 1.12), clear * (1.0 - shadow * microShadow) * 0.8);
    float3 bounce = SunColor * SunTransmittance(p + float3(0.0, 30.0, 0.0)) * 0.06 * sand.Albedo * float3(0.55, 0.38, 0.22) * (1.0 - 0.5 * n.y);

    o.Color = float4(direct + sky + bounce, 1.0);
    o.Velocity = ScreenVelocity(p);
    float4 clip = mul(float4(p, 1.0), ViewProj);
    o.Depth = saturate(clip.z / clip.w);
    return o;
}
