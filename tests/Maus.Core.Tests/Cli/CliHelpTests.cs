using Maus.Cli;

namespace Maus.Core.Tests.Cli;

public class CliHelpTests
{
    /// <summary>Le rapport à l'écran passe par le même masquage que <c>--json</c> et <c>--html</c> : l'aide le dit pour les trois.</summary>
    [Theory]
    [InlineData("  sans option ")]
    [InlineData("  --json ")]
    [InlineData("  --html FICHIER ")]
    public void The_help_says_that_every_report_is_masked(string option)
    {
        using var output = new StringWriter();

        CliHelp.Write([], output);

        var line = Assert.Single(output.ToString().Split(Environment.NewLine), l => l.StartsWith(option, StringComparison.Ordinal));
        Assert.Contains("(noms, chemins et SID masqués", line, StringComparison.Ordinal);
        Assert.Equal(42, line.IndexOf("rapport", StringComparison.Ordinal));
    }
}
