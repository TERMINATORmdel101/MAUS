using System.Reflection;
using Maus.App.Appearance;
using Maus.App.ViewModels.Workshop;
using Maus.Core.Engine.Broker;
using Maus.Core.Hardware;
using Maus.Core.Preferences;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Memory;

namespace Maus.App.Tests;

/// <summary>
/// Fiches mémoire et carte graphique de « Mon PC » (0.8.8) et outils de passionnés rangés dans le mode technicien : ce qui est lu
/// est dit avec sa source, ce qui ne l'est pas est « non lu », et rien n'affirme qu'un BIOS est modifié.
/// </summary>
public sealed class HardwareSheetTests
{
    private static HardwareInventory Inventory(IReadOnlyList<MemoryModuleInfo>? memory = null, IReadOnlyList<GpuIdentity>? gpus = null) => new(
        new CpuIdentity("Ryzen 7 d'essai", "AMD", null, 8, 16, 3800, null, null, null, [], false, false, false),
        new BoardIdentity("Carte", "X670", "AMI", "1.20", new DateTime(2025, 1, 2)),
        memory ?? [],
        gpus ?? [],
        [],
        []);

    private static IReadOnlyList<ComponentCardViewModel> Cards(HardwareInventory inventory, bool technician, IReadOnlyList<SpdModule>? spd = null) =>
        ComponentCardViewModel.From(inventory, SafetyLimits.Load(), _ => { }, spd, technician: technician);

    private static Dictionary<string, string> Lines(ComponentCardViewModel card) => card.Lines.ToDictionary(l => l.Label, l => l.Value, StringComparer.Ordinal);

    private static MemoryModuleInfo Module(string? formFactor = "DIMM", int? ranks = 2) =>
        new("DIMM_A2", 16L << 30, 6000, 4800, "G.Skill", "F5-6000J3038F16G", 5, 1100, 1100, 1350, formFactor, ranks);

    private static GpuIdentity Nvidia(string name = "NVIDIA GeForce RTX 2080 Ti", double? max = 400) => new(
        new GpuInfo(name, HardwareVendor.Nvidia, "32.0.15.6094", null, @"PCI\VEN_10DE&DEV_1E07", false),
        11L << 30,
        new NvidiaGpuState { Name = name, VbiosVersion = "90.02.17.00.04", PowerLimitWatts = 250, DefaultPowerLimitWatts = 250, MaxPowerLimitWatts = max });

    private static GpuIdentity Amd() => new(
        new GpuInfo("AMD Radeon RX 7900 XTX", HardwareVendor.Amd, "32.0.21001", null, @"PCI\VEN_1002&DEV_744C", false), 24L << 30, null, "113-D7020100-102");

    [Fact]
    public void The_memory_card_gives_type_ranks_and_speeds_from_the_bios_to_everyone()
    {
        var card = Cards(Inventory([Module()]), technician: false).Single(c => c.Letter == "R");
        var lines = Lines(card);

        Assert.Equal("G.Skill · F5-6000J3038F16G", lines["Marque et référence (selon le BIOS)"]);
        Assert.Equal("DIMM (selon le BIOS)", lines["Type de barrette"]);
        Assert.Equal("2 rangs, souvent dit « double face » (selon le BIOS)", lines["Rangs"]);
        Assert.Equal("annoncée 6000\u00A0MT/s · appliquée 4800\u00A0MT/s", lines["Vitesse (selon le BIOS)"]);
        Assert.Contains("DDR5", card.Subtitle, StringComparison.Ordinal);

        // Puces et profils : mode technicien seulement.
        Assert.DoesNotContain("Fabricant des puces (puce SPD)", lines.Keys);
        Assert.DoesNotContain("Révision des puces (code SPD)", lines.Keys);
        Assert.DoesNotContain(card.Lines, l => l.Label.Contains("XMP", StringComparison.Ordinal));
    }

    [Fact]
    public void Two_modules_in_slots_of_the_same_name_have_their_own_title()
    {
        var cards = Cards(Inventory([Module() with { Slot = "DIMM 1", SlotLabel = "P0 CHANNEL A / DIMM 1" }, Module() with { Slot = "DIMM 1", SlotLabel = "P0 CHANNEL B / DIMM 1" }, Module()]), technician: false);

        Assert.Equal(["Mémoire vive · P0 CHANNEL A / DIMM 1", "Mémoire vive · P0 CHANNEL B / DIMM 1", "Mémoire vive · DIMM_A2"], cards.Where(c => c.Letter == "R").Select(c => c.Title));
    }

