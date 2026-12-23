using System.Reflection;
using Maus.App.Appearance;
using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using Maus.Core.Workshop;
using Maus.Tests;

namespace Maus.App.Tests;

/// <summary>Audit sans droits, dernier audit retrouvé à l'ouverture, liste « Que se passe-t-il ? » (0.8.6).</summary>
public sealed class LimitedAuditTests
{
    private static readonly DateTimeOffset Day = DateTimeOffset.Now.AddDays(-3);

    private static readonly string[] NeedAudit = ["Mon PC démarre lentement", "Mon PC se réveille la nuit", "La batterie se vide vite", "Une mise à jour de Windows ne s'installe pas", "Le son, le Bluetooth ou un appareil ne marche plus", "Mon PC est-il bien protégé ?", "Je veux demander de l'aide"];

    private static readonly string[] NeedNoAudit = ["Mon PC est lent", "Mon PC chauffe ou souffle fort", "Mon PC a planté ou s'est éteint tout seul", "La barre des tâches ne répond plus", "Je n'ai plus de place sur le disque", "Internet rame", "Le son craque ou les jeux saccadent"];

    private static TestBench Limited(params PlannedChange[] plan)
    {
        var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a"), TestBench.Finding("M06.gris", FindingStatus.Unknown)], TimeSpan.Zero));
        bench.Plan.AddRange(plan);
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        return bench;
    }

    /// <summary>Ce qui passe par le moteur, hors lecture de la tâche de la semaine : elle ne demande jamais d'autorisation.</summary>
    private static List<string> Asked(TestBench bench) => [.. bench.Fake.Calls.Where(c => c != nameof(IMausEngine.GetScheduleAsync))];

    private static SnapshotFinding Kept(string id, FindingStatus status, bool wanted = false) => new(id, "M06", "Titre de " + id, status, null, wanted);

    // ----- Audit sans droits -----

    [Fact]
    public void A_limited_audit_calls_nothing_but_the_audit_and_keeps_nothing() => UiThread.Run(async () =>
    {
        using var bench = Limited(TestBench.Change("M06.a"));

        Assert.True(await bench.ViewModel.RunAuditAsync());

        // Plan, journal, relance d'un module : chacun demanderait une autorisation.
        Assert.Equal(["RunAuditAsync"], Asked(bench));
        Assert.True(bench.ViewModel.IsLimitedAudit);
        Assert.Empty(bench.ViewModel.Changes);
        Assert.Empty(bench.HistoryFiles);
        Assert.Empty(bench.ViewModel.HealthTrend);
    });

