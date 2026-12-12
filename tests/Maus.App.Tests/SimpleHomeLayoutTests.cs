using System.IO;
using Maus.App.Appearance;
using Maus.App.ViewModels;

namespace Maus.App.Tests;

/// <summary>L'écran simple dans la fenêtre : la barre de gauche cachée sur l'accueil simple seulement, et les cinq étapes du test.</summary>
public sealed class SimpleHomeLayoutTests
{
    [Fact]
    public void On_the_simple_home_the_bar_hides_and_every_way_out_brings_it_back() => UiThread.Run(() =>
    {
        var saved = AppearanceManager.Current;
        try
        {
            AppearanceManager.Remember(saved with { TechnicianMode = false });
            using var bench = new TestBench();
            var model = bench.ViewModel;
            model.SelectedTab = MainViewModel.TabHome;

            Assert.False(model.ShowNavBar);
            Assert.True(model.ShowTopSettings);
            Assert.False(model.ShowLimitedBannerHere);
            Assert.False(model.ShowSymptoms);

            // Ctrl+2 (ou toute autre page) : la barre revient ; retour à l'accueil : elle repart.
            model.SelectedTab = MainViewModel.TabFindings;
            Assert.True(model.ShowNavBar);
            Assert.False(model.ShowTopSettings);
            model.SelectedTab = MainViewModel.TabHome;
            Assert.False(model.ShowNavBar);

            // « Plus d'outils » : la barre et « Que se passe-t-il ? » reviennent sur l'accueil.
            var changed = new List<string?>();
            model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            model.SimpleHome.MoreToolsCommand.Execute(null);
            Assert.True(model.ShowNavBar);
            Assert.False(model.ShowTopSettings);
            Assert.True(model.ShowSymptoms);
            Assert.Contains(nameof(MainViewModel.ShowNavBar), changed);
            Assert.Contains(nameof(MainViewModel.ShowSymptoms), changed);

            // « Voir tout le détail » ouvre la page des constats.
            model.SimpleHome.SeeDetailsCommand.Execute(null);
            Assert.Equal(MainViewModel.TabFindings, model.SelectedTab);
        }
        finally
        {
            AppearanceManager.Remember(saved);
        }

        return Task.CompletedTask;
    });

    [Fact]
    public void The_technician_mode_keeps_its_bar_and_its_home() => UiThread.Run(() =>
    {
        var saved = AppearanceManager.Current;
        try
        {
            AppearanceManager.Remember(saved with { TechnicianMode = true });
            using var bench = new TestBench();
            var model = bench.ViewModel;
            model.SelectedTab = MainViewModel.TabHome;

            Assert.True(model.ShowNavBar);
            Assert.False(model.ShowTopSettings);
            Assert.False(model.ShowSymptoms);
            Assert.Equal(ElevationState.Current.ShowLimitedBanner, model.ShowLimitedBannerHere);
        }
        finally
        {
            AppearanceManager.Remember(saved);
        }

        return Task.CompletedTask;
    });

    [Fact]
    public void The_five_steps_follow_the_modules_that_ran()
    {
        // Les vingt modules, rangés une seule fois chacun.
        var all = MainViewModel.SimpleStepModules.SelectMany(step => step).ToList();
        Assert.Equal(20, all.Count);
        Assert.Equal(all.Count, all.Distinct().Count());

        (string, bool)[] none = [];
        Assert.Equal((0, 0.0), MainViewModel.SimpleProgress(none, 0, 0));

        // Étape 1 finie, M05 en cours : étape 2 ; un module absent (non choisi) ne retient rien.
        (string, bool)[] modules = [("M01", true), ("M02", true), ("M03", true), ("M05", false), ("M11", false)];
        Assert.Equal((1, 60.0), MainViewModel.SimpleProgress(modules, 3, 5));

        (string, bool)[] done = [("M01", true), ("M05", true), ("M11", true), ("M04", true), ("M09", true)];
        Assert.Equal(5, MainViewModel.SimpleProgress(done, 5, 5).Step);
    }

    [Fact]
    public void The_window_shows_the_simple_home_and_hides_the_bar_by_binding()
    {
        var xaml = MainWindowXaml();

        Assert.Contains("<views:SimpleHome DataContext=\"{Binding SimpleHome}\" />", xaml, StringComparison.Ordinal);
        Assert.Contains("Visibility=\"{Binding ShowNavBar, Converter={StaticResource BoolToVisibility}}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Visibility=\"{Binding ShowLimitedBannerHere, Converter={StaticResource BoolToVisibility}}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("<DataTrigger Binding=\"{Binding ShowTopSettings, Mode=OneWay}\" Value=\"True\">", xaml, StringComparison.Ordinal);

        // Une seule porte vers chaque réglage : les boutons du bas ne sont pas recopiés en haut, ils se déplacent.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(xaml, "Command=\"\\{Binding OpenSettingsCommand\\}\""));
    }

    private static string MainWindowXaml()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Maus.slnx")))
        {
            folder = Path.GetDirectoryName(folder)!;
        }

        return File.ReadAllText(Path.Combine(folder, "src", "Maus.App", "MainWindow.xaml"));
    }
}
