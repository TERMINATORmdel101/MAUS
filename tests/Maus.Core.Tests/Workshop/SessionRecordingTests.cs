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

    /// <summary>L'avis tiré des images l'emporte : celui tiré des charges reste seulement s'il ne le contredit pas.</summary>
    [Theory]
    [InlineData(FrameLimit.Unknown, true, true)]
    [InlineData(FrameLimit.Display, false, false)]
    [InlineData(FrameLimit.Graphics, false, true)]
    [InlineData(FrameLimit.NotGraphics, true, false)]
    public void The_measured_frames_leave_a_single_opinion_about_the_limit(FrameLimit frames, bool processor, bool graphics)
    {
        var byCores = string.Join(' ', Record(60, i => Sample(i, 30, 97, 50)).Summarize(95, frames).Findings);
        Assert.Equal(processor, byCores.Contains("Limité par le processeur", StringComparison.Ordinal));

        var byCard = string.Join(' ', Record(60, i => Sample(i, 30, 50, 99)).Summarize(95, frames).Findings);
        Assert.Equal(graphics, byCard.Contains("Limité par la carte graphique", StringComparison.Ordinal));

        // Un avis retiré ne laisse pas une phrase qui dirait l'inverse des images.
        if (!processor)
        {
            Assert.Equal("Aucun signe de surchauffe ni de mémoire pleine pendant cette session.", byCores);
        }
    }

    /// <summary>La mémoire n'est dite pleine que si elle l'est restée assez longtemps ; un pic court est donné pour ce qu'il est.</summary>
    [Fact]
    public void A_short_memory_peak_is_not_called_a_shortage()
    {
        var peak = Assert.Single(Record(600, i => Sample(i, 30, 50, 40, memoryUsed: i == 300 ? 15 : 8)).Summarize(95).Findings);
        Assert.Contains("montée jusqu'à 94 %", peak, StringComparison.Ordinal);
        Assert.DoesNotContain("disque", peak, StringComparison.Ordinal);

        var full = Assert.Single(Record(600, i => Sample(i, 30, 50, 40, memoryUsed: i <= 120 ? 15 : 8)).Summarize(95).Findings);
        Assert.Contains("pendant 20 % du temps", full, StringComparison.Ordinal);
        Assert.Contains("Windows peut alors devoir utiliser le disque", full, StringComparison.Ordinal);
    }

    [Fact]
    public void Quiet_session_says_so_and_missing_sensors_are_ignored()
    {
        var summary = Record(10, i => Sample(i, 20, 30, 20, cpuTemp: null)).Summarize(95);

        Assert.Null(summary.CpuTemperature.Max);
        Assert.Equal(
            [
                "Aucun signe de mémoire pleine pendant cette session. La charge du processeur ou de la carte graphique n'a pas été lue assez longtemps : MAUS ne peut pas dire ce qui a limité les performances.",
                "Aucun signe de surchauffe de la carte graphique pendant cette session.",
                "Surchauffe du processeur non vérifiée : sa température n'a pas été lue.",
            ],
            summary.Findings);
    }

    /// <summary>Le processeur et la carte graphique sont jugés chacun de leur côté, température et limite lues ; ce qui manque est nommé.</summary>
    [Theory]
    [InlineData(true, true, true, true, "surchauffe, de mémoire pleine", null, null)]
    [InlineData(false, true, true, true, "surchauffe de la carte graphique", "processeur non vérifiée : sa température n'a pas été lue.", null)]
    [InlineData(true, false, true, true, "surchauffe de la carte graphique", "processeur non vérifiée : sa limite de température est inconnue.", null)]
    [InlineData(true, true, true, false, "surchauffe du processeur", null, "carte graphique non vérifiée : sa limite de température est inconnue.")]
    [InlineData(true, true, false, true, "surchauffe du processeur", null, "carte graphique non vérifiée : sa température n'a pas été lue.")]
    [InlineData(false, true, false, false, null, "processeur non vérifiée : sa température n'a pas été lue.", "carte graphique non vérifiée : sa température n'a pas été lue.")]
    public void Heat_is_judged_only_with_a_temperature_and_its_limit(bool cpu, bool cpuLimit, bool gpu, bool gpuLimit, string? cool, string? cpuMissing, string? gpuMissing)
    {
        SensorSnapshot Of(int i, double load) => Sample(i, 30, 50, load, cpuTemp: cpu ? 70 : null) is var s
            ? s with { Gpus = [s.Gpus[0] with { TemperatureC = gpu ? 70 : null, SlowdownTemperatureC = gpuLimit ? 88 : null }] }
            : throw new InvalidOperationException();
        List<string> missing = [];
        if (cpuMissing is not null)
        {
            missing.Add("Surchauffe du " + cpuMissing);
        }

        if (gpuMissing is not null)
        {
            missing.Add("Surchauffe de la " + gpuMissing);
        }

        var quiet = Record(60, i => Of(i, 40)).Summarize(cpuLimit ? 95 : null).Findings;
        var coolLine = quiet.Where(f => f.StartsWith("Aucun signe de surchauffe", StringComparison.Ordinal)).ToList();
        Assert.Equal(cool is null ? [] : [cool], coolLine.Select(f => cool is not null && f.Contains(cool, StringComparison.Ordinal) ? cool : f));
        Assert.Equal(missing, quiet.Where(f => f.StartsWith("Surchauffe", StringComparison.Ordinal)));

        // Un bilan qui a trouvé autre chose nomme aussi ce qui manque.
        var busy = Record(60, i => Of(i, 99)).Summarize(cpuLimit ? 95 : null).Findings;
        Assert.StartsWith("Limité par la carte graphique", busy[0], StringComparison.Ordinal);
        Assert.Equal(missing, busy.Skip(1));
    }

    /// <summary>
    /// Une température lue pendant une partie seulement de la session ne vaut pas pour le reste : la part vérifiée est donnée. Les mesures
    /// qui manquent au tout début (pilote en cours d'ouverture) et quelques trous ne changent rien.
    /// </summary>
    [Theory]
    [InlineData(600, 1, 10, 1)]
    [InlineData(3600, 1, 10, 1)]
    [InlineData(600, 61, 600, null)]
    [InlineData(600, 1, 539, 89)]
    [InlineData(600, 72, 600, 88)]
    [InlineData(11, 11, 11, 9)]
    [InlineData(600, 1, 540, null)]
    [InlineData(60, 11, 60, null)]
    [InlineData(20, 11, 20, null)]
    public void Heat_read_during_a_part_of_the_session_is_not_a_verdict_for_all_of_it(int seconds, int first, int last, int? percent)
    {
        const string cool = "Aucun signe de surchauffe";
        bool Read(int i) => i >= first && i <= last;

        var processor = Record(seconds, i => Sample(i, 30, 50, 40, cpuTemp: Read(i) ? 70 : null)).Summarize(95).Findings;
        var card = Record(seconds, i => Sample(i, 30, 50, 40) is var s && Read(i) ? s : s with { Gpus = [s.Gpus[0] with { SlowdownTemperatureC = null }] }).Summarize(95).Findings;

        if (percent is null)
        {
            Assert.StartsWith(cool, Assert.Single(processor), StringComparison.Ordinal);
            Assert.StartsWith(cool, Assert.Single(card), StringComparison.Ordinal);
            return;
        }

        Assert.Equal("Aucun signe de surchauffe de la carte graphique pendant cette session.", Assert.Single(processor, f => f.Contains(cool, StringComparison.Ordinal)));
        Assert.Equal($"Surchauffe du processeur vérifiée sur une partie seulement de la session ({percent} %) : le reste du temps, sa température n'a pas été lue.", processor[^1]);
        Assert.Equal("Aucun signe de surchauffe du processeur pendant cette session.", Assert.Single(card, f => f.Contains(cool, StringComparison.Ordinal)));
        Assert.Equal($"Surchauffe de la carte graphique vérifiée sur une partie seulement de la session ({percent} %) : le reste du temps, sa température ou sa limite n'a pas été lue.", card[^1]);
    }

    /// <summary>Une surchauffe vue reste signalée, avec la part de la session qui a été vérifiée.</summary>
    [Fact]
    public void Heat_seen_before_the_readings_stop_is_still_reported()
    {
        var findings = Record(600, i => Sample(i, 30, 50, 40, cpuTemp: i <= 60 ? 95 : null)).Summarize(95).Findings;

        Assert.StartsWith("Le processeur a passé 100 % du temps à sa limite", findings[0], StringComparison.Ordinal);
        Assert.StartsWith("Surchauffe du processeur vérifiée sur une partie seulement de la session (10 %)", findings[1], StringComparison.Ordinal);
        Assert.Equal(2, findings.Count);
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
        Assert.StartsWith("\"Date et heure\";", lines[0], StringComparison.Ordinal);
        var time = Start.AddSeconds(1).LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        Assert.StartsWith(time + ";12,5;50;4800;70;;99;70;2700;200;50", lines[1], StringComparison.Ordinal);
    }

    /// <summary>Une partie ou une nuit de test passe minuit : les lignes restent dans l'ordre une fois triées.</summary>
    [Fact]
    public void Exported_times_stay_in_order_after_midnight()
    {
        DateTimeOffset before = new DateTime(2026, 9, 25, 23, 59, 59, DateTimeKind.Local);
        var after = before.AddSeconds(1);
        var session = new SessionRecording(before);
        session.Add(Sample(0, 10, 10, 10) with { At = before });
        session.Add(Sample(0, 10, 10, 10) with { At = after });
        var monitor = new MonitorRecording(before);
        monitor.Add(before, []);
        monitor.Add(after, []);

        foreach (var csv in new[] { session.ToCsv(CultureInfo.GetCultureInfo("fr-FR")), monitor.ToCsv(CultureInfo.GetCultureInfo("fr-FR")) })
        {
            var lines = csv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.StartsWith("\"Date et heure\"", lines[0], StringComparison.Ordinal);
            Assert.StartsWith("2026-09-25 23:59:59", lines[1], StringComparison.Ordinal);
            Assert.StartsWith("2026-09-26 00:00:00", lines[2], StringComparison.Ordinal);
        }
    }
}
