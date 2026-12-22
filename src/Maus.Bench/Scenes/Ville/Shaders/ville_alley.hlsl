// Benchmark MAUS, ville : la ruelle et les enseignes du trajet (module VilleAlley). Brique, sol mouillé, métal et néons, tout est calculé ici.
// Hors du mode léger, ses lumières sont dans le tampon du module Lumières (t9, fin du tampon) : la passe 5 de ce module les éclaire avec
// leurs ombres, et MirrorShade dans l'image du sol. En mode léger, LightAt, MirrorPS et ResolvePS les éclairent ici, sans ombre portée.
#include "ville_common.hlsli"
#include "ville_contact.hlsli"
#include "ville_lights.hlsli"

struct AlleyLight
{
    float4 PositionRadius;
    float4 ColorIntensity;
    float4 Info;            // x = 1 si elle n'éclaire que la ruelle, y = tirage du scintillement (négatif : lumière stable), z = 1 pour une lampe murale
};

Texture2D<float4> GAlbedo : register(t0);
Texture2D<float4> GNormal : register(t1);
StructuredBuffer<AlleyLight> AlleyLights : register(t2);
StructuredBuffer<float4> NeonSegments : register(t3);

// Module0 : x = nombre de lumières, y = mur sud, z = mur nord, w = mur du fond. Module1 et Module2 : coins de la boîte où elles portent
// (xyz). Module3 : centre de la boîte qui porte l'ombre de la benne (xyz) ; ses demi-tailles en Module1.w, Module2.w et Module3.w.

struct AlleyVertex
{
    float3 Position : POSITION;
    float3 Normal : NORMAL;
    float2 Local : TEXCOORD0;
    float4 Info : TEXCOORD1;
};

struct AlleyPixel
{
    float4 Position : SV_Position;
    float3 World : TEXCOORD0;
    float3 Normal : TEXCOORD1;
    float2 Local : TEXCOORD2;
    nointerpolation float4 Info : TEXCOORD3;
};

AlleyPixel AlleyVS(AlleyVertex v)
{
    AlleyPixel o;
    o.World = v.Position;
    o.Position = mul(float4(v.Position, 1.0), ViewProj);
    o.Normal = v.Normal;
    o.Local = v.Local;
    o.Info = v.Info;
    return o;
}

struct Material
{
    float3 Albedo;
    float Roughness;
    float3 Normal;
    float Wet;
    float Metallic;
    float3 Emissive;
};

// Couleurs des néons : mêmes numéros que Palette dans VilleAlley.cs.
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

// Ce qui ruisselle sur un mur : des traînées verticales, plus fortes en bas et sous les rebords.
float WallDamp(float along, float y, float seed)
{
    float streaks = Fbm(float3(along * 1.7, y * 0.13, seed), 3);
    float low = exp(-y * 0.55);
    return saturate(0.32 + streaks * 1.9 + low * 0.45);
}

