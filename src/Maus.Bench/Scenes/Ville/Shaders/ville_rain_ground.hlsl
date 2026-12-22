// Benchmark MAUS, ville : l'eau au sol et sur les murs (module VilleRain). Anneaux dans les flaques, ruissellement, caniveaux. Les
// anneaux viennent des vrais impacts : près de la caméra, des ondulations du processeur lues par ville_water.hlsli ; plus loin, hors de
// leur fenêtre, des impacts tirés par la carte, qui font aussi les couronnes. Rien n'est dessiné sur une géométrie propre : chaque pixel retrouve sa surface par la profondeur et déforme l'image déjà
// éclairée, comme le fait une eau qui bouge. Ces passes tournent sans profondeur attachée, puisqu'elles la lisent.
#include "ville_rain_common.hlsli"
#include "ville_water.hlsli"

StructuredBuffer<float4> Hits : register(t0);
Texture2D<float> Shelter : register(t0);     // ruissellement seulement : les anneaux lisent Hits au même registre
Texture2D<float4> BlurWide : register(t1);
Texture2D<float4> BlurMid : register(t2);
Texture2D<float4> SceneCopy : register(t3);
Texture2D<float4> GAlbedo : register(t4);
Texture2D<float4> GNormal : register(t5);
Texture2D<float4> FlowTile : register(t6);
Texture2D<float> StreakTile : register(t7);

// ---------------------------------------------------------------------------------------------------------------
// Anneaux nets : ceux des impacts publiés par le processeur (un échantillon des mêmes impacts que ses ondulations), et ceux des impacts
// tirés par la carte hors de la fenêtre des ondulations. Les ondulations seules font un clapot serré où l'on ne distingue plus un
// anneau : ces anneaux-là le ponctuent.
// ---------------------------------------------------------------------------------------------------------------

struct RingPixel
{
    float4 Position : SV_Position;
    nointerpolation float4 Centre : TEXCOORD0;  // centre (xyz), rayon maximal (w)
    nointerpolation float2 Wave : TEXCOORD1;    // âge, force
};

// Anneaux des impacts tirés par la carte, là où les ondulations du processeur ne vont pas. Module0 : x = part des impacts qui font un
// anneau (1 = tous), y = force, z = nombre d'impacts tirés (les filets qui suivent gardent tous leur anneau : le processeur ne les connaît pas).
RingPixel RingVS(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    RingPixel o = (RingPixel)0;
    o.Position = float4(0.0, 0.0, -1.0, 1.0);
    float4 hit = Hits[instance];
    uint seed = HashU(asuint(hit.x) ^ asuint(hit.z));
    float distance = length(hit.xyz - CameraPos);
    float share = instance < (uint)Module0.z ? 1.0 - RippleShare(hit.xz) : 1.0;
    if (hit.w >= 1.0 || distance > 55.0 || share <= 0.0 || RainRandom(seed, 3u) > Module0.x)
    {
        return o;
    }

    float radius = lerp(0.09, 0.24, RainRandom(seed, 1u));
    float2 corner = RainQuad[vertex];
    float3 world = hit.xyz + float3(corner.x, 0.0, corner.y) * radius * 1.3;
    o.Position = mul(float4(world, 1.0), ViewProjNoJitter);
    o.Centre = float4(hit.xyz, radius);
    o.Wave = float2(hit.w, Module0.y * share * (1.0 - smoothstep(20.0, 45.0, distance)));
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

    // Plus l'eau est lisse et plus l'anneau se lit : presque rien sur l'asphalte rugueux, tout dans une flaque.
    float4 normal = GNormal.Load(pixel);
    float roughness = GAlbedo.Load(pixel).a;
    float puddle = lerp(0.22, 1.0, (1.0 - smoothstep(0.12, 0.5, roughness))) * saturate(normal.z * 1.5);

    // Le reflet se déplace avec la pente de l'eau. Vu de loin et de biais, le déplacement se lit surtout en hauteur.
    float2 direction = delta / max(r, 0.001);
    float2 shift = float2(direction.x, -direction.y) * slope * float2(0.010, 0.030) / (1.0 + distance * 0.08);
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
// Ruissellement, caniveaux, filets sur les façades
// ---------------------------------------------------------------------------------------------------------------

float2 FlowGradient(float2 uv, float mip)
{
    return FlowTile.SampleLevel(LinearWrap, uv, mip).rg * 2.0 - 1.0;
}

// Pétillement du sol sous l'averse : sous une forte pluie, des centaines de gouttes par mètre carré et par seconde font chacune une
// couronne d'un centimètre qui vit moins d'un dixième de seconde. Trop nombreuses pour être tirées une à une : une case de 4 cm du monde
// porte une goutte à la fois, à une place et un instant tirés à chaque cycle, environ une fois par seconde, soit une cinquantaine de
// couronnes vivantes par mètre carré. Sa lumière est le reflet que l'eau renvoie à cet endroit : la traînée d'un néon bouillonne, le
// bitume sombre reste sombre (ce n'est pas du sel). Plus loin qu'une case par pixel, leur moyenne.
// footprint : taille d'un pixel sur le sol (m).
float ImpactFizz(float2 xz, float footprint)
{
    const float cell = 0.04;
    const float life = 0.08;
    float far = smoothstep(cell * 0.25, cell * 0.7, footprint);
    float mean = 0.0024;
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
        float2 centre = (c + 0.15 + 0.7 * float2(RainRandom(drop, 83u), RainRandom(drop, 84u))) * cell;
        float radius = lerp(0.005, 0.015, RainRandom(drop, 85u)) * (0.6 + 0.8 * sqrt(age));
        float soft = max(footprint * 0.7, 0.002);
        float d = length(xz - centre);
        // Une tache claire qui s'étale, au bord plus vif d'un côté que de l'autre (la couronne penche), et plus ou moins forte selon
        // la goutte : pas un anneau dessiné.
        float2 toward = (xz - centre) / max(d, 1e-4);
        float lean = 0.55 + 0.45 * dot(toward, float2(cos(RainRandom(drop, 86u) * 6.283), sin(RainRandom(drop, 86u) * 6.283)));
        float rim = exp(-pow((d - radius * 0.75) / soft, 2.0)) * lean * 0.6 + saturate(1.0 - d / (radius * 0.7 + soft)) * 0.8;
        float strength = 0.25 + 0.75 * RainRandom(drop, 87u) * RainRandom(drop, 88u) * 2.0;
        near = rim * strength * saturate(radius * radius / ((radius + soft) * (radius + soft))) * (1.0 - age);
    }

    return lerp(near, mean, far);
}

