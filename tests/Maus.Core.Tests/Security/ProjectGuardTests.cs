using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Maus.Core.Tests.Security;

/// <summary>
/// Garde des réglages du projet : aucun test sauté, aucun avertissement masqué sans que cela se voie, aucune bibliothèque qui
/// embarque un pilote. Un test rouge se corrige dans le code ; ces listes ne changent qu'avec l'accord de l'auteur.
/// </summary>
public partial class ProjectGuardTests
{
    private const string AskFirst = "Corriger la cause dans le code ; si c'est impossible, demander à l'auteur avant de toucher à ce test.";

    private static readonly string[] ProjectPatterns = ["*.csproj", "*.props", "*.targets"];

    [Fact]
    public void Warnings_are_hidden_in_the_code_only_where_they_were_reviewed()
    {
        var found = CodeFiles("src").Concat(CodeFiles("tests"))
            .SelectMany(file => HiddenWarnings(File.ReadAllText(file)).Select(what => $"{Relative(file)} : {what}"))
            .Order(StringComparer.Ordinal)
            .ToList();
        string[] known =
        [
            "src/Maus.App/Appearance/AppearanceManager.cs : WPF0001",
            "src/Maus.Core/Reporting/AuditReport.cs : CA1869",
            "src/Maus.Core/Workshop/Memory/PawnIoMemorySources.cs : CA1816",
            "tests/UserDataOfTests.cs : \"Usage\", \"CA2255\"",
        ];

        Assert.True(found.SequenceEqual(known, StringComparer.Ordinal),
            $"Avertissement masqué par #pragma ou par SuppressMessage. Prévu :\n{string.Join("\n", known)}\nTrouvé :\n{string.Join("\n", found)}\n{AskFirst}");
    }

    [Fact]
    public void No_test_is_skipped()
    {
        var found = CodeFiles("tests").Where(file => SkippedTest().IsMatch(File.ReadAllText(file))).Select(Relative).ToList();

        Assert.True(found.Count == 0, $"Test sauté (Skip) dans {string.Join(", ", found)} : un test sauté ne protège plus rien. {AskFirst}");
    }

    [Fact]
    public void Warnings_are_never_hidden_by_the_project_files()
    {
        var files = ProjectFiles();
        var found = files.Where(file => HiddenByProject().IsMatch(File.ReadAllText(file))).Select(Relative).ToList();

        Assert.True(files.Count >= 9, "Les fichiers de réglages (.csproj, .props) n'ont pas été trouvés : ce test ne vérifie plus rien.");
        Assert.True(found.Count == 0, $"Avertissements masqués ou assouplis (NoWarn, TreatWarningsAsErrors, WarningLevel) dans {string.Join(", ", found)}. {AskFirst}");
    }

    [Fact]
    public void Editorconfig_turns_off_only_the_three_known_rules()
    {
        var files = Directory.EnumerateFiles(Root(), ".editorconfig").Concat(InProject(".editorconfig", "src", "tests"))
            .Concat(Directory.EnumerateFiles(Root(), "*.globalconfig")).Concat(InProject("*.globalconfig", "src", "tests"));
        var found = files.SelectMany(file => TurnedOffRules(File.ReadAllText(file))).Order(StringComparer.Ordinal).ToList();

        Assert.True(found.SequenceEqual(["CA1303", "CA1707", "CA2007"], StringComparer.Ordinal),
            $"Règles coupées ou baissées dans .editorconfig : {string.Join(", ", found)}. Prévu : CA1303, CA1707, CA2007. {AskFirst}");
    }

    /// <summary>
    /// Pilote embarqué : docs/store-security-design.md, lu par Microsoft, dit que MAUS n'en livre aucun. Ces bibliothèques en
    /// installent un : https://github.com/Blacktempel/BlackSharp.Driver, employée par LibreHardwareMonitor après la 0.9.6
    /// (https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/pull/2666).
    /// </summary>
    [Fact]
    public void No_library_brings_a_windows_driver()
    {
        var locks = InProject("packages.lock.json", "src").ToList();
        var found = locks.Where(file => DriverLibrary().IsMatch(File.ReadAllText(file))).Select(Relative).ToList();

        Assert.True(locks.Count >= 4, "Les fichiers packages.lock.json de src n'ont pas été trouvés : ce test ne vérifie plus rien.");
        Assert.True(found.Count == 0,
            $"Bibliothèque qui embarque un pilote Windows dans {string.Join(", ", found)} : docs/store-security-design.md dit que MAUS n'en livre aucun. Rester à LibreHardwareMonitorLib 0.9.6, ou demander à l'auteur.");
    }

