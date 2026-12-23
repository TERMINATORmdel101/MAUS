using Maus.Core.Modules.M11Health;
using Maus.Core.Platform;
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
                new Finding { Id = "d", Title = "d", Status = FindingStatus.Unknown, Explanation = "e" },
            ], TimeSpan.Zero),
        ];

        var entry = ScoreTrends.HealthEntry(results, Day);

        Assert.NotNull(entry);
        Assert.Equal(ScoreTrends.HealthKind, entry.Kind);
        // Un problème important plafonne le score à 74 (HealthScore.HighCap).
        Assert.Equal(74, entry.Score);
        Assert.Equal("1/0/1", entry.Detail);
        Assert.Equal(1, entry.Unread);
        Assert.Equal(AppVersion.Display, entry.MausVersion);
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

    /// <summary>Un contrôle non lu ne coûte aucun point, et une version de MAUS peut ajouter un contrôle : la tendance ne parle que du PC.</summary>
    [Fact]
    public void The_trend_compares_only_audits_of_the_same_version_with_as_many_unread_controls()
    {
        BenchmarkEntry At(double score, int day, int? unread, string? version) => new(ScoreTrends.HealthKind, score, true, Day.AddDays(day), Unread: unread, MausVersion: version);
        string Date(int day) => Day.AddDays(day).LocalDateTime.ToString("d", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        const string NewVersion = "MAUS a changé de version : la comparaison repart de cet audit.";
        const string OtherUnread = "Pas de comparaison : le nombre de contrôles non lus a changé.";

        Assert.Equal($"En hausse de 6 points depuis le {Date(0)}.", ScoreTrends.DescribeHealth([At(80, 0, 2, "1"), At(86, 1, 2, "1")]));
        Assert.Equal(OtherUnread, ScoreTrends.DescribeHealth([At(80, 0, 0, "1"), At(84, 1, 1, "1")]));
        Assert.Equal(NewVersion, ScoreTrends.DescribeHealth([At(80, 0, 0, "1"), At(76, 1, 0, "2")]));

        // Un score noté avant que MAUS ne garde sa version compte comme une autre version.
        Assert.Equal(NewVersion, ScoreTrends.DescribeHealth([At(80, 0, null, null), At(76, 1, 0, "2")]));
        Assert.Equal($"En baisse de 4 points depuis le {Date(0)}.", ScoreTrends.DescribeHealth([At(80, 0, null, null), At(76, 1, null, null)]));

        // Série mélangée : la plus ancienne entrée comparable sert de départ, les autres ne comptent pas.
        Assert.Equal($"En hausse de 2 points depuis le {Date(2)}.", ScoreTrends.DescribeHealth([At(60, 0, null, null), At(70, 1, 1, "2"), At(80, 2, 0, "2"), At(90, 3, 1, "2"), At(82, 4, 0, "2")]));
        Assert.Equal($"Score stable depuis le {Date(1)} (2 audits).", ScoreTrends.DescribeHealth([At(60, 0, 0, "1"), At(80, 1, 0, "2"), At(90, 2, 3, "2"), At(80, 3, 0, "2")]));

        // La courbe, elle, garde tous les scores.
        Assert.Equal([80.0, 76.0], ScoreTrends.Series([At(80, 0, 0, "1"), At(76, 1, 4, "2")], ScoreTrends.HealthKind).Select(e => e.Score));
    }

    /// <summary>La courbe de l'audit de la semaine suit la même règle que celle de l'accueil.</summary>
    [Fact]
    public void The_weekly_curve_compares_only_audits_of_the_same_version_with_as_many_unread_controls()
    {
        BenchmarkEntry At(double score, int week, int? unread, string? version) => new(ScoreTrends.WeeklyHealthKind, score, true, Day.AddDays(7 * week), Unread: unread, MausVersion: version);

        Assert.EndsWith(". MAUS a changé de version : la comparaison repart de cet audit.", ScoreTrends.Describe([At(85, 0, 0, "1"), At(81, 1, 0, "2")]), StringComparison.Ordinal);
        Assert.EndsWith(". Pas de comparaison : le nombre de contrôles non lus a changé.", ScoreTrends.Describe([At(85, 0, 0, "1"), At(89, 1, 1, "1")]), StringComparison.Ordinal);

        var text = ScoreTrends.Describe([At(60, 0, null, null), At(70, 1, 1, "2"), At(80, 2, 0, "2"), At(90, 3, 1, "2"), At(82, 4, 0, "2")]);
        Assert.Contains("80 → 82", text, StringComparison.Ordinal);
        Assert.EndsWith("(+2 points)", text, StringComparison.Ordinal);
    }

    /// <summary>Un historique écrit avant ces deux nombres se lit sans erreur, et ce qui est noté maintenant se relit entier.</summary>
    [Fact]
    public void An_older_score_history_is_still_read()
    {
        var folder = Directory.CreateTempSubdirectory("maus-trends-").FullName;
        try
        {
            var path = Path.Combine(folder, "health-history.json");
            File.WriteAllText(path, $$"""[{"Kind":"{{ScoreTrends.HealthKind}}","Score":80,"Stable":true,"At":"2026-09-20T12:00:00+00:00","Detail":"0/1/2","Duration":null,"OnBattery":null}]""");
            var history = new BenchmarkHistory(path);
            history.Add(new BenchmarkEntry(ScoreTrends.HealthKind, 85, true, Day.AddDays(1), "0/1/1", Unread: 3, MausVersion: "2"));

            var read = history.Load();

            Assert.Equal([(80.0, null, null), (85.0, (int?)3, "2")], read.Select(e => (e.Score, e.Unread, e.MausVersion)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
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

    private static BenchmarkEntry Wear(double value, int day, string? item, string label) =>
        new("measure:M11.disk-0-nvme:wear", value, true, Day.AddDays(day), label, Item: item);

    [Fact]
    public void A_replaced_disk_starts_its_own_curve()
    {
        BenchmarkEntry[] entries = [Wear(39, 0, "SSD A", "Santé : SSD A"), Wear(40, 1, "SSD A", "Santé : SSD A"), Wear(0, 2, "SSD B", "Santé : SSD B"), Wear(1, 30, "SSD B", "Santé : SSD B")];
        var kind = entries[0].Kind;

        Assert.Equal([0.0, 1.0], ScoreTrends.Series(entries, kind).Select(e => e.Score));
        Assert.DoesNotContain("40", ScoreTrends.Describe(ScoreTrends.Series(entries, kind)), StringComparison.Ordinal);

        // Le texte entier : une phrase finie, puis la note, avec une seule mesure du nouveau disque comme avec deux.
        const string note = " D'autres mesures portent sur une autre pièce : elles ne sont ni montrées ni comparées.";
        var since = entries[2].At.LocalDateTime.ToString("d", Maus.Core.Localization.Texts.Culture);
        Assert.Equal($"0 % le {since}." + note, ScoreTrends.DescribeCurve(entries[..3], kind));
        Assert.EndsWith("(+1 point)." + note, ScoreTrends.DescribeCurve(entries, kind), StringComparison.Ordinal);
        var steady = ScoreTrends.DescribeCurve([.. entries[..3], Wear(0, 30, "SSD B", "Santé : SSD B")], kind);
        Assert.EndsWith($"Aucun changement depuis le {since}." + note, steady, StringComparison.Ordinal);
        Assert.False(BenchmarkHistory.AreComparable(entries[1], entries[2]));

        // Le numéro revient au premier disque : sa courbe reprend où elle en était.
        Assert.Equal([39.0, 40.0, 41.0], ScoreTrends.Series([.. entries, Wear(41, 31, "SSD A", "Santé : SSD A")], kind).Select(e => e.Score));
        Assert.Equal(ScoreTrends.Describe(entries[..2]), ScoreTrends.DescribeCurve(entries[..2], kind));
        Assert.Equal("Pas encore de résultat.", ScoreTrends.DescribeCurve([], kind));
    }

    [Fact]
    public void A_measure_kept_without_a_name_is_judged_on_its_label()
    {
        // Même disque, noté dans une autre langue avant que MAUS ne garde son nom : la courbe continue.
        Assert.Equal(2, ScoreTrends.Series([Wear(3, 0, null, "Health: SSD A (wear)"), Wear(4, 9, "SSD A", "Santé : SSD A (usure)")], Wear(0, 0, null, "").Kind).Count);

        // Un autre disque, d'après le libellé.
        Assert.Single(ScoreTrends.Series([Wear(40, 0, null, "Santé : SSD A (usure)"), Wear(0, 9, "SSD B", "Santé : SSD B (usure)")], Wear(0, 0, null, "").Kind));

        // Aucun nom nulle part, ou nom que Windows ne donne plus : rien ne les sépare.
        Assert.Equal(2, ScoreTrends.Series([Wear(3, 0, null, "Santé : SSD A"), Wear(4, 9, null, "Santé : sans nom")], Wear(0, 0, null, "").Kind).Count);
        Assert.Equal(2, ScoreTrends.Series([Wear(3, 0, "SSD A", "Santé : SSD A"), Wear(4, 9, null, "Santé : sans nom")], Wear(0, 0, null, "").Kind).Count);

    }

    private static BenchmarkEntry Card(double celsius, int day, string? name) =>
        MeasureHistory.Peak("gpu", "Carte graphique : température maximale", celsius, Day.AddDays(day), name);

    /// <summary>Courbes des cartes graphiques : libellé, puis températures.</summary>
    private static List<string> Curves(params BenchmarkEntry[] entries)
    {
        var cards = MeasureHistory.PerCard(entries);
        return ScoreTrends.Kinds(cards).Select(kind =>
        {
            Assert.Equal("°C", ScoreTrends.Unit(kind));
            Assert.DoesNotContain("autre pièce", ScoreTrends.DescribeCurve(cards, kind), StringComparison.Ordinal);
            return MeasureHistory.Label(cards.Last(e => e.Kind == kind)) + " = " + string.Join(' ', ScoreTrends.Series(cards, kind).Select(e => e.Score));
        }).ToList();
    }

    [Fact]
    public void Two_cards_keep_their_own_curve_whichever_is_the_hottest()
    {
        const string label = "Carte graphique : température maximale";

        Assert.Equal([label + " · Carte A = 70 60 75", label + " · Carte B = 50 65 55"],
            Curves(Card(70, 0, "Carte A"), Card(50, 0, "Carte B"), Card(60, 1, "Carte A"), Card(65, 1, "Carte B"), Card(75, 2, "Carte A"), Card(55, 2, "Carte B")));

        // Notées sans nom : elles suivent la première carte nommée, même remplacée plus tard.
        Assert.Equal([label + " · Carte A = 70 72", label + " · Carte B = 60"], Curves(Card(70, 0, null), Card(72, 1, "Carte A"), Card(60, 2, "Carte B")));

        // Deux cartes nommées le même jour : rien ne dit laquelle les anciennes mesures concernent.
        Assert.Equal([label + " = 70 71", label + " · Carte A = 72", label + " · Carte B = 40"],
            Curves(Card(70, 0, null), Card(71, 1, null), Card(72, 2, "Carte A"), Card(40, 2, "Carte B")));
        Assert.Equal([label + " = 70 71"], Curves(Card(70, 0, null), Card(71, 1, null)));
    }

    [Fact]
    public void A_curve_names_its_piece_once()
    {
        Assert.Equal("Santé : SSD A (usure)", MeasureHistory.Label(Wear(1, 0, "SSD A", "Santé : SSD A (usure)")));
        Assert.Equal("Processeur : température maximale", MeasureHistory.Label(MeasureHistory.Peak("cpu", "Processeur : température maximale", 80, Day)));
    }

    [Fact]
    public async Task A_disk_name_that_does_not_come_in_time_is_left_out()
    {
        Assert.Equal("SSD A", await MeasureHistory.WithinAsync(Task.FromResult<string?>("SSD A"), TimeSpan.FromSeconds(30)));
        Assert.Null(await MeasureHistory.WithinAsync(new TaskCompletionSource<string?>().Task, TimeSpan.FromMilliseconds(20)));
    }

    [Fact]
    public void Disk_speeds_of_different_test_sizes_or_disks_are_not_compared()
    {
        BenchmarkEntry Speed(double score, int day, long? gigabytes, string? disk = "SSD A") =>
            new(ScoreTrends.DiskKind(@"C:\"), score, true, Day.AddDays(day), @"C:\", Item: disk, TestBytes: gigabytes << 30);

        var sizes = ScoreTrends.Describe([Speed(3000, 0, 1), Speed(1000, 1, 4)]);
        Assert.DoesNotContain("→", sizes, StringComparison.Ordinal);
        Assert.Contains("n'ont pas la même taille", sizes, StringComparison.Ordinal);
        Assert.Contains("3000 → 3100", ScoreTrends.Describe([Speed(3000, 0, 1), Speed(1000, 1, 4), Speed(3100, 2, 1)]), StringComparison.Ordinal);
        Assert.Contains("→", ScoreTrends.Describe([Speed(3000, 0, null, null), Speed(3100, 1, 1)]), StringComparison.Ordinal);
        Assert.Single(ScoreTrends.Series([Speed(500, 0, 1), Speed(3000, 1, 1, "SSD B")], ScoreTrends.DiskKind(@"C:\")));
        Assert.Equal("4 Go", ScoreTrends.Conditions(Speed(1, 0, 4)));
    }

    [Fact]
    public void The_disk_behind_a_letter_is_named_when_windows_says_it()
    {
        var cim = new FakeCim()
            .Answer(HardwareHealthModule.PartitionQuery, CimScopes.Storage, Row(("DiskNumber", 0u), ("DriveLetter", 'C')), Row(("DiskNumber", 1u), ("DriveLetter", 'D')), Row(("DiskNumber", 7u), ("DriveLetter", 'E')))
            .Answer(HardwareHealthModule.DiskQuery, CimScopes.Storage, Row(("DeviceId", "0"), ("FriendlyName", "SSD A ")), Row(("DeviceId", "1"), ("FriendlyName", " ")));

        Assert.Equal("SSD A", MeasureHistory.DiskOf(@"C:\", cim));
        Assert.Null(MeasureHistory.DiskOf(@"D:\", cim));
        Assert.Null(MeasureHistory.DiskOf(@"E:\", cim));
        Assert.Null(MeasureHistory.DiskOf(@"F:\", cim));
        Assert.Null(MeasureHistory.DiskOf(@"C:\", new FakeCim()));

        static Dictionary<string, object?> Row(params (string Name, object? Value)[] values) => values.ToDictionary(v => v.Name, v => v.Value);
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
