using System.Collections.Concurrent;
using Maus.Core.Fixes;

namespace Maus.Core.Localization;

/// <summary>
/// Titres de constats gardés dans un fichier : écrits dans la langue de leur audit, relus dans celle d'aujourd'hui. Un titre se retrouve s'il
/// est mot pour mot une traduction de MAUS, ou un titre connu autour d'un nom (« Santé du disque … »). Sinon rien n'est deviné : il reste
/// tel quel.
/// </summary>
public static class KeptTitles
{
    private const string Hole = "{0}";

    private static readonly ConcurrentDictionary<string, Known> Languages = new(StringComparer.Ordinal);

    /// <summary>
    /// Titres de constats faits d'un texte et d'un nom d'appareil. Une liste, pas tous les textes à trou de MAUS : un titre qu'une version
    /// suivante a changé ressemblerait à l'un d'eux. « Lecture : {0} » n'y est pas : son trou est lui-même un texte.
    /// </summary>
    internal static IReadOnlyList<string> WithName { get; } =
    [
        "Barrette {0}",
        "Branchement de l'écran : {0}",
        "Câble Ethernet : vitesse du lien ({0})",
        "Carte graphique {0} : AMD Software Adrenalin",
        "Carte graphique {0} : Intel Graphics Software",
        "Carte graphique {0} : MSI Afterburner ou NVIDIA App",
        "Carte graphique {0} : pas d'outil de réglage connu",
        "Connecteur : {0}",
        "Erreurs et température du disque {0}",
        "Format des couleurs transmises : {0}",
        "Fréquence d'actualisation : {0}",
        "HDR : {0}",
        "Journal de santé NVMe : {0}",
        "Largeur du lien PCIe : {0}",
        "Limite de puissance de {0}",
        "Périphérique en erreur : {0}",
        "Pilote : {0}",
        "Processeur {0} (portable) : utilitaire du constructeur",
        "Processeur {0} : AMD Ryzen Master et PBO",
        "Processeur {0} : AMD Ryzen Master, PBO et Curve Optimizer",
        "Processeur {0} : Intel Extreme Tuning Utility (XTU)",
        "Processeur {0} : coefficient verrouillé",
        "Processeur {0} : pas d'outil de réglage connu",
        "Processeur {0} : pas d'overclocking",
        "Profondeur de couleur en HDR : {0}",
        "Qualité du Wi-Fi ({0})",
        "Résolution : {0}",
        "Santé du disque {0}",
        "Température de {0}",
        "Usure, erreurs et température du disque {0}",
        "Version du pilote : {0}",
    ];

    /// <summary>
    /// Ce que MAUS écrit à la place d'un nom que l'appareil ne donne pas : un texte, à traduire comme le reste du titre. Une liste fermée,
    /// comparée mot pour mot : un vrai nom n'est jamais traduit.
    /// </summary>
    internal static IReadOnlyList<string> InsteadOfName { get; } = ["écran intégré", "écran {0}", "GPU inconnu", "périphérique sans nom", "sans nom"];

    /// <summary>Le titre français d'un titre écrit dans <paramref name="language"/> ; <c>null</c> s'il ne se retrouve pas.</summary>
    public static string? FrenchOf(string title, string language)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (language == "fr")
        {
            return title;
        }

