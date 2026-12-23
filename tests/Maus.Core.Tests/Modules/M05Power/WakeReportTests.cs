using Maus.Core.Modules.M05Power;
using Maus.Core.Platform;
using Xunit;

namespace Maus.Core.Tests.Modules.M05Power;

public sealed class WakeReportTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Wakes_devices_and_tasks_are_listed_as_windows_writes_them_without_interpreting_the_numeric_type()
    {
        var logs = new FakeEventLogs()
            .Add("System", WakeReport.Provider, 1, new DateTime(2026, 10, 26, 3, 12, 0),
                new Dictionary<string, string> { ["WakeTime"] = "2026-10-26T03:11:58.0000000Z", ["WakeSourceType"] = "5", ["WakeSourceText"] = "", ["WakeTimerOwner"] = @"\Device\HarddiskVolume3\Windows\System32\svchost.exe" })
            .Add("System", WakeReport.Provider, 1, new DateTime(2026, 10, 25, 22, 0, 0),
                new Dictionary<string, string> { ["WakeTime"] = "2026-10-25T21:01:40Z", ["WakeSourceType"] = "1", ["WakeSourceText"] = "Souris HID" })
            .Add("System", WakeReport.Provider, 1, new DateTime(2026, 10, 24, 9, 0, 0),
                new Dictionary<string, string> { ["WakeSourceType"] = "1", ["WakeSourceText"] = "" });
        var settingsWake = new CimRow(new Dictionary<string, object?> { ["WakeToRun"] = true });
        var settingsNoWake = new CimRow(new Dictionary<string, object?> { ["WakeToRun"] = false });
        var cim = new FakeCim()
            .Answer(WakeReport.TasksQuery, CimScopes.TaskScheduler,
                new Dictionary<string, object?> { ["TaskName"] = "Reboot", ["TaskPath"] = @"\Microsoft\Windows\UpdateOrchestrator\", ["State"] = 3L, ["Settings"] = settingsWake },
                new Dictionary<string, object?> { ["TaskName"] = "Coupé", ["TaskPath"] = @"\", ["State"] = 1L, ["Settings"] = settingsWake },
                new Dictionary<string, object?> { ["TaskName"] = "Normale", ["TaskPath"] = @"\", ["State"] = 3L, ["Settings"] = settingsNoWake });

        // Noms relevés le 23/12/2026 : Windows numérote ceux qui se ressemblent, et « (1.0) » fait partie du nom.
        string[] devices = ["Souris HID (002)", "Routeur racine USB4 (1.0) (001)", "Souris HID (001)", "Realtek Gaming 2.5GbE Family Controller"];

        var finding = WakeReport.Detect(TestContext.Create(cim: cim, eventLogs: logs, now: Now), devices, "Démarrage et veille");

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Equal("3 réveil(s) ces 30 derniers jours", finding.Current);
        Assert.Contains(@"(minuteur de \Device\HarddiskVolume3\Windows\System32\svchost.exe)", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("(Souris HID)", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("(cause non précisée par Windows)", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("Appareils autorisés à réveiller le PC : Realtek Gaming 2.5GbE Family Controller, Routeur racine USB4 (1.0), Souris HID.", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains(@"réveiller le PC : Microsoft\Windows\UpdateOrchestrator\Reboot.", finding.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Unreadable_sources_are_said_so_and_a_protected_log_asks_for_administrator()
    {
        var cim = new FakeCim().Throw(WakeReport.TasksQuery, new DataSourceUnavailableException("absent"), CimScopes.TaskScheduler);

        var limited = WakeReport.Detect(TestContext.Create(cim: cim, now: Now), null, "c");
        var denied = WakeReport.Detect(TestContext.Create(eventLogs: new FakeEventLogs().Deny("System"), now: Now), [], "c");

        Assert.Equal("0 réveil(s) ces 30 derniers jours", limited.Current);
        Assert.Contains("Liste des appareils autorisés à réveiller le PC : illisible.", limited.Explanation, StringComparison.Ordinal);
        Assert.Contains("Liste des tâches planifiées : illisible.", limited.Explanation, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Unknown, denied.Status);
    }

    /// <summary>En veille moderne, Windows note les réveils autrement : MAUS dit qu'il ne les compte pas, au lieu de « 0 ».</summary>
    [Fact]
    public void In_modern_standby_wakes_are_said_not_counted_instead_of_zero()
    {
        var none = WakeReport.Detect(TestContext.Create(now: Now), ["Souris HID"], "c", modernStandby: true);
        var one = WakeReport.Detect(
            TestContext.Create(now: Now, eventLogs: new FakeEventLogs { Oldest = new DateTime(2026, 10, 17) }.Add("System", WakeReport.Provider, 1, new DateTime(2026, 10, 26, 3, 12, 0), new Dictionary<string, string> { ["WakeSourceText"] = "Souris HID" })), [], "c", modernStandby: true);

        Assert.Equal(FindingStatus.Info, none.Status);
        Assert.Equal("non comptés en veille moderne", none.Current);
        Assert.Contains("MAUS ne compte pas ces réveils-là", none.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("Windows note chaque sortie de veille", none.Explanation, StringComparison.Ordinal);
        Assert.Contains("Appareils autorisés à réveiller le PC : Souris HID.", none.Explanation, StringComparison.Ordinal);

        Assert.Equal("1 réveil(s) ces 30 derniers jours", one.Current);
        Assert.Contains("MAUS ne compte pas ces réveils-là", one.Explanation, StringComparison.Ordinal);
        Assert.Contains("Le nombre affiché compte seulement les réveils que Windows note de la même façon que sur un PC sans veille moderne.", one.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("Le nombre affiché", none.Explanation, StringComparison.Ordinal);

        // Un nombre ne vaut que pour les jours gardés par le journal, en veille moderne aussi.
        Assert.Contains("que depuis le 17/10/2026", one.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Type de veille non lu : aucun réveil noté ne prouve rien, et un nombre trouvé reste donné.</summary>
    [Fact]
    public void When_the_kind_of_sleep_is_unknown_nothing_is_promised_about_wakes()
    {
        var none = WakeReport.Detect(TestContext.Create(now: Now), ["Souris HID"], "c", modernStandby: null);
        var one = WakeReport.Detect(
            TestContext.Create(now: Now, eventLogs: new FakeEventLogs().Add("System", WakeReport.Provider, 1, new DateTime(2026, 10, 26, 3, 12, 0), [])), [], "c", modernStandby: null);

        Assert.Equal((FindingStatus.Unknown, null), (none.Status, none.Current));
        Assert.Contains("Appareils autorisés à réveiller le PC : Souris HID.", none.Explanation, StringComparison.Ordinal);
        Assert.Equal((FindingStatus.Info, "1 réveil(s) ces 30 derniers jours"), (one.Status, one.Current));
        Assert.All(new[] { none, one }, f => Assert.StartsWith("MAUS n'a pas pu lire le type de veille de ce PC.", f.Explanation, StringComparison.Ordinal));
        Assert.All(new[] { none, one }, f => Assert.DoesNotContain("Windows note chaque sortie de veille", f.Explanation, StringComparison.Ordinal));
    }

    /// <summary>« 0 réveil » ne vaut que pour les jours que le journal garde encore.</summary>
    [Fact]
    public void A_log_shorter_than_thirty_days_is_said()
    {
        Finding From(DateTime oldest) => WakeReport.Detect(TestContext.Create(now: Now, eventLogs: new FakeEventLogs { Oldest = oldest }), [], "c");

        var recent = From(new DateTime(2026, 10, 17));
        var complete = From(new DateTime(2026, 9, 1));

        Assert.Equal((FindingStatus.Info, "0 réveil(s) ces 30 derniers jours"), (recent.Status, recent.Current));
        Assert.EndsWith("que depuis le 17/10/2026 : rien ne peut en être dit pour les jours d'avant.", recent.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("que depuis le", complete.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_rights_the_task_list_is_said_partial_and_never_empty_for_sure()
    {
        var settingsWake = new CimRow(new Dictionary<string, object?> { ["WakeToRun"] = true });
        var empty = new FakeCim().Answer(WakeReport.TasksQuery, CimScopes.TaskScheduler);
        var one = new FakeCim().Answer(WakeReport.TasksQuery, CimScopes.TaskScheduler,
            new Dictionary<string, object?> { ["TaskName"] = "Sauvegarde", ["TaskPath"] = @"\", ["State"] = 3L, ["Settings"] = settingsWake });
        var none = new FakeCim().Answer(WakeReport.TasksQuery, CimScopes.TaskScheduler,
            new Dictionary<string, object?> { ["TaskName"] = "Normale", ["TaskPath"] = @"\", ["State"] = 3L, ["Settings"] = new CimRow(new Dictionary<string, object?> { ["WakeToRun"] = false }) });

        var limitedEmpty = WakeReport.Detect(TestContext.Create(cim: empty, elevated: false, now: Now), [], "c");
        var limitedOne = WakeReport.Detect(TestContext.Create(cim: one, elevated: false, now: Now), [], "c");
        var elevatedEmpty = WakeReport.Detect(TestContext.Create(cim: empty, now: Now), [], "c");
        var elevatedNone = WakeReport.Detect(TestContext.Create(cim: none, now: Now), [], "c");

        Assert.Contains("liste partielle sans droits administrateur", limitedEmpty.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("Aucune tâche planifiée", limitedEmpty.Explanation, StringComparison.Ordinal);
        Assert.Contains("(liste partielle sans droits administrateur) : Sauvegarde.", limitedOne.Explanation, StringComparison.Ordinal);
        Assert.Contains("Aucune tâche planifiée active n'est réglée pour réveiller le PC.", elevatedNone.Explanation, StringComparison.Ordinal);
        Assert.Contains("Aucun appareil n'est autorisé à réveiller le PC.", elevatedNone.Explanation, StringComparison.Ordinal);

        // Windows a toujours des tâches : avec les droits, une réponse vide n'est pas « aucune ».
        Assert.Contains("Liste des tâches planifiées : illisible.", elevatedEmpty.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("Aucune tâche planifiée", elevatedEmpty.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Windows_gives_the_list_of_this_pc_without_administrator_rights()
    {
        var devices = new Win32PowerPlatform().GetWakeArmedDevices();

        Assert.NotNull(devices);
        Assert.DoesNotContain(devices, name => string.IsNullOrWhiteSpace(name) || name.Contains('\0', StringComparison.Ordinal));
    }
}
