using System.Windows;
using System.Windows.Controls;
using Maus.App.Views;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Platform;

namespace Maus.App.Tests;

/// <summary>Suivi d'un outil de Windows : le fermer trop tôt ne le perd pas, et sa barre ne se remplit que si l'outil a fini.</summary>
public sealed class ToolWindowTests
{
    private static ProgressBar Bar(ToolWindow window) => ((Panel)window.Content).Children.OfType<ProgressBar>().Single();

    [Fact]
    public void Closing_before_the_end_only_hides_the_window() => UiThread.Run(() =>
    {
        var changes = new List<ToolWindow?>();
        var closed = false;
        var window = new ToolWindow("Réparation de Windows", changes.Add);
        window.Closed += (_, _) => closed = true;

        window.Close();
        Assert.Same(window, Assert.Single(changes));
        Assert.False(closed);

        // L'outil a fini pendant qu'elle était cachée : elle n'est plus proposée et se ferme pour de bon.
        window.Finish("Terminé", completed: true);
        Assert.Null(changes[^1]);
        Assert.True(closed);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_hidden_window_comes_back_even_if_it_was_minimized() => UiThread.Run(() =>
    {
        var changes = new List<ToolWindow?>();
        var window = new ToolWindow("Réparation de Windows", changes.Add)
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -4000,
            WindowState = WindowState.Minimized,
        };
        window.Close();
        Assert.False(window.IsVisible);

        window.Reopen();

        Assert.True(window.IsVisible);
        Assert.Equal(WindowState.Normal, window.WindowState);
        Assert.Null(changes[^1]);

        // Revenue à l'écran, elle y reste avec le résultat, jusqu'à ce que la personne la ferme.
        window.Finish("Terminé", completed: true);
        Assert.True(window.IsVisible);
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public void Closing_after_the_end_really_closes_the_window() => UiThread.Run(() =>
    {
        var closed = false;
        var window = new ToolWindow("Réparation de Windows", _ => { });
        window.Closed += (_, _) => closed = true;

        window.Finish("Terminé", completed: true);
        Assert.False(closed);
        window.Close();

        Assert.True(closed);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_bar_is_full_only_when_the_tool_has_finished() => UiThread.Run(() =>
    {
        var stopped = new ToolWindow("Réparation de Windows");
        stopped.Add("[====  45.0%  ]");
        stopped.Finish("Arrêté", completed: false);
        Assert.Equal(45, Bar(stopped).Value);
        Assert.False(Bar(stopped).IsIndeterminate);

        var finished = new ToolWindow("Réparation de Windows");
        finished.Add("[====  45.0%  ]");
        finished.Finish("Terminé", completed: true);
        Assert.Equal(100, Bar(finished).Value);
        return Task.CompletedTask;
    });

    private sealed class HandClock : TimeProvider
    {
        public TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }

    /// <summary>L'outil peut se taire plusieurs minutes : la fenêtre dit depuis quand il travaille et depuis quand il n'a rien écrit, sans l'annoncer.</summary>
    [Fact]
    public void The_window_says_how_long_the_tool_has_been_working_and_silent() => UiThread.Run(() =>
    {
        var clock = new HandClock();
        var window = new ToolWindow("Réparation de Windows", clock: clock);
        var elapsed = ((Panel)window.Content).Children.OfType<TextBlock>().Single();
        Assert.Equal(System.Windows.Automation.AutomationLiveSetting.Off, System.Windows.Automation.AutomationProperties.GetLiveSetting(elapsed));
        void At(double minutes)
        {
            clock.Now = TimeSpan.FromMinutes(minutes);
            window.ShowElapsed();
        }

        window.Add("[====  45.0%  ]");
        At(0.5);
        Assert.Equal(string.Empty, elapsed.Text);
        At(1);
        Assert.Equal("En cours depuis 1 min, dernier message de l'outil il y a 1 min.", elapsed.Text);
        At(4);
        Assert.Equal("En cours depuis 4 min, dernier message de l'outil il y a 4 min.", elapsed.Text);

        // Un message arrive : la phrase suit tout de suite, sans attendre la minute.
        window.Add("[====  46.0%  ]");
        Assert.Equal("En cours depuis 4 min.", elapsed.Text);
        At(6);
        Assert.Equal("En cours depuis 6 min, dernier message de l'outil il y a 2 min.", elapsed.Text);

        window.Finish("Terminé", completed: true);
        Assert.Equal(string.Empty, elapsed.Text);
        window.Close();
        return Task.CompletedTask;
    });

    /// <summary>Aucune ligne n'arrive : la durée apparaît et avance d'elle-même, puis plus rien ne tourne une fois l'outil fini ou la fenêtre fermée.</summary>
    [Fact]
    public void The_duration_moves_on_its_own_until_the_end_or_the_closing() => UiThread.Run(async () =>
    {
        var clock = new HandClock();
        ToolWindow Open() => new("Réparation de Windows", clock: clock, refresh: TimeSpan.FromMilliseconds(5));
        var finished = Open();
        var elapsed = ((Panel)finished.Content).Children.OfType<TextBlock>().Single();

        clock.Now = TimeSpan.FromMinutes(3);
        await Until(() => elapsed.Text == "En cours depuis 3 min, dernier message de l'outil il y a 3 min.");
        clock.Now = TimeSpan.FromMinutes(4);
        await Until(() => elapsed.Text == "En cours depuis 4 min, dernier message de l'outil il y a 4 min.");
        Assert.True(finished.IsTiming);
        finished.Finish("Terminé", completed: true);
        Assert.False(finished.IsTiming);
        finished.Close();

        var closed = Open();
        Assert.True(closed.IsTiming);
        closed.Close();
        Assert.False(closed.IsTiming);
    });

    /// <summary>La réparation demande un redémarrage : MAUS rouvert, ses messages se lisent encore, et le rapport du jour les reprend.</summary>
    [Fact]
    public void The_result_of_a_repair_is_still_there_when_maus_opens_again() => UiThread.Run(async () =>
    {
        using var bench = new TestBench { ReportPath = Path.Combine(Path.GetTempPath(), "maus-reparation-" + Guid.NewGuid().ToString("N") + ".html") };
        Assert.False(bench.ViewModel.HasLastRepair);
        bench.Fake.Answers["RunToolAsync"] = _ => new ToolOutcome(false, "Rien n'a démarré.");
        bench.ViewModel.RepairWindowsCommand.Execute(null);
        await Until(() => bench.ViewModel.RepairWindowsCommand.CanExecute(null));
        Assert.False(File.Exists(bench.RepairsPath));

        bench.Fake.Answers["RunToolAsync"] = _ => new ToolOutcome(true, "DISM : réussi." + Environment.NewLine + "SFC : fichiers non réparés.");
        bench.ViewModel.RepairWindowsCommand.Execute(null);
        await Until(() => bench.ViewModel.HasLastRepair);

        var again = bench.Reopen();
        await Until(() => again.HasLastRepair);
        Assert.StartsWith("Dernière réparation de Windows : ", again.LastRepairLabel, StringComparison.Ordinal);
        Assert.Equal(TestBench.Shown("DISM : réussi." + Environment.NewLine + "SFC : fichiers non réparés."), again.RepairsText);

        await bench.ViewModel.RunAuditAsync();
        try
        {
            bench.ViewModel.SaveReportCommand.Execute(null);
            await Until(() => bench.ViewModel.SaveReportCommand.CanExecute(null));
            Assert.Contains("<td>Réparation de Windows</td><td>DISM : réussi.<br>SFC : fichiers non réparés.</td>", await TestBench.ReportWordsAsync(bench.ReportPath), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(bench.ReportPath);
        }
    });

    /// <summary>Une réparation d'un autre jour se lit dans la page Corrections ; le rapport d'aujourd'hui ne reprend que celles d'aujourd'hui.</summary>
    [Fact]
    public void Only_the_repairs_of_the_day_are_in_the_report() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ReportPath = Path.Combine(bench.Folder, "rapport.html");
        var store = new Maus.Core.Follow.RepairRunStore(bench.RepairsPath);
        store.Add(new(DateTimeOffset.Now.AddDays(-5), "SFC : ancienne."));
        store.Add(new(DateTimeOffset.Now, "SFC : récente."));
        var again = bench.Reopen();
        await Until(() => again.HasLastRepair);

        await again.RunAuditAsync();
        again.SaveReportCommand.Execute(null);
        await Until(() => again.SaveReportCommand.CanExecute(null));

        Assert.Contains(TestBench.Shown("SFC : ancienne."), again.RepairsText, StringComparison.Ordinal);
        var html = await TestBench.ReportWordsAsync(bench.ReportPath);
        Assert.Contains("SFC : récente.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("SFC : ancienne.", html, StringComparison.Ordinal);
    });

    /// <summary>winget travaille dans sa fenêtre : le rapport dit combien de logiciels lui ont été confiés, et que le résultat n'est pas connu.</summary>
    [Fact]
    public void Software_updates_are_in_the_report_without_any_verdict() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.ReportPath = Path.Combine(bench.Folder, "rapport.html");
        Maus.Core.Modules.M20Software.SoftwareUpdate[] updates = [new("Logiciel A", "A.A", "1", "2"), new("Logiciel B", "B.B", "1", "2"), new("Logiciel C", "C.C", "1", "2")];
        bench.SoftwareList = () => new(true, updates);
        bench.PickSoftware = all => all;
        async Task UpdateAsync(bool ran)
        {
            bench.ViewModel.StartSoftwareUpdates = _ => (new ToolOutcome(ran, "Rien ne s'est ouvert."), 2);
            bench.ViewModel.UpdateSoftwareCommand.Execute(null);
            await Until(() => bench.ViewModel.UpdateSoftwareCommand.CanExecute(null));
        }

        async Task<string> ReportAsync()
        {
            await bench.ViewModel.RunAuditAsync();
            bench.ViewModel.SaveReportCommand.Execute(null);
            await Until(() => bench.ViewModel.SaveReportCommand.CanExecute(null));
            return await TestBench.ReportWordsAsync(bench.ReportPath!);
        }

        await UpdateAsync(ran: false);
        Assert.DoesNotContain("Actions lancées avec MAUS", await ReportAsync(), StringComparison.Ordinal);

        // Trois choisis, deux confiés à winget : c'est ce que disent l'écran et le rapport.
        await UpdateAsync(ran: true);
        Assert.Contains("Mise à jour de 2 logiciels lancée", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.Contains("<td>Mise à jour de 2 logiciels</td><td>Lancée dans une fenêtre de commande. MAUS n&#39;en connaît pas le résultat.</td>", await ReportAsync(), StringComparison.Ordinal);
    });

    /// <summary>Le résultat ne peut pas être gardé : la réparation finit comme d'habitude, et son résultat reste lisible jusqu'à la fermeture.</summary>
    [Fact]
    public void A_result_that_cannot_be_written_does_not_disturb_the_repair() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        Directory.CreateDirectory(bench.RepairsPath);
        bench.Fake.Answers["RunToolAsync"] = _ => new ToolOutcome(true, "SFC : fini.");

        bench.ViewModel.RepairWindowsCommand.Execute(null);
        await Until(() => bench.ViewModel.HasLastRepair);

        Assert.Contains("SFC : fini.", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.Equal(TestBench.Shown("SFC : fini."), bench.ViewModel.RepairsText);
    });

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    [Fact]
    public void The_pc_stays_awake_during_a_repair_and_its_result_goes_to_the_fixes_page() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var finish = new TaskCompletionSource<ToolOutcome>();
        bench.Fake.Answers["RunToolAsync"] = _ => finish.Task;

        bench.ViewModel.RepairWindowsCommand.Execute(null);
        Assert.True(KeepAwake.IsHeld);
        Assert.False(bench.ViewModel.CanReviewRepair);

        finish.SetResult(new ToolOutcome(true, "SFC : aucun fichier abîmé."));
        await Task.Delay(50);

        Assert.False(KeepAwake.IsHeld);
        Assert.Contains("SFC : aucun fichier abîmé.", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void The_repair_says_that_its_window_can_be_closed_but_not_maus_nor_the_pc() => UiThread.Run(() =>
    {
        using var bench = new TestBench { Answer = (_, _) => false };
        bench.ViewModel.RepairWindowsCommand.Execute(null);

        var question = Assert.Single(bench.Questions).Message;
        var intro = Maus.Core.Modules.M02Repair.RepairConsole.Intro;
        foreach (var text in new[] { question, intro })
        {
            Assert.DoesNotContain("ne fermez pas", text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("ne quittez pas MAUS", text, StringComparison.Ordinal);
        }

        Assert.Contains("la réparation continuera", question, StringComparison.Ordinal);
        Assert.Contains("la réparation continue", intro, StringComparison.Ordinal);
        Assert.Contains("n'éteignez pas le PC", intro, StringComparison.Ordinal);

        // Le bouton nommé est bien celui de la page Corrections.
        Assert.Contains("« " + Ui.ReviewRepair + " »", intro, StringComparison.Ordinal);
        Assert.DoesNotContain("RunToolAsync", bench.Fake.Calls);
        return Task.CompletedTask;
    });

    /// <summary>La réparation peut finir pendant des corrections : leur compte rendu ne doit pas faire disparaître son résultat.</summary>
    [Fact]
    public void The_result_of_a_repair_that_ends_during_fixes_stays_in_their_report() => UiThread.Run(async () =>
    {
        const string Verdict = "SFC : aucun fichier abîmé.";
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        bench.Plan.Add(TestBench.Change("M06.a"));
        var repair = new TaskCompletionSource<ToolOutcome>();
        var fixes = new TaskCompletionSource<ApplyResult>();
        bench.Fake.Answers["RunToolAsync"] = _ => repair.Task;
        bench.Fake.Answers["ApplyAsync"] = _ => fixes.Task;
        await bench.ViewModel.RunAuditAsync();

        bench.ViewModel.RepairWindowsCommand.Execute(null);
        bench.ViewModel.ApplyCommand.Execute(null);
        Assert.True(bench.ViewModel.IsApplying);
        repair.SetResult(new ToolOutcome(true, Verdict));
        await Task.Delay(50);
        fixes.SetResult(new ApplyResult(null, [new ChangeOutcome("M06.a", "M06.a", ChangeStatus.Applied, "fait")], null));
        for (var i = 0; i < 200 && bench.ViewModel.IsApplying; i++)
        {
            await Task.Delay(10);
        }

        Assert.False(bench.ViewModel.IsApplying);
        Assert.Contains("M06.a", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.Equal(2, bench.ViewModel.FixReport.Split(Verdict).Length);
    });
}
