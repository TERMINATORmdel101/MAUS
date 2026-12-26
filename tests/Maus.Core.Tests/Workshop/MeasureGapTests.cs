using Maus.Bench;
using Maus.Bench.Gpu;
using Maus.Core.Workshop.Benchmark;

namespace Maus.Core.Tests.Workshop;

/// <summary>Une mesure interrompue (PC mis en veille, par exemple) ne compte pas comme une vraie. Horloge d'essai, sans benchmark.</summary>
public sealed class MeasureGapTests
{
    [Theory]
    [InlineData(0.5, false)]
    [InlineData(4, false)]
    [InlineData(20 * 60, true)]
    public void Only_a_long_silence_between_two_turns_is_a_gap(double seconds, bool found)
    {
        var now = TimeSpan.Zero;
        var gap = new MeasureGap(() => now);
        now += TimeSpan.FromMilliseconds(15);
        Assert.Null(gap.Check());

        now += TimeSpan.FromSeconds(seconds);

        Assert.Equal(found ? TimeSpan.FromSeconds(seconds) : null, gap.Check());

        // Un trou se dit une fois, et des tours courts qui se suivent n'en font jamais un.
        for (var turn = 0; turn < 10; turn++)
        {
            now += TimeSpan.FromSeconds(1);
            Assert.Null(gap.Check());
        }
    }

    [Fact]
    public void The_time_before_a_test_is_not_a_gap()
    {
        var now = TimeSpan.Zero;
        var gap = new MeasureGap(() => now);
        now += TimeSpan.FromMinutes(1);

        gap.Reset();

        Assert.Null(gap.Check());
    }

    /// <summary>Après une veille, la température n'est plus lue depuis longtemps elle non plus : c'est l'interruption qui est dite.</summary>
    [Theory]
    [InlineData(16)]
    [InlineData(3600)]
    public void A_sleep_is_told_as_an_interruption_even_when_the_temperature_was_watched(double seconds)
    {
        var now = TimeSpan.Zero;
        var gap = new MeasureGap(() => now);
        var safety = new BenchmarkSafetyStop(() => now);
        var sample = new BenchmarkSensorSample { GpuTemperatureC = 70, GpuSlowdownC = 90 };
        BenchmarkRunner.ThrowIfMustStop(gap, safety, sample);

        now += TimeSpan.FromSeconds(seconds);

        Assert.Throws<MeasureInterruptedException>(() => BenchmarkRunner.ThrowIfMustStop(gap, safety, sample));
    }

    /// <summary>
    /// Une première image très longue n'est pas une veille : en DirectX 11, le pilote peut y finir de préparer les programmes de la carte.
    /// Rien n'est encore mesuré : la mise en route recommence. Dès la première image mesurée, un trou arrête la scène.
    /// </summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void A_gap_before_the_first_measured_frame_only_starts_the_warm_up_again(int measuredFrames, bool startsAgain)
    {
        var now = TimeSpan.Zero;
        var gap = new MeasureGap(() => now);
        var safety = new BenchmarkSafetyStop(() => now);
        using var sensors = new BenchmarkSensorSampler(() => throw new InvalidOperationException("aucun capteur"));
        var restarts = 0;
        now += TimeSpan.FromSeconds(4);
        Assert.False(BenchmarkRunner.WarmupStartsAgain(gap, sensors, measuredFrames, ref restarts));
        BenchmarkRunner.ThrowIfMustStop(gap, safety, sensors.Latest);

        now += TimeSpan.FromSeconds(12);

        Assert.Equal(startsAgain, BenchmarkRunner.WarmupStartsAgain(gap, sensors, measuredFrames, ref restarts));
        var stop = Record.Exception(() => BenchmarkRunner.ThrowIfMustStop(gap, safety, sensors.Latest));
        Assert.Equal(startsAgain ? null : typeof(MeasureInterruptedException), stop?.GetType());

        // La boucle elle-même demande une fenêtre et une carte : le code dit que la scène repart alors de zéro.
        var runner = File.ReadAllText(Path.Combine(Published.PublishedList.SourceFolder(), "Maus.Bench", "BenchmarkRunner.cs"));
        Assert.Matches(@"if \(WarmupStartsAgain\(_gap, _sensors, measuredFrames, ref restarts\)\)\s*\{\s*start = last = _clock\.Elapsed\.TotalSeconds;", runner);
    }

    /// <summary>Une carte trop lente ne recommence pas sans fin : l'arrêt finit par être dit.</summary>
    [Fact]
    public void The_warm_up_does_not_start_again_forever()
    {
        var now = TimeSpan.Zero;
        var gap = new MeasureGap(() => now);
        using var sensors = new BenchmarkSensorSampler(() => throw new InvalidOperationException("aucun capteur"));
        var restarts = 0;
        for (var turn = 0; turn < BenchmarkRunner.MaxWarmupRestarts; turn++)
        {
            now += TimeSpan.FromSeconds(6);
            Assert.True(BenchmarkRunner.WarmupStartsAgain(gap, sensors, 0, ref restarts));
        }

        now += TimeSpan.FromSeconds(6);

        Assert.False(BenchmarkRunner.WarmupStartsAgain(gap, sensors, 0, ref restarts));
        Assert.Throws<MeasureInterruptedException>(() => BenchmarkRunner.ThrowIfMustStop(gap, new BenchmarkSafetyStop(() => now), null));
    }

