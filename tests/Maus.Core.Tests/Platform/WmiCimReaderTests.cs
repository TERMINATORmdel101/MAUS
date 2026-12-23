using Maus.Core.Platform;

namespace Maus.Core.Tests.Platform;

/// <summary>Le vrai lecteur de Windows, en lecture seule : « absent » et « refusé par cette version » ne se confondent pas.</summary>
public class WmiCimReaderTests
{
    [Fact]
    public void An_unknown_class_or_namespace_is_absent()
    {
        var reader = new WmiCimReader();

        Assert.True(Assert.Throws<DataSourceUnavailableException>(() => reader.Query("SELECT Name FROM Maus_NoSuchClass")).IsAbsent);
        Assert.True(Assert.Throws<DataSourceUnavailableException>(() => reader.Query("SELECT Name FROM Win32_OperatingSystem", @"root\MausNoSuchNamespace")).IsAbsent);
    }

    /// <summary>Une faute dans un nom de colonne : la source existe, sa réponse manque. Un module dit « indéterminé », jamais « il n'y en a pas ».</summary>
    [Fact]
    public void An_unknown_column_is_unavailable_but_not_absent() =>
        Assert.False(Assert.Throws<DataSourceUnavailableException>(() => new WmiCimReader().Query("SELECT MausNoSuchColumn FROM Win32_OperatingSystem")).IsAbsent);

    [Fact]
    public void A_date_a_number_and_a_text_keep_their_type()
    {
        var row = Assert.Single(new WmiCimReader().Query("SELECT Version, OSType, LastBootUpTime FROM Win32_OperatingSystem"));

        Assert.StartsWith("10.", row.GetString("Version"), StringComparison.Ordinal);
        Assert.Equal(18, row.GetInt64("OSType")); // Windows NT
        Assert.NotNull(row.GetDay("LastBootUpTime"));
    }
}
