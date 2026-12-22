using System.Globalization;
using System.Text.Json;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop.Memory;

/// <summary>
/// Une valeur d'une fiche mémoire enregistrée : clé et valeur neutres (« tCL », « slot.speed:DIMM 1 », « on »), traduites
/// seulement à l'affichage. Une comparaison ne dépend donc jamais de la langue de MAUS.
/// </summary>
public sealed record MemoryValue(string Key, string Value);

/// <summary>Écart entre deux fiches : valeur avant, valeur après (<c>null</c> si absente d'un côté).</summary>
public sealed record MemoryDifference(string Key, string? Before, string? After);

/// <summary>
/// Fiche mémoire enregistrée après chaque lecture, pour comparer avant / après un réglage dans le BIOS. Elle ne garde que
/// des valeurs techniques (horloges, réglages, timings, références des barrettes, tensions), rien de personnel.
/// </summary>
public sealed record MemorySnapshot
{
    private const string CommandRateKey = "CommandRate";
    private const string VoltageKey = "voltage";
    private const string SlotSpeedKey = "slot.speed:";
    private const string SlotPartKey = "slot.part:";
    private const string On = "on";
    private const string Off = "off";

    /// <summary>Horloge mémoire des Ryzen : sa présence dit que la fiche vient de <see cref="ZenMemoryController"/>.</summary>
    private const string ZenClockKey = "MCLK";

    /// <summary>
    /// À augmenter quand la lecture d'une valeur change. 1 : décembre 2026, sur les Ryzen (<see cref="ZenMemoryController"/>) :
    /// registres propres à la DDR5, tRFC et tRFCsb du premier rang utilisé en DDR5, canaux reconnus par tous leurs rangs, largeurs de sept
    /// délais en DDR4, positions de huit tables d'horloges. 2 : décembre 2026, sur les Ryzen en DDR5, réglages du palier de vitesse en cours.
    /// </summary>
    private const int CurrentReadingRules = 2;

    public required DateTimeOffset At { get; init; }

    /// <summary>Règles de lecture de cette fiche ; 0 pour les fiches enregistrées avant que MAUS ne les note.</summary>
    public int ReadingRules { get; init; }

    /// <summary>Palier de vitesse lu (voir <see cref="LiveMemoryTimings"/>) ; 0 pour les fiches enregistrées avant que MAUS ne le note.</summary>
    public int SpeedLevel { get; init; }

    /// <summary>Le palier a changé pendant la lecture, ou n'était pas le même sur tous les canaux.</summary>
    public bool SpeedLevelMixed { get; init; }

    /// <summary>Résumé sur une ligne (« DDR4-3467 · 16-19-19-39 · 2N »).</summary>
    public string Summary { get; init; } = string.Empty;

    public IReadOnlyList<MemoryValue> Values { get; init; } = [];

