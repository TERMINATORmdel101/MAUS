using System.Globalization;
using Maus.Core.Localization;
using Maus.Core.Preferences;
using Maus.Core.Tests.Localization;
using Maus.Core.Tests.Simple;

namespace Maus.Core.Tests.Published;

/// <summary>
/// Une marque « voulu » tient au texte « Constaté » lu par la personne, dans sa langue : retoucher un mot, une ponctuation ou une
/// traduction ne doit pas la faire sauter. Ces essais relisent les PC simulés de <see cref="FixableScenarios"/> dans les cinq langues et
/// les comparent à <c>constates-publies.tsv</c>. Limite : un texte qu'aucun de ces PC n'affiche n'est pas surveillé (modules sans
/// correction, valeurs rares) ; CLAUDE.md donne la règle à suivre pour lui aussi. Seuls les constats orange, rouges ou « à améliorer »
/// comptent : les verts et les informations ne se marquent pas.
/// </summary>
[Collection(nameof(LanguageSwitch))]
public sealed class PublishedCurrentTextsTests
{
    private const string FileName = "constates-publies.tsv";

    private sealed record Line(string Id, string Language, string Text);

    /// <summary>Le fichier : pour chaque texte, les PC simulés où il a été lu.</summary>
    private static Dictionary<Line, SortedSet<string>> Published()
    {
        var lines = new Dictionary<Line, SortedSet<string>>();
        foreach (var columns in PublishedList.Read(FileName).Select(line => line.Split('\t')))
        {
            Assert.True(columns.Length == 4, $"{FileName} : ligne illisible (quatre colonnes séparées par des tabulations attendues) : {string.Join(" | ", columns)}");
            lines.Add(new Line(columns[0], columns[1], columns[2].Replace("\\n", "\n", StringComparison.Ordinal)), new SortedSet<string>(columns[3].Split(','), StringComparer.Ordinal));
        }

        return lines;
    }

    /// <summary>Les constats marquables de chaque PC simulé, dans la langue active.</summary>
    private static async Task<List<(string Scenario, Finding Finding)>> ReadAsync()
    {
        var read = new List<(string, Finding)>();
        foreach (var (scenario, create) in FixableScenarios.All)
        {
            var (module, context) = create();
            var findings = await module.DetectAsync(context, CancellationToken.None);
            read.AddRange(findings.Where(f => f.Current is not null && f.Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem).Select(f => (scenario, f)));
        }

        return read;
    }

    private static async Task InEachLanguageAsync(Func<string, Task> check)
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            foreach (var (language, _) in Texts.Languages)
            {
                Texts.Use(language);
                CultureInfo.CurrentCulture = Texts.Culture;
                await check(language);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            Texts.Use("fr");
        }
    }

    /// <summary>La marque posée sur chaque texte publié, comme l'écrit une version qui ne notait pas encore la situation, vaut toujours pour le même PC.</summary>
    [Fact]
    public async Task A_mark_on_every_published_text_is_still_recognised()
    {
        var published = Published();
        Assert.NotEmpty(published);

        var renamed = published.Values.SelectMany(scenarios => scenarios).Distinct().Where(name => !FixableScenarios.All.ContainsKey(name)).ToList();
        Assert.True(renamed.Count == 0, $"PC simulés de {FileName} absents de FixableScenarios.All : {string.Join(", ", renamed)}. Un scénario ne se renomme pas et ne se retire pas : le remettre.");

        var lost = new List<string>();
        await InEachLanguageAsync(async language =>
        {
            var now = (await ReadAsync()).ToLookup(read => (read.Scenario, read.Finding.Id), read => read.Finding);
            foreach (var (line, scenarios) in published.Where(p => p.Key.Language == language))
            {
                var marked = UserPreferences.Default with { Acknowledged = [new Acknowledgement(line.Id, line.Text, DateTimeOffset.UnixEpoch, language)] };
                var changed = scenarios.SelectMany(scenario => now[(scenario, line.Id)].Select(finding => (Scenario: scenario, Finding: finding)))
                    .FirstOrDefault(read => marked.AcknowledgementFor(read.Finding) is null);
                if (changed.Finding is { } finding)
                {
                    lost.Add($"{line.Id}, {language}, PC simulé {changed.Scenario} : « {line.Text} » est devenu « {finding.Current} »");
                }
            }
        });

        Assert.True(
            lost.Count == 0,
            "Texte « Constaté » déjà publié, changé sans que l'ancien soit reconnu : les marques « voulu » des utilisateurs sauteraient. Au choix : remettre l'ancien texte ; donner l'ancien "
            + "texte au constat par Finding.FormerCurrent (texte refait) ; ajouter l'ancien et le nouveau à src/Maus.Core/Preferences/FormerCurrentTexts.cs (traduction retouchée). Un Finding.State "
            + "protège en plus les marques posées par les versions qui le notent ; l'ancien texte doit quand même rester reconnu par FormerCurrent ou FormerCurrentTexts. "
            + $"Garder l'ancienne ligne dans {FileName}. Si la situation du PC a vraiment changé de sens, demander à l'auteur. "
            + $"{lost.Count} texte(s) :\n" + string.Join("\n", lost.Take(40)));
    }

    /// <summary>Chaque texte lu aujourd'hui, et l'ancien que le constat déclare, est dans la liste : il sera surveillé dès la version suivante.</summary>
    [Fact]
    public async Task Every_text_read_today_is_in_the_published_list()
    {
        var published = Published();
        var added = new List<string>();
        await InEachLanguageAsync(async language =>
        {
            foreach (var (scenario, finding) in await ReadAsync())
            {
                foreach (var text in new[] { finding.Current, finding.FormerCurrent }.OfType<string>().Distinct(StringComparer.Ordinal))
                {
                    var line = new Line(finding.Id, language, text);
                    if (!published.TryGetValue(line, out var scenarios))
                    {
                        published[line] = scenarios = new SortedSet<string>(StringComparer.Ordinal);
                    }

                    if (scenarios.Add(scenario))
                    {
                        added.Add($"{finding.Id}, {language}, {scenario} : {text}");
                    }
                }
            }
        });

        if (PublishedList.Noting)
        {
            PublishedList.Write(FileName, published.Select(p => $"{p.Key.Id}\t{p.Key.Language}\t{p.Key.Text.Replace("\n", "\\n", StringComparison.Ordinal)}\t{string.Join(',', p.Value)}"));
            return;
        }

        Assert.True(
            added.Count == 0,
            $"Textes « Constaté » absents de tests/Maus.Core.Tests/Published/{FileName}. L'essai A_mark_on_every_published_text_is_still_recognised doit d'abord passer ; puis lancer, à la racine "
            + $"du dépôt, {PublishedList.Command} et relire les lignes ajoutées (git diff). {added.Count} texte(s) :\n" + string.Join("\n", added.Take(40)));
    }
}
