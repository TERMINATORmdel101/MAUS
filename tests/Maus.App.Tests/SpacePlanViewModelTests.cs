using Maus.App.ViewModels;
using Maus.App.ViewModels.Workshop;
using Maus.Core.Platform;
using Maus.Core.Workshop;
using Maus.Tests;

namespace Maus.App.Tests;

/// <summary>« Je n'ai plus de place » sur la page Stockage : les cinq lignes, leurs boutons, et ce que la dernière analyse leur apprend.</summary>
public sealed class SpacePlanViewModelTests
{
    private const string Profile = @"X:\Users\personne";

    /// <summary>L'écran met une espace insécable avant « : » : le test lit une espace ordinaire.</summary>
    private static string Plain(string text) => text.Replace('\u00A0', ' ').Replace('\u202F', ' ');

    private static Task Call(WorkshopViewModel workshop, string method) =>
        (Task)typeof(WorkshopViewModel).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(workshop, null)!;

    private static async Task Until(Func<bool> done)
    {
        for (var wait = 0; wait < 500 && !done(); wait++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    private static SpaceReport Report()
    {
        var root = new SpaceNode { Path = @"X:\", Name = "X:", Bytes = 100L << 30 };
        var users = new SpaceNode { Path = @"X:\Users", Name = "Users", Bytes = 10L << 30, Parent = root };
        var person = new SpaceNode { Path = Profile, Name = "personne", Bytes = 9L << 30, Parent = users };
        person.Folders.Add(new SpaceNode { Path = Profile + @"\Downloads", Name = "Downloads", Bytes = 3L << 30, Parent = person });
        users.Folders.Add(person);
        root.Folders.Add(users);
        return new SpaceReport(root, [new(Profile + @"\Videos\film.mkv", "film.mkv", 4L << 30), new(@"X:\hiberfil.sys", "hiberfil.sys", 8L << 30)], 12, 3, 0, TimeSpan.FromSeconds(2));
    }

    private static WorkshopViewModel Open(TestBench bench, List<SpaceAction>? opened = null) => new((_, _) => true, bench.Store)
    {
        ReadDrives = () => [],
        ReadRecycleBin = () => new RecycleBinContent(2L << 30, 40),
        ProfileFolder = Profile,
        OpenSpacePlace = action => opened?.Add(action),
    };

    [Fact]
    public void The_page_shows_five_lines_and_the_recycle_bin_is_read_when_the_page_opens() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = Open(bench);

        // Rien n'a encore été demandé à Windows : la ligne ne dit pas qu'il n'a pas répondu.
        Assert.Equal("Taille : pas encore lue.", Plain(workshop.SpaceLines[0].Size));

        workshop.Section = WorkshopViewModel.SectionStorage;
        workshop.IsActive = true;
        await Until(() => Plain(workshop.SpaceLines[0].Size) == "Taille : 2 Go.");

        Assert.Equal(5, workshop.SpaceLines.Count);
        Assert.Equal("Taille : 2 Go.", Plain(workshop.SpaceLines[0].Size));
        Assert.StartsWith("Ce que vous perdez", workshop.SpaceLines[0].Loss, StringComparison.Ordinal);
        Assert.All(workshop.SpaceLines, l => Assert.False(string.IsNullOrWhiteSpace(l.ButtonName)));
    });

    /// <summary>
    /// Vidée avec le bouton de la page, puis retour dans MAUS : la ligne suit. Rien n'a changé : la liste n'est pas refaite, le clavier garde
    /// sa place. Sur une autre page, la Corbeille n'est pas relue.
    /// </summary>
    [Fact]
    public void Coming_back_to_maus_reads_the_recycle_bin_again() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var content = new RecycleBinContent(2L << 30, 40);
        var reads = 0;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            ReadDrives = () => [],
            ReadRecycleBin = () =>
            {
                Interlocked.Increment(ref reads);
                return content;
            },
            ProfileFolder = Profile,
        };
        await workshop.RefreshRecycleBinAsync();
        Assert.Equal(0, reads); // la page n'a pas encore été ouverte

        workshop.Section = WorkshopViewModel.SectionStorage;
        workshop.IsActive = true;
        await Until(() => Plain(workshop.SpaceLines[0].Size) == "Taille : 2 Go.");
        var remade = 0;
        workshop.PropertyChanged += (_, e) => remade += e.PropertyName == nameof(WorkshopViewModel.SpaceLines) ? 1 : 0;

        await workshop.RefreshRecycleBinAsync();
        Assert.Equal((2, 0), (reads, remade));

        content = new RecycleBinContent(0, 0);
        await workshop.RefreshRecycleBinAsync();
        Assert.Equal((3, 1), (reads, remade));
        Assert.DoesNotContain("2 Go", Plain(workshop.SpaceLines[0].Size), StringComparison.Ordinal);

