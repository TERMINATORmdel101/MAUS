using Maus.Core.Fixes;
using Maus.Core.Reporting;

namespace Maus.Core.Follow;

/// <summary>Ce que le dernier audit dit d'une correction encore appliquée d'après le journal.</summary>
public enum FixHoldState
{
    /// <summary>Le dernier audit la voit en place.</summary>
    InPlace,

    /// <summary>Le dernier audit ne la voit plus en place : on ne sait pas qui l'a remise (ou si elle a pris), on ne désigne personne.</summary>
    NotInPlace,

    /// <summary>Le dernier audit ne permet pas de le dire : jamais présenté comme sain.</summary>
    NotChecked,
}

/// <summary>Pourquoi une correction n'a pas pu être contrôlée.</summary>
public enum NotCheckedReason
{
    None,

    /// <summary>Aucun audit gardé sur ce PC.</summary>
    NoAudit,

    /// <summary>Corrigée après le dernier audit gardé : l'audit de vérification a échoué ou n'a pas eu lieu.</summary>
    AppliedSinceAudit,

    /// <summary>Le module n'était pas dans le dernier audit (non choisi, ou en erreur).</summary>
    ModuleNotRead,

    /// <summary>Le dernier audit a vu ce réglage comme indéterminé.</summary>
    ValueNotRead,

    /// <summary>Le résumé gardé ne dit rien de cette correction, et il n'y a pas de plan depuis l'ouverture : il faut un nouvel audit.</summary>
    NeedsNewAudit,

    /// <summary>Le constat dont elle dépend est marqué « voulu » : MAUS ne propose plus ses corrections, un nouvel audit n'y change rien.</summary>
    MarkedWanted,

    /// <summary>Le dernier audit ne la propose pas, et son constat ne dit rien de la valeur qu'elle a écrite : un nouvel audit n'y change rien.</summary>
    NotSaidByAudit,

    /// <summary>Le réglage est dans le profil d'un autre compte : l'audit de ce compte-ci ne le lit pas.</summary>
    OtherAccount,

    /// <summary>Le dernier audit a été fait avec un autre compte administrateur : il n'a pas lu le profil de ce compte-ci.</summary>
    AuditOfOtherAccount,
}

/// <summary>Une correction encore appliquée, et ce que le dernier audit en dit.</summary>
/// <param name="EffectNote">Note gardée au moment de la correction (« au prochain redémarrage », « sans effet sur votre édition »).</param>
public sealed record FixHold(string ChangeId, string Title, DateTimeOffset AppliedOn, FixHoldState State, NotCheckedReason Reason = NotCheckedReason.None, string? EffectNote = null);

/// <summary>Les corrections encore appliquées, avec la date et la version de Windows du dernier contrôle.</summary>
public sealed record FixHoldReport(IReadOnlyList<FixHold> Fixes, DateTimeOffset? CheckedAt, string? AuditBuild, string? CurrentBuild)
{
    /// <summary>Les deux versions sont connues : sinon, aucune comparaison n'est possible, et rien n'est affirmé.</summary>
    public bool KnowsBothBuilds => !string.IsNullOrWhiteSpace(AuditBuild) && !string.IsNullOrWhiteSpace(CurrentBuild);

    public bool BuildChanged => KnowsBothBuilds && !string.Equals(AuditBuild, CurrentBuild, StringComparison.Ordinal);

    public int Count(FixHoldState state) => Fixes.Count(f => f.State == state);
}

/// <summary>
/// « Windows a-t-il défait mes réglages ? » : compare le journal au dernier audit gardé, sans rien relire dans Windows et sans
/// rien relancer. Seul l'état se déduit ici : qui a remis la valeur (Windows, un programme, l'utilisateur), personne ne le sait.
/// </summary>
public static class WindowsUndid
{
    /// <summary>
    /// Constats qui donnent plusieurs corrections, dont une porte leur identifiant : sans plan, un écart ne dit pas laquelle est en cause.
    /// </summary>
    internal static readonly IReadOnlySet<string> SharedFindings = new HashSet<string>(StringComparer.Ordinal) { "M01.winlogon" };

