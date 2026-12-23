using Maus.Core.Modules.M18Network;
using Maus.Core.Platform;
using Maus.Core.Preferences;

namespace Maus.Core.Tests.Modules.M18Network;

public class NetworkModuleTests
{
    private sealed class FakeWifi(WifiReading reading) : IWifiSource
    {
        public WifiReading Read() => reading;
    }

    private static Dictionary<string, object?> Adapter(string name, long medium, long speed, bool connected = true, bool hardware = true) => new()
    {
        ["Name"] = name,
        ["InterfaceDescription"] = name + " Controller",
        ["MediaConnectState"] = connected ? 1u : 2u,
        ["ReceiveLinkSpeed"] = (ulong)speed,
        ["NdisPhysicalMedium"] = (uint)medium,
        ["HardwareInterface"] = hardware,
    };

    private static Task<IReadOnlyList<Finding>> Detect(FakeCim cim, WifiLink? wifi = null) =>
        Detect(cim, new WifiReading(wifi, [], false));

    private static Task<IReadOnlyList<Finding>> Detect(FakeCim cim, WifiReading wifi) =>
        new NetworkModule(new FakeWifi(wifi)).DetectAsync(TestContext.Create(cim: cim), CancellationToken.None);

    private static FakeCim Adapters(params Dictionary<string, object?>[] rows) =>
        new FakeCim().Answer(NetworkModule.AdaptersQuery, CimScopes.StandardCimv2, rows);

    [Fact]
    public async Task Gigabit_ethernet_is_compliant()
    {
        var finding = Assert.Single(await Detect(Adapters(Adapter("Ethernet", 14, 1_000_000_000))));

        Assert.Equal(FindingStatus.Ok, finding.Status);
        Assert.Equal("1 Gb/s", finding.Current);
    }