// Module0 : x = force, y = force des anneaux du processeur, z = force du pétillement.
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

    float mip = clamp(log2(distance * 0.4 + 1.0), 0.0, 5.0);
    float distanceFade = 1.0 - smoothstep(60.0, 110.0, distance);
    float nearFade = 1.0 / (1.0 + distance * 0.035);
    float2 shift = 0.0;
    float mask = 0.0;
    float sparkle = 0.0;

    // Pétillement de tout ce qui regarde le ciel sous la pluie, sauf à l'abri. Sa lumière : le reflet que l'eau renvoie déjà à cet
    // endroit, un peu étalé (les lames d'une couronne se tournent dans tous les sens). Invisible sur le bitume sombre, il s'allume dans
    // les traînées des néons et des lampes. Diviser l'image par l'albédo prenait le reflet pour de la lumière reçue, multipliée par 17.
    float3 fizz = 0.0;
    if (n.y > 0.7 && distance < 30.0 && world.y > ShelterHeight(Shelter, world.xz) - 0.01)
    {
        // Taille d'un pixel sur la surface, allongée quand le regard rase.
        float grazing = max(abs(dot(n, normalize(CameraPos - world))), 0.08);
        float footprint = 1.0 / (PixelsPerMeter(distance) * sqrt(grazing));
        float amount = ImpactFizz(world.xz, footprint) * (1.0 - smoothstep(18.0, 30.0, distance)) * saturate(wet * 1.4) * Weather.x;
        float3 reflected = SceneCopy.Load(pixel).rgb * 0.5 + BlurMid.SampleLevel(LinearClamp, input.UV, 0.0).rgb * 0.5;
        reflected /= 1.0 + Luminance(reflected) / 4.0;
        fizz = reflected * amount * Module0.z;
    }

    if (n.y > 0.7 && world.y < 0.3)
    {
        // Sur la chaussée : l'eau glisse vers le bord (bombement de la route) et le long de la rue. Le long de la bordure, elle court.
        float side = world.x >= 0.0 ? 1.0 : -1.0;
        float curb = StreetShape.x - abs(world.x);
        float2 sheetA = FlowTile.SampleLevel(LinearWrap, float2(world.x / 1.9 - side * Time * 0.12, (world.z - Time * 0.28) / 3.3), mip).xy * 2.0 - 1.0;
        float4 sheet = FlowTile.SampleLevel(LinearWrap, float2(world.x / 3.7 - side * Time * 0.07, world.z / 6.1 - Time * 0.05), mip);
        float film = smoothstep(0.42, 0.72, sheet.b);

        float gutterWidth = 0.20 + 0.22 * sheet.a;
        float gutter = (world.y < 0.05 && curb > -0.02) ? 1.0 - smoothstep(gutterWidth * 0.4, gutterWidth, curb) : 0.0;
        float2 streamA = float2(0.0, 0.0);
        float streamNoise = 0.0;
        if (gutter > 0.0)
        {
            streamA = FlowGradient(float2(world.x * 1.3, (world.z - Time * 1.15) / 1.1), mip);
            float4 fine = FlowTile.SampleLevel(LinearWrap, float2(world.x * 2.9 + 0.31, (world.z - Time * 1.75) / 0.55), mip);
            streamA += fine.xy * 2.0 - 1.0;
            streamNoise = fine.a;
        }

        shift = (sheetA * film * float2(0.0022, 0.0075) + streamA * gutter * float2(0.0035, 0.0105)) * nearFade;
        mask = max(gutter * 0.85, film * 0.22);
        sparkle = pow(saturate(streamNoise * 1.25), 7.0) * gutter * 2.2 + pow(saturate(sheet.a * 1.2), 9.0) * film * 0.5;

        // Anneaux des vrais impacts : la pente de l'eau, en travers et dans le sens du regard, déplace le reflet. Une flaque les montre
        // tous, le bitume mouillé à peine. Le reflet s'étire en hauteur quand le regard rase, d'où l'écart entre les deux axes.
        float share = RippleShare(world.xz);
        if (share > 0.0)
        {
            // Un niveau plus lisse que celui du pixel : le déplacement amplifie le détail fin, qui ferait sinon fourmiller le reflet.
            float2 slope = RippleSlope(world.xz, distance * 2.0);
            float2 ahead = ViewAhead();
            float2 view = float2(dot(slope, float2(-ahead.y, ahead.x)), dot(slope, ahead));
            // L'eau d'après la grille, ou d'après la surface lisse et mouillée là où la grille ne va pas (la ruelle a ses flaques à elle).
            // Sur la nappe mince du bitume mouillé, les rides restent courtes et amorties, mais elles font frémir la traînée d'un néon :
            // un tiers de ce qu'une flaque montre.
            float smooth = (1.0 - smoothstep(0.06, 0.3, GAlbedo.Load(pixel).a)) * saturate(wet);
            float water = lerp(0.33, 1.0, max(PuddleAmount(WaterDepth(world.xz)), smooth)) * Module0.y;
            float2 ripple = clamp(view * float2(0.055, -0.12) * water, -0.007, 0.007);
            shift += ripple;
            mask = max(mask, share * water * 0.9);
            sparkle += saturate(length(ripple) * 80.0) * share * water * 0.2;
        }
    }
