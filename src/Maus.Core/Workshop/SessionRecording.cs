using System.Globalization;
using System.Text;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Minimum, moyenne et maximum d'une mesure sur la session (valeurs absentes ignorées).</summary>
public readonly record struct SessionStat(double? Min, double? Average, double? Max)
{
    public static SessionStat Of(IEnumerable<double?> values)
    {
        var list = values.OfType<double>().ToList();
        return list.Count == 0 ? default : new SessionStat(list.Min(), list.Average(), list.Max());
    }
}

/// <summary>Bilan d'une session : ce qui a chauffé, ce qui a limité, ce qui a manqué.</summary>
public sealed record SessionSummary(
    TimeSpan Duration,
    int Samples,
    SessionStat CpuLoad,
    SessionStat CpuMhz,
    SessionStat CpuTemperature,
    SessionStat CpuPower,
    SessionStat GpuLoad,
    SessionStat GpuTemperature,
    SessionStat GpuClock,
    SessionStat GpuPower,
    SessionStat Memory,
    IReadOnlyList<string> Findings);

/// <summary>
/// Relevé pendant une partie (ou tout autre usage) : un échantillon par seconde, puis un bilan honnête et un export CSV.
/// Rien n'est envoyé : le fichier reste sur le PC.
/// </summary>
public sealed class SessionRecording(DateTimeOffset start)
{
    private readonly List<SensorSnapshot> _samples = [];

    public DateTimeOffset Start { get; } = start;

    /// <summary>Les seuils de ce bilan ne viennent pas d'une norme : l'écran le dit.</summary>
    public static string ThresholdNote => T("Seuils de ce bilan : processeur à moins de 3 °C de sa limite ou carte graphique à son seuil de ralentissement pendant 10 % du temps ; cœur à 95 % avec une carte graphique sous 85 % pendant 30 % du temps ; carte graphique à 95 % pendant 50 % du temps ; mémoire remplie à 90 % pendant 10 % du temps ; pour écarter une surchauffe, température et limite lues pendant 90 % du temps au moins (jusqu'à dix mesures manquantes admises au début). Ils sont choisis par MAUS, sans source publiée.");

    /// <summary>Mesures qui peuvent manquer au début sans compter : le pilote des sondes s'ouvre encore. Choisi par MAUS, annoncé par <see cref="ThresholdNote"/>.</summary>
    private const int OpeningSamples = 10;

    public int Count => _samples.Count;

    public void Add(SensorSnapshot snapshot) => _samples.Add(snapshot);

    public TimeSpan Elapsed => _samples.Count == 0 ? TimeSpan.Zero : _samples[^1].At - Start;

