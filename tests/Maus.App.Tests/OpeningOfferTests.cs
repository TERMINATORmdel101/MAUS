using System.IO;
using System.Runtime.CompilerServices;
using Maus.Core.Preferences;

namespace Maus.App.Tests;

/// <summary>
/// 0.8.8 : en mode simple, pas de choix « mode limité ou toutes les fonctionnalités » à l'ouverture ; MAUS s'ouvre sans
/// droits et l'autorisation de Windows n'est demandée qu'au moment de réparer. En mode technicien, rien ne change.
/// </summary>
public sealed class OpeningOfferTests
{
    private static string AppCode([CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Maus.App", "App.xaml.cs")));

    [Fact]
    public void A_first_opening_is_in_simple_mode_and_asks_for_no_rights() =>
        Assert.False(OpeningOffer.ShouldOfferModes(UserPreferences.Default, canElevate: true));

    [Fact]
    public void The_simple_mode_never_offers_the_choice_even_if_the_setting_asks_for_it() =>
        Assert.False(OpeningOffer.ShouldOfferModes(UserPreferences.Default with { TechnicianMode = false, OfferAllFeatures = true }, canElevate: true));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void The_technician_mode_keeps_the_choice_as_before(bool offerAllFeatures, bool canElevate, bool expected) =>
        Assert.Equal(expected, OpeningOffer.ShouldOfferModes(UserPreferences.Default with { TechnicianMode = true, OfferAllFeatures = offerAllFeatures }, canElevate));

    [Fact]
    public void The_opening_screen_and_the_window_after_it_both_follow_the_same_rule()
    {
        var code = AppCode();

        // L'écran d'ouverture (premier lancement) et la fenêtre qui suit l'accueil : deux appels, aucun ancien test direct.
        Assert.Equal(2, code.Split("OpeningOffer.ShouldOfferModes(preferences, EngineHost.OnDemand is not null)").Length - 1);
        Assert.DoesNotContain("EngineHost.OnDemand is not null && preferences.OfferAllFeatures", code, StringComparison.Ordinal);

        // Les avertissements du premier lancement restent, dans les deux modes.
        Assert.Contains("if (MustAskDisclaimer(preferences))", code, StringComparison.Ordinal);
    }
}
