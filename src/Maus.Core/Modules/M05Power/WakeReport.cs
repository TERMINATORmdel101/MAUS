using System.Globalization;
using System.Text.RegularExpressions;
using Maus.Core.Modules.M02Repair;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M05Power;

/// <summary>
/// « Pourquoi mon PC se réveille la nuit ? » (demande du porteur, 27/10/2026), en lecture seule et sans rien interpréter :
/// les derniers réveils notés par Windows (journal Système, Power-Troubleshooter, événement 1 : heures et cause écrite en clair
/// par Windows, champs <c>WakeSourceText</c> et <c>WakeTimerOwner</c> relevés sur le PC du porteur), les appareils autorisés
/// à réveiller le PC (<see cref="IPowerPlatform.GetWakeArmedDevices"/>) et les tâches planifiées qui peuvent le réveiller (<c>WakeToRun</c>).
/// Le champ numérique <c>WakeSourceType</c> n'est pas utilisé : son sens n'est publié nulle part (principe 7).
/// En veille moderne, le PC reste dans l'état S0 (https://learn.microsoft.com/windows-hardware/design/device-experiences/modern-standby-vs-s3) et
/// Windows note sa sortie par un autre événement (Kernel-Power 507, texte de Windows). Aucune page de Microsoft trouvée ne dit ce qu'il
/// compte : MAUS ne compte donc pas ces réveils, et le dit.
/// </summary>
public static partial class WakeReport
{
    internal const string Id = "M05.wake-sources";
    internal const string Provider = "Microsoft-Windows-Power-Troubleshooter";
    internal const string TasksQuery = "SELECT TaskName, TaskPath, State, Settings FROM MSFT_ScheduledTask";
    private const int Days = 30;
    private const int Shown = 8;

    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    /// <param name="context">Contexte de l'audit.</param>
    /// <param name="wakeDevices">Appareils autorisés à réveiller le PC ; <c>null</c> si la liste est illisible.</param>
    /// <param name="category">Catégorie du constat.</param>
    /// <param name="modernStandby">Vrai si ce PC a la veille moderne (<see cref="PowerCapabilities.AoAc"/>) ; <c>null</c> si Windows ne le dit pas.</param>
    public static Finding Detect(AuditContext context, IReadOnlyList<string>? wakeDevices, string category, bool? modernStandby = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        var title = T("Réveils du PC (veille et veille prolongée)");
        IReadOnlyList<EventRecordInfo> wakes;
        try
        {
            wakes = context.EventLogs.Query("System", Provider, [1], context.Now.DateTime.AddDays(-Days), maxEvents: 200);
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(Id, title, category);
        }
        catch (DataSourceUnavailableException)
        {
            return Finding.Unknown(Id, title, T("Le journal Système est illisible sur ce PC."), category);
        }

        var parts = new List<string>
        {
            modernStandby is null
                ? T("MAUS n'a pas pu lire le type de veille de ce PC. S'il a la veille moderne, Windows note ces réveils autrement, et MAUS ne les compte pas. Les appareils et les tâches qui suivent aident quand même à trouver ce qui réveille le PC la nuit.")
                : modernStandby.Value
                ? T("Ce PC a la veille moderne : il ne s'endort pas complètement, et Windows note ces réveils autrement. MAUS ne compte pas ces réveils-là. Les appareils et les tâches qui suivent aident quand même à trouver ce qui réveille le PC la nuit.")
                : T("Windows note chaque sortie de veille, avec sa cause quand il la connaît. Ces informations aident à trouver ce qui réveille le PC la nuit : une souris ou un clavier, la carte réseau, ou une tâche planifiée (mises à jour, maintenance)."),
        };

        if (modernStandby == true && wakes.Count > 0)
        {
            parts.Add(T("Le nombre affiché compte seulement les réveils que Windows note de la même façon que sur un PC sans veille moderne."));
        }

        var latest = wakes.OrderByDescending(e => e.TimeCreated).Take(Shown).Select(DescribeWake).ToList();
        if (latest.Count > 0)
        {
            parts.Add(T("Derniers réveils : {0}.", string.Join(ListSeparator, latest)));
        }

        parts.Add(wakeDevices switch
        {
            null => T("Liste des appareils autorisés à réveiller le PC : illisible."),
            { Count: 0 } => T("Aucun appareil n'est autorisé à réveiller le PC."),
            _ => T("Appareils autorisés à réveiller le PC : {0}.", string.Join(", ", EachNameOnce(wakeDevices))),
        });

        // Sans droits administrateur, Windows cache une partie des tâches (le dossier UpdateOrchestrator, celui des mises à jour,
        // paraît vide, voir Module 1) : la liste est partielle, et une liste vide ne prouve rien.
        var tasks = ReadWakeTasks(context);
        parts.Add(tasks switch
        {
            null => T("Liste des tâches planifiées : illisible."),
            { Count: 0 } when !context.IsElevated => T("Tâches planifiées réglées pour réveiller le PC : liste partielle sans droits administrateur (certains dossiers de Windows, comme celui des mises à jour, paraissent vides) ; rien de trouvé dans la partie visible. Relancez l'audit en administrateur pour la liste complète."),
            { Count: 0 } => T("Aucune tâche planifiée active n'est réglée pour réveiller le PC."),
            _ when !context.IsElevated => T("Tâches planifiées réglées pour réveiller le PC (liste partielle sans droits administrateur) : {0}.", string.Join(", ", tasks)),
            _ => T("Tâches planifiées réglées pour réveiller le PC : {0}.", string.Join(", ", tasks)),
        });

        var finding = new Finding
        {
            Id = Id,
            Title = title,
            Category = category,
            Status = FindingStatus.Info,
            Current = modernStandby == true && wakes.Count == 0 ? T("non comptés en veille moderne")
                : wakes.Count >= 200 ? T("au moins {0} réveil(s) ces {1} derniers jours", wakes.Count, Days) : T("{0} réveil(s) ces {1} derniers jours", wakes.Count, Days),
            Explanation = string.Join(" ", parts),
            Advice = T("Pour empêcher un appareil de réveiller le PC : Gestionnaire de périphériques, propriétés de l'appareil, onglet « Gestion de l'alimentation », décochez « Autoriser ce périphérique à sortir l'ordinateur du mode veille ». Pour les tâches : Options d'alimentation, paramètres avancés, « Veille » > « Autoriser les minuteurs de sortie de veille »."),
            SettingsPage = "ms-settings:powersleep",
        };

        // Rien de noté, et le type de veille n'est pas lu : « 0 réveil » ne serait pas prouvé.
        if (modernStandby is null && wakes.Count == 0)
        {
            return finding with { Status = FindingStatus.Unknown, Current = null };
        }

        // Un nombre ne vaut que pour les jours gardés par le journal ; réveils non comptés : rien à préciser.
        return modernStandby == true && wakes.Count == 0 ? finding : SystemLogCoverage.Read(context.EventLogs, context.Now.LocalDateTime).Qualify(finding, Days);
    }

