using Maus.App.ViewModels.Workshop;
using Maus.Core.Workshop.Benchmark;

namespace Maus.App.Tests;

public sealed class BenchmarkDetailTests
{
    private static BenchmarkTestResult Test(string id, string device, double score) => new(id, device, score / 100, "u", score);

    [Fact]
    public void Opening_the_picture_forgets_the_answer_of_an_older_copy() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;
        workshop.BenchmarkImageStatus = "Image copiée";
        Assert.True(workshop.HasBenchmarkImageStatus);

        workshop.ClearBenchmarkImageStatus();

        Assert.False(workshop.HasBenchmarkImageStatus);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_longest_bar_is_the_best_score_of_the_list()
    {
        var report = new BenchmarkReport { Tests = [Test("a", "gpu", 10000), Test("b", "gpu", 5000), Test("c", "cpu", 40000)] };

        var rows = WorkshopViewModel.TestRows(report, "gpu");

        Assert.Equal([1, 0.5], rows.Select(r => r.Fill));
    }

    [Fact]
    public void A_scene_is_not_called_slow_because_the_processor_scores_more()
    {
        var report = new BenchmarkReport { Tests = [Test("a", "gpu", 9500), Test("b", "gpu", 9900), Test("c", "cpu", 40000), Test("d", "cpu", 41000)] };

        Assert.All(WorkshopViewModel.TestRows(report, "gpu"), row => Assert.Empty(row.Mark));
    }

    [Fact]
    public void A_real_gap_is_named_without_calling_anything_weak()
    {
        var report = new BenchmarkReport { Tests = [Test("a", "gpu", 16000), Test("b", "gpu", 8000)] };

        var rows = WorkshopViewModel.TestRows(report, "gpu");

        Assert.Equal("Le plus rapide", rows[0].Mark);
        Assert.True(rows[0].IsStrong);
        Assert.Equal("Le moins rapide", rows[1].Mark);
    }

    [Fact]
    public void The_verdict_says_what_the_fastest_and_the_slowest_are_compared_with()
    {
        var report = new BenchmarkReport { Tests = [Test("fractal", "gpu", 9500), Test("galaxy", "gpu", 9600), Test("cpu-vector", "cpu", 50000), Test("cpu-render", "cpu", 32000)] };

        Assert.Equal(
            "Face aux autres tests du même composant, le plus rapide : Calcul vectoriel · le moins rapide : Rendu sur tous les cœurs",
            WorkshopViewModel.Verdict(report));
    }

    [Fact]
    public void A_safety_stop_tells_the_reason_written_with_this_pass_and_never_an_older_one()
    {
        var startedAt = new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
        var stopped = new BenchmarkReport { Date = startedAt.AddMinutes(3), Completed = false, Error = "raison de cette passe" };

        Assert.Equal("raison de cette passe", WorkshopViewModel.SafetyStopText(stopped, startedAt));
        Assert.DoesNotContain("raison", WorkshopViewModel.SafetyStopText(stopped with { Date = startedAt.AddDays(-1) }, startedAt), StringComparison.Ordinal);
        Assert.NotEmpty(WorkshopViewModel.SafetyStopText(null, startedAt));
    }

    [Fact]
    public void Each_row_shows_everything_that_was_measured_and_nothing_else()
    {
        var measured = new BenchmarkTestResult("a", "gpu", 34.1, "u", 9628, 28.4)
        {
            Sensors = new BenchmarkSensorSummary { MaxTemperatureC = 80, AverageClockMhz = 1719, AveragePowerWatts = 233, LimitTemperatureC = 93 },
        };
        var bare = new BenchmarkTestResult("b", "gpu", 34.8, "u", 9429);

        var rows = WorkshopViewModel.TestRows(new BenchmarkReport { Tests = [measured, bare] }, "gpu");

        Assert.Equal(5, rows[0].Values.Count);
        Assert.Single(rows[1].Values);
    }

