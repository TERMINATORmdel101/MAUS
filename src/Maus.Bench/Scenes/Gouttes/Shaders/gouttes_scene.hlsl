// Benchmark MAUS, gouttes : l'image entière, pixel par pixel, sans lancer de rayons matériel, en deux couches.
// Le fond (GouttesPS) : plusieurs rayons par pixel partent de points tirés sur la pupille ronde d'un objectif mince et convergent sur
// le plan de mise au point ; la profondeur de champ et le flou de mouvement (instant tiré dans la pose) viennent du tracé lui-même.
// Chaque rayon suit la lumière à travers les dioptres (Snell-Descartes, Fresnel exact, n = 1,33 pour l'eau, 1,5 pour le verre) : verre
// nu de la vitre, gouttes en vol, surface de l'eau et ce qui en jaillit, marche dans l'eau jusqu'au fond. La part réfléchie lit le
// lointain (pas de reflet de reflet), précalculé à six flous.
// La vitre (GouttesGlassPS) : l'eau posée dessus, carte de hauteur refaite à chaque état neuf du processeur (GouttesHeightPS), suivie par huit rayons
// par pixel issus du centre de la pupille ; chaque goutte est une lentille qui renverse le fond, lu au flou exact du cône de la pupille.
// La composition (gouttes_filter.hlsl) floute cette couche selon la distance de la vitre et la pose sur le fond. Écrit pour MAUS.
#include "gouttes_sky.hlsli"
#include "gouttes_water.hlsli"
#include "gouttes_glass.hlsli"

StructuredBuffer<uint> WaterRaw : register(t6);
Texture2D<float4> EnvSharp : register(t7);
Texture2D<float4> EnvSoft : register(t8);
Texture2D<float4> EnvSofter : register(t9);
Texture2D<float4> EnvSoftest : register(t10);
Texture2D<float4> EnvWide : register(t12);
Texture2D<float4> EnvWidest : register(t13);
// Carte de l'eau sur la vitre (cm) et ses maxima par tuile.
Texture2D<float> GlassHeight : register(t14);
Texture2D<float> GlassTop : register(t15);

// Lointain précalculé : azimut sur tout le tour, hauteur de EnvLow à EnvHigh (rad), six flous (rad). Les deux plus larges servent
// aux gouttelettes de la brume, qui ramassent un grand pan de ciel dans un pixel, et à la lumière diffusée par les gouttes et le voile.
// Il descend à 69 degrés sous l'horizon : les gouttes du bas du cadre renvoient jusque-là (avant, il s'arrêtait à 17 degrés et la
// lecture repliée y mettait le zénith : la tache bleu nuit).
static const float EnvLow = -1.2;
static const float EnvHigh = 1.5707963;
static const float EnvBlur[6] = { 0.0016, 0.005, 0.013, 0.03, 0.08, 0.2 };

// Échantillons par pixel de la couche de la vitre (places du multi-échantillonnage 8x de Direct3D ; deux en mode léger).
#ifdef MAUS_LIGHT
static const int GlassSamples = 2;
#else
static const int GlassSamples = 8;
#endif

// ---------------------------------------------------------------------------------------------------------------
// Passes préalables.
// ---------------------------------------------------------------------------------------------------------------

float3 SunIrradiance()
{
    return SunLight.rgb * PI * SunLight.w * SunLight.w;
}

