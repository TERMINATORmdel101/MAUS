namespace Maus.Core.Follow;

/// <summary>Ce que donnent deux groupes de démarrages comparés entre eux.</summary>
public enum BootGap
{
    /// <summary>Pas d'écart net.</summary>
    None,

    /// <summary>Le second groupe est plus court.</summary>
    Shorter,

    /// <summary>Le second groupe est plus long.</summary>
    Longer,
}

/// <summary>
/// Deux groupes de démarrages de ce PC, comparés par leur durée habituelle (la médiane). Un écart n'est dit que si la médiane du second
/// groupe sort de la plage du premier, sans ses valeurs les plus rares (du 10e au 90e centile), et s'en éloigne d'au moins
/// <see cref="SmallestPercent"/> %. Ces deux repères sont un choix de MAUS, pas une norme publiée : les centiles, pour qu'un seul
/// démarrage hors du commun n'élargisse pas la plage pour toujours ; le pourcentage, pour ne pas annoncer un écart de quelques secondes.
/// L'écart est constaté : sa cause n'est jamais dite ici.
/// </summary>
/// <param name="Before">Médiane du premier groupe, en secondes.</param>
/// <param name="After">Médiane du second groupe, en secondes.</param>
/// <param name="Low">10e centile du premier groupe.</param>
/// <param name="High">90e centile du premier groupe.</param>
public sealed record BootComparison(BootGap Gap, double Before, double After, double Low, double High)
{
    /// <summary>Écart en dessous duquel rien n'est annoncé. Choix de MAUS.</summary>
    public const int SmallestPercent = 15;

    /// <param name="before">Durées du premier groupe ; au moins une.</param>
    /// <param name="after">Durées du second groupe ; au moins une.</param>
    public static BootComparison Compare(IReadOnlyCollection<double> before, IReadOnlyCollection<double> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var (was, now) = (Percentile(before, 0.5), Percentile(after, 0.5));
        var (low, high) = (Percentile(before, 0.1), Percentile(before, 0.9));
        var clear = Math.Abs(now - was) * 100 >= was * SmallestPercent;
        var gap = clear && now < low ? BootGap.Shorter : clear && now > high ? BootGap.Longer : BootGap.None;
        return new(gap, was, now, low, high);
    }

    /// <summary>Entre deux valeurs, la part qui convient de l'une et de l'autre : la moitié pour une médiane.</summary>
    private static double Percentile(IReadOnlyCollection<double> values, double rank)
    {
        if (values.Count == 0)
        {
            return double.NaN;
        }

        var sorted = values.Order().ToList();
        var position = rank * (sorted.Count - 1);
        var below = (int)position;
        var above = Math.Min(below + 1, sorted.Count - 1);
        return sorted[below] + ((sorted[above] - sorted[below]) * (position - below));
    }
}
