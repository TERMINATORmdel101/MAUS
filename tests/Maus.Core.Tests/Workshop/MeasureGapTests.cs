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

    /// <summary>La page dit ce qui s'est passé et quoi faire, sans accuser DirectX ni un capteur.</summary>
    [Fact]
    public void An_interrupted_measure_gives_its_own_reason() => Assert.Equal(
        "La mesure a été interrompue pendant plus de 5 secondes (mise en veille du PC, par exemple) : ce test n'est pas compté. Relancez le benchmark.",
        BenchmarkTexts.MeasureInterrupted);
}
