using System.Numerics;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Desert;

/// <summary>
/// La tempête selon le temps seul, jamais selon le processeur : front du mur de sable (haboob) qui avance contre la caméra, hauteur du
/// mur, vent et poussière qui montent à mesure qu'il approche, soleil bas qui se voile. Mêmes valeurs dans les shaders (registre b0,
/// Params0 à Params3 : voir <see cref="Constants"/>).
/// </summary>
internal static class DesertStorm
{
    /// <summary>Vent de la tempête (vers où il souffle) : il vient du mur, droit sur la caméra, un peu vers la droite de l'image.</summary>
    public static readonly Vector2 Wind = Vector2.Normalize(new Vector2(-0.3f, -1f));

    /// <summary>Vers où avance le front : contre le vent, qui vient de lui.</summary>
    public static readonly Vector2 Upwind = -Wind;

    /// <summary>Soleil de fin d'après-midi, à 15 degrés, devant la caméra et un peu à droite de l'image (x négatif).</summary>
    public static readonly Vector3 SunDirection = Vector3.Normalize(new Vector3(-0.33f, 0.259f, 0.908f));

    /// <summary>Lumière du soleil avant la poussière (déjà rougie par l'air clair d'une fin d'après-midi).</summary>
    public static readonly Vector3 SunColor = new Vector3(1f, 0.9f, 0.76f) * 3.4f;

    /// <summary>
    /// Distance du front à l'origine (m), comptée vers l'amont : 3,3 km au début, 31,5 m/s, puis il accélère à partir de t = 40 (le courant
    /// de densité se creuse en approchant) : 1,3 km à t = 60, il passe sur la caméra vers t = 84 et l'engloutit jusqu'à la fin.
    /// </summary>
    public static float FrontAt(double time)
    {
        var t = (float)time;
        var late = MathF.Max(t - 40f, 0f);
        return 3300f - (31.5f * t) - (FrontSurge * late * late);
    }

    // Accélération du front après t = 40 (m/s², la moitié) : 54 m/s quand il passe.
    private const float FrontSurge = 0.25f;

    /// <summary>Hauteur moyenne du mur (m) : il paraît grandir en approchant, et monte un peu.</summary>
    public static float WallTopAt(double time) => 950f + (300f * (float)(time / 96.0));

    /// <summary>Force de la tempête autour de la caméra, de 0,1 au début à 0,9 à la fin : vent, poussière, voiles au sol.</summary>
    public static float StrengthAt(double time)
    {
        var camera = DesertCamera.GroundPoint(time);
        var gap = MathF.Max(FrontAt(time) - Vector2.Dot(camera, Upwind), 0f);
        return MathF.Exp(-gap / 1400f);
    }

    /// <summary>Vent à 10 m (m/s), qui forcit avec la tempête.</summary>
    public static float WindAt(double time) => 5f + (15f * StrengthAt(time));

    /// <summary>Chemin parcouru par l'air depuis t = 0 (m) : les motifs de poussière et de voiles avancent avec lui, sans à-coup.</summary>
    public static float DriftAt(double time)
    {
        if (time <= 0)
        {
            return 0f;
        }

        // Intégrale par la méthode de Simpson : le vent ne dépend que du temps, et varie lentement.
        const int Steps = 48;
        var h = time / Steps;
        var sum = WindAt(0) + WindAt(time);
        for (var i = 1; i < Steps; i++)
        {
            sum += WindAt(i * h) * (i % 2 == 0 ? 2f : 4f);
        }

        return (float)(sum * h / 3.0);
    }

    /// <summary>Extinction de la poussière en suspension au ras du sol (par mètre), hors du mur : de 25 km de visibilité à environ 2,5 km.</summary>
    public static float HazeAt(double time)
    {
        var s = StrengthAt(time);
        return 0.00012f + (0.0012f * s * s);
    }

    /// <summary>Constantes de la tempête pour les shaders : Params0 à Params2 de b0.</summary>
    public static (Vector4 Params0, Vector4 Params1, Vector4 Params2) Constants(double time)
    {
        var wind = WindAt(time);
        return (
            new Vector4(FrontAt(time), WallTopAt(time), StrengthAt(time), HazeAt(time)),
            new Vector4(Wind, wind, DriftAt(time)),
            new Vector4(Upwind, (float)time, 0f));
    }
}

/// <summary>Étalonnage de la scène. L'exposition ne dépend que du temps : la lumière qui tombe se voit, l'opérateur n'en rattrape qu'une partie.</summary>
internal static class DesertLook
{
    /// <summary>Film : jour, poussière, pas de dominante froide de nuit.</summary>
    public static readonly FilmLook Film = new()
    {
        FlareThreshold = 6f,
        Ghosts = 0.006f,
        Streak = 0.006f,
        Halo = 0.003f,
        Veil = 0.02f,
        Grain = 0.03f,
        ShadowGrain = 0.0015f,
        Sharpen = 0.3f,
        Crosstalk = 0.02f,
        WhiteBalance = new Vector3(1f, 0.98f, 0.96f),
        SurfaceSaturation = 1f,
        SourceSaturation = 1f,
        ColdShadows = 0.08f,
        Halation = 0.025f,
    };

    /// <summary>Flou de l'air : la poussière étale chaque point au loin, d'autant plus que la tempête approche (réglé aussi par le temps).</summary>
    public static readonly LensLook Lens = new() { AirBlur = 3.6f, AirStart = 40f, AirScale = 700f };

    public static readonly ColorGrade Grade = new()
    {
        Exposure = 1f,
        BloomIntensity = 0.3f,
        BloomThreshold = 3f,
        Vignette = 0.28f,
        Grain = 0.002f,
        Aberration = 0.0015f,
        Lift = new Vector3(0f, 0f, 0f),
        Saturation = 1f,
        Gain = Vector3.One,
        Contrast = 1.06f,
        Sharpen = 0f,
    };

    private static readonly (double Time, float Value)[] ExposureKeys =
    [
        (0, 0.85f), (40, 0.9f), (70, 1.05f), (84, 1.2f), (96, 1.6f),
    ];

    public static float ExposureAt(double time) => VilleKeys.Smooth(ExposureKeys, time);

    public static ColorGrade GradeAt(double time) => Grade with { Exposure = ExposureAt(time) };
}
