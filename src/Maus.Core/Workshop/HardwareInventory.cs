using Maus.Core.Hardware;
using Maus.Core.Modules.M10Memory;
using Maus.Core.Modules.M11Health;
using Maus.Core.Platform;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

public sealed record CpuIdentity(
    string Name,
    string Vendor,
    string? Signature,
    int Cores,
    int Threads,
    int BaseClockMhz,
    int? L2CacheKb,
    int? L3CacheKb,
    string? Socket,
    IReadOnlyList<string> InstructionSets,
    bool VirtualizationCapable,
    bool Hybrid,
    bool RunningInVirtualMachine);

public sealed record BoardIdentity(string? Manufacturer, string? Product, string? BiosVendor, string? BiosVersion, DateTime? BiosDate);

/// <summary>Une barrette de RAM, telle que la décrit le SMBIOS (tensions en millivolts).</summary>
/// <param name="FormFactor">Format déclaré par le BIOS : « DIMM » ou « SO-DIMM » ; <c>null</c> s'il n'est pas lu (0.8.8).</param>
/// <param name="Ranks">Nombre de rangs déclaré par le BIOS ; <c>null</c> s'il n'est pas lu (0.8.8).</param>
/// <param name="Type">
/// Type déclaré par le BIOS (« DDR5 », « LPDDR5 »…) ; <c>null</c> s'il n'est pas lu. Il sert à l'affichage : <paramref name="Generation"/>
/// reste vide pour une LPDDR, à qui les seuils de tension des barrettes DDR ne s'appliquent pas.
/// </param>
/// <param name="SlotLabel">
/// Nom de l'emplacement à afficher, avec son banc (« P0 CHANNEL A / DIMM 1 ») quand la carte mère nomme plusieurs emplacements pareil ;
/// <c>null</c> sinon. <paramref name="Slot"/> garde le nom seul, écrit dans le « Constaté » du module 16.
/// </param>
public sealed record MemoryModuleInfo(
    string Slot,
    long CapacityBytes,
    int? RatedSpeedMts,
    int? ConfiguredSpeedMts,
    string? Manufacturer,
    string? PartNumber,
    int? Generation,
    int? ConfiguredMillivolts,
    int? MinMillivolts,
    int? MaxMillivolts,
    string? FormFactor = null,
    int? Ranks = null,
    string? Type = null,
    string? SlotLabel = null)
{
    /// <summary>Emplacement à afficher : <see cref="SlotLabel"/> s'il existe, sinon <see cref="Slot"/>.</summary>
    public string SlotText => SlotLabel ?? Slot;

    /// <summary>Type à afficher : celui du BIOS, sinon la génération que donne la référence ; <c>null</c> si aucun n'est lu.</summary>
    public string? TypeText => Type ?? (Generation is { } generation ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"DDR{generation}") : null);
}

/// <param name="BiosString">Description du BIOS de la carte inscrite par son pilote (<c>HardwareInformation.BiosString</c>) ; <c>null</c> si absente (0.8.8).</param>
public sealed record GpuIdentity(GpuInfo Info, long? MemoryBytes, NvidiaGpuState? Nvidia, string? BiosString = null);

/// <param name="ComesAndGoes">Se branche et se débranche (USB, carte SD, disque virtuel) : ce n'est pas une pièce du PC.</param>
/// <param name="WearFromWindows">L'usure vient des compteurs de Windows, où certains SSD comptent à l'envers, et non du journal de santé du disque.</param>
public sealed record DiskIdentity(string Model, string? Bus, string? Media, long? SizeBytes, string? Firmware, int? TemperatureC, int? WearPercent, long? PowerOnHours, bool ComesAndGoes = false,
    bool WearFromWindows = false)
{
    /// <summary>L'usure à afficher ; <c>null</c> si elle n'est pas lue. Haute ou basse, celle que donne Windows garde sa réserve.</summary>
    public string? WearText => WearPercent is not { } wear ? null
        : WearFromWindows ? T("{0} % selon Windows (certains SSD comptent à l'envers)", wear)
        : T("{0} %", wear);
}

public sealed record BatteryIdentity(string? Name, string? Manufacturer, int? DesignCapacityMwh, int? FullChargeCapacityMwh, int? VoltageMv, int? CycleCount = null)
{
    /// <summary>Capacité restante par rapport à la capacité d'origine (usure) ; <c>null</c> si l'une des deux n'est pas lue, donc aussi si elle vaut 0.</summary>
    public int? HealthPercent => DesignCapacityMwh is > 0 && FullChargeCapacityMwh is > 0 and var full
        ? (int)Math.Round(100.0 * full / DesignCapacityMwh.Value)
        : null;
}

