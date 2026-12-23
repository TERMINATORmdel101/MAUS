using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

public class StabilityTests
{
    [Fact]
    public void Cpu_round_is_deterministic()
    {
        Assert.Equal(CpuTest.Round(0), CpuTest.Round(0));
        Assert.NotEqual(CpuTest.Round(0), CpuTest.Round(1));
    }

    [Fact]
    public async Task Healthy_cpu_has_no_calculation_error()
    {
        var result = await CpuTest.RunAsync(new CpuTestOptions(TimeSpan.FromMilliseconds(400), Threads: 2));

        Assert.True(result.Stable);
        Assert.True(result.Rounds > 0);
        Assert.True(result.Score > 0);
        Assert.False(result.Aborted);
    }

    /// <summary>
    /// Les modes que ce processeur exécute vraiment : les autres retombent sur SSE2, et un test à leur nom ne prouverait rien.
    /// </summary>
    public static TheoryData<CpuStressMode> AvailableModes
    {
        get
        {
            var modes = new TheoryData<CpuStressMode>();
            foreach (var mode in CpuStress.Available())
            {
                modes.Add(mode);
            }

            return modes;
        }
    }

    [Theory]
    [MemberData(nameof(AvailableModes))]
    public void Every_load_is_deterministic_and_named(CpuStressMode mode)
    {
        var first = CpuStress.Round(mode);

        Assert.Equal(first, CpuStress.Round(mode));
        Assert.NotEqual(0UL, first);
        Assert.False(string.IsNullOrWhiteSpace(CpuStress.Instructions(mode)));
    }

    [Fact]
    public void Only_loads_the_processor_announces_are_offered()
    {
        var available = CpuStress.Available();

        Assert.Equal(CpuStressMode.Automatic, available[0]);
        Assert.Contains(CpuStressMode.Sse, available);
        Assert.Equal(System.Runtime.Intrinsics.X86.Avx512F.IsSupported, available.Contains(CpuStressMode.Avx512));
        Assert.Equal(System.Runtime.Intrinsics.X86.Fma.IsSupported, available.Contains(CpuStressMode.Fma));
    }

    [Theory]
    [MemberData(nameof(AvailableModes))]
    public async Task Every_load_mode_runs_verified_rounds(CpuStressMode mode)
    {
        var result = await CpuTest.RunAsync(new CpuTestOptions(TimeSpan.FromMilliseconds(300), Threads: 2, mode));

        Assert.True(result.Stable);
        Assert.True(result.Rounds > 0);
        Assert.Equal(mode, result.Mode);
    }

    [Theory]
    [InlineData(CpuStressMode.Automatic, "cpu-multi")]
    [InlineData(CpuStressMode.Scalar, "cpu-int")]
    [InlineData(CpuStressMode.Sse, "cpu-sse")]
    [InlineData(CpuStressMode.Avx, "cpu-avx")]
    [InlineData(CpuStressMode.Fma, "cpu-fma")]
    [InlineData(CpuStressMode.Avx512, "cpu-avx512")]
    [InlineData(CpuStressMode.Memory, "cpu-memory")]
    public void Every_load_mode_keeps_its_own_score(CpuStressMode mode, string kind)
    {
        Assert.Equal(kind, ScoreTrends.CpuKind(mode));
        Assert.NotEqual(kind, ScoreTrends.Label(kind));
    }

    [Fact]
    public async Task A_wrong_vector_result_marks_the_cpu_unstable()
    {
        var options = new CpuTestOptions(TimeSpan.FromMilliseconds(300), Threads: 2, CpuStressMode.Fma) { Fault = (thread, round, value) => thread == 0 && round == 1 ? value ^ 4 : value };

        var result = await CpuTest.RunAsync(options);

        Assert.Equal(1, result.Errors);
    }

    [Fact]
    public async Task A_single_wrong_result_marks_the_cpu_unstable()
    {
        var options = new CpuTestOptions(TimeSpan.FromMilliseconds(400), Threads: 2) { Fault = (thread, round, value) => thread == 1 && round == 3 ? value ^ 1 : value };

        var result = await CpuTest.RunAsync(options);

        Assert.Equal(1, result.Errors);
        Assert.False(result.Stable);
    }

    [Fact]
    public async Task A_calculation_that_throws_counts_as_an_error_and_the_test_goes_on()
    {
        var options = new CpuTestOptions(TimeSpan.FromMilliseconds(400), Threads: 2)
        {
            Fault = (thread, round, value) => thread == 1 && round == 2 ? throw new InvalidOperationException("essai") : value,
        };

        var result = await CpuTest.RunAsync(options);

        Assert.Equal(1, result.Errors);
        Assert.True(result.Verified);
        Assert.False(result.Stable);
        Assert.False(result.Aborted);
    }

