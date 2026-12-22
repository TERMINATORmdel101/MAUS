using Maus.Core.Modules.M02Repair;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Grandeur suivie par la fenêtre de surveillance.</summary>
public enum MonitorKind
{
    Temperature,
    Power,
    Clock,
    Load,
    Fan,
}

/// <summary>Une ligne de la fenêtre de surveillance : valeur actuelle, minimale et maximale depuis l'ouverture (ou la remise à zéro).</summary>
public sealed record MonitorRow(string Component, string Name, MonitorKind Kind, double Value, double Min, double Max)
{
    /// <summary>
    /// Clé du composant, la même d'une mesure à l'autre. <see cref="Component"/> est le nom à afficher : celui du processeur
    /// n'arrive qu'avec les mesures du pilote, quelques secondes après l'ouverture.
    /// </summary>
    public string Key { get; init; } = Component;

    /// <summary>Mesure approchée du processeur, prise sans pilote en attendant ses vrais capteurs (fréquence moyenne, zone thermique ACPI).</summary>
    public bool Approximate { get; init; }
}

/// <summary>
/// Suivi façon HWMonitor : pour chaque composant, températures, consommations, fréquences, charges et ventilateurs, avec leurs extrêmes.
/// Il ne fait que relire les échantillons de l'atelier : aucune mesure en plus.
/// </summary>
public sealed class MonitorTracker
{
    /// <summary>Clé du processeur, que son nom soit déjà lu ou non.</summary>
    private const string CpuKey = "cpu";

    private readonly Dictionary<(string Key, string Name, MonitorKind Kind), (double Min, double Max)> _extremes = [];

    /// <summary>Dernier nom du processeur donné par le pilote : gardé quand une mesure arrive sans lui.</summary>
    private string? _cpuName;

    /// <summary>Lignes de l'échantillon, extrêmes compris, dans l'ordre : processeur, cartes graphiques, mémoire, carte mère.</summary>
    public IReadOnlyList<MonitorRow> Update(SensorSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var rows = new List<MonitorRow>();
        _cpuName = snapshot.Readings.FirstOrDefault(r => r.Group == ReadingGroup.Cpu)?.Hardware ?? _cpuName;
        foreach (var (component, name, kind, value, approximate) in Extract(snapshot))
        {
            var title = component == CpuKey ? _cpuName ?? T("Processeur") : component;
            var key = (component, name, kind);
            var (min, max) = _extremes.TryGetValue(key, out var known) ? (Math.Min(known.Min, value), Math.Max(known.Max, value)) : (value, value);
            _extremes[key] = (min, max);
            rows.Add(new MonitorRow(title, name, kind, value, min, max) { Key = component, Approximate = approximate });
        }

        return rows;
    }

    /// <summary>Oublie les extrêmes (bouton « Remettre à zéro »).</summary>
    public void Reset() => _extremes.Clear();

    /// <summary>
    /// Mesures utiles d'un échantillon, par composant (<see cref="MonitorRow.Key"/>) ; les capteurs lus par le pilote remplacent les
    /// résumés sans pilote.
    /// </summary>
    private static IEnumerable<(string Key, string Name, MonitorKind Kind, double Value, bool Approximate)> Extract(SensorSnapshot snapshot)
    {
        var cpuReadings = snapshot.Readings.Where(r => r.Group == ReadingGroup.Cpu).ToList();
        if (snapshot.CpuPercent is { } load)
        {
            yield return (CpuKey, T("Charge totale"), MonitorKind.Load, load, false);
        }

        if (cpuReadings.Count == 0)
        {
            if (snapshot.CpuMhz is { } mhz)
            {
                yield return (CpuKey, T("Fréquence moyenne"), MonitorKind.Clock, mhz, true);
            }

            if (snapshot.ThermalZoneC is { } zone)
            {
                yield return (CpuKey, T("Zone thermique ACPI (approximative)"), MonitorKind.Temperature, zone, true);
            }
        }

        foreach (var reading in cpuReadings)
        {
            // « Distance to TjMax » est un écart à la limite, pas une température du processeur.
            if (Kind(reading.Kind) is { } kind && kind != MonitorKind.Load && !reading.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase))
            {
                yield return (CpuKey, reading.Name, kind, reading.Value, false);
            }
        }

