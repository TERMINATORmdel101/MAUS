// Benchmark MAUS, ville : faisceaux des phares des voitures lointaines (module VilleLighting). Passe 5, après l'éclairage :
// chaque faisceau est une vraie lumière qui se déplace, lue sur le G-buffer (sol mouillé, façades, rideaux de fer), et une lueur dans la
// pluie le long de son axe. Un carré à l'écran par faisceau, qui couvre sa portée : rien n'est calculé ailleurs.
#include "ville_lights.hlsli"

Texture2D<float4> GAlbedo : register(t0);
Texture2D<float4> GNormal : register(t1);

struct CarBeam
{
    float4 PositionRange;   // départ, entre les deux phares ; portée
    float4 Color;           // intensité dans l'axe
    float4 Direction;       // axe du faisceau
};

StructuredBuffer<CarBeam> CarBeams : register(t2);

// Module1.x = début des faisceaux dans le tampon.

struct BeamPixel
{
    float4 Position : SV_Position;
    nointerpolation uint Beam : TEXCOORD0;
};

static const float2 BeamCorners[6] = { float2(-1, -1), float2(-1, 1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(1, -1) };

BeamPixel BeamVS(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    uint index = (uint)Module1.x + instance;
    CarBeam beam = CarBeams[index];
    float range = beam.PositionRange.w;

    // Sphère qui contient le cône éclairé, et la lueur dans la pluie autour de son départ.
    float3 center = beam.PositionRange.xyz + beam.Direction.xyz * (range * 0.45);
    float radius = range * 0.72;
    float4 clip = mul(float4(center, 1.0), ViewProj);
    float2 corner = BeamCorners[vertex];
    BeamPixel o;
    o.Beam = index;
    if (clip.w - radius < 0.5)
    {
        // Caméra dans la sphère, ou tout près : tout l'écran.
        o.Position = float4(corner, 0.5, 1.0);
        return o;
    }

    // Carré dans le plan de l'écran, agrandi pour couvrir la sphère vue en perspective.
    float grow = radius * clip.w / (clip.w - radius);
    o.Position = float4(clip.xy + corner * grow * float2(Proj._11, Proj._22), clip.w * 0.5, clip.w);
    return o;
}

// Forme du faisceau, vers la direction unitaire dir partant des phares : large en travers, coupé net au-dessus de l'axe (code), plus
// faible vers le bas, dans l'axe ou un peu à gauche, comme les phares d'une voiture qui roule à gauche.
float BeamShape(CarBeam beam, float3 dir)
{
    float3 forward = beam.Direction.xyz;
    float along = dot(dir, forward);
    if (along <= 0.05)
    {
        return 0.0;
    }

    float3 left = normalize(float3(forward.z, 0.0, -forward.x));
    float across = dot(dir, left) / along - 0.04;
    float rise = (dir.y - forward.y * along) / along;
    float wide = exp(-across * across / (2.0 * 0.34 * 0.34)) * 0.75 + exp(-across * across / (2.0 * 0.12 * 0.12)) * 0.25;
    float cut = smoothstep(0.035, -0.01, rise);
    float low = exp(-(rise + 0.02) * (rise + 0.02) / (2.0 * 0.16 * 0.16));
    return wide * cut * lerp(0.25, 1.0, low) * smoothstep(0.05, 0.3, along);
}

// Un faisceau parti d'une rue transversale n'éclaire pas l'autre côté des façades qui la bordent ; parti de la rue, StreetGate s'en charge.
float BeamGate(float3 source, float3 world)
{
    if (abs(source.x) > LightBehindX)
    {
        float2 gap = abs(world.zz - LightCrossStreets);
        return abs(world.x) <= LightBehindX ? 1.0 : saturate((LightCrossHalf + 0.6 - min(gap.x, gap.y)) / 0.8);
    }

    return StreetGate(source, world);
}

float4 BeamPS(BeamPixel input) : SV_Target
{
    CarBeam beam = CarBeams[input.Beam];
    int3 pixel = int3(input.Position.xy, 0);
    float depth = SceneDepth.Load(pixel);
    float2 uv = input.Position.xy * InvResolution;
    float3 view = ViewRayDirection(uv);
    float3 source = beam.PositionRange.xyz;
    float range = beam.PositionRange.w;
    float3 color = 0.0;

    // Lumière posée sur la surface (sol mouillé, façades) : même règle de brillance que l'éclairage de la rue.
    float reachEnd = 160.0;
    if (depth < 1.0)
    {
        float3 world = WorldFromDepth(uv, depth);
        reachEnd = length(world - CameraPos);
        float3 toPoint = world - source;
        float d2 = max(dot(toPoint, toPoint), 1e-4);
        if (d2 < range * range)
        {
            float3 dir = toPoint * rsqrt(d2);
            float ratio = d2 / (range * range);
            float window = saturate(1.0 - ratio * ratio);
            float shape = BeamShape(beam, dir) * BeamGate(source, world);
            if (shape > 1e-4)
            {
                Surface s = UnpackSurface(GAlbedo.Load(pixel), GNormal.Load(pixel));
                float roughness;
                float keep;
                WetSpecular(s.Roughness, s.Wet, s.Normal.y, roughness, keep);
                float3 l = -dir;
                float3 v = -view;
                float3 light = beam.Color.rgb * (shape * window * window / (d2 + 0.5));
                color += ShadeDirectKeep(s.Albedo, s.Metallic, roughness, s.Normal, v, l, light, keep);
            }
        }
    }

    // Lueur dans la pluie et la brume : intégrale de la lumière de la source le long du rayon de vue, jusqu'à la surface, prise avec la
    // forme du faisceau au point du rayon le plus proche de l'axe (un peu devant les phares).
    float3 axisPoint = source + beam.Direction.xyz * 3.0;
    float tc = dot(axisPoint - CameraPos, view);
    float3 nearest = CameraPos + view * clamp(tc, 0.0, reachEnd);
    float h = max(length(axisPoint - nearest), 0.6);
    float span = (atan((reachEnd - tc) / h) - atan(-tc / h)) / h;
    float3 toNearest = nearest - source;
    float nearestDistance = length(toNearest);
    float shapeAir = BeamShape(beam, toNearest / max(nearestDistance, 1e-3)) * saturate(1.0 - nearestDistance / range);
    float forward = pow(saturate(dot(-view, beam.Direction.xyz)), 8.0);
    float density = 0.0012 + 0.003 * Weather.x;
    color += beam.Color.rgb * (density * shapeAir * span * (0.1 + 0.6 * forward) / (4.0 * PI));

    // Plafond : un point de la chaussée très mouillé, pile dans le reflet, ne doit pas faire un pixel brûlé qui scintille.
    float peak = max(color.r, max(color.g, color.b));
    return float4(color * (peak > 6.0 ? 6.0 / peak : 1.0), 0.0);
}
