using Maus.Core.Platform;

namespace Maus.Core.Tests.Platform;

public class CimReaderExtensionsTests
{
    private const string Services = "SELECT Name FROM Win32_Service";

    /// <summary>Un Windows en état a toujours des services : aucune ligne veut dire « pas de réponse », pas « aucun service ».</summary>
    [Fact]
    public void An_empty_answer_to_a_question_that_always_has_one_is_a_silence()
    {
        var cim = new FakeCim().Answer(Services, new Dictionary<string, object?> { ["Name"] = "Dhcp" });

        Assert.Single(cim.QueryNeverEmpty(Services));
        Assert.False(Assert.Throws<DataSourceUnavailableException>(() => new FakeCim().QueryNeverEmpty(Services)).IsAbsent);
    }

    [Fact]
    public void A_refusal_stays_a_refusal()
    {
        var cim = new FakeCim().Throw(Services, new MausAccessDeniedException("refusé"));

        Assert.Throws<MausAccessDeniedException>(() => cim.QueryNeverEmpty(Services));
        Assert.Empty(cim.QueryOrEmpty(Services));
    }
}