    [Fact]
    public void The_reassuring_sentence_needs_a_proof_from_the_sensors()
    {
        Assert.NotEmpty(WorkshopViewModel.Health(new BenchmarkSensorSummary { ThermalSlowdownPercent = 0, HardwareBrakePercent = 0 }, "gpu"));
        Assert.Empty(WorkshopViewModel.Health(new BenchmarkSensorSummary { ThermalSlowdownPercent = 3, HardwareBrakePercent = 0 }, "gpu"));
        Assert.Empty(WorkshopViewModel.Health(new BenchmarkSensorSummary { MaxTemperatureC = 80 }, "gpu"));
        Assert.Empty(WorkshopViewModel.Health(null, "gpu"));
        Assert.NotEmpty(WorkshopViewModel.Health(new BenchmarkSensorSummary { MaxTemperatureC = 80, LimitTemperatureC = 100 }, "cpu"));
        Assert.Empty(WorkshopViewModel.Health(new BenchmarkSensorSummary { MaxTemperatureC = 100, LimitTemperatureC = 100 }, "cpu"));
    }

    [Fact]
    public void A_score_that_was_not_measured_gives_no_row()
    {
        var rows = WorkshopViewModel.CombinedRows(new BenchmarkReport { CpuScore = 40000, Cpu = "Processeur d'essai" });

        var row = Assert.Single(rows);
        Assert.Equal("Processeur d'essai", Assert.Single(row.Values).Value);
        Assert.Equal(1, row.Fill);
    }

    [Fact]
    public void An_empty_report_never_divides_by_zero() =>
        Assert.Empty(WorkshopViewModel.TestRows(new BenchmarkReport(), "gpu"));

    [Theory]
    [InlineData("11 805")]
    [InlineData("11,805")]
    [InlineData("72")]
    [InlineData("Score : 1 234 points")]
    public void A_rolling_number_ends_on_the_exact_text(string text) => UiThread.Run(() =>
    {
        // WPF n'avance une animation qu'en dessinant une fenêtre, au rythme de l'horloge réelle : sur une machine chargée, une
        // attente fixe ne suffit pas toujours. L'essai mène lui-même l'horloge du nombre à sa fin, sans fenêtre ni attente.
        var block = new System.Windows.Controls.TextBlock();

        Maus.App.Appearance.Motion.SetRollingText(block, text);
        Maus.App.Appearance.Motion.FinishRolling(block);

        Assert.Equal(text, block.Text);
        return Task.CompletedTask;
    });

    private static readonly double[] LineValues = [1, 2, 3];
    private static readonly int[] LineMarks = [-1, 0, 2, 99];

    private static BenchmarkReport Pass(int day, string? driver, string? build, bool completed = true, string resolution = "1920×1080") => new()
    {
        Date = new DateTimeOffset(2026, 10, day, 12, 0, 0, TimeSpan.Zero),
        Version = "0.8.6",
        Api = "Direct3D 12",
        RenderResolution = resolution,
        Gpu = "Carte A",
        OverallScore = 9000 + day,
        Completed = completed,
        GpuDriver = driver,
        WindowsBuild = build,
    };

