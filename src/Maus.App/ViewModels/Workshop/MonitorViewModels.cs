using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Maus.App.Controls;
using Maus.Core.Diagnostics;
using Maus.Core.Platform;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Une mesure de la fenêtre de surveillance : actuelle, minimale, maximale.</summary>
public sealed class MonitorRowViewModel(string name, MonitorKind kind) : ObservableObject
{
    public override string ToString() => Name;

    private string _value = "—";
    private string _min = "—";
    private string _max = "—";

    public string Name { get; } = name;

    /// <summary>Plus aucune mesure : la valeur actuelle s'efface, le minimum et le maximum restent.</summary>
    public void Clear() => SetProperty(ref _value, "—", nameof(Value));

    /// <summary>Remise à zéro : le minimum, le maximum et la courbe repartent de la prochaine mesure.</summary>
    public void ResetExtremes()
    {
        Min = "—";
        Max = "—";
        History = [];
        OnPropertyChanged(nameof(History));
    }

    public MonitorKind Kind { get; } = kind;

    /// <summary>Infobulle du nom : le nom entier (coupé s'il est long), et ce que veut dire un ventilateur à 0.</summary>
    public string Tip { get; } = kind == MonitorKind.Fan ? name + Environment.NewLine + T("0 tr/min : ventilateur arrêté, ou rien de branché sur cette prise. « — » : aucune vitesse donnée.") : name;

    public string Value
    {
        get => _value;
        private set => SetProperty(ref _value, value);
    }

    public string Min
    {
        get => _min;
        private set => SetProperty(ref _min, value);
    }

    public string Max
    {
        get => _max;
        private set => SetProperty(ref _max, value);
    }

    /// <summary>Dernières valeurs, pour la mini-courbe (une minute environ à une mesure par seconde).</summary>
    public double[] History { get; private set; } = [];

    /// <summary>Haut de la mini-courbe : 100 pour un pourcentage, échelle automatique (0) pour des MHz, des watts, des °C ou des tr/min.</summary>
    public double CurveMaximum => Kind == MonitorKind.Load ? 100 : 0;

    internal void Show(MonitorRow row)
    {
        Value = Format(row.Value);
        Min = Format(row.Min);
        Max = Format(row.Max);
        // Sans LINQ : relu à chaque mesure pour chaque ligne.
        var kept = Math.Min(History.Length, 59);
        var history = new double[kept + 1];
        Array.Copy(History, History.Length - kept, history, 0, kept);
        history[kept] = row.Value;
        History = history;
        OnPropertyChanged(nameof(History));
    }

    private string Format(double value) => Kind switch
    {
        MonitorKind.Temperature => value.ToString("0", CultureInfo.CurrentCulture) + " °C",
        MonitorKind.Power => value.ToString(value < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " W",
        MonitorKind.Clock => value.ToString("0", CultureInfo.CurrentCulture) + " MHz",
        MonitorKind.Load => T("{0} %", value.ToString("0", CultureInfo.CurrentCulture)),
        MonitorKind.Fan => value.ToString("0", CultureInfo.CurrentCulture) + " " + T("tr/min"),
        _ => value.ToString("0.##", CultureInfo.CurrentCulture),
    };
}

/// <summary>Un composant (processeur, carte graphique, mémoire, carte mère) et ses mesures.</summary>
public sealed class MonitorGroupViewModel(string key, string component) : ObservableObject
{
    private string _component = component;

    public override string ToString() => Component;

    /// <summary>Clé du composant (<see cref="MonitorRow.Key"/>) : elle ne change pas quand son nom arrive.</summary>
    public string Key { get; } = key;

    /// <summary>Nom affiché : « Processeur », puis le modèle dès que le pilote l'a donné.</summary>
    public string Component
    {
        get => _component;
        internal set => SetProperty(ref _component, value);
    }

    public ObservableCollection<MonitorRowViewModel> Rows { get; } = [];
}

/// <summary>Un événement relevé : heure, source, identifiant, message.</summary>
public sealed class WatchedEventViewModel(WatchedEvent e)
{
    public override string ToString() => Message;

    public string Time { get; } = e.Time.ToString("T", CultureInfo.CurrentCulture);

    public string Source { get; } = $"{e.Provider} ({e.Id})";

    public string Message { get; } = FirstLine(e.Message) ?? T("Message illisible (journal {0}).", e.Log);

    public Brush Accent { get; } = e.Hardware ? Palette.Red : Palette.Gold;

