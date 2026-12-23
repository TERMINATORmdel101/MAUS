using System.Globalization;
using Maus.Core.Modules.M11Health;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>
/// Mesures déjà lues par l'audit (usure et température des disques, capacité de la batterie), gardées pour une courbe sur
/// plusieurs semaines (0.8.6). Une mesure par jour au plus.
/// </summary>
public static class MeasureHistory
{
    public const string Prefix = "measure:";
    public const string Wear = "wear";
    public const string Temperature = "temperature";
    public const string Health = "health";

    /// <summary>Erreurs non corrigées d'un disque : gardées par le carnet de santé, pas dans cet historique (voir <see cref="KeyLabel"/>).</summary>
    public const string Errors = "errors";

    /// <summary>Fin du type d'une usure donnée par les compteurs de fiabilité de Windows (constat « M11.disk-…-reliability »).</summary>
    private const string WindowsWear = "-reliability:" + Wear;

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

    /// <summary>
    /// Faux pour les températures les plus hautes du processeur et de la carte graphique, notées à la fermeture de l'atelier par des
    /// versions précédentes : un PC au repos et un PC en jeu ne se comparent pas. Elles restent dans le fichier, sans courbe.
    /// </summary>
    public static bool HasCurve(string kind) => kind is not (Prefix + "cpu:" + Temperature or Prefix + "gpu:" + Temperature);

    /// <summary>
    /// Libellé de la courbe qui finit par cette mesure, avec le nom de la pièce s'il n'y est pas déjà. L'usure lue dans les compteurs de
    /// Windows garde la réserve écrite partout ailleurs, aussi pour une mesure déjà gardée ; celle du journal NVMe n'en a pas besoin.
    /// </summary>
    public static string Label(BenchmarkEntry last)
    {
        ArgumentNullException.ThrowIfNull(last);

        var label = last.Detail ?? last.Kind;
        var named = last.Item is { } item && !label.Contains(item, StringComparison.Ordinal) ? label + " · " + item : label;
        return last.Kind.EndsWith(WindowsWear, StringComparison.Ordinal) ? T("{0}, selon Windows (certains SSD comptent à l'envers)", named) : named;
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