    /// <summary>Un réveil : heure locale et cause écrite par Windows (appareil, ou minuteur et son programme).</summary>
    private static string DescribeWake(EventRecordInfo wake)
    {
        var at = ParseUtc(wake.Data.GetValueOrDefault("WakeTime"))?.ToLocalTime() ?? wake.TimeCreated;
        var when = at.ToString("g", Culture);
        var source = wake.Data.GetValueOrDefault("WakeSourceText")?.Trim();
        var timer = wake.Data.GetValueOrDefault("WakeTimerOwner")?.Trim();
        var cause = !string.IsNullOrEmpty(source) ? source
            : !string.IsNullOrEmpty(timer) ? T("minuteur de {0}", timer)
            : T("cause non précisée par Windows");
        return T("{0} ({1})", when, cause);
    }

    private static DateTime? ParseUtc(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var value)
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : null;

    /// <summary>Windows numérote les appareils du même nom, « Souris HID (002) » : le nom suffit ici, une seule fois.</summary>
    private static IEnumerable<string> EachNameOnce(IEnumerable<string> devices) =>
        devices.Select(name => SameNameNumber().Replace(name, string.Empty))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>
    /// Tâches actives dont le réglage « Sortir l'ordinateur du mode veille pour exécuter cette tâche » est coché ; <c>null</c> si la liste est
    /// illisible. Windows a toujours des tâches : avec les droits, une réponse vide n'est pas une lecture.
    /// </summary>
    private static List<string>? ReadWakeTasks(AuditContext context)
    {
        try
        {
            var rows = context.IsElevated
                ? context.Cim.QueryNeverEmpty(TasksQuery, CimScopes.TaskScheduler)
                : context.Cim.Query(TasksQuery, CimScopes.TaskScheduler);
            return rows
                .Where(t => Fixes.WindowsScheduledTaskAccessor.IsEnabled(t) && t.GetRow("Settings")?.GetBool("WakeToRun") == true)
                .Select(t => $"{t.GetString("TaskPath") ?? @"\"}{t.GetString("TaskName")}".TrimStart('\\'))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            return null;
        }
    }

    [GeneratedRegex(@" \(\d{3}\)$")]
    private static partial Regex SameNameNumber();
}
