using Maus.Core.Engine;
using Maus.Core.Engine.Broker;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Reporting;

/// <summary>Lot E de la 0.8.6 : comparaison entre deux audits, carte « Avant une mise à jour », mesures gardées, modules non choisis.</summary>
public sealed class AuditSnapshotsTests : IDisposable
{
    private static readonly DateTimeOffset Day = new(2026, 6, 2, 9, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "maus-snapshots-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static SnapshotFinding F(string id, FindingStatus status, string module = "M01") => new(id, module, id, status);

    private static AuditSnapshot Audit(string build = "26300.1", params SnapshotFinding[] findings) => new(Day, build, 80, findings, MausVersion: "1");

    [Fact]
    public void Compare_reports_status_changes_worst_first()
    {
        var older = Audit(findings: [F("a", FindingStatus.Ok), F("b", FindingStatus.Problem), F("c", FindingStatus.Ok)]);
        var newer = Audit(findings: [F("a", FindingStatus.Warning), F("b", FindingStatus.Ok), F("c", FindingStatus.Ok)]);

        var changes = AuditComparison.Compare(older, newer);

        Assert.Equal(["a", "b"], changes.Select(c => c.Title));
        Assert.Equal(AuditChangeKind.Worse, changes[0].Kind);
        Assert.Equal(AuditChangeKind.Better, changes[1].Kind);
    }

    /// <summary>Un refus de pilote qui n'est plus dans le journal n'est pas un progrès ; un refus nouveau se voit toujours.</summary>
    [Theory]
    [InlineData(FindingStatus.Warning, FindingStatus.Info, false)]
    [InlineData(FindingStatus.Warning, FindingStatus.Improvable, false)]
    [InlineData(FindingStatus.Info, FindingStatus.Warning, true)]
    public void Compare_never_calls_a_missing_driver_refusal_better(FindingStatus before, FindingStatus after, bool worse)
    {
        var changes = AuditComparison.Compare(Audit(findings: [F("M17.driver-policy", before, "M17")]), Audit(findings: [F("M17.driver-policy", after, "M17")]));

        Assert.Equal(worse ? [AuditChangeKind.Worse] : [], changes.Select(c => c.Kind));
    }

    /// <summary>Ce refus laissé de côté est dit : la carte a disparu, « aucun changement » tout court serait faux.</summary>
    [Theory]
    [InlineData(FindingStatus.Warning, FindingStatus.Info, true)]
    [InlineData(FindingStatus.Warning, FindingStatus.Improvable, true)]
    [InlineData(FindingStatus.Info, FindingStatus.Warning, false)]
    [InlineData(FindingStatus.Warning, FindingStatus.Warning, false)]
    [InlineData(FindingStatus.Warning, FindingStatus.Unknown, false)]
    public void A_driver_refusal_left_aside_is_said(FindingStatus before, FindingStatus after, bool said)
    {
        var aside = AuditComparison.LeftAside(Audit(findings: [F("M17.driver-policy", before, "M17")]), Audit(findings: [F("M17.driver-policy", after, "M17")]));

        Assert.Equal(said, aside is { OneVerdictDid: true });
        if (said)
        {
            Assert.StartsWith("« M17.driver-policy » a changé d'état, mais MAUS ne peut pas dire que c'est réglé", aside!.Text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void A_driver_refusal_and_a_choice_made_in_maus_are_both_said(int profile, bool said)
    {
        var older = Audit(findings: [F("M17.driver-policy", FindingStatus.Warning, "M17"), F("M07.captures", FindingStatus.Info, "M07")]) with { GameProfile = 0 };
        var newer = Audit(findings: [F("M17.driver-policy", FindingStatus.Info, "M17"), F("M07.captures", said ? FindingStatus.Improvable : FindingStatus.Info, "M07")]) with { GameProfile = profile };

        var aside = AuditComparison.LeftAside(older, newer)!;

        Assert.True(aside.OneVerdictDid);
        Assert.StartsWith("« M17.driver-policy » a changé d'état", aside.Text, StringComparison.Ordinal);
        Assert.Equal(said, aside.Text.EndsWith("Les nombres peuvent différer : un choix ou une règle a changé dans MAUS.", StringComparison.Ordinal));
    }

    [Fact]
    public void Compare_marks_a_verdict_changed_between_two_maus_versions()
    {
        var older = Audit(findings: [F("a", FindingStatus.Ok), F("b", FindingStatus.Problem)]);
        var newer = Audit(findings: [F("a", FindingStatus.Warning), F("b", FindingStatus.Ok)]);

        Assert.All(AuditComparison.Compare(older, newer), c => Assert.False(c.MausVersionChanged));
        Assert.All(AuditComparison.Compare(older, newer with { MausVersion = "2" }), c => Assert.True(c.MausVersionChanged));
        Assert.All(AuditComparison.Compare(older with { MausVersion = null }, newer), c => Assert.True(c.MausVersionChanged));
        Assert.Equal(2, AuditComparison.Compare(older, newer with { MausVersion = "2" }).Count);
    }

    [Fact]
    public void Compare_never_treats_an_unread_module_or_status_as_a_change()
    {
        var older = Audit(findings: [F("a", FindingStatus.Problem, "M01"), F("b", FindingStatus.Ok, "M02"), F("d", FindingStatus.Problem, "M04"), F("keep", FindingStatus.Ok, "M04")]);
        var newer = Audit(findings: [F("b", FindingStatus.Unknown, "M02"), F("n", FindingStatus.Problem, "M03"), F("keep", FindingStatus.Ok, "M04")]);

        var changes = AuditComparison.Compare(older, newer);

        // M01 absent du nouvel audit : rien à dire. M02 indéterminé : rien. M03 absent de l'ancien : rien. M04 relu : « d » a disparu.
        var change = Assert.Single(changes);
        Assert.Equal("d", change.Title);
        Assert.Equal(AuditChangeKind.Gone, change.Kind);
    }

    [Fact]
    public void Compare_reports_a_new_finding_that_needs_action_in_a_module_read_both_times()
    {
        var older = Audit(findings: [F("a", FindingStatus.Ok)]);
        var newer = Audit(findings: [F("a", FindingStatus.Ok), F("n", FindingStatus.Warning), F("quiet", FindingStatus.Ok)]);

        var change = Assert.Single(AuditComparison.Compare(older, newer));

        Assert.Equal("n", change.Title);
        Assert.Equal(AuditChangeKind.New, change.Kind);
    }

    [Fact]
    public void Compare_never_compares_two_different_devices_at_the_same_place()
    {
        // Portable : capot ouvert, l'écran 1 est la dalle intégrée ; sur la station d'accueil, l'écran 1 est l'écran externe.
        var older = Audit(findings: [new("M14.refresh.display-1", "M14", "Fréquence : écran intégré", FindingStatus.Ok, Item: "internal")]);
        var newer = Audit(findings: [new("M14.refresh.display-1", "M14", "Fréquence : DELL", FindingStatus.Improvable, Item: "DELL U2720Q")]);
        var sameScreen = Audit(findings: [new("M14.refresh.display-1", "M14", "Fréquence : écran intégré", FindingStatus.Improvable, Item: "internal")]);
        var oldSummary = Audit(findings: [new("M14.refresh.display-1", "M14", "Fréquence", FindingStatus.Ok)]);

        var change = Assert.Single(AuditComparison.Compare(older, newer));
        Assert.Equal(AuditChangeKind.NotComparable, change.Kind);
        Assert.True(change.OtherDevice);
        Assert.Equal(AuditChangeKind.Worse, Assert.Single(AuditComparison.Compare(older, sameScreen)).Kind);

        // Un résumé écrit avant ce champ ne dit pas quel appareil : comparé comme avant.
        Assert.Equal(AuditChangeKind.Worse, Assert.Single(AuditComparison.Compare(oldSummary, newer)).Kind);
    }

    /// <summary>Un changement porte la marque « voulu » de l'audit le plus récent, et d'elle seule.</summary>
    [Fact]
    public void A_change_says_whether_the_newer_audit_marks_it_as_wanted()
    {
        static SnapshotFinding Marked(string id, FindingStatus status, bool wanted) => new(id, "M01", id, status, Acknowledged: wanted);
        var older = new AuditSnapshot(Day, "1", 70, [Marked("a", FindingStatus.Ok, false), Marked("b", FindingStatus.Ok, true)], MausVersion: "1");
        var newer = new AuditSnapshot(Day.AddDays(1), "1", 70, [Marked("a", FindingStatus.Problem, true), Marked("b", FindingStatus.Problem, false), Marked("c", FindingStatus.Warning, true)], MausVersion: "1");

        var wanted = AuditComparison.Compare(older, newer).Where(c => c.Acknowledged).Select(c => c.FindingId);

        Assert.Equal(["a", "c"], wanted.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_device_of_a_finding_is_kept_in_the_summary()
    {
        var path = Path.Combine(_folder, "audit-snapshots.json");
        var store = new AuditSnapshotStore(path);
        var finding = new Finding { Id = "M11.disk-0-health", Title = "Santé", Status = FindingStatus.Ok, Explanation = "e", MeasuredItem = "CT500P2SSD8" };

        store.Add(AuditSnapshot.From([new ModuleResult("M11", "Santé", [finding], TimeSpan.Zero)], "1", Day));

        Assert.Equal("CT500P2SSD8", Assert.Single(store.Load()).Findings.Single().Item);
    }

    [Fact]
    public void Store_keeps_the_last_twelve_audits_and_survives_a_damaged_file()
    {
        var path = Path.Combine(_folder, "audit-snapshots.json");
        var store = new AuditSnapshotStore(path);
        Assert.Empty(store.Load());

        for (var i = 0; i < 15; i++)
        {
            store.Add(new AuditSnapshot(Day.AddDays(i), "1", i, [F("a", FindingStatus.Problem)]));
        }

        var kept = store.Load();
        Assert.Equal(12, kept.Count);
        Assert.Equal(14, kept[^1].Score);
        Assert.Equal(FindingStatus.Problem, kept[0].Findings[0].Status);

        File.WriteAllText(path, "{ abîmé");
        Assert.Empty(store.Load());
        Assert.Single(store.Add(Audit(findings: [])));
    }

    /// <summary>Une marque posée ou retirée après un audit change le résumé de cet audit, et lui seul ; l'état constaté reste.</summary>
    [Fact]
    public void A_mark_set_after_an_audit_is_kept_in_its_summary_only()
    {
        var path = Path.Combine(_folder, "marques.json");
        var store = new AuditSnapshotStore(path);
        var finding = Finding("a", FindingStatus.Problem);
        store.Add(Audit(findings: [F("a", FindingStatus.Problem)]));
        store.Add(Audit(findings: [F("a", FindingStatus.Problem), F("b", FindingStatus.Ok)]) with { At = Day.AddDays(1) });
        var last = store.Load()[^1];

        var kept = store.KeepMarks(last, [Module(finding with { Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Problem })], []);
        Assert.Equal([false, true], kept.Select(s => s.Findings[0].Acknowledged));
        Assert.Equal([false, true], store.Load().Select(s => s.Findings[0].Acknowledged));
        Assert.All(store.Load(), s => Assert.Equal(FindingStatus.Problem, s.Findings[0].Status));
        Assert.False(store.Load()[^1].Findings[1].Acknowledged);

        store.KeepMarks(last, [Module(finding)], []);
        Assert.All(store.Load(), s => Assert.False(s.Findings[0].Acknowledged));
    }

    /// <summary>
    /// Marque posée après un audit de la semaine, depuis une fenêtre qui montre un audit plus ancien : la carte de la semaine la suit si le
    /// constat relu est resté dans l'état que cet audit a noté, sur le même appareil. Son résumé gardé ne change jamais.
    /// </summary>
    [Theory]
    [InlineData(2, FindingStatus.Problem, FindingStatus.Problem, null, true)]
    [InlineData(0, FindingStatus.Problem, FindingStatus.Problem, null, false)] // marque plus ancienne que l'audit de la semaine
    [InlineData(2, FindingStatus.Problem, FindingStatus.Warning, null, false)] // la semaine a noté un autre état
    [InlineData(2, FindingStatus.Warning, FindingStatus.Problem, null, false)] // relu dans un autre état
    [InlineData(2, FindingStatus.Problem, FindingStatus.Problem, "autre appareil", false)]
    public void A_mark_set_after_the_weekly_audit_counts_for_its_card_only_in_the_same_state(int markedDay, FindingStatus readAgain, FindingStatus ofTheWeek, string? itemOfTheWeek, bool wanted)
    {
        var store = new AuditSnapshotStore(Path.Combine(_folder, "marques-semaine.json"));
        store.Add(Audit(findings: [F("a", FindingStatus.Problem)]));
        store.Add(Audit(findings: [F("a", ofTheWeek) with { Item = itemOfTheWeek }]) with { At = Day.AddDays(1), Weekly = true });
        var finding = Finding("a", FindingStatus.Info) with { AcknowledgedFrom = readAgain };

        store.KeepMarks(store.Load()[0], [Module(finding)], [new Acknowledgement("a", null, Day.AddDays(markedDay).AddHours(1))]);

        var kept = store.Load();
        Assert.True(kept[0].Findings[0].Acknowledged);
        Assert.False(kept[1].Findings[0].Acknowledged);
        Assert.Equal(wanted, kept[1].WithLaterMarksOf(kept).Findings[0].Acknowledged);

        // Marque retirée : le constat est signalé de nouveau.
        store.KeepMarks(kept[0], [Module(finding with { Status = readAgain, AcknowledgedFrom = null })], []);
        kept = store.Load();
        Assert.Null(kept[0].Findings[0].WantedAt);
        Assert.False(kept[1].WithLaterMarksOf(kept).Findings[0].Acknowledged);
    }

    /// <summary>Fichier absent ou abîmé : la marque n'y écrit rien, et ce qui restait lisible à la main n'est pas perdu.</summary>
    [Fact]
    public void A_mark_never_rewrites_a_damaged_history_nor_creates_one()
    {
        var path = Path.Combine(_folder, "marques.json");
        var store = new AuditSnapshotStore(path);
        ModuleResult[] results = [Module(Finding("a", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Problem })];
        Assert.Empty(store.KeepMarks(Audit(), results, []));
        Assert.False(File.Exists(path));

        Directory.CreateDirectory(_folder);
        File.WriteAllText(path, "{ abîmé");
        Assert.Throws<IOException>(() => store.KeepMarks(Audit(), results, []));
        Assert.Equal("{ abîmé", File.ReadAllText(path));
    }

    [Fact]
    public void The_last_audit_of_each_earlier_month_stays_when_newer_audits_fill_the_list()
    {
        var store = new AuditSnapshotStore(Path.Combine(_folder, "audit-snapshots.json"));
        var may = new DateTimeOffset(2026, 5, 2, 12, 0, 0, TimeSpan.Zero);
        store.Add(new AuditSnapshot(may, "1", 40, []));
        store.Add(new AuditSnapshot(may.AddDays(10), "1", 50, []));
        for (var i = 0; i < 14; i++)
        {
            store.Add(new AuditSnapshot(Day.AddDays(i), "1", i, []));
        }

        // Mai garde son dernier audit ; juin, déjà présent dans les douze derniers, n'en garde pas un de plus.
        var kept = store.Load();
        Assert.Equal(13, kept.Count);
        Assert.Equal(50, kept[0].Score);
        Assert.Equal(2, kept[1].Score);
    }

    [Fact]
    public void Earlier_months_are_kept_for_a_year_at_most()
    {
        var store = new AuditSnapshotStore(Path.Combine(_folder, "audit-snapshots.json"));
        for (var i = 0; i < 30; i++)
        {
            store.Add(new AuditSnapshot(new DateTimeOffset(2024, 1, 15, 12, 0, 0, TimeSpan.Zero).AddMonths(i), "1", i, []));
        }

        // Un audit par mois : les douze derniers, puis les douze mois d'avant.
        var kept = store.Load();
        Assert.Equal(24, kept.Count);
        Assert.Equal(6, kept[0].Score);
    }

    [Fact]
    public void Weekly_summaries_never_push_out_the_audits_to_compare()
    {
        var store = new AuditSnapshotStore(Path.Combine(_folder, "audit-snapshots.json"));
        for (var i = 0; i < 12; i++)
        {
            store.Add(new AuditSnapshot(Day.AddDays(i), "1", i, []));
        }

        for (var i = 0; i < AuditSnapshotStore.KeepWeekly + 2; i++)
        {
            store.Add(new AuditSnapshot(Day.AddDays(20 + i), "1", AuditSnapshot.NoScore, [], Weekly: true));
        }

        var kept = store.Load();
        Assert.Equal(12, kept.Count(s => !s.Weekly));
        Assert.Equal(AuditSnapshotStore.KeepWeekly, kept.Count(s => s.Weekly));
        Assert.Equal(13, AuditSnapshotStore.KeepWeekly); // un trimestre : ce qui est apparu pendant une longue absence reste daté
        Assert.True(kept[^1].Weekly);
        Assert.False(kept[^1].HasScore);
    }

    [Fact]
    public void A_summary_written_before_these_fields_still_reads()
    {
        var path = Path.Combine(_folder, "audit-snapshots.json");
        Directory.CreateDirectory(_folder);
        File.WriteAllText(path, """[{"At":"2026-11-01T09:00:00+00:00","Build":"1","Score":80,"Findings":[{"Id":"a","ModuleId":"M01","Title":"a","Status":"Problem"}],"IsPartial":false}]""");

        var read = Assert.Single(new AuditSnapshotStore(path).Load());

        Assert.False(read.Weekly);
        Assert.True(read.HasScore);
        Assert.False(read.Findings[0].Acknowledged);
    }

    /// <summary>Les choix que suit un audit restent dans son résumé ; celui d'une version plus récente, que MAUS ne connaît pas, se relit aussi.</summary>
    [Fact]
    public void The_choices_of_an_audit_are_kept_and_an_unknown_one_still_reads()
    {
        var path = Path.Combine(_folder, "audit-snapshots.json");
        var store = new AuditSnapshotStore(path);
        store.Add(AuditSnapshot.From([Module(Finding("a", FindingStatus.Ok))], "1", Day));
        Assert.DoesNotContain("LaptopChoice", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.DoesNotContain("GameProfile", File.ReadAllText(path), StringComparison.Ordinal);
        store.Add(AuditSnapshot.From([Module(Finding("a", FindingStatus.Ok))], "1", Day.AddDays(1), UserPreferences.Default));
        store.Add(AuditSnapshot.ForWeeklyAudit([Module(Finding("a", FindingStatus.Ok))], "1", Day.AddDays(2), elevated: true, UserPreferences.Default with { LaptopPower = LaptopPowerChoice.Battery, GameBarProfile = 2 }));

        Assert.Equal([(null, null), ("NotChosen", 0), ("Battery", 2)], store.Load().Select(s => (s.LaptopChoice, s.GameProfile)));

        File.WriteAllText(path, File.ReadAllText(path).Replace("\"Battery\"", "\"UnChoixDeDemain\"", StringComparison.Ordinal));
        Assert.Equal([null, "NotChosen", "UnChoixDeDemain"], store.Load().Select(s => s.LaptopChoice));
    }

    private static ModuleResult Module(params Finding[] findings) => new("M01", "Module", findings, TimeSpan.Zero);

    [Fact]
    public void Weekly_summary_keeps_no_partial_score()
    {
        var read = Module(Finding("a", FindingStatus.Problem));

        var withoutRights = AuditSnapshot.ForWeeklyAudit([read], "1", Day, elevated: false);
        Assert.True(withoutRights.Weekly);
        Assert.False(withoutRights.IsPartial);
        Assert.False(withoutRights.HasScore);
        Assert.Equal("a", Assert.Single(withoutRights.Findings).Id);

        var withRights = AuditSnapshot.ForWeeklyAudit([read], "1", Day, elevated: true);
        Assert.True(withRights.Weekly);
        Assert.True(withRights.HasScore);

        // Un module en erreur : ce qui a été lu est gardé, et le résumé se dit partiel.
        var failed = new ModuleResult("M02", "En panne", [], TimeSpan.Zero, "délai dépassé");
        var partial = AuditSnapshot.ForWeeklyAudit([read, failed], "1", Day, elevated: false);
        Assert.True(partial is { Weekly: true, IsPartial: true, HasScore: false });
        Assert.Equal("a", Assert.Single(partial.Findings).Id);
        Assert.True(AuditSnapshot.ForWeeklyAudit([read, failed], "1", Day, elevated: true).IsPartial);
    }

    [Fact]
    public void Only_the_latest_partial_weekly_summary_is_kept_beside_the_complete_ones()
    {
        var store = new AuditSnapshotStore(Path.Combine(_folder, "audit-snapshots.json"));
        for (var i = 0; i < 8; i++)
        {
            store.Add(new AuditSnapshot(Day.AddDays(i), "1", AuditSnapshot.NoScore, [], IsPartial: i % 2 == 1, Weekly: true));
        }

        Assert.Equal([0, 2, 4, 6, 7], store.Load().Select(s => (s.At - Day).Days));
    }

    [Fact]
    public void A_finding_marked_wanted_keeps_its_status_and_says_it_is_acknowledged()
    {
        var wanted = Finding("a", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Problem };

        var kept = Assert.Single(AuditSnapshot.From([Module(wanted)], "1", Day).Findings);

        Assert.Equal(FindingStatus.Problem, kept.Status);
        Assert.True(kept.Acknowledged);
    }

    private static Finding Finding(string id, FindingStatus status, Dictionary<string, double>? measures = null) =>
        new() { Id = id, Title = id, Status = status, Explanation = "x", Measures = measures };

    [Fact]
    public void Update_card_is_due_only_when_something_is_pending()
    {
        Assert.False(UpdateReadiness.IsDue([Finding(UpdateReadiness.PendingId, FindingStatus.Ok), Finding(UpdateReadiness.OptionalId, FindingStatus.Info, new() { [UpdateReadiness.CountMeasure] = 0 })]));
        Assert.False(UpdateReadiness.IsDue([Finding(UpdateReadiness.PendingId, FindingStatus.Unknown)]));
        Assert.True(UpdateReadiness.IsDue([Finding(UpdateReadiness.PendingId, FindingStatus.Warning)]));
        Assert.True(UpdateReadiness.IsDue([Finding(UpdateReadiness.OptionalId, FindingStatus.Info, new() { [UpdateReadiness.CountMeasure] = 2 })]));
    }

    [Fact]
    public void Measures_are_kept_once_a_day_and_only_for_known_quantities()
    {
        var results = new[]
        {
            new ModuleResult("M11", "M11", [Finding("disk", FindingStatus.Ok, new() { [MeasureHistory.Wear] = 12, [MeasureHistory.Temperature] = 41, [UpdateReadiness.CountMeasure] = 3 })], TimeSpan.Zero),
        };

        var first = MeasureHistory.FromAudit(results, [], Day);
        Assert.Equal(2, first.Count);
        Assert.Contains(first, e => e.Kind == "measure:disk:wear" && e.Score == 12);
        Assert.EndsWith(" (usure)", first.Single(e => e.Kind == "measure:disk:wear").Detail, StringComparison.Ordinal);
        Assert.Empty(MeasureHistory.FromAudit(results, first, Day.AddHours(1)));
        Assert.Equal(2, MeasureHistory.FromAudit(results, first, Day.AddDays(1)).Count);

        // Le nom de la pièce suit la mesure ; un disque remplacé le jour même est noté aussi.
        ModuleResult[] Named(string item) => [results[0] with { Findings = [results[0].Findings[0] with { MeasuredItem = item, Title = item }] }];
        var named = MeasureHistory.FromAudit(Named("SSD A"), [], Day);
        Assert.All(named, e => Assert.Equal("SSD A", e.Item));
        Assert.Empty(MeasureHistory.FromAudit(Named("SSD A"), named, Day.AddHours(1)));
        Assert.Equal(2, MeasureHistory.FromAudit(Named("SSD B"), named, Day.AddHours(1)).Count);

        Assert.Equal("°C", ScoreTrends.Unit("measure:disk:temperature"));
        Assert.Equal("%", ScoreTrends.Unit("measure:disk:wear"));
    }

    private sealed class Stub(string id) : IAuditModule
    {
        public string Id => id;

        public string Title => id;

        public int Order => 1;

        public TimeSpan Timeout => TimeSpan.FromSeconds(5);

        public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Finding>>([new Finding { Id = id + ".x", Title = "x", Status = FindingStatus.Problem, Severity = Severity.High, Explanation = "x" }]);
    }

    [Fact]
    public async Task A_skipped_module_is_reported_as_not_checked_and_the_score_is_partial()
    {
        var results = await new AuditEngine([new Stub("M01"), new Stub("M02")]).RunAsync(TestContext.Create(), skip: ["M02"]);

        Assert.Single(results.Single(r => r.ModuleId == "M01").Findings);
        var skipped = results.Single(r => r.ModuleId == "M02");
        Assert.Empty(skipped.Findings);
        Assert.NotNull(skipped.Error);
        Assert.True(HealthScore.Explain(results).IsPartial);
    }

    private sealed class Answer(bool yes) : IEngineConfirmation
    {
        public int Asked { get; private set; }

        public bool Confirm(string title, string message)
        {
            Asked++;
            return yes;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unticking_a_module_waits_for_the_engine_window(bool yes)
    {
        var store = new MemoryPreferencesStore();
        using var engine = new LocalMausEngine(new AuditEngine([new Stub("M01")]), () => TestContext.Create(), preferences: store, journal: new InMemoryJournalStore()) { Confirmation = new Answer(yes) };

        var state = await engine.SavePreferencesAsync(UserPreferences.Default with { SkippedModules = ["M01"] }, CancellationToken.None);

        Assert.Equal(yes, state.NotSaved is null);
        Assert.Equal(yes ? ["M01"] : [], store.Load().SkippedModules);
    }

    private sealed class RefusingMachine : IMachinePreferences
    {
        public bool IsAvailable => true;

        public UserPreferences Load() => UserPreferences.Default;

        public void Save(UserPreferences preferences) => throw new PreferencesNotSavedException("refusé", UserPreferences.Default);
    }

    [Fact]
    public void A_refused_protected_choice_never_stays_in_the_user_file_but_display_choices_do()
    {
        var user = new FilePreferencesStore(_folder, new UserDirectoryProtector(), _ => { });
        var store = new SplitPreferencesStore(user, new RefusingMachine());

        Assert.Throws<PreferencesNotSavedException>(() => store.Save(UserPreferences.Default with { SkippedModules = ["M19"], Theme = ThemeChoice.Dark }));

        Assert.Empty(user.Load().SkippedModules);
        Assert.Equal(ThemeChoice.Dark, user.Load().Theme);
    }

    [Fact]
    public void Skipped_module_list_is_bounded_on_the_channel()
    {
        Assert.NotNull(EngineServer.CheckedPreferences(UserPreferences.Default with { SkippedModules = ["M19"] }));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { SkippedModules = [.. Enumerable.Range(0, 501).Select(i => "M" + i)] }));
        Assert.Throws<EngineException>(() => EngineServer.CheckedPreferences(UserPreferences.Default with { SkippedModules = ["M\n"] }));
    }
}
