// Benchmark MAUS, ville : des rayons au reflet (module VilleRayReflections). Chaque pixel relit les points touchés par ses voisins, chacun
// pesé par son propre lobe (T. Stachowiak, 2015) ; puis la pose dans l'image, avec le Fresnel du pixel et le mouvement du reflet.
#include "ville_rays_surface.hlsli"

Texture2D<float4> GAlbedo : register(t0);
Texture2D<float4> GNormal : register(t1);
Texture2D<float4> Hits : register(t2);          // points touchés, rangés par place du tirage (RayOfPixel)
Texture2D<float4> Lights : register(t3);        // lumière des rayons, densité du tirage
Texture2D<float4> Gathered : register(t2);      // somme des lumières pesées, somme des poids
Texture2D<float> GatheredFar : register(t3);    // somme pesée de l'inverse des distances
Texture2D<float4> Lit : register(t4);           // image éclairée avant tout reflet (a : luminance)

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
            float w = min(force / exp2(light.a), Module0.z > 0.0 ? Module0.z : 4.0);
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

// Un rayon parmi des milliers touche un tube que ses voisins ont manqué : le pixel qui sort seul du lot revient au plus clair des huit
// autour de lui. Le grain et les bords d'un reflet, qui ont toujours un voisin de leur force, n'y perdent rien.
float3 WithoutSpeck(int2 pixel, float3 light)
{
    int2 last = (int2)Resolution - 1;
    float3 most = 0.0;
    int count = 0;
    [unroll]
    for (int i = 0; i < 9; i++)
    {
        float4 g = Gathered.Load(int3(clamp(pixel + int2(i % 3, i / 3) - 1, 0, last), 0));
        if (i != 4 && g.a > 0.0)
        {
            most = max(most, g.rgb / g.a);
            count++;
        }
    }

    return count >= 3 && Module0.w < 0.5 ? min(light, most) : light;
}

// La pose : lumière reflétée x part réfléchie par ce pixel. Pas d'historique propre aux reflets : seize voisins suffisent au calme de
// l'image, et tout ce qu'une mémoire de plus apportait était un flou pendant les mouvements. L'anticrénelage, lui, en garde une dizaine
// d'images, et doit savoir où retrouver ce reflet. Dans l'eau calme, sur une vitre : là où va le point reflété, image derrière la
// surface. Sur le bitume mouillé, chaque grain a sa pente et montre un autre bout de rue que son voisin : c'est ce qui fait scintiller une
// vraie chaussée. Suivre le point reflété passerait d'un grain à l'autre et lisserait tout ; ce reflet-là bouge donc avec la surface, tant
// qu'il ne glisse pas sur elle plus loin que le lobe et le grain ne l'étalent déjà, dans chacun des deux sens.
static const float ImagesKept = 8.0;

SceneOut ComposePS(FullscreenOut input)
{
    SceneOut o = (SceneOut)0;
    int3 pixel = int3(input.Position.xy, 0);
    RaySurface s;
    bool reflects = ReadRaySurface(GAlbedo, GNormal, pixel, input.UV, s);
    float3 across = ddx_fine(s.Normal);
    float3 down = ddy_fine(s.Normal);
    float4 sum = Gathered.Load(pixel);
    if (!reflects || sum.a <= 0.0)
    {
        return o;
    }

    float3 color = WithoutSpeck(pixel.xy, sum.rgb / sum.a) * s.Reflectance;
    o.Color = float4(color, 1.0);

    // Ce que le lobe et le grain étalent à l'écran, dans le plan du regard puis en travers : un rayon tourne de deux fois la pente dans ce
    // plan, et de bien moins en travers quand le regard rase le sol.
    float behind = min(sum.a / max(GatheredFar.Load(pixel), 1e-6), 1000.0);
    float2 grain = float2(length(float2(dot(across, s.Tangent), dot(down, s.Tangent))), length(float2(dot(across, s.Bitangent), dot(down, s.Bitangent))));
    float2 blur = float2(1.0, s.NoV) * (s.Alpha + grain) * (2.0 * behind / ((behind + s.Distance) * PixelAngle()));

    float2 slide = ScreenVelocity(s.World - s.View * behind) - ScreenVelocity(s.World);
    float2 up = (ProjectUV(s.World + s.Normal * (0.02 * s.Distance)) - input.UV) * Resolution;
    up *= rsqrt(max(dot(up, up), 1e-8));
    float2 moved = slide * Resolution * ImagesKept;
    bool still = !IsCalm(s) && all(abs(float2(dot(moved, up), dot(moved, float2(-up.y, up.x)))) < blur);
    o.Velocity = still ? 0.0 : slide * (Luminance(color) / (Luminance(color) + Lit.Load(pixel).a + 1e-3));
    return o;
}
