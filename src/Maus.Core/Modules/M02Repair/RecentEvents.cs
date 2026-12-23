using System.Management;
using System.Runtime.InteropServices;
using Maus.Core.Modules.M03Updates;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M02Repair;

/// <summary>
/// « Depuis quand ? Qu'est-ce qui a changé ? » : sur 30 jours, les écrans bleus, les arrêts brutaux, les correctifs installés
/// et les arrêts ou redémarrages demandés par un programme, par Windows Update ou par l'utilisateur (journal Système, User32,
/// événement 1074, qui couvre les deux d'après Microsoft ; champ <c>param1</c> : programme à l'origine, relevé sur le PC du porteur).
/// Lecture seule, sans jugement.
/// </summary>
internal static class RecentEvents
{
    internal const string Id = "M02.recent-events";
    internal const string RestartProvider = "User32";
    internal const int RestartEventId = 1074;
    private const int Days = 30;
    private const int Shown = 6;

    /// <summary><paramref name="blueScreens"/> et <paramref name="unexpectedShutdowns"/> : <c>null</c> quand le journal n'a pas pu être lu. <paramref name="cim"/> : <c>null</c> quand WMI ne répond pas.</summary>
    public static Finding Detect(AuditContext context, ICimReader? cim, int? blueScreens, int? unexpectedShutdowns, string category)
    {
        ArgumentNullException.ThrowIfNull(context);
        var title = T("Ce qui s'est passé ces 30 derniers jours");
        IReadOnlyList<EventRecordInfo> restarts;
        try
        {
            restarts = context.EventLogs.Query(SystemLogQuery.LogName, RestartProvider, [RestartEventId], context.Now.LocalDateTime.AddDays(-Days), maxEvents: 100);
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(Id, title, category);
        }
        catch (DataSourceUnavailableException)
        {
            return Finding.Unknown(Id, title, T("Le journal Système est illisible sur ce PC."), category);
        }

        var today = DateOnly.FromDateTime(context.Now.LocalDateTime);
        var fixes = cim is null ? null : ReadFixes(cim, today);
        var summary = new List<string>
        {
            blueScreens is { } screens ? T("écrans bleus : {0}", screens) : T("écrans bleus : illisibles"),
            unexpectedShutdowns is { } shutdowns ? T("arrêts brutaux : {0}", shutdowns) : T("arrêts brutaux : illisibles"),
            T("arrêts ou redémarrages demandés : {0}", restarts.Count),
            fixes is null ? T("correctifs : illisibles") : fixes.NoneGiven ? T("correctifs : Windows n'en donne aucun") : T("correctifs installés : {0}", fixes.Recent.Count),
        };
        if (fixes is { Recent.Count: 0, Undated: > 0 })
        {
            summary.Add(T("correctifs sans date lisible : {0}", fixes.Undated));
        }

        var details = new List<string>();
        if (restarts.Count > 0)
        {
            details.Add(T("Derniers arrêts ou redémarrages demandés : {0}.", string.Join(ListSeparator, restarts.OrderByDescending(e => e.TimeCreated).Take(Shown).Select(Describe))));
        }

        if (fixes is { Recent.Count: > 0 })
        {
            details.Add(T("Derniers correctifs : {0}.", string.Join(ListSeparator, fixes.Recent.OrderByDescending(f => f.Date).Take(Shown).Select(f => $"{f.Id} ({f.Date.ToString("d", Culture)})"))));
        }

        var question = details.Count > 0
            ? T("Si un souci a commencé à une date précise, comparez-la à cette liste : c'est la première question d'un dépanneur.")
            : T("Si un souci a commencé à une date précise, notez-la : c'est la première question d'un dépanneur.");
        if (fixes?.UndatedNote is { } undated)
        {
            details.Add(undated);
        }

        details.Add(question);
        return new Finding
        {
            Id = Id,
            Title = title,
            Category = category,
            Status = FindingStatus.Info,
            Severity = Severity.Info,
            Current = string.Join(", ", summary),
            Explanation = string.Join(" ", details),
        };
    }

    /// <summary>Date et nom du programme seulement : le chemin complet et le reste de l'événement peuvent nommer l'utilisateur.</summary>
    private static string Describe(EventRecordInfo restart)
    {
        var date = restart.TimeCreated.ToString("g", Culture);
        return restart.Data.TryGetValue("param1", out var process) && !string.IsNullOrWhiteSpace(process)
            ? $"{date} ({Name(process)})"
            : date;
    }

    /// <summary>
    /// « C:\Program Files (x86)\Outil\maj.exe (PC) » : le nom du fichier, sans le chemin ni le nom du PC, écrit à la fin entre parenthèses.
    /// Un texte tout entier entre parenthèses (le nom du PC seul), ou rien après le retrait : « un programme non noté ».
    /// </summary>
    internal static string Name(string process)
    {
        var path = process.Trim();
        if (path.StartsWith('(') && path.EndsWith(')'))
        {
            return T("un programme non noté");
        }

        var computer = path.LastIndexOf(" (", StringComparison.Ordinal);
        if (computer > 0 && path.EndsWith(')'))
        {
            path = path[..computer].TrimEnd();
        }

        var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..].Trim();
        return name.Length == 0 ? T("un programme non noté") : name;
    }

    /// <summary>Les correctifs lus par WMI ; <c>null</c> si la liste est illisible.</summary>
    internal static WindowsFixes? ReadFixes(ICimReader cim, DateOnly today)
    {
        try
        {
            var rows = cim.Query(WindowsUpdateModule.QfeQuery);
            var (dated, undated) = UpdateParsers.ReadQfe(rows);
            var recent = dated
                .Where(fix => fix.Date is { } date && today.DayNumber - date.DayNumber is >= 0 and <= Days)
                .Select(fix => (fix.HotFix ?? "?", fix.Date!.Value))
                .ToList();
            return new WindowsFixes(recent, undated, rows.Count == 0);
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException or ManagementException or COMException)
        {
            return null;
        }
    }
}

/// <summary>
/// Correctifs de <c>Win32_QuickFixEngineering</c>. Une liste vide, rendue sans erreur, ne veut pas dire « aucun correctif » : Windows la rend
/// aussi quand il n'arrive pas à lire ses paquets installés
/// (https://techcommunity.microsoft.com/blog/askperf/two-minute-drill-win32-quickfixengineering-8211-no-instances-available/375073).
/// </summary>
/// <param name="Recent">Ceux des 30 derniers jours.</param>
/// <param name="Undated">Nombre de correctifs dont la date manque ou ne se lit pas : ils peuvent être récents.</param>
/// <param name="NoneGiven">Vrai si Windows n'a donné aucun correctif, récent ou non.</param>
internal sealed record WindowsFixes(List<(string Id, DateOnly Date)> Recent, int Undated, bool NoneGiven)
{
    /// <summary>À dire même quand d'autres correctifs sont datés ; <c>null</c> s'ils le sont tous.</summary>
    public string? UndatedNote => Undated > 0 ? T("Correctifs dont la date manque ou ne se lit pas : {0}. Ils peuvent être récents.", Undated) : null;
}
