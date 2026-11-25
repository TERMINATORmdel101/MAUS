using System.Windows.Controls;
using Maus.App.Appearance;
using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Fixes;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.Tests;

/// <summary>
/// Carte « MAUS a 3 mois » de l'accueil. Le jour est toujours donné par le test : ces tests passent quel que soit le jour où ils
/// tournent. Pour voir la carte avant le 24/12/2026, c'est ici qu'il faut regarder ce qu'elle dit, cas par cas.
/// </summary>
public sealed class ThreeMonthsCardTests
{
    private static readonly string Version = AppVersion.Display;

    private static readonly DateTimeOffset Day = new(2026, 10, 2, 9, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Christmas = new(2026, 12, 24);

    private static AuditSnapshot Kept(int day, params (string Id, FindingStatus Status)[] findings) =>
        new(Day.AddDays(day), "26200.1000", 80, [.. findings.Select(f => new SnapshotFinding(f.Id, "M06", "Titre de " + f.Id, f.Status))], MausVersion: Version, Tasks: [], Drivers: []);

    private static string ShortDate(int day) => Day.AddDays(day).LocalDateTime.ToString("d", Culture);

    private static string FullDate(int day) => Day.AddDays(day).LocalDateTime.ToString("g", Culture);

    private static TestBench Bench(DateOnly today, params AuditSnapshot[] kept)
    {
        var bench = new TestBench(kept);
        bench.ViewModel.Today = () => today;
        return bench;
    }

    /// <summary>Un enregistrement lancé sans être attendu (onglet ouvert) : attendu ici, une seconde au plus.</summary>
    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Theory]
    [InlineData(2026, 12, 23)]
    [InlineData(2027, 2, 1)]
    [InlineData(2027, 12, 24)]
    public void Outside_the_dates_nothing_shows_and_nothing_is_saved(int year, int month, int day) => UiThread.Run(async () =>
    {
        using var bench = Bench(new DateOnly(year, month, day), Kept(0, ("M06.a", FindingStatus.Ok)));

        await bench.ViewModel.ShowThreeMonthsAsync(bench.Store.Load());

        Assert.False(bench.ViewModel.ShowThreeMonths);
        Assert.False(bench.ViewModel.ThreeMonthsCelebrate);
        Assert.False(bench.Store.Load().ThreeMonthsCardSeen);
        Assert.Empty(bench.Fake.Calls);
    });

    [Fact]
    public void On_the_24th_without_history_the_card_only_says_thanks_and_celebrates_once() => UiThread.Run(async () =>
    {
        using var bench = Bench(Christmas);

        await bench.ViewModel.ShowThreeMonthsAsync(bench.Store.Load());

        Assert.True(bench.ViewModel.ShowThreeMonths);
        Assert.Equal("MAUS a 3 mois", Ui.ThreeMonthsTitle);
        Assert.Equal("Merci de l'utiliser.", Ui.ThreeMonthsThanks);
        Assert.False(bench.ViewModel.HasThreeMonthsLines);
        Assert.True(bench.ViewModel.ThreeMonthsCelebrate);
        Assert.True(bench.Store.Load().ThreeMonthsCardSeen);
        Assert.False(bench.Store.Load().ThreeMonthsCardClosed);

        // Rien n'est demandé au moteur, rien n'est lu dans Windows : tout vient de ce qui est déjà gardé.
        Assert.Empty(bench.Fake.Calls);
        Assert.Empty(bench.Questions);

        // Déjà affichée : un second appel ne la rejoue pas.
        await bench.ViewModel.ShowThreeMonthsAsync(bench.Store.Load() with { ThreeMonthsCardSeen = false });
        Assert.True(bench.ViewModel.ShowThreeMonths);
    });

    [Fact]
    public void At_the_next_opening_the_card_is_back_without_its_celebration() => UiThread.Run(async () =>
    {
        using var bench = Bench(new DateOnly(2027, 1, 31));
        bench.Store.Save(bench.Store.Load() with { ThreeMonthsCardSeen = true });

        await bench.ViewModel.ShowThreeMonthsAsync(bench.Store.Load());

        Assert.True(bench.ViewModel.ShowThreeMonths);
        Assert.False(bench.ViewModel.ThreeMonthsCelebrate);
    });

