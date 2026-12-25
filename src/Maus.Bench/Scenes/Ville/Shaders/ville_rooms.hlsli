// Benchmark MAUS, ville : la pièce derrière une fenêtre, tracée par le shader (murs, sol, plafond, meubles, rideaux). Son état est le même de
// près, de loin et dans un reflet : tout vient du tirage de l'immeuble, de l'étage et de la travée.
#ifndef MAUS_VILLE_ROOMS_HLSLI
#define MAUS_VILLE_ROOMS_HLSLI
#include "ville_kit.hlsli"

static const float3 KitUp = float3(0.0, 1.0, 0.0);

// Plus proche des plans d'une boîte, depuis o dans la direction dir (dir.z > 0) : t et numéro du plan (0 côté, 1 sol ou plafond, 2 fond).
float2 RoomTrace(float3 o, float3 dir, float halfWidth, float floorY, float ceilY, float depth)
{
    float sx = dir.x >= 0.0 ? 1.0 : -1.0;
    float sy = dir.y >= 0.0 ? 1.0 : -1.0;
    float tx = (sx * halfWidth - o.x) / (sx * max(abs(dir.x), 1e-4));
    float ty = ((sy > 0.0 ? ceilY : floorY) - o.y) / (sy * max(abs(dir.y), 1e-4));
    float tz = (depth - o.z) / max(dir.z, 1e-4);
    float t = min(min(tx, ty), tz);
    return float2(t, t == tx ? 0.0 : (t == ty ? 1.0 : 2.0));
}

// Rectangle d'après sa distance, adouci sur la taille d'un pixel : pas de scintillement au loin.
float RectMask(float2 p, float2 lo, float2 hi)
{
    float2 blur = max(fwidth(p), 1e-4);
    float2 inside = saturate((min(p - lo, hi - p)) / blur + 0.5);
    return inside.x * inside.y;
}

