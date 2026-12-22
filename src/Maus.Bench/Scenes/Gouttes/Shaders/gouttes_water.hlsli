// Benchmark MAUS, gouttes : la surface de l'eau et ce qui en jaillit. La grille vient de l'équation des ondes calculée par le
// processeur ; chaque impact y ajoute, à la carte, sa forme du moment : cratère, couronne à doigts, jet de Worthington, gouttelettes
// détachées (sphères en vol balistique). Les formes et les temps sont ceux de GouttesImpact en C#, qui en tire l'instant où la
// goutte du jet retombe. Fond du bassin éclairé par des caustiques calculées par le jacobien de la réfraction. Écrit pour MAUS.
#ifndef GOUTTES_WATER_HLSLI
#define GOUTTES_WATER_HLSLI

#include "gouttes_common.hlsli"

// Impacts retenus pour un segment de rayon (au plus MaxCandidates, les premiers trouvés).
#define MaxCandidates 6
static int Candidate[MaxCandidates];
static float4 CandidateRect[MaxCandidates];   // emprise (x, z bas ; x, z haut) de la forme posée sur l'eau, vide si aucune
static int CandidateCount;

// Flou déjà acquis par le rayon en cours (rad) quand une goutte floue de la vitre l'a dévié ; il s'étale à partir de la vitre, d'où
// part le segment. Le pas de la marche ne descend pas sous ce flou : un détail plus fin que lui ne se voit pas.
static float RayBlur;

static const float JetStart = 0.028;
static const float JetEnd = 0.11;
static const float JetDetach = 0.062;

float ImpactBig(float a)
{
    return smoothstep(0.07, 0.15, a);
}

float CraterRadius(float tau, float k, float big)
{
    return (0.25 + 0.3 * big) * k * (1.0 - exp(-tau / 0.004)) + 0.02;
}

float CrownHeight(float tau, float k, float big)
{
    return 0.6 * k * big * pow(sin(PI * saturate(tau / 0.032)), 0.8);
}

float CrownRadius(float tau, float k, float big)
{
    return CraterRadius(tau, k, big) * 1.02 + 0.22 * k * saturate(tau / 0.03);
}

float JetHeight(float tau, float k, float big)
{
    float s = saturate((tau - JetStart) / (JetEnd - JetStart));
    return (0.18 + 0.8 * big) * k * pow(sin(PI * s), 0.7);
}

float JetRadius(float k, float big)
{
    return (0.035 + 0.035 * big) * k + 0.012;
}

// Hauteur de la forme d'un impact au point (dx, dz) du centre, à l'instant tau après l'impact (s physiques).
float ImpactHeight(float4 i0, float4 i1, float2 xz, float time)
{
    float tau = time - i0.w;
    if (tau <= 0.0 || tau > JetEnd || i1.y > 0.5)
    {
        return 0.0;
    }

    float a = i1.x;
    float k = a / 0.15;
    float big = ImpactBig(a);
    float2 delta = xz - i0.xz;
    float r = length(delta);

    // Cratère : creux qui s'ouvre puis se referme, bourrelet au bord.
    float rc = CraterRadius(tau, k, big);
    float depth = 0.42 * k * smoothstep(0.0, 0.003, tau) * (1.0 - smoothstep(0.012, 0.034, tau));
    float x = r / rc;
    float h = x < 1.0 ? -depth * (1.0 - x * x) * (1.0 - x * x) : 0.0;
    h += 0.18 * depth * exp(-((x - 1.05) * (x - 1.05)) * 18.0);

    // Couronne : paroi mince à doigts, plus large en haut ; les doigts poussent après la première milliseconde.
    float hc = CrownHeight(tau, k, big);
    if (hc > 1e-4)
    {
        float rr = CrownRadius(tau, k, big);
        float w = 0.014 * k + 0.008;
        float across = (r - rr) / w;
        if (abs(across) < 1.0)
        {
            float angle = atan2(delta.y, delta.x);
            float count = floor(12.0 + 10.0 * i1.z);
            float fingers = pow(saturate(0.5 + 0.5 * cos(count * angle + i1.z * 40.0)), 8.0);
            float wobble = 0.08 * sin(3.0 * angle + i1.z * 17.0);
            float top = hc * (0.8 + wobble + 0.35 * fingers * smoothstep(0.004, 0.012, tau));
            h = max(h, top * sqrt(1.0 - across * across));
        }
    }

    // Jet de Worthington : colonne au centre, quand le cratère s'est refermé.
    float hj = JetHeight(tau, k, big);
    if (hj > 1e-4)
    {
        float rj = JetRadius(k, big) * (1.0 + 0.6 * saturate((tau - JetDetach) / 0.03));
        // Colonne au bout arrondi, évasée à sa base.
        float top = max(hj - rj, 0.0);
        float column = r < rj ? top + sqrt(max(rj * rj - r * r, 0.0)) * min(hj / rj, 1.0) : top * pow(saturate((2.2 * rj - r) / (1.2 * rj)), 2.0) * 0.55;
        float mound = 0.07 * hj * exp(-(r * r) / (6.0 * rj * rj));
        h = max(h, column) + mound;
    }

    return h;
}

