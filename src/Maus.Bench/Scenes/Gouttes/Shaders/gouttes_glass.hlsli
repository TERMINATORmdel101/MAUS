// Benchmark MAUS, gouttes : la vitre inclinée et l'eau posée dessus, vue comme une carte de hauteur d'eau. Une passe par état neuf du processeur la
// remplit (GouttesHeightPS) : gouttes du processeur (GouttesGlass : croissance, fusions, glissades) en calottes de sphère au contour
// accroché et au pied arrondi, plus épaisses vers le bas, avec une queue quand elles glissent ; brume de gouttelettes de 0,04 à 0,3 mm
// tirée ici en deux échelles, inégale, et voile des plus fines (rangé sous le verre nu en hauteur négative infime) ; balayés là où une
// goutte a glissé et absents autour des grosses gouttes qui les ont bus. La couche de la vitre (GouttesGlassPS, gouttes_layer.hlsli)
// suit chaque rayon dans cette carte. Écrit pour MAUS.
#ifndef GOUTTES_GLASS_HLSLI
#define GOUTTES_GLASS_HLSLI

#include "gouttes_common.hlsli"

// Portée d'une goutte en rayons de contact (cerne sans brume compris) : les mêmes valeurs que GouttesGlass.ReachResting et ReachSliding.
static const float ReachResting = 2.0;
static const float ReachSliding = 3.7;

// Verre nu, pour la passe du fond : distance du rayon au plan de la vitre, NoHit hors du verre. L'eau posée dessus est dans la couche de
// la vitre, composée par-dessus (gouttes_filter.hlsl).
float FlatGlass(float3 o, float3 d, float tMax)
{
    float t = PanelPlane(o, d);
    if (t > tMax)
    {
        return NoHit;
    }

    float3 q = PanelCoords(o + d * t);
    return q.x < 0.0 || q.x > PanelSize.x || q.y < 0.0 || q.y > PanelSize.y ? NoHit : t;
}

uint CellOf(float2 uv)
{
    int2 c = int2(floor(uv / PanelSize.z));
    int2 size = int2(PanelSize.w, PanelGrid.x);
    if (any(c < 0) || any(c >= size))
    {
        return 0xFFFFFFFFu;
    }

    return (uint)(c.y * size.x + c.x);
}

// Masque de la vitre, un mot par texel : brume balayée (x) et film du sillon (y), lissés.
float2 WipeAt(float2 uv)
{
    float2 p = uv / Mist.y - 0.5;
    int2 size = int2(PanelGrid.w, Mist.x);
    int2 i = int2(floor(p));
    float2 f = p - i;
    float2 v[4];
    [unroll]
    for (int k = 0; k < 4; k++)
    {
        int2 c = clamp(i + int2(k & 1, k >> 1), 0, size - 1);
        uint word = WipeMask[(uint)(c.y * size.x + c.x)];
        v[k] = float2(f16tof32(word & 0xFFFFu), f16tof32(word >> 16));
    }

    return lerp(lerp(v[0], v[1], f.x), lerp(v[2], v[3], f.x), f.y);
}

// Calotte de sphère d'angle de contact theta, rayon de contact 1 : hauteur à la distance relative rho du centre (0 à 1).
float CapProfile(float rho, float sinT, float cosT)
{
    float s = rho * sinT;
    return (sqrt(max(1.0 - s * s, 0.0)) - cosT) / sinT;
}

