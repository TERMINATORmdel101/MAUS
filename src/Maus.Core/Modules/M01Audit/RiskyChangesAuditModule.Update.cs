using System.Globalization;
using Maus.Core.Fixes;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M01Audit;

/// <summary>Catégorie « Windows Update » : services, serveur imposé, pause, version figée, tâches de maintenance.</summary>
public sealed partial class RiskyChangesAuditModule
{
    private const string UpdateCategory = "Windows Update";
    private const string WuPolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string WuAuPolicyKey = WuPolicyKey + @"\AU";
    private const string WuUxSettingsKey = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
    internal const string UpdateTasksQuery = @"SELECT TaskName, State FROM MSFT_ScheduledTask WHERE TaskPath = '\\Microsoft\\Windows\\UpdateOrchestrator\\'";

    /// <summary>Toutes les tâches planifiées : Windows en a toujours, une liste vide n'est pas une réponse.</summary>
    internal const string AllTasksQuery = "SELECT TaskName FROM MSFT_ScheduledTask";

    /// <summary>Page « Windows Update » des Paramètres (Microsoft Learn, « Launch Windows Settings ») : bouton « Reprendre les mises à jour ».</summary>
    internal const string WindowsUpdatePage = "ms-settings:windowsupdate";

    /// <summary>Durée de pause maximale proposée par Paramètres > Windows Update.</summary>
    internal const int MaxPauseDays = 35;

    /// <summary>Six mois : au-delà, une pause est signalée en rouge. Seuil choisi par MAUS, sans source publiée.</summary>
    internal const int VeryLongPauseDays = 183;

    private static readonly string[] PauseEndValues = ["PauseUpdatesExpiryTime", "PauseQualityUpdatesEndTime"];

    /// <summary>Le début qui va avec chaque fin de <see cref="PauseEndValues"/>, dans le même ordre.</summary>
    private static readonly string[] PauseStartValues = ["PauseUpdatesStartTime", "PauseQualityUpdatesStartTime"];

    private static readonly string[] UpdateServices =["wuauserv", "UsoSvc", "WaaSMedicSvc", "BITS"];

    /// <summary>Tâches qui lancent la recherche de mises à jour ; les autres varient selon la build.</summary>
    private static readonly HashSet<string> ScanTasks = new(StringComparer.OrdinalIgnoreCase) { "Schedule Scan", "Schedule Scan Static Task" };

    private static Check UpdateServicesCheck => new("M01.wu-services", T("Services de Windows Update"), UpdateCategory, Severity.Critical, Fixable: true);

    private static Check WsusCheck => new("M01.wu-server", T("Serveur de mises à jour"), UpdateCategory, Severity.Critical, Fixable: true);

    private static Check PauseCheck => new("M01.wu-pause", T("Pause des mises à jour"), UpdateCategory, Severity.High, Fixable: true, SettingsPage: WindowsUpdatePage);

    private static Check TargetVersionCheck => new("M01.wu-target-version", T("Blocage de la version de Windows"), UpdateCategory, Severity.High, Fixable: true);

    private static Check UpdateTasksCheck => new("M01.wu-tasks", T("Tâches de maintenance de Windows Update"), UpdateCategory, Severity.Medium);

    private static Finding DetectUpdateServices(AuditContext context)
    {
        var services = UpdateServices.Select(name => ServiceStart.Read(context.Registry, name)).ToList();
        return EvaluateServices(
            context,
            UpdateServicesCheck,
            services,
            T("Windows Update s'appuie sur ces services pour chercher, télécharger et installer les correctifs de sécurité : " +
            "Windows Update (wuauserv), orchestrateur des mises à jour (UsoSvc), réparation de Windows Update (WaaSMedicSvc), téléchargements en arrière-plan (BITS). " +
            "Désactivés, ils bloquent toutes les mises à jour, et Windows ne peut plus se réparer seul."),
            T("Rétablir le type de démarrage d'origine de ces services (manuel ou automatique selon le service)."),
            _ => UpdateServicesCheck.Severity);
    }

