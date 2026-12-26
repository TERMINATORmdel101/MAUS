using Maus.App.Appearance;
using Maus.Core.Preferences;

namespace Maus.App.Tests;

/// <summary>Clair ou sombre : les cartes de MAUS et les textes de WPF doivent toujours dire la même chose.</summary>
public sealed class AppearanceManagerTests
{
    /// <summary>Ce que WPF montre pour ce choix (ThemeManager.IsSystemThemeLight, code public de WPF 10) : sans réglage de Windows, il prend le sombre.</summary>
    private static bool WpfIsDark(ThemeChoice shown, bool? windowsLight) =>
        shown is ThemeChoice.Dark || (shown is ThemeChoice.System && windowsLight is not true);

    [Fact]
    public void Cards_and_texts_always_agree()
    {
        foreach (var choice in Enum.GetValues<ThemeChoice>())
        {
            foreach (bool? windowsLight in new bool?[] { null, true, false })
            {
                var (dark, shown) = AppearanceManager.ShownTheme(choice, windowsLight);
                Assert.True(dark == WpfIsDark(shown, windowsLight), $"choix {choice}, Windows en clair : {windowsLight?.ToString() ?? "pas de réglage"}");
            }
        }
    }

    [Fact]
    public void Without_a_windows_setting_maus_is_light() =>
        Assert.Equal((false, ThemeChoice.Light), AppearanceManager.ShownTheme(ThemeChoice.System, null));

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void The_windows_setting_is_followed(bool windowsLight, bool dark) =>
        Assert.Equal((dark, ThemeChoice.System), AppearanceManager.ShownTheme(ThemeChoice.System, windowsLight));

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    [InlineData(false)]
    public void The_choice_made_in_maus_wins(bool? windowsLight)
    {
        Assert.Equal((true, ThemeChoice.Dark), AppearanceManager.ShownTheme(ThemeChoice.Dark, windowsLight));
        Assert.Equal((false, ThemeChoice.Light), AppearanceManager.ShownTheme(ThemeChoice.Light, windowsLight));
    }
}
