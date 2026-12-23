using System.Globalization;
using System.Runtime.InteropServices;
using Maus.Core.Fixes;
using Maus.Core.Platform;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;
using static Maus.Core.Modules.M04Privacy.PrivacyFindings;
using static Maus.Core.Modules.M04Privacy.PrivacyKeys;

namespace Maus.Core.Modules.M04Privacy;

/// <summary>Contrôles du Module 4 par WMI et par l'inventaire des applications : service DiagTrack, tâches CEIP, pair-à-pair, Copilot et Recall.</summary>
internal static class PrivacySystemChecks
{
    /// <summary>Valeurs de <c>MSFT_ScheduledTask.State</c>.</summary>
    internal const long TaskDisabled = 1;

    /// <summary>Valeurs de <c>Win32_OptionalFeature.InstallState</c>.</summary>
    internal const long FeatureEnabled = 1;
    internal const long FeatureDisabled = 2;
    internal const long FeatureAbsent = 3;

    /// <summary>Valeurs de <c>DownloadModeProvider</c> pour un mode imposé : stratégie, gestion à distance.</summary>
    private const long PolicyProvider = 5;
    private const long RemoteManagementProvider = 7;

    /// <summary>Mesure interne du constat M04.delivery-optimization : le mode lu.</summary>
    internal const string DownloadModeMeasure = "download-mode";

    private static string DiagTrackExplanation => T("Le service « Expériences des utilisateurs connectés et télémétrie » (DiagTrack) gère l'envoi des événements et journaux de diagnostic. " +
        "Le désactiver doit couper cet envoi, mais MAUS ne l'a pas vérifié ; comme au niveau 0, les informations d'échec des mises à jour ne partent plus.");

    private static string DiagTrackAdvice => T("Option avancée, que MAUS ne règle pas à votre place : le service se désactive dans l'application Services de Windows (tapez « services » dans le menu Démarrer). Microsoft ne recevra alors plus les informations d'échec de Windows Update (voir Module 3).");

    private static readonly string[] CeipTasks = ["Consolidator", "UsbCeip"];

    /// <summary>DiagTrack (« Expériences des utilisateurs connectés et télémétrie ») : automatique et démarré par défaut ; sa coupure est une option avancée.</summary>
    public static Finding DiagTrack(ICimReader cim, IRegistryReader registry)
    {
        const string id = "M04.diagtrack";
        var title = T("Service de télémétrie DiagTrack (option avancée)");
        return Guard(id, title, Diagnostic, () =>
        {
            var service = FirstRow(cim.Query(DiagTrackQuery));
            if (service is null && registry.IsServiceRegistered("DiagTrack"))
            {
                return Finding.Unknown(id, title, T("Ce service existe sur ce PC, mais Windows n'a pas donné son état."), Diagnostic);
            }

            if (service is null)
            {
                return Choice(id, title, Diagnostic, true, T("service absent"), T("désactivé (option avancée)"), DiagTrackExplanation, DiagTrackAdvice);
            }

            var startMode = service.GetString("StartMode");
            var disabled = string.Equals(startMode, "Disabled", StringComparison.OrdinalIgnoreCase);
            var current = $"{DescribeStartMode(startMode)}, {DescribeServiceState(service.GetString("State"))}";
            return InformationOnly(Choice(id, title, Diagnostic, disabled, current, T("désactivé (option avancée)"), DiagTrackExplanation, DiagTrackAdvice));
        });
    }

    /// <summary>Réglage sans correction dans MAUS : l'état par défaut de Windows reste une simple information, pas un écart à traiter.</summary>
    private static Finding InformationOnly(Finding finding) =>
        finding.Status == FindingStatus.Ok ? finding : finding with { Status = FindingStatus.Info, Severity = Severity.Info, Fixable = false };

    /// <summary>Tâches <c>Consolidator</c> et <c>UsbCeip</c> du programme d'amélioration de l'expérience utilisateur.</summary>
    public static Finding CeipTasksState(ICimReader cim)
    {
        const string id = "M04.ceip-tasks";
        var title = T("Tâches du programme d'amélioration (CEIP)");
        return Guard(id, title, Diagnostic, () =>
        {
            var rows = cim.Query(CeipTasksQuery, TaskSchedulerScope);
            if (rows.Count == 0)
            {
                // Le dossier n'est dit vide que si Windows donne bien ses autres tâches (même règle qu'au Module 1).
                cim.QueryNeverEmpty(M01Audit.RiskyChangesAuditModule.AllTasksQuery, TaskSchedulerScope);
            }

            var tasks = rows
                .Select(row => (Name: row.GetString("TaskName") ?? string.Empty, State: row.GetInt64("State")))
                .Where(task => CeipTasks.Contains(task.Name, StringComparer.OrdinalIgnoreCase))
                .ToList();
            var current = tasks.Count == 0
                ? T("tâches absentes")
                : string.Join(ListSeparator, tasks.Select(task => T("{0} : {1}", task.Name, DescribeTaskState(task.State))));
            return InformationOnly(Choice(id, title, Diagnostic, tasks.All(task => task.State == TaskDisabled), current, T("désactivées"),
                T("Les tâches planifiées Consolidator et UsbCeip rassemblent et envoient à Microsoft des statistiques d'utilisation du PC et des périphériques USB."),
                T("Désactiver les deux tâches dans le Planificateur de tâches (Microsoft > Windows > Customer Experience Improvement Program). La tâche Appraiser est conservée.")));
        });
    }