        foreach (var gpu in snapshot.Gpus)
        {
            if (gpu.TemperatureC is { } temperature)
            {
                yield return (gpu.Name, T("Température"), MonitorKind.Temperature, temperature, false);
            }

            if (gpu.PowerWatts is { } watts)
            {
                yield return (gpu.Name, T("Consommation"), MonitorKind.Power, watts, false);
            }

            if (gpu.GraphicsClockMhz is { } clock)
            {
                yield return (gpu.Name, T("Fréquence graphique"), MonitorKind.Clock, clock, false);
            }

            if (gpu.UtilizationPercent is { } utilization)
            {
                yield return (gpu.Name, T("Charge"), MonitorKind.Load, utilization, false);
            }

            if (gpu.FanRpm is { } rpm)
            {
                yield return (gpu.Name, T("Ventilateur"), MonitorKind.Fan, rpm, false);
            }
        }

        var memory = T("Mémoire vive");
        if (snapshot.MemoryPercent is { } used)
        {
            yield return (memory, T("Utilisée"), MonitorKind.Load, used, false);
        }

        foreach (var reading in snapshot.Readings.Where(r => r.Group == ReadingGroup.Motherboard))
        {
            if (Kind(reading.Kind) is MonitorKind.Temperature or MonitorKind.Power or MonitorKind.Clock or MonitorKind.Fan)
            {
                yield return (reading.Hardware, reading.Name, Kind(reading.Kind)!.Value, reading.Value, false);
            }
        }
    }

    private static MonitorKind? Kind(ReadingKind kind) => kind switch
    {
        ReadingKind.Temperature => MonitorKind.Temperature,
        ReadingKind.Power => MonitorKind.Power,
        ReadingKind.Clock => MonitorKind.Clock,
        ReadingKind.Load => MonitorKind.Load,
        ReadingKind.Fan => MonitorKind.Fan,
        _ => null,
    };
}

/// <summary>Un événement relevé pendant la surveillance.</summary>
public sealed record WatchedEvent(DateTime Time, string Log, string Provider, int Id, string? Message, bool Hardware, bool PciExpress);

/// <summary>Erreurs relevées depuis l'ouverture de la fenêtre de surveillance.</summary>
/// <param name="Memory">Part de <paramref name="Hardware"/> que Windows attribue à la mémoire vive.</param>
public sealed record ErrorWatchResult(int Hardware, int PciExpress, int Windows, IReadOnlyList<WatchedEvent> Events, bool Incomplete, int Memory);

/// <summary>
/// Erreurs matérielles signalées par le processeur et le chipset (WHEA-Logger, dont les erreurs PCI Express) et erreurs de
/// Windows (journaux Système et Application, niveaux Critique et Erreur), depuis un instant donné. Lecture seule.
/// </summary>
public static class ErrorWatch
{
    public const int MaxEvents = 200;

    private static readonly int[] ErrorLevels = [1, 2];

    public static ErrorWatchResult Read(IEventLogReader logs, DateTime since)
    {
        ArgumentNullException.ThrowIfNull(logs);

        var events = new List<WatchedEvent>();
        var incomplete = false;

        try
        {
            foreach (var e in WindowsHealthModule.QueryWhea(logs, since, MaxEvents, includeMessage: true))
            {
                events.Add(new WatchedEvent(e.TimeCreated, "System", e.Provider, e.Id, e.Message, Hardware: true, IsPciExpress(e)));
            }
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException or System.Diagnostics.Eventing.Reader.EventLogException)
        {
            incomplete = true;
        }

        foreach (var log in new[] { "System", "Application" })
        {
            try
            {
                foreach (var e in logs.QueryLevels(log, ErrorLevels, since, MaxEvents, includeMessage: true))
                {
                    if (!string.Equals(e.Provider, WindowsHealthModule.WheaProvider, StringComparison.OrdinalIgnoreCase))
                    {
                        events.Add(new WatchedEvent(e.TimeCreated, log, e.Provider, e.Id, e.Message, Hardware: false, PciExpress: false));
                    }
                }
            }
            catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException or System.Diagnostics.Eventing.Reader.EventLogException)
            {
                incomplete = true;
            }
        }

