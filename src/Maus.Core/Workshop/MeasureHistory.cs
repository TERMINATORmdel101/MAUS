using System.Globalization;
using Maus.Core.Modules.M11Health;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>
/// Mesures déjà lues par l'audit (usure et température des disques, capacité de la batterie) ou par l'atelier (température
/// maximale), gardées pour une courbe sur plusieurs semaines (0.8.6). Une mesure d'audit par jour au plus.
/// </summary>
public static class MeasureHistory
{
    public const string Prefix = "measure:";
    public const string Wear = "wear";
    public const string Temperature = "temperature";
    public const string Health = "health";

    /// <summary>Erreurs non corrigées d'un disque : gardées par le carnet de santé, pas dans cet historique (voir <see cref="KeyLabel"/>).</summary>
    public const string Errors = "errors";

    public static bool IsMeasure(string kind) => kind.StartsWith(Prefix, StringComparison.Ordinal);

    private static string? KeyLabel(string key) => key switch
    {
        Wear => T("usure"),
        Temperature => T("température"),
        Health => T("capacité restante"),
        _ => null,
    };

    /// <summary>Entrées à ajouter pour cet audit : rien pour une mesure déjà notée le même jour.</summary>
    public static IReadOnlyList<BenchmarkEntry> FromAudit(IEnumerable<ModuleResult> results, IReadOnlyList<BenchmarkEntry> existing, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(existing);

        var entries = new List<BenchmarkEntry>();
        foreach (var finding in results.SelectMany(r => r.Findings).Where(f => f.Measures is not null))
        {
            foreach (var (key, value) in finding.Measures!)
            {
                if (KeyLabel(key) is not { } label)
                {
                    continue;
                }

                var kind = Prefix + finding.Id + ":" + key;
                var entry = new BenchmarkEntry(kind, value, true, at, T("{0} ({1})", finding.Title, label), Item: finding.MeasuredItem);
                if (!existing.Any(e => e.Kind == kind && e.At.LocalDateTime.Date == at.LocalDateTime.Date && BenchmarkHistory.IsSameItem(e, entry)))
                {
                    entries.Add(entry);
                }
            }
        }

        return entries;
    }

    /// <summary>Température la plus haute vue pendant cette ouverture de l'atelier.</summary>
    /// <param name="item">Nom de la pièce, quand le capteur le donne.</param>
    public static BenchmarkEntry Peak(string component, string label, double celsius, DateTimeOffset at, string? item = null) =>
        new(Prefix + component + ":" + Temperature, celsius, true, at, label, Item: item);

    private const string GpuPeak = Prefix + "gpu:" + Temperature;

    /// <summary>
    /// Donne sa courbe à chaque carte graphique : un PC peut en avoir plusieurs, toutes mesurées à chaque ouverture. Les températures
    /// notées avant que MAUS ne garde le nom suivent la première carte nommée. Si plusieurs l'ont été ce jour-là, rien ne dit
    /// laquelle elles concernent : elles gardent leur propre courbe, entière et sans nom.
    /// </summary>
    public static IReadOnlyList<BenchmarkEntry> PerCard(IReadOnlyList<BenchmarkEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var first = entries.Where(e => e.Kind == GpuPeak && e.Item is not null).GroupBy(e => e.At).MinBy(g => g.Key)?.ToList();
        var unnamed = first is [var only] ? only.Item : null;
        return entries.Select(e => e.Kind == GpuPeak && (e.Item ?? unnamed) is { } card ? e with { Kind = Prefix + "gpu:" + card + ":" + Temperature } : e).ToList();
    }

    /// <summary>Libellé de la courbe qui finit par cette mesure, avec le nom de la pièce s'il n'y est pas déjà.</summary>
    public static string Label(BenchmarkEntry last)
    {
        ArgumentNullException.ThrowIfNull(last);

        var label = last.Detail ?? last.Kind;
        return last.Item is { } item && !label.Contains(item, StringComparison.Ordinal) ? label + " · " + item : label;
    }

    /// <summary>
    /// Nom du disque qui porte ce lecteur (« C:\ »), pour ne pas comparer la vitesse de deux disques passés sous la même lettre ;
    /// <c>null</c> si Windows ne le dit pas.
    /// </summary>
    public static string? DiskOf(string root, ICimReader cim)
    {
        ArgumentNullException.ThrowIfNull(cim);
        if (HealthParsers.DriveLetterOf(root) is not { } letter)
        {
            return null;
        }

        try
        {
            var number = cim.Query(HardwareHealthModule.PartitionQuery, CimScopes.Storage)
                .Where(row => HealthParsers.DriveLetterOf(row["DriveLetter"]) == letter)
                .Select(row => row.GetInt64("DiskNumber"))
                .FirstOrDefault(n => n is not null)?.ToString(CultureInfo.InvariantCulture);
            var name = number is null
                ? null
                : cim.Query(HardwareHealthModule.DiskQuery, CimScopes.Storage).FirstOrDefault(row => row.GetString("DeviceId") == number)?.GetString("FriendlyName")?.Trim();
            return string.IsNullOrEmpty(name) ? null : name;
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            return null;
        }
    }

    /// <summary>Le nom lu par <see cref="DiskOf"/>, ou <c>null</c> si Windows ne l'a pas donné dans ce délai : un résultat déjà mesuré n'attend pas.</summary>
    public static async Task<string?> WithinAsync(Task<string?> name, TimeSpan limit)
    {
        ArgumentNullException.ThrowIfNull(name);
        try
        {
            return await name.WaitAsync(limit).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    public static string Unit(string kind) => kind.EndsWith(":" + Temperature, StringComparison.Ordinal) ? "°C" : "%";
}
