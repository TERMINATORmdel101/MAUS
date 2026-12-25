// Benchmark MAUS, ville : écriture des enseignes, à reprendre par toute surface qui porte un vrai texte (lanternes, affiches,
// distributeurs, et les scènes suivantes). Les signes sont dessinés trait par trait en C# (VilleSignFont), sans police reprise, et
// lus ici dans une carte de distance au tracé (VilleSignFont.CreateTexture). Un texte est un uint4 de 16 signes de 8 bits
// (VilleSignFont.Pack) ; une ligne est un float4 : centre de la première case sur la surface (xy, en mètres), côté d'une case (z), pas
// entre deux signes (w). Il faut LinearClamp, déclaré par ville_kit.hlsli ou common.hlsli.
#ifndef VILLE_ENSEIGNES_TEXTE
#define VILLE_ENSEIGNES_TEXTE

// Carte des signes : 16 × 8 cases ; R = distance fine jusqu'à 0,12 case, G = distance large jusqu'à 0,5 case (VilleSignFont).
static const float2 GlyphGrid = float2(16.0, 8.0);
static const float GlyphFine = 0.12;
static const float GlyphBroad = 0.5;

uint GlyphCode(uint4 text, uint i)
{
    uint word = i < 4u ? text.x : (i < 8u ? text.y : (i < 12u ? text.z : text.w));
    return (word >> ((i & 3u) * 8u)) & 255u;
}

struct TextHit
{
    float Distance;     // mètres jusqu'au tracé le plus proche, dans sa case
    float Around;       // la même, prolongée hors des cases : une lueur ne s'arrête pas au bord d'une case
    float Index;        // signe le plus proche (-1 : aucun)
};

// Jusqu'où Around suit un texte hors de ses cases (m) : une lueur de néon y est sous un niveau d'image.
static const float TextAround = 0.35;

// Distance d'un point de la face (mètres) au tracé d'une ligne. Trois cases : celle du point et ses voisines, car un signe latin déborde
// de son pas. dx, dy : dérivées du point à l'écran, prises hors des branches.
TextHit TextDistance(Texture2D<float4> map, float2 p, float4 row, uint4 codes, float count, bool vertical, float slant, float2 dx, float2 dy)
{
    TextHit hit;
    hit.Distance = 1e3;
    hit.Around = 1e3;
    hit.Index = -1.0;
    if (count < 0.5 || row.z <= 0.0)
    {
        return hit;
    }

    float cell = row.z;
    float pitch = row.w;
    float2 q = p - row.xy;
    float i0 = clamp(round((vertical ? -q.y : q.x) / pitch), 0.0, count - 1.0);
    // Pente divisée par deux : un niveau plus fin, sinon la moyenne des distances efface les traits fins au loin.
    float2 gx = 0.5 * dx / (cell * GlyphGrid);
    float2 gy = 0.5 * dy / (cell * GlyphGrid);
    [unroll]
    for (int k = -1; k <= 1; k++)
    {
        float i = i0 + k;
        float2 local = vertical ? float2(q.x, q.y + i * pitch) : float2(q.x - i * pitch, q.y);
        local.x -= local.y * slant;
        float2 uv = local / cell + 0.5;
        float2 nearest = saturate(uv);
        float beyond = length(uv - nearest) * cell;
        if (i < 0.0 || i >= count || beyond > TextAround)
        {
            continue;
        }

        uint code = GlyphCode(codes, (uint)i);
        if (code == 0u)
        {
            continue;
        }

        float2 atlas = (float2(code % 16u, code / 16u) + clamp(float2(nearest.x, 1.0 - nearest.y), 0.004, 0.996)) / GlyphGrid;
        float2 d = map.SampleGrad(LinearClamp, atlas, gx, gy).rg;
        float distance = (d.x < 0.99 ? d.x * GlyphFine : max(d.y * GlyphBroad, GlyphFine)) * cell;
        if (beyond <= 0.0 ? distance < hit.Distance : hit.Distance > 1e2 && distance + beyond < hit.Around)
        {
            hit.Distance = beyond <= 0.0 ? distance : hit.Distance;
            hit.Index = i;
        }

        hit.Around = min(hit.Around, distance + beyond);
    }

    return hit;
}

// Couverture d'un trait d'épaisseur « half » (demi-largeur, mètres) à la distance d, adoucie sur aa : 1 dans le trait, 0 hors de lui.
float TextInk(TextHit hit, float half, float aa)
{
    return 1.0 - smoothstep(half - aa, half + aa, hit.Distance);
}

#endif
