using Maus.App.Appearance;
using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Follow;
using Maus.Core.Hardware;
using Maus.Core.Modules.M11Health;
using Maus.Core.Platform;
using Maus.Core.Simple;
using Maus.Core.Tests;

namespace Maus.App.Tests;

/// <summary>« Votre PC en un coup d'œil » : « Conforme » seulement pour ce qui a vraiment été contrôlé.</summary>
public class GlanceTests
{
    private static readonly HardwareProfile Hardware = new()
    {
        Cpu = new CpuInfo("Processeur d'essai", HardwareVendor.Amd, 8, 16),
        Gpus = [new GpuInfo("Carte d'essai", HardwareVendor.Nvidia, null, null, string.Empty, false)],
    };

    private static Finding Found(string id, FindingStatus status, string? current = null) => TestBench.Finding(id, status) with { Current = current };

    private static GlanceItem? Line(string label, params Finding[] findings) =>
        MainViewModel.BuildGlance(Hardware, findings).SingleOrDefault(item => item.Label == label);

    [Fact]
    public void An_identity_alone_is_an_information_not_a_pass()
    {
        var cpu = Line("Processeur", Found("M16.cpu", FindingStatus.Info));

        Assert.Equal("Info", cpu!.State);
        Assert.Equal(Tone.Grey, cpu.Tone);
        Assert.Equal("Conforme", Line("Processeur", Found("M16.cpu", FindingStatus.Info), Found("M08.intel-microcode", FindingStatus.Ok))!.State);
    }

    [Fact]
    public void An_unread_speed_is_not_a_pass_for_the_memory()
    {
        var memory = Line("Mémoire", Found("M10.capacity", FindingStatus.Info, "32 Go"), Found("M10.dual-channel", FindingStatus.Ok), Found("M10.xmp", FindingStatus.Unknown));

        Assert.Equal("Indéterminé", memory!.State);
    }

    [Fact]
    public void An_unread_hdr_says_nothing_about_the_graphics_card_but_a_screen_to_fix_does()
    {
        var driver = Found("M09.driver.a", FindingStatus.Ok);

        Assert.Equal("Conforme", Line("Carte graphique", driver, Found("M14.hdr.a", FindingStatus.Unknown))!.State);
        Assert.Equal("Optimisation possible", Line("Carte graphique", driver, Found("M14.refresh.a", FindingStatus.Improvable))!.State);
        Assert.Equal("Indéterminé", Line("Carte graphique", Found("M14.refresh.a", FindingStatus.Ok))!.State);
    }

    [Fact]
    public void The_memory_counts_its_voltage_only_when_it_deviates()
    {
        var capacity = Found("M10.capacity", FindingStatus.Info, "32 Go");
        var profile = Found("M10.xmp", FindingStatus.Ok);

        Assert.Equal("À surveiller", Line("Mémoire", capacity, profile, Found("M16.memory-voltage", FindingStatus.Warning))!.State);
        Assert.Equal("Conforme", Line("Mémoire", capacity, profile, Found("M16.memory-voltage", FindingStatus.Unknown))!.State);
        Assert.Equal("Indéterminé", Line("Mémoire", capacity, Found("M10.xmp", FindingStatus.Unknown), Found("M16.memory-voltage", FindingStatus.Ok))!.State);
    }

    [Fact]
    public async Task The_disks_show_the_windows_drive_read_by_the_health_module()
    {
        var disks = Line("Disques", await DetectDisksAsync(otherHealth: 0, otherCounters: true));

        Assert.Equal("Disque de Windows : SSD NVMe (Disque Un)", disks!.Value);
        Assert.Equal("Conforme", disks.State);
    }

    [Fact]
    public async Task Another_disk_to_replace_is_named_next_to_the_windows_drive()
    {
        var disks = Line("Disques", await DetectDisksAsync(otherHealth: 2, otherCounters: true));

        Assert.Equal("Disque de Windows : SSD NVMe (Disque Un) · À vérifier : Santé du disque Disque Deux", disks!.Value);
        Assert.Equal("Problème", disks.State);
    }

    [Fact]
    public async Task Another_disk_without_counters_is_said_unread_by_its_name()
    {
        var disks = Line("Disques", await DetectDisksAsync(otherHealth: 0, otherCounters: false));

        Assert.Equal("Disque de Windows : SSD NVMe (Disque Un) · Non lu : Erreurs et température du disque Disque Deux", disks!.Value);
        Assert.Equal("Indéterminé", disks.State);
    }

