using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Résultat du dernier test terminé (coche de la page des tests).</summary>
public enum TestOutcome
{
    None,
    Good,
    Problem,
    Stopped,

    /// <summary>Le test n'a pas pu aller au bout : ni réussite ni problème, mais cela se voit.</summary>
    Incomplete,
}

/// <summary>
/// Atelier, onglet Tests : une tuile par famille, un test processeur à trois niveaux, un bilan qui enchaîne les tests et un panneau
/// unique du test en cours (demande du porteur du 1/11/2026 : rassembler et simplifier). Le bilan demande une seule confirmation,
/// qui annonce tout ce qu'il va lancer.
/// </summary>
public sealed partial class WorkshopViewModel
{
    public const int FamilyCpu = 0;
    public const int FamilyRam = 1;
    public const int FamilyGpu = 2;
    public const int FamilyDisk = 3;
    public const int FamilyNet = 4;
    public const int FamilyDevices = 5;

    private int _testFamily;
    private bool _seriesConfirmed;

    /// <summary>Le bilan complet ou les deux parties du test long tournent, entre deux étapes compris. Ne change ni les questions ni les annonces.</summary>
    private bool _seriesRunning;
    private bool _seriesStopped;
    private double _activeProgress;
    private string _activeStatus = string.Empty;
    private string _seriesStep = string.Empty;
    private string _outcomeText = string.Empty;
    private TestOutcome _outcome;
    private bool _outcomeHasErrors;
    private ICommand? _startCpuLevel;
    private ICommand? _startFullCheck;

    public bool ShowCpuTests
    {
        get => _testFamily == FamilyCpu;
        set => ShowFamily(value, FamilyCpu);
    }

    public bool ShowRamTests
    {
        get => _testFamily == FamilyRam;
        set => ShowFamily(value, FamilyRam);
    }

    public bool ShowGpuTests
    {
        get => _testFamily == FamilyGpu;
        set => ShowFamily(value, FamilyGpu);
    }

    public bool ShowDiskTests
    {
        get => _testFamily == FamilyDisk;
        set => ShowFamily(value, FamilyDisk);
    }

    public bool ShowNetTests
    {
        get => _testFamily == FamilyNet;
        set => ShowFamily(value, FamilyNet);
    }

    public bool ShowDeviceTests
    {
        get => _testFamily == FamilyDevices;
        set => ShowFamily(value, FamilyDevices);
    }

    public bool CpuQuick
    {
        get => CpuDuration == CpuDurations[0];
        set => ChooseCpuLevel(value, 0);
    }

    public bool CpuNormal
    {
        get => CpuDuration == CpuDurations[1];
        set => ChooseCpuLevel(value, 1);
    }

    public bool CpuLong
    {
        get => CpuDuration == CpuDurations[2];
        set => ChooseCpuLevel(value, 2);
    }

    public string CpuLevelDetail => CpuLong
        ? T("15 minutes sur tous les cœurs, puis 5 minutes de test cœur par cœur.")
        : CpuQuick
            ? T("1 minute sur tous les cœurs, pour un premier avis.")
            : T("5 minutes sur tous les cœurs : le bon choix dans la plupart des cas.");

    /// <summary>
    /// Le test cœur par cœur s'affiche déplié en mode technicien seulement (0.8.8) : il n'est plus déplié d'office sur tous les PC
    /// AMD, et sa carte entière est rangée dans le mode technicien.
    /// </summary>
    public bool FineTuningOpen => _technicianShown;

    /// <summary>
    /// Outils de passionnés de la tuile Processeur (test cœur par cœur et programme Curve Optimizer) : mode technicien seulement
    /// (0.8.8, piste 1 de simplification). Le test de latence des pilotes reste visible : « Le son craque » de l'accueil y mène.
    /// </summary>
    public bool ShowCoreTests => ShowCpuTests && _technicianShown;

    /// <summary>Charge combinée de la tuile Carte graphique : mode technicien seulement (0.8.8).</summary>
    public bool ShowCombinedTest => ShowGpuTests && _technicianShown;

    public ICommand StartCpuLevelCommand => _startCpuLevel ??= new AsyncCommand(RunCpuLevelAsync);

