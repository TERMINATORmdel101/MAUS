// Benchmark MAUS, ville : vues d'essai des rayons (MAUS_VILLE_RAYONS_VUE, VilleRayReflections). Jamais demandées par une mesure.
#include "ville_rays.hlsli"

// Vers l'image, et vers la petite cible que le programme relit pour compter.
struct ViewOut
{
    float4 Image : SV_Target0;
    float4 Count : SV_Target1;
};

ViewOut Show(float4 color, float4 count)
{
    ViewOut o;
    o.Image = color;
    o.Count = count;
    return o;
}

// Couleurs du compte rendu, lues par VilleRayReflections.Report : une classe par canal plein.
static const float4 ViewSame = float4(0.0, 1.0, 0.0, 1.0);      // même distance que l'image
static const float4 ViewNear = float4(1.0, 1.0, 0.0, 1.0);      // à quelques centimètres : câble, barreau, autre niveau de détail
static const float4 ViewFarther = float4(1.0, 0.0, 0.0, 1.0);   // le rayon passe au travers de ce que l'image montre
static const float4 ViewCloser = float4(0.0, 0.0, 1.0, 1.0);    // le rayon est arrêté avant
static const float4 ViewSky = float4(0.0, 0.0, 0.0, 1.0);       // ciel des deux côtés

// Les rayons de la caméra, lancés dans l'arbre : ils doivent retrouver la profondeur dessinée.
float4 CompareDepth(FullscreenOut input)
{
    float depth = SceneDepth.Load(int3(input.Position.xy, 0));
    float3 direction = RayDirection(input.UV);
    RayHit hit = RayCast(CameraPos, direction, RayFar);
    bool sky = depth >= 1.0;
    if (hit.Triangle == RAY_NOTHING)
    {
        return sky ? ViewSky : ViewFarther;
    }

    if (sky)
    {
        return ViewCloser;
    }

    float seen = length(WorldFromDepth(input.UV, depth) - CameraPos);
    float gap = hit.Distance - seen;
    if (abs(gap) < 0.01 + 0.002 * seen)
    {
        return ViewSame;
    }

    return abs(gap) < 0.12 + 0.01 * seen ? ViewNear : (gap > 0.0 ? ViewFarther : ViewCloser);
}

ViewOut CameraPS(FullscreenOut input)
{
    float4 color = CompareDepth(input);
    return Show(color * 0.6, color);
}

// Nombre de noeuds lus par le rayon de la caméra : du bleu (peu) au vert (64) puis au rouge (128 et plus).
ViewOut VisitedPS(FullscreenOut input)
{
    RayHit hit = RayCast(CameraPos, RayDirection(input.UV), RayFar);
    float x = saturate(hit.Visited / 128.0) * 2.0;
    float4 heat = float4(saturate(x - 1.0), saturate(1.0 - abs(x - 1.0)), saturate(1.0 - x), 1.0);
    return Show(heat * 0.6, float4(hit.Visited / 255.0, 0.0, 0.0, 1.0));
}