    [Fact]
    public void A_stopped_pass_says_so_in_the_history_and_in_the_copied_text()
    {
        const string stopped = "(mesure incomplète, score partiel)";

        Assert.EndsWith(" · " + stopped, WorkshopViewModel.RunRows([Pass(1, "1", "a", completed: false)])[0].Summary, StringComparison.Ordinal);
        Assert.DoesNotContain(stopped, WorkshopViewModel.RunRows([Pass(1, "1", "a")])[0].Summary, StringComparison.Ordinal);
        Assert.Contains(stopped, WorkshopViewModel.Summary(Pass(1, "1", "a", completed: false)), StringComparison.Ordinal);
        Assert.DoesNotContain(stopped, WorkshopViewModel.Summary(Pass(1, "1", "a")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_pass_on_battery_says_so_and_nothing_is_said_when_it_is_not_known()
    {
        const string battery = "PC sur batterie au début ou à la fin de la mesure";

        Assert.EndsWith(" · " + battery, WorkshopViewModel.RunRows([Pass(1, "1", "a") with { OnBattery = true }])[0].Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("batterie", WorkshopViewModel.RunRows([Pass(1, "1", "a")])[0].Summary, StringComparison.Ordinal);
        Assert.Contains(battery, WorkshopViewModel.Summary(Pass(1, "1", "a") with { OnBattery = true }), StringComparison.Ordinal);
    }

    /// <summary>La page et le résultat nomment le réglage pareil ; la valeur gardée ne change pas.</summary>
    [Fact]
    public void A_pass_names_directx_like_the_setting_of_the_page()
    {
        Assert.StartsWith("DirectX 12 · ", WorkshopViewModel.RunRows([Pass(1, "1", "a")])[0].Summary, StringComparison.Ordinal);
        Assert.Contains("DirectX 12)", WorkshopViewModel.Summary(Pass(1, "1", "a")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_copied_text_names_the_version_that_measured() =>
        Assert.Contains("MAUS Benchmark 0.8.6 :", WorkshopViewModel.Summary(Pass(1, "1", "a")), StringComparison.Ordinal);

    [Fact]
    public void A_failure_gives_its_own_reason_and_never_blames_the_card()
    {
        var startedAt = new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
        var failed = new BenchmarkReport { Date = startedAt.AddMinutes(3), Completed = false, Error = "raison de cette passe" };

        var known = WorkshopViewModel.FailureText(failed, startedAt);
        var unknown = WorkshopViewModel.FailureText(failed with { Date = startedAt.AddDays(-1) }, startedAt);

        Assert.Contains("raison de cette passe", known, StringComparison.Ordinal);
        Assert.DoesNotContain("raison de cette passe", unknown, StringComparison.Ordinal);
        Assert.Equal(unknown, WorkshopViewModel.FailureText(null, startedAt));
        Assert.All([known, unknown], text =>
        {
            Assert.DoesNotContain("a cessé de répondre", text, StringComparison.Ordinal);
            Assert.DoesNotContain("pilote", text, StringComparison.Ordinal);
        });
    }

    /// <summary>Sans carte graphique utilisable, ni l'autre version de DirectX ni une réinstallation de MAUS n'aident : seul le pilote compte.</summary>
    [Fact]
    public void Without_a_usable_graphics_card_the_page_talks_about_its_driver()
    {
        var text = WorkshopViewModel.EndText(new BenchmarkOutcome(BenchmarkOutcome.NoGraphicsCard), () => throw new InvalidOperationException("rien à relire"), DateTimeOffset.Now);

        Assert.StartsWith("Le benchmark n'a pas démarré : ", text, StringComparison.Ordinal);
        Assert.Contains("pilote", text, StringComparison.Ordinal);
        Assert.Contains("processeur seul", text, StringComparison.Ordinal);
        Assert.DoesNotContain("DirectX", text, StringComparison.Ordinal);
        Assert.DoesNotContain("réinstallez MAUS", text, StringComparison.Ordinal);
    }

    /// <summary>Les autres fins gardent leur phrase : celle de la passe, ou celle de la panne.</summary>
    [Fact]
    public void Each_exit_code_keeps_its_own_sentence()
    {
        var startedAt = new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
        string End(int code) => WorkshopViewModel.EndText(new BenchmarkOutcome(code), () => null, startedAt);

        Assert.Equal("", End(0));
        Assert.Contains("a cessé de répondre", End(3), StringComparison.Ordinal);
        Assert.Contains("Une carte stable", End(3), StringComparison.Ordinal);
        Assert.Equal(WorkshopViewModel.FailureText(null, startedAt), End(4));
        Assert.Equal(WorkshopViewModel.SafetyStopText(null, startedAt), End(5));
        Assert.Equal(WorkshopViewModel.InterruptedText(null, startedAt), End(BenchmarkOutcome.Interrupted));
        Assert.Equal("Le benchmark n'a pas démarré. " + BenchmarkTexts.MissingFiles, End(BenchmarkOutcome.MissingFiles));
        const string Sentence = "Le benchmark s'est arrêté avant la fin. Plus assez de mémoire. Que faire : fermez des programmes ou choisissez une résolution plus basse, puis réessayez.";
        var memoryFull = new BenchmarkOutcome(BenchmarkOutcome.MemoryFull);
        Assert.Equal(Sentence, WorkshopViewModel.EndText(memoryFull, () => null, startedAt));
        Assert.Equal(Sentence, WorkshopViewModel.EndText(memoryFull, () => null, startedAt, demonstration: true));
        Assert.Contains("ne donne pas de score", WorkshopViewModel.EndText(new BenchmarkOutcome(0), () => null, startedAt, demonstration: true), StringComparison.Ordinal);
        Assert.Equal(BenchmarkTexts.DemonstrationInterrupted, WorkshopViewModel.EndText(new BenchmarkOutcome(BenchmarkOutcome.Interrupted), () => null, startedAt, demonstration: true));
        Assert.Contains("(code 42)", End(42), StringComparison.Ordinal);

        // Les scènes à regarder sont lourdes : le premier conseil est de les alléger, pas de soupçonner la carte.
        var lost = WorkshopViewModel.EndText(new BenchmarkOutcome(3), () => null, startedAt, demonstration: true);
        Assert.StartsWith("La carte graphique a cessé de répondre pendant la démonstration", lost, StringComparison.Ordinal);
        Assert.Contains("« 720p léger »", lost, StringComparison.Ordinal);
        Assert.DoesNotContain("Une carte stable", lost, StringComparison.Ordinal);
    }

    [Fact]
    public void A_test_without_a_result_is_named_and_the_pass_is_not_said_to_have_stopped()
    {
        var startedAt = new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
        var failed = new BenchmarkReport { Date = startedAt.AddMinutes(12), Completed = false, Error = "raison de cette passe", FailedTests = ["cpu-render"] };

        var one = WorkshopViewModel.FailureText(failed, startedAt);
        var two = WorkshopViewModel.FailureText(failed with { FailedTests = ["cpu-render", "cpu-vector"] }, startedAt);

        Assert.StartsWith("Pas de résultat pour : Rendu sur tous les cœurs. ", one, StringComparison.Ordinal);
        Assert.StartsWith("Pas de résultat pour : Rendu sur tous les cœurs, Calcul vectoriel. ", two, StringComparison.Ordinal);
        Assert.EndsWith("raison de cette passe", one, StringComparison.Ordinal);
        Assert.DoesNotContain("arrêté avant la fin", one, StringComparison.Ordinal);
        Assert.StartsWith("Le benchmark s'est arrêté avant la fin. ", WorkshopViewModel.FailureText(failed with { FailedTests = [] }, startedAt), StringComparison.Ordinal);
    }

    private static BenchmarkReport Scored(int day, double points, bool completed = true) => Pass(day, "1", "a", completed) with
    {
        OverallScore = points,
        GpuScore = points,
        CpuScore = points,
        Tests = [Test("a", "gpu", points)],
    };

    [Fact]
    public void Comparing_one_of_my_runs_to_the_latest_shows_progress_with_a_plus() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;

        // La passe arrêtée est la plus récente, mais la « dernière mesure » est la dernière passe complète.
        workshop.UseBenchmarkHistory([Scored(1, 10000), Scored(2, 10500), Scored(3, 4000, completed: false)]);
        workshop.BenchmarkRanking.Single(r => r.CanCompare).Compare.Execute(null);

        Assert.True(workshop.HasBenchmarkComparison);
        Assert.Equal(("Avant", "Dernière"), (workshop.BenchmarkCompareLeft, workshop.BenchmarkCompareRight));
        Assert.Equal([Maus.Core.Workshop.Benchmark.BenchmarkTexts.Points(10000), Maus.Core.Workshop.Benchmark.BenchmarkTexts.Points(10500), "+5,0 %"],
            [workshop.BenchmarkCompareRows[0].Mine, workshop.BenchmarkCompareRows[0].Theirs, workshop.BenchmarkCompareRows[0].Difference]);
        Assert.Empty(workshop.BenchmarkCompareWarning);

        return Task.CompletedTask;
    });

    /// <summary>Au lecteur d'écran, un bouton commence par son texte visible, puis dit de quoi il parle ; une tuile dit son score.</summary>
    [Fact]
    public void The_buttons_and_the_tiles_say_what_they_are_about() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;
        var changed = new List<string?>();
        workshop.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        workshop.UseBenchmarkHistory([Scored(1, 9000), Scored(2, 10000)]);

        Assert.Equal("Score combiné : " + BenchmarkTexts.Points(10000), workshop.BenchmarkOverallTile);
        Assert.Equal("Carte graphique : " + BenchmarkTexts.Points(10000), workshop.BenchmarkGpuTile);
        Assert.Equal("Processeur : " + BenchmarkTexts.Points(10000), workshop.BenchmarkCpuTile);
        Assert.Equal("Lancer de rayons (score à part) : —", workshop.BenchmarkRayTracingTile);
        Assert.Superset(
            new HashSet<string?> { nameof(workshop.BenchmarkOverallTile), nameof(workshop.BenchmarkGpuTile), nameof(workshop.BenchmarkCpuTile), nameof(workshop.BenchmarkRayTracingTile) },
            changed.ToHashSet());

        var row = workshop.BenchmarkRanking.Single(r => r.CanCompare);
        Assert.Equal("Comparer à la dernière : " + row.When, row.CompareName);
        Assert.Equal("Corriger : Titre", new Maus.App.ViewModels.BestFixRow("Titre", "", row.Compare).FixName);
        Assert.Contains("Command=\"{Binding Fix}\" AutomationProperties.Name=\"{Binding FixName, Mode=OneWay}\"", Maus.Tests.MainWindowPages.Text(), StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_result_of_a_friend_is_still_compared_to_my_last_run() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;

        workshop.UseBenchmarkHistory([Scored(1, 9000), Scored(2, 10000)]);
        workshop.BenchmarkRanking.Single(r => r.CanCompare).Compare.Execute(null);
        workshop.BenchmarkCompareText = BenchmarkShareCode.Encode(Scored(3, 11000));
        workshop.CompareBenchmarkCommand.Execute(null);

        Assert.Equal(("Vous", "L'autre"), (workshop.BenchmarkCompareLeft, workshop.BenchmarkCompareRight));
        Assert.Equal("+10,0 %", workshop.BenchmarkCompareRows[0].Difference);

        return Task.CompletedTask;
    });

    [Fact]
    public void The_ranking_names_the_parts_only_when_they_differ_from_the_latest() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;

        workshop.UseBenchmarkHistory([Scored(1, 9000) with { Cpu = "Processeur A" }, Scored(2, 9500) with { Cpu = "Processeur B" }, Scored(3, 10000) with { Cpu = "Processeur B" }]);

        Assert.Equal([false, false, true], workshop.BenchmarkRanking.Select(r => r.Settings.Contains("Processeur A", StringComparison.Ordinal)));
        Assert.All(workshop.BenchmarkRanking, r => Assert.DoesNotContain("Carte A", r.Settings, StringComparison.Ordinal));
        Assert.All(workshop.BenchmarkRanking, r => Assert.DoesNotContain("Processeur B", r.Settings, StringComparison.Ordinal));
        Assert.Contains(workshop.BenchmarkRuns, r => r.Marker == "Processeur changé entre ces deux mesures : Processeur A → Processeur B.");
        Assert.Equal([1], workshop.BenchmarkTrendMarks);

        return Task.CompletedTask;
    });

    [Fact]
    public void The_marker_sits_under_the_newer_run_and_the_trend_gets_its_mark() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;

        workshop.UseBenchmarkHistory([Pass(1, "1", "a"), Pass(2, "1", "a"), Pass(3, "2", "a")]);

        Assert.Equal(["Pilote graphique changé entre ces deux mesures : 1 → 2.", "", ""], workshop.BenchmarkRuns.Select(r => r.Marker));
        Assert.Equal([2], workshop.BenchmarkTrendMarks);
        Assert.Contains("1 → 2", workshop.BenchmarkTrendMarksText, StringComparison.Ordinal);
        Assert.True(workshop.HasBenchmarkMarkers);
        Assert.Equal([9001, 9002, 9003], workshop.BenchmarkTrend);
        Assert.True(workshop.HasBenchmarkCurve);

        // Une seule passe ne fait pas une courbe : sa place n'est pas gardée.
        workshop.UseBenchmarkHistory([Pass(1, "1", "a")]);
        Assert.Single(workshop.BenchmarkTrend);
        Assert.False(workshop.HasBenchmarkCurve);

        return Task.CompletedTask;
    });

