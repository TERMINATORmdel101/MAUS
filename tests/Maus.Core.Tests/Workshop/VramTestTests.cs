using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

public class VramTestTests
{
    /// <summary>Carte simulée : mémoire en RAM, capacité limitée, bit éventuellement collé à 1 dans un bloc.</summary>
    private sealed class FakeGpu(long capacity, int? faultyBlock = null, bool refuses = false) : IGpuMemoryProvider, IGpuMemory
    {
        private long _used;
        private int _blocks;

        public bool Disposed { get; private set; }

        public IReadOnlyList<GpuAdapterInfo> Adapters() => [new GpuAdapterInfo(0, "Carte de test", capacity)];

        public IGpuMemory Open(GpuAdapterInfo adapter) => this;

        public IGpuBlock? TryAllocate(int bytes)
        {
            if (refuses)
            {
                throw new GpuMemoryException("la carte refuse");
            }

            if (_used + bytes > capacity)
            {
                return null;
            }

            _used += bytes;
            return new Block(bytes, _blocks++ == faultyBlock);
        }

        public void Dispose() => Disposed = true;

        private sealed class Block(int bytes, bool faulty) : IGpuBlock
        {
            private readonly uint[] _data = new uint[bytes / 4];

            public int Bytes { get; } = bytes;

            public void Upload(ReadOnlySpan<uint> data) => data.CopyTo(_data);

            public void Download(Span<uint> data)
            {
                _data.CopyTo(data);
                if (faulty)
                {
                    data[123] |= 0x10;
                }
            }

            public void Dispose()
            {
            }
        }
    }

    private static readonly GpuAdapterInfo Adapter = new(0, "Carte de test", 8L << 20);

    [Fact]
    public async Task Healthy_memory_passes_every_pattern()
    {
        var gpu = new FakeGpu(8L << 20);

        var result = await VramTest.RunAsync(gpu, Adapter, new VramTestOptions(4L << 20));

        Assert.True(result.Stable);
        Assert.False(result.Aborted);
        Assert.Equal(4L << 20, result.TestedBytes);
        Assert.NotNull(result.ReadbackGigabytesPerSecond);
        Assert.True(gpu.Disposed);
    }

    [Fact]
    public async Task Stopping_before_the_start_gives_an_interrupted_result_not_an_exception()
    {
        // Bouton « Arrêter le test » cliqué pendant la préparation : le jeton est déjà annulé au lancement.
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        var result = await VramTest.RunAsync(new FakeGpu(8L << 20), Adapter, new VramTestOptions(4L << 20), cancellationToken: stop.Token);

        Assert.True(result.Aborted);
    }

    [Fact]
    public async Task A_stuck_bit_is_reported_with_its_offset()
    {
        var gpu = new FakeGpu(8L << 20, faultyBlock: 0);

        var result = await VramTest.RunAsync(gpu, Adapter, new VramTestOptions(1L << 20));

        Assert.False(result.Stable);
        Assert.True(result.Errors > 0);
    }

    [Fact]
    public async Task A_full_card_limits_the_test_instead_of_failing()
    {
        var gpu = new FakeGpu(VramTest.BlockBytes);

        var result = await VramTest.RunAsync(gpu, Adapter, new VramTestOptions(3L * VramTest.BlockBytes));

        Assert.True(result.CardWasFull);
        Assert.Equal(VramTest.BlockBytes, result.TestedBytes);
        Assert.True(result.Stable);
    }

    [Fact]
    public async Task A_card_that_refuses_is_not_confused_with_a_wanted_stop()
    {
        var refused = await VramTest.RunAsync(new FakeGpu(8L << 20, refuses: true), Adapter, new VramTestOptions(2L << 20));
        var hot = await VramTest.RunAsync(new FakeGpu(8L << 20), Adapter, new VramTestOptions(2L << 20), danger: () => "trop chaud");

        Assert.True(refused.Refused);
        Assert.True(refused.Aborted);
        Assert.Equal("la carte refuse", refused.AbortReason);
        Assert.False(hot.Refused);
    }

    [Fact]
    public async Task A_danger_alarm_stops_the_test()
    {
        var result = await VramTest.RunAsync(new FakeGpu(8L << 20), Adapter, new VramTestOptions(2L << 20), danger: () => "carte graphique à 95 °C");

        Assert.True(result.Aborted);
        Assert.Contains("95 °C", result.AbortReason, StringComparison.Ordinal);
        Assert.Null(result.ReadbackGigabytesPerSecond);
    }

    [Fact]
    public async Task Cancelling_stops_the_test()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var result = await VramTest.RunAsync(new FakeGpu(8L << 20), Adapter, new VramTestOptions(2L << 20), cancellationToken: CancellationToken.None, danger: () =>
        {
            cancellation.Token.ThrowIfCancellationRequested();
            return null;
        });