    /// <summary>Sans ce réglage, « dotnet test » répond « réussi » quand il ne trouve aucun test (tests/essais.runsettings, lu par toutes les séries).</summary>
    [Fact]
    public void A_series_without_any_test_is_a_failure()
    {
        const string Todo = "Remettre ce réglage : sans lui, un installateur peut être fabriqué sans qu'aucun test ait tourné.";
        Assert.True(File.ReadAllText(Path.Combine(Root(), "tests", "essais.runsettings")).Contains("<TreatNoTestsAsError>true</TreatNoTestsAsError>", StringComparison.Ordinal),
            "TreatNoTestsAsError manque dans tests/essais.runsettings. " + Todo);
        var props = File.ReadAllText(Path.Combine(Root(), "Directory.Build.props"));
        Assert.True(props.Contains("EndsWith('.Tests')", StringComparison.Ordinal) && props.Contains("tests\\essais.runsettings</RunSettingsFilePath>", StringComparison.Ordinal),
            "Directory.Build.props ne donne plus tests/essais.runsettings aux séries de tests. " + Todo);
        Assert.All(InProject("*.csproj", "tests"), file => Assert.True(file.EndsWith(".Tests.csproj", StringComparison.Ordinal),
            $"{Relative(file)} : le nom d'une série de tests finit par « .Tests », sinon elle n'est ni lancée par GitHub ni couverte par ce réglage."));
    }

    /// <summary>Un projet déjà compilé ne redonne pas ses avertissements : la vérification et le paquet recompilent tout.</summary>
    [Theory]
    [InlineData("tools/verifier.ps1")]
    [InlineData("installer/msix/build-msix.ps1")]
    public void The_check_before_a_release_compiles_everything_again(string script)
    {
        var build = Assert.Single(File.ReadAllLines(Path.Combine(Root(), script)), line => line.StartsWith("dotnet build ", StringComparison.Ordinal));

        Assert.Contains(" --no-incremental ", build, StringComparison.Ordinal);
        Assert.Contains(" -warnaserror ", build, StringComparison.Ordinal);
    }

    /// <summary>Dependabot : une bibliothèque va dans le premier groupe qui la reconnaît ; celles du benchmark changent les mesures et restent donc à part.</summary>
    [Fact]
    public void Dependabot_keeps_the_benchmark_apart_and_the_sensor_library_as_it_is()
    {
        var settings = File.ReadAllText(Path.Combine(Root(), ".github", "dependabot.yml"));
        var benchmark = settings.IndexOf("\n      benchmark:", StringComparison.Ordinal);
        string[] libraries = ["\"Vortice*\"", "\"SharpGen*\"", "\"Microsoft.Direct3D.DXC\""];
        var others = settings.IndexOf("\n      bibliotheques-nuget:", StringComparison.Ordinal);

        Assert.True(benchmark > 0 && others > benchmark, ".github/dependabot.yml : le groupe « benchmark » doit rester avant « bibliotheques-nuget ».");
        Assert.True(libraries.All(p => settings[benchmark..others].Contains(p, StringComparison.Ordinal)),
            ".github/dependabot.yml : le groupe « benchmark » doit garder Vortice*, SharpGen* et Microsoft.Direct3D.DXC.");
        Assert.True(settings.Contains("- dependency-name: \"LibreHardwareMonitorLib\"", StringComparison.Ordinal),
            ".github/dependabot.yml : LibreHardwareMonitorLib doit rester écartée (la suite embarque un pilote). Demander à l'auteur avant d'en changer.");
    }

