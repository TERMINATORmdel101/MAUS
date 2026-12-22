using System.Numerics;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Terre;

/// <summary>
/// Étalonnage de la Terre vue de l'orbite. L'exposition ne dépend que du temps, comme un photographe qui ouvre à la tombée de la
/// nuit : la nuit, l'appareil pose environ 60 fois plus longtemps (lumières des villes, lueur de l'air, étoiles). Le film reprend
/// le shader de la ville avec une balance neutre.
/// </summary>
internal static class TerreLook
{
    /// <summary>Réglages de <see cref="TerreLensFilm"/> (shader ville_lens_film.hlsl).</summary>
    public static readonly FilmLook Film = new()
    {
        FlareThreshold = 3f,
        Ghosts = 0.0004f,
        Streak = 0.01f,
        Halo = 0.004f,
        Veil = 0.02f,
        Grain = 0.012f,
        ShadowGrain = 0.006f,
        Sharpen = 0.25f,
        Crosstalk = 0.015f,
        WhiteBalance = new Vector3(1f, 1f, 1f),
        SurfaceSaturation = 1f,
        SourceSaturation = 1.15f,
        ColdShadows = 0.15f,
        Halation = 0.035f,
    };

    /// <summary>Chaîne commune : halo, vignettage, aberration et courbe de type ACES.</summary>
    public static readonly ColorGrade Grade = new()
    {
        Exposure = 1f,
        BloomIntensity = 0.5f,
        BloomThreshold = 1.5f,
        Vignette = 0.32f,
        Grain = 0.002f,
        Aberration = 0.0015f,
        Lift = new Vector3(-0.012f, -0.012f, -0.01f),
        Saturation = 1.08f,
        Gain = Vector3.One,
        Contrast = 1.1f,
        Sharpen = 0f,
    };

    /// <summary>Éclairement du soleil hors de l'atmosphère (unités de l'image HDR avant exposition).</summary>
    public const float SunIrradiance = 9f;

    /// <summary>Éclat des lumières des villes, de la lueur verte de l'air (oxygène, 557,7 nm, vers 97 km), des étoiles, des éclairs.</summary>
    public const float NightLights = 0.05f;

    public const float Airglow = 0.35e-5f;

    public const float Stars = 0.004f;

    public const float Lightning = 0.03f;

    /// <summary>
    /// Éclairement de la lune (mêmes unités que <see cref="SunIrradiance"/>). La vraie lune est 400 000 fois plus faible que le
    /// soleil ; ici l'appareil ne pose que 45 fois plus longtemps la nuit, donc la lune est réglée pour que les nuages et la mer
    /// se lisent en gris-bleu sous cette pose, bien en dessous des lumières des villes (comme sur les films de nuit des stations).
    /// </summary>
    public const float Moonlight = 0.045f;

    /// <summary>Altitude (km) d'une valeur pleine du relief, exagérée trois fois pour que les ombres des montagnes se lisent d'en haut.</summary>
    public const float ReliefKm = 3f * 6.4f;

    // Exposition selon le temps : jour, coucher (on ouvre peu à peu), nuit, aube (on referme vite quand le soleil revient vers
    // t = 70), puis de nouveau le jour.
    private static readonly (double Time, float Value)[] ExposureKeys =
    [
        (0, 1f), (24, 1f), (29, 1.3f), (30.5, 2.2f), (32, 5f), (34, 12f), (36.5, 26f), (39.5, 45f), (63, 45f), (67, 22f), (70, 7f), (72, 3f), (74.5, 1.5f), (78, 1.1f), (96, 1f),
    ];

    public static float ExposureAt(double time) => VilleKeys.Smooth(ExposureKeys, time);

    /// <summary>
    /// Le film travaille sur l'image avant exposition : son grain des ombres, qui s'ajoute, est divisé par l'exposition, sans quoi
    /// la pose de nuit (× 45) le changerait en neige.
    /// </summary>
    public static FilmLook FilmAt(double time) => Film with { ShadowGrain = Film.ShadowGrain / ExposureAt(time) };

    public static ColorGrade GradeAt(double time) => Grade with { Exposure = ExposureAt(time) };
}
