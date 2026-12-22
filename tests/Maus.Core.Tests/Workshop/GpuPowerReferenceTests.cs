using System.Globalization;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

/// <summary>Catalogue des puissances de référence (0.8.8) : chaque ligne sourcée, une puce reconnue par son nom exact, un seuil neutre.</summary>
public class GpuPowerReferenceTests
{
    [Fact]
    public void Every_line_names_an_official_nvidia_page_and_the_day_it_was_read()
    {
        var catalog = GpuPowerReference.Catalog;

        Assert.True(catalog.Cards.Count >= 20);
        Assert.Equal(50, catalog.MarkedAbovePercent);
        Assert.True(DateTime.TryParseExact(catalog.CheckedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _));
        Assert.Equal(catalog.Cards.Count, catalog.Cards.Select(c => GpuPowerReference.Normalize(c.Model).ToUpperInvariant()).Distinct().Count());
        Assert.All(catalog.Cards, card =>
        {
            Assert.InRange(card.Watts, 50, 1000);
            Assert.StartsWith("https://www.nvidia.com/", card.Source, StringComparison.Ordinal);
            Assert.True(DateTime.TryParseExact(card.CheckedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _), card.Model);
        });
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 2080 Ti", "RTX 2080 Ti", 250)]
    [InlineData("NVIDIA GeForce RTX 4070", "RTX 4070", 200)]
    [InlineData("NVIDIA GeForce RTX 4070 SUPER", "RTX 4070 SUPER", 220)]
    [InlineData("nvidia geforce rtx 4070 ti super", "RTX 4070 Ti SUPER", 285)]
    [InlineData("NVIDIA GeForce RTX 5090", "RTX 5090", 575)]
    [InlineData("NVIDIA GeForce RTX 5050", "RTX 5050", 130)]
    public void A_card_is_found_by_its_exact_model(string name, string model, int watts)
    {
        var reference = GpuPowerReference.Find(name);

        Assert.NotNull(reference);
        Assert.Equal(model, reference.Model);
        Assert.Equal(watts, reference.Watts);
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070 Laptop GPU")]
    [InlineData("NVIDIA GeForce RTX 5050 Laptop GPU")]
    [InlineData("NVIDIA GeForce RTX 3080")]
    [InlineData("NVIDIA GeForce RTX 4060 Ti")]
    [InlineData("AMD Radeon RX 7900 XTX")]
    [InlineData("")]
    [InlineData(null)]
    public void A_laptop_chip_an_ambiguous_model_or_another_brand_is_not_compared(string? name)
    {
        Assert.Null(GpuPowerReference.Find(name));
        Assert.Null(GpuPowerReference.Compare(name, 400));
    }

    [Fact]
    public void The_maximum_limit_is_compared_to_the_reference_and_marked_only_beyond_the_threshold()
    {
        var factory = GpuPowerReference.Compare("NVIDIA GeForce RTX 2080 Ti", 320)!;
        var atThreshold = GpuPowerReference.Compare("NVIDIA GeForce RTX 2080 Ti", 375)!;
        var beyond = GpuPowerReference.Compare("NVIDIA GeForce RTX 2080 Ti", 400)!;
        var below = GpuPowerReference.Compare("NVIDIA GeForce RTX 2080 Ti", 225)!;

        Assert.Equal((28, false), (factory.Percent, factory.Marked));
        Assert.Equal((50, false), (atThreshold.Percent, atThreshold.Marked));
        Assert.Equal((60, true), (beyond.Percent, beyond.Marked));
        Assert.Equal((-10, false), (below.Percent, below.Marked));
        Assert.Equal(50, beyond.ThresholdPercent);
    }

    [Fact]
    public void Without_a_maximum_limit_nothing_is_compared()
    {
        Assert.Null(GpuPowerReference.Compare("NVIDIA GeForce RTX 4090", null));
        Assert.Null(GpuPowerReference.Compare("NVIDIA GeForce RTX 4090", 0));
    }

    [Fact]
    public void The_threshold_comes_from_the_catalog()
    {
        var catalog = new GpuReferenceCatalog { MarkedAbovePercent = 20, Cards = [new GpuReferencePower("RTX 9999", 100, "https://www.nvidia.com/", "2026-11-25")] };

        Assert.True(GpuPowerReference.Compare("NVIDIA GeForce RTX 9999", 121, catalog)!.Marked);
        Assert.False(GpuPowerReference.Compare("NVIDIA GeForce RTX 9999", 120, catalog)!.Marked);
    }
}
