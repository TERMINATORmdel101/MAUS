using Maus.App.Controls;
using Maus.Core;
using Maus.Core.Engine.Broker;
using Maus.Core.Hardware;
using Maus.Tests;

namespace Maus.App.Tests;

/// <summary>Ce que voit quelqu'un qui ouvre MAUS pour la première fois, sans droits : essai réel du 2/11/2026.</summary>
public sealed class FirstLaunchTests
{
    [Fact]
    public void A_tab_keeps_its_shortcut_on_its_own_entry_not_on_the_whole_page()
    {
        var xaml = MainWindowPages.Text();

        // Témoin : le texte lu est bien celui des onglets.
        Assert.Contains("NavTab}\" AutomationProperties.AcceleratorKey=", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("NavTab}\" ToolTip=", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void The_settings_describe_the_window_as_it_is()
    {
        Assert.Contains("Ctrl+7", Ui.ShortcutsHint, StringComparison.Ordinal);
        Assert.Contains("Plus d'outils", Ui.HomeLayoutNote, StringComparison.Ordinal);
    }

    /// <summary>Avant l'audit : la consigne ne se lit qu'une fois, et rien ne dit que le PC n'a jamais été audité.</summary>
    [Fact]
    public void The_full_home_says_what_to_do_once_before_the_audit() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;

        Assert.Empty(model.StatusText);
        Assert.Contains("sans rien modifier", model.NextStepText, StringComparison.Ordinal);
        Assert.All(model.Families, f => Assert.Equal("à auditer", Assert.Single(f.Chips).Text));
        return Task.CompletedTask;
    });

    /// <summary>Le point d'interrogation est le signe d'un constat indéterminé : une étape ou un module qui attend a un rond vide.</summary>
    [Fact]
    public void What_is_still_to_come_has_an_empty_circle() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        const string circle = "\uEA3A";

        Assert.Equal(["\uE768", circle, circle], bench.ViewModel.JourneySteps.Select(s => s.Icon));
        Assert.All(bench.ViewModel.Modules, m => Assert.Equal(circle, m.AuditStateIcon));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_version_number_stays_next_to_its_word() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        Assert.EndsWith("version\u00A0" + AppVersion.Display, bench.ViewModel.About, StringComparison.Ordinal);

        // Une ligne du pied de page ne commence jamais par le point de séparation.
        Assert.Contains("\u00A0· ", bench.ViewModel.About, StringComparison.Ordinal);
        Assert.DoesNotContain(" · ", bench.ViewModel.About, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_laptop_question_says_how_to_reach_the_corrections_from_the_simple_home() =>
        Assert.EndsWith(TestBench.Shown(Maus.Core.Fixes.AdviceTexts.FromSimpleHome), Ui.LaptopIntro, StringComparison.Ordinal);

    [Theory]
    [InlineData(4, 660, 4)]
    [InlineData(4, 484, 2)]
    [InlineData(4, 362, 2)]
    [InlineData(4, 236, 1)]
    [InlineData(4, double.PositiveInfinity, 4)]
    [InlineData(3, 500, 3)]
    [InlineData(3, 400, 1)]
    [InlineData(0, 400, 1)]
    public void Tiles_wrap_by_whole_rows_when_they_run_out_of_room(int items, double width, int columns) =>
        Assert.Equal(columns, FittingGrid.ColumnsFor(items, width, 160));

    [Fact]
    public void A_tall_card_only_stretches_its_neighbour() => UiThread.Run(() =>
    {
        var rows = new RowsGrid { Columns = 2 };
        foreach (var height in new[] { 50.0, 400, 30, 60, 20 })
        {
            rows.Children.Add(new System.Windows.Controls.Border { MinHeight = height });
        }

        rows.Measure(new System.Windows.Size(601, double.PositiveInfinity));
        rows.Arrange(new System.Windows.Rect(0, 0, 601, rows.DesiredSize.Height));

        Assert.Equal(480, rows.DesiredSize.Height);
        Assert.Equal([400, 400, 60, 60, 20], rows.Children.Cast<System.Windows.UIElement>().Select(c => c.RenderSize.Height));
        Assert.All(rows.Children.Cast<System.Windows.UIElement>(), c => Assert.Equal(300.5, c.RenderSize.Width));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(380, 0, 190)]
    [InlineData(379, 50, 379)]
    public void Two_cards_go_one_below_the_other_when_a_column_is_too_narrow_to_read(double width, double secondTop, double cardWidth) => UiThread.Run(() =>
    {
        var rows = new RowsGrid { Columns = 2, MinItemWidth = 190 };
        rows.Children.Add(new System.Windows.Controls.Border { MinHeight = 50 });
        rows.Children.Add(new System.Windows.Controls.Border { MinHeight = 30 });

        rows.Measure(new System.Windows.Size(width, double.PositiveInfinity));
        rows.Arrange(new System.Windows.Rect(0, 0, width, rows.DesiredSize.Height));

        Assert.Equal(secondTop, rows.Children[1].TranslatePoint(default, rows).Y);
        Assert.Equal(cardWidth, rows.Children[1].RenderSize.Width);
        return Task.CompletedTask;
    });

    /// <summary>Cartes à lire : une colonne dans une fenêtre ordinaire, plusieurs côte à côte sur un écran large, jamais plus larges que 720.</summary>
    [Theory]
    [InlineData(500, 1, 500)]
    [InlineData(939, 1, 720)]
    [InlineData(1211, 1, 720)]
    [InlineData(1212, 2, 600)]
    [InlineData(1620, 2, 720)]
    [InlineData(2260, 3, 720)]
    [InlineData(3140, 4, 720)]
    public void Reading_cards_stand_side_by_side_on_a_wide_screen(double width, int columns, double cardWidth) => UiThread.Run(() =>
    {
        var rows = new RowsGrid { Columns = 4, MinItemWidth = 600, MaxItemWidth = 720, Gap = 12 };
        for (var i = 0; i < 5; i++)
        {
            rows.Children.Add(new System.Windows.Controls.Border { MinHeight = 50 });
        }

        rows.Measure(new System.Windows.Size(width, double.PositiveInfinity));
        rows.Arrange(new System.Windows.Rect(0, 0, width, rows.DesiredSize.Height));

        var cards = rows.Children.Cast<System.Windows.UIElement>().ToList();
        Assert.All(cards, c => Assert.Equal(cardWidth, c.RenderSize.Width));
        Assert.Equal(columns, cards.Count(c => c.TranslatePoint(default, rows).Y == 0));
        Assert.Equal(columns == 1 ? 0 : cardWidth + 12, cards[1].TranslatePoint(default, rows).X);
        Assert.True(rows.DesiredSize.Width <= width);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_hidden_tile_leaves_no_hole() => UiThread.Run(() =>
    {
        // Le lancer de rayons n'a pas de score sur toutes les cartes : sa tuile est alors cachée.
        var grid = new FittingGrid { MinItemWidth = 190 };
        for (var i = 0; i < 4; i++)
        {
            grid.Children.Add(new System.Windows.Controls.Border());
        }

        grid.Children[3].Visibility = System.Windows.Visibility.Collapsed;
        grid.Measure(new System.Windows.Size(960, 400));
        Assert.Equal(3, grid.Columns);

        grid.Children[3].Visibility = System.Windows.Visibility.Visible;
        grid.Measure(new System.Windows.Size(960, 400));
        Assert.Equal(4, grid.Columns);
        grid.Measure(new System.Windows.Size(672, 400));
        Assert.Equal(2, grid.Columns);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_score_says_the_first_audit_is_running() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var finish = new TaskCompletionSource<AuditRun>();
        bench.Fake.Answers["RunAuditAsync"] = _ => finish.Task;
        var seen = new List<string?>();
        bench.ViewModel.PropertyChanged += (_, e) => seen.Add(e.PropertyName);

        var audit = bench.ViewModel.RunAuditAsync();

        Assert.Equal("audit en cours", bench.ViewModel.ScoreWord);
        Assert.Contains("à la fin de l'audit", bench.ViewModel.ScoreDetail, StringComparison.Ordinal);
        Assert.Contains(nameof(bench.ViewModel.ScoreWord), seen);
        Assert.Contains(nameof(bench.ViewModel.ScoreDetail), seen);

        finish.SetResult(new AuditRun(bench.Snapshot, []));
        await audit;
        Assert.NotEqual("audit en cours", bench.ViewModel.ScoreWord);
    });

    [Fact]
    public void A_limited_audit_says_what_to_do_once_and_stays_blocked() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        // Fenêtre sans droits, moteur à la demande pas encore lancé, même quand les tests tournent en administrateur (GitHub Actions).
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ => Task.FromResult(new ElevatedEngineSession(bench.Engine, () => false)));
        EngineHost.Current = onDemand;

        await bench.ViewModel.RunAuditAsync();

        Assert.False(bench.ViewModel.ShowBlockingBanner);
        Assert.Contains("Toutes les fonctionnalités", bench.ViewModel.ChangesSummary, StringComparison.Ordinal);
        Assert.True(bench.ViewModel.IsBlocked);
        Assert.False(bench.ViewModel.CanApply);
    });

    [Fact]
    public void A_managed_pc_keeps_its_red_banner_and_no_false_promise() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Snapshot = bench.Snapshot with { IsElevated = false, Hardware = new HardwareProfile { FormFactor = FormFactor.Desktop, IsManaged = true }, BlockingReason = "PC géré" };

        await bench.ViewModel.RunAuditAsync();

        Assert.True(bench.ViewModel.ShowBlockingBanner);
        Assert.DoesNotContain("Toutes les fonctionnalités", bench.ViewModel.ChangesSummary, StringComparison.Ordinal);
    });

