using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Maus.Core.Engine.Broker;
using Maus.Core.Workshop.Memory;
using Maus.Core.Workshop.Memory.PawnIo;

namespace Maus.Core.Tests.Workshop;

public class MemoryDetailsTests
{
    /// <summary>Barrette DDR4 8 Go (x8, 1 rang, puces 8 Gbit) : JEDEC 3200 CL22, XMP 3600 16-19-19-39 à 1,35 V.</summary>
    internal static byte[] Ddr4Kit()
    {
        var b = new byte[512];
        b[1] = 0x11;
        b[2] = 0x0C;
        b[3] = 0x02;
        b[4] = 0x85;
        b[5] = 0x29;
        b[12] = 0x01;
        b[13] = 0x03;
        b[18] = 5;
        b[20] = 0x00;
        b[21] = 0x80;
        b[24] = 110;
        b[25] = 110;
        b[26] = 110;
        b[27] = 0x11;
        b[28] = 0;
        b[29] = 110;
        b[30] = 0x30;
        b[31] = 0x11;
        b[37] = 168;
        b[38] = 20;
        b[39] = 40;
        b[40] = 40;
        b[42] = 120;
        b[44] = 20;
        b[45] = 60;
        Crc(b, 126, 126);
        Encoding.ASCII.GetBytes("F4-3600C16-8GVKC    ").CopyTo(b, 329);
        b[323] = 0x21;
        b[324] = 0x14;

        b[384] = 0x0C;
        b[385] = 0x4A;
        b[386] = 0x01;
        b[387] = 0x20;
        b[393] = 0xA3;
        b[396] = 5;
        b[431] = unchecked((byte)-70);
        b[401] = 71;
        b[430] = 13;
        b[402] = 84;
        b[429] = 56;
        b[403] = 84;
        b[428] = 56;
        b[405] = 173;
        return b;
    }

    /// <summary>Barrette DDR5 16 Go (x8, 1 rang, 2 sous-canaux) : JEDEC 4800 40-39-39, XMP 6000 36-38-38 « Gaming », EXPO 6000 30-36-36.</summary>
    internal static byte[] Ddr5Kit()
    {
        var b = new byte[1024];
        b[1] = 0x10;
        b[2] = 0x12;
        b[3] = 0x02;
        b[4] = 0x04;
        b[6] = 0x20;
        b[7] = 0x62;
        b[234] = 0x00;
        b[235] = 0x22;
        b[200] = 0x82;
        U16(b, 20, 416);
        b[24] = 0xFF;
        U16(b, 30, 16000);
        U16(b, 32, 16000);
        U16(b, 34, 16000);
        U16(b, 36, 32000);
        U16(b, 38, 48000);
        U16(b, 40, 30000);
        U16(b, 42, 295);
        U16(b, 44, 160);
        U16(b, 46, 130);
        U16(b, 70, 5000);
        b[72] = 8;
        U16(b, 82, 13333);
        b[84] = 32;
        Crc(b, 510, 510);
        Encoding.ASCII.GetBytes("CMK32GX5M2B6000C36").CopyTo(b, 521);

        b[640] = 0x0C;
        b[641] = 0x4A;
        b[642] = 0x30;
        b[643] = 0x01;
        Encoding.ASCII.GetBytes("Gaming").CopyTo(b, 654);
        var p = 704;
        b[p] = 0x30;
        b[p + 1] = 0x27;
        b[p + 2] = 0x27;
        U16(b, p + 5, 333);
        U16(b, p + 13, 12000);
        U16(b, p + 15, 12667);
        U16(b, p + 17, 12667);
        U16(b, p + 19, 32000);
        U16(b, p + 21, 44667);
        U16(b, p + 25, 295);
        U16(b, p + 31, 5000);
        b[p + 33] = 8;
        U16(b, p + 52, 13333);
        b[p + 54] = 32;
        Crc(b.AsSpan(p, 62), b, p + 62);

        "EXPO"u8.ToArray().CopyTo(b, 832);
        b[836] = 0x10;
        b[837] = 0x01;
        var e = 842;
        b[e] = 0x28;
        b[e + 1] = 0x28;
        b[e + 2] = 0x30;
        U16(b, e + 4, 333);
        U16(b, e + 6, 10000);
        U16(b, e + 8, 12000);
        U16(b, e + 10, 12000);
        U16(b, e + 12, 25000);
        U16(b, e + 14, 37000);
        U16(b, e + 24, 4000);
        U16(b, e + 32, 13333);
        Crc(b.AsSpan(832, 126), b, 958);
        return b;
    }