    [Fact]
    public void Closing_the_card_removes_it_for_good() => UiThread.Run(async () =>
    {
        using var bench = Bench(Christmas);
        await bench.ViewModel.ShowThreeMonthsAsync(bench.Store.Load());

        await bench.ViewModel.CloseThreeMonthsAsync();

        Assert.False(bench.ViewModel.ShowThreeMonths);
        Assert.False(bench.ViewModel.ThreeMonthsCelebrate);
        Assert.True(bench.Store.Load().ThreeMonthsCardClosed);
        Assert.Empty(bench.Fake.Calls);

        // Ouverture suivante, toujours dans la période : elle ne revient pas.
        using var next = Bench(new DateOnly(2027, 1, 2));
        next.Store.Save(bench.Store.Load());
        await next.ViewModel.ShowThreeMonthsAsync(next.Store.Load());
        Assert.False(next.ViewModel.ShowThreeMonths);
    });

    [Fact]
    public void Opened_on_another_page_the_celebration_waits_for_the_home_page() => UiThread.Run(async () =>
    {
        using var bench = Bench(Christmas);
        bench.ViewModel.SelectedTab = MainViewModel.TabFollow;

        await bench.ViewModel.ShowThreeMonthsAsync(bench.Store.Load());

        Assert.True(bench.ViewModel.ShowThreeMonths);
        Assert.False(bench.ViewModel.ThreeMonthsCelebrate);
        Assert.False(bench.Store.Load().ThreeMonthsCardSeen);

        bench.ViewModel.SelectedTab = MainViewModel.TabHome;

        Assert.True(bench.ViewModel.ThreeMonthsCelebrate);
        await WaitForAsync(() => bench.Store.Load().ThreeMonthsCardSeen);
    });

    [Fact]
    public void A_short_history_gives_the_first_audit_and_counts_what_was_solved() => UiThread.Run(async () =>
    {
        using var bench = Bench(Christmas,
            Kept(0, ("M06.a", FindingStatus.Problem), ("M06.b", FindingStatus.Warning)),
            Kept(3, ("M06.a", FindingStatus.Ok), ("M06.b", FindingStatus.Warning)),
            Kept(7, ("M06.a", FindingStatus.Ok), ("M06.b", FindingStatus.Warning)));

        await bench.ViewModel.ShowThreeMonthsAsync(bench.Store.Load());

        Assert.Equal(
            [
                $"3 audits gardés sur ce PC depuis le premier, celui du {ShortDate(0)}.",
                $"1 constat réglé entre l'audit du {FullDate(0)} et le dernier, celui du {FullDate(7)} : il demandait une action et n'en demande plus.",
            ],
            bench.ViewModel.ThreeMonthsLines);

        // Ni score, ni ce qui reste à faire : le constat encore orange n'est pas nommé.
        Assert.DoesNotContain(bench.ViewModel.ThreeMonthsLines, line => line.Contains("score", StringComparison.OrdinalIgnoreCase) || line.Contains("M06.b", StringComparison.Ordinal));
        Assert.Empty(bench.Fake.Calls);
    });

    [Fact]
    public void A_single_audit_is_only_dated() => UiThread.Run(async () =>
    {
        using var bench = Bench(Christmas, Kept(0, ("M06.a", FindingStatus.Problem)));

        await bench.ViewModel.ShowThreeMonthsAsync(bench.Store.Load());

        Assert.Equal([$"Un audit gardé sur ce PC, celui du {ShortDate(0)}."], bench.ViewModel.ThreeMonthsLines);
    });

    [Fact]
    public void Findings_that_only_changed_with_maus_are_not_counted_and_it_is_said() => UiThread.Run(async () =>
    {
        using var bench = Bench(Christmas,
            Kept(0, ("M06.a", FindingStatus.Problem)) with { MausVersion = "0.8.7" },
            Kept(5, ("M06.a", FindingStatus.Ok)));

        await bench.ViewModel.ShowThreeMonthsAsync(bench.Store.Load());

        Assert.Equal(2, bench.ViewModel.ThreeMonthsLines.Count);
        Assert.DoesNotContain(bench.ViewModel.ThreeMonthsLines, line => line.Contains("constat réglé", StringComparison.Ordinal));
        Assert.Contains("autre version de MAUS", bench.ViewModel.ThreeMonthsLines[1], StringComparison.Ordinal);
    });