// Une goutte du processeur, en (u, v) : hauteur d'eau (cm). halo reçoit la proximité de son bord (1 dessus, 0 au-delà du cerne).
float DropHeight(uint index, float2 uv, inout float halo)
{
    float4 d0 = Drops[2 * index];
    float4 d1 = Drops[2 * index + 1];
    float a = d0.z;
    float2 q = uv - d0.xy;
    float reach = a * (d1.x > 0.5 ? ReachSliding : ReachResting);
    if (dot(q, q) > reach * reach)
    {
        return 0.0;
    }

    // Repère de la goutte : x vers où elle va (vers le bas au repos), y en travers.
    float sm, cm;
    sincos(d1.y, sm, cm);
    float x = q.x * cm + q.y * sm;
    float y = -q.x * sm + q.y * cm;
    float slide = d1.x > 0.5 ? saturate(d1.w / 2.5) : 0.0;
    // Le poids tire les grosses vers le bas (bord avant plus loin) ; une goutte qui glisse s'amincit et traîne une queue.
    float sag = 0.2 * saturate((a - 0.04) / 0.16);
    float front = 1.0 + 0.4 * sag + 0.08 * slide;
    float rear = 1.0 - 0.15 * sag + 0.45 * slide;
    float ax = a * lerp(rear, front, smoothstep(-0.8 * a, 0.8 * a, x));
    float ay = a * (1.0 - 0.12 * slide);
    float rhoRaw = length(float2(x / ax, y / ay));
    float big = saturate(a / 0.25);
    float irregular = (0.02 + 0.11 * big) * (1.0 - 0.5 * slide);
    float jagged = (0.012 + 0.045 * big) * (1.0 - 0.4 * slide);
    if (rhoRaw > 1.45 * (1.0 + irregular + jagged))
    {
        return 0.0;
    }

    // Ligne de contact accrochée aux défauts du verre : quelques harmoniques tirées par goutte, plus marquées sur les grosses, et des
    // crans plus fins (bruit lu sur un cercle, donc sans raccord) là où la ligne a buté sur une poussière ou une trace.
    float seed = d1.z;
    float psi = atan2(y, x);
    float2 ring = float2(cos(psi), sin(psi));
    float wobble = 1.0 + irregular * (0.55 * cos(2.0 * psi + TAU * HashSeed(seed, 1u)) + 0.35 * cos(3.0 * psi + TAU * HashSeed(seed, 2u))
        + 0.18 * cos(5.0 * psi + TAU * HashSeed(seed, 3u)))
        + jagged * (GradientNoise(float3(ring * 2.3, 37.0 * seed)) + 0.45 * GradientNoise(float3(ring * 6.1, 53.0 * seed + 9.0)));
    float rho = rhoRaw / wobble;
    halo = max(halo, 1.0 - smoothstep(1.0, 1.4, rho));
    // Pied du ménisque : au lieu d'une arête, la ligne de contact s'arrondit sur quelques texels (de 1 - foot à 1 + foot, pente
    // continue) ; le bord se lit doux, sans trait dur.
    float foot = clamp(1.3 * GlassTexels.z / a, 0.035, 0.25);
    if (rho >= 1.0 + foot)
    {
        return 0.0;
    }

    float edge = 1.0 - rho;
    float rhoSoft = edge > foot ? rho : 1.0 - (edge + foot) * (edge + foot) / (4.0 * foot);
    // Sur le verre penché, la pesanteur épaissit le bas (angle de contact plus fort à l'avant : bord avant raide, un peu plus sombre)
    // et aplatit un peu le sommet des plus grosses. Le haut reste une calotte ordinaire : là où la courbure faiblit, la goutte étire
    // les lumières en traits. Facteur 1 + beta x² sur la moitié avant, aplatissement petit : la calotte reste bombée partout, sa pente
    // croît d'un seul tenant du sommet au bord, d'où un seul reflet net par goutte (l'ancien angle de contact qui variait d'un bord à
    // l'autre faisait un pli, deux reflets, et l'air de verre taillé).
    float theta = clamp(d0.w + 0.12 * saturate((a - 0.08) / 0.15), 0.3, 1.2);
    float sinT, cosT;
    sincos(theta, sinT, cosT);
    float beta = 0.45 * saturate((a - 0.03) / 0.15) + 0.1 * slide;
    float u = 1.0 - rhoSoft * rhoSoft;
    float flatten = 0.1 * saturate((a - 0.08) / 0.2);
    float ahead = saturate(x / ax);
    float h = a * CapProfile(rhoSoft, sinT, cosT) * (1.0 + beta * ahead * ahead) * (1.0 - flatten * u * u);
    h *= lerp(1.0, 0.7, slide * smoothstep(0.0, -1.3 * a, x));
    return h;
}

// Densité de la brume, brute (0 à 1) : nappes, franges et grandes clairières de verre nu, sans période ; un peu plus fournie vers le
// bas de la vitre.
float MistDensity(float2 uv)
{
    float broad = GradientNoise(float3(uv * 0.45, 3.1));
    float patch = GradientNoise(float3(uv * 1.7, 7.7));
    float fine = GradientNoise(float3(uv * 6.3, 1.3));
    float low = 0.12 * saturate(1.0 - uv.y / 6.0);
    return saturate(0.3 + 1.5 * (broad + 0.45 * patch + 0.15 * fine) + low);
}

