// Benchmark MAUS, ville : des rayons au reflet (module VilleRayReflections). Chaque pixel relit les points touchés par ses voisins, chacun
// pesé par son propre lobe (T. Stachowiak, 2015) ; puis l'historique, qui suit le point reflété et non la surface ; puis la pose dans
// l'image, avec le Fresnel du pixel.
#include "ville_rays_surface.hlsli"

Texture2D<float4> GAlbedo : register(t0);
Texture2D<float4> GNormal : register(t1);
Texture2D<float4> Hits : register(t2);          // points touchés, rangés par place du tirage (RayOfPixel)
Texture2D<float4> Lights : register(t3);        // lumière des rayons, densité du tirage
Texture2D<float4> Gathered : register(t2);      // somme des lumières pesées, somme des poids
Texture2D<float> GatheredFar : register(t3);    // somme pesée de l'inverse des distances
Texture2D<float4> History : register(t4);       // lumière reflétée de l'image d'avant, inverse de sa distance
Texture2D<float2> HistoryInfo : register(t5);   // distance à la caméra de la surface ; images accumulées, négatif s'il suit la surface
Texture2D<float4> Settled : register(t2);       // lumière reflétée, inverse de sa distance
Texture2D<float4> Lit : register(t3);           // image éclairée avant tout reflet (a : luminance)
Texture2D<float2> SettledInfo : register(t4);

struct GatherOut
{
    float4 Light : SV_Target0;
    float Far : SV_Target1;
};

// Seize pixels voisins, le carré entier des tirages : leur lumière compte selon ce que le lobe d'ici en aurait pris.
GatherOut GatherPS(FullscreenOut input)
{
    GatherOut o = (GatherOut)0;
    int3 pixel = int3(input.Position.xy, 0);
    RaySurface s;
    if (!ReadRaySurface(GAlbedo, GNormal, pixel, input.UV, s))
    {
        return o;
    }

    bool calm = IsCalm(s);
    if (calm && Module0.x > 0.5)
    {
        return o;
    }

    int2 last = (int2)Resolution - 1;
    int first = calm ? 0 : -2 + ((int)FrameIndex & 1);
    int count = calm ? 1 : 4;
    float3 sum = 0.0;
    float weights = 0.0;
    float far = 0.0;
    [loop]
    for (int y = 0; y < count; y++)
    {
        [loop]
        for (int x = 0; x < count; x++)
        {
            int3 q = int3(RayOfPixel(clamp(pixel.xy + int2(x, y) + first, 0, last)), 0);
            float4 hit = Hits.Load(q);
            if (hit.w == 0.0)
            {
                continue;
            }

            float4 light = Lights.Load(q);
            float3 toHit = hit.xyz - s.World;
            float distance = max(length(toHit), 0.02);
            float force;
            LobeDensity(s, toHit / distance, force);
            float w = min(force / exp2(light.a), 4.0);
            float3 c = CapMirror(light.rgb);
            sum += c * w;
            weights += w;
            far += w / distance;
        }
    }

    o.Light = float4(sum, weights);
    o.Far = far;
    return o;
}

struct SettleOut
{
    float4 Light : SV_Target0;
    float2 Info : SV_Target1;
};

float4 Resolved(int2 pixel)
{
    float4 g = Gathered.Load(int3(pixel, 0));
    return g.a > 0.0 ? float4(g.rgb / g.a, 1.0) : 0.0;
}

