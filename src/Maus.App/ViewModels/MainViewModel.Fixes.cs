using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Windows.Input;
using System.Windows.Interop;
using Maus.App.Appearance;
using Maus.Core;
using Maus.Core.Diagnostics;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Modules.M20Software;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Onglet Corrections : sélection, application, vérification par un nouvel audit, Explorateur.</summary>
public sealed partial class MainViewModel
{
    private string? _blockingReason;
    private string? _otherAccountNotice;
    private bool _showMoreChanges;
    private bool _createRestorePoint = true;
    private bool _enableProtection;
    private string _fixReport = string.Empty;
    private bool _isApplying;
    private bool _needsExplorerRestart;
    private AppliedSession? _lastApplied;

    /// <summary>Les corrections du dernier audit n'ont pas pu être préparées : leur liste manque, ou date d'avant lui.</summary>
    private bool _planMissing;

    /// <summary>Sans préparation, MAUS ne sait pas s'il y a quelque chose à corriger : il le dit, et comment l'apprendre.</summary>
    private static string PlanMissingText => T("MAUS n'a pas pu préparer les corrections après cet audit : relancez l'audit pour avoir leur liste à jour.");

    /// <summary>Toutes les séances de cette ouverture de MAUS, dans l'ordre : le rapport part de l'audit d'avant la première.</summary>
    private readonly List<AppliedSession> _appliedHere = [];

    /// <summary>Langue de cette fenêtre, donc des textes gardés dans <see cref="_appliedHere"/>.</summary>
    private readonly string _language = Language;

    /// <summary>
    /// Changement de langue : la nouvelle fenêtre garde les séances de cette ouverture, pour le rapport et pour ce qui attend encore une
    /// fermeture de session. Titres et comptes rendus passent dans la nouvelle langue quand MAUS les reconnaît ; les valeurs lues restent telles quelles.
    /// </summary>
    private void KeepAppliedOf(MainViewModel replaced)
    {
        string Today(string text) => Maus.Core.Localization.KeptTitles.InTodaysLanguage(text, replaced._language);
        _appliedHere.AddRange(replaced._appliedHere.Select(kept => kept with
        {
            Before = kept.Before with
            {
                Modules = [.. kept.Before.Modules.Select(m => m with { Findings = [.. m.Findings.Select(f => Maus.Core.Follow.WhatChanged.IsStartupEntry(f.Id) ? f : f with { Title = Today(f.Title) })] })],
            },
            Verified = [.. kept.Verified.Select(v => v with { Outcome = v.Outcome with { Title = Today(v.Outcome.Title) }, Message = Today(v.Message) })],
        }));
        _lastApplied = replaced._lastApplied is null ? null : _appliedHere.LastOrDefault();
        _softwareLaunches.AddRange(replaced._softwareLaunches);
    }

    public ObservableCollection<ChangeViewModel> Changes { get; } = [];

    /// <summary>Corrections recommandées, affichées d'emblée (les mêmes que celles déjà cochées).</summary>
    public ObservableCollection<ChangeViewModel> ImportantChanges { get; } = [];

    /// <summary>Le reste, au choix : derrière un simple lien, ouvert dès qu'une de ces corrections est cochée.</summary>
    public ObservableCollection<ChangeViewModel> MoreChanges { get; } = [];

    public bool HasMoreChanges => MoreChanges.Count > 0;

    /// <summary>« Facultatives » seulement si aucune ne répond à un constat rouge : celles d'un problème se choisissent aussi, mais elles sont annoncées.</summary>
    public string MoreChangesLabel
    {
        get
        {
            var red = _results.SelectMany(r => r.Findings).Where(f => f.Status == FindingStatus.Problem).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
            var urgent = MoreChanges.Count(c => red.Contains(c.Change.FindingId ?? c.Change.Id));
            if (MoreChanges.Count == 1)
            {
                return urgent == 0 ? T("Voir 1 autre correction, facultative") : T("Voir 1 autre correction, au choix, pour un problème");
            }

            return urgent == 0
                ? T("Voir {0} autres corrections, facultatives", MoreChanges.Count)
                : T("Voir {0} autres corrections, au choix, dont {1} pour un problème", MoreChanges.Count, urgent);
        }
    }

    public bool ShowMoreChanges
    {
        get => _showMoreChanges;
        set => SetProperty(ref _showMoreChanges, value);
    }

    /// <summary>Idées reçues que MAUS ne suit pas, chacune avec sa source (onglet Corrections).</summary>
    public IReadOnlyList<MythViewModel> Myths { get; } = Maus.Core.Reporting.OptimizationMyths.All.Select(m => new MythViewModel(m)).ToList();

    public string MythsTitle => T("Idées reçues que MAUS ne suit pas ({0})", Myths.Count);

    public IReadOnlyList<ProfileViewModel> Profiles { get; }

    public ICommand ApplyCommand { get; }

    public ICommand RestartExplorerCommand { get; }

    public ICommand RestartPcCommand { get; }

    public int SelectedCount => ChosenChanges().Count;

    /// <summary>Les corrections cochées, sans celles qui n'en accompagnent aucune autre (<see cref="FollowingChanges"/>).</summary>
    private List<ChangeViewModel> ChosenChanges() => FollowingChanges.Kept(Changes.Where(c => c.IsSelected), c => c.Change);

    public bool CanApply => _lastContext is not null && !IsBlocked && !IsWriting && !IsRunning && SelectedCount > 0;

    public string ApplyLabel => SelectedCount == 0 ? T("Aucune correction cochée") : T("Appliquer la sélection ({0})", SelectedCount);

    public string ChangesSummary => ShownText.WithSignsKept(_lastContext is null
        ? T("Lancez d'abord l'audit : les corrections proposées apparaîtront ici.")
        : RightsOpenedSinceLimitedAudit
        ? LimitedAuditRightsOpen
        : IsPlainLimitedAudit
        ? T("Cet audit s'est fait sans droits administrateur : MAUS n'a préparé aucune correction. Cliquez sur « Toutes les fonctionnalités », puis relancez l'audit pour les voir.")
        : IsLimitedAudit
        ? T("Cet audit s'est fait sans droits administrateur : MAUS n'a préparé aucune correction.")
        : _planMissing
        ? PlanMissingText
        : Changes.Count == 0
            ? SomeFixesNotPrepared
                ? T("Aucune correction à proposer dans ce que MAUS a pu vérifier. Une partie du PC n'a pas été vérifiée, ou une correction n'a pas pu être préparée : MAUS ne peut pas dire que tout est en ordre.")
                : T("Aucune correction à proposer : tout ce que MAUS sait corriger est déjà en ordre (ou marqué « voulu »).")
            : Changes.Count == 1
                ? T("1 correction proposée. Cochez-la si vous la voulez : rien n'est modifié sans votre accord.")
                : T("{0} corrections proposées. Cochez celles que vous voulez, ou choisissez un profil. Rien n'est modifié sans votre accord.", Changes.Count))!;

    /// <summary>
    /// Une liste vide ne prouve pas que tout est en ordre : un module qui sait corriger n'a pas été lancé ou a échoué, ou un de ses constats
    /// corrigeables aurait dû donner une correction. Les tâches planifiées restent une simple information, mais se corrigent aussi.
    /// </summary>
    private bool SomeFixesNotPrepared
    {
        get
        {
            var fixable = _engine.Modules.OfType<IFixableModule>().Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
            return _results.Where(r => fixable.Contains(r.ModuleId)).Any(r => r.Error is not null
                || r.Findings.Any(f => f.Fixable && (f.IsDeviation || (f.AcknowledgedFrom is null && f.Id == Maus.Core.Follow.WhatChanged.TasksFindingId))));
        }
    }

    public string? BlockingReason
    {
        get => _blockingReason;
        private set
        {
            if (SetProperty(ref _blockingReason, value))
            {
                OnPropertyChanged(nameof(IsBlocked));
                OnPropertyChanged(nameof(ShowBlockingBanner));
                OnPropertyChanged(nameof(CanApply));
            }
        }
    }

    public bool IsBlocked => BlockingReason is not null;