// Boîte qui contient la forme d'un impact (pas les gouttelettes en vol).
void ImpactBox(float4 i0, float4 i1, float time, out float3 lo, out float3 hi)
{
    float tau = time - i0.w;
    float k = i1.x / 0.15;
    float big = ImpactBig(i1.x);
    float reach = CrownRadius(max(tau, 0.0), k, big) + 0.03 * k + 0.12;
    float top = max(CrownHeight(max(tau, 0.0), k, big) * 1.3, JetHeight(tau, k, big) * 1.25) + 0.06;
    lo = float3(i0.x - reach, -0.5 * k - 0.06, i0.z - reach);
    hi = float3(i0.x + reach, top, i0.z + reach);
}

// Gouttelettes d'un impact : 0 = la goutte qui tombe, 1 = la goutte du jet, 2 à 7 = les éclats de la couronne. w = rayon (0 si absente).
float4 ImpactSphere(float4 i0, float4 i1, int n, float time)
{
    float tau = time - i0.w;
    float a = i1.x;
    float k = a / 0.15;
    float big = ImpactBig(a);
    if (n == 0)
    {
        if (tau >= 0.0 || tau < -0.04)
        {
            return 0.0;
        }

        // Chute : sur la vitre, le long de la verticale jusqu'au point touché ; un peu aplatie, rendue ronde.
        return float4(i0.xyz + float3(0.0, a - i1.w * tau, 0.0), a);
    }

    if (i1.y > 0.5)
    {
        // Sur la vitre : seule la chute se dessine, la goutte posée est celle du processeur.
        return 0.0;
    }

    if (n == 1)
    {
        if (big < 0.3 || tau < JetDetach)
        {
            return 0.0;
        }

        float s = (JetDetach - JetStart) / (JetEnd - JetStart);
        float hd = (0.18 + 0.8 * big) * k * pow(sin(PI * s), 0.7);
        float rd = 1.15 * JetRadius(k, big);
        float v0 = 12.0 + 28.0 * big * k;
        float dt = tau - JetDetach;
        float y = hd + 0.6 * rd + v0 * dt - 0.5 * Gravity * dt * dt;
        return y < -rd ? 0.0 : float4(i0.x, y, i0.z, rd);
    }

    if (big < 0.4)
    {
        return 0.0;
    }

    float h = HashSeed(i1.z, n);
    float detach = 0.009 + 0.004 * h;
    if (tau < detach)
    {
        return 0.0;
    }

    float angle = TAU * (n - 2 + HashSeed(i1.z, n + 11)) / 6.0;
    float start = CrownRadius(detach, k, big);
    float outward = 18.0 * k + 6.0;
    float upward = (28.0 * k + 10.0) * (0.7 + 0.6 * HashSeed(i1.z, n + 23));
    float dt = tau - detach;
    float rs = (0.018 + 0.02 * HashSeed(i1.z, n + 31)) * k;
    float radius = start + outward * dt;
    float y = CrownHeight(detach, k, big) * 1.05 + upward * dt - 0.5 * Gravity * dt * dt;
    return y < -rs ? 0.0 : float4(i0.x + cos(angle) * radius, y, i0.z + sin(angle) * radius, rs);
}

