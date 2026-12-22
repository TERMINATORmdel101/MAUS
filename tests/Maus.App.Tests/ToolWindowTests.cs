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
