// Benchmark MAUS, ville : murs, métaux et sols photographiés (Poly Haven, CC0), lus par leur numéro dans deux tableaux de textures.
// Inclus par ville_materials.hlsli. VilleScans.cs les charge et dit ce que porte chaque canal ; VilleShaderTests vérifie que les numéros,
// les côtés et les profondeurs sont les mêmes des deux côtés.
//
// Choisir une lecture :
//   ScanRead       une photo telle quelle, droite (le haut de la photo est en haut du mur) : ce qui a un motif (briques, carrelage) ;
//   ScanReadHex    la même sans répétition visible : ce qui n'a pas de motif aligné (bitume, béton, rouille, gravats) ; trois fois plus lourd ;
//   ScanHeight, ScanHeightHex  la hauteur seule, pour la marche dans le relief : mêmes places que les deux premières.
// Toutes prennent grad = MatGrad(p), en mètres par pixel : elles valent donc aussi pour un point touché par un rayon.
#ifndef MAUS_VILLE_SCANS_HLSLI
#define MAUS_VILLE_SCANS_HLSLI

Texture2DArray<float4> ScanColorMap : register(t5);   // couleur ; rugosité dans l'alpha
Texture2DArray<float4> ScanShapeMap : register(t6);   // RG normale (le vert monte), B hauteur (1 en haut), A ordre d'usure, en rang

#define SCAN_BRICKBROKEN 0
#define SCAN_BRICKMIXED 1
#define SCAN_BRICKWORN 2
#define SCAN_BRICKPLAIN 3
#define SCAN_BRICKPATCHED 4
#define SCAN_PLASTERFALLEN 5
#define SCAN_CONCRETECRACKED 6
#define SCAN_CONCRETEDIRTY 7
#define SCAN_PAINTFLAKING 8
#define SCAN_FACADETILES 9
#define SCAN_ASPHALTCRACKED 10
#define SCAN_ASPHALTWORN 11
#define SCAN_SLABWORN 12
#define SCAN_RUBBLE 13
#define SCAN_METALPEELING 14
#define SCAN_SHUTTERRUSTED 15

// Côté réel de chaque photo et profondeur de son relief, en mètres.
static const float ScanSize[16] = { 1.8, 1.7, 2.0, 2.01, 1.5, 1.85, 1.0, 3.0, 1.8, 2.11, 3.0, 2.0, 5.0, 2.0, 2.0, 1.8 };
static const float ScanDepth[16] = { 0.055, 0.02, 0.03, 0.009, 0.026, 0.024, 0.016, 0.012, 0.004, 0.005, 0.018, 0.01, 0.02, 0.05, 0.0025, 0.018 };

#ifdef MAUS_LIGHT
static const float ScanTexels = 512.0;
#else
static const float ScanTexels = 2048.0;
#endif

struct ScanTexel
{
    float3 Color;   // albédo, lumière linéaire
    float Rough;
    float2 Tilt;    // normale dans le repère de la surface : x le long, y vers le haut
    float Height;   // 0 au fond, 1 au plus haut
    float Order;    // rang 0-1 : voir VilleScanOrder
};

// L'image a sa première ligne en haut : y du mur et v de la texture vont en sens contraire.
float3 ScanPlace(int scan, float2 p)
{
    return float3(float2(p.x, -p.y) / ScanSize[scan], scan);
}

ScanTexel ScanUnpack(float4 color, float4 shape)
{
    ScanTexel t;
    t.Color = color.rgb;
    t.Rough = color.a;
    t.Tilt = shape.rg * 2.0 - 1.0;
    t.Height = shape.b;
    t.Order = shape.a;
    return t;
}

ScanTexel ScanRead(int scan, float2 p, float4 grad)
{
    float3 place = ScanPlace(scan, p);
    float4 g = float4(grad.x, -grad.y, grad.z, -grad.w) / ScanSize[scan];
    return ScanUnpack(ScanColorMap.SampleGrad(AnisoWrap, place, g.xy, g.zw), ScanShapeMap.SampleGrad(AnisoWrap, place, g.xy, g.zw));
}

float ScanLevel(int scan, float pixel)
{
    return max(log2(max(pixel, 1e-6) * ScanTexels / ScanSize[scan]), 0.0);
}

float ScanHeight(int scan, float2 p, float pixel)
{
    return ScanShapeMap.SampleLevel(AnisoWrap, ScanPlace(scan, p), ScanLevel(scan, pixel)).b;
}

// Sans répétition : trois morceaux de la photo, pris au hasard, se relaient sur une grille de triangles (E. Heitz et F. Neyret, 2018 ;
// M. Mikkelsen, « Practical Real-Time Hex-Tiling », 2022). Là où ils se touchent, le plus haut l'emporte, comme deux tas de gravier.
// turn : 1 pour les tourner aussi (un sol), 0 pour les garder droits (un mur, où l'eau descend).
struct ScanHex
{
    float2 A;
    float2 B;
    float2 C;
    float2 TurnA;   // cosinus et sinus de chaque morceau
    float2 TurnB;
    float2 TurnC;
    float3 Weight;
};

