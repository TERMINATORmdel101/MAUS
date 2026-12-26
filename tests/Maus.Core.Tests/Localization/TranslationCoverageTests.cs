using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Maus.Core.Localization;

namespace Maus.Core.Tests.Localization;

/// <summary>
/// Chaque texte passé à <c>T("…")</c> dans le code doit avoir sa traduction anglaise, espagnole, allemande et portugaise (Brésil),
/// avec les mêmes emplacements {0}, {1}…
/// </summary>
public partial class TranslationCoverageTests
{
    public static TheoryData<string> Languages => ["en", "es", "de", "pt-BR"];

    [Theory]
    [MemberData(nameof(Languages))]
    public void Every_text_marked_for_translation_is_translated(string language)
    {
        var translations = Texts.Load(language);
        var missing = SourceTexts().Where(text => !translations.ContainsKey(text)).Order(StringComparer.Ordinal).ToList();

        Assert.True(missing.Count == 0, $"{missing.Count} texte(s) sans traduction « {language} » :\n" + string.Join("\n", missing.Take(40)));
    }

    /// <summary>
    /// L'outil et le test précédent ne lisent que les textes écrits en entier dans l'appel : une condition, une chaîne $"…" ou un
    /// bout de phrase ajouté s'afficherait en français dans toutes les langues.
    /// </summary>
    [Fact]
    public void Every_translated_text_can_be_read_in_the_code()
    {
        var wrong = SourceFiles().SelectMany(file => UnreadableCalls(File.ReadAllText(file)).Select(call => Path.GetFileName(file) + " : " + call)).ToList();

        Assert.True(wrong.Count == 0, "Écrire T(\"…\"), T(\"… {0}\", valeur) ou condition ? T(\"…\") : T(\"…\") :\n" + string.Join("\n", wrong));
    }

    [Theory]
    [InlineData("""T("Un texte.")""", true)]
    [InlineData("""T("Un texte " + "coupé.")""", true)]
    [InlineData("""T("{0} sur 100", score)""", true)]
    [InlineData("""Texts.T(rule.Title)""", true)]
    [InlineData("""T(fix.Title ?? rule.Advice ?? rule.Title)""", true)]
    [InlineData("""ok ? T("Oui") : T("Non")""", true)]
    [InlineData("""T(ok ? "Oui" : "Non")""", false)]
    [InlineData("""T(ok ? oui : non)""", false)]
    [InlineData("""T($"Score : {score}")""", false)]
    [InlineData("""T(@"Dossier")""", false)]
    [InlineData("""T("Début " + suite)""", false)]
    [InlineData("""T("Début " + (ok ? "oui" : "non"))""", false)]
    [InlineData("""T(titre + " fin")""", false)]
    [InlineData("""T(titre ?? "Sans titre")""", false)]
    [InlineData("""T(string.Join(" ", mots))""", false)]
    public void Only_whole_texts_and_named_values_can_be_translated(string code, bool readable) =>
        Assert.Equal(readable, !UnreadableCalls(code).Any());

