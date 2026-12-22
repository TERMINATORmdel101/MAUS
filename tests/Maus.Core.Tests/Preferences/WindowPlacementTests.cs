using Maus.Core.Preferences;

namespace Maus.Core.Tests.Preferences;

public class WindowPlacementTests
{
    [Theory]
    [InlineData(1200, 960, 1920, 1200)]
    [InlineData(3000, 960, 1920, 1920)]
    [InlineData(300, 960, 1920, 960)]
    [InlineData(1200, 960, 911, 960)]
    [InlineData(700, 960, 800, 960)]
    public void The_minimum_wins_even_on_a_desktop_smaller_than_it(double saved, double minimum, double screen, double expected) =>
        Assert.Equal(expected, WindowPlacement.FitSize(saved, minimum, screen));

    [Theory]
    [InlineData(820, 600, 672)] // 1080p à 150 %
    [InlineData(820, 600, 492)] // 1080p à 200 %
    [InlineData(820, 600, 1032)]
    public void A_first_opening_centred_on_the_screen_keeps_its_title_bar_and_its_bottom(double wanted, double minimum, double available)
    {
        var (height, smallest) = WindowPlacement.FitOpening(wanted, minimum, available);

        Assert.True((available - height) / 2 >= 0, "La barre de titre sort par le haut.");
        Assert.True(height <= available && height <= wanted);
        Assert.True(smallest <= height, "La hauteur minimale agrandirait la fenêtre.");
    }
}