    /// <param name="cpuMaxC">Limite de température du processeur selon son fabricant, si connue.</param>
    /// <param name="frames">
    /// Ce que les images mesurées disent de la limite (<see cref="FrameAdvice.Limit"/>) : plus direct que les charges, il écarte
    /// l'avis contraire tiré d'elles. Sans image mesurée, <see cref="FrameLimit.Unknown"/> : les charges parlent seules.
    /// </param>
    public SessionSummary Summarize(int? cpuMaxC, FrameLimit frames = FrameLimit.Unknown)
    {
        var findings = new List<string>();
        var n = _samples.Count;

        var cpuTemps = _samples.Select(s => s.CpuTemperatureC).ToList();
        var chipLimit = _samples.Select(s => s.CpuTjMaxC).FirstOrDefault(t => t is not null);
        List<bool?> cpuHot = [];
        if (ThermalRules.CpuLimit(chipLimit, cpuMaxC) is { } max)
        {
            cpuHot = cpuTemps.Select(t => t is { } v ? ThermalRules.CpuAtLimit(v, max) : (bool?)null).ToList();
            if (Share(cpuHot) is var hot and >= 10)
            {
                findings.Add(T("Le processeur a passé {0:0} % du temps à sa limite de température ({1} °C) : il a ralenti pour se protéger. Vérifiez le refroidissement (pâte thermique, ventilateurs, poussière) ; sur certains modèles récents, c'est aussi leur fonctionnement normal en pleine charge.", hot, max));
            }
        }

        var gpuSlow = _samples.Select(s => s.MainGpu() is { TemperatureC: { } t, SlowdownTemperatureC: { } limit } ? ThermalRules.GpuDanger(t, limit) : (bool?)null).ToList();
        if (Share(gpuSlow) is var slowShare and >= 10)
        {
            findings.Add(T("La carte graphique a atteint son seuil de ralentissement {0:0} % du temps : elle a baissé ses fréquences. Nettoyez-la, aérez le boîtier ou ajustez la courbe de ses ventilateurs.", slowShare));
        }

        // Quelques mesures ne valent pas pour toute la session : au-delà de 10 % du temps sans comparaison, rien n'est écarté.
        var cpuJudged = ComparedThroughout(cpuHot);
        var gpuJudged = ComparedThroughout(gpuSlow);

        // Goulot d'étranglement : un cœur saturé pendant que la carte graphique attend, ou l'inverse.
        var busy = _samples.Where(s => s.MainGpu()?.UtilizationPercent is not null && s.CorePercents.Count > 0).ToList();
        var limitSought = busy.Count >= 30;
        if (limitSought)
        {
            var cpuBound = busy.Count(s => s.CorePercents.Max() >= 95 && s.MainGpu()!.UtilizationPercent < 85) * 100.0 / busy.Count;
            var gpuBound = busy.Count(s => s.MainGpu()!.UtilizationPercent >= 95) * 100.0 / busy.Count;
            if (cpuBound >= 30 && frames is FrameLimit.Unknown or FrameLimit.NotGraphics)
            {
                findings.Add(T("Limité par le processeur {0:0} % du temps : au moins un cœur était saturé pendant que la carte graphique attendait. Baisser la résolution n'aidera pas ; les réglages qui chargent le processeur (distance d'affichage, foule, physique) si. Une mémoire plus rapide aide un peu (quelques pour cent).", cpuBound));
            }
            else if (gpuBound >= 50 && frames is FrameLimit.Unknown or FrameLimit.Graphics)
            {
                findings.Add(T("Limité par la carte graphique {0:0} % du temps : c'est le cas normal en jeu. Pour plus d'images par seconde, baissez la résolution ou les réglages graphiques, ou activez DLSS / FSR / XeSS.", gpuBound));
            }
        }

        var memory = _samples.Select(s => s.MemoryPercent).ToList();
        var memoryShare = Share(memory.Select(m => m is { } v ? v >= 90 : (bool?)null));
        if (memoryShare >= 10)
        {
            findings.Add(T("La mémoire vive était remplie à 90 % ou plus pendant {0:0} % du temps : Windows peut alors devoir utiliser le disque, ce qui provoque des saccades. Fermez les applications en arrière-plan (navigateur…) ou ajoutez de la mémoire.", memoryShare));
        }
        else if (memoryShare > 0)
        {
            findings.Add(T("La mémoire vive est montée jusqu'à {0:0} %, mais moins de 10 % du temps : cela ne suffit pas pour dire qu'elle a manqué.", memory.Max()));
        }

        if (findings.Count == 0 && n > 0)
        {
            // Sans assez de mesures où les deux charges (cœurs et carte graphique) sont lues, le goulot d'étranglement n'a pas été cherché : le dire.
            // « Aucun signe de surchauffe » vaut pour les deux : le processeur et la carte graphique doivent avoir été comparés à leur limite.
            var heatJudged = cpuJudged && gpuJudged;
            // Les images ont déjà dit ce qui limitait : ici, la chaleur et la mémoire seulement.
            findings.Add((heatJudged, limitSought) switch
            {
                (false, _) when frames != FrameLimit.Unknown => T("Aucun signe de mémoire pleine pendant cette session."),
                (true, _) when frames != FrameLimit.Unknown => T("Aucun signe de surchauffe ni de mémoire pleine pendant cette session."),
                (false, true) => T("Aucun signe de mémoire pleine ni de goulot d'étranglement marqué pendant cette session."),
                (true, true) => T("Aucun signe de surchauffe, de mémoire pleine ni de goulot d'étranglement marqué pendant cette session."),
                (false, false) => T("Aucun signe de mémoire pleine pendant cette session. La charge du processeur ou de la carte graphique n'a pas été lue assez longtemps : MAUS ne peut pas dire ce qui a limité les performances."),
                (true, false) => T("Aucun signe de surchauffe ni de mémoire pleine pendant cette session. La charge du processeur ou de la carte graphique n'a pas été lue assez longtemps : MAUS ne peut pas dire ce qui a limité les performances."),
            });
            if (cpuJudged != gpuJudged)
            {
                findings.Add(cpuJudged
                    ? T("Aucun signe de surchauffe du processeur pendant cette session.")
                    : T("Aucun signe de surchauffe de la carte graphique pendant cette session."));
            }
        }

        // Ce qui n'a pas pu être comparé à une limite se dit toujours, même quand le bilan a trouvé autre chose.
        if (n > 0 && !cpuJudged)
        {
            findings.Add(ComparedPercent(cpuHot) is { } part
                ? T("Surchauffe du processeur vérifiée sur une partie seulement de la session ({0} %) : le reste du temps, sa température n'a pas été lue.", part)
                : cpuTemps.Any(t => t is not null)
                ? T("Surchauffe du processeur non vérifiée : sa limite de température est inconnue.")
                : T("Surchauffe du processeur non vérifiée : sa température n'a pas été lue."));
        }

        if (n > 0 && !gpuJudged)
        {
            findings.Add(ComparedPercent(gpuSlow) is { } part
                ? T("Surchauffe de la carte graphique vérifiée sur une partie seulement de la session ({0} %) : le reste du temps, sa température ou sa limite n'a pas été lue.", part)
                : _samples.Any(s => s.MainGpu()?.TemperatureC is not null)
                ? T("Surchauffe de la carte graphique non vérifiée : sa limite de température est inconnue.")
                : T("Surchauffe de la carte graphique non vérifiée : sa température n'a pas été lue."));
        }

        return new SessionSummary(
            Elapsed,
            n,
            SessionStat.Of(_samples.Select(s => s.CpuPercent)),
            SessionStat.Of(_samples.Select(s => s.CpuMhz)),
            SessionStat.Of(cpuTemps),
            SessionStat.Of(_samples.Select(s => s.CpuPowerWatts)),
            SessionStat.Of(_samples.Select(s => s.MainGpu()?.UtilizationPercent)),
            SessionStat.Of(_samples.Select(s => s.MainGpu()?.TemperatureC)),
            SessionStat.Of(_samples.Select(s => (double?)s.MainGpu()?.GraphicsClockMhz)),
            SessionStat.Of(_samples.Select(s => s.MainGpu()?.PowerWatts)),
            SessionStat.Of(memory),
            findings);
    }