    public ICommand StartFullCheckCommand => _startFullCheck ??= new AsyncCommand(RunFullCheckAsync);

    /// <summary>Une ligne par test du bilan complet.</summary>
    public ObservableCollection<string> FullCheckLines { get; } = [];

    /// <summary>Fin ou arrêt du bilan qui a donné <see cref="FullCheckLines"/> : le contrôle technique la dit, l'audit peut être plus récent.</summary>
    public DateTimeOffset? FullCheckAt { get; internal set; }

    /// <summary>
    /// Changement de langue : la nouvelle fenêtre garde les résultats des tests et des mesures, sans rien refaire. Leur texte reste dans la
    /// langue où il a été écrit, et la page des tests le dit ; l'analyse de l'espace disque, gardée en chiffres, se remontre dans la nouvelle.
    /// Pas la balade Wi-Fi, qui n'a pas de bilan, ni le diagnostic « Pourquoi mon PC est lent ? » : la question posée avant le nomme.
    /// </summary>
    internal void KeepResultsOf(WorkshopViewModel replaced)
    {
        CpuStatus = replaced.CpuStatus;
        RamStatus = replaced.RamStatus;
        VramStatus = replaced.VramStatus;
        _vramTested = replaced._vramTested;
        DiskStatus = replaced.DiskStatus;
        CoreStatus = replaced.CoreStatus;
        CurveStatus = replaced.CurveStatus;
        CoolingStatus = replaced.CoolingStatus;
        CombinedStatus = replaced.CombinedStatus;
        UsbStatus = replaced.UsbStatus;
        NetStatus = replaced.NetStatus;
        BatteryStatus = replaced.BatteryStatus;
        if (replaced._latencyMeasured)
        {
            _latencyMeasured = true;
            LatencyStatus = replaced.LatencyStatus;
        }

        foreach (var chip in replaced.CoreChips)
        {
            CoreChips.Add(chip);
        }

        foreach (var line in replaced.FullCheckLines)
        {
            FullCheckLines.Add(line);
        }

        FullCheckAt = replaced.FullCheckAt;
        Report(replaced._outcome, replaced._outcomeHasErrors);
        OutcomeText = replaced.OutcomeText;
        if (HasOutcome || _latencyMeasured || FullCheckLines.Count > 0 || NetStatus.Length > 0 || BatteryStatus.Length > 0)
        {
            ShowCheckHint(T("Les tests faits avant le changement de langue gardent leur texte d'origine."));
        }

        if (replaced.HasSessionSummary)
        {
            _lastRecording = replaced._lastRecording;
            SessionStatus = replaced.SessionStatus;
            SessionSummary = replaced.SessionSummary;
        }

        KeepScanOf(replaced);
    }

    /// <summary>Avancement du test en cours, quel qu'il soit.</summary>
    public double ActiveProgress
    {
        get => _activeProgress;
        private set => SetProperty(ref _activeProgress, value);
    }

    /// <summary>Dernier message du test en cours, quel qu'il soit.</summary>
    public string ActiveStatus
    {
        get => _activeStatus;
        private set => SetProperty(ref _activeStatus, value);
    }

    /// <summary>Le rang et le nom du test en cours dans une série : l'avancement repart de zéro à chaque étape. Vide hors d'une série.</summary>
    public string SeriesStep
    {
        get => _seriesStep;
        private set
        {
            if (SetProperty(ref _seriesStep, value))
            {
                OnPropertyChanged(nameof(HasSeriesStep));
            }
        }
    }

    public bool HasSeriesStep => SeriesStep.Length > 0;

    private static string StepText(int rank, int count, string test) => T("Étape {0} sur {1} · {2}", rank, count, test);

    public bool HasOutcome => _outcome != TestOutcome.None && !IsTesting;

    public bool OutcomeGood => _outcome == TestOutcome.Good;

    /// <summary>Test incomplet, ou arrêté avant d'avoir trouvé une erreur : ni réussite ni problème, et un dessin à part.</summary>
    public bool OutcomeNeutral => _outcome == TestOutcome.Incomplete || (_outcome == TestOutcome.Stopped && !_outcomeHasErrors);

    public string OutcomeText
    {
        get => _outcomeText;
        private set => SetProperty(ref _outcomeText, value);
    }

