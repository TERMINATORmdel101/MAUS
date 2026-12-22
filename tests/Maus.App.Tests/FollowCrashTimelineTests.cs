using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Maus.App.ViewModels;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Follow;

namespace Maus.App.Tests;

/// <summary>Carte « Mon PC a planté » : rien avant le clic, jamais d'autorisation demandée, copie masquée, échec dit.</summary>
public sealed class FollowCrashTimelineTests
{
    private static CrashTimeline Timeline(int lines = 1, CrashTimelineState state = CrashTimelineState.Found) => new(
        Enumerable.Range(0, lines).Select(i => new CrashTimelineLine(DateTime.Now.AddHours(-i), true, CrashTimelineKind.BlueScreen, "Code d'arrêt " + i)).ToList(),
        [new("Écrans bleus", state, lines)],
        DateTime.Now);

    [Fact]
    public void Nothing_is_read_before_the_click() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        var reads = 0;
        model.CrashTimelineSource = _ =>
        {
            reads++;
            return Timeline();
        };

        model.SelectedTab = MainViewModel.TabFollow;

        Assert.Equal(0, reads);
        Assert.False(model.HasCrashTimeline);
        Assert.Empty(model.CrashTimelineRows);
        Assert.DoesNotContain("BrowseJournalAsync", bench.Fake.Calls);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_click_shows_the_lines_and_reads_the_journal_through_the_running_engine() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Sessions.Add(new JournalSession { Id = "s", CreatedAt = DateTimeOffset.Now });
        var model = bench.ViewModel;
        CrashTimelineJournal? asked = null;
        model.CrashTimelineSource = journal =>
        {
            asked = journal;
            return Timeline(2);
        };

        await model.ReadCrashTimelineAsync();