Material ShadeBrick(AlleyPixel input)
{
    Material m;
    float3 n = normalize(input.Normal);
    bool facesZ = abs(n.z) > 0.5;
    float along = facesZ ? input.World.x : input.World.z;
    float y = input.World.y;
    float reach = max(fwidth(along), fwidth(y));

    // Appareil en panneresses décalées : 24 cm sur 7,8 cm, joints de 1 cm.
    const float BrickX = 0.24;
    const float BrickY = 0.078;
    float row = floor(y / BrickY);
    float shifted = along + (fmod(abs(row), 2.0) * BrickX * 0.5);
    float column = floor(shifted / BrickX);
    float3 id = float3(column, row, n.z > 0.0 ? 1.0 : 2.0);
    float fx = shifted - column * BrickX;
    float fy = y - row * BrickY;
    float edge = min(min(fx, BrickX - fx), min(fy, BrickY - fy));
    float visible = 1.0 - saturate(reach / 0.03);
    float joint = (1.0 - smoothstep(0.004, 0.009 + reach, edge)) * visible;

    // Brique de récupération : rouge, brun, ocre et quelques briques sur-cuites, par plaques (reprises de maçonnerie) plus que
    // brique par brique ; un vieux mur de ville n'est jamais d'un rouge uniforme.
    float tone = Hash31(id);
    float patch = saturate(Fbm(float3(along * 0.35, y * 0.5, id.z + 21.0), 2) * 1.6 + 0.5);
    float3 clay = lerp(float3(0.17, 0.068, 0.045), float3(0.25, 0.115, 0.075), tone);
    clay = lerp(clay, float3(0.15, 0.085, 0.06), patch * step(0.45, Hash31(id + 3.0)));
    clay = lerp(clay, float3(0.24, 0.15, 0.09), step(0.93, Hash31(id + 17.0)));
    clay = lerp(clay, float3(0.075, 0.05, 0.045), step(0.88, Hash31(id + 11.0)));
    clay = lerp(clay, float3(0.15, 0.085, 0.065), 1.0 - visible);
    clay = lerp(Luminance(clay).xxx, clay, 0.82);

    // Mortier gris sale, plus clair là où le sel remonte au pied du mur.
    float salt = saturate(1.0 - y / 1.4) * saturate(Fbm(float3(along * 1.3, y * 2.0, id.z + 5.0), 2) * 2.0 + 0.3);
    float3 mortar = lerp(float3(0.085, 0.082, 0.078), float3(0.16, 0.155, 0.145), salt);
    float3 albedo = lerp(clay, mortar, joint);
    albedo = lerp(albedo, float3(0.17, 0.165, 0.155), salt * 0.25 * visible);

    // Relief : joint en creux, et chaque brique légèrement de travers ; le grain s'efface avec la distance.
    float grainA = GradientNoise(float3(along * 26.0, y * 26.0, id.z));
    float grainB = GradientNoise(float3(along * 90.0, y * 90.0, id.z + 3.0));
    float3 tangent = facesZ ? float3(1.0, 0.0, 0.0) : float3(0.0, 0.0, 1.0);
    float2 bump = (float2(Hash31(id + 5.0), Hash31(id + 7.0)) - 0.5) * 0.09 * visible;
    bump += float2(grainA, grainB) * 0.14 * visible;
    if (edge < 0.012)
    {
        float2 side = float2(fx < BrickX * 0.5 ? -1.0 : 1.0, fy < BrickY * 0.5 ? -1.0 : 1.0);
        bump += (min(fx, BrickX - fx) < min(fy, BrickY - fy) ? float2(side.x, 0.0) : float2(0.0, side.y)) * 0.35 * visible;
    }

    // Eau et suie : le mur mouillé fonce et se met à briller.
    float damp = WallDamp(along, y, id.z) * Weather.y;
    float soot = saturate(Fbm(float3(along * 0.4, y * 0.25, id.z + 9.0), 2) * 1.4 + 0.25);
    albedo *= lerp(1.0, 0.5, damp) * lerp(1.0, 0.65, soot);

    m.Albedo = albedo;
    m.Roughness = lerp(0.82, 0.3, damp * (1.0 - joint * 0.7));
    m.Normal = normalize(n + tangent * bump.x + float3(0.0, 1.0, 0.0) * bump.y);
    m.Wet = damp * 0.45;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    return m;
}

// Une goutte dans la flaque : un anneau qui s'élargit et s'éteint. Rend la pente de l'eau.
float2 Ripples(float2 p, float rate, float seed)
{
    float2 cell = floor(p);
    float2 slope = 0.0;
    for (int y = -1; y <= 1; y++)
    {
        for (int x = -1; x <= 1; x++)
        {
            float2 c = cell + float2(x, y);
            float3 h = Hash33(float3(c, seed));
            float t = frac(Time * rate + h.z);
            float2 d = p - (c + h.xy);
            float r = max(length(d), 1e-3);
            float front = t * 1.3;
            float fade = (1.0 - t) * (1.0 - t) * smoothstep(1.3, 0.8, r);
            slope += (d / r) * sin(clamp((r - front) * 24.0, -PI, PI)) * fade * smoothstep(0.2, 0.0, abs(r - front));
        }
    }

    return slope;
}