    private static string? FirstLine(string? message) =>
        message?.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
}

/// <summary>
/// Fenêtre de surveillance, façon HWMonitor simplifié : relit les mesures de l'atelier (aucune mesure en double), garde les
/// extrêmes, et relève toutes les 5 secondes les erreurs matérielles (WHEA, dont PCI Express) et de Windows depuis son ouverture.
/// </summary>
public sealed partial class MonitorViewModel : ObservableObject, IDisposable
{
    private bool _disposed;

    private static readonly TimeSpan ErrorPeriod = TimeSpan.FromSeconds(5);

    private readonly WorkshopViewModel _workshop;
    private readonly MonitorTracker _tracker = new();
    private readonly IEventLogReader _logs;
    private readonly DispatcherTimer _errorTimer = new() { Interval = ErrorPeriod };
    private readonly Dictionary<(string Key, string Name, MonitorKind Kind), MonitorRowViewModel> _rows = [];
    private DateTime _since = DateTime.Now;
    private ErrorWatchTail _tail;
    private bool _readingErrors;
    private string _hardwareErrors = "—";
    private string _hardwareDetail = string.Empty;

    // Pas encore lu : le gris de l'indéterminé, pas la couleur du texte.
    private Brush _hardwareBrush = Controls.Palette.Grey;
    private string _windowsErrors = "—";
    private Brush _windowsBrush = Controls.Palette.Grey;
    private string _status = string.Empty;
    private string _errorsStatus = string.Empty;

    private MonitorRecording? _recording;
    private MonitorRecording? _lastRecording;
    private bool _autoRecording;
    private string _recordingStatus = T("Le relevé garde toutes les mesures jusqu'à son arrêt, puis donne un bilan. Il démarre tout seul pendant un test de stabilité.");
    private string _recordingSummary = string.Empty;

    /// <param name="logs">Journaux de Windows ; remplaçables pour les tests.</param>
    public MonitorViewModel(WorkshopViewModel workshop, IEventLogReader? logs = null)
    {
        _workshop = workshop;
        _logs = logs ?? new WindowsEventLogReader();
        _tail = new ErrorWatchTail(_logs, _since);
        _workshop.Sampled += OnSampled;
        _workshop.SampleFailed += OnSampleFailed;
        _workshop.PropertyChanged += OnWorkshopChanged;
        StartRecordingCommand = new AsyncCommand(() =>
        {
            StartRecording(automatic: false);
        });
        StopRecordingCommand = new AsyncCommand(StopRecordingAsync);
        ExportRecordingCommand = new AsyncCommand(ExportRecordingAsync);
        _errorTimer.Tick += async (_, _) => await ReadErrorsAsync();
        _fpsTimer.Tick += async (_, _) => await RefreshFpsAsync();
        _overlaySave.Tick += (_, _) => SaveOverlay();
        ResetCommand = new AsyncCommand(() =>
        {
            ResetExtremes();
            _since = DateTime.Now;
            _tail = new ErrorWatchTail(_logs, _since);
            Events.Clear();
            OnPropertyChanged(nameof(HasEvents));
            OnPropertyChanged(nameof(Since));
            return ReadErrorsAsync();
        });
        UpdateStatus();
    }

    public ObservableCollection<MonitorGroupViewModel> Groups { get; } = [];

    public ObservableCollection<WatchedEventViewModel> Events { get; } = [];

    public ICommand ResetCommand { get; }

    public string Since => T("Depuis {0:T}", _since);

    public string HardwareErrors
    {
        get => _hardwareErrors;
        private set => SetProperty(ref _hardwareErrors, value);
    }

    public string HardwareDetail
    {
        get => _hardwareDetail;
        private set => SetProperty(ref _hardwareDetail, value);
    }

    public Brush HardwareBrush
    {
        get => _hardwareBrush;
        private set => SetProperty(ref _hardwareBrush, value);
    }

    public string WindowsErrors
    {
        get => _windowsErrors;
        private set => SetProperty(ref _windowsErrors, value);
    }

    public Brush WindowsBrush
    {
        get => _windowsBrush;
        private set => SetProperty(ref _windowsBrush, value);
    }

    public bool HasEvents => Events.Count > 0;

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public string ErrorsStatus
    {
        get => _errorsStatus;
        private set => SetProperty(ref _errorsStatus, value);
    }

    /// <summary>Démarre la surveillance (fenêtre affichée).</summary>
    public async Task StartAsync()
    {
        _workshop.IsMonitorOpen = true;
        _errorTimer.Start();

        // Fenêtre ouverte pendant un test : le relevé part maintenant, sans attendre le test suivant.
        if (_workshop.IsTestRunning && _recording is null)
        {
            StartRecording(automatic: true);
        }

        await ReadErrorsAsync();
    }

