using Maus.Core.Engine;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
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

    /// <summary>
    /// La relecture d'un module échoue : ses corrections, préparées d'après la dernière lecture réussie, restent dans la liste. Un point marqué
    /// « voulu » entre-temps n'en a plus, comme après une relecture réussie.
    /// </summary>
    [Fact]
    public async Task A_module_that_fails_when_read_again_keeps_its_fixes()
    {
        var module = new FailsTheSecondTime();
        var registry = new FakeRegistry();
        var journal = new InMemoryJournalStore();
        var preferences = new MemoryPreferencesStore();
        using var engine = new LocalMausEngine(
            new AuditEngine([module]),
            () => TestContext.Create(registry, new FakeCim()),
            context => TestFixContext.Create(context, registry, new FakeSystemParameters(), journal, new FakeSystemRestore(), new FakeNotifier(), false),
            preferences,
            journal);
        var finding = (await engine.RunAuditAsync(null, CancellationToken.None)).Results.Single().Findings.Single();
        Assert.Equal(["M99.point"], (await engine.PlanAsync(CancellationToken.None)).Select(c => c.Id));

        var again = await engine.RunModuleAsync("M99", CancellationToken.None);

        Assert.NotNull(again!.Error);
        Assert.Empty(again.Findings);
        Assert.Equal(["M99.point"], (await engine.PlanAsync(CancellationToken.None)).Select(c => c.Id));

        preferences.Save(preferences.Load() with { Acknowledged = [new Acknowledgement(finding.Id, finding.Current, DateTimeOffset.Now)] });
        Assert.NotNull((await engine.RunModuleAsync("M99", CancellationToken.None))!.Error);
        Assert.Empty(await engine.PlanAsync(CancellationToken.None));
    }

    private sealed class FailsTheSecondTime : IFixableModule
    {
        private int _reads;

        public string Id => "M99";

        public string Title => "Module exemple";

        public int Order => 990;

        public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken) => ++_reads == 1
            ? Task.FromResult<IReadOnlyList<Finding>>([new Finding { Id = "M99.point", Title = "Point exemple", Status = FindingStatus.Problem, Current = "lu", Explanation = "x", Fixable = true }])
            : throw new InvalidOperationException("lecture impossible");

        public IReadOnlyList<PlannedChange> Plan(AuditContext context, IReadOnlyList<Finding> findings) =>
            [.. findings.Where(f => f.Fixable).Select(f => new PlannedChange { Id = f.Id, ModuleId = Id, Title = f.Title, Description = "x", Writes = [] })];
    }
}
