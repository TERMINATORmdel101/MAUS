using System.Buffers.Binary;
using System.Text;
using Maus.Core.Workshop.Memory;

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

    /// <summary>Contrôleur AMD simulé : deux canaux DDR5-6000, 30-36-36-96.</summary>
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
            [0x150204] = 30 | (96 << 8) | (36 << 16) | (36 << 24),
            [0x150208] = 132 | (36 << 16),
        };

        public uint Read(uint address) => Registers.GetValueOrDefault(address);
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
        var live = ZenMemoryController.ReadTimings(new FakeSmn(), ddr5: true)!;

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
    public void Ddr5_settings_leave_out_what_only_exists_in_ddr4()
    {
        var smn = new FakeSmn();
        smn.Registers[0x50224] = 0x12 << 8;

        var ddr5 = ZenMemoryController.ReadTimings(smn, ddr5: true)!;
        Assert.Null(ddr5.Settings.BankGroupSwap);
        Assert.Null(ddr5.Settings.BankGroupSwapAlt);
        Assert.DoesNotContain(ddr5.Timings, t => t.Key == "tTRCPAGE");
        Assert.Equal(18, ddr5.Timings.Single(t => t.Key == "tWRWRSD").Clocks);
        var text = MemoryDetails.ToText(new MemoryDetailReport([], ddr5, null, []));
        Assert.Contains("Power Down activé · rafraîchissement normal", text, StringComparison.Ordinal);
        Assert.DoesNotContain("BGS", text, StringComparison.Ordinal);

        // En DDR4 (rapport en tiers de 100 MHz), rien ne change.
        smn.Registers[0x50200] = 54;
        var ddr4 = ZenMemoryController.ReadTimings(smn, ddr5: false)!;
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

        Assert.Equal(Widest(ddr5High), ZenMemoryController.ReadTimings(smn, ddr5: true)!.Timings.Single(t => t.Key == key).Clocks);

        smn.Registers[0x50200] = 54;
        Assert.Equal(Widest(ddr4High), ZenMemoryController.ReadTimings(smn, ddr5: false)!.Timings.Single(t => t.Key == key).Clocks);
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

        var timings = ZenMemoryController.ReadTimings(smn, ddr5: true)!.Timings;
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
        Assert.Equal(ddr5Rfc, ZenMemoryController.ReadTimings(smn, ddr5: true)!.Timings.Single(t => t.Key == "tRFC").Clocks);

        smn.Registers[0x50200] = 54;
        smn.Registers[0x50260] = 630;
        smn.Registers[0x50264] = 560;
        Assert.Equal(ddr4Rfc, ZenMemoryController.ReadTimings(smn, ddr5: false)!.Timings.Single(t => t.Key == "tRFC").Clocks);
    }

    [Fact]
    public void Ddr5_refresh_times_fall_back_to_the_first_programmed_register_when_the_slot_has_none()
    {
        var smn = new FakeSmn();
        smn.Registers[0x50260] = 0;
        smn.Registers[0x50268] = 700 | (400 << 16);
        smn.Registers[0x502C4] = 300;

        var timings = ZenMemoryController.ReadTimings(smn, ddr5: true)!.Timings;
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

        var timings = ZenMemoryController.ReadTimings(smn, ddr5: false)!.Timings;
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

        Assert.Equal(rfc, ZenMemoryController.ReadTimings(smn, ddr5: false)!.Timings.Single(t => t.Key == "tRFC").Clocks);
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

        Assert.Equal(expected, ZenMemoryController.ReadTimings(smn, ddr5: false)!.Settings.RefreshMode);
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

        Assert.Equal(expected, ZenMemoryController.ReadTimings(smn, ddr5: true)!.Settings.RefreshMode);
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
        Assert.Null(ZenMemoryController.ReadTimings(new FakePmLessSmn(), ddr5: true));
    }

    private sealed class FakePmLessSmn : ISmnReader
    {
        public uint Read(uint address) => 0;
    }

    [Fact]
    public void Pm_table_gives_fclk_uclk_mclk_and_voltages()
    {
        var clocks = ZenMemoryController.ReadClocks(new FakePm(0x540104, new() { [0x118] = 2000, [0x128] = 3000, [0x138] = 3000, [0xD0] = 1.25f, [0x430] = 1.05f }))!;

        Assert.Equal((2000.0, 3000.0, 3000.0), (clocks.FclkMhz!.Value, clocks.UclkMhz!.Value, clocks.MclkMhz!.Value));
        Assert.Equal("1:1", clocks.UclkMode);
        Assert.Equal(1.25, clocks.SocVolts);
        Assert.False(clocks.GenericLayout);

        var generic = ZenMemoryController.ReadClocks(new FakePm(0x540999, new() { [0x118] = 2100, [0x128] = 1600, [0x138] = 3200 }))!;
        Assert.True(generic.GenericLayout);
        Assert.Equal("1:2", generic.UclkMode);

        Assert.Null(ZenMemoryController.ReadClocks(new FakePm(0x999999, [])));
    }

    [Fact]
    public void Raven_ridge_apus_have_their_own_table_and_renoir_conflicts_fall_back_to_generic()
    {
        var raven = ZenMemoryController.ReadClocks(new FakePm(0x1E0004, new() { [0x298] = 1467, [0x29C] = 1467, [0x2A0] = 1467, [0x104] = 1.05f }))!;
        Assert.False(raven.GenericLayout);
        Assert.Equal(1467.0, raven.MclkMhz);
        Assert.Equal(1.05, raven.SocVolts);

        // Renoir 0x370000 à 0x370002 : sources en désaccord, lu avec la disposition générique et signalé « à vérifier ».
        Assert.True(ZenMemoryController.ReadClocks(new FakePm(0x370002, new() { [0x5E8] = 1600, [0x5EC] = 1600, [0x5F0] = 1600 }))!.GenericLayout);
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
    public void Tables_their_source_calls_unverified_are_shown_as_to_be_checked(uint version, int fclk)
    {
        var pm = new FakePm(version, new() { [fclk] = 2000, [fclk + 0x10] = 3000, [fclk + 0x20] = 3000 });

        var clocks = ZenMemoryController.ReadClocks(pm)!;
        Assert.Equal((2000.0, 3000.0, 3000.0), (clocks.FclkMhz!.Value, clocks.UclkMhz!.Value, clocks.MclkMhz!.Value));
        Assert.True(clocks.ToCheck);
        Assert.Contains(MemoryDetails.Read(new FakeSpd(), null, pm, windowsMemoryType: null).Notes,
            n => n.StartsWith("FCLK, UCLK et tensions", StringComparison.Ordinal) && n.Contains("à vérifier", StringComparison.Ordinal));
    }

    [Fact]
    public void Uclk_above_mclk_is_flagged_as_a_misread_table()
    {
        var swapped = ZenMemoryController.ReadClocks(new FakePm(0x540104, new() { [0x118] = 2000, [0x128] = 3000, [0x138] = 1500 }))!;
        Assert.True(swapped.UclkAboveMclk);
        Assert.Null(swapped.UclkMode);
        Assert.False(ZenMemoryController.ReadClocks(new FakePm(0x540104, new() { [0x118] = 2000, [0x128] = 1500, [0x138] = 3000 }))!.UclkAboveMclk);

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
