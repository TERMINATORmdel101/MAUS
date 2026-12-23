using Maus.Core.Fixes;
using Maus.Core.Follow;
using Maus.Core.Localization;
using Maus.Core.Reporting;

namespace Maus.Core.Tests.Follow;

/// <summary>Repères des courbes du carnet : posés à leur date, peu nombreux, et jamais donnés comme la cause d'une variation.</summary>
public sealed class HealthLogMarksTests
{
    private static readonly DateTimeOffset Day0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Une mesure tous les dix jours : jours 0, 10, 20…</summary>
    private static HealthLogRow Row(int points = 4) => Assert.Single(HealthLogSummary.Build(
        [.. Enumerable.Range(0, points).Select(i => new HealthLogEntry(Day0.AddDays(i * 10)) { Batteries = [new("0", 90 - i)] })]).Rows);

    private static HealthLogEvent On(int day, string text) => new(Day0.AddDays(day), text);

    private static string Shown(int day) => Day0.AddDays(day).LocalDateTime.ToString("d", Texts.Culture);

    [Fact]
    public void An_event_is_marked_before_the_first_measure_that_follows_it()
    {
        var row = HealthLogMarks.Place(Row(), [On(25, "b"), On(5, "a"), On(26, "c")]);

        Assert.Equal([1, 3], row.Marks);
        Assert.Equal(string.Join(Environment.NewLine, "a", "b", "c"), row.MarksText);
    }

    /// <summary>Avant la première mesure ou après la dernière, il n'y a rien à séparer : pas de repère, donc pas de texte non plus.</summary>
    [Fact]
    public void An_event_outside_the_curve_has_neither_a_mark_nor_a_text()
    {
        var row = HealthLogMarks.Place(Row(), [On(-3, "avant"), On(31, "après")]);

        Assert.Empty(row.Marks);
        Assert.Null(row.MarksText);
        Assert.Null(HealthLogMarks.Place(Row(points: 1), [On(-3, "avant"), On(5, "après")]).MarksText);
    }

    [Fact]
    public void Only_the_latest_events_are_shown_and_the_others_are_counted()
    {
        var row = HealthLogMarks.Place(Row(12), Enumerable.Range(0, 8).Select(i => On((i * 10) + 5, "e" + i)));

        Assert.Equal([4, 5, 6, 7, 8], row.Marks);
        Assert.StartsWith("e3", row.MarksText, StringComparison.Ordinal);
        Assert.EndsWith("3 repères plus anciens ne sont pas montrés.", row.MarksText, StringComparison.Ordinal);
    }

    /// <summary>Le résumé d'un audit est écrit un peu avant sa ligne du carnet : le repère reste devant la mesure de l'audit qui a vu le changement.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-9)]
    public void A_new_windows_version_is_marked_before_the_measure_of_the_audit_that_saw_it(int minutes)
    {
        AuditSnapshot Audit(int day, string build) => new(Day0.AddDays(day).AddMinutes(minutes), build, 80, []);

        var found = HealthLogMarks.FromWindows([Audit(20, "26200.2"), Audit(0, "26200.1"), Audit(10, "26200.1"), Audit(30, "")]);
        var row = HealthLogMarks.Place(Row(), found);

        Assert.Equal([2], row.Marks);
        Assert.Equal($"Entre le {Shown(10)} et le {Shown(20)} : Windows a changé de version (26200.1 → 26200.2)", row.MarksText);
    }

    /// <summary>Un démarrage par jour, du jour 1 au jour <paramref name="last"/>, deux heures avant l'heure des audits.</summary>
    private static HealthLogRow Boots(int last) => HealthLogSummary.Build(
        [new HealthLogEntry(Day0.AddDays(last)) { Boots = [.. Enumerable.Range(1, last).Select(day => new DatedBootTime(Day0.AddDays(day).AddHours(-2), 20 + day))] }]).Rows.Single(r => r.HasOwnDates);

    /// <summary>
    /// Des démarrages ont eu lieu entre les deux audits qui encadrent le changement : MAUS ne sait pas lesquels l'ont suivi. Un trait posé à
    /// la fin les montrerait tous comme antérieurs.
    /// </summary>
    [Theory]
    [InlineData(8)]
    [InlineData(15)]
    public void With_starts_between_the_two_audits_the_change_is_told_without_a_mark(int last)
    {
        var found = HealthLogMarks.FromWindows([new(Day0.AddDays(1), "26200.1", 80, []), new(Day0.AddDays(8), "26200.2", 80, [])]);

        var row = HealthLogMarks.Place(Boots(last), found);

        Assert.Empty(row.Marks);
        Assert.Equal($"Entre le {Shown(1)} et le {Shown(8)} : Windows a changé de version (26200.1 → 26200.2)", row.MarksText);
    }