    /// <summary>
    /// Mode de l'optimisation de la distribution, lu comme <c>Get-DOConfig</c> (classe WMI <c>MSFT_DeliveryOptimizationConfig</c>),
    /// avec repli sur la stratégie puis sur la configuration locale. « Corrigeable » comme le Plan : la stratégie n'est posée que sur
    /// Pro et plus, et le mode 1 (PC du réseau local, un choix valable) n'est pas pré-coché.
    /// </summary>
    /// <param name="personalPc">PC lu comme non géré par une organisation : aucun service informatique à qui s'adresser.</param>
    public static Finding DeliveryOptimization(ICimReader cim, IRegistryReader registry, WindowsInfo windows, bool personalPc = false)
    {
        const string id = "M04.delivery-optimization";
        var title = T("Partage des mises à jour avec d'autres PC (pair-à-pair)");
        return Guard(id, title, Downloads, () =>
        {
            var (mode, source, imposed, denied) = ReadDeliveryOptimizationMode(cim, registry);
            if (mode is null)
            {
                return denied
                    ? Finding.AdminRequired(id, title, Downloads)
                    : Finding.Unknown(id, title, T("Le mode de l'optimisation de la distribution n'a pas pu être lu."), Downloads);
            }

            var current = DescribeDownloadMode(mode.Value) + (source is null ? string.Empty : $" ({source})");
            var finding = Choice(id, title, Downloads, mode is 0 or 99, current, T("0 : téléchargement depuis Microsoft uniquement (HTTP)"),
                T("L'optimisation de la distribution peut télécharger des morceaux de mises à jour depuis d'autres PC et envoyer les vôtres en retour. " +
                "Si le partage est ouvert aux PC d'Internet, votre connexion sert aussi à des PC inconnus."),
                imposed ? ImposedDownloadModeAdvice(mode.Value, personalPc && windows.IsHomeEdition) : mode switch
                {
                    1 => T("Ce PC partage les mises à jour avec ceux de votre réseau local : gardez ce réglage si vous avez plusieurs PC à la maison. Sinon, coupez « Permettre les téléchargements à partir d'autres appareils » (le nom peut varier selon la version de Windows) dans Paramètres > Windows Update > Options avancées > Optimisation de la distribution."),
                    100 => ObsoleteDownloadModeAdvice,
                    _ => T("Couper « Permettre les téléchargements à partir d'autres appareils » (le nom peut varier selon la version de Windows) dans Paramètres > Windows Update > Options avancées > Optimisation de la distribution, " +
                         "ou le limiter aux PC du réseau local si vous avez plusieurs PC."),
                },
                // Le conseil renvoie vers Paramètres, sauf pour le mode 100 (contournement) et pour un réglage imposé, que Paramètres ne change pas.
                imposed || mode == 100 ? null : DeliveryOptimizationPage);

            // Mesure interne : le plan relit le mode ici, jamais dans le texte affiché.
            return finding with
            {
                Measures = new Dictionary<string, double> { [DownloadModeMeasure] = mode.Value },
                Fixable = finding.Fixable && mode != 1 && !windows.IsHomeEdition,
            };
        });
    }

    /// <summary>Conseil pour un mode imposé (stratégie ou gestion à distance) : il ne renvoie pas vers un interrupteur que la personne ne peut pas changer.</summary>
    private static string ImposedDownloadModeAdvice(long mode, bool personalHome) => mode switch
    {
        1 => T("Ce PC partage les mises à jour avec ceux de votre réseau local : gardez ce réglage si vous avez plusieurs PC à la maison."),
        100 => ObsoleteDownloadModeAdvice,
        _ => T("Recommandé : des mises à jour téléchargées depuis Microsoft, ou partagées seulement avec les PC de votre réseau local."),
    } + (personalHome
        // Windows Famille : MAUS n'y pose pas cette stratégie, et Windows n'y fournit pas l'Éditeur de stratégie de groupe.
        ? T(" Ce réglage est imposé à Windows : il ne se change pas dans Paramètres, et MAUS ne le corrige pas sur Windows Famille. Un logiciel ou un script de réglage a pu le poser : si vous savez lequel, retirez ce réglage avec lui. Sinon, un technicien peut vous aider.")
        : T(" Ce réglage est imposé à Windows : il ne se change pas dans Paramètres. Sur un PC géré par une entreprise ou une école, voyez avec son service informatique."));

