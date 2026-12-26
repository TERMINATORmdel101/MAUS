using Maus.Core.Hardware;
using Maus.Core.Modules.M14Display;
using Maus.Core.Preferences;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M14Display;

public class DisplayModuleTests
{
    private const string NvidiaPnp = @"PCI\VEN_10DE&DEV_1E04&SUBSYS_86751043&REV_A1\4&F71F481&0&0008";
    private const string IntelPnp = @"PCI\VEN_8086&DEV_3E92&SUBSYS_86941043&REV_00\3&11583659&0&10";
    private const string NvidiaPath = @"\\?\PCI#VEN_10DE&DEV_1E04&SUBSYS_86751043&REV_A1#4&f71f481&0&0008#{5b45201d-f2f2-4f3b-85bb-30ff1f953599}";
    private const string IntelPath = @"\\?\PCI#VEN_8086&DEV_3E92&SUBSYS_86941043&REV_00#3&11583659&0&10#{5b45201d-f2f2-4f3b-85bb-30ff1f953599}";

    private static readonly HardwareProfile DesktopWithDedicatedGpu = new()
    {
        FormFactor = FormFactor.Desktop,
        Gpus =
        [
            new GpuInfo("NVIDIA GeForce RTX 2080 Ti", HardwareVendor.Nvidia, "32.0.16.1714", null, NvidiaPnp, IsIntegrated: false),
            new GpuInfo("Intel(R) UHD Graphics 630", HardwareVendor.Intel, "31.0.101.2145", null, IntelPnp, IsIntegrated: true),
        ],
    };

