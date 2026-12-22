#:property RestorePackagesWithLockFile=false
// Outil de traduction de MAUS : liste les textes à traduire, ou fusionne des traductions. Programme C# d'un seul fichier
// (.NET 10), lancé depuis la racine du dépôt :
//
//   dotnet run tools/i18n.cs -- missing en            textes source sans traduction anglaise (JSON)
//   dotnet run tools/i18n.cs -- merge es fichier.json  ajoute des traductions (clé française -> texte)
//   dotnet run tools/i18n.cs -- prune en               retire les traductions dont le texte source a disparu, et les affiche
//   dotnet run tools/i18n.cs -- rename fichier.json    garde les quatre traductions d'un texte retouché (ancien texte -> nouveau)
//
// « rename » sert aux petites retouches (faute, ponctuation, mot plus juste) : à lancer avant « prune », puis relire les
// traductions affichées. Un texte « Constaté » (Finding.Current) demande en plus de faire reconnaître l'ancien (CLAUDE.md).
//
// Langues : en, es, de, pt-BR (comme Texts.Languages, le français étant la source). Une autre langue est refusée : chaque
// fichier de i18n/ est embarqué dans MAUS, une faute de frappe (« pt », « de-DE ») ne doit pas en créer un de plus.
//
// Remplace l'ancien tools/i18n.py (12/10/2026, demande du porteur : moins de langages) ; même sortie, octet pour octet.
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

string[] languages = ["en", "es", "de", "pt-BR"];
if (args.Length < 2 || args[0] is not ("missing" or "merge" or "prune" or "rename") || (args[0] == "merge" && args.Length < 3))
{
    Console.Error.WriteLine("Usage : dotnet run tools/i18n.cs -- missing|prune <langue> | merge <langue> <fichier.json> | rename <fichier.json>");
    return 2;
}

if (args[0] != "rename" && !languages.Contains(args[1], StringComparer.Ordinal))
{
    Console.Error.WriteLine("Langue inconnue : " + args[1] + ". Langues : " + string.Join(", ", languages) + ".");
    return 2;
}

var root = FindRoot(Directory.GetCurrentDirectory());
var i18n = Path.Combine(root, "src", "Maus.Core", "Localization", "i18n");
Console.OutputEncoding = new UTF8Encoding(false);
if (args[0] == "rename")
{
    return Rename(root, i18n, languages, args[1]);
}