    [Fact]
    public async Task A_cable_stuck_at_100_megabits_is_reported()
    {
        var finding = Assert.Single(await Detect(Adapters(Adapter("Ethernet", 14, 100_000_000))));

        Assert.Equal(FindingStatus.Improvable, finding.Status);
        Assert.Contains("câble", finding.Advice, StringComparison.Ordinal);

        // Le câble n'est pas la seule cause possible.
        Assert.Contains("vient souvent d'un câble", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("vitesse imposée dans les propriétés avancées de la carte", finding.Explanation, StringComparison.Ordinal);

        // L'accueil ne montre que la première phrase de l'explication : le conseil cite donc aussi cette cause.
        Assert.Contains("sauf si une vitesse est imposée", finding.Advice, StringComparison.Ordinal);
        Assert.Contains("propriétés avancées", finding.Advice, StringComparison.Ordinal);
        Assert.Contains("négociation automatique", finding.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Weak_wifi_on_2_4_ghz_gets_advice()
    {
        var wifi = new WifiLink(35, 72, 72, 7, 6);

        var finding = Assert.Single(await Detect(Adapters(Adapter("Wi-Fi", 9, 72_000_000)), wifi));

        Assert.Equal(FindingStatus.Improvable, finding.Status);
        Assert.Contains("35 %", finding.Current, StringComparison.Ordinal);
        Assert.Contains("2,4 GHz", finding.Current, StringComparison.Ordinal);
        Assert.Contains("5 GHz", finding.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_old_link_standard_can_come_from_the_box_as_well_as_from_the_card()
    {
        var wifi = new WifiLink(80, 54, 54, 6, 6);

        var finding = Assert.Single(await Detect(Adapters(Adapter("Wi-Fi", 9, 54_000_000)), wifi));

        Assert.Equal(FindingStatus.Improvable, finding.Status);
        Assert.Contains("carte Wi-Fi du PC ou de la box", finding.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("améliore nettement", finding.Advice, StringComparison.Ordinal);
        Assert.Equal("Wi-Fi 4 ou plus récent", finding.Expected);
        Assert.Equal("La liaison utilise une norme Wi-Fi ancienne, plus lente.", finding.Reason);
    }

    /// <summary>« Attendu » parle de ce qui cause l'écart : le signal, la norme, ou les deux.</summary>
    [Theory]
    [InlineData(35, 7, "signal de 50 % ou plus", false)]
    [InlineData(35, 6, "signal de 50 % ou plus, en Wi-Fi 4 ou plus récent", true)]
    [InlineData(80, 7, "signal de 50 % ou plus", false)]
    public async Task What_is_expected_matches_the_reason_of_the_gap(int signal, int phy, string expected, bool reason)
    {
        var finding = Assert.Single(await Detect(Adapters(Adapter("Wi-Fi", 9, 54_000_000)), new WifiLink(signal, 54, 54, phy, 6)));

        Assert.Equal(expected, finding.Expected);
        Assert.Equal(reason, finding.Reason is not null);
    }

    /// <summary>Le signal et le débit bougent à chaque audit : la marque tient tant que le signal n'est pas tombé à la moitié.</summary>
    [Fact]
    public async Task A_wanted_weak_signal_holds_until_it_halves_or_the_standard_changes()
    {
        async Task<Finding> At(int signal, int mbps = 300, int phy = 8) => Assert.Single(await Detect(Adapters(Adapter("Wi-Fi", 9, 300_000_000)), new WifiLink(signal, mbps, mbps, phy, 36)));

        var marked = UserPreferences.Default.Acknowledge(await At(42), DateTimeOffset.UnixEpoch);

        Assert.NotNull(marked.AcknowledgementFor(await At(44, 270)));
        Assert.NotNull(marked.AcknowledgementFor(await At(38)));
        Assert.Null(marked.AcknowledgementFor(await At(20)));
        Assert.Null(marked.AcknowledgementFor(await At(42, phy: 4)));

        // Enregistrée chez les utilisateurs : cette clé ne change plus. Rien à garder sans écart.
        Assert.Equal("Improvable|faible|recente", Assert.Single(marked.Acknowledged).State!.Key);
        Assert.Null((await At(80)).State);
    }

    /// <summary>Réseau mobile (8), Bluetooth (10) ou type non déclaré (0) : la liaison existe, MAUS le dit sans la juger.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(0)]
    public async Task Another_kind_of_link_is_said_to_be_connected(long medium)
    {
        var finding = Assert.Single(await Detect(Adapters(Adapter("Liaison", medium, 50_000_000), Adapter("Ethernet", 14, 0, connected: false))));

        Assert.Equal("M18.connection", finding.Id);
        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Equal("connecté par une autre liaison (Liaison)", finding.Current);
        Assert.EndsWith("MAUS ne juge pas cette liaison.", finding.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Good_wifi_6_is_compliant()
    {
        var wifi = new WifiLink(88, 1201, 1201, 10, 36) { FrequencyMhz = 5180 };

        var finding = Assert.Single(await Detect(Adapters(Adapter("Wi-Fi", 9, 1_201_000_000)), wifi));

        Assert.Equal(FindingStatus.Ok, finding.Status);
        Assert.Contains("Wi-Fi 6", finding.Current, StringComparison.Ordinal);
        Assert.Contains("5 GHz", finding.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Virtual_and_disconnected_adapters_are_ignored()
    {
        var finding = Assert.Single(await Detect(Adapters(Adapter("VPN", 14, 100_000_000, hardware: false), Adapter("Ethernet 2", 14, 100_000_000, connected: false))));

        Assert.Equal("M18.connection", finding.Id);
        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Equal("aucune carte réseau physique connectée", finding.Current);
    }

    /// <summary>Liste vide : une seconde source dit si ce PC n'a vraiment aucune carte physique. Muette ou refusée, elle ne permet pas de conclure.</summary>
    [Fact]
    public async Task An_empty_list_of_adapters_is_checked_against_a_second_source()
    {
        static Dictionary<string, object?> Known(bool? physical) => new() { ["PhysicalAdapter"] = physical };

        var none = Assert.Single(await Detect(Adapters().Answer(NetworkModule.PhysicalAdaptersQuery, Known(false), Known(false))));
        Assert.Equal(("M18.connection", FindingStatus.Info, "aucune carte réseau physique connectée"), (none.Id, none.Status, none.Current));

        foreach (var physical in new bool?[] { true, null })
        {
            var one = Assert.Single(await Detect(Adapters().Answer(NetworkModule.PhysicalAdaptersQuery, Known(false), Known(physical))));
            Assert.Equal(("M18.connection", FindingStatus.Unknown, null), (one.Id, one.Status, one.Current));
            Assert.StartsWith("Windows connaît une carte réseau sur ce PC", one.Explanation, StringComparison.Ordinal);
        }

        foreach (var cim in new[] { Adapters(), Adapters().Throw(NetworkModule.PhysicalAdaptersQuery, new MausAccessDeniedException("refusé")) })
        {
            var silent = Assert.Single(await Detect(cim));
            Assert.Equal(("M18.connection", FindingStatus.Unknown, null), (silent.Id, silent.Status, silent.Current));
            Assert.StartsWith("La liste des cartes réseau n'a pas pu être lue", silent.Explanation, StringComparison.Ordinal);
        }
    }

    /// <summary>La seconde source ne sert que si la première est vide.</summary>
    [Fact]
    public async Task A_list_with_adapters_needs_no_second_source()
    {
        var cim = Adapters(Adapter("Ethernet 2", 14, 100_000_000, connected: false));

        await Detect(cim);

        Assert.DoesNotContain(NetworkModule.PhysicalAdaptersQuery, cim.Received);
    }

    [Theory]
    [InlineData(10, 1, null)]
    [InlineData(7, 11, "2,4 GHz")]
    [InlineData(8, 44, "5 GHz")]
    [InlineData(11, 200, null)]
    [InlineData(7, 200, "5 GHz")]
    public void The_band_is_only_given_when_certain(int phy, int channel, string? band)
    {
        Assert.Equal(band, new WifiLink(50, 1, 1, phy, channel).Band);
    }

    [Fact]
    public async Task Location_refusal_is_explained_with_the_settings_page_instead_of_a_stopped_service()
    {
        var finding = Assert.Single(await Detect(Adapters(Adapter("Wi-Fi", 9, 72_000_000)), new WifiReading(null, [], LocationDenied: true)));

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Contains("position précise", finding.Explanation, StringComparison.Ordinal);
        Assert.Equal("ms-settings:privacy-location", finding.SettingsPage);
    }

    [Fact]
    public async Task Nearby_access_points_are_counted_by_channel_without_their_names_and_the_frequency_gives_the_band()
    {
        // Wi-Fi 6 sur le canal 5 : sans la fréquence, 2,4 GHz et 6 GHz sont indiscernables ; 5975 MHz = 6 GHz.
        var link = new WifiLink(80, 1200, 1200, 10, 5) { FrequencyMhz = 5975 };
        var nearby = new List<WifiAccessPoint>
        {
            new("AA0000000001", 40, 5975),
            new("AA0000000002", 30, 2437),
            new("AA0000000003", 20, 2437),
            new("AA0000000004", 60, 5180),
        };

        var finding = Assert.Single(await Detect(Adapters(Adapter("Wi-Fi", 9, 1_201_000_000)), new WifiReading(link, nearby, false)));

        Assert.Contains("6 GHz", finding.Current, StringComparison.Ordinal);
        Assert.Contains("Autres points d'accès visibles : 4.", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("Sur votre canal (5, 6 GHz) : 1.", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("2,4 GHz : canal 6 (2) ; 5 GHz : canal 36 (1) ; 6 GHz : canal 5 (1)", finding.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("AA00", finding.Explanation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2412, 1)]
    [InlineData(2472, 13)]
    [InlineData(2484, 14)]
    [InlineData(5180, 36)]
    [InlineData(5825, 165)]
    [InlineData(5955, 1)]
    [InlineData(7115, 233)]
    public void Channels_follow_the_ieee_frequency_formulas(int mhz, int channel) => Assert.Equal(channel, WifiChannels.Channel(mhz));

    [Fact]
    public void Bss_list_is_read_with_the_wlanapi_layout_and_bounded_by_its_size()
    {
        var buffer = new byte[8 + (2 * WifiBssList.EntrySize)];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)buffer.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), 3); // annonce 3 entrées, n'en contient que 2
        for (var i = 0; i < 2; i++)
        {
            var entry = buffer.AsSpan(8 + (i * WifiBssList.EntrySize));
            entry[40] = 0xA0;
            entry[45] = (byte)i;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(entry[60..], 70 - (i * 10));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(entry[92..], i == 0 ? 2_437_000u : 5_180_000u);
        }

        var points = WifiBssList.Parse(buffer);

        Assert.Equal(2, points.Count);
        Assert.Equal(new WifiAccessPoint("A00000000000", 70, 2437), points[0]);
        Assert.Equal(36, points[1].Channel);
        Assert.Equal("5 GHz", points[1].Band);
    }
}
