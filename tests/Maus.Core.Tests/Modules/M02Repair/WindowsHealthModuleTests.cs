using Maus.Core.Modules.M02Repair;
using Maus.Core.Platform;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M02Repair;

public class WindowsHealthModuleTests
{
    private const string SystemLog = "System";
    private const long GiB = 1024L * 1024 * 1024;

    private static readonly DateTimeOffset Now = new(2026, 9, 24, 12, 0, 0, TimeSpan.FromHours(2));

    private static DateTime DaysAgo(double days) => Now.LocalDateTime.AddDays(-days);

    /// <summary>PC sain : WMI répond, volume propre, 100 Go libres, indice de fiabilité 9,2.</summary>
    private static FakeCim HealthyCim() => new FakeCim()
        .Answer(WindowsHealthModule.WmiProbeQuery, new Dictionary<string, object?> { ["Caption"] = "Microsoft Windows 11 Pro" })
        .Answer(WindowsHealthModule.VolumeQuery("C:"), new Dictionary<string, object?> { ["DriveLetter"] = "C:", ["DirtyBitSet"] = false })
        .Answer(
            WindowsHealthModule.ReliabilityQuery(Now),
            new Dictionary<string, object?> { ["SystemStabilityIndex"] = 4.1, ["TimeGenerated"] = DaysAgo(3) },
            new Dictionary<string, object?> { ["SystemStabilityIndex"] = 9.2, ["TimeGenerated"] = DaysAgo(0.1) });

    private static FakeFiles HealthyFiles() => new FakeFiles().SetDrive(@"C:\", 100 * GiB, 500 * GiB);

    private static Task<IReadOnlyList<Finding>> Detect(
        FakeEventLogs? logs = null,
        FakeRegistry? registry = null,
        FakeCim? cim = null,
        FakeFiles? files = null,
        bool elevated = true) =>
        new WindowsHealthModule(@"C:\Windows", new FakeImageHealth(ImageHealth.Healthy)).DetectAsync(
            TestContext.Create(registry, cim ?? HealthyCim(), elevated: elevated, now: Now, eventLogs: logs, files: files ?? HealthyFiles()),
            CancellationToken.None);

    private static Finding Get(IReadOnlyList<Finding> findings, string id) => findings.Single(f => f.Id == id);

    /// <summary>Contexte construit à la main, pour des lecteurs qui ne sont pas des faux partagés.</summary>
    private static Task<IReadOnlyList<Finding>> DetectWith(IEventLogReader logs, IFileSystemReader files) =>
        new WindowsHealthModule(@"C:\Windows", new FakeImageHealth(ImageHealth.Healthy)).DetectAsync(
            new AuditContext
            {
                Registry = new FakeRegistry(),
                Cim = HealthyCim(),
                Commands = new FakeCommands(),
                EventLogs = logs,
                Files = files,
                Windows = new WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 1000),
                Hardware = new Maus.Core.Hardware.HardwareProfile(),
                IsElevated = true,
                Now = Now,
            },
            CancellationToken.None);

