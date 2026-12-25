// Benchmark MAUS, ville : les lumières de la rue (module VilleLighting), lues par tous les modules. La route pose t9 à t13 en passe 3 et
// en passes 5 à 8 : sources, zones du sol, sources par zone, matrices et atlas des ombres fixes des lampadaires.
#ifndef MAUS_VILLE_LIGHTS_HLSLI
#define MAUS_VILLE_LIGHTS_HLSLI
#include "ville_common.hlsli"

// Une source (VilleLightData en C#, même ordre). Kind.x : 0 lampadaire, 1 face lumineuse, 2 lumière d'intérieur derrière une ouverture.
struct VilleLight
{
    float4 PositionRadius;  // position, portée
    float4 Color;           // couleur × intensité ; w = tirage du clignotement, ou -1
    float4 Direction;       // sens de l'émission ; w selon la sorte (voir VilleLightData)
    float4 Shape;           // ouverture : x du plan, demi-largeur en z, bas, haut
    float4 Kind;            // sorte, vue d'ombre ou -1, rayon de la source
};

StructuredBuffer<VilleLight> Lights : register(t9);
StructuredBuffer<uint2> LightCells : register(t10);
StructuredBuffer<uint> CellLights : register(t11);
StructuredBuffer<float4> ShadowRows : register(t12);
Texture2D<float> ShadowAtlas : register(t13);

// Grille des zones (VilleLightGrid en C#, mêmes valeurs, vérifié par un test).
static const float LightGridX0 = -36.0;
static const float LightGridZ0 = -72.0;
static const float LightGridCell = 4.0;
static const int LightGridColumns = 18;
static const int LightGridRows = 152;

// Ouvertures par lesquelles la lumière de la rue entre derrière l'alignement des façades (x = ±8) : les deux rues transversales, et la
// ruelle côté x positif (VilleLayout.CrossStreets, VilleAlley.ZMin et ZMax). Ailleurs, un mur l'arrête.
static const float LightFacadeX = 8.0;
static const float LightBehindX = 8.9;
static const float2 LightCrossStreets = float2(168.0, 340.0);
static const float LightCrossHalf = 8.0;
static const float2 LightAlley = float2(119.1, 123.45);

// Face des piles entre les vitrines et de chaque côté des portes, 3 cm devant l'alignement.
static const float OpeningFaceX = 7.97;

// Ambiance de la ville la nuit : ciel bas éclairé par la ville au-dessus (brun-mauve, comme le ciel), rebond du sol mouillé et des
// néons en dessous. Assez pour qu'une façade loin des lampes garde sa matière, pas assez pour relever les noirs.
static const float3 CityAbove = float3(0.013, 0.0135, 0.018);
static const float3 CityBelow = float3(0.009, 0.0072, 0.0068);

uint2 LightCellAt(float3 world)
{
    int column = (int)floor((world.x - LightGridX0) / LightGridCell);
    int row = (int)floor((world.z - LightGridZ0) / LightGridCell);
    if (column < 0 || column >= LightGridColumns || row < 0 || row >= LightGridRows)
    {
        return uint2(0, 0);
    }

    return LightCells[row * LightGridColumns + column];
}

// Lumière d'une source de la rue vers un point derrière l'alignement des façades : elle ne passe que par une rue transversale ou la ruelle.
float StreetGate(float3 source, float3 world)
{
    if (abs(world.x) <= LightBehindX || abs(source.x) >= LightBehindX)
    {
        return 1.0;
    }

    float plane = world.x > 0.0 ? LightFacadeX : -LightFacadeX;
    float t = saturate((plane - source.x) / (world.x - source.x));
    float z = lerp(source.z, world.z, t);
    float2 gap = abs(z.xx - LightCrossStreets);
    float open = saturate((LightCrossHalf - min(gap.x, gap.y)) / 0.4 + 0.5);
    if (world.x > 0.0)
    {
        open = max(open, saturate((min(z - LightAlley.x, LightAlley.y - z)) / 0.4 + 0.5));
    }

    return open;
}

