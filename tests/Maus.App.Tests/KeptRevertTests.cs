using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Maus.App.Appearance;
using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Localization;
using Maus.Core.Simple;

namespace Maus.App.Tests;

/// <summary>
/// « Annuler » cliqué dans l'Historique pendant un travail : MAUS garde la demande, le dit, puis pose sa question habituelle à la fin.
/// Jamais sans cette question, et jamais dans le dos de la personne : page quittée, MAUS fermé ou plus rien à annuler, la demande tombe.
/// </summary>
public sealed class KeptRevertTests
{
    /// <summary>Le travail en cours au moment du clic.</summary>
    public enum Work
    {
        Audit,
        Fixes,

        /// <summary>L'audit qui vérifie des corrections.</summary>
        FixesCheck,

        /// <summary>« Annuler cette séance », une autre que celle qui sera demandée.</summary>
        Undo,

        /// <summary>L'audit qui vérifie cette annulation.</summary>
        UndoCheck,

        /// <summary>« Tout annuler d'aujourd'hui ».</summary>
        UndoToday,
    }

    /// <summary>Ce qui a disparu de la liste pendant l'attente.</summary>
    public enum Gone
    {
        Session,
        SessionUndone,
        ChangeUndone,
        EverythingUndone,
        TodayUndone,
    }

    private const string Kept = "Votre dernière demande est gardée : MAUS vous posera la question dès la fin, si vous restez sur cette page.";

    /// <summary>Ce que le moteur a reçu à annuler, dans l'ordre : une séance, ou une séance et sa correction.</summary>
    private readonly List<string> _undone = [];

    private static JournalSession Session(string id, int daysAgo, params string[] changes) => new()
    {
        Id = id,
        CreatedAt = DateTimeOffset.Now.AddDays(-daysAgo),
        Entries = [.. changes.Select(c => new JournalEntry { ChangeId = c, ModuleId = "M06", ChangeTitle = "Corriger " + c, Key = TestBench.Key(c), State = EntryState.Applied })],
    };

    /// <summary>La même séance, relue plus tard dans le journal : ces corrections y sont annulées.</summary>
    private static JournalSession Undone(JournalSession session, params string[] changes) => new()
    {
        Id = session.Id,
        CreatedAt = session.CreatedAt,
        Entries = [.. session.Entries.Select(e => new JournalEntry { ChangeId = e.ChangeId, ModuleId = e.ModuleId, ChangeTitle = e.ChangeTitle, Key = e.Key, State = changes.Length == 0 || changes.Contains(e.ChangeId) ? EntryState.Reverted : e.State })],
    };

    /// <summary>La page Historique, après un audit. Comme avec le vrai moteur, ce qui est corrigé ou annulé se lit ensuite dans le journal.</summary>
    private async Task<TestBench> OnHistoryAsync()
    {
        var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        bench.Plan.Add(TestBench.Change("M06.a"));
        bench.Sessions.AddRange([Session("jour", 0, "M06.b"), Session("hier", 1, "M06.c", "M06.d"), Session("avant", 2, "M06.e")]);
        bench.Fake.Answers["ApplyAsync"] = _ =>
        {
            bench.Sessions.Add(Session("faite", 0, "M06.a"));
            return new ApplyResult(bench.Sessions[^1], [new ChangeOutcome("M06.a", "Corriger M06.a", ChangeStatus.Applied, "fait")], null);
        };
        bench.Fake.Answers["RevertAsync"] = args =>
        {
            var (id, changeId) = ((string)args[0]!, (string?)args[1]);
            _undone.Add(changeId is null ? id : id + "/" + changeId);
            var entries = bench.Sessions.Single(s => s.Id == id).Entries.FindAll(e => changeId is null || e.ChangeId == changeId);
            entries.ForEach(e => e.State = EntryState.Reverted);
            return new RevertResult(null, [.. entries.Select(e => new RevertOutcome(e.ChangeId, e.ChangeTitle, "réglage", RevertStatus.Reverted, "fait"))]);
        };
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.SelectedTab = MainViewModel.TabHistory;
        return bench;
    }

    private static SessionViewModel Shown(TestBench bench, string id) => bench.ViewModel.Sessions.Single(s => s.Session.Id == id);

