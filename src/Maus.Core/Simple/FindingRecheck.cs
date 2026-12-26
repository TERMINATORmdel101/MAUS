using Maus.Core.Modules.M02Repair;
using Maus.Core.Modules.M17Devices;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Simple;

/// <summary>Ce que MAUS a vu en relisant un point à la demande de la personne.</summary>
public enum RecheckKind
{
    /// <summary>La nouvelle lecture donne un vrai « conforme ».</summary>
    Settled,

    /// <summary>La nouvelle lecture voit encore un écart.</summary>
    Still,

    /// <summary>
    /// La lecture a réussi et ne voit plus l'écart : le point a disparu, ou n'est plus qu'une information. Ce n'est pas un « conforme » :
    /// MAUS le dit tel quel, sans dire « réglé ».
    /// </summary>
    NoLongerSeen,

    /// <summary>MAUS ne peut pas conclure : lecture impossible, ou résultat indéterminé.</summary>
    NotRead,
}

/// <summary>La réponse à « C'est fait, vérifiez ».</summary>
/// <param name="Now">Le constat tel que la nouvelle lecture le donne ; <c>null</c> si elle n'en donne aucun.</param>
/// <param name="Changed">Pour <see cref="RecheckKind.Still"/> : la valeur lue n'est plus celle d'avant.</param>
/// <param name="Reason">Pour <see cref="RecheckKind.NotRead"/> : pourquoi MAUS ne peut pas conclure.</param>
public sealed record RecheckAnswer(RecheckKind Kind, Finding? Now = null, bool Changed = false, string? Reason = null);

/// <summary>
/// « C'est fait, vérifiez » sur un point de « À faire vous-même » : seuls sont relus le module du point et ceux qui parlent de la même chose
/// (<see cref="AlsoToRead"/>), avec les mêmes droits que le test dont vient la liste, et la réponse tient en une phrase. « C'est réglé » n'est
/// dit que sur un vrai « conforme » : tout le reste est dit tel quel, jamais un faux vert.
/// </summary>
public static class FindingRecheck
{
    /// <summary>Un redémarrage en attente (module M02) : Windows n'a pas fini d'appliquer ses changements.</summary>
    private const string PendingRebootId = "M02.pending-reboot";

    /// <summary>
    /// Les constats qui comptent des événements ou des fichiers du passé (journal Système, fichiers d'écran bleu, indice de stabilité,
    /// alertes de bridage des 30 derniers jours, pilotes refusés) : les relire redonne la même réponse, quoi que la personne ait fait ; celle
    /// des pilotes refusés ne change qu'après un redémarrage. Pas de bouton sur eux.
    /// </summary>
    private static readonly HashSet<string> PastFacts = new(StringComparer.Ordinal)
    {
        "M02.bluescreens",
        "M02.minidumps",
        "M02.disk-errors",
        "M02.recent-events",
        "M02.reliability-index",
        "M02.storage-resets",
        "M02.unexpected-shutdowns",
        "M02.whea-corrected",
        "M02.whea-fatal",
        "M11.firmware-throttling",
        "M17.driver-policy",
    };

    /// <summary>Les identifiants des faits du passé, pour que les essais les comparent aux identifiants publiés.</summary>
    internal static IReadOnlyCollection<string> PastFactIds => PastFacts;

    /// <summary>Un écart que la personne peut avoir réglé elle-même, donc qui se relit ; jamais un fait daté.</summary>
    public static bool CanRecheck(Finding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);

