using Maus.Core.Engine;
using Maus.Core.Engine.Broker;
using Maus.Core.Hardware;
using Maus.Core.Modules.M09Gpu;
using Maus.Core.Preferences;
using Maus.Core.Tests.Fixes;
using Maus.Core.Tests.Modules.M08Bios;
using Maus.Core.Tests.Modules.M09Gpu;

namespace Maus.Core.Tests.Engine;

/// <summary>
/// Un module relancé sur le contexte gardé de l'audit (« C'est fait, vérifiez ») lit le PC tel qu'il est maintenant : le matériel et
/// Windows ne restent pas ceux de la photo prise au début du test.
/// </summary>
public sealed class EngineRecheckTests
{
    private const string Pnp = @"PCI\VEN_10DE&DEV_1E04&SUBSYS_86751043&REV_A1\4&F71F481&0&0008";

    private static Dictionary<string, object?> Controller(string name, string version, string inf) => new()
    {
        ["Name"] = name,
        ["PNPDeviceID"] = Pnp,
        ["DriverVersion"] = version,
        ["DriverDate"] = new DateTime(2026, 9, 17),
        ["InfFilename"] = inf,
    };

    /// <summary>Carte de base Microsoft au test ; la personne installe le pilote officiel sans redémarrer : la relecture ne le voit plus comme de base.</summary>
    [Fact]
    public async Task A_graphics_driver_installed_after_the_test_is_seen_by_the_module_read_again()
    {
        var cim = new FakeCim().Answer(HardwareProfileBuilder.VideoControllerQuery, Controller("Carte graphique de base Microsoft", "10.0.26100.1", "display.inf"));
        var registry = new FakeRegistry();
        var journal = new InMemoryJournalStore();
        var parameters = new FakeSystemParameters();
        using var engine = new LocalMausEngine(
            new AuditEngine([new GpuDriverModule(new GpuDriverModuleTests.FakeScheduling(), startupMode: new FakeStartupMode(2))]),
            () => TestContext.Create(registry, cim) with { Hardware = HardwareProfileBuilder.Build(cim, registry) },
            context => TestFixContext.Create(context, registry, parameters, journal, new FakeSystemRestore(), new FakeNotifier(), false),
            new MemoryPreferencesStore(),
            journal);

        var run = await engine.RunAuditAsync(null, CancellationToken.None);
        Assert.Equal(FindingStatus.Problem, run.Results.Single().Findings.Single(f => f.Id == "M09.basic-display-driver").Status);

        cim.Answer(HardwareProfileBuilder.VideoControllerQuery, Controller("NVIDIA GeForce RTX 2080 Ti", "32.0.16.2147", "oem157.inf"))
            .Answer(GpuDriverModule.PciDevicesQuery, GpuDriverModuleTests.PciDevice(@"PCI\VEN_10DE&DEV_1E04&SUBSYS_00000000&REV_A1\4&1&0&0008", "0300", 0));
        var again = await engine.RunModuleAsync("M09", CancellationToken.None);

        Assert.Equal(FindingStatus.Ok, again!.Findings.Single(f => f.Id == "M09.basic-display-driver").Status);
    }
}