// Sous l'horizon, vu depuis la vitre : le bassin même, tel que le fond tracé le montre (plan d'eau, reflet du ciel étalé par les
// rides, galets du fond éclairés par le soleil et le ciel, absorption et diffusion de l'eau), regardé depuis le milieu de la part de
// vitre que voit la caméra. Les gouttes de la vitre le renversent dans leur haut : il doit y avoir la couleur du bassin qu'on voit à
// côté d'elles. Sans les caustiques (leur moyenne vaut 1) ; détail des galets effacé au loin (pas de moiré dans la carte).
float3 PondFromGlass(float3 d, float blur)
{
    const float3 eye = float3(6.2, 2.3, 12.8);
    float cosI = max(-d.y, 1e-3);
    float f = FresnelDielectric(cosI, 1.0 / WaterIor);
    float3 mirror = SkyAbove(normalize(float3(d.x, cosI, d.z)), sqrt(blur * blur + 0.012 * 0.012), 0.0);
    float3 surface = eye + d * (eye.y / cosI);
    float3 inside = normalize(RefractRay(d, float3(0.0, 1.0, 0.0), 1.0 / WaterIor));
    float path = GridRange.z / max(-inside.y, 0.05);
    float3 bottom = surface + inside * path;
    float3 normal;
    float3 albedo = BottomAlbedo(bottom.xz, normal);
    float far = smoothstep(18.0, 50.0, distance(bottom.xz, eye.xz)) + smoothstep(0.004, 0.03, blur) * 0.6;
    albedo = lerp(albedo, float3(0.085, 0.072, 0.054), saturate(far));
    normal = normalize(lerp(normal, float3(0.0, 1.0, 0.0), saturate(far)));
    float3 sunInWater = -RefractRay(-SunDir, float3(0.0, 1.0, 0.0), 1.0 / WaterIor);
    float toSun = 1.0 - FresnelDielectric(max(SunDir.y, 0.02), 1.0 / WaterIor);
    float depth = GridRange.z;
    float3 sun = SunIrradiance() * toSun * saturate(dot(normal, sunInWater)) * exp(-WaterLook.rgb * depth / max(sunInWater.y, 0.2));
    float3 sky = Ambient.rgb * (0.55 + 0.45 * normal.y) * exp(-WaterLook.rgb * depth);
    float3 body = albedo * (sun / PI + sky) * exp(-WaterLook.rgb * path);
    float3 haze = (1.0 - exp(-WaterLook.w * path)) * (SunIrradiance() * 0.0025 * float3(1.0, 0.72, 0.42) + Ambient.rgb * 0.25);
    return f * mirror + (1.0 - f) * (body + haze);
}

// Une fois au chargement, par flou (Spare.x) : le lointain en carte azimut-hauteur ; sous l'horizon, le bassin vu de la vitre.
float4 GouttesEnvPS(FullscreenOut input) : SV_Target
{
    float az = (input.UV.x - 0.5) * TAU;
    float el = EnvHigh - input.UV.y * (EnvHigh - EnvLow);
    float ce = cos(el);
    float3 d = float3(ce * sin(az), sin(el), ce * cos(az));
    SunInBake = 0.0;
    return float4(el >= 0.0 ? Environment(d, Spare.x, 0.0) : PondFromGlass(d, Spare.x), 1.0);
}

// Coordonnées dans le lointain précalculé ; la hauteur reste à un demi-texel des bords (la lecture enroulée mêlerait le zénith et le
// bas de la carte).
float2 EnvUv(float3 d)
{
    float az = atan2(d.x, d.z);
    float el = asin(clamp(d.y, -1.0, 1.0));
    return float2(az / TAU + 0.5, clamp((EnvHigh - el) / (EnvHigh - EnvLow), 0.0025, 0.9975));
}

// Au chargement : un niveau plus flou du lointain, moyenne sur un disque de rayon Spare.y (rad) lue dans le niveau précédent (t7).
float4 GouttesEnvBlurPS(FullscreenOut input) : SV_Target
{
    float az = (input.UV.x - 0.5) * TAU;
    float el = EnvHigh - input.UV.y * (EnvHigh - EnvLow);
    float ce = cos(el);
    float3 d = float3(ce * sin(az), sin(el), ce * cos(az));
    float3 t1 = normalize(cross(abs(d.y) < 0.99 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0), d));
    float3 t2 = cross(d, t1);
    const int Taps = 96;
    float3 sum = 0.0;
    [loop]
    for (int i = 0; i < Taps; i++)
    {
        float r = Spare.y * sqrt((i + 0.5) / Taps);
        float a = i * 2.3999632;
        sum += EnvSharp.SampleLevel(LinearWrap, EnvUv(normalize(d + r * (cos(a) * t1 + sin(a) * t2))), 0).rgb;
    }

    return float4(sum / Taps, 1.0);
}