    /// <summary>Verdict commun aux listes de services : seuls « désactivé » et « absent » sont signalés, jamais un écart automatique/manuel qui dépend de la build.</summary>
    private static Finding EvaluateServices(AuditContext context, Check check, IReadOnlyList<ServiceStart> services, string explanation, string advice, Func<ServiceStart, Severity> severityOf)
    {
        var expected = T("aucun service désactivé ou absent");
        var broken = services.Where(s => s.IsBroken).ToList();
        if (broken.Count == 0)
        {
            return services.All(s => s.Denied)
                ? check.AdminRequired()
                : check.Compliant(string.Join(ListSeparator, services.Select(s => s.Describe())), expected, explanation);
        }

        // L'étape Plan ne fait que réactiver un service désactivé dont elle connaît le démarrage d'origine : un service absent
        // ne se répare pas seul. Le conseil ne promet rien d'autre.
        var disabled = broken.Where(s => s.IsDisabled).ToList();
        var left = disabled.Where(s => !DefaultServiceStart.ContainsKey(s.Name)).Select(s => s.Name).ToList();
        var repairable = disabled.Count > left.Count;
        var offer = repairable
            ? AdviceTexts.OfferText(
                context,
                T(" MAUS peut aussi réactiver ceux qui sont désactivés."),
                withoutRights: T(" MAUS peut aussi réactiver ceux qui sont désactivés, une fois l'audit relancé avec les droits administrateur."))
            : string.Empty;
        if (offer.Length > 0 && left.Count > 0)
        {
            offer += T(" Il ne touche pas à {0}.", string.Join(", ", left));
        }

        var refusable = disabled.Where(s => IsProtectedService(s.Name)).Select(s => s.Name).ToList();
        if (offer.Length > 0 && refusable.Count > 0)
        {
            offer += WindowsMayRefuse(string.Join(T(" et "), refusable));
        }

        var severity = broken.Select(severityOf).Max();
        var deviation = check.Deviation(string.Join(ListSeparator, broken.Select(s => s.Describe())), expected, explanation, advice + offer, severity);

        return deviation with { Fixable = deviation.Fixable && repairable };
    }

    private static Finding DetectWsus(IRegistryReader registry, bool managed)
    {
        var explanation = T("Un PC personnel reçoit ses mises à jour directement des serveurs de Microsoft. Certains scripts détournent Windows Update " +
            "vers un serveur d'entreprise (WSUS) inexistant pour bloquer toutes les mises à jour, y compris celles de sécurité.");
        var expected = T("serveurs de Microsoft");
        var advice = T("Retirer ce serveur imposé pour que Windows reçoive de nouveau ses mises à jour de Microsoft.");
        var names = AdviceTexts.InRegistry("WUServer", "WUStatusServer", "DoNotConnectToWindowsUpdateInternetLocations", "UseWUServer");
        var server = registry.GetString(Hklm, WuPolicyKey, "WUServer");
        var statusServer = registry.GetString(Hklm, WuPolicyKey, "WUStatusServer");
        var noInternet = registry.GetDword(Hklm, WuPolicyKey, "DoNotConnectToWindowsUpdateInternetLocations") == 1;
        var useServer = registry.GetDword(Hklm, WuAuPolicyKey, "UseWUServer") == 1;

        var traces = new List<string>();
        if (IsSet(server))
        {
            traces.Add($"WUServer = {server}");
        }

        if (IsSet(statusServer) && !string.Equals(statusServer, server, StringComparison.OrdinalIgnoreCase))
        {
            traces.Add($"WUStatusServer = {statusServer}");
        }

        if (noInternet)
        {
            traces.Add("DoNotConnectToWindowsUpdateInternetLocations = 1");
        }

        if (!useServer && traces.Count == 0)
        {
            return WsusCheck.Compliant(expected, expected, explanation);
        }

        // Un service informatique choisit un vrai serveur : une adresse vide, ou celle de ce PC, se juge comme sur un PC personnel.
        if (managed && !IsNoRealServer(server, useServer))
        {
            return WsusCheck.Neutral(
                useServer && IsSet(server) ? T("serveur de l'organisation : {0}", server) : Join(traces),
                expected,
                T("Sur un PC géré, un serveur de mises à jour d'entreprise (WSUS) est normal : il est choisi par votre service informatique."));
        }

        if (managed)
        {
            explanation = NoRealServerNote;
            advice = T("Voyez avec votre service informatique : MAUS n'applique aucune correction sur un PC géré.");
        }

        if (useServer)
        {
            return WsusCheck.Deviation(
                IsSet(server) ? T("serveur imposé : {0}", server) : T("UseWUServer = 1 sans adresse de serveur"),
                expected,
                explanation + names,
                advice) with { Fixable = !managed };
        }

        return WsusCheck.Deviation(
            T("valeurs résiduelles : {0}", Join(traces)),
            expected,
            T("Ces valeurs ne sont pas actives seules (UseWUServer est absent), mais ce sont des traces d'un blocage de Windows Update. ") + explanation + names,
            managed ? advice : T("Retirer ces restes d'un ancien réglage : seuls, ils sont inactifs."),
            Severity.Medium);
    }

