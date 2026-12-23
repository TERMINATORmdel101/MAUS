using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

public class ProcessTests
{
    private static readonly SystemFolders Folders = new(@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\ProgramData");
    private static readonly DateTime Started = new(2026, 9, 25, 8, 0, 0, DateTimeKind.Utc);

    private sealed class FakeProcesses : IProcessSource
    {
        public List<RawProcess> Current { get; set; } = [];

        public Dictionary<int, double> Gpu { get; } = [];

        public IReadOnlyList<RawProcess> Read() => Current;

        public IReadOnlyDictionary<int, double> GpuPercentByPid() => Gpu;
    }

    private static ProcessSample Sample(string name, string? path, int pid = 100) =>
        new(pid, name, path, 0, 0, 0, 0, null, 1, Started);

    [Fact]
    public void Each_nvidia_card_serves_one_adapter_and_the_exact_name_comes_first()
    {
        var plain = new NvidiaGpuState { Name = "NVIDIA GeForce RTX 4070" };
        var ti = new NvidiaGpuState { Name = "NVIDIA GeForce RTX 4070 Ti" };
        List<NvidiaGpuState> cards = [plain, ti];
        string[] adapters = ["NVIDIA GeForce RTX 4070 Ti", "NVIDIA GeForce RTX 4070"];

        Assert.Same(ti, WindowsSensorSource.TakeCard(cards, "NVIDIA GeForce RTX 4070 Ti", adapters));
        Assert.Same(plain, WindowsSensorSource.TakeCard(cards, "NVIDIA GeForce RTX 4070", adapters));
        Assert.Null(WindowsSensorSource.TakeCard(cards, "NVIDIA GeForce RTX 4070", adapters));
    }

    /// <summary>Le pilote ne décrit qu'une des deux cartes : ses mesures ne passent pas à l'autre, même listée la première par Windows.</summary>
    [Fact]
    public void The_measures_of_a_card_never_go_to_another_one()
    {
        var plain = new NvidiaGpuState { Name = "NVIDIA GeForce RTX 3080" };
        List<NvidiaGpuState> cards = [plain];
        string[] adapters = ["NVIDIA GeForce RTX 3080 Ti", "NVIDIA GeForce RTX 3080"];

        Assert.Null(WindowsSensorSource.TakeCard(cards, adapters[0], adapters));
        Assert.Same(plain, WindowsSensorSource.TakeCard(cards, adapters[1], adapters));

        // Nom écrit autrement par Windows : le morceau de nom suffit encore, mais un nom vide ne désigne aucune carte.
        Assert.Same(plain, WindowsSensorSource.TakeCard([plain], "NVIDIA GeForce RTX 3080 (essai)", ["NVIDIA GeForce RTX 3080 (essai)"]));
        Assert.Null(WindowsSensorSource.TakeCard([new NvidiaGpuState { Name = "NVIDIA " }], "Carte d'essai", ["Carte d'essai"]));
    }

    [Fact]
    public void Gpu_percent_is_the_busiest_engine_type_of_a_process()
    {
        var percent = WindowsProcessSource.GpuPercentByPid(
        [
            ("pid_10_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 30),
            ("pid_10_luid_0x0_0x1_phys_0_eng_1_engtype_3D", 20),
            ("pid_10_luid_0x0_0x1_phys_0_eng_2_engtype_Copy", 40),
            ("pid_11_luid_0x0_0x1_phys_0_eng_3_engtype_VideoDecode", 5),
            ("autre chose", 99),
        ]);

        Assert.Equal(50, percent[10]);
        Assert.Equal(5, percent[11]);
        Assert.Equal(2, percent.Count);
    }

    [Fact]
    public void Monitor_turns_cumulative_counters_into_rates()
    {
        var clock = new DateTimeOffset(2026, 9, 25, 10, 0, 0, TimeSpan.Zero);
        var source = new FakeProcesses
        {
            Current = [new RawProcess(10, "game.exe", @"C:\Games\game.exe", TimeSpan.FromSeconds(10), 1000, 2000, 1_000_000, 1, Started)],
        };
        source.Gpu[10] = 75;
        var monitor = new ProcessMonitor(source, logicalProcessors: 4, () => clock);

        var first = monitor.Sample().Single();
        clock = clock.AddSeconds(2);
        source.Current = [new RawProcess(10, "game.exe", @"C:\Games\game.exe", TimeSpan.FromSeconds(14), 1000, 2000, 5_000_000, 1, Started)];
        var second = monitor.Sample().Single();

        Assert.Equal(0, first.CpuPercent);
        Assert.Equal(50, second.CpuPercent, precision: 3);
        Assert.Equal(2_000_000, second.IoBytesPerSecond, precision: 3);
        Assert.Equal(75, second.GpuPercent);
    }

    [Fact]
    public void Reused_process_id_is_not_mixed_with_the_old_process()
    {
        var clock = DateTimeOffset.UnixEpoch;
        var source = new FakeProcesses { Current = [new RawProcess(10, "a.exe", null, TimeSpan.FromSeconds(100), 0, 0, null, 1, Started)] };
        var monitor = new ProcessMonitor(source, 1, () => clock);
        monitor.Sample();
        clock = clock.AddSeconds(1);
        source.Current = [new RawProcess(10, "b.exe", null, TimeSpan.FromSeconds(1), 0, 0, null, 1, Started.AddMinutes(5))];

        Assert.Equal(0, monitor.Sample().Single().CpuPercent);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\svchost.exe", ProcessTrust.Windows)]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe", ProcessTrust.Installed)]
    [InlineData(@"C:\Users\x\AppData\Local\Discord\app-1.0\Discord.exe", ProcessTrust.UserFolder)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\a1b2\run.exe", ProcessTrust.Unusual)]
    [InlineData(@"C:\Users\x\Downloads\setup.exe", ProcessTrust.Unusual)]
    [InlineData(@"D:\Jeux\game.exe", ProcessTrust.Elsewhere)]
    [InlineData(@"C:\Windows\Temp\svchost.exe", ProcessTrust.Unusual)]
    [InlineData(@"C:\Windows\System32\Tasks\update.exe", ProcessTrust.Unusual)]
    [InlineData(@"C:\Windows\tracing\x.exe", ProcessTrust.Unusual)]
    public void Trust_depends_on_location(string path, ProcessTrust expected)
    {
        Assert.Equal(expected, ProcessRules.TrustOf(Sample("x.exe", path), Folders));
    }

    [Fact]
    public void A_location_that_was_read_is_never_said_unread()
    {
        Assert.Equal("Autre emplacement", ProcessRules.Describe(ProcessRules.TrustOf(Sample("x.exe", @"D:\Jeux\game.exe"), Folders)));
        Assert.Equal("Emplacement non lu", ProcessRules.Describe(ProcessRules.TrustOf(Sample("x.exe", null), Folders)));
    }

    [Theory]
    [InlineData("csrss.exe", false)]
    [InlineData("lsass", false)]
    [InlineData("svchost.exe", false)]
    [InlineData("chrome.exe", true)]
    public void Vital_processes_can_never_be_terminated(string name, bool allowed)
    {
        Assert.Equal(allowed, ProcessRules.CanTerminate(Sample(name, null), ownPid: 1).Allowed);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\svchost.exe", false)]
    [InlineData(@"C:\Windows\Temp\svchost.exe", true)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\lsass.exe", true)]
    [InlineData(@"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\MsMpEng.exe", false)]
    public void A_vital_name_only_protects_a_program_at_the_right_place(string path, bool allowed) =>
        Assert.Equal(allowed, ProcessRules.CanTerminate(Sample(Path.GetFileName(path), path), ownPid: 1, folders: Folders).Allowed);

    [Fact]
    public void Services_and_other_sessions_are_refused_with_a_reason()
    {
        var chrome = Sample("chrome.exe", @"C:\Program Files\Google\chrome.exe") with { SessionId = 0 };

        var (allowed, reason) = ProcessRules.CanTerminate(chrome, ownPid: 1, session: 2, folders: Folders);

        Assert.False(allowed);
        Assert.NotNull(reason);
        Assert.True(ProcessRules.CanTerminate(chrome with { SessionId = 2 }, ownPid: 1, session: 2, folders: Folders).Allowed);
    }

    [Fact]
    public void Windows_tells_the_owner_of_this_process() =>
        Assert.Equal(System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value, WindowsProcessSource.OwnerOf(Environment.ProcessId));

    [Fact]
    public void Maus_never_terminates_itself()
    {
        var (allowed, reason) = ProcessRules.CanTerminate(Sample("MAUS.exe", null, pid: 42), ownPid: 42);

        Assert.False(allowed);
        Assert.NotNull(reason);
    }

    [Fact]
    public void Web_search_escapes_the_query_for_each_engine()
    {
        var query = WebSearch.ForProcess("svchost.exe");

        Assert.Equal("\"svchost.exe\" processus Windows", query);
        Assert.StartsWith("https://duckduckgo.com/?q=%22svchost.exe%22", WebSearch.Build(SearchEngine.DuckDuckGo, query).AbsoluteUri, StringComparison.Ordinal);
        Assert.StartsWith("https://www.qwant.com/?q=", WebSearch.Build(SearchEngine.Qwant, query).AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public void The_declared_publisher_is_shown_and_an_unread_file_is_not_called_without_publisher()
    {
        var files = new FakeFiles()
            .AddFile(@"C:\Outils\a.exe").SetVersionInfo(@"C:\Outils\a.exe", " Éditeur SA ")
            .AddFile(@"C:\Outils\b.exe").SetVersionInfo(@"C:\Outils\b.exe", "  ")
            .AddFile(@"C:\Outils\d.exe").RefuseContent(@"C:\Outils\d.exe")
            .AddFile(@"\\nas\outils\c.exe").SetVersionInfo(@"\\nas\outils\c.exe", "Réseau");

        Assert.Equal("Éditeur SA", ProcessRules.DeclaredPublisher(@"C:\Outils\a.exe", files));
        Assert.Equal("non renseigné", ProcessRules.DeclaredPublisher(@"C:\Outils\b.exe", files));
        Assert.Equal("non lu", ProcessRules.DeclaredPublisher(@"C:\Outils\absent.exe", files));
        Assert.Equal("non lu", ProcessRules.DeclaredPublisher(@"\\nas\outils\c.exe", files));
        Assert.Equal("non lu", ProcessRules.DeclaredPublisher(@"C:\Outils\d.exe", files));
        Assert.Equal("non lu", ProcessRules.DeclaredPublisher(null, files));
    }

    [Fact]
    public void A_real_file_that_cannot_be_opened_is_not_read()
    {
        var files = new Maus.Core.Platform.LocalFileSystemReader();
        var file = Path.GetTempFileName();
        try
        {
            Assert.Equal("non renseigné", ProcessRules.DeclaredPublisher(file, files));

            // Ouvert ailleurs sans partage : le fichier se voit, son contenu est refusé.
            using var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.Equal("non lu", ProcessRules.DeclaredPublisher(file, files));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Catalog_explains_known_processes_with_or_without_extension()
    {
        var catalog = ProcessCatalog.Default;

        Assert.Equal("Windows", catalog.Explain("svchost").Category);
        Assert.Contains("onglet", catalog.Explain("chrome.exe").What, StringComparison.Ordinal);
        Assert.Equal("Non répertorié", catalog.Explain("inconnu123.exe").Category);
        Assert.Equal("Windows", catalog.Explain("ApplicationFrameHost.exe").Category);
        Assert.Equal("Windows", catalog.Explain("Idle").Category);
        Assert.Contains("0 % ici est normal", catalog.Explain("Idle").What, StringComparison.Ordinal);
        Assert.Equal("Prise en main à distance", catalog.Explain("AnyDesk.exe").Category);

        // Outils de commande : de Windows, sans rien dire de la commande lancée.
        Assert.All(["cmd.exe", "powershell.exe"], n => Assert.Equal("Windows", catalog.Explain(n).Category));
        Assert.All(["cmd.exe", "powershell.exe"], n => Assert.Contains("ne dit rien de la commande", catalog.Explain(n).What, StringComparison.Ordinal));
        Assert.All(
            ["amd3dvcacheSvc.exe", "amd3dvcacheUser.exe", "AmdPpkgSvc.exe", "AmdAppCompatSvc.exe", "atiesrxx.exe"],
            n => Assert.Equal("Pilotes et matériel", catalog.Explain(n).Category));
        Assert.All(["XboxPcAppFT.exe", "XboxService.exe"], n => Assert.Equal("Jeux", catalog.Explain(n).Category));
        Assert.All(["DefenderAiPlatformHost.exe", "DefenderSessionHelper.exe"], n => Assert.Equal("Sécurité", catalog.Explain(n).Category));

        // Ce qui s'installe hors du dossier de Windows n'est pas dans sa famille.
        Assert.All(["olk.exe", "Copilot.exe", "WindowsTerminal.exe", "MicrosoftEdgeUpdate.exe", "GameInputRedistService.exe"], n => Assert.NotEqual("Windows", catalog.Find(n)!.Category));
        var names = catalog.Entries.SelectMany(e => e.Names).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Slowness_diagnosis_ranks_the_main_causes()
    {
        var samples = Enumerable.Range(0, 60).Select(i => new SensorSnapshot
        {
            At = DateTimeOffset.UnixEpoch.AddSeconds(i),
            CpuPercent = 95,
            MemoryUsedBytes = 90,
            MemoryTotalBytes = 100,
            DiskActivePercent = 20,
        }).ToList();
        ProcessSample[] processes = [new(7, "chrome.exe", null, 60, 1, 3L << 30, 0, null, 1, Started), new(8, "idle.exe", null, 1, 1, 1, 0, null, 1, Started)];

        var causes = SlownessDiagnosis.Analyze(samples, processes, ProcessCatalog.Default);

        Assert.Equal(2, causes.Count);
        Assert.Contains("processeur", causes[0].Title, StringComparison.Ordinal);
        Assert.Contains("chrome.exe", causes[0].Explanation, StringComparison.Ordinal);
        Assert.Equal("M10", causes[1].ModuleId);
        Assert.Equal([SlownessKind.Cpu, SlownessKind.Memory], causes.Select(c => c.Kind));
    }

    [Theory]
    [InlineData("svchost.exe", @"C:\Users\x\AppData\Roaming\svchost.exe", true)]
    [InlineData("svchost.exe", @"C:\Windows\Temp\svchost.exe", true)]
    [InlineData("lsass.exe", @"D:\Outils\lsass.exe", true)]
    [InlineData("MsMpEng.exe", @"C:\Users\x\AppData\Local\MsMpEng.exe", true)]
    [InlineData("cmd.exe", @"C:\Users\x\Documents\cmd.exe", true)]
    [InlineData("powershell.exe", @"C:\Users\x\AppData\Local\powershell.exe", true)]
    [InlineData("DefenderSessionHelper.exe", @"C:\Users\x\AppData\Local\DefenderSessionHelper.exe", true)]
    [InlineData("cmd.exe", @"C:\Windows\SysWOW64\cmd.exe", false)]
    [InlineData("powershell.exe", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", false)]
    [InlineData("DefenderSessionHelper.exe", @"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\DefenderSessionHelper.exe", false)]
    [InlineData("svchost.exe", @"C:\Windows\System32\svchost.exe", false)]
    [InlineData("svchost.exe", null, false)]
    [InlineData("Registry", "Registry", false)]
    [InlineData("MsMpEng.exe", @"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\MsMpEng.exe", false)]
    [InlineData("Widgets.exe", @"C:\Program Files\WindowsApps\Widgets\Widgets.exe", false)]
    [InlineData("vgc.exe", @"D:\Riot Vanguard\vgc.exe", false)]
    [InlineData("Discord.exe", @"C:\Users\x\AppData\Local\Discord\Discord.exe", false)]
    [InlineData("inconnu123.exe", @"C:\Users\x\AppData\Roaming\inconnu123.exe", false)]
    public void A_windows_name_is_only_explained_as_windows_at_its_place(string name, string? path, bool misplaced)
    {
        var catalog = ProcessCatalog.Default;
        var process = Sample(name, path);

        var (category, what) = catalog.Explain(process, Folders);

        Assert.Equal(misplaced, ProcessRules.IsMisplacedWindowsName(process, Folders, catalog));
        Assert.Equal(misplaced, what.Contains("pas à sa place", StringComparison.Ordinal));
        Assert.Equal(misplaced ? "Non répertorié" : catalog.Explain(name).Category, category);
    }

    [Theory]
    [InlineData(@"C:\Users\x\AppData\Roaming\svchost.exe", false)]
    [InlineData(@"C:\Windows\System32\svchost.exe", true)]
    [InlineData(null, true)]
    public void Slowness_diagnosis_looks_at_the_location_of_the_busiest_program(string? path, bool explainedAsWindows)
    {
        var samples = new[] { new SensorSnapshot { At = DateTimeOffset.UnixEpoch, CpuPercent = 95 } };
        ProcessSample[] processes = [Sample("svchost.exe", path) with { CpuPercent = 60 }];

        var cause = SlownessDiagnosis.Analyze(samples, processes, ProcessCatalog.Default, folders: Folders).Single();

        Assert.Equal(explainedAsWindows, cause.Explanation.Contains("Hôte de services", StringComparison.Ordinal));
        Assert.Equal(!explainedAsWindows, cause.Explanation.Contains("votre antivirus", StringComparison.Ordinal));
    }

    private static ProcessSample Part(string name, string? path, int pid, double cpu = 0, long megabytes = 0, double io = 0) =>
        Sample(name, path, pid) with { CpuPercent = cpu, PrivateBytes = megabytes << 20, IoBytesPerSecond = io };

    [Fact]
    public void The_processes_of_a_program_are_added_up_and_shared_hosts_stay_apart()
    {
        static List<(string Name, int Count)> Groups(params ProcessSample[] processes) => [.. ProcessGroups.Of(processes).Select(g => (g.Name, g.Count))];

        var app = Assert.Single(ProcessGroups.Of([Part("app.exe", @"C:\App\app.exe", 1, 5, 100, 10), Part("APP.EXE", @"C:\APP\APP.EXE", 2, 7, 200, 20)]));
        Assert.Equal((2, 12.0, 300L << 20, 30.0), (app.Count, app.CpuPercent, app.PrivateBytes, app.IoBytesPerSecond));

        // Chemin non lu : le nom suffit. Même nom à deux endroits : deux programmes.
        Assert.Equal([("a.exe", 2)], Groups(Part("a.exe", null, 1), Part("a.exe", null, 2)));
        Assert.Equal([("a.exe", 1), ("a.exe", 1)], Groups(Part("a.exe", @"C:\Un\a.exe", 1), Part("a.exe", @"C:\Deux\a.exe", 2)));

        // Un même fichier pour des travaux sans rapport.
        foreach (var host in new[] { "svchost.exe", "msedgewebview2.exe", "dotnet.exe", "node", "RuntimeBroker.exe", "pythonw.exe", "WmiPrvSE.exe" })
        {
            Assert.Equal([(host, 1), (host, 1)], Groups(Part(host, @"C:\Commun\" + host, 1), Part(host, @"C:\Commun\" + host, 2)));
        }
    }

    [Fact]
    public void Slowness_diagnosis_names_the_whole_program_and_not_its_biggest_process()
    {
        var samples = new[] { new SensorSnapshot { At = DateTimeOffset.UnixEpoch, CpuPercent = 95, MemoryUsedBytes = 95, MemoryTotalBytes = 100, DiskActivePercent = 95 } };
        string Explanation(string module, params ProcessSample[] processes) =>
            SlownessDiagnosis.Analyze(samples, processes, ProcessCatalog.Default, folders: Folders).Single(c => c.ModuleId == module).Explanation;

        ProcessSample[] many = [.. Enumerable.Range(1, 8).Select(i => Part("chrome.exe", @"C:\Program Files\Google\chrome.exe", i, 6, 256, 500_000))];
        var alone = Part("seul.exe", @"C:\Seul\seul.exe", 50, 15, 1024, 900_000);

        // Aucun processus n'atteint 20 % à lui seul, le programme si.
        Assert.Contains("Le plus gourmand : chrome.exe (48 % en 8 processus) — Google Chrome.", Explanation("M12", [.. many, alone]), StringComparison.Ordinal);
        Assert.Contains("Le plus gourmand : chrome.exe (2,0 Go en 8 processus).", Explanation("M10", [.. many, alone]), StringComparison.Ordinal);
        Assert.Contains("chrome.exe (", Explanation("M11", [.. many, alone]), StringComparison.Ordinal);
        Assert.Contains("en 8 processus", Explanation("M11", [.. many, alone]), StringComparison.Ordinal);

        // Un seul processus : la phrase ne compte rien.
        var big = alone with { PrivateBytes = 3L << 30 };
        Assert.Contains("Le plus gourmand : seul.exe (3,0 Go).", Explanation("M10", [.. many, big]), StringComparison.Ordinal);
    }

    [Fact]
    public void Processor_at_its_limit_is_a_cause()
    {
        var samples = new[] { new SensorSnapshot { At = DateTimeOffset.UnixEpoch, CpuPercent = 5, CpuTemperatureC = 95, CpuTjMaxC = 95 } };

        var cause = SlownessDiagnosis.Analyze(samples, [], ProcessCatalog.Default).Single();

        Assert.Contains("95 °C sur 95 °C", cause.Title, StringComparison.Ordinal);
        Assert.Equal("M11", cause.ModuleId);
    }

    [Fact]
    public void Manufacturer_limit_serves_when_the_processor_gives_none()
    {
        var samples = new[] { new SensorSnapshot { At = DateTimeOffset.UnixEpoch, CpuPercent = 5, CpuTemperatureC = 90 } };

        Assert.Contains("90 °C sur 90 °C", SlownessDiagnosis.Analyze(samples, [], ProcessCatalog.Default, 90).Single().Title, StringComparison.Ordinal);
        Assert.Equal(0, SlownessDiagnosis.Analyze(samples, [], ProcessCatalog.Default).Single().Weight);
    }

    [Fact]
    public void Motherboard_zone_alone_is_never_called_overheating()
    {
        var samples = new[] { new SensorSnapshot { At = DateTimeOffset.UnixEpoch, CpuPercent = 5, ThermalZoneC = 99 } };

        Assert.Equal(0, SlownessDiagnosis.Analyze(samples, [], ProcessCatalog.Default).Single().Weight);
    }

    private static List<SensorSnapshot> Minute(double c, double d) =>
        [.. Enumerable.Range(0, 60).Select(i => new SensorSnapshot
        {
            At = DateTimeOffset.UnixEpoch.AddSeconds(i),
            CpuPercent = 5,
            DiskActivePercent = Math.Max(c, d),
            Disks = [new("0 C:", c), new("1 D:", d)],
        })];

    [Fact]
    public void A_saturated_disk_is_named_even_beside_an_idle_one()
    {
        var cause = SlownessDiagnosis.Analyze(Minute(100, 0), [], ProcessCatalog.Default).Single();

        Assert.Equal("Le disque C: est saturé (100 % d'activité)", cause.Title);
        Assert.Equal("M11", cause.ModuleId);
    }

    [Fact]
    public void Two_half_busy_disks_are_not_a_saturated_disk()
    {
        Assert.Equal(0, SlownessDiagnosis.Analyze(Minute(50, 50), [], ProcessCatalog.Default).Single().Weight);

        // L'un puis l'autre, une seconde sur deux : chacun n'est occupé que la moitié du temps.
        var turns = Minute(100, 0).Zip(Minute(0, 100), (a, b) => a.At.Second % 2 == 0 ? a : b).ToList();
        Assert.Equal(0, SlownessDiagnosis.Analyze(turns, [], ProcessCatalog.Default).Single().Weight);
    }

    [Fact]
    public void Each_physical_disk_is_read_apart_from_the_average_of_all()
    {
        var disks = WindowsSensorSource.Activity([("1 D: E:", 100), ("0 C:", 0), ("2", 130), ("_Total", 50)]);

        Assert.Equal([new("0 C:", 100), new("1 D: E:", 0), new("2", 0)], disks);
        Assert.Equal(["C:", "D: E:", "n° 2"], disks.Select(d => d.Label()));
    }

    [Fact]
    public void An_unread_graphics_load_is_said_and_never_counts_as_an_idle_card()
    {
        static GpuSensor Card(string name, double? load) => new(name, load, null, null, null, null, null, null, null, null);
        static SensorSnapshot[] With(params GpuSensor[] cards) =>
            [new SensorSnapshot { At = DateTimeOffset.UnixEpoch, CpuPercent = 5, DiskActivePercent = 2, Gpus = cards }];

        Assert.Contains("n'a pas pu être lue", SlownessDiagnosis.UnreadGraphicsNote(With()), StringComparison.Ordinal);
        Assert.Null(SlownessDiagnosis.UnreadGraphicsNote(With(Card("Carte A", 3))));
        var note = SlownessDiagnosis.UnreadGraphicsNote(With(Card("Carte A", 3), Card("Carte B", null)));
        Assert.EndsWith(": Carte B.", note, StringComparison.Ordinal);

        // Une mesure manquée de temps en temps ne fait pas passer la carte pour non lue.
        Assert.Null(SlownessDiagnosis.UnreadGraphicsNote([.. With(Card("Carte A", null)), .. With(Card("Carte A", 3))]));

        // Une carte non lue ne cache pas celle qui est à pleine charge, et ne crée pas de cause à elle seule.
        Assert.Equal("M09", SlownessDiagnosis.Analyze(With(Card("Carte A", 100), Card("Carte B", null)), [], ProcessCatalog.Default).Single().ModuleId);
        Assert.Equal(0, SlownessDiagnosis.Analyze(With(Card("Carte B", null)), [], ProcessCatalog.Default).Single().Weight);
    }

    private static List<SensorSnapshot> CardsMinute(Func<int, IEnumerable<(string Name, double? Load)>> cards) =>
        [.. Enumerable.Range(0, 60).Select(i => new SensorSnapshot
        {
            At = DateTimeOffset.UnixEpoch.AddSeconds(i),
            CpuPercent = 5,
            DiskActivePercent = 2,
            Gpus = [.. cards(i).Select(c => new GpuSensor(c.Name, c.Load, null, null, null, null, null, null, null, null))],
        })];

    [Fact]
    public void A_busy_graphics_card_is_named_even_beside_an_idle_one()
    {
        static SlownessCause Cause(Func<int, IEnumerable<(string, double?)>> cards) => SlownessDiagnosis.Analyze(CardsMinute(cards), [], ProcessCatalog.Default).Single();

        Assert.Equal("La carte graphique Carte B est à pleine charge (100 %)", Cause(_ => [("Carte A", 0), ("Carte B", 100)]).Title);

        // Une seule carte : inutile de la nommer.
        Assert.Equal("La carte graphique est à pleine charge (100 %)", Cause(_ => [("Carte A", 100)]).Title);

        // Deux cartes identiques : l'une à pleine charge, l'autre au repos, ne font pas deux cartes à moitié occupées.
        Assert.Equal("La carte graphique Carte A est à pleine charge (100 %)", Cause(_ => [("Carte A", 0), ("Carte A", 100)]).Title);
    }

    [Fact]
    public void A_graphics_card_is_judged_on_its_own_average_of_the_minute()
    {
        static double Weight(Func<int, IEnumerable<(string, double?)>> cards) => SlownessDiagnosis.Analyze(CardsMinute(cards), [], ProcessCatalog.Default).Single().Weight;

        // L'une puis l'autre, une seconde sur deux : chacune n'est occupée que la moitié du temps.
        Assert.Equal(0, Weight(i => [("Carte A", i % 2 == 0 ? 100 : 0), ("Carte A", i % 2 == 0 ? 0 : 100)]));

        // Une carte absente d'une mesure ne fait pas de l'autre une troisième carte, jugée sur cette seule mesure.
        Assert.Equal(0, Weight(i => i == 30 ? [("Carte B", 100)] : [("Carte A", 0), ("Carte B", 10)]));

        // Une charge non lue ne compte ni comme du repos, ni comme une charge.
        Assert.Equal(100, Weight(i => [("Carte A", null), ("Carte B", i % 2 == 0 ? 100 : null)]));
        Assert.Equal(0, Weight(_ => [("Carte A", null), ("Carte B", 10)]));
    }

    [Fact]
    public void Without_any_measure_the_diagnosis_never_says_that_all_is_well()
    {
        var cause = SlownessDiagnosis.Analyze([], [], ProcessCatalog.Default).Single();

        Assert.Equal("Processeur ou disque illisibles", cause.Title);
    }

    [Fact]
    public void A_minute_measured_in_part_only_never_says_that_all_is_well()
    {
        var minute = Minute(5, 5);
        var end = DateTimeOffset.UnixEpoch.AddSeconds(60);
        string Title(IEnumerable<SensorSnapshot> samples) => SlownessDiagnosis.Analyze([.. samples], [], ProcessCatalog.Default, endedAt: end).Single().Title;

        Assert.Equal("Aucune surcharge pendant la mesure", Title(minute));
        // Une mesure ratée de temps en temps, ou l'intervalle le plus lent : la minute reste couverte.
        Assert.Equal("Aucune surcharge pendant la mesure", Title(minute.Where((_, i) => i % 5 == 4)));

        Assert.Equal("Mesure trop incomplète pour conclure", Title(minute.Take(3)));
        Assert.Contains("12 s", SlownessDiagnosis.IncompleteNote([.. minute.Take(3)], end), StringComparison.Ordinal);
        Assert.Null(SlownessDiagnosis.IncompleteNote(minute, end));

        // Une cause vue reste dite.
        Assert.Contains("saturé", Title(Minute(100, 0).Take(3)), StringComparison.Ordinal);
    }

    /// <summary>Un programme qui boucle ne prend souvent qu'un cœur, 6 % du total sur 16 : seule la durée le montre.</summary>
    [Theory]
    [InlineData(6.2, 30, 30, true)]
    [InlineData(6.2, 23, 30, true)]
    [InlineData(6.2, 15, 15, true)]
    [InlineData(25, 30, 30, true)]
    [InlineData(3, 30, 30, false)] // la moitié d'un cœur
    [InlineData(6.2, 10, 30, false)] // un pic trop court
    [InlineData(6.2, 14, 14, false)] // trop peu de relevés pour juger
    public void A_program_that_keeps_one_core_busy_is_named_when_nothing_else_is(double cpu, int busy, int readings, bool named)
    {
        List<IReadOnlyList<ProcessSample>> minute =
        [
            .. Enumerable.Range(0, readings).Select(i => (IReadOnlyList<ProcessSample>)
            [
                Part("", null, 0, 90), // le temps libre du processeur
                Part("MAUS.exe", @"C:\MAUS\MAUS.exe", 5, 20),
                Part("MAUS.exe", @"C:\MAUS\MAUS.exe", 6, 20), // son moteur
                Part("bloque.exe", @"C:\Essai\bloque.exe", 7, i < busy ? cpu : 0),
                Part("calme.exe", @"C:\Essai\calme.exe", 8, 1),
            ]),
        ];
        SlownessCause Cause(IReadOnlyCollection<SensorSnapshot> samples) => SlownessDiagnosis.Analyze(samples, minute[^1], ProcessCatalog.Default, folders: Folders,
            processReadings: minute, logicalProcessors: 16, ownPid: 5)[0];

        var cause = Cause(Minute(5, 5));
        Assert.Equal(named ? "Un programme occupe le processeur presque sans arrêt : bloque.exe" : "Aucune surcharge pendant la mesure", cause.Title);
        if (named)
        {
            // Aucun module à ouvrir, aucune action à faire en premier : MAUS constate, sans proposer d'arrêter ce programme.
            Assert.Equal((null, null), (cause.ModuleId, cause.Kind));
            Assert.DoesNotContain("arrêtez", cause.Explanation, StringComparison.Ordinal);
            Assert.DoesNotContain("fermez", cause.Explanation, StringComparison.Ordinal);
        }

        // Une autre cause est trouvée, ou le processeur n'a pas été lu : ce programme n'est pas cité.
        Assert.StartsWith("Le disque C: est saturé", Cause(Minute(100, 0)).Title, StringComparison.Ordinal);
        Assert.StartsWith("Processeur ou disque illisibles", Cause([.. Minute(5, 5).Select(s => s with { CpuPercent = null })]).Title, StringComparison.Ordinal);
        Assert.Contains("90 % d'un cœur", SlownessDiagnosis.ThresholdNote, StringComparison.Ordinal);
    }

    /// <summary>La personne apprend ce qu'est ce programme ; un nom de Windows hors de sa place n'est jamais présenté comme normal.</summary>
    [Theory]
    [InlineData("MsMpEng.exe", null, "L'antivirus Microsoft Defender.", true)]
    [InlineData("System", null, "Le noyau de Windows", true)]
    [InlineData("svchost.exe", @"C:\Windows\System32\svchost.exe", "Hôte de services", true)]
    [InlineData("svchost.exe", @"C:\Users\x\AppData\Roaming\svchost.exe", "Ce programme porte le nom d'un composant de Windows, mais il n'est pas à sa place habituelle", false)]
    [InlineData("inconnu.exe", @"C:\Essai\inconnu.exe", "Dans au moins trois relevés", true)]
    public void The_program_that_keeps_one_core_busy_is_explained(string name, string? path, string start, bool normal)
    {
        // L'emplacement manque au premier relevé : il est repris d'un autre.
        List<IReadOnlyList<ProcessSample>> minute = [.. Enumerable.Range(0, 30).Select(i => (IReadOnlyList<ProcessSample>)[Part(name, i == 0 ? null : path, 7, 6.2)])];

        var cause = SlownessDiagnosis.Analyze(Minute(5, 5), minute[^1], ProcessCatalog.Default, folders: Folders, processReadings: minute, logicalProcessors: 16, ownPid: 5).Single();

        Assert.Equal("Un programme occupe le processeur presque sans arrêt : " + name, cause.Title);
        Assert.StartsWith(start, cause.Explanation, StringComparison.Ordinal);
        Assert.Contains("il prenait l'équivalent d'un cœur du processeur", cause.Explanation, StringComparison.Ordinal);
        Assert.Equal(normal, cause.Explanation.Contains("C'est normal pour", StringComparison.Ordinal));
        Assert.Equal(!normal, cause.Explanation.Contains("votre antivirus", StringComparison.Ordinal));
    }

    [Fact]
    public void Calm_pc_gets_a_reassuring_answer()
    {
        var samples = new[] { new SensorSnapshot { At = DateTimeOffset.UnixEpoch, CpuPercent = 5, DiskActivePercent = 2 } };

        var cause = SlownessDiagnosis.Analyze(samples, [], ProcessCatalog.Default).Single();

        Assert.Equal(0, cause.Weight);
    }
}