// Une pièce derrière une vitre. size = taille du verre (m), uv = mètres depuis son coin bas. Rideaux juste derrière le verre.
float3 RoomRadiance(KitPixel p, float2 uv, float2 size, float depth, float level, float bay)
{
    float4 state = RoomState(p.Seed, level, bay);
    float3 h2 = Hash33(float3(p.Seed, level * 37.0 + 3.0, bay * 53.0 + 29.0));
    float3 h3 = Hash33(float3(p.Seed + 17.0, level * 37.0 + 5.0, bay * 53.0 + 31.0));
    float3 n = normalize(p.Normal);
    float3 along = normalize(cross(KitUp, n));
    float3 view = normalize(p.World - CameraPos);
    float3 dir = float3(dot(view, along), dot(view, KitUp), max(-dot(view, n), 0.03));
    float2 local = uv - size * 0.5;

    float halfWidth = size.x * 0.5 + 0.55 + h2.x * 0.9;
    float floorY = -size.y * 0.5 - (size.y > 1.9 ? 0.25 : 0.9);
    float ceilY = floorY + 2.6 + 0.3 * h2.z;
    float3 o = float3(local, 0.0);
    float2 trace = RoomTrace(o, dir, halfWidth, floorY, ceilY, depth);
    float t = trace.x;
    float3 hit = o + dir * t;

    // Teinte des murs : blancs cassés surtout, quelques couleurs.
    float3 wall = lerp(float3(0.6, 0.56, 0.48), float3(0.76, 0.73, 0.66), h2.y);
    wall = h2.z > 0.72 ? lerp(float3(0.42, 0.5, 0.52), float3(0.62, 0.48, 0.38), frac(h2.z * 7.3)) : wall;
    float3 albedo = wall;
    if (trace.y == 1.0)
    {
        albedo = dir.y < 0.0 ? float3(0.2, 0.12, 0.07) * lerp(0.7, 1.2, h3.x) : float3(0.82, 0.8, 0.76);
    }
    else if (trace.y == 2.0)
    {
        // Meuble haut contre le fond (bibliothèque, armoire) et un cadre.
        float x0 = lerp(-halfWidth, halfWidth - 1.6, h3.y);
        float shelf = RectMask(hit.xy, float2(x0, floorY), float2(x0 + 0.9 + h3.z, floorY + 1.7 + 0.5 * h3.x));
        float rows = step(0.82, frac((hit.y - floorY) / 0.38));
        albedo = lerp(albedo, lerp(float3(0.16, 0.1, 0.06), float3(0.05, 0.04, 0.035), rows), shelf);
        float px = lerp(-halfWidth + 0.3, halfWidth - 1.0, frac(h3.y * 5.1));
        float frame = RectMask(hit.xy, float2(px, floorY + 1.35), float2(px + 0.55, floorY + 1.85)) * step(0.4, h2.x);
        albedo = lerp(albedo, lerp(float3(0.3, 0.32, 0.36), float3(0.5, 0.3, 0.2), h3.z), frame);
    }

    // Canapé ou table, entre la vitre et le fond : la parallaxe le décale du mur.
    float zs = depth * (0.42 + 0.3 * h3.x);
    float ts = zs / dir.z;
    float2 sofa = o.xy + dir.xy * ts;
    float sx0 = lerp(-halfWidth, halfWidth - 2.0, frac(h3.z * 3.7));
    float sofaHit = ts < t ? RectMask(sofa, float2(sx0, floorY), float2(sx0 + 1.9, floorY + 0.8)) : 0.0;
    albedo = lerp(albedo, lerp(float3(0.1, 0.09, 0.08), float3(0.25, 0.12, 0.08), h2.y), sofaHit);
    hit = lerp(hit, float3(sofa, zs), sofaHit);

    // Coins de la pièce plus sombres.
    float edge = min(min(halfWidth - abs(hit.x), min(hit.y - floorY, ceilY - hit.y)), depth - hit.z);
    float occlusion = lerp(0.55, 1.0, saturate(edge / 0.45));

    float3 radiance;
    if (state.x == 1.0)
    {
        float3 tone = RoomTone(state.w) * state.y;
        float3 lamp = float3(lerp(-0.6, 0.6, h3.y) * halfWidth * 0.5, ceilY - 0.35, depth * (0.4 + 0.25 * h2.x));
        float3 toLamp = lamp - hit;
        // Une seule lampe : flaque de lumière sous elle, murs qui s'assombrissent en s'éloignant, plafond éclairé par le sol.
        float d2 = dot(toLamp, toLamp);
        float facing = trace.y == 1.0 ? (dir.y > 0.0 ? 0.35 : 1.0) : 0.8;
        float lit = 0.1 + 2.6 * facing / (1.0 + d2 * 0.9);
        radiance = albedo * tone * lit * occlusion;

        // L'abat-jour, vu au plafond quand le regard monte.
        float2 shade = hit.xz - lamp.xz;
        radiance += (trace.y == 1.0 && dir.y > 0.0) ? tone * 5.0 * exp(-dot(shade, shade) / 0.035) : 0.0;
    }
    else if (state.x == 2.0)
    {
        // Écran hors champ : lueur bleue qui bouge, plus forte vers le fond.
        float flicker = 0.65 + 0.35 * sin(Time * 6.1 + h2.x * 40.0) * sin(Time * 2.3 + h3.y * 9.0);
        radiance = albedo * float3(0.42, 0.5, 0.72) * 0.22 * flicker * occlusion * saturate(0.3 + hit.z / depth);
    }
    else
    {
        // Pièce éteinte : presque noire, mais une porte ouverte sur une pièce allumée dessine parfois un rectangle au fond.
        radiance = albedo * float3(0.008, 0.0085, 0.011) * occlusion;
        float dx = lerp(-halfWidth + 0.5, halfWidth - 1.4, h3.z);
        float door = trace.y == 2.0 ? RectMask(hit.xy, float2(dx, floorY), float2(dx + 0.85, floorY + 2.05)) * step(0.62, h2.y) : 0.0;
        radiance += door * RoomTone(h3.x) * lerp(0.12, 0.3, h2.x);
    }

    // Rideaux, voilage, store, à 6 cm derrière le verre.
    float2 cp = local + dir.xy * (0.06 / dir.z);
    float3 behind = state.x == 1.0 ? RoomTone(state.w) * state.y : (state.x == 2.0 ? float3(0.06, 0.08, 0.16) : float3(0.003, 0.003, 0.004));
    float3 fabricTint = lerp(float3(0.75, 0.68, 0.55), float3(0.6, 0.25, 0.18), step(0.7, h3.x));
    if (state.z == 1.0)
    {
        float open = lerp(0.2, 0.75, h3.y) * size.x * 0.5;
        float blur = max(fwidth(cp.x), 1e-4);
        float drape = saturate((abs(cp.x) - open) / blur + 0.5);
        float folds = 0.72 + 0.28 * sin(cp.x * 38.0 + h2.x * 6.0);
        radiance = lerp(radiance, behind * fabricTint * 0.45 * folds, drape);
    }
    else if (state.z == 2.0)
    {
        // Voilage : la lumière de la lampe le traverse en tache douce, plus sombre vers les bords.
        float2 spot = (cp - float2(lerp(-0.3, 0.3, h3.y) * size.x, 0.2 * size.y)) / max(size, 0.3.xx);
        float glow = 0.18 + 1.25 * exp(-dot(spot, spot) * 4.0);
        float folds = 0.78 + 0.22 * sin(cp.x * 42.0 + h2.x * 6.0) * sin(cp.x * 17.0 + h3.z * 4.0);
        radiance = lerp(radiance, behind * float3(0.85, 0.82, 0.76) * 0.5 * glow * folds, 0.65);
    }
    else if (state.z == 3.0)
    {
        float raised = lerp(-0.2, 0.8, h2.z) * size.y * 0.5;
        float slats = frac(cp.y / 0.05);
        float fine = saturate(1.0 - fwidth(cp.y) / 0.05);
        float blind = lerp(0.85, step(0.25, slats), fine) * saturate((raised - cp.y) / max(fwidth(cp.y), 1e-4) + 0.5);
        radiance = lerp(radiance, behind * float3(0.7, 0.68, 0.64) * 0.35, blind);
    }

    return radiance;
}

#endif