    /// <summary>Choisit la tuile affichée (une ligne de « Que se passe-t-il ? » mène ainsi au bon test).</summary>
    public void ShowTestFamily(int family) => ShowFamily(true, family);

    /// <summary>La fin d'un test, de toute la série du bilan ou d'une autre opération longue, en une annonce : pour le lecteur d'écran.</summary>
    public Action<string>? TestEnded { get; init; }

    /// <summary>Un bon résultat tient dans sa première phrase ; un autre est dit en entier : ce qui ne va pas vient souvent plus loin.</summary>
    private void SayTestEnd()
    {
        if (OutcomeText.Length > 0)
        {
            TestEnded?.Invoke(_outcome is TestOutcome.Problem or TestOutcome.Incomplete or TestOutcome.Stopped
                ? Appearance.Announcer.Join(OutcomeText)
                : Maus.Core.Simple.SimpleVerdict.FirstSentence(OutcomeText));
        }
    }

    /// <summary>La fin d'une opération qui n'est pas un test (<see cref="IsTesting"/>) : pilotes, connexion, latence, benchmark, diagnostic.</summary>
    private void SayEnd(params string?[] sentences)
    {
        if (Appearance.Announcer.Join(sentences) is { Length: > 0 } text)
        {
            TestEnded?.Invoke(text);
        }
    }

    private void ShowFamily(bool chosen, int family)
    {
        if (!chosen || family == _testFamily)
        {
            return;
        }

        _testFamily = family;
        if (family == FamilyDisk)
        {
            _drivesStale = true;
            RefreshActivity();
        }

        OnPropertyChanged(nameof(ShowCpuTests));
        OnPropertyChanged(nameof(ShowRamTests));
        OnPropertyChanged(nameof(ShowGpuTests));
        OnPropertyChanged(nameof(ShowDiskTests));
        OnPropertyChanged(nameof(ShowNetTests));
        OnPropertyChanged(nameof(ShowDeviceTests));
        OnPropertyChanged(nameof(ShowBatteryTest));
        OnPropertyChanged(nameof(ShowCoreTests));
        OnPropertyChanged(nameof(ShowCombinedTest));
    }

    private void ChooseCpuLevel(bool chosen, int level)
    {
        if (!chosen)
        {
            return;
        }

        CpuDuration = CpuDurations[level];
        OnPropertyChanged(nameof(CpuQuick));
        OnPropertyChanged(nameof(CpuNormal));
        OnPropertyChanged(nameof(CpuLong));
        OnPropertyChanged(nameof(CpuLevelDetail));
    }

