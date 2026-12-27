using System.Globalization;
using Maus.App.Appearance;
using Maus.Core.Workshop.Memory;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Une ligne de la liste des puces connues : son nom, sa note en couleur et ce que l'essai publié a obtenu.</summary>
public sealed class KnownChipRow(DramChipEntry chip)
{
    public string Name { get; } = chip.Name;

    public string Grade { get; } = DramChipCatalog.GradeName(chip.Grade);

    public string Result { get; } = Local(chip.Result);

    public string Hint { get; } = Origin(chip);

    public Tone Tone { get; } = chip.Grade switch
    {
        DramGrade.Excellent or DramGrade.VeryGood => Tone.Mint,
        DramGrade.Good => Tone.Blue,
        DramGrade.Average => Tone.Sand,
        DramGrade.Modest or DramGrade.Poor => Tone.Rose,
        _ => Tone.Grey,
    };

    /// <summary>Lu tel quel par le Narrateur.</summary>
    public override string ToString() => string.Join(", ", new[] { Name, Grade, Result }.Where(part => part.Length > 0));

    /// <summary>D'où vient la note : le résultat publié et sa source.</summary>
    public static string Origin(DramChipEntry chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        return (chip.Result.Length, chip.Source.Length) switch
        {
            (_, 0) => T("Aucun essai assez solide trouvé."),
            (0, _) => T("Source : {0}.", chip.Source),
            _ => T("Obtenu dans un essai publié : {0}. Source : {1}.", Local(chip.Result), chip.Source),
        };
    }

    private static string Local(string result) => result.Replace(".", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, StringComparison.Ordinal);
}

/// <summary>Les puces connues d'une génération, de la meilleure à la moins bonne.</summary>
public sealed class KnownChipsViewModel(string memoryType)
{
    public string Title { get; } = T("{0} : {1} puces", memoryType, DramChipCatalog.All.Count(c => c.MemoryType == memoryType));

    public IReadOnlyList<KnownChipRow> Rows { get; } = DramChipCatalog.All.Where(c => c.MemoryType == memoryType).Select(c => new KnownChipRow(c)).ToList();

    public override string ToString() => Title;
}
