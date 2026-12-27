using System.Text.RegularExpressions;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop.Memory;

/// <summary>
/// Les puces de mémoire soudées sur une barrette : leur fabricant et leur révision (« H-die »), que la marque de la barrette ne dit pas. Tout
/// vient de ce que le fabricant de la barrette a écrit dans la puce SPD ; il peut s'être trompé ou n'avoir rien écrit.
/// </summary>
public static partial class DramChip
{
    /// <summary>
    /// Lettre de la révision : l'octet prévu pour elle (352 en DDR4, 554 en DDR5), s'il porte une majuscule ASCII, comme la lit l'outil Linux
    /// decode-dimms. Sinon, en DDR4, la référence d'une barrette d'origine Samsung, SK Hynix ou Micron, qui la contient. <c>null</c> sans elle.
    /// </summary>
    public static char? Die(SpdModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module switch
        {
            { MemoryType: "DDR4" or "DDR5", DramStepping: >= 'A' and <= 'Z' } => (char)module.DramStepping!.Value,
            { MemoryType: "DDR4" } => DieOfPart(module.PartNumber),
            _ => null,
        };
    }

    /// <summary>M378A1K43CB2 : C. HMA81GU6CJR8N : C. 8ATF1G64AZ-3G2E1 et BL8G32C16U4B.M8FE1 : E.</summary>
    internal static char? DieOfPart(string part) =>
        OriginalPart().Match(part) is { Success: true } match ? match.Groups["die"].Value[0] : null;

    /// <summary>« SK Hynix H-die », ou le fabricant seul ; <c>null</c> s'il est inconnu.</summary>
    public static string? MakerAndDie(SpdModule module) =>
        module?.DramManufacturer is { } maker ? Die(module) is { } die ? $"{maker} {die}-die" : maker : null;

    /// <summary>La puce de cette barrette dans la liste de MAUS ; <c>null</c> si elle n'y est pas ou ne se nomme pas.</summary>
    public static DramChipEntry? Known(SpdModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return DramChipCatalog.Find(module.MemoryType, module.DramManufacturer, module.DieDensityGbit, Die(module));
    }

    [GeneratedRegex(@"^(?:M\d{3}A\w{4}(?<die>[A-Z])[A-Z]\d|HMA\w{2,3}[USRL]\d(?<die>[A-Z])[JF]R|(?:MTA)?\d{1,2}[A-Z]{3}\w+-\dG\d(?<die>[A-Z])\d|(?:BL|CT)\w+\.[MC]\d{1,2}F(?<die>[A-Z])\d)", RegexOptions.CultureInvariant)]
    private static partial Regex OriginalPart();
}
