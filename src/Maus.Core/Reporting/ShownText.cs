namespace Maus.Core.Reporting;

/// <summary>
/// Un texte de MAUS tel que l'écran le montre : les modules y ont leur nom, et un guillemet ne quitte pas son mot en bout de ligne. À
/// l'affichage seulement : le texte gardé, comparé ou écrit dans un fichier reste celui d'origine.
/// </summary>
public static class ShownText
{
    private const char NoBreakSpace = '\u00A0';

    public static string? For(string? text) => ModuleNames.Spell(text)?
        .Replace("« ", "«" + NoBreakSpace, StringComparison.Ordinal)
        .Replace(" »", NoBreakSpace + "»", StringComparison.Ordinal);

    /// <summary>De même, chaque adresse web réduite au nom du site : là où un bouton ouvre l'adresse complète.</summary>
    public static string? WithShortLinks(string? text) => For(LinkText.Shorten(text));
}
