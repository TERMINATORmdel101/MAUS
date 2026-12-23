using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Reporting;

namespace Maus.App.Tests;

/// <summary>Suivi, « Windows a-t-il défait mes réglages ? » : rien ne se lance tout seul, et rien de non lu n'est dit sain.</summary>
public sealed partial class WindowsUndidPanelTests
{
    private const string Build = "26200.1000";

    private static readonly DateTimeOffset Yesterday = DateTimeOffset.Now.AddDays(-1);

    private static TestBench Bench(params AuditSnapshot[] kept)
    {
        var bench = new TestBench(kept);
        bench.ViewModel.ReadWindowsBuild = () => Build;
        return bench;
    }

    private static JournalSession Session(DateTimeOffset at, params string[] ids) => new()
    {
        Id = "seance",
        CreatedAt = at,
        Entries =
        [
            .. ids.Select(id => new JournalEntry
            {
                ChangeId = id,
                ModuleId = "M06",
                ChangeTitle = "Corriger " + id,
                Key = TestBench.Key(id),
                State = EntryState.Applied,
            }),
        ],
    };

    private static AuditSnapshot Kept(string build, params (string Id, FindingStatus Status)[] findings) =>
        new(Yesterday.AddHours(1), build, 80, [.. findings.Select(f => new SnapshotFinding(f.Id, "M06", "Titre", f.Status))]);

    [Fact]
    public void Without_rights_nothing_is_read_and_it_is_not_presented_as_healthy() => UiThread.Run(async () =>
    {
        using var bench = Bench(Kept(Build, ("M06.a", FindingStatus.Ok)));
        bench.Sessions.Add(Session(Yesterday, "M06.a"));
        bench.ViewModel.CanReadJournalSilently = () => false;

        await bench.ViewModel.ShowWindowsUndidAsync();

        // Lire le journal par le moteur demanderait une autorisation que personne n'a voulue.
        Assert.DoesNotContain(nameof(IMausEngine.BrowseJournalAsync), bench.Fake.Calls);
        Assert.DoesNotContain(nameof(IMausEngine.RunAuditAsync), bench.Fake.Calls);
        Assert.Empty(bench.Questions);
        Assert.True(bench.ViewModel.WindowsUndidNeedsRights);
        Assert.False(bench.ViewModel.WindowsUndidCanAudit);
        Assert.Empty(bench.ViewModel.WindowsUndidRows);
        Assert.Contains("Non lu sans droits", bench.ViewModel.WindowsUndidSummary, StringComparison.Ordinal);
        Assert.Contains("Toutes les fonctionnalités", bench.ViewModel.WindowsUndidNextStep, StringComparison.Ordinal);
    });

    [Fact]
    public void An_empty_journal_says_what_will_fill_it_and_runs_nothing() => UiThread.Run(async () =>
    {
        using var bench = Bench();

        await bench.ViewModel.ShowWindowsUndidAsync();

        Assert.Contains(nameof(IMausEngine.BrowseJournalAsync), bench.Fake.Calls);
        Assert.DoesNotContain(nameof(IMausEngine.RunAuditAsync), bench.Fake.Calls);
        Assert.DoesNotContain(nameof(IMausEngine.PlanAsync), bench.Fake.Calls);
        Assert.Empty(bench.ViewModel.WindowsUndidRows);
        Assert.Contains("aucune correction", bench.ViewModel.WindowsUndidSummary, StringComparison.Ordinal);
        Assert.True(bench.ViewModel.WindowsUndidCanAudit);
        Assert.Contains("Aucun audit", bench.ViewModel.WindowsUndidBuildNote, StringComparison.Ordinal);
    });

    [Fact]
    public void A_journal_that_cannot_be_read_is_said_and_never_called_empty() => UiThread.Run(async () =>
    {
        using var bench = Bench();
        bench.Fake.Answers[nameof(IMausEngine.BrowseJournalAsync)] = _ => new IOException("disque");

        await bench.ViewModel.ShowWindowsUndidAsync();

        Assert.Empty(bench.ViewModel.WindowsUndidRows);
        Assert.DoesNotContain("aucune correction", bench.ViewModel.WindowsUndidSummary, StringComparison.Ordinal);
        Assert.Contains("n'a pas pu être lu", bench.ViewModel.WindowsUndidNotice, StringComparison.Ordinal);
    });

