using Maus.Core.Modules.M02Repair;
using Maus.Core.Platform;

namespace Maus.Core.Tests.Modules.M02Repair;

/// <summary>Faux lecteur DISM : renvoie un état, ou lève l'exception donnée.</summary>
internal sealed class FakeImageHealth(ImageHealth health, Exception? error = null) : IImageHealthChecker
{
    public int Calls { get; private set; }

    public ImageHealth Check(TimeSpan timeout)
    {
        Calls++;
        return error is null ? health : throw error;
    }
}

public class ComponentStoreTests
{
    private static async Task<Finding> Detect(FakeImageHealth dism, bool elevated = true)
    {
        var findings = await new WindowsHealthModule(@"C:\Windows", dism).DetectAsync(
            TestContext.Create(elevated: elevated, files: new FakeFiles().SetDrive(@"C:\", 100L << 30, 500L << 30)),
            CancellationToken.None);
        return findings.Single(f => f.Id == "M02.component-store");
    }

    [Theory]
    [InlineData(ImageHealth.Healthy, FindingStatus.Ok)]
    [InlineData(ImageHealth.Repairable, FindingStatus.Warning)]
    [InlineData(ImageHealth.NotRepairable, FindingStatus.Problem)]
    public async Task Dism_state_gives_the_verdict(ImageHealth health, FindingStatus expected)
    {
        var finding = await Detect(new FakeImageHealth(health));

        Assert.Equal(expected, finding.Status);
        Assert.NotNull(finding.Advice);
        Assert.False(finding.Fixable);

        // Seule la réinstallation sur place passe par les Paramètres (Récupération) ; sinon, l'onglet Corrections de MAUS.
        Assert.Equal(health == ImageHealth.NotRepairable ? "ms-settings:recovery" : null, finding.SettingsPage);

        // Les mots de Windows en français, ceux que la personne voit à l'écran.
        Assert.Equal(health == ImageHealth.NotRepairable, finding.Advice.Contains("« Résoudre les problèmes à l'aide de Windows Update », bouton « Réinstaller maintenant »", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_admin_rights_dism_is_not_called()
    {
        var dism = new FakeImageHealth(ImageHealth.Healthy);

        var finding = await Detect(dism, elevated: false);

        Assert.Equal(FindingStatus.Unknown, finding.Status);
        Assert.Equal(0, dism.Calls);
    }

    [Fact]
    public async Task Busy_or_missing_dism_is_unknown_never_a_problem()
    {
        var finding = await Detect(new FakeImageHealth(ImageHealth.Healthy, new DataSourceUnavailableException("maintenance en cours")));

        Assert.Equal(FindingStatus.Unknown, finding.Status);
        Assert.Contains("maintenance en cours", finding.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refused_elevation_is_admin_required()
    {
        var finding = await Detect(new FakeImageHealth(ImageHealth.Healthy, new MausAccessDeniedException("refusé")));

        Assert.Equal(FindingStatus.Unknown, finding.Status);
    }
}

public class RepairConsoleTests
{
    [Fact]
    public async Task Dism_runs_before_sfc_without_any_command_window_and_sfc_runs_even_if_dism_fails()
    {
        var runs = new List<string>();

        var message = await RepairConsole.RunAsync(
            (tool, arguments, _, _) =>
            {
                runs.Add(tool + " " + string.Join(' ', arguments));
                return Task.FromResult(tool == "Dism.exe" ? 87 : 0);
            },
            _ => { });

        Assert.Equal(["Dism.exe /Online /Cleanup-Image /RestoreHealth", "sfc.exe /scannow"], runs);
        Assert.Contains("87", message, StringComparison.Ordinal);
    }

    /// <summary>Un code d'erreur de Windows s'écrit comme on le cherche ; un petit code reste tel quel.</summary>
    [Theory]
    [InlineData(-2146498529, "DISM a fini avec le code 0x800F081F.")]
    [InlineData(87, "DISM a fini avec le code 87.")]
    [InlineData(3010, "DISM a fini avec le code 3010.")]
    public async Task The_dism_code_is_written_as_people_look_it_up(int code, string expected)
    {
        var message = await RepairConsole.RunAsync((tool, _, _, _) => Task.FromResult(tool == "Dism.exe" ? code : 0), _ => { });

        Assert.Contains(expected, message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_result_keeps_what_each_tool_says_after_its_last_percentage()
    {
        var shown = new List<string>();

        var message = await RepairConsole.RunAsync(
            (tool, _, _, line) =>
            {
                string[] written = tool == "Dism.exe"
                    ? ["Version de l'image", "[====  45.0%  ]", "[====100.0%====]", "L'opération de restauration a réussi."]
                    : ["Début de l'analyse", "Vérification 100% terminée.", "Des fichiers endommagés n'ont pas pu être réparés.", @"Détails dans le journal CBS.log."];
                foreach (var text in written)
                {
                    line(text);
                }

                return Task.FromResult(0);
            },
            shown.Add);

        Assert.Contains("DISM : L'opération de restauration a réussi.", message, StringComparison.Ordinal);
        Assert.Contains("SFC : Des fichiers endommagés n'ont pas pu être réparés. Détails dans le journal CBS.log.", message, StringComparison.Ordinal);
        Assert.DoesNotContain("%", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Début de l'analyse", message, StringComparison.Ordinal);

        // Ce résultat se lit dans un onglet, loin de la fenêtre de suivi, qui reçoit toujours toutes les lignes.
        Assert.DoesNotContain("ci-dessus", message, StringComparison.Ordinal);
        Assert.DoesNotContain("cette fenêtre", message, StringComparison.Ordinal);
        Assert.Contains("[====  45.0%  ]", shown);
        Assert.Contains("Début de l'analyse", shown);
    }

    [Fact]
    public async Task A_tool_that_writes_nothing_is_said_so()
    {
        var message = await RepairConsole.RunAsync((_, _, _, _) => Task.FromResult(0), _ => { });

        Assert.Contains("SFC n'a écrit aucun message", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Echoed_text_cannot_chain_commands()
    {
        Assert.Equal("a ^& b ^| c ^> d ^(e^) f 'g' h", RepairConsole.Escape("a & b | c > d (e) f \"g\" %h"));
    }
}
