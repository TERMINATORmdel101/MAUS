using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Maus.Core.Fixes;
using Maus.Core.Localization;
using Maus.Core.Reporting;
using Maus.Core.Simple;

namespace Maus.Core.Tests.Simple;

/// <summary>
/// Le relevé d'un <see cref="PcImaginaire"/> : tout ce que MAUS en dirait, une ligne par constat, avec tous ses textes en entier, puis une
/// par correction, puis l'accueil avec les textes courts qu'il montre.
/// Les relevés attendus sont dans le dossier « Releves ». Un écart n'est pas forcément une erreur : il montre ce qu'un changement fait dire
/// à MAUS. <see cref="Command"/> les réécrit ; chaque ligne changée se relit ensuite, sinon ces essais ne protègent rien.
/// </summary>
internal static class Releve
{
    public const string Variable = "MAUS_NOTER_RELEVES";

    /// <summary>À lancer dans PowerShell, à la racine du dépôt.</summary>
    public const string Command =
        "$env:" + Variable + "='1'; dotnet test tests/Maus.Core.Tests --filter \"FullyQualifiedName~PcImaginaireTests\"; $env:" + Variable + "=$null";

    private const int ShownDifferences = 30;

    /// <summary>Le relevé d'un audit, une ligne par élément.</summary>
    public static IReadOnlyList<string> Lines(PcAudit audit)
    {
        var lines = new List<string> { "== Constats : identifiant | état | titre | constaté | attendu | conseil | explication ==" };
        lines.AddRange(audit.Results.SelectMany(r => r.Findings).Select(f => Line(
            f.Id, State(f), f.Title, "constaté : " + f.Current, "attendu : " + f.Expected, "conseil : " + f.Advice, "explication : " + f.Explanation, Extra(f))));

        // Une date écrite dans Windows l'est en temps universel : ses octets dépendent du fuseau de la machine qui lance l'essai.
        var now = Convert.ToHexString(BitConverter.GetBytes(audit.At.ToFileTime()));
        lines.Add($"== Corrections{(audit.Blocked is null ? string.Empty : $" (aucune n'est appliquée : {audit.Blocked})")} : identifiant | constat | proposée comment | titre | effet | écritures ==");
        lines.AddRange(audit.Plan.Select(c => Line(
            c.Id, "pour " + (c.FindingId ?? c.Id), Offer(c), c.Title, Labels.Of(c.Effect), string.Join(" ; ", c.Writes.Select(w => w.Key.Describe() + " = " + (w.Value is null ? "supprimée" : w.Value.Data.Replace(now, " (date de l'audit)", StringComparison.Ordinal)))))));

        var home = audit.Home;
        lines.Add("== Accueil ==");
        lines.Add("titre : " + home.Headline);
        lines.Add("rond : " + (home.HasProblem ? "rouge" : home.HasSomethingWrong ? "doré" : "vert"));
        lines.AddRange(new[] { ("à faire vous-même", home.DoItYourselfText), ("compte", home.DoItYourselfShareText), ("conformes", home.FineText), ("non lus", home.NotCheckedText) }
            .Where(t => t.Item2 is not null)
            .Select(t => $"{t.Item1} : {t.Item2}"));
        foreach (var (card, content) in new[] { ("carte Réparer", home.Repair), ("carte Optimiser", home.Optimize), ("carte À faire vous-même", home.DoItYourself) })
        {
            lines.AddRange(content.Select(l => Line(card, l.FindingId, l.Heading, l.Why)));
        }

        return [.. lines.Select(OneLine)];
    }

    public static IReadOnlyList<string> Read(string name) => File.Exists(PathOf(name)) ? File.ReadAllLines(PathOf(name)) : [];

    public static void Write(string name, IEnumerable<string> lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(name))!);
        File.WriteAllText(PathOf(name), string.Join('\n', lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    /// <summary>Faut-il réécrire les relevés attendus au lieu de les comparer ? Jamais sur GitHub : l'essai y serait toujours vert.</summary>
    /// <param name="environment">Lecture d'une variable d'environnement, injectée pour les essais.</param>
    /// <exception cref="InvalidOperationException">Réécriture demandée sur GitHub.</exception>
    public static bool Rewriting(Func<string, string?> environment)
    {
        if (string.IsNullOrEmpty(environment(Variable)))
        {
            return false;
        }

        return string.Equals(environment("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase)
            ? throw new InvalidOperationException($"{Variable} est refusée sur GitHub : les relevés attendus se réécrivent sur un PC, et chaque ligne changée se relit.")
            : true;
    }

    /// <summary>
    /// Ce qui change d'un relevé à l'autre, dans l'ordre : la ligne d'avant, puis celle d'après. Vide s'ils disent la même chose. Une ligne
    /// ajoutée ou retirée ne décale pas les suivantes.
    /// </summary>
    public static IReadOnlyList<string> Differences(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        // Plus longue suite de lignes communes : common[i, j] compte celles de before[i..] et after[j..].
        var common = new int[before.Count + 1, after.Count + 1];
        for (var i = before.Count - 1; i >= 0; i--)
        {
            for (var j = after.Count - 1; j >= 0; j--)
            {
                common[i, j] = before[i] == after[j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);
            }
        }

        var differences = new List<string>();
        var (b, a) = (0, 0);
        while (b < before.Count || a < after.Count)
        {
            if (b < before.Count && a < after.Count && before[b] == after[a])
            {
                b++;
                a++;
            }
            else if (b < before.Count && (a == after.Count || common[b + 1, a] >= common[b, a + 1]))
            {
                differences.Add("avant : " + before[b++]);
            }
            else
            {
                differences.Add("après : " + after[a++]);
            }
        }

        return differences;
    }

    /// <summary>Le message d'un essai rouge : les lignes d'avant et d'après, puis quoi faire.</summary>
    public static string Explain(string name, IReadOnlyList<string> differences) =>
        $"Ce que MAUS dit du PC inventé « {name} » a changé ({differences.Count} ligne(s)) :\n"
        + string.Join('\n', differences.Take(ShownDifferences))
        + (differences.Count > ShownDifferences ? $"\n… et {differences.Count - ShownDifferences} autre(s)." : string.Empty)
        + "\n\nSi ce changement n'est pas voulu, corriger le code. S'il l'est, réécrire les relevés (PowerShell, racine du dépôt), puis relire chaque ligne changée dans "
        + $"tests/Maus.Core.Tests/Simple/Releves :\n{Command}";

    /// <summary>Les textes que peu de constats ont, chacun avec son nom ; <c>null</c> s'il n'y en a aucun.</summary>
    private static string? Extra(Finding finding)
    {
        var texts = new[] { ("raison courte", finding.Reason), ("encadré", finding.Callout), ("note", finding.SideNote), ("à l'écran seulement", finding.ScreenOnlyNote) }
            .Where(t => t.Item2 is not null)
            .Select(t => $"{t.Item1} : {t.Item2}")
            .ToArray();
        return texts.Length == 0 ? null : Line(texts);
    }

    private static string State(Finding finding) =>
        Labels.Of(finding) + (finding.Status is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable ? $" ({Gravity(finding.Severity)})" : string.Empty) + (finding.Fixable ? ", corrigeable" : string.Empty);

    private static string Gravity(Severity severity) => severity switch
    {
        Severity.Critical => "critique",
        Severity.High => "élevé",
        Severity.Medium => "moyen",
        Severity.Low => "faible",
        _ => "information",
    };

    private static string Offer(PlannedChange change) => change.Advanced ? "avancée" : FixProfile.Recommended.Selects(change) ? "pré-cochée" : "à cocher";

    private static string Line(params string?[] parts) => string.Join(" | ", parts.OfType<string>());

    /// <summary>Retours à la ligne et espaces insécables écrits d'une seule façon : ils dépendent de la version de Windows et de .NET.</summary>
    private static string OneLine(string text) =>
        text.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", " / ", StringComparison.Ordinal).Replace('\u00A0', ' ').Replace('\u202F', ' ').TrimEnd();

    private static string PathOf(string name, [CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "Releves", name + ".txt");
}
