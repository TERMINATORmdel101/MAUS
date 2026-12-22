using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Maus.Core.Modules.M03Updates;
using Maus.Core.Modules.M08Bios;
using Maus.Core.Modules.M09Gpu;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Rules;
using Maus.Core.Tests.Localization;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Memory;

namespace Maus.Core.Tests.Rules;

/// <summary>
/// Les catalogues JSON de <c>src/Maus.Core/Catalog</c> s'écrivent à la main : chaque champ y est lu par le programme, et chaque texte est
/// traduit ou reconnu comme non traduit. Ce contrôle strict reste dans les essais : le programme, lui, ignore un champ inconnu et démarre.
/// </summary>
public sealed partial class CatalogFilesTests
{
    private const string CatalogFolder = "src/Maus.Core/Catalog";

    private static readonly Dictionary<string, Type> Types = new(StringComparer.Ordinal)
    {
        ["gpu-reference-power.json"] = typeof(GpuReferenceCatalog),
        ["hw-safety-limits.json"] = typeof(SafetyLimits),
        ["intel-memory-controller.json"] = typeof(List<ImcFamily>),
        ["m01-audit-rules.json"] = typeof(List<RegistryRule>),
        ["m03-windows-lifecycle.json"] = typeof(WindowsLifecycleCatalog),
        ["m04-privacy-rules.json"] = typeof(List<RegistryRule>),
        ["m06-visual-rules.json"] = typeof(List<RegistryRule>),
        ["m08-bios-vendors.json"] = typeof(BiosVendorCatalog),
        ["m09-gpu-drivers.json"] = typeof(GpuDriverCatalog),
        ["m12-startup-catalog.json"] = typeof(StartupCatalog),
        ["processes.json"] = typeof(List<KnownProcess>),
    };

    /// <summary>Champs écrits pour le lecteur du catalogue (source, date de relecture) et que le programme ne lit pas, par leur nom.</summary>
    private static readonly Dictionary<string, string[]> Documentary = new(StringComparer.Ordinal)
    {
        ["m03-windows-lifecycle.json"] = ["reviewed", "source"],
    };

    private static readonly string[] RuleTechnicalFields = ["[].id", "[].hive", "[].path", "[].name", "[].expect", "[].value", "[].severity", "[].fix.effect", "[].fix.alsoDelete[]"];

    /// <summary>
    /// Textes que MAUS n'affiche pas, ou montre tels quels dans toutes les langues : identifiants, motifs, dates, liens, noms propres,
    /// références d'une source. « * » : n'importe quelle clé.
    /// </summary>
    private static readonly Dictionary<string, string[]> NotTranslated = new(StringComparer.Ordinal)
    {
        ["gpu-reference-power.json"] = ["checkedOn", "cards[].model", "cards[].source", "cards[].checkedOn"],
        ["hw-safety-limits.json"] = ["cpuMaxTemperature[].pattern"],
        ["intel-memory-controller.json"] =
        [
            "[].id", "[].cpuModels[]", "[].sources[]", "[].memoryTypes[]", "[].unavailable[]", "[].uncoreMsrModels[]",
            "[].channels[].name", "[].channels[].base", "[].channels[].presenceOffset", "[].channels[].presenceMask",
            "[].settings[].key", "[].settings[].offset", "[].settings[].bits", "[].settings[].values.*", "[].settings[].cpuModels[]", "[].settings[].sources[]",
            "[].clocks[].key", "[].clocks[].offset", "[].clocks[].bits", "[].clocks[].referenceOffset", "[].clocks[].referenceBits", "[].clocks[].gearBits", "[].clocks[].gearOffset",
            "[].clocks[].cpuModels[]", "[].clocks[].sources[]",
            "[].fields[].key", "[].fields[].group", "[].fields[].register", "[].fields[].offset", "[].fields[].bits", "[].fields[].memoryTypes[]", "[].fields[].confidence", "[].fields[].sources[]",
        ],
        ["m01-audit-rules.json"] = RuleTechnicalFields,
        ["m03-windows-lifecycle.json"] =
        [
            "reviewed", "source", "windows10EndOfSupport", "releases[].version", "releases[].homePro", "releases[].enterpriseEducation", "releases[].released",
            "releases[].enablementPackage", "releases[].enablementTarget", "releases[].ltsc", "releases[].iotLtsc", "knownIssues", "releases[].knownIssues",
        ],
        ["m04-privacy-rules.json"] = RuleTechnicalFields,
        ["m06-visual-rules.json"] = RuleTechnicalFields,
        ["m08-bios-vendors.json"] = ["vendors[].name", "vendors[].match[]", "vendors[].supportUrl", "vendors[].searchUrl", "vendors[].boardTool"],
        ["m09-gpu-drivers.json"] =
        [
            "checkedOn", "branches[].id", "branches[].vendor", "branches[].namePattern", "branches[].deviceIds[]", "branches[].scheme", "branches[].latestVersion",
            "branches[].latestDriverVersion", "branches[].releasedOn", "branches[].downloadUrl", "vendorDownloads.*", "resizableBarCapable.*", "frameGenerationPattern",
        ],
        ["m12-startup-catalog.json"] = ["families[].id", "families[].advice", "apps[].family", "apps[].names[]", "apps[].exactNames[]", "apps[].executables[]", "apps[].packages[]"],
        ["processes.json"] = ["[].names[]"],
    };

