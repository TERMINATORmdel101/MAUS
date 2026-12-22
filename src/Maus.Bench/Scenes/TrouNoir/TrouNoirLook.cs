using System.Numerics;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.TrouNoir;

/// <summary>
/// Étalonnage du trou noir. L'exposition ne dépend que du temps, jamais de ce que la caméra voit. Le film reprend les réglages de la
/// ville (<see cref="FilmLook"/>, même shader) avec une balance neutre : le blanc de 6 500 K reste blanc, les couleurs viennent du disque.
/// </summary>
internal static class TrouNoirLook
{
    /// <summary>Réglages de <see cref="TrouNoirLensFilm"/> (shader ville_lens_film.hlsl).</summary>
    public static readonly FilmLook Film = new()
    {
        FlareThreshold = 2f,
        Ghosts = 0.008f,
        Streak = 0.014f,
        Halo = 0.003f,
        Veil = 0.028f,
        Grain = 0.011f,
        ShadowGrain = 0.003f,
        Sharpen = 0.2f,
        Crosstalk = 0.02f,
        WhiteBalance = new Vector3(1f, 1f, 1f),
        SurfaceSaturation = 1f,
        SourceSaturation = 1.25f,
        ColdShadows = 0.25f,
        Halation = 0.045f,
    };

    /// <summary>Chaîne commune : halo, vignettage, aberration et courbe de type ACES.</summary>
    public static readonly ColorGrade Grade = new()
    {
        Exposure = 1f,
        BloomIntensity = 0.65f,
        BloomThreshold = 1.2f,
        Vignette = 0.38f,
        Grain = 0.002f,
        Aberration = 0.0022f,
        Lift = new Vector3(-0.02f, -0.02f, -0.015f),
        Saturation = 1.1f,
        Gain = Vector3.One,
        Contrast = 1.08f,
        Sharpen = 0f,
    };

    /// <summary>Disque : température au maximum (kelvins, émise), éclat, puissance du facteur Doppler, opacité.</summary>
    public static readonly Vector4 Disk = new(6600f, 0.3f, 3f, 0.8f);

    /// <summary>Ciel : éclat des étoiles, de la nébuleuse, de la poussière.</summary>
    public static readonly Vector4 Sky = new(0.8f, 0.45f, 0.9f, 0f);

    // Exposition selon le temps : on ferme un peu en approchant, quand le disque remplit le cadre.
    private static readonly (double Time, float Value)[] ExposureKeys =
    [
        (0, 1.2f), (40, 0.95f), (80, 0.8f), (96, 0.75f),
    ];

    public static ColorGrade GradeAt(double time) => Grade with { Exposure = VilleKeys.Smooth(ExposureKeys, time) };
}