// Une fois par image : boîtes de chaque impact pour toute la pose. Texel 4i : gouttelettes (bas, w = actif), 4i + 1 : (haut) ;
// 4i + 2, 4i + 3 : forme posée sur l'eau.
float4 GouttesBoxesPS(FullscreenOut input) : SV_Target
{
    int x = (int)input.Position.x;
    int i = x >> 2;
    int part = x & 3;
    if (i >= (int)GridRange.w)
    {
        return 0.0;
    }

    float4 i0 = Impacts[2 * i];
    float4 i1 = Impacts[2 * i + 1];
    float t0 = Clock.x - 0.5 * Lens.z;
    float t1 = Clock.x + 0.5 * Lens.z;
    float3 lo0, hi0, lo1, hi1;
    float active;
    if (part < 2)
    {
        active = max(SprayBox(i0, i1, t0, lo0, hi0), SprayBox(i0, i1, t1, lo1, hi1));
    }
    else
    {
        ImpactBox(i0, i1, t0, lo0, hi0);
        ImpactBox(i0, i1, t1, lo1, hi1);
        active = i1.y < 0.5 && t1 - i0.w > 0.0 && t0 - i0.w <= JetEnd ? 1.0 : 0.0;
    }

    return (part & 1) == 0 ? float4(min(lo0, lo1), active) : float4(max(hi0, hi1), active);
}

float RawHeight(int2 c)
{
    int n = (int)Grid.w;
    c = clamp(c, 0, n - 1);
    uint flat = (uint)(c.y * n + c.x);
    uint word = WaterRaw[flat >> 1];
    return f16tof32((flat & 1u) != 0u ? word >> 16 : word & 0xFFFFu);
}

struct UnpackOut
{
    float4 A : SV_Target0;
    float4 B : SV_Target1;
};

// À chaque état neuf du processeur : la grille (demi-flottants) dépliée en hauteur, pentes et dérivées secondes.
UnpackOut GouttesUnpackPS(FullscreenOut input)
{
    int2 c = int2(input.Position.xy);
    float dx = Grid.z / Grid.w;
    float h = RawHeight(c);
    float e = RawHeight(c + int2(1, 0));
    float w = RawHeight(c - int2(1, 0));
    float n = RawHeight(c + int2(0, 1));
    float s = RawHeight(c - int2(0, 1));
    float ne = RawHeight(c + int2(1, 1));
    float nw = RawHeight(c + int2(-1, 1));
    float se = RawHeight(c + int2(1, -1));
    float sw = RawHeight(c + int2(-1, -1));
    UnpackOut o;
    o.A = float4(h, (e - w) / (2.0 * dx), (n - s) / (2.0 * dx), 0.0);
    o.B = float4((e - 2.0 * h + w) / (dx * dx), (n - 2.0 * h + s) / (dx * dx), (ne - nw - se + sw) / (4.0 * dx * dx), 0.0);
    return o;
}

// ---------------------------------------------------------------------------------------------------------------
// Tracé.
// ---------------------------------------------------------------------------------------------------------------

float3 EnvLevel(int level, float2 uv)
{
    [branch]
    switch (level)
    {
        case 0: return EnvSharp.SampleLevel(LinearWrap, uv, 0).rgb;
        case 1: return EnvSoft.SampleLevel(LinearWrap, uv, 0).rgb;
        case 2: return EnvSofter.SampleLevel(LinearWrap, uv, 0).rgb;
        case 3: return EnvSoftest.SampleLevel(LinearWrap, uv, 0).rgb;
        case 4: return EnvWide.SampleLevel(LinearWrap, uv, 0).rgb;
        default: return EnvWidest.SampleLevel(LinearWrap, uv, 0).rgb;
    }
}

// Le lointain précalculé seul (sans le soleil) dans la direction d, au flou blur (rad) : entre deux niveaux.
float3 EnvBaked(float3 d, float blur)
{
    float2 uv = EnvUv(d);
    float b = clamp(blur, EnvBlur[0], EnvBlur[5]);
    int i = b < EnvBlur[1] ? 0 : (b < EnvBlur[2] ? 1 : (b < EnvBlur[3] ? 2 : (b < EnvBlur[4] ? 3 : 4)));
    float f = saturate((b - EnvBlur[i]) / (EnvBlur[i + 1] - EnvBlur[i]));
    return lerp(EnvLevel(i, uv), EnvLevel(i + 1, uv), f);
}

// Le lointain dans la direction d, au flou blur (rad) : précalculé, soleil ajouté exactement.
float3 EnvLookup(float3 d, float blur)
{
    return SunOnly(d, max(blur, EnvBlur[0])) + EnvBaked(d, blur);
}

float CircleOfConfusion(float dist)
{
    return Lens.y * abs(1.0 / max(dist, 0.05) - 1.0 / Lens.x);
}

