using Maus.Core;
using Maus.Core.Engine;
using Maus.Core.Engine.Broker;
using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Preferences;

namespace Maus.App.Tests;

/// <summary>Fermeture de MAUS lancé en administrateur : le MAUS suivant sait que celui-ci finit son travail. Et les choix que suit l'audit sans droits.</summary>
public sealed class EngineHostTests
{
    /// <summary>
    /// L'audit de la fenêtre sans droits suit le profil Game Bar que la personne a choisi, relu à chaque audit : sinon il annonce une réparation
    /// que le moteur administrateur ne propose pas. Aucun module n'est lancé ici.
    /// </summary>
    [Fact]
    public async Task The_audit_without_rights_follows_the_choices_known_by_the_window()
    {
        var choices = new UserPreferences { GameBarProfile = 1, SkippedModules = ["M01"] };
        var engine = EngineHost.LimitedEngine(
            () => choices,
            () => new AuditContext
            {
                Registry = new WindowsRegistryReader(),
                Cim = new WmiCimReader(),
                Commands = new ReadOnlyCommandRunner(),
                Windows = new WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 1000),
                Hardware = new HardwareProfile { FormFactor = FormFactor.Desktop },
                IsElevated = false,
            },
            new AuditEngine([]));

        var followed = (await engine.RunAuditAsync(null, CancellationToken.None)).Snapshot.Preferences;
        Assert.Equal(1, followed.GameBarProfile);
        Assert.Empty(followed.SkippedModules);

        choices = choices with { GameBarProfile = 2 };
        Assert.Equal(2, (await engine.RunAuditAsync(null, CancellationToken.None)).Snapshot.Preferences.GameBarProfile);
    }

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
