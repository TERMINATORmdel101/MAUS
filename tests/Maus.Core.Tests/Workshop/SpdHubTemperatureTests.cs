using Maus.Core.Workshop.Memory;

namespace Maus.Core.Tests.Workshop;

/// <summary>Température d'une barrette DDR5, lue dans son concentrateur SPD.</summary>
public class SpdHubTemperatureTests
{
    /// <summary>Un concentrateur avec capteur, à 30,5 °C.</summary>
    private static Dictionary<byte, int> Hub() => new() { [0] = 0x51, [1] = 0x18, [5] = 0x03, [26] = 0, [49] = 0xE8, [50] = 0x01 };

    [Fact]
    public void Temperature_is_read_from_the_hub() => Assert.Equal(30.5, SpdHubTemperature.Read(r => Hub()[r]));

    [Theory]
    [InlineData(0, 0x23)] // Une puce DDR4.
    [InlineData(1, 0x08)] // Un concentrateur sans capteur.
    [InlineData(5, 0x01)] // Pas de capteur annoncé.
    [InlineData(5, -1)]
    [InlineData(26, 0x01)] // Capteur arrêté.
    [InlineData(26, -1)]
    [InlineData(49, -1)]
    [InlineData(50, -1)]
    public void Anything_else_gives_no_temperature(byte register, int value)
    {
        var hub = Hub();
        hub[register] = value;

        Assert.Null(SpdHubTemperature.Read(r => hub[r]));
    }

    [Theory]
    [InlineData(0x0000, 0.0)]
    [InlineData(0x01DC, 29.75)]
    [InlineData(0x0550, 85.0)]
    [InlineData(0x1FFC, -0.25)]
    [InlineData(0x0FFC, null)]
    public void Raw_value_is_in_quarters_of_a_degree(int raw, double? expected) => Assert.Equal(expected, SpdHubTemperature.ToCelsius(raw));

    /// <summary>31,75 °C puis 32 °C : l'octet haut change entre les deux lectures, la valeur est relue.</summary>
    [Fact]
    public void A_value_that_changes_while_being_read_is_read_again()
    {
        var hub = Hub();
        var highReads = 0;
        int Read(byte register) => register switch
        {
            50 => highReads++ == 0 ? 0x01 : 0x02,
            49 => 0x00,
            _ => hub[register],
        };

        Assert.Equal(32, SpdHubTemperature.Read(Read));
    }

    [Fact]
    public void Sheet_shows_the_temperature_and_survives_without_it()
    {
        var module = new SpdModule { Slot = 1, MemoryType = "DDR5", ModuleType = "UDIMM", TemperatureC = 30.5 };

        Assert.Contains("Température : 30.5 °C", MemoryDetails.ToText(new MemoryDetailReport([module], null, null, [])), StringComparison.Ordinal);
        Assert.DoesNotContain("Température", MemoryDetails.ToText(new MemoryDetailReport([module with { TemperatureC = null }], null, null, [])), StringComparison.Ordinal);
    }
}
