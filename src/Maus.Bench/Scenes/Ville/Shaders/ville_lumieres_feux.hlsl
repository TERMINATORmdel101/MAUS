// Benchmark MAUS, ville : feux des voitures lointaines (module VilleLighting). Rien que la lumière, floue, sans carrosserie :
// un point vif et un halo large, plus doux avec la distance. Passe 5 ; le reflet dans le sol mouillé est fait source par source en
// passe 6 (ville_reflections_lamps.hlsl). Deux dessins : le cœur, qui écrit la profondeur (la brume de la passe 7 le traite alors comme
// une surface à sa distance, au lieu de l'éteindre), puis le halo, transparent. Le mode « dans le sol » (Module0.x) reste disponible. Positions calculées en C# d'après le
// temps seul (VilleTraffic) ; les faisceaux des phares sont dans ville_lumieres_phares.hlsl.
#include "ville_common.hlsli"

struct CarLamp
{
    float4 PositionSize;    // position, demi-taille du feu ; tache : centre au sol, demi-largeur
    float4 Color;           // luminance au centre ; w = 0 phare, 1 feu arrière ; tache : demi-longueur
    float4 Direction;       // sens où le feu éclaire
};

StructuredBuffer<CarLamp> CarLamps : register(t0);

// Module0.x = 1 dans le sol ; Module0.y = 1 pour le cœur, 2 pour le halo ; Module0.z = force (plus forte dans le sol, voir VilleLighting).

struct LampPixel
{
    float4 Position : SV_Position;
    float2 Offset : TEXCOORD0;      // mètres depuis le centre, dans le plan de l'écran
    float3 Color : TEXCOORD1;       // luminance du point vif
    float3 Sizes : TEXCOORD2;       // écart du point vif, écart du halo, force du halo
};

// Deux triangles, puis les mêmes dans l'autre sens : le miroir ne garde qu'un sens (CullMode.Front) et en dessine donc deux sur quatre ;
// l'image, qui ne trie pas les faces, n'en dessine que les six premiers sommets.
static const float2 Corners[12] =
{
    float2(-1, -1), float2(1, 1), float2(1, -1), float2(-1, -1), float2(-1, 1), float2(1, 1),
    float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1),
};

LampPixel LampVS(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    CarLamp lamp = CarLamps[instance];
    float3 center = lamp.PositionSize.xyz;
    float4 clip = mul(float4(center, 1.0), ViewProj);
    float distance = max(clip.w, 1.0);

    // Taille d'un pixel à cette distance : le point vif n'est jamais plus fin qu'un pixel et demi, sinon il scintille. L'image dans le sol
    // est en demi-résolution : ses pixels y sont deux fois plus grands.
    float pixel = (2.0 + 2.0 * Module0.x) * distance / (Proj._22 * Resolution.y);
    float size = lamp.PositionSize.w;
    float core = max(size * 0.6, 1.5 * pixel);
    float halo = core * 3.5 + 0.004 * distance;

    // Un phare se voit surtout de face ; un feu arrière s'étale davantage. De côté, un reste ; de l'autre côté, rien : la voiture, qu'on
    // ne dessine pas, le cache. Un peu de pluie entre lui et l'objectif.
    float3 toCamera = normalize(CameraPos - center);
    float facing = dot(lamp.Direction.xyz, toCamera);
    float hidden = smoothstep(-0.25, 0.1, facing);
    float beam = hidden * (lamp.Color.w < 0.5 ? 0.05 + 0.95 * pow(saturate(facing), 4.0) : 0.12 + 0.88 * saturate(facing));
    float air = exp(-distance / 350.0);
    float energy = (size * 0.6) * (size * 0.6) / (core * core);

    float2 corner = Corners[vertex];
    float extent = halo * 3.0;
    LampPixel o;
    o.Position = clip + float4(corner * extent * float2(Proj._11, Proj._22), 0.0, 0.0);
    o.Offset = corner * extent;
    o.Color = lamp.Color.rgb * beam * air * energy * Module0.z;
    // Halo de la pluie autour du feu : quatre millièmes du feu nu, quelle que soit la taille du point vif ; un peu plus dans l'eau.
    o.Sizes = float3(core, halo, 0.004 * (1.0 + 0.5 * Module0.x) / energy);
    return o;
}

float4 LampPS(LampPixel input) : SV_Target
{
    float r2 = dot(input.Offset, input.Offset);
    float core = exp(-r2 / (2.0 * input.Sizes.x * input.Sizes.x));
    float halo = exp(-r2 / (2.0 * input.Sizes.y * input.Sizes.y)) * input.Sizes.z;

    // Cœur : là où le point vif l'emporte nettement, jusqu'à environ deux écarts de son centre.
    bool inCore = core > 0.13;
    if (inCore != (Module0.y < 1.5))
    {
        discard;
    }

    return float4(input.Color * (core + halo), 0.0);
}
