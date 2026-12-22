using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Maus.Core.Tests.Legal;

/// <summary>Chaque licence du tableau des composants tiers se retrouve dans ce que MAUS livre.</summary>
public sealed partial class ShippedLicensesTests
{
    private static string Read(string name, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", name));

    [Fact]
    public void Every_license_of_the_notices_table_comes_with_its_text()
    {
        var notices = Read("THIRD-PARTY-NOTICES.md");
        var project = Read("src/Maus.App/Maus.App.csproj");
        var table = notices[..notices.IndexOf("**Fichiers de Microsoft", StringComparison.Ordinal)];
        var rows = Row().Matches(table);
        var licenses = rows.Select(m => m.Groups["license"].Value).ToHashSet(StringComparer.Ordinal);

        // Toutes les lignes sont lues, moins l'en-tête et son trait.
        Assert.Equal(table.Split('\n').Count(line => line.StartsWith('|')) - 2, rows.Count);
        Assert.Contains(@"Link=""licenses\THIRD-PARTY-NOTICES.md""", project, StringComparison.Ordinal);
        Assert.Contains("Apache-2.0", licenses);
        foreach (var license in licenses)
        {
            switch (license)
            {
                // Texte complet dans les notices elles-mêmes.
                case "MIT":
                    Assert.Contains("Permission is hereby granted, free of charge", notices, StringComparison.Ordinal);
                    break;
                // Les notices donnent l'adresse du texte officiel.
                case "MPL-2.0":
                    Assert.Contains("https://mozilla.org/MPL/2.0/", notices, StringComparison.Ordinal);
                    break;
                default:
                    Assert.Contains($"`licenses/{license}.txt`", notices, StringComparison.Ordinal);
                    Assert.Contains($@"Include=""..\..\licenses\{license}.txt"" Link=""licenses\{license}.txt""", project, StringComparison.Ordinal);
                    Assert.NotEmpty(Read($"licenses/{license}.txt"));
                    break;
            }
        }
    }

    [Fact]
    public void The_apache_text_is_complete()
    {
        var text = Read("licenses/Apache-2.0.txt");

        Assert.Contains("TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION", text, StringComparison.Ordinal);
        Assert.Contains("END OF TERMS AND CONDITIONS", text, StringComparison.Ordinal);
    }

    /// <summary>Troisième colonne d'une ligne du tableau, jusqu'à la première précision (« MIT, sauf… », « MIT (Copyright… »).</summary>
    [GeneratedRegex(@"^\|[^|\r\n]+\|[^|\r\n]+\| (?<license>[A-Za-z]+(?:-[\d.]+)?)[ ,][^|\r\n]*\| https", RegexOptions.Multiline)]
    private static partial Regex Row();
}
