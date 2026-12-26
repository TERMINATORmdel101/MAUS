using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using Maus.Core;
using Maus.Core.Diagnostics;
using Maus.Core.Fixes;
using Maus.Core.Simple;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Une correction proposée par le bouton simple : cochée d'avance, l'utilisateur peut la décocher.</summary>
public sealed class SimpleRepairChoice(PlannedChange change, string why) : ObservableObject
{
    private bool _isSelected = true;

    public override string ToString() => Title;

    public PlannedChange Change { get; } = change;

    /// <summary>Ce que fait la correction.</summary>
    public string Title => Change.Title;

    /// <summary>Pourquoi cela compte : la raison du constat auquel elle répond, la même que sur la carte, ou, quand un point demande plusieurs corrections, ce que fait celle-ci.</summary>
    public string Why { get; } = why;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

/// <summary>
/// « Réparer » ou « Optimiser » en un bouton : ouvre les droits s'il le faut (moteur à la demande, sans redémarrer MAUS),
/// relance l'audit s'il s'est fait sans droits, choisit les corrections recommandées qui répondent aux constats de la famille,
/// puis les présente cochées. Rien n'est appliqué sans <see cref="ConfirmSimpleRepairCommand"/> : la feuille cochée est la seule
/// confirmation (décision du porteur, 12/12/2026), la fenêtre « Appliquer les corrections ? » n'est pas montrée une seconde fois.
/// L'application passe par le chemin habituel (<see cref="ApplyAsync"/>) : le point de restauration, les questions du moteur, la
/// vérification par un nouvel audit et le journal d'annulation restent tous.
/// </summary>
public sealed partial class MainViewModel
{
    private SimpleFamily _simpleFamily;
    private bool _isSimpleRepairConfirming;
    private bool _isSimpleRepairWorking;
    private string _simpleRepairReport = "";
    private int _simpleRepairDoneCount;
    private int _simpleRepairFailedCount;

    /// <summary>La séance de la dernière confirmation ; <c>null</c> si elle n'a pas eu lieu (question refusée, blocage).</summary>
    private AppliedSession? _simpleRepairApplied;

    private ICommand? _confirmSimpleRepair;
    private ICommand? _cancelSimpleRepair;

    /// <summary>Les droits administrateur sont ouverts (remplacé dans les tests).</summary>
    internal Func<bool> HasRepairRights { get; set; } = () => EngineHost.IsElevated;

    /// <summary>Ouvre les droits par le chemin de « Toutes les fonctionnalités » ; vrai s'ils sont ouverts (remplacé dans les tests).</summary>
    internal Func<Task<bool>> OpenRepairRights
    {
        get => _openRepairRights ?? OpenRightsOnDemandAsync;
        set => _openRepairRights = value;
    }

    private Func<Task<bool>>? _openRepairRights;

    /// <summary>Pourquoi les droits ne se sont pas ouverts à la dernière demande ; <c>null</c> s'ils le sont, ou si MAUS ne le sait pas.</summary>
    private Exception? _rightsFailure;

    /// <summary>Corrections proposées, cochées d'avance, en attente de confirmation.</summary>
    public ObservableCollection<SimpleRepairChoice> SimpleRepairChoices { get; } = [];

    public SimpleFamily SimpleRepairFamily => _simpleFamily;

    /// <summary>La feuille de confirmation est à montrer.</summary>
    public bool IsSimpleRepairConfirming
    {
        get => _isSimpleRepairConfirming;
        private set => SetProperty(ref _isSimpleRepairConfirming, value);
    }

    /// <summary>Droits, audit ou corrections en cours.</summary>
    public bool IsSimpleRepairWorking
    {
        get => _isSimpleRepairWorking;
        private set => SetProperty(ref _isSimpleRepairWorking, value);
    }

    /// <summary>Ce qui a été fait, ou pourquoi rien ne l'a été.</summary>
    public string SimpleRepairReport
    {
        get => _simpleRepairReport;
        private set => SetProperty(ref _simpleRepairReport, value);
    }

    /// <summary>Corrections appliquées par la dernière confirmation, sans celles que le nouvel audit dit sans effet.</summary>
    public int SimpleRepairDoneCount
    {
        get => _simpleRepairDoneCount;
        private set => SetProperty(ref _simpleRepairDoneCount, value);
    }

    /// <summary>Corrections qui ont échoué, ou n'ont pas pu se faire ici, lors de la dernière confirmation : jamais comptées comme faites.</summary>
    public int SimpleRepairFailedCount
    {
        get => _simpleRepairFailedCount;
        private set => SetProperty(ref _simpleRepairFailedCount, value);
    }