    /// <summary>Température et heures lues, mais pas les erreurs : le disque n'est pas « non lu ». Les trois écrans disent la même chose.</summary>
    [Fact]
    public async Task A_disk_without_its_error_counter_is_said_read_in_part()
    {
        var findings = await DetectDisksAsync(otherHealth: 0, otherCounters: true, otherReadErrors: null);
        var disks = Line("Disques", findings);

        Assert.Equal("Disque de Windows : SSD NVMe (Disque Un) · Lu en partie : Erreurs et température du disque Disque Deux", disks!.Value);
        Assert.Equal("Indéterminé", disks.State);

        const string reason = "Windows ne donne pas le nombre d'erreurs de lecture de ce disque : MAUS ne peut pas dire s'il va bien.";
        var counters = Assert.Single(findings, f => f.Id == "M11.disk-1-reliability");
        var results = new ModuleResult("M11", "Santé du matériel", findings, TimeSpan.Zero);
        var line = NewPartView.Line(PartCheck.From([results]).Single(c => c.Id == counters.Id));
        Assert.Equal($"{counters.Title} : {counters.Current}. {reason}", line);
        Assert.DoesNotContain("non lu à cet audit", line, StringComparison.Ordinal);

        var before = counters with { Status = FindingStatus.Problem };
        var answer = FindingRecheck.Sentence(FindingRecheck.Judge(before, results), before, restartPending: false);
        Assert.EndsWith(reason, answer, StringComparison.Ordinal);
        Assert.Contains(counters.Current!, answer, StringComparison.Ordinal);
    }

    [Fact]
    public void The_throttling_of_the_processor_says_nothing_about_the_disks()
    {
        var system = Found("M11.system-disk", FindingStatus.Ok, "SSD NVMe (Disque Un)");

        Assert.Equal("Conforme", Line("Disques", system, Found("M11.firmware-throttling", FindingStatus.Warning))!.State);
    }

    [Fact]
    public void Unread_disks_are_said_unread()
    {
        var disks = Line("Disques", Found("M11.disks", FindingStatus.Unknown), Found("M11.free-space", FindingStatus.Ok));

        Assert.Equal("Disque de Windows : non lu", disks!.Value);
        Assert.Equal("Indéterminé", disks.State);
        Assert.Null(Line("Disques"));
    }

    /// <summary>Un disque qui a des erreurs de lecture : la carte rouge de l'accueil simple, d'une phrase, commence par la sauvegarde.</summary>
    [Fact]
    public async Task The_simple_home_says_to_back_up_a_disk_with_read_errors()
    {
        var findings = await DetectDisksAsync(otherHealth: 0, otherCounters: true, otherReadErrors: 3);
        var disk = Assert.Single(findings, f => f is { Id: "M11.disk-1-reliability", Status: FindingStatus.Problem });
        var home = new SimpleHomeViewModel();

        home.ShowResults(Maus.Core.Simple.SimpleVerdict.From([new ModuleResult("M11", "Santé du matériel", [disk], TimeSpan.Zero)], null), string.Empty, DateTimeOffset.UnixEpoch, estimated: false);

        var row = Assert.Single(home.UrgentLines);
        Assert.StartsWith("Sauvegardez vos données importantes sans attendre", row.Advice, StringComparison.Ordinal);
        Assert.StartsWith(TestBench.Shown("Constaté : "), row.Why, StringComparison.Ordinal);
    }

    /// <summary>Vrais constats du module 11, avec de faux lecteurs : Windows sur un SSD NVMe sain, et un second disque.</summary>
    private static async Task<Finding[]> DetectDisksAsync(ushort otherHealth, bool otherCounters, ulong? otherReadErrors = 0)
    {
        const long gigabyte = 1024L * 1024 * 1024;
        List<Dictionary<string, object?>> counters = [Counters("0")];
        if (otherCounters)
        {
            counters.Add(Counters("1", otherReadErrors));
        }

        var cim = new FakeCim()
            .Answer(HardwareHealthModule.DiskQuery, CimScopes.Storage,
                Row(("DeviceId", "0"), ("FriendlyName", "Disque Un"), ("MediaType", (ushort)4), ("BusType", (ushort)17), ("HealthStatus", (ushort)0)),
                Row(("DeviceId", "1"), ("FriendlyName", "Disque Deux"), ("MediaType", (ushort)3), ("BusType", (ushort)11), ("HealthStatus", otherHealth)))
            .Answer(HardwareHealthModule.PartitionQuery, CimScopes.Storage, Row(("DiskNumber", 0u), ("DriveLetter", 'C')))
            .Answer(DiskSetup.DiskQuery, CimScopes.Storage, Row(("Number", 0u), ("BusType", (ushort)17), ("Size", 500_107_862_016UL), ("IsBoot", true)))
            .Answer(HardwareHealthModule.ReliabilityQuery, CimScopes.Storage, [.. counters]);
        var context = TestContext.Create(
            cim: cim,
            commands: new FakeCommands().Answer("fsutil.exe behavior query DisableDeleteNotify", "NTFS DisableDeleteNotify = 0  (Disabled)"),
            files: new FakeFiles().SetDrive(@"C:\", 200 * gigabyte, 400 * gigabyte));

        return [.. await new HardwareHealthModule(new NoNvmeLog()).DetectAsync(context, CancellationToken.None)];
    }

    private static Dictionary<string, object?> Counters(string deviceId, ulong? readErrors = 0) =>
        Row(("DeviceId", deviceId), ("Wear", (byte)3), ("Temperature", (byte)38), ("TemperatureMax", (byte)70), ("ReadErrorsUncorrected", readErrors));

    private static Dictionary<string, object?> Row(params (string Name, object? Value)[] values) =>
        values.ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase);

    /// <summary>Aucun journal NVMe : jamais le vrai disque de la machine de test.</summary>
    private sealed class NoNvmeLog : INvmeHealthReader
    {
        public NvmeHealthLog? Read(int diskNumber) => null;
    }
}
