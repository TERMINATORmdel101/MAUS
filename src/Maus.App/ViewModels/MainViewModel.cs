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
internal sealed record AuditHistories(Maus.Core.Workshop.BenchmarkHistory Health, Maus.Core.Workshop.BenchmarkHistory Measures, AuditSnapshotStore Snapshots, MissedAlertNote? MissedAlert = null, Maus.Core.Follow.HealthLogStore? HealthLog = null, Maus.Core.Follow.HealthNoteStore? HealthNotes = null, WeeklyAttempts? WeeklyAttempts = null)
{
    public static AuditHistories Default => new(Maus.Core.Workshop.BenchmarkHistory.CreateHealth(), Maus.Core.Workshop.BenchmarkHistory.CreateMeasures(), AuditSnapshotStore.CreateDefault(), MissedAlertNote.CreateDefault(), Maus.Core.Follow.HealthLogStore.CreateDefault(), Maus.Core.Follow.HealthNoteStore.CreateDefault(), Maus.Core.Reporting.WeeklyAttempts.CreateDefault());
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
        Profiles = FixProfile.All.Select(p => new ProfileViewModel(p, () => ApplyProfile(p))).ToList();
        _gameBarChoice = GameBarOptions[0];
        _laptopChoice = LaptopOptions[0];
        LoadHealthTrend();
        LoadSnapshots();
        LoadMissedAlert();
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
    /// Contrôle technique du PC : le dernier audit, les résultats du bilan complet et les corrections faites depuis l'ouverture de MAUS, sur
    /// une page où le nom du compte et celui du PC sont masqués.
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
            var html = HtmlReport.Build(await ReportInputAsync(context, everySession: true) with { TestLines = [.. Workshop.FullCheckLines], TestsAt = Workshop.FullCheckAt });
            await File.WriteAllTextAsync(path, html, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Workshop.ShowCheckHint(T("Rapport enregistré : {0} (ouvrez-le avec votre navigateur).", path));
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

    /// <summary>Question du premier lancement sur un portable ; <c>null</c> = « plus tard ».</summary>
    public Func<LaptopPowerChoice?> AskLaptopChoice { get; init; } = () =>
    {
        var window = new LaptopChoiceWindow { Owner = Application.Current?.MainWindow };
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

        IsRunning = true;
        Completed = 0;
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
                StatusText = T("Audit en cours… {0}/{1}", Completed, ModuleCount);
            });

            var run = await Engine.RunAuditAsync(progress, CanStopAudit ? stop.Token : CancellationToken.None);
            var context = run.Snapshot;
            SystemSummary = T("{0} {1} (build {2})", context.Windows.ProductName, context.Windows.DisplayVersion, context.Windows.FullBuild) + " · " +
                            $"{Labels.Of(context.Hardware.FormFactor)} · {context.Hardware.Cpu.DisplayName}";
            _results = [.. run.Results];
            // Les comptes sont déjà sous le score et dans « À traiter d'abord » : ici, seulement l'heure de l'audit.
            StatusText = context.IsElevated ? T("Audit terminé à {0:t}.", DateTime.Now) : T("Audit sans droits administrateur terminé à {0:t}.", DateTime.Now);
            OnPropertyChanged(nameof(SelectedModule));

            _lastContext = context;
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
            _auditStop = null;
            CanStopAudit = false;
            _notReadAgain = !fresh && (_notReadAgain || _onlyVerifying);
            IsRunning = false;
            StopAuditClock();
            RefreshShownFollowCards();

            // Un choix refusé pendant cet audit : l'accueil simple le dit dans son bandeau ; ailleurs, la phrase d'état ne montrait
            // que l'avancement.
            _auditEnd = StatusText;
            if (_refusedChoice is { } refusal && !IsSimpleHomeShown)
            {
                StatusText += " " + refusal;
            }

            // Audit de vérification : c'est la fin des corrections ou de l'annulation qui se dit.
            if (!_onlyVerifying && !forLanguage)
            {
                AnnounceEnd(StatusText);
            }
        }

        return fresh;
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
        // ce choix ne change ni les constats ni les corrections affichés.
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

            _results = [.. _results.Where(r => r.ModuleId != id), result];
            Modules.FirstOrDefault(m => m.Id == id)?.SetResult(result);
        }

        OnPropertyChanged(nameof(SelectedModule));
        RefreshComparedMarks();
        await ReplanAsync();
        RefreshDashboard();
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
                return;
            }

            var html = HtmlReport.Build(await ReportInputAsync(_lastContext));
            await File.WriteAllTextAsync(path, html, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Say(T("Rapport enregistré : {0} (ouvrez-le avec votre navigateur).", path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Maus.Core.Engine.Broker.EngineException)
        {
            Say(T("Le rapport n'a pas pu être enregistré : {0}", Maus.Core.Diagnostics.ErrorText.For(ex)));
        }
    }

    /// <summary>
    /// Le dernier audit et les corrections faites depuis l'ouverture de MAUS, comparés à l'audit d'avant la première : la même matière pour
    /// le rapport et pour le contrôle technique.
    /// </summary>
    /// <param name="everySession">
    /// Le contrôle technique annonce les corrections faites depuis l'ouverture : il les donne aussi après un audit sans droits, sans rien comparer.
    /// </param>
    private async Task<HtmlReportInput> ReportInputAsync(EngineSnapshot context, bool everySession = false)
    {
        var after = CurrentReport(context);

        // Test sans droits refait après les corrections : il ne se compare pas à l'audit d'avant, le rapport ne montre que lui. Refait par un
        // changement de langue, que la personne n'a pas demandé pour cela : le rapport garde les corrections (voir ForgetPlan).
        IReadOnlyList<AppliedSession> applied = !everySession && _lastApplied is null && IsLimitedAudit ? [] : _appliedHere;
        var sessions = new List<ReportedSession>();
        foreach (var part in applied)
        {
            if (part.Session is { } session && (session.Entries.Count > 0 || part.Verified.Count > 0))
            {
                sessions.Add(new(await CurrentStateOfAsync(session), part.Verified));
            }
        }

        return new HtmlReportInput
        {
            // Un audit fait sans droits ne se compare pas à l'audit d'avant.
            Before = applied.Count > 0 && !IsLimitedAudit ? applied[0].Before : null,
            After = after,
            NotReadAgain = _notReadAgain,
            EarlierSessions = [.. sessions.SkipLast(1)],
            Session = sessions.LastOrDefault()?.Session,
            Outcomes = sessions.LastOrDefault()?.Outcomes ?? [],
            Privacy = PrivacyFilter.ForCurrentUser(),
        };
    }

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
