// Benchmark MAUS, gouttes : le lointain, vu à l'infini. Ciel de fin de journée, soleil bas, rive sombre et lumières lointaines.
// Le flou de l'objectif y est calculé exactement plutôt que tiré : une lumière ponctuelle à l'infini devient un disque dont le rayon
// angulaire est celui du cercle de confusion (pupille / distance de mise au point). Bord légèrement plus clair (aberration sphérique
// résiduelle) et disque rogné vers les bords du cadre (vignetage mécanique, « œil de chat »). Écrit pour MAUS.
#ifndef GOUTTES_SKY_HLSLI
#define GOUTTES_SKY_HLSLI

#include "gouttes_common.hlsli"

static const float LightCell = 0.075;   // rad, plus grand que deux flous au plus

// Le disque du soleil n'entre pas dans le lointain précalculé (SunInBake = 0 pendant la cuisson) : un disque très vif lu entre deux
// flous voisins devient deux disques superposés, d'où des paliers concentriques. Il est ajouté exactement, au flou demandé.
static float SunInBake = 1.0;

float ShoreTop(float az, float blur)
{
    // Rive lointaine : collines basses et masses d'arbres, plus basse sur les côtés. Le flou efface d'abord les détails fins
    // (convolution approchée : chaque échelle s'éteint quand le flou dépasse sa largeur), sinon le bord ferait des marches.
    float hills = 0.55 + 0.45 * (GradientNoise(float3(az * 3.1, 1.7, 0.0)) + 0.5);
    float fine = 1.0 - smoothstep(0.001, 0.006, blur);
    float middle = 1.0 - smoothstep(0.004, 0.025, blur);
    float trees = lerp(0.12, saturate(GradientNoise(float3(az * 37.0, 4.2, 0.0)) * 1.6 + 0.4) * 0.35, middle) + saturate(GradientNoise(float3(az * 113.0, 9.1, 0.0))) * 0.18 * fine;
    return Sky.w * (hills + trees) * (1.0 - 0.5 * smoothstep(0.9, 1.6, abs(az)));
}

// Une lumière par case (azimut, hauteur), présente ou non : lampes, fenêtres, guirlandes de l'autre rive.
float3 DistantLights(float az, float el, float blur, float2 catEye)
{
    float r = blur;
    float edge = max(PixelInfo.x, 0.07 * r);
    float2 p = float2(az, el + 0.01) / LightCell;
    float2 cell = floor(p);
    float3 sum = 0.0;
    [loop]
    for (int j = -1; j <= 1; j++)
    {
        float row = cell.y + j;
        if (row < 0.0 || row > 2.0)
        {
            continue;
        }

        float density = row < 0.5 ? 0.9 : (row < 1.5 ? 0.55 : 0.22);
        [loop]
        for (int i = -1; i <= 1; i++)
        {
            float2 c = cell + float2(i, j);
            float3 h = Hash33(float3(c, 17.0));
            if (h.x > density)
            {
                continue;
            }

            float2 centre = (c + 0.15 + 0.7 * h.yz) * LightCell - float2(0.0, 0.01);
            float shore = ShoreTop(centre.x, 0.0);
            // Rangée basse : sur la rive. Plus haut : guirlandes et lampadaires, plus rares.
            if (row < 0.5)
            {
                centre.y = min(centre.y, shore * (0.2 + 0.7 * h.z));
            }

            float2 delta = float2(az, el) - centre;
            float dist = length(delta);
            if (dist > r + 2.0 * edge)
            {
                continue;
            }

            float cover = saturate((r - dist) / edge + 0.5);
            if (any(catEye != 0.0))
            {
                cover *= saturate((r - length(delta - catEye * r)) / edge + 0.5);
            }

            float rim = 1.0 + 0.4 * smoothstep(0.5 * r, r, dist);
            float3 h2 = Hash33(float3(c, 41.0));
            float3 tint = h2.x < 0.7 ? float3(1.0, 0.76, 0.48) : (h2.x < 0.85 ? float3(1.0, 0.52, 0.18) : (h2.x < 0.93 ? float3(0.35, 0.85, 1.0) : float3(1.0, 0.32, 0.62)));
            float energy = 0.005 * Sky.z * exp2(h2.y * 3.5 - 1.5) * (row < 0.5 ? 1.0 : 0.6);
            sum += tint * energy * cover * rim / (PI * r * r);
        }
    }

    return sum;
}

