using System.Text.RegularExpressions;
using Maus.Core.Localization;

namespace Maus.Core.Tests.Localization;

/// <summary>
/// Une traduction présente (<see cref="TranslationCoverageTests"/>) doit aussi être une vraie traduction : pas le français
/// recopié, les mêmes nombres, les mêmes emplacements, les boutons cités sous leur nom affiché, les signes de la langue.
/// Ce test ne voit ni une traduction fausse ou maladroite, ni un texte de un ou deux mots resté en français.
/// </summary>
public partial class TranslationQualityTests
{
    /// <summary>Noms de produits et termes techniques, écrits pareil dans les quatre langues.</summary>
    private static readonly string[] SameEverywhere =
    [
        "Acer Care Center", "Adobe Creative Cloud", "Apple Software Update", "Audio Waves MaxxAudio", "Epic Games Launcher",
        "FCLK {0} · UCLK {1} · MCLK {2}{3}", "Flash BIOS Button", "GeForce Game Ready", "Gigabyte Control Center", "HP Support Assistant",
        "Java Update Scheduler", "Logitech Download Assistant", "Logitech G HUB", "Q-Flash Plus", "USB BIOS FlashBack", "Visual Studio Code.",
    ];

    /// <summary>Textes qui s'écrivent comme en français dans une langue et pas dans les autres (« ou » en portugais, par exemple).</summary>
    private static readonly Dictionary<string, string[]> SameInOneLanguage = new(StringComparer.Ordinal)
    {
        ["en"] = [],
        ["es"] = ["antivirus Microsoft Defender", "{0} MHz de base"],
        ["de"] = [],
        ["pt-BR"] = ["Cache L2 / L3", "Dell Command Update ou SupportAssist", "RGB ou YCbCr 4:4:4", "XMP ou EXPO", "{0} MHz de base"],
    };

