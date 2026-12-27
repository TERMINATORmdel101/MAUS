using Maus.App.Tests;
using Maus.App.ViewModels.Workshop;
using Maus.Core.Engine;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Follow;
using Maus.Core.Hardware;
using Maus.Core.Localization;
using Maus.Core.Modules.M04Privacy;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Modules.M07GameBar;
using Maus.Core.Modules.M10Memory;
using Maus.Core.Modules.M13Security;
using Maus.Core.Modules.M15Overclocking;
using Maus.Core.Platform;
using Maus.Core.Tests;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Benchmark;
using Maus.Core.Workshop.Memory;
using Microsoft.Win32;

namespace Maus.App.Pages.Tests;

/// <summary>Un PC inventé, une pièce de chaque sorte : de quoi remplir les listes de l'Atelier sans lire celui qui lance les tests.</summary>
internal static class InventedPc
{
    public const string Screen = "Écran d'essai";

    private const string Graphics = "Carte graphique d'essai";
    private const string GraphicsId = @"PCI\VEN_10DE&DEV_0000\ESSAI";

    public static SpdModule Spd { get; } = new()
    {
        Slot = 0,
        MemoryType = "DDR5",
        ModuleType = "UDIMM",
        CapacityBytes = 16L << 30,
        Ranks = 1,
        DeviceWidth = 8,
        DieDensityGbit = 16,
        PartNumber = "ESSAI-1",
        ModuleManufacturer = "Marque d'essai",
        ChecksumOk = true,
        Profiles = [new SpdProfile(ProfileKind.Xmp, 1, "3.0", null, 6000, 0.333, [new MemoryTiming("tCL", TimingGroup.Primary, 30, 10)], 1.35, 1.35, 1.8)],
    };

    public static MemoryPcIdentity MemoryPc { get; } = new("Processeur d'essai", "Carte d'essai", "1.0", "ComboAm5PI 1.0.0.0");

    /// <summary>Une fiche mémoire complète : autant de lignes qu'un vrai Ryzen en DDR5.</summary>
    public static MemoryDetailReport Memory { get; } = new(
        [
            Spd with { Slot = 1, DramManufacturer = "SK Hynix", DramStepping = 'H', DieDensityGbit = 8, TemperatureC = 30.5, Supply = new ModuleSupply(new(1.43), new(1.4), new(1.85)) },
            Spd with { Slot = 3, DramManufacturer = "Micron", DramStepping = 'D', TemperatureC = 29.75, Supply = new ModuleSupply(new(1.1, 1.4), new(1.1, 1.4), new(1.8)) },
        ],
        new LiveMemoryTimings(
            true,
            [0, 1],
            3000,
            6000,
            [
                .. Timings(TimingGroup.Primary, "tCL 30 tRCDRD 38 tRCDWR 38 tRP 38 tRAS 96 tRC 134"),
                .. Timings(TimingGroup.Secondary, "tRRDS 8 tRRDL 15 tFAW 32 tWTRS 7 tWTRL 30 tWR 90 tRTP 23 tCWL 28"),
                new MemoryTiming("tRFC", TimingGroup.Secondary, 884, 294.7),
                new MemoryTiming("tRFC2", TimingGroup.Secondary, 480, 160),
                new MemoryTiming("tRFCsb", TimingGroup.Secondary, 390, 130),
                new MemoryTiming("tREFI", TimingGroup.Secondary, 11700, 3900),
                .. Timings(TimingGroup.Tertiary, "tRDRDSCL 8 tWRWRSCL 23 tRDRDSC 1 tRDRDSD 8 tRDRDDD 8 tWRWRSC 1 tWRWRSD 8 tWRWRDD 8 tRDWR 16 tWRRD 4 tCKE 0 tXP 23 tSTAG 7 "
                    + "tMOD 42 tMRD 42 tMODPDA 32 tMRDPDA 32 tPHYWRD 6 tPHYWRL 13 tPHYRDL 35 tRPpb 0 tRCpb 0 tPPD 2 tWRPRE 2 tRDPRE 2"),
            ],
            new ControllerSettings(true, false, false, null, null, "normal"),
            false,
            "DDR5") { Nitro = "1/2/0", BankHashing = true },
        new MemoryClocks(2000, 3000, 3000, 1.2, 1.1, 0.95, 0.95, 0x620205, false) { VddMiscVolts = 1.1 },
        []);

