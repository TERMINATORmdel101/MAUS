// Benchmark MAUS, ville : l'eau au sol et sur les murs (module VilleRain). Ronds de pluie dans l'eau, pétillement des impacts, filets sur
// les façades. Rien n'est dessiné sur une géométrie propre : chaque pixel retrouve sa surface par la profondeur. Ces passes tournent sans
// profondeur attachée, puisqu'elles la lisent.
// Règle : au sol, seule l'eau d'une flaque déforme l'image, où l'on ne voit presque qu'un reflet. Déformer le sol lui-même (marquages,
// bordures, pieds des poteaux) le fait voir comme sous une eau profonde, et la rue a l'air inondée. Les rides du film d'eau sont dans la
// passe des reflets (GroundPS), qui ne déplace qu'eux.
#include "ville_rain_common.hlsli"
#include "ville_lights.hlsli"

StructuredBuffer<float4> Hits : register(t0);
Texture2D<float> Shelter : register(t0);     // RunoffPS seulement : les anneaux des filets lisent Hits au même registre
Texture2D<float4> BlurWide : register(t1);
Texture2D<float4> BlurMid : register(t2);
Texture2D<float4> SceneCopy : register(t3);
Texture2D<float4> GAlbedo : register(t4);
Texture2D<float4> GNormal : register(t5);
Texture2D<float4> FlowTile : register(t6);
Texture2D<float> StreakTile : register(t7);

// ---------------------------------------------------------------------------------------------------------------
// Anneaux nets des filets d'eau qui tombent des bords, à l'endroit où chaque goutte touche une flaque. Ceux de la pluie sont dans WaterRings.
// ---------------------------------------------------------------------------------------------------------------

// Portée des ronds (m) : au-delà, un rond est plus fin qu'un pixel en hauteur, et l'élargir couvrait le sol de vagues.
static const float RingFadeStart = 7.0;
static const float RingFadeEnd = 16.0;

// Eau libre en ce pixel, d'après la surface dessinée : son canal mouillé, plein dans une flaque seulement (MatFlood). La rugosité ne le dirait
// pas seule : les rides de la pluie la font monter jusqu'à 0,28.
float RingWater(int3 pixel)
{
    return smoothstep(0.95, 1.0, GNormal.Load(pixel).z) * (1.0 - smoothstep(0.28, 0.34, GAlbedo.Load(pixel).a));
}

struct RingPixel
{
    float4 Position : SV_Position;
    nointerpolation float4 Centre : TEXCOORD0;  // centre (xyz), rayon maximal (w)
    nointerpolation float2 Wave : TEXCOORD1;    // âge, force
};

// Module0 : x = premier impact dessiné, y = force.
RingPixel RingVS(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    RingPixel o = (RingPixel)0;
    o.Position = float4(0.0, 0.0, -1.0, 1.0);
    float4 hit = Hits[instance + (uint)Module0.x];
    float distance = length(hit.xyz - CameraPos);
    if (hit.w >= 1.0 || distance > RingFadeEnd)
    {
        return o;
    }

    float radius = lerp(0.09, 0.24, RainRandom(HashU(asuint(hit.x) ^ asuint(hit.z)), 1u));
    float2 corner = RainQuad[vertex];
    float3 world = hit.xyz + float3(corner.x, 0.0, corner.y) * radius * 1.3;
    o.Position = mul(float4(world, 1.0), ViewProjNoJitter);
    o.Centre = float4(hit.xyz, radius);
    o.Wave = float2(hit.w, Module0.y * (1.0 - smoothstep(RingFadeStart, RingFadeEnd, distance)));
    return o;
}

