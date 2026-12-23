using Maus.Core.Fixes;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Follow;

/// <summary>Quelque chose qui s'est passé sur ce PC, à montrer sur une courbe du carnet de santé.</summary>
/// <param name="At">Quand c'est arrivé ; pour ce qu'une lecture a découvert après coup, la date de cette lecture.</param>
/// <param name="Text">La phrase entière, avec sa date.</param>
public sealed record HealthLogEvent(DateTimeOffset At, string Text)
{
    /// <summary>Au plus tôt : la lecture précédente, pour ce qui a été découvert après coup ; <c>null</c> si elle n'est pas connue.</summary>
    public DateTimeOffset? Since { get; init; } = At;
}

/// <summary>
/// Repères des courbes du carnet : ce que MAUS a déjà gardé (corrections, pièces, version de Windows, notes de la personne), posé à sa
/// date. Un repère dit quand, jamais pourquoi : rien n'est présenté comme la cause d'une variation.
/// </summary>
public static class HealthLogMarks
{
    /// <summary>Événements montrés au plus sur une courbe, les plus récents : elle fait 180 pixels de large.</summary>
    internal const int Most = 5;

    /// <summary>Avant la première mesure ou après la dernière.</summary>
    private const int Outside = 0;

    /// <summary>Un même audit date ce qu'il a lu avant sa ligne du carnet : quelques instants d'écart, parfois plus sur un PC lent.</summary>
    private static readonly TimeSpan SameAudit = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Pose les événements sur cette courbe : chacun avant la première mesure qui le suit. Avant la première mesure ou après la dernière,
    /// il n'y a pas deux points à séparer : ni repère, ni texte. Si des mesures tombent entre les deux dates connues d'un événement, MAUS
    /// ne sait pas lesquelles l'ont suivi : son texte est donné, sans repère qui le daterait mal.
    /// </summary>
    public static HealthLogRow Place(HealthLogRow row, IEnumerable<HealthLogEvent> events)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(events);

        var dates = row.Dates.ToList();
        var placed = !row.HasCurve ? [] : events
            .OrderBy(e => e.At)
            .Select(e => (e.Text, Index: IndexOf(e)))
            .Where(e => e.Index != Outside)
            .ToList();
        var shown = placed.TakeLast(Most).ToList();
        var lines = shown.Select(e => e.Text).ToList();
        if (placed.Count > shown.Count)
        {
            lines.Add(Plural(placed.Count - shown.Count, T("{0} repère plus ancien n'est pas montré."), T("{0} repères plus anciens ne sont pas montrés.")));
        }

        return row with
        {
            Marks = [.. shown.Select(e => e.Index).OfType<int>().Distinct()],
            MarksText = lines.Count > 0 ? string.Join(Environment.NewLine, lines) : null,
            MarkTexts = [.. shown.Select(e => e.Text)],
        };

        // Le point que l'événement précède ; null si MAUS ne peut pas choisir entre plusieurs.
        int? IndexOf(HealthLogEvent e)
        {
            var after = First(at => at >= e.At);
            var possible = e.Since is { } since ? First(at => at > (row.HasOwnDates ? since : since + SameAudit)) : row.HasOwnDates ? 0 : after;
            return possible < after ? null : after < dates.Count ? after : Outside;
        }

        int First(Predicate<DateTimeOffset> match) => dates.FindIndex(match) is >= 0 and var index ? index : dates.Count;
    }

    /// <summary>Séances où quelque chose a été écrit ; celles dont tout a été annulé le disent.</summary>
    public static IReadOnlyList<HealthLogEvent> FromSessions(IEnumerable<JournalSession> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        return [.. sessions.Select(s => (Session: s, Written: s.Entries.Where(BeforeAfter.WasWritten).ToList())).Where(s => s.Written.Count > 0).Select(s =>
        {
            var count = s.Written.DistinctBy(e => e.ChangeId, StringComparer.Ordinal).Count();
            var what = s.Written.TrueForAll(e => e.State == EntryState.Reverted)
                ? Plural(count, T("{0} correction appliquée par MAUS, annulée depuis"), T("{0} corrections appliquées par MAUS, annulées depuis"))
                : Plural(count, T("{0} correction appliquée par MAUS"), T("{0} corrections appliquées par MAUS"));
            return new HealthLogEvent(s.Session.CreatedAt, T("Le {0} : {1}", Day(s.Session.CreatedAt), what));
        })];
    }

    /// <summary>Deux audits gardés qui se suivent avec deux versions de Windows : le changement a eu lieu entre les deux.</summary>
    public static IReadOnlyList<HealthLogEvent> FromWindows(IEnumerable<AuditSnapshot> audits)
    {
        ArgumentNullException.ThrowIfNull(audits);
        var known = audits.Where(a => !string.IsNullOrEmpty(a.Build)).OrderBy(a => a.At).ToList();
        return [.. known.Zip(known.Skip(1)).Where(pair => !string.Equals(pair.First.Build, pair.Second.Build, StringComparison.Ordinal))
            .Select(pair => SeenByAudit(pair.First.At, pair.Second.At, T("Windows a changé de version ({0} → {1})", pair.First.Build, pair.Second.Build)))];
    }

    /// <param name="since">Lecture précédente ; <c>null</c> si elle n'est pas connue : seul le jour du relevé est alors dit.</param>
    internal static HealthLogEvent SeenByAudit(DateTimeOffset? since, DateTimeOffset at, string what)
    {
        if (since is not { } before || before > at)
        {
            return new HealthLogEvent(at, T("Relevé le {0} : {1}", Day(at), what)) { Since = null };
        }

        var text = Day(before) == Day(at) ? T("Le {0} : {1}", Day(at), what) : T("Entre le {0} et le {1} : {2}", Day(before), Day(at), what);
        return new HealthLogEvent(at, text) { Since = before };
    }

    private static string Day(DateTimeOffset at) => at.LocalDateTime.ToString("d", Culture);
}