// L'historique, borné par les voisins d'ici. Deux façons de le relire. Dans l'eau calme et sur une vitre, il suit le point reflété, image
// derrière la surface. Sur le bitume mouillé, chaque grain a sa pente et montre un autre bout de rue que son voisin : c'est ce qui fait
// scintiller une vraie chaussée. Suivre le point reflété passerait d'un grain à l'autre et lisserait tout ; l'historique y suit donc la
// surface, le temps que son reflet ne tourne pas de plus que ce que le grain et le lobe étalent déjà.
SettleOut SettlePS(FullscreenOut input)
{
    SettleOut o = (SettleOut)0;
    int3 pixel = int3(input.Position.xy, 0);
    float4 now = Resolved(pixel.xy);
    RaySurface s;
    bool reflects = ReadRaySurface(GAlbedo, GNormal, pixel, input.UV, s);
    float grain = length(ddx_fine(s.Normal)) + length(ddy_fine(s.Normal));
    if (now.a <= 0.0 || !reflects)
    {
        return o;
    }

    float weight = Gathered.Load(pixel).a;
    float near = GatheredFar.Load(pixel) / weight;

    // Moyenne et écart type des voisins.
    float3 mean = 0.0;
    float3 square = 0.0;
    float n = 0.0;
    int2 last = (int2)Resolution - 1;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            float4 c = Resolved(clamp(pixel.xy + int2(x, y) * 2, 0, last));
            mean += c.rgb;
            square += c.rgb * c.rgb;
            n += c.a;
        }
    }

    mean /= n;
    float3 spread = sqrt(max(square / n - mean * mean, 0.0));

    // De combien le reflet a tourné sur la surface depuis l'image d'avant, et ce que ce pixel étale de lui-même (radians).
    float2 onSurface = input.UV - ScreenVelocity(s.World);
    float2 onImage = input.UV - ScreenVelocity(s.World - s.View * min(1.0 / max(near, 1e-4), 1000.0));
    float turn = length((onImage - onSurface) * Resolution) * PixelAngle();
    float blur = 2.0 * (s.Alpha.x + min(grain, 0.2));
    float fits = blur / max(turn, 1e-5);
    bool still = !IsCalm(s) && fits > 3.0;
    float2 uv = still ? onSurface : onImage;

    // Une eau calme n'a pas de bruit à lisser : elle garde peu d'historique, et ses rides restent vives.
    float most = min(Module0.z, still ? fits : IsCalm(s) ? 2.0 : 100.0);
    float count = 0.0;
    float3 light = now.rgb;
    if (most > 0.0 && all(uv > 0.0) && all(uv < 1.0))
    {
        float away = mul(float4(s.World, 1.0), PrevViewProjNoJitter).w;
        float2 info = HistoryInfo.SampleLevel(PointClamp, uv, 0);
        if (abs(info.x - away) < 0.05 * away + 0.1)
        {
            count = min(abs(info.y), most);
            float3 old = History.SampleLevel(LinearClamp, uv, 0).rgb;
            light = lerp(clamp(old, mean - spread * 2.0, mean + spread * 2.0), now.rgb, 1.0 / (count + 1.0));
        }
    }

    o.Light = float4(light, near);
    o.Info = float2(mul(float4(s.World, 1.0), ViewProj).w, still ? -count - 1.0 : count + 1.0);
    return o;
}

// La pose : lumière reflétée x part réfléchie par ce pixel. Le mouvement du reflet s'ajoute à celui de la surface, à proportion de sa part
// dans la lumière du pixel ; un reflet haché par le grain, lui, bouge avec la surface.
SceneOut ComposePS(FullscreenOut input)
{
    SceneOut o = (SceneOut)0;
    int3 pixel = int3(input.Position.xy, 0);
    RaySurface s;
    if (!ReadRaySurface(GAlbedo, GNormal, pixel, input.UV, s))
    {
        return o;
    }

    float4 settled = Settled.Load(pixel);
    float3 color = settled.rgb * s.Reflectance;
    o.Color = float4(color, 1.0);
    float3 image = s.World - s.View * min(1.0 / max(settled.a, 1e-4), 1000.0);
    float share = SettledInfo.Load(pixel).y < 0.0 ? 0.0 : Luminance(color) / (Luminance(color) + Lit.Load(pixel).a + 1e-3);
    o.Velocity = (ScreenVelocity(image) - ScreenVelocity(s.World)) * share;
    return o;
}
