using Maus.Core.Follow;

namespace Maus.Core.Tests.Follow;

/// <summary>Bilan après montage (0.8.7.2) : seulement des constats qui existent déjà, avec leur verdict, rien de mesuré ni de jugé ici.</summary>
public class AfterBuildTests
{
    private static Finding Finding(string id, FindingStatus status, string? current = null, string? expected = null, FindingStatus? acknowledgedFrom = null) => new()
    {
        Id = id,
        Title = "Titre de " + id,
        Status = status,
        Explanation = "x",
        Current = current,
        Expected = expected,
        AcknowledgedFrom = acknowledgedFrom,
    };

    private static IReadOnlyList<AfterBuildLine> Review(params (string Module, Finding Finding)[] findings) =>
        AfterBuildReview.Build(PartCheck.From(findings.GroupBy(f => f.Module).Select(g => new ModuleResult(g.Key, g.Key, [.. g.Select(x => x.Finding)], TimeSpan.Zero))));

    [Fact]
    public void Only_the_settings_left_after_a_build_are_gathered_what_to_check_first()
    {
        var lines = Review(
            ("M10", Finding("M10.xmp", FindingStatus.Ok, "6000 MT/s")),
            ("M14", Finding("M14.refresh.display-1", FindingStatus.Warning, "60 Hz", "144 Hz (maximum en 2560×1440)")),
            ("M14", Finding("M14.hdr.display-1", FindingStatus.Info)),
            ("M06", Finding("M06.animations", FindingStatus.Improvable)),
            ("M09", Finding("M09.resizable-bar.gpu-0", FindingStatus.Improvable, "inactif (fenêtre de 256 Mio)")),
            ("M09", Finding("M09.driver.gpu-0", FindingStatus.Warning)));

        Assert.Equal(["M14.refresh.display-1", "M09.resizable-bar.gpu-0", "M10.xmp"], lines.Select(l => l.FindingId));
        Assert.Equal([true, true, false], lines.Select(l => l.ToCheck));
        Assert.Equal(["M14", "M09", "M10"], lines.Select(l => l.ModuleId));
        Assert.Equal("À voir : Titre de M14.refresh.display-1. Constaté : 60 Hz. Attendu : 144 Hz (maximum en 2560×1440).", lines[0].Text);
        Assert.Equal("Titre de M10.xmp : 6000 MT/s. Rien à signaler.", lines[2].Text);
    }

    [Fact]
    public void Each_finding_of_the_card_is_recognised_and_nothing_close_to_it()
    {
        string[] gathered = ["M14.adapter.display-2", "M14.refresh.display-2", "M10.xmp", "M10.dual-channel", "M09.basic-display-driver", "M09.pcie-link.gpu-1", "M09.resizable-bar.gpu-1"];
        string[] others = ["M14.adapter.", "M14.refresh", "M10.xmp-2", "M10.dual-channel.extra", "M09.basic-display-driver-old", "M09.pcie-linked", "M14.connector.display-2"];

        var lines = Review([.. gathered.Concat(others).Select(id => (id[..3], Finding(id, FindingStatus.Ok)))]);

        Assert.Equal(gathered, lines.Select(l => l.FindingId));
    }

    [Fact]
    public void Unread_and_wanted_findings_are_said_as_such()
    {
        var lines = Review(
            ("M10", Finding("M10.dual-channel", FindingStatus.Unknown)),
            ("M14", Finding("M14.refresh.display-1", FindingStatus.Info, "60 Hz", acknowledgedFrom: FindingStatus.Warning)));

        Assert.All(lines, l => Assert.False(l.ToCheck));
        Assert.Contains(lines, l => l.Text.Contains("non lu à cet audit", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Text == "Titre de M14.refresh.display-1 : 60 Hz. Marqué « voulu » par vous.");
    }

    [Fact]
    public void An_unread_finding_gives_the_reason_of_its_module_and_not_a_guess_about_rights()
    {
        var unread = Finding("M14.refresh.display-1", FindingStatus.Unknown) with { Explanation = "Fréquence actuelle de l'écran illisible." };

        var line = Assert.Single(Review(("M14", unread)));

        Assert.Equal("Titre de M14.refresh.display-1 : non lu à cet audit. Fréquence actuelle de l'écran illisible.", line.Text);
        Assert.DoesNotContain("droits", line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void From_a_kept_audit_a_wanted_finding_is_not_to_check_and_an_unread_one_keeps_the_general_wording()
    {
        var kept = new Maus.Core.Reporting.AuditSnapshot(DateTimeOffset.Now, "1", 80,
        [
            new("M14.refresh.display-1", "M14", "Fréquence de l'écran", FindingStatus.Warning, Acknowledged: true),
            new("M10.xmp", "M10", "Vitesse de la mémoire", FindingStatus.Improvable),
            new("M10.dual-channel", "M10", "Double canal", FindingStatus.Unknown),
        ]);

        var lines = AfterBuildReview.Build(PartCheck.From(kept));

        Assert.Equal(["M10.xmp", "M14.refresh.display-1", "M10.dual-channel"], lines.Select(l => l.FindingId));
        Assert.Equal([true, false, false], lines.Select(l => l.ToCheck));
        Assert.Equal("À voir : Vitesse de la mémoire.", lines[0].Text);
        Assert.Equal("Fréquence de l'écran : marqué « voulu » par vous.", lines[1].Text);
        Assert.Equal("Double canal : lors de cet audit, MAUS n'a pas pu conclure. Refaites un audit pour voir le détail.", lines[2].Text);
    }

    [Fact]
    public void Without_any_of_these_findings_the_review_is_empty()
    {
        Assert.Empty(Review(("M06", Finding("M06.animations", FindingStatus.Improvable))));
        Assert.Empty(AfterBuildReview.Build([]));
    }
}