    /// <summary>Stratégie d'enregistrement des jeux : posée sans l'app Xbox, retirée dans les autres profils de jeu.</summary>
    private const string RecordingPolicyId = "M07.gamedvr-policy";

    /// <summary>Le dernier audit lancé à la main : comme ailleurs, l'audit de la semaine ne sert pas de base de comparaison.</summary>
    public static AuditSnapshot? LastAudit(IEnumerable<AuditSnapshot> kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        return kept.Where(s => !s.Weekly).MaxBy(s => s.At);
    }

    /// <param name="sessions">Séances du journal.</param>
    /// <param name="lastAudit">Dernier audit gardé, ou <c>null</c>.</param>
    /// <param name="plan">Corrections que le plan de cet audit propose ; <c>null</c> si aucun plan n'est connu pour lui (audit d'une ouverture précédente).</param>
    /// <param name="accountSid">Compte de cette session Windows : le journal est commun à tout le PC.</param>
    /// <param name="currentBuild">Version actuelle de Windows, ou <c>null</c> si elle n'a pas pu être lue.</param>
    public static FixHoldReport Compare(IReadOnlyList<JournalSession> sessions, AuditSnapshot? lastAudit, IReadOnlyList<PlannedChange>? plan, string? accountSid, string? currentBuild)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        var fixes = StillApplied(sessions, accountSid)

