using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Reporting;

namespace Maus.Core.Tests.Reporting;

public class TextReportTests
{
    /// <summary>Filtre qui ne connaît ni compte ni PC : seules les règles générales s'appliquent.</summary>
    private static readonly PrivacyFilter NoNames = new(null, null, null);

    private static AuditReport Report(string current) => new(
        new DateTimeOffset(2026, 9, 25, 14, 0, 0, TimeSpan.FromHours(2)),
        "0.2.0",
        new WindowsInfo("Windows 11 Famille", "Core", "25H2", 26200, 1000),
        new HardwareProfile
        {
            FormFactor = FormFactor.Desktop,
            Cpu = new CpuInfo("AMD Ryzen 7 5800X", HardwareVendor.Amd, 8, 16),
        },
        true,
        [
            new ModuleResult("M12", "Applications au démarrage",
            [
                new Finding
                {
                    Id = "M12.a",
                    Title = "Outil de Jean",
                    Status = FindingStatus.Improvable,
                    Current = current,
                    Explanation = @"Lancé depuis C:\Users\Jean\AppData\Local\Outil",
                    Advice = "Désactiver sur BUREAU-42",
                },
            ], TimeSpan.FromSeconds(1)),
        ]);

    [Fact]
    public void The_text_report_masks_the_user_name_and_the_pc_name_when_asked()
    {
        // « maus > rapport.txt » : le fichier part aussi volontiers que le HTML ou le résumé.
        var report = Report(@"""C:\Users\Jean\AppData\Local\Outil\outil.exe"" /tray");
        var text = new StringWriter();

        TextReport.Write(report, text, useColor: false, new PrivacyFilter("Jean", "BUREAU-42", @"C:\Users\Jean"));

        var written = text.ToString();
        Assert.DoesNotContain("Jean", written, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BUREAU-42", written, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"%USERPROFILE%\AppData\Local\Outil\outil.exe", written, StringComparison.Ordinal);
        Assert.Contains("[nom-du-pc]", written, StringComparison.Ordinal);
    }

    [Fact]
    public void Unread_controls_are_said_next_to_the_score()
    {
        var text = new StringWriter();

        TextReport.Write(Report("x") with { Modules = [new ModuleResult("M11", "Santé", [new Finding { Id = "M11.a", Title = "a", Status = FindingStatus.Unknown, Explanation = "e" }], TimeSpan.Zero)] }, text, useColor: false, NoNames);

        // Le score d'abord, puis ce qui n'y compte pas.
        var written = text.ToString();
        var score = written.IndexOf("Score de santé MAUS : 100/100 (excellent)", StringComparison.Ordinal);
        Assert.True(score >= 0 && score < written.IndexOf("1 contrôle non lu ne compte pas dans ce score.", StringComparison.Ordinal));
    }

    [Fact]
    public void A_wanted_finding_says_what_it_was()
    {
        var text = new StringWriter();
        var wanted = new Finding { Id = "M11.a", Title = "a", Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Problem, Explanation = "e" };

        TextReport.Write(Report("x") with { Modules = [new ModuleResult("M11", "Santé", [wanted], TimeSpan.Zero)] }, text, useColor: false, NoNames);

        Assert.Contains("Voulu (était : Problème)", text.ToString(), StringComparison.Ordinal);
        // Rien à dire de plus : le score est là, sans phrase sur un contrôle non lu.
        Assert.Contains("Score de santé MAUS : 100/100 (excellent)", text.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("dans ce score", text.ToString(), StringComparison.Ordinal);
    }
}