// Boîte des gouttelettes d'un impact ; rend 0 quand il n'en a aucune en vol (petites gouttes, ou toutes retombées).
float SprayBox(float4 i0, float4 i1, float time, out float3 lo, out float3 hi)
{
    float tau = time - i0.w;
    float a = i1.x;
    float k = a / 0.15;
    float big = ImpactBig(a);
    if (tau < 0.0)
    {
        float3 c = i0.xyz + float3(0.0, a - i1.w * tau, 0.0);
        lo = c - a * 1.05;
        hi = c + a * 1.05;
        return tau > -0.04 ? 1.0 : 0.0;
    }

    lo = i0.xyz;
    hi = i0.xyz;
    if (big < 0.3 || i1.y > 0.5)
    {
        return 0.0;
    }

    // Goutte du jet : montée puis chute au-dessus du centre.
    float v0 = 12.0 + 28.0 * big * k;
    float rd = 1.15 * JetRadius(k, big);
    float top = (0.18 + 0.8 * big) * k + 0.6 * rd + v0 * v0 / (2.0 * Gravity) + rd;
    float reach = rd + 0.02;
    float alive = tau < JetDetach + 2.0 * v0 / Gravity + 0.12 ? 1.0 : 0.0;
    if (big >= 0.4 && tau < 0.16)
    {
        // Éclats de la couronne : vers l'extérieur et vers le haut, puis retombés.
        float upward = (28.0 * k + 10.0) * 1.3;
        reach = max(reach, CrownRadius(0.013, k, big) + (18.0 * k + 6.0) * max(tau - 0.009, 0.0) + 0.04 * k + 0.02);
        top = max(top, CrownHeight(0.013, k, big) * 1.05 + upward * upward / (2.0 * Gravity) + 0.04 * k);
        alive = 1.0;
    }

    lo = float3(i0.x - reach, -0.1, i0.z - reach);
    hi = float3(i0.x + reach, top, i0.z + reach);
    return alive;
}

// Boîtes des impacts pour toute la pose, préparées une fois par image (GouttesBoxesPS) : gouttelettes (0, 1), forme (2, 3).
Texture2D<float4> ImpactBoxes : register(t11);