float2 ScanTurn(float2 v, float2 turn)
{
    return float2(v.x * turn.x - v.y * turn.y, v.x * turn.y + v.y * turn.x);
}

float2 ScanTurnBack(float2 v, float2 turn)
{
    return float2(v.x * turn.x + v.y * turn.y, v.y * turn.x - v.x * turn.y);
}

float2 ScanPiece(float2 p, float2 corner, float cell, float seed, float turn, out float2 rotation)
{
    float3 h = Hash33(float3(corner, seed));
    sincos(h.z * TAU * turn, rotation.y, rotation.x);
    float2 center = float2(corner.x + corner.y * 0.5, corner.y * 0.8660254) * cell;
    return ScanTurn(p - center, rotation) + h.xy * 37.0;
}

ScanHex ScanHexAt(float2 p, float cell, float seed, float turn)
{
    float2 q = p / cell;
    float2 skewed = float2(q.x - q.y * 0.57735027, q.y * 1.15470054);
    float2 corner = floor(skewed);
    float3 t = float3(skewed - corner, 0.0);
    t.z = 1.0 - t.x - t.y;
    float s = step(0.0, -t.z);
    float s2 = 2.0 * s - 1.0;
    ScanHex h;
    h.Weight = float3(-t.z * s2, s - t.y * s2, s - t.x * s2);
    h.Weight *= h.Weight * h.Weight;
    h.A = ScanPiece(p, corner + s, cell, seed, turn, h.TurnA);
    h.B = ScanPiece(p, corner + float2(s, 1.0 - s), cell, seed, turn, h.TurnB);
    h.C = ScanPiece(p, corner + float2(1.0 - s, s), cell, seed, turn, h.TurnC);
    return h;
}

float3 ScanHexBlend(float3 weight, float3 heights)
{
    float3 w = weight * exp2(heights * 9.0);
    return w / max(w.x + w.y + w.z, 1e-6);
}

float ScanHeightHex(int scan, float2 p, float pixel, float seed, float turn)
{
    ScanHex h = ScanHexAt(p, ScanSize[scan] * 0.55, seed, turn);
    float level = ScanLevel(scan, pixel);
    float3 heights = float3(ScanShapeMap.SampleLevel(AnisoWrap, ScanPlace(scan, h.A), level).b,
        ScanShapeMap.SampleLevel(AnisoWrap, ScanPlace(scan, h.B), level).b,
        ScanShapeMap.SampleLevel(AnisoWrap, ScanPlace(scan, h.C), level).b);
    return dot(ScanHexBlend(h.Weight, heights), heights);
}

ScanTexel ScanReadTurned(int scan, float2 p, float4 grad, float2 turn)
{
    ScanTexel t = ScanRead(scan, p, float4(ScanTurn(grad.xy, turn), ScanTurn(grad.zw, turn)));
    t.Tilt = ScanTurnBack(t.Tilt, turn);
    return t;
}

ScanTexel ScanReadHex(int scan, float2 p, float4 grad, float seed, float turn)
{
    ScanHex h = ScanHexAt(p, ScanSize[scan] * 0.55, seed, turn);
    ScanTexel a = ScanReadTurned(scan, h.A, grad, h.TurnA);
    ScanTexel b = ScanReadTurned(scan, h.B, grad, h.TurnB);
    ScanTexel c = ScanReadTurned(scan, h.C, grad, h.TurnC);
    float3 w = ScanHexBlend(h.Weight, float3(a.Height, b.Height, c.Height));
    ScanTexel t;
    t.Color = a.Color * w.x + b.Color * w.y + c.Color * w.z;
    t.Rough = dot(w, float3(a.Rough, b.Rough, c.Rough));
    t.Tilt = a.Tilt * w.x + b.Tilt * w.y + c.Tilt * w.z;
    t.Height = dot(w, float3(a.Height, b.Height, c.Height));
    t.Order = dot(w, float3(a.Order, b.Order, c.Order));
    return t;
}

// Couleur moyenne d'une photo : son dernier niveau de détail.
float3 ScanMean(int scan)
{
    return max(ScanColorMap.SampleLevel(AnisoWrap, float3(0.5, 0.5, scan), 12.0).rgb, 0.002);
}

// La part share (0-1) de la surface qui s'use la première, d'après son rang. soft : largeur du bord, en rang.
float ScanWorn(float order, float share, float soft)
{
    return smoothstep(-soft, soft, order - (1.0 - share)) * saturate(share * 40.0);
}

#endif
