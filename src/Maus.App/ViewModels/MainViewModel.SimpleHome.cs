using System.ComponentModel;
using System.Windows;
using Maus.App.Views;
using Maus.Core.Fixes;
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

    private SimpleHomeViewModel? _simpleHome;
    private bool _moreTools;
    private bool _simpleBusy;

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
    /// d'autorisation au moment de réparer. Le bandeau vert « droits ouverts » reste partout.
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
        if (_simpleHome is { } home)
        {
            home.NeedsPermission = !ElevationState.Current.IsFull;
        }
    }

    private SimpleHomeViewModel CreateSimpleHome()
    {
        var home = new SimpleHomeViewModel
        {
            UnsignedNote = ElevationOfferWindow.IsUnsignedCopy(Environment.ProcessPath)
                ? T("Sa fenêtre affichera « Éditeur : Inconnu » en jaune : cette copie de MAUS n'est pas encore signée. Si vous doutez, répondez non : MAUS reste utilisable en mode limité.")
                : null,
            StartTest = StartSimpleTestAsync,
            StopTest = () =>
            {
                StopAudit();
                return Task.CompletedTask;
            },
            Prepare = PrepareFromSimpleHomeAsync,
            Apply = ApplyFromSimpleHomeAsync,
            Undo = UndoFromSimpleHomeAsync,
            SeeDetails = () =>
            {
                SelectedTab = TabFindings;
                return Task.CompletedTask;
            },
            MoreTools = () =>
            {
                ShowMoreTools();
                return Task.CompletedTask;
            },
        };
        home.NeedsPermission = !ElevationState.Current.IsFull;
        home.MoreToolsShown = _moreTools;
        home.LastTest = _lastAudit?.At;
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

        return home;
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
                if (!_simpleBusy && home.IsTesting)
                {
                    if (AuditWasStopped)
                    {
                        home.BackToResults(StatusText);
                    }
                    else if (HasAudit)
                    {
                        ShowSimpleResults(home);
                    }
                    else
                    {
                        home.Reset(StatusText);
                    }
                }

                break;
            case nameof(CanStopAudit):
                home.CanStop = CanStopAudit;
                break;
            case nameof(Completed) when IsRunning:
                var (step, percent) = SimpleProgress(Modules.Select(m => (m.Id, m.AuditState == AuditState.Done)), Completed, ModuleCount);
                if (_simpleBusy)
                {
                    home.ReportWork(percent);
                }
                else
                {
                    home.ReportProgress(step, percent);
                }

                break;
        }
    }

    /// <summary>
    /// L'étape en cours (la première dont un module n'a pas fini ; 5 = toutes faites) et le pourcentage. Un module absent de la liste
    /// (non choisi, ou d'un autre type de PC) ne retient aucune étape ; sans aucun module connu, le test commence à la première.
    /// </summary>
    internal static (int Step, double Percent) SimpleProgress(IEnumerable<(string Id, bool Done)> modules, int completed, int total)
    {
        var done = modules.ToDictionary(m => m.Id, m => m.Done, StringComparer.Ordinal);
        var step = 0;
        while (done.Count > 0 && step < SimpleStepModules.Length && SimpleStepModules[step].All(id => !done.TryGetValue(id, out var finished) || finished))
        {
            step++;
        }

        return (step, total <= 0 ? 0 : 100.0 * completed / total);
    }

    /// <summary>Le constat de l'écran simple, d'après le dernier audit (et ses corrections, s'il s'est fait avec les droits).</summary>
    private void ShowSimpleResults(SimpleHomeViewModel home)
    {
        // PC géré par une organisation (ou gestion illisible) : le moteur refuse toute correction. L'écran ne promet donc rien, ne
        // montre ni « Réparer » ni « Optimiser », et dit pourquoi.
        var blocked = IsFixingBlockedHere;
        var verdict = SimpleVerdict.From(_results, IsLimitedAudit ? null : [.. Changes.Select(c => c.Change)], fixesBlocked: blocked);
        var scoreText = !HasScore ? string.Empty
            : IsScorePartial ? T("Score : {0} sur 100 (audit partiel).", Score)
            : T("Score : {0} sur 100.", Score);
        home.NeedsPermission = !ElevationState.Current.IsFull;
        home.ShowResults(verdict, scoreText, DateTimeOffset.Now, estimated: IsLimitedAudit, score: HasScore ? Score : null);
        if (blocked)
        {
            home.BackToResults(BlockingReason);
        }
    }

    private async Task StartSimpleTestAsync()
    {
        if (IsWriting || IsRunning)
        {
            return;
        }

        // Test refusé ou échoué : le constat d'avant reste, et la raison est dite (l'arrêt demandé le dit déjà).
        if (!await RunAuditAsync() && !AuditWasStopped && _simpleHome is { } home)
        {
            home.BackToResults(StatusText);
        }
    }

    /// <summary>« Réparer » ou « Optimiser » : droits, test avec droits, puis la feuille cochée avec les corrections prêtes.</summary>
    private async Task PrepareFromSimpleHomeAsync(SimpleFamily family)
    {
        if (_simpleBusy || IsRunning || IsWriting || _simpleHome is not { } home)
        {
            return;
        }

        _simpleBusy = true;
        try
        {
            home.BeginWork(family == SimpleFamily.Repair ? T("MAUS prépare les réparations…") : T("MAUS prépare les optimisations…"));
            var ready = await PrepareSimpleRepairAsync(family);
            if (HasAudit)
            {
                ShowSimpleResults(home);
            }

            if (!ready)
            {
                home.BackToResults(SimpleRepairReport);
                return;
            }

            // La feuille est la seule confirmation : elle reprend ce que disait la fenêtre habituelle (avertissements, moment de
            // l'effet, stratégies de Windows ; le rappel légal est écrit sur la feuille).
            home.OpenConfirm(
                family,
                SimpleRepairChoices.Select(c => new SimpleRow(c.Title, c.Why, undoable: true, tag: c, warning: WarningOf(c.Change),
                    effect: c.Change.Effect == ChangeEffect.Immediate ? null : Maus.Core.Reporting.Labels.Of(c.Change.Effect))),
                policyNotice: SimpleRepairChoices.Any(c => c.Change.SetsPolicy) ? PlannedChange.PolicyNotice : null);
        }
        finally
        {
            _simpleBusy = false;
        }
    }

    /// <summary>« Réparer maintenant » : seules les lignes restées cochées partent, par le chemin habituel.</summary>
    private async Task ApplyFromSimpleHomeAsync(SimpleFamily family, IReadOnlyList<SimpleRow> rows)
    {
        if (_simpleBusy || _simpleHome is not { } home)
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
            home.BeginWork(family == SimpleFamily.Repair ? T("Réparation en cours…") : T("Optimisation en cours…"));
            await ApplySimpleRepairAsync();
            if (SimpleRepairDoneCount > 0 || SimpleRepairFailedCount > 0)
            {
                home.ShowDone(family, SimpleRepairDoneCount, SimpleRepairFailedCount, canUndo: _lastApplied?.Session is not null, leftOut: _lastApplied?.LeftOut ?? 0);
            }
            else
            {
                // Droits refermés, blocage, question du moteur refusée : rien n'a été changé, on le dit sur le constat.
                if (HasAudit)
                {
                    ShowSimpleResults(home);
                }

                home.BackToResults(SimpleRepairReport);
            }
        }
        finally
        {
            _simpleBusy = false;
        }
    }

    /// <summary>« Annuler ces réparations » : la séance qui vient d'être appliquée, par l'annulation habituelle (avec sa question).</summary>
    private async Task UndoFromSimpleHomeAsync()
    {
        if (_simpleBusy || _simpleHome is not { } home)
        {
            return;
        }

        if (_lastApplied?.Session is not { } applied || Sessions.FirstOrDefault(s => s.Session.Id == applied.Id) is not { } session)
        {
            // Séance pas encore relue dans le journal : l'Historique la montre, avec le même bouton « Annuler ».
            SelectedTab = TabHistory;
            return;
        }

        _simpleBusy = true;
        try
        {
            var reportBefore = FixReport;
            home.BeginWork(T("Annulation en cours…"));
            await RevertAsync(session, null);
            if (HasAudit)
            {
                ShowSimpleResults(home);
            }

            home.BackToResults(FixReport != reportBefore ? FixReport : T("Rien n'a été changé."));
        }
        finally
        {
            _simpleBusy = false;
        }
    }

    /// <summary>Le dernier audit gardé, pour « Dernier test : … » dès l'ouverture (jamais présenté comme l'état actuel).</summary>
    private void ShowLastTestOnSimpleHome()
    {
        if (_simpleHome is { } home && _lastAudit is { } last)
        {
            home.LastTest ??= last.At;
        }
    }
}
