using System.IO;
using Maus.App.ViewModels.Workshop;
using Maus.Core.Engine.Broker;
using Maus.Core.Workshop.Benchmark;

namespace Maus.App.Tests;

/// <summary>Un lancement du benchmark, du bouton jusqu'à ce que la page affiche. Le moteur est un faux : aucun vrai benchmark.</summary>
public sealed class BenchmarkRunTests : IDisposable
{
    public BenchmarkRunTests() => Forget();

    public void Dispose() => Forget();

    /// <summary>L'historique du dossier d'essai, partagé par tous les essais.</summary>
    private static void Forget() => File.Delete(BenchmarkHistoryStore.CreateDefault().FilePath);

    private static BenchmarkReport Pass(string? error = null) => new()
    {
        Date = DateTimeOffset.Now,
        Edition = BenchmarkScoring.CurrentEdition,
        Api = "Direct3D 12",
        Gpu = "Carte A",
        Cpu = "Processeur A",
        Threads = 8,
        RenderResolution = "1920×1080",
        DisplayResolution = "1920×1080",
        Tests = [new BenchmarkTestResult("ring", "gpu", 60, "images/s", 9000)],
        GpuScore = 9000,
        CpuScore = 9000,
        OverallScore = 9000,
        Completed = error is null,
        Error = error,
    };

    /// <summary>Lance le benchmark contre un moteur qui répond ainsi, attend sa fin, et rend la page.</summary>
    private static async Task<WorkshopViewModel> RunAsync(TestBench bench, Func<object> answer, bool privileged = false)
    {
        var ended = new List<string>();
        var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { ReadDrives = () => [], TestEnded = ended.Add, IsPrivileged = () => privileged };
        bench.Fake.Answers["RunBenchmarkAsync"] = _ =>
        {
            Assert.True(workshop.IsBenchmarkRunning);
            return answer();
        };

        // La page est ouverte : elle a déjà lu l'historique, à côté, avant qu'on puisse cliquer.
        var read = new TaskCompletionSource();
        workshop.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(workshop.HasBenchmark))
            {
                read.TrySetResult();
            }
        };
        Assert.False(workshop.HasBenchmark);
        await read.Task;

        workshop.StartBenchmarkCommand.Execute(null);
        for (var wait = 0; wait < 200 && ended.Count == 0; wait++)
        {
            await Task.Delay(20);
        }

        Assert.Single(ended);
        Assert.False(workshop.IsBenchmarkRunning);
        Assert.Single(bench.Fake.Calls, "RunBenchmarkAsync");
        return workshop;
    }

    [Fact]
    public void A_finished_pass_shows_its_score_and_stays_in_the_history() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = await RunAsync(bench, () => new BenchmarkOutcome(0, Pass()));

        Assert.True(workshop.HasBenchmark);
        Assert.Equal(BenchmarkTexts.Points(9000), workshop.BenchmarkOverall);
        Assert.Empty(workshop.BenchmarkStatus);
        Assert.Single(BenchmarkHistoryStore.CreateDefault().Load());
    });

    /// <summary>3 = carte perdue, 5 = arrêt de sécurité, 6 = mesure interrompue, 9 = mémoire pleine, 4 = toute autre panne : chacun sa phrase, et ce qui a été mesuré est gardé.</summary>
    [Theory]
    [InlineData(3, "La carte graphique a cessé de répondre pendant le benchmark")]
    [InlineData(4, "Le benchmark s'est arrêté avant la fin. raison de cette passe")]
    [InlineData(5, "raison de cette passe")]
    [InlineData(6, "Le benchmark s'est arrêté avant la fin. raison de cette passe")]
    [InlineData(9, "Le benchmark s'est arrêté avant la fin. raison de cette passe")]
    public void A_pass_that_stops_says_why_and_keeps_what_was_measured(int code, string start) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = await RunAsync(bench, () => new BenchmarkOutcome(code, Pass("raison de cette passe")));

        Assert.StartsWith(start, workshop.BenchmarkStatus, StringComparison.Ordinal);
        Assert.Contains("mesure incomplète", workshop.BenchmarkWhen, StringComparison.Ordinal);
        Assert.False(Assert.Single(BenchmarkHistoryStore.CreateDefault().Load()).Completed);
    });

    /// <summary>PC mis en veille ou mémoire pleine pendant le premier test : aucune passe n'est rendue, et la page dit quand même ce qui s'est passé.</summary>
    [Theory]
    [InlineData(BenchmarkOutcome.Interrupted)]
    [InlineData(BenchmarkOutcome.MemoryFull)]
    public void A_pass_stopped_before_its_first_result_blames_no_setting(int code) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = await RunAsync(bench, () => new BenchmarkOutcome(code));

        Assert.Equal("Le benchmark s'est arrêté avant la fin. " + (code == BenchmarkOutcome.MemoryFull ? BenchmarkTexts.MemoryFull : BenchmarkTexts.MeasureInterrupted), workshop.BenchmarkStatus);
        Assert.DoesNotContain("DirectX", workshop.BenchmarkStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("réinstallez", workshop.BenchmarkStatus, StringComparison.Ordinal);
        Assert.False(workshop.HasBenchmark);
    });

    /// <summary>Une fenêtre avec les droits administrateur n'écrit pas dans les fichiers de la personne : elle le dit, à la suite du reste.</summary>
    [Theory]
    [InlineData(0, null, "MAUS a été lancé en administrateur")]
    [InlineData(5, "raison de cette passe", "raison de cette passe MAUS a été lancé en administrateur")]
    public void A_pass_that_is_not_kept_says_so(int code, string? error, string start) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = await RunAsync(bench, () => new BenchmarkOutcome(code, Pass(error)), privileged: true);

        Assert.StartsWith(start, workshop.BenchmarkStatus, StringComparison.Ordinal);
        Assert.Contains("n'est pas gardée", workshop.BenchmarkStatus, StringComparison.Ordinal);
        Assert.Empty(BenchmarkHistoryStore.CreateDefault().Load());
    });

    [Fact]
    public void A_benchmark_that_cannot_start_gives_the_button_back() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = await RunAsync(bench, () => new System.ComponentModel.Win32Exception(2));

        Assert.StartsWith("Le benchmark n'a pas pu démarrer : ", workshop.BenchmarkStatus, StringComparison.Ordinal);
        Assert.False(workshop.HasBenchmark);
    });

    /// <summary>Un seul benchmark à la fois : pendant une passe, le bouton de la démonstration ne lance rien.</summary>
    [Fact]
    public void Only_one_benchmark_runs_at_a_time() => UiThread.Run(async () =>
    {
        using var suite = BenchmarkSuite.Try(BenchmarkSuite.Former);
        using var bench = new TestBench();
        var ended = new List<string>();
        var end = new TaskCompletionSource<BenchmarkOutcome>();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { ReadDrives = () => [], TestEnded = ended.Add, IsPrivileged = () => false };
        bench.Fake.Answers["RunBenchmarkAsync"] = _ => end.Task;

        workshop.StartBenchmarkCommand.Execute(null);
        Assert.True(workshop.IsBenchmarkRunning);
        workshop.StartBenchmarkDemonstrationCommand.Execute(null);
        Assert.Single(bench.Fake.Calls, "RunBenchmarkAsync");

        end.SetResult(new BenchmarkOutcome(0, Pass()));
        for (var wait = 0; wait < 200 && ended.Count == 0; wait++)
        {
            await Task.Delay(20);
        }

        Assert.Single(ended);
        Assert.False(workshop.IsBenchmarkRunning);
    });
}