Material ShadeGround(AlleyPixel input)
{
    Material m;
    float2 p = input.World.xz;
    float middle = (Module0.y + Module0.z) * 0.5;
    float acrossAlley = p.y - middle;

    // Dalles de ciment fatiguées, caniveau au milieu : le sol descend vers lui, et les flaques s'y forment d'abord.
    float slab = frac(p.x / 2.4);
    float reach = fwidth(p.x);
    float joint = (1.0 - smoothstep(0.004, 0.012 + reach, min(slab, 1.0 - slab) * 2.4)) * (1.0 - saturate(reach / 0.05));
    float channel = 1.0 - smoothstep(0.1, 0.17, abs(acrossAlley));
    float wear = Fbm(float3(p * 0.9, 1.0), 4);
    float blotch = Fbm(float3(p * 3.3, 4.0), 3);
    float3 albedo = lerp(float3(0.085, 0.085, 0.09), float3(0.15, 0.145, 0.14), saturate(0.5 + wear * 1.6));
    albedo *= 0.8 + blotch * 0.8;
    albedo = lerp(albedo, float3(0.03, 0.03, 0.032), max(joint, channel * 0.8));

    // Les flaques gagnent aussi le pied des murs, où les appliques et l'enseigne cyan se reflètent.
    float dip = 0.16 - abs(acrossAlley) * 0.07;
    float pool = smoothstep(0.0, 0.07, Fbm(float3(p.x * 0.42, p.y * 0.9, 7.0), 3) + dip);
    pool = max(pool, channel) * Weather.y;

    // Grain du ciment, effacé sous l'eau ; anneaux des gouttes dans les flaques.
    float2 slope = float2(GradientNoise(float3(p * 34.0, 2.0)), GradientNoise(float3(p * 34.0, 5.0))) * 0.12;
    slope += float2(GradientNoise(float3(p * 110.0, 3.0)), GradientNoise(float3(p * 110.0, 6.0))) * 0.08;
    slope *= 1.0 - pool;
    // Sous une pluie forte, les anneaux se chevauchent : trois tailles, la plus fine très dense. Le reflet se lit encore, brouillé.
    if (pool > 0.01)
    {
        float2 rings = Ripples(p * 2.2, 0.55, 1.0) + Ripples(p * 3.4 + 7.0, 0.7, 2.0) * 0.7 + Ripples(p * 7.5 + 3.0, 1.3, 3.0) * 0.45;
        slope += rings * pool * Weather.x * 0.16;
    }

    m.Albedo = albedo * lerp(0.75, 0.4, pool);
    // Ciment mouillé de 0,2 à 0,38 selon l'usure : les enseignes et les appliques de la ruelle y laissent une traînée par endroits, une
    // lueur ailleurs.
    m.Roughness = lerp(lerp(0.2, 0.38, saturate(0.5 + wear * 1.4)), lerp(0.045, 0.085, Weather.x), pool);
    m.Normal = normalize(float3(slope.x, 1.0, slope.y));
    m.Wet = lerp(0.55, 1.0, pool) * Weather.y;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    return m;
}

Material ShadeMetal(AlleyPixel input, float seed)
{
    Material m;
    float3 n = normalize(input.Normal);
    float3 w = input.World * float3(3.0, 0.8, 3.0);
    float rust = saturate(Fbm(w + seed * 19.0, 3) * 2.2 + 0.25);
    float streak = saturate(Fbm(float3(input.World.xz * 6.0, input.World.y * 0.5 + seed), 2) * 2.0 + 0.5);
    m.Albedo = lerp(float3(0.13, 0.135, 0.14), float3(0.11, 0.06, 0.035), rust * 0.75) * lerp(1.0, 0.6, streak);
    m.Roughness = lerp(0.38, 0.72, rust);
    m.Normal = n;
    m.Wet = 0.4 * Weather.y;
    m.Metallic = lerp(0.85, 0.15, rust);
    m.Emissive = 0.0;
    return m;
}

// Tubes de néon sur fond de caisson : une ligne brillante, une lueur sur le fond, le tout d'après la distance au trait le plus proche.
Material ShadeNeon(AlleyPixel input)
{
    Material m;
    float nearest = 1e6;
    int first = (int)input.Info.y;
    int count = (int)input.Info.z;
    [loop]
    for (int i = first; i < first + count; i++)
    {
        float4 s = NeonSegments[i];
        float2 a = s.xy;
        float2 ab = s.zw - a;
        float t = saturate(dot(input.Local - a, ab) / max(dot(ab, ab), 1e-6));
        float2 d = input.Local - (a + ab * t);
        nearest = min(nearest, dot(d, d));
    }

    nearest = sqrt(nearest);
    float color = input.Info.w;
    int index = (int)floor(color);
    float seed = frac(color);
    float3 tube = NeonColor(index) * Flicker(seed);
    float reach = max(max(fwidth(input.Local.x), fwidth(input.Local.y)), 1e-4);

    // Tube de 2 cm de rayon. De loin il tient dans moins d'un pixel : on garde sa lumière totale, pas sa largeur.
    const float Radius = 0.016;
    float width = max(Radius, reach * 0.7);
    float core = 1.0 - smoothstep(width * 0.65, width + reach * 0.5, nearest);
    float energy = Radius / width;
    float white = saturate(1.0 - nearest / (Radius * 0.55));
    float3 lit = lerp(tube * 15.0, tube * 9.0 + 12.0, white) * core * energy;
    float glow = exp(-nearest * 14.0) * 0.55 + exp(-nearest * 3.2) * 0.05;

    float3 w = input.World;
    float dirt = saturate(Fbm(w * 3.1, 2) * 2.0 + 0.5);
    m.Albedo = lerp(float3(0.025, 0.025, 0.03), float3(0.045, 0.04, 0.04), dirt);
    m.Roughness = lerp(0.32, 0.6, dirt);
    m.Normal = normalize(input.Normal);
    m.Wet = 0.3 * Weather.y;
    m.Metallic = 0.0;
    m.Emissive = lit + tube * glow;
    return m;
}

