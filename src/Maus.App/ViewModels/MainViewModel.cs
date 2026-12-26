using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Maus.App.Views;
using Maus.Core;
using Maus.Core.Diagnostics;
using Maus.Core.Engine;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Ce que MAUS garde sur ce PC après chaque audit : score, mesures, constats. Ailleurs pendant les tests.</summary>
/// <param name="HealthNotes">Notes écrites par l'utilisateur dans le carnet (0.8.7.2).</param>
/// <param name="Repairs">Dernières réparations de Windows (1.0.0).</param>
internal sealed record AuditHistories(Maus.Core.Workshop.BenchmarkHistory Health, Maus.Core.Workshop.BenchmarkHistory Measures, AuditSnapshotStore Snapshots, MissedAlertNote? MissedAlert = null, Maus.Core.Follow.HealthLogStore? HealthLog = null, Maus.Core.Follow.HealthNoteStore? HealthNotes = null, WeeklyAttempts? WeeklyAttempts = null, OpenHomeRequest? OpenHome = null, Maus.Core.Follow.RepairRunStore? Repairs = null)
{
    public static AuditHistories Default => new(Maus.Core.Workshop.BenchmarkHistory.CreateHealth(), Maus.Core.Workshop.BenchmarkHistory.CreateMeasures(), AuditSnapshotStore.CreateDefault(), MissedAlertNote.CreateDefault(), Maus.Core.Follow.HealthLogStore.CreateDefault(), Maus.Core.Follow.HealthNoteStore.CreateDefault(), Maus.Core.Reporting.WeeklyAttempts.CreateDefault(), OpenHomeRequest.CreateDefault(), Maus.Core.Follow.RepairRunStore.CreateDefault());
}

