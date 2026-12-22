using System.IO;
using System.Windows;
using System.Windows.Controls;
using Maus.App.Appearance;
using Maus.App.Controls;
using Maus.App.ViewModels;
using Maus.Tests;

namespace Maus.App.Tests;

/// <summary>L'écran simple dans la fenêtre : la barre de gauche cachée sur l'accueil simple seulement, et les cinq étapes du test.</summary>
public sealed class SimpleHomeLayoutTests
{
    [Fact]
    public void A_precise_problem_opens_the_other_tools_and_asks_for_the_list_each_time() => UiThread.Run(() =>
    {
        var saved = AppearanceManager.Current;
        try
        {
            AppearanceManager.Remember(saved with { TechnicianMode = false });
            using var bench = new TestBench();
            var model = bench.ViewModel;
            model.SelectedTab = MainViewModel.TabHome;

            model.SimpleHome.SymptomsCommand.Execute(null);
            Assert.True(model.ShowNavBar);
            Assert.True(model.ShowSymptoms);
            Assert.True(model.SimpleHome.MoreToolsShown);
            Assert.Equal(1, model.SymptomRequests);

            // La liste est déjà là : la page y retourne.
            model.SimpleHome.SymptomsCommand.Execute(null);
            Assert.Equal(2, model.SymptomRequests);
        }
        finally
        {
            AppearanceManager.Remember(saved);
        }

        return Task.CompletedTask;
    });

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
            Assert.True(model.SimpleHome.MoreToolsShown);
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
        // Tous les modules de l'audit, rangés une seule fois chacun : les étapes ne peuvent pas être dites finies avant eux.
        var all = MainViewModel.SimpleStepModules.SelectMany(step => step).Order(StringComparer.Ordinal).ToList();
        var audited = Maus.Core.Engine.AuditEngine.CreateWithBuiltInModules().Modules.Select(m => m.Id).Order(StringComparer.Ordinal).ToList();
        Assert.True(
            audited.SequenceEqual(all),
            "Les cinq étapes de l'accueil simple ne contiennent pas exactement les modules de l'audit, une fois chacun : compléter SimpleStepModules dans "
            + $"src/Maus.App/ViewModels/MainViewModel.SimpleHome.cs. Audit : {string.Join(", ", audited)}. Étapes : {string.Join(", ", all)}.");

        (string, bool)[] none = [];
        var (steps, waits, percent) = MainViewModel.SimpleProgress(none, 0, 0);
        Assert.Equal([false, false, false, false, false], steps);
        Assert.False(waits);
        Assert.Equal(0, percent);

        // Chaque étape suit ses modules, même si une étape d'avant n'est pas finie ; un module absent (non choisi) ne retient rien.
        (string, bool)[] modules = [("M01", true), ("M02", false), ("M03", true), ("M05", true), ("M11", false)];
        (steps, waits, percent) = MainViewModel.SimpleProgress(modules, 3, 5);
        Assert.Equal([false, true, false, true, true], steps);
        Assert.False(waits);
        Assert.Equal(60, percent);

        (string, bool)[] done = [("M01", true), ("M05", true), ("M11", true), ("M04", true), ("M09", true)];
        Assert.Equal([true, true, true, true, true], MainViewModel.SimpleProgress(done, 5, 5).Steps);

