// Benchmark MAUS, ville : reflets à l'écran sur les vitres et les murs couverts d'eau (module VilleReflections). Le rayon réfléchi est
// suivi dans l'image, d'après la profondeur, jusqu'à ce qu'il traverse une surface ; la couleur lue est celle de l'image éclairée, avant
// le reflet du sol : pas de reflet de reflet. Ce que l'image ne montre pas (au-dessus du cadre, sur les côtés) est lu dans
// l'image du sol, qui voit la ville vers le haut depuis un point sous la rue, recalée sur la façade d'en face. Derrière la caméra, une
// lueur sombre de ville. Le bord de l'image s'efface au lieu de couper ; l'image du sol déborde du cadre (bord de garde, Module2) : à
// gauche, à droite et en bas, le reflet continue un peu au-delà de ce que l'écran montre.
#include "ville_reflections_common.hlsli"

Texture2D<float4> GAlbedo : register(t0);
Texture2D<float4> GNormal : register(t1);
Texture2D<float4> Lit : register(t2);         // image éclairée (CopyPS), pleine résolution hors mode léger, luminance en alpha
Texture2D<float4> MirrorImage : register(t3); // image dans le sol, six niveaux (cinq en mode léger)
Texture2D<float> MirrorDepth : register(t4);   // sa profondeur

// Pas de la marche, puis recherches par moitié : en 1440p, 64 pas font 40 pixels au plus, et 8 moitiés ramènent le point touché sous
// le pixel. Mode léger : 12 pas et 5 moitiés.
#ifdef MAUS_LIGHT
static const int MarchSteps = 12;
static const int RefineSteps = 5;
#else
static const int MarchSteps = 64;
static const int RefineSteps = 8;
#endif

static const float MarchReach = 90.0;

// Lueur d'une ville de nuit sous la pluie, derrière la caméra : sombre, un peu plus claire vers l'horizon.
float3 CityGlow(float3 direction)
{
    return lerp(float3(0.016, 0.014, 0.013), float3(0.006, 0.006, 0.008), saturate(direction.y * 2.0));
}

// Profondeur linéaire (distance le long de l'axe de la caméra) d'après la profondeur de la carte : projection de System.Numerics, main droite.
float LinearDepth(float depth)
{
    return Proj[3][2] / min(depth + Proj[2][2], -1e-7);
}

// Ce que l'image ne montre pas, lu dans l'image du sol : elle montre la ville vue depuis le symétrique de la caméra, sous la rue, et
// voit donc vers le haut. D'abord la direction seule (pixel où la caméra regarde vers (r.x, -r.y, r.z)), qui donne l'objet d'en face ;
// puis le rayon de la vitre prolongé jusqu'au plan de cet objet, parallèle à la vitre, et ce point relu dans l'image du sol : une
// fenêtre haute voit le haut de la façade d'en face, pas les enseignes. Flou d'après la rugosité, au moins le deuxième niveau : le point
// de vue reste celui d'en dessous. Rend la part trouvée en alpha (0 vers le bas, hors de l'image du sol, bord de garde compris).
float4 MirrorFallback(float3 world, float3 n, float3 r, float roughness)
{
    float4 clip = mul(float4(r.x, -r.y, r.z, 0.0), ViewProj);
    if (clip.w <= 1e-4 || r.y < -0.02)
    {
        return 0.0;
    }

    float4 window = Module2;
    float2 uv = clip.xy / clip.w * float2(0.5, -0.5) + 0.5;
    float3 across = normalize(float3(n.x, 0.0, n.z) + 1e-5);
    float2 inMirror = saturate(MirrorFromScreen(uv, window));
    float depth = MirrorDepth.SampleLevel(PointClamp, inMirror, 0);
    if (depth < 1.0)
    {
        float3 image = WorldFromDepth(ScreenFromMirror(inMirror, window), depth);
        float gap = dot(float3(image.x, -image.y, image.z) - world, across);
        float facing = dot(r, across);
        if (gap > 0.5 && facing > 0.05)
        {
            float3 target = world + r * (gap / facing);
            uv = ProjectUV(float3(target.x, -target.y, target.z));
        }
    }

    // Distance au bord de l'image du sol, comptée à l'écran : avec le bord de garde, le fondu tombe hors du cadre.
    float2 low = uv + window.zw / window.xy;
    float2 high = (1.0 - window.zw) / window.xy - uv;
    float2 edge = min(low, high);
    float keep = smoothstep(0.0, 0.08, min(edge.x, edge.y)) * smoothstep(-0.02, 0.02, r.y);
    if (keep <= 0.0)
    {
        return 0.0;
    }

    // Le même flou qu'en demi-résolution : en pleine résolution, le niveau n + 1 a la taille de l'ancien niveau n.
    float width;
    float height;
    float levels;
    MirrorImage.GetDimensions(0, width, height, levels);
    float level = clamp(2.0 + roughness * 10.0, 2.0, 4.0) + (levels - 5.0);
    return float4(MirrorImage.SampleLevel(LinearClamp, MirrorFromScreen(uv, window), level).rgb, keep);
}