    /// <summary>La question que ce bouton pose quand rien ne travaille ; la réponse est non.</summary>
    private static (string Title, string Message) UsualQuestion(TestBench bench, ICommand button)
    {
        bench.Answer = (_, _) => false;
        button.Execute(null);
        bench.Answer = (_, _) => true;
        var question = Assert.Single(bench.Questions);
        bench.Questions.Clear();
        Assert.Equal("Annuler ?", question.Title);
        return question;
    }

    /// <summary>Le moteur ne répond plus à cette opération, jusqu'à ce que la réponse soit appelée.</summary>
    /// <param name="when">Les appels qui attendent ; <c>null</c> pour tous.</param>
    private static Action Hold<T>(TestBench bench, string operation, Func<bool>? when = null)
    {
        var answer = bench.Fake.Answers[operation];
        var gate = new TaskCompletionSource();
        bench.Fake.Answers[operation] = args => when is null || when() ? WaitAsync(args) : answer(args);
        return () =>
        {
            bench.Fake.Answers[operation] = answer;
            gate.SetResult();
        };

        async Task<T> WaitAsync(object?[] args)
        {
            await gate.Task;
            return answer(args) switch
            {
                Task<T> task => await task,
                Exception error => throw error,
                var value => (T)value!,
            };
        }
    }

    /// <summary>Clique ce bouton ; la tâche finit avec son action.</summary>
    private static async Task ClickAsync(ICommand button)
    {
        button.Execute(null);
        await Until(() => button.CanExecute(null));
    }

