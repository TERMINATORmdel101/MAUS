using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Maus.Core.Localization;

namespace Maus.App.Tests;

/// <summary>
/// « À propos » cite des versions et un nombre d'opérations, écrits à la main dans <c>Ui.cs</c> : ils disent la même chose que les
/// composants livrés, que <c>THIRD-PARTY-NOTICES.md</c> et que <c>docs/store-security-design.md</c>.
/// </summary>
public sealed partial class AboutTextsTests
{
    private const string Translations = " Le texte français est la clé de ses quatre traductions : les reprendre aussi.";

    /// <summary>Le mot est écrit dans les cinq langues, avant un numéro qui reste entier ; il part avec la version finale.</summary>
    [Theory]
    [InlineData("fr", "Version bêta 1.0.0 (00155f5)")]
    [InlineData("en", "Beta version 1.0.0 (00155f5)")]
    [InlineData("es", "Versión beta 1.0.0 (00155f5)")]
    [InlineData("de", "Beta-Version 1.0.0 (00155f5)")]
    [InlineData("pt-BR", "Versão beta 1.0.0 (00155f5)")]
    public void The_beta_says_so_next_to_its_number(string language, string expected)
    {
        var before = Texts.Language;
        try
        {
            Texts.Use(language);

            Assert.Equal(expected, Ui.VersionLine("1.0.0", "1.0.0 (00155f5)"));
            Assert.DoesNotContain("beta", Ui.VersionLine("1.1.0", "1.1.0 (00155f5)").Replace('ê', 'e'), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Texts.Use(before);
        }
    }

    [Fact]
    public void The_sensor_library_has_the_version_that_is_shipped()
    {
        var version = Sensors().Match(Read("src", "Maus.Core", "Maus.Core.csproj")).Groups[1].Value;
        Assert.True(version.Length > 0, "Maus.Core.csproj : version de LibreHardwareMonitorLib introuvable, reprendre le motif de cet essai.");

        AssertAbout("LibreHardwareMonitorLib " + version);
        Assert.True(Read("THIRD-PARTY-NOTICES.md").Contains($"| LibreHardwareMonitorLib | {version} |", StringComparison.Ordinal), $"THIRD-PARTY-NOTICES.md : écrire la version {version} de LibreHardwareMonitorLib, celle de Maus.Core.csproj.");
    }

    [Theory]
    [InlineData("PresentMon")]
    [InlineData("PawnIO.Modules")]
    public void The_other_components_have_the_version_of_the_notices(string component)
    {
        var version = Regex.Match(Read("THIRD-PARTY-NOTICES.md"), $@"\*\*(?:Modules )?{Regex.Escape(component)} (\d[\d.]*)\*\*").Groups[1].Value;
        Assert.True(version.Length > 0, $"THIRD-PARTY-NOTICES.md : ligne en gras « {component} » suivie de sa version introuvable.");

        AssertAbout($"{component} {version}");
    }

    [Fact]
    public void The_engine_has_the_number_of_operations_that_is_announced()
    {
        string Engine(string file) => Read("src", "Maus.Core", "Engine", "Broker", file);
        var operations = Operation().Matches(Engine("EngineServer.cs") + Engine("EngineServer.Workshop.cs")).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToList();
        var document = Read("docs", "store-security-design.md");
        var documented = DocumentedOperation().Matches(document).Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal).ToList();
        Assert.True(operations.Count > 20, "EngineServer.cs : opérations introuvables, reprendre le motif de cet essai.");

        var different = operations.Except(documented).Concat(documented.Except(operations)).ToList();
        Assert.True(different.Count == 0 && operations.Count == documented.Count, "docs/store-security-design.md, tableau du paragraphe 1 : il doit avoir une ligne par opération du moteur (EngineServer.cs). À reprendre : " + string.Join(", ", different));
        Assert.True(document.Contains($"exactly the {operations.Count} operation names below", StringComparison.Ordinal), $"docs/store-security-design.md, paragraphe 1 : le moteur a {operations.Count} opérations, la phrase au-dessus du tableau dit un autre nombre.");

        Texts.Use("fr");
        Assert.True(Ui.AboutSecurity.Contains($"une liste fermée de {operations.Count} opérations", StringComparison.Ordinal), $"Ui.cs, AboutSecurity : le moteur a {operations.Count} opérations, le texte dit un autre nombre." + Translations);
    }

    /// <summary>Les deux dossiers nommés sont ceux où MAUS écrit, et le texte dit d'annuler avant de supprimer celui des valeurs d'origine.</summary>
    [Fact]
    public void The_folders_that_stay_on_the_pc_are_named_with_what_to_do_first()
    {
        Texts.Use("fr");
        foreach (var (folder, button) in new[] { (Core.Platform.UserData.DefaultFolder, Ui.ShowUserFolder), (Core.Platform.SystemPaths.MausData, Ui.ShowSharedFolder) })
        {
            var name = button["Afficher ".Length..];
            Assert.Contains(name, Ui.AboutFolders, StringComparison.Ordinal);
            Assert.Equal(folder, Environment.ExpandEnvironmentVariables(name), ignoreCase: true);
        }

        Assert.Contains("annulez dans MAUS les corrections que vous ne voulez pas garder", Ui.AboutFolders, StringComparison.Ordinal);
    }

    private static void AssertAbout(string component)
    {
        Texts.Use("fr");
        Assert.True(Ui.AboutComponents.Any(line => Regex.IsMatch(line, Regex.Escape(component) + @"(?![\d.]*\d)")), $"Ui.cs, AboutComponents : écrire « {component} », la version livrée." + Translations);
    }

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path]));

    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [GeneratedRegex(@"<PackageReference Include=""LibreHardwareMonitorLib"" Version=""([^""]+)""")]
    private static partial Regex Sensors();

    [GeneratedRegex(@"^\s*case ""([a-z.]+)"":", RegexOptions.Multiline)]
    private static partial Regex Operation();

    [GeneratedRegex(@"^\| \d+ \| `([a-z.]+)` \|", RegexOptions.Multiline)]
    private static partial Regex DocumentedOperation();
}