// Part de la lumière d'intérieur qui passe par l'ouverture (vitrine, renfoncement), avec une pénombre qui s'élargit en s'éloignant, comme
// celle d'une boutique éclairée par tout son plafond. En hauteur, le rayon passe le plan de la vitre entre son bas et son haut. En largeur, les
// piles l'arrêtent jusqu'à la face de la façade : un point resté derrière elle n'est éclairé que s'il est lui-même entre les piles.
float OpeningPass(VilleLight light, float3 world)
{
    float3 p = light.PositionRadius.xyz;
    float3 way = world - p;
    float ahead = max(-way.x * sign(p.x), 1e-3);  // vers la rue
    float run = length(way);
    float face = min((abs(p.x) - OpeningFaceX) / ahead, 1.0);
    float glass = min((abs(p.x) - abs(light.Shape.x)) / ahead, 1.0);
    float2 spread = 0.06 + run * (1.0 - float2(face, glass)) * light.Direction.w;
    float across = saturate((light.Shape.y + 0.05 - abs(way.z) * face) / spread.x + 0.5);
    float hit = p.y + way.y * glass;
    float rise = glass < 1.0 ? saturate((hit - light.Shape.z) / spread.y + 0.5) * saturate((light.Shape.w - hit) / spread.y + 0.5) : 1.0;
    return across * rise;
}

// Forme de l'émission selon la sorte, vers la direction -l (de la source vers le point).
float Emission(VilleLight light, float3 l)
{
    float kind = light.Kind.x;
    if (kind < 0.5)
    {
        // Lampadaire à vasque plate, défilé : la lumière sort sous la vasque jusqu'à environ 47 degrés de la verticale, un peu plus forte
        // vers le bord du cône pour que la tache reste égale sur le sol, puis s'arrête en un ou deux mètres : une flaque de lumière franche
        // sous chaque mât, et du noir entre deux. Au-delà, la vasque diffuse un reste faible, presque rien vers le haut.
        float down = l.y;
        float cone = smoothstep(0.6, 0.74, down);
        float spread = 1.3 + 1.7 * saturate(1.0 - down * down);
        float rest = light.Direction.w * smoothstep(-0.25, 0.35, down) * 1.1;
        return lerp(rest, spread, cone);
    }

    float facing = dot(-l, light.Direction.xyz);
    if (kind < 1.5)
    {
        float wrap = light.Direction.w;
        return dot(light.Direction.xyz, light.Direction.xyz) < 0.5 ? 1.0 : saturate((facing + wrap) / (1.0 + wrap));
    }

    return saturate(facing);
}

// Force reçue d'une source en un point, sans ombre ni orientation de la surface : forme, distance, clignotement, murs.
float3 LightReach(VilleLight light, float3 world, out float3 l)
{
    float3 toLight = light.PositionRadius.xyz - world;
    float d2 = max(dot(toLight, toLight), 1e-4);
    float radius = light.PositionRadius.w;
    l = toLight * rsqrt(d2);
    if (d2 >= radius * radius)
    {
        return 0.0;
    }

    // Carré inverse, adouci près de la source (son rayon) et ramené à zéro à la portée sans marche.
    float ratio = d2 / (radius * radius);
    float window = saturate(1.0 - ratio * ratio);
    float r0 = light.Kind.z;
    float reach = window * window / (d2 + r0 * r0);
    float flicker = light.Color.w >= 0.0 ? VilleSignFlicker((uint)light.Color.w, Time) : 1.0;
    float through = light.Kind.x > 1.5 ? OpeningPass(light, world) : StreetGate(light.PositionRadius.xyz, world);
    return light.Color.rgb * (reach * flicker * through * Emission(light, l));
}

// Lumières de la ruelle (VilleAlleyLighting en C#) : les AlleyLightCount dernières du tampon, hors du mode léger, hors des zones du
// sol. Le module Lumières, les rayons et la vapeur les lisent à part, quand le point est dans la boîte où elles portent (AlleyReachX,
// AlleyReachZ) ; la pluie et la brume les ont déjà par VilleAlley.Lights. Shape : x = 1 si elle n'éclaire que la ruelle, y = tirage du
// scintillement.
static const uint AlleyLightCount = 11;
static const float AlleyReachX = -1.5;
static const float2 AlleyReachZ = float2(109.5, 133.0);

bool NearAlley(float3 world)
{
    return !Light && world.x > AlleyReachX && world.z > AlleyReachZ.x && world.z < AlleyReachZ.y && LightInfo.x > AlleyLightCount + 0.5;
}

uint AlleyLightFirst()
{
    return (uint)LightInfo.x - AlleyLightCount;
}

// Scintillement des tubes de la ruelle : même formule que Flicker de ville_alley.hlsl, pour que la lumière suive son tube.
float AlleyLightFlicker(float seed)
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