#ifndef MAUS_LIGHT
    else if (abs(n.x) > 0.7 && abs(world.x) > StreetShape.w - 1.0 && world.y < 14.0)
    {
        // Sur les façades : des filets qui descendent, inégaux et plus nombreux vers le bas, là où toute la pluie du dessus arrive.
        float wall = world.z * 0.4 + (world.x > 0.0 ? 0.37 : 0.0);
        float meander = FlowTile.SampleLevel(LinearWrap, float2(wall * 0.7, world.y / 7.0), 2.0).r - 0.5;
        float2 fast = float2(wall + meander * 0.05, (world.y + Time * 1.7) / 5.0);
        float2 slow = float2(wall * 1.6 + 0.17 - meander * 0.05, (world.y + Time * 0.8) / 3.0);
        float a = StreakTile.SampleLevel(LinearWrap, fast, mip * 0.5);
        float b = StreakTile.SampleLevel(LinearWrap, slow, mip * 0.5);
        float streak = saturate(a + b * 0.6);
        shift = float2((a - b) * 0.0045, 0.0) * nearFade;
        mask = streak * 0.55 * (0.45 + 0.55 * saturate(1.0 - world.y / 14.0));
        sparkle = streak * streak * 0.5;
    }
#endif
    else
    {
        return float4(fizz, 0.0);
    }

    mask *= saturate(wet * 1.4) * distanceFade * Module0.x;
    if (mask <= 0.003)
    {
        return float4(fizz, 0.0);
    }

    float3 moved = SceneCopy.SampleLevel(LinearClamp, input.UV + shift, 0.0).rgb;
    float3 glow = BlurMid.SampleLevel(LinearClamp, input.UV + shift * 4.0, 0.0).rgb + BlurWide.SampleLevel(LinearClamp, input.UV, 0.0).rgb * 0.6;
    return float4(moved * mask + glow * sparkle * saturate(mask * 2.0) * 0.55 + fizz, mask);
}