/// <summary>Fiche d'identité du PC, lue sans pilote et sans rien modifier.</summary>
public sealed record HardwareInventory(
    CpuIdentity Cpu,
    BoardIdentity Board,
    IReadOnlyList<MemoryModuleInfo> Memory,
    IReadOnlyList<GpuIdentity> Gpus,
    IReadOnlyList<DiskIdentity> Disks,
    IReadOnlyList<BatteryIdentity> Batteries);

public static class HardwareInventoryReader
{
    internal const string ProcessorQuery = "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize, SocketDesignation FROM Win32_Processor";
    internal const string BoardQuery = "SELECT Manufacturer, Product FROM Win32_BaseBoard";
    internal const string BiosQuery = "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS";
    internal const string MemoryQuery =
        "SELECT BankLabel, DeviceLocator, Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber, SMBIOSMemoryType, ConfiguredVoltage, MinVoltage, MaxVoltage, FormFactor, Attributes FROM Win32_PhysicalMemory";
    internal const string DiskQuery = "SELECT DeviceId, ObjectId, FriendlyName, MediaType, BusType, Size, FirmwareVersion FROM MSFT_PhysicalDisk";
    internal const string ReliabilityQuery = "SELECT DeviceId, Temperature, TemperatureMax, Wear, PowerOnHours FROM MSFT_StorageReliabilityCounter";
    internal const string BatteryStaticQuery = "SELECT InstanceName, DeviceName, ManufactureName, DesignedCapacity FROM BatteryStaticData";
    internal const string BatteryFullQuery = "SELECT InstanceName, FullChargedCapacity FROM BatteryFullChargedCapacity";
    internal const string BatteryStatusQuery = "SELECT InstanceName, Voltage FROM BatteryStatus";
    internal const string BatteryCycleQuery = "SELECT InstanceName, CycleCount FROM BatteryCycleCount";
    internal const string DisplayClassGuid = "{4d36e968-e325-11ce-bfc1-08002be10318}";
    internal const string DisplayClassKey = @"SYSTEM\CurrentControlSet\Control\Class\" + DisplayClassGuid;
    internal const string EnumKey = @"SYSTEM\CurrentControlSet\Enum";

