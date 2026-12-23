using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Maus.Core.Engine;
using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Localization;
using Maus.Core.Modules.M01Audit;
using Maus.Core.Modules.M02Repair;
using Maus.Core.Modules.M03Updates;
using Maus.Core.Modules.M04Privacy;
using Maus.Core.Modules.M05Power;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Modules.M07GameBar;
using Maus.Core.Modules.M08Bios;
using Maus.Core.Modules.M09Gpu;
using Maus.Core.Modules.M10Memory;
using Maus.Core.Modules.M11Health;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Modules.M13Security;
using Maus.Core.Modules.M14Display;
using Maus.Core.Modules.M15Overclocking;
using Maus.Core.Modules.M16Workshop;
using Maus.Core.Modules.M17Devices;
using Maus.Core.Modules.M18Network;
using Maus.Core.Modules.M19Backup;
using Maus.Core.Modules.M20Software;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using Maus.Core.Simple;
using Maus.Core.Tests.Modules.M01Audit;
using Maus.Core.Tests.Modules.M02Repair;
using Maus.Core.Tests.Modules.M03Updates;
using Maus.Core.Tests.Modules.M05Power;
using Maus.Core.Tests.Modules.M08Bios;
using Maus.Core.Tests.Modules.M09Gpu;
using Maus.Core.Tests.Modules.M12Startup;
using Maus.Core.Tests.Workshop;
using Maus.Core.Workshop;
using Microsoft.Win32;
using static Maus.Core.Modules.M04Privacy.PrivacyKeys;

namespace Maus.Core.Tests.Simple;

/// <summary>Les lecteurs que les modules reçoivent en dehors de l'<see cref="AuditContext"/> : tous à donner, aucun ne retombe sur le vrai PC.</summary>
internal sealed record ModuleReaders
{
    public required ISignatureVerifier Signatures { get; init; }

    public required IWinHttpProxyReader Proxy { get; init; }

    public required IStartupEnvironment Startup { get; init; }

    public required IFirmwareTypeSource StartupMode { get; init; }

    /// <summary><c>null</c> : DISM, demandé par les commandes du contexte.</summary>
    public required IImageHealthChecker? ImageHealth { get; init; }

    public required IWindowsUpdateAgent Updates { get; init; }

    /// <summary><c>null</c> : la liste livrée, relue chaque mois.</summary>
    public required WindowsLifecycleCatalog? Lifecycle { get; init; }

    public required IPowerPlatform Power { get; init; }

    public required IFirmwareVariableReader Firmware { get; init; }

    public required IGpuSchedulingReader Scheduling { get; init; }

    /// <summary><c>null</c> : la liste livrée, relue chaque mois.</summary>
    public required GpuDriverCatalog? Drivers { get; init; }

    public required IDeviceMemorySource Memory { get; init; }

    public required INvmeHealthReader Nvme { get; init; }

    public required IDisplayConfigReader Displays { get; init; }

    public required ICpuIdSource CpuId { get; init; }

    public required INvmlSource Nvml { get; init; }

    public required IWifiSource Wifi { get; init; }

    /// <summary>La seule fabrique des vingt modules pour les essais qui les prennent tous.</summary>
    /// <exception cref="InvalidOperationException">Un module de MAUS n'y figure pas.</exception>
    public IReadOnlyList<IAuditModule> CreateModules()
    {
        IReadOnlyList<IAuditModule> modules =
        [
            new RiskyChangesAuditModule(Signatures, M01Pc.WindowsDirectory, Proxy, Startup, StartupMode),
            new WindowsHealthModule(M01Pc.WindowsDirectory, ImageHealth),
            new WindowsUpdateModule(Updates, TimeSpan.FromSeconds(5), Lifecycle),
            new PrivacyModule(),
            new PowerModule(Power),
            new VisualEffectsModule(),
            new GameBarModule(),
            new BiosModule(Firmware, StartupMode),
            new GpuDriverModule(Scheduling, Drivers, StartupMode, Memory),
            new MemoryModule(),
            new HardwareHealthModule(Nvme),
            new StartupAppsModule(Startup),
            new SecurityTradeoffModule(),
            new DisplayModule(Displays),
            new OverclockingModule(),
            new WorkshopModule(CpuId, Nvml),
            new DevicesModule(),
            new NetworkModule(Wifi),
            new BackupModule(),
            new SoftwareUpdatesModule(PcImaginaire.ProgramFiles),
        ];
        RequireEveryModule(modules);
        return modules;
    }

    /// <summary>Les modules se cherchent par leur type, sans en créer aucun : leur constructeur sans paramètre prend les vrais lecteurs.</summary>
    internal static void RequireEveryModule(IEnumerable<IAuditModule> modules)
    {
        var missing = typeof(IAuditModule).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IAuditModule).IsAssignableFrom(t))
            .Except(modules.Select(m => m.GetType()))
            .Select(t => t.Name)
            .ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"Module absent des essais qui prennent tous les modules : {string.Join(", ", missing)}. L'ajouter à ModuleReaders.CreateModules (tests/Maus.Core.Tests/Simple/PcImaginaire.cs), "
                + "avec un faux lecteur pour tout ce qu'il lit en dehors de l'AuditContext.");
        }
    }
}

/// <summary>Ce que MAUS dirait d'un PC : les constats, les corrections proposées et l'accueil.</summary>
/// <param name="Blocked">Pourquoi MAUS n'appliquerait aucune de ces corrections pour l'instant ; <c>null</c> s'il le peut.</param>
/// <param name="At">Le moment de l'audit : une correction peut l'écrire dans Windows.</param>
internal sealed record PcAudit(IReadOnlyList<ModuleResult> Results, IReadOnlyList<PlannedChange> Plan, SimpleVerdict Home, string? Blocked, DateTimeOffset At);

/// <summary>
/// Un PC inventé, complet : les vingt modules le lisent ensemble, comme un vrai, et <see cref="AuditAsync"/> rend tout ce que MAUS en
/// dirait. Les noms, les chemins et les numéros sont inventés ; ceux du matériel et des logiciels connus servent à les reconnaître.
/// <para>
/// Ici, et ici seulement, une question à Windows sans réponse prévue fait échouer l'essai : WMI, commandes, paramètres de l'interface,
/// place d'un lecteur. Une valeur de registre, un fichier ou un événement absents restent une vraie réponse de Windows.
/// </para>
/// <para>
/// Il est midi le 24/09/2026 à l'horloge de ce PC, quel que soit le fuseau de la machine qui lance l'essai : toutes les dates partent de
/// <see cref="At"/>. Les listes relues chaque mois (pilotes, versions de Windows) sont figées ici.
/// </para>
/// </summary>
internal sealed class PcImaginaire
{
    public const string ProgramFiles = @"C:\Program Files";

