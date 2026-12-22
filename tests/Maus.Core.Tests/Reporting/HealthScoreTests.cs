using Maus.Core.Reporting;

namespace Maus.Core.Tests.Reporting;

public class HealthScoreTests
{
    private static ModuleResult Module(string id, params FindingStatus[] statuses) =>
        new(id, id, statuses.Select((s, i) => new Finding { Id = $"{id}.{i}", Title = "t", Status = s, Explanation = "e" }).ToList(), TimeSpan.Zero);

    private static Finding Costly(string id, FindingStatus status, Severity severity) =>
        new() { Id = id, Title = id, Status = status, Severity = severity, Explanation = "e" };

    [Fact]
    public void Points_depend_on_the_gravity_and_the_score_drops_ever_more_slowly()
    {
        Assert.Equal(100, HealthScore.Compute([Module("M06", FindingStatus.Ok, FindingStatus.Info, FindingStatus.Unknown)]));

        // Un point à surveiller de gravité moyenne : 4 points, 100 × e^-0,04 = 96.
        Assert.Equal(96, HealthScore.Compute([Module("M13", FindingStatus.Warning)]));

        // Cinquante optimisations ne retirent que 10 points en tout : 100 × e^-0,1 = 90.
        Assert.Equal(90, HealthScore.Compute([Module("M06", Enumerable.Repeat(FindingStatus.Improvable, 50).ToArray())]));

        // Dix problèmes importants : 100 points, 100 × e^-1 = 37 (l'ancien barème tombait à 0).
        Assert.Equal(37, HealthScore.Compute([Module("M01", Enumerable.Repeat(FindingStatus.Problem, 10).ToArray())]));
    }

    [Fact]
    public void Unread_controls_are_named_even_when_the_score_says_excellent()
    {
        // WMI ou journal illisible avec les droits : aucun point retiré, « excellent », mais pas sans le dire.
        var results = new[] { Module("M11", FindingStatus.Ok, FindingStatus.Unknown, FindingStatus.Unknown) };

        Assert.Equal(100, HealthScore.Compute(results));
        Assert.Equal("2 contrôles non lus ne comptent pas dans ce score.", HealthScore.UnknownNote(results));
        Assert.Equal("1 contrôle non lu ne compte pas dans ce score.", HealthScore.UnknownNote([Module("M11", FindingStatus.Unknown)]));
        Assert.Null(HealthScore.UnknownNote([Module("M11", FindingStatus.Ok, FindingStatus.Info)]));
    }

    [Fact]
    public void Worst_gravity_caps_the_score_so_a_serious_problem_is_never_called_good()
    {
        // Un seul problème important : 100 × e^-0,1 = 90, plafonné à 74 (« à améliorer »).
        var high = HealthScore.Explain([new ModuleResult("M13", "M13", [Costly("M13.a", FindingStatus.Problem, Severity.High)], TimeSpan.Zero)]);
        Assert.Equal(74, high.Score);
        Assert.Equal(HealthScore.HighCap, high.Cap);
        Assert.Equal(90, HealthScore.Uncapped(high.Points));

        // Un constat critique : plafonné à 49 (« à corriger en priorité »).
        var critical = HealthScore.Explain([new ModuleResult("M11", "M11", [Costly("M11.a", FindingStatus.Problem, Severity.Critical)], TimeSpan.Zero)]);
        Assert.Equal(49, critical.Score);
        Assert.Equal("à corriger en priorité", HealthScore.Describe(critical.Score));

        // Plafond non atteint : pas de mention de plafond.
        Assert.Null(HealthScore.Explain([Module("M01", Enumerable.Repeat(FindingStatus.Problem, 10).ToArray())]).Cap);
    }

