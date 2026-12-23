using Maus.Core.Hardware;
using Maus.Core.Modules.M09Gpu;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M09Gpu;

public class GpuDriverModuleTests
{
    private const string VideoControllerQuery = HardwareProfileBuilder.VideoControllerQuery;
    private const string NvidiaQuery = "nvidia-smi --query-gpu=pci.bus_id,driver_version,name --format=csv,noheader";
    private const string NvidiaMemory = "nvidia-smi -q -d MEMORY";
    private const string NvidiaPcie = "nvidia-smi --query-gpu=pci.bus_id,pcie.link.width.current,pcie.link.width.max --format=csv,noheader";
    private const string Rtx2080Ti = @"PCI\VEN_10DE&DEV_1E04&SUBSYS_86751043&REV_A1\4&F71F481&0&0008";
    private const string Rtx4070 = @"PCI\VEN_10DE&DEV_2786&SUBSYS_00000000&REV_A1\4&1&0&0008";
    private const string Rx6800 = @"PCI\VEN_1002&DEV_73BF&SUBSYS_00000000&REV_C1\6&1&0&00000019";
    private const string Uhd630 = @"PCI\VEN_8086&DEV_3E92&SUBSYS_00000000&REV_00\3&11583659&0&10";

    // Cartes simulées de VMware et de VirtualBox : https://pci-ids.ucw.cz, 15AD:0405 et 80EE:BEEF.
    private const string VmwareSvga = @"PCI\VEN_15AD&DEV_0405&SUBSYS_040515AD&REV_00\3&61AAA01&0&78";
    private const string VirtualBoxDisplay = @"PCI\VEN_80EE&DEV_BEEF&SUBSYS_040515AD&REV_00\3&267A616A&0&10";
    private const string AmdDriverKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0002";

    private static readonly DateTime Recent = new(2026, 9, 17);

    /// <summary>
    /// Liste figée, propre à ces tests : la mise à jour mensuelle de <c>m09-gpu-drivers.json</c> n'y touche pas. Ce que les tests
    /// attendent (versions, dates) se déduit d'elle. La liste livrée a ses propres tests (<see cref="GpuParsersTests"/>).
    /// </summary>
    private static readonly GpuDriverCatalog Frozen = new()
    {
        CheckedOn = new DateOnly(2026, 9, 20),
        Branches =
        [
            Branch("nvidia-game-ready", HardwareVendor.Nvidia, @"GeForce\s+RTX", DriverVersionScheme.NvidiaMarketing, "621.47", new DateOnly(2026, 9, 18), "https://www.nvidia.com/fr-fr/drivers/"),
            Branch("amd-adrenalin-rdna1-2", HardwareVendor.Amd, @"RX\s*6[4-9]\d0", DriverVersionScheme.AmdSoftware, "26.9.1", new DateOnly(2026, 9, 15), "https://www.amd.com/fr/support/download/drivers.html"),
            Branch("intel-7-10", HardwareVendor.Intel, @"UHD\s*Graphics\s*6[0-3]\d", DriverVersionScheme.WindowsDriver, "31.0.101.2145", new DateOnly(2026, 9, 1), "https://www.intel.com/content/www/us/en/download/776137/intel-7th-10th-gen-processor-graphics-windows.html"),
        ],
        ResizableBarCapable = new Dictionary<string, string> { ["Nvidia"] = @"RTX\s*(30[5-9]0|40[5-9]0|50[5-9]0)", ["Amd"] = @"RX\s*6[4-9]\d0" },
        FrameGenerationPattern = @"RTX\s*(40[5-9]0|50[5-9]0)",
    };

    private static readonly GpuDriverBranch GameReady = Frozen.Branches[0];

    private static GpuDriverBranch Branch(string id, HardwareVendor vendor, string pattern, DriverVersionScheme scheme, string version, DateOnly released, string url) => new()
    {
        Id = id,
        Vendor = vendor,
        Label = "GeForce Game Ready",
        NamePattern = pattern,
        Scheme = scheme,
        LatestVersion = version,
        ReleasedOn = released,
        DownloadUrl = url,
    };

    /// <summary>Version Windows d'un pilote NVIDIA (621.47 devient 32.0.16.2147).</summary>
    private static string NvidiaWindowsVersion(string marketing) => $"32.0.1{marketing[0]}.{marketing[1..3]}{marketing[4..]}";

    [Fact]
    public async Task Up_to_date_nvidia_card_on_full_link_is_compliant()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 2080 Ti", Rtx2080Ti, NvidiaWindowsVersion(GameReady.LatestVersion), Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx2080Ti, width: 16, maxWidth: 16, bus: 1);
        cim.Answer(GpuDriverModule.PciDevicesQuery, PciDevice(Rtx2080Ti, "0300", 0));
        var commands = new FakeCommands()
            .Answer(NvidiaQuery, $"00000000:01:00.0, {GameReady.LatestVersion}, NVIDIA GeForce RTX 2080 Ti\r\n")
            .Answer(NvidiaMemory, MemoryOutput("00000000:01:00.0", 256));
        var scheduling = new FakeScheduling(new GpuSchedulingInfo(0x10DE, 0x1E04, Supported: true, Enabled: true));

        var findings = await Detect(TestContext.Create(cim: cim, commands: commands), scheduling);