    /// <summary>Serveur de mises à jour en service sans adresse, ou dont l'adresse, en service ou non, est celle de ce PC ou ne nomme aucun serveur.</summary>
    internal static bool IsNoRealServer(string? server, bool useServer) =>
        IsSet(server) ? UpdateServerAddress.IsThisPc(server) || UpdateServerAddress.NamesNoServer(server) : useServer;

    /// <summary>L'explication de ce cas sur un PC géré, la même dans les Modules 1 et 3.</summary>
    internal static string NoRealServerNote => T("Sur ce PC, l'adresse du serveur de mises à jour est vide, ou c'est celle du PC lui-même. Un serveur choisi par l'organisation serait normal sur un PC géré, " +
        "mais certains scripts font ce réglage pour bloquer toutes les mises à jour, y compris celles de sécurité.");

    /// <summary>PC géré : fin de pause plus lointaine que ce que Paramètres permet, avec un jour de marge.</summary>
    private static bool IsLongPause(DateTimeOffset until, DateTimeOffset now) => until > now.AddDays(MaxPauseDays + 1);

    /// <summary>
    /// PC géré : ce module signale cette pause en cours, car elle est longue ou la durée permise a été allongée. Une courte pause n'est chez
    /// lui qu'une information, alors que le Module 3 la signale.
    /// </summary>
    internal static bool ReportsPause(IRegistryReader registry, DateTimeOffset until, DateTimeOffset now) =>
        IsLongPause(until, now) || registry.GetDword(Hklm, WuUxSettingsKey, "FlightSettingsMaxPauseDays") > MaxPauseDays;

    /// <summary>Une pause en cours : sa fin, et sa durée en jours entiers, du début à la fin.</summary>
    internal sealed record UpdatePause(DateTimeOffset Until, int Days)
    {
        /// <summary>Cinq semaines au plus : information. Jusqu'à six mois : orange. Au-delà : rouge. Vaut pour les Modules 1 et 3, hors PC géré.</summary>
        public Severity Severity => Days > VeryLongPauseDays ? Severity.High : Days > MaxPauseDays ? Severity.Medium : Severity.Info;
    }

    /// <summary>La pause en cours, ou <c>null</c>. Un début absent, illisible ou à venir ne compte pas : la durée part alors de maintenant.</summary>
    internal static UpdatePause? ReadPause(IRegistryReader registry, DateTimeOffset now)
    {
        var running = PauseStartValues.Zip(PauseEndValues, (start, end) => (Start: Read(start), End: Read(end))).Where(p => p.End > now).ToList();
        if (running.Count == 0)
        {
            return null;
        }

        var until = running.Max(p => p.End!.Value);
        var since = running.Min(p => p.Start is { } start && start < now ? start : now);
        return new UpdatePause(until, (int)(until - since).TotalDays);

        DateTimeOffset? Read(string name) => M03Updates.UpdateParsers.ParseIsoDate(registry.GetString(Hklm, WuUxSettingsKey, name));
    }

    /// <summary>La première date de fin de pause qui ne se lit pas ; <c>null</c> sinon. À regarder quand aucune pause en cours n'est lue : une date passée, à côté, ne dit rien de celle-ci.</summary>
    internal static string? UnreadablePauseEnd(IRegistryReader registry) =>
        ReadPauseEnds(registry).Find(end => M03Updates.UpdateParsers.ParseIsoDate(end) is null);

    /// <summary>Pourquoi cette pause est signalée, la même phrase dans les Modules 1 et 3 ; vide pour une pause de cinq semaines au plus.</summary>
    internal static string PauseReason(Severity severity) => severity switch
    {
        Severity.High => T("Cette pause dépasse six mois, et ce n'est vraiment pas prudent : les correctifs de sécurité de Windows n'arrivent plus.") + " ",
        Severity.Medium => T("Ce n'est pas grave en soi, mais cette pause dépasse 5 semaines : les correctifs de sécurité publiés chaque mois attendent qu'elle se termine.") + " ",
        _ => string.Empty,
    };

    /// <summary>Le conseil pour une pause de plus de six mois, le même dans les Modules 1 et 3.</summary>
    internal static string VeryLongPauseAdvice => T("Reprenez les mises à jour maintenant, dans Paramètres > Windows Update, sans attendre la fin de la pause.");