    private static string ObsoleteDownloadModeAdvice => T("Ce réglage ancien (« contournement ») est obsolète. Recommandé : des mises à jour téléchargées depuis Microsoft uniquement, sans échange avec d'autres PC.");

    public static string DescribeDownloadMode(long mode) => mode switch
    {
        0 => T("0 : HTTP seul, sans pair-à-pair"),
        1 => T("1 : PC du réseau local"),
        2 => T("2 : groupe de PC"),
        3 => T("3 : PC du réseau local et d'Internet"),
        99 => T("99 : simple, sans pair-à-pair"),
        100 => T("100 : contournement (obsolète)"),
        _ => T("{0} : valeur inconnue", mode.ToString(CultureInfo.InvariantCulture)),
    };

    /// <summary>
    /// L'app Copilot se désinstalle au choix depuis Paramètres ; MAUS ne la retire pas lui-même : la seule stratégie officielle
    /// (<c>RemoveMicrosoftCopilotApp</c>, Policy CSP WindowsAI) ne vise pas l'édition Famille (la page se contredit pour Pro, lue le 22/12/2026), et
    /// <c>TurnOffWindowsCopilot</c> est dépréciée et ne vise pas la nouvelle application (Microsoft Learn).
    /// Microsoft 365 Copilot (<c>Microsoft.MicrosoftOfficeHub</c>) n'est jamais concernée.
    /// </summary>
    public static Finding Copilot(IPackageInventory packages)
    {
        const string id = "M04.copilot";
        var title = T("Application Copilot");
        return Guard(id, title, Ai, () =>
        {
            InstalledPackage? copilot;
            try
            {
                copilot = packages.GetUserPackages().FirstOrDefault(p => p.Name.Equals(CopilotPackage, StringComparison.OrdinalIgnoreCase));
            }
            catch (COMException)
            {
                return Finding.Unknown(id, title, T("L'inventaire des applications n'a pas pu être lu."), Ai);
            }

            var explanation = T("Copilot est l'assistant d'IA de Microsoft. Windows fonctionne très bien sans lui. " +
                "L'application Microsoft 365 Copilot (Office) est une autre application, non concernée ici.");
            return copilot is null
                ? new Finding
                {
                    Id = id,
                    Title = title,
                    Category = Ai,
                    Status = FindingStatus.Ok,
                    Severity = Severity.Info,
                    Current = T("non installée"),
                    Expected = T("au choix : conservée ou désinstallée"),
                    Explanation = explanation,
                    ReadInProfile = true,
                }
                : Info(id, title, Ai, T("installée (version {0})", copilot.Version), T("au choix : conservée ou désinstallée"), explanation,
                    T("Si vous n'utilisez pas Copilot, désinstallez-la dans Paramètres > Applications > Applications installées ; elle se réinstalle depuis le Microsoft Store. " +
                    "MAUS ne la retire pas lui-même : la stratégie prévue par Microsoft pour cela ne vise pas l'édition Famille."),
                    settingsPage: "ms-settings:appsfeatures") with { ReadInProfile = true };
        });
    }

