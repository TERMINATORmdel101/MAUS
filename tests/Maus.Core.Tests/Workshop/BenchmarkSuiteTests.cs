using System.Runtime.CompilerServices;
using Maus.Bench;
using Maus.Bench.Render;
using Maus.Bench.Scenes;
using Maus.Core.Workshop.Benchmark;

namespace Maus.Core.Tests.Workshop;

/// <summary>Les deux suites du benchmark, essayées l'une et l'autre quelle que soit celle qui est livrée : chacune complète, jamais mélangée.</summary>
public sealed class BenchmarkSuiteTests
{
    private static readonly BenchmarkSuite[] Suites = [BenchmarkSuite.Former, BenchmarkSuite.New];

    public static TheoryData<int> Editions() => [.. Suites.Select(s => s.Edition)];

    private static BenchmarkSuite SuiteOf(int edition) => Suites.Single(s => s.Edition == edition);

    private static BenchOptions Options(params string[] args)
    {
        Assert.True(BenchOptions.TryParse(["--benchmark", .. args], elevated: false, out var options, out var error), error);
        return options;
    }

    /// <summary>Les scènes, construites sans carte graphique, puis rendues.</summary>
    private static T With<T>(Func<IReadOnlyList<BenchScene>> create, Func<IReadOnlyList<BenchScene>, T> read)
    {
        var scenes = create();
        try
        {
            return read(scenes);
        }
        finally
        {
            foreach (var scene in scenes)
            {
                scene.Dispose();
            }
        }
    }

