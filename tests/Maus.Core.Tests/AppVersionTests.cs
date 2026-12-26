namespace Maus.Core.Tests;

public class AppVersionTests
{
    [Theory]
    [InlineData("0.3.2-alpha+f028b73", "0.3.2-alpha")]
    [InlineData("0.3.2-alpha", "0.3.2-alpha")]
    [InlineData(null, "0.0.0")]
    public void Commit_hash_is_removed(string? informational, string expected) =>
        Assert.Equal(expected, AppVersion.Clean(informational));

    [Theory]
    [InlineData("0.7.6+00155f56a8e6a877341d6e6ca9f7cc51b0afb4fe", "00155f5")]
    [InlineData("0.7.6", null)]
    [InlineData("0.7.6+abc", null)]
    [InlineData(null, null)]
    public void Commit_is_the_short_hash_after_the_plus(string? informational, string? expected) =>
        Assert.Equal(expected, AppVersion.CommitOf(informational));

    /// <summary>La copie d'essai d'une bêta est une bêta ; la version finale, au numéro plus grand, n'en est plus une.</summary>
    [Theory]
    [InlineData("0.8.9", false)]
    [InlineData("0.9.0", false)]
    [InlineData("1.0.0", true)]
    [InlineData("1.0.0-essai", true)]
    [InlineData("1.0.0.1", true)]
    [InlineData("1.0.1", true)]
    [InlineData("1.1.0", false)]
    [InlineData("2.0.0", false)]
    [InlineData("?", false)]
    public void The_beta_is_the_1_0_0_and_its_corrections(string version, bool beta) =>
        Assert.Equal(beta, AppVersion.IsBeta(version));
}