    public void Dispose()
    {
        _disposed = true;
        StopFpsWithoutWaiting();
        _errorTimer.Stop();
        _workshop.Sampled -= OnSampled;
        _workshop.SampleFailed -= OnSampleFailed;
        _workshop.PropertyChanged -= OnWorkshopChanged;
        _workshop.IsMonitorOpen = false;
    }

    public ICommand StartRecordingCommand { get; }

    public ICommand StopRecordingCommand { get; }

    public ICommand ExportRecordingCommand { get; }

    public bool IsRecording => _recording is not null;

    public bool IsNotRecording => _recording is null;

    /// <summary>
    /// Un relevé lancé à la main est en cours : fermer la fenêtre le perdrait, elle demande d'abord. Celui qui démarre tout seul
    /// avec un test de stabilité ne vaut pas une question.
    /// </summary>
    internal bool IsRecordingByHand => _recording is not null && !_autoRecording;

    /// <summary>Bilans en préparation : un relevé peut commencer et finir pendant que celui d'avant lit encore les journaux.</summary>
    private int _finishing;

    /// <summary>Relevé arrêté, à la main ou avec son test, mais son bilan n'est pas encore à l'écran.</summary>
    internal bool IsFinishingRecording => _finishing > 0;

    public string RecordingStatus
    {
        get => _recordingStatus;
        private set => SetProperty(ref _recordingStatus, value);
    }

    public string RecordingSummary
    {
        get => _recordingSummary;
        private set
        {
            if (SetProperty(ref _recordingSummary, value))
            {
                OnPropertyChanged(nameof(HasRecordingSummary));
            }
        }
    }

    public bool HasRecordingSummary => RecordingSummary.Length > 0;

    /// <summary>
    /// Un test de stabilité démarre ou s'arrête dans l'atelier : le relevé suit, s'il n'a pas été lancé à la main. Un seul relevé pour
    /// tout le bilan complet ou tout le test long.
    /// </summary>
    private void OnWorkshopChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(WorkshopViewModel.IsTestRunning))
        {
            return;
        }

