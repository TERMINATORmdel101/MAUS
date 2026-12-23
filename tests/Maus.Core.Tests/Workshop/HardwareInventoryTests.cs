using System.Text;
using Maus.Core.Hardware;
using Maus.Core.Modules.M11Health;
using Maus.Core.Platform;
using Maus.Core.Workshop;
using Microsoft.Win32;

namespace Maus.Core.Tests.Workshop;

/// <summary>CPUID simulé : un Core i7 de 13e génération (hybride, AVX2, SHA, VT-x).</summary>
internal sealed class FakeCpuId : ICpuIdSource
{
    private readonly Dictionary<(uint, uint), CpuIdRegisters> _leaves = [];

    public FakeCpuId()
    {
        _leaves[(0, 0)] = new CpuIdRegisters(0x20, Word("Genu"), Word("ntel"), Word("ineI"));
        _leaves[(1, 0)] = new CpuIdRegisters(0x000B0671, 0, (1u << 0) | (1u << 5) | (1u << 9) | (1u << 12) | (1u << 19) | (1u << 20) | (1u << 25) | (1u << 28), 1u << 26);
        _leaves[(7, 0)] = new CpuIdRegisters(0, (1u << 5) | (1u << 8) | (1u << 29), 0, 1u << 15);
        _leaves[(0x8000_0000, 0)] = new CpuIdRegisters(0x8000_0008, 0, 0, 0);
        var brand = Encoding.ASCII.GetBytes("13th Gen Intel(R) Core(TM) i7-13700K".PadRight(48, '\0'));
        for (uint i = 0; i < 3; i++)
        {
            var offset = (int)i * 16;
            _leaves[(0x8000_0002 + i, 0)] = new CpuIdRegisters(
                BitConverter.ToUInt32(brand, offset), BitConverter.ToUInt32(brand, offset + 4),
                BitConverter.ToUInt32(brand, offset + 8), BitConverter.ToUInt32(brand, offset + 12));
        }
    }

    public bool IsSupported { get; init; } = true;

    public CpuIdRegisters Query(uint leaf, uint subleaf = 0) => _leaves.GetValueOrDefault((leaf, subleaf));

    private static uint Word(string text) => BitConverter.ToUInt32(Encoding.ASCII.GetBytes(text), 0);
}

internal sealed class FakeNvml(params NvidiaGpuState[] gpus) : INvmlSource
{
    public IReadOnlyList<NvidiaGpuState>? Read() => gpus.Length == 0 ? null : gpus;
}

public class HardwareInventoryTests
{
    [Fact]
    public void Cpuid_is_decoded_into_vendor_brand_signature_and_instruction_sets()
    {
        var info = CpuIdParser.Read(new FakeCpuId())!;

        Assert.True(info.IsIntel);
        Assert.Equal("13th Gen Intel(R) Core(TM) i7-13700K", info.Brand);
        Assert.Equal(6, info.Family);
        Assert.Equal(0xB7, info.Model);
        Assert.Equal("6-B7-1", info.Signature);
        Assert.Contains("AVX2", info.InstructionSets);
        Assert.Contains("SHA", info.InstructionSets);
        Assert.DoesNotContain("AVX-512", info.InstructionSets);
        Assert.True(info.Hybrid);
        Assert.True(info.VirtualizationCapable);
        Assert.False(info.RunningInVirtualMachine);
        Assert.Null(CpuIdParser.Read(new FakeCpuId { IsSupported = false }));
    }

