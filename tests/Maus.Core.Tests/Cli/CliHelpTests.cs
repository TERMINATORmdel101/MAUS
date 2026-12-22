using Maus.Cli;

namespace Maus.Core.Tests.Cli;

public class CliHelpTests
{
    /// <summary>Les trois rapports passent par le même masquage : l'aide dit sous eux ce qui est masqué, et ce qui peut rester.</summary>
    [Fact]
    public void The_help_says_what_is_masked_in_the_three_reports_and_what_can_remain()
    {
        using var output = new StringWriter();

        CliHelp.Write([], output);

        var lines = output.ToString().Split(Environment.NewLine).ToList();
        var first = lines.FindIndex(l => l.StartsWith("  sans option ", StringComparison.Ordinal));
        Assert.StartsWith("  --json ", lines[first + 1], StringComparison.Ordinal);
        Assert.StartsWith("  --html FICHIER ", lines[first + 2], StringComparison.Ordinal);
        Assert.All(lines.GetRange(first, 3), l => Assert.Equal(42, l.IndexOf("rapport", StringComparison.Ordinal)));
        Assert.Equal(new string(' ', 42) + "masqués dans ces trois rapports : noms du compte, du PC et du domaine, SID, e-mails, adresses MAC, numéros de série reconnus", lines[first + 3]);
        Assert.Equal(new string(' ', 42) + "un autre nom, un autre chemin ou une adresse IP peut rester : relisez avant de partager", lines[first + 4]);
    }
}
