using System.IO;
using Maus.App.Appearance;
using Maus.App.ViewModels;
using Maus.App.ViewModels.Workshop;
using Maus.Core;
using Maus.Core.Engine.Broker;
using Maus.Core.Simple;

namespace Maus.App.Tests;

/// <summary>
/// Le bouton d'un point à faire soi-même : l'outil que nomme son conseil, par ce que MAUS emploie déjà ailleurs, avec sa question habituelle.
/// Aucun outil ne s'ouvre ici : le banc d'essai note ce qui serait ouvert.
/// </summary>
public sealed class SimpleToolTests
{
    private const string Restart = "Redémarrer le PC";
    private const string Reliability = "Ouvrir le Moniteur de fiabilité";
    private const string Repair = "Réparer les fichiers de Windows";
    private const string Space = "Voir ce qui prend la place";
    private const string Backup = "Ouvrir la Sauvegarde Windows";
    private const string Software = "Mettre à jour les logiciels";

    private static Finding Point(string id) => TestBench.Finding(id, FindingStatus.Problem, fixable: false) with { Severity = Severity.High };

    /// <summary>L'accueil simple d'un PC testé, avec ces points à faire soi-même.</summary>
    private static void WithPoints(Finding[] points, Func<TestBench, Task> test) => UiThread.Run(async () =>
    {
        // Les préférences d'affichage sont communes à tous les essais.
        var before = AppearanceManager.Current;
        AppearanceManager.Apply(before with { TechnicianMode = false, RestartPendingSince = null });
        try
        {
            using var bench = new TestBench();
            bench.Results.Add(new("M02", "Santé de Windows", points, TimeSpan.Zero));
            await bench.ViewModel.RunAuditAsync();
            await test(bench);
        }
        finally
        {
            AppearanceManager.Apply(before);
        }
    });

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    /// <summary>Clique le bouton d'outil du seul point de la page « À faire vous-même ».</summary>
    private static async Task ClickAsync(TestBench bench)
    {
        var command = Assert.Single(bench.ViewModel.SimpleHome.DoItYourselfLines).Tool!.Command;
        command.Execute(null);
        await Until(() => command.CanExecute(null));
    }