    /// <summary>L'adresse d'une page des Paramètres sert au bouton « Ouvrir dans Windows » (Finding.SettingsPage) ; un texte affiché donne le chemin.</summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void No_displayed_text_shows_the_address_of_a_settings_page(string language)
    {
        var translations = Texts.Load(language);
        var wrong = SourceTexts().SelectMany(text => new[] { text, translations.GetValueOrDefault(text, string.Empty) })
            .Where(text => text.Contains("ms-settings:", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.True(wrong.Count == 0, "Donner le chemin, pas l'adresse :\n" + string.Join("\n", wrong));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Translations_keep_the_same_placeholders(string language)
    {
        var wrong = Texts.Load(language)
            .Where(pair => !Placeholders(pair.Key).SetEquals(Placeholders(pair.Value)))
            .Select(pair => pair.Key)
            .ToList();

        Assert.True(wrong.Count == 0, "Emplacements différents :\n" + string.Join("\n", wrong));
    }

    /// <summary>Un texte écrit deux fois dans un fichier de langue : seule sa dernière traduction s'affiche, et corriger la première ne change rien.</summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void No_text_is_translated_twice(string language)
    {
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream($"Maus.Core.Localization.i18n.{language}.json")!;
        using var document = JsonDocument.Parse(stream);
        var twice = document.RootElement.EnumerateObject().GroupBy(text => text.Name, StringComparer.Ordinal).Where(text => text.Count() > 1).Select(text => text.Key).ToList();

        Assert.True(twice.Count == 0, "Écrits deux fois :\n" + string.Join("\n", twice));
    }

    /// <summary>Accolade seule, emplacement mal fermé : le test précédent ne les voit pas, et <see cref="Texts.T(string, object?[])"/> les rencontrerait à l'affichage.</summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void Translations_with_placeholders_can_be_filled(string language)
    {
        var args = Enumerable.Repeat<object?>(new AnyValue(), 20).ToArray();
        var wrong = Texts.Load(language)
            .Where(pair => Placeholders(pair.Key).Count > 0 && !CanFormat(pair.Value, args))
            .Select(pair => pair.Key)
            .ToList();

        Assert.True(wrong.Count == 0, "Modèles invalides :\n" + string.Join("\n", wrong));
    }

    private static bool CanFormat(string text, object?[] args)
    {
        try
        {
            _ = string.Format(CultureInfo.InvariantCulture, text, args);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Accepte tous les formats ({0:d}, {0:0.0}…) : c'est la forme du modèle qui est contrôlée, pas la valeur.</summary>
    private sealed class AnyValue : IFormattable
    {
        public string ToString(string? format, IFormatProvider? formatProvider) => "x";
    }

    /// <summary>L'espace avant « % » dépend de la langue : une mesure passe par le texte traduit « {0} % ».</summary>
    [Fact]
    public void The_percent_sign_is_never_added_by_hand()
    {
        Assert.Equal("{0}%", Texts.Load("en")["{0} %"]);
        Assert.DoesNotContain(SourceFiles().SelectMany(File.ReadLines), line => HandWrittenPercent().IsMatch(line));
    }

    [Fact]
    public void A_wrong_template_never_breaks_the_screen()
    {
        Assert.Equal("{0", Texts.T("{0", "valeur"));
        Assert.Equal("{5}", Texts.T("{5}", "valeur"));
    }

    [Fact]
    public void French_is_the_source_and_needs_no_file()
    {
        Assert.Empty(Texts.Load("fr"));
        Assert.Equal(["fr", "en", "es", "de", "pt-BR"], Texts.Languages.Select(l => l.Code));
    }

    /// <summary>Premier lancement : la langue de Windows si MAUS la parle (portugais du Portugal compris, servi en portugais du Brésil), sinon l'anglais.</summary>
    [Theory]
    [InlineData("fr", "fr")]
    [InlineData("es", "es")]
    [InlineData("de", "de")]
    [InlineData("pt", "pt-BR")]
    [InlineData("it", "en")]
    [InlineData("en", "en")]
    public void Windows_language_gives_the_language_of_maus(string windows, string maus) =>
        Assert.Equal(maus, Texts.FromLanguage(windows));

    /// <summary>Chaque langue autre que le français a son fichier embarqué (« pt-BR.json » compris : le tiret ne change pas son nom).</summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void Every_language_has_its_embedded_file(string language)
    {
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream($"Maus.Core.Localization.i18n.{language}.json");

        Assert.NotNull(stream);
    }

    /// <summary>
    /// Textes source : littéraux passés à T( dans src/**/*.cs (chaînes simples, éventuellement coupées en « "a" + "b" »,
    /// séquences d'échappement C# décodées).
    /// </summary>
    internal static HashSet<string> SourceTexts([CallerFilePath] string here = "")
    {
        var root = SourceFolder(here);
        var texts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in SourceFiles(here))
        {
            foreach (Match match in TCall().Matches(File.ReadAllText(file)))
            {
                texts.Add(Regex.Unescape(string.Concat(match.Groups["piece"].Captures.Select(c => c.Value))));
            }
        }

        // Catalogues JSON traduits : leurs champs de texte comptent aussi (même liste que tools/i18n.cs).
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        foreach (var (name, paths) in Catalogs)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "Maus.Core", "Catalog", name)), options);
            foreach (var path in paths)
            {
                texts.UnionWith(Walk(document.RootElement, path.Split('.'), 0));
            }
        }

        return texts;
    }

    private static string SourceFolder(string here) => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src"));

