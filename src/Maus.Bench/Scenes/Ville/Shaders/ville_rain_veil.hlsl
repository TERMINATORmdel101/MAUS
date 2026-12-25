// Benchmark MAUS, ville : voiles de pluie en profondeur (module VilleRain), au-delà de ce que les gouttes une à une peuvent couvrir.
// Calculés en demi-résolution : des plans ancrés dans la ville, traversés pixel par pixel, portant des stries lointaines et de grands
// rideaux poussés par le vent. Leur couleur vient de la lumière de l'air et de l'image floue derrière eux.
#include "ville_rain_common.hlsli"

Texture2D<float4> DownSource : register(t0);
Texture2D<float4> BlurWide : register(t1);
Texture2D<float4> AirAtlas : register(t2);
Texture2D<float4> GAlbedo : register(t4);
Texture2D<float4> GNormal : register(t5);
Texture2D<float4> FlowTile : register(t6);
Texture2D<float> StreakTile : register(t7);

// Réduction de l'image (cinq lectures). Module0.xy = taille d'un pixel de la source. L'alpha sert à l'eau des trous (WaterRings). Module0.z :
// 1, part d'eau dormante, lue sur la surface dessinée, quatre pixels sur seize ; 0, la même, réduite comme la couleur ; 2, le point le plus
// sombre de la source ; 3, le plus sombre de son alpha.
float4 DownPS(FullscreenOut input) : SV_Target
{
    const float2 taps[5] = { float2(0.0, 0.0), float2(-1.0, -1.0), float2(1.0, -1.0), float2(-1.0, 1.0), float2(1.0, 1.0) };
    float4 sum = 0.0;
    float dark = 1.0;
    [unroll]
    for (uint k = 0u; k < 5u; k++)
    {
        float4 tap = DownSource.SampleLevel(LinearClamp, input.UV + Module0.xy * taps[k], 0.0);
        sum += tap * (k == 0u ? 0.5 : 0.125);
        dark = min(dark, Module0.z > 2.0 ? tap.a : min(tap.r, min(tap.g, tap.b)));
    }

    [branch]
    if (Module0.z > 1.0)
    {
        sum.a = dark;
    }
    else if (Module0.z > 0.0)
    {
        int2 corner = int2(input.UV / InvResolution) - 2;
        const int2 spots[4] = { int2(0, 1), int2(2, 0), int2(1, 3), int2(3, 2) };
        sum.a = 0.0;
        [unroll]
        for (uint i = 0u; i < 4u; i++)
        {
            int3 pixel = int3(corner + spots[i], 0);
            sum.a += StillWater(GNormal.Load(pixel).z, GAlbedo.Load(pixel).a) * 0.25;
        }
    }

    return min(sum, float4(40.0, 40.0, 40.0, 1.0));
}

// Tuile de stries : 8 m sur 16 m, à 64 texels par mètre.
static const float2 TileMeters = float2(8.0, 16.0);
static const float TexelsPerMeter = 64.0;

// Sens d'où vient la lumière en un point de l'air, d'après la pente de la grille (elle croît vers la source), et part renvoyée vers la
// caméra : une pluie lointaine vue à contre-jour d'un lampadaire brille, vue de côté elle reste un voile discret. Même loi que les
// gouttes (RainPhase), sans les sources une à une.
float VeilPhase(float3 p, float3 ray)
{
    float here = Luminance(ReadAirLight(AirAtlas, p));
    float3 slope = float3(
        Luminance(ReadAirLight(AirAtlas, p + float3(0.75, 0.0, 0.0))) - here,
        Luminance(ReadAirLight(AirAtlas, p + float3(0.0, 1.0, 0.0))) - here,
        Luminance(ReadAirLight(AirAtlas, p + float3(0.0, 0.0, 1.0))) - here);
    float size = length(slope);
    if (size < here * 0.02 + 1e-6)
    {
        return RainPhaseVeil(0.0);
    }

    // Bornée : un voile est la moyenne de gouttes vues sous des angles variés, et la grille de l'air est floue. Sans borne, la pluie
    // lointaine devant les lampadaires ferait un drap blanc.
    return RainPhaseVeil(dot(ray, slope / size));
}

