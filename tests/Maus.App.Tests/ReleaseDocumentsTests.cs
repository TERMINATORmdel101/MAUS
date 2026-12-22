using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Maus.App.Views;
using Maus.Core;

namespace Maus.App.Tests;

/// <summary>
/// Le numéro de version se change dans Directory.Build.props ; ces tests disent quels textes doivent suivre. Les textes du
/// Microsoft Store n'en font pas partie : une version peut ne pas y être envoyée.
/// </summary>
public sealed partial class ReleaseDocumentsTests
{
    [Fact]
    public void The_home_card_has_news_for_this_version() =>
        Assert.True(VersionNotes.For(AppVersion.Display).Count > 0, $"Views/VersionNotes.cs : ajouter une entrée « {AppVersion.Display} » (carte « Quoi de neuf »).");

    /// <summary>Le premier titre qui porte un numéro : une section de travail sans numéro peut le précéder.</summary>
    [Fact]
    public void The_changelog_starts_with_this_version()
    {
        var newest = NumberedTitle().Match(Read("CHANGELOG.md")).Groups["version"].Value;

        Assert.True(newest == AppVersion.Display, $"CHANGELOG.md : la version la plus récente est « {newest} », attendu « {AppVersion.Display} ».");
    }

    [Theory]
    [InlineData("Version alpha {0}**")]
    [InlineData("Version actuelle : **{0}**")]
    [InlineData("| **{0}** |")]
    public void The_readme_names_this_version_everywhere(string passage)
    {
        var expected = passage.Replace("{0}", AppVersion.Display, StringComparison.Ordinal);

        Assert.True(Read("README.md").Contains(expected, StringComparison.Ordinal), $"README.md : passage « {expected} » introuvable.");
    }

    private static string Read(string name, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", name));

    [GeneratedRegex(@"^## (?<version>\d[^\s]*)", RegexOptions.Multiline)]
    private static partial Regex NumberedTitle();
}
