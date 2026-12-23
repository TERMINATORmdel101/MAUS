using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Maus.Core;
using Maus.Core.Reporting;

namespace Maus.App.Tests;

/// <summary>« Qu'est-ce qui a changé ? » dans la page Suivi : tout vient des résumés gardés, rien n'est lancé à l'ouverture.</summary>
public sealed class WhatChangedPanelTests
{
    // Version du MAUS qui tourne : l'audit fait pendant le test la porte aussi.
    private static readonly string Version = Maus.Core.AppVersion.Display;

    private static readonly DateTimeOffset Day = new(2026, 10, 2, 9, 0, 0, TimeSpan.Zero);

    private static SnapshotFinding Kept(string id, FindingStatus status = FindingStatus.Ok, string module = "M12", bool? enabled = null) => new(id, module, "Titre de " + id, status, Enabled: enabled);

    private static AuditSnapshot Audit(int day, params SnapshotFinding[] findings) => new(Day.AddDays(day), "26200.1000", 70, findings, MausVersion: Version, Tasks: [], Drivers: []);

    private static string Date(int day) => Day.AddDays(day).LocalDateTime.ToString("g", Maus.Core.Localization.Texts.Culture);

    [Fact]
    public void Without_any_audit_the_card_says_what_to_do_and_nothing_runs() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;