    /// <summary>
    /// Recall n'existe que sur les PC Copilot+ et ne capture rien sans consentement : son sort est laissé au choix de l'utilisateur.
    /// Sur Pro et plus, MAUS peut poser la stratégie <c>DisableAIDataAnalysis</c> (Policy CSP WindowsAI) ; sur Famille, Paramètres.
    /// </summary>
    public static Finding Recall(ICimReader cim, IRegistryReader registry, WindowsInfo windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        const string id = "M04.recall";
        var title = T("Recall (instantanés de l'écran)");
        return Guard(id, title, Ai, () =>
        {
            var feature = cim.QueryNeverEmpty(RecallQuery).FirstOrDefault(row => string.Equals(row.GetString("Name"), "Recall", StringComparison.OrdinalIgnoreCase));
            var expected = T("au choix : utilisé ou bloqué");
            if (feature is null)
            {
                return Inactive(T("non disponible sur ce PC"),
                    T("Recall n'existe que sur les PC Copilot+ (processeur neuronal de 40 TOPS, 16 Go de mémoire, 256 Go de stockage, chiffrement du disque). Il n'y a rien à régler ici."));
            }

            var state = feature.GetInt64("InstallState");
            if (state is FeatureDisabled or FeatureAbsent)
            {
                return Inactive(state == FeatureDisabled ? T("désactivé") : T("retiré"), T("La fonction Recall n'est pas active sur ce PC."));
            }

            if (state != FeatureEnabled)
            {
                return Finding.Unknown(id, title, T("L'état de la fonction Recall n'a pas pu être déterminé."), Ai);
            }

            var blocked = registry.GetDword(RegistryHive.LocalMachine, WindowsAiPolicy, "AllowRecallEnablement") == 0
                || registry.GetDword(RegistryHive.LocalMachine, WindowsAiPolicy, "DisableAIDataAnalysis") == 1;
            var blockedInProfile = registry.GetDword(RegistryHive.CurrentUser, WindowsAiPolicy, "DisableAIDataAnalysis") == 1;
            if (blocked || blockedInProfile)
            {
                return Inactive(T("installé, instantanés bloqués par stratégie"), T("Recall est présent, mais les stratégies de Windows l'empêchent d'enregistrer des instantanés.")) with
                {
                    // Bloqué dans ce seul profil : pour le reste du PC, Recall est installé et chacun décide.
                    ReadInProfile = !blocked,
                    WithoutProfile = blocked ? null : NotBlocked(),
                };
            }

            return NotBlocked();

            Finding NotBlocked() => Info(id, title, Ai, T("installé, activation au choix"), expected,
                T("Recall enregistre régulièrement des instantanés de l'écran pour vous permettre de retrouver ce que vous avez vu. Il ne capture rien sans votre accord.")
                    + (windows.IsHomeEdition ? string.Empty : AdviceTexts.InRegistry("DisableAIDataAnalysis")),
                T("Si vous n'utilisez pas Recall (« Retrouver » en français), arrêtez l'enregistrement des instantanés dans Paramètres > Confidentialité et sécurité > Retrouver et instantanés."),
                fixable: !windows.IsHomeEdition);

            Finding Inactive(string current, string explanation) => new()
            {
                Id = id,
                Title = title,
                Category = Ai,
                Status = FindingStatus.Ok,
                Severity = Severity.Info,
                Current = current,
                Expected = expected,
                Explanation = explanation,
            };
        });
    }

    /// <summary>
    /// Mode lu par WMI, sinon dans le registre ; <c>Imposed</c> : posé par une stratégie ou une gestion à distance ; <c>Denied</c> signale un
    /// refus d'accès WMI sans repli possible.
    /// </summary>
    private static (long? Mode, string? Source, bool Imposed, bool Denied) ReadDeliveryOptimizationMode(ICimReader cim, IRegistryReader registry)
    {
        var denied = false;
        try
        {
            var config = FirstRow(cim.Query(DeliveryOptimizationQuery, DeliveryOptimizationScope));
            if (config?.GetInt64("DownloadMode") is { } mode)
            {
                var provider = config.GetInt64("DownloadModeProvider");
                return (mode, DescribeProvider(provider), provider is PolicyProvider or RemoteManagementProvider, false);
            }
        }
        catch (MausAccessDeniedException)
        {
            denied = true;
        }
        catch (DataSourceUnavailableException)
        {
            // Service absent ou classe WMI indisponible : repli sur le registre ci-dessous.
        }

        if (registry.GetDword(RegistryHive.LocalMachine, DeliveryOptimizationPolicy, "DODownloadMode") is { } policy)
        {
            return (policy, T("imposé par stratégie"), true, false);
        }

        if (registry.GetDword(RegistryHive.LocalMachine, DeliveryOptimizationConfig, "DODownloadMode") is { } local)
        {
            return (local, null, false, false);
        }

        return (null, null, false, denied);
    }

    private static CimRow? FirstRow(IReadOnlyList<CimRow> rows) => rows.FirstOrNull();

    private static string? DescribeProvider(long? provider) => provider switch
    {
        PolicyProvider => T("imposé par stratégie"),
        RemoteManagementProvider => T("imposé par la gestion à distance"),
        8 => T("choisi dans Paramètres"),
        9 => T("réglé par un administrateur"),
        99 => T("réglage par défaut"),
        _ => null,
    };

    private static string DescribeTaskState(long? state) => state switch
    {
        TaskDisabled => T("désactivée"),
        2 => T("en file d'attente"),
        3 => T("prête"),
        4 => T("en cours d'exécution"),
        _ => T("état inconnu"),
    };

    private static string DescribeStartMode(string? startMode) => startMode?.ToUpperInvariant() switch
    {
        "AUTO" => T("démarrage automatique"),
        "MANUAL" => T("démarrage manuel"),
        "DISABLED" => T("désactivé"),
        "BOOT" or "SYSTEM" => T("démarrage système"),
        _ => T("démarrage inconnu"),
    };

    private static string DescribeServiceState(string? state) => state?.ToUpperInvariant() switch
    {
        "RUNNING" => T("en cours d'exécution"),
        "STOPPED" => T("arrêté"),
        "START PENDING" => T("en cours de démarrage"),
        "STOP PENDING" => T("en cours d'arrêt"),
        "PAUSED" => T("en pause"),
        _ => T("état inconnu"),
    };
}
