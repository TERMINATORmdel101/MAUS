using Maus.Core.Reporting;

namespace Maus.Core.Follow;

/// <summary>Constats réglés entre deux audits lancés à la main, faits par la même version de MAUS.</summary>
/// <param name="From">Audit de départ : le plus ancien gardé fait par la même version de MAUS que le dernier.</param>
/// <param name="To">Dernier audit lancé à la main.</param>
public sealed record ResolvedFindings(int Count, DateTimeOffset From, DateTimeOffset To);

/// <summary>
/// Bilan de la carte « MAUS a 3 mois » : seulement ce que les audits gardés et le journal des corrections permettent de dire,
/// calculé sur ce PC. Rien n'est lu dans Windows, rien n'est envoyé.
/// </summary>
/// <param name="AuditCount">Audits gardés sur ce PC (lancés à la main et de la semaine).</param>
/// <param name="FirstAudit">Le plus ancien audit gardé ; <c>null</c> sans audit gardé.</param>
public sealed record ThreeMonthsReview(int AuditCount, DateTimeOffset? FirstAudit)
{
    /// <summary>Constats réglés ; <c>null</c> sans deux audits comparables (moins de deux audits, ou versions de MAUS différentes).</summary>
    public ResolvedFindings? Resolved { get; init; }

    /// <summary>Deux audits lancés à la main au moins, mais aucun avant le dernier fait par la même version de MAUS : rien n'est compté.</summary>
    public bool OtherMausVersion { get; init; }

    /// <summary>Corrections du journal encore en place au dernier audit ; 0 si le journal n'a pas été lu.</summary>
    public int FixesInPlace { get; init; }

    /// <summary>Date de ce dernier contrôle ; <c>null</c> quand <see cref="FixesInPlace"/> vaut 0.</summary>
    public DateTimeOffset? FixesCheckedAt { get; init; }

    /// <summary>Aucun historique : la carte ne dit que merci.</summary>
    public bool IsEmpty => AuditCount == 0 && FixesInPlace == 0;
}

/// <summary>
/// « MAUS a 3 mois » (demande du porteur, 25/11/2026) : le premier commit de MAUS date du 24/09/2026. Une carte de l'accueil dit
/// merci, du 24/12/2026 au 31/01/2027 inclus (date locale), jusqu'à ce que l'utilisateur la ferme. Son bilan reprend le calcul et
/// les règles de « Qu'est-ce qui a changé ? » (<see cref="WhatChanged"/>) et de « Windows a-t-il défait mes réglages ? »
/// (<see cref="WindowsUndid"/>) : un verdict qui change avec la version de MAUS n'est jamais compté comme réglé.
/// </summary>
public static class ThreeMonths
{
    /// <summary>Premier jour de la carte : MAUS a 3 mois.</summary>
    public static DateOnly FirstDay { get; } = new(2026, 12, 24);

    /// <summary>Dernier jour de la carte, inclus.</summary>
    public static DateOnly LastDay { get; } = new(2027, 1, 31);

    /// <summary>La carte s'affiche ce jour-là : dans la période, et pas encore fermée.</summary>
    public static bool IsDue(DateOnly today, bool closed) => !closed && today >= FirstDay && today <= LastDay;

    /// <param name="kept">Audits gardés sur ce PC.</param>
    /// <param name="fixes">Le journal comparé au dernier audit ; <c>null</c> s'il n'a pas été lu.</param>
    public static ThreeMonthsReview Review(IReadOnlyList<AuditSnapshot> kept, FixHoldReport? fixes)
    {
        ArgumentNullException.ThrowIfNull(kept);
        var ordered = kept.OrderBy(s => s.At).ToList();

        // Comme ailleurs, l'audit de la semaine ne sert pas de base de comparaison : il lit moins qu'un audit lancé à la main.
        var manual = ordered.Where(s => !s.Weekly).ToList();
        ResolvedFindings? resolved = null;
        var otherVersion = false;
        if (manual.Count >= 2)
        {
            var last = manual[^1];
            var sameVersion = manual.Where(s => s.At < last.At && AuditComparison.SameMausVersion(s, last)).ToList();

            // Fait avec un autre compte administrateur : ce qui est propre à l'utilisateur ne se compare pas, ce n'est pas un départ.
            if (sameVersion.Find(s => s.OtherAccount == last.OtherAccount) is { } from)
            {
                resolved = new(WhatChanged.Compare(ordered, from, last).Changes.Count(IsResolved), from.At, last.At);
            }

            otherVersion = sameVersion.Count == 0;
        }

        var inPlace = fixes?.Count(FixHoldState.InPlace) ?? 0;
        return new(ordered.Count, ordered.FirstOrDefault()?.At)
        {
            Resolved = resolved,
            OtherMausVersion = otherVersion,
            FixesInPlace = inPlace,
            FixesCheckedAt = inPlace > 0 ? fixes!.CheckedAt : null,
        };
    }

    /// <summary>
    /// Réglé : un constat qui demandait une action n'en demande plus (conforme, simple information, ou disparu d'un audit qui lit
    /// autant). Un verdict qui a pu changer avec la version de MAUS, avec ce que l'audit a pu lire ou avec le compte n'est pas compté.
    /// </summary>
    public static bool IsResolved(PcChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return change.Family == ChangeFamily.Finding && !change.MausVersionChanged && !change.ReadingChanged && !change.OtherAccount
            && change.StatusBefore is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable
            && (change.Type == ChangeType.Gone || (change.Type == ChangeType.Changed && change.StatusAfter is FindingStatus.Ok or FindingStatus.Info));
    }
}
