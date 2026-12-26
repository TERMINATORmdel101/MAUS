using Maus.App.Appearance;
using Maus.App.ViewModels;
using Maus.App.ViewModels.Workshop;
using Maus.App.Views;
using Maus.Core;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Follow;
using Maus.Core.Simple;

namespace Maus.App.Tests;

/// <summary>
/// « Redémarrer le PC » : une seule question avant, un refus tant qu'un travail tourne, et la réponse dite là où est le bouton. Rien ne
/// redémarre ici : le banc d'essai note la demande faite à Windows.
/// </summary>
public sealed class RestartPcTests
{
    private const string Busy = "Attendez la fin de l'opération en cours pour redémarrer le PC.";

    /// <summary>Un travail que le redémarrage couperait.</summary>
    public enum Work
    {
        Audit,
        Fixes,
        Undo,
        Measure,

        /// <summary>« Réparer les fichiers de Windows », ou un autre outil.</summary>
        Repair,
    }

    public static TheoryData<Work, bool> WorksOnBothPages
    {
        get
        {
            var data = new TheoryData<Work, bool>();
            foreach (var work in Enum.GetValues<Work>())
            {
                data.Add(work, true);
                data.Add(work, false);
            }

            return data;
        }
    }

    /// <summary>Un PC testé, un redémarrage attendu, et la page d'où l'on clique : l'accueil simple, ou Corrections.</summary>
    private static void OnPage(bool simple, Func<TestBench, Task> test) => UiThread.Run(async () =>
    {
        // Le rappel vient des préférences d'affichage, communes à tous les essais.
        var before = AppearanceManager.Current;
        AppearanceManager.Apply(before with { TechnicianMode = false, RestartPendingSince = DateTimeOffset.Now });
        try
        {
            using var bench = new TestBench();
            bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
            bench.Plan.Add(TestBench.Change("M06.a"));
            bench.Sessions.Add(new JournalSession
            {
                Id = "s",
                CreatedAt = DateTimeOffset.Now,
                Entries = [new JournalEntry { ChangeId = "M06.c", ModuleId = "M06", ChangeTitle = "Corriger M06.c", Key = TestBench.Key("M06.c"), State = EntryState.Applied, Effect = ChangeEffect.Restart }],
            });
            await bench.ViewModel.RunAuditAsync();
            Assert.Equal(SimpleStep.Results, bench.ViewModel.SimpleHome.Step);
            bench.ViewModel.SelectedTab = simple ? MainViewModel.TabHome : MainViewModel.TabFixes;
            await test(bench);
        }
        finally
        {
            AppearanceManager.Apply(before);
        }
    });

    private static async Task ClickAsync(TestBench bench, bool simple)
    {
        var command = simple ? bench.ViewModel.SimpleHome.RestartPcCommand : bench.ViewModel.RestartPcCommand;
        command.Execute(null);
        await Until(() => command.CanExecute(null));
    }

