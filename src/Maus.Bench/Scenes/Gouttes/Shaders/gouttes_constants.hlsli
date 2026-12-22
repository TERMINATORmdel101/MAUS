// Benchmark MAUS, gouttes : constantes de la scène (GouttesConstants en C#, même ordre), direction des rayons et géométrie de la
// vitre. Sans aucune ressource : la passe de composition l'inclut seule et garde ses propres registres de textures.
// Unités : centimètres et secondes physiques (le ralenti est appliqué par le C#) ; l'eau au repos est le plan y = 0. Écrit pour MAUS.
#ifndef GOUTTES_CONSTANTS_HLSLI
#define GOUTTES_CONSTANTS_HLSLI

#include "common.hlsli"

cbuffer GouttesConstants : register(b1)
{
    float4 Lens;        // x = distance de mise au point (cm, le long de l'axe), y = rayon de la pupille (cm), z = pose (s physiques), w = rayons par pixel
    float4 Clock;       // x = temps physique de l'image (s), y = ralenti (s physiques par seconde de la scène), z = pas de marche au plus, w = 1 si fil du processeur
    float4 Grid;        // x, y = coin (x, z) de la grille d'eau, z = côté (cm), w = texels par côté
    float4 GridRange;   // x = hauteur la plus basse de la grille, y = la plus haute, z = profondeur du bassin, w = impacts publiés
    float4 Panel;       // x = z du pied de la vitre, y = sin de l'inclinaison, z = cos, w = x du bord gauche
    float4 PanelSize;   // x = largeur (cm), y = hauteur le long de la pente, z = côté d'une case, w = cases en largeur
    float4 PanelGrid;   // x = cases en hauteur, y = places par case, z = gouttes publiées, w = texels du masque en largeur
    float4 Mist;        // x = texels du masque en hauteur, y = côté d'un texel (cm), z = libre, w = âge de la vitre (s physiques)
    float4 SunLight;    // rgb = éclat du soleil, w = rayon angulaire du disque (rad)
    float4 Sky;         // x = ciel, y = lueur autour du soleil, z = éclat des lumières lointaines, w = hauteur de la rive (rad)
    float4 WaterLook;   // rgb = absorption de l'eau (par cm), w = diffusion dans l'eau (par cm)
    float4 Ambient;     // rgb = lumière du ciel reçue par le fond, w = gain des caustiques
    float4 PixelInfo;   // x = angle d'un pixel (rad), y = flou de l'infini (rad), z = limite d'éclat d'un rayon, w = mode léger
    float4 Spare;       // passes du chargement : x = flou du lointain cuit (rad), y = rayon du flou ajouté par une passe de flou (rad)
    float4 GlassBox;    // carte de l'eau sur la vitre : x, y = coin (u, v) en cm, z, w = étendue (cm)
    float4 GlassTexels; // x, y = texels de la carte, z = côté d'un texel (cm), w = texels par côté d'une tuile des maxima
    float4 GlassLook;   // x = échantillons par pixel, y = voile du verre, z = densité de la brume, w = 1 si la vitre est dans le cadre
};

// Direction du rayon tirée de la seule rotation de la vue (comme ViewRayDirection des scènes Terre et Montagne) : ni la position de la
// caméra ni la profondeur n'interviennent, l'image ne tremble pas d'une image à l'autre. Décalage sous-pixel compris (nul ici).
// ViewRayDirection est définie une seule fois, dans common.hlsli, pour toutes les scènes (même calcul qu'ici auparavant).

// Axes de la caméra dans le monde (rotation seule).
float3 ViewAxis(float3 local)
{
    return normalize(mul(float4(local, 0.0), InvView).xyz);
}

// La vitre : pied le long de z = Panel.x à partir de x = Panel.w, penchée en arrière.
float3 PanelFoot()
{
    return float3(Panel.w, 0.0, Panel.x);
}

// Vers le haut de la pente, dans le plan de la vitre.
float3 PanelSlope()
{
    return float3(0.0, Panel.z, Panel.y);
}

// Normale de la face mouillée, tournée vers la caméra et vers le ciel.
float3 PanelNormal()
{
    return float3(0.0, Panel.y, -Panel.z);
}

// (u le long du pied, v le long de la pente, hauteur au-dessus du verre).
float3 PanelCoords(float3 p)
{
    float3 q = p - PanelFoot();
    return float3(q.x, dot(q, PanelSlope()), dot(q, PanelNormal()));
}

// Rencontre d'un rayon et du plan de la vitre (sans limites) ; NoHit derrière la caméra ou à rebours.
float PanelPlane(float3 o, float3 d)
{
    float dn = dot(d, PanelNormal());
    float z = PanelCoords(o).z;
    return z > 0.0 && dn < -1e-5 ? z / -dn : 1e9;
}

// Rayon angulaire du flou de l'objectif mince pour un point à la distance axiale z (rad).
float AxialBlur(float z)
{
    return Lens.y * abs(1.0 / max(z, 0.05) - 1.0 / Lens.x);
}

#endif
