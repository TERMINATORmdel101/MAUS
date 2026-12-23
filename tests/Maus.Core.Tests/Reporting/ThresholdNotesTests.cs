using System.Runtime.CompilerServices;
using Maus.Core.Modules.M09Gpu;
using Maus.Core.Reporting;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Reporting;

/// <summary>Chaque seuil annonce sa source ou dit qu'il est choisi par MAUS : la table ne doit pas dériver du code.</summary>
public sealed class ThresholdNotesTests
{
    private static string ModulesSources([CallerFilePath] string here = "")
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src", "Maus.Core", "Modules"));
        return string.Join("\n", Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
    }

    [Fact]
    public void Every_key_is_an_identifier_used_by_a_module()
    {
        var sources = ModulesSources();
        foreach (var key in ThresholdNotes.Keys)
        {
            var parts = key.Split('*');
            Assert.True(sources.Contains('"' + parts[0], StringComparison.Ordinal), key);
            Assert.True(parts.Length == 1 || sources.Contains(parts[1] + '"', StringComparison.Ordinal), key);
        }
    }

    [Theory]
    [InlineData("M09.driver.nvidia-rtx-4070")]
    [InlineData("M11.disk-0-nvme")]
    [InlineData("M14.refresh.display-1")]
    [InlineData("M18.wifi")]
    [InlineData("M02.whea-corrected")]
    [InlineData("M02.storage-resets")]
    [InlineData("M02.unexpected-shutdowns")]
    public void A_threshold_without_source_says_so(string id) =>
        Assert.Contains("choisie par MAUS", ThresholdNotes.For(id), StringComparison.Ordinal);

    [Fact]
    public void The_age_of_the_bios_is_only_an_information() =>
        Assert.Contains("n'est qu'une information", ThresholdNotes.For("M08.bios-age"), StringComparison.Ordinal);

    /// <summary>Un seul arrêt sans cause notée suffit pour l'orange : la note le dit d'abord.</summary>
    [Fact]
    public void The_note_on_sudden_shutdowns_covers_each_case() =>
        Assert.StartsWith("Seuil : un arrêt sans cause notée, ou 2 arrêts forcés au bouton ou plus en 30 jours, ou un seul arrêt forcé avec", ThresholdNotes.For("M02.unexpected-shutdowns"), StringComparison.Ordinal);

    [Fact]
    public void Verified_sources_are_named()
    {
        Assert.Contains("Microsoft Learn", ThresholdNotes.For("M01.wu-pause"), StringComparison.Ordinal);
        Assert.Contains("35 jours", ThresholdNotes.For("M01.wu-pause"), StringComparison.Ordinal);

        // Cinq semaines viennent de Microsoft, six mois de MAUS : la note le dit, la même dans les deux modules. Un PC géré a sa propre
        // règle, et la note se lit aussi sur lui : la phrase des six mois dit donc qu'elle ne vaut pas pour lui.
        Assert.EndsWith("Seuil : sur un PC qui n'est pas géré par une organisation, une pause de plus de 183 jours (six mois) est signalée en rouge. Valeur choisie par MAUS, sans source publiée.", ThresholdNotes.For("M01.wu-pause"), StringComparison.Ordinal);
        Assert.Equal(ThresholdNotes.For("M01.wu-pause"), ThresholdNotes.For("M03.automatic-updates"));

        // Erreurs d'après Backblaze, usure choisie par MAUS, temps de réponse d'après Microsoft : chacun dit d'où il vient.
        var reliability = ThresholdNotes.For("M11.disk-0-reliability")!;
        Assert.StartsWith("Seuil : dès la première erreur de lecture non corrigée. Source : Backblaze", reliability, StringComparison.Ordinal);
        Assert.Contains("Usure : une valeur de 80 % ou plus n'est qu'une information, car certains SSD comptent à l'envers (seuil choisi par MAUS). Temps de réponse : une lecture de plus de 10 s", reliability, StringComparison.Ordinal);
        Assert.Contains("MSFT_StorageReliabilityCounter", reliability, StringComparison.Ordinal);

        Assert.Contains("defrag", ThresholdNotes.For("M11.free-space"), StringComparison.Ordinal);
        Assert.Contains("15 %", ThresholdNotes.For("M11.free-space"), StringComparison.Ordinal);

        // La règle de defrag vise les disques durs : pour un SSD, le même seuil est un choix de MAUS.
        Assert.Contains("Pour un SSD, c'est une valeur choisie par MAUS", ThresholdNotes.For("M11.free-space"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("M01.wu-pauses")]
    [InlineData("M11.disk-0-health")]
    [InlineData("M05.power-plan")]
    public void Other_findings_have_no_note(string id) => Assert.Null(ThresholdNotes.For(id));

    [Fact]
    public void Catalog_values_match_the_notes()
    {
        var catalog = GpuDriverCatalog.Default;
        var driver = ThresholdNotes.For("M09.driver.x")!;
        Assert.Contains($"{catalog.MaxDriverAgeDays} jours", driver, StringComparison.Ordinal);
        Assert.Contains($"{catalog.SignificantGapDays} jours", driver, StringComparison.Ordinal);
        Assert.Contains($"{catalog.CatalogMaxAgeDays} jours", driver, StringComparison.Ordinal);
        Assert.StartsWith($"Seuil : {SafetyLimits.Load().GpuIdleHotMarginC} °C", ThresholdNotes.For("M16.gpu-temperature.0"), StringComparison.Ordinal);
    }
}