    /// <summary>Ce que montre la page où est le bouton : le bandeau de l'accueil simple, ou le compte rendu.</summary>
    private static string Said(TestBench bench, bool simple) => (simple ? bench.ViewModel.SimpleHome.Notice : bench.ViewModel.FixReport) ?? string.Empty;

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    /// <summary>Commence ce travail et le laisse en cours ; la réponse le finit.</summary>
    private static Func<Task> Start(TestBench bench, Work work)
    {
        var model = bench.ViewModel;
        switch (work)
        {
            case Work.Audit:
                return Hold("RunAuditAsync", new AuditRun(bench.Snapshot, [.. bench.Results]), () => model.RunAuditAsync());
            case Work.Fixes:
                return Hold("ApplyAsync", new ApplyResult(null, [], null), () => model.ApplyAsync());
            case Work.Undo:
                return Hold("RevertAsync", new RevertResult(null, []), () => model.RevertEverythingAsync());
            case Work.Measure:
                var running = typeof(WorkshopViewModel).GetProperty(nameof(WorkshopViewModel.IsLatencyRunning))!;
                running.SetValue(model.Workshop, true);
                return () =>
                {
                    running.SetValue(model.Workshop, false);
                    return Task.CompletedTask;
                };
            default:
                var repaired = new TaskCompletionSource<ToolOutcome>();
                var tool = ToolWindow.RunAsync("Réparation de Windows", _ => repaired.Task);
                return () =>
                {
                    repaired.SetResult(new ToolOutcome(true));
                    return tool;
                };
        }

        Func<Task> Hold<T>(string operation, T answer, Func<Task> start)
        {
            var held = new TaskCompletionSource<T>();
            bench.Fake.Answers[operation] = _ => held.Task;
            var started = start();
            return () =>
            {
                held.SetResult(answer);
                return started;
            };
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_refused_question_restarts_nothing(bool simple) => OnPage(simple, async bench =>
    {
        var before = Said(bench, simple);
        bench.Answer = (_, _) => false;

        await ClickAsync(bench, simple);

        var (title, message) = Assert.Single(bench.Questions);
        Assert.Equal("Redémarrer le PC ?", title);
        Assert.StartsWith("Enregistrez d'abord vos documents : Windows va fermer tous les programmes ouverts", message, StringComparison.Ordinal);
        Assert.Contains("Si un programme a un travail non enregistré, Windows peut vous demander quoi en faire.", message, StringComparison.Ordinal);
        Assert.Empty(bench.PcRestarts);
        Assert.Equal(before, Said(bench, simple));
    });

    /// <summary>Une seule demande, qui ne force rien. Le rappel et le bouton restent jusqu'au vrai redémarrage : un programme peut encore le retenir.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_accepted_question_asks_windows_once_and_says_it(bool simple) => OnPage(simple, async bench =>
    {
        await ClickAsync(bench, simple);

        Assert.Single(bench.Questions);
        Assert.Equal(["/r /t 0"], bench.PcRestarts);
        Assert.Equal(TestBench.Shown("Redémarrage demandé : Windows ferme les programmes, puis redémarre le PC."), Said(bench, simple));
        Assert.True(bench.ViewModel.HasRestartPending);
        Assert.True(bench.ViewModel.SimpleHome.MustRestartPc);
        Assert.DoesNotContain("RunToolAsync", bench.Fake.Calls);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_refusal_of_windows_is_said_with_its_words_and_the_way_to_do_it(bool simple) => OnPage(simple, async bench =>
    {
        bench.PcRestartRefusal = "Accès refusé.(5)";

        await ClickAsync(bench, simple);

        Assert.StartsWith(TestBench.Shown("Le PC n'a pas pu être redémarré : Accès refusé.(5)"), Said(bench, simple), StringComparison.Ordinal);
        Assert.Contains("Démarrer > Marche/Arrêt > Redémarrer", Said(bench, simple), StringComparison.Ordinal);
        Assert.True(bench.ViewModel.HasRestartPending);
    });

    /// <summary>Audit, correction, annulation, mesure ou réparation en cours : ni question ni redémarrage. La phrase part avec le travail.</summary>
    [Theory]
    [MemberData(nameof(WorksOnBothPages))]
    public void A_work_in_progress_refuses(Work work, bool simple) => OnPage(simple, async bench =>
    {
        var finish = Start(bench, work);
        Assert.True(bench.ViewModel.IsBusyForLanguageChange);
        bench.Questions.Clear();

        await ClickAsync(bench, simple);
        await ClickAsync(bench, simple);

        Assert.StartsWith(Busy, Said(bench, simple), StringComparison.Ordinal);
        Assert.Equal(2, Said(bench, simple).Split(Busy).Length);
        Assert.Empty(bench.Questions);
        Assert.Empty(bench.PcRestarts);

        await finish();
        await Until(() => !Said(bench, simple).Contains(Busy, StringComparison.Ordinal));
        await ClickAsync(bench, simple);
        Assert.Single(bench.PcRestarts);
    });

    /// <summary>La fenêtre continue son travail derrière une question : un audit commencé pendant qu'elle est ouverte refuse aussi.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_work_started_behind_the_question_refuses_too(bool simple) => OnPage(simple, async bench =>
    {
        Func<Task>? finish = null;
        bench.Answer = (_, _) =>
        {
            finish = Start(bench, Work.Audit);
            return true;
        };

        await ClickAsync(bench, simple);

        Assert.Single(bench.Questions);
        Assert.Empty(bench.PcRestarts);
        Assert.StartsWith(Busy, Said(bench, simple), StringComparison.Ordinal);
        await finish!();
    });

    /// <summary>« Attendez… » pour annuler puis pour redémarrer : chacune une seule fois, et le compte rendu d'avant reste dessous.</summary>
    [Fact]
    public void Two_waiting_sentences_are_each_said_once() => OnPage(simple: false, async bench =>
    {
        await ClickAsync(bench, simple: false);
        var report = bench.ViewModel.FixReport;
        var finish = Start(bench, Work.Audit);

        await bench.ViewModel.RevertEverythingAsync();
        var waiting = bench.ViewModel.FixReport;
        Assert.StartsWith("Audit en cours", waiting, StringComparison.Ordinal);
        Assert.EndsWith(Environment.NewLine + Environment.NewLine + report, waiting, StringComparison.Ordinal);
        await ClickAsync(bench, simple: false);
        await ClickAsync(bench, simple: false);

        Assert.Equal(Busy + Environment.NewLine + Environment.NewLine + waiting, bench.ViewModel.FixReport);
        await finish();
        Assert.Equal(report, bench.ViewModel.FixReport);
        Assert.Single(bench.PcRestarts);
    });

    /// <summary>Une réparation de Windows dure ; des corrections faites pendant ce temps récrivent le compte rendu : le refus s'y lit encore, jusqu'à la vraie fin.</summary>
    [Fact]
    public void The_refusal_stays_until_nothing_is_left_running() => OnPage(simple: false, async bench =>
    {
        var model = bench.ViewModel;
        var repaired = Start(bench, Work.Repair);
        await ClickAsync(bench, simple: false);
        Assert.StartsWith(Busy, model.FixReport, StringComparison.Ordinal);

        bench.Fake.Answers["ApplyAsync"] = _ => new ApplyResult(null, [], null);
        await model.ApplyAsync();
        Assert.StartsWith(Busy + Environment.NewLine + Environment.NewLine, model.FixReport, StringComparison.Ordinal);
        var report = model.FixReport[(Busy.Length + (2 * Environment.NewLine.Length))..];
        Assert.DoesNotContain(Busy, report, StringComparison.Ordinal);

        await repaired();
        await Until(() => !model.FixReport.Contains(Busy, StringComparison.Ordinal));
        Assert.Equal(report, model.FixReport);
        Assert.Empty(bench.PcRestarts);
    });

    /// <summary>winget travaille dans sa fenêtre et MAUS ne sait pas s'il a fini : la question le dit, sans refuser. Rien si aucune ne s'est ouverte.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void The_question_warns_about_software_updates_started_by_maus(bool? opened, bool warned) => OnPage(simple: false, async bench =>
    {
        if (opened is { } ran)
        {
            bench.SoftwareList = () => new(true, [new("Logiciel A", "A.A", "1", "2")]);
            bench.PickSoftware = all => all;
            bench.ViewModel.StartSoftwareUpdates = chosen => (new ToolOutcome(ran), chosen.Count);
            bench.ViewModel.UpdateSoftwareCommand.Execute(null);
            await Until(() => bench.ViewModel.UpdateSoftwareCommand.CanExecute(null));
        }

        await ClickAsync(bench, simple: false);

        var message = Assert.Single(bench.Questions).Message;
        Assert.Equal(warned, message.Contains("une mise à jour de logiciels lancée par MAUS est peut-être encore en cours dans sa fenêtre de commande. Attendez qu'elle ait fini.", StringComparison.Ordinal));
        Assert.Single(bench.PcRestarts);
    });

    private static async Task RepairAsync(TestBench bench, bool ran = true)
    {
        bench.Fake.Answers["RunToolAsync"] = _ => new ToolOutcome(ran, "SFC : fini.");
        bench.ViewModel.RepairWindowsCommand.Execute(null);
        await Until(() => bench.ViewModel.RepairWindowsCommand.CanExecute(null));
    }

    /// <summary>Un redémarrage simple n'installe pas toujours les mises à jour qui attendent : la question dit comment faire les deux, et rien sinon.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void The_question_says_when_windows_update_waits_too(bool waits, bool simple) => OnPage(simple, async bench =>
    {
        bench.UpdatesPending = waits;
        bench.Answer = (_, _) => false;

        await ClickAsync(bench, simple);

        var message = Assert.Single(bench.Questions).Message;
        Assert.Equal(waits, message.Contains("À savoir : Windows Update attend aussi un redémarrage.", StringComparison.Ordinal));
        Assert.Equal(waits, message.Contains("« Mettre à jour et redémarrer »", StringComparison.Ordinal));
        Assert.Empty(bench.PcRestarts);
    });