    /// <summary>Droits accordés ou repris : ce qui a été lu avant se relit, sans attendre le prochain passage sur la page.</summary>
    private void OnElevationChanged(object? sender, EventArgs e) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _inventoryLoaded = false;
            _driversLoaded = false;
            Maus.Core.Diagnostics.BackgroundTasks.Forget(ReloadAfterElevationAsync(), "atelier après les droits administrateur", _ => { });
        });

    private async Task ReloadAfterElevationAsync()
    {
        await RefreshActivityAsync();
        if (_liveTimer.IsEnabled)
        {
            await SampleLiveAsync();
        }
    }

    /// <summary>Confirmation d'un test : le bilan complet l'a déjà demandée pour toute sa série.</summary>
    private bool Ask(string title, string text) => _seriesConfirmed || _confirm(title, text);

    /// <summary>Le bilan tient toute sa série : entre deux étapes, aucun bouton « Démarrer » ne lance un test sans sa question.</summary>
    private void SetSeriesConfirmed(bool value)
    {
        _seriesConfirmed = value;
        OnPropertyChanged(nameof(IsIdle));
    }

    /// <summary>Un test est en cours, ou une série de tests, même entre deux étapes : ce que suivent le relevé automatique et la fermeture.</summary>
    public bool IsTestRunning => IsTesting || _seriesRunning;

    private void SetSeriesRunning(bool value)
    {
        if (_seriesRunning != value)
        {
            _seriesRunning = value;
            if (!IsTesting)
            {
                OnPropertyChanged(nameof(IsTestRunning));
            }
        }
    }

    /// <summary>
    /// Conclusion du bilan : un test sans verdict (<see cref="TestOutcome.None"/> ou <see cref="TestOutcome.Incomplete"/>) ou un
    /// journal illisible le rend incomplet, jamais réussi. <c>null</c> dans <paramref name="outcomes"/> : test sans objet sur ce PC.
    /// </summary>
    internal static (TestOutcome Outcome, string Text) SeriesVerdict(IReadOnlyCollection<TestOutcome?> outcomes, Maus.Core.Workshop.WheaCount? hardwareErrors)
    {
        ArgumentNullException.ThrowIfNull(outcomes);

        var missing = outcomes.Count(o => o is not (null or TestOutcome.Good or TestOutcome.Problem));
        var outcome = outcomes.Contains(TestOutcome.Problem) || hardwareErrors is { Processor: > 0 } or { PciExpress: > 0 } ? TestOutcome.Problem
            : missing > 0 || hardwareErrors is null ? TestOutcome.Incomplete
            : TestOutcome.Good;
        var text = outcome switch
        {
            TestOutcome.Problem => T("Bilan terminé : au moins un test a trouvé un problème."),
            TestOutcome.Incomplete => T("Bilan incomplet : aucun problème trouvé dans ce que MAUS a pu vérifier."),
            _ => T("Bilan terminé : aucun problème trouvé."),
        };
        return (outcome, text
            + (missing > 0 ? " " + T("{0} test(s) sans résultat : la raison est écrite plus bas, sur la ligne du test.", missing) : string.Empty)
            + (hardwareErrors is null ? " " + T("Le journal des erreurs matérielles (WHEA) n'a pas pu être lu.") : string.Empty));
    }

    /// <param name="errorsFound">Le test avait déjà trouvé une erreur : l'arrêter ne l'efface pas.</param>
    private void Report(TestOutcome outcome, bool errorsFound = false)
    {
        _outcome = outcome;
        _outcomeHasErrors = errorsFound;
        OnPropertyChanged(nameof(HasOutcome));
        OnPropertyChanged(nameof(OutcomeGood));
        OnPropertyChanged(nameof(OutcomeNeutral));
    }

    /// <summary>Test arrêté par une erreur de MAUS ou de Windows : incomplet, et la raison se lit aussi en haut de la page. Un problème déjà trouvé reste.</summary>
    private void ReportFailure(string text)
    {
        if (_outcome is TestOutcome.None or TestOutcome.Good)
        {
            Report(TestOutcome.Incomplete);
        }

        ActiveStatus = text;
        OutcomeText = text;
    }

    /// <summary>Le panneau du test en cours et la coche suivent le test qui avance, quel qu'il soit.</summary>
    private void OnTestValueChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(CpuProgress):
                ActiveProgress = CpuProgress;
                break;
            case nameof(RamProgress):
                ActiveProgress = RamProgress;
                break;
            case nameof(VramProgress):
                ActiveProgress = VramProgress;
                break;
            case nameof(CoreProgress):
                ActiveProgress = CoreProgress;
                break;
            case nameof(CurveProgress):
                ActiveProgress = CurveProgress;
                break;
            case nameof(DiskProgress):
                ActiveProgress = DiskProgress;
                break;
            case nameof(CpuStatus):
                ActiveStatus = CpuStatus;
                break;
            case nameof(RamStatus):
                ActiveStatus = RamStatus;
                break;
            case nameof(VramStatus):
                ActiveStatus = VramStatus;
                break;
            case nameof(CoreStatus):
                ActiveStatus = CoreStatus;
                break;
            case nameof(CurveStatus):
                ActiveStatus = CurveStatus;
                break;
            case nameof(DiskStatus):
                ActiveStatus = DiskStatus;
                break;
            case nameof(IsTesting):
                OutcomeText = IsTesting ? string.Empty : ActiveStatus;
                OnPropertyChanged(nameof(HasOutcome));
                if (!_seriesConfirmed)
                {
                    SayTestEnd();
                }

                break;
        }
    }

    /// <summary>Le niveau long ajoute le test cœur par cœur, si le processeur a tenu.</summary>
    private async Task RunCpuLevelAsync()
    {
        if (!CpuLong)
        {
            await RunCpuTestAsync();
            return;
        }

        if (Busy)
        {
            return;
        }

        // Les cœurs, et une mesure fraîche, avant la question : elle annonce les deux parties, et la seconde n'attend plus de clic.
        // Cœurs illisibles : la première partie pose sa propre question, et la seconde dira pourquoi elle ne se lance pas.
        IReadOnlyList<Maus.Core.Workshop.CpuCore>? cores = null;
        await WithPreparingAsync(async () =>
        {
            cores = await ReadCoresAsync(_ => { });
            await SampleLiveAsync();
        });
        if (cores is not null && !_confirm(T("Lancer le test long du processeur ?"), LongTestConfirmation(cores.Count)))
        {
            return;
        }

        _seriesStopped = false;
        Report(TestOutcome.None);
        try
        {
            // Cœurs illisibles : la première partie pose encore sa question, et reste seule.
            SetSeriesRunning(cores is not null);
            SeriesStep = cores is null ? string.Empty : StepText(1, 2, T("Processeur"));
            if (await RunCpuTestAsync(confirmed: cores is not null) && !_seriesStopped)
            {
                SeriesStep = cores is null ? string.Empty : StepText(2, 2, T("Cœur par cœur"));
                await RunCoreTestAsync(CoreDurations[0], confirmed: cores is not null);
            }
        }
        finally
        {
            SeriesStep = string.Empty;
            SetSeriesRunning(false);
        }
    }

    /// <summary>Une seule question pour les deux parties du test long : elle reprend en entier les avertissements de chacune.</summary>
    private string LongTestConfirmation(int cores)
    {
        var gap = Environment.NewLine + Environment.NewLine;
        return Maus.Core.Reporting.ConfirmationText.Build(
            T("Ce test a deux parties, qui s'enchaînent sans autre question. La seconde ne commence que si la première n'a trouvé aucune erreur.")
                + gap + CpuTestNotice() + gap + CoreTestNotice(cores, CoreDurations[0])
                + HeavyWarning(CpuMode) + (CoreMode.Value == CpuMode.Value ? string.Empty : HeavyWarning(CoreMode)) + TemperatureCaveat(),
            reminder: Maus.Core.Legal.Disclaimer.TestReminder);
    }

    private async Task RunFullCheckAsync()
    {
        if (Busy)
        {
            return;
        }

        await WithPreparingAsync(async () =>
        {
            // Première visite : la liste des lecteurs peut ne pas être encore lue, et rien ne la relit pendant la série.
            if (Drive is null)
            {
                await ReadDrivesAsync();
            }

            // De même pour les cartes graphiques : la question dit si MAUS peut arrêter le test sur la chaleur de celle qui sera testée.
            if (VramAdapter is null)
            {
                await LoadGpuAdaptersAsync();
            }

            await SampleLiveAsync();
        });
        if (!_confirm(T("Lancer le bilan complet du PC ?"), Maus.Core.Reporting.ConfirmationText.Build(
            T("MAUS va enchaîner quatre tests : le processeur (1 minute, tous les cœurs à 100 %), la mémoire vive, la mémoire vidéo et la vitesse du disque (1 Go écrit puis supprimé)."),
            T("Le PC chauffera et ses ventilateurs accéléreront. Le bilan s'arrête tout seul si une température devient trop haute, et le bouton d'arrêt reste à portée de main.") + HeavyWarning(CpuMode) + TemperatureCaveat() + GraphicsCaveat(VramAdapter?.Value.Name))))
        {
            return;
        }

        var (cpu, ram, ramDuration, vram, disk) = (CpuDuration, RamSize, RamDuration, VramSize, DiskSize);
        SetSeriesConfirmed(true);
        _seriesStopped = false;
        FullCheckLines.Clear();
        FullCheckAt = null;
        ShowCheckHint(string.Empty);
        var outcomes = new List<TestOutcome?>();
        var started = DateTimeOffset.Now;
        try
        {
            SetSeriesRunning(true);
            CpuDuration = CpuDurations[0];
            RamSize = RamSizes[1];
            RamDuration = RamDurations[0];
            VramSize = VramSizes[1];
            DiskSize = DiskSizes[0];
            (string Name, Func<Task> Run, Func<string> Status)[] steps =
            [
                (T("Processeur"), RunCpuTestAsync, () => CpuStatus),
                (T("Mémoire vive"), RunRamTestAsync, () => RamStatus),
                (T("Mémoire vidéo"), RunVramTestAsync, () => VramStatus),
                (T("Disque"), RunDiskTestAsync, () => DiskStatus),
            ];
            foreach (var (name, run, status) in steps)
            {
                // Un test qui sort sans rien dire ne doit pas garder le verdict du test d'avant.
                Report(TestOutcome.None);
                SeriesStep = StepText(outcomes.Count + 1, steps.Length, name);
                await run();
                FullCheckLines.Add(T("{0} : {1}", name, status()));
                outcomes.Add(run == RunVramTestAsync && _noDedicatedGpu ? null : _outcome);
                if (_seriesStopped || _outcome == TestOutcome.Stopped)
                {
                    // Arrêter le bilan n'efface ni l'erreur d'un test d'avant, ni celles que Windows a notées pendant la série.
                    var noted = await Task.Run(() => ReadHardwareErrors(started));
                    AddHardwareLines(noted);
                    var foundBefore = outcomes.Take(outcomes.Count - 1).Contains(TestOutcome.Problem);
                    if (foundBefore || HasErrors(noted))
                    {
                        Report(TestOutcome.Stopped, errorsFound: true);
                        OutcomeText = status()
                            + (foundBefore ? " " + T("Avant cet arrêt, un test du bilan a trouvé un problème : il est écrit plus bas, sur la ligne de ce test.") : string.Empty)
                            + HardwareErrorsNote(noted);
                    }

                    return;
                }
            }

            var hardwareErrors = await Task.Run(() => ReadHardwareErrors(started));
            AddHardwareLines(hardwareErrors);
            var (outcome, text) = SeriesVerdict(outcomes, hardwareErrors);
            Report(outcome);
            OutcomeText = text;
        }
        finally
        {
            FullCheckAt = DateTimeOffset.Now;
            SeriesStep = string.Empty;
            SetSeriesConfirmed(false);
            SetSeriesRunning(false);

            // Mode technicien coupé pendant le bilan : la durée n'est plus à l'écran, un test de huit heures ne revient pas en cachette.
            (CpuDuration, RamSize, RamDuration, VramSize, DiskSize) = (cpu, ram, _technicianShown ? ramDuration : RamDurations[0], vram, disk);

            // Une seule phrase pour toute la série, même arrêtée.
            SayTestEnd();

            // Lecteurs laissés de côté pendant la série.
            RefreshActivity();
        }
    }

    /// <summary>Lignes du bilan pour le journal matériel de Windows : la mémoire vive et la liaison PCI Express ont chacune la leur, avec quoi vérifier.</summary>
    /// <param name="count"><c>null</c> si le journal n'a pas pu être lu.</param>
    private void AddHardwareLines(Maus.Core.Workshop.WheaCount? count)
    {
        FullCheckLines.Add(count switch
        {
            null => T("Erreurs matérielles (WHEA) pendant le bilan : journal illisible."),
            { Processor: > 0 } => T("Erreurs matérielles (WHEA) pendant le bilan : {0}. Le PC n'est pas stable dans ces conditions.", count.Processor),
            { PciExpress: > 0 } => T("Erreurs matérielles (WHEA) pendant le bilan : aucune du processeur ni de la mémoire vive."),
            _ => T("Erreurs matérielles (WHEA) pendant le bilan : aucune."),
        });
        if (count is { Memory: > 0 })
        {
            FullCheckLines.Add(T("Dont erreurs de la mémoire vive : {0}. Si un profil XMP ou EXPO est activé, revenez au profil mémoire d'origine dans le BIOS, puis refaites le bilan ; si les erreurs reviennent, une barrette est peut-être défaillante.", count.Memory));
        }

        if (count is { PciExpress: > 0 })
        {
            FullCheckLines.Add(T("Erreurs sur la liaison PCI Express pendant le bilan : {0}. Une carte, un SSD ou un câble est à vérifier.", count.PciExpress));
        }
    }
}