    [Fact]
    public async Task Displayport_monitor_at_max_refresh_on_dedicated_gpu_is_compliant()
    {
        var monitor = Monitor(refresh: 164.94, color: new AdvancedColorInfo(true, false, ColorEncoding.Rgb, 8));

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        Assert.Equal(FindingStatus.Ok, Get(findings, "M14.adapter.display-1").Status);
        var refresh = Get(findings, "M14.refresh.display-1");
        Assert.Equal(FindingStatus.Ok, refresh.Status);
        Assert.Equal("164,94 Hz", refresh.Current);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M14.color-encoding.display-1").Status);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M14.connector.display-1").Status);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M14.resolution.display-1").Status);
        Assert.Equal(FindingStatus.Info, Get(findings, "M14.hdr.display-1").Status);
        Assert.Equal(FindingStatus.Info, Get(findings, "M14.vrr").Status);
        Assert.Null(refresh.SettingsPage);
        Assert.Null(Get(findings, "M14.resolution.display-1").SettingsPage);
        Assert.Null(Get(findings, "M14.vrr").SettingsPage);
        Assert.DoesNotContain(findings, f => f.Id == "M14.bit-depth.display-1");
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable or FindingStatus.Unknown);
        Assert.Equal("Écran 1 : AW3423DWF", refresh.Category);

        // L'identifiant ne dit que la place de l'écran : son nom l'accompagne, pour comparer deux audits sans confondre deux écrans.
        Assert.All(findings.Where(f => f.Id.EndsWith(".display-1", StringComparison.Ordinal)), f => Assert.Equal("AW3423DWF", f.MeasuredItem));
        Assert.Null(Get(findings, "M14.vrr").MeasuredItem);
    }

    [Fact]
    public async Task Monitor_below_its_maximum_refresh_is_a_warning()
    {
        var monitor = Monitor(refresh: 60, color: new AdvancedColorInfo(false, false, ColorEncoding.Rgb, 8));

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        var refresh = Get(findings, "M14.refresh.display-1");
        Assert.Equal(FindingStatus.Warning, refresh.Status);
        Assert.Equal(Severity.Medium, refresh.Severity);
        Assert.Equal("60 Hz", refresh.Current);
        Assert.StartsWith("165 Hz", refresh.Expected, StringComparison.Ordinal);
        Assert.Contains("accepte 165 Hz mais tourne à 60 Hz", refresh.Explanation, StringComparison.Ordinal);
        Assert.True(refresh.Fixable);
        Assert.Equal("ms-settings:display-advanced", refresh.SettingsPage);
        Assert.StartsWith("Paramètres > Système > Écran > Paramètres avancés de l'écran : choisissez 165 Hz.", refresh.Advice, StringComparison.Ordinal);
        Assert.Null(Get(findings, "M14.hdr.display-1").SettingsPage);
    }

    [Fact]
    public async Task Lower_refresh_in_hdr_with_full_colors_is_only_an_optimisation()
    {
        var monitor = Monitor(refresh: 120, color: new AdvancedColorInfo(true, true, ColorEncoding.Rgb, 10));

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        var refresh = Get(findings, "M14.refresh.display-1");
        Assert.Equal(FindingStatus.Improvable, refresh.Status);
        Assert.Contains("RGB", refresh.Advice, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M14.bit-depth.display-1").Status);
        Assert.Equal("activé", Get(findings, "M14.hdr.display-1").Current);
        Assert.Equal("ms-settings:display", Get(findings, "M14.hdr.display-1").SettingsPage);
    }

    /// <summary>Un écran laissé à sa fréquence d'origine, tout près de son maximum : une information, HDR ou non ; le bouton d'essai reste.</summary>
    [Theory]
    [InlineData(165, 170, false, FindingStatus.Info)]
    [InlineData(165, 170, true, FindingStatus.Info)]
    [InlineData(144, 155, false, FindingStatus.Info)]
    [InlineData(144, 165, false, FindingStatus.Warning)]
    [InlineData(144, 165, true, FindingStatus.Improvable)]
    [InlineData(60, 75, false, FindingStatus.Warning)]
    [InlineData(59.94, 60, false, FindingStatus.Ok)]
    public async Task A_small_refresh_gap_is_only_an_information(double current, int maximum, bool hdr, FindingStatus expected)
    {
        var monitor = Monitor(refresh: current, color: new AdvancedColorInfo(true, hdr, ColorEncoding.Rgb, 10)) with { Modes = [new DisplayMode(3440, 1440, 60), new DisplayMode(3440, 1440, maximum)] };

        var refresh = Get(await Detect(DesktopWithDedicatedGpu, monitor), "M14.refresh.display-1");

        Assert.Equal(expected, refresh.Status);
        Assert.Equal(expected != FindingStatus.Ok, refresh.Fixable);
        if (expected == FindingStatus.Info)
        {
            Assert.Equal(current + " Hz", refresh.Current);
            Assert.StartsWith($"Votre écran propose {maximum} Hz et tourne à {current} Hz : l'écart est faible", refresh.Explanation, StringComparison.Ordinal);
            Assert.StartsWith("Rien d'obligatoire", refresh.Advice, StringComparison.Ordinal);
            Assert.EndsWith("Rien à signaler.", Maus.Core.Follow.NewPartView.Line(new("M14.refresh.display-1", "M14", refresh.Title, refresh.Status, refresh.Current)), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// « Dynamique » : Windows monte de lui-même jusqu'au maximum de l'écran. Ce n'est ni un écart ni un « Conforme », et l'essai, qui mettrait une
    /// fréquence fixe à la place, n'est pas proposé. Même réponse quelle que soit celle des deux que Windows donne d'abord.
    /// </summary>
    [Theory]
    [InlineData(60)]
    [InlineData(165)]
    public async Task A_dynamic_screen_that_reaches_its_maximum_is_only_an_information(double read)
    {
        var refresh = Get(await Detect(DesktopWithDedicatedGpu, Monitor(refresh: read) with { Dynamic = new(60, 165) }), "M14.refresh.display-1");

        Assert.Equal((FindingStatus.Info, Severity.Info), (refresh.Status, refresh.Severity));
        Assert.Equal("dynamique (60 ou 165 Hz)", refresh.Current);
        Assert.Equal("au choix de l'utilisateur", refresh.Expected);
        Assert.EndsWith("165 Hz quand l'image doit être fluide, 60 Hz le reste du temps pour économiser l'énergie.", refresh.Explanation, StringComparison.Ordinal);
        Assert.StartsWith("Rien à faire si cela vous convient. Si un jeu reste à 60 Hz, désactivez « Fréquence de rafraîchissement dynamique »", refresh.Advice, StringComparison.Ordinal);
        Assert.Equal("ms-settings:display-advanced", refresh.SettingsPage);
        Assert.False(refresh.Fixable);
    }

    /// <summary>La plus haute des deux fréquences reste sous le maximum : le verdict d'une fréquence fixe, mais toujours sans essai.</summary>
    [Theory]
    [InlineData(120, 240, FindingStatus.Warning)]
    [InlineData(144, 155, FindingStatus.Info)]
    public async Task A_dynamic_screen_below_its_maximum_keeps_the_verdict_of_its_highest_rate(int highest, int maximum, FindingStatus expected)
    {
        var monitor = Monitor(refresh: 60) with { Modes = [new DisplayMode(3440, 1440, 60), new DisplayMode(3440, 1440, maximum)] };

        var refresh = Get(await Detect(DesktopWithDedicatedGpu, monitor with { Dynamic = new(60, highest) }), "M14.refresh.display-1");

        var atHighest = Get(await Detect(DesktopWithDedicatedGpu, monitor with { RefreshHz = highest }), "M14.refresh.display-1");
        Assert.Equal((expected, atHighest.Severity), (refresh.Status, refresh.Severity));
        Assert.Equal(expected, atHighest.Status);
        Assert.Equal($"dynamique (60 ou {highest} Hz)", refresh.Current);
        Assert.StartsWith(atHighest.Explanation, refresh.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("Essayer", refresh.Advice, StringComparison.Ordinal);
        Assert.True(atHighest.Fixable);
        Assert.False(refresh.Fixable);
        if (expected == FindingStatus.Warning)
        {
            Assert.Equal((atHighest.Expected, atHighest.Advice), (refresh.Expected, refresh.Advice));
        }
        else
        {
            Assert.Equal("au choix de l'utilisateur", refresh.Expected);
        }
    }

    /// <summary>
    /// Portable « Dynamique », sous son maximum : le constat dit que Windows suit ce que vous faites, le conseil n'ajoute donc pas que c'est la batterie.
    /// Le reste du conseil est celui d'une fréquence fixe, qui garde sa phrase.
    /// </summary>
    [Fact]
    public async Task A_dynamic_laptop_panel_is_not_told_that_the_battery_lowers_its_rate()
    {
        var laptop = DesktopWithDedicatedGpu with { FormFactor = FormFactor.Laptop, HasBattery = true };
        var panel = Monitor(refresh: 120, output: OutputTechnology.Internal);

        var ordinary = Get(await Detect(laptop, panel), "M14.refresh.display-1");
        var dynamic = Get(await Detect(laptop, panel with { Dynamic = new(60, 120) }), "M14.refresh.display-1");

        Assert.Equal((FindingStatus.Warning, FindingStatus.Warning), (ordinary.Status, dynamic.Status));
        Assert.Equal(dynamic.Advice + " Sur un portable, la fréquence maximale est conseillée sur secteur ; la fréquence dynamique (DRR) la baisse d'elle-même sur batterie.", ordinary.Advice);
    }

    /// <summary>
    /// Couleurs compressées : le signal vidéo est à la plus haute des deux fréquences. « À 60 Hz », la phrase ferait descendre encore plus bas pour rien.
    /// Seule cette phrase change, et un écran ordinaire garde la sienne.
    /// </summary>
    [Fact]
    public async Task Compressed_colors_are_told_at_the_highest_rate_of_a_dynamic_screen()
    {
        var monitor = Monitor(refresh: 60, output: OutputTechnology.Hdmi, color: new AdvancedColorInfo(true, true, ColorEncoding.YCbCr422, 10));

        var ordinary = Get(await Detect(DesktopWithDedicatedGpu, monitor), "M14.color-encoding.display-1");
        var dynamic = Get(await Detect(DesktopWithDedicatedGpu, monitor with { Dynamic = new(60, 120) }), "M14.color-encoding.display-1");

        Assert.StartsWith("En HDR à 60 Hz, votre câble compresse les couleurs", ordinary.Explanation, StringComparison.Ordinal);
        Assert.StartsWith("En HDR à 120 Hz, votre câble compresse les couleurs", dynamic.Explanation, StringComparison.Ordinal);
        Assert.Equal(ordinary with { Explanation = dynamic.Explanation }, dynamic);
    }

    /// <summary>Deux écrans, un seul réglé sur « Dynamique » : l'autre garde mot pour mot le constat qu'il a sans lui, essai compris.</summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public async Task Only_the_dynamic_screen_changes_its_finding(int dynamicPlace, int ordinaryPlace)
    {
        var dynamic = Monitor(refresh: 60) with { Dynamic = new(60, 165) };
        var ordinary = Monitor(refresh: 60) with { MonitorName = "ZX27", SourceName = @"\\.\DISPLAY2" };
        DisplayPath[] Screens(DisplayPath first) => dynamicPlace == 1 ? [first, ordinary] : [ordinary, first];

        var findings = await Detect(DesktopWithDedicatedGpu, Screens(dynamic));

        Assert.Equal((FindingStatus.Info, false), (Get(findings, $"M14.refresh.display-{dynamicPlace}").Status, Get(findings, $"M14.refresh.display-{dynamicPlace}").Fixable));
        var refresh = Get(findings, $"M14.refresh.display-{ordinaryPlace}");
        Assert.Equal((FindingStatus.Warning, "60 Hz", true), (refresh.Status, refresh.Current, refresh.Fixable));
        Assert.Equal(Get(await Detect(DesktopWithDedicatedGpu, Screens(dynamic with { Dynamic = null })), refresh.Id), refresh);
    }

    /// <summary>Une liste de modes qui ne va pas avec l'écran ne permet pas plus de conclure pour « Dynamique » que pour une fréquence fixe.</summary>
    [Fact]
    public async Task An_unreadable_maximum_stays_unknown_for_a_dynamic_screen()
    {
        var refresh = Get(await Detect(DesktopWithDedicatedGpu, Monitor(refresh: 60) with { Dynamic = new(60, 165), Modes = [new DisplayMode(1920, 1080, 60)] }), "M14.refresh.display-1");

        Assert.Equal((FindingStatus.Unknown, null), (refresh.Status, refresh.Current));
    }

    /// <summary>
    /// Une marque posée sur « 60 Hz » quand MAUS ne reconnaissait pas « Dynamique » : elle vaut encore si l'écran reste sous son maximum. S'il
    /// l'atteint, il n'y a plus rien à marquer ; elle reste dans les préférences, et vaut de nouveau si l'écran revient à 60 Hz fixes. Elle ne vaut pas
    /// pour un écran que l'ancienne version disait à une autre fréquence.
    /// </summary>
    [Fact]
    public async Task A_wanted_mark_put_before_dynamic_was_recognised_is_not_lost()
    {
        async Task<Finding> Read(DynamicRefresh? dynamic, double read = 60) => Get(await Detect(DesktopWithDedicatedGpu, Monitor(refresh: read) with { Dynamic = dynamic }), "M14.refresh.display-1");
        var marked = UserPreferences.Default.Acknowledge(await Read(null), DateTimeOffset.UnixEpoch);
        Finding Shown(Finding finding) => Acknowledgements.Apply(new ModuleResult("M14", "Écran", [finding], TimeSpan.Zero), marked).Findings[0];

        Assert.Equal(FindingStatus.Warning, Shown(await Read(new(60, 120))).AcknowledgedFrom);
        Assert.Null(Shown(await Read(new(60, 120), read: 120)).AcknowledgedFrom);
        Assert.Equal((FindingStatus.Info, null), (Shown(await Read(new(60, 165))).Status, Shown(await Read(new(60, 165))).AcknowledgedFrom));
        Assert.Equal(FindingStatus.Warning, Shown(await Read(null)).AcknowledgedFrom);
    }

    /// <summary>L'identifiant ne dit que la place de l'écran : une marque « voulu » ne vaut que pour l'écran sur lequel elle a été posée.</summary>
    [Fact]
    public async Task A_wanted_mark_is_kept_for_its_screen_and_not_for_another_one_at_the_same_place()
    {
        async Task<Finding> At60(string? name, bool hdr = false) => Get(
            await Detect(DesktopWithDedicatedGpu, Monitor(refresh: 60, color: new AdvancedColorInfo(true, hdr, ColorEncoding.Rgb, 10)) with { MonitorName = name! }), "M14.refresh.display-1");

        var marked = UserPreferences.Default.Acknowledge(await At60("ZX27"), DateTimeOffset.UnixEpoch);

        Assert.NotNull(marked.AcknowledgementFor(await At60("ZX27")));
        Assert.NotNull(marked.AcknowledgementFor(await At60("ZX27", hdr: true)));
        Assert.Null(marked.AcknowledgementFor(await At60("QW32")));

        // Posée dans une autre langue, elle n'invite pas non plus à marquer de nouveau un autre écran.
        var english = marked with { Acknowledged = [marked.Acknowledged[0] with { Language = "en", Current = "other" }] };
        Assert.NotNull(english.OtherLanguageMarkFor(await At60("ZX27")));
        Assert.Null(english.OtherLanguageMarkFor(await At60("QW32")));

        // Un nom qui manque, dans la marque (plus ancienne) ou dans le constat, ne prouve pas que l'écran a changé.
        var older = marked with { Acknowledged = [marked.Acknowledged[0] with { Item = null }] };
        Assert.NotNull(older.AcknowledgementFor(await At60("QW32")));
        Assert.NotNull(marked.AcknowledgementFor(await At60(null)));
    }

    [Fact]
    public async Task Hdr_with_chroma_subsampling_on_hdmi_is_a_warning_and_suggests_displayport()
    {
        var monitor = Monitor(refresh: 144.0, output: OutputTechnology.Hdmi, color: new AdvancedColorInfo(true, true, ColorEncoding.YCbCr422, 10)) with
        {
            Width = 3840,
            Height = 2160,
            NativeWidth = 3840,
            NativeHeight = 2160,
            Modes = [new DisplayMode(3840, 2160, 60), new DisplayMode(3840, 2160, 120), new DisplayMode(3840, 2160, 144)],
        };

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        var encoding = Get(findings, "M14.color-encoding.display-1");
        Assert.Equal(FindingStatus.Warning, encoding.Status);
        Assert.Contains("texte bave", encoding.Explanation, StringComparison.Ordinal);
        Assert.Contains("DisplayPort", encoding.Advice, StringComparison.Ordinal);
        Assert.False(encoding.Fixable);
        var connector = Get(findings, "M14.connector.display-1");
        Assert.Equal(FindingStatus.Info, connector.Status);
        Assert.Equal("HDMI", connector.Current);
        Assert.Contains("DisplayPort", connector.Advice, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M14.refresh.display-1").Status);
    }

    [Fact]
    public async Task Eight_bits_in_hdr_is_informative()
    {
        var monitor = Monitor(refresh: 165, color: new AdvancedColorInfo(true, true, ColorEncoding.Rgb, 8));

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        var depth = Get(findings, "M14.bit-depth.display-1");
        Assert.Equal(FindingStatus.Info, depth.Status);
        Assert.Contains("banding", depth.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Monitor_on_the_motherboard_of_a_desktop_is_a_problem()
    {
        var monitor = Monitor(refresh: 60) with { AdapterDevicePath = IntelPath, AdapterName = "Intel(R) UHD Graphics 630" };

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        var adapter = Get(findings, "M14.adapter.display-1");
        Assert.Equal(FindingStatus.Problem, adapter.Status);
        Assert.Equal(Severity.High, adapter.Severity);
        Assert.Contains("carte mère", adapter.Explanation, StringComparison.Ordinal);
        Assert.Contains("NVIDIA GeForce RTX 2080 Ti", adapter.Expected, StringComparison.Ordinal);
        Assert.Equal("M14.adapter.display-1", findings[0].Id);
    }

    [Fact]
    public async Task Adapter_is_matched_by_name_when_the_device_path_is_missing()
    {
        var monitor = Monitor(refresh: 60) with { AdapterDevicePath = null, AdapterName = "Intel(R) UHD Graphics 630" };

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        Assert.Equal(FindingStatus.Problem, Get(findings, "M14.adapter.display-1").Status);
    }

    [Fact]
    public async Task Unmatched_adapter_is_unknown()
    {
        var monitor = Monitor(refresh: 60) with { AdapterDevicePath = null, AdapterName = "Carte inconnue" };

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M14.adapter.display-1").Status);
    }

    [Fact]
    public async Task Laptop_internal_panel_on_integrated_gpu_is_normal()
    {
        var laptop = DesktopWithDedicatedGpu with { FormFactor = FormFactor.Laptop, HasBattery = true };
        var panel = Monitor(refresh: 60, output: OutputTechnology.Internal) with
        {
            MonitorName = string.Empty,
            AdapterDevicePath = IntelPath,
            Modes = [new DisplayMode(3440, 1440, 60), new DisplayMode(3440, 1440, 144)],
        };

        var findings = await Detect(laptop, panel);

        Assert.DoesNotContain(findings, f => f.Id.StartsWith("M14.adapter", StringComparison.Ordinal));
        var refresh = Get(findings, "M14.refresh.display-1");
        Assert.Contains("secteur", refresh.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("Module", refresh.Advice, StringComparison.Ordinal);
        Assert.Equal("Écran 1 : écran intégré", refresh.Category);
        Assert.Equal("dalle intégrée", Get(findings, "M14.connector.display-1").Current);
    }

    [Fact]
    public async Task Unreadable_display_configuration_is_unknown()
    {
        var findings = await new DisplayModule(new FakeDisplays(null)).DetectAsync(TestContext.Create(), CancellationToken.None);

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M14.displays").Status);
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning);
    }

    [Fact]
    public async Task No_active_display_is_unknown()
    {
        var findings = await Detect(DesktopWithDedicatedGpu);

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M14.displays").Status);
    }

    [Fact]
    public async Task Missing_refresh_or_modes_are_unknown()
    {
        var noRefresh = Monitor(refresh: null);
        var noModes = Monitor(refresh: 60) with { Modes = [], NativeWidth = null, NativeHeight = null };

        var findings = await Detect(DesktopWithDedicatedGpu, noRefresh, noModes);

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M14.refresh.display-1").Status);
        Assert.Equal(FindingStatus.Unknown, Get(findings, "M14.refresh.display-2").Status);
        Assert.Equal(FindingStatus.Unknown, Get(findings, "M14.hdr.display-1").Status);
        Assert.DoesNotContain(findings, f => f.Id == "M14.color-encoding.display-1");
    }

    [Fact]
    public async Task Inconsistent_mode_list_is_unknown_instead_of_a_false_alarm()
    {
        // Constaté le 29/09/2026 : liste générique jusqu'à 2560×1600 à 60 Hz et mode préféré 1024×768 pour un écran en 3440×1440 à 165 Hz.
        var monitor = Monitor(refresh: 164.9) with
        {
            NativeWidth = 1024,
            NativeHeight = 768,
            Modes = [new DisplayMode(1024, 768, 60), new DisplayMode(1920, 1080, 60), new DisplayMode(2560, 1600, 60)],
        };

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        var refresh = Get(findings, "M14.refresh.display-1");
        Assert.Equal(FindingStatus.Unknown, refresh.Status);
        Assert.Contains("3440×1440", refresh.Explanation, StringComparison.Ordinal);
        Assert.StartsWith("Cela arrive quand l'écran est en veille", refresh.Advice, StringComparison.Ordinal);
        Assert.Contains("redémarrez le PC", refresh.Advice, StringComparison.Ordinal);
        Assert.Equal("ms-settings:display", refresh.SettingsPage);
        Assert.Equal(FindingStatus.Unknown, Get(findings, "M14.resolution.display-1").Status);
    }

    [Fact]
    public async Task Resolution_above_the_preferred_mode_is_not_called_stretched()
    {
        // Résolution virtuelle (DSR) : le mode affiché dépasse le mode préféré, l'image n'est pas « étirée ».
        var monitor = Monitor(refresh: 165) with { Width = 5160, Height = 2160, Modes = [new DisplayMode(3440, 1440, 165), new DisplayMode(5160, 2160, 165)] };

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        var resolution = Get(findings, "M14.resolution.display-1");
        Assert.Equal(FindingStatus.Unknown, resolution.Status);
        Assert.Contains("DSR", resolution.Explanation, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M14.refresh.display-1").Status);
    }

    [Fact]
    public void Active_hdr_counts_as_supported_even_without_the_capability_bit()
    {
        var color = DisplayParsers.FromAdvancedColorInfo2(0, 0, 8, (int)AdvancedColorMode.Hdr);

        Assert.True(color.HdrSupported);
        Assert.True(color.HdrActive);
        Assert.False(DisplayParsers.FromAdvancedColorInfo2(0, 0, 8, (int)AdvancedColorMode.Sdr).HdrSupported);
    }

    [Fact]
    public async Task Non_native_resolution_is_informative()
    {
        var monitor = Monitor(refresh: 165) with { Width = 2560, Height = 1080, Modes = [new DisplayMode(2560, 1080, 165), new DisplayMode(3440, 1440, 165)] };

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        var resolution = Get(findings, "M14.resolution.display-1");
        Assert.Equal(FindingStatus.Info, resolution.Status);
        Assert.Equal("2560×1080", resolution.Current);
        Assert.Equal("3440×1440", resolution.Expected);
        Assert.Equal("ms-settings:display", resolution.SettingsPage);
    }

    [Fact]
    public async Task Sixty_hertz_office_monitor_gets_no_variable_refresh_reminder()
    {
        var monitor = Monitor(refresh: 60) with { Modes = [new DisplayMode(1920, 1080, 60)], Width = 1920, Height = 1080, NativeWidth = 1920, NativeHeight = 1080 };

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        Assert.DoesNotContain(findings, f => f.Id == "M14.vrr");
        Assert.Equal(FindingStatus.Ok, Get(findings, "M14.refresh.display-1").Status);
    }

    [Fact]
    public async Task Vga_connector_is_informative()
    {
        var monitor = Monitor(refresh: 60, output: OutputTechnology.Hd15) with { Modes = [new DisplayMode(3440, 1440, 60)] };

        var findings = await Detect(DesktopWithDedicatedGpu, monitor);

        var connector = Get(findings, "M14.connector.display-1");
        Assert.Equal(FindingStatus.Info, connector.Status);
        Assert.Contains("DisplayPort", connector.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Windows_graphics_settings_are_listed()
    {
        var registry = new FakeRegistry().Set(
            RegistryHive.CurrentUser,
            @"Software\Microsoft\DirectX\UserGpuPreferences",
            "DirectXUserGlobalSettings",
            "SwapEffectUpgradeEnable=1;AutoHDREnable=0;VRROptimizeEnable=1;");

        var findings = await new DisplayModule(new FakeDisplays([Monitor(refresh: 165)])).DetectAsync(TestContext.Create(registry, hardware: DesktopWithDedicatedGpu), CancellationToken.None);

        var settings = Get(findings, "M14.windows-graphics-settings");
        Assert.Equal(FindingStatus.Info, settings.Status);
        Assert.Equal("Auto HDR désactivé, optimisations des jeux en fenêtre activé, fréquence variable Windows activé", settings.Current);
        Assert.Equal("ms-settings:display-advancedgraphics", settings.SettingsPage);
    }

    [Fact]
    public async Task Denied_graphics_settings_are_unknown()
    {
        var registry = new FakeRegistry().Deny(RegistryHive.CurrentUser, @"Software\Microsoft\DirectX\UserGpuPreferences");

        var findings = await new DisplayModule(new FakeDisplays([Monitor(refresh: 165)])).DetectAsync(TestContext.Create(registry, hardware: DesktopWithDedicatedGpu), CancellationToken.None);

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M14.windows-graphics-settings").Status);
    }

    [Fact]
    public void Public_constructor_exposes_module_identity()
    {
        var module = new DisplayModule();

        Assert.Equal("M14", module.Id);
        Assert.Equal("Écran : fréquence et HDR", module.Title);
        Assert.Equal(140, module.Order);
    }

    private static Task<IReadOnlyList<Finding>> Detect(HardwareProfile hardware, params DisplayPath[] paths) =>
        new DisplayModule(new FakeDisplays(paths)).DetectAsync(TestContext.Create(hardware: hardware), CancellationToken.None);

    private static Finding Get(IReadOnlyList<Finding> findings, string id) => findings.Single(f => f.Id == id);

    private static DisplayPath Monitor(double? refresh, OutputTechnology output = OutputTechnology.DisplayPortExternal, AdvancedColorInfo? color = null) => new()
    {
        MonitorName = "AW3423DWF",
        SourceName = @"\\.\DISPLAY1",
        AdapterDevicePath = NvidiaPath,
        AdapterName = "NVIDIA GeForce RTX 2080 Ti",
        Output = output,
        Width = 3440,
        Height = 1440,
        RefreshHz = refresh,
        NativeWidth = 3440,
        NativeHeight = 1440,
        Modes =
        [
            new DisplayMode(1920, 1080, 60),
            new DisplayMode(1920, 1080, 240),
            new DisplayMode(3440, 1440, 60),
            new DisplayMode(3440, 1440, 100),
            new DisplayMode(3440, 1440, 120),
            new DisplayMode(3440, 1440, 144),
            new DisplayMode(3440, 1440, 165),
        ],
        Color = color,
    };

    private sealed class FakeDisplays(IReadOnlyList<DisplayPath>? paths) : IDisplayConfigReader
    {
        public IReadOnlyList<DisplayPath>? ReadActivePaths() => paths;
    }
}
