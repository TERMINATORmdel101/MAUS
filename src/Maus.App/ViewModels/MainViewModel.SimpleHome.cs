using System.ComponentModel;
using System.Windows;
using Maus.App.Views;
using Maus.Core;
using Maus.Core.Diagnostics;
using Maus.Core.Fixes;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using Maus.Core.Simple;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>
/// L'accueil simple (refonte 0.8.8, « comme un bébé ») branché sur le reste de MAUS : le test est l'audit habituel, le constat vient de
/// <see cref="SimpleVerdict"/>, « Réparer » passe par <see cref="PrepareSimpleRepairAsync"/> puis <see cref="ApplySimpleRepairAsync"/>
/// (point de restauration, confirmation habituelle, questions du moteur), « Annuler » par l'annulation habituelle d'une séance.
/// En mode simple, la barre de gauche n'est cachée que sur l'accueil, tant que « Plus d'outils » n'a pas été demandé.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Les cinq étapes de l'écran simple et leurs modules (dans l'ordre affiché).</summary>
    internal static readonly string[][] SimpleStepModules =
    [
        ["M01", "M02", "M03", "M20"],
        ["M05", "M06", "M07", "M12"],
        ["M11", "M19"],
        ["M04", "M08", "M13"],
        ["M09", "M10", "M14", "M15", "M16", "M17", "M18"],
    ];

    /// <summary>Le seul module qui attend une réponse d'Internet pendant plus de quelques secondes (<see cref="Maus.Core.Modules.M03Updates.WindowsUpdateModule"/>).</summary>
    private const string WindowsUpdateModuleId = "M03";

    private SimpleHomeViewModel? _simpleHome;
    private bool _moreTools;
    private bool _simpleBusy;

    /// <summary>La séance de la dernière réparation faite depuis cet écran, pour l'annuler d'ici.</summary>
    private JournalSession? _homeSession;

    /// <summary>Le modèle de l'écran simple, créé au premier usage et relié à ce modèle-ci.</summary>
    public SimpleHomeViewModel SimpleHome => _simpleHome ??= CreateSimpleHome();

    /// <summary>
    /// Barre de gauche (et ses réglages du bas) : toujours en mode technicien ; en mode simple, partout sauf sur l'accueil, et sur
    /// l'accueil après « Plus d'outils ». Les raccourcis Ctrl+1 à Ctrl+7 marchent toujours : changer de page fait revenir la barre.
    /// </summary>
    public bool ShowNavBar => IsHomeComplete || SelectedTab != TabHome || _moreTools;

    /// <summary>Accueil simple sans la barre : les réglages (langue, aide, paramètres) passent en haut à droite.</summary>
    public bool ShowTopSettings => !ShowNavBar;

    /// <summary>
    /// Bandeau « mode limité » et son bouton « Toutes les fonctionnalités » : pas sur l'accueil simple, qui annonce lui-même la demande
    /// d'autorisation au moment de réparer, ou de vérifier le reste. Le bandeau vert « droits ouverts » reste partout.
    /// </summary>
    public bool ShowLimitedBannerHere => ElevationState.Current.ShowLimitedBanner && ShowNavBar;

    /// <summary>« Que se passe-t-il ? » (les outils par symptôme) : sous l'écran simple, après « Plus d'outils ».</summary>
    public bool ShowSymptoms => IsHomeSimple && _moreTools;

    /// <summary>« Plus d'outils » : la barre revient sur l'accueil, pour cette ouverture de MAUS.</summary>
    internal void ShowMoreTools()
    {
        _moreTools = true;
        if (_simpleHome is { } home)
        {
            home.MoreToolsShown = true;
        }

        NotifyNavBar();
    }

    /// <summary>
    /// Changement de langue : la nouvelle fenêtre garde la barre que la personne avait fait revenir, ce que l'accueil proposait encore
    /// après des corrections (annuler les dernières, redémarrer l'Explorateur), les cartes « Quoi de neuf » et du dernier plantage pas encore fermées, l'alerte de la
    /// semaine restée sans réponse, et ce que le rapport et le contrôle technique réunissent : corrections de cette ouverture et tests.
    /// </summary>
    internal void KeepMoreToolsOf(MainViewModel replaced)
    {
        if (replaced._moreTools)
        {
            ShowMoreTools();
        }

        NeedsExplorerRestart = replaced.NeedsExplorerRestart;
        _laptopQuestionAsked = replaced._laptopQuestionAsked;
        KeepWhatsNewOf(replaced);
        KeepLastCrashOf(replaced);
        KeepMissedAlertOf(replaced);
        KeepAppliedOf(replaced);
        Workshop.KeepResultsOf(replaced.Workshop);

        // Seulement ce que l'ancienne fenêtre proposait encore d'annuler : sans droits, celle-ci ne relit pas le journal.
        if (replaced.CanUndoFromHome)
        {
            _homeSession = replaced._homeSession;
            SimpleHome.KeepDoneFamilyOf(replaced.SimpleHome);
        }
    }

    private void NotifyNavBar()
    {
        OnPropertyChanged(nameof(ShowNavBar));
        OnPropertyChanged(nameof(ShowTopSettings));
        OnPropertyChanged(nameof(ShowLimitedBannerHere));
        OnPropertyChanged(nameof(ShowSymptoms));
    }

    private void HookSimpleLayout() =>
        PropertyChangedEventManager.AddHandler(ElevationState.Current, OnElevationStateChanged, nameof(ElevationState.ShowLimitedBanner));

    private void OnElevationStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ShowLimitedBannerHere));
        OnPropertyChanged(nameof(RestorePointsText));
        if (_simpleHome is { } home)
        {
            home.NeedsPermission = !ElevationState.Current.IsFull;
        }
    }

    private SimpleHomeViewModel CreateSimpleHome()
    {
        var lastTest = LastTestStarted();
        var home = new SimpleHomeViewModel
        {
            UnsignedNote = ElevationOfferWindow.IsUnsignedCopy(Environment.ProcessPath)
                ? ElevationOfferWindow.UnsignedText
                : null,
            StartTest = StartSimpleTestAsync,
            StopTest = () =>
            {
                StopAudit();
                return Task.CompletedTask;
            },
            CheckRest = CheckRestFromSimpleHomeAsync,
            Prepare = PrepareFromSimpleHomeAsync,
            Apply = ApplyFromSimpleHomeAsync,
            Undo = UndoFromSimpleHomeAsync,
            SeeRemaining = () =>
            {
                SeeRemainingFromSimpleHome();
                return Task.CompletedTask;
            },
            SaveReport = SaveReportAsync,
            ShowSavedReport = () =>
            {
                ShowReportInFolder();
                return Task.CompletedTask;
            },
            RestartExplorer = RestartExplorerFromSimpleHomeAsync,
            RestartPc = RestartPcFromSimpleHomeAsync,
            ToolOf = ToolOf,
            SeeDetails = () =>
            {
                OpenWholeFindings();
                return Task.CompletedTask;
            },
            SeeHistory = () =>
            {
                SelectedTab = TabHistory;
                return Task.CompletedTask;
            },
            SeeFix = finding =>
            {
                SeeFixFromSimpleHome(finding);
                return Task.CompletedTask;
            },
            SeeFinding = line =>
            {
                ShowModuleFindings(line.ModuleId);
                return Task.CompletedTask;
            },
            Recheck = RecheckFromSimpleHomeAsync,
            MoreTools = () =>
            {
                ShowMoreTools();
                return Task.CompletedTask;
            },
            Symptoms = () =>
            {
                ShowSymptomList();
                return Task.CompletedTask;
            },
        };
        home.NeedsPermission = !ElevationState.Current.IsFull;
        home.MoreToolsShown = _moreTools;
        home.LastTest = lastTest;
        home.LastFix = RememberedFix();
        home.FixesCutAt = FixesCutShort();
        TellFixesCutShort();
        home.RestartNote = HasRestartPending ? RestartPendingNote : null;
        ShowWeeklyProblems(home, lastTest);
        PropertyChanged += OnMainChangedForSimpleHome;

        // Un audit déjà fait dans cette ouverture (mode technicien quitté, par exemple) : son constat, pas l'écran de départ.
        if (IsRunning)
        {
            home.BeginTest(CanStopAudit);
        }
        else if (HasAudit)
        {
            ShowSimpleResults(home);
        }
        else
        {
            home.Notice = _openingNotice;
        }

        if (!IsRunning)
        {
            ShowJournalAlert(home);
        }

        return home;
    }

    /// <summary>
    /// La réponse à un geste fait sur l'accueil : dans la phrase d'état et, l'accueil simple ne la montrant pas, dans son bandeau.
    /// Pas pour chaque étape d'un travail : le bandeau est lu à voix haute.
    /// </summary>
    /// <param name="duringStep">La phrase ne vaut que tant que l'écran simple reste à la même étape.</param>
    private void Say(string text, bool duringStep = false)
    {
        StatusText = text;
        if (!IsHomeSimple || SelectedTab != TabHome)
        {
            return;
        }

        if (duringStep)
        {
            SimpleHome.SayDuringStep(text);
        }
        else
        {
            SimpleHome.Notice = text;
        }
    }

    /// <summary>
    /// Une correction ou une annulation lancée d'une autre page, ou un audit, tourne encore : le bouton cliqué sur l'accueil répond au lieu de
    /// ne rien faire. L'écran reste à la même étape, et la phrase part à la fin de l'opération. Elle n'est que dans le bandeau : la phrase
    /// d'état, lue sur les autres pages, continue de suivre l'opération.
    /// </summary>
    private bool SaysBusyOnHome()
    {
        if (!IsWriting && !IsRunning)
        {
            return false;
        }

        SimpleHome.SayDuringStep(T("Une opération est en cours : attendez sa fin."));
        EndRefusalWhenFreeAsync().Forget("opération en cours : accueil simple");
        return true;
    }

    /// <summary>Pendant un travail de l'accueil simple (préparation, réparation, annulation) : ce que MAUS fait maintenant, sous le titre.</summary>
    private void SayWorkStep(string text)
    {
        if (_simpleBusy && _simpleHome is { } home)
        {
            home.WorkingDetail = text;
        }
    }

    /// <summary>
    /// Fin d'un test avec les droits d'un autre compte : le profil de la personne n'a pas été lu, et l'accueil simple le dit. Un avis plus
    /// pressant déjà dans le bandeau reste.
    /// </summary>
    private void ShowOtherAccount(SimpleHomeViewModel home)
    {
        if (!IsLimitedAudit)
        {
            home.Notice = home.LastingNotice ?? OtherAccountNotice;
        }
    }

    /// <summary>Ce que <see cref="ShowBanner"/> a écrit en dernier dans le bandeau de l'accueil simple.</summary>
    private string? _homeBanner;

    /// <summary>La phrase qui accompagne l'avis du journal dans ce bandeau (pourquoi rien n'est proposé, ce qu'il reste à faire).</summary>
    private string? _homeStanding;

    /// <summary>La réponse de « C'est fait, vérifiez », en dernier dans ce bandeau ; <c>null</c> s'il n'en montre pas.</summary>
    private string? _homeAnswer;

    /// <summary>L'avis du journal, puis <paramref name="standing"/>, le choix refusé et <paramref name="answer"/> : aucun ne cache les autres.</summary>
    private void ShowBanner(SimpleHomeViewModel home, string? standing, string? answer = null)
    {
        (_homeStanding, _homeAnswer) = (standing, answer);
        var parts = new[] { JournalAlert, standing, _refusedChoice, answer }.OfType<string>().ToList();
        _homeBanner = parts.Count == 0 ? null : string.Join(Environment.NewLine, parts);
        home.Notice = _homeBanner;
    }

    /// <summary>
    /// L'avis du journal (<see cref="JournalAlert"/>) dans le bandeau de l'accueil simple : quand il change, et à la fin d'un travail
    /// demandé (test, préparation, réparation), qui avait vidé le bandeau. Une réponse déjà affichée est plus récente : elle reste ;
    /// pourquoi ce PC n'a pas de correction ou ce qu'il reste à faire se lit avec l'avis. Un avis réglé s'en va.
    /// </summary>
    private void ShowJournalAlert(SimpleHomeViewModel home)
    {
        var shown = home.LastingNotice;
        if (shown is null)
        {
            ShowBanner(home, null);
        }
        else if (shown == _homeBanner)
        {
            ShowBanner(home, _homeStanding, _homeAnswer);
        }
        else if (shown == BlockingReason)
        {
            ShowBanner(home, BlockingReason);
        }
        else
        {
            ShowRefusal(home);
        }
    }

    /// <summary>
    /// Un choix refusé : il reste dans le bandeau jusqu'à ce qu'un choix soit enregistré, ou jusqu'au prochain test ou travail. Refusé
    /// pendant l'un d'eux, il attend sa fin.
    /// </summary>
    private string? _refusedChoice;

    /// <summary>
    /// Le choix refusé, à la suite de ce que le bandeau montre déjà (test arrêté, compte rendu, consigne), et l'avis d'une coupure devant ; sans
    /// l'un ni l'autre, rien ne change.
    /// </summary>
    private void ShowRefusal(SimpleHomeViewModel home)
    {
        if (_refusedChoice is not null || TellsCut)
        {
            var kept = home.LastingNotice == _homeBanner;
            ShowBanner(home, kept ? _homeStanding : home.LastingNotice, kept ? _homeAnswer : null);
        }
    }

    /// <summary>Un travail de l'accueil simple commence : le bandeau se vide, et un refus d'avant n'a plus à y revenir.</summary>
    private void BeginHomeWork(SimpleHomeViewModel home, string text)
    {
        _refusedChoice = null;
        home.BeginWork(text);
    }

    /// <summary>
    /// Un choix que MAUS n'a pas pu enregistrer ou suivre : dans la phrase d'état et, l'accueil simple ne la montrant pas, dans son
    /// bandeau, sans rien y cacher. Pendant un audit, dont l'avancement prend la place de cette phrase, il se dit aussi à la fin.
    /// </summary>
    private void SayRefusedChoice(string text)
    {
        StatusText = text;
        if (IsRunning || _simpleBusy)
        {
            _refusedChoice = text;
        }
        else if (IsSimpleHomeShown)
        {
            _refusedChoice = text;
            ShowRefusal(SimpleHome);
        }
    }

    /// <summary>Un choix vient d'être enregistré : le bandeau ne dit plus que le précédent ne l'a pas été.</summary>
    private void ForgetRefusedChoice()
    {
        if (_refusedChoice is null)
        {
            return;
        }

        _refusedChoice = null;
        if (_simpleHome is { LastingNotice: { } shown } home && shown == _homeBanner)
        {
            ShowBanner(home, _homeStanding, _homeAnswer);
        }
    }

    /// <summary>
    /// Un choix vient de changer les constats : la réponse de « C'est fait, vérifiez » peut parler d'un point qui n'est plus dans la liste.
    /// Elle part ; l'avis du journal et ce qu'il reste à faire restent.
    /// </summary>
    private void ForgetRecheckAnswer()
    {
        if (_homeAnswer is not null && _simpleHome is { } home && home.LastingNotice == _homeBanner)
        {
            ShowBanner(home, _homeStanding);
        }
    }

    /// <summary>L'écran simple suit l'audit, qu'il vienne de « Tester mon PC » ou d'ailleurs (droits ouverts, audit de vérification).</summary>
    private void OnMainChangedForSimpleHome(object? sender, PropertyChangedEventArgs e)
    {
        if (_simpleHome is not { } home)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(IsRunning) when IsRunning:
                // Préparation ou réparation en cours : l'écran reste sur « en cours », l'anneau suit l'audit.
                if (!_simpleBusy)
                {
                    home.BeginTest(CanStopAudit);
                }

                break;
            case nameof(IsRunning):
                home.WaitingText = null;
                if (!_simpleBusy && home.IsTesting)
                {
                    if (AuditWasStopped)
                    {
                        home.BackToResults(StatusText);
                        ShowRefusal(home);
                    }
                    else if (HasAudit)
                    {
                        ShowSimpleResults(home);
                        ShowJournalAlert(home);
                        ShowOtherAccount(home);
                    }
                    else
                    {
                        home.Reset(StatusText);
                        ShowRefusal(home);
                    }
                }

                break;
            case nameof(CanStopAudit):
                home.CanStop = CanStopAudit;
                break;
            case nameof(HasRestartPending):
                home.RestartNote = HasRestartPending ? RestartPendingNote : null;
                break;
            case nameof(JournalAlert) when !IsRunning && !_simpleBusy:
                // Journal lu ailleurs (Historique, Suivi). Pendant un travail de l'écran simple, c'est sa fin qui le dit.
                ShowJournalAlert(home);
                break;
            case nameof(NeedsExplorerRestart):
                home.MustRestartExplorer = NeedsExplorerRestart;
                if (!NeedsExplorerRestart)
                {
                    home.ExplorerRestarted();

                    // Fait : le bandeau ne le demande plus.
                    if (_homeStanding is not null && _homeStanding == EffectText(ChangeEffect.ExplorerRestart) && home.LastingNotice == _homeBanner)
                    {
                        ShowBanner(home, null, _homeAnswer);
                    }
                }

                break;
            case nameof(Completed) when IsRunning:
                var (steps, waits, percent) = SimpleProgress(Modules.Select(m => (m.Id, m.AuditState == AuditState.Done)), Completed, ModuleCount);
                if (_simpleBusy)
                {
                    home.ReportWork(percent);
                }
                else
                {
                    home.ReportProgress(steps, percent);
                }

                home.WaitingText = waits ? SimpleHomeViewModel.WindowsUpdateWaitText : null;
                break;
        }
    }

    /// <summary>
    /// Les étapes finies, s'il ne reste plus que Windows Update à attendre, et le pourcentage. Plusieurs modules tournent en même temps : une
    /// étape est faite quand tous les siens ont fini, sans attendre celles d'avant. Un module absent de la liste (non choisi, ou d'un autre
    /// type de PC) ne retient aucune étape ; tant qu'aucun module n'a fini, aucune étape n'est faite (les modules portent encore l'état du test d'avant).
    /// </summary>
    internal static (bool[] Steps, bool WaitsForWindowsUpdate, double Percent) SimpleProgress(IEnumerable<(string Id, bool Done)> modules, int completed, int total)
    {
        var left = modules.Where(m => !m.Done).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        return (
            [.. SimpleStepModules.Select(step => completed > 0 && !step.Any(left.Contains))],
            completed > 0 && left.SetEquals([WindowsUpdateModuleId]),
            total <= 0 ? 0 : 100.0 * completed / total);
    }

    /// <summary>Le constat de l'écran simple, d'après le dernier audit (et ses corrections, s'il s'est fait avec les droits).</summary>
    /// <param name="stay">Remplir de nouveau les listes sans changer d'étape : le test n'a pas été refait, l'écran n'a pas à bouger.</param>
    private void ShowSimpleResults(SimpleHomeViewModel home, bool stay = false)
    {
        // PC géré par une organisation (ou gestion illisible) : le moteur refuse toute correction. L'écran ne promet donc rien, ne
        // montre ni « Réparer » ni « Optimiser », et dit pourquoi.
        var blocked = IsFixingBlockedHere;

        // Sans la liste des corrections (audit sans droits, ou préparation qui a échoué), les cartes sont une estimation.
        var estimated = IsLimitedAudit || _planMissing;
        var verdict = SimpleVerdict.From(_results, estimated ? null : [.. Changes.Select(c => c.Change)], fixesBlocked: blocked);
        var scoreText = !HasScore ? string.Empty
            : IsScorePartial ? T("Score : {0} sur 100.", Score) + Environment.NewLine + T("Test partiel.")
            : T("Score : {0} sur 100.", Score);
        home.NeedsPermission = !ElevationState.Current.IsFull;
        home.WantedNote = WantedNote();
        home.CanUndo = CanUndoFromHome;
        home.MustRestartExplorer = NeedsExplorerRestart;
        home.CanAskPermission = !blocked;
        home.ShowResults(verdict, scoreText, _auditAt, estimated, score: HasScore ? Score : null, stay);
        ShowWeeklyProblems(home, _auditAt);
        if (blocked && !stay)
        {
            home.BackToResults(BlockingReason);
        }
    }

    /// <summary>Ce que le dernier test de cette fenêtre a vu, pour « Pourquoi mon PC est lent ? » ; <c>null</c> sans test.</summary>
    private SlowPcAnswer? SeenByLastTest() => SlowPcAnswer.From(_results, HasAudit ? _auditAt : null);

    /// <summary>La carte des problèmes de l'audit de la semaine : seulement s'il est le dernier audit gardé et qu'aucun test n'a été fait depuis.</summary>
    private void ShowWeeklyProblems(SimpleHomeViewModel home, DateTimeOffset? lastTest)
    {
        home.WeeklyProblemsTitle = LastAuditTitle;
        home.WeeklyProblems = _lastAudit is { Weekly: true } audit && (lastTest is null || lastTest < audit.At) ? _lastAuditProblems : [];
    }

    /// <summary>
    /// Avec les droits, un point marqué « voulu » ne compte nulle part : le constat rappelle combien il y en a, comme le rapport. Un test
    /// sans droits ne relit pas les marques : la copie de l'utilisateur sert seulement à dire pourquoi un point marqué revient, jamais à le cacher.
    /// </summary>
    private string? WantedNote() =>
        !IsLimitedAudit ? (HasScore ? HealthScore.WantedNote(_results) : null)
        : _lastContext is { } context
            && _results.SelectMany(r => r.Findings).Any(f => IsPriority(f.Status) && context.Preferences.Acknowledged.Any(a => a.FindingId == f.Id))
            ? T("Un point que vous avez marqué « voulu » peut revenir ici : MAUS ne relit vos marques qu'avec votre autorisation.")
            : null;

    /// <summary>
    /// Un choix fait ailleurs (« voulu », profil…) vient de changer les constats : l'écran simple suit. Pendant un test ou une réparation,
    /// rien : la fin de ce travail remplit l'écran.
    /// </summary>
    private void RefreshSimpleResults()
    {
        if (_simpleHome is { HasResults: true } home && HasAudit && !IsRunning && !_simpleBusy)
        {
            ShowSimpleResults(home, stay: true);
        }
    }

    private Task StartSimpleTestAsync() => SaysBusyOnHome() ? Task.CompletedTask : TestAndSayFailureAsync();

    /// <summary>Un audit demandé sur l'accueil simple, ou lancé seul à l'ouverture des droits.</summary>
    internal async Task TestAndSayFailureAsync()
    {
        // Test refusé ou échoué : le constat d'avant reste, et la raison est dite (l'arrêt demandé le dit déjà). De même si les corrections
        // n'ont pas pu être préparées. Pendant un travail de l'accueil, c'est lui qui le dit.
        if ((!await RunAuditAsync() || _planMissing) && !AuditWasStopped && !_simpleBusy && _simpleHome is { } home)
        {
            home.BackToResults(_auditEnd);
            ShowRefusal(home);
        }
    }

    /// <summary>« Vérifier aussi ces points » : droits, test avec droits, puis le constat. Aucune correction n'est proposée ni appliquée.</summary>
    private async Task CheckRestFromSimpleHomeAsync()
    {
        if (_simpleBusy || _simpleHome is not { } home || SaysBusyOnHome())
        {
            return;
        }

        _simpleBusy = true;
        try
        {
            BeginHomeWork(home, SimpleHomeViewModel.LookingText);
            var refused = await PrepareFullAuditAsync();
            if (HasAudit)
            {
                ShowSimpleResults(home);
            }

            if (refused is not null)
            {
                home.BackToResults(refused);
                ShowJournalAlert(home);
                return;
            }

            ShowJournalAlert(home);
            ShowOtherAccount(home);
        }
        finally
        {
            _simpleBusy = false;
        }
    }

    /// <summary>« Réparer » ou « Optimiser » : droits, test avec droits, puis la feuille cochée avec les corrections prêtes.</summary>
    private async Task PrepareFromSimpleHomeAsync(SimpleFamily family)
    {
        if (_simpleBusy || _simpleHome is not { } home || SaysBusyOnHome())
        {
            return;
        }

        _simpleBusy = true;
        try
        {
            BeginHomeWork(home, family == SimpleFamily.Repair ? T("MAUS prépare les réparations…") : T("MAUS prépare les optimisations…"));
            var ready = await PrepareSimpleRepairAsync(family);
            if (HasAudit)
            {
                ShowSimpleResults(home);
            }

            if (!ready)
            {
                home.BackToResults(SimpleRepairReport);
                ShowJournalAlert(home);
                return;
            }

            // La feuille est la seule confirmation : elle reprend ce que disait la fenêtre habituelle (avertissements, moment de
            // l'effet, stratégies de Windows ; le rappel légal est écrit sur la feuille), et, de l'onglet Corrections, le « À savoir » et
            // le « Gain » : sans lui, rien ne dirait qu'une optimisation ne rend pas toujours le PC plus rapide. Le mot reste devant :
            // « Ce réglage ne coupe plus le pare-feu de Windows. », sans « Gain : », se lirait comme l'état du PC avant la réparation.
            home.OpenConfirm(
                family,
                SimpleRepairChoices.Select(c => new SimpleRow(c.Title, ShownText.For(c.Why)!, undoable: true, tag: c, warning: ShownText.For(WarningOf(c.Change)),
                    effect: EffectSentence(c.Change.Effect),
                    risk: c.Change.RiskWithoutPolicy() is { } risk ? T("À savoir : {0}", ShownText.For(risk)) : null,
                    gain: c.Change.Gain is { } gain ? T("Gain : {0}", ShownText.For(gain)) : null)),
                policyNotice: PlannedChange.PolicyNoticeFor([.. SimpleRepairChoices.Select(c => c.Change)]),
                accountNotice: OtherAccountNotice);
            ShowJournalAlert(home);
        }
        finally
        {
            _simpleBusy = false;
        }
    }

    /// <summary>Le moment de l'effet, en une phrase sur la ligne de la feuille ; <c>null</c> s'il est immédiat.</summary>
    private static string? EffectSentence(ChangeEffect effect)
    {
        if (effect == ChangeEffect.Immediate)
        {
            return null;
        }

        var text = Labels.Of(ChangeViewModel.ShownEffect(effect));
        return char.ToUpper(text[0], Culture) + text[1..] + ".";
    }

    /// <summary>
    /// « Voir la correction » (« À faire vous-même ») : le chemin de « Corriger » dans les Constats, qui n'applique rien. La personne
    /// vient pour cette correction-là : les autres, cochées d'avance dans l'onglet, sont décochées et la phrase d'état le dit, pour
    /// que « Appliquer la sélection » ne prenne que ce qu'elle a choisi.
    /// </summary>
    private void SeeFixFromSimpleHome(Finding finding)
    {
        var others = Changes.Except(ChangesFor(finding)).Where(c => c.IsSelected).ToList();
        foreach (var change in others)
        {
            change.IsSelected = false;
        }

        ((IFindingActions)this).Fix(finding);
        if (others.Count > 0)
        {
            StatusText += " " + T("Les autres corrections ont été décochées.");
        }
    }

    /// <summary>« C'est fait, vérifiez » est en train de relire un point : un second clic attend la fin du premier.</summary>
    private bool _rechecking;

    /// <summary>Windows attend un redémarrage, d'après le registre lu maintenant sans droits ; les essais mettent leur propre réponse.</summary>
    internal Func<bool> WindowsWaitsForRestart { get; init; } = () => FindingRecheck.WindowsWaitsForRestart(new WindowsRegistryReader());

    /// <summary>Et c'est Windows Update qui l'attend : la question « Redémarrer le PC ? » dit alors comment installer ses mises à jour.</summary>
    internal Func<bool> WindowsUpdateWaitsForRestart { get; init; } = () => FindingRecheck.WindowsUpdateWaitsForRestart(new WindowsRegistryReader());

    /// <summary>
    /// « C'est fait, vérifiez » (« À faire vous-même ») : le module du point est relu, avec les mêmes droits que le test dont vient la liste,
    /// puis ceux qui parlent de la même chose, et la réponse tient en une phrase dans le bandeau. Rien n'est écrit, rien n'est demandé à
    /// Windows : si les droits du test sont refermés, MAUS le dit au lieu de les redemander. Les résultats ne changent que si le point a
    /// vraiment été relu.
    /// </summary>
    private async Task RecheckFromSimpleHomeAsync(SimpleLine line)
    {
        if (_rechecking || _simpleBusy || _simpleHome is not { } home || _lastContext is null || SaysBusyOnHome())
        {
            return;
        }

        var withoutRights = IsLimitedAudit;
        var rightsClosed = withoutRights ? _auditReadWithRights : EngineNeedsNewAudit;
        if (rightsClosed)
        {
            // Rouverts depuis : le nouveau moteur n'a pas fait de test, et MAUS n'en lance pas un sans qu'on le demande.
            var why = EngineHost.OnDemand is { IsElevatedRunning: true }
                ? T("Les droits administrateur ont été rouverts depuis le test : MAUS doit refaire un test avant de pouvoir relire ce point. Refaites le test.")
                : T("Les droits administrateur du test sont refermés : MAUS ne peut pas relire ce point sans les redemander. Refaites le test.");
            SayRecheck(home, new RecheckAnswer(RecheckKind.NotRead, Reason: why), line.Finding, restartPending: false);
            return;
        }

        _rechecking = true;
        var testedAt = _auditAt;
        try
        {
            SayReading(home, line, line.ModuleId);
            RecheckAnswer answer;
            ModuleResult? read = null;
            var also = new List<ModuleResult>();
            try
            {
                read = await ReadModuleAgainAsync(line.ModuleId, withoutRights);
                answer = FindingRecheck.Judge(line.Finding, read);
                if (answer.Kind != RecheckKind.NotRead)
                {
                    await ReadSameSubjectAsync(home, line, withoutRights, testedAt, also);
                }
            }
            catch (Maus.Core.Engine.Broker.EngineException ex)
            {
                answer = new RecheckAnswer(RecheckKind.NotRead, Reason: T("La relecture a échoué : {0}", ErrorText.For(ex)));
            }

            // Un test ou des corrections ont commencé pendant la lecture : leur fin parle, pas celle-ci.
            if (SomethingElseStarted(testedAt))
            {
                return;
            }

            // Un point qui n'a pas été relu laisse le test tel qu'il était : rien n'y est mêlé.
            if (read is not null && answer.Kind != RecheckKind.NotRead)
            {
                ShowModuleResult(read);
                also.ForEach(ShowModuleResult);

                // Droits refermés pendant la lecture : préparer de nouveau les corrections les redemanderait à Windows. Elles se préparent, après un
                // nouvel audit, quand la personne en demande une.
                if (withoutRights || EngineNeedsNewAudit)
                {
                    RefreshDashboard();
                }
                else
                {
                    await ShowRefreshedModulesAsync();
                }

                RefreshSimpleResults();
            }

            // Le geste a pu mettre un redémarrage en attente depuis le test : relu maintenant, seulement quand l'écart reste.
            var restartPending = answer.Kind == RecheckKind.Still && line.Finding.Id != "M02.pending-reboot"
                && await Task.Run(WindowsWaitsForRestart);

            // Les corrections ont été préparées de nouveau, et la lecture du redémarrage a attendu : un travail a pu commencer entre-temps.
            if (SomethingElseStarted(testedAt))
            {
                return;
            }

            SayRecheck(home, answer, line.Finding, restartPending);
        }
        finally
        {
            _rechecking = false;
            home.EndStepNotice();
        }
    }

    /// <summary>
    /// Les autres modules qui parlent du même sujet que cette ligne, relus avec les mêmes droits. Celui qui ne se relit pas garde son résultat :
    /// la réponse sur la ligne, elle, est déjà connue. Cette lecture de plus ne redemande jamais les droits et cède la place à un travail demandé.
    /// </summary>
    private async Task ReadSameSubjectAsync(SimpleHomeViewModel home, SimpleLine line, bool withoutRights, DateTimeOffset testedAt, List<ModuleResult> read)
    {
        foreach (var id in FindingRecheck.AlsoToRead(line.Finding, line.ModuleId, _results))
        {
            if (SomethingElseStarted(testedAt) || (!withoutRights && EngineNeedsNewAudit))
            {
                return;
            }

            SayReading(home, line, id);
            try
            {
                if (await ReadModuleAgainAsync(id, withoutRights) is { Error: null or "" } result)
                {
                    read.Add(result);
                }
            }
            catch (Maus.Core.Engine.Broker.EngineException ex)
            {
                Maus.Core.Diagnostics.Breadcrumbs.Add("même sujet non relu (" + ex.GetType().Name + ")");
            }
        }
    }

    /// <summary>Ce que dit le bandeau pendant une relecture : la recherche de Windows Update peut durer, et le bouton ne répond plus d'ici là.</summary>
    private static void SayReading(SimpleHomeViewModel home, SimpleLine line, string moduleId) =>
        home.SayDuringStep(T("MAUS relit « {0} »…", line.Title)
            + (moduleId == WindowsUpdateModuleId ? " " + SimpleHomeViewModel.WindowsUpdateWaitText : string.Empty));

    /// <summary>Le moteur du dernier audit s'est refermé, ou un autre l'a remplacé : s'en servir ferait un nouvel audit, avec la question de Windows.</summary>
    private static bool EngineNeedsNewAudit => EngineHost.OnDemand is { WillAuditBeforeFixing: true };

    /// <summary>Un nouveau test, des corrections ou un travail de l'accueil ont commencé, ou fini, depuis le test relu : ils parlent à leur tour.</summary>
    private bool SomethingElseStarted(DateTimeOffset testedAt) => _auditAt != testedAt || IsRunning || IsWriting || _simpleBusy;

    /// <summary>
    /// La réponse de « C'est fait, vérifiez », en haut de l'écran, à la suite de l'avis du journal et du rappel de redémarrage ; elle prend la
    /// place de la réponse d'avant, et la même phrase redite est de nouveau lue.
    /// </summary>
    private void SayRecheck(SimpleHomeViewModel home, RecheckAnswer answer, Finding before, bool restartPending)
    {
        var text = ShownText.WithSignsKept(FindingRecheck.Sentence(answer, before, restartPending))!;
        home.EndStepNotice();
        home.WindowsWaitsForRestart = restartPending;
        StatusText = text;
        if (!IsSimpleHomeShown)
        {
            return;
        }

        var standing = home.LastingNotice == _homeBanner ? _homeStanding : null;
        home.Notice = null;
        ShowBanner(home, standing, text);
    }

    /// <summary>« Réparer maintenant » : seules les lignes restées cochées partent, par le chemin habituel.</summary>
    private async Task ApplyFromSimpleHomeAsync(SimpleFamily family, IReadOnlyList<SimpleRow> rows)
    {
        if (_simpleBusy || _simpleHome is not { } home)
        {
            return;
        }

        // Avant de toucher aux choix : la feuille reste ouverte, avec ses cases.
        if (SaysBusyOnHome())
        {
            return;
        }

        var kept = rows.Select(r => r.Tag).OfType<SimpleRepairChoice>().ToHashSet();
        foreach (var choice in SimpleRepairChoices)
        {
            choice.IsSelected = kept.Contains(choice);
        }

        _simpleBusy = true;
        try
        {
            BeginHomeWork(home, family == SimpleFamily.Repair ? T("Réparation en cours…") : T("Optimisation en cours…"));
            await ApplySimpleRepairAsync();
            if (_simpleRepairApplied is { } applied && SimpleRepairDoneCount + SimpleRepairFailedCount + applied.NoEffect > 0)
            {
                _homeSession = applied.Session;

                // L'audit de vérification vient de relire le PC : l'écran de fin ne garde pas la carte d'un audit de la semaine plus ancien.
                ShowWeeklyProblems(home, _auditAt);
                home.ShowDone(family, SimpleRepairDoneCount, SimpleRepairFailedCount, CanUndoFromHome, applied.LeftOut, applied.NoEffect, applied.Audited, PendingEffect(applied.Effect), DetailsOf(applied), ChangedOf(applied));
                ShowJournalAlert(home);
            }
            else
            {
                // Droits refermés, blocage, question du moteur refusée : rien n'a été changé, on le dit sur le constat.
                if (HasAudit)
                {
                    ShowSimpleResults(home);
                }

                home.BackToResults(SimpleRepairReport);
                ShowJournalAlert(home);
            }
        }
        finally
        {
            _simpleBusy = false;
        }
    }

    /// <summary>Il reste quelque chose à annuler dans cette séance, d'après le journal s'il a pu être relu.</summary>
    private bool CanUndoFromHome =>
        _homeSession is { } applied && (Sessions.FirstOrDefault(s => s.Session.Id == applied.Id)?.CanRevert ?? applied.CanRevert);

    /// <summary>
    /// Ce qui reste à faire pour que toutes les corrections prennent effet : le plus lourd entre ce que demande la dernière séance et ce
    /// qu'attendent encore celles d'avant (le redémarrage du PC se garde d'une ouverture de MAUS à l'autre, le reste vaut pour celle-ci).
    /// </summary>
    private ChangeEffect PendingEffect(ChangeEffect latest) =>
        HasRestartPending ? ChangeEffect.Restart
        : latest >= ChangeEffect.SignOut ? latest
        : _appliedHere.Any(WaitsForSignOut) ? ChangeEffect.SignOut
        : NeedsExplorerRestart ? ChangeEffect.ExplorerRestart
        : latest;

    /// <summary>Une correction de cette séance, encore en place d'après le journal, ne prend effet qu'à la prochaine ouverture de session.</summary>
    private bool WaitsForSignOut(AppliedSession applied) =>
        applied.Session is { } session
        && (Sessions.FirstOrDefault(s => s.Session.Id == session.Id)?.Session ?? session).Entries
            .Exists(e => e.State == EntryState.Applied && e.Effect == ChangeEffect.SignOut);

    /// <summary>
    /// « Voir ce qu'il reste » : le constat de l'audit de vérification, déjà en mémoire ; aucun test n'est refait. Ce qu'il reste à faire
    /// (redémarrer le PC, par exemple) reste dit, à la place d'une réponse passagère : l'écran de fin n'est plus là pour le rappeler.
    /// </summary>
    private void SeeRemainingFromSimpleHome()
    {
        if (_simpleBusy || IsRunning || !HasAudit || _simpleHome is not { } home)
        {
            return;
        }

        var toDo = home.DoneEffectText;
        ShowSimpleResults(home);
        if (toDo is not null)
        {
            ShowBanner(home, toDo);
        }
    }

    /// <summary>« Redémarrer l'Explorateur » sur l'écran de fin : la même question et le même geste que dans Corrections, réponse dans le bandeau.</summary>
    private async Task RestartExplorerFromSimpleHomeAsync()
    {
        if (await RestartExplorerAsync() is { } answer && _simpleHome is { } home)
        {
            home.Notice = answer;
        }
    }

    /// <summary>« Redémarrer le PC » : la même question et le même geste que dans Corrections, réponse dans le bandeau.</summary>
    private async Task RestartPcFromSimpleHomeAsync()
    {
        if (await RestartPcAsync() is { } answer && _simpleHome is { } home)
        {
            home.Notice = answer;
        }
    }

    /// <summary>
    /// Le bouton d'un point « À faire vous-même » : l'outil que nomme son conseil, par la commande ou l'ouverture déjà employée ailleurs dans
    /// MAUS. Aucun ne change rien sans sa question habituelle.
    /// </summary>
    private SimpleTool? ToolOf(Finding finding) => finding.Id switch
    {
        // Windows Update attend : « Ouvrir dans Windows » mène à sa page, et un redémarrage simple n'installe pas toujours ses mises à jour.
        "M02.pending-reboot" or "M02.volume-dirty" when finding.SettingsPage is null => new(Ui.RestartPc, new AsyncCommand(RestartPcFromSimpleHomeAsync)),
        "M02.reliability-index" => new(Ui.OpenReliabilityMonitor, new AsyncCommand(OpenReliabilityMonitor)),

        // Non réparable par cet outil : « Ouvrir dans Windows » mène déjà à la page Récupération.
        "M02.component-store" when finding.SettingsPage is null => new(Ui.RepairWindows, new AsyncCommand(RepairWindowsOnItsPage)),
        "M02.disk-space" or "M11.free-space" => new(Ui.HealthLogSpace, OpenHealthLogSpaceCommand),

        // Paramètres > Comptes > Sauvegarde Windows (Microsoft Support, « Sauvegarder et restaurer avec la Sauvegarde Windows »).
        "M19.personal-files" => new(Ui.OpenWindowsBackup, new AsyncCommand(() => OpenSettingsPage("ms-settings:sync"))),
        "M20.software-updates" => new(Ui.UpdateSoftware, new AsyncCommand(() => RunOnFixesPage(UpdateSoftwareCommand))),
        _ => null,
    };

    /// <summary>Les deux ouvertures ci-dessus ; remplaçables pour les tests, qui n'ouvrent rien.</summary>
    internal Action OpenReliabilityMonitor { get; init; } = ShellLauncher.OpenReliabilityMonitor;

    internal Action<string> OpenSettingsPage { get; init; } = ShellLauncher.OpenSettings;

    /// <summary>
    /// « Annuler ces réparations » : la séance appliquée depuis cet écran, par l'annulation habituelle. La question vient avant de
    /// quitter l'écran : répondre non le laisse tel quel.
    /// </summary>
    private async Task UndoFromSimpleHomeAsync()
    {
        if (_simpleBusy || _simpleHome is not { } home)
        {
            return;
        }

        if (_homeSession is not { } applied || Sessions.FirstOrDefault(s => s.Session.Id == applied.Id) is not { } session)
        {
            // Séance pas encore relue dans le journal : l'Historique la montre, avec le même bouton « Annuler ».
            SelectedTab = TabHistory;
            return;
        }

        _simpleBusy = true;
        try
        {
            // Compté, et non comparé au compte rendu : deux refus de suite s'écrivent avec la même phrase.
            var answersBefore = RevertAnswers;
            var started = false;
            var summary = await RevertAsync(session, null, confirmed: () =>
            {
                started = true;
                BeginHomeWork(home, T("Annulation en cours…"));
            });
            if (!started)
            {
                // Une autre opération est en cours : le compte rendu vient de le dire. Question refusée : il n'y a rien à ajouter.
                if (RevertAnswers != answersBefore)
                {
                    home.Notice = FixReportForHome;
                }

                return;
            }

            if (HasAudit)
            {
                ShowSimpleResults(home);
            }

            home.BackToResults(summary ?? (RevertAnswers != answersBefore ? FixReportForHome : T("Rien n'a été changé.")));
            ShowRefusal(home);
        }
        finally
        {
            _simpleBusy = false;
        }
    }

    /// <summary>
    /// Le dernier audit lancé par la personne, pour « Dernier test : … » dès l'ouverture ; jamais celui de la semaine. Un test sans droits
    /// ne laisse pas de résumé, et pas toujours une ligne du carnet de santé : sa date est aussi gardée avec les choix d'affichage. La plus
    /// récente des trois dates compte.
    /// </summary>
    private DateTimeOffset? LastTestStarted()
    {
        var kept = _snapshots.LastOrDefault(s => !s.Weekly)?.At;
        var noted = _histories.HealthLog?.Load().LastOrDefault(e => !e.Weekly && e.Cooling is null)?.At;
        return new[] { kept, noted, RememberedTest() }.Max();
    }

    private DateTimeOffset? RememberedTest()
    {
        try
        {
            // Fichier modifiable : une date à venir n'est pas celle d'un test.
            return PreferencesStore.Load().LastTestAt is { } at && Maus.Core.Platform.StoredValues.IsPastDate(at) ? at : null;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or JournalUnsafeException or Maus.Core.Engine.Broker.EngineException)
        {
            return null;
        }
    }

    /// <summary>
    /// La date des dernières corrections gardée avec les choix d'affichage, pour « Dernières corrections : … » dès l'ouverture ; <c>null</c> si
    /// elle manque, ou si le fichier, modifiable, en donne une à venir.
    /// </summary>
    private DateTimeOffset? RememberedFix()
    {
        try
        {
            return PreferencesStore.Load().LastFixAt is { } at && Maus.Core.Platform.StoredValues.IsPastDate(at) ? at : null;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or JournalUnsafeException or Maus.Core.Engine.Broker.EngineException)
        {
            return null;
        }
    }

    /// <summary>
    /// La date des corrections que le journal propose encore d'annuler pour ce compte : celle de la séance la plus récente qui a quelque
    /// chose à annuler. <c>null</c> s'il n'y en a pas, ou si leur date est impossible.
    /// </summary>
    internal static DateTimeOffset? LastUndoableFixOf(IEnumerable<Maus.Core.Fixes.JournalSession> sessions, string? accountSid) =>
        sessions.Where(s => s.CanRevertAs(accountSid) && Maus.Core.Platform.StoredValues.IsPastDate(s.CreatedAt)).Select(s => (DateTimeOffset?)s.CreatedAt).Max();

    /// <summary>
    /// Garde la date des dernières corrections (<c>null</c> : plus rien à annuler) et la montre sur l'accueil. Un échec est sans conséquence :
    /// l'accueil dira la date d'avant, ou rien, à la prochaine ouverture ; il ne change rien à ce que les corrections ont fait.
    /// </summary>
    /// <param name="onlyIfNone">Une date déjà gardée reste : la lecture du journal est partielle, elle ne dit pas laquelle est la plus récente.</param>
    private async Task RememberFixAsync(DateTimeOffset? at, bool onlyIfNone = false)
    {
        try
        {
            var written = await Task.Run(() =>
            {
                // Rien à changer : le fichier n'est pas récrit à chaque lecture du journal.
                var kept = PreferencesStore.Load().LastFixAt;
                if (kept == at || (onlyIfNone && kept is not null))
                {
                    return kept == at;
                }

                PreferencesStore.Update(p => p with { LastFixAt = at });
                return true;
            });
            if (!written)
            {
                return;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("date des dernières corrections non enregistrée");
        }

        if (_simpleHome is { } home)
        {
            home.LastFix = at;
        }
    }

    /// <summary>Garde la date de ce test avec les choix d'affichage. Un échec est sans conséquence : l'écran dira une date plus ancienne à la prochaine ouverture.</summary>
    private async Task RememberTestAsync(DateTimeOffset at)
    {
        try
        {
            await Task.Run(() => PreferencesStore.Update(p => p with { LastTestAt = at }));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or JournalUnsafeException or Maus.Core.Engine.Broker.EngineException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("date du dernier test non enregistrée");
        }
    }
}