    /// <summary>« Réparer les fichiers de Windows » finit par un redémarrage : le bouton et le rappel suivent, seulement si les outils ont travaillé.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void A_repair_of_windows_offers_the_button_once_done(bool accepted, bool ran, bool offered) => UiThread.Run(async () =>
    {
        var before = AppearanceManager.Current;
        AppearanceManager.Apply(before with { TechnicianMode = false, RestartPendingSince = null });
        try
        {
            using var bench = new TestBench { Answer = (_, _) => accepted };
            var home = bench.ViewModel.SimpleHome;

            await RepairAsync(bench, ran);

            Assert.Equal("Réparer les fichiers de Windows ?", Assert.Single(bench.Questions).Title);
            Assert.Equal(offered, bench.ViewModel.HasRestartPending);
            Assert.Equal(offered, home.MustRestartPc);
            Assert.Equal(offered, home.RestartNote?.Contains("réparations", StringComparison.Ordinal) == true);
        }
        finally
        {
            AppearanceManager.Apply(before);
        }
    });

    /// <summary>
    /// Le journal ne connaît pas les réparations de Windows : annuler la seule correction qui attendait un redémarrage ne fait pas oublier
    /// celui de la réparation, même si MAUS a été fermé entre-temps. Une réparation d'avant le dernier redémarrage ne retient plus rien.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Undoing_the_last_fix_keeps_the_reminder_of_a_repair_made_since_the_restart(bool since, bool reopened) => OnPage(simple: true, async bench =>
    {
        if (since)
        {
            await RepairAsync(bench);
        }
        else
        {
            new RepairRunStore(bench.RepairsPath).Add(new(DateTimeOffset.Now.AddYears(-1), "SFC : fini."));
        }

        var model = reopened ? bench.Reopen() : bench.ViewModel;
        await Until(() => model.HasLastRepair);
        await model.RunAuditAsync();
        Assert.True(model.HasRestartPending);
        bench.Fake.Answers["RevertAsync"] = _ =>
        {
            var entry = Assert.Single(bench.Sessions[0].Entries);
            (entry.State, entry.RevertedAt) = (EntryState.Reverted, DateTimeOffset.Now);
            return new RevertResult(null, [new RevertOutcome(entry.ChangeId, entry.ChangeTitle, "réglage", RevertStatus.Reverted, "Valeur d'origine remise.", ChangeEffect.Restart, DateTimeOffset.Now)]);
        };

        await model.RevertEverythingAsync();

        Assert.Contains("RevertAsync", bench.Fake.Calls);
        Assert.Equal(since, model.HasRestartPending);
        Assert.Equal(since, model.SimpleHome.MustRestartPc);
    });

    /// <summary>Le bouton suit le redémarrage attendu : ni après une correction immédiate, ni pour fermer sa session, ni pour l'Explorateur.</summary>
    [Theory]
    [InlineData(ChangeEffect.Restart, true)]
    [InlineData(ChangeEffect.SignOut, false)]
    [InlineData(ChangeEffect.ExplorerRestart, false)]
    [InlineData(ChangeEffect.Immediate, false)]
    public void The_button_is_offered_only_while_a_restart_is_due(ChangeEffect effect, bool offered) => UiThread.Run(async () =>
    {
        var before = AppearanceManager.Current;
        AppearanceManager.Apply(before with { TechnicianMode = false, RestartPendingSince = null });
        try
        {
            using var bench = new TestBench();
            bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
            bench.Plan.Add(TestBench.Change("M06.a") with { Effect = effect });
            bench.Fake.Answers["ApplyAsync"] = _ => new ApplyResult(null, [new ChangeOutcome("M06.a", "Corriger M06.a", ChangeStatus.Applied, "fait", effect)], null);
            var home = bench.ViewModel.SimpleHome;
            var told = new List<string?>();
            home.PropertyChanged += (_, e) => told.Add(e.PropertyName);
            await bench.ViewModel.RunAuditAsync();
            Assert.False(home.MustRestartPc);

            await bench.ViewModel.ApplyAsync();

            Assert.Equal(offered, bench.ViewModel.HasRestartPending);
            Assert.Equal(offered, home.MustRestartPc);
            Assert.Equal(offered, told.Contains(nameof(home.MustRestartPc)));
        }
        finally
        {
            AppearanceManager.Apply(before);
        }
    });
}