        workshop.Section = WorkshopViewModel.SectionPc;
        await workshop.RefreshRecycleBinAsync();
        Assert.Equal(3, reads);
    });

    /// <summary>Une Corbeille lente ne retarde ni la liste des lecteurs, ni les tests qui s'en servent : elle est lue après, et seulement sur la page Stockage.</summary>
    [Fact]
    public void The_recycle_bin_is_read_after_the_drives_and_only_on_the_storage_page() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var order = new List<string>();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            ReadDrives = () =>
            {
                lock (order)
                {
                    order.Add("lecteurs");
                }

                return [];
            },
            ReadRecycleBin = () =>
            {
                lock (order)
                {
                    order.Add("corbeille");
                }

                return new RecycleBinContent(1, 1);
            },
            ProfileFolder = Profile,
        };

        await Call(workshop, "ReadDrivesAsync");
        Assert.Equal(["lecteurs"], order);

        workshop.Section = WorkshopViewModel.SectionStorage;
        workshop.IsActive = true;
        await Until(() => order.Contains("corbeille"));

        Assert.True(order.IndexOf("lecteurs") < order.IndexOf("corbeille"));
    });

    [Fact]
    public void An_unanswered_recycle_bin_is_told_apart_from_one_not_asked() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { ReadDrives = () => [], ReadRecycleBin = () => null, ProfileFolder = Profile };
        workshop.Section = WorkshopViewModel.SectionStorage;
        workshop.IsActive = true;
        await Until(() => Plain(workshop.SpaceLines[0].Size) == "Taille : Windows ne l'a pas donnée.");
    });

    [Fact]
    public void The_buttons_open_a_place_and_never_delete() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        List<SpaceAction> opened = [];
        using var workshop = Open(bench, opened);
        workshop.Stop();

        foreach (var line in workshop.SpaceLines.Where(l => l.HasButton))
        {
            line.Command!.Execute(null);
        }

        // Le bouton « Analyser » ne lance que l'analyse déjà proposée : aucun lecteur choisi ici, donc rien ne part.
        Assert.Equal([SpaceAction.OpenRecycleBin, SpaceAction.OpenDownloads, SpaceAction.OpenCleanupPage, SpaceAction.OpenInstalledApps], opened);
        Assert.Equal(5, workshop.SpaceLines.Count(l => l.HasButton));
        return Task.CompletedTask;
    });

    [Fact]
    public void An_analysis_fills_the_downloads_size_and_the_personal_files_and_the_button_disappears() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = Open(bench);
        workshop.Stop();
        workshop.Drive = new TestOption<string>("X:", @"X:\");
        Assert.Contains("pas encore comptée", Plain(workshop.SpaceLines[1].Size), StringComparison.Ordinal);
        Assert.True(workshop.SpaceLines[3].HasButton);
        var changed = new List<string?>();
        workshop.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        bench.Fake.Answers["ScanSpaceAsync"] = _ => Report();

        await Call(workshop, "ScanAsync");

        Assert.Contains(nameof(WorkshopViewModel.SpaceLines), changed);
        Assert.Equal("Taille : 3 Go.", Plain(workshop.SpaceLines[1].Size));
        var largest = workshop.SpaceLines[3];
        Assert.False(largest.HasButton);
        Assert.Equal("film.mkv", Assert.Single(largest.Files).Name);
        Assert.Equal("4 Go", largest.Files[0].Size);

        // La carte dit de lire ce que Windows propose avant de cocher : la phrase du haut le dit aussi, sans rien promettre.
        Assert.Contains("lisez ce qu'il propose avant de cocher", workshop.ScanStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("sans risque", workshop.ScanStatus, StringComparison.Ordinal);
    });

    /// <summary>La consigne s'affiche devant l'explication ; un fichier que MAUS ne connaît pas n'a ni l'une ni l'autre.</summary>
    [Fact]
    public void A_known_file_says_first_what_to_do_with_it()
    {
        var known = new SpaceEntryViewModel("pagefile.sys", @"X:\pagefile.sys", 1, 1, false, SpaceHints.Describe(@"X:\pagefile.sys"), null);
        var other = new SpaceEntryViewModel("film.mkv", @"X:\film.mkv", 1, 1, false, SpaceHints.Describe(@"X:\film.mkv"), null);

        Assert.StartsWith("Ne pas toucher. Fichier d'échange", Plain(known.Hint!), StringComparison.Ordinal);
        Assert.False(other.HasHint);
    }

    [Fact]
    public void A_failed_scan_leaves_no_old_numbers_behind() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = Open(bench);
        workshop.Stop();
        workshop.Drive = new TestOption<string>("X:", @"X:\");
        bench.Fake.Answers["ScanSpaceAsync"] = _ => Report();
        await Call(workshop, "ScanAsync");
        bench.Fake.Answers["ScanSpaceAsync"] = _ => new Maus.Core.Engine.Broker.EngineException("essai.");

        await Call(workshop, "ScanAsync");

        Assert.Contains("pas encore comptée", Plain(workshop.SpaceLines[1].Size), StringComparison.Ordinal);
        Assert.True(workshop.SpaceLines[3].HasButton);
    });

    [Fact]
    public void Another_language_keeps_the_recycle_bin_and_the_analysis() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var left = Open(bench);
        left.Stop();
        bench.Fake.Answers["ScanSpaceAsync"] = _ => Report();
        await Call(left, "ReadDrivesAsync");
        await Call(left, "ReadRecycleBinAsync");
        left.Drive = new TestOption<string>("X:", @"X:\");
        await Call(left, "ScanAsync");

        using var next = Open(bench);
        next.Stop();
        next.KeepResultsOf(left);

        Assert.Equal("Taille : 2 Go.", Plain(next.SpaceLines[0].Size));
        Assert.Equal(left.SpaceLines.Select(l => l.Size), next.SpaceLines.Select(l => l.Size));
        Assert.Equal("Taille : 3 Go.", Plain(next.SpaceLines[1].Size));
    });

    /// <summary>Pendant l'analyse, le bouton « Analyser le lecteur choisi » n'est plus proposé : un clic ne ferait rien, et la ligne dit pourquoi.</summary>
    [Fact]
    public void While_a_scan_runs_the_scan_button_of_the_card_is_replaced_by_a_sentence() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        using var workshop = Open(bench);
        workshop.Stop();
        Assert.True(workshop.SpaceLines[3].HasButton);
        var changed = new List<string?>();
        workshop.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        typeof(WorkshopViewModel).GetProperty(nameof(WorkshopViewModel.IsScanning))!.SetValue(workshop, true);

        Assert.Contains(nameof(WorkshopViewModel.SpaceLines), changed);
        Assert.False(workshop.SpaceLines[3].HasButton);
        Assert.Equal("Taille : analyse en cours.", Plain(workshop.SpaceLines[3].Size));

        typeof(WorkshopViewModel).GetProperty(nameof(WorkshopViewModel.IsScanning))!.SetValue(workshop, false);

        Assert.True(workshop.SpaceLines[3].HasButton);
        return Task.CompletedTask;
    });

    /// <summary>Les deux cartes de droite défilent ensemble : aucune hauteur n'est tirée de la page, sinon la seconde disparaît ou se coupe.</summary>
    [Fact]
    public void The_two_cards_on_the_right_scroll_together_and_show_what_an_application_file_is()
    {
        var xaml = MainWindowPages.Text();
        var title = xaml.IndexOf("Text=\"{x:Static app:Ui.SpacePlanTitle}\"", StringComparison.Ordinal);
        var column = xaml.LastIndexOf("<ScrollViewer Grid.Column=\"1\"", title, StringComparison.Ordinal);
        var largest = xaml.IndexOf("Text=\"{x:Static app:Ui.LargestTitle}\"", title, StringComparison.Ordinal);
        var end = xaml.IndexOf("ItemsSource=\"{Binding Workshop.SpaceEntries}\"", title, StringComparison.Ordinal);

        Assert.True(column > 0);
        Assert.InRange(largest, title, end);
        var right = xaml[column..end];
        Assert.DoesNotContain("MaxHeight", right, StringComparison.Ordinal);
        Assert.DoesNotContain("StoragePage", right, StringComparison.Ordinal);
        Assert.Equal(1, right.Split("<ScrollViewer", StringSplitOptions.None).Length - 1);
        Assert.Contains("Text=\"{Binding Hint}\"", xaml[title..largest], StringComparison.Ordinal);
    }

    /// <summary>La plainte « Je n'ai plus de place sur le disque » existe déjà : elle mène à la page Stockage et le dit.</summary>
    [Fact]
    public void The_complaint_list_leads_to_the_five_places() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var row = bench.ViewModel.Symptoms.Single(s => s.Title == "Je n'ai plus de place sur le disque");

        Assert.Contains("onglet Stockage : cinq endroits", row.Detail, StringComparison.Ordinal);
        Assert.Contains("MAUS ne supprime rien", row.Detail, StringComparison.Ordinal);
        Assert.NotSame(bench.ViewModel.RunAuditCommand, row.Action);
        return Task.CompletedTask;
    });

    /// <summary>« Ce qu'on perd » se lit avant la taille, dans la page Stockage.</summary>
    [Fact]
    public void The_card_says_what_is_lost_before_the_size()
    {
        var xaml = MainWindowPages.Text();
        var page = xaml.IndexOf("Text=\"{x:Static app:Ui.SpacePlanTitle}\"", StringComparison.Ordinal);
        var loss = xaml.IndexOf("Text=\"{Binding Loss, Mode=OneWay}\"", page, StringComparison.Ordinal);
        var size = xaml.IndexOf("Text=\"{Binding Size, Mode=OneWay}\"", page, StringComparison.Ordinal);

        Assert.True(page > 0);
        Assert.InRange(loss, page, size - 1);
    }
}
