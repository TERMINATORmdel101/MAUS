using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Maus.App.ViewModels;

namespace Maus.App.Tests;

/// <summary>L'écran simple : chaque étape rendue hors écran avec un modèle rempli à la main, ses textes et ses boutons liés.</summary>
public sealed class SimpleHomeTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private static readonly string[] StepLabels = ["Windows et ses mises à jour", "Le démarrage", "Les disques", "La sécurité", "Le matériel"];

    private static readonly string[] StepStates = ["Fait", "Fait", "En cours", "À venir", "À venir"];

    private static readonly bool[] AllChecked = [true, true, true];

    private static readonly string[] KeptTitles = ["Optimisation 1", "Optimisation 3"];

    private static SimpleLine Line(string title, bool undoable = true) => new(title, "Parce que " + title, undoable);

    private static SimpleHomeViewModel WithResults(int repair, int optimize, int doItYourself = 2, int ok = 40)
    {
        var model = new SimpleHomeViewModel();
        model.ShowResults(
            Enumerable.Range(1, repair).Select(i => Line("Réparation " + i)),
            Enumerable.Range(1, optimize).Select(i => Line("Optimisation " + i, undoable: false)),
            doItYourself,
            ok,
            72,
            Day);
        return model;
    }

    [Fact]
    public void Before_the_test_one_big_button_starts_it() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();
        var started = 0;
        model.StartTest = () =>
        {
            started++;
            return Task.CompletedTask;
        };

        var (texts, buttons) = Render(model);

        Assert.Contains("Bonjour", texts);
        Assert.Contains("On vérifie votre PC ?", texts);
        Assert.Contains("Une minute, sans rien changer.", texts);
        Assert.Contains("Rien n'est envoyé sur Internet.", texts);
        Assert.Contains("Dernier test : jamais", texts);
        Assert.Contains("Plus d'outils", texts);
        Assert.DoesNotContain("Je regarde votre PC…", texts);
        var test = buttons.Single(b => Equals(b.Content, "Tester mon PC"));
        Assert.Same(model.StartTestCommand, test.Command);
        Assert.Same(model.MoreToolsCommand, buttons.Single(b => Equals(b.Content, "Plus d'outils")).Command);

        test.Command.Execute(null);
        Assert.Equal(1, started);
        return Task.CompletedTask;
    });

    [Fact]
    public void During_the_test_the_five_steps_say_where_it_is() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();
        model.BeginTest();
        model.ReportProgress(2, 45);

        var (texts, buttons) = Render(model);

        Assert.Contains("Je regarde votre PC…", texts);
        foreach (var label in StepLabels)
        {
            Assert.Contains(label, texts);
        }

        Assert.Contains("Rien n'est modifié pendant le test.", texts);
        Assert.Same(model.StopTestCommand, buttons.Single(b => Equals(b.Content, "Arrêter")).Command);
        Assert.DoesNotContain("Tester mon PC", buttons.Select(b => b.Content));
        // Le pictogramme dit l'état, pas seulement une couleur : fait, en cours, à venir.
        Assert.True(model.CheckSteps[1].IsDone);
        Assert.True(model.CheckSteps[2].IsCurrent);
        Assert.Equal(3, model.CheckSteps.Select(s => s.Icon).Distinct().Count());
        Assert.Equal(StepStates, model.CheckSteps.Select(s => s.StateText));
        Assert.Equal(45, model.Progress);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_results_show_two_cards_the_rest_and_the_detail() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 5, optimize: 2);

        var (texts, buttons) = Render(model);

        Assert.Equal("5 choses à réparer, 2 à optimiser", model.Verdict);
        Assert.Contains(model.Verdict, texts);
        Assert.Contains("Le reste va bien : 40 points vérifiés.", texts);
        Assert.Contains("Score : 72 sur 100.", texts);
        Assert.Contains("À réparer", texts);
        Assert.Contains("Ce qui ne va pas", texts);
        Assert.Contains("À optimiser", texts);
        Assert.Contains("Ça marche, mais ça peut aller un peu mieux", texts);
        Assert.Contains("Réparation 3", texts);
        Assert.DoesNotContain("Réparation 4", texts);
        Assert.Contains("… et 2 autres", texts);
        Assert.Contains("Optimisation 2", texts);
        Assert.Same(model.RepairCommand, buttons.Single(b => Equals(b.Content, "Réparer (5)")).Command);
        Assert.Same(model.OptimizeCommand, buttons.Single(b => Equals(b.Content, "Optimiser (2)")).Command);
        Assert.Same(model.DoItYourselfCommand, buttons.Single(b => Equals(b.Content, "À faire vous-même : 2, expliqué pas à pas")).Command);
        Assert.Same(model.SeeDetailsCommand, buttons.Single(b => Equals(b.Content, "Voir tout le détail")).Command);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_healthy_pc_says_so_and_hides_the_empty_cards() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 0, optimize: 0, doItYourself: 0, ok: 1);

        var (texts, buttons) = Render(model);

        Assert.Contains("Votre PC va bien : rien à réparer.", texts);
        Assert.Contains("Le reste va bien : 1 point vérifié.", texts);
        Assert.DoesNotContain("À réparer", texts);
        Assert.DoesNotContain("À optimiser", texts);
        Assert.DoesNotContain(buttons, b => b.Content is string text && text.StartsWith("À faire vous-même", StringComparison.Ordinal));
        Assert.Contains(buttons, b => Equals(b.Content, "Voir tout le détail"));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_confirmation_sheet_is_checked_in_advance_and_applies_only_what_stays_checked() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 1, optimize: 3);
        (SimpleFamily Family, List<string> Titles)? applied = null;
        model.Apply = (family, lines) =>
        {
            applied = (family, lines.Select(l => l.Title).ToList());
            return Task.CompletedTask;
        };

        model.RepairCommand.Execute(null);
        Assert.Equal(SimpleStep.Confirm, model.Step);
        Assert.Equal("Réparer 1 chose", model.ConfirmTitle);
        Assert.Null(applied);

        model.NotNowCommand.Execute(null);
        Assert.Equal(SimpleStep.Results, model.Step);
        Assert.Null(applied);

        model.OptimizeCommand.Execute(null);
        var (texts, buttons) = Render(model);
        Assert.Contains("Optimiser 3 choses", texts);
        Assert.Contains("Windows va vous demander l'autorisation : c'est normal, MAUS en a besoin pour réparer.", texts);
        Assert.Contains("Avant, MAUS crée un point de restauration de Windows. Ce qui est marqué « annulable » se défait d'un clic.", texts);
        Assert.Equal(AllChecked, Checks);
        Assert.Same(model.NotNowCommand, buttons.Single(b => Equals(b.Content, "Pas maintenant")).Command);
        var confirm = buttons.Single(b => Equals(b.Content, "Optimiser maintenant"));
        Assert.Same(model.ConfirmCommand, confirm.Command);

        // Décocher une ligne la retire, et la carte du constat garde ses lignes cochées.
        model.ConfirmLines[1].IsChecked = false;
        confirm.Command.Execute(null);
        Assert.NotNull(applied);
        Assert.Equal(SimpleFamily.Optimize, applied!.Value.Family);
        Assert.Equal(KeptTitles, applied.Value.Titles);
        Assert.True(model.OptimizeLines[1].IsChecked);
        return Task.CompletedTask;
    });

    [Fact]
    public void Without_a_connected_action_nothing_is_applied_and_nothing_breaks() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 2, optimize: 0);
        model.RepairCommand.Execute(null);
        foreach (var line in model.ConfirmLines)
        {
            line.IsChecked = false;
        }

        var called = false;
        model.Apply = (_, _) =>
        {
            called = true;
            return Task.CompletedTask;
        };
        model.ConfirmCommand.Execute(null);
        Assert.False(called);

        model.Apply = null;
        model.ConfirmLines[0].IsChecked = true;
        model.ConfirmCommand.Execute(null);
        model.StartTestCommand.Execute(null);
        model.UndoCommand.Execute(null);
        Assert.Equal(SimpleStep.Confirm, model.Step);

        // Une famille vide n'ouvre pas de feuille.
        model.NotNowCommand.Execute(null);
        model.OptimizeCommand.Execute(null);
        Assert.Equal(SimpleStep.Results, model.Step);
        return Task.CompletedTask;
    });

    [Fact]
    public void Working_and_done_screens_say_what_happened() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 2, optimize: 0);
        model.RepairCommand.Execute(null);
        model.BeginWork();

        var (working, _) = Render(model);
        Assert.Contains("Réparation en cours…", working);

        model.ShowDone(2, canUndo: true);
        var (texts, buttons) = Render(model);
        Assert.Contains("C'est fait", texts);
        Assert.Contains("2 réparations faites.", texts);
        Assert.Same(model.RetestCommand, buttons.Single(b => Equals(b.Content, "Refaire le test")).Command);
        Assert.Same(model.UndoCommand, buttons.Single(b => Equals(b.Content, "Annuler ces réparations")).Command);

        model.ShowDone(1, canUndo: false);
        (texts, buttons) = Render(model);
        Assert.Contains("1 réparation faite.", texts);
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Annuler ces réparations"));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_last_test_date_is_given_once_known() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();
        Assert.Equal("Dernier test : jamais", model.LastTestText);

        model.LastTest = Day;
        Assert.Equal("Dernier test : " + Day.LocalDateTime.ToString("g", Maus.Core.Localization.Texts.Culture), model.LastTestText);
        return Task.CompletedTask;
    });

    /// <summary>Les cases visibles du dernier rendu, cochées ou non.</summary>
    private static List<bool> Checks { get; set; } = [];

    /// <summary>Rend l'écran hors écran (Left = -4000) et rend les textes et les boutons visibles.</summary>
    private static (List<string> Texts, List<Button> Buttons) Render(SimpleHomeViewModel model)
    {
        var panel = LoadScreen();
        var window = new Window
        {
            Content = panel,
            DataContext = model,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -4000,
            Width = 900,
            Height = 1400,
        };
        window.Show();
        window.UpdateLayout();
        Checks = Find<CheckBox>(window).Where(b => b.IsVisible).Select(b => b.IsChecked == true).ToList();
        var texts = Find<TextBlock>(window).Where(t => t.IsVisible).Select(t => t.Text).ToList();
        var buttons = Find<Button>(window).Where(b => b.IsVisible).ToList();
        window.Close();
        return (texts, buttons);
    }

    private static IEnumerable<T> Find<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (var inner in Find<T>(child))
            {
                yield return inner;
            }
        }
    }

    /// <summary>
    /// Le XAML de l'écran, lu hors compilation : le thème de l'application n'est là qu'avec le vrai démarrage, jamais lancé ici. Des
    /// styles vides, sous les mêmes noms, enveloppent l'écran (même méthode que pour les cartes de la page Suivi).
    /// </summary>
    private static FrameworkElement LoadScreen()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Maus.slnx")))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        var screen = Regex.Replace(
                File.ReadAllText(Path.Combine(folder.FullName, "src", "Maus.App", "Views", "SimpleHome.xaml"), Encoding.UTF8),
                @"clr-namespace:([\w.]+)""",
                $@"clr-namespace:$1;assembly={typeof(SimpleHomeViewModel).Assembly.GetName().Name}""")
            .Replace("x:Class=\"Maus.App.Views.SimpleHome\"", string.Empty, StringComparison.Ordinal);
        return (FrameworkElement)XamlReader.Parse(
            """
            <ContentControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:sys="clr-namespace:System;assembly=System.Runtime">
                <ContentControl.Resources>
                    <BooleanToVisibilityConverter x:Key="BoolToVisibility" />
                    <sys:Double x:Key="FontSizeSmall">12</sys:Double>
                    <sys:Double x:Key="FontSizeSectionTitle">20</sys:Double>
                    <Style x:Key="SoftCard" TargetType="Border" />
                    <Style x:Key="SoftButton" TargetType="Button" />
                    <Style x:Key="PrimaryButton" TargetType="Button" />
                    <Style x:Key="CardTitle" TargetType="TextBlock" />
                    <Style x:Key="PageTitle" TargetType="TextBlock" />
                    <Style x:Key="Muted" TargetType="TextBlock" />
                </ContentControl.Resources>
            """
            + screen[screen.IndexOf("<UserControl", StringComparison.Ordinal)..]
            + "</ContentControl>");
    }
}