float3 ShadeBottom(float3 p)
{
    float3 normal;
    float3 albedo = BottomAlbedo(p.xz, normal);
    float3 sunInWater = -RefractRay(-SunDir, float3(0.0, 1.0, 0.0), 1.0 / WaterIor);
    float toSun = 1.0 - FresnelDielectric(max(SunDir.y, 0.02), 1.0 / WaterIor);
    float depth = max(-p.y, 0.05);
    float path = depth / max(sunInWater.y, 0.2);
    float caustic = CausticGain(p, depth, sunInWater) * Ambient.w + (1.0 - Ambient.w);
    float3 sun = SunIrradiance() * toSun * caustic * saturate(dot(normal, sunInWater)) * exp(-WaterLook.rgb * path);
    float3 sky = Ambient.rgb * (0.55 + 0.45 * normal.y) * exp(-WaterLook.rgb * depth);
    return albedo * (sun / PI + sky);
}

float3 GlassAbsorption(float cosine)
{
    return exp(-float3(0.10, 0.04, 0.07) * 0.4 / max(cosine, 0.2));
}

// Un rayon de la pupille jusqu'au lointain. escape : part de lumière qui sort sans avoir été courbée (verre nu au plus) ; le lointain
// qu'elle voit est lu une fois par pixel, par le centre de la pupille, avec le flou exact de l'infini.
// blurOut : flou (rad) de ce que le rayon rencontre en premier hors verre nu (buée, goutte, eau), l'infini sinon ; pour le filtre.
float3 Trace(float3 o, float3 d, float time, float3 pinhole, out float3 escape, out float blurOut)
{
    float3 light = 0.0;
    float firstDist = -1.0;
    float3 through = 1.0;
    escape = 0.0;
    bool inWater = false;
    bool curved = false;
    float travelled = 0.0;
    float lastDist = Lens.x;
    float px = PixelInfo.x;
    RayBlur = 0.0;

    [loop]
    for (int bounce = 0; bounce < 7; bounce++)
    {
        float blur = max(max(1.5 * px, 0.5 * CircleOfConfusion(lastDist)), RayBlur);
        if (!inWater)
        {
            const float far = 160.0;
            float tGlass = FlatGlass(o, d, far);
            float limit = min(tGlass, far);
            GatherImpacts(o, d, limit);
            // Rayon déjà dispersé par une goutte floue : jets et couronnes n'y laisseraient qu'une tache, la grille suffit.
            CandidateCount = RayBlur > 0.03 ? 0 : CandidateCount;

            // Gouttes en vol : sphères exactes.
            float tSphere = NoHit;
            float4 sphere = 0.0;
            [loop]
            for (int c = 0; c < CandidateCount; c++)
            {
                int i = Candidate[c];
                float4 i0 = Impacts[2 * i];
                float4 i1 = Impacts[2 * i + 1];
                float big = ImpactBig(i1.x);
                int spheres = i1.y > 0.5 || big < 0.3 ? 1 : (big < 0.4 ? 2 : 8);
                // Éclats plus petits que le disque de flou à leur distance : invisibles un à un, la goutte principale suffit.
                float away = travelled + length(i0.xyz - o);
                spheres = (CircleOfConfusion(away) + RayBlur) * away > 0.35 ? 1 : spheres;
                [loop]
                for (int n = 0; n < spheres; n++)
                {
                    float4 s = ImpactSphere(i0, i1, n, time);
                    if (s.w > 0.0)
                    {
                        float2 span = SphereHit(o, d, s.xyz, s.w);
                        if (span.x <= span.y && span.x > 1e-3 && span.x < tSphere)
                        {
                            tSphere = span.x;
                            sphere = s;
                        }
                    }
                }
            }

            limit = min(limit, tSphere);
            float tWater = MarchSurface(o, d, limit, time, true);
            if (tWater >= NoHit && d.y < 0.0)
            {
                // Pas épuisés au ras de l'eau lointaine : le plan moyen.
                float tPlane = -o.y / d.y;
                tWater = tPlane < limit ? tPlane : NoHit;
            }

            float nearest = min(min(tWater, tSphere), tGlass);
            if (nearest >= NoHit)
            {
                if (curved)
                {
                    light += through * EnvLookup(d, blur);
                }
                else
                {
                    escape = through;
                }

                break;
            }

            float3 p = o + d * nearest;
            travelled += nearest;
            lastDist = travelled;
            blur = max(max(1.5 * px, 0.5 * CircleOfConfusion(lastDist)), RayBlur);
            firstDist = firstDist < 0.0 && nearest != tGlass ? travelled : firstDist;
            if (nearest == tWater)
            {
                float3 n = SurfaceNormal(p.xz, time);
                float cosI = max(-dot(d, n), 0.01);
                float f = FresnelDielectric(cosI, 1.0 / WaterIor);
                // Premier reflet : l'eau est presque un miroir plan, le lointain s'y voit avec le flou exact de l'infini ; lu dans la
                // direction du centre de la pupille (sans le grain du tirage). Après une réfraction, direction propre et flou partiel.
                float3 r = curved ? reflect(d, n) : reflect(pinhole, n);
                r.y = abs(r.y);
                light += through * f * EnvLookup(r, curved ? max(blur, 0.6 * PixelInfo.y) : max(blur, PixelInfo.y));
                through *= 1.0 - f;
                float3 t = RefractRay(d, n, 1.0 / WaterIor);
                d = all(t == 0.0) ? normalize(float3(d.x, -abs(d.y) - 0.1, d.z)) : normalize(t);
                o = p + d * 2e-3;
                inWater = true;
                curved = true;
                continue;
            }

            if (nearest == tSphere)
            {
                // Lentille boule : entrée, traversée, sortie.
                float3 n = normalize(p - sphere.xyz);
                float cosI = max(-dot(d, n), 0.01);
                float f = FresnelDielectric(cosI, 1.0 / WaterIor);
                light += through * f * EnvLookup(reflect(d, n), blur);
                through *= 1.0 - f;
                float3 inside = normalize(RefractRay(d, n, 1.0 / WaterIor) + 1e-6);
                float2 span = SphereHit(p, inside, sphere.xyz, sphere.w);
                float3 q = p + inside * max(span.y, 0.0);
                float3 n2 = normalize(q - sphere.xyz);
                float3 t = RefractRay(inside, -n2, WaterIor);
                if (all(t == 0.0))
                {
                    through *= 0.5;
                    t = reflect(inside, -n2);
                }
                else
                {
                    through *= 1.0 - FresnelDielectric(max(dot(inside, n2), 0.01), WaterIor);
                }

                d = normalize(t);
                o = q + d * 2e-3;
                curved = true;
                continue;
            }

            // La vitre, verre nu : l'eau posée dessus est dans la couche de la vitre, composée par-dessus.
            float3 pn = PanelNormal();
            float cosG = max(-dot(d, pn), 0.01);
            float f = FresnelDielectric(cosG, 1.0 / GlassIor);
            light += through * 2.0 * f * EnvLookup(reflect(d, pn), blur);
            through *= (1.0 - f) * (1.0 - f) * GlassAbsorption(cosG);
            if (PanelCoords(p).x < 0.035)
            {
                // Tranche polie : verre vu par l'épaisseur, vert sombre.
                through *= float3(0.35, 0.5, 0.42);
            }

            o = p + d * 2e-3;
            continue;
        }

        // Dans l'eau : sortie par la surface (couronne, jet, cratère) ou fond.
        float depth = GridRange.z;
        float tBottom = d.y < -1e-4 ? (-depth - o.y) / d.y : NoHit;
        float reach = min(tBottom, 40.0);
        GatherImpacts(o, d, reach);
        CandidateCount = RayBlur > 0.03 ? 0 : CandidateCount;
        // Vers le bas et loin de tout impact : le fond directement, sans marche (les rides ne referment pas un rayon qui plonge).
        float tExit = CandidateCount == 0 && d.y < -0.2 ? NoHit : MarchSurface(o, d, reach, time, false);
        float segment = min(tExit, tBottom);
        if (segment >= NoHit)
        {
            break;
        }

        float3 absorbed = exp(-WaterLook.rgb * segment);
        float3 haze = (1.0 - exp(-WaterLook.w * segment)) * (SunIrradiance() * 0.0025 * float3(1.0, 0.72, 0.42) + Ambient.rgb * 0.25);
        light += through * haze;
        through *= absorbed;
        float3 p = o + d * segment;
        travelled += segment;
        if (tExit < tBottom)
        {
            float3 n = SurfaceNormal(p.xz, time);
            float cosI = max(dot(d, n), 0.01);
            float3 t = RefractRay(d, -n, WaterIor);
            if (all(t == 0.0))
            {
                d = reflect(d, -n);
                o = p + d * 2e-3;
                continue;
            }

            through *= 1.0 - FresnelDielectric(cosI, WaterIor);
            d = normalize(t);
            o = p + d * 2e-3;
            inWater = false;
            continue;
        }

        light += through * ShadeBottom(p);
        break;
    }

    blurOut = firstDist < 0.0 ? PixelInfo.y : CircleOfConfusion(firstDist);
    return light;
}

