using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

public class CoreCycleTestTests
{
    private sealed class FakeTopology(int cores, bool pin = true) : ICoreTopology
    {
        public List<int> Pinned { get; } = [];

        public IReadOnlyList<CpuCore> Cores() => Enumerable.Range(0, cores).Select(i => new CpuCore(i, 0, 1UL << (2 * i), 0)).ToList();

        public bool PinCurrentThread(CpuCore core)
        {
            lock (Pinned)
            {
                Pinned.Add(core.Index);
            }

            return pin;
        }
    }

    private sealed class FakeCheckpoint : ICoreTestCheckpoint
    {
        public List<CoreTestCheckpoint> Saved { get; } = [];

        public CoreTestCheckpoint? Current { get; private set; }

        public CoreTestCheckpoint? Load() => Current;

        public void Save(CoreTestCheckpoint state)
        {
            Saved.Add(state);
            Current = state;
        }

        public void Clear() => Current = null;
    }

    private static readonly CoreCycleOptions Quick = new(TimeSpan.FromMilliseconds(250));

    [Fact]
    public void The_trace_keeps_the_name_of_the_test_and_an_older_trace_still_reads()
    {
        var folder = Directory.CreateTempSubdirectory("maus-trace").FullName;
        try
        {
            var path = Path.Combine(folder, "core-test.json");
            var file = new FileCoreTestCheckpoint(path);
            file.Save(new CoreTestCheckpoint(DateTimeOffset.UnixEpoch, -1, 0, 0, Test: TestTrace.Ram));
            Assert.Equal(TestTrace.Ram, file.Load()?.Test);
            Assert.InRange(file.Load()?.Uptime ?? -1, 1, Environment.TickCount64);
            Assert.Equal(Maus.Core.Platform.SessionUser.OpenedAt(), file.Load()?.SessionOpenedAt);

            File.WriteAllText(path, """{"StartedAt":"2026-11-01T12:00:00+00:00","Core":3,"Position":0,"CoreCount":8,"Phase":1}""");
            Assert.Equal(3, file.Load()?.Core);
            Assert.Null(file.Load()?.Test);
            Assert.Null(file.Load()?.Uptime);
            Assert.Null(file.Load()?.SessionOpenedAt);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Dates en heures comptées depuis le début du test ; durées de marche en heures.</summary>
    [Theory]
    // Horloge juste : redémarrage, puis MAUS fermé sans redémarrage, puis session fermée et rouverte sans redémarrage.
    [InlineData(5, 2, -2, 1, 1, true)]
    [InlineData(5, 9, -2, 1, 1, true)]
    [InlineData(5, 6, -2, -2, -5, false)]
    [InlineData(5, 7, -2, 1, -5, false)]
    // Horloge avancée pendant que Windows tourne : la même session le dit ; sans elle, rien ne tranche.
    [InlineData(5, 6, -2, -2, 48, false)]
    [InlineData(null, 6, null, -2, 48, null)]
    // Horloge en retard au démarrage, remise à l'heure ensuite : la durée de marche ou l'autre session le disent.
    [InlineData(5, 1, -2, -9000, 1, true)]
    [InlineData(5, 9, -2, -9000, 1, true)]
    [InlineData(null, 1, null, -9000, 1, null)]
    // Horloge restée en retard, et PC allumé plus longtemps qu'au moment du test : rien ne tranche.
    [InlineData(5, 9, -2, -9000, -9001, null)]
    // Trace plus ancienne, ou session illisible : le démarrage calculé répond.
    [InlineData(null, 1, null, 1, 1, true)]
    [InlineData(null, 6, null, -2, -5, false)]
    [InlineData(5, 9, -2, null, 1, true)]
    [InlineData(5, 9, -2, null, -5, false)]
    public void A_restart_is_told_from_a_clock_that_moved(int? uptimeThen, int uptime, int? sessionThen, int? session, int boot, bool? expected)
    {
        var started = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        var trace = new CoreTestCheckpoint(started, 3, 0, 8, Uptime: uptimeThen * 3_600_000L, SessionOpenedAt: sessionThen is { } then ? started.AddHours(then) : null);

        Assert.Equal(expected, trace.RestartedSince(started.AddHours(boot), session is { } now ? started.AddHours(now) : null, uptime * 3_600_000L));
    }

    [Fact]
    public async Task Every_core_is_tested_alone_and_the_trace_is_cleared()
    {
        var topology = new FakeTopology(3);
        var checkpoint = new FakeCheckpoint();

        var result = await CoreCycleTest.RunAsync(topology, checkpoint, Quick, wheaSince: _ => 0);

        Assert.True(result.Stable);
        Assert.Equal([0, 1, 2], result.Cores.Select(c => c.Core));
        Assert.All(result.Cores, c => Assert.True(c.Rounds > 0));
        Assert.Equal([0, 1, 2], topology.Pinned.Order());
        Assert.Equal([0, 1, 2], checkpoint.Saved.Select(s => s.Core));
        Assert.Null(checkpoint.Current);
    }

    [Fact]
    public async Task Unreadable_hardware_error_log_or_untested_cores_are_never_called_stable()
    {
        var unreadable = await CoreCycleTest.RunAsync(new FakeTopology(3), null, Quick);
        Assert.Null(unreadable.WheaEvents);
        Assert.False(unreadable.Stable);

        var partial = new CoreCycleResult([new CoreVerdict(0, 5, 0, false, true), new CoreVerdict(1, 0, 0, false, true)], TimeSpan.FromSeconds(1), false, null, 0);
        Assert.False(partial.Stable);
        Assert.Equal([1], partial.Untested);
    }

    [Fact]
    public async Task A_calculation_error_points_to_its_core()
    {
        var options = Quick with { Fault = (core, round, value) => core == 1 && round == 1 ? value ^ 1 : value };

        var result = await CoreCycleTest.RunAsync(new FakeTopology(3), null, options);

        Assert.False(result.Stable);
        Assert.Equal(1, result.Cores[1].Errors);
        Assert.True(result.Cores[0].Stable);
        Assert.True(result.Cores[2].Stable);
    }

    [Fact]
    public async Task A_core_that_stops_answering_is_reported_as_frozen_and_the_test_moves_on()
    {
        // Horloge réelle : un PC chargé peut retarder le cœur sain de quelques secondes sans qu'il soit bloqué.
        var options = new CoreCycleOptions(TimeSpan.FromSeconds(6)) { FreezeAfter = TimeSpan.FromSeconds(5), Stall = core => core == 0 };

        var result = await CoreCycleTest.RunAsync(new FakeTopology(2), null, options);

        Assert.True(result.Cores[0].Froze);
        Assert.False(result.Cores[1].Froze);
        Assert.True(result.Cores[1].Rounds > 0);
    }

    [Fact]
    public async Task A_danger_alarm_stops_everything()
    {
        var result = await CoreCycleTest.RunAsync(new FakeTopology(4), null, Quick, danger: () => "processeur à 96 °C");

        Assert.True(result.Aborted);
        Assert.Contains("96 °C", result.AbortReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stopping_the_test_also_clears_the_trace()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var checkpoint = new FakeCheckpoint();

        var result = await CoreCycleTest.RunAsync(new FakeTopology(2), checkpoint, Quick, cancellationToken: cancellation.Token);

        Assert.True(result.Aborted);
        Assert.Null(checkpoint.Current);
    }

    [Fact]
    public async Task Hardware_errors_logged_during_the_test_make_it_unstable()
    {
        var result = await CoreCycleTest.RunAsync(new FakeTopology(1), null, Quick, wheaSince: _ => 2);

        Assert.All(result.Cores, c => Assert.True(c.Stable));
        Assert.Equal(2, result.WheaEvents);
        Assert.False(result.Stable);
    }

    [Fact]
    public async Task A_refused_pinning_is_reported()
    {
        var result = await CoreCycleTest.RunAsync(new FakeTopology(1, pin: false), null, Quick);

        Assert.False(result.Cores[0].Pinned);
    }

    [Theory]
    [InlineData(10, 8, 75, 1)]
    [InlineData(1, 16, 15, 1)]
    [InlineData(240, 8, 120, 15)]
    [InlineData(20, 16, 75, 1)]
    public void A_long_test_comes_back_several_times_to_each_core(int minutes, int cores, int secondsPerCore, int rounds)
    {
        var plan = CoreCycleTest.Plan(TimeSpan.FromMinutes(minutes), cores);

        Assert.Equal(TimeSpan.FromSeconds(secondsPerCore), plan.PerCore);
        Assert.Equal(rounds, plan.Rounds);
    }
}
