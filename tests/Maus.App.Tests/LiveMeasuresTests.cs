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
        Assert.Equal("ventilateur 1500\u00A0tr/min · AMD Radeon RX 7800 XT", live.GpuTemperature.Detail);
        Assert.Equal([80.0], live.GpuTemperature.Series);

        live.Add(Sample(Card("AMD Radeon RX 7800 XT", 50, 81)));
        Assert.Empty(live.GpuTemperature.Detail);
        return Task.CompletedTask;
    });

    [Fact]
    public void Without_a_processor_temperature_the_page_says_what_is_missing() => UiThread.Run(() =>
    {
        var live = new LiveViewModel();
        Assert.Empty(live.ThermalNote);

        (string Tile, string Note) Shown(bool installed, bool rights, double? zone = null)
        {
            live.Sensors = new SensorState(installed, null, rights, null, false, null);
            live.Add(Sample() with { ThermalZoneC = zone });
            return (live.CpuTemperature.Detail, live.ThermalNote);
        }

        var absent = Shown(installed: false, rights: false);
        Assert.Equal("pilote PawnIO requis", absent.Tile);
        Assert.Contains("Installez le pilote PawnIO", absent.Note, StringComparison.Ordinal);

        var limited = Shown(installed: true, rights: false);
        Assert.Equal("droits administrateur requis", limited.Tile);
        Assert.Contains("« Activer les capteurs avancés »", limited.Note, StringComparison.Ordinal);

        var unread = Shown(installed: true, rights: true, zone: 42);
        Assert.Equal("température non lue", unread.Tile);
        Assert.Contains("42 °C (indication approximative", unread.Note, StringComparison.Ordinal);
        Assert.Contains("en ce moment", unread.Note, StringComparison.Ordinal);

        Assert.All(new[] { limited, unread }, shown => Assert.DoesNotContain("Installez", shown.Note, StringComparison.Ordinal));
        return Task.CompletedTask;
    });

    /// <summary>Le chemin complet : ce que le moteur dit du pilote arrive sur la page dès la première mesure.</summary>
    [Fact]
    public void The_first_reading_already_says_that_only_the_rights_are_missing() => UiThread.Run(async () =>
    {
        var engine = DispatchProxy.Create<IMausEngine, FakeEngine>();
        ((FakeEngine)(object)engine).Answers["SampleSensorsAsync"] = _ => new SensorReading(Sample(), new SensorState(PawnIoInstalled: true, "2.0", EngineElevated: false, null, false, null));
        EngineHost.Current = engine;
        using var workshop = new WorkshopViewModel((_, _) => true, new MemoryPreferencesStore()) { Section = WorkshopViewModel.SectionLive };
        var first = new TaskCompletionSource<(string Tile, string Note)>();
        workshop.Sampled += (_, _) => first.TrySetResult((workshop.Live.CpuTemperature.Detail, workshop.Live.ThermalNote));

        workshop.IsActive = true;
        var (tile, note) = await first.Task.WaitAsync(TimeSpan.FromSeconds(20));
        workshop.IsActive = false;

        Assert.Equal("droits administrateur requis", tile);
        Assert.Contains("« Activer les capteurs avancés »", note, StringComparison.Ordinal);
    });

    [Fact]
    public void The_disk_tile_keeps_the_room_of_a_long_detail_only_with_several_disks() => UiThread.Run(() =>
    {
        var live = new LiveViewModel();

        live.Add(Sample() with { Disks = [new DiskActivity("0 C:", 5)] });
        Assert.False(live.Disk.HasLongDetail);

        live.Add(Sample() with { Disks = [new DiskActivity("0 C:", 5), new DiskActivity("1 D:", 1)] });
        Assert.True(live.Disk.HasLongDetail);
        Assert.All(live.Metrics.Where(m => m != live.Disk), m => Assert.False(m.HasLongDetail));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_orange_zone_gives_the_temperature_where_it_starts() => UiThread.Run(() =>
    {
        var live = new LiveViewModel { CpuMaxC = 95 };

        live.Add(Sample(new GpuSensor("Carte", 10, 50, null, null, null, null, null, null, 91)) with { CpuTemperatureC = 60 });

        Assert.Equal("ralentit à 91 °C · zone orange dès 81 °C (choix de MAUS)", live.GpuTemperature.Gauge!.Legend);

        // À l'écran, un nombre ne se sépare pas de son unité, ni « ° » de « C » ; la fiche copiée garde les espaces ordinaires.
        Assert.Equal("ralentit à 91\u00A0°\u2060C · zone orange dès 81\u00A0°\u2060C (choix de MAUS)", live.GpuTemperature.Gauge.ShownLegend);
        Assert.Equal(81, live.GpuTemperature.Gauge.Elevated);
        Assert.EndsWith("zone orange dès 85 °C (choix de MAUS)", live.CpuTemperature.Gauge!.Legend, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_monitoring_window_keeps_one_processor_block_and_shows_the_fans() => UiThread.Run(() =>
    {
        EngineHost.Current = DispatchProxy.Create<IMausEngine, FakeEngine>();
        using var workshop = new WorkshopViewModel((_, _) => true, new MemoryPreferencesStore());
        using var monitor = new MonitorViewModel(workshop);

        monitor.Show(Sample(Card("Carte", 10, 50)));
        Assert.StartsWith("Temps entre deux mesures\u00A0: ", monitor.Status, StringComparison.Ordinal);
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
