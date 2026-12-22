using System.Globalization;
using System.Text.RegularExpressions;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Reporting;

/// <summary>
/// « Voir Module 8 » : le numéro seul ne dit rien à qui ne connaît pas MAUS par cœur. L'interface écrit le nom que ce module porte à
/// l'écran (« voir Module « BIOS » »). À l'affichage seulement : les textes eux-mêmes, et tout ce qui les compare ou les garde, ne changent pas.
/// </summary>
public static partial class ModuleNames
{
    /// <summary>Nom affiché d'un module, d'après son numéro ; <c>null</c> s'il n'existe pas.</summary>
    public static string? Of(int number) => number switch
    {
        1 => T("Audit des modifications risquées"),
        2 => T("Réparation de Windows"),
        3 => T("Mises à jour Windows"),
        4 => T("Confidentialité et télémétrie"),
        5 => T("Alimentation"),
        6 => T("Interface et effets visuels"),
        7 => "Xbox Game Bar",
        8 => "BIOS",
        9 => T("Pilotes carte graphique"),
        10 => T("RAM : XMP / EXPO et dual channel"),
        11 => T("Santé du matériel"),
        12 => T("Applications au démarrage"),
        13 => T("Performance contre sécurité"),
        14 => T("Écran : fréquence et HDR"),
        15 => T("Overclocking et undervolting"),
        16 => T("Atelier matériel"),
        17 => T("Périphériques et pilotes"),
        18 => T("Réseau"),
        19 => T("Sauvegardes"),
        20 => T("Mises à jour des logiciels"),
        _ => null,
    };

    /// <summary>Nom d'après l'identifiant (« M08 »), ou l'identifiant tel quel s'il n'est pas connu.</summary>
    public static string Plain(string moduleId)
    {
        ArgumentNullException.ThrowIfNull(moduleId);
        return Known(moduleId) ?? moduleId;
    }

    /// <summary>Nom entre guillemets d'après l'identifiant (« M08 »), ou l'identifiant tel quel s'il n'est pas connu.</summary>
    public static string Quoted(string moduleId)
    {
        ArgumentNullException.ThrowIfNull(moduleId);
        return Known(moduleId) is { } name ? T("« {0} »", name) : moduleId;
    }

    private static string? Known(string moduleId) =>
        moduleId is ['M', _, ..] && int.TryParse(moduleId.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? Of(number) : null;

    /// <summary>
    /// Le texte, chaque numéro de module remplacé par son nom : « (Module 9) », « les Modules 10 et 15 ». Dans une énumération, la
    /// précision qui suit un numéro (« 5 (alimentation) ») laisse la place au nom, qui dit la même chose.
    /// </summary>
    public static string? Spell(string? text) => text is null
        ? null
        : Mention().Replace(text, mention =>
        {
            var list = mention.Groups["liste"].Value;
            var several = Number().Count(list) > 1;
            return mention.Groups["mot"].Value + Number().Replace(list, number =>
                Of(int.Parse(number.Groups["n"].Value, CultureInfo.InvariantCulture)) is { } name
                    ? T("« {0} »", name) + (several ? string.Empty : number.Groups["precision"].Value)
                    : number.Value);
        });

    /// <summary>
    /// « Module 8 », « Modules 5 (alimentation), 10 (mémoire) et 12 (démarrage) », dans les cinq langues. Un nom de fichier ou une
    /// version (« PawnIO.Modules 0.2.11 ») n'est pas un module de MAUS.
    /// </summary>
    [GeneratedRegex(@"(?<![\w.])(?<mot>M[oó]d(?:ules?|ul|ulen|ulos?) )(?<liste>\d{1,2}(?![\w.]*\d)(?: \([^()]*\))?(?:(?:, | et | and | y | und | e )\d{1,2}(?![\w.]*\d)(?: \([^()]*\))?)*)", RegexOptions.CultureInvariant)]
    private static partial Regex Mention();

    [GeneratedRegex(@"(?<n>\d{1,2})(?<precision> \([^()]*\))?", RegexOptions.CultureInvariant)]
    private static partial Regex Number();
}
