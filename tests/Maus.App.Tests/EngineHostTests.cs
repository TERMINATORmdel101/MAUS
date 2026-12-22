using Maus.Core.Engine;
using Maus.Core.Engine.Broker;
using Maus.Core.Platform;
using Maus.Core.Preferences;

namespace Maus.App.Tests;

/// <summary>Fermeture de MAUS lancé en administrateur : le MAUS suivant sait que celui-ci finit son travail.</summary>
public sealed class EngineHostTests
{
    [Fact]
    public async Task Closing_during_an_undo_tells_the_next_instance_until_it_is_done()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var engine = new LocalMausEngine(new AuditEngine([]), () =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(30));
            throw new InvalidOperationException("essai");
        }, preferences: new MemoryPreferencesStore());
        var before = EngineHost.Current;
        EngineHost.Current = engine;
        try
        {
            var undo = engine.RevertAsync("s", null, force: false, CancellationToken.None);
            Assert.True(await Task.Run(() => entered.Wait(TimeSpan.FromSeconds(20))));

            var closing = Task.Run(() => EngineHost.Close());
            for (var i = 0; i < 500 && !SingleInstance.IsAnotherFinishing(); i++)
            {
                await Task.Delay(10);
            }

            Assert.True(SingleInstance.IsAnotherFinishing());
            Assert.False(closing.IsCompleted);

            release.Set();
            await closing.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.False(SingleInstance.IsAnotherFinishing());
            await Assert.ThrowsAnyAsync<Exception>(() => undo);
        }
        finally
        {
            release.Set();
            EngineHost.Current = before;
        }
    }
}
