using Maus.Core.Platform;

namespace Maus.Core.Tests.Platform;

/// <summary>Un test et une réparation de Windows peuvent se chevaucher : la veille ne revient qu'à la fin du dernier.</summary>
public class KeepAwakeTests
{
    private const uint Continuous = 0x80000000;

    [Fact]
    public void Sleep_comes_back_only_when_the_last_work_ends()
    {
        var calls = new List<uint>();
        var requests = new KeepAwake.Requests(flags =>
        {
            calls.Add(flags);
            return 1;
        });

        Assert.True(requests.Begin());
        Assert.True(requests.Begin());
        requests.End();
        Assert.True(requests.IsHeld);
        Assert.DoesNotContain(Continuous, calls);

        requests.End();
        Assert.False(requests.IsHeld);
        Assert.Equal(Continuous, calls[^1]);
    }

    [Fact]
    public void An_extra_end_does_not_cancel_the_next_request()
    {
        var requests = new KeepAwake.Requests(_ => 1);

        requests.End();
        requests.Begin();

        Assert.True(requests.IsHeld);
    }
}
