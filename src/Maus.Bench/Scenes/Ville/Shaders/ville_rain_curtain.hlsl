// Benchmark MAUS, ville : rideaux d'eau qui tombent des bords (module VilleRain) : stores, balcons, paliers, climatiseurs, corniches.
// Une rangée de filets d'un ou deux millimètres, continus sous le bord, qui se brisent en gouttes en tombant. Chaque rideau est un plan
// vertical sous son bord ; les filets y sont calculés pixel par pixel, filtrés selon la place qu'ils prennent à l'écran. Rien ne dépend
// de l'image précédente : la chute ne dépend que du temps.
#include "ville_rain_light.hlsli"

// Trois nombres par rideau : début du bord (xyz) et débit (w) ; fin du bord (xyz) et tirage (w) ; bas de la chute (x), écart entre deux
// filets (y).
StructuredBuffer<float4> Curtains : register(t0);
Texture2D<float4> BlurWide : register(t4);

static const float Gravity = 9.81;

// Module0 : demi-pose (s), lumières de la ruelle, force, distance où les rideaux s'effacent (m).
static const int CurtainColumns = 3;
static const int CurtainRows = 8;

struct CurtainPixel
{
    float4 Position : SV_Position;
    float2 Sheet : TEXCOORD0;                     // le long du bord (m), chute sous le bord (m)
    float3 Light : TEXCOORD1;                     // lumière renvoyée par l'eau en ce point
    nointerpolation float4 Info : TEXCOORD2;      // débit, tirage, écart entre deux filets, pixels par mètre au centre
};

CurtainPixel CurtainVS(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    CurtainPixel o = (CurtainPixel)0;
    o.Position = float4(0.0, 0.0, -1.0, 1.0);
    float4 start = Curtains[instance * 3u];
    float4 end = Curtains[instance * 3u + 1u];
    float4 fall = Curtains[instance * 3u + 2u];
    float3 middle = 0.5 * (start.xyz + end.xyz);
    middle.y = 0.5 * (start.y + fall.x);
    float distance = length(middle - CameraPos);
    float reach = Module0.w;
    if (distance > reach + 0.5 * length(end.xyz - start.xyz) + 0.5 * (start.y - fall.x))
    {
        return o;
    }

    // Grille de 3 × 8 cases : la lumière, calculée à chaque sommet, suit le cône d'un lampadaire le long d'une longue chute.
    uint cell = vertex / 6u;
    float2 corner = RainQuad[vertex % 6u] * 0.5 + 0.5;
    float u = ((cell % (uint)CurtainColumns) + corner.x) / CurtainColumns;
    float v = ((cell / (uint)CurtainColumns) + corner.y) / CurtainRows;
    // Plus de cases en haut, où les filets sont continus et la lumière change vite sous le bord.
    v = v * v;
    float height = start.y - fall.x;
    float3 world = lerp(start.xyz, end.xyz, u);
    world.y = start.y - v * height;
    o.Position = mul(float4(world, 1.0), ViewProjNoJitter);
    o.Sheet = float2(u * length(end.xyz - start.xyz), v * height);
    float near = smoothstep(0.4, 1.2, length(world - CameraPos));
    float away = 1.0 - smoothstep(reach * 0.75, reach, length(world - CameraPos));
    o.Light = RainLight(world, (uint)Module0.y) * near * away;
    o.Info = float4(start.w, end.w, fall.y, PixelsPerMeter(distance));
    return o;
}

// Bruit de valeur en une dimension, lissé.
float Noise1(float x, uint salt)
{
    float i = floor(x);
    float f = x - i;
    float a = RainRandom((uint)(int)i, salt);
    float b = RainRandom((uint)(int)(i + 1.0), salt);
    return lerp(a, b, f * f * (3.0 - 2.0 * f));
}