    /// <summary>
    /// MAUS tourne sous un autre compte administrateur que la personne de la session : un avertissement, pas un blocage. Les
    /// corrections communes au PC restent applicables ; celles du profil ne sont pas proposées.
    /// </summary>
    public string? OtherAccountNotice
    {
        get => _otherAccountNotice;
        private set
        {
            if (SetProperty(ref _otherAccountNotice, value))
            {
                OnPropertyChanged(nameof(HasOtherAccountNotice));
            }
        }
    }

    public bool HasOtherAccountNotice => OtherAccountNotice is not null;

    /// <summary>Audit sans droits sur un PC qui n'est pas géré par une organisation : le mode limité, qui n'est pas une anomalie.</summary>
    private bool IsPlainLimitedAudit => IsLimitedAudit && !IsFixingBlockedHere;

    /// <summary>PC géré par une organisation, ou gestion illisible : MAUS n'y applique aucune correction, avec ou sans droits.</summary>
    private bool IsFixingBlockedHere => _lastContext?.Hardware is { IsManaged: true } or { ManagementUnknown: true };

    /// <summary>
    /// Bandeau rouge : un vrai blocage. En mode limité, le résumé en haut de la page dit déjà quoi faire ; les corrections
    /// restent bloquées de la même façon, seul le bandeau disparaît.
    /// </summary>
    public bool ShowBlockingBanner => IsBlocked && !IsPlainLimitedAudit;

    public bool CreateRestorePoint
    {
        get => _createRestorePoint;
        set => SetProperty(ref _createRestorePoint, value);
    }

    public bool EnableProtection
    {
        get => _enableProtection;
        set => SetProperty(ref _enableProtection, value);
    }

    public string FixReport
    {
        get => _fixReport;
        private set
        {
            if (SetProperty(ref _fixReport, value))
            {
                OnPropertyChanged(nameof(HasFixReport));
            }
        }
    }

    public bool HasFixReport => FixReport.Length > 0;

    public bool IsApplying
    {
        get => _isApplying;
        private set
        {
            if (SetProperty(ref _isApplying, value))
            {
                OnPropertyChanged(nameof(CanApply));
            }
        }
    }

    /// <summary>Des corrections de la barre des tâches attendent un redémarrage de l'Explorateur.</summary>
    public bool NeedsExplorerRestart
    {
        get => _needsExplorerRestart;
        private set => SetProperty(ref _needsExplorerRestart, value);
    }

    /// <summary>Recalcule les corrections (par le moteur) en gardant les cases que l'utilisateur a déjà cochées ou décochées (<see cref="ChoiceFor"/>).</summary>
    private async Task ReplanAsync()
    {
        if (_lastContext is null)
        {
            return;
        }

        IReadOnlyList<PlannedChange>? plan = null;
        try
        {
            plan = await Engine.PlanAsync(CancellationToken.None);
        }
        finally
        {
            _planMissing = plan is null;
            if (_planMissing)
            {
                OnPropertyChanged(nameof(ChangesSummary));
                NotifyJourney();
            }
        }

        var previous = Selection();
        foreach (var change in Changes)
        {
            change.PropertyChanged -= OnChangeSelected;
        }

        Changes.Clear();
        ImportantChanges.Clear();
        MoreChanges.Clear();
        foreach (var change in plan)
        {
            var item = new ChangeViewModel(change, Modules.FirstOrDefault(m => m.Id == change.ModuleId)?.Header);

            // Une correction qui en accompagne d'autres, toutes laissées au choix, reste avec celles qui sont cochées. Le plan la donne après elles.
            item.IsSelected = ChoiceFor(change, previous)
                ?? (item.IsSelected || (change.IsChoice && change.Follows.Any(id => Changes.Any(c => c.IsSelected && c.Change.Id == id))));

            item.PropertyChanged += OnChangeSelected;
            Changes.Add(item);
            (change.Recommended && !change.Advanced ? ImportantChanges : MoreChanges).Add(item);
        }

        ShowMoreChanges |= MoreChanges.Any(c => c.IsSelected);
        if (_journalRead)
        {
            // Ces cartes sont neuves : ce que le journal disait des précédentes vaut aussi pour elles.
            MarkComeBack([.. Sessions.Select(s => s.Session)]);
        }

        NotifyPlan();
    }

    /// <summary>Les cases telles qu'elles sont, pour les remettre sur les mêmes corrections après un nouveau plan.</summary>
    private List<(PlannedChange Change, bool Selected)> Selection() => [.. Changes.Select(c => (c.Change, c.IsSelected))];

    /// <summary>
    /// La case cochée ou décochée pour cette correction avant le nouveau plan ; <c>null</c> si elle n'y était pas. L'identifiant ne suffit
    /// pas : celui d'une tâche planifiée peut passer à une autre tâche au nom très proche, que personne n'a choisie. La même écriture
    /// d'abord, puis le même identifiant, s'il écrit au moins un des mêmes réglages. <c>null</c> aussi quand la correction est devenue un choix,
    /// ou une recommandation : l'ancienne case répondait à une autre proposition, celle du nouveau plan compte.
    /// </summary>
    internal static bool? ChoiceFor(PlannedChange change, IReadOnlyList<(PlannedChange Change, bool Selected)> before)
    {
        var settings = change.Writes.Select(w => w.Key.Identity).ToHashSet(StringComparer.Ordinal);
        var same = before.Where(b => b.Change.ModuleId == change.ModuleId && WritesTheSame(b.Change, change)).OrderByDescending(b => b.Change.Id == change.Id)
            .Concat(before.Where(b => b.Change.Id == change.Id && b.Change.Writes.Any(w => settings.Contains(w.Key.Identity))));
        return same.Take(1).Where(b => b.Change.Recommended == change.Recommended && b.Change.IsChoice == change.IsChoice)
            .Select(b => (bool?)b.Selected).FirstOrDefault();
    }

    private static bool WritesTheSame(PlannedChange one, PlannedChange other) => one.Writes.Count > 0 && one.Writes.Count == other.Writes.Count
        && one.Writes.Zip(other.Writes).All(p => p.First.Key.Identity == p.Second.Key.Identity && SettingValue.AreEquivalent(p.First.Value, p.Second.Value));

    /// <summary>Audit sans droits : aucune correction préparée, et celles d'un audit précédent ne valent plus pour ce qui est affiché.</summary>
    /// <param name="keepApplied">Audit relancé par un changement de langue : le rapport garde les corrections déjà faites, sans comparaison.</param>
    private void ForgetPlan(bool keepApplied)
    {
        foreach (var change in Changes)
        {
            change.PropertyChanged -= OnChangeSelected;
        }

        Changes.Clear();
        ImportantChanges.Clear();
        MoreChanges.Clear();
        _lastApplied = keepApplied ? _lastApplied : null;
        _planMissing = false;
        NotifyPlan();
    }

    private void NotifyPlan()
    {
        OnPropertyChanged(nameof(ShowBlockingBanner));
        OnPropertyChanged(nameof(HasMoreChanges));
        OnPropertyChanged(nameof(MoreChangesLabel));
        OnPropertyChanged(nameof(HasComeBackChanges));
        OnPropertyChanged(nameof(RecheckComeBackLabel));
        OnSelectionChanged();
        OnPropertyChanged(nameof(ChangesSummary));
    }

