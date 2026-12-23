using static Maus.Core.Localization.Texts;

namespace Maus.Core.Fixes;

/// <summary>Choix de l'utilisateur pour la séance de corrections.</summary>
public sealed record ApplyOptions
{
    /// <summary>Créer un point de restauration vérifié avant la première écriture (recommandé, pré-coché).</summary>
    public bool CreateRestorePoint { get; init; } = true;

    /// <summary>Accord de l'utilisateur pour activer la protection du système si elle est coupée.</summary>
    public bool EnableProtectionIfNeeded { get; init; }

    /// <summary>Accord explicite pour continuer si le point de restauration échoue (le journal permet quand même d'annuler).</summary>
    public bool ProceedWithoutRestorePoint { get; init; }

    public string RestorePointDescription { get; init; } = T("MAUS : avant corrections");
}

public enum ChangeStatus
{
    /// <summary>Écrit et relu.</summary>
    Applied,

    /// <summary>Rien à faire (déjà en place) ou non autorisé dans ce contexte.</summary>
    Skipped,

    /// <summary>Refusé par Windows ou non conforme à la relecture : valeur d'origine remise.</summary>
    Failed,
}

/// <param name="NotAllowed">Ignorée parce qu'elle n'a pas pu se faire ici (autre compte, valeur illisible), et non parce qu'elle était déjà en place.</param>
public sealed record ChangeOutcome(string ChangeId, string Title, ChangeStatus Status, string Message, ChangeEffect Effect = ChangeEffect.Immediate, bool NotAllowed = false);

public sealed record ApplyResult(
    JournalSession? Session,
    IReadOnlyList<ChangeOutcome> Changes,
    RestorePointOutcome? RestorePoint,
    string? BlockedReason = null)
{
    public bool Blocked => BlockedReason is not null;

    public int AppliedCount => Changes.Count(c => c.Status == ChangeStatus.Applied);

    /// <summary>Action la plus lourde demandée par les corrections appliquées (redémarrage, déconnexion…).</summary>
    public ChangeEffect RequiredEffect => Changes
        .Where(c => c.Status == ChangeStatus.Applied)
        .Select(c => c.Effect)
        .DefaultIfEmpty(ChangeEffect.Immediate)
        .Max();

    public static ApplyResult Block(string reason, RestorePointOutcome? restorePoint = null) => new(null, [], restorePoint, reason);
}

public enum RevertStatus
{
    Reverted,

    /// <summary>La valeur a changé depuis la correction : laissée telle quelle.</summary>
    ChangedSince,

    Failed,

    /// <summary>Rien à remettre : la valeur d'origine est déjà en place.</summary>
    Skipped,

    /// <summary>MAUS tourne avec un autre compte administrateur : ce réglage appartient à un autre profil, il reste à annuler.</summary>
    WrongAccount,
}

/// <param name="Effect">Quand la correction prenait effet ; <c>null</c> si la séance ne l'a pas noté.</param>
/// <param name="WrittenAt">Quand la correction a été écrite.</param>
public sealed record RevertOutcome(string ChangeId, string Title, string Setting, RevertStatus Status, string Message, ChangeEffect? Effect = null, DateTimeOffset? WrittenAt = null);

public sealed record RevertResult(JournalSession? Session, IReadOnlyList<RevertOutcome> Entries, string? Error = null)
{
    public bool Completed => Error is null && Entries.All(e => e.Status is RevertStatus.Reverted or RevertStatus.Skipped);
}

/// <summary>Ce qu'il reste à faire pour qu'une annulation prenne tout son effet, d'après les seules valeurs vraiment remises.</summary>
/// <param name="Effect">Action la plus lourde demandée (redémarrage, déconnexion…).</param>
/// <param name="Explorer">Une partie de l'annulation se verra après un redémarrage de l'Explorateur.</param>
/// <param name="Unknown">Au moins une valeur remise vient d'une séance qui n'avait pas noté son effet.</param>
public sealed record RevertNeeds(ChangeEffect Effect, bool Explorer, bool Unknown)
{
    /// <param name="lastBoot">
    /// Démarrage calculé de Windows (<see cref="Platform.SessionUser.LastBoot"/>) : une correction qui demandait un redémarrage, écrite depuis,
    /// n'avait pas encore agi. L'annuler n'en demande donc pas. Jamais une date plus ancienne : un redémarrage de trop est sans danger, un
    /// redémarrage oublié laisse le réglage en place.
    /// </param>
    public static RevertNeeds Of(IEnumerable<RevertOutcome> outcomes, DateTimeOffset lastBoot)
    {
        var effects = outcomes
            .Where(o => o.Status == RevertStatus.Reverted)
            .Select(o => o.Effect == ChangeEffect.Restart && o.WrittenAt > lastBoot ? ChangeEffect.Immediate : o.Effect)
            .ToList();
        return new(
            effects.Select(e => e ?? ChangeEffect.Immediate).DefaultIfEmpty(ChangeEffect.Immediate).Max(),
            effects.Contains(ChangeEffect.ExplorerRestart),
            effects.Contains(null));
    }

    /// <summary>La phrase à ajouter au compte rendu ; <c>null</c> s'il n'y a rien à faire.</summary>
    public string? Text
    {
        get
        {
            var known = Effect switch
            {
                ChangeEffect.Restart => T("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour que l'annulation prenne tout son effet."),
                ChangeEffect.SignOut => T("Fermez puis rouvrez votre session pour que l'annulation prenne tout son effet."),
                ChangeEffect.ExplorerRestart => T("Une partie de l'annulation se verra après un redémarrage de l'Explorateur de Windows."),
                _ => null,
            };
            return !Unknown || Effect == ChangeEffect.Restart
                ? known
                : (known is null ? string.Empty : known + Environment.NewLine) + T("Un redémarrage du PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») peut être nécessaire pour que l'annulation prenne tout son effet.");
        }
    }

    /// <summary>
    /// D'après le journal, un redémarrage est encore attendu : une correction écrite depuis le démarrage est toujours là, ou une
    /// correction plus ancienne a été annulée depuis. Un effet qui n'a pas été noté compte comme un redémarrage attendu.
    /// </summary>
    public static bool RestartStillDue(IEnumerable<JournalSession> sessions, DateTimeOffset lastBoot) =>
        sessions.Any(s => s.Entries.Any(e => e.Effect is null or ChangeEffect.Restart
            && ((e.AppliedAt ?? s.CreatedAt) > lastBoot ? e.State.IsOutstanding() : e.State == EntryState.Reverted && e.RevertedAt > lastBoot)));
}