    [Theory]
    [InlineData("M02.pending-reboot", Restart)]
    [InlineData("M02.volume-dirty", Restart)]
    [InlineData("M02.reliability-index", Reliability)]
    [InlineData("M02.component-store", Repair)]
    [InlineData("M02.disk-space", Space)]
    [InlineData("M11.free-space", Space)]
    [InlineData("M19.personal-files", Backup)]
    [InlineData("M20.software-updates", Software)]
    public void Each_point_has_the_button_of_its_tool_named_with_its_title(string id, string label) => WithPoints([Point(id)], bench =>
    {
        var home = bench.ViewModel.SimpleHome;

        foreach (var row in new[] { Assert.Single(home.UrgentLines), Assert.Single(home.DoItYourselfLines) })
        {
            Assert.True(row.HasTool);
            Assert.True(row.ShowsToolButton);
            Assert.Equal(label, row.Tool!.Label);
            Assert.Equal($"{label} : Titre de {id}", row.ToolName);
        }

        // Un identifiant mal écrit ne donnerait aucun bouton, sans rien dire.
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "Maus.slnx")))
        {
            folder = folder.Parent;
        }

        Assert.Contains(id, File.ReadAllLines(Path.Combine(folder.FullName, "tests", "Maus.Core.Tests", "Published", "identifiants-publies.txt")));
        return Task.CompletedTask;
    });

    /// <summary>Un point sans outil garde exactement ses boutons et ses textes ; un point qui en a un garde aussi tous les siens.</summary>
    [Fact]
    public void The_lines_lose_nothing()
    {
        Finding[] points =
        [
            Point("M02.bluescreens"),
            Point("M02.disk-errors") with { Advice = "Lisez la page https://example.org/aide pour la suite." },
            Point("M02.minidumps") with { SettingsPage = "ms-settings:display" },
            Point("M06.main") with { Callout = "À lire avant." },
            Point("M02.reliability-index"),
            Point("M02.pending-reboot"),
            Point("M19.personal-files") with { SettingsPage = "ms-settings:storagesense" },
        ];
        WithPoints(points, bench =>
        {
            var home = bench.ViewModel.SimpleHome;
            var without = new SimpleHomeViewModel();
            without.ShowResults(SimpleVerdict.From(bench.Results, null), string.Empty, DateTimeOffset.Now, estimated: false);
            var shown = typeof(SimpleRow).GetProperties().Where(p => (p.PropertyType == typeof(bool) || p.PropertyType == typeof(string)) && !p.Name.Contains("Tool", StringComparison.Ordinal)).ToList();
            Assert.True(shown.Count > 20, $"{shown.Count} propriété(s) comparée(s)");

            foreach (var (now, before) in home.UrgentLines.Zip(without.UrgentLines).Concat(home.DoItYourselfLines.Zip(without.DoItYourselfLines)))
            {
                Assert.All(shown, p => Assert.Equal((now.Title, p.Name, p.GetValue(before)), (now.Title, p.Name, p.GetValue(now))));
            }

            Assert.Equal(points.Length, home.DoItYourselfLines.Count);
            Assert.Equal(["Titre de M02.reliability-index", "Titre de M02.pending-reboot", "Titre de M19.personal-files"], home.DoItYourselfLines.Where(l => l.HasTool).Select(l => l.Title));

            // Le bilan de la semaine ne se relit pas : « Voir le constat » reste à côté du Moniteur de fiabilité.
            Assert.True(home.DoItYourselfLines.Single(l => l.Title == "Titre de M02.reliability-index").HasSeeFinding);
            return Task.CompletedTask;
        });
    }

    /// <summary>Encadré à lire d'abord : comme les autres boutons, celui de l'outil attend la page qui montre l'encadré.</summary>
    [Fact]
    public void A_red_problem_with_a_callout_does_not_open_its_tool_from_the_home() =>
        WithPoints([Point("M02.pending-reboot") with { Callout = "À lire avant." }], bench =>
        {
            var urgent = Assert.Single(bench.ViewModel.SimpleHome.UrgentLines);
            Assert.False(urgent.ShowsToolButton);
            Assert.True(urgent.HasReadFirst);
            Assert.True(Assert.Single(bench.ViewModel.SimpleHome.DoItYourselfLines).HasTool);
            return Task.CompletedTask;
        });

    /// <summary>
    /// « Ouvrir dans Windows » mène déjà au bon endroit : la page Récupération pour des fichiers non réparables, où l'outil ne peut rien, et celle
    /// de Windows Update pour ses mises à jour, qu'un redémarrage simple n'installe pas toujours.
    /// </summary>
    [Theory]
    [InlineData("M02.component-store", "ms-settings:recovery")]
    [InlineData("M02.pending-reboot", "ms-settings:windowsupdate")]
    public void A_point_that_must_be_solved_on_its_page_has_no_tool_button(string id, string page) =>
        WithPoints([Point(id) with { SettingsPage = page }], bench =>
        {
            var row = Assert.Single(bench.ViewModel.SimpleHome.DoItYourselfLines);
            Assert.False(row.HasTool);
            Assert.True(row.HasSettingsPage);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("M02.reliability-index", "fiabilité")]
    [InlineData("M19.personal-files", "ms-settings:sync")]
    public void A_page_of_windows_opens_without_any_question(string id, string opened) => WithPoints([Point(id)], async bench =>
    {
        await ClickAsync(bench);

        Assert.Equal([opened], bench.OpenedTools);
        Assert.Empty(bench.Questions);
        Assert.Equal(MainViewModel.TabHome, bench.ViewModel.SelectedTab);
    });

    [Theory]
    [InlineData("M02.pending-reboot")]
    [InlineData("M02.volume-dirty")]
    public void The_restart_of_a_line_asks_first_and_answers_in_the_banner(string id) => WithPoints([Point(id)], async bench =>
    {
        bench.Answer = (_, _) => false;
        await ClickAsync(bench);
        Assert.Equal("Redémarrer le PC ?", Assert.Single(bench.Questions).Title);
        Assert.Empty(bench.PcRestarts);
        Assert.Null(bench.ViewModel.SimpleHome.Notice);

        bench.Answer = (_, _) => true;
        await ClickAsync(bench);
        Assert.Single(bench.PcRestarts);
        Assert.StartsWith("Redémarrage demandé", bench.ViewModel.SimpleHome.Notice, StringComparison.Ordinal);
    });

    /// <summary>La réparation garde sa question, et se suit sur la page Corrections ; « non » ne lance rien.</summary>
    [Fact]
    public void The_repair_of_a_line_asks_its_usual_question_on_its_page() => WithPoints([Point("M02.component-store")], async bench =>
    {
        bench.Answer = (_, _) => false;

        await ClickAsync(bench);

        Assert.Equal("Réparer les fichiers de Windows ?", Assert.Single(bench.Questions).Title);
        Assert.Equal(MainViewModel.TabFixes, bench.ViewModel.SelectedTab);
        Assert.DoesNotContain(nameof(IMausEngine.RunToolAsync), bench.Fake.Calls);
    });

    [Fact]
    public void The_software_updates_of_a_line_are_looked_for_on_their_page() => WithPoints([Point("M20.software-updates")], async bench =>
    {
        await ClickAsync(bench);
        await Until(() => bench.ViewModel.UpdateSoftwareCommand.CanExecute(null));

        Assert.Equal(MainViewModel.TabFixes, bench.ViewModel.SelectedTab);
        Assert.StartsWith("winget ne propose aucune mise à jour", bench.ViewModel.StatusText, StringComparison.Ordinal);
    });

    [Theory]
    [InlineData("M02.disk-space")]
    [InlineData("M11.free-space")]
    public void A_full_disk_leads_to_the_storage_page_of_maus(string id) => WithPoints([Point(id)], async bench =>
    {
        await ClickAsync(bench);

        Assert.Equal(MainViewModel.TabWorkshop, bench.ViewModel.SelectedTab);
        Assert.Equal(WorkshopViewModel.SectionStorage, bench.ViewModel.Workshop.Section);
        Assert.Empty(bench.Questions);
    });
}