var (command, lang) = (args[0], args[1]);
var data = Load(Path.Combine(i18n, lang + ".json"));
switch (command)
{
    case "missing":
        var missing = Sources(root).Where(t => !data.ContainsKey(t)).ToList();
        missing.Sort(CodePointComparer.Instance);
        Console.Out.Write(JsonList(missing) + "\n");
        break;
    case "merge":
        // Un fichier absent ne doit pas passer pour une fusion réussie sans rien à fusionner.
        if (!File.Exists(args[2]))
        {
            Console.Error.WriteLine("Fichier introuvable : " + args[2]);
            Environment.Exit(2);
        }

        foreach (var (key, value) in Load(args[2]))
        {
            data[key] = value;
        }

        Save(Path.Combine(i18n, lang + ".json"), data);
        break;
    default:
        var keep = Sources(root);
        var removed = data.Where(p => !keep.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        Save(Path.Combine(i18n, lang + ".json"), data.Where(p => keep.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));

        // Sur la sortie normale, au format de « merge » : rangées dans un fichier, elles se remettent telles quelles.
        Console.Error.WriteLine(lang + " : " + removed.Count + " traduction(s) retirée(s).");
        Console.Out.Write(JsonObject(removed));
        break;
}

return 0;

static string FindRoot(string start)
{
    for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
    {
        if (File.Exists(Path.Combine(dir.FullName, "Maus.slnx")))
        {
            return dir.FullName;
        }
    }

    throw new InvalidOperationException("Lancez l'outil depuis le dépôt de MAUS (Maus.slnx introuvable).");
}

// Range les traductions de chaque ancien texte sous son nouveau texte, dans les quatre langues. À la première erreur, rien n'est
// écrit, dans aucune langue. Un ancien texte encore dans le code (retouche pas encore faite, ou texte utilisé ailleurs) garde
// aussi les siennes.
static int Rename(string root, string i18n, string[] languages, string path)
{
    if (!File.Exists(path))
    {
        Console.Error.WriteLine("Fichier introuvable : " + path);
        return 2;
    }

    var renamed = Load(path);
    var files = languages.ToDictionary(l => l, l => Load(Path.Combine(i18n, l + ".json")), StringComparer.Ordinal);
    var sources = Sources(root);
    var errors = new List<string>();
    foreach (var (before, after) in renamed)
    {
        // Ni l'un ni l'autre : le nouveau texte est mal recopié, ses traductions seraient rangées sous une clé inutilisée.
        if (!sources.Contains(before) && !sources.Contains(after))
        {
            errors.Add("Ni l'ancien texte ni le nouveau ne sont dans le code (faute de frappe ?) : " + Quote(after));
        }

        if (!Placeholders(before).SetEquals(Placeholders(after)))
        {
            errors.Add("Emplacements {0} différents : " + Quote(before));
        }

        if (renamed.Values.Count(v => v == after) > 1)
        {
            errors.Add("Même nouveau texte pour plusieurs anciens : " + Quote(after));
        }

        foreach (var (lang, data) in files)
        {
            if (!data.ContainsKey(before))
            {
                errors.Add(lang + ", ancien texte sans traduction : " + Quote(before));
            }

            if (data.ContainsKey(after))
            {
                errors.Add(lang + ", nouveau texte déjà traduit : " + Quote(after));
            }
        }
    }

    if (errors.Count > 0)
    {
        Console.Error.WriteLine("Rien n'a été changé :\n" + string.Join("\n", errors));
        return 1;
    }

    foreach (var (before, after) in renamed)
    {
        Console.Out.WriteLine(Quote(before) + "\n  devient " + Quote(after));
        foreach (var (lang, data) in files)
        {
            data[after] = data[before];
            Console.Out.WriteLine("  " + lang + " : " + Quote(data[after]));
            if (!sources.Contains(before))
            {
                data.Remove(before);
            }
        }

        if (sources.Contains(before))
        {
            Console.Out.WriteLine("  Attention : l'ancien texte est encore dans le code, ses traductions sont gardées aussi.");
        }

        if (!sources.Contains(after))
        {
            Console.Out.WriteLine("  Attention : le nouveau texte n'est pas dans le code, « prune » retirerait ses traductions.");
        }
    }

    foreach (var (lang, data) in files)
    {
        Save(Path.Combine(i18n, lang + ".json"), data);
    }

    Console.Out.WriteLine(renamed.Count + " texte(s) renommé(s). Relire les traductions ci-dessus : le sens doit rester le même.");
    return 0;
}

// Emplacements {0}, {1:0.0}… : même règle que tests/Maus.Core.Tests/Localization/TranslationCoverageTests.cs.
static HashSet<string> Placeholders(string text) =>
    [.. Regex.Matches(text, @"\{\d+(?::[^}]*)?\}").Select(m => m.Value)];

// Textes passés à T("…") dans le code (morceaux "a" + "b" recollés), plus les champs traduits des catalogues JSON.
static HashSet<string> Sources(string root)
{
    var call = new Regex("""(?:(?<![\w.])|(?<=Texts\.))T\(\s*("(?:[^"\\]|\\.)*"(?:\s*\+\s*"(?:[^"\\]|\\.)*")*)""");
    var piece = new Regex("\"((?:[^\"\\\\]|\\\\.)*)\"");
    var found = new HashSet<string>(StringComparer.Ordinal);
    var sep = Path.DirectorySeparatorChar;
    foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
    {
        var parts = Path.GetRelativePath(root, file).Split(sep);
        if (parts.Contains("obj") || parts.Contains("bin"))
        {
            continue;
        }

        foreach (Match m in call.Matches(File.ReadAllText(file, Encoding.UTF8)))
        {
            var literal = string.Concat(piece.Matches(m.Groups[1].Value).Select(p => p.Groups[1].Value));
            found.Add(literal.Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal).Replace("\\n", "\n", StringComparison.Ordinal));
        }
    }

    found.UnionWith(CatalogTexts(root));
    return found;
}

