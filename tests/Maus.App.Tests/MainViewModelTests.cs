using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Modules.M20Software;
using Maus.Core.Preferences;
using Maus.Core.Simple;

namespace Maus.App.Tests;

/// <summary>Ce que l'écran promet : rien n'est modifié sans accord, un refus ou une panne n'est jamais présenté comme un succès.</summary>
public sealed class MainViewModelTests
{
    private static TestBench Audited(params PlannedChange[] plan)
    {
        var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [.. plan.Select(c => TestBench.Finding(c.Id))], TimeSpan.Zero));
        bench.Plan.AddRange(plan);
        return bench;
    }

    private static void ApplyAnswersOk(TestBench bench, string? sessionId = null)
    {
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            var ids = (IReadOnlyList<string>)args[0]!;
            var session = sessionId is null ? null : new JournalSession { Id = sessionId, CreatedAt = DateTimeOffset.Now };
            return new ApplyResult(session, [.. ids.Select(id => new ChangeOutcome(id, id, ChangeStatus.Applied, "fait"))], null);
        };
    }

    [Fact]
    public void An_audit_shows_the_findings_and_the_proposed_changes() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));

        Assert.True(await bench.ViewModel.RunAuditAsync());

        Assert.True(bench.ViewModel.HasAudit);
        Assert.False(bench.ViewModel.IsRunning);
        Assert.Contains("Audit terminé", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Equal("Titre de M06.a", Assert.Single(bench.ViewModel.PriorityFindings).Title);
        Assert.Equal("M06.a", Assert.Single(bench.ViewModel.Changes).Change.Id);
        Assert.Contains(bench.ViewModel.Modules, m => m.Id == "M06" && m.AuditState == AuditState.Done);
    });

    [Fact]
    public void The_technical_check_only_holds_test_results() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        bench.CheckReportPath = Path.Combine(bench.Folder, "controle.html");
        Assert.True(await bench.ViewModel.RunAuditAsync());
        var workshop = bench.ViewModel.Workshop;

        // Audit fait, aucun test : autant de clics que l'on veut, jamais de document vide.
        bench.ViewModel.SaveCheckReportCommand.Execute(null);
        bench.ViewModel.SaveCheckReportCommand.Execute(null);
        Assert.Empty(workshop.FullCheckLines);
        Assert.True(workshop.HasCheckHint);
        Assert.Contains("Tout tester", workshop.CheckHint, StringComparison.Ordinal);
        Assert.Empty(bench.CheckReportQuestions);

        // Deux enregistrements de suite : le message du premier n'est pas un résultat du second.
        workshop.FullCheckLines.Add("Processeur : ligne d'essai");
        for (var i = 0; i < 2; i++)
        {
            bench.ViewModel.SaveCheckReportCommand.Execute(null);
            for (var wait = 0; wait < 200 && !bench.ViewModel.SaveCheckReportCommand.CanExecute(null); wait++)
            {
                await Task.Delay(10);
            }
        }

        Assert.Equal(2, bench.CheckReportQuestions.Count);
        Assert.Contains("Rapport enregistré", workshop.CheckHint, StringComparison.Ordinal);
        Assert.Single(workshop.FullCheckLines);
        var html = await TestBench.ReportWordsAsync(bench.CheckReportPath);
        Assert.Contains("ligne d&#39;essai", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Rapport enregistré", html, StringComparison.Ordinal);

        // Aucune correction faite : ni partie vide, ni comparaison.
        Assert.DoesNotContain("<h2>Corrections", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Ce qui a changé", html, StringComparison.Ordinal);

        // L'utilisateur renonce : le message du document d'avant ne reste pas.
        bench.CheckReportPath = null;
        bench.ViewModel.SaveCheckReportCommand.Execute(null);
        Assert.Equal(3, bench.CheckReportQuestions.Count);
        Assert.False(workshop.HasCheckHint);
    });

    /// <summary>La fenêtre d'enregistrement revient au dernier dossier choisi : aucun dossier de départ n'est imposé, « Documents » n'est que le premier.</summary>
    [Fact]
    public void Every_document_is_saved_from_the_last_folder_used() => UiThread.Run(() =>
    {
        var report = DocumentDialog.Create("rapport.html", ".html", "Page web (*.html)|*.html");
        var table = DocumentDialog.Create("tableau.csv", ".csv", "Tableau CSV (*.csv)|*.csv");

        Assert.Empty(report.InitialDirectory);
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), report.DefaultDirectory);
        Assert.NotNull(report.ClientGuid);
        Assert.Equal(report.ClientGuid, table.ClientGuid);
        Assert.Equal("rapport.html", report.FileName);
        Assert.Equal(".csv", "." + table.DefaultExt.TrimStart('.'));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_recommended_fixes_come_first_and_nothing_chosen_stays_hidden() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"), TestBench.Change("M06.b", recommended: false));

        Assert.True(await bench.ViewModel.RunAuditAsync());

        Assert.Equal("M06.a", Assert.Single(bench.ViewModel.ImportantChanges).Change.Id);
        var other = Assert.Single(bench.ViewModel.MoreChanges);
        Assert.False(bench.ViewModel.ShowMoreChanges);

        other.IsSelected = true;

        Assert.True(bench.ViewModel.ShowMoreChanges);
    });

    /// <summary>Une correction au choix qui répond à un constat rouge n'est pas dite « facultative » : le dépliant la compte à part.</summary>
    [Fact]
    public void The_folded_fixes_say_when_some_of_them_answer_a_problem() => UiThread.Run(async () =>
    {
        async Task<string> LabelAsync(params (string Id, FindingStatus Status)[] found)
        {
            using var bench = new TestBench();
            bench.Results.Add(new("M06", "Effets visuels", [.. found.Select(f => TestBench.Finding(f.Id, f.Status))], TimeSpan.Zero));
            bench.Plan.AddRange(found.Select(f => TestBench.Change(f.Id + ".correction", recommended: false) with { FindingId = f.Id }));
            Assert.True(await bench.ViewModel.RunAuditAsync());
            Assert.All(bench.ViewModel.Changes, c => Assert.False(c.IsSelected));
            return bench.ViewModel.MoreChangesLabel;
        }

        Assert.Equal("Voir 1 autre correction, facultative", await LabelAsync(("M06.a", FindingStatus.Warning)));
        Assert.Equal("Voir 1 autre correction, au choix, pour un problème", await LabelAsync(("M06.a", FindingStatus.Problem)));
        Assert.Equal("Voir 2 autres corrections, facultatives", await LabelAsync(("M06.a", FindingStatus.Warning), ("M06.b", FindingStatus.Improvable)));
        Assert.Equal("Voir 3 autres corrections, au choix, dont 2 pour un problème",
            await LabelAsync(("M06.a", FindingStatus.Problem), ("M06.b", FindingStatus.Improvable), ("M06.c", FindingStatus.Problem)));
    });

    [Fact]
    public void A_declined_authorization_is_said_as_such_and_is_not_an_error() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["RunAuditAsync"] = _ => new EngineDeclinedException("Autorisation refusée");

        Assert.False(await bench.ViewModel.RunAuditAsync());

        Assert.Equal("Autorisation refusée", bench.ViewModel.StatusText);
        Assert.False(bench.ViewModel.HasAudit);
        Assert.False(bench.ViewModel.IsRunning);
        Assert.False(Directory.Exists(bench.LogFolder));
    });

    [Fact]
    public void A_failed_audit_is_explained_and_keeps_the_previous_results() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Answers["RunAuditAsync"] = _ => new IOException("disque plein");

        Assert.False(await bench.ViewModel.RunAuditAsync());

        Assert.Contains("L'audit a échoué", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.True(bench.ViewModel.HasAudit);
        Assert.Single(bench.ViewModel.PriorityFindings);
        Assert.False(bench.ViewModel.IsRunning);
    });

    [Fact]
    public void Nothing_is_applied_when_the_question_is_refused() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        bench.Answer = (_, _) => false;

        await bench.ViewModel.ApplyAsync();

        Assert.Single(bench.Questions);
        Assert.DoesNotContain("ApplyAsync", bench.Fake.Calls);
        Assert.False(bench.ViewModel.HasFixReport);
        Assert.False(bench.ViewModel.IsApplying);
    });

    [Fact]
    public void Nothing_is_asked_nor_applied_without_a_checked_change() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a", recommended: false));
        await bench.ViewModel.RunAuditAsync();

        Assert.False(bench.ViewModel.CanApply);
        await bench.ViewModel.ApplyAsync();

        Assert.Empty(bench.Questions);
        Assert.DoesNotContain("ApplyAsync", bench.Fake.Calls);
    });

    [Fact]
    public void Only_the_checked_changes_are_sent_with_a_restore_point() => UiThread.Run(async () =>
    {
        using var bench = Audited(
            TestBench.Change("M06.a"),
            TestBench.Change("M06.b", recommended: false),
            TestBench.Change("M06.c", advanced: true));
        IReadOnlyList<string>? sent = null;
        ApplyOptions? options = null;
        ApplyAnswersOk(bench);
        var apply = bench.Fake.Answers["ApplyAsync"];
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            sent = (IReadOnlyList<string>)args[0]!;
            options = (ApplyOptions)args[1]!;
            return apply(args);
        };
        await bench.ViewModel.RunAuditAsync();

        Assert.Equal(1, bench.ViewModel.SelectedCount);
        await bench.ViewModel.ApplyAsync();

        Assert.Equal(["M06.a"], sent);
        Assert.True(options!.CreateRestorePoint);
        Assert.False(options.ProceedWithoutRestorePoint);
        Assert.Contains("Corriger M06.a", bench.Questions[0].Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Corriger M06.b", bench.Questions[0].Message, StringComparison.Ordinal);
        Assert.Contains("point de restauration", bench.Questions[0].Message, StringComparison.Ordinal);
    });

    [Fact]
    public void Warnings_are_repeated_in_the_question() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a", warning: "Ceci coupe le Wi-Fi"));
        await bench.ViewModel.RunAuditAsync();
        bench.Answer = (_, _) => false;

        await bench.ViewModel.ApplyAsync();

        Assert.Contains("Ceci coupe le Wi-Fi", bench.Questions[0].Message, StringComparison.Ordinal);
    });

    /// <summary>Une stratégie posée fait parler Paramètres d'« organisation » : la question le dit avant, et seulement dans ce cas.</summary>
    [Fact]
    public void A_policy_among_the_checked_fixes_is_announced_in_the_question() => UiThread.Run(async () =>
    {
        var policy = TestBench.Change("M06.widgets") with
        {
            Writes = [new SettingWrite(SettingKey.Registry("HKLM", @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests"), SettingValue.Dword(0))],
        };
        using var bench = Audited(policy, TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        bench.Answer = (_, _) => false;

        await bench.ViewModel.ApplyAsync();
        foreach (var change in bench.ViewModel.Changes)
        {
            change.IsSelected = change.Change.Id == "M06.a";
        }

        await bench.ViewModel.ApplyAsync();

        Assert.Contains("gérés par votre organisation", bench.Questions[0].Message, StringComparison.Ordinal);
        Assert.DoesNotContain("organisation", bench.Questions[1].Message, StringComparison.Ordinal);
    });

    [Fact]
    public void A_blocking_reason_stops_every_fix() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        bench.Snapshot = bench.Snapshot with { BlockingReason = "PC géré par une organisation" };
        await bench.ViewModel.RunAuditAsync();

        Assert.True(bench.ViewModel.IsBlocked);
        Assert.False(bench.ViewModel.CanApply);
        await bench.ViewModel.ApplyAsync();

        Assert.Empty(bench.Questions);
        Assert.DoesNotContain("ApplyAsync", bench.Fake.Calls);
    });

    private const string OldStoreFolder = @"C:\Program Files\WindowsApps\Editeur.MAUS_0.8.5.0_x64__6c0b8wp3bzq1y\MAUS.exe";
    private const string NewStoreFolder = @"C:\Program Files\WindowsApps\Editeur.MAUS_0.8.6.0_x64__6c0b8wp3bzq1y\MAUS.exe";

    [Fact]
    public void A_weekly_task_left_on_the_old_store_folder_is_told_at_opening_and_moved_after_yes() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = NewStoreFolder;
        var moved = new List<DayOfWeek?>();
        bench.Fake.Answers["GetScheduleAsync"] = _ => new ScheduleState(DayOfWeek.Monday, moved.Count > 0 ? NewStoreFolder : OldStoreFolder);
        bench.Fake.Answers["SetScheduleAsync"] = args =>
        {
            moved.Add((DayOfWeek?)args[0]);
            return null;
        };

        await bench.ViewModel.CheckScheduleAtOpeningAsync();
        Assert.True(bench.ViewModel.IsScheduleOutdated);
        Assert.Empty(moved);

        bench.ViewModel.MoveScheduleCommand.Execute(null);
        await bench.ViewModel.CheckScheduleAtOpeningAsync();

        Assert.Single(bench.Questions);
        Assert.Equal([DayOfWeek.Monday], moved);
        Assert.False(bench.ViewModel.IsScheduleOutdated);
    });

    [Fact]
    public void A_task_with_the_rights_of_an_earlier_version_is_only_rebuilt_by_its_button() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = NewStoreFolder;
        var moved = new List<DayOfWeek?>();
        bench.Fake.Answers["GetScheduleAsync"] = _ => new ScheduleState(DayOfWeek.Friday, NewStoreFolder, KeepsOldRights: moved.Count == 0);
        bench.Fake.Answers["SetScheduleAsync"] = args =>
        {
            moved.Add((DayOfWeek?)args[0]);
            return null;
        };

        await bench.ViewModel.CheckScheduleAtOpeningAsync();
        Assert.True(bench.ViewModel.IsScheduleOutdated);
        Assert.Contains("droits administrateur", bench.ViewModel.ScheduleOutdatedText, StringComparison.Ordinal);
        Assert.Empty(moved);
        Assert.Empty(bench.Questions);

        bench.ViewModel.MoveScheduleCommand.Execute(null);
        await bench.ViewModel.CheckScheduleAtOpeningAsync();

        Assert.Contains("droits administrateur", Assert.Single(bench.Questions).Message, StringComparison.Ordinal);
        Assert.Equal([DayOfWeek.Friday], moved);
        Assert.False(bench.ViewModel.IsScheduleOutdated);
        Assert.Equal("L'audit de la semaine est remis en place sur cette version de MAUS.", bench.ViewModel.SimpleHome.Notice);
    });

    [Fact]
    public void An_old_folder_task_of_another_account_is_not_offered_for_a_move() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = NewStoreFolder;
        bench.Fake.Answers["GetScheduleAsync"] = _ => new ScheduleState(DayOfWeek.Monday, OldStoreFolder, OfAnotherAccount: true);

        await bench.ViewModel.CheckScheduleAtOpeningAsync();

        Assert.False(bench.ViewModel.IsScheduleOutdated);
    });

    [Fact]
    public void A_classic_installation_does_not_read_the_task_at_opening() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = @"C:\Program Files\MAUS\MAUS.exe";

        await bench.ViewModel.CheckScheduleAtOpeningAsync();

        Assert.DoesNotContain("GetScheduleAsync", bench.Fake.Calls);
        Assert.False(bench.ViewModel.IsScheduleOutdated);
    });

    /// <summary>
    /// Compte standard élevé avec le mot de passe d'un autre administrateur : un avertissement qui dit ce qui se passe, pas un
    /// blocage. Les corrections que le moteur propose (communes au PC) restent applicables.
    /// </summary>
    [Fact]
    public void Another_administrator_account_is_told_without_blocking_the_fixes_of_the_pc() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M01.uac"));
        ApplyAnswersOk(bench, "S1");
        bench.Snapshot = bench.Snapshot with { ElevatedAsAnotherUser = true };

        await bench.ViewModel.RunAuditAsync();

        Assert.Null(bench.ViewModel.BlockingReason);
        Assert.False(bench.ViewModel.IsBlocked);
        Assert.True(bench.ViewModel.HasOtherAccountNotice);
        Assert.Contains("autre compte administrateur", bench.ViewModel.OtherAccountNotice, StringComparison.Ordinal);
        Assert.DoesNotContain("Relancez MAUS depuis votre propre session", bench.ViewModel.OtherAccountNotice, StringComparison.Ordinal);
        Assert.True(bench.ViewModel.CanApply);

        await bench.ViewModel.ApplyAsync();

        Assert.Contains("ApplyAsync", bench.Fake.Calls);
    });

    [Fact]
    public void The_own_account_has_no_other_account_notice() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));

        await bench.ViewModel.RunAuditAsync();

        Assert.False(bench.ViewModel.HasOtherAccountNotice);
    });

    [Fact]
    public void Protection_turned_off_can_be_enabled_before_going_on() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        var calls = new List<ApplyOptions>();
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            calls.Add((ApplyOptions)args[1]!);
            return calls[^1].EnableProtectionIfNeeded
                ? new ApplyResult(null, [new ChangeOutcome("M06.a", "M06.a", ChangeStatus.Applied, "fait")], null)
                : ApplyResult.Block("Coupée", new RestorePointOutcome(RestorePointStatus.ProtectionDisabled, null, "Protection coupée"));
        };
        await bench.ViewModel.RunAuditAsync();

        await bench.ViewModel.ApplyAsync();

        Assert.Equal(2, calls.Count);
        Assert.True(calls[1].EnableProtectionIfNeeded);
        Assert.False(calls[1].ProceedWithoutRestorePoint);
        Assert.Contains("Activer la protection du système et continuer ?", bench.Questions[1].Message, StringComparison.Ordinal);
    });

    [Fact]
    public void Protection_turned_off_by_a_policy_is_never_offered() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        var calls = new List<ApplyOptions>();
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            calls.Add((ApplyOptions)args[1]!);
            return calls[^1].ProceedWithoutRestorePoint
                ? new ApplyResult(null, [new ChangeOutcome("M06.a", "M06.a", ChangeStatus.Applied, "fait")], null)
                : ApplyResult.Block("Stratégie", new RestorePointOutcome(RestorePointStatus.ProtectionDisabledByPolicy, null, "Coupée par une stratégie"));
        };
        await bench.ViewModel.RunAuditAsync();

        await bench.ViewModel.ApplyAsync();

        Assert.False(calls[^1].EnableProtectionIfNeeded);
        Assert.DoesNotContain(bench.Questions, q => q.Message.Contains("Activer la protection", StringComparison.Ordinal));
    });

    [Fact]
    public void Without_a_restore_point_going_on_needs_a_second_yes() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        var calls = new List<ApplyOptions>();
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            calls.Add((ApplyOptions)args[1]!);
            return calls[^1].ProceedWithoutRestorePoint
                ? new ApplyResult(null, [new ChangeOutcome("M06.a", "M06.a", ChangeStatus.Applied, "fait")], null)
                : ApplyResult.Block("Pas de point", new RestorePointOutcome(RestorePointStatus.Failed, null, "Point impossible"));
        };
        await bench.ViewModel.RunAuditAsync();
        var answers = new Queue<bool>([true, false]);
        bench.Answer = (_, _) => answers.Dequeue();

        await bench.ViewModel.ApplyAsync();

        Assert.Single(calls);
        Assert.Contains("Point impossible", bench.Questions[1].Message, StringComparison.Ordinal);
        Assert.True(bench.ViewModel.HasFixReport);

        bench.Answer = (_, _) => true;
        await bench.ViewModel.ApplyAsync();

        Assert.Equal(3, calls.Count);
        Assert.True(calls[2].ProceedWithoutRestorePoint);
    });

    [Fact]
    public void Going_on_without_a_point_never_asks_for_a_new_point() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        var calls = new List<ApplyOptions>();
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            calls.Add((ApplyOptions)args[1]!);
            return calls[^1].CreateRestorePoint
                ? ApplyResult.Block("Pas de point", new RestorePointOutcome(RestorePointStatus.Failed, null, "Point impossible"))
                : new ApplyResult(null, [new ChangeOutcome("M06.a", "M06.a", ChangeStatus.Applied, "fait")], null);
        };
        await bench.ViewModel.RunAuditAsync();

        await bench.ViewModel.ApplyAsync();

        Assert.Equal(2, calls.Count);
        Assert.True(calls[0].CreateRestorePoint);
        Assert.False(calls[0].ProceedWithoutRestorePoint);
        Assert.False(calls[1].CreateRestorePoint);
        Assert.True(calls[1].ProceedWithoutRestorePoint);
    });

    [Fact]
    public void Going_on_without_a_point_after_enabling_protection_keeps_that_choice() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        var calls = new List<ApplyOptions>();
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            calls.Add((ApplyOptions)args[1]!);
            return calls.Count switch
            {
                1 => ApplyResult.Block("Coupée", new RestorePointOutcome(RestorePointStatus.ProtectionDisabled, null, "Protection coupée")),
                2 => ApplyResult.Block("Pas de point", new RestorePointOutcome(RestorePointStatus.Failed, null, "Point impossible")),
                _ => new ApplyResult(null, [new ChangeOutcome("M06.a", "M06.a", ChangeStatus.Applied, "fait")], null),
            };
        };
        await bench.ViewModel.RunAuditAsync();

        await bench.ViewModel.ApplyAsync();

        Assert.Equal(3, calls.Count);
        Assert.True(calls[1].CreateRestorePoint);
        Assert.False(calls[2].CreateRestorePoint);
        Assert.True(calls[2].ProceedWithoutRestorePoint);
        Assert.True(calls[2].EnableProtectionIfNeeded);
    });

    [Fact]
    public void A_failed_verification_never_says_a_change_had_no_effect() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        ApplyAnswersOk(bench, "S1");
        IReadOnlyList<VerifiedOutcome>? recorded = null;
        bench.Fake.Answers["RecordVerificationAsync"] = args =>
        {
            recorded = (IReadOnlyList<VerifiedOutcome>)args[1]!;
            return null;
        };
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Answers["ApplyAsync"] = Chain(bench.Fake.Answers["ApplyAsync"], () => bench.Fake.Answers["RunAuditAsync"] = _ => new IOException("panne"));

        await bench.ViewModel.ApplyAsync();

        Assert.DoesNotContain(recorded!, v => v.Check == EffectCheck.NoEffect);
        Assert.NotEmpty(recorded!);
        Assert.Contains("L'audit a échoué", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.False(bench.ViewModel.IsApplying);

        static Func<object?[], object?> Chain(Func<object?[], object?> first, Action then) => args =>
        {
            var result = first(args);
            then();
            return result;
        };
    });

    [Fact]
    public void An_interrupted_fix_points_to_the_history_page() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        bench.Fake.Answers["ApplyAsync"] = _ => new EngineUnavailableException("canal fermé");
        await bench.ViewModel.RunAuditAsync();

        await bench.ViewModel.ApplyAsync();

        Assert.Contains("Historique", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.False(bench.ViewModel.IsApplying);
    });

    /// <summary>La raison finit déjà par un point : la phrase qui l'entoure n'en ajoute pas un second.</summary>
    [Fact]
    public void An_interrupted_fix_gives_its_reason_without_a_double_period() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        bench.Fake.Answers["ApplyAsync"] = _ => new TimeoutException();
        await bench.ViewModel.RunAuditAsync();

        await bench.ViewModel.ApplyAsync();

        Assert.StartsWith("Les corrections ont été interrompues : Windows n'a pas répondu à temps.", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.Contains("redémarrez le PC. Consultez la page « Historique »", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void After_an_interrupted_fix_the_history_never_says_that_nothing_was_changed() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        Assert.Contains("Aucune séance", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        var journal = bench.Fake.Answers["BrowseJournalAsync"];

        // Le moteur ne répond plus : le journal n'est plus lu, et la page le dit.
        bench.Fake.Answers["ApplyAsync"] = _ => new EngineUnavailableException("canal fermé");
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new EngineUnavailableException("canal fermé");
        await bench.ViewModel.ApplyAsync();
        Assert.DoesNotContain("Aucune séance", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        Assert.Contains("interrompues", bench.ViewModel.FixReport, StringComparison.Ordinal);

        // Le moteur répond encore : la séance écrite avant l'arrêt s'affiche, avec son annulation.
        bench.Sessions.Add(Session("coupée", DateTimeOffset.Now));
        bench.Fake.Answers["BrowseJournalAsync"] = journal;
        await bench.ViewModel.ApplyAsync();
        Assert.True(Assert.Single(bench.ViewModel.Sessions).CanRevert);
        Assert.Contains("interrompues", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void A_journal_not_read_again_after_the_fixes_never_passes_for_an_empty_one() => UiThread.Run(async () =>
    {
        // Tout est appliqué, puis le moteur s'arrête avant la vérification.
        using var bench = Audited(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Answers["ApplyAsync"] = _ =>
        {
            bench.Fake.Answers["RunAuditAsync"] = _ => new EngineUnavailableException("canal fermé");
            bench.Fake.Answers["BrowseJournalAsync"] = _ => new EngineUnavailableException("canal fermé");
            return new ApplyResult(null, [new ChangeOutcome("M06.a", "Corriger M06.a", ChangeStatus.Applied, "fait")], null);
        };

        await bench.ViewModel.ApplyAsync();

        Assert.DoesNotContain("Aucune séance", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        Assert.Contains("1 correction appliquée.", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void Fixes_undone_after_a_journal_failure_are_listed_in_the_report() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        bench.Fake.Answers["ApplyAsync"] = _ => new ApplyResult(null, [new ChangeOutcome("M06.a", "Corriger M06.a", ChangeStatus.Failed, "Le journal ne peut plus être écrit : valeurs d'origine remises.")], null, "Journal impossible à écrire.");
        await bench.ViewModel.RunAuditAsync();

        await bench.ViewModel.ApplyAsync();

        Assert.StartsWith("Journal impossible à écrire.", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.Contains("Corriger M06.a : Le journal ne peut plus être écrit : valeurs d'origine remises.", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.DoesNotContain("Ignoré", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void A_chosen_fix_the_engine_no_longer_offers_is_named_in_the_report() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"), TestBench.Change("M06.b"));
        bench.Fake.Answers["ApplyAsync"] = _ => new ApplyResult(null, [new ChangeOutcome("M06.a", "Corriger M06.a", ChangeStatus.Applied, "fait")], null);
        await bench.ViewModel.RunAuditAsync();

        await bench.ViewModel.ApplyAsync();

        Assert.Contains("1 correction appliquée.", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.Contains("[Ignoré] Corriger M06.b : Le nouveau contrôle ne la propose plus", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.DoesNotContain("[Ignoré] Corriger M06.a", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void Without_a_separate_engine_its_question_is_read_in_the_confirmation() => UiThread.Run(async () =>
    {
        const string Notice = "C'est un logiciel de sécurité : lisez ceci.";
        using var bench = Audited(TestBench.Change("M12.a") with { EngineQuestion = Notice });
        await bench.ViewModel.RunAuditAsync();
        bench.Answer = (_, _) => false;

        await bench.ViewModel.ApplyAsync();
        Assert.Contains(Notice, bench.Questions[^1].Message, StringComparison.Ordinal);

        // Avec un moteur séparé, c'est lui qui pose cette question : elle n'est pas lue deux fois.
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ => Task.FromResult(new ElevatedEngineSession(bench.Engine, () => false)));
        EngineHost.Current = onDemand;
        await bench.ViewModel.ApplyAsync();
        Assert.Equal(2, bench.Questions.Count);
        Assert.DoesNotContain(Notice, bench.Questions[^1].Message, StringComparison.Ordinal);
    });

    [Fact]
    public void A_profile_only_checks_boxes() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();

        bench.ViewModel.Profiles.Single(p => p.Name == FixProfile.None.Name).Command.Execute(null);

        Assert.Equal(0, bench.ViewModel.SelectedCount);
        Assert.Empty(bench.Questions);
        Assert.DoesNotContain("ApplyAsync", bench.Fake.Calls);
    });

    [Fact]
    public void Filters_keep_only_what_they_promise() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels",
        [
            TestBench.Finding("M06.red", FindingStatus.Problem, fixable: false),
            TestBench.Finding("M06.orange", FindingStatus.Warning, fixable: false),
            TestBench.Finding("M06.fix"),
            TestBench.Finding("M06.ok", FindingStatus.Ok, fixable: false),
        ], TimeSpan.Zero));
        bench.Plan.Add(TestBench.Change("M06.fix"));
        var vm = bench.ViewModel;
        await vm.RunAuditAsync();

        Assert.Equal(["Titre de M06.red", "Titre de M06.orange", "Titre de M06.fix"], vm.PriorityFindings.Select(f => f.Title));
        Assert.Contains(vm.OtherFindings, f => f.Title == "Titre de M06.ok");

        vm.FindingFilterChoice = vm.FindingFilterOptions.Single(o => o.Value == FindingFilter.RedOnly);
        Assert.Equal(["Titre de M06.red"], vm.PriorityFindings.Select(f => f.Title));

        vm.FindingFilterChoice = vm.FindingFilterOptions.Single(o => o.Value == FindingFilter.Fixable);
        Assert.Equal(["Titre de M06.fix"], vm.PriorityFindings.Select(f => f.Title));
    });

    /// <summary>Un réglage de goût n'est pas « à traiter » : il est dans le reste, son bouton mène à la correction, décochée jusque-là.</summary>
    [Fact]
    public void A_matter_of_taste_is_not_to_handle_and_its_fix_waits_unticked() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.gout").AsChoice(), TestBench.Finding("M06.fix")], TimeSpan.Zero));
        bench.Plan.AddRange([TestBench.Change("M06.gout").AsChoice(), TestBench.Change("M06.fix")]);
        var vm = bench.ViewModel;
        await vm.RunAuditAsync();

        Assert.Equal(["M06.fix"], vm.PriorityFindings.Select(f => f.Id));
        Assert.Equal("Corriger", vm.PriorityFindings[0].FixLabel);
        var choice = vm.OtherFindings.Single(f => f.Id == "M06.gout");
        Assert.True(choice.CanFix);
        Assert.False(choice.CanAcknowledge);
        Assert.Equal("Voir la correction", choice.FixLabel);
        Assert.Equal(["M06.gout"], vm.MoreChanges.Select(c => c.Change.Id));
        Assert.False(vm.MoreChanges[0].IsSelected);
        Assert.Contains("affaire de goût", vm.MoreChanges[0].Description, StringComparison.Ordinal);

        choice.FixCommand.Execute(null);

        Assert.True(vm.MoreChanges[0].IsSelected);
    });

    /// <summary>Le plan n'a rien pour un réglage de goût qui se corrige : MAUS ne dit pas que tout est en ordre.</summary>
    [Fact]
    public void A_choice_without_its_fix_is_not_said_to_be_in_order() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.gout").AsChoice()], TimeSpan.Zero));
        await bench.ViewModel.RunAuditAsync();

        Assert.Contains("n'a pas pu être préparée", bench.ViewModel.ChangesSummary, StringComparison.Ordinal);
    });

    [Fact]
    public void Marking_a_finding_asks_first_and_warns_about_a_red_problem() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var red = TestBench.Finding("M06.red", FindingStatus.Problem);
        bench.Results.Add(new("M06", "Effets visuels", [red], TimeSpan.Zero));
        await bench.ViewModel.RunAuditAsync();
        IFindingActions actions = bench.ViewModel;
        bench.Answer = (_, _) => false;

        await actions.AcknowledgeAsync("M06", red, true);

        Assert.Empty(bench.Store.Load().Acknowledged);
        Assert.Contains("problème de sécurité ou de fiabilité", bench.Questions[0].Message, StringComparison.Ordinal);

        bench.Answer = (_, _) => true;
        await actions.AcknowledgeAsync("M06", red, true);

        Assert.Equal("M06.red", Assert.Single(bench.Store.Load().Acknowledged).FindingId);
        Assert.Contains("RunModuleAsync", bench.Fake.Calls);

        var questions = bench.Questions.Count;
        await actions.AcknowledgeAsync("M06", red, false);

        Assert.Empty(bench.Store.Load().Acknowledged);
        Assert.Equal(questions, bench.Questions.Count);
    });

    /// <summary>La stratégie qui bloque les mises à jour, lue par les modules 1 et 3, avec ou sans longue pause, et avec ou sans une cause que seul le Module 3 lit.</summary>
    [Theory]
    [InlineData(false, false, new[] { "M01.wu-auto-update" })]
    [InlineData(true, false, new[] { "M01.wu-auto-update", "M01.wu-pause" })]
    [InlineData(false, true, new[] { "M01.wu-auto-update", "M03.automatic-updates" })]
    [InlineData(true, true, new[] { "M01.wu-auto-update", "M01.wu-pause", "M03.automatic-updates" })]
    public void The_home_the_findings_page_and_the_report_count_the_same_things(bool paused, bool ownCause, string[] expected) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        AddBlockedUpdates(bench, paused, ownCause);
        await bench.ViewModel.RunAuditAsync();
        var model = bench.ViewModel;

        Assert.Equal(expected, model.PriorityFindings.Select(f => f.Id).Order(StringComparer.Ordinal));
        Assert.Contains($"({expected.Length})", model.PriorityTitle, StringComparison.Ordinal);
        Assert.Equal(expected.Length, model.ScoreDetail.Split(Environment.NewLine).Sum(part => int.Parse(part.Trim().Split('\u00A0')[0], System.Globalization.CultureInfo.InvariantCulture)));
        Assert.StartsWith(expected.Length + (expected.Length == 1 ? " point" : " points") + " à voir", model.SimpleHome.Verdict, StringComparison.Ordinal);
        Assert.Equal(expected, Maus.Core.Reporting.HealthScore.OncePerSubject(bench.Results.SelectMany(r => r.Findings).Where(f => f.Status is FindingStatus.Problem or FindingStatus.Warning)).Select(f => f.Id).Order(StringComparer.Ordinal));
    });

    /// <summary>Avec des optimisations : la page Constats et la carte des étapes donnent les deux nombres de l'accueil simple, pas leur somme seule.</summary>
    [Fact]
    public void With_optimizations_the_findings_page_gives_the_same_two_numbers_as_the_home() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        AddBlockedUpdates(bench, paused: true, ownCause: true);
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a"), TestBench.Finding("M06.b", fixable: false)], TimeSpan.Zero));
        bench.Plan.Add(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        var model = bench.ViewModel;

        Assert.StartsWith("3 points à voir, ", model.SimpleHome.Verdict, StringComparison.Ordinal);
        Assert.Equal("À traiter d'abord (3 points à voir, 2 à optimiser)", model.PriorityTitle);
        Assert.Equal(2, model.JourneyStep);
        Assert.StartsWith("L'audit a relevé 3 points à voir et 2 à optimiser. ", model.NextStepText, StringComparison.Ordinal);

        // Un filtre : combien de cartes sont montrées, sur toutes.
        model.FindingFilterChoice = model.FindingFilterOptions.Single(o => o.Value == FindingFilter.RedOnly);
        Assert.Equal("À traiter d'abord (2 sur 5)", model.PriorityTitle);
    });

    [Theory]
    [InlineData("M01.wu-auto-update", false, false, new[] { "M01.wu-auto-update", "M03.automatic-updates" })]
    [InlineData("M01.wu-pause", true, false, new[] { "M01.wu-pause", "M03.automatic-updates" })]
    [InlineData("M01.wu-auto-update", true, false, new[] { "M01.wu-auto-update" })]
    [InlineData("M01.wu-auto-update", false, true, new[] { "M01.wu-auto-update" })]
    [InlineData("M03.automatic-updates", true, true, new[] { "M03.automatic-updates" })]
    [InlineData("M03.automatic-updates", false, false, new[] { "M03.automatic-updates" })]
    public void A_wanted_mark_covers_its_card_and_nothing_else(string id, bool paused, bool ownCause, string[] expected) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        AddBlockedUpdates(bench, paused, ownCause);
        await bench.ViewModel.RunAuditAsync();
        IFindingActions actions = bench.ViewModel;
        var finding = bench.Results.SelectMany(r => r.Findings).Single(f => f.Id == id);

        await actions.AcknowledgeAsync(id[..3], finding, true);
        Assert.Equal(expected, bench.Store.Load().Acknowledged.Select(a => a.FindingId).Order(StringComparer.Ordinal));

        await actions.AcknowledgeAsync(id[..3], finding, false);
        Assert.Empty(bench.Store.Load().Acknowledged);
    });

    /// <summary>
    /// Le conseil du Module 3 parle de la correction de <c>M01.wu-auto-update</c> : marquer ce constat, ou le signaler de nouveau, relit
    /// aussi le Module 3, même quand sa carte garde sa propre cause. Une autre marque, ou un Module 3 sans rien à dire, ne le relit pas.
    /// </summary>
    [Theory]
    [InlineData("M01.wu-auto-update", FindingStatus.Warning, new[] { "M01", "M03" })]
    [InlineData("M01.wu-auto-update", FindingStatus.Ok, new[] { "M01" })]
    [InlineData("M01.wu-pause", FindingStatus.Warning, new[] { "M01" })]
    public void A_mark_on_blocked_updates_also_reads_the_updates_module_again(string id, FindingStatus updates, string[] expected) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        AddBlockedUpdates(bench, paused: true, ownCause: true);
        bench.Results[1] = bench.Results[1] with { Findings = [.. bench.Results[1].Findings.Select(f => f with { Status = updates })] };
        var read = new List<string>();
        bench.Fake.Answers["RunModuleAsync"] = args =>
        {
            read.Add((string)args[0]!);
            return bench.Results.Find(r => r.ModuleId == (string)args[0]!);
        };
        await bench.ViewModel.RunAuditAsync();
        IFindingActions actions = bench.ViewModel;
        var finding = bench.Results[0].Findings.Single(f => f.Id == id);

        await actions.AcknowledgeAsync("M01", finding, true);
        Assert.Equal(expected, read.Order(StringComparer.Ordinal));

        read.Clear();
        await actions.AcknowledgeAsync("M01", finding, false);
        Assert.Equal(expected, read.Order(StringComparer.Ordinal));
    });

    /// <summary>Deux cartes marquées par deux confirmations : en signaler une de nouveau laisse l'autre marquée.</summary>
    [Theory]
    [InlineData(false, true, "M01.wu-auto-update", "M03.automatic-updates", new[] { "M03.automatic-updates" })]
    [InlineData(false, true, "M03.automatic-updates", "M01.wu-auto-update", new[] { "M01.wu-auto-update" })]
    [InlineData(true, false, "M01.wu-auto-update", "M01.wu-pause", new[] { "M01.wu-pause", "M03.automatic-updates" })]
    [InlineData(true, false, "M01.wu-pause", "M01.wu-auto-update", new[] { "M01.wu-auto-update" })]
    public void Reporting_a_card_again_leaves_the_other_marked_cards(bool paused, bool ownCause, string again, string other, string[] kept) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        AddBlockedUpdates(bench, paused, ownCause);
        await bench.ViewModel.RunAuditAsync();
        IFindingActions actions = bench.ViewModel;
        Finding Shown(string id) => bench.Results.SelectMany(r => r.Findings).Single(f => f.Id == id);

        await actions.AcknowledgeAsync(again[..3], Shown(again), true);
        await actions.AcknowledgeAsync(other[..3], Shown(other), true);
        Assert.Equal(2, bench.Questions.Count);

        // L'audit suivant rend les constats marqués, sans couleur.
        var marked = bench.Store.Load().Acknowledged.Select(a => a.FindingId).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < bench.Results.Count; i++)
        {
            bench.Results[i] = bench.Results[i] with { Findings = [.. bench.Results[i].Findings.Select(f => marked.Contains(f.Id) ? f with { Status = FindingStatus.Info, AcknowledgedFrom = f.Status } : f)] };
        }

        await bench.ViewModel.RunAuditAsync();
        Assert.Empty(bench.ViewModel.PriorityFindings);

        await actions.AcknowledgeAsync(again[..3], Shown(again), false);
        Assert.Equal(kept, bench.Store.Load().Acknowledged.Select(a => a.FindingId).Order(StringComparer.Ordinal));
    });

    private static void AddBlockedUpdates(TestBench bench, bool paused, bool ownCause)
    {
        bench.Results.Add(new("M01", "Audit", [TestBench.Finding("M01.wu-pause", paused ? FindingStatus.Problem : FindingStatus.Ok), TestBench.Finding("M01.wu-auto-update", FindingStatus.Problem)], TimeSpan.Zero));
        bench.Results.Add(new("M03", "Mises à jour", [TestBench.Finding("M03.automatic-updates", FindingStatus.Warning, fixable: false) with { HasOwnCause = ownCause }], TimeSpan.Zero));
        bench.Plan.Add(TestBench.Change("M01.wu-auto-update"));
        bench.Plan.Add(TestBench.Change("M01.wu-pause"));
    }

    [Fact]
    public void Marking_a_finding_updates_the_simple_home_without_moving_it_or_dating_a_new_test() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var finding = TestBench.Finding("M06.a");
        bench.Results.Add(new("M06", "Effets visuels", [finding, TestBench.Finding("M06.b", FindingStatus.Warning, fixable: false)], TimeSpan.Zero));
        bench.Plan.Add(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;
        var tested = home.LastTest;
        Assert.Single(home.OptimizeLines);
        home.Step = SimpleStep.DoItYourself;

        // Le module relancé rend le constat marqué, et plus aucune correction.
        bench.Plan.Clear();
        bench.Results[0] = new("M06", "Effets visuels", [finding with { Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Improvable }, TestBench.Finding("M06.b", FindingStatus.Warning, fixable: false)], TimeSpan.Zero);
        await ((IFindingActions)bench.ViewModel).AcknowledgeAsync("M06", finding, true);

        Assert.Empty(home.OptimizeLines);
        Assert.Equal("1 point à voir par vous-même", home.Verdict);
        Assert.Equal(tested, home.LastTest);
        Assert.Equal(SimpleStep.DoItYourself, home.Step);
    });

    private static JournalSession Session(string id, DateTimeOffset created) => new()
    {
        Id = id,
        CreatedAt = created,
        Entries =
        [
            new JournalEntry
            {
                ChangeId = "M06.a",
                ModuleId = "M06",
                ChangeTitle = "Corriger M06.a",
                Key = TestBench.Key("M06.a"),
                State = EntryState.Applied,
            },
        ],
    };

    [Fact]
    public void A_session_of_another_account_says_so_and_only_keeps_what_this_account_can_undo()
    {
        const string Mine = "S-1-5-21-1-1001";
        const string Other = "S-1-5-21-1-1002";
        var profile = new JournalSession
        {
            Id = "s",
            CreatedAt = DateTimeOffset.Now,
            UserSid = Other,
            Entries = Session("s", DateTimeOffset.Now).Entries,
        };

        var vm = new SessionViewModel(profile, (_, _) => Task.CompletedTask, Mine);

        Assert.True(vm.IsFromAnotherAccount);
        Assert.Contains("autre compte", vm.Header, StringComparison.Ordinal);
        Assert.False(vm.CanRevert);
        Assert.DoesNotContain("annulable", vm.Header, StringComparison.Ordinal);
        Assert.False(vm.Changes.Single().CanRevert);
        Assert.Contains("autre compte", vm.Changes.Single().Note, StringComparison.Ordinal);

        var own = new SessionViewModel(profile, (_, _) => Task.CompletedTask, Other);
        Assert.False(own.IsFromAnotherAccount);
        Assert.DoesNotContain("autre compte", own.Header, StringComparison.Ordinal);
        Assert.EndsWith("  ·  annulable", own.Header, StringComparison.Ordinal);
        Assert.True(own.CanRevert);

        // Séance d'avant la 0.8.6, sans compte noté : comme avant.
        var old = new SessionViewModel(Session("s", DateTimeOffset.Now), (_, _) => Task.CompletedTask, Mine);
        Assert.False(old.IsFromAnotherAccount);
        Assert.True(old.CanRevert);
    }

    [Fact]
    public void Undoing_today_leaves_the_sessions_of_another_account() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var mine = Session("mine", DateTime.Today.AddHours(12));
        var other = new JournalSession
        {
            Id = "other",
            CreatedAt = DateTime.Today.AddHours(12),
            UserSid = "S-1-5-21-1-9999",
            Entries = Session("other", DateTime.Today.AddHours(12)).Entries,
        };
        bench.Sessions.AddRange([mine, other]);
        var reverted = AnswerReverts(bench);
        await bench.ViewModel.RunAuditAsync();
        bench.Answer = (_, _) => true;

        await bench.ViewModel.RevertTodayAsync();

        Assert.Equal(["mine"], reverted.Select(r => r.Id));
    });

    /// <summary>La réparation de Windows peut finir pendant une annulation : son résultat reste dans le compte rendu.</summary>
    [Fact]
    public void The_result_of_a_repair_that_ends_during_an_undo_stays_in_its_report() => UiThread.Run(async () =>
    {
        const string Verdict = "SFC : aucun fichier abîmé.";
        using var bench = new TestBench();
        bench.Sessions.Add(Session("mine", DateTime.Today.AddHours(12)));
        AnswerReverts(bench);
        var revert = bench.Fake.Answers["RevertAsync"];
        var repair = new TaskCompletionSource<ToolOutcome>();
        bench.Fake.Answers["RunToolAsync"] = _ => repair.Task;
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.RepairWindowsCommand.Execute(null);
        bench.Fake.Answers["RevertAsync"] = args =>
        {
            Assert.True(bench.ViewModel.IsWriting);
            repair.SetResult(new ToolOutcome(true, Verdict));
            return revert(args);
        };

        await bench.ViewModel.RevertTodayAsync();
        await Task.Delay(50);

        Assert.StartsWith("Annulation", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.Equal(2, bench.ViewModel.FixReport.Split(Verdict).Length);
    });

    /// <summary>Une réparation finie hors de toute annulation a déjà rendu son résultat : le compte rendu suivant ne le reprend pas.</summary>
    [Fact]
    public void The_result_of_a_repair_already_shown_does_not_come_back_in_the_next_report() => UiThread.Run(async () =>
    {
        const string Verdict = "SFC : aucun fichier abîmé.";
        using var bench = new TestBench();
        bench.Sessions.Add(Session("mine", DateTime.Today.AddHours(12)));
        AnswerReverts(bench);
        bench.Fake.Answers["RunToolAsync"] = _ => new ToolOutcome(true, Verdict);
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.SelectedTab = MainViewModel.TabFixes;
        bench.ViewModel.RepairWindowsCommand.Execute(null);
        await Until(() => bench.ViewModel.FixReport.Contains(Verdict, StringComparison.Ordinal));
        Assert.Contains(Verdict, bench.ViewModel.FixReport, StringComparison.Ordinal);

        await bench.ViewModel.RevertTodayAsync();

        Assert.StartsWith("Annulation", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.DoesNotContain(Verdict, bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    /// <summary>
    /// La réparation peut finir pendant que « Annuler ? » est ouverte. « Oui » : le compte rendu de l'annulation garde son résultat.
    /// « Non » : le compte rendu resté à l'écran l'a montré, et le suivant ne le reprend pas.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_result_of_a_repair_that_ends_during_the_undo_question_is_not_lost(bool accepted) => UiThread.Run(async () =>
    {
        const string Verdict = "SFC : aucun fichier abîmé.";
        using var bench = new TestBench();
        bench.Sessions.Add(Session("mine", DateTime.Today.AddHours(12)));
        AnswerReverts(bench);
        var repair = new TaskCompletionSource<ToolOutcome>();
        bench.Fake.Answers["RunToolAsync"] = _ => repair.Task;
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.SelectedTab = MainViewModel.TabHistory;
        bench.ViewModel.RepairWindowsCommand.Execute(null);
        bench.Answer = (_, _) =>
        {
            // Une vraie question laisse la fenêtre continuer son travail derrière elle.
            repair.SetResult(new ToolOutcome(true, Verdict));
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.False(bench.ViewModel.IsWriting);
            Assert.Contains(Verdict, bench.ViewModel.FixReport, StringComparison.Ordinal);
            return accepted;
        };

        await bench.ViewModel.RevertTodayAsync();

        Assert.Equal(accepted, bench.ViewModel.FixReport.StartsWith("Annulation", StringComparison.Ordinal));
        Assert.Equal(2, bench.ViewModel.FixReport.Split(Verdict).Length);

        bench.Answer = (_, _) => true;
        await bench.ViewModel.RevertTodayAsync();

        Assert.StartsWith("Annulation", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.DoesNotContain(Verdict, bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    /// <summary>Réparation finie pendant que l'accueil est affiché : son résultat attend que Corrections ou Historique l'ait montré.</summary>
    [Fact]
    public void The_result_of_a_repair_that_ends_away_from_its_page_waits_until_it_is_shown() => UiThread.Run(async () =>
    {
        const string Verdict = "SFC : aucun fichier abîmé.";
        using var bench = new TestBench();
        bench.Sessions.Add(Session("mine", DateTime.Today.AddHours(12)));
        AnswerReverts(bench);
        bench.Fake.Answers["RunToolAsync"] = _ => new ToolOutcome(true, Verdict);
        await bench.ViewModel.RunAuditAsync();
        Assert.Equal(MainViewModel.TabHome, bench.ViewModel.SelectedTab);
        bench.ViewModel.RepairWindowsCommand.Execute(null);
        await Until(() => bench.ViewModel.FixReport.Contains(Verdict, StringComparison.Ordinal));

        for (var i = 0; i < 2; i++)
        {
            await bench.ViewModel.RevertTodayAsync();

            Assert.StartsWith("Annulation", bench.ViewModel.FixReport, StringComparison.Ordinal);
            Assert.Equal(2, bench.ViewModel.FixReport.Split(Verdict).Length);
        }

        bench.ViewModel.SelectedTab = MainViewModel.TabHistory;
        bench.ViewModel.SelectedTab = MainViewModel.TabHome;
        await bench.ViewModel.RevertTodayAsync();

        Assert.StartsWith("Annulation", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.DoesNotContain(Verdict, bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void A_weekly_task_of_another_account_is_shown_and_never_changed_without_asking() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["GetScheduleAsync"] = _ => new Maus.Core.Engine.Broker.ScheduleState(DayOfWeek.Monday, "maus.exe", OfAnotherAccount: true);
        await bench.ViewModel.RunAuditAsync();
        for (var i = 0; i < 200 && !bench.ViewModel.HasScheduleNotice; i++)
        {
            await Task.Delay(10);
        }

        Assert.Contains("autre compte", bench.ViewModel.ScheduleNotice, StringComparison.Ordinal);
        bench.Answer = (_, _) => false;

        bench.ViewModel.ScheduleChoice = bench.ViewModel.ScheduleOptions[0];
        for (var i = 0; i < 200 && bench.Questions.Count == 0; i++)
        {
            await Task.Delay(10);
        }

        Assert.Contains("autre compte", bench.Questions[0].Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SetScheduleAsync", bench.Fake.Calls);
    });

    private const string OnUsbStick = @"E:\Outils\MAUS\MAUS.exe";

    /// <summary>Seul E: est une clé USB. Le vrai type des lecteurs de ce PC n'est jamais lu.</summary>
    private static DriveType UsbStickOnE(string root) => root == @"E:\" ? DriveType.Removable : DriveType.Fixed;

    /// <summary>Lancé depuis une clé USB : refusé avec la raison, sans aucune question, et la liste reprend le vrai jour ; « Désactivé » reste accepté.</summary>
    [Fact]
    public void Weekly_audit_is_refused_from_a_removable_drive_and_off_is_still_accepted() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = OnUsbStick;
        bench.ViewModel.DriveTypeOf = UsbStickOnE;
        var days = new List<DayOfWeek?>();
        bench.Fake.Answers["GetScheduleAsync"] = _ => new ScheduleState(DayOfWeek.Monday, "maus.exe");
        bench.Fake.Answers["SetScheduleAsync"] = args =>
        {
            days.Add((DayOfWeek?)args[0]);
            return null;
        };
        await bench.ViewModel.LoadWeeklySettingsAsync();
        var listTold = false;
        bench.ViewModel.PropertyChanged += (_, e) => listTold |= e.PropertyName == nameof(MainViewModel.ScheduleChoice);

        bench.ViewModel.ScheduleChoice = bench.ViewModel.ScheduleOptions.Single(o => o.Value == DayOfWeek.Friday);
        await Until(() => bench.ViewModel.HasScheduleResult && listTold);

        Assert.Equal(@"Ce MAUS est lancé depuis E:\, un lecteur que l'on retire : l'audit de la semaine ne pourrait plus se faire. Installez MAUS, puis programmez l'audit.", bench.ViewModel.ScheduleResult);
        Assert.Empty(bench.Questions);
        Assert.Empty(days);
        Assert.True(listTold);
        Assert.Equal(DayOfWeek.Monday, bench.ViewModel.ScheduleChoice.Value);

        bench.ViewModel.ScheduleChoice = bench.ViewModel.ScheduleOptions[0];
        await Until(() => bench.ViewModel.ScheduleResult.StartsWith("Audit automatique", StringComparison.Ordinal));

        Assert.Null(Assert.Single(days));
        Assert.StartsWith("Audit automatique arrêté", bench.ViewModel.ScheduleResult, StringComparison.Ordinal);
    });

    /// <summary>Hors de Program Files et du Store, la question dit, dans son propre paragraphe, que l'audit ne se fera plus si ce dossier bouge. Il reste accepté.</summary>
    [Fact]
    public void Weekly_audit_from_another_folder_says_in_the_question_what_happens_if_it_moves() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = @"D:\Outils\MAUS\MAUS.exe";
        bench.ViewModel.DriveTypeOf = UsbStickOnE;
        await bench.ViewModel.LoadWeeklySettingsAsync();

        bench.ViewModel.ScheduleChoice = bench.ViewModel.ScheduleOptions.Single(o => o.Value == DayOfWeek.Friday);
        await Until(() => bench.ViewModel.HasScheduleResult);

        var paragraphs = Assert.Single(bench.Questions).Message.Split(Environment.NewLine + Environment.NewLine);
        Assert.Equal(4, paragraphs.Length);
        Assert.StartsWith("MAUS va créer une tâche", paragraphs[0], StringComparison.Ordinal);
        Assert.Equal(@"À savoir : Ce MAUS est lancé depuis D:\Outils\MAUS : si ce dossier est déplacé ou supprimé, l'audit ne se fera plus.", paragraphs[1]);
        Assert.Contains("« Désactivé »", paragraphs[2], StringComparison.Ordinal);
        Assert.StartsWith("Audit automatique programmé", bench.ViewModel.ScheduleResult, StringComparison.Ordinal);
    });

    /// <summary>Un partage réseau n'a pas de lettre, et .NET refuse sa racine par une erreur : la question vient quand même, avec sa phrase de plus, et le jour est accepté.</summary>
    [Fact]
    public void Weekly_audit_from_a_network_share_is_asked_as_from_any_other_folder() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = @"\\serveur\partage\MAUS\MAUS.exe";
        Assert.Throws<ArgumentException>(() => bench.ViewModel.DriveTypeOf(@"\\serveur\partage"));
        await bench.ViewModel.LoadWeeklySettingsAsync();

        bench.ViewModel.ScheduleChoice = bench.ViewModel.ScheduleOptions.Single(o => o.Value == DayOfWeek.Friday);
        await Until(() => bench.ViewModel.HasScheduleResult);

        Assert.StartsWith("Audit automatique programmé", bench.ViewModel.ScheduleResult, StringComparison.Ordinal);
        Assert.Contains(@"À savoir : Ce MAUS est lancé depuis \\serveur\partage\MAUS : si ce dossier est déplacé ou supprimé", Assert.Single(bench.Questions).Message, StringComparison.Ordinal);
    });

    /// <summary>MAUS installé, dans Program Files ou par le Store sur un autre disque : ni refus ni phrase de plus, même si Windows dit ce lecteur amovible.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(@"E:\WindowsApps\Editeur.MAUS_0.8.6.0_x64__6c0b8wp3bzq1y\MAUS.exe")]
    public void Weekly_audit_of_an_installed_maus_is_neither_refused_nor_warned_about(string? storeApp) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = storeApp ?? bench.ViewModel.CurrentExecutable;
        bench.ViewModel.DriveTypeOf = _ => DriveType.Removable;
        await bench.ViewModel.LoadWeeklySettingsAsync();

        bench.ViewModel.ScheduleChoice = bench.ViewModel.ScheduleOptions.Single(o => o.Value == DayOfWeek.Friday);
        await Until(() => bench.ViewModel.HasScheduleResult);

        Assert.StartsWith("Audit automatique programmé", bench.ViewModel.ScheduleResult, StringComparison.Ordinal);
        Assert.DoesNotContain("À savoir", Assert.Single(bench.Questions).Message, StringComparison.Ordinal);
    });

    /// <summary>« Remettre en place » pose la même tâche : même refus depuis une clé USB, même phrase de plus depuis un autre dossier.</summary>
    [Fact]
    public void Weekly_audit_is_not_put_back_from_a_removable_drive_either() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = OnUsbStick;
        bench.ViewModel.DriveTypeOf = UsbStickOnE;
        bench.Fake.Answers["GetScheduleAsync"] = _ => new ScheduleState(DayOfWeek.Monday, "maus.exe", KeepsOldRights: true);
        await bench.ViewModel.LoadWeeklySettingsAsync();
        Assert.True(bench.ViewModel.IsScheduleOutdated);

        bench.ViewModel.MoveScheduleCommand.Execute(null);
        await Until(() => bench.ViewModel.StatusText.Contains("un lecteur que l'on retire", StringComparison.Ordinal));

        Assert.StartsWith(@"Ce MAUS est lancé depuis E:\, un lecteur que l'on retire", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Empty(bench.Questions);
        Assert.True(bench.ViewModel.IsScheduleOutdated);

        bench.ViewModel.CurrentExecutable = @"D:\Outils\MAUS\MAUS.exe";
        bench.Answer = (_, _) => false;
        bench.ViewModel.MoveScheduleCommand.Execute(null);
        await Until(() => bench.Questions.Count > 0);

        Assert.Contains(@"À savoir : Ce MAUS est lancé depuis D:\Outils\MAUS : si ce dossier est déplacé ou supprimé", Assert.Single(bench.Questions).Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SetScheduleAsync", bench.Fake.Calls);
    });

    /// <summary>Hors des essais, c'est Windows qui donne le type du lecteur : son propre disque est fixe.</summary>
    [Fact]
    public void Weekly_audit_asks_windows_for_the_type_of_the_drive() => UiThread.Run(() =>
    {
        using var bench = new TestBench();

        Assert.Equal(DriveType.Fixed, bench.ViewModel.DriveTypeOf(Path.GetPathRoot(Environment.SystemDirectory)!));
        return Task.CompletedTask;
    });

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(10);
        }
    }

    /// <summary>La tâche d'un autre compte ne se voit qu'avec les droits : elle est relue avant la question, pas seulement après l'audit.</summary>
    [Fact]
    public void The_weekly_task_is_read_again_before_it_is_replaced() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        await bench.ViewModel.LoadWeeklySettingsAsync();
        Assert.False(bench.ViewModel.HasScheduleNotice);
        bench.Fake.Answers["GetScheduleAsync"] = _ => new ScheduleState(DayOfWeek.Monday, "maus.exe", OfAnotherAccount: true);
        bench.Answer = (_, _) => false;

        bench.ViewModel.ScheduleChoice = bench.ViewModel.ScheduleOptions.Single(o => o.Value == DayOfWeek.Friday);
        await Until(() => bench.ViewModel.HasScheduleNotice);

        Assert.Contains("autre compte", Assert.Single(bench.Questions).Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SetScheduleAsync", bench.Fake.Calls);
    });

    [Fact]
    public void A_weekly_task_that_cannot_be_read_is_not_replaced() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        await bench.ViewModel.LoadWeeklySettingsAsync();
        Assert.True(bench.ViewModel.IsScheduleRead);
        bench.Fake.Answers["GetScheduleAsync"] = _ => new EngineException("moteur absent");

        bench.ViewModel.ScheduleChoice = bench.ViewModel.ScheduleOptions.Single(o => o.Value == DayOfWeek.Friday);
        await Until(() => !bench.ViewModel.IsScheduleRead);

        Assert.False(bench.ViewModel.IsScheduleRead);
        Assert.Contains("n'a pas pu être modifié", bench.ViewModel.ScheduleResult, StringComparison.Ordinal);
        Assert.DoesNotContain("SetScheduleAsync", bench.Fake.Calls);
    });

    /// <summary>Le changement est fait, seule la relecture échoue : le message et la liste disent le changement.</summary>
    [Theory]
    [InlineData(null, DayOfWeek.Friday, "Audit automatique programmé")]
    [InlineData(DayOfWeek.Monday, null, "Audit automatique arrêté")]
    public void A_change_of_the_weekly_task_stays_said_when_it_cannot_be_read_again(DayOfWeek? before, DayOfWeek? after, string expected) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var changed = false;
        bench.Fake.Answers["GetScheduleAsync"] = _ => changed ? new EngineException("la tâche n'a pas été modifiée") : new ScheduleState(before, "maus.exe");
        bench.Fake.Answers["SetScheduleAsync"] = _ =>
        {
            changed = true;
            return null;
        };
        await bench.ViewModel.LoadWeeklySettingsAsync();
        Assert.Equal(before, bench.ViewModel.ScheduleChoice.Value);

        bench.ViewModel.ScheduleChoice = bench.ViewModel.ScheduleOptions.Single(o => o.Value == after);
        await Until(() => !bench.ViewModel.IsScheduleRead);

        Assert.False(bench.ViewModel.IsScheduleRead);
        Assert.Contains(expected, bench.ViewModel.ScheduleResult, StringComparison.Ordinal);
        Assert.DoesNotContain("modifié", bench.ViewModel.ScheduleResult, StringComparison.Ordinal);
        Assert.Equal(after, bench.ViewModel.ScheduleChoice.Value);
    });

    [Fact]
    public void A_weekly_task_put_back_stays_said_when_it_cannot_be_read_again() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = NewStoreFolder;
        var moved = false;
        bench.Fake.Answers["GetScheduleAsync"] = _ => moved ? new EngineException("moteur absent") : new ScheduleState(DayOfWeek.Monday, OldStoreFolder);
        bench.Fake.Answers["SetScheduleAsync"] = _ =>
        {
            moved = true;
            return null;
        };
        await bench.ViewModel.CheckScheduleAtOpeningAsync();

        bench.ViewModel.MoveScheduleCommand.Execute(null);
        await Until(() => !bench.ViewModel.IsScheduleRead);

        Assert.True(moved);
        Assert.False(bench.ViewModel.IsScheduleRead);
        Assert.Equal("L'audit de la semaine est remis en place sur cette version de MAUS.", bench.ViewModel.SimpleHome.Notice);
        Assert.False(bench.ViewModel.IsScheduleOutdated);
    });

    /// <summary>La tâche vient d'être retirée ou recréée par la liste : l'accueil ne propose plus de la remettre en place.</summary>
    [Theory]
    [InlineData(OldStoreFolder, false, null)]
    [InlineData(OldStoreFolder, false, DayOfWeek.Friday)]
    [InlineData(NewStoreFolder, true, null)]
    public void A_changed_weekly_task_is_no_longer_offered_for_a_move_when_it_cannot_be_read_again(string command, bool oldRights, DayOfWeek? after) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = NewStoreFolder;
        var changed = false;
        bench.Fake.Answers["GetScheduleAsync"] = _ => changed ? new EngineException("moteur absent") : new ScheduleState(DayOfWeek.Monday, command, KeepsOldRights: oldRights);
        bench.Fake.Answers["SetScheduleAsync"] = _ =>
        {
            changed = true;
            return null;
        };
        await bench.ViewModel.CheckScheduleAtOpeningAsync();
        Assert.True(bench.ViewModel.IsScheduleOutdated);
        var told = 0;
        bench.ViewModel.PropertyChanged += (_, e) => told += e.PropertyName == nameof(bench.ViewModel.IsScheduleOutdated) ? 1 : 0;

        bench.ViewModel.ScheduleChoice = bench.ViewModel.ScheduleOptions.Single(o => o.Value == after);
        await Until(() => !bench.ViewModel.IsScheduleRead);

        Assert.True(changed);
        Assert.False(bench.ViewModel.IsScheduleRead);
        Assert.False(bench.ViewModel.IsScheduleOutdated);
        Assert.Equal(1, told);
    });

    /// <summary>Un changement qui échoue ne retire pas le bandeau : la tâche est toujours à remettre en place.</summary>
    [Fact]
    public void A_failed_change_of_the_weekly_task_keeps_the_offer_to_move_it() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = NewStoreFolder;
        var asked = false;
        bench.Fake.Answers["GetScheduleAsync"] = _ => asked ? new EngineException("moteur absent") : new ScheduleState(DayOfWeek.Monday, OldStoreFolder);
        bench.Fake.Answers["SetScheduleAsync"] = _ =>
        {
            asked = true;
            return "refusé";
        };
        await bench.ViewModel.CheckScheduleAtOpeningAsync();

        bench.ViewModel.ScheduleChoice = bench.ViewModel.ScheduleOptions[0];
        await Until(() => !bench.ViewModel.IsScheduleRead);

        Assert.True(asked);
        Assert.Contains("n'a pas pu être retirée", bench.ViewModel.ScheduleResult, StringComparison.Ordinal);
        Assert.True(bench.ViewModel.IsScheduleOutdated);
    });

    /// <summary>La liste des Paramètres disparaît quand la tâche n'est pas lue : quelque chose le dit.</summary>
    [Fact]
    public void A_refused_change_followed_by_a_failed_reading_is_not_silent() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        await bench.ViewModel.LoadWeeklySettingsAsync();
        bench.Fake.Answers["GetScheduleAsync"] = _ => bench.Questions.Count > 0 ? new EngineException("moteur absent") : new ScheduleState(DayOfWeek.Monday, "maus.exe", OfAnotherAccount: true);
        bench.Answer = (_, _) => false;

        bench.ViewModel.ScheduleChoice = bench.ViewModel.ScheduleOptions.Single(o => o.Value == DayOfWeek.Friday);
        await Until(() => !bench.ViewModel.IsScheduleRead);

        Assert.False(bench.ViewModel.IsScheduleRead);
        Assert.Contains("n'a pas pu être lu", bench.ViewModel.ScheduleResult, StringComparison.Ordinal);
        Assert.DoesNotContain("SetScheduleAsync", bench.Fake.Calls);
    });

    [Fact]
    public void A_disabled_weekly_task_is_said_next_to_its_list_and_never_offered_for_a_move() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ViewModel.CurrentExecutable = NewStoreFolder;
        bench.Fake.Answers["GetScheduleAsync"] = _ => new ScheduleState(DayOfWeek.Monday, OldStoreFolder, Disabled: true, ProgramMissing: true);

        await bench.ViewModel.CheckScheduleAtOpeningAsync();

        Assert.True(bench.ViewModel.HasScheduleNotice);
        Assert.Contains("désactivé dans le Planificateur", bench.ViewModel.ScheduleNotice, StringComparison.Ordinal);
        Assert.False(bench.ViewModel.IsScheduleOutdated);

        // Ses anciens droits restent signalés ; la question dit alors qu'elle sera de nouveau active.
        bench.Fake.Answers["GetScheduleAsync"] = _ => new ScheduleState(DayOfWeek.Monday, NewStoreFolder, KeepsOldRights: true, Disabled: true);
        bench.Answer = (_, _) => false;
        await bench.ViewModel.CheckScheduleAtOpeningAsync();
        Assert.True(bench.ViewModel.IsScheduleOutdated);
        bench.ViewModel.MoveScheduleCommand.Execute(null);
        Assert.Contains("de nouveau active", Assert.Single(bench.Questions).Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SetScheduleAsync", bench.Fake.Calls);
    });

    /// <summary>La tâche tourne sans droits administrateur : elle n'a pas de score à promettre.</summary>
    [Fact]
    public void No_weekly_notification_choice_promises_a_score() => UiThread.Run(() =>
    {
        using var bench = new TestBench();

        Assert.DoesNotContain(bench.ViewModel.WeeklyNotificationOptions, o => o.Label.Contains("score", StringComparison.OrdinalIgnoreCase));
        return Task.CompletedTask;
    });

    private static JournalSession WithSensitiveValue(string id)
    {
        var session = Session(id, DateTime.Today.AddHours(9));
        session.Entries.Add(new JournalEntry
        {
            ChangeId = "M01.winlogon",
            ModuleId = "M01",
            ChangeTitle = "Corriger Winlogon",
            Key = SettingKey.Registry("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", "Shell"),
            Before = SettingValue.Text("valeur-d-origine.exe"),
            State = EntryState.Applied,
        });
        return session;
    }

    [Fact]
    public void Undoing_today_leaves_sensitive_values_out_and_says_so() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(WithSensitiveValue("mixte"));
        var calls = new List<string?>();
        bench.Fake.Answers["RevertAsync"] = args =>
        {
            calls.Add((string?)args[1]);
            return new RevertResult(null, []);
        };
        await bench.ViewModel.RunAuditAsync();
        bench.Answer = (_, _) => true;

        await bench.ViewModel.RevertTodayAsync();

        Assert.Equal(["M06.a"], calls);
        var note = Maus.Core.Localization.Texts.T("{0} valeur sensible laissée de côté : elle s'annule à part sur la page Historique, où elle est montrée avant d'être remise.", 1);
        Assert.Contains(note, bench.Questions[0].Message, StringComparison.Ordinal);
        Assert.Contains(note, bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void A_session_with_only_sensitive_values_is_not_in_the_group_undo() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var session = WithSensitiveValue("sensible");
        session.Entries.RemoveAll(e => e.ChangeId == "M06.a");
        bench.Sessions.Add(session);
        await bench.ViewModel.RunAuditAsync();

        Assert.False(bench.ViewModel.HasRevertibleToday);
        Assert.True(bench.ViewModel.Sessions.Single().CanRevert);
    });

    [Fact]
    public void Undoing_a_session_with_a_sensitive_value_shows_the_value() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(WithSensitiveValue("mixte"));
        await bench.ViewModel.RunAuditAsync();
        bench.Answer = (_, _) => false;

        bench.ViewModel.Sessions.Single().RevertCommand.Execute(null);
        for (var i = 0; i < 200 && bench.Questions.Count == 0; i++)
        {
            await Task.Delay(10);
        }

        Assert.Contains("valeur-d-origine.exe", bench.Questions[0].Message, StringComparison.Ordinal);
        Assert.DoesNotContain("RevertAsync", bench.Fake.Calls);
    });

    private static JournalSession With(string id, DateTimeOffset created, EntryState state, ChangeEffect? effect = null, DateTimeOffset? revertedAt = null) => new()
    {
        Id = id,
        CreatedAt = created,
        Entries =
        [
            new JournalEntry
            {
                ChangeId = "M09.hags",
                ModuleId = "M09",
                ChangeTitle = "Planification graphique",
                Key = SettingKey.Registry("HKLM", @"SOFTWARE\Essai", "Valeur"),
                State = state,
                AppliedAt = state == EntryState.Pending ? null : created,
                RevertedAt = revertedAt,
                Effect = effect,
            },
        ],
    };

    [Fact]
    public void An_interrupted_fix_is_announced_after_an_audit_and_names_the_line_to_undo() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        await bench.ViewModel.RunAuditAsync();
        Assert.False(bench.ViewModel.HasJournalAlert);
        bench.Sessions.AddRange([With("coupée", DateTimeOffset.Now.AddDays(-1), EntryState.Pending)]);

        await bench.ViewModel.RunAuditAsync();

        Assert.True(bench.ViewModel.HasJournalAlert);
        Assert.Contains("a été interrompue : « Planification graphique »", bench.ViewModel.JournalAlert, StringComparison.Ordinal);
        Assert.Contains(Ui.Revert, bench.ViewModel.JournalAlert, StringComparison.Ordinal);
        Assert.Equal(bench.ViewModel.JournalAlert, bench.ViewModel.StatusText);

        // Vérifiée depuis : plus rien à dire, et rien n'a été remis d'office.
        Assert.DoesNotContain("RevertAsync", bench.Fake.Calls);
        bench.Sessions[0] = With("coupée", DateTimeOffset.Now.AddDays(-1), EntryState.Failed);
        await bench.ViewModel.RunAuditAsync();
        Assert.False(bench.ViewModel.HasJournalAlert);
        Assert.Contains("Audit terminé", bench.ViewModel.StatusText, StringComparison.Ordinal);
    });

    [Fact]
    public void A_fix_whose_undo_failed_names_the_button_beside_it_and_never_the_whole_session() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(With("ratée", DateTimeOffset.Now, EntryState.RollbackFailed));

        await bench.ViewModel.RunAuditAsync();

        Assert.Contains($"« {Ui.Revert} »", bench.ViewModel.JournalAlert, StringComparison.Ordinal);
        Assert.DoesNotContain("Annuler cette séance", bench.ViewModel.JournalAlert, StringComparison.Ordinal);
    });

    [Fact]
    public void An_interrupted_fix_applied_again_since_is_no_longer_announced() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var now = DateTimeOffset.Now;
        bench.Sessions.AddRange([With("refaite", now, EntryState.Applied), With("coupée", now.AddDays(-1), EntryState.Pending)]);
        await bench.ViewModel.RunAuditAsync();
        Assert.Null(bench.ViewModel.JournalAlert);
        Assert.Contains(bench.ViewModel.Sessions, s => s.Header.Contains("interrompue", StringComparison.Ordinal));

        // Refaite puis annulée : la valeur d'origine est revenue.
        bench.Sessions[0] = With("refaite", now, EntryState.Reverted, revertedAt: now);
        await bench.ViewModel.RunAuditAsync();
        Assert.Null(bench.ViewModel.JournalAlert);

        // Une séance plus ancienne ne dit rien de l'écriture coupée après elle.
        bench.Sessions[0] = With("d'avant", now.AddDays(-2), EntryState.Applied);
        await bench.ViewModel.RunAuditAsync();
        Assert.True(bench.ViewModel.HasJournalAlert);
    });

    [Fact]
    public void The_simple_home_shows_the_journal_warning_once_read_and_drops_it_once_settled() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var home = bench.ViewModel.SimpleHome;
        bench.Sessions.Add(With("coupée", DateTimeOffset.Now.AddDays(-1), EntryState.Pending));
        Assert.False(home.HasNotice);

        await home.StartTest!();
        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.NotNull(home.Notice);
        Assert.Equal(bench.ViewModel.JournalAlert, home.Notice);

        // Le même journal relu ne ramène pas l'avis par-dessus une réponse plus récente, ni après elle.
        home.Notice = "Une réponse plus récente.";
        await RefreshJournalAsync(bench);
        Assert.Equal("Une réponse plus récente.", home.Notice);
        home.Notice = null;
        await RefreshJournalAsync(bench);
        home.DoItYourselfCommand.Execute(null);
        home.BackCommand.Execute(null);
        Assert.Null(home.Notice);

        // Un nouveau test vide le bandeau : l'avis, toujours vrai, revient à sa fin.
        await home.StartTest!();
        Assert.Equal(bench.ViewModel.JournalAlert, home.Notice);

        // Réglé dans l'Historique : l'avis s'en va, sans attendre un test.
        bench.Sessions[0] = With("coupée", DateTimeOffset.Now.AddDays(-1), EntryState.Failed);
        await RefreshJournalAsync(bench);
        Assert.Null(home.Notice);

        // Vu d'abord dans l'Historique : l'accueil le dit aussi.
        bench.Sessions[0] = With("coupée", DateTimeOffset.Now.AddDays(-1), EntryState.Pending);
        await RefreshJournalAsync(bench);
        Assert.Equal(bench.ViewModel.JournalAlert, home.Notice);
        Assert.NotNull(home.Notice);
    });

    [Fact]
    public void An_undo_that_failed_after_a_repair_is_said_on_the_last_screen() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        bench.ViewModel.HasRepairRights = () => true;
        var home = bench.ViewModel.SimpleHome;
        await home.StartTest!();
        bench.Fake.Answers["ApplyAsync"] = _ =>
        {
            var session = With("ratée", DateTimeOffset.Now, EntryState.RollbackFailed);
            bench.Sessions.Add(session);
            return new ApplyResult(session, [new ChangeOutcome("M06.a", "a", ChangeStatus.Failed, "échec")], null);
        };

        await home.Prepare!(SimpleFamily.Optimize);
        Assert.Equal(SimpleStep.Confirm, home.Step);
        Assert.Null(home.Notice);
        await home.Apply!(SimpleFamily.Optimize, [.. home.ConfirmLines]);

        Assert.Equal(SimpleStep.Done, home.Step);
        Assert.True(home.HasFailed);
        Assert.Contains("son retour arrière aussi", home.Notice, StringComparison.Ordinal);
    });

    private static async Task RefreshJournalAsync(TestBench bench)
    {
        var reads = bench.Fake.Calls.Count(c => c == "BrowseJournalAsync");
        bench.ViewModel.RefreshJournalCommand.Execute(null);
        for (var i = 0; i < 200 && !(bench.Fake.Calls.Count(c => c == "BrowseJournalAsync") > reads && bench.ViewModel.RefreshJournalCommand.CanExecute(null)); i++)
        {
            await Task.Delay(10);
        }
    }

    [Fact]
    public void A_journal_read_in_part_or_not_at_all_never_ends_the_warning() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(With("coupée", DateTimeOffset.Now.AddDays(-1), EntryState.Pending));
        await bench.ViewModel.RunAuditAsync();
        var alert = bench.ViewModel.JournalAlert;
        Assert.NotNull(alert);

        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([], 1);
        await bench.ViewModel.RunAuditAsync();
        Assert.Equal(alert, bench.ViewModel.JournalAlert);

        bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("occupé");
        await bench.ViewModel.RunAuditAsync();
        Assert.Equal(alert, bench.ViewModel.JournalAlert);

        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([], 0);
        await bench.ViewModel.RunAuditAsync();
        Assert.Null(bench.ViewModel.JournalAlert);
    });

    [Fact]
    public void Opening_the_history_shows_the_fixes_only_when_nothing_has_to_be_asked() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(Session("hier", DateTimeOffset.Now.AddDays(-1)));
        var rights = false;
        bench.ViewModel.CanReadJournalSilently = () => rights;

        bench.ViewModel.SelectedTab = MainViewModel.TabHistory;
        await bench.ViewModel.LoadShownJournalAsync();
        Assert.Empty(bench.ViewModel.Sessions);
        Assert.DoesNotContain("BrowseJournalAsync", bench.Fake.Calls);
        Assert.Contains(Ui.ShowMyFixes, bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        Assert.Contains("Rien ne change tant que vous n'avez pas choisi quoi annuler", bench.ViewModel.JournalSummary, StringComparison.Ordinal);

        // Droits ouverts depuis une autre page : la liste attend que l'Historique soit affiché, puis vient sans autre clic.
        rights = true;
        bench.ViewModel.SelectedTab = MainViewModel.TabFixes;
        await bench.ViewModel.LoadShownJournalAsync();
        Assert.DoesNotContain("BrowseJournalAsync", bench.Fake.Calls);
        bench.ViewModel.SelectedTab = MainViewModel.TabHistory;
        await Until(() => bench.ViewModel.Sessions.Count > 0);
        Assert.Equal("hier", Assert.Single(bench.ViewModel.Sessions).Session.Id);

        // Déjà lue : revenir sur la page ne relit rien. Et aucun audit n'a été lancé.
        await bench.ViewModel.LoadShownJournalAsync();
        Assert.Single(bench.Fake.Calls, "BrowseJournalAsync");
        Assert.DoesNotContain("RunAuditAsync", bench.Fake.Calls);
        Assert.Empty(bench.Questions);
    });

    [Fact]
    public void An_engine_that_does_not_start_leaves_the_list_as_it_was_read() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(Session("hier", DateTimeOffset.Now.AddDays(-1)));
        var journal = bench.Fake.Answers["BrowseJournalAsync"];
        var rights = false;
        bench.ViewModel.CanReadJournalSilently = () => rights;
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new EngineException("Le moteur de MAUS n'a pas démarré.");
        bench.ViewModel.SelectedTab = MainViewModel.TabHistory;

        // Rien n'était lu : l'erreur remonte au bouton, et la page propose toujours « Voir mes corrections ».
        await Assert.ThrowsAsync<EngineException>(() => bench.ViewModel.RefreshJournalAsync());
        Assert.Contains(Ui.ShowMyFixes, bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("n'a pas pu être lu", bench.ViewModel.JournalSummary, StringComparison.Ordinal);

        // Droits ouverts ensuite : la liste vient sans autre clic.
        rights = true;
        bench.Fake.Answers["BrowseJournalAsync"] = journal;
        await bench.ViewModel.LoadShownJournalAsync();
        Assert.Single(bench.ViewModel.Sessions);

        // Droits refermés, liste affichée : un nouveau démarrage raté ne l'efface pas.
        rights = false;
        var summary = bench.ViewModel.JournalSummary;
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new EngineException("Le moteur de MAUS n'a pas démarré.");
        await Assert.ThrowsAsync<EngineException>(() => bench.ViewModel.RefreshJournalAsync());
        Assert.Single(bench.ViewModel.Sessions);
        Assert.Equal(summary, bench.ViewModel.JournalSummary);
    });

    [Fact]
    public void A_journal_that_failed_to_read_is_read_again_when_the_history_is_shown() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(Session("hier", DateTimeOffset.Now.AddDays(-1)));
        var journal = bench.Fake.Answers["BrowseJournalAsync"];
        bench.ViewModel.SelectedTab = MainViewModel.TabHistory;
        await Until(() => bench.ViewModel.Sessions.Count > 0);

        // Fichier occupé : la page dit que le journal n'a pas pu être lu.
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("occupé");
        await bench.ViewModel.RefreshJournalAsync();
        Assert.Empty(bench.ViewModel.Sessions);
        Assert.Contains("n'a pas pu être lu", bench.ViewModel.JournalSummary, StringComparison.Ordinal);

        // Rien n'est affiché : la page n'invite pas à annuler une séance de la liste.
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([], 1);
        await bench.ViewModel.RefreshJournalAsync();
        Assert.Empty(bench.ViewModel.Sessions);
        Assert.NotEmpty(bench.ViewModel.JournalSummary);
        Assert.DoesNotContain("Vous pouvez annuler une séance entière", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("occupé");
        await bench.ViewModel.RefreshJournalAsync();

        bench.Fake.Answers["BrowseJournalAsync"] = journal;
        await bench.ViewModel.LoadShownJournalAsync();
        Assert.Single(bench.ViewModel.Sessions);
        Assert.DoesNotContain("n'a pas pu être lu", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
    });

    [Fact]
    public void A_history_that_could_not_load_by_itself_says_why_and_names_the_button() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(Session("hier", DateTimeOffset.Now.AddDays(-1)));
        var journal = bench.Fake.Answers["BrowseJournalAsync"];
        Assert.Contains(Ui.Refresh, bench.ViewModel.JournalSummary, StringComparison.Ordinal);

        bench.Fake.Answers["BrowseJournalAsync"] = _ => new EngineUnavailableException("Le moteur ne répond pas.");
        bench.ViewModel.SelectedTab = MainViewModel.TabHistory;
        await Until(() => bench.ViewModel.JournalSummary.Contains("n'a pas pu être lu", StringComparison.Ordinal));
        Assert.Contains("Le moteur ne répond pas.", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        Assert.Contains(Ui.Refresh, bench.ViewModel.JournalSummary, StringComparison.Ordinal);

        // Relu ensuite : l'échec n'est plus dit.
        bench.Fake.Answers["BrowseJournalAsync"] = journal;
        await bench.ViewModel.RefreshJournalAsync();
        Assert.Single(bench.ViewModel.Sessions);
        Assert.DoesNotContain("n'a pas pu être lu", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
    });

    [Fact]
    public void The_list_of_fixes_says_how_to_undo_once_the_rights_are_closed() => UiThread.Run(async () =>
    {
        const string Reopen = "Pour annuler, cliquez d'abord sur";
        using var bench = new TestBench();
        bench.Sessions.Add(Session("hier", DateTimeOffset.Now.AddDays(-1)));
        await bench.ViewModel.RunAuditAsync();
        Assert.DoesNotContain(Reopen, bench.ViewModel.JournalSummary, StringComparison.Ordinal);

        bench.ViewModel.CanReadJournalSilently = () => false;
        Assert.Contains(Reopen, bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        Assert.Contains(Ui.EnableAllFeatures, bench.ViewModel.JournalSummary, StringComparison.Ordinal);

        bench.ViewModel.CanReadJournalSilently = () => true;
        Assert.DoesNotContain(Reopen, bench.ViewModel.JournalSummary, StringComparison.Ordinal);

        // Rien à annuler : la phrase ne demande aucun droit.
        bench.Sessions.Clear();
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.CanReadJournalSilently = () => false;
        Assert.DoesNotContain(Reopen, bench.ViewModel.JournalSummary, StringComparison.Ordinal);
    });

    [Fact]
    public void Rights_refused_before_anything_starts_keep_the_journal_already_read() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        bench.Sessions.Add(Session("hier", DateTimeOffset.Now.AddDays(-1)));
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.CanReadJournalSilently = () => false;
        var summary = bench.ViewModel.JournalSummary;
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new EngineUnavailableException("moteur arrêté");
        bench.Fake.Answers["ApplyAsync"] = _ => new EngineDeclinedException("refusé");
        bench.Fake.Answers["RevertAsync"] = _ => new EngineDeclinedException("refusé");

        await bench.ViewModel.ApplyAsync();
        Assert.Equal(summary, bench.ViewModel.JournalSummary);

        await bench.ViewModel.RevertEverythingAsync();
        Assert.Contains("refusé", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.Equal(summary, bench.ViewModel.JournalSummary);
    });

    [Fact]
    public void Rights_refused_after_a_first_answer_do_not_keep_the_old_reading() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new EngineUnavailableException("moteur arrêté");
        bench.Fake.Answers["ApplyAsync"] = _ =>
        {
            bench.Fake.Answers["ApplyAsync"] = _ => new EngineDeclinedException("refusé");
            return new ApplyResult(null, [], new RestorePointOutcome(RestorePointStatus.ProtectionDisabled, null, "coupée"), "bloqué");
        };

        await bench.ViewModel.ApplyAsync();

        Assert.Equal("refusé", bench.ViewModel.FixReport);
        Assert.Contains("n'a pas pu être lu", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("Aucune séance", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
    });

    [Fact]
    public void The_group_undo_never_asks_again_for_a_value_changed_since() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var session = With("mixte", DateTimeOffset.Now.AddDays(-1), EntryState.RevertSkipped);
        session.Entries.Add(Session("autre", session.CreatedAt).Entries[0]);
        bench.Sessions.Add(session);
        var asked = new List<string?>();
        bench.Fake.Answers["RevertAsync"] = args =>
        {
            // La seconde valeur est trouvée modifiée elle aussi : le compte rendu compte les deux.
            asked.Add((string?)args[1]);
            session.Entries[1].State = EntryState.RevertSkipped;
            return new RevertResult(null, [new RevertOutcome("M06.a", "Corriger M06.a", "réglage", RevertStatus.ChangedSince, "laissée")]);
        };
        await bench.ViewModel.RunAuditAsync();

        await bench.ViewModel.RevertEverythingAsync();

        Assert.Equal(["M06.a"], asked);
        Assert.Contains("1 valeur a changé depuis sa correction", bench.Questions[0].Message, StringComparison.Ordinal);
        Assert.Contains("2 valeurs ont changé depuis leur correction", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void Sessions_left_aside_are_said_in_the_history() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([], 0, Untrusted: 1, FolderSetAsideAt: new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));

        await bench.ViewModel.RunAuditAsync();

        Assert.Contains("1 séance laissée de côté", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        Assert.Contains("mis de côté le dossier", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("rien modifié", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
    });

    [Fact]
    public void A_session_whose_value_changed_since_is_no_longer_counted_in_the_group_undo() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var yesterday = DateTimeOffset.Now.AddDays(-1);
        bench.Sessions.AddRange([Session("à-annuler", yesterday), With("changée", yesterday.AddHours(-1), EntryState.RevertSkipped)]);
        var reverted = AnswerReverts(bench);
        await bench.ViewModel.RunAuditAsync();

        Assert.Equal("Tout annuler (1 séance)", bench.ViewModel.RevertEverythingLabel);
        Assert.Contains("1 valeur a changé depuis sa correction", bench.ViewModel.JournalSummary, StringComparison.Ordinal);

        await bench.ViewModel.RevertEverythingAsync();

        Assert.Equal(["à-annuler"], reverted.Select(r => r.Id));
        Assert.Contains("1 valeur a changé depuis sa correction", bench.Questions[0].Message, StringComparison.Ordinal);
        Assert.Contains("1 valeur a changé depuis sa correction", bench.ViewModel.FixReport, StringComparison.Ordinal);

        // Plus que celle-là : le bouton groupé disparaît, celui de la séance reste.
        bench.Sessions.RemoveAt(0);
        await bench.ViewModel.RunAuditAsync();
        Assert.False(bench.ViewModel.HasRevertibleEarlier);
        Assert.True(Assert.Single(bench.ViewModel.Sessions).CanRevert);
    });

    /// <summary>Une séance d'une seule correction, annulée par le moteur d'essai ; le journal dit ensuite « annulée ».</summary>
    private static async Task UndoAsync(TestBench bench, DateTimeOffset written, ChangeEffect? effect, bool everything)
    {
        bench.Sessions.Clear();
        bench.Sessions.Add(With("s", written, EntryState.Applied, effect));
        bench.Fake.Answers["RevertAsync"] = _ =>
        {
            bench.Sessions[0] = With("s", written, EntryState.Reverted, effect, DateTimeOffset.Now);
            return new RevertResult(null, [new RevertOutcome("M09.hags", "Planification graphique", "réglage", RevertStatus.Reverted, "Valeur d'origine remise.", effect, written)]);
        };
        await bench.ViewModel.RunAuditAsync();
        if (everything)
        {
            await bench.ViewModel.RevertEverythingAsync();
            return;
        }

        bench.ViewModel.Sessions.Single().RevertCommand.Execute(null);
        for (var i = 0; i < 300 && (bench.ViewModel.IsWriting || !bench.Fake.Calls.Contains("RevertAsync")); i++)
        {
            await Task.Delay(10);
        }

        Assert.False(bench.ViewModel.IsWriting);
        await Task.Delay(50);
    }

    /// <summary>Les phrases données au lecteur d'écran, dans l'ordre.</summary>
    private static List<string> Announcements(MainViewModel model)
    {
        List<string> said = [];
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Announcement) && model.Announcement.Length > 0)
            {
                said.Add(model.Announcement);
            }
        };
        return said;
    }

    [Fact]
    public void The_end_of_an_audit_of_fixes_and_of_an_undo_is_said_once() => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = true });
        using var bench = Audited(TestBench.Change("M06.a"), TestBench.Change("M06.b"));
        bench.Fake.Answers["ApplyAsync"] = _ => new ApplyResult(null,
            [new ChangeOutcome("M06.a", "Une", ChangeStatus.Applied, "fait"), new ChangeOutcome("M06.b", "Deux", ChangeStatus.Failed, "accès refusé")], null);
        var said = Announcements(bench.ViewModel);

        await bench.ViewModel.RunAuditAsync();
        Assert.StartsWith("Audit terminé", Assert.Single(said), StringComparison.Ordinal);

        // Deux fins qui se disent de la même façon s'entendent toutes les deux.
        await bench.ViewModel.RunAuditAsync();
        Assert.Equal(2, said.Count);

        // L'audit de vérification ne s'annonce pas à part ; les nombres sont dits, pas une ligne par correction.
        said.Clear();
        await bench.ViewModel.ApplyAsync();
        var fixes = Assert.Single(said);
        Assert.StartsWith("1 correction appliquée. 1 correction n'a pas pu être faite. Attention : 1 correction écrite mais sans effet", fixes, StringComparison.Ordinal);
        Assert.DoesNotContain("•", fixes, StringComparison.Ordinal);

        for (var way = 0; way < 2; way++)
        {
            said.Clear();
            await UndoAsync(bench, DateTimeOffset.Now, ChangeEffect.Immediate, everything: way == 0);
            Assert.Equal(2, said.Count);
            Assert.StartsWith("Audit terminé", said[0], StringComparison.Ordinal);
            Assert.Equal("1 réglage remis.", said[1]);
        }

        // Rien d'appliqué : ce que le nouveau contrôle a écarté et ce qui n'avait plus rien à changer se disent, avec leurs nombres.
        said.Clear();
        bench.Fake.Answers["ApplyAsync"] = _ => new ApplyResult(null, [new ChangeOutcome("M06.a", "Une", ChangeStatus.Skipped, "Déjà en place : rien à modifier.")], null);
        await bench.ViewModel.ApplyAsync();
        Assert.StartsWith("0 correction appliquée. 1 correction n'a pas été appliquée : le nouveau contrôle ne la propose plus. 1 correction n'avait plus rien à modifier.", Assert.Single(said), StringComparison.Ordinal);

        // Une annulation qui échoue le dit aussi.
        said.Clear();
        bench.Sessions.Add(With("t", DateTimeOffset.Now, EntryState.Applied, null));
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Answers["RevertAsync"] = _ => new IOException("essai");
        await bench.ViewModel.RevertEverythingAsync();
        Assert.StartsWith("L'annulation a échoué", said[^1], StringComparison.Ordinal);
    });

    [Fact]
    public void The_simple_home_says_its_own_steps_so_the_window_stays_silent() => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = false });
        using var bench = Audited(TestBench.Change("M06.a"));
        var said = Announcements(bench.ViewModel);
        bench.ViewModel.SelectedTab = MainViewModel.TabHome;
        await bench.ViewModel.RunAuditAsync();
        Assert.Empty(said);

        // Sur une autre page, l'accueil n'est pas là pour le dire.
        bench.ViewModel.SelectedTab = MainViewModel.TabFindings;
        await bench.ViewModel.RunAuditAsync();
        Assert.Single(said);
    });

    /// <summary>Corrections lancées de l'onglet Corrections, puis retour à l'accueil : l'accueil ne montre que le constat, la fenêtre dit la fin.</summary>
    [Fact]
    public void Fixes_started_elsewhere_are_said_by_the_window_even_on_the_simple_home() => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = false });
        using var bench = Audited(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.SelectedTab = MainViewModel.TabFixes;
        var said = Announcements(bench.ViewModel);
        bench.Fake.Answers["ApplyAsync"] = _ =>
        {
            bench.ViewModel.SelectedTab = MainViewModel.TabHome;
            return new ApplyResult(null, [new ChangeOutcome("M06.a", "Une", ChangeStatus.Applied, "fait")], null);
        };

        await bench.ViewModel.ApplyAsync();

        Assert.StartsWith("1 correction appliquée.", Assert.Single(said), StringComparison.Ordinal);
    });

    [Fact]
    public void The_end_of_a_repair_of_windows_is_said_once() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["RunToolAsync"] = _ => new ToolOutcome(true, "Les outils ont fini." + Environment.NewLine + "SFC : aucun fichier abîmé");
        var said = Announcements(bench.ViewModel);

        bench.ViewModel.RepairWindowsCommand.Execute(null);
        await Until(() => said.Count > 0);

        Assert.Equal("Les outils ont fini. SFC : aucun fichier abîmé.", Assert.Single(said));

        // Question refusée : rien n'a eu lieu, rien ne se dit.
        said.Clear();
        bench.Answer = (_, _) => false;
        bench.ViewModel.RepairWindowsCommand.Execute(null);
        await Task.Delay(50);
        Assert.Empty(said);
    });

    /// <summary>« Voir le constat » dans « Pourquoi ce score ? » : la page Constats, sur le module de la ligne. Fermée sans choix, rien ne bouge.</summary>
    [Fact]
    public void A_line_of_the_score_leads_to_the_module_of_its_finding() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M05", "Alimentation", [TestBench.Finding("M05.a", FindingStatus.Ok)], TimeSpan.Zero));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Warning)], TimeSpan.Zero));
        await bench.ViewModel.RunAuditAsync();
        var tab = bench.ViewModel.SelectedTab;

        bench.ViewModel.ShowFindingOfScore(null);
        Assert.Equal(tab, bench.ViewModel.SelectedTab);

        bench.ViewModel.ShowFindingOfScore("M06.a");
        Assert.Equal(MainViewModel.TabFindings, bench.ViewModel.SelectedTab);
        Assert.Equal("M06", bench.ViewModel.SelectedModule?.Id);
    });

    [Fact]
    public void The_end_of_a_software_update_is_said_once_but_not_before_the_choice() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var said = Announcements(bench.ViewModel);
        async Task<string> End()
        {
            said.Clear();
            bench.ViewModel.UpdateSoftwareCommand.Execute(null);
            await Until(() => said.Count > 0);
            return Assert.Single(said);
        }

        Assert.StartsWith("winget ne propose aucune mise à jour", await End(), StringComparison.Ordinal);
        bench.SoftwareList = () => new(false, []);
        Assert.StartsWith("winget est absent", await End(), StringComparison.Ordinal);
        bench.SoftwareList = () => throw new InvalidOperationException("essai");
        Assert.StartsWith("La liste des mises à jour n'a pas pu être lue", await End(), StringComparison.Ordinal);

        // Un logiciel que winget ne sait pas viser : aucune fenêtre de commande ne s'ouvre, et la raison est dite.
        SoftwareUpdate untargeted = new("Logiciel de test", string.Empty, "1.0", "2.0");
        bench.SoftwareList = () => new(true, [untargeted]);
        bench.PickSoftware = updates => updates;
        Assert.Equal("Aucun logiciel de la liste n'a été choisi.", await End());

        // Renoncer dans la liste ne lance rien : rien à dire de plus.
        said.Clear();
        var asked = false;
        bench.PickSoftware = _ =>
        {
            asked = true;
            return null;
        };
        bench.ViewModel.UpdateSoftwareCommand.Execute(null);
        await Until(() => asked);
        await Task.Delay(50);
        Assert.Empty(said);
    });

    private static void WithoutReminder(Func<Task> test) => UiThread.Run(async () =>
    {
        // Le rappel vient des préférences d'affichage, communes à tous les essais.
        var before = Maus.App.Appearance.AppearanceManager.Current;
        Maus.App.Appearance.AppearanceManager.Apply(before with { RestartPendingSince = null });
        try
        {
            await test();
        }
        finally
        {
            Maus.App.Appearance.AppearanceManager.Apply(before);
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Undoing_a_fix_that_needed_a_restart_asks_for_one_and_reminds_it(bool everything) => WithoutReminder(async () =>
    {
        using var bench = new TestBench();

        await UndoAsync(bench, DateTimeOffset.Now.AddYears(-1), ChangeEffect.Restart, everything);

        Assert.Contains("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour que l'annulation prenne tout son effet.", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.True(bench.ViewModel.HasRestartPending);
        Assert.Contains("annulations", bench.ViewModel.RestartPendingNote, StringComparison.Ordinal);
        Assert.False(bench.ViewModel.NeedsExplorerRestart);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Undoing_the_only_fix_that_waited_for_a_restart_ends_the_reminder(bool everything) => WithoutReminder(async () =>
    {
        using var bench = Audited(TestBench.Change("M09.hags") with { Effect = ChangeEffect.Restart });
        bench.Fake.Answers["ApplyAsync"] = _ =>
        {
            bench.Sessions.Add(With("s", DateTimeOffset.Now, EntryState.Applied, ChangeEffect.Restart));
            return new ApplyResult(bench.Sessions[0], [new ChangeOutcome("M09.hags", "Planification graphique", ChangeStatus.Applied, "fait", ChangeEffect.Restart)], null);
        };
        await bench.ViewModel.RunAuditAsync();
        await bench.ViewModel.ApplyAsync();
        Assert.True(bench.ViewModel.HasRestartPending);

        await UndoAsync(bench, DateTimeOffset.Now, ChangeEffect.Restart, everything);

        Assert.False(bench.ViewModel.HasRestartPending);
        Assert.DoesNotContain("Redémarrez le PC", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    /// <summary>
    /// La correction date d'avant le démarrage calculé. Une session ouverte depuis : le PC a redémarré. Aucune : c'est l'horloge qui a
    /// avancé, le rappel reste. Heure de session inconnue : le démarrage calculé décide seul.
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(-1, true)]
    [InlineData(null, false)]
    public void The_restart_reminder_only_ends_with_a_new_windows_session(int? sessionOpenedAfterHours, bool stays) => WithoutReminder(async () =>
    {
        var fixes = DateTimeOffset.Now.AddYears(-1);
        using var bench = new TestBench();
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { RestartPendingSince = fixes });
        var thread = Environment.CurrentManagedThreadId;
        var readers = new System.Collections.Concurrent.ConcurrentBag<int>();
        var read = new TaskCompletionSource();
        using var answer = new ManualResetEventSlim();
        var model = bench.Reopen(sessionOpened: () =>
        {
            readers.Add(Environment.CurrentManagedThreadId);
            answer.Wait();
            return sessionOpenedAfterHours is { } hours ? fixes.AddHours(hours) : null;
        });
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.HasRestartPending))
            {
                read.TrySetResult();
            }
        };

        var home = model.SimpleHome;

        // Tant que l'heure de la session n'est pas lue, le rappel n'est pas effacé.
        Assert.Equal(fixes, Maus.App.Appearance.AppearanceManager.Current.RestartPendingSince);
        answer.Set();
        await read.Task;
        await model.RunAuditAsync();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);

        Assert.Equal(stays, model.HasRestartPending);

        // L'accueil simple le dit aussi, et dit que « Arrêter » ne suffit pas : avec le démarrage rapide, le PC n'a pas vraiment redémarré.
        Assert.Equal(stays, home.RestartNote?.Contains(TestBench.Shown("et non « Arrêter »"), StringComparison.Ordinal) == true);
        Assert.Equal(stays, home.RestartNote is not null);
        Assert.Equal(stays ? fixes : null, Maus.App.Appearance.AppearanceManager.Current.RestartPendingSince);
        Assert.NotEqual(thread, Assert.Single(readers));
    });

    [Fact]
    public void Another_fix_still_waiting_for_a_restart_keeps_the_reminder() => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { RestartPendingSince = DateTimeOffset.Now });
        using var bench = new TestBench();
        var now = DateTimeOffset.Now;
        bench.Sessions.AddRange([With("s", now, EntryState.Applied, ChangeEffect.Restart), With("autre", now, EntryState.Applied, ChangeEffect.Restart)]);
        bench.Fake.Answers["RevertAsync"] = _ =>
        {
            bench.Sessions[0] = With("s", now, EntryState.Reverted, ChangeEffect.Restart, now);
            return new RevertResult(null, [new RevertOutcome("M09.hags", "Planification graphique", "réglage", RevertStatus.Reverted, "Valeur d'origine remise.", ChangeEffect.Restart, now)], "Arrêt voulu par l'essai");
        };
        await bench.ViewModel.RunAuditAsync();

        await bench.ViewModel.RevertEverythingAsync();

        Assert.True(bench.ViewModel.HasRestartPending);
    });

    [Fact]
    public void Undoing_a_taskbar_fix_offers_to_restart_explorer_and_an_old_session_stays_prudent() => WithoutReminder(async () =>
    {
        using var bench = new TestBench();
        await UndoAsync(bench, DateTimeOffset.Now, effect: null, everything: true);
        Assert.Contains("Un redémarrage du PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») peut être nécessaire", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.False(bench.ViewModel.NeedsExplorerRestart);
        Assert.False(bench.ViewModel.HasRestartPending);

        await UndoAsync(bench, DateTimeOffset.Now, ChangeEffect.ExplorerRestart, everything: true);
        Assert.Contains("redémarrage de l'Explorateur", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.True(bench.ViewModel.NeedsExplorerRestart);
        Assert.False(bench.ViewModel.HasRestartPending);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_history_shows_an_undo_before_the_verification_audit_ends(bool everything) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(Session("hier", DateTimeOffset.Now.AddDays(-1)));
        await bench.ViewModel.RunAuditAsync();
        Assert.Equal("Tout annuler (1 séance)", bench.ViewModel.RevertEverythingLabel);
        Assert.True(bench.ViewModel.Sessions.Single().CanRevert);
        var audit = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["RunAuditAsync"] = _ => audit.Task;
        bench.Fake.Answers["RevertAsync"] = _ =>
        {
            var undone = Session("hier", DateTimeOffset.Now.AddDays(-1));
            undone.Entries[0].State = EntryState.Reverted;
            bench.Sessions[0] = undone;
            return new RevertResult(null, []);
        };

        if (everything)
        {
            bench.ViewModel.RevertEverythingCommand.Execute(null);
        }
        else
        {
            bench.ViewModel.Sessions.Single().RevertCommand.Execute(null);
        }

        for (var i = 0; i < 200 && !bench.ViewModel.IsRunning; i++)
        {
            await Task.Delay(10);
        }

        Assert.True(bench.ViewModel.IsRunning);
        Assert.False(bench.ViewModel.Sessions.Single().CanRevert);
        Assert.False(bench.ViewModel.HasRevertibleEarlier);

        audit.SetResult(new AuditRun(bench.Snapshot, []));
        for (var i = 0; i < 200 && bench.ViewModel.IsWriting; i++)
        {
            await Task.Delay(10);
        }

        Assert.False(bench.ViewModel.IsWriting);
    });

    [Fact]
    public void An_undo_whose_journal_cannot_be_read_again_is_not_called_a_failure() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(Session("hier", DateTimeOffset.Now.AddDays(-1)));
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Answers["RevertAsync"] = _ => new RevertResult(null, []);
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new EngineUnavailableException("canal fermé");

        await bench.ViewModel.RevertEverythingAsync();

        Assert.DoesNotContain("L'annulation a échoué", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.StartsWith("Annulation :", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void A_second_undo_during_an_undo_waits_and_the_first_report_stays_true() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var now = DateTimeOffset.Now;
        bench.Sessions.AddRange([Session("a", now.AddMinutes(-5)), Session("b", now)]);
        await bench.ViewModel.RunAuditAsync();
        var first = new TaskCompletionSource<RevertResult>();
        bench.Fake.Answers["RevertAsync"] = _ => first.Task;
        bench.Answer = (_, _) => true;

        bench.ViewModel.Sessions[0].RevertCommand.Execute(null);
        for (var i = 0; i < 200 && !bench.Fake.Calls.Contains("RevertAsync"); i++)
        {
            await Task.Delay(10);
        }

        var audits = bench.Fake.Calls.Count(c => c == "RunAuditAsync");
        bench.ViewModel.Sessions[1].Changes[0].RevertCommand.Execute(null);
        await bench.ViewModel.RevertTodayAsync();
        bench.ViewModel.RunAuditCommand.Execute(null);

        Assert.Single(bench.Fake.Calls, c => c == "RevertAsync");
        Assert.Single(bench.Questions);
        Assert.Equal(audits, bench.Fake.Calls.Count(c => c == "RunAuditAsync"));
        var wait = Maus.Core.Localization.Texts.T("Annulation en cours : attendez qu'elle soit finie avant d'en lancer une autre.");
        Assert.Equal(1, bench.ViewModel.FixReport.Split(wait).Length - 1);
        Assert.StartsWith(wait, bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.Equal(2, bench.ViewModel.RevertAnswers);

        first.SetResult(new RevertResult(null, []));
        for (var i = 0; i < 200 && bench.ViewModel.IsWriting; i++)
        {
            await Task.Delay(10);
        }

        Assert.False(bench.ViewModel.IsWriting);
        Assert.StartsWith(Maus.Core.Localization.Texts.T("Annulation :"), bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.DoesNotContain(Maus.Core.Localization.Texts.T("L'audit de vérification a échoué : les constats affichés sont encore ceux d'avant l'annulation. Relancez l'audit pour voir l'état actuel."), bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    /// <summary>« Attendez… » part avec le travail qu'il nomme : ni avant, ni jamais. Le compte rendu d'avant reste, et la page ne bouge pas.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_wait_answer_during_the_check_of_an_undo_leaves_with_it(bool auditFails) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var now = DateTimeOffset.Now;
        bench.Sessions.AddRange([Session("a", now.AddMinutes(-5)), Session("b", now)]);
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Answers["RevertAsync"] = _ => new RevertResult(null, []);
        bench.Answer = (_, _) => true;

        // La première annulation est faite, son audit de vérification ne répond pas encore.
        var check = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["RunAuditAsync"] = _ => check.Task;
        bench.ViewModel.Sessions[0].RevertCommand.Execute(null);
        await Until(() => bench.ViewModel.IsRunning);
        var first = bench.ViewModel.FixReport;
        Assert.StartsWith("Annulation :", first, StringComparison.Ordinal);

        bench.ViewModel.Sessions[1].RevertCommand.Execute(null);

        Assert.Single(bench.Fake.Calls, c => c == "RevertAsync");
        Assert.Single(bench.Questions);
        Assert.StartsWith("Annulation en cours : attendez", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.EndsWith(first, bench.ViewModel.FixReport, StringComparison.Ordinal);
        var answers = bench.ViewModel.RevertAnswers;

        if (auditFails)
        {
            check.SetException(new EngineException("moteur arrêté"));
        }
        else
        {
            check.SetResult(new AuditRun(bench.Snapshot, [.. bench.Results]));
        }

        await Until(() => !bench.ViewModel.IsWriting && !bench.ViewModel.IsRunning);
        Assert.DoesNotContain("attendez", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.StartsWith(first, bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.Equal(auditFails, bench.ViewModel.FixReport.Contains("L'audit de vérification a échoué", StringComparison.Ordinal));
        Assert.Equal(answers, bench.ViewModel.RevertAnswers);

        // Tout est fini : la même demande part.
        bench.Fake.Answers.Remove("RunAuditAsync");
        bench.ViewModel.Sessions[1].RevertCommand.Execute(null);
        await Until(() => !bench.ViewModel.IsWriting && bench.Fake.Calls.Count(c => c == "RevertAsync") == 2);
        Assert.StartsWith("Annulation :", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void The_wait_answer_during_an_audit_leaves_with_it() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(Session("a", DateTimeOffset.Now));
        await bench.ViewModel.RunAuditAsync();
        var audit = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["RunAuditAsync"] = _ => audit.Task;
        bench.ViewModel.RunAuditCommand.Execute(null);
        await Until(() => bench.ViewModel.IsRunning);

        bench.ViewModel.Sessions[0].RevertCommand.Execute(null);
        Assert.StartsWith("Audit en cours : attendez", bench.ViewModel.FixReport, StringComparison.Ordinal);

        audit.SetResult(new AuditRun(bench.Snapshot, [.. bench.Results]));
        await Until(() => !bench.ViewModel.IsRunning);
        Assert.Equal(string.Empty, bench.ViewModel.FixReport);
        Assert.False(bench.ViewModel.HasFixReport);
    });

    [Fact]
    public void Fixes_wait_for_the_end_of_an_undo_and_the_button_comes_back() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.b"));
        ApplyAnswersOk(bench);
        bench.Sessions.Add(Session("a", DateTimeOffset.Now.AddMinutes(-5)));
        await bench.ViewModel.RunAuditAsync();
        Assert.True(bench.ViewModel.CanApply);
        var undo = new TaskCompletionSource<RevertResult>();
        bench.Fake.Answers["RevertAsync"] = _ => undo.Task;
        List<bool> said = [];
        bench.ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.CanApply))
            {
                said.Add(bench.ViewModel.CanApply);
            }
        };

        var undoing = bench.ViewModel.RevertEverythingAsync();
        Assert.False(bench.ViewModel.CanApply);
        Assert.Equal([false], said);

        // Demandées quand même, deux fois : rien ne part, et la raison n'est écrite qu'une fois.
        await bench.ViewModel.ApplyAsync();
        await bench.ViewModel.ApplyAsync();
        Assert.DoesNotContain("ApplyAsync", bench.Fake.Calls);
        Assert.Equal("Une autre opération est en cours : attendez sa fin, puis recommencez. Aucune correction n'a été appliquée.", bench.ViewModel.FixReport);

        undo.SetResult(new RevertResult(null, []));
        await undoing;
        Assert.True(bench.ViewModel.CanApply);
        Assert.True(said[^1]);
        Assert.StartsWith("Annulation :", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.DoesNotContain("a échoué", bench.ViewModel.FixReport, StringComparison.Ordinal);

        await bench.ViewModel.ApplyAsync();
        Assert.Single(bench.Fake.Calls, c => c == "ApplyAsync");
    });

    /// <summary>La question des corrections reste ouverte pendant qu'une annulation passe à son audit de vérification : la réponse est regardée après.</summary>
    [Fact]
    public void Fixes_accepted_while_an_undo_checks_its_result_do_not_start() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.b"));
        ApplyAnswersOk(bench);
        bench.Sessions.Add(Session("a", DateTimeOffset.Now.AddMinutes(-5)));
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Answers["RevertAsync"] = _ => new RevertResult(null, []);
        var full = bench.Fake.Answers["RunAuditAsync"];
        var audit = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["RunAuditAsync"] = _ => audit.Task;
        Task? undoing = null;
        bench.Answer = (title, _) =>
        {
            if (title == "Appliquer les corrections ?")
            {
                undoing = bench.ViewModel.RevertEverythingAsync();
            }

            return true;
        };

        await bench.ViewModel.ApplyAsync();
        await Until(() => bench.ViewModel.IsRunning);

        Assert.DoesNotContain("ApplyAsync", bench.Fake.Calls);
        bench.Fake.Answers["RunAuditAsync"] = full;
        audit.SetResult(new AuditRun(bench.Snapshot, [.. bench.Results]));
        await undoing!;
        Assert.DoesNotContain("a échoué", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void Every_answer_to_an_undo_counts_even_when_it_repeats_the_previous_one() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(Session("a", DateTimeOffset.Now));
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Answers["RevertAsync"] = _ => new Maus.Core.Engine.Broker.EngineDeclinedException("autorisation refusée");
        bench.Answer = (_, _) => true;

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            bench.ViewModel.Sessions[0].RevertCommand.Execute(null);
            for (var i = 0; i < 200 && (bench.ViewModel.RevertAnswers < attempt || bench.ViewModel.IsWriting); i++)
            {
                await Task.Delay(10);
            }

            Assert.Equal(attempt, bench.ViewModel.RevertAnswers);
            Assert.Equal("autorisation refusée", bench.ViewModel.FixReport);
        }
    });

    /// <summary>« Les constats affichés datent d'avant » ne se dit que si cette annulation a pu écrire : un refus immédiat garde son texte, mot pour mot.</summary>
    [Fact]
    public void Only_an_undo_that_may_have_written_says_the_findings_are_from_before() => UiThread.Run(async () =>
    {
        const string Note = "Aucun nouvel audit n'a eu lieu";
        using var bench = new TestBench();
        bench.Sessions.Add(Session("a", DateTimeOffset.Now));
        await bench.ViewModel.RunAuditAsync();
        bench.Answer = (_, _) => true;
        async Task<string> UndoAsync(Exception stop)
        {
            bench.Fake.Answers["RevertAsync"] = _ => stop;
            var answers = bench.ViewModel.RevertAnswers;
            bench.ViewModel.Sessions[0].RevertCommand.Execute(null);
            await Until(() => bench.ViewModel.RevertAnswers > answers && !bench.ViewModel.IsWriting);
            return bench.ViewModel.FixReport;
        }

        Assert.Equal("autorisation refusée", await UndoAsync(new EngineDeclinedException("autorisation refusée")));
        var cut = await UndoAsync(new EngineException("moteur arrêté"));
        Assert.StartsWith("L'annulation a échoué", cut, StringComparison.Ordinal);
        Assert.Contains(Note, cut, StringComparison.Ordinal);

        // Le refus suivant n'a rien écrit : il ne reprend pas la phrase de l'annulation coupée d'avant.
        Assert.Equal("autorisation refusée", await UndoAsync(new EngineDeclinedException("autorisation refusée")));
        await bench.ViewModel.RevertEverythingAsync();
        Assert.EndsWith("autorisation refusée", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void An_undo_during_an_audit_waits_for_its_end() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(Session("a", DateTimeOffset.Now));
        await bench.ViewModel.RunAuditAsync();
        var audit = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["RunAuditAsync"] = _ => audit.Task;
        bench.ViewModel.RunAuditCommand.Execute(null);
        Assert.True(bench.ViewModel.IsRunning);

        bench.ViewModel.Sessions[0].RevertCommand.Execute(null);

        Assert.Empty(bench.Questions);
        Assert.DoesNotContain("RevertAsync", bench.Fake.Calls);
        Assert.Contains(Maus.Core.Localization.Texts.T("Audit en cours : attendez qu'il soit fini avant d'annuler."), bench.ViewModel.FixReport, StringComparison.Ordinal);

        audit.SetResult(new AuditRun(bench.Snapshot, [.. bench.Results]));
        for (var i = 0; i < 200 && bench.ViewModel.IsRunning; i++)
        {
            await Task.Delay(10);
        }

        Assert.False(bench.ViewModel.IsRunning);
    });

    /// <summary>Audit parti derrière la question « Annuler ? » : la réponse « oui » ne lance rien, et l'audit en cours est dit, pas un échec.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_audit_started_behind_the_undo_question_is_waited_for(bool everything) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(Session("a", DateTimeOffset.Now));
        await bench.ViewModel.RunAuditAsync();
        var audit = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["RunAuditAsync"] = _ => audit.Task;
        Task<bool>? running = null;
        bench.Answer = (_, _) =>
        {
            running = bench.ViewModel.RunAuditAsync();
            return true;
        };
        var answers = bench.ViewModel.RevertAnswers;

        (everything ? bench.ViewModel.RevertEverythingCommand : bench.ViewModel.Sessions[0].RevertCommand).Execute(null);
        await Until(() => bench.ViewModel.RevertAnswers > answers);

        Assert.Single(bench.Questions);
        Assert.DoesNotContain("RevertAsync", bench.Fake.Calls);
        Assert.StartsWith("Audit en cours", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.DoesNotContain("a échoué", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.False(bench.ViewModel.IsWriting);

        audit.SetResult(new AuditRun(bench.Snapshot, [.. bench.Results]));
        Assert.True(await running!);
    });

    [Fact]
    public void Going_back_to_a_kept_refresh_rate_leaves_the_window_thread_free() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var kept = new KeptRefreshRate(@"\\.\DISPLAY9", "Écran d'essai", 2560, 1440, 60, 144, DateTimeOffset.Now);
        bench.Store.Update(p => p with { KeptRefreshRates = [kept] });
        await bench.ViewModel.RunAuditAsync();
        var row = Assert.Single(bench.ViewModel.KeptRefreshRates);

        row.Undo.Execute(null);
        for (var i = 0; i < 200 && bench.ViewModel.HasKeptRefreshRates; i++)
        {
            await Task.Delay(10);
        }

        Assert.NotEqual(Environment.CurrentManagedThreadId, Assert.Single(bench.RefreshUndoThreads));
        Assert.False(bench.ViewModel.HasKeptRefreshRates);
        Assert.Equal("Écran d'essai : fait", bench.ViewModel.KeptRefreshStatus);
    });

    private static List<(string Id, bool Force)> AnswerReverts(TestBench bench, string? failingId = null)
    {
        var reverted = new List<(string Id, bool Force)>();
        bench.Fake.Answers["RevertAsync"] = args =>
        {
            var id = (string)args[0]!;
            reverted.Add((id, (bool)args[2]!));
            return new RevertResult(null, [], id == failingId ? "Séance illisible" : null);
        };
        return reverted;
    }

    [Fact]
    public void Undoing_today_asks_first_then_goes_from_the_newest_to_the_oldest_without_force() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var now = new DateTimeOffset(DateTime.Today.AddHours(12));
        bench.Sessions.AddRange([Session("ancienne", now.AddDays(-2)), Session("matin", now.AddSeconds(-2)), Session("midi", now)]);
        var reverted = AnswerReverts(bench);
        await bench.ViewModel.RunAuditAsync();
        Assert.True(bench.ViewModel.HasRevertibleToday);
        bench.Answer = (_, _) => false;

        await bench.ViewModel.RevertTodayAsync();

        Assert.Empty(reverted);

        bench.Answer = (_, _) => true;
        await bench.ViewModel.RevertTodayAsync();

        Assert.Equal([("midi", false), ("matin", false)], reverted);
    });

    [Fact]
    public void Undoing_everything_also_takes_the_older_sessions_and_says_when() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var now = DateTimeOffset.Now;
        bench.Sessions.AddRange([Session("ancienne", now.AddDays(-2)), Session("midi", now)]);
        var reverted = AnswerReverts(bench);
        await bench.ViewModel.RunAuditAsync();
        Assert.True(bench.ViewModel.HasRevertibleEarlier);
        Assert.Contains("2", bench.ViewModel.RevertEverythingLabel, StringComparison.Ordinal);
        string? asked = null;
        bench.Answer = (_, message) =>
        {
            asked = message;
            return true;
        };

        await bench.ViewModel.RevertEverythingAsync();

        Assert.Equal([("midi", false), ("ancienne", false)], reverted);
        Assert.Contains(now.AddDays(-2).ToLocalTime().ToString("d", Maus.Core.Localization.Texts.Culture), asked, StringComparison.Ordinal);
    });

    /// <summary>Un seul bouton pour la même action : la question de désinstallation cite donc les deux noms (InstallerTextsTests).</summary>
    [Fact]
    public void With_only_sessions_of_today_a_single_group_undo_is_offered() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(Session("midi", new DateTimeOffset(DateTime.Today.AddHours(12))));
        await bench.ViewModel.RunAuditAsync();

        Assert.True(bench.ViewModel.HasRevertibleToday);
        Assert.False(bench.ViewModel.HasRevertibleEarlier);
    });

    [Fact]
    public void A_fix_proposed_again_says_it_had_already_been_applied() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"), TestBench.Change("M06.b"));
        bench.Sessions.Add(Session("matin", DateTimeOffset.Now.AddDays(-1)));

        await bench.ViewModel.RunAuditAsync();

        var (back, other) = (bench.ViewModel.Changes.Single(c => c.Change.Id == "M06.a"), bench.ViewModel.Changes.Single(c => c.Change.Id == "M06.b"));
        Assert.True(back.HasComeBack);
        Assert.False(other.HasComeBack);
        Assert.True(bench.ViewModel.HasComeBackChanges);
        var session = bench.ViewModel.Sessions.Single();
        Assert.Equal("n'est plus en place", session.Changes.Single().State);
        Assert.StartsWith("1 correction n'est plus en place ·", session.Summary, StringComparison.Ordinal);
        Assert.Contains("n'est plus en place", back.ComeBackNote, StringComparison.Ordinal);
        back.IsSelected = false;
        bench.ViewModel.RecheckComeBackCommand.Execute(null);
        Assert.True(back.IsSelected);
    });

    /// <summary>La question et le compte rendu d'une annulation nomment la séance par sa date seule, sans l'état de son titre.</summary>
    [Theory]
    [InlineData(true, "  ·  n'est plus en place")]
    [InlineData(false, "  ·  annulable")]
    public void The_sentences_of_an_undo_name_the_session_by_its_date(bool comeBack, string state) => UiThread.Run(async () =>
    {
        using var bench = comeBack ? Audited(TestBench.Change("M06.a")) : new TestBench();
        var day = DateTimeOffset.Now.AddDays(-1);
        bench.Sessions.Add(Session("hier", day));
        await bench.ViewModel.RunAuditAsync();
        var session = bench.ViewModel.Sessions.Single();
        var date = day.ToLocalTime().ToString("f", Maus.Core.Localization.Texts.Culture);
        Assert.Equal(date + state, session.Header);
        bench.Answer = (_, _) => false;

        session.RevertCommand.Execute(null);
        await Until(() => bench.Questions.Count > 0);

        var asked = Assert.Single(bench.Questions).Message;
        Assert.StartsWith($"MAUS va remettre les valeurs d'origine de la séance du {date}." + Environment.NewLine, asked, StringComparison.Ordinal);
        Assert.DoesNotContain("annulable", asked, StringComparison.Ordinal);
        Assert.DoesNotContain("n'est plus en place", asked, StringComparison.Ordinal);

        // « Tout annuler » s'arrête : le moteur refuse la séance, ou une de ses valeurs ne peut pas être remise.
        bench.Answer = (_, _) => true;
        bench.Fake.Answers["RevertAsync"] = _ => new RevertResult(null, [], "Séance illisible");
        await bench.ViewModel.RevertEverythingAsync();
        Assert.Contains($"Arrêt à la séance du {date} : Séance illisible", bench.ViewModel.FixReport, StringComparison.Ordinal);

        bench.Fake.Answers["RevertAsync"] = _ => new RevertResult(null, [new RevertOutcome("M06.a", "Corriger M06.a", "réglage", RevertStatus.Failed, "refusée")]);
        await bench.ViewModel.RevertEverythingAsync();
        Assert.Contains($"Arrêt à la séance du {date} : une valeur n'a pas pu être remise", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    /// <summary>
    /// Le même réglage écrit deux fois, et annulé ensuite par la personne depuis l'autre séance : il n'est pas « revenu ». Seul un audit fait
    /// après, qui le lit conforme, le montre en place : ne plus le proposer ne suffit pas.
    /// </summary>
    [Theory]
    [InlineData("conforme", "en place")]
    [InlineData("voulu", "n'est plus en place")]
    [InlineData("non proposé", "n'est plus en place")]
    [InlineData("non lu", "faite")]
    [InlineData("module en erreur", "faite")]
    public void A_fix_the_person_undid_from_another_session_is_not_said_to_have_come_back(string nextAudit, string expected) => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        var now = DateTimeOffset.Now;
        bench.Sessions.Add(Session("première", now.AddDays(-3)));
        bench.Sessions.Add(new JournalSession
        {
            Id = "seconde",
            CreatedAt = now.AddDays(-2),
            Entries =
            [
                new JournalEntry
                {
                    ChangeId = "M06.b",
                    ModuleId = "M06",
                    ChangeTitle = "Corriger M06.b",
                    Key = TestBench.Key("M06.a"),
                    Before = SettingValue.Dword(1),
                    After = SettingValue.Dword(0),
                    State = EntryState.Reverted,
                    RevertedAt = now.AddDays(-1),
                },
            ],
        });

        await bench.ViewModel.RunAuditAsync();

        Assert.False(bench.ViewModel.Changes.Single().HasComeBack);
        Assert.False(bench.ViewModel.HasComeBackChanges);
        Assert.Equal("n'est plus en place", bench.ViewModel.Sessions.Single(s => s.Session.Id == "première").Changes.Single().State);

        bench.Plan.Clear();
        bench.Results[0] = nextAudit switch
        {
            "conforme" => bench.Results[0] with { Findings = [TestBench.Finding("M06.a", FindingStatus.Ok)] },
            "voulu" => bench.Results[0] with { Findings = [TestBench.Finding("M06.a", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Improvable }] },
            "non lu" => bench.Results[0] with { Findings = [TestBench.Finding("M06.a", FindingStatus.Unknown)] },
            "module en erreur" => bench.Results[0] with { Findings = [], Error = "essai" },
            _ => bench.Results[0],
        };
        await bench.ViewModel.RunAuditAsync();
        Assert.Equal(expected, bench.ViewModel.Sessions.Single(s => s.Session.Id == "première").Changes.Single().State);
    });

    /// <summary>
    /// Deux tâches au nom très proche, désactivées dans deux séances sous le même identifiant, ou ensemble sous deux identifiants : seule celle
    /// qui est de nouveau active n'est plus en place, et sa carte dit qu'elle avait été désactivée.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Of_two_tasks_with_nearly_the_same_name_only_the_one_that_came_back_is_named(bool together) => UiThread.Run(async () =>
    {
        const string Id = "M12.logon-task-outil-x";
        static JournalEntry Off(string id, string name) => new() { ChangeId = id, ModuleId = "M06", ChangeTitle = name, Key = SettingKey.ScheduledTask(@"\", name), After = SettingValue.Bool(false), State = EntryState.Applied };
        static JournalSession On(int daysAgo, params JournalEntry[] entries) => new() { Id = "s" + daysAgo, CreatedAt = DateTimeOffset.Now.AddDays(-daysAgo), Entries = [.. entries] };
        using var bench = Audited(TestBench.Change(Id, recommended: false) with { Writes = [new SettingWrite(SettingKey.ScheduledTask(@"\", "Outil-X"), SettingValue.Bool(false))] });
        bench.Results[0] = bench.Results[0] with { Findings = [TestBench.Finding("M06.a", FindingStatus.Ok)] };
        bench.Sessions.AddRange(together
            ? [On(2, Off(Id, "Outil X"), Off(Id + "-2", "Outil-X"))]
            : [On(3, Off(Id, "Outil-X")), On(2, Off(Id, "Outil X"))]);

        await bench.ViewModel.RunAuditAsync();

        var states = bench.ViewModel.Sessions.SelectMany(s => s.Changes).ToDictionary(c => c.Title, c => c.State, StringComparer.Ordinal);
        Assert.Equal("n'est plus en place", states["Outil-X"]);
        Assert.Equal("en place", states["Outil X"]);
        Assert.True(Assert.Single(bench.ViewModel.Changes).HasComeBack);
    });

    /// <summary>Verrou posé, puis autre profil de jeu : le plan propose de le retirer. Ce n'est pas une correction revenue, « Recocher » ne la prend pas.</summary>
    [Fact]
    public void A_change_that_removes_what_was_written_has_not_come_back() => UiThread.Run(async () =>
    {
        const string Id = "M07.gamedvr-policy";
        var key = SettingKey.Registry("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR");
        using var bench = Audited(TestBench.Change(Id, recommended: false) with { ModuleId = "M07", Writes = [new SettingWrite(key, null)] });
        bench.Results[0] = new("M07", "Game Bar", [TestBench.Finding(Id)], TimeSpan.Zero);
        bench.Sessions.Add(new JournalSession
        {
            Id = "matin",
            CreatedAt = DateTimeOffset.Now.AddDays(-1),
            Entries = [new JournalEntry { ChangeId = Id, ModuleId = "M07", ChangeTitle = "Verrou", Key = key, After = SettingValue.Dword(0), State = EntryState.Applied }],
        });

        await bench.ViewModel.RunAuditAsync();

        Assert.False(Assert.Single(bench.ViewModel.Changes).HasComeBack);
        Assert.False(bench.ViewModel.HasComeBackChanges);
        Assert.Equal("en place", bench.ViewModel.Sessions.Single().Changes.Single().State);
    });

    /// <summary>Verrou posé, retiré par MAUS, puis retour au premier profil de jeu : proposé de nouveau, il n'est pas dit « défait par Windows ».</summary>
    [Fact]
    public void A_lock_that_another_fix_removed_has_not_come_back() => UiThread.Run(async () =>
    {
        const string Id = "M07.gamedvr-policy";
        var key = SettingKey.Registry("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR");
        JournalSession Wrote(string name, int daysAgo, SettingValue? before, SettingValue? after) => new()
        {
            Id = name,
            CreatedAt = DateTimeOffset.Now.AddDays(-daysAgo),
            Entries = [new JournalEntry { ChangeId = Id, ModuleId = "M07", ChangeTitle = name, Key = key, Before = before, After = after, State = EntryState.Applied }],
        };
        using var bench = Audited(TestBench.Change(Id, recommended: false) with { ModuleId = "M07", Writes = [new SettingWrite(key, SettingValue.Dword(0))] });
        bench.Results[0] = new("M07", "Game Bar", [TestBench.Finding(Id, FindingStatus.Ok)], TimeSpan.Zero);
        bench.Sessions.Add(Wrote("pose", 3, null, SettingValue.Dword(0)));
        bench.Sessions.Add(Wrote("retrait", 2, SettingValue.Dword(0), null));

        await bench.ViewModel.RunAuditAsync();

        Assert.False(Assert.Single(bench.ViewModel.Changes).HasComeBack);
        Assert.False(bench.ViewModel.HasComeBackChanges);
        var states = bench.ViewModel.Sessions.ToDictionary(s => s.Session.Id, s => s.Changes.Single().State, StringComparer.Ordinal);
        Assert.Equal("n'est plus en place", states["pose"]);
        Assert.Equal("en place", states["retrait"]);

        // Sans ce retrait, la même proposition veut bien dire que le verrou n'est plus là sans que MAUS y soit pour quelque chose.
        bench.Sessions.RemoveAt(1);
        await bench.ViewModel.RunAuditAsync();
        Assert.True(Assert.Single(bench.ViewModel.Changes).HasComeBack);
    });

    /// <summary>L'identifiant d'une tâche planifiée peut passer à une autre au nom très proche : rien n'est dit d'elle, et rien n'est coché pour elle.</summary>
    [Fact]
    public void A_fix_that_takes_the_name_of_another_gets_neither_its_history_nor_its_checkbox() => UiThread.Run(async () =>
    {
        const string Id = "M12.logon-task-outil-x";
        static PlannedChange Task(string id, string name) => TestBench.Change(id, recommended: false) with { Writes = [new SettingWrite(SettingKey.ScheduledTask(@"\", name), SettingValue.Bool(false))] };
        using var bench = Audited(Task(Id, "Outil X"), Task(Id + "-2", "Outil-X"));
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.Changes[0].IsSelected = true;

        // La première est désactivée : au plan suivant, la seconde prend son identifiant.
        bench.Sessions.Add(new JournalSession
        {
            Id = "matin",
            CreatedAt = DateTimeOffset.Now.AddDays(-1),
            Entries = [new JournalEntry { ChangeId = Id, ModuleId = "M06", ChangeTitle = "Outil X", Key = SettingKey.ScheduledTask(@"\", "Outil X"), State = EntryState.Applied }],
        });
        bench.Results[0] = bench.Results[0] with { Findings = [TestBench.Finding("M06.a", FindingStatus.Ok)] };
        bench.Plan.Clear();
        bench.Plan.Add(Task(Id, "Outil-X"));
        await bench.ViewModel.RunAuditAsync();

        var twin = Assert.Single(bench.ViewModel.Changes);
        Assert.False(twin.IsSelected);
        Assert.False(twin.HasComeBack);
        Assert.False(bench.ViewModel.HasComeBackChanges);
        Assert.NotEqual("n'est plus en place", bench.ViewModel.Sessions.Single().Changes.Single().State);
    });

    [Fact]
    public void A_choice_follows_the_setting_it_was_made_for()
    {
        static PlannedChange Change(string id, params string[] names) => TestBench.Change(id) with { Writes = [.. names.Select(n => new SettingWrite(TestBench.Key(n), SettingValue.Dword(0)))] };

        // Le même réglage sous un autre identifiant garde sa case ; un autre réglage sous le même identifiant n'hérite de rien.
        Assert.True(MainViewModel.ChoiceFor(Change("a", "un"), [(Change("a", "deux"), false), (Change("b", "un"), true)]));
        Assert.Null(MainViewModel.ChoiceFor(Change("a", "un"), [(Change("a", "deux"), true)]));

        // Une correction qui n'a plus que certains de ses réglages à écrire reste la même.
        Assert.False(MainViewModel.ChoiceFor(Change("a", "un"), [(Change("a", "un", "deux"), false)]));
        Assert.Null(MainViewModel.ChoiceFor(Change("a", "un"), []));

        // Devenue un choix, ou une recommandation, elle n'hérite de rien : la case du nouveau plan compte.
        Assert.Null(MainViewModel.ChoiceFor(Change("a", "un").AsChoice(), [(Change("a", "un"), true)]));
        Assert.Null(MainViewModel.ChoiceFor(Change("a", "un"), [(Change("a", "un").AsChoice(), false)]));
        Assert.True(MainViewModel.ChoiceFor(Change("a", "un").AsChoice(), [(Change("a", "un").AsChoice(), true)]));
    }

    /// <summary>
    /// Profil de jeu quitté ou choisi : une correction devenue une affaire de goût n'est plus cochée, une correction devenue recommandée
    /// l'est. Une case cochée à la main sur une correction qui n'a pas changé de nature reste comme elle est.
    /// </summary>
    [Fact]
    public void A_new_profile_ticks_what_it_recommends_and_nothing_it_leaves_to_taste() => UiThread.Run(async () =>
    {
        var captures = TestBench.Change("M07.captures") with { ModuleId = "M07" };
        var other = TestBench.Change("M07.autre", recommended: false) with { ModuleId = "M07" };
        using var bench = new TestBench();
        bench.Results.Add(new("M07", "Game Bar", [TestBench.Finding("M07.captures")], TimeSpan.Zero));
        bench.Plan.AddRange([captures, other]);
        var vm = bench.ViewModel;
        await vm.RunAuditAsync();
        vm.Changes.Single(c => c.Change.Id == "M07.autre").IsSelected = true;
        bool Ticked(string id) => vm.Changes.Single(c => c.Change.Id == id).IsSelected;
        Assert.True(Ticked("M07.captures"));

        async Task ChooseAsync(int? profile, PlannedChange now)
        {
            bench.Plan[0] = now;
            vm.GameBarChoice = vm.GameBarOptions.First(o => o.Value == profile);
            await Until(() => vm.Changes.Count == 2 && ReferenceEquals(vm.Changes[0].Change, now));
        }

        await ChooseAsync(2, captures.AsChoice());
        Assert.False(Ticked("M07.captures"));
        Assert.True(Ticked("M07.autre"));

        await ChooseAsync(1, captures);
        Assert.True(Ticked("M07.captures"));
        Assert.Contains("M07.captures", vm.ImportantChanges.Select(c => c.Change.Id));

        await ChooseAsync(null, captures.AsChoice());
        Assert.False(Ticked("M07.captures"));
        Assert.True(Ticked("M07.autre"));
    });

    /// <summary>Profil de jeu choisi entre deux audits : le constat qu'il change n'est pas compté comme aggravé.</summary>
    [Fact]
    public void A_profile_chosen_between_two_audits_is_kept_with_them_and_worsens_nothing() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M07", "Game Bar", [TestBench.Finding("M07.captures", FindingStatus.Info)], TimeSpan.Zero));
        var vm = bench.ViewModel;
        await vm.RunAuditAsync();

        bench.Results[0] = new("M07", "Game Bar", [TestBench.Finding("M07.captures")], TimeSpan.Zero);
        vm.GameBarChoice = vm.GameBarOptions.First(o => o.Value == 1);
        await Until(() => bench.Store.Load().GameBarProfile == 1 && vm.StatusText.StartsWith("Choix enregistré", StringComparison.Ordinal));
        await vm.RunAuditAsync();

        Assert.Equal([0, 1], bench.KeptSnapshots.Select(s => s.GameProfile));
        Assert.Equal([FindingStatus.Info, FindingStatus.Improvable], bench.KeptSnapshots.Select(s => s.Findings.Single().Status));
        Assert.True(vm.HasComparison);
        Assert.Empty(vm.AuditChanges);

        // Un verdict a bien changé : la phrase ne dit pas « aucun changement d'état », elle dit d'où vient la différence.
        Assert.StartsWith("Aucun changement relevé sur le PC depuis", vm.ComparisonTitle, StringComparison.Ordinal);
        Assert.Contains("un choix ou une règle a changé dans MAUS", vm.ComparisonTitle, StringComparison.Ordinal);
    });

    /// <summary>
    /// Lissage des polices marqué « voulu » : le mode des effets visuels n'accompagne plus que des choix. Il n'est jamais coché seul, et reste
    /// coché avec un effet que la personne a choisi.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_visual_mode_is_not_left_ticked_alone_after_a_wanted_mark(bool animationTicked) => UiThread.Run(async () =>
    {
        var mode = TestBench.Change("M06.visualfx-mode") with { Follows = ["M06.keep.fonts", "M06.menu-animation"] };
        var animation = TestBench.Change("M06.menu-animation").AsChoice();
        var fonts = TestBench.Finding("M06.keep.fonts");
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [fonts], TimeSpan.Zero));
        bench.Plan.AddRange([TestBench.Change("M06.keep.fonts"), animation, mode]);
        var vm = bench.ViewModel;
        await vm.RunAuditAsync();
        ChangeViewModel One(string id) => vm.Changes.Single(c => c.Change.Id == id);
        One("M06.menu-animation").IsSelected = animationTicked;
        Assert.True(One("M06.visualfx-mode").IsSelected);

        bench.Plan.Clear();
        bench.Plan.AddRange([animation, mode with { Follows = ["M06.menu-animation"], Recommended = false, IsChoice = true }]);
        await ((IFindingActions)vm).AcknowledgeAsync("M06", fonts, true);

        Assert.Equal(2, vm.Changes.Count);
        Assert.Equal((animationTicked, animationTicked), (One("M06.menu-animation").IsSelected, One("M06.visualfx-mode").IsSelected));
    });

    /// <summary>Une marque « voulu » d'avant, sur un réglage de goût : le bouton la retire, sans annoncer que MAUS le signalera.</summary>
    [Fact]
    public void The_button_that_removes_a_mark_does_not_announce_a_report_for_a_matter_of_taste() => UiThread.Run(async () =>
    {
        static Finding Marked(Finding finding) => finding with { Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Improvable, Fixable = false };
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [Marked(TestBench.Finding("M06.gout").AsChoice()), Marked(TestBench.Finding("M06.fix"))], TimeSpan.Zero));
        await bench.ViewModel.RunAuditAsync();

        var labels = bench.ViewModel.OtherFindings.ToDictionary(f => f.Id, f => f.UnacknowledgeLabel);
        Assert.Equal("Retirer la marque", labels["M06.gout"]);
        Assert.Equal("Signaler de nouveau", labels["M06.fix"]);
    });

    /// <summary>Une liste vide ne dit « tout est en ordre » que si tous les modules qui savent corriger ont été lus, et qu'aucun écart corrigeable ne reste.</summary>
    [Theory]
    [InlineData("tout lu", true)]
    [InlineData("module en erreur", false)]
    [InlineData("module non lancé", false)]
    [InlineData("écart sans correction", false)]
    [InlineData("tâches à revoir", false)]
    [InlineData("écart voulu", true)]
    [InlineData("module qui ne corrige pas", true)]
    public void An_empty_list_only_says_all_is_well_when_everything_was_read(string situation, bool allWell) => UiThread.Run(async () =>
    {
        using var bench = Audited();
        Finding[] more = situation switch
        {
            "écart sans correction" => [TestBench.Finding("M06.b")],
            "écart voulu" => [TestBench.Finding("M06.b") with { AcknowledgedFrom = FindingStatus.Improvable }],
            "tâches à revoir" => [TestBench.Finding(Maus.Core.Follow.WhatChanged.TasksFindingId, FindingStatus.Info)],
            _ => [],
        };
        bench.Results.Clear();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Ok), .. more], TimeSpan.Zero));
        bench.Results.Add(situation switch
        {
            "module en erreur" => new("M04", "Vie privée", [], TimeSpan.Zero, "essai"),
            "module non lancé" => new("M04", "Vie privée", [], TimeSpan.Zero, "non choisi", NotChosen: true),
            _ => new("M04", "Vie privée", [], TimeSpan.Zero),
        });
        if (situation == "module qui ne corrige pas")
        {
            bench.Results.Add(new("M02", "Fichiers de Windows", [], TimeSpan.Zero, "essai"));
        }

        await bench.ViewModel.RunAuditAsync();

        Assert.Empty(bench.ViewModel.Changes);
        if (allWell)
        {
            Assert.StartsWith(TestBench.Shown("Aucune correction à proposer : tout ce que MAUS sait corriger"), bench.ViewModel.ChangesSummary, StringComparison.Ordinal);
        }
        else
        {
            Assert.EndsWith("MAUS ne peut pas dire que tout est en ordre.", bench.ViewModel.ChangesSummary, StringComparison.Ordinal);
        }
    });

    /// <summary>Droits refermés entre l'audit et les corrections : l'attente vient d'abord d'un nouveau contrôle, et l'écran le dit.</summary>
    [Fact]
    public void Fixes_asked_after_the_rights_closed_say_that_the_check_is_done_again_first() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        ApplyAnswersOk(bench);
        await bench.ViewModel.RunAuditAsync();
        using var onDemand = new Maus.Core.Engine.Broker.OnDemandMausEngine(bench.Engine, _ => throw new InvalidOperationException("aucun moteur à ouvrir ici"));
        EngineHost.Current = onDemand;
        List<string> said = [];
        bench.ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.FixReport) && bench.ViewModel.FixReport is { } text)
            {
                said.Add(text);
            }
        };

        await bench.ViewModel.ApplyAsync();

        Assert.Contains(said, s => s.StartsWith("Les droits s'étaient refermés", StringComparison.Ordinal));
        Assert.DoesNotContain(said, s => s.StartsWith("Corrections en cours", StringComparison.Ordinal));
    });

    /// <summary>« Voulu » refait les cartes des corrections : la mention « déjà appliquée » et le bouton qui la concerne restent justes.</summary>
    [Fact]
    public void Marking_another_finding_keeps_what_the_journal_says_of_a_proposed_fix() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"), TestBench.Change("M06.b"));
        bench.Sessions.Add(Session("matin", DateTimeOffset.Now.AddDays(-1)));
        await bench.ViewModel.RunAuditAsync();
        var card = bench.ViewModel.Changes.Single(c => c.Change.Id == "M06.a");
        var note = card.ComeBackNote;
        Assert.True(card.HasComeBack);
        bench.Answer = (_, _) => true;
        List<string?> changed = [];
        bench.ViewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        bench.Plan.RemoveAll(c => c.Id == "M06.b");
        await ((IFindingActions)bench.ViewModel).AcknowledgeAsync("M06", TestBench.Finding("M06.b"), true);

        var after = Assert.Single(bench.ViewModel.Changes);
        Assert.NotSame(card, after);
        Assert.Equal((true, note), (after.HasComeBack, after.ComeBackNote));
        Assert.True(bench.ViewModel.HasComeBackChanges);

        // La correction déjà appliquée quitte le plan : le bouton qui la recoche s'en va avec elle.
        bench.Plan.Clear();
        changed.Clear();
        await ((IFindingActions)bench.ViewModel).AcknowledgeAsync("M06", TestBench.Finding("M06.a"), true);
        Assert.False(bench.ViewModel.HasComeBackChanges);
        Assert.Contains(nameof(MainViewModel.HasComeBackChanges), changed);
        Assert.Contains(nameof(MainViewModel.RecheckComeBackLabel), changed);
    });

    /// <summary>Un choix qui ne touche aucun module (le niveau de l'alerte, ici) ne refait ni l'audit ni le plan.</summary>
    [Fact]
    public void A_choice_that_concerns_no_module_reads_nothing_again() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        var plans = bench.Fake.Calls.Count(c => c == nameof(IMausEngine.PlanAsync));
        var card = Assert.Single(bench.ViewModel.Changes);

        bench.ViewModel.WeeklyNotificationChoice = bench.ViewModel.WeeklyNotificationOptions.First(o => o != bench.ViewModel.WeeklyNotificationChoice);
        await Until(() => bench.ViewModel.StatusText.StartsWith("Choix enregistré", StringComparison.Ordinal));

        Assert.EndsWith("il compte à partir du prochain audit.", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Equal(plans, bench.Fake.Calls.Count(c => c == nameof(IMausEngine.PlanAsync)));
        Assert.DoesNotContain(nameof(IMausEngine.RunModuleAsync), bench.Fake.Calls);
        Assert.Same(card, Assert.Single(bench.ViewModel.Changes));

        // Décocher un module non plus : il compte à partir du prochain audit.
        ((IFindingActions)bench.ViewModel).SetModuleAudited("M06", false);
        await Until(() => bench.ViewModel.StatusText.StartsWith("Choix des modules enregistré", StringComparison.Ordinal));
        Assert.Equal(plans, bench.Fake.Calls.Count(c => c == nameof(IMausEngine.PlanAsync)));
        Assert.Same(card, Assert.Single(bench.ViewModel.Changes));

        // Un choix qui guide un module relit ce module et refait le plan.
        bench.ViewModel.GameBarChoice = bench.ViewModel.GameBarOptions.First(o => o != bench.ViewModel.GameBarChoice);
        await Until(() => bench.ViewModel.StatusText.EndsWith("les constats et les corrections sont mis à jour.", StringComparison.Ordinal));
        Assert.Contains(nameof(IMausEngine.RunModuleAsync), bench.Fake.Calls);
        Assert.Equal(plans + 1, bench.Fake.Calls.Count(c => c == nameof(IMausEngine.PlanAsync)));
    });

    /// <summary>Le journal garde le titre dans la langue du jour de la correction : l'Historique le montre dans celle d'aujourd'hui.</summary>
    [Fact]
    public void A_title_kept_in_another_language_is_shown_in_the_language_of_today() => UiThread.Run(async () =>
    {
        const string Kept = "Echtzeitschutz des Virenschutzprogramms";
        const string Today = "Protection en temps réel de l'antivirus";
        using var bench = new TestBench();
        bench.Sessions.Add(new JournalSession
        {
            Id = "coupée",
            CreatedAt = DateTimeOffset.Now,
            Entries = [new JournalEntry { ChangeId = "M01.a", ModuleId = "M01", ChangeTitle = Kept, Key = SettingKey.Registry("HKCU", @"Software\Essai", "Valeur"), State = EntryState.Pending }],
        });
        bench.Fake.Answers["RevertAsync"] = _ => new RevertResult(null, [new RevertOutcome("M01.a", Kept, "réglage", RevertStatus.Reverted, "Valeur d'origine remise.")]);
        bench.Answer = (_, _) => true;

        await bench.ViewModel.RunAuditAsync();

        var change = Assert.Single(Assert.Single(bench.ViewModel.Sessions).Changes);
        Assert.Equal(Today, change.Title);
        Assert.Contains(Today, bench.ViewModel.JournalAlert, StringComparison.Ordinal);

        change.RevertCommand.Execute(null);
        await Until(() => bench.ViewModel.RevertAnswers > 0 && !bench.ViewModel.IsWriting);
        Assert.Contains(Today, Assert.Single(bench.Questions).Message, StringComparison.Ordinal);
        Assert.Contains(Today, bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.DoesNotContain(Kept, bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    /// <summary>L'audit de vérification a échoué : le plan affiché date d'avant ces corrections, il ne dit rien d'elles.</summary>
    [Fact]
    public void A_fix_the_audit_has_not_read_again_is_never_said_to_be_gone() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Answers["ApplyAsync"] = _ =>
        {
            var session = Session("maintenant", DateTimeOffset.Now);
            bench.Sessions.Add(session);
            bench.Fake.Answers["RunAuditAsync"] = _ => new InvalidOperationException("audit en échec");
            return new ApplyResult(session, [new("M06.a", "Corriger M06.a", ChangeStatus.Applied, "fait")], null);
        };

        await bench.ViewModel.ApplyAsync();

        Assert.Contains("L'audit de vérification a échoué", bench.ViewModel.FixReport, StringComparison.Ordinal);
        var done = bench.ViewModel.Sessions.Single();
        Assert.StartsWith("1 valeur écrite ·", done.Summary, StringComparison.Ordinal);
        Assert.Equal("faite", done.Changes.Single().State);
        Assert.False(bench.ViewModel.Changes.Single().HasComeBack);
        Assert.False(bench.ViewModel.HasComeBackChanges);
    });

    /// <summary>Le journal est commun au PC : ce qu'un autre compte a réglé dans son profil n'est pas lu d'ici, et n'a jamais été fait pour celui-ci.</summary>
    [Fact]
    public void A_profile_fix_of_another_account_is_never_said_to_be_gone() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        var yesterday = DateTimeOffset.Now.AddDays(-1);
        bench.Sessions.Add(new JournalSession { Id = "other", CreatedAt = yesterday, UserSid = "S-1-5-21-1-9999", Entries = Session("other", yesterday).Entries });

        await bench.ViewModel.RunAuditAsync();

        var theirs = bench.ViewModel.Sessions.Single();
        Assert.True(theirs.IsFromAnotherAccount);
        Assert.StartsWith("1 valeur écrite ·", theirs.Summary, StringComparison.Ordinal);
        Assert.Equal("faite", theirs.Changes.Single().State);
        Assert.False(bench.ViewModel.HasComeBackChanges);

        // La même correction faite aussi par ce compte : seule la sienne se dit « plus en place ».
        bench.Sessions.Add(Session("mine", yesterday));
        await bench.ViewModel.RunAuditAsync();

        Assert.True(bench.ViewModel.Changes.Single().HasComeBack);
        Assert.Equal("n'est plus en place", bench.ViewModel.Sessions.Single(s => s.Session.Id == "mine").Changes.Single().State);
        Assert.Equal("faite", bench.ViewModel.Sessions.Single(s => s.Session.Id == "other").Changes.Single().State);
    });

    /// <summary>Deux constats du même sujet ne font qu'une carte : chercher celui qui y est fondu la montre, sans dire « aucun constat ».</summary>
    [Theory]
    [InlineData("Place pour réparer")]
    [InlineData("Espace libre sur le disque")]
    [InlineData("M02.disk-space")]
    [InlineData("M11.free-space")]
    public void A_search_finds_the_finding_merged_into_the_card_of_another(string searched) => UiThread.Run(async () =>
    {
        using var bench = Audited();
        bench.Results.Clear();
        bench.Results.Add(new("M02", "Essai", [TestBench.Finding("M02.disk-space", FindingStatus.Warning) with { Title = "Place pour réparer Windows" }], TimeSpan.Zero));
        bench.Results.Add(new("M11", "Essai", [TestBench.Finding("M11.free-space", FindingStatus.Warning) with { Title = "Espace libre sur le disque système" }], TimeSpan.Zero));
        await bench.ViewModel.RunAuditAsync();
        var card = bench.ViewModel.PriorityFindings.Single().Id;

        bench.ViewModel.FindingSearch = searched;
        bench.ViewModel.ApplyFindingSearch();

        Assert.Equal(card, bench.ViewModel.PriorityFindings.Single().Id);
        Assert.False(bench.ViewModel.FindingSearchFindsNothing);
    });

    /// <summary>« N constats conformes masqués » suit sa case, sur la même ligne.</summary>
    [Fact]
    public void The_note_on_hidden_conforming_findings_follows_its_check_box() => UiThread.Run(async () =>
    {
        using var bench = Audited();
        bench.Results.Clear();
        bench.Results.Add(new("M01", "Essai", [TestBench.Finding("M01.defender", FindingStatus.Ok)], TimeSpan.Zero));
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.SelectedModule = bench.ViewModel.Modules.Single(m => m.Id == "M01");
        Assert.Equal("1 constat conforme masqué.", bench.ViewModel.HiddenConformingNote);
        var raised = new List<string?>();
        bench.ViewModel.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        bench.ViewModel.ShowConforming = true;

        Assert.Contains(nameof(MainViewModel.HiddenConformingNote), raised);
        Assert.Empty(bench.ViewModel.HiddenConformingNote);
        Assert.Single(bench.ViewModel.SelectedModuleFindings);

        raised.Clear();
        bench.ViewModel.ShowConforming = false;
        Assert.Contains(nameof(MainViewModel.HiddenConformingNote), raised);
        Assert.Equal("1 constat conforme masqué.", bench.ViewModel.HiddenConformingNote);
    });

    [Fact]
    public void A_search_finds_compliant_findings_without_accents_and_says_when_nothing_matches() => UiThread.Run(async () =>
    {
        using var bench = Audited();
        bench.Results.Clear();
        bench.Results.Add(new(
            "M01",
            "Essai",
            [
                TestBench.Finding("M01.defender", FindingStatus.Ok) with { Title = "Sécurité : antivirus actif" },
                TestBench.Finding("M01.uac", FindingStatus.Warning) with { Title = "Contrôle de compte" },
            ],
            TimeSpan.Zero));
        await bench.ViewModel.RunAuditAsync();

        bench.ViewModel.FindingSearch = "securite";
        bench.ViewModel.ApplyFindingSearch();

        Assert.Equal("M01.defender", bench.ViewModel.OtherFindings.Single().Id);
        Assert.Empty(bench.ViewModel.PriorityFindings);
        Assert.True(bench.ViewModel.ShowOthers);
        Assert.False(bench.ViewModel.FindingSearchFindsNothing);

        bench.ViewModel.FindingSearch = "introuvable";
        bench.ViewModel.ApplyFindingSearch();

        Assert.True(bench.ViewModel.FindingSearchFindsNothing);

        bench.ViewModel.FindingSearch = string.Empty;
        bench.ViewModel.ApplyFindingSearch();

        Assert.Equal("M01.uac", bench.ViewModel.PriorityFindings.Single().Id);
    });

    /// <summary>Le focus reste dans le champ : une liste devenue vide se dit au lecteur d'écran, une seule fois, et avec la phrase de l'écran.</summary>
    [Fact]
    public void A_search_or_a_filter_that_empties_the_list_is_said_once() => UiThread.Run(async () =>
    {
        using var bench = Audited();
        var model = bench.ViewModel;
        bench.Results.Clear();
        bench.Results.Add(new(
            "M01",
            "Essai",
            [
                TestBench.Finding("M01.defender", FindingStatus.Ok) with { Title = "Antivirus actif" },
                TestBench.Finding("M01.uac", FindingStatus.Warning) with { Title = "Contrôle de compte" },
            ],
            TimeSpan.Zero));
        await model.RunAuditAsync();
        model.SelectedTab = MainViewModel.TabFindings;
        var said = Announcements(model);
        void Search(string text)
        {
            model.FindingSearch = text;
            model.ApplyFindingSearch();
        }

        Search("introuvable");
        Search("introuvables");
        Assert.Equal([Ui.FindingSearchEmpty], said);
        Assert.False(model.FilterHidesAll);

        // Un constat conforme répond : la page montre quelque chose, aucun filtre n'est en cause.
        said.Clear();
        Search("antivirus");
        Assert.Empty(said);
        Assert.False(model.FilterHidesAll);

        // Le filtre cache le seul constat trouvé : ce n'est pas la recherche qui échoue.
        Search("compte");
        model.FindingFilterChoice = model.FindingFilterOptions.Single(o => o.Value == FindingFilter.RedOnly);
        Assert.Equal([Ui.FilterHidesAll], said);
        Assert.True(model.FilterHidesAll);
        Assert.False(model.FindingSearchFindsNothing);

        // Une autre page remet la recherche et les filtres à zéro : rien à dire de la page des constats.
        said.Clear();
        model.SelectedTab = MainViewModel.TabHome;
        Search("introuvable");
        Assert.Empty(said);
    });

    [Fact]
    public void A_restart_reminder_ends_once_the_pc_has_started_after_the_fixes()
    {
        var fixes = new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);

        Assert.True(MainViewModel.IsRestartStillDue(fixes, fixes.AddHours(-3)));
        Assert.False(MainViewModel.IsRestartStillDue(fixes, fixes.AddHours(1)));
        Assert.False(MainViewModel.IsRestartStillDue(null, fixes));
        Assert.False(MainViewModel.IsRestartStillDue(new DateTimeOffset(2090, 1, 1, 0, 0, 0, TimeSpan.Zero), fixes));
        Assert.False(MainViewModel.IsRestartStillDue(DateTimeOffset.MaxValue, fixes));
        Assert.False(MainViewModel.IsRestartStillDue(DateTimeOffset.MinValue, fixes));
    }

    /// <summary>La session et la durée de marche notées avec le rappel disent si le PC a redémarré, même quand l'horloge a changé.</summary>
    [Fact]
    public void A_restart_reminder_follows_the_session_and_the_uptime_when_the_clock_has_changed()
    {
        var fixes = new DateTimeOffset(2026, 11, 2, 9, 50, 0, TimeSpan.Zero);
        var (before, after) = (fixes.AddHours(-1), fixes.AddMinutes(10));

        // Horloge avancée après les corrections : même session, le PC n'a pas redémarré.
        Assert.True(MainViewModel.IsRestartStillDue(fixes, after, opened: before, openedThen: before, uptime: 200, uptimeThen: 100));

        // Horloge en retard à l'ouverture de la nouvelle session, puis remise à l'heure : le PC a redémarré.
        Assert.False(MainViewModel.IsRestartStillDue(fixes, after, opened: before, openedThen: before.AddDays(-1), uptime: 200, uptimeThen: 100));

        // Horloge en avance au moment des corrections : une durée de marche plus courte suffit.
        Assert.False(MainViewModel.IsRestartStillDue(fixes, before, opened: before, openedThen: before.AddDays(-1), uptime: 50, uptimeThen: 100));

        // Une autre session sans redémarrage ne suffit pas.
        Assert.True(MainViewModel.IsRestartStillDue(fixes, before, opened: after, openedThen: before, uptime: 200, uptimeThen: 100));
    }

    [Fact]
    public void The_restart_reminder_keeps_the_session_and_the_uptime_of_the_fix() => WithoutReminder(async () =>
    {
        var opened = DateTimeOffset.Now.AddHours(-1);
        using var bench = Audited(TestBench.Change("M09.hags") with { Effect = ChangeEffect.Restart });
        bench.Fake.Answers["ApplyAsync"] = _ => new ApplyResult(null, [new ChangeOutcome("M09.hags", "Planification graphique", ChangeStatus.Applied, "fait", ChangeEffect.Restart)], null);
        var model = bench.Reopen(sessionOpened: () => opened);
        await model.RunAuditAsync();
        await model.ApplyAsync();

        var kept = Maus.App.Appearance.AppearanceManager.Current;
        Assert.NotNull(kept.RestartPendingSince);
        Assert.Equal(opened, kept.RestartPendingSession);
        Assert.InRange(kept.RestartPendingUptime!.Value, 1, Environment.TickCount64);
    });

    [Fact]
    public void Undoing_today_stops_at_the_first_failure() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var now = new DateTimeOffset(DateTime.Today.AddHours(12));
        bench.Sessions.AddRange([Session("matin", now.AddSeconds(-2)), Session("midi", now)]);
        var reverted = AnswerReverts(bench, failingId: "midi");
        await bench.ViewModel.RunAuditAsync();

        await bench.ViewModel.RevertTodayAsync();

        Assert.Equal([("midi", false)], reverted);
        Assert.Contains("Séance illisible", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Theory]
    [InlineData(80, 86, false, "80 → 86 (+6)")]
    [InlineData(86, 80, false, "86 → 80 (-6)")]
    [InlineData(80, 80, false, "inchangé")]
    [InlineData(80, 86, true, "Score partiel")]
    public void The_score_change_is_said_honestly(int before, int after, bool partial, string expected) =>
        Assert.Contains(expected, MainViewModel.ScoreChange(before, after, partial), StringComparison.Ordinal);

    [Fact]
    public void Without_two_scores_there_is_no_score_change() =>
        Assert.Null(MainViewModel.ScoreChange(-1, 80, partial: false));

    /// <summary>La fenêtre recréée emporterait le suivi de la réparation : la langue attend la fin de l'outil.</summary>
    [Fact]
    public void The_language_waits_for_a_windows_tool_to_finish() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var other = bench.ViewModel.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        var finish = new TaskCompletionSource<ToolOutcome>();
        var tool = Views.ToolWindow.RunAsync("Réparation de Windows", _ => finish.Task);

        bench.ViewModel.LanguageChoice = other;
        await Task.Delay(50);

        Assert.Empty(bench.LanguageSwitches);
        Assert.Null(bench.Store.Load().Language);
        Assert.Contains("Attendez la fin", bench.ViewModel.StatusText, StringComparison.Ordinal);

        finish.SetResult(new ToolOutcome(true));
        await tool;
        bench.ViewModel.LanguageChoice = other;
        for (var i = 0; i < 200 && bench.LanguageSwitches.Count == 0; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal([other.Value], bench.LanguageSwitches);
        Assert.Equal(other.Value, bench.Store.Load().Language);
    });

    [Fact]
    public void The_simple_home_says_why_the_language_did_not_change_until_the_test_ends() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var home = bench.ViewModel.SimpleHome;
        var audit = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["RunAuditAsync"] = _ => audit.Task;
        var test = home.StartTest!();
        Assert.Equal(SimpleStep.Testing, home.Step);

        bench.ViewModel.LanguageChoice = bench.ViewModel.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);

        Assert.StartsWith("Attendez la fin", home.Notice, StringComparison.Ordinal);
        Assert.Equal(SimpleStep.Testing, home.Step);

        audit.SetResult(new AuditRun(bench.Snapshot, []));
        await test;
        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.Null(home.Notice);
        Assert.Empty(bench.LanguageSwitches);

        // Sur une autre page, l'accueil n'a rien à garder pour plus tard.
        bench.Fake.Answers["CreateRestorePointAsync"] = _ => new TaskCompletionSource<RestorePointOutcome>().Task;
        bench.ViewModel.SelectedTab = MainViewModel.TabHistory;
        bench.ViewModel.CreateManualRestorePointCommand.Execute(null);
        bench.ViewModel.LanguageChoice = bench.ViewModel.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        Assert.StartsWith("Attendez la fin", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Null(home.Notice);
    });

    /// <summary>La phrase d'état se lit sur toutes les pages : le refus la quitte avec l'opération, sauf si une autre s'y est écrite.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_refused_language_change_leaves_the_status_when_the_operation_ends(bool said) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        await bench.ViewModel.RunAuditAsync();
        var before = bench.ViewModel.StatusText;
        var finish = new TaskCompletionSource<ToolOutcome>();
        var tool = Views.ToolWindow.RunAsync("Réparation de Windows", _ => finish.Task);
        var other = bench.ViewModel.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        bench.ViewModel.LanguageChoice = other;
        bench.ViewModel.LanguageChoice = other;
        Assert.StartsWith("Attendez la fin", bench.ViewModel.StatusText, StringComparison.Ordinal);
        if (said)
        {
            bench.ViewModel.WeeklyNotificationChoice = bench.ViewModel.WeeklyNotificationOptions.First(o => o != bench.ViewModel.WeeklyNotificationChoice);
            await Until(() => bench.ViewModel.StatusText.StartsWith("Choix enregistré", StringComparison.Ordinal));
        }

        finish.SetResult(new ToolOutcome(true));
        await tool;
        await Until(() => bench.ViewModel.StatusText == before);

        Assert.StartsWith(said ? "Choix enregistré" : before, bench.ViewModel.StatusText, StringComparison.Ordinal);
    });

    /// <summary>Le refus de changer de langue passe : l'avis du journal revient dès que l'opération est finie, sans changer d'étape.</summary>
    [Fact]
    public void The_refused_language_change_gives_the_banner_back_when_the_operation_ends() => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = false });
        using var bench = new TestBench();
        bench.Sessions.Add(With("coupée", DateTimeOffset.Now.AddDays(-1), EntryState.Pending));
        var home = bench.ViewModel.SimpleHome;
        await home.StartTest!();
        var alert = bench.ViewModel.JournalAlert;
        Assert.NotNull(alert);
        Assert.Equal(alert, home.Notice);

        var finish = new TaskCompletionSource<ToolOutcome>();
        var tool = Views.ToolWindow.RunAsync("Réparation de Windows", _ => finish.Task);
        bench.ViewModel.LanguageChoice = bench.ViewModel.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        Assert.StartsWith("Attendez la fin", home.Notice, StringComparison.Ordinal);
        Assert.Equal(alert, home.LastingNotice);

        finish.SetResult(new ToolOutcome(true));
        await tool;
        for (var i = 0; i < 300 && home.HasStepNotice; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.Equal(alert, home.Notice);
    });

    [Fact]
    public void Choices_that_could_not_be_read_at_opening_are_said_on_the_simple_home() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        EngineHost.Preferences = new UnreadableChoices();
        var home = bench.Reopen().SimpleHome;
        Assert.Equal(SimpleStep.Ready, home.Step);
        Assert.Equal("Vos choix n'ont pas été lus.", home.Notice);

        await home.StartTest!();
        Assert.Null(home.Notice);
        EngineHost.Preferences = bench.Store;
        Assert.Null(bench.Reopen().SimpleHome.Notice);
    });

    private sealed class UnreadableChoices : IPreferencesStore
    {
        public string? Notice => "Vos choix n'ont pas été lus.";

        public UserPreferences Load() => UserPreferences.Default;

        public void Save(UserPreferences preferences)
        {
        }
    }

    private const string NotSaved = "Votre choix n'a pas pu être enregistré";

    private sealed class RefusingChoices : IPreferencesStore
    {
        private UserPreferences _kept = UserPreferences.Default;

        public bool Refuses { get; set; } = true;

        public Exception Failure { get; init; } = new IOException("disque plein");

        /// <summary>Fichier illisible : le choix n'est pas écrit, mais il vaut jusqu'à la fermeture de MAUS.</summary>
        public bool KeepsInMemory { get; init; }

        public UserPreferences Load() => _kept;

        public void Save(UserPreferences preferences)
        {
            if (Refuses && !KeepsInMemory)
            {
                throw Failure;
            }

            _kept = preferences;
            if (Refuses)
            {
                throw new PreferencesNotSavedException("fichier illisible", preferences);
            }
        }
    }

    /// <summary>La fenêtre est recréée : c'est la nouvelle qui dit que la langue n'est pas enregistrée, après son audit s'il est refait.</summary>
    [Fact]
    public void A_language_that_could_not_be_saved_is_said_on_the_simple_home_even_in_the_new_window() => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = false });
        using var bench = new TestBench();
        var left = bench.Reopen(preferences: new RefusingChoices());
        left.LanguageChoice = left.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        await Until(() => bench.LanguageSwitches.Count > 0);

        Assert.Single(bench.LanguageSwitches);
        Assert.StartsWith(NotSaved, left.StatusText, StringComparison.Ordinal);
        Assert.StartsWith(NotSaved, left.SimpleHome.Notice, StringComparison.Ordinal);

        var opened = bench.Reopen();
        opened.SayRefusedLanguageOf(left);
        Assert.StartsWith(NotSaved, opened.SimpleHome.Notice, StringComparison.Ordinal);

        var audited = bench.Reopen();
        var home = audited.SimpleHome;
        var audit = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["RunAuditAsync"] = _ => audit.Task;
        var test = home.StartTest!();
        audited.SayRefusedLanguageOf(left);
        Assert.Null(home.Notice);
        audit.SetResult(new AuditRun(bench.Snapshot, []));
        await test;
        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.StartsWith(NotSaved, home.Notice, StringComparison.Ordinal);

        // Un choix enregistré ensuite : le bandeau ne parle plus du refus.
        audited.WeeklyNotificationChoice = audited.WeeklyNotificationOptions.First(o => o != audited.WeeklyNotificationChoice);
        await Until(() => home.Notice is null);
        Assert.Null(home.Notice);

        // Rien à redire quand la langue a bien été enregistrée.
        var fine = bench.Reopen();
        fine.SayRefusedLanguageOf(opened);
        Assert.Null(fine.SimpleHome.Notice);
    });

    /// <summary>Le test qui suit le changement de langue échoue ou s'arrête : le refus se lit quand même, et ne revient pas au test d'après.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_refused_choice_is_said_when_the_test_does_not_finish(bool stopped) => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = false });
        using var bench = new TestBench();
        var left = bench.Reopen(preferences: new RefusingChoices());
        left.LanguageChoice = left.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        await Until(() => bench.LanguageSwitches.Count > 0);

        var model = bench.Reopen();
        var home = model.SimpleHome;
        var full = bench.Fake.Answers["RunAuditAsync"];
        var audit = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["RunAuditAsync"] = args =>
        {
            ((CancellationToken)args[1]!).Register(() => audit.TrySetCanceled());
            return audit.Task;
        };
        var test = home.StartTest!();
        model.SayRefusedLanguageOf(left);

        // Tests lancés en administrateur : un audit ne s'arrête pas en route, il échoue.
        var canStop = stopped && model.CanStopAudit;
        if (canStop)
        {
            model.StopAudit();
        }
        else
        {
            audit.SetException(new IOException("essai"));
        }

        await test;
        Assert.StartsWith((canStop ? "Test arrêté : rien n'a été changé." : "L'audit a échoué"), home.Notice, StringComparison.Ordinal);
        Assert.Contains(Environment.NewLine + NotSaved, home.Notice, StringComparison.Ordinal);

        bench.Fake.Answers["RunAuditAsync"] = full;
        await home.StartTest!();
        Assert.Null(home.Notice);
    });

    /// <summary>Accueil complet : la phrase d'état suit l'avancement de l'audit, et le refus s'y lit à la fin. Une erreur de MAUS, écrite dans l'autre langue, n'est pas recopiée.</summary>
    [Fact]
    public void A_refused_choice_is_said_after_the_audit_on_the_full_home() => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = true });
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [], TimeSpan.Zero));
        var left = bench.Reopen(preferences: new RefusingChoices { Failure = new EngineException("raison d'essai") });
        left.LanguageChoice = left.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        await Until(() => bench.LanguageSwitches.Count > 0);
        Assert.Contains("raison d'essai", left.StatusText, StringComparison.Ordinal);

        var model = bench.Reopen();
        var audit = model.RunAuditAsync(forLanguage: true);
        model.SayRefusedLanguageOf(left);
        await audit;

        Assert.StartsWith("Audit terminé", model.StatusText, StringComparison.Ordinal);
        Assert.EndsWith(NotSaved + ".", model.StatusText, StringComparison.Ordinal);
    });

    /// <summary>Un choix refusé se lit après la phrase permanente du bandeau, sans la remplacer ; un choix enregistré la laisse seule.</summary>
    [Fact]
    public void A_refused_choice_never_hides_the_standing_sentence() => WithoutReminder(async () =>
    {
        const string reason = "Aucune correction sur ce PC.";
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = false });
        using var bench = new TestBench();
        bench.Snapshot = bench.Snapshot with { Hardware = new Maus.Core.Hardware.HardwareProfile { FormFactor = Maus.Core.Hardware.FormFactor.Desktop, IsManaged = true }, BlockingReason = reason };
        var choices = new RefusingChoices();
        var model = bench.Reopen(preferences: choices);
        var home = model.SimpleHome;
        await home.StartTest!();
        Assert.Equal(reason, home.Notice);

        model.WeeklyNotificationChoice = model.WeeklyNotificationOptions.First(o => o.Value != choices.Load().WeeklyNotification);
        await Until(() => home.Notice != reason);
        Assert.StartsWith(reason + Environment.NewLine + NotSaved, home.Notice, StringComparison.Ordinal);

        choices.Refuses = false;
        model.WeeklyNotificationChoice = model.WeeklyNotificationOptions.First(o => o.Value != choices.Load().WeeklyNotification);
        await Until(() => home.Notice == reason);
        Assert.Equal(reason, home.Notice);
    });

    [Fact]
    public void A_language_change_that_fails_is_said_on_the_simple_home() => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = false });
        using var bench = new TestBench();
        var model = bench.Reopen(switchLanguage: _ => throw new InvalidOperationException("essai"));
        model.LanguageChoice = model.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        await Until(() => model.SimpleHome.HasNotice);

        Assert.StartsWith("La langue n'a pas pu être changée", model.SimpleHome.Notice, StringComparison.Ordinal);
        Assert.StartsWith("La langue n'a pas pu être changée", model.StatusText, StringComparison.Ordinal);
    });

    /// <summary>Une erreur imprévue pendant un choix se lit là où la personne regarde : l'accueil simple, et à côté de la liste des Paramètres.</summary>
    [Fact]
    public void An_unexpected_error_on_a_choice_is_said_on_the_simple_home_too() => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = false });
        using var bench = new TestBench();
        var model = bench.Reopen(preferences: new RefusingChoices { Failure = new InvalidOperationException("essai") });
        var home = model.SimpleHome;

        model.GameBarChoice = model.GameBarOptions.First(o => o != model.GameBarChoice);
        await Until(() => home.HasNotice);
        Assert.StartsWith("Votre choix n'a pas pu être appliqué", home.Notice, StringComparison.Ordinal);
        Assert.Null(model.GameBarChoice.Value);

        model.WeeklyNotificationChoice = model.WeeklyNotificationOptions.First(o => o != model.WeeklyNotificationChoice);
        await Until(() => model.HasScheduleResult);
        Assert.StartsWith("Votre choix n'a pas pu être enregistré ou relu", model.ScheduleResult, StringComparison.Ordinal);
        Assert.Equal(model.ScheduleResult, home.Notice);
        Assert.Equal(model.ScheduleResult, model.StatusText);
    });

    /// <summary>La réponse à la question du portable n'a pas été enregistrée : la liste ne la montre pas comme faite, et le refus se dit une fois.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_laptop_answer_that_could_not_be_saved_is_not_shown_as_chosen(bool technician) => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = technician });
        using var bench = new TestBench();
        bench.Snapshot = bench.Snapshot with { Hardware = new Maus.Core.Hardware.HardwareProfile { FormFactor = Maus.Core.Hardware.FormFactor.Laptop } };
        var choices = new RefusingChoices();
        var model = bench.Reopen(preferences: choices, laptopChoice: LaptopPowerChoice.Battery);
        var home = model.SimpleHome;

        Assert.True(await model.RunAuditAsync());

        Assert.Equal(LaptopPowerChoice.NotChosen, model.LaptopChoice.Value);
        Assert.StartsWith("Audit terminé", model.StatusText, StringComparison.Ordinal);
        if (technician)
        {
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(model.StatusText, NotSaved));
        }
        else
        {
            Assert.StartsWith(NotSaved, home.Notice, StringComparison.Ordinal);
        }

        choices.Refuses = false;
        var next = bench.Reopen(preferences: choices, laptopChoice: LaptopPowerChoice.Battery);
        Assert.True(await next.RunAuditAsync());
        Assert.Equal(LaptopPowerChoice.Battery, next.LaptopChoice.Value);
        Assert.Equal(LaptopPowerChoice.Battery, choices.Load().LaptopPower);
    });

    /// <summary>« Plus tard » vaut pour cette ouverture de MAUS : la fenêtre recréée dans une autre langue ne repose pas la question du portable.</summary>
    [Fact]
    public void The_laptop_question_is_not_asked_again_after_a_change_of_language() => WithoutReminder(async () =>
    {
        using var bench = new TestBench();
        bench.Snapshot = bench.Snapshot with { Hardware = new Maus.Core.Hardware.HardwareProfile { FormFactor = Maus.Core.Hardware.FormFactor.Laptop } };
        await bench.ViewModel.RunAuditAsync();
        Assert.Equal(1, bench.LaptopQuestions);

        var next = bench.Reopen(laptopChoice: LaptopPowerChoice.Battery);
        next.KeepMoreToolsOf(bench.ViewModel);
        await next.RunAuditAsync();
        Assert.Equal(LaptopPowerChoice.NotChosen, next.LaptopChoice.Value);

        // MAUS rouvert : la question revient.
        var reopened = bench.Reopen(laptopChoice: LaptopPowerChoice.Battery);
        await reopened.RunAuditAsync();
        Assert.Equal(LaptopPowerChoice.Battery, reopened.LaptopChoice.Value);
    });

    /// <summary>Ryzen X3D à deux groupes de cœurs : le Module 5 ne recommande aucun mode sur secteur ; ni la question, ni la liste ne disent le contraire.</summary>
    [Theory]
    [InlineData("AMD Ryzen 9 9955HX3D 16-Core Processor", true)]
    [InlineData("AMD Ryzen 7 9800X3D 8-Core Processor", false)]
    [InlineData("Processeur d'essai", false)]
    public void The_laptop_choice_recommends_only_what_the_audit_recommends(string cpu, bool withoutAdvice) => WithoutReminder(async () =>
    {
        using var bench = new TestBench();
        bench.Snapshot = bench.Snapshot with
        {
            IsElevated = true,
            Hardware = new Maus.Core.Hardware.HardwareProfile { FormFactor = Maus.Core.Hardware.FormFactor.Laptop, Cpu = Maus.Core.Hardware.CpuInfo.Unknown with { Name = cpu } },
        };
        var model = bench.ViewModel;

        Assert.True(await model.RunAuditAsync());

        Assert.Equal((1, withoutAdvice), (bench.LaptopQuestions, bench.LaptopQuestionWithoutAdvice));
        Assert.Equal(4, model.LaptopOptions.Count);
        Assert.Equal(!withoutAdvice, model.LaptopOptions.Any(o => o.Label.Contains("recommandé", StringComparison.Ordinal) || o.Label.Contains("proposition", StringComparison.Ordinal)));
        Assert.Contains(model.LaptopChoice, model.LaptopOptions);
        Assert.Equal(LaptopPowerChoice.NotChosen, model.LaptopChoice.Value);
    });

    /// <summary>Une erreur imprévue sur la réponse du portable, à l'enregistrement ou juste après : l'audit reste dit terminé, et la liste montre ce qui est gardé.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void An_unexpected_error_on_the_laptop_answer_never_says_that_the_audit_failed(bool technician, bool saved) => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = technician });
        using var bench = new TestBench();
        bench.Snapshot = bench.Snapshot with { Hardware = new Maus.Core.Hardware.HardwareProfile { FormFactor = Maus.Core.Hardware.FormFactor.Laptop } };
        bench.Fake.Answers["RunModuleAsync"] = _ => throw new InvalidOperationException("moteur arrêté");
        var choices = new RefusingChoices { Refuses = !saved, Failure = new InvalidOperationException("essai") };
        var model = bench.Reopen(preferences: choices, laptopChoice: LaptopPowerChoice.Battery);
        var home = model.SimpleHome;

        Assert.True(await model.RunAuditAsync());

        const string refused = "Votre choix n'a pas pu être appliqué";
        Assert.Equal(saved ? LaptopPowerChoice.Battery : LaptopPowerChoice.NotChosen, choices.Load().LaptopPower);
        Assert.Equal(choices.Load().LaptopPower, model.LaptopChoice.Value);
        Assert.StartsWith("Audit terminé", model.StatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("L'audit a échoué", model.StatusText, StringComparison.Ordinal);
        Assert.Contains(refused, technician ? model.StatusText : home.Notice, StringComparison.Ordinal);
    });

    /// <summary>Fichier des choix illisible : le message dit que le choix vaut jusqu'à la fermeture, et les listes le montrent, au prochain audit aussi.</summary>
    [Fact]
    public void A_choice_kept_until_maus_closes_stays_shown() => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = false });
        using var bench = new TestBench();
        bench.Snapshot = bench.Snapshot with { Hardware = new Maus.Core.Hardware.HardwareProfile { FormFactor = Maus.Core.Hardware.FormFactor.Laptop } };
        var model = bench.Reopen(preferences: new RefusingChoices { KeepsInMemory = true }, laptopChoice: LaptopPowerChoice.Battery);
        var home = model.SimpleHome;

        Assert.True(await model.RunAuditAsync());
        Assert.StartsWith(NotSaved, home.Notice, StringComparison.Ordinal);
        Assert.Equal(LaptopPowerChoice.Battery, model.LaptopChoice.Value);

        Assert.True(await model.RunAuditAsync());
        Assert.Null(home.Notice);
        Assert.Equal(LaptopPowerChoice.Battery, model.LaptopChoice.Value);

        model.GameBarChoice = model.GameBarOptions.First(o => o.Value == 2);
        await Until(() => home.HasNotice);
        await Task.Delay(50);
        Assert.StartsWith(NotSaved, home.Notice, StringComparison.Ordinal);
        Assert.Equal(2, model.GameBarChoice.Value);
    });

    /// <summary>Le refus se lit avec l'avis du journal, sans le cacher, et s'en va quand le choix est enregistré.</summary>
    [Fact]
    public void A_choice_that_could_not_be_saved_is_said_on_the_simple_home_until_one_is_saved() => WithoutReminder(async () =>
    {
        Maus.App.Appearance.AppearanceManager.Apply(Maus.App.Appearance.AppearanceManager.Current with { TechnicianMode = false });
        using var bench = new TestBench();
        bench.Sessions.Add(With("coupée", DateTimeOffset.Now.AddDays(-1), EntryState.Pending));
        var choices = new RefusingChoices();
        var model = bench.Reopen(preferences: choices);
        var home = model.SimpleHome;
        await home.StartTest!();
        var alert = model.JournalAlert;
        Assert.NotNull(alert);
        Assert.Equal(alert, home.Notice);

        model.WeeklyNotificationChoice = model.WeeklyNotificationOptions.First(o => o.Value != choices.Load().WeeklyNotification);
        await Until(() => home.Notice != alert);
        Assert.StartsWith(alert + Environment.NewLine + NotSaved, home.Notice, StringComparison.Ordinal);

        choices.Refuses = false;
        model.WeeklyNotificationChoice = model.WeeklyNotificationOptions.First(o => o.Value != choices.Load().WeeklyNotification);
        await Until(() => home.Notice == alert);
        Assert.Equal(alert, home.Notice);
    });

    [Fact]
    public void The_language_waits_for_the_end_of_a_session_recording() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => new TaskCompletionSource<SensorReading>().Task;
        Assert.False(bench.ViewModel.IsBusyForLanguageChange);

        bench.ViewModel.Workshop.StartSessionCommand.Execute(null);
        for (var i = 0; i < 200 && !bench.ViewModel.Workshop.IsRecording; i++)
        {
            await Task.Delay(10);
        }

        Assert.True(bench.ViewModel.IsBusyForLanguageChange);

        bench.ViewModel.Workshop.StopSessionCommand.Execute(null);
        Assert.False(bench.ViewModel.IsBusyForLanguageChange);
    });

    /// <summary>Relevé demandé, mais PresentMon démarre encore : le relevé partirait dans une fenêtre déjà fermée.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_language_waits_while_a_recording_gets_ready(bool closed) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => new TaskCompletionSource<SensorReading>().Task;
        bench.Fake.Answers["ReadFramesAsync"] = _ => new FrameReading(null, true);
        bench.Fake.Answers["StopFramesAsync"] = _ => Task.FromResult<Maus.Core.Workshop.FrameSummary?>(null);
        var started = new TaskCompletionSource<bool>();
        bench.Fake.Answers["StartFramesAsync"] = _ => started.Task;
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ => Task.FromResult(new ElevatedEngineSession(bench.Engine, () => false)));
        EngineHost.Current = onDemand;
        await onDemand.EnsureElevatedAsync(CancellationToken.None);
        var workshop = bench.ViewModel.Workshop;

        workshop.StartSessionCommand.Execute(null);
        await Until(() => bench.Fake.Calls.Contains("StartFramesAsync"));
        Assert.False(workshop.IsRecording);
        Assert.True(bench.ViewModel.IsBusyForLanguageChange);
        Assert.Contains("vous n'aurez pas son bilan", Assert.Single(bench.ViewModel.ClosingQuestions(windowsIsEnding: false)), StringComparison.Ordinal);
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: true));

        if (closed)
        {
            // Fermée quand même : le relevé ne commence pas, et PresentMon est arrêté.
            workshop.Stop();
            started.SetResult(true);
            await Until(() => bench.Fake.Calls.Contains("StopFramesAsync"));
            Assert.False(workshop.IsRecording);
        }
        else
        {
            started.SetResult(true);
            await Until(() => workshop.IsRecording);
            Assert.True(bench.ViewModel.IsBusyForLanguageChange);
            workshop.StopSessionCommand.Execute(null);
        }

        await Until(() => !bench.ViewModel.IsBusyForLanguageChange);
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: false));
    });

    /// <summary>Relevé arrêté, mais ses images par seconde arrivent encore : le bilan irait dans une fenêtre déjà fermée.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_language_waits_for_the_frames_of_a_stopped_recording(bool fails) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => new TaskCompletionSource<SensorReading>().Task;
        bench.Fake.Answers["ReadFramesAsync"] = _ => new FrameReading(null, true);
        var frames = new TaskCompletionSource<Maus.Core.Workshop.FrameSummary?>();
        bench.Fake.Answers["StopFramesAsync"] = _ => frames.Task;
        var workshop = bench.ViewModel.Workshop;
        workshop.StartSessionCommand.Execute(null);
        await Until(() => workshop.IsRecording);

        // Comme avec toutes les fonctionnalités : ce relevé compte aussi les images.
        workshop.GetType().GetField("_frameCapture", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(workshop, true);
        workshop.StopSessionCommand.Execute(null);
        Assert.False(workshop.IsRecording);
        Assert.True(bench.ViewModel.IsBusyForLanguageChange);
        bench.ViewModel.LanguageChoice = bench.ViewModel.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        await Task.Delay(50);
        Assert.Empty(bench.LanguageSwitches);
        Assert.StartsWith("Attendez la fin", bench.ViewModel.StatusText, StringComparison.Ordinal);

        // Fermer MAUS perdrait ce bilan aussi : la question le dit.
        Assert.Contains("vous n'aurez pas son bilan", Assert.Single(bench.ViewModel.ClosingQuestions(windowsIsEnding: false)), StringComparison.Ordinal);

        // Même après un échec, rien ne reste bloqué.
        if (fails)
        {
            frames.SetException(new TimeoutException("essai"));
        }
        else
        {
            frames.SetResult(null);
        }

        await Until(() => !bench.ViewModel.IsBusyForLanguageChange);
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: false));
        Assert.Equal(!fails, workshop.HasSessionSummary);
    });

    [Fact]
    public void The_language_waits_for_the_end_of_a_battery_measure() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;

        // Une batterie d'essai, débranchée : la vraie n'est pas lue.
        workshop.GetType().GetProperty(nameof(workshop.ReadBattery), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(workshop, new Func<Maus.Core.Workshop.BatteryProbe.State>(() => new(true, true, 80)));
        workshop.StartBatteryCommand.Execute(null);
        await Until(() => workshop.IsBatteryMeasuring);
        Assert.True(bench.ViewModel.IsBusyForLanguageChange);

        // Fermer MAUS perdrait la mesure : la question le dit, sauf si Windows s'arrête.
        Assert.Contains("vous n'aurez pas son bilan", Assert.Single(bench.ViewModel.ClosingQuestions(windowsIsEnding: false)), StringComparison.Ordinal);
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: true));

        workshop.StopBatteryCommand.Execute(null);
        await Until(() => workshop.IsNotBatteryMeasuring);
        Assert.False(bench.ViewModel.IsBusyForLanguageChange);
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: false));
    });

    [Fact]
    public void The_language_waits_for_the_end_of_a_latency_measure() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var measure = new TaskCompletionSource<Maus.Core.Workshop.DriverLatencyResult>();
        bench.Fake.Answers["MeasureLatencyAsync"] = _ => measure.Task;
        var workshop = bench.ViewModel.Workshop;
        workshop.StartLatencyCommand.Execute(null);
        await Until(() => workshop.IsLatencyRunning);

        Assert.True(bench.ViewModel.IsBusyForLanguageChange);
        Assert.Contains("vous n'aurez pas son bilan", Assert.Single(bench.ViewModel.ClosingQuestions(windowsIsEnding: false)), StringComparison.Ordinal);
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: true));

        // Même après un échec, rien ne reste bloqué.
        measure.SetException(new EngineException("mesure impossible"));
        await Until(() => workshop.IsNotLatencyRunning);
        Assert.False(bench.ViewModel.IsBusyForLanguageChange);
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: false));
    });

    /// <summary>Un résultat que la nouvelle fenêtre ne peut pas reprendre : la question vient avant, et « Non » ne change ni la langue ni les choix.</summary>
    [Fact]
    public void The_language_asks_before_erasing_a_result() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        var other = model.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        model.Workshop.ProcessList.Causes.Add(new Maus.App.ViewModels.Workshop.CauseViewModel("Cause d'essai", "Pourquoi", string.Empty, null));
        List<string?> shown = [];
        model.PropertyChanged += (_, e) => shown.Add(e.PropertyName);

        bench.Answer = (_, _) => false;
        model.LanguageChoice = other;
        await Until(() => shown.Contains(nameof(MainViewModel.LanguageChoice)));
        var (title, message) = Assert.Single(bench.Questions);
        Assert.Equal("Changer de langue ?", title);
        Assert.Contains("• le résultat de « Pourquoi mon PC est lent ? »", message, StringComparison.Ordinal);
        Assert.DoesNotContain("relevé", message, StringComparison.Ordinal);
        Assert.Empty(bench.LanguageSwitches);
        Assert.Null(bench.Store.Load().Language);
        Assert.Empty(model.StatusText);

        bench.Answer = (_, _) => true;
        model.LanguageChoice = other;
        await Until(() => bench.LanguageSwitches.Count > 0);
        Assert.Equal([other.Value], bench.LanguageSwitches);
        Assert.Equal(other.Value, bench.Store.Load().Language);

        // Des tests seulement : la nouvelle fenêtre les reprend, rien n'est demandé.
        bench.Questions.Clear();
        var tested = bench.Reopen();
        tested.Workshop.FullCheckLines.Add("Processeur : ligne d'essai");
        tested.LanguageChoice = other;
        await Until(() => bench.LanguageSwitches.Count > 1);
        Assert.Equal(2, bench.LanguageSwitches.Count);
        Assert.Empty(bench.Questions);
    });

    /// <summary>« Démarrer » cliqué, question pas encore posée : la fenêtre qui la posera n'est pas remplacée entre-temps.</summary>
    [Fact]
    public void The_language_waits_while_a_test_gets_ready() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var sample = new TaskCompletionSource<SensorReading>();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => sample.Task;
        var workshop = bench.ViewModel.Workshop;
        workshop.StartCoolingCommand.Execute(null);
        await Until(() => workshop.IsPreparingTest);

        Assert.False(workshop.IsTestRunning);
        Assert.True(bench.ViewModel.IsBusyForLanguageChange);
        bench.ViewModel.LanguageChoice = bench.ViewModel.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        await Task.Delay(50);
        Assert.Empty(bench.LanguageSwitches);
        Assert.StartsWith("Attendez la fin", bench.ViewModel.StatusText, StringComparison.Ordinal);

        // Rien n'est encore commencé : MAUS peut se fermer sans question. Et même après un échec, rien ne reste bloqué.
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: false));
        sample.SetException(new EngineException("mesure impossible"));
        await Until(() => !workshop.IsPreparingTest);
        Assert.False(bench.ViewModel.IsBusyForLanguageChange);
        Assert.Empty(bench.Questions);
    });

    [Fact]
    public void The_language_waits_while_the_simple_home_opens_the_rights() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        var rights = new TaskCompletionSource<bool>();
        bench.ViewModel.HasRepairRights = () => false;
        bench.ViewModel.OpenRepairRights = () => rights.Task;
        var preparing = bench.ViewModel.SimpleHome.Prepare!(SimpleFamily.Optimize);

        bench.ViewModel.LanguageChoice = bench.ViewModel.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        await Task.Delay(50);
        Assert.Empty(bench.LanguageSwitches);
        Assert.StartsWith("Attendez la fin", bench.ViewModel.StatusText, StringComparison.Ordinal);

        rights.SetResult(false);
        await preparing;
        Assert.False(bench.ViewModel.IsBusyForLanguageChange);
    });

    [Fact]
    public void The_language_does_not_change_while_a_restore_point_is_created() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["CreateRestorePointAsync"] = _ => new TaskCompletionSource<Maus.Core.Fixes.RestorePointOutcome>().Task;
        bench.ViewModel.CreateManualRestorePointCommand.Execute(null);
        Assert.True(bench.ViewModel.IsCreatingRestorePoint);

        bench.ViewModel.LanguageChoice = bench.ViewModel.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        await Task.Delay(50);

        Assert.Empty(bench.LanguageSwitches);
        Assert.Contains("Attendez la fin", bench.ViewModel.StatusText, StringComparison.Ordinal);
    });

    /// <summary>Le point existe : une liste qui ne se relit pas ensuite n'efface pas cette réponse.</summary>
    [Fact]
    public void A_restore_point_created_is_said_even_when_the_list_cannot_be_read_again() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["CreateRestorePointAsync"] = _ => new RestorePointOutcome(RestorePointStatus.Created, null, "Point de restauration créé et vérifié.");
        bench.Fake.Answers["ReadRestorePointsAsync"] = _ => new EngineException("lecture impossible");

        bench.ViewModel.CreateManualRestorePointCommand.Execute(null);
        await Until(() => bench.ViewModel.RestorePointsText.Contains("lecture impossible", StringComparison.Ordinal));

        Assert.StartsWith("Point de restauration créé et vérifié.", bench.ViewModel.RestorePointsText, StringComparison.Ordinal);
        Assert.Contains("La liste des points de restauration n'a pas pu être relue", bench.ViewModel.RestorePointsText, StringComparison.Ordinal);
        Assert.False(bench.ViewModel.IsCreatingRestorePoint);
    });

    /// <summary>L'espace lu est celui de toutes les copies de Windows : il peut être occupé sans un seul point de restauration.</summary>
    [Theory]
    [InlineData(20L << 30)]
    [InlineData(null)]
    public void The_space_shown_is_the_one_of_every_copy_made_by_windows(long? max) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["ReadRestorePointsAsync"] = _ => new RestorePointsReading(ProtectionState.Enabled, [], 5L << 30, max);

        bench.ViewModel.ShowRestorePointsCommand.Execute(null);
        await Until(() => bench.ViewModel.RestorePointsText.Contains("Aucun point de restauration.", StringComparison.Ordinal));

        var text = TestBench.Shown(bench.ViewModel.RestorePointsText);
        Assert.Contains(TestBench.Shown("Espace utilisé par les copies de Windows (points de restauration et restauration de tout le PC), tous disques : "), text, StringComparison.Ordinal);
        Assert.DoesNotContain("réservés", text, StringComparison.Ordinal);
        Assert.Equal(max is not null, text.Contains(TestBench.Shown("Go au plus."), StringComparison.Ordinal));
        Assert.Equal(max is not null, text.Contains("efface les copies les plus anciennes", StringComparison.Ordinal));
    });

    [Fact]
    public void The_home_card_says_the_fixes_can_be_undone_unless_stated_otherwise() => UiThread.Run(async () =>
    {
        const string Undoable = "Annulables, sauf mention contraire, avec un point de restauration vérifié";
        using var bench = Audited(TestBench.Change("M06.a"));
        bench.Fake.Answers["ApplyAsync"] = _ => Task.FromResult(new ApplyResult(null, [new ChangeOutcome("M06.a", "a", ChangeStatus.Applied, "fait")], null));
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.SelectedTab = MainViewModel.TabFindings;

        Assert.Equal(3, bench.ViewModel.JourneyStep);
        Assert.StartsWith(Undoable, bench.ViewModel.NextStepText, StringComparison.Ordinal);

        // Le parcours fini, tant qu'une correction reste proposée.
        await bench.ViewModel.ApplyAsync();
        Assert.Equal(0, bench.ViewModel.JourneyStep);
        Assert.NotEmpty(bench.ViewModel.Changes);
        Assert.StartsWith(Undoable, bench.ViewModel.NextStepText, StringComparison.Ordinal);
    });

    // ---------- fermeture de MAUS

    [Fact]
    public void Closing_during_fixes_says_what_is_finished_and_what_is_not_then_that_only_the_check_is_left() => UiThread.Run(async () =>
    {
        using var bench = Audited(TestBench.Change("M06.a"));
        await bench.ViewModel.RunAuditAsync();
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: false));
        var writing = new TaskCompletionSource<ApplyResult>();
        var audit = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["ApplyAsync"] = _ => writing.Task;
        bench.Fake.Answers["RunAuditAsync"] = _ => audit.Task;

        var apply = bench.ViewModel.ApplyAsync();
        Assert.True(bench.ViewModel.IsApplying);
        var question = Assert.Single(bench.ViewModel.ClosingQuestions(windowsIsEnding: false));
        Assert.Contains("les suivantes ne seront peut-être pas faites", question, StringComparison.Ordinal);
        Assert.Contains("restera annulable dans l'Historique au prochain lancement, sauf mention contraire", question, StringComparison.Ordinal);
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: true));

        writing.SetResult(new ApplyResult(null, [new ChangeOutcome("M06.a", "a", ChangeStatus.Applied, "fait")], null));
        for (var i = 0; i < 200 && !bench.ViewModel.IsRunning; i++)
        {
            await Task.Delay(10);
        }

        Assert.StartsWith("MAUS a fini d'écrire", Assert.Single(bench.ViewModel.ClosingQuestions(windowsIsEnding: false)), StringComparison.Ordinal);

        audit.SetResult(new AuditRun(bench.Snapshot, [.. bench.Results]));
        await apply;
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: false));
    });

    [Fact]
    public void Closing_during_an_undo_never_speaks_of_fixes_left_undone() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(Session("hier", DateTimeOffset.Now.AddDays(-1)));
        await bench.ViewModel.RunAuditAsync();
        var undo = new TaskCompletionSource<RevertResult>();
        var audit = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["RevertAsync"] = _ => undo.Task;
        bench.Fake.Answers["RunAuditAsync"] = _ => audit.Task;

        var revert = bench.ViewModel.RevertEverythingAsync();
        Assert.StartsWith("Une annulation est en cours.", Assert.Single(bench.ViewModel.ClosingQuestions(windowsIsEnding: false)), StringComparison.Ordinal);

        undo.SetResult(new RevertResult(null, []));
        for (var i = 0; i < 200 && !bench.ViewModel.IsRunning; i++)
        {
            await Task.Delay(10);
        }

        Assert.StartsWith("MAUS a fini d'écrire", Assert.Single(bench.ViewModel.ClosingQuestions(windowsIsEnding: false)), StringComparison.Ordinal);

        audit.SetResult(new AuditRun(bench.Snapshot, []));
        await revert;
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: false));
    });

    [Fact]
    public void Closing_during_a_recording_asks_first_except_when_windows_stops() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;
        workshop.StartSessionCommand.Execute(null);
        for (var i = 0; i < 200 && !workshop.IsRecording; i++)
        {
            await Task.Delay(10);
        }

        try
        {
            Assert.True(workshop.IsRecording);
            Assert.Contains("vous n'aurez pas son bilan", Assert.Single(bench.ViewModel.ClosingQuestions(windowsIsEnding: false)), StringComparison.Ordinal);
            Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: true));
        }
        finally
        {
            workshop.StopSessionCommand.Execute(null);
            workshop.Stop();
        }

        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: false));
    });

    [Fact]
    public void Closing_during_a_benchmark_says_that_it_goes_on_and_the_language_waits() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var running = new TaskCompletionSource<Maus.Core.Workshop.Benchmark.BenchmarkOutcome>();
        bench.Fake.Answers["RunBenchmarkAsync"] = _ => running.Task;
        var workshop = bench.ViewModel.Workshop;
        workshop.StartBenchmarkCommand.Execute(null);
        await Until(() => bench.Fake.Calls.Contains("RunBenchmarkAsync"));

        Assert.True(workshop.IsBenchmarkRunning);
        Assert.True(bench.ViewModel.IsBusyForLanguageChange);
        var question = Assert.Single(bench.ViewModel.ClosingQuestions(windowsIsEnding: false));
        Assert.StartsWith("Un benchmark est en cours.", question, StringComparison.Ordinal);
        Assert.Contains("appuyez sur Échap dans sa fenêtre", question, StringComparison.Ordinal);
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: true));

        running.SetException(new EngineException("essai."));
        await Until(() => workshop.IsNotBenchmarkRunning);
        Assert.False(bench.ViewModel.IsBusyForLanguageChange);
        Assert.Empty(bench.ViewModel.ClosingQuestions(windowsIsEnding: false));
    });

    [Fact]
    public void The_monitor_window_asks_only_for_a_recording_started_by_hand() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        using var monitor = new Maus.App.ViewModels.Workshop.MonitorViewModel(bench.ViewModel.Workshop);
        Assert.False(monitor.IsRecordingByHand);

        monitor.StartRecordingCommand.Execute(null);

        Assert.True(monitor.IsRecordingByHand);
        bench.ViewModel.Workshop.Stop();
        return Task.CompletedTask;
    });

    [Fact]
    public void A_refused_window_change_puts_the_previous_language_back_in_the_choices() => UiThread.Run(async () =>
    {
        using var bench = new TestBench { RefuseWindowChange = true };
        bench.Store.Update(p => p with { Language = "fr" });
        var other = bench.ViewModel.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);

        bench.ViewModel.LanguageChoice = other;
        for (var i = 0; i < 200 && !(bench.ViewModel.StatusText ?? string.Empty).Contains("Attendez la fin", StringComparison.Ordinal); i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal([other.Value], bench.LanguageSwitches);
        Assert.Contains("Attendez la fin", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Equal("fr", bench.Store.Load().Language);
    });
}
