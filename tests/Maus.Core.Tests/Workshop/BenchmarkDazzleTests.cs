using Maus.Bench.Ui;

namespace Maus.Core.Tests.Workshop;

/// <summary>Éblouissement du benchmark : courbe du retour à l'image et règle d'un seul éclair par appui, sans carte.</summary>
public sealed class BenchmarkDazzleTests
{
    [Fact]
    public void The_image_turns_white_at_once_then_comes_back_veiled_and_blurred_within_a_second_and_a_half()
    {
        Assert.Equal(new DazzleLook(1f, 1f), Dazzle.Curve(0));
        Assert.Equal(new DazzleLook(1f, 1f), Dazzle.Curve(Dazzle.Hold / 2));

        var previous = Dazzle.Curve(Dazzle.Hold);
        for (var age = Dazzle.Hold; age < Dazzle.Duration; age += 0.01)
        {
            var look = Dazzle.Curve(age);
            Assert.InRange(look.Veil, 0f, previous.Veil);
            Assert.InRange(look.Blur, 0f, previous.Blur);
            previous = look;
        }

        // Le voile tombe vite puis s'attarde ; le flou part plus lentement que le voile.
        var middle = Dazzle.Curve(Dazzle.Duration / 2);
        Assert.InRange(middle.Veil, 0.05f, 0.3f);
        Assert.True(middle.Blur > middle.Veil);
        Assert.False(Dazzle.Curve(Dazzle.Duration).Active);
        Assert.False(Dazzle.Curve(-0.1).Active);
    }

    [Fact]
    public void One_press_gives_one_flash_and_presses_during_it_or_in_the_next_three_seconds_are_ignored()
    {
        var dazzle = new Dazzle();
        Assert.False(dazzle.At(10).Active);

        Assert.True(dazzle.Trigger(10));
        Assert.True(dazzle.At(10).Active);
        Assert.False(dazzle.Trigger(10.5));
        Assert.False(dazzle.Trigger(10 + Dazzle.Duration + Dazzle.Rest - 0.01));

        // Les appuis ignorés ne relancent pas l'éclair : il finit à l'heure prévue et ne revient pas tout seul.
        Assert.False(dazzle.At(10 + Dazzle.Duration).Active);
        for (var t = 10 + Dazzle.Duration; t < 30; t += 0.25)
        {
            Assert.False(dazzle.At(t).Active);
        }

        Assert.True(dazzle.Trigger(30));
        Assert.Equal(1f, dazzle.At(30).Veil);
    }

    /// <summary>Trois cas : passe d'essai, début de la mise en route, et tout le reste d'une vraie passe.</summary>
    [Theory]
    [InlineData(true, 40, true)]
    [InlineData(false, 1.4, true)]
    [InlineData(false, 1.5, false)]
    [InlineData(false, 2.9, false)]
    [InlineData(false, 40, false)]
    public void A_real_pass_only_accepts_a_flash_that_ends_before_the_measure(bool trial, double elapsed, bool accepted)
    {
        const double warmup = Maus.Core.Workshop.Benchmark.BenchmarkSuite.WarmupSeconds;

        Assert.Equal(accepted, Dazzle.Accepts(trial, elapsed, warmup));
        if (accepted && !trial)
        {
            var dazzle = new Dazzle();
            Assert.True(dazzle.Trigger(elapsed));
            Assert.False(dazzle.At(warmup).Active);
        }
    }

    [Fact]
    public void Rest_after_the_flash_is_at_least_three_seconds()
    {
        Assert.True(Dazzle.Rest >= 3);
        Assert.InRange(Dazzle.Duration, 1.2, 1.8);
    }
}
