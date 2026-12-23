using Maus.Core.Follow;
using Maus.Core.Modules.M02Repair;
using Maus.Core.Platform;
using Maus.Core.Preferences;

namespace Maus.Core.Tests.Follow;

/// <summary>Le dernier écran bleu ou arrêt brutal : ce que MAUS en dit, et quand il le dit à son ouverture.</summary>
public class LastCrashTests
{
    private const string SystemLog = "System";

    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.FromHours(1));

    private static DateTime DaysAgo(double days) => Now.LocalDateTime.AddDays(-days);

    private static FakeEventLogs Kernel(FakeEventLogs logs, DateTime when, string bugcheck = "0", string powerButton = "0") =>
        logs.Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, when, new Dictionary<string, string> { ["BugcheckCode"] = bugcheck, ["PowerButtonTimestamp"] = powerButton });

    private static LastCrash BlueScreen(long? code) => new(DaysAgo(1), CrashTimelineKind.BlueScreen, code);

    private sealed class FailingProvider(IEventLogReader inner, string provider) : IEventLogReader
    {
        public IReadOnlyList<EventRecordInfo> Query(string logName, string? asked, IReadOnlyCollection<int> eventIds, DateTime since, int maxEvents = 200, bool includeMessage = false) =>
            asked == provider
                ? throw new DataSourceUnavailableException("Journal illisible")
                : inner.Query(logName, asked, eventIds, since, maxEvents, includeMessage);
    }

    // ----- Lecture -----

    [Fact]
    public void Nothing_noted_gives_nothing() => Assert.Null(LastCrash.Read(new FakeEventLogs(), Now));

    [Fact]
    public void The_latest_crash_is_kept_with_its_stop_code()
    {
        var logs = Kernel(Kernel(new FakeEventLogs(), DaysAgo(9)), DaysAgo(2), "26");

        var last = LastCrash.Read(logs, Now);

        Assert.Equal(new LastCrash(DaysAgo(2), CrashTimelineKind.BlueScreen, 0x1A), last);
        Assert.Equal("Code d'arrêt 0x0000001A (MEMORY_MANAGEMENT)", last!.CodeText);
        Assert.StartsWith("Windows l'a noté le 31/10/2026", last.WhenText, StringComparison.Ordinal);
    }

    [Fact]
    public void A_restart_asked_by_someone_is_not_a_crash()
    {
        var logs = new FakeEventLogs().Add(SystemLog, "User32", 1074, DaysAgo(1), new Dictionary<string, string> { ["param1"] = "Explorer.EXE" });

        Assert.Null(LastCrash.Read(logs, Now));
    }

    [Fact]
    public void An_unreadable_log_says_nothing()
    {
        Assert.Null(LastCrash.Read(Kernel(new FakeEventLogs(), DaysAgo(1), "26").Deny(SystemLog), Now));
    }

    /// <summary>Sans le rapport d'erreurs, un écran bleu pourrait passer pour une coupure : la lecture entière compte, ou rien.</summary>
    [Theory]
    [InlineData(WindowsHealthModule.KernelPowerProvider)]
    [InlineData(WindowsHealthModule.WerProvider)]
    [InlineData(CrashTimelineReader.ShutdownProvider)]
    public void A_half_read_log_says_nothing(string provider)
    {
        var logs = Kernel(new FakeEventLogs(), DaysAgo(1));

        Assert.NotNull(LastCrash.Read(logs, Now));
        Assert.Null(LastCrash.Read(new FailingProvider(logs, provider), Now));
    }

    [Fact]
    public void A_crash_dated_in_the_future_is_left_out()
    {
        var logs = Kernel(Kernel(new FakeEventLogs(), DaysAgo(-3), "26"), DaysAgo(4), "239");

        Assert.Equal(0xEF, LastCrash.Read(logs, Now)?.StopCode);
    }

    // ----- Familles -----

    [Theory]
    [InlineData(0x1A, CrashFamily.Memory, CrashTool.MemoryTest)]
    [InlineData(0xD1, CrashFamily.Driver, CrashTool.Drivers)]
    [InlineData(0x116, CrashFamily.Graphics, CrashTool.Drivers)]
    [InlineData(0x7A, CrashFamily.Disk, CrashTool.DiskHealth)]
    [InlineData(0xEF, CrashFamily.WindowsFiles, CrashTool.RepairWindows)]
    [InlineData(0x124, CrashFamily.Hardware, CrashTool.Temperatures)]
    [InlineData(0x1000007E, CrashFamily.Driver, CrashTool.Drivers)]
    [InlineData(0x10E, CrashFamily.Graphics, CrashTool.Drivers)]
    [InlineData(0x1C8, CrashFamily.PowerButton, CrashTool.CrashTimeline)]
    public void Each_family_leads_to_its_tool(long code, CrashFamily family, CrashTool tool)
    {
        var crash = BlueScreen(code);

        Assert.Equal(family, crash.Family);
        Assert.Equal(tool, crash.Tool);
    }

    /// <summary>Un code ajouté à la liste des codes connus doit recevoir une famille, et aucune famille n'est donnée à un code que MAUS ne nomme pas.</summary>
    [Fact]
    public void Every_code_with_a_name_has_a_family_and_no_other()
    {
        var codes = Enumerable.Range(0, 0x1000).Select(i => (long)i).ToList();
        var known = codes.Concat(codes.Select(c => c + 0x10000000)).Where(c => HealthParsers.BugcheckName(c) is not null).ToList();

        Assert.True(known.Count >= 35);
        Assert.Equal(known, codes.Concat(codes.Select(c => c + 0x10000000)).Where(c => BlueScreen(c).Family != CrashFamily.Unknown));
    }

    [Fact]
    public void An_unknown_code_is_said_unknown_and_nothing_is_guessed()
    {
        var crash = BlueScreen(0xBEEF);

        Assert.Equal(CrashFamily.Unknown, crash.Family);
        Assert.Null(crash.OtherFamily);
        Assert.Equal("Code d'arrêt 0x0000BEEF", crash.CodeText);
        Assert.Equal("MAUS ne connaît pas ce code : il ne devine pas la cause.", crash.Cause);
        Assert.Equal(CrashTool.CrashTimeline, crash.Tool);
    }

    [Theory]
    [InlineData(1001)]
    [InlineData(1006)]
    public void A_blue_screen_without_its_code_stays_a_blue_screen(int trace)
    {
        var logs = Kernel(new FakeEventLogs(), DaysAgo(1)).Add(SystemLog, WindowsHealthModule.WerProvider, trace, DaysAgo(1).AddMinutes(1), []);

        var crash = LastCrash.Read(logs, Now)!;

        Assert.Equal("Votre PC a eu un écran bleu", crash.Title);
        Assert.Equal("Code d'arrêt illisible", crash.CodeText);
        Assert.Contains("n'a pas pu être lu", crash.Cause, StringComparison.Ordinal);
    }

    [Fact]
    public void A_second_possible_cause_is_said_too()
    {
        Assert.Equal("Ce code oriente d'abord vers la mémoire vive. Un pilote peut aussi être en cause.", BlueScreen(0x50).Cause);
        Assert.Equal("Ce code oriente d'abord vers la carte graphique ou son pilote.", BlueScreen(0x116).Cause);
    }

    [Theory]
    [InlineData(0x0A, CrashFamily.Driver, CrashFamily.Hardware)]
    [InlineData(0x19, CrashFamily.Driver, CrashFamily.Memory)]
    [InlineData(0x7B, CrashFamily.Disk, CrashFamily.Driver)]
    [InlineData(0x9C, CrashFamily.Hardware, CrashFamily.Memory)]
    [InlineData(0x139, CrashFamily.Driver, CrashFamily.Hardware)]
    [InlineData(0x154, CrashFamily.Driver, CrashFamily.Memory)]
    [InlineData(0xEF, CrashFamily.WindowsFiles, CrashFamily.Disk)]
    public void Both_leads_follow_the_page_of_the_code(long code, CrashFamily first, CrashFamily other)
    {
        var crash = BlueScreen(code);

        Assert.Equal(first, crash.Family);
        Assert.Equal(other, crash.OtherFamily);
        Assert.Equal(2, crash.Cause.Split(" en cause").Length);
    }

    /// <summary>Le code que Windows réserve à l'appui long : la carte parle du bouton, que Windows l'ait aussi noté dans l'événement 41 ou non.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("134062300000000000")]
    public void The_stop_code_of_a_long_press_speaks_of_the_power_button(string powerButton)
    {
        var crash = LastCrash.Read(Kernel(new FakeEventLogs(), DaysAgo(1), "456", powerButton), Now)!;

        Assert.Equal("Votre PC a eu un écran bleu", crash.Title);
        Assert.Equal("Code d'arrêt 0x000001C8 (MANUALLY_INITIATED_POWER_BUTTON_HOLD)", crash.CodeText);
        Assert.StartsWith("Windows a noté que le bouton d'alimentation a servi, comme après un appui long.", crash.Cause, StringComparison.Ordinal);
        Assert.StartsWith("Si vous l'avez éteint exprès, il n'y a sans doute rien à réparer.", crash.FirstStep, StringComparison.Ordinal);
        Assert.Contains("bouton d'alimentation", HealthParsers.BugcheckHint(0x1C8), StringComparison.Ordinal);
    }

    /// <summary>0x7B : la page de Microsoft conseille de défaire un réglage du BIOS changé depuis peu ; l'audit et la carte le disent, après la sauvegarde.</summary>
    [Fact]
    public void An_unreachable_startup_disk_asks_to_put_a_changed_bios_setting_back()
    {
        var crash = BlueScreen(0x7B);

        Assert.Contains("un réglage du BIOS changé depuis peu (remettez alors l'ancien)", HealthParsers.BugcheckHint(0x7B), StringComparison.Ordinal);
        Assert.StartsWith("Sauvegardez d'abord vos fichiers importants", crash.FirstStep, StringComparison.Ordinal);
        Assert.Contains("un réglage du BIOS depuis peu, remettez l'ancien", crash.FirstStep, StringComparison.Ordinal);
        Assert.Equal(CrashTool.DiskHealth, crash.Tool);
        Assert.DoesNotContain("BIOS", BlueScreen(0x7A).FirstStep, StringComparison.Ordinal);
    }

    /// <summary>L'audit et la carte parlent du même écran bleu : ce que l'un met en cause, l'autre ne le tait pas, et le pilote vient en premier dans les deux ou dans aucun.</summary>
    [Fact]
    public void The_audit_and_the_card_give_the_same_leads()
    {
        var known = Enumerable.Range(0, 0x1000).Select(i => (long)i).Where(c => HealthParsers.BugcheckName(c) is not null).ToList();

        Assert.All(known, code =>
        {
            var hint = HealthParsers.BugcheckHint(code)!;
            var cause = BlueScreen(code).Cause;
            if (hint.Contains("mémoire vive", StringComparison.Ordinal))
            {
                Assert.True(cause.Contains("mémoire vive", StringComparison.Ordinal) || cause.Contains("composant", StringComparison.Ordinal), $"0x{code:X} : {hint} / {cause}");
            }

            if (hint.StartsWith("un pilote", StringComparison.Ordinal) || hint.StartsWith("souvent un pilote", StringComparison.Ordinal))
            {
                Assert.Equal(CrashFamily.Driver, BlueScreen(code).Family);
            }
        });
        Assert.Contains("disque", HealthParsers.BugcheckHint(0xEF), StringComparison.Ordinal);
        Assert.Contains("disque", BlueScreen(0xEF).Cause, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0", CrashFamily.PowerOrHeat, "coupure de courant")]
    [InlineData("134062300000000000", CrashFamily.PowerButton, "bouton d'alimentation")]
    public void A_sudden_stop_without_a_blue_screen_has_no_code(string powerButton, CrashFamily family, string cause)
    {
        var crash = LastCrash.Read(Kernel(new FakeEventLogs(), DaysAgo(1), powerButton: powerButton), Now)!;

        Assert.Equal(family, crash.Family);
        Assert.Null(crash.CodeText);
        Assert.DoesNotContain("écran bleu", crash.Title, StringComparison.Ordinal);
        Assert.Contains(cause, crash.Cause, StringComparison.Ordinal);
        Assert.Contains("rien à réparer", crash.FirstStep, StringComparison.Ordinal);
    }

    // ----- À l'ouverture -----

    private static CrashNotice AtOpening(double daysAgo, DateTimeOffset? understood = null, bool firstOpening = false) =>
        CrashNotice.AtOpening(new LastCrash(DaysAgo(daysAgo), CrashTimelineKind.BlueScreen, 0x1A), understood, firstOpening, Now);

    [Fact]
    public void Without_a_crash_nothing_is_said()
    {
        Assert.Equal(new CrashNotice(null), CrashNotice.AtOpening(null, null, firstOpening: false, Now));
    }

    [Theory]
    [InlineData(0.1, true)]
    [InlineData(29.9, true)]
    [InlineData(30, false)]
    [InlineData(-1, false)]
    public void A_crash_is_shown_for_less_than_thirty_days(double daysAgo, bool shown)
    {
        var notice = AtOpening(daysAgo);

        Assert.Equal(shown, notice.ToShow is not null);
        Assert.Null(notice.ToNote);
    }

    [Fact]
    public void An_understood_crash_does_not_come_back_but_a_newer_one_does()
    {
        var understood = CrashNotice.DateOf(AtOpening(5).ToShow!);

        Assert.Null(AtOpening(5, understood).ToShow);
        Assert.Null(AtOpening(8, understood).ToShow);
        Assert.NotNull(AtOpening(4, understood).ToShow);
    }

    [Theory]
    [InlineData("0001-01-01T00:00:00+00:00")]
    [InlineData("2090-01-01T00:00:00+00:00")]
    public void An_impossible_understood_date_hides_nothing(string date)
    {
        Assert.NotNull(AtOpening(1, DateTimeOffset.Parse(date, System.Globalization.CultureInfo.InvariantCulture)).ToShow);
    }

    [Fact]
    public void The_very_first_opening_only_shows_a_crash_of_the_week()
    {
        Assert.NotNull(AtOpening(6.9, firstOpening: true).ToShow);

        var old = AtOpening(7, firstOpening: true);

        Assert.Null(old.ToShow);

        // Passé sous silence à la première ouverture, il ne revient pas à la deuxième.
        Assert.NotNull(old.ToNote);
        Assert.Null(AtOpening(7, old.ToNote).ToShow);
    }

    [Fact]
    public void The_understood_date_survives_the_preferences_file()
    {
        var directory = Directory.CreateTempSubdirectory("maus-plantage-").FullName;
        try
        {
            var at = CrashNotice.DateOf(new LastCrash(DaysAgo(2).AddTicks(1234567), CrashTimelineKind.BlueScreen));
            new FilePreferencesStore(directory, new UserDirectoryProtector()).Save(UserPreferences.Default with { LastCrashUnderstood = at });

            Assert.Equal(at, new FilePreferencesStore(directory, new UserDirectoryProtector()).Load().LastCrashUnderstood);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
