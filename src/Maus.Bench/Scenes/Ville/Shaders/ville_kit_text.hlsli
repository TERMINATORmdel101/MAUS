// Benchmark MAUS, ville : petits textes peints sur les pièces du Kit (VilleKitLabels en C#). Les signes sont ceux des enseignes, jamais de
// faux caractères. Carte de seize textes de seize cases, R = distance au tracé ; posée au registre t1 par le module qui l'inclut.
#ifndef MAUS_VILLE_KIT_TEXT_HLSLI
#define MAUS_VILLE_KIT_TEXT_HLSLI

Texture2D<float4> KitLabelMap : register(t1);

static const float KitLabelCells = 16.0;
static const float KitLabelRange = 0.15;

// Distance au tracé (en côtés de case) du texte de la ligne row, count signes espacés de pitch cases (0,5 au moins). q en cases :
// x le long du texte depuis son début, y vers le haut depuis le bas de la ligne ; vertical : x en travers, y vers le bas depuis le haut.
float KitLabelDistance(float2 q, float row, float count, float pitch, bool vertical)
{
    float along = vertical ? q.y : q.x;
    float i0 = floor(along / pitch);
    float2 gx = ddx(q) / KitLabelCells;
    float2 gy = ddy(q) / KitLabelCells;
    float best = KitLabelRange;
    [unroll]
    for (int k = -1; k <= 0; k++)
    {
        float i = i0 + k;
        float2 uv = vertical ? float2(q.x, 1.0 - (q.y - i * pitch)) : float2(q.x - i * pitch, q.y);
        if (i < 0.0 || i >= count || any(uv <= 0.0) || any(uv >= 1.0))
        {
            continue;
        }

        float2 atlas = (float2(i, row) + clamp(float2(uv.x, 1.0 - uv.y), 0.004, 0.996)) / KitLabelCells;
        best = min(best, KitLabelMap.SampleGrad(LinearClamp, atlas, gx, gy).r * KitLabelRange);
    }

    return best;
}

// Nombre de n chiffres (n de 1 à 4), avec les zéros de tête, peint d'après la ligne des chiffres (row : « 0123456789 »). q comme
// KitLabelDistance, en écriture horizontale.
float KitNumberDistance(float2 q, float row, float value, float n, float pitch)
{
    float i0 = floor(q.x / pitch);
    float2 gx = ddx(q) / KitLabelCells;
    float2 gy = ddy(q) / KitLabelCells;
    float best = KitLabelRange;
    [unroll]
    for (int k = -1; k <= 0; k++)
    {
        float j = i0 + k;
        float2 uv = float2(q.x - j * pitch, q.y);
        if (j < 0.0 || j >= n || any(uv <= 0.0) || any(uv >= 1.0))
        {
            continue;
        }

        float digit = floor(fmod(floor(value / pow(10.0, n - 1.0 - j) + 0.001), 10.0));
        float2 atlas = (float2(digit, row) + clamp(float2(uv.x, 1.0 - uv.y), 0.004, 0.996)) / KitLabelCells;
        best = min(best, KitLabelMap.SampleGrad(LinearClamp, atlas, gx, gy).r * KitLabelRange);
    }

    return best;
}

// Encre d'après une distance au tracé : trait de demi-largeur halfWidth (en cases), bord adouci sur un pixel ; au loin, l'encre pâlit
// au lieu de scintiller.
float KitInk(float distance, float2 q, float halfWidth)
{
    float blur = max(max(length(ddx(q)), length(ddy(q))), 1e-4);
    return saturate((halfWidth - distance) / blur + 0.5) * saturate(1.3 - blur * 2.5);
}

// Encre d'un texte : trait de demi-largeur halfWidth (en cases), bord adouci sur un pixel ; s'efface au loin plutôt que de scintiller.
float KitLabelInk(float2 q, float row, float count, float pitch, bool vertical, float halfWidth)
{
    return KitInk(KitLabelDistance(q, row, count, pitch, vertical), q, halfWidth);
}

#endif
