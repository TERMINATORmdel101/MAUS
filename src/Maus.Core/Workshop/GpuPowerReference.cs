using System.Text.RegularExpressions;
using Maus.Core.Rules;

namespace Maus.Core.Workshop;

/// <summary>Puissance de référence d'une puce, telle que NVIDIA la publie, avec la page lue et sa date.</summary>
public sealed record GpuReferencePower(string Model, int Watts, string Source, string CheckedOn);

/// <summary>Catalogue <c>gpu-reference-power.json</c> (0.8.8) : une ligne par puce, et le seuil choisi par MAUS.</summary>
public sealed record GpuReferenceCatalog
{
    public string CheckedOn { get; init; } = string.Empty;

    /// <summary>Écart au-delà duquel la phrase neutre s'affiche : choisi par MAUS, sans source publiée, et dit comme tel.</summary>
    public int MarkedAbovePercent { get; init; } = 50;

    public IReadOnlyList<GpuReferencePower> Cards { get; init; } = [];
}

/// <summary>La limite maximale d'une carte comparée à la puissance de référence de sa puce.</summary>
/// <param name="Percent">Écart en pour cent, arrondi (positif = au-dessus de la référence).</param>
/// <param name="Marked">Au-delà du seuil choisi par MAUS : la phrase neutre s'affiche, jamais un verdict.</param>
public sealed record GpuPowerComparison(GpuReferencePower Reference, double MaxWatts, int Percent, bool Marked, int ThresholdPercent);

/// <summary>
/// Compare, en lecture seule, la limite de puissance maximale lue sur la carte (NVML) à la puissance de référence publiée par
/// NVIDIA. Une puce absente du catalogue n'est comparée à rien : MAUS le dit, sans deviner.
/// </summary>
public static partial class GpuPowerReference
{
    private static readonly Lazy<GpuReferenceCatalog> Cached = new(() => EmbeddedCatalog.Load<GpuReferenceCatalog>("gpu-reference-power.json"));

    public static GpuReferenceCatalog Catalog => Cached.Value;

    /// <summary>La ligne du catalogue dont le modèle est exactement celui de la carte (sans « NVIDIA » ni « GeForce »), ou <c>null</c>.</summary>
    public static GpuReferencePower? Find(string? gpuName, GpuReferenceCatalog? catalog = null)
    {
        if (string.IsNullOrWhiteSpace(gpuName))
        {
            return null;
        }

        var name = Normalize(gpuName);
        return (catalog ?? Catalog).Cards.FirstOrDefault(card => string.Equals(Normalize(card.Model), name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Comparaison de la limite maximale lue à la référence ; <c>null</c> si la limite n'est pas lue ou la puce pas répertoriée.</summary>
    public static GpuPowerComparison? Compare(string? gpuName, double? maxPowerLimitWatts, GpuReferenceCatalog? catalog = null)
    {
        catalog ??= Catalog;
        if (maxPowerLimitWatts is not { } max || max <= 0 || Find(gpuName, catalog) is not { Watts: > 0 } reference)
        {
            return null;
        }

        var percent = (int)Math.Round((max / reference.Watts - 1) * 100, MidpointRounding.AwayFromZero);
        return new GpuPowerComparison(reference, max, percent, max > reference.Watts * (1 + catalog.MarkedAbovePercent / 100.0), catalog.MarkedAbovePercent);
    }

    /// <summary>« NVIDIA GeForce RTX 4070 SUPER » → « RTX 4070 SUPER » : marques et symboles retirés, espaces resserrés.</summary>
    internal static string Normalize(string name) =>
        Spaces().Replace(Brands().Replace(name, " "), " ").Trim();

    [GeneratedRegex(@"\bNVIDIA\b|\bGeForce\b|\(R\)|\(TM\)|®|™", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Brands();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