    public int SimpleRepairSelectedCount => SimpleRepairChoices.Count(c => c.IsSelected);

    /// <summary>Titre de la feuille : « Faire 2 réparations », « Faire 1 optimisation ».</summary>
    public string SimpleRepairTitle => SimpleHomeViewModel.SheetTitle(_simpleFamily, SimpleRepairSelectedCount);

    public string SimpleRepairGoLabel => _simpleFamily == SimpleFamily.Repair ? T("Réparer maintenant") : T("Optimiser maintenant");

    public bool CanConfirmSimpleRepair => IsSimpleRepairConfirming && !IsSimpleRepairWorking && SimpleRepairSelectedCount > 0;

    public ICommand ConfirmSimpleRepairCommand => _confirmSimpleRepair ??= new AsyncCommand(ApplySimpleRepairAsync);

    /// <summary>« Pas maintenant » : la feuille se ferme, rien n'est changé.</summary>
    public ICommand CancelSimpleRepairCommand => _cancelSimpleRepair ??= new AsyncCommand(() => CloseSimpleRepair());

    /// <summary>
    /// Ouvre les droits s'il le faut, puis relance l'audit s'il s'est fait sans eux : pour « Réparer », « Optimiser » et « Vérifier aussi
    /// ces points ». N'applique rien. Renvoie la raison si ce n'est pas possible, <c>null</c> si un audit avec droits est prêt.
    /// </summary>
    private async Task<string?> PrepareFullAuditAsync()
    {
        // PC géré par une organisation (ou gestion illisible) : aucune correction n'y sera appliquée. Ne demander aucun droit.
        if (IsFixingBlockedHere && BlockingReason is { } forbidden)
        {
            return forbidden;
        }

        if (!HasRepairRights())
        {
            SayWorkStep(T("Windows demande votre autorisation…"));
            if (!await OpenRepairRights())
            {
                return EngineLauncher.RightsNotOpenedReport(_rightsFailure);
            }
        }

        if (IsRunning || _lastContext is null || IsLimitedAudit || _planMissing)
        {
            SayWorkStep(T("MAUS refait le test avec l'autorisation : environ une minute."));
        }

        // Droits tout juste ouverts : l'audit automatique (« auditer dès que les droits sont là ») a pu partir ; on attend sa fin.
        await WaitForRunningAuditAsync();

        // Audit sans droits (ou aucun audit), ou préparation qui a échoué : il n'y a aucune correction prête, le relancer les prépare.
        if ((_lastContext is null || IsLimitedAudit || _planMissing) && (!await RunAuditAsync() || IsLimitedAudit))
        {
            return T("Le test avec les droits n'a pas pu se faire : rien n'a été changé.");
        }

        // Le test s'est fait, pas la préparation : la fin de cet audit dit pourquoi.
        return _planMissing ? _auditEnd : null;
    }

    /// <summary>Étapes 1 à 4 : droits, audit avec droits, choix, feuille cochée. N'applique rien ; vrai si la feuille est prête.</summary>
    internal async Task<bool> PrepareSimpleRepairAsync(SimpleFamily family)
    {
        if (IsRunning || IsApplying || IsSimpleRepairWorking)
        {
            return false;
        }

        CloseSimpleRepair();
        _simpleFamily = family;
        SimpleRepairReport = "";
        IsSimpleRepairWorking = true;

        // Ce que la carte annonçait avant l'autorisation : si le test complet n'en laisse rien à MAUS, sa réponse dit pourquoi.
        var announced = HasAudit && (IsLimitedAudit || _planMissing) ? SimpleVerdict.From(_results, null).LinesOf(family) : [];
        try
        {
            if (await PrepareFullAuditAsync() is { } refused)
            {
                SimpleRepairReport = refused;
                return false;
            }

            if (BlockingReason is { } blocked)
            {
                SimpleRepairReport = blocked;
                return false;
            }

            // Le même tri que l'écran simple (SimpleVerdict) : les corrections recommandées, non avancées, des constats de la famille.
            var verdict = SimpleVerdict.From(_results, [.. Changes.Select(c => c.Change)]);
            var lines = verdict.LinesOf(family);
            foreach (var change in family == SimpleFamily.Repair ? verdict.RepairChanges : verdict.OptimizeChanges)
            {
                // Une correction qui en accompagne d'autres ne répond à aucune ligne : son propre constat dit à quoi elle sert.
                // Plusieurs corrections pour un seul point : sa raison, la même sous chacune, ne les distinguerait pas ; leur description, si.
                var line = lines.FirstOrDefault(l => l.Changes.Any(c => c.Id == change.Id));
                var why = line is { Changes.Count: > 1 } ? SimpleVerdict.FirstSentences(change.Description) : line?.Why
                    ?? (_results.SelectMany(r => r.Findings).FirstOrDefault(f => f.Id == (change.FindingId ?? change.Id)) is { } finding ? SimpleVerdict.WhyOf(finding) : change.Description);
                var choice = new SimpleRepairChoice(change, why);
                choice.PropertyChanged += OnSimpleChoiceSelected;
                SimpleRepairChoices.Add(choice);
            }

            if (SimpleRepairChoices.Count == 0)
            {
                SimpleRepairReport = family == SimpleFamily.Repair ? T("MAUS n'a rien à réparer seul pour l'instant.") : T("MAUS n'a rien à optimiser seul pour l'instant.");
                if (verdict.WhyNothingIsLeft(announced, _results) is { } why)
                {
                    SimpleRepairReport += Environment.NewLine + why;
                }

                if (OtherAccountNotice is { } otherAccount)
                {
                    SimpleRepairReport += Environment.NewLine + otherAccount;
                }

                return false;
            }

            IsSimpleRepairConfirming = true;
            return true;
        }
        finally
        {
            IsSimpleRepairWorking = false;
            NotifySimpleRepair();
        }
    }

