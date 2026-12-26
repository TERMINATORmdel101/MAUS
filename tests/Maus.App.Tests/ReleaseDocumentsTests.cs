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

    [Fact]
    public void The_news_go_from_the_newest_version_to_the_oldest()
    {
        var versions = VersionNotes.All.Select(v => Version.Parse(v.Version)).ToList();

        Assert.Equal(versions.OrderDescending().Distinct(), versions);
        Assert.All(VersionNotes.All, v => Assert.NotEmpty(v.Lines));
    }

    /// <summary>Une mise à jour qui en saute d'autres montre aussi leurs nouveautés, trois versions et trois lignes de chacune au plus.</summary>
    [Fact]
    public void An_update_that_skips_versions_shows_the_news_of_each_one()
    {
        var skipped = VersionNotes.Since("0.8.7.3", "0.8.8.1");
        Assert.Equal(["0.8.8.1", "0.8.8"], skipped.Select(v => v.Version));
        Assert.All(skipped, v => Assert.True(v.ShowVersion));
        Assert.Equal(VersionNotes.For("0.8.8").Take(3), skipped[1].Lines);
        Assert.Contains("« Plus d'outils »", skipped[1].Lines[0], StringComparison.Ordinal);

        Assert.Equal(["0.8.8.1", "0.8.8", "0.8.7.3"], VersionNotes.Since("0.8.2", "0.8.8.1").Select(v => v.Version));

        // Rien de sauté, dernière version inconnue ou illisible, retour à une version plus ancienne : la version ouverte seulement, sans numéro.
        foreach (var (seen, current) in new (string?, string)[] { ("0.8.8", "0.8.8.1"), (null, "0.8.8.1"), ("", "0.8.8.1"), ("?", "0.8.8.1"), ("0.8.8.1", "0.8.7.3") })
        {
            var only = Assert.Single(VersionNotes.Since(seen, current));
            Assert.Equal(current, only.Version);
            Assert.False(only.ShowVersion);
        }
    }

    /// <summary>Le premier titre qui porte un numéro : une section de travail sans numéro peut le précéder.</summary>
    [Fact]
    public void The_changelog_starts_with_this_version()
    {
        var newest = NumberedTitle().Match(Read("CHANGELOG.md")).Groups["version"].Value;

        Assert.True(newest == AppVersion.Display, $"CHANGELOG.md : la version la plus récente est « {newest} », attendu « {AppVersion.Display} ».");
    }

    [Theory]
    [InlineData("Version bêta {0}**")]
    [InlineData("Version actuelle : **{0}**")]
    [InlineData("| **{0}** |")]
    public void The_readme_names_this_version_everywhere(string passage)
    {
        var expected = passage.Replace("{0}", AppVersion.Display, StringComparison.Ordinal);

        Assert.True(Read("README.md").Contains(expected, StringComparison.Ordinal), $"README.md : passage « {expected} » introuvable.");
    }

    /// <summary>MAUS a quitté l'alpha : un texte oublié le dirait encore à une partie des gens, dans une seule langue.</summary>
    [Theory]
    [InlineData("README.md")]
    [InlineData("SECURITY.md")]
    [InlineData("docs/technicien.md")]
    [InlineData("installer/msix/README.md")]
    public void No_public_text_still_says_alpha(string name)
    {
        var left = Alpha().Match(Read(name));

        Assert.False(left.Success, $"{name} : « {left.Value} » est à remplacer par « bêta » (beta).");
    }

    private static string Read(string name, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", name));

    [GeneratedRegex(@"^## (?<version>\d[^\s]*)", RegexOptions.Multiline)]
    private static partial Regex NumberedTitle();

    /// <summary>« alfa » : en espagnol et en portugais.</summary>
    [GeneratedRegex(@"\bal(?:ph|f)a\b.{0,40}", RegexOptions.IgnoreCase)]
    private static partial Regex Alpha();
}
