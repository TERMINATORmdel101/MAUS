using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Maus.App.Appearance;
using Maus.App.Controls;
using Maus.App.Tests;
using Maus.App.ViewModels;
using Maus.App.ViewModels.Workshop;
using Maus.App.Views;
using Maus.App.Views.Follow;
using Maus.Core;
using Maus.Core.Diagnostics;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Follow;
using Maus.Core.Modules.M14Display;
using Maus.Core.Modules.M20Software;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using Maus.Core.Simple;
using Maus.Core.Workshop.Benchmark;

namespace Maus.App.Pages.Tests;

/// <summary>
/// Chaque page de MAUS se charge, avec ses vraies ressources : une ressource hors de portée, une valeur du mauvais type ou une
/// liaison mal écrite se voit ici, et non à l'ouverture de la page chez l'utilisateur. Les listes du matériel, des mesures, des
/// processus, des pilotes et des barrettes montrent un PC inventé (<see cref="InventedPc"/>). Les listes qu'une action remplit (test,
/// benchmark, analyse de l'espace, diagnostic, chronologie des plantages) ont chacune leur essai, sans que l'action soit faite :
/// aucun test, aucun benchmark et aucune analyse ne tourne. Les lecteurs et les cartes graphiques à choisir (Tests, Stockage)
/// restent ceux de ce PC, lus sans rien modifier et pas jugés.
/// </summary>
public sealed partial class PagesTests(HiddenMaus maus) : IClassFixture<HiddenMaus>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Every_page_of_the_main_window_loads(bool technician) => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician);
        var (window, model) = HiddenMaus.Open();

        await VisitAsync(window, model, technician, "avant l'audit");

        Prepare(model);
        await maus.Engine.EnsureElevatedAsync(CancellationToken.None);
        Assert.True(await model.RunAuditAsync(), model.StatusText);
        Assert.NotEmpty(model.Changes);
        await VisitAsync(window, model, technician, "après l'audit");

        // La page Suivi parle des pièces inventées, pas de celles du PC qui lance ce test.
        Assert.Contains(InventedPc.Screen, model.NewPartList, StringComparison.Ordinal);
        if (!technician)
        {
            model.SimpleHome.MoreToolsCommand.Execute(null);
            await ShowAsync(window, "accueil après « Plus d'outils »");
            Assert.True(model.ShowSymptoms);
            AssertRows(window, Find<ItemsControl>((DependencyObject)window.Content).Select(c => c.ItemsSource).OfType<IReadOnlyList<SymptomRow>>().First(), "« Que se passe-t-il ? »");
        }

        // L'audit a rangé ses résultats là où ce processus a son profil.
        Assert.True(File.Exists(Path.Combine(maus.DataFolder, "audit-snapshots.json")));
        await FinishAsync();
    });

    /// <summary>
    /// Benchmark : le classement, la comparaison, l'historique et le détail d'une carte de score, comme après trois passes. Elles sont
    /// écrites dans le profil emprunté et relues par la page elle-même.
    /// </summary>
    [Fact]
    public Task The_benchmark_page_shows_every_line_of_its_lists() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: true);
        var store = BenchmarkHistoryStore.CreateDefault();
        Assert.StartsWith(maus.DataFolder, store.FilePath, StringComparison.OrdinalIgnoreCase);
        try
        {
            foreach (var run in InventedPc.BenchmarkRuns)
            {
                store.Add(run);
            }

            var (window, model) = HiddenMaus.Open();
            var workshop = model.Workshop;
            model.GoToCommand.Execute(MainViewModel.TabBenchmark);
            await UntilAsync(() => workshop.HasBenchmark, "Benchmark, lecture de l'historique");
            workshop.BenchmarkRanking.Single(r => r.CanCompare).Compare.Execute(null);
            await ShowAsync(window, "Benchmark rempli");

            // La passe d'une autre édition est dans l'historique, sous son titre, et pas dans le classement.
            AssertRows(window, "Workshop.BenchmarkRanking", 2);
            AssertRows(window, "Workshop.BenchmarkRuns", 3);
            Assert.Contains(workshop.BenchmarkRuns, r => r.HasMarker);
            Assert.Contains(workshop.BenchmarkRuns, r => r.HasEditionHeading);

            Assert.NotEmpty(workshop.BenchmarkCompareRows);
            AssertRows(window, "Workshop.BenchmarkCompareRows", workshop.BenchmarkCompareRows.Count);
            await AssertEnlargedTextStaysWholeAsync(window, "Benchmark");

            Find<Button>((DependencyObject)window.Content).Single(b => Equals(b.Tag, "gpu")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await ShowAsync(window, "détail de la carte graphique");
            AssertRows(window, window.BenchmarkOverlay.DetailRows.ItemsSource, "détail de la carte graphique, tests");
            AssertRows(window, window.BenchmarkOverlay.DetailChips.ItemsSource, "détail de la carte graphique, capteurs");
            await FinishAsync();
        }
        finally
        {
            File.Delete(store.FilePath);
        }
    });

    /// <summary>Stockage : les dossiers, les petits fichiers et les plus gros fichiers, comme après une analyse.</summary>
    [Fact]
    public Task The_storage_page_shows_every_line_of_an_analysis() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        maus.Bench.Fake.Answers["ScanSpaceAsync"] = _ => InventedPc.Space();
        var (window, model) = HiddenMaus.Open();
        var workshop = model.Workshop;
        model.GoToCommand.Execute(30 + WorkshopViewModel.SectionStorage);

        // Un lecteur inventé, choisi juste avant : la liste des vrais lecteurs peut arriver ensuite, elle ne change plus rien.
        var drive = new TestOption<string>("X:", @"X:\");
        workshop.Drives.Add(drive);
        workshop.Drive = drive;
        workshop.ScanCommand.Execute(null);
        await UntilAsync(() => workshop.HasLargestFiles && workshop.IsNotScanning, "Stockage, fin de l'analyse");
        await ShowAsync(window, "Stockage après une analyse");

        AssertRows(window, "Workshop.SpaceEntries", 4);
        AssertRows(window, "Workshop.LargestFiles", 1);
        AssertRows(window, "Workshop.SpaceLines", 5);
        Assert.Equal(2, workshop.SpaceEntries.Count(e => e.HasHint));

        // Un lecteur d'écran entend aussi l'explication sur le bouton « Montrer » de sa ligne.
        var shows = Find<Button>((DependencyObject)window.Content).Where(b => b.DataContext is SpaceEntryViewModel && AutomationProperties.GetName(b) == ((SpaceEntryViewModel)b.DataContext).ShowName).ToList();
        Assert.True(shows.Count >= 5, $"{shows.Count} bouton(s)");
        Assert.All(shows, b => Assert.Equal(((SpaceEntryViewModel)b.DataContext).Hint ?? string.Empty, AutomationProperties.GetHelpText(b)));
        await AssertEnlargedTextStaysWholeAsync(window, "Stockage");
        await FinishAsync();
    });

    /// <summary>Processus : les causes d'un diagnostic, avec et sans module à ouvrir. La minute de mesure n'est pas faite.</summary>
    [Fact]
    public Task The_processes_page_shows_every_cause_of_a_diagnosis() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (window, model) = HiddenMaus.Open();
        var causes = model.Workshop.ProcessList.Causes;
        causes.Add(new CauseViewModel("Cause d'essai", "Explication d'essai", "Voir le module d'essai", new AsyncCommand(() => { })));
        causes.Add(new CauseViewModel("Autre cause d'essai", "Explication d'essai", string.Empty));
        model.GoToCommand.Execute(30 + WorkshopViewModel.SectionProcesses);
        await ShowAsync(window, "Processus après un diagnostic");

        AssertRows(window, "Workshop.ProcessList.Causes", 2);

        // La barre du processeur se lit sur la carte ; sur la ligne choisie, bleue elle aussi, elle prend la couleur du chiffre.
        await UntilAsync(() => model.Workshop.ProcessList.Rows.Count > 0, "Processus, lecture de la liste");
        var chosen = model.Workshop.ProcessList.Rows[0];
        model.Workshop.SelectedProcess = chosen;
        await ShowAsync(window, "Processus, une ligne choisie");
        System.Windows.Shapes.Rectangle Bar() => Find<System.Windows.Shapes.Rectangle>((DependencyObject)window.Content)
            .Single(r => ReferenceEquals(r.DataContext, chosen) && BindingOperations.GetBinding(r, FrameworkElement.WidthProperty)?.Path.Path == nameof(ProcessRowViewModel.CpuBar));
        Assert.Same(TextElement.GetForeground((DependencyObject)Bar().Parent), Bar().Fill);
        model.Workshop.SelectedProcess = null;
        await ShowAsync(window, "Processus, aucune ligne choisie");
        Assert.Same(window.FindResource("PastelBlueInk"), Bar().Fill);
        await FinishAsync();
    });

    /// <summary>Le processus choisi se lit sur la couleur de sa ligne (4,5:1, WCAG 2.1, niveau AA), et sa fiche ouverte ne coupe aucun titre du tableau.</summary>
    [Fact]
    public Task The_chosen_process_stays_readable() => maus.RunAsync(async () =>
    {
        try
        {
            UseLook(ThemeChoice.Dark, technician: false);
            var (window, model) = HiddenMaus.Open();
            model.GoToCommand.Execute(30 + WorkshopViewModel.SectionProcesses);
            await FillAsync(model.Workshop, "Processus");
            await ShowAsync(window, "Processus, ligne choisie", new Size(1240 - 16, 820 - 39));

            var row = Find<DataGridRow>((DependencyObject)window.Content).Single(r => r.IsSelected);
            var texts = Find<DataGridCell>(row).SelectMany(Find<TextBlock>).Where(t => t.Text.Length > 0).ToList();
            Assert.True(texts.Count >= 5, $"{texts.Count} texte(s) dans la ligne");
            foreach (var text in texts)
            {
                var (ink, fill) = (((SolidColorBrush)text.Foreground).Color, FillBehind(text));
                var contrast = Contrast(ink, fill);
                Assert.True(contrast >= 4.5, $"« {text.Text} » : {ink} sur {fill}, {contrast.ToString("0.00", CultureInfo.InvariantCulture)}");
            }

            Assert.DoesNotContain(PageChecks.Of(Ancestor<DataGrid>(row)), r => r.Kind is PageChecks.Cut or PageChecks.BrokenWord);
            await FinishAsync();
        }
        finally
        {
            HiddenMaus.UseMode(technician: false);
        }
    });

    /// <summary>La première couleur pleine derrière ce texte.</summary>
    private static Color FillBehind(DependencyObject text)
    {
        for (var parent = VisualTreeHelper.GetParent(text); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if ((parent switch { Border border => border.Background, Panel panel => panel.Background, _ => null }) is SolidColorBrush { Color.A: 255, Opacity: 1 } brush)
            {
                return brush.Color;
            }
        }

        throw new InvalidOperationException("Aucun fond derrière ce texte.");
    }

    private static double Contrast(Color one, Color other)
    {
        static double Channel(byte value) => value / 255.0 is var c && c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        static double Luminance(Color color) => (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));
        var (a, b) = (Luminance(one), Luminance(other));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>
    /// « Pourquoi mon PC est lent ? » dans une fenêtre de la taille d'origine : pendant la minute de mesure, ce que le test a vu se lit
    /// sans défiler ; ensuite, l'action à faire en premier est en tête.
    /// </summary>
    [Fact]
    public Task The_slowness_answer_is_readable_without_scrolling() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (window, model) = HiddenMaus.Open();
        var workshop = model.Workshop;
        var size = new Size(1240 - 16, 820 - 39);
        static Finding Seen(string id, FindingStatus status, string current) =>
            TestBench.Finding(id, status) with { Severity = Severity.Critical, Current = current, MeasuredItem = "SSD Exemple 1 To", Enabled = id.StartsWith("M12.hkcu", StringComparison.Ordinal) ? true : null };
        ModuleResult[] results =
        [
            new("M11", "Santé", [
                Seen("M11.disk-0-health", FindingStatus.Problem, "défaillant"),
                Seen("M11.free-space", FindingStatus.Warning, "12,0 Go libres sur 237,0 Go (5 %)"),
                Seen("M11.system-disk", FindingStatus.Warning, "disque dur (Exemple)")], TimeSpan.Zero),
            new("M12", "Démarrage", [
                Seen("M12.boot-time", FindingStatus.Info, "45,2 s, le 20/12/2026"),
                Seen("M12.summary", FindingStatus.Info, "5 lancements actifs sur 9, dont 3 à désactiver sans problème"),
                Seen("M12.hkcu-run-essai", FindingStatus.Improvable, "activé")], TimeSpan.Zero),
        ];
        void Set(string property, object? value) => typeof(WorkshopViewModel).GetProperty(property, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(workshop, value);
        model.GoToCommand.Execute(30 + WorkshopViewModel.SectionProcesses);

        var seen = SlowPcAnswer.From(results, DateTimeOffset.Now)!;
        workshop.ShowTestSeen(seen);
        Set("DiagnosisStatus", "Mesure en cours : encore 42 s. Utilisez votre PC normalement pendant ce temps.");
        Set("LastRestartText", new Maus.Core.Workshop.LastRestart(new DateTime(2026, 12, 1, 8, 0, 0), new DateTime(2026, 12, 22, 8, 0, 0), Maus.Core.Workshop.FastStartupSetting.Active).Text);
        await ShowAsync(window, "Processus pendant la mesure", size);
        TextBlock Text(string text) => Find<TextBlock>((DependencyObject)window.Content).Single(t => t.Text == text);
        var recall = Text(workshop.TestSeenText);
        var page = Ancestor<ScrollViewer>(recall);
        Assert.True(page.ScrollableHeight <= 0.5, $"Il faut défiler de {page.ScrollableHeight:0} pour tout lire.");

        workshop.ProcessList.Causes.Add(new CauseViewModel("La mémoire vive est presque pleine (92 %)", "Windows peut alors devoir écrire sur le disque ce qui ne tient plus en mémoire, ce qui ralentit tout. Le plus gourmand : chrome.exe (3,1 Go en 24 processus).", "Voir les constats du module « Mémoire »", new AsyncCommand(() => { }))
        {
            Programs = "Réglés pour se lancer avec Windows : Discord.exe (0,6 Go en 6 processus), steam.exe (0,4 Go)." + Environment.NewLine + "Installés avec un programme du démarrage : steamwebhelper.exe (0,5 Go en 7 processus). MAUS ne sait pas s'ils se sont lancés avec lui ou si vous les avez ouverts." + Environment.NewLine + "Les autres, sans doute ouverts par vous : chrome.exe (3,1 Go en 24 processus), jeu.exe (2,8 Go).",
            Startup = "Voir les constats du module « Applications au démarrage »",
            OpenStartup = new AsyncCommand(() => { }),
        });
        Set("FirstStep", SlowPcAnswer.FirstStep(seen, []));
        Set("DiagnosisStatus", "Diagnostic terminé : voici les causes principales, de la plus importante à la moins importante. " + Maus.Core.Workshop.SlownessDiagnosis.ThresholdNote);
        await ShowAsync(window, "Processus après la mesure", size);
        var step = Text(workshop.FirstStepText);
        Assert.InRange(step.TranslatePoint(new Point(0, step.ActualHeight), page).Y, 0, page.ViewportHeight);
        Assert.True(workshop.HasFirstStepModule);
        await FinishAsync();
    });

    /// <summary>« Un souci précis ? » : la liste des symptômes arrive en haut de la page, et son titre a le clavier.</summary>
    [Fact]
    public Task A_precise_problem_brings_the_list_of_symptoms_to_the_top() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (window, model) = HiddenMaus.Open();
        model.SimpleHome.LastTest = DateTimeOffset.Now;
        var size = new Size(1240 - 16, 820 - 39);
        await ShowAsync(window, "accueil d'un PC déjà testé", size);

        model.SimpleHome.SymptomsCommand.Execute(null);
        await ShowAsync(window, "accueil après « Un souci précis ? »", size);

        var title = Find<TextBlock>((DependencyObject)window.Content).Single(t => t.Text == Ui.SymptomsTitle);
        var page = Ancestor<ScrollViewer>(title);
        Assert.InRange(title.TranslatePoint(default, page).Y, -1, page.ViewportHeight / 2);
        Assert.Same(title, FocusManager.GetFocusedElement(window));
        await FinishAsync();
    });

    /// <summary>
    /// Tests : les lignes du bilan complet, les pastilles des cœurs et les résultats précédents. Ces derniers sont écrits dans le profil
    /// emprunté et relus par la page elle-même.
    /// </summary>
    [Fact]
    public Task The_tests_page_shows_every_line_of_its_results() => maus.RunAsync(async () =>
    {
        // Les pastilles des cœurs sont dans une carte du mode technicien.
        HiddenMaus.UseMode(technician: true);
        var (window, model) = HiddenMaus.Open();
        var workshop = model.Workshop;
        try
        {
            foreach (var score in InventedPc.Scores)
            {
                workshop.ScoreHistory.Add(score);
            }

            workshop.FullCheckLines.Add("Processeur : ligne d'essai");
            workshop.FullCheckLines.Add("Mémoire : ligne d'essai");
            workshop.CoreChips.Add(new CoreChipViewModel("Cœur 0 · stable", Tone.Mint));
            workshop.CoreChips.Add(new CoreChipViewModel("Cœur 1 · figé", Tone.Rose));
            model.GoToCommand.Execute(30 + WorkshopViewModel.SectionTests);
            await UntilAsync(() => workshop.HasScores, "Tests, lecture des résultats précédents");
            workshop.ScoreKind = workshop.ScoreKinds.Single(k => k.Value == "cpu-single");
            await ShowAsync(window, "Tests avec des résultats");

            AssertRows(window, "Workshop.FullCheckLines", 2);
            AssertRows(window, "Workshop.CoreChips", 2);
            AssertRows(window, "Workshop.ScoreLines", 2);
            await FinishAsync();
        }
        finally
        {
            File.Delete(Path.Combine(maus.DataFolder, "benchmarks.json"));
        }
    });

    /// <summary>Suivi : la carte « Mon PC a planté » après sa lecture. Les journaux de ce PC ne sont pas ouverts.</summary>
    [Fact]
    public Task The_follow_page_shows_every_line_of_the_crash_timeline() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (window, model) = HiddenMaus.Open();
        model.CrashTimelineSource = _ => InventedPc.Crashes;
        model.GoToCommand.Execute(MainViewModel.TabFollow);
        model.ReadCrashTimelineCommand.Execute(null);
        await UntilAsync(() => model.HasCrashTimelineLines, "Suivi, lecture de la ligne du temps");
        await ShowAsync(window, "Suivi avec la ligne du temps");

        AssertRows(window, nameof(MainViewModel.CrashTimelineSections), 2);
        AssertRows(window, nameof(MainViewModel.CrashTimelineRows), 2);
        await FinishAsync();
    });

    /// <summary>Accueil, simple et complet : la carte du dernier plantage, entière et utilisable au clavier. Le plantage est inventé.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task The_home_shows_the_last_crash_until_it_is_understood(bool technician) => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician);
        var (window, model) = HiddenMaus.Open();
        model.LastCrashSource = () => new LastCrash(DateTime.Now.AddDays(-1), CrashTimelineKind.BlueScreen, 0x1A);
        await model.ShowLastCrashAsync(UserPreferences.Default, firstOpening: false);
        await ShowAsync(window, "accueil après un écran bleu");

        IEnumerable<TextBlock> Shown(string? text) => Find<TextBlock>((DependencyObject)window.Content).Where(t => t.Text == text && t.ActualHeight > 0);
        foreach (var text in new[] { model.LastCrashTitle, model.LastCrashWhen, model.LastCrashCause, model.LastCrashFirstStep })
        {
            Assert.Equal(TextWrapping.Wrap, Assert.Single(Shown(text)).TextWrapping);
        }

        Button Of(ICommand command) => Find<Button>((DependencyObject)window.Content).Single(b => ReferenceEquals(b.Command, command));
        foreach (var (command, label) in new[] { (model.OpenLastCrashToolCommand, model.LastCrashToolLabel), (model.DismissLastCrashCommand, Ui.Understood) })
        {
            var button = Of(command);
            Assert.True(button is { ActualHeight: > 0, Focusable: true, IsTabStop: true, IsEnabled: true });
            Assert.Equal(label, UIElementAutomationPeer.CreatePeerForElement(button).GetName());
        }

        model.DismissLastCrashCommand.Execute(null);
        await ShowAsync(window, "accueil après « J'ai compris »");
        Assert.Empty(Shown("Votre PC a eu un écran bleu"));
        await FinishAsync();
    });

    /// <summary>
    /// Les cartes du Suivi qui se remplissent en s'affichant : chacune est vraiment chargée, dans une fenêtre qui ne reçoit que des
    /// messages. Sans son abonnement à « Loaded » ou « IsVisibleChanged », la carte resterait vide chez la personne.
    /// </summary>
    [Theory]
    [InlineData(typeof(NewPartPanel))]
    [InlineData(typeof(WindowsUndidPanel))]
    [InlineData(typeof(QuietWeekPanel))]
    [InlineData(typeof(HealthLogPanel))]
    [InlineData(typeof(BeforeAfterPanel))]
    public Task A_card_of_the_follow_page_fills_itself_when_it_appears(Type card) => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        Assert.NotNull(PartsCardStore.CreateDefault().Update(InventedPc.Parts, DateTimeOffset.Now));
        var model = HiddenMaus.Open().Model;
        Prepare(model);
        await maus.Engine.EnsureElevatedAsync(CancellationToken.None);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        maus.Bench.Fake.Calls.Clear();
        bool Asked(string operation) => maus.Bench.Fake.Calls.Contains(operation);
        Func<bool> filled = card.Name switch
        {
            nameof(NewPartPanel) => () => model.NewPartList.Contains(InventedPc.Screen, StringComparison.Ordinal),
            nameof(WindowsUndidPanel) => () => model.WindowsUndidSummary.Length > 0 && Asked("BrowseJournalAsync"),
            nameof(QuietWeekPanel) => () => model.QuietWeekHeadline.Length > 0 && Asked("GetScheduleAsync"),
            nameof(HealthLogPanel) => () => model.HealthLogMessage.Length > 0 || model.HealthLogRows.Count > 0,
            _ => () => (model.BeforeAfterMessage.Length > 0 || model.BeforeAfterRows.Count > 0) && Asked("BrowseJournalAsync"),
        };
        Assert.False(filled(), card.Name + " : déjà remplie avant de s'afficher, cet essai ne prouve plus rien.");

        var panel = (UserControl)Activator.CreateInstance(card)!;
        panel.DataContext = model;
        using (new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = new IntPtr(-3) }) { RootVisual = panel })
        {
            await UntilAsync(filled, $"Views/Follow/{card.Name}.xaml.cs, la carte s'affiche mais reste vide (son abonnement à « Loaded » ou « IsVisibleChanged » manque, ou sa lecture ne finit pas)");
            AssertOnlyReads("carte " + card.Name);
        }

        await FinishAsync();
    });

    /// <summary>À l'ouverture, MAUS revient à l'Atelier ou au Benchmark s'il a été fermé là ; toute autre partie laisse l'accueil.</summary>
    [Theory]
    [InlineData(MainViewModel.TabWorkshop, WorkshopViewModel.SectionProcesses, MainViewModel.TabWorkshop, WorkshopViewModel.SectionProcesses)]
    [InlineData(MainViewModel.TabWorkshop, 99, MainViewModel.TabWorkshop, WorkshopViewModel.SectionDrivers)]
    [InlineData(MainViewModel.TabBenchmark, 0, MainViewModel.TabBenchmark, WorkshopViewModel.SectionPc)]
    [InlineData(MainViewModel.TabFixes, WorkshopViewModel.SectionProcesses, MainViewModel.TabHome, WorkshopViewModel.SectionPc)]
    public Task The_window_opens_on_the_part_it_was_closed_on(int lastTab, int lastSection, int tab, int section) => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (window, model) = HiddenMaus.Open();
        AppearanceManager.Remember(AppearanceManager.Current with { LastTab = lastTab, LastWorkshopSection = lastSection });

        // Une fenêtre jamais affichée ne reçoit pas cet événement de WPF : il est envoyé ici, comme à l'ouverture.
        window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        Assert.True((tab, section) == (model.SelectedTab, model.Workshop.Section), $"MAUS s'ouvre sur la partie {model.SelectedTab}, sous-partie {model.Workshop.Section}, au lieu de {tab} et {section}. Voir RestoreView (MainViewModel.Home.cs) et l'abonnement à « Loaded » de MainWindow.xaml.cs.");
        model.GoToCommand.Execute(MainViewModel.TabHome);
        await FinishAsync();
    });

    [Fact]
    public Task The_menu_titles_are_semi_bold_and_the_text_of_the_pages_is_not() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: true);
        var (window, model) = HiddenMaus.Open();

        for (var tab = MainViewModel.TabHome; tab <= MainViewModel.TabFollow; tab++)
        {
            model.GoToCommand.Execute(tab);
            await ShowAsync(window, $"partie {tab}");
            var entry = (TabItem)Find<TabControl>((DependencyObject)window.Content).First().SelectedItem;

            Assert.Equal(FontWeights.Normal, TextElement.GetFontWeight((DependencyObject)entry.Content));
            Assert.Equal(FontWeights.SemiBold, Find<TextBlock>(entry).First(t => Equals(t.Text, entry.Header)).FontWeight);
        }

        await FinishAsync();
    });

    [Fact]
    public Task The_welcome_window_keeps_its_right_margin_and_says_to_tick_the_box_first() => maus.RunAsync(async () =>
    {
        foreach (var offerModes in (bool[])[true, false])
        {
            var window = new WelcomeWindow(offerModes);
            await ShowAsync(window, nameof(WelcomeWindow), new Size(640, 1000));

            // L'essai d'installation de GitHub reconnaît MAUS à ce titre exact (InstallationTrialTests).
            Assert.Equal("Bienvenue dans MAUS", window.Title);
            var content = (FrameworkElement)window.Content;

            // Aussi loin du bord à droite qu'à gauche, même après le passage de PageScroll.
            var cards = Find<Border>(content).Where(b => ReferenceEquals(b.Style, window.FindResource("SoftCard"))).ToList();
            Assert.Equal(offerModes ? 3 : 1, cards.Count);
            Assert.All(cards, card =>
            {
                var place = card.TransformToAncestor(content).TransformBounds(new Rect(card.RenderSize));
                Assert.Equal(24, place.Left, 1);
                Assert.Equal(24, content.ActualWidth - place.Right, 1);
            });

            var accept = Find<CheckBox>(content).Single(b => Equals(System.Windows.Automation.AutomationProperties.GetName(b), Maus.Core.Legal.Disclaimer.Acceptance));
            var reason = Find<TextBlock>(content).Single(t => t.Text == "Cochez d'abord la case des avertissements.");
            var grey = Find<Button>(content).Where(b => !b.IsEnabled).ToList();
            Assert.Equal(offerModes ? 2 : 1, grey.Count);
            Assert.Equal(Visibility.Visible, reason.Visibility);

            accept.IsChecked = true;
            Assert.All(grey, button => Assert.True(button.IsEnabled));
            Assert.Equal(Visibility.Hidden, reason.Visibility);
        }

        await FinishAsync();
    });

    [Fact]
    public Task The_chosen_tab_of_the_settings_takes_the_accent_color_and_its_page_is_not_bold() => maus.RunAsync(async () =>
    {
        var window = new SettingsWindow(new SettingsViewModel(new MemoryPreferencesStore()));
        await ShowAsync(window, nameof(SettingsWindow));
        var tabs = Find<TabControl>((DependencyObject)window.Content).Single();
        for (var chosen = 0; chosen < tabs.Items.Count; chosen++)
        {
            tabs.SelectedIndex = chosen;
            await ShowAsync(window, $"Paramètres, onglet {chosen}");

            foreach (TabItem tab in tabs.Items)
            {
                var pill = (Border)tab.Template.FindName("Bd", tab);
                Assert.Same(window.FindResource(tab.IsSelected ? "MausAccentStrong" : "PastelGrey"), pill.Background);
                Assert.Same(window.FindResource(tab.IsSelected ? "MausAccentStrong" : "PastelGreyStroke"), pill.BorderBrush);
                Assert.Same(window.FindResource("PillFocusVisual"), tab.FocusVisualStyle);
            }

            Assert.Equal(FontWeights.Normal, TextElement.GetFontWeight((DependencyObject)((TabItem)tabs.SelectedItem).Content));
        }

        await FinishAsync();
    });

    /// <summary>L'Historique suit les droits administrateur : un bouton qui marche sans eux, puis la liste, sans autre clic ni audit.</summary>
    [Fact]
    public Task The_history_page_follows_the_rights() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);

        // Un changement de droits s'annonce comme dans MAUS : le moteur a démarré, ou s'est arrêté.
        async Task RightsAsync(bool open)
        {
            await (open ? (Task)maus.Engine.EnsureElevatedAsync(CancellationToken.None) : maus.Engine.CloseRightsAsync(CancellationToken.None));
            EngineHost.OnEngineExited(null);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }

        maus.Bench.Fake.Answers["CloseRightsAsync"] = _ => true;
        await RightsAsync(open: false);
        var (window, model) = HiddenMaus.Open();
        Prepare(model);
        maus.Bench.Fake.Calls.Clear();
        model.GoToCommand.Execute(MainViewModel.TabHistory);
        await ShowAsync(window, "Historique sans droits");
        var buttons = Find<Button>((DependencyObject)window.Content).Where(b => ReferenceEquals(b.Command, model.RefreshJournalCommand)).ToList();
        var mine = buttons.Single(b => Equals(b.Content, Ui.ShowMyFixes));
        var refresh = buttons.Single(b => Equals(b.Content, Ui.Refresh));

        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (mine.Visibility, refresh.Visibility));
        Assert.True(mine.IsEnabled);
        Assert.Empty(model.Sessions);
        Assert.DoesNotContain("BrowseJournalAsync", maus.Bench.Fake.Calls);

        await RightsAsync(open: true);
        await UntilAsync(() => model.Sessions.Count > 0, "droits ouverts sur l'Historique");
        await ShowAsync(window, "Historique avec les droits");
        Assert.Equal((Visibility.Collapsed, Visibility.Visible), (mine.Visibility, refresh.Visibility));
        Assert.DoesNotContain("RunAuditAsync", maus.Bench.Fake.Calls);

        // Droits refermés : la liste reste, et le bouton revient.
        await RightsAsync(open: false);
        Assert.Single(model.Sessions);
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (mine.Visibility, refresh.Visibility));
        Assert.Contains("Pour annuler, cliquez d'abord sur", model.JournalSummary, StringComparison.Ordinal);
        await FinishAsync();
    });

    /// <summary>« Annuler » gardé pendant un audit, puis droits refermés : la phrase qui demande de les rouvrir part dès qu'ils le sont, sans autre travail.</summary>
    [Fact]
    public Task The_answer_that_asks_for_the_rights_leaves_when_they_open() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        async Task RightsAsync(bool open)
        {
            await (open ? (Task)maus.Engine.EnsureElevatedAsync(CancellationToken.None) : maus.Engine.CloseRightsAsync(CancellationToken.None));
            EngineHost.OnEngineExited(null);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }

        var fake = maus.Bench.Fake;
        fake.Answers["CloseRightsAsync"] = _ => true;
        await RightsAsync(open: true);
        var model = HiddenMaus.Open().Model;
        Prepare(model);
        Assert.True(await model.RunAuditAsync(), model.StatusText);
        model.GoToCommand.Execute(MainViewModel.TabHistory);
        var (audit, answer) = (new TaskCompletionSource<AuditRun>(), fake.Answers["RunAuditAsync"]);
        fake.Answers["RunAuditAsync"] = _ => audit.Task;
        var running = model.RunAuditAsync();
        fake.Answers["RunAuditAsync"] = answer;
        Assert.Single(model.Sessions).RevertCommand.Execute(null);
        Assert.Contains("Votre dernière demande est gardée", model.FixReport, StringComparison.Ordinal);

        await RightsAsync(open: false);
        audit.SetResult(new AuditRun(maus.Bench.Snapshot, []));
        await running;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal("Pour annuler, cliquez d'abord sur « Toutes les fonctionnalités », en haut de la fenêtre.", model.FixReport);

        fake.Calls.Clear();
        await RightsAsync(open: true);
        Assert.Equal(string.Empty, model.FixReport);
        Assert.DoesNotContain("RunAuditAsync", fake.Calls);
        await FinishAsync();
    });

    /// <summary>Le lecteur d'écran dit le score de chaque tuile ; sous une comparaison, la phrase sur les petits écarts, même dans une petite fenêtre.</summary>
    [Fact]
    public Task The_benchmark_page_says_its_scores_and_that_a_small_gap_is_normal() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        BenchmarkReport Pass(int day, double points) => new()
        {
            Date = new DateTimeOffset(2026, 11, day, 12, 0, 0, TimeSpan.Zero),
            Edition = BenchmarkScoring.CurrentEdition,
            Api = "Direct3D 12",
            Gpu = "Carte A",
            Cpu = "Processeur A",
            RenderResolution = "1920×1080",
            Tests = [new BenchmarkTestResult("ring", "gpu", 60, "images/s", points), new BenchmarkTestResult("raytracing", "rt", 60, "images/s", points)],
            GpuScore = points,
            CpuScore = points,
            OverallScore = points,
            RayTracingScore = points,
            Completed = true,
        };

        // Dans l'historique du dossier d'essai, comme deux vraies passes ; la page les lit en s'ouvrant.
        var history = BenchmarkHistoryStore.CreateDefault();
        history.Add(Pass(1, 9000));
        history.Add(Pass(2, 10000));
        var (window, model) = HiddenMaus.Open();
        model.GoToCommand.Execute(MainViewModel.TabBenchmark);
        await UntilAsync(() => model.Workshop.HasBenchmark, "Benchmark");
        File.Delete(history.FilePath);
        await ShowAsync(window, "Benchmark");
        var content = (FrameworkElement)window.Content;

        var score = BenchmarkTexts.Points(10000);
        Assert.Equal(
            ["Score combiné : " + score, "Carte graphique : " + score, "Processeur : " + score, "Lancer de rayons (score à part) : " + score],
            Find<Button>(content).Where(b => b.Tag is "all" or "gpu" or "cpu" or "rt").Select(b => UIElementAutomationPeer.CreatePeerForElement(b).GetName()));
        var compare = Find<Button>(content).Single(b => Equals(b.Content, Ui.BenchmarkRankingCompare) && b.Visibility == Visibility.Visible);
        Assert.StartsWith(Ui.BenchmarkRankingCompare + " : ", UIElementAutomationPeer.CreatePeerForElement(compare).GetName(), StringComparison.Ordinal);

        Assert.DoesNotContain(Find<TextBlock>(content), t => t.Text == Ui.BenchmarkCompareNote && t.ActualHeight > 0);
        compare.Command.Execute(null);
        await ShowAsync(window, "Benchmark comparé, petite fenêtre", new Size(window.MinWidth, window.MinHeight));
        var note = Find<TextBlock>(content).Single(t => t.Text == Ui.BenchmarkCompareNote);
        Assert.True(note.ActualHeight > 0);
        Assert.InRange(note.TranslatePoint(new Point(note.ActualWidth, 0), content).X, 1, content.ActualWidth);
        await FinishAsync();
    });

    [Fact]
    public Task The_software_to_update_are_listed_close_together() => maus.RunAsync(async () =>
    {
        var window = new SoftwareUpdatesWindow([.. Enumerable.Range(1, 9).Select(i => new SoftwareUpdate("Logiciel " + i, "Editeur.Logiciel" + i, "1.0", "1.1"))]);
        await ShowAsync(window, nameof(SoftwareUpdatesWindow), new Size(664, 520));
        var content = (FrameworkElement)window.Content;

        var rows = Find<CheckBox>(content).ToList();
        Assert.Equal(9, rows.Count);
        Assert.InRange(rows[1].TranslatePoint(default, content).Y - rows[0].TranslatePoint(default, content).Y, rows[0].ActualHeight, rows[0].ActualHeight + 8);

        // Le lecteur d'écran dit de quel logiciel est chaque case, puis ses versions.
        Assert.Equal(Enumerable.Range(1, 9).Select(i => "Logiciel " + i), rows.Select(r => UIElementAutomationPeer.CreatePeerForElement(r).GetName()));
        Assert.All(rows, r => Assert.Equal("1.0 → 1.1", UIElementAutomationPeer.CreatePeerForElement(r).GetHelpText()));
        await FinishAsync();
    });

    /// <summary>
    /// Une carte étroite (1080p à 200 %, ou MAUS agrandi à 150 %) : ses boutons passent à la ligne, et le plus long passe son texte à la ligne. Avant,
    /// le premier, le plus important, sortait de la carte à gauche.
    /// </summary>
    [Theory]
    [InlineData(336)]
    [InlineData(203)]
    public Task The_buttons_of_a_narrow_card_are_never_cut(double width) => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (window, model) = HiddenMaus.Open();
        var finding = TestBench.Finding("M14.refresh.display-1") with { SettingsPage = "ms-settings:display-advanced" };
        var presenter = new ContentPresenter { Content = new FindingViewModel(finding, "M14", model), ContentTemplate = (DataTemplate)window.FindResource("FindingCard") };
        presenter.Measure(new Size(width, 3000));
        presenter.Arrange(new Rect(0, 0, width, presenter.DesiredSize.Height));
        presenter.UpdateLayout();

        var card = new Rect(presenter.RenderSize);
        card.Inflate(0.5, 0.5);
        var shown = Find<Button>(presenter).Where(b => b.ActualWidth > 0).ToList();
        Assert.True(shown.Count >= 3, "Au moins trois boutons attendus : " + string.Join(", ", shown.Select(b => b.Content)));
        Assert.All(shown, b => Assert.True(card.Contains(b.TransformToAncestor(presenter).TransformBounds(new Rect(b.RenderSize))), b.Content + " : bouton coupé"));
        Assert.All(shown.SelectMany(b => Find<TextBlock>(b)), t => Assert.True(LayoutInformation.GetLayoutClip(t) is null, t.Text + " : texte coupé"));
        await FinishAsync();
    });

    [Fact]
    public Task A_capped_score_says_why_the_points_taken_away_are_not_simply_subtracted() => maus.RunAsync(async () =>
    {
        var problem = TestBench.Finding("M06.a", FindingStatus.Problem) with { Severity = Severity.Critical };
        var breakdown = HealthScore.Explain([new ModuleResult("M06", "Module", [problem], TimeSpan.Zero)]);
        Assert.Equal(HealthScore.CriticalCap, breakdown.Cap);

        // Chaque ligne dit dans quelle partie des Constats la chercher ; son identifiant est pour le mode technicien.
        HiddenMaus.UseMode(technician: true);
        var technical = new ScoreWindow(breakdown);
        await ShowAsync(technical, nameof(ScoreWindow));
        Assert.Contains(Find<TextBlock>((DependencyObject)technical.Content), t => t.Text.EndsWith(" · M06.a", StringComparison.Ordinal));
        await FinishAsync();

        HiddenMaus.UseMode(technician: false);
        var window = new ScoreWindow(breakdown);
        await ShowAsync(window, nameof(ScoreWindow));
        Assert.Contains(Find<TextBlock>((DependencyObject)window.Content), t => t.Text.EndsWith(" · " + ModuleNames.Plain("M06"), StringComparison.Ordinal));
        Assert.DoesNotContain(Find<TextBlock>((DependencyObject)window.Content), t => t.Text.EndsWith(" · M06.a", StringComparison.Ordinal));

        Assert.Equal(
            $"Les constats retirent 20 points au total, mais chaque point de plus pèse un peu moins : cela donnerait {HealthScore.Uncapped(20)} sur 100. Le score est plafonné à {HealthScore.CriticalCap} à cause d'un constat de gravité critique.",
            Find<TextBlock>((DependencyObject)window.Content).Single(t => t.Name == "Summary").Text);
        await FinishAsync();

        // Sans plafond, la phrase donne le score affiché.
        var plain = HealthScore.Explain([new ModuleResult("M06", "Module", [TestBench.Finding("M06.b", FindingStatus.Warning)], TimeSpan.Zero)]);
        Assert.Null(plain.Cap);
        var second = new ScoreWindow(plain);
        await ShowAsync(second, nameof(ScoreWindow));
        Assert.EndsWith($"chaque point de plus pèse un peu moins : cela donne {plain.Score} sur 100.", Find<TextBlock>((DependencyObject)second.Content).Single(t => t.Name == "Summary").Text, StringComparison.Ordinal);
        await FinishAsync();

        // Une simple information ne coûte rien non plus : la phrase ne la confond pas avec du conforme.
        var calm = new ScoreWindow(HealthScore.Explain([new ModuleResult("M05", "Module", [TestBench.Finding("M05.profile", FindingStatus.Info)], TimeSpan.Zero)]));
        await ShowAsync(calm, nameof(ScoreWindow));
        Assert.Equal(
            "Aucun constat ne retire de points : tout est conforme, simple information, indéterminé ou marqué « voulu ».",
            Find<TextBlock>((DependencyObject)calm.Content).Single(t => t.Name == "Summary").Text);
        await FinishAsync();

        // Un seul point, une seule optimisation : au singulier.
        var single = HealthScore.Explain([new ModuleResult("M06", "Module", [TestBench.Finding("M06.c", FindingStatus.Improvable) with { Severity = Severity.Low }], TimeSpan.Zero)]);
        var third = new ScoreWindow(single);
        await ShowAsync(third, nameof(ScoreWindow));
        Assert.Equal($"Les constats retirent 1 point au total : cela donne {single.Score} sur 100.", Find<TextBlock>((DependencyObject)third.Content).Single(t => t.Name == "Summary").Text);
        Assert.Contains(Find<TextBlock>((DependencyObject)third.Content), t => t.Text == "1 optimisation possible");
        await FinishAsync();

        // Les optimisations sont comptées ensemble : aucun constat à ouvrir. Un constat, lui, a son bouton, qui n'est pas la réponse à Entrée.
        Assert.DoesNotContain(Find<Button>((DependencyObject)third.Content), b => Equals(b.Content, Ui.SeeFinding) && b.Visibility == Visibility.Visible);
        var see = Find<Button>((DependencyObject)second.Content).Single(b => Equals(b.Content, Ui.SeeFinding));
        Assert.Equal((false, false), (see.IsDefault, see.IsCancel));
        Assert.Null(second.FindingToShow);
        see.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("M06.b", second.FindingToShow);
    });

    /// <summary>Les deux dossiers de MAUS sont montrés dans leur dossier parent, jamais ouverts : l'un des deux est réservé aux administrateurs.</summary>
    [Fact]
    public Task About_shows_the_folders_of_maus_without_opening_them() => maus.RunAsync(async () =>
    {
        List<string> shown = [];
        var window = new AboutWindow { FolderExists = _ => true, ShowInFolder = shown.Add };
        await ShowAsync(window, nameof(AboutWindow));

        foreach (var label in new[] { Ui.ShowUserFolder, Ui.ShowSharedFolder })
        {
            Find<Button>((DependencyObject)window.Content).Single(b => Equals(b.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        Assert.Equal([UserData.Folder, SystemPaths.MausData], shown);
        await FinishAsync();
    });

    [Fact]
    public Task Every_other_window_loads() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: true);
        var workshop = HiddenMaus.Open().Model.Workshop;
        var share = new ShareCardSource();

        // L'essai de fréquence n'est jamais commencé, et son écrivain ne connaît aucun écran.
        var trial = new RefreshRateTrial(new NoDisplay(), new RefreshTarget("essai", InventedPc.Screen, 1920, 1080, 60, 144));
        Func<Window>[] windows =
        [
            () => new AboutWindow(),
            () => Hidden<ChoiceWindow>("Titre", "Message", (IReadOnlyList<string>)["Un", "Deux"]),
            () => new DisclaimerWindow(),
            () => Hidden<ElevationOfferWindow>(),
            () => new EngineConfirmationWindow("Titre", "Message", new EngineConfirmationGate(() => TimeSpan.Zero)),
            () => new FpsOverlayWindow(),
            () => new HelpSummaryWindow("Mon problème :\nrésumé", "Rien n'est envoyé."),
            () => new InputTestWindow(),
            () => new LaptopChoiceWindow(),
            () => new MonitorWindow(new MonitorViewModel(workshop), onTop: false, _ => { }),
            () => new NotificationWindow("Titre", "Message"),
            () => new QuestionWindow("Titre", ["Message"], "Continuer ?", QuestionTone.Question, "Oui", "Non", yesIsDefault: false),
            () => Hidden<RefreshTrialWindow>(trial),
            () => new ScoreWindow(HealthScore.Explain([Result("M06")])),
            () => new ScreenTestWindow(),
            () => new SettingsWindow(new SettingsViewModel(new MemoryPreferencesStore())),
            () => new ShareCardWindow(share, dark: true),
            () => new SoftwareUpdatesWindow([new SoftwareUpdate("Logiciel", "Editeur.Logiciel", "1.0", "1.1")]),
            () => new ToolWindow("Titre"),
            () => new WelcomeWindow(offerModes: true),
        ];
        var known = new HashSet<Type> { typeof(MainWindow) };
        foreach (var create in windows)
        {
            var window = create();
            known.Add(window.GetType());
            await ShowAsync(window, window.GetType().Name);
        }

        // Une fenêtre ajoutée à MAUS doit l'être ici, qu'elle soit écrite en XAML ou en C#.
        var forgotten = typeof(MainWindow).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(Window)) && !t.IsAbstract && !known.Contains(t)).Select(t => t.Name).ToList();
        Assert.True(forgotten.Count == 0, "Fenêtres de MAUS qu'aucun essai n'ouvre : " + string.Join(", ", forgotten) + ". Les ajouter à la liste « windows » de cet essai (PagesTests.cs).");
        await FinishAsync();
    });

    /// <summary>La question du portable sans rien à recommander : aucune réponse cochée ni dite « recommandée », et « Valider » attend un choix.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task The_laptop_question_without_advice_lets_the_person_choose(bool withoutAdvice) => maus.RunAsync(async () =>
    {
        var window = new LaptopChoiceWindow(withoutAdvice);
        await ShowAsync(window, nameof(LaptopChoiceWindow));
        var content = (FrameworkElement)window.Content;
        var answers = Find<RadioButton>(content).ToList();
        var validate = (Button)window.FindName("Validate");

        Assert.Equal(3, answers.Count);
        Assert.Equal(!withoutAdvice, answers.Any(a => a.IsChecked == true));
        Assert.Equal(!withoutAdvice, validate.IsEnabled);
        Assert.Equal(!withoutAdvice, Find<TextBlock>(content).Any(t => t.Text.Contains("recommandé", StringComparison.Ordinal)));
        Assert.Equal(!withoutAdvice, answers.Any(a => AutomationProperties.GetName(a).Contains("recommandé", StringComparison.Ordinal)));

        answers[2].SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        Assert.True(validate.IsEnabled);
        await FinishAsync();
    });

    /// <summary>
    /// « Ouvrir MAUS » de l'alerte : la demande d'accueil existe déjà quand l'alerte se ferme, car la fenêtre de MAUS revient devant à ce
    /// moment-là. « Plus tard » ne demande rien.
    /// </summary>
    [Fact]
    public Task The_weekly_alert_asks_for_the_home_before_it_closes() => maus.RunAsync(async () =>
    {
        var request = OpenHomeRequest.CreateDefault();
        Assert.True(request.Clear());
        foreach (var (label, wanted) in new[] { (Ui.Later, false), (Ui.OpenMaus, true) })
        {
            var alert = new NotificationWindow("Titre", "Message");
            await ShowAsync(alert, nameof(NotificationWindow));
            bool? asked = null;
            alert.Closing += (_, e) =>
            {
                asked = request.Take(DateTimeOffset.Now);

                // Aucune fenêtre n'est fermée par ces essais.
                e.Cancel = true;
            };

            Find<Button>((DependencyObject)alert.Content).Single(b => Equals(b.Content, label)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            Assert.Equal((wanted, wanted), (asked, alert.OpenRequested));
            Assert.True(alert.Answered);
        }

        await FinishAsync();
    });

    /// <summary>Une fenêtre au constructeur privé : MAUS ne l'ouvre que par sa méthode, qui l'afficherait.</summary>
    private static T Hidden<T>(params object[] arguments)
        where T : Window =>
        (T)Activator.CreateInstance(typeof(T), BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DoNotWrapExceptions, null, arguments, null)!;

    /// <summary>Aucun écran n'est changé par un essai : toute demande échoue.</summary>
    private sealed class NoDisplay : IDisplayModeWriter
    {
        public DisplayChange TryMode(string sourceName, int width, int height, int hz) => DisplayChange.Failed;

        public DisplayChange Keep(string sourceName, int width, int height, int hz) => DisplayChange.Failed;

        public DisplayChange RestoreSaved(string sourceName) => DisplayChange.Failed;
    }

    /// <summary>1080p agrandi à 200 % : 960 x 492 utiles. Le bouton « Fermer » reste dans la fenêtre, et le texte garde sa place.</summary>
    [Fact]
    public Task Text_windows_keep_their_close_button_on_a_small_screen() => maus.RunAsync(async () =>
    {
        Window[] windows = [new DisclaimerWindow(), new HelpSummaryWindow("Mon problème :\nrésumé", "Rien n'est envoyé."), new ScoreWindow(HealthScore.Explain([Result("M06")]))];
        foreach (var window in windows)
        {
            var name = window.GetType().Name;
            Controls.ScreenFit.Apply(window, new Size(960, 492));
            var height = double.IsNaN(window.Height) ? window.MaxHeight : window.Height;
            Assert.InRange(height, 0, 492);

            // Sans le titre ni les bords que Windows ajoute, comptés larges.
            var inside = new Size(window.Width - 16, height - 40);
            await ShowAsync(window, name, inside);
            var content = (FrameworkElement)window.Content;
            var close = Find<Button>(content).Single(b => b.IsCancel);
            Assert.InRange(content.RenderSize.Height, 0, inside.Height);
            Assert.True(new Rect(content.RenderSize).Contains(close.TransformToAncestor(content).TransformBounds(new Rect(close.RenderSize))), name + " : bouton coupé");
            Assert.True(Find<ScrollViewer>(content).Max(s => s.ViewportHeight) > 120, name + " : texte écrasé");
        }

        await FinishAsync();
    });

    private static readonly string[] Languages = ["fr", "en", "es", "de", "pt-BR"];
    private static readonly string[] ScoreWords = ["partiel", "excellent", "bon", "à améliorer", "à corriger en priorité", "dernier audit", "audit en cours", "lancez l'audit"];

    [Fact]
    public Task The_words_under_the_score_never_touch_the_ring() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: true);
        var (window, _) = HiddenMaus.Open();
        var content = (FrameworkElement)window.Content;
        await ShowAsync(window, "accueil complet");
        var word = Find<TextBlock>(content).Single(t => BindingOperations.GetBinding(t, TextBlock.TextProperty)?.Path.Path == nameof(MainViewModel.ScoreWord));
        var caption = Find<TextBlock>(content).Single(t => t.Text == Ui.HealthCaption);
        var ring = Find<Controls.RingGauge>(content).First(r => r is { Halo: true, ActualWidth: > 100 });
        var free = (ring.ActualWidth / 2) - ring.Thickness;
        foreach (var language in Languages)
        {
            var translations = Maus.Core.Localization.Texts.Load(language);
            string In(string french) => language == "fr" ? french : translations[french];
            caption.SetCurrentValue(TextBlock.TextProperty, In("santé du PC · sur 100"));
            foreach (var shown in ScoreWords.Select(In))
            {
                word.SetCurrentValue(TextBlock.TextProperty, shown);
                content.UpdateLayout();
                Assert.InRange(FarthestCorner(word, ring), 1, free);
                Assert.InRange(FarthestCorner(caption, ring), 1, free);

                // Réduit au besoin, mais toujours lisible : jamais sous 10.
                Assert.InRange(word.FontSize * word.TransformToVisual(ring).TransformBounds(new Rect(0, 0, 1, 1)).Height, 10, 14);
                Assert.InRange(caption.FontSize * caption.TransformToVisual(ring).TransformBounds(new Rect(0, 0, 1, 1)).Height, 10, 12);
            }
        }

        await FinishAsync();
    });

    /// <summary>Petite fenêtre, colonne de droite très haute : le score reste en haut de sa carte, visible sans faire défiler.</summary>
    [Fact]
    public Task The_score_stays_at_the_top_of_its_card_and_no_tile_leaves_a_hole() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: true);
        var (window, model) = HiddenMaus.Open();
        var content = (FrameworkElement)window.Content;
        Prepare(model);
        await maus.Engine.EnsureElevatedAsync(CancellationToken.None);
        var snapshot = maus.Bench.Snapshot;
        var card = new Core.Hardware.GpuInfo("Carte graphique d'essai au nom assez long pour deux lignes", Core.Hardware.HardwareVendor.Nvidia, null, null, string.Empty, false);
        maus.Bench.Snapshot = snapshot with { Hardware = snapshot.Hardware with { Cpu = new("Processeur d'essai", Core.Hardware.HardwareVendor.Amd, 8, 16), Gpus = [card, card, card] } };
        maus.Bench.Results.Add(new("M10", "Mémoire", [TestBench.Finding("M10.capacity", FindingStatus.Info) with { Current = "32 Go" }], TimeSpan.Zero));
        Assert.True(await model.RunAuditAsync(), model.StatusText);
        maus.Bench.Snapshot = snapshot;
        await ShowAsync(window, "petite fenêtre", new Size(960, 600));

        var ring = Find<Controls.RingGauge>(content).First(r => r is { Halo: true, ActualWidth: > 100 });
        var scoreCard = Ancestor<Border>(Ancestor<StackPanel>(ring));
        Assert.True(scoreCard.ActualHeight > 600, "la colonne de droite n'est pas haute : ce test ne prouve rien");
        Assert.InRange(ring.TranslatePoint(default, scoreCard).Y, 0, 40);

        // Une tuile haute n'agrandit que sa voisine : chaque rangée a la hauteur de sa plus haute tuile.
        foreach (var list in new object[] { model.Families, model.Glance })
        {
            var panel = Assert.Single(Find<Controls.RowsGrid>(content), g => ReferenceEquals(ItemsControl.GetItemsOwner(g).ItemsSource, list));
            var tiles = panel.Children.Cast<FrameworkElement>().ToList();
            Assert.True(tiles.Count > 2);
            Assert.All(tiles.Chunk(2), row => Assert.Equal(row.Max(t => t.DesiredSize.Height), row[0].RenderSize.Height, 1.0));
        }

        await AssertEnlargedTextStaysWholeAsync(window, "accueil complet");
        await FinishAsync();
    });

    /// <summary>La date de la liste allonge la ligne des pilotes : elle passe à la ligne au besoin, sans rien couper, même en allemand.</summary>
    [Fact]
    public Task The_line_of_the_drivers_fits_in_its_card() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: true);
        var (window, model) = HiddenMaus.Open();
        var content = (FrameworkElement)window.Content;
        Prepare(model);
        maus.Bench.Results.Add(new("M09", "Pilotes", [TestBench.Finding("M09.driver.a", FindingStatus.Ok), TestBench.Finding("M09.driver.b", FindingStatus.Info), TestBench.Finding("M09.driver.c", FindingStatus.Unknown)], TimeSpan.Zero));
        Assert.True(await model.RunAuditAsync(), model.StatusText);
        await ShowAsync(window, "petite fenêtre", new Size(960, 600));
        var line = Find<TextBlock>(content).Single(t => BindingOperations.GetBinding(t, TextBlock.TextProperty)?.Path.Path == nameof(MainViewModel.DriverLine));
        Assert.Contains("liste de MAUS du", line.Text, StringComparison.Ordinal);

        var german = Maus.Core.Localization.Texts.Load("de");
        var states = string.Join(" · ", ((string[])["{0} à jour", "{0} à vérifier", "{0} inconnu(s)"]).Select(s => german[s].Replace("{0}", "1", StringComparison.Ordinal)));
        line.SetCurrentValue(TextBlock.TextProperty, german["Pilotes graphiques (liste de MAUS du {1}) : {0}"].Replace("{1}", "16.12.2026", StringComparison.Ordinal).Replace("{0}", states, StringComparison.Ordinal));
        content.UpdateLayout();
        Assert.Null(LayoutInformation.GetLayoutClip(line));
        Assert.InRange(line.ActualHeight, line.FontSize, line.FontSize * 1.5 * 3);
        await FinishAsync();
    });

    /// <summary>Plus long que sa place, un titre passe à la ligne : celui d'un volet discret, le libellé d'un bouton plein et le titre de la comparaison.</summary>
    [Fact]
    public Task A_title_longer_than_its_place_goes_to_the_next_line() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: true);
        var (window, model) = HiddenMaus.Open();
        var content = (FrameworkElement)window.Content;
        Prepare(model);
        Assert.True(await model.RunAuditAsync(), model.StatusText);
        model.GoToCommand.Execute(MainViewModel.TabFindings);
        await ShowAsync(window, "constats", new Size(960, 600));

        var title = string.Join(' ', Enumerable.Repeat("un titre plus long que sa place", 8));
        var comparison = Find<Expander>(content).Single(e => e.Header is TextBlock t && BindingOperations.GetBinding(t, TextBlock.TextProperty)?.Path.Path == nameof(MainViewModel.ComparisonTitle));
        comparison.SetCurrentValue(UIElement.VisibilityProperty, Visibility.Visible);
        ((TextBlock)comparison.Header).SetCurrentValue(TextBlock.TextProperty, title);
        content.UpdateLayout();

        var narrow = new StackPanel { Width = 160 };
        narrow.Children.Add(new Expander { Style = (Style)window.FindResource("QuietExpander"), Header = title });
        narrow.Children.Add(new Button { Style = (Style)window.FindResource("PrimaryButton"), Content = title });
        narrow.Measure(new Size(narrow.Width, double.PositiveInfinity));
        narrow.Arrange(new Rect(narrow.DesiredSize));

        TextBlock[] shown = [(TextBlock)comparison.Header, .. Find<TextBlock>(narrow).Where(t => t.Text == title)];
        Assert.Equal(3, shown.Length);
        Assert.All(shown, t => Assert.True(t.ActualHeight > t.FontSize * 2 && LayoutInformation.GetLayoutClip(t) is null, $"titre resté sur une ligne ou coupé : {t.ActualWidth:0} x {t.ActualHeight:0}"));
        await FinishAsync();
    });

    /// <summary>La liste « Portable » fermée montre en entier le choix retenu, dans les cinq langues.</summary>
    [Fact]
    public Task The_choice_for_a_laptop_is_shown_whole_in_every_language() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: true);
        var (window, model) = HiddenMaus.Open();
        var content = (FrameworkElement)window.Content;
        Prepare(model);
        await maus.Engine.EnsureElevatedAsync(CancellationToken.None);
        Assert.True(await model.RunAuditAsync(), model.StatusText);
        model.GoToCommand.Execute(MainViewModel.TabFixes);
        await ShowAsync(window, "corrections");
        var list = Find<ComboBox>(content).Single(c => ReferenceEquals(c.ItemsSource, model.LaptopOptions));
        var limit = list.MaxWidth;
        list.SetCurrentValue(UIElement.VisibilityProperty, Visibility.Visible);
        foreach (var language in Languages)
        {
            var translations = Maus.Core.Localization.Texts.Load(language);
            foreach (var option in model.LaptopOptions)
            {
                var label = language == "fr" ? option.Label : translations[option.Label];
                list.SetCurrentValue(ItemsControl.ItemsSourceProperty, new[] { option with { Label = label } });
                list.SetCurrentValue(Selector.SelectedIndexProperty, 0);

                // La largeur qu'il lui faudrait, puis celle que la page lui donne.
                list.SetCurrentValue(FrameworkElement.MaxWidthProperty, double.PositiveInfinity);
                list.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var needed = list.DesiredSize.Width;
                list.SetCurrentValue(FrameworkElement.MaxWidthProperty, limit);
                content.UpdateLayout();
                Assert.Contains(Find<TextBlock>(list), t => t.Text == label);
                Assert.True(needed <= list.ActualWidth + 0.5, $"{language} : « {label} » demande {needed:0} de large, la liste en a {list.ActualWidth:0}.");
            }
        }

        await FinishAsync();
    });

    /// <summary>La liste des langues et les boutons ronds : au même niveau en haut à droite, et à leur place dans la barre de gauche.</summary>
    [Fact]
    public Task The_language_list_and_the_round_buttons_share_one_line() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (window, model) = HiddenMaus.Open();
        var content = (FrameworkElement)window.Content;
        await ShowAsync(window, "accueil simple");
        var list = Find<ComboBox>(content).Single(c => ReferenceEquals(c.ItemsSource, model.LanguageOptions));
        var settings = Find<Button>(content).Single(b => ReferenceEquals(b.Command, model.OpenSettingsCommand));
        double Middle(FrameworkElement element) => element.TranslatePoint(new Point(0, element.ActualHeight / 2), content).Y;

        Assert.True(model.ShowTopSettings);
        Assert.Equal(Middle(list), Middle(settings), 0.6);

        model.SimpleHome.MoreToolsCommand.Execute(null);
        await ShowAsync(window, "accueil avec la barre");
        Assert.False(model.ShowTopSettings);
        Assert.Equal(960 - 16, settings.TranslatePoint(new Point(0, settings.ActualHeight), content).Y, 0.6);
        await FinishAsync();
    });

    private static T Ancestor<T>(DependencyObject child)
        where T : DependencyObject
    {
        var parent = VisualTreeHelper.GetParent(child);
        while (parent is not T)
        {
            parent = VisualTreeHelper.GetParent(parent);
        }

        return (T)parent;
    }

    /// <summary>Distance entre le centre de l'anneau et le coin du texte le plus éloigné.</summary>
    private static double FarthestCorner(TextBlock text, Controls.RingGauge ring)
    {
        var box = text.TransformToVisual(ring).TransformBounds(new Rect(text.RenderSize));
        var center = new Point(ring.ActualWidth / 2, ring.ActualHeight / 2);
        return new[] { box.TopLeft, box.TopRight, box.BottomLeft, box.BottomRight }.Max(corner => (corner - center).Length);
    }

    /// <summary>L'accueil simple au clavier et au lecteur d'écran, dans une page que Windows ne montre pas.</summary>
    [Fact]
    public Task The_simple_home_says_each_step_once_and_the_page_to_do_yourself_opens_nothing_by_the_keyboard() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var model = new SimpleHomeViewModel();
        var screen = new SimpleHome { DataContext = model };
        List<string> said = [];
        screen.Say = said.Add;
        var viewer = new ScrollViewer { Width = 900, Height = 300, Content = screen };
        using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = new IntPtr(-3) }) { RootVisual = viewer };
        async Task<string[]> SaidAsync()
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var sentences = said.ToArray();
            said.Clear();
            return sentences;
        }

        // Le clavier appartient à tout le PC : une autre fenêtre peut le prendre pendant ce test, et Keyboard.FocusedElement devient vide.
        // La page garde l'élément qu'elle a choisi, celui qui reprendra le clavier : c'est lui qui est vérifié.
        IInputElement Focused() => FocusManager.GetFocusedElement(FocusManager.GetFocusScope(viewer));

        Assert.Empty(await SaidAsync());
        model.BeginTest(canStop: true);
        Assert.Equal(["MAUS regarde votre PC…"], await SaidAsync());

        // L'avancement de l'anneau existe pour le lecteur d'écran, sans élément de plus à l'écran ni au clavier.
        void AssertProgress(string name, double percent)
        {
            var bar = Find<ProgressBar>(screen).Single(b => b.IsVisible);
            var peer = UIElementAutomationPeer.CreatePeerForElement(bar);
            Assert.Equal(name, peer.GetName());
            Assert.Equal(percent, ((System.Windows.Automation.Provider.IRangeValueProvider)peer.GetPattern(PatternInterface.RangeValue)!).Value);
            Assert.Equal((0.0, false, false), (bar.Opacity, bar.Focusable, bar.IsHitTestVisible));
        }

        model.ReportProgress([true], 40);
        AssertProgress("MAUS regarde votre PC…", 40);
        Assert.Empty(await SaidAsync());

        // Il ne reste que Windows Update : dit une fois, pas à chaque avancement.
        model.WaitingText = SimpleHomeViewModel.WindowsUpdateWaitText;
        Assert.Equal([SimpleHomeViewModel.WindowsUpdateWaitText], await SaidAsync());
        model.WaitingText = SimpleHomeViewModel.WindowsUpdateWaitText;
        model.WaitingText = null;
        Assert.Empty(await SaidAsync());

        // Deux points à faire soi-même, chacun avec une page à ouvrir : le verdict reçoit le clavier, le lecteur d'écran le lit donc sans annonce.
        var findings = Enumerable.Range(1, 2).Select(i => TestBench.Finding("M06.p" + i, FindingStatus.Warning, fixable: false) with { SettingsPage = "ms-settings:display" });
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Module", [.. findings], TimeSpan.Zero)], null), string.Empty, DateTimeOffset.Now, estimated: true);
        Assert.Empty(await SaidAsync());
        Assert.Equal("2 points à voir par vous-même", Assert.IsType<TextBlock>(Focused()).Text);

        // Une étape et sa phrase d'information : une seule annonce ; la même phrase n'est pas redite en ouvrant la page suivante.
        model.BeginWork("Travail");
        viewer.UpdateLayout();

        // Avant la vérification, l'avancement n'est pas connu : une activité est dite, sans « 0 % ».
        var working = Find<ProgressBar>(screen).Single(b => b.IsVisible);
        Assert.True(working.IsIndeterminate);
        Assert.Equal("Travail", UIElementAutomationPeer.CreatePeerForElement(working).GetName());
        Assert.Null(UIElementAutomationPeer.CreatePeerForElement(working).GetPattern(PatternInterface.RangeValue));
        model.ReportWork(60);
        viewer.UpdateLayout();
        AssertProgress("Travail", 60);
        model.BackToResults("Rien n'a été changé.");
        Assert.Equal(["Rien n'a été changé."], await SaidAsync());

        model.DoItYourselfCommand.Execute(null);
        Assert.Empty(await SaidAsync());
        Keyboard.ClearFocus();
        var title = Assert.IsType<TextBlock>(Focused());
        Assert.Equal(SimpleHomeViewModel.DoItYourselfTitle, title.Text);

        // La page s'ouvre par son début : le titre se voit, « Retour » reste plus bas.
        Assert.InRange(title.TranslatePoint(default, viewer).Y, 0, viewer.Height - title.ActualHeight);
        var back = Find<Button>(screen).Single(b => b.IsVisible && Equals(b.Content, SimpleHomeViewModel.BackText));
        Assert.True(back.TranslatePoint(default, viewer).Y > viewer.Height);

        // Tab part du titre vers le premier bouton de la page ; Maj+Tab ne revient pas sur le titre.
        title.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        var first = Assert.IsType<Button>(Focused());
        Assert.Equal(Ui.OpenInWindows, first.Content);
        first.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
        Assert.NotSame(title, Focused());
        await FinishAsync();
    });

    /// <summary>Le grand rond du constat : vert et coche si rien ne ressort, or et triangle si aucun point n'est rouge, rouge et triangle sinon.</summary>
    [Fact]
    public Task The_round_of_the_verdict_is_red_only_when_a_point_is_red() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var model = new SimpleHomeViewModel();
        var screen = new SimpleHome { DataContext = model, Say = _ => { } };
        using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = new IntPtr(-3) }) { RootVisual = screen };

        async Task<(object Color, string Icon)> RoundAsync(params FindingStatus[] statuses)
        {
            var findings = statuses.Select((s, i) => TestBench.Finding("M06.f" + i, s, fixable: false));
            model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Module", [.. findings], TimeSpan.Zero)], []), string.Empty, DateTimeOffset.Now, estimated: false);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var round = Find<Border>(screen).Single(b => b.Child is TextBlock icon && AutomationProperties.GetName(icon) == model.Verdict);
            return (round.Background, ((TextBlock)round.Child).Text);
        }

        var fine = await RoundAsync(FindingStatus.Ok, FindingStatus.Improvable);
        var watch = await RoundAsync(FindingStatus.Warning, FindingStatus.Warning, FindingStatus.Improvable);
        var red = await RoundAsync(FindingStatus.Warning, FindingStatus.Problem);

        Assert.Same(screen.FindResource("MausGreen"), fine.Color);
        Assert.Same(screen.FindResource("MausGold"), watch.Color);
        Assert.Same(screen.FindResource("MausRed"), red.Color);
        Assert.NotEqual(fine.Icon, watch.Icon);
        Assert.Equal(watch.Icon, red.Icon);
        Assert.Equal(fine, await RoundAsync(FindingStatus.Ok));
    });

    /// <summary>
    /// « Redémarrer le PC » : un bouton partout où MAUS dit qu'un redémarrage est attendu (accueil, constat, fin d'une réparation,
    /// Corrections, Historique), et aucun sinon. Personne ne le clique ici.
    /// </summary>
    [Fact]
    public Task The_restart_button_shows_only_while_a_restart_is_due() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (window, model) = HiddenMaus.Open();
        var home = model.SimpleHome;
        var remember = typeof(MainViewModel).GetMethod("RememberRestart", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var due in (bool[])[true, false])
        {
            remember.Invoke(model, [due ? DateTimeOffset.Now : null]);
            model.GoToCommand.Execute(MainViewModel.TabHome);
            home.Reset();
            await CheckAsync("accueil", home.RestartPcCommand);
            home.ShowResults(SimpleVerdict.From([Result("M06")], null), string.Empty, DateTimeOffset.Now, estimated: true);
            await CheckAsync("constat", home.RestartPcCommand);
            home.ShowDone(SimpleFamily.Repair, 1, 0, canUndo: true);
            await CheckAsync("fin d'une réparation", home.RestartPcCommand);
            model.GoToCommand.Execute(MainViewModel.TabFixes);
            await CheckAsync("Corrections", model.RestartPcCommand);
            model.GoToCommand.Execute(MainViewModel.TabHistory);
            await CheckAsync("Historique", model.RestartPcCommand);

            async Task CheckAsync(string where, ICommand command)
            {
                await ShowAsync(window, where);
                var shown = PageChecks.Shown<Button>((DependencyObject)window.Content).Where(b => Equals(b.Content, Ui.RestartPc)).ToList();
                Assert.True(shown.Count == (due ? 1 : 0), $"{where}, redémarrage {(due ? "attendu" : "pas attendu")} : {shown.Count} bouton(s) « {Ui.RestartPc} »");
                Assert.All(shown, b => Assert.Same(command, b.Command));
            }
        }

        await FinishAsync();
    });

    /// <summary>« C'est fait, vérifiez » répond que Windows attend un redémarrage : un seul bouton pour le faire, sur le constat et sur « À faire vous-même ».</summary>
    [Fact]
    public Task The_answer_that_windows_waits_for_a_restart_shows_one_button() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var model = new SimpleHomeViewModel();
        var screen = new SimpleHome { DataContext = model, Say = _ => { } };
        using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = new IntPtr(-3) }) { RootVisual = screen };
        Finding[] findings = [TestBench.Finding("M06.main", FindingStatus.Problem, fixable: false)];
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Module", findings, TimeSpan.Zero)], null), string.Empty, DateTimeOffset.Now, estimated: true);
        model.Notice = "essai";

        foreach (var (step, waits) in new[] { (SimpleStep.Results, true), (SimpleStep.DoItYourself, true), (SimpleStep.Results, false), (SimpleStep.DoItYourself, false) })
        {
            model.Step = step;
            model.WindowsWaitsForRestart = waits;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var shown = Find<Button>(screen).Where(b => b.IsVisible && Equals(b.Content, Ui.RestartPc)).ToList();
            Assert.True(shown.Count == (waits ? 1 : 0), $"{step}, redémarrage {(waits ? "attendu" : "pas attendu")} : {shown.Count} bouton(s) « {Ui.RestartPc} »");
            Assert.All(shown, b => Assert.Same(model.RestartPcCommand, b.Command));
        }

        await FinishAsync();
    });

    /// <summary>
    /// L'outil d'un point a son bouton dans le bloc rouge et sur « À faire vous-même », nommé avec le point pour un lecteur d'écran ; un point
    /// sans outil n'a pas de bouton vide.
    /// </summary>
    [Fact]
    public Task The_tool_of_a_point_has_its_button_on_its_line() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        List<string> opened = [];
        var model = new SimpleHomeViewModel { ToolOf = f => f.Id == "M06.outil" ? new(Ui.OpenReliabilityMonitor, new AsyncCommand(() => opened.Add(f.Id))) : null };
        var screen = new SimpleHome { DataContext = model, Say = _ => { } };
        using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = new IntPtr(-3) }) { RootVisual = screen };
        Finding[] findings = [TestBench.Finding("M06.outil", FindingStatus.Problem, fixable: false), TestBench.Finding("M06.sans", FindingStatus.Problem, fixable: false)];
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Module", findings, TimeSpan.Zero)], null), string.Empty, DateTimeOffset.Now, estimated: true);

        foreach (var step in (SimpleStep[])[SimpleStep.Results, SimpleStep.DoItYourself])
        {
            model.Step = step;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var shown = Find<Button>(screen).Where(b => b.IsVisible).ToList();
            var tool = Assert.Single(shown, b => Equals(b.Content, Ui.OpenReliabilityMonitor));
            Assert.Equal("Ouvrir le Moniteur de fiabilité : Titre de M06.outil", UIElementAutomationPeer.CreatePeerForElement(tool).GetName());
            Assert.Equal(2, shown.Count(b => Equals(b.Content, SimpleHomeViewModel.RecheckText)));
            Assert.DoesNotContain(shown, b => b.Content is null or "");
            tool.Command.Execute(null);
        }

        Assert.Equal(["M06.outil", "M06.outil"], opened);
        await FinishAsync();
    });

    /// <summary>Petite fenêtre : le verdict se voit à l'arrivée sur le constat, et la réponse d'un bouton du bas se voit aussi.</summary>
    [Fact]
    public Task The_results_start_with_the_verdict_and_an_answer_is_always_in_sight() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var model = new SimpleHomeViewModel();
        var screen = new SimpleHome { DataContext = model, Say = _ => { } };
        var viewer = new ScrollViewer { Width = 900, Height = 300, Content = screen };
        using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = new IntPtr(-3) }) { RootVisual = viewer };
        IInputElement Focused() => FocusManager.GetFocusedElement(FocusManager.GetFocusScope(viewer));
        double Top(UIElement element) => element.TranslatePoint(default, viewer).Y;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        model.BeginTest(canStop: true);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        // Un problème à régler soi-même pousse la carte « À réparer » et son bouton hors de vue.
        Finding[] findings =
        [
            TestBench.Finding("M06.disque", FindingStatus.Problem, fixable: false) with { Title = "Disque", Advice = "Faites une copie de vos fichiers." },
            .. Enumerable.Range(1, 3).Select(i => TestBench.Finding("M06.r" + i, FindingStatus.Problem) with { Title = "Réparation " + i }),
        ];
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Module", findings, TimeSpan.Zero)], null), string.Empty, DateTimeOffset.Now, estimated: true);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        var verdict = Assert.IsType<TextBlock>(Focused());
        Assert.Equal(model.Verdict, verdict.Text);
        Assert.InRange(Top(verdict), 0, viewer.Height - verdict.ActualHeight);
        var repair = Find<Button>(screen).Single(b => b.IsVisible && ReferenceEquals(b.Command, model.RepairCommand));
        Assert.True(Top(repair) > viewer.Height, "le bouton est déjà en vue : ce test ne prouve rien");

        // Tab mène ensuite au premier bouton : celui du point rouge, puis « Réparer ».
        var recheck = Find<Button>(screen).Single(b => b.IsVisible && Equals(b.Content, SimpleHomeViewModel.RecheckText));
        verdict.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Assert.Same(recheck, Focused());
        recheck.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Assert.Same(repair, Focused());

        // Réponse d'un bouton du bas : la page remonte jusqu'à elle ; une phrase qui s'en va ne la fait pas bouger.
        viewer.ScrollToEnd();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        model.Notice = "essai";
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var notice = Find<TextBlock>(screen).Single(t => t.IsVisible && t.Text == "essai");
        Assert.InRange(Top(notice), 0, viewer.Height - notice.ActualHeight);

        viewer.ScrollToEnd();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        model.Notice = null;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal(viewer.ScrollableHeight, viewer.VerticalOffset, 1);
        await FinishAsync();
    });

    /// <summary>
    /// Une annulation faite depuis l'Historique refait le constat pendant que l'accueil est caché : au retour, il se lit depuis son titre.
    /// Rien n'a changé pendant l'absence : la page reste où elle était.
    /// </summary>
    [Fact]
    public Task Results_redone_while_on_another_page_are_read_from_their_top() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var model = new SimpleHomeViewModel();
        var viewer = new ScrollViewer { Content = new SimpleHome { DataContext = model, Say = _ => { } } };
        Controls.PageScroll.SetEnabled(viewer, true);
        var host = new Border { Width = 900, Height = 300, Child = viewer };
        using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = new IntPtr(-3) }) { RootVisual = host };
        async Task GoAsync(UIElement? shown)
        {
            host.Child = shown;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }

        void Results(int count) => model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Module", [.. Enumerable.Range(1, count).Select(i => TestBench.Finding("M06.r" + i, FindingStatus.Problem))], TimeSpan.Zero)], null),
            string.Empty, DateTimeOffset.Now, estimated: true);

        Results(3);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        viewer.ScrollToVerticalOffset(60);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        await GoAsync(null);
        await GoAsync(viewer);
        Assert.Equal(60, viewer.VerticalOffset);

        await GoAsync(null);
        model.ShowDone(SimpleFamily.Repair, 1, 0, canUndo: true);
        Results(2);
        await GoAsync(viewer);
        Assert.Equal(0, viewer.VerticalOffset);
        Assert.True(viewer.ScrollableHeight >= 60, "la page ne défile plus : ce test ne prouve rien");
        await FinishAsync();
    });

    /// <summary>
    /// Un point rouge a le bouton de sa page dans le bloc du haut. Le clavier arrive quand même sur le verdict, jamais sur ce bouton :
    /// une touche Entrée de trop n'ouvre aucune page. Tab y mène, puis à « C'est fait, vérifiez », puis à « Réparer ».
    /// </summary>
    [Fact]
    public Task A_red_block_button_never_takes_the_keyboard_on_arrival() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var model = new SimpleHomeViewModel();
        var screen = new SimpleHome { DataContext = model, Say = _ => { } };
        var viewer = new ScrollViewer { Width = 900, Height = 300, Content = screen };
        using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = new IntPtr(-3) }) { RootVisual = viewer };
        IInputElement Focused() => FocusManager.GetFocusedElement(FocusManager.GetFocusScope(viewer));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        model.BeginTest(canStop: true);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        Finding[] findings =
        [
            TestBench.Finding("M06.ecran", FindingStatus.Problem, fixable: false) with { Title = "Écran", SettingsPage = "ms-settings:display" },
            TestBench.Finding("M06.r1", FindingStatus.Problem) with { Title = "Réparation 1" },
        ];
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Module", findings, TimeSpan.Zero)], null), string.Empty, DateTimeOffset.Now, estimated: true);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        var verdict = Assert.IsType<TextBlock>(Focused());
        Assert.Equal(model.Verdict, verdict.Text);
        var red = Find<Button>(screen).Single(b => b.IsVisible && Equals(b.Content, Ui.OpenInWindows));
        Assert.Equal("Ouvrir dans Windows : Écran", AutomationProperties.GetName(red));
        var recheck = Find<Button>(screen).Single(b => b.IsVisible && Equals(b.Content, SimpleHomeViewModel.RecheckText));
        Assert.Equal("C'est fait, vérifiez : Écran", AutomationProperties.GetName(recheck));
        var repair = Find<Button>(screen).Single(b => b.IsVisible && ReferenceEquals(b.Command, model.RepairCommand));

        verdict.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Assert.Same(red, Focused());
        red.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Assert.Same(recheck, Focused());
        recheck.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Assert.Same(repair, Focused());
        await FinishAsync();
    });

    /// <summary>
    /// « C'est fait, vérifiez » refait les lignes sur place : le bouton qui avait le clavier n'existe plus, et le clavier revient au titre de
    /// la page, au lieu de se perdre.
    /// </summary>
    [Fact]
    public Task The_keyboard_returns_to_the_title_when_a_recheck_rebuilds_the_lines() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var model = new SimpleHomeViewModel();
        var screen = new SimpleHome { DataContext = model, Say = _ => { } };
        var viewer = new ScrollViewer { Width = 900, Height = 600, Content = screen };
        using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = new IntPtr(-3) }) { RootVisual = viewer };
        IInputElement Focused() => FocusManager.GetFocusedElement(FocusManager.GetFocusScope(viewer));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        model.BeginTest(canStop: true);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        Finding[] findings =
        [
            TestBench.Finding("M06.p1", FindingStatus.Warning, fixable: false) with { Title = "Premier" },
            TestBench.Finding("M06.p2", FindingStatus.Warning, fixable: false) with { Title = "Second" },
        ];
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Module", findings, TimeSpan.Zero)], null), string.Empty, DateTimeOffset.Now, estimated: true);
        model.DoItYourselfCommand.Execute(null);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        var recheck = Find<Button>(screen).First(b => b.IsVisible && Equals(b.Content, SimpleHomeViewModel.RecheckText));
        recheck.Focus();
        Assert.Same(recheck, Focused());

        // Le premier point est réglé : les lignes sont refaites, sans changer d'étape.
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Module", [findings[1]], TimeSpan.Zero)], null), string.Empty, DateTimeOffset.Now, estimated: true, stay: true);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        Assert.Equal(SimpleStep.DoItYourself, model.Step);
        var title = Assert.IsType<TextBlock>(Focused());
        Assert.Equal(SimpleHomeViewModel.DoItYourselfTitle, title.Text);
        await FinishAsync();
    });

    /// <summary>Déjà ouverte, une fenêtre annexe revient devant, à sa taille : jamais une seconde.</summary>
    [Fact]
    public Task A_side_window_already_open_comes_back_to_its_size() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var model = HiddenMaus.Open().Model;
        Assert.Throws<WindowRefusedException>(model.Workshop.OpenInputTest);
        maus.Errors.Clear();
        var keyboard = Application.Current.Windows.OfType<InputTestWindow>().Last();
        var opened = Application.Current.Windows.OfType<InputTestWindow>().Count();
        keyboard.WindowState = WindowState.Minimized;

        model.Workshop.OpenInputTest();

        Assert.Equal(WindowState.Normal, keyboard.WindowState);
        Assert.Equal(opened, Application.Current.Windows.OfType<InputTestWindow>().Count());

        // WPF refuse pour propriétaire une fenêtre jamais montrée, et aucune ne l'est ici : les Paramètres sont dits ouverts à la main.
        var settings = new SettingsWindow(new SettingsViewModel(new MemoryPreferencesStore())) { WindowState = WindowState.Minimized };
        typeof(MainViewModel).GetField("_settingsWindow", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(model, settings);

        model.OpenSettings();

        Assert.Equal(WindowState.Normal, settings.WindowState);
        await FinishAsync();
    });

    /// <summary>
    /// La molette va à la fenêtre sous le pointeur, même si les Paramètres restent la fenêtre active : leur liste suit la taille sans
    /// attendre qu'on y revienne.
    /// </summary>
    [Fact]
    public Task The_open_settings_follow_the_size_without_being_activated() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var before = AppearanceManager.Current;
        var (window, model) = HiddenMaus.Open();
        var choices = new SettingsViewModel(new MemoryPreferencesStore());
        typeof(MainViewModel).GetField("_settingsWindow", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(model, new SettingsWindow(choices));
        try
        {
            Assert.Equal(1, choices.Zoom.Value);

            window.SetZoom(1.2);

            Assert.Equal(1.2, choices.Zoom.Value, 3);
            choices.Zoom = choices.ZoomOptions.Single(o => o.Value == 1);
            Assert.Equal(1, AppearanceManager.Current.UiZoomUsed);
        }
        finally
        {
            AppearanceManager.Apply(before);
        }

        await FinishAsync();
    });

    /// <summary>Journaux d'essai, vides : les vrais ne sont pas lus, et la lecture attend le signal.</summary>
    private sealed class HeldLogs(ManualResetEventSlim release) : IEventLogReader
    {
        public IReadOnlyList<EventRecordInfo> Query(string logName, string? provider, IReadOnlyCollection<int> eventIds, DateTime since, int maxEvents = 200, bool includeMessage = false) => [];

        public IReadOnlyList<EventRecordInfo> ReadNew(EventLogCursor cursor, EventSelector selector)
        {
            release.Wait(TimeSpan.FromSeconds(20));
            return [];
        }
    }

    /// <summary>La langue attend la fin d'un relevé lancé à la main, comme de toute opération : aucune question de fermeture, et il continue.</summary>
    [Fact]
    public Task The_language_waits_for_a_recording_started_by_hand_in_the_monitor_window() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var model = HiddenMaus.Open().Model;

        // La fenêtre de surveillance est construite et retenue par MAUS ; seul son affichage est refusé ici.
        Assert.Throws<WindowRefusedException>(model.OpenMonitor);
        maus.Errors.Clear();
        var monitor = (MonitorViewModel)Application.Current.Windows.OfType<MonitorWindow>().Last().DataContext;
        Assert.False(model.IsBusyForLanguageChange);
        monitor.StartRecordingCommand.Execute(null);

        model.LanguageChoice = model.LanguageOptions.First(o => o.Value != Maus.Core.Localization.Texts.Language);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        Assert.True(model.IsBusyForLanguageChange);
        Assert.StartsWith("Attendez la fin", model.StatusText, StringComparison.Ordinal);
        Assert.Equal(model.StatusText, model.SimpleHome.Notice);
        Assert.True(monitor.IsRecordingByHand);

        // Relevé arrêté, bilan en préparation (journaux d'essai, retenus) : la langue attend encore.
        using var release = new ManualResetEventSlim();
        typeof(MonitorViewModel).GetField("_logs", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(monitor, new HeldLogs(release));
        monitor.StopRecordingCommand.Execute(null);
        Assert.False(monitor.IsRecordingByHand);
        Assert.False(monitor.HasRecordingSummary);
        Assert.True(model.IsBusyForLanguageChange);
        Assert.Empty(model.LostWithLanguage());

        // Relevé fini : son bilan part avec la fenêtre de surveillance, la question le nomme.
        release.Set();
        await UntilAsync(() => !model.IsBusyForLanguageChange, "le bilan du relevé");
        Assert.Contains("fenêtre de surveillance", Assert.Single(model.LostWithLanguage()), StringComparison.Ordinal);
        monitor.Dispose();
        await FinishAsync();
    });

    /// <summary>
    /// Ce que lit un lecteur d'écran, sans l'écouter : les titres sont déclarés (touche H du Narrateur), les boutons répétés d'une
    /// carte disent de quel constat ils parlent, et « Détails techniques » est relié à son état développé ou réduit.
    /// </summary>
    [Fact]
    public Task The_cards_are_read_by_headings_and_their_buttons_name_their_finding() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (window, model) = HiddenMaus.Open();
        foreach (var (key, level) in new[] { ("PageTitle", AutomationHeadingLevel.Level1), ("ZoneTitle", AutomationHeadingLevel.Level2), ("CardTitle", AutomationHeadingLevel.Level3) })
        {
            var title = new TextBlock { Style = (Style)Application.Current.FindResource(key), Text = "Titre d'essai" };
            Assert.Equal(level, UIElementAutomationPeer.CreatePeerForElement(title).GetHeadingLevel());
        }

        var card = new FindingViewModel(TestBench.Finding("M06.essai"), "M06", model);
        var presenter = new ContentPresenter { Content = card, ContentTemplate = (DataTemplate)window.FindResource("FindingCard") };
        presenter.Measure(new Size(900, 3000));
        presenter.Arrange(new Rect(presenter.DesiredSize));
        presenter.UpdateLayout();
        var heading = Find<TextBlock>(presenter).Single(t => BindingOperations.GetBinding(t, TextBlock.TextProperty)?.Path.Path == nameof(FindingViewModel.Title));
        Assert.Equal(AutomationHeadingLevel.Level3, UIElementAutomationPeer.CreatePeerForElement(heading).GetHeadingLevel());
        var buttons = Find<Button>(presenter).ToList();
        Assert.True(buttons.Count >= 3, "La carte d'un constat a au moins trois boutons.");
        Assert.All(buttons, b => Assert.Contains(card.Title, UIElementAutomationPeer.CreatePeerForElement(b).GetName(), StringComparison.Ordinal));
        var ofCard = Find<Expander>(presenter).Single();
        Assert.Equal(card.DetailsName, UIElementAutomationPeer.CreatePeerForElement(ofCard).GetName());
        Assert.Equal(card.DetailsName, AutomationProperties.GetName(Assert.IsType<ToggleButton>(ofCard.Template.FindName("HeaderSite", ofCard))));

        var details = new Expander { Style = (Style)Application.Current.FindResource("QuietExpander"), Header = Ui.TechnicalDetails, Content = new TextBlock { Text = "Contenu" } };
        details.Measure(new Size(600, 600));
        details.Arrange(new Rect(details.DesiredSize));
        details.UpdateLayout();
        var site = Assert.IsType<ToggleButton>(details.Template.FindName("HeaderSite", details));
        Assert.Equal(Ui.TechnicalDetails, AutomationProperties.GetName(site));
        Assert.True(site.ActualHeight >= 24, $"La zone à cliquer de « Détails techniques » fait {site.ActualHeight} de haut : moins de 24.");
        var provider = (System.Windows.Automation.Provider.IExpandCollapseProvider)UIElementAutomationPeer.CreatePeerForElement(details).GetPattern(PatternInterface.ExpandCollapse)!;
        Assert.Equal(ExpandCollapseState.Collapsed, provider.ExpandCollapseState);
        details.IsExpanded = true;
        Assert.Equal(ExpandCollapseState.Expanded, provider.ExpandCollapseState);
        await FinishAsync();
    });

    /// <summary>L'explication d'un mot technique n'est pas réservée à la souris : elle est aussi sous « Détails techniques », sauf en mode technicien.</summary>
    [Fact]
    public Task The_technical_words_of_a_card_are_explained_under_its_details() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (window, model) = HiddenMaus.Open();
        var card = new FindingViewModel(TestBench.Finding("M06.essai") with { Explanation = "La puce TPM est absente du BIOS.", Advice = "Activez la puce TPM." }, "M06", model);
        var presenter = new ContentPresenter { Content = card, ContentTemplate = (DataTemplate)window.FindResource("FindingCard") };
        void Lay()
        {
            presenter.Measure(new Size(900, 3000));
            presenter.Arrange(new Rect(presenter.DesiredSize));
            presenter.UpdateLayout();
        }

        Lay();
        Find<Expander>(presenter).Single().IsExpanded = true;
        Lay();
        var words = Find<TextBlock>(presenter).Single(t => BindingOperations.GetBinding(t, TextBlock.TextProperty)?.Path.Path == nameof(FindingViewModel.WordsExplained));
        Assert.Equal(2, words.Text.Split(Environment.NewLine).Length);
        Assert.StartsWith("TPM", words.Text, StringComparison.Ordinal);
        Assert.Contains(Glossary.Explain("BIOS")!, words.Text, StringComparison.Ordinal);
        Assert.Equal(Visibility.Visible, words.Visibility);

        HiddenMaus.UseMode(technician: true);
        Assert.Equal(Visibility.Collapsed, words.Visibility);
        HiddenMaus.UseMode(technician: false);
        Assert.False(new FindingViewModel(TestBench.Finding("M06.autre") with { Explanation = "Rien de technique." }, "M06", model).HasWordsExplained);

        // Deux mots pour la même chose : une seule ligne.
        var same = new FindingViewModel(TestBench.Finding("M06.deux") with { Explanation = "Ouvrez les réglages du BIOS/UEFI.", Advice = "Activez la puce TPM." }, "M06", model);
        var lines = same.WordsExplained.Split(Environment.NewLine);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("BIOS, UEFI", lines[0], StringComparison.Ordinal);
        Assert.EndsWith(Glossary.Explain("UEFI")!, lines[0], StringComparison.Ordinal);
        Assert.StartsWith("TPM", lines[1], StringComparison.Ordinal);
        await FinishAsync();
    });

    /// <summary>
    /// Mesuré, pas lu dans le texte du modèle : dans une fenêtre large, une carte au texte court et une au texte long ont la même largeur,
    /// 720 points au plus ; dans une fenêtre étroite, elles prennent la place disponible. Le conseil ne montre qu'une flèche.
    /// </summary>
    [Fact]
    public Task The_cards_share_one_width_and_the_advice_has_one_arrow() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (window, model) = HiddenMaus.Open();
        var maxWidth = (double)window.FindResource("ReadingCardWidth");
        var longText = string.Join(" ", Enumerable.Repeat("Un texte assez long pour passer à la ligne plusieurs fois.", 20));
        var findings = new[]
        {
            new FindingViewModel(TestBench.Finding("M06.court") with { Explanation = "Court." }, "M06", model),
            new FindingViewModel(TestBench.Finding("M06.long") with { Explanation = longText, Advice = "Ouvrez les Paramètres de Windows." }, "M06", model),
        };
        var changes = new[]
        {
            new ChangeViewModel(TestBench.Change("M06.a") with { Description = "Court." }),
            new ChangeViewModel(TestBench.Change("M06.b") with { Description = longText }),
        };

        double[] CardWidths(double available)
        {
            var widths = new List<double>();
            foreach (var (key, items) in new[] { ("FindingCard", findings.Cast<object>().ToArray()), ("ChangeCard", changes.Cast<object>().ToArray()) })
            {
                var panel = new StackPanel();
                foreach (var item in items)
                {
                    panel.Children.Add(new ContentPresenter { Content = item, ContentTemplate = (DataTemplate)window.FindResource(key) });
                }

                panel.Measure(new Size(available, 6000));
                panel.Arrange(new Rect(0, 0, available, 6000));
                panel.UpdateLayout();
                widths.AddRange(panel.Children.OfType<ContentPresenter>().Select(p => Find<Border>(p).First().ActualWidth));
            }

            return [.. widths];
        }

        Assert.All(CardWidths(1600), width => Assert.Equal(maxWidth, width, 1));
        Assert.All(CardWidths(500), width => Assert.Equal(500, width, 1));

        var advice = new ContentPresenter { Content = findings[1], ContentTemplate = (DataTemplate)window.FindResource("FindingCard") };
        advice.Measure(new Size(900, 3000));
        advice.Arrange(new Rect(advice.DesiredSize));
        advice.UpdateLayout();
        var shown = Find<TextBlock>(advice).Select(t => Glossary.GetText(t)).Single(t => t is not null && t.Contains("Ouvrez", StringComparison.Ordinal))!;
        Assert.StartsWith("→ Ouvrez", shown, StringComparison.Ordinal);
        Assert.Equal(1, shown.Count(c => c == '→'));
        await FinishAsync();
    });

    /// <summary>Deux boutons vers deux pages d'une même carte ne portent pas le même nom ; la page « À faire vous-même » nomme aussi les siens.</summary>
    [Fact]
    public Task The_buttons_to_two_web_pages_of_one_card_have_different_names() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (_, model) = HiddenMaus.Open();
        var finding = TestBench.Finding("M08.essai") with
        {
            Advice = "Suivez les étapes : https://support.microsoft.com/kb/5016061",
            Callout = "À faire d'abord : https://support.microsoft.com/fr-fr/windows/essai-de-aide",
        };
        var card = new FindingViewModel(finding, "M08", model);
        Assert.NotEqual(card.OpenLinkName, card.OpenCalloutLinkName);
        Assert.All(new[] { card.OpenLinkName, card.OpenCalloutLinkName }, name => Assert.Contains(card.Title, name, StringComparison.Ordinal));
        Assert.Contains("support.microsoft.com/fr-fr/windows/essai-de-aide", card.OpenCalloutLinkName, StringComparison.Ordinal);

        var row = new SimpleRow(finding.Title, "Pourquoi", advice: finding.Advice) { Finding = finding, SeeFixCommand = new AsyncCommand(() => Task.CompletedTask) };
        Assert.All(new[] { row.OpenLinkName, row.OpenCalloutLinkName, row.OpenSettingsPageName, row.SeeFixName }, name => Assert.Contains(row.Title, name, StringComparison.Ordinal));
        Assert.NotEqual(row.OpenLinkName, row.OpenCalloutLinkName);
        Assert.Equal(4, new[] { row.OpenLinkName, row.OpenCalloutLinkName, row.OpenSettingsPageName, row.SeeFixName }.Distinct(StringComparer.Ordinal).Count());
        await FinishAsync();
    });

    /// <summary>La fenêtre n'est jamais montrée ici : l'événement que Windows enverrait est rejoué.</summary>
    [Fact]
    public Task The_workshop_knows_when_the_window_is_minimized() => maus.RunAsync(async () =>
    {
        HiddenMaus.UseMode(technician: false);
        var (window, model) = HiddenMaus.Open();
        void Change(WindowState state)
        {
            window.WindowState = state;
            typeof(Window).GetMethod("OnStateChanged", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(window, [EventArgs.Empty]);
        }

        Change(WindowState.Minimized);
        Assert.True(model.Workshop.IsWindowMinimized);
        Change(WindowState.Normal);
        Assert.False(model.Workshop.IsWindowMinimized);
        await FinishAsync();
    });

    [Fact]
    public Task No_window_can_appear_on_the_pc_that_runs_these_tests() => maus.RunAsync(() =>
    {
        // Loin de l'écran et sans prendre la main, pour le jour où ce refus ne marcherait plus.
        DisclaimerWindow Window() => new() { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, ShowActivated = false, ShowInTaskbar = false };

        Assert.Throws<WindowRefusedException>(() => Window().Show());
        Assert.Throws<WindowRefusedException>(() => Window().ShowDialog());

        // Une question refusée ne doit pas non plus devenir un message de Windows.
        Assert.Throws<WindowRefusedException>(() => QuestionWindow.Ask("Titre", "Message", QuestionTone.Question));
        Assert.Throws<WindowRefusedException>(() => QuestionWindow.Inform("Titre", "Message", QuestionTone.Information));

        // Chaque refus est aussi noté : une page qui voudrait ouvrir une fenêtre échouerait même si MAUS attrapait l'erreur.
        var refused = maus.Errors.Count;
        maus.Errors.Clear();
        Assert.Equal(4, refused);
        return FinishAsync();
    });

    /// <summary>Une tâche lancée sans être attendue échoue sans rien montrer : l'essai de la page doit pourtant la voir.</summary>
    [Fact]
    public Task An_error_of_a_task_nobody_waits_for_is_reported() => maus.RunAsync(async () =>
    {
        Task.FromException(new InvalidOperationException("panne de la tâche")).Forget("essai");

        var failure = await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(FinishAsync);

        Assert.Contains("panne de la tâche", failure.Message, StringComparison.Ordinal);

        // Signalée une fois : le journal est vidé, l'essai suivant n'en hérite pas.
        await FinishAsync();
    });

    /// <summary>Une page attend une lecture qui a échoué : l'essai donne l'erreur tout de suite, et non « rien n'est arrivé ».</summary>
    [Fact]
    public Task An_error_while_a_page_is_awaited_is_reported_with_its_reason() => maus.RunAsync(async () =>
    {
        Task.FromException(new InvalidOperationException("panne de la lecture")).Forget("essai");

        var failure = await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => UntilAsync(() => false, "la page d'essai"));

        Assert.StartsWith("la page d'essai", failure.Message, StringComparison.Ordinal);
        Assert.Contains("panne de la lecture", failure.Message, StringComparison.Ordinal);
        await FinishAsync();
    });

    /// <summary>MAUS dit l'erreur d'un bouton dans une fenêtre, refusée ici : l'essai doit donner l'erreur, pas seulement ce refus.</summary>
    [Fact]
    public Task An_error_in_the_action_of_a_button_is_reported_with_its_reason() => maus.RunAsync(async () =>
    {
        new AsyncCommand(() => throw new InvalidOperationException("panne du bouton")).Execute(null);

        var failure = await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(FinishAsync);

        Assert.Contains("panne du bouton", failure.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(QuestionWindow), failure.Message, StringComparison.Ordinal);
        await FinishAsync();
    });

    [Theory]
    [InlineData(null, false)]
    [InlineData(-4.0, true)]
    [InlineData(Visibility.Visible, true)]
    public Task A_value_the_property_cannot_use_is_reported_and_an_absent_one_is_not(object? value, bool reported) => maus.RunAsync(async () =>
    {
        var text = new TextBlock();
        text.SetBinding(TextBlock.FontSizeProperty, new Binding("Tag") { Source = new Border { Tag = "lu" }, Converter = new Always(value) });
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        var errors = maus.Errors.ToList();
        maus.Errors.Clear();
        Assert.Equal(reported, errors.Count > 0);
        await FinishAsync();
    });

    /// <summary>Convertisseur qui rend toujours la même valeur.</summary>
    private sealed class Always(object? value) : IValueConverter
    {
        public object? Convert(object? source, Type targetType, object? parameter, CultureInfo culture) => value;

        public object ConvertBack(object? source, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>Un audit qui remplit les pages : un constat de chaque état par module, des corrections et une séance à annuler.</summary>
    private void Prepare(MainViewModel model)
    {
        var bench = maus.Bench;
        bench.Results.Clear();
        bench.Results.AddRange(model.Modules.Select(m => Result(m.Id)));
        bench.Plan.Clear();
        bench.Plan.AddRange([TestBench.Change("M06.a"), TestBench.Change("M06.b", recommended: false), TestBench.Change("M06.c", advanced: true, warning: "Avertissement")]);
        bench.Sessions.Clear();
        bench.Sessions.Add(new JournalSession
        {
            Id = "seance",
            CreatedAt = DateTimeOffset.Now,
            Entries =
            [
                new JournalEntry
                {
                    ChangeId = "M06.a",
                    ModuleId = "M06",
                    ChangeTitle = "Corriger M06.a",
                    Key = SettingKey.Registry("HKCU", @"Software\Essai", "Valeur"),
                    State = EntryState.Applied,
                },
            ],
        });
    }

    private static ModuleResult Result(string module) =>
        new(module, "Module " + module, [.. Enum.GetValues<FindingStatus>().Select(s => TestBench.Finding($"{module}.{s}", s))], TimeSpan.Zero);

    /// <summary>
    /// Ce qu'une page a le droit de demander au moteur en s'ouvrant : des lectures, rien d'autre. Relire la description de l'opération
    /// dans <c>IMausEngine</c> avant d'en ajouter une.
    /// </summary>
    private static readonly HashSet<string> Reads = new(StringComparer.Ordinal)
    {
        "ReadInventoryAsync", "ReadDriversAsync", "DriverBackupsAsync", "SampleSensorsAsync", "ReadProcessesAsync",
        "BrowseJournalAsync", "GetScheduleAsync", "ReadRestorePointsAsync", "LoadPreferencesAsync",
    };

    /// <summary>
    /// Première règle de MAUS : ouvrir une page ne change rien sur le PC. Une opération inconnue échoue ici avec son nom. Ne sont vues
    /// que les demandes au moteur, pas ce que la fenêtre ferait elle-même.
    /// </summary>
    private void AssertOnlyReads(string what)
    {
        var others = maus.Bench.Fake.Calls.ToArray().Distinct().Where(c => !Reads.Contains(c)).ToList();
        Assert.True(others.Count == 0, $"{what} : s'afficher a suffi pour demander au moteur {string.Join(", ", others)}. Une page ne fait que lire tant que la personne n'a rien cliqué : retirer cette demande du code lancé à l'affichage. Si elle ne fait vraiment que lire, l'ajouter à « Reads » (PagesTests.cs).");
    }

    /// <summary>Les sept parties de la fenêtre, puis chaque sous-partie de l'Atelier.</summary>
    private async Task VisitAsync(MainWindow window, MainViewModel model, bool technician, string when)
    {
        maus.Bench.Fake.Calls.Clear();
        for (var tab = MainViewModel.TabHome; tab <= MainViewModel.TabFollow; tab++)
        {
            model.GoToCommand.Execute(tab);
            await ShowAsync(window, $"partie {tab}, {when}");
            Assert.Equal(tab, model.SelectedTab);
        }

        for (var section = WorkshopViewModel.SectionPc; section <= WorkshopViewModel.SectionDrivers; section++)
        {
            var what = $"Atelier, sous-partie {section}, {when}";
            model.GoToCommand.Execute(30 + section);
            Assert.Equal(WorkshopViewModel.Reachable(section, technician), model.Workshop.Section);
            var lists = await FillAsync(model.Workshop, what);
            await ShowAsync(window, what);
            Assert.All(lists, list => AssertRows(window, list, what));
        }

        model.GoToCommand.Execute(MainViewModel.TabHome);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        AssertOnlyReads("Les pages de la fenêtre, " + when);
    }

    /// <summary>Attend les lectures de la sous-partie affichée et rend ses listes, qui doivent montrer le PC inventé.</summary>
    private async Task<IReadOnlyList<IEnumerable>> FillAsync(WorkshopViewModel workshop, string what)
    {
        switch (workshop.Section)
        {
            case WorkshopViewModel.SectionPc:
                await UntilAsync(() => workshop.Components.Count > 0, what);
                return [workshop.Components];
            case WorkshopViewModel.SectionLive:
                await UntilAsync(() => workshop.Live.Samples.Count > 0, what);
                return [workshop.Live.Metrics];
            case WorkshopViewModel.SectionProcesses:
                await UntilAsync(() => workshop.ProcessList.Rows.Count > 0, what);
                workshop.SelectedProcess = workshop.ProcessList.Rows[0];
                return [workshop.ProcessList.Rows];
            case WorkshopViewModel.SectionDrivers:
                await UntilAsync(() => workshop.DriverRows.Count > 0, what);
                workshop.DriversListOpen = true;
                return [workshop.DriverRows, workshop.GraphicsDrivers];
            case WorkshopViewModel.SectionMemory:
                // « Lire la mémoire » commence par lire ce PC et demande un pilote : les barrettes sont données directement à la page.
                if (workshop.MemoryModules.Count == 0)
                {
                    workshop.MemoryModules.Add(new MemoryModuleViewModel(InventedPc.Spd));
                    workshop.LiveTimingBlocks.Add(new TimingBlockViewModel("Timings", null, InventedPc.Spd.Profiles[0].Timings));
                }

                return [workshop.MemoryModules, workshop.LiveTimingBlocks];
            default:
                return [];
        }
    }

    /// <summary>Attend que la page soit remplie ; une erreur arrivée entre-temps est donnée tout de suite, car elle dit pourquoi rien ne vient.</summary>
    private async Task UntilAsync(Func<bool> ready, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!ready())
        {
            await AssertNoProblemAsync(what);
            Assert.True(DateTime.UtcNow < limit, what + " : rien n'est arrivé");
            await Task.Delay(20);
        }
    }

    /// <summary>La première ligne de cette liste est construite, avec son modèle.</summary>
    private static void AssertRows(MainWindow window, IEnumerable list, string what)
    {
        var shown = Find<ItemsControl>((DependencyObject)window.Content).FirstOrDefault(c => ReferenceEquals(c.ItemsSource, list));
        Assert.True(shown?.ItemContainerGenerator.ContainerFromIndex(0) is FrameworkElement { ActualHeight: > 0 }, $"{what} : liste vide ou pas affichée ({list.GetType()})");
    }

    /// <summary>
    /// Toutes les lignes de la liste liée à ce chemin sont construites, avec leur modèle. La liste est cherchée par sa liaison : MAUS
    /// refait certaines listes à chaque lecture, comme le classement du benchmark.
    /// </summary>
    private static void AssertRows(MainWindow window, string path, int count)
    {
        var shown = Find<ItemsControl>((DependencyObject)window.Content).Where(c => BindingOperations.GetBinding(c, ItemsControl.ItemsSourceProperty)?.Path.Path == path).ToList();
        Assert.True(shown.Count == 1, $"{shown.Count} liste(s) de la page affichée ont « {path} » pour ItemsSource, au lieu d'une");
        Assert.True(shown[0].Items.Count == count, $"« {path} » : {shown[0].Items.Count} ligne(s) au lieu de {count}");
        for (var i = 0; i < count; i++)
        {
            Assert.True(shown[0].ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement { ActualHeight: > 0 }, $"« {path} » : la ligne {i} n'est pas construite, la liste est cachée ou hors de la page");
        }
    }

    /// <summary>Mesure et place le contenu de la fenêtre, comme à l'écran mais sans l'afficher, puis laisse WPF finir.</summary>
    private Task ShowAsync(Window window, string what) => ShowAsync(window, what, new Size(1240, 960));

    private async Task ShowAsync(Window window, string what, Size size)
    {
        var content = (FrameworkElement)window.Content;
        try
        {
            for (var pass = 0; pass < 2; pass++)
            {
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
                foreach (var folded in Find<Expander>(content).ToList())
                {
                    folded.SetCurrentValue(Expander.IsExpandedProperty, true);
                }

                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
        }
        catch (Exception ex)
        {
            Assert.Fail(what + " : " + ex);
        }

        await AssertNoProblemAsync(what);

        // La page demandée est vraiment construite, pas seulement choisie.
        foreach (var tabs in Find<TabControl>(content))
        {
            if (tabs.SelectedItem is TabItem { Content: FrameworkElement page })
            {
                Assert.True(VisualTreeHelper.GetParent(page) is not null && page.ActualHeight > 0, what + " : page vide");
            }
        }
    }

    /// <summary>Texte agrandi à 150 % : une fenêtre de 1240 points n'en a plus que 827. Les cases passent à la ligne, aucun mot n'est coupé.</summary>
    private async Task AssertEnlargedTextStaysWholeAsync(Window window, string what)
    {
        await ShowAsync(window, what + ", texte agrandi", new Size(827, 900));
        var cut = PageChecks.Of((FrameworkElement)window.Content).Where(r => r.Kind is PageChecks.Cut or PageChecks.BrokenWord).Select(r => $"[{r.Kind}] {r.Detail}").ToList();
        Assert.True(cut.Count == 0, what + ", texte agrandi :\n" + string.Join('\n', cut));
    }

    /// <summary>Aucune erreur, même notée sans être montrée, et Windows n'a créé aucune fenêtre : tout est resté dans la mémoire de ce processus.</summary>
    private async Task FinishAsync()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await AssertNoProblemAsync("fin de l'essai");
        Assert.DoesNotContain(Application.Current.Windows.OfType<Window>(), w => new WindowInteropHelper(w).Handle != IntPtr.Zero);
    }

    /// <summary>Échoue avec toutes les erreurs en entier : dans une liste, xUnit coupe chaque texte à cinquante caractères.</summary>
    private async Task AssertNoProblemAsync(string what)
    {
        if (!maus.HasProblems)
        {
            return;
        }

        // Une autre tâche finit peut-être d'écrire le journal.
        await Task.Delay(200);
        Assert.Fail(what + " : une erreur est arrivée dans MAUS, et la personne verrait une page vide, incomplète ou un message d'erreur. Corriger le code nommé ci-dessous ou, si le faux moteur n'a pas de réponse pour cette demande, la lui donner dans HiddenMaus.Prepare." + Environment.NewLine + maus.TakeProblems());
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
}
