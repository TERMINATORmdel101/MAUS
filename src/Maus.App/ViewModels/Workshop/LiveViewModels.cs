using System.Collections.ObjectModel;
using System.Windows.Media;
using Maus.App.Controls;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Une tuile de mesure en direct : valeur, détail, mini-courbe et, si elle a un seuil, jauge de sécurité.</summary>
public sealed class MetricViewModel(string title, Brush stroke, double maximum = 100) : ObservableObject
{
    public override string ToString() => Title;

    private string _value = "—";
    private string _detail = string.Empty;
    private IReadOnlyList<double> _series = [];
    private GaugeInfo? _gauge;
    private bool _hasLongDetail;

    public string Title { get; } = title;

    public Brush Stroke { get; } = stroke;

    public double Maximum { get; } = maximum;

    public string Value
    {
        get => _value;
        private set => SetProperty(ref _value, value);
    }

    public string Detail
    {
        get => _detail;
        private set
        {
            if (SetProperty(ref _detail, value))
            {
                OnPropertyChanged(nameof(DetailSuffix));
            }
        }
    }

    /// <summary>Détail entre parenthèses après la valeur (« 4,70 GHz », « 1,250 V · 95 W »), vide s'il n'y en a pas.</summary>
    public string DetailSuffix => string.IsNullOrWhiteSpace(Detail) ? string.Empty : " (" + Detail + ")";

    public IReadOnlyList<double> Series
    {
        get => _series;
        private set => SetProperty(ref _series, value);
    }

    public GaugeInfo? Gauge
    {
        get => _gauge;
        private set
        {
            if (SetProperty(ref _gauge, value))
            {
                OnPropertyChanged(nameof(HasGauge));
            }
        }
    }

    public bool HasGauge => Gauge is not null;

    /// <summary>Le détail peut passer à la ligne sous la valeur : la place de trois lignes est gardée, même quand il est plus court.</summary>
    public bool HasLongDetail
    {
        get => _hasLongDetail;
        set => SetProperty(ref _hasLongDetail, value);
    }

    public void Update(string value, string detail, IReadOnlyList<double> series, GaugeInfo? gauge = null)
    {
        Value = value;
        Detail = detail;
        Series = series;
        Gauge = gauge;
    }
}

/// <summary>« En direct » : tuiles de mesure et alarmes, rafraîchies chaque seconde tant que l'onglet est affiché.</summary>
public sealed class LiveViewModel : ObservableObject
{
    private readonly SensorHistory _history = new(90);
    private double? _peakCpu;
    private Dictionary<string, double> _peakGpus = new(StringComparer.Ordinal);

    /// <summary>Température la plus haute depuis le dernier appel, puis remise à zéro.</summary>
    public double? TakePeakCpu()
    {
        var peak = _peakCpu;
        _peakCpu = null;
        return peak;
    }

    /// <summary>La même pour chaque carte graphique, d'après son nom (deux cartes du même nom partagent la plus haute).</summary>
    public IReadOnlyDictionary<string, double> TakePeakGpus()
    {
        var peaks = _peakGpus;
        _peakGpus = new(StringComparer.Ordinal);
        return peaks;
    }

    public LiveViewModel()
    {
        Cpu = new(T("Processeur"), Palette.Blue);
        CpuTemperature = new(T("Température du processeur"), Palette.Red, maximum: 0);
        Memory = new(T("Mémoire vive"), Palette.Green);
        Gpu = new(T("Carte graphique"), Palette.Red);
        GpuTemperature = new(T("Température de la carte graphique"), Palette.Gold, maximum: 0);
        Disk = new(T("Disque"), Palette.Gold);
        Network = new(T("Réseau"), Palette.Blue, maximum: 0);
        Metrics = [Cpu, CpuTemperature, Memory, Gpu, GpuTemperature, Disk, Network];
    }

    public MetricViewModel Cpu { get; }

    public MetricViewModel CpuTemperature { get; }