    /// <summary>
    /// Étape 5 : applique les corrections cochées par le chemin habituel, avec un point de restauration, puis dit ce qui a été fait, ou
    /// pourquoi rien ne l'a été.
    /// </summary>
    internal async Task ApplySimpleRepairAsync()
    {
        // Le résultat d'une confirmation d'avant ne doit jamais passer pour celui de celle-ci.
        _simpleRepairApplied = null;
        SimpleRepairDoneCount = 0;
        SimpleRepairFailedCount = 0;
        if (IsWriting || IsRunning || IsSimpleRepairWorking)
        {
            // La feuille reste ouverte : elle resservira à la fin de l'autre travail.
            SimpleRepairReport = OtherWorkText;
            return;
        }

        if (!CanConfirmSimpleRepair)
        {
            SimpleRepairReport = T("Aucune correction n'est cochée : rien n'a été changé.");
            return;
        }

        var chosen = SimpleRepairChoices.Where(c => c.IsSelected).Select(c => c.Change.Id).ToHashSet(StringComparer.Ordinal);
        var family = _simpleFamily;
        var selection = Selection();
        var restorePoint = CreateRestorePoint;
        var appliedBefore = _lastApplied;
        CloseSimpleRepair();
        IsSimpleRepairWorking = true;
        try
        {
            foreach (var change in Changes)
            {
                change.IsSelected = chosen.Contains(change.Change.Id);
            }

            // Une ligne de la feuille que MAUS ne propose plus (constat marqué « voulu » entre-temps) : dite, comme celles que le moteur
            // écarte. Comptée par identifiant : deux corrections peuvent porter le même.
            var offered = ChosenChanges().Select(c => c.Change.Id).ToHashSet(StringComparer.Ordinal);
            var missing = chosen.Count(id => !offered.Contains(id));

            // Le bouton simple ne renonce jamais seul au point de restauration.
            CreateRestorePoint = true;

            // La feuille cochée vient d'être confirmée (CanConfirmSimpleRepair, plus haut) : pas de seconde fenêtre.
            var said = await ApplyCoreAsync(confirmedOnSheet: true);
            if (!ReferenceEquals(_lastApplied, appliedBefore) && _lastApplied is { } applied)
            {
                _simpleRepairApplied = applied with { LeftOut = applied.LeftOut + missing };
                SimpleRepairDoneCount = applied.Verified.Count(IsDone);
                SimpleRepairFailedCount = applied.Verified.Count(NotDone);
                SimpleRepairReport = family == SimpleFamily.Repair
                    ? Plural(SimpleRepairDoneCount, T("{0} réparation faite."), T("{0} réparations faites."))
                    : Plural(SimpleRepairDoneCount, T("{0} optimisation faite."), T("{0} optimisations faites."));
                if (_simpleRepairApplied.LeftOut > 0)
                {
                    SimpleRepairReport += Environment.NewLine + SimpleHomeViewModel.LeftOutText(_simpleRepairApplied.LeftOut);
                }

                // Rien de fait ni d'échoué : la raison de chacune (déjà en place, par exemple). Celles que le moteur ne propose plus, en
                // fin de liste, viennent d'être dites ; celles qui manquaient dès la feuille n'y sont pas.
                if (SimpleRepairDoneCount + SimpleRepairFailedCount + applied.NoEffect == 0)
                {
                    SimpleRepairReport = string.Join(Environment.NewLine, applied.Verified.SkipLast(applied.LeftOut).Select(LineOf).Prepend(SimpleRepairReport));
                }
            }
            else
            {
                // Rien n'a commencé : MAUS n'applique pas de correction ici, ou ne propose plus aucune de celles qui étaient cochées.
                SimpleRepairReport = said ? FixReportForHome
                    : BlockingReason is { } blocked ? blocked
                    : ChosenChanges().Count == 0 ? SimpleHomeViewModel.LeftOutText(chosen.Count)
                    : T("Rien n'a été changé.");
            }
        }
        finally
        {
            // Les cases de l'onglet Corrections redeviennent celles de l'utilisateur.
            CreateRestorePoint = restorePoint;
            foreach (var change in Changes)
            {
                change.IsSelected = ChoiceFor(change.Change, selection) ?? change.IsSelected;
            }

            IsSimpleRepairWorking = false;
            NotifySimpleRepair();
        }
    }