        Assert.Contains("BrowseJournalAsync", bench.Fake.Calls);
        Assert.Single(asked!.Sessions);
        Assert.True(model.HasCrashTimeline);
        Assert.True(model.HasCrashTimelineLines);
        Assert.Equal(2, model.CrashTimelineRows.Count);
        Assert.True(model.CrashTimelineRows[0].IsCrash);
        Assert.Equal("Relire", model.CrashTimelineReadLabel);
        Assert.Equal(["Écrans bleus : 2 trouvés"], model.CrashTimelineSections);
    });

    [Fact]
    public void Without_rights_no_authorization_is_ever_asked_and_the_journal_is_said_not_read() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var starts = 0;
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ =>
        {
            starts++;
            throw new EngineDeclinedException("autorisation demandée");
        });
        EngineHost.Current = onDemand;
        var model = bench.ViewModel;
        CrashTimelineJournal? asked = null;
        model.CrashTimelineSource = journal =>
        {
            asked = journal;
            return Timeline();
        };

        await model.ReadCrashTimelineAsync();

        Assert.Equal(0, starts);
        Assert.DoesNotContain("BrowseJournalAsync", bench.Fake.Calls);
        Assert.True(asked!.NoRights);
    });

    [Fact]
    public void An_unreadable_journal_is_passed_on_as_not_read() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("occupé");
        var model = bench.ViewModel;
        CrashTimelineJournal? asked = null;
        model.CrashTimelineSource = journal =>
        {
            asked = journal;
            return Timeline();
        };

        await model.ReadCrashTimelineAsync();

        Assert.NotNull(asked!.Error);
        Assert.True(model.HasCrashTimeline);
    });

    /// <summary>Le journal n'est pas lisible ici, les journaux de Windows le sont : la ligne du temps s'affiche, et seule sa partie manque.</summary>
    [Fact]
    public void A_journal_folder_that_is_not_safe_only_leaves_its_own_section_unread() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalUnsafeException("dossier non sûr");
        var model = bench.ViewModel;
        CrashTimelineJournal? asked = null;
        model.CrashTimelineSource = journal =>
        {
            asked = journal;
            return Timeline();
        };

        await model.ReadCrashTimelineAsync();

        Assert.Contains("dossier non sûr", asked!.Error, StringComparison.Ordinal);
        Assert.True(model.HasCrashTimeline);
    });

    [Fact]
    public void The_date_of_a_journal_folder_set_aside_is_passed_on() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var aside = DateTimeOffset.Now.AddDays(-2);
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([], 0, FolderSetAsideAt: aside);
        var model = bench.ViewModel;
        CrashTimelineJournal? asked = null;
        model.CrashTimelineSource = journal =>
        {
            asked = journal;
            return Timeline();
        };

        await model.ReadCrashTimelineAsync();
        Assert.Equal(aside, asked!.FolderSetAsideAt);

        // Droits refermés ensuite : ce que l'Historique a déjà lu garde cette date.
        await model.RunAuditAsync();
        model.SelectedTab = MainViewModel.TabHistory;
        for (var i = 0; i < 200 && !model.JournalSummary.Contains("mis de côté", StringComparison.Ordinal); i++)
        {
            await Task.Delay(10);
        }

        asked = null;
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ => throw new EngineDeclinedException("autorisation demandée"));
        EngineHost.Current = onDemand;
        await model.ReadCrashTimelineAsync();
        Assert.False(asked!.NoRights);
        Assert.Equal(aside, asked.FolderSetAsideAt);
    });

    [Fact]
    public void A_failed_reading_says_so_and_leaves_no_old_lines() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        model.CrashTimelineSource = _ => Timeline();
        await model.ReadCrashTimelineAsync();

        model.CrashTimelineSource = _ => throw new InvalidOperationException("panne");
        await model.ReadCrashTimelineAsync();

        Assert.False(model.HasCrashTimeline);
        Assert.Empty(model.CrashTimelineRows);
        Assert.StartsWith("La ligne du temps n'a pas pu être lue", model.CrashTimelineStatus, StringComparison.Ordinal);
    });

    [Fact]
    public void The_copy_gives_every_line_and_says_when_the_clipboard_is_busy() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        model.CrashTimelineSource = _ => Timeline(35);
        string? copied = null;
        model.CrashTimelineClipboard = text =>
        {
            copied = text;
            return true;
        };

        model.CopyCrashTimelineCommand.Execute(null);
        Assert.Null(copied);

        await model.ReadCrashTimelineAsync();
        model.CopyCrashTimelineCommand.Execute(null);
        Assert.Contains("Code d'arrêt 34", copied, StringComparison.Ordinal);
        Assert.Contains("masqués", model.CrashTimelineStatus, StringComparison.Ordinal);

        model.CrashTimelineClipboard = _ => false;
        model.CopyCrashTimelineCommand.Execute(null);
        Assert.Equal(ClipboardText.Busy, model.CrashTimelineStatus);
    });

    [Fact]
    public void A_long_list_shows_the_most_recent_lines_first_then_all_of_them() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        model.CrashTimelineSource = _ => Timeline(35);

        await model.ReadCrashTimelineAsync();
        Assert.Equal(30, model.CrashTimelineRows.Count);
        Assert.True(model.CanShowAllCrashTimeline);

        model.ShowAllCrashTimelineCommand.Execute(null);
        Assert.Equal(35, model.CrashTimelineRows.Count);
        Assert.False(model.CanShowAllCrashTimeline);
    });

    [Fact]
    public void The_symptom_opens_the_follow_page_without_an_audit() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        var row = model.Symptoms.Single(s => s.Title == "Mon PC a planté ou s'est éteint tout seul");

        row.Action.Execute(null);

        Assert.Equal(MainViewModel.TabFollow, model.SelectedTab);
        Assert.Equal("Voir", row.ActionLabel);
        Assert.Equal(1, model.CrashCardRequests);

        // Chaque demande compte : la page a pu être descendue entre-temps.
        model.SelectedTab = MainViewModel.TabHome;
        row.Action.Execute(null);
        Assert.Equal(2, model.CrashCardRequests);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_card_the_symptom_announces_is_the_first_of_the_page()
    {
        var page = System.Xml.Linq.XDocument.Load(FollowFile("FollowPage.xaml"));

        Assert.Equal("CrashTimelinePanel", page.Descendants().First(e => e.Name.LocalName.EndsWith("Panel", StringComparison.Ordinal) && e.Name.NamespaceName.Contains("Views.Follow", StringComparison.Ordinal)).Name.LocalName);
        Assert.Equal("{Binding CrashCardRequests, Mode=OneWay}", page.Descendants().Single(e => e.Name.LocalName == "ScrollViewer").Attributes().Single(a => a.Name.LocalName == "PageScroll.TopOnChange").Value);
    }

    private static string FollowFile(string name, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Maus.App", "Views", "Follow", name));

    private sealed class BindingErrors : TraceListener
    {
        public List<string> Lines { get; } = [];

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
            if (message is not null)
            {
                Lines.Add(message);
            }
        }
    }

    /// <summary>Le panneau tel qu'il est écrit, dans une fenêtre hors écran. Les styles du thème sont remplacés par des vides : c'est leurs liaisons qu'on regarde.</summary>
    private static Window Render(MainViewModel model)
    {
        var xaml = File.ReadAllText(FollowFile("CrashTimelinePanel.xaml"))
            .Replace("x:Class=\"Maus.App.Views.Follow.CrashTimelinePanel\"", string.Empty, StringComparison.Ordinal)
            .Replace("clr-namespace:Maus.App.ViewModels", "clr-namespace:Maus.App.ViewModels;assembly=" + typeof(MainViewModel).Assembly.GetName().Name, StringComparison.Ordinal)
            .Replace("clr-namespace:Maus.App\"", "clr-namespace:Maus.App;assembly=" + typeof(MainViewModel).Assembly.GetName().Name + "\"", StringComparison.Ordinal)
            .Replace(
                "<Border Style=\"{StaticResource SoftCard}\"",
                """
                <UserControl.Resources>
                    <Style x:Key="SoftCard" TargetType="Border" />
                    <Style x:Key="CardTitle" TargetType="TextBlock" />
                    <Style x:Key="Muted" TargetType="TextBlock" />
                    <Style x:Key="StatusLine" TargetType="TextBlock" />
                    <Style x:Key="SoftButton" TargetType="Button" />
                    <BooleanToVisibilityConverter x:Key="BoolToVisibility" />
                </UserControl.Resources>
                <Border Style="{StaticResource SoftCard}"
                """,
                StringComparison.Ordinal);
        var panel = (UserControl)XamlReader.Parse(xaml);
        var window = new Window
        {
            Content = panel,
            DataContext = model,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -4000,
            Width = 700,
            Height = 600,
        };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    private static IEnumerable<string> Texts(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is TextBlock { Text: { Length: > 0 } text })
            {
                yield return text;
            }

            foreach (var inner in Texts(child))
            {
                yield return inner;
            }
        }
    }

    /// <summary>Une mise à jour avec son numéro KB a son bouton ; un pilote, un plantage ou un titre sans numéro n'en a pas.</summary>
    [Fact]
    public void An_update_offers_the_page_of_microsoft_and_the_known_issues_of_this_version() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        model.ReadWindowsBuild = () => "26200.10248";
        CrashTimelineLine Line(CrashTimelineKind kind, string what) => new(DateTime.Now, true, kind, what);
        model.CrashTimelineSource = _ => new(
            [
                Line(CrashTimelineKind.Update, "Correctif de sécurité (KB5135566)"),
                Line(CrashTimelineKind.Update, "Mise à jour sans numéro"),
                Line(CrashTimelineKind.Update, "Mise à jour – 5127694 Ko") with { HotFix = "KB5127694" },
                Line(CrashTimelineKind.Update, "Mise à jour – 5127695 Ko"),
                Line(CrashTimelineKind.Driver, "Pilote (KB5127648)"),
                Line(CrashTimelineKind.BlueScreen, "Code d'arrêt 0"),
            ],
            [new("Mises à jour installées", CrashTimelineState.Found, 2)],
            DateTime.Now);

        await model.ReadCrashTimelineAsync();

        Assert.True(model.HasCrashTimelineUpdates);
        Assert.Equal([true, false, true, false, false, false], model.CrashTimelineRows.Select(r => r.HasPage));
        Assert.Equal("https://support.microsoft.com/help/5127694", model.CrashTimelineRows[2].PageAddress!.AbsoluteUri);
        Assert.Equal("https://support.microsoft.com/help/5135566", model.CrashTimelineRows[0].PageAddress!.AbsoluteUri);
        Assert.Equal("Lire la page de Microsoft (KB5135566)", model.CrashTimelineRows[0].PageLabel);
        Assert.EndsWith("status-windows-11-25h2", model.KnownIssuesPage!.AbsoluteUri, StringComparison.Ordinal);
        var window = Render(model);
        try
        {
            Assert.Contains(Ui.MicrosoftPagesNote, Texts(window));
            Assert.Contains(CrashTimelineUi.KnownIssuesLabel, Texts(window));
        }
        finally
        {
            window.Close();
        }

        // Sans mise à jour dans la liste, rien à lire là-dessus.
        model.CrashTimelineSource = _ => Timeline();
        await model.ReadCrashTimelineAsync();
        Assert.False(model.HasCrashTimelineUpdates);
    });

    [Fact]
    public void The_panel_renders_with_every_binding_found() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;
        model.CrashTimelineSource = _ => Timeline(35);
        await model.ReadCrashTimelineAsync();

        var errors = new BindingErrors();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(errors);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        var window = Render(model);
        try
        {
            var texts = Texts(window).ToList();
            Assert.Contains(CrashTimelineUi.Title, texts);
            Assert.Contains("Code d'arrêt 0", texts);
            Assert.Contains("Écrans bleus : 35 trouvés", texts);
            Assert.Contains(CrashTimeline.Caution, texts);
            Assert.DoesNotContain("Code d'arrêt 34", texts);
            Assert.Empty(errors.Lines);
        }
        finally
        {
            window.Close();
            PresentationTraceSources.DataBindingSource.Listeners.Remove(errors);
        }
    });
}
