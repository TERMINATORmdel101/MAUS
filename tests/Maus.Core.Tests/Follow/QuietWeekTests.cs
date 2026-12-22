using Maus.Core.Engine.Broker;
using Maus.Core.Follow;
using Maus.Core.Reporting;

namespace Maus.Core.Tests.Follow;

public class QuietWeekTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly ScheduleState On = new(DayOfWeek.Monday, "maus");

    private static SnapshotFinding Finding(string id, FindingStatus status = FindingStatus.Ok, bool wanted = false) =>
        new(id, "M01", "Titre " + id, status, Acknowledged: wanted);

    /// <summary>Audit de la semaine, <paramref name="daysAgo"/> jours avant maintenant.</summary>
    private static AuditSnapshot Audit(int daysAgo, bool elevated, params SnapshotFinding[] findings) =>
        new(Now.AddDays(-daysAgo), "26200", elevated ? 80 : AuditSnapshot.NoScore, findings, Weekly: true, MausVersion: "0.8.6");

    private static AuditSnapshot Weekly(int daysAgo, params SnapshotFinding[] findings) => Audit(daysAgo, false, findings);

    [Fact]
    public void Disabled_says_so_even_with_old_summaries()
    {
        var summary = QuietWeek.Build([Weekly(30, Finding("a"))], null, new ScheduleState(null, null), Now);

        Assert.Equal(QuietWeekState.Off, summary.State);
        Assert.False(summary.ShowsAudits);
    }

    [Fact]
    public void Enabled_with_nothing_kept_says_what_will_fill_the_card()
    {
        var summary = QuietWeek.Build([], Now.AddDays(-3), On, Now);

        Assert.Equal(QuietWeekState.Waiting, summary.State);
        Assert.False(summary.ShowsAudits);
    }

    [Fact]
    public void An_unread_task_claims_nothing_without_a_summary_but_keeps_what_is_kept()
    {
        Assert.Equal(QuietWeekState.Unread, QuietWeek.Build([], null, null, Now).State);
        Assert.Equal(QuietWeekState.Quiet, QuietWeek.Build([Weekly(14, Finding("a")), Weekly(7, Finding("a"))], null, null, Now).State);
    }

    [Fact]
    public void The_task_of_another_account_is_named_as_such()
    {
        var summary = QuietWeek.Build([Weekly(7, Finding("a"))], null, new ScheduleState(DayOfWeek.Friday, "maus", OfAnotherAccount: true), Now);

        Assert.Equal(QuietWeekState.OtherAccount, summary.State);
    }

    [Fact]
    public void Nothing_new_is_counted_since_the_visit_and_limited_to_what_was_read()
    {
        var kept = new[] { Weekly(21, Finding("a")), Weekly(14, Finding("a")), Weekly(7, Finding("a")) };

        var summary = QuietWeek.Build(kept, Now.AddDays(-20), On, Now);

        Assert.Equal(QuietWeekState.Quiet, summary.State);
        Assert.Equal(2, summary.Audits);
        Assert.Contains("2 audits depuis votre dernière visite, rien de nouveau sur ce qu'ils ont pu lire", summary.Headline, StringComparison.Ordinal);
    }

    [Fact]
    public void A_complete_audit_does_not_add_the_limit()
    {
        var kept = new[] { Audit(14, true, Finding("a")), Audit(7, true, Finding("a")) };

        Assert.DoesNotContain("pu lire", QuietWeek.Build(kept, Now.AddDays(-10), On, Now).Headline, StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_finding_is_dated_and_a_worse_one_named()
    {
        var kept = new[]
        {
            Weekly(21, Finding("a"), Finding("b")),
            Weekly(14, Finding("a", FindingStatus.Problem), Finding("b")),
            Weekly(7, Finding("a", FindingStatus.Problem), Finding("b"), Finding("c", FindingStatus.Warning)),
        };

        var summary = QuietWeek.Build(kept, Now.AddDays(-20), On, Now);

        Assert.Equal(QuietWeekState.News, summary.State);
        Assert.Contains("2 constats nouveaux ou aggravés", summary.Headline, StringComparison.Ordinal);
        Assert.Equal(["Titre a", "Titre c"], summary.Points.Select(p => p.Title));
        Assert.True(summary.Points[0].Worse);
        Assert.False(summary.Points[1].Worse);
        Assert.Equal(Now.AddDays(-7), summary.Points[1].At);
    }

    /// <summary>0.8.7.1 : un verdict aggravé quand MAUS a changé de version n'est pas une alerte sur le PC ; il est dit à part.</summary>
    [Fact]
    public void A_verdict_changed_with_a_new_maus_is_set_aside_not_counted()
    {
        var kept = new[]
        {
            Weekly(14, Finding("a"), Finding("b")),
            Weekly(7, Finding("a", FindingStatus.Warning), Finding("b")) with { MausVersion = "0.8.7.1" },
            Weekly(1, Finding("a", FindingStatus.Warning), Finding("b", FindingStatus.Problem)) with { MausVersion = "0.8.7.1" },
        };

        var summary = QuietWeek.Build(kept, Now.AddDays(-20), On, Now);

        Assert.Equal(["Titre b"], summary.Points.Select(p => p.Title));
        Assert.Contains("1 constat nouveau ou aggravé", summary.Headline, StringComparison.Ordinal);
        Assert.Contains(summary.Notes, n => n.Contains("en même temps que la version de MAUS", StringComparison.Ordinal) && n.Contains("Titre a", StringComparison.Ordinal));

        var onlyMaus = QuietWeek.Build(kept[..2], Now.AddDays(-20), On, Now);
        Assert.Equal(QuietWeekState.Quiet, onlyMaus.State);
        Assert.Empty(onlyMaus.Points);
    }

    [Fact]
    public void What_came_and_went_between_two_visits_is_still_told_once()
    {
        var kept = new[]
        {
            Weekly(21, Finding("a")),
            Weekly(14, Finding("a"), Finding("c", FindingStatus.Warning)),
            Weekly(7, Finding("a")),
        };

        Assert.Single(QuietWeek.Build(kept, Now.AddDays(-20), On, Now).Points);
    }

    [Fact]
    public void A_finding_marked_wanted_and_an_unread_one_are_not_news()
    {
        var kept = new[]
        {
            Weekly(14, Finding("a"), Finding("b", FindingStatus.Unknown)),
            Weekly(7, Finding("a"), Finding("b", FindingStatus.Problem), Finding("c", FindingStatus.Warning, wanted: true)),
        };

        Assert.Equal(QuietWeekState.Quiet, QuietWeek.Build(kept, Now.AddDays(-10), On, Now).State);
    }

    [Fact]
    public void Audits_with_and_without_rights_are_not_compared()
    {
        var kept = new[]
        {
            Audit(14, true, Finding("a"), Finding("admin", FindingStatus.Problem)),
            Audit(7, false, Finding("a")),
            Audit(3, true, Finding("a"), Finding("admin", FindingStatus.Problem)),
        };

        // Le sans-droits du milieu lit moins : il ne fait ni disparaître puis réapparaître « admin », ni une fausse nouveauté.
        Assert.Equal(QuietWeekState.Quiet, QuietWeek.Build(kept, Now.AddDays(-10), On, Now).State);
    }

    [Fact]
    public void A_lone_audit_cannot_say_nothing_new()
    {
        var summary = QuietWeek.Build([Weekly(7, Finding("a", FindingStatus.Problem))], Now.AddDays(-20), On, Now);

        Assert.Equal(QuietWeekState.NotComparable, summary.State);
        Assert.DoesNotContain("rien de nouveau", summary.Headline, StringComparison.Ordinal);
    }

    [Fact]
    public void No_audit_since_the_visit_is_said_with_the_dates()
    {
        var summary = QuietWeek.Build([Weekly(30, Finding("a"))], Now.AddDays(-3), On, Now);

        Assert.Equal(QuietWeekState.NoneSince, summary.State);
        Assert.True(summary.ShowsAudits);
    }

    [Fact]
    public void An_audit_cut_short_since_the_visit_is_said_instead_of_no_audit()
    {
        var kept = new[] { Weekly(30, Finding("a")) };

        var unfinished = QuietWeek.Build(kept, Now.AddDays(-10), On, Now, [new(Now.AddDays(-3), ["Réparation"])]);
        Assert.Equal(QuietWeekState.Incomplete, unfinished.State);
        Assert.DoesNotContain("Aucun audit", unfinished.Headline, StringComparison.Ordinal);
        Assert.Contains("n'est pas allé au bout", unfinished.Headline, StringComparison.Ordinal);
        Assert.Contains("1 module n'a pas pu être vérifié : Réparation", unfinished.Headline, StringComparison.Ordinal);

        var interrupted = QuietWeek.Build([], null, On, Now, [new(Now.AddDays(-9)), new(Now.AddDays(-2))]);
        Assert.Equal(QuietWeekState.Incomplete, interrupted.State);
        Assert.Contains("2 audits de la semaine ne sont pas allés au bout", interrupted.Headline, StringComparison.Ordinal);

        // Déjà dit à la visite précédente, à une date à venir, ou commencé à l'instant (il tourne peut-être encore).
        Assert.Equal(QuietWeekState.NoneSince, QuietWeek.Build(kept, Now.AddDays(-3), On, Now, [new(Now.AddDays(-4), ["Réparation"]), new(Now.AddDays(1), ["Réparation"]), new(Now.AddMinutes(-5))]).State);
    }

    /// <summary>Rien n'en est dit tant qu'il peut encore tourner : la visite faite à ce moment-là ne compte pas comme l'ayant dit.</summary>
    [Fact]
    public void An_audit_still_running_at_a_visit_is_said_at_the_next_one()
    {
        var kept = new[] { Weekly(30, Finding("a")) };
        var start = Now.AddDays(-1);
        var visit = start.AddMinutes(15);
        WeeklyAttempt cut = new(start);
        WeeklyAttempt partial = new(start, ["Réparation"], start.AddMinutes(20));

        Assert.Equal(QuietWeekState.NoneSince, QuietWeek.Build(kept, start.AddDays(-3), On, visit, [cut]).State);
        Assert.Equal(QuietWeekState.Incomplete, QuietWeek.Build(kept, visit, On, Now, [cut]).State);
        Assert.Equal(QuietWeekState.Incomplete, QuietWeek.Build(kept, visit, On, Now, [partial]).State);

        // Une fois dit, il n'est pas répété à la visite suivante.
        Assert.Equal(QuietWeekState.NoneSince, QuietWeek.Build(kept, start.AddMinutes(31), On, Now, [cut]).State);
        Assert.Equal(QuietWeekState.NoneSince, QuietWeek.Build(kept, start.AddMinutes(21), On, Now, [partial]).State);
    }

    /// <summary>Compté à part : il ne change ni le nombre d'audits comparés, ni la comparaison.</summary>
    [Fact]
    public void An_unfinished_audit_never_enters_the_comparison()
    {
        var kept = new[] { Weekly(14, Finding("a")), Weekly(7, Finding("a", FindingStatus.Problem)) };
        var without = QuietWeek.Build(kept, Now.AddDays(-20), On, Now);

        var with = QuietWeek.Build(kept, Now.AddDays(-20), On, Now, [new(Now.AddDays(-10), ["Réparation"])]);

        Assert.Equal(without.Headline, with.Headline);
        Assert.Equal(without.Points, with.Points);
        Assert.Contains(with.Notes, n => n.Contains("n'est pas allé au bout", StringComparison.Ordinal));
        Assert.Contains(QuietWeek.Build(kept[1..], Now.AddDays(-20), On, Now, [new(Now.AddDays(-10), ["Réparation"])]).Notes, n => n.Contains("n'est pas allé au bout", StringComparison.Ordinal));
    }

    [Fact]
    public void A_task_that_no_longer_runs_is_said_with_what_to_do()
    {
        var kept = new[] { Weekly(14, Finding("a")), Weekly(7, Finding("a")) };
        foreach (var (state, expected) in new[] { (On with { Disabled = true }, "désactivé dans le Planificateur"), (On with { ProgramMissing = true }, "introuvable") })
        {
            var empty = QuietWeek.Build([], null, state, Now);
            Assert.Equal(QuietWeekState.Stopped, empty.State);
            Assert.Contains(expected, empty.Headline, StringComparison.Ordinal);
            Assert.Contains("« Désactivé »", empty.Headline, StringComparison.Ordinal);

            // Les résumés gardés restent montrés, avec la raison.
            Assert.Contains(QuietWeek.Build(kept, null, state, Now).Notes, n => n.Contains(expected, StringComparison.Ordinal));
            Assert.Contains(QuietWeek.Build(kept, Now.AddDays(-3), state, Now).Notes, n => n.Contains(expected, StringComparison.Ordinal));
        }

        Assert.Null(QuietWeek.StoppedText(On));
        Assert.Null(QuietWeek.StoppedText(null));
        Assert.Null(QuietWeek.StoppedText(new ScheduleState(null, null, Disabled: true)));
    }

    [Fact]
    public void A_long_absence_says_at_least_and_where_the_comparison_starts()
    {
        var kept = Enumerable.Range(1, AuditSnapshotStore.KeepWeekly).Select(w => Weekly(w * 7, Finding("a"))).ToArray();

        var summary = QuietWeek.Build(kept, Now.AddDays(-(AuditSnapshotStore.KeepWeekly * 7) - 1), On, Now);

        Assert.Contains($"Au moins {AuditSnapshotStore.KeepWeekly} audits", summary.Headline, StringComparison.Ordinal);
        Assert.Contains(summary.Notes, n => n.Contains("le plus ancien gardé", StringComparison.Ordinal));
    }

    /// <summary>Quatre audits gardés, tous après la visite : un fichier d'une version qui n'en gardait que quatre ne dit pas s'il y en a eu d'autres.</summary>
    [Theory]
    [InlineData(3, "3 audits depuis")]
    [InlineData(4, "Au moins 4 audits")]
    [InlineData(5, "Au moins 5 audits")]
    public void Four_kept_audits_after_a_long_absence_are_a_minimum(int audits, string expected)
    {
        var kept = Enumerable.Range(1, audits).Select(w => Weekly(w * 7, Finding("a"))).ToArray();

        Assert.StartsWith(expected, QuietWeek.Build(kept, Now.AddDays(-90), On, Now).Headline, StringComparison.Ordinal);

        // Un audit gardé d'avant la visite : le compte est exact.
        Assert.StartsWith($"{audits} audits depuis", QuietWeek.Build([Weekly(95, Finding("a")), .. kept], Now.AddDays(-90), On, Now).Headline, StringComparison.Ordinal);
    }

    [Fact]
    public void A_first_visit_counts_what_is_kept_without_inventing_a_visit()
    {
        var summary = QuietWeek.Build([Weekly(14, Finding("a")), Weekly(7, Finding("a"))], null, On, Now);

        Assert.Contains("2 audits de la semaine gardés", summary.Headline, StringComparison.Ordinal);
    }

    [Fact]
    public void Dates_in_the_future_and_manual_audits_are_ignored()
    {
        var manual = new AuditSnapshot(Now.AddDays(-5), "26200", 50, [Finding("z", FindingStatus.Problem)]);

        var summary = QuietWeek.Build([Weekly(14, Finding("a")), manual, Weekly(7, Finding("a")), Weekly(-30, Finding("x", FindingStatus.Problem))], Now.AddDays(40), On, Now);

        Assert.Equal(QuietWeekState.Quiet, summary.State);
        Assert.Equal(2, summary.Audits);
    }

    [Fact]
    public void An_audit_with_a_module_not_checked_neither_counts_nor_breaks_the_comparison()
    {
        var partial = Weekly(7) with { IsPartial = true };

        // Le constat aggravé d'un audit complet à l'autre se voit, même si l'audit entre les deux n'a pas lu son module.
        var summary = QuietWeek.Build([Weekly(14, Finding("a")), partial, Weekly(1, Finding("a", FindingStatus.Problem))], null, On, Now);
        Assert.Equal(QuietWeekState.News, summary.State);
        Assert.Equal(2, summary.Audits);

        Assert.Equal(QuietWeekState.Waiting, QuietWeek.Build([partial], null, On, Now).State);
    }

    [Fact]
    public void A_damaged_file_shows_nothing_false()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("maus-quiet-").FullName, "snapshots.json");
        File.WriteAllText(path, "{ abîmé");

        var summary = QuietWeek.Build(new AuditSnapshotStore(path).Load(), Now.AddDays(-3), On, Now);

        Assert.Equal(QuietWeekState.Waiting, summary.State);
    }

    [Fact]
    public void A_long_list_is_cut_and_the_rest_is_counted()
    {
        var many = Enumerable.Range(0, QuietWeekSummary.ShownPoints + 3).Select(i => Finding("n" + i, FindingStatus.Warning)).ToArray();

        var summary = QuietWeek.Build([Weekly(14, Finding("a")), Weekly(7, [Finding("a"), .. many])], Now.AddDays(-10), On, Now);

        Assert.Equal(QuietWeekSummary.ShownPoints, summary.Points.Count);
        Assert.Contains(summary.Notes, n => n.Contains("Et 3", StringComparison.Ordinal));
        Assert.Contains($"{many.Length} constats", summary.Headline, StringComparison.Ordinal);
    }
}
