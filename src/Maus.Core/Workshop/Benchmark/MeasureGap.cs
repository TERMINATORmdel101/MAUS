namespace Maus.Core.Workshop.Benchmark;

/// <summary>
/// Trou dans une mesure : la boucle d'un test tourne plusieurs fois par seconde ; si plus de <see cref="Limit"/> séparent deux tours,
/// le PC s'est arrêté entre les deux (mise en veille, le plus souvent) et la durée du test ne veut plus rien dire. L'heure doit venir
/// d'un <see cref="System.Diagnostics.Stopwatch"/> : d'après Microsoft, il continue de compter pendant la veille
/// (learn.microsoft.com/windows/win32/sysinfo/acquiring-high-resolution-time-stamps). Une veille plus courte que la limite n'est pas vue.
/// </summary>
/// <param name="clock">L'heure de la mesure.</param>
public sealed class MeasureGap(Func<TimeSpan> clock)
{
    /// <summary>Limite choisie par MAUS : bien plus qu'une image lente, bien moins qu'une veille.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private TimeSpan _last = clock();

    /// <summary>Un test commence : le temps passé avant lui ne compte pas.</summary>
    public void Reset() => _last = clock();

    /// <summary>À chaque tour de boucle : la durée du trou depuis le tour d'avant, ou <c>null</c> s'il n'y en a pas.</summary>
    public TimeSpan? Check()
    {
        var now = clock();
        var gap = now - _last;
        _last = now;
        return gap > Limit ? gap : null;
    }
}