    /// <summary>Ce que MAUS dit d'une pause de cinq semaines au plus, dans les Modules 1 et 3.</summary>
    internal static string ShortPauseNote => T("Les mises à jour ont été suspendues depuis Paramètres : Windows les reprendra seul à la date indiquée.");

    /// <inheritdoc cref="ShortPauseNote"/>
    internal static string ShortPauseAdvice => T("Pensez à reprendre les mises à jour plus tôt si un correctif de sécurité important est annoncé.");

    private static Finding DetectUpdatePause(AuditContext context)
    {
        var explanation = T("Paramètres > Windows Update permet de suspendre les mises à jour 5 semaines au plus. " +
            "Certains outils repoussent cette limite de plusieurs années : le PC ne reçoit alors plus aucun correctif de sécurité.");
        var expected = T("aucune pause, ou 5 semaines au plus");
        var advice = T("Reprendre les mises à jour dans Paramètres > Windows Update, et revenir à une pause de 5 semaines au plus.");
        var names = AdviceTexts.InRegistry("FlightSettingsMaxPauseDays");
        var maxDays = context.Registry.GetDword(Hklm, WuUxSettingsKey, "FlightSettingsMaxPauseDays");

        var expiries = ReadPauseEnds(context.Registry);

        // Un PC géré garde sa règle : rouge dès que la pause ou la durée permise dépasse 5 semaines.
        var managed = context.Hardware.IsManaged;
        var pause = ReadPause(context.Registry, context.Now);
        var severity = pause is null ? Severity.Info
            : !managed ? pause.Severity
            : IsLongPause(pause.Until, context.Now) ? Severity.High : Severity.Info;
        if (!managed)
        {
            explanation = PauseReason(severity) + explanation;
            advice = severity == Severity.High ? VeryLongPauseAdvice : advice;
        }

        if (maxDays > MaxPauseDays)
        {
            // Sans date de fin à venir, rien n'est en pause : il n'y a rien à reprendre, comme le dit aussi la correction. Une pause de cinq
            // semaines au plus n'est pas à reprendre non plus : seule la durée permise est à remettre.
            // Seule une pause de plus de six mois est rouge : une durée permise plus longue, à elle seule, ne retient aucun correctif.
            var limit = pause is not null && (managed || severity > Severity.Info) ? advice : T("Remettre la durée de pause prévue par Windows : 5 semaines au plus.");
            return PauseCheck.Deviation(T("durée maximale de pause portée à {0} jours", maxDays), expected, explanation + names, limit,
                managed || severity == Severity.High ? Severity.High : Severity.Medium);
        }

        if (expiries.Count == 0)
        {
            return PauseCheck.Compliant(T("aucune pause"), expected, explanation);
        }

        if (pause is null && UnreadablePauseEnd(context.Registry) is { } unreadable)
        {
            return PauseCheck.Unknown(T("Date de fin de pause illisible : {0}", unreadable));
        }

        if (pause is null)
        {
            return PauseCheck.Compliant(T("aucune pause en cours"), expected, explanation);
        }

        // Date courte dans la langue de MAUS (04/10/2026 en français, 10/4/2026 en anglais) : jamais un format figé.
        var date = pause.Until.ToOffset(context.Now.Offset).ToString("d", Culture);
        if (severity > Severity.Info)
        {
            return PauseCheck.Deviation(T("en pause jusqu'au {0}", date), expected, explanation + AdviceTexts.InRegistry(PauseEndValues), advice, severity);
        }

        return PauseCheck.Neutral(
            T("en pause jusqu'au {0}", date),
            expected,
            ShortPauseNote,
            ShortPauseAdvice,
            PauseCheck.SettingsPage);
    }

    /// <summary>Les dates de fin de pause que lit aussi le Module 3.</summary>
    private static List<string> ReadPauseEnds(IRegistryReader registry) =>
        PauseEndValues.Select(name => registry.GetString(Hklm, WuUxSettingsKey, name)).OfType<string>().Where(IsSet).ToList();

    /// <summary>La date de fin la plus lointaine fait foi ; <c>null</c> si aucune ne se lit.</summary>
    private static DateTimeOffset? LatestPauseEnd(IEnumerable<string> expiries) => expiries.Select(M03Updates.UpdateParsers.ParseIsoDate).Max();