    /// <summary>
    /// Une réparation faite : écrite, et pas « sans effet » d'après le nouvel audit. C'est ce que compte « {0} réparations faites » et ce que
    /// nomme la liste de l'écran de fin ; une correction déjà en place n'en fait pas partie. « Non vérifié » en fait partie, sans le dire.
    /// </summary>
    private static bool IsDone(VerifiedOutcome verified) => verified.Outcome.Status == ChangeStatus.Applied && verified.Check != EffectCheck.NoEffect;

    /// <summary>Échec, ou correction qui n'a pas pu se faire ici (valeur illisible, autre compte) ; pas « déjà en place ».</summary>
    private static bool NotDone(VerifiedOutcome verified) => verified.Outcome.Status == ChangeStatus.Failed || verified.Outcome.NotAllowed;

    private static string LineOf(VerifiedOutcome verified) => T("{0} : {1}", verified.Outcome.Title, verified.Message);

    /// <summary>
    /// Ce que l'écran de fin doit nommer, avec sa raison : l'échec de l'audit de vérification, chaque correction sans effet, en échec ou
    /// impossible ici. « Non vérifié » n'y est pas : sur Windows Famille, l'effet de certaines stratégies ne peut pas être relu.
    /// </summary>
    private static List<string> DetailsOf(AppliedSession applied)
    {
        var lines = applied.Verified.Where(v => v.Check == EffectCheck.NoEffect || NotDone(v)).Select(LineOf).ToList();
        if (!applied.Audited)
        {
            lines.Insert(0, VerificationFailedText);
        }

        return lines;
    }

    /// <summary>Ce que MAUS a changé, une ligne par réparation faite, dans l'ordre où le moteur les a appliquées.</summary>
    private static List<string> ChangedOf(AppliedSession applied) => [.. applied.Verified.Where(IsDone).Select(v => v.Outcome.Title)];

    /// <summary>Attend la fin d'un audit déjà en cours (dix minutes au plus) : deux audits à la fois ne se font jamais.</summary>
    private async Task WaitForRunningAuditAsync()
    {
        for (var waited = 0; IsRunning && waited < 3000; waited++)
        {
            await Task.Delay(200);
        }
    }

    private void CloseSimpleRepair()
    {
        foreach (var choice in SimpleRepairChoices)
        {
            choice.PropertyChanged -= OnSimpleChoiceSelected;
        }

        SimpleRepairChoices.Clear();
        IsSimpleRepairConfirming = false;
        NotifySimpleRepair();
    }

    private void OnSimpleChoiceSelected(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SimpleRepairChoice.IsSelected))
        {
            NotifySimpleRepair();
        }
    }

    private void NotifySimpleRepair()
    {
        OnPropertyChanged(nameof(SimpleRepairFamily));
        OnPropertyChanged(nameof(SimpleRepairSelectedCount));
        OnPropertyChanged(nameof(SimpleRepairTitle));
        OnPropertyChanged(nameof(SimpleRepairGoLabel));
        OnPropertyChanged(nameof(CanConfirmSimpleRepair));
    }

    /// <summary>Le chemin de « Toutes les fonctionnalités » : le moteur administrateur démarre, MAUS ne redémarre pas.</summary>
    private async Task<bool> OpenRightsOnDemandAsync()
    {
        _rightsFailure = null;
        if (EngineHost.OnDemand is { } onDemand)
        {
            try
            {
                await onDemand.EnsureElevatedAsync(CancellationToken.None);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Autorisation refusée ou moteur absent : la réponse est « droits fermés », rien n'est changé, et la raison sera dite.
                _rightsFailure = ex;
                Breadcrumbs.Add("réparation simple : droits non ouverts (" + ex.GetType().Name + ")");
            }
        }

        return EngineHost.IsElevated;
    }
}