    [Fact]
    public async Task Safety_alarm_stops_the_test_with_its_reason()
    {
        var result = await CpuTest.RunAsync(new CpuTestOptions(TimeSpan.FromSeconds(30), Threads: 1), abortCheck: () => "trop chaud");

        Assert.True(result.Aborted);
        Assert.Equal("trop chaud", result.AbortReason);
        Assert.True(result.Duration < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Healthy_memory_passes_every_pattern_and_is_measured()
    {
        var steps = new List<string>();
        var result = await MemoryTest.RunAsync(new MemoryTestOptions(32L << 20), new SyncProgress<MemoryTestProgress>(p => steps.Add(p.Step)));

        Assert.True(result.Stable);
        Assert.Equal(1, result.Passes);
        Assert.Equal(4, steps.Count);
        Assert.True(result.CopyGigabytesPerSecond > 0);
        Assert.True(result.LatencyNanoseconds > 0);
    }

    [Fact]
    public async Task Ram_test_stops_itself_on_an_overheat_alarm()
    {
        var checks = 0;

        var result = await MemoryTest.RunAsync(new MemoryTestOptions(256L << 20), abortCheck: () => ++checks >= 2 ? "trop chaud" : null);

        Assert.True(result.Aborted);
        Assert.Equal("trop chaud", result.AbortReason);
        Assert.Null(result.CopyGigabytesPerSecond);
    }

    /// <summary>Plus de place pour mesurer le débit après la vérification : le verdict reste, sans débit.</summary>
    [Fact]
    public async Task The_verdict_stays_when_the_speed_cannot_be_measured()
    {
        var options = new MemoryTestOptions(32L << 20)
        {
            Fault = (block, pattern) => { if (pattern == 2) { block[1000] ^= 1UL << 7; } },
            BlockBytes = 32L << 20,
            Reserving = () => throw new InsufficientMemoryException("essai"),
        };

        var result = await MemoryTest.RunAsync(options);

        Assert.Equal((1L, 32L << 20, false), (result.Errors, result.TestedBytes, result.Aborted));
        Assert.Null(result.CopyGigabytesPerSecond);
        Assert.Null(result.LatencyNanoseconds);
    }

    [Fact]
    public async Task Flipped_bit_is_found_with_its_offset()
    {
        var options = new MemoryTestOptions(8L << 20) { Fault = (block, pattern) => { if (pattern == 2) { block[1000] ^= 1UL << 7; } } };

        var result = await MemoryTest.RunAsync(options);

        Assert.Equal(1, result.Errors);
    }

    /// <summary>
    /// Z5-05 : chaque motif est écrit sur tous les blocs avant la première relecture, sinon le bloc relu aussitôt écrit pouvait
    /// encore être dans le cache du processeur, et une écriture qui en abîme un autre passait inaperçue.
    /// </summary>
    [Fact]
    public async Task Every_block_is_written_before_any_block_is_read_back()
    {
        var visits = new System.Collections.Concurrent.ConcurrentQueue<(int Pattern, int Block, bool Reading)>();
        var options = new MemoryTestOptions(8L << 20) { BlockBytes = 1L << 20, Threads = 4, Visited = (p, k, r) => visits.Enqueue((p, k, r)) };

        var result = await MemoryTest.RunAsync(options);

        Assert.True(result.Stable);
        Assert.Equal(8L << 20, result.TestedBytes);
        var order = visits.ToList();
        Assert.Equal(4 * 8 * 2, order.Count);
        for (var pattern = 0; pattern < 4; pattern++)
        {
            var lastWrite = order.FindLastIndex(v => v.Pattern == pattern && !v.Reading);
            var firstRead = order.FindIndex(v => v.Pattern == pattern && v.Reading);
            Assert.True(lastWrite < firstRead, $"motif {pattern} : relecture commencée avant la fin de l'écriture");
            Assert.Equal(Enumerable.Range(0, 8), order.Where(v => v.Pattern == pattern && v.Reading).Select(v => v.Block).Order());
        }
    }

    [Fact]
    public async Task Errors_found_by_several_threads_are_all_counted()
    {
        var options = new MemoryTestOptions(8L << 20)
        {
            BlockBytes = 1L << 20,
            Threads = 4,
            Fault = (block, pattern) => { if (pattern == 1) { block[7] ^= 1UL; block[^1] ^= 1UL << 63; } },
        };

        var result = await MemoryTest.RunAsync(options);

        Assert.Equal(16, result.Errors);
        Assert.False(result.Stable);
    }

    /// <summary>Test long : les quatre motifs refaits jusqu'à la durée voulue, le dernier passage mené au bout, avec d'autres valeurs chaque fois.</summary>
    [Fact]
    public async Task A_long_test_repeats_the_patterns_with_other_values_until_its_duration()
    {
        var read = 0;
        var firsts = new List<(int Pattern, ulong Value)>();
        var steps = new List<MemoryTestProgress>();
        var options = new MemoryTestOptions(2L << 20)
        {
            BlockBytes = 2L << 20,
            Threads = 1,
            Duration = TimeSpan.FromHours(3),
            Elapsed = () => TimeSpan.FromHours(read / 4.0), // quatre motifs relus : une heure de passée
            Visited = (_, _, reading) => read += reading ? 1 : 0,
            Fault = (block, pattern) => firsts.Add((pattern, block[0])),
        };

        var result = await MemoryTest.RunAsync(options, new SyncProgress<MemoryTestProgress>(steps.Add));

        Assert.True(result.Stable);
        Assert.Equal((3, 2L << 20), (result.Passes, result.TestedBytes));
        Assert.Equal(12, firsts.Distinct().Count());
        Assert.Equal([1UL, 2UL, 4UL], firsts.Where(f => f.Pattern == 1).Select(f => f.Value));
        Assert.Equal([1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3], steps.Select(s => s.Pass));
        Assert.Equal([8, 17, 25, 33, 42, 50, 58, 67, 75, 83, 92, 99], steps.Select(s => (int)Math.Round(s.Percent)));
    }

    [Fact]
    public async Task A_long_test_ends_with_the_pass_that_finds_an_error()
    {
        var written = 0;
        var options = new MemoryTestOptions(2L << 20)
        {
            BlockBytes = 2L << 20,
            Threads = 1,
            Duration = TimeSpan.FromHours(8),
            Elapsed = () => TimeSpan.Zero,
            Fault = (block, _) => { if (++written == 5) { block[7] ^= 1UL; } }, // premier motif du deuxième passage
        };

        var result = await MemoryTest.RunAsync(options);

        Assert.Equal((2, 1L, false, 8), (result.Passes, result.Errors, result.Aborted, written));
        Assert.False(result.Stable);
    }

    [Theory]
    [InlineData(100L << 20, 256L << 20)]
    [InlineData(8L << 30, 4L << 30)]
    [InlineData(64L << 30, 32L << 30)]
    public void Quicker_size_is_half_the_free_memory_without_ceiling(long available, long expected)
    {
        Assert.Equal(expected, MemoryTest.SuggestedBytes(available));
    }

    [Theory]
    [InlineData(10L << 30, 16L << 30, 9L << 30)]
    [InlineData(20L << 30, 24L << 30, (20L << 30) - (3L << 29))]
    [InlineData(58L << 30, 64L << 30, 54L << 30)]
    [InlineData(1L << 30, 8L << 30, 256L << 20)]
    public void Maximum_size_is_all_the_free_memory_minus_a_margin_for_windows(long available, long total, long expected)
    {
        Assert.Equal(expected, MemoryTest.MaximumBytes(available, total));
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

public sealed class BenchmarkHistoryTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"maus-bench-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void Scores_are_kept_and_compared_to_previous_stable_runs()
    {
        var history = new BenchmarkHistory(_path);
        var start = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);
        history.Add(new BenchmarkEntry("cpu-multi", 100, true, start));
        history.Add(new BenchmarkEntry("cpu-multi", 50, false, start.AddDays(1)));
        history.Add(new BenchmarkEntry("ram", 30, true, start.AddDays(2)));

        var current = new BenchmarkEntry("cpu-multi", 110, true, start.AddDays(3));

        Assert.Equal(3, history.Load().Count);
        Assert.Equal(10, BenchmarkHistory.CompareToPrevious(history.Load(), current));
        Assert.Null(BenchmarkHistory.CompareToPrevious([], current));
    }

    [Fact]
    public void Scores_are_only_compared_with_the_same_duration_and_power()
    {
        var history = new BenchmarkHistory(_path);
        var start = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);
        BenchmarkEntry Run(double score, int minutes, bool? battery, int day) =>
            new("cpu-multi", score, true, start.AddDays(day), Duration: TimeSpan.FromMinutes(minutes), OnBattery: battery);
        history.Add(new BenchmarkEntry("cpu-multi", 200, true, start));
        history.Add(Run(100, 1, false, 1));

        Assert.Equal(Run(100, 1, false, 1), history.Load()[1]);
        Assert.Null(BenchmarkHistory.CompareToPrevious(history.Load(), Run(78, 5, false, 2)));
        Assert.Null(BenchmarkHistory.CompareToPrevious(history.Load(), Run(78, 1, true, 2)));
        Assert.Equal(-22, BenchmarkHistory.CompareToPrevious(history.Load(), Run(78, 1, false, 2)));

        // Chargeur débranché pendant le test : alimentation inconnue, jamais comparée, même à une autre inconnue.
        Assert.Null(BenchmarkHistory.CompareToPrevious([Run(100, 1, null, 1)], Run(78, 1, null, 2)));
    }

    [Fact]
    public async Task Memory_test_stopped_before_the_start_is_interrupted_not_an_exception()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        var result = await MemoryTest.RunAsync(new MemoryTestOptions(32L << 20), cancellationToken: stop.Token);

        Assert.True(result.Aborted);
    }
}