    [Fact]
    public void What_windows_does_not_give_is_said_not_read()
    {
        var module = new MemoryModuleInfo("Soudée", 8L << 30, null, null, null, null, null, null, null, null);
        var lines = Lines(Cards(Inventory([module]), technician: true).Single(c => c.Letter == "R"));

        Assert.Equal("non lu", lines["Marque et référence (selon le BIOS)"]);
        Assert.Equal("non lu", lines["Type de barrette"]);
        Assert.Equal("non lu", lines["Rangs"]);
        Assert.Equal("annoncée non lu · appliquée non lu", lines["Vitesse (selon le BIOS)"]);
        Assert.Equal("non lu : il faut le pilote PawnIO et les droits administrateur", lines["Fabricant des puces (puce SPD)"]);
        Assert.Equal("non lu", lines["Révision des puces (code SPD)"]);
    }

    [Theory]
    [InlineData(SpdAccess.NeedsDriver, "le pilote PawnIO et les droits administrateur")]
    [InlineData(SpdAccess.NeedsRights, "les droits administrateur")]
    [InlineData(SpdAccess.Blocked, "la carte mère bloque peut-être l'accès")]
    [InlineData(SpdAccess.Failed, "la lecture des puces a échoué")]
    public void Unread_memory_chips_say_what_is_missing(SpdAccess access, string expected)
    {
        var card = ComponentCardViewModel.From(Inventory([Module()]), SafetyLimits.Load(), _ => { }, technician: true, access: access).Single(c => c.Letter == "R");
        var lines = Lines(card);

        foreach (var line in new[] { lines["Fabricant des puces (puce SPD)"], lines["Profils XMP / EXPO"] })
        {
            Assert.Contains(expected, line, StringComparison.Ordinal);
            Assert.Equal(access == SpdAccess.NeedsDriver, line.Contains("PawnIO", StringComparison.Ordinal));
        }
    }

    /// <summary>Le BIOS ne laisse lire que le début de la puce : les profils sont plus loin, et la fiche ne dit pas qu'il n'y en a pas.</summary>
    [Fact]
    public void Profiles_beyond_what_the_bios_lets_maus_read_are_not_said_absent()
    {
        var jedec = new SpdProfile(ProfileKind.Jedec, 1, "JEDEC", null, 5600, 0.357, [new MemoryTiming("tCL", TimingGroup.Primary, 46)], 1.1, 1.1, 1.8);
        string Profiles(SpdModule chip) => Lines(Cards(Inventory([Module()]), technician: true, [chip]).Single(c => c.Letter == "R"))["Profils XMP / EXPO"];
        var whole = new SpdModule { Slot = 0, MemoryType = "DDR5", ModuleType = "UDIMM", Profiles = [jedec] };

        Assert.StartsWith("aucun · standard JEDEC", Profiles(whole), StringComparison.Ordinal);
        Assert.StartsWith("non lus : le BIOS protège la puce · standard JEDEC", Profiles(whole with { FirstPageOnly = true }), StringComparison.Ordinal);
        Assert.Contains("5600", Profiles(whole with { FirstPageOnly = true }), StringComparison.Ordinal);
        Assert.Equal("non lus : le BIOS protège la puce", Profiles(whole with { FirstPageOnly = true, Profiles = [] }));
    }

    /// <summary>Windows annonce une batterie sans la décrire : la carte existe, le dit, et garde l'historique et le rapport de Windows.</summary>
    [Fact]
    public void A_battery_that_windows_does_not_describe_still_has_a_card()
    {
        IReadOnlyList<ComponentCardViewModel> Battery(HardwareInventory inventory, bool hasBattery) =>
            [.. ComponentCardViewModel.From(inventory, SafetyLimits.Load(), _ => { }, batteryReport: () => Task.CompletedTask,
                batteryHistory: () => Task.FromResult(new BatteryHistoryResult(null)), hasBattery: hasBattery).Where(c => c.Letter == "B")];
        var described = Inventory() with { Batteries = [new BatteryIdentity("Batterie d'essai", "Marque d'essai", 50000, 45000, 12000, 100)] };

        var card = Assert.Single(Battery(Inventory(), hasBattery: true));
        Assert.Equal("Windows annonce une batterie, mais sa capacité n'a pas pu être lue.", card.Subtitle);
        Assert.True(card.HasHistory);
        Assert.True(card.HasAction);
        Assert.False(card.HasSearch);
        Assert.Empty(Battery(Inventory(), hasBattery: false));
        Assert.StartsWith("Marque d'essai", Assert.Single(Battery(described, hasBattery: true)).Subtitle, StringComparison.Ordinal);
    }

