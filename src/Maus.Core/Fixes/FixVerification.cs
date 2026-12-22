using static Maus.Core.Localization.Texts;

namespace Maus.Core.Fixes;

/// <summary>Effet réel d'une correction, vu par un nouvel audit (l'écriture relue ne suffit pas : une stratégie peut être ignorée).</summary>
public enum EffectCheck
{
    /// <summary>Le constat n'a pas pu être relu (module en erreur, constat absent), ou il ne dit rien de l'effet (<see cref="PlannedChange.UnreadableEffect"/>).</summary>
    NotChecked,

    /// <summary>Le nouvel audit confirme la correction.</summary>
    Confirmed,

    /// <summary>La correction attend un redémarrage, une déconnexion ou le redémarrage de l'Explorateur.</summary>
    PendingRestart,

    /// <summary>La valeur est écrite, mais Windows n'en tient pas compte (stratégie ignorée sur Famille, réglage remplacé…).</summary>
    NoEffect,
}

public sealed record VerifiedOutcome(ChangeOutcome Outcome, EffectCheck Check, string Message);

/// <summary>Étape Verify, second niveau : comparer chaque correction appliquée au constat du nouvel audit.</summary>
public static class FixVerification
{
    /// <summary>
    /// Le nouvel audit a échoué : il n'y a rien à comparer. Chaque correction appliquée reste « non vérifiée » ; la comparer
    /// aux résultats d'avant les corrections la ferait passer à tort pour « sans effet », et le journal le garderait.
    /// </summary>
    public static IReadOnlyList<VerifiedOutcome> AuditFailed(ApplyResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Changes.Select(outcome => outcome.Status == ChangeStatus.Applied
                ? new VerifiedOutcome(outcome, EffectCheck.NotChecked, T("Appliqué ; l'audit de vérification a échoué, l'effet n'a pas pu être relu."))
                : new VerifiedOutcome(outcome, EffectCheck.NotChecked, outcome.Message))
            .ToList();
    }

