using Maus.Core.Workshop.Memory;

namespace Maus.Core.Tests.Workshop;

/// <summary>Tensions réglées dans une barrette DDR5, et nom de ses puces.</summary>
public class ModuleSupplyTests
{
    /// <summary>Codes des barrettes du relevé du 23/12/2026 (Fitipower) : ZenTimings y lisait 1,430 V, 1,400 V et 1,850 V.</summary>
    private static Dictionary<byte, int> Pmic() => new() { [0x21] = 0xFC, [0x25] = 0xF0, [0x27] = 0x8C, [0x2B] = 0x42, [0x3C] = 0x0D, [0x3D] = 0x4C };

    [Fact]
    public void Voltages_are_those_zentimings_showed() =>
        Assert.Equal(new ModuleSupply(new(1.43), new(1.4), new(1.85)), Pmic5100Supply.Read(r => Pmic()[r]));

    [Theory]
    [InlineData(0x21, -1)]
    [InlineData(0x25, -1)]
    [InlineData(0x27, -1)]
    [InlineData(0x3C, 0xFF)]
    [InlineData(0x3D, 0)]
    [InlineData(0x3D, -1)]
    public void A_silent_chip_gives_no_voltage(byte register, int value)
    {
        var pmic = Pmic();
        pmic[register] = value;

        Assert.Null(Pmic5100Supply.Read(r => pmic[r]));
    }

    /// <summary>0x78 veut dire 1,100 V dans la norme et 1,400 V en mode haute tension : sans autre indice, les deux sont donnés.</summary>
    [Theory]
    [InlineData(0x78, null, 1.1, 1.4)]
    [InlineData(0x82, null, 1.125, 1.45)]
    [InlineData(0xDC, null, 1.35, null)]
    [InlineData(0x3C, null, 1.1, null)]
    [InlineData(0x82, true, 1.45, null)]
    [InlineData(0x78, false, 1.1, null)]
    public void A_code_with_two_meanings_is_not_guessed(int code, bool? highVoltage, double volts, double? other) =>
        Assert.Equal(new SupplyRail(volts, other), Pmic5100Supply.Rail(code, highVoltage));

    [Theory]
    [InlineData(0x30, 1.45)]
    [InlineData(0x00, 1.125)]
    public void Richtek_says_which_meaning_is_right(int settings, double volts)
    {
        var pmic = Pmic();
        (pmic[0x3C], pmic[0x3D], pmic[0x21], pmic[0x2B]) = (0x8A, 0x8C, 0x82, settings);

        Assert.Equal(new SupplyRail(volts), Pmic5100Supply.Read(r => pmic[r])!.Vdd);
    }

    [Theory]
    [InlineData("SK Hynix", 'H', 8, "SK Hynix H-die", "très bonne")]
    [InlineData("SK Hynix", 'A', 16, "SK Hynix A-die", "excellente")]
    [InlineData("SK Hynix", 'M', 16, "SK Hynix M-die", "très bonne")]
    [InlineData("Samsung", 'B', 16, "Samsung B-die", "moyenne")]
    [InlineData("Micron Technology", 'A', 16, "Micron Technology A-die", "modeste")]
    [InlineData("Micron Technology", 'D', 16, "Micron Technology D-die", null)]
    [InlineData("SK Hynix", 'A', 24, "SK Hynix A-die", null)]
    [InlineData("SK Hynix", 0x01, 16, "SK Hynix", null)]
    public void Chip_is_named_and_graded_only_when_tests_were_published(string maker, int stepping, int gbit, string name, string? grade)
    {
        var module = new SpdModule { Slot = 0, MemoryType = "DDR5", ModuleType = "UDIMM", DramManufacturer = maker, DramStepping = stepping, DieDensityGbit = gbit };

        Assert.Equal(name, DramChip.MakerAndDie(module));
        Assert.Equal(grade, DramChip.Reputation(module)?.Grade);
        Assert.Null(DramChip.Die(module with { MemoryType = "DDR4" }));
    }

    /// <summary>À une vitesse JEDEC de la barrette, le code à deux sens est celui de la norme.</summary>
    [Theory]
    [InlineData(4800, null)]
    [InlineData(6000, 1.4)]
    public void Standard_speed_settles_the_doubt(int speed, double? other)
    {
        var image = new byte[1024];
        Convert.FromHexString("3009120202002061000000006000000000000000A001E803720D000000000041").CopyTo(image, 0);
        Convert.FromHexString("00410041007D00BE00752701A00082").CopyTo(image, 0x20);

        var report = MemoryDetails.Read(new Ambiguous(image), null, null, "DDR5", windowsSpeedMts: speed);

        Assert.Equal(new SupplyRail(1.1, other), Assert.Single(report.Modules).Supply!.Vdd);
    }

    private sealed class Ambiguous(byte[] image) : ISpdSource
    {
        public IReadOnlyList<SpdImage> ReadAll() => [new SpdImage(0, image)];

        public IReadOnlyDictionary<int, ModuleState> ReadStates(IReadOnlyList<SpdModule> modules) =>
            new Dictionary<int, ModuleState> { [0] = new(null, new ModuleSupply(new(1.1, 1.4), new(1.1, 1.4), new(1.8))) };
    }
}
