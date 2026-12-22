using System.Management;
using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Platform;

/// <summary>Windows donne la date du BIOS et celle d'un pilote à minuit, heure universelle : le jour affiché est le même partout.</summary>
public class CimDateTimeTests
{
    private const string Midnight = "20261116000000.000000+000";

    private static TimeZoneInfo Zone(int hours) => TimeZoneInfo.CreateCustomTimeZone("essai" + hours, TimeSpan.FromHours(hours), "essai", "essai");

    [Theory]
    [InlineData(-8)]
    [InlineData(-3)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(12)]
    public void A_date_without_a_time_keeps_its_day_in_every_time_zone(int hours)
    {
        var row = new CimRow([new("ReleaseDate", CimDateTime.Parse(Midnight, Zone(hours)))]);

        Assert.Equal(new DateTime(2026, 11, 16), row.GetDay("ReleaseDate"));
    }

    [Fact]
    public void A_real_time_stays_in_local_time()
    {
        var row = new CimRow([new("LastBootUpTime", CimDateTime.Parse(Midnight, Zone(-3)))]);

        Assert.Equal(new DateTime(2026, 11, 15, 21, 0, 0), row.GetDateTime("LastBootUpTime"));
    }

    [Theory]
    [InlineData("20261116083015.500000+060")]
    [InlineData("20260716083015.123456+120")]
    [InlineData("20260101000000.000000-180")]
    public void Local_time_is_the_one_of_the_Windows_converter(string text) =>
        Assert.Equal(ManagementDateTimeConverter.ToDateTime(text), CimDateTime.Parse(text, TimeZoneInfo.Local)!.Local);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026")]
    [InlineData("20261316000000.000000+000")]
    [InlineData("20261116******.******+***")]
    [InlineData("00000003000000.000000:000")]
    public void Another_text_is_not_a_date(string? text) => Assert.Null(CimDateTime.Parse(text, TimeZoneInfo.Utc));

    [Fact]
    public void Bios_and_graphics_driver_use_the_day()
    {
        var date = CimDateTime.Parse(Midnight, Zone(-3));
        var cim = new FakeCim().Answer(HardwareInventoryReader.BiosQuery, new Dictionary<string, object?> { ["ReleaseDate"] = date });

        Assert.Equal(new DateTime(2026, 11, 16), HardwareInventoryReader.ReadBoard(cim).BiosDate);
        Assert.Equal(new DateTime(2026, 11, 16), HardwareProfileBuilder.ToGpuInfo(new CimRow([new("DriverDate", date)])).DriverDate);
    }

    [Theory]
    [InlineData(-3, 15)]
    [InlineData(0, 16)]
    [InlineData(1, 16)]
    public void The_day_written_by_earlier_versions_is_known(int hours, int day) =>
        Assert.Equal(new DateTime(2026, 11, day), CimDateTime.FormerDay(new DateTime(2026, 11, 16), Zone(hours)));

    /// <summary>Fuseau en retard d'une heure l'hiver, à l'heure universelle l'été : le décalage est celui de la date, quel que soit le jour de l'audit.</summary>
    [Theory]
    [InlineData(12, 1, 11, 30)]
    [InlineData(7, 1, 7, 1)]
    public void The_day_of_earlier_versions_follows_the_season_of_the_date(int month, int day, int formerMonth, int formerDay)
    {
        var summer = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 4, 1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 10, 31));
        var zone = TimeZoneInfo.CreateCustomTimeZone("essai été", TimeSpan.FromHours(-1), "essai", "essai", "essai été", [summer]);

        Assert.Equal(new DateTime(2023, formerMonth, formerDay), CimDateTime.FormerDay(new DateTime(2023, month, day), zone));
    }
}