    [Fact]
    public void Without_a_start_between_the_two_audits_the_change_is_marked_on_the_starts_curve()
    {
        var row = HealthLogMarks.Place(Boots(6), [HealthLogMarks.SeenByAudit(Day0.AddDays(2), Day0.AddDays(2).AddHours(6), "écran")]);

        Assert.Equal([2], row.Marks);

        // Un démarrage juste après l'audit compte : le changement a pu avoir lieu avant ou après lui.
        Assert.Empty(HealthLogMarks.Place(Boots(6), [HealthLogMarks.SeenByAudit(Day0.AddDays(3).AddHours(-2).AddMinutes(-5), Day0.AddDays(3), "écran")]).Marks);
    }

    /// <summary>Lecture précédente inconnue : sur les démarrages, rien ne dit lesquels ont suivi ; ailleurs, le repère est devant l'audit qui l'a relevé.</summary>
    [Fact]
    public void A_change_without_a_known_previous_reading_is_marked_only_on_the_curves_dated_by_audits()
    {
        var seen = HealthLogMarks.SeenByAudit(null, Day0.AddDays(10).AddMinutes(-1), "écran");

        Assert.Equal([1], HealthLogMarks.Place(Row(), [seen]).Marks);
        var boots = HealthLogMarks.Place(Boots(15), [seen]);
        Assert.Empty(boots.Marks);
        Assert.Equal($"Relevé le {Shown(10)} : écran", boots.MarksText);
    }

    /// <summary>Un audit de la semaine ne relit pas les pièces : sa mesure tombe entre les deux lectures, avant ou après le changement.</summary>
    [Fact]
    public void With_a_measure_between_the_two_readings_the_change_is_told_without_a_mark()
    {
        var row = HealthLogMarks.Place(Row(), [HealthLogMarks.SeenByAudit(Day0, Day0.AddDays(20).AddMinutes(-1), "écran")]);

        Assert.Empty(row.Marks);
        Assert.Equal($"Entre le {Shown(0)} et le {Shown(20)} : écran", row.MarksText);
    }

    /// <summary>Un changement relevé quelques minutes après un audit n'est jamais posé devant la mesure de cet audit, déjà faite.</summary>
    [Fact]
    public void A_change_read_minutes_after_an_audit_is_marked_after_its_measure()
    {
        var seen = HealthLogMarks.SeenByAudit(Day0.AddMinutes(-1), Day0.AddMinutes(6), "écran");
        var audits = HealthLogSummary.Build([new HealthLogEntry(Day0) { Batteries = [new("0", 90)] }, new HealthLogEntry(Day0.AddMinutes(7)) { Batteries = [new("0", 90)] }]).Rows;

        Assert.Equal([1], HealthLogMarks.Place(Row(), [seen]).Marks);
        Assert.Equal([1], HealthLogMarks.Place(Assert.Single(audits), [seen]).Marks);
    }

    [Fact]
    public void A_session_counts_what_was_written_and_says_when_all_of_it_was_undone()
    {
        JournalSession Session(int day, params (string Id, EntryState State)[] entries) => new()
        {
            Id = "s" + day,
            CreatedAt = Day0.AddDays(day),
            Entries = [.. entries.Select(e => new JournalEntry { ChangeId = e.Id, ModuleId = "M05", ChangeTitle = e.Id, Key = SettingKey.Registry("HKCU", @"Software\X", e.Id), State = e.State })],
        };

        var events = HealthLogMarks.FromSessions(
        [
            Session(1, ("a", EntryState.Applied), ("a", EntryState.Applied), ("b", EntryState.Reverted), ("c", EntryState.Failed)),
            Session(2, ("a", EntryState.Reverted)),
            Session(3, ("a", EntryState.Failed)),
        ]);

        Assert.Equal(
            [$"Le {Shown(1)} : 2 corrections appliquées par MAUS", $"Le {Shown(2)} : 1 correction appliquée par MAUS, annulée depuis"],
            events.Select(e => e.Text));
    }

    [Fact]
    public void A_new_part_is_dated_between_two_readings_or_by_the_day_it_was_seen()
    {
        PartChange Change(PartChangeKind kind, DateTimeOffset? before) => new(kind, PartKind.Graphics, "k", "Carte A", null, Day0.AddDays(20), ReadBefore: before);
        var card = new PartsCard(Day0, Day0.AddDays(20), [], [Change(PartChangeKind.Added, Day0.AddDays(10)), Change(PartChangeKind.NoLongerSeen, null), Change(PartChangeKind.Added, Day0.AddDays(20).AddMinutes(-1))], []);

        Assert.Equal(
            [
                $"Entre le {Shown(10)} et le {Shown(20)} : Nouvelle carte graphique : Carte A",
                $"Relevé le {Shown(20)} : Carte graphique qui n'est plus détectée : Carte A",
                $"Le {Shown(20)} : Nouvelle carte graphique : Carte A",
            ],
            NewPartView.Events(card).Select(e => e.Text));
        Assert.Empty(NewPartView.Events(null));
    }
}
