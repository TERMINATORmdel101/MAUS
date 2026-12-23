using Maus.Core.Hardware;
using Maus.Core.Modules.M11Health;
using Maus.Core.Platform;
using Maus.Core.Reporting;

namespace Maus.Core.Tests.Modules.M11Health;

public class HardwareHealthModuleTests
{
    private const string FrenchTrimOn =
        "NTFS DisableDeleteNotify = 0   (Autorise l’envoi d'opérations TRIM au dispositif de stockage)\r\n"
        + "ReFS DisableDeleteNotify = 0   (Autorise l’envoi d'opérations TRIM au dispositif de stockage)\r\n";

    private const string EnglishTrimOff =
        "NTFS DisableDeleteNotify = 1  (Disabled)\r\nReFS DisableDeleteNotify = 0  (Enabled)\r\n";

    private const long Gigabyte = 1024L * 1024 * 1024;

    private static readonly DateTime Recent = new(2026, 9, 20, 10, 0, 0);

    [Fact]
    public async Task Healthy_nvme_pc_is_compliant()
    {
        var context = Context(NvmeDisk(), trimOutput: FrenchTrimOn);

        var findings = await Detect(context);

        Assert.Equal(FindingStatus.Ok, Status(findings, "M11.system-disk"));
        Assert.Equal(FindingStatus.Ok, Status(findings, "M11.disk-0-health"));
        Assert.Equal(FindingStatus.Ok, Status(findings, "M11.disk-0-reliability"));
        Assert.Equal(FindingStatus.Ok, Status(findings, "M11.trim"));
        Assert.Equal(FindingStatus.Ok, Status(findings, "M11.free-space"));
        Assert.Null(findings.Single(f => f.Id == "M11.free-space").SettingsPage);
        Assert.Equal(FindingStatus.Ok, Status(findings, "M11.firmware-throttling"));
        var throttling = findings.Single(f => f.Id == "M11.firmware-throttling");
        Assert.Equal("Bridage du processeur noté par Windows", throttling.Title);
        Assert.Equal("aucune alerte de bridage notée par Windows en 30 jours", throttling.Current);
        Assert.Contains("Aucune alerte ne prouve pas", throttling.Explanation, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Info, Status(findings, "M11.benchmark"));
        Assert.Contains("Atelier", findings.Single(f => f.Id == "M11.benchmark").Title, StringComparison.Ordinal);
        Assert.Equal("sain · SSD NVMe · 465,8 Go", findings.Single(f => f.Id == "M11.disk-0-health").Current);
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Unknown);
    }

    [Fact]
    public async Task Memory_bandwidth_uses_channels_times_speed_times_eight()
    {
        var findings = await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn));

        var memory = findings.Single(f => f.Id == "M11.ram-bandwidth");
        Assert.Equal(FindingStatus.Info, memory.Status);
        Assert.Equal("55,5 Go/s", memory.Current);
        Assert.Contains("2 canaux × 3467 MT/s", memory.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("(s)", memory.Explanation, StringComparison.Ordinal);
        Assert.Contains("DDR4", memory.Explanation, StringComparison.Ordinal);

        // Le test de l'Atelier copie : chaque octet est lu puis écrit, son chiffre ne se compare pas tel quel à ce plafond.
        Assert.Contains("au plus la moitié de ce plafond", memory.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("à comparer à cette valeur", memory.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Un canal LPDDR est plus étroit qu'une barrette : aucun débit n'est calculé.</summary>
    [Fact]
    public async Task Soldered_memory_gets_no_theoretical_bandwidth()
    {
        var chips = Enumerable.Range(0, 8).Select(i => Row(
            ("Capacity", 4_294_967_296UL), ("ConfiguredClockSpeed", 6400u), ("Speed", 6400u),
            ("DeviceLocator", $"Controller{i / 4}-Channel{(char)('A' + (i % 4))}-DIMM0"), ("BankLabel", $"BANK {i}"), ("SMBIOSMemoryType", 35u))).ToArray();

        var memory = await Bandwidth("Intel(R) Core(TM) Ultra 7 155H", chips);

        Assert.Equal(FindingStatus.Info, memory.Status);
        Assert.Equal("non calculé (mémoire soudée, 6400 MT/s)", memory.Current);
        Assert.DoesNotContain("Go/s", memory.Current + memory.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Même réponse que le Module 10 : le nombre de canaux du processeur l'emporte sur les noms donnés par le BIOS.</summary>
    [Theory]
    [InlineData("Intel(R) N100", "25,6 Go/s", "1 canal ×")]
    [InlineData("Intel(R) Core(TM) i7-8700K CPU @ 3.70GHz", "51,2 Go/s", "2 canaux ×")]
    public async Task Memory_bandwidth_follows_the_channels_of_the_processor(string cpu, string expected, string channels)
    {
        static Dictionary<string, object?> Dimm(string slot) =>
            Row(("Capacity", 8_589_934_592UL), ("ConfiguredClockSpeed", 3200u), ("Speed", 3200u), ("DeviceLocator", slot), ("SMBIOSMemoryType", 26u));

        var memory = await Bandwidth(cpu, Dimm("DIMM_A1"), Dimm("DIMM_B1"));

        Assert.Equal(expected, memory.Current);
        Assert.Contains(channels, memory.Explanation, StringComparison.Ordinal);
    }

    private static async Task<Finding> Bandwidth(string cpu, params Dictionary<string, object?>[] modules)
    {
        var hardware = new HardwareProfile { FormFactor = FormFactor.Desktop, Cpu = new CpuInfo(cpu, HardwareVendor.Intel, 4, 4) };
        var context = TestContext.Create(cim: BaseCim(NvmeDisk()).Answer(HardwareHealthModule.MemoryQuery, modules), commands: Trim(FrenchTrimOn), files: Drive(), hardware: hardware);
        return (await Detect(context)).Single(f => f.Id == "M11.ram-bandwidth");
    }

    [Fact]
    public async Task Windows_on_hard_drive_is_a_warning()
    {
        var disk = Row(("DeviceId", "0"), ("FriendlyName", "WDC WD10EZEX"), ("MediaType", (ushort)3), ("BusType", (ushort)11), ("HealthStatus", (ushort)0), ("Size", 1_000_204_886_016UL), ("SpindleSpeed", 7200u));
        var findings = await Detect(Context(disk, trimOutput: FrenchTrimOn));

        var system = findings.Single(f => f.Id == "M11.system-disk");
        Assert.Equal(FindingStatus.Warning, system.Status);
        Assert.StartsWith("disque dur (HDD)", system.Current, StringComparison.Ordinal);
        Assert.Equal("disque dur (HDD)", system.ShortCurrent);
        Assert.NotNull(system.Advice);
    }

    [Fact]
    public async Task Trim_disabled_with_an_ssd_is_a_fixable_warning()
    {
        var findings = await Detect(Context(NvmeDisk(), trimOutput: EnglishTrimOff));

        var trim = findings.Single(f => f.Id == "M11.trim");
        Assert.Equal(FindingStatus.Warning, trim.Status);
        Assert.False(trim.Fixable);
    }

    [Fact]
    public async Task Trim_disabled_without_ssd_is_only_information()
    {
        var disk = Row(("DeviceId", "0"), ("FriendlyName", "HDD"), ("MediaType", (ushort)3), ("BusType", (ushort)11), ("HealthStatus", (ushort)0));
        var findings = await Detect(Context(disk, trimOutput: EnglishTrimOff));

        var trim = findings.Single(f => f.Id == "M11.trim");
        Assert.Equal((FindingStatus.Info, "désactivé (DisableDeleteNotify = 1), sans effet : aucun SSD détecté"), (trim.Status, trim.Current));
    }

    /// <summary>Un disque dont Windows ne dit pas le type (contrôleur RAID, boîtier USB) peut être un SSD : ni « sans effet », ni alerte.</summary>
    [Fact]
    public async Task Trim_disabled_with_a_disk_of_unknown_kind_is_unknown_and_keeps_the_advice()
    {
        var hdd = Row(("DeviceId", "0"), ("FriendlyName", "HDD"), ("MediaType", (ushort)3), ("BusType", (ushort)11), ("HealthStatus", (ushort)0));
        var raid = Row(("DeviceId", "1"), ("FriendlyName", "Volume"), ("MediaType", (ushort)0), ("BusType", (ushort)8), ("HealthStatus", (ushort)0));

        async Task<Finding> Trim(string output, params Dictionary<string, object?>[] disks) =>
            (await Detect(TestContext.Create(cim: BaseCim(hdd).Answer(HardwareHealthModule.DiskQuery, CimScopes.Storage, disks), commands: HardwareHealthModuleTests.Trim(output), files: Drive()))).Single(f => f.Id == "M11.trim");

        // Le second essai : Windows ne rend aucun disque.
        foreach (var trim in new[] { await Trim(EnglishTrimOff, hdd, raid), await Trim(EnglishTrimOff) })
        {
            Assert.Equal((FindingStatus.Unknown, null), (trim.Status, trim.Current));
            Assert.StartsWith("Si ce PC a un SSD, réactivez TRIM.", trim.Advice, StringComparison.Ordinal);
        }

        Assert.Equal(FindingStatus.Ok, (await Trim(FrenchTrimOn, hdd, raid)).Status);
        Assert.Equal(FindingStatus.Warning, (await Trim(EnglishTrimOff, raid, NvmeDisk())).Status);
    }

    /// <summary>Un second disque jamais préparé : « sain », et une information dit pourquoi l'Explorateur ne le montre pas.</summary>
    [Fact]
    public async Task A_disk_missing_from_file_explorer_is_an_information()
    {
        var cim = BaseCim(NvmeDisk()).Answer(DiskSetup.DiskQuery, CimScopes.Storage,
            Row(("Number", 1u), ("FriendlyName", "Modele B"), ("PartitionStyle", (ushort)0), ("IsOffline", false), ("NumberOfPartitions", 0u), ("Size", 2_000_398_934_016UL), ("BusType", (ushort)11), ("IsBoot", false)));

        var findings = await Detect(TestContext.Create(cim: cim, commands: Trim(FrenchTrimOn), files: Drive()));

        Assert.Equal(FindingStatus.Info, Status(findings, "M11.disk-setup"));
        Assert.DoesNotContain(await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn)), f => f.Id == "M11.disk-setup");
    }

    /// <summary>Deux disques du même modèle : les titres disent lequel est lequel, d'après ses partitions quand elles sont lues.</summary>
    [Theory]
    [InlineData(17, true, "0, lecteur C:", "1, lecteurs D: et E:", "2 dans Gestion des disques", "3")]
    [InlineData(17, false, "0", "1", "2", "3")]
    [InlineData(8, true, "0", "1", "2", "3")]
    [InlineData(16, true, "0", "1", "2", "3")]
    public async Task Disks_of_the_same_model_are_told_apart_in_the_titles(int bus, bool partitionsRead, params string[] marks)
    {
        Dictionary<string, object?> Disk(int number, string name) =>
            Row(("DeviceId", number.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("FriendlyName", name), ("MediaType", (ushort)4), ("BusType", (ushort)bus), ("HealthStatus", (ushort)0));
        var cim = BaseCim(Disk(0, "Modele A"))
            .Answer(HardwareHealthModule.DiskQuery, CimScopes.Storage, [.. Enumerable.Range(0, 4).Select(i => Disk(i, "Modele A")), Disk(4, "Modele B")]);
        cim = partitionsRead
            ? cim.Answer(HardwareHealthModule.PartitionQuery, CimScopes.Storage,
                Row(("DiskNumber", 0u), ("DriveLetter", '\0')), Row(("DiskNumber", 0u), ("DriveLetter", 'C')),
                Row(("DiskNumber", 1u), ("DriveLetter", 'E')), Row(("DiskNumber", 1u), ("DriveLetter", 'D')), Row(("DiskNumber", 2u), ("DriveLetter", '\0')))
            : cim.Throw(HardwareHealthModule.PartitionQuery, new MausAccessDeniedException("refusé"), CimScopes.Storage);

        var findings = await Detect(TestContext.Create(cim: cim, commands: Trim(FrenchTrimOn), files: Drive()));

        for (var i = 0; i < marks.Length; i++)
        {
            var health = findings.Single(f => f.Id == $"M11.disk-{i}-health");
            Assert.Equal($"Santé du disque Modele A (disque {marks[i]})", health.Title);
            Assert.Equal("Modele A", health.MeasuredItem);
            Assert.Equal($"Modele A (disque {marks[i]})", health.MeasuredLabel);
            Assert.EndsWith($" Modele A (disque {marks[i]})", findings.Single(f => f.Id == $"M11.disk-{i}-reliability").Title, StringComparison.Ordinal);
        }

        Assert.Equal("Santé du disque Modele B", findings.Single(f => f.Id == "M11.disk-4-health").Title);
        Assert.Null(findings.Single(f => f.Id == "M11.disk-4-health").MeasuredLabel);
    }

    [Fact]
    public async Task A_disk_without_a_name_is_not_followed_under_a_translated_word()
    {
        // « sans nom » change avec la langue de MAUS : comme clé du carnet de santé, il ferait recommencer la courbe du disque.
        var unnamed = Row(("DeviceId", "0"), ("MediaType", (ushort)4), ("BusType", (ushort)11), ("HealthStatus", (ushort)0));
        var named = Row(("DeviceId", "0"), ("FriendlyName", "SSD"), ("MediaType", (ushort)4), ("BusType", (ushort)11), ("HealthStatus", (ushort)0));

        var health = (await Detect(Context(unnamed, trimOutput: FrenchTrimOn))).Single(f => f.Id == "M11.disk-0-health");

        Assert.Null(health.MeasuredItem);
        Assert.Equal("sans nom", health.MeasuredLabel);
        Assert.Contains("sans nom", health.Title + health.Current, StringComparison.Ordinal);
        Assert.Equal("SSD", (await Detect(Context(named, trimOutput: FrenchTrimOn))).Single(f => f.Id == "M11.disk-0-health").MeasuredItem);
    }

    [Fact]
    public async Task Low_free_space_is_a_warning()
    {
        var files = new FakeFiles().SetDrive(@"C:\", 10 * Gigabyte, 200 * Gigabyte);
        var findings = await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, files: files));

        Assert.Equal(FindingStatus.Warning, Status(findings, "M11.free-space"));
        Assert.Equal("ms-settings:storagerecommendations", findings.Single(f => f.Id == "M11.free-space").SettingsPage);
        Assert.EndsWith(Maus.Core.Fixes.AdviceTexts.WhatTakesSpace, findings.Single(f => f.Id == "M11.free-space").Advice, StringComparison.Ordinal);

        var enough = await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, files: new FakeFiles().SetDrive(@"C:\", 150 * Gigabyte, 200 * Gigabyte)));
        Assert.Null(enough.Single(f => f.Id == "M11.free-space").Advice);
    }

    [Theory]
    [InlineData(146, FindingStatus.Warning, "146,0 Go libres sur 1000,0 Go (14 %)")]
    [InlineData(150, FindingStatus.Ok, "150,0 Go libres sur 1000,0 Go (15 %)")]
    [InlineData(290, FindingStatus.Ok, "290,0 Go libres sur 1000,0 Go (29 %)")]
    public async Task Free_space_never_shows_the_expected_percentage_when_it_is_not_reached(int free, FindingStatus status, string current)
    {
        var files = new FakeFiles().SetDrive(@"C:\", free * Gigabyte, 1000 * Gigabyte);
        var finding = (await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, files: files))).Single(f => f.Id == "M11.free-space");

        Assert.Equal(status, finding.Status);
        Assert.Equal(current, finding.Current);
    }

    [Fact]
    public async Task Failing_disk_is_a_problem_and_listed_first()
    {
        var disk = Row(("DeviceId", "1"), ("FriendlyName", "Old SSD"), ("MediaType", (ushort)4), ("BusType", (ushort)11), ("HealthStatus", (ushort)2));
        var context = Context(disk, trimOutput: FrenchTrimOn);

        var findings = await Detect(context);

        Assert.Equal(FindingStatus.Problem, Status(findings, "M11.disk-1-health"));
        Assert.Equal(FindingStatus.Problem, findings[0].Status);
        Assert.Equal(Severity.Critical, findings.Single(f => f.Id == "M11.disk-1-health").Severity);
        Assert.InRange(ScoreOf(findings), 0, HealthScore.CriticalCap);
    }

    private static int ScoreOf(IReadOnlyList<Finding> findings) => HealthScore.Compute([new ModuleResult("M11", "M11", findings, TimeSpan.Zero)]);

    [Fact]
    public async Task A_hard_drive_says_what_was_not_read()
    {
        Dictionary<string, object?> Drive(ushort status) =>
            Row(("DeviceId", "0"), ("FriendlyName", "HDD"), ("MediaType", (ushort)3), ("BusType", (ushort)11), ("HealthStatus", status));
        var noErrorCounter = Row(("DeviceId", "0"), ("Temperature", (byte)35), ("PowerOnHours", 12000u));

        var findings = await Detect(Context(Drive(0), trimOutput: FrenchTrimOn, reliability: noErrorCounter));

        var health = findings.Single(f => f.Id == "M11.disk-0-health");
        Assert.Equal(FindingStatus.Ok, health.Status);
        Assert.StartsWith("sain selon Windows (secteurs réalloués et en attente non lus) · disque dur (HDD)", health.Current, StringComparison.Ordinal);
        Assert.Contains("MAUS ne lit pas le nombre de secteurs", health.Explanation, StringComparison.Ordinal);
        var reliability = findings.Single(f => f.Id == "M11.disk-0-reliability");
        Assert.EndsWith("erreurs de lecture : non lues", reliability.Current, StringComparison.Ordinal);
        Assert.Equal("Windows ne donne pas le nombre d'erreurs de lecture de ce disque : MAUS ne peut pas dire s'il va bien.", reliability.Reason);

        var failing = (await Detect(Context(Drive(2), trimOutput: FrenchTrimOn))).Single(f => f.Id == "M11.disk-0-health");
        Assert.StartsWith("défaillant · ", failing.Current, StringComparison.Ordinal);
        var read = (await Detect(Context(Drive(0), trimOutput: FrenchTrimOn))).Single(f => f.Id == "M11.disk-0-reliability");
        Assert.DoesNotContain("non lues", read.Current, StringComparison.Ordinal);
        Assert.Null(read.Reason);
    }

    /// <summary>Boîtier USB : Windows ne dit ni le type ni la rotation. Une carte SD ou un SSD n'ont pas de secteurs à surveiller.</summary>
    [Theory]
    [InlineData(0, 7, uint.MaxValue, true)]
    [InlineData(0, 8, uint.MaxValue, true)]
    [InlineData(0, 12, uint.MaxValue, false)]
    [InlineData(4, 7, 0u, false)]
    public async Task A_drive_of_unknown_type_says_what_was_not_read(int mediaType, int busType, uint spindleSpeed, bool said)
    {
        var drive = Row(("DeviceId", "0"), ("FriendlyName", "Disque"), ("MediaType", (ushort)mediaType), ("BusType", (ushort)busType), ("SpindleSpeed", spindleSpeed), ("HealthStatus", (ushort)0));

        var health = (await Detect(Context(drive, trimOutput: FrenchTrimOn))).Single(f => f.Id == "M11.disk-0-health");

        Assert.Equal(FindingStatus.Ok, health.Status);
        Assert.Equal(said, health.Current!.StartsWith("sain selon Windows (secteurs réalloués et en attente non lus) · type de disque inconnu", StringComparison.Ordinal));
        Assert.Equal(said, health.Explanation.Contains("Si c'est un disque dur, MAUS ne lit pas", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Counters_that_are_all_missing_stay_unknown()
    {
        var findings = await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, reliability: Row(("DeviceId", "0"))));

        Assert.Equal(FindingStatus.Unknown, Status(findings, "M11.disk-0-reliability"));
    }

    [Fact]
    public async Task Marks_of_an_earlier_version_hold_when_only_the_wording_changed()
    {
        static Maus.Core.Preferences.UserPreferences Former(string id, string text) =>
            Maus.Core.Preferences.UserPreferences.Default with { Acknowledged = [new(id, text, DateTimeOffset.UnixEpoch, "fr")] };

        // Pourcentage arrondi vers le bas.
        var space = (await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, files: new FakeFiles().SetDrive(@"C:\", 146 * Gigabyte, 1000 * Gigabyte)))).Single(f => f.Id == "M11.free-space");
        Assert.NotNull(Former(space.Id, "146,0 Go libres sur 1000,0 Go (15 %)").AcknowledgementFor(space));
        Assert.Null(Former(space.Id, "140,0 Go libres sur 1000,0 Go (14 %)").AcknowledgementFor(space));

        // Alertes comptées par processeur logique, et non plus toutes ensemble.
        var throttling = (await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, events: Throttling(processors: 20, times: 1)))).Single(f => f.Id == "M11.firmware-throttling");
        Assert.NotNull(Former(throttling.Id, "20 alerte(s) en 30 jours, la dernière le 20/09/2026").AcknowledgementFor(throttling));
        Assert.Null(Former(throttling.Id, "19 alerte(s) en 30 jours, la dernière le 20/09/2026").AcknowledgementFor(throttling));
        var often = (await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, events: Throttling(processors: 20, times: 5)))).Single(f => f.Id == "M11.firmware-throttling");
        Assert.NotNull(Former(often.Id, "au moins 100 alerte(s) en 30 jours, la dernière le 20/09/2026").AcknowledgementFor(often));
    }

    [Fact]
    public async Task Warning_health_status_is_a_warning()
    {
        var disk = Row(("DeviceId", "0"), ("FriendlyName", "SSD"), ("MediaType", (ushort)4), ("BusType", (ushort)11), ("HealthStatus", (ushort)1));
        var findings = await Detect(Context(disk, trimOutput: FrenchTrimOn));

        Assert.Equal(FindingStatus.Warning, Status(findings, "M11.disk-0-health"));
    }

    /// <summary>Ce que Windows a vraiment rendu pour un disque, par Get-StorageReliabilityCounter : ces relevés sont publics, sauf le premier.</summary>
    [Theory]
    // SSD NVMe du PC d'essai, comme si son journal n'était pas lu (23/12/2026).
    [InlineData(4, 17, 0, 36, 90, null, 399, null, FindingStatus.Unknown, "36 °C (maximum indiqué par le disque : 90 °C) · lecture la plus lente : 399 ms · usure : non lue · erreurs de lecture : non lues")]
    // SSD NVMe KIOXIA (github.com/forderud/BatterySimulator/issues/9) : 60 °C sans maximum et 0 % d'usure, que d'autres NVMe rendent à tort.
    [InlineData(4, 17, 0, 60, 0, null, 292, null, FindingStatus.Unknown, null)]
    // Disque dur Samsung HM640JJ en train de lâcher (ioblogblog.wordpress.com, 9 mars 2018) : ni usure, ni maximum.
    [InlineData(3, 11, 0, 33, 0, 49L, 12825, 38162L, FindingStatus.Problem, "33 °C · 49 erreurs de lecture non corrigées · lecture la plus lente : 12825 ms · 38162 h de fonctionnement")]
    // SanDisk SSD PLUS (github.com/Ray-lea/Argus/issues/627) : les erreurs non corrigées ne sont pas données, donc pas de vert.
    [InlineData(4, 11, 0, 27, 0, null, 0, 897L, FindingStatus.Unknown, "27 °C · 897 h de fonctionnement · usure : non lue · erreurs de lecture : non lues")]
    // Samsung 860 et clé USB Verbatim (github.com/forderud/BatterySimulator/issues/9) : que des zéros et un temps de réponse.
    [InlineData(4, 11, 0, 0, 0, null, 498, null, FindingStatus.Unknown, null)]
    [InlineData(0, 7, 0, 0, 0, null, 10, null, FindingStatus.Unknown, null)]
    // Le plus grand nombre à la place d'une valeur absente.
    [InlineData(4, 11, 255, 255, 255, 4294967295L, 0, 4294967295L, FindingStatus.Unknown, null)]
    // Un SSD SATA sans usure lue : la ligne le dit, elle ne laisse pas croire qu'elle est bonne.
    [InlineData(4, 11, 0, 31, 0, 0L, 0, 5200L, FindingStatus.Ok, "31 °C · aucune erreur de lecture non corrigée · 5200 h de fonctionnement · usure : non lue")]
    // Un disque dur sain : le vert demande des erreurs lues, et à zéro.
    [InlineData(3, 11, 0, 31, 60, 0L, 0, 5200L, FindingStatus.Ok, "31 °C (maximum indiqué par le disque : 60 °C) · aucune erreur de lecture non corrigée · 5200 h de fonctionnement")]
    public async Task Counters_seen_on_real_disks_are_judged_on_what_they_say(int media, int bus, int wear, int temperature, int maximum, long? errors, int slowest, long? hours, FindingStatus status, string? current)
    {
        var disk = Row(("DeviceId", "0"), ("FriendlyName", "Disque"), ("MediaType", (ushort)media), ("BusType", (ushort)bus), ("HealthStatus", (ushort)0));
        var row = Row(("DeviceId", "0"), ("Wear", (byte)wear), ("Temperature", (byte)temperature), ("TemperatureMax", (byte)maximum), ("ReadErrorsUncorrected", errors is { } e ? (ulong)e : null),
            ("ReadLatencyMax", (ulong)slowest), ("PowerOnHours", hours is { } h ? (uint)h : null));

        var finding = (await Detect(Context(disk, trimOutput: FrenchTrimOn, reliability: row))).Single(f => f.Id == "M11.disk-0-reliability");

        Assert.Equal(status, finding.Status);
        Assert.Equal(current, finding.Current);
        Assert.Equal(errors == 0 || status == FindingStatus.Problem ? "aucune erreur de lecture non corrigée" : null, finding.Expected);
        Assert.Equal(media == 3 ? "Erreurs et température du disque Disque" : "Usure, erreurs et température du disque Disque", finding.Title);

        // Le conseil commence par le geste : l'accueil simple n'en montre que la première phrase.
        Assert.Equal(status == FindingStatus.Problem, finding.Advice?.StartsWith("Sauvegardez vos données importantes sans attendre", StringComparison.Ordinal) ?? false);
    }

    /// <summary>Usure haute, température au-dessus de la limite, lecture très lente : chacune se dit, aucune ne fait remplacer un disque.</summary>
    [Theory]
    [InlineData(4, 85, 40, 0, "Windows indique 85 % d'usure. Certains SSD comptent à l'envers")]
    [InlineData(4, 100, 40, 0, "Windows indique 100 % d'usure. Certains SSD comptent à l'envers")]
    [InlineData(4, 79, 40, 0, null)]
    [InlineData(4, 10, 75, 0, "La température dépasse le maximum indiqué par le disque (70 °C)")]
    [InlineData(4, 10, 70, 0, null)]
    [InlineData(4, 10, 40, 12_000, "Une lecture a pris plus de 10 secondes : seule")]
    [InlineData(3, 0, 40, 12_000, "sortie de veille d'un disque dur")]
    [InlineData(3, 0, 40, 9_000, null)]
    public async Task What_deserves_a_word_is_information_only(int media, int wear, int temperature, int slowest, string? said)
    {
        var disk = Row(("DeviceId", "0"), ("FriendlyName", "Disque"), ("MediaType", (ushort)media), ("BusType", (ushort)11), ("HealthStatus", (ushort)0));
        var row = Row(("DeviceId", "0"), ("Wear", (byte)wear), ("Temperature", (byte)temperature), ("TemperatureMax", (byte)70), ("ReadErrorsUncorrected", 0UL), ("ReadLatencyMax", (ulong)slowest));

        var finding = (await Detect(Context(disk, trimOutput: FrenchTrimOn, reliability: row))).Single(f => f.Id == "M11.disk-0-reliability");

        Assert.Equal(said is null ? FindingStatus.Ok : FindingStatus.Info, finding.Status);
        Assert.DoesNotContain("remplacement", finding.Advice ?? string.Empty, StringComparison.Ordinal);
        if (said is null)
        {
            Assert.Null(finding.Advice);
        }
        else
        {
            Assert.Contains(said, finding.Advice, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Measures_keep_what_was_read_and_nothing_else()
    {
        var hdd = Row(("DeviceId", "0"), ("FriendlyName", "HDD"), ("MediaType", (ushort)3), ("BusType", (ushort)11), ("HealthStatus", (ushort)0));
        var ssdRead = Context(NvmeDisk(), trimOutput: FrenchTrimOn, reliability: Row(("DeviceId", "0"), ("Wear", (byte)10), ("ReadErrorsUncorrected", 0UL)));
        var ssdNoErrorCounter = Context(NvmeDisk(), trimOutput: FrenchTrimOn, reliability: Row(("DeviceId", "0"), ("Wear", (byte)10)));
        var hddRead = Context(hdd, trimOutput: FrenchTrimOn, reliability: Row(("DeviceId", "0"), ("Wear", (byte)7), ("ReadErrorsUncorrected", 2UL)));

        var ssd = (await Detect(ssdRead)).Single(f => f.Id == "M11.disk-0-reliability");
        Assert.Equal(10, ssd.Measures![Maus.Core.Workshop.MeasureHistory.Wear]);
        Assert.Equal(0, ssd.Measures[Maus.Core.Workshop.MeasureHistory.Errors]);
        Assert.Equal("CT500P2SSD8", ssd.MeasuredItem);

        Assert.False((await Detect(ssdNoErrorCounter)).Single(f => f.Id == "M11.disk-0-reliability").Measures!.ContainsKey(Maus.Core.Workshop.MeasureHistory.Errors));

        // Un disque à plateaux n'a pas d'usure : ce n'est pas 0 %.
        var plates = (await Detect(hddRead)).Single(f => f.Id == "M11.disk-0-reliability");
        Assert.False(plates.Measures!.ContainsKey(Maus.Core.Workshop.MeasureHistory.Wear));
        Assert.Equal(2, plates.Measures[Maus.Core.Workshop.MeasureHistory.Errors]);
    }

    [Fact]
    public async Task Reliability_counters_without_admin_rights_are_unknown()
    {
        var cim = BaseCim(NvmeDisk()).Throw(HardwareHealthModule.ReliabilityQuery, new MausAccessDeniedException("refusé"), CimScopes.Storage);
        var findings = await Detect(TestContext.Create(cim: cim, commands: Trim(FrenchTrimOn), files: Drive(), elevated: false));

        var reliability = findings.Single(f => f.Id == "M11.disk-reliability");
        Assert.Equal(FindingStatus.Unknown, reliability.Status);
        Assert.Contains("administrateur", reliability.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning);
    }

    /// <summary>Un disque SATA tel que Windows le désigne : le nom du PC, des barres obliques inverses et des guillemets.</summary>
    private const string SataDiskObject = @"{1}\\PC\root/Microsoft/Windows/Storage/Providers_v2\SPACES_PhysicalDisk.ObjectId=""{0a}:PD:{0b}""";

    private static Dictionary<string, object?> SataDisk(ushort media) =>
        Row(("DeviceId", "0"), ("ObjectId", SataDiskObject), ("FriendlyName", "Disque SATA"), ("MediaType", media), ("BusType", (ushort)11), ("HealthStatus", (ushort)0), ("Size", 1_000_204_886_016UL));

    [Fact]
    public void A_disk_is_named_as_windows_names_it_when_its_counters_are_asked()
    {
        Assert.Equal(
            """ASSOCIATORS OF {MSFT_PhysicalDisk.ObjectId="{1}\\\\PC\\root/Microsoft/Windows/Storage/Providers_v2\\SPACES_PhysicalDisk.ObjectId=\"{0a}:PD:{0b}\""} WHERE ResultClass = MSFT_StorageReliabilityCounter""",
            DiskCounters.Query(SataDiskObject));
    }

    [Fact]
    public async Task Counters_are_asked_disk_by_disk_when_the_list_comes_back_empty()
    {
        // Mesuré le 23/12/2026 : en administrateur, la liste de tous les compteurs revient vide et sans erreur.
        FakeCim Cim(ushort media, params (string Name, object? Value)[] counters) => BaseCim(SataDisk(media)).Answer(DiskCounters.Query(SataDiskObject), CimScopes.Storage, Row(counters));

        var ssd = (await Detect(TestContext.Create(cim: Cim(4, ("Wear", (byte)5), ("Temperature", (byte)31), ("ReadErrorsUncorrected", 0UL)), commands: Trim(FrenchTrimOn), files: Drive())))
            .Single(f => f.Id == "M11.disk-0-reliability");
        Assert.Equal(FindingStatus.Ok, ssd.Status);
        Assert.StartsWith("usure 5 % selon Windows (certains SSD comptent à l'envers) · 31 °C", ssd.Current, StringComparison.Ordinal);
        Assert.StartsWith("usure 5 % · 31 °C", ssd.FormerCurrent, StringComparison.Ordinal);
        Assert.Equal(5, ssd.Measures![Maus.Core.Workshop.MeasureHistory.Wear]);

        var hdd = (await Detect(TestContext.Create(cim: Cim(3, ("Wear", (byte)0), ("Temperature", (byte)31), ("ReadErrorsUncorrected", 2UL)), commands: Trim(FrenchTrimOn), files: Drive())))
            .Single(f => f.Id == "M11.disk-0-reliability");
        Assert.Equal(FindingStatus.Problem, hdd.Status);
    }

    [Fact]
    public async Task Counters_of_one_disk_are_not_asked_without_admin_rights_nor_for_a_read_nvme_log()
    {
        var refused = BaseCim(SataDisk(4)).Throw(HardwareHealthModule.ReliabilityQuery, new MausAccessDeniedException("refusé"), CimScopes.Storage);
        Assert.Equal(FindingStatus.Unknown, Status(await Detect(TestContext.Create(cim: refused, commands: Trim(FrenchTrimOn), files: Drive(), elevated: false)), "M11.disk-reliability"));

        var nvme = NvmeDisk();
        nvme["ObjectId"] = SataDiskObject;
        var covered = BaseCim(nvme);
        Assert.DoesNotContain(await Detect(TestContext.Create(cim: covered, commands: Trim(FrenchTrimOn), files: Drive()), Healthy), f => f.Id == "M11.disk-0-reliability");

        Assert.DoesNotContain(refused.Received.Concat(covered.Received), q => q.StartsWith("ASSOCIATORS", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_slow_or_failing_disk_never_hides_the_others()
    {
        static Dictionary<string, object?> Disk(string id) => Row(("DeviceId", id), ("ObjectId", "disque " + id), ("FriendlyName", "Disque " + id), ("MediaType", (ushort)3), ("BusType", (ushort)11), ("HealthStatus", (ushort)0));
        var clock = new Clock();
        var cim = new SlowDisks(clock, TimeSpan.FromSeconds(4), BaseCim(Disk("0"))
            .Answer(HardwareHealthModule.DiskQuery, CimScopes.Storage, Disk("0"), Disk("1"), Disk("2"), Disk("3"), Disk("4"))
            .Throw(DiskCounters.Query("disque 0"), new DataSourceUnavailableException("en panne"), CimScopes.Storage)
            .Answer(DiskCounters.Query("disque 1"), CimScopes.Storage, Row(("Temperature", (byte)31), ("ReadErrorsUncorrected", 0UL)))
            .Answer(DiskCounters.Query("disque 2"), CimScopes.Storage, Row(("Temperature", (byte)32), ("ReadErrorsUncorrected", 1UL)))
            .Answer(DiskCounters.Query("disque 3"), CimScopes.Storage, Row(("Temperature", (byte)33), ("ReadErrorsUncorrected", 1UL))));

        var findings = await new HardwareHealthModule(new FakeNvme(null), clock).DetectAsync(TestContext.Create(commands: Trim(FrenchTrimOn), files: Drive()) with { Cim = cim }, CancellationToken.None);

        // Quatre secondes par disque : le quatrième et le cinquième ne sont pas demandés, l'audit garde son temps pour la suite.
        FindingStatus[] expected = [FindingStatus.Unknown, FindingStatus.Ok, FindingStatus.Problem, FindingStatus.Unknown, FindingStatus.Unknown];
        Assert.Equal(expected, Enumerable.Range(0, expected.Length).Select(id => Status(findings, $"M11.disk-{id}-reliability")));
        Assert.Contains("n'a pas reçu", findings.Single(f => f.Id == "M11.disk-3-reliability").Explanation, StringComparison.Ordinal);
    }

    /// <summary>Un Windows qui met longtemps à répondre sur chaque disque.</summary>
    private sealed class SlowDisks(Clock clock, TimeSpan wait, ICimReader cim) : ICimReader
    {
        public IReadOnlyList<CimRow> Query(string wql, string scope = CimScopes.Default)
        {
            if (wql.StartsWith("ASSOCIATORS", StringComparison.Ordinal))
            {
                clock.Now += wait;
            }

            return cim.Query(wql, scope);
        }

        public CimRow? InvokeMethod(string wql, string method, IReadOnlyDictionary<string, object?>? parameters = null, string scope = CimScopes.Default) => cim.InvokeMethod(wql, method, parameters, scope);
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }

    [Fact]
    public async Task Disk_without_counters_is_unknown()
    {
        var findings = await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, reliability: Row(("DeviceId", "7"))));

        Assert.Equal(FindingStatus.Unknown, Status(findings, "M11.disk-0-reliability"));
    }

    [Fact]
    public async Task Nvme_log_replaces_missing_windows_counters()
    {
        // Constaté le 10/10/2026 sur le PC du porteur : pas de compteurs Windows, mais le journal NVMe du disque est lisible.
        var findings = await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, reliability: Row(("DeviceId", "7"))), Healthy);

        Assert.DoesNotContain(findings, f => f.Id == "M11.disk-0-reliability");
        Assert.Equal(FindingStatus.Ok, Status(findings, "M11.disk-0-nvme"));
    }

    /// <summary>Le journal d'un SSD NVMe en dit plus que les compteurs de Windows : ils ne sont ni demandés ni jugés, même s'ils existent.</summary>
    [Fact]
    public async Task A_read_nvme_log_is_the_only_verdict_on_its_disk()
    {
        var findings = await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, reliability: Row(("DeviceId", "0"), ("Wear", (byte)85), ("Temperature", (byte)75), ("TemperatureMax", (byte)70), ("ReadErrorsUncorrected", 0UL))), Healthy);

        Assert.DoesNotContain(findings, f => f.Id.EndsWith("reliability", StringComparison.Ordinal));
        var written = findings.Where(f => f.Measures?.ContainsKey(Maus.Core.Workshop.MeasureHistory.Wear) == true).ToList();
        Assert.Equal("M11.disk-0-nvme", Assert.Single(written).Id);
        Assert.Equal(Healthy.PercentageUsed, written[0].Measures![Maus.Core.Workshop.MeasureHistory.Wear]);
    }

    [Fact]
    public async Task Health_log_still_reads_the_disk_from_the_nvme_finding()
    {
        var worn = Context(NvmeDisk(), trimOutput: FrenchTrimOn, reliability: Row(("DeviceId", "0"), ("Wear", (byte)85), ("Temperature", (byte)40), ("ReadErrorsUncorrected", 0UL)));
        var findings = await Detect(worn, Healthy);

        var entry = Maus.Core.Follow.HealthLog.FromAudit([new ModuleResult("M11", "M11", findings, TimeSpan.Zero)], [], new DateTimeOffset(2026, 11, 2, 8, 0, 0, TimeSpan.Zero), weekly: false, elevated: true);

        var disk = Assert.Single(entry!.Disks!);
        Assert.Equal(Maus.Core.Follow.HealthLog.SourceNvme, disk.Source);
        Assert.Equal(Healthy.PercentageUsed, disk.WearPercent);
    }

    [Fact]
    public async Task Missing_sources_give_unknown_never_problem()
    {
        var cim = new FakeCim()
            .Throw(HardwareHealthModule.DiskQuery, new DataSourceUnavailableException("absent"), CimScopes.Storage)
            .Throw(HardwareHealthModule.MemoryQuery, new MausAccessDeniedException("refusé"));
        var events = new FakeEventLogs().Deny("System");

        var findings = await Detect(TestContext.Create(cim: cim, eventLogs: events, elevated: false));

        Assert.Equal(FindingStatus.Unknown, Status(findings, "M11.disks"));
        Assert.Equal(FindingStatus.Unknown, Status(findings, "M11.trim"));
        Assert.Equal(FindingStatus.Unknown, Status(findings, "M11.free-space"));
        Assert.Equal(FindingStatus.Unknown, Status(findings, "M11.ram-bandwidth"));
        Assert.Equal(FindingStatus.Unknown, Status(findings, "M11.firmware-throttling"));
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning);
    }

    [Fact]
    public async Task Empty_disk_list_is_unknown()
    {
        var findings = await Detect(TestContext.Create(commands: Trim(FrenchTrimOn), files: Drive()));

        Assert.Equal(FindingStatus.Unknown, Status(findings, "M11.disks"));
        Assert.Equal(FindingStatus.Ok, Status(findings, "M11.trim"));
    }

    [Fact]
    public async Task Unreadable_fsutil_output_is_unknown()
    {
        var findings = await Detect(Context(NvmeDisk(), trimOutput: "Erreur : accès refusé."));

        Assert.Equal(FindingStatus.Unknown, Status(findings, "M11.trim"));
    }

    [Fact]
    public async Task Firmware_throttling_is_a_warning_on_desktop_and_information_on_laptop()
    {
        var events = new FakeEventLogs().Add("System", HardwareHealthModule.ProcessorPowerProvider, 37, Recent);

        var desktop = await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, events: events));
        var laptop = await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, events: events, hardware: new HardwareProfile { FormFactor = FormFactor.Laptop }));

        Assert.Equal(FindingStatus.Warning, Status(desktop, "M11.firmware-throttling"));
        Assert.Equal(FindingStatus.Info, Status(laptop, "M11.firmware-throttling"));
    }

    /// <summary>Même règle que le Module 2 : « aucune alerte en 30 jours » n'est pas un vert quand le journal n'a que quelques jours.</summary>
    [Theory]
    [InlineData(null, FindingStatus.Ok, false)]
    [InlineData(45, FindingStatus.Ok, false)]
    [InlineData(10, FindingStatus.Ok, true)]
    [InlineData(3, FindingStatus.Info, true)]
    public async Task Throttling_is_not_said_absent_beyond_what_the_system_log_covers(int? ageInDays, FindingStatus expected, bool said)
    {
        var events = new FakeEventLogs();
        var context = Context(NvmeDisk(), trimOutput: FrenchTrimOn, events: events);
        events.Oldest = ageInDays is { } age ? context.Now.LocalDateTime.AddDays(-age) : null;

        var finding = (await Detect(context)).Single(f => f.Id == "M11.firmware-throttling");

        Assert.Equal((expected, "aucune alerte de bridage notée par Windows en 30 jours"), (finding.Status, finding.Current));
        Assert.Equal(said, finding.Explanation!.Contains("Windows n'a de traces dans son journal Système que depuis le ", StringComparison.Ordinal));
    }

    /// <summary>Chaque limite est écrite une fois par processeur logique, comme le fait Windows.</summary>
    private static FakeEventLogs Throttling(int processors, int times)
    {
        var events = new FakeEventLogs();
        for (var i = 0; i < processors * times; i++)
        {
            events.Add("System", HardwareHealthModule.ProcessorPowerProvider, HardwareHealthModule.FirmwareThrottlingEventId, Recent.AddHours(-(i / processors)),
                new() { ["Group"] = "0", ["Number"] = (i % processors).ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }

        return events;
    }

    [Theory]
    [InlineData(20, 1, "1 alerte(s) en 30 jours, la dernière le 20/09/2026")]
    [InlineData(20, 5, "5 alerte(s) en 30 jours, la dernière le 20/09/2026")]
    [InlineData(20, 30, "au moins 25 alerte(s) en 30 jours, la dernière le 20/09/2026")]
    public async Task Throttling_alerts_are_counted_per_logical_processor(int processors, int times, string expected)
    {
        var finding = (await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, events: Throttling(processors, times)))).Single(f => f.Id == "M11.firmware-throttling");

        Assert.Equal(expected, finding.Current);
        Assert.Equal(FindingStatus.Warning, finding.Status);
    }

    [Theory]
    [InlineData(FrenchTrimOn, 0)]
    [InlineData(EnglishTrimOff, 1)]
    [InlineData("DisableDeleteNotify = 1\r\n", 1)]
    [InlineData("ReFS DisableDeleteNotify = 1\r\nNTFS DisableDeleteNotify = 0\r\n", 0)]
    [InlineData("ReFS DisableDeleteNotify = 1\r\n", null)]
    [InlineData("", null)]
    [InlineData("n'importe quoi", null)]
    public void Fsutil_output_is_parsed(string output, int? expected)
    {
        Assert.Equal(expected, HealthParsers.ParseNtfsDisableDeleteNotify(output));
    }

    [Fact]
    public void Memory_channels_are_counted_from_locators()
    {
        Assert.Equal((2, false), HealthParsers.CountMemoryChannels([("ChannelA-DIMM1", "BANK 1"), ("ChannelB-DIMM1", "BANK 3")]));
        Assert.Equal((1, false), HealthParsers.CountMemoryChannels([("ChannelA-DIMM0", null), ("ChannelA-DIMM1", null)]));
        Assert.Equal((2, false), HealthParsers.CountMemoryChannels([("DIMM_A2", null), ("DIMM_B2", null)]));
        Assert.Equal((2, false), HealthParsers.CountMemoryChannels([("Controller0-ChannelA-DIMM0", null), ("Controller1-ChannelB-DIMM0", null)]));
        Assert.Equal((2, false), HealthParsers.CountMemoryChannels([(null, "P0 CHANNEL A"), (null, "P0 CHANNEL B")]));
        Assert.Equal((2, true), HealthParsers.CountMemoryChannels([("DIMM 1", "Slot1"), ("DIMM 2", "Slot2"), ("DIMM 3", "Slot3")]));
        Assert.Equal((1, true), HealthParsers.CountMemoryChannels([("XMM1", null)]));
        Assert.Equal((0, true), HealthParsers.CountMemoryChannels([]));
    }

    [Fact]
    public void Drive_letters_and_memory_types_are_decoded()
    {
        Assert.Equal('C', HealthParsers.DriveLetterOf('c'));
        Assert.Equal('D', HealthParsers.DriveLetterOf("D"));
        Assert.Equal('E', HealthParsers.DriveLetterOf((ushort)'E'));
        Assert.Equal('C', HealthParsers.DriveLetterOf(@"C:\Windows"));
        Assert.Null(HealthParsers.DriveLetterOf('\0'));
        Assert.Null(HealthParsers.DriveLetterOf(null));
        Assert.Equal("DDR4", Maus.Core.Modules.M10Memory.MemorySpeeds.TypeName(26));
        Assert.Equal("DDR5", Maus.Core.Modules.M10Memory.MemorySpeeds.TypeName(34));
        Assert.Null(Maus.Core.Modules.M10Memory.MemorySpeeds.TypeName(0));
        Assert.Equal("465,8 Go", HealthParsers.FormatGigabytes(500_107_862_016));
    }

    [Fact]
    public void Disk_type_is_derived_from_media_bus_and_spindle()
    {
        Assert.True(new PhysicalDiskInfo("0", "a", 0, 17, 0, null, null).IsSsd);
        Assert.True(new PhysicalDiskInfo("0", "a", 0, 11, 0, null, 0).IsSsd);
        Assert.True(new PhysicalDiskInfo("0", "a", 0, 11, 0, null, 5400).IsHdd);
        Assert.False(new PhysicalDiskInfo("0", "a", 0, 7, 0, null, uint.MaxValue).IsHdd);
        Assert.Equal("SSD SATA", new PhysicalDiskInfo("0", "a", 4, 11, 0, null, null).MediaLabel);
        Assert.Equal("type de disque inconnu", new PhysicalDiskInfo("0", "a", 0, 7, 0, null, null).MediaLabel);
    }

    private static Task<IReadOnlyList<Finding>> Detect(AuditContext context, NvmeHealthLog? nvme = null) =>
        new HardwareHealthModule(new FakeNvme(nvme)).DetectAsync(context, CancellationToken.None);

    /// <summary>Journal NVMe simulé (jamais le vrai disque de la machine de test).</summary>
    private sealed class FakeNvme(NvmeHealthLog? log) : INvmeHealthReader
    {
        public NvmeHealthLog? Read(int diskNumber) => log;
    }

    private static NvmeHealthLog Healthy => new(0, 31, 100, 10, 2, 20_000_000, 37, 0);

    [Fact]
    public async Task Healthy_nvme_log_is_compliant_and_shows_the_drive_values()
    {
        var finding = (await Detect(Context(NvmeDisk(), "NTFS DisableDeleteNotify = 0"), Healthy)).Single(f => f.Id == "M11.disk-0-nvme");

        Assert.Equal(FindingStatus.Ok, finding.Status);
        Assert.Contains("réserve 100 % (seuil du fabricant 10 %)", finding.Current, StringComparison.Ordinal);
        Assert.Contains("10,24 To écrits", finding.Current, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0x08, "passé en lecture seule")]
    [InlineData(0x04, "fiabilité dégradée")]
    [InlineData(0x01, "réserve sous le seuil du fabricant")]
    public async Task Critical_warning_declared_by_the_drive_is_a_problem(byte warning, string expected)
    {
        var finding = (await Detect(Context(NvmeDisk(), "NTFS DisableDeleteNotify = 0"), Healthy with { CriticalWarning = warning })).Single(f => f.Id == "M11.disk-0-nvme");

        Assert.Equal(FindingStatus.Problem, finding.Status);
        Assert.Equal(Severity.Critical, finding.Severity);
        Assert.Contains(expected, finding.Current, StringComparison.Ordinal);
    }

    /// <summary>Cette alerte ne vaut que pour les SSD qui ont ce dispositif : elle reste un problème, sans être critique à elle seule.</summary>
    [Fact]
    public async Task A_failed_volatile_memory_backup_alone_is_not_critical()
    {
        var backup = (await Detect(Context(NvmeDisk(), "NTFS DisableDeleteNotify = 0"), Healthy with { CriticalWarning = 0x10 })).Single(f => f.Id == "M11.disk-0-nvme");
        var both = (await Detect(Context(NvmeDisk(), "NTFS DisableDeleteNotify = 0"), Healthy with { CriticalWarning = 0x18 })).Single(f => f.Id == "M11.disk-0-nvme");

        Assert.Equal((FindingStatus.Problem, Severity.High), (backup.Status, backup.Severity));
        Assert.Equal((FindingStatus.Problem, Severity.Critical), (both.Status, both.Severity));
    }

    [Fact]
    public async Task Data_errors_noted_by_the_drive_are_a_warning_with_their_own_advice()
    {
        async Task<Finding> LogAsync(NvmeHealthLog log) =>
            (await Detect(Context(NvmeDisk(), "NTFS DisableDeleteNotify = 0"), log)).Single(f => f.Id == "M11.disk-0-nvme");

        var errors = await LogAsync(Healthy with { MediaErrors = 12 });
        Assert.Equal((FindingStatus.Warning, Severity.Medium), (errors.Status, errors.Severity));
        Assert.Contains("sauvegarde à jour", errors.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("ventilation", errors.Advice, StringComparison.Ordinal);

        var hotToo = await LogAsync(Healthy with { MediaErrors = 12, CriticalWarning = 0x02 });
        Assert.Contains("sauvegarde à jour", hotToo.Advice, StringComparison.Ordinal);
        Assert.Contains("ventilation", hotToo.Advice, StringComparison.Ordinal);

        // Une alerte de température qui s'ajoute n'est plus la situation marquée ; une alerte qui passe ne la change pas.
        Assert.Null(Marked(errors).AcknowledgementFor(hotToo));
        Assert.NotNull(Marked(hotToo).AcknowledgementFor(errors));
        Assert.NotNull(Marked(errors).AcknowledgementFor(await LogAsync(Healthy with { MediaErrors = 12, PowerOnHours = 900 })));
        Assert.Null(Marked(errors).AcknowledgementFor(await LogAsync(Healthy with { MediaErrors = 13 })));
    }

    [Fact]
    public async Task Spare_under_the_drive_threshold_is_a_problem_even_without_the_bit()
    {
        var finding = (await Detect(Context(NvmeDisk(), "NTFS DisableDeleteNotify = 0"), Healthy with { AvailableSpare = 5 })).Single(f => f.Id == "M11.disk-0-nvme");

        Assert.Equal(FindingStatus.Problem, finding.Status);
    }

    [Fact]
    public async Task Temperature_alert_alone_is_a_warning_and_wear_over_100_is_information()
    {
        var hot = (await Detect(Context(NvmeDisk(), "NTFS DisableDeleteNotify = 0"), Healthy with { CriticalWarning = 0x02 })).Single(f => f.Id == "M11.disk-0-nvme");
        var worn = (await Detect(Context(NvmeDisk(), "NTFS DisableDeleteNotify = 0"), Healthy with { PercentageUsed = 104 })).Single(f => f.Id == "M11.disk-0-nvme");

        Assert.Equal(FindingStatus.Warning, hot.Status);
        Assert.Equal(FindingStatus.Info, worn.Status);
        Assert.Contains("pas une panne", worn.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_mark_on_the_nvme_log_ends_with_a_new_alert_or_a_new_error_only()
    {
        async Task<Finding> LogAsync(NvmeHealthLog log) =>
            (await Detect(Context(NvmeDisk(), "NTFS DisableDeleteNotify = 0"), log)).Single(f => f.Id == "M11.disk-0-nvme");

        var degraded = Healthy with { CriticalWarning = 0x04, MediaErrors = 2 };
        var preferences = Marked(await LogAsync(degraded));

        Assert.NotNull(preferences.AcknowledgementFor(await LogAsync(degraded with { TemperatureCelsius = 45, PowerOnHours = 900, DataUnitsWritten = 30_000_000, PercentageUsed = 4 })));
        Assert.Null(preferences.AcknowledgementFor(await LogAsync(degraded with { MediaErrors = 3 })));
        Assert.Null(preferences.AcknowledgementFor(await LogAsync(degraded with { CriticalWarning = 0x0C })));

        var spare = Marked(await LogAsync(Healthy with { AvailableSpare = 8 }));
        Assert.NotNull(spare.AcknowledgementFor(await LogAsync(Healthy with { AvailableSpare = 8, PowerOnHours = 900 })));
        Assert.Null(spare.AcknowledgementFor(await LogAsync(Healthy with { AvailableSpare = 5 })));

        var hot = Marked(await LogAsync(Healthy with { CriticalWarning = 0x02, TemperatureCelsius = 80 }));
        Assert.NotNull(hot.AcknowledgementFor(await LogAsync(Healthy with { CriticalWarning = 0x02, TemperatureCelsius = 82 })));
        Assert.Null(hot.AcknowledgementFor(await LogAsync(Healthy with { CriticalWarning = 0x06, TemperatureCelsius = 82 })));
    }

    [Fact]
    public async Task A_mark_on_the_counters_of_a_disk_ends_with_a_new_error_or_another_disk()
    {
        async Task<Finding> CountersAsync(byte wear, ulong errors, byte temperature, uint hours, string name = "CT500P2SSD8")
        {
            var disk = NvmeDisk();
            disk["FriendlyName"] = name;
            var row = Row(("DeviceId", "0"), ("Wear", wear), ("Temperature", temperature), ("ReadErrorsUncorrected", errors), ("PowerOnHours", hours));
            return (await Detect(Context(disk, trimOutput: FrenchTrimOn, reliability: row))).Single(f => f.Id == "M11.disk-0-reliability");
        }

        var errors = Marked(await CountersAsync(10, 3, 38, 12000));
        Assert.NotNull(errors.AcknowledgementFor(await CountersAsync(11, 3, 45, 12500)));
        Assert.NotNull(errors.AcknowledgementFor(await CountersAsync(85, 3, 38, 12000)));
        Assert.Null(errors.AcknowledgementFor(await CountersAsync(10, 4, 38, 12000)));
        Assert.Null(errors.AcknowledgementFor(await CountersAsync(10, 3, 38, 12000, "Autre SSD")));
    }

    [Fact]
    public async Task A_mark_on_processor_throttling_ends_when_alerts_double()
    {
        async Task<Finding> AlertsAsync(int count, int daysAgo)
        {
            var events = new FakeEventLogs();
            for (var i = 0; i < count; i++)
            {
                events.Add("System", HardwareHealthModule.ProcessorPowerProvider, HardwareHealthModule.FirmwareThrottlingEventId, Recent.AddDays(-daysAgo).AddMinutes(-i));
            }

            return (await Detect(Context(NvmeDisk(), trimOutput: FrenchTrimOn, events: events))).Single(f => f.Id == "M11.firmware-throttling");
        }

        var preferences = Marked(await AlertsAsync(4, 3));

        Assert.NotNull(preferences.AcknowledgementFor(await AlertsAsync(5, 1)));
        Assert.NotNull(preferences.AcknowledgementFor(await AlertsAsync(2, 1)));
        Assert.Null(preferences.AcknowledgementFor(await AlertsAsync(8, 1)));

        var three = Marked(await AlertsAsync(3, 3));
        Assert.NotNull(three.AcknowledgementFor(await AlertsAsync(4, 1)));
        Assert.NotNull(three.AcknowledgementFor(await AlertsAsync(5, 1)));
        Assert.Null(three.AcknowledgementFor(await AlertsAsync(6, 1)));
    }

    /// <summary>Un seul défaut s'écrit au singulier, sans « (s) ».</summary>
    [Theory]
    [InlineData(1UL, "1 erreur de lecture que le disque n'a pas pu corriger")]
    [InlineData(3UL, "3 erreurs de lecture que le disque n'a pas pu corriger")]
    public async Task Read_errors_agree_with_their_count(ulong errors, string expected)
    {
        var disk = Row(("DeviceId", "0"), ("FriendlyName", "Disque"), ("MediaType", (ushort)4), ("BusType", (ushort)11), ("HealthStatus", (ushort)0));
        var row = Row(("DeviceId", "0"), ("Wear", (byte)3), ("Temperature", (byte)38), ("ReadErrorsUncorrected", errors), ("PowerOnHours", 12000u));
        var finding = (await Detect(Context(disk, trimOutput: FrenchTrimOn, reliability: row))).Single(f => f.Id == "M11.disk-0-reliability");

        Assert.Contains(expected, finding.Advice, StringComparison.OrdinalIgnoreCase);

        // « Constaté » s'accorde aussi, et une marque posée sur l'ancien texte vaut toujours.
        Assert.Contains(errors == 1 ? "1 erreur de lecture non corrigée ·" : "3 erreurs de lecture non corrigées ·", finding.Current, StringComparison.Ordinal);
        Assert.DoesNotContain("(s)", finding.Current, StringComparison.Ordinal);
        Maus.Core.Preferences.UserPreferences Former(ulong count) => Maus.Core.Preferences.UserPreferences.Default with
        {
            Acknowledged = [new(finding.Id, $"usure 3 % · 38 °C · {count} erreur(s) de lecture non corrigée(s) · 12000 h de fonctionnement", DateTimeOffset.UnixEpoch, "fr")],
        };
        Assert.NotNull(Former(errors).AcknowledgementFor(finding));
        Assert.Null(Former(errors + 1).AcknowledgementFor(finding));
    }

    private static Maus.Core.Preferences.UserPreferences Marked(Finding finding)
    {
        Assert.True(finding.Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem);
        return Maus.Core.Preferences.UserPreferences.Default.Acknowledge(finding, DateTimeOffset.UnixEpoch);
    }

    [Fact]
    public async Task Unreadable_nvme_log_adds_no_finding()
    {
        Assert.DoesNotContain(await Detect(Context(NvmeDisk(), "NTFS DisableDeleteNotify = 0")), f => f.Id.EndsWith("-nvme", StringComparison.Ordinal));
    }

    private static FindingStatus Status(IReadOnlyList<Finding> findings, string id) => findings.Single(f => f.Id == id).Status;

    private static AuditContext Context(
        Dictionary<string, object?> disk,
        string trimOutput,
        Dictionary<string, object?>? reliability = null,
        FakeFiles? files = null,
        FakeEventLogs? events = null,
        HardwareProfile? hardware = null)
    {
        var cim = BaseCim(disk).Answer(
            HardwareHealthModule.ReliabilityQuery,
            CimScopes.Storage,
            reliability ?? Row(("DeviceId", disk["DeviceId"]), ("Wear", (byte)3), ("Temperature", (byte)38), ("TemperatureMax", (byte)70), ("ReadErrorsUncorrected", 0UL), ("PowerOnHours", 12000u)));
        return TestContext.Create(cim: cim, commands: Trim(trimOutput), files: files ?? Drive(), eventLogs: events, hardware: hardware);
    }

    private static FakeCim BaseCim(Dictionary<string, object?> disk) => new FakeCim()
        .Answer(HardwareHealthModule.DiskQuery, CimScopes.Storage, disk)
        .Answer(HardwareHealthModule.PartitionQuery, CimScopes.Storage,
            Row(("DiskNumber", 0u), ("DriveLetter", '\0')),
            Row(("DiskNumber", 0u), ("DriveLetter", 'C')))
        .Answer(DiskSetup.DiskQuery, CimScopes.Storage, Row(("Number", 0u), ("BusType", (ushort)17), ("Size", 500_107_862_016UL), ("IsBoot", true)))
        .Answer(HardwareHealthModule.MemoryQuery,
            Row(("Capacity", 8_589_934_592UL), ("ConfiguredClockSpeed", 3467u), ("Speed", 3467u), ("DeviceLocator", "ChannelA-DIMM1"), ("BankLabel", "BANK 1"), ("SMBIOSMemoryType", 26u)),
            Row(("Capacity", 8_589_934_592UL), ("ConfiguredClockSpeed", 3467u), ("Speed", 3467u), ("DeviceLocator", "ChannelB-DIMM1"), ("BankLabel", "BANK 3"), ("SMBIOSMemoryType", 26u)));

    private static Dictionary<string, object?> NvmeDisk() =>
        Row(("DeviceId", "0"), ("FriendlyName", "CT500P2SSD8"), ("MediaType", (ushort)4), ("BusType", (ushort)17), ("HealthStatus", (ushort)0), ("Size", 500_107_862_016UL), ("SpindleSpeed", 0u));

    private static FakeCommands Trim(string output) => new FakeCommands().Answer("fsutil.exe behavior query DisableDeleteNotify", output);

    private static FakeFiles Drive() => new FakeFiles().SetDrive(@"C:\", 125 * Gigabyte, 465 * Gigabyte);

    private static Dictionary<string, object?> Row(params (string Name, object? Value)[] values) =>
        values.ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase);
}
