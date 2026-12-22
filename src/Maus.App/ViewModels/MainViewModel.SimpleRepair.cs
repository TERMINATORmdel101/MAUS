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

    /// <summary>Pourquoi cela compte : la raison du constat auquel elle répond, la même que sur la carte.</summary>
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
    private ICommand? _confirmSimpleRepair;
    private ICommand? _cancelSimpleRepair;

    /// <summary>Les droits administrateur sont ouverts (remplacé dans les tests).</summary>
    internal Func<bool> HasRepairRights { get; set; } = () => EngineHost.IsElevated;

    /// <summary>Ouvre les droits par le chemin de « Toutes les fonctionnalités » ; vrai s'ils sont ouverts (remplacé dans les tests).</summary>
    internal Func<Task<bool>> OpenRepairRights { get; set; } = OpenRightsOnDemandAsync;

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

    /// <summary>Corrections appliquées par la dernière confirmation.</summary>
    public int SimpleRepairDoneCount
    {
        get => _simpleRepairDoneCount;
        private set => SetProperty(ref _simpleRepairDoneCount, value);
    }

    /// <summary>Corrections qui ont échoué lors de la dernière confirmation : jamais comptées comme faites.</summary>
    public int SimpleRepairFailedCount
    {
        get => _simpleRepairFailedCount;
        private set => SetProperty(ref _simpleRepairFailedCount, value);
    }

    public int SimpleRepairSelectedCount => SimpleRepairChoices.Count(c => c.IsSelected);

    /// <summary>Titre de la feuille : « Réparer 2 choses », « Optimiser 1 chose ».</summary>
    public string SimpleRepairTitle => _simpleFamily == SimpleFamily.Repair
        ? Plural(SimpleRepairSelectedCount, T("Réparer {0} chose"), T("Réparer {0} choses"))
        : Plural(SimpleRepairSelectedCount, T("Optimiser {0} chose"), T("Optimiser {0} choses"));

    public string SimpleRepairGoLabel => _simpleFamily == SimpleFamily.Repair ? T("Réparer maintenant") : T("Optimiser maintenant");

    public bool CanConfirmSimpleRepair => IsSimpleRepairConfirming && !IsSimpleRepairWorking && SimpleRepairSelectedCount > 0;

    public ICommand ConfirmSimpleRepairCommand => _confirmSimpleRepair ??= new AsyncCommand(ApplySimpleRepairAsync);

    /// <summary>« Pas maintenant » : la feuille se ferme, rien n'est changé.</summary>
    public ICommand CancelSimpleRepairCommand => _cancelSimpleRepair ??= new AsyncCommand(() => CloseSimpleRepair());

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
        try
        {
            // PC géré par une organisation (ou gestion illisible) : aucune correction n'y sera appliquée. Ne demander aucun droit.
            if (IsFixingBlockedHere && BlockingReason is { } forbidden)
            {
                SimpleRepairReport = forbidden;
                return false;
            }

            if (!HasRepairRights() && !await OpenRepairRights())
            {
                SimpleRepairReport = EngineLauncher.RightsNotOpenedReport(EngineLauncher.LastEarlyExitCode);
                return false;
            }

            // Droits tout juste ouverts : l'audit automatique (« auditer dès que les droits sont là ») a pu partir ; on attend sa fin.
            await WaitForRunningAuditAsync();

            // Audit sans droits (ou aucun audit) : il n'a préparé aucune correction, le relancer les prépare.
            if ((_lastContext is null || IsLimitedAudit) && (!await RunAuditAsync() || IsLimitedAudit))
            {
                SimpleRepairReport = T("Le test avec les droits n'a pas pu se faire : rien n'a été changé.");
                return false;
            }

            if (BlockingReason is { } blocked)
            {
                SimpleRepairReport = blocked;
                return false;
            }

            // Le même tri que l'écran simple (SimpleVerdict) : les corrections recommandées, non avancées, des constats de la famille.
            var verdict = SimpleVerdict.From(_results, [.. Changes.Select(c => c.Change)]);
            var lines = family == SimpleFamily.Repair ? verdict.Repair : verdict.Optimize;
            foreach (var change in family == SimpleFamily.Repair ? verdict.RepairChanges : verdict.OptimizeChanges)
            {
                // Une correction qui en accompagne d'autres ne répond à aucune ligne : son propre constat dit à quoi elle sert.
                var why = lines.FirstOrDefault(l => l.Changes.Any(c => c.Id == change.Id))?.Why
                    ?? (_results.SelectMany(r => r.Findings).FirstOrDefault(f => f.Id == (change.FindingId ?? change.Id)) is { } finding ? SimpleVerdict.WhyOf(finding) : change.Description);
                var choice = new SimpleRepairChoice(change, why);
                choice.PropertyChanged += OnSimpleChoiceSelected;
                SimpleRepairChoices.Add(choice);
            }

            if (SimpleRepairChoices.Count == 0)
            {
                SimpleRepairReport = family == SimpleFamily.Repair ? T("MAUS n'a rien à réparer seul pour l'instant.") : T("MAUS n'a rien à optimiser seul pour l'instant.");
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

    /// <summary>Étape 5 : applique les corrections cochées par le chemin habituel, avec un point de restauration, puis dit ce qui a été fait.</summary>
    internal async Task ApplySimpleRepairAsync()
    {
        var chosen = SimpleRepairChoices.Where(c => c.IsSelected).Select(c => c.Change.Id).ToHashSet(StringComparer.Ordinal);
        if (!CanConfirmSimpleRepair || chosen.Count == 0 || IsRunning || IsApplying)
        {
            return;
        }

        var family = _simpleFamily;
        var selection = Changes.ToDictionary(c => c.Change.Id, c => c.IsSelected, StringComparer.Ordinal);
        var restorePoint = CreateRestorePoint;
        var appliedBefore = _lastApplied;
        var reportBefore = FixReport;
        CloseSimpleRepair();
        IsSimpleRepairWorking = true;
        try
        {
            foreach (var change in Changes)
            {
                change.IsSelected = chosen.Contains(change.Change.Id);
            }

            // Le bouton simple ne renonce jamais seul au point de restauration.
            CreateRestorePoint = true;

            // La feuille cochée vient d'être confirmée (CanConfirmSimpleRepair, plus haut) : pas de seconde fenêtre.
            await ApplyCoreAsync(confirmedOnSheet: true);
            if (!ReferenceEquals(_lastApplied, appliedBefore) && _lastApplied is { } applied)
            {
                SimpleRepairDoneCount = applied.Verified.Count(v => v.Outcome.Status == ChangeStatus.Applied);
                SimpleRepairFailedCount = applied.Verified.Count(v => v.Outcome.Status == ChangeStatus.Failed);
                SimpleRepairReport = family == SimpleFamily.Repair
                    ? Plural(SimpleRepairDoneCount, T("{0} réparation faite."), T("{0} réparations faites."))
                    : Plural(SimpleRepairDoneCount, T("{0} optimisation faite."), T("{0} optimisations faites."));
                if (applied.LeftOut > 0)
                {
                    SimpleRepairReport += Environment.NewLine + SimpleHomeViewModel.LeftOutText(applied.LeftOut);
                }
            }
            else
            {
                SimpleRepairDoneCount = 0;
                SimpleRepairFailedCount = 0;
                SimpleRepairReport = FixReport.Length > 0 && FixReport != reportBefore ? FixReport : T("Rien n'a été changé.");
            }
        }
        finally
        {
            // Les cases de l'onglet Corrections redeviennent celles de l'utilisateur.
            CreateRestorePoint = restorePoint;
            foreach (var change in Changes)
            {
                if (selection.TryGetValue(change.Change.Id, out var selected))
                {
                    change.IsSelected = selected;
                }
            }

            IsSimpleRepairWorking = false;
            NotifySimpleRepair();
        }
    }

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
    private static async Task<bool> OpenRightsOnDemandAsync()
    {
        if (EngineHost.OnDemand is { } onDemand)
        {
            try
            {
                await onDemand.EnsureElevatedAsync(CancellationToken.None);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Autorisation refusée ou moteur absent : la réponse est « droits fermés », rien n'est changé.
                Breadcrumbs.Add("réparation simple : droits non ouverts (" + ex.GetType().Name + ")");
            }
        }

        return EngineHost.IsElevated;
    }
}
