using System.Buffers.Binary;
using System.Text;
using Maus.Core.Workshop.Memory;

namespace Maus.Core.Tests.Workshop;

/// <summary>Ce que la fiche mémoire dit en plus depuis la 1.0.1 : la version d'AGESA et la tension VDD MISC.</summary>
public class MemoryPcIdentityTests
{
    [Theory]
    [InlineData("xxAGESA!V9\0ComboAm5PI 1.3.0.1f PatchA\0\0suite", "ComboAm5PI 1.3.0.1f PatchA")]
    [InlineData("AGESA!V9 ComboAm4v2PI 1.2.0.8\0", "ComboAm4v2PI 1.2.0.8")]
    [InlineData("AGESA!V9\0" + "0\0\0AGESA!V9\0ComboAm5PI 1.2.0.3\0", "ComboAm5PI 1.2.0.3")]
    [InlineData("AGESA!BB\0RaphaelPI 1.0.0.1", "RaphaelPI 1.0.0.1")]
    [InlineData("AGESA!V9", null)]
    [InlineData("numero 1.2.3 sans marque", null)]
    [InlineData("", null)]
    public void Agesa_version_follows_its_marker(string tables, string? expected) =>
        Assert.Equal(expected, MemoryPcIdentity.AgesaIn(Encoding.ASCII.GetBytes(tables)));

    /// <summary>Positions de VDD MISC données par ZenStates-Core (PowerTable.cs), une par disposition.</summary>
    [Theory]
    [InlineData(0x540100u, 0x98)]
    [InlineData(0x540102u, 0xCC)]
    [InlineData(0x540104u, 0xE4)]
    [InlineData(0x540208u, 0xE8)]
    [InlineData(0x000400u, 0xE4)]
    [InlineData(0x5C0002u, 0x134)]
    [InlineData(0x5C0203u, 0x13C)]
    [InlineData(0x620205u, 0xEC)]
    [InlineData(0x000620u, 0xEC)]
    [InlineData(0x730204u, 0x1B8)]
    [InlineData(0x380805u, -1)]
    [InlineData(0x400005u, -1)]
    [InlineData(0x4C0008u, -1)]
    public void Vdd_misc_is_where_the_published_tables_put_it(uint version, int expected) =>
        Assert.Equal(expected, ZenMemoryController.Layouts.Single(l => l.Version == version).VddMisc);

    [Fact]
    public void Vdd_misc_is_read_next_to_the_soc_voltage()
    {
        var table = new byte[0x994];
        void Set(int offset, float value) => BinaryPrimitives.WriteSingleLittleEndian(table.AsSpan(offset, 4), value);
        Set(0x11C, 2200);
        Set(0x13C, 3200);
        Set(0xD8, 1.2f);
        Set(0xEC, 1.1f);

        Assert.Equal(1.1, ZenMemoryController.ReadClocks(new Table(table)).Clocks!.VddMiscVolts);
    }

    private sealed class Table(byte[] bytes) : IPmTableReader
    {
        public uint? Version() => 0x620205;

        public byte[] Read(int size) => bytes;
    }
}
