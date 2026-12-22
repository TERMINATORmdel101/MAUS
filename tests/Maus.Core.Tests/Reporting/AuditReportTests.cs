using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Reporting;

namespace Maus.Core.Tests.Reporting;

public class AuditReportTests
{
    [Fact]
    public void The_json_export_leaves_out_the_lists_kept_only_for_the_next_comparison()
    {
        // Jusqu'à 500 noms d'appareils ou de tâches, que personne ne voit à l'écran : un nom donné par l'utilisateur échappe au masquage.
        var report = new AuditReport(
            new DateTimeOffset(2026, 9, 25, 14, 0, 0, TimeSpan.FromHours(2)),
            "0.2.0",
            new WindowsInfo("Windows 11 Famille", "Core", "25H2", 26200, 1000),
            new HardwareProfile { Cpu = new CpuInfo("AMD Ryzen 7 5800X", HardwareVendor.Amd, 8, 16) },
            true,
            [
                new ModuleResult("M17", "Périphériques et pilotes",
                [
                    new Finding
                    {
                        Id = "M17.drivers",
                        Title = "Pilotes hors Microsoft",
                        Status = FindingStatus.Info,
                        Explanation = "e",
                        Followed = [new FollowedItem("Imprimante de Marie", "1.0")],
                        FormerCurrent = "ancien texte",
                        ShortCurrent = "texte court",
                        State = new WantedState("situation"),
                        Measures = new Dictionary<string, double> { ["count"] = 1 },
                    },
                ], TimeSpan.Zero),
            ]);

        var json = report.ToJson(new PrivacyFilter(null, null, null));

        Assert.DoesNotContain("Imprimante de Marie", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Followed", json, StringComparison.Ordinal);
        Assert.DoesNotContain("ancien texte", json, StringComparison.Ordinal);
        Assert.DoesNotContain("texte court", json, StringComparison.Ordinal);
        Assert.DoesNotContain("situation", json, StringComparison.Ordinal);
        Assert.Contains("Pilotes hors Microsoft", json, StringComparison.Ordinal);

        // L'avis n'a son champ que s'il y a quelque chose à dire.
        Assert.DoesNotContain("\"Notice\"", json, StringComparison.Ordinal);
        Assert.Contains("n'a pas pu être relu", (report with { Notice = AuditReport.NotReadAgainNote }).ToJson(new PrivacyFilter(null, null, null)), StringComparison.Ordinal);

        // Le rapport lui-même garde sa liste : elle sert au résumé de l'audit et à la comparaison suivante.
        Assert.NotNull(report.Modules[0].Findings[0].Followed);
    }
}
