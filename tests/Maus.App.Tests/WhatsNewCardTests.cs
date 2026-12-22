using Maus.App.ViewModels;

namespace Maus.App.Tests;

/// <summary>Carte « Quoi de neuf » de l'accueil : la version n'est notée comme vue que quand la carte a pu être lue.</summary>
public sealed class WhatsNewCardTests
{
    private const string Before = "0.8.8";
    private const string Now = "0.8.8.1";

    private static TestBench Updated()
    {
        var bench = new TestBench();
        bench.Store.Save(bench.Store.Load() with { LastSeenVersion = Before });
        return bench;
    }

    /// <summary>L'enregistrement n'est pas attendu par l'interface : attendu ici, une seconde au plus.</summary>
    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public void Opened_on_the_workshop_the_card_waits_for_the_home_page() => UiThread.Run(async () =>
    {
        using var bench = Updated();
        bench.ViewModel.SelectedTab = MainViewModel.TabBenchmark;

        bench.ViewModel.ShowWhatsNewFor(Now, Before);
        await Task.Delay(100);
        Assert.True(bench.ViewModel.ShowWhatsNew);
        Assert.Equal(Before, bench.Store.Load().LastSeenVersion);

        bench.ViewModel.SelectedTab = MainViewModel.TabHome;
        await WaitForAsync(() => bench.Store.Load().LastSeenVersion == Now);
        Assert.True(bench.ViewModel.ShowWhatsNew);

        // Notée une seule fois.
        bench.Store.Save(bench.Store.Load() with { LastSeenVersion = Before });
        bench.ViewModel.SelectedTab = MainViewModel.TabHistory;
        bench.ViewModel.SelectedTab = MainViewModel.TabHome;
        await Task.Delay(100);
        Assert.Equal(Before, bench.Store.Load().LastSeenVersion);
    });

    [Fact]
    public void Opened_on_the_home_page_the_card_is_seen_at_once() => UiThread.Run(async () =>
    {
        using var bench = Updated();

        bench.ViewModel.ShowWhatsNewFor(Now, Before);

        Assert.True(bench.ViewModel.ShowWhatsNew);
        await WaitForAsync(() => bench.Store.Load().LastSeenVersion == Now);
    });

    [Fact]
    public void Without_anything_new_there_is_no_card_to_wait_for() => UiThread.Run(async () =>
    {
        using var bench = Updated();

        bench.ViewModel.ShowWhatsNewFor("9.9.9", "9.9.8");

        // L'ouverture de MAUS note alors elle-même la version.
        Assert.False(bench.ViewModel.ShowWhatsNew);
        await Task.Delay(100);
        Assert.Equal(Before, bench.Store.Load().LastSeenVersion);
    });
}