        Assert.True(result.Aborted);
    }

    [Theory]
    [InlineData(8L << 30, 4_294_967_296L * 6 / 5)]
    [InlineData(1L << 30, 536_870_912L)]
    [InlineData(512L << 20, 268_435_456L)]
    public void Suggested_size_keeps_room_for_the_display(long dedicated, long expected)
    {
        Assert.Equal(expected, VramTest.SuggestedBytes(dedicated));
    }

    [Theory]
    [InlineData(11L << 30, 10L << 30, (10L << 30) - (256L << 20))]
    [InlineData(24L << 30, 30L << 30, (24L << 30) - (256L << 20))]
    [InlineData(16L << 30, null, (16L << 30) - (16L << 30) / 10)]
    [InlineData(4L << 30, null, (4L << 30) - (512L << 20))]
    [InlineData(1L << 30, 100L << 20, 256L << 20)]
    public void Maximum_size_uses_what_windows_leaves_free_on_the_card(long dedicated, long? available, long expected)
    {
        Assert.Equal(expected, VramTest.MaximumBytes(dedicated, available));
    }
}

/// <summary>
/// Z5-06 : pendant la charge combinée, une mémoire vidéo refusée par la carte n'est ni réussie ni en erreur, et la boucle
/// s'arrête après deux refus de suite au lieu de tourner à vide pendant 5 minutes.
/// </summary>
public class CombinedVramTallyTests
{
    private static VramTestResult Complete(long errors = 0) => new("Carte de test", 1L << 30, errors, 10, TimeSpan.FromSeconds(3), false, null, false);

    private static VramTestResult Refused(string reason = "Direct3D refuse") => new("Carte de test", 0, 0, null, TimeSpan.Zero, true, reason, false);

    private static readonly VramTestResult CardFull = new("Carte de test", 0, 0, null, TimeSpan.Zero, false, null, true);

    [Fact]
    public void A_card_that_refuses_every_round_is_not_tested_and_the_loop_stops_after_two_refusals()
    {
        var tally = new CombinedVramTally();

        Assert.True(tally.Add(Refused(), stopping: false));
        Assert.False(tally.Add(Refused("pilote réinitialisé"), stopping: false));

        Assert.True(tally.GaveUp);
        Assert.Equal(CombinedVramState.NotTested, tally.State);
        Assert.Equal("pilote réinitialisé", tally.Failure);
    }

    [Fact]
    public void A_full_card_is_not_tested_rather_than_in_error()
    {
        var tally = new CombinedVramTally();

        tally.Add(CardFull, stopping: false);
        tally.Add(CardFull, stopping: false);

        Assert.Equal(CombinedVramState.NotTested, tally.State);
        Assert.Equal(0, tally.Errors);
        Assert.Contains("plus de mémoire libre", tally.Failure, StringComparison.Ordinal);
    }

    [Fact]
    public void Complete_rounds_without_errors_are_verified_and_a_refusal_afterwards_is_said()
    {
        var verified = new CombinedVramTally();
        Assert.True(verified.Add(Complete(), stopping: false));
        Assert.True(verified.Add(Complete(), stopping: false));
        Assert.Equal(CombinedVramState.Verified, verified.State);
        Assert.Equal(2, verified.CompletedRounds);

        var partial = new CombinedVramTally();
        partial.Add(Complete(), stopping: false);
        Assert.True(partial.Add(Refused(), stopping: false));
        Assert.True(partial.Add(Complete(), stopping: false));
        Assert.Equal(0, partial.FailuresInARow);
        Assert.Equal(CombinedVramState.Partial, partial.State);
        Assert.Equal(1, partial.Failures);
    }

    [Fact]
    public void Errors_win_even_in_a_round_that_stopped_afterwards()
    {
        var tally = new CombinedVramTally();

        tally.Add(Complete(), stopping: false);
        tally.Add(new VramTestResult("Carte de test", 1L << 29, 3, null, TimeSpan.FromSeconds(1), true, "pilote réinitialisé", false), stopping: false);

        Assert.Equal(CombinedVramState.Errors, tally.State);
        Assert.Equal(3, tally.Errors);
    }

    [Fact]
    public void A_round_cut_by_the_user_or_the_safety_stop_is_not_a_refusal_of_the_card()
    {
        var tally = new CombinedVramTally();

        Assert.False(tally.Add(Refused("arrêté par l'utilisateur"), stopping: true));

        Assert.Equal(0, tally.Failures);
        Assert.Null(tally.Failure);
        Assert.False(tally.GaveUp);
    }
}