    /// <summary>Fiche tirée d'une lecture : contrôleur (Intel ou AMD), barrettes, vitesse vue par Windows, tension mesurée.</summary>
    public static MemorySnapshot From(MemoryDetailReport report, IReadOnlyList<MemorySlotConfiguration> slots, string? measuredVoltage, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(slots);

        var values = new List<MemoryValue>();
        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value) && values.All(v => v.Key != key))
            {
                values.Add(new MemoryValue(key, value));
            }
        }

        static string Mhz(double mhz) => mhz.ToString("0", CultureInfo.InvariantCulture) + " MHz";

        IReadOnlyList<MemoryTiming> timings = [];
        string? type = null;
        double? dclk = null;
        string? commandRate = null;
        if (report.Intel is { } intel)
        {
            type = intel.MemoryType;
            dclk = intel.DclkMhz;
            foreach (var clock in intel.Clocks)
            {
                // L'horloge mémoire est notée en débit (MT/s), l'unité du BIOS et de l'étiquette des barrettes.
                Add(clock.Key, clock.Key == "DCLK" ? string.Create(CultureInfo.InvariantCulture, $"{clock.Mhz * 2:0} MT/s") : Mhz(clock.Mhz));
            }

            foreach (var setting in intel.Settings)
            {
                Add(setting.Key, setting.Value);
            }

            commandRate = intel.Settings.FirstOrDefault(s => s.Key == "CommandRate")?.Value;
            timings = intel.Timings;
        }
        else if (report.Live is { } live)
        {
            type = live.TypeName;
            dclk = live.MclkMhz;
            Add(ZenClockKey, Mhz(live.MclkMhz));
            if (report.Clocks is { } clocks)
            {
                Add("FCLK", clocks.FclkMhz is { } f ? Mhz(f) : null);
                Add("UCLK", clocks.UclkMhz is { } u ? Mhz(u) : null);
            }

            commandRate = live.Settings.Command2T ? "2T" : "1T";
            Add(CommandRateKey, commandRate);
            Add("Gear Down", live.Settings.GearDownMode ? On : Off);
            Add("Power Down", live.Settings.PowerDown ? On : Off);
            timings = live.Timings;
        }

        foreach (var timing in timings)
        {
            Add(timing.Key, timing.Clocks?.ToString(CultureInfo.InvariantCulture));
        }

        foreach (var slot in slots)
        {
            Add(SlotSpeedKey + slot.Slot, slot.ConfiguredMts is { } mts ? string.Create(CultureInfo.InvariantCulture, $"{mts} MT/s") : null);
            Add(SlotPartKey + slot.Slot, string.Join(" ", new[] { slot.Manufacturer, slot.PartNumber }.Where(p => !string.IsNullOrWhiteSpace(p))));
        }

        Add(VoltageKey, measuredVoltage);

        string? Timing(string key) => timings.FirstOrDefault(t => t.Key == key)?.Clocks?.ToString(CultureInfo.InvariantCulture);
        var primaries = new[] { Timing("tCL"), Timing("tRCD") ?? Timing("tRCDRD"), Timing("tRP"), Timing("tRAS") };
        var summary = new List<string>();
        if (type is not null)
        {
            summary.Add(dclk is { } d ? string.Create(CultureInfo.InvariantCulture, $"{type}-{d * 2:0}") : type);
        }
        else if (slots.Count > 0 && slots[0].ConfiguredMts is { } applied)
        {
            summary.Add(string.Create(CultureInfo.InvariantCulture, $"{applied} MT/s"));
        }

        if (primaries.All(p => p is not null))
        {
            summary.Add(string.Join("-", primaries));
        }

        if (commandRate is not null)
        {
            summary.Add(commandRate);
        }

        return new MemorySnapshot
        {
            At = at,
            ReadingRules = CurrentReadingRules,
            SpeedLevel = report.Live?.SpeedLevel ?? 0,
            SpeedLevelMixed = report.Live?.SpeedLevelMixed ?? false,
            Summary = string.Join(" · ", summary),
            Values = values,
        };
    }

    /// <summary>Valeurs qui diffèrent entre <paramref name="before"/> et <paramref name="after"/>, dans l'ordre de la fiche la plus récente.</summary>
    public static IReadOnlyList<MemoryDifference> Compare(MemorySnapshot before, MemorySnapshot after)
    {
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(before);

        var previous = before.Values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
        var differences = new List<MemoryDifference>();
        foreach (var value in after.Values)
        {
            previous.TryGetValue(value.Key, out var old);
            if (!string.Equals(old, value.Value, StringComparison.Ordinal))
            {
                differences.Add(new MemoryDifference(value.Key, old, value.Value));
            }

            previous.Remove(value.Key);
        }

        // tTRCPAGE n'existe pas en DDR5, mais les fiches d'avant les règles 1 en gardent une valeur : son absence n'est pas un écart.
        if (before.ReadingRules < 1 && after.Values.Any(v => v.Key == ZenMemoryController.Ddr5OnlyKey))
        {
            previous.Remove("tTRCPAGE");
        }

        differences.AddRange(before.Values.Where(v => previous.ContainsKey(v.Key)).Select(v => new MemoryDifference(v.Key, v.Value, null)));
        return differences;
    }

    /// <summary>
    /// Écarts entre deux fiches. Une phrase s'ajoute quand un écart peut exister sans réglage modifié : fiche d'un Ryzen lue avec d'autres
    /// règles, ou fiches qui ne montrent pas forcément le même palier de vitesse.
    /// </summary>
    public static string Describe(MemorySnapshot before, MemorySnapshot after)
    {
        var differences = Compare(before, after);
        var text = Describe(differences);
        if (differences.Count == 0)
        {
            return text;
        }

        if (before.ReadingRules != after.ReadingRules && before.Values.Any(v => v.Key == ZenClockKey))
        {
            text += Environment.NewLine + T("L'ancienne fiche vient d'une version précédente de MAUS, qui ne lisait pas toutes ces valeurs de la même façon : un écart peut venir de là, sans changement sur le PC.");
        }

        if (before.SpeedLevel != after.SpeedLevel || before.SpeedLevelMixed || after.SpeedLevelMixed)
        {
            text += Environment.NewLine + T("La mémoire de ce processeur change de vitesse selon la charge, et ces deux fiches ne montrent pas forcément le même palier : un écart peut venir de là, sans aucun réglage modifié.");
        }

        return text;
    }

    /// <summary>Texte des écarts, une ligne par valeur : « tCL : 16 → 15 ».</summary>
    public static string Describe(IReadOnlyList<MemoryDifference> differences)
    {
        ArgumentNullException.ThrowIfNull(differences);
        return differences.Count == 0
        ? T("Aucune différence : même vitesse, mêmes réglages et mêmes timings.")
        : string.Join(Environment.NewLine, differences.Select(d => T("{0} : {1}", KeyText(d.Key), $"{ValueText(d.Before)} → {ValueText(d.After)}")));
    }

    /// <summary>Libellé affiché d'une clé. Une fiche d'une version précédente a des clés déjà traduites : elles restent telles quelles.</summary>
    private static string KeyText(string key) => key switch
    {
        "DCLK" => T("Débit mémoire"),
        "RING" => "Ring",
        "SA" => T("Agent système"),
        CommandRateKey => T("Command rate"),
        VoltageKey => T("Tension mesurée"),
        _ when key.StartsWith(SlotSpeedKey, StringComparison.Ordinal) => T("Vitesse appliquée ({0})", key[SlotSpeedKey.Length..]),
        _ when key.StartsWith(SlotPartKey, StringComparison.Ordinal) => T("Barrette {0}", key[SlotPartKey.Length..]),
        _ => key,
    };

    private static string ValueText(string? value) => value switch
    {
        null => "—",
        On => T("activé"),
        Off => T("désactivé"),
        _ => value,
    };
}