Material ShadePainted(AlleyPixel input, float seed)
{
    Material m;
    float3 n = normalize(input.Normal);
    float3 w = input.World;
    float3 tint = seed > 0.8 ? float3(0.16, 0.16, 0.155) : (seed > 0.5 ? float3(0.16, 0.11, 0.07) : (seed > 0.25 ? float3(0.05, 0.11, 0.08) : float3(0.07, 0.11, 0.12)));
    float chips = smoothstep(0.16, 0.24, Fbm(w * 5.0 + seed * 41.0, 3));
    float grime = saturate(Fbm(float3(w.x * 2.0, w.y * 0.7, w.z * 2.0) + seed, 3) * 2.0 + 0.4);
    m.Albedo = lerp(tint, float3(0.09, 0.07, 0.06), chips) * lerp(1.0, 0.55, grime);
    m.Roughness = lerp(0.42, 0.78, max(chips, grime * 0.6));
    m.Normal = n;
    m.Wet = 0.35 * Weather.y;
    m.Metallic = 0.0;
    m.Emissive = 0.0;
    return m;
}

Material ShadeGrille(AlleyPixel input, float seed)
{
    Material m = ShadeMetal(input, seed);
    float3 n = normalize(input.Normal);
    if (abs(n.z) > 0.5)
    {
        // Façade du climatiseur : lames horizontales devant un fond noir, cadre en bord de boîte.
        float slats = frac(input.Local.y / 0.028);
        float inside = step(abs(input.Local.x), 0.37) * step(abs(input.Local.y), 0.28);
        float reach = fwidth(input.Local.y) / 0.028;
        float dark = smoothstep(0.55, 0.75, slats) * (1.0 - saturate(reach));
        m.Albedo = lerp(m.Albedo, m.Albedo * lerp(1.0, 0.08, dark), inside);
        m.Normal = normalize(n + float3(0.0, (slats - 0.5) * 0.9 * inside * (1.0 - saturate(reach)), 0.0));
    }

    return m;
}

Material Shade(AlleyPixel input)
{
    int kind = (int)input.Info.x;
    Material m;
    if (kind == 0)
    {
        m = ShadeBrick(input);
    }
    else if (kind == 1)
    {
        m = ShadeGround(input);
    }
    else if (kind == 3)
    {
        m = ShadeNeon(input);
    }
    else if (kind == 5)
    {
        m = ShadePainted(input, input.Info.y);
    }
    else if (kind == 7)
    {
        m = ShadeGrille(input, input.Info.y);
    }
    else
    {
        m = ShadeMetal(input, input.Info.y);
    }

    if (kind == 4)
    {
        // Verre de lampe : la lumière vient de l'intérieur, plus forte au centre.
        m.Emissive = input.Info.yzw * (14.0 + 16.0 * saturate(1.0 - length(input.Local) / 0.07));
        m.Albedo = 0.1;
        m.Roughness = 0.2;
    }
    else if (kind == 6)
    {
        // Imposte : verre armé, éclairé de l'intérieur, un peu inégal.
        float3 w = input.World;
        float wire = step(0.92, frac(w.x / 0.09)) + step(0.9, frac(w.y / 0.09));
        m.Emissive = float3(1.0, 0.62, 0.3) * (2.6 + Fbm(float3(w.xy * 5.0, 1.0), 2) * 2.0) * (1.0 - saturate(wire) * 0.8);
        m.Albedo = 0.03;
        m.Roughness = 0.15;
        m.Metallic = 0.0;
    }

    return m;
}

GBufferOut OpaquePS(AlleyPixel input)
{
    Material m = Shade(input);
    return PackSurface(m.Albedo, m.Roughness, m.Normal, m.Wet, m.Metallic, m.Emissive, input.World);
}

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
float4 MirrorPS(AlleyPixel input) : SV_Target
{
    Material m = Shade(input);
    if (!Light)
    {
        return float4(m.Emissive + MirrorShade(m.Albedo, m.Roughness, m.Metallic, m.Normal, input.World), 1.0);
    }

    float3 color = m.Emissive + m.Albedo * float3(0.02, 0.022, 0.03);
    uint count = (uint)Module0.x;
    [loop]
    for (uint i = 0; i < count; i++)
    {
        float3 l;
        float3 light = LightAt(AlleyLights[i], input.World, l);
        color += m.Albedo * light * saturate(dot(m.Normal, l)) / PI;
    }

    return float4(color, 1.0);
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