    /// <summary>Codes fabricant JEDEC (JEP106) que le SMBIOS donne parfois à la place du nom.</summary>
    private static readonly Dictionary<string, string> JedecVendors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["80CE"] = "Samsung",
        ["80AD"] = "SK hynix",
        ["802C"] = "Micron",
        ["0198"] = "Kingston",
        ["029E"] = "Corsair",
        ["04CD"] = "G.Skill",
        ["859B"] = "Crucial",
        ["04CB"] = "ADATA",
        ["04EF"] = "TeamGroup",
    };

    public static HardwareInventory Read(AuditContext context, ICpuIdSource cpuId, INvmlSource nvml)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(nvml);
        return new(
        ReadCpu(context.Cim, cpuId),
        ReadBoard(context.Cim),
        ReadMemory(context.Cim),
        ReadGpus(context, nvml),
        ReadDisks(context.Cim),
        ReadBatteries(context.Cim));
    }

    internal static CpuIdentity ReadCpu(ICimReader cim, ICpuIdSource cpuId)
    {
        var row = cim.QueryOrEmpty(ProcessorQuery).FirstOrNull();
        var id = Safe(() => CpuIdParser.Read(cpuId));
        var name = id?.Brand ?? row?.GetString("Name")?.Trim() ?? Localization.Texts.T("Processeur inconnu");
        return new CpuIdentity(
            name,
            id?.Vendor ?? row?.GetString("Manufacturer") ?? "?",
            id?.Signature,
            (int)(row?.GetInt64("NumberOfCores") ?? 0),
            (int)(row?.GetInt64("NumberOfLogicalProcessors") ?? 0),
            (int)(row?.GetInt64("MaxClockSpeed") ?? 0),
            (int?)row?.GetInt64("L2CacheSize"),
            (int?)row?.GetInt64("L3CacheSize"),
            row?.GetString("SocketDesignation"),
            id?.InstructionSets ?? [],
            id?.VirtualizationCapable ?? false,
            id?.Hybrid ?? false,
            id?.RunningInVirtualMachine ?? false);
    }

    internal static BoardIdentity ReadBoard(ICimReader cim)
    {
        var board = cim.QueryOrEmpty(BoardQuery).FirstOrNull();
        var bios = cim.QueryOrEmpty(BiosQuery).FirstOrNull();
        return new BoardIdentity(
            Clean(board?.GetString("Manufacturer")),
            Clean(board?.GetString("Product")),
            Clean(bios?.GetString("Manufacturer")),
            Clean(bios?.GetString("SMBIOSBIOSVersion")),
            bios?.GetDay("ReleaseDate"));
    }

    internal static IReadOnlyList<MemoryModuleInfo> ReadMemory(ICimReader cim)
    {
        var rows = cim.QueryOrEmpty(MemoryQuery);
        var repeated = Memory.WindowsMemoryConfiguration.RepeatedSlots(rows);
        return rows.Select(row =>
        {
            var part = Clean(row.GetString("PartNumber"));
            var decoded = MemoryPartDecoder.Decode(part);
            var generation = Modules.M10Memory.MemorySpeeds.Generation(row.GetInt64("SMBIOSMemoryType")) ?? decoded?.Generation;
            var speeds = Modules.M10Memory.MemorySpeeds.FromRow(row, generation);
            var slot = Clean(row.GetString("DeviceLocator")) ?? Clean(row.GetString("BankLabel")) ?? "?";
            return new MemoryModuleInfo(
                slot,
                row.GetInt64("Capacity") ?? 0,
                speeds.Rated ?? decoded?.RatedSpeed,
                speeds.Configured,
                VendorName(row.GetString("Manufacturer")) ?? decoded?.Brand,
                part,
                generation,
                Millivolts(row.GetInt64("ConfiguredVoltage")),
                Millivolts(row.GetInt64("MinVoltage")),
                Millivolts(row.GetInt64("MaxVoltage")),
                ModuleFormFactor(row.GetInt64("FormFactor")),
                Ranks(row.GetInt64("Attributes")),
                Modules.M10Memory.MemorySpeeds.TypeName(row.GetInt64("SMBIOSMemoryType")),
                Memory.WindowsMemoryConfiguration.SlotName(row, repeated) is var label && label != slot ? label : null);
        }).ToList();
    }

    /// <summary>
    /// Format de la barrette d'après Win32_PhysicalMemory.FormFactor (Microsoft Learn : 8 = DIMM, 12 = SODIMM). Windows ne
    /// distingue pas UDIMM, RDIMM ou CUDIMM : seule la puce SPD le dit. Toute autre valeur reste non lue.
    /// </summary>
    internal static string? ModuleFormFactor(long? value) => value switch
    {
        8 => "DIMM",
        12 => "SO-DIMM",
        _ => null,
    };

    /// <summary>
    /// Rangs d'après Win32_PhysicalMemory.Attributes (Microsoft Learn : « SMBIOS Type 17 Attributes. Represents the RANK ») :
    /// bits 3 à 0 du champ Attributes de la structure 17 du SMBIOS (DMTF DSP0134), 0 = inconnu.
    /// </summary>
    internal static int? Ranks(long? attributes) => attributes is { } value && (value & 0x0F) is > 0 and var ranks ? (int)ranks : null;

    internal static IReadOnlyList<GpuIdentity> ReadGpus(AuditContext context, INvmlSource nvml)
    {
        var left = (Safe(nvml.Read) ?? []).ToList();
        NvidiaGpuState? Take(Func<NvidiaGpuState, bool> match)
        {
            var found = left.FirstOrDefault(match);
            if (found is not null)
            {
                left.Remove(found);
            }

            return found;
        }

        // Le nom entier d'abord : « RTX 3080 Ti » contient « RTX 3080 ». Une mesure qui porte le nom entier d'une autre carte lui est gardée.
        bool HasItsCard(NvidiaGpuState state) =>
            context.Hardware.Gpus.Any(g => g.Vendor == HardwareVendor.Nvidia && Reporting.ShareCard.SamePart(state.Name, g.Name));

        return context.Hardware.Gpus.Select(gpu =>
        {
            NvidiaGpuState? state = null;
            if (gpu.Vendor == HardwareVendor.Nvidia)
            {
                state = Take(n => Reporting.ShareCard.SamePart(n.Name, gpu.Name))
                    ?? Take(n => !HasItsCard(n) && NamesMatch(n.Name, gpu.Name))
                    ?? Take(n => !HasItsCard(n));
            }

            return new GpuIdentity(gpu, state?.MemoryTotalBytes ?? ReadVideoMemory(context.Registry, gpu.PnpDeviceId), state, ReadVideoBios(context.Registry, gpu.PnpDeviceId));
        }).ToList();
    }

    /// <summary>
    /// Description du BIOS de la carte que son pilote inscrit dans sa clé (<c>HardwareInformation.BiosString</c> : « Null-terminated
    /// string that contains information about the BIOS », Microsoft Learn, « Registering Hardware Information »). Lisible sans
    /// droits ; une chaîne vide ou illisible reste non lue.
    /// </summary>
    internal static string? ReadVideoBios(IRegistryReader registry, string pnpDeviceId)
    {
        try
        {
            return DisplayKeyOf(registry, pnpDeviceId) is { } path
                ? BiosText(registry.GetValue(RegistryHive.LocalMachine, path, "HardwareInformation.BiosString"))
                : null;
        }
        catch (MausAccessDeniedException)
        {
            return null;
        }
    }

    /// <summary>Texte du BIOS : chaîne, liste de chaînes ou octets UTF-16 (forme habituelle de ces valeurs), sans caractère de contrôle.</summary>
    internal static string? BiosText(object? value)
    {
        var text = value switch
        {
            string s => s,
            string[] lines => lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)),
            byte[] { Length: >= 2 } raw => System.Text.Encoding.Unicode.GetString(raw, 0, raw.Length & ~1),
            _ => null,
        };
        if (text is null)
        {
            return null;
        }

        var end = text.IndexOf('\0', StringComparison.Ordinal);
        text = (end >= 0 ? text[..end] : text).Trim();
        return text.Length is > 0 and <= 128 && !text.Any(char.IsControl) ? text : null;
    }

    /// <summary>
    /// Clé du pilote de la carte dans la classe d'affichage, ou <c>null</c>. Windows la désigne lui-même : valeur <c>Driver</c> de
    /// la carte sous <c>Enum</c> (« {classe}\0002 »). Sans elle, la clé dont <c>MatchingDeviceId</c> commence l'identifiant de la carte.
    /// </summary>
    private static string? DisplayKeyOf(IRegistryReader registry, string pnpDeviceId)
    {
        if (DriverKeyOf(registry, pnpDeviceId) is { } direct)
        {
            return direct;
        }

        foreach (var sub in registry.GetSubKeyNames(RegistryHive.LocalMachine, DisplayClassKey).Where(k => k.Length == 4 && k.All(char.IsAsciiDigit)))
        {
            var path = $@"{DisplayClassKey}\{sub}";
            var matching = registry.GetString(RegistryHive.LocalMachine, path, "MatchingDeviceId");
            if (matching is not null && pnpDeviceId.StartsWith(matching, StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>Clé que désigne la valeur <c>Driver</c> de la carte, seulement si elle a la forme attendue (classe d'affichage, quatre chiffres).</summary>
    private static string? DriverKeyOf(IRegistryReader registry, string pnpDeviceId)
    {
        const string prefix = DisplayClassGuid + @"\";
        try
        {
            return registry.GetString(RegistryHive.LocalMachine, $@"{EnumKey}\{pnpDeviceId}", "Driver") is { } driver
                && driver.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && driver[prefix.Length..] is { Length: 4 } number
                && number.All(char.IsAsciiDigit)
                ? $@"{DisplayClassKey}\{number}"
                : null;
        }
        catch (MausAccessDeniedException)
        {
            return null;
        }
    }

    private static NvmeHealthLog? ReadNvme(INvmeHealthReader nvme, string? deviceId)
    {
        if (!int.TryParse(deviceId, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        try
        {
            return nvme.Read(number);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Mémoire vidéo annoncée par le pilote dans sa clé (<see cref="DisplayKeyOf"/>).</summary>
    internal static long? ReadVideoMemory(IRegistryReader registry, string pnpDeviceId)
    {
        try
        {
            if (DisplayKeyOf(registry, pnpDeviceId) is not { } path)
            {
                return null;
            }

            return registry.GetValue(RegistryHive.LocalMachine, path, "HardwareInformation.qwMemorySize") switch
            {
                long bytes when bytes > 0 => bytes,
                int bytes when bytes > 0 => bytes,
                _ => registry.GetValue(RegistryHive.LocalMachine, path, "HardwareInformation.MemorySize") switch
                {
                    int bytes when bytes != 0 => (uint)bytes,
                    byte[] { Length: >= 4 } raw => BitConverter.ToUInt32(raw, 0),
                    _ => null,
                },
            };
        }
        catch (MausAccessDeniedException)
        {
            return null;
        }
    }

    internal static IReadOnlyList<DiskIdentity> ReadDisks(ICimReader cim, INvmeHealthReader? nvme = null)
    {
        nvme ??= new WindowsNvmeHealthReader();

        // Un SSD NVMe a son journal de santé, plus complet : les compteurs de Windows ne sont demandés qu'aux autres disques.
        var disks = cim.QueryOrEmpty(DiskQuery, CimScopes.Storage)
            .Select(row => (Row: row, Id: row.GetString("DeviceId") ?? string.Empty, Log: row.GetInt64("BusType") == 17 ? ReadNvme(nvme, row.GetString("DeviceId")) : null))
            .ToList();
        var counters = ReadCounters(cim, disks.Where(d => d.Log is null).Select(d => (d.Id, d.Row.GetString("ObjectId"))));
        return disks.Select(disk =>
        {
            var (row, id, log) = disk;
            var health = log is null && counters.TryGetValue(id, out var counted)
                ? DiskCounters.From(counted, hdd: row.GetInt64("MediaType") == 3, nvme: row.GetInt64("BusType") == 17)
                : null;
            return new DiskIdentity(
                Clean(row.GetString("FriendlyName")) ?? "?",
                row.GetInt64("BusType") switch
                {
                    17 => "NVMe",
                    11 => "SATA",
                    7 => "USB",
                    8 => "RAID",
                    _ => null,
                },
                row.GetInt64("MediaType") switch
                {
                    4 => "SSD",
                    3 => "HDD",
                    _ => null,
                },
                row.GetInt64("Size"),
                Clean(row.GetString("FirmwareVersion")),
                (int?)health?.Temperature ?? log?.TemperatureCelsius,
                (int?)health?.WearPercent ?? log?.PercentageUsed,
                health?.PowerOnHours ?? (long?)log?.PowerOnHours,
                row.GetInt64("BusType") is 4 or 7 or 12 or 13 or 14 or 15,
                WearFromWindows: health?.WearPercent is not null);
        }).ToList();
    }

    /// <summary>Sans droits administrateur, Windows refuse : aucun compteur, et aucun disque n'est demandé.</summary>
    private static Dictionary<string, CimRow> ReadCounters(ICimReader cim, IEnumerable<(string DeviceId, string? ObjectId)> disks)
    {
        try
        {
            return DiskCounters.Read(cim, ReliabilityQuery, disks);
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            return [];
        }
    }

    internal static IReadOnlyList<BatteryIdentity> ReadBatteries(ICimReader cim)
    {
        var full = cim.QueryOrEmpty(BatteryFullQuery, CimScopes.Wmi).ToDictionary(r => r.GetString("InstanceName") ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        var status = cim.QueryOrEmpty(BatteryStatusQuery, CimScopes.Wmi).ToDictionary(r => r.GetString("InstanceName") ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        var cycles = cim.QueryOrEmpty(BatteryCycleQuery, CimScopes.Wmi).ToDictionary(r => r.GetString("InstanceName") ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        return cim.QueryOrEmpty(BatteryStaticQuery, CimScopes.Wmi).Select(row =>
        {
            var name = row.GetString("InstanceName") ?? string.Empty;
            full.TryGetValue(name, out var capacity);
            status.TryGetValue(name, out var state);
            cycles.TryGetValue(name, out var cycle);
            return new BatteryIdentity(
                Clean(row.GetString("DeviceName")),
                Clean(row.GetString("ManufactureName")),
                Capacity(row.GetInt64("DesignedCapacity")),
                Capacity(capacity?.GetInt64("FullChargedCapacity")),
                (int?)state?.GetInt64("Voltage"),
                cycle?.GetInt64("CycleCount") is > 0 and var count ? (int)count : null);
        }).ToList();
    }

    /// <summary>Une batterie que Windows décrit a une capacité : 0, ou un nombre hors limites, veut dire « non lue ».</summary>
    private static int? Capacity(long? milliwattHours) => milliwattHours is > 0 and <= int.MaxValue ? (int)milliwattHours : null;

    /// <summary>Nom du fabricant : tel quel, ou traduit depuis un code JEDEC hexadécimal (« 80CE… » = Samsung).</summary>
    internal static string? VendorName(string? manufacturer)
    {
        var value = Clean(manufacturer);
        if (value is null)
        {
            return null;
        }

        if (value.Length >= 4 && value.All(char.IsAsciiHexDigit))
        {
            return JedecVendors.TryGetValue(value[..4], out var known) ? known : null;
        }

        return value.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ? null : value;
    }

    private static int? Millivolts(long? value) => value is > 0 and < 5000 ? (int)value : null;

    private static bool NamesMatch(string nvml, string wmi) =>
        wmi.Contains(nvml.Replace("NVIDIA ", string.Empty, StringComparison.OrdinalIgnoreCase), StringComparison.OrdinalIgnoreCase);

    private static string? Clean(string? value) => Hardware.HardwareText.Clean(value);

    private static T? Safe<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or PlatformNotSupportedException)
        {
            return null;
        }
    }
}