// Force reçue d'une lumière de la ruelle : comme LightReach (les murs de la rue arrêtent celles qui sont dehors), et rien hors de la
// ruelle pour celles qui y sont enfermées (même règle que LightAt de ville_alley.hlsl).
float3 AlleyLightReach(VilleLight light, float3 world, out float3 l)
{
    float3 reach = LightReach(light, world, l);
    bool outside = world.x < LightFacadeX - 0.1 || world.z < LightAlley.x - 0.3 || world.z > LightAlley.y + 0.3;
    if (light.Shape.x > 0.5 && outside)
    {
        return 0.0;
    }

    return reach * AlleyLightFlicker(light.Shape.y);
}

// Vues d'ombre (VilleShadowView en C#) : six lignes par vue, matrice vers l'atlas (4), case (coin u et v, côté, plan proche), puis plan
// lointain et coordonnées de texture par unité de tangente.
static const uint ShadowRowsPerView = 6;

float4 ShadowProject(uint view, float3 p)
{
    uint b = view * ShadowRowsPerView;
    return p.x * ShadowRows[b] + p.y * ShadowRows[b + 1] + p.z * ShadowRows[b + 2] + ShadowRows[b + 3];
}

// Profondeur de l'atlas d'une distance le long du regard de la vue (plans proche et lointain), et l'inverse.
float ShadowDepthOf(float distance, float near, float far)
{
    return far * (distance - near) / ((far - near) * distance);
}

float4 ShadowDistanceOf(float4 depth, float near, float far)
{
    return near * far / (far - depth * (far - near));
}

// Point d'un disque de Vogel : count points également répartis, tournés de turn.
float2 VogelDisk(int i, int count, float turn)
{
    float a = turn + i * 2.39996;
    return float2(cos(a), sin(a)) * sqrt((i + 0.5) / count);
}

// Ombre fixe d'une vue, simple : quatre lectures filtrées, tournées d'un pixel à l'autre (l'anticrénelage les fond). Hors de la vue,
// éclairé. Pour ce qui éclaire hors de la passe 5, et pour le mode léger.
float LampShadow(uint view, float3 world, float3 n, float3 l, float turn)
{
    float4 tile = ShadowRows[view * ShadowRowsPerView + 4];
    float4 c = ShadowProject(view, world + n * 0.04 + l * 0.03);
    if (c.w <= tile.w)
    {
        return 1.0;
    }

    float3 uvz = c.xyz / c.w;
    float2 local = (uvz.xy - tile.xy) / tile.z;
    float edge = min(min(local.x, 1.0 - local.x), min(local.y, 1.0 - local.y));
    if (edge <= 0.0 || uvz.z >= 1.0)
    {
        return 1.0;
    }

    float size;
    float levels;
    ShadowAtlas.GetDimensions(0, size, size, levels);
    float radius = 1.8 / size;
    float2 lo = tile.xy + 1.0 / size;
    float2 hi = tile.xy + tile.z - 1.0 / size;
    float sum = 0.0;
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        float a = turn + i * 1.5708;
        float2 o = float2(cos(a), sin(a)) * radius * (i % 2 == 0 ? 1.0 : 1.9);
        sum += ShadowAtlas.SampleCmpLevelZero(ShadowCompare, clamp(uvz.xy + o, lo, hi), uvz.z - 0.00002);
    }

    float lit = sum * 0.25;
    return lerp(1.0, lit, saturate(edge * 40.0));
}