SceneOut GlassPS(FullscreenOut input)
{
    SceneOut o = (SceneOut)0;
    int3 pixel = int3(input.Position.xy, 0);
    float depth = SceneDepth.Load(pixel);
    float4 g = GNormal.Load(pixel);
    if (depth >= 1.0 || g.z < 0.2)
    {
        return o;
    }

    // Le sol et les dessus ont l'image symétrique ; une vitre, un mur ruisselant, une bordure mouillée sont presque verticaux.
    float3 n = DecodeNormal(g.xy);
    float roughness = GAlbedo.Load(pixel).a;
    if (abs(n.y) > 0.6 || roughness > 0.3)
    {
        return o;
    }

    float3 world = WorldFromDepth(input.UV, depth);
    float3 v = normalize(CameraPos - world);
    float NoV = dot(n, v);
    if (NoV <= 0.0)
    {
        return o;
    }

    // Le verre reflète sec ou mouillé ; un mur ne reflète que là où l'eau le couvre (mouillé à partir de 0,55 : verre, film d'eau épais).
    float coverage = saturate(g.z / 0.55) * (1.0 - smoothstep(0.18, 0.3, roughness));
    float reflectance = WaterReflectance(NoV, NoV, roughness, g.z >= 0.55 ? GlassIndex : WaterIndex) * coverage;
    if (reflectance < 0.004)
    {
        return o;
    }

    // Marche dans l'image : le segment du rayon, ramené devant la caméra et coupé au bord de l'image, parcouru à pas réguliers à
    // l'écran (la profondeur suit 1 / w, linéaire à l'écran), décalés d'un pixel à l'autre. Quand le rayon passe derrière la scène, on
    // cherche par demi-pas l'endroit exact : si la surface y rejoint le rayon, elle est touchée (une façade vue en biais s'enfonce vite
    // d'un pas à l'autre) ; sinon c'est un objet devant (lampadaire, enseigne en drapeau) qui le cache seulement, et la marche continue.
    float3 r = reflect(-v, n);
    float3 start = world + n * 0.02;
    float4 clipA = mul(float4(start, 1.0), ViewProj);
    float reach = MarchReach;
    float4 clipB = mul(float4(start + r * reach, 1.0), ViewProj);
    const float Near = 0.1;
    if (clipB.w < Near)
    {
        reach *= (clipA.w - Near) / max(clipA.w - clipB.w, 1e-4);
        clipB = mul(float4(start + r * reach, 1.0), ViewProj);
    }

    float2 a = clipA.xy / clipA.w * float2(0.5, -0.5) + 0.5;
    float2 b = clipB.xy / clipB.w * float2(0.5, -0.5) + 0.5;
    float2 d = b - a;
    float2 safe = float2(d.x >= 0.0 ? max(d.x, 1e-6) : min(d.x, -1e-6), d.y >= 0.0 ? max(d.y, 1e-6) : min(d.y, -1e-6));
    float2 exitT = (step(0.0, d) - a) / safe;
    float span = saturate(min(exitT.x, exitT.y));
    float invA = 1.0 / clipA.w;
    float invB = 1.0 / clipB.w;

    float jitter = InterleavedNoise(input.Position.xy);
    float previous = 0.0;
    bool behind = false;
    float hitT = -1.0;
    [loop]
    for (int i = 1; i <= MarchSteps; i++)
    {
        float t = span * (float(i) - 1.0 + jitter) / float(MarchSteps);
        float2 p = a + d * t;
        bool now = 1.0 / lerp(invA, invB, t) > LinearDepth(SceneDepth.Load(int3(p * Resolution, 0)));
        if (now && !behind)
        {
            float lo = previous;
            float hi = t;
            [loop]
            for (int k = 0; k < RefineSteps; k++)
            {
                float mid = 0.5 * (lo + hi);
                float2 q = a + d * mid;
                if (1.0 / lerp(invA, invB, mid) > LinearDepth(SceneDepth.Load(int3(q * Resolution, 0))))
                {
                    hi = mid;
                }
                else
                {
                    lo = mid;
                }
            }

            float2 q = a + d * hi;
            float surface = LinearDepth(SceneDepth.Load(int3(q * Resolution, 0)));
            if (1.0 / lerp(invA, invB, hi) - surface < 0.25 + 0.03 * surface)
            {
                hitT = hi;
                break;
            }
        }

        behind = now;
        previous = t;
    }

    float3 color = 0.0;
    float found = 0.0;
    float3 hitWorld = world;
    if (hitT > 0.0)
    {
        float2 p = a + d * hitT;
        float rayDepth = 1.0 / lerp(invA, invB, hitT);
        hitWorld = WorldFromDepth(p, SceneDepth.Load(int3(p * Resolution, 0)));
        float distance = length(hitWorld - world);

        // Rugosité : le cône du reflet s'élargit avec la distance parcourue ; quatre lectures autour du point touché.
        float spread = roughness * roughness * 1.4 * distance / max(rayDepth, 0.1) * Proj[1][1] * 0.5;
        float2 offset = float2(spread * Resolution.y * InvResolution.x, spread) * 0.5;
        color = Lit.SampleLevel(LinearClamp, p, 0).rgb * 0.4;
        color += Lit.SampleLevel(LinearClamp, p + float2(offset.x, offset.y * 0.3), 0).rgb * 0.15;
        color += Lit.SampleLevel(LinearClamp, p - float2(offset.x, offset.y * 0.3), 0).rgb * 0.15;
        color += Lit.SampleLevel(LinearClamp, p + float2(-offset.x * 0.3, offset.y), 0).rgb * 0.15;
        color += Lit.SampleLevel(LinearClamp, p + float2(offset.x * 0.3, -offset.y), 0).rgb * 0.15;

        // Bord de l'image et bout de la marche : le reflet passe à ce que l'image ne montre pas.
        float2 edge = min(p, 1.0 - p);
        found = smoothstep(0.0, 0.06, min(edge.x, edge.y)) * (1.0 - smoothstep(0.7, 1.0, distance / MarchReach));
    }

    float4 unseen = MirrorFallback(world, n, r, roughness);
    float3 elsewhere = lerp(CityGlow(r), unseen.rgb, unseen.a);
    color = lerp(elsewhere, color, found);
    color *= reflectance;
    o.Color = float4(color, 1.0);

    // Mouvement : l'image d'un objet dans une vitre plane est son symétrique derrière la vitre.
    if (found > 0.0)
    {
        float3 image = world - v * length(hitWorld - world);
        float lit = Lit.SampleLevel(LinearClamp, input.UV, 0).a;
        float share = found * Luminance(color) / (Luminance(color) + lit + 1e-3);
        o.Velocity = (ScreenVelocity(image) - ScreenVelocity(world)) * share;
    }

    return o;
}