/// <summary>Fiches mémoire enregistrées dans <c>%LOCALAPPDATA%\MAUS\memoire</c> (les 30 dernières).</summary>
public sealed class MemorySnapshotStore(string directory)
{
    public const int Keep = 30;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static MemorySnapshotStore CreateDefault() =>
        new(Path.Combine(Platform.UserData.Folder, "memoire"));

    public void Save(MemorySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        Directory.CreateDirectory(directory);
        var name = "fiche-" + snapshot.At.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json";
        // « Tout ou rien » : un plantage pendant l'écriture ne laisse pas une fiche à moitié écrite.
        Platform.AtomicFile.WriteAllText(Path.Combine(directory, name), JsonSerializer.Serialize(snapshot, Json));
        foreach (var old in Files().Skip(Keep))
        {
            File.Delete(old);
        }
    }

    /// <summary>Fiches enregistrées, de la plus récente à la plus ancienne ; un fichier illisible est ignoré.</summary>
    public IReadOnlyList<MemorySnapshot> List()
    {
        var snapshots = new List<MemorySnapshot>();
        foreach (var file in Files())
        {
            try
            {
                if (JsonSerializer.Deserialize<MemorySnapshot>(File.ReadAllText(file), Json) is { } snapshot)
                {
                    snapshots.Add(snapshot);
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // Fiche abîmée : elle est simplement ignorée.
            }
        }

        return snapshots;
    }

    private IEnumerable<string> Files() => Directory.Exists(directory)
        ? Directory.GetFiles(directory, "fiche-*.json").OrderByDescending(f => f, StringComparer.Ordinal)
        : [];
}