    /// <summary>Un audit reconnaît un PC fixe : sa « batterie » est un onduleur, la carte part.</summary>
    [Fact]
    public void The_battery_card_goes_when_the_audit_says_it_is_not_one() => UiThread.Run(async () =>
    {
        var engine = DispatchProxy.Create<IMausEngine, FakeEngine>();
        ((FakeEngine)(object)engine).Answers["ReadInventoryAsync"] = _ => new InventoryReading(Inventory(), null, null, SpdRead: false);
        EngineHost.Current = engine;
        var own = true;
        using var workshop = new WorkshopViewModel((_, _) => true, new MemoryPreferencesStore()) { Section = WorkshopViewModel.SectionPc, HasOwnBattery = () => own };
        workshop.IsActive = true;
        await Until(() => workshop.Components.Any(c => c.Letter == "B"));

        own = false;
        workshop.RefreshBattery();

        Assert.DoesNotContain(workshop.Components, c => c.Letter == "B");
    });

    [Fact]
    public void Letters_that_only_come_from_a_french_word_are_icons_and_keep_their_color()
    {
        var details = new MachineDetails(
            new SystemIdentity("Marque", "PC", FormFactor.Desktop, new Maus.Core.Platform.WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 1000), "64 bits", null, null, FirmwareKind.Uefi, true, null, false),
            null, [new DisplayIdentity("Écran d'essai", null, "HDMI", 1920, 1080, 60, null, null, null, null, null)], [], []);
        var cards = ComponentCardViewModel.From(Inventory([Module()], [Nvidia()]), SafetyLimits.Load(), _ => { }, details: details);

        Assert.All(cards.Where(c => c.Letter is "C" or "E"), c => Assert.InRange(Assert.Single(c.Tile), '\uE000', '\uF8FF'));
        Assert.Equal(2, cards.Count(c => c.Tile != c.Letter));

