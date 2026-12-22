// Benchmark MAUS, gouttes : la couche de la vitre, l'eau posée dessus vue de près. Inclus à la fin de gouttes_scene.hlsl (lointain
// précalculé, soleil, absorption du verre). La carte de hauteur (gouttes_glass.hlsli) est remplie à chaque état neuf du processeur ;
// huit rayons par pixel, issus du centre de la pupille, y sont suivis jusqu'à l'eau, réfractés (Snell-Descartes, Fresnel exact)
// et lus dans le lointain au flou du cône de la pupille ; sur le verre nu, le voile des gouttelettes trop fines diffuse le fond.
// Écrit pour MAUS.
#ifndef GOUTTES_LAYER_HLSLI
#define GOUTTES_LAYER_HLSLI

// À chaque état neuf du processeur : la hauteur d'eau sur la vitre, un texel tous les 25 microns.
float4 GouttesHeightPS(FullscreenOut input) : SV_Target
{
    float2 uv = GlassBox.xy + input.Position.xy * GlassTexels.z;
    return WaterOnGlass(uv);
}

// Puis la plus grande hauteur par tuile, bord d'un texel compris : la marche dans la carte part de là.
float4 GouttesTopPS(FullscreenOut input) : SV_Target
{
    int tile = (int)GlassTexels.w;
    int2 base = int2(input.Position.xy) * tile - 1;
    float top = 0.0;
    [loop]
    for (int j = 0; j < tile + 2; j++)
    {
        [loop]
        for (int i = 0; i < tile + 2; i++)
        {
            top = max(top, GlassHeight.Load(int3(base + int2(i, j), 0)));
        }
    }

    return top;
}

float2 GlassTexCoord(float2 uv)
{
    return (uv - GlassBox.xy) / GlassBox.zw;
}

float GlassWater(float2 uv)
{
    float2 c = GlassTexCoord(uv);
    return any(c < 0.0) || any(c > 1.0) ? 0.0 : GlassHeight.SampleLevel(LinearClamp, c, 0);
}

float GlassTopAt(float2 uv)
{
    float2 c = GlassTexCoord(uv);
    return any(c < 0.0) || any(c > 1.0) ? 0.0 : GlassTop.SampleLevel(PointClamp, c, 0);
}

static const float GlassWaterMax = 0.35;   // cm, plus haut que toute goutte

// Voile des gouttelettes trop fines (0 à 1), rangé sous le verre nu de la carte en hauteur négative infime.
float GlassFogAt(float2 uv)
{
    return saturate(-GlassWater(uv) / FogDepth);
}

// Part de la lumière qui traverse le voile le plus épais et qu'il diffuse (le reste passe droit) ; lobe d'une vingtaine de degrés,
// comme la déviation de gouttelettes de 20 à 40 degrés d'angle de contact.
static const float FogScatter = 0.2;

// Part de la lumière qui traverse une goutte et en ressort diffusée (reflets internes, poussière, ridules de la surface) : l'image
// renversée y perd un peu de contraste, la goutte garde sa couleur moyenne. Sans le soleil, qui en ferait un lait.
static const float DropGlow = 0.07;

// Aberration d'une calotte très courbée : l'image du fond s'étale d'autant plus que le rayon est dévié (bord de la goutte).
static const float DropAberration = 0.035;

// Rencontre d'un rayon et de l'eau posée sur la vitre : marche dans la carte depuis la plus grande hauteur de la tuile jusqu'au verre,
// puis trois sécantes. Rend false si le rayon manque la vitre ; h = 0 : verre nu.
bool HitGlassWater(float3 o, float3 d, out float t, out float2 uv, out float h)
{
    t = 0.0;
    uv = 0.0;
    h = 0.0;
    float3 local = PanelCoords(o);
    float zc = local.z;
    float dn = dot(d, PanelNormal());
    if (zc <= 0.0 || dn >= -1e-4)
    {
        return false;
    }

    float2 uvD = float2(d.x, dot(d, PanelSlope()));
    float tPlane = zc / -dn;
    float2 uvPlane = local.xy + uvD * tPlane;
    if (uvPlane.x < 0.0 || uvPlane.x > PanelSize.x || uvPlane.y < 0.0 || uvPlane.y > PanelSize.y)
    {
        return false;
    }

    t = tPlane;
    uv = uvPlane;
    float2 uvHigh = local.xy + uvD * ((zc - GlassWaterMax) / -dn);
    float top = max(max(GlassTopAt(uvPlane), GlassTopAt(uvHigh)), GlassTopAt(0.5 * (uvPlane + uvHigh)));
    if (top <= 1e-6)
    {
        return true;
    }

    float t0 = (zc - top) / -dn;
    float lateral = (tPlane - t0) * length(uvD);
    int steps = clamp((int)ceil(lateral / (1.2 * GlassTexels.z)), 1, 48);
    float dt = (tPlane - t0) / steps;
    float ta = t0;
    float fa = max(top - GlassWater(local.xy + uvD * t0), 0.0);
    [loop]
    for (int i = 1; i <= steps; i++)
    {
        float tb = t0 + dt * i;
        float fb = (zc + dn * tb) - GlassWater(local.xy + uvD * tb);
        if (fb <= 0.0)
        {
            [unroll]
            for (int k = 0; k < 3; k++)
            {
                float tm = ta + (tb - ta) * fa / max(fa - fb, 1e-9);
                float fm = (zc + dn * tm) - GlassWater(local.xy + uvD * tm);
                if (fm > 0.0)
                {
                    ta = tm;
                    fa = fm;
                }
                else
                {
                    tb = tm;
                    fb = fm;
                }
            }

            t = ta + (tb - ta) * fa / max(fa - fb, 1e-9);
            uv = local.xy + uvD * t;
            h = max(zc + dn * t, 0.0);
            return true;
        }

        ta = tb;
        fa = fb;
    }

    return true;
}

