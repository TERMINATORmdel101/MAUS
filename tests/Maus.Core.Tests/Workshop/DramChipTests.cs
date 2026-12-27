using Maus.Core.Workshop.Memory;

namespace Maus.Core.Tests.Workshop;

/// <summary>Nom des puces d'une barrette, et liste des puces connues.</summary>
public class DramChipTests
{
    private static SpdModule Module(string type, string maker, int stepping, int gbit, string part = "") =>
        new() { Slot = 0, MemoryType = type, ModuleType = "UDIMM", DramManufacturer = maker, DramStepping = stepping, DieDensityGbit = gbit, PartNumber = part };

    [Theory]
    [InlineData("DDR5", "SK Hynix", 'H', 8, "SK Hynix H-die", DramGrade.VeryGood)]
    [InlineData("DDR5", "SK Hynix", 'A', 16, "SK Hynix A-die", DramGrade.Excellent)]
    [InlineData("DDR5", "SK Hynix", 'M', 24, "SK Hynix M-die", DramGrade.Excellent)]
    [InlineData("DDR5", "Samsung", 'B', 16, "Samsung B-die", DramGrade.Average)]
    [InlineData("DDR5", "Micron Technology", 'A', 16, "Micron Technology A-die", DramGrade.Modest)]
    [InlineData("DDR5", "Micron Technology", 'G', 16, "Micron Technology G-die", DramGrade.Unrated)]
    [InlineData("DDR4", "Samsung", 'B', 8, "Samsung B-die", DramGrade.Excellent)]
    [InlineData("DDR4", "SK hynix", 'D', 8, "SK hynix D-die", DramGrade.VeryGood)]
    [InlineData("DDR5", "SK Hynix", 'A', 24, "SK Hynix A-die", null)]
    [InlineData("DDR5", "Samsung", 'A', 16, "Samsung A-die", null)]
    [InlineData("DDR5", "SK Hynix", 0x01, 16, "SK Hynix", null)]
    [InlineData("DDR3", "Samsung", 'D', 2, "Samsung", null)]
    public void Chip_is_named_and_graded_only_when_listed(string type, string maker, int stepping, int gbit, string name, DramGrade? grade)
    {
        var module = Module(type, maker, stepping, gbit);

        Assert.Equal(name, DramChip.MakerAndDie(module));
        Assert.Equal(grade, DramChip.Known(module)?.Grade);
    }

    /// <summary>Beaucoup de barrettes DDR4 laissent l'octet de révision vide : la référence d'une barrette d'origine la donne.</summary>
    [Theory]
    [InlineData("M378A1K43CB2-CTD", 'C')]
    [InlineData("M471A5244CB0-CTD", 'C')]
    [InlineData("M378A4G43MB1-CTD", 'M')]
    [InlineData("HMA81GU6CJR8N-VK", 'C')]
    [InlineData("HMA82GS6DJR8N-XN", 'D')]
    [InlineData("HMA451U6AFR8N-TF", 'A')]
    [InlineData("MTA8ATF1G64AZ-3G2E1", 'E')]
    [InlineData("16ATF2G64HZ-2G6E1", 'E')]
    [InlineData("BL8G32C16U4B.M8FE1", 'E')]
    [InlineData("F4-3200C14-8GTZ", null)]
    [InlineData("CMK16GX4M2B3200C16", null)]
    [InlineData("M386ABG40M5B-CYF", null)]
    [InlineData("", null)]
    public void Original_ddr4_part_numbers_carry_the_die(string part, char? die)
    {
        Assert.Equal(die, DramChip.DieOfPart(part));
        Assert.Equal(die, DramChip.Die(Module("DDR4", "Samsung", 0, 8, part)));
        Assert.Null(DramChip.Die(Module("DDR5", "Samsung", 0, 8, part)));
    }

    [Fact]
    public void Written_letter_wins_over_the_part_number() =>
        Assert.Equal('B', DramChip.Die(Module("DDR4", "Samsung", 'B', 8, "M378A1K43CB2-CTD")));

    [Fact]
    public void Every_graded_chip_has_a_source_and_none_is_listed_twice()
    {
        var all = DramChipCatalog.All;

        Assert.Equal(all.Count, all.DistinctBy(c => (c.MemoryType, c.Maker, c.Gbit, c.Die)).Count());
        Assert.All(all, c => Assert.True(c.Grade == DramGrade.Unrated || c.Source.Length > 0, c.Name));
        Assert.All(all, c => Assert.True(c.Result.Length == 0 || (c.Source.Length > 0 && c.Result.StartsWith(c.MemoryType + "-", StringComparison.Ordinal)), c.Name));
        Assert.Equal(["DDR5", "DDR4", "DDR3"], all.Select(c => c.MemoryType).Distinct());
        Assert.All(all.GroupBy(c => c.MemoryType), g => Assert.Equal(g.OrderBy(c => c.Grade).Select(c => c.Name), g.Select(c => c.Name)));
    }
}