    /// <summary>Commence ce travail et le laisse en cours ; la réponse le mène jusqu'au bout.</summary>
    private static async Task<Func<Task>> StartAsync(TestBench bench, Work work)
    {
        var model = bench.ViewModel;
        var release = work switch
        {
            Work.Fixes => Hold<ApplyResult>(bench, "ApplyAsync"),
            Work.Undo or Work.UndoToday => Hold<RevertResult>(bench, "RevertAsync"),
            _ => Hold<AuditRun>(bench, "RunAuditAsync"),
        };
        var running = work switch
        {
            Work.Audit => model.RunAuditAsync(),
            Work.Fixes or Work.FixesCheck => model.ApplyAsync(),
            Work.UndoToday => model.RevertTodayAsync(),
            _ => ClickAsync(Shown(bench, "avant").RevertCommand),
        };
        await Until(() => work is Work.Audit or Work.FixesCheck or Work.UndoCheck ? model.IsRunning : model.IsWriting);
        bench.Questions.Clear();
        return () =>
        {
            release();
            return running;
        };
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    /// <summary>Tout ce qui attendait la fin du travail a eu son tour.</summary>
    private static async Task Settled() => await Dispatcher.Yield(DispatcherPriority.ContextIdle);

    private static Task Idle(TestBench bench) => Until(() => !bench.ViewModel.IsWriting && !bench.ViewModel.IsRunning);

    [Theory]
    [InlineData(Work.Audit, "Audit en cours : attendez qu'il soit fini avant d'annuler. ", "Audit terminé")]
    [InlineData(Work.Fixes, "Corrections en cours : attendez qu'elles soient finies avant d'annuler. ", "1 correction")]
    [InlineData(Work.FixesCheck, "Corrections en cours : attendez qu'elles soient finies avant d'annuler. ", "1 correction")]
    [InlineData(Work.Undo, "Annulation en cours : attendez qu'elle soit finie avant d'en lancer une autre. ", "1 réglage remis")]
    [InlineData(Work.UndoCheck, "Annulation en cours : attendez qu'elle soit finie avant d'en lancer une autre. ", "1 réglage remis")]
    [InlineData(Work.UndoToday, "Annulation en cours : attendez qu'elle soit finie avant d'en lancer une autre. ", "1 réglage remis")]
    public void An_undo_asked_during_a_work_is_kept_and_its_question_comes_at_the_end(Work work, string wait, string end) => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        var usual = UsualQuestion(bench, Shown(bench, "hier").RevertCommand);
        var finish = await StartAsync(bench, work);

        Shown(bench, "hier").RevertCommand.Execute(null);

        // Rien n'est demandé tout de suite : MAUS dit que la demande attend.
        Assert.StartsWith(wait + Kept, model.FixReport, StringComparison.Ordinal);
        Assert.Empty(bench.Questions);
        string? said = null;
        string? shown = null;
        bench.Answer = (_, _) =>
        {
            (said, shown) = (model.Announcement, model.FixReport);
            return true;
        };

        await finish();
        await Settled();

        // La question d'un clic ordinaire, une fois la fin du travail dite et la phrase partie ; puis l'annulation demandée.
        Assert.Equal(usual, Assert.Single(bench.Questions));
        Assert.StartsWith(end, said, StringComparison.Ordinal);
        Assert.DoesNotContain(Kept, shown, StringComparison.Ordinal);
        await Idle(bench);
        Assert.Equal("hier", _undone[^1]);
        Assert.Single(_undone, u => u == "hier");
        Assert.StartsWith("Annulation :", model.FixReport, StringComparison.Ordinal);

        // Une seule fois : le travail suivant ne la ramène pas.
        await model.RunAuditAsync();
        await Settled();
        Assert.Single(bench.Questions);
    });

    [Theory]
    [InlineData(Work.Audit)]
    [InlineData(Work.Fixes)]
    [InlineData(Work.Undo)]
    [InlineData(Work.UndoToday)]
    public void A_work_that_fails_gives_way_to_the_kept_undo_too(Work work) => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var usual = UsualQuestion(bench, Shown(bench, "hier").RevertCommand);
        var operation = work switch { Work.Audit => "RunAuditAsync", Work.Fixes => "ApplyAsync", _ => "RevertAsync" };
        var answer = bench.Fake.Answers[operation];
        bench.Fake.Answers[operation] = _ => new EngineException("moteur arrêté");
        var finish = await StartAsync(bench, work);
        Shown(bench, "hier").RevertCommand.Execute(null);
        bench.Answer = (_, _) =>
        {
            bench.Fake.Answers[operation] = answer;
            return true;
        };

        await finish();
        await Settled();

        Assert.Equal(usual, Assert.Single(bench.Questions));
        await Idle(bench);
        Assert.Equal(["hier"], _undone);
    });

    /// <summary>Tout est écrit, l'audit de vérification commence : le compte rendu est récrit, et la demande gardée se lit toujours au-dessus.</summary>
    [Theory]
    [InlineData(Work.Fixes, "Corrections faites. Vérification")]
    [InlineData(Work.Undo, "Annulation :")]
    [InlineData(Work.UndoToday, "Annulation :")]
    public void The_kept_undo_still_shows_while_the_work_checks_its_result(Work work, string report) => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        var finish = await StartAsync(bench, work);
        Shown(bench, "hier").RevertCommand.Execute(null);

        var check = Hold<AuditRun>(bench, "RunAuditAsync");
        var ending = finish();
        await Until(() => model.IsRunning);

        var parts = model.FixReport.Split(Environment.NewLine + Environment.NewLine);
        Assert.EndsWith(Kept, parts[0], StringComparison.Ordinal);
        Assert.StartsWith(report, parts[1], StringComparison.Ordinal);
        Assert.Empty(bench.Questions);

        check();
        await ending;
        await Settled();
        Assert.Single(bench.Questions);
    });

    /// <summary>Demandée tout à la fin, pendant que MAUS relit son journal sous le compte rendu définitif : la phrase part quand même avec ce travail.</summary>
    [Fact]
    public void An_undo_asked_while_the_fixes_read_the_journal_again_is_kept_too() => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        var read = bench.Fake.Answers["BrowseJournalAsync"];
        TaskCompletionSource<JournalListing>? last = null;
        bench.Fake.Answers["BrowseJournalAsync"] = args => model.IsWriting && !model.IsRunning ? (last ??= new()).Task : read(args);
        var fixing = model.ApplyAsync();
        await Until(() => last is not null);
        bench.Questions.Clear();
        var report = model.FixReport;

        Shown(bench, "hier").RevertCommand.Execute(null);
        Assert.EndsWith(report, model.FixReport, StringComparison.Ordinal);
        Assert.Contains(Kept, model.FixReport, StringComparison.Ordinal);
        string? shown = null;
        bench.Answer = (_, _) =>
        {
            shown = model.FixReport;
            return false;
        };

        last!.SetResult(new JournalListing(bench.Sessions, 0));
        await fixing;
        await Settled();
        Assert.Single(bench.Questions);
        Assert.Equal(report, shown);
    });

    [Fact]
    public void No_to_the_kept_undo_changes_nothing_and_the_question_does_not_come_back() => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var finish = await StartAsync(bench, Work.Audit);
        Shown(bench, "hier").RevertCommand.Execute(null);
        bench.Answer = (_, _) => false;

        await finish();
        await Settled();
        await bench.ViewModel.RunAuditAsync();
        await Settled();

        Assert.Single(bench.Questions);
        Assert.Empty(_undone);
        Assert.Equal(string.Empty, bench.ViewModel.FixReport);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Leaving_the_page_or_closing_drops_the_kept_undo(bool closed) => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        var finish = await StartAsync(bench, Work.Audit);
        Shown(bench, "hier").RevertCommand.Execute(null);

        if (closed)
        {
            model.Shutdown();
        }
        else
        {
            model.SelectedTab = MainViewModel.TabFixes;
        }

        // La phrase part avec elle, et revenir sur la page ne la ramène pas.
        Assert.Equal(string.Empty, model.FixReport);
        model.SelectedTab = MainViewModel.TabHistory;
        await finish();
        await Settled();
        Assert.Empty(bench.Questions);
        Assert.Empty(_undone);
    });

    [Fact]
    public void Only_the_last_of_several_requests_is_kept() => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        var usual = UsualQuestion(bench, Shown(bench, "hier").Changes[1].RevertCommand);
        var finish = await StartAsync(bench, Work.Audit);

        Shown(bench, "avant").RevertCommand.Execute(null);
        model.RevertEverythingCommand.Execute(null);
        Shown(bench, "hier").Changes[1].RevertCommand.Execute(null);
        Assert.Equal("Audit en cours : attendez qu'il soit fini avant d'annuler. " + Kept, model.FixReport);

        await finish();
        await Settled();
        Assert.Equal(usual, Assert.Single(bench.Questions));
        await Idle(bench);
        await Settled();
        Assert.Single(bench.Questions);
        Assert.Equal(["hier/M06.d"], _undone);
    });

    /// <summary>« Attendez » demandé depuis l'accueil reste sur la page Historique ; la demande gardée ensuite le remplace, et rien ne traîne à la fin.</summary>
    [Fact]
    public void The_kept_undo_takes_the_place_of_the_wait_answer_of_the_home() => UiThread.Run(async () =>
    {
        const string Wait = "Audit en cours : attendez qu'il soit fini avant d'annuler.";
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        model.SelectedTab = MainViewModel.TabHome;
        var finish = await StartAsync(bench, Work.Audit);
        Shown(bench, "avant").RevertCommand.Execute(null);
        Assert.Equal(Wait, model.FixReport);

        model.SelectedTab = MainViewModel.TabHistory;
        Assert.Equal(Wait, model.FixReport);
        Shown(bench, "hier").RevertCommand.Execute(null);
        Assert.Equal(Wait + " " + Kept, model.FixReport);

        bench.Answer = (_, _) => false;
        await finish();
        await Settled();
        Assert.Single(bench.Questions);
        Assert.Equal(string.Empty, model.FixReport);
    });

    /// <summary>Le travail vient de finir, la demande gardée n'est pas encore repartie : un clic qui part tout de suite la remplace.</summary>
    [Fact]
    public void A_request_that_starts_at_once_replaces_the_kept_one() => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var finish = await StartAsync(bench, Work.Audit);
        Shown(bench, "hier").RevertCommand.Execute(null);

        await finish();
        Assert.Empty(bench.Questions);
        Shown(bench, "avant").RevertCommand.Execute(null);

        await Idle(bench);
        await Settled();
        Assert.Single(bench.Questions);
        Assert.Equal(["avant"], _undone);
    });

    private const string Refused = "Attendez la fin de l'opération en cours pour redémarrer le PC.";

    /// <summary>« Redémarrer le PC », refusé pendant le même travail : les deux phrases restent, une fois chacune, et partent avec ce travail.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_refused_restart_does_not_hide_the_kept_undo(bool restartFirst) => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        var finish = await StartAsync(bench, Work.Audit);
        if (restartFirst)
        {
            model.RestartPcCommand.Execute(null);
        }

        Shown(bench, "hier").RevertCommand.Execute(null);
        var answers = model.RevertAnswers;
        model.RestartPcCommand.Execute(null);
        model.RestartPcCommand.Execute(null);

        Assert.Equal(answers + 2, model.RevertAnswers);
        var said = model.FixReport.Split(Environment.NewLine + Environment.NewLine);
        Assert.Equal(2, said.Length);
        Assert.Equal(Refused, said[0]);
        Assert.EndsWith(Kept, said[1], StringComparison.Ordinal);

        bench.Sessions.RemoveAll(s => s.Id == "hier");
        await finish();
        await Settled();
        const string NothingLeft = "Rien de plus à annuler : ce que vous avez demandé est déjà annulé, ou n'est plus dans la liste.";
        Assert.Equal(NothingLeft, model.FixReport);

        // Plus long que le temps entre deux regards de la phrase refusée : elle n'emporte pas celle-ci.
        await Task.Delay(700);
        Assert.Equal(NothingLeft, model.FixReport);
        Assert.Empty(bench.Questions);
        Assert.Empty(bench.PcRestarts);
    });

    /// <summary>L'audit qui vérifie une annulation est encore ce travail : le refus se lit au-dessus du compte rendu, puis part avec lui.</summary>
    [Fact]
    public void A_refused_restart_still_shows_while_the_undo_is_checked() => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        var finish = await StartAsync(bench, Work.Undo);
        model.RestartPcCommand.Execute(null);

        var check = Hold<AuditRun>(bench, "RunAuditAsync");
        var ending = finish();
        await Until(() => model.IsRunning);
        Assert.StartsWith(Refused + Environment.NewLine + Environment.NewLine + "Annulation :", model.FixReport, StringComparison.Ordinal);

        check();
        await ending;
        await Settled();
        Assert.DoesNotContain(Refused, model.FixReport, StringComparison.Ordinal);
        Assert.Contains("Annulation :", model.FixReport, StringComparison.Ordinal);
        Assert.Empty(bench.PcRestarts);
    });

    /// <summary>
    /// « Redémarrer le PC ? » posée juste avant que l'annulation gardée reparte : elle le dit. « Oui » l'oublie, car Windows ferme MAUS ; « Non »
    /// la laisse repartir, avec sa question.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Restarting_the_pc_forgets_the_kept_undo_and_says_so(bool restart) => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        var finish = await StartAsync(bench, Work.Undo);
        Shown(bench, "hier").RevertCommand.Execute(null);

        // La dernière lecture du journal attend, et elle seule : l'annulation est finie, celle qui est gardée n'est pas encore repartie.
        var read = Hold<JournalListing>(bench, "BrowseJournalAsync", () => !model.IsWriting && !model.IsRunning);
        var ending = finish();
        await Until(() => !model.IsWriting && !model.IsRunning);
        var before = _undone.Count;
        Assert.Empty(bench.Questions);
        bench.Answer = (title, _) => title != "Redémarrer le PC ?" || restart;
        await ClickAsync(model.RestartPcCommand);
        Assert.Contains("Votre dernière demande d'annulation, gardée pour la fin, sera oubliée", Assert.Single(bench.Questions).Message, StringComparison.Ordinal);

        read();
        await ending;
        await Idle(bench);
        await Settled();
        Assert.Equal(restart ? 1 : 0, bench.PcRestarts.Count);
        Assert.Equal(restart ? ["Redémarrer le PC ?"] : ["Redémarrer le PC ?", "Annuler ?"], bench.Questions.Select(q => q.Title));
        Assert.Equal(restart ? before : before + 1, _undone.Count);
    });

    /// <summary>Une autre question s'est ouverte entre le clic et celle du redémarrage : jamais deux l'une sur l'autre.</summary>
    [Fact]
    public void The_restart_question_never_opens_over_another_one() => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        ComponentDispatcher.PushModal();
        await ClickAsync(bench.ViewModel.RestartPcCommand);
        ComponentDispatcher.PopModal();
        Assert.Empty(bench.Questions);

        await ClickAsync(bench.ViewModel.RestartPcCommand);
        Assert.Single(bench.Questions);
    });

    /// <summary>La séance est cherchée de nouveau par son identifiant : l'objet affiché au moment du clic, lui, se croit encore annulable.</summary>
    [Theory]
    [InlineData(Gone.Session)]
    [InlineData(Gone.SessionUndone)]
    [InlineData(Gone.ChangeUndone)]
    [InlineData(Gone.EverythingUndone)]
    [InlineData(Gone.TodayUndone)]
    public void A_kept_undo_with_nothing_left_to_undo_says_so_and_does_nothing(Gone gone) => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        var finish = await StartAsync(bench, Work.Audit);
        (gone switch
        {
            Gone.ChangeUndone => Shown(bench, "hier").Changes[1].RevertCommand,
            Gone.EverythingUndone => model.RevertEverythingCommand,
            Gone.TodayUndone => model.RevertTodayCommand,
            _ => Shown(bench, "hier").RevertCommand,
        }).Execute(null);
        var answers = model.RevertAnswers;

        var kept = bench.Sessions.Where(s => gone != Gone.Session || s.Id != "hier").ToList();
        bench.Sessions.Clear();
        bench.Sessions.AddRange(kept.Select(s => gone switch
        {
            Gone.SessionUndone when s.Id == "hier" => Undone(s),
            Gone.ChangeUndone when s.Id == "hier" => Undone(s, "M06.d"),
            Gone.TodayUndone when s.Id == "jour" => Undone(s),
            Gone.EverythingUndone => Undone(s),
            _ => s,
        }));
        await finish();
        await Settled();

        Assert.Empty(bench.Questions);
        Assert.Empty(_undone);
        Assert.Equal("Rien de plus à annuler : ce que vous avez demandé est déjà annulé, ou n'est plus dans la liste.", model.FixReport);
        Assert.Equal(answers + 1, model.RevertAnswers);

        // Dite une fois : elle part avec le travail suivant, et ne revient pas.
        await model.RunAuditAsync();
        await Settled();
        Assert.Equal(string.Empty, model.FixReport);
    });

    /// <summary>
    /// Journal mal relu à la fin du travail (un fichier occupé, ou aucune lecture possible) : la correction est toujours en place. MAUS dit
    /// comment réessayer, jamais « déjà annulé » ; la phrase reste tant que la lecture échoue, et part avec la liste revenue.
    /// </summary>
    [Theory]
    [InlineData("hier", false)]
    [InlineData("hier", true)]
    [InlineData("hier/M06.d", false)]
    [InlineData("aujourd'hui", false)]
    [InlineData("aujourd'hui", true)]
    [InlineData("tout", true)]
    public void A_journal_not_read_again_in_full_is_never_taken_for_an_undo_already_done(string asked, bool nothingRead) => UiThread.Run(async () =>
    {
        const string NothingUndone = "Votre dernière demande n'a rien annulé : le journal des corrections n'a pas pu être relu en entier. Cliquez sur « Actualiser », puis refaites votre demande.";
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        ICommand Button() => asked switch
        {
            "aujourd'hui" => model.RevertTodayCommand,
            "tout" => model.RevertEverythingCommand,
            "hier/M06.d" => Shown(bench, "hier").Changes[1].RevertCommand,
            _ => Shown(bench, asked).RevertCommand,
        };
        var usual = UsualQuestion(bench, Button());
        var finish = await StartAsync(bench, Work.Audit);
        Button().Execute(null);

        var read = bench.Fake.Answers["BrowseJournalAsync"];
        var busy = asked == "aujourd'hui" ? "jour" : "hier";
        bench.Fake.Answers["BrowseJournalAsync"] = _ => nothingRead ? new EngineException("journal occupé") : new JournalListing([.. bench.Sessions.Where(s => s.Id != busy)], 1);
        await finish();
        await Settled();

        Assert.Empty(bench.Questions);
        Assert.Empty(_undone);
        Assert.Equal(NothingUndone, model.FixReport);
        await ClickAsync(model.RefreshJournalCommand);
        Assert.Equal(NothingUndone, model.FixReport);

        bench.Fake.Answers["BrowseJournalAsync"] = read;
        await ClickAsync(model.RefreshJournalCommand);
        Assert.Equal(string.Empty, model.FixReport);
        Assert.Equal(usual, UsualQuestion(bench, Button()));
    });

    /// <summary>Une autre séance manque à cette lecture ; celle qui était demandée, elle, y est, et elle est déjà annulée.</summary>
    [Fact]
    public void A_session_read_again_as_undone_is_called_so_even_when_another_one_is_missing() => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var finish = await StartAsync(bench, Work.Audit);
        Shown(bench, "hier").RevertCommand.Execute(null);
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([Undone(bench.Sessions.Single(s => s.Id == "hier"))], 1);

        await finish();
        await Settled();

        Assert.Empty(bench.Questions);
        Assert.StartsWith("Rien de plus à annuler : ", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    /// <summary>« Tout annuler d'aujourd'hui » cliqué avant minuit, pendant un audit qui finit après : la demande garde son jour, et la question en dit la date.</summary>
    [Fact]
    public void Undoing_today_keeps_the_day_of_the_click_after_midnight() => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        var finish = await StartAsync(bench, Work.Audit);
        model.RevertTodayCommand.Execute(null);
        var day = model.Today();
        model.Today = () => day.AddDays(1);
        bench.Sessions.Add(Session("lendemain", -1, "M06.f"));

        await finish();
        await Settled();

        var question = Assert.Single(bench.Questions);
        Assert.Equal("Annuler ?", question.Title);
        Assert.StartsWith("MAUS va remettre les valeurs d'origine de la séance de corrections du " + day.ToString("d", Texts.Culture) + ".", question.Message, StringComparison.Ordinal);
        await Idle(bench);
        Assert.Equal(["jour"], _undone);
    });

    /// <summary>« Refermer les droits » pendant l'attente : la question ferait redemander l'accord de Windows, que personne ne vient de vouloir.</summary>
    [Fact]
    public void Closing_the_rights_drops_the_kept_undo_and_says_how_to_go_on() => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var finish = await StartAsync(bench, Work.Audit);
        Shown(bench, "hier").RevertCommand.Execute(null);
        bench.ViewModel.CanReadJournalSilently = () => false;

        await finish();
        await Settled();

        Assert.Empty(bench.Questions);
        Assert.Empty(_undone);
        Assert.Equal("Pour annuler, cliquez d'abord sur « Toutes les fonctionnalités », en haut de la fenêtre.", bench.ViewModel.FixReport);
    });

    /// <summary>MAUS fermé, la demande gardée est oubliée : la question de fermeture le dit, sinon « rien n'est perdu » serait faux.</summary>
    [Theory]
    [InlineData(Work.Fixes)]
    [InlineData(Work.FixesCheck)]
    [InlineData(Work.Undo)]
    [InlineData(Work.UndoCheck)]
    public void Closing_says_that_the_kept_undo_will_be_forgotten(Work work) => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        string[] Closing() => Assert.Single(model.ClosingQuestions(windowsIsEnding: false)).Split(Environment.NewLine + Environment.NewLine);
        var finish = await StartAsync(bench, work);
        var usual = Closing();
        Assert.Equal("Fermer quand même ?", usual[^1]);
        Assert.Equal(2, usual.Length);

        Shown(bench, "hier").RevertCommand.Execute(null);
        Assert.Equal([usual[0], "Votre dernière demande d'annulation, gardée pour la fin, sera oubliée : elle n'annulera rien.", usual[1]], Closing());

        // Page quittée : la demande est déjà tombée, il n'y a plus rien à en dire.
        model.SelectedTab = MainViewModel.TabFixes;
        Assert.Equal(usual, Closing());
        await finish();
    });

    /// <summary>« Fermer MAUS ? » est ouverte quand le travail finit : la question gardée attend son tour, ou tombe avec MAUS.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_kept_undo_waits_until_the_other_question_is_closed(bool closed) => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var finish = await StartAsync(bench, Work.Audit);
        Shown(bench, "hier").RevertCommand.Execute(null);
        ComponentDispatcher.PushModal();

        await finish();
        await Settled();
        Assert.Empty(bench.Questions);

        ComponentDispatcher.PopModal();
        if (closed)
        {
            bench.ViewModel.Shutdown();
        }

        await Settled();
        Assert.Equal(closed ? 0 : 1, bench.Questions.Count);
        await Idle(bench);
        Assert.Equal(closed ? [] : ["hier"], _undone);
    });

    /// <summary>Un audit est reparti derrière cette autre question : la phrase revient, et la demande attend aussi la fin de cet audit.</summary>
    [Fact]
    public void The_kept_undo_also_waits_for_an_audit_started_behind_the_other_question() => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var finish = await StartAsync(bench, Work.Audit);
        Shown(bench, "hier").RevertCommand.Execute(null);
        ComponentDispatcher.PushModal();
        await finish();
        await Settled();

        finish = await StartAsync(bench, Work.Audit);
        ComponentDispatcher.PopModal();
        await Settled();
        Assert.Equal("Audit en cours : attendez qu'il soit fini avant d'annuler. " + Kept, bench.ViewModel.FixReport);
        Assert.Empty(bench.Questions);

        await finish();
        await Settled();
        Assert.Single(bench.Questions);
        await Idle(bench);
        Assert.Equal(["hier"], _undone);
    });

    [Theory]
    [InlineData(false, "jour, hier, avant")]
    [InlineData(true, "jour")]
    public void Undoing_everything_is_kept_like_a_single_session(bool today, string undone) => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        var button = today ? model.RevertTodayCommand : model.RevertEverythingCommand;
        var usual = UsualQuestion(bench, button);
        var finish = await StartAsync(bench, Work.Audit);
        button.Execute(null);
        Assert.EndsWith(Kept, model.FixReport, StringComparison.Ordinal);

        await finish();
        await Settled();
        Assert.Equal(usual, Assert.Single(bench.Questions));
        await Idle(bench);
        Assert.Equal(undone, string.Join(", ", _undone));
    });

    /// <summary>Un audit part derrière la question « Annuler ? » : le oui ne vaut plus pour après, la question revient à la fin de cet audit.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_yes_given_while_an_audit_starts_is_asked_again(bool everything) => UiThread.Run(async () =>
    {
        using var bench = await OnHistoryAsync();
        var model = bench.ViewModel;
        var release = Hold<AuditRun>(bench, "RunAuditAsync");
        Task? running = null;
        bench.Answer = (_, _) =>
        {
            running ??= model.RunAuditAsync();
            return true;
        };

        (everything ? model.RevertEverythingCommand : Shown(bench, "hier").RevertCommand).Execute(null);
        Assert.EndsWith(Kept, model.FixReport, StringComparison.Ordinal);
        Assert.Empty(_undone);

        release();
        await running!;
        await Settled();
        Assert.Equal(2, bench.Questions.Count);
        Assert.Equal(bench.Questions[0], bench.Questions[1]);
        await Idle(bench);
        Assert.Equal(everything ? 3 : 1, _undone.Count);
    });

    /// <summary>« Annuler » de l'accueil simple garde sa réponse : « attendez », sans rien promettre, et aucune question ne vient ensuite.</summary>
    [Fact]
    public void The_simple_home_still_only_says_to_wait() => UiThread.Run(async () =>
    {
        var before = AppearanceManager.Current;
        AppearanceManager.Apply(before with { TechnicianMode = false, RestartPendingSince = null });
        try
        {
            using var bench = await OnHistoryAsync();
            var model = bench.ViewModel;
            var home = model.SimpleHome;
            model.HasRepairRights = () => true;
            model.SelectedTab = MainViewModel.TabHome;
            await home.Prepare!(SimpleFamily.Optimize);
            await home.Apply!(SimpleFamily.Optimize, [.. home.ConfirmLines]);
            Assert.True(home.CanUndo);
            var finish = await StartAsync(bench, Work.Audit);

            await home.Undo!();
            Assert.StartsWith("Audit en cours : attendez qu'il soit fini avant d'annuler.", home.Notice, StringComparison.Ordinal);
            Assert.DoesNotContain(Kept, home.Notice, StringComparison.Ordinal);

            await finish();
            await Settled();
            Assert.Empty(bench.Questions);
            Assert.Empty(_undone);
        }
        finally
        {
            AppearanceManager.Apply(before);
        }
    });
}