float4 RingPS(RingPixel input) : SV_Target
{
    int3 pixel = int3(input.Position.xy, 0);
    float depth = SceneDepth.Load(pixel);
    float2 uv = input.Position.xy * InvResolution;
    float3 world = WorldFromDepth(uv, depth);
    if (depth >= 1.0 || abs(world.y - input.Centre.y) > 0.07)
    {
        return 0.0;
    }

    float age = input.Wave.x;
    float2 delta = world.xz - input.Centre.xz;
    float r = length(delta);
    float distance = length(world - CameraPos);
    float widthAtDistance = distance * 0.0016 / max(CameraPos.y / distance, 0.03);
    float front = input.Centre.w * pow(age, 0.72);
    float width = max(0.012 + 0.02 * age, widthAtDistance);
    float x1 = (r - front) / width;
    float x2 = (r - front * 0.62) / width;
    float slope = -x1 * exp(-x1 * x1) + 0.55 * -x2 * exp(-x2 * x2);
    float fade = (1.0 - age) * (1.0 - age) * input.Wave.y;
    float envelope = saturate(exp(-x1 * x1) + 0.55 * exp(-x2 * x2)) * fade;
    if (envelope < 0.002)
    {
        return 0.0;
    }

    float puddle = RingWater(pixel);
    if (puddle <= 0.0)
    {
        return 0.0;
    }

    // Le reflet se déplace avec la pente de l'eau. Vu de loin et de biais, le déplacement se lit surtout en hauteur. Au bord d'une flaque, il
    // ne va pas chercher la bordure ni un poteau : le point lu est dans l'eau, ou l'anneau ne déplace rien.
    float2 direction = delta / max(r, 0.001);
    float2 shift = float2(direction.x, -direction.y) * slope * float2(0.010, 0.030) / (1.0 + distance * 0.08);
    shift *= RingWater(int3((uv + shift) / InvResolution, 0));
    float3 moved = SceneCopy.SampleLevel(LinearClamp, uv + shift, 0.0).rgb;

    // La crête qui fait face à une lumière s'allume : on lit l'image floue beaucoup plus loin dans le sens du reflet. Vue de loin, la
    // crête n'est plus qu'un trait horizontal : on l'atténue, sinon le sol se couvre de tirets colorés.
    float crest = saturate(slope * sign(-direction.y + 0.001) * 0.9 + 0.1 * abs(slope));
    float3 glint = BlurMid.SampleLevel(LinearClamp, uv + float2(shift.x * 3.0, -abs(shift.y) * 7.0), 0.0).rgb;
    float mask = saturate(envelope * puddle * 2.2);
    float far = 1.0 / (1.0 + distance * 0.12);
    return float4(moved * mask + glint * crest * fade * puddle * 0.9 * far, mask);
}

// ---------------------------------------------------------------------------------------------------------------
// Ronds de pluie dans l'eau calme
// ---------------------------------------------------------------------------------------------------------------

// L'eau d'un trou fait miroir (ville_water.hlsli) ; chaque goutte y pousse un rond qui s'élargit et meurt. Peu nombreux, quatre vivants par
// mètre carré : un miroir qu'on reconnaît, dérangé seulement là où une goutte vient de tomber.
// Une taille de ronds : une case du monde en porte un à la fois, né à une place et un instant nouveaux à chaque cycle ; un point lit les quatre
// cases voisines, plus loin qu'un rond ne va. Rend la pente de l'eau (xy, crête de 1 à la naissance) et la goutte qui vient de tomber (z).
// wave : longueur d'onde à la naissance et à la fin (m) ; ahead : sens du regard au sol ; pixel : sa taille dans ce sens, puis en travers (m).
float3 RingLayer(float2 xz, float cell, float cycle, float life, float share, float2 wave, uint salt, float2 ahead, float2 pixel)
{
    const float speed = 0.27;
    float2 first = floor(xz / cell - 0.5);
    float3 sum = 0.0;
    [unroll]
    for (uint k = 0u; k < 4u; k++)
    {
        float2 id = first + float2(k & 1u, k >> 1u);
        uint seed = HashU((uint)(int)id.x * 73856093u ^ (uint)(int)id.y * 19349663u ^ salt);
        float clock = Time / cycle + (seed & 0xFFFFu) / 65536.0;
        float turn = floor(clock);
        uint drop = HashU(seed ^ (uint)turn * 2654435761u);
        float age = (clock - turn) * cycle / life;
        [branch]
        if (age < 1.0 && (drop & 0xFFu) < (uint)(share * 256.0))
        {
            float2 jitter = float2((drop >> 8) & 0xFFFu, drop >> 20) / 4095.0 - 0.5;
            float2 away = xz - (id + 0.5 + jitter * 0.8) * cell;
            float r = length(away);
            float2 outward = away / max(r, 1e-4);
            float2 cut = float2(dot(outward, ahead), outward.x * ahead.y - outward.y * ahead.x) * pixel;
            float blur = dot(cut, cut);

            // La crête de tête, raide devant, puis une ou deux rides plus faibles derrière elle ; toutes s'allongent en s'éloignant du centre.
            // Le pixel moyenne celles qui sont plus fines que lui, dans le sens où il les coupe : long dans le sens du regard, étroit en travers.
            float span = lerp(wave.x, wave.y, age);
            float behind = r - speed * life * age;
            float reach = span * (behind > 0.0 ? 0.42 : 0.95);
            float shape = sin(behind / span * 6.28318) * exp(-behind * behind / (reach * reach)) * exp(-3.0 * blur / (span * span));
            sum.xy += outward * (shape * pow(1.0 - age, 1.5) * saturate(r / 0.02));

            // La goutte elle-même, un dixième de seconde : une petite lueur au centre, d'un centimètre et demi, étalée au moins sur le pixel.
            float spot = 2.2e-4 + 0.5 * blur;
            sum.z += saturate(1.0 - age * life / 0.1) * exp(-r * r / spot) * (2.2e-4 / spot);
        }
    }

    return sum;
}