    [Fact]
    public void An_old_history_shows_no_marker_at_all() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;

        workshop.UseBenchmarkHistory([Pass(1, null, null), Pass(2, null, null), Pass(3, "2", "a")]);

        Assert.All(workshop.BenchmarkRuns, r => Assert.False(r.HasMarker));
        Assert.Empty(workshop.BenchmarkTrendMarks);
        Assert.Null(workshop.BenchmarkTrendMarksText);
        Assert.False(workshop.HasBenchmarkMarkers);

        return Task.CompletedTask;
    });

    [Fact]
    public void An_empty_history_shows_no_marker() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;

        workshop.UseBenchmarkHistory([]);

        Assert.Empty(workshop.BenchmarkRuns);
        Assert.Empty(workshop.BenchmarkTrend);
        Assert.Empty(workshop.BenchmarkTrendMarks);
        Assert.False(workshop.HasBenchmarkMarkers);

        return Task.CompletedTask;
    });

    [Fact]
    public void The_trend_compares_its_own_points_and_the_list_compares_its_own_lines() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;

        // La passe interrompue n'est pas sur la courbe : le changement y tombe entre les deux points qui restent.
        workshop.UseBenchmarkHistory([Pass(1, "1", "a"), Pass(2, "2", "a", completed: false), Pass(3, "2", "a")]);

        Assert.Equal([1], workshop.BenchmarkTrendMarks);
        Assert.Equal(["", "Pilote graphique changé entre ces deux mesures : 1 → 2.", ""], workshop.BenchmarkRuns.Select(r => r.Marker));

        return Task.CompletedTask;
    });

    [Fact]
    public void The_oldest_line_of_the_list_has_no_marker_because_the_other_run_is_not_shown()
    {
        var runs = Enumerable.Range(1, 13).Select(day => Pass(day, day.ToString(System.Globalization.CultureInfo.InvariantCulture), "a")).ToList();

        var rows = WorkshopViewModel.RunRows(runs);

        Assert.Equal(12, rows.Count);
        Assert.All(rows.Take(11), r => Assert.True(r.HasMarker));
        Assert.False(rows[^1].HasMarker);
    }

    /// <summary>Le bouton de la démonstration lance ses scènes seules, dit qu'elles n'ont pas de score, et laisse l'historique tel quel.</summary>
    [Fact]
    public void The_demonstration_has_its_own_button_and_leaves_the_history_alone() => UiThread.Run(async () =>
    {
        using var suite = BenchmarkSuite.Try(BenchmarkSuite.Former);
        using var bench = new TestBench();
        var said = new List<string>();
        var launches = new List<Maus.Core.Engine.Broker.BenchmarkLaunch>();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { ReadDrives = () => [], TestEnded = said.Add };
        bench.Fake.Answers["RunBenchmarkAsync"] = args =>
        {
            launches.Add((Maus.Core.Engine.Broker.BenchmarkLaunch)args[0]!);
            return new BenchmarkOutcome(0);
        };

        Assert.True(workshop.HasBenchmarkDemonstration);
        Assert.StartsWith("Démonstration, sans score : La Terre vue de l'orbite", workshop.BenchmarkDemonstrationText, StringComparison.Ordinal);
        Assert.Contains("choisissez d'abord « 720p léger »", workshop.BenchmarkDemonstrationText, StringComparison.Ordinal);
        Assert.Contains("Environ 5 minutes", workshop.BenchmarkDemonstrationText, StringComparison.Ordinal);
        Assert.EndsWith("rien n'est ajouté à l'historique.", workshop.BenchmarkDemonstrationText, StringComparison.Ordinal);

        typeof(WorkshopViewModel).GetProperty(nameof(workshop.IsLatencyRunning))!.SetValue(workshop, true);
        workshop.StartBenchmarkDemonstrationCommand.Execute(null);
        Assert.Equal("Une opération est en cours : attendez sa fin.", workshop.BenchmarkStatus);
        Assert.Empty(launches);
        typeof(WorkshopViewModel).GetProperty(nameof(workshop.IsLatencyRunning))!.SetValue(workshop, false);

        workshop.StartBenchmarkDemonstrationCommand.Execute(null);
        for (var wait = 0; wait < 200 && said.Count == 0; wait++)
        {
            await Task.Delay(20);
        }

        Assert.Equal("demo", Assert.Single(launches).Scope);
        Assert.Equal("Démonstration terminée ou arrêtée : elle ne donne pas de score et n'ajoute rien à l'historique.", workshop.BenchmarkStatus);
        Assert.Equal(workshop.BenchmarkStatus, Assert.Single(said));
        Assert.True(workshop.IsNotBenchmarkRunning);
        Assert.Empty(BenchmarkHistoryStore.CreateDefault().Load());
    });

    [Fact]
    public void A_suite_without_demonstration_has_no_button() => UiThread.Run(() =>
    {
        using var suite = BenchmarkSuite.Try(BenchmarkSuite.New);
        using var bench = new TestBench();
        Assert.False(bench.ViewModel.Workshop.HasBenchmarkDemonstration);
        return Task.CompletedTask;
    });

    /// <summary>La durée affichée suit les réglages, d'après les fiches de la suite.</summary>
    [Fact]
    public void The_announced_duration_follows_the_settings() => UiThread.Run(() =>
    {
        using var suite = BenchmarkSuite.Try(BenchmarkSuite.Former);
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;
        Assert.Equal("Durée : environ 12 minutes", workshop.BenchmarkDuration);

        workshop.BenchmarkScope = workshop.BenchmarkScopes.Single(s => s.Value == "cpu");
        Assert.Equal("Durée : environ 2 minutes", workshop.BenchmarkDuration);

        workshop.BenchmarkScope = workshop.BenchmarkScopes.Single(s => s.Value == "gpu");
        var withRays = workshop.BenchmarkDuration;
        workshop.BenchmarkApi = workshop.BenchmarkApis.Single(a => a.Value == "d3d11");
        Assert.Equal("Durée : environ 10 minutes", withRays);
        Assert.Equal("Durée : environ 9 minutes", workshop.BenchmarkDuration);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_list_separates_the_runs_of_another_edition()
    {
        var older = Pass(1, "1", "a") with { Version = "0.8.5" };
        var current = Pass(2, "1", "a") with { Edition = BenchmarkScoring.CurrentEdition };

        var mixed = WorkshopViewModel.RunRows([older, older with { Date = older.Date.AddHours(1) }, current]);

        Assert.Equal([false, true, false], mixed.Select(r => r.HasEditionHeading));
        Assert.True(WorkshopViewModel.RunRows([older])[0].HasEditionHeading);
        Assert.False(WorkshopViewModel.RunRows([current])[0].HasEditionHeading);
    }

    [Fact]
    public void Marks_draw_off_screen_without_error_even_when_out_of_range() => UiThread.Run(() =>
    {
        var line = new Maus.App.Controls.Sparkline { Values = LineValues, Marks = LineMarks, Maximum = 0 };
        line.Measure(new System.Windows.Size(120, 40));
        line.Arrange(new System.Windows.Rect(0, 0, 120, 40));
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap(120, 40, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);

        image.Render(line);

        Assert.Equal(120, image.PixelWidth);

        return Task.CompletedTask;
    });

    [Fact]
    public void Heavy_moments_are_explained_only_when_they_are_measured()
    {
        var heavy = new BenchmarkTestResult("a", "gpu", 39.4, "u", 9941, 5.5);
        var smooth = new BenchmarkTestResult("b", "gpu", 34.1, "u", 9628, 31);

        Assert.NotEmpty(WorkshopViewModel.HeavyMoments(new BenchmarkReport { Tests = [smooth, heavy] }, "gpu"));
        Assert.Empty(WorkshopViewModel.HeavyMoments(new BenchmarkReport { Tests = [smooth] }, "gpu"));
        Assert.Empty(WorkshopViewModel.HeavyMoments(new BenchmarkReport { Tests = [heavy] }, "cpu"));
    }
}
