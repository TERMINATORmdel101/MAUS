namespace Maus.Bench.Ui;

/// <summary>
/// Éblouissement : la touche « é » pendant une scène (voir <see cref="Accepts"/>) blanchit l'image d'un coup, puis la vue revient en
/// <see cref="Duration"/> secondes, d'abord voilée et un peu floue, comme des yeux qui se remettent d'un éclair.
/// Prudence pour les personnes photosensibles : un seul éclair par appui, et tout appui pendant l'éclair ou dans les
/// <see cref="Rest"/> secondes qui suivent est ignoré ; l'effet ne se répète jamais tout seul.
/// Logique seule, sans carte graphique : le dessin est fait par le benchmark avec l'interface.
/// </summary>
internal sealed class Dazzle
{
    /// <summary>Durée du retour à l'image normale, en secondes.</summary>
    public const double Duration = 1.5;

    /// <summary>Repos obligatoire après la fin de l'éclair avant d'en accepter un autre, en secondes.</summary>
    public const double Rest = 3.0;

    /// <summary>Blanc plein tenu au tout début, en secondes (l'éclair lui-même).</summary>
    public const double Hold = 0.06;

    /// <summary>
    /// L'appui compte partout dans une passe d'essai ; pendant une vraie passe, seulement au début de la mise en route d'une scène, assez
    /// tôt pour que l'éclair soit fini avant la mesure.
    /// </summary>
    /// <param name="trial">Passe d'essai, dont rien n'est gardé.</param>
    /// <param name="elapsed">Temps depuis le début de la scène, en secondes.</param>
    /// <param name="warmup">Durée de la mise en route, en secondes.</param>
    public static bool Accepts(bool trial, double elapsed, double warmup) => trial || elapsed < warmup - Duration;

    private double? _start;

    /// <summary>Demande un éclair à l'instant <paramref name="now"/> (secondes). Faux si l'appui est ignoré.</summary>
    public bool Trigger(double now)
    {
        if (_start is { } start && now - start < Duration + Rest)
        {
            return false;
        }

        _start = now;
        return true;
    }

    /// <summary>Aspect de l'image à l'instant <paramref name="now"/> ; <see cref="DazzleLook.None"/> hors éclair.</summary>
    public DazzleLook At(double now) => _start is { } start ? Curve(now - start) : DazzleLook.None;

    /// <summary>
    /// Courbe de l'éclair, <paramref name="age"/> secondes après l'appui. Le voile blanc retombe vite puis s'attarde
    /// (décroissance exponentielle ramenée à zéro à la fin) ; le flou part plus lentement, comme la vue qui se refait.
    /// </summary>
    public static DazzleLook Curve(double age)
    {
        if (age < 0 || age >= Duration)
        {
            return DazzleLook.None;
        }

        if (age < Hold)
        {
            return new DazzleLook(1f, 1f);
        }

        var u = (age - Hold) / (Duration - Hold);
        var veil = (Math.Exp(-4 * u) - Math.Exp(-4)) / (1 - Math.Exp(-4));
        var blur = Math.Pow(1 - u, 1.6);
        return new DazzleLook((float)veil, (float)blur);
    }
}

/// <summary>Voile blanc (0 à 1, 1 = blanc plein) et flou (0 à 1) d'une image pendant un éblouissement.</summary>
internal readonly record struct DazzleLook(float Veil, float Blur)
{
    public static DazzleLook None => default;

    public bool Active => Veil > 0f || Blur > 0f;
}
