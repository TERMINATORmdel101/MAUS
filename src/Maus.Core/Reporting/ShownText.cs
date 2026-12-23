namespace Maus.Core.Reporting;

/// <summary>
/// Un texte de MAUS tel que l'écran le montre : les modules y ont leur nom, et un signe précédé d'une espace en français (guillemet,
/// deux-points, point d'interrogation…) ne se retrouve jamais seul en début de ligne. À l'affichage seulement, le rapport HTML compris : le
/// texte gardé, comparé ou écrit dans un autre fichier reste celui d'origine.
/// </summary>
public static class ShownText
{
    private const char NoBreakSpace = '\u00A0';

    /// <summary>Signes que le français sépare de leur mot par une espace : elle est insécable. « % » à part : après un nombre seulement.</summary>
    private const string SpacedSigns = "»:;?!";

    public static string? For(string? text) => WithSignsKept(ModuleNames.Spell(text));

    /// <summary>Les signes seulement : pour un texte où figure ce qui a été lu sur le PC (un nom, une commande), montré mot pour mot.</summary>
    public static string? WithSignsKept(string? text)
    {
        if (text is null || !text.Contains(' ', StringComparison.Ordinal))
        {
            return text;
        }

        return string.Create(text.Length, text, static (shown, from) =>
        {
            for (var i = 0; i < from.Length; i++)
            {
                var (before, after) = (i > 0 ? from[i - 1] : '\0', i + 1 < from.Length ? from[i + 1] : '\0');
                var sticks = from[i] == ' ' && (before == '«' || SpacedSigns.Contains(after, StringComparison.Ordinal) || (after == '%' && char.IsAsciiDigit(before)));
                shown[i] = sticks ? NoBreakSpace : from[i];
            }
        });
    }

    /// <summary>De même, chaque adresse web réduite au nom du site : là où un bouton ouvre l'adresse complète.</summary>
    public static string? WithShortLinks(string? text) => For(LinkText.Shorten(text));
}