// Soleil : disque convolué par le flou (rad), énergie gardée.
float3 SunDisc(float toSun, float blur)
{
    float angle = acos(clamp(toSun, -1.0, 1.0));
    float rs = SunLight.w;
    float re = sqrt(rs * rs + blur * blur);
    float sunEdge = max(PixelInfo.x, 0.08 * re);
    return SunLight.rgb * (rs * rs / (re * re)) * saturate((re - angle) / sunEdge + 0.5);
}

// Le soleil seul, rive comprise, pour une direction lue dans le lointain précalculé ; sous l'horizon, son reflet de Fresnel sur l'eau.
float3 SunOnly(float3 d, float blur)
{
    float f = 1.0;
    if (d.y < 0.0)
    {
        f = FresnelDielectric(-d.y, 1.0 / WaterIor);
        d.y = -d.y;
    }

    float toSun = dot(d, SunDir);
    float reach = sqrt(SunLight.w * SunLight.w + blur * blur) + max(PixelInfo.x, 0.1 * blur);
    [branch]
    if (toSun < cos(min(reach, 1.5)))
    {
        return 0.0;
    }

    float el = asin(clamp(d.y, -1.0, 1.0));
    float land = saturate((ShoreTop(atan2(d.x, d.z), blur) - el) / (2.0 * max(blur, PixelInfo.x)) + 0.5);
    return f * (1.0 - land) * SunDisc(toSun, blur);
}

float3 SkyAbove(float3 d, float blur, float2 catEye)
{
    float el = asin(clamp(d.y, -1.0, 1.0));
    float az = atan2(d.x, d.z);
    float toSun = dot(d, SunDir);
    float sunward = saturate(0.5 + 0.5 * dot(normalize(float2(d.x, d.z) + 1e-5), normalize(SunDir.xz)));

    // Dégradé : bas chaud du côté du soleil, rose éteint ailleurs, haut bleu sombre.
    float3 horizon = lerp(float3(0.46, 0.30, 0.24), float3(1.25, 0.62, 0.30), sunward * sunward);
    // Le dégradé descend lentement (puissance 1,5 de la hauteur) : jusqu'à 25 degrés le ciel reste clair et chaud, c'est lui que les
    // gouttes de la vitre renversent ; une montée plus rapide les rendait grises, comme de l'argent.
    float3 zenith = float3(0.16, 0.15, 0.24);
    float up = saturate(el / 1.1);
    float3 sky = lerp(horizon, zenith, up * sqrt(up)) * Sky.x;
    sky += Sky.y * float3(1.0, 0.55, 0.25) * (0.35 * pow(saturate(toSun), 8.0) + 1.6 * pow(saturate(toSun), 90.0));

    sky += SunInBake * SunDisc(toSun, blur);

    // Rive sombre, son bord flou comme le reste ; elle cache le bas du ciel et le bas du soleil.
    float top = ShoreTop(az, blur);
    float soft = max(blur, PixelInfo.x);
    float land = saturate((top - el) / (2.0 * soft) + 0.5);
    float3 shore = float3(0.010, 0.009, 0.011) + 0.02 * float3(1.0, 0.6, 0.35) * pow(saturate(toSun), 30.0);
    float3 color = lerp(sky, shore, land);
    return color + DistantLights(az, el, blur, catEye);
}

// Tout le lointain : au-dessous de l'horizon, l'eau loin de la grille, en miroir de Fresnel légèrement rideé.
float3 Environment(float3 d, float blur, float2 catEye)
{
    if (d.y >= 0.0)
    {
        return SkyAbove(d, blur, catEye);
    }

    float cosI = -d.y;
    float f = FresnelDielectric(cosI, 1.0 / WaterIor);
    float3 r = float3(d.x, max(-d.y, 0.0), d.z);
    return f * SkyAbove(r, blur, float2(catEye.x, -catEye.y)) + (1.0 - f) * float3(0.012, 0.008, 0.005);
}

#endif