    public static InventoryReading Inventory { get; } = new(
        new HardwareInventory(
            new CpuIdentity("Processeur d'essai", "Marque d'essai", null, 8, 16, 3800, 8192, 32768, null, ["AVX2"], true, false, false),
            new BoardIdentity("Marque d'essai", "Carte d'essai", "Marque d'essai", "1.0", new DateTime(2026, 1, 2)),
            [new MemoryModuleInfo("DIMM_A2", 16L << 30, 6000, 4800, "Marque d'essai", "ESSAI-1", 5, 1100, 1100, 1350, "DIMM", 1)],
            [
                new GpuIdentity(
                    new GpuInfo(Graphics, HardwareVendor.Nvidia, "1.0", new DateTime(2026, 1, 2), GraphicsId, false),
                    8L << 30,
                    new NvidiaGpuState { Name = Graphics, TemperatureC = 50, SlowdownTemperatureC = 90, ShutdownTemperatureC = 95, PowerLimitWatts = 200 }),
            ],
            [new DiskIdentity("Disque d'essai", "NVMe", "SSD", 1L << 40, "1.0", 40, 1, 100)],
            [new BatteryIdentity("Batterie d'essai", "Marque d'essai", 50000, 45000, 12000, 100)]),
        new MachineDetails(
            new SystemIdentity("Marque d'essai", "PC d'essai", FormFactor.Laptop, new WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 1000), "64 bits", new DateTime(2026, 1, 2), new DateTime(2026, 1, 3), FirmwareKind.Uefi, true, null, TpmNeedsAdministrator: true),
            new MemorySlots(4, 128L << 30),
            [new DisplayIdentity(Screen, Graphics, "HDMI", 1920, 1080, 60, 1920, 1080, false, false, 8)],
            [new NetworkAdapterIdentity("Réseau", "Carte réseau d'essai", NetworkKind.Ethernet, true, 1_000_000_000)],
            [new AudioDeviceIdentity("Son d'essai", "Marque d'essai")]),
        [Spd],
        SpdRead: true);

    /// <summary>« tCL 30 tRP 38 » : un nom, puis ses cycles.</summary>
    private static IEnumerable<MemoryTiming> Timings(TimingGroup group, string text) =>
        text.Split(' ').Chunk(2).Select(t => new MemoryTiming(t[0], group, int.Parse(t[1], System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>Un pilote tiers de carte graphique, un écran virtuel et un pilote sans signature.</summary>
    public static DriversReading Drivers { get; } = new(
        [
            new DriverEntry(Graphics, "DISPLAY", DriverGroup.Graphics, GraphicsId, "1.0", new DateTime(2026, 1, 2), "Marque d'essai", "Marque d'essai", "oem1.inf", true, "Marque d'essai"),
            new DriverEntry("Écran virtuel d'essai", "DISPLAY", DriverGroup.Graphics, @"ROOT\DISPLAY\0000", "1.0", null, "Marque d'essai", "Marque d'essai", "oem2.inf", true, "Marque d'essai"),
            new DriverEntry("Périphérique d'essai", null, DriverGroup.Other, @"ROOT\ESSAI", null, null, null, null, null, false, null),
        ],
        new HardwareProfile { Gpus = [Inventory.Inventory.Gpus[0].Info] });

    public static ProcessReading Processes { get; } = new(
        [new RawProcess(4321, "essai", @"C:\Essai\essai.exe", TimeSpan.FromSeconds(1), 50L << 20, 40L << 20, 0, 1, new DateTime(2026, 1, 3))],
        new Dictionary<int, double>());

    /// <summary>Les pièces de la fiche « J'ai changé une pièce ».</summary>
    public static IReadOnlyList<HardwarePart> Parts { get; } = [new(PartKind.Screen, "ecran-essai", Screen), new(PartKind.Graphics, "carte-essai", Graphics)];

    /// <summary>
    /// Trois passes du benchmark : une d'une autre édition, puis deux qui se comparent, avec un pilote changé entre elles. La
    /// dernière a un test de chaque sorte et ses capteurs.
    /// </summary>
    public static IReadOnlyList<BenchmarkReport> BenchmarkRuns { get; } =
    [
        Run(1, 9000) with { Version = "0.8.5", Edition = 0 },
        Run(2, 10000),
        Run(3, 10500) with { GpuDriver = "2.0", RayTracingScore = 9000 },
    ];

    /// <summary>Deux résultats du même test, de quoi montrer une courbe et ses lignes.</summary>
    public static IReadOnlyList<BenchmarkEntry> Scores { get; } =
    [
        new("cpu-single", 100, true, new DateTimeOffset(2026, 1, 3, 12, 0, 0, TimeSpan.Zero)),
        new("cpu-single", 110, true, new DateTimeOffset(2026, 1, 4, 12, 0, 0, TimeSpan.Zero), "détail d'essai"),
    ];

    /// <summary>Un lecteur analysé, avec une ligne de chaque sorte : dossier connu, gros fichier, petits fichiers, dossier illisible.</summary>
    public static SpaceReport Space()
    {
        var pagefile = new SpaceFile(@"X:\pagefile.sys", "pagefile.sys", 2L << 30);
        var root = new SpaceNode { Path = @"X:\", Name = "X:", Bytes = 6L << 30, OtherBytes = 1L << 30, OtherFiles = 12 };
        root.Folders.Add(new SpaceNode { Path = @"X:\Windows.old", Name = "Windows.old", Bytes = 3L << 30, Parent = root });
        root.Folders.Add(new SpaceNode { Path = @"X:\Essai", Name = "Essai", Inaccessible = true, Parent = root });
        root.BigFiles.Add(pagefile);
        return new SpaceReport(root, [pagefile], 13, 2, 1, TimeSpan.FromSeconds(1));
    }

    /// <summary>Une ligne de plantage et une qui n'en est pas une, une source lue et une qui ne l'est pas.</summary>
    public static CrashTimeline Crashes => new(
        [
            new(new DateTime(2026, 1, 4, 12, 0, 0), true, CrashTimelineKind.BlueScreen, "Code d'arrêt d'essai"),
            new(new DateTime(2026, 1, 3), false, CrashTimelineKind.Update, "Correctif d'essai (KB5000001)"),
        ],
        [new(Texts.T("Écrans bleus, bouton et arrêts non expliqués"), CrashTimelineState.Found, 1), new(Texts.T("Corrections de MAUS"), CrashTimelineState.NotRead)],
        new DateTime(2026, 1, 5));

    public static SensorReading Sensors() => new(
        new SensorSnapshot
        {
            At = DateTimeOffset.Now,
            CpuPercent = 10,
            CpuMhz = 3800,
            CpuTemperatureC = 50,
            CpuTjMaxC = 100,
            MemoryUsedBytes = 8L << 30,
            MemoryTotalBytes = 16L << 30,
            DiskActivePercent = 1,
            NetworkBytesPerSecond = 1000,
            Gpus = [new GpuSensor(Graphics, 5, 50, 1000, 30, 20, 40, 1500, 1L << 30, 90)],
            Readings = [new HardwareReading("Processeur d'essai", ReadingGroup.Cpu, Texts.T("Température"), ReadingKind.Temperature, 50)],
        },
        new SensorState(PawnIoInstalled: true, "1.0", EngineElevated: true, Failure: null, IsStalled: false, CpuMaxC: 100));

    /// <summary>Version de Windows de ce PC : celle de <see cref="TestBench.Snapshot"/>.</summary>
    public const string WindowsBuild = "26200.1000";

    public static DateTimeOffset LastTest { get; } = new(new DateTime(2026, 1, 5, 12, 0, 0, DateTimeKind.Local));

    /// <summary>La Corbeille du PC inventé : 2 Go, 40 éléments.</summary>
    public static Func<RecycleBinContent?> RecycleBin { get; } = () => new RecycleBinContent(2L << 30, 40);

    /// <summary>Le seul lecteur du PC inventé.</summary>
    public static Func<IReadOnlyList<WorkshopViewModel.DriveProbe>> Drives { get; } = () => [new(@"X:\", DriveType.Fixed, () => (400L << 30, 930L << 30))];

    /// <summary>
    /// Un audit de ce PC par les vrais modules qui ne lisent que l'<see cref="AuditContext"/> : les images montrent les phrases de MAUS,
    /// dans la langue choisie, sans qu'aucun texte ne soit recopié ici. Deux protections coupées et des réglages d'origine de Windows : de
    /// quoi remplir « À réparer » et « À optimiser ».
    /// </summary>
    public static async Task AuditAsync(TestBench bench)
    {
        const RegistryHive machine = RegistryHive.LocalMachine;
        const RegistryHive user = RegistryHive.CurrentUser;
        var registry = new FakeRegistry()
            .Set(machine, SecurityTradeoffModule.MemoryManagementKey, "FeatureSettingsOverride", 3)
            .Set(machine, SecurityTradeoffModule.MemoryManagementKey, "FeatureSettingsOverrideMask", 3)
            .Set(machine, SecurityTradeoffModule.CodeIntegrityConfigKey, "VulnerableDriverBlocklistEnable", 0)
            .Set(machine, PrivacyKeys.DataCollectionState, "AllowTelemetry", 3)
            .Set(user, PrivacyKeys.AdvertisingUser, "Enabled", 1)
            .Set(user, PrivacyKeys.PrivacyUser, "TailoredExperiencesWithDiagnosticDataEnabled", 1)
            .Set(user, GameBarKeys.GameBarUser, "AutoGameModeEnabled", 0);
        var cim = new FakeCim().Answer(MemoryModule.MemoryQuery, new Dictionary<string, object?>
        {
            ["DeviceLocator"] = "DIMM_A2", ["Capacity"] = 16UL << 30, ["Speed"] = 6000u, ["ConfiguredClockSpeed"] = 4800u, ["Manufacturer"] = "Marque d'essai", ["PartNumber"] = "ESSAI-1", ["SMBIOSMemoryType"] = 34u,
        }).Answer(SecurityTradeoffModule.DeviceGuardQuery, CimScopes.DeviceGuard, new Dictionary<string, object?>
        {
            ["VirtualizationBasedSecurityStatus"] = 2u, ["SecurityServicesRunning"] = new uint[] { 2 }, ["SecurityServicesConfigured"] = new uint[] { 2 }, ["AvailableSecurityProperties"] = new uint[] { 1, 2, 3, 5, 7 },
        }).Answer(PrivacyKeys.DeliveryOptimizationQuery, PrivacyKeys.DeliveryOptimizationScope, new Dictionary<string, object?> { ["DownloadMode"] = (byte)0, ["DownloadModeProvider"] = 1 })
            .Answer(CimQueries.OptionalFeatures, new Dictionary<string, object?> { ["Name"] = "Microsoft-Hyper-V-All", ["InstallState"] = 2u });
        var effects = new FakeSystemParameters { MinimizeAnimation = true };
        foreach (var effect in new[]
        {
            SpiGet.DragFullWindows, SpiGet.FontSmoothing, SpiGet.ComboBoxAnimation, SpiGet.ListBoxSmoothScrolling, SpiGet.MenuAnimation, SpiGet.SelectionFade,
            SpiGet.TooltipAnimation, SpiGet.CursorShadow, SpiGet.DropShadow, SpiGet.ClientAreaAnimation,
        })
        {
            effects.Values[effect] = true;
        }

        var hardware = new HardwareProfile { FormFactor = FormFactor.Desktop, Cpu = new CpuInfo("Processeur d'essai", HardwareVendor.Intel, 8, 16), Gpus = [Inventory.Inventory.Gpus[0].Info] };
        var context = TestContext.Create(registry, cim, parameters: effects, hardware: hardware, windows: bench.Snapshot.Windows, now: DateTimeOffset.Now);
        var engine = new AuditEngine([new PrivacyModule(), new VisualEffectsModule(), new GameBarModule(), new MemoryModule(), new SecurityTradeoffModule(), new OverclockingModule()]);

        bench.Snapshot = bench.Snapshot with { Hardware = hardware };
        bench.Results.Clear();
        bench.Results.AddRange(await engine.RunAsync(context));
        bench.Plan.Clear();
        bench.Plan.AddRange(FixEngine.Plan(engine, bench.Results, context));
    }

    /// <summary>La carte graphique à choisir dans les Tests ; sa mémoire n'est jamais ouverte.</summary>
    public sealed class GraphicsMemory : IGpuMemoryProvider
    {
        public IReadOnlyList<GpuAdapterInfo> Adapters() => [new(0, Graphics, 8L << 30)];

        public IGpuMemory Open(GpuAdapterInfo adapter) => throw new NotSupportedException("Aucun test ne tourne ici.");
    }

    private static BenchmarkReport Run(int day, double points)
    {
        var sensors = new BenchmarkSensorSummary { Samples = 10, MaxTemperatureC = 60, AverageClockMhz = 1500, AveragePowerWatts = 100, LimitTemperatureC = 90, ThermalSlowdownPercent = 0, HardwareBrakePercent = 0 };
        return new BenchmarkReport
        {
            Date = new DateTimeOffset(2026, 1, day, 12, 0, 0, TimeSpan.Zero),
            Edition = BenchmarkScoring.CurrentEdition,
            Api = "Direct3D 12",
            Gpu = Graphics,
            Cpu = "Processeur d'essai",
            GpuDriver = "1.0",
            WindowsBuild = "26200.1000",
            Threads = 16,
            RenderResolution = "1920×1080",
            Tests =
            [
                new BenchmarkTestResult("fractal", "gpu", 60, "images par seconde", points, 40) { Sensors = sensors },
                new BenchmarkTestResult("galaxy", "gpu", 30, "images par seconde", points / 2, 20) { Sensors = sensors },
                new BenchmarkTestResult("cpu-render", "cpu", 100, "millions de rayons par seconde", points) { Sensors = sensors },
                new BenchmarkTestResult("raytracing", "rt", 30, "images par seconde", 9000, 20) { Sensors = sensors },
            ],
            GpuScore = points,
            CpuScore = points,
            OverallScore = points,
            Completed = true,
        };
    }
}