        Assert.Equal(FindingStatus.Ok, Get(findings, "M09.basic-display-driver").Status);
        var driver = Get(findings, "M09.driver.nvidia");
        Assert.Equal(FindingStatus.Ok, driver.Status);
        Assert.StartsWith($"{GameReady.LatestVersion} (numéro du pilote dans Windows : {NvidiaWindowsVersion(GameReady.LatestVersion)})", driver.Current, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M09.pcie-link.nvidia").Status);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M09.hags").Status);
        Assert.Null(Get(findings, "M09.hags").SettingsPage);
        Assert.Equal(FindingStatus.Info, Get(findings, "M09.resizable-bar.nvidia").Status);
        // Absente de la liste des cartes compatibles connues : MAUS ne l'affirme pas incompatible.
        Assert.Contains("MAUS ne sait pas", Get(findings, "M09.resizable-bar.nvidia").Current, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Info, Get(findings, "M09.windows-update-drivers").Status);
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable);
    }

    [Fact]
    public async Task Old_catalog_cannot_say_up_to_date_forever()
    {
        // Même pilote « à jour », mais la liste a un jour de trop au moment de l'audit.
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 2080 Ti", Rtx2080Ti, NvidiaWindowsVersion(GameReady.LatestVersion), Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx2080Ti, width: 16, maxWidth: 16, bus: 1);
        var commands = new FakeCommands()
            .Answer(NvidiaQuery, $"00000000:01:00.0, {GameReady.LatestVersion}, NVIDIA GeForce RTX 2080 Ti\r\n")
            .Answer(NvidiaMemory, MemoryOutput("00000000:01:00.0", 256));
        var scheduling = new FakeScheduling(new GpuSchedulingInfo(0x10DE, 0x1E04, Supported: true, Enabled: true));
        var later = new DateTimeOffset(Frozen.CheckedOn.AddDays(Frozen.CatalogMaxAgeDays + 1).ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(1));

        var findings = await Detect(TestContext.Create(cim: cim, commands: commands, now: later), scheduling);

        var driver = Get(findings, "M09.driver.nvidia");
        Assert.Equal(FindingStatus.Info, driver.Status);
        Assert.Contains("Le catalogue de MAUS date du", driver.Explanation, StringComparison.Ordinal);
        Assert.Contains("nvidia.com", driver.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Old_nvidia_driver_is_improvable_with_official_link()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 2080 Ti", Rtx2080Ti, "31.0.15.3598", new DateTime(2023, 6, 1), "oem12.inf"));

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        var driver = Get(findings, "M09.driver.nvidia");
        Assert.Equal(FindingStatus.Improvable, driver.Status);
        Assert.StartsWith("535.98", driver.Current, StringComparison.Ordinal);
        Assert.Contains("nvidia.com", driver.Advice, StringComparison.Ordinal);
        Assert.Contains("Restaurer le pilote", driver.Advice, StringComparison.Ordinal);
    }

    /// <summary>Une marque posée à l'ouest de Greenwich portait la veille de la date du pilote : elle vaut toujours pour ce pilote.</summary>
    [Fact]
    public async Task A_mark_with_the_day_before_still_holds_for_the_same_driver()
    {
        async Task<Finding> DriverAsync(DateTime date, int offset)
        {
            var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 2080 Ti", Rtx2080Ti, "31.0.15.3598", date, "oem12.inf"));
            var now = new DateTimeOffset(2026, 9, 24, 12, 0, 0, TimeSpan.FromHours(offset));
            var context = TestContext.Create(cim: cim, now: now) with
            {
                TimeZone = TimeZoneInfo.CreateCustomTimeZone("essai" + offset, TimeSpan.FromHours(offset), "essai", "essai"),
            };
            return Get(await Detect(context, new FakeScheduling()), "M09.driver.nvidia");
        }

        var west = await DriverAsync(new DateTime(2023, 6, 1), -3);
        Assert.EndsWith(", du 01/06/2023", west.Current, StringComparison.Ordinal);
        var old = Maus.Core.Preferences.UserPreferences.Default with
        {
            Acknowledged = [new(west.Id, west.Current!.Replace("01/06/2023", "31/05/2023", StringComparison.Ordinal), DateTimeOffset.UnixEpoch, "fr")],
        };

        Assert.NotNull(old.AcknowledgementFor(west));
        Assert.Null(old.AcknowledgementFor(await DriverAsync(new DateTime(2023, 6, 1), 2)));
        Assert.Null(old.AcknowledgementFor(await DriverAsync(new DateTime(2023, 6, 5), -3)));
    }

    [Fact]
    public async Task Slightly_older_driver_is_only_informative()
    {
        var older = GameReady.ReleasedOn.AddDays(-Frozen.SignificantGapDays).ToDateTime(TimeOnly.MinValue);
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 2080 Ti", Rtx2080Ti, "32.0.16.1690", older, "oem12.inf"));

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        Assert.Equal(FindingStatus.Info, Get(findings, "M09.driver.nvidia").Status);
    }

    [Fact]
    public async Task Laptop_advice_mentions_the_pc_manufacturer()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 2080 Ti", Rtx2080Ti, "31.0.15.3598", new DateTime(2023, 6, 1), "oem12.inf"));
        var laptop = new HardwareProfile { FormFactor = FormFactor.Laptop };

        var findings = await Detect(TestContext.Create(cim: cim, hardware: laptop), new FakeScheduling());

        Assert.Contains("fabricant du PC", Get(findings, "M09.driver.nvidia").Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Microsoft_basic_display_adapter_is_a_problem()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("Carte graphique de base Microsoft", Rtx2080Ti, "10.0.26100.1", new DateTime(2006, 6, 21), "display.inf"));

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        var basic = Get(findings, "M09.basic-display-driver");
        Assert.Equal(FindingStatus.Problem, basic.Status);
        Assert.Equal(Severity.High, basic.Severity);
        Assert.Contains("NVIDIA", basic.Current, StringComparison.Ordinal);
        Assert.Equal("M09.basic-display-driver", findings[0].Id);
        Assert.DoesNotContain(findings, f => f.Id.StartsWith("M09.driver.", StringComparison.Ordinal));
    }

    /// <summary>
    /// Une seconde carte absente de la liste des cartes graphiques se voit dans la liste des périphériques : en erreur ou sans pilote, le
    /// constat devient « indéterminé ». Une carte en marche, désactivée ou débranchée, ou un autre appareil, n'y change rien.
    /// </summary>
    [Theory]
    [InlineData("0302", 28, true, FindingStatus.Unknown)]
    [InlineData("0380", 43, true, FindingStatus.Unknown)]
    [InlineData("0302", 0, true, FindingStatus.Ok)]
    [InlineData("0302", 22, true, FindingStatus.Ok)]
    [InlineData("0302", 14, true, FindingStatus.Ok)]
    [InlineData("0302", 45, true, FindingStatus.Ok)]
    [InlineData("0302", 28, false, FindingStatus.Ok)]
    [InlineData("0280", 28, true, FindingStatus.Ok)]
    public async Task Every_card_has_its_driver_only_if_windows_reports_no_card_in_error(string pciClass, int code, bool present, FindingStatus expected)
    {
        var cim = new FakeCim()
            .Answer(VideoControllerQuery, Controller("Intel(R) UHD Graphics 630", Uhd630, "31.0.101.2145", Recent, "oem3.inf"))
            .Answer(GpuDriverModule.PciDevicesQuery, PciDevice(Uhd630, "0300", 0), PciDevice(Rtx4070, pciClass, code, present));

        var finding = Get(await Detect(TestContext.Create(cim: cim), new FakeScheduling()), "M09.basic-display-driver");

        Assert.Equal(expected, finding.Status);
        Assert.Equal(expected == FindingStatus.Ok ? "Intel(R) UHD Graphics 630" : null, finding.Current);
        Assert.StartsWith(expected == FindingStatus.Ok ? "Chaque carte graphique utilise le pilote de son fabricant" : "Windows signale une carte graphique en erreur ou sans pilote", finding.Explanation, StringComparison.Ordinal);
    }

    /// <summary>La liste des périphériques PCI contient au moins la carte déjà connue : vide, refusée ou absente, elle ne prouve rien.</summary>
    [Fact]
    public async Task Without_the_list_of_devices_the_driver_of_every_card_is_undetermined()
    {
        FakeCim Card() => new FakeCim().Answer(VideoControllerQuery, Controller("Intel(R) UHD Graphics 630", Uhd630, "31.0.101.2145", Recent, "oem3.inf"));
        foreach (var cim in new[]
        {
            Card(),
            Card().Throw(GpuDriverModule.PciDevicesQuery, new MausAccessDeniedException("refusé")),
            Card().Throw(GpuDriverModule.PciDevicesQuery, new DataSourceUnavailableException("sans réponse")),
        })
        {
            Assert.Equal(FindingStatus.Unknown, Get(await Detect(TestContext.Create(cim: cim), new FakeScheduling()), "M09.basic-display-driver").Status);
        }
    }

    [Fact]
    public async Task Missing_video_controllers_are_unknown()
    {
        var findings = await Detect(TestContext.Create(), new FakeScheduling());

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M09.gpu").Status);
        Assert.DoesNotContain(findings, f => f.Status == FindingStatus.Problem);
    }

    /// <summary>Machine virtuelle sans bus PCI : son affichage simulé est une information. Rien de lu, ou un vrai PC : toujours indéterminé.</summary>
    [Theory]
    [InlineData("Virtual Machine", true, FindingStatus.Info)]
    [InlineData("Virtual Machine", false, FindingStatus.Unknown)]
    [InlineData("Surface Laptop 7", true, FindingStatus.Unknown)]
    public async Task The_simulated_display_of_a_virtual_machine_is_only_information(string model, bool listed, FindingStatus expected)
    {
        var cim = listed
            ? new FakeCim().Answer(VideoControllerQuery, Controller("Microsoft Hyper-V Video", @"VMBUS\{00000000-0000-0000-0000-000000000000}", "10.0.26100.1", Recent, "wvmbusvideo.inf"))
            : new FakeCim().Throw(VideoControllerQuery, new MausAccessDeniedException("refusé"));
        var context = TestContext.Create(cim: cim, hardware: new HardwareProfile { Manufacturer = "Microsoft Corporation", Model = model });

        var gpu = Get(await Detect(context, new FakeScheduling()), "M09.gpu");

        Assert.Equal(expected, gpu.Status);
        Assert.Equal(expected == FindingStatus.Info, gpu.Explanation.Contains("machine virtuelle", StringComparison.Ordinal));
    }

    /// <summary>Carte simulée sur le bus PCI, avec ou sans son pilote : la même information. Une vraie carte confiée à la machine garde ses contrôles.</summary>
    [Theory]
    [InlineData("VMware, Inc.", "VMware20,1", "VMware SVGA 3D", VmwareSvga, "oem3.inf")]
    [InlineData("innotek GmbH", "VirtualBox", "Carte graphique de base Microsoft", VirtualBoxDisplay, "display.inf")]
    public async Task A_simulated_card_on_the_pci_bus_is_only_information(string maker, string model, string name, string pnp, string inf)
    {
        var simulated = Controller(name, pnp, "10.0.26100.1", new DateTime(2006, 6, 21), inf);
        var hardware = new HardwareProfile { Manufacturer = maker, Model = model };

        var findings = await Detect(TestContext.Create(cim: new FakeCim().Answer(VideoControllerQuery, simulated), hardware: hardware), new FakeScheduling());

        var gpu = Get(findings, "M09.gpu");
        Assert.Equal((FindingStatus.Info, null), (gpu.Status, gpu.Advice));
        Assert.Contains("machine virtuelle", gpu.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(findings, f => f.Id == "M09.basic-display-driver" || f.Id.StartsWith("M09.driver.", StringComparison.Ordinal));
        Assert.DoesNotContain(findings, f => f.Advice?.Contains("microsoft.com/windows", StringComparison.Ordinal) == true);

        var real = Controller("Carte graphique de base Microsoft", Rtx4070, "10.0.26100.1", new DateTime(2006, 6, 21), "display.inf");
        var both = await Detect(TestContext.Create(cim: new FakeCim().Answer(VideoControllerQuery, simulated, real), hardware: hardware), new FakeScheduling());

        Assert.DoesNotContain(both, f => f.Id == "M09.gpu");
        var basic = Get(both, "M09.basic-display-driver");
        Assert.Equal(FindingStatus.Problem, basic.Status);
        Assert.Contains("NVIDIA", basic.Current, StringComparison.Ordinal);

        // Sur un vrai PC, une carte d'un autre fabricant reste contrôlée.
        var physical = await Detect(TestContext.Create(cim: new FakeCim().Answer(VideoControllerQuery, simulated)), new FakeScheduling());
        Assert.DoesNotContain(physical, f => f.Id == "M09.gpu");
    }

    /// <summary>Une vraie carte confiée à une machine virtuelle : ses réglages sont ceux du PC qui l'héberge, rien n'est à faire ici.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_real_card_in_a_virtual_machine_gets_no_bios_nor_reseating_advice(bool virtualMachine)
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx4070, width: 8, maxWidth: 16, bus: 1);
        var commands = new FakeCommands()
            .Answer(NvidiaQuery, "00000000:01:00.0, 621.01, NVIDIA GeForce RTX 4070")
            .Answer(NvidiaMemory, MemoryOutput("00000000:01:00.0", 256));
        var hardware = virtualMachine
            ? new HardwareProfile { FormFactor = FormFactor.Desktop, Manufacturer = "VMware, Inc.", Model = "VMware20,1" }
            : new HardwareProfile { FormFactor = FormFactor.Desktop, Manufacturer = "ASUS", Model = "PRIME Z790-P" };

        var findings = await Detect(TestContext.Create(cim: cim, commands: commands, hardware: hardware), new FakeScheduling());

        var link = Get(findings, "M09.pcie-link.nvidia");
        var bar = Get(findings, "M09.resizable-bar.nvidia");
        Assert.StartsWith("x8, Gen1", link.Current, StringComparison.Ordinal);
        Assert.Equal("inactif (fenêtre de 256 Mio)", bar.Current);
        Assert.All(new[] { link, bar }, finding =>
        {
            Assert.Equal(virtualMachine ? FindingStatus.Info : FindingStatus.Improvable, finding.Status);
            Assert.Equal(virtualMachine, finding.Advice == "Ce PC est une machine virtuelle : cela se règle sur le PC qui l'héberge, il n'y a rien à faire ici.");
        });
        Assert.Equal(!virtualMachine, link.Advice!.Contains("débranché", StringComparison.Ordinal));
        Assert.Equal(!virtualMachine, bar.Advice!.Contains("BIOS", StringComparison.Ordinal));
    }

    /// <summary>Un conseil de slot ou de démontage déjà donné comme information n'a pas de sens non plus dans une machine virtuelle.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Link_information_in_a_virtual_machine_gives_no_slot_advice(bool nvidia, bool virtualMachine)
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, nvidia
            ? Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf")
            : Controller("AMD Radeon RX 6800 XT", Rx6800, "32.0.21001.9024", Recent, "oem45.inf"));
        AnswerProperties(cim, nvidia ? Rtx4070 : Rx6800, width: 8, maxWidth: 16, bus: 1);
        var commands = new FakeCommands();
        if (nvidia)
        {
            commands.Answer(NvidiaPcie, "00000000:01:00.0, 8, 8\r\n");
        }

        var hardware = virtualMachine
            ? new HardwareProfile { FormFactor = FormFactor.Desktop, Manufacturer = "VMware, Inc.", Model = "VMware20,1" }
            : new HardwareProfile { FormFactor = FormFactor.Desktop, Manufacturer = "ASUS", Model = "PRIME Z790-P" };

        var findings = await Detect(TestContext.Create(cim: cim, commands: commands, hardware: hardware), new FakeScheduling());

        var link = Get(findings, nvidia ? "M09.pcie-link.nvidia" : "M09.pcie-link.amd");
        Assert.Equal(FindingStatus.Info, link.Status);
        Assert.StartsWith("x8, Gen1", link.Current, StringComparison.Ordinal);
        if (virtualMachine)
        {
            Assert.Equal("Ce PC est une machine virtuelle : cela se règle sur le PC qui l'héberge, il n'y a rien à faire ici.", link.Advice);
        }
        else
        {
            Assert.Contains(nvidia ? "un autre slot x16" : "avant de démonter", link.Advice, StringComparison.Ordinal);
        }
    }

    /// <summary>Machine virtuelle en mode hérité : le conseil propre à ce cas reste affiché.</summary>
    [Fact]
    public async Task Resizable_bar_keeps_its_legacy_mode_advice_in_a_virtual_machine()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx4070, width: 16, maxWidth: 16, bus: 1);
        var commands = new FakeCommands()
            .Answer(NvidiaQuery, "00000000:01:00.0, 621.01, NVIDIA GeForce RTX 4070")
            .Answer(NvidiaMemory, MemoryOutput("00000000:01:00.0", 256));
        var hardware = new HardwareProfile { FormFactor = FormFactor.Desktop, Manufacturer = "VMware, Inc.", Model = "VMware20,1" };

        var bar = Get(await Detect(TestContext.Create(cim: cim, commands: commands, hardware: hardware), new FakeScheduling(), 1), "M09.resizable-bar.nvidia");

        Assert.Equal(FindingStatus.Info, bar.Status);
        Assert.Contains("Ne passez pas cette machine virtuelle en mode UEFI sans préparation", bar.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Access_denied_on_wmi_is_unknown_not_a_problem()
    {
        var cim = new FakeCim().Throw(VideoControllerQuery, new MausAccessDeniedException("refusé"));

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M09.gpu").Status);
    }

    [Fact]
    public async Task Narrow_pcie_link_on_a_desktop_is_to_check_under_load_before_reseating()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 2080 Ti", Rtx2080Ti, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx2080Ti, width: 8, maxWidth: 16, bus: 1);

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        var link = Get(findings, "M09.pcie-link.nvidia");
        Assert.Equal(FindingStatus.Improvable, link.Status);
        // Bleu à l'écran = gravité faible dans le score (pas 4 points d'un écart moyen).
        Assert.Equal(Severity.Low, HealthScore.GravityOf(link));
        Assert.StartsWith("x8, Gen1", link.Current, StringComparison.Ordinal);
        Assert.StartsWith("x16", link.Expected, StringComparison.Ordinal);
        Assert.StartsWith("D'abord, regardez la largeur pendant un jeu", link.Advice, StringComparison.Ordinal);
    }

    private static readonly HardwareProfile Laptop = new() { FormFactor = FormFactor.Laptop };

    [Fact]
    public async Task Laptop_wired_with_fewer_lanes_is_information_without_reseating_advice()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070 Laptop GPU", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx4070, width: 8, maxWidth: 16, bus: 1);

        var findings = await Detect(TestContext.Create(cim: cim, hardware: Laptop), new FakeScheduling());

        var link = Get(findings, "M09.pcie-link.nvidia");
        Assert.Equal(FindingStatus.Info, link.Status);
        Assert.Contains("pas une panne", link.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("enfoncée", link.Advice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "ce portable la relie en x8")]
    [InlineData(false, "son slot ou le processeur la limitent à x8")]
    public async Task System_limit_given_by_nvidia_smi_is_the_reference(bool laptop, string advice)
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx4070, width: 8, maxWidth: 16, bus: 1);
        var commands = new FakeCommands().Answer(NvidiaPcie, "00000000:01:00.0, 8, 8\r\n");

        var findings = await Detect(TestContext.Create(cim: cim, commands: commands, hardware: laptop ? Laptop : null), new FakeScheduling());

        var link = Get(findings, "M09.pcie-link.nvidia");
        Assert.Equal(FindingStatus.Info, link.Status);
        Assert.StartsWith("x8 (maximum annoncé par nvidia-smi)", link.Expected, StringComparison.Ordinal);
        Assert.Contains(advice, link.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reduced_width_below_the_system_limit_is_still_flagged_on_a_desktop()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx4070, width: 4, maxWidth: 16, bus: 1);
        var commands = new FakeCommands().Answer(NvidiaPcie, "00000000:01:00.0, 4, 16\r\n");

        var findings = await Detect(TestContext.Create(cim: cim, commands: commands), new FakeScheduling());

        Assert.Equal(FindingStatus.Improvable, Get(findings, "M09.pcie-link.nvidia").Status);
    }

    [Fact]
    public async Task External_thunderbolt_enclosure_is_not_judged_like_a_slot()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx4070, width: 4, maxWidth: 16, bus: 1, tunneled: true);

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        var link = Get(findings, "M09.pcie-link.nvidia");
        Assert.Equal(FindingStatus.Info, link.Status);
        Assert.Contains("boîtier externe", link.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sleeping_laptop_gpu_gives_an_unknown_width_with_the_reason()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070 Laptop GPU", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx4070, width: 0, maxWidth: 16, bus: 1);

        var findings = await Detect(TestContext.Create(cim: cim, hardware: Laptop), new FakeScheduling());

        var link = Get(findings, "M09.pcie-link.nvidia");
        Assert.Equal(FindingStatus.Unknown, link.Status);
        Assert.Contains("en veille", link.Explanation + link.Current + link.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unreadable_pcie_link_is_unknown()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 2080 Ti", Rtx2080Ti, "32.0.16.2101", Recent, "oem157.inf"));

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M09.pcie-link.nvidia").Status);
    }

    [Fact]
    public async Task Rtx_40_without_hags_and_resizable_bar_is_improvable()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx4070, width: 16, maxWidth: 16, bus: 1);
        var commands = new FakeCommands()
            .Answer(NvidiaQuery, "00000000:01:00.0, 621.01, NVIDIA GeForce RTX 4070")
            .Answer(NvidiaMemory, MemoryOutput("00000000:01:00.0", 256));
        var scheduling = new FakeScheduling(new GpuSchedulingInfo(0x10DE, 0x2786, Supported: true, Enabled: false));

        var findings = await Detect(TestContext.Create(cim: cim, commands: commands), scheduling);

        var hags = Get(findings, "M09.hags");
        Assert.Equal(FindingStatus.Improvable, hags.Status);
        Assert.True(hags.Fixable);
        Assert.Equal("ms-settings:display-advancedgraphics-default", hags.SettingsPage);
        var bar = Get(findings, "M09.resizable-bar.nvidia");
        Assert.Equal(FindingStatus.Improvable, bar.Status);
        Assert.Null(bar.SettingsPage);
        Assert.Contains("256 Mio", bar.Current, StringComparison.Ordinal);
        Assert.Contains("Above 4G Decoding", bar.Advice, StringComparison.Ordinal);
    }

    /// <summary>Le conseil de couper le CSM ne vaut que si Windows a démarré en UEFI ; sinon ce Windows ne démarrerait plus.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(null)]
    public async Task Resizable_bar_advice_follows_the_startup_mode(int? mode)
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx4070, width: 16, maxWidth: 16, bus: 1);
        var commands = new FakeCommands()
            .Answer(NvidiaQuery, "00000000:01:00.0, 621.01, NVIDIA GeForce RTX 4070")
            .Answer(NvidiaMemory, MemoryOutput("00000000:01:00.0", 256));

        var bar = Get(await Detect(TestContext.Create(cim: cim, commands: commands), new FakeScheduling(), mode), "M09.resizable-bar.nvidia");

        Assert.Equal("inactif (fenêtre de 256 Mio)", bar.Current);
        if (mode == 1)
        {
            Assert.Equal(FindingStatus.Info, bar.Status);
            Assert.DoesNotContain("CSM désactivé", bar.Advice, StringComparison.Ordinal);
            Assert.DoesNotContain("Above 4G", bar.Advice, StringComparison.Ordinal);
            Assert.Contains("Ne désactivez pas le CSM seul", bar.Advice, StringComparison.Ordinal);
            return;
        }

        Assert.Equal(FindingStatus.Improvable, bar.Status);
        Assert.Contains("CSM désactivé", bar.Advice, StringComparison.Ordinal);
        Assert.Contains("Notez d'abord votre clé de récupération BitLocker", bar.Advice, StringComparison.Ordinal);
        Assert.Contains("un processeur et une carte mère compatibles", bar.Advice, StringComparison.Ordinal);
        Assert.Contains("jamais appliqués par MAUS. ", bar.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("Module", bar.Advice, StringComparison.Ordinal);
        Assert.EndsWith("remettez le réglage d'avant dans le BIOS.", bar.Advice, StringComparison.Ordinal);
        Assert.Equal(mode is null, bar.Advice!.StartsWith("Vérifiez dans Informations système", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rtx_40_with_large_bar1_has_resizable_bar_active()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx4070, width: 16, maxWidth: 16, bus: 1);
        var commands = new FakeCommands()
            .Answer(NvidiaQuery, "00000000:01:00.0, 621.01, NVIDIA GeForce RTX 4070")
            .Answer(NvidiaMemory, MemoryOutput("00000000:01:00.0", 16384));

        var findings = await Detect(TestContext.Create(cim: cim, commands: commands), new FakeScheduling());

        Assert.Equal(FindingStatus.Ok, Get(findings, "M09.resizable-bar.nvidia").Status);
    }

    [Fact]
    public async Task Resizable_bar_without_nvidia_smi_or_memory_ranges_is_unknown()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M09.resizable-bar.nvidia").Status);
        Assert.StartsWith("621.01", Get(findings, "M09.driver.nvidia").Current, StringComparison.Ordinal);
    }

    /// <summary>Sans nvidia-smi, et pour toutes les autres marques : la plus grande fenêtre mémoire que Windows donne à la carte.</summary>
    [Theory]
    [InlineData(256, FindingStatus.Improvable, "inactif (fenêtre de 256 Mio)")]
    [InlineData(257, FindingStatus.Ok, "actif (fenêtre de 257 Mio)")]
    [InlineData(16384, FindingStatus.Ok, "actif (fenêtre de 16384 Mio)")]
    public async Task Resizable_bar_is_read_from_the_memory_windows_of_the_card(int mebibytes, FindingStatus status, string current)
    {
        var memory = new FakeMemory(mebibytes * 1024L * 1024);
        var nvidia = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        var radeon = new FakeCim().Answer(VideoControllerQuery, Controller("AMD Radeon RX 6800 XT", Rx6800, "32.0.21001.9024", Recent, "oem45.inf"));

        var bars = new[]
        {
            Get(await Detect(TestContext.Create(cim: nvidia), new FakeScheduling(), memory: memory), "M09.resizable-bar.nvidia"),
            Get(await Detect(TestContext.Create(cim: radeon), new FakeScheduling(), memory: memory), "M09.resizable-bar.amd"),
        };

        Assert.Equal([Rtx4070, Rx6800], memory.Asked);
        Assert.All(bars, bar =>
        {
            Assert.Equal(status, bar.Status);
            Assert.Equal(current, bar.Current);
            Assert.Equal(status == FindingStatus.Ok, bar.Advice is null);
        });
    }

    /// <summary>MEM_DES puis MEM_LARGE_DES (cfgmgr32.h) : la fenêtre va de la première à la dernière adresse, toutes deux comprises.</summary>
    [Theory]
    [InlineData(0xE0000000UL, 0xEFFFFFFFUL, 256L * 1024 * 1024)]
    [InlineData(0x7C00000000UL, 0x7FFFFFFFFFUL, 16L * 1024 * 1024 * 1024)]
    [InlineData(0xE0000000UL, 0xE0000000UL, null)]
    [InlineData(0xE0000000UL, 0UL, null)]
    [InlineData(0UL, ulong.MaxValue, null)]
    public void A_memory_window_is_measured_from_its_two_addresses(ulong first, ulong last, long? size)
    {
        var descriptor = new byte[32];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(descriptor.AsSpan(8), first);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(descriptor.AsSpan(16), last);

        Assert.Equal(size, Maus.Core.Platform.CfgMgrDeviceMemorySource.SizeOf(descriptor));
        Assert.Null(Maus.Core.Platform.CfgMgrDeviceMemorySource.SizeOf(descriptor.AsSpan(0, 23)));
    }

    /// <summary>Une liste coupée, ou une fenêtre qui ne se lit pas : la plus grande manque peut-être, donc aucune taille.</summary>
    [Fact]
    public void A_list_of_memory_windows_counts_only_when_read_to_its_end()
    {
        const uint success = 0, end = 0x0F, noSuchDevice = 0x0D, memory = 1, port = 2, large = 7;
        const long small = 16L * 1024 * 1024, big = 16L * 1024 * 1024 * 1024;
        static long? Largest(params (uint, uint, long?)[] resources) => Maus.Core.Platform.CfgMgrDeviceMemorySource.Largest(resources);

        Assert.Equal(big, Largest((success, memory, small), (success, large, big), (success, port, null), (end, 0, null)));
        Assert.Equal(small, Largest((success, memory, small), (end, 0, null)));
        Assert.Null(Largest((success, memory, small), (noSuchDevice, 0, null)));
        Assert.Null(Largest((success, large, null), (success, memory, small), (end, 0, null)));
        Assert.Null(Largest((end, 0, null)));
        Assert.Null(Largest());
    }

    /// <summary>Par un câble Thunderbolt ou USB4, une petite fenêtre est une information : aucune étape dans le BIOS.</summary>
    [Fact]
    public async Task Resizable_bar_of_a_card_in_an_external_enclosure_is_only_information()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("AMD Radeon RX 6800 XT", Rx6800, "32.0.21001.9024", Recent, "oem45.inf"));
        AnswerProperties(cim, Rx6800, width: 4, maxWidth: 16, bus: 5, tunneled: true);

        var bar = Get(await Detect(TestContext.Create(cim: cim), new FakeScheduling(), memory: new FakeMemory(256L * 1024 * 1024)), "M09.resizable-bar.amd");

        Assert.Equal(FindingStatus.Info, bar.Status);
        Assert.Equal("inactif (fenêtre de 256 Mio)", bar.Current);
        Assert.Contains("boîtier externe", bar.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("Above 4G", bar.Advice, StringComparison.Ordinal);
    }

    /// <summary>Le vrai Windows de ce PC : aucune erreur pour un périphérique absent, ni pour un nom qui n'en est pas un.</summary>
    [Fact]
    public void An_absent_device_has_no_memory_window()
    {
        var windows = new Maus.Core.Platform.CfgMgrDeviceMemorySource();

        Assert.Null(windows.LargestWindow(@"PCI\VEN_0000&DEV_0000\ABSENT"));
        Assert.Null(windows.LargestWindow("pas un périphérique"));
        Assert.Null(windows.LargestWindow(string.Empty));
    }

    [Fact]
    public async Task Hags_falls_back_to_registry_value()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1);

        var findings = await Detect(TestContext.Create(registry, cim), new FakeScheduling(null));

        var hags = Get(findings, "M09.hags");
        Assert.Equal(FindingStatus.Improvable, hags.Status);
        Assert.Contains("HwSchMode = 1", hags.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hags_unreadable_is_unknown()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        var registry = new FakeRegistry().Deny(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers");

        var findings = await Detect(TestContext.Create(registry, cim), new FakeScheduling(null));

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M09.hags").Status);
    }

    [Fact]
    public async Task Hags_off_on_older_card_is_informative()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 2080 Ti", Rtx2080Ti, "32.0.16.2101", Recent, "oem157.inf"));
        var scheduling = new FakeScheduling(new GpuSchedulingInfo(0x10DE, 0x1E04, Supported: true, Enabled: false));

        var findings = await Detect(TestContext.Create(cim: cim), scheduling);

        var hags = Get(findings, "M09.hags");
        Assert.Equal(FindingStatus.Info, hags.Status);
        Assert.False(hags.Fixable);
    }

    [Fact]
    public async Task Hags_not_supported_is_informative()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 2080 Ti", Rtx2080Ti, "32.0.16.2101", Recent, "oem157.inf"));
        var scheduling = new FakeScheduling(new GpuSchedulingInfo(0x10DE, 0x1E04, Supported: false, Enabled: false));

        var findings = await Detect(TestContext.Create(cim: cim), scheduling);

        Assert.Equal(FindingStatus.Info, Get(findings, "M09.hags").Status);
    }

    [Fact]
    public async Task Amd_version_comes_from_radeon_software_registry_value()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("AMD Radeon RX 6800 XT", Rx6800, "32.0.21001.9024", new DateTime(2025, 11, 1), "oem45.inf"));
        AnswerProperties(cim, Rx6800, width: 8, maxWidth: 16, bus: 3, driver: @"{4d36e968-e325-11ce-bfc1-08002be10318}\0002");
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, AmdDriverKey, "RadeonSoftwareVersion", "25.11.1")
            .Set(RegistryHive.LocalMachine, AmdDriverKey, "HardwareInformation.qwMemorySize", 17179869184L);

        var findings = await Detect(TestContext.Create(registry, cim), new FakeScheduling());

        var driver = Get(findings, "M09.driver.amd");
        Assert.Equal(FindingStatus.Improvable, driver.Status);
        Assert.StartsWith("25.11.1 (numéro du pilote dans Windows : 32.0.21001.9024)", driver.Current, StringComparison.Ordinal);
        Assert.StartsWith(Frozen.Branches[1].LatestVersion, driver.Expected, StringComparison.Ordinal);
        Assert.Contains("amd.com", driver.Advice, StringComparison.Ordinal);

        // Sur une Radeon, la largeur lue peut être celle du commutateur interne : simple information.
        Assert.Equal(FindingStatus.Info, Get(findings, "M09.pcie-link.amd").Status);
    }

    [Fact]
    public async Task Integrated_intel_gpu_is_judged_on_version_only()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("Intel(R) UHD Graphics 630", Uhd630, Frozen.Branches[2].LatestVersion, new DateTime(2026, 9, 1), "oem3.inf"));

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        Assert.Equal(FindingStatus.Ok, Get(findings, "M09.driver.intel").Status);
        Assert.DoesNotContain(findings, f => f.Id.StartsWith("M09.pcie-link", StringComparison.Ordinal));
        Assert.DoesNotContain(findings, f => f.Id.StartsWith("M09.resizable-bar", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Old_driver_of_a_card_without_catalog_branch_is_only_informative()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("Matrox G200eW", @"PCI\VEN_102B&DEV_0532&SUBSYS_00000000&REV_0A\4&1", "9.15.1.224", new DateTime(2020, 1, 1), "oem9.inf"));

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        var driver = Get(findings, "M09.driver.gpu");
        Assert.Equal(FindingStatus.Info, driver.Status);
        Assert.Contains("moins de 6 mois", driver.Expected, StringComparison.Ordinal);
        Assert.Contains("ne sait pas s'il en existe un plus récent", driver.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("Ce pilote est récent", driver.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Old_driver_that_cannot_be_compared_stays_improvable_when_a_newer_one_is_known()
    {
        // Version commerciale AMD absente du registre : pas de comparaison, mais la branche connaît un pilote plus récent.
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("AMD Radeon RX 6800 XT", Rx6800, "32.0.21001.9024", new DateTime(2025, 11, 1), "oem45.inf"));

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        Assert.Equal(FindingStatus.Improvable, Get(findings, "M09.driver.amd").Status);
    }

    [Fact]
    public async Task Recent_driver_without_comparison_is_never_called_up_to_date()
    {
        // Carte sans branche au catalogue, pilote de quelques semaines : rien n'a été comparé, donc ni vert ni « à jour ».
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("Matrox G200eW", @"PCI\VEN_102B&DEV_0532&SUBSYS_00000000&REV_0A\4&1", "9.15.1.224", Recent, "oem9.inf"));

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        var driver = Get(findings, "M09.driver.gpu");
        Assert.Equal(FindingStatus.Info, driver.Status);
        Assert.Equal("Pilote : Matrox G200eW", driver.Title);
        Assert.Contains("page officielle du fabricant", driver.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("à jour", Maus.Core.Reporting.HealthScore.DriverLine(findings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Driver_without_comparison_nor_date_is_unknown()
    {
        var row = Controller("Matrox G200eW", @"PCI\VEN_102B&DEV_0532&SUBSYS_00000000&REV_0A\4&1", "9.15.1.224", Recent, "oem9.inf");
        row["DriverDate"] = null;
        var cim = new FakeCim().Answer(VideoControllerQuery, row);

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        var driver = Get(findings, "M09.driver.gpu");
        Assert.Equal(FindingStatus.Unknown, driver.Status);
        Assert.Contains("date du pilote est illisible", driver.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_nvidia_cards_get_distinct_identifiers()
    {
        var cim = new FakeCim().Answer(
            VideoControllerQuery,
            Controller("NVIDIA GeForce RTX 2080 Ti", Rtx2080Ti, "32.0.16.2101", Recent, "oem157.inf"),
            Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));

        var findings = await Detect(TestContext.Create(cim: cim), new FakeScheduling());

        Assert.Single(findings, f => f.Id == "M09.driver.nvidia");
        Assert.Single(findings, f => f.Id == "M09.driver.nvidia-2");
    }

    [Fact]
    public async Task Windows_update_driver_exclusion_is_reported_as_the_users_choice()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1);

        var findings = await Detect(TestContext.Create(registry), new FakeScheduling());

        var wu = Get(findings, "M09.windows-update-drivers");
        Assert.Equal(FindingStatus.Info, wu.Status);
        Assert.StartsWith("exclus", wu.Current, StringComparison.Ordinal);
        Assert.EndsWith("Modules 3 et 17.", wu.Advice, StringComparison.Ordinal);
        Assert.True(wu.Fixable);
    }

    [Fact]
    public async Task Windows_update_policy_has_no_effect_on_home_edition()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1);
        var home = new WindowsInfo("Windows 11 Famille", "Core", "25H2", 26200, 1000);

        var findings = await Detect(TestContext.Create(registry, windows: home), new FakeScheduling());

        var wu = Get(findings, "M09.windows-update-drivers");
        Assert.Contains("Famille", wu.Current, StringComparison.Ordinal);
        Assert.False(wu.Fixable);
        Assert.True(Get(findings, "M09.device-installation-settings").Fixable);
    }

    [Fact]
    public async Task Denied_policy_keys_are_unknown()
    {
        var registry = new FakeRegistry()
            .Deny(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate")
            .Deny(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching");

        var findings = await Detect(TestContext.Create(registry), new FakeScheduling());

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M09.windows-update-drivers").Status);
        Assert.Equal(FindingStatus.Unknown, Get(findings, "M09.device-installation-settings").Status);
    }

    [Fact]
    public void Public_constructor_loads_the_embedded_catalog()
    {
        var module = new GpuDriverModule();

        Assert.Equal("M09", module.Id);
        Assert.Equal(90, module.Order);
        Assert.NotEmpty(GpuDriverCatalog.Default.Branches);
    }

    [Fact]
    public void Shipped_list_is_coherent()
    {
        // Contrôle d'une faute de frappe à la mise à jour du mois, sans recopier une seule version ici.
        var catalog = GpuDriverCatalog.Default;
        Assert.Equal(catalog.Branches.Count, catalog.Branches.Select(b => b.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(catalog.Branches, b =>
        {
            Assert.Matches(
                b.Scheme switch
                {
                    DriverVersionScheme.NvidiaMarketing => @"^\d{3}\.\d{2}$",
                    DriverVersionScheme.AmdSoftware => @"^\d{2}\.\d{1,2}\.\d{1,2}$",
                    _ => @"^\d{2}\.0\.\d{3}\.\d{4}$",
                },
                b.LatestVersion);
            if (b.LatestDriverVersion is { } driver)
            {
                // Version de Windows, comparée en premier : elle doit suivre l'autre à chaque mise à jour.
                Assert.Matches(@"^\d{2}\.0\.\d{3,5}\.\d{4,5}$", driver);
                if (b.Scheme == DriverVersionScheme.WindowsDriver)
                {
                    Assert.Equal(b.LatestVersion, driver);
                }
            }

            Assert.True(b.ReleasedOn <= catalog.CheckedOn, b.Id);
            Assert.StartsWith("https://", b.DownloadUrl, StringComparison.Ordinal);
            Assert.All(b.DeviceIds, id => Assert.Matches("^[0-9A-F]{4}$", id));
        });
        var ids = catalog.Branches.SelectMany(b => b.DeviceIds.Select(id => (b.Vendor, id))).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    private static Task<IReadOnlyList<Finding>> Detect(AuditContext context, IGpuSchedulingReader scheduling, int? startupMode = 2, FakeMemory? memory = null) =>
        new GpuDriverModule(scheduling, Frozen, new M08Bios.FakeStartupMode(startupMode), memory ?? new FakeMemory(null)).DetectAsync(WithGpus(context), CancellationToken.None);

    /// <summary>Le profil matériel lit les cartes une fois, par la même requête : les cartes simulées y passent de la même façon.</summary>
    private static AuditContext WithGpus(AuditContext context)
    {
        IReadOnlyList<CimRow> rows;
        try
        {
            rows = context.Cim.Query(VideoControllerQuery);
        }
        catch (MausAccessDeniedException)
        {
            rows = [];
        }

        var gpus = rows
            .Where(r => r.GetString("PNPDeviceID")?.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) == true)
            .Select(HardwareProfileBuilder.ToGpuInfo)
            .ToList();
        return context with { Hardware = context.Hardware with { Gpus = gpus } };
    }

    private static Finding Get(IReadOnlyList<Finding> findings, string id) => findings.Single(f => f.Id == id);

    /// <summary>Un appareil du bus PCI, avec les identifiants que Windows en donne (classe et sous-classe : « 0300 » est une carte graphique).</summary>
    internal static Dictionary<string, object?> PciDevice(string pnp, string pciClass, int code, bool present = true) => new()
    {
        ["PNPDeviceID"] = pnp,
        ["CompatibleID"] = new[] { pnp[..21], $@"PCI\CC_{pciClass}00", $@"PCI\CC_{pciClass}" },
        ["ConfigManagerErrorCode"] = (uint)code,
        ["Present"] = present,
    };

    private static Dictionary<string, object?> Controller(string name, string pnp, string version, DateTime date, string inf) => new()
    {
        ["Name"] = name,
        ["PNPDeviceID"] = pnp,
        ["DriverVersion"] = version,
        ["DriverDate"] = date,
        ["InfFilename"] = inf,
    };

    private static void AnswerProperties(FakeCim cim, string pnp, uint width, uint maxWidth, uint bus, string? driver = null, bool tunneled = false)
    {
        var rows = new List<CimRow>
        {
            Property("DEVPKEY_PciDevice_CurrentLinkWidth", width),
            Property("DEVPKEY_PciDevice_MaxLinkWidth", maxWidth),
            Property("DEVPKEY_PciDevice_CurrentLinkSpeed", 1u),
            Property("DEVPKEY_PciDevice_MaxLinkSpeed", 4u),
            Property("DEVPKEY_Device_BusNumber", bus),
            Property("DEVPKEY_PciDevice_IsTunneledDevice", tunneled),
        };
        if (driver is not null)
        {
            rows.Add(Property("DEVPKEY_Device_Driver", driver));
        }

        cim.AnswerMethod(GpuDriverModule.DeviceQuery(pnp), "GetDeviceProperties", new Dictionary<string, object?> { ["deviceProperties"] = rows.ToArray() });
    }

    private static CimRow Property(string key, object data) =>
        new(new Dictionary<string, object?> { ["KeyName"] = key, ["Data"] = data });

    private static string MemoryOutput(string busId, int bar1MiB) => $"""
        ==============NVSMI LOG==============

        Attached GPUs                                          : 1
        GPU {busId}
            FB Memory Usage
                Total                                          : 11264 MiB
                Reserved                                       : 237 MiB
                Used                                           : 1849 MiB
                Free                                           : 9179 MiB
            BAR1 Memory Usage
                Total                                          : {bar1MiB} MiB
                Used                                           : 2 MiB
                Free                                           : 254 MiB
        """;

    [Fact]
    public async Task Hags_fix_needs_a_restart_and_is_reported_as_pending_until_then()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx4070, width: 16, maxWidth: 16, bus: 1);
        var registry = new FakeRegistry();
        var scheduling = new FakeScheduling(new GpuSchedulingInfo(0x10DE, 0x2786, Supported: true, Enabled: false));
        var audit = WithGpus(TestContext.Create(registry, cim: cim));
        var module = new GpuDriverModule(scheduling, Frozen);

        var plan = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None));
        var hags = plan.Single(c => c.Id == "M09.hags");
        Assert.Equal(Maus.Core.Fixes.ChangeEffect.Restart, hags.Effect);
        var drivers = plan.Single(c => c.Id == "M09.windows-update-drivers");
        Assert.False(drivers.Recommended);
        Assert.NotNull(drivers.Warning);

        var engine = new Maus.Core.Fixes.FixEngine(TestFixContext.Create(audit, registry));
        var result = engine.Apply([hags], new Maus.Core.Fixes.ApplyOptions());
        Assert.Equal(Maus.Core.Fixes.ChangeStatus.Applied, result.Changes.Single().Status);
        Assert.Equal(Maus.Core.Fixes.ChangeEffect.Restart, result.RequiredEffect);

        var after = await module.DetectAsync(audit, CancellationToken.None);
        Assert.Equal(FindingStatus.Info, Get(after, "M09.hags").Status);
        Assert.Contains("redémarrage", Get(after, "M09.hags").Current, StringComparison.Ordinal);
        Assert.DoesNotContain(module.Plan(audit, after), c => c.Id == "M09.hags");

        Assert.True(engine.Revert(result.Session!.Id).Completed);
        Assert.Null(registry.GetValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode"));
    }

    [Fact]
    public async Task Driver_blocking_is_not_offered_again_once_set()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1);
        var audit = TestContext.Create(registry);
        var module = new GpuDriverModule(new FakeScheduling());

        var plan = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None));

        Assert.DoesNotContain(plan, c => c.Id == "M09.windows-update-drivers");
    }

    [Fact]
    public async Task Pro_round_trip_blocks_then_restores_windows_update_drivers()
    {
        var registry = new FakeRegistry();
        var audit = TestContext.Create(registry);

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new GpuDriverModule(new FakeScheduling()), audit, registry);

        Assert.Equal(["M09.windows-update-drivers"], plan.Select(c => c.Id));
        Assert.Null(registry.GetValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate"));
    }

    [Fact]
    public async Task Home_round_trip_turns_off_then_restores_the_device_installation_setting()
    {
        const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching";
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, key, "SearchOrderConfig", 1);
        var audit = TestContext.Create(registry, windows: new WindowsInfo("Windows 11 Famille", "Core", "25H2", 26200, 1000));

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new GpuDriverModule(new FakeScheduling()), audit, registry);

        Assert.Equal(["M09.device-installation-settings"], plan.Select(c => c.Id));
        Assert.Equal(1, registry.GetValue(RegistryHive.LocalMachine, key, "SearchOrderConfig"));
    }

    [Fact]
    public async Task Hags_round_trip_returns_to_the_initial_state()
    {
        var cim = new FakeCim().Answer(VideoControllerQuery, Controller("NVIDIA GeForce RTX 4070", Rtx4070, "32.0.16.2101", Recent, "oem157.inf"));
        AnswerProperties(cim, Rtx4070, width: 16, maxWidth: 16, bus: 1);
        var registry = new FakeRegistry();
        var scheduling = new FakeScheduling(new GpuSchedulingInfo(0x10DE, 0x2786, Supported: true, Enabled: false));
        var audit = WithGpus(TestContext.Create(registry, cim: cim));

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new GpuDriverModule(scheduling, Frozen), audit, registry);

        Assert.Contains(plan, c => c.Id == "M09.hags");
    }

    /// <summary>Un Windows qui donne la même fenêtre mémoire à toutes les cartes.</summary>
    internal sealed class FakeMemory(long? window) : Maus.Core.Platform.IDeviceMemorySource
    {
        public List<string> Asked { get; } = [];

        public long? LargestWindow(string instanceId)
        {
            Asked.Add(instanceId);
            return window;
        }
    }

    internal sealed class FakeScheduling(params GpuSchedulingInfo[]? adapters) : IGpuSchedulingReader
    {
        public IReadOnlyList<GpuSchedulingInfo>? Read() => adapters;
    }
}
