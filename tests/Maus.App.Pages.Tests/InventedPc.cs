using Maus.Core.Engine.Broker;
using Maus.Core.Follow;
using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Memory;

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
            Readings = [new HardwareReading("Processeur d'essai", ReadingGroup.Cpu, "Température", ReadingKind.Temperature, 50)],
        },
        new SensorState(PawnIoInstalled: true, "1.0", EngineElevated: true, Failure: null, IsStalled: false, CpuMaxC: 100));
}
