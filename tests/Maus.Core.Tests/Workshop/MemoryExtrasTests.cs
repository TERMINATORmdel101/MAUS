using System.Globalization;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Memory;

namespace Maus.Core.Tests.Workshop;

public class MemoryExtrasTests
{
    private static readonly DateTimeOffset Monday = new(2026, 9, 28, 20, 0, 0, TimeSpan.FromHours(2));

    private static IntelMemoryReport Intel(int cl, int trfc, double dclk, string commandRate) => new(
        "Intel Core 6e à 10e génération", true, ["A", "B"], "DDR4",
        [new ImcSettingValue("CommandRate", commandRate)],
        [new ImcClockValue("DCLK", 13, dclk)],
        null, null,
        [
            new MemoryTiming("tCL", TimingGroup.Primary, cl),
            new MemoryTiming("tRCD", TimingGroup.Primary, 19),
            new MemoryTiming("tRP", TimingGroup.Primary, 19),
            new MemoryTiming("tRAS", TimingGroup.Primary, 39),
            new MemoryTiming("tRFC", TimingGroup.Secondary, trfc),
        ],
        [], false, []);

    private static MemoryDetailReport Report(IntelMemoryReport intel) => new([], null, null, [], intel);

    private static readonly IReadOnlyList<MemorySlotConfiguration> Slots =
        [new MemorySlotConfiguration("ChannelA-DIMM1", "3200 Series", "Patriot", 8L << 30, 3467, 1.25, "DDR4")];

    [Fact]
    public void Snapshot_keeps_clocks_settings_timings_and_modules_with_a_one_line_summary()
    {
        var snapshot = MemorySnapshot.From(Report(Intel(16, 607, 1733.3, "2N")), Slots, "1.452 V", Monday);

        Assert.Equal("DDR4-3467 · 16-19-19-39 · 2N", snapshot.Summary);
        Assert.Contains(snapshot.Values, v => v is { Key: "tCL", Value: "16" });
        Assert.Contains(snapshot.Values, v => v.Key == "DCLK" && v.Value == "3467 MT/s");
        Assert.Contains(snapshot.Values, v => v.Key == "voltage" && v.Value == "1.452 V");
        Assert.Contains(snapshot.Values, v => v.Value == "Patriot 3200 Series");
    }

    [Fact]
    public void Comparison_lists_only_what_changed_after_a_bios_tweak()
    {
        var before = MemorySnapshot.From(Report(Intel(16, 607, 1733.3, "2N")), Slots, "1.452 V", Monday);
        var after = MemorySnapshot.From(Report(Intel(15, 560, 1733.3, "1N")), Slots, "1.452 V", Monday.AddHours(1));

        var differences = MemorySnapshot.Compare(before, after);

        Assert.Equal(3, differences.Count);
        Assert.Contains(new MemoryDifference("tCL", "16", "15"), differences);
        Assert.Contains(new MemoryDifference("tRFC", "607", "560"), differences);
        Assert.Contains("tCL : 16 → 15", MemorySnapshot.Describe(differences), StringComparison.Ordinal);
        Assert.Equal(string.Join(Environment.NewLine, "Tension mesurée : 1.452 V → —", "Vitesse appliquée (DIMM 1) : — → 3200 MT/s", "Gear Down : activé → désactivé"),
            MemorySnapshot.Describe([new MemoryDifference("voltage", "1.452 V", null), new MemoryDifference("slot.speed:DIMM 1", null, "3200 MT/s"), new MemoryDifference("Gear Down", "on", "off")]));
        Assert.StartsWith("Aucune différence", MemorySnapshot.Describe(MemorySnapshot.Compare(before, before)), StringComparison.Ordinal);
    }