// Brume d'éclaboussures : au ras du sol, sur 25 cm, l'averse soulève une poussière d'eau qui prend la lumière des lampes. Le rayon la
// traverse entre la caméra et ce qu'il touche.
float3 GroundSpray(float3 ray, float4 reach)
{
    const float top = 0.25;
    if (ray.y > -0.002 || CameraPos.y <= top)
    {
        return 0.0.xxx;
    }

    // Trajet de chacun des quatre pixels dans la couche, puis leur moyenne : un mât devant le sol n'ôte au bloc que sa part de brume. Une
    // moyenne des distances la lui ôterait presque toute.
    float enter = (CameraPos.y - top) / -ray.y;
    float inside = dot(clamp(min(reach, 80.0) - enter, 0.0, top / -ray.y), 0.25);
    if (inside <= 0.0)
    {
        return 0.0.xxx;
    }

    float3 p = CameraPos + ray * (enter + inside * 0.5);
    p.y = 0.12;
    float3 light = ReadAirLight(AirAtlas, p + float3(0.0, 0.4, 0.0)) * VeilPhase(p + float3(0.0, 0.4, 0.0), ray);
    float fade = 1.0 - smoothstep(30.0, 70.0, enter);
    return light * min(inside, 6.0) * 0.0035 * fade;
}

// Un plan de pluie perpendiculaire à l'axe donné (x ou z du monde, signé dans le sens du regard), à la coordonnée planeAt sur cet axe.
float3 VeilPlane(float planeAt, float3 axis, float3 ray, float4 reach, float weight, float3 tint, uint planeId)
{
    float facing = dot(ray, axis);
    if (weight <= 0.0 || facing < 0.05)
    {
        return 0.0.xxx;
    }

    // Part des quatre pixels du bloc qui sont derrière ce plan.
    float visible = dot(saturate((dot(CameraPos, axis) + reach * facing - planeAt) / 5.0), 0.25);
    if (visible <= 0.0)
    {
        return 0.0.xxx;
    }

    float travel = (planeAt - dot(CameraPos, axis)) / facing;
    float3 p = CameraPos + ray * travel;
    float across = dot(p, float3(axis.z, 0.0, -axis.x));
    float windAcross = dot(Module1.xy, axis.zx * float2(1.0, -1.0));
    float windNow = dot(Module1.zw, axis.zx * float2(1.0, -1.0));
    float offset = RainRandom(planeId, 41u);

    // Stries lointaines, penchées par le vent ; elles descendent à la vitesse de la pluie. Le mélange des niveaux suit la distance :
    // loin, il ne reste que leur moyenne, qui passe pour un voile continu.
    float slope = windNow / 7.0;
    float speedHere = lerp(6.5, 8.5, offset);
    float2 tileUV = float2((across + p.y * slope - windAcross) / TileMeters.x + offset * 7.0, (p.y + speedHere * Time) / TileMeters.y + offset * 3.0);
    // Le flou de l'objectif (Module2 : mise au point, cercle de confusion à l'infini) adoucit les stries comme le reste du fond.
    float depth = travel * facing;
    float ppm = PixelsPerMeter(depth) * 0.5;
    float confusion = Module2.y * abs(depth - Module2.x) / max(depth, 0.1) * 0.5;
    float mip = clamp(log2(TexelsPerMeter / max(ppm, 0.5) * max(1.0, confusion)), 0.0, 6.0);
    float streak = StreakTile.SampleLevel(LinearWrap, tileUV, mip);

    // Rideaux : grandes formes lentes, le vent les pousse en travers du regard.
    float2 curtainUV = float2((across - windAcross * 1.4) / 46.0 + offset * 5.0, (p.y + Time * 5.0) / 70.0 + offset * 11.0);
    float curtain = FlowTile.SampleLevel(LinearWrap, curtainUV, 2.0).b;
    float density = saturate((curtain - 0.3) * 2.2);
    density = 0.18 + density * density * 1.5;

    // Rien devant le noir : le voile s'allume dans la lumière des lampes et des enseignes, surtout à contre-jour.
    float3 light = ReadAirLight(AirAtlas, p) * 0.3 * VeilPhase(p, ray) + tint * 0.05;
    return light * (streak * 0.12 + 0.03) * density * weight * visible;
}

