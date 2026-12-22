using System.Text.Json;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Un passage de test enregistré : type (« cpu-multi », « cpu-single », « ram »), score et date.</summary>
/// <param name="Duration">Durée choisie du test : un long test chauffe, son score moyen baisse. <c>null</c> : sans objet, ou noté avant que MAUS ne la garde.</param>
/// <param name="OnBattery">Test fait sur batterie ; <c>null</c> : sans objet, inconnu, ou alimentation changée pendant le test.</param>
/// <param name="Item">Pièce mesurée, telle que le matériel se nomme ; <c>null</c> : sans objet, inconnue, ou mesure notée avant que MAUS ne la garde.</param>
/// <param name="TestBytes">Taille choisie du test de vitesse du disque ; <c>null</c> : sans objet, ou noté avant que MAUS ne la garde.</param>
/// <param name="Unread">Score de santé : nombre de contrôles restés indéterminés, qui ne coûtent aucun point ; <c>null</c> : sans objet, ou noté avant que MAUS ne le garde.</param>
/// <param name="MausVersion">Score de santé : version de MAUS qui l'a noté ; <c>null</c> : sans objet, ou noté avant que MAUS ne la garde.</param>
public sealed record BenchmarkEntry(string Kind, double Score, bool Stable, DateTimeOffset At, string? Detail = null, TimeSpan? Duration = null, bool? OnBattery = null, string? Item = null, long? TestBytes = null, int? Unread = null, string? MausVersion = null);

/// <summary>
/// Historique local des tests, pour comparer un passage aux précédents sur le même PC (après un réglage, par exemple).
/// Stocké dans <c>%LOCALAPPDATA%\MAUS\benchmarks.json</c> : rien n'est envoyé (aucune télémétrie).
/// </summary>
/// <param name="wait">Attente entre deux tentatives de lecture (remplaçable pour les tests).</param>
public sealed class BenchmarkHistory(string path, Action<TimeSpan>? wait = null, int maxEntries = 200)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly JsonHistoryFile<BenchmarkEntry> _file = new(
        path,
        Options,
        maxEntries,
        e => e.At,
        error => T("L'historique des scores ({0}) est momentanément illisible : il n'est pas réécrit, pour ne rien perdre. {1}", path, error?.Message),
        wait,
        clean: Clean);

    public static BenchmarkHistory CreateDefault() =>
        new(Path.Combine(UserData.Folder, "benchmarks.json"));

    /// <summary>Historique du score de santé, à part pour ne pas évincer les tests (un audit par jour suffit à le remplir).</summary>
    public static BenchmarkHistory CreateHealth() =>
        new(Path.Combine(UserData.Folder, "health-history.json"));

    /// <summary>Mesures gardées dans le temps (disques, batterie, températures), à part : elles sont plus nombreuses.</summary>
    public static BenchmarkHistory CreateMeasures() =>
        new(Path.Combine(UserData.Folder, "measures-history.json"), maxEntries: 2000);

    /// <summary>Passages enregistrés, pour l'affichage ; vide si l'historique est absent ou illisible.</summary>
    public IReadOnlyList<BenchmarkEntry> Load() => _file.Load();

    /// <summary>
    /// Ajoute un passage. L'historique n'est réécrit qu'à partir de ce qui a vraiment été lu : un fichier momentanément
    /// illisible n'est pas touché, et un fichier abîmé est copié à côté avant d'être remplacé.
    /// </summary>
    /// <exception cref="IOException">Historique illisible (laissé intact) ou écriture impossible.</exception>
    /// <exception cref="UnauthorizedAccessException">Écriture refusée.</exception>
    public void Add(BenchmarkEntry entry) => _file.Add(entry);

    /// <summary>Fichier modifiable par un programme du même compte : une valeur impossible n'est pas lue, plutôt que montrée.</summary>
    private static BenchmarkEntry? Clean(BenchmarkEntry entry) =>
        entry.Kind is null || !StoredValues.IsPastDate(entry.At) || !ScoreTrends.IsPossible(entry.Kind, entry.Score)
            ? null
            : entry with
            {
                Kind = StoredValues.Text(entry.Kind, 500),
                Detail = entry.Detail is null ? null : StoredValues.Text(entry.Detail, 500),
                Item = entry.Item is null ? null : StoredValues.Text(entry.Item, 500),
                TestBytes = entry.TestBytes is > 0 ? entry.TestBytes : null,
            };

    /// <summary>Durée notée, mais alimentation inconnue ou changée pendant le test : ce score ne se compare à aucun autre.</summary>
    private static bool PowerUnknown(BenchmarkEntry entry) => entry is { Duration: not null, OnBattery: null };

    /// <summary>Dit pourquoi ce score n'est comparé à aucun autre.</summary>
    public static string NotComparedNote(BenchmarkEntry entry) => PowerUnknown(entry)
        ? T("Pas de comparaison : l'alimentation (secteur ou batterie) a changé pendant ce test, ou MAUS n'a pas pu la lire.")
        : entry.TestBytes is not null
        ? T("Pas de comparaison : vos tests précédents n'ont pas la même taille.")
        : T("Pas de comparaison : vos tests précédents n'ont pas la même durée ou la même alimentation (secteur ou batterie), ou MAUS ne le notait pas encore.");

    /// <summary>
    /// Même pièce. Une mesure ancienne, notée sans le nom de sa pièce, est jugée sur son libellé, qui contient celui du disque. Si le
    /// libellé ne nomme pas la pièce, ou si c'est la mesure récente qui n'a pas de nom, rien ne les sépare et la courbe continue.
    /// </summary>
    internal static bool IsSameItem(BenchmarkEntry one, BenchmarkEntry other)
    {
        if (one.Item is not null && other.Item is not null)
        {
            return one.Item == other.Item;
        }

        var (named, unnamed) = one.Item is not null ? (one, other) : (other, one);
        return named.Item is not { } item || unnamed.Detail is not { } label || unnamed.At > named.At
            || label.Contains(item, StringComparison.Ordinal)
            || named.Detail?.Contains(item, StringComparison.Ordinal) != true;
    }

    /// <summary>
    /// Même type, même pièce, même durée, même alimentation, et même taille de test si les deux la notent. Durée notée mais alimentation
    /// inconnue : rien à comparer.
    /// </summary>
    public static bool AreComparable(BenchmarkEntry one, BenchmarkEntry other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);

        return one.Kind == other.Kind && one.Duration == other.Duration && one.OnBattery == other.OnBattery
            && !PowerUnknown(one) && IsSameItem(one, other)
            && (one.TestBytes is null || other.TestBytes is null || one.TestBytes == other.TestBytes);
    }

    /// <summary>Écart en % avec la moyenne des passages précédents comparables (<see cref="AreComparable"/>) ; <c>null</c> s'il n'y en a pas.</summary>
    public static double? CompareToPrevious(IReadOnlyList<BenchmarkEntry> previous, BenchmarkEntry current)
    {
        ArgumentNullException.ThrowIfNull(current);

        var same = previous.Where(e => AreComparable(e, current) && e.At < current.At && e.Stable).Select(e => e.Score).ToList();
        return same.Count == 0 || same.Average() <= 0 ? null : Math.Round((current.Score / same.Average() - 1) * 100, 1);
    }
}
