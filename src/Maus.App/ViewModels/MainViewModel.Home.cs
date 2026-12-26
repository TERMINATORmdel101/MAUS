using Maus.Core.Preferences;
using System.Collections.ObjectModel;
using System.Windows.Input;
using Maus.App.Appearance;
using Maus.App.ViewModels.Workshop;
using Maus.Core;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Une famille M·A·U·S sur le tableau de bord, avec ses pastilles de comptage.</summary>
/// <param name="audited">Faux avant le premier audit : la famille est présentée, sans compte.</param>
public sealed class FamilyViewModel(FamilySummary summary, bool audited = true)
{
    public override string ToString() => CompactLabel;

    public string Letter => summary.Letter;

    public string Name => summary.Name;

    public string Description => summary.Description;

    public IReadOnlyList<ChipViewModel> Chips { get; } = audited ? BuildChips(summary) : [new(T("à auditer"), Tone.Grey)];

    /// <summary>Nombre de points à voir (« 3 à voir », « en ordre », « — » avant l'audit), pour les lecteurs d'écran.</summary>
    public string CompactText { get; } = !audited ? "—"
        : summary.Problems + summary.Warnings + summary.Improvements is var n and > 0 ? T("{0} à voir", n)
        : summary.Unchecked > 0 ? T("non vérifié")
        : summary.AllClear ? T("en ordre") : T("indéterminé");

    /// <summary>Nom lu par les lecteurs d'écran (« Maintenance : 3 à voir »).</summary>
    public string CompactLabel => T("{0} : {1}", Name, CompactText);

    private static List<ChipViewModel> BuildChips(FamilySummary s)
    {
        var chips = new List<ChipViewModel>();
        if (s.Problems > 0)
        {
            chips.Add(new(s.Problems == 1 ? T("1 problème") : T("{0} problèmes", s.Problems), Tone.Rose));
        }

        if (s.Warnings > 0)
        {
            chips.Add(new(T("{0} à surveiller", s.Warnings), Tone.Sand));
        }

        if (s.Improvements > 0)
        {
            chips.Add(new(s.Improvements == 1 ? T("1 optimisation") : T("{0} optimisations", s.Improvements), Tone.Blue));
        }

        // Module en erreur ou en délai dépassé : rien n'y a été lu, la famille n'est donc pas « en ordre » (gris, jamais un faux vert).
        if (s.Unchecked > 0)
        {
            chips.Add(new(s.Unchecked == 1 ? T("1 module non vérifié") : T("{0} modules non vérifiés", s.Unchecked), Tone.Grey));
        }

        if (chips.Count == 0)
        {
            chips.Add(s.AllClear ? new(T("tout est en ordre"), Tone.Mint) : new(Plural(s.Unknown, T("{0} indéterminé"), T("{0} indéterminés")), Tone.Grey));
        }

        return chips;
    }
}

/// <summary>Pastille colorée (« 3 optimisations »).</summary>
public sealed record ChipViewModel(string Text, Tone Tone)
{
    public override string ToString() => Text;
}

/// <summary>Accueil (tableau de bord) et navigation entre les grandes parties de la fenêtre.</summary>
public sealed partial class MainViewModel
{
    public const int TabHome = 0;
    public const int TabFindings = 1;
    public const int TabFixes = 2;
    public const int TabWorkshop = 3;
    public const int TabHistory = 4;
    public const int TabBenchmark = 5;
    public const int TabFollow = 6;

    private int _selectedTab;
    private WorkshopViewModel? _workshop;

    public WorkshopViewModel Workshop => _workshop ??= new WorkshopViewModel(Confirm, PreferencesStore) { OpenModuleFindings = ShowModuleFindings, InventoryRead = inventory => RefreshNewPartAsync(inventory), HealthForShareCard = () => HealthForShareCardOf(_snapshots), TestSeen = SeenByLastTest, TestEnded = Announce, HasOwnBattery = () => HasOwnBattery };