// Brume de condensation résolue : deux échelles de gouttelettes (rayons de 20 à 160 microns), une place par case et par échelle,
// tailles et places tirées sans période, plates (angle de contact 17 à 32 degrés : elles dévient peu et montrent surtout ce qui est
// derrière elles). Les plus fines sont le voile de diffusion (FogOnGlass). Une gouttelette ne se pose pas sur une plus grosse (les plus
// grosses ont bu leurs voisines). Balayée par une goutte qui glisse, elle ne revient que peu à peu (le masque s'efface), en petit d'abord.
float MistHeight(float2 uv, float density)
{
    if (density <= 0.01)
    {
        return 0.0;
    }

    float h = 0.0;
    float2 bigCentre = 1e4;
    float bigRadius = 0.0;
    [unroll]
    for (int layer = 0; layer < 2; layer++)
    {
        float size = layer == 0 ? 0.034 : 0.0155;
        float share = layer == 0 ? 0.3 : 0.4;
        float2 shift = float2(0.37, 0.71) * (layer + 1.0);
        float2 p = uv / size + shift;
        float2 cell = floor(p);
        float3 r = Hash33(float3(cell, 23.0 + layer));
        float3 s = Hash33(float3(cell, 57.0 + layer));
        if (r.x > density * share)
        {
            continue;
        }

        // Rayon en cases : surtout petites, quelques grosses ; place libre dans la case.
        float radius = 0.13 + 0.33 * s.x * s.x;
        float2 centre = cell + radius + (1.0 - 2.0 * radius) * float2(r.y, r.z);
        float2 centreUv = (centre - shift) * size;
        // Seuil propre à chaque gouttelette, lu en un point tremblé d'un texel du masque : bord du sillon déchiqueté, sans marches.
        float thresholdWipe = 0.12 + 0.8 * s.y;
        float3 jitter = Hash33(float3(cell, 91.0 + layer));
        float wipe = WipeAt(centreUv + (jitter.xy - 0.5) * 1.6 * Mist.y).x;
        float grow = saturate((thresholdWipe - wipe) * 5.0);
        float rad = radius * sqrt(grow) * size;
        if (rad < 0.0008 || distance(centreUv, bigCentre) < 1.15 * (bigRadius + rad))
        {
            continue;
        }

        float dist = distance(uv, centreUv) / rad;
        if (dist < 1.0)
        {
            float theta = 0.3 + 0.26 * s.z;
            h = max(h, rad * CapProfile(dist, sin(theta), cos(theta)));
        }

        // La plus grosse posée sur cette case passe devant les plus fines.
        if (rad > bigRadius)
        {
            bigCentre = centreUv;
            bigRadius = rad;
        }
    }

    return h;
}

// Le voile des gouttelettes trop fines pour être vues une à une (moins de 30 microns, plus petites qu'un pixel) : ensemble, elles
// diffusent la lumière qui traverse le verre au lieu de briller chacune. Densité de 0 à 1 : un fond léger partout (la vitre est
// embuée d'un bord à l'autre), plus épais dans les nappes de la brume ; absent sur et autour des gouttes (cerne), balayé dans les
// sillons et revenu peu à peu, comme les gouttelettes. C'est lui qui montre les sillons, même loin des nappes.
float FogOnGlass(float2 uv, float density, float halo)
{
    float wipe = WipeAt(uv).x;
    return saturate(0.12 + 0.88 * density) * (1.0 - halo) * saturate(1.0 - 2.2 * wipe);
}

// Le voile est rangé dans la carte de hauteur sous le verre nu, en hauteur négative infime (un dixième de micron) : la marche et les
// normales n'en voient rien, la couche de la vitre le relit là où le rayon touche le verre nu.
static const float FogDepth = 1e-5;

// Hauteur d'eau sur la vitre en (u, v) (cm) : gouttes et brume ; sous le verre nu, le voile (hauteur négative). Le film très mince
// laissé au fond d'un sillon ne se verrait qu'à ses bords, en deux traits sombres que l'œil lit comme un dessin : il n'est pas montré ;
// le sillon se voit à la brume et au voile balayés et aux petites gouttes laissées au milieu.
float WaterOnGlass(float2 uv)
{
    float halo = 0.0;
    float drops = 0.0;
    uint cell = CellOf(uv);
    if (cell != 0xFFFFFFFFu)
    {
        uint slots = (uint)PanelGrid.y;
        [loop]
        for (uint k = 0; k < slots; k++)
        {
            uint id = DropCells[cell * slots + k];
            if (id == 0u)
            {
                break;
            }

            drops = max(drops, DropHeight(id - 1u, uv, halo));
        }
    }

    float density = MistDensity(uv) * GlassLook.z;
    float water = max(drops, MistHeight(uv, density * (1.0 - halo)));
    return water > 0.0 ? water : -FogDepth * FogOnGlass(uv, density, halo);
}

#endif