            // Annulée par la personne dans une autre séance : ce n'est plus une correction « que vous n'avez pas annulée ».
            .Where(w => w.UndoneAt is null)
            .GroupBy(w => w.Fix, StringComparer.Ordinal)
            .Select(g => Judge([.. g], lastAudit, plan, accountSid))
            .OrderBy(f => f.State switch { FixHoldState.NotInPlace => 0, FixHoldState.NotChecked => 1, _ => 2 })
            .ThenBy(f => f.Title, StringComparer.CurrentCulture)
            .ToList();
        return new(fixes, lastAudit?.At, lastAudit?.Build, currentBuild);
    }

    /// <summary>
    /// La même réponse, par séance et par correction, pour l'Historique. S'y ajoutent les corrections que la personne a annulées depuis une
    /// autre séance : elles ne sont plus en place, sauf si un audit fait après cette annulation dit autre chose. Les réglages du profil d'un
    /// autre compte n'y sont pas.
    /// </summary>
    public static IReadOnlyDictionary<(string SessionId, string ChangeId), FixHoldState> BySession(IReadOnlyList<JournalSession> sessions, AuditSnapshot? lastAudit, IReadOnlyList<PlannedChange>? plan, string? accountSid)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        var states = new Dictionary<(string SessionId, string ChangeId), FixHoldState>();
        foreach (var fix in StillApplied(sessions, accountSid).Where(w => !w.Session.IsInAnotherProfile(w.Entry, accountSid)).GroupBy(w => w.Fix, StringComparer.Ordinal))
        {
            var kept = fix.Where(w => w.UndoneAt is null).ToList();
            var state = kept.Count > 0 ? Judge(kept, lastAudit, plan, accountSid).State
                : lastAudit is null || fix.Max(w => w.UndoneAt) > lastAudit.At ? FixHoldState.NotInPlace
                : Judge([.. fix], lastAudit, plan, accountSid).State;
            var latest = (kept.Count > 0 ? kept : [.. fix]).MaxBy(w => w.AppliedOn)!;
            foreach (var written in fix)
            {
                // Posée un jour, retirée un autre sous le même identifiant (stratégie d'enregistrement des jeux) : l'une est en place quand l'autre
                // ne l'est plus. Annulée par la personne dans une autre séance, elle ne redevient pas « en place » par ce seul calcul.
                var opposite = written.Entry.ChangeId == RecordingPolicyId && written.Entry.After is null != latest.Entry.After is null;
                states[(written.Session.Id, written.Entry.ChangeId)] = !opposite || state == FixHoldState.NotChecked ? state
                    : state == FixHoldState.InPlace || written.UndoneAt is not null ? FixHoldState.NotInPlace : FixHoldState.InPlace;
            }
        }

        return states;
    }

    /// <summary>
    /// Vrai si cette correction proposée récrirait la valeur que cette ligne du journal note encore en place : la valeur n'y est donc plus.
    /// L'identifiant ne suffit pas (deux tâches planifiées au nom très proche ont pu se le passer) et n'est pas exigé : sous un autre
    /// identifiant, le même réglage remis à la même valeur est la même correction. La stratégie d'enregistrement des jeux se pose ou se retire
    /// sous un seul identifiant, selon le profil de jeu : proposer l'inverse n'est pas la refaire.
    /// </summary>
    public static bool WouldRewrite(PlannedChange change, JournalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(entry);
        var sameId = string.Equals(change.Id, entry.ChangeId, StringComparison.Ordinal);
        var anyValue = sameId && change.Id != RecordingPolicyId;
        return (sameId || string.Equals(change.ModuleId, entry.ModuleId, StringComparison.Ordinal))
            && change.Writes.Any(w => w.Key.Identity == entry.Key.Identity && (anyValue || SettingValue.AreEquivalent(w.Value, entry.After)));
    }

    /// <summary>Chaque valeur que le journal note encore en place, avec la date à laquelle la personne l'a annulée depuis une autre séance.</summary>
    private static IEnumerable<Written> StillApplied(IReadOnlyList<JournalSession> sessions, string? accountSid) => sessions
        .SelectMany(s => s.Entries.Where(e => e.State == EntryState.Applied).GroupBy(e => e.ChangeId, StringComparer.Ordinal)
            .SelectMany(g =>
            {
                var undoneAt = s.UndoneElsewhereAt(sessions, g.Key, accountSid);
                return g.Select(e => new Written(s, e, undoneAt));
            }));

    private static FixHold Judge(List<Written> written, AuditSnapshot? lastAudit, IReadOnlyList<PlannedChange>? plan, string? accountSid)
    {
        // Faite par ce compte et par un autre : seule la sienne se lit ici.
        var own = written.Where(w => !w.Session.IsInAnotherProfile(w.Entry, accountSid)).ToList();
        var kept = own.Count > 0 ? own : written;
        var latest = kept.MaxBy(w => w.AppliedOn)!;
        var last = kept.Where(w => ReferenceEquals(w.Session, latest.Session)).ToList();
        var note = last.Select(w => w.Entry.EffectNote).FirstOrDefault(n => n is not null);
        var (state, reason) = own.Count == 0
            ? (FixHoldState.NotChecked, NotCheckedReason.OtherAccount)
            : StateOf(latest, last, lastAudit, plan);
        var title = Localization.KeptTitles.InTodaysLanguage(latest.Entry, latest.Session);
        return new(latest.Entry.ChangeId, title, latest.AppliedOn, state, reason, note);
    }

    /// <param name="last">Valeurs écrites par cette correction dans la dernière séance qui l'a faite.</param>
    private static (FixHoldState State, NotCheckedReason Reason) StateOf(Written latest, List<Written> last, AuditSnapshot? lastAudit, IReadOnlyList<PlannedChange>? plan)
    {
        if (lastAudit is null)
        {
            return (FixHoldState.NotChecked, NotCheckedReason.NoAudit);
        }

        if (latest.AppliedOn > lastAudit.At)
        {
            return (FixHoldState.NotChecked, NotCheckedReason.AppliedSinceAudit);
        }

        // Un réglage du profil se juge d'après le profil de ce compte, jamais d'après celui de l'administrateur qui a validé.
        if (lastAudit.OtherAccount && latest.Entry.Key.IsUserScoped)
        {
            return (FixHoldState.NotChecked, NotCheckedReason.AuditOfOtherAccount);
        }

        var id = latest.Entry.ChangeId;
        var values = last.Select(w => w.Entry.Key.Identity).ToHashSet(StringComparer.Ordinal);
        if (plan?.Any(c => last.Any(w => WouldRewrite(c, w.Entry))) == true)
        {
            return (FixHoldState.NotInPlace, NotCheckedReason.None);
        }

        // Module absent de cet audit : rien n'y a été lu, ce n'est pas « en place ».
        if (!lastAudit.Findings.Any(f => string.Equals(f.ModuleId, latest.Entry.ModuleId, StringComparison.Ordinal)))
        {
            return (FixHoldState.NotChecked, NotCheckedReason.ModuleNotRead);
        }

        // Une correction porte le plus souvent l'identifiant de son constat (voir FixVerification).
        if (lastAudit.Findings.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.Ordinal)) is { } finding)
        {
            return finding.Status switch
            {
                FindingStatus.Unknown => (FixHoldState.NotChecked, NotCheckedReason.ValueNotRead),

                // Conforme tant que l'enregistrement n'est pas interdit, et seulement là : dans tous les profils de jeu, ce constat dit si la valeur est celle de MAUS.
                _ when id == RecordingPolicyId => (latest.Entry.After is not null == (finding.Status != FindingStatus.Ok) ? FixHoldState.InPlace : FixHoldState.NotInPlace, NotCheckedReason.None),

                // Simple information seulement quand la valeur n'est plus celle de MAUS (sinon le constat est conforme).
                FindingStatus.Info when id == "M06.visualfx-mode" => (FixHoldState.NotInPlace, NotCheckedReason.None),

                // Réglage laissé au choix : simple information, mais seulement quand la valeur n'est plus celle de MAUS.
                FindingStatus.Info when finding.IsChoice => StillDeviating(id, values, plan),

                // Fonction abandonnée par Microsoft : l'audit ne juge plus ces stratégies sur les nouvelles versions de Windows.
                FindingStatus.Info when id == "M04.activity-history" && IsActivityHistoryDiscontinued(lastAudit.Build) => (FixHoldState.NotChecked, NotCheckedReason.ValueNotRead),

                // Autre profil de jeu que celui de la correction : l'audit ne juge plus ces deux réglages, simple information quelle que soit leur valeur.
                FindingStatus.Info when id is "M07.captures" or "M07.controller-button" => NotSaid(latest, finding),
                FindingStatus.Ok or FindingStatus.Info => (FixHoldState.InPlace, NotCheckedReason.None),

                // Toujours en écart, mais le plan n'a rien à écrire pour ce constat : la valeur de la correction n'en est peut-être pas la raison.
                _ when plan is not null && !plan.Any(c => string.Equals(c.FindingId ?? c.Id, id, StringComparison.Ordinal)) => NotSaid(latest, finding),
                _ => StillDeviating(id, values, plan),
            };
        }

        // Constat commun à plusieurs corrections : non lu, marqué « voulu » ou sans ses corrections, le plan ne propose rien, et ce silence ne prouve rien.
        if (ParentOf(id, lastAudit.Findings) is { } parent && (parent.Status == FindingStatus.Unknown || parent.Acknowledged || LacksItsFixes(parent, plan)))
        {
            return (FixHoldState.NotChecked, parent.Status == FindingStatus.Unknown ? NotCheckedReason.ValueNotRead
                : parent.Acknowledged ? NotCheckedReason.MarkedWanted
                : NotCheckedReason.NeedsNewAudit);
        }

        // Sans constat du même nom, seul le plan répond : module lu, et correction non proposée de nouveau.
        return plan is null
            ? (FixHoldState.NotChecked, NotCheckedReason.NeedsNewAudit)
            : (FixHoldState.InPlace, NotCheckedReason.None);
    }

    /// <summary>L'audit ne dit rien de cette valeur. Annulée par la personne depuis une autre séance, la correction n'est alors plus en place.</summary>
    private static (FixHoldState State, NotCheckedReason Reason) NotSaid(Written latest, SnapshotFinding finding) =>
        latest.UndoneAt is not null ? (FixHoldState.NotInPlace, NotCheckedReason.None)
            : (FixHoldState.NotChecked, finding.Acknowledged ? NotCheckedReason.MarkedWanted : NotCheckedReason.NotSaidByAudit);

    /// <summary>
    /// Le constat qui a donné cette correction, quand elle ne porte pas son nom : le sien commence par celui du constat, suivi d'un point
    /// (« M01.wu-services.BITS »), sauf pour une tâche planifiée. Le nom suffit, pour les séances déjà enregistrées aussi.
    /// </summary>
    internal static SnapshotFinding? ParentOf(string changeId, IEnumerable<SnapshotFinding> findings) =>
        changeId.StartsWith("M12.logon-task-", StringComparison.Ordinal)
            ? findings.FirstOrDefault(f => f.Id == WhatChanged.TasksFindingId)
            : findings.Where(f => changeId.StartsWith(f.Id + ".", StringComparison.Ordinal)).MaxBy(f => f.Id.Length);

    /// <summary>
    /// Ce constat signale quelque chose, et le plan connu n'a aucune correction pour lui : elles n'ont peut-être pas pu être préparées. Des tâches
    /// trouvées (simple information) en donnent toujours une chacune. Un autre constat en écart peut n'avoir rien que MAUS sache corriger : une
    /// autre correction du même module montre alors que ce module a bien été préparé.
    /// </summary>
    private static bool LacksItsFixes(SnapshotFinding parent, IReadOnlyList<PlannedChange>? plan) =>
        plan is not null && !plan.Any(c => string.Equals(c.FindingId, parent.Id, StringComparison.Ordinal))
            && (parent.Id == WhatChanged.TasksFindingId
                ? parent.Status != FindingStatus.Ok
                : parent.Status is not (FindingStatus.Ok or FindingStatus.Info) && !plan.Any(c => string.Equals(c.ModuleId, parent.ModuleId, StringComparison.Ordinal)));

    private static bool IsActivityHistoryDiscontinued(string? fullBuild) =>
        int.TryParse(fullBuild?.Split('.')[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var build)
        && build >= Modules.M04Privacy.PrivacyRegistryChecks.ActivityHistoryDiscontinuedBuild;

    /// <summary>
    /// Le constat est toujours en écart, mais une autre correction peut en être la raison : le plan dit laquelle. Une valeur de celle-ci qu'il
    /// faut récrire n'est plus en place, même si le plan la range aujourd'hui dans une autre correction.
    /// </summary>
    private static (FixHoldState State, NotCheckedReason Reason) StillDeviating(string id, HashSet<string> values, IReadOnlyList<PlannedChange>? plan)
    {
        if (plan is null)
        {
            return SharedFindings.Contains(id) ? (FixHoldState.NotChecked, NotCheckedReason.NeedsNewAudit) : (FixHoldState.NotInPlace, NotCheckedReason.None);
        }

        var others = plan.Where(c => string.Equals(c.FindingId, id, StringComparison.Ordinal)).ToList();
        return others.Count > 0 && !others.SelectMany(c => c.Writes).Any(w => values.Contains(w.Key.Identity))
            ? (FixHoldState.InPlace, NotCheckedReason.None)
            : (FixHoldState.NotInPlace, NotCheckedReason.None);
    }

    private sealed record Written(JournalSession Session, JournalEntry Entry, DateTimeOffset? UndoneAt)
    {
        /// <summary>
        /// Ce qui réunit les séances d'une même correction : son identifiant ; pour une tâche planifiée, la tâche elle-même, car l'identifiant
        /// peut passer à une autre au nom très proche.
        /// </summary>
        public string Fix => Entry.Key.Kind == SettingKind.ScheduledTask ? Entry.Key.Identity : Entry.ChangeId;

        public DateTimeOffset AppliedOn => Entry.AppliedAt ?? Session.CreatedAt;
    }
}