    /// <summary>Boutons de Windows ou d'un BIOS, ou mots de MAUS traduits autrement dans une phrase : leur nom seul ne sert pas de modèle.</summary>
    private static readonly string[] NamesTranslatedByContext = ["Annuler", "Arrêter", "Secure Boot"];

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("de")]
    [InlineData("pt-BR")]
    public void Translations_say_the_same_thing_as_the_french(string language)
    {
        var translations = Texts.Load(language);
        var wrong = translations
            .SelectMany(pair => Problems(language, pair.Key, pair.Value, translations).Select(why => $"- {why}\n    français : {pair.Key}\n    « {language} » : {pair.Value}"))
            .ToList();

        Assert.True(translations.Count > 5000, "Les traductions n'ont pas été lues : ce test ne vérifie plus rien.");
        Assert.True(wrong.Count == 0,
            $"{wrong.Count} traduction(s) à reprendre dans src/Maus.Core/Localization/i18n/{language}.json (outil : dotnet run tools/i18n.cs -- merge {language} fichier.json) :\n{string.Join("\n", wrong.Take(30))}");
    }

    /// <summary>Un exemple fautif par contrôle, et des exemples justes qui ne doivent pas être signalés.</summary>
    [Theory]
    [InlineData("en", "Ouvrir le dossier", "Open the folder", null)]
    [InlineData("en", "Ouvrir le dossier", " ", "vide")]
    [InlineData("de", "Ouvrir le dossier", "Ouvrir le dossier", "recopié")]
    [InlineData("de", "Logitech G HUB", "Logitech G HUB", null)]
    [InlineData("de", "{0} · {1}", "{0} · {1}", null)]
    [InlineData("en", "Le PC est prêt", "The PC est ready", "« est »")]
    [InlineData("de", "Ouvrez avec le menu", "Öffnen Sie avec dem Menü", "« avec »")]
    [InlineData("en", "Attendez 15 minutes", "Wait 5 minutes", "nombres")]
    [InlineData("en", "De 1 000 à 2 500,5 Mo", "From 1,000 to 2,500.5 MB", null)]
    [InlineData("en", "Limite : 1,35 V", "Limit: 1.35 V", null)]
    [InlineData("de", "Limite : 1,35 V", "Grenze: 135 V", "nombres")]
    [InlineData("de", "Limite : 1,35 V", "Grenze: 13,5 V", "nombres")]
    [InlineData("de", "Relu le 31/10/2026", "Geprüft am 31.10.2026", null)]
    [InlineData("de", "Relu le 31/10/2026", "Geprüft am 30.10.2026", "nombres")]
    [InlineData("de", "Chaque lundi à midi", "Jeden Montag um 12 Uhr", null)]
    [InlineData("es", "Partage entre PC (pair-à-pair)", "Intercambio entre PC (P2P)", null)]
    [InlineData("en", "{0} sur {1}, puis {0}", "{0} of {1}", "emplacements")]
    [InlineData("en", "Le bouton « Lire »", "The « Read » button", "guillemets")]
    [InlineData("es", "Le bouton « Lire »", "El botón «Leer»", null)]
    [InlineData("es", "Le bouton « Lire »", "El botón « Leer »", "guillemets")]
    [InlineData("en", "Durée : {0}", "Duration : {0}", "espace devant")]
    [InlineData("en", "Lancez !analyze", "Run !analyze", null)]
    [InlineData("en", "Durée : ", "Duration:", "espace au début ou à la fin")]
    [InlineData("en", " puis ceci", "then this", "espace au début ou à la fin")]
    [InlineData("en", " : {0}", ": {0}", null)]
    [InlineData("en", "Cliquez sur « Copier le résultat »", "Click \"Copy the result\"", null)]
    [InlineData("en", "Cliquez sur « Copier le résultat »", "Click \"Copy result\"", "Copy the result")]
    [InlineData("en", "Cliquez sur « Annuler »", "Click \"Undo\"", null)]
    [InlineData("en", "Points à voir par vous-même", "Points to look at yourself", "look at yourself")]
    [InlineData("en", "Points à voir par vous-même", "Points for you to look at", null)]
    public void A_wrong_translation_is_seen(string language, string french, string translated, string? expected)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal) { ["Copier le résultat"] = "Copy the result", ["Annuler"] = "Cancel" };

        var problems = Problems(language, french, translated, names).ToList();

        if (expected is null)
        {
            Assert.Empty(problems);
        }
        else
        {
            Assert.Contains(problems, p => p.Contains(expected, StringComparison.Ordinal));
        }
    }

    private static IEnumerable<string> Problems(string language, string french, string translated, IReadOnlyDictionary<string, string> translations)
    {
        if (string.IsNullOrWhiteSpace(translated))
        {
            yield return "traduction vide : l'écrire";
            yield break;
        }

        if (french == translated && Word().Count(Placeholder().Replace(french, " ")) >= 3
            && !SameEverywhere.Contains(french, StringComparer.Ordinal) && !SameInOneLanguage[language].Contains(french, StringComparer.Ordinal))
        {
            yield return "français recopié : le traduire vraiment (un nom de produit ou un terme technique s'ajoute à la liste de ce test)";
        }

        if (language is "en" or "de" && FrenchWord().Match(translated) is { Success: true } word)
        {
            yield return $"mot français resté dans la traduction : « {word.Value} »";
        }

        if (language == "en" && translated.Contains("look at yourself", StringComparison.OrdinalIgnoreCase))
        {
            yield return "« look at yourself » se lit « regardez-vous » : écrire « for you to look at »";
        }

        if (!Numbers(french, language).SetEquals(Numbers(translated, language)))
        {
            yield return "nombres différents du français : les remettre à l'identique";
        }

        if (!Slots(french).SequenceEqual(Slots(translated)))
        {
            yield return "les emplacements {0}, {1}… ne sont pas là le même nombre de fois";
        }

        if (language == "es" ? SpacedQuote().IsMatch(translated) : translated.IndexOfAny(['«', '»']) >= 0)
        {
            yield return "guillemets français : employer ceux de la langue (en espagnol, « et » sans espace à l'intérieur)";
        }

        if (SpaceBeforeSign().IsMatch(translated))
        {
            yield return "espace devant ; : ! ou ? : seul le français en met une";
        }

        // « : {0} » perd son espace de tête : ces langues n'en mettent pas devant les deux-points.
        if (char.IsWhiteSpace(french[^1]) != char.IsWhiteSpace(translated[^1])
            || (char.IsWhiteSpace(french[0]) != char.IsWhiteSpace(translated[0]) && !StartsWithSign().IsMatch(french)))
        {
            yield return "espace au début ou à la fin différente du français : ce morceau de phrase serait collé au texte voisin";
        }

        foreach (var name in QuotedName().Matches(french).Select(m => m.Groups[1].Value).Where(n => !NamesTranslatedByContext.Contains(n, StringComparer.Ordinal)))
        {
            if (translations.TryGetValue(name, out var shown) && !translated.Contains(shown, StringComparison.OrdinalIgnoreCase))
            {
                yield return $"« {name} » s'affiche « {shown} » dans MAUS : reprendre ce nom exact dans la phrase";
            }
        }
    }

    /// <summary>
    /// Nombres d'un texte, sans tenir compte de leur ordre ni de l'écriture de chaque langue : milliers (1 000, 1,000 et 1.000), décimales
    /// (1,35 et 1.35), dates (31/10/2026 et 31.10.2026). Chacun est compté une fois : « Wi-Fi 6 » peut se répéter dans une langue et pas
    /// dans l'autre. Limite : une virgule devant exactement trois chiffres est lue comme un séparateur de milliers.
    /// </summary>
    private static HashSet<string> Numbers(string text, string language)
    {
        var bare = Placeholder().Replace(text, "|").Replace("P2P", string.Empty, StringComparison.Ordinal);
        if (language == "de")
        {
            bare = bare.Replace("um 12 Uhr", string.Empty, StringComparison.Ordinal); // « à midi »
        }

        bare = NumericDate().Replace(bare, "$1 / $2 / $3");
        return [.. Number().Matches(ThousandsSeparator().Replace(bare, string.Empty)).Select(m => m.Value.Replace(',', '.'))];
    }

    private static IEnumerable<string> Slots(string text) => Placeholder().Matches(text).Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal);

    [GeneratedRegex(@"\{(\d+)(?::[^}]*)?\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Word();

    [GeneratedRegex(@"\b(est|avec|dans|votre)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FrenchWord();

    [GeneratedRegex(@"\b([0-9]{1,2})[./]([0-9]{1,2})[./]([0-9]{4})\b")]
    private static partial Regex NumericDate();

    /// <summary>Espace, virgule ou point entre un chiffre et un groupe d'exactement trois chiffres.</summary>
    [GeneratedRegex(@"(?<=[0-9])[.,\s](?=[0-9]{3}(?![0-9]))")]
    private static partial Regex ThousandsSeparator();

    [GeneratedRegex("[0-9]+(?:[.,][0-9]+)*")]
    private static partial Regex Number();

    [GeneratedRegex(@"«\s|\s»")]
    private static partial Regex SpacedQuote();

    [GeneratedRegex(@"\s[;:!?](?!\w)")]
    private static partial Regex SpaceBeforeSign();

    [GeneratedRegex(@"^\s+[:;]")]
    private static partial Regex StartsWithSign();

    [GeneratedRegex(@"«\s*([^«»]+?)\s*»")]
    private static partial Regex QuotedName();
}