    private const RegistryHive Hklm = RegistryHive.LocalMachine;
    private const RegistryHive Hkcu = RegistryHive.CurrentUser;
    private const long Gigabyte = 1024L * 1024 * 1024;
    private const string GpuName = "NVIDIA GeForce RTX 4070";
    private const string GpuId = @"PCI\VEN_10DE&DEV_2786&SUBSYS_00000000&REV_A1\4&1&0&0008";
    private const string CpuName = "13th Gen Intel(R) Core(TM) i7-13700K";
    private const string Winget = ProgramFiles + @"\WindowsApps\Microsoft.DesktopAppInstaller_1.28.0.0_x64__8wekyb3d8bbwe\winget.exe";

    private static readonly string[] SystemDrive = ["C:"];

    private static readonly GpuDriverCatalog Drivers = new()
    {
        CheckedOn = new DateOnly(2026, 9, 20),
        Branches =
        [
            new GpuDriverBranch
            {
                Id = "nvidia-game-ready",
                Vendor = HardwareVendor.Nvidia,
                Label = "GeForce Game Ready",
                NamePattern = @"GeForce\s+RTX",
                Scheme = DriverVersionScheme.NvidiaMarketing,
                LatestVersion = "621.47",
                ReleasedOn = new DateOnly(2026, 9, 18),
                DownloadUrl = "https://www.nvidia.com/fr-fr/drivers/",
            },
        ],
        ResizableBarCapable = new Dictionary<string, string> { ["Nvidia"] = @"RTX\s*40[5-9]0" },
        FrameGenerationPattern = @"RTX\s*40[5-9]0",
    };

    /// <summary>Dates de la 25H2 dans <c>m03-windows-lifecycle.json</c>, où leur source est citée.</summary>
    private static readonly WindowsLifecycleCatalog Lifecycle = new()
    {
        Windows10EndOfSupport = new DateOnly(2025, 10, 14),
        Releases =
        [
            new WindowsRelease { Build = 26200, Version = "25H2", HomePro = new DateOnly(2027, 10, 12), EnterpriseEducation = new DateOnly(2028, 10, 10) },
        ],
    };

    private readonly M01Pc _base = new();
    private readonly WindowsUpdateModuleTests.FakeUpdateAgent _updates;
    private readonly FakeEventLogs _events = new() { Oldest = At(6, 1).DateTime };
    private readonly FakeSystemParameters _parameters = new();
    private readonly FakePowerPlatform _power = new() { ActiveScheme = PowerSchemes.Balanced, EfficiencyClasses = 2, EffectiveMode = EffectivePowerMode.MaxPerformance };
    private ImageHealth _imageHealth = ImageHealth.Healthy;

    private readonly bool _elevated;

    private PcImaginaire(bool script = false, bool managed = false, bool elevated = true)
    {
        _elevated = elevated;
        _updates = new WindowsUpdateModuleTests.FakeUpdateAgent
        {
            Results = new AutomaticUpdatesResults((script ? At(8, 20, 8) : At(9, 24, 8)).UtcDateTime),
            History = [Update("KB5124008", At(9, 14, 9), succeeded: true), Update("KB5000001", At(8, 12, 9), succeeded: true)],
        };
        Machine(managed);
        WindowsState();
        Settings();
        if (script)
        {
            WindowsDefaults();
            ChangedByAScript();
        }

        if (!elevated)
        {
            WithoutRights();
        }
    }

    /// <summary>PC de bureau entretenu : rien à réparer, réglages conseillés en place.</summary>
    public static PcImaginaire Sain() => new();

    /// <summary>Le même PC, aux réglages d'origine de Windows, après un script « d'optimisation » qui a coupé des protections et des services.</summary>
    public static PcImaginaire AbimeParUnScript() => new(script: true);

    /// <summary>Le PC abîmé, joint au domaine d'une organisation : MAUS explique, et ne corrige rien.</summary>
    public static PcImaginaire AbimeEtGere() => new(script: true, managed: true);

    /// <summary>Le PC abîmé, audité sans les droits administrateur : Windows refuse une partie des lectures.</summary>
    public static PcImaginaire AbimeSansDroits() => new(script: true, elevated: false);

    private FakeRegistry Registry => _base.Registry;

    internal FakeCim Cim => _base.Cim;

    /// <summary>Une date de 2026 à l'horloge du PC : la même heure affichée dans tous les fuseaux.</summary>
    private static DateTimeOffset At(int month, int day, int hour = 12) => new(new DateTime(2026, month, day, hour, 0, 0, DateTimeKind.Local));

    private static Dictionary<string, object?> Row(params (string Name, object? Value)[] values) => values.ToDictionary(v => v.Name, v => v.Value);

    // ----- Le matériel -----