// Lectures par pixel, réparties sur sa longueur au sol. Vu d'aussi bas, un pixel couvre deux centimètres d'eau et une ride n'en fait que cinq :
// avec une seule lecture, deux pixels voisins montraient deux endroits éloignés du reflet, en damier.
#ifdef MAUS_LIGHT
#define RING_TAPS 2
#else
#define RING_TAPS 4
#endif

// L'eau d'une flaque sous la pluie : le reflet bouge avec la pente des ronds, et la crête tournée vers une lampe ou une enseigne en prend
// l'éclat. water : part d'eau du pixel. Rend une couleur déjà multipliée par sa part (a).
float4 WaterRings(int3 pixel, float2 uv, float3 world, float distance, float water)
{
    float3 view = (CameraPos - world) / distance;
    float sine = max(view.y, 0.04);
    float2 ahead = -view.xz * rsqrt(max(dot(view.xz, view.xz), 1e-4));
    float across = 1.0 / PixelsPerMeter(distance);
    float2 size = float2(across / sine, across);
    float strength = Weather.x * Module0.z * (1.0 - smoothstep(RingFadeStart, RingFadeEnd, distance));
    float3 rings = 0.0;
    float3 color = 0.0;
    [loop]
    for (uint tap = 0u; tap < RING_TAPS; tap++)
    {
        float2 at = world.xz + ahead * (size.x * ((tap + 0.5) / RING_TAPS - 0.5));
        float2 part = float2(size.x / RING_TAPS, size.y);
        float3 here = strength * (RingLayer(at, 0.60, 1.8, 1.15, 0.75, float2(0.040, 0.070), 0x5BD1u, ahead, part)
            + RingLayer(at + 0.17, 0.31, 1.1, 0.55, 0.6, float2(0.032, 0.05), 0xA24Fu, ahead, part) * float3(0.8, 0.8, 1.0));
        rings += here / RING_TAPS;

        // Pente le long du regard et en travers. Vu d'aussi bas, le déplacement se lit en hauteur. Au bord d'une flaque, il ne va pas
        // chercher la bordure ni un poteau : le point lu est dans l'eau, au besoin deux ou quatre fois plus près, ou le rond ne déplace rien.
        float2 slope = float2(dot(here.xy, ahead), here.x * ahead.y - here.y * ahead.x);
        float2 shift = float2(slope.y * 0.008, slope.x * 0.022) / (1.0 + distance * 0.05);
        [branch]
        if (dot(shift, shift) > 1e-8)
        {
            [unroll]
            for (uint k = 0u; k < 2u; k++)
            {
                shift *= RingWater(int3((uv + shift) / InvResolution, 0)) > 0.5 ? 1.0 : 0.5;
            }

            shift *= RingWater(int3((uv + shift) / InvResolution, 0));
        }

        color += SceneCopy.SampleLevel(LinearClamp, uv + shift, 0.0).rgb / RING_TAPS;
    }

    [branch]
    if (dot(rings.xy, rings.xy) > 4e-4 || rings.z > 0.01)
    {
        // Éclat : la part de la crête inclinée juste comme il faut pour renvoyer une source vers l'objectif. Ce que l'eau plate en renvoyait
        // déjà est dans le reflet, et se retranche.
        float2 g = rings.xy * 0.35;
        float3 glint = 0.0;
        float3 received = 0.0;
        uint2 cell = LightCellAt(world);
        [loop]
        for (uint i = 0u; i < cell.y; i++)
        {
            VilleLight light = Lights[CellLights[cell.x + i]];
            float3 l;
            float3 reach = LightReach(light, world, l);
            float3 h = normalize(l + view);
            float2 need = -h.xz / max(h.y, 0.05);
            float width = 0.006 + 0.25 * light.Kind.z * light.Kind.z / max(dot(light.PositionRadius.xyz - world, light.PositionRadius.xyz - world), 0.01);
            float facet = max(exp(-dot(g - need, g - need) / width) - exp(-dot(need, need) / width), 0.0) / (3.14159 * width);
            float clear = saturate(1.0 - dot(view, h));
            float mirror = 0.02 + 0.98 * clear * clear * clear * clear * clear;
            glint += reach * (facet * mirror / (4.0 * max(view.y, 0.12)));
            received += reach;
        }

        glint /= 1.0 + Luminance(glint) / 1.5;
        received /= 1.0 + Luminance(received) * 0.2;
        color += glint * saturate(dot(rings.xy, rings.xy) * 400.0) + (received * 0.03 + color * 1.2) * rings.z;
    }

    return float4(color * water, water);
}

