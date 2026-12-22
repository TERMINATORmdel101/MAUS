using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Maus.Core.Platform;

namespace Maus.Core.Workshop.Benchmark;

/// <summary>
/// Code de partage d'un résultat : une ligne « MAUS-BENCH-1:… » ajoutée au texte copié, que MAUS sait relire pour
/// comparer deux machines test par test. Il ne contient que le matériel et les mesures (aucun nom d'utilisateur, aucun nom
/// de PC) ; rien ne passe par un serveur : l'utilisateur colle lui-même le texte de son ami.
/// </summary>
public static partial class BenchmarkShareCode
{
    public const string Prefix = "MAUS-BENCH-1:";

    // Au plus 64 Kio une fois décompressé : un texte collé ne peut pas faire gonfler la mémoire de MAUS.
    private const int MaxJson = 64 * 1024;
    private const int MaxText = 200;
    private const int MaxTests = 24;
    private const int MaxEdition = 1000;

    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 8,
    };

    public static string Encode(BenchmarkReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var payload = new Payload(
            report.Version,
            report.Date,
            report.Api,
            report.RenderResolution,
            report.Gpu,
            report.Cpu,
            report.Threads,
            report.GpuScore,
            report.CpuScore,
            report.OverallScore,
            report.Completed,
            [.. report.Tests.Select(t => new PayloadTest(t.Id, t.Device, t.Value, t.Score, t.Low1, t.Sensors?.MaxTemperatureC, t.Sensors?.AverageClockMhz))],
            report.RayTracingScore > 0 ? report.RayTracingScore : null,
            report.DisplayResolution.Length > 0 ? report.DisplayResolution : null,
            report.Edition > 0 ? report.Edition : null);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, Json);
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            deflate.Write(bytes);
        }

        return Prefix + Convert.ToBase64String(output.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Retrouve un code dans un texte collé (le message entier d'un ami) ; <c>null</c> s'il n'y en a pas de valable.</summary>
    public static BenchmarkReport? Decode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || CodePattern().Match(text) is not { Success: true } match)
        {
            return null;
        }

        try
        {
            var data = match.Groups[1].Value.Replace('-', '+').Replace('_', '/');
            data = data.PadRight(data.Length + ((4 - (data.Length % 4)) % 4), '=');
            using var input = new MemoryStream(Convert.FromBase64String(data));
            using var inflate = new DeflateStream(input, CompressionMode.Decompress);
            using var json = new MemoryStream();
            var buffer = new byte[4096];
            int read;
            while ((read = inflate.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (json.Length + read > MaxJson)
                {
                    return null;
                }

                json.Write(buffer, 0, read);
            }

            var payload = JsonSerializer.Deserialize<Payload>(json.ToArray(), Json);
            return payload is null ? null : ToReport(payload);
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private static BenchmarkReport? ToReport(Payload p)
    {
        if (p.Tests is null || p.Tests.Count > MaxTests || !StoredValues.IsPossibleDate(p.Date) || !Valid(p.GpuScore) || !Valid(p.CpuScore) || !Valid(p.OverallScore) || p.Threads is < 0 or > 4096
            || (p.RayTracingScore is { } rt && !Valid(rt)))
        {
            return null;
        }

        var tests = new List<BenchmarkTestResult>();
        foreach (var t in p.Tests)
        {
            if (t is null || !Valid(t.Value) || !Valid(t.Score) || (t.Low1 is { } low && !Valid(low)) || Clean(t.Id) is not { Length: > 0 } id || t.Device is not ("gpu" or "cpu" or "rt"))
            {
                return null;
            }

            tests.Add(new BenchmarkTestResult(id, t.Device, t.Value, "", t.Score, t.Low1)
            {
                Sensors = t.MaxTemperatureC is null && t.AverageClockMhz is null
                    ? null
                    : new BenchmarkSensorSummary { Samples = 1, MaxTemperatureC = Finite(t.MaxTemperatureC), AverageClockMhz = Finite(t.AverageClockMhz) },
            });
        }

        return new BenchmarkReport
        {
            Version = Clean(p.Version) ?? "",
            Edition = p.Edition is > 0 and <= MaxEdition ? p.Edition.Value : 0,
            Date = p.Date,
            Api = Clean(p.Api) ?? "",
            RenderResolution = Clean(p.RenderResolution) ?? "",
            DisplayResolution = Clean(p.DisplayResolution) ?? "",
            Gpu = Clean(p.Gpu) ?? "",
            Cpu = Clean(p.Cpu) ?? "",
            Threads = p.Threads,
            GpuScore = p.GpuScore,
            CpuScore = p.CpuScore,
            OverallScore = p.OverallScore,
            RayTracingScore = p.RayTracingScore ?? 0,
            Completed = p.Completed,
            Tests = tests,
        };
    }

    private static bool Valid(double value) => double.IsFinite(value) && value is >= 0 and < 1e7;

    private static double? Finite(double? value) => value is { } v && Valid(v) ? v : null;

    /// <summary>Texte affichable : sans caractères de contrôle, raccourci.</summary>
    private static string? Clean(string? text) => text is null ? null : StoredValues.Text(text, MaxText).Trim();

    [GeneratedRegex(@"MAUS-BENCH-1:([A-Za-z0-9_\-]{16,8000})", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    private sealed record Payload(
        string? Version,
        DateTimeOffset Date,
        string? Api,
        string? RenderResolution,
        string? Gpu,
        string? Cpu,
        int Threads,
        double GpuScore,
        double CpuScore,
        double OverallScore,
        bool Completed,
        List<PayloadTest?>? Tests,
        double? RayTracingScore = null,
        string? DisplayResolution = null,
        int? Edition = null);

    private sealed record PayloadTest(string? Id, string? Device, double Value, double Score, double? Low1, double? MaxTemperatureC, double? AverageClockMhz);
}

/// <summary>Une ligne de comparaison : points de l'utilisateur, points de l'autre résultat, écart en %.</summary>
/// <param name="Id">« overall », « gpu », « cpu », « rt » (lancer de rayons) ou l'identifiant d'un test.</param>
/// <param name="Difference">Écart de l'autre résultat par rapport au vôtre, en % (+ = plus rapide) ; <c>null</c> si l'un manque, ou entre deux éditions du benchmark (leurs points ne se comparent pas).</param>
public sealed record BenchmarkComparisonRow(string Id, double Mine, double Theirs, double? Difference);

/// <summary>Comparaison de deux passes du benchmark, test par test (même barème : 10 000 = la machine de référence).</summary>
public static class BenchmarkComparison
{
    public static IReadOnlyList<BenchmarkComparisonRow> Compare(BenchmarkReport mine, BenchmarkReport theirs)
    {
        ArgumentNullException.ThrowIfNull(mine);
        ArgumentNullException.ThrowIfNull(theirs);

        // Entre deux éditions, les points restent lisibles mais aucun écart n'est calculé : le barème n'est plus le même.
        var sameEdition = BenchmarkScoring.EditionOf(mine) == BenchmarkScoring.EditionOf(theirs);
        BenchmarkComparisonRow Row(string id, double myScore, double theirScore) =>
            new(id, myScore, theirScore, sameEdition && myScore > 0 && theirScore > 0 ? Math.Round(((theirScore / myScore) - 1) * 100, 1) : null);

        // Score combiné seulement entre passes des mêmes tests (une passe « carte graphique seule » n'a pas le même mélange).
        var rows = new List<BenchmarkComparisonRow>();
        if (SameTests(mine, theirs))
        {
            rows.Add(Row("overall", mine.OverallScore, theirs.OverallScore));
        }

        rows.Add(Row("gpu", mine.GpuScore, theirs.GpuScore));
        rows.Add(Row("cpu", mine.CpuScore, theirs.CpuScore));
        if (mine.RayTracingScore > 0 || theirs.RayTracingScore > 0)
        {
            rows.Add(Row("rt", mine.RayTracingScore, theirs.RayTracingScore));
        }

        var ids = mine.Tests.Select(t => t.Id).Concat(theirs.Tests.Select(t => t.Id)).Distinct(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            rows.Add(Row(id, mine.Tests.FirstOrDefault(t => t.Id == id)?.Score ?? 0, theirs.Tests.FirstOrDefault(t => t.Id == id)?.Score ?? 0));
        }

        return rows;
    }

    /// <summary>
    /// Classement personnel : les passes complètes qui se comparent à la dernière (même édition, même résolution), de la
    /// meilleure à la moins bonne.
    /// </summary>
    public static IReadOnlyList<BenchmarkReport> Ranking(IReadOnlyList<BenchmarkReport> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);

        if (runs.LastOrDefault(r => r.Completed && r.OverallScore > 0) is not { } latest)
        {
            return [];
        }

        return [.. runs.Where(r => r.Completed && r.OverallScore > 0 && Comparable(latest, r)).OrderByDescending(r => r.OverallScore).ThenByDescending(r => r.Date)];
    }

    /// <summary>
    /// Les points ne se comparent qu'entre passes de la même édition du benchmark (mêmes scènes, même étalonnage) et à
    /// résolution de calcul égale ; le reste (interface, passe interrompue, tests différents) appelle une précaution.
    /// </summary>
    public static bool Comparable(BenchmarkReport a, BenchmarkReport b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return BenchmarkScoring.EditionOf(a) == BenchmarkScoring.EditionOf(b)
            && string.Equals(a.RenderResolution, b.RenderResolution, StringComparison.Ordinal);
    }

    /// <summary>Ce qui empêche ou limite la comparaison, en phrases à afficher ; vide si les deux passes se comparent.</summary>
    public static IReadOnlyList<string> Differences(BenchmarkReport mine, BenchmarkReport theirs)
    {
        ArgumentNullException.ThrowIfNull(mine);
        ArgumentNullException.ThrowIfNull(theirs);
        var notes = new List<string>();
        if (BenchmarkScoring.EditionOf(mine) != BenchmarkScoring.EditionOf(theirs))
        {
            notes.Add(string.Equals(mine.Version, theirs.Version, StringComparison.Ordinal)
                ? Localization.Texts.T("Versions du benchmark différentes ({0} contre {1}) : la mesure a changé entre-temps, les points ne se comparent pas.", BenchmarkScoring.EditionOf(mine), BenchmarkScoring.EditionOf(theirs))
                : Localization.Texts.T("Versions du benchmark différentes (MAUS {0} contre {1}) : les scènes ou l'étalonnage ont changé entre-temps, les points ne se comparent pas.", mine.Version, theirs.Version));
        }

        if (!string.Equals(mine.RenderResolution, theirs.RenderResolution, StringComparison.Ordinal))
        {
            notes.Add(Localization.Texts.T("Résolutions différentes ({0} contre {1}) : les points ne se comparent pas vraiment.", mine.RenderResolution, theirs.RenderResolution));
        }

        // Seulement entre passes d'avant l'édition 4 : depuis, l'image finale ne dépend plus de l'écran.
        if (BenchmarkScoring.EditionOf(mine) < BenchmarkScoring.ScreenIndependentEdition && BenchmarkScoring.EditionOf(theirs) < BenchmarkScoring.ScreenIndependentEdition
            && mine.DisplayResolution.Length > 0 && theirs.DisplayResolution.Length > 0 && !string.Equals(mine.DisplayResolution, theirs.DisplayResolution, StringComparison.Ordinal))
        {
            notes.Add(Localization.Texts.T("Écrans de définitions différentes ({0} contre {1}) : l'image finale est dessinée à la définition de l'écran, ce qui peut changer un peu les points.", mine.DisplayResolution, theirs.DisplayResolution));
        }

        if (!mine.Completed || !theirs.Completed)
        {
            notes.Add(Localization.Texts.T("Une des mesures est incomplète : ses scores sont partiels."));
        }

        // Seule la batterie est notée : rien ne dit que l'autre passe était sur secteur, et le code de partage ne le transporte pas.
        if ((mine.OnBattery == true) != (theirs.OnBattery == true))
        {
            notes.Add(Localization.Texts.T("Une des passes a été faite, au début ou à la fin, sur batterie : le PC peut y être bridé."));
        }

        if (!string.Equals(mine.Api, theirs.Api, StringComparison.Ordinal))
        {
            notes.Add(Localization.Texts.T("Interfaces différentes ({0} contre {1}) : la même carte peut aller plus ou moins vite selon l'interface.", BenchmarkTexts.Api(mine.Api), BenchmarkTexts.Api(theirs.Api)));
        }

        if (!SameTests(mine, theirs))
        {
            notes.Add(Localization.Texts.T("Les deux mesures n'ont pas fait les mêmes tests : le score combiné n'est pas comparé, seulement les tests communs."));
        }

        return notes;
    }

    private static bool SameTests(BenchmarkReport a, BenchmarkReport b) =>
        a.Tests.Select(t => t.Id).Order(StringComparer.Ordinal).SequenceEqual(b.Tests.Select(t => t.Id).Order(StringComparer.Ordinal), StringComparer.Ordinal);
}
