// Benchmark MAUS, gouttes : composition de l'image. Le fond tracé garde du grain là où l'objectif étale la lumière (disques de flou) :
// ce qui est déjà flou d'un rayon r à l'image peut emprunter à ses voisins dans un disque bien plus petit que r sans rien perdre de
// net ; vingt voisins en spirale (9 pixels au plus), pondérés par leur propre flou (un voisin net ne déborde pas sur le fond flou).
// Puis la couche de la vitre, floutée selon la distance du verre (objectif mince : flou exact du plan de la vitre en chaque pixel, lu
// dans ses niveaux réduits pour un disque sans grain), est posée sur le fond : l'eau couvre sa part du pixel, le voile du verre
// s'ajoute. Écrit pour MAUS.
#include "gouttes_constants.hlsli"

Texture2D<float4> Traced : register(t0);
Texture2D<float4> GlassLayer : register(t1);

static const int FilterTaps = 20;
static const int LayerTaps = 48;

// Plafond doux de l'éclat avant le halo commun : le soleil (plus de mille) étalé par la chaîne de réductions du halo y laissait une
// marche par niveau, des paliers concentriques. Au-delà de quelques dizaines tout est blanc à l'écran ; la forme ne change pas.
static const float SoftCeiling = 48.0;

float3 Soften(float3 c)
{
    float peak = max(c.r, max(c.g, c.b));
    return c / (1.0 + peak / SoftCeiling);
}

float3 FilteredBackground(int2 pixel)
{
    float4 centre = Traced.Load(int3(pixel, 0));
    float blur = centre.a;
    float radius = min(0.3 * blur, 9.0);
    if (radius < 0.75)
    {
        return centre.rgb;
    }

    uint2 size;
    Traced.GetDimensions(size.x, size.y);
    float3 sum = centre.rgb;
    float weight = 1.0;
    [unroll]
    for (int i = 0; i < FilterTaps; i++)
    {
        // Spirale de l'angle d'or : disque couvert également, sans direction privilégiée.
        float r = radius * sqrt((i + 0.5) / FilterTaps);
        float a = i * 2.3999632;
        int2 at = clamp(pixel + int2(round(r * float2(cos(a), sin(a)))), 0, int2(size) - 1);
        float4 n = Traced.Load(int3(at, 0));
        float w = saturate(n.a / blur);
        w *= w;
        sum += n.rgb * w;
        weight += w;
    }

    return sum / weight;
}

// Niveaux réduits de la couche de la vitre : filtre en tente sur quatre texels de côté du niveau précédent (seul lié), quatre lectures
// bilinéaires. Une simple moyenne de quatre texels laisse, une fois agrandie par le flou, une grille de carrés.
float4 GouttesLayerDownPS(FullscreenOut input) : SV_Target
{
    uint2 size;
    GlassLayer.GetDimensions(size.x, size.y);
    float2 texel = 1.0 / float2(size);
    float4 sum = GlassLayer.SampleLevel(LinearClamp, input.UV + float2(-1.0, -1.0) * texel, 0);
    sum += GlassLayer.SampleLevel(LinearClamp, input.UV + float2(1.0, -1.0) * texel, 0);
    sum += GlassLayer.SampleLevel(LinearClamp, input.UV + float2(-1.0, 1.0) * texel, 0);
    sum += GlassLayer.SampleLevel(LinearClamp, input.UV + float2(1.0, 1.0) * texel, 0);
    return 0.25 * sum;
}

float4 GouttesCompositePS(FullscreenOut input) : SV_Target
{
    int2 pixel = int2(input.Position.xy);
    float3 background = FilteredBackground(pixel);
    if (GlassLook.w < 0.5)
    {
        return float4(Soften(background), 1.0);
    }

    // Flou du plan de la vitre en ce pixel, en pixels.
    float3 d = ViewRayDirection(input.Position.xy * InvResolution);
    float t = PanelPlane(CameraPos, d);
    float radius = t < 1e8 ? AxialBlur(t * dot(d, ViewAxis(float3(0.0, 0.0, -1.0)))) / PixelInfo.x : 0.0;
    float4 layer;
    if (radius < 0.6)
    {
        layer = GlassLayer.Load(int3(pixel, 0));
    }
    else
    {
        // Disque de rayon « radius » couvert par une spirale de l'angle d'or ; chaque prise lit le niveau dont le texel vaut l'écart
        // entre prises, et la spirale tourne d'un pixel à l'autre (tirage fixe : pas de scintillement d'une image à la suivante).
        float spacing = radius * sqrt(PI / LayerTaps);
        float lod = max(log2(max(spacing, 1.0)) - 0.5, 0.0);
        float turn = Hash31(float3(input.Position.xy, 5.0)) * TAU;
        layer = 0.0;
        [loop]
        for (int i = 0; i < LayerTaps; i++)
        {
            float r = radius * sqrt((i + 0.5) / LayerTaps);
            float a = i * 2.3999632 + turn;
            float2 at = (input.Position.xy + r * float2(cos(a), sin(a))) * InvResolution;
            layer += GlassLayer.SampleLevel(LinearClamp, at, lod);
        }

        layer /= LayerTaps;
    }

    return float4(Soften(layer.rgb + (1.0 - saturate(layer.a)) * background), 1.0);
}