// Ombre douce d'une source étendue (PCSS) : recherche des obstacles autour du point dans l'atlas, pénombre d'après leur distance à la
// source (taille de la source lightSize, en mètres : nette au pied d'un objet, large loin de lui), puis autant de lectures comparées
// dans cette pénombre, tournées d'un pixel à l'autre. Le décalage le long de la normale suit la largeur lue, pour que la surface ne
// s'ombre pas elle-même.
float SoftShadow(uint view, float3 world, float3 n, float3 l, float lightSize, float turn)
{
    float4 tile = ShadowRows[view * ShadowRowsPerView + 4];
    float4 range = ShadowRows[view * ShadowRowsPerView + 5];
    float size;
    float levels;
    ShadowAtlas.GetDimensions(0, size, size, levels);
    float texel = 1.0 / size;

    float4 c = ShadowProject(view, world + n * 0.03 + l * 0.02);
    if (c.w <= tile.w)
    {
        return 1.0;
    }

    float3 uvz = c.xyz / c.w;
    float2 local = (uvz.xy - tile.xy) / tile.z;
    float edge = min(min(local.x, 1.0 - local.x), min(local.y, 1.0 - local.y));
    if (edge <= 0.0 || uvz.z >= 1.0)
    {
        return 1.0;
    }

    float near = tile.w;
    float far = range.x;
    float receiver = c.w;
    float texelWorld = texel / range.y * receiver;
    float2 lo = tile.xy + 1.5 * texel;
    float2 hi = tile.xy + tile.z - 1.5 * texel;

    // Recherche : un obstacle utile est au plus à 0,8 m de la source ; au-delà de 40 texels, la pénombre est plafonnée.
    float closest = max(near, 0.8);
    float search = clamp(lightSize * range.y * max(receiver - closest, 0.0) / (receiver * closest), 2.0 * texel, 40.0 * texel);
    float limit = receiver - 0.03 - 1.5 * texelWorld;
    float blockers = 0.0;
    float found = 0.0;
    [unroll]
    for (int i = 0; i < 12; i++)
    {
        float4 z = ShadowDistanceOf(ShadowAtlas.GatherRed(PointClamp, clamp(uvz.xy + VogelDisk(i, 12, turn) * search, lo, hi)), near, far);
        float4 hit = step(z, limit.xxxx);
        blockers += dot(hit, z);
        found += dot(hit, 1.0);
    }

    if (found < 0.5)
    {
        return 1.0;
    }

    // Pénombre au point, d'après la distance moyenne des obstacles, ramenée dans l'atlas : au moins un texel et demi.
    float blocker = blockers / found;
    float penumbra = lightSize * max(receiver - blocker, 0.0) / max(blocker, 0.05);
    float radius = clamp(penumbra / receiver * range.y, 1.5 * texel, 48.0 * texel);
    float radiusWorld = radius / range.y * receiver;

    c = ShadowProject(view, world + n * (0.03 + 0.5 * radiusWorld) + l * 0.02);
    uvz = c.xyz / max(c.w, 1e-4);
    float reference = ShadowDepthOf(max(c.w - 0.02 - texelWorld, near), near, far);
    float sum = 0.0;
    [unroll]
    for (int k = 0; k < 16; k++)
    {
        sum += ShadowAtlas.SampleCmpLevelZero(ShadowCompare, clamp(uvz.xy + VogelDisk(k, 16, turn + 1.3) * radius, lo, hi), reference);
    }

    return lerp(1.0, sum / 16.0, saturate(edge * 40.0));
}

// Ambiance : ciel de la ville au-dessus, rebond du sol en dessous.
float3 CityAmbient(float3 albedo, float3 n)
{
    return albedo * lerp(CityBelow, CityAbove, n.y * 0.5 + 0.5);
}

// Brillance des sources sur une surface mouillée : deux couches. Celle de l'eau, le reflet net, vient de la passe 6 (les rayons en mode
// normal, l'image du sol en mode léger) ; l'éclairage ne donne que celle du fond sous l'eau, large (rugosité 0,45 au moins) et réduite :
// une même source ne brille pas deux fois, et les rides ne font pas scintiller des points très forts. Sec : la surface telle quelle.
// Eau profonde (wet près de 1 : flaque, trou de la chaussée, dalle enfoncée) : presque rien ne revient du fond, sinon un voile clair le
// couvre et l'eau n'est plus le miroir sombre qu'elle doit être.
// La brillance n'est réduite que pour le sol (normalY, composante verticale de la normale) : un mur, un poteau, une tôle mouillés la gardent
// entière, un peu élargie (rugosité 0,24 au moins). En mode normal, les rayons y ajoutent l'image des enseignes, 15 à 25 % de plus : gardé
// exprès.
void WetSpecular(float roughness, float wet, float normalY, out float baseRoughness, out float keep)
{
    float w = saturate(wet * 2.0);
    float ground = smoothstep(0.6, 0.9, normalY);
    baseRoughness = lerp(roughness, max(roughness, lerp(0.24, 0.45, ground)), w);
    keep = lerp(1.0, lerp(0.55, 0.12, smoothstep(0.9, 1.0, wet)), w * ground);
}

// Rugosité de l'éclat d'une face lumineuse (enseigne, distributeur, lanterne) sur la surface en world : vue de près, ce n'est pas un point.
// L'éclat s'étale selon sa taille vue de là, et son pic baisse d'autant, à lumière égale, comme pour les ronds de la pluie (WaterRings) :
// une lueur douce, jamais un rond blanc.
float PanelRoughness(VilleLight light, float3 world, float roughness)
{
    if (light.Kind.x < 0.5 || light.Kind.x > 1.5)
    {
        return roughness;
    }

    float3 toLight = light.PositionRadius.xyz - world;
    float alpha = roughness * roughness;
    return min(sqrt(sqrt(alpha * alpha + 0.25 * light.Kind.z * light.Kind.z / max(dot(toLight, toLight), 0.01))), 1.0);
}