    [Fact]
    public async Task Requested_restarts_and_updates_are_listed_without_any_personal_path()
    {
        var logs = new FakeEventLogs().Add("System", "User32", 1074, Now.LocalDateTime.AddDays(-2), new Dictionary<string, string> { ["param1"] = @"C:\Users\Paul\Outil\maj.exe (PC-DE-PAUL)" }, level: 4);
        var cim = HealthyCim().Answer(Maus.Core.Modules.M03Updates.WindowsUpdateModule.QfeQuery, new Dictionary<string, object?> { ["HotFixID"] = "KB5000001", ["InstalledOn"] = Now.LocalDateTime.AddDays(-3).ToString("M/d/yyyy", System.Globalization.CultureInfo.InvariantCulture) });

        var recent = Get(await Detect(logs, cim: cim), "M02.recent-events");

        Assert.Equal(FindingStatus.Info, recent.Status);
        Assert.Contains("arrêts ou redémarrages demandés : 1", recent.Current, StringComparison.Ordinal);
        Assert.Contains("maj.exe", recent.Explanation, StringComparison.Ordinal);
        Assert.Contains("KB5000001", recent.Explanation, StringComparison.Ordinal);
        Assert.Contains("comparez-la à cette liste", recent.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("Paul", recent.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Une liste de correctifs vide n'est pas « 0 correctif », et un correctif sans date lisible peut être récent.</summary>
    [Fact]
    public async Task Hotfixes_that_windows_does_not_give_or_date_are_never_counted_as_zero()
    {
        static Dictionary<string, object?> Fix(string id, string? date) => new() { ["HotFixID"] = id, ["InstalledOn"] = date };
        static async Task<Finding> Events(params Dictionary<string, object?>[] rows) =>
            Get(await Detect(cim: HealthyCim().Answer(Maus.Core.Modules.M03Updates.WindowsUpdateModule.QfeQuery, rows)), "M02.recent-events");
        static async Task<string?> Recent(params Dictionary<string, object?>[] rows) => (await Events(rows)).Current;

        Assert.EndsWith("correctifs : Windows n'en donne aucun", await Recent(), StringComparison.Ordinal);
        Assert.EndsWith("correctifs installés : 0, correctifs sans date lisible : 1", await Recent(Fix("KB1", "1/5/2026"), Fix("KB2", "le 3")), StringComparison.Ordinal);
        Assert.EndsWith("correctifs installés : 0", await Recent(Fix("KB1", "1/5/2026"), Fix("KB1", null)), StringComparison.Ordinal);

        // Un correctif récent bien daté ne cache pas celui dont la date ne se lit pas ; « Constaté » garde son texte.
        var day = DaysAgo(4).ToString("M/d/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var dated = await Events(Fix("KB1", day));
        var mixed = await Events(Fix("KB1", day), Fix("KB2", "le 3"));
        Assert.EndsWith("correctifs installés : 1", mixed.Current, StringComparison.Ordinal);
        Assert.Equal(dated.Current, mixed.Current);
        Assert.Contains("Correctifs dont la date manque ou ne se lit pas : 1. Ils peuvent être récents.", mixed.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("ne se lit pas", dated.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Recent_events_count_like_the_neighbouring_findings_and_never_show_zero_for_an_unreadable_log()
    {
        // Deux écrans bleus notés par Kernel-Power 41 (avec un code d'arrêt) : ce ne sont pas des arrêts brutaux.
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(1), new() { ["BugcheckCode"] = "292" })
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(6), new() { ["BugcheckCode"] = "80" });

        var findings = await Detect(logs);

        var recent = Get(findings, "M02.recent-events");
        Assert.Contains("écrans bleus : 2", recent.Current, StringComparison.Ordinal);

        // Ni arrêt demandé ni correctif : aucune liste à montrer, donc aucune liste citée.
        Assert.Equal("Si un souci a commencé à une date précise, notez-la : c'est la première question d'un dépanneur.", recent.Explanation);
        Assert.Contains("arrêts brutaux : 0", recent.Current, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M02.unexpected-shutdowns").Status);

        // Kernel-Power illisible seul : « illisibles », pas « 0 ».
        var unreadable = Get(await DetectWith(new FailingProvider(new FakeEventLogs(), WindowsHealthModule.KernelPowerProvider), HealthyFiles()), "M02.recent-events");
        Assert.Contains("écrans bleus : illisibles", unreadable.Current, StringComparison.Ordinal);
        Assert.Contains("arrêts brutaux : illisibles", unreadable.Current, StringComparison.Ordinal);
    }

    private static readonly string[] FromSystemLog =
        ["M02.whea-fatal", "M02.whea-corrected", "M02.bluescreens", "M02.unexpected-shutdowns", "M02.recent-events", "M02.memory-test", "M02.disk-errors", "M02.storage-resets"];

    private const string ShortLog = "Windows n'a de traces dans son journal Système que depuis le ";

    /// <summary>
    /// Journal plus court que la période demandée : l'explication le dit, et « rien trouvé » n'est plus en vert sous 7 jours. « Constaté »
    /// ne bouge jamais. Date inconnue : rien ne change.
    /// </summary>
    [Theory]
    [InlineData(null, 0, false)]
    [InlineData(120.0, 0, false)]
    [InlineData(45.0, 1, false)]
    [InlineData(8.0, 8, false)]
    [InlineData(3.0, 8, true)]
    public async Task A_system_log_shorter_than_the_period_is_said_and_never_green_under_a_week(double? ageInDays, int explained, bool information)
    {
        var usual = await Detect(new FakeEventLogs());

        var findings = await Detect(new FakeEventLogs { Oldest = ageInDays is { } age ? DaysAgo(age) : null });

        Assert.Equal(explained, findings.Count(f => f.Explanation!.Contains(ShortLog, StringComparison.Ordinal)));
        Assert.Equal(explained > 0, Get(findings, "M02.memory-test").Explanation!.Contains(ShortLog, StringComparison.Ordinal));
        foreach (var id in FromSystemLog)
        {
            var before = Get(usual, id);
            var after = Get(findings, id);
            Assert.Equal(before.Current, after.Current);
            Assert.Equal(information && before.Status == FindingStatus.Ok ? FindingStatus.Info : before.Status, after.Status);
        }

        // Ce qui ne vient pas du journal ne bouge pas.
        Assert.Equal(FindingStatus.Ok, Get(findings, "M02.volume-dirty").Status);
    }

    /// <summary>Un événement trouvé garde sa gravité, un test de mémoire trouvé vaut quel que soit l'âge du journal, un journal refusé reste « non lu ».</summary>
    [Fact]
    public async Task A_short_system_log_never_softens_what_was_found()
    {
        var logs = new FakeEventLogs { Oldest = DaysAgo(3) }
            .Add(SystemLog, WindowsHealthModule.DiskProvider, 7, DaysAgo(1))
            .Add(SystemLog, WindowsHealthModule.MemoryDiagnosticsProvider, 1201, DaysAgo(2));

        var findings = await Detect(logs);

        Assert.Equal(FindingStatus.Warning, Get(findings, "M02.disk-errors").Status);
        Assert.Contains(ShortLog, Get(findings, "M02.disk-errors").Explanation, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M02.memory-test").Status);
        Assert.DoesNotContain(ShortLog, Get(findings, "M02.memory-test").Explanation, StringComparison.Ordinal);

        var denied = await Detect(new FakeEventLogs { Oldest = DaysAgo(3) }.Deny(SystemLog));
        Assert.All(FromSystemLog, id => Assert.Equal(FindingStatus.Unknown, Get(denied, id).Status));
        Assert.DoesNotContain(denied, f => f.Explanation!.Contains(ShortLog, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Healthy_pc_has_no_warning()
    {
        var findings = await Detect();

        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Unknown);
        Assert.All(findings, f => Assert.StartsWith("M02.", f.Id, StringComparison.Ordinal));
        Assert.Equal(findings.Count, findings.Select(f => f.Id).Distinct().Count());
        Assert.Equal(FindingStatus.Ok, Get(findings, "M02.whea-fatal").Status);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M02.bluescreens").Status);
        Assert.Equal(FindingStatus.Info, Get(findings, "M02.memory-test").Status);
        Assert.Null(Get(findings, "M02.memory-test").Advice);
        Assert.Equal(FindingStatus.Info, Get(findings, "M02.minidumps").Status);
        Assert.Equal("aucun", Get(findings, "M02.minidumps").Current);

        var reliability = Get(findings, "M02.reliability-index");
        Assert.Equal(FindingStatus.Ok, reliability.Status);
        Assert.StartsWith("9,2 / 10", reliability.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fatal_and_corrected_whea_errors_point_to_hardware_modules()
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 18, DaysAgo(2))
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 19, DaysAgo(1))
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 19, DaysAgo(3))
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 47, DaysAgo(5))
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 19, DaysAgo(45));

        var findings = await Detect(logs);

        var fatal = Get(findings, "M02.whea-fatal");
        Assert.Equal(FindingStatus.Problem, fatal.Status);
        Assert.StartsWith("1 erreur en 30 jours", fatal.Current, StringComparison.Ordinal);
        Assert.Contains("Modules 10", fatal.Advice, StringComparison.Ordinal);
        Assert.Contains("15", fatal.Advice, StringComparison.Ordinal);

        var corrected = Get(findings, "M02.whea-corrected");
        Assert.Equal(FindingStatus.Warning, corrected.Status);
        Assert.Contains("3 erreurs", corrected.Current, StringComparison.Ordinal);
        Assert.Contains("ID 19 : 2", corrected.Current, StringComparison.Ordinal);
        Assert.Contains("ID 47 : 1", corrected.Current, StringComparison.Ordinal);
        Assert.StartsWith("3 erreurs matérielles corrigées en 30 jours", corrected.Advice, StringComparison.Ordinal);

        // Des erreurs matérielles suffisent à recommander le test de la mémoire.
        Assert.NotNull(Get(findings, "M02.memory-test").Advice);
    }

    [Fact]
    public async Task Whea_event_2_corrected_error_is_counted()
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 2, DaysAgo(1), level: 3)
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 2, DaysAgo(2), level: 3);

        var corrected = Get(await Detect(logs), "M02.whea-corrected");

        Assert.Equal(FindingStatus.Warning, corrected.Status);
        Assert.Contains("ID 2 : 2", corrected.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Isolated_corrected_error_is_information_unless_a_severe_crash_goes_with_it()
    {
        // Une seule erreur corrigée : « sans conséquence », comme le dit le texte, donc pas d'orange ni de points retirés.
        var single = new FakeEventLogs().Add(SystemLog, WindowsHealthModule.WheaProvider, 19, DaysAgo(1), level: 3);
        var isolated = Get(await Detect(single), "M02.whea-corrected");
        Assert.Equal(FindingStatus.Info, isolated.Status);
        Assert.Contains("rien à faire", isolated.Advice, StringComparison.Ordinal);

        // La même erreur avec un écran bleu : orange, comme avant.
        var withCrash = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 19, DaysAgo(1), level: 3)
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(2), new() { ["BugcheckCode"] = "292" });
        Assert.Equal(FindingStatus.Warning, Get(await Detect(withCrash), "M02.whea-corrected").Status);
    }

    [Fact]
    public async Task The_memory_test_is_advised_with_the_same_limit_as_the_corrected_errors()
    {
        FakeEventLogs Corrected(int count)
        {
            var logs = new FakeEventLogs();
            for (var i = 0; i < count; i++)
            {
                logs.Add(SystemLog, WindowsHealthModule.WheaProvider, 19, DaysAgo(1 + i), level: 3);
            }

            return logs;
        }

        // Une erreur isolée, dite « rien à faire » : l'autre carte ne demande rien non plus.
        var one = await Detect(Corrected(1));
        Assert.Contains("rien à faire", Get(one, "M02.whea-corrected").Advice, StringComparison.Ordinal);
        Assert.Null(Get(one, "M02.memory-test").Advice);

        Assert.NotNull(Get(await Detect(Corrected(2)), "M02.memory-test").Advice);

        // Écrans bleus illisibles : l'erreur seule est signalée, le test aussi.
        var unread = await DetectWith(new WithoutKernelPower(Corrected(1)), HealthyFiles());
        Assert.Equal(FindingStatus.Warning, Get(unread, "M02.whea-corrected").Status);
        Assert.NotNull(Get(unread, "M02.memory-test").Advice);
    }

    /// <summary>Journal dont seules les lignes de Kernel-Power sont refusées.</summary>
    private sealed class WithoutKernelPower(FakeEventLogs logs) : IEventLogReader
    {
        public IReadOnlyList<EventRecordInfo> Query(string logName, string? provider, IReadOnlyCollection<int> eventIds, DateTime since, int maxEvents = 200, bool includeMessage = false) =>
            provider == WindowsHealthModule.KernelPowerProvider
                ? throw new MausAccessDeniedException("refusé")
                : logs.Query(logName, provider, eventIds, since, maxEvents, includeMessage);

        public IReadOnlyList<EventRecordInfo> QueryLevels(string logName, IReadOnlyCollection<int> levels, DateTime since, int maxEvents = 200, bool includeMessage = false) =>
            logs.QueryLevels(logName, levels, since, maxEvents, includeMessage);
    }

    [Fact]
    public async Task Corrected_errors_of_the_pci_express_link_do_not_blame_overclocking()
    {
        var pci = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 17, DaysAgo(1), level: 3)
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 17, DaysAgo(2), level: 3);

        var corrected = Get(await Detect(pci), "M02.whea-corrected");

        Assert.Equal(FindingStatus.Warning, corrected.Status);
        Assert.Equal("2 erreurs en 30 jours (dernière le 23/09/2026) (ID 17 : 2)", corrected.Current);
        Assert.StartsWith("2 erreurs matérielles corrigées en 30 jours", corrected.Advice, StringComparison.Ordinal);
        Assert.Contains("PCI Express", corrected.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("XMP", corrected.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("sans gravité", corrected.Advice, StringComparison.Ordinal);

        // Une seule erreur du processeur dans le lot : le conseil habituel reste.
        var mixed = Get(await Detect(pci.Add(SystemLog, WindowsHealthModule.WheaProvider, 19, DaysAgo(3), level: 3)), "M02.whea-corrected");
        Assert.Contains("XMP/EXPO", mixed.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Severe_errors_of_the_pci_express_link_do_not_blame_overclocking()
    {
        var pci = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 16, DaysAgo(1))
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 16, DaysAgo(2));

        var fatal = Get(await Detect(pci), "M02.whea-fatal");

        Assert.Equal(FindingStatus.Problem, fatal.Status);
        Assert.Equal("2 erreurs en 30 jours (dernière le 23/09/2026)", fatal.Current);
        Assert.Contains("PCI Express", fatal.Advice, StringComparison.Ordinal);
        Assert.StartsWith("Sauvegardez", fatal.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("XMP", fatal.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("overclocking", fatal.Advice, StringComparison.Ordinal);

        // Une seule erreur grave du processeur dans le lot : le conseil habituel reste.
        var mixed = Get(await Detect(pci.Add(SystemLog, WindowsHealthModule.WheaProvider, 18, DaysAgo(3))), "M02.whea-fatal");
        Assert.Contains("XMP/EXPO", mixed.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public void Whea_lists_do_not_overlap_and_the_real_log_accepts_each_of_them()
    {
        Assert.Empty(WindowsHealthModule.WheaFatalIds.Intersect(WindowsHealthModule.WheaCorrectedIds));
        Assert.Empty(WindowsHealthModule.WheaPciIds.Intersect(WindowsHealthModule.WheaMemoryIds));
        Assert.Empty(WindowsHealthModule.WheaMemoryIds.Except([.. WindowsHealthModule.WheaFatalIds, .. WindowsHealthModule.WheaCorrectedIds]));

        // Le vrai journal refuse une requête de plus de 21 identifiants : une liste trop longue se lirait « illisible ».
        Assert.NotNull(WindowsHealthModule.QueryWhea(new Maus.Core.Platform.WindowsEventLogReader(), DateTime.Now.AddDays(-1), 1));
    }

    [Fact]
    public async Task Blue_screen_is_reported_once_even_with_both_traces()
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(4), new() { ["BugcheckCode"] = "59", ["PowerButtonTimestamp"] = "0" })
            .Add(SystemLog, WindowsHealthModule.WerProvider, 1001, DaysAgo(4), new()
            {
                ["param1"] = "0x0000003b (0x00000000c0000005, 0xfffff801bdc0684b, 0xfffff98e385f6be0, 0x0000000000000000)",
                ["param2"] = @"C:\WINDOWS\Minidump\091926-7531-01.dmp",
            });

        var findings = await Detect(logs);

        var blueScreens = Get(findings, "M02.bluescreens");
        Assert.Equal(FindingStatus.Warning, blueScreens.Status);
        Assert.Contains("1 écran bleu en 30 jours", blueScreens.Current, StringComparison.Ordinal);
        Assert.Contains("0x0000003B (SYSTEM_SERVICE_EXCEPTION)", blueScreens.Current, StringComparison.Ordinal);
        Assert.Contains("pilote", blueScreens.Advice, StringComparison.Ordinal);
        Assert.Contains("Module 9", blueScreens.Advice, StringComparison.Ordinal);
        Assert.Contains("0x0000003B (SYSTEM_SERVICE_EXCEPTION), paramètres 0xc0000005, 0xfffff801bdc0684b, 0xfffff98e385f6be0, 0x0", blueScreens.Explanation, StringComparison.Ordinal);
        Assert.Contains(WindowsHealthModule.BugcheckReference, blueScreens.Advice, StringComparison.Ordinal);
        Assert.Contains("WinDbg", blueScreens.Advice, StringComparison.Ordinal);

        // Kernel-Power 41 avec un code d'arrêt n'est pas compté comme une coupure.
        Assert.Equal(FindingStatus.Ok, Get(findings, "M02.unexpected-shutdowns").Status);
    }

    [Fact]
    public async Task Blue_screen_code_named_later_gives_a_lead_and_keeps_the_same_current_text()
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.WerProvider, 1001, DaysAgo(2), new() { ["param1"] = "0x0000007a (0x0000000000000001, 0xffffffffc000009c, 0x0000000000000000, 0xfffff80312345678)" });

        var blueScreens = Get(await Detect(logs), "M02.bluescreens");

        // « Constaté » sert à reconnaître les constats marqués « voulu » : le nom du code ne s'y ajoute pas.
        Assert.EndsWith("code 0x0000007A", blueScreens.Current, StringComparison.Ordinal);
        Assert.StartsWith("Piste pour le dernier code, KERNEL_DATA_INPAGE_ERROR : ", blueScreens.Advice, StringComparison.Ordinal);
        Assert.Contains("sauvegardez d'abord vos fichiers", blueScreens.Advice, StringComparison.Ordinal);
        Assert.Contains("0x0000007A (KERNEL_DATA_INPAGE_ERROR), paramètres", blueScreens.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Repeated_blue_screens_are_a_problem_and_dump_failures_are_explained()
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(1), new() { ["BugcheckCode"] = "292" })
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(6), new() { ["BugcheckCode"] = "292" })
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(9), new() { ["BugcheckCode"] = "80" })
            .Add(SystemLog, WindowsHealthModule.VolmgrProvider, 46, DaysAgo(1));

        var findings = await Detect(logs);

        var blueScreens = Get(findings, "M02.bluescreens");
        Assert.Equal(FindingStatus.Problem, blueScreens.Status);
        Assert.Equal(Severity.High, blueScreens.Severity);
        Assert.Contains("3 écrans bleus", blueScreens.Current, StringComparison.Ordinal);
        Assert.Contains("WHEA_UNCORRECTABLE_ERROR", blueScreens.Current, StringComparison.Ordinal);
        Assert.Contains("volmgr 46", blueScreens.Current, StringComparison.Ordinal);
        Assert.Contains("fichier d'échange", blueScreens.Advice, StringComparison.Ordinal);
        Assert.Contains("Module 15", blueScreens.Advice, StringComparison.Ordinal);
        Assert.NotNull(Get(findings, "M02.memory-test").Advice);

        // Sans WER, l'historique vient de Kernel-Power, sans paramètres, du plus récent au plus ancien.
        var history = blueScreens.Explanation[blueScreens.Explanation.IndexOf("Derniers écrans bleus", StringComparison.Ordinal)..];
        Assert.DoesNotContain("paramètres", history, StringComparison.Ordinal);
        Assert.True(history.IndexOf("WHEA_UNCORRECTABLE_ERROR", StringComparison.Ordinal) < history.IndexOf("PAGE_FAULT_IN_NONPAGED_AREA", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unexpected_shutdowns_distinguish_power_button_from_power_loss()
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(2), new() { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "134335132494732934" })
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(3), new() { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "0" })
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(4));