        Assert.True(model.ShowWhatChangedEmpty);
        Assert.False(model.HasWhatChanged);
        Assert.Contains("Lancez un audit", model.WhatChangedEmpty, StringComparison.Ordinal);
        Assert.Empty(model.WhatChangedRows);
        Assert.Empty(bench.Fake.Calls);
        return Task.CompletedTask;
    });

    [Fact]
    public void With_one_audit_the_card_gives_its_date_and_asks_for_another() => UiThread.Run(() =>
    {
        using var bench = new TestBench(Audit(0, Kept("M12.summary")));

        Assert.True(bench.ViewModel.ShowWhatChangedEmpty);
        Assert.Contains(Date(0), bench.ViewModel.WhatChangedEmpty, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_damaged_file_shows_the_empty_state_and_never_crashes() => UiThread.Run(() =>
    {
        // Un résumé retouché : champs vides, version absente.
        using var bench = new TestBench(
            new AuditSnapshot(Day, null!, 70, []),
            new AuditSnapshot(Day.AddDays(1), "1", AuditSnapshot.NoScore, [new("x", "M01", null!, FindingStatus.Problem)], Weekly: true));

        Assert.True(bench.ViewModel.HasWhatChanged);
        Assert.Empty(bench.ViewModel.WhatChangedRows);
        Assert.Empty(bench.Fake.Calls);
        return Task.CompletedTask;
    });

    [Fact]
    public void Two_audits_show_what_changed_with_its_dates_and_no_link_before_an_audit() => UiThread.Run(() =>
    {
        using var bench = new TestBench(Audit(0, Kept("M12.summary")), Audit(3, Kept("M12.summary"), Kept("M12.hkcu-run-steam", enabled: true)));
        var model = bench.ViewModel;

        Assert.False(model.ShowWhatChangedEmpty);
        var row = Assert.Single(model.WhatChangedRows);
        Assert.Equal("Titre de M12.hkcu-run-steam", row.Title);
        Assert.Equal("Nouveau programme au démarrage", row.Detail);
        Assert.Contains(Date(0), row.When, StringComparison.Ordinal);
        Assert.Contains(Date(3), row.When, StringComparison.Ordinal);
        Assert.False(row.HasOpen);
        Assert.True(model.HasWhatChangedLinkHint);
        Assert.False(model.HasWhatChangedVersionNote);
        Assert.Empty(bench.Fake.Calls);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_choice_of_the_older_audit_changes_the_answer() => UiThread.Run(() =>
    {
        using var bench = new TestBench(
            Audit(0, Kept("M12.summary")),
            Audit(1, Kept("M12.summary"), Kept("M12.hkcu-run-a")),
            Audit(2, Kept("M12.summary"), Kept("M12.hkcu-run-a"), Kept("M12.hkcu-run-b")));
        var model = bench.ViewModel;

        Assert.Equal(2, model.WhatChangedOptions.Count);
        Assert.Equal("Titre de M12.hkcu-run-b", Assert.Single(model.WhatChangedRows).Title);

        model.WhatChangedChoice = model.WhatChangedOptions[1];

        Assert.Equal(2, model.WhatChangedRows.Count);
        Assert.Contains(Date(1), model.WhatChangedSummary + model.WhatChangedRows[1].When, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void Nothing_changed_is_said_without_promising_too_much() => UiThread.Run(() =>
    {
        using var bench = new TestBench(Audit(0, Kept("M12.summary")), Audit(1, Kept("M12.summary")));

        Assert.Empty(bench.ViewModel.WhatChangedRows);
        Assert.Contains("Aucun changement relevé", bench.ViewModel.WhatChangedSummary, StringComparison.Ordinal);
        Assert.Contains("pas que rien n'a bougé du tout", bench.ViewModel.WhatChangedSummary, StringComparison.Ordinal);

        // Aucune ligne à l'écran : pas de bouton pour en copier la liste.
        Assert.False(bench.ViewModel.HasWhatChangedList);
        return Task.CompletedTask;
    });

    [Fact]
    public void Two_startup_entries_of_the_same_name_say_where_each_one_is_registered() => UiThread.Run(() =>
    {
        SnapshotFinding Named(string id, string title) => new(id, "M12", title, FindingStatus.Info, Enabled: true);
        using var bench = new TestBench(
            Audit(0, Kept("M12.summary"), Named("M12.hkcu-run-chat", "Chat"), Named("M12.hklm-run-chat", "Chat"), Named("M12.user-folder-notes", "Notes")),
            Audit(1, Kept("M12.summary")));
        var model = bench.ViewModel;

        Assert.Equal(
            [
                "N'est plus dans les programmes au démarrage · registre de l'utilisateur (Run)",
                "N'est plus dans les programmes au démarrage · registre de la machine (Run)",
            ],
            model.WhatChangedRows.Where(r => r.Title == "Chat").Select(r => r.Detail).Order(StringComparer.Ordinal));
        Assert.Equal("N'est plus dans les programmes au démarrage", model.WhatChangedRows.Single(r => r.Title == "Notes").Detail);
        Assert.True(model.HasWhatChangedList);
        return Task.CompletedTask;
    });

    /// <summary>Réactivée, une entrée peut aussi changer de verdict : ces lignes-là disent aussi où elle est inscrite.</summary>
    [Fact]
    public void Verdicts_of_two_startup_entries_of_the_same_name_say_where_each_one_is_registered() => UiThread.Run(() =>
    {
        static SnapshotFinding Named(string id, string title, bool on) => new(id, "M12", title, on ? FindingStatus.Improvable : FindingStatus.Ok, Enabled: on);
        static SnapshotFinding[] Entries(bool on) => [Kept("M12.summary"), Named("M12.hkcu-run-chat", "Chat", on), Named("M12.hklm-run-chat", "Chat", on), Named("M12.hkcu-run-notes", "Notes", on)];
        using var bench = new TestBench(Audit(0, Entries(on: false)), Audit(1, Entries(on: true)));
        var rows = bench.ViewModel.WhatChangedRows;

        var chat = rows.Where(r => r.Title == "Chat").Select(r => r.Detail).ToList();
        Assert.Equal(4, chat.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(2, chat.Count(d => d.StartsWith("Constat", StringComparison.Ordinal)));
        Assert.All(chat, d => Assert.Contains(" · registre de ", d, StringComparison.Ordinal));

        // Inscrit à un seul endroit : ses deux lignes n'ont rien à départager.
        Assert.Equal(2, rows.Count(r => r.Title == "Notes"));
        Assert.All(rows.Where(r => r.Title == "Notes"), r => Assert.DoesNotContain("registre", r.Detail, StringComparison.Ordinal));
        return Task.CompletedTask;
    });

    [Fact]
    public void A_driver_refusal_no_longer_seen_is_listed_without_being_called_settled() => UiThread.Run(() =>
    {
        using var bench = new TestBench(
            Audit(0, Kept("M12.summary"), Kept("M17.driver-policy", FindingStatus.Warning, "M17")),
            Audit(1, Kept("M12.summary"), Kept("M17.driver-policy", FindingStatus.Info, "M17")));

        Assert.Empty(bench.ViewModel.WhatChangedRows);
        var note = Assert.Single(bench.ViewModel.WhatChangedNotes);
        Assert.Equal("Titre de M17.driver-policy", note.Title);
        Assert.Contains("MAUS ne peut pas dire que c'est réglé", note.Detail, StringComparison.Ordinal);

        // La phrase de tête ne dit pas « rien n'a bougé » au-dessus de cette note.
        Assert.StartsWith("Aucun autre changement relevé", bench.ViewModel.WhatChangedSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("rien n'a bougé", bench.ViewModel.WhatChangedSummary, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    /// <summary>Seul un choix fait dans MAUS a changé un verdict : aucune ligne, et la phrase dit pourquoi les nombres peuvent différer.</summary>
    [Fact]
    public void A_choice_made_in_maus_is_said_instead_of_nothing_moved() => UiThread.Run(() =>
    {
        using var bench = new TestBench(
            Audit(0, Kept("M07.captures", FindingStatus.Info, "M07")) with { GameProfile = 0 },
            Audit(1, Kept("M07.captures", FindingStatus.Improvable, "M07")) with { GameProfile = 1 });

        Assert.Empty(bench.ViewModel.WhatChangedRows);
        Assert.StartsWith("Aucun changement relevé", bench.ViewModel.WhatChangedSummary, StringComparison.Ordinal);
        Assert.Contains("un choix ou une règle a changé dans MAUS", bench.ViewModel.WhatChangedSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("rien n'a bougé", bench.ViewModel.WhatChangedSummary, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_new_maus_control_is_not_comparable_and_says_why() => UiThread.Run(() =>
    {
        using var bench = new TestBench(
            Audit(0, Kept("M12.summary"), Kept("M05.a", module: "M05")) with { MausVersion = "0.8.5" },
            Audit(1, Kept("M12.summary"), Kept("M05.a", module: "M05"), Kept("M05.added", FindingStatus.Problem, "M05")));
        var model = bench.ViewModel;

        Assert.Empty(model.WhatChangedRows);
        Assert.True(model.HasWhatChangedVersionNote);
        Assert.Contains("0.8.5", model.WhatChangedVersionNote, StringComparison.Ordinal);
        var note = Assert.Single(model.WhatChangedNotes);
        Assert.True(model.HasWhatChangedList);
        Assert.Equal("Titre de M05.added", note.Title);
        Assert.Contains("contrôle ajouté", note.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("version de MAUS", note.Detail, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_verdict_changed_with_another_maus_version_says_so_on_its_line() => UiThread.Run(() =>
    {
        using var bench = new TestBench(
            Audit(0, Kept("M12.summary"), Kept("M05.a", FindingStatus.Ok, "M05")) with { MausVersion = "0.8.5" },
            Audit(1, Kept("M12.summary"), Kept("M05.a", FindingStatus.Problem, "M05")));
        var model = bench.ViewModel;

        Assert.True(model.HasWhatChangedVersionNote);
        var row = Assert.Single(model.WhatChangedRows);
        Assert.EndsWith("MAUS a changé de version entre ces audits : ce verdict a pu changer avec lui.", row.Detail, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    private static AuditSnapshot Week(int day, params SnapshotFinding[] findings) => Audit(day, findings) with { Weekly = true, Score = AuditSnapshot.NoScore, Tasks = null };

    [Fact]
    public void A_later_weekly_audit_leaves_two_manual_audits_compared_and_a_button_compares_it() => UiThread.Run(() =>
    {
        using var bench = new TestBench(Audit(0, Kept("M12.summary")), Audit(5, Kept("M12.summary"), Kept("M12.hkcu-run-a")), Week(6, Kept("M12.summary"), Kept("M12.hkcu-run-a")));
        var model = bench.ViewModel;

        Assert.Contains(Date(5), model.WhatChangedCompareLabel, StringComparison.Ordinal);
        Assert.Equal("Titre de M12.hkcu-run-a", Assert.Single(model.WhatChangedRows).Title);
        Assert.True(model.HasWhatChangedWeekly);
        Assert.Contains(Date(6), model.WhatChangedWeeklyNote, StringComparison.Ordinal);
        var label = model.WhatChangedWeeklyLabel;

        model.WhatChangedWeeklyCommand.Execute(null);

        Assert.Contains(Date(6), model.WhatChangedCompareLabel, StringComparison.Ordinal);
        Assert.Contains(Date(5), model.WhatChangedSummary, StringComparison.Ordinal);
        Assert.Equal(2, model.WhatChangedOptions.Count);
        Assert.NotEqual(label, model.WhatChangedWeeklyLabel);

        model.WhatChangedWeeklyCommand.Execute(null);

        Assert.Contains(Date(5), model.WhatChangedCompareLabel, StringComparison.Ordinal);
        Assert.Single(model.WhatChangedRows);
        return Task.CompletedTask;
    });

    [Fact]
    public void Without_two_manual_audits_the_weekly_one_is_compared_and_no_button_is_shown() => UiThread.Run(() =>
    {
        using var bench = new TestBench(Audit(0, Kept("M12.summary")), Week(6, Kept("M12.summary")));

        Assert.True(bench.ViewModel.HasWhatChanged);
        Assert.False(bench.ViewModel.HasWhatChangedWeekly);
        Assert.Contains(Date(6), bench.ViewModel.WhatChangedCompareLabel, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_audit_chosen_by_the_person_stays_after_a_new_audit() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(Audit(0, Kept("M06.a", module: "M06")), Audit(1, Kept("M06.a", module: "M06")), Audit(2, Kept("M06.a", module: "M06")));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Ok)], TimeSpan.Zero));
        var model = bench.ViewModel;
        Assert.Equal(Day.AddDays(1), model.WhatChangedChoice!.Value.At);
        await model.RunAuditAsync();
        Assert.Equal(Day.AddDays(2), model.WhatChangedChoice!.Value.At);

        model.WhatChangedChoice = model.WhatChangedOptions.Single(o => o.Value.At == Day);
        await model.RunAuditAsync();

        Assert.Equal(4, model.WhatChangedOptions.Count);
        Assert.Equal(Day, model.WhatChangedChoice!.Value.At);
    });

    [Fact]
    public void A_wanted_finding_is_shown_as_such_in_both_comparisons() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(Audit(0, Kept("M06.a", module: "M06"), Kept("M06.b", module: "M06")));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Problem }, TestBench.Finding("M06.b", FindingStatus.Problem)], TimeSpan.Zero));
        var model = bench.ViewModel;

        await model.RunAuditAsync();

        Assert.EndsWith("Marqué « voulu » par vous.", model.WhatChangedRows.Single(r => r.Title == "Titre de M06.a").Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("voulu", model.WhatChangedRows.Single(r => r.Title == "Titre de M06.b").Detail, StringComparison.Ordinal);
        var wanted = model.AuditChanges.Single(r => r.Title == "Titre de M06.a");
        Assert.Equal(Maus.App.Appearance.Tone.Grey, wanted.Tone);
        Assert.EndsWith("Marqué « voulu » par vous.", wanted.Detail, StringComparison.Ordinal);
        Assert.EndsWith("1 aggravé, 0 amélioré, 1 à ne pas comparer", model.ComparisonTitle, StringComparison.Ordinal);

        // Un module se nomme, il ne se donne pas par son numéro.
        Assert.All(model.AuditChanges, r => Assert.Contains("· Interface et effets visuels", r.Detail, StringComparison.Ordinal));
    });

    [Fact]
    public void A_mark_set_or_removed_after_the_audit_updates_both_comparisons() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(Audit(0, Kept("M06.a", module: "M06")), Audit(1, Kept("M06.a", module: "M06")));
        var finding = TestBench.Finding("M06.a", FindingStatus.Problem);
        bench.Results.Add(new("M06", "Effets visuels", [finding], TimeSpan.Zero));
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        model.ComparisonChoice = model.ComparisonOptions.Single(o => o.Value.At == Day);
        model.WhatChangedChoice = model.WhatChangedOptions.Single(o => o.Value.At == Day);
        model.IsComparisonOpen = true;
        Check(wanted: false);

        var marked = finding with { Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Problem };
        bench.Results[0] = new("M06", "Effets visuels", [marked], TimeSpan.Zero);
        await ((Maus.App.ViewModels.IFindingActions)model).AcknowledgeAsync("M06", finding, true);
        Check(wanted: true);

        bench.Results[0] = new("M06", "Effets visuels", [finding], TimeSpan.Zero);
        await ((Maus.App.ViewModels.IFindingActions)model).AcknowledgeAsync("M06", marked, false);
        Check(wanted: false);

        void Check(bool wanted)
        {
            var row = Assert.Single(model.AuditChanges);
            Assert.Equal(wanted ? Maus.App.Appearance.Tone.Grey : Maus.App.Appearance.Tone.Rose, row.Tone);
            Assert.Equal(wanted, row.Detail.EndsWith("Marqué « voulu » par vous.", StringComparison.Ordinal));
            Assert.Equal(wanted, Assert.Single(model.WhatChangedRows).Detail.EndsWith("Marqué « voulu » par vous.", StringComparison.Ordinal));
            Assert.EndsWith(wanted ? "0 aggravé, 0 amélioré, 1 à ne pas comparer" : "1 aggravé, 0 amélioré", model.ComparisonTitle, StringComparison.Ordinal);

            // Les audits choisis et le volet ouvert restent ; le résumé gardé suit, sans changer l'état constaté ni les autres audits.
            Assert.Equal(Day, model.ComparisonChoice!.Value.At);
            Assert.Equal(Day, model.WhatChangedChoice!.Value.At);
            Assert.True(model.IsComparisonOpen);
            var kept = Assert.Single(bench.KeptSnapshots[^1].Findings);
            Assert.Equal((wanted, FindingStatus.Problem), (kept.Acknowledged, kept.Status));
            Assert.All(bench.KeptSnapshots.SkipLast(1).SelectMany(s => s.Findings), f => Assert.False(f.Acknowledged));

            // À la prochaine ouverture, la carte « Dernier audit » dit la même chose.
            Assert.Equal(wanted ? 0 : 1, bench.Reopen().LastAuditRows.Count);
        }
    });

    [Fact]
    public void Modules_not_read_are_named_not_numbered() => UiThread.Run(() =>
    {
        using var bench = new TestBench(Audit(0, Kept("M12.summary"), Kept("M05.a", module: "M05"), Kept("M08.a", module: "M08")), Audit(1, Kept("M12.summary")));

        Assert.Contains(bench.ViewModel.WhatChangedNotes, n => n.Title.Contains("Alimentation", StringComparison.Ordinal) && n.Title.Contains("BIOS", StringComparison.Ordinal));
        Assert.All(bench.ViewModel.WhatChangedNotes, n => Assert.DoesNotMatch(@"\bM\d\d\b", n.Title));
        return Task.CompletedTask;
    });

    /// <summary>Le fichier des mesures occupé par un autre programme n'empêche pas de garder l'audit.</summary>
    [Fact]
    public void An_audit_is_kept_even_when_its_measures_cannot_be_written() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(Audit(0, Kept("M11.disk-0-nvme", module: "M11")));
        bench.Results.Add(new("M11", "Santé du matériel", [TestBench.Finding("M11.disk-0-nvme") with { Measures = new Dictionary<string, double> { [Maus.Core.Workshop.MeasureHistory.Wear] = 3 } }], TimeSpan.Zero));
        var measures = Path.Combine(bench.Folder, "measures.json");
        await File.WriteAllTextAsync(measures, "[]");
        using (new FileStream(measures, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await bench.ViewModel.RunAuditAsync();
        }

        Assert.Equal("[]", await File.ReadAllTextAsync(measures));
        Assert.Equal(2, bench.KeptSnapshots.Count);
    });

    [Fact]
    public void A_weekly_audit_without_rights_says_not_read_without_rights() => UiThread.Run(() =>
    {
        using var bench = new TestBench(
            Audit(0, Kept("M12.summary"), Kept("M12.hklm-run-a")),
            Audit(7, Kept("M12.summary"), new SnapshotFinding("M12.source-hklm-run", "M12", "Lecture du registre", FindingStatus.Unknown)) with { Weekly = true, Score = AuditSnapshot.NoScore, Tasks = null });
        var model = bench.ViewModel;

        Assert.Empty(model.WhatChangedRows);
        Assert.Contains(model.WhatChangedNotes, n => n.Title == "Lecture du registre" && n.Detail.Contains("Non lu sans droits", StringComparison.Ordinal));
        Assert.Contains(model.WhatChangedNotes, n => n.Title.Contains("Tâches", StringComparison.Ordinal) && n.Detail.Contains("Non lu sans droits", StringComparison.Ordinal));
        return Task.CompletedTask;
    });

    [Fact]
    public void A_weekly_audit_is_named_as_such_in_the_choice() => UiThread.Run(() =>
    {
        using var bench = new TestBench(
            Audit(0, Kept("M12.summary")) with { Weekly = true, Score = AuditSnapshot.NoScore },
            Audit(1, Kept("M12.summary")) with { Weekly = true },
            Audit(2, Kept("M12.summary")) with { IsPartial = true },
            Audit(3, Kept("M12.summary")));

        var labels = bench.ViewModel.WhatChangedOptions.Select(o => o.Label).ToList();

        Assert.Contains("partiel", labels[0], StringComparison.Ordinal);
        Assert.Contains("semaine", labels[1], StringComparison.Ordinal);
        Assert.DoesNotContain("sans droits", labels[1], StringComparison.Ordinal);
        Assert.Contains("sans droits", labels[2], StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void After_an_audit_the_link_opens_the_finding_and_a_gone_finding_has_none() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(Audit(0, Kept("M06.gone", FindingStatus.Warning, "M06"), Kept("M06.keep", module: "M06")));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.keep", FindingStatus.Ok), TestBench.Finding("M06.new", FindingStatus.Problem)], TimeSpan.Zero));
        var model = bench.ViewModel;

        await model.RunAuditAsync();

        Assert.False(model.HasWhatChangedLinkHint);
        var added = model.WhatChangedRows.Single(r => r.Title == "Titre de M06.new");
        Assert.True(added.HasOpen);
        Assert.False(model.WhatChangedRows.Single(r => r.Title == "Titre de M06.gone").HasOpen);
        Assert.DoesNotContain(model.WhatChangedNotes, n => n.Title.Contains("M06", StringComparison.Ordinal));

        added.Open!.Execute(null);

        Assert.Equal(Maus.App.ViewModels.MainViewModel.TabFindings, model.SelectedTab);
        Assert.Equal("Titre de M06.new", model.FindingSearch);
        Assert.Contains(model.PriorityFindings.Concat(model.OtherFindings), f => f.Finding.Id == "M06.new");
    });

    /// <summary>Un constat réuni avec un autre sur la même carte : son lien montre cette carte, au lieu d'une liste vide.</summary>
    [Fact]
    public void The_link_of_a_merged_finding_opens_the_card_it_is_merged_into() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(Audit(0, Kept("M02.disk-space", module: "M02"), Kept("M11.free-space", module: "M11")));
        bench.Results.Add(new("M02", "Réparation", [TestBench.Finding("M02.disk-space", FindingStatus.Problem)], TimeSpan.Zero));
        bench.Results.Add(new("M11", "Santé du matériel", [TestBench.Finding("M11.free-space", FindingStatus.Warning)], TimeSpan.Zero));
        var model = bench.ViewModel;
        await model.RunAuditAsync();

        model.WhatChangedRows.Single(r => r.Title == "Titre de M11.free-space").Open!.Execute(null);

        Assert.Equal("M02.disk-space", Assert.Single(model.PriorityFindings.Concat(model.OtherFindings)).Finding.Id);
        Assert.False(model.FindingSearchFindsNothing);
    });

    [Fact]
    public void A_limited_audit_keeps_the_kept_audits_and_refreshes_the_links() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(Audit(0, Kept("M06.a", module: "M06")), Audit(1, Kept("M06.a", FindingStatus.Problem, "M06")));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Problem)], TimeSpan.Zero));
        bench.Snapshot = bench.Snapshot with { IsElevated = false };

        await bench.ViewModel.RunAuditAsync();

        // Un audit sans droits n'est pas gardé : la comparaison reste celle des résumés, le constat lu devient joignable.
        Assert.Equal(2, bench.KeptSnapshots.Count);
        Assert.True(Assert.Single(bench.ViewModel.WhatChangedRows).HasOpen);
    });

    [Fact]
    public void The_text_to_copy_carries_each_change_its_date_and_what_is_not_comparable() => UiThread.Run(() =>
    {
        using var bench = new TestBench(
            Audit(0, Kept("M12.summary"), Kept("M05.a", module: "M05")) with { Tasks = null },
            Audit(1, Kept("M12.summary"), Kept("M05.a", module: "M05"), Kept("M12.hkcu-run-a")));

        var text = bench.ViewModel.WhatChangedText();

        Assert.Contains("Qu'est-ce qui a changé ?", ClipboardText.Plain(text), StringComparison.Ordinal);
        Assert.Contains("Titre de M12.hkcu-run-a", text, StringComparison.Ordinal);
        Assert.Contains(Date(1), text, StringComparison.Ordinal);
        Assert.Contains("Tâches planifiées", text, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_panel_renders_its_rows_off_screen() => UiThread.Run(() =>
    {
        using var bench = new TestBench(
            Audit(0, Kept("M12.summary")) with { Tasks = null },
            Audit(1, Kept("M12.summary"), Kept("M12.hkcu-run-a", enabled: true)));

        var window = new Window
        {
            Content = LoadPanel(),
            DataContext = bench.ViewModel,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -4000,
            Width = 800,
            Height = 700,
        };
        window.Show();
        window.UpdateLayout();
        var texts = Texts(window).ToList();
        window.Close();

        Assert.Contains(Ui.WhatChangedTitle, texts);
        Assert.Contains("Titre de M12.hkcu-run-a", texts);
        Assert.Contains("Nouveau programme au démarrage", texts);
        Assert.Contains(bench.ViewModel.WhatChangedSummary, texts);
        return Task.CompletedTask;
    });

    private static IEnumerable<string> Texts(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is TextBlock block)
            {
                yield return block.Text;
            }

            foreach (var text in Texts(child))
            {
                yield return text;
            }
        }
    }

    /// <summary>
    /// Le XAML du panneau, lu hors compilation : le thème de l'application n'est là qu'avec le vrai démarrage, jamais lancé ici. Une
    /// ressource statique se résout à la lecture : des styles vides, sous les mêmes noms, enveloppent le panneau dans le même XAML.
    /// </summary>
    private static FrameworkElement LoadPanel()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Maus.slnx")))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        var panel = Regex.Replace(
                File.ReadAllText(Path.Combine(folder.FullName, "src", "Maus.App", "Views", "Follow", "WhatChangedPanel.xaml"), Encoding.UTF8),
                @"clr-namespace:([\w.]+)""",
                $@"clr-namespace:$1;assembly={typeof(Maus.App.ViewModels.MainViewModel).Assembly.GetName().Name}""")
            .Replace("x:Class=\"Maus.App.Views.Follow.WhatChangedPanel\"", string.Empty, StringComparison.Ordinal);
        return (FrameworkElement)XamlReader.Parse(
            """
            <ContentControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:sys="clr-namespace:System;assembly=System.Runtime">
                <ContentControl.Resources>
                    <BooleanToVisibilityConverter x:Key="BoolToVisibility" />
                    <sys:Double x:Key="FontSizeSmall">12</sys:Double>
                    <Style x:Key="SoftCard" TargetType="Border" />
                    <Style x:Key="SoftButton" TargetType="Button" />
                    <Style x:Key="CardTitle" TargetType="TextBlock" />
                    <Style x:Key="Muted" TargetType="TextBlock" />
                </ContentControl.Resources>
            """
            + panel[panel.IndexOf("<UserControl", StringComparison.Ordinal)..]
            + "</ContentControl>");
    }
}