// Comme ShadeDirect, avec une part de la brillance seulement (specularKeep, de 0 à 1).
float3 ShadeDirectKeep(float3 albedo, float metallic, float roughness, float3 n, float3 v, float3 l, float3 lightColor, float specularKeep)
{
    float3 h = normalize(v + l);
    float NdotL = saturate(dot(n, l));
    float NdotV = max(dot(n, v), 1e-3);
    float NdotH = saturate(dot(n, h));
    float VdotH = saturate(dot(v, h));
    float3 f0 = lerp(0.04.xxx, albedo, metallic);
    float3 F = FresnelSchlick(VdotH, f0);
    float3 specular = DistributionGGX(NdotH, roughness) * VisibilitySmith(NdotV, NdotL, roughness) * F;
    float3 diffuse = (1.0 - F) * (1.0 - metallic) * albedo / PI;
    return (diffuse + specular * specularKeep) * lightColor * NdotL;
}

// Lumière reçue en un point (passes 5 à 8) : ambiance et sources de sa zone, avec les ombres des lampadaires. occlusion assombrit
// l'ambiance entière et la lumière directe en partie (contacts) ; turn tourne les lectures d'ombre ; specularKeep, la part de brillance.
float3 ShadeLightsFull(float3 albedo, float roughness, float metallic, float3 n, float3 world, float occlusion, float turn, float specularKeep)
{
    float3 v = normalize(CameraPos - world);
    float3 color = CityAmbient(albedo, n) * occlusion;
    uint2 cell = LightCellAt(world);
    float3 direct = 0.0;
    [loop]
    for (uint i = 0; i < cell.y; i++)
    {
        VilleLight light = Lights[CellLights[cell.x + i]];
        float3 l;
        float3 reach = LightReach(light, world, l);
        if (dot(reach, reach) <= 1e-12 || dot(n, l) <= 0.0)
        {
            continue;
        }

        if (light.Kind.y >= 0.0)
        {
            reach *= LampShadow((uint)light.Kind.y, world, n, l, turn);
        }

        // Même part de brillance pour toutes les sortes (WetSpecular) : le reflet net de la vasque, des tubes et des vitrines est celui
        // de la passe 6.
        direct += ShadeDirectKeep(albedo, metallic, PanelRoughness(light, world, roughness), n, v, l, reach, specularKeep);
    }

    if (NearAlley(world))
    {
        uint first = AlleyLightFirst();
        [loop]
        for (uint k = 0; k < AlleyLightCount; k++)
        {
            VilleLight light = Lights[first + k];
            float3 l;
            float3 reach = AlleyLightReach(light, world, l);
            if (dot(reach, reach) <= 1e-12 || dot(n, l) <= 0.0)
            {
                continue;
            }

            if (light.Kind.y >= 0.0)
            {
                reach *= LampShadow((uint)light.Kind.y, world, n, l, turn);
            }

            direct += ShadeDirectKeep(albedo, metallic, roughness, n, v, l, reach, specularKeep);
        }
    }

    return color + direct * lerp(1.0, occlusion, 0.6);
}

// Passe 3, en mode léger seulement : éclairage direct d'un objet vu dans le sol. world et n sont ceux de l'objet réel ; CameraPos est déjà
// la caméra symétrique, donc la brillance suit le vrai trajet de la lumière. Moins cher que la passe 5 : les huit plus fortes sources de la
// zone, sans ombre, diffus et brillance de Blinn ; l'eau la brouille.
float3 MirrorShade(float3 albedo, float roughness, float metallic, float3 n, float3 world)
{
    float3 v = normalize(CameraPos - world);
    float3 color = CityAmbient(albedo, n);
    uint2 cell = LightCellAt(world);
    const int most = 8;
    uint count = min(cell.y, most);
    float3 diffuse = albedo * (1.0 - metallic) / PI;
    float3 f0 = lerp(0.04.xxx, albedo, metallic);
    float power = 2.0 / max(roughness * roughness * roughness * roughness, 1e-3) - 2.0;
    float norm = (power + 8.0) / (8.0 * PI);
    [loop]
    for (uint i = 0; i < count; i++)
    {
        VilleLight light = Lights[CellLights[cell.x + i]];
        float3 l;
        float3 reach = LightReach(light, world, l);
        float nl = saturate(dot(n, l));
        float3 h = normalize(l + v);
        float spec = norm * pow(saturate(dot(n, h)), min(power, 2048.0));
        color += (diffuse + f0 * spec) * reach * nl;
    }

    return color;
}

#endif