// Normale de l'eau en uv (différences centrées sur un texel) ; pente, laplacien et hauteur.
float3 GlassWaterNormal(float2 uv, out float2 slope, out float laplacian, out float height)
{
    float e = GlassTexels.z;
    height = GlassWater(uv);
    float east = GlassWater(uv + float2(e, 0.0));
    float west = GlassWater(uv - float2(e, 0.0));
    float north = GlassWater(uv + float2(0.0, e));
    float south = GlassWater(uv - float2(0.0, e));
    slope = float2(east - west, north - south) / (2.0 * e);
    laplacian = (east + west + north + south - 4.0 * height) / (e * e);
    return normalize(PanelNormal() - slope.x * float3(1.0, 0.0, 0.0) - slope.y * PanelSlope());
}

// Une lampe haut derrière le photographe, à gauche : chaque goutte en montre un petit reflet net sur son épaule, le seul éclat venu de
// l'avant ; elle éclaire aussi la poussière du verre, où les gouttes posent leur ombre et leur caustique. Placée hors de ce que le verre
// nu reflète dans le cadre (30 à 50 degrés de haut derrière la caméra), elle ne se lit pas comme un reflet dans la vitre.
static const float3 LampDirection = float3(-0.30, 0.87, -0.40);
static const float LampRadius = 0.012;
static const float3 LampLight = float3(1.0, 0.86, 0.7) * 0.12;

// Part de la lumière venue de l'avant que la poussière du verre renvoie vers la caméra (verre de fenêtre jamais lavé).
static const float FrontDust = 0.2;

// Ce que reçoit le verre sous l'eau en uv, de la lumière venue de l'avant : la goutte la concentre sous son milieu (caustique) et
// l'écarte de son bord (ombre), le tout décalé vers le bas comme la lumière qui tombe. Divergence du déplacement de la lumière par
// la réfraction (lentille mince) : concentration 1 / (1 + (1 - 1/n)(|grad h|² + h lap h)).
float FrontCaustic(float2 uv)
{
    float3 travel = -normalize(LampDirection);
    float ln = max(-dot(travel, PanelNormal()), 0.2);
    float2 lt = float2(travel.x, dot(travel, PanelSlope())) / ln;
    float2 b1 = uv - lt * GlassWater(uv);
    float2 b2 = uv - lt * GlassWater(b1);
    float2 slope;
    float laplacian;
    float height;
    GlassWaterNormal(b2, slope, laplacian, height);
    if (height <= 2e-6)
    {
        return 1.0;
    }

    float divergence = (1.0 - 1.0 / WaterIor) * (dot(slope, slope) + height * laplacian);
    return 1.0 / max(1.0 + divergence, 0.3);
}

// La lampe vue dans une direction r, disque convolué par le flou, énergie gardée.
float3 Lamp(float3 r, float blur)
{
    float re = sqrt(LampRadius * LampRadius + blur * blur);
    float angle = acos(saturate(dot(r, normalize(LampDirection))));
    float edge = max(PixelInfo.x, 0.15 * re);
    return LampLight / (PI * re * re) * saturate((re - angle) / edge + 0.5);
}

// Ce qu'on voit d'un côté de la vitre en regardant vers la caméra : le ciel côté photographe, à demi caché par lui et ce qui l'entoure
// (plus sombre et plus chaud que le ciel libre : sans cela, la lumière piégée dans les grosses gouttes du bas du cadre en ressortait
// bleu nuit), la lampe, et l'objectif en sombre au milieu (chaque goutte en montre un petit reflet noir).
float3 CameraSide(float3 r, float blur, float3 forward)
{
    float3 around = EnvLookup(r, blur) * float3(0.5, 0.42, 0.34);
    return (around + Lamp(r, blur)) * (1.0 - 0.85 * smoothstep(0.8, 0.95, dot(r, -forward)));
}

