using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Maus.App.Appearance;
using Maus.App.Tests;
using Maus.App.ViewModels;
using Maus.App.ViewModels.Workshop;
using Maus.App.Views;
using Maus.App.Views.Follow;
using Maus.Core;
using Maus.Core.Hardware;
using Maus.Core.Localization;
using Maus.Core.Modules.M20Software;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Benchmark;

namespace Maus.App.Pages.Tests;

/// <summary>
/// Les pages de MAUS en images, pour les relire à l'œil. Rien n'est dessiné ni écrit sans la variable <c>MAUS_PAGES_IMAGES</c>.
/// Mode d'emploi : <c>docs/guides/images-des-pages.md</c>.
/// </summary>
public sealed partial class PagesTests
{
    [Fact]
    public Task Images_of_every_page_are_drawn_when_a_folder_is_given()
    {
        if (PageImageRequest.Read(Environment.GetEnvironmentVariable) is not { } request)
        {
            return Task.CompletedTask;
        }

        return maus.RunAsync(async () =>
        {
            var culture = (CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture, CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
            var snapshot = maus.Bench.Snapshot;
            var store = BenchmarkHistoryStore.CreateDefault();
            Assert.StartsWith(maus.DataFolder, store.FilePath, StringComparison.OrdinalIgnoreCase);
            var images = new PageImages(
                Path.Combine(request.Folder, $"{request.Language}-{(request.Theme == ThemeChoice.Dark ? "sombre" : "clair")}-{request.Size.Width:0}x{request.Size.Height:0}"),
                PageImages.WordsOfThisPc());
            EmptyPastWindows();

            // L'accueil se compare au dernier audit gardé : sans celui d'un autre essai, il s'ouvre comme la première fois.
            // Lancé seul, cet essai arrive avant que MAUS ait créé son dossier.
            var data = Path.GetDirectoryName(store.FilePath)!;
            Directory.CreateDirectory(data);
            File.Delete(Path.Combine(data, "audit-snapshots.json"));
            try
            {
                Texts.UseWithCulture(request.Language);
                foreach (var run in InventedPc.BenchmarkRuns)
                {
                    store.Add(run);
                }

                await DrawMainWindowAsync(images, request);
                await DrawOtherWindowsAsync(images);
                images.WriteRemarks();
                Assert.True(images.Refused.Count == 0, "Ces pages montrent quelque chose de ce PC : leur image n'a pas été écrite. Leur donner une donnée inventée (InventedPc.cs, UseInventedPc) : " + string.Join(" ; ", images.Refused));
                await FinishAsync();
            }
            finally
            {
                Texts.Use("fr");
                (CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture, CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = culture;
                EmptyPastWindows();
                HiddenMaus.UseMode(technician: false);
                maus.Bench.Snapshot = snapshot;
                File.Delete(store.FilePath);
            }
        });
    }

    [Fact]
    public void Nothing_is_drawn_without_a_folder_and_a_wrong_choice_is_named()
    {
        static PageImageRequest? Read(params (string Name, string Value)[] variables) =>
            PageImageRequest.Read(name => variables.FirstOrDefault(v => v.Name == name).Value);
        var folder = (PageImageRequest.FolderVariable, @"X:\Images");

        Assert.Null(Read());
        Assert.Null(Read((PageImageRequest.FolderVariable, string.Empty), (PageImageRequest.LanguageVariable, "de")));
        Assert.Equal(new PageImageRequest(@"X:\Images", "fr", ThemeChoice.Dark, new Size(1240, 820)), Read(folder));
        Assert.Equal(
            new PageImageRequest(@"X:\Images", "pt-BR", ThemeChoice.Light, new Size(960, 4000)),
            Read(folder, (PageImageRequest.LanguageVariable, "pt-BR"), (PageImageRequest.ThemeVariable, "clair"), (PageImageRequest.SizeVariable, "960x4000")));

        Assert.Contains("chemin complet", Assert.Throws<ArgumentException>(() => Read((PageImageRequest.FolderVariable, "Images"))).Message, StringComparison.Ordinal);
        foreach (var name in new[] { PageImageRequest.LanguageVariable, PageImageRequest.ThemeVariable, PageImageRequest.SizeVariable })
        {
            Assert.StartsWith(name, Assert.Throws<ArgumentException>(() => Read(folder, (name, "essai"))).Message, StringComparison.Ordinal);
        }
    }

    /// <summary>Un texte de chaque sorte, et des textes sans défaut : les remarques nomment les uns et se taisent sur les autres.</summary>
    [Fact]
    public Task The_checks_of_a_page_name_what_the_eye_misses() => maus.RunAsync(async () =>
    {
        var page = new StackPanel();
        page.Children.Add(new TextBlock { Text = "Texte entier" });
        page.Children.Add(new Border { Width = 60, Height = 8, HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = "Texte trop haut" } });
        page.Children.Add(new TextBlock { Text = "Texte raccourci faute de place", Width = 60, TextTrimming = TextTrimming.CharacterEllipsis });
        page.Children.Add(new TextBlock { Text = "Texte raccourci avec son aide", Width = 60, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = "Texte raccourci avec son aide" });
        page.Children.Add(new TextBlock { Name = "Vide", MinHeight = 20 });
        page.Children.Add(new TextBlock { Text = "Anticonstitutionnellement", Width = 100, TextWrapping = TextWrapping.Wrap });
        page.Children.Add(new TextBlock { Text = "Question ?", Width = 62, TextWrapping = TextWrapping.Wrap });
        page.Children.Add(new TextBlock { Text = "Voir « Question", Width = 74, TextWrapping = TextWrapping.Wrap });
        page.Children.Add(new TextBlock { Text = "Texte qui passe à la ligne sans défaut", Width = 90, TextWrapping = TextWrapping.Wrap });
        page.Children.Add(new TextBlock { Inlines = { new Run("Deux lignes"), new LineBreak(), new Run("voulues") }, TextWrapping = TextWrapping.Wrap });
        page.Children.Add(new TextBlock { Name = "Cache", MinHeight = 20, Visibility = Visibility.Collapsed });
        page.Children.Add(new ScrollViewer { Height = 30, Content = new StackPanel { Children = { new TextBlock { Text = "Plus bas", Margin = new Thickness(0, 60, 0, 0) } } } });
        Place(page, new Size(400, 400));

        var remarks = PageChecks.Of(page);

        Assert.Equal(
            [PageChecks.Cut, PageChecks.Shortened, PageChecks.ShortenedWithTip, PageChecks.Empty, PageChecks.BrokenWord, PageChecks.LonelySign],
            remarks.Select(r => r.Kind).Distinct());
        Assert.Contains("Texte trop haut", Assert.Single(remarks, r => r.Kind == PageChecks.Cut).Detail, StringComparison.Ordinal);
        Assert.Contains("|", Assert.Single(remarks, r => r.Kind == PageChecks.BrokenWord).Detail, StringComparison.Ordinal);
        Assert.Equal(["« Question |? »", "« Voir « |Question »"], remarks.Where(r => r.Kind == PageChecks.LonelySign).Select(r => r.Detail));
        Assert.Contains("faute de place", Assert.Single(remarks, r => r.Kind == PageChecks.Shortened).Detail, StringComparison.Ordinal);
        Assert.StartsWith("Vide, après", Assert.Single(remarks, r => r.Kind == PageChecks.Empty).Detail, StringComparison.Ordinal);
        await FinishAsync();
    });

    /// <summary>Une image a la taille de sa page, marges comprises, et n'est pas refaite si rien n'a bougé ; une page qui nomme ce PC n'en a pas, et le mot n'est pas répété.</summary>
    [Fact]
    public Task A_page_that_names_this_pc_is_not_drawn() => maus.RunAsync(async () =>
    {
        var folder = Path.Combine(maus.DataFolder, "images-essai");
        try
        {
            var images = new PageImages(folder, new Dictionary<string, string> { ["Exemple-7"] = "nom du PC" });
            Border Page(string text)
            {
                var page = new Border { Margin = new Thickness(10), Child = new TextBlock { Text = text } };
                Place(page, new Size(200, 100));
                return page;
            }

            images.Save("ordinaire", Page("Exemple-70 et Exemple"), Brushes.Black);
            images.Save("pareille", Page("Exemple-70 et Exemple"), Brushes.Black);
            images.Save("nomme", Page("Voici exemple-7."), Brushes.Black);
            images.WriteRemarks();

            Assert.Equal(["controles.txt", "ordinaire.png"], Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            Assert.Equal("nomme : nom du PC", Assert.Single(images.Refused));
            using var file = File.OpenRead(Path.Combine(folder, "ordinaire.png"));
            var drawn = BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Assert.Equal((200, 100), (drawn.PixelWidth, drawn.PixelHeight));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        await FinishAsync();
    });

    /// <summary>Sans le nom du processeur, Windows n'a pas répondu : aucune image n'est faite sans la recherche des noms de ce PC.</summary>
    [Fact]
    public void The_names_of_this_pc_are_needed_before_any_image()
    {
        static IReadOnlyDictionary<string, string> Read(HardwareProfile hardware) => PageImages.WordsOf("Compte", "Exemple-7", "26200.1", hardware);
        var hardware = new HardwareProfile { Cpu = new CpuInfo("Processeur 7", HardwareVendor.Other, 8, 16), BoardProduct = "Carte 7", Model = "X", Gpus = [new GpuInfo("Graphique 7", HardwareVendor.Other, null, null, string.Empty, false)] };

        Assert.Equal(["26200.1", "Carte 7", "Compte", "Exemple-7", "Graphique 7", "Processeur 7"], Read(hardware).Keys.Order(StringComparer.Ordinal));
        Assert.Contains("processeur", Assert.Throws<InvalidOperationException>(() => Read(hardware with { Cpu = CpuInfo.Unknown })).Message, StringComparison.Ordinal);
    }

    /// <summary>Une fenêtre à onglets les montre tous ; une autre n'a qu'une image, sous son nom seul.</summary>
    [Fact]
    public Task Every_tab_of_a_window_has_its_image() => maus.RunAsync(async () =>
    {
        var settings = new SettingsWindow(new SettingsViewModel(new MemoryPreferencesStore()));
        var tabs = Find<TabControl>((DependencyObject)settings.Content).Single();
        List<(string Name, int Tab)> seen = [];
        foreach (var name in TabsOf(settings))
        {
            seen.Add((name, tabs.SelectedIndex));
        }

        Assert.Equal([("fenetre-SettingsWindow-1", 0), ("fenetre-SettingsWindow-2", 1), ("fenetre-SettingsWindow-3", 2)], seen);
        Assert.Equal(["fenetre-AboutWindow"], TabsOf(new AboutWindow()));
        await FinishAsync();
    });

    /// <summary>L'accueil à chacune de ses étapes, puis toutes les parties de la fenêtre, sans puis avec le mode technicien.</summary>
    private async Task DrawMainWindowAsync(PageImages images, PageImageRequest request)
    {
        UseLook(request.Theme, technician: false);
        var (window, model) = HiddenMaus.Open();
        UseInventedPc(model);
        var home = model.SimpleHome;
        Task Draw(string name) => DrawAsync(images, name, window, request.Size);

        await Draw("accueil-premiere-fois");
        home.LastTest = InventedPc.LastTest;
        await Draw("accueil");

        // Le lendemain d'une réparation, avant le redémarrage : la date des corrections et le rappel, sous le gros bouton.
        var pending = typeof(MainViewModel).GetField("_restartPendingSince", BindingFlags.Instance | BindingFlags.NonPublic)!;
        pending.SetValue(model, InventedPc.LastTest);
        (home.LastFix, home.RestartNote) = (InventedPc.LastTest, model.RestartPendingNote);
        await Draw("accueil-lendemain");
        pending.SetValue(model, null);
        (home.LastFix, home.RestartNote) = (null, null);
        home.BeginTest(canStop: true);
        home.ReportProgress([true, true, false, false, false], 45);
        await Draw("accueil-test");
        home.Reset();

        Prepare(model);
        await InventedPc.AuditAsync(maus.Bench);
        await maus.Engine.EnsureElevatedAsync(CancellationToken.None);
        Assert.True(await model.RunAuditAsync(), model.StatusText);
        await Draw("accueil-constat");
        pending.SetValue(model, InventedPc.LastTest);
        home.RestartNote = model.RestartPendingNote;
        await Draw("accueil-constat-lendemain");
        pending.SetValue(model, null);
        home.RestartNote = null;
        home.RepairCommand.Execute(null);
        await UntilAsync(() => home.Step == SimpleStep.Confirm, "accueil, feuille des réparations");
        await Draw("accueil-reparer");
        home.BackCommand.Execute(null);
        home.OptimizeCommand.Execute(null);
        await UntilAsync(() => home.Step == SimpleStep.Confirm, "accueil, feuille des optimisations");
        await Draw("accueil-optimiser");
        home.BackCommand.Execute(null);
        home.DoItYourselfCommand.Execute(null);
        await Draw("accueil-a-faire");
        home.ShowDone(Maus.Core.Simple.SimpleFamily.Repair, 2, 0, canUndo: true);
        await Draw("accueil-fait");
        home.BackToResults(null);
        home.MoreToolsCommand.Execute(null);

        // Les cartes du Suivi se remplissent en s'affichant : une page jumelle, reliée à une fenêtre qui ne reçoit que des messages, le fait.
        model.CrashTimelineSource = _ => InventedPc.Crashes;
        model.ReadCrashTimelineCommand.Execute(null);
        using (new HwndSource(new HwndSourceParameters("images") { WindowStyle = 0, ParentWindow = new IntPtr(-3) }) { RootVisual = new FollowPage { DataContext = model } })
        {
            await UntilAsync(() => model.HasCrashTimelineLines && model.QuietWeekHeadline.Length > 0 && model.WindowsUndidSummary.Length > 0, "Suivi, lecture des cartes");
        }

        foreach (var technician in new[] { false, true })
        {
            UseLook(request.Theme, technician);
            var mode = technician ? "technicien-" : string.Empty;
            foreach (var (tab, name) in Parts)
            {
                model.GoToCommand.Execute(tab);
                if (tab == MainViewModel.TabBenchmark)
                {
                    await UntilAsync(() => model.Workshop.HasBenchmark, "Benchmark, lecture de l'historique");
                }

                await Draw(mode + name);
            }

            for (var section = WorkshopViewModel.SectionPc; section <= WorkshopViewModel.SectionDrivers; section++)
            {
                if (WorkshopViewModel.Reachable(section, technician) != section)
                {
                    continue;
                }

                model.GoToCommand.Execute(30 + section);
                await FillAsync(model.Workshop, "Atelier, sous-partie " + section);
                await FillWithInventedPcAsync(model.Workshop);
                if (section != WorkshopViewModel.SectionTests)
                {
                    await Draw($"{mode}atelier-{Sections[section]}");
                    continue;
                }

                // Les tests ne montrent qu'une famille à la fois : une image pour chacune.
                for (var family = WorkshopViewModel.FamilyCpu; family <= WorkshopViewModel.FamilyDevices; family++)
                {
                    model.Workshop.ShowTestFamily(family);
                    await UntilAsync(() => family != WorkshopViewModel.FamilyDisk || model.Workshop.Drive is not null, "Tests, lecture des lecteurs");
                    await Draw($"{mode}atelier-{Sections[section]}-{TestFamilies[family]}");
                }
            }
        }

        model.GoToCommand.Execute(MainViewModel.TabHome);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Dix des vingt fenêtres de MAUS ; `docs/guides/images-des-pages.md` nomme celles qui ne sont pas dessinées.</summary>
    private async Task DrawOtherWindowsAsync(PageImages images)
    {
        // La surveillance montre les mesures de l'Atelier et des journaux de Windows vides : aucun n'est lu sur ce PC.
        var model = HiddenMaus.Open().Model;
        UseInventedPc(model);
        using var read = new ManualResetEventSlim(initialState: true);
        using var monitor = new MonitorViewModel(model.Workshop, new HeldLogs(read));
        await monitor.StartAsync();
        await UntilAsync(() => monitor.Groups.Count > 0, "surveillance, première mesure");
        Window[] windows =
        [
            new AboutWindow(),
            new DisclaimerWindow(),
            Hidden<ElevationOfferWindow>(),
            new LaptopChoiceWindow(),
            new MonitorWindow(monitor, onTop: false, _ => { }),
            new QuestionWindow("MAUS", ["Message d'essai."], "Continuer ?", QuestionTone.Question, "Oui", "Non", yesIsDefault: false),
            new ScoreWindow(HealthScore.Explain(maus.Bench.Results)),
            new SettingsWindow(new SettingsViewModel(new MemoryPreferencesStore()) { Weekly = model }),
            new SoftwareUpdatesWindow([new SoftwareUpdate("Logiciel d'essai", "Editeur.Logiciel", "1.0", "1.1")]),
            new WelcomeWindow(offerModes: true),
        ];
        foreach (var window in windows)
        {
            foreach (var name in TabsOf(window))
            {
                await DrawAsync(images, name, window, SizeOf(window), whole: true);
            }
        }
    }

    /// <summary>Le nom de chaque image d'une fenêtre : une seule, ou une par onglet, choisi avant que son nom soit rendu.</summary>
    private static IEnumerable<string> TabsOf(Window window)
    {
        var name = "fenetre-" + window.GetType().Name;
        if (Find<TabControl>((DependencyObject)window.Content).FirstOrDefault() is not { } tabs)
        {
            yield return name;
            yield break;
        }

        for (var tab = 0; tab < tabs.Items.Count; tab++)
        {
            tabs.SelectedIndex = tab;
            yield return $"{name}-{tab + 1}";
        }
    }

    /// <summary>Une image de la page comme elle s'ouvre, puis une autre avec ses parties repliées ouvertes, s'il y en a.</summary>
    /// <param name="whole">Une fenêtre qui défile a une image de plus, assez haute pour montrer tout son contenu.</param>
    private async Task DrawAsync(PageImages images, string name, Window window, Size size, bool whole = false)
    {
        var content = (FrameworkElement)window.Content;

        // Le fond et la couleur du texte d'une fenêtre viennent du thème, qui ne les pose qu'à l'affichage.
        window.SetResourceReference(Control.ForegroundProperty, "TextFillColorPrimaryBrush");
        var background = (Brush)Application.Current.FindResource("ApplicationBackgroundBrush");
        await SettleAsync(content, size);
        await AssertNoProblemAsync(name);
        images.Save(name, content, background);
        if (whole && HiddenBelow(content) is > 0 and var hidden)
        {
            await SettleAsync(content, new Size(size.Width, size.Height + hidden));
            images.Save(name + "-entiere", content, background);
        }

        var folded = Find<Expander>(content).Where(e => !e.IsExpanded && e.ActualHeight > 0).ToList();
        if (folded.Count == 0)
        {
            return;
        }

        // Le thème de Windows fait glisser la partie qui s'ouvre, même avec les animations de MAUS coupées : l'image attend qu'elle soit en place.
        folded.ForEach(e => e.SetCurrentValue(Expander.IsExpandedProperty, true));
        content.UpdateLayout();
        await Task.Delay(TimeSpan.FromMilliseconds(600));
        await SettleAsync(content, size);
        if (whole)
        {
            await SettleAsync(content, new Size(size.Width, size.Height + HiddenBelow(content)));
        }

        await AssertNoProblemAsync(name + ", parties dépliées");
        images.Save(name + "-deplie", content, background);
        folded.ForEach(e => e.SetCurrentValue(Expander.IsExpandedProperty, false));
    }

    /// <summary>Les fenêtres des essais finis restent connues de WPF. Vidées, elles n'ont pas à refaire leurs listes au changement de thème.</summary>
    private static void EmptyPastWindows()
    {
        foreach (var window in Application.Current.Windows.OfType<Window>())
        {
            window.Content = null;
        }
    }

    private static async Task SettleAsync(FrameworkElement content, Size size)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            Place(content, size);

            // Une partie dépliée fait descendre une longue liste : chaque image commence en haut.
            foreach (var scroll in Find<ScrollViewer>(content))
            {
                scroll.ScrollToTop();
            }

            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }

        content.UpdateLayout();
    }

    /// <summary>La hauteur qui manque à la page pour ne plus défiler.</summary>
    private static double HiddenBelow(FrameworkElement content) => Find<ScrollViewer>(content).Select(s => s.ScrollableHeight).DefaultIfEmpty().Max();

    private static void Place(FrameworkElement content, Size size)
    {
        content.Measure(size);
        content.Arrange(new Rect(double.IsInfinity(size.Height) ? new Size(size.Width, content.DesiredSize.Height) : size));
        content.UpdateLayout();
    }

    /// <summary>La taille d'ouverture de la fenêtre, sans les bords que Windows ajoute ; sans hauteur, celle de son contenu.</summary>
    private static Size SizeOf(Window window) => new(
        double.IsNaN(window.Width) ? Math.Min(window.MaxWidth, 640) : window.Width - 16,
        double.IsNaN(window.Height) || window.SizeToContent is SizeToContent.Height or SizeToContent.WidthAndHeight ? double.PositiveInfinity : window.Height - 39);

    /// <summary>Ce que MAUS lit lui-même, sans passer par le moteur : lecteurs, Corbeille, cartes graphiques, batterie et version de Windows sont inventés.</summary>
    private static void UseInventedPc(MainViewModel model)
    {
        model.ReadHasBattery = () => true;
        model.ReadWindowsBuild = () => InventedPc.WindowsBuild;
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var workshop = model.Workshop;
        typeof(WorkshopViewModel).GetProperty(nameof(WorkshopViewModel.ReadDrives), any)!.SetValue(workshop, InventedPc.Drives);
        typeof(WorkshopViewModel).GetProperty(nameof(WorkshopViewModel.ReadRecycleBin), any)!.SetValue(workshop, InventedPc.RecycleBin);
        typeof(WorkshopViewModel).GetProperty(nameof(WorkshopViewModel.GpuProvider), any)!.SetValue(workshop, new InventedPc.GraphicsMemory());
        typeof(WorkshopViewModel).GetProperty(nameof(WorkshopViewModel.HasOwnBattery), any)!.SetValue(workshop, new Func<bool>(() => true));
    }

    /// <summary>Les listes qu'une action remplit : un diagnostic, des résultats de test et une analyse de l'espace, tous inventés.</summary>
    private async Task FillWithInventedPcAsync(WorkshopViewModel workshop)
    {
        switch (workshop.Section)
        {
            case WorkshopViewModel.SectionProcesses when workshop.ProcessList.Causes.Count == 0:
                workshop.ProcessList.Causes.Add(new CauseViewModel("Cause d'essai", "Explication d'essai", "Voir le module d'essai", new AsyncCommand(() => { })));
                break;
            case WorkshopViewModel.SectionTests when !workshop.HasScores:
                await UntilAsync(() => workshop.VramAdapters.Count > 0, "Tests, lecture des cartes graphiques");
                break;
            case WorkshopViewModel.SectionStorage when !workshop.HasLargestFiles:
                maus.Bench.Fake.Answers["ScanSpaceAsync"] = _ => InventedPc.Space();
                await UntilAsync(() => workshop.Drive is not null, "Stockage, lecture des lecteurs");
                workshop.ScanCommand.Execute(null);
                await UntilAsync(() => workshop.HasLargestFiles && workshop.IsNotScanning, "Stockage, fin de l'analyse");
                await UntilAsync(() => workshop.SpaceLines[0].Size != Texts.T("Taille : pas encore lue."), "Stockage, lecture de la Corbeille");
                break;
            default:
                break;
        }
    }

    /// <summary>La couleur de MAUS, et non celle de ce PC (sa marque de carte graphique, ou la couleur choisie dans Windows).</summary>
    private static void UseLook(ThemeChoice theme, bool technician) =>
        AppearanceManager.Apply(UserPreferences.Default with { Theme = theme, Accent = AccentChoice.Maus, Animations = AnimationChoice.Off, TechnicianMode = technician });

    /// <summary>Le nom de chaque partie de la fenêtre dans les fichiers. L'accueil a déjà ses images ; l'Atelier en a une par sous-partie.</summary>
    private static readonly (int Tab, string Name)[] Parts =
    [
        (MainViewModel.TabHome, "accueil-complet"),
        (MainViewModel.TabFindings, "constats"),
        (MainViewModel.TabFixes, "corrections"),
        (MainViewModel.TabHistory, "historique"),
        (MainViewModel.TabBenchmark, "benchmark"),
        (MainViewModel.TabFollow, "suivi"),
    ];

    private static readonly string[] Sections = ["mon-pc", "en-direct", "processus", "tests", "stockage", "memoire", "pilotes"];

    private static readonly string[] TestFamilies = ["processeur", "memoire-vive", "carte-graphique", "disque", "reseau", "appareils"];
}