    [Fact]
    public void An_older_ryzen_snapshot_says_it_was_read_otherwise_and_leaves_out_what_ddr5_does_not_have()
    {
        static MemoryDetailReport Ryzen(int twrwrsd) => new([], new LiveMemoryTimings(true, [0], 3000, 6000,
            [new MemoryTiming("tRPpb", TimingGroup.Tertiary, 20), new MemoryTiming("tWRWRSD", TimingGroup.Tertiary, twrwrsd)],
            new ControllerSettings(false, false, true, null, null, "normal"), false), null, []);
        static MemorySnapshot Older(MemorySnapshot snapshot)
        {
            // Telle qu'elle est relue du disque : sans règles de lecture.
            var text = System.Text.Json.JsonSerializer.Serialize(snapshot with { Values = [.. snapshot.Values, new MemoryValue("tTRCPAGE", "312")] })
                .Replace("\"ReadingRules\":2,", string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain("ReadingRules", text, StringComparison.Ordinal);
            return System.Text.Json.JsonSerializer.Deserialize<MemorySnapshot>(text)!;
        }

        var now = MemorySnapshot.From(Ryzen(18), Slots, null, Monday.AddHours(1));
        var same = Older(MemorySnapshot.From(Ryzen(18), Slots, null, Monday));
        var other = Older(MemorySnapshot.From(Ryzen(2), Slots, null, Monday));

        Assert.Equal(0, same.ReadingRules);
        Assert.Empty(MemorySnapshot.Compare(same, now));
        Assert.StartsWith("Aucune différence", MemorySnapshot.Describe(same, now), StringComparison.Ordinal);
        Assert.Equal(new MemoryDifference("tWRWRSD", "2", "18"), Assert.Single(MemorySnapshot.Compare(other, now)));
        Assert.Contains("version précédente de MAUS", MemorySnapshot.Describe(other, now), StringComparison.Ordinal);

        // Deux fiches lues de la même façon, ou un processeur Intel : rien à signaler.
        Assert.DoesNotContain("version précédente", MemorySnapshot.Describe(MemorySnapshot.From(Ryzen(2), Slots, null, Monday), now), StringComparison.Ordinal);
        var intel = MemorySnapshot.From(Report(Intel(16, 607, 1733.3, "2N")), Slots, null, Monday) with { ReadingRules = 0 };
        Assert.DoesNotContain("version précédente", MemorySnapshot.Describe(intel, MemorySnapshot.From(Report(Intel(15, 607, 1733.3, "2N")), Slots, null, Monday)), StringComparison.Ordinal);
    }

    [Fact]
    public void An_older_ddr4_ryzen_snapshot_also_says_it_was_read_otherwise()
    {
        static MemorySnapshot Ryzen(int trdwr, DateTimeOffset at) => MemorySnapshot.From(new MemoryDetailReport([], new LiveMemoryTimings(false, [0], 1800, 3600,
            [new MemoryTiming("tRDWR", TimingGroup.Tertiary, trdwr)],
            new ControllerSettings(false, false, true, false, false, "normal"), false), null, []), Slots, null, at);

        var now = Ryzen(9, Monday.AddHours(1));
        Assert.Contains("version précédente de MAUS", MemorySnapshot.Describe(Ryzen(41, Monday) with { ReadingRules = 0 }, now), StringComparison.Ordinal);
        Assert.DoesNotContain("version précédente", MemorySnapshot.Describe(Ryzen(41, Monday), now), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, false, 0, false, true)] // la fiche actuelle est au premier palier : c'est l'autre qui ne l'est pas
    [InlineData(0, false, 1, false, true)]
    [InlineData(0, true, 0, false, true)]
    [InlineData(0, false, 0, true, true)]
    [InlineData(0, false, 0, false, false)]
    [InlineData(1, false, 1, false, false)] // même palier : l'écart ne vient pas de là
    public void Snapshots_of_two_speed_levels_say_a_difference_may_not_be_a_setting(int before, bool beforeMixed, int after, bool afterMixed, bool said)
    {
        static MemorySnapshot Ryzen(int cas, int level, bool mixed)
        {
            var saved = MemorySnapshot.From(new MemoryDetailReport([], new LiveMemoryTimings(true, [0], 3000, 6000,
                [new MemoryTiming("tCL", TimingGroup.Primary, cas)],
                new ControllerSettings(false, false, true, null, null, "normal"), false, "DDR5", level, mixed), null, []), Slots, null, Monday);

            // Telle qu'elle est relue du disque.
            return System.Text.Json.JsonSerializer.Deserialize<MemorySnapshot>(System.Text.Json.JsonSerializer.Serialize(saved))!;
        }

        const string Note = "un écart peut venir de là, sans aucun réglage modifié";
        var text = MemorySnapshot.Describe(Ryzen(40, before, beforeMixed), Ryzen(30, after, afterMixed));
        Assert.StartsWith("tCL : 40 → 30", text, StringComparison.Ordinal);
        Assert.Equal(said, text.Contains(Note, StringComparison.Ordinal));

        // Le palier n'est pas un réglage : seul, il n'est pas un écart.
        Assert.Empty(MemorySnapshot.Compare(Ryzen(30, before, beforeMixed), Ryzen(30, after, afterMixed)));
        Assert.StartsWith("Aucune différence", MemorySnapshot.Describe(Ryzen(30, before, beforeMixed), Ryzen(30, after, afterMixed)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_snapshot_saved_without_its_speed_level_is_still_read()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<MemorySnapshot>("{\"At\":\"2026-09-28T20:00:00+02:00\",\"ReadingRules\":1}")!;

        Assert.Equal((1, 0, false), (old.ReadingRules, old.SpeedLevel, old.SpeedLevelMixed));
    }

    [Fact]
    public void Store_keeps_the_latest_snapshots_newest_first()
    {
        var directory = Path.Combine(Path.GetTempPath(), "maus-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new MemorySnapshotStore(directory);
            for (var i = 0; i < MemorySnapshotStore.Keep + 3; i++)
            {
                store.Save(MemorySnapshot.From(Report(Intel(14 + (i % 3), 600, 1733.3, "2N")), Slots, null, Monday.AddMinutes(i)));
            }

            File.WriteAllText(Path.Combine(directory, "fiche-99999999-999999.json"), "{ abîmé");
            var list = store.List();

            Assert.Equal(MemorySnapshotStore.Keep, list.Count);
            Assert.Equal(Monday.AddMinutes(MemorySnapshotStore.Keep + 2), list[0].At);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Recording_summarizes_extremes_and_errors_and_exports_csv()
    {
        var recording = new MonitorRecording(Monday);
        MonitorRow Row(string name, MonitorKind kind, double value) => new("Intel Core i7-8700K", name, kind, value, value, value);
        recording.Add(Monday.AddSeconds(1), [Row("CPU Package", MonitorKind.Temperature, 60), Row("CPU Package", MonitorKind.Power, 90)]);
        recording.Add(Monday.AddSeconds(2), [Row("CPU Package", MonitorKind.Temperature, 78), Row("CPU Package", MonitorKind.Power, 120)]);

        var stat = recording.Stats().Single(s => s.Kind == MonitorKind.Temperature);
        Assert.Equal((60.0, 69.0, 78.0), (stat.Min, stat.Average, stat.Max));

        var clean = recording.Summary(0, 0, 0);
        Assert.Contains("température max. 78 °C", clean, StringComparison.Ordinal);
        Assert.Contains("Aucune erreur matérielle", clean, StringComparison.Ordinal);
        Assert.Contains("dont 1 du bus PCI Express", recording.Summary(2, 1, 0), StringComparison.Ordinal);

        // Tout vient de la liaison PCI Express : le réglage du processeur n'est pas mis en cause.
        var onlyPciExpress = recording.Summary(2, 2, 0);
        Assert.Contains("2 erreur(s) matérielle(s) (WHEA) pendant le relevé, sur la liaison PCI Express", onlyPciExpress, StringComparison.Ordinal);
        Assert.DoesNotContain("réglage", onlyPciExpress, StringComparison.Ordinal);

        // Mémoire vive : elle est nommée, seule ou avec d'autres erreurs, avec quoi vérifier.
        var onlyMemory = recording.Summary(2, 0, 0, memoryErrors: 2);
        Assert.Contains("2 erreur(s) de la mémoire vive", onlyMemory, StringComparison.Ordinal);
        Assert.Contains("XMP", onlyMemory, StringComparison.Ordinal);
        Assert.DoesNotContain("PCI Express", onlyMemory, StringComparison.Ordinal);
        var mixed = recording.Summary(3, 1, 0, memoryErrors: 1);
        Assert.Contains("3 erreur(s) matérielle(s) (WHEA) pendant le relevé, dont 1 du bus PCI Express", mixed, StringComparison.Ordinal);
        Assert.Contains("Dont erreurs de la mémoire vive : 1.", mixed, StringComparison.Ordinal);
        Assert.DoesNotContain("mémoire vive", recording.Summary(3, 1, 0), StringComparison.Ordinal);

        var csv = recording.ToCsv(CultureInfo.GetCultureInfo("fr-FR")).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, csv.Length);
        Assert.Contains("Intel Core i7-8700K · CPU Package (°C)", csv[0], StringComparison.Ordinal);
        Assert.EndsWith("120", csv[2], StringComparison.Ordinal);
    }
}