        // Le nom de Windows dit déjà l'édition ; son nom interne (« Professional », « Core ») n'est pas affiché.
        var windows = Lines(cards.Single(c => c.Letter == "W"));
        Assert.Equal("25H2 · build 26200.1000", windows["Version de Windows"]);
        Assert.Contains("Démarrage sécurisé (Secure Boot)", windows.Keys);
    }

    [Theory]
    [InlineData(false, false, "Windows n'en montre aucune (absente, ou coupée dans le BIOS)")]
    [InlineData(false, true, "non lue")]
    [InlineData(true, false, "lisible avec « Toutes les fonctionnalités », en haut de la fenêtre")]
    public void A_tpm_that_is_not_shown_says_why(bool needsRights, bool unread, string expected)
    {
        var details = new MachineDetails(
            new SystemIdentity("Marque", "PC", FormFactor.Desktop, new Maus.Core.Platform.WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 1000), "64 bits", null, null, FirmwareKind.Uefi, true, null, needsRights, unread),
            null, [], [], []);
        var card = ComponentCardViewModel.From(Inventory([Module()]), SafetyLimits.Load(), _ => { }, details: details).Single(c => c.Letter == "W");

        Assert.Equal(TestBench.Shown(expected), TestBench.Shown(Lines(card)["Puce TPM"]));
    }

    [Theory]
    [InlineData(NetworkKind.Ethernet, false, null, "câble (Ethernet) · non connecté")]
    [InlineData(NetworkKind.WiFi, true, null, "Wi-Fi · connecté")]
    [InlineData(NetworkKind.WiFi, true, 1_000_000_000L, "Wi-Fi · connecté · 1 Gbit/s")]
    public void The_network_card_has_an_icon_and_says_how_it_is_connected(NetworkKind kind, bool connected, long? speed, string expected)
    {
        var details = new MachineDetails(
            new SystemIdentity("Marque", "PC", FormFactor.Desktop, new Maus.Core.Platform.WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 1000), "64 bits", null, null, FirmwareKind.Uefi, true, null, false),
            null, [], [new NetworkAdapterIdentity("Réseau", "Carte d'essai", kind, connected, speed)], []);
        var card = ComponentCardViewModel.From(Inventory([Module()]), SafetyLimits.Load(), _ => { }, details: details).Single(c => c.Letter == "N");

        Assert.InRange(Assert.Single(card.Tile), '\uE000', '\uF8FF');
        Assert.Equal(TestBench.Shown(expected), TestBench.Shown(Lines(card)["Carte d'essai"]));
    }

    [Theory]
    [InlineData(1, "1 périphérique audio")]
    [InlineData(2, "2 périphériques audio")]
    public void The_number_of_audio_devices_agrees_with_its_word(int count, string expected)
    {
        var details = new MachineDetails(
            new SystemIdentity("Marque", "PC", FormFactor.Desktop, new Maus.Core.Platform.WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 1000), "64 bits", null, null, FirmwareKind.Uefi, true, null, false),
            null, [], [], [.. Enumerable.Range(1, count).Select(i => new AudioDeviceIdentity("Sortie " + i, null))]);
        var cards = ComponentCardViewModel.From(Inventory([Module()]), SafetyLimits.Load(), _ => { }, details: details);

        Assert.Equal(expected, cards.Single(c => c.Letter == "S").Subtitle);
    }

    [Fact]
    public void Soldered_memory_keeps_the_type_the_bios_gives()
    {
        var module = new MemoryModuleInfo("Soudée", 8L << 30, null, 6400, null, null, null, null, null, null, Type: "LPDDR5");

        Assert.Contains("LPDDR5", Cards(Inventory([module]), technician: false).Single(c => c.Letter == "R").Subtitle, StringComparison.Ordinal);
    }

    /// <summary>Attend, sur le fil de la fenêtre, qu'une lecture en arrière-plan ait produit son effet.</summary>
    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    [Fact]
    public void The_sheet_is_shown_before_the_memory_chips_are_read() => UiThread.Run(async () =>
    {
        var engine = DispatchProxy.Create<IMausEngine, FakeEngine>();
        var fake = (FakeEngine)(object)engine;
        var chips = new TaskCompletionSource<InventoryReading>();
        var inventory = Inventory([Module()]);
        fake.Answers["ReadInventoryAsync"] = args => (bool)args[0]! ? chips.Task : new InventoryReading(inventory, null, null, SpdRead: false, SpdPending: true);
        EngineHost.Current = engine;
        using var workshop = new WorkshopViewModel((_, _) => true, new MemoryPreferencesStore()) { Section = WorkshopViewModel.SectionPc };

        workshop.IsActive = true;
        await Until(() => fake.Calls.Count(c => c == "ReadInventoryAsync") == 2);

        Assert.Equal("DIMM (selon le BIOS)", Lines(workshop.Components.Single(c => c.Letter == "R"))["Type de barrette"]);
        Assert.StartsWith("Fiche affichée.", workshop.InventoryStatus, StringComparison.Ordinal);
        Assert.False(workshop.IsReadingInventory);
        var processor = workshop.Components.Single(c => c.Letter == "P");

        var spd = new SpdModule { Slot = 0, MemoryType = "DDR5", ModuleType = "CUDIMM", Ranks = 1, PartNumber = "F5-6000J3038F16G" };
        chips.SetResult(new InventoryReading(inventory, null, [spd], SpdRead: true));
        await Until(() => !workshop.InventoryStatus.StartsWith("Fiche affichée.", StringComparison.Ordinal));

        Assert.Equal("CUDIMM (puce SPD)", Lines(workshop.Components.Single(c => c.Letter == "R"))["Type de barrette"]);
        Assert.Same(processor, workshop.Components.Single(c => c.Letter == "P"));
        Assert.Contains("lus dans la puce SPD", workshop.InventoryStatus, StringComparison.Ordinal);
    });

    [Theory]
    [InlineData(true, true, "bloque peut-être l'accès")]
    [InlineData(true, false, "non lu : il faut les droits administrateur")]
    [InlineData(false, false, "non lu : il faut le pilote PawnIO et les droits administrateur")]
    public void The_memory_cards_give_the_reason_the_engine_saw(bool installed, bool read, string expected) => UiThread.Run(async () =>
    {
        var saved = AppearanceManager.Current;
        try
        {
            AppearanceManager.Remember(saved with { TechnicianMode = true });
            var engine = DispatchProxy.Create<IMausEngine, FakeEngine>();
            ((FakeEngine)(object)engine).Answers["ReadInventoryAsync"] = args => (bool)args[0]!
                ? new InventoryReading(Inventory([Module()]), null, null, SpdRead: true, PawnIoInstalled: installed)
                : new InventoryReading(Inventory([Module()]), null, null, SpdRead: false, SpdPending: read, PawnIoInstalled: installed);
            EngineHost.Current = engine;
            using var workshop = new WorkshopViewModel((_, _) => true, new MemoryPreferencesStore()) { Section = WorkshopViewModel.SectionPc };

            workshop.IsActive = true;
            await Until(() => workshop.Components.Any(c => c.Letter == "R" && Lines(c)["Fabricant des puces (puce SPD)"].Contains(expected, StringComparison.Ordinal)));
            await Until(() => workshop.InventoryStatus.Contains(read ? expected : "« " + Ui.SearchSheet + " »", StringComparison.Ordinal));
        }
        finally
        {
            AppearanceManager.Remember(saved);
        }
    });

    /// <summary>Un autre programme garde le bus des barrettes : la raison est celle de la page Mémoire, jamais la carte mère.</summary>
    [Fact]
    public void A_failed_chip_read_gives_its_reason_and_is_tried_again_on_the_next_visit() => UiThread.Run(async () =>
    {
        var saved = AppearanceManager.Current;
        try
        {
            AppearanceManager.Remember(saved with { TechnicianMode = true });
            var engine = DispatchProxy.Create<IMausEngine, FakeEngine>();
            var fake = (FakeEngine)(object)engine;
            fake.Answers["ReadInventoryAsync"] = args => (bool)args[0]!
                ? new InventoryReading(Inventory([Module()]), null, null, SpdRead: true, PawnIoInstalled: true, SpdFailure: "Le bus est occupé.")
                : new InventoryReading(Inventory([Module()]), null, null, SpdRead: false, SpdPending: true, PawnIoInstalled: true);
            EngineHost.Current = engine;
            using var workshop = new WorkshopViewModel((_, _) => true, new MemoryPreferencesStore()) { Section = WorkshopViewModel.SectionPc };

            workshop.IsActive = true;
            await Until(() => workshop.InventoryStatus.StartsWith("Puces SPD illisibles", StringComparison.Ordinal));

            Assert.Contains("Le bus est occupé.", workshop.InventoryStatus, StringComparison.Ordinal);
            Assert.DoesNotContain("carte mère", workshop.InventoryStatus, StringComparison.Ordinal);
            var lines = Lines(workshop.Components.Single(c => c.Letter == "R"));
            Assert.Equal("non lu : la lecture des puces a échoué", lines["Fabricant des puces (puce SPD)"]);
            Assert.Equal("non lus : la lecture des puces a échoué", lines["Profils XMP / EXPO"]);

            workshop.IsActive = false;
            workshop.IsActive = true;
            await Until(() => fake.Calls.Count(c => c == "ReadInventoryAsync") == 4);
        }
        finally
        {
            AppearanceManager.Remember(saved);
        }
    });

    [Theory]
    [InlineData(1, 3, true)]
    [InlineData(3, 3, false)]
    [InlineData(null, 3, false)]
    public void A_slower_pcie_link_may_be_normal_at_rest(int? current, int max, bool explained)
    {
        var gpu = Nvidia();
        gpu = gpu with { Nvidia = gpu.Nvidia! with { PcieGeneration = current, PcieMaxGeneration = max, PcieWidth = 16, PcieMaxWidth = 16 } };

        var link = Lines(Cards(Inventory(gpus: [gpu]), technician: false).Single(c => c.Letter == "G"))["Lien PCIe"];

        Assert.StartsWith($"Gen {current?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"} sur {max} · 16 lignes sur 16", link, StringComparison.Ordinal);
        Assert.Equal(explained, link.Contains("peut être normal au repos", StringComparison.Ordinal));

        var unread = gpu with { Nvidia = gpu.Nvidia! with { PcieGeneration = null, PcieWidth = null } };
        Assert.Equal("non lu", Lines(Cards(Inventory(gpus: [unread]), technician: false).Single(c => c.Letter == "G"))["Lien PCIe"]);
    }

    [Theory]
    [InlineData("DDR4", "Tension de la mémoire mesurée par la carte mère")]
    [InlineData(null, "Tension mesurée par la carte mère")]
    [InlineData("DDR5", "Tension côté carte mère")]
    public void The_board_voltage_is_named_for_what_it_is(string? memoryType, string expected)
    {
        var text = WorkshopViewModel.DramVoltageText(new HardwareReading("Nuvoton NCT6687D-R", ReadingGroup.Motherboard, "DIMM", ReadingKind.Voltage, 1.1), memoryType);

        Assert.StartsWith(expected, text, StringComparison.Ordinal);
        Assert.Contains("(capteur « DIMM ») : 1.100 V", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_technician_mode_adds_the_chips_their_raw_revision_and_the_profiles_from_the_spd()
    {
        var xmp = new SpdProfile(ProfileKind.Xmp, 1, "3.0", null, 6000, 0.333, [new MemoryTiming("tCL", TimingGroup.Primary, 30)], 1.35, 1.35, 1.8);
        var spd = new SpdModule
        {
            Slot = 0,
            MemoryType = "DDR5",
            ModuleType = "CUDIMM",
            Ranks = 1,
            PartNumber = "F5-6000J3038F16G",
            DramManufacturer = "SK hynix",
            DramStepping = 0x4D,
            Profiles = [xmp],
        };

        var plain = Lines(Cards(Inventory([Module()]), technician: false, [spd]).Single(c => c.Letter == "R"));
        var technician = Lines(Cards(Inventory([Module()]), technician: true, [spd]).Single(c => c.Letter == "R"));

        // La puce SPD l'emporte sur le BIOS, pour tous ; elle est nommée comme source.
        Assert.Equal("CUDIMM (puce SPD)", plain["Type de barrette"]);
        Assert.Equal("1 rang, souvent dit « simple face » (puce SPD)", plain["Rangs"]);
        Assert.Equal("SK hynix", technician["Fabricant des puces (puce SPD)"]);
        Assert.Equal("0x4D (code brut, sans nom commercial)", technician["Révision des puces (code SPD)"]);
        Assert.Contains(technician.Keys, k => k.StartsWith("XMP", StringComparison.Ordinal));
        Assert.DoesNotContain(technician.Values, v => v.Contains("-die", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_board_card_counts_the_memory_modules()
    {
        var lines = Lines(Cards(Inventory([Module(), Module()]), technician: false).Single(c => c.Letter == "C"));

        Assert.StartsWith("2 · ", lines["Barrettes de mémoire"], StringComparison.Ordinal);
    }

    [Fact]
    public void The_graphics_card_gives_its_bios_and_applied_limit_to_everyone_and_the_rest_in_technician_mode()
    {
        var plain = Cards(Inventory(gpus: [Nvidia()]), technician: false).Single(c => c.Letter == "G");
        var lines = Lines(plain);

        Assert.Equal("90.02.17.00.04", lines["Version du BIOS de la carte"]);
        Assert.Equal("250 W", lines["Limite de puissance appliquée"]);
        Assert.DoesNotContain("Limites de puissance (par défaut / appliquée / maximale)", lines.Keys);
        Assert.DoesNotContain("Puissance de référence (NVIDIA)", lines.Keys);
        Assert.False(plain.HasGuide);

        var technician = Lines(Cards(Inventory(gpus: [Nvidia(max: 320)]), technician: true).Single(c => c.Letter == "G"));

        // La ligne à trois valeurs contient déjà la limite appliquée.
        Assert.DoesNotContain("Limite de puissance appliquée", technician.Keys);
        Assert.Equal("250 W / 250 W / 320 W", technician["Limites de puissance (par défaut / appliquée / maximale)"]);
        Assert.StartsWith("250 W, d'après la page officielle de NVIDIA lue le ", technician["Puissance de référence (NVIDIA)"], StringComparison.Ordinal);
        Assert.Equal("+28 % par rapport à la référence", technician["Limite maximale comparée à la référence"]);
        Assert.Contains("seuil choisi par MAUS", technician["Seuil"], StringComparison.Ordinal);
        Assert.StartsWith("https://www.nvidia.com/", technician["Source"], StringComparison.Ordinal);
    }

    [Fact]
    public void Far_above_the_reference_the_sentence_stays_neutral()
    {
        var card = Cards(Inventory(gpus: [Nvidia(max: 400)]), technician: true).Single(c => c.Letter == "G");
        var comparison = Lines(card)["Limite maximale comparée à la référence"];

        Assert.StartsWith("+60 % : nettement au-dessus de la référence.", comparison, StringComparison.Ordinal);
        Assert.Contains("certaines cartes d'usine haut de gamme comme d'un BIOS modifié", comparison, StringComparison.Ordinal);
        Assert.Contains("MAUS ne peut pas savoir lequel", comparison, StringComparison.Ordinal);
        foreach (var line in card.Lines)
        {
            Assert.DoesNotContain("est modifié", line.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("overclock", line.Value, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void A_chip_missing_from_the_catalog_is_only_described()
    {
        var lines = Lines(Cards(Inventory(gpus: [Nvidia("NVIDIA GeForce RTX 4070 Laptop GPU", 140)]), technician: true).Single(c => c.Letter == "G"));

        Assert.Equal("puce absente du catalogue de MAUS : pas de comparaison", lines["Puissance de référence (NVIDIA)"]);
        Assert.DoesNotContain("Limite maximale comparée à la référence", lines.Keys);
    }

    [Fact]
    public void Another_brand_gives_the_bios_written_by_its_driver_and_says_the_limits_are_not_read()
    {
        var plain = Lines(Cards(Inventory(gpus: [Amd()]), technician: false).Single(c => c.Letter == "G"));
        var technician = Lines(Cards(Inventory(gpus: [Amd()]), technician: true).Single(c => c.Letter == "G"));

        Assert.Equal("113-D7020100-102 (selon le pilote)", plain["Version du BIOS de la carte"]);
        Assert.StartsWith("non lue", plain["Limite de puissance appliquée"], StringComparison.Ordinal);
        Assert.StartsWith("non lues", technician["Limites de puissance (par défaut / appliquée / maximale)"], StringComparison.Ordinal);
    }

    /// <summary>Guide de réglage (1.0.2) : pour tous, une seule fois, jamais sur une puce graphique intégrée.</summary>
    [Fact]
    public void The_tuning_guide_shows_once_for_everyone_and_not_on_integrated_graphics()
    {
        var integrated = Amd() with { Info = Amd().Info with { IsIntegrated = true } };
        var cards = Cards(Inventory(gpus: [integrated, Nvidia(), Amd()]), technician: false).Where(c => c.Letter == "G").ToList();

        Assert.Null(cards[0].Tuning);
        Assert.False(cards[0].HasTuning);
        Assert.True(cards[1].HasTuning);
        Assert.NotNull(cards[1].Tuning);
        Assert.Null(cards[2].Tuning);
        // Sans accord, rien à lire ; avec, le guide de la bonne marque.
        Assert.Empty(cards[1].Tuning!.Steps);
        cards[1].Tuning!.GuideAccepted = true;
        Assert.Contains("GTX 900", cards[1].Tuning!.Steps[0], StringComparison.Ordinal);
        var radeon = Cards(Inventory(gpus: [Amd()]), technician: false).Single(c => c.Letter == "G").Tuning!;
        radeon.GuideAccepted = true;
        Assert.Contains("AMD Software", radeon.Steps[0], StringComparison.Ordinal);
    }

    /// <summary>La partie sur le BIOS et MPT : cachée, après un avertissement et une case, sans lien ni commande.</summary>
    [Fact]
    public void The_risky_part_stays_hidden_until_the_warning_is_accepted()
    {
        var tuning = new GpuTuningViewModel(HardwareVendor.Nvidia);

        // Sans l'accord du guide, la partie cachée ne s'ouvre pas.
        tuning.ToggleAdvancedCommand.Execute(null);
        Assert.False(tuning.ShowsAdvanced);

        tuning.GuideAccepted = true;
        Assert.NotEmpty(tuning.Steps);
        foreach (var step in tuning.Steps)
        {
            Assert.DoesNotContain("BIOS", step, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("flash", step, StringComparison.OrdinalIgnoreCase);
        }

        // Sans l'avertissement affiché, la case ne peut pas être cochée.
        tuning.Accepted = true;
        Assert.False(tuning.Accepted);
        Assert.Empty(tuning.Advanced);

        tuning.ToggleAdvancedCommand.Execute(null);
        Assert.True(tuning.ShowsAdvanced);
        Assert.Empty(tuning.Advanced);
        Assert.Contains("incendie", tuning.Warning, StringComparison.Ordinal);

        tuning.Accepted = true;
        var text = string.Join("\n", tuning.Advanced);
        Assert.Contains("NVFlash", text, StringComparison.Ordinal);
        Assert.Contains("MorePowerTool", text, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "http", "www.", "--", ".exe", ".rom" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        }

        // Refermer la partie demande d'accepter de nouveau.
        tuning.ToggleAdvancedCommand.Execute(null);
        tuning.ToggleAdvancedCommand.Execute(null);
        Assert.False(tuning.Accepted);
        Assert.Empty(tuning.Advanced);

        // Retirer l'accord du guide referme tout.
        tuning.Accepted = true;
        tuning.GuideAccepted = false;
        Assert.Empty(tuning.Steps);
        Assert.False(tuning.ShowsAdvanced);
        Assert.Empty(tuning.Advanced);
    }

    [Fact]
    public void The_guide_shows_once_in_technician_mode_without_links_tool_names_or_unsourced_figures()
    {
        var cards = Cards(Inventory(gpus: [Amd(), Nvidia()]), technician: true).Where(c => c.Letter == "G").ToList();
        var guide = Assert.Single(cards, c => c.HasGuide).Guide;

        Assert.True(guide.Count >= 6);
        foreach (var paragraph in guide.Append(Ui.GpuGuideTitle))
        {
            Assert.DoesNotContain("overclock", paragraph, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("http", paragraph, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("www.", paragraph, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("%", paragraph, StringComparison.Ordinal);
            foreach (var tool in new[] { "Afterburner", "nvflash", "amdvbflash", "GPU-Z", "Precision", "FurMark", "OCCT", "MorePowerTool", "Adrenalin", "NVIDIA App" })
            {
                Assert.DoesNotContain(tool, paragraph, StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.Contains(guide, p => p.Contains("EDC", StringComparison.Ordinal) && p.Contains("Micron", StringComparison.Ordinal));
        Assert.Contains(guide, p => p.Contains("chaleur", StringComparison.Ordinal));
    }

    [Fact]
    public void Enthusiast_tools_wait_for_the_technician_mode() => UiThread.Run(() =>
    {
        var saved = AppearanceManager.Current;
        try
        {
            AppearanceManager.Remember(saved with { TechnicianMode = false });
            using var bench = new TestBench();
            var workshop = bench.ViewModel.Workshop;

            // Fiche Mémoire : pour tous depuis la 1.0.1 (demande du porteur), et la dernière page gardée y ramène.
            workshop.Open(WorkshopViewModel.SectionMemory);
            Assert.Equal(WorkshopViewModel.SectionMemory, workshop.Section);
            Assert.True(workshop.ShowPcSections);
            workshop.Group = WorkshopViewModel.GroupTests;
            workshop.Group = WorkshopViewModel.GroupPc;
            Assert.Equal(WorkshopViewModel.SectionMemory, workshop.Section);

            workshop.ShowTestFamily(WorkshopViewModel.FamilyCpu);
            Assert.True(workshop.ShowCpuTests);
            Assert.False(workshop.ShowCoreTests);
            Assert.False(workshop.FineTuningOpen);
            workshop.ShowTestFamily(WorkshopViewModel.FamilyGpu);
            Assert.False(workshop.ShowCombinedTest);

            // Tous les pilotes : replié, mais « Voir les pilotes non signés » le déplie (un constat y renvoie).
            Assert.False(workshop.DriversListOpen);
            workshop.ShowUnsignedDriversCommand.Execute(null);
            Assert.True(workshop.DriversListOpen);

            AppearanceManager.Remember(saved with { TechnicianMode = true });
            workshop.ApplyTechnicianMode();
            Assert.True(workshop.ShowCombinedTest);
            workshop.ShowTestFamily(WorkshopViewModel.FamilyCpu);
            Assert.True(workshop.ShowCoreTests);
            Assert.True(workshop.FineTuningOpen);
            workshop.Open(WorkshopViewModel.SectionMemory);
            Assert.Equal(WorkshopViewModel.SectionMemory, workshop.Section);

            // Mode coupé pendant que la fiche Mémoire est affichée : elle reste à l'écran.
            AppearanceManager.Remember(saved with { TechnicianMode = false });
            workshop.ApplyTechnicianMode();
            Assert.Equal(WorkshopViewModel.SectionMemory, workshop.Section);
            Assert.False(workshop.ShowCoreTests);
        }
        finally
        {
            AppearanceManager.Remember(saved);
        }

        return Task.CompletedTask;
    });
}