float2 ConcentricDisk(float2 u)
{
    u = 2.0 * u - 1.0;
    if (all(u == 0.0))
    {
        return 0.0;
    }

    float r;
    float theta;
    if (abs(u.x) > abs(u.y))
    {
        r = u.x;
        theta = (PI / 4.0) * (u.y / u.x);
    }
    else
    {
        r = u.y;
        theta = PI / 2.0 - (PI / 4.0) * (u.x / u.y);
    }

    return r * float2(cos(theta), sin(theta));
}

SceneOut GouttesPS(FullscreenOut input)
{
    float2 pixel = input.Position.xy;
    float3 forward = ViewAxis(float3(0.0, 0.0, -1.0));
    float3 right = ViewAxis(float3(1.0, 0.0, 0.0));
    float3 up = ViewAxis(float3(0.0, 1.0, 0.0));
    float halfFov = atan(1.0 / Proj[1][1]);
    int rays = (int)Lens.w;
    // Tirage fixe par pixel, le même d'une image à l'autre : le grain qui reste ne scintille pas.
    float3 rotation = Hash33(float3(pixel, 7.0));
    float3 sum = 0.0;
    float3 escaped = 0.0;
    float4 firstRay = 0.0;
    float blurSum = 0.0;
    int used = max(rays, 1);

    [loop]
    for (int k = 0; k < rays; k++)
    {
        // Suite R2 décalée par pixel : position sur le pixel, sur la pupille, instant dans la pose.
        float2 jitter = frac(rotation.xy + k * float2(0.7548777, 0.5698403));
        float2 subpixel = rays > 1 ? frac(rotation.yz + k * float2(0.5698403, 0.7548777)) - 0.5 : 0.0;
        float3 pinhole = ViewRayDirection((pixel + subpixel) * InvResolution);
        float2 aperture = ConcentricDisk(jitter) * Lens.y;
        float3 origin = CameraPos + right * aperture.x + up * aperture.y;
        float3 focus = CameraPos + pinhole * (Lens.x / max(dot(pinhole, forward), 0.1));
        float3 dir = normalize(focus - origin);
        float shutter = frac(rotation.z + k * 0.6180340) - 0.5;
        float time = Clock.x + shutter * Lens.z;

        float3 escape;
        float blurOut;
        float3 c = Trace(origin, dir, time, pinhole, escape, blurOut);
        blurSum += blurOut;
        float lum = Luminance(c);
        // Compression douce des éclats isolés (reflet du soleil) : continue, sans paliers.
        float3 kept = c / (1.0 + lum / PixelInfo.z);
        sum += kept;
        escaped += escape;
        if (k == 0)
        {
            firstRay = float4(kept, Luminance(escape));
        }
        else if (k == 1 && rays >= 4)
        {
            // Rayons répartis : deux rayons qui rapportent la même chose (net, uni, sans bord ni flou), les suivants n'apprendraient
            // rien ; les autres pixels, flous ou sur un bord, gardent tous leurs rayons.
            float a = Luminance(firstRay.rgb);
            float b = Luminance(kept);
            float same = abs(a - b) / (0.02 + 0.5 * (a + b)) + abs(firstRay.w - Luminance(escape));
            if (same < 0.1)
            {
                used = 2;
                break;
            }
        }
    }

    // Le lointain vu tout droit (ou à travers le verre nu) : une seule lecture exacte par pixel, disques de flou et œil de chat.
    if (any(escaped > 0.0))
    {
        float3 pinhole = ViewRayDirection(pixel * InvResolution);
        float2 offset = float2(atan2(pinhole.x, pinhole.z) - atan2(forward.x, forward.z), asin(pinhole.y) - asin(forward.y));
        float2 catEye = -0.42 * offset / halfFov;
        sum += escaped * Environment(pinhole, PixelInfo.y, catEye);
    }

    SceneOut o;
    // Alpha : rayon du flou en pixels, lu par GouttesFilterPS (moyenne des rayons tirés).
    o.Color = float4(sum / used, blurSum / used / PixelInfo.x);
    o.Velocity = 0.0;
    return o;
}

// La vitre et l'eau posée dessus : carte de hauteur, couche de la vitre.
#include "gouttes_layer.hlsli"
