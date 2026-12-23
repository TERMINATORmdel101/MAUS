using Maus.Core.Platform;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M17Devices;

/// <summary>
/// Les pilotes que Windows a refusés, ou refuserait, d'après sa règle sur les pilotes signés hors du programme de Microsoft. Source :
/// Microsoft Support, « The Windows Driver Policy »
/// (https://support.microsoft.com/windows/the-windows-driver-policy-ecd2a78c-750c-415d-93f2-e37302ce0443) : journal, numéros des
/// événements et identifiants des deux règles. Lecture seule : MAUS dit quel pilote est cité et où en chercher un récent. Versions de
/// Windows : Microsoft, « Advancing Windows driver security »
/// (https://techcommunity.microsoft.com/blog/windows-itpro-blog/advancing-windows-driver-security-removing-trust-for-the-cross-signed-driver-pro/4504818) :
/// 24H2, 25H2, 26H1 et les suivantes.
/// </summary>
public sealed partial class DevicesModule
{
    internal const string DriverPolicyId = "M17.driver-policy";
    internal const string CodeIntegrityLog = "Microsoft-Windows-CodeIntegrity/Operational";

    /// <summary>« Audited » : la règle est en observation, le pilote a été chargé.</summary>
    internal const int AuditedDriverEventId = 3076;

    /// <summary>« Blocked » : la règle est active, le pilote n'a pas été chargé.</summary>
    internal const int BlockedDriverEventId = 3077;

    /// <summary>Windows 11 24H2 : la première version qui a cette règle. Avant elle, l'absence de refus ne voudrait rien dire.</summary>
    internal const int DriverPolicyBuild = 26100;

    /// <summary>Durée lue quand la date du dernier redémarrage n'est pas connue.</summary>
    internal const int DriverPolicyDays = 30;

    /// <summary>
    /// Marge avant le dernier redémarrage, choisie par MAUS : si l'heure du PC est corrigée après le démarrage, un refus noté au tout début
    /// peut porter une heure un peu plus ancienne que lui.
    /// </summary>
    private static readonly TimeSpan BootMargin = TimeSpan.FromMinutes(10);

    /// <summary>D'autres règles de Windows écrivent les mêmes numéros dans ce journal : tout ce qu'il contient d'ordinaire est lu avant le tri.</summary>
    internal const int MaxDriverPolicyEvents = 2000;

    /// <summary>La règle en observation, puis la règle active.</summary>
    private static readonly Guid[] DriverPolicies = [new("784c4414-79f4-4c32-a6a5-f0fb42a51d0d"), new("8f9cb695-5d48-48d6-a329-7202b44607e3")];

    private static string DriverPolicyTitle => T("Pilotes refusés par Windows");

    private static string DriverPolicyExplanation => T("Windows 11 n'accepte plus certains anciens pilotes, signés sans passer par la certification de Microsoft. Il observe d'abord le PC ; il peut ensuite les bloquer.");

    /// <summary>
    /// Seuls comptent les refus notés depuis le dernier redémarrage, même vieux de plus de trente jours : un pilote remplacé puis chargé par
    /// ce redémarrage n'est plus signalé.
    /// </summary>
    private static Finding DetectDriverPolicy(AuditContext context)
    {
        var boot = LastRestart.BootTime(context.Cim);
        var since = boot ?? context.Now.LocalDateTime.AddDays(-DriverPolicyDays);
        var events = context.EventLogs.Query(CodeIntegrityLog, null, [AuditedDriverEventId, BlockedDriverEventId], boot is null ? since : since - BootMargin, MaxDriverPolicyEvents);
        var drivers = events.Where(IsAboutDriverPolicy)
            .GroupBy(DriverFileName, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Blocked: g.Any(e => e.Id == BlockedDriverEventId), Events: g))
            .Select(d => (d.Name, d.Blocked, Latest: d.Events.Where(e => !d.Blocked || e.Id == BlockedDriverEventId).Max(e => e.TimeCreated)))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (drivers.Count == 0)
        {
            // Liste pleine : ce qui est plus ancien que son dernier événement n'a pas été lu.
            var oldest = events.Count >= MaxDriverPolicyEvents ? events[^1].TimeCreated : context.EventLogs.OldestEvent(CodeIntegrityLog);
            return oldest is { } start
                ? NoRefusedDriver(start > since ? start : since, partial: boot is not null && start > since)
                : Finding.Unknown(DriverPolicyId, DriverPolicyTitle, T("Le journal où Windows note ces refus est vide."), Category);
        }