// ---------------------------------------------------------------------------------------------------------------
// Pétillement du sol, filets sur les façades
// ---------------------------------------------------------------------------------------------------------------

// Pétillement du sol sous l'averse : sous une forte pluie, des centaines de gouttes par mètre carré et par seconde font chacune une
// couronne d'un centimètre qui vit moins d'un dixième de seconde. Trop nombreuses pour être tirées une à une : une case de 4 cm du monde
// porte une goutte à la fois, à une place et un instant tirés à chaque cycle, environ une fois par seconde, soit une cinquantaine de
// couronnes vivantes par mètre carré. Sa lumière est le reflet que l'eau renvoie à cet endroit : la traînée d'un néon bouillonne, le
// bitume sombre reste sombre (ce n'est pas du sel). Chaque tache s'étale au moins sur son pixel, long dans le sens du regard : plus fine,
// elle semait le sol de tirets d'un pixel de haut. Quand le pixel approche de la case, leur moyenne.
// ahead : sens du regard au sol ; pixel : taille du pixel dans ce sens, puis en travers (m).
float ImpactFizz(float2 xz, float2 ahead, float2 pixel)
{
    const float cell = 0.04;
    const float life = 0.08;
    const float mean = 0.005;
    float far = smoothstep(cell * 0.25, cell * 0.7, pixel.x);
    if (far >= 1.0)
    {
        return mean;
    }

    float2 c = floor(xz / cell);
    uint seed = HashU(asuint(c.x) * 73856093u ^ asuint(c.y) * 19349663u);
    float period = lerp(0.45, 1.1, RainRandom(seed, 81u));
    float clock = Time / period + RainRandom(seed, 82u);
    float cycle = floor(clock);
    float age = (clock - cycle) * period / life;
    float near = 0.0;
    if (age < 1.0)
    {
        uint drop = HashU(seed ^ ((uint)cycle * 2654435761u));
        float2 miss = xz - (c + 0.25 + 0.5 * float2(RainRandom(drop, 83u), RainRandom(drop, 84u))) * cell;
        float radius = lerp(0.005, 0.015, RainRandom(drop, 85u)) * (0.6 + 0.8 * sqrt(age));
        float2 along = float2(dot(miss, ahead), miss.x * ahead.y - miss.y * ahead.x);
        float2 spread = radius * radius + 0.5 * pixel * pixel;
        float2 f = xz / cell - c;
        float2 inside = saturate(f * (1.0 - f) * 8.0);
        near = exp(-dot(along * along, 1.0 / spread)) * radius * radius / sqrt(spread.x * spread.y) * inside.x * inside.y
            * (0.25 + 1.5 * RainRandom(drop, 87u) * RainRandom(drop, 88u)) * (1.0 - age);
    }

    return lerp(near, mean, far);
}

