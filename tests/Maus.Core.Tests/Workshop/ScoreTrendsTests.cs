using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

public class ScoreTrendsTests
{
    private static readonly DateTimeOffset Day = new(2026, 9, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Health_entry_counts_the_findings()
    {
        IReadOnlyCollection<ModuleResult> results =
        [
            new ModuleResult("M06", "t",
            [
                new Finding { Id = "a", Title = "a", Status = FindingStatus.Problem, Severity = Severity.High, Explanation = "e" },
                new Finding { Id = "b", Title = "b", Status = FindingStatus.Improvable, Severity = Severity.Low, Explanation = "e" },
                new Finding { Id = "c", Title = "c", Status = FindingStatus.Ok, Explanation = "e" },
            ], TimeSpan.Zero),
        ];

        var entry = ScoreTrends.HealthEntry(results, Day);

        Assert.NotNull(entry);
        Assert.Equal(ScoreTrends.HealthKind, entry.Kind);
        // Un problème important plafonne le score à 74 (HealthScore.HighCap).
        Assert.Equal(74, entry.Score);
        Assert.Equal("1/0/1", entry.Detail);
    }

    [Fact]
    public void Partial_health_score_is_not_recorded()
    {
        IReadOnlyCollection<ModuleResult> results =
        [
            new ModuleResult("M06", "t", [new Finding { Id = "a", Title = "a", Status = FindingStatus.Ok, Explanation = "e" }], TimeSpan.Zero),
            new ModuleResult("M03", "Mises à jour Windows", [], TimeSpan.FromSeconds(180), "Délai dépassé (180 s)."),
        ];

        // 100/100 sans les constats de M03 : l'enregistrer montrerait une fausse amélioration sur la courbe.
        Assert.Null(ScoreTrends.HealthEntry(results, Day));
    }

    [Fact]
    public void Series_keeps_stable_results_of_one_kind_in_order_and_describes_the_change()
    {
        BenchmarkEntry[] entries =
        [
            new("ram", 40, true, Day.AddDays(2)),
            new("ram", 30, true, Day),
            new("ram", 99, false, Day.AddDays(1)),
            new("vram", 500, true, Day),
        ];

        var series = ScoreTrends.Series(entries, "ram");

        Assert.Equal([30.0, 40.0], series.Select(e => e.Score));
        var text = ScoreTrends.Describe(series);
        Assert.Contains("30 → 40", text, StringComparison.Ordinal);
        Assert.Contains("+33 %", text, StringComparison.Ordinal);
        Assert.Equal("Pas encore de résultat.", ScoreTrends.Describe([]));
    }

    [Theory]
    [InlineData("measure:disk:wear", 2, 3, "(+1 point)")]
    [InlineData("measure:disk:wear", 0, 5, "(+5 points)")]
    [InlineData("measure:battery:health", 90, 88, "(-2 points)")]
    [InlineData("measure:cpu:temperature", 70, 76, "(+6 °C)")]
    [InlineData(ScoreTrends.WeeklyHealthKind, 50, 60, "(+10 points)")]
    [InlineData(ScoreTrends.HealthKind, 80, 79, "(-1 point)")]
    [InlineData(ScoreTrends.LegacyHealthKind, 80, 80, "(0 point)")]
    public void A_measure_or_a_health_score_changes_by_points_or_degrees_never_by_percent(string kind, double before, double after, string expected)
    {
        var text = ScoreTrends.Describe([new(kind, before, true, Day), new(kind, after, true, Day.AddDays(30))]);

        Assert.EndsWith(expected, text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("measure:disk:wear", 0)]
    [InlineData("measure:cpu:temperature", 70)]
    public void A_measure_that_did_not_move_says_so_in_words(string kind, double value)
    {
        var text = ScoreTrends.Describe([new(kind, value, true, Day), new(kind, value, true, Day.AddDays(30))]);

        Assert.EndsWith(". Aucun changement depuis le " + Day.LocalDateTime.ToString("d", Maus.Core.Localization.Texts.Culture) + ".", text, StringComparison.Ordinal);
        Assert.DoesNotContain("→", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_measure_back_to_its_first_value_does_not_hide_what_happened_in_between()
    {
        BenchmarkEntry At(double celsius, int day) => new("measure:cpu:temperature", celsius, true, Day.AddDays(day));

        var text = ScoreTrends.Describe([At(70, 0), At(88, 9), At(70, 19)]);

        Assert.DoesNotContain("Aucun changement", text, StringComparison.Ordinal);
        Assert.EndsWith(". Même valeur que le " + Day.LocalDateTime.ToString("d", Maus.Core.Localization.Texts.Culture) + ", mais elle a varié entre-temps.", text, StringComparison.Ordinal);
        Assert.Contains("Aucun changement", ScoreTrends.Describe([At(70, 0), At(70.02, 9), At(70, 19)]), StringComparison.Ordinal);
    }

    [Fact]
    public void The_change_of_a_score_ignores_tests_made_in_other_conditions()
    {
        BenchmarkEntry Run(double score, int minutes, int day, bool battery = false) =>
            new("cpu-multi", score, true, Day.AddDays(day), Duration: TimeSpan.FromMinutes(minutes), OnBattery: battery);

        Assert.Contains("80 → 88", ScoreTrends.Describe([Run(100, 1, 0), Run(80, 5, 1), Run(88, 5, 2)]), StringComparison.Ordinal);

        var alone = ScoreTrends.Describe([Run(100, 1, 0), Run(80, 5, 1)]);
        Assert.DoesNotContain("→", alone, StringComparison.Ordinal);
        Assert.Contains("Pas de comparaison", alone, StringComparison.Ordinal);

        // Scores du processeur notés sans leur durée : jamais comparés, même entre eux.
        var unknown = ScoreTrends.Describe([new("cpu-multi", 100, true, Day), new("cpu-multi", 78, true, Day.AddDays(1))]);
        Assert.DoesNotContain("→", unknown, StringComparison.Ordinal);
        Assert.Contains("vos tests précédents", unknown, StringComparison.Ordinal);

        // Alimentation changée pendant le dernier test : la raison donnée est celle-là.
        Assert.Contains("a changé pendant ce test", ScoreTrends.Describe([Run(80, 5, 0), Run(80, 5, 1) with { OnBattery = null }]), StringComparison.Ordinal);
        Assert.Equal("5 min · sur batterie", ScoreTrends.Conditions(Run(80, 5, 1, battery: true)));
        Assert.Equal(string.Empty, ScoreTrends.Conditions(new("ram", 30, true, Day)));
    }

    [Fact]
    public void Health_history_is_kept_apart_from_tests()
    {
        var folder = Path.Combine(Path.GetTempPath(), "maus-trends-" + Guid.NewGuid().ToString("N"));
        try
        {
            var health = new BenchmarkHistory(Path.Combine(folder, "health-history.json"));
            health.Add(new BenchmarkEntry(ScoreTrends.HealthKind, 80, true, Day));
            health.Add(new BenchmarkEntry(ScoreTrends.HealthKind, 85, true, Day.AddDays(1)));

            Assert.Equal(2, ScoreTrends.Series(health.Load(), ScoreTrends.HealthKind).Count);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public void Health_trend_is_told_in_points()
    {
        BenchmarkEntry At(double score, int day) => new(ScoreTrends.HealthKind, score, true, Day.AddDays(day));
        var date = Day.LocalDateTime.ToString("d", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));

        Assert.Equal($"Premier score enregistré le {date}.", ScoreTrends.DescribeHealth([At(80, 0)]));
        Assert.Equal($"Score stable depuis le {date} (2 audits).", ScoreTrends.DescribeHealth([At(80, 0), At(80, 1)]));
        Assert.Equal($"En hausse de 6 points depuis le {date}.", ScoreTrends.DescribeHealth([At(80, 0), At(84, 1), At(86, 2)]));
        Assert.Equal($"En baisse d'1 point depuis le {date}.", ScoreTrends.DescribeHealth([At(80, 0), At(79, 1)]));
    }

    /// <summary>Le barème a changé : le même PC ne doit pas paraître « en hausse » ni « en baisse » à cause d'une version de MAUS.</summary>
    [Fact]
    public void A_change_of_scale_is_not_told_as_a_progress_of_the_pc()
    {
        var date = Day.LocalDateTime.ToString("d", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        BenchmarkEntry Before(double score, int day) => new(ScoreTrends.PreviousHealthKind, score, true, Day.AddDays(day));
        BenchmarkEntry After(double score, int day) => new(ScoreTrends.HealthKind, score, true, Day.AddDays(day));

        Assert.Empty(ScoreTrends.Series([Before(85, 0)], ScoreTrends.HealthKind));
        Assert.Equal([92], ScoreTrends.Series([Before(85, 0), After(92, 1)], ScoreTrends.HealthKind).Select(e => e.Score));
        Assert.DoesNotContain("hausse", ScoreTrends.DescribeHealthHistory([Before(85, 0), After(92, 1)]), StringComparison.Ordinal);
        Assert.Contains("barème a changé", ScoreTrends.DescribeHealthHistory([Before(85, 0), After(92, 1)]), StringComparison.Ordinal);
        Assert.Contains("barème a changé", ScoreTrends.DescribeHealthHistory([Before(85, 0)]), StringComparison.Ordinal);
        Assert.Equal($"En hausse de 3 points depuis le {date}.", ScoreTrends.DescribeHealthHistory([Before(85, 0), After(89, 0), After(92, 1)]));
        Assert.Equal("Score de santé (barème précédent)", ScoreTrends.Label(ScoreTrends.PreviousHealthKind));
        Assert.Equal("/100", ScoreTrends.Unit(ScoreTrends.PreviousHealthKind));
        Assert.False(ScoreTrends.IsPossible(ScoreTrends.PreviousHealthKind, 150));

        // Les scores déjà gardés par une version précédente restent lisibles, chacun avec son barème.
        Assert.Equal(["health-v4", "health-v3", "health-v2"], [ScoreTrends.HealthKind, ScoreTrends.PreviousHealthKind, ScoreTrends.OlderHealthKind]);
        Assert.Contains("barème a changé", ScoreTrends.DescribeHealthHistory([Before(85, 0) with { Kind = ScoreTrends.OlderHealthKind }]), StringComparison.Ordinal);
        Assert.Equal("Score de santé (ancien barème)", ScoreTrends.Label(ScoreTrends.OlderHealthKind));
        Assert.Equal("/100", ScoreTrends.Unit(ScoreTrends.OlderHealthKind));
        Assert.False(ScoreTrends.IsPossible(ScoreTrends.OlderHealthKind, 150));
    }

    /// <summary>L'audit de la semaine suit la même règle : une courbe par barème, et les scores déjà gardés restent lisibles.</summary>
    [Fact]
    public void Each_scale_of_the_weekly_audit_has_its_own_curve()
    {
        BenchmarkEntry[] entries = [new("health-weekly", 85, true, Day), new(ScoreTrends.WeeklyHealthKind, 92, true, Day.AddDays(7))];

        Assert.Equal([92.0], ScoreTrends.Series(entries, ScoreTrends.WeeklyHealthKind).Select(e => e.Score));
        Assert.Equal([85.0], ScoreTrends.Series(entries, ScoreTrends.PreviousWeeklyHealthKind).Select(e => e.Score));
        Assert.All(entries, e => Assert.True(ScoreTrends.IsWeeklyHealth(e.Kind)));
        Assert.All(entries, e => Assert.Equal("/100", ScoreTrends.Unit(e.Kind)));
        Assert.All(entries, e => Assert.False(ScoreTrends.IsPossible(e.Kind, 150)));
        Assert.False(ScoreTrends.IsWeeklyHealth(ScoreTrends.HealthKind));
        Assert.Equal("Score de santé (audit de la semaine, sans réseau)", ScoreTrends.Label(ScoreTrends.WeeklyHealthKind));
        Assert.Equal("Score de santé (audit de la semaine, barème précédent)", ScoreTrends.Label(ScoreTrends.PreviousWeeklyHealthKind));

        // Un nouveau barème change les deux numéros ensemble.
        Assert.Equal(ScoreTrends.WeeklyHealthKind, ScoreTrends.HealthKind.Replace("health-", "health-weekly-", StringComparison.Ordinal));
    }

    /// <summary>La première courbe s'affiche d'office : celle du barème précédent, qui ne bouge plus, vient après toutes les autres.</summary>
    [Fact]
    public void The_weekly_curve_of_the_previous_scale_is_listed_last()
    {
        BenchmarkEntry[] entries =
        [
            new(ScoreTrends.PreviousWeeklyHealthKind, 85, true, Day),
            new(ScoreTrends.PreviousWeeklyHealthKind, 86, true, Day.AddDays(7)),
            new(ScoreTrends.WeeklyHealthKind, 92, true, Day.AddDays(14)),
            new("vram", 10, false, Day),
            new("ram", 20, true, Day),
        ];

        Assert.Equal([ScoreTrends.WeeklyHealthKind, "ram", ScoreTrends.PreviousWeeklyHealthKind], ScoreTrends.Kinds(entries));
        Assert.Equal([ScoreTrends.PreviousWeeklyHealthKind], ScoreTrends.Kinds(entries.Take(2)));
    }

    [Fact]
    public void Each_disk_and_graphics_card_has_its_own_curve()
    {
        BenchmarkEntry[] entries =
        [
            new(ScoreTrends.DiskKind(@"C:\"), 500, true, Day),
            new(ScoreTrends.DiskKind(@"D:\"), 100, true, Day),
            new("disk-read", 50, true, Day),
        ];

        Assert.Equal([500.0], ScoreTrends.Series(entries, ScoreTrends.DiskKind(@"C:\")).Select(e => e.Score));
        Assert.Equal(ScoreTrends.Unit("disk-read"), ScoreTrends.Unit(ScoreTrends.DiskKind(@"C:\")));
        Assert.Equal(ScoreTrends.Unit("vram"), ScoreTrends.Unit(ScoreTrends.VramKind("Carte")));
        Assert.EndsWith("Carte", ScoreTrends.Label(ScoreTrends.VramKind("Carte")), StringComparison.Ordinal);
    }
}
