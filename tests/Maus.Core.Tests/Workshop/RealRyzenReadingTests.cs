using Maus.Core.Workshop.Memory;

namespace Maus.Core.Tests.Workshop;

/// <summary>
/// Une vraie lecture, faite le 23/12/2026 sur un Ryzen 9 9900X3D avec deux barrettes de 16 Go de DDR5 : ce que MAUS en tire reste ce que
/// ZenTimings (v143.791) montrait au même moment.
/// </summary>
public class RealRyzenReadingTests
{
    /// <summary>Registres d'un canal, les nuls en moins ; les deux canaux donnaient les mêmes. Les barrettes sont dans le second emplacement de chaque canal.</summary>
    private static readonly Dictionary<uint, uint> Registers = new()
    {
        [0x50008] = 0x00000001, [0x5000C] = 0x00000201, [0x50050] = 0x070CBA98, [0x50058] = 0x06006435, [0x50098] = 0x04444001,
        [0x5009C] = 0x08888001, [0x500A0] = 0x11110001, [0x500A4] = 0x22220001, [0x50100] = 0x80000701, [0x5012C] = 0x05381148,
        [0x50198] = 0x1B011145, [0x50200] = 0x80050C80, [0x50204] = 0x0825311C, [0x50208] = 0x00210052, [0x5020C] = 0x0C000704,
        [0x50210] = 0x00000010, [0x50214] = 0x000C041A, [0x50218] = 0x00000030, [0x5021C] = 0x00000002, [0x50220] = 0x04010607,
        [0x50224] = 0x04010607, [0x50228] = 0x00000E02, [0x5022C] = 0x01218F60, [0x50230] = 0x00C0FFFF, [0x50234] = 0x20202D2D,
        [0x50238] = 0x080003CF, [0x5023C] = 0x24002000, [0x50240] = 0x032D1001, [0x50244] = 0xFF2FFF18, [0x50248] = 0x00102BB1,
        [0x5024C] = 0x00000101, [0x50250] = 0x00070000, [0x50254] = 0x00100D18, [0x50258] = 0x06240E10, [0x5025C] = 0x22002A3F,
        [0x50260] = 0x00C00138, [0x50264] = 0x00C00138, [0x50268] = 0x01E00128, [0x5026C] = 0x01E00128, [0x50284] = 0x00000231,
        [0x50288] = 0x000003F8, [0x5028C] = 0x18002980, [0x502A0] = 0x00000303, [0x502A4] = 0x00001213, [0x502A8] = 0x00000160,
        [0x502C8] = 0x00600186, [0x502CC] = 0x00600186, [0x502E0] = 0x00000019, [0x50D6C] = 0x0B0008F8, [0x50DF0] = 0x0001FD08,
    };

    /// <summary>
    /// Puce SPD d'une des deux barrettes (Patriot « 6000 Series »), les zéros en moins ; les deux étaient les mêmes. La date et le numéro de
    /// série n'y sont pas.
    /// </summary>
    private static readonly (int At, string Bytes)[] Module =
    [
        (0x000, "3009120202002061000000006000000000000000A001E803720D000000000041"),
        (0x020, "00410041007D00BE00752701A00082"),
        (0x0C0, "090080B3802080B38210"),
        (0x0E0, "000000000000110101710822"),
        (0x1E0, "000000000000000000000000000000000000000000000000000000000000ADBC"),
        (0x200, "8502000000000000003630303020536572696573"),
        (0x220, "000000000000000080AD48"),
        (0x280, "0C4A3003008A8C010012"),
        (0x2A0, "00000000000000000000000000000000000000000000000000000000000084D1"),
        (0x2C0, "30272700254D01000100000000062708340834DC62319830752701A00082"),
        (0x2E0, "000000000000000000000000000000000000000000000000000000000000C86C"),
        (0x300, "30252500256501000F00000000343234323432D45E29A330752701A00082"),
        (0x320, "0000000000000000000000000000000000000000000000000000000000003BFE"),
        (0x340, "4558504F093300000000272730004D01062708340834DC62319830752701A0"),
        (0x360, "820000000000000000000000000000000000252530006501343234323432D45E"),
        (0x380, "29A330752701A00082"),
        (0x3A0, "000000000000000000000000000000000000000000000000000000000000834D"),
    ];

    private sealed class RecordedSmn : ISmnReader
    {
        public uint Read(uint address) => address >> 20 <= 1 ? Registers.GetValueOrDefault(address & 0xFFFFF) : 0;
    }

