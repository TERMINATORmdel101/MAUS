using System.Reflection;
using System.Windows;
using Maus.App.Appearance;
using Maus.App.ViewModels;
using Maus.App.ViewModels.Workshop;
using Maus.App.Views;
using Maus.Core;
using Maus.Core.Engine.Broker;
using Maus.Core.Follow;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.Tests;

/// <summary>Carte de l'accueil après un écran bleu ou un arrêt brutal. Le plantage est toujours inventé : le journal de ce PC n'est pas ouvert.</summary>
public sealed class LastCrashCardTests
{
    private static readonly DateTime Yesterday = DateTime.Now.AddDays(-1);

    private static LastCrash BlueScreen(long? code) => new(Yesterday, CrashTimelineKind.BlueScreen, code);

    private static async Task ShowAsync(MainViewModel model, TestBench bench, LastCrash? crash, bool firstOpening = false)
    {
        model.LastCrashSource = () => crash;
        await model.ShowLastCrashAsync(bench.Store.Load(), firstOpening);
    }

    /// <summary>« J'ai compris » s'enregistre sans être attendu : attendu ici.</summary>
    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public void Without_a_crash_nothing_shows_and_nothing_is_saved() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();

        await ShowAsync(bench.ViewModel, bench, null);

        Assert.False(bench.ViewModel.ShowLastCrash);
        Assert.Empty(bench.ViewModel.Announcement);
        Assert.Null(bench.Store.Load().LastCrashUnderstood);
    });

    [Fact]
    public void After_a_blue_screen_the_card_says_what_when_a_lead_and_the_first_step() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        var verdict = (model.SimpleHome.Verdict, model.ScoreText, model.StatusText);
        var thread = Environment.CurrentManagedThreadId;
        var read = thread;
        var crash = BlueScreen(0x1A);
        model.LastCrashSource = () =>
        {
            read = Environment.CurrentManagedThreadId;
            return crash;
        };

        await model.ShowLastCrashAsync(bench.Store.Load(), firstOpening: false);

        Assert.True(model.ShowLastCrash);
        Assert.NotEqual(thread, read);
        Assert.Equal("Votre PC a eu un écran bleu", model.LastCrashTitle);
        Assert.Contains(Yesterday.ToString("g", Culture), model.LastCrashWhen, StringComparison.Ordinal);
        Assert.Contains("0x0000001A", model.LastCrashWhen, StringComparison.Ordinal);
        Assert.Contains("mémoire vive", model.LastCrashCause, StringComparison.Ordinal);
        Assert.EndsWith(ShownText.For(LastCrash.Caution)!, model.LastCrashCause, StringComparison.Ordinal);
        Assert.Equal(ShownText.For(crash.FirstStep), model.LastCrashFirstStep);
        Assert.Equal("Ouvrir le test de la mémoire vive", model.LastCrashToolLabel);

        // Le lecteur d'écran l'entend, et rien d'autre ne bouge : ni verdict, ni score, ni phrase d'état, ni demande au moteur.
        Assert.StartsWith("Votre PC a eu un écran bleu. ", model.Announcement, StringComparison.Ordinal);
        Assert.Equal(verdict, (model.SimpleHome.Verdict, model.ScoreText, model.StatusText));
        Assert.Empty(bench.Fake.Calls);
        Assert.Empty(bench.Questions);
    });

    [Fact]
    public void An_unknown_code_gives_no_lead_so_nothing_is_called_one() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();

        await ShowAsync(bench.ViewModel, bench, BlueScreen(null));

        Assert.True(bench.ViewModel.ShowLastCrash);
        Assert.DoesNotContain(ShownText.For(LastCrash.Caution)!, bench.ViewModel.LastCrashCause, StringComparison.Ordinal);
    });

    [Fact]
    public void Understood_removes_the_card_until_the_next_crash() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        await ShowAsync(bench.ViewModel, bench, BlueScreen(0x1A));

        bench.ViewModel.DismissLastCrashCommand.Execute(null);

        Assert.False(bench.ViewModel.ShowLastCrash);
        await WaitForAsync(() => bench.Store.Load().LastCrashUnderstood is not null);

        var next = bench.Reopen();
        await ShowAsync(next, bench, BlueScreen(0x1A));
        Assert.False(next.ShowLastCrash);

        await ShowAsync(next, bench, new LastCrash(Yesterday.AddHours(2), CrashTimelineKind.UnexpectedShutdown));
        Assert.True(next.ShowLastCrash);
        Assert.Equal("Votre PC s'est arrêté sans que Windows se ferme", next.LastCrashTitle);
    });

    [Fact]
    public void At_the_very_first_opening_an_old_crash_is_noted_in_silence() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();

        await ShowAsync(bench.ViewModel, bench, new LastCrash(DateTime.Now.AddDays(-20), CrashTimelineKind.BlueScreen, 0x1A), firstOpening: true);

        Assert.False(bench.ViewModel.ShowLastCrash);
        await WaitForAsync(() => bench.Store.Load().LastCrashUnderstood is not null);
    });

    [Theory]
    [InlineData(0x1AL, MainViewModel.TabWorkshop, WorkshopViewModel.SectionTests)]
    [InlineData(0xD1L, MainViewModel.TabWorkshop, WorkshopViewModel.SectionDrivers)]
    [InlineData(0x124L, MainViewModel.TabWorkshop, WorkshopViewModel.SectionLive)]
    [InlineData(0x7AL, MainViewModel.TabFindings, null)]
    [InlineData(null, MainViewModel.TabFollow, null)]
    public void The_button_opens_the_place_that_helps_and_the_card_stays(long? code, int tab, int? section) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        await model.RunAuditAsync();
        await ShowAsync(model, bench, BlueScreen(code));

        model.OpenLastCrashToolCommand.Execute(null);

        Assert.Equal(tab, model.SelectedTab);
        if (section is { } expected)
        {
            Assert.Equal(expected, model.Workshop.Section);
        }

        Assert.Equal(code == 0x1A, model.Workshop.ShowRamTests);
        Assert.True(model.ShowLastCrash);
        Assert.Empty(bench.Questions);
        if (code == 0x7A)
        {
            Assert.Equal("M11", model.SelectedModule?.Id);

            // Des disques sains sont conformes : sans la case cochée, la page ouverte ne les montrerait pas.
            Assert.True(model.ShowConforming);
        }
    });

    [Fact]
    public void Repairing_windows_still_asks_first() => UiThread.Run(async () =>
    {
        using var bench = new TestBench { Answer = (_, _) => false };
        await ShowAsync(bench.ViewModel, bench, BlueScreen(0xEF));

        bench.ViewModel.OpenLastCrashToolCommand.Execute(null);
        await WaitForAsync(() => bench.Questions.Count > 0);

        Assert.Equal("Réparer les fichiers de Windows ?", Assert.Single(bench.Questions).Title);
        Assert.Equal(MainViewModel.TabFixes, bench.ViewModel.SelectedTab);
        Assert.DoesNotContain("RunToolAsync", bench.Fake.Calls);
    });

    /// <summary>La réparation continue sans sa fenêtre et la carte est toujours là : le bouton ramène l'avancement, sans question ni second départ.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_repair_already_running_is_shown_and_not_started_twice(bool hidden) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        var repair = new TaskCompletionSource<ToolOutcome>();
        bench.Fake.Answers["RunToolAsync"] = _ => repair.Task;
        await ShowAsync(model, bench, BlueScreen(0xEF));
        model.OpenLastCrashToolCommand.Execute(null);
        await WaitForAsync(() => bench.Fake.Calls.Contains("RunToolAsync"));
        var window = new ToolWindow("Réparation de Windows", _ => { })
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -4000,
        };
        if (hidden)
        {
            typeof(MainViewModel).GetProperty("HiddenRepair", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(model, window);
        }

        model.SelectedTab = MainViewModel.TabHome;
        model.OpenLastCrashToolCommand.Execute(null);

        Assert.Equal(MainViewModel.TabFixes, model.SelectedTab);
        Assert.Equal(hidden, window.IsVisible);
        Assert.False(model.RepairWindowsCommand.CanExecute(null));
        Assert.Single(bench.Questions);
        Assert.Single(bench.Fake.Calls, c => c == "RunToolAsync");

        window.Finish("Terminé", completed: true);
        window.Close();
        repair.SetResult(new ToolOutcome(true, "SFC : aucun fichier abîmé."));
        await WaitForAsync(() => model.RepairWindowsCommand.CanExecute(null));
    });

    /// <summary>L'audit tourne déjà : le bouton qui le lancerait est grisé, et la carte ne dit plus qu'il n'est pas lancé.</summary>
    [Fact]
    public void During_the_audit_its_button_waits() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        var audit = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["RunAuditAsync"] = _ => audit.Task;
        await ShowAsync(model, bench, BlueScreen(0x7A));
        Assert.True(model.CanOpenLastCrashTool);
        List<string?> changed = [];
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        var running = model.RunAuditAsync();

        Assert.True(model.IsRunning);
        Assert.False(model.CanOpenLastCrashTool);
        Assert.Contains(nameof(model.CanOpenLastCrashTool), changed);
        Assert.DoesNotContain("pas encore lancé", model.LastCrashFirstStep, StringComparison.Ordinal);
        model.OpenLastCrashToolCommand.Execute(null);
        Assert.Single(bench.Fake.Calls, c => c == "RunAuditAsync");

        audit.SetResult(new AuditRun(bench.Snapshot, []));
        await running;
        Assert.True(model.CanOpenLastCrashTool);
        Assert.Equal("Voir l'état de mes disques", model.LastCrashToolLabel);
    });

    /// <summary>
    /// L'état des disques vient de l'audit : avant lui, le bouton le dit et le lance, au lieu d'ouvrir une page vide. L'accueil simple parle du
    /// test, comme son grand bouton ; changer d'accueil change aussi ces mots.
    /// </summary>
    [Theory]
    [InlineData(false, "Tester mon PC", "vient du test")]
    [InlineData(true, "Lancer l'audit", "vient de l'audit")]
    public void The_disks_are_read_by_the_audit_first(bool technician, string label, string said) => OnHome(!technician, async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        await ShowAsync(model, bench, BlueScreen(0x7A));
        Assert.NotEqual(label, model.LastCrashToolLabel);

        // Sans application, l'apparence change sans prévenir personne : l'essai prévient l'écran lui-même.
        List<string?> told = [];
        model.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        AppearanceManager.Apply(AppearanceManager.Current with { TechnicianMode = technician });
        typeof(MainViewModel).GetMethod("OnAppearanceChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(model, [null, EventArgs.Empty]);

        Assert.Contains(nameof(model.LastCrashToolLabel), told);
        Assert.Contains(nameof(model.LastCrashFirstStep), told);
        Assert.Contains(nameof(model.Symptoms), told);
        Assert.Equal(label, model.LastCrashToolLabel);
        Assert.Contains(said, model.LastCrashFirstStep, StringComparison.Ordinal);
        List<string?> changed = [];
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        model.OpenLastCrashToolCommand.Execute(null);
        await WaitForAsync(() => model.HasAudit && !model.IsRunning);

        Assert.Equal(MainViewModel.TabHome, model.SelectedTab);
        Assert.Equal("Voir l'état de mes disques", model.LastCrashToolLabel);
        Assert.DoesNotContain(said, model.LastCrashFirstStep, StringComparison.Ordinal);
        Assert.Contains(nameof(model.LastCrashToolLabel), changed);
    });

    /// <summary>L'accueil affiché, simple ou complet, vient des préférences d'affichage, communes à tous les essais.</summary>
    private static void OnHome(bool technician, Func<Task> test) => UiThread.Run(async () =>
    {
        var before = AppearanceManager.Current;
        AppearanceManager.Apply(before with { TechnicianMode = technician });
        try
        {
            await test();
        }
        finally
        {
            AppearanceManager.Apply(before);
        }
    });

    [Fact]
    public void A_maus_test_that_stopped_brutally_speaks_first() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        typeof(WorkshopViewModel).GetProperty(nameof(WorkshopViewModel.CrashNotice))!.SetValue(model.Workshop, "Le dernier test s'est arrêté brutalement.");

        await ShowAsync(model, bench, BlueScreen(0x1A));

        Assert.False(model.ShowLastCrash);
        Assert.Empty(model.Announcement);

        List<string?> changed = [];
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        typeof(WorkshopViewModel).GetProperty(nameof(WorkshopViewModel.CrashNotice))!.SetValue(model.Workshop, null);
        Assert.True(model.ShowLastCrash);
        Assert.Contains(nameof(model.ShowLastCrash), changed);
    });

    [Fact]
    public void Changing_the_language_keeps_the_card() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        await ShowAsync(bench.ViewModel, bench, BlueScreen(0x1A));

        var next = bench.Reopen();
        next.KeepMoreToolsOf(bench.ViewModel);

        Assert.True(next.ShowLastCrash);
        Assert.Empty(next.Announcement);
    });
}
