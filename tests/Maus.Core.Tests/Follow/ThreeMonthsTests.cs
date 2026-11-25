using Maus.Core.Follow;
using Maus.Core.Reporting;

namespace Maus.Core.Tests.Follow;

/// <summary>Carte « MAUS a 3 mois » : ses dates, et un bilan qui ne dit que ce que l'historique permet de dire.</summary>
public sealed class ThreeMonthsTests
{
    private const string Version = "0.8.8";

    private static readonly DateTimeOffset Day = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static SnapshotFinding F(string id, FindingStatus status) => new(id, "M06", "Titre de " + id, status);

    private static AuditSnapshot Audit(int day, params SnapshotFinding[] findings) =>
        new(Day.AddDays(day), "26200.1000", 80, findings, MausVersion: Version, Tasks: [], Drivers: []);

    [Theory]
    [InlineData(2026, 12, 23, false)]
    [InlineData(2026, 12, 24, true)]
    [InlineData(2026, 12, 31, true)]
    [InlineData(2027, 1, 1, true)]
    [InlineData(2027, 1, 31, true)]
    [InlineData(2027, 2, 1, false)]
    [InlineData(2027, 12, 24, false)]
    [InlineData(2025, 12, 24, false)]
    public void The_card_shows_from_the_24th_of_december_to_the_31st_of_january_included(int year, int month, int day, bool due)
    {
        Assert.Equal(due, ThreeMonths.IsDue(new DateOnly(year, month, day), closed: false));
    }

    [Fact]
    public void A_closed_card_never_comes_back_even_within_the_dates()
    {
        Assert.False(ThreeMonths.IsDue(new DateOnly(2026, 12, 24), closed: true));
        Assert.False(ThreeMonths.IsDue(new DateOnly(2027, 1, 15), closed: true));
    }

    [Fact]
    public void Without_any_history_there_is_nothing_to_say_but_thanks()
    {
        var review = ThreeMonths.Review([], null);

        Assert.True(review.IsEmpty);
        Assert.Equal(0, review.AuditCount);
        Assert.Null(review.FirstAudit);
        Assert.Null(review.Resolved);
        Assert.False(review.OtherMausVersion);
        Assert.Equal(0, review.FixesInPlace);
    }

    [Fact]
    public void A_single_audit_gives_its_date_and_compares_nothing()
    {
        var only = Audit(0, F("M06.a", FindingStatus.Problem));

        var review = ThreeMonths.Review([only], null);

        Assert.False(review.IsEmpty);
        Assert.Equal(1, review.AuditCount);
        Assert.Equal(only.At, review.FirstAudit);
        Assert.Null(review.Resolved);
        Assert.False(review.OtherMausVersion);
    }

    [Fact]
    public void A_repaired_pc_counts_only_findings_that_no_longer_ask_for_anything()
    {
        var first = Audit(0,
            F("M06.fixed", FindingStatus.Problem),
            F("M06.gone", FindingStatus.Warning),
            F("M06.still", FindingStatus.Improvable),
            F("M06.better-not-solved", FindingStatus.Problem),
            F("M06.worse", FindingStatus.Ok),
            F("M06.info", FindingStatus.Improvable));
        var middle = Audit(5, F("M06.fixed", FindingStatus.Ok));
        var last = Audit(10,
            F("M06.fixed", FindingStatus.Ok),
            F("M06.still", FindingStatus.Improvable),
            F("M06.better-not-solved", FindingStatus.Warning),
            F("M06.worse", FindingStatus.Problem),
            F("M06.info", FindingStatus.Info));

        var review = ThreeMonths.Review([last, first, middle], null);

        // Réglés : « fixed » (rouge → conforme), « gone » (disparu d'un audit qui lit autant) et « info » (bleu → information).
        // Ni un rouge devenu orange, ni ce qui s'est aggravé, ni ce qui demande encore une action.
        var resolved = Assert.IsType<ResolvedFindings>(review.Resolved);
        Assert.Equal(3, resolved.Count);
        Assert.Equal(first.At, resolved.From);
        Assert.Equal(last.At, resolved.To);
        Assert.Equal(3, review.AuditCount);
        Assert.Equal(first.At, review.FirstAudit);
    }

    [Fact]
    public void A_verdict_that_changed_with_the_version_of_maus_is_never_counted()
    {
        var older = Audit(0, F("M06.a", FindingStatus.Problem)) with { MausVersion = "0.8.7" };
        var newer = Audit(10, F("M06.a", FindingStatus.Ok));

        var review = ThreeMonths.Review([older, newer], null);

        Assert.Null(review.Resolved);
        Assert.True(review.OtherMausVersion);
        Assert.Equal(2, review.AuditCount);
    }

    [Fact]
    public void An_audit_without_a_known_version_is_never_a_starting_point()
    {
        var older = Audit(0, F("M06.a", FindingStatus.Problem)) with { MausVersion = null };
        var newer = Audit(10, F("M06.a", FindingStatus.Ok));

        Assert.True(ThreeMonths.Review([older, newer], null).OtherMausVersion);
    }

