using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using Maus.Core.Diagnostics;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using Maus.Core.Simple;
using Maus.Core.Workshop;
using Maus.Core.Workshop.Memory;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>
/// Atelier matériel, en trois entrées (0.8.6) : « Mon PC » (fiche, stockage, mémoire, pilotes), « En direct » (capteurs,
/// processus), « Tests ». Les mesures ne tournent que lorsque l'atelier est affiché dans une fenêtre qui n'est pas réduite (ou qu'un
/// test, un diagnostic, un relevé ou la fenêtre de surveillance en a besoin), pour ne rien consommer le reste du temps.
/// </summary>
public sealed partial class WorkshopViewModel : ObservableObject, IDisposable
{
    public const int SectionPc = 0;
    public const int SectionLive = 1;
    public const int SectionProcesses = 2;
    public const int SectionTests = 3;
    public const int SectionStorage = 4;

    public const int GroupPc = 0;
    public const int GroupLive = 1;
    public const int GroupTests = 2;

    private readonly Func<string, string, bool> _confirm;
    private readonly IPreferencesStore _preferences;
    private readonly DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Arrêt automatique des tests, d'après des mesures fraîches (jamais une alarme figée).</summary>
    private readonly ThermalWatchdog _watchdog = new();
    private readonly DispatcherTimer _processTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly ProcessCatalog _catalog = ProcessCatalog.Default;
    private ISensorSource? _sensors;
    private ProcessMonitor? _processes;

    private bool _isActive;
    private bool _monitorOpen;
    private bool _stopped;
    private int _section;

    /// <summary>Dernière section ouverte dans chaque entrée : y revenir ne ramène pas à la première.</summary>
    private readonly int[] _lastInGroup = [SectionPc, SectionLive, SectionTests];
    private bool _inventoryLoaded;
    private MachineDetails? _details;
    private bool _sampling;
    private bool _processSampling;
    private string _inventoryStatus = T("Ouvrez « Mon PC » pour lire la fiche d'identité de votre matériel.");
    private ProcessRowViewModel? _selectedProcess;
    private string _filter = string.Empty;
    private IReadOnlyList<ProcessSample> _lastProcesses = [];
    private TestOption<SearchEngine> _searchEngine;
    private bool _isDiagnosing;
    private string _diagnosisStatus = string.Empty;
    private string _lastRestartText = string.Empty;
    private Action? _stopTest;
    private bool _isTesting;
    private double _cpuProgress;
    private string _cpuStatus = string.Empty;
    private double _ramProgress;
    private string _ramStatus = string.Empty;
    private readonly IGpuMemoryProvider _gpuProvider = new D3D11GpuMemoryProvider();

    /// <summary>Mémoire des cartes graphiques ; remplaçable pour les tests.</summary>
    internal IGpuMemoryProvider GpuProvider
    {
        get => _gpuProvider;
        init => _gpuProvider = value;
    }

    private readonly ICoreTopology _topology = new WindowsCoreTopology();
    private double _coreProgress;
    private string _coreStatus = string.Empty;
    private string? _crashNotice;
    private bool _gpuAdaptersLoaded;

    /// <summary><see cref="VramStatus"/> est la fin d'un test, faite ici ou reprise après un changement de langue : lire la liste des cartes ne l'efface pas.</summary>
    private bool _vramTested;

    /// <summary>Pourquoi la dernière lecture n'a donné aucune carte à tester ; vide si elle en a donné une.</summary>
    private string _noCardReason = string.Empty;

    private Task? _gpuAdaptersReading;

    /// <summary>Lecture réussie, et aucune carte à mémoire dédiée : le test de la mémoire vidéo est sans objet sur ce PC.</summary>
    private bool _noDedicatedGpu;
    private TestOption<GpuAdapterInfo>? _vramAdapter;
    private double _vramProgress;
    private string _vramStatus = string.Empty;

    public WorkshopViewModel(Func<string, string, bool> confirm, IPreferencesStore preferences)
    {
        _confirm = confirm;
        _preferences = preferences;
        _liveTimer.Interval = Appearance.AppearanceManager.Current.RefreshInterval;
        Appearance.AppearanceManager.Changed += OnAppearanceChanged;
        _liveTimer.Tick += async (_, _) =>
        {
            // À chaque battement, même si les mesures échouent ou tardent : un relevé s'arrête à la durée choisie.
            FinishSessionOnTime();
            await SampleLiveAsync();
        };
        _processTimer.Tick += async (_, _) => await SampleProcessesAsync();
        SearchEngines =
        [
            new("DuckDuckGo", SearchEngine.DuckDuckGo),
            new("Qwant", SearchEngine.Qwant),
            new("Ecosia", SearchEngine.Ecosia),
            new("Google", SearchEngine.Google),
            new("Bing", SearchEngine.Bing),
        ];
        var saved = _preferences.Load();
        _searchEngine = SearchEngines.FirstOrDefault(e => e.Value == saved.SearchEngine) ?? SearchEngines[0];
        CpuDurations =
        [
            new(T("1 minute (rapide)"), TimeSpan.FromMinutes(1)),
            new(T("5 minutes (recommandé)"), TimeSpan.FromMinutes(5)),
            new(T("15 minutes (approfondi)"), TimeSpan.FromMinutes(15)),
        ];
        _cpuDuration = CpuDurations[1];
        RamSizes =
        [
            new(T("Maximum : toute la mémoire libre (recommandé)"), 0L),
            new(T("La moitié de la mémoire libre (plus rapide)"), -1L),
            new(T("4 Go"), 4L << 30),
            new(T("8 Go"), 8L << 30),
            new(T("16 Go"), 16L << 30),
        ];
        _ramSize = RamSizes[0];
        RamDurations =
        [
            new(T("Un seul passage (rapide)"), TimeSpan.Zero),
            new(T("1 heure"), TimeSpan.FromHours(1)),
            new(T("4 heures"), TimeSpan.FromHours(4)),
            new(T("8 heures"), TimeSpan.FromHours(8)),
        ];
        _ramDuration = RamDurations[0];
        VramSizes =
        [
            new(T("Maximum : toute la mémoire libre de la carte (recommandé)"), 0L),
            new(T("60 % de la mémoire de la carte (plus rapide)"), -1L),
            new(T("1 Go"), 1L << 30),
            new(T("2 Go"), 2L << 30),
            new(T("4 Go"), 4L << 30),
        ];
        _vramSize = VramSizes[0];
        CoreDurations =
        [
            new(T("5 minutes (aperçu)"), TimeSpan.FromMinutes(5)),
            new(T("20 minutes (recommandé)"), TimeSpan.FromMinutes(20)),
            new(T("1 heure (approfondi)"), TimeSpan.FromHours(1)),
            new(T("4 heures (idéal pour une nuit)"), TimeSpan.FromHours(4)),
        ];
        _coreDuration = CoreDurations[1];

        var trace = Checkpoint.Load();
        var restarted = trace?.RestartedSince(SessionUser.LastBoot(), SessionUser.OpenedAt(), Environment.TickCount64);
        _crashNotice = DescribeCrash(trace, restarted);
        CrashTitle = CrashTitleOf(restarted);
        PropertyChanged += OnTestValueChanged;
        EngineHost.ElevationChanged += OnElevationChanged;

        SearchProcessCommand = new AsyncCommand(() => { if (SelectedProcess is { } p) { OpenSearch(WebSearch.ForProcess(p.Name)); } });
        ShowProcessCommand = new AsyncCommand(() => { if (SelectedProcess?.Sample.Path is { } path) { ShellLauncher.ShowInFolder(path); } });
        TerminateCommand = new AsyncCommand(TerminateAsync);
        DiagnoseCommand = new AsyncCommand(DiagnoseAsync);
        StartCpuTestCommand = new AsyncCommand(RunCpuTestAsync);
        StartRamTestCommand = new AsyncCommand(RunRamTestAsync);
        StartVramTestCommand = new AsyncCommand(RunVramTestAsync);
        StartCoreTestCommand = new AsyncCommand(RunCoreTestAsync);
        ScanCommand = new AsyncCommand(ScanAsync);
        UpCommand = new AsyncCommand(GoUp);
        OpenCurrentFolderCommand = new AsyncCommand(() =>
        {
            if (_current is { } node)
            {
                ShellLauncher.OpenFolder(node.Path);
            }
            else if (!IsScanning)
            {
                ScanStatus = T("Aucun dossier à ouvrir pour l'instant : lancez d'abord une analyse.");
            }
        });
        StorageSettingsCommand = new AsyncCommand(() => ShellLauncher.OpenSettings("ms-settings:storagesense"));
        StopScanCommand = new AsyncCommand(() => _stopScan?.Invoke());
        StartDiskTestCommand = new AsyncCommand(RunDiskTestAsync);
        DiskSizes =
        [
            new(T("1 Go (rapide)"), 1L << 30),
            new(T("4 Go (plus fiable)"), 4L << 30),
        ];
        _diskSize = DiskSizes[0];
        DismissCrashCommand = new AsyncCommand(() =>
        {
            // Pendant un test, la trace est celle du test en cours : elle sert encore.
            if (!TestOrBenchmark)
            {
                Checkpoint.Clear();
            }

            CrashNotice = null;
        });
        StopTestCommand = new AsyncCommand(() =>
        {
            _seriesStopped = true;
            _stopTest?.Invoke();
        });
    }

    public LiveViewModel Live { get; } = new();

    public ObservableCollection<ComponentCardViewModel> Components { get; } = [];

    /// <summary>
    /// Copie toute la fiche « Mon PC » en texte (pour un forum ou un signalement), après avoir masqué le nom
    /// d'utilisateur, le nom du PC et les adresses e-mail. MAUS n'envoie rien : l'utilisateur colle où il veut.
    /// </summary>
    public ICommand CopyInventoryCommand => _copyInventory ??= new AsyncCommand(() =>
    {
        if (Components.Count == 0)
        {
            if (!IsReadingInventory)
            {
                InventoryStatus = T("Rien à copier pour l'instant : la fiche n'a pas été lue.");
            }

            return;
        }

        var text = T("Fiche du PC relevée par MAUS {0} le {1}", Maus.Core.AppVersion.Display, DateTime.Now.ToString("g", Culture)) +
            Environment.NewLine + Environment.NewLine + ComponentCardViewModel.ToText(Components);
        InventoryStatus = ClipboardText.TryCopy(text)
            ? T("Fiche copiée (nom d'utilisateur, nom du PC et e-mails masqués) : collez-la avec Ctrl+V.")
            : ClipboardText.Busy;
    });

    private ICommand? _copyInventory;

    public ProcessListState ProcessList { get; } = new();

    public string InventoryStatus
    {
        get => _inventoryStatus;
        private set => SetProperty(ref _inventoryStatus, value);
    }

    /// <summary>La fiche « Mon PC » est en cours de lecture (barre de progression animée).</summary>
    public bool IsReadingInventory
    {
        get => _isReadingInventory;
        private set
        {
            if (SetProperty(ref _isReadingInventory, value))
            {
                OnPropertyChanged(nameof(IsNotReadingInventory));
            }
        }
    }

    private bool _isReadingInventory;