    private static void U16(byte[] b, int offset, int value) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(offset), (ushort)value);

    private static void Crc(byte[] b, int length, int at) => Crc(b.AsSpan(0, length), b, at);

    private static void Crc(ReadOnlySpan<byte> covered, byte[] b, int at)
    {
        var crc = SpdDecoder.Crc16(covered);
        b[at] = (byte)crc;
        b[at + 1] = (byte)(crc >> 8);
    }

    private static int? Clocks(SpdProfile profile, string key) => profile.Timings.FirstOrDefault(t => t.Key == key)?.Clocks;

    [Fact]
    public void Ddr4_module_jedec_and_xmp_are_decoded()
    {
        var module = SpdDecoder.Decode(new SpdImage(0, Ddr4Kit(), "G.Skill", "Samsung"))!;

        Assert.Equal("DDR4", module.MemoryType);
        Assert.Equal("UDIMM", module.ModuleType);
        Assert.Equal(8L << 30, module.CapacityBytes);
        Assert.Equal((1, 8, 8), (module.Ranks, module.DeviceWidth, module.DieDensityGbit));
        Assert.Equal((4, 4), (module.BankGroups, module.BanksPerGroup));
        Assert.True(module.ChecksumOk);
        Assert.Equal("F4-3600C16-8GVKC", module.PartNumber);
        Assert.Equal((2021, 14), (module.ManufacturedYear, module.ManufacturedWeek));

        var jedec = module.Profiles[0];
        Assert.Equal(ProfileKind.Jedec, jedec.Kind);
        Assert.Equal(3200, jedec.SpeedMts);
        Assert.Equal("22-22-22-52", jedec.Summary);
        Assert.Equal(74, Clocks(jedec, "tRC"));
        Assert.Equal(880, Clocks(jedec, "tRFC"));

        var xmp = module.Profiles[1];
        Assert.Equal(ProfileKind.Xmp, xmp.Kind);
        Assert.Equal("2.0", xmp.Version);
        Assert.Equal(3600, xmp.SpeedMts);
        Assert.Equal("16-19-19-39", xmp.Summary);
        Assert.Equal(1.35, xmp.Vdd);
        Assert.Equal(8.9, xmp.TrueLatencyNs!.Value, 1);
    }

    [Fact]
    public void Ddr5_module_jedec_xmp_and_expo_are_decoded()
    {
        var module = SpdDecoder.Decode(new SpdImage(1, Ddr5Kit()))!;

        Assert.Equal("DDR5", module.MemoryType);
        Assert.Equal(16L << 30, module.CapacityBytes);
        Assert.Equal((8, 4, 2), (module.BankGroups, module.BanksPerGroup, module.SubChannels));
        Assert.Equal("PMIC5100", module.Pmic);
        Assert.True(module.ChecksumOk);

        var jedec = module.Profiles.Single(p => p.Kind == ProfileKind.Jedec);
        Assert.Equal(4800, jedec.SpeedMts);
        Assert.Equal("40-39-39-77", jedec.Summary);
        Assert.Equal(12, Clocks(jedec, "tRRDL"));
        Assert.Equal(32, Clocks(jedec, "tFAW"));

        var xmp = module.Profiles.Single(p => p.Kind == ProfileKind.Xmp);
        Assert.Equal(6000, xmp.SpeedMts);
        Assert.Equal("Gaming", xmp.Name);
        Assert.Equal("36-38-38-96", xmp.Summary);
        Assert.Equal((1.35, 1.35, 1.8), (xmp.Vdd!.Value, xmp.Vddq!.Value, xmp.Vpp!.Value));
        Assert.True(xmp.ChecksumOk);
        Assert.Equal(15, Clocks(xmp, "tRRDL"));
        Assert.Equal(40, Clocks(xmp, "tFAW"));

        var expo = module.Profiles.Single(p => p.Kind == ProfileKind.Expo);
        Assert.Equal("30-36-36-75", expo.Summary);
        Assert.Equal(1.4, expo.Vdd);
        Assert.Equal(12, Clocks(expo, "tRRDL"));
        Assert.Equal(40, Clocks(expo, "tFAW"));
        Assert.True(expo.ChecksumOk);
    }

    [Theory]
    [InlineData(0x01, 1)]
    [InlineData(0x03, 1)]
    [InlineData(0x11, 2)]
    public void Expo_profile_two_is_enabled_by_bit_four(byte enableBits, int expected)
    {
        var bytes = Ddr5Kit();
        bytes[837] = enableBits;
        U16(bytes, 882 + 4, 312);
        U16(bytes, 882 + 6, 10000);

        Assert.Equal(expected, SpdDecoder.Decode(new SpdImage(0, bytes))!.Profiles.Count(p => p.Kind == ProfileKind.Expo));
    }

    [Fact]
    public void Corrupted_spd_is_flagged_and_unknown_types_are_ignored()
    {
        var bytes = Ddr4Kit();
        bytes[24] ^= 0x01;

        Assert.False(SpdDecoder.Decode(new SpdImage(0, bytes))!.ChecksumOk);
        Assert.Null(SpdDecoder.Decode(new SpdImage(0, new byte[512])));
    }

    [Fact]
    public void A_zero_cycle_time_gives_no_standard_profile_instead_of_an_error()
    {
        var bytes = Ddr4Kit();
        bytes[18] = 0;
        bytes[125] = 0;

        var module = SpdDecoder.Decode(new SpdImage(0, bytes))!;

        Assert.DoesNotContain(module.Profiles, p => p.Kind == ProfileKind.Jedec);
    }

    [Fact]
    public void An_image_too_short_for_its_type_is_refused()
    {
        var ddr4 = new byte[255];
        ddr4[2] = Ddr4Kit()[2];
        var ddr5 = new byte[511];
        ddr5[2] = Ddr5Kit()[2];

        Assert.Null(SpdDecoder.Decode(new SpdImage(0, [0x23, 0x10])));
        Assert.Null(SpdDecoder.Decode(new SpdImage(0, ddr4)));
        Assert.Null(SpdDecoder.Decode(new SpdImage(0, ddr5)));
    }

    [Theory]
    [InlineData(0.625, 3200)]
    [InlineData(0.555, 3600)]
    [InlineData(0.6, 3333)]
    [InlineData(0.535, 3733)]
    public void Ddr4_speeds_round_to_usual_steps(double tck, int expected) => Assert.Equal(expected, SpdDecoder.Ddr4Speed(tck));

    /// <summary>Contrôleur AMD simulé : deux canaux DDR5-6000, 30-36-36-96. Le second répond comme le premier, sauf ce qui est écrit pour lui.</summary>
    private sealed class FakeSmn : ISmnReader
    {
        public Dictionary<uint, uint> Registers { get; } = new()
        {
            [0x50000] = 1,
            [0x150000] = 1,
            [0x50200] = 3000,
            [0x50204] = 30 | (96 << 8) | (36 << 16) | (36 << 24),
            [0x50208] = 132 | (36 << 16),
            [0x5020C] = 8 | (12 << 8) | (18 << 24),
            [0x50210] = 32,
            [0x50214] = 28 | (4 << 8) | (16 << 16),
            [0x50218] = 48,
            [0x50230] = 65535,
            [0x50260] = 884 | (480 << 16),
            [0x50264] = 0x00C00138,
            [0x502A4] = 0,
            [0x5012C] = 1 << 28,
            [0x50050] = 0x87654321,
            [0x50058] = 0x87654321,
        };

        public uint Read(uint address) => Registers.TryGetValue(address, out var value) || address >> 20 != 1
            ? value
            : Registers.GetValueOrDefault(address & 0xFFFFF);
    }

    private sealed class FakePm(uint version, Dictionary<int, float> values) : IPmTableReader
    {
        public uint? Version() => version;

        public byte[] Read(int size)
        {
            var table = new byte[size];
            foreach (var (offset, value) in values)
            {
                BinaryPrimitives.WriteSingleLittleEndian(table.AsSpan(offset), value);
            }

            return table;
        }
    }

    [Fact]
    public void Zen_controller_gives_primary_secondary_tertiary_timings_and_settings()
    {
        var live = ZenMemoryController.ReadTimings(new FakeSmn(), ddr5: true).Live!;

        Assert.Equal([0, 1], live.Channels);
        Assert.Equal(6000, live.SpeedMts);
        int? T(string key) => live.Timings.Single(t => t.Key == key).Clocks;
        Assert.Equal((30, 36, 36, 36, 96, 132), (T("tCL"), T("tRCDRD"), T("tRCDWR"), T("tRP"), T("tRAS"), T("tRC")));
        Assert.Equal((8, 12, 32, 4, 16, 48, 18, 28), (T("tRRDS"), T("tRRDL"), T("tFAW"), T("tWTRS"), T("tWTRL"), T("tWR"), T("tRTP"), T("tCWL")));
        var rfc = live.Timings.Single(t => t.Key == "tRFC");
        Assert.Equal(884, rfc.Clocks);
        Assert.Equal(294.7, rfc.Nanoseconds!.Value, 1);
        Assert.Equal(1, T("tWRPRE"));
        Assert.Contains(live.Timings, t => t.Group == TimingGroup.Tertiary && t.Key == "tRDRDSCL");
        Assert.False(live.Settings.GearDownMode);
        Assert.False(live.Settings.Command2T);
        Assert.True(live.Settings.PowerDown);
        Assert.False(live.ChannelsDiffer);
    }

    [Fact]
    public void Timings_that_differ_between_channels_are_named_with_the_value_of_each()
    {
        var smn = new FakeSmn();
        smn.Registers[0x50258] = 34 << 16;
        static string Text(LiveMemoryTimings live) => MemoryDetails.ToText(new MemoryDetailReport([], live, null, []));

        var same = ZenMemoryController.ReadTimings(smn, ddr5: true).Live!;
        Assert.Empty(same.Differences);
        Assert.DoesNotContain("Différences entre les canaux", Text(same), StringComparison.Ordinal);

        // Trouvé par la carte mère au démarrage : dit, sans en faire une alerte.
        smn.Registers[0x150258] = (14 << 8) | (36 << 16) | (6 << 24);
        var trained = ZenMemoryController.ReadTimings(smn, ddr5: true).Live!;
        Assert.False(trained.ChannelsDiffer);
        Assert.Contains("Différences entre les canaux (A / B) : tPHYWRD 0 / 6, tPHYWRL 0 / 14, tPHYRDL 34 / 36", Text(trained), StringComparison.Ordinal);
        Assert.Contains("Ces valeurs ne sont pas des réglages", Text(trained), StringComparison.Ordinal);
        Assert.DoesNotContain("Attention", Text(trained), StringComparison.Ordinal);

        // Un timing hors tPHY : tRFC, que MAUS ne comparait pas. Le second canal n'emploie que son deuxième rang, qui a son propre registre.
        smn.Registers[0x150000] = 0;
        smn.Registers[0x150004] = 1;
        smn.Registers[0x150264] = 900 | (480 << 16);
        var set = ZenMemoryController.ReadTimings(smn, ddr5: true).Live!;
        Assert.True(set.ChannelsDiffer);
        Assert.Equal(884, set.Timings.Single(t => t.Key == "tRFC").Clocks);
        Assert.Equal(["tPHYWRD", "tPHYWRL", "tPHYRDL", "tRFC"], set.Differences.Select(d => d.Key));
        var lines = MemoryDetails.ChannelDifferences(set)!.Split(Environment.NewLine);
        Assert.Equal(5, lines.Length);
        Assert.StartsWith("Attention : ", lines[0], StringComparison.Ordinal);
        Assert.Equal("Différences entre les canaux (A / B) : tRFC 884 / 900", lines[1]);
        Assert.Contains("laissé en automatique", lines[2], StringComparison.Ordinal);
        Assert.EndsWith("tPHYRDL 34 / 36", lines[3], StringComparison.Ordinal);
        Assert.StartsWith("Ces valeurs ne sont pas des réglages", lines[4], StringComparison.Ordinal);

        // Le moteur envoie la fiche à la fenêtre dans le format du canal : les écarts font le voyage. Sans eux, la fiche se lit encore.
        var sent = JsonSerializer.Serialize(set, EngineProtocol.Json);
        Assert.Equal(Text(set), Text(JsonSerializer.Deserialize<LiveMemoryTimings>(sent, EngineProtocol.Json)!));
        var fields = System.Text.Json.Nodes.JsonNode.Parse(sent)!.AsObject();
        Assert.True(fields.Remove("differences"));
        Assert.Empty(fields.Deserialize<LiveMemoryTimings>(EngineProtocol.Json)!.Differences);
    }

    [Fact]
    public void Channels_are_compared_with_what_was_read_only()
    {
        // DDR4, trois canaux : le tRFC du deuxième n'est pas lu, celui du troisième diffère. « ? » n'est qu'une valeur manquante.
        var smn = new FakeSmn { Registers = { [0x50200] = 54, [0x250000] = 1, [0x250200] = 54, [0x250204] = 0x24246020 } };
        foreach (var register in smn.Registers.Keys.Where(r => r >> 20 == 0).ToList())
        {
            smn.Registers.TryAdd(register | 0x200000, smn.Registers[register]);
        }

        smn.Registers[0x150260] = smn.Registers[0x150264] = 0;
        smn.Registers[0x250204] = smn.Registers[0x50204];
        var missing = ZenMemoryController.ReadTimings(smn, ddr5: false).Live!;
        Assert.Equal([0, 1, 2], missing.Channels);
        Assert.Empty(missing.Differences);

        smn.Registers[0x250260] = 900;
        var other = ZenMemoryController.ReadTimings(smn, ddr5: false).Live!;
        Assert.True(other.ChannelsDiffer);
        Assert.Contains("(A / B / C) : tRFC 884 / ? / 900", MemoryDetails.ChannelDifferences(other), StringComparison.Ordinal);

        // Un canal au tCL nul n'est pas comparé.
        smn.Registers[0x250204] = 0;
        Assert.Empty(ZenMemoryController.ReadTimings(smn, ddr5: false).Live!.Differences);
    }

    [Theory]
    [InlineData(9990, 333, 30)]
    [InlineData(10000, 333, 30)]
    [InlineData(9452, 278, 34)]
    [InlineData(295_000, 333, 884)]
    [InlineData(295_000, 357, 824)]
    [InlineData(160_000, 357, 447)]
    [InlineData(0, 333, 0)]
    [InlineData(9990, 0, 0)]
    public void Ddr5_durations_become_clocks_as_the_standard_counts_them(long ps, int tck, int expected) => Assert.Equal(expected, SpdDecoder.Ddr5Clocks(ps, tck));

    /// <summary>
    /// Trois profils aux durées de vraies barrettes (ps) : deux où le fabricant a écrit un tRC bien plus court que tRAS + tRP, gardé tel
    /// quel, et un où seul l'arrondi fait perdre un cycle, rendu.
    /// </summary>
    [Theory]
    [InlineData(ProfileKind.Xmp, 250, 12000, 21000, 29250, 117)]
    [InlineData(ProfileKind.Expo, 250, 11786, 23822, 23822, 96)]
    [InlineData(ProfileKind.Jedec, 384, 16000, 32000, 48000, 126)]
    public void The_row_cycle_written_in_a_module_is_kept_and_only_a_rounding_clock_is_given_back(ProfileKind kind, int tck, int rp, int ras, int rc, int expected)
    {
        var kit = Ddr5Kit();
        var (period, first) = kind switch { ProfileKind.Jedec => (20, 30), ProfileKind.Xmp => (704 + 5, 704 + 13), _ => (842 + 4, 842 + 6) };
        U16(kit, period, tck);
        U16(kit, first + 4, rp);
        U16(kit, first + 6, ras);
        U16(kit, first + 8, rc);

        Assert.Equal(expected, Clocks(SpdDecoder.Decode(new SpdImage(1, kit))!.Profiles.First(p => p.Kind == kind), "tRC"));
    }

    [Fact]
    public void The_expo_block_takes_the_place_of_the_third_xmp_profile()
    {
        var kit = Ddr5Kit();
        kit[643] |= 0x04;

        Assert.Equal([(ProfileKind.Jedec, 0), (ProfileKind.Xmp, 1), (ProfileKind.Expo, 1)], SpdDecoder.Decode(new SpdImage(1, kit))!.Profiles.Select(p => (p.Kind, p.Number)));
    }

    [Fact]
    public void Ddr5_settings_leave_out_what_only_exists_in_ddr4()
    {
        var smn = new FakeSmn();
        smn.Registers[0x50224] = 0x12 << 8;

        var ddr5 = ZenMemoryController.ReadTimings(smn, ddr5: true).Live!;
        Assert.Null(ddr5.Settings.BankGroupSwap);
        Assert.Null(ddr5.Settings.BankGroupSwapAlt);
        Assert.DoesNotContain(ddr5.Timings, t => t.Key == "tTRCPAGE");
        Assert.Equal(18, ddr5.Timings.Single(t => t.Key == "tWRWRSD").Clocks);
        var text = MemoryDetails.ToText(new MemoryDetailReport([], ddr5, null, []));
        Assert.Contains("Power Down activé · rafraîchissement normal", text, StringComparison.Ordinal);
        Assert.DoesNotContain("BGS", text, StringComparison.Ordinal);

        // En DDR4 (rapport en tiers de 100 MHz), rien ne change.
        smn.Registers[0x50200] = 54;
        var ddr4 = ZenMemoryController.ReadTimings(smn, ddr5: false).Live!;
        Assert.False(ddr4.Settings.BankGroupSwap);
        Assert.False(ddr4.Settings.BankGroupSwapAlt);
        Assert.Contains(ddr4.Timings, t => t.Key == "tTRCPAGE");
        Assert.Equal(2, ddr4.Timings.Single(t => t.Key == "tWRWRSD").Clocks);
        Assert.Contains("BGS désactivé · BGS Alt désactivé", MemoryDetails.ToText(new MemoryDetailReport([], ddr4, null, [])), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0x50210u, "tFAW", 7, 0, 6)]
    [InlineData(0x50218u, "tWR", 7, 0, 6)]
    [InlineData(0x50220u, "tRDRDSCL", 29, 24, 27)]
    [InlineData(0x50224u, "tWRWRSCL", 29, 24, 29)]
    [InlineData(0x50228u, "tRDWR", 13, 8, 12)]
    [InlineData(0x50250u, "tSTAG", 26, 16, 23)]
    [InlineData(0x50258u, "tPHYRDL", 23, 16, 21)]
    [InlineData(0x50258u, "tPHYWRL", 15, 8, 12)]
    public void Each_field_has_the_width_of_its_memory_type(uint register, string key, int ddr5High, int low, int ddr4High)
    {
        var smn = new FakeSmn();
        smn.Registers[register] = uint.MaxValue;
        int Widest(int high) => (1 << (high - low + 1)) - 1;

        Assert.Equal(Widest(ddr5High), ZenMemoryController.ReadTimings(smn, ddr5: true).Live!.Timings.Single(t => t.Key == key).Clocks);

        smn.Registers[0x50200] = 54;
        Assert.Equal(Widest(ddr4High), ZenMemoryController.ReadTimings(smn, ddr5: false).Live!.Timings.Single(t => t.Key == key).Clocks);
    }

    [Theory]
    [InlineData(1u, 0u, 884, 560, 420)] // premier emplacement garni
    [InlineData(0u, 1u, 700, 400, 300)] // second emplacement garni : le premier registre n'est pas le sien
    [InlineData(1u, 1u, 884, 560, 420)] // les deux
    public void Ddr5_refresh_times_come_from_the_first_populated_slot(uint slot1, uint slot2, int rfc, int rfc2, int rfcsb)
    {
        var smn = new FakeSmn();
        smn.Registers[0x50000] = slot1;
        smn.Registers[0x50008] = slot2;
        smn.Registers[0x50260] = 884 | (560 << 16);
        smn.Registers[0x50268] = 700 | (400 << 16);
        smn.Registers[0x502C0] = 420;
        smn.Registers[0x502C8] = 300;

        var timings = ZenMemoryController.ReadTimings(smn, ddr5: true).Live!.Timings;
        int? T(string key) => timings.Single(t => t.Key == key).Clocks;
        Assert.Equal((rfc, rfc2, rfcsb), (T("tRFC"), T("tRFC2"), T("tRFCsb")));
    }

    [Theory]
    [InlineData(0x50000u, 0)]
    [InlineData(0x50004u, 1)]
    [InlineData(0x50008u, 2)]
    [InlineData(0x5000Cu, 3)]
    [InlineData(0x50010u, 0)]
    [InlineData(0x50014u, 1)]
    [InlineData(0x50018u, 2)]
    [InlineData(0x5001Cu, 3)]
    public void A_channel_is_active_as_soon_as_one_of_its_ranks_is_used(uint register, int rank)
    {
        var smn = new FakeSmn();
        smn.Registers.Remove(0x50000);
        smn.Registers.Remove(0x150000);
        smn.Registers[0x100000 | register] = 1;

        var channel = Assert.Single(ZenMemoryController.Channels(smn));
        Assert.Equal((1, 0x100000u), (channel.Index, channel.Offset));
        Assert.Equal(Enumerable.Range(0, 4).Select(r => r == rank), channel.Ranks);

        smn.Registers[0x150DF0] = 1 << 19; // canal coupé
        Assert.Empty(ZenMemoryController.Channels(smn));

        smn.Registers.Remove(0x150DF0);
        smn.Registers[0x100000 | register] = 0xFFFFFFFE; // une adresse, mais le bit 0 dit « inutilisé »
        smn.Registers[0x150020] = 1; // masque d'adresse, pas une adresse de rang
        Assert.Empty(ZenMemoryController.Channels(smn));
    }

    [Theory]
    [InlineData(0x50004u, 700, 630)] // second rang du premier emplacement
    [InlineData(0x50010u, 884, 630)] // premier rang, registre secondaire
    [InlineData(0x5000Cu, 500, 560)] // second rang du second emplacement
    public void Refresh_times_come_from_the_register_of_the_used_rank(uint register, int ddr5Rfc, int ddr4Rfc)
    {
        var smn = new FakeSmn();
        smn.Registers.Remove(0x50000);
        smn.Registers[register] = 1;
        smn.Registers[0x50260] = 884;
        smn.Registers[0x50264] = 700;
        smn.Registers[0x50268] = 600;
        smn.Registers[0x5026C] = 500;
        Assert.Equal(ddr5Rfc, ZenMemoryController.ReadTimings(smn, ddr5: true).Live!.Timings.Single(t => t.Key == "tRFC").Clocks);

        smn.Registers[0x50200] = 54;
        smn.Registers[0x50260] = 630;
        smn.Registers[0x50264] = 560;
        Assert.Equal(ddr4Rfc, ZenMemoryController.ReadTimings(smn, ddr5: false).Live!.Timings.Single(t => t.Key == "tRFC").Clocks);
    }

    [Fact]
    public void Ddr5_refresh_times_fall_back_to_the_first_programmed_register_when_the_slot_has_none()
    {
        var smn = new FakeSmn();
        smn.Registers[0x50260] = 0;
        smn.Registers[0x50268] = 700 | (400 << 16);
        smn.Registers[0x502C4] = 300;

        var timings = ZenMemoryController.ReadTimings(smn, ddr5: true).Live!.Timings;
        Assert.Equal(700, timings.Single(t => t.Key == "tRFC").Clocks);
        Assert.Equal(300, timings.Single(t => t.Key == "tRFCsb").Clocks);
    }

    [Theory]
    [InlineData(1u, 0u, 560, 416, 256)] // premier emplacement garni
    [InlineData(0u, 1u, 630, 468, 288)] // second emplacement garni : le premier registre n'est pas le sien, même s'il est rempli
    [InlineData(1u, 1u, 560, 416, 256)] // les deux
    public void Ddr4_refresh_times_come_from_the_first_populated_slot(uint slot1, uint slot2, int rfc, int rfc2, int rfc4)
    {
        var smn = new FakeSmn();
        smn.Registers[0x50200] = 54;
        smn.Registers[0x50000] = slot1;
        smn.Registers[0x50008] = slot2;
        smn.Registers[0x50260] = 560 | (416 << 11) | (256 << 22);
        smn.Registers[0x50264] = 630 | (468 << 11) | (288 << 22);

        var timings = ZenMemoryController.ReadTimings(smn, ddr5: false).Live!.Timings;
        int? T(string key) => timings.Single(t => t.Key == key).Clocks;
        Assert.Equal((rfc, rfc2, rfc4), (T("tRFC"), T("tRFC2"), T("tRFC4")));
    }

    [Theory]
    [InlineData(0x21060138u, 312)] // valeur par défaut, mais c'est bien celle de l'emplacement garni
    [InlineData(0u, 630)] // registre vide : l'autre, à défaut
    public void Ddr4_refresh_times_of_the_populated_slot_win_over_the_other_register(uint first, int rfc)
    {
        var smn = new FakeSmn();
        smn.Registers[0x50200] = 54;
        smn.Registers[0x50260] = first;
        smn.Registers[0x50264] = 630 | (468 << 11) | (288 << 22);

        Assert.Equal(rfc, ZenMemoryController.ReadTimings(smn, ddr5: false).Live!.Timings.Single(t => t.Key == "tRFC").Clocks);
    }

    [Theory]
    [InlineData(0u, "normal")]
    [InlineData(1u, "FGR 2x")]
    [InlineData(2u, "FGR 4x")]
    [InlineData(3u, "code 3 non reconnu")]
    [InlineData(4u, "code 4 non reconnu")]
    [InlineData(5u, "FGR 1x/2x")]
    [InlineData(6u, "FGR 1x/4x")]
    [InlineData(7u, "code 7 non reconnu")]
    public void Ddr4_refresh_mode_names_only_the_known_codes(uint code, string expected)
    {
        var smn = new FakeSmn();
        smn.Registers[0x50200] = 54;
        smn.Registers[0x5012C] = code << 16;

        Assert.Equal(expected, ZenMemoryController.ReadTimings(smn, ddr5: false).Live!.Settings.RefreshMode);
    }

    [Theory]
    [InlineData(0u, "normal")]
    [InlineData(1u << 16, "FGR")]
    [InlineData(1u << 1, "per-bank")]
    [InlineData((1u << 1) | (1u << 16), "per-bank")]
    [InlineData((1u << 1) | (1u << 19), "mixed")]
    public void Ddr5_refresh_mode_follows_its_two_enable_bits(uint register, string expected)
    {
        var smn = new FakeSmn();
        smn.Registers[0x5012C] = register;

        Assert.Equal(expected, ZenMemoryController.ReadTimings(smn, ddr5: true).Live!.Settings.RefreshMode);
    }

    [Theory]
    [InlineData(0, 0x80, 0, true)] // concentrateur SPD5118 installé
    [InlineData(0, 0x81, 0, false)] // autre concentrateur, sans capteur
    [InlineData(0, 0x00, 0, false)] // rien d'annoncé
    [InlineData(0, 0x00, 0x40, true)] // capteur séparé
    [InlineData(0x08, 0x00, 0, false)] // capacité des puces de mémoire, pas un capteur de la barrette
    public void Ddr5_temperature_sensor_is_read_from_the_module_devices(byte chips, byte hub, byte sensors, bool expected)
    {
        var bytes = Ddr5Kit();
        bytes[14] = chips;
        bytes[196] = hub;
        bytes[212] = sensors;

        Assert.Equal(expected, SpdDecoder.Decode(new SpdImage(0, bytes))!.HasThermalSensor);
    }

    [Fact]
    public void Without_driver_no_channel_is_found()
    {
        Assert.Equal(new LiveTimingsReading(LiveTimingsOutcome.NoChannel, null), ZenMemoryController.ReadTimings(new FakePmLessSmn(), ddr5: true));
    }

    private sealed class FakePmLessSmn : ISmnReader
    {
        public uint Read(uint address) => 0;
    }

    [Fact]
    public void Pm_table_gives_fclk_uclk_mclk_and_voltages()
    {
        var clocks = ZenMemoryController.ReadClocks(new FakePm(0x540104, new() { [0x118] = 2000, [0x128] = 3000, [0x138] = 3000, [0xD0] = 1.25f, [0x430] = 1.05f })).Clocks!;

        Assert.Equal((2000.0, 3000.0, 3000.0), (clocks.FclkMhz!.Value, clocks.UclkMhz!.Value, clocks.MclkMhz!.Value));
        Assert.Equal("1:1", clocks.UclkMode);
        Assert.Equal(1.25, clocks.SocVolts);
        Assert.False(clocks.GenericLayout);

        var generic = ZenMemoryController.ReadClocks(new FakePm(0x540999, new() { [0x118] = 2100, [0x128] = 1600, [0x138] = 3200 })).Clocks!;
        Assert.True(generic.GenericLayout);
        Assert.Equal("1:2", generic.UclkMode);

    }

    [Theory]
    [InlineData(0x999999u, PmTableOutcome.UnknownVersion, "FCLK et UCLK : version 0x999999 de la table d'énergie inconnue de MAUS")]
    [InlineData(0x540104u, PmTableOutcome.NoClock, "FCLK et UCLK non lus : la table d'énergie (version 0x540104) n'a rendu aucune horloge valable")]
    [InlineData(0u, PmTableOutcome.NoVersion, "FCLK et UCLK non lus : le processeur n'a pas donné la version")]
    public void Clocks_that_are_not_read_say_why(uint version, PmTableOutcome outcome, string note)
    {
        var pm = new FakePm(version, []);

        var reading = ZenMemoryController.ReadClocks(pm);
        Assert.Equal((outcome, null), (reading.Outcome, reading.Clocks));

        var report = MemoryDetails.Read(new FakeSpd(), null, pm, windowsMemoryType: null);
        Assert.Null(report.Clocks);
        Assert.StartsWith(note, Assert.Single(report.Notes, n => n.StartsWith("FCLK et UCLK", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains(note, MemoryDetails.ToText(report), StringComparison.Ordinal);
    }

    /// <summary>Module PawnIO simulé : note ses appels ; une réponse absente est un refus du pilote.</summary>
    private sealed class FakeCalls : IPawnIoCalls
    {
        public List<string> Calls { get; } = [];

        public Dictionary<string, Func<int, long[]>> Answers { get; } = [];

        public long[] Execute(string function, long[] input, int outputLength)
        {
            Calls.Add(function);
            return Answers.TryGetValue(function, out var answer) ? answer(outputLength) : throw new PawnIoException(function + " refusé");
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public void The_amd_modules_are_in_the_library_maus_ships()
    {
        Assert.NotEmpty(PawnIoModule.LibraryModule("AMDFamily17.bin"));
        Assert.NotEmpty(PawnIoModule.LibraryModule("RyzenSMU.bin"));
        Assert.Throws<PawnIoException>(() => PawnIoModule.LibraryModule("Absent.bin"));
    }

    [Fact]
    public void The_power_table_is_asked_for_one_page_at_most()
    {
        var calls = new FakeCalls();
        var asked = 0;
        calls.Answers["ioctl_update_pm_table"] = _ => [];
        calls.Answers["ioctl_read_pm_table"] = length => new long[asked = length];
        using var pm = new PawnIoPmTableReader(calls);

        Assert.Equal(4096, pm.Read(0x1BB0).Length);
        Assert.Equal(512, asked);
        Assert.Equal(0x518, pm.Read(0x514).Length);
        Assert.True(ZenMemoryController.LastLayoutByte <= PawnIoPmTableReader.MaxTableBytes);
    }

    [Theory]
    [InlineData("ioctl_update_pm_table", 1, true)]
    [InlineData("ioctl_update_pm_table", 2, true)]
    [InlineData("ioctl_update_pm_table", 3, false)]
    [InlineData("ioctl_resolve_pm_table", 1, true)]
    [InlineData("ioctl_resolve_pm_table", 2, true)]
    [InlineData("ioctl_resolve_pm_table", 3, false)]
    public void A_busy_processor_is_asked_again_twice_then_gives_the_reason(string busy, int refusals, bool read)
    {
        var calls = new FakeCalls();
        var left = refusals;
        long[] Answer(string function, long[] answer) => function == busy && left-- > 0 ? throw new PawnIoException("processeur occupé") : answer;
        calls.Answers["ioctl_resolve_pm_table"] = _ => Answer("ioctl_resolve_pm_table", [0x540104, 0]);
        calls.Answers["ioctl_update_pm_table"] = _ => Answer("ioctl_update_pm_table", []);
        calls.Answers["ioctl_read_pm_table"] = length =>
        {
            var bytes = new byte[length * 8];
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(0x118), 2000);
            var words = new long[length];
            Buffer.BlockCopy(bytes, 0, words, 0, bytes.Length);
            return words;
        };
        using var pm = new PawnIoPmTableReader(calls);

        var report = MemoryDetails.Read(new FakeSpd(), null, pm, windowsMemoryType: null);

        Assert.Equal(read ? 2000.0 : null, report.Clocks?.FclkMhz);
        Assert.Equal(!read, report.Notes.Contains("FCLK et UCLK illisibles : processeur occupé"));
        Assert.Equal(read ? refusals + 1 : 3, calls.Calls.Count(c => c == busy));
        Assert.Equal(read, calls.Calls.Contains("ioctl_read_pm_table"));
    }

    [Fact]
    public void A_refused_read_gives_its_reason_and_never_a_zero()
    {
        using var smn = new PawnIoSmnReader(new FakeCalls());
        using var pm = new PawnIoPmTableReader(new FakeCalls());

        var report = MemoryDetails.Read(new FakeSpd(new SpdImage(0, Ddr5Kit())), smn, pm, windowsMemoryType: null);

        Assert.Single(report.Modules);
        Assert.Null(report.Live);
        Assert.Null(report.Clocks);
        Assert.Equal(["Timings réels illisibles : ioctl_read_smn refusé", "FCLK et UCLK illisibles : ioctl_resolve_pm_table refusé"], report.Notes);
    }

    [Fact]
    public void A_module_the_driver_refuses_only_costs_its_own_part()
    {
        static T Refused<T>() => throw new PawnIoException("Module PawnIO refusé");
        var spd = new FakeSpd(new SpdImage(0, Ddr5Kit()));

        var withoutClocks = PawnIoMemoryDetails.ReadAmd(spd, () => new FakeSmn(), Refused<IPmTableReader>, null, null);
        Assert.Single(withoutClocks.Modules);
        Assert.NotNull(withoutClocks.Live);
        Assert.Contains("FCLK et UCLK illisibles : Module PawnIO refusé", withoutClocks.Notes);

        var withoutTimings = PawnIoMemoryDetails.ReadAmd(spd, Refused<ISmnReader>, () => new FakePm(0x540104, new() { [0x118] = 2000 }), null, null);
        Assert.Single(withoutTimings.Modules);
        Assert.NotNull(withoutTimings.Clocks);
        Assert.Contains("Timings réels illisibles : Module PawnIO refusé", withoutTimings.Notes);
    }

    [Theory]
    [InlineData("DDR5", 0x50204u, 0u)] // tCL nul
    [InlineData("DDR5", 0x50200u, 0u)] // horloge nulle
    [InlineData("DDR5", 0x50200u, 7000u)] // horloge trop haute
    [InlineData("DDR4", 0x50204u, 0u)]
    [InlineData("DDR4", 0x50200u, 0u)]
    public void An_impossible_value_is_not_shown_and_the_controller_is_not_called_unknown(string type, uint register, uint value)
    {
        var smn = new FakeSmn();
        smn.Registers[0x50200] = type == "DDR5" ? 3000u : 54u;
        smn.Registers[register] = value;

        Assert.Equal(new LiveTimingsReading(LiveTimingsOutcome.ImpossibleValue, null), ZenMemoryController.ReadTimings(smn, type == "DDR5"));

        var report = MemoryDetails.Read(new FakeSpd(), smn, null, windowsMemoryType: type);
        Assert.Null(report.Live);
        Assert.Equal("Timings réels non affichés : le contrôleur mémoire a rendu une valeur impossible (vitesse ou tCL). Relancez la lecture.",
            Assert.Single(report.Notes, n => n.StartsWith("Timings réels", StringComparison.Ordinal)));
    }

    /// <summary>Deux paliers : 6000 MT/s et tCL 30 au premier, 4800 MT/s et tCL 40 au deuxième, sur les deux canaux.</summary>
    private static FakeSmn TwoSpeedLevels(uint level)
    {
        var smn = new FakeSmn();
        foreach (var channel in new uint[] { 0, 0x100000 })
        {
            smn.Registers[channel | 0x50D6C] = level;
            smn.Registers[channel | 0x50300] = 2400;
            smn.Registers[channel | 0x50304] = 40 | (77 << 8) | (39 << 16) | (39 << 24);
            smn.Registers[channel | 0x50308] = 116 | (39 << 16);
        }

        smn.Registers[0x50360] = 708 | (384 << 16);
        return smn;
    }

    [Theory]
    [InlineData(0u, 6000, 30, 884, 0)]
    [InlineData(1u, 4800, 40, 708, 1)]
    [InlineData(2u, 6000, 30, 884, 0)] // palier sans horloge : le premier
    [InlineData(4u, 6000, 30, 884, 0)] // palier hors liste
    [InlineData(0xFFFFFFF9u, 4800, 40, 708, 1)] // seuls les bits 2 à 0 comptent
    public void Ddr5_timings_come_from_the_speed_level_in_use(uint register, int speed, int cas, int rfc, int level)
    {
        var smn = TwoSpeedLevels(register);
        var live = ZenMemoryController.ReadTimings(smn, ddr5: true).Live!;

        Assert.Equal((speed, cas, rfc), (live.SpeedMts, live.Timings.Single(t => t.Key == "tCL").Clocks!.Value, live.Timings.Single(t => t.Key == "tRFC").Clocks!.Value));
        Assert.Equal((level, false, false), (live.SpeedLevel, live.SpeedLevelMixed, live.ChannelsDiffer));
        Assert.True(live.Settings.PowerDown); // 0x5012C n'est pas répété par palier

        // La vitesse de Windows n'est comparée qu'au premier palier, et la note ne parle jamais d'erreur.
        var notes = MemoryDetails.Read(new FakeSpd(), smn, null, windowsMemoryType: "DDR5", windowsSpeedMts: 6000).Notes;
        Assert.Equal(level != 0, notes.Any(n => n.Contains("sans aucun réglage modifié", StringComparison.Ordinal)));
        Assert.DoesNotContain(notes, n => n.StartsWith("Vitesse lue dans le contrôleur", StringComparison.Ordinal));
    }

    [Fact]
    public void Each_channel_is_compared_at_its_own_speed_level_and_ddr4_has_none()
    {
        var smn = TwoSpeedLevels(1);
        smn.Registers[0x150304] = 42;
        Assert.True(ZenMemoryController.ReadTimings(smn, ddr5: true).Live!.ChannelsDiffer);

        smn.Registers[0x150D6C] = 0;
        var mixed = ZenMemoryController.ReadTimings(smn, ddr5: true).Live!;
        Assert.True(mixed.SpeedLevelMixed);
        Assert.Empty(mixed.Differences); // deux paliers ne se comparent pas

        smn.Registers[0x50200] = 54;
        var ddr4 = ZenMemoryController.ReadTimings(smn, ddr5: false).Live!;
        Assert.Equal((3600, 0, false), (ddr4.SpeedMts, ddr4.SpeedLevel, ddr4.SpeedLevelMixed));
        Assert.Equal(30, ddr4.Timings.Single(t => t.Key == "tCL").Clocks);
    }

    /// <summary>Le palier passe de 0 à 1 à la première lecture de l'horloge du palier 0.</summary>
    private sealed class SwitchingSmn(FakeSmn inner) : ISmnReader
    {
        public uint Read(uint address)
        {
            var value = inner.Read(address);
            if (address == 0x50200)
            {
                inner.Registers[0x50D6C] = inner.Registers[0x150D6C] = 1;
            }

            return value;
        }
    }

    [Fact]
    public void A_speed_level_that_changes_during_the_read_is_read_again_and_said()
    {
        var live = ZenMemoryController.ReadTimings(new SwitchingSmn(TwoSpeedLevels(0)), ddr5: true).Live!;
        Assert.Equal((4800, 1, true), (live.SpeedMts, live.SpeedLevel, live.SpeedLevelMixed));
        Assert.Equal(40, live.Timings.Single(t => t.Key == "tCL").Clocks);

        var notes = MemoryDetails.Read(new FakeSpd(), new SwitchingSmn(TwoSpeedLevels(0)), null, windowsMemoryType: "DDR5").Notes;
        Assert.Contains("n° 1", Assert.Single(notes, n => n.StartsWith("La mémoire a changé de palier", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DDR5", 3000u, 6000, false)]
    [InlineData("DDR5", 3000u, 5940, false)] // 1 %
    [InlineData("DDR5", 3000u, 3000, true)] // le double
    [InlineData("DDR5", 3000u, null, false)] // Windows ne dit rien
    [InlineData("DDR4", 28u, 1866, false)] // vraie DDR4-1866
    [InlineData("DDR4", 28u, 3200, true)]
    [InlineData("LPDDR4", 64u, 4266, false)]
    [InlineData("LPDDR4", 64u, 2133, false)] // BIOS en MHz, que Windows ne convertit pas pour la LPDDR4
    [InlineData("LPDDR4", 64u, 3200, true)]
    public void Ryzen_speed_is_compared_with_windows_and_kept_as_read(string type, uint ratio, int? windows, bool noted)
    {
        var smn = new FakeSmn();
        smn.Registers[0x50200] = ratio;

        var report = MemoryDetails.Read(new FakeSpd(), smn, null, type, windowsSpeedMts: windows);

        Assert.Equal(noted, report.Notes.Any(n => n.StartsWith("Vitesse lue dans le contrôleur", StringComparison.Ordinal)));
        Assert.Equal(ZenMemoryController.ReadTimings(smn, type == "DDR5").Live!.SpeedMts, report.Live!.SpeedMts);
    }

    [Theory]
    [InlineData(null, 1600, false)] // type absent : la vitesse du BIOS n'a pas été convertie, elle peut être en MHz
    [InlineData(null, 3200, false)]
    [InlineData(null, 2400, true)]
    [InlineData("DDR4", 1600, true)] // type connu : déjà en MT/s, la moitié est un vrai écart
    public void Half_the_speed_is_accepted_when_windows_does_not_give_the_memory_type(string? windowsType, int windows, bool noted)
    {
        var smn = new FakeSmn();
        smn.Registers[0x50200] = 48;

        var report = MemoryDetails.Read(new FakeSpd(new SpdImage(0, Ddr4Kit())), smn, null, windowsType, windowsSpeedMts: windows);

        Assert.Equal(("DDR4", 3200), (report.Live!.TypeName, report.Live.SpeedMts));
        Assert.Equal(noted, report.Notes.Any(n => n.StartsWith("Vitesse lue dans le contrôleur", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(null, "ni les barrettes ni Windows ne donnent le type de mémoire")]
    [InlineData("DDR3", "Windows annonce de la mémoire DDR3")]
    public void Timings_of_a_memory_type_maus_cannot_tell_are_not_read(string? type, string reason)
    {
        var report = MemoryDetails.Read(new FakeSpd(), new FakeSmn(), null, windowsMemoryType: type);

        Assert.Null(report.Live);
        Assert.Contains(reason, Assert.Single(report.Notes, n => n.StartsWith("Timings réels", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DDR4", 54u)]
    [InlineData("LPDDR4", 54u)]
    [InlineData("DDR5", 3000u)]
    public void The_memory_keeps_its_own_name_up_to_the_window(string type, uint ratio)
    {
        var smn = new FakeSmn();
        smn.Registers[0x50200] = ratio;
        var report = MemoryDetails.Read(new FakeSpd(), smn, null, windowsMemoryType: type);

        // Du moteur à la fenêtre : la fiche passe par le format du canal.
        var received = JsonSerializer.Deserialize<MemoryDetailReport>(JsonSerializer.Serialize(report, EngineProtocol.Json), EngineProtocol.Json)!;
        Assert.Equal((type, type), (received.Live!.MemoryType, received.Live.TypeName));
        Assert.Equal((report.Live!.SpeedLevel, report.Live.SpeedLevelMixed, report.Live.SpeedMts), (received.Live.SpeedLevel, received.Live.SpeedLevelMixed, received.Live.SpeedMts));
        Assert.Contains($"Timings réels ({type}, ", MemoryDetails.ToText(received), StringComparison.Ordinal);
        Assert.StartsWith(type + "-", MemorySnapshot.From(received, [], null, DateTimeOffset.UnixEpoch).Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Raven_ridge_apus_have_their_own_table_and_renoir_conflicts_fall_back_to_generic()
    {
        var raven = ZenMemoryController.ReadClocks(new FakePm(0x1E0004, new() { [0x298] = 1467, [0x29C] = 1467, [0x2A0] = 1467, [0x104] = 1.05f })).Clocks!;
        Assert.False(raven.GenericLayout);
        Assert.Equal(1467.0, raven.MclkMhz);
        Assert.Equal(1.05, raven.SocVolts);

        // Renoir 0x370000 à 0x370002 : sources en désaccord, lu avec la disposition générique et signalé « à vérifier ».
        Assert.True(ZenMemoryController.ReadClocks(new FakePm(0x370002, new() { [0x5E8] = 1600, [0x5EC] = 1600, [0x5F0] = 1600 })).Clocks!.GenericLayout);
        Assert.True(ZenMemoryController.LayoutFor(0x1E0005)!.Value.Generic);
    }

    [Theory]
    [InlineData(0x540000u, 0xCC)]
    [InlineData(0x540001u, 0xCC)]
    [InlineData(0x540002u, 0x100)]
    [InlineData(0x540003u, 0x100)]
    [InlineData(0x540100u, 0xCC)]
    [InlineData(0x540101u, 0xCC)]
    [InlineData(0x540102u, 0x100)]
    [InlineData(0x540103u, 0x100)]
    [InlineData(0x621101u, 0x11C)]
    [InlineData(0x621201u, 0x11C)]
    [InlineData(0x4C0001u, 0x174)]
    [InlineData(0x4C0003u, 0x174)]
    [InlineData(0x4C0007u, 0x174)]
    public void Tables_their_source_calls_unverified_are_shown_as_to_be_checked(uint version, int fclk)
    {
        var values = new Dictionary<int, float> { [fclk] = 2000, [fclk + 0x10] = 3000, [fclk + 0x20] = 3000 };
        var soc = ZenMemoryController.LayoutFor(version)!.Value.Layout.Soc;
        if (soc != -1)
        {
            values[soc] = 1.1f;
        }

        var pm = new FakePm(version, values);

        var clocks = ZenMemoryController.ReadClocks(pm).Clocks!;
        Assert.Equal((2000.0, 3000.0, 3000.0), (clocks.FclkMhz!.Value, clocks.UclkMhz!.Value, clocks.MclkMhz!.Value));
        Assert.True(clocks.ToCheck);

        // Les tensions ne sont citées que si la fiche en affiche une.
        var note = Assert.Single(MemoryDetails.Read(new FakeSpd(), null, pm, windowsMemoryType: null).Notes, n => n.Contains("à vérifier", StringComparison.Ordinal));
        Assert.StartsWith(soc != -1 ? "FCLK, UCLK et tensions : " : "FCLK et UCLK : ", note, StringComparison.Ordinal);
    }

    /// <summary>Une ligne recopiée de travers donnerait une vitesse fausse : chaque position tient dans sa table et dans ce que MAUS en lit.</summary>
    [Fact]
    public void Each_power_table_is_described_once_and_within_what_is_read()
    {
        Assert.Equal(ZenMemoryController.Layouts.Length, ZenMemoryController.Layouts.Select(l => l.Version).Distinct().Count());
        Assert.All(ZenMemoryController.Layouts, l =>
        {
            Assert.All([l.Fclk, l.Uclk, l.Mclk], clock => Assert.True(clock > 0, $"0x{l.Version:X6}"));
            Assert.True(l.Fclk < l.Uclk && l.Uclk < l.Mclk, $"0x{l.Version:X6}");
            Assert.All(new[] { l.Fclk, l.Uclk, l.Mclk, l.Soc, l.Vddp, l.VddgIod, l.VddgCcd }.Where(offset => offset != -1),
                offset => Assert.True(offset > 0 && offset % 4 == 0 && offset + sizeof(float) <= Math.Min(l.Size, PawnIoPmTableReader.MaxTableBytes), $"0x{l.Version:X6} : 0x{offset:X}"));
        });
    }

    /// <summary>Portables et Threadripper récents : FCLK, UCLK et MCLK se lisent, avec le doute de la source quand elle en a un.</summary>
    [Theory]
    [InlineData(0x1E0001u, 0x460, 0x464, 0x468, false)]
    [InlineData(0x1E0002u, 0x474, 0x478, 0x47C, false)]
    [InlineData(0x5C0202u, 0x194, 0x1A8, 0x1BC, false)]
    [InlineData(0x5C0203u, 0x19C, 0x1B0, 0x1C4, false)]
    [InlineData(0x5C0103u, 0x194, 0x1A8, 0x1BC, true)]
    [InlineData(0x731004u, 0x20C, 0x21C, 0x22C, false)]
    [InlineData(0x5D0008u, 0x4E0, 0x4E4, 0x4EC, false)]
    [InlineData(0x650005u, 0x4C8, 0x4CC, 0x4D0, true)]
    public void Recent_laptops_and_threadrippers_have_their_own_table(uint version, int fclk, int uclk, int mclk, bool toCheck)
    {
        var clocks = ZenMemoryController.ReadClocks(new FakePm(version, new() { [fclk] = 1800, [uclk] = 1400, [mclk] = 2800 })).Clocks!;

        Assert.Equal((1800.0, 1400.0, 2800.0), (clocks.FclkMhz!.Value, clocks.UclkMhz!.Value, clocks.MclkMhz!.Value));
        Assert.Equal((false, toCheck), (clocks.GenericLayout, clocks.ToCheck));
    }

    /// <summary>Dans ces familles, les positions changent d'une version à l'autre : une version absente de la source n'est pas devinée.</summary>
    [Theory]
    [InlineData(0x5C0503u)]
    [InlineData(0x5D0001u)]
    [InlineData(0x650001u)]
    [InlineData(0x640107u)]
    [InlineData(0x4C0002u)]
    public void A_version_without_published_positions_is_not_guessed(uint version) => Assert.Null(ZenMemoryController.LayoutFor(version));

    [Fact]
    public void Uclk_above_mclk_is_flagged_as_a_misread_table()
    {
        var swapped = ZenMemoryController.ReadClocks(new FakePm(0x540104, new() { [0x118] = 2000, [0x128] = 3000, [0x138] = 1500 })).Clocks!;
        Assert.True(swapped.UclkAboveMclk);
        Assert.Null(swapped.UclkMode);
        Assert.False(ZenMemoryController.ReadClocks(new FakePm(0x540104, new() { [0x118] = 2000, [0x128] = 1500, [0x138] = 3000 })).Clocks!.UclkAboveMclk);

        var report = MemoryDetails.Read(new FakeSpd(), null, new FakePm(0x540104, new() { [0x118] = 2000, [0x128] = 3000, [0x138] = 1500 }), windowsMemoryType: null);
        Assert.Contains(report.Notes, n => n.StartsWith("UCLK plus haute que MCLK", StringComparison.Ordinal));
    }

    private sealed class FakeSpd(params SpdImage[] images) : ISpdSource
    {
        public IReadOnlyList<SpdImage> ReadAll() => images;
    }

    [Fact]
    public void Full_report_combines_everything_and_says_what_is_missing()
    {
        var report = MemoryDetails.Read(new FakeSpd(new SpdImage(0, Ddr5Kit(), "Corsair", "SK Hynix")), new FakeSmn(),
            new FakePm(0x540104, new() { [0x118] = 2000, [0x128] = 3000, [0x138] = 3000 }), windowsMemoryType: null);

        Assert.Single(report.Modules);
        Assert.NotNull(report.Live);
        Assert.NotNull(report.Clocks);
        var text = MemoryDetails.ToText(report);
        Assert.Contains("FCLK 2000 MHz", text, StringComparison.Ordinal);
        Assert.Contains("tRCDWR 36", text, StringComparison.Ordinal);
        Assert.Contains("CMK32GX5M2B6000C36", text, StringComparison.Ordinal);
        Assert.Contains("EXPO", text, StringComparison.Ordinal);

        var intel = MemoryDetails.Read(new FakeSpd(), null, null, windowsMemoryType: "DDR5");
        Assert.Null(intel.Live);
        Assert.Equal(2, intel.Notes.Count);
        Assert.NotNull(MemoryDetails.Describe("tCL"));
    }

    [Fact]
    public void Windows_memory_type_is_used_without_spd_and_lpddr5_timings_are_not_guessed()
    {
        Assert.NotNull(MemoryDetails.Read(new FakeSpd(), new FakeSmn(), null, windowsMemoryType: "DDR5").Live);

        var lowPower = MemoryDetails.Read(new FakeSpd(), new FakeSmn(), null, windowsMemoryType: "LPDDR5");
        Assert.Null(lowPower.Live);
        Assert.Contains(lowPower.Notes, n => n.Contains("LPDDR5", StringComparison.Ordinal));
    }

    [Fact]
    public void Chips_that_do_not_answer_give_the_same_reason_as_the_pc_sheet()
    {
        var note = Assert.Single(MemoryDetails.Read(new FakeSpd(), null, null, windowsMemoryType: null).Notes, n => n.StartsWith("Aucune puce SPD lue", StringComparison.Ordinal));

        Assert.Contains("la carte mère bloque peut-être l'accès", note, StringComparison.Ordinal);
        Assert.DoesNotContain("installé", note, StringComparison.Ordinal);
    }

    /// <summary>Contrôleur qui répond, mais où MAUS ne reconnaît aucun canal.</summary>
    private sealed class SilentSmn : ISmnReader
    {
        public uint Read(uint address) => 0;
    }

    [Fact]
    public void An_unknown_memory_controller_is_not_blamed_on_the_driver()
    {
        var report = MemoryDetails.Read(new FakeSpd(), new SilentSmn(), null, windowsMemoryType: "DDR5");

        Assert.Null(report.Live);
        var note = Assert.Single(report.Notes, n => n.StartsWith("Timings réels illisibles", StringComparison.Ordinal));
        Assert.Contains("ne reconnaît pas le contrôleur mémoire", note, StringComparison.Ordinal);
        Assert.DoesNotContain("PawnIO", note, StringComparison.Ordinal);
    }

    [Fact]
    public void The_pc_sheet_tells_a_failed_read_from_chips_that_do_not_answer()
    {
        Assert.Equal((null, "bus occupé"), Maus.Core.Engine.Broker.LocalMausEngine.ReadSpdModules(new FailingSpd()));
        Assert.Equal((null, null), Maus.Core.Engine.Broker.LocalMausEngine.ReadSpdModules(new FakeSpd()));
    }

    private sealed class FailingSpd : ISpdSource
    {
        public IReadOnlyList<SpdImage> ReadAll() => throw new SmbusBusyException("bus occupé");
    }

    [Fact]
    public void A_failed_spd_read_gives_its_own_reason_only()
    {
        var report = MemoryDetails.Read(new FailingSpd(), null, null, windowsMemoryType: null);
        Assert.Contains(report.Notes, n => n.Contains("bus occupé", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Notes, n => n.StartsWith("Aucune puce SPD lue", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_a_complete_spd_read_is_kept()
    {
        Assert.True(PawnIoSpdSource.IsComplete([new SpdImage(0, Ddr4Kit())]));
        Assert.False(PawnIoSpdSource.IsComplete([]));

        var damaged = Ddr4Kit();
        damaged[20] ^= 0x01;
        Assert.False(PawnIoSpdSource.IsComplete([new SpdImage(0, damaged)]));
    }

    [Fact]
    public void A_jedec_profile_with_an_absurd_clock_is_left_out()
    {
        var bytes = Ddr4Kit();
        bytes[18] = 0;
        bytes[125] = 0;
        Assert.DoesNotContain(SpdDecoder.Decode(new SpdImage(0, bytes))!.Profiles, p => p.Kind == ProfileKind.Jedec);
    }
}
