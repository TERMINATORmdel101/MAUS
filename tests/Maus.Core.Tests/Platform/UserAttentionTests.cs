using Maus.Core.Engine;
using Maus.Core.Platform;

namespace Maus.Core.Tests.Platform;

/// <summary>L'alerte de la semaine ne se pose pas sur un jeu, un film ou une présentation, et une erreur de Windows ne la fait jamais taire.</summary>
public class UserAttentionTests
{
    [Theory]
    [InlineData(1, AlertMoment.Wait)]
    [InlineData(2, AlertMoment.Wait)]
    [InlineData(3, AlertMoment.Wait)]
    [InlineData(4, AlertMoment.Wait)]
    [InlineData(5, AlertMoment.Show)]
    [InlineData(6, AlertMoment.Show)]
    [InlineData(7, AlertMoment.Show)]
    [InlineData(0, AlertMoment.Show)]
    [InlineData(99, AlertMoment.Show)]
    [InlineData(null, AlertMoment.Show)]
    public void Each_state_of_windows_has_its_answer(int? state, AlertMoment expected) =>
        Assert.Equal(expected, UserAttention.Decide(state, TimeSpan.FromMinutes(1)));

    [Fact]
    public void The_wait_ends_before_windows_stops_the_task()
    {
        var limit = UserAttention.GiveUpAfter;

        Assert.Equal(AlertMoment.Wait, UserAttention.Decide(2, limit - TimeSpan.FromSeconds(1)));
        Assert.Equal(AlertMoment.GiveUp, UserAttention.Decide(2, limit));
        Assert.Equal(AlertMoment.Show, UserAttention.Decide(5, limit));
        Assert.Equal(AlertMoment.Show, UserAttention.Decide(null, limit));
        Assert.True(limit + UserAttention.RetryInterval < TimeSpan.FromMinutes(30));
        Assert.Contains("<ExecutionTimeLimit>PT30M</ExecutionTimeLimit>", ScheduledAudit.TaskXml("MAUS.exe", DayOfWeek.Monday, "S-1-5-21-1", new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Local)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(1000, false)]
    public async Task The_alert_waits_for_the_end_of_the_film_then_shows_or_gives_up(int busyReads, bool shown)
    {
        var elapsed = TimeSpan.FromMinutes(5);
        var reads = 0;

        var show = await UserAttention.WaitForGoodMomentAsync(
            () => ++reads <= busyReads ? 2 : 5,
            () => elapsed,
            delay =>
            {
                elapsed += delay;
                return Task.CompletedTask;
            },
            () => false);

        Assert.Equal(shown, show);
        Assert.Equal(shown ? TimeSpan.FromMinutes(5) + (busyReads * UserAttention.RetryInterval) : UserAttention.GiveUpAfter, elapsed);
    }

    /// <summary>MAUS ouvert pendant l'attente a dit l'alerte : elle n'est pas répétée. Sans attente, personne n'a pu la dire : elle s'affiche.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1000, false)]
    public async Task An_alert_said_during_the_wait_is_not_repeated(int busyReads, bool shown)
    {
        var reads = 0;
        var waits = 0;

        var show = await UserAttention.WaitForGoodMomentAsync(
            () => ++reads <= busyReads ? 2 : 5,
            () => TimeSpan.FromMinutes(5),
            _ =>
            {
                waits++;
                return Task.CompletedTask;
            },
            () => true);

        Assert.Equal(shown, show);
        Assert.Equal(shown ? 0 : 1, waits);
    }

    /// <summary>Lecture réelle, sans rien changer : une des valeurs publiées, ou rien.</summary>
    [Fact]
    public void Windows_gives_a_known_state_or_none() => Assert.True(UserAttention.ReadState() is null or (>= 1 and <= 7));
}