// Une famille de plans fixes dans la ville, perpendiculaires à un axe : proches tous les 9 m, relayés par des plans éloignés tous les
// 32 m. Ils défilent avec la caméra.
float3 VeilFamily(float3 axis, uint salt, float3 ray, float4 reach, float3 tint, float share)
{
    float3 sum = 0.0.xxx;
    if (share < 0.02)
    {
        return sum;
    }

#ifdef MAUS_LIGHT
    const int nearCount = 2;
    const int farCount = 2;
#else
    const int nearCount = 5;
    const int farCount = 3;
#endif
    float here = dot(CameraPos, axis);
    float baseNear = floor(here / 9.0);
    [unroll]
    for (int k = 0; k < nearCount; k++)
    {
        float cell = baseNear + 3.0 + k;
        float at = cell * 9.0;
        float d = at - here;
        float weight = smoothstep(24.0, 34.0, d) * (1.0 - smoothstep(52.0, 64.0, d));
        sum += VeilPlane(at, axis, ray, reach, weight, tint, (uint)(int)cell + salt);
    }

    float baseFar = floor(here / 32.0);
    [unroll]
    for (int j = 0; j < farCount; j++)
    {
        float cell = baseFar + 2.0 + j;
        float at = cell * 32.0;
        float d = at - here;
        float weight = smoothstep(32.0, 60.0, d) * (1.0 - smoothstep(110.0, 150.0, d)) * 1.7;
        sum += VeilPlane(at, axis, ray, reach, weight, tint, (uint)(int)cell + salt + 1000u);
    }

    return sum * share;
}

// Module0 : x = force. Module1 : chemin du vent (x, z), vent présent (x, z). Module2 : mise au point (m), cercle de confusion à
// l'infini (pixels de l'image). Deux familles de plans, selon l'axe du monde le plus proche
// du regard, mêlées en douceur quand la caméra tourne vers la ruelle.
float4 VeilPS(FullscreenOut input) : SV_Target
{
    float3 ray = ViewRayDirection(input.UV);

    // À quelle distance le rayon touche la ville, d'après les quatre pixels de l'image entière que couvre celui de la demi-image. Avec un
    // seul, un câble pris un bloc sur deux se découperait en pointillés dans la pluie éclairée, et le bord d'un mât en marches.
    int2 corner = int2(input.Position.xy) * 2;
    float4 reach;
    [unroll]
    for (int q = 0; q < 4; q++)
    {
        float depth = SceneDepth.Load(int3(corner + int2(q & 1, q >> 1), 0));
        reach[q] = depth >= 1.0 ? 1.0e5 : length(WorldFromDepth(input.UV, depth) - CameraPos);
    }

    float3 tint = BlurWide.SampleLevel(LinearClamp, input.UV, 0.0).rgb;
    tint /= 1.0 + Luminance(tint) * 0.6;

    float2 ahead = ViewAhead();
    float3 alongZ = float3(0.0, 0.0, ahead.y >= 0.0 ? 1.0 : -1.0);
    float3 alongX = float3(ahead.x >= 0.0 ? 1.0 : -1.0, 0.0, 0.0);
    float3 sum = VeilFamily(alongZ, 0u, ray, reach, tint, ahead.y * ahead.y);
    sum += VeilFamily(alongX, 5000u, ray, reach, tint, ahead.x * ahead.x);
    sum += GroundSpray(ray, reach);
    return float4(sum * Module0.x, 0.0);
}

// Retour à la pleine résolution, ajouté à l'image.
float4 VeilUpPS(FullscreenOut input) : SV_Target
{
    return float4(DownSource.SampleLevel(LinearClamp, input.UV, 0.0).rgb, 0.0);
}