    [Fact]
    public void A_real_block_keeps_its_red_banner() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Snapshot = bench.Snapshot with { BlockingReason = "Bloqué" };

        await bench.ViewModel.RunAuditAsync();

        Assert.True(bench.ViewModel.ShowBlockingBanner);
    });

    [Fact]
    public void Two_totals_are_explained_when_one_subject_makes_one_card() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M01", "Audit", [TestBench.Finding("M01.secure-boot", FindingStatus.Problem), TestBench.Finding("M01.a")], TimeSpan.Zero));
        bench.Results.Add(new("M08", "Sécurité", [TestBench.Finding("M08.secure-boot", FindingStatus.Problem)], TimeSpan.Zero));

        await bench.ViewModel.RunAuditAsync();

        Assert.True(bench.ViewModel.HasPriorityMergedNote);
        Assert.Contains("3 constats pour 2 points", bench.ViewModel.PriorityMergedNote, StringComparison.Ordinal);
        Assert.Equal("À traiter d'abord (1 point à voir, 1 à optimiser)", bench.ViewModel.PriorityTitle);
    });

    [Fact]
    public void Nothing_to_explain_when_every_finding_has_its_card() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M01", "Audit", [TestBench.Finding("M01.a"), TestBench.Finding("M01.b")], TimeSpan.Zero));

        await bench.ViewModel.RunAuditAsync();

        Assert.False(bench.ViewModel.HasPriorityMergedNote);
    });
}