    private void Machine(bool managed)
    {
        var processor = Row(
            ("Name", CpuName), ("Manufacturer", "GenuineIntel"), ("NumberOfCores", 16u), ("NumberOfLogicalProcessors", 24u), ("MaxClockSpeed", 3400u),
            ("L2CacheSize", 24576u), ("L3CacheSize", 30720u), ("SocketDesignation", "LGA1700"), ("VirtualizationFirmwareEnabled", true));
        var board = Row(("Manufacturer", "Atelier Exemple"), ("Product", "Carte Exemple Z790"), ("Version", "1.0"));
        var disk = Row(
            ("DeviceId", "0"), ("FriendlyName", "SSD Exemple 1 To"), ("MediaType", (ushort)4), ("BusType", (ushort)17), ("HealthStatus", (ushort)0),
            ("Size", 1_000_204_886_016UL), ("SpindleSpeed", 0u), ("FirmwareVersion", "1.0"));
        Cim
            .Answer(HardwareProfileBuilder.ComputerSystemQuery, Row(("Manufacturer", "Atelier Exemple"), ("Model", "Tour 100"), ("PCSystemTypeEx", 1u), ("PartOfDomain", managed)))
            .Answer("SELECT ChassisTypes FROM Win32_SystemEnclosure", Row(("ChassisTypes", new ushort[] { 3 })))
            .Answer("SELECT DeviceID FROM Win32_Battery")
            .Answer(LastRestart.BootQuery, Row(("LastBootUpTime", At(9, 24, 7).DateTime)))
            .Answer(HardwareInventoryReader.BatteryStaticQuery, CimScopes.Wmi)
            .Answer(HardwareInventoryReader.BatteryStatusQuery, CimScopes.Wmi)
            .Answer("SELECT InstanceName, FullChargedCapacity FROM BatteryFullChargedCapacity", CimScopes.Wmi)
            .Answer("SELECT InstanceName, CycleCount FROM BatteryCycleCount", CimScopes.Wmi)
            .Answer(HardwareInventoryReader.BoardQuery, board)
            .Answer(BiosModule.BoardQuery, board)
            .Answer(BiosModule.BiosQuery, Row(("Manufacturer", "BIOS Exemple"), ("SMBIOSBIOSVersion", "2.40"), ("ReleaseDate", At(5, 4).DateTime)))
            .Answer("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor", processor)
            .Answer(HardwareInventoryReader.ProcessorQuery, processor)
            .Answer(WorkshopModule.VirtualizationQuery, processor)
            .Answer(WorkshopModule.HypervisorQuery, Row(("HypervisorPresent", true)))
            .Answer(HardwareHealthModule.DiskQuery, CimScopes.Storage, disk)
            .Answer(HardwareInventoryReader.DiskQuery, CimScopes.Storage, disk)
            .Answer(HardwareHealthModule.PartitionQuery, CimScopes.Storage, Row(("DiskNumber", 0u), ("DriveLetter", 'C')))
            .Answer(DiskSetup.DiskQuery, CimScopes.Storage, Row(("Number", 0u), ("BusType", (ushort)17), ("Size", 1_000_204_886_016UL), ("IsBoot", true)))
            .Answer(HardwareHealthModule.ReliabilityQuery, CimScopes.Storage, Row(
                ("DeviceId", "0"), ("Wear", (byte)3), ("Temperature", (byte)38), ("TemperatureMax", (byte)70), ("ReadErrorsUncorrected", 0UL), ("ReadLatencyMax", 20u), ("PowerOnHours", 1200u)))
            .Answer(HardwareProfileBuilder.VideoControllerQuery, Row(
                ("Name", GpuName), ("PNPDeviceID", GpuId), ("DriverVersion", "32.0.16.2147"), ("DriverDate", At(9, 17).DateTime), ("InfFilename", "oem157.inf")))
            .AnswerMethod(GpuDriverModule.DeviceQuery(GpuId), "GetDeviceProperties", Row(("deviceProperties", new[]
            {
                Property("DEVPKEY_PciDevice_CurrentLinkWidth", 16u),
                Property("DEVPKEY_PciDevice_MaxLinkWidth", 16u),
                Property("DEVPKEY_PciDevice_CurrentLinkSpeed", 1u),
                Property("DEVPKEY_PciDevice_MaxLinkSpeed", 4u),
                Property("DEVPKEY_Device_BusNumber", 1u),
                Property("DEVPKEY_PciDevice_IsTunneledDevice", false),
            })))
            .Answer(DevicesModule.ProblemQuery)
            .Answer(GpuDriverModule.PciDevicesQuery, GpuDriverModuleTests.PciDevice(GpuId, "0300", 0))
            .Answer(DriverInventoryReader.DriverQuery, Driver(GpuName, "DISPLAY", GpuId, "32.0.16.2147", "oem157.inf"), Driver("Carte réseau Exemple 2.5G", "NET", @"PCI\EXEMPLE\1", "1.2.3.4", "oem12.inf"))
            .Answer(NetworkModule.AdaptersQuery, CimScopes.StandardCimv2, Row(
                ("Name", "Ethernet"), ("InterfaceDescription", "Carte réseau Exemple 2.5G"), ("MediaConnectState", 1u), ("ReceiveLinkSpeed", 1_000_000_000UL), ("NdisPhysicalMedium", 14u), ("HardwareInterface", true)));
        Memory(6000);
        Registry
            .Set(Hklm, BiosModule.CpuKey, "Identifier", "Intel64 Family 6 Model 183 Stepping 1")
            .Set(Hklm, BiosModule.CpuKey, "Update Revision", new byte[] { 0x2F, 0x01, 0, 0 })
            .Set(Hklm, BiosModule.CpuKey, "Previous Update Revision", new byte[] { 0x2F, 0x01, 0, 0 });
        _base.Commands
            .Answer("nvidia-smi --query-gpu=pci.bus_id,driver_version,name --format=csv,noheader", $"00000000:01:00.0, 621.47, {GpuName}\r\n")
            .Answer("nvidia-smi --query-gpu=pci.bus_id,pcie.link.width.current,pcie.link.width.max --format=csv,noheader", "00000000:01:00.0, 16, 16\r\n")
            .Answer("nvidia-smi -q -d MEMORY", "GPU 00000000:01:00.0\n    BAR1 Memory Usage\n        Total                             : 16384 MiB\n")
            .Answer("fsutil.exe behavior query DisableDeleteNotify", "NTFS DisableDeleteNotify = 0  (Autorise l'envoi)\r\nReFS DisableDeleteNotify = 0  (Autorise l'envoi)\r\n");
        _base.Files.SetDrive(@"C:\", 400 * Gigabyte, 930 * Gigabyte);
    }

    /// <param name="speed">Vitesse à laquelle la mémoire tourne ; la référence en annonce 6000.</param>
    private void Memory(uint speed)
    {
        Dictionary<string, object?>[] memory = [Dimm("DIMM_A2", "BANK 1", speed), Dimm("DIMM_B2", "BANK 3", speed)];
        Cim.Answer(MemoryModule.MemoryQuery, memory).Answer(HardwareHealthModule.MemoryQuery, memory).Answer(HardwareInventoryReader.MemoryQuery, memory);
    }

    private static Dictionary<string, object?> Driver(string name, string family, string id, string version, string package) => Row(
        ("DeviceName", name), ("FriendlyName", name), ("DeviceClass", family), ("DeviceID", id), ("DriverVersion", version), ("DriverProviderName", "Éditeur Exemple"),
        ("Manufacturer", "Éditeur Exemple"), ("InfName", package), ("IsSigned", true), ("Signer", "Éditeur Exemple"));

    private static CimRow Property(string key, object data) => new(Row(("KeyName", key), ("Data", data)));

    private static Dictionary<string, object?> Dimm(string slot, string bank, uint configuredSpeed) => Row(
        ("DeviceLocator", slot), ("BankLabel", bank), ("Capacity", 16UL * Gigabyte), ("Speed", 6000u), ("ConfiguredClockSpeed", configuredSpeed), ("Manufacturer", "Kingston"),
        ("PartNumber", "KF560C36BBEK2-32"), ("SMBIOSMemoryType", 34u), ("ConfiguredVoltage", 1350u), ("MinVoltage", 1100u), ("MaxVoltage", 1100u), ("FormFactor", 8u), ("Attributes", 1u));

    // ----- L'état de Windows -----

    private void WindowsState()
    {
        const string cumulative = WindowsUpdateModule.PackagesKey + @"\Package_for_RollupFix~0123456789abcdef~amd64~~26100.9550.1.1";
        Registry
            .Set(Hklm, cumulative, "CurrentState", WindowsUpdateModule.PackageInstalled)
            .Set(Hklm, cumulative, "InstallLocation", @"C:\Windows\SoftwareDistribution\Download\0a1b\metadata\Windows11.0-KB5124008-x64\");
        Cim
            .Answer(WindowsHealthModule.WmiProbeQuery, Row(("Caption", "Microsoft Windows 11 Professionnel")))
            .Answer(WindowsHealthModule.VolumeQuery("C:"), Row(("DriveLetter", "C:"), ("DirtyBitSet", false)))
            .Answer(WindowsHealthModule.ReliabilityQuery(At(9, 24)), Row(("SystemStabilityIndex", 9.2), ("TimeGenerated", At(9, 24, 9).DateTime)))
            .Answer(WindowsUpdateModule.QfeQuery, Row(("HotFixID", "KB5124008"), ("InstalledOn", "9/14/2026")), Row(("HotFixID", "KB5000001"), ("InstalledOn", "8/12/2026")))
            .Answer(BackupModule.RestorePointsQuery, CimScopes.SystemRestore, Row(("SequenceNumber", 41u), ("CreationTime", At(9, 20).UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ".000000-000")))
            .Answer(BiosModule.BitLockerQuery, CimScopes.BitLocker, Row(("DeviceID", VolumeId), ("DriveLetter", "C:"), ("ProtectionStatus", 0u), ("VolumeType", 0u)))
            .AnswerMethod(BitLockerState.VolumeQuery(VolumeId), BitLockerState.ConversionMethod, Row(("ReturnValue", 0u), ("ConversionStatus", 0u), ("EncryptionPercentage", 0u)), CimScopes.BitLocker)
            .Answer(SecurityTradeoffModule.DeviceGuardQuery, CimScopes.DeviceGuard, Row(
                ("VirtualizationBasedSecurityStatus", 2u), ("SecurityServicesRunning", new uint[] { 2 }), ("SecurityServicesConfigured", new uint[] { 2 }), ("AvailableSecurityProperties", new uint[] { 1, 2, 3, 5, 7 })))
            .Answer(CimQueries.OptionalFeatures, [.. OptionalFeatures.Select(f => Row(("Name", f), ("InstallState", 2u)))])
            .Answer(DiagTrackQuery, Row(("Name", "DiagTrack"), ("StartMode", "Auto"), ("State", "Running")))
            .Answer(CeipTasksQuery, TaskSchedulerScope, [.. Tasks.Where(t => t["TaskPath"] is CeipFolder)])
            .Answer(DeliveryOptimizationQuery, DeliveryOptimizationScope, Row(("DownloadMode", (byte)0), ("DownloadModeProvider", 1)))
            .Answer(StartupAppsModule.TasksQuery, StartupAppsModule.TaskSchedulerScope, Tasks)
            .Answer(WakeReport.TasksQuery, CimScopes.TaskScheduler, Tasks)
            .Answer(M01Pc.FirewallProductQuery, CimScopes.SecurityCenter2);
        Defender(on: true);
        Registry
            .Set(Hklm, BiosModule.ServicingKey, "UEFICA2023Status", "Updated")
            .Set(Hklm, BiosModule.ServicingKey, "WindowsUEFICA2023Capable", 2)
            .Set(Hklm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SPP\Clients", "{09F7EDC5-294E-4180-AF6A-FB0E6A0E9513}", SystemDrive)
            .Set(Hklm, InstalledPrograms.UninstallPath + @"\Sauvegarde", "DisplayName", "Macrium Reflect");
        _events.Add(StartupAppsModule.PerformanceLog, "Microsoft-Windows-Diagnostics-Performance", 100, At(9, 24, 7).DateTime, new Dictionary<string, string> { ["BootTime"] = "21400", ["MainPathBootTime"] = "9200" });
        _events.Add("System", BiosModule.TpmWmiProvider, 1808, At(9, 22).DateTime);
        _base.Packages.Packages.RemoveAll(p => p.Name == "Microsoft.DesktopAppInstaller");
        _base.Packages.Packages.Add(new InstalledPackage("Microsoft.DesktopAppInstaller", "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe", "1.28.0.0", "CN=Microsoft Corporation", Path.GetDirectoryName(Winget)));
        Plans("""
            GUID du mode de gestion de l'alimentation : 381b4222-f694-41f0-9685-ff5bb260df2e  (Utilisation normale) *
            GUID du mode de gestion de l'alimentation : 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (Performances élevées)
            GUID du mode de gestion de l'alimentation : a1841308-3541-4fab-bc81-f71556f20b4a  (Économie d'énergie)
            """);
        _base.Packages.Add(GameBarKeys.GameBarPackage).Add("MicrosoftWindows.Client.WebExperience");
        _base.Files
            .AddFile(Winget)
            .AddFile(OtherProgram)
            .SetVersionInfo(OtherProgram, "Éditeur Exemple", "Sauvegarde Exemple")
            .SetVersionInfo(ServiceHost, "Microsoft Corporation", "Microsoft® Windows® Operating System")
            .SetVersionInfo(DefenderProgram, "Microsoft Corporation", "Microsoft® Windows® Operating System")
            .SetVersionInfo(@"C:\Windows\System32\SecurityHealthSystray.exe", "Microsoft Corporation", "Microsoft® Windows® Operating System")
            .SetVersionInfo(@"C:\Program Files (x86)\Steam\steam.exe", "Valve Corporation", "Steam");
        _base.Commands.Answer($"{Winget} upgrade --source winget --disable-interactivity", "Aucun package installé ne correspond aux critères d'entrée.\r\n");
    }

    private void Plans(string list) => _base.Commands.Answer("powercfg /list", list);

    private static UpdateHistoryEntry Update(string number, DateTimeOffset at, bool succeeded) =>
        new("00000000-0000-0000-0000-0000000" + number[2..].PadLeft(5, '0'), $"Mise à jour cumulative pour Windows 11 ({number})", at.UtcDateTime, 1, succeeded ? 2 : 4, succeeded ? 0 : unchecked((int)0x800F081F), "MoUpdateOrchestrator", null);

    private const string ServiceHost = @"C:\Windows\System32\svchost.exe";
    private const string DefenderProgram = @"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18.26080.1-0\MsMpEng.exe";

    /// <summary>Le seul programme d'un autre éditeur que Microsoft qui ait un service et une tâche planifiée sur ce PC.</summary>
    private const string OtherProgram = ProgramFiles + @"\Sauvegarde Exemple\agent.exe";

    private const string CeipFolder = @"\Microsoft\Windows\Customer Experience Improvement Program\";

    /// <summary>Fonctions facultatives présentes et désactivées : Windows les liste aussi. Recall n'y est pas, comme sur un PC qui n'est pas Copilot+.</summary>
    private static readonly string[] OptionalFeatures = ["SMB1Protocol", "Microsoft-Hyper-V-All", "VirtualMachinePlatform", "Containers-DisposableClientVM"];

    /// <summary>
    /// Quelques tâches planifiées, dont une hors du dossier de Windows : la même liste pour toutes les questions. Celles du dossier
    /// UpdateOrchestrator ont leur propre question, et leur propre réponse (<see cref="M01Pc.SetUpdateTasks"/>).
    /// </summary>
    private static readonly Dictionary<string, object?>[] Tasks =
        [
            ScheduledTask(@"\Microsoft\Windows\Defrag\", "ScheduledDefrag", @"%windir%\system32\defrag.exe", "-c -h -o -$"),
            ScheduledTask(CeipFolder, "Consolidator", @"%SystemRoot%\System32\wsqmcons.exe"),
            ScheduledTask(CeipFolder, "UsbCeip", executable: null),
            ScheduledTask(@"\Exemple\", "Sauvegarde hebdomadaire", $"\"{OtherProgram}\"", "/planifiee"),
        ];

    /// <summary>Tâche activée, qui ne réveille pas le PC et ne se lance pas à l'ouverture de session.</summary>
    /// <param name="executable"><c>null</c> : la tâche appelle un composant de Windows, sans ligne de commande.</param>
    private static Dictionary<string, object?> ScheduledTask(string path, string name, string? executable, string? arguments = null) => Row(
        ("TaskPath", path), ("TaskName", name), ("State", 3u),
        ("Settings", new CimRow(Row(("Enabled", true), ("WakeToRun", false)))),
        ("Triggers", new[] { new CimRow(Row(("Enabled", true), ("StartBoundary", "2026-01-05T12:00:00"))) }),
        ("Actions", new[] { new CimRow(executable is null ? Row(("ClassId", "{00000000-0000-0000-0000-000000000000}")) : Row(("Execute", executable), ("Arguments", arguments))) }));

    /// <summary>
    /// Les services en démarrage automatique : ceux que le registre de ce PC dit automatiques (2), la télémétrie de Windows, et un seul d'un
    /// autre éditeur. Un service absent de cette liste arrête l'essai au lieu de manquer dans la réponse.
    /// </summary>
    private Dictionary<string, object?>[] AutomaticServices()
    {
        Dictionary<string, (string Name, string Command)> known = new(StringComparer.OrdinalIgnoreCase)
        {
            ["UsoSvc"] = ("Service Orchestrator pour les mises à jour", ServiceHost + " -k netsvcs -p"),
            ["CryptSvc"] = ("Services de chiffrement", ServiceHost + " -k NetworkService -p"),
            ["Audiosrv"] = ("Audio Windows", ServiceHost + " -k LocalServiceNetworkRestricted -p"),
            ["WSearch"] = ("Windows Search", @"C:\Windows\system32\SearchIndexer.exe /Embedding"),
            ["WinDefend"] = ("Service Microsoft Defender Antivirus", $"\"{DefenderProgram}\""),
            ["mpssvc"] = ("Pare-feu Windows Defender", ServiceHost + " -k LocalServiceNoNetworkFirewall -p"),
            ["DiagTrack"] = ("Expériences des utilisateurs connectés et télémétrie", ServiceHost + " -k utcsvc -p"),
            ["SauvegardeExemple"] = ("Service Sauvegarde Exemple", $"\"{OtherProgram}\" /service"),
        };
        return [.. _base.Services.Where(s => s.Value == 2).Select(s => s.Key).Concat(["DiagTrack", "SauvegardeExemple"])
            .Select(name => Row(("Name", name), ("DisplayName", known[name].Name), ("PathName", known[name].Command), ("StartMode", "Auto")))];
    }

    private const string VolumeId = @"\\?\Volume{00000000-0000-0000-0000-000000000001}\";

    private void Defender(bool on)
    {
        Cim
            .Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, Row(("RealTimeProtectionEnabled", on), ("IsTamperProtected", on)))
            .Answer(RiskyChangesAuditModule.DefenderPartsQuery, CimScopes.Defender, Row(
                ("AMRunningMode", "Normal"), ("RealTimeProtectionEnabled", on), ("BehaviorMonitorEnabled", on), ("IoavProtectionEnabled", on), ("OnAccessProtectionEnabled", on)))
            .Answer(WindowsUpdateModule.DefenderQuery, CimScopes.Defender, Row(
                ("AMRunningMode", "Normal"), ("AntivirusEnabled", true), ("AntivirusSignatureAge", 0u), ("AntivirusSignatureVersion", "1.459.388.0"), ("AntivirusSignatureLastUpdated", At(9, 24, 8).DateTime)));
    }

    // ----- Les réglages de la personne -----

    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private void Settings()
    {
        Registry
            .Set(Hkcu, Advanced, "ShowTaskViewButton", 0)
            .Set(Hkcu, Advanced, "TaskbarAnimations", 0)
            .Set(Hkcu, Advanced, "ListviewShadow", 0)
            .Set(Hkcu, Advanced, "TaskbarDa", 0)
            .Set(Hkcu, Advanced, "IconsOnly", 0)
            .Set(Hkcu, Advanced, "ListviewAlphaSelect", 1)
            .Set(Hkcu, Advanced, "Start_TrackProgs", 0)
            .Set(Hkcu, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0)
            .Set(Hkcu, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 3)
            .Set(Hkcu, @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0)
            .Set(Hkcu, @"Software\Microsoft\Windows\DWM", "AlwaysHibernateThumbnails", 0)
            .Set(Hkcu, @"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1)
            .Set(Hkcu, @"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0)
            .Set(Hkcu, @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1)
            .Set(Hkcu, @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1)
            .Set(Hkcu, AdvertisingUser, "Enabled", 0)
            .Set(Hkcu, StartupAppsModule.ApprovedPath + @"\Run", "Steam", (byte[])[3, 0, 0, 0, .. BitConverter.GetBytes(At(9, 20).ToFileTime())])
            .Set(Hkcu, SiufRules, "NumberOfSIUFInPeriod", 0)
            .Set(Hkcu, Advanced, "Start_IrisRecommendations", 0)
            .Set(Hkcu, SearchSettingsUser, "IsDynamicSearchBoxEnabled", 0)
            .Set(Hkcu, ExplorerPolicy, "DisableSearchBoxSuggestions", 1)
            .Set(Hklm, DataCollectionPolicy, "LimitDiagnosticLogCollection", 1)
            .Set(Hklm, DataCollectionPolicy, "LimitDumpCollection", 1)
            .Set(Hklm, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", PowerSchemes.OverlayBestPerformance.ToString())
            .Set(Hkcu, PrivacyUser, "TailoredExperiencesWithDiagnosticDataEnabled", 0)
            .Set(Hklm, DataCollectionState, "AllowTelemetry", 1)
            .Set(Hkcu, GameBarKeys.GameDvrUser, "HistoricalCaptureEnabled", 0)
            .Set(Hkcu, GameBarKeys.GameDvrUser, "AppCaptureEnabled", 0)
            .Set(Hkcu, GameBarKeys.GameConfigStore, "GameDVR_Enabled", 0)
            .Set(Hkcu, GameBarKeys.GameBarUser, "UseNexusForGameBarEnabled", 0)
            .Set(Hkcu, GameBarKeys.GameBarUser, "AutoGameModeEnabled", 1);
        foreach (var suggestion in PrivacyRegistryChecks.SettingsSuggestionValues.Concat(PrivacyRegistryChecks.TipsAndSilentAppsValues).Concat(PrivacyRegistryChecks.LockScreenTipsValues))
        {
            Registry.Set(Hkcu, ContentDelivery, suggestion, 0);
        }

        _parameters.MinimizeAnimation = false;
        _parameters.Values[SpiGet.DragFullWindows] = true;
        _parameters.Values[SpiGet.FontSmoothing] = true;
        foreach (var effect in new[]
        {
            SpiGet.ClientAreaAnimation, SpiGet.MenuAnimation, SpiGet.TooltipAnimation, SpiGet.SelectionFade, SpiGet.CursorShadow, SpiGet.DropShadow, SpiGet.ComboBoxAnimation,
            SpiGet.ListBoxSmoothScrolling,
        })
        {
            _parameters.Values[effect] = false;
        }
    }

    /// <summary>Les réglages d'une installation neuve, à la place de ceux que MAUS conseille.</summary>
    private void WindowsDefaults()
    {
        Registry
            .Set(Hklm, DataCollectionState, "AllowTelemetry", 3)
            .Set(Hkcu, PrivacyUser, "TailoredExperiencesWithDiagnosticDataEnabled", 1)
            .Set(Hkcu, AdvertisingUser, "Enabled", 1)
            .Set(Hkcu, @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 0)
            .Set(Hkcu, @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 0)
            .Set(Hkcu, SearchSettingsUser, "IsDynamicSearchBoxEnabled", 1)
            .Set(Hkcu, ExplorerPolicy, "DisableSearchBoxSuggestions", 0)
            .Set(Hklm, DataCollectionPolicy, "LimitDiagnosticLogCollection", 0)
            .Set(Hklm, DataCollectionPolicy, "LimitDumpCollection", 0)
            .Set(Hkcu, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1)
            .Set(Hkcu, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 0)
            .Set(Hkcu, @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 1);
        foreach (var name in new[] { "ShowTaskViewButton", "TaskbarAnimations", "ListviewShadow", "TaskbarDa", "Start_TrackProgs", "Start_IrisRecommendations" })
        {
            Registry.Set(Hkcu, Advanced, name, 1);
        }

        foreach (var suggestion in PrivacyRegistryChecks.SettingsSuggestionValues.Concat(PrivacyRegistryChecks.TipsAndSilentAppsValues).Concat(PrivacyRegistryChecks.LockScreenTipsValues))
        {
            Registry.Set(Hkcu, ContentDelivery, suggestion, 1);
        }

        foreach (var effect in _parameters.Values.Keys.ToList())
        {
            _parameters.Values[effect] = true;
        }

        _parameters.MinimizeAnimation = true;
        Cim.Answer(DeliveryOptimizationQuery, DeliveryOptimizationScope, Row(("DownloadMode", (byte)1), ("DownloadModeProvider", 99)));
        Memory(4800);
    }

    // ----- Ce que le script a changé -----

    private void ChangedByAScript()
    {
        foreach (var service in new[] { "wuauserv", "UsoSvc", "WaaSMedicSvc", "BITS", "WSearch" })
        {
            _base.Services[service] = 4;
        }

        Defender(on: false);
        Registry
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware", 1)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", 1)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", 0)
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "NoAutoUpdate", 1)
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "UseWUServer", 1)
            .Set(Hklm, M01Pc.WuPolicy, "WUServer", "http://127.0.0.1:8530")
            .Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersion", 1)
            .Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersionInfo", "24H2")
            .Set(Hklm, M01Pc.UxSettings, "PauseUpdatesExpiryTime", At(1, 1).AddYears(20).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))
            .Set(Hklm, M01Pc.UacKey, "EnableLUA", 0)
            .Set(Hklm, M01Pc.UacKey, "ConsentPromptBehaviorAdmin", 0)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\WindowsFirewall\PublicProfile", "EnableFirewall", 0)
            .Set(Hklm, M01Pc.WebView2, "pv", "0.0.0.0")
            .Set(Hklm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SPP\Clients", "{09F7EDC5-294E-4180-AF6A-FB0E6A0E9513}", null)
            .Set(Hklm, SecurityTradeoffModule.MemoryManagementKey, "FeatureSettingsOverride", 3)
            .Set(Hklm, SecurityTradeoffModule.MemoryManagementKey, "FeatureSettingsOverrideMask", 3)
            .Set(Hklm, SecurityTradeoffModule.CodeIntegrityConfigKey, "VulnerableDriverBlocklistEnable", 0)
            .Set(Hkcu, StartupAppsModule.ApprovedPath + @"\Run", "Steam", new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })
            .Set(Hkcu, GameBarKeys.GameBarUser, "AutoGameModeEnabled", 0)
            .Set(Hklm, GameBarKeys.GameDvrPolicy, "AllowGameDVR", 0);
        Cim
            .Answer(M01Pc.ComputerSystemQuery, Row(("AutomaticManagedPagefile", false)))
            .Answer(M01Pc.PageFileQuery)
            .Answer(M01Pc.AntivirusQuery, CimScopes.SecurityCenter2, M01Pc.Product("Windows Defender", 393472u))
            .Answer(RiskyChangesAuditModule.FirewallProfileQuery, CimScopes.StandardCimv2, M01Pc.Profile("Domain", 1), M01Pc.Profile("Private", 1), M01Pc.Profile("Public", 0))
            .Answer(WindowsUpdateModule.QfeQuery, Row(("HotFixID", "KB5000001"), ("InstalledOn", "8/12/2026")))
            .Answer(BackupModule.RestorePointsQuery, CimScopes.SystemRestore)
            .Answer(SecurityTradeoffModule.DeviceGuardQuery, CimScopes.DeviceGuard, Row(
                ("VirtualizationBasedSecurityStatus", 0u), ("SecurityServicesRunning", Array.Empty<uint>()), ("SecurityServicesConfigured", Array.Empty<uint>()), ("AvailableSecurityProperties", new uint[] { 1, 2, 3, 5, 7 })))
            .Answer(WorkshopModule.HypervisorQuery, Row(("HypervisorPresent", false)));
        _base.SetUpdateTasks(("Schedule Scan", false), ("Schedule Scan Static Task", false));
        _base.Commands
            .Answer("bcdedit.exe /enum {current}", M01Pc.BcdCurrent + "useplatformclock        Yes\r\n")
            .Answer("reagentc.exe /info", M01Pc.ReAgentEnabledFr.Replace("Enabled", "Disabled", StringComparison.Ordinal));
        Plans("""
            GUID du mode de gestion de l'alimentation : 381b4222-f694-41f0-9685-ff5bb260df2e  (Utilisation normale)
            GUID du mode de gestion de l'alimentation : e9a42b02-d5df-448d-aa00-03f14749eb61  (Performances optimales) *
            """);
        _power.ActiveScheme = PowerSchemes.UltimatePerformance;
        _base.Files.AddFile(M01Pc.Hosts, "127.0.0.1 localhost\r\n0.0.0.0 update.microsoft.com\r\n");
        _base.Packages.Packages.RemoveAll(p => p.Name is "Microsoft.SecHealthUI" or "Microsoft.WindowsStore");
        _imageHealth = ImageHealth.Repairable;
        _updates.History = [Update("KB5124008", At(9, 14, 9), succeeded: false), Update("KB5000001", At(8, 12, 9), succeeded: true)];

        // Service désactivé : ERROR_SERVICE_DISABLED (1058, winerror.h) sous la forme d'un HRESULT.
        _updates.SearchError = Marshal.GetExceptionForHR(unchecked((int)0x80070422));
        _events.Add("System", "Microsoft-Windows-Kernel-Power", 41, At(9, 21, 9).DateTime, new Dictionary<string, string> { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "0" }, level: 1);
    }

    /// <summary>
    /// Ce que Windows refuse, ou cache, à un programme sans droits administrateur. La liste des fonctionnalités facultatives n'en est pas :
    /// Windows la donne à tout programme (135 lignes, relevé sans droits le 23/12/2026).
    /// </summary>
    private void WithoutRights()
    {
        MausAccessDeniedException refused = new("refusé");
        Cim
            .Throw(BackupModule.RestorePointsQuery, refused, CimScopes.SystemRestore)
            .Throw(HardwareHealthModule.ReliabilityQuery, refused, CimScopes.Storage)
            .Answer(RiskyChangesAuditModule.DefenderPreferenceQuery, CimScopes.Defender, Row(
                ("ExclusionPath", Hidden), ("ExclusionExtension", Hidden), ("ExclusionProcess", Hidden)));
        _base.SetUpdateTasks();
        _events.Deny(StartupAppsModule.PerformanceLog);
    }

    private static readonly string[] Hidden = ["N/A: Must be an administrator to view exclusions"];

    /// <summary>L'audit complet de ce PC, dans l'ordre des modules, puis les corrections et l'accueil que MAUS en tirerait.</summary>
    /// <param name="extra">Un module de plus, pour les essais de cette classe.</param>
    /// <exception cref="InvalidOperationException">
    /// Un module s'est arrêté, ou a posé une question sans réponse prévue, pendant l'audit ou en préparant ses corrections.
    /// </exception>
    public async Task<PcAudit> AuditAsync(IFixableModule? extra = null)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = Texts.Culture;
        try
        {
            return await ReadAsync(extra);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    private async Task<PcAudit> ReadAsync(IFixableModule? extra)
    {
        foreach (var (name, start) in _base.Services)
        {
            Registry.Set(Hklm, @"SYSTEM\CurrentControlSet\Services\" + name, "Start", start);
        }

        Cim.Answer(StartupAppsModule.ServicesQuery, AutomaticServices());

        var hardware = HardwareProfileBuilder.Build(Cim, Registry);
        var context = TestContext.Create(
            Registry, Cim, _base.Commands, _parameters, hardware,
            new WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 9550), _elevated, At(9, 24), _events, _base.Packages, _base.Files);
        var modules = new ModuleReaders
        {
            Signatures = _base.Signatures,
            Proxy = _base.Proxy,
            Startup = new FakeStartupEnvironment(),
            StartupMode = new FakeStartupMode(2),
            ImageHealth = new FakeImageHealth(_imageHealth),
            Updates = _updates,
            Lifecycle = Lifecycle,
            Power = _power,
            Firmware = new Firmware2023(_elevated),
            Scheduling = new GpuDriverModuleTests.FakeScheduling(new GpuSchedulingInfo(0x10DE, 0x2786, Supported: true, Enabled: true)),
            Drivers = Drivers,
            Memory = new GpuDriverModuleTests.FakeMemory(16L * Gigabyte),
            Nvme = new HealthyNvme(),
            Displays = new OneDisplay(),
            CpuId = new FakeCpuId(),
            Nvml = new FakeNvml(new NvidiaGpuState { Name = GpuName, TemperatureC = 41, SlowdownTemperatureC = 90, ShutdownTemperatureC = 95, PowerWatts = 32, PowerLimitWatts = 200, DefaultPowerLimitWatts = 200, MaxPowerLimitWatts = 215 }),
            Wifi = new NoWifi(),
        }.CreateModules();
        var engine = new AuditEngine(extra is null ? modules : [.. modules, extra]);
        var results = await engine.RunAsync(context, maxParallelism: 1);

        // Comme dans l'application, la liste de winget vient toujours de la fenêtre, qui n'a pas les droits (OnDemandMausEngine).
        var software = await new AuditEngine(modules.OfType<SoftwareUpdatesModule>()).RunAsync(context with { IsElevated = false }, maxParallelism: 1);
        results = [.. results.Select(r => software.FirstOrDefault(s => s.ModuleId == r.ModuleId) ?? r)];
        var plan = FixEngine.Plan(engine, results, context);
        RequireAnswers(results, PlanFailures(engine, results, context));

        // L'accueil comme MainViewModel.ShowSimpleResults le demande : estimé sans droits, sans correction sur un PC géré.
        var managed = hardware.IsManaged || hardware.ManagementUnknown;
        var home = SimpleVerdict.From(results, _elevated ? plan : null, fixesBlocked: managed);
        return new PcAudit(results, plan, home, managed ? "PC géré" : _elevated ? null : "droits administrateur à demander", context.Now);
    }

    /// <summary>
    /// Les modules arrêtés en préparant leurs corrections. <see cref="FixEngine.Plan"/> passe au module suivant sans rien dire, comme il le
    /// doit : ici, leurs corrections manqueraient au relevé sans raison. Chaque plan est donc redemandé, en lecture seule lui aussi.
    /// </summary>
    private static List<string> PlanFailures(AuditEngine engine, IReadOnlyList<ModuleResult> results, AuditContext context)
    {
        var failures = new List<string>();
        foreach (var module in engine.Modules.OfType<IFixableModule>())
        {
            if (results.FirstOrDefault(r => r.ModuleId == module.Id) is { Error: null } result
                && Record.Exception(() => module.Plan(context, result.Findings)) is { } failure)
            {
                failures.Add($"{module.Id} s'est arrêté en préparant ses corrections : {failure.Message}");
            }
        }

        return failures;
    }

    /// <summary>Un oubli de ce PC ne doit pas passer pour une réponse de Windows : le relevé serait faux sans que rien ne le dise.</summary>
    private void RequireAnswers(IReadOnlyList<ModuleResult> results, IReadOnlyList<string> planFailures)
    {
        List<string> missing =
        [
            .. results.Where(r => r.Error is not null).Select(r => $"{r.ModuleId} s'est arrêté : {r.Error}"),
            .. planFailures,
            .. Cim.Unanswered.Select(q => "WMI : " + q),
            .. _base.Commands.Unanswered.Select(c => "commande : " + c),
            .. _parameters.Unanswered.Select(p => string.Create(CultureInfo.InvariantCulture, $"paramètre de l'interface : 0x{p:X4}")),
            .. _base.Files.Unanswered.Select(d => "place du lecteur : " + d),
        ];
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                "Le PC inventé n'a pas de réponse à ces questions. Ajouter la réponse d'un vrai Windows dans tests/Maus.Core.Tests/Simple/PcImaginaire.cs :\n" + string.Join('\n', missing.Distinct()));
        }
    }

    /// <summary>Certificats de démarrage de 2023 en place ; Windows réserve cette lecture aux administrateurs.</summary>
    private sealed class Firmware2023(bool elevated) : IFirmwareVariableReader
    {
        public byte[]? Read(string name, string vendorGuid) => elevated ? Encoding.ASCII.GetBytes("Windows UEFI CA 2023") : throw new MausAccessDeniedException("refusé");
    }

    private sealed class HealthyNvme : INvmeHealthReader
    {
        public NvmeHealthLog? Read(int diskNumber) => new(0, 38, 100, 10, 3, 20_000_000, 1200, 0);
    }

    private sealed class OneDisplay : IDisplayConfigReader
    {
        public IReadOnlyList<DisplayPath>? ReadActivePaths() =>
        [
            new DisplayPath
            {
                MonitorName = "Écran Exemple 27",
                SourceName = @"\\.\DISPLAY1",
                AdapterDevicePath = @"\\?\PCI#VEN_10DE&DEV_2786&SUBSYS_00000000&REV_A1#4&1&0&0008#{5b45201d-f2f2-4f3b-85bb-30ff1f953599}",
                AdapterName = GpuName,
                Output = OutputTechnology.DisplayPortExternal,
                Width = 2560,
                Height = 1440,
                RefreshHz = 165,
                NativeWidth = 2560,
                NativeHeight = 1440,
                Modes = [new DisplayMode(1920, 1080, 60), new DisplayMode(2560, 1440, 60), new DisplayMode(2560, 1440, 165)],
                Color = new AdvancedColorInfo(false, false, ColorEncoding.Rgb, 8),
            },
        ];
    }

    private sealed class NoWifi : IWifiSource
    {
        public WifiReading Read() => WifiReading.None;
    }
}