// La couche de la vitre : rgb = lumière venue de l'eau posée sur la vitre (pondérée par sa couverture) et du voile du verre,
// a = part du pixel couverte d'eau. Huit rayons par pixel issus du centre de la pupille : la profondeur de champ de la vitre est faite
// à la composition. Chaque goutte est une lentille d'eau : la lumière qui la traverse vient du fond, renversé ; le flou de ce qu'elle
// montre est celui du cône de la pupille (le même que celui du fond vu directement) plus l'étalement d'un pixel à travers la lentille,
// pris entre les rayons du pixel : l'image dans la goutte est nette et sans grain, quel que soit le grossissement.
float4 GouttesGlassPS(FullscreenOut input) : SV_Target
{
    float2 pixel = input.Position.xy;
    float3 forward = ViewAxis(float3(0.0, 0.0, -1.0));
    float3 pn = PanelNormal();
    float px = PixelInfo.x;
    static const float2 Offsets[8] =
    {
        float2(1.0, -3.0) / 16.0, float2(-1.0, 3.0) / 16.0, float2(5.0, 1.0) / 16.0, float2(-3.0, -5.0) / 16.0,
        float2(-5.0, 5.0) / 16.0, float2(-7.0, -1.0) / 16.0, float2(3.0, 7.0) / 16.0, float2(7.0, -7.0) / 16.0,
    };

    // Voile du verre, réglé une fois par pixel : poussière fine et traces sèches, allumées par l'arrière (surtout près du soleil) et
    // par le ciel côté caméra.
    float3 centre = ViewRayDirection(pixel * InvResolution);
    float cosS = dot(centre, SunDir);
    const float g = 0.72;
    float phase = (1.0 - g * g) / (4.0 * PI * pow(max(1.0 + g * g - 2.0 * g * cosS, 1e-4), 1.5));
    float3 veilBack = GlassLook.y * (SunIrradiance() * phase + 0.3 * EnvLookup(centre, 0.2));
    float3 lampOnGlass = LampLight * saturate(dot(normalize(LampDirection), pn));
    float3 veilFront = FrontDust / PI * (lampOnGlass + 0.5 * PI * EnvLookup(normalize(pn + float3(0.0, 0.8, 0.0)), 0.2));

    float3 exits[GlassSamples];
    float3 mirrors[GlassSamples];
    float4 coef[GlassSamples];    // x = Fresnel à l'entrée, y = transmission, z = couverture, w = cosinus de sortie (-1 : ressort côté caméra)
    float3 veil[GlassSamples];
    float bend[GlassSamples];     // déviation du rayon par l'eau (rad), ou voile des gouttelettes fines sur le verre nu
    float3 mean = 0.0;
    float3 meanMirror = 0.0;
    [unroll]
    for (int k = 0; k < GlassSamples; k++)
    {
        float2 offset = GlassSamples == 8 ? Offsets[k] : (k == 0 ? float2(-0.25, -0.25) : float2(0.25, 0.25));
        float3 d = ViewRayDirection((pixel + offset) * InvResolution);
        exits[k] = d;
        mirrors[k] = reflect(d, pn);
        coef[k] = 0.0;
        veil[k] = 0.0;
        bend[k] = 0.0;
        float t;
        float2 uv;
        float h;
        if (!HitGlassWater(CameraPos, d, t, uv, h))
        {
            continue;
        }

        float dust = 0.3 + 0.7 * saturate(0.5 + 0.9 * GradientNoise(float3(uv * 0.9, 11.0)) + 0.45 * GradientNoise(float3(uv * 4.3, 13.0)));
        float3 lit = dust * (veilBack + veilFront * FrontCaustic(uv));
        if (h <= 2e-6)
        {
            veil[k] = lit;
            bend[k] = GlassFogAt(uv);
            continue;
        }

        float2 slope;
        float laplacian;
        float height;
        float3 n = GlassWaterNormal(uv, slope, laplacian, height);
        float cosI = -dot(d, n);
        if (cosI < 0.02)
        {
            n = normalize(n + d * (0.02 - cosI));
            cosI = 0.02;
        }

        float f = FresnelDielectric(cosI, 1.0 / WaterIor);
        float3 inside = normalize(RefractRay(d, n, 1.0 / WaterIor));
        // Eau puis verre puis air, faces parallèles : la direction finale ne dépend que des indices extrêmes.
        float3 leave = RefractRay(inside, pn, WaterIor);
        float transmit;
        float cosOut;
        if (all(leave == 0.0))
        {
            // Réflexion totale sur la face arrière : la lumière ressort par l'autre flanc de la goutte, vers la caméra (bord sombre).
            float3 back = reflect(inside, pn);
            float3 flank = 2.0 * dot(n, pn) * pn - n;
            leave = RefractRay(back, -flank, WaterIor);
            transmit = all(leave == 0.0) ? 0.05 : (1.0 - f) * (1.0 - FresnelDielectric(max(dot(back, flank), 0.02), WaterIor));
            leave = all(leave == 0.0) ? reflect(back, -flank) : normalize(leave);
            cosOut = -1.0;
        }
        else
        {
            leave = normalize(leave);
            cosOut = max(-dot(leave, pn), 0.02);
            transmit = (1.0 - f) * (1.0 - FresnelDielectric(cosOut, 1.0 / GlassIor));
            mean += leave;
        }

        // Une eau qui ne dévie presque rien (film d'un sillon, sommet d'une grosse goutte) laisse voir le fond tracé tel quel.
        float cover = cosOut < 0.0 ? 1.0 : saturate(acos(saturate(dot(leave, d))) / 0.01);
        exits[k] = leave;
        mirrors[k] = reflect(d, n);
        meanMirror += mirrors[k];
        coef[k] = float4(f, transmit, cover, cosOut);
        veil[k] = lit * transmit;
        bend[k] = cosOut < 0.0 ? 0.0 : acos(saturate(dot(leave, d)));
    }

    // Étalement d'un pixel à travers la lentille : écart des rayons du pixel à leur moyenne.
    float spread = 0.0;
    float spreadMirror = 0.0;
    if (dot(meanMirror, meanMirror) > 0.0)
    {
        mean = dot(mean, mean) > 0.0 ? normalize(mean) : mean;
        meanMirror = normalize(meanMirror);
        [loop]
        for (int j = 0; j < GlassSamples; j++)
        {
            if (coef[j].z > 0.0)
            {
                spreadMirror = max(spreadMirror, acos(saturate(dot(mirrors[j], meanMirror))));
                if (coef[j].w > 0.0)
                {
                    spread = max(spread, acos(saturate(dot(exits[j], mean))));
                }
            }
        }
    }

    float blurBehind = sqrt(PixelInfo.y * PixelInfo.y + spread * spread + 2.25 * px * px);
    float blurFront = sqrt(PixelInfo.y * PixelInfo.y + spreadMirror * spreadMirror + 2.25 * px * px);

    // Lumière diffusée, une fois par pixel : dans les gouttes (autour de leur direction de sortie moyenne) et par le voile des
    // gouttelettes fines (lobe autour du rayon, élargi en hauteur par deux lectures : le ciel clair au-dessus nourrit le voile du bas).
    float fog = 0.0;
    float water = 0.0;
    [unroll]
    for (int w = 0; w < GlassSamples; w++)
    {
        fog += coef[w].z > 0.0 || coef[w].y > 0.0 ? 0.0 : bend[w];
        water += coef[w].z;
    }

    float3 glow = 0.0;
    [branch]
    if (water > 0.0 && dot(mean, mean) > 0.0)
    {
        glow = EnvBaked(mean, EnvBlur[5]);
    }

    float3 scattered = 0.0;
    [branch]
    if (fog > 0.0)
    {
        float3 lift = ViewAxis(float3(0.0, 1.0, 0.0)) * 0.22;
        scattered = 0.5 * EnvLookup(centre, EnvBlur[5]);
        scattered += 0.25 * (EnvLookup(normalize(centre + lift), EnvBlur[5]) + EnvLookup(normalize(centre - lift), EnvBlur[5]));
    }

    float4 sum = 0.0;
    [loop]
    for (int m = 0; m < GlassSamples; m++)
    {
        sum.rgb += veil[m];
        if (coef[m].z <= 0.0)
        {
            if (coef[m].y <= 0.0 && bend[m] > 0.0)
            {
                // Voile des gouttelettes fines sur le verre nu : une part de la lumière du fond est remplacée par sa diffusion.
                float s = FogScatter * bend[m];
                sum += float4(s * scattered, s);
            }

            continue;
        }

        float3 behind;
        if (coef[m].w < 0.0)
        {
            behind = CameraSide(exits[m], blurFront, forward);
        }
        else
        {
            float blur = sqrt(blurBehind * blurBehind + DropAberration * DropAberration * bend[m] * bend[m]);
            behind = lerp(EnvLookup(exits[m], blur), glow, DropGlow) * GlassAbsorption(coef[m].w);
        }

        float3 c = coef[m].x * CameraSide(mirrors[m], blurFront, forward) + coef[m].y * behind;
        c /= 1.0 + Luminance(c) / PixelInfo.z;
        sum += float4(coef[m].z * c, coef[m].z);
    }

    return sum / GlassSamples;
}

#endif