// Module0 : x = force des filets, y = force du pétillement, z = force des ronds dans l'eau.
float4 RunoffPS(FullscreenOut input) : SV_Target
{
    int3 pixel = int3(input.Position.xy, 0);
    float depth = SceneDepth.Load(pixel);
    if (depth >= 1.0)
    {
        return 0.0;
    }

    float4 packedNormal = GNormal.Load(pixel);
    float wet = packedNormal.z * Weather.y;
    if (wet < 0.02)
    {
        return 0.0;
    }

    float3 n = DecodeNormal(packedNormal.xy);
    float3 world = WorldFromDepth(input.UV, depth);
    float distance = length(world - CameraPos);
    if (distance > 110.0)
    {
        return 0.0;
    }

    // Dans l'eau d'une flaque, sauf à l'abri : des ronds, pas de pétillement.
    bool rained = n.y > 0.7 && world.y > ShelterHeight(Shelter, world.xz) - 0.01;
    float water = rained && distance < RingFadeEnd ? RingWater(pixel) : 0.0;
    [branch]
    if (water > 0.0)
    {
        return WaterRings(pixel, input.UV, world, distance, water);
    }

    // Pétillement de tout ce qui regarde le ciel sous la pluie, sauf à l'abri. Sa lumière : le reflet que l'eau renvoie déjà à cet
    // endroit, un peu étalé (les lames d'une couronne se tournent dans tous les sens). Invisible sur le bitume sombre, il s'allume dans
    // les traînées des néons et des lampes. Diviser l'image par l'albédo prenait le reflet pour de la lumière reçue, multipliée par 17.
    float3 fizz = 0.0;
    if (rained && distance < 30.0)
    {
        // Taille d'un pixel sur la surface, allongée quand le regard rase.
        float3 toPoint = world - CameraPos;
        float grazing = max(abs(dot(n, toPoint)) / distance, 0.05);
        float size = 1.0 / PixelsPerMeter(distance);
        float amount = ImpactFizz(world.xz, toPoint.xz * rsqrt(max(dot(toPoint.xz, toPoint.xz), 1e-4)), float2(size / grazing, size))
            * (1.0 - smoothstep(18.0, 30.0, distance)) * saturate(wet * 1.4) * Weather.x;
        float3 reflected = SceneCopy.Load(pixel).rgb * 0.5 + BlurMid.SampleLevel(LinearClamp, input.UV, 0.0).rgb * 0.5;
        reflected /= 1.0 + Luminance(reflected) / 4.0;
        fizz = reflected * amount * Module0.y;
    }

#ifdef MAUS_LIGHT
    return float4(fizz, 0.0);
#else
    if (abs(n.x) <= 0.7 || abs(world.x) <= StreetShape.w - 1.0 || world.y >= 14.0)
    {
        return float4(fizz, 0.0);
    }

    // Sur les façades : des filets qui descendent, inégaux et plus nombreux vers le bas, là où toute la pluie du dessus arrive.
    float mip = clamp(log2(distance * 0.4 + 1.0), 0.0, 5.0);
    float wall = world.z * 0.4 + (world.x > 0.0 ? 0.37 : 0.0);
    float meander = FlowTile.SampleLevel(LinearWrap, float2(wall * 0.7, world.y / 7.0), 2.0).r - 0.5;
    float2 fast = float2(wall + meander * 0.05, (world.y + Time * 1.7) / 5.0);
    float2 slow = float2(wall * 1.6 + 0.17 - meander * 0.05, (world.y + Time * 0.8) / 3.0);
    float a = StreakTile.SampleLevel(LinearWrap, fast, mip * 0.5);
    float b = StreakTile.SampleLevel(LinearWrap, slow, mip * 0.5);
    float streak = saturate(a + b * 0.6);
    float2 shift = float2((a - b) * 0.0045, 0.0) / (1.0 + distance * 0.035);
    float mask = streak * 0.55 * (0.45 + 0.55 * saturate(1.0 - world.y / 14.0));
    mask *= saturate(wet * 1.4) * (1.0 - smoothstep(60.0, 110.0, distance)) * Module0.x;
    if (mask <= 0.003)
    {
        return float4(fizz, 0.0);
    }

    float3 moved = SceneCopy.SampleLevel(LinearClamp, input.UV + shift, 0.0).rgb;
    float3 glow = BlurMid.SampleLevel(LinearClamp, input.UV + shift * 4.0, 0.0).rgb + BlurWide.SampleLevel(LinearClamp, input.UV, 0.0).rgb * 0.6;
    float sparkle = streak * streak * 0.5;
    return float4(moved * mask + glow * sparkle * saturate(mask * 2.0) * 0.55 + fizz, mask);
#endif
}
