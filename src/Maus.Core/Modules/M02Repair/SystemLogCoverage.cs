using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M02Repair;

/// <summary>
/// Depuis quand le journal Système garde des traces : « rien trouvé en 30 jours » ne se dit pas en vert quand deux jours seulement ont été
/// lus (journal vidé, Windows réinstallé). Sans date connue, rien ne change.
/// </summary>
internal sealed class SystemLogCoverage(DateTime? start, DateTime now)
{
    /// <summary>Jours de journal en dessous desquels « rien trouvé » n'est plus qu'une information (seuil choisi par MAUS).</summary>
    internal const int MinimumDays = 7;

    public static SystemLogCoverage Read(IEventLogReader logs, DateTime now) => new(Start(logs), now);

    /// <summary>Date du plus ancien événement du journal Système ; <c>null</c> si elle n'est pas connue ou si la lecture est refusée.</summary>
    public static DateTime? Start(IEventLogReader logs)
    {
        try
        {
            return logs.OldestEvent(SystemLogQuery.LogName);
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            return null;
        }
    }

    /// <summary>La phrase commune à l'audit et à la page Suivi.</summary>
    public static string MissingDays(DateTime start) =>
        T("Windows n'a de traces dans son journal Système que depuis le {0} : rien ne peut en être dit pour les jours d'avant.", start.ToString("d", Culture));

    /// <summary>
    /// Complète l'explication d'un constat tiré des <paramref name="days"/> derniers jours, si le journal commence plus tard. Un « conforme »
    /// devient une information quand moins de <see cref="MinimumDays"/> jours sont lus, et jamais « non lu » : un PC neuf n'a rien à se
    /// reprocher. Une information ne compte nulle part : le titre de l'accueil ne change donc pas, c'est voulu. « Constaté » ne bouge
    /// jamais, pour garder les marques « voulu ».
    /// </summary>
    public Finding Qualify(Finding finding, int days)
    {
        if (start is not { } from || from <= now.AddDays(-days) || finding.Status == FindingStatus.Unknown)
        {
            return finding;
        }

        return finding with
        {
            Status = finding.Status == FindingStatus.Ok && from > now.AddDays(-MinimumDays) ? FindingStatus.Info : finding.Status,
            Explanation = finding.Explanation + " " + MissingDays(from),
        };
    }
}
