using System.Numerics;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Gouttes;

/// <summary>
/// Étalonnage des gouttes : fin de journée chaude, noirs vrais dans l'eau et la rive, lumières lointaines en disques. L'exposition ne dépend
/// que du temps. Le film reprend le shader de la ville (<see cref="FilmLook"/>, ville_lens_film.hlsl).
/// </summary>
internal static class GouttesLook
{
    /// <summary>Réglages de <see cref="GouttesLensFilm"/>.</summary>
    public static readonly FilmLook Film = new()
    {
        FlareThreshold = 3f,
        Ghosts = 0.006f,
        Streak = 0.004f,
        Halo = 0.004f,
        Veil = 0.022f,
        Grain = 0.012f,
        ShadowGrain = 0.004f,
        Sharpen = 0.15f,
        Crosstalk = 0.02f,
        WhiteBalance = new Vector3(1f, 0.97f, 0.93f),
        SurfaceSaturation = 1f,
        SourceSaturation = 1.15f,
        ColdShadows = 0.18f,
        Halation = 0.05f,
    };

    /// <summary>Chaîne commune : halo, vignettage, aberration et courbe de type ACES.</summary>
    public static readonly ColorGrade Grade = new()
    {
        Exposure = 1f,
        BloomIntensity = 0.4f,
        BloomThreshold = 1.4f,
        Vignette = 0.42f,
        Grain = 0.002f,
        Aberration = 0.0018f,
        Lift = new Vector3(-0.012f, -0.012f, -0.01f),
        Saturation = 1.06f,
        Gain = Vector3.One,
        Contrast = 1.1f,
        Sharpen = 0f,
    };

    /// <summary>Éclat du disque solaire (rgb) et son rayon angulaire, un peu plus grand que le vrai.</summary>
    public static readonly Vector4 SunLight = new(1100f * 1f, 1100f * 0.56f, 1100f * 0.26f, 0.016f);

    /// <summary>Ciel, lueur autour du soleil, éclat des lumières lointaines, hauteur de la rive (rad).</summary>
    public static readonly Vector4 Sky = new(0.36f, 0.8f, 1.4f, 0.045f);

    /// <summary>Absorption de l'eau du bassin (par cm, eau un peu brune : le bleu se perd d'abord) et diffusion.</summary>
    public static readonly Vector4 Water = new(0.08f, 0.12f, 0.24f, 0.02f);

    /// <summary>Lumière du ciel reçue par le fond, et part des caustiques dans la lumière du soleil au fond.</summary>
    public static readonly Vector4 Ambient = new(0.06f, 0.05f, 0.055f, 1f);

    /// <summary>Densité de la brume de gouttelettes sur la vitre (1 : jusqu'à un tiers du verre couvert là où elle est la plus dense).</summary>
    public const float Mist = 0.75f;

    /// <summary>Voile du verre (poussière fine, traces sèches) : part de la lumière qu'il renvoie.</summary>
    public const float GlassVeil = 0.03f;

    /// <summary>Limite d'éclat d'un rayon avant la moyenne du pixel : un reflet du soleil ne fait pas d'étincelle isolée.</summary>
    public const float RayClamp = 400f;

    private static readonly (double Time, float Value)[] ExposureKeys =
    [
        (0, 1.5f), (38, 1.45f), (54, 0.95f), (80, 0.95f), (88, 1.1f), (96, 1.1f),
    ];

    public static ColorGrade GradeAt(double time) => Grade with { Exposure = VilleKeys.Smooth(ExposureKeys, time) };
}