// Impacts dont la forme ou les gouttelettes croisent le segment [0, tMax] du rayon.
void GatherImpacts(float3 o, float3 d, float tMax)
{
    CandidateCount = 0;
    float3 invD = 1.0 / (abs(d) > 1e-6 ? d : 1e-6);
    int count = (int)GridRange.w;
    [loop]
    for (int i = 0; i < count && CandidateCount < MaxCandidates; i++)
    {
        float4 lo = ImpactBoxes.Load(int3(4 * i, 0, 0));
        if (lo.w < 0.5)
        {
            continue;
        }

        float3 hi = ImpactBoxes.Load(int3(4 * i + 1, 0, 0)).xyz;
        float2 span = BoxHit(o, invD, lo.xyz, hi);
        if (span.x <= span.y && span.y > 0.0 && span.x < tMax)
        {
            float4 flo = ImpactBoxes.Load(int3(4 * i + 2, 0, 0));
            float4 fhi = ImpactBoxes.Load(int3(4 * i + 3, 0, 0));
            CandidateRect[CandidateCount] = flo.w > 0.5 ? float4(flo.xz, fhi.xz) : float4(1.0, 1.0, -1.0, -1.0) * NoHit;
            Candidate[CandidateCount++] = i;
        }
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Grille d'eau et houle lointaine.
// ---------------------------------------------------------------------------------------------------------------

float2 GridUv(float2 xz)
{
    return (xz - Grid.xy) / Grid.z;
}

// Fondu vers l'eau lointaine sur le bord de la grille.
float GridWeight(float2 uv)
{
    float2 e = min(uv, 1.0 - uv);
    return smoothstep(0.0, 0.04, min(e.x, e.y));
}

// Rides lointaines : hauteur (x) et pente (yz), quelques ondes de brise.
float3 FarRipples(float2 xz, float time)
{
    float t = time * 0.6;
    float3 sum = 0.0;
    float2 dirs[3] = { float2(0.8, 0.6), float2(-0.5, 0.86), float2(0.2, -0.98) };
    float freq[3] = { 1.7, 2.9, 4.6 };
    float amp[3] = { 0.0016, 0.0009, 0.0005 };
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        float phase = dot(xz, dirs[i]) * freq[i] + t * (1.5 + i);
        float s, c;
        sincos(phase, s, c);
        sum.x += amp[i] * s;
        sum.yz += amp[i] * freq[i] * c * dirs[i];
    }

    return sum;
}

float GridHeight(float2 xz, float time)
{
    float2 uv = GridUv(xz);
    float w = GridWeight(uv);
    float grid = WaterA.SampleLevel(LinearClamp, uv, 0).x;
    // Les rides lointaines ne servent qu'au bord et au-delà de la grille.
    return w >= 1.0 ? grid : lerp(FarRipples(xz, time).x, grid, w);
}

// Hauteur, et distance horizontale sûre aux formes minces (paroi de couronne, colonne du jet) que la hauteur seule ne borne pas ;
// pente à admettre (cratère).
float SurfaceHeightBound(float3 p, float time, out float bound, out float slope)
{
    float h = GridHeight(p.xz, time);
    bound = NoHit;
    slope = 0.3;
    [loop]
    for (int c = 0; c < CandidateCount; c++)
    {
        float4 rect = CandidateRect[c];
        if (any(p.xz < rect.xy) || any(p.xz > rect.zw))
        {
            continue;
        }

        int i = Candidate[c];
        float4 i0 = Impacts[2 * i];
        float4 i1 = Impacts[2 * i + 1];
        float tau = time - i0.w;
        if (tau <= 0.0 || tau > JetEnd || i1.y > 0.5)
        {
            continue;
        }

        h += ImpactHeight(i0, i1, p.xz, time);
        float k = i1.x / 0.15;
        float big = ImpactBig(i1.x);
        float r = length(p.xz - i0.xz);
        if (r < 1.4 * CraterRadius(tau, k, big))
        {
            slope = 1.5;
        }

        float hc = CrownHeight(tau, k, big);
        if (hc > 1e-4 && p.y < 1.5 * hc)
        {
            float w = 0.014 * k + 0.008;
            bound = min(bound, max(abs(r - CrownRadius(tau, k, big)) - w, 0.0));
        }

        float hj = JetHeight(tau, k, big);
        if (hj > 1e-4 && p.y < hj + 0.01)
        {
            bound = min(bound, max(r - 2.6 * JetRadius(k, big), 0.0));
        }
    }

    return h;
}

float SurfaceHeight(float2 xz, float time)
{
    float h = GridHeight(xz, time);
    [loop]
    for (int c = 0; c < CandidateCount; c++)
    {
        float4 rect = CandidateRect[c];
        if (any(xz < rect.xy) || any(xz > rect.zw))
        {
            continue;
        }

        int i = Candidate[c];
        h += ImpactHeight(Impacts[2 * i], Impacts[2 * i + 1], xz, time);
    }

    return h;
}

// Normale de la surface : pente de la grille lue telle quelle, celle des impacts par différences.
float3 SurfaceNormal(float2 xz, float time)
{
    float2 uv = GridUv(xz);
    float w = GridWeight(uv);
    float2 slope = WaterA.SampleLevel(LinearClamp, uv, 0).yz;
    if (w < 1.0)
    {
        slope = lerp(FarRipples(xz, time).yz, slope, w);
    }

    const float e = 0.0025;
    [loop]
    for (int c = 0; c < CandidateCount; c++)
    {
        float4 rect = CandidateRect[c];
        if (any(xz < rect.xy - e) || any(xz > rect.zw + e))
        {
            continue;
        }

        int i = Candidate[c];
        float4 i0 = Impacts[2 * i];
        float4 i1 = Impacts[2 * i + 1];
        float hx = ImpactHeight(i0, i1, xz + float2(e, 0.0), time) - ImpactHeight(i0, i1, xz - float2(e, 0.0), time);
        float hz = ImpactHeight(i0, i1, xz + float2(0.0, e), time) - ImpactHeight(i0, i1, xz - float2(0.0, e), time);
        slope += float2(hx, hz) / (2.0 * e);
    }

    return normalize(float3(-slope.x, 1.0, -slope.y));
}

// Première rencontre du rayon avec la surface, par le dessus (above = true) ou par le dessous. Rend NoHit si aucune avant tMax.
// La surface ne peut se trouver que dans la tranche de la grille ou dans la boîte d'un impact retenu : hors de là, saut au début
// de la suivante. Dedans, avance prudente : bornée par l'écart en hauteur (pente admise) et par la distance aux parois minces.
float MarchSurface(float3 o, float3 d, float tMax, float time, bool above)
{
    float3 invD = 1.0 / (abs(d) > 1e-6 ? d : 1e-6);
    float side = above ? 1.0 : -1.0;
    float2 slab = float2(-NoHit, NoHit);
    float lo = GridRange.x - 0.004;
    float hi = GridRange.y + 0.004;
    if (abs(d.y) > 1e-6)
    {
        float a = (hi - o.y) * invD.y;
        float b = (lo - o.y) * invD.y;
        slab = float2(min(a, b), max(a, b));
    }
    else if (o.y < lo || o.y > hi)
    {
        slab = float2(NoHit, -NoHit);
    }

    float2 boxes[MaxCandidates];
    [unroll]
    for (int c = 0; c < MaxCandidates; c++)
    {
        boxes[c] = float2(NoHit, -NoHit);
        if (c < CandidateCount)
        {
            int i = Candidate[c];
            float4 blo = ImpactBoxes.Load(int3(4 * i + 2, 0, 0));
            float4 bhi = ImpactBoxes.Load(int3(4 * i + 3, 0, 0));
            boxes[c] = blo.w > 0.5 ? BoxHit(o, invD, blo.xyz, bhi.xyz) : float2(NoHit, -NoHit);
        }
    }

    float flat = max(length(d.xz), 1e-3);
    float t = 1e-3;
    float prev = t;
    int budget = (int)Clock.z;
    [loop]
    while (budget > 0 && t < tMax)
    {
        bool inside = t >= slab.x && t <= slab.y;
        float nextStart = t >= slab.x ? NoHit : slab.x;
        [unroll]
        for (int c = 0; c < MaxCandidates; c++)
        {
            inside = inside || (t >= boxes[c].x && t <= boxes[c].y);
            nextStart = boxes[c].x > t && boxes[c].x <= boxes[c].y ? min(nextStart, boxes[c].x) : nextStart;
        }

        if (!inside)
        {
            if (nextStart >= tMax)
            {
                return NoHit;
            }

            t = nextStart;
            prev = t;
            continue;
        }

        budget--;
        float3 p = o + d * t;
        float bound;
        float slope;
        float gap = side * (p.y - SurfaceHeightBound(p, time, bound, slope));
        if (gap < 0.0)
        {
            // Affinage par dichotomie entre le dernier pas libre et celui-ci.
            float a = prev;
            float b = t;
            [loop]
            for (int k = 0; k < 6; k++)
            {
                float m = 0.5 * (a + b);
                float3 q = o + d * m;
                if (side * (q.y - SurfaceHeight(q.xz, time)) < 0.0)
                {
                    b = m;
                }
                else
                {
                    a = m;
                }
            }

            return b;
        }

        prev = t;
        // Pas au moins d'un pixel, et d'une part du flou de l'objectif à cette distance : loin du plan net, le détail ne se voit pas.
        float coc = Lens.y * abs(1.0 / max(t, 0.05) - 1.0 / Lens.x);
        float least = max(0.003, t * max(max(1.5 * PixelInfo.x, 0.35 * coc), 0.5 * RayBlur));
        float advance = min(max(min(gap / (abs(d.y) + slope), bound / flat), least), 0.6);
        float2 uv = GridUv(p.xz);
        if (bound >= NoHit && (any(uv < 0.0) || any(uv > 1.0)))
        {
            // Hors de la grille, l'eau ne s'écarte du plan que de quelques centièmes de millimètre.
            advance = max(advance, (gap - 0.005) / max(abs(d.y), 1e-3));
        }

        t = nextStart < NoHit ? min(t + advance, max(nextStart, t + least)) : t + advance;
    }

    return NoHit;
}

// ---------------------------------------------------------------------------------------------------------------
// Fond du bassin : galets sombres et mouillés, caustiques du soleil.
// ---------------------------------------------------------------------------------------------------------------

float3 BottomAlbedo(float2 xz, out float3 normal)
{
    float3 big = Cellular2(xz * 1.25);
    float3 small = Cellular2(xz * 4.1 + 7.3);
    float stone = smoothstep(0.02, 0.12, big.y - big.x);
    float3 tone = Hash33(float3(floor(xz * 1.25), 5.0));
    float3 rock = lerp(float3(0.05, 0.045, 0.04), float3(0.15, 0.12, 0.09), tone.x) * (0.8 + 0.4 * tone.y);
    float3 silt = float3(0.085, 0.07, 0.05) * (0.85 + 0.3 * smoothstep(0.0, 0.2, small.y - small.x));
    // Galets bombés : la normale penche vers le bord de la cellule.
    float2 toward = Cellular2Offset(xz * 1.25);
    float bulge = stone * 0.9;
    normal = normalize(float3(toward.x * bulge, 1.0, toward.y * bulge));
    return lerp(silt, rock, stone);
}

// Éclairement du soleil au fond : transmission de Fresnel, jacobien de la réfraction (1 / |det J|), J = I − κ D H.
float CausticGain(float3 bottom, float depth, float3 sunInWater)
{
    float lift = depth / max(sunInWater.y, 0.2);
    float2 surface = bottom.xz + sunInWater.xz * lift;
    float2 uv = GridUv(surface);
    float w = GridWeight(uv);
    if (w <= 0.0)
    {
        return 1.0;
    }

    float3 hess = WaterB.SampleLevel(LinearClamp, uv, 0).xyz * w;
    float kappa = (1.0 - 1.0 / WaterIor) * lift;
    float det = (1.0 - kappa * hess.x) * (1.0 - kappa * hess.y) - kappa * kappa * hess.z * hess.z;
    // Au voisinage d'une singularité (le fond est sur une caustique), la gerbe est bornée par la taille du soleil et par le flou.
    return min(1.0 / max(abs(det), 0.12), 8.0) * lerp(1.0, 0.85, saturate(-det));
}

#endif