    [Fact]
    public void Timings_are_those_zentimings_showed()
    {
        var live = ZenMemoryController.ReadTimings(new RecordedSmn(), ddr5: true).Live!;

        Assert.Equal(
            "tCL 28 tRCDRD 37 tRCDWR 8 tRP 33 tRAS 49 tRC 82 tRRDS 4 tRRDL 7 tFAW 16 tWTRS 4 tWTRL 12 tWR 48 tRTP 12 "
            + "tCWL 26 tRDRDSCL 4 tWRWRSCL 4 tRDRDSC 1 tRDRDSD 6 tRDRDDD 7 tWRWRSC 1 tWRWRSD 6 tWRWRDD 7 tRDWR 14 tWRRD 2 "
            + "tCKE 0 tXP 24 tSTAG 7 tMOD 45 tMRD 45 tMODPDA 32 tMRDPDA 32 tPHYWRD 6 tPHYWRL 14 tPHYRDL 36 tRPpb 0 tRCpb 0 "
            + "tPPD 2 tWRPRE 3 tRDPRE 3 tRFC 296 tRFC2 480 tRFCsb 390 tREFI 65535",
            string.Join(' ', live.Timings.Select(t => $"{t.Key} {t.Clocks}")));
        Assert.Equal(6400, live.SpeedMts);
        Assert.Equal([0, 1], live.Channels);
        Assert.False(live.ChannelsDiffer);
        Assert.Empty(live.Differences);
        Assert.Equal((0, false), (live.SpeedLevel, live.SpeedLevelMixed));
        Assert.Equal(new ControllerSettings(GearDownMode: true, Command2T: false, PowerDown: false, BankGroupSwap: null, BankGroupSwapAlt: null, RefreshMode: "normal"), live.Settings);
    }

    [Fact]
    public void Nitro_and_bank_group_swap_are_those_zentimings_showed()
    {
        var live = ZenMemoryController.ReadTimings(new RecordedSmn(), ddr5: true).Live!;

        Assert.Equal("2/3/1", live.Nitro);
        Assert.True(live.BankHashing);
    }

    [Fact]
    public void Profiles_are_those_zentimings_showed_but_for_a_cas_latency_the_module_contradicts()
    {
        var image = new byte[1024];
        foreach (var (at, bytes) in Module)
        {
            Convert.FromHexString(bytes).CopyTo(image, at);
        }

        var module = SpdDecoder.Decode(new SpdImage(1, image))!;

        Assert.True(module.ChecksumOk);
        Assert.Equal(("6000 Series", 16L << 30, 2, 8, 8, true), (module.PartNumber, module.CapacityBytes, module.Ranks, module.DeviceWidth, module.DieDensityGbit, module.HasThermalSensor));
        Assert.Equal(
            [
                "Jedec 0 : 4800, 40-40-40-77, tRC 117 tWR 72 tRFC 708 tRFC2 384 tRFCsb 312",
                "Xmp 1 : 6000, 30-40-40-76, tRC 117 tWR 90 tRFC 884 tRFC2 480 tRFCsb 390",
                "Xmp 2 : 5600, 36-36-36-68, tRC 117 tWR 84 tRFC 824 tRFC2 447 tRFCsb 364",
                "Expo 1 : 6000, 30-40-40-76, tRC 117 tWR 90 tRFC 884 tRFC2 480 tRFCsb 390",
                "Expo 2 : 5600, 36-36-36-68, tRC 117 tWR 84 tRFC 824 tRFC2 447 tRFCsb 364",
            ],
            module.Profiles.Select(p => $"{p.Kind} {p.Number} : {p.SpeedMts}, {p.Summary}, "
                + string.Join(' ', p.Timings.Where(t => t.Key is "tRC" or "tWR" or "tRFC" or "tRFC2" or "tRFCsb").Select(t => $"{t.Key} {t.Clocks}"))));

        // ZenTimings affiche CL 36 pour le profil XMP n° 1 : la seule valeur de sa liste, alors que sa durée et le profil EXPO disent 30.
        var notes = MemoryDetails.Read(new RecordedSpd(image), null, null, windowsMemoryType: null).Notes;
        Assert.Equal("Barrette 2, XMP 3.0 n° 1 : prévu pour CL 30, mais ce profil n'autorise que CL 36. CPU-Z et ZenTimings peuvent donc afficher une autre valeur.",
            Assert.Single(notes, n => n.Contains("CL 36", StringComparison.Ordinal)));
    }

    /// <summary>Température et tensions viennent de la barrette ; une panne ne fait perdre que ces valeurs.</summary>
    [Fact]
    public void Module_temperature_is_added_and_its_failure_costs_nothing_else()
    {
        var image = new byte[1024];
        foreach (var (at, bytes) in Module)
        {
            Convert.FromHexString(bytes).CopyTo(image, at);
        }

        MemoryDetailReport Read(Func<IReadOnlyDictionary<int, ModuleState>> states) => MemoryDetails.Read(new WarmSpd(image, states), null, null, windowsMemoryType: null);
        var supply = new ModuleSupply(new(1.43), new(1.4), new(1.85));
        var read = Read(() => new Dictionary<int, ModuleState> { [1] = new(30.5, supply), [3] = new(29.75, null) });
        var failed = Read(() => throw new IOException("bus occupé"));

        Assert.Equal(30.5, Assert.Single(read.Modules).TemperatureC);
        Assert.Equal(supply, read.Modules[0].Supply);
        Assert.Null(Assert.Single(failed.Modules).TemperatureC);
        Assert.Null(failed.Modules[0].Supply);
        Assert.Equal(read.Notes, failed.Notes);
    }

    private sealed class WarmSpd(byte[] image, Func<IReadOnlyDictionary<int, ModuleState>> states) : ISpdSource
    {
        public IReadOnlyList<SpdImage> ReadAll() => [new SpdImage(1, image)];

        public IReadOnlyDictionary<int, ModuleState> ReadStates(IReadOnlyList<SpdModule> modules) => states();
    }

    private sealed class RecordedSpd(byte[] image) : ISpdSource
    {
        public IReadOnlyList<SpdImage> ReadAll() => [new SpdImage(1, image)];
    }
}