    [Fact]
    public void A_healthy_pc_with_only_optimizations_is_told_so_and_a_warning_removes_it() => UiThread.Run(async () =>
    {
        using var optional = new TestBench();
        optional.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Improvable)], TimeSpan.Zero));
        await optional.ViewModel.RunAuditAsync();
        Assert.True(optional.ViewModel.OnlyOptionalLeft);
        Assert.False(optional.ViewModel.NothingToHandle);

        using var watched = new TestBench();
        watched.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Improvable), TestBench.Finding("M06.b", FindingStatus.Warning)], TimeSpan.Zero));
        await watched.ViewModel.RunAuditAsync();
        Assert.False(watched.ViewModel.OnlyOptionalLeft);

        using var calm = new TestBench();
        calm.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Ok)], TimeSpan.Zero));
        await calm.ViewModel.RunAuditAsync();
        Assert.True(calm.ViewModel.NothingToHandle);
        Assert.False(calm.ViewModel.OnlyOptionalLeft);
    });

    [Theory]
    [InlineData(FindingStatus.Ok, Tone.Mint)]
    [InlineData(FindingStatus.Info, Tone.Grey)] // Sauvegarde présente, date non lue : ni verte, ni en avertissement.
    [InlineData(FindingStatus.Warning, Tone.Sand)]
    [InlineData(FindingStatus.Unknown, Tone.Sand)]
    public void The_green_tick_before_an_update_is_kept_for_what_was_checked(FindingStatus status, Tone tone) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M03", "Windows Update", [TestBench.Finding(UpdateReadiness.PendingId, FindingStatus.Warning)], TimeSpan.Zero));
        bench.Results.Add(new("M19", "Sauvegarde", [TestBench.Finding("M19.personal-files", status)], TimeSpan.Zero));

        await bench.ViewModel.RunAuditAsync();

        var row = bench.ViewModel.ReadinessRows.Single(r => r.Text.StartsWith("Sauvegarde", StringComparison.Ordinal));
        Assert.Equal(tone, row.Tone);
        Assert.Equal(status == FindingStatus.Ok, row.Icon == "\uE73E");
    });

    [Fact]
    public void Reassuring_banners_are_limited_to_what_was_read() => UiThread.Run(async () =>
    {
        Assert.StartsWith(TestBench.Shown("Dans ce qui a pu être lu : "), Ui.NothingToHandleInRead, StringComparison.Ordinal);
        Assert.StartsWith(TestBench.Shown("Dans ce qui a pu être lu : "), Ui.OnlyOptionalLeftInRead, StringComparison.Ordinal);

        // Audit limité (sans droits) : un contrôle non lu.
        using var limited = new TestBench();
        limited.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Improvable), TestBench.Finding("M06.gris", FindingStatus.Unknown)], TimeSpan.Zero));
        limited.Snapshot = limited.Snapshot with { IsElevated = false };
        await limited.ViewModel.RunAuditAsync();
        Assert.True(limited.ViewModel.OnlyOptionalLeft);
        Assert.True(limited.ViewModel.SomethingUnread);
        Assert.True(limited.ViewModel.ShowOnlyOptionalLeftInRead);
        Assert.False(limited.ViewModel.ShowOnlyOptionalLeft);

        // Un module en erreur n'a aucun constat : il ne doit pas laisser croire que tout a été vu.
        using var failed = new TestBench();
        failed.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Ok)], TimeSpan.Zero));
        failed.Results.Add(new("M07", "Confidentialité", [], TimeSpan.Zero, "Erreur inattendue"));
        await failed.ViewModel.RunAuditAsync();
        Assert.True(failed.ViewModel.NothingToHandle);
        Assert.True(failed.ViewModel.ShowNothingToHandleInRead);
        Assert.False(failed.ViewModel.ShowNothingToHandle);

        // Audit complet, tout lu : les bandeaux habituels, en vert.
        using var complete = new TestBench();
        complete.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Ok)], TimeSpan.Zero));
        await complete.ViewModel.RunAuditAsync();
        Assert.False(complete.ViewModel.SomethingUnread);
        Assert.True(complete.ViewModel.ShowNothingToHandle);
        Assert.False(complete.ViewModel.ShowNothingToHandleInRead);

        using var optional = new TestBench();
        optional.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Improvable)], TimeSpan.Zero));
        await optional.ViewModel.RunAuditAsync();
        Assert.True(optional.ViewModel.ShowOnlyOptionalLeft);
        Assert.False(optional.ViewModel.ShowOnlyOptionalLeftInRead);
    });

    [Fact]
    public void A_limited_audit_says_its_score_is_partial_in_plain_words() => UiThread.Run(async () =>
    {
        using var bench = Limited();

        await bench.ViewModel.RunAuditAsync();

        Assert.True(bench.ViewModel.HasScore);
        Assert.True(bench.ViewModel.IsScorePartial);
        Assert.Equal("partiel", bench.ViewModel.ScoreWord);
        Assert.Contains("Score partiel", bench.ViewModel.ScorePartialNote, StringComparison.Ordinal);
        Assert.Contains("1 contrôle non lu", bench.ViewModel.ScorePartialNote, StringComparison.Ordinal);
        Assert.Contains("« voulu » compte comme le reste", bench.ViewModel.ScorePartialNote, StringComparison.Ordinal);
        Assert.False(bench.ViewModel.IsAllGreen);
        Assert.Contains("sans droits", bench.ViewModel.StatusText, StringComparison.Ordinal);
    });

    [Fact]
    public void A_limited_audit_does_not_pretend_there_is_nothing_to_fix() => UiThread.Run(async () =>
    {
        using var bench = Limited(TestBench.Change("M06.a"));
        // Fenêtre sans droits, moteur à la demande pas encore lancé, même quand les tests tournent en administrateur (GitHub Actions).
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ => Task.FromResult(new ElevatedEngineSession(bench.Engine, () => false)));
        EngineHost.Current = onDemand;

        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.SelectedTab = MainViewModel.TabFindings;

        Assert.Equal(0, bench.ViewModel.JourneyStep);
        Assert.Contains("sans droits", bench.ViewModel.ChangesSummary, StringComparison.Ordinal);
        Assert.Contains("sans droits", bench.ViewModel.NextStepText, StringComparison.Ordinal);
        Assert.DoesNotContain("Rien à corriger", bench.ViewModel.NextStepTitle, StringComparison.Ordinal);
        Assert.False(bench.ViewModel.HasProposedChanges);
        Assert.False(bench.ViewModel.CanApply);
        Assert.True(bench.ViewModel.IsBlocked);
        Assert.Contains("Toutes les fonctionnalités", bench.ViewModel.BlockingReason, StringComparison.Ordinal);
        Assert.Empty(bench.ViewModel.BestFixes);
        Assert.DoesNotContain(bench.ViewModel.PriorityFindings, f => f.CanFix);
    });

    /// <summary>0.8.7.1 : une fois les droits ouverts, le bouton « Toutes les fonctionnalités » a disparu ; il ne reste qu'à relancer l'audit.</summary>
    [Fact]
    public void Once_the_rights_are_open_a_limited_audit_only_asks_to_run_the_audit_again() => UiThread.Run(async () =>
    {
        using var bench = Limited(TestBench.Change("M06.a"));
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ => Task.FromResult(new ElevatedEngineSession(bench.Engine, () => false)));
        EngineHost.Current = onDemand;
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.SelectedTab = MainViewModel.TabFindings;
        Assert.Contains("Toutes les fonctionnalités", bench.ViewModel.NextStepText, StringComparison.Ordinal);
        Assert.Contains("Toutes les fonctionnalités", bench.ViewModel.ChangesSummary, StringComparison.Ordinal);

        await onDemand.EnsureElevatedAsync(CancellationToken.None);

        foreach (var text in new[] { bench.ViewModel.NextStepTitle, bench.ViewModel.NextStepText, bench.ViewModel.ChangesSummary })
        {
            Assert.DoesNotContain("Toutes les fonctionnalités", text, StringComparison.Ordinal);
            Assert.Contains("relancez l'audit", text, StringComparison.Ordinal);
        }
    });

    [Fact]
    public void A_managed_pc_keeps_its_own_reason_in_a_limited_audit() => UiThread.Run(async () =>
    {
        using var bench = Limited();
        bench.Snapshot = bench.Snapshot with { Hardware = new HardwareProfile { FormFactor = FormFactor.Desktop, IsManaged = true }, BlockingReason = "PC géré" };

        await bench.ViewModel.RunAuditAsync();

        Assert.Equal("PC géré", bench.ViewModel.BlockingReason);
    });

    [Fact]
    public void An_unknown_management_keeps_its_own_reason_in_a_limited_audit() => UiThread.Run(async () =>
    {
        using var bench = Limited();
        bench.Snapshot = bench.Snapshot with { Hardware = new HardwareProfile { FormFactor = FormFactor.Desktop, ManagementUnknown = true }, BlockingReason = "gestion inconnue" };

        await bench.ViewModel.RunAuditAsync();

        Assert.Equal("gestion inconnue", bench.ViewModel.BlockingReason);
    });

    [Fact]
    public void A_limited_audit_asks_no_laptop_question_and_leaves_the_wanted_marks_alone() => UiThread.Run(async () =>
    {
        using var bench = Limited();
        bench.Results[0] = new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Improvable }], TimeSpan.Zero);
        var mark = new Acknowledgement("M06.a", "valeur lue en anglais", DateTimeOffset.Now, "xx");
        var preferences = UserPreferences.Default with { Acknowledged = [mark] };
        bench.Store.Save(preferences);
        bench.Snapshot = bench.Snapshot with { Hardware = new HardwareProfile { FormFactor = FormFactor.Laptop }, Preferences = preferences };

        await bench.ViewModel.RunAuditAsync();

        Assert.Equal(0, bench.LaptopQuestions);
        Assert.Equal(mark, Assert.Single(bench.Store.Load().Acknowledged));
    });

    [Fact]
    public void The_same_audit_with_rights_asks_the_laptop_question_and_never_rewrites_a_mark_of_another_language() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Improvable }], TimeSpan.Zero));
        var mark = new Acknowledgement("M06.a", "valeur lue en anglais", DateTimeOffset.Now, "xx");
        var preferences = UserPreferences.Default with { Acknowledged = [mark] };
        bench.Store.Save(preferences);
        bench.Snapshot = bench.Snapshot with { Hardware = new HardwareProfile { FormFactor = FormFactor.Laptop }, Preferences = preferences };

        await bench.ViewModel.RunAuditAsync();

        // Depuis la 0.8.7.1, une marque d'une autre langue n'est plus réécrite en silence : l'utilisateur la repose lui-même.
        Assert.Equal(1, bench.LaptopQuestions);
        Assert.Equal(mark, Assert.Single(bench.Store.Load().Acknowledged));
    });

    [Fact]
    public void With_the_full_engine_running_nothing_changes() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        bench.Plan.Add(TestBench.Change("M06.a"));

        await bench.ViewModel.RunAuditAsync();

        Assert.False(bench.ViewModel.IsLimitedAudit);
        Assert.False(bench.ViewModel.IsScorePartial);
        Assert.Contains("PlanAsync", bench.Fake.Calls);
        Assert.Contains("BrowseJournalAsync", bench.Fake.Calls);
        Assert.Single(bench.ViewModel.Changes);
        Assert.Single(bench.KeptSnapshots);
        Assert.Single(bench.ViewModel.HealthTrend);
        Assert.False(bench.ViewModel.IsBlocked);
    });

    [Fact]
    public void The_what_changed_card_says_an_audit_without_rights_is_not_kept() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Snapshot = bench.Snapshot with { IsElevated = false };

        await bench.ViewModel.RunAuditAsync();

        Assert.Contains("n'est pas gardé", bench.ViewModel.WhatChangedEmpty, StringComparison.Ordinal);
        Assert.Contains("«\u00A0Toutes les fonctionnalités\u00A0»", bench.ViewModel.WhatChangedEmpty, StringComparison.Ordinal);
    });

    [Fact]
    public void Rights_closed_right_after_the_audit_never_call_the_engine_again() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        bench.Plan.Add(TestBench.Change("M06.a"));
        bench.Snapshot = bench.Snapshot with { Hardware = new HardwareProfile { FormFactor = FormFactor.Laptop } };
        bench.ViewModel.CanReadJournalSilently = () => false;

        Assert.True(await bench.ViewModel.RunAuditAsync());

        Assert.True(bench.ViewModel.IsLimitedAudit);
        Assert.Contains("droits refermés", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Equal([nameof(IMausEngine.RunAuditAsync)], Asked(bench));
        Assert.Empty(bench.ViewModel.Changes);
        Assert.Empty(bench.KeptSnapshots);
        Assert.Equal(0, bench.LaptopQuestions);
    });

    [Fact]
    public void A_limited_audit_after_a_full_one_drops_its_fixes_and_its_comparison() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        bench.Plan.Add(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        await bench.ViewModel.RunAuditAsync();
        Assert.True(bench.ViewModel.HasComparison);
        bench.Fake.Calls.Clear();
        bench.Snapshot = bench.Snapshot with { IsElevated = false };

        await bench.ViewModel.RunAuditAsync();

        Assert.Equal(["RunAuditAsync"], Asked(bench));
        Assert.Empty(bench.ViewModel.Changes);
        Assert.False(bench.ViewModel.HasComparison);
        Assert.Equal(2, bench.KeptSnapshots.Count);

        // Le moteur revient : un nouvel audit retrouve tout.
        bench.Snapshot = bench.Snapshot with { IsElevated = true };
        await bench.ViewModel.RunAuditAsync();

        Assert.False(bench.ViewModel.IsLimitedAudit);
        Assert.Single(bench.ViewModel.Changes);
        Assert.False(bench.ViewModel.IsBlocked);
    });

    [Fact]
    public void A_choice_after_a_limited_audit_relaunches_no_module() => UiThread.Run(async () =>
    {
        using var bench = Limited();
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Calls.Clear();

        bench.ViewModel.GameBarChoice = bench.ViewModel.GameBarOptions[3];
        await Task.Delay(100);

        Assert.DoesNotContain("RunModuleAsync", bench.Fake.Calls);
        Assert.DoesNotContain("PlanAsync", bench.Fake.Calls);
        Assert.Equal(3, bench.Store.Load().GameBarProfile);
    });

    [Fact]
    public void Fixes_checked_by_an_audit_without_rights_stay_unverified_and_ask_nothing_more() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        bench.Plan.Add(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.Changes[0].IsSelected = true;
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            // Le moteur s'arrête juste après les corrections.
            bench.Snapshot = bench.Snapshot with { IsElevated = false };
            return new ApplyResult(
                new JournalSession { Id = "s1", CreatedAt = DateTimeOffset.Now },
                [.. ((IReadOnlyList<string>)args[0]!).Select(id => new ChangeOutcome(id, id, ChangeStatus.Applied, "fait"))],
                null);
        };
        bench.Fake.Calls.Clear();

        await bench.ViewModel.ApplyAsync();

        Assert.Equal(["ApplyAsync", "RunAuditAsync"], Asked(bench));
        Assert.Contains("n'a pas pu", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void The_real_on_demand_engine_never_starts_for_a_limited_audit() => UiThread.Run(async () =>
    {
        // TestBench pose ses propres fichiers ; ici, seul le moteur change.
        using var bench = Limited(TestBench.Change("M06.a"));
        var starts = 0;
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ =>
        {
            starts++;
            throw new EngineDeclinedException("autorisation demandée");
        });
        EngineHost.Current = onDemand;
        var folder = Directory.CreateTempSubdirectory("maus-vm-limite-").FullName;
        try
        {
            var viewModel = new MainViewModel(new AuditHistories(
                new BenchmarkHistory(Path.Combine(folder, "health.json")),
                new BenchmarkHistory(Path.Combine(folder, "measures.json")),
                new AuditSnapshotStore(Path.Combine(folder, "snapshots.json"))))
            {
                Engine = onDemand,
                PreferencesStore = bench.Store,
                Confirm = (_, _) => false,
                AskLaptopChoice = _ => null,
            };

            Assert.True(await viewModel.RunAuditAsync());

            Assert.Equal(0, starts);
            Assert.True(viewModel.IsLimitedAudit);
            Assert.Equal(["RunAuditAsync"], Asked(bench));
            viewModel.Shutdown();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    // ----- Dernier audit retrouvé à l'ouverture -----

    [Fact]
    public void Someone_who_never_audited_still_sees_the_first_step() => UiThread.Run(() =>
    {
        using var bench = new TestBench();

        Assert.False(bench.ViewModel.ShowLastAudit);
        Assert.False(bench.ViewModel.IsPastScore);
        Assert.Equal(1, bench.ViewModel.JourneyStep);
        Assert.Contains("Étape 1", bench.ViewModel.NextStepTitle, StringComparison.Ordinal);
        Assert.Equal("lancez l'audit", bench.ViewModel.ScoreWord);
        Assert.Equal("—", bench.ViewModel.ScoreText);
        Assert.Equal("Lancer l'audit", bench.ViewModel.HomeAuditLabel);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_last_audit_comes_back_dated_and_never_as_the_current_state() => UiThread.Run(() =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "26200.1000", 72,
        [
            Kept("M06.bleu", FindingStatus.Improvable),
            Kept("M06.orange", FindingStatus.Warning),
            Kept("M06.rouge", FindingStatus.Problem),
            Kept("M06.gris", FindingStatus.Unknown),
            Kept("M06.voulu", FindingStatus.Problem, wanted: true),
        ]));
        var model = bench.ViewModel;

        // L'état actuel reste inconnu : le score affiché est celui d'avant, en gris, avec sa date.
        Assert.Empty(bench.Fake.Calls);
        Assert.False(model.HasAudit);
        Assert.False(model.HasScore);
        Assert.Equal(-1, model.Score);
        Assert.True(model.IsPastScore);
        Assert.True(model.ShowLastAudit);
        Assert.Equal(72, model.DisplayedScore);
        Assert.Equal("72", model.ScoreText);
        Assert.Equal("dernier audit", model.ScoreWord);
        Assert.Contains("Ce n'est pas l'état actuel", model.ScoreDetail, StringComparison.Ordinal);
        var date = Day.LocalDateTime.ToString("g", Maus.Core.Localization.Texts.Culture);
        Assert.Contains(date, model.ScoreDetail, StringComparison.Ordinal);
        Assert.Contains(date, model.LastAuditTitle, StringComparison.Ordinal);
        Assert.Contains("Dernier audit", model.LastAuditTitle, StringComparison.Ordinal);

        // Rouges d'abord, puis orange ; un constat « voulu » n'est plus signalé.
        Assert.Equal(["Titre de M06.rouge", "Titre de M06.orange"], model.LastAuditRows.Select(r => r.Title));
        Assert.False(model.IsLastAuditOffline);
        Assert.Equal("Score : 72 sur 100.", model.LastAuditScore);
        Assert.Equal("1\u00A0problème · 1\u00A0à\u00A0surveiller · 1\u00A0optimisation · 1\u00A0indéterminé", model.LastAuditCounts);

        // Un habitué : plus d'étape 1 ni de premier audit annoncé.
        Assert.Equal(0, model.JourneyStep);
        Assert.False(model.ShowJourney);
        Assert.DoesNotContain("Étape", model.NextStepTitle, StringComparison.Ordinal);
        Assert.Contains("état actuel", model.NextStepTitle, StringComparison.Ordinal);
        Assert.Equal("Relancer l'audit", model.HomeAuditLabel);
        Assert.Equal("Tester mon PC", Row(model, NeedAudit[0]).ActionLabel);
        Assert.True(model.IsFirstAudit);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_long_list_of_titles_is_cut_and_says_how_many_remain() => UiThread.Run(() =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "1", 40, [.. Enumerable.Range(0, 9).Select(i => Kept("M06.r" + i, FindingStatus.Problem))]));

        Assert.Equal(6, bench.ViewModel.LastAuditRows.Count);
        Assert.True(bench.ViewModel.HasLastAuditMore);
        Assert.Contains('3', bench.ViewModel.LastAuditMore);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_card_counts_a_subject_once_like_the_findings_page() => UiThread.Run(() =>
    {
        // La stratégie qui bloque les mises à jour, lue par deux modules : un problème, celui du Module 1.
        AuditSnapshot Audit(bool ownCause, FindingStatus pause) => AuditSnapshot.From(
        [
            new("M01", "Audit", [TestBench.Finding("M01.wu-pause", pause), TestBench.Finding("M01.wu-auto-update", FindingStatus.Problem)], TimeSpan.Zero),
            new("M03", "Mises à jour", [TestBench.Finding("M03.automatic-updates", FindingStatus.Warning) with { HasOwnCause = ownCause }], TimeSpan.Zero),
        ], "1", Day);

        using (var bench = new TestBench(Audit(ownCause: false, FindingStatus.Ok)))
        {
            Assert.Equal(["Titre de M01.wu-auto-update"], bench.ViewModel.LastAuditRows.Select(r => r.Title));
        }

        using (var bench = new TestBench(Audit(ownCause: false, FindingStatus.Problem)))
        {
            Assert.Equal(["Titre de M01.wu-pause", "Titre de M01.wu-auto-update"], bench.ViewModel.LastAuditRows.Select(r => r.Title));
        }

        using (var bench = new TestBench(Audit(ownCause: true, FindingStatus.Ok)))
        {
            Assert.Equal(["Titre de M01.wu-auto-update", "Titre de M03.automatic-updates"], bench.ViewModel.LastAuditRows.Select(r => r.Title));
        }

        return Task.CompletedTask;
    });

    /// <summary>Un sujet signalé deux fois compte une fois ; un contrôle non lu compte toujours, comme sur l'accueil et dans le rapport.</summary>
    [Fact]
    public void The_card_counts_every_check_that_could_not_be_read() => UiThread.Run(() =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "1", 72,
        [
            Kept("M01.secure-boot", FindingStatus.Unknown), Kept("M08.secure-boot", FindingStatus.Unknown),
            Kept("M08.ca2023-status", FindingStatus.Unknown), Kept("M08.secure-boot-events", FindingStatus.Warning),
        ]));

        Assert.Equal("0\u00A0problème · 1\u00A0à\u00A0surveiller · 0\u00A0optimisation · 3\u00A0indéterminés", bench.ViewModel.LastAuditCounts);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_new_audit_replaces_the_card() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "1", 40, [Kept("M06.a", FindingStatus.Problem)]));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));

        await bench.ViewModel.RunAuditAsync();

        Assert.False(bench.ViewModel.ShowLastAudit);
        Assert.False(bench.ViewModel.IsPastScore);
        Assert.True(bench.ViewModel.HasScore);
        Assert.Equal(bench.ViewModel.Score, bench.ViewModel.DisplayedScore);
    });

    [Fact]
    public void A_failed_audit_keeps_the_card() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "1", 40, [Kept("M06.a", FindingStatus.Problem)]));
        bench.Fake.Answers["RunAuditAsync"] = _ => new IOException("disque plein");

        Assert.False(await bench.ViewModel.RunAuditAsync());

        Assert.True(bench.ViewModel.ShowLastAudit);
        Assert.Equal(40, bench.ViewModel.DisplayedScore);
    });

    [Fact]
    public void The_weekly_summary_shows_without_a_score_and_is_never_compared() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(
            new AuditSnapshot(Day, "1", 81, [Kept("M06.a", FindingStatus.Ok)]),
            new AuditSnapshot(Day.AddDays(1), "1", AuditSnapshot.NoScore, [Kept("M06.a", FindingStatus.Problem)], Weekly: true));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Ok)], TimeSpan.Zero));
        var model = bench.ViewModel;

        // La carte dit ce que la notification a annoncé ; le chiffre de l'anneau vient du dernier audit qui en a un.
        Assert.Contains("audit de la semaine", model.LastAuditTitle, StringComparison.Ordinal);
        Assert.True(model.IsLastAuditOffline);
        Assert.Contains("Pas de score", model.LastAuditScore, StringComparison.Ordinal);
        Assert.Equal("Titre de M06.a", Assert.Single(model.LastAuditRows).Title);
        Assert.Equal(81, model.DisplayedScore);
        Assert.Contains(Day.LocalDateTime.ToString("g", Maus.Core.Localization.Texts.Culture), model.ScoreDetail, StringComparison.Ordinal);

        await model.RunAuditAsync();

        var option = Assert.Single(model.ComparisonOptions);
        Assert.False(option.Value.Weekly);
    });

    /// <summary>Le barème peut changer d'une version de MAUS à l'autre : deux scores ne se lisent côte à côte que s'ils viennent de la même.</summary>
    [Fact]
    public void The_score_of_another_version_of_maus_is_not_offered_next_to_a_new_one() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(
            new AuditSnapshot(Day, "1", 92, [Kept("M06.a", FindingStatus.Ok)], MausVersion: "0.8.8.1-ancienne"),
            new AuditSnapshot(Day.AddDays(1), "1", 96, [Kept("M06.a", FindingStatus.Ok)], MausVersion: AppVersion.Display));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Ok)], TimeSpan.Zero));

        await bench.ViewModel.RunAuditAsync();

        var labels = bench.ViewModel.ComparisonOptions.ToDictionary(o => o.Value.Score, o => o.Label);
        Assert.Equal(2, labels.Count);
        Assert.Contains("score 96", labels[96], StringComparison.Ordinal);
        Assert.DoesNotContain("score", labels[92], StringComparison.Ordinal);
        Assert.Contains(Day.LocalDateTime.ToString("g", Maus.Core.Localization.Texts.Culture), labels[92], StringComparison.Ordinal);
    });

    [Fact]
    public void A_weekly_summary_alone_gives_no_score_at_all() => UiThread.Run(() =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "1", AuditSnapshot.NoScore, [Kept("M06.a", FindingStatus.Warning)], Weekly: true));

        Assert.True(bench.ViewModel.ShowLastAudit);
        Assert.False(bench.ViewModel.IsPastScore);
        Assert.Equal("—", bench.ViewModel.ScoreText);
        Assert.Equal("dernier audit", bench.ViewModel.ScoreWord);
        Assert.Contains("Pas encore de score", bench.ViewModel.ScoreDetail, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_windows_update_is_measured_from_the_last_audit_started_by_hand() => UiThread.Run(() =>
    {
        // L'audit de la semaine, plus récent, a vu le nouveau build : la mise à jour reste à montrer.
        var current = Maus.Core.Platform.WindowsInfo.Read(new Maus.Core.Platform.WindowsRegistryReader()).FullBuild;
        using var bench = new TestBench(
            new AuditSnapshot(Day, "ancien", 81, []),
            new AuditSnapshot(Day.AddDays(1), current, AuditSnapshot.NoScore, [], Weekly: true));

        Assert.True(bench.ViewModel.HasBuildNotice);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_notice_of_a_windows_update_stays_until_the_comparison_it_announces() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "ancien", 81, [Kept("M06.a", FindingStatus.Ok)]));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        bench.Snapshot = bench.Snapshot with { IsElevated = false };

        // Un test sans droits ne compare rien : l'avis reste, et il dit quel audit montrera la comparaison.
        await bench.ViewModel.RunAuditAsync();
        Assert.False(bench.ViewModel.HasComparison);
        Assert.True(bench.ViewModel.HasBuildNotice);
        Assert.Contains("avec votre autorisation", bench.ViewModel.BuildNotice, StringComparison.Ordinal);

        bench.Snapshot = bench.Snapshot with { IsElevated = true };
        await bench.ViewModel.RunAuditAsync();
        Assert.True(bench.ViewModel.HasComparison);

        // La comparaison promise est prête : l'avis le dit et porte le bouton qui l'ouvre, même après un second audit.
        await bench.ViewModel.RunAuditAsync();
        Assert.True(bench.ViewModel.CanSeeUpdateComparison);
        Assert.Contains("la comparaison est prête", bench.ViewModel.BuildNotice, StringComparison.Ordinal);
        Assert.Equal("ancien", bench.ViewModel.ComparisonChoice?.Value.Build);

        // Un test sans droits ne la montre plus : l'avis promet de nouveau, et la tient au test suivant.
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        await bench.ViewModel.RunAuditAsync();
        Assert.False(bench.ViewModel.CanSeeUpdateComparison);
        Assert.Contains("avec votre autorisation", bench.ViewModel.BuildNotice, StringComparison.Ordinal);
        bench.Snapshot = bench.Snapshot with { IsElevated = true };
        await bench.ViewModel.RunAuditAsync();

        bench.ViewModel.SeeUpdateComparisonCommand.Execute(null);
        Assert.Equal(MainViewModel.TabFindings, bench.ViewModel.SelectedTab);
        Assert.True(bench.ViewModel.ShowByImportance);
        Assert.True(bench.ViewModel.IsComparisonOpen);
        Assert.False(bench.ViewModel.HasBuildNotice);

        // Vue : l'audit suivant se compare au dernier, comme d'habitude.
        await bench.ViewModel.RunAuditAsync();
        Assert.False(bench.ViewModel.HasBuildNotice);
        Assert.NotEqual("ancien", bench.ViewModel.ComparisonChoice?.Value.Build);
    });

    [Fact]
    public void The_audit_that_checks_fixes_keeps_the_comparison_with_the_audit_before_the_update() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "ancien", 81, [Kept("M06.a", FindingStatus.Ok)]));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        bench.Plan.Add(TestBench.Change("M06.a"));
        bench.Fake.Answers["ApplyAsync"] = _ => new ApplyResult(null, [new ChangeOutcome("M06.a", "Une", ChangeStatus.Applied, "fait")], null);
        await bench.ViewModel.RunAuditAsync();
        Assert.True(bench.ViewModel.CanSeeUpdateComparison);

        await bench.ViewModel.ApplyAsync();
        Assert.True(bench.ViewModel.CanSeeUpdateComparison);
        Assert.Equal("ancien", bench.ViewModel.ComparisonChoice?.Value.Build);

        // Déjà vue : l'audit de vérification garde quand même l'audit choisi.
        bench.ViewModel.SeeUpdateComparisonCommand.Execute(null);
        await bench.ViewModel.ApplyAsync();
        Assert.Equal("ancien", bench.ViewModel.ComparisonChoice?.Value.Build);
        Assert.False(bench.ViewModel.HasBuildNotice);
    });

    /// <summary>Un profil de jeu changé dans MAUS depuis l'audit d'avant la mise à jour : l'avis dit d'où vient la différence, et non « aucun changement d'état ».</summary>
    [Fact]
    public void An_update_after_a_choice_made_in_maus_says_where_the_difference_comes_from() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "ancien", 81, [new SnapshotFinding("M07.captures", "M07", "Captures", FindingStatus.Info)], MausVersion: AppVersion.Display, GameProfile: 1));
        bench.Results.Add(new("M07", "Game Bar", [TestBench.Finding("M07.captures")], TimeSpan.Zero));

        await bench.ViewModel.RunAuditAsync();

        Assert.Empty(bench.ViewModel.AuditChanges);
        Assert.Contains("aucun changement relevé sur le PC", bench.ViewModel.BuildNotice, StringComparison.Ordinal);
        Assert.Contains("un choix ou une règle a changé dans MAUS", bench.ViewModel.BuildNotice, StringComparison.Ordinal);
    });

    [Fact]
    public void An_update_that_changed_no_verdict_is_said_without_a_button() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "ancien", 81, [Kept("M06.a", FindingStatus.Improvable)]));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));

        await bench.ViewModel.RunAuditAsync();
        Assert.Contains("aucun changement d'état", bench.ViewModel.BuildNotice, StringComparison.Ordinal);
        Assert.False(bench.ViewModel.CanSeeUpdateComparison);
        Assert.EndsWith("0 aggravé, 0 amélioré", bench.ViewModel.ComparisonTitle, StringComparison.Ordinal);

        await bench.ViewModel.RunAuditAsync();
        Assert.False(bench.ViewModel.HasBuildNotice);
    });

    /// <summary>La carte du pilote refusé a disparu : la comparaison ne dit pas « réglé », mais pas non plus que rien n'a changé.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_driver_refusal_that_is_no_longer_seen_is_not_called_no_change(bool updated) => UiThread.Run(async () =>
    {
        const string Id = "M17.driver-policy";
        string build;
        using (var other = new TestBench())
        {
            build = other.Snapshot.Windows.FullBuild;
        }

        using var bench = new TestBench(new AuditSnapshot(Day, updated ? "ancien" : build, 81, [Kept(Id, FindingStatus.Warning) with { ModuleId = "M17" }]));
        bench.Results.Add(new("M17", "Pilotes", [TestBench.Finding(Id, FindingStatus.Info) with { Title = "Pilotes refusés par Windows" }], TimeSpan.Zero));

        await bench.ViewModel.RunAuditAsync();

        Assert.Empty(bench.ViewModel.AuditChanges);
        var said = updated ? bench.ViewModel.BuildNotice : bench.ViewModel.ComparisonTitle;
        Assert.Contains("ucun autre changement d'état", said, StringComparison.Ordinal);
        foreach (var place in new[] { said, bench.ViewModel.ComparisonTitle })
        {
            Assert.Contains("« Pilotes refusés par Windows » a changé d'état, mais MAUS ne peut pas dire que c'est réglé", place, StringComparison.Ordinal);
        }
    });

    /// <summary>0.8.7.1 : la comparaison ne désigne pas la mise à jour de Windows comme cause, et un verdict changé avec MAUS reste gris.</summary>
    [Fact]
    public void The_comparison_names_no_culprit_and_greys_a_verdict_changed_with_maus() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "ancien", 81, [Kept("M06.a", FindingStatus.Ok)], MausVersion: "0.0.1"));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));

        await bench.ViewModel.RunAuditAsync();

        Assert.DoesNotContain("mise à jour de Windows a changé", bench.ViewModel.ComparisonTitle, StringComparison.Ordinal);
        Assert.Contains("Windows est passé du build ancien", bench.ViewModel.ComparisonTitle, StringComparison.Ordinal);
        Assert.DoesNotContain("1 aggravé", bench.ViewModel.ComparisonTitle, StringComparison.Ordinal);
        Assert.Contains("0 amélioré, 1 à ne pas comparer", bench.ViewModel.ComparisonTitle, StringComparison.Ordinal);
        var row = Assert.Single(bench.ViewModel.AuditChanges);
        Assert.Equal(Maus.App.Appearance.Tone.Grey, row.Tone);
        Assert.Contains("MAUS a changé de version", row.Detail, StringComparison.Ordinal);
    });

    // ----- Accueil simple : dernier test, marques « voulu », audit de la semaine -----

    private static ModuleResult Disk() => new("M11", "Disques",
    [
        TestBench.Finding("M11.disk-0-nvme", FindingStatus.Ok) with { MeasuredItem = "SSD A", Measures = new Dictionary<string, double> { [MeasureHistory.Wear] = 3 } },
    ], TimeSpan.Zero);

    [Fact]
    public void A_test_without_rights_is_the_last_test_when_MAUS_opens_again() => UiThread.Run(async () =>
    {
        using var bench = Limited();
        bench.Results.Add(Disk());
        Assert.Null(bench.ViewModel.SimpleHome.LastTest);
        var before = DateTimeOffset.Now;

        await bench.ViewModel.RunAuditAsync();
        var home = bench.Reopen().SimpleHome;

        Assert.Empty(bench.KeptSnapshots);
        Assert.InRange(home.LastTest!.Value, before, DateTimeOffset.Now);
        Assert.True(home.ShowGoFurther);
    });

    [Fact]
    public void A_test_without_rights_that_leaves_no_line_in_the_health_log_is_still_the_last_test() => UiThread.Run(async () =>
    {
        // Rien de ce que garde le carnet (disque, batterie, démarrage) n'a été lu ; l'audit de la semaine d'avant avait un problème.
        using var bench = Limited();
        bench.AddKept(new AuditSnapshot(Day, "1", AuditSnapshot.NoScore, [Kept("M01.rouge", FindingStatus.Problem)], Weekly: true));
        Assert.True(bench.Reopen().SimpleHome.HasWeeklyProblems);
        var before = DateTimeOffset.Now;

        await bench.ViewModel.RunAuditAsync();
        var home = bench.Reopen().SimpleHome;

        Assert.False(File.Exists(bench.HealthLogPath));
        Assert.InRange(home.LastTest!.Value, before, DateTimeOffset.Now);
        Assert.Equal(bench.ViewModel.SimpleHome.LastTest, home.LastTest);
        Assert.True(home.ShowGoFurther);
        Assert.False(home.HasWeeklyProblems);

        // Fichier retouché : une date à venir n'est pas celle d'un test.
        bench.Store.Update(p => p with { LastTestAt = DateTimeOffset.Now.AddYears(5) });
        Assert.Null(bench.Reopen().SimpleHome.LastTest);
    });

    [Fact]
    public void A_failed_test_does_not_become_the_last_test() => UiThread.Run(async () =>
    {
        using var bench = Limited();
        bench.Fake.Answers["RunAuditAsync"] = _ => new IOException("disque plein");

        Assert.False(await bench.ViewModel.RunAuditAsync());

        Assert.Null(bench.Store.Load().LastTestAt);
    });

    [Fact]
    public void The_last_test_is_the_latest_one_started_by_hand_never_the_weekly_audit() => UiThread.Run(() =>
    {
        using var bench = new TestBench(
            new AuditSnapshot(Day, "1", 81, []),
            new AuditSnapshot(Day.AddDays(2), "1", AuditSnapshot.NoScore, [], Weekly: true));
        var log = new Maus.Core.Follow.HealthLogStore(bench.HealthLogPath);
        log.AddAudit([Disk()], Day.AddDays(2), weekly: true, elevated: false);
        Assert.Equal(Day, bench.Reopen().SimpleHome.LastTest);

        // Un test sans droits plus récent, puis un test de refroidissement : seul le premier est un test du PC.
        log.AddAudit([Disk()], Day.AddDays(1), weekly: false, elevated: false);
        log.AddCooling(new CoolingResult(40, 60, null), Day.AddDays(2));
        Assert.Equal(Day.AddDays(1), bench.Reopen().SimpleHome.LastTest);

        // Seulement des audits de la semaine : la personne n'a encore rien testé.
        using var weeklyOnly = new TestBench(new AuditSnapshot(Day, "1", AuditSnapshot.NoScore, [], Weekly: true));
        Assert.Null(weeklyOnly.ViewModel.SimpleHome.LastTest);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_test_without_rights_says_why_a_marked_point_comes_back() => UiThread.Run(async () =>
    {
        using var bench = Limited();
        await bench.ViewModel.RunAuditAsync();
        Assert.Null(bench.ViewModel.SimpleHome.WantedNote);
        var score = bench.ViewModel.Score;

        // La marque enregistrée explique le retour du point, elle ne le cache pas.
        bench.Store.Save(UserPreferences.Default with { Acknowledged = [new Acknowledgement("M06.a", "valeur lue", DateTimeOffset.Now, "fr")] });
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;
        Assert.Contains("« voulu »", home.WantedNote, StringComparison.Ordinal);
        Assert.Equal("Titre de M06.a", Assert.Single(home.OptimizeLines).Title);

        // Le score est le même : comme la phrase du score le dit, un point marqué compte comme le reste.
        Assert.Equal(score, bench.ViewModel.Score);

        // Une marque sur un point que ce test ne signale pas : rien à expliquer.
        bench.Store.Save(UserPreferences.Default with { Acknowledged = [new Acknowledgement("M06.autre", "valeur lue", DateTimeOffset.Now, "fr")] });
        await bench.ViewModel.RunAuditAsync();
        Assert.Null(home.WantedNote);
    });

    [Fact]
    public void The_problems_of_the_weekly_audit_open_the_simple_home_until_a_newer_test() => UiThread.Run(() =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "1", AuditSnapshot.NoScore,
            [Kept("M01.rouge", FindingStatus.Problem), Kept("M01.orange", FindingStatus.Warning), Kept("M01.voulu", FindingStatus.Problem, wanted: true)], Weekly: true));
        var home = bench.ViewModel.SimpleHome;

        Assert.True(home.IsReady);
        Assert.Equal(["Titre de M01.rouge"], home.WeeklyProblems);
        Assert.Contains("audit de la semaine", home.WeeklyProblemsTitle, StringComparison.Ordinal);

        // Un test plus récent, même sans droits : la carte a fait son temps.
        new Maus.Core.Follow.HealthLogStore(bench.HealthLogPath).AddAudit([Disk()], Day.AddDays(1), weekly: false, elevated: false);
        Assert.False(bench.Reopen().SimpleHome.HasWeeklyProblems);

        // Un audit de la semaine sans problème, ou un audit lancé à la main : pas de carte ici.
        using var calm = new TestBench(new AuditSnapshot(Day, "1", AuditSnapshot.NoScore, [Kept("M01.orange", FindingStatus.Warning)], Weekly: true));
        Assert.False(calm.ViewModel.SimpleHome.HasWeeklyProblems);
        using var byHand = new TestBench(new AuditSnapshot(Day, "1", 40, [Kept("M01.rouge", FindingStatus.Problem)]));
        Assert.False(byHand.ViewModel.SimpleHome.HasWeeklyProblems);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_weekly_audit_with_a_module_not_checked_is_the_one_shown() => UiThread.Run(() =>
    {
        using var bench = new TestBench(
            new AuditSnapshot(Day, "1", AuditSnapshot.NoScore, [Kept("M01.ancien", FindingStatus.Problem)], Weekly: true),
            new AuditSnapshot(Day.AddDays(1), "1", AuditSnapshot.NoScore, [Kept("M01.rouge", FindingStatus.Problem)], IsPartial: true, Weekly: true));

        Assert.Equal(["Titre de M01.rouge"], bench.ViewModel.SimpleHome.WeeklyProblems);
        Assert.Contains("des modules n'ont pas pu être vérifiés", bench.ViewModel.LastAuditScore, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_window_already_open_shows_the_weekly_audit_when_it_comes_back_to_the_front() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        var home = model.SimpleHome;
        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        await model.RefreshWeeklyAuditAsync();
        Assert.DoesNotContain(changed, n => n is not nameof(MainViewModel.HasRestartPending)); // relu une fois, seul, peu après l'ouverture

        bench.AddKept(new AuditSnapshot(Day, "1", AuditSnapshot.NoScore, [Kept("M01.rouge", FindingStatus.Problem)], Weekly: true));
        await model.RefreshWeeklyAuditAsync();
        Assert.True(home.ShowWeeklyProblems);
        Assert.Equal(["Titre de M01.rouge"], home.WeeklyProblems);
        Assert.Contains("audit de la semaine", home.WeeklyProblemsTitle, StringComparison.Ordinal);
        Assert.True(model.ShowLastAudit);
        Assert.Contains(nameof(MainViewModel.LastAuditRows), changed);

        // Un test plus récent : la carte part, et le fichier relu ne la ramène pas.
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        await model.RunAuditAsync();
        var detail = model.ScoreDetail;
        await model.RefreshWeeklyAuditAsync();
        Assert.False(home.HasWeeklyProblems);

        // MAUS resté ouvert plus longtemps encore : le nouvel audit se montre au-dessus du constat, dont le score ne bouge pas.
        bench.AddKept(new AuditSnapshot(DateTimeOffset.Now.AddMinutes(1), "1", AuditSnapshot.NoScore, [Kept("M01.neuf", FindingStatus.Problem)], Weekly: true));
        await model.RefreshWeeklyAuditAsync();
        Assert.True(home.IsResults);
        Assert.True(home.ShowWeeklyProblems);
        Assert.Equal(["Titre de M01.neuf"], home.WeeklyProblems);
        Assert.Equal(detail, model.ScoreDetail);

        // L'affichage complet montre aussi sa carte : c'est l'audit que l'alerte annonce.
        Assert.True(model.ShowLastAudit);
        Assert.Contains("audit de la semaine", model.LastAuditTitle, StringComparison.Ordinal);
        Assert.Equal("Titre de M01.neuf", Assert.Single(model.LastAuditRows).Title);
        Assert.DoesNotContain("dernier audit", model.ScoreWord, StringComparison.Ordinal);
    });

    /// <summary>
    /// MAUS resté ouvert sur « À faire vous-même » ou sur l'écran de fin : ce que l'alerte de la semaine annonce s'y lit aussi. Jamais au
    /// milieu d'un travail ou d'une question.
    /// </summary>
    [Theory]
    [InlineData(SimpleStep.Ready, true)]
    [InlineData(SimpleStep.Results, true)]
    [InlineData(SimpleStep.DoItYourself, true)]
    [InlineData(SimpleStep.Done, true)]
    [InlineData(SimpleStep.Testing, false)]
    [InlineData(SimpleStep.Confirm, false)]
    [InlineData(SimpleStep.Working, false)]
    public void The_weekly_card_is_shown_wherever_nothing_is_in_progress(SimpleStep step, bool shown) => UiThread.Run(() =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "1", AuditSnapshot.NoScore, [Kept("M01.rouge", FindingStatus.Problem)], Weekly: true));
        var home = bench.ViewModel.SimpleHome;
        home.Step = step;
        Assert.Equal(shown, home.ShowWeeklyProblems);
        return Task.CompletedTask;
    });

    /// <summary>
    /// L'audit de la semaine passe pendant que MAUS est ouvert, puis la personne marque « voulu » ce qu'il a signalé : sa carte ne le compte
    /// plus, tout de suite et à la réouverture, et le compte de nouveau quand la marque est retirée.
    /// </summary>
    [Fact]
    public void A_mark_set_after_a_weekly_audit_is_followed_by_its_card() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var finding = TestBench.Finding("M06.a", FindingStatus.Problem);
        bench.Results.Add(new("M06", "Effets visuels", [finding], TimeSpan.Zero));
        var model = bench.ViewModel;
        var home = model.SimpleHome;
        await model.RunAuditAsync();
        bench.AddKept(new AuditSnapshot(DateTimeOffset.Now, "1", AuditSnapshot.NoScore, [Kept("M06.a", FindingStatus.Problem), Kept("M06.b", FindingStatus.Problem)], Weekly: true));
        await model.RefreshWeeklyAuditAsync();
        Assert.Equal(["Titre de M06.a", "Titre de M06.b"], model.LastAuditRows.Select(r => r.Title));
        await Task.Delay(50);

        var marked = finding with { Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Problem };
        bench.Results[0] = new("M06", "Effets visuels", [marked], TimeSpan.Zero);
        await ((IFindingActions)model).AcknowledgeAsync("M06", finding, true);
        Assert.Equal(["Titre de M06.b"], model.LastAuditRows.Select(r => r.Title));
        Assert.Equal(["Titre de M06.b"], home.WeeklyProblems);
        Assert.Equal(["Titre de M06.b"], bench.Reopen().LastAuditRows.Select(r => r.Title));
        Assert.All(bench.KeptSnapshots[^1].Findings, f => Assert.False(f.Acknowledged));

        bench.Results[0] = new("M06", "Effets visuels", [finding], TimeSpan.Zero);
        await ((IFindingActions)model).AcknowledgeAsync("M06", marked, false);
        Assert.Equal(2, model.LastAuditRows.Count);
        Assert.Equal(2, home.WeeklyProblems.Count);
        Assert.Equal(2, bench.Reopen().LastAuditRows.Count);
    });

    /// <summary>L'audit de la semaine d'avant celui de cette fenêtre ne montre pas sa carte après lui.</summary>
    [Fact]
    public void An_older_weekly_audit_is_not_shown_after_an_audit() => UiThread.Run(async () =>
    {
        using var bench = new TestBench(new AuditSnapshot(Day, "1", AuditSnapshot.NoScore, [Kept("M01.rouge", FindingStatus.Problem)], Weekly: true));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        Assert.True(bench.ViewModel.ShowLastAudit);

        await bench.ViewModel.RunAuditAsync();
        await bench.ViewModel.RefreshWeeklyAuditAsync();

        Assert.False(bench.ViewModel.ShowLastAudit);
    });

    /// <summary>« Ouvrir MAUS » de l'alerte ramène une fenêtre déjà ouverte : elle passe à l'accueil, une seule fois.</summary>
    [Fact]
    public void Open_maus_from_the_weekly_alert_leads_an_open_window_to_the_home() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var request = new OpenHomeRequest(Path.Combine(bench.LogFolder, "accueil.txt"));
        var model = bench.Reopen(openHome: request);
        model.SelectedTab = MainViewModel.TabWorkshop;
        request.Write(DateTimeOffset.Now);

        await model.RefreshWeeklyAuditAsync();
        Assert.Equal(MainViewModel.TabHome, model.SelectedTab);

        model.SelectedTab = MainViewModel.TabWorkshop;
        await model.RefreshWeeklyAuditAsync();
        Assert.Equal(MainViewModel.TabWorkshop, model.SelectedTab);
    });

    /// <summary>Une mesure de l'Atelier en cours : la page ne bouge pas, ni maintenant, ni quand la mesure est finie.</summary>
    [Fact]
    public void Open_maus_from_the_weekly_alert_never_leaves_a_running_measure() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => new TaskCompletionSource<Maus.Core.Engine.Broker.SensorReading>().Task;
        var file = Path.Combine(bench.LogFolder, "accueil.txt");
        var request = new OpenHomeRequest(file);
        var model = bench.Reopen(openHome: request);
        model.SelectedTab = MainViewModel.TabWorkshop;
        model.Workshop.StartSessionCommand.Execute(null);
        for (var i = 0; i < 200 && !model.Workshop.IsRecording; i++)
        {
            await Task.Delay(10);
        }

        Assert.True(model.Workshop.IsRecording);
        request.Write(DateTimeOffset.Now);
        await model.RefreshWeeklyAuditAsync();
        Assert.Equal(MainViewModel.TabWorkshop, model.SelectedTab);
        Assert.False(File.Exists(file));

        model.Workshop.StopSessionCommand.Execute(null);
        await model.RefreshWeeklyAuditAsync();
        Assert.Equal(MainViewModel.TabWorkshop, model.SelectedTab);
    });

    /// <summary>Personne n'a cliqué dans l'alerte : le nouvel audit de la semaine s'affiche sur l'accueil sans y mener.</summary>
    [Fact]
    public void A_new_weekly_audit_alone_never_changes_the_page() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.Reopen(openHome: new OpenHomeRequest(Path.Combine(bench.LogFolder, "accueil.txt")));
        model.SelectedTab = MainViewModel.TabWorkshop;
        bench.AddKept(new AuditSnapshot(Day, "1", AuditSnapshot.NoScore, [Kept("M01.rouge", FindingStatus.Problem)], Weekly: true));

        await model.RefreshWeeklyAuditAsync();

        Assert.True(model.ShowLastAudit);
        Assert.Equal(MainViewModel.TabWorkshop, model.SelectedTab);
    });

    /// <summary>Une fenêtre neuve s'ouvre déjà sur l'accueil : la demande est retirée, elle ne ramène pas la personne plus tard.</summary>
    [Fact]
    public void A_new_window_removes_the_request_for_the_home() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var file = Path.Combine(bench.LogFolder, "accueil.txt");
        var request = new OpenHomeRequest(file);
        request.Write(DateTimeOffset.Now);

        Assert.Equal(MainViewModel.TabHome, bench.Reopen(openHome: request).SelectedTab);

        Assert.False(File.Exists(file));
        return Task.CompletedTask;
    });

    [Fact]
    public void Any_finished_test_answers_the_missed_weekly_alert() => UiThread.Run(async () =>
    {
        using var bench = Limited();
        var file = Path.Combine(bench.LogFolder, "alerte.txt");
        var note = new MissedAlertNote(file);
        note.Write(Day, 1);
        var model = bench.Reopen(note);
        Assert.True(model.HasMissedAlert);

        await model.RunAuditAsync();

        Assert.True(model.IsLimitedAudit);
        Assert.False(model.HasMissedAlert);
    });

    /// <summary>La note de l'alerte n'est plus sur le disque : la fenêtre de l'autre langue la reprend de celle qu'elle remplace, jusqu'à un audit.</summary>
    [Fact]
    public void Another_language_keeps_the_missed_weekly_alert_until_an_audit() => UiThread.Run(async () =>
    {
        using var bench = Limited();
        var note = new MissedAlertNote(Path.Combine(bench.LogFolder, "alerte.txt"));
        note.Write(Day, 2);
        var first = bench.Reopen(note);

        var next = bench.Reopen(note);
        Assert.False(next.HasMissedAlert);
        next.KeepMoreToolsOf(first);
        Assert.True(next.HasMissedAlert);
        Assert.Equal(first.MissedAlert, next.MissedAlert);

        await next.RunAuditAsync(forLanguage: true);
        var last = bench.Reopen(note);
        last.KeepMoreToolsOf(next);
        Assert.False(last.HasMissedAlert);
    });

    // ----- Que se passe-t-il ? -----

    private static SymptomRow Row(MainViewModel model, string title) => model.Symptoms.Single(s => s.Title == title);

    [Fact]
    public void Without_an_audit_a_symptom_says_so_and_offers_the_audit() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        model.ReadHasBattery = () => true;
        model.ReadBatteryLooksLikeUps = () => false;
        Assert.Equal(NeedAudit.Length + NeedNoAudit.Length, model.Symptoms.Count);

        foreach (var title in NeedAudit)
        {
            var row = Row(model, title);
            // Cette liste n'est que sur l'accueil simple : elle parle du test, et son bouton a le nom du grand bouton.
            Assert.Equal("La réponse vient du test, pas encore fait dans cette fenêtre. Il ne modifie rien.", row.Detail);
            Assert.Equal("Tester mon PC", row.ActionLabel);
            Assert.Same(model.RunAuditCommand, row.Action);
        }

        // Ceux-là n'ont pas besoin de l'audit.
        foreach (var title in NeedNoAudit)
        {
            Assert.NotSame(model.RunAuditCommand, Row(model, title).Action);
        }

        Assert.All(model.Symptoms, s => Assert.False(string.IsNullOrWhiteSpace(s.AccessibleName)));
        return Task.CompletedTask;
    });

    [Fact]
    public void After_an_audit_a_symptom_opens_the_findings_of_its_module() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M12", "Démarrage", [TestBench.Finding("M12.boot-time")], TimeSpan.Zero));
        bench.Snapshot = bench.Snapshot with { Hardware = new HardwareProfile { FormFactor = FormFactor.Laptop } };
        var model = bench.ViewModel;
        model.ReadHasBattery = () => true;
        await model.RunAuditAsync();

        foreach (var (title, module) in new[]
        {
            ("Mon PC démarre lentement", "M12"), ("Mon PC se réveille la nuit", "M05"), ("La batterie se vide vite", "M16"),
            ("Une mise à jour de Windows ne s'installe pas", "M03"), ("Le son, le Bluetooth ou un appareil ne marche plus", "M17"),
        })
        {
            model.SelectedTab = 0;
            model.ShowByModule = false;
            var row = Row(model, title);
            Assert.Equal("Voir", row.ActionLabel);

            row.Action.Execute(null);

            Assert.Equal(MainViewModel.TabFindings, model.SelectedTab);
            Assert.True(model.ShowByModule);
            Assert.Equal(module, model.SelectedModule?.Id);
        }
    });

    /// <summary>Un PC sans batterie n'a pas de ligne sur elle ; Windows n'est interrogé qu'une fois, même si la liste est relue.</summary>
    [Fact]
    public void Without_a_battery_no_line_speaks_of_it() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var reads = 0;
        bench.ViewModel.ReadHasBattery = () =>
        {
            reads++;
            return false;
        };

        Assert.DoesNotContain(bench.ViewModel.Symptoms, s => s.Title.Contains("batterie", StringComparison.Ordinal));
        Assert.DoesNotContain(bench.ViewModel.Symptoms, s => s.Title.Contains("batterie", StringComparison.Ordinal));
        Assert.Equal(1, reads);
        return Task.CompletedTask;
    });

    /// <summary>Sur un PC fixe, la « batterie » est probablement un onduleur branché en USB : l'audit l'a reconnu, la ligne disparaît.</summary>
    [Fact]
    public void On_a_desktop_the_battery_line_goes_once_the_audit_says_so() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        model.ReadHasBattery = () => true;
        model.ReadBatteryLooksLikeUps = () => false;
        Assert.Contains(model.Symptoms, s => s.Title == "La batterie se vide vite");

        // L'Atelier donne la même réponse que l'accueil, et la relit après l'audit.
        var workshop = model.Workshop;
        workshop.Stop();
        workshop.ShowDeviceTests = true;
        Assert.True(workshop.ShowBatteryTest);
        List<string?> changed = [];
        workshop.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await model.RunAuditAsync();

        Assert.DoesNotContain(model.Symptoms, s => s.Title == "La batterie se vide vite");
        Assert.False(workshop.ShowBatteryTest);
        Assert.Contains(nameof(workshop.ShowBatteryTest), changed);
    });

    /// <summary>Avant tout audit, si Windows dit que la « batterie » est un onduleur, la ligne n'est pas montrée ; Windows n'est interrogé qu'une fois.</summary>
    [Fact]
    public void A_battery_that_windows_calls_a_ups_has_no_line_even_before_an_audit() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        var reads = 0;
        model.ReadHasBattery = () => true;
        model.ReadBatteryLooksLikeUps = () =>
        {
            reads++;
            return true;
        };

        Assert.DoesNotContain(model.Symptoms, s => s.Title == "La batterie se vide vite");
        Assert.DoesNotContain(model.Symptoms, s => s.Title == "La batterie se vide vite");
        model.Workshop.Stop();
        model.Workshop.ShowDeviceTests = true;
        Assert.False(model.Workshop.ShowBatteryTest);
        Assert.Equal(1, reads);
        return Task.CompletedTask;
    });

    /// <summary>« Mon PC chauffe » : le bon onglet et la bonne tuile, et la charge est annoncée ; le test ne part pas de là.</summary>
    [Fact]
    public void A_hot_pc_opens_the_tests_on_the_processor_tile_and_starts_nothing() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        var workshop = model.Workshop;
        workshop.Stop();
        workshop.ShowRamTests = true;
        var row = Row(model, "Mon PC chauffe ou souffle fort");
        Assert.Contains("« Refroidissement »", row.Detail, StringComparison.Ordinal);
        Assert.Contains("fait travailler le processeur", row.Detail, StringComparison.Ordinal);

        row.Action.Execute(null);

        Assert.Equal(MainViewModel.TabWorkshop, model.SelectedTab);
        Assert.Equal(Maus.App.ViewModels.Workshop.WorkshopViewModel.SectionTests, workshop.Section);
        Assert.True(workshop.ShowCpuTests);
        Assert.Empty(bench.Questions);
        return Task.CompletedTask;
    });

    /// <summary>0.8.7.2 : « La barre des tâches ne répond plus ». Le faux Explorateur du banc d'essai : le vrai n'est jamais arrêté.</summary>
    [Fact]
    public void A_stuck_taskbar_restarts_explorer_only_after_a_confirmation_that_promises_nothing() => UiThread.Run(async () =>
    {
        using var bench = new TestBench { Answer = (_, _) => false };
        var model = bench.ViewModel;
        var row = Row(model, "La barre des tâches ne répond plus");
        Assert.Same(model.RestartStuckExplorerCommand, row.Action);
        Assert.Contains("fenêtres de dossiers", row.Detail, StringComparison.Ordinal);

        // Refus : rien n'est arrêté.
        await model.RestartStuckExplorerAsync();

        Assert.Equal(0, bench.Shell.Stops);
        var (title, message) = Assert.Single(bench.Questions);
        Assert.Equal("Redémarrer l'Explorateur ?", title);
        Assert.Contains("fenêtres de dossiers ouvertes seront fermées", message, StringComparison.Ordinal);
        Assert.Contains("disparaître quelques secondes", message, StringComparison.Ordinal);
        Assert.Contains("ne prouve pas que le souci est réglé", message, StringComparison.Ordinal);

        // Accord : l'Explorateur de la session est arrêté une fois, sans aucune opération du moteur administrateur.
        bench.Answer = (_, _) => true;
        var calls = bench.Fake.Calls.Count;
        await model.RestartStuckExplorerAsync();

        Assert.Equal(1, bench.Shell.Stops);
        Assert.Equal(calls, bench.Fake.Calls.Count);
        Assert.Contains("L'Explorateur a redémarré", model.StatusText, StringComparison.Ordinal);
        Assert.Equal(model.StatusText, model.ExplorerRestartAnswer);
        Assert.Equal(1, model.ExplorerRestartAnswers);
        Assert.Contains("ne prouve pas", model.StatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("corrections", model.StatusText, StringComparison.Ordinal);
    });

    [Fact]
    public void A_stuck_taskbar_is_left_alone_when_windows_would_not_restart_explorer() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Shell.AutoRestart = false;

        await bench.ViewModel.RestartStuckExplorerAsync();

        Assert.Equal(0, bench.Shell.Stops);
        Assert.Contains("AutoRestartShell = 0", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("corrections", bench.ViewModel.StatusText, StringComparison.Ordinal);

        // Un échec se lit près du bouton, et un second échec identique est montré aussi ; une autre page l'efface.
        await bench.ViewModel.RestartStuckExplorerAsync();
        Assert.Equal(bench.ViewModel.StatusText, bench.ViewModel.ExplorerRestartAnswer);
        Assert.True(bench.ViewModel.HasExplorerRestartAnswer);
        Assert.Equal(2, bench.ViewModel.ExplorerRestartAnswers);
        bench.ViewModel.SelectedTab = MainViewModel.TabHistory;
        Assert.False(bench.ViewModel.HasExplorerRestartAnswer);
    });

    /// <summary>0.8.7.2 : la ligne « Mon PC est lent » dit que la mesure donne aussi le dernier vrai redémarrage.</summary>
    [Fact]
    public void The_slow_pc_line_mentions_the_last_real_restart() => UiThread.Run(() =>
    {
        using var bench = new TestBench();

        Assert.Contains("dernier vrai redémarrage", Row(bench.ViewModel, "Mon PC est lent").Detail, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void All_the_detail_is_never_cut_by_an_earlier_search() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        model.FindingSearch = "introuvable";
        model.ApplyFindingSearch();
        Assert.Empty(model.PriorityFindings);

        await model.SimpleHome.SeeDetails!();

        Assert.Equal(MainViewModel.TabFindings, model.SelectedTab);
        Assert.Empty(model.FindingSearch);
        Assert.Single(model.PriorityFindings);
    });

    /// <summary>Les questions de « Plus d'outils » posent une famille ou un module : « Voir tout le détail » montre quand même tout.</summary>
    [Fact]
    public void All_the_detail_is_never_cut_by_an_earlier_question() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        model.FindingFilterChoice = model.FindingFilterOptions[1];
        Row(model, "Mon PC est-il bien protégé ?").Action.Execute(null);
        Assert.Empty(model.PriorityFindings);
        Row(model, "Mon PC démarre lentement").Action.Execute(null);
        Assert.True(model.ShowByModule);
        model.SelectedTab = MainViewModel.TabHome;

        await model.SimpleHome.SeeDetails!();

        Assert.Equal(MainViewModel.TabFindings, model.SelectedTab);
        Assert.Null(model.FamilyFilterChoice.Value);
        Assert.Equal(FindingFilter.All, model.FindingFilterChoice.Value);
        Assert.False(model.ShowByModule);
        Assert.Single(model.PriorityFindings);
    });

    [Fact]
    public void The_protection_question_opens_the_security_family() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        model.FindingFilterChoice = model.FindingFilterOptions[1];
        model.ShowByModule = true;
        model.FindingSearch = "introuvable";
        model.ApplyFindingSearch();

        Row(model, "Mon PC est-il bien protégé ?").Action.Execute(null);

        // Une recherche d'avant, tapée ou écrite par MAUS depuis la page Suivi, cacherait des constats de sécurité.
        Assert.Empty(model.FindingSearch);
        Assert.False(model.FindingSearchFindsNothing);
        Assert.Equal(MainViewModel.TabFindings, model.SelectedTab);
        Assert.Equal(ModuleFamily.Security, model.FamilyFilterChoice.Value);
        Assert.Equal(FindingFilter.All, model.FindingFilterChoice.Value);
        Assert.False(model.ShowByModule);
    });

    [Fact]
    public void Internet_and_crackling_sound_open_the_tests_on_their_own_tile() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        var workshop = model.Workshop;

        // Atelier arrêté : seule la navigation est vérifiée, sans lecture du matériel de ce PC.
        workshop.Stop();
        workshop.ShowRamTests = true;

        Row(model, "Internet rame").Action.Execute(null);

        Assert.Equal(MainViewModel.TabWorkshop, model.SelectedTab);
        Assert.Equal(Maus.App.ViewModels.Workshop.WorkshopViewModel.SectionTests, workshop.Section);
        Assert.True(workshop.ShowNetTests);
        Assert.False(workshop.ShowRamTests);
        Assert.Contains("tuile Réseau", Row(model, "Internet rame").Detail, StringComparison.Ordinal);

        model.SelectedTab = 0;
        Row(model, "Le son craque ou les jeux saccadent").Action.Execute(null);

        Assert.Equal(MainViewModel.TabWorkshop, model.SelectedTab);
        Assert.Equal(Maus.App.ViewModels.Workshop.WorkshopViewModel.SectionTests, workshop.Section);
        Assert.True(workshop.ShowCpuTests);
        Assert.False(workshop.ShowNetTests);
        Assert.Contains("tuile Processeur", Row(model, "Le son craque ou les jeux saccadent").Detail, StringComparison.Ordinal);
        Assert.All(model.Symptoms, s => Assert.DoesNotContain("en bas de la page", s.Detail, StringComparison.Ordinal));

        // Le menu n'a pas de page Tests : c'est un onglet de l'Atelier.
        Assert.All([Row(model, "Internet rame"), Row(model, "Le son craque ou les jeux saccadent")], s => Assert.StartsWith("Ouvre l'Atelier, onglet Tests,", s.Detail, StringComparison.Ordinal));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_home_has_one_see_findings_button_at_a_time() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        var model = bench.ViewModel;
        Assert.False(model.ShowSeeFindingsButton);

        await model.RunAuditAsync();

        // Étape 2 du parcours : le bouton principal mène déjà aux constats, pas de second bouton du même nom.
        Assert.True(model.ShowReadFindingsButton);
        Assert.False(model.ShowSeeFindingsButton);

        model.SelectedTab = MainViewModel.TabFindings;
        model.SelectedTab = 0;

        // Ensuite, dans l'accueil simple comme dans le complet, une seule porte vers les Constats.
        Assert.False(model.ShowReadFindingsButton);
        Assert.True(model.ShowSeeFindingsButton);
    });

    [Fact]
    public void Help_keeps_its_own_command_once_audited() => UiThread.Run(async () =>
    {
        using var bench = Limited();

        await bench.ViewModel.RunAuditAsync();

        Assert.Same(bench.ViewModel.HelpSummaryCommand, Row(bench.ViewModel, "Je veux demander de l'aide").Action);
    });

    [Fact]
    public void The_tools_of_the_old_list_stay_reachable()
    {
        var xaml = MainWindowPages.Text();

        Assert.DoesNotContain("Ui.MoreTools}", xaml, StringComparison.Ordinal);
        Assert.Contains("Style=\"{StaticResource NavTab}\" AutomationProperties.AcceleratorKey=\"Ctrl+6\" AutomationProperties.Name=\"{x:Static app:Ui.NavBenchmark}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("<TabItem Header=\"{x:Static app:Ui.LiveTitle}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"{x:Static app:Ui.SaveReport}\" Margin=\"0,0,8,6\" Command=\"{Binding SaveReportCommand}\"", xaml, StringComparison.Ordinal);

        // Page Pilotes : la réponse des outils s'affiche aussi à côté d'eux, en bas de la page.
        const string status = "{Binding Workshop.DriversStatus}";
        var tools = xaml.IndexOf("Ui.DriversToolsTitle}", StringComparison.Ordinal);
        Assert.InRange(xaml.IndexOf(status, StringComparison.Ordinal), 0, tools);
        Assert.True(xaml.LastIndexOf(status, StringComparison.Ordinal) > tools);
    }

    [Fact]
    public void The_audit_buttons_are_never_greyed_by_the_mode()
    {
        var lines = MainWindowPages.Lines();

        var audit = lines.Where(l => l.Contains("Command=\"{Binding RunAuditCommand}\"", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, audit.Count);
        Assert.DoesNotContain(audit, l => l.Contains("IsFull", StringComparison.Ordinal));

        // Les corrections, elles, restent grisées en mode limité.
        var apply = Array.FindIndex(lines, l => l.Contains("Command=\"{Binding ApplyCommand}\"", StringComparison.Ordinal));
        Assert.Contains("Path=IsFull", lines[apply - 2], StringComparison.Ordinal);
    }
}