        if (_workshop.IsTestRunning && _recording is null)
        {
            StartRecording(automatic: true);
        }
        else if (!_workshop.IsTestRunning && _autoRecording)
        {
            StopRecordingAsync().Forget("surveillance : fin du relevé", ex => RecordingStatus = T("Le bilan du relevé n'a pas pu être établi : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
        }
    }

    private void StartRecording(bool automatic)
    {
        _recording = new MonitorRecording(DateTimeOffset.Now);
        _autoRecording = automatic;
        RecordingSummary = string.Empty;
        RecordingStatus = automatic ? T("Relevé lancé avec le test de stabilité…") : T("Relevé en cours…");
        OnPropertyChanged(nameof(IsRecording));
        OnPropertyChanged(nameof(IsNotRecording));
    }

    private async Task StopRecordingAsync()
    {
        if (_recording is not { } recording)
        {
            return;
        }

        _recording = null;
        _autoRecording = false;
        _lastRecording = recording;
        _finishing++;
        try
        {
            OnPropertyChanged(nameof(IsRecording));
            OnPropertyChanged(nameof(IsNotRecording));
            await ShowSummaryAsync(recording);
        }
        finally
        {
            _finishing--;
        }
    }

    private async Task ShowSummaryAsync(MonitorRecording recording)
    {
        var errors = await Task.Run(new ErrorWatchTail(_logs, recording.Start.LocalDateTime).Poll);
        var summary = await Task.Run(() => recording.Summary(errors.Hardware, errors.PciExpress, errors.Windows, errors.Incomplete, errors.Memory));
        if (!ReferenceEquals(_lastRecording, recording) || _recording is not null)
        {
            return; // Un autre relevé a commencé pendant la lecture : l'écran parle de lui.
        }

        RecordingSummary = summary;
        RecordingStatus = T("Relevé terminé à {0:T}.", DateTime.Now);
    }

    private async Task ExportRecordingAsync()
    {
        if (_lastRecording is not { } recording)
        {
            return;
        }

        // Format régional de Windows (séparateur, virgule décimale), pas celui de la langue de MAUS : c'est lui qu'Excel attend.
        await CsvExport.SaveAsync(
            T("releve-surveillance-{0:yyyy-MM-dd-HHmm}", recording.Start.LocalDateTime) + ".csv",
            () => recording.ToCsv(RegionalCulture),
            path => RecordingStatus = T("Relevé exporté : {0}", path),
            ex => RecordingStatus = T("L'export a échoué : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
    }

    private void OnSampled(object? sender, SensorSnapshot snapshot) => Show(snapshot);

    /// <summary>Oublie les extrêmes de toutes les lignes, même de celles qui n'ont plus de mesure.</summary>
    internal void ResetExtremes()
    {
        _tracker.Reset();
        foreach (var row in _rows.Values)
        {
            row.ResetExtremes();
        }
    }

    internal void Show(SensorSnapshot snapshot)
    {
        var rows = _tracker.Update(snapshot);
        if (_recording is { } recording)
        {
            recording.Add(snapshot.At, rows);
            RecordingStatus = T("Relevé en cours : {0:hh\\:mm\\:ss}, {1} mesures.", recording.Elapsed, recording.Count);
        }

        // Un capteur disparu ne garde pas sa dernière valeur : « jamais une température figée présentée comme actuelle ».
        var seen = rows.Select(r => (r.Key, r.Name, r.Kind)).ToHashSet();
        foreach (var (known, stale) in _rows)
        {
            if (!seen.Contains(known))
            {
                stale.Clear();
            }
        }

        foreach (var row in rows)
        {
            var group = Groups.FirstOrDefault(g => g.Key == row.Key);
            if (group is null)
            {
                group = new MonitorGroupViewModel(row.Key, row.Component);
                Groups.Add(group);
            }

            group.Component = row.Component;
            var key = (row.Key, row.Name, row.Kind);
            if (!_rows.TryGetValue(key, out var model))
            {
                model = new MonitorRowViewModel(row.Name, row.Kind);
                _rows[key] = model;

                // Comme HWMonitor : températures, puis consommations, fréquences, charges et ventilateurs.
                var index = group.Rows.TakeWhile(r => r.Kind <= model.Kind).Count();
                group.Rows.Insert(index, model);
            }

            model.Show(row);
        }

        UpdateStatus(snapshot);
    }

    /// <summary>Mesure ratée : les valeurs actuelles s'effacent (elles ne le sont plus), et la ligne d'état dit pourquoi.</summary>
    private void OnSampleFailed(object? sender, string error)
    {
        foreach (var row in _rows.Values)
        {
            row.Clear();
        }

        Status = T("Une mesure en direct a échoué : {0}. MAUS réessaie à chaque mesure.", error);
    }

    private void UpdateStatus(SensorSnapshot? snapshot = null)
    {
        var interval = _workshop.RefreshInterval.TotalSeconds.ToString("0.#", CultureInfo.CurrentCulture);
        Status = Maus.Core.Reporting.ShownText.For(snapshot is { Readings.Count: 0 }
            ? T("Temps entre deux mesures : {0} s. Sans le pilote PawnIO (ou sans les droits administrateur), la température et la consommation du processeur ne sont pas lisibles.", interval)
            : T("Temps entre deux mesures : {0} s (réglable dans les paramètres).", interval))!;
    }

    private async Task ReadErrorsAsync()
    {
        if (_readingErrors)
        {
            return;
        }

        _readingErrors = true;
        try
        {
            var tail = _tail;
            var result = await Task.Run(tail.Poll);
            if (!ReferenceEquals(tail, _tail))
            {
                return; // Remise à zéro pendant la lecture : la prochaine lecture repart du nouveau début.
            }

            HardwareErrors = result.Hardware.ToString(CultureInfo.CurrentCulture);
            HardwareDetail = T("dont PCI Express : {0}", result.PciExpress);
            HardwareBrush = result.Hardware > 0 ? Appearance.Pastel.Ink(Appearance.Tone.Rose) : Appearance.Pastel.Ink(Appearance.Tone.Mint);
            WindowsErrors = result.Windows.ToString(CultureInfo.CurrentCulture);
            WindowsBrush = result.Windows > 0 ? Appearance.Pastel.Ink(Appearance.Tone.Sand) : Appearance.Pastel.Ink(Appearance.Tone.Mint);
            ErrorsStatus = result.Incomplete ? T("Un journal de Windows n'a pas pu être lu : les compteurs peuvent être incomplets.") : string.Empty;

            AddNewEvents(result.Events);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorsStatus = T("Lecture des journaux impossible : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
        }
        finally
        {
            _readingErrors = false;
        }
    }

    /// <summary>Seuls les nouveaux événements entrent en tête de liste : les lignes déjà affichées ne sont ni détruites ni recréées.</summary>
    private void AddNewEvents(IReadOnlyList<WatchedEvent> added)
    {
        if (added.Count == 0)
        {
            return;
        }

        for (var i = Math.Min(added.Count, ErrorWatch.MaxEvents) - 1; i >= 0; i--)
        {
            Events.Insert(0, new WatchedEventViewModel(added[i]));
        }

        while (Events.Count > ErrorWatch.MaxEvents)
        {
            Events.RemoveAt(Events.Count - 1);
        }

        OnPropertyChanged(nameof(HasEvents));
    }
}
