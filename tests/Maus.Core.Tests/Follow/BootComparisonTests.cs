using Maus.Core.Follow;

namespace Maus.Core.Tests.Follow;

/// <summary>Deux groupes de démarrages : un écart n'est dit que si le temps habituel sort de la plage d'avant et bouge d'au moins 15 %.</summary>
public sealed class BootComparisonTests
{
    [Fact]
    public void One_long_boot_does_not_hide_a_clear_change()
    {
        double[] before = [59, 60, 58, 101, 57, 61, 59, 60, 58, 62];
        double[] after = [30, 29, 31, 47, 30, 29, 30, 31, 29, 30];

        var compared = BootComparison.Compare(before, after);

        Assert.Equal(BootGap.Shorter, compared.Gap);
        Assert.Equal(59.5, compared.Before);
        Assert.Equal(30, compared.After);
        Assert.Equal(BootGap.Longer, BootComparison.Compare(after, before).Gap);
    }

    [Theory]
    [InlineData(new double[] { 40, 41, 42 }, new double[] { 38, 39, 40 })] // hors de la plage, mais 5 % seulement
    [InlineData(new double[] { 20, 40, 60, 80 }, new double[] { 35, 36, 37 })] // plus de 15 %, mais dans la plage
    [InlineData(new double[] { 30, 30 }, new double[] { 30, 30 })]
    public void Each_of_the_two_conditions_is_needed(double[] before, double[] after) =>
        Assert.Equal(BootGap.None, BootComparison.Compare(before, after).Gap);
}