        var findings = await Detect(logs);

        var shutdowns = Get(findings, "M02.unexpected-shutdowns");
        Assert.Equal(FindingStatus.Warning, shutdowns.Status);
        Assert.Contains("3 arrêts brutaux", shutdowns.Current, StringComparison.Ordinal);
        Assert.Contains("1 arrêt forcé", shutdowns.Current, StringComparison.Ordinal);
        Assert.Contains("2 arrêts sans cause notée", shutdowns.Current, StringComparison.Ordinal);
        Assert.DoesNotContain("coupure", shutdowns.Current, StringComparison.Ordinal);
        Assert.Contains("ce peut être une coupure de courant", shutdowns.Explanation, StringComparison.Ordinal);
        Assert.Contains("l'overclocking, la mémoire et la surchauffe", shutdowns.Explanation, StringComparison.Ordinal);
        Assert.StartsWith("Un arrêt brutal peut faire perdre le travail en cours", Maus.Core.Simple.SimpleVerdict.WhyOf(shutdowns), StringComparison.Ordinal);
        Assert.StartsWith("Si le PC s'éteint seul", shutdowns.Advice, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M02.bluescreens").Status);
    }

    /// <summary>Tous les arrêts viennent du bouton : le texte et le conseil suivent cette cause, « Constaté » ne change pas.</summary>
    [Fact]
    public async Task Shutdowns_by_the_power_button_only_say_so()
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(2), new() { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "134335132494732934" })
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(3), new() { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "134335132494732000" });

        var shutdowns = Get(await Detect(logs), "M02.unexpected-shutdowns");

        Assert.Equal(FindingStatus.Warning, shutdowns.Status);
        Assert.Contains("2 arrêts forcés", shutdowns.Current, StringComparison.Ordinal);
        Assert.StartsWith("Le PC a été éteint de force, par un appui long", shutdowns.Explanation, StringComparison.Ordinal);
        Assert.StartsWith("Le PC a été éteint en gardant le bouton d'alimentation appuyé", Maus.Core.Simple.SimpleVerdict.WhyOf(shutdowns), StringComparison.Ordinal);
        Assert.StartsWith("Si le PC était figé : vérifiez les températures", shutdowns.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("multiprise", shutdowns.Advice, StringComparison.Ordinal);
    }

    /// <summary>Un seul arrêt forcé au bouton, et rien d'autre : simple information. Tout autre signe garde l'orange.</summary>
    [Theory]
    [InlineData(1, 0, "", FindingStatus.Info)]
    [InlineData(2, 0, "", FindingStatus.Warning)]
    [InlineData(1, 1, "", FindingStatus.Warning)]
    [InlineData(0, 1, "", FindingStatus.Warning)]
    [InlineData(1, 0, "écran bleu", FindingStatus.Warning)]
    [InlineData(1, 0, "erreur grave", FindingStatus.Warning)]
    [InlineData(1, 0, "volmgr 46", FindingStatus.Warning)]
    [InlineData(1, 0, "volmgr 161", FindingStatus.Warning)]
    public async Task One_forced_shutdown_alone_is_only_an_information(int forced, int cuts, string other, FindingStatus expected)
    {
        var logs = new FakeEventLogs();
        for (var i = 0; i < forced + cuts; i++)
        {
            logs.Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(i + 1), new() { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = i < forced ? "134335132494732934" : "0" });
        }

        if (other == "écran bleu")
        {
            logs.Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(9), new() { ["BugcheckCode"] = "278", ["PowerButtonTimestamp"] = "0" });
        }
        else if (other == "erreur grave")
        {
            logs.Add(SystemLog, WindowsHealthModule.WheaProvider, 18, DaysAgo(9));
        }
        else if (other.StartsWith("volmgr", StringComparison.Ordinal))
        {
            logs.Add(SystemLog, WindowsHealthModule.VolmgrProvider, other == "volmgr 46" ? 46 : 161, DaysAgo(1));
        }

        // Une simple information n'excuse pas un indice de fiabilité bas ; un constat orange, si.
        var cim = HealthyCim().Answer(WindowsHealthModule.ReliabilityQuery(Now), new Dictionary<string, object?> { ["SystemStabilityIndex"] = 2.0, ["TimeGenerated"] = DaysAgo(1) });
        var findings = await Detect(logs, cim: cim);
        var shutdowns = Get(findings, "M02.unexpected-shutdowns");

        Assert.Equal(expected, shutdowns.Status);
        Assert.StartsWith(forced + cuts == 1 ? "1 arrêt brutal en 30 jours" : "2 arrêts brutaux en 30 jours", shutdowns.Current, StringComparison.Ordinal);
        Assert.Equal(expected == FindingStatus.Info ? FindingStatus.Warning : FindingStatus.Info, Get(findings, "M02.reliability-index").Status);
    }

    /// <summary>
    /// Le même geste, que Windows note cette fois avec le code 0x1C8 : l'accueil dit « rien à réparer », l'audit n'en fait pas une panne et ne
    /// demande pas de tester la mémoire. Tout autre signe garde l'orange.
    /// </summary>
    [Theory]
    [InlineData("", FindingStatus.Info)]
    [InlineData("arrêt forcé", FindingStatus.Warning)]
    [InlineData("écran bleu", FindingStatus.Warning)]
    [InlineData("erreur grave", FindingStatus.Warning)]
    [InlineData("volmgr 46", FindingStatus.Warning)]
    [InlineData("erreur corrigée", FindingStatus.Warning)]
    public async Task A_stop_screen_from_the_power_button_alone_is_only_an_information(string other, FindingStatus expected)
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(1), new() { ["BugcheckCode"] = "456", ["PowerButtonTimestamp"] = "134335132494732934" });
        _ = other switch
        {
            "arrêt forcé" => logs.Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(9), new() { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "134335132494732000" }),
            "écran bleu" => logs.Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(9), new() { ["BugcheckCode"] = "278", ["PowerButtonTimestamp"] = "0" }),
            "erreur grave" => logs.Add(SystemLog, WindowsHealthModule.WheaProvider, 18, DaysAgo(9)),
            "volmgr 46" => logs.Add(SystemLog, WindowsHealthModule.VolmgrProvider, 46, DaysAgo(1)),
            "erreur corrigée" => logs.Add(SystemLog, WindowsHealthModule.WheaProvider, 19, DaysAgo(9), level: 3),
            _ => logs,
        };

        var cim = HealthyCim().Answer(WindowsHealthModule.ReliabilityQuery(Now), new Dictionary<string, object?> { ["SystemStabilityIndex"] = 2.0, ["TimeGenerated"] = DaysAgo(1) });
        var findings = await Detect(logs, cim: cim);
        var screens = Get(findings, "M02.bluescreens");

        Assert.Equal(expected, screens.Status);
        Assert.Contains("0x000001C8", screens.Current, StringComparison.OrdinalIgnoreCase);
        var alone = expected == FindingStatus.Info;
        Assert.Equal(alone, screens.Explanation.StartsWith("Le PC a été éteint de force, par un appui long", StringComparison.Ordinal));
        Assert.Equal(alone, !screens.Advice!.Contains("WinDbg", StringComparison.Ordinal));
        Assert.Equal(alone, Get(findings, "M02.memory-test").Advice is null);
        Assert.Equal(alone ? FindingStatus.Warning : FindingStatus.Info, Get(findings, "M02.reliability-index").Status);

        // La carte des erreurs corrigées ne dit pas « sans écran bleu : rien à faire » à côté de celle-ci.
        Assert.Equal(other == "erreur corrigée", Get(findings, "M02.whea-corrected").Status == FindingStatus.Warning);
    }

    /// <summary>Windows ne pouvait pas enregistrer un plantage et un arrêt n'a pas de cause : « aucun écran bleu » n'est pas prouvé.</summary>
    [Theory]
    [InlineData(46, "0", true)]
    [InlineData(161, "0", true)]
    [InlineData(46, "134335132494732934", false)]
    [InlineData(46, null, false)]
    [InlineData(null, "0", false)]
    public async Task An_unexplained_shutdown_without_crash_recording_is_not_called_healthy(int? volmgr, string? powerButton, bool doubtful)
    {
        var logs = new FakeEventLogs();
        if (volmgr is { } id)
        {
            logs.Add(SystemLog, WindowsHealthModule.VolmgrProvider, id, DaysAgo(2));
        }

        if (powerButton is not null)
        {
            logs.Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(2), new() { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = powerButton });
        }

        var screens = Get(await Detect(logs), "M02.bluescreens");

        Assert.Equal(doubtful ? FindingStatus.Info : FindingStatus.Ok, screens.Status);
        Assert.Equal("aucun en 30 jours", screens.Current);
        Assert.Equal(doubtful, screens.Explanation.Contains("sans laisser son code", StringComparison.Ordinal));
        Assert.Equal(doubtful, screens.Advice?.Contains("« Fichier d'échange » du Module 1", StringComparison.Ordinal) == true);
    }

    /// <summary>1000 : écran bleu dont le vidage est incomplet, avec le même code que 1001. Un plantage qui laisserait les deux ne compte qu'une fois.</summary>
    [Fact]
    public async Task A_blue_screen_with_an_incomplete_dump_is_counted_once()
    {
        static FakeEventLogs Wer(FakeEventLogs logs, int id, DateTime at) =>
            logs.Add(SystemLog, WindowsHealthModule.WerProvider, id, at, new() { ["param1"] = "0x0000003b (0x1, 0x2, 0x3, 0x4)" });

        var alone = Get(await Detect(Wer(new FakeEventLogs(), 1000, DaysAgo(2))), "M02.bluescreens");
        var twice = Get(await Detect(Wer(Wer(new FakeEventLogs(), 1000, DaysAgo(2)), 1001, DaysAgo(2).AddMinutes(1))), "M02.bluescreens");
        var two = Get(await Detect(Wer(Wer(new FakeEventLogs(), 1000, DaysAgo(2)), 1001, DaysAgo(5))), "M02.bluescreens");

        Assert.Equal(FindingStatus.Warning, alone.Status);
        Assert.StartsWith("1 écran bleu en 30 jours", alone.Current, StringComparison.Ordinal);
        Assert.Contains("0x0000003B (SYSTEM_SERVICE_EXCEPTION)", alone.Current, StringComparison.Ordinal);
        Assert.Equal(alone.Explanation, twice.Explanation.Replace(DaysAgo(2).AddMinutes(1).ToString("g", Maus.Core.Localization.Texts.Culture), DaysAgo(2).ToString("g", Maus.Core.Localization.Texts.Culture), StringComparison.Ordinal));
        Assert.StartsWith("1 écran bleu en 30 jours", twice.Current, StringComparison.Ordinal);
        Assert.StartsWith("2 écrans bleus en 30 jours", two.Current, StringComparison.Ordinal);
    }

    /// <summary>1006 : écran bleu dont Windows n'a rien enregistré, ni vidage ni code. Il compte, et sa date est donnée.</summary>
    [Fact]
    public async Task A_blue_screen_without_any_dump_is_counted_without_a_code()
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.WerProvider, 1006, DaysAgo(2))
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(2), new() { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "0" });

        var findings = await Detect(logs);
        var screens = Get(findings, "M02.bluescreens");

        Assert.Equal((FindingStatus.Warning, "1 écran bleu en 30 jours"), (screens.Status, screens.Current));
        Assert.Contains($"Écrans bleus notés par Windows sans leur code : {DaysAgo(2).ToString("g", Maus.Core.Localization.Texts.Culture)}.", screens.Explanation, StringComparison.Ordinal);
        Assert.Contains("laisse son code", screens.Advice, StringComparison.Ordinal);
        Assert.Contains("écrans bleus : 1, arrêts brutaux : 0", Get(findings, "M02.recent-events").Current, StringComparison.Ordinal);
        Assert.Equal((FindingStatus.Ok, "aucun en 30 jours"), (Get(findings, "M02.unexpected-shutdowns").Status, Get(findings, "M02.unexpected-shutdowns").Current));
    }

    /// <summary>L'événement 41 sans code d'un écran bleu noté par Windows n'est pas un arrêt brutal de plus ; un autre arrêt, même proche, en reste un.</summary>
    [Theory]
    [InlineData(1000, 1)]
    [InlineData(1001, 9)]
    [InlineData(1001, -1)]
    [InlineData(1006, 1)]
    public async Task A_crash_with_two_traces_is_not_also_a_sudden_shutdown(int trace, int minutes)
    {
        static FakeEventLogs Shutdown(FakeEventLogs logs, DateTime at) =>
            logs.Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, at, new() { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "0" });
        FakeEventLogs Crash() => Shutdown(new FakeEventLogs(), DaysAgo(5))
            .Add(SystemLog, WindowsHealthModule.WerProvider, trace, DaysAgo(5).AddMinutes(minutes), trace == 1006 ? [] : new() { ["param1"] = "0x0000003b (0x1, 0x2, 0x3, 0x4)" });

        var alone = await Detect(Crash());
        Assert.StartsWith("1 écran bleu en 30 jours", Get(alone, "M02.bluescreens").Current, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Ok, Get(alone, "M02.unexpected-shutdowns").Status);
        Assert.Null(Get(alone, "M02.unexpected-shutdowns").FormerCurrent);

        foreach (var other in new[] { DaysAgo(9), DaysAgo(5).AddMinutes(-9), DaysAgo(5).AddMinutes(9.5), DaysAgo(2) })
        {
            var findings = await Detect(Shutdown(Crash(), other));
            var shutdowns = Get(findings, "M02.unexpected-shutdowns");

            Assert.Equal((FindingStatus.Warning, "1 arrêt brutal en 30 jours : 1 arrêt sans cause notée"), (shutdowns.Status, shutdowns.Current));
            Assert.Contains("écrans bleus : 1, arrêts brutaux : 1", Get(findings, "M02.recent-events").Current, StringComparison.Ordinal);

            // Une marque « voulu » posée quand les deux étaient comptés tient toujours.
            Assert.Equal("2 arrêts brutaux en 30 jours : 2 arrêts sans cause notée", shutdowns.FormerCurrent);
            Assert.NotNull(Maus.Core.Preferences.UserPreferences.Default.Acknowledge(shutdowns with { Current = shutdowns.FormerCurrent }, Now).AcknowledgementFor(shutdowns));
        }
    }

    /// <summary>
    /// Plusieurs plantages aux traces différentes : chacun est compté une fois, dans les écrans bleus ou dans les arrêts brutaux, comme sur la page
    /// Suivi. Traces : minutes depuis le premier plantage, puis « 41:code » ou l'identifiant WER.
    /// </summary>
    [Theory]
    [InlineData("0=41:278 5760=41:0 5761=1001", 2, 0, 1)] // un code dans le 41, puis un autre jour un code dans WER seulement
    [InlineData("0=41:278 7=41:0 8=1006", 2, 0, null)] // plantages en boucle : le 1006 est celui du second
    [InlineData("0=41:278 7=41:0 8=1001", 2, 0, 1)]
    [InlineData("0=41:59 1=1001 60=41:0 61=1006 120=41:0", 2, 1, null)]
    [InlineData("0=41:0 5=41:0 6=1000 7=1001", 1, 1, null)]
    [InlineData("0=41:59 1=1001 1440=41:59 1441=1001", 2, 0, 2)]
    [InlineData("0=41:278 1440=41:278 2880=41:0 2881=1001", 3, 0, 2)]
    public async Task Every_crash_is_counted_once_as_on_the_follow_up_page(string traces, int blueScreens, int shutdowns, int? before)
    {
        var logs = new FakeEventLogs();
        foreach (var trace in traces.Split(' '))
        {
            var parts = trace.Split('=', ':');
            var at = DaysAgo(9).AddMinutes(int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture));
            if (parts[1] == "41")
            {
                logs.Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, at, new() { ["BugcheckCode"] = parts[2], ["PowerButtonTimestamp"] = "0" });
            }
            else
            {
                logs.Add(SystemLog, WindowsHealthModule.WerProvider, int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), at, parts[1] == "1006" ? [] : new() { ["param1"] = "0x0000003b (0x1, 0x2, 0x3, 0x4)" });
            }
        }

        var findings = await Detect(logs);
        var screens = Get(findings, "M02.bluescreens");
        var (crashes, _) = Maus.Core.Follow.CrashTimelineReader.ReadCrashes(logs, DaysAgo(30));

        Assert.StartsWith(blueScreens == 1 ? "1 écran bleu en" : $"{blueScreens} écrans bleus en", screens.Current, StringComparison.Ordinal);
        Assert.StartsWith(shutdowns == 0 ? "aucun en" : $"{shutdowns} arrêt brutal en", Get(findings, "M02.unexpected-shutdowns").Current, StringComparison.Ordinal);
        Assert.Contains($"écrans bleus : {blueScreens}, arrêts brutaux : {shutdowns}", Get(findings, "M02.recent-events").Current, StringComparison.Ordinal);
        Assert.Equal((blueScreens, blueScreens + shutdowns), (crashes.Count(c => c.Kind == Maus.Core.Follow.CrashTimelineKind.BlueScreen), crashes.Count));

        // Une marque « voulu » posée sur l'ancien nombre tient toujours, sauf quand le constat passe d'orange à rouge.
        var kept = before is { } count && count != blueScreens && blueScreens < WindowsHealthModule.BlueScreensProblem;
        Assert.Equal(kept, screens.FormerCurrent is not null);
        if (kept)
        {
            Assert.StartsWith("1 écran bleu en 30 jours, dernier le ", screens.FormerCurrent, StringComparison.Ordinal);
            Assert.NotNull(Maus.Core.Preferences.UserPreferences.Default.Acknowledge(screens with { Current = screens.FormerCurrent }, Now).AcknowledgementFor(screens));
        }
    }

    /// <summary>Le détail donne chaque écran bleu, que son code vienne de WER, avec ses paramètres, ou du Kernel-Power 41.</summary>
    [Fact]
    public async Task The_history_lists_the_codes_of_both_logs()
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(9), new() { ["BugcheckCode"] = "278" })
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(5), new() { ["BugcheckCode"] = "0" })
            .Add(SystemLog, WindowsHealthModule.WerProvider, 1001, DaysAgo(5).AddMinutes(1), new() { ["param1"] = "0x0000003b (0x1, 0x2, 0x3, 0x4)" });

        var history = Get(await Detect(logs), "M02.bluescreens").Explanation;

        Assert.Contains("0x0000003B (SYSTEM_SERVICE_EXCEPTION), paramètres 0x1, 0x2, 0x3, 0x4", history, StringComparison.Ordinal);
        Assert.Contains("0x00000116", history, StringComparison.Ordinal);
        Assert.True(history.IndexOf("0x0000003B", StringComparison.Ordinal) < history.IndexOf("0x00000116", StringComparison.Ordinal));
    }

    /// <summary>Écrans bleus illisibles : rien ne permet d'écarter un arrêt, tous comptent.</summary>
    [Fact]
    public async Task Without_the_blue_screen_log_every_sudden_shutdown_counts()
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.WerProvider, 1006, DaysAgo(2))
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(2), new() { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "0" });

        var findings = await DetectWith(new FailingProvider(logs, WindowsHealthModule.WerProvider), HealthyFiles());

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M02.bluescreens").Status);
        Assert.StartsWith("1 arrêt brutal en 30 jours", Get(findings, "M02.unexpected-shutdowns").Current, StringComparison.Ordinal);
        Assert.Contains("écrans bleus : illisibles, arrêts brutaux : 1", Get(findings, "M02.recent-events").Current, StringComparison.Ordinal);
    }

    /// <summary>1006 près d'une trace avec un code : le même écran bleu. Loin d'elle : un autre, et le code connu n'est plus celui « du dernier ».</summary>
    [Theory]
    [InlineData(41)]
    [InlineData(1000)]
    [InlineData(1001)]
    public async Task A_blue_screen_without_any_dump_is_counted_once(int trace)
    {
        async Task<Finding> Screens(DateTime withoutDump) => Get(await Detect(new FakeEventLogs()
            .Add(SystemLog, trace == 41 ? WindowsHealthModule.KernelPowerProvider : WindowsHealthModule.WerProvider, trace, DaysAgo(5),
                trace == 41 ? new() { ["BugcheckCode"] = "59" } : new() { ["param1"] = "0x0000003b (0x1, 0x2, 0x3, 0x4)" })
            .Add(SystemLog, WindowsHealthModule.WerProvider, 1006, withoutDump)), "M02.bluescreens");

        var same = await Screens(DaysAgo(5).AddMinutes(1));
        var older = await Screens(DaysAgo(9));
        var newer = await Screens(DaysAgo(2));

        Assert.StartsWith("1 écran bleu en 30 jours, dernier le", same.Current, StringComparison.Ordinal);
        Assert.DoesNotContain("sans leur code", same.Explanation, StringComparison.Ordinal);
        Assert.StartsWith("2 écrans bleus en 30 jours, dernier le", older.Current, StringComparison.Ordinal);
        Assert.Equal("2 écrans bleus en 30 jours", newer.Current);
        Assert.Contains("0x0000003B", newer.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dump_that_could_not_be_written_completes_the_advice_without_changing_what_was_found()
    {
        FakeEventLogs Crash() => new FakeEventLogs().Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(2), new() { ["BugcheckCode"] = "278", ["PowerButtonTimestamp"] = "0" });

        var alone = Get(await Detect(Crash()), "M02.bluescreens");
        var withoutDump = Get(await Detect(Crash().Add(SystemLog, WindowsHealthModule.VolmgrProvider, 161, DaysAgo(2))), "M02.bluescreens");

        Assert.Equal(alone.Current, withoutDump.Current);
        Assert.DoesNotContain("fichier d'échange", alone.Advice, StringComparison.Ordinal);
        Assert.Contains("fichier d'échange", withoutDump.Advice, StringComparison.Ordinal);
    }

    /// <summary>WMI ne répond pas : les autres lectures WMI attendraient chacune à leur tour. Les journaux, eux, sont toujours rendus.</summary>
    [Fact]
    public async Task When_wmi_does_not_answer_the_logs_are_still_given_and_nothing_else_is_asked_to_wmi()
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(1), new() { ["BugcheckCode"] = "278", ["PowerButtonTimestamp"] = "0" })
            .Add(SystemLog, WindowsHealthModule.WheaProvider, 18, DaysAgo(1))
            .Add(SystemLog, WindowsHealthModule.DiskProvider, 153, DaysAgo(1), new() { ["DeviceName"] = @"\Device\Harddisk1\DR1" });
        var cim = HealthyCim().Throw(WindowsHealthModule.WmiProbeQuery, new DataSourceUnavailableException("délai"));

        var findings = await Detect(logs, cim: cim);

        Assert.Equal([WindowsHealthModule.WmiProbeQuery], cim.Received);
        Assert.Equal(FindingStatus.Warning, Get(findings, "M02.wmi").Status);
        Assert.Equal(FindingStatus.Warning, Get(findings, "M02.bluescreens").Status);
        Assert.Equal(FindingStatus.Problem, Get(findings, "M02.whea-fatal").Status);
        Assert.Equal(FindingStatus.Warning, Get(findings, "M02.disk-errors").Status);
        Assert.Equal(FindingStatus.Unknown, Get(findings, "M02.volume-dirty").Status);
        Assert.Equal(FindingStatus.Unknown, Get(findings, "M02.reliability-index").Status);
        Assert.Contains("correctifs : illisibles", Get(findings, "M02.recent-events").Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Memory_test_result_uses_the_latest_run()
    {
        var failing = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.MemoryDiagnosticsProvider, 1201, DaysAgo(60))
            .Add(SystemLog, WindowsHealthModule.MemoryDiagnosticsProvider, 1202, DaysAgo(10));
        var passing = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.MemoryDiagnosticsProvider, 1102, DaysAgo(60))
            .Add(SystemLog, WindowsHealthModule.MemoryDiagnosticsProvider, 1101, DaysAgo(10));

        var failed = Get(await Detect(failing), "M02.memory-test");
        var passed = Get(await Detect(passing), "M02.memory-test");

        Assert.Equal(FindingStatus.Problem, failed.Status);
        Assert.Contains("Module 10", failed.Advice, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Ok, passed.Status);
        Assert.StartsWith("aucune erreur", passed.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Disk_and_ntfs_errors_point_to_module_11()
    {
        var logs = new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.DiskProvider, 51, DaysAgo(6), new() { ["Data0"] = @"\Device\Harddisk1\DR6" })
            .Add(SystemLog, WindowsHealthModule.DiskProvider, 51, DaysAgo(6), new() { ["Data0"] = @"\Device\Harddisk1\DR6" })
            .Add(SystemLog, WindowsHealthModule.DiskProvider, 7, DaysAgo(2), new() { ["Data0"] = @"\Device\Harddisk0\DR0" })
            .Add(SystemLog, WindowsHealthModule.NtfsProvider, 55, DaysAgo(1));

        var findings = await Detect(logs);

        var disk = Get(findings, "M02.disk-errors");
        Assert.Equal(FindingStatus.Warning, disk.Status);
        Assert.Contains("4 événements", disk.Current, StringComparison.Ordinal);
        Assert.Contains("secteur défectueux (disk 7) ×1", disk.Current, StringComparison.Ordinal);
        Assert.Contains("(disk 51) ×2", disk.Current, StringComparison.Ordinal);
        Assert.Contains("Ntfs 55", disk.Current, StringComparison.Ordinal);
        Assert.Contains(@"\Device\Harddisk1\DR6", disk.Current, StringComparison.Ordinal);
        Assert.Contains("Module 11", disk.Advice, StringComparison.Ordinal);

        // Le Module 11 le dit aussi : il ne lit pas les secteurs d'un disque dur.
        Assert.Contains("Sur un disque dur, il ne lit pas les secteurs", disk.Advice, StringComparison.Ordinal);
        Assert.False(disk.Fixable);
    }

    /// <summary>Une panne annoncée par le disque passe avant tout, même noyée dans des centaines de lectures relancées.</summary>
    [Theory]
    [InlineData(0, "1 événement en 30 jours : panne annoncée par le disque (disk 52) ×1 ; périphérique : \\Device\\Harddisk1\\DR1")]
    [InlineData(600, "au moins 501 événements en 30 jours : panne annoncée par le disque (disk 52) ×1, lecture ou écriture relancée (disk 153) ×500 ; périphérique : \\Device\\Harddisk1\\DR1")]
    public async Task A_failure_announced_by_the_disk_is_red_and_asks_for_a_backup_first(int retried, string current)
    {
        var logs = new FakeEventLogs().Add(SystemLog, WindowsHealthModule.DiskProvider, 52, DaysAgo(9), new() { ["Data0"] = @"\Device\Harddisk1\DR1" }, level: 3);
        for (var i = 0; i < retried; i++)
        {
            logs.Add(SystemLog, WindowsHealthModule.DiskProvider, 153, DaysAgo(1), level: 3);
        }

        var disk = Get(await Detect(logs), "M02.disk-errors");

        Assert.Equal(FindingStatus.Problem, disk.Status);
        Assert.Equal(Severity.High, disk.Severity);
        Assert.Equal(current, disk.Current);
        Assert.StartsWith("Sauvegardez vos données importantes dès maintenant : un disque a annoncé à Windows une panne prochaine.", disk.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_read_or_write_that_failed_is_counted_and_the_other_disk_texts_do_not_move()
    {
        var failed = Get(await Detect(new FakeEventLogs().Add(SystemLog, WindowsHealthModule.DiskProvider, 154, DaysAgo(1))), "M02.disk-errors");
        Assert.Equal(FindingStatus.Warning, failed.Status);
        Assert.Equal("1 événement en 30 jours : lecture ou écriture échouée, erreur matérielle (disk 154) ×1", failed.Current);

        // Le contrôleur (11) n'est pas compté ; le texte des trois autres garde les marques « voulu ».
        var known = new FakeEventLogs().Add(SystemLog, WindowsHealthModule.DiskProvider, 11, DaysAgo(1));
        foreach (var id in new[] { 7, 51, 153 })
        {
            known.Add(SystemLog, WindowsHealthModule.DiskProvider, id, DaysAgo(1));
        }

        Assert.Equal(
            "3 événements en 30 jours : secteur défectueux (disk 7) ×1, erreur pendant une pagination (disk 51) ×1, lecture ou écriture relancée (disk 153) ×1",
            Get(await Detect(known), "M02.disk-errors").Current);
        Assert.Contains("7, 51, 52, 153, 154", Maus.Core.Reporting.ThresholdNotes.For("M02.disk-errors"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Disk_numbered_by_windows_is_named_only_for_the_current_start()
    {
        FakeCim Disks() => HealthyCim()
            .Answer(Maus.Core.Workshop.LastRestart.BootQuery, new Dictionary<string, object?> { ["LastBootUpTime"] = DaysAgo(3) })
            .Answer(
                Maus.Core.Modules.M11Health.HardwareHealthModule.DiskQuery,
                CimScopes.Storage,
                new Dictionary<string, object?> { ["DeviceId"] = "0", ["FriendlyName"] = "Disque système" },
                new Dictionary<string, object?> { ["DeviceId"] = "1", ["FriendlyName"] = "Disque de données " });
        FakeEventLogs DiskEvent(double daysAgo) => new FakeEventLogs()
            .Add(SystemLog, WindowsHealthModule.DiskProvider, 51, DaysAgo(daysAgo), new() { ["Data0"] = @"\Device\Harddisk1\DR6" });

        var plain = Get(await Detect(DiskEvent(1)), "M02.disk-errors");
        var named = Get(await Detect(DiskEvent(1), cim: Disks()), "M02.disk-errors");
        var beforeRestart = Get(await Detect(DiskEvent(6), cim: Disks()), "M02.disk-errors");
        var unreadable = Get(
            await Detect(DiskEvent(1), cim: Disks().Throw(Maus.Core.Modules.M11Health.HardwareHealthModule.DiskQuery, new DataSourceUnavailableException("WMI"), CimScopes.Storage)),
            "M02.disk-errors");

        Assert.Contains("le disque 1 (Harddisk1) est : Disque de données.", named.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("Disque système", named.Explanation, StringComparison.Ordinal);
        Assert.EndsWith("ce numéro a pu passer à un autre disque.", named.Explanation, StringComparison.Ordinal);
        Assert.Equal(plain.Current, named.Current);

        // Le numéro a pu changer depuis, ou la liste ne se lit pas : aucun nom, le constat reste.
        Assert.Equal(plain.Explanation, beforeRestart.Explanation);
        Assert.Equal(plain.Explanation, unreadable.Explanation);
        Assert.Equal(FindingStatus.Warning, unreadable.Status);
    }

    [Fact]
    public async Task Storage_resets_are_counted_apart_from_the_same_number_of_other_sources()
    {
        FakeEventLogs Resets(int count)
        {
            // L'hyperviseur emploie aussi le numéro 129, pour autre chose.
            var logs = new FakeEventLogs().Add(SystemLog, "Microsoft-Windows-Hyper-V-Hypervisor", 129, DaysAgo(1), level: 4);
            for (var i = 0; i < count; i++)
            {
                logs.Add(SystemLog, i == 0 ? "storahci" : "stornvme", 129, DaysAgo(1 + i), new() { ["Data0"] = @"\Device\RaidPort0" }, level: 3);
            }

            return logs;
        }

        var none = Get(await Detect(Resets(0)), "M02.storage-resets");
        var single = Get(await Detect(Resets(1)), "M02.storage-resets");
        var findings = await Detect(Resets(3));
        var repeated = Get(findings, "M02.storage-resets");

        Assert.Equal(FindingStatus.Ok, none.Status);
        Assert.Contains("ne lit que les pilotes de disque de Windows", none.Explanation, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Info, single.Status);
        Assert.Contains("rien à faire", single.Advice, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Warning, repeated.Status);
        Assert.Equal("3 réinitialisations en 30 jours : storahci ×1, stornvme ×2", repeated.Current);
        Assert.Contains("Module 11", repeated.Advice, StringComparison.Ordinal);
        Assert.Contains("Pour un disque dur, « sain » ne suffit pas", repeated.Advice, StringComparison.Ordinal);
        Assert.False(repeated.Fixable);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M02.disk-errors").Status);
    }

    [Fact]
    public async Task Event_log_access_denied_gives_admin_required_never_a_problem()
    {
        var findings = await Detect(new FakeEventLogs().Deny(SystemLog), elevated: false);

        foreach (var id in new[] { "M02.whea-fatal", "M02.whea-corrected", "M02.bluescreens", "M02.unexpected-shutdowns", "M02.memory-test", "M02.disk-errors", "M02.storage-resets" })
        {
            var finding = Get(findings, id);
            Assert.Equal(FindingStatus.Unknown, finding.Status);
            Assert.Contains("administrateur", finding.Explanation, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(findings, f => f.Status == FindingStatus.Problem);
    }

    [Fact]
    public async Task Missing_event_log_is_unknown()
    {
        var findings = await DetectWith(new ThrowingEventLogs(), HealthyFiles());

        var whea = Get(findings, "M02.whea-fatal");
        Assert.Equal(FindingStatus.Unknown, whea.Status);
        Assert.Contains("Journal absent", whea.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pending_reboot_is_detected_from_each_source()
    {
        var cbs = new FakeRegistry().Set(RegistryHive.LocalMachine, WindowsHealthModule.CbsRebootPendingKey, "Owners", 1);
        var update = new FakeRegistry().Set(RegistryHive.LocalMachine, WindowsHealthModule.WindowsUpdateRebootKey, "{guid}", 1);
        string[] replacement = [@"\??\C:\temp\a.dll", @"!\??\C:\temp\b.dll"];
        var renames = new FakeRegistry().Set(
            RegistryHive.LocalMachine, WindowsHealthModule.SessionManagerKey, "PendingFileRenameOperations", replacement);
        var emptyRenames = new FakeRegistry().Set(
            RegistryHive.LocalMachine, WindowsHealthModule.SessionManagerKey, "PendingFileRenameOperations", new[] { string.Empty });

        var byCbs = Get(await Detect(registry: cbs), "M02.pending-reboot");
        var byUpdate = Get(await Detect(registry: update), "M02.pending-reboot");
        var byRenames = Get(await Detect(registry: renames), "M02.pending-reboot");
        var none = Get(await Detect(registry: emptyRenames), "M02.pending-reboot");

        Assert.Equal(FindingStatus.Warning, byCbs.Status);
        Assert.Contains("composants Windows", byCbs.Current, StringComparison.Ordinal);
        Assert.Contains("Windows Update", byUpdate.Current, StringComparison.Ordinal);
        Assert.Contains("fichiers à remplacer", byRenames.Current, StringComparison.Ordinal);
        Assert.NotNull(byRenames.Advice);
        Assert.Equal(FindingStatus.Ok, none.Status);

        // Seul Windows Update a besoin de « Mettre à jour et redémarrer », ou du bouton de sa page.
        Assert.Contains("« Mettre à jour et redémarrer »", byUpdate.Advice, StringComparison.Ordinal);
        Assert.Equal("ms-settings:windowsupdate", byUpdate.SettingsPage);
        Assert.All([byCbs, byRenames], finding =>
        {
            Assert.DoesNotContain("Mettre à jour", finding.Advice, StringComparison.Ordinal);
            Assert.Null(finding.SettingsPage);
        });
    }

    [Theory]
    [InlineData(FindingStatus.Ok, @"*1\??\C:\Windows\x.dll.0", "")]
    [InlineData(FindingStatus.Ok, @"\??\C:\temp\a.tmp", "", @"\??\C:\temp\b.tmp", "")]
    [InlineData(FindingStatus.Ok, @"\??\C:\temp\a.tmp", "", @"\??\C:\temp\b.tmp")]
    [InlineData(FindingStatus.Warning, @"\??\C:\temp\a.tmp", "", @"\??\C:\temp\b.dll", @"!\??\C:\temp\c.dll")]
    public async Task Files_only_to_be_deleted_do_not_ask_for_a_restart(FindingStatus expected, params string[] operations)
    {
        async Task Check(string name)
        {
            var finding = Get(await Detect(registry: new FakeRegistry().Set(RegistryHive.LocalMachine, WindowsHealthModule.SessionManagerKey, name, operations)), "M02.pending-reboot");

            Assert.Equal(expected, finding.Status);
            Assert.Equal(expected == FindingStatus.Ok ? "aucun" : "oui : fichiers à remplacer au démarrage", finding.Current);
        }

        await Check("PendingFileRenameOperations");
        await Check("PendingFileRenameOperations2");
    }

    [Fact]
    public async Task Pending_reboot_access_denied_is_admin_required()
    {
        var registry = new FakeRegistry()
            .Deny(RegistryHive.LocalMachine, WindowsHealthModule.CbsRebootPendingKey)
            .Deny(RegistryHive.LocalMachine, WindowsHealthModule.SessionManagerKey);

        var finding = Get(await Detect(registry: registry), "M02.pending-reboot");

        Assert.Equal(FindingStatus.Unknown, finding.Status);
    }

    [Fact]
    public async Task Low_free_space_is_a_warning_and_missing_drive_is_unknown()
    {
        var low = Get(await Detect(files: new FakeFiles().SetDrive(@"C:\", 12 * GiB, 256 * GiB)), "M02.disk-space");
        var missing = Get(await Detect(files: new FakeFiles()), "M02.disk-space");

        Assert.Equal(FindingStatus.Warning, low.Status);
        // Le module 11 a son propre contrôle, « Espace libre sur le disque système » : deux titres pour deux questions.
        Assert.Equal("Place pour réparer Windows", low.Title);
        Assert.Equal("Place pour réparer Windows", missing.Title);
        Assert.Equal("12,0 Go libres sur 256,0 Go (C:)", low.Current);
        Assert.Equal("au moins 20,0 Go (seuil choisi par MAUS)", low.Expected);
        Assert.Contains("choisie lui-même", low.Explanation, StringComparison.Ordinal);
        Assert.EndsWith(Maus.Core.Fixes.AdviceTexts.WhatTakesSpace, low.Advice, StringComparison.Ordinal);
        Assert.Contains("onglet Stockage", low.Advice, StringComparison.Ordinal);
        Assert.Null(Get(await Detect(files: new FakeFiles().SetDrive(@"C:\", 200 * GiB, 256 * GiB)), "M02.disk-space").Advice);
        Assert.Equal("ms-settings:storagerecommendations", low.SettingsPage);
        Assert.Equal(FindingStatus.Unknown, missing.Status);
        Assert.Null(missing.SettingsPage);
    }

    [Fact]
    public async Task Marks_on_free_space_and_reliability_hold_until_it_gets_clearly_worse()
    {
        async Task<Finding> SpaceAsync(double gibibytes) =>
            Get(await Detect(files: new FakeFiles().SetDrive(@"C:\", (long)(gibibytes * GiB), 256 * GiB)), "M02.disk-space");
        async Task<Finding> IndexAsync(float index, double daysAgo) =>
            Get(await Detect(cim: HealthyCim().Answer(
                WindowsHealthModule.ReliabilityQuery(Now),
                new Dictionary<string, object?> { ["SystemStabilityIndex"] = index, ["TimeGenerated"] = DaysAgo(daysAgo) })), "M02.reliability-index");
        static Maus.Core.Preferences.UserPreferences Marked(Finding finding) => Maus.Core.Preferences.UserPreferences.Default.Acknowledge(finding, DateTimeOffset.UnixEpoch);

        var space = Marked(await SpaceAsync(12));
        Assert.NotNull(space.AcknowledgementFor(await SpaceAsync(11.8)));
        Assert.NotNull(space.AcknowledgementFor(await SpaceAsync(9)));
        Assert.Null(space.AcknowledgementFor(await SpaceAsync(6)));

        var index = Marked(await IndexAsync(3.2f, 2));
        Assert.NotNull(index.AcknowledgementFor(await IndexAsync(3.1f, 0.2)));
        Assert.NotNull(index.AcknowledgementFor(await IndexAsync(4.5f, 0.2)));
        Assert.NotNull(index.AcknowledgementFor(await IndexAsync(2.9f, 0.2)));
        Assert.Null(index.AcknowledgementFor(await IndexAsync(2.1f, 0.2)));
        Assert.NotNull(Marked(await IndexAsync(3.02f, 2)).AcknowledgementFor(await IndexAsync(2.98f, 0.2)));
    }

    [Fact]
    public async Task Low_reliability_index_is_a_warning()
    {
        var cim = HealthyCim().Answer(
            WindowsHealthModule.ReliabilityQuery(Now),
            new Dictionary<string, object?> { ["SystemStabilityIndex"] = 3.2f, ["TimeGenerated"] = DaysAgo(0.2) });

        var finding = Get(await Detect(cim: cim), "M02.reliability-index");

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.StartsWith("3,2 / 10", finding.Current, StringComparison.Ordinal);
        Assert.Contains("seuil choisi par MAUS", finding.Expected, StringComparison.Ordinal);
        Assert.Contains("Moniteur de fiabilité", finding.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("module", finding.Advice, StringComparison.Ordinal);

        // Plantages déjà signalés par un constat voisin (ici un arrêt brutal) : la note basse n'est plus qu'une information.
        var logs = new FakeEventLogs().Add(SystemLog, WindowsHealthModule.KernelPowerProvider, 41, DaysAgo(1), new() { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "0" });
        var findings = await Detect(logs, cim: cim);
        var counted = Get(findings, "M02.reliability-index");
        Assert.Equal(FindingStatus.Info, counted.Status);
        Assert.Contains("ne compte pas une seconde fois", counted.Explanation, StringComparison.Ordinal);
        Assert.Contains("Moniteur de fiabilité", counted.Advice, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Warning, Get(findings, "M02.unexpected-shutdowns").Status);
    }

    [Fact]
    public async Task Reliability_index_missing_or_unavailable_is_unknown()
    {
        var empty = HealthyCim().Answer(WindowsHealthModule.ReliabilityQuery(Now));
        var unavailable = HealthyCim().Throw(WindowsHealthModule.ReliabilityQuery(Now), new DataSourceUnavailableException("absent"));
        var denied = HealthyCim().Throw(WindowsHealthModule.ReliabilityQuery(Now), new MausAccessDeniedException("refusé"));

        var none = Get(await Detect(cim: empty), "M02.reliability-index");
        Assert.Equal(FindingStatus.Unknown, none.Status);
        Assert.Equal("Windows ne donne aucun indice de fiabilité pour les 7 derniers jours.", none.Explanation);
        Assert.Equal(FindingStatus.Unknown, Get(await Detect(cim: unavailable), "M02.reliability-index").Status);
        Assert.Equal(FindingStatus.Unknown, Get(await Detect(cim: denied), "M02.reliability-index").Status);
    }

    [Fact]
    public void Reliability_query_is_limited_to_the_last_week_in_utc()
    {
        Assert.Equal(
            "SELECT SystemStabilityIndex, TimeGenerated FROM Win32_ReliabilityStabilityMetrics WHERE TimeGenerated >= '20260917100000.000000+000'",
            WindowsHealthModule.ReliabilityQuery(Now));
    }

    [Fact]
    public async Task Broken_wmi_is_a_fixable_warning()
    {
        var failing = HealthyCim().Throw(WindowsHealthModule.WmiProbeQuery, new DataSourceUnavailableException("absent"));
        var silent = HealthyCim().Answer(WindowsHealthModule.WmiProbeQuery);

        var broken = Get(await Detect(cim: failing), "M02.wmi");
        var empty = Get(await Detect(cim: silent), "M02.wmi");

        Assert.Equal(FindingStatus.Warning, broken.Status);
        Assert.False(broken.Fixable);
        Assert.Contains("winmgmt", broken.Advice, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Warning, empty.Status);
    }

    [Fact]
    public async Task Dirty_volume_is_a_fixable_warning()
    {
        var cim = HealthyCim().Answer(
            WindowsHealthModule.VolumeQuery("C:"),
            new Dictionary<string, object?> { ["DriveLetter"] = "C:", ["DirtyBitSet"] = true });

        var finding = Get(await Detect(cim: cim), "M02.volume-dirty");

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.False(finding.Fixable);
        Assert.Contains("Redémarrez", finding.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dirty_bit_hidden_without_rights_is_admin_required()
    {
        var cim = HealthyCim().Answer(
            WindowsHealthModule.VolumeQuery("C:"),
            new Dictionary<string, object?> { ["DriveLetter"] = "C:", ["DirtyBitSet"] = null });

        var notElevated = Get(await Detect(cim: cim, elevated: false), "M02.volume-dirty");
        var elevated = Get(await Detect(cim: cim), "M02.volume-dirty");

        Assert.Equal(FindingStatus.Unknown, notElevated.Status);
        Assert.Contains("administrateur", notElevated.Explanation, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Unknown, elevated.Status);
        Assert.DoesNotContain("administrateur", elevated.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Minidumps_are_counted_with_the_newest_date()
    {
        var files = HealthyFiles()
            .AddFile(@"C:\Windows\Minidump\090826-7531-01.dmp")
            .AddFile(@"C:\Windows\Minidump\012526-5000-01.dmp")
            .AddFile(@"C:\Windows\Minidump\notes.txt");

        var finding = Get(await Detect(files: files), "M02.minidumps");

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Equal("2 fichiers (le plus récent du 08/09/2026)", finding.Current);
        Assert.Contains("WinDbg", finding.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Minidump_folder_access_denied_is_admin_required()
    {
        var finding = Get(await DetectWith(new FakeEventLogs(), new DeniedFiles()), "M02.minidumps");

        Assert.Equal(FindingStatus.Unknown, finding.Status);
    }

    [Fact]
    public void Module_metadata_follows_the_spec()
    {
        var module = new WindowsHealthModule();

        Assert.Equal("M02", module.Id);
        Assert.Equal("Réparation de Windows", module.Title);
        Assert.Equal(20, module.Order);
        Assert.True(((IAuditModule)module).Timeout >= TimeSpan.FromSeconds(60));
    }

    [Theory]
    [InlineData("59", 0x3B)]
    [InlineData("0", 0)]
    [InlineData("0x0000003b (0x00000000c0000005, 0xfffff801bdc0684b)", 0x3B)]
    [InlineData("0x00000124", 0x124)]
    [InlineData("  292  ", 0x124)]
    public void Bugcheck_codes_are_parsed_in_decimal_and_hexadecimal(string text, long expected)
    {
        Assert.Equal(expected, HealthParsers.ParseBugcheckCode(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0xZZ")]
    public void Invalid_bugcheck_codes_are_null(string? text)
    {
        Assert.Null(HealthParsers.ParseBugcheckCode(text));
    }

    [Fact]
    public void Bugcheck_descriptions_and_hints()
    {
        Assert.Equal("0x0000003B (SYSTEM_SERVICE_EXCEPTION)", HealthParsers.DescribeBugcheck(0x3B));
        Assert.Equal("0x0000BEEF", HealthParsers.DescribeBugcheck(0xBEEF));
        Assert.Contains("Module 15", HealthParsers.BugcheckHint(0x124), StringComparison.Ordinal);
        Assert.Null(HealthParsers.BugcheckHint(0xBEEF));
        Assert.All([0x24, 0x77, 0x7A, 0x7B], code =>
            Assert.Contains("Module 11 ; pour un disque dur, « sain » ne suffit pas", HealthParsers.BugcheckHint(code), StringComparison.Ordinal));
        Assert.DoesNotContain("disque", HealthParsers.BugcheckHint(0x154), StringComparison.Ordinal);
        Assert.Equal("0x0000007A", HealthParsers.DescribeBugcheck(0x7A));
        Assert.Equal("0x0000007A (KERNEL_DATA_INPAGE_ERROR)", HealthParsers.DescribeBugcheckInFull(0x7A));

        // Mêmes codes que sans « 0x1000 », d'après Microsoft.
        Assert.Equal(HealthParsers.BugcheckHint(0x7E), HealthParsers.BugcheckHint(0x1000007E));
        Assert.Equal("0x1000007E", HealthParsers.DescribeBugcheck(0x1000007E));
        Assert.Equal("0x1000007E (SYSTEM_THREAD_EXCEPTION_NOT_HANDLED_M)", HealthParsers.DescribeBugcheckInFull(0x1000007E));
        Assert.NotNull(HealthParsers.BugcheckHint(0x100000EA));
        Assert.Null(HealthParsers.BugcheckHint(0x1000BEEF));
        Assert.True(HealthParsers.IsNonZero("134335132494732934"));
        Assert.False(HealthParsers.IsNonZero("0"));
        Assert.False(HealthParsers.IsNonZero(null));
    }

    [Theory]
    [InlineData(@"C:\Windows\Minidump\090826-7531-01.dmp", 2026, 9, 8)]
    [InlineData("123125-15625-01.DMP", 2025, 12, 31)]
    public void Minidump_names_give_the_crash_date(string path, int year, int month, int day)
    {
        Assert.Equal(new DateOnly(year, month, day), HealthParsers.ParseMinidumpDate(path));
    }

    [Theory]
    [InlineData("MEMORY.DMP")]
    [InlineData("133126-1-01.dmp")]
    [InlineData("090826-7531-01.txt")]
    public void Unusual_minidump_names_have_no_date(string path)
    {
        Assert.Null(HealthParsers.ParseMinidumpDate(path));
    }

    [Fact]
    public void Cim_numbers_are_converted_to_double()
    {
        Assert.Equal(5.5, HealthParsers.ToDouble(5.5));
        Assert.Equal(7.0, HealthParsers.ToDouble(7));
        Assert.Equal(3.25, HealthParsers.ToDouble(3.25f));
        Assert.Equal(6.5, HealthParsers.ToDouble("6.5"));
        Assert.Null(HealthParsers.ToDouble("n/a"));
        Assert.Null(HealthParsers.ToDouble(null));
    }

    /// <summary>Journal dont une seule source est illisible ; les autres répondent comme <paramref name="inner"/>.</summary>
    private sealed class FailingProvider(IEventLogReader inner, string failing) : IEventLogReader
    {
        public IReadOnlyList<EventRecordInfo> Query(string logName, string? provider, IReadOnlyCollection<int> eventIds, DateTime since, int maxEvents = 200, bool includeMessage = false) =>
            provider == failing
                ? throw new DataSourceUnavailableException($"Journal absent : {provider}")
                : inner.Query(logName, provider, eventIds, since, maxEvents, includeMessage);
    }

    private sealed class ThrowingEventLogs : IEventLogReader
    {
        public IReadOnlyList<EventRecordInfo> Query(string logName, string? provider, IReadOnlyCollection<int> eventIds, DateTime since, int maxEvents = 200, bool includeMessage = false) =>
            throw new DataSourceUnavailableException($"Journal absent : {logName}");
    }

    private sealed class DeniedFiles : IFileSystemReader
    {
        public bool FileExists(string path) => false;

        public bool DirectoryExists(string path) => true;

        public string ReadAllText(string path) => throw new MausAccessDeniedException("refusé");

        public IReadOnlyList<string> EnumerateFiles(string directory, string searchPattern = "*") => throw new MausAccessDeniedException("refusé");

        public (string? Company, string? Product, string? Version) GetVersionInfo(string path) => (null, null, null);

        public (long FreeBytes, long TotalBytes)? GetDriveSpace(string root) => (100 * GiB, 500 * GiB);
    }
}
