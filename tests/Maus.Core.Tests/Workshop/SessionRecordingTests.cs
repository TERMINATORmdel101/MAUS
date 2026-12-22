using System.Globalization;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

public class SessionRecordingTests
{
    private static readonly DateTimeOffset Start = new(2026, 9, 25, 20, 0, 0, TimeSpan.FromHours(2));

    private static SensorSnapshot Sample(int second, double cpu, double maxCore, double gpu, double? cpuTemp = 70, double gpuTemp = 70, long memoryUsed = 8) => new()
    {
        At = Start.AddSeconds(second),
        CpuPercent = cpu,
        CorePercents = [maxCore, cpu],
        CpuMhz = 4800,
        CpuTemperatureC = cpuTemp,
        MemoryUsedBytes = memoryUsed,
        MemoryTotalBytes = 16,
        Gpus = [new GpuSensor("RTX", gpu, gpuTemp, null, null, null, 200, 2700, null, 88)],
    };

    private static SessionRecording Record(int seconds, Func<int, SensorSnapshot> make)
    {
        var recording = new SessionRecording(Start);
        for (var i = 1; i <= seconds; i++)
        {
            recording.Add(make(i));
        }

        return recording;
    }

    [Fact]
    public void Gpu_bound_game_is_described_as_normal()
    {
        var summary = Record(60, i => Sample(i, 40, 70, 99)).Summarize(95);

        Assert.Equal(TimeSpan.FromSeconds(60), summary.Duration);
        Assert.Equal(99, summary.GpuLoad.Average);
        Assert.Contains(summary.Findings, f => f.Contains("carte graphique", StringComparison.Ordinal) && f.Contains("normal", StringComparison.Ordinal));
    }

    [Fact]
    public void Saturated_core_with_waiting_gpu_is_cpu_bound()
    {
        var summary = Record(60, i => Sample(i, 30, 100, 60)).Summarize(95);

        Assert.Contains(summary.Findings, f => f.StartsWith("Limité par le processeur 100 %", StringComparison.Ordinal));
    }

    [Fact]
    public void Heat_and_full_memory_are_reported()
    {
        var summary = Record(60, i => Sample(i, 90, 95, 97, cpuTemp: 94, gpuTemp: 88, memoryUsed: 15)).Summarize(95);

        Assert.Contains(summary.Findings, f => f.Contains("limite de température", StringComparison.Ordinal));
        Assert.Contains(summary.Findings, f => f.Contains("seuil de ralentissement", StringComparison.Ordinal));
        Assert.Contains(summary.Findings, f => f.Contains("90 %", StringComparison.Ordinal));
        Assert.Equal(94, summary.CpuTemperature.Max);
    }

    [Fact]
    public void Quiet_session_says_so_and_missing_sensors_are_ignored()
    {
        var summary = Record(10, i => Sample(i, 20, 30, 20, cpuTemp: null)).Summarize(95);

        Assert.Single(summary.Findings);
        Assert.Null(summary.CpuTemperature.Max);
    }

    private static GpuSensor Card(string name, double? load, double? temperature) => new(name, load, temperature, null, null, null, null, null, null, null);

    [Fact]
    public void Two_cards_without_a_load_reading_give_no_conclusion_about_the_bottleneck()
    {
        var summary = Record(60, i => Sample(i, 60, 100, 0, cpuTemp: 60) with
        {
            Gpus = [Card("AMD Radeon(TM) Graphics", null, 45), Card("AMD Radeon RX 7800 XT", null, 80)],
        }).Summarize(95);

        Assert.DoesNotContain(summary.Findings, f => f.Contains("goulot d'étranglement", StringComparison.Ordinal));
        Assert.Contains(summary.Findings, f => f.Contains("ne peut pas dire ce qui a limité", StringComparison.Ordinal));
        Assert.Null(summary.GpuLoad.Max);
        Assert.Equal(80, summary.GpuTemperature.Max);
    }

    [Fact]
    public void Without_the_load_of_the_cores_the_reason_does_not_blame_the_graphics_card_alone()
    {
        var summary = Record(60, i => Sample(i, 30, 50, 60) with { CorePercents = [] }).Summarize(95);

        Assert.Equal(60, summary.GpuLoad.Average);
        Assert.Contains("La charge du processeur ou de la carte graphique n'a pas été lue assez longtemps", Assert.Single(summary.Findings), StringComparison.Ordinal);
    }

    [Fact]
    public void A_full_session_with_the_load_read_still_says_that_nothing_was_limiting()
    {
        var summary = Record(60, i => Sample(i, 30, 50, 40)).Summarize(95);

        Assert.Contains("goulot d'étranglement", Assert.Single(summary.Findings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null, "AMD Radeon RX 7800 XT")]
    [InlineData(null, 0.0, "AMD Radeon RX 7800 XT")]
    [InlineData(0.0, 0.0, "AMD Radeon RX 7800 XT")]
    [InlineData(35.0, 10.0, "AMD Radeon(TM) Graphics")]
    public void The_main_card_is_the_busiest_then_the_dedicated_one(double? integrated, double? dedicated, string expected)
    {
        var sample = Sample(1, 10, 10, 0) with { Gpus = [Card("AMD Radeon(TM) Graphics", integrated, 45), Card("AMD Radeon RX 7800 XT", dedicated, 80)] };

        Assert.Equal(expected, sample.MainGpu()?.Name);
    }

    [Fact]
    public void A_card_at_rest_is_kept_before_a_card_whose_load_is_not_read()
    {
        var sample = Sample(1, 10, 10, 0) with { Gpus = [Card("Écran virtuel", null, null), Card("Intel(R) UHD Graphics 770", null, null), Card("NVIDIA GeForce RTX 4070", 0, 40)] };

        Assert.Equal("NVIDIA GeForce RTX 4070", sample.MainGpu()?.Name);
        Assert.Equal("Intel(R) UHD Graphics 770", (sample with { Gpus = [.. sample.Gpus.Take(2)] }).MainGpu()?.Name);
        Assert.Null((sample with { Gpus = [] }).MainGpu());
    }

    [Fact]
    public void Csv_follows_the_windows_language()
    {
        var csv = Record(2, i => Sample(i, 12.5, 50, 99)).ToCsv(CultureInfo.GetCultureInfo("fr-FR"));
        var lines = csv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length);
        Assert.StartsWith("\"Heure\";", lines[0], StringComparison.Ordinal);
        var time = Start.AddSeconds(1).LocalDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        Assert.StartsWith(time + ";12,5;50;4800;70;;99;70;2700;200;50", lines[1], StringComparison.Ordinal);
    }
}
