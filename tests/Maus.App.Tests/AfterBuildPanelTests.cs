using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Maus.App.ViewModels;
using Maus.Core;

namespace Maus.App.Tests;

/// <summary>
/// Carte « Bilan après montage » de la page « Suivi » (0.8.7.2) : fermée tant qu'on ne l'ouvre pas, elle reprend les constats de
/// l'audit de la fenêtre. Le panneau n'est pas rendu (jamais de <c>new App()</c>) : ses liaisons sont vérifiées contre les types.
/// </summary>
public sealed partial class AfterBuildPanelTests
{
    private static Finding Finding(string id, FindingStatus status, string current) => new()
    {
        Id = id,
        Title = "Titre de " + id,
        Status = status,
        Explanation = "x",
        Current = current,
    };

    [Fact]
    public void The_card_opens_on_demand_and_says_when_the_audit_has_not_run() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var model = bench.ViewModel;

        Assert.False(model.ShowAfterBuild);
        Assert.Empty(model.AfterBuildRows);
        Assert.False(model.HasAfterBuildStatus);
        Assert.Equal("Afficher le bilan", model.AfterBuildToggleLabel);

        model.ToggleAfterBuildCommand.Execute(null);

        Assert.True(model.ShowAfterBuild);
        Assert.Equal("Masquer le bilan", model.AfterBuildToggleLabel);
        Assert.Empty(model.AfterBuildRows);
        Assert.True(model.AfterBuildNeedsAudit);
        Assert.Contains("pas encore été lancé", model.AfterBuildStatus, StringComparison.Ordinal);
        Assert.Empty(bench.Fake.Calls);
        return Task.CompletedTask;
    });

    [Fact]
    public void After_an_audit_each_line_comes_from_a_finding_and_opens_its_module() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M10", "RAM", [Finding("M10.xmp", FindingStatus.Improvable, "4800 MT/s (vitesse standard JEDEC)")], TimeSpan.Zero));
        bench.Results.Add(new("M14", "Écran", [Finding("M14.refresh.display-1", FindingStatus.Ok, "144 Hz"), Finding("M14.hdr.display-1", FindingStatus.Info, "activé")], TimeSpan.Zero));
        var model = bench.ViewModel;
        await model.RunAuditAsync();

        // Fermée, elle ne montre rien, même après l'audit.
        Assert.Empty(model.AfterBuildRows);
        model.ToggleAfterBuildCommand.Execute(null);

        Assert.False(model.AfterBuildNeedsAudit);
        Assert.Contains("D'après l'audit du", model.AfterBuildStatus, StringComparison.Ordinal);
        Assert.Equal(2, model.AfterBuildRows.Count);
        var first = model.AfterBuildRows[0];
        Assert.True(first.ToCheck);
        Assert.StartsWith("À voir : Titre de M10.xmp", first.Text, StringComparison.Ordinal);
        Assert.Contains(": 144 Hz. Rien à signaler.", model.AfterBuildRows[1].Text, StringComparison.Ordinal);
        Assert.Equal(first.Text, first.ToString());

        first.OpenFinding.Execute(null);

        Assert.Equal(MainViewModel.TabFindings, model.SelectedTab);
        Assert.True(model.ShowByModule);
        Assert.Equal("M10", model.SelectedModule?.Id);
        Assert.False(model.ShowConforming);

        // « Rien à signaler » mène à un constat conforme : la case se coche pour qu'il se voie.
        model.AfterBuildRows[1].OpenFinding.Execute(null);

        Assert.Equal("M14", model.SelectedModule?.Id);
        Assert.Contains(model.SelectedModuleFindings, f => f.Id == "M14.refresh.display-1");
    });

    [Fact]
    public void Without_an_audit_in_the_window_the_last_kept_audit_is_used_dated_and_without_the_open_button() => UiThread.Run(() =>
    {
        var at = new DateTimeOffset(2026, 11, 28, 18, 30, 0, TimeSpan.Zero);
        using var bench = new TestBench(new Maus.Core.Reporting.AuditSnapshot(at, "1", 80, [new("M10.xmp", "M10", "Vitesse de la mémoire", FindingStatus.Improvable)]));
        var model = bench.ViewModel;

        model.ToggleAfterBuildCommand.Execute(null);

        var row = Assert.Single(model.AfterBuildRows);
        Assert.Equal("À voir : Vitesse de la mémoire.", row.Text);
        Assert.True(row.ToCheck);
        Assert.False(row.CanOpen);
        Assert.True(model.AfterBuildNeedsAudit);
        Assert.Contains("dernier audit gardé", model.AfterBuildStatus, StringComparison.Ordinal);
        Assert.Contains(at.LocalDateTime.ToString("g", Maus.Core.Localization.Texts.Culture), model.AfterBuildStatus, StringComparison.Ordinal);
        Assert.Empty(bench.Fake.Calls);
        return Task.CompletedTask;
    });

    [Fact]
    public void An_audit_without_these_findings_says_so() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.a")], TimeSpan.Zero));
        var model = bench.ViewModel;
        await model.RunAuditAsync();

        model.ToggleAfterBuildCommand.Execute(null);

        Assert.Empty(model.AfterBuildRows);
        Assert.Contains("aucun de ces réglages", model.AfterBuildStatus, StringComparison.Ordinal);
    });

    [Fact]
    public void Every_binding_of_the_panel_exists()
    {
        var names = typeof(MainViewModel).GetProperties().Select(p => p.Name)
            .Concat(typeof(AfterBuildRow).GetProperties().Select(p => p.Name))
            .ToHashSet(StringComparer.Ordinal);

        var bindings = Binding().Matches(File.ReadAllText(PanelFile())).Select(m => m.Groups[1].Value).ToList();

        Assert.NotEmpty(bindings);
        Assert.All(bindings, name => Assert.Contains(name, names));
    }

    private static string PanelFile([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Maus.App", "Views", "Follow", "AfterBuildPanel.xaml"));

    [GeneratedRegex(@"\{Binding\s+(\w+)")]
    private static partial Regex Binding();
}