    public static IReadOnlyList<VerifiedOutcome> CompareWithAudit(
        IReadOnlyList<PlannedChange> changes,
        ApplyResult result,
        IReadOnlyList<ModuleResult> after,
        Platform.WindowsInfo windows)
    {
        ArgumentNullException.ThrowIfNull(result);

        var findings = after.Where(r => r.Error is null).SelectMany(r => r.Findings).GroupBy(f => f.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var byId = changes.GroupBy(c => c.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        return result.Changes.Select(outcome =>
        {
            if (outcome.Status != ChangeStatus.Applied || !byId.TryGetValue(outcome.ChangeId, out var change))
            {
                return new VerifiedOutcome(outcome, EffectCheck.NotChecked, outcome.Message);
            }

            if (!findings.TryGetValue(change.FindingId ?? change.Id, out var finding))
            {
                return new VerifiedOutcome(outcome, EffectCheck.NotChecked, T("Appliqué ; l'effet n'a pas pu être relu par le nouvel audit."));
            }

            if (finding.Status == FindingStatus.Unknown)
            {
                // Constat gris, par exemple parce qu'il dépend aussi du profil d'un autre compte. La valeur, commune à tout le PC, a été relue
                // après l'écriture, et son effet attend de toute façon une ouverture de session ou un redémarrage : c'est ce qui est dit.
                if (!change.IsUserScoped && change.Effect is ChangeEffect.SignOut or ChangeEffect.Restart)
                {
                    return new VerifiedOutcome(outcome, EffectCheck.PendingRestart, T("Appliqué : {0}.", Reporting.Labels.Of(change.Effect)));
                }

                return new VerifiedOutcome(outcome, EffectCheck.NotChecked, T("Appliqué ; l'effet n'a pas pu être relu par le nouvel audit."));
            }

            // Marqué « voulu » pendant les corrections, le constat n'est plus qu'une information : c'est l'état qu'il avait avant la marque
            // qui dit si la correction a tenu.
            // Un réglage laissé au choix et le mode des effets visuels restent une information même quand la valeur n'a pas tenu, et sont
            // conformes sinon (voir aussi WindowsUndid) : pour eux, une information n'est pas une confirmation.
            var settled = finding.Status == FindingStatus.Ok
                || (finding.Status == FindingStatus.Info && finding.AcknowledgedFrom is null && !finding.IsChoice && finding.Id != "M06.visualfx-mode");

            // Le constat ne fait que relire la valeur écrite : il ne confirme pas l'effet, quelle que soit l'édition de Windows.
            if (change.UnreadableEffect is { } unreadable && settled)
            {
                return new VerifiedOutcome(outcome, EffectCheck.NotChecked, unreadable);
            }

            var policy = change.Writes.Any(w => (w.Key.Path ?? string.Empty).Contains(@"\Policies\", StringComparison.OrdinalIgnoreCase));

            // Sur Famille, une stratégie posée devient une simple information (son effet n'est pas garanti, l'état réel n'est pas lu) :
            // ce n'est pas une confirmation.
            if (settled && finding.Status == FindingStatus.Info && windows.IsHomeEdition && policy)
            {
                return new VerifiedOutcome(outcome, EffectCheck.NotChecked, T("Écrit ; sur Windows Famille, l'effet de cette stratégie n'est pas garanti et MAUS ne peut pas le relire. Vous pouvez l'annuler depuis l'Historique."));
            }

            if (settled)
            {
                return new VerifiedOutcome(outcome, EffectCheck.Confirmed, T("Appliqué et confirmé par le nouvel audit."));
            }

            if (change.Effect != ChangeEffect.Immediate)
            {
                return new VerifiedOutcome(outcome, EffectCheck.PendingRestart, T("Appliqué : {0}.", Reporting.Labels.Of(change.Effect)));
            }

            // Constat partagé par plusieurs corrections (une par programme détourné, par service, par tâche…) : il reste signalé
            // tant qu'un seul de ses éléments demeure, même si celui-ci a disparu. Rien ne permet d'y lire « sans effet ».
            if (change.FindingId is not null)
            {
                return new VerifiedOutcome(outcome, EffectCheck.NotChecked, T("Appliqué et relu. Ce constat regroupe plusieurs éléments et reste signalé : le nouvel audit ne dit pas si c'est pour celui-ci ou pour un autre encore présent."));
            }

            var message = windows.IsHomeEdition && policy
                ? T("Écrit, mais sans effet sur votre édition : Windows Famille ignore cette stratégie. Vous pouvez l'annuler depuis l'Historique.")
                : T("Écrit, mais Windows n'en tient pas compte pour l'instant (un autre réglage ou une application le remplace peut-être). Vous pouvez l'annuler depuis l'Historique.");
            return new VerifiedOutcome(outcome, EffectCheck.NoEffect, message);
        }).ToList();
    }

    /// <summary>
    /// La note du journal n'a plus lieu d'être : elle annonçait un effet après un redémarrage du PC ou de l'Explorateur, ou à la prochaine
    /// ouverture de session, et cela a eu lieu depuis (ouvrir une session lance aussi l'Explorateur). Une note inconnue ou une date illisible ne prouve rien : faux.
    /// </summary>
    /// <param name="note">Texte gardé dans le journal, dans la langue de MAUS ce jour-là.</param>
    /// <param name="writtenAt">Date de la correction.</param>
    /// <param name="lastBoot">
    /// Dernier vrai démarrage de Windows : un arrêt avec démarrage rapide n'en est pas un. Cette date se calcule depuis l'heure actuelle :
    /// elle avance avec l'horloge du PC, si on la remet à l'heure.
    /// </param>
    /// <param name="sessionOpened">Ouverture de la session Windows en cours : une date notée par Windows, qui ne bouge plus.</param>
    public static bool IsNoteOver(string? note, DateTimeOffset writtenAt, DateTimeOffset? lastBoot, DateTimeOffset? sessionOpened)
    {
        // Un redémarrage ferme aussi la session : sans session ouverte depuis, il n'a pas eu lieu. Les dates passent d'abord : elles
        // évitent de lire les traductions pour rien.
        return note is not null && writtenAt < sessionOpened && PendingNotes.Value.TryGetValue(note, out var effect)
            && (effect != ChangeEffect.Restart || writtenAt < lastBoot);
    }

    /// <summary>La note à montrer pour une valeur du journal ; <c>null</c> si elle est annulée, ou si l'attente annoncée est finie.</summary>
    /// <param name="createdAt">Date de la séance, pour une valeur qui n'a pas la sienne.</param>
    public static string? NoteOf(JournalEntry entry, DateTimeOffset createdAt, DateTimeOffset? lastBoot, DateTimeOffset? sessionOpened)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.State == EntryState.Reverted || IsNoteOver(entry.EffectNote, entry.AppliedAt ?? createdAt, lastBoot, sessionOpened) ? null : entry.EffectNote;
    }

    /// <summary>
    /// La note du journal disait la correction sans effet : un audit fait depuis, qui trouve son constat conforme, la dément. Une note
    /// inconnue ne prouve rien : faux.
    /// </summary>
    public static bool IsNoEffectNote(string? note) => note is not null && NoEffectNotes.Value.Contains(note);

    /// <summary>Notes « sans effet » reconnues, dans les cinq langues : le journal garde le texte de la langue du jour.</summary>
    private static readonly Lazy<HashSet<string>> NoEffectNotes = new(() =>
    {
        string[] french =
        [
            "Écrit, mais sans effet sur votre édition : Windows Famille ignore cette stratégie. Vous pouvez l'annuler depuis l'Historique.",
            "Écrit, mais Windows n'en tient pas compte pour l'instant (un autre réglage ou une application le remplace peut-être). Vous pouvez l'annuler depuis l'Historique.",
        ];
        return [.. french, .. Languages.Select(l => Load(l.Code)).SelectMany(texts => french.Select(f => texts.GetValueOrDefault(f, f)))];
    });

    /// <summary>Notes d'attente reconnues, dans les cinq langues : le journal garde le texte de la langue du jour.</summary>
    private static readonly Lazy<Dictionary<string, ChangeEffect>> PendingNotes = new(() =>
    {
        var notes = new Dictionary<string, ChangeEffect>(StringComparer.Ordinal);
        foreach (var (code, _) in Languages)
        {
            var texts = Load(code);
            string In(string french) => texts.GetValueOrDefault(french, french);
            string Applied(string effect) => In("Appliqué : {0}.").Replace("{0}", In(effect), StringComparison.Ordinal);
            notes[Applied("effet après redémarrage du PC")] = ChangeEffect.Restart;
            notes[Applied("effet à la prochaine ouverture de session")] = ChangeEffect.SignOut;
            notes[Applied("effet complet après redémarrage de l'Explorateur")] = ChangeEffect.ExplorerRestart;
        }

        // Textes anglais des versions jusqu'à la 0.8.8.1 : les journaux d'alors les gardent.
        notes["Applied: effect after restarting the PC."] = ChangeEffect.Restart;
        notes["Applied: effect at the next sign-in."] = ChangeEffect.SignOut;
        notes["Applied: full effect after restarting Explorer."] = ChangeEffect.ExplorerRestart;

        return notes;
    });
}