    /// <summary>Partie affichée : Accueil, Constats, Corrections, Atelier ou Historique.</summary>
    public int SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (SetProperty(ref _selectedTab, value))
            {
                NotifyNavBar();
                Workshop.IsActive = value == TabWorkshop;
                ExplorerRestartAnswer = string.Empty;
                ForgetRepairResultOnceShown();
                ForgetKeptRevert();
                if (value == TabHome)
                {
                    Maus.Core.Diagnostics.BackgroundTasks.Forget(CelebrateThreeMonthsIfShownAsync(), "carte des 3 mois : première apparition");
                    Maus.Core.Diagnostics.BackgroundTasks.Forget(RememberNewsIfShownAsync(), "nouveautés : version vue");
                }

                if (value == TabFindings)
                {
                    MarkFindingsSeen();
                    MarkComparisonSeen();
                }

                if (value == TabHistory)
                {
                    Maus.Core.Diagnostics.BackgroundTasks.Forget(LoadKeptRefreshRatesAsync(), "fréquences d'écran gardées");
                    Maus.Core.Diagnostics.BackgroundTasks.Forget(LoadShownJournalAsync(), "journal : ouverture de l'Historique");
                }
            }
        }
    }

    /// <summary>Les quatre familles M·A·U·S, présentées dès l'ouverture puis comptées après chaque audit.</summary>
    public ObservableCollection<FamilyViewModel> Families { get; } = new(HealthScore.Summaries([]).Select(f => new FamilyViewModel(f, audited: false)));

    /// <summary>Score de santé sur 100, ou -1 avant le premier audit.</summary>
    public int Score { get; private set; } = -1;

    public bool HasScore => Score >= 0;

    public string ScoreText => HasScore ? Math.Round(Math.Max(0, _displayedScore)).ToString(Culture) : IsPastScore ? _pastScore.ToString(Culture) : "—";

    public string ScoreWord => HasScore ? (IsScorePartial ? T("partiel") : HealthScore.Describe(Score)) : HasOnlyPastAudit ? T("dernier audit") : IsRunning ? T("audit en cours") : T("lancez l'audit");

    /// <summary>Sous le score : les totaux de l'audit ; pendant un tout premier audit, ce qui se passe.</summary>
    public string ScoreDetail
    {
        get => IsRunning && !HasScore && !HasOnlyPastAudit ? T("Le score apparaîtra à la fin de l'audit. L'audit ne modifie rien.") : _scoreDetail;
        private set => _scoreDetail = value;
    }

    private string _scoreDetail = T("Le score apparaîtra après le premier audit. L'audit ne modifie rien.");

    /// <summary>Phrase « Score partiel : … » quand un module n'a pas pu être vérifié, sinon vide.</summary>
    public string ScorePartialNote { get; private set; } = string.Empty;

    public bool IsScorePartial => ScorePartialNote.Length > 0;

    public string Greeting { get; } = DateTime.Now.Hour switch
    {
        < 5 or >= 18 => T("Bonsoir"),
        _ => T("Bonjour"),
    };

    public string HomeAuditLabel => HasAudit || _lastAudit is not null ? T("Relancer l'audit") : T("Lancer l'audit");

    /// <summary>Le premier audit de cette fenêtre, lancé depuis une ligne ou une carte : l'accueil simple y garde les mots de son grand bouton.</summary>
    private string AuditButtonText => IsHomeSimple ? SimpleHomeViewModel.TestButtonText : HomeAuditLabel;

    /// <summary>Une réponse que seul un audit fait dans cette fenêtre peut donner, avec les mots de l'accueil affiché.</summary>
    private string AnswerNeedsAudit => IsHomeSimple
        ? T("La réponse vient du test, pas encore fait dans cette fenêtre. Il ne modifie rien.")
        : T("La réponse vient de l'audit, pas encore lancé dans cette fenêtre. Il ne modifie rien.");

    private bool _findingsSeen;

    /// <summary>
    /// Parcours « première fois » (0.8.6) : 1 lancer l'audit, 2 lire les constats, 3 appliquer les corrections recommandées ;
    /// 0 quand il est fini (constats lus et rien à appliquer, ou corrections déjà appliquées dans cette ouverture), ou pour un
    /// habitué qui rouvre MAUS sans audit dans cette fenêtre : un audit est déjà gardé, ce n'est plus l'« étape 1 ».
    /// </summary>
    public int JourneyStep => !HasAudit ? (_lastAudit is null ? 1 : 0) : _lastApplied is not null ? 0 : !_findingsSeen ? 2 : HasProposedChanges ? 3 : 0;

    public bool ShowJourney => JourneyStep > 0;

    public IReadOnlyList<JourneyStepRow> JourneySteps =>
    [
        new(1, T("Lancer l'audit"), JourneyStep),
        new(2, T("Lire les constats"), JourneyStep),
        new(3, T("Appliquer les corrections recommandées"), JourneyStep),
    ];

    /// <summary>Étape 2 : le bouton principal mène aux constats.</summary>
    public bool ShowReadFindingsButton => JourneyStep == 2;

    /// <summary>Carte « prochaine étape » de l'accueil : l'audit d'abord, puis les constats, puis les corrections.</summary>
    public string NextStepTitle => JourneyStep switch
    {
        1 => T("Étape 1 sur 3 : l'audit"),
        2 => T("Étape 2 sur 3 : lire les constats"),
        3 => T("Étape 3 sur 3 : appliquer les corrections recommandées"),
        _ when !HasAudit => T("Relancez l'audit pour voir l'état actuel"),
        _ when RightsOpenedSinceLimitedAudit => T("Droits ouverts : relancez l'audit"),
        _ when IsLimitedAudit => T("Pour les corrections : toutes les fonctionnalités"),
        _ when _planMissing => T("Les corrections n'ont pas pu être préparées"),
        _ => Changes.Count > 1
            ? T("{0} corrections proposées", Changes.Count)
            : Changes.Count == 1
                ? T("1 correction proposée")
                : T("Rien à corriger pour l'instant"),
    };

    public string NextStepText => JourneyStep switch
    {
        1 => T("MAUS lit la configuration de votre PC sans rien modifier, puis vous propose des corrections. Chacune ne s'applique qu'avec votre accord et peut être annulée, sauf si elle signale le contraire."),
        2 => HasBothKinds
            ? T("L'audit a relevé {0} et {1}. Chaque constat dit pourquoi il compte ; les détails techniques restent repliés.", PriorityToSeeText, PriorityToOptimizeText)
            : _priorityTotal > 0
            ? Plural(_priorityTotal, T("L'audit a relevé {0} point à traiter. Chaque constat dit pourquoi il compte ; les détails techniques restent repliés."), T("L'audit a relevé {0} points à traiter. Chaque constat dit pourquoi il compte ; les détails techniques restent repliés."))
            : T("L'audit n'a rien relevé qui demande une action. Les constats conformes restent à lire sur la page Constats."),
        3 => T("Annulables, sauf mention contraire, avec un point de restauration vérifié (option recommandée). Vous choisissez lesquelles appliquer."),
        _ when !HasAudit => T("MAUS lit la configuration de votre PC sans rien modifier. Le dernier audit gardé reste affiché, daté, jusqu'au nouveau."),
        _ when RightsOpenedSinceLimitedAudit => LimitedAuditRightsOpen,
        _ when IsLimitedAudit => T("Cet audit s'est fait sans droits administrateur : MAUS n'a préparé aucune correction. Cliquez sur « Toutes les fonctionnalités », puis relancez l'audit pour les voir."),
        _ when _planMissing => PlanMissingText,
        _ => Changes.Count > 0
            ? T("Annulables, sauf mention contraire, avec un point de restauration vérifié (option recommandée). Vous choisissez lesquelles appliquer.")
            : T("MAUS ne propose aucune correction. Les constats restent à lire sur la page Constats."),
    };

    public Tone NextStepTone => JourneyStep switch
    {
        1 => Tone.Blue,
        2 => Tone.Lilac,
        3 => Tone.Mint,
        _ when !HasAudit => Tone.Blue,
        _ => Changes.Count > 0 && !_planMissing ? Tone.Mint : Tone.Grey,
    };

    /// <summary>L'audit est fait et propose au moins une correction : le bouton « Appliquer les corrections » apparaît.</summary>
    public bool HasProposedChanges => HasAudit && Changes.Count > 0;

    /// <summary>Le bouton des corrections s'efface le temps de l'étape 2, pour que les constats soient lus d'abord.</summary>
    public bool ShowFixNowButton => HasProposedChanges && JourneyStep != 2;

    public string FixNowLabel => Changes.Count(c => c.Change.Recommended && !c.Change.Advanced) is > 0 and var recommended
        ? T("Voir les corrections recommandées ({0})", recommended)
        : T("Voir les corrections");

    /// <summary>Les constats ont été ouverts après l'audit : l'étape 2 est faite.</summary>
    private void MarkFindingsSeen()
    {
        if (HasAudit && !_findingsSeen)
        {
            _findingsSeen = true;
            NotifyJourney();
        }
    }

    private void NotifyJourney()
    {
        foreach (var name in new[] { nameof(JourneyStep), nameof(ShowJourney), nameof(JourneySteps), nameof(ShowReadFindingsButton), nameof(ShowSeeFindingsButton), nameof(ShowFixNowButton), nameof(NextStepTitle), nameof(NextStepText), nameof(NextStepTone) })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>Navigation depuis l'accueil : paramètre = numéro d'onglet, ou 30 + sous-partie de l'atelier.</summary>
    public ICommand GoToCommand => _goTo ??= new ParameterCommand(parameter =>
    {
        if (parameter is not null && int.TryParse(parameter.ToString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var tab))
        {
            if (tab >= 30)
            {
                OpenWorkshop(tab - 30);
                return;
            }

            SelectedTab = tab;
        }
    });

    private ICommand? _goTo;

    /// <summary>« Pourquoi mon PC est lent ? » : ouvre les processus de l'atelier et lance une minute de mesures.</summary>
    public ICommand SlowPcCommand => _slowPc ??= new ParameterCommand(_ =>
        OpenWorkshop(WorkshopViewModel.SectionProcesses, () => Workshop.DiagnoseCommand.Execute(null)));

    /// <summary>
    /// Ouvre l'atelier sur une sous-partie. À son affichage, la barre d'onglets de l'atelier revient d'elle-même au premier
    /// onglet (« Mon PC ») : la sous-partie est donc choisie une fois l'atelier affiché, sinon toutes les cartes de l'accueil
    /// menaient au même endroit.
    /// </summary>
    private void OpenWorkshop(int section, Action? then = null)
    {
        Workshop.Open(section);
        SelectedTab = TabWorkshop;
        if (System.Windows.Application.Current?.Dispatcher is { } dispatcher)
        {
            dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
            {
                Workshop.Open(section);
                then?.Invoke();
            });
        }
        else
        {
            then?.Invoke();
        }
    }

    private ICommand? _slowPc;

    /// <summary>Affichage du résumé pour demander de l'aide ; remplaçable pour les tests.</summary>
    public Action<string, string> ShowHelpSummary { get; init; } = (summary, anonymization) =>
        new Views.HelpSummaryWindow(summary, anonymization) { Owner = System.Windows.Application.Current?.MainWindow }.ShowDialog();

    /// <summary>« Demander de l'aide » : résumé du dernier audit, relu et complété par l'utilisateur avant de le copier.</summary>
    public ICommand HelpSummaryCommand => _helpSummary ??= new ParameterCommand(_ =>
    {
        if (_lastContext is { } context)
        {
            var privacy = PrivacyFilter.ForCurrentUser();
            var summary = HelpSummary.Build(CurrentReport(context), privacy, _notReadAgain);
            ShowHelpSummary(summary, HelpSummary.AnonymizationNote(privacy));
        }
    });

    private ICommand? _helpSummary;

    /// <summary>Rouvre l'atelier ou le benchmark, seuls onglets utiles sans audit ; les autres reviennent à l'accueil.</summary>
    public void RestoreView(Maus.Core.Preferences.UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        ShowWeeklyNotification(preferences.WeeklyNotification);
        TellFixesCutShort();

        // Lancé en administrateur, aucun changement de droits ne viendra remettre les cases sur le choix enregistré.
        if (EngineHost.IsElevated)
        {
            try
            {
                ShowSkippedModules(PreferencesStore.Load().SkippedModules);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or Maus.Core.Fixes.JournalUnsafeException or Maus.Core.Engine.Broker.EngineException)
            {
                Maus.Core.Diagnostics.Breadcrumbs.Add("choix des modules non relus à l'ouverture");
            }
        }

        if (preferences.LastTab == TabWorkshop)
        {
            OpenWorkshop(Math.Clamp(preferences.LastWorkshopSection, 0, 6));
        }
        else if (preferences.LastTab == TabBenchmark)
        {
            SelectedTab = TabBenchmark;
        }
    }

    /// <summary>
    /// Note l'onglet ouvert et la place de la fenêtre, à la fermeture. Un échec est sans conséquence, et un moteur qui ne
    /// répond plus ne doit pas retenir la fenêtre : l'attente est bornée, puis l'enregistrement est abandonné.
    /// </summary>
    public void RememberView(Maus.Core.Preferences.WindowPlacement placement)
    {
        var (tab, section, zoom) = (SelectedTab, Workshop.Section, Appearance.AppearanceManager.Current.UiZoomUsed);

        // Fermé pendant que le moteur écrit des corrections (question acceptée) : les premières sont peut-être déjà écrites, et la réponse
        // qui poserait la date n'arrivera pas. L'Historique, relu en entier, l'efface s'il n'y a rien à annuler.
        var writing = _engineAsked ? DateTimeOffset.Now : (DateTimeOffset?)null;

        // Corrections finies, mais leur note de début est restée (fichier occupé à ce moment-là) : l'ouverture suivante les dirait coupées.
        var ended = _engineAsked ? null : _fixesAskedAt;
        var save = Task.Run(() =>
        {
            try
            {
                PreferencesStore.Update(p => p with { MainWindow = placement, LastTab = tab, LastWorkshopSection = section, UiZoom = zoom, LastFixAt = writing ?? p.LastFixAt, FixStartedAt = p.FixStartedAt >= ended ? null : p.FixStartedAt });
            }
            catch (Exception ex) when (ex is Maus.Core.Fixes.JournalUnsafeException or Maus.Core.Engine.Broker.EngineException or System.IO.IOException or UnauthorizedAccessException)
            {
                Maus.Core.Diagnostics.Breadcrumbs.Add("place de la fenêtre non enregistrée");
            }
        });
        if (!save.Wait(TimeSpan.FromSeconds(2)))
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("place de la fenêtre : enregistrement abandonné après 2 secondes");
        }
    }

    /// <summary>
    /// Audit fait sans droits, et les droits sont ouverts depuis (0.8.7.1) : le bouton « Toutes les fonctionnalités » a disparu, il ne
    /// reste qu'à relancer l'audit. Les textes qui demandaient de cliquer dessus le disent à la place.
    /// </summary>
    private bool RightsOpenedSinceLimitedAudit => IsLimitedAudit && EngineHost.IsElevated;

    private static string LimitedAuditRightsOpen => T("Cet audit s'est fait sans droits administrateur. Les droits sont maintenant ouverts : relancez l'audit pour voir tous les constats et les corrections.");

    /// <summary>Raison du blocage des corrections après un audit sans droits, selon que les droits sont ouverts ou non.</summary>
    private static string LimitedBlockingReason => EngineHost.IsElevated
        ? T("Les droits administrateur sont ouverts : relancez l'audit pour voir tous les constats et les corrections.")
        : T("Les corrections demandent les droits administrateur : cliquez sur « Toutes les fonctionnalités », en haut de la fenêtre, puis relancez l'audit.");

    /// <summary>Les droits viennent de s'ouvrir ou de se refermer : les consignes d'un audit sans droits déjà affiché suivent.</summary>
    private void RefreshLimitedAuditTexts()
    {
        if (!IsLimitedAudit)
        {
            return;
        }

        if (IsPlainLimitedAudit)
        {
            BlockingReason = LimitedBlockingReason;
        }

        OnPropertyChanged(nameof(ChangesSummary));
        NotifyJourney();
    }

    /// <summary>
    /// Il manque un audit avec les droits, et rien ne tourne. Pendant des corrections ou une annulation, leur audit de vérification en tient
    /// lieu : un second le ferait échouer.
    /// </summary>
    internal bool CanAuditAfterRights => (!HasAudit || IsLimitedAudit) && !IsRunning && !IsWriting;

    /// <summary>Droits accordés : lance l'audit si l'utilisateur l'a choisi. Ne peut pas provoquer de demande d'autorisation : le moteur tourne déjà.</summary>
    private void OnElevationChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(JournalSummary));

        // Appelé sur n'importe quel fil : les textes de l'audit sans droits se mettent à jour sur celui de la fenêtre.
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            RefreshLimitedAuditTexts();
            if (CanReadJournalSilently())
            {
                // « Pour annuler, cliquez d'abord sur « Toutes les fonctionnalités » » : c'est fait.
                EndBusyAnswer();
            }
        });
        if (!EngineHost.IsElevated)
        {
            return;
        }

        // Ces choix se lisent par le moteur : jamais sur le fil de l'interface, qui doit se redessiner tout de suite.
        Maus.Core.Diagnostics.BackgroundTasks.Forget(Task.Run(() =>
        {
            var preferences = PreferencesStore.Load();
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                ShowSkippedModules(preferences.SkippedModules);
                ShowWeeklyNotification(preferences.WeeklyNotification);

                // La tâche d'un autre compte ne se voit qu'avec les droits : la liste, lue sans eux, la croyait absente.
                Maus.Core.Diagnostics.BackgroundTasks.Forget(LoadScheduleAsync(), "audit hebdomadaire : lecture après les droits administrateur");
                if (EngineHost.IsElevated && CanAuditAfterRights && preferences.AuditWhenElevated)
                {
                    Maus.Core.Diagnostics.BackgroundTasks.Forget(TestAndSayFailureAsync(), "audit après les droits administrateur", ex => Say(Maus.Core.Diagnostics.ErrorText.For(ex)));
                }
                else
                {
                    // L'audit relit déjà le journal ; sans lui, la page Historique affichée montre sa liste sans autre clic.
                    Maus.Core.Diagnostics.BackgroundTasks.Forget(LoadShownJournalAsync(), "journal : droits administrateur ouverts");
                }
            });
        }), "choix protégés après les droits administrateur", _ => { });
    }

    /// <summary>Fermeture de la fenêtre : plus aucune mesure ni aucun test ne doit tourner en arrière-plan, ni aucune question s'ouvrir.</summary>
    public void Shutdown()
    {
        EngineHost.ElevationChanged -= OnElevationChanged;
        ForgetKeptRevert();
        CloseSideWindows();
        UnhookAppearance();
        _workshop?.Stop();
    }

    private IReadOnlyList<double> _healthTrend = [];
    private string _healthTrendText = string.Empty;

    /// <summary>Scores de santé des audits précédents (courbe de l'accueil).</summary>
    public IReadOnlyList<double> HealthTrend
    {
        get => _healthTrend;
        private set
        {
            if (SetProperty(ref _healthTrend, value))
            {
                OnPropertyChanged(nameof(HasHealthTrend));
            }
        }
    }

    public bool HasHealthTrend => HealthTrend.Count >= 2;

    public string HealthTrendText
    {
        get => _healthTrendText;
        private set => SetProperty(ref _healthTrendText, value);
    }

    /// <summary>Courbe des audits précédents, affichée dès l'ouverture.</summary>
    private void LoadHealthTrend()
    {
        var entries = _histories.Health.Load();
        HealthTrend = Maus.Core.Workshop.ScoreTrends.Series(entries, Maus.Core.Workshop.ScoreTrends.HealthKind).Select(e => e.Score).ToList();
        HealthTrendText = Maus.Core.Workshop.ScoreTrends.DescribeHealthHistory(entries);
    }

    /// <summary>
    /// Enregistre le score de cet audit (sur ce PC seulement) et met à jour la courbe. Un score partiel (module en erreur ou
    /// en délai dépassé) n'est pas enregistré : il paraîtrait meilleur que la réalité et la courbe monterait à tort.
    /// </summary>
    private async Task RecordHealthAsync()
    {
        var entry = Maus.Core.Workshop.ScoreTrends.HealthEntry(_results, DateTimeOffset.Now);
        var entries = await Task.Run(() =>
        {
            var history = _histories.Health;
            try
            {
                if (entry is not null)
                {
                    history.Add(entry);
                }
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                // Historique impossible à écrire : la courbe reste celle d'avant, sans gêner l'audit.
            }

            return history.Load();
        });
        HealthTrend = Maus.Core.Workshop.ScoreTrends.Series(entries, Maus.Core.Workshop.ScoreTrends.HealthKind).Select(e => e.Score).ToList();
        HealthTrendText = Maus.Core.Workshop.ScoreTrends.DescribeHealthHistory(entries);
    }

    private ScoreBreakdown? _breakdown;

    private ICommand? _showScoreDetail;

    /// <summary>« Pourquoi ce score ? » : ce qui a coûté des points et le barème.</summary>
    public ICommand ShowScoreDetailCommand => _showScoreDetail ??= new AsyncCommand(() =>
    {
        if (_breakdown is { } breakdown)
        {
            var window = new Views.ScoreWindow(breakdown, IsLimitedAudit ? HealthScore.LimitedNote(_results) : HealthScore.UnknownNote(_results)) { Owner = System.Windows.Application.Current?.MainWindow };
            window.ShowDialog();
            ShowFindingOfScore(window.FindingToShow);
        }
    });

    /// <summary>« Voir le constat » dans « Pourquoi ce score ? » : la page Constats, sur le module de cette ligne ; sans ligne choisie, rien ne bouge.</summary>
    internal void ShowFindingOfScore(string? findingId)
    {
        if (findingId is not null && _results.FirstOrDefault(r => r.Findings.Any(f => f.Id == findingId)) is { } result)
        {
            ShowModuleFindings(result.ModuleId);
        }
    }

    /// <summary>« 1 problème · 4 à surveiller · 20 optimisations », accordé au singulier ou au pluriel.</summary>
    private static string CountsText(IReadOnlyCollection<FindingStatus> statuses)
    {
        // Espaces insécables : un compte ne se coupe pas en fin de ligne.
        static string Count(int n, string one, string many) => Plural(n, one, many).Replace(' ', '\u00A0');
        return string.Join(" · ",
            Count(statuses.Count(s => s == FindingStatus.Problem), T("{0} problème"), T("{0} problèmes")),
            Count(statuses.Count(s => s == FindingStatus.Warning), T("{0} à surveiller"), T("{0} à surveiller")),
            Count(statuses.Count(s => s == FindingStatus.Improvable), T("{0} optimisation"), T("{0} optimisations")));
    }

    /// <summary>Met à jour le score et les familles après un audit ou un changement de constat.</summary>
    private void RefreshDashboard()
    {
        _breakdown = HealthScore.Explain(_results);
        Score = _breakdown.Score;
        AnimateScore(Score);
        RefreshGlance();

        // Même règle que les cartes de l'onglet Constats : un sujet signalé plusieurs fois compte une fois.
        // Un compte par ligne : la colonne est étroite, et un « · » resterait seul en bout de ligne.
        ScoreDetail = CountsText([.. HealthScore.OncePerSubject(_results.SelectMany(r => r.Findings).Where(f => IsPriority(f.Status))).Select(f => f.Status)])
            .Replace(" · ", Environment.NewLine, StringComparison.Ordinal);
        ScorePartialNote = string.Join(" ", new[] { IsLimitedAudit ? HealthScore.LimitedNote(_results) : null, HealthScore.PartialNote(_breakdown) }.OfType<string>());
        RefreshFindingLists();
        RefreshHomeInsights();
        RefreshReadiness();
        Families.Clear();
        foreach (var family in HealthScore.Summaries(_results))
        {
            Families.Add(new FamilyViewModel(family));
        }

        OnPropertyChanged(nameof(Score));
        OnPropertyChanged(nameof(HasScore));
        OnPropertyChanged(nameof(ScoreText));
        OnPropertyChanged(nameof(ScoreWord));
        OnPropertyChanged(nameof(ScoreDetail));
        OnPropertyChanged(nameof(ScorePartialNote));
        OnPropertyChanged(nameof(IsScorePartial));
        OnPropertyChanged(nameof(HomeAuditLabel));
        OnPropertyChanged(nameof(NextStepTitle));
        OnPropertyChanged(nameof(NextStepText));
        OnPropertyChanged(nameof(NextStepTone));
        OnPropertyChanged(nameof(HasProposedChanges));
        OnPropertyChanged(nameof(FixNowLabel));
        OnPropertyChanged(nameof(ShowSeeFindingsButton));
        OnPropertyChanged(nameof(ShowRerunButton));
        OnPropertyChanged(nameof(ShowLastAudit));
        OnPropertyChanged(nameof(IsPastScore));
        OnPropertyChanged(nameof(Symptoms));
        _workshop?.RefreshBattery();
        RaiseAfterBuild();
        NotifyJourney();
    }
}

/// <summary>Une étape du parcours de l'accueil : faite, en cours ou à venir (un rond vide ; le point d'interrogation dit « indéterminé »).</summary>
public sealed record JourneyStepRow(int Number, string Label, int CurrentStep)
{
    public override string ToString() => AccessibleName;

    public bool IsDone => Number < CurrentStep;

    public bool IsCurrent => Number == CurrentStep;

    public string Icon => IsDone ? "\uE73E" : IsCurrent ? "\uE768" : "\uEA3A";

    public Tone Tone => IsDone ? Tone.Mint : IsCurrent ? Tone.Blue : Tone.Grey;

    public string Text => Number.ToString(Culture) + ". " + Label;

    public string AccessibleName => T("{0} : {1}", Text, IsDone ? T("fait") : IsCurrent ? T("en cours") : T("à venir"));
}