    [Fact]
    public void Memory_modules_give_voltages_and_vendor_names()
    {
        var cim = new FakeCim().Answer(HardwareInventoryReader.MemoryQuery,
            new Dictionary<string, object?>
            {
                ["DeviceLocator"] = "DIMM_A2", ["Capacity"] = 17179869184L, ["Speed"] = 6000u, ["ConfiguredClockSpeed"] = 6000u,
                ["Manufacturer"] = "04CD", ["PartNumber"] = "F5-6000J3038F16G   ", ["SMBIOSMemoryType"] = 34u,
                ["ConfiguredVoltage"] = 1350u, ["MinVoltage"] = 1100u, ["MaxVoltage"] = 1350u,
            },
            new Dictionary<string, object?> { ["DeviceLocator"] = "DIMM_B2", ["Capacity"] = 8589934592L, ["Manufacturer"] = "Unknown", ["SMBIOSMemoryType"] = 26u, ["ConfiguredVoltage"] = 0u });

        var memory = HardwareInventoryReader.ReadMemory(cim);

        Assert.Equal("G.Skill", memory[0].Manufacturer);
        Assert.Equal("F5-6000J3038F16G", memory[0].PartNumber);
        Assert.Equal(5, memory[0].Generation);
        Assert.Equal(1350, memory[0].ConfiguredMillivolts);
        Assert.Equal(4, memory[1].Generation);
        Assert.Null(memory[1].ConfiguredMillivolts);
        Assert.Null(memory[1].Manufacturer);
    }

    [Fact]
    public void Modules_with_the_same_slot_name_are_told_apart_by_their_bank()
    {
        var cim = new FakeCim().Answer(HardwareInventoryReader.MemoryQuery,
            new Dictionary<string, object?> { ["DeviceLocator"] = "DIMM 1", ["BankLabel"] = "P0 CHANNEL A", ["Capacity"] = 17179869184L },
            new Dictionary<string, object?> { ["DeviceLocator"] = "DIMM 1", ["BankLabel"] = "P0 CHANNEL B", ["Capacity"] = 17179869184L },
            new Dictionary<string, object?> { ["DeviceLocator"] = "DIMM 2", ["BankLabel"] = "P0 CHANNEL B", ["Capacity"] = 17179869184L },
            new Dictionary<string, object?> { ["BankLabel"] = "BANK 3", ["Capacity"] = 17179869184L });

        var memory = HardwareInventoryReader.ReadMemory(cim);

        Assert.Equal(["P0 CHANNEL A / DIMM 1", "P0 CHANNEL B / DIMM 1", "DIMM 2", "BANK 3"], memory.Select(m => m.SlotText));

        // Le nom seul ne change pas : il est écrit dans le « Constaté » de M16.memory-voltage.
        Assert.Equal(["DIMM 1", "DIMM 1", "DIMM 2", "BANK 3"], memory.Select(m => m.Slot));
    }

    [Fact]
    public void Memory_modules_give_the_format_and_ranks_declared_by_the_bios()
    {
        var cim = new FakeCim().Answer(HardwareInventoryReader.MemoryQuery,
            new Dictionary<string, object?> { ["DeviceLocator"] = "DIMM_A2", ["Capacity"] = 17179869184L, ["FormFactor"] = (ushort)8, ["Attributes"] = 2u },
            new Dictionary<string, object?> { ["DeviceLocator"] = "ChannelA", ["Capacity"] = 8589934592L, ["FormFactor"] = (ushort)12, ["Attributes"] = 0x11u },
            new Dictionary<string, object?> { ["DeviceLocator"] = "Soudée", ["Capacity"] = 8589934592L, ["FormFactor"] = (ushort)0, ["Attributes"] = 0u },
            new Dictionary<string, object?> { ["DeviceLocator"] = "Ancienne", ["Capacity"] = 4294967296L });

        var memory = HardwareInventoryReader.ReadMemory(cim);

        Assert.Equal(("DIMM", 2), (memory[0].FormFactor, memory[0].Ranks));
        Assert.Equal(("SO-DIMM", 1), (memory[1].FormFactor, memory[1].Ranks));

        // Valeur inconnue ou absente : non lue, jamais devinée.
        Assert.Null(memory[2].FormFactor);
        Assert.Null(memory[2].Ranks);
        Assert.Null(memory[3].FormFactor);
        Assert.Null(memory[3].Ranks);
        Assert.Contains("FormFactor", HardwareInventoryReader.MemoryQuery, StringComparison.Ordinal);
        Assert.Contains("Attributes", HardwareInventoryReader.MemoryQuery, StringComparison.Ordinal);
    }