    [Fact]
    public void Declared_gravity_wins_over_the_colour_and_ok_findings_cost_nothing()
    {
        Assert.Equal(Severity.Critical, HealthScore.GravityOf(Costly("a", FindingStatus.Problem, Severity.Critical)));
        Assert.Equal(Severity.High, HealthScore.GravityOf(Costly("b", FindingStatus.Problem, Severity.Info)));
        Assert.Equal(Severity.Medium, HealthScore.GravityOf(Costly("c", FindingStatus.Warning, Severity.Info)));
        Assert.Equal(Severity.Low, HealthScore.GravityOf(Costly("d", FindingStatus.Improvable, Severity.Info)));
        Assert.Equal(Severity.Info, HealthScore.GravityOf(Costly("e", FindingStatus.Ok, Severity.High)));
        Assert.Equal(Severity.Info, HealthScore.GravityOf(Costly("f", FindingStatus.Unknown, Severity.Critical)));
    }

    [Fact]
    public void Owner_pc_of_29_09_gets_a_fair_score_and_secure_boot_counts_once()
    {
        // Audit du PC du porteur le 29/09/2026 : 3 problèmes importants, 8 points à surveiller (dont Secure Boot vu par
        // les modules 1 et 8), 17 optimisations. Ancien barème : 0/100.
        var findings = new List<Finding>
        {
            Costly("M13.cpu-mitigations", FindingStatus.Problem, Severity.High),
            Costly("M13.driver-blocklist", FindingStatus.Problem, Severity.High),
            Costly("M01.defender-tamper", FindingStatus.Problem, Severity.High),
            Costly("M01.secure-boot", FindingStatus.Warning, Severity.Medium),
            Costly("M08.secure-boot", FindingStatus.Warning, Severity.Medium),
        };
        findings.AddRange(Enumerable.Range(0, 6).Select(i => Costly($"M02.w{i}", FindingStatus.Warning, Severity.Medium)));
        findings.AddRange(Enumerable.Range(0, 17).Select(i => Costly($"M04.o{i}", FindingStatus.Improvable, Severity.Low)));

        var score = HealthScore.Explain([new ModuleResult("M00", "tous", findings, TimeSpan.Zero)]);

        // 3 × 10 + 7 × 4 + 10 (optimisations plafonnées) = 68 points ; 100 × e^-0,68 = 51.
        Assert.Equal(68, score.Points);
        Assert.Equal(51, score.Score);
        Assert.Equal(1, score.Lines.Count(l => l.FindingId.EndsWith(".secure-boot", StringComparison.Ordinal)));
        Assert.Equal(17, score.OptimisationCount);
        Assert.Equal(10, score.OptimisationPoints);
        Assert.Equal("M01.defender-tamper", score.Lines[0].FindingId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Of_two_findings_on_one_subject_only_the_gravest_counts_whatever_the_order(bool reversed)
    {
        Finding[] findings =
        [
            Costly("M01.secure-boot", FindingStatus.Warning, Severity.Medium),
            Costly("M08.secure-boot", FindingStatus.Problem, Severity.High),
        ];
        if (reversed)
        {
            Array.Reverse(findings);
        }

        var score = HealthScore.Explain([new ModuleResult("M00", "tous", findings, TimeSpan.Zero)]);

        Assert.Equal(Severity.High, Assert.Single(score.Lines).Gravity);
        Assert.Equal(74, score.Cap);
    }

    [Fact]
    public void Families_follow_the_letters_of_maus()
    {
        var summaries = HealthScore.Summaries([Module("M01", FindingStatus.Problem), Module("M06", FindingStatus.Improvable), Module("M13", FindingStatus.Warning), Module("M03", FindingStatus.Ok)]);

        Assert.Equal(["M", "A", "U", "S"], summaries.Select(s => s.Letter));
        Assert.Equal(1, summaries.Single(s => s.Letter == "A").Problems);
        Assert.Equal(1, summaries.Single(s => s.Letter == "M").Improvements);
        Assert.Equal(1, summaries.Single(s => s.Letter == "S").Warnings);
        Assert.Equal(0, summaries.Single(s => s.Letter == "U").Problems);
    }

    [Theory]
    [InlineData(95, "excellent")]
    [InlineData(90, "excellent")]
    [InlineData(89, "bon")]
    [InlineData(78, "bon")]
    [InlineData(75, "bon")]
    [InlineData(74, "à améliorer")]
    [InlineData(60, "à améliorer")]
    [InlineData(50, "à améliorer")]
    [InlineData(49, "à corriger en priorité")]
    [InlineData(20, "à corriger en priorité")]
    public void Score_is_described_in_words(int score, string expected)
    {
        Assert.Equal(expected, HealthScore.Describe(score));
    }

    [Fact]
    public void Findings_on_the_same_subject_share_one_subject()
    {
        Assert.Equal("M01.secure-boot", HealthScore.SubjectOf("M01.secure-boot"));
        Assert.Equal("M01.secure-boot", HealthScore.SubjectOf("M08.secure-boot"));
        Assert.Equal("M08.ca2023-status", HealthScore.SubjectOf("M08.secure-boot-events"));
        Assert.Null(HealthScore.SubjectOf("M08.dbdefault"));
        Assert.Equal("M01.wu-services", HealthScore.SubjectOf("M03.update-services"));
        Assert.Equal("M02.disk-space", HealthScore.SubjectOf("M11.free-space"));
    }

    [Fact]
    public void A_finding_with_its_own_cause_counts_next_to_its_subject()
    {
        // Longue pause, et une stratégie que seul le Module 3 lit : deux causes, dans le score comme dans « À traiter ».
        var pause = Costly("M01.wu-pause", FindingStatus.Problem, Severity.High);
        var automatic = Costly("M03.automatic-updates", FindingStatus.Warning, Severity.Medium);
        ModuleResult[] results = [new("M01", "M01", [pause], TimeSpan.Zero), new("M03", "M03", [automatic with { HasOwnCause = true }], TimeSpan.Zero)];
        Assert.Equal(["M01.wu-pause", "M03.automatic-updates"], HealthScore.Explain(results).Lines.Select(l => l.FindingId));

        // Lever la pause ne lève pas la stratégie : le gain annoncé la compte encore.
        Assert.Equal(HealthScore.Compute([results[1]]) - HealthScore.Compute(results), Assert.Single(HealthScore.BestGains(results, f => f.Id == "M01.wu-pause")).Points);

        Assert.Equal("M01.wu-pause", Assert.Single(HealthScore.OncePerSubject([automatic, pause])).Id);
    }

    [Fact]
    public void Low_free_space_seen_by_two_modules_costs_points_once()
    {
        var score = HealthScore.Explain(
        [
            new ModuleResult("M02", "M02", [Costly("M02.disk-space", FindingStatus.Warning, Severity.Medium)], TimeSpan.Zero),
            new ModuleResult("M11", "M11", [Costly("M11.free-space", FindingStatus.Warning, Severity.Medium)], TimeSpan.Zero),
        ]);

        Assert.Equal(4, score.Points);
    }

    [Fact]
    public void Secure_boot_2023_certificates_read_three_times_cost_points_once()
    {
        // Firmware qui refuse les certificats : état, code d'erreur et journal disent la même chose. Les clés par défaut restent à part.
        var score = HealthScore.Explain([new ModuleResult("M08", "BIOS",
        [
            Costly("M08.ca2023-status", FindingStatus.Warning, Severity.Medium),
            Costly("M08.ca2023-error", FindingStatus.Warning, Severity.Medium),
            Costly("M08.secure-boot-events", FindingStatus.Warning, Severity.Medium),
            Costly("M08.dbdefault", FindingStatus.Warning, Severity.Medium),
        ], TimeSpan.Zero)]);

        Assert.Equal(8, score.Points);
        Assert.Single(score.Lines, l => l.FindingId is "M08.ca2023-status" or "M08.ca2023-error" or "M08.secure-boot-events");
        Assert.Single(score.Lines, l => l.FindingId == "M08.dbdefault");
    }
}
