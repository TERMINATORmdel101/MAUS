using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;

namespace Maus.Core.Localization;

/// <summary>
/// Traductions de MAUS. Le français est la langue source : chaque texte est écrit en français dans le code,
/// et <see cref="T(string)"/> renvoie sa traduction dans la langue choisie (anglais, espagnol, allemand, portugais du Brésil),
/// ou le français si la traduction manque encore. Les traductions sont dans <c>Localization/i18n/&lt;langue&gt;.json</c>.
/// </summary>
public static class Texts
{
    /// <summary>Langues proposées : code (ISO 639-1, avec la région pour le portugais du Brésil) et nom dans sa propre langue.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } =
    [
        ("fr", "Français"),
        ("en", "English"),
        ("es", "Español"),
        ("de", "Deutsch"),
        ("pt-BR", "Português (Brasil)"),
    ];

    private static readonly JsonSerializerOptions JsonOptions = new() { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private static FrozenDictionary<string, string> _current = FrozenDictionary<string, string>.Empty;

    /// <summary>Code de la langue active (« fr », « en », « es », « de » ou « pt-BR »).</summary>
    public static string Language { get; private set; } = "fr";

    /// <summary>Culture utilisée pour les nombres et les dates dans la langue active.</summary>
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>
    /// Réglages régionaux de Windows de l'utilisateur (séparateur de liste, virgule décimale…, personnalisations comprises),
    /// indépendants de la langue de MAUS : ceux des fichiers ouverts ensuite par d'autres logiciels (CSV pour Excel ou LibreOffice).
    /// Cas courant : Windows en anglais avec le format régional français, où Excel attend « ; » et « 12,5 ». Relevés au premier
    /// usage de cette classe ; l'application les mémorise aussi par <see cref="UseRegionalCulture"/> avant de remplacer la culture
    /// du fil par celle de sa langue.
    /// </summary>
    public static CultureInfo RegionalCulture { get; private set; } = CultureInfo.ReadOnly(CultureInfo.CurrentCulture);

    /// <summary>
    /// Mémorise les réglages régionaux de Windows. À appeler au démarrage, tant que <see cref="CultureInfo.CurrentCulture"/>
    /// est encore celle de Windows (elle comprend alors les personnalisations de l'utilisateur).
    /// </summary>
    public static void UseRegionalCulture(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        RegionalCulture = CultureInfo.ReadOnly(culture);
    }

    /// <summary>
    /// Langue d'affichage de Windows, relevée au premier usage de cette classe : <see cref="UseWithCulture"/> remplace ensuite
    /// <see cref="CultureInfo.CurrentUICulture"/> par celle de MAUS.
    /// </summary>
    private static readonly string s_windowsLanguage = DisplayCulture(CultureInfo.CurrentUICulture, CultureInfo.InstalledUICulture).TwoLetterISOLanguageName;

    /// <summary>
    /// <see cref="CultureInfo.InstalledUICulture"/> est, malgré son nom, le format des dates et des nombres choisi par l'utilisateur
    /// (github.com/dotnet/runtime, v10.0.0, CultureInfo.cs) : il ne sert que si .NET n'a pas pu donner la langue d'affichage, qui est alors
    /// la culture invariante, sans nom.
    /// </summary>
    internal static CultureInfo DisplayCulture(CultureInfo display, CultureInfo format) => display.Name.Length == 0 ? format : display;

    /// <summary>Langue de Windows si MAUS la parle, sinon l'anglais (le portugais du Portugal reçoit celui du Brésil, plus proche que l'anglais).</summary>
    public static string FromWindows() => FromLanguage(s_windowsLanguage);

    /// <summary>Langue de MAUS pour un code de langue ISO 639-1 (« pt » : portugais du Brésil ; inconnu : anglais).</summary>
    internal static string FromLanguage(string twoLetters) => twoLetters switch
    {
        "fr" => "fr",
        "es" => "es",
        "de" => "de",
        "pt" => "pt-BR",
        _ => "en",
    };

    /// <summary>Active une langue (<c>null</c> ou inconnue : langue de Windows).</summary>
    public static void Use(string? code)
    {
        code = Languages.Any(l => l.Code == code) ? code! : FromWindows();
        if (code == Language && (code == "fr" || _current.Count > 0))
        {
            // Déjà active : le moteur passe ici à chaque demande, et un fichier de traduction pèse plus de 500 Ko.
            return;
        }

        _current = code == "fr" ? FrozenDictionary<string, string>.Empty : Load(code).ToFrozenDictionary();
        Language = code;
        Culture = CultureInfo.GetCultureInfo(code switch
        {
            "en" => "en-US",
            "es" => "es-ES",
            "de" => "de-DE",
            "pt-BR" => "pt-BR",
            _ => "fr-FR",
        });
    }

    /// <summary>Active une langue et règle la culture des fils du processus (nombres, dates) sur la sienne.</summary>
    public static void UseWithCulture(string? code)
    {
        Use(code);
        CultureInfo.DefaultThreadCurrentCulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
        CultureInfo.CurrentCulture = Culture;
        CultureInfo.CurrentUICulture = Culture;
    }

    /// <summary>Traduction d'un texte français (le texte lui-même si la traduction manque).</summary>
    public static string T(string french) => _current.TryGetValue(french, out var translated) ? translated : french;

    /// <summary>
    /// Un compte accordé : <paramref name="one"/> ou <paramref name="many"/>, déjà traduits, avec {0} pour le nombre. Zéro est au
    /// singulier en français et en portugais du Brésil, au pluriel en anglais, en espagnol et en allemand (règles du pluriel
    /// d'Unicode CLDR : « one » = 0 et 1 pour fr et pt, 1 seul pour en, es et de).
    /// </summary>
    public static string Plural(int count, string one, string many)
    {
        var text = IsPlural(count) ? many : one;
        try
        {
            return string.Format(Culture, text, count);
        }
        catch (FormatException)
        {
            return text;
        }
    }

    /// <summary>
    /// Vrai si <paramref name="count"/> prend le pluriel dans la langue active (même règle que <see cref="Plural"/>) : pour accorder
    /// un mot déjà traduit placé après le nombre (« 0 jour », « 0 Tage »).
    /// </summary>
    public static bool IsPlural(int count) => Language is "fr" or "pt-BR" ? count > 1 : count != 1;

    /// <summary>Sépare les éléments d'une liste dans une phrase : « a ; b » en français (espace avant le point-virgule), « a; b » ailleurs.</summary>
    public static string ListSeparator => T(" ; ");

    /// <summary>Traduction d'un texte facultatif (catalogues JSON) : <c>null</c> reste <c>null</c>.</summary>
    public static string? Optional(string? french) => french is null ? null : T(french);

    /// <summary>Traduction d'un modèle français à trous ({0}, {1}…), puis remplissage dans la culture de la langue active.</summary>
    public static string T(string french, params object?[] args)
    {
        try
        {
            return string.Format(Culture, T(french), args);
        }
        catch (FormatException)
        {
            // Une traduction mal écrite ne doit pas faire tomber un écran : le français rempli, ou à défaut le texte brut.
            Diagnostics.Breadcrumbs.Add("texte à trous mal formé : " + french);
            try
            {
                return string.Format(Culture, french, args);
            }
            catch (FormatException)
            {
                return french;
            }
        }
    }

    /// <summary>Toutes les traductions d'une langue (pour les tests de couverture).</summary>
    public static IReadOnlyDictionary<string, string> Load(string code)
    {
        var resource = $"Maus.Core.Localization.i18n.{code}.json";
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream(resource);
        if (stream is null)
        {
            return FrozenDictionary<string, string>.Empty;
        }

        var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(stream, JsonOptions);
        return (entries ?? []).Where(e => !string.IsNullOrEmpty(e.Value)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
    }
}