    private static IEnumerable<string> SourceFiles([CallerFilePath] string here = "") =>
        Directory.EnumerateFiles(SourceFolder(here), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    /// <summary>
    /// Appels de T( dont le texte n'est ni une chaîne simple entière, ni une valeur nommée (texte d'un catalogue, relevé à part). La
    /// déclaration de T elle-même et sa mention dans un commentaire ne sont pas des appels.
    /// </summary>
    private static IEnumerable<string> UnreadableCalls(string code) =>
        AnyTCall().Matches(code)
            .Where(call => !ReadableText().IsMatch(code, call.Index + call.Length))
            .Select(call => code[call.Index..Math.Min(code.Length, call.Index + 80)].ReplaceLineEndings(" "));

    private static readonly string[] RuleFields =
        ["[].title", "[].explanation", "[].advice", "[].category", "[].expectedLabel", "[].labels.0", "[].labels.1", "[].fix.title", "[].fix.gain", "[].fix.risk", "[].fix.warning"];

    internal static readonly Dictionary<string, string[]> Catalogs = new(StringComparer.Ordinal)
    {
        ["processes.json"] = ["[].category", "[].what"],
        ["m01-audit-rules.json"] = RuleFields,
        ["m04-privacy-rules.json"] = RuleFields,
        ["m06-visual-rules.json"] = RuleFields,
        ["m08-bios-vendors.json"] = ["vendors[].rescueTool", "vendors[].oemTool"],
        ["m09-gpu-drivers.json"] = ["branches[].label", "branches[].note"],
        ["m12-startup-catalog.json"] = ["families[].label", "families[].item", "families[].loses", "families[].recommendation", "apps[].name"],
        ["intel-memory-controller.json"] = ["[].displayName"],
        ["hw-safety-limits.json"] = ["memoryVoltage[].source", "cpuMaxTemperature[].source"],
    };

    /// <summary>Textes d'un chemin « a[].b.c » dans un document JSON (« [] » : chaque élément de la liste).</summary>
    private static IEnumerable<string> Walk(JsonElement node, string[] steps, int index)
    {
        if (index == steps.Length)
        {
            if (node.ValueKind == JsonValueKind.String)
            {
                yield return node.GetString()!;
            }

            yield break;
        }

        var step = steps[index];
        var isList = step.EndsWith("[]", StringComparison.Ordinal);
        var name = isList ? step[..^2] : step;
        if (name.Length > 0 && (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(name, out node)))
        {
            yield break;
        }

        var items = isList && node.ValueKind == JsonValueKind.Array ? node.EnumerateArray().ToList() : [node];
        foreach (var item in items)
        {
            foreach (var text in Walk(item, steps, index + 1))
            {
                yield return text;
            }
        }
    }

    private static HashSet<string> Placeholders(string text) =>
        [.. PlaceholderPattern().Matches(text).Select(m => m.Value)];

    [GeneratedRegex(@"(?:(?<![\w.])|(?<=Texts\.))T\(\s*""(?<piece>(?:[^""\\]|\\.)*)""(?:\s*\+\s*""(?<piece>(?:[^""\\]|\\.)*)"")*")]
    private static partial Regex TCall();

    [GeneratedRegex(@"(?:(?<![\w.])(?<!static string )|(?<=Texts\.))T\(")]
    private static partial Regex AnyTCall();

    /// <summary>Une chaîne simple (coupée ou non) ou des noms (a.B ?? c.D), puis la fin du premier argument.</summary>
    [GeneratedRegex(@"\G\s*(?:""(?:[^""\\]|\\.)*""(?:\s*\+\s*""(?:[^""\\]|\\.)*"")*|[A-Za-z_][\w.]*(?:\s*\?\?\s*[A-Za-z_][\w.]*)*)\s*[,)]")]
    private static partial Regex ReadableText();

    /// <summary>Le signe ajouté à un nombre, ou derrière un nombre dans un texte à trous qui n'est pas traduit.</summary>
    [GeneratedRegex(@"\+ "" ?%""|\$""[^""]*\} ?%[)""]")]
    private static partial Regex HandWrittenPercent();

    [GeneratedRegex(@"\{\d+(?::[^}]*)?\}")]
    private static partial Regex PlaceholderPattern();
}