        var blocked = drivers.Where(d => d.Blocked).ToList();
        var audited = drivers.Where(d => !d.Blocked).ToList();
        var severity = blocked.Count > 0 ? Severity.Medium : Severity.Low;
        var parts = new List<string>();
        if (blocked.Count > 0)
        {
            parts.Add(T("Windows a bloqué : {0}", string.Join(", ", blocked.Select(d => d.Name))));
        }

        if (audited.Count > 0)
        {
            parts.Add(T("Windows pourrait bloquer : {0}", string.Join(", ", audited.Select(d => d.Name))));
        }

        return new Finding
        {
            Id = DriverPolicyId,
            Title = DriverPolicyTitle,
            Category = Category,
            Status = FindingStatusExtensions.ForDeviation(severity),
            Severity = severity,

            // Sans les dates : elles changent à chaque démarrage, et une marque « voulu » doit tenir.
            Current = string.Join(ListSeparator, parts),
            Expected = T("aucun"),
            Reason = blocked.Count > 0
                ? T("Un appareil ou un logiciel peut ne plus marcher : Windows a refusé de charger son pilote.")
                : T("Un appareil ou un logiciel marche encore, mais Windows pourrait refuser son pilote plus tard."),
            Explanation = DriverPolicyExplanation + " " + string.Join(' ', blocked.Concat(audited).Select(d => d.Blocked
                ? T("{0} : bloqué le {1:d}.", d.Name, d.Latest)
                : T("{0} : encore accepté le {1:d}.", d.Name, d.Latest))),
            ExplanationHasPcData = true,
            Advice = T("Cherchez une version récente de ce pilote dans Windows Update (Paramètres > Windows Update > Options avancées > Mises à jour facultatives), puis sur le site du fabricant de l'appareil ou du logiciel.") + " " + (boot is null
                ? T("Cette ligne peut rester jusqu'à {0} jours après la mise à jour.", DriverPolicyDays)
                : T("Choisissez ensuite « Redémarrer », puis refaites un audit.")),
            SettingsPage = OptionalUpdatesPage,
        };
    }

    /// <summary>
    /// Rien trouvé n'est jamais « conforme » : ce journal est court et tourne en rond. S'il commence après le dernier démarrage, les pilotes
    /// chargés à ce moment-là n'y sont plus.
    /// </summary>
    private static Finding NoRefusedDriver(DateTime from, bool partial) => new()
    {
        Id = DriverPolicyId,
        Title = DriverPolicyTitle,
        Category = Category,
        Status = FindingStatus.Info,
        Current = partial ? T("vérifié seulement depuis le {0:d}", from) : T("aucun refus noté depuis le {0:d}", from),
        Explanation = DriverPolicyExplanation + (partial ? " " + T("MAUS n'a pas de traces du dernier démarrage de Windows : un pilote refusé à ce moment-là ne se voit pas ici.") : string.Empty),
    };

    /// <summary>L'événement nomme l'une des deux règles ; sans ce champ, il peut venir de n'importe quelle autre : il est ignoré.</summary>
    private static bool IsAboutDriverPolicy(EventRecordInfo record) =>
        Guid.TryParse(record.Data.GetValueOrDefault("PolicyGUID"), out var policy) && DriverPolicies.Contains(policy);

    /// <summary>Le nom du fichier seul : le journal donne son chemin entier.</summary>
    private static string DriverFileName(EventRecordInfo record)
    {
        var path = record.Data.GetValueOrDefault("File Name")?.Trim() ?? string.Empty;
        var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        return name.Length > 0 ? name : T("pilote sans nom");
    }
}