    [Fact]
    public void Sessions_set_aside_for_good_never_promise_an_answer_later() => UiThread.Run(async () =>
    {
        using var bench = Bench();
        bench.Fake.Answers[nameof(IMausEngine.BrowseJournalAsync)] = _ => new JournalListing([], 0, FolderSetAsideAt: Yesterday);

        await bench.ViewModel.ShowWindowsUndidAsync();

        Assert.Contains("n'a rien à contrôler", bench.ViewModel.WindowsUndidSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("pour l'instant", bench.ViewModel.WindowsUndidSummary, StringComparison.Ordinal);
        Assert.Contains("mis de côté", bench.ViewModel.WindowsUndidNotice, StringComparison.Ordinal);

        // Un fichier occupé un instant : là, réessayer peut suffire.
        bench.Fake.Answers[nameof(IMausEngine.BrowseJournalAsync)] = _ => new JournalListing([], 1, FolderSetAsideAt: Yesterday);
        await bench.ViewModel.RunAuditAsync();
        await bench.ViewModel.ShowWindowsUndidAsync();
        Assert.Contains("pour l'instant", bench.ViewModel.WindowsUndidSummary, StringComparison.Ordinal);
    });

    [Fact]
    public void An_engine_that_fails_during_the_reading_does_not_crash_the_card() => UiThread.Run(async () =>
    {
        using var bench = Bench();
        bench.Fake.Answers[nameof(IMausEngine.BrowseJournalAsync)] = _ => new InvalidOperationException("moteur");

        await bench.ViewModel.ShowWindowsUndidAsync();

        Assert.Empty(bench.ViewModel.WindowsUndidRows);
        Assert.Contains("ne peut pas répondre", bench.ViewModel.WindowsUndidSummary, StringComparison.Ordinal);
        Assert.Contains("n'a pas pu être lu", bench.ViewModel.WindowsUndidNotice, StringComparison.Ordinal);
    });

    [Fact]
    public void A_journal_refused_after_an_audit_is_never_taken_for_an_empty_one() => UiThread.Run(async () =>
    {
        using var bench = Bench();
        bench.Fake.Answers[nameof(IMausEngine.BrowseJournalAsync)] = _ => new EngineDeclinedException("refusé");
        await bench.ViewModel.RunAuditAsync();

        // Sans moteur, la carte dit qu'elle n'a pas lu, jamais « aucune correction ».
        bench.ViewModel.CanReadJournalSilently = () => false;
        await bench.ViewModel.ShowWindowsUndidAsync();

        Assert.Contains("Non lu sans droits", bench.ViewModel.WindowsUndidSummary, StringComparison.Ordinal);
    });

    [Fact]
    public void After_a_windows_update_the_kept_audit_is_dated_and_no_audit_starts() => UiThread.Run(async () =>
    {
        using var bench = Bench(Kept("26200.900", ("M06.a", FindingStatus.Ok)));
        bench.Sessions.Add(Session(Yesterday, "M06.a"));

        await bench.ViewModel.ShowWindowsUndidAsync();

        Assert.DoesNotContain(nameof(IMausEngine.RunAuditAsync), bench.Fake.Calls);
        Assert.True(bench.ViewModel.HasWindowsUndidBuildChange);
        Assert.False(bench.ViewModel.HasWindowsUndidPlainBuildNote);
        Assert.Contains("26200.900", bench.ViewModel.WindowsUndidBuildNote, StringComparison.Ordinal);
        Assert.Contains(Build, bench.ViewModel.WindowsUndidBuildNote, StringComparison.Ordinal);
        Assert.Contains("dernier audit lancé à la main", bench.ViewModel.WindowsUndidBuildNote, StringComparison.Ordinal);
        Assert.Equal("En place", Assert.Single(bench.ViewModel.WindowsUndidInPlaceRows).State);
        Assert.Equal("Sur 1 correction que vous n'avez pas annulée\u00A0: 1 est toujours en place.", bench.ViewModel.WindowsUndidSummary);
    });

    [Fact]
    public void The_same_build_is_said_plainly() => UiThread.Run(async () =>
    {
        using var bench = Bench(Kept(Build, ("M06.a", FindingStatus.Ok)));

        await bench.ViewModel.ShowWindowsUndidAsync();

        Assert.False(bench.ViewModel.HasWindowsUndidBuildChange);
        Assert.True(bench.ViewModel.HasWindowsUndidPlainBuildNote);
        Assert.StartsWith("Dernier audit lancé à la main", bench.ViewModel.WindowsUndidBuildNote, StringComparison.Ordinal);
        Assert.Contains($"Windows n'a pas changé de version depuis (build {Build})", bench.ViewModel.WindowsUndidBuildNote, StringComparison.Ordinal);
    });

    [Fact]
    public void An_unreadable_windows_version_claims_no_change() => UiThread.Run(async () =>
    {
        using var bench = Bench(Kept(Build, ("M06.a", FindingStatus.Ok)));
        bench.ViewModel.ReadWindowsBuild = () => null;

        await bench.ViewModel.ShowWindowsUndidAsync();

        Assert.False(bench.ViewModel.HasWindowsUndidBuildChange);
        Assert.Contains("n'a pas pu être comparée", bench.ViewModel.WindowsUndidBuildNote, StringComparison.Ordinal);
    });

    [Fact]
    public void After_an_audit_a_fix_proposed_again_leads_to_the_fixes_page_and_writes_nothing() => UiThread.Run(async () =>
    {
        using var bench = Bench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a"), TestBench.Finding("M06.b", FindingStatus.Ok)], TimeSpan.Zero));
        bench.Plan.Add(TestBench.Change("M06.a", recommended: false));
        bench.Sessions.Add(Session(Yesterday, "M06.a", "M06.b"));

        await bench.ViewModel.ShowWindowsUndidAsync();
        Assert.Equal(["Non contrôlée", "Non contrôlée"], bench.ViewModel.WindowsUndidRows.Select(r => r.State));

        // Le bouton lance l'audit : la carte se met à jour d'elle-même, à la fin.
        Assert.True(await bench.ViewModel.RunAuditAsync());

        var row = Assert.Single(bench.ViewModel.WindowsUndidRows);
        Assert.Equal("N'est plus en place", row.State);
        Assert.Contains("Windows, une mise à jour, un autre programme ou vous-même", row.Detail, StringComparison.Ordinal);
        Assert.Equal("En place", Assert.Single(bench.ViewModel.WindowsUndidInPlaceRows).State);
        Assert.Equal("Sur 2 corrections que vous n'avez pas annulées\u00A0: 1 n'est plus en place, 1 est toujours en place.", bench.ViewModel.WindowsUndidSummary);
        Assert.True(bench.ViewModel.HasComeBackChanges);
        Assert.Contains("Rien n'est réappliqué", bench.ViewModel.WindowsUndidNextStep, StringComparison.Ordinal);
        Assert.Contains("décochez-le", bench.ViewModel.WindowsUndidNextStep, StringComparison.Ordinal);
        Assert.Equal("Recocher les corrections qui ne sont plus en place (1)", bench.ViewModel.RecheckComeBackLabel);

        var change = bench.ViewModel.Changes.Single();
        Assert.False(change.IsSelected);
        bench.ViewModel.WindowsUndidRecheckCommand.Execute(null);

        Assert.True(change.IsSelected);
        Assert.Equal(MainViewModel.TabFixes, bench.ViewModel.SelectedTab);
        Assert.DoesNotContain(nameof(IMausEngine.ApplyAsync), bench.Fake.Calls);
    });

    /// <summary>Constat encore en écart, et rien à refaire dans le plan : la carte et l'Historique ne disent ni « en place », ni « plus en place ».</summary>
    [Fact]
    public void A_fix_the_audit_says_nothing_about_is_not_checked_on_the_card_and_done_in_the_history() => UiThread.Run(async () =>
    {
        using var bench = Bench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Problem)], TimeSpan.Zero));
        bench.Sessions.Add(Session(Yesterday, "M06.a"));

        await bench.ViewModel.ShowWindowsUndidAsync();
        Assert.True(await bench.ViewModel.RunAuditAsync());

        var row = Assert.Single(bench.ViewModel.WindowsUndidRows);
        Assert.Equal("Non contrôlée", row.State);
        Assert.Contains("ne permet pas de dire si elle tient encore", row.Detail, StringComparison.Ordinal);
        Assert.Empty(bench.ViewModel.WindowsUndidNextStep);
        Assert.Equal("faite", bench.ViewModel.Sessions.Single().Changes.Single().State);
        Assert.True(bench.ViewModel.Sessions.Single().Changes.Single().CanRevert);
    });

    [Fact]
    public void Rights_closed_after_the_reading_keep_the_list_and_only_offer_the_rights_button() => UiThread.Run(async () =>
    {
        using var bench = Bench(Kept(Build, ("M06.a", FindingStatus.Ok)));
        bench.Sessions.Add(Session(Yesterday, "M06.a"));
        await bench.ViewModel.ShowWindowsUndidAsync();
        bench.Fake.Calls.Clear();

        bench.ViewModel.CanReadJournalSilently = () => false;
        await bench.ViewModel.ShowWindowsUndidAsync();

        Assert.Empty(bench.Fake.Calls);
        Assert.Single(bench.ViewModel.WindowsUndidInPlaceRows);
        Assert.True(bench.ViewModel.WindowsUndidNeedsRights);
        Assert.Contains("dernière lecture du journal", bench.ViewModel.WindowsUndidNextStep, StringComparison.Ordinal);
    });

    [Fact]
    public void A_limited_audit_does_not_turn_the_kept_comparison_into_something_else() => UiThread.Run(async () =>
    {
        using var bench = Bench(Kept(Build, ("M06.a", FindingStatus.Problem)));
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a", FindingStatus.Unknown)], TimeSpan.Zero));
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        bench.Sessions.Add(Session(Yesterday, "M06.a"));
        await bench.ViewModel.ShowWindowsUndidAsync();

        await bench.ViewModel.RunAuditAsync();
        await bench.ViewModel.ShowWindowsUndidAsync();

        var row = Assert.Single(bench.ViewModel.WindowsUndidRows);
        Assert.Equal("N'est plus en place", row.State);
        Assert.False(bench.ViewModel.HasComeBackChanges);
        Assert.Contains("Relancez l'audit", bench.ViewModel.WindowsUndidNextStep, StringComparison.Ordinal);
    });

    /// <summary>Aucun audit depuis l'ouverture de MAUS : l'Historique se sert du même audit gardé que cette carte.</summary>
    [Theory]
    [InlineData(FindingStatus.Problem, "N'est plus en place", "n'est plus en place")]
    [InlineData(FindingStatus.Ok, "En place", "en place")]
    [InlineData(FindingStatus.Unknown, "Non contrôlée", "faite")]
    public void The_history_says_the_same_as_the_card_without_a_new_audit(FindingStatus kept, string card, string history) => UiThread.Run(async () =>
    {
        using var bench = Bench(Kept(Build, ("M06.a", kept)));
        bench.Sessions.Add(Session(Yesterday, "M06.a"));

        await bench.ViewModel.ShowWindowsUndidAsync();

        Assert.DoesNotContain(nameof(IMausEngine.RunAuditAsync), bench.Fake.Calls);
        Assert.Equal(card, bench.ViewModel.WindowsUndidRows.Concat(bench.ViewModel.WindowsUndidInPlaceRows).Single().State);
        Assert.Equal(history, bench.ViewModel.Sessions.Single().Changes.Single().State);
    });

    [Fact]
    public void Only_the_fixes_in_place_are_folded_away() => UiThread.Run(async () =>
    {
        string[] ids = [.. Enumerable.Range(0, 21).Select(i => $"M06.f{i:00}")];
        using var bench = Bench(Kept(Build, [.. ids.Take(20).Select((id, i) => (id, i < 17 ? FindingStatus.Ok : FindingStatus.Problem))]));
        bench.Sessions.Add(Session(Yesterday, ids));

        await bench.ViewModel.ShowWindowsUndidAsync();

        // La 21e n'a pas été relue par l'audit : non contrôlée, elle reste visible avec les trois qui ne sont plus en place.
        Assert.Equal(3, bench.ViewModel.WindowsUndidRows.Count(r => r.State == "N'est plus en place"));
        Assert.Equal(1, bench.ViewModel.WindowsUndidRows.Count(r => r.State == "Non contrôlée"));
        Assert.Equal(4, bench.ViewModel.WindowsUndidRows.Count);
        Assert.Equal(17, bench.ViewModel.WindowsUndidInPlaceRows.Count);
        Assert.All(bench.ViewModel.WindowsUndidInPlaceRows, r => Assert.Equal("En place", r.State));
        Assert.True(bench.ViewModel.HasWindowsUndidInPlaceRows);
        Assert.Equal("Sur 21 corrections que vous n'avez pas annulées\u00A0: 3 ne sont plus en place, 17 sont toujours en place, 1 non contrôlée.", bench.ViewModel.WindowsUndidSummary);

        var folded = System.Xml.Linq.XDocument.Load(PanelPath()).Descendants().Single(e => e.Name.LocalName == "Expander").Descendants()
            .Select(e => e.Attribute("ItemsSource")?.Value).OfType<string>();
        Assert.Equal("{Binding WindowsUndidInPlaceRows}", Assert.Single(folded));
    });

    [Fact]
    public void Every_binding_of_the_panel_exists()
    {
        // La carte ne se rend pas sans les ressources de l'application : une liaison mal écrite passerait sans erreur.
        var paths = Binding().Matches(File.ReadAllText(PanelPath())).Select(m => m.Groups[1].Value).Distinct().ToList();

        var known = typeof(MainViewModel).GetProperties().Concat(typeof(WindowsUndidRow).GetProperties()).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(paths);
        Assert.DoesNotContain(paths, p => !known.Contains(p));
    }

    private static string PanelPath([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Maus.App", "Views", "Follow", "WindowsUndidPanel.xaml"));

    [GeneratedRegex(@"\{Binding (\w+)\b(?!\s*=)")]
    private static partial Regex Binding();
}