    /// <summary>
    /// CSV avec le séparateur de liste et la virgule décimale de <paramref name="culture"/>, prêt pour Excel ou LibreOffice.
    /// L'application passe <see cref="Localization.Texts.RegionalCulture"/> (format régional de Windows), jamais la culture de
    /// la langue de MAUS : Windows en anglais avec le format français attend « ; » et « 12,5 ». Les en-têtes sont dans la langue de MAUS.
    /// </summary>
    public string ToCsv(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var separator = Reporting.CsvText.Separator(culture);
        string F(double? value) => value?.ToString("0.#", culture) ?? string.Empty;
        var csv = new StringBuilder();
        csv.AppendLine(string.Join(separator, new[]
        {
            T("Date et heure"), T("Processeur %"), T("Cœur le plus chargé %"), T("Processeur MHz"), T("Processeur °C"), T("Processeur W"),
            T("Carte graphique %"), T("Carte graphique °C"), T("Carte graphique MHz"), T("Carte graphique W"), T("Mémoire %"),
        }.Select(Reporting.CsvText.Cell)));
        foreach (var s in _samples)
        {
            var gpu = s.MainGpu();
            csv.AppendLine(string.Join(separator,
                s.At.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                F(s.CpuPercent), F(s.CorePercents.Count > 0 ? s.CorePercents.Max() : null), F(s.CpuMhz), F(s.CpuTemperatureC), F(s.CpuPowerWatts),
                F(gpu?.UtilizationPercent), F(gpu?.TemperatureC), F(gpu?.GraphicsClockMhz), F(gpu?.PowerWatts), F(s.MemoryPercent)));
        }

        return csv.ToString();
    }

    /// <summary>
    /// La température a-t-elle été comparée à sa limite pendant 90 % du temps au moins ? Les mesures manquantes du début (<see cref="OpeningSamples"/>
    /// au plus, et jamais plus que les mesures lues) ne comptent pas.
    /// </summary>
    private static bool ComparedThroughout(List<bool?> compared)
    {
        var read = compared.Count(v => v is not null);
        var opening = Math.Min(compared.TakeWhile(v => v is null).Take(OpeningSamples).Count(), read);
        return read > 0 && read * 100 >= (compared.Count - opening) * 90;
    }

    /// <summary>Part de la session où la température a été comparée à sa limite, en pour cent entiers (1 au moins) ; <c>null</c> : jamais.</summary>
    private static int? ComparedPercent(List<bool?> compared) =>
        compared.Count(v => v is not null) is > 0 and var read ? Math.Max(1, read * 100 / compared.Count) : null;

    private static double Share(IEnumerable<bool?> values)
    {
        var known = values.OfType<bool>().ToList();
        return known.Count == 0 ? 0 : known.Count(v => v) * 100.0 / known.Count;
    }
}