    /// <summary>Température maximale du processeur selon le catalogue des seuils (nom du modèle), si connue.</summary>
    public int? CpuMaxC { get; set; }

    /// <summary>En pleine charge, le processeur ralentit pour ne pas dépasser cette limite (Ryzen du catalogue des seuils).</summary>
    public bool CpuHeldAtLimit { get; set; }

    /// <summary>AMD le dit conçu pour monter jusqu'à cette limite en forte charge (Ryzen 7000 sans 3D V-Cache et certains Ryzen 5000, catalogue des seuils).</summary>
    public bool CpuHeldByDesign { get; set; }

    /// <summary>Pilote PawnIO et droits administrateur vus par le moteur ; <c>null</c> avant la première mesure.</summary>
    public Maus.Core.Engine.Broker.SensorState? Sensors { get; set; }

    /// <summary>Toutes les mesures du pilote PawnIO, prêtes à afficher (vide sans pilote).</summary>
    public ObservableCollection<ReadingRowViewModel> Readings { get; } = [];

    public bool HasReadings => Readings.Count > 0;

    public MetricViewModel Memory { get; }

    public MetricViewModel Gpu { get; }

    public MetricViewModel GpuTemperature { get; }

    public MetricViewModel Disk { get; }

    public MetricViewModel Network { get; }

    public IReadOnlyList<MetricViewModel> Metrics { get; }

    public ObservableCollection<string> Alarms { get; } = [];

    public IReadOnlyCollection<SensorSnapshot> Samples => _history.Samples;

    public string ThermalNote => _history.Latest switch
    {
        null => string.Empty,
        { CpuTemperatureC: not null } => T("Température, tension et puissance du processeur lues par le pilote PawnIO."),
        { ThermalZoneC: { } zone } when Sensors is { PawnIoInstalled: true } =>
            T("Zone thermique de la carte mère : {0:0} °C (indication approximative, ce n'est pas le capteur interne du processeur).", zone) + " " + InstalledNote,
        _ when Sensors is { PawnIoInstalled: true } => InstalledNote,
        { ThermalZoneC: { } c } => T("Zone thermique de la carte mère : {0:0} °C (indication approximative, ce n'est pas le capteur interne du processeur). "
            + "Installez le pilote PawnIO (ci-dessous) pour lire la vraie température du processeur.", c),
        _ => T("La température interne du processeur ne se lit qu'avec un pilote : MAUS ne l'affiche pas plutôt que de l'inventer. "
            + "Installez le pilote PawnIO (ci-dessous) pour la lire."),
    };

    /// <summary>Pilote installé, température non lue : ce qui manque vraiment.</summary>
    private string InstalledNote => Sensors is { EngineElevated: true }
        ? T("Le pilote PawnIO est installé, mais MAUS ne lit pas la température interne du processeur en ce moment.")
        : T("Le pilote PawnIO est installé : cliquez sur « Activer les capteurs avancés » (ci-dessous) pour lire la température interne du processeur.");

    /// <summary>La même raison en deux ou trois mots, à côté du tiret de la tuile.</summary>
    private string MissingCpuTemperature => Sensors switch
    {
        { PawnIoInstalled: true, EngineElevated: true } => T("température non lue"),
        { PawnIoInstalled: true } => T("droits administrateur requis"),
        _ => T("pilote PawnIO requis"),
    };