    /// <summary>L'atelier est affiché (onglet de la fenêtre principale).</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (SetProperty(ref _isActive, value))
            {
                _drivesStale = true;
                RefreshActivity();
            }
        }
    }

    private bool _windowMinimized;

    /// <summary>
    /// La fenêtre de MAUS est réduite (posé par elle) : les pages « En direct » et « Processus » ne mesurent plus. Un test, un
    /// diagnostic, un relevé et la fenêtre de surveillance gardent leurs mesures : l'arrêt de sécurité d'un test en dépend.
    /// </summary>
    public bool IsWindowMinimized
    {
        get => _windowMinimized;
        set
        {
            if (SetProperty(ref _windowMinimized, value))
            {
                // Les minuteries seulement : une fiche ou une liste qui a échoué se relit en revenant sur sa page, pas ici.
                RefreshTimersAsync().Forget("atelier : actualisation", ShowActivityError);
            }
        }
    }

    /// <summary>Quelqu'un peut voir l'atelier. Toujours relu, jamais gardé pendant une attente : la page a pu changer entre-temps.</summary>
    private bool IsShown => IsActive && !IsWindowMinimized;

    /// <summary>Sous-partie affichée : Mon PC, En direct, Processus ou Tests.</summary>
    public int Section
    {
        get => _section;
        set
        {
            if (SetProperty(ref _section, value))
            {
                _lastInGroup[Group] = value;
                _drivesStale = true;
                OnPropertyChanged(nameof(Group));
                OnPropertyChanged(nameof(ShowPcSections));
                OnPropertyChanged(nameof(ShowLiveSections));
                OnPropertyChanged(nameof(ShowMemorySection));
                RefreshActivity();
            }
        }
    }

    /// <summary>
    /// Entrée affichée. Les sections gardent leur numéro : la dernière ouverte reste retenue dans les choix, et les liens de
    /// l'accueil continuent de mener à la bonne.
    /// </summary>
    public int Group
    {
        get => GroupOf(_section);
        set
        {
            if (value is >= GroupPc and <= GroupTests && value != Group)
            {
                Section = Reachable(_lastInGroup[value], _technicianShown);
            }
        }
    }

    public bool ShowPcSections => Group == GroupPc;

    public bool ShowLiveSections => Group == GroupLive;

    private static int GroupOf(int section) => section switch
    {
        SectionLive or SectionProcesses => GroupLive,
        SectionTests => GroupTests,
        _ => GroupPc,
    };

    public ProcessRowViewModel? SelectedProcess
    {
        get => _selectedProcess;
        set
        {
            if (SetProperty(ref _selectedProcess, value))
            {
                OnPropertyChanged(nameof(HasSelectedProcess));
                OnPropertyChanged(nameof(NoSelectedProcess));
                OnPropertyChanged(nameof(SelectedProcessTotal));
                OnPropertyChanged(nameof(HasSelectedProcessTotal));
                OnPropertyChanged(nameof(SelectedProcessServices));
                ReadServicesOfSelectedAsync().Forget("processus : services");
            }
        }
    }

    public bool HasSelectedProcess => SelectedProcess is not null;

    public bool NoSelectedProcess => SelectedProcess is null;

    /// <summary>
    /// Ce que prend en tout le programme du processus choisi ; vide s'il n'a qu'un processus, ou si c'est un hôte partagé par
    /// plusieurs programmes (<see cref="ProcessGroups"/>).
    /// </summary>
    public string SelectedProcessTotal =>
        SelectedProcess?.Sample is { } chosen
        && ProcessGroups.Of(_lastProcesses).FirstOrDefault(g => g.Processes.Any(p => p.Pid == chosen.Pid && p.StartTime == chosen.StartTime)) is { Count: > 1 } group
            ? T("{0} processus · processeur : {1} · mémoire : {2} · lectures et écritures : {3}",
                group.Count, ProcessRowViewModel.CpuText(group.CpuPercent), ProcessRowViewModel.MemoryText(group.PrivateBytes), ProcessRowViewModel.IoText(group.IoBytesPerSecond))
            : string.Empty;

    public bool HasSelectedProcessTotal => SelectedProcessTotal.Length > 0;

    public string Filter
    {
        get => _filter;
        set
        {
            if (SetProperty(ref _filter, value))
            {
                ShowProcesses();
            }
        }
    }

    public IReadOnlyList<TestOption<SearchEngine>> SearchEngines { get; }

    public TestOption<SearchEngine> SearchEngineChoice
    {
        get => _searchEngine;
        set
        {
            if (value is not null && SetProperty(ref _searchEngine, value))
            {
                Task.Run(() =>
                {
                    try
                    {
                        _preferences.Update(p => p with { SearchEngine = value.Value });
                    }
                    catch (Exception ex) when (ex is Maus.Core.Fixes.JournalUnsafeException or System.IO.IOException or UnauthorizedAccessException)
                    {
                        // Le choix vaut pour cette ouverture de MAUS.
                    }
                }).Forget("processus : choix du moteur de recherche");
            }
        }
    }

    public bool IsDiagnosing
    {
        get => _isDiagnosing;
        private set => SetProperty(ref _isDiagnosing, value);
    }

    public string DiagnosisStatus
    {
        get => _diagnosisStatus;
        private set => SetProperty(ref _diagnosisStatus, value);
    }

    /// <summary>Le dernier vrai redémarrage, à côté du diagnostic et hors des causes : aucun lien avec la lenteur n'est prouvé.</summary>
    public string LastRestartText
    {
        get => _lastRestartText;
        private set
        {
            if (SetProperty(ref _lastRestartText, value))
            {
                OnPropertyChanged(nameof(HasLastRestart));
            }
        }
    }

    public bool HasLastRestart => LastRestartText.Length > 0;

    public IReadOnlyList<TestOption<TimeSpan>> CpuDurations { get; }

    private TestOption<TimeSpan> _cpuDuration;

    public TestOption<TimeSpan> CpuDuration
    {
        get => _cpuDuration;
        set => SetProperty(ref _cpuDuration, value);
    }

    /// <summary>Types de charge proposés : AVX et « très lourd » seulement si le processeur a l'AVX.</summary>
    public IReadOnlyList<TestOption<CpuStressMode>> CpuModes { get; } = BuildCpuModes();

    private TestOption<CpuStressMode>? _cpuMode;

    public TestOption<CpuStressMode> CpuMode
    {
        get => _cpuMode ?? CpuModes[0];
        set
        {
            if (SetProperty(ref _cpuMode, value))
            {
                OnPropertyChanged(nameof(CpuModeDetail));
            }
        }
    }

    /// <summary>Instructions réellement utilisées par la charge choisie, sur ce processeur.</summary>
    public string CpuModeDetail => T("Instructions : {0}", CpuStress.Instructions(CpuMode.Value));

    private static List<TestOption<CpuStressMode>> BuildCpuModes() =>
        CpuStress.Available().Select(mode => new TestOption<CpuStressMode>(ModeLabel(mode), mode)).ToList();

    private static string ModeLabel(CpuStressMode mode) => mode switch
    {
        CpuStressMode.Scalar => T("Entiers : calculs sans vecteurs"),
        CpuStressMode.Sse => T("SSE2 : vecteurs 128 bits"),
        CpuStressMode.Avx => T("AVX : vecteurs 256 bits"),
        CpuStressMode.Fma => T("AVX2 + FMA : vecteurs 256 bits, charge lourde"),
        CpuStressMode.Avx512 => T("AVX-512 : vecteurs 512 bits, charge la plus lourde"),
        CpuStressMode.Memory => T("Caches et mémoire : grands tableaux"),
        _ => T("Automatique : mélange de calculs (recommandé)"),
    };

    /// <summary>
    /// Avertissement des charges vectorielles larges (AVX, FMA, AVX-512), qui font consommer et chauffer davantage ;
    /// et, sans PawnIO, rappel que la température du processeur n'est pas lue. Vide pour les autres charges.
    /// </summary>
    private static string HeavyWarning(TestOption<CpuStressMode> mode) =>
        mode.Value is not (CpuStressMode.Avx or CpuStressMode.Fma or CpuStressMode.Avx512)
            ? string.Empty
            : Environment.NewLine + Environment.NewLine + T("Charge « {0} » : les calculs vectoriels font consommer et chauffer le processeur davantage que le mélange automatique. Gardez un œil sur la température affichée pendant le test.", mode.Label);

    /// <summary>
    /// L'arrêt automatique sur la chaleur du processeur demande sa température (pilote PawnIO) et sa limite : sinon, la
    /// confirmation le dit, avec la raison. Vide si la température et la limite sont lues.
    /// </summary>
    private string TemperatureCaveat() =>
        ThermalWatchdog.Caveat(CpuTemperatureState()) is { } caveat ? Environment.NewLine + Environment.NewLine + caveat : string.Empty;

    /// <summary>
    /// Un test d'une heure ou plus sur un portable : écran fermé ou sur batterie, le PC se met en veille malgré la demande de MAUS, et le
    /// test s'arrête faute de mesures. Vide sur un PC sans batterie, onduleur compris.
    /// </summary>
    private string SleepCaveat(TimeSpan duration) =>
        duration < TimeSpan.FromHours(1) || !HasOwnBattery()
            ? string.Empty
            : Environment.NewLine + Environment.NewLine + T("Sur un PC portable, laissez le chargeur branché et ne fermez pas l'écran : sinon, le PC peut se mettre en veille, ce qui arrêterait le test.");

    /// <summary>
    /// Même mise en garde pour la carte graphique, dans les tests qui la font travailler. Vide si une carte donne sa température et
    /// son seuil, ou s'il n'y a pas de carte à tester.
    /// </summary>
    /// <param name="tested">Nom de la carte testée : seule sa mesure compte alors, pas celle d'une autre carte du PC.</param>
    private string GraphicsCaveat(string? tested = null) =>
        !_noDedicatedGpu && ThermalWatchdog.GraphicsCaveat(Live.Samples.LastOrDefault(), tested) is { } caveat ? Environment.NewLine + Environment.NewLine + caveat : string.Empty;

    /// <summary>
    /// État de l'arrêt automatique sur la chaleur du processeur : d'après la dernière mesure si les capteurs ont déjà tourné,
    /// sinon d'après la présence du pilote (lue dans le registre : <see cref="IsPawnIoInstalled"/> n'est connu qu'une fois les
    /// capteurs ouverts).
    /// </summary>
    private CpuTemperatureWatch CpuTemperatureState()
    {
        var installed = _sensors is not null ? IsPawnIoInstalled : PawnIo.State(new WindowsRegistryReader()).Installed;
        return ThermalWatchdog.Assess(Live.Samples.LastOrDefault(), Live.CpuMaxC, installed, EngineHasRights, Live.CpuHeldAtLimit, Live.CpuHeldByDesign);
    }

    /// <summary>Mesures montrées pendant un test : processeur (tests processeur, mémoire, cœur par cœur) ou carte graphique (mémoire vidéo).</summary>
    public MetricViewModel TestLoad => _graphicsTest ? Live.Gpu : Live.Cpu;

    public MetricViewModel TestTemperature => _graphicsTest ? Live.GpuTemperature : Live.CpuTemperature;

    private bool _graphicsTest;

    public IReadOnlyList<TestOption<long>> RamSizes { get; }

    private TestOption<long> _ramSize;

    public TestOption<long> RamSize
    {
        get => _ramSize;
        set => SetProperty(ref _ramSize, value);
    }

    /// <summary>Durées du test de la mémoire vive, montrées en mode technicien : un réglage XMP ou EXPO peut ne se tromper qu'après des heures.</summary>
    public IReadOnlyList<TestOption<TimeSpan>> RamDurations { get; }

    private TestOption<TimeSpan> _ramDuration;

    public TestOption<TimeSpan> RamDuration
    {
        get => _ramDuration;
        set => SetProperty(ref _ramDuration, value);
    }

    public bool IsTesting
    {
        get => _isTesting;
        private set
        {
            if (SetProperty(ref _isTesting, value))
            {
                OnPropertyChanged(nameof(IsIdle));
                if (!_seriesRunning)
                {
                    OnPropertyChanged(nameof(IsTestRunning));
                }
            }
        }
    }

    /// <summary>Aucun test en cours ni en préparation, aucun benchmark, aucun bilan complet entre deux étapes : les boutons « Démarrer » sont actifs.</summary>
    public bool IsIdle => !Busy && !_seriesConfirmed;

    /// <summary>Un test prépare son lancement (lecture des cœurs, des programmes actifs, confirmation) : aucun autre ne part.</summary>
    private bool _preparing;

    /// <summary>Un test se prépare, et sa question n'est pas encore posée : la fenêtre qui la posera, puis suivra le test, doit rester.</summary>
    public bool IsPreparingTest => _preparing;

    private bool TestOrBenchmark => IsTesting || _preparing || IsBenchmarkRunning;

    /// <summary>La mesure de latence compte aussi : la charge d'un test la fausserait, et son écoute du noyau prend du temps au test.</summary>
    private bool Busy => TestOrBenchmark || IsLatencyRunning;

    private void SetPreparing(bool value)
    {
        _preparing = value;
        OnPropertyChanged(nameof(IsIdle));
    }

    /// <summary>Une seule erreur suffit à dire qu'un PC n'est pas stable : un arrêt du test ne l'efface pas.</summary>
    private static string ErrorsBeforeStop(long errors) =>
        errors > 0 ? " " + T("{0} erreur(s) trouvée(s) avant l'arrêt : ce PC n'est pas stable dans ces conditions.", errors) : string.Empty;

    /// <summary>
    /// Mesure fraîche avant la confirmation d'un test : les mesures ne tournent pas sur cet onglet, et ce que la confirmation
    /// annonce (mémoire libre, arrêt sur la chaleur) en dépend. Aucun autre test ne part pendant ce temps.
    /// </summary>
    private async Task SampleBeforeTestAsync()
    {
        SetPreparing(true);
        try
        {
            await SampleLiveAsync();
        }
        finally
        {
            SetPreparing(false);
        }
    }

    public double CpuProgress
    {
        get => _cpuProgress;
        private set => SetProperty(ref _cpuProgress, value);
    }

    public string CpuStatus
    {
        get => _cpuStatus;
        private set => SetProperty(ref _cpuStatus, value);
    }

    public double RamProgress
    {
        get => _ramProgress;
        private set => SetProperty(ref _ramProgress, value);
    }

    public string RamStatus
    {
        get => _ramStatus;
        private set => SetProperty(ref _ramStatus, ShownText.For(value)!);
    }

    public ICommand SearchProcessCommand { get; }

    public ICommand ShowProcessCommand { get; }

    public ICommand TerminateCommand { get; }

    public ICommand DiagnoseCommand { get; }

    /// <summary>Ouvre les constats d'un module (posé par la fenêtre principale).</summary>
    public Action<string>? OpenModuleFindings { get; init; }

    /// <summary>La fiche du PC vient d'être lue.</summary>
    public Func<HardwareInventory, Task>? InventoryRead { get; init; }

    public bool HasCauses => ProcessList.Causes.Count > 0;

    public ICommand StartCpuTestCommand { get; }

    public ICommand StartRamTestCommand { get; }

    public ICommand StopTestCommand { get; }

    public ICommand StartVramTestCommand { get; }

    public ICommand StartCoreTestCommand { get; }

    public ICommand DismissCrashCommand { get; }

    public IReadOnlyList<TestOption<TimeSpan>> CoreDurations { get; }

    private TestOption<TimeSpan> _coreDuration;

    public TestOption<TimeSpan> CoreDuration
    {
        get => _coreDuration;
        set => SetProperty(ref _coreDuration, value);
    }

    public double CoreProgress
    {
        get => _coreProgress;
        private set => SetProperty(ref _coreProgress, value);
    }

    public string CoreStatus
    {
        get => _coreStatus;
        private set => SetProperty(ref _coreStatus, value);
    }

    /// <summary>Bilan par cœur (pastilles vertes ou rouges).</summary>
    public ObservableCollection<CoreChipViewModel> CoreChips { get; } = [];

    /// <summary>Trace du test en cours, lue au lancement suivant ; remplaçable pour les tests.</summary>
    internal ICoreTestCheckpoint Checkpoint { get; init; } = FileCoreTestCheckpoint.CreateDefault();

    /// <summary>Calcul du test du processeur ; remplaçable pour les tests, qui ne chargent jamais le vrai processeur.</summary>
    internal Func<CpuTestOptions, IProgress<CpuTestProgress>?, Func<string?>?, CancellationToken, Task<CpuTestResult>> RunCpuLoad { get; init; } = CpuTest.RunAsync;

    /// <summary>Calcul du test de la mémoire vive ; remplaçable pour les tests.</summary>
    internal Func<MemoryTestOptions, IProgress<MemoryTestProgress>?, Func<string?>?, CancellationToken, Task<MemoryTestResult>> RunMemoryLoad { get; init; } = MemoryTest.RunAsync;

    /// <summary>Calcul du test cœur par cœur ; remplaçable pour les tests.</summary>
    internal Func<ICoreTopology, ICoreTestCheckpoint?, CoreCycleOptions, IProgress<CoreCycleProgress>?, Func<string?>?, Func<DateTimeOffset, int?>?, CancellationToken, Task<CoreCycleResult>> RunCoreCycle { get; init; } = CoreCycleTest.RunAsync;

    /// <summary>Erreurs matérielles notées par Windows depuis un instant, <c>null</c> si le journal est illisible ; remplaçable pour les tests.</summary>
    internal Func<DateTimeOffset, WheaCount?> ReadHardwareErrors { get; init; } = since => WheaEvents.ReadSince(new WindowsEventLogReader(), since);

    /// <summary>Scores des tests, gardés d'une fois sur l'autre ; remplaçable pour les tests, qui n'écrivent jamais dans le vrai historique.</summary>
    internal BenchmarkHistory ScoreHistory { get; init; } = BenchmarkHistory.CreateDefault();

    /// <summary>Titre du bandeau : le PC a gelé, ou MAUS seul s'est fermé.</summary>
    public string CrashTitle { get; }

    /// <summary>Le dernier test s'est interrompu brutalement (gel, redémarrage, ou MAUS fermé) : explication, sinon <c>null</c>.</summary>
    public string? CrashNotice
    {
        get => _crashNotice;
        private set
        {
            if (SetProperty(ref _crashNotice, value))
            {
                OnPropertyChanged(nameof(HasCrashNotice));
            }
        }
    }

    public bool HasCrashNotice => CrashNotice is not null;

    /// <summary>Cartes graphiques testables (mémoire dédiée), chargées à l'ouverture de l'onglet Tests.</summary>
    public ObservableCollection<TestOption<GpuAdapterInfo>> VramAdapters { get; } = [];

    public TestOption<GpuAdapterInfo>? VramAdapter
    {
        get => _vramAdapter;
        set => SetProperty(ref _vramAdapter, value);
    }

    public IReadOnlyList<TestOption<long>> VramSizes { get; }

    private TestOption<long> _vramSize;

    public TestOption<long> VramSize
    {
        get => _vramSize;
        set => SetProperty(ref _vramSize, value);
    }

    public double VramProgress
    {
        get => _vramProgress;
        private set => SetProperty(ref _vramProgress, value);
    }

    public string VramStatus
    {
        get => _vramStatus;
        private set => SetProperty(ref _vramStatus, ShownText.For(value)!);
    }

    /// <summary>Fermeture : comme <see cref="Stop"/>, qui rend aussi les ressources de Windows (pilote, requêtes PDH).</summary>
    public void Dispose() => Stop();

    /// <summary>Arrête les mesures et un test en cours (fermeture de la fenêtre, changement de langue).</summary>
    public void Stop()
    {
        _stopped = true;
        _isActive = false;
        _monitorOpen = false;
        if (_stopTest is not null)
        {
            // MAUS fermé pendant un test : arrêt voulu, pas un gel. La trace est effacée tout de suite, car la fermeture
            // n'attend pas la fin du test et laisserait croire au prochain lancement que le PC a planté.
            Checkpoint.Clear();
        }

        _stopTest?.Invoke();
        StopFrameCapture();
        _stopNet?.Invoke();
        _wifiStop?.Cancel();
        _batteryStop?.Cancel();
        _stopScan?.Invoke();
        _liveTimer.Stop();
        _processTimer.Stop();
        Appearance.AppearanceManager.Changed -= OnAppearanceChanged;
        EngineHost.ElevationChanged -= OnElevationChanged;

        // Referme le pilote (LibreHardwareMonitor) une fois la dernière mesure terminée.
        var sensors = _sensors;
        _sensors = null;
        if (sensors is not null)
        {
            Task.Run(async () =>
            {
                while (_sampling)
                {
                    await Task.Delay(50);
                }

                sensors.Dispose();
            }).Forget("atelier : fermeture des capteurs");
        }

        _processes = null;
    }

    /// <summary>Nouvel échantillon des mesures en direct (pour la fenêtre de surveillance : aucune mesure en double).</summary>
    public event EventHandler<SensorSnapshot>? Sampled;

    /// <summary>Une mesure en direct a échoué ; l'argument dit pourquoi, prêt à afficher.</summary>
    public event EventHandler<string>? SampleFailed;

    /// <summary>La fenêtre de surveillance est ouverte : les mesures continuent, quel que soit l'onglet affiché.</summary>
    public bool IsMonitorOpen
    {
        get => _monitorOpen;
        set
        {
            if (SetProperty(ref _monitorOpen, value))
            {
                RefreshActivity();
            }
        }
    }

    /// <summary>Intervalle des mesures en direct, choisi dans les paramètres.</summary>
    public TimeSpan RefreshInterval => _liveTimer.Interval;

    private void OnAppearanceChanged(object? sender, EventArgs e)
    {
        var interval = Appearance.AppearanceManager.Current.RefreshInterval;
        if (_liveTimer.Interval != interval)
        {
            _liveTimer.Interval = interval;
            OnPropertyChanged(nameof(RefreshInterval));
        }

        if (_technicianShown != IsTechnician)
        {
            ApplyTechnicianMode();
        }
    }

    /// <summary>Mode technicien tel qu'il est affiché : un autre changement des Paramètres ne refait pas les cartes.</summary>
    private bool _technicianShown = IsTechnician;

    /// <summary>
    /// Mode technicien changé à chaud (0.8.8) : la fiche Mémoire, les tests et les détails des cartes de « Mon PC » suivent, sans
    /// relire le matériel. Couper le mode pendant que la fiche Mémoire est affichée ramène sur « Mon PC ».
    /// </summary>
    internal void ApplyTechnicianMode()
    {
        _technicianShown = IsTechnician;
        if (Reachable(Section, _technicianShown) != Section)
        {
            Section = SectionPc;
        }

        _lastInGroup[GroupPc] = Reachable(_lastInGroup[GroupPc], _technicianShown);
        DriversListOpen = _technicianShown;
        if (!_technicianShown)
        {
            // Son choix n'est plus à l'écran : un test de huit heures ne doit pas partir sans que personne ne l'ait lu.
            RamDuration = RamDurations[0];
        }

        foreach (var name in new[] { nameof(ShowMemorySection), nameof(ShowCoreTests), nameof(ShowCombinedTest), nameof(FineTuningOpen) })
        {
            OnPropertyChanged(name);
        }

        if (_shownInventory is { } shown)
        {
            ShowInventory(shown.Inventory, shown.Limits, shown.Spd, shown.Access);
        }
    }

    /// <summary>Ouvre l'atelier sur une sous-partie (depuis les actions rapides de l'accueil, ou la dernière page gardée).</summary>
    public void Open(int section) => Section = Reachable(section, _technicianShown);

    /// <summary>Actualise l'atelier sans attendre (onglet, sous-partie, fenêtre de surveillance, relevé).</summary>
    private void RefreshActivity() => RefreshActivityAsync().Forget("atelier : actualisation", ShowActivityError);

    /// <summary>Erreur imprévue pendant une actualisation : affichée dans la partie de l'atelier concernée.</summary>
    private void ShowActivityError(Exception ex)
    {
        var message = T("Cette partie de l'atelier n'a pas pu être actualisée : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
        switch (Section)
        {
            case SectionLive or SectionTests:
                Live.Alarms.Add(message);
                break;
            case SectionProcesses:
                DiagnosisStatus = message;
                break;
            case SectionStorage:
                ScanStatus = message;
                break;
            case SectionMemory:
                MemoryStatus = message;
                break;
            case SectionDrivers:
                DriversStatus = message;
                break;
            default:
                InventoryStatus = message;
                break;
        }
    }

    private async Task RefreshActivityAsync()
    {
        if (_stopped)
        {
            return;
        }

        if (IsActive && Section == SectionPc && !_inventoryLoaded)
        {
            await LoadInventoryAsync();
        }

        if (IsActive && Section == SectionDrivers && !_driversLoaded)
        {
            await LoadDriversAsync();
        }

        // Jamais pendant un test : après une lecture ratée, la relire ici retarderait les mesures qui le protègent.
        if (IsActive && Section == SectionTests && !_gpuAdaptersLoaded && !TestOrBenchmark && !_seriesConfirmed)
        {
            await LoadGpuAdaptersAsync();
        }

        if (IsActive && Section == SectionTests && ScoreKinds.Count == 0)
        {
            LoadScoreHistory();
        }

        // À chaque entrée : un disque a pu être branché depuis. Jamais pendant un test ou une analyse.
        // Ni entre deux étapes du bilan complet : un disque endormi le ferait attendre.
        if (IsActive && Section is SectionStorage or SectionTests && _drivesStale && !TestOrBenchmark && !_seriesConfirmed && !IsScanning)
        {
            var storage = Section == SectionStorage;
            await ReadDrivesAsync();

            // La Corbeille vient après les lecteurs : un disque lent à répondre ne doit pas retarder leur liste, ni les tests qui s'en servent.
            if (storage && IsActive && Section == SectionStorage)
            {
                await ReadRecycleBinAsync();
            }
        }

        await RefreshTimersAsync();
    }

    /// <summary>Lance ou arrête les mesures répétées. Fenêtre réduite : seules les pages s'arrêtent, jamais ce qui travaille sans elles.</summary>
    private async Task RefreshTimersAsync()
    {
        if (_stopped)
        {
            return;
        }

        var live = (IsShown && Section == SectionLive) || IsTesting || IsDiagnosing || IsRecording || IsMonitorOpen;
        if (live && !_liveTimer.IsEnabled)
        {
            _liveTimer.Start();
            await SampleLiveAsync();
        }
        else if (!live)
        {
            _liveTimer.Stop();
        }

        var processes = (IsShown && Section == SectionProcesses) || IsDiagnosing;
        if (processes && !_processTimer.IsEnabled)
        {
            _processTimer.Start();
            await SampleProcessesAsync();
        }
        else if (!processes)
        {
            _processTimer.Stop();
        }
    }

    private async Task LoadInventoryAsync()
    {
        Maus.Core.Diagnostics.Breadcrumbs.Add("Mon PC : lecture du matériel");
        _inventoryLoaded = true;
        InventoryStatus = T("Lecture du matériel…");
        IsReadingInventory = true;
        try
        {
            // Le moteur lit le matériel : lecture seule. Les puces SPD des barrettes (si PawnIO est installé) prennent bien plus
            // longtemps : la fiche s'affiche d'abord, puis les cartes des barrettes se complètent.
            var reading = await EngineHost.Current.ReadInventoryAsync(memoryChips: false, CancellationToken.None);
            _details = reading.Details;
            var limits = SafetyLimits.Load();
            ShowInventory(reading.Inventory, limits, reading.SpdPending ? [] : reading.Spd, AccessOf(reading));
            InventoryStatus = reading.SpdPending
                ? T("Fiche affichée. Lecture des puces des barrettes de mémoire en cours : leurs cartes se compléteront ensuite.")
                : InventoryDone(reading);
            IsReadingInventory = false;
            if (InventoryRead is { } inventoryRead)
            {
                await inventoryRead(reading.Inventory);
            }

            if (reading.SpdPending)
            {
                var chips = await EngineHost.Current.ReadInventoryAsync(memoryChips: true, CancellationToken.None);
                ShowMemoryChips(chips.Spd, AccessOf(chips));
                InventoryStatus = InventoryDone(chips);

                // Lecture des puces en échec : le prochain passage sur la page la retente, comme une fiche qui a échoué.
                if (chips.SpdFailure is not null)
                {
                    _inventoryLoaded = false;
                }
            }
        }
        catch (Exception ex)
        {
            _inventoryLoaded = false;
            Maus.Core.Diagnostics.CrashLog.Write(ex, "atelier : matériel");
            InventoryStatus = T("La lecture du matériel a échoué : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
        }
        finally
        {
            IsReadingInventory = false;
        }
    }

    /// <summary>Phrase au-dessus de la fiche : d'où vient ce qui est affiché.</summary>
    private static string InventoryDone(Maus.Core.Engine.Broker.InventoryReading reading) => !reading.SpdRead
        ? T("Lu sur ce PC, sans rien installer. « Rechercher ce modèle sur le web » ouvre votre navigateur ; MAUS n'envoie rien de lui-même.")
        : reading.SpdFailure is { } failure
            ? T("Puces SPD illisibles : {0}", failure) + " " + T("Pour relancer cette lecture, quittez cette page puis revenez-y. Le reste de la fiche ne dépend pas de ces puces.")
        : reading.Spd is null
            ? T("Profils XMP / EXPO illisibles : la carte mère bloque peut-être l'accès aux puces des barrettes. Le reste de la fiche ne dépend pas de ces puces.")
        : reading.Spd.Any(m => m.FirstPageOnly)
            ? T("Lu dans le matériel et le BIOS, sans rien modifier. Le BIOS protège les puces des barrettes : leurs profils XMP / EXPO n'ont pas pu être lus.")
            : T("Lu dans le matériel et le BIOS ; profils XMP / EXPO lus dans la puce SPD de chaque barrette par PawnIO, sans rien modifier.");

    /// <summary>Ce qui manque pour lire les puces des barrettes, quand elles ne le sont pas : les cartes de mémoire le disent.</summary>
    private static SpdAccess AccessOf(Maus.Core.Engine.Broker.InventoryReading reading) =>
        reading.SpdFailure is not null ? SpdAccess.Failed
        : reading.SpdRead ? SpdAccess.Blocked
        : reading.PawnIoInstalled ? SpdAccess.NeedsRights
        : SpdAccess.NeedsDriver;

    private void ShowInventory(HardwareInventory inventory, SafetyLimits limits, IReadOnlyList<SpdModule>? spd, SpdAccess access)
    {
        // Gardé pour refaire les cartes sans relire le matériel quand le mode technicien change (0.8.8).
        _shownInventory = (inventory, limits, spd, access);
        Components.Clear();
        foreach (var card in Cards(inventory, limits, spd, access))
        {
            Components.Add(card);
        }
    }

    /// <summary>Puces des barrettes lues après la fiche : seules les cartes de mémoire changent, les autres gardent ce qu'elles montrent.</summary>
    private void ShowMemoryChips(IReadOnlyList<SpdModule>? spd, SpdAccess access)
    {
        if (_shownInventory is not { } shown)
        {
            return;
        }

        _shownInventory = shown with { Spd = spd, Access = access };
        var cards = Cards(shown.Inventory, shown.Limits, spd, access);
        for (var i = 0; i < cards.Count && i < Components.Count; i++)
        {
            if (cards[i].Letter == ComponentCardViewModel.MemoryLetter && Components[i].Letter == ComponentCardViewModel.MemoryLetter)
            {
                Components[i] = cards[i];
            }
        }
    }

    private IReadOnlyList<ComponentCardViewModel> Cards(HardwareInventory inventory, SafetyLimits limits, IReadOnlyList<SpdModule>? spd, SpdAccess access) =>
        ComponentCardViewModel.From(inventory, limits, reference => OpenSearch(WebSearch.ForComponent(reference)), spd, _details,
            batteryReport: OpenBatteryReportAsync, batteryHistory: ReadBatteryHistoryAsync, technician: _technicianShown, access: access, hasBattery: HasOwnBattery());

    private (HardwareInventory Inventory, SafetyLimits Limits, IReadOnlyList<SpdModule>? Spd, SpdAccess Access)? _shownInventory;

    /// <summary>Mode technicien choisi dans les Paramètres (lu à chaque fois : il change à chaud).</summary>
    private static bool IsTechnician => Appearance.AppearanceManager.Current.TechnicianMode;

    /// <summary>
    /// Sous-partie atteignable : la fiche Mémoire n'existe qu'en mode technicien (0.8.8, outils de passionnés rangés) ; sinon
    /// « Mon PC » la remplace (dernière page gardée, lien, mode technicien coupé pendant qu'elle est affichée).
    /// </summary>
    internal static int Reachable(int section, bool technician) => section == SectionMemory && !technician ? SectionPc : section;

    /// <summary>La pastille « Mémoire » de « Mon PC » : mode technicien seulement (0.8.8).</summary>
    public bool ShowMemorySection => ShowPcSections && _technicianShown;


    private async Task SampleLiveAsync()
    {
        if (_sampling)
        {
            return;
        }

        _sampling = true;
        var started = DateTime.UtcNow;
        try
        {
            _sensors ??= await Task.Run(CreateSensors);
            var snapshot = await Task.Run(_sensors.Sample);
            // Le chien de garde d'abord : l'arrêt automatique ne dépend pas de l'affichage.
            if (_watchdog.Record(snapshot, Live.CpuMaxC, IsPawnIoInstalled, EngineHasRights, Live.CpuHeldAtLimit, Live.CpuHeldByDesign) is > 0 and var failures)
            {
                Maus.Core.Diagnostics.Breadcrumbs.Add($"mesures en direct rétablies après {failures} échec(s)");
            }

            // L'état du pilote avant l'affichage : la tuile de la température dit ce qui manque dès la première mesure.
            CheckAdvancedSensors();
            Live.Add(snapshot);
            if (IsDiagnosing)
            {
                _diagnosisSamples.Add(snapshot with { Readings = [] });
            }

            if (IsTesting && _watchdog.Notice() is { } notice)
            {
                Live.Alarms.Add(notice);
            }

            OnRecordedSample(snapshot);
            Sampled?.Invoke(this, snapshot);
            if (DateTime.UtcNow - started > TimeSpan.FromMilliseconds(700))
            {
                Maus.Core.Diagnostics.Breadcrumbs.Add($"mesure en direct lente : {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
            }
        }
        catch (Exception ex)
        {
            // Une mesure impossible ne doit jamais faire tomber la fenêtre. Premier échec d'une série noté (pas un par seconde).
            var error = Maus.Core.Diagnostics.ErrorText.For(ex);
            if (_watchdog.RecordFailure(error) == 1)
            {
                Maus.Core.Diagnostics.Breadcrumbs.Add("mesure en direct en échec (" + ex.GetType().Name + ")");
            }

            Live.Alarms.Clear();
            Live.ClearValues();
            _missedInDiagnosis++;
            OnMissedSample();
            SampleFailed?.Invoke(this, error);
            if (IsTesting)
            {
                // Pendant un test, les mesures continuent : l'arrêt automatique en dépend. Si elles ne reviennent pas, le chien
                // de garde arrête le test par prudence.
                Live.Alarms.Add(T("Une mesure en direct a échoué : {0}. MAUS réessaie à chaque mesure ; si les mesures ne reviennent pas d'ici {1:0} s, le test s'arrêtera par prudence.", error, ThermalWatchdog.Grace.TotalSeconds));
            }
            else
            {
                // La page, un relevé, un diagnostic ou la fenêtre de surveillance attendent la suite : une mesure ratée n'arrête pas les autres.
                Live.Alarms.Add(T("Une mesure en direct a échoué : {0}. MAUS réessaie à chaque mesure.", error));
            }
        }
        finally
        {
            _sampling = false;
        }
    }

    private async Task SampleProcessesAsync()
    {
        if (_processSampling)
        {
            return;
        }

        _processSampling = true;
        try
        {
            // Processus lus par le moteur : tous les comptes, chemins complets.
            _processes ??= new ProcessMonitor(new Maus.Core.Engine.Broker.EngineProcessSource(EngineHost.Current), Environment.ProcessorCount);

            var monitor = _processes;
            var listedAt = DateTimeOffset.Now;
            _lastProcesses = await Task.Run(monitor.Sample);
            _processesListedAt = listedAt;
            _processesReadAt = DateTimeOffset.Now;
            if (IsDiagnosing)
            {
                _diagnosisProcesses.Add(_lastProcesses);
            }

            ForgetGoneServices();
            ShowProcesses();
            ReadServicesOfSelectedAsync().Forget("processus : services");

            // La liste est de nouveau à jour : l'écran reprend ce qu'il disait avant l'échec (conclusion d'un diagnostic, processus
            // arrêté). Un message écrit entre-temps reste.
            if (_processFailure is { } failure)
            {
                _processFailure = null;
                if (DiagnosisStatus == failure)
                {
                    DiagnosisStatus = _statusBeforeProcessFailure;
                }
            }
        }
        catch (Exception ex)
        {
            // La prochaine lecture peut réussir : la minuterie continue. Plusieurs échecs de suite gardent le message d'avant le premier.
            if (DiagnosisStatus != _processFailure)
            {
                _statusBeforeProcessFailure = DiagnosisStatus;
            }

            _processFailure = DiagnosisStatus = T("La liste des processus n'a pas pu être lue : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
        }
        finally
        {
            _processSampling = false;
        }
    }

    /// <summary>Ce que l'écran a dit du dernier échec de la liste des processus ; <c>null</c> après une lecture réussie.</summary>
    private string? _processFailure;

    /// <summary>Ce que l'écran disait avant cet échec : il le redit après une lecture réussie.</summary>
    private string _statusBeforeProcessFailure = string.Empty;

    /// <summary>Date de la dernière liste des processus lue : le diagnostic ne nomme personne d'après une liste d'avant lui.</summary>
    private DateTimeOffset _processesReadAt;

    /// <summary>Mesures ratées depuis le début du diagnostic.</summary>
    private int _missedInDiagnosis;

    /// <summary>Mesures du diagnostic en cours : l'historique affiché en garde 90, moins d'une minute à deux mesures par seconde.</summary>
    private readonly List<SensorSnapshot> _diagnosisSamples = [];

    /// <summary>Relevés des processus du diagnostic en cours : un programme sur un seul cœur ne se voit que sur la durée.</summary>
    private readonly List<IReadOnlyList<ProcessSample>> _diagnosisProcesses = [];

    /// <summary>Un pas du diagnostic (il y en a 60) ; remplaçable pour les tests.</summary>
    internal TimeSpan DiagnosisStep { get; init; } = TimeSpan.FromSeconds(1);

    private const int MaxProcessRows = 200;

    private string _processListNote = string.Empty;

    /// <summary>Dit que la liste des processus est coupée ; vide sinon.</summary>
    public string ProcessListNote
    {
        get => _processListNote;
        private set
        {
            if (SetProperty(ref _processListNote, value))
            {
                OnPropertyChanged(nameof(HasProcessListNote));
            }
        }
    }

    public bool HasProcessListNote => ProcessListNote.Length > 0;

    private void ShowProcesses()
    {
        var selected = SelectedProcess?.Pid;
        var folders = SystemFolders.Current;
        var all = _lastProcesses
            .Where(p => Filter.Length == 0 || p.Name.Contains(Filter, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.CpuPercent).ThenByDescending(p => p.PrivateBytes)
            .ToList();

        // La liste est coupée : un programme discret à l'emplacement inhabituel n'en sort pas, et l'écran dit qu'elle est coupée.
        var samples = all
            .OrderByDescending(p => ProcessRules.TrustOf(p, folders) == ProcessTrust.Unusual)
            .Take(MaxProcessRows)
            .ToList();
        ProcessListNote = all.Count > MaxProcessRows ? T("{0} processus sur {1} : filtrez par nom pour voir les autres.", MaxProcessRows, all.Count) : string.Empty;
        ProcessList.Show(samples, _catalog, folders);
        SelectedProcess = ProcessList.Rows.FirstOrDefault(r => r.Pid == selected);
        OnPropertyChanged(nameof(SelectedProcessTotal));
        OnPropertyChanged(nameof(HasSelectedProcessTotal));
        OnPropertyChanged(nameof(SelectedProcessServices));
    }

    private async Task TerminateAsync()
    {
        if (SelectedProcess is not { } process || !process.CanTerminate)
        {
            return;
        }

        if (!_confirm(T("Arrêter ce processus ?"), Maus.Core.Reporting.ConfirmationText.Build(T("« {0} » va être arrêté immédiatement : son travail non enregistré sera perdu.", process.Name), undo: T("aucun ; un programme arrêté ne se relance pas tout seul."))))
        {
            return;
        }

        try
        {
            // Le moteur relit lui-même le processus (nom, heure de lancement) avant de décider.
            DiagnosisStatus = await EngineHost.Current.TerminateProcessAsync(process.Sample.Pid, process.Sample.StartTime, CancellationToken.None)
                ?? T("« {0} » a été arrêté.", process.Name);
        }
        catch (Exception ex)
        {
            DiagnosisStatus = Maus.Core.Diagnostics.ErrorText.For(ex);
        }

        await SampleProcessesAsync();
    }

    private async Task DiagnoseAsync()
    {
        if (IsDiagnosing)
        {
            return;
        }

        IsDiagnosing = true;
        var asked = DateTimeOffset.Now;
        _missedInDiagnosis = 0;
        string?[] end;
        ProcessList.Causes.Clear();
        LastRestartText = string.Empty;
        FirstStep = null;
        OnPropertyChanged(nameof(HasCauses));
        ShowTestSeen(TestSeen?.Invoke());

        // Une lecture d'appoint, déjà à l'écran pendant la minute.
        var restart = ReadLastRestartAsync();
        try
        {
            await RefreshActivityAsync();
            var started = DateTimeOffset.Now;
            for (var second = 60; second > 0; second--)
            {
                DiagnosisStatus = T("Mesure en cours : encore {0} s. Utilisez votre PC normalement pendant ce temps.", second);
                await Task.Delay(DiagnosisStep);
            }

            // Les mesures de cette minute seulement : la première a pu être prise avant le début du compte à rebours.
            var (samples, ended, missed) = (_diagnosisSamples.Where(s => s.At >= started).ToList(), DateTimeOffset.Now, _missedInDiagnosis);
            var processes = _processesReadAt >= asked ? _lastProcesses : [];
            IReadOnlyList<ProcessSample>[] readings = [.. _diagnosisProcesses];
            var services = await ReadServiceLinesWithinAsync(processes, _processesListedAt, TimeSpan.FromSeconds(3));
            var causes = SlownessDiagnosis.Analyze(samples, processes, _catalog, Live.CpuMaxC, endedAt: ended,
                processReadings: readings, logicalProcessors: Environment.ProcessorCount, ownPid: Environment.ProcessId, services: services);
            var share = causes.Any(c => c.Kind == SlownessKind.Memory) && processes.Count > 0 ? await ReadMemoryShareAsync(processes) : null;
            foreach (var cause in causes)
            {
                var part = cause.Kind == SlownessKind.Memory ? share : null;
                var startup = part is { WithWindows.Count: > 0 } or { Beside.Count: > 0 };
                ProcessList.Causes.Add(new CauseViewModel(cause.Title, ShownText.For(cause.Explanation)!, SeeFindingsOf(cause.ModuleId), OpenFindingsOf(cause.ModuleId))
                {
                    Programs = ShownText.WithSignsKept(string.Join(Environment.NewLine, part?.Lines ?? []))!,
                    Startup = startup ? SeeFindingsOf(StartupModuleId) : string.Empty,
                    OpenStartup = startup ? OpenFindingsOf(StartupModuleId) : null,
                });
            }

            FirstStep = SlowPcAnswer.FirstStep(_testSeen, causes);
            OnPropertyChanged(nameof(HasCauses));
            await restart;

            var ending = T("Diagnostic terminé : voici les causes principales, de la plus importante à la moins importante.")
                + (SlownessDiagnosis.IncompleteNote(samples, ended) is { } incomplete ? " " + incomplete : string.Empty)
                + (missed > 0 ? " " + T("Mesures ratées, absentes du bilan : {0}.", missed) : string.Empty)
                + (SlownessDiagnosis.UnreadGraphicsNote(samples) is { } unread ? " " + unread : string.Empty);
            DiagnosisStatus = ending + " " + SlownessDiagnosis.ThresholdNote;

            // Pour le lecteur d'écran, le nom de chaque cause : les explications et les seuils se lisent sur la page.
            end = [ending, FirstStep is null ? null : Ui.SlowPcFirstStep + ". " + FirstStepText, .. causes.Select(c => c.Title)];
        }
        catch (Exception ex)
        {
            DiagnosisStatus = T("Le diagnostic n'a pas pu aboutir : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
            end = [DiagnosisStatus];
        }
        finally
        {
            IsDiagnosing = false;
            _diagnosisSamples.Clear();
            _diagnosisProcesses.Clear();
            await RefreshActivityAsync();
        }

        SayEnd(end);
    }

    private Task<bool> RunCpuTestAsync() => RunCpuTestAsync(confirmed: false);

    /// <param name="confirmed">Déjà annoncé et accepté avec le reste du test long : la question n'est pas reposée.</param>
    /// <returns><c>true</c> si le test est allé au bout sans trouver d'erreur, même si le journal matériel n'a pas pu être lu.</returns>
    private async Task<bool> RunCpuTestAsync(bool confirmed)
    {
        if (Busy)
        {
            return false;
        }

        await SampleBeforeTestAsync();
        var duration = CpuDuration.Value;
        var mode = CpuMode.Value;
        if (!confirmed && !Ask(T("Lancer le test du processeur ?"), Maus.Core.Reporting.ConfirmationText.Build(CpuTestNotice() + HeavyWarning(CpuMode) + TemperatureCaveat(), reminder: Maus.Core.Legal.Disclaimer.TestReminder)))
        {
            return false;
        }

        var clean = false;
        await RunGuardedTestAsync(TestTrace.Cpu, status => CpuStatus = status, async cancellationToken =>
        {
            CpuStatus = T("Test en cours…");
            var onBattery = ReadBattery().OnBattery;
            var started = DateTimeOffset.Now;
            var progress = new Progress<CpuTestProgress>(p =>
            {
                CpuProgress = Math.Min(100, 100 * p.Elapsed.TotalSeconds / duration.TotalSeconds);
                CpuStatus = T("{0:0} s · {1} tours vérifiés · {2} erreur(s)", p.Elapsed.TotalSeconds, p.Rounds, p.Errors);
            });
            var result = await RunCpuLoad(new CpuTestOptions(duration, Environment.ProcessorCount, mode), progress, _watchdog.AbortReason, cancellationToken);
            CpuProgress = result.Aborted ? CpuProgress : 100;

            // Lu avant de garder le score : celui d'un test avec une erreur matérielle ne sert ni à la courbe ni aux comparaisons.
            var noted = await Task.Run(() => ReadHardwareErrors(started));
            var previous = ScoreHistory.Load();
            // Un score par type de charge : ils ne se comparent pas entre eux. Durée et alimentation comptent aussi ; chargeur branché
            // ou débranché pendant le test : l'alimentation reste inconnue.
            var entry = new BenchmarkEntry(ScoreTrends.CpuKind(mode), result.Score, result.Stable && noted is not { Processor: > 0 }, DateTimeOffset.Now,
                Duration: duration, OnBattery: ReadBattery().OnBattery == onBattery ? onBattery : null);
            if (!result.Aborted && result.Verified)
            {
                SaveScore(entry);
            }

            var comparison = BenchmarkHistory.CompareToPrevious(previous, entry) is { } delta
                ? " " + T("({0:+0.0;-0.0;0} % par rapport à vos mesures précédentes)", delta)
                : previous.Any(e => e.Kind == entry.Kind && e.Stable) ? " " + BenchmarkHistory.NotComparedNote(entry) : string.Empty;

            // « Tout tester » annonce ces erreurs une seule fois, à la fin ou à son arrêt, pour tous ses tests.
            var hardwareErrors = _seriesConfirmed ? new WheaCount(0, 0) : noted;
            var (outcome, text) = CpuVerdict(result, hardwareErrors, comparison);
            Report(outcome, errorsFound: result.Errors > 0 || HasErrors(hardwareErrors));
            CpuStatus = text;
            clean = result.Stable && !HasErrors(hardwareErrors);
        }, crashLabel: "atelier : test du processeur");
        return clean;
    }

    /// <summary>
    /// Verdict du test du processeur, avec les règles du test cœur par cœur (<see cref="CoreCycleVerdict"/>) : une erreur matérielle notée
    /// par Windows pendant le test est un problème, celle de la liaison PCI Express se dit à part ; journal illisible : ni réussite ni problème.
    /// </summary>
    /// <param name="hardwareErrors"><c>null</c> si le journal n'a pas pu être lu.</param>
    /// <param name="comparison">Écart avec les mesures précédentes, précédé d'une espace ; vide s'il n'y en a pas.</param>
    internal static (TestOutcome Outcome, string Text) CpuVerdict(CpuTestResult result, WheaCount? hardwareErrors, string comparison = "")
    {
        ArgumentNullException.ThrowIfNull(result);

        var note = HardwareErrorsNote(hardwareErrors);
        if (result.Aborted)
        {
            return (TestOutcome.Stopped, T("Test interrompu : {0}", result.AbortReason) + ErrorsBeforeStop(result.Errors) + note);
        }

        if (!result.Verified)
        {
            return (HasErrors(hardwareErrors) ? TestOutcome.Problem : TestOutcome.Incomplete, T("Le test n'a rien vérifié (durée trop courte, ou arrêt dès le début) : pas de verdict.") + note);
        }

        if (!result.Stable)
        {
            return (TestOutcome.Problem, T("INSTABLE : {0} erreur(s) de calcul. Revenez aux réglages d'origine du BIOS (overclocking, tension) et vérifiez le refroidissement.", result.Errors) + note);
        }

        var instructions = " " + T("Instructions : {0}", CpuStress.Instructions(result.Mode)) + ".";
        if (hardwareErrors is not null && !HasErrors(hardwareErrors))
        {
            return (TestOutcome.Good, T("Stable : aucune erreur de calcul en {0:0} s. Score : {1:0.0} tours par seconde.", result.Duration.TotalSeconds, result.Score) + comparison + instructions);
        }

        return (hardwareErrors is null ? TestOutcome.Incomplete : TestOutcome.Problem,
            T("Aucune erreur de calcul en {0:0} s.", result.Duration.TotalSeconds) + note + HardwareErrorsAdvice(hardwareErrors)
                + " " + T("Score : {0:0.0} tours par seconde.", result.Score) + comparison + instructions);
    }

    /// <summary>Ce que fait le test du processeur : le même texte, seul ou dans la confirmation du test long.</summary>
    private string CpuTestNotice() =>
        T("Tous les cœurs vont travailler à 100 % pendant {0} : le PC chauffera et ses ventilateurs accéléreront. Le test s'arrête tout seul si une température dangereuse est atteinte, et à tout moment avec « Arrêter le test ».", CpuDuration.Label);

    /// <summary>Ce que fait le test cœur par cœur, avec le risque de gel : le même texte, seul ou dans la confirmation du test long.</summary>
    private static string CoreTestNotice(int cores, TestOption<TimeSpan> duration) =>
        T("MAUS va faire travailler les {0} cœurs un par un, à leur fréquence maximale, avec des à-coups et des pauses, pendant {1}. Si le PC gèle ou redémarre, c'est que le réglage du cœur testé est trop bas : MAUS vous dira lequel au prochain lancement. Enregistrez votre travail avant de commencer.", cores, duration.Label);

    private async Task RunRamTestAsync()
    {
        if (Busy)
        {
            return;
        }

        await SampleBeforeTestAsync();
        if (Live.Samples.LastOrDefault() is not { MemoryTotalBytes: { } total, MemoryUsedBytes: { } used } sample
            || DateTimeOffset.Now - sample.At > TimeSpan.FromMinutes(1))
        {
            RamStatus = T("MAUS n'a pas pu mesurer la mémoire libre : le test n'est pas lancé. Réessayez dans quelques secondes.");
            return;
        }

        var available = total - used;
        var maximum = MemoryTest.MaximumBytes(Math.Min(available, WindowsSensorSource.AvailableCommitBytes() ?? available), total);
        var bytes = RamSize.Value switch
        {
            0 => maximum,
            < 0 => Math.Min(MemoryTest.SuggestedBytes(available), maximum),
            _ => Math.Min(RamSize.Value, maximum),
        };
        var duration = RamDuration;
        var notice = T("MAUS va écrire puis relire des motifs sur {0:0.0} Go de mémoire. Fermez vos jeux et programmes lourds pendant le test ; il s'arrête à tout moment avec « Arrêter le test ».", bytes / 1073741824.0)
            + (duration.Value > TimeSpan.Zero ? LongRamNotice(duration.Label, everything: bytes == maximum) + SleepCaveat(duration.Value) + TemperatureCaveat() : string.Empty);
        if (!Ask(T("Lancer le test de la mémoire vive ?"), Maus.Core.Reporting.ConfirmationText.Build(notice, reminder: Maus.Core.Legal.Disclaimer.TestReminder)))
        {
            return;
        }

        await RunGuardedTestAsync(TestTrace.Ram, status => RamStatus = status, async cancellationToken =>
        {
            RamStatus = T("Test en cours…");
            var started = DateTimeOffset.Now;
            var progress = new Progress<MemoryTestProgress>(p =>
            {
                RamProgress = p.Percent;
                RamStatus = (duration.Value > TimeSpan.Zero ? T("Passage {0}", p.Pass) + " · " : string.Empty)
                    + T("{0} · {1:0} % · {2} erreur(s)", p.Step, p.Percent, p.Errors);
            });
            var result = await RunMemoryLoad(new MemoryTestOptions(bytes) { Duration = duration.Value }, progress, _watchdog.AbortReason, cancellationToken);
            RamProgress = result.Aborted ? RamProgress : 100;

            // Lu avant de garder le score, comme pour le processeur.
            var noted = await Task.Run(() => ReadHardwareErrors(started));
            if (!result.Aborted && result.Verified && result.CopyGigabytesPerSecond is { } speed)
            {
                SaveScore(new BenchmarkEntry("ram", speed, result.Stable && noted is not { Processor: > 0 }, DateTimeOffset.Now,
                    result.LatencyNanoseconds?.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));
            }

            // « Tout tester » annonce ces erreurs une seule fois, à la fin ou à son arrêt, pour tous ses tests.
            var hardwareErrors = _seriesConfirmed ? new WheaCount(0, 0) : noted;
            var (outcome, text) = MemoryVerdict(result, hardwareErrors);
            Report(outcome, errorsFound: result.Errors > 0 || HasErrors(hardwareErrors));
            RamStatus = text;
        }, failure: ex => ex is OutOfMemoryException
            ? T("Windows n'a pas pu réserver cette quantité de mémoire : fermez des applications ou choisissez une quantité plus petite.")
            : null);
    }

    /// <summary>Ce qu'un test de plusieurs heures a de particulier, dit avant de le lancer.</summary>
    /// <param name="everything">Toute la mémoire libre est prise : le PC n'en a presque plus pour le reste.</param>
    internal static string LongRamNotice(string duration, bool everything) =>
        Environment.NewLine + Environment.NewLine
        + T("Durée choisie : {0}, puis le temps de finir le passage en cours. Le test s'arrête plus tôt s'il trouve une erreur : une seule montre déjà un problème.", duration)
        + (everything ? " " + T("Il ne laisse presque pas de mémoire libre : ne vous servez pas du PC pendant ce temps.") : string.Empty)
        + " " + T("Si Windows redémarre le PC avant la fin, pour une mise à jour par exemple, le test est perdu, sans résultat : relancez-le.");

    /// <summary>
    /// Verdict du test de la mémoire vive, avec les règles du test du processeur (<see cref="CpuVerdict"/>) : une erreur matérielle notée
    /// par Windows pendant le test est un problème, même si toutes les valeurs relues sont justes ; journal illisible : ni réussite ni problème.
    /// </summary>
    /// <param name="hardwareErrors"><c>null</c> si le journal n'a pas pu être lu.</param>
    internal static (TestOutcome Outcome, string Text) MemoryVerdict(MemoryTestResult result, WheaCount? hardwareErrors)
    {
        ArgumentNullException.ThrowIfNull(result);

        var note = HardwareErrorsNote(hardwareErrors);
        if (result.Aborted)
        {
            return (TestOutcome.Stopped, (result.AbortReason is { } reason ? T("Test interrompu : {0}", reason) : T("Test interrompu.")) + ErrorsBeforeStop(result.Errors)
                + (result is { Errors: 0, Passes: > 1 } && !HasErrors(hardwareErrors) ? " " + T("{0} passages complets sans erreur avant l'arrêt.", result.Passes) : string.Empty) + note);
        }

        if (!result.Verified)
        {
            return (HasErrors(hardwareErrors) ? TestOutcome.Problem : TestOutcome.Incomplete, T("Le test n'a rien vérifié (durée trop courte, ou arrêt dès le début) : pas de verdict.") + note);
        }

        if (!result.Stable)
        {
            return (TestOutcome.Problem, T("ERREURS : {0} valeur(s) relue(s) différente(s). Revenez au profil mémoire d'origine dans le BIOS (voir Module 10), puis refaites le test ; si les erreurs restent, une barrette est probablement défaillante.", result.Errors)
                + (result.Passes > 1 ? " " + T("Elles sont apparues au passage {0}, après {1} : les passages d'avant n'en montraient aucune.", result.Passes, FormatDuration(result.Duration)) : string.Empty) + note);
        }

        if (HasErrors(hardwareErrors))
        {
            return (TestOutcome.Problem, T("Toutes les valeurs relues sur {0:0.0} Go sont justes, mais Windows a noté des erreurs matérielles.", result.TestedBytes / 1073741824.0) + note + HardwareErrorsAdvice(hardwareErrors));
        }

        return (hardwareErrors is null ? TestOutcome.Incomplete : TestOutcome.Good,
            (result.Passes > 1
                    ? T("Aucune erreur sur {0:0.0} Go, en {1} passages et {2}.", result.TestedBytes / 1073741824.0, result.Passes, FormatDuration(result.Duration))
                    : T("Aucune erreur sur {0:0.0} Go.", result.TestedBytes / 1073741824.0))
                + " " + (result is { CopyGigabytesPerSecond: { } copy, LatencyNanoseconds: { } latency }
                    ? T("Débit de copie : {0:0.0} Go/s · latence : {1:0.0} ns. Copie par un seul cœur, comptée une fois : à comparer seulement à vos mesures précédentes.", copy, latency)
                    : T("Le débit de copie et la latence n'ont pas pu être mesurés."))
                + " " + T("(Un test sous Windows ne couvre pas la mémoire déjà utilisée, et un réglage poussé, comme un profil XMP ou EXPO, peut ne montrer d'erreur qu'après des heures : une erreur est un signal fort, l'absence d'erreur n'est pas une preuve absolue. Le Diagnostic de mémoire Windows, lancé au redémarrage, teste toute la mémoire.)")
                + (hardwareErrors is null ? HardwareErrorsAdvice(null) : string.Empty));
    }

    /// <summary>
    /// Message d'un test resté inachevé. Un gel finit toujours par un redémarrage : si le PC n'a pas redémarré depuis le début
    /// du test, c'est MAUS qui s'est fermé, et cela ne dit rien du réglage.
    /// </summary>
    /// <param name="trace">Trace du test inachevé ; <c>null</c> s'il n'y en a pas.</param>
    /// <param name="restarted">Ce que <see cref="CoreTestCheckpoint.RestartedSince"/> a répondu ; <c>null</c> : rien ne le dit, l'avis non plus.</param>
    internal static string? DescribeCrash(CoreTestCheckpoint? trace, bool? restarted) => trace switch
    {
        null => null,
        _ when restarted is null => T("Le dernier test, lancé le {0:g}, ne s'est pas terminé. L'horloge du PC a changé depuis : MAUS ne peut pas dire si le PC a redémarré.", trace.StartedAt.ToLocalTime())
            + " " + T("S'il a gelé ou redémarré pendant ce test, un réglage poussé (overclocking, undervolt, Curve Optimizer, profil XMP ou EXPO) est peut-être en cause : revenez au réglage d'origine, puis refaites le test."),
        _ when restarted == false => T("Le dernier test, lancé le {0:g}, ne s'est pas terminé : MAUS s'est fermé pendant le test, sans que le PC redémarre. Cela ne dit rien de vos réglages.", trace.StartedAt.ToLocalTime()),
        { Test: { } test } => CrashedTest(test) is (var name, var advice)
            ? T("Le dernier test ({0}), lancé le {1:g}, s'est arrêté brutalement : le PC a gelé ou redémarré.", name, trace.StartedAt.ToLocalTime()) + " " + advice
                + " " + T("Si le courant a été coupé, ou si vous avez éteint le PC vous-même, refaites simplement le test.")
            : null,
        { Phase: 2 } => T("Le dernier programme complet, lancé le {0:g}, s'est arrêté brutalement pendant la phase des transitoires (tous les cœurs chargés puis arrêtés en même temps) : le PC a gelé ou redémarré. Le réglage global est trop bas pour les brusques variations de charge : remontez l'ensemble du Curve Optimizer de 2 ou 3 points (ou réduisez l'undervolt), puis refaites le programme.", trace.StartedAt.ToLocalTime()),
        { Phase: 1 } => T("Le dernier programme complet, lancé le {0:g}, s'est arrêté brutalement pendant la phase cœur par cœur, sur le cœur {1} : le PC a gelé ou redémarré. Le réglage de ce cœur (Curve Optimizer ou undervolt) est probablement trop bas : remontez-le de 2 ou 3 points (par exemple de −15 à −12), puis refaites le programme.", trace.StartedAt.ToLocalTime(), trace.Core),
        _ => T("Le dernier test cœur par cœur, lancé le {0:g}, s'est arrêté brutalement pendant le cœur {1} : le PC a gelé ou redémarré. Le réglage de ce cœur (Curve Optimizer ou undervolt) est probablement trop bas : remontez-le de 2 ou 3 points (par exemple de −15 à −12), puis refaites le test.", trace.StartedAt.ToLocalTime(), trace.Core),
    };

    /// <summary>Titre du bandeau : le PC n'a gelé que s'il a redémarré depuis le début du test, comme dans <see cref="DescribeCrash"/>.</summary>
    internal static string CrashTitleOf(bool? restarted) => restarted switch
    {
        null => T("Le dernier test ne s'est pas terminé"),
        false => T("MAUS s'est fermé pendant le dernier test"),
        true => Ui.CrashTitle,
    };

    /// <summary>
    /// Nom affiché du test et conseil propre à ce qu'il charge : le Curve Optimizer ne concerne que les tests de cœurs.
    /// <c>null</c> si la trace nomme un test inconnu : aucune explication plutôt qu'une fausse.
    /// </summary>
    private static (string Name, string Advice)? CrashedTest(string test)
    {
        var cpu = T("Le processeur n'a peut-être pas tenu la charge : revenez aux réglages d'origine du BIOS si vous les avez changés (overclocking, tension), et vérifiez le refroidissement et l'alimentation.");
        var disk = T("MAUS ne peut pas dire ce qui est en cause. Lancez un audit pour voir l'état de vos disques, et gardez une sauvegarde à jour de vos fichiers.");
        return test switch
        {
            TestTrace.Cpu => (T("Processeur"), cpu),
            TestTrace.Cooling => (T("Refroidissement"), cpu),
            TestTrace.Ram => (T("Mémoire vive"), T("La mémoire vive est peut-être en cause : si un profil XMP ou EXPO est activé, revenez au profil mémoire d'origine dans le BIOS, puis refaites le test.")),
            TestTrace.Vram => (T("Mémoire vidéo"), T("La carte graphique, son pilote ou l'alimentation sont peut-être en cause : revenez aux fréquences d'origine de la carte si vous les avez changées, vérifiez sa température, puis refaites le test.")),
            TestTrace.Combined => (T("Charge combinée"), T("Le processeur, la carte graphique ou l'alimentation n'ont peut-être pas tenu la charge : revenez aux réglages d'origine si vous les avez changés, et vérifiez le refroidissement.")),
            TestTrace.Disk => (T("Disque"), disk),
            TestTrace.Usb => (T("Clé USB : vraie capacité"), disk),
            _ => null,
        };
    }

    private Task RunCoreTestAsync() => RunCoreTestAsync(CoreDuration, confirmed: false);

    /// <param name="duration">Durée du test ; celle choisie par l'utilisateur ne change pas.</param>
    /// <param name="confirmed">Déjà annoncé et accepté avec le reste du test long : la question n'est pas reposée.</param>
    private async Task RunCoreTestAsync(TestOption<TimeSpan> duration, bool confirmed)
    {
        if (Busy)
        {
            return;
        }

        // Occupé dès le clic : la lecture des cœurs et la confirmation prennent du temps, aucun autre test ne doit partir.
        await WithPreparingAsync(() => CoreTestAsync(duration, confirmed));
    }

    private async Task CoreTestAsync(TestOption<TimeSpan> duration, bool confirmed)
    {
        if (await ReadCoresAsync(status => CoreStatus = status) is not { } cores)
        {
            return;
        }

        // Mesure fraîche : ce que la confirmation dit de l'arrêt sur la chaleur en dépend.
        await SampleLiveAsync();
        var plan = CoreCycleTest.Plan(duration.Value, cores.Count) with { Load = CoreMode.Value };
        if (!confirmed && !_confirm(T("Lancer le test cœur par cœur ?"), Maus.Core.Reporting.ConfirmationText.Build(CoreTestNotice(cores.Count, duration) + HeavyWarning(CoreMode) + SleepCaveat(duration.Value) + TemperatureCaveat(), reminder: Maus.Core.Legal.Disclaimer.TestReminder)))
        {
            return;
        }

        await RunGuardedTestAsync(null, status => CoreStatus = status, async cancellationToken =>
        {
            CoreChips.Clear();
            var name = CoreNamer(cores);
            CoreStatus = T("Test en cours…");
            var progress = new Progress<CoreCycleProgress>(p =>
            {
                CoreProgress = p.Percent;
                CoreStatus = T("{0} ({1}/{2}) · {3} · {4:0} % · {5} cœur(s) en erreur", name(p.Core), p.Position + 1, p.CoreCount, p.Phase, p.Percent, p.FailedCores);
            });
            WheaCount? hardwareErrors = null;
            var result = await RunCoreCycle(_topology, Checkpoint, plan, progress, _watchdog.AbortReason, since => (hardwareErrors = ReadHardwareErrors(since))?.Processor, cancellationToken);
            CoreProgress = result.Aborted ? CoreProgress : 100;
            AddCoreChips(result.Cores, name);
            var failing = result.Cores.Where(c => !c.Stable).Select(c => name(c.Core)).ToList();
            var whea = HardwareErrorsNote(hardwareErrors);
            var pinning = result.Cores.Any(c => !c.Pinned) ? " " + T("Windows a refusé de fixer le test sur certains cœurs : le résultat par cœur est moins fiable.") : string.Empty;
            Report(CoreCycleVerdict(result, hardwareErrors?.PciExpress ?? 0), errorsFound: failing.Count > 0 || HasErrors(hardwareErrors));
            CoreStatus = result.Aborted
                ? T("Test interrompu : {0}", result.AbortReason)
                    + (failing.Count > 0 ? " " + T("Cœur(s) instable(s) trouvé(s) avant l'arrêt : {0}.", string.Join(", ", failing)) : string.Empty) + whea
                : failing.Count > 0
                    ? T("Cœur(s) instable(s) : {0}. Remontez le Curve Optimizer de ce(s) cœur(s) de 2 ou 3 points (par exemple de −15 à −12) ou réduisez l'undervolt, puis refaites le test. Si rien ne change, revenez aux réglages d'origine du BIOS.", string.Join(", ", failing)) + whea + pinning
                    : ProcessorErrors(result.WheaEvents, hardwareErrors) > 0
                        ? T("Aucune erreur de calcul, mais le processeur a signalé des erreurs matérielles.") + whea + " " + T("Remontez légèrement le Curve Optimizer ou l'undervolt, puis refaites le test.")
                        : result.Untested.Count > 0
                            ? T("Aucune erreur sur les cœurs testés, mais {0} cœur(s) n'ont pas été testés ({1}) : le test était trop court pour faire le tour. Allongez-le avant de conclure.", result.Untested.Count, string.Join(", ", result.Untested.Select(name))) + whea + pinning
                            : result.WheaEvents is null
                                ? T("Aucune erreur de calcul ni gel sur {0} cœur(s).", result.Cores.Count) + " " + T("Le journal des erreurs matérielles (WHEA) n'a pas pu être lu : regardez-le dans l'Observateur d'événements avant de conclure.") + pinning
                                : (HasErrors(hardwareErrors)
                                    ? T("Aucune erreur de calcul ni gel sur {0} cœur(s).", result.Cores.Count) + whea
                                    : T("Tous les cœurs ont tenu : {0} cœur(s), aucune erreur de calcul, aucun gel, aucune erreur matérielle WHEA.", result.Cores.Count)) + pinning + " "
                                    + T("Pour valider un réglage, laissez tourner au moins 20 minutes (idéalement une nuit), puis utilisez le PC normalement quelques jours : certains gels n'arrivent qu'au repos.");
        });
    }

    private static bool HasErrors(WheaCount? count) => count is { Processor: > 0 } or { PciExpress: > 0 };

    /// <summary>Erreurs matérielles qui mettent en cause le processeur : celles que Windows attribue à la mémoire vive n'en sont pas.</summary>
    private static int ProcessorErrors(int? events, WheaCount? count) => (events ?? 0) - (count?.Memory ?? 0);

    /// <summary>Erreurs matérielles notées par Windows pendant un test, chaque origine avec ce qu'il faut vérifier ; vide s'il n'y en a pas.</summary>
    internal static string HardwareErrorsNote(WheaCount? count)
    {
        var processor = ProcessorErrors(count?.Processor, count);
        return (processor > 0 ? " " + T("{0} erreur(s) matérielle(s) WHEA pendant le test : même sans plantage, le processeur est à la limite.", processor) : string.Empty)
            + (count is { Memory: > 0 } ? " " + T("{0} erreur(s) de la mémoire vive notée(s) par Windows pendant le test : c'est la mémoire qui est à vérifier. Si un profil XMP ou EXPO est activé, revenez au profil mémoire d'origine dans le BIOS, puis refaites le test ; si les erreurs reviennent, une barrette est peut-être défaillante.", count.Memory) : string.Empty)
            + (count is { PciExpress: > 0 } ? " " + T("{0} erreur(s) matérielle(s) sur la liaison PCI Express pendant le test : une carte, un SSD ou un câble peut être en cause.", count.PciExpress) : string.Empty);
    }

    /// <summary>
    /// Que faire après un test sans erreur de calcul : revenir aux réglages d'origine si le processeur est en cause, ou regarder le journal
    /// s'il n'a pas pu être lu. La mémoire vive et la liaison PCI Express ont déjà leur conseil dans <see cref="HardwareErrorsNote"/>.
    /// </summary>
    private static string HardwareErrorsAdvice(WheaCount? count) => count is null
        ? " " + T("Le journal des erreurs matérielles (WHEA) n'a pas pu être lu : regardez-le dans l'Observateur d'événements avant de conclure.")
        : ProcessorErrors(count.Processor, count) > 0
            ? " " + T("Revenez aux réglages d'origine du BIOS si vous les avez changés (overclocking, tension), vérifiez le refroidissement, puis refaites le test.")
            : string.Empty;

    /// <summary>Lit la liste des cartes graphiques ; une lecture déjà en route est attendue, pas doublée.</summary>
    private Task LoadGpuAdaptersAsync() =>
        _gpuAdaptersReading is { IsCompleted: false } reading ? reading : _gpuAdaptersReading = ReadGpuAdaptersAsync();

    private async Task ReadGpuAdaptersAsync()
    {
        _gpuAdaptersLoaded = true;
        _noDedicatedGpu = false;
        try
        {
            var adapters = await Task.Run(_gpuProvider.Adapters);
            VramAdapters.Clear();
            foreach (var adapter in adapters.Where(a => a.DedicatedBytes >= 512L << 20).OrderByDescending(a => a.DedicatedBytes))
            {
                VramAdapters.Add(new(T("{0} · {1:0.#} Go", adapter.Name, adapter.DedicatedBytes / 1073741824.0), adapter));
            }

            VramAdapter = VramAdapters.FirstOrDefault();
            _noDedicatedGpu = VramAdapters.Count == 0;
            _noCardReason = _noDedicatedGpu
                ? T("Aucune carte graphique avec de la mémoire dédiée : une puce graphique intégrée utilise la mémoire vive, déjà couverte par le test de la RAM.")
                : string.Empty;
        }
        catch (Exception ex)
        {
            // Un échec passager (pilote graphique qui redémarre) : la liste sera relue au prochain passage sur la page.
            _gpuAdaptersLoaded = false;
            _noCardReason = T("Direct3D ne répond pas sur ce PC : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
        }

        if (!_vramTested)
        {
            VramStatus = _noCardReason;
        }
    }

    /// <summary>Mémoire vidéo encore libre ; <c>null</c> si elle n'est pas connue, ou si Direct3D ne répond pas : le test le dira lui-même.</summary>
    private long? AvailableVideoMemory(GpuAdapterInfo adapter)
    {
        try
        {
            return _gpuProvider.AvailableBytes(adapter);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("mémoire vidéo libre illisible (" + ex.GetType().Name + ")");
            return null;
        }
    }

    /// <summary>Un refus de la carte n'est pas un arrêt voulu : le test est incomplet, et le bilan passe au test suivant.</summary>
    internal static TestOutcome VramOutcome(VramTestResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.Refused ? (result.Errors > 0 ? TestOutcome.Problem : TestOutcome.Incomplete)
            : result.Aborted ? TestOutcome.Stopped
            : !result.Verified ? TestOutcome.Incomplete
            : result.Stable ? TestOutcome.Good : TestOutcome.Problem;
    }

    private async Task RunVramTestAsync()
    {
        if (Busy)
        {
            return;
        }

        // Liste pas encore lue (carte lente à répondre, bilan parti tout de suite) : relue ici, comme pour les disques.
        if (VramAdapter is null)
        {
            await WithPreparingAsync(LoadGpuAdaptersAsync);
        }

        if (VramAdapter is not { Value: var adapter })
        {
            // Test demandé, mais impossible : la raison (aucune carte à mémoire dédiée, ou Direct3D qui ne répond pas) remplace le résultat d'avant.
            _vramTested = false;
            VramStatus = _noCardReason;
            return;
        }

        // Avant la question : ce qu'elle dit de l'arrêt sur la chaleur de la carte dépend de cette mesure.
        await SampleBeforeTestAsync();
        var maximum = VramTest.MaximumBytes(adapter.DedicatedBytes, AvailableVideoMemory(adapter));
        var bytes = VramSize.Value switch
        {
            0 => maximum,
            < 0 => Math.Min(VramTest.SuggestedBytes(adapter.DedicatedBytes), maximum),
            _ => Math.Min(VramSize.Value, maximum),
        };
        if (!Ask(T("Lancer le test de la mémoire vidéo ?"), Maus.Core.Reporting.ConfirmationText.Build(T("MAUS va écrire puis relire des motifs sur {0:0.0} Go de la mémoire de « {1} ». Fermez vos jeux et applications 3D pendant le test ; il s'arrête à tout moment avec « Arrêter le test ».", bytes / 1073741824.0, adapter.Name) + GraphicsCaveat(adapter.Name), reminder: Maus.Core.Legal.Disclaimer.TestReminder)))
        {
            return;
        }

        _vramTested = true;
        await RunGuardedTestAsync(TestTrace.Vram, status => VramStatus = status, async cancellationToken =>
        {
            VramStatus = T("Test en cours…");
            var progress = new Progress<VramTestProgress>(p =>
            {
                VramProgress = p.Percent;
                VramStatus = T("{0} · {1:0} % · {2} erreur(s)", p.Step, p.Percent, p.Errors);
            });
            var result = await VramTest.RunAsync(_gpuProvider, adapter, new VramTestOptions(bytes), progress, _watchdog.AbortReason, cancellationToken);
            VramProgress = result.Aborted ? VramProgress : 100;
            if (!result.Aborted && result.Verified)
            {
                SaveScore(new BenchmarkEntry(ScoreTrends.VramKind(adapter.Name), result.ReadbackGigabytesPerSecond ?? 0, result.Stable, DateTimeOffset.Now, adapter.Name));
            }

            Report(VramOutcome(result), errorsFound: result.Errors > 0);
            VramStatus = result.Aborted
                ? T("Test interrompu : {0}", result.AbortReason) + ErrorsBeforeStop(result.Errors)
                : !result.Verified
                    ? T("Le test n'a rien vérifié (durée trop courte, ou arrêt dès le début) : pas de verdict.")
                : result.Stable
                    ? T("Aucune erreur sur {0:0.0} Go de mémoire vidéo. Débit de relecture vers le processeur : {1:0.0} Go/s.", result.TestedBytes / 1073741824.0, result.ReadbackGigabytesPerSecond)
                        + (result.CardWasFull ? " " + T("La carte n'avait plus de place libre : seule la mémoire disponible a été testée.") : string.Empty)
                        + " " + T("(La mémoire déjà utilisée par l'affichage n'est pas couverte : une erreur est un signal fort, l'absence d'erreur n'est pas une preuve absolue.)")
                    : T("ERREURS : {0} valeur(s) relue(s) différente(s) dans la mémoire vidéo. Revenez aux fréquences d'origine de la carte (logiciel d'overclocking, voir Module 15), vérifiez sa température, puis refaites le test ; si les erreurs restent, la carte est probablement défaillante.", result.Errors);
        }, failure: ex => T("Direct3D ne répond pas sur ce PC : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)), graphics: true);
    }

    /// <summary>
    /// Déroulé commun d'un test, après sa confirmation : démarrage (chien de garde compris), erreur affichée à la place du verdict
    /// (dans la carte du test et en haut de la page), et fin du test quoi qu'il arrive. <paramref name="failure"/> donne un message propre à ce test, <c>null</c> pour le message commun.
    /// <paramref name="test"/> : voir <see cref="StartTestAsync"/>.
    /// </summary>
    private async Task RunGuardedTestAsync(string? test, Action<string> status, Func<CancellationToken, Task> body, string? crashLabel = null, Func<Exception, string?>? failure = null, bool graphics = false)
    {
        using var cancellation = new CancellationTokenSource();
        try
        {
            await StartTestAsync(cancellation, test, graphics);
            await body(cancellation.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (crashLabel is not null)
            {
                Maus.Core.Diagnostics.CrashLog.Write(ex, crashLabel);
            }

            var text = failure?.Invoke(ex) ?? T("Le test n'a pas pu se dérouler : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
            status(text);
            ReportFailure(text);
        }
        finally
        {
            // Une charge restée en route après une erreur (charge combinée) : arrêtée, plus rien ne la surveillerait.
            cancellation.Cancel();
            await StopTestAsync();
        }
    }

    /// <summary>Occupé pendant toute la préparation d'un test : aucun autre ne doit partir.</summary>
    private async Task WithPreparingAsync(Func<Task> prepare)
    {
        SetPreparing(true);
        try
        {
            await prepare();
        }
        finally
        {
            SetPreparing(false);
        }
    }

    /// <summary>Cœurs du processeur, ou <c>null</c> si Windows ne les décrit pas : <paramref name="status"/> dit alors pourquoi.</summary>
    private async Task<IReadOnlyList<CpuCore>?> ReadCoresAsync(Action<string> status)
    {
        try
        {
            var cores = await Task.Run(_topology.Cores);
            if (cores.Count > 0)
            {
                return cores;
            }

            status(T("Windows n'a pas décrit les cœurs du processeur : le test cœur par cœur est impossible sur ce PC."));
        }
        catch (Exception ex)
        {
            status(T("Le test n'a pas pu se dérouler : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
        }

        return null;
    }

    /// <summary>Une pastille par cœur : figé, en erreur, stable ou non testé.</summary>
    private void AddCoreChips(IEnumerable<CoreVerdict> verdicts, Func<int, string> name)
    {
        foreach (var verdict in verdicts)
        {
            CoreChips.Add(new CoreChipViewModel(
                verdict.Froze ? T("{0} · figé", name(verdict.Core))
                    : verdict.Errors > 0 ? T("{0} · {1} erreur(s)", name(verdict.Core), verdict.Errors)
                    : verdict.Rounds > 0 ? T("{0} · stable", name(verdict.Core)) : name(verdict.Core),
                verdict.Froze || verdict.Errors > 0 ? Appearance.Tone.Rose : verdict.Rounds > 0 ? Appearance.Tone.Mint : Appearance.Tone.Grey));
        }
    }

    /// <summary>Début d'un test : le panneau du test en cours repart de zéro, et la trace dit ce qui tourne si le PC gèle.</summary>
    /// <param name="test">Nom du test dans la trace (<see cref="TestTrace"/>) ; <c>null</c> pour les tests de cœurs, qui écrivent la leur à chaque cœur.</param>
    private async Task StartTestAsync(CancellationTokenSource cancellation, string? test, bool graphics = false)
    {
        _stopTest = cancellation.Cancel;
        Report(TestOutcome.None);
        ActiveProgress = 0;
        ActiveStatus = T("Test en cours…");

        // La trace d'avant va être remplacée : son bandeau ne dit plus rien du dernier test.
        CrashNotice = null;
        if (test is not null)
        {
            Checkpoint.Save(new CoreTestCheckpoint(DateTimeOffset.Now, -1, 0, 0, Test: test));
        }

        // Pas de mise en veille programmée pendant un test (appelé et levé sur le fil de l'interface).
        KeepAwake.Begin();
        _graphicsTest = graphics;
        OnPropertyChanged(nameof(TestLoad));
        OnPropertyChanged(nameof(TestTemperature));
        // Avant la première mesure du test, qui compte déjà ; même état de la température qu'à la confirmation.
        _watchdog.Begin(graphics ? ThermalTarget.Gpu : ThermalTarget.Cpu, CpuTemperatureState(), graphicsToo: test == TestTrace.Combined);
        IsTesting = true;
        await RefreshActivityAsync();
    }

    private Task StopTestAsync()
    {
        _watchdog.End();
        // Fin du test, même interrompu ou en échec : seule une vraie coupure laisse la trace.
        Checkpoint.Clear();
        IsTesting = false;
        _stopTest = null;
        KeepAwake.End();
        LoadScoreHistory();

        // Sans attendre : un disque endormi laisserait la seconde partie du test long en suspens, boutons actifs.
        RefreshActivity();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Enregistre le score d'un test. Un historique inaccessible (disque plein, fichier verrouillé) ne doit jamais remplacer le
    /// verdict du test qui vient de finir par « le test n'a pas pu se dérouler ».
    /// </summary>
    private void SaveScore(BenchmarkEntry entry)
    {
        try
        {
            ScoreHistory.Add(entry);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("Historique des scores non enregistré (" + ex.GetType().Name + ")");
        }
    }

    private void OpenSearch(string query) => ShellLauncher.OpenUrl(WebSearch.Build(SearchEngineChoice.Value, query));

    /// <summary>Capacité passée de la batterie (powercfg, en XML), lue ici avec les droits de l'interface : le moteur n'y prend aucune part.</summary>
    private static Task<Maus.Core.Workshop.BatteryHistoryResult> ReadBatteryHistoryAsync() =>
        Task.Run(() => Maus.Core.Workshop.BatteryReport.ReadHistoryAsync(new Maus.Core.Platform.ReadOnlyCommandRunner(), CancellationToken.None));

    /// <summary>Rapport de batterie de Windows (powercfg), fait ici avec les droits de l'interface, puis ouvert dans le navigateur.</summary>
    private async Task OpenBatteryReportAsync()
    {
        var report = await Task.Run(() => Maus.Core.Workshop.BatteryReport.CreateAsync(new Maus.Core.Platform.ReadOnlyCommandRunner(), CancellationToken.None));
        if (report.File is null)
        {
            Views.QuestionWindow.Inform("MAUS", report.Refusal ?? T("Windows n'a pas pu faire le rapport de batterie (aucune batterie détectée, ou rapport refusé)."), Views.QuestionTone.Information);
            return;
        }

        ShellLauncher.OpenFile(report.File);
    }
}
