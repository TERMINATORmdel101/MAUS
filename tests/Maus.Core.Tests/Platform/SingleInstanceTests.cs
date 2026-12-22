using Maus.Core.Platform;

namespace Maus.Core.Tests.Platform;

/// <summary>
/// « Un seul MAUS à la fois » ne concerne que l'interface (MAUS.exe) : Windows renvoie aussi l'outil en ligne de commande
/// (maus.exe) quand on cherche « MAUS », et une correction peut y être en cours.
/// </summary>
public class SingleInstanceTests
{
    private const int Current = 100;

    [Fact]
    public void Another_interface_is_found()
    {
        Assert.True(SingleInstance.IsOtherInterface(200, "MAUS", Current, "MAUS"));
    }

    [Fact]
    public void The_current_process_is_never_an_other()
    {
        Assert.False(SingleInstance.IsOtherInterface(Current, "MAUS", Current, "MAUS"));
    }

    [Theory]
    [InlineData("maus")]
    [InlineData("Maus")]
    [InlineData("mAUS")]
    public void The_command_line_tool_is_never_taken_for_the_interface(string name)
    {
        // Ni ramené devant, ni fermé comme « MAUS sans fenêtre » : un « maus --apply-recommended » peut y être en cours.
        Assert.False(SingleInstance.IsOtherInterface(200, name, Current, "MAUS"));
    }

    [Fact]
    public void The_main_window_comes_back_before_any_other()
    {
        var monitor = new SingleInstance.OpenWindow(1, "Surveillance — MAUS");
        var alert = new SingleInstance.OpenWindow(2, "MAUS");
        var main = new SingleInstance.OpenWindow(3, "MAUS 0.8.8.1 — Audit et corrections de Windows");

        Assert.Equal(main, SingleInstance.Choose([monitor, alert, main]));

        // L'écran d'ouverture n'a pas encore de fenêtre principale derrière lui : il revient, comme toute fenêtre seule.
        Assert.Equal(alert, SingleInstance.Choose([alert, monitor]));
        Assert.Null(SingleInstance.Choose([]));
    }

    [Theory]
    [InlineData("MAUS 0.9.0 — Windows audit and fixes", true)]
    [InlineData("MAUS 10.0", true)]
    [InlineData("MAUS", false)]
    [InlineData("MAUS ", false)]
    [InlineData("MAUS finit avant de se fermer", false)]
    [InlineData("Paramètres — MAUS", false)]
    [InlineData("", false)]
    public void Only_the_main_window_has_the_name_then_the_version(string title, bool main) => Assert.Equal(main, SingleInstance.IsMainTitle(title));

    [Fact]
    public void Removing_the_minimize_button_leaves_the_others()
    {
        // WS_OVERLAPPEDWINDOW, puis le même style sans WS_MINIMIZEBOX (Microsoft Learn, « Window Styles »).
        Assert.Equal(0x00CD0000, WindowButtons.WithoutMinimize(0x00CF0000));
        Assert.Equal(0x00CD0000, WindowButtons.WithoutMinimize(0x00CD0000));
    }

    [Fact]
    public void An_instance_that_finishes_its_work_is_known_until_it_is_done()
    {
        var name = @"Local\MAUS.Essai." + Guid.NewGuid().ToString("N");
        Assert.False(SingleInstance.IsAnotherFinishing(name));

        using (SingleInstance.AnnounceFinishing(name))
        {
            Assert.True(SingleInstance.IsAnotherFinishing(name));
        }

        Assert.False(SingleInstance.IsAnotherFinishing(name));
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Elapsed { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Elapsed.Ticks;
    }

    [Fact]
    public void The_next_instance_waits_as_long_as_the_work_lasts_then_a_short_time_for_the_exit()
    {
        var clock = new Clock();
        var (finishing, free) = (true, false);
        var watch = new FinishingWatch(() => free, () => finishing, clock);

        Assert.True(watch.KeepWaiting());
        clock.Elapsed = TimeSpan.FromSeconds(90);
        Assert.True(watch.KeepWaiting());

        // Fini : quelques secondes de plus pour que le processus s'arrête.
        finishing = false;
        Assert.True(watch.KeepWaiting());
        clock.Elapsed += FinishingWatch.ExitTime / 2;
        Assert.True(watch.KeepWaiting());
        clock.Elapsed += FinishingWatch.ExitTime;
        Assert.False(watch.KeepWaiting());
        Assert.False(watch.Taken);
    }

    [Fact]
    public void The_next_instance_opens_as_soon_as_the_other_one_is_gone()
    {
        var free = false;
        var watch = new FinishingWatch(() => free, () => true);
        Assert.True(watch.KeepWaiting());

        free = true;

        Assert.False(watch.KeepWaiting());
        Assert.True(watch.Taken);
    }

    [Fact]
    public void An_unrelated_program_is_ignored()
    {
        Assert.False(SingleInstance.IsOtherInterface(200, "MAUS2", Current, "MAUS"));
    }
}