/// <summary>Fenêtre principale : audit (ce fichier), corrections, historique et choix de l'utilisateur (fichiers partiels).</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly AuditHistories _histories;
    /// <summary>Liste des modules (titres, ordre) : l'audit lui-même est fait par le moteur.</summary>
    private readonly AuditEngine _engine = AuditEngine.CreateWithBuiltInModules();
    private List<ModuleResult> _results = [];
    private ModuleViewModel? _selectedModule;
    private bool _isRunning;
    /// <summary>Vide à l'ouverture : la carte de l'accueil dit déjà quoi faire.</summary>
    private string _statusText = string.Empty;
    private string _systemSummary = string.Empty;
    private int _completed;
    /// <summary>Ce que le moteur a dit du PC au dernier audit ; <c>null</c> avant le premier.</summary>
    private EngineSnapshot? _lastContext;
    /// <summary>
    /// Le dernier audit a été lu avec les droits administrateur, même si le moteur s'est refermé depuis (<see cref="IsLimitedAudit"/> le dit
    /// alors sans droits) : relire un point sans droits mêlerait deux sortes de lectures.
    /// </summary>
    private bool _auditReadWithRights;
    /// <summary>
    /// Le moteur a écrit, ou a pu écrire (corrections, annulation), et aucun audit n'a réussi depuis : les résultats gardés sont encore
    /// ceux d'avant. Un audit réussi l'efface.
    /// </summary>
    private bool _notReadAgain;
    /// <summary>L'heure à laquelle cet audit s'est terminé.</summary>
    private DateTimeOffset _auditAt;
    /// <summary>La fin de l'audit dont vient le plan affiché : il ne dit rien d'une correction écrite après.</summary>
    private DateTimeOffset? _planAuditAt;
    private bool _laptopQuestionAsked;
    /// <summary>Le fichier des choix n'a pas été lu normalement à l'ouverture : à dire aussi sur l'accueil simple.</summary>
    private readonly string? _openingNotice;

    public MainViewModel()
        : this(AuditHistories.Default)
    {
        NewPartStore = Maus.Core.Follow.PartsCardStore.CreateDefault();
    }

    /// <param name="readSessionOpened">Lecture de l'ouverture de la session Windows ; remplaçable pour les tests.</param>
    internal MainViewModel(AuditHistories histories, Func<DateTimeOffset?>? readSessionOpened = null)
    {
        _histories = histories;
        _sessionOpening = Task.Run(readSessionOpened ?? Maus.Core.Platform.SessionUser.OpenedAt);
        Modules = new ObservableCollection<ModuleViewModel>(_engine.Modules.Select(m => new ModuleViewModel(m, this)));
        SelectedModule = Modules.FirstOrDefault();
        // Pas d'audit lancé par le bouton pendant les corrections ou une annulation : elles relancent elles-mêmes l'audit de vérification.
        EngineHost.ElevationChanged += OnElevationChanged;
        RunAuditCommand = new AsyncCommand(() => IsWriting ? Task.CompletedTask : RunAuditAsync());
        RerunAuditForLanguageCommand = new AsyncCommand(() => IsWriting ? Task.CompletedTask : RunAuditAsync(forLanguage: true));
        ApplyCommand = new AsyncCommand(ApplyAsync);
        RefreshJournalCommand = new AsyncCommand(() => IsWriting ? Task.CompletedTask : RefreshJournalAsync());
        SaveReportCommand = new AsyncCommand(SaveReportAsync);
        SaveCheckReportCommand = new AsyncCommand(SaveCheckReportAsync);
        RestartExplorerCommand = new AsyncCommand(RestartExplorerAsync);
        RestartPcCommand = new AsyncCommand(RestartPcAsync);
        Profiles = FixProfile.All.Select(p => new ProfileViewModel(p, () => ApplyProfile(p))).ToList();
        _gameBarChoice = GameBarOptions[0];
        _laptopChoice = LaptopOptions[0];
        LoadHealthTrend();
        LoadSnapshots();
        LoadMissedAlert();
        _repairsLoaded = LoadRepairsAsync();

        // Une fenêtre neuve s'ouvre déjà sur l'accueil : la demande n'a plus rien à faire.
        _histories.OpenHome?.Clear();
        MoveScheduleCommand = new AsyncCommand(MoveScheduleAsync);
        HookAppearance();
        HookSimpleLayout();
        ForgetRestartIfDoneAsync().Forget("rappel de redémarrage : ouverture");

        // Mode limité ou fichier des choix illisible au démarrage : l'utilisateur le sait dès l'ouverture.
        if (PreferencesStore.Notice is { } notice)
        {
            _statusText = notice;
            _openingNotice = notice;
        }
    }

    /// <summary>Demande de confirmation (titre, message) ; remplaçable pour les tests.</summary>
    public Func<string, string, bool> Confirm { get; init; } = (title, message) =>
        Views.QuestionWindow.Ask(title, message, Views.QuestionTone.Question);

    /// <summary>Préférences enregistrées (profil Game Bar, alimentation, constats « voulus ») ; remplaçable pour les tests.</summary>
    public IPreferencesStore PreferencesStore { get; init; } = EngineHost.Preferences;

    /// <summary>Le moteur (audit, corrections, journal) ; remplaçable pour les tests.</summary>
    public IMausEngine Engine { get; init; } = EngineHost.Current;

    /// <summary>
    /// Contrôle technique du PC : le dernier audit, les résultats du bilan complet et les corrections faites aujourd'hui ou depuis l'ouverture
    /// de MAUS, sur une page où le nom du compte et celui du PC sont masqués.
    /// </summary>
    private async Task SaveCheckReportAsync()
    {
        if (_lastContext is not { } context || Workshop.FullCheckLines.Count == 0)
        {
            StatusText = T("Lancez d'abord un audit puis « Tout tester » : le contrôle technique réunit leurs résultats.");
            Workshop.ShowCheckHint(StatusText);
            return;
        }

        // Le message d'un clic précédent ne doit pas passer pour le résultat de celui-ci si l'utilisateur renonce.
        Workshop.ShowCheckHint(string.Empty);
        if (PickCheckReportPath(T("MAUS-controle-technique") + $"-{DateTime.Now:yyyy-MM-dd-HHmm}.html") is not { } path)
        {
            return;
        }

        try
        {
            var (input, missing) = await ReportInputAsync(context, everySession: true);
            var html = HtmlReport.Build(input with { TestLines = [.. Workshop.FullCheckLines], TestsAt = Workshop.FullCheckAt });
            await File.WriteAllTextAsync(path, html, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Workshop.ShowCheckHint(ReportSaved(path, missing), CanShowInFolder ? path : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EngineException)
        {
            Workshop.ShowCheckHint(T("Le rapport n'a pas pu être enregistré : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
        }
    }

    /// <summary>Choix de l'emplacement du rapport HTML (nom proposé) ; <c>null</c> si l'utilisateur renonce.</summary>
    public Func<string, string?> PickReportPath { get; init; } = suggested =>
        AskReportPath(suggested, T("Page web") + " (*.html)|*.html|" + T("Données JSON") + " (*.json)|*.json|" + T("Tableau CSV") + " (*.csv)|*.csv");

    /// <summary>Choix de l'emplacement du contrôle technique : une page web, seul format de ce document.</summary>
    public Func<string, string?> PickCheckReportPath { get; init; } = suggested => AskReportPath(suggested, T("Page web") + " (*.html)|*.html");

    private static string? AskReportPath(string suggested, string filter) => DocumentDialog.Ask(suggested, ".html", filter);

    /// <summary>Question du premier lancement sur un portable (<c>true</c> : rien n'est recommandé sur secteur) ; <c>null</c> = « plus tard ».</summary>
    public Func<bool, LaptopPowerChoice?> AskLaptopChoice { get; init; } = noAdviceOnAc =>
    {
        var window = new LaptopChoiceWindow(noAdviceOnAc) { Owner = Application.Current?.MainWindow };
        return window.ShowDialog() == true ? window.Choice : null;
    };

    public ObservableCollection<ModuleViewModel> Modules { get; }

    public ICommand RunAuditCommand { get; }

    /// <summary>Le même audit, relancé pour retraduire la fenêtre après un changement de langue.</summary>
    public ICommand RerunAuditForLanguageCommand { get; }

    public ICommand SaveReportCommand { get; }

    public ICommand SaveCheckReportCommand { get; }

    public int ModuleCount => Modules.Count;

    public bool HasAudit => _lastContext is not null;

    /// <summary>Pas encore d'audit : le bouton « Lancer l'audit » est le bouton principal de l'accueil.</summary>
    public bool IsFirstAudit => !HasAudit;

    /// <summary>
    /// Le dernier audit s'est fait sans droits administrateur (moteur arrêté) : son score est partiel, il n'est pas gardé, et
    /// les corrections ne se préparent pas d'après lui. Le moteur peut avoir démarré depuis : c'est l'audit qui compte.
    /// </summary>
    public bool IsLimitedAudit => _lastContext is { IsElevated: false };

    public ModuleViewModel? SelectedModule
    {
        get => _selectedModule;
        set
        {
            if (SetProperty(ref _selectedModule, value))
            {
                OnPropertyChanged(nameof(SelectedModuleFindings));
                OnPropertyChanged(nameof(HiddenConformingNote));
            }
        }
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            SetProperty(ref _isRunning, value);
            OnPropertyChanged(nameof(CanApply));
            OnPropertyChanged(nameof(ScoreWord));
            OnPropertyChanged(nameof(ScoreDetail));
        }
    }

    public int Completed
    {
        get => _completed;
        private set => SetProperty(ref _completed, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>La fin d'un audit, de corrections, d'une annulation, d'un test ou d'une autre opération longue, en une phrase, pour le lecteur d'écran seul ; vide avant la première.</summary>
    public string Announcement { get; private set; } = string.Empty;

    private void Announce(string text)
    {
        // Vidée d'abord : deux fins qui se disent de la même façon s'entendent toutes les deux.
        foreach (var said in new[] { string.Empty, text })
        {
            Announcement = said;
            OnPropertyChanged(nameof(Announcement));
        }
    }

    private bool IsSimpleHomeShown => IsHomeSimple && SelectedTab == TabHome;

    /// <summary>La fin d'un audit. L'accueil simple, s'il est affiché, le dit déjà lui-même.</summary>
    private void AnnounceEnd(params string?[] sentences) => Announce(sentences, saidByHome: IsSimpleHomeShown);

    /// <summary>La fin de corrections ou d'une annulation. L'accueil simple ne dit lui-même que celles qui viennent de lui.</summary>
    private void AnnounceWorkEnd(params string?[] sentences) => Announce(sentences, saidByHome: _simpleBusy && IsSimpleHomeShown);

    private void Announce(string?[] sentences, bool saidByHome)
    {
        if (!saidByHome)
        {
            Announce(Appearance.Announcer.Join(sentences));
        }
    }

    public string SystemSummary
    {
        get => _systemSummary;
        private set => SetProperty(ref _systemSummary, value);
    }

    /// <summary>Pied de page ; des espaces insécables gardent le numéro à côté du mot « version », et chaque « · » en fin de ligne.</summary>
    public string About { get; } = T("Conçu et codé avec Claude, une IA d'Anthropic, sous la direction de son auteur, technicien de maintenance en informatique · Logiciel libre sous licence GPL-3.0, fourni sans garantie · version {0}",
        AppVersion.Display).Replace(" " + AppVersion.Display, "\u00A0" + AppVersion.Display, StringComparison.Ordinal).Replace(" · ", "\u00A0· ", StringComparison.Ordinal);

    /// <summary>
    /// Lance l'audit. Renvoie vrai quand de nouveaux résultats remplacent les précédents : sinon (audit en échec), les
    /// constats affichés sont ceux d'avant, et rien ne doit être vérifié ni conclu sur leur base.
    /// </summary>
    /// <param name="forLanguage">Relancé par un changement de langue : le PC n'a rien de neuf à dire, le carnet de santé n'a pas de ligne à ajouter.</param>
    internal async Task<bool> RunAuditAsync(bool forLanguage = false)
    {
        var fresh = false;
        if (IsRunning)
        {
            // Un audit tourne déjà : deux audits en parallèle écraseraient les résultats l'un de l'autre.
            return false;
        }

        // « Arrêter » (accueil simple) : seulement pour un audit sans droits, lu dans ce processus. Couper un appel au moteur
        // administrateur au milieu d'une réponse le laisserait dans un état inconnu : cet audit-là va toujours jusqu'au bout.
        using var stop = new CancellationTokenSource();
        _auditStop = stop;
        _auditStopped = false;
        CanStopAudit = !EngineHost.IsElevated;
        if (!_simpleBusy)
        {
            // Un refus d'avant cet audit a été lu. Pendant un travail de l'accueil simple, c'est le début de ce travail qui compte.
            _refusedChoice = null;
        }

        _auditIsReading = true;
        _auditReadsChoices = CanReadJournalSilently();
        IsRunning = true;
        SayWaitingAnswersAgain();
        Completed = 0;
        SavedReport = null;
        _findingsSeen = false;
        StatusText = T("Lecture de la configuration…");
        StartAuditClock();
        foreach (var module in Modules)
        {
            module.AuditState = AuditState.Running;
        }

        try
        {
            var byId = Modules.ToDictionary(m => m.Id);
            var progress = new Progress<ModuleResult>(result =>
            {
                if (byId.TryGetValue(result.ModuleId, out var module))
                {
                    module.SetResult(result);
                    module.AuditState = AuditState.Done;
                }

                Completed++;
                StatusText = T("Audit en cours… {0}/{1}", Completed, ModuleCount) + (ChoiceDuringAuditAnswer is { } answer ? " " + answer : string.Empty);
            });

            var run = await Engine.RunAuditAsync(progress, CanStopAudit ? stop.Token : CancellationToken.None);
            var context = run.Snapshot;
            SystemSummary = T("{0} {1} (build {2})", context.Windows.ProductName, context.Windows.DisplayVersion, context.Windows.FullBuild) + " · " +
                            $"{Labels.Of(context.Hardware.FormFactor)} · {context.Hardware.Cpu.DisplayName}";
            _results = [.. run.Results];
            _auditIsReading = false;
            // Les comptes sont déjà sous le score et dans « À traiter d'abord » : ici, seulement l'heure de l'audit.
            StatusText = context.IsElevated ? T("Audit terminé à {0:t}.", DateTime.Now) : T("Audit sans droits administrateur terminé à {0:t}.", DateTime.Now);
            OnPropertyChanged(nameof(SelectedModule));

            _lastContext = context;
            _auditReadWithRights = run.Snapshot.IsElevated;
            _auditAt = DateTimeOffset.Now;
            fresh = true;
            ForgetMissedAlert();

            OnPropertyChanged(nameof(HasAudit));
            OnPropertyChanged(nameof(IsFirstAudit));
            OnPropertyChanged(nameof(IsLimitedAudit));
            context = await WithCurrentChoicesAsync(_lastContext);
            LoadChoices(context);
            await RefreshNewPartAsync(null, afterAudit: true);
            await RememberTestAsync(_auditAt);

            // « Refermer les droits » après la fin de l'audit : la suite passerait par le moteur, et ferait revenir l'invite de
            // Windows juste après la fermeture demandée. Cet audit finit donc comme un audit sans droits ; un clic le refera.
            var rightsClosed = !IsLimitedAudit && !CanReadJournalSilently();
            if (rightsClosed)
            {
                context = context with { IsElevated = false };
                _lastContext = context;
                OnPropertyChanged(nameof(IsLimitedAudit));
                StatusText = T("Audit terminé à {0:t}, droits refermés juste après : il n'est pas gardé et ne prépare aucune correction.", DateTime.Now);
            }

            if (IsLimitedAudit)
            {
                BlockingReason = context.Hardware is { IsManaged: true } or { ManagementUnknown: true } ? context.BlockingReason : LimitedBlockingReason;
                ForgetPlan(keepApplied: forLanguage);
                ForgetComparison();
                RefreshDashboard();
                await RecordHealthLogAsync(run.Snapshot.IsElevated, forLanguage);
                return fresh;
            }

            // Autre compte administrateur : pas un blocage. Le moteur a mis à part les constats de profil et saute ces écritures ;
            // les corrections communes au PC restent possibles.
            BlockingReason = context.BlockingReason;
            OtherAccountNotice = context.ElevatedAsAnotherUser
                ? FixEngine.AnotherAccountNotice
                : null;
            try
            {
                await ReplanAsync();
                _planAuditAt = _auditAt;
            }
            finally
            {
                // Corrections non préparées : le score suit quand même les nouveaux constats.
                RefreshDashboard();
            }

            await ReadChoicesOfThisAuditAsync();
            await RecordHealthAsync();
            await RecordSnapshotAsync(context.Windows.FullBuild, context.ElevatedAsAnotherUser);
            await RecordHealthLogAsync(context.IsElevated, forLanguage);
            await RefreshJournalUnlessEngineStoppedAsync();

            // Sa réponse s'enregistre par le moteur : droits refermés entre-temps, la question attend le prochain audit.
            if (CanReadJournalSilently())
            {
                var ended = StatusText;
                await AskLaptopChoiceOnceAsync(context);
                if (_refusedChoice is not null)
                {
                    // Le refus se dit une fois, après la fin de l'audit (plus bas).
                    StatusText = ended;
                }
            }
        }
        catch (Maus.Core.Engine.Broker.EngineDeclinedException declined)
        {
            // Autorisation refusée : l'audit n'a pas lieu, le reste de MAUS reste utilisable.
            StatusText = declined.Message;
            ShowLastResults();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested && !fresh)
        {
            // Arrêté par la personne : un audit ne fait que lire, rien n'a changé. Les résultats d'avant restent affichés.
            _auditStopped = true;
            StatusText = T("Test arrêté : rien n'a été changé.");
            ShowLastResults();
        }
        catch (Exception ex)
        {
            Maus.Core.Diagnostics.CrashLog.Write(ex, "audit");
            StatusText = T("L'audit a échoué : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
            ShowLastResults();
        }
        finally
        {
            // Audit en échec : ces choix valent pour les constats d'avant, qui restent affichés.
            _auditIsReading = false;
            await ReadChoicesOfThisAuditAsync();
            _auditStop = null;
            CanStopAudit = false;
            _notReadAgain = !fresh && (_notReadAgain || _onlyVerifying);
            IsRunning = false;
            EndBusyAnswer();
            StopAuditClock();
            RefreshShownFollowCards();

            // Un choix refusé pendant cet audit : l'accueil simple le dit dans son bandeau ; ailleurs, la phrase d'état ne montrait
            // que l'avancement.
            _auditEnd = StatusText;
            if (_refusedChoice is { } refusal && !IsSimpleHomeShown)
            {
                StatusText += " " + refusal;
            }

            // De même pour l'avis d'une coupure, tant que le journal n'a pas été lu. Même sous l'accueil simple : les autres pages n'ont que cette phrase.
            if (TellsCut && !StatusText.Contains(_cutAlert!, StringComparison.Ordinal))
            {
                StatusText += " " + _cutAlert;
            }

            // Audit de vérification : c'est la fin des corrections ou de l'annulation qui se dit.
            if (!_onlyVerifying && !forLanguage)
            {
                AnnounceEnd(StatusText);
            }

            ResumeKeptRevert();
        }

        return fresh;
    }

    /// <summary>Un audit est parti et ses résultats ne sont pas encore là : il a pu lire les choix d'avant.</summary>
    private bool _auditIsReading;

    /// <summary>Cet audit est parti avec les droits : sans eux, il ne lit ni ne montre aucun choix, même si les droits s'ouvrent pendant sa lecture.</summary>
    private bool _auditReadsChoices;

    /// <summary>Modules dont un choix (« voulu », profil Game Bar…) a été enregistré pendant cette lecture.</summary>
    private readonly HashSet<string> _choicesDuringAudit = new(StringComparer.Ordinal);

    /// <summary>
    /// La réponse à un choix enregistré pendant cette lecture, gardée à la suite de l'avancement : la marque ne se voit pas encore.
    /// <c>null</c> : aucun choix, ou le dernier a été refusé.
    /// </summary>
    private string? ChoiceDuringAuditAnswer =>
        _choicesDuringAudit.Count == 0 || _refusedChoice is not null ? null
        : _auditReadsChoices && CanReadJournalSilently() ? T("Choix enregistré : MAUS en tiendra compte à la fin de l'audit en cours.")
        : T("Choix enregistré : il compte à partir du prochain audit.");

    /// <summary>
    /// Fin de la lecture : ces modules sont relus avec les nouveaux choix, une seule fois. Sans cela, un constat marqué « voulu » pendant
    /// l'audit y reviendrait sans sa marque, avec sa correction cochée. Audit parti sans droits, ou droits refermés : rien n'est redemandé, le
    /// prochain audit en tient compte. La fin de l'audit dit lequel des deux.
    /// </summary>
    private async Task ReadChoicesOfThisAuditAsync()
    {
        string[] modules = [.. _choicesDuringAudit];
        _choicesDuringAudit.Clear();
        if (modules.Length == 0)
        {
            return;
        }

        var ended = StatusText;
        var readAgain = _auditReadsChoices && _lastContext is not null && !IsLimitedAudit && CanReadJournalSilently();
        try
        {
            if (readAgain)
            {
                await RefreshModulesAsync(modules);
            }

            if (_refusedChoice is null)
            {
                StatusText = ended + " " + (readAgain
                    ? T("Choix enregistré : les constats et les corrections sont mis à jour.")
                    : T("Choix enregistré : il compte à partir du prochain audit."));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // L'audit garde sa propre fin : le refus se dit après elle.
            CrashLog.Write(ex, "choix enregistré pendant l'audit");
            ReportChoiceError(ex);
            StatusText = ended;
        }
    }

    /// <summary>
    /// Demande une écriture au moteur. Une panne en route a pu laisser une partie de l'écriture faite : les résultats gardés datent alors
    /// d'avant elle. Autorisation refusée ou moteur injoignable : rien n'a été envoyé, ils valent toujours.
    /// </summary>
    private async Task<TResult> WriteAsync<TResult>(Func<Task<TResult>> write)
    {
        try
        {
            return await write();
        }
        catch (Exception ex) when (ex is not (EngineDeclinedException or EngineUnavailableException))
        {
            _notReadAgain = _mayHaveWritten = true;
            throw;
        }
    }

    /// <summary>Les corrections ou l'annulation en cours ont pu écrire quelque chose ; faux après un refus immédiat, même si des résultats plus anciens n'ont pas été relus.</summary>
    private bool _mayHaveWritten;

    /// <summary>La phrase d'état à la fin du dernier audit, sans le refus d'un choix qui la suit parfois.</summary>
    private string _auditEnd = string.Empty;

    private CancellationTokenSource? _auditStop;
    private bool _auditStopped;
    private bool _canStopAudit;

    /// <summary>L'audit en cours peut être arrêté : il se fait sans droits, dans ce processus.</summary>
    public bool CanStopAudit
    {
        get => _canStopAudit;
        private set => SetProperty(ref _canStopAudit, value);
    }

    /// <summary>Le dernier audit a été arrêté par la personne avant la fin.</summary>
    internal bool AuditWasStopped => _auditStopped;

    /// <summary>Arrête l'audit en cours s'il peut l'être ; sinon, ne fait rien (l'audit du moteur va jusqu'au bout).</summary>
    internal void StopAudit()
    {
        if (CanStopAudit)
        {
            _auditStop?.Cancel();
        }
    }

    /// <summary>
    /// Audit en échec : chaque module a pu recevoir son nouveau résultat avant la panne. Tous reviennent sur le dernier
    /// audit complet, pour que l'affichage par module dise la même chose que le reste de la page.
    /// </summary>
    private void ShowLastResults()
    {
        var last = _results.ToDictionary(r => r.ModuleId);
        foreach (var module in Modules)
        {
            module.SetResult(last.GetValueOrDefault(module.Id));
            module.AuditState = last.ContainsKey(module.Id) ? AuditState.Done : AuditState.Pending;
        }

        OnPropertyChanged(nameof(SelectedModuleFindings));
    }

    private System.Windows.Threading.DispatcherTimer? _auditClock;
    private DateTime _auditStarted;

    /// <summary>« 12 s » pendant l'audit : l'attente paraît plus courte quand elle se voit avancer.</summary>
    public string AuditElapsedText { get; private set; } = string.Empty;

    private void StartAuditClock()
    {
        _auditStarted = DateTime.UtcNow;
        AuditElapsedText = string.Empty;
        OnPropertyChanged(nameof(AuditElapsedText));
        if (Application.Current is null)
        {
            return;
        }

        _auditClock ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _auditClock.Tick -= OnAuditClockTick;
        _auditClock.Tick += OnAuditClockTick;
        _auditClock.Start();
    }

    private void OnAuditClockTick(object? sender, EventArgs e)
    {
        AuditElapsedText = T("{0} s écoulées", (int)(DateTime.UtcNow - _auditStarted).TotalSeconds);
        OnPropertyChanged(nameof(AuditElapsedText));
    }

    private void StopAuditClock()
    {
        _auditClock?.Stop();
        AuditElapsedText = string.Empty;
        OnPropertyChanged(nameof(AuditElapsedText));
    }

    /// <summary>Les choix restent modifiables pendant un audit : ceux enregistrés entre-temps priment sur ceux lus à son début.</summary>
    private async Task<EngineSnapshot> WithCurrentChoicesAsync(EngineSnapshot context)
    {
        try
        {
            var current = await Task.Run(() => PreferencesStore.Load());
            var refreshed = context with { Preferences = current };
            _lastContext = refreshed;
            return refreshed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Maus.Core.Fixes.JournalUnsafeException or Maus.Core.Engine.Broker.EngineException)
        {
            return context;
        }
    }

    /// <summary>Relance un seul module (après un choix de l'utilisateur) et met à jour l'affichage et les corrections.</summary>
    private async Task RefreshModulesAsync(params string[] moduleIds)
    {
        // Audit sans droits : relancer un module passerait par le moteur, et mêlerait ses résultats à ceux de cet audit. Aucun module nommé :
        // ce choix ne change ni les constats ni les corrections affichés. « C'est fait, vérifiez » (RecheckFromSimpleHomeAsync) relit,
        // lui, un point d'un audit sans droits, sans droits aussi.
        if (_lastContext is null || IsLimitedAudit || moduleIds.Length == 0)
        {
            return;
        }

        foreach (var id in moduleIds)
        {
            if (await Engine.RunModuleAsync(id, CancellationToken.None) is not { } result)
            {
                continue;
            }

            ShowModuleResult(result);
        }

        await ShowRefreshedModulesAsync();
    }

    /// <summary>
    /// Le module relu remplace son résultat dans l'audit affiché. <paramref name="withoutRights"/> : relu dans ce processus, sans droits
    /// et sans rien demander, ce qui ne se fait que sur un audit lui-même fait sans droits (jamais deux sortes de lectures dans un même audit).
    /// </summary>
    private Task<ModuleResult?> ReadModuleAgainAsync(string moduleId, bool withoutRights) =>
        withoutRights && EngineHost.OnDemand is { } onDemand
            ? onDemand.RunModuleWithoutRightsAsync(moduleId, CancellationToken.None)
            : Engine.RunModuleAsync(moduleId, CancellationToken.None);

    private void ShowModuleResult(ModuleResult result)
    {
        _results = [.. _results.Where(r => r.ModuleId != result.ModuleId), result];
        Modules.FirstOrDefault(m => m.Id == result.ModuleId)?.SetResult(result);
    }

    /// <summary>Après un audit avec droits : les corrections, les marques et le tableau de bord suivent le module relu.</summary>
    private async Task ShowRefreshedModulesAsync()
    {
        OnPropertyChanged(nameof(SelectedModule));
        var keepMarks = RefreshComparedMarksAsync();
        await ReplanAsync();
        RefreshDashboard();
        await keepMarks;
    }

    private async Task SaveReportAsync()
    {
        if (_lastContext is null)
        {
            return;
        }

        var path = PickReportPath(T("MAUS-rapport") + $"-{DateTime.Now:yyyy-MM-dd-HHmm}.html");
        if (path is null)
        {
            return;
        }

        SavedReport = null;

        try
        {
            var extension = Path.GetExtension(path);
            if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase) || extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
            {
                var privacy = PrivacyFilter.ForCurrentUser();
                var isCsv = extension.Equals(".csv", StringComparison.OrdinalIgnoreCase);

                // CSV avec marque UTF-8 : sans elle, Excel affiche mal les accents.
                var findings = CurrentReport(_lastContext) with { Notice = _notReadAgain ? AuditReport.NotReadAgainNote : null };
                await File.WriteAllTextAsync(path, isCsv ? FindingsCsv.Build(findings, privacy, RegionalCulture) : findings.ToJson(privacy), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: isCsv));
                Say(T("Constats enregistrés : {0}", path) + (findings.Notice is { } notice ? Environment.NewLine + notice : string.Empty));
                SavedReport = CanShowInFolder ? path : null;
                return;
            }

            var (input, missing) = await ReportInputAsync(_lastContext);
            await File.WriteAllTextAsync(path, HtmlReport.Build(input), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Say(ReportSaved(path, missing));
            SavedReport = CanShowInFolder ? path : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Maus.Core.Engine.Broker.EngineException)
        {
            Say(T("Le rapport n'a pas pu être enregistré : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
        }
    }

    private static string ReportSaved(string path, string? missing) =>
        T("Rapport enregistré : {0} (ouvrez-le avec votre navigateur).", path) + (missing is null ? string.Empty : Environment.NewLine + missing);

    /// <summary>Le dernier rapport enregistré que MAUS peut montrer, jusqu'à l'audit suivant ou au prochain enregistrement ; <c>null</c> sinon.</summary>
    public string? SavedReport
    {
        get => _savedReport;
        private set
        {
            if (SetProperty(ref _savedReport, value))
            {
                OnPropertyChanged(nameof(HasSavedReport));
            }

            if (_simpleHome is { } home)
            {
                // L'accueil simple ne montre la réponse, et donc le bouton, que s'il est affiché.
                home.HasSavedReport = value is not null && IsSimpleHomeShown;
            }
        }
    }

    private string? _savedReport;

    public bool HasSavedReport => SavedReport is not null;

    /// <summary>L'Explorateur, sur le fichier donné ; remplaçable pour les tests.</summary>
    internal Action<string> ShowInFolder { get; init; } = ShellLauncher.ShowInFolder;

    /// <summary>L'Explorateur, sur le dossier donné ; remplaçable pour les tests.</summary>
    internal Action<string> OpenFolder { get; init; } = ShellLauncher.OpenFolder;

    /// <summary>
    /// MAUS lancé « en tant qu'administrateur » : pas de bouton à côté d'un rapport ou d'un contrôle technique enregistré, la réponse donne
    /// l'emplacement. Remplaçable pour les tests.
    /// </summary>
    internal bool CanShowInFolder { get; set; } = !Environment.IsPrivilegedProcess;

    private ICommand? _showSavedReport;
    private ICommand? _showSavedCheck;

    public ICommand ShowSavedReportCommand => _showSavedReport ??= new AsyncCommand(ShowReportInFolder);

    public ICommand ShowSavedCheckCommand => _showSavedCheck ??= new AsyncCommand(() => ShowSaved(Workshop.SavedCheck, gone => Workshop.ShowCheckHint(gone)));

    private void ShowReportInFolder() => ShowSaved(SavedReport, gone =>
    {
        SavedReport = null;
        Say(gone);
    });

    /// <summary>Montre le document ; déplacé ou renommé depuis, son dossier.</summary>
    /// <param name="path">Le document enregistré ; <c>null</c> s'il n'y en a pas.</param>
    /// <param name="gone">Ni l'un ni l'autre n'est plus là : la phrase à dire, à la place du bouton.</param>
    private void ShowSaved(string? path, Action<string> gone)
    {
        if (path is null)
        {
            return;
        }

        if (File.Exists(path))
        {
            ShowInFolder(path);
        }
        else if (Path.GetDirectoryName(path) is { } folder && Directory.Exists(folder))
        {
            OpenFolder(folder);
        }
        else
        {
            gone(T("MAUS ne retrouve plus le dossier de ce document : il a été déplacé, renommé ou supprimé, ou son disque n'est plus branché."));
        }
    }

    /// <summary>
    /// Le dernier audit et les corrections du jour, comparés à l'audit d'avant la première : la même matière pour le rapport et pour le contrôle
    /// technique. Celles faites depuis l'ouverture de MAUS y sont toutes ; celles d'avant l'ouverture viennent du journal, car une correction
    /// peut demander un redémarrage, qui ferme MAUS.
    /// </summary>
    /// <param name="everySession">
    /// Le contrôle technique annonce les corrections du jour : il donne aussi celles qu'il connaît après un audit sans droits, sans rien comparer.
    /// </param>
    /// <returns>La matière, et une phrase à dire quand des corrections du jour ont pu ne pas y entrer ; <c>null</c> sinon.</returns>
    private async Task<(HtmlReportInput Input, string? Missing)> ReportInputAsync(EngineSnapshot context, bool everySession = false)
    {
        var after = CurrentReport(context);

        // Test sans droits refait après les corrections : il ne se compare pas à l'audit d'avant, le rapport ne montre que lui. Refait par un
        // changement de langue, que la personne n'a pas demandé pour cela : le rapport garde les corrections (voir ForgetPlan).
        var onlyAudit = !everySession && _lastApplied is null && IsLimitedAudit;
        IReadOnlyList<AppliedSession> applied = onlyAudit ? [] : _appliedHere;
        var missing = onlyAudit ? FixesMayBeMissing(_appliedHere.Exists(a => a.Session?.Entries.Count > 0)) : await ReadFixesOfTheDayAsync();
        var elsewhere = onlyAudit ? [] : FixesFromTheJournal();
        List<JournalSession> journal = [.. Sessions.Select(s => s.Session)];
        var states = elsewhere.Count > 0 ? MarkComeBack(journal) : [];
        var sessions = elsewhere.ConvertAll(s => new ReportedSession(s, NotesOf(s, journal, states)));
        foreach (var part in applied)
        {
            if (part.Session is { } session && (session.Entries.Count > 0 || part.Verified.Count > 0))
            {
                sessions.Add(new(await CurrentStateOfAsync(session), part.Verified));
            }
        }

        sessions = [.. sessions.OrderBy(s => s.Session.CreatedAt)];
        var firstElsewhere = elsewhere.Select(s => (DateTimeOffset?)s.CreatedAt).Min();
        var sinceHere = applied.Count > 0 && !(firstElsewhere < applied[0].Before.CreatedAt);
        return (new HtmlReportInput
        {
            // Un audit fait sans droits ne se compare pas à l'audit d'avant. Journal lu en partie : la première correction n'est pas connue.
            Before = sinceHere && !IsLimitedAudit ? applied[0].Before : null,
            BeforeSnapshot = !sinceHere && !IsLimitedAudit && _journalNotice is null && firstElsewhere is { } first && _currentSnapshot is { } current
                ? AuditComparison.BeforeFixes(_snapshots, first, current)
                : null,
            After = after,
            NotReadAgain = _notReadAgain || elsewhere.Exists(s => s.CreatedAt > _auditAt),
            EarlierSessions = [.. sessions.SkipLast(1)],
            Session = sessions.LastOrDefault()?.Session,
            Outcomes = sessions.LastOrDefault()?.Outcomes ?? [],
            VisitActions = await ActionsOfTheDayAsync(),
            Privacy = PrivacyFilter.ForCurrentUser(),
        }, missing);
    }

    /// <summary>
    /// Ce que MAUS a lancé d'autre que des corrections, aux mêmes jours qu'elles : les réparations de Windows gardées sur ce PC, et les mises
    /// à jour de logiciels de cette ouverture, dont MAUS ne connaît pas le résultat.
    /// </summary>
    private async Task<IReadOnlyList<VisitAction>> ActionsOfTheDayAsync()
    {
        await _repairsLoaded;
        return
        [
            .. _repairs.Select(r => new VisitAction(r.At, T("Réparation de Windows"), r.Text))
                .Concat(_softwareLaunches.Select(l => new VisitAction(l.At,
                    Plural(l.Count, T("Mise à jour de {0} logiciel"), T("Mise à jour de {0} logiciels")),
                    T("Lancée dans une fenêtre de commande. MAUS n'en connaît pas le résultat."))))
                .Where(a => a.At.LocalDateTime.Date >= _auditAt.LocalDateTime.Date),
        ];
    }

    /// <summary>Lit le journal s'il ne l'a pas encore été en entier et si cela ne demande rien à Windows.</summary>
    /// <returns>Ce qu'il faut dire des corrections du jour qui n'ont pas pu être lues ; <c>null</c> s'il ne manque rien.</returns>
    private async Task<string?> ReadFixesOfTheDayAsync()
    {
        // Pendant des corrections ou une annulation, le journal change : la liste lue avant elles suffit.
        // Lu en partie, ou pas du tout : la réponse invite à réessayer, chaque enregistrement relit donc.
        if ((!_journalRead || _journalNotice is not null) && !IsWriting && CanReadJournalSilently())
        {
            try
            {
                await RefreshJournalAsync(withoutAsking: true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Maus.Core.Diagnostics.CrashLog.Write(ex, "lecture du journal pour le rapport");
                return T("Le journal des corrections n'a pas pu être lu : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
            }
        }

        return _journalRead ? _journalNotice : FixesMayBeMissing(known: false);
    }

    /// <summary>
    /// Les corrections du jour ne sont pas dans le document, ou on ne le sait pas : la phrase qui le dit. Rien si le journal, lu en entier,
    /// n'en a aucune, ou si aucun audit complet n'a eu lieu ce jour-là : une correction en demande un.
    /// </summary>
    /// <param name="known">Des corrections laissées de côté sont connues.</param>
    private string? FixesMayBeMissing(bool known) =>
        known || FixesFromTheJournal().Count > 0
            || (!(_journalRead && _journalNotice is null) && _snapshots.Exists(s => !s.Weekly && s.At.LocalDateTime.Date == _auditAt.LocalDateTime.Date))
            ? T("Des corrections faites aujourd'hui manquent peut-être dans ce document. Pour les y mettre : cliquez sur « Toutes les fonctionnalités », relancez l'audit, puis enregistrez de nouveau.")
            : null;

    /// <summary>
    /// Les séances du jour que cette fenêtre n'a pas faites, telles que le journal les garde. Il est commun à tout le PC et ce document peut être
    /// remis à quelqu'un d'autre : une séance d'un autre compte, ou dont le compte n'est pas connu, n'y entre pas.
    /// </summary>
    private List<JournalSession> FixesFromTheJournal() =>
    [
        .. Sessions.Select(s => s.Session).Where(s => s.Entries.Count > 0
            && !string.IsNullOrEmpty(s.UserSid) && string.Equals(s.UserSid, _accountSid, StringComparison.OrdinalIgnoreCase)
            && s.CreatedAt.LocalDateTime.Date >= _auditAt.LocalDateTime.Date
            && !_appliedHere.Exists(a => a.Session?.Id == s.Id)),
    ];

    /// <summary>
    /// Ce qu'il faut dire de ces corrections à la place de « Appliqué » : celles qui ne sont plus en place, d'après le même contrôle que
    /// l'Historique, puis ce que MAUS avait noté de leur effet. Une attente finie depuis (redémarrage) n'est plus dite.
    /// </summary>
    /// <param name="session">Séance du jour, faite avant l'ouverture de cette fenêtre.</param>
    /// <param name="journal">Toutes les séances lues : l'une d'elles a pu défaire une correction de celle-ci.</param>
    /// <param name="states">L'état de chaque correction (<see cref="MarkComeBack"/>).</param>
    private List<VerifiedOutcome> NotesOf(JournalSession session, List<JournalSession> journal, Dictionary<(string SessionId, string ChangeId), Maus.Core.Follow.FixHoldState> states)
    {
        List<VerifiedOutcome> notes = [];
        foreach (var change in session.Entries.Where(e => e.State == EntryState.Applied).GroupBy(e => e.ChangeId, StringComparer.Ordinal))
        {
            var note = change.Select(e => FixVerification.NoteOf(e, session.CreatedAt, LastBoot, SessionOpened)).FirstOrDefault(n => n is not null);
            var known = states.TryGetValue((session.Id, change.Key), out var state);
            var text = !known || state == Maus.Core.Follow.FixHoldState.NotChecked ? note
                : state == Maus.Core.Follow.FixHoldState.NotInPlace
                    ? session.UndoneElsewhereAt(journal, change.Key, _accountSid) is null ? NoLongerInPlace(note) : T("Annulé depuis")

                    // En place, et le constat du même nom est maintenant conforme : « sans effet » ne vaut plus.
                    : FixVerification.IsNoEffectNote(note) && IsConform(change.Key) ? null
                    : note;
            if (text is not null)
            {
                notes.Add(new(new ChangeOutcome(change.Key, change.First().ChangeTitle, ChangeStatus.Applied, text), EffectCheck.NotChecked, text));
            }
        }

        return notes;
    }

    /// <summary>Le dernier audit de cette fenêtre trouve conforme le constat de ce nom.</summary>
    private bool IsConform(string findingId) => _results.SelectMany(r => r.Findings).Any(f => f.Id == findingId && f.Status == FindingStatus.Ok);

    /// <summary>Le contrôle est daté : après un audit sans droits, c'est celui du dernier audit complet.</summary>
    private string NoLongerInPlace(string? note) => WithNote(
        T("Appliquée, mais le contrôle du {0:g} ne la voit pas en place : l'ancien réglage est revenu, ou elle n'a pas pris effet.",
            (Maus.Core.Follow.WindowsUndid.LastAudit(_snapshots)?.At ?? _auditAt).LocalDateTime),
        note);

    /// <summary>
    /// La séance telle que le journal la garde maintenant (une correction a pu être annulée depuis). Sans droits, relire le journal
    /// demanderait une autorisation pour un simple complément : sa dernière lecture suffit, sinon la séance gardée.
    /// </summary>
    private async Task<JournalSession> CurrentStateOfAsync(JournalSession session) =>
        (EngineHost.IsElevated ? await Engine.LoadSessionAsync(session.Id, CancellationToken.None) : null)
            ?? Sessions.FirstOrDefault(s => s.Session.Id == session.Id)?.Session ?? session;

    /// <summary>Dernier audit, modules dans l'ordre de l'interface.</summary>
    private AuditReport CurrentReport(EngineSnapshot context) =>
        AuditReport.Create(context, _results.OrderBy(r => Modules.IndexOf(Modules.First(m => m.Id == r.ModuleId))).ToList());
}