        return finding.Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem && !PastFacts.Contains(finding.Id);
    }

    /// <summary>Deux constats qui lisent la même chose dans Windows sans être le même sujet : l'environnement de récupération.</summary>
    private static readonly string[] SameReading = ["M19.recovery-environment", "M01.modified-image"];

    /// <summary>
    /// Les autres modules à relire avec ce point : ceux dont un constat, en écart, parle du même sujet (la place libre est jugée par deux
    /// modules), ou lit la même chose dans Windows. Sans cela, ce constat, caché jusque-là par la ligne réglée, prendrait sa place avec la valeur
    /// d'avant. Une simple information ne prend la place de personne : elle ne fait pas relire un module, qui peut chercher en ligne.
    /// </summary>
    public static IReadOnlyList<string> AlsoToRead(Finding point, string moduleId, IEnumerable<ModuleResult> results)
    {
        ArgumentNullException.ThrowIfNull(point);
        ArgumentNullException.ThrowIfNull(results);

        return [.. results.Where(r => r.ModuleId != moduleId && r.Findings.Any(IsAboutThePoint)).Select(r => r.ModuleId).Distinct(StringComparer.Ordinal)];

        bool IsAboutThePoint(Finding other) =>
            (other.Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem && HealthScore.ShareSubject(point.Id, other.Id))
            || (other.Status is not (FindingStatus.Ok or FindingStatus.Unknown)
                && SameReading.Contains(point.Id, StringComparer.Ordinal) && SameReading.Contains(other.Id, StringComparer.Ordinal));
    }

    /// <summary>Juge la nouvelle lecture du module (<c>null</c> : elle n'a pas pu avoir lieu) d'après le point tel qu'il était.</summary>
    public static RecheckAnswer Judge(Finding before, ModuleResult? read)
    {
        ArgumentNullException.ThrowIfNull(before);

        if (read is null)
        {
            return new RecheckAnswer(RecheckKind.NotRead, Reason: T("MAUS n'a pas pu relancer cette lecture."));
        }

        if (read.Error is { Length: > 0 } error)
        {
            return new RecheckAnswer(RecheckKind.NotRead, Reason: error);
        }

        if (read.Findings.FirstOrDefault(f => f.Id == before.Id) is not { } now)
        {
            // Certains constats n'existent que tant que le défaut est là : le module a été lu sans erreur, et le point n'y est plus.
            return read.Findings.FirstOrDefault(f => IsConformingSummaryOf(before, f)) is { } summary
                ? new RecheckAnswer(RecheckKind.Settled, summary)
                : new RecheckAnswer(RecheckKind.NoLongerSeen);
        }

        // Un point marqué « voulu » garde son verdict d'origine : il ne vaut pas « conforme ».
        return (now.AcknowledgedFrom ?? now.Status) switch
        {
            FindingStatus.Ok => new RecheckAnswer(RecheckKind.Settled, now),
            FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem =>
                new RecheckAnswer(RecheckKind.Still, now, Changed: !string.Equals(now.Current, before.Current, StringComparison.Ordinal)),
            FindingStatus.Unknown => new RecheckAnswer(RecheckKind.NotRead, now, Reason: now.Reason ?? now.Explanation),
            _ => new RecheckAnswer(RecheckKind.NoLongerSeen, now),
        };
    }

    /// <summary>
    /// Un appareil en erreur (M17) n'a de constat que tant qu'il est en panne ; son résumé, lui, est toujours là, et « conforme » quand
    /// plus aucun appareil n'est en erreur : c'est une vraie lecture « conforme ».
    /// </summary>
    private static bool IsConformingSummaryOf(Finding before, Finding candidate) =>
        before.Id.StartsWith(DeviceFindingId.Prefix, StringComparison.Ordinal) && candidate is { Id: "M17.devices", Status: FindingStatus.Ok };

    /// <summary>
    /// Windows attend un redémarrage, d'après trois lectures du registre faites maintenant, sans droits : le geste de la personne a pu le
    /// mettre en attente depuis le test. Une lecture refusée ou impossible ne dit rien (<c>false</c>).
    /// </summary>
    public static bool WindowsWaitsForRestart(IRegistryReader registry) => PendingReboot(registry)?.Status is FindingStatus.Warning or FindingStatus.Problem;

    /// <summary>C'est Windows Update qui attend ce redémarrage : sa page est proposée, car un redémarrage simple n'installe pas toujours les mises à jour.</summary>
    public static bool WindowsUpdateWaitsForRestart(IRegistryReader registry) => PendingReboot(registry)?.SettingsPage is not null;

    private static Finding? PendingReboot(IRegistryReader registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        try
        {
            return WindowsHealthModule.DetectPendingReboot(registry);
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            return null;
        }
    }

    /// <summary>
    /// La réponse en une phrase. <paramref name="restartPending"/> : un redémarrage de Windows est en attente, et le point en dépend peut-être ;
    /// dit seulement quand l'écart est encore là, et jamais pour le point « redémarrage en attente » lui-même.
    /// </summary>
    public static string Sentence(RecheckAnswer answer, Finding before, bool restartPending)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(before);

        switch (answer.Kind)
        {
            case RecheckKind.Settled:
                return T("C'est réglé : « {0} » est maintenant comme MAUS l'attend.", before.Title);
            case RecheckKind.Still:
                var seen = answer.Now?.Current;
                var still = string.IsNullOrWhiteSpace(seen)
                    ? T("MAUS voit encore un écart pour « {0} ».", before.Title)
                    : answer.Changed
                        ? T("MAUS voit encore un écart pour « {0} », différent de tout à l'heure : {1}", before.Title, seen)
                        : T("MAUS voit encore la même chose pour « {0} » : {1}", before.Title, seen);

                // La valeur lue ne finit pas toujours par un point.
                return restartPending && before.Id != PendingRebootId
                    ? still + (still[^1] is '.' or '…' or '!' or '?' ? " " : ". ") + T("Windows attendait un redémarrage : le changement ne compte peut-être qu'après.")
                    : still;
            case RecheckKind.NoLongerSeen:
                var value = answer.Now?.Current;
                return answer.Now is null
                    ? T("MAUS ne voit plus « {0} » dans la nouvelle lecture.", before.Title)
                    : string.IsNullOrWhiteSpace(value)
                        ? T("MAUS ne voit plus d'écart pour « {0} ». Il ne peut pas dire que tout est réglé.", before.Title)
                        : T("MAUS ne voit plus d'écart pour « {0} » ({1}). Il ne peut pas dire que tout est réglé.", before.Title, value);
            default:
                // Une partie a été lue : la dire, plutôt que « n'a pas pu être relu ».
                return answer.Now?.Current is { Length: > 0 } partial
                    ? T("« {0} » : MAUS ne peut pas conclure. Constaté : {1}. {2}", before.Title, partial, answer.Reason)
                    : T("« {0} » n'a pas pu être relu. {1}", before.Title, answer.Reason);
        }
    }
}
