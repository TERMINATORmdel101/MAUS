// Benchmark MAUS, ville : des rayons au reflet (module VilleRayReflections). Chaque pixel relit les points touchés par 127 pixels, lui
// compris, chacun pesé par son propre lobe (T. Stachowiak, 2015) ; puis la pose dans l'image, avec le Fresnel du pixel et le mouvement du
// reflet.
#include "ville_rays_surface.hlsli"

Texture2D<float4> GAlbedo : register(t0);
Texture2D<float4> GNormal : register(t1);
Texture2D<float4> Hits : register(t2);          // point touché par le rayon de chaque pixel, densité du tirage (SamplePS)
Texture2D<float4> Lights : register(t3);        // sa lumière
Texture2D<float4> Gathered : register(t2);      // somme des lumières pesées, somme des poids
Texture2D<float> GatheredFar : register(t3);    // somme pesée de l'inverse des distances
Texture2D<float4> Lit : register(t4);           // image éclairée avant tout reflet (a : luminance)
Texture2D<float4> LampMotion : register(t5);    // feux et vasques reflétés à part (LampPS) : mouvement x lumière, puis cette lumière

struct GatherOut
{
    float4 Light : SV_Target0;
    float Far : SV_Target1;
};

// Largeur du carré de voisins relus. Sur le bitume, chaque grain a sa pente : le rayon d'un voisin tombe souvent hors du lobe d'ici, et des
// seize premiers, deux ou trois seulement comptaient. Le bruit qui restait, l'anticrénelage le payait en éclat : les traînées perdaient un
// cinquième de leur force. À douze, un seul rayon par pixel donne la même traînée que seize.
static const int GatherWide = 12;
static const float GatherReach = 6.5;       // poids nul à cette distance : la réunion s'estompe en rond, aucun bloc ne s'y dessine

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

    // Le lobe de ce pixel (LobeDensity), préparé une fois pour toutes ces lectures.
    float3 across = s.Tangent / s.Alpha.x;
    float3 aside = s.Bitangent / s.Alpha.y;
    float peak = LobeMasking(s.Alpha, float3(sqrt(saturate(1.0 - s.NoV * s.NoV)), 0.0, s.NoV)) / (4.0 * PI * s.NoV * s.Alpha.x * s.Alpha.y);

    float3 start = RayStart(s);
    int2 last = (int2)Resolution - 1;
    int first = calm ? 0 : ((int)FrameIndex & 1) - GatherWide / 2;
    int count = calm ? 1 : GatherWide;
    float3 sum = 0.0;
    float weights = 0.0;
    float far = 0.0;
    float3 lone = 0.0;          // le rayon qui a apporté le plus de lumière, et ce qu'ont apporté les deux premiers
    float2 most = 0.0;
    [loop]
    for (int y = 0; y < count; y++)
    {
        [loop]
        for (int x = 0; x < count; x++)
        {
            int2 away = int2(x, y) + first;
            float window = 1.0 - dot(away, away) / (GatherReach * GatherReach);
            [branch]
            if (window <= 0.0)
            {
                continue;
            }

            int3 q = int3(clamp(pixel.xy + away, 0, last), 0);
            float4 hit = Hits.Load(q);
            float3 l = hit.xyz - start;
            float near = rsqrt(max(dot(l, l), 4e-4));
            l *= near;
            float3 h = s.View + l;
            float3 local = float3(dot(h, across), dot(h, aside), dot(h, s.Normal));
            float q2 = dot(local, local) / dot(h, h);
            float NoL = dot(s.Normal, l);
            float w = 0.0;
            if (hit.w > 0.0 && NoL > 0.0)
            {
                w = calm ? 1.0 : min(peak / (q2 * q2) * LobeMasking(s.Alpha, float3(dot(l, s.Tangent), dot(l, s.Bitangent), NoL)) * exp2(64.0 - hit.w), 4.0);
            }

            w *= window;
            float3 light = Lights.Load(q).rgb * w;
            sum += light;
            weights += w;
            far += w * near;
            float shine = Luminance(light);
            lone = shine > most.x ? light : lone;
            most = shine > most.x ? float2(shine, most.x) : float2(most.x, max(most.y, shine));
        }
    }

    // Un rayon parmi cent touche un tube, loin de toute traînée : relu par tous ses voisins, il y ferait une pastille de lumière. Il ne
    // compte que pour quatre fois le suivant ; dans une traînée, plusieurs rayons se valent et rien ne change. Jugé sur ce qu'il apporte, son
    // poids compris : sur l'arête d'une bordure, un rayon peu brillant qui pèse seul faisait la même pastille.
    if (!calm)
    {
        sum -= lone * saturate(1.0 - 4.0 * most.y / max(most.x, 1e-6));
    }

    o.Light = float4(sum, weights);
    o.Far = far;
    return o;
}

// La pose : lumière reflétée x part réfléchie par ce pixel. Pas d'historique propre aux reflets : ce qu'il calmait, les voisins le calment
// déjà, et il étalait les traînées de côté dès que la caméra bougeait. L'anticrénelage, lui, garde une dizaine d'images : là où un reflet net
// fait la lumière du pixel, il doit la chercher où le point reflété était, image derrière la surface (ReflectedVelocity). Le mouvement d'un
// pixel est donc la moyenne de tous ceux qui l'éclairent, pesés par leur lumière : la surface, les rayons, les feux reflétés à part.
SceneOut ComposePS(FullscreenOut input)
{
    SceneOut o = (SceneOut)0;
    int3 pixel = int3(input.Position.xy, 0);
    float4 sum = Gathered.Load(pixel);
    float3 motion = LampMotion.Load(pixel).xyz;
    RaySurface s;
    if (sum.a > 0.0 && ReadRaySurface(GAlbedo, GNormal, pixel, input.UV, s))
    {
        float3 color = sum.rgb / sum.a * s.Reflectance;
        o.Color = float4(color, 1.0);
        float behind = min(sum.a / max(GatheredFar.Load(pixel), 1e-6), 1000.0);
        // Une vitre reste un miroir malgré la rugosité qu'elle déclare : c'est son lobe qui dit si elle est dépolie.
        float roughness = s.Ground ? s.Roughness : sqrt(s.Alpha.x);
        motion += float3(ReflectedVelocity(s.World, s.View, behind, roughness), 1.0) * Luminance(color);
    }

    o.Velocity = motion.xy / (motion.z + Lit.Load(pixel).a + 1e-3);
    return o;
}
