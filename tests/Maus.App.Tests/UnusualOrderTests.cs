using Maus.App.Appearance;
using Maus.App.ViewModels;
using Maus.App.Views;
using Maus.Core;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Localization;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using Maus.Core.Simple;

namespace Maus.App.Tests;

/// <summary>
/// Une action demandée pendant une autre : ce qui part au moteur, la réponse montrée, et plus rien de grisé à la fin. Les croisements déjà
/// couverts ailleurs (fermer pendant un relevé, annuler pendant un audit…) ne sont pas refaits ici.
/// </summary>
public sealed class UnusualOrderTests
{
    /// <summary>Le travail en cours pendant que la personne fait autre chose.</summary>
    public enum Work
    {
        Audit,
        Fixes,

        /// <summary>L'audit qui vérifie des corrections.</summary>
        FixesCheck,
        Undo,

        /// <summary>L'audit qui vérifie une annulation.</summary>
        UndoCheck,

        /// <summary>« Réparer les fichiers de Windows ».</summary>
        Repair,

        /// <summary>« C'est fait, vérifiez ».</summary>
        Recheck,
    }

    private const string ByHand = "M06.main";

    private static TestBench Bench()
    {
        var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels",
        [
            TestBench.Finding("M06.a"),
            TestBench.Finding("M06.b"),
            TestBench.Finding(ByHand, FindingStatus.Problem, fixable: false),
        ], TimeSpan.Zero));
        bench.Plan.AddRange([TestBench.Change("M06.a"), TestBench.Change("M06.b")]);
        bench.Sessions.Add(new JournalSession
        {
            Id = "s",
            CreatedAt = DateTimeOffset.Now.AddMinutes(-5),
            Entries = [new JournalEntry { ChangeId = "M06.c", ModuleId = "M06", ChangeTitle = "Corriger M06.c", Key = TestBench.Key("M06.c"), State = EntryState.Applied }],
        });
        bench.Fake.Answers["ApplyAsync"] = args => Applied((IReadOnlyList<string>)args[0]!);
        bench.Fake.Answers["RevertAsync"] = _ => new RevertResult(null, []);
        return bench;
    }

    private static ApplyResult Applied(IEnumerable<string> ids) => new(null, [.. ids.Select(id => new ChangeOutcome(id, id, ChangeStatus.Applied, "fait"))], null);

    private static int Count(TestBench bench, string call) => bench.Fake.Calls.Count(c => c == call);

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    /// <summary>Accueil simple affiché : les préférences d'affichage sont communes à tous les essais.</summary>
    private static void OnSimpleHome(Func<Task> test) => UiThread.Run(async () =>
    {
        var before = AppearanceManager.Current;
        AppearanceManager.Apply(before with { TechnicianMode = false, RestartPendingSince = null });
        try
        {
            await test();
        }
        finally
        {
            AppearanceManager.Apply(before);
        }
    });

    /// <summary>Commence ce travail et le laisse en cours ; la réponse le finit.</summary>
    private static async Task<Func<Task>> StartAsync(TestBench bench, MainViewModel model, Work work)
    {
        var audit = new TaskCompletionSource<AuditRun>();
        var full = bench.Fake.Answers["RunAuditAsync"];
        Task running;
        switch (work)
        {
            case Work.Fixes:
                var applied = new TaskCompletionSource<ApplyResult>();
                bench.Fake.Answers["ApplyAsync"] = _ => applied.Task;
                running = model.ApplyAsync();
                return () =>
                {
                    applied.SetResult(Applied(["M06.a"]));
                    return running;
                };
            case Work.Undo:
                var undone = new TaskCompletionSource<RevertResult>();
                bench.Fake.Answers["RevertAsync"] = _ => undone.Task;
                running = model.RevertEverythingAsync();
                return () =>
                {
                    undone.SetResult(new RevertResult(null, []));
                    return running;
                };
            case Work.Repair:
                var repaired = new TaskCompletionSource<ToolOutcome>();
                bench.Fake.Answers["RunToolAsync"] = _ => repaired.Task;
                model.RepairWindowsCommand.Execute(null);
                return () =>
                {
                    repaired.SetResult(new ToolOutcome(true, "SFC : aucun fichier abîmé."));
                    return Until(() => model.RepairWindowsCommand.CanExecute(null));
                };
            case Work.Recheck:
                var read = new TaskCompletionSource<ModuleResult?>();
                bench.Fake.Answers["RunModuleAsync"] = _ => read.Task;
                running = model.SimpleHome.Recheck!(Line(model));
                return () =>
                {
                    read.SetResult(bench.Results[0]);
                    return running;
                };
            default:
                bench.Fake.Answers["RunAuditAsync"] = _ => audit.Task;
                running = work == Work.Audit ? model.RunAuditAsync() : work == Work.FixesCheck ? model.ApplyAsync() : model.RevertEverythingAsync();
                await Until(() => model.IsRunning);
                return () =>
                {
                    bench.Fake.Answers["RunAuditAsync"] = full;
                    audit.SetResult(new AuditRun(bench.Snapshot, [.. bench.Results]));
                    return running;
                };
        }
    }

    private static SimpleLine Line(MainViewModel model) =>
        model.SimpleHome.DoItYourselfLines.Select(l => (SimpleLine)l.Tag!).Single(l => l.FindingId == ByHand);

    /// <summary>
    /// Chaque travail en cours, et tout ce que la personne peut demander d'autre : rien ne part en double, chaque bouton répond, la page ne
    /// bouge pas, et tout redevient possible à la fin.
    /// </summary>
    [Theory]
    [InlineData(Work.Audit, "Audit en cours", null)]
    [InlineData(Work.Fixes, "Corrections en cours", "Des corrections sont en cours")]
    [InlineData(Work.FixesCheck, "Corrections en cours", "MAUS a fini d'écrire")]
    [InlineData(Work.Undo, "Annulation en cours", "Une annulation est en cours")]
    [InlineData(Work.UndoCheck, "Annulation en cours", "MAUS a fini d'écrire")]
    [InlineData(Work.Repair, null, "Un outil de Windows travaille encore")]
    [InlineData(Work.Recheck, null, null)]
    public void Another_action_during_a_work_gets_an_answer_and_everything_comes_back(Work work, string? undoAnswer, string? closing) => OnSimpleHome(async () =>
    {
        using var bench = Bench();
        var alert = Path.Combine(bench.LogFolder, "accueil.txt");
        var request = new OpenHomeRequest(alert);
        var model = bench.Reopen(openHome: request);
        await model.RunAuditAsync();
        var home = model.SimpleHome;
        var line = Line(model);
        Assert.True(model.CanApply);
        var other = model.LanguageOptions.First(o => o.Value != Texts.Language);

        var finish = await StartAsync(bench, model, work);

        // Changer de langue : refusé, dit, et rien n'est enregistré.
        model.LanguageChoice = other;
        await Task.Delay(50);
        Assert.Empty(bench.LanguageSwitches);
        Assert.Null(bench.Store.Load().Language);
        Assert.StartsWith("Attendez la fin", model.StatusText, StringComparison.Ordinal);
        Assert.StartsWith("Attendez la fin", home.Notice, StringComparison.Ordinal);

        // Fermer : une question seulement si quelque chose serait perdu.
        var questions = model.ClosingQuestions(windowsIsEnding: false).ToList();
        Assert.Equal(closing is null ? 0 : 1, questions.Count);
        Assert.All(questions, q => Assert.StartsWith(closing!, q, StringComparison.Ordinal));
        Assert.Empty(model.ClosingQuestions(windowsIsEnding: true));

        if (undoAnswer is not null)
        {
            // « C'est fait, vérifiez », un autre test, une annulation, des corrections : aucune demande de plus au moteur.
            var (audits, applies, undos, reads) = (Count(bench, "RunAuditAsync"), Count(bench, "ApplyAsync"), Count(bench, "RevertAsync"), Count(bench, "RunModuleAsync"));
            home.EndStepNotice();
            await home.Recheck!(line);
            Assert.Equal("Une opération est en cours : attendez sa fin.", home.Notice);

            Assert.False(await RunAgainAsync(model));
            var asked = bench.Questions.Count;
            await model.RevertEverythingAsync();
            Assert.Equal(asked, bench.Questions.Count);
            Assert.StartsWith(undoAnswer + " : attendez", model.FixReport, StringComparison.Ordinal);

            Assert.False(model.CanApply);
            await model.ApplyAsync();
            Assert.StartsWith("Une autre opération est en cours", model.FixReport, StringComparison.Ordinal);
            Assert.Equal((audits, applies, undos, reads), (Count(bench, "RunAuditAsync"), Count(bench, "ApplyAsync"), Count(bench, "RevertAsync"), Count(bench, "RunModuleAsync")));
        }

        // « Ouvrir MAUS » de l'alerte : la page ne bouge pas, ni maintenant, ni plus tard.
        model.SelectedTab = MainViewModel.TabFindings;
        request.Write(DateTimeOffset.Now);
        await model.RefreshWeeklyAuditAsync();
        Assert.Equal(MainViewModel.TabFindings, model.SelectedTab);
        Assert.False(File.Exists(alert));

        await finish();
        await model.RefreshWeeklyAuditAsync();
        Assert.Equal(MainViewModel.TabFindings, model.SelectedTab);
        Assert.False(model.IsRunning);
        Assert.False(model.IsWriting);
        Assert.False(ToolWindow.IsRunning);
        Assert.True(model.CanApply);
        Assert.All(
            new[] { model.RunAuditCommand, model.ApplyCommand, model.RevertEverythingCommand, model.RefreshJournalCommand, model.RepairWindowsCommand },
            c => Assert.True(c.CanExecute(null)));
        Assert.Empty(model.ClosingQuestions(windowsIsEnding: false));
        Assert.DoesNotContain("a échoué", model.FixReport, StringComparison.Ordinal);

        model.LanguageChoice = other;
        await Until(() => bench.LanguageSwitches.Count > 0);
        Assert.Equal(other.Value, Assert.Single(bench.LanguageSwitches));
        Assert.Equal(other.Value, bench.Store.Load().Language);
    });

    /// <summary>Le bouton d'audit pendant un travail : il se tait, et il redevient cliquable aussitôt.</summary>
    private static async Task<bool> RunAgainAsync(MainViewModel model)
    {
        model.RunAuditCommand.Execute(null);
        await Until(() => model.RunAuditCommand.CanExecute(null));
        return model.IsRunning && !model.IsWriting && await model.RunAuditAsync();
    }

    /// <summary>La fenêtre fermée pendant un travail (question acceptée) : la fin de ce travail ne provoque pas d'erreur.</summary>
    [Theory]
    [InlineData(Work.Audit)]
    [InlineData(Work.Fixes)]
    [InlineData(Work.Undo)]
    [InlineData(Work.Recheck)]
    public void A_work_that_ends_once_the_window_is_closed_ends_quietly(Work work) => OnSimpleHome(async () =>
    {
        using var bench = Bench();
        var model = bench.Reopen();
        await model.RunAuditAsync();
        _ = model.SimpleHome;
        var finish = await StartAsync(bench, model, work);

        model.RememberView(new WindowPlacement(0, 0, 800, 600, false));
        model.Shutdown();
        await finish();

        Assert.False(model.IsRunning);
        Assert.False(model.IsWriting);
        Assert.Empty(model.ClosingQuestions(windowsIsEnding: false));
    });

    /// <summary>« Lancer l'audit dès que les droits sont accordés », pendant un autre audit : jamais deux à la fois ; il redevient possible ensuite.</summary>
    [Theory]
    [InlineData(Work.Audit)]
    [InlineData(Work.UndoCheck)]
    public void The_audit_of_the_new_rights_does_not_start_during_another_audit(Work work) => UiThread.Run(async () =>
    {
        using var bench = Bench();
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        await model.ShowWindowsUndidAsync();
        Assert.True(model.CanAuditAfterRights);

        var finish = await StartAsync(bench, model, work);
        Assert.False(model.CanAuditAfterRights);

        // Celui des droits arrive quand même : il ne fait rien.
        var audits = Count(bench, "RunAuditAsync");
        await model.TestAndSayFailureAsync();
        Assert.Equal(audits, Count(bench, "RunAuditAsync"));

        await finish();
        Assert.True(model.CanAuditAfterRights);
    });

    /// <summary>
    /// Une réparation de Windows après un test sans droits ouvre les droits : l'audit automatique ne fait que lire, il part donc sans attendre
    /// la fin de la réparation, et le résultat de celle-ci se lit ensuite.
    /// </summary>
    [Fact]
    public void The_audit_of_the_new_rights_and_a_repair_of_windows_both_end() => UiThread.Run(async () =>
    {
        using var bench = Bench();
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        var finish = await StartAsync(bench, model, Work.Repair);

        bench.Snapshot = bench.Snapshot with { IsElevated = true };
        Assert.True(model.CanAuditAfterRights);
        await model.TestAndSayFailureAsync();

        Assert.False(model.IsLimitedAudit);
        Assert.False(model.IsRunning);
        Assert.True(ToolWindow.IsRunning);
        Assert.False(model.RepairWindowsCommand.CanExecute(null));

        await finish();
        Assert.Contains("SFC : aucun fichier abîmé.", model.FixReport, StringComparison.Ordinal);
        Assert.False(ToolWindow.IsRunning);
        Assert.Equal(1, Count(bench, "RunToolAsync"));
    });

    /// <summary>La liste des logiciels à mettre à jour se lit pendant une minute et demie au plus : la fenêtre qui la montrera reste.</summary>
    [Fact]
    public void The_language_waits_while_the_software_list_is_read() => UiThread.Run(async () =>
    {
        using var bench = Bench();
        var model = bench.ViewModel;
        var other = model.LanguageOptions.First(o => o.Value != Texts.Language);
        string? answer = null;
        bench.SoftwareList = () =>
        {
            model.LanguageChoice = other;
            answer = model.StatusText;
            return new(true, []);
        };

        model.UpdateSoftwareCommand.Execute(null);
        await Until(() => model.UpdateSoftwareCommand.CanExecute(null));

        Assert.StartsWith("Attendez la fin", answer, StringComparison.Ordinal);
        Assert.Empty(bench.LanguageSwitches);
        Assert.StartsWith("winget ne propose aucune mise à jour", model.StatusText, StringComparison.Ordinal);
    });

    // ---------- « C'est voulu » et « Signaler de nouveau »

    /// <summary>
    /// Droits refermés puis rouverts depuis l'audit : le nouveau moteur refait un audit entier avant de relire le module. L'attente est
    /// dite, puis la phrase de fin la remplace ; avec le moteur de l'audit, la relecture est courte et rien de plus n'est dit.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_mark_that_needs_a_whole_new_audit_says_so_while_it_waits(bool reopened) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var finding = TestBench.Finding("M06.a", FindingStatus.Warning);
        bench.Results.Add(new("M06", "Effets visuels", [finding], TimeSpan.Zero));
        bench.Answer = (_, _) => true;
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ => Task.FromResult(new ElevatedEngineSession(bench.Engine, () => false)));
        EngineHost.Current = onDemand;
        await onDemand.EnsureElevatedAsync(CancellationToken.None);
        if (!reopened)
        {
            await onDemand.RunAuditAsync(null, CancellationToken.None);
        }

        var model = bench.ViewModel;
        await model.RunAuditAsync();
        Assert.False(model.IsLimitedAudit);
        Assert.Equal(reopened, onDemand.WillAuditBeforeFixing);
        string? during = null;
        bench.Fake.Answers["RunModuleAsync"] = _ =>
        {
            during = model.StatusText;
            return bench.Results[0];
        };

        await ((IFindingActions)model).AcknowledgeAsync("M06", finding, true);

        Assert.NotNull(during);
        Assert.Equal(reopened, during == "Choix enregistré. Les droits s'étaient refermés : MAUS refait d'abord son contrôle. Cela peut prendre une minute.");
        Assert.Equal("Choix enregistré : les constats et les corrections sont mis à jour.", model.StatusText);
    });

    /// <summary>
    /// Comme le vrai moteur : une demande à la fois ; un audit applique les marques lues à son début, un module relu celles du moment, et le
    /// plan ne propose rien pour un constat marqué dans ses derniers résultats. Sans droits, l'audit ne lit aucune marque.
    /// </summary>
    private sealed class SerialEngine
    {
        private readonly TestBench _bench;
        private Task _before = Task.CompletedTask;
        private IReadOnlyList<ModuleResult> _last = [];

        public SerialEngine(TestBench bench)
        {
            _bench = bench;
            bench.Fake.Answers["RunAuditAsync"] = args =>
            {
                Progress = (IProgress<ModuleResult>?)args[0];
                return AuditAsync();
            };
            bench.Fake.Answers["RunModuleAsync"] = args => ReadAsync((string)args[0]!);
            bench.Fake.Answers["PlanAsync"] = _ => PlanAsync();
            bench.Fake.Answers["ApplyAsync"] = args => Alone(async () =>
            {
                await Writing;
                return Applied((IReadOnlyList<string>)args[0]!);
            });
            bench.Fake.Answers["RevertAsync"] = _ => Alone(async () =>
            {
                await Writing;
                return new RevertResult(null, []);
            });
        }

        /// <summary>La lecture d'un audit dure jusque-là.</summary>
        public Task Reading { get; set; } = Task.CompletedTask;

        /// <summary>Le moteur a fini, mais la liste des logiciels, lue sans droits par la fenêtre, se fait attendre jusque-là.</summary>
        public Task SoftwareList { get; set; } = Task.CompletedTask;

        public Task Writing { get; set; } = Task.CompletedTask;

        public Exception? AuditFailure { get; set; }

        /// <summary>L'avancement de l'audit en cours, que l'essai fait bouger lui-même.</summary>
        public IProgress<ModuleResult>? Progress { get; private set; }

        private async Task<T> Alone<T>(Func<Task<T>> work)
        {
            var (before, mine) = (_before, new TaskCompletionSource());
            _before = mine.Task;
            await before;
            try
            {
                return await work();
            }
            finally
            {
                mine.SetResult();
            }
        }

        private async Task<AuditRun> AuditAsync()
        {
            var run = await Alone(async () =>
            {
                var preferences = _bench.Snapshot.IsElevated ? _bench.Store.Load() : UserPreferences.Default;
                await Reading;
                if (AuditFailure is not null)
                {
                    throw AuditFailure;
                }

                _last = [.. _bench.Results.Select(r => Acknowledgements.Apply(r, preferences))];
                return new AuditRun(_bench.Snapshot with { Preferences = preferences }, _last);
            });
            await SoftwareList;
            return run;
        }

        private Task<ModuleResult?> ReadAsync(string id) => Alone(async () =>
        {
            await Task.Yield();
            var read = Acknowledgements.Apply(_bench.Results.Single(r => r.ModuleId == id), _bench.Store.Load());
            _last = [.. _last.Where(r => r.ModuleId != id), read];
            return (ModuleResult?)read;
        });

        private Task<IReadOnlyList<PlannedChange>> PlanAsync() => Alone(async () =>
        {
            await Task.Yield();
            var wanted = _last.SelectMany(r => r.Findings).Where(f => f.AcknowledgedFrom is not null).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
            return (IReadOnlyList<PlannedChange>)[.. _bench.Plan.Where(c => !wanted.Contains(c.Id))];
        });
    }

    private static Finding Shown(MainViewModel model, string id) =>
        model.PriorityFindings.Concat(model.OtherFindings).Select(f => f.Finding).Single(f => f.Id == id);

    private static Task MarkAsync(MainViewModel model, string id, bool wanted = true) =>
        ((IFindingActions)model).AcknowledgeAsync("M06", Shown(model, id), wanted);

    private static void AssertMarked(TestBench bench, string id, bool wanted)
    {
        Assert.Equal(wanted, bench.Store.Load().Acknowledged.Any(a => a.FindingId == id));
        Assert.Equal(wanted ? FindingStatus.Improvable : null, Shown(bench.ViewModel, id).AcknowledgedFrom);
        Assert.Equal(!wanted, bench.ViewModel.Changes.Any(c => c.Change.Id == id));
    }

    /// <summary>
    /// Un choix fait pendant un audit, qui a déjà lu les choix d'avant : le constat finit comme la personne l'a voulu, et sa correction aussi.
    /// L'audit des droits tout juste ouverts part seul : c'est là que ce clic arrive.
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void A_mark_changed_during_an_audit_holds_at_its_end(bool rightsJustOpened, bool wanted) => UiThread.Run(async () =>
    {
        using var bench = Bench();
        var engine = new SerialEngine(bench);
        var model = bench.ViewModel;
        if (!wanted)
        {
            await model.RunAuditAsync();
            await MarkAsync(model, "M06.b");
        }

        bench.Snapshot = bench.Snapshot with { IsElevated = !rightsJustOpened };
        await model.RunAuditAsync();
        bench.Snapshot = bench.Snapshot with { IsElevated = true };
        var (reading, software) = (new TaskCompletionSource(), new TaskCompletionSource());
        (engine.Reading, engine.SoftwareList) = (reading.Task, software.Task);
        bench.Fake.Calls.Clear();
        var audit = model.RunAuditAsync();

        await MarkAsync(model, "M06.b", wanted).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Choix enregistré : MAUS en tiendra compte à la fin de l'audit en cours.", model.StatusText);
        Assert.Equal(wanted, bench.Store.Load().Acknowledged.Any(a => a.FindingId == "M06.b"));

        // L'audit avance : la réponse reste lisible, le constat ne montrant pas encore le choix.
        engine.Progress!.Report(bench.Results[0]);
        await Until(() => model.Completed == 1);
        Assert.StartsWith("Audit en cours… 1/", model.StatusText, StringComparison.Ordinal);
        Assert.EndsWith("Choix enregistré : MAUS en tiendra compte à la fin de l'audit en cours.", model.StatusText, StringComparison.Ordinal);

        reading.SetResult();
        await Task.Delay(50);
        software.SetResult();
        Assert.True(await audit);

        AssertMarked(bench, "M06.b", wanted);
        AssertMarked(bench, "M06.a", wanted: false);
        Assert.Equal(1, Count(bench, "RunAuditAsync"));
        Assert.Equal(1, Count(bench, "RunModuleAsync"));
        Assert.False(model.IsRunning);
        Assert.StartsWith("Audit terminé", model.StatusText, StringComparison.Ordinal);
        Assert.EndsWith("Choix enregistré : les constats et les corrections sont mis à jour.", model.StatusText, StringComparison.Ordinal);
        Assert.Equal(wanted, bench.KeptSnapshots[^1].Findings.Single(f => f.Id == "M06.b").Acknowledged);

        // Un audit de plus n'a plus rien à relire.
        await model.RunAuditAsync();
        Assert.Equal(1, Count(bench, "RunModuleAsync"));
        AssertMarked(bench, "M06.b", wanted);
        Assert.DoesNotContain("Choix enregistré", model.StatusText, StringComparison.Ordinal);
    });

    /// <summary>
    /// Les droits s'ouvrent pendant un audit parti sans eux : il ne lit aucune marque. MAUS annonce donc le prochain audit, pendant la
    /// lecture comme à la fin, ne redemande rien au moteur, et le prochain audit montre la marque.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_mark_made_during_an_audit_started_without_rights_counts_from_the_next_one(bool rightsBefore, bool fails) => UiThread.Run(async () =>
    {
        const string Next = "Choix enregistré : il compte à partir du prochain audit.";
        using var bench = Bench();
        var engine = new SerialEngine(bench);
        var model = bench.ViewModel;
        bench.Snapshot = bench.Snapshot with { IsElevated = rightsBefore };
        await model.RunAuditAsync();

        var rights = false;
        model.CanReadJournalSilently = () => rights;
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        var reading = new TaskCompletionSource();
        engine.Reading = reading.Task;
        engine.AuditFailure = fails ? new EngineException("lecture impossible") : null;
        bench.Fake.Calls.Clear();
        var audit = model.RunAuditAsync();
        rights = true;

        await MarkAsync(model, "M06.b").WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(Next, model.StatusText);
        engine.Progress!.Report(bench.Results[0]);
        await Until(() => model.Completed == 1);
        Assert.StartsWith("Audit en cours… 1/", model.StatusText, StringComparison.Ordinal);
        Assert.EndsWith(Next, model.StatusText, StringComparison.Ordinal);

        reading.SetResult();
        Assert.Equal(!fails, await audit);

        Assert.StartsWith(fails ? "L'audit a échoué" : "Audit sans droits administrateur terminé", model.StatusText, StringComparison.Ordinal);
        Assert.EndsWith(Next, model.StatusText, StringComparison.Ordinal);
        Assert.Equal(0, Count(bench, "RunModuleAsync"));
        Assert.False(model.IsRunning);

        (engine.Reading, engine.AuditFailure) = (Task.CompletedTask, null);
        bench.Snapshot = bench.Snapshot with { IsElevated = true };
        Assert.True(await model.RunAuditAsync());
        AssertMarked(bench, "M06.b", wanted: true);
        Assert.Equal(0, Count(bench, "RunModuleAsync"));
        Assert.DoesNotContain("Choix enregistré", model.StatusText, StringComparison.Ordinal);
    });

    /// <summary>L'audit échoue après la marque : elle vaut pour les constats d'avant, qui restent affichés. Droits refermés : rien n'est redemandé.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_mark_made_during_an_audit_that_fails_is_not_lost(bool rightsStillOpen) => UiThread.Run(async () =>
    {
        using var bench = Bench();
        var engine = new SerialEngine(bench);
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        var reading = new TaskCompletionSource();
        engine.Reading = reading.Task;
        engine.AuditFailure = new EngineException("moteur arrêté");
        bench.Fake.Calls.Clear();
        var audit = model.RunAuditAsync();
        await MarkAsync(model, "M06.b").WaitAsync(TimeSpan.FromSeconds(5));
        model.CanReadJournalSilently = () => rightsStillOpen;
        reading.SetResult();

        Assert.False(await audit);

        Assert.StartsWith("L'audit a échoué", model.StatusText, StringComparison.Ordinal);
        Assert.False(model.IsRunning);
        Assert.Equal(rightsStillOpen ? 1 : 0, Count(bench, "RunModuleAsync"));
        Assert.Contains(bench.Store.Load().Acknowledged, a => a.FindingId == "M06.b");
        if (rightsStillOpen)
        {
            AssertMarked(bench, "M06.b", wanted: true);
        }

        // Le prochain audit la montre dans les deux cas.
        (engine.Reading, engine.AuditFailure) = (Task.CompletedTask, null);
        model.CanReadJournalSilently = () => true;
        Assert.True(await model.RunAuditAsync());
        AssertMarked(bench, "M06.b", wanted: true);
    });

    /// <summary>La relecture qui suit un audit réussi échoue : l'audit reste dit terminé, le choix est dit non appliqué.</summary>
    [Fact]
    public void An_audit_stays_done_when_the_mark_made_during_it_cannot_be_read() => UiThread.Run(async () =>
    {
        using var bench = Bench();
        var engine = new SerialEngine(bench);
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        model.SelectedTab = MainViewModel.TabFindings;
        var reading = new TaskCompletionSource();
        engine.Reading = reading.Task;
        var audit = model.RunAuditAsync();
        await MarkAsync(model, "M06.b").WaitAsync(TimeSpan.FromSeconds(5));
        bench.Fake.Answers["RunModuleAsync"] = _ => new EngineException("moteur arrêté");
        reading.SetResult();

        Assert.True(await audit);

        Assert.StartsWith("Audit terminé", model.StatusText, StringComparison.Ordinal);
        Assert.Contains("Votre choix n'a pas pu être appliqué", model.StatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("Choix enregistré", model.StatusText, StringComparison.Ordinal);
        Assert.False(model.IsRunning);
        Assert.Contains(bench.Store.Load().Acknowledged, a => a.FindingId == "M06.b");
    });

    /// <summary>Une marque pendant des corrections, une annulation, ou l'audit qui les vérifie : les deux aboutissent, sans demande en double.</summary>
    [Theory]
    [InlineData(Work.Fixes)]
    [InlineData(Work.FixesCheck)]
    [InlineData(Work.Undo)]
    [InlineData(Work.UndoCheck)]
    public void A_mark_made_during_a_writing_holds_and_the_writing_is_reported(Work work) => UiThread.Run(async () =>
    {
        using var bench = Bench();
        var engine = new SerialEngine(bench);
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        model.Changes.Single(c => c.Change.Id == "M06.b").IsSelected = false;
        var held = new TaskCompletionSource();
        var checking = work is Work.FixesCheck or Work.UndoCheck;
        (engine.Writing, engine.Reading) = checking ? (Task.CompletedTask, held.Task) : (held.Task, Task.CompletedTask);
        var fixes = work is Work.Fixes or Work.FixesCheck;
        bench.Fake.Calls.Clear();

        var writing = fixes ? model.ApplyAsync() : model.RevertEverythingAsync();
        await Until(() => checking ? model.IsRunning : model.IsWriting);
        var mark = MarkAsync(model, "M06.b");
        await Until(() => bench.Store.Load().Acknowledged.Count > 0);
        Assert.True(model.IsWriting);
        held.SetResult();
        await writing;
        await mark;

        AssertMarked(bench, "M06.b", wanted: true);
        Assert.Equal((fixes ? 1 : 0, fixes ? 0 : 1, 1, 1), (Count(bench, "ApplyAsync"), Count(bench, "RevertAsync"), Count(bench, "RunAuditAsync"), Count(bench, "RunModuleAsync")));
        Assert.Contains(fixes ? "1 correction appliquée." : "Annulation :", model.FixReport, StringComparison.Ordinal);
        Assert.DoesNotContain("a échoué", model.FixReport, StringComparison.Ordinal);
        Assert.False(model.IsWriting);
        Assert.False(model.IsRunning);
        Assert.True(model.CanApply);
        Assert.Equal(["M06.a"], model.Changes.Where(c => c.IsSelected).Select(c => c.Change.Id));
    });

    /// <summary>Le point marqué est celui qui se corrige, et la correction n'a pas pris : le compte rendu ne la dit pas confirmée.</summary>
    [Fact]
    public void Marking_the_point_being_fixed_never_confirms_a_fix_without_effect() => UiThread.Run(async () =>
    {
        using var bench = Bench();
        var engine = new SerialEngine(bench);
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        model.Changes.Single(c => c.Change.Id == "M06.b").IsSelected = false;
        var held = new TaskCompletionSource();
        engine.Writing = held.Task;

        var writing = model.ApplyAsync();
        var mark = MarkAsync(model, "M06.a");
        await Until(() => bench.Store.Load().Acknowledged.Count > 0);
        held.SetResult();
        await writing;
        await mark;

        AssertMarked(bench, "M06.a", wanted: true);
        Assert.Contains("[SANS EFFET]", model.FixReport, StringComparison.Ordinal);
        Assert.DoesNotContain("[Confirmé]", model.FixReport, StringComparison.Ordinal);
    });

    /// <summary>La réponse de « C'est fait, vérifiez » arrive avant la fin d'un « voulu » demandé plus tôt : elle reste. Celle d'avant le clic s'en va.</summary>
    [Fact]
    public void An_answer_that_comes_while_a_mark_is_recorded_stays() => OnSimpleHome(async () =>
    {
        using var bench = Bench();
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        var home = model.SimpleHome;
        bench.Results[0] = bench.Results[0] with { Findings = [.. bench.Results[0].Findings.Select(f => f.Id == ByHand ? f with { Status = FindingStatus.Ok } : f)] };
        var held = new TaskCompletionSource<ModuleResult?>();
        var reads = 0;
        bench.Fake.Answers["RunModuleAsync"] = _ => ++reads == 1 ? held.Task : Task.FromResult<ModuleResult?>(bench.Results[0]);

        var mark = MarkAsync(model, "M06.b");
        await Until(() => reads == 1);
        await home.Recheck!(Line(model));
        Assert.StartsWith(TestBench.Shown("C'est réglé"), home.Notice, StringComparison.Ordinal);
        held.SetResult(bench.Results[0]);
        await mark;
        Assert.StartsWith(TestBench.Shown("C'est réglé"), home.Notice, StringComparison.Ordinal);

        await MarkAsync(model, "M06.a");
        Assert.Null(home.Notice);
    });

    /// <summary>« C'est fait, vérifiez » et « C'est voulu » en même temps : la marque reste, et la relecture répond.</summary>
    [Fact]
    public void A_mark_made_while_a_point_is_read_again_holds_and_both_are_answered() => OnSimpleHome(async () =>
    {
        using var bench = Bench();
        _ = new SerialEngine(bench);
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        var home = model.SimpleHome;
        bench.Results[0] = bench.Results[0] with { Findings = [.. bench.Results[0].Findings.Select(f => f.Id == ByHand ? f with { Status = FindingStatus.Ok } : f)] };

        var recheck = home.Recheck!(Line(model));
        await MarkAsync(model, "M06.b");
        await recheck;

        AssertMarked(bench, "M06.b", wanted: true);
        Assert.StartsWith(TestBench.Shown("C'est réglé"), home.Notice, StringComparison.Ordinal);
        Assert.False(home.HasStepNotice);
        Assert.Equal(2, Count(bench, "RunModuleAsync"));
        Assert.Empty(home.DoItYourselfLines);
    });

    /// <summary>Un choix de la page Corrections pendant le tout premier audit : son module est relu à la fin.</summary>
    [Fact]
    public void A_choice_made_during_the_very_first_audit_counts_at_its_end() => UiThread.Run(async () =>
    {
        using var bench = Bench();
        bench.Results.Add(new("M07", "Jeux", [TestBench.Finding("M07.game-bar", FindingStatus.Ok, fixable: false)], TimeSpan.Zero));
        var engine = new SerialEngine(bench);
        var model = bench.ViewModel;
        var reading = new TaskCompletionSource();
        engine.Reading = reading.Task;
        var audit = model.RunAuditAsync();

        model.GameBarChoice = model.GameBarOptions.First(o => o.Value == 2);
        await Until(() => model.StatusText.StartsWith("Choix enregistré", StringComparison.Ordinal));
        Assert.Equal(0, Count(bench, "RunModuleAsync"));
        reading.SetResult();
        Assert.True(await audit);

        Assert.Equal(1, Count(bench, "RunModuleAsync"));
        Assert.Equal(2, model.GameBarChoice.Value);
    });

    /// <summary>Droits refusés, ou moteur arrêté juste après l'enregistrement : MAUS le dit, sans fenêtre d'erreur, et le bouton revient.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_mark_the_engine_did_not_take_is_said_and_the_button_comes_back(bool saved) => UiThread.Run(async () =>
    {
        using var bench = Bench();
        var store = new DecliningStore { Declines = !saved };
        var model = bench.Reopen(preferences: store);
        await model.RunAuditAsync();
        model.SelectedTab = MainViewModel.TabFindings;
        bench.Fake.Calls.Clear();
        bench.Fake.Answers["RunModuleAsync"] = _ => new EngineDeclinedException("autorisation refusée");
        var command = model.PriorityFindings.Single(f => f.Finding.Id == "M06.b").AcknowledgeCommand;

        command.Execute(null);
        await Until(() => command.CanExecute(null));

        Assert.StartsWith(saved ? "Votre choix n'a pas pu être appliqué" : "Votre choix n'a pas pu être enregistré", model.StatusText, StringComparison.Ordinal);
        Assert.EndsWith("autorisation refusée", model.StatusText.TrimEnd('.'), StringComparison.Ordinal);
        Assert.Equal(saved ? 1 : 0, store.Load().Acknowledged.Count);
        Assert.Equal(saved ? 1 : 0, Count(bench, "RunModuleAsync"));
        Assert.Contains(model.PriorityFindings, f => f.Finding.Id == "M06.b");
    });

    private sealed class DecliningStore : IPreferencesStore
    {
        private UserPreferences _kept = UserPreferences.Default;

        public bool Declines { get; init; }

        public UserPreferences Load() => _kept;

        public void Save(UserPreferences preferences)
        {
            // Les dates que MAUS note seul passent toujours ; seul le choix de la personne est refusé.
            if (Declines && preferences.Acknowledged.Count > _kept.Acknowledged.Count)
            {
                throw new EngineDeclinedException("autorisation refusée");
            }

            _kept = preferences;
        }
    }
}