    private static Finding DetectTargetVersion(AuditContext context)
    {
        var registry = context.Registry;

        // Mise à jour d'office 60 jours après la fin de prise en charge : https://learn.microsoft.com/windows/deployment/update/waas-wufb-group-policy
        // « Si le PC est compatible » est une prudence de MAUS, pas une phrase de la page.
        var explanation = T("Cette stratégie bloque Windows sur une version précise et empêche les mises à jour de fonctionnalités. " +
            "Quand cette version n'est plus prise en charge, les correctifs de sécurité s'arrêtent ; d'après Microsoft, Windows passe ensuite de lui-même à une version plus récente, 60 jours après, si le PC est compatible.");
        var expected = T("non figée");
        var names = AdviceTexts.InRegistry("TargetReleaseVersion", "TargetReleaseVersionInfo", "ProductVersion");
        var enabled = registry.GetDword(Hklm, WuPolicyKey, "TargetReleaseVersion") == 1;
        var version = registry.GetString(Hklm, WuPolicyKey, "TargetReleaseVersionInfo");
        var product = registry.GetString(Hklm, WuPolicyKey, "ProductVersion");
        if (!enabled && !IsSet(version) && !IsSet(product))
        {
            return TargetVersionCheck.Compliant(expected, expected, explanation);
        }

        var label = string.Join(" ", new[] { product, version }.Where(IsSet));
        if (label.Length == 0)
        {
            label = T("version non précisée");
        }

        if (context.Hardware.IsManaged)
        {
            return TargetVersionCheck.Neutral(
                T("figée sur {0}", label),
                expected,
                T("Sur un PC géré, figer la version de Windows est un choix courant du service informatique, qui la fait évoluer lui-même."));
        }

        // Comme pour les stratégies du catalogue : la première phrase, seule montrée par la carte de l'accueil, dit déjà qui peut le retirer.
        var advice = PolicyRemovalAdvice(context);
        return enabled
            ? TargetVersionCheck.Deviation(T("figée sur {0}", label), expected, explanation + names, advice + " " + T("Une fois ce réglage retiré, Windows peut passer aux versions prises en charge."))
            : TargetVersionCheck.Deviation(T("valeurs inactives : {0}", label), expected, T("Ces valeurs sont inactives (TargetReleaseVersion n'est pas à 1), mais restent une trace de blocage. ") + explanation + names, advice, Severity.Low);
    }

    private static Finding DetectUpdateTasks(AuditContext context)
    {
        var explanation = T("Ces tâches planifiées lancent la recherche et l'installation des mises à jour en arrière-plan. " +
            "Désactivées, Windows ne vérifie plus seul la présence de correctifs.");
        var expected = T("tâches de recherche actives");
        var advice = T("Réactiver les tâches du dossier UpdateOrchestrator dans le Planificateur de tâches.");
        var tasks = context.Cim.Query(UpdateTasksQuery, CimScopes.TaskScheduler)
            .Select(row => new ScheduledTaskInfo(row.GetString("TaskName") ?? string.Empty, row.GetInt64("State") != M04Privacy.PrivacySystemChecks.TaskDisabled))
            .ToList();
        if (tasks.Count == 0)
        {
            // Sans droits administrateur, ce dossier protégé paraît vide.
            if (!context.IsElevated)
            {
                return UpdateTasksCheck.AdminRequired();
            }

            // Le dossier n'est dit vide que si Windows donne bien ses autres tâches.
            context.Cim.QueryNeverEmpty(AllTasksQuery, CimScopes.TaskScheduler);
            return UpdateTasksCheck.Deviation(T("aucune tâche trouvée"), expected, explanation, advice);
        }

        // Sans droits, la liste peut être partielle : seule une tâche de recherche lue désactivée est sûre, et « toutes » ne se dit pas.
        var disabledScans = tasks.Where(t => !t.Enabled && ScanTasks.Contains(t.Name)).Select(t => t.Name).ToList();
        if (!context.IsElevated && disabledScans.Count == 0)
        {
            return UpdateTasksCheck.AdminRequired();
        }

        var enabled = tasks.Count(t => t.Enabled);
        var allDisabled = enabled == 0 ? T("{0} tâche(s), toutes désactivées", tasks.Count) : null;
        if (allDisabled is not null && context.IsElevated)
        {
            return UpdateTasksCheck.Deviation(allDisabled, expected, explanation, advice);
        }

        if (disabledScans.Count > 0)
        {
            return UpdateTasksCheck.Deviation(T("désactivée(s) : {0}", Join(disabledScans)), expected, explanation, advice) with { FormerCurrent = allDisabled };
        }

        return UpdateTasksCheck.Compliant(T("{0} tâche(s) active(s) sur {1}", enabled, tasks.Count), expected, explanation);
    }
}