    public static TheoryData<string> Files => [.. Directory.EnumerateFiles(Path.Combine(Root(), "src", "Maus.Core", "Catalog"), "*.json").Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Files))]
    public void Every_field_of_a_catalog_is_read_by_maus(string file)
    {
        Assert.True(Types.TryGetValue(file, out var type), $"{CatalogFolder}/{file} est nouveau : ajouter le type qui le lit à Types, dans tests/Maus.Core.Tests/Rules/CatalogFilesTests.cs.");
        var catalog = Read(file);
        foreach (var name in Documentary.GetValueOrDefault(file) ?? [])
        {
            catalog.AsObject().Remove(name);
        }

        var strict = new JsonSerializerOptions(EmbeddedCatalog.JsonOptions) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
        var error = Record.Exception(() => catalog.Deserialize(type, strict));

        Assert.True(
            error is null,
            $"{CatalogFolder}/{file} contient un champ que MAUS ne lit pas : son contenu serait ignoré sans rien dire (un avertissement perdu, une correction cochée d'avance). Corriger le nom du champ ; "
            + $"s'il sert seulement au lecteur du fichier, l'ajouter à Documentary, dans CatalogFilesTests.cs.\n{error?.Message}");
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Every_text_of_a_catalog_is_translated_or_known_as_not_translated(string file)
    {
        var translated = TranslationCoverageTests.Catalogs.GetValueOrDefault(file) ?? [];
        var kept = NotTranslated.GetValueOrDefault(file) ?? [];

        var unknown = TextPaths(Read(file), string.Empty)
            .Distinct(StringComparer.Ordinal)
            .Where(path => !translated.Contains(path) && !kept.Contains(path) && !kept.Contains(AnyKey(path)))
            .ToList();

        Assert.True(
            unknown.Count == 0,
            $"{CatalogFolder}/{file} contient des textes dont personne n'a dit s'ils se traduisent : ils s'afficheraient en français dans toutes les langues. Champ affiché : l'ajouter à CatalogTexts "
            + "(tools/i18n.cs) et à Catalogs (tests/Maus.Core.Tests/Localization/TranslationCoverageTests.cs), puis lancer « dotnet run tools/i18n.cs ». Champ non affiché : l'ajouter à NotTranslated, "
            + "dans CatalogFilesTests.cs.\n" + string.Join("\n", unknown));
    }

    /// <summary>La liste des textes à traduire est écrite dans l'outil et dans l'essai : les deux disent la même chose.</summary>
    [Fact]
    public void The_translation_tool_and_the_tests_read_the_same_catalog_fields()
    {
        var tool = File.ReadAllText(Path.Combine(Root(), "tools", "i18n.cs"));
        var rules = RulesList().Match(tool);
        var inTool = CatalogLine().Matches(tool).ToDictionary(
            m => m.Groups["file"].Value,
            m => Paths(m.Groups["paths"].Value is "rules" ? rules.Groups["paths"].Value : m.Groups["paths"].Value),
            StringComparer.Ordinal);

        Assert.True(rules.Success && inTool.Count > 0, "La liste CatalogTexts de tools/i18n.cs ne se lit plus : adapter RulesList et CatalogLine dans CatalogFilesTests.cs.");
        var expected = TranslationCoverageTests.Catalogs.Select(c => $"{c.Key} : {string.Join(", ", c.Value)}").Order(StringComparer.Ordinal).ToList();
        var actual = inTool.Select(c => $"{c.Key} : {string.Join(", ", c.Value)}").Order(StringComparer.Ordinal).ToList();
        var different = expected.Except(actual).Select(l => "dans l'essai seulement : " + l).Concat(actual.Except(expected).Select(l => "dans l'outil seulement : " + l)).ToList();
        Assert.True(
            different.Count == 0,
            "CatalogTexts (tools/i18n.cs) et Catalogs (tests/Maus.Core.Tests/Localization/TranslationCoverageTests.cs) ne nomment plus les mêmes champs : écrire la même liste des deux côtés, dans le même "
            + "ordre.\n" + string.Join("\n", different));
    }

    private static JsonNode Read(string file) =>
        JsonNode.Parse(
            File.ReadAllText(Path.Combine(Root(), "src", "Maus.Core", "Catalog", file)),
            documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!;

    /// <summary>Chemin de chaque texte, écrit comme dans la liste des textes à traduire (« branches[].label »).</summary>
    private static IEnumerable<string> TextPaths(JsonNode? node, string path) => node switch
    {
        JsonObject fields => fields.SelectMany(field => TextPaths(field.Value, path.Length == 0 ? field.Key : $"{path}.{field.Key}")),
        JsonArray items => items.SelectMany(item => TextPaths(item, path + "[]")),
        JsonValue value when value.GetValueKind() == JsonValueKind.String => [path],
        _ => [],
    };

    /// <summary>« vendorDownloads.Amd » devient « vendorDownloads.* ».</summary>
    private static string AnyKey(string path) => path[..(path.LastIndexOf('.') + 1)] + "*";

    private static List<string> Paths(string list) => [.. Quoted().Matches(list).Select(m => m.Groups["text"].Value)];

    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    [GeneratedRegex(@"string\[\] rules = \[(?<paths>""[^;]+)\];")]
    private static partial Regex RulesList();

    [GeneratedRegex(@"\[""(?<file>[\w-]+\.json)""\] = (?<paths>rules|\[""[^\r\n]+""\])")]
    private static partial Regex CatalogLine();

    [GeneratedRegex(@"""(?<text>[^""]+)""")]
    private static partial Regex Quoted();
}