    /// <summary>
    /// Chaque test noté a un nom, un nom court, une capacité, et une référence dans les quatre tables ; une scène neuve peut encore
    /// attendre la sienne, à condition d'être marquée provisoire.
    /// </summary>
    [Theory]
    [MemberData(nameof(Editions))]
    public void Every_scored_test_has_its_texts_and_its_four_references(int edition)
    {
        var suite = SuiteOf(edition);
        using var tried = BenchmarkSuite.Try(suite);
        foreach (var item in suite.Scored)
        {
            Assert.NotEqual(item.Id, BenchmarkTexts.Name(item.Id));
            Assert.NotEqual(item.Id, ShareCard.ShortName(item.Id));
            Assert.Equal(item.Device == "cpu", ShareCard.Capability(item.Id) == "Processeur");
            Assert.NotEqual("Carte graphique", ShareCard.Capability(item.Id));
            foreach (var resolution in new[] { "720p", "1080p", "1440p", "4k" })
            {
                var reference = BenchReference.For(item.Id, Options("--resolution", resolution));
                Assert.True(reference > 0 || BenchReference.Provisional.Contains(item.Id), $"{item.Id} n'a pas de référence en {resolution}");
            }
        }

        Assert.Equal(suite.Scored.Count(i => i.Device != "cpu"), suite.Scored.Where(i => i.Device != "cpu").Select(i => ShareCard.Capability(i.Id)).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void Each_suite_scores_six_scenes_and_three_processor_tests_once(int edition)
    {
        var suite = SuiteOf(edition);
        Assert.Equal(5, suite.Scored.Count(i => i.Device == "gpu"));
        Assert.Equal(1, suite.Scored.Count(i => i.Device == "rt"));
        Assert.Equal(["cpu-render", "cpu-single", "cpu-vector"], suite.Scored.Where(i => i.Device == "cpu").Select(i => i.Id));
        Assert.Distinct(suite.Items.Select(i => i.Id));
    }

    [Fact]
    public void The_two_suites_contain_what_was_decided()
    {
        Assert.Equal(["ring", "battle", "galaxy", "materials", "fractal", "raytracing"], BenchmarkSuite.Former.Scored.Where(i => i.Device != "cpu").Select(i => i.Id));
        Assert.Equal(["terre", "montagne", "ville"], BenchmarkSuite.Former.Demonstrations.Select(i => i.Id));
        Assert.Equal(["ring", "battle", "ville", "terre", "montagne", "raytracing"], BenchmarkSuite.New.Scored.Where(i => i.Device != "cpu").Select(i => i.Id));
        Assert.Empty(BenchmarkSuite.New.Demonstrations);
        Assert.Equal([4, 5], Suites.Select(s => s.Edition));
    }

    /// <summary>La passe joue exactement les tests notés de sa suite, avec les durées et l'appareil de leurs fiches.</summary>
    [Theory]
    [MemberData(nameof(Editions))]
    public void The_pass_plays_the_scored_tests_of_its_suite(int edition)
    {
        var suite = SuiteOf(edition);
        using var tried = BenchmarkSuite.Try(suite);
        var played = With(() => BenchmarkProgram.CreateScenes([]), scenes => scenes.Select(s => (s.Id, s.Device, s.Duration)).ToList());
        played.AddRange(BenchmarkProgram.CreateCpuTests([]).Select(t => (t.Id, "cpu", t.Duration)));
        Assert.Equal(suite.Scored.Select(i => (i.Id, i.Device, i.MeasuredSeconds)), played);
        Assert.Equal(edition, BenchmarkScoring.CurrentEdition);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void The_demonstration_plays_the_other_scenes_of_the_suite(int edition)
    {
        var suite = SuiteOf(edition);
        var played = With(() => BenchmarkProgram.ScenesOf(suite.Demonstrations), scenes => scenes.Select(s => (s.Id, s.Device, s.Duration)).ToList());
        Assert.Equal(suite.Demonstrations.Select(i => (i.Id, i.Device, i.MeasuredSeconds)), played);
    }

    /// <summary>Les titres des écrans et les noms de l'image sont les mêmes textes, donc les mêmes traductions.</summary>
    [Fact]
    public void Scene_titles_are_the_short_names_of_the_picture()
    {
        foreach (var item in Suites.SelectMany(s => s.Items).Where(i => i.Device != "cpu").DistinctBy(i => i.Id))
        {
            var title = With(() => BenchmarkProgram.CreateScenes([item.Id]), scenes => Assert.Single(scenes).Title);
            Assert.Equal(title, ShareCard.ShortName(item.Id));
        }
    }

    /// <summary>Une scène sortie d'une suite, ou d'aucune, se lance toujours par son nom ; elle n'entre dans aucune passe.</summary>
    [Fact]
    public void Scenes_outside_the_suites_come_only_by_name()
    {
        foreach (var id in new[] { "galaxy", "materials", "fractal", "desert", "trounoir", "gouttes" })
        {
            Assert.Equal(id, With(() => BenchmarkProgram.CreateScenes([id]), scenes => Assert.Single(scenes).Id));
            Assert.DoesNotContain(BenchmarkSuite.New.Items, i => i.Id == id);
        }

        Assert.All(Suites, s => Assert.DoesNotContain(s.Items, i => i.Id is "desert" or "trounoir" or "gouttes"));
    }

    /// <summary>
    /// La garde de publication : la suite livrée n'a ni référence provisoire ni référence absente. Un échec ici arrête la fabrication
    /// de l'installateur (build-installer.ps1) et du paquet du Store ; retirer une valeur d'une des quatre tables le fait échouer.
    /// </summary>
    [Fact]
    public void The_shipped_suite_has_every_reference()
    {
        Assert.Contains(BenchmarkSuite.Chosen, Suites);
        Assert.Empty(BenchReference.Missing(BenchmarkSuite.Chosen));
    }

    /// <summary>L'installateur fabriqué sur un PC, sans les autres essais, passe aussi par la garde avant de publier quoi que ce soit.</summary>
    [Fact]
    public void The_installer_script_runs_the_guard_first()
    {
        var script = InstallerScript();
        var guard = script.IndexOf("--filter 'FullyQualifiedName~" + nameof(BenchmarkSuiteTests) + "." + nameof(The_shipped_suite_has_every_reference) + "'", StringComparison.Ordinal);
        Assert.InRange(guard, 0, script.IndexOf("dotnet publish (", StringComparison.Ordinal));
        Assert.Contains("TreatNoTestsAsError=true", script, StringComparison.Ordinal);
    }

    private static string InstallerScript([CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "installer", "build-installer.ps1"));

    /// <summary>La garde refuse une scène provisoire, à chaque résolution, même si une valeur est déjà écrite.</summary>
    [Fact]
    public void A_suite_with_provisional_references_is_refused()
    {
        Assert.Empty(BenchReference.Missing(BenchmarkSuite.Former));
        var expected = BenchmarkSuite.New.Scored.Where(i => BenchReference.Provisional.Contains(i.Id)).SelectMany(_ => BenchReference.Heights).Count();
        Assert.Equal(expected, BenchReference.Missing(BenchmarkSuite.New).Count);
        Assert.All(BenchReference.Missing(BenchmarkSuite.New), line => Assert.EndsWith("référence provisoire", line, StringComparison.Ordinal));
    }

    /// <summary>Une référence absente donne 0, affiché « — », et le score qui en dépend aussi : jamais la valeur d'une autre résolution.</summary>
    [Fact]
    public void A_test_without_reference_gives_no_points()
    {
        using var tried = BenchmarkSuite.Try(BenchmarkSuite.Former);
        foreach (var id in new[] { "ville", "desert", "inconnue", "cpu-inconnu" })
        {
            Assert.Equal(0, BenchReference.For(id, Options()));
        }

        var score = BenchmarkScoring.TestScore(60, BenchReference.For("ville", Options()));
        Assert.Equal("—", BenchmarkTexts.Points(score));
        Assert.Equal(0, BenchmarkScoring.Combine([9000, score]));

        // Le processeur ne dépend pas de la résolution : sa référence est la même partout.
        Assert.Equal(BenchReference.For("cpu-render", Options("--resolution", "1440p")), BenchReference.For("cpu-render", Options("--resolution", "4k")));
        Assert.NotEqual(BenchReference.For("ring", Options("--resolution", "1440p")), BenchReference.For("ring", Options("--resolution", "4k")));
    }

    /// <summary>Une scène de l'autre suite ne donne pas de points dans celle-ci : les points d'une édition ne viennent que de ses tests.</summary>
    [Fact]
    public void A_scene_that_left_the_suite_gives_no_points()
    {
        using var tried = BenchmarkSuite.Try(BenchmarkSuite.New);
        Assert.Equal(0, BenchReference.For("fractal", Options()));
        Assert.True(BenchReference.For("ring", Options()) > 0);
    }

    /// <summary>D'une démonstration, la page ne reçoit que le code de sortie : la mémoire pleine a le sien, au démarrage comme en passe.</summary>
    [Fact]
    public void A_full_memory_has_its_own_exit_code()
    {
        static SharpGen.Runtime.SharpGenException Native(uint code) => new(new SharpGen.Runtime.Result(unchecked((int)code)));
        var card = Native(0x8007000E);
        Exception[] full = [new InsufficientMemoryException(), card, new AggregateException(new AggregateException(card))];
        Assert.All(full, e => Assert.True(BenchmarkProgram.IsMemoryFull(e)));
        Assert.All(full, e => Assert.Equal(BenchmarkTexts.MemoryFull, BenchmarkProgram.FailureText(e)));
        Assert.All(full, e => Assert.Equal(BenchmarkOutcome.MemoryFull, BenchmarkProgram.StartFailureCode(e)));
        Exception[] others = [new InvalidOperationException(), new IOException(), Native(0x80070057), Native(0x887A0005)];
        Assert.All(others, e => Assert.False(BenchmarkProgram.IsMemoryFull(e)));

        // Sans la mémoire pleine, une panne garde le code des autres pannes ; et ce code-ci n'est à personne d'autre.
        Assert.Equal(BenchmarkOutcome.MemoryFull, BenchmarkProgram.ExitCode(false, false, false, memoryFull: true, "une panne"));
        Assert.Equal(4, BenchmarkProgram.ExitCode(false, false, false, memoryFull: false, "une panne"));
        int[] taken = [0, 2, 3, 4, 5, BenchmarkOutcome.Interrupted, BenchmarkOutcome.NoGraphicsCard, BenchmarkOutcome.MissingFiles];
        Assert.DoesNotContain(BenchmarkOutcome.MemoryFull, taken);

        // La passe elle-même demande une fenêtre et une carte : son code dit que la panne y donne bien ce code de sortie.
        var folder = Path.Combine(Published.PublishedList.SourceFolder(), "Maus.Bench");
        var runner = File.ReadAllText(Path.Combine(folder, "BenchmarkRunner.cs"));
        var program = File.ReadAllText(Path.Combine(folder, "BenchmarkProgram.cs"));
        Assert.Contains("MemoryWasFull = BenchmarkProgram.IsMemoryFull(ex);", runner, StringComparison.Ordinal);
        Assert.Contains("runner.MemoryWasFull, report.Error);", program, StringComparison.Ordinal);
    }

    /// <summary>Une démonstration ne rend aucun résultat ; sans résultat, ni bilan ni image ; et la passe est un essai, jamais gardé.</summary>
    [Fact]
    public void A_demonstration_gives_no_points_and_keeps_nothing()
    {
        var options = Options("--only", "demo");
        Assert.True(options.Demonstration);
        Assert.True(options.IsTrial);
        Assert.False(Options("--only", "gpu").Demonstration);
        Assert.False(Options("--only", "gpu").IsTrial);

        using var tried = BenchmarkSuite.Try(BenchmarkSuite.Former);
        var results = With(
            () => BenchmarkProgram.ScenesOf(BenchmarkSuite.Former.Demonstrations),
            scenes => scenes.Select(s => BenchmarkRunner.ResultOf(s, options, 60, [], null)).ToList());
        Assert.Equal(3, results.Count);
        Assert.All(results, Assert.Null);
        Assert.False(BenchmarkRunner.ShowsResults(new BenchmarkReport { Completed = true }));

        var history = 0;
        var recorder = new BenchmarkRecorder(null, elevated: false, options.IsTrial, null, () =>
        {
            history++;
            throw new InvalidOperationException("l'historique ne doit pas être ouvert");
        });
        Assert.Equal(BenchmarkRecord.Skipped, recorder.Record(new BenchmarkReport { Completed = true }));
        Assert.Equal(0, history);
    }

    [Fact]
    public void A_scored_scene_gives_its_points_and_its_device()
    {
        using var tried = BenchmarkSuite.Try(BenchmarkSuite.Former);
        var options = Options();
        var results = With(() => BenchmarkProgram.CreateScenes([]), scenes => scenes.Select(s => BenchmarkRunner.ResultOf(s, options, BenchReference.For(s.Id, options), [], null)).ToList());
        Assert.All(results, r => Assert.Equal(10000, r!.Score));
        Assert.Equal("rt", results[^1]!.Device);
        Assert.All(results.SkipLast(1), r => Assert.Equal("gpu", r!.Device));
    }

    /// <summary>L'image à partager montre les six scènes notées : la vignette du processeur, prise en dernier, laisse sa place.</summary>
    [Theory]
    [MemberData(nameof(Editions))]
    public void The_shared_picture_shows_the_six_scored_scenes(int edition)
    {
        var suite = SuiteOf(edition);
        var scenes = suite.Scored.Where(i => i.Device != "cpu").Select(i => i.Id).ToList();
        using var store = new SharePictureStore();
        List<SharePicture> pictures = [.. scenes.Append("cpu-render").Select(id => store.Save(id, new byte[480 * 270 * 4], 480, 270)!)];

        Assert.Equal(ShareCard.Cells, scenes.Count);
        Assert.Equal(scenes, ShareCard.Shown(pictures).Select(p => p.Id));
    }

    /// <summary>Une passe de la suite d'avant s'affiche « ancienne version », et aucun écart n'est calculé avec elle.</summary>
    [Fact]
    public void A_pass_of_the_former_suite_is_old_and_never_compared()
    {
        using var tried = BenchmarkSuite.Try(BenchmarkSuite.New);
        var before = Pass(BenchmarkSuite.Former, 9000);
        var now = Pass(BenchmarkSuite.New, 12000);

        Assert.Contains("ancienne version", BenchmarkTexts.OldEditionWarning(before), StringComparison.Ordinal);
        Assert.Empty(BenchmarkTexts.OldEditionWarning(now));
        Assert.False(BenchmarkComparison.Comparable(before, now));
        Assert.All(BenchmarkComparison.Compare(before, now), row => Assert.Null(row.Difference));
        Assert.Same(now, Assert.Single(BenchmarkComparison.Ranking([before, now])));
    }

    /// <summary>La même passe, tant que sa suite est celle qui est livrée, n'a pas d'avertissement.</summary>
    [Fact]
    public void A_pass_of_the_suite_in_use_is_not_old()
    {
        using var tried = BenchmarkSuite.Try(BenchmarkSuite.Former);
        Assert.Empty(BenchmarkTexts.OldEditionWarning(Pass(BenchmarkSuite.Former, 9000)));
    }

    private static BenchmarkReport Pass(BenchmarkSuite suite, double score) => new()
    {
        Date = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero).AddDays(suite.Edition),
        Edition = suite.Edition,
        Api = "Direct3D 12",
        RenderResolution = "1920×1080",
        Tests = [.. suite.Scored.Select(i => new BenchmarkTestResult(i.Id, i.Device, 60, "u", score))],
        GpuScore = score,
        CpuScore = score,
        OverallScore = score,
        Completed = true,
    };

    /// <summary>Durée annoncée : mesures, chargements et mises en route des tests lancés, rien d'autre.</summary>
    [Fact]
    public void The_announced_duration_comes_from_the_catalog()
    {
        var former = BenchmarkSuite.Former;
        Assert.Equal(12, BenchmarkSuite.Minutes(former.Scored));
        Assert.Equal(2, BenchmarkSuite.Minutes(former.Scored.Where(i => i.Device == "cpu")));
        Assert.Equal(5, BenchmarkSuite.Minutes(former.Demonstrations));
        Assert.True(BenchmarkSuite.Minutes(former.Scored) > BenchmarkSuite.Minutes(former.Scored.Where(i => i.Device != "rt")));
        Assert.Equal(1, BenchmarkSuite.Minutes([]));
        Assert.Equal(1, BenchmarkSuite.Minutes(former.Scored, 0.05));

        // Une scène de 5 minutes de plus se voit.
        Assert.Equal(17, BenchmarkSuite.Minutes([.. former.Scored, new BenchmarkItem("essai", "gpu", 290, 7)]));
    }
}