        var known = In(language);
        return known.French.TryGetValue(title, out var french) ? french : Refilled(title, known, french => french);
    }

    /// <summary>Un titre français, nom d'appareil compris, dans la langue d'aujourd'hui ; tel quel s'il n'a pas de traduction.</summary>
    public static string Translate(string french)
    {
        ArgumentNullException.ThrowIfNull(french);
        return Texts.Language == "fr" ? french
            : In("fr").French.ContainsKey(french) ? Texts.T(french)
            : Refilled(french, In("fr"), Texts.T) ?? french;
    }

    /// <summary>Un titre gardé sans sa langue, dans celle d'aujourd'hui ; tel quel s'il ne se retrouve pas.</summary>
    /// <param name="writtenWith">Les titres écrits en même temps, lui compris : ensemble, ils disent leur langue (<see cref="LanguageOf"/>).</param>
    public static string InTodaysLanguage(string title, IReadOnlyCollection<string> writtenWith) =>
        LanguageOf(writtenWith) is { } written && written != Texts.Language && FrenchOf(title, written) is { } french ? Translate(french) : title;

    /// <summary>Un texte écrit dans <paramref name="writtenIn"/>, dans la langue d'aujourd'hui ; tel quel s'il ne se retrouve pas.</summary>
    public static string InTodaysLanguage(string title, string writtenIn) =>
        writtenIn != Texts.Language && FrenchOf(title, writtenIn) is { } french ? Translate(french) : title;

    /// <summary>Titre d'une correction du journal, écrit dans la langue du jour où elle a été faite, dans celle d'aujourd'hui.</summary>
    public static string InTodaysLanguage(JournalEntry entry, JournalSession session)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(session);
        return InTodaysLanguage(entry.ChangeTitle, [.. session.Entries.Select(e => e.ChangeTitle).Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// Langue d'un audit gardé qui ne la note pas : celle où le plus de ses titres se retrouvent, d'abord celle d'aujourd'hui, sans lire les
    /// autres si elle en reconnaît la moitié. <c>null</c> : aucun ne se retrouve.
    /// </summary>
    public static string? LanguageOf(IReadOnlyCollection<string> titles)
    {
        ArgumentNullException.ThrowIfNull(titles);
        var (best, most) = ((string?)null, 0);
        foreach (var code in Texts.Languages.Select(l => l.Code).OrderBy(c => c == Texts.Language ? 0 : 1))
        {
            var known = titles.Count == 0 ? 0 : titles.Count(In(code).French.ContainsKey);
            if (known > most)
            {
                (best, most) = (code, known);
            }

            if (known * 2 >= titles.Count)
            {
                break;
            }
        }

        return best;
    }

    /// <param name="into">D'un texte français de MAUS au texte voulu.</param>
    private static string? Refilled(string title, Known known, Func<string, string> into)
    {
        foreach (var name in known.WithName)
        {
            if (HoleOf(title, name) is { } held)
            {
                return into(name.French).Replace(Hole, NameIn(held, known.InsteadOfName, into), StringComparison.Ordinal);
            }
        }

        return null;
    }

    /// <summary>Le nom tel quel, ou, si MAUS a écrit un texte à sa place, ce texte. « écran {0} » : seul un numéro remplit le trou.</summary>
    private static string NameIn(string held, IReadOnlyList<Named> insteadOfName, Func<string, string> into)
    {
        foreach (var text in insteadOfName)
        {
            if (!text.French.Contains(Hole, StringComparison.Ordinal))
            {
                if (held == text.Before)
                {
                    return into(text.French);
                }
            }
            else if (HoleOf(held, text) is { } number && number.All(char.IsAsciiDigit))
            {
                return into(text.French).Replace(Hole, number, StringComparison.Ordinal);
            }
        }

        return held;
    }

    private static string? HoleOf(string text, Named named) =>
        text.Length > named.Before.Length + named.After.Length
            && text.StartsWith(named.Before, StringComparison.Ordinal) && text.EndsWith(named.After, StringComparison.Ordinal)
            ? text[named.Before.Length..^named.After.Length]
            : null;

    private static Known In(string language) => Languages.GetOrAdd(language, static code =>
    {
        // Le français n'a pas de fichier : ses textes sont les clés des autres.
        IEnumerable<KeyValuePair<string, string>> texts = code == "fr" ? Texts.Load("en").Keys.Select(k => KeyValuePair.Create(k, k)) : Texts.Load(code);
        var french = new Dictionary<string, string>(StringComparer.Ordinal);
        var names = new List<Named>();
        var instead = new List<Named>();
        foreach (var (key, shown) in texts)
        {
            // Deux textes français de même traduction : le plus long est le plus précis (« Mode de gestion de l'alimentation »).
            if (!french.TryGetValue(shown, out var other) || key.Length > other.Length)
            {
                french[shown] = key;
            }

            var hole = shown.IndexOf(Hole, StringComparison.Ordinal);
            if (hole >= 0 && WithName.Contains(key))
            {
                names.Add(new(shown[..hole], shown[(hole + Hole.Length)..], key));
            }
            else if (InsteadOfName.Contains(key))
            {
                instead.Add(hole < 0 ? new(shown, string.Empty, key) : new(shown[..hole], shown[(hole + Hole.Length)..], key));
            }
        }

        // Le plus de texte fixe d'abord : « Processeur … (portable) : … » avant une forme plus courte.
        return new Known(french, [.. names.OrderByDescending(n => n.Before.Length + n.After.Length)], instead);
    });

    /// <param name="French">Texte affiché dans cette langue, et sa source française.</param>
    private sealed record Known(IReadOnlyDictionary<string, string> French, IReadOnlyList<Named> WithName, IReadOnlyList<Named> InsteadOfName);

    private sealed record Named(string Before, string After, string French);
}