    /// <summary>Une vraie veille pendant la mise en route : la température est relue avant de continuer, elle ne passe pas pour perdue.</summary>
    [Fact]
    public void After_a_sleep_during_the_warm_up_the_temperature_is_read_again_first()
    {
        var ticks = 0L;
        TimeSpan Now() => TimeSpan.FromTicks(Interlocked.Read(ref ticks));
        using var reader = new ReaderOnDemand();
        using var sampler = new BenchmarkSensorSampler(() => reader, TimeSpan.FromMilliseconds(1), Now);
        try
        {
            var gap = new MeasureGap(Now);
            var safety = new BenchmarkSafetyStop(Now);
            reader.Allow(1);
            Assert.True(SpinWait.SpinUntil(() => sampler.Latest is not null, TimeSpan.FromSeconds(30)));
            BenchmarkRunner.ThrowIfMustStop(gap, safety, sampler.Latest);

            Interlocked.Add(ref ticks, TimeSpan.FromHours(1).Ticks);
            reader.Allow(1);
            var restarts = 0;

            Assert.True(BenchmarkRunner.WarmupStartsAgain(gap, sampler, 0, ref restarts));
            BenchmarkRunner.ThrowIfMustStop(gap, safety, sampler.Latest);
        }
        finally
        {
            // Le fil des relevés attend dans la lecture : il doit pouvoir finir.
            reader.Allow(1000);
        }
    }

    /// <summary>Sans interruption, une température perdue arrête toujours le benchmark par sécurité.</summary>
    [Fact]
    public void A_temperature_lost_without_an_interruption_is_still_a_safety_stop()
    {
        var now = TimeSpan.Zero;
        var gap = new MeasureGap(() => now);
        var safety = new BenchmarkSafetyStop(() => now);
        var sample = new BenchmarkSensorSample { GpuTemperatureC = 70, GpuSlowdownC = 90 };

        Assert.Throws<SafetyStopException>(() =>
        {
            for (var turn = 0; turn < 20; turn++)
            {
                BenchmarkRunner.ThrowIfMustStop(gap, safety, sample);
                now += TimeSpan.FromSeconds(1);
            }
        });
    }

    /// <summary>
    /// Une veille pendant le chargement d'une scène : rien n'était mesuré. Si la température est relue ensuite, la scène commence ;
    /// si elle ne revient pas, l'arrêt de sécurité joue.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void After_a_sleep_while_loading_only_a_temperature_that_stays_lost_stops_the_benchmark(bool readAgain)
    {
        var ticks = 0L;
        TimeSpan Now() => TimeSpan.FromTicks(Interlocked.Read(ref ticks));
        using var reader = new ReaderOnDemand();
        using var sampler = new BenchmarkSensorSampler(() => reader, TimeSpan.FromMilliseconds(1), Now);
        try
        {
            var gap = new MeasureGap(Now);
            var safety = new BenchmarkSafetyStop(Now);
            reader.Allow(1);
            Assert.True(SpinWait.SpinUntil(() => sampler.Latest is not null, TimeSpan.FromSeconds(30)));
            BenchmarkRunner.ThrowIfMustStop(gap, safety, sampler.Latest);

            Interlocked.Add(ref ticks, TimeSpan.FromHours(1).Ticks);
            Assert.Null(sampler.Latest);
            if (readAgain)
            {
                reader.Allow(1);
            }

            sampler.WaitForReading(readAgain ? TimeSpan.FromSeconds(30) : TimeSpan.FromMilliseconds(50));
            gap.Reset();

            var stop = Record.Exception(() => BenchmarkRunner.ThrowIfMustStop(gap, safety, sampler.Latest));
            if (readAgain)
            {
                Assert.Null(stop);
            }
            else
            {
                Assert.IsType<SafetyStopException>(stop);
            }
        }
        finally
        {
            // Le fil des relevés attend dans la lecture : il doit pouvoir finir.
            reader.Allow(1000);
        }
    }

    /// <summary>Un PC sans capteur lisible n'attend rien avant chaque scène.</summary>
    [Fact]
    public void Without_any_reading_there_is_nothing_to_wait_for()
    {
        using var sampler = new BenchmarkSensorSampler(() => throw new InvalidOperationException("aucun capteur"));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        sampler.WaitForReading(TimeSpan.FromSeconds(30));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"attente de {watch.Elapsed}");
    }

    /// <summary>Un capteur qui ne répond que lorsque l'essai le permet : une permission, une mesure.</summary>
    private sealed class ReaderOnDemand : IBenchmarkSensorReader
    {
        private readonly SemaphoreSlim _allowed = new(0);

        public void Allow(int readings) => _allowed.Release(readings);

        public BenchmarkSensorSample Read()
        {
            _allowed.Wait();
            return new BenchmarkSensorSample { GpuTemperatureC = 70, GpuSlowdownC = 90 };
        }

        public void Dispose()
        {
            // Appelé deux fois : par le fil des relevés, puis par l'essai. Rien à rendre, le sémaphore n'ouvre aucune ressource de Windows.
        }
    }

    /// <summary>La page dit ce qui s'est passé et quoi faire, sans accuser DirectX ni un capteur.</summary>
    [Fact]
    public void An_interrupted_measure_gives_its_own_reason() => Assert.Equal(
        "La mesure a été interrompue pendant plus de 5 secondes (mise en veille du PC, par exemple) : ce test n'est pas compté. Relancez le benchmark.",
        BenchmarkTexts.MeasureInterrupted);

    [Fact]
    public void An_interrupted_demonstration_speaks_of_no_score() => Assert.Equal(
        "La démonstration s'est arrêtée avant la fin : elle a été interrompue pendant plus de 5 secondes (mise en veille du PC, par exemple). Vous pouvez la relancer.",
        BenchmarkTexts.DemonstrationInterrupted);
}