        events.Sort((a, b) => b.Time.CompareTo(a.Time));
        return new ErrorWatchResult(
            events.Count(e => e.Hardware),
            events.Count(e => e.PciExpress),
            events.Count(e => !e.Hardware),
            events,
            incomplete,
            events.Count(IsMemory));
    }

    /// <summary>Erreur matérielle que Windows attribue à la mémoire vive, reconnue à son numéro.</summary>
    internal static bool IsMemory(WatchedEvent e) => e.Hardware && WindowsHealthModule.WheaMemoryIds.Contains(e.Id);

    /// <summary>Événement WHEA surveillé : erreur matérielle signalée par le processeur ou le chipset.</summary>
    internal static bool IsWhea(string provider, int id) =>
        string.Equals(provider, WindowsHealthModule.WheaProvider, StringComparison.OrdinalIgnoreCase)
        && (WindowsHealthModule.WheaFatalIds.Contains(id) || WindowsHealthModule.WheaCorrectedIds.Contains(id));

    /// <summary>Erreur de Windows surveillée : niveau critique ou erreur, hors WHEA (déjà compté comme matériel).</summary>
    internal static bool IsWindowsError(string provider, int level) =>
        ErrorLevels.Contains(level) && !string.Equals(provider, WindowsHealthModule.WheaProvider, StringComparison.OrdinalIgnoreCase);

    /// <summary>Erreur WHEA venant de la liaison PCI Express (ou PCI), reconnue à son numéro : le message n'est pas toujours lu.</summary>
    public static bool IsPciExpress(EventRecordInfo e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return IsWhea(e.Provider, e.Id) && WindowsHealthModule.WheaPciIds.Contains(e.Id);
    }
}

/// <summary>
/// Relevé continu de la fenêtre de surveillance : chaque <see cref="Poll"/> ne lit que ce que les journaux ont reçu depuis le
/// précédent, et additionne. Les compteurs n'ont donc plus de plafond ; seule la liste affichée reste bornée.
/// </summary>
public sealed class ErrorWatchTail(IEventLogReader logs, DateTime since)
{
    private readonly EventLogCursor _system = new("System", since);
    private readonly EventLogCursor _application = new("Application", since);
    private int _hardware;
    private int _pciExpress;
    private int _windows;
    private int _memory;

    /// <summary>Compteurs depuis le début du relevé et, dans <see cref="ErrorWatchResult.Events"/>, les seuls nouveaux événements, du plus récent au plus ancien.</summary>
    public ErrorWatchResult Poll()
    {
        var events = new List<WatchedEvent>();
        var incomplete = !ReadInto(events, _system, system: true);
        incomplete |= !ReadInto(events, _application, system: false);

        _hardware += events.Count(e => e.Hardware);
        _pciExpress += events.Count(e => e.PciExpress);
        _windows += events.Count(e => !e.Hardware);
        _memory += events.Count(ErrorWatch.IsMemory);
        events.Sort((a, b) => b.Time.CompareTo(a.Time));
        return new ErrorWatchResult(_hardware, _pciExpress, _windows, events, incomplete, _memory);
    }

    private bool ReadInto(List<WatchedEvent> events, EventLogCursor cursor, bool system)
    {
        try
        {
            foreach (var e in logs.ReadNew(cursor, (level, provider, id) => Select(system, level, provider, id)))
            {
                var hardware = system && ErrorWatch.IsWhea(e.Provider, e.Id);
                events.Add(new WatchedEvent(e.TimeCreated, cursor.LogName, e.Provider, e.Id, e.Message, hardware, hardware && ErrorWatch.IsPciExpress(e)));
            }

            return true;
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException or System.Diagnostics.Eventing.Reader.EventLogException)
        {
            return false;
        }
    }

    /// <summary>Une erreur WHEA corrigée est notée par Windows comme un avertissement : elle est gardée quel que soit son niveau.</summary>
    private static EventDetail Select(bool system, int level, string provider, int id) =>
        (system && ErrorWatch.IsWhea(provider, id)) || ErrorWatch.IsWindowsError(provider, level) ? EventDetail.Message : EventDetail.Skip;
}