    private void OnChangeSelected(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChangeViewModel.IsSelected))
        {
            if (sender is ChangeViewModel clicked)
            {
                FollowingChanges.Sync(Changes, clicked, c => c.Change, c => c.IsSelected, (c, selected) => c.IsSelected = selected);
            }

            // Rien de coché ne reste caché : cette liste s'ouvre dès qu'une de ses corrections est choisie.
            ShowMoreChanges |= sender is ChangeViewModel { IsSelected: true } change && MoreChanges.Contains(change);
            OnSelectionChanged();
        }
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(ApplyLabel));
        OnPropertyChanged(nameof(CanApply));
    }

    private void ApplyProfile(FixProfile profile)
    {
        foreach (var change in Changes)
        {
            change.IsSelected = profile.Selects(change.Change);
        }

        var chosen = ChosenChanges();
        StatusText = T("Profil « {0} » : {1}, dont {2} avec avertissement. Rien n'est appliqué avant votre confirmation.",
            profile.Name, Plural(chosen.Count, T("{0} correction cochée"), T("{0} corrections cochées")), chosen.Count(c => c.Change.Warning is not null));
    }

    internal Task ApplyAsync() => ApplyCoreAsync(confirmedOnSheet: false);

    /// <summary>
    /// Ce qu'il faut lire avant d'accepter une correction. MAUS lancé en administrateur n'a pas de moteur séparé, donc pas la seconde
    /// question de ce moteur : son texte est montré ici. Avec un moteur séparé, c'est lui qui la pose ; elle ne serait que lue deux fois.
    /// </summary>
    private static string? WarningOf(PlannedChange change) =>
        change.EngineQuestion is null || EngineHost.OnDemand is not null ? change.Warning
            : change.Warning is null ? change.EngineQuestion
            : change.Warning + Environment.NewLine + change.EngineQuestion;

    /// <summary>
    /// Applique les corrections cochées. <paramref name="confirmedOnSheet"/> : la personne vient de confirmer sur la feuille cochée
    /// de l'accueil simple, qui dit déjà tout ce que dit la fenêtre « Appliquer les corrections ? » ; cette fenêtre n'est alors pas
    /// montrée une seconde fois (décision du porteur, 12/12/2026). Tout le reste est inchangé : point de restauration, questions du
    /// moteur, vérification par un nouvel audit, journal d'annulation.
    /// </summary>
    /// <returns>Vrai si <see cref="FixReport"/> dit ce qui s'est passé ; faux si rien n'a commencé (rien à appliquer, blocage, question refusée).</returns>
    private async Task<bool> ApplyCoreAsync(bool confirmedOnSheet)
    {
        var selected = ChosenChanges().Select(c => c.Change).ToList();
        if (_lastContext is null || selected.Count == 0 || IsBlocked)
        {
            return false;
        }

        var warnings = selected.Select(c => (c.Title, Warning: WarningOf(c))).Where(c => c.Warning is not null).Select(c => "• " + T("{0} : {1}", c.Title, c.Warning)).ToList();
        var message = new StringBuilder()
            .AppendLine(Plural(selected.Count, T("MAUS va appliquer {0} correction."), T("MAUS va appliquer {0} corrections.")))
            .AppendLine();

        // Récapitulatif : ce qui change, regroupé selon le moment où l'effet sera complet.
        const int Shown = 12;
        foreach (var group in selected.GroupBy(c => ChangeViewModel.ShownEffect(c.Effect)).OrderBy(g => g.Key))
        {
            message.AppendLine(group.Key == ChangeEffect.Immediate ? T("Effet immédiat :") : T("{0} :", char.ToUpper(Labels.Of(group.Key)[0], Culture) + Labels.Of(group.Key)[1..]));
            foreach (var change in group.Take(Shown))
            {
                message.Append("  • ").AppendLine(change.Title);
            }

            if (group.Count() > Shown)
            {
                message.AppendLine("  " + Plural(group.Count() - Shown, T("… et {0} autre."), T("… et {0} autres.")));
            }
        }

        message.AppendLine()
            .AppendLine(CreateRestorePoint
                ? T("Un point de restauration sera d'abord créé, puis vérifié.")
                : T("Aucun point de restauration ne sera créé (le journal permettra quand même d'annuler)."))
;
        if (warnings.Count > 0)
        {
            message.AppendLine().AppendLine(T("À lire avant de continuer :")).AppendLine(string.Join(Environment.NewLine, warnings));
        }

        // Un PC personnel qui parle ensuite d'« organisation » : dit avant d'appliquer, pas découvert après dans Paramètres.
        if (PlannedChange.PolicyNoticeFor(selected) is { } policy)
        {
            message.AppendLine().AppendLine(policy);
        }

        if (!confirmedOnSheet && !ConfirmWriting(T("Appliquer les corrections ?"), Maus.Core.Reporting.ConfirmationText.Build(message.ToString(),
                undo: T("chaque valeur d'origine est enregistrée ; la page « Historique » annule une correction ou toute la séance, sauf mention contraire."),
                reminder: Maus.Core.Legal.Disclaimer.ChangeReminder)))
        {
            return false;
        }

        // Regardé après la question : une annulation ou un audit a pu commencer pendant qu'elle était ouverte. Deux travaux à la fois
        // n'auraient qu'un audit de vérification pour deux.
        if (IsWriting || IsRunning)
        {
            FixReport = AboveFixReport(OtherWorkText);
            ForgetRepairResultOnceShown();
            return true;
        }

        IsApplying = true;
        _mayHaveWritten = _engineAsked = false;
        string?[] end = [];
        SetApplyStep(2);
        FixReport = EngineHost.OnDemand is { WillAuditBeforeFixing: true }
            ? T("Les droits s'étaient refermés : MAUS refait d'abord son contrôle, puis applique les corrections. Cela peut prendre une minute.")
            : T("Corrections en cours… (la création du point de restauration peut prendre une minute)");
        SayWorkStep(FixReport);
        try
        {
            var context = _lastContext;
            var before = AuditReport.Create(context, _results);
            var scoreBefore = Score;
            var ids = selected.Select(c => c.Id).ToList();
            var options = new ApplyOptions { CreateRestorePoint = CreateRestorePoint, EnableProtectionIfNeeded = EnableProtection };
            ForgetJournalReading();
            var result = await ApplyViaEngineAsync(ids, options);
            _untouchedReading = false;

            // Protection simplement coupée : le bon choix est proposé avant de renoncer au point de restauration.
            if (result.Blocked && result.RestorePoint is { Status: RestorePointStatus.ProtectionDisabled } &&
                Confirm(T("Protection du système coupée"), T("Activer la protection du système et continuer ?") + Environment.NewLine + Environment.NewLine +
                    T("Elle occupe en général 3 à 5 % du disque. Annuler vos corrections ne la coupera pas de nouveau : elle se règle ensuite dans les paramètres de Windows.")))
            {
                options = options with { EnableProtectionIfNeeded = true };
                result = await ApplyViaEngineAsync(ids, options);
            }

            if (result.Blocked && result.RestorePoint is { Succeeded: false } point &&
                Confirm(T("Point de restauration impossible"), point.Message + Environment.NewLine + Environment.NewLine +
                    T("Continuer sans point de restauration ? Le journal de MAUS permettra quand même d'annuler chaque correction.")))
            {
                result = await ApplyViaEngineAsync(ids, options with { CreateRestorePoint = false, ProceedWithoutRestorePoint = true });
            }

            if (result.Blocked)
            {
                _engineAsked = false;
                SetApplyStep(0);
                FixReport = Describe(result, []);
                end = [result.RestorePoint?.Message, result.BlockedReason];
                return true;
            }

            _notReadAgain = _mayHaveWritten = true;

            // Pour les retrouver le lendemain : l'accueil garde la date des corrections faites, d'où qu'elles viennent, tant que le journal
            // propose encore de les annuler. Une séance qui a encore quelque chose à annuler la garde aussi sans résultat « fait » : un
            // retour arrière échoué laisse peut-être la valeur modifiée en place.
            if (result.Changes.Any(c => c.Status == ChangeStatus.Applied) || result.Session?.CanRevertAs(_accountSid) == true)
            {
                await RememberFixAsync(result.Session is { } written && Maus.Core.Platform.StoredValues.IsPastDate(written.CreatedAt) ? written.CreatedAt : DateTimeOffset.Now);
            }

            // Le moteur refait son plan avant d'appliquer : ce qu'il ne propose plus n'a pas été touché, et le compte rendu le nomme.
            var answered = result.Changes.Select(c => c.ChangeId).ToHashSet(StringComparer.Ordinal);
            var leftOut = selected.Where(c => !answered.Contains(c.Id)).ToList();
            result = result with
            {
                Changes = [.. result.Changes, .. leftOut.Select(c => new ChangeOutcome(c.Id, c.Title, ChangeStatus.Skipped, T("Le nouveau contrôle ne la propose plus : elle n'a pas été appliquée.")))],
            };

            // Verify, second niveau : un nouvel audit relit l'état effectif (une stratégie peut être ignorée sur Famille).
            SetApplyStep(3);
            _onlyVerifying = true;
            FixReport = T("Corrections faites. Vérification par un nouvel audit…");
            SayWorkStep(FixReport);

            // Audit de vérification en échec : les résultats affichés sont encore ceux d'AVANT les corrections. Les comparer
            // ferait passer chaque correction pour « sans effet », et le journal le garderait : elles restent « non vérifiées ».
            // Moteur arrêté entre-temps : cet audit sans droits ne vérifie rien non plus, et noter le journal redemanderait une autorisation.
            var audited = await RunAuditAsync() && !IsLimitedAudit;
            var verified = audited
                ? FixVerification.CompareWithAudit(selected, result, _results, _lastContext!.Windows)
                : FixVerification.AuditFailed(result);
            if (result.Session is { } session && !IsLimitedAudit && CanReadJournalSilently())
            {
                try
                {
                    await Engine.RecordVerificationAsync(session.Id, verified, CancellationToken.None);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Simple annotation du journal : son échec ne dit rien des corrections, déjà faites.
                    Maus.Core.Diagnostics.CrashLog.Write(ex, "note d'effet des corrections");
                }
            }

            _lastApplied = new AppliedSession(before, result.Session, verified, leftOut.Count, audited, result.RequiredEffect);
            _appliedHere.Add(_lastApplied);
            NotifyJourney();

            // Une séance de plus n'a pas redémarré l'Explorateur : ce que les précédentes attendent reste à faire.
            NeedsExplorerRestart |= verified.Any(v => v.Outcome.Status == ChangeStatus.Applied && v.Outcome.Effect == ChangeEffect.ExplorerRestart);
            FixReport = Describe(result, verified, verificationFailed: !audited);
            end = EndOf(result, verified, leftOut.Count, verificationFailed: !audited);
            if (result.RequiredEffect == ChangeEffect.Restart)
            {
                RememberRestart(DateTimeOffset.Now);
            }

            SetApplyStep(5);
            if (audited && ScoreChange(scoreBefore, Score, IsScorePartial) is { } change)
            {
                // Avant / après, en tête du compte rendu et sur l'accueil.
                FixReport = change + Environment.NewLine + Environment.NewLine + FixReport;
                StatusText = change;
                if (!IsScorePartial)
                {
                    ShowScoreDelta(scoreBefore, Score);
                }
            }

            if (!IsLimitedAudit)
            {
                await TryRefreshJournalAsync();
            }
        }
        catch (Maus.Core.Engine.Broker.EngineDeclinedException declined)
        {
            SetApplyStep(0);
            KeepReadingIfUntouched();
            FixReport = declined.Message;
            end = [FixReport];
        }
        catch (Exception ex)
        {
            Maus.Core.Diagnostics.CrashLog.Write(ex, "corrections");

            // Le moteur a reçu la demande puis s'est arrêté : les premières corrections sont peut-être écrites, et le journal les propose.
            // Une relecture du journal, en entier, efface cette date s'il n'y a rien à annuler.
            if (_engineAsked)
            {
                await RememberFixAsync(DateTimeOffset.Now);
            }

            SetApplyStep(0);
            FixReport = T("Les corrections ont été interrompues : {0}. Consultez la page « Historique » pour annuler ce qui a été fait.", Maus.Core.Diagnostics.ErrorText.For(ex).TrimEnd('.')) + NoNewAuditNote();
            end = [FixReport];
        }
        finally
        {
            // Correction interrompue ou bloquée : si le moteur répond encore, l'Historique dit ce que le journal contient vraiment.
            // Audit de vérification sans droits : le moteur s'est arrêté, rien n'est redemandé et le journal reste « pas encore lu ».
            if (!_journalRead && !IsLimitedAudit)
            {
                await TryRefreshJournalAsync();
            }

            RestoreRepairResult();
            IsApplying = false;
            _onlyVerifying = false;
            EndBusyAnswer();
            AnnounceWorkEnd(end);
            ResumeKeptRevert();
        }

        return true;
    }

    /// <summary>
    /// La demande de corrections est partie au moteur et sa réponse n'est pas revenue : une fermeture de MAUS à ce moment-là laisse
    /// peut-être des corrections écrites. Faux dès que le moteur a répondu, ou n'a rien écrit (demande bloquée).
    /// </summary>
    private bool _engineAsked;

    /// <summary>La note de début (<see cref="NoteFixStartAsync"/>) est celle de la demande en cours : ce n'est pas une coupure.</summary>
    private bool _fixStartNoted;

    /// <summary>
    /// La première demande de corrections de cette fenêtre. Une note plus récente est la sienne : elle en dit la fin elle-même. Une séance plus
    /// récente n'est pas celle d'une coupure d'avant.
    /// </summary>
    private DateTimeOffset? _fixesAskedAt;

    private async Task<ApplyResult> ApplyViaEngineAsync(IReadOnlyList<string> ids, ApplyOptions options)
    {
        _engineAsked = true;

        // Une coupure d'avant, que l'Historique n'a pas encore montrée, garde sa note : cette demande peut être refusée.
        var cutBefore = await Task.Run(FixesCutShort);
        _fixStartNoted = true;
        var start = DateTimeOffset.Now;
        _fixesAskedAt ??= start;
        start = cutBefore ?? start;
        await NoteFixStartAsync(start);
        try
        {
            var result = await WriteAsync(() => Engine.ApplyAsync(ids, options, CancellationToken.None));
            _engineAsked = false;
            return result;
        }
        catch (Exception ex) when (ex is Maus.Core.Engine.Broker.EngineDeclinedException or Maus.Core.Engine.Broker.EngineUnavailableException)
        {
            // Refusée ou jamais arrivée au moteur : rien n'a été écrit.
            _engineAsked = false;
            throw;
        }
        finally
        {
            if (!_engineAsked)
            {
                await NoteFixStartAsync(cutBefore);
            }
            else if (_simpleHome is { } home)
            {
                // Moteur arrêté sans répondre : le compte rendu le dit, et la note reste jusqu'à la lecture du journal. Quand le PC s'éteint,
                // Windows peut arrêter le moteur avant la fenêtre : personne n'a alors lu ce compte rendu.
                home.FixesCutAt = start;
            }

            _fixStartNoted = false;
        }
    }

    /// <summary>
    /// Note que des corrections commencent, avant la première écriture (<c>null</c> : leur résultat est connu). Un échec est sans conséquence :
    /// après une coupure, l'accueil n'en dirait rien, et l'Historique montre toujours ce qui a été fait ; une note restée après la fin s'efface à
    /// la fermeture (<see cref="RememberView"/>). L'attente est donc bornée : une question du moteur, laissée sans réponse, peut retenir
    /// l'enregistrement des choix deux minutes, et les corrections ne l'attendent pas.
    /// </summary>
    private async Task NoteFixStartAsync(DateTimeOffset? at)
    {
        FixNotes = SaveAfterAsync(FixNotes);
        await Task.WhenAny(FixNotes, Task.Delay(FixNoteWait));

        async Task SaveAfterAsync(Task before)
        {
            await before;
            try
            {
                await Task.Run(() =>
                {
                    if (PreferencesStore.Load().FixStartedAt != at)
                    {
                        PreferencesStore.Update(p => p with { FixStartedAt = at });
                    }
                });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Maus.Core.Diagnostics.Breadcrumbs.Add("début des corrections non enregistré");
            }
        }
    }

    /// <summary>Ces enregistrements, l'un après l'autre : retardé, celui du début ne passe jamais après celui de la fin.</summary>
    internal Task FixNotes { get; private set; } = Task.CompletedTask;

    /// <summary>Le plus que les corrections attendent leur note ; raccourci pour les essais.</summary>
    internal TimeSpan FixNoteWait { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Corrections confirmées pendant un autre travail : rien n'est envoyé au moteur.</summary>
    private static string OtherWorkText => T("Une autre opération est en cours : attendez sa fin, puis recommencez. Aucune correction n'a été appliquée.");

    /// <summary>
    /// Score de santé avant et après les corrections (« 80 → 86 »). Rien si l'un des deux manque ; un score partiel (module
    /// non vérifié) est dit tel quel, pour ne pas faire croire à un gain qui n'en est pas un.
    /// </summary>
    internal static string? ScoreChange(int before, int after, bool partial)
    {
        if (before < 0 || after < 0)
        {
            return null;
        }

        var text = after > before
            ? T("Score de santé : {0} → {1} (+{2}).", before, after, after - before)
            : after < before
                ? T("Score de santé : {0} → {1} ({2}).", before, after, after - before)
                : T("Score de santé : {0} → {1} (inchangé).", before, after);
        return partial ? text + " " + T("Score partiel : un module n'a pas pu être vérifié.") : text;
    }

    /// <summary>« Réparer les fichiers de Windows » : DISM puis SFC dans une console visible, après confirmation.</summary>
    public ICommand RepairWindowsCommand => _repairWindows ??= new AsyncCommand(async () =>
    {
        var message = T("MAUS va lancer deux outils officiels de Microsoft et afficher leur progression :") + Environment.NewLine
            + T("• DISM répare la copie de référence de Windows en la comparant à Windows Update (connexion Internet conseillée) ;") + Environment.NewLine
            + T("• SFC remplace ensuite les fichiers système abîmés par une copie saine.") + Environment.NewLine + Environment.NewLine
            + T("Vos fichiers, vos applications et vos réglages ne sont pas touchés. Comptez 10 à 30 minutes. Vous pourrez fermer la fenêtre qui montre l'avancement : la réparation continuera. Gardez le PC branché et allumé et ne quittez pas MAUS avant la fin, puis redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »).");
        if (_results.SelectMany(r => r.Findings).Any(f => f.Id == "M02.pending-reboot" && f.Status is FindingStatus.Warning or FindingStatus.Problem))
        {
            message += Environment.NewLine + Environment.NewLine
                + T("Attention : un redémarrage est en attente. Redémarrez d'abord le PC (et non « Arrêter »), sinon la réparation risque d'échouer ou de donner un faux résultat.");
        }

        if (!Confirm(T("Réparer les fichiers de Windows ?"), Maus.Core.Reporting.ConfirmationText.Build(message, undo: T("rien à annuler : DISM et SFC ne font que remettre des fichiers de Windows dans leur état d'origine."), reminder: Maus.Core.Legal.Disclaimer.OperationReminder)))
        {
            return;
        }

        // Pas de mise en veille programmée au milieu de la réparation (demandé et rendu sur le fil de l'interface).
        ToolOutcome outcome;
        Maus.Core.Platform.KeepAwake.Begin();
        try
        {
            outcome = await Views.ToolWindow.RunAsync(
                T("Réparation de Windows"),
                progress => Engine.RunToolAsync(new ToolRequest(ToolKind.Repair), progress, CancellationToken.None),
                hidden => HiddenRepair = hidden);
        }
        finally
        {
            Maus.Core.Platform.KeepAwake.End();
        }

        var ended = outcome.Message ?? T("L'outil n'a pas pu démarrer.");
        _repairResult = ended;
        AddToFixReport(ended);
        ForgetRepairResultOnceShown();
        Announce(Announcer.Join(ended.ReplaceLineEndings("\n").Split('\n')));
        if (outcome.Ran)
        {
            // Dans cet ordre : une annulation finie entre les deux effacerait le rappel d'une réparation pas encore notée.
            var at = DateTimeOffset.Now;
            await KeepRepairAsync(ended, at);
            RememberRestart(at);
        }
    });

    /// <summary>Les réparations gardées sur ce PC, de la plus ancienne à la plus récente ; vide aussi si leur fichier n'a pas pu être relu.</summary>
    private IReadOnlyList<Maus.Core.Follow.RepairRun> _repairs = [];

    /// <summary>La lecture de ce fichier, commencée à l'ouverture hors du fil de la fenêtre.</summary>
    private readonly Task _repairsLoaded;

    private async Task LoadRepairsAsync()
    {
        if (_histories.Repairs is { } store && await Task.Run(store.Load) is { Count: > 0 } kept)
        {
            ShowRepairs(kept);
        }
    }

    /// <summary>
    /// Garde le résultat, que le redémarrage demandé effacerait de l'écran. Une écriture impossible ne gêne pas la réparation : son résultat
    /// reste dans le compte rendu, et ici jusqu'à la fermeture de MAUS.
    /// </summary>
    private async Task KeepRepairAsync(string message, DateTimeOffset at)
    {
        await _repairsLoaded;
        if (Maus.Core.Follow.RepairRunStore.From(message, at, Maus.Core.Reporting.PrivacyFilter.ForCurrentUser()) is not { } run)
        {
            return;
        }

        IReadOnlyList<Maus.Core.Follow.RepairRun> kept = [.. _repairs.Append(run).TakeLast(Maus.Core.Follow.RepairRunStore.MostRuns)];
        if (_histories.Repairs is { } store)
        {
            try
            {
                kept = await Task.Run(() => store.Add(run));
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                Maus.Core.Diagnostics.CrashLog.Write(ex, "réparation de Windows : résultat gardé");
            }
        }

        ShowRepairs(kept);
    }

    private void ShowRepairs(IReadOnlyList<Maus.Core.Follow.RepairRun> runs)
    {
        _repairs = runs;
        OnPropertyChanged(nameof(HasLastRepair));
        OnPropertyChanged(nameof(LastRepairLabel));
        OnPropertyChanged(nameof(RepairsText));
    }

    public bool HasLastRepair => _repairs.Count > 0;

    /// <summary>La date seulement : la réussite ou l'échec se lit dans les messages des outils.</summary>
    public string LastRepairLabel => HasLastRepair ? T("Dernière réparation de Windows : {0:g}", _repairs[^1].At.LocalDateTime) : string.Empty;

    /// <summary>Les messages des outils : la dernière réparation d'abord, puis les précédentes, datées.</summary>
    public string RepairsText => Maus.Core.Reporting.ShownText.WithSignsKept(string.Join(Environment.NewLine + Environment.NewLine, _repairs.Reverse().Select((run, i) =>
        (i == 0 ? string.Empty : T("Réparation du {0:g} :", run.At.LocalDateTime) + Environment.NewLine) + run.Text.ReplaceLineEndings())))!;

    /// <summary>
    /// Résultat d'une réparation de Windows que personne n'a encore pu lire : finie pendant des corrections, une annulation ou leur
    /// question, dont le compte rendu remplace tout le texte affiché, ou pendant qu'une autre page est ouverte. <c>null</c> dès que
    /// Corrections ou Historique l'a montré : le compte rendu suivant n'a pas à le redire.
    /// </summary>
    private string? _repairResult;

    /// <summary>« Appliquer les corrections ? » ou « Annuler ? » est ouverte : « Oui » remplacera le compte rendu qui est derrière.</summary>
    private bool _askingToWrite;

    /// <summary>Les deux pages qui montrent <see cref="FixReport"/>.</summary>
    private bool ShowsFixReport => SelectedTab is TabFixes or TabHistory;

    /// <summary>La question avant des corrections ou une annulation. Répondre non laisse le compte rendu affiché, avec tout ce qu'il dit.</summary>
    private bool ConfirmWriting(string title, string message)
    {
        bool confirmed;
        _askingToWrite = true;
        try
        {
            confirmed = Confirm(title, message);
        }
        finally
        {
            _askingToWrite = false;
        }

        if (!confirmed)
        {
            ForgetRepairResultOnceShown();
        }

        return confirmed;
    }

    /// <summary>Compte rendu affiché, et que rien n'est en train de remplacer : le résultat de la réparation n'est plus à garder.</summary>
    private void ForgetRepairResultOnceShown()
    {
        if (ShowsFixReport && !IsWriting && !_askingToWrite)
        {
            _repairResult = null;
        }
    }

    /// <summary>
    /// Fin d'un compte rendu de corrections ou d'annulation : le résultat de la réparation est remis à la suite, une seule fois. Il reste
    /// gardé si une autre page est affichée.
    /// </summary>
    private void RestoreRepairResult()
    {
        if (_repairResult is { } repair && !FixReport.Contains(repair, StringComparison.Ordinal))
        {
            AddToFixReport(repair);
        }

        if (ShowsFixReport)
        {
            _repairResult = null;
        }
    }

    /// <summary>Fenêtre de suivi de la réparation, fermée par l'utilisateur avant la fin : elle attend, cachée.</summary>
    private Views.ToolWindow? HiddenRepair
    {
        get => _hiddenRepair;
        set
        {
            _hiddenRepair = value;
            OnPropertyChanged(nameof(CanReviewRepair));
        }
    }

    /// <summary>La réparation continue sans sa fenêtre : « Revoir l'avancement » la ramène.</summary>
    public bool CanReviewRepair => HiddenRepair is not null;

    public ICommand ReviewRepairCommand => _reviewRepair ??= new AsyncCommand(() => HiddenRepair?.Reopen());

    private Views.ToolWindow? _hiddenRepair;
    private ICommand? _reviewRepair;
    private ICommand? _repairWindows;
    private ICommand? _updateSoftware;

    /// <summary>Choix des logiciels à mettre à jour ; <c>null</c> si l'utilisateur renonce. Remplaçable pour les tests.</summary>
    public Func<IReadOnlyList<SoftwareUpdate>, IReadOnlyList<SoftwareUpdate>?> PickSoftwareUpdates { get; init; } = updates =>
    {
        var window = new Views.SoftwareUpdatesWindow(updates) { Owner = System.Windows.Application.Current?.MainWindow };
        return window.ShowDialog() == true ? window.Selected : null;
    };

    /// <summary>
    /// Liste des logiciels à mettre à jour, lue par cette fenêtre et jamais par le moteur (0.8.6) : winget n'est jamais lancé avec les
    /// droits administrateur. Remplaçable pour les tests.
    /// </summary>
    public Func<CancellationToken, Task<SoftwareListing>> ListSoftwareUpdates { get; init; } = SoftwareListing.ReadHereAsync;

    /// <summary>
    /// Ouvre la fenêtre de commande où winget met à jour les logiciels choisis, et dit combien lui ont été confiés ; remplaçable pour les tests.
    /// </summary>
    internal Func<IReadOnlyList<SoftwareUpdate>, (ToolOutcome Outcome, int Count)> StartSoftwareUpdates { get; set; } = Maus.Core.Modules.M20Software.SoftwareConsole.Upgrade;

    /// <summary>« Mettre à jour les logiciels » : liste winget (lecture seule), choix de l'utilisateur, puis console visible.</summary>
    public ICommand UpdateSoftwareCommand => _updateSoftware ??= new AsyncCommand(UpdateSoftwareAsync);

    /// <summary>Recherche winget en cours (barre de progression de l'onglet Corrections).</summary>
    public bool IsCheckingSoftware
    {
        get => _isCheckingSoftware;
        private set => SetProperty(ref _isCheckingSoftware, value);
    }

    private bool _isCheckingSoftware;

    private void AddToFixReport(string text) =>
        FixReport = (FixReport.Length > 0 ? FixReport + Environment.NewLine + Environment.NewLine : string.Empty) + text;

    private async Task UpdateSoftwareAsync()
    {
        StatusText = T("Recherche des mises à jour des logiciels (winget), jusqu'à une minute et demie…");
        IReadOnlyList<SoftwareUpdate> updates;
        IsCheckingSoftware = true;
        try
        {
            var listing = await ListSoftwareUpdates(CancellationToken.None);
            if (!listing.WingetFound)
            {
                StatusText = T("winget est absent : réinstallez « Programme d'installation d'application » depuis le Microsoft Store.");
                Announce(Announcer.Join(StatusText));
                return;
            }

            updates = listing.Updates;
        }
        catch (Exception ex) when (ex is DataSourceUnavailableException or MausAccessDeniedException or InvalidOperationException or EngineException)
        {
            StatusText = T("La liste des mises à jour n'a pas pu être lue : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
            Announce(Announcer.Join(StatusText));
            return;
        }
        finally
        {
            IsCheckingSoftware = false;
        }

        if (updates.Count == 0)
        {
            StatusText = T("winget ne propose aucune mise à jour dans sa liste normale.");
            Announce(Announcer.Join(StatusText));
            return;
        }

        // La liste à cocher s'ouvre et se lit d'elle-même : pas d'annonce avant le choix.
        StatusText = Plural(updates.Count, T("{0} logiciel peut être mis à jour."), T("{0} logiciels peuvent être mis à jour."));
        if (PickSoftwareUpdates(updates) is not { Count: > 0 } chosen)
        {
            return;
        }

        var (outcome, count) = await Task.Run(() => StartSoftwareUpdates(chosen));
        var result = outcome.Ran
            ? Plural(count, T("Mise à jour de {0} logiciel lancée dans une fenêtre de commande. Quand elle est terminée, relancez l'audit."), T("Mise à jour de {0} logiciels lancée dans une fenêtre de commande. Quand elle est terminée, relancez l'audit."))
            : outcome.Message ?? T("La fenêtre de commande n'a pas pu s'ouvrir.");
        AddToFixReport(result);
        Announce(Announcer.Join(result));
        if (outcome.Ran)
        {
            _softwareLaunches.Add((DateTimeOffset.Now, count));
        }
    }

    /// <summary>
    /// Mises à jour de logiciels lancées depuis l'ouverture de MAUS : l'heure et le nombre. Le rapport montre celles faites depuis le jour de
    /// l'audit. En mémoire seulement, car winget travaille dans sa propre fenêtre et MAUS ne sait pas ce qu'il a fait, ni s'il a fini :
    /// « Redémarrer le PC » en prévient (<see cref="RestartPcRisk(bool)"/>).
    /// </summary>
    private readonly List<(DateTimeOffset At, int Count)> _softwareLaunches = [];

    /// <summary>Le résultat, aussi ajouté au compte rendu ; <c>null</c> si la personne a renoncé.</summary>
    private async Task<string?> RestartExplorerAsync()
    {
        if (!Confirm(T("Redémarrer l'Explorateur ?"), Maus.Core.Reporting.ConfirmationText.Build(ExplorerRestart.Warning, undo: T("l'Explorateur redémarre de lui-même ; seules les fenêtres de dossiers ouvertes se ferment."), reminder: Maus.Core.Legal.Disclaimer.OperationReminder)))
        {
            return null;
        }

        var restart = NewExplorerRestart();
        var result = await Task.Run(() => restart.RunAsync());
        FixReport = (FixReport.Length > 0 ? FixReport + Environment.NewLine + Environment.NewLine : string.Empty) + result.Message;
        if (result.Succeeded)
        {
            NeedsExplorerRestart = false;
        }

        return result.Message;
    }

    /// <summary>
    /// Le redémarrage de l'Explorateur, fait par la fenêtre elle-même (jamais par le moteur administrateur) : l'Explorateur de la
    /// session est arrêté, Windows le relance avec les droits de l'utilisateur. Remplaçable pour les tests : un test n'arrête jamais
    /// le vrai Explorateur.
    /// </summary>
    internal Func<ExplorerRestart> NewExplorerRestart { get; init; } = () => new ExplorerRestart(new WindowsShellProcesses(new WindowsRegistryReader()));

    /// <summary>« La barre des tâches ne répond plus » (0.8.7.2), dans « Que se passe-t-il ? ».</summary>
    public ICommand RestartStuckExplorerCommand => _restartStuckExplorer ??= new AsyncCommand(RestartStuckExplorerAsync);

    private ICommand? _restartStuckExplorer;

    private string _explorerRestartAnswer = string.Empty;

    /// <summary>Résultat du dernier redémarrage de l'Explorateur demandé depuis l'accueil ; effacé quand on change de page.</summary>
    public string ExplorerRestartAnswer
    {
        get => _explorerRestartAnswer;
        private set
        {
            if (SetProperty(ref _explorerRestartAnswer, value))
            {
                OnPropertyChanged(nameof(HasExplorerRestartAnswer));
            }
        }
    }

    public bool HasExplorerRestartAnswer => ExplorerRestartAnswer.Length > 0;

    /// <summary>Résultats donnés : l'accueil défile jusqu'à la réponse à chacun, même identique au précédent.</summary>
    public int ExplorerRestartAnswers { get; private set; }

    /// <summary>
    /// Même redémarrage qu'après les corrections, avec sa limite dite avant : la barre qui revient ne prouve pas que le souci est
    /// réglé. Le résultat s'affiche à l'accueil, juste sous le bouton (accueil complet) ou sous la liste (accueil simple).
    /// </summary>
    internal async Task RestartStuckExplorerAsync()
    {
        if (!Confirm(T("Redémarrer l'Explorateur ?"), Maus.Core.Reporting.ConfirmationText.Build(ExplorerRestart.Warning, risk: ExplorerRestart.NoProof, undo: T("l'Explorateur redémarre de lui-même ; seules les fenêtres de dossiers ouvertes se ferment."), reminder: Maus.Core.Legal.Disclaimer.OperationReminder)))
        {
            return;
        }

        var restart = NewExplorerRestart();
        var result = await Task.Run(() => restart.RunAsync(ExplorerRestartReason.Unresponsive));
        StatusText = result.Message;
        ExplorerRestartAnswer = result.Message;
        ExplorerRestartAnswers++;
        OnPropertyChanged(nameof(ExplorerRestartAnswers));
        if (result.Succeeded)
        {
            // Des corrections de la barre des tâches attendaient ce redémarrage : il vient d'avoir lieu.
            NeedsExplorerRestart = false;
        }
    }

    /// <summary>
    /// « Redémarrer le PC » (1.0.0) : une seule question, jamais pendant un travail que le redémarrage couperait. Le rappel reste jusqu'au
    /// vrai redémarrage : un programme peut encore le retenir.
    /// </summary>
    /// <returns>Le résultat, aussi ajouté au compte rendu ; <c>null</c> si la personne a renoncé ou si un travail tourne.</returns>
    private async Task<string?> RestartPcAsync()
    {
        if (SaysBusyBeforeRestart())
        {
            return null;
        }

        // Lu maintenant : Windows Update a pu finir un téléchargement depuis le test.
        var updatesWait = await Task.Run(WindowsUpdateWaitsForRestart);
        if (ComponentDispatcher.IsThreadModal)
        {
            // Une autre question s'est ouverte pendant cette lecture (l'annulation gardée) : une seule à la fois.
            return null;
        }

        var what = _keptRevert is null ? PcRestart.Warning
            : PcRestart.Warning + Environment.NewLine + Environment.NewLine + T("Votre dernière demande d'annulation, gardée pour la fin, sera oubliée : elle n'annulera rien.");

        // Regardé de nouveau après la question : un travail a pu commencer pendant qu'elle était ouverte.
        if (!Confirm(T("Redémarrer le PC ?"), Maus.Core.Reporting.ConfirmationText.Build(what, RestartPcRisk(updatesWait), reminder: Maus.Core.Legal.Disclaimer.OperationReminder))
            || SaysBusyBeforeRestart())
        {
            return null;
        }

        // Windows va fermer MAUS : l'annulation gardée ne repart plus, et la question l'a dit.
        ForgetKeptRevert();
        var restart = NewPcRestart();
        var result = await Task.Run(() => restart.RunAsync());
        var answer = ShownText.WithSignsKept(result.Message)!;
        AddToFixReport(answer);
        AnnounceEnd(answer);
        return answer;
    }

    /// <summary>
    /// Ce que la question dit de plus : MAUS a ouvert la fenêtre de commande de winget (pas un refus : elle reste ouverte une fois tout fini),
    /// ou Windows Update attend aussi.
    /// </summary>
    private string RestartPcRisk(bool updatesWait) => string.Join(Environment.NewLine, new[]
    {
        _softwareLaunches.Count == 0 ? null : T("une mise à jour de logiciels lancée par MAUS est peut-être encore en cours dans sa fenêtre de commande. Attendez qu'elle ait fini."),
        updatesWait ? T("Windows Update attend aussi un redémarrage. Pour installer ses mises à jour en même temps, répondez Non, puis choisissez Démarrer > Marche/Arrêt > « Mettre à jour et redémarrer », si Windows le propose.") : null,
    }.Where(text => text is not null));

    /// <summary>
    /// Le redémarrage du PC, demandé à Windows par la fenêtre elle-même (jamais par le moteur administrateur). Remplaçable pour les tests, et
    /// la vraie version refuse tout programme autre que MAUS.exe : un test ne redémarre jamais le PC.
    /// </summary>
    internal Func<PcRestart> NewPcRestart { get; init; } = () => new PcRestart();

    /// <summary>Audit, correction, annulation, mesure ou réparation en cours : la page affichée dit d'attendre, et cela renvoie vrai.</summary>
    private bool SaysBusyBeforeRestart()
    {
        if (!IsBusyForLanguageChange)
        {
            return false;
        }

        var busy = T("Attendez la fin de l'opération en cours pour redémarrer le PC.");
        if (IsSimpleHomeShown)
        {
            SimpleHome.SayDuringStep(busy);
            EndRefusalWhenFreeAsync().Forget("redémarrage du PC refusé : accueil simple");
        }
        else
        {
            SayRestartRefused(busy);
            AnnounceEnd(busy);
        }

        return true;
    }

    /// <summary>
    /// Le redémarrage attendu a eu lieu si Windows tourne depuis moins longtemps qu'au moment des corrections, ou si le PC a démarré après
    /// elles et qu'une autre session s'est ouverte : une horloge remise à l'heure déplace le démarrage calculé, sans ouvrir de session.
    /// Une date à venir (fichier retouché) n'en réclamerait un pour toujours.
    /// </summary>
    /// <param name="opened">Ouverture de la session en cours ; <c>null</c> si elle est inconnue : le démarrage calculé décide seul.</param>
    /// <param name="openedThen">Ouverture de la session au moment des corrections ; <c>null</c> si elle n'a pas été notée : les dates se comparent.</param>
    /// <param name="uptimeThen">Durée de marche de Windows au moment des corrections ; <c>null</c> si elle n'a pas été notée.</param>
    internal static bool IsRestartStillDue(DateTimeOffset? since, DateTimeOffset lastBoot, DateTimeOffset? opened = null, DateTimeOffset? openedThen = null, long uptime = long.MaxValue, long? uptimeThen = null)
    {
        if (since is not { } date || !StoredValues.IsPastDate(date) || uptime < uptimeThen)
        {
            return false;
        }

        var sameSession = opened is { } session && (openedThen is { } then ? session == then : session < date);
        return date > lastBoot || sameSession;
    }

    /// <summary>Le démarrage calculé de Windows, qui se déplace avec l'horloge du PC.</summary>
    private static DateTimeOffset LastBoot => SessionUser.LastBoot();

    private DateTimeOffset? SessionOpened => _sessionOpening.IsCompletedSuccessfully ? _sessionOpening.Result : null;

    /// <summary>L'ouverture de la session Windows en cours : lue une fois, hors du fil de la fenêtre.</summary>
    private readonly Task<DateTimeOffset?> _sessionOpening;

    /// <summary>
    /// Le rappel du compte rendu se perd à la fermeture de MAUS, et un audit peut dire « Confirmé » avant que l'effet soit là. « Arrêter » puis
    /// rallumer ne compte pas : avec le démarrage rapide, réglage habituel de Windows, ce n'est pas un vrai redémarrage.
    /// </summary>
    public bool HasRestartPending =>
        IsRestartStillDue(_restartPendingSince, LastBoot, SessionOpened, _restartPendingSession, Environment.TickCount64, _restartPendingUptime);

    public string RestartPendingNote => _restartPendingSince is { } since
        ? ShownText.For(T("Redémarrage à faire : les corrections, annulations ou réparations du {0} ne prennent tout leur effet qu'après un redémarrage du PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »). Jusque-là, ce que MAUS constate peut ne pas correspondre à l'effet réel.", since.ToLocalTime().ToString("d", Culture)))!
        : string.Empty;

    private DateTimeOffset? _restartPendingSince = AppearanceManager.Current.RestartPendingSince;
    private DateTimeOffset? _restartPendingSession = AppearanceManager.Current.RestartPendingSession;
    private long? _restartPendingUptime = AppearanceManager.Current.RestartPendingUptime;

    private void RememberRestart(DateTimeOffset? since)
    {
        DateTimeOffset? opened = since is null ? null : SessionOpened;
        long? uptime = since is null ? null : Environment.TickCount64;
        UserPreferences Noted(UserPreferences p) => p with { RestartPendingSince = since, RestartPendingSession = opened, RestartPendingUptime = uptime };
        (_restartPendingSince, _restartPendingSession, _restartPendingUptime) = (since, opened, uptime);
        AppearanceManager.Apply(Noted(AppearanceManager.Current));
        OnPropertyChanged(nameof(HasRestartPending));
        OnPropertyChanged(nameof(RestartPendingNote));
        Task.Run(() =>
        {
            try
            {
                PreferencesStore.Update(Noted);
            }
            catch (Exception ex) when (ex is Maus.Core.Fixes.JournalUnsafeException or System.IO.IOException or UnauthorizedAccessException or Maus.Core.Engine.Broker.EngineException)
            {
                // Le rappel vaut pour cette ouverture de MAUS.
            }
        }).Forget("rappel de redémarrage : enregistrement");
    }

    /// <summary>
    /// Après une annulation : le rappel s'efface si le journal, relu en entier, ne contient plus rien qui attende un redémarrage.
    /// Journal non relu, ou en partie seulement, ou annulation qui demande elle-même un redémarrage : le rappel reste. De même si une seule
    /// des deux dates possibles du dernier redémarrage laisse une correction en attente, ou si une réparation de Windows, que le journal ne
    /// connaît pas, a fini depuis la plus ancienne des deux.
    /// </summary>
    private void ForgetRestartIfUndone(IReadOnlyList<RevertOutcome> undone)
    {
        var restarted = SessionUser.LastRestart(SessionOpened, LastBoot);
        if (undone.Count > 0 && RevertNeeds.Of(undone, LastBoot).Effect != ChangeEffect.Restart
            && _restartPendingSince is not null && _journalRead && _journalListing is { Unreadable: 0, Untrusted: 0 }
            && !_repairs.Any(r => r.At > restarted)
            && !RevertNeeds.RestartStillDue(Sessions.Select(s => s.Session), LastBoot)
            && !RevertNeeds.RestartStillDue(Sessions.Select(s => s.Session), restarted))
        {
            RememberRestart(null);
        }
    }

    /// <summary>À l'ouverture : le PC a redémarré depuis, plus rien à rappeler. Pas avant de connaître l'heure de la session.</summary>
    private async Task ForgetRestartIfDoneAsync()
    {
        await _sessionOpening;
        OnPropertyChanged(nameof(HasRestartPending));
        if (_restartPendingSince is not null && !HasRestartPending)
        {
            RememberRestart(null);
        }
    }

    internal static string VerificationFailedText => T("L'audit de vérification a échoué : l'effet des corrections n'a pas pu être relu. Elles restent dans le journal (page « Historique ») et peuvent être annulées, sauf mention contraire. Relancez l'audit pour voir leur effet.");

    /// <summary>Ce qu'il reste à faire pour que les corrections prennent effet ; <c>null</c> si l'effet est immédiat.</summary>
    internal static string? EffectText(ChangeEffect effect) => effect switch
    {
        ChangeEffect.Restart => ShownText.For(T("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour que toutes les corrections prennent effet.")),
        ChangeEffect.SignOut => T("Fermez puis rouvrez votre session pour que toutes les corrections prennent effet."),
        ChangeEffect.ExplorerRestart => T("Certaines corrections seront visibles après redémarrage de l'Explorateur (bouton ci-dessous)."),
        _ => null,
    };

    /// <summary>La fin des corrections pour le lecteur d'écran : les nombres et ce qu'il reste à faire, jamais une ligne par correction.</summary>
    /// <param name="leftOut">Corrections que le moteur ne proposait plus, ajoutées à la fin de <paramref name="result"/>.</param>
    private static string?[] EndOf(ApplyResult result, IReadOnlyList<VerifiedOutcome> verified, int leftOut, bool verificationFailed)
    {
        var alreadyDone = result.Changes.SkipLast(leftOut).Count(c => c is { Status: ChangeStatus.Skipped, NotAllowed: false });
        var failed = verified.Count(NotDone);
        var noEffect = verified.Count(v => v.Check == EffectCheck.NoEffect);
        return
        [
            AppliedText(result.AppliedCount),
            failed > 0 ? Plural(failed, T("{0} correction n'a pas pu être faite."), T("{0} corrections n'ont pas pu être faites.")) : null,
            leftOut > 0 ? SimpleHomeViewModel.LeftOutText(leftOut) : null,
            alreadyDone > 0 ? Plural(alreadyDone, T("{0} correction n'avait plus rien à modifier."), T("{0} corrections n'avaient plus rien à modifier.")) : null,
            verificationFailed ? VerificationFailedText : null,
            noEffect > 0 ? NoEffectText(noEffect) : null,
            EffectText(result.RequiredEffect),
        ];
    }

    private static string AppliedText(int count) => Plural(count, T("{0} correction appliquée."), T("{0} corrections appliquées."));

    internal static string NoEffectText(int count) =>
        Plural(count, T("Attention : {0} correction écrite mais sans effet d'après le nouvel audit (détails ci-dessous)."), T("Attention : {0} corrections écrites mais sans effet d'après le nouvel audit (détails ci-dessous)."));

    /// <param name="verificationFailed">L'audit de vérification a échoué : l'effet des corrections n'a pas pu être relu.</param>
    private static string Describe(ApplyResult result, IReadOnlyList<VerifiedOutcome> verified, bool verificationFailed = false)
    {
        var text = new StringBuilder();
        if (result.RestorePoint is { } point)
        {
            text.AppendLine(point.Message);
        }

        if (result.Blocked)
        {
            text.AppendLine(result.BlockedReason);
            foreach (var outcome in result.Changes)
            {
                text.Append(CultureInfo.InvariantCulture, $"• [{Labels.Of(outcome.Status)}] ").AppendLine(T("{0} : {1}", outcome.Title, outcome.Message));
            }

            return text.ToString().TrimEnd();
        }

        var byId = verified.ToDictionary(v => v.Outcome.ChangeId, StringComparer.Ordinal);
        var noEffect = verified.Count(v => v.Check == EffectCheck.NoEffect);
        text.AppendLine(AppliedText(result.AppliedCount));
        if (verificationFailed)
        {
            text.AppendLine(VerificationFailedText);
        }

        if (noEffect > 0)
        {
            text.AppendLine(NoEffectText(noEffect));
        }

        foreach (var outcome in result.Changes)
        {
            var (label, detail) = byId.TryGetValue(outcome.ChangeId, out var check) && outcome.Status == ChangeStatus.Applied
                ? (check.Check switch
                {
                    EffectCheck.Confirmed => T("Confirmé"),
                    EffectCheck.PendingRestart => T("En attente"),
                    EffectCheck.NoEffect => T("SANS EFFET"),
                    EffectCheck.NotChecked => T("Non vérifié"),
                    _ => T("Appliqué"),
                }, check.Message)
                : (Labels.Of(outcome.Status), outcome.Message);
            text.Append(CultureInfo.InvariantCulture, $"• [{label}] ").AppendLine(T("{0} : {1}", outcome.Title, detail));
        }

        if (EffectText(result.RequiredEffect) is { } toDo)
        {
            text.AppendLine(toDo);
        }

        text.AppendLine(T("Le bouton « Enregistrer le rapport » garde une trace avant/après de cette séance."));
        return text.ToString().TrimEnd();
    }

    /// <summary>Dernière séance appliquée pendant cette ouverture de MAUS, pour le rapport avant/après.</summary>
    /// <param name="LeftOut">Corrections choisies que le moteur ne proposait plus au moment d'appliquer.</param>
    /// <param name="Audited">Le nouvel audit a pu relire l'effet des corrections.</param>
    /// <param name="Effect">Ce que les corrections faites demandent encore (redémarrage, par exemple).</param>
    private sealed record AppliedSession(AuditReport Before, JournalSession? Session, IReadOnlyList<VerifiedOutcome> Verified, int LeftOut, bool Audited, ChangeEffect Effect)
    {
        /// <summary>Corrections écrites, mais sans effet d'après le nouvel audit.</summary>
        public int NoEffect => Verified.Count(v => v.Check == EffectCheck.NoEffect);
    }
}

/// <summary>Bouton de profil en un clic.</summary>
public sealed class ProfileViewModel(FixProfile profile, Action apply)
{
    public override string ToString() => Name;

    public string Name => profile.Name;

    public string Description => profile.Description;

    public ICommand Command { get; } = new AsyncCommand(() =>
    {
        apply();
    });
}
