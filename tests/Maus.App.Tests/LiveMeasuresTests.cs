using System.Reflection;
using System.Windows.Controls;
using Maus.App.ViewModels;
using Maus.App.ViewModels.Workshop;
using Maus.App.Views;
using Maus.Core.Engine.Broker;
using Maus.Core.Preferences;
using Maus.Core.Workshop;

namespace Maus.App.Tests;

/// <summary>Mesures en direct : compteur posé sur le jeu, tuiles « En direct » et fenêtre de surveillance.</summary>
public sealed class LiveMeasuresTests
{
    private static GpuSensor Card(string name, double? load, double? temperature, int? fan = null) => new(name, load, temperature, fan, null, null, null, null, null, null);

    private static SensorSnapshot Sample(params GpuSensor[] cards) => new() { At = DateTimeOffset.Now, CpuPercent = 20, CpuMhz = 4000, Gpus = cards };

    private static string TextOf(FpsOverlayWindow window)
    {
        var panel = (StackPanel)((Border)window.Content).Child;
        return string.Join(" ", panel.Children.OfType<TextBlock>().Select(t => t.Text));
    }

    [Fact]
    public void The_counter_names_the_measured_program() => UiThread.Run(() =>
    {
        // Fenêtre construite, jamais affichée.
        var window = new FpsOverlayWindow();
        window.Display(new FrameSummary("chrome.exe", 600, 60, 20, null, null, 0));
        Assert.StartsWith("chrome.exe  ·  ", TextOf(window), StringComparison.Ordinal);

        window.Display(null);
        Assert.DoesNotContain("chrome.exe", TextOf(window), StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void Without_a_load_reading_the_tiles_follow_the_dedicated_card_and_name_it() => UiThread.Run(() =>
    {
        var live = new LiveViewModel();

        live.Add(Sample(Card("AMD Radeon(TM) Graphics", null, 45), Card("AMD Radeon RX 7800 XT", null, 80, fan: 1500)));

        Assert.Equal("—", live.Gpu.Value);
        Assert.Equal("AMD Radeon RX 7800 XT", live.Gpu.Detail);
        Assert.Equal("80 °C", live.GpuTemperature.Value);
        Assert.Equal("AMD Radeon RX 7800 XT · ventilateur 1500 tr/min", live.GpuTemperature.Detail);
        Assert.Equal([80.0], live.GpuTemperature.Series);

        live.Add(Sample(Card("AMD Radeon RX 7800 XT", 50, 81)));
        Assert.Empty(live.GpuTemperature.Detail);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_monitoring_window_keeps_one_processor_block_and_shows_the_fans() => UiThread.Run(() =>
    {
        EngineHost.Current = DispatchProxy.Create<IMausEngine, FakeEngine>();
        using var workshop = new WorkshopViewModel((_, _) => true, new MemoryPreferencesStore());
        using var monitor = new MonitorViewModel(workshop);

        monitor.Show(Sample(Card("Carte", 10, 50)));
        var processor = monitor.Groups[0];
        var renamed = new List<string?>();
        processor.PropertyChanged += (_, e) => renamed.Add(e.PropertyName);
        Assert.Equal("Processeur", processor.Component);

        monitor.Show(Sample(Card("Carte", 10, 50)) with
        {
            Readings =
            [
                new HardwareReading("Intel Core i7-8700K", ReadingGroup.Cpu, "CPU Package", ReadingKind.Temperature, 64),
                new HardwareReading("ASUS PRIME Z370-A", ReadingGroup.Motherboard, "CPU Fan", ReadingKind.Fan, 0),
            ],
        });

        Assert.Equal(["Intel Core i7-8700K", "Carte", "ASUS PRIME Z370-A"], monitor.Groups.Select(g => g.Component));
        Assert.Contains(nameof(MonitorGroupViewModel.Component), renamed);
        Assert.Contains(processor.Rows, r => r is { Name: "CPU Package", Value: "64 °C" });
        var fan = Assert.Single(monitor.Groups[2].Rows);
        Assert.Equal("0 tr/min", fan.Value);
        Assert.StartsWith("CPU Fan", fan.Tip, StringComparison.Ordinal);
        Assert.Contains("0 tr/min : ventilateur arrêté", fan.Tip, StringComparison.Ordinal);
        Assert.Equal(processor.Rows[0].Name, processor.Rows[0].Tip);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_reset_forgets_the_extremes_of_every_row_even_without_a_current_reading() => UiThread.Run(() =>
    {
        EngineHost.Current = DispatchProxy.Create<IMausEngine, FakeEngine>();
        using var workshop = new WorkshopViewModel((_, _) => true, new MemoryPreferencesStore());
        using var monitor = new MonitorViewModel(workshop);
        var withDriver = Sample() with { Readings = [new HardwareReading("Intel Core i7-8700K", ReadingGroup.Cpu, "CPU Package", ReadingKind.Temperature, 64)] };

        monitor.Show(Sample());
        monitor.Show(withDriver);
        var gone = monitor.Groups[0].Rows.Single(r => r.Name == "Fréquence moyenne");
        var current = monitor.Groups[0].Rows.Single(r => r.Name == "CPU Package");
        Assert.Equal(("—", "4000 MHz", "4000 MHz"), (gone.Value, gone.Min, gone.Max));

        monitor.ResetExtremes();
        Assert.Equal(("—", "—", "—"), (gone.Value, gone.Min, gone.Max));
        Assert.Empty(gone.History);

        monitor.Show(withDriver);
        Assert.Equal(("—", "—"), (gone.Min, gone.Max));
        Assert.Equal(("64 °C", "64 °C", "64 °C"), (current.Value, current.Min, current.Max));
        return Task.CompletedTask;
    });

    [Fact]
    public void Only_a_load_is_written_as_a_percentage()
    {
        string Shown(MonitorKind kind)
        {
            var row = new MonitorRowViewModel("Mesure", kind);
            row.Show(new MonitorRow("Carte", "Mesure", kind, 1200, 1200, 1200));
            return row.Value;
        }

        Assert.All(Enum.GetValues<MonitorKind>().Append((MonitorKind)99), kind => Assert.Equal(kind == MonitorKind.Load, Shown(kind).Contains('%', StringComparison.Ordinal)));
        Assert.Equal("1200 tr/min", Shown(MonitorKind.Fan));
    }
}