    [Fact]
    public void The_count_starts_from_the_first_audit_made_by_the_same_version_as_the_last()
    {
        var oldVersion = Audit(0, F("M06.a", FindingStatus.Problem), F("M06.b", FindingStatus.Problem)) with { MausVersion = "0.8.7" };
        var updated = Audit(4, F("M06.a", FindingStatus.Ok), F("M06.b", FindingStatus.Problem));
        var last = Audit(9, F("M06.a", FindingStatus.Ok), F("M06.b", FindingStatus.Ok));

        var review = ThreeMonths.Review([oldVersion, updated, last], null);

        // « a » a changé avec la nouvelle version : seul « b », réglé depuis l'audit de la même version, compte.
        var resolved = Assert.IsType<ResolvedFindings>(review.Resolved);
        Assert.Equal(1, resolved.Count);
        Assert.Equal(updated.At, resolved.From);
        Assert.False(review.OtherMausVersion);
        Assert.Equal(oldVersion.At, review.FirstAudit);
    }

    [Fact]
    public void Weekly_audits_are_counted_but_never_compared()
    {
        var weekly = Audit(0, F("M06.a", FindingStatus.Problem)) with { Weekly = true, Score = AuditSnapshot.NoScore };
        var manual = Audit(3, F("M06.a", FindingStatus.Ok));

        var review = ThreeMonths.Review([weekly, manual], null);

        Assert.Equal(2, review.AuditCount);
        Assert.Equal(weekly.At, review.FirstAudit);
        Assert.Null(review.Resolved);
        Assert.False(review.OtherMausVersion);
    }

    [Fact]
    public void An_audit_made_with_another_administrator_account_is_not_a_starting_point()
    {
        var otherAccount = Audit(0, F("M06.a", FindingStatus.Problem)) with { OtherAccount = true };
        var own = Audit(3, F("M06.a", FindingStatus.Ok));

        var review = ThreeMonths.Review([otherAccount, own], null);

        // Rien n'est compté, et ce n'est pas la version de MAUS qui en est la cause : rien n'est dit.
        Assert.Null(review.Resolved);
        Assert.False(review.OtherMausVersion);
    }

    [Fact]
    public void A_finding_marked_wanted_keeps_its_status_and_is_not_counted_as_solved()
    {
        // Le résumé garde l'état d'origine d'un constat « voulu » : le marquer ne le règle pas.
        var first = Audit(0, F("M06.a", FindingStatus.Problem));
        var last = Audit(3, new SnapshotFinding("M06.a", "M06", "Titre", FindingStatus.Problem, Acknowledged: true));

        Assert.Equal(0, ThreeMonths.Review([first, last], null).Resolved!.Count);
    }

    [Fact]
    public void Only_the_fixes_seen_in_place_by_the_last_audit_are_counted()
    {
        var last = Audit(3, F("M06.a", FindingStatus.Ok));
        var fixes = new FixHoldReport(
            [
                new("M06.a", "A", Day, FixHoldState.InPlace),
                new("M06.b", "B", Day, FixHoldState.InPlace),
                new("M06.c", "C", Day, FixHoldState.NotInPlace),
                new("M06.d", "D", Day, FixHoldState.NotChecked, NotCheckedReason.ModuleNotRead),
            ],
            last.At,
            "26200.1000",
            "26200.1000");

        var review = ThreeMonths.Review([last], fixes);

        Assert.Equal(2, review.FixesInPlace);
        Assert.Equal(last.At, review.FixesCheckedAt);
    }

    [Fact]
    public void A_journal_without_any_fix_in_place_says_nothing_about_fixes()
    {
        var fixes = new FixHoldReport([new("M06.c", "C", Day, FixHoldState.NotInPlace)], Day, null, null);

        var review = ThreeMonths.Review([Audit(0)], fixes);

        Assert.Equal(0, review.FixesInPlace);
        Assert.Null(review.FixesCheckedAt);
    }

    [Fact]
    public void A_verdict_change_flagged_by_what_changed_is_never_solved()
    {
        var change = new PcChange(ChangeFamily.Finding, ChangeType.Changed, "A", Day, Day.AddDays(1)) { StatusBefore = FindingStatus.Problem, StatusAfter = FindingStatus.Ok };

        Assert.True(ThreeMonths.IsResolved(change));
        Assert.False(ThreeMonths.IsResolved(change with { MausVersionChanged = true }));
        Assert.False(ThreeMonths.IsResolved(change with { ReadingChanged = true }));
        Assert.False(ThreeMonths.IsResolved(change with { OtherAccount = true }));
        Assert.False(ThreeMonths.IsResolved(change with { StatusAfter = FindingStatus.Unknown }));
        Assert.False(ThreeMonths.IsResolved(change with { Family = ChangeFamily.Driver }));
        Assert.False(ThreeMonths.IsResolved(change with { Type = ChangeType.Appeared, StatusBefore = null }));
    }
}