    /// <summary>Chaque motif reconnaît ce qu'il surveille. Les exemples sont coupés en deux : ce fichier est lu lui aussi.</summary>
    [Fact]
    public void Patterns_see_a_forbidden_line()
    {
        Assert.Matches(HiddenWarning(), "class A;\n#pragma" + " warning disable CA0000\n");
        Assert.DoesNotMatch(HiddenWarning(), "#pragma" + " warning restore CA0000");
        Assert.Equal(["CA0000", "\"Usage\", \"CA0001\"", "\"Usage\", \"CA0002\"", "\"Usage\", \"CA0003:Nom\""], HiddenWarnings(
            "#pragma" + " warning disable CA0000\n[Suppress" + "Message(\"Usage\", \"CA0001\", Justification = \"a\")]\n[assembly: Suppress" + "MessageAttribute(\"Usage\", \"CA0002\")]\n"
            + "[Unconditional" + "Suppress" + "Message(\"Usage\",\n    \"CA0003:Nom\")]\n"));
        Assert.All(["[Fact" + "(Skip = \"plus tard\")]", "[Theory" + "(DisplayName = \"a\", Skip=\"plus tard\")]", "[InlineData" + "(1, Skip = \"plus tard\")]"], line => Assert.Matches(SkippedTest(), line));
        Assert.DoesNotMatch(SkippedTest(), "[Fact]\npublic void A() => restore.SilentlySkip = true;");
        Assert.All(["<NoWarn>CA0000</NoWarn>", "<TreatWarningsAsErrors>false</TreatWarningsAsErrors>", "<WarningLevel>0</WarningLevel>", "<WarningsNotAsErrors>CA0000</WarningsNotAsErrors>"], line => Assert.Matches(HiddenByProject(), line));
        Assert.Equal(["CA0001", "CA0002", "category-Security"], TurnedOffRules(
            "dotnet_diagnostic.CA0001.severity = none\r\ndotnet_diagnostic.CA0002.severity=silent\r\ndotnet_diagnostic.CA0003.severity = warning\r\ndotnet_analyzer_diagnostic.category-Security.severity = none\r\n"));
        Assert.Matches(DriverLibrary(), "\"BlackSharp.Driver\": { \"type\": \"Transitive\" }");
        Assert.DoesNotMatch(DriverLibrary(), "\"BlackSharp.Core\": { \"type\": \"Transitive\" }");
    }

    private static IEnumerable<string> HiddenWarnings(string code) =>
        HiddenWarning().Matches(code).Concat(SuppressedWarning().Matches(code)).Select(m => Spaces().Replace(m.Groups[1].Value.Trim(), " "));

    private static IEnumerable<string> TurnedOffRules(string settings) =>
        RuleSeverity().Matches(settings).Where(m => m.Groups[2].Value is not ("warning" or "error")).Select(m => m.Groups[1].Value);

    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    private static string Relative(string file) => Path.GetRelativePath(Root(), file).Replace('\\', '/');

    private static IEnumerable<string> CodeFiles(string folder) => InProject("*.cs", folder);

    private static List<string> ProjectFiles() =>
        [.. ProjectPatterns.SelectMany(p => Directory.EnumerateFiles(Root(), p).Concat(InProject(p, "src", "tests", "installer")))];

    /// <summary>Fichiers du projet, sans les dossiers bin et obj, que la compilation remplit.</summary>
    private static IEnumerable<string> InProject(string pattern, params string[] folders) =>
        folders.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(Root(), folder), pattern, SearchOption.AllDirectories))
            .Where(file => !Relative(file).Split('/').Any(part => part is "bin" or "obj"));

    [GeneratedRegex(@"^\s*#pragma warning disable([^\r\n]*)", RegexOptions.Multiline)]
    private static partial Regex HiddenWarning();

    /// <summary>Attribut de .NET qui masque un avertissement : sa catégorie et sa règle.</summary>
    [GeneratedRegex(@"SuppressMessage\w*\s*\(([^,]*,[^,)]*)")]
    private static partial Regex SuppressedWarning();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\[(Fact|Theory|InlineData|MemberData)\([^\])]*\bSkip\s*=")]
    private static partial Regex SkippedTest();

    [GeneratedRegex("NoWarn|TreatWarningsAsErrors|WarningLevel|WarningsNotAsErrors")]
    private static partial Regex HiddenByProject();

    [GeneratedRegex(@"^\s*dotnet_(?:analyzer_)?diagnostic\.(?:(\S+)\.)?severity\s*=\s*(\w+)", RegexOptions.Multiline)]
    private static partial Regex RuleSeverity();

    [GeneratedRegex(@"""BlackSharp\.(Driver|Hardware)[\w.]*""")]
    private static partial Regex DriverLibrary();
}