        // « Refaire le test » : les modules portent encore l'état du test d'avant, rien n'est fait pour autant.
        Assert.DoesNotContain(true, MainViewModel.SimpleProgress(done, 0, 5).Steps);
    }

    [Fact]
    public void Only_windows_update_left_keeps_one_step_open_and_says_it()
    {
        (string, bool)[] modules = [.. MainViewModel.SimpleStepModules.SelectMany(step => step).Select(id => (id, id != "M03"))];

        var (steps, waits, percent) = MainViewModel.SimpleProgress(modules, 19, 20);

        Assert.Equal([false, true, true, true, true], steps);
        Assert.True(waits);
        Assert.Equal(95, percent);

        // Un autre module travaille encore : ce n'est pas la réponse de Windows Update qu'on attend.
        Assert.False(MainViewModel.SimpleProgress([.. modules.Select(m => (m.Item1, m.Item2 && m.Item1 != "M08"))], 18, 20).WaitsForWindowsUpdate);

        // La durée annoncée est le délai laissé à ce module.
        Assert.Equal(TimeSpan.FromMinutes(3), new Maus.Core.Modules.M03Updates.WindowsUpdateModule().Timeout);
        Assert.Contains("trois minutes", SimpleHomeViewModel.WindowsUpdateWaitText, StringComparison.Ordinal);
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

    [Fact]
    public void The_full_home_can_restart_the_explorer_at_any_time()
    {
        // La liste « Que se passe-t-il ? » n'existe que sur l'accueil simple : le mode technicien a son propre bouton, toujours visible.
        var xaml = MainWindowXaml();
        var tools = xaml.IndexOf("{x:Static app:Ui.HomeTools}", StringComparison.Ordinal);
        var symptoms = xaml.IndexOf("{Binding ShowSymptoms, ", StringComparison.Ordinal);
        var button = xaml.IndexOf("Command=\"{Binding RestartStuckExplorerCommand}\"", StringComparison.Ordinal);

        Assert.InRange(button, tools, symptoms);
        Assert.DoesNotContain("Visibility", xaml[button..xaml.IndexOf('>', button)], StringComparison.Ordinal);

        // Sa réponse s'écrit en bas de la page, sous la rangée d'outils, et la page y défile.
        var answer = xaml.IndexOf("Text=\"{Binding ExplorerRestartAnswer, Mode=OneWay}\"", StringComparison.Ordinal);
        Assert.InRange(answer, symptoms, xaml.IndexOf("</ScrollViewer>", symptoms, StringComparison.Ordinal));
        Assert.Contains("Motion.BringIntoViewOnChange=\"{Binding ExplorerRestartAnswers, Mode=OneWay}\"", xaml[answer..xaml.IndexOf("/>", answer, StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1184, 560)]
    [InlineData(968, 420)]
    [InlineData(520, 240)]
    [InlineData(2400, 1500)]
    public void The_lights_behind_the_cards_never_reach_the_edge(double width, double height)
    {
        // La page coupe ce qui dépasse : une lumière qui sortirait du fond laisserait voir un bord net.
        var size = new Size(width, height);
        for (var light = 0; light < Aura.Count; light++)
        {
            for (var step = 0; step < 100; step++)
            {
                var (center, radiusX, radiusY) = Aura.Place(light, size, step / 100.0);
                Assert.True(center.X - radiusX >= -0.001 && center.X + radiusX <= width + 0.001, $"Lumière {light} hors du fond en largeur (étape {step}).");
                Assert.True(center.Y - radiusY >= -0.001 && center.Y + radiusY <= height + 0.001, $"Lumière {light} hors du fond en hauteur (étape {step}).");
            }
        }

        // Une dérive lente : le fond ne doit jamais attirer l'œil.
        Assert.True(Aura.Loop >= TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void The_shadow_of_a_card_fades_to_nothing()
    {
        // Pleine contre la carte, nulle au bout de son étendue : aucun bord d'ombre ne se voit.
        Assert.True(SoftShadow.Falloff(-SoftShadow.Spread / 2) > 0.99);
        Assert.True(SoftShadow.Falloff(0) > SoftShadow.Falloff(SoftShadow.Spread / 4));
        Assert.Equal(0, SoftShadow.Falloff(SoftShadow.Spread / 2));
    }

    [Fact]
    public void Another_language_keeps_the_bar_that_was_asked_for() => UiThread.Run(() =>
    {
        var saved = AppearanceManager.Current;
        AppearanceManager.Apply(saved with { TechnicianMode = false });
        try
        {
            using var bench = new TestBench();
            var untouched = bench.Reopen();
            untouched.KeepMoreToolsOf(bench.ViewModel);
            untouched.SelectedTab = 0;
            Assert.False(untouched.ShowNavBar);

            bench.ViewModel.SimpleHome.MoreToolsCommand.Execute(null);
            var next = bench.Reopen();
            next.KeepMoreToolsOf(bench.ViewModel);
            next.SelectedTab = 0;
            Assert.True(next.ShowNavBar);
            Assert.True(next.SimpleHome.MoreToolsShown);
            Assert.False(next.SimpleHome.ShowSmallMoreTools);
        }
        finally
        {
            AppearanceManager.Apply(saved);
        }

        return Task.CompletedTask;
    });

    [Fact]
    public void Breathing_stops_with_its_value_and_with_the_animations() => UiThread.Run(() =>
    {
        var enabled = Motion.IsEnabled;
        try
        {
            Motion.IsEnabled = true;
            var glow = new Border { Opacity = 0.8 };
            Motion.SetBreathe(glow, true);
            Assert.True(glow.HasAnimatedProperties);

            // La valeur retombe : la transparence d'origine revient.
            Motion.SetBreathe(glow, false);
            Assert.False(glow.HasAnimatedProperties);
            Assert.Equal(0.8, glow.Opacity);

            // Animations coupées (Paramètres de MAUS ou de Windows) : rien ne respire.
            Motion.IsEnabled = false;
            Motion.SetBreathe(glow, true);
            Assert.False(glow.HasAnimatedProperties);
        }
        finally
        {
            Motion.IsEnabled = enabled;
        }

        return Task.CompletedTask;
    });

    private static string MainWindowXaml() => MainWindowPages.Text();
}