    [Fact]
    public void A_repaired_pc_shows_the_fixes_still_in_place_once_the_journal_is_read() => UiThread.Run(async () =>
    {
        using var bench = Bench(Christmas,
            Kept(0, ("M06.a", FindingStatus.Problem), ("M06.b", FindingStatus.Warning)),
            Kept(3, ("M06.a", FindingStatus.Ok), ("M06.b", FindingStatus.Warning)));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Ok), TestBench.Finding("M06.b", FindingStatus.Ok)], TimeSpan.Zero));
        bench.Sessions.Add(new JournalSession
        {
            Id = "seance",
            CreatedAt = Day.AddDays(2),
            Entries =
            [
                new JournalEntry
                {
                    ChangeId = "M06.a",
                    ModuleId = "M06",
                    ChangeTitle = "Corriger M06.a",
                    Key = SettingKey.Registry("HKLM", @"Software\Essai", "M06.a"),
                    State = EntryState.Applied,
                },
            ],
        });
        await bench.ViewModel.ShowThreeMonthsAsync(bench.Store.Load());

        // Journal pas encore lu : rien n'est dit des corrections.
        Assert.DoesNotContain(bench.ViewModel.ThreeMonthsLines, line => line.Contains("correction", StringComparison.Ordinal));

        // Un audit avec les droits : la carte suit d'elle-même (un audit de plus, deux constats réglés, une correction en place).
        Assert.True(await bench.ViewModel.RunAuditAsync());

        var lines = bench.ViewModel.ThreeMonthsLines;
        var last = bench.KeptSnapshots[^1].At.LocalDateTime.ToString("g", Culture);
        Assert.Equal(3, lines.Count);
        Assert.Equal($"3 audits gardés sur ce PC depuis le premier, celui du {ShortDate(0)}.", lines[0]);
        Assert.Equal($"2 constats réglés entre l'audit du {FullDate(0)} et le dernier, celui du {last} : ils demandaient une action et n'en demandent plus.", lines[1]);
        Assert.Equal($"1 correction faite par MAUS toujours en place au dernier audit, celui du {last}.", lines[2]);
        Assert.DoesNotContain(nameof(Maus.Core.Engine.Broker.IMausEngine.ApplyAsync), bench.Fake.Calls);
    });

    [Fact]
    public void Several_fixes_in_place_are_counted_in_the_plural()
    {
        var at = Day.AddDays(4);
        var lines = MainViewModel.ThreeMonthsLinesOf(new Maus.Core.Follow.ThreeMonthsReview(2, Day) { FixesInPlace = 3, FixesCheckedAt = at });

        Assert.Equal($"3 corrections faites par MAUS toujours en place au dernier audit, celui du {FullDate(4)}.", lines[^1]);
    }

    [Fact]
    public void The_celebration_is_short_soft_and_always_the_same()
    {
        var plan = Motion.ConfettiPlan(600, 180);

        Assert.NotEmpty(plan);
        Assert.True(Motion.CelebrationLength <= TimeSpan.FromSeconds(2));
        Assert.All(plan, piece =>
        {
            Assert.True(piece.Delay + piece.Fall <= Motion.CelebrationLength);
            Assert.InRange(piece.X, 0, 600);
            Assert.InRange(piece.Drop, 0, 180);
        });

        // Une apparition progressive, jamais un éclat : un quart de seconde au moins, et jamais l'opacité pleine.
        Assert.True(Motion.ConfettiFadeIn >= TimeSpan.FromMilliseconds(200));
        Assert.True(Motion.ConfettiOpacity < 1);
        Assert.Equal(plan, Motion.ConfettiPlan(600, 180));
    }

    [Fact]
    public void No_confetti_when_animations_are_off_or_when_the_card_cannot_be_seen() => UiThread.Run(() =>
    {
        var enabled = Motion.IsEnabled;
        try
        {
            var canvas = new Canvas { Width = 400, Height = 150 };
            canvas.Measure(new System.Windows.Size(400, 150));
            canvas.Arrange(new System.Windows.Rect(0, 0, 400, 150));

            Motion.IsEnabled = false;
            Motion.Celebrate(canvas);
            Assert.Empty(canvas.Children);

            // Hors d'une fenêtre affichée, la carte ne se voit pas : la fête ne se joue pas pour personne.
            Motion.IsEnabled = true;
            Motion.Celebrate(canvas);
            Assert.Empty(canvas.Children);
        }
        finally
        {
            Motion.IsEnabled = enabled;
        }

        return Task.CompletedTask;
    });
}