    public void Add(SensorSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        _history.Add(snapshot);
        _peakCpu = Math.Max(_peakCpu ?? double.MinValue, snapshot.CpuTemperatureC ?? double.MinValue) is var cpuPeak and > double.MinValue ? cpuPeak : null;
        foreach (var card in snapshot.Gpus)
        {
            if (card.TemperatureC is { } celsius && celsius > _peakGpus.GetValueOrDefault(card.Name, double.MinValue))
            {
                _peakGpus[card.Name] = celsius;
            }
        }

        Cpu.Update(Percent(snapshot.CpuPercent), snapshot.CpuMhz is { } mhz ? (mhz / 1000).ToString("0.00 ", Culture) + "GHz" : string.Empty, _history.Series(s => s.CpuPercent));
        var cpuMax = ThermalRules.CpuLimit(snapshot.CpuTjMaxC, CpuMaxC);
        var details = new List<string>();
        if (snapshot.CpuVoltage is { } volts)
        {
            details.Add(volts.ToString("0.000 ", Culture) + "V");
        }

        if (snapshot.CpuPowerWatts is { } watts)
        {
            details.Add(watts.ToString("0 ", Culture) + "W");
        }

        CpuTemperature.Update(
            snapshot.CpuTemperatureC is { } cpuC ? $"{cpuC:0} °C" : "—",
            snapshot.CpuTemperatureC is null ? MissingCpuTemperature : string.Join(" · ", details),
            _history.Series(s => s.CpuTemperatureC),
            snapshot.CpuTemperatureC is { } cpuValue && cpuMax is { } limit
                ? new GaugeInfo(T("Température"), 20, limit + 10, limit - 10, limit, cpuValue, T("limite du fabricant : {0} °C", limit) + " · " + Ui.GaugeOrangeZone(limit - 10))
                : null);
        Memory.Update(snapshot.MemoryUsedBytes is { } used ? Gb(used) : "—", snapshot.MemoryTotalBytes is { } total ? "/ " + Gb(total) : string.Empty, _history.Series(s => s.MemoryPercent));

        var gpu = snapshot.MainGpu();
        Gpu.Update(gpu is null ? "—" : Percent(gpu.UtilizationPercent), gpu is null ? T("aucune carte lisible") : Watts(gpu) + gpu.Name, _history.Series(s => s.Gpus.Select(g => g.UtilizationPercent).Max()));
        var temperature = gpu?.TemperatureC;
        // Plusieurs cartes : la température dit de laquelle elle vient, et la courbe suit la même. Le ventilateur d'abord : le nom
        // est déjà dans la tuile voisine.
        var gpuDetails = new List<string>();
        if (gpu?.FanRpm is { } rpm)
        {
            gpuDetails.Add(T("ventilateur {0}", rpm + "\u00A0" + T("tr/min")));
        }

        if (snapshot.Gpus.Count > 1 && gpu is not null)
        {
            gpuDetails.Add(gpu.Name);
        }

        GpuTemperature.Update(
            temperature is { } t ? $"{t:0} °C" : "—",
            string.Join(" · ", gpuDetails),
            _history.Series(s => s.MainGpu()?.TemperatureC),
            temperature is { } value && gpu?.SlowdownTemperatureC is { } slow
                ? new GaugeInfo(T("Température"), 20, slow + 10, slow - 10, slow, value, T("ralentit à {0} °C", slow) + " · " + Ui.GaugeOrangeZone(slow - 10))
                : null);
        // Plusieurs disques : la charge est celle du plus occupé, nommé à la fin ; les débits restent ceux de tous les disques.
        var busiest = snapshot.Disks.Count > 1 ? " · " + T("le plus occupé : {0}", snapshot.Disks.MaxBy(d => d.ActivePercent)!.Label()) : string.Empty;
        Disk.HasLongDetail = snapshot.Disks.Count > 1;
        Disk.Update(Percent(snapshot.DiskActivePercent), T("lecture {0} · écriture {1}", Rate(snapshot.DiskReadBytesPerSecond), Rate(snapshot.DiskWriteBytesPerSecond)) + busiest, _history.Series(s => s.DiskActivePercent));
        Network.Update(Rate(snapshot.NetworkBytesPerSecond), string.Empty, _history.Series(s => s.NetworkBytesPerSecond));

        ShowReadings(snapshot.Readings);
        // Affichage seulement : l'arrêt automatique des tests passe par le chien de garde (ThermalWatchdog), d'après des
        // mesures fraîches.
        var alarms = SensorAlarms.Check(snapshot, CpuMaxC);
        Alarms.Clear();
        foreach (var alarm in alarms)
        {
            Alarms.Add(alarm.Message);
        }

        HasSensorAlarms = alarms.Count > 0;
        OnPropertyChanged(nameof(HasSensorAlarms));
        OnPropertyChanged(nameof(ThermalNote));
    }