    [Fact]
    public void The_graphics_bios_is_read_from_the_matching_display_driver_key()
    {
        const string amd = @"PCI\VEN_1002&DEV_73BF&SUBSYS_00000000&REV_C1\6&1&0&00000019";
        const string intel = @"PCI\VEN_8086&DEV_A780&SUBSYS_00000000";
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey + @"\0000", "MatchingDeviceId", @"pci\ven_10de&dev_2786")
            .Set(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey + @"\0000", "HardwareInformation.BiosString", "Version 95.4.1A.0.12")
            .Set(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey + @"\0001", "MatchingDeviceId", @"pci\ven_1002&dev_73bf")
            .Set(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey + @"\0001", "HardwareInformation.BiosString", Encoding.Unicode.GetBytes("113-D4120100-100\0\0"))
            .Set(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey + @"\0002", "MatchingDeviceId", @"pci\ven_8086&dev_a780");

        Assert.Equal("113-D4120100-100", HardwareInventoryReader.ReadVideoBios(registry, amd));
        Assert.Equal("Version 95.4.1A.0.12", HardwareInventoryReader.ReadVideoBios(registry, @"PCI\VEN_10DE&DEV_2786&SUBSYS_1"));
        Assert.Null(HardwareInventoryReader.ReadVideoBios(registry, intel));
        Assert.Null(HardwareInventoryReader.ReadVideoBios(registry, @"PCI\VEN_1234&DEV_0001"));
    }

    // Forme réelle des identifiants AMD : la clé du pilote ne porte pas la partie SUBSYS de la carte.
    private const string AmdCard = @"PCI\VEN_1002&DEV_13C0&SUBSYS_7E491462&REV_CA\4&1&0&0041";

    private static FakeRegistry AmdRegistry(string matchingDeviceId = @"PCI\VEN_1002&DEV_13C0&REV_CA") => new FakeRegistry()
        .Set(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey + @"\0002", "MatchingDeviceId", matchingDeviceId)
        .Set(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey + @"\0002", "HardwareInformation.qwMemorySize", 536870912L)
        .Set(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey + @"\0002", "HardwareInformation.BiosString", "102-RAPHAEL-008");

    private static FakeRegistry WithDriver(FakeRegistry registry, string driver) =>
        registry.Set(RegistryHive.LocalMachine, HardwareInventoryReader.EnumKey + @"\" + AmdCard, "Driver", driver);

    [Fact]
    public void The_driver_key_named_by_windows_gives_the_memory_and_bios_of_an_amd_card()
    {
        var registry = WithDriver(AmdRegistry(), HardwareInventoryReader.DisplayClassGuid.ToUpperInvariant() + @"\0002");

        Assert.Equal(536870912L, HardwareInventoryReader.ReadVideoMemory(registry, AmdCard));
        Assert.Equal("102-RAPHAEL-008", HardwareInventoryReader.ReadVideoBios(registry, AmdCard));
    }

    [Theory]
    [InlineData(HardwareInventoryReader.DisplayClassGuid + @"\2")]
    [InlineData(HardwareInventoryReader.DisplayClassGuid + @"\0002\Autre")]
    [InlineData(@"{4d36e972-e325-11ce-bfc1-08002be10318}\0002")]
    [InlineData("0002")]
    public void A_driver_value_of_another_form_is_never_followed(string driver)
    {
        Assert.Null(HardwareInventoryReader.ReadVideoMemory(WithDriver(AmdRegistry(), driver), AmdCard));
    }

    [Fact]
    public void Without_a_driver_value_only_a_matching_identifier_is_accepted()
    {
        var other = AmdRegistry(@"PCI\VEN_1002&DEV_13C0&REV_C1");
        Assert.Null(HardwareInventoryReader.ReadVideoMemory(other, AmdCard));
        Assert.Null(HardwareInventoryReader.ReadVideoBios(other, AmdCard));

        // Clé de la carte refusée : la recherche par identifiant prend le relais.
        var denied = AmdRegistry(@"PCI\VEN_1002&DEV_13C0&SUBSYS_7E491462&REV_CA").Deny(RegistryHive.LocalMachine, HardwareInventoryReader.EnumKey + @"\" + AmdCard);
        Assert.Equal(536870912L, HardwareInventoryReader.ReadVideoMemory(denied, AmdCard));
    }

    [Theory]
    [InlineData(35u, "LPDDR5", null)]
    [InlineData(34u, "DDR5", 5)]
    [InlineData(2u, null, null)]
    public void The_memory_type_is_named_without_giving_soldered_memory_a_ddr_generation(uint smbiosType, string? expected, int? generation)
    {
        var cim = new FakeCim().Answer(HardwareInventoryReader.MemoryQuery,
            new Dictionary<string, object?> { ["DeviceLocator"] = "Soudée", ["Capacity"] = 8589934592L, ["SMBIOSMemoryType"] = smbiosType });

        var module = HardwareInventoryReader.ReadMemory(cim).Single();

        Assert.Equal(expected, module.TypeText);
        Assert.Equal(generation, module.Generation);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("ligne\u0007cloche")]
    public void A_blank_or_odd_bios_text_stays_unread(string text)
    {
        Assert.Null(HardwareInventoryReader.BiosText(text));
        Assert.Null(HardwareInventoryReader.BiosText(new string('x', 129)));
        Assert.Null(HardwareInventoryReader.BiosText(42));
        Assert.Equal("ATOMBIOS 1.2", HardwareInventoryReader.BiosText(new[] { string.Empty, "ATOMBIOS 1.2" }));
    }

    [Fact]
    public void A_denied_display_key_leaves_the_bios_unread()
    {
        var registry = new FakeRegistry().Deny(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey);

        Assert.Null(HardwareInventoryReader.ReadVideoBios(registry, @"PCI\VEN_1002&DEV_73BF"));
    }

    [Fact]
    public void Video_memory_is_found_through_the_matching_display_driver_key()
    {
        const string pnp = @"PCI\VEN_1002&DEV_73BF&SUBSYS_00000000&REV_C1\6&1&0&00000019";
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey + @"\0000", "MatchingDeviceId", @"pci\ven_10de&dev_2786")
            .Set(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey + @"\0001", "MatchingDeviceId", @"pci\ven_1002&dev_73bf")
            .Set(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey + @"\0001", "HardwareInformation.qwMemorySize", 17163091968L)
            .Set(RegistryHive.LocalMachine, HardwareInventoryReader.DisplayClassKey + @"\Properties", "x", 1);

        Assert.Equal(17163091968L, HardwareInventoryReader.ReadVideoMemory(registry, pnp));
        Assert.Null(HardwareInventoryReader.ReadVideoMemory(registry, @"PCI\VEN_8086&DEV_3E92"));
    }

    [Fact]
    public void Nvidia_details_are_attached_to_the_matching_card()
    {
        var hardware = new HardwareProfile
        {
            FormFactor = FormFactor.Desktop,
            Gpus = [new GpuInfo("NVIDIA GeForce RTX 4070", HardwareVendor.Nvidia, "32.0.16.1714", null, @"PCI\VEN_10DE&DEV_2786", false)],
        };
        var context = TestContext.Create(hardware: hardware);
        var state = new NvidiaGpuState { Name = "NVIDIA GeForce RTX 4070", SlowdownTemperatureC = 90, MemoryTotalBytes = 12L << 30 };

        var gpus = HardwareInventoryReader.ReadGpus(context, new FakeNvml(state));

        Assert.Same(state, gpus.Single().Nvidia);
        Assert.Equal(12L << 30, gpus.Single().MemoryBytes);
    }

    /// <summary>Deux cartes dont un nom contient l'autre : chacune garde ses mesures, quel que soit l'ordre de Windows et du pilote.</summary>
    [Fact]
    public void Nvidia_details_follow_the_whole_name_of_the_card()
    {
        var ti = new NvidiaGpuState { Name = "NVIDIA GeForce RTX 3080 Ti", MemoryTotalBytes = 12L << 30 };
        var plain = new NvidiaGpuState { Name = "NVIDIA GeForce RTX 3080", MemoryTotalBytes = 10L << 30 };
        static GpuInfo Card(string name) => new(name, HardwareVendor.Nvidia, "32.0.16.1714", null, @"PCI\VEN_10DE", false);
        static long?[] Read(GpuInfo[] cards, params NvidiaGpuState[] states) =>
            HardwareInventoryReader.ReadGpus(TestContext.Create(hardware: new HardwareProfile { FormFactor = FormFactor.Desktop, Gpus = cards }), new FakeNvml(states)).Select(g => g.Nvidia?.MemoryTotalBytes >> 30).ToArray();

        GpuInfo[] both = [Card("NVIDIA GeForce RTX 3080 Ti"), Card("NVIDIA GeForce RTX 3080")];
        Assert.Equal<long?>([12, 10], Read(both, plain, ti));
        Assert.Equal<long?>([12, 10], Read(both, ti, plain));

        // Le pilote ne décrit qu'une des deux : ses mesures ne passent pas à l'autre.
        Assert.Equal<long?>([null, 10], Read(both, plain));

        // Nom écrit autrement par Windows : les anciens rapprochements restent.
        Assert.Equal<long?>([10], Read([Card("NVIDIA GeForce RTX 3080 (essai)")], plain));
        Assert.Equal<long?>([10], Read([Card("Carte d'essai")], plain));

        // Deux cartes identiques : une mesure chacune.
        Assert.Equal<long?>([10, 10], Read([Card("NVIDIA GeForce RTX 3080"), Card("NVIDIA GeForce RTX 3080")], plain, plain));
    }

    [Fact]
    public void Battery_health_compares_full_charge_to_design_capacity()
    {
        var cim = new FakeCim()
            .Answer(HardwareInventoryReader.BatteryStaticQuery, CimScopes.Wmi, new Dictionary<string, object?> { ["InstanceName"] = "B0", ["DeviceName"] = "5B10W13930", ["DesignedCapacity"] = 57000u })
            .Answer(HardwareInventoryReader.BatteryFullQuery, CimScopes.Wmi, new Dictionary<string, object?> { ["InstanceName"] = "B0", ["FullChargedCapacity"] = 45600u })
            .Answer(HardwareInventoryReader.BatteryStatusQuery, CimScopes.Wmi, new Dictionary<string, object?> { ["InstanceName"] = "B0", ["Voltage"] = 12400u });

        var battery = HardwareInventoryReader.ReadBatteries(cim).Single();

        Assert.Equal(80, battery.HealthPercent);
        Assert.Equal(12400, battery.VoltageMv);
    }

    /// <summary>Une capacité à 0, ou hors limites, n'est pas une batterie morte : elle n'est pas lue.</summary>
    [Theory]
    [InlineData(57000u, 0u, 57000, null)]
    [InlineData(0u, 45600u, null, 45600)]
    [InlineData(57000u, uint.MaxValue, 57000, null)]
    public void A_battery_capacity_of_zero_is_not_read(uint design, uint full, int? expectedDesign, int? expectedFull)
    {
        var cim = new FakeCim()
            .Answer(HardwareInventoryReader.BatteryStaticQuery, CimScopes.Wmi, new Dictionary<string, object?> { ["InstanceName"] = "B0", ["DesignedCapacity"] = design })
            .Answer(HardwareInventoryReader.BatteryFullQuery, CimScopes.Wmi, new Dictionary<string, object?> { ["InstanceName"] = "B0", ["FullChargedCapacity"] = full });

        var battery = HardwareInventoryReader.ReadBatteries(cim).Single();

        Assert.Equal((expectedDesign, expectedFull), (battery.DesignCapacityMwh, battery.FullChargeCapacityMwh));
        Assert.Null(battery.HealthPercent);
        Assert.Null(new BatteryIdentity(null, null, 57000, 0, null).HealthPercent);
    }

    /// <summary>Journal NVMe simulé (jamais le vrai disque de la machine de test) : compte les lectures, ou échoue.</summary>
    private sealed class FakeNvme(NvmeHealthLog? log = null, Exception? failure = null) : INvmeHealthReader
    {
        public List<int> Reads { get; } = [];

        public NvmeHealthLog? Read(int diskNumber)
        {
            Reads.Add(diskNumber);
            return failure is null ? log : throw failure;
        }
    }

    private static readonly NvmeHealthLog DiskLog = new(0, 41, 100, 10, 7, 20_000_000, 1234, 0);

    private static FakeCim DiskCim(uint bus = 17, string deviceId = "3", Dictionary<string, object?>? counters = null)
    {
        var cim = new FakeCim().Answer(HardwareInventoryReader.DiskQuery, CimScopes.Storage,
            new Dictionary<string, object?> { ["DeviceId"] = deviceId, ["FriendlyName"] = "Disque d'essai", ["BusType"] = bus, ["MediaType"] = 4u, ["Size"] = 1000L });
        return counters is null ? cim : cim.Answer(HardwareInventoryReader.ReliabilityQuery, CimScopes.Storage, counters);
    }

    [Fact]
    public void Counters_of_a_sata_disk_are_asked_from_the_disk()
    {
        // Mesuré le 23/12/2026 : la liste de tous les compteurs revient vide, même en administrateur.
        var cim = new FakeCim()
            .Answer(HardwareInventoryReader.DiskQuery, CimScopes.Storage,
                new Dictionary<string, object?> { ["DeviceId"] = "1", ["ObjectId"] = "disque", ["FriendlyName"] = "Disque d'essai", ["BusType"] = 11u, ["MediaType"] = 4u, ["Size"] = 1000L })
            .Answer(DiskCounters.Query("disque"), CimScopes.Storage, new Dictionary<string, object?> { ["DeviceId"] = "1", ["Temperature"] = 33u, ["Wear"] = 4u, ["PowerOnHours"] = 5200u });
        var nvme = new FakeNvme(DiskLog);

        var disk = HardwareInventoryReader.ReadDisks(cim, nvme).Single();

        Assert.Empty(nvme.Reads);
        Assert.Equal(33, disk.TemperatureC);
        Assert.Equal(4, disk.WearPercent);
        Assert.Equal(5200, disk.PowerOnHours);
    }

    [Fact]
    public void Empty_windows_counters_are_completed_by_the_nvme_log()
    {
        var nvme = new FakeNvme(DiskLog);

        var disk = HardwareInventoryReader.ReadDisks(DiskCim(), nvme).Single();

        Assert.Equal([3], nvme.Reads);
        Assert.Equal(41, disk.TemperatureC);
        Assert.Equal(7, disk.WearPercent);
        Assert.Equal(1234, disk.PowerOnHours);
    }

    /// <summary>Le journal du SSD en dit plus que Windows, et l'audit le lit aussi : les deux pages donnent la même usure.</summary>
    [Fact]
    public void The_nvme_log_is_preferred_and_windows_is_then_not_asked()
    {
        var cim = DiskCim(counters: new Dictionary<string, object?> { ["DeviceId"] = "3", ["Temperature"] = 30u, ["Wear"] = 2u, ["PowerOnHours"] = 99L });

        var disk = HardwareInventoryReader.ReadDisks(cim, new FakeNvme(DiskLog)).Single();

        Assert.Equal((41, 7, 1234L), (disk.TemperatureC, disk.WearPercent, disk.PowerOnHours));
        Assert.DoesNotContain(cim.Received, q => q.StartsWith("ASSOCIATORS", StringComparison.Ordinal));
    }

    /// <summary>Usure 0 : « non mesurée », sans objet pour un disque dur. Toute autre valeur donnée par Windows garde sa réserve, haute ou basse.</summary>
    [Theory]
    [InlineData(17u, 4u, 0u, null, null)]
    [InlineData(17u, 4u, 85u, 85, "85 % selon Windows (certains SSD comptent à l'envers)")]
    [InlineData(11u, 4u, 0u, null, null)]
    [InlineData(11u, 4u, 4u, 4, "4 % selon Windows (certains SSD comptent à l'envers)")]
    [InlineData(11u, 4u, 80u, 80, "80 % selon Windows (certains SSD comptent à l'envers)")]
    [InlineData(11u, 3u, 0u, null, null)]
    [InlineData(11u, 3u, 100u, null, null)]
    public void Without_a_log_the_windows_counters_are_read_for_what_they_mean(uint bus, uint media, uint wear, int? percent, string? text)
    {
        var cim = new FakeCim()
            .Answer(HardwareInventoryReader.DiskQuery, CimScopes.Storage,
                new Dictionary<string, object?> { ["DeviceId"] = "3", ["ObjectId"] = "disque", ["FriendlyName"] = "Disque d'essai", ["BusType"] = bus, ["MediaType"] = media, ["Size"] = 1000L })
            .Answer(DiskCounters.Query("disque"), CimScopes.Storage, new Dictionary<string, object?> { ["DeviceId"] = "3", ["Temperature"] = 0u, ["Wear"] = wear, ["PowerOnHours"] = 99L });

        var disk = HardwareInventoryReader.ReadDisks(cim, new FakeNvme()).Single();

        Assert.Equal(percent, disk.WearPercent);
        Assert.Equal(text, disk.WearText);
        Assert.Null(disk.TemperatureC);
        Assert.Equal(99, disk.PowerOnHours);
    }

    /// <summary>Sans droits administrateur, Windows refuse la liste des compteurs : les disques gardent leur nom, et rien d'autre n'est demandé.</summary>
    [Fact]
    public void A_refusal_leaves_the_counters_unread_and_asks_no_disk()
    {
        var cim = new FakeCim()
            .Answer(HardwareInventoryReader.DiskQuery, CimScopes.Storage,
                new Dictionary<string, object?> { ["DeviceId"] = "1", ["ObjectId"] = "disque", ["FriendlyName"] = "Disque d'essai", ["BusType"] = 11u, ["MediaType"] = 3u, ["Size"] = 1000L })
            .Throw(HardwareInventoryReader.ReliabilityQuery, new MausAccessDeniedException("refusé"), CimScopes.Storage);

        var disk = HardwareInventoryReader.ReadDisks(cim, new FakeNvme()).Single();

        Assert.Equal("Disque d'essai", disk.Model);
        Assert.Null(disk.PowerOnHours);
        Assert.DoesNotContain(cim.Received, q => q.StartsWith("ASSOCIATORS", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(System.ComponentModel.Win32Exception))]
    public void A_failed_nvme_read_leaves_the_values_unknown(Type failure)
    {
        var nvme = new FakeNvme(failure: (Exception)Activator.CreateInstance(failure)!);

        var disk = HardwareInventoryReader.ReadDisks(DiskCim(), nvme).Single();

        Assert.Single(nvme.Reads);
        Assert.Equal("Disque d'essai", disk.Model);
        Assert.Null(disk.TemperatureC);
        Assert.Null(disk.WearPercent);
        Assert.Null(disk.PowerOnHours);
    }

    [Fact]
    public void A_drive_without_a_log_leaves_the_values_unknown()
    {
        var disk = HardwareInventoryReader.ReadDisks(DiskCim(), new FakeNvme()).Single();

        Assert.Null(disk.WearPercent);
        Assert.Null(disk.PowerOnHours);
    }

    [Theory]
    [InlineData(11u, "3")] // SATA
    [InlineData(7u, "3")] // USB
    [InlineData(17u, "pas un numéro")] // NVMe sans numéro de disque physique
    public void No_read_without_an_nvme_disk_number(uint bus, string deviceId)
    {
        var nvme = new FakeNvme(DiskLog);

        var disk = HardwareInventoryReader.ReadDisks(DiskCim(bus, deviceId), nvme).Single();

        Assert.Empty(nvme.Reads);
        Assert.Null(disk.WearPercent);
        Assert.Null(disk.PowerOnHours);
    }

    [Fact]
    public void Missing_sources_give_an_empty_but_valid_inventory()
    {
        var inventory = HardwareInventoryReader.Read(TestContext.Create(), new FakeCpuId { IsSupported = false }, new FakeNvml());

        Assert.Equal("Processeur inconnu", inventory.Cpu.Name);
        Assert.Empty(inventory.Memory);
        Assert.Empty(inventory.Batteries);
    }
}
