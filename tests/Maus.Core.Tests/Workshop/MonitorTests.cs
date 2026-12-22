using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

public class MonitorTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 26, 14, 0, 0, TimeSpan.FromHours(2));

    private static SensorSnapshot Basic(double cpuMhz, double load, double? gpuTemp = 55) => new()
    {
        At = Now,
        CpuPercent = load,
        CpuMhz = cpuMhz,
        ThermalZoneC = 40,
        MemoryUsedBytes = 8L << 30,
        MemoryTotalBytes = 16L << 30,
        Gpus = [new GpuSensor("NVIDIA GeForce RTX 3070", 30, gpuTemp, null, null, null, 120, 1905, null, null)],
    };

    [Fact]
    public void Tracks_current_min_and_max_per_component()
    {
        var tracker = new MonitorTracker();
        tracker.Update(Basic(4300, 20, gpuTemp: 55));
        tracker.Update(Basic(800, 90, gpuTemp: 71));
        var rows = tracker.Update(Basic(3700, 50, gpuTemp: 60));

        var clock = rows.Single(r => r.Name == "Fréquence moyenne");
        Assert.Equal((3700.0, 800.0, 4300.0), (clock.Value, clock.Min, clock.Max));
        var gpu = rows.Single(r => r is { Component: "NVIDIA GeForce RTX 3070", Kind: MonitorKind.Temperature });
        Assert.Equal((60.0, 55.0, 71.0), (gpu.Value, gpu.Min, gpu.Max));
        Assert.Contains(rows, r => r is { Name: "Consommation", Kind: MonitorKind.Power, Value: 120 });
        Assert.Contains(rows, r => r is { Component: "Mémoire vive", Kind: MonitorKind.Load, Value: 50 });

        tracker.Reset();
        var fresh = tracker.Update(Basic(4000, 10)).Single(r => r.Name == "Fréquence moyenne");
        Assert.Equal((4000.0, 4000.0), (fresh.Min, fresh.Max));
    }

    [Fact]
    public void Driver_readings_replace_the_approximate_cpu_summaries()
    {
        var snapshot = Basic(4300, 20) with
        {
            Readings =
            [
                new HardwareReading("Intel Core i7-8700K", ReadingGroup.Cpu, "CPU Package", ReadingKind.Temperature, 64),
                new HardwareReading("Intel Core i7-8700K", ReadingGroup.Cpu, "CPU Package", ReadingKind.Power, 88.5),
                new HardwareReading("Intel Core i7-8700K", ReadingGroup.Cpu, "Core #1", ReadingKind.Clock, 4700),
                new HardwareReading("Intel Core i7-8700K", ReadingGroup.Cpu, "CPU Total", ReadingKind.Load, 20),
                new HardwareReading("Intel Core i7-8700K", ReadingGroup.Cpu, "Vcore", ReadingKind.Voltage, 1.3),
                new HardwareReading("ASUS PRIME Z370-A", ReadingGroup.Motherboard, "Motherboard", ReadingKind.Temperature, 35),
                new HardwareReading("ASUS PRIME Z370-A", ReadingGroup.Motherboard, "CPU Fan", ReadingKind.Fan, 1200),
            ],
        };

        var rows = new MonitorTracker().Update(snapshot);

        Assert.DoesNotContain(rows, r => r.Name is "Fréquence moyenne" or "Zone thermique ACPI (approximative)");
        Assert.Contains(rows, r => r is { Component: "Intel Core i7-8700K", Name: "CPU Package", Kind: MonitorKind.Temperature, Value: 64 });
        Assert.Contains(rows, r => r is { Component: "Intel Core i7-8700K", Name: "Core #1", Kind: MonitorKind.Clock });
        Assert.Single(rows, r => r.Component == "Intel Core i7-8700K" && r.Kind == MonitorKind.Load);
        Assert.DoesNotContain(rows, r => r.Name == "Vcore");
        Assert.Contains(rows, r => r is { Component: "ASUS PRIME Z370-A", Kind: MonitorKind.Temperature, Value: 35 });
        Assert.Contains(rows, r => r is { Component: "ASUS PRIME Z370-A", Name: "CPU Fan", Kind: MonitorKind.Fan, Value: 1200 });
    }

    /// <summary>Deux cartes identiques : une ligne, des extrêmes et une colonne pour chacune.</summary>
    [Fact]
    public void Two_identical_graphics_cards_keep_their_own_rows()
    {
        const string Name = "NVIDIA GeForce RTX 3070";
        SensorSnapshot Pair(double first, double second) => Basic(4300, 20) with
        {
            Gpus = [new GpuSensor(Name, 30, first, null, null, null, null, null, null, null), new GpuSensor(Name, 30, second, null, null, null, null, null, null, null)],
        };
        var tracker = new MonitorTracker();
        var recording = new MonitorRecording(Now);
        recording.Add(Now, tracker.Update(Pair(50, 90)));
        var rows = tracker.Update(Pair(52, 88)).Where(r => r is { Name: "Température", Kind: MonitorKind.Temperature }).ToList();
        recording.Add(Now.AddSeconds(1), rows);

        Assert.Equal([(Name, 52.0, 50.0, 52.0), (Name + " (2)", 88.0, 88.0, 90.0)], rows.Select(r => (r.Component, r.Value, r.Min, r.Max)));
        Assert.Equal(2, rows.Select(r => r.Key).Distinct().Count());
        Assert.Equal([(Name, 52.0), (Name + " (2)", 90.0)], recording.Stats().Where(s => s.Kind == MonitorKind.Temperature && s.Name == "Température").Select(s => (s.Component, s.Max)));
    }

    private static SensorSnapshot WithDriver() => Basic(4300, 30) with
    {
        Readings = [new HardwareReading("Intel Core i7-8700K", ReadingGroup.Cpu, "CPU Package", ReadingKind.Temperature, 64)],
    };

    [Fact]
    public void The_processor_stays_the_same_component_when_its_name_arrives()
    {
        var tracker = new MonitorTracker();
        var early = tracker.Update(Basic(4300, 20)).Single(r => r.Name == "Charge totale");
        var named = tracker.Update(WithDriver());
        var later = tracker.Update(Basic(4300, 50)).Single(r => r.Name == "Charge totale");

        Assert.Equal("Processeur", early.Component);
        Assert.All(named.Where(r => r.Component == "Intel Core i7-8700K"), r => Assert.Equal(early.Key, r.Key));
        Assert.Equal(20, named.Single(r => r.Name == "Charge totale").Min);

        // Le pilote se tait : même composant, et son nom reste.
        Assert.Equal((early.Key, "Intel Core i7-8700K"), (later.Key, later.Component));
        Assert.Equal((20.0, 50.0), (later.Min, later.Max));
    }

    [Fact]
    public void A_recording_has_one_column_per_measure_under_the_last_known_name()
    {
        var tracker = new MonitorTracker();
        var recording = new MonitorRecording(Now);
        recording.Add(Now, tracker.Update(Basic(4300, 20)));
        recording.Add(Now.AddSeconds(1), tracker.Update(WithDriver()));

        var header = recording.ToCsv(System.Globalization.CultureInfo.GetCultureInfo("fr-FR")).Split(Environment.NewLine)[0];

        Assert.Equal(2, header.Split("Charge totale").Length);
        Assert.Contains("Intel Core i7-8700K · Charge totale (%)", header, StringComparison.Ordinal);
        Assert.DoesNotContain("Processeur", header, StringComparison.Ordinal);
        Assert.Equal((20.0, 30.0), recording.Stats().Where(s => s.Name == "Charge totale").Select(s => (s.Min, s.Max)).Single());
    }

    [Fact]
    public void The_report_quotes_the_driver_readings_before_the_approximate_ones()
    {
        var tracker = new MonitorTracker();
        var recording = new MonitorRecording(Now);
        recording.Add(Now, tracker.Update(Basic(5500, 20) with { ThermalZoneC = 90 }));
        Assert.Contains("fréquence 5500 à 5500 MHz", recording.Summary(0, 0, 0), StringComparison.Ordinal);
        Assert.Contains("température max. 90 °C (Zone thermique ACPI (approximative))", recording.Summary(0, 0, 0), StringComparison.Ordinal);

        var driver = WithDriver();
        recording.Add(Now.AddSeconds(1), tracker.Update(driver with
        {
            Readings = [.. driver.Readings, new HardwareReading("Intel Core i7-8700K", ReadingGroup.Cpu, "Core #1", ReadingKind.Clock, 4900)],
        }));

        var processor = recording.Summary(0, 0, 0).Split(Environment.NewLine).Single(l => l.Contains("Intel Core i7-8700K", StringComparison.Ordinal));
        Assert.Contains("température max. 64 °C (CPU Package)", processor, StringComparison.Ordinal);
        Assert.Contains("fréquence 4900 à 4900 MHz", processor, StringComparison.Ordinal);
    }

    [Fact]
    public void The_export_writes_fans_in_turns_per_minute_and_never_a_percentage_for_an_unknown_kind()
    {
        var recording = new MonitorRecording(Now);
        var fan = Basic(4300, 20) with { Gpus = [new GpuSensor("Carte", null, null, 1500, null, null, null, null, null, null)] };
        recording.Add(Now, [.. new MonitorTracker().Update(fan), new MonitorRow("Carte", "Autre", (MonitorKind)99, 5, 5, 5)]);

        var header = recording.ToCsv(System.Globalization.CultureInfo.GetCultureInfo("fr-FR")).Split(Environment.NewLine)[0];

        Assert.Contains("Carte · Ventilateur (tr/min)", header, StringComparison.Ordinal);
        Assert.Contains("Carte · Autre (?)", header, StringComparison.Ordinal);
    }

    [Fact]
    public void Error_watch_counts_whea_pcie_and_windows_errors_since_opening()
    {
        var since = new DateTime(2026, 9, 26, 14, 0, 0);
        var logs = new FakeEventLogs()
            .Add("System", "Microsoft-Windows-WHEA-Logger", 17, since.AddMinutes(1), level: 3,
                message: "A corrected hardware error has occurred. Component: PCI Express Root Port")
            .Add("System", "Microsoft-Windows-WHEA-Logger", 19, since.AddMinutes(2), level: 3, message: "Component: Processor Core")
            .Add("System", "Microsoft-Windows-WHEA-Logger", 17, since.AddMinutes(-5), level: 3, message: "PCI Express, before opening")
            .Add("System", "Microsoft-Windows-WHEA-Logger", 18, since.AddMinutes(3), level: 2, message: "Fatal: Processor Core")
            .Add("System", "Service Control Manager", 7031, since.AddMinutes(4), level: 2)
            .Add("Application", "Application Error", 1000, since.AddMinutes(5), level: 2)
            .Add("Application", "Some App", 1, since.AddMinutes(6), level: 3);

        var result = new ErrorWatchTail(logs, since).Poll();

        Assert.Equal(3, result.Hardware);
        Assert.Equal(1, result.PciExpress);
        Assert.Equal(2, result.Windows);
        Assert.False(result.Incomplete);
        Assert.Equal("Application Error", result.Events[0].Provider);
        Assert.Single(result.Events, e => e.Id == 18);
    }

    [Fact]
    public void Error_watch_counts_the_memory_errors_apart()
    {
        var since = new DateTime(2026, 9, 26, 14, 0, 0);
        var logs = new FakeEventLogs()
            .Add("System", "Microsoft-Windows-WHEA-Logger", 47, since.AddMinutes(1), level: 3)
            .Add("System", "Microsoft-Windows-WHEA-Logger", 19, since.AddMinutes(2), level: 3)
            .Add("Application", "Some App", 47, since.AddMinutes(3), level: 2);

        var tail = new ErrorWatchTail(logs, since);
        var first = tail.Poll();
        Assert.Equal((2, 1), (first.Hardware, first.Memory));
        logs.Add("System", "Microsoft-Windows-WHEA-Logger", 46, since.AddMinutes(4), level: 2);
        Assert.Equal(2, tail.Poll().Memory);
    }

    [Fact]
    public void Tail_reads_only_what_is_new_and_adds_up_the_counters()
    {
        var since = new DateTime(2026, 9, 26, 14, 0, 0);
        var logs = new FakeEventLogs()
            .Add("System", "Microsoft-Windows-WHEA-Logger", 17, since.AddMinutes(1), level: 3, message: "Component: PCI Express Root Port")
            .Add("System", "Microsoft-Windows-WHEA-Logger", 17, since.AddMinutes(-5), level: 3, message: "before opening")
            .Add("Application", "Some App", 1, since.AddMinutes(2), level: 3)
            .Add("Application", "Application Error", 1000, since.AddMinutes(3), level: 2);
        var tail = new ErrorWatchTail(logs, since);

        var first = tail.Poll();

        Assert.Equal((1, 1, 1), (first.Hardware, first.PciExpress, first.Windows));
        Assert.Equal(["Application Error", "Microsoft-Windows-WHEA-Logger"], first.Events.Select(e => e.Provider));

        var nothing = tail.Poll();

        Assert.Equal((1, 1, 1), (nothing.Hardware, nothing.PciExpress, nothing.Windows));
        Assert.Empty(nothing.Events);

        logs.Add("System", "Service Control Manager", 7031, since.AddMinutes(4), level: 2)
            .Add("System", "Microsoft-Windows-WHEA-Logger", 18, since.AddMinutes(5), level: 2, message: "Fatal: Processor Core");

        var next = tail.Poll();

        Assert.Equal((2, 1, 2), (next.Hardware, next.PciExpress, next.Windows));
        Assert.Equal([18, 7031], next.Events.Select(e => e.Id));
    }

    [Fact]
    public void Tail_counters_are_not_capped_by_the_displayed_list()
    {
        var since = new DateTime(2026, 9, 26, 14, 0, 0);
        var logs = new FakeEventLogs();
        for (var i = 0; i < ErrorWatch.MaxEvents + 50; i++)
        {
            logs.Add("Application", "Application Error", 1000, since.AddSeconds(i), level: 2);
        }

        Assert.Equal(ErrorWatch.MaxEvents + 50, new ErrorWatchTail(logs, since).Poll().Windows);
    }

    [Fact]
    public void Unreadable_log_is_reported_as_incomplete()
    {
        var result = new ErrorWatchTail(new FakeEventLogs().Deny("Application"), DateTime.Now.AddMinutes(-1)).Poll();

        Assert.True(result.Incomplete);
        Assert.Equal(0, result.Windows);
    }

    [Fact]
    public void Fatal_and_corrected_whea_errors_are_both_read()
    {
        var since = new DateTime(2026, 5, 1, 12, 0, 0);
        var logs = new FakeEventLogs()
            .Add("System", "Microsoft-Windows-WHEA-Logger", 2, since.AddMinutes(1), level: 3, message: "corrigée")
            .Add("System", "Microsoft-Windows-WHEA-Logger", 1, since.AddMinutes(2), message: "irrécupérable");

        var result = new ErrorWatchTail(logs, since).Poll();

        Assert.False(result.Incomplete);
        Assert.Equal(2, result.Hardware);
        Assert.Equal(new WheaCount(2, 0), WheaEvents.ReadSince(logs, since));
    }

    [Fact]
    public void Errors_of_the_pci_express_link_are_counted_apart_without_reading_the_message()
    {
        var since = new DateTime(2026, 9, 26, 14, 0, 0);
        var logs = new FakeEventLogs()
            .Add("System", "Microsoft-Windows-WHEA-Logger", 17, since.AddMinutes(1), new() { ["ErrorSource"] = "4", ["PortType"] = "4" }, level: 3);

        Assert.Equal(new WheaCount(0, 1), WheaEvents.ReadSince(logs, since));

        logs.Add("System", "Microsoft-Windows-WHEA-Logger", 19, since.AddMinutes(2), level: 3)
            .Add("System", "Microsoft-Windows-WHEA-Logger", 47, since.AddMinutes(3), level: 3)
            .Add("System", "Microsoft-Windows-WHEA-Logger", 16, since.AddMinutes(4));

        // 47 : Windows nomme la mémoire ; l'erreur reste comptée hors PCI Express, avec sa part donnée à part.
        Assert.Equal(new WheaCount(2, 2, Memory: 1), WheaEvents.ReadSince(logs, since));
        Assert.Null(WheaEvents.ReadSince(new FakeEventLogs().Deny("System"), since));
    }
}