    /// <summary>Mesure ratée : les valeurs affichées ne sont plus actuelles, elles s'effacent. Les courbes gardent les mesures passées.</summary>
    public void ClearValues()
    {
        foreach (var metric in Metrics)
        {
            metric.Update("—", string.Empty, metric.Series);
        }

        Readings.Clear();
        OnPropertyChanged(nameof(HasReadings));

        // Plus aucune valeur à juger : la note sur les marges d'une alarme passée ne reste pas à côté du message d'échec.
        HasSensorAlarms = false;
        OnPropertyChanged(nameof(HasSensorAlarms));
    }

    /// <summary>Les mêmes capteurs que la fois précédente : seules les valeurs changent, sans recréer les lignes du tableau.</summary>
    private void ShowReadings(IReadOnlyList<HardwareReading> readings)
    {
        var sorted = readings.OrderBy(r => r.Group).ThenBy(r => r.Hardware, StringComparer.Ordinal).ThenBy(r => r.Kind).ToList();
        if (sorted.Count == Readings.Count && Enumerable.Range(0, sorted.Count).All(i => Readings[i].IsFor(sorted[i])))
        {
            for (var i = 0; i < sorted.Count; i++)
            {
                Readings[i].Update(sorted[i]);
            }

            return;
        }

        Readings.Clear();
        foreach (var reading in sorted)
        {
            Readings.Add(new ReadingRowViewModel(reading));
        }

        OnPropertyChanged(nameof(HasReadings));
    }

    /// <summary>Au moins une alarme vient d'un seuil (et non d'une erreur de mesure) : la note sur les marges s'affiche.</summary>
    public bool HasSensorAlarms { get; private set; }

    private static string Percent(double? value) => value is { } v ? T("{0} %", v.ToString("0", Culture)) : "—";

    private static string Gb(long bytes) => (bytes / 1073741824.0).ToString("0.0 ", Culture) + T("Go");

    private static string Watts(GpuSensor gpu) => gpu.PowerWatts is { } w ? w.ToString("0 W · ", Culture) : string.Empty;

    private static string Rate(double? bytesPerSecond) => bytesPerSecond switch
    {
        null => "—",
        >= 1_048_576 => T("{0:0.0} Mo/s", bytesPerSecond / 1_048_576),
        _ => T("{0:0} Ko/s", bytesPerSecond / 1024),
    };
}

/// <summary>Une ligne du tableau des capteurs PawnIO : composant, capteur, valeur avec son unité.</summary>
public sealed class ReadingRowViewModel(HardwareReading reading) : ObservableObject
{
    public override string ToString() => Name;

    private readonly ReadingKind _kind = reading.Kind;

    private string _value = Format(reading);

    public string Hardware { get; } = reading.Hardware;

    public string Name { get; } = reading.Name;

    public string Value
    {
        get => _value;
        private set => SetProperty(ref _value, value);
    }

    internal bool IsFor(HardwareReading other) => other.Kind == _kind && other.Hardware == Hardware && other.Name == Name;

    internal void Update(HardwareReading other) => Value = Format(other);

    private static string Format(HardwareReading reading) => reading.Kind switch
    {
        ReadingKind.Temperature => reading.Value.ToString("0.0 ", Culture) + "°C",
        ReadingKind.Voltage => reading.Value.ToString("0.000 ", Culture) + "V",
        ReadingKind.Power => reading.Value.ToString("0.0 ", Culture) + "W",
        ReadingKind.Fan => reading.Value.ToString("0 ", Culture) + T("tr/min"),
        ReadingKind.Clock => reading.Value.ToString("0 ", Culture) + "MHz",
        ReadingKind.Load => T("{0} %", reading.Value.ToString("0", Culture)),
        ReadingKind.Current => reading.Value.ToString("0.00 ", Culture) + "A",
        _ => reading.Value.ToString("0.##", Culture),
    };
}