// Catalogues JSON traduits et leurs champs de texte (« [] » = chaque élément d'une liste).
// Même liste dans tests/Maus.Core.Tests/Localization/TranslationCoverageTests.cs.
static IEnumerable<string> CatalogTexts(string root)
{
    string[] rules = ["[].title", "[].explanation", "[].advice", "[].category", "[].expectedLabel", "[].labels.0", "[].labels.1", "[].fix.title", "[].fix.gain", "[].fix.risk", "[].fix.warning"];
    var catalogs = new Dictionary<string, string[]>
    {
        ["processes.json"] = ["[].category", "[].what"],
        ["m01-audit-rules.json"] = rules,
        ["m04-privacy-rules.json"] = rules,
        ["m06-visual-rules.json"] = rules,
        ["m08-bios-vendors.json"] = ["vendors[].rescueTool", "vendors[].oemTool"],
        ["m09-gpu-drivers.json"] = ["branches[].label", "branches[].note"],
        ["m12-startup-catalog.json"] = ["families[].label", "families[].item", "families[].loses", "families[].recommendation", "apps[].name"],
        ["intel-memory-controller.json"] = ["[].displayName"],
        ["hw-safety-limits.json"] = ["memoryVoltage[].source", "cpuMaxTemperature[].source"],
    };
    foreach (var (name, paths) in catalogs)
    {
        var lines = File.ReadAllLines(Path.Combine(root, "src", "Maus.Core", "Catalog", name), Encoding.UTF8)
            .Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal));
        using var document = JsonDocument.Parse(string.Join("\n", lines));
        foreach (var path in paths)
        {
            foreach (var text in Walk(document.RootElement, path.Split('.')))
            {
                yield return text;
            }
        }
    }
}

static IEnumerable<string> Walk(JsonElement node, string[] steps)
{
    if (steps.Length == 0)
    {
        if (node.ValueKind == JsonValueKind.String)
        {
            yield return node.GetString()!;
        }

        yield break;
    }

    var step = steps[0];
    var isList = step.EndsWith("[]", StringComparison.Ordinal);
    var name = isList ? step[..^2] : step;
    if (name.Length > 0)
    {
        if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(name, out node) || node.ValueKind == JsonValueKind.Null)
        {
            yield break;
        }
    }

    var items = isList ? (node.ValueKind == JsonValueKind.Array ? node.EnumerateArray().ToList() : []) : [node];
    foreach (var item in items)
    {
        foreach (var text in Walk(item, steps[1..]))
        {
            yield return text;
        }
    }
}

static Dictionary<string, string> Load(string path)
{
    if (!File.Exists(path))
    {
        return new(StringComparer.Ordinal);
    }

    var result = new Dictionary<string, string>(StringComparer.Ordinal);
    using var document = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
    foreach (var property in document.RootElement.EnumerateObject())
    {
        result[property.Name] = property.Value.GetString()!;
    }

    return result;
}

// Même écriture qu'avant : clés triées par point de code, accents gardés tels quels, deux espaces, fin de ligne finale.
static void Save(string path, Dictionary<string, string> data) => File.WriteAllText(path, JsonObject(data), new UTF8Encoding(false));

static string JsonObject(Dictionary<string, string> data)
{
    var keys = data.Keys.ToList();
    keys.Sort(CodePointComparer.Instance);
    var text = new StringBuilder();
    if (keys.Count == 0)
    {
        text.Append("{}");
    }
    else
    {
        text.Append("{\n");
        for (var i = 0; i < keys.Count; i++)
        {
            text.Append("  ").Append(Quote(keys[i])).Append(": ").Append(Quote(data[keys[i]])).Append(i < keys.Count - 1 ? ",\n" : "\n");
        }

        text.Append('}');
    }

    return text.Append('\n').ToString();
}

static string JsonList(List<string> items) =>
    items.Count == 0 ? "[]" : "[\n" + string.Join(",\n", items.Select(i => "  " + Quote(i))) + "\n]";

static string Quote(string s)
{
    var text = new StringBuilder("\"");
    foreach (var c in s)
    {
        text.Append(c switch
        {
            '"' => "\\\"",
            '\\' => "\\\\",
            '\n' => "\\n",
            '\r' => "\\r",
            '\t' => "\\t",
            '\b' => "\\b",
            '\f' => "\\f",
            < ' ' => $"\\u{(int)c:x4}",
            _ => c.ToString(),
        });
    }

    return text.Append('"').ToString();
}

// Ordre des points de code Unicode (et non des unités UTF-16), comme le tri des fichiers existants.
sealed class CodePointComparer : IComparer<string>
{
    public static readonly CodePointComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        var a = (x ?? string.Empty).EnumerateRunes().GetEnumerator();
        var b = (y ?? string.Empty).EnumerateRunes().GetEnumerator();
        while (true)
        {
            var (hasA, hasB) = (a.MoveNext(), b.MoveNext());
            if (!hasA || !hasB)
            {
                return hasA ? 1 : hasB ? -1 : 0;
            }

            var diff = a.Current.Value - b.Current.Value;
            if (diff != 0)
            {
                return diff;
            }
        }
    }
}