// Eau d'un filet à la hauteur donnée sous le bord, au temps présent, vue pendant la pose : continue sous le bord, puis une file de
// gouttes qui s'écartent en accélérant. Une goutte quitte le bord à des instants tirés ; on la voit à la hauteur où elle est pendant la
// pose, étirée par sa vitesse. Rien ne dépend de l'image précédente.
float StreamWater(float drop, uint stream, float strength)
{
    float fall = sqrt(2.0 * max(drop, 0.0) / Gravity);
    float emitted = Time - fall;
    // Hauteur où le filet se brise, propre à chaque filet et plus basse quand il porte peu d'eau.
    float breakAt = lerp(0.05, 0.35, RainRandom(stream, 31u)) * (0.4 + strength);
    float broken = smoothstep(breakAt * 0.5, breakAt * 1.5, drop);
    float rate = lerp(2.5, 9.0, RainRandom(stream, 32u)) * (0.6 + 0.6 * strength);

    // Gouttes : la plus proche dans le temps d'émission. La pose couvre Module0.x × 2 en temps d'émission ; la goutte elle-même
    // (4 mm) un peu plus, près du bord où elle va lentement. Instants et tailles inégaux : un chapelet, pas des tirets réguliers.
    float x = emitted * rate;
    float k = floor(x);
    float best = 1e3;
    float size = 1.0;
    [unroll]
    for (int j = 0; j <= 1; j++)
    {
        float index = k + j;
        uint drip = (uint)(int)index ^ (stream * 977u);
        float at = index + 0.95 * (RainRandom(drip, 36u) - 0.5);
        float gap = abs(x - at);
        if (gap < best)
        {
            best = gap;
            size = RainRandom(drip, 37u) < 0.3 ? 0.0 : lerp(0.35, 1.0, RainRandom(drip, 38u));
        }
    }

    float speed = max(Gravity * fall, 0.3);
    float halfSpan = (Module0.x + 0.002 / speed) * rate;
    float drops = 1.0 - smoothstep(halfSpan * 0.7, halfSpan * 1.3, best);
    // Une goutte étirée sur toute la pose a sa lumière étalée d'autant.
    drops *= saturate(0.004 / (speed * Module0.x * 2.0 + 0.004)) * 8.0 * size;

    // Le débit d'un filet change lentement : il s'arrête parfois un instant.
    float pulse = smoothstep(0.1, 0.4, Noise1(Time * 0.7 + RainRandom(stream, 33u) * 50.0, stream * 3u + 5u));
    return lerp(0.8, saturate(drops), broken) * pulse;
}

float4 CurtainPS(CurtainPixel input) : SV_Target
{
    float along = input.Sheet.x;
    float drop = input.Sheet.y;
    float flow = input.Info.x;
    uint seed = (uint)input.Info.y;
    float spacing = input.Info.z;

    // Place d'un pixel sur le rideau, en mètres le long du bord : de biais, beaucoup de filets se rangent dans un même pixel.
    float footprint = max(abs(ddx(along)) + abs(ddy(along)), 1e-4);
    float pixelMeters = 1.0 / max(input.Info.w, 1.0);
    const float streamWidth = 0.0025;

    float water;
    float cellIndex = floor(along / spacing);
    if (footprint < spacing * 0.6)
    {
        // Filets un à un : chacun à sa place dans sa case, plus ou moins chargé, adouci à la taille d'un pixel.
        water = 0.0;
        [unroll]
        for (int k = -1; k <= 1; k++)
        {
            float index = cellIndex + k;
            uint stream = seed * 131u + (uint)(int)index;
            float centre = (index + 0.2 + 0.6 * RainRandom(stream, 34u)) * spacing;
            float strength = RainRandom(stream, 35u);
            if (strength < 0.4)
            {
                continue;
            }

            float sigma = max(streamWidth * (0.6 + 0.6 * strength), max(footprint, pixelMeters) * 0.6);
            float x = (along - centre) / sigma;
            float wide = streamWidth * (0.6 + 0.6 * strength) / sigma;
            water += exp(-x * x * 2.0) * wide * StreamWater(drop, stream, strength) * strength;
        }
    }
    else
    {
        // De loin ou de biais : la moyenne des filets, pas de motif qui grouille.
        uint stream = seed * 131u + (uint)(int)cellIndex;
        water = saturate(streamWidth / spacing * footprint / pixelMeters) * 0.6 * StreamWater(drop, stream, 0.6);
    }

    water *= flow * Module0.z;
    float2 uv = input.Position.xy * InvResolution;
    float3 surround = BlurWide.SampleLevel(LinearClamp, uv, 0.0).rgb;
    surround /= 1.0 + Luminance(surround) * 2.0;
    // La couleur de l'eau est celle de la lumière qui la traverse (lanternes, vitrine) : l'image alentour n'en donne qu'une trace.
    // RainLight est à l'échelle physique depuis la nouvelle RainPhase : même gain d'image que les gouttes (DropLightScale).
    float3 light = input.Light * 0.8 + surround * 0.04;
    return float4(light * water * 1.6, saturate(water * 0.3));
}
