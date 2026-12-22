using Maus.Core.Reporting;

namespace Maus.Core.Tests.Reporting;

public class OptimizationMythsTests
{
    [Fact]
    public void Every_myth_cites_a_microsoft_page()
    {
        Assert.NotEmpty(OptimizationMyths.All);
        Assert.All(OptimizationMyths.All, myth =>
        {
            Assert.Equal("https", myth.Source.Scheme);
            Assert.True(myth.Source.Host.EndsWith("microsoft.com", StringComparison.Ordinal), myth.Source.Host);
            Assert.False(string.IsNullOrWhiteSpace(myth.Truth));
        });
    }

    /// <summary>La page citée parle du registre, jamais des nettoyeurs : le texte ne lui fait dire que cela.</summary>
    [Fact]
    public void The_registry_myth_says_only_what_its_page_says()
    {
        var myth = Assert.Single(OptimizationMyths.All, m => m.Claim.Contains("registre", StringComparison.Ordinal));

        Assert.Equal("https://learn.microsoft.com/en-us/troubleshoot/windows-server/performance/windows-registry-advanced-users", myth.Source.AbsoluteUri);
        Assert.Contains("recommande de passer par les réglages de Windows", myth.Truth, StringComparison.Ordinal);
        Assert.DoesNotContain("outil", myth.Truth, StringComparison.Ordinal);
        Assert.DoesNotContain("nettoyeur", myth.Truth, StringComparison.Ordinal);
    }
}
