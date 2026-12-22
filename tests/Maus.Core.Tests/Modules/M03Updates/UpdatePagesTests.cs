using Maus.Core.Modules.M03Updates;

namespace Maus.Core.Tests.Modules.M03Updates;

/// <summary>Pages de Microsoft sur une mise à jour : une adresse faite des seuls chiffres du numéro KB, et rien d'autre.</summary>
public sealed class UpdatePagesTests
{
    [Fact]
    public void A_kb_number_gives_the_page_of_microsoft_once()
    {
        var pages = UpdatePages.In("2026-10 Correctif de sécurité (KB5127648), puis KB5135566 et de nouveau kb5127648");

        Assert.Equal([new UpdatePage("KB5127648", new Uri("https://support.microsoft.com/help/5127648")), new UpdatePage("KB5135566", new Uri("https://support.microsoft.com/help/5135566"))], pages);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Pilote d'essai 10.1.16.7")]
    [InlineData("5127648 Ko")]
    [InlineData("KB")]
    [InlineData("KB 5127648")]
    [InlineData("KB1234")]
    [InlineData("KB512764812345")]
    [InlineData("KB5127648x")]
    [InlineData("KB5127648é")]
    [InlineData("XKB5127648")]
    [InlineData("KB\u0665\u0661\u0662\u0667\u0666\u0664\u0668")]
    public void Anything_else_gives_no_page(string? text) => Assert.Empty(UpdatePages.In(text));

    [Fact]
    public void What_follows_the_digits_never_enters_the_address()
    {
        var page = Assert.Single(UpdatePages.In("KB5127648/../autre?x=1#y"));

        Assert.Equal("https://support.microsoft.com/help/5127648", page.Address.AbsoluteUri);
    }

    /// <summary>Numéros repris à chaque livraison, sans page chez Microsoft : un bouton ouvrirait une erreur.</summary>
    [Theory]
    [InlineData("Mise à jour de la veille de sécurité (KB2267602)")]
    [InlineData("Outil de suppression de logiciels malveillants (KB890831)")]
    [InlineData("Plateforme de Microsoft Defender (KB4052623)")]
    public void A_routine_number_without_a_page_gives_none(string title) => Assert.Empty(UpdatePages.In(title));

    [Fact]
    public void Only_a_finding_about_updates_gives_pages()
    {
        static Finding About(string id) => new() { Id = id, Title = "Essai", Category = "Essai", Status = FindingStatus.Info, Current = "KB5127648 installé", Explanation = "Essai" };

        Assert.Single(UpdatePages.For(About("M03.last-install")));
        Assert.Single(UpdatePages.For(About("M02.recent-events")));
        Assert.Empty(UpdatePages.For(About("M04.web-search")));
        Assert.Empty(UpdatePages.For(null));
    }

    [Theory]
    [InlineData("26300.10248", "https://learn.microsoft.com/windows/release-health/status-windows-11-26h2")]
    [InlineData("22631.1", "https://learn.microsoft.com/windows/release-health/status-windows-11-23h2")]
    [InlineData("22000.1", "https://learn.microsoft.com/windows/release-health/")]
    [InlineData("99999.1", "https://learn.microsoft.com/windows/release-health/")]
    [InlineData("0.0", "https://learn.microsoft.com/windows/release-health/")]
    [InlineData("illisible", "https://learn.microsoft.com/windows/release-health/")]
    [InlineData(null, "https://learn.microsoft.com/windows/release-health/")]
    public void Known_issues_open_on_the_version_of_this_pc_or_on_the_list_of_versions(string? build, string expected) =>
        Assert.Equal(expected, UpdatePages.KnownIssues(build)!.AbsoluteUri);

    /// <summary>La page d'une version porte son nom : une ligne recopiée sans changer l'adresse se voit ici.</summary>
    [Fact]
    public void Each_page_of_the_catalog_is_the_one_of_its_version() =>
        Assert.All(WindowsLifecycleCatalog.LoadEmbedded().Releases.Where(r => r.KnownIssues is not null), r =>
            Assert.Equal("https://learn.microsoft.com/windows/release-health/status-windows-11-" + r.Version.ToLowerInvariant(), r.KnownIssues!.AbsoluteUri));

    /// <summary>
    /// Une version ajoutée au catalogue vient avec sa page : la plus récente, et la plus récente proposée aux PC existants. Sinon, ajouter
    /// « knownIssues » (docs/entretien.md, « Une nouvelle version de Windows 11 »).
    /// </summary>
    [Fact]
    public void The_newest_versions_of_the_catalog_have_their_page()
    {
        var releases = WindowsLifecycleCatalog.LoadEmbedded().Releases;

        Assert.NotNull(releases.MaxBy(r => r.Build)!.KnownIssues);
        Assert.NotNull(releases.Where(r => !r.NewDevicesOnly).MaxBy(r => r.Build)!.KnownIssues);
    }
}
