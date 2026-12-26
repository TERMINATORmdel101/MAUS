using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Maus.Core.Fixes;
using Maus.Core.Modules.M03Updates;
using Maus.Core.Modules.M11Health;
using Maus.Core.Platform;
using Maus.Core.Workshop;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M02Repair;

/// <summary>
/// Module 2 — Réparation de Windows. En V0.1 (audit seul), le module lit les signaux de santé : 30 jours de journaux
/// (erreurs matérielles WHEA, écrans bleus, arrêts brutaux, disque), test mémoire, indice de fiabilité, prérequis des
/// réparations (redémarrage en attente, espace libre), état de WMI et du magasin des composants (DISM /CheckHealth).
/// La réparation DISM puis SFC est lancée par l'interface, dans une console visible, avec l'accord de l'utilisateur.
/// </summary>
public sealed partial class WindowsHealthModule : IAuditModule
{
    internal const string WheaProvider = "Microsoft-Windows-WHEA-Logger";
    internal const string KernelPowerProvider = "Microsoft-Windows-Kernel-Power";
    internal const string WerProvider = "Microsoft-Windows-WER-SystemErrorReporting";
    internal const string VolmgrProvider = "volmgr";
    internal const string DiskProvider = "disk";
    internal const string NtfsProvider = "Ntfs";
    internal const string AhciProvider = "storahci";
    internal const string NvmeProvider = "stornvme";
    internal const string MemoryDiagnosticsProvider = "Microsoft-Windows-MemoryDiagnostics-Results";

    internal const string CbsRebootPendingKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending";
    internal const string WindowsUpdateRebootKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired";
    internal const string SessionManagerKey = @"SYSTEM\CurrentControlSet\Control\Session Manager";

    internal const string WmiProbeQuery = "SELECT Caption FROM Win32_OperatingSystem";

    /// <summary>Paramètres > Système > Stockage > Recommandations de nettoyage (Microsoft Learn, « Launch Windows Settings »).</summary>
    internal const string StorageRecommendationsPage = "ms-settings:storagerecommendations";

    /// <summary>Paramètres > Système > Récupération (même source).</summary>
    internal const string RecoveryPage = "ms-settings:recovery";

    internal const int LookbackDays = 30;
    internal const int MemoryTestLookbackDays = 90;
    internal const int ReliabilityLookbackDays = 7;
    internal const long MinimumFreeBytes = 20L * 1024 * 1024 * 1024;
    internal const double MinimumStabilityIndex = 5.0;
    internal const int BlueScreensProblem = 3;

    /// <summary>Erreurs corrigées à partir desquelles le constat passe en orange sans erreur grave ni écran bleu (choisi par MAUS, voir ThresholdNotes).</summary>
    internal const int WheaCorrectedWarningCount = 2;

    /// <summary>Texte de Windows pour ces événements (Get-WinEvent -ListProvider) : « erreur matérielle irrécupérable ».</summary>
    internal static readonly int[] WheaFatalIds = [1, 16, 18, 20, 22, 24, 26, 29, 40, 42, 44, 46, 48];

    /// <summary>Texte de Windows pour ces événements (même source) : « erreur matérielle corrigée ».</summary>
    internal static readonly int[] WheaCorrectedIds = [2, 17, 19, 21, 23, 25, 27, 28, 41, 43, 45, 47, 49];

    /// <summary>
    /// Erreurs, graves ou corrigées, de la liaison avec les cartes et les SSD, reconnues à leur numéro : Windows nomme le PCI Express
    /// pour 16, 17, 40 et 41, le bus ou un périphérique PCI pour les autres (même source que les deux listes ci-dessus). Le nom du
    /// composant n'est écrit que dans le message, qui dépend de la langue de Windows et n'est pas toujours lu.
    /// </summary>
    internal static readonly int[] WheaPciIds = [16, 17, 24, 25, 26, 27, 40, 41, 42, 43, 44, 45];

    /// <summary>Erreurs, graves ou corrigées, dont Windows écrit le composant « mémoire » (même source que les listes ci-dessus).</summary>
    internal static readonly int[] WheaMemoryIds = [22, 23, 46, 47, 48, 49];

    /// <summary>
    /// Texte de Windows pour ces événements (IoLogMsg.dll, le fichier de messages de la source « disk », lu le 22/12/2026) : « comporte un bloc
    /// défectueux » (7), « lors d'une opération de pagination » (51), « tentée à nouveau » (153), « a échoué en raison d'une erreur
    /// matérielle » (154). Le 11, « erreur du contrôleur », n'est pas compté : rien ne dit à partir de combien il compte.
    /// </summary>
    internal static readonly int[] DiskIds = [7, 51, 153, 154];

    /// <summary>Texte de Windows (même source) : « a prédit une défaillance. Faites immédiatement une sauvegarde de vos données et remplacez votre disque dur ».</summary>
    internal static readonly int[] DiskFailureIds = [52];

    /// <summary>
    /// Le disque n'a pas répondu à temps et Windows réinitialise la liaison. L'événement nomme le contrôleur, pas le disque
    /// (https://learn.microsoft.com/troubleshoot/windows-server/backup-and-storage/troubleshoot-data-corruption-and-disk-errors).
    /// D'autres sources, comme l'hyperviseur, emploient ce numéro pour autre chose : seuls les pilotes de stockage de Windows sont lus.
    /// </summary>
    internal static readonly int[] StorageResetIds = [129];

    /// <summary>Réinitialisations à partir desquelles le constat passe en orange (choisi par MAUS, voir ThresholdNotes) : une seule n'est qu'une information.</summary>
    internal const int StorageResetWarningCount = 2;

    /// <summary>Arrêts forcés au bouton à partir desquels le constat passe en orange (choisi par MAUS, voir ThresholdNotes) : un seul, sans autre signe, n'est qu'une information.</summary>
    internal const int ForcedShutdownWarningCount = 2;

    /// <summary>
    /// Code de l'écran d'arrêt que Windows réserve à l'appui long sur le bouton d'alimentation (Microsoft, « Bug Check 0x1C8:
    /// MANUALLY_INITIATED_POWER_BUTTON_HOLD ») : quelqu'un a éteint le PC, Windows n'a pas eu d'erreur.
    /// </summary>
    internal const long PowerButtonHoldCode = 0x1C8;

    private static string HardwareCategory => T("Stabilité matérielle");
    private static string CrashCategory => T("Plantages et arrêts");
    private static string DiskCategory => T("Disque");
    private static string PrerequisiteCategory => T("Prérequis des réparations");
    private static string GeneralCategory => T("État général");

    internal static readonly int[] KernelPowerIds = [41];

    /// <summary>
    /// Redémarrage après un écran bleu. Le code d'arrêt est en premier paramètre pour 1001, « Un vidage a été enregistré », et 1000, « L'intégralité
    /// du vidage n'a pas été enregistrée » ; 1006, « Aucun vidage mémoire n'a été enregistré », n'en porte aucun (texte et paramètres de Windows 11,
    /// werfault.exe, le fichier de messages de cette source, lu le 23/12/2026). Le français dit seulement « après une erreur » pour 1006 ; l'anglais
    /// commence les trois par « The computer has rebooted from a bugcheck » (copies du texte de ce fichier, lues le 23/12/2026 : celui de Windows 7,
    /// https://github.com/Belarus/OmegaT-Windows, et celui de Windows 11, https://detection-wiki-dev.pages.dev/microsoft-windows-wer-systemerrorreporting/).
    /// </summary>
    internal static readonly int[] WerIds = [1001, WerPartialDumpId, WerNoDumpId];
    private const int WerPartialDumpId = 1000;
    private const int WerNoDumpId = 1006;

    /// <summary>
    /// 46 : l'enregistrement des plantages n'a pas pu être préparé (https://learn.microsoft.com/troubleshoot/windows-client/performance/event-id-41-restart).
    /// 161 : le fichier de vidage n'a pas pu être créé (texte de Windows, IoLogMsg.dll). « Constaté » ne compte que le premier.
    /// </summary>
    private static readonly int[] VolmgrIds = [DumpNotReadyId, 161];
    private const int DumpNotReadyId = 46;
    private static readonly int[] NtfsIds = [55];
    private static readonly int[] MemoryHealthyIds = [1101, 1201];
    private static readonly int[] MemoryErrorIds = [1102, 1202];
    private static readonly int[] MemoryResultIds = [.. MemoryHealthyIds, .. MemoryErrorIds];

    /// <summary>Délai laissé à DISM pour lire l'indicateur d'altération.</summary>
    internal static readonly TimeSpan ImageHealthTimeout = TimeSpan.FromSeconds(45);

    private readonly string _windowsDirectory;
    private readonly IImageHealthChecker? _imageHealth;

    /// <summary>Lecture DISM par l'outil dism.exe (<see cref="DismCommandImageHealthChecker"/>).</summary>
    public WindowsHealthModule()
        : this(Environment.GetFolderPath(Environment.SpecialFolder.Windows), null)
    {
    }

    /// <summary>
    /// Dossier Windows (minidumps, lecteur système) et lecture DISM injectés pour les tests ; <c>null</c> : dism.exe, lancé
    /// par les commandes en lecture seule de l'audit.
    /// </summary>
    internal WindowsHealthModule(string windowsDirectory, IImageHealthChecker? imageHealth)
    {
        _windowsDirectory = string.IsNullOrEmpty(windowsDirectory) ? @"C:\Windows" : windowsDirectory;
        _imageHealth = imageHealth;
    }

    /// <summary>
    /// Erreurs WHEA graves et corrigées, en deux requêtes : le journal refuse une requête de plus de 21 identifiants
    /// (essai du 2/11/2026), et des centaines d'erreurs corrigées ne doivent pas masquer une erreur grave.
    /// </summary>
    internal static List<EventRecordInfo> QueryWhea(IEventLogReader logs, DateTime since, int maxEventsPerList, bool includeMessage = false) =>
    [
        .. logs.Query(SystemLogQuery.LogName, WheaProvider, WheaFatalIds, since, maxEventsPerList, includeMessage),
        .. logs.Query(SystemLogQuery.LogName, WheaProvider, WheaCorrectedIds, since, maxEventsPerList, includeMessage),
    ];

    public string Id => "M02";

    public string Title => T("Réparation de Windows");

    public int Order => 20;

    /// <summary>La lecture de l'indice de fiabilité par WMI peut être lente sur certains PC, et DISM a son propre délai (<see cref="ImageHealthTimeout"/>).</summary>
    public TimeSpan Timeout => TimeSpan.FromSeconds(180);

    private string SystemRoot => Path.GetPathRoot(_windowsDirectory) is { Length: > 0 } root ? root : @"C:\";

    internal static string VolumeQuery(string driveLetter) =>
        $"SELECT DriveLetter, DirtyBitSet FROM Win32_Volume WHERE DriveLetter = '{driveLetter}'";

    /// <summary>
    /// Mesures des 7 derniers jours seulement : la classe garde des centaines de relevés horaires, lents à tout lire.
    /// La date suit le format CIM (DMTF), en temps universel.
    /// </summary>
    internal static string ReliabilityQuery(DateTimeOffset now) =>
        "SELECT SystemStabilityIndex, TimeGenerated FROM Win32_ReliabilityStabilityMetrics WHERE TimeGenerated >= '"
        + now.UtcDateTime.AddDays(-ReliabilityLookbackDays).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
        + ".000000+000'";

    public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var now = context.Now.LocalDateTime;
        var since = now.AddDays(-LookbackDays);
        var logs = context.EventLogs;

        // Deux requêtes : des centaines d'erreurs corrigées ne doivent jamais masquer une erreur grave au-delà du plafond.
        var wheaFatal = SystemLogQuery.Run(logs, WheaProvider, WheaFatalIds, since);
        var wheaCorrected = SystemLogQuery.Run(logs, WheaProvider, WheaCorrectedIds, since);
        var kernelPower = SystemLogQuery.Run(logs, KernelPowerProvider, KernelPowerIds, since);
        var wer = SystemLogQuery.Run(logs, WerProvider, WerIds, since);
        var volmgr = SystemLogQuery.Run(logs, VolmgrProvider, VolmgrIds, since);
        var disk = SystemLogQuery.Run(logs, DiskProvider, DiskIds, since);

        // À part, comme les erreurs WHEA graves : des centaines de lectures relancées ne doivent pas masquer une panne annoncée.
        var diskFailure = SystemLogQuery.Run(logs, DiskProvider, DiskFailureIds, since);
        var ntfs = SystemLogQuery.Run(logs, NtfsProvider, NtfsIds, since);
        var ahci = SystemLogQuery.Run(logs, AhciProvider, StorageResetIds, since);
        var nvme = SystemLogQuery.Run(logs, NvmeProvider, StorageResetIds, since);
        var memory = SystemLogQuery.Run(logs, MemoryDiagnosticsProvider, MemoryResultIds, now.AddDays(-MemoryTestLookbackDays));
        cancellationToken.ThrowIfCancellationRequested();

        var coverage = SystemLogCoverage.Read(logs, now);
        var traces = Follow.CrashTimelineReader.ByCrash(kernelPower.Events.Concat(wer.Events));
        var crashes = CrashSummary.From(traces);

        // Mêmes nombres que les constats voisins, et un journal illisible ne donne pas « 0 ».
        int? blueScreens = kernelPower.Succeeded && wer.Succeeded ? crashes.BlueScreens : null;
        var shutdowns = UnexpectedShutdowns(traces);
        int? unexpectedShutdowns = kernelPower.Succeeded ? shutdowns.Count : null;

        var noFatalError = wheaFatal.Succeeded && wheaFatal.Events.Count == 0;
        var dumpsReady = volmgr.Succeeded && volmgr.Events.Count == 0;

        // Un seul écran d'arrêt, celui du bouton d'alimentation, et rien d'autre : le même geste que l'arrêt forcé isolé plus bas, noté cette
        // fois avec un code. L'accueil dit alors « rien à réparer » : l'audit n'en fait pas une panne.
        var isolatedButtonHold = noFatalError && dumpsReady && blueScreens == 1 && crashes.LatestCode == PowerButtonHoldCode && unexpectedShutdowns == 0
            && wheaCorrected.Succeeded && wheaCorrected.Events.Count == 0;
        var failures = isolatedButtonHold ? 0 : crashes.BlueScreens;

        // Ni erreur grave ni écran bleu, journaux lus : une erreur corrigée isolée n'est qu'une information.
        var noSevereCrash = noFatalError && blueScreens == 0;

        // Même limite que DetectWheaCorrected : une erreur corrigée isolée, dite « rien à faire », ne demande pas de test de la mémoire.
        var instability = wheaFatal.Events.Count > 0 || failures > 0 || wheaCorrected.Events.Count >= (noSevereCrash ? WheaCorrectedWarningCount : 1);

        // Plantages déjà comptés par un constat voisin : l'indice de fiabilité, qui les résume en partie, ne les recompte pas.
        // Un arrêt forcé isolé, simple information, ne compte pas : il ne doit pas excuser un indice bas. Si Windows n'a pas pu préparer ou
        // écrire l'enregistrement d'un plantage, l'arrêt a pu suivre un écran bleu sans code : il n'est pas isolé.
        var isolatedForcedShutdown = noSevereCrash && dumpsReady && IsOneForcedShutdown(shutdowns);
        var crashesCounted = wheaFatal.Events.Count > 0 || failures > 0 || (unexpectedShutdowns > 0 && !isolatedForcedShutdown);

        // WMI d'abord : s'il ne répond pas à une question simple, chaque autre lecture attendrait à son tour, et le module entier serait
        // perdu avec les journaux déjà lus. Une réponse refusée faute de droits, elle, est une réponse.
        var wmi = DetectWmi(context.Cim);
        var cim = wmi.Status is FindingStatus.Ok or FindingStatus.Unknown ? context.Cim : null;

        var findings = new List<Finding>
        {
            coverage.Qualify(DetectWheaFatal(wheaFatal), LookbackDays),
            coverage.Qualify(DetectWheaCorrected(wheaCorrected, noSevereCrash), LookbackDays),
            coverage.Qualify(DetectBlueScreens(crashes, shutdowns, kernelPower, wer, volmgr, isolatedButtonHold), LookbackDays),
            coverage.Qualify(DetectUnexpectedShutdowns(kernelPower, shutdowns, isolatedForcedShutdown), LookbackDays),
            coverage.Qualify(RecentEvents.Detect(context, cim, blueScreens, unexpectedShutdowns, HardwareCategory), LookbackDays),

            // Un test trouvé vaut quel que soit l'âge du journal ; « aucun test depuis 90 jours », non.
            memory.Events.Count > 0 ? DetectMemoryTest(memory, instability) : coverage.Qualify(DetectMemoryTest(memory, instability), MemoryTestLookbackDays),
            coverage.Qualify(DetectDiskErrors(disk, diskFailure, ntfs, cim), LookbackDays),
            coverage.Qualify(DetectStorageResets(ahci, nvme), LookbackDays),
            DetectDirtyVolume(context, cim),
            DetectPendingReboot(context.Registry),
            DetectFreeSpace(context.Files),
            DetectReliability(cim, context.Now, crashesCounted),
            wmi,
            DetectComponentStore(context.IsElevated, _imageHealth ?? new DismCommandImageHealthChecker(context.Commands)),
            DetectMinidumps(context.Files),
        };

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private static Finding DetectWheaFatal(SystemLogQuery whea)
    {
        const string id = "M02.whea-fatal";
        var title = T("Erreurs matérielles graves (WHEA)");
        if (SystemLogQuery.FirstFailure(id, title, HardwareCategory, whea) is { } failure)
        {
            return failure;
        }

        var events = whea.Events.Where(e => WheaFatalIds.Contains(e.Id)).ToList();
        return new Finding
        {
            Id = id,
            Title = title,
            Category = HardwareCategory,
            Status = events.Count == 0 ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(Severity.High),
            Severity = Severity.High,
            Current = DescribeEvents(events, whea.Truncated, T("aucune"), T("erreur"), T("erreurs")),
            Expected = T("aucune"),
            Explanation = T("Le processeur, la mémoire ou le bus PCI Express signalent à Windows les erreurs qu'ils détectent. "
                + "Une erreur « irrécupérable » provoque en général un plantage : ce n'est pas un défaut de Windows, "
                + "et aucune réparation logicielle ne la corrige."),
            Advice = events.Count == 0
                ? null
                : events.TrueForAll(e => WheaPciIds.Contains(e.Id))
                    // Le geste d'abord : l'accueil simple ne montre que la première phrase.
                    ? T("Sauvegardez vos données importantes : ces erreurs viennent de la liaison PCI Express, qui relie les cartes et les SSD. "
                        + "Puis, PC éteint et débranché, vérifiez que les cartes et les SSD sont bien en place, ainsi que leurs câbles.")
                    : T("Cause fréquente : overclocking ou profil mémoire XMP/EXPO instable. Revenez aux réglages d'origine du BIOS, "
                        + "surveillez les températures, puis consultez les Modules 10 (RAM : XMP/EXPO) et 15 (overclocking)."),
        };
    }

    private static Finding DetectWheaCorrected(SystemLogQuery whea, bool noSevereCrash)
    {
        const string id = "M02.whea-corrected";
        var title = T("Erreurs matérielles corrigées (WHEA)");
        if (SystemLogQuery.FirstFailure(id, title, HardwareCategory, whea) is { } failure)
        {
            return failure;
        }

        var events = whea.Events.Where(e => WheaCorrectedIds.Contains(e.Id)).ToList();
        var byId = string.Join(", ", events.GroupBy(e => e.Id).OrderBy(g => g.Key).Select(g => $"ID {g.Key} : {g.Count()}"));

        // Une erreur isolée est sans conséquence (texte ci-dessous) : information tant qu'il n'y a ni erreur grave ni écran bleu.
        var isolated = events.Count < WheaCorrectedWarningCount && noSevereCrash;
        var count = CountText(events.Count, whea.Truncated, T("erreur matérielle corrigée"), T("erreurs matérielles corrigées"));
        return new Finding
        {
            Id = id,
            Title = title,
            Category = HardwareCategory,
            Status = events.Count == 0 ? FindingStatus.Ok : isolated ? FindingStatus.Info : FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = events.Count == 0
                ? DescribeEvents(events, whea.Truncated, T("aucune"), T("erreur"), T("erreurs"))
                : $"{DescribeEvents(events, whea.Truncated, T("aucune"), T("erreur"), T("erreurs"))} ({byId})",
            Expected = T("aucune"),
            Explanation = T("Le matériel a détecté puis corrigé lui-même une erreur. Une erreur isolée est sans conséquence, "
                + "mais leur répétition annonce souvent une instabilité : overclocking, profil mémoire, température ou composant fatigué."),
            Advice = events.Count == 0
                ? null
                : isolated
                    ? T("Une seule erreur corrigée en {0} jours, sans erreur grave ni écran bleu : rien à faire. Si d'autres suivent, MAUS le signalera au prochain audit.", LookbackDays)
                    : events.TrueForAll(e => WheaPciIds.Contains(e.Id))
                        ? T("{0} en {1} jours, sur la liaison PCI Express, qui relie les cartes et les SSD. "
                            + "Ce n'est pas un problème de Windows : vérifiez que les cartes et les SSD sont bien en place, ainsi que leurs câbles.", count, LookbackDays)
                        : T("{0} en {1} jours. "
                            + "Ce n'est pas un problème de Windows : vérifiez overclocking, profil XMP/EXPO et températures (Modules 10 et 15).", count, LookbackDays),
        };
    }

    /// <param name="isolatedButtonHold">Le seul écran d'arrêt est celui de l'appui long sur le bouton d'alimentation, sans autre signe d'instabilité.</param>
    private static Finding DetectBlueScreens(CrashSummary crashes, List<EventRecordInfo> shutdowns, SystemLogQuery kernelPower, SystemLogQuery wer, SystemLogQuery volmgr, bool isolatedButtonHold)
    {
        const string id = "M02.bluescreens";
        var title = T("Écrans bleus (arrêts sur erreur système)");
        if (SystemLogQuery.FirstFailure(id, title, CrashCategory, kernelPower, wer) is { } failure)
        {
            return failure;
        }

        // Avec un plantage noté, le vidage manqué reste compté comme avant ; l'événement 161 ne fait que compléter le conseil.
        var dumpNotReady = volmgr.Succeeded ? volmgr.Events.Count(e => e.Id == DumpNotReadyId) : 0;
        var dumpFailures = volmgr.Succeeded ? volmgr.Events.Count : 0;
        if (crashes.BlueScreens == 0)
        {
            // Arrêt sans cause notée, et Windows ne pouvait pas enregistrer un plantage : « aucun écran bleu » n'est pas prouvé.
            var maybeMissed = dumpFailures > 0 && shutdowns.Exists(e => !IsForced(e));
            return new Finding
            {
                Id = id,
                Title = title,
                Category = CrashCategory,
                Status = maybeMissed ? FindingStatus.Info : FindingStatus.Ok,
                Severity = Severity.Medium,
                Current = T("aucun en {0} jours", LookbackDays),
                Expected = T("aucun"),
                Explanation = BlueScreenExplanation
                    + (maybeMissed ? T(" Windows a aussi noté qu'il n'a pas pu préparer ou écrire l'enregistrement d'un plantage : un écran bleu a pu avoir lieu sans laisser son code.") : string.Empty),
                Advice = maybeMissed ? RecordNextCrash : null,
            };
        }

        var severity = crashes.BlueScreens >= BlueScreensProblem ? Severity.High : Severity.Medium;
        string Describe(int count)
        {
            var text = T("{0} en {1} jours", Plural(count, T("écran bleu"), T("écrans bleus")), LookbackDays);

            // Un écran bleu plus récent n'a pas laissé de code : celui-ci n'est pas « le dernier ».
            if (crashes.LatestCode is { } code && !crashes.WithoutCode.Any(time => time > crashes.LatestTime))
            {
                text += T(", dernier le {0} : code {1}", FormatDate(crashes.LatestTime), HealthParsers.DescribeBugcheck(code));
            }

            return dumpNotReady > 0 ? text + T(" ; vidage mémoire impossible {0} (volmgr 46)", T("{0} fois", dumpNotReady)) : text;
        }

        // Une marque « voulu » posée sur l'ancien nombre tient toujours, sauf si le nouveau fait passer le constat d'orange à rouge.
        var former = crashes.FormerCount is { } formerly && formerly != crashes.BlueScreens && (formerly >= BlueScreensProblem) == (crashes.BlueScreens >= BlueScreensProblem)
            ? Describe(formerly)
            : null;

        if (isolatedButtonHold)
        {
            // Même explication et même conseil que l'arrêt forcé noté sans code : ni pilote ni fichier de vidage à examiner.
            return new Finding
            {
                Id = id,
                Title = title,
                Category = CrashCategory,
                Status = FindingStatus.Info,
                Severity = severity,
                Current = Describe(crashes.BlueScreens),
                FormerCurrent = former,
                Expected = T("aucun"),
                Explanation = ForcedShutdownExplanation,
                Reason = ForcedShutdownReason,
                Advice = ForcedShutdownAdvice,
            };
        }

        var advice = new List<string>();
        if (crashes.LatestCode is { } latest && HealthParsers.BugcheckHint(latest) is { } hint)
        {
            advice.Add(T("Piste pour le dernier code, {0} : {1}.", HealthParsers.BugcheckName(latest)!, hint));
        }

        advice.Add(T("Si les écrans bleus ont commencé après un overclocking ou l'activation de XMP/EXPO, revenez aux réglages d'origine "
            + "(Modules 10 et 15) ; un pilote graphique récent peut aussi être en cause (Module 9)."));
        advice.Add(T("Le sens exact de chaque code et de ses quatre paramètres est donné par Microsoft : {0} . Pour désigner le pilote en cause, "
            + "il faut analyser le fichier de vidage avec WinDbg (commande !analyze -v) : MAUS ne le devine pas.", BugcheckReference));
        if (dumpFailures > 0)
        {
            advice.Add(T("Le fichier de vidage n'a pas pu être écrit : vérifiez que le fichier d'échange est actif sur le disque système."));
        }
        else if (crashes.WithoutCode.Count > 0)
        {
            advice.Add(RecordNextCrash);
        }

        var explanation = BlueScreenExplanation;
        if (crashes.Recent.Count > 0)
        {
            explanation += T(" Derniers écrans bleus : {0}.", string.Join(ListSeparator, crashes.Recent.Select(DescribeCrash)));
        }

        if (crashes.WithoutCode.Count > 0)
        {
            explanation += T(" Écrans bleus notés par Windows sans leur code : {0}.",
                string.Join(ListSeparator, crashes.WithoutCode.OrderDescending().Take(CrashSummary.RecentShown).Select(time => time.ToString("g", Culture))));
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = CrashCategory,
            Status = FindingStatusExtensions.ForDeviation(severity),
            Severity = severity,
            Current = Describe(crashes.BlueScreens),
            FormerCurrent = former,
            Expected = T("aucun"),
            Explanation = explanation,
            Advice = string.Join(' ', advice),
        };
    }

    /// <summary>Référence officielle des codes d'arrêt (Microsoft Learn, « Bug Check Code Reference »).</summary>
    internal const string BugcheckReference = "https://learn.microsoft.com/windows-hardware/drivers/debugger/bug-check-code-reference2";

    private static string DescribeCrash((DateTime Time, long Code, string? Parameters) crash) =>
        crash.Parameters is null
            ? T("{0} : {1}", crash.Time.ToString("g", Culture), HealthParsers.DescribeBugcheckInFull(crash.Code))
            : T("{0} : {1}, paramètres {2}", crash.Time.ToString("g", Culture), HealthParsers.DescribeBugcheckInFull(crash.Code), crash.Parameters);

    private static string BlueScreenExplanation => T("Un écran bleu est un arrêt d'urgence de Windows face à une erreur grave, le plus souvent causée par un pilote "
        + "ou par un matériel instable. Windows note son code d'erreur, qui oriente la recherche de la cause.");

    private static string RecordNextCrash => T("Pour qu'un prochain écran bleu laisse son code, vérifiez que le fichier d'échange est actif sur le disque système : voyez le constat « Fichier d'échange » du Module 1.");

    private static string ForcedShutdownExplanation =>
        T("Le PC a été éteint de force, par un appui long sur le bouton d'alimentation : Windows n'a pas pu se fermer normalement (événement Kernel-Power 41). "
            + "On le fait en général quand le PC est figé.");

    private static string ForcedShutdownReason => T("Le PC a été éteint en gardant le bouton d'alimentation appuyé : le travail non enregistré a pu être perdu.");

    private static string ForcedShutdownAdvice =>
        T("Si le PC était figé : vérifiez les températures, puis cherchez du côté de l'overclocking ou du profil mémoire (Modules 10 et 15). "
            + "Si vous l'avez éteint exprès alors qu'il marchait : rien à réparer, mais passez plutôt par le menu Démarrer.");

    /// <summary>Appui long sur le bouton d'alimentation, noté par Windows avec l'arrêt.</summary>
    private static bool IsForced(EventRecordInfo shutdown) => HealthParsers.IsNonZero(shutdown.Data.GetValueOrDefault("PowerButtonTimestamp"));

    /// <summary>
    /// Arrêts brutaux : les plantages qui ne sont pas un écran bleu (<see cref="CrashSummary.IsBlueScreen"/>), donc un Kernel-Power 41 sans code
    /// d'arrêt. Chaque plantage est ainsi compté une fois, ici ou dans les écrans bleus. Écrans bleus illisibles : tous les 41 sans code comptent.
    /// </summary>
    private static List<EventRecordInfo> UnexpectedShutdowns(List<List<EventRecordInfo>> traces) =>
        traces.Where(crash => !CrashSummary.IsBlueScreen(crash)).SelectMany(crash => crash).ToList();

    /// <summary>Moins de <see cref="ForcedShutdownWarningCount"/> arrêts forcés, et aucun arrêt sans cause notée.</summary>
    private static bool IsOneForcedShutdown(List<EventRecordInfo> shutdowns) =>
        shutdowns.Count is > 0 and < ForcedShutdownWarningCount && shutdowns.TrueForAll(IsForced);

    /// <summary>« Constaté » des arrêts brutaux.</summary>
    private static string DescribeShutdowns(List<EventRecordInfo> shutdowns)
    {
        if (shutdowns.Count == 0)
        {
            return T("aucun en {0} jours", LookbackDays);
        }

        var forced = shutdowns.Count(IsForced);
        var cuts = shutdowns.Count - forced;
        var details = new List<string>();
        if (forced > 0)
        {
            details.Add(Plural(forced, T("arrêt forcé par appui long sur le bouton"), T("arrêts forcés par appui long sur le bouton")));
        }

        if (cuts > 0)
        {
            details.Add(Plural(cuts, T("arrêt sans cause notée"), T("arrêts sans cause notée")));
        }

        return T("{0} en {1} jours : {2}", Plural(shutdowns.Count, T("arrêt brutal"), T("arrêts brutaux")), LookbackDays, string.Join(", ", details));
    }

    /// <param name="isolated">Un seul arrêt forcé, sans autre signe d'instabilité : la personne l'a voulu, ou le PC s'est figé une fois.</param>
    private static Finding DetectUnexpectedShutdowns(SystemLogQuery kernelPower, List<EventRecordInfo> shutdowns, bool isolated)
    {
        const string id = "M02.unexpected-shutdowns";
        var title = T("Arrêts brutaux sans écran bleu noté");
        if (SystemLogQuery.FirstFailure(id, title, CrashCategory, kernelPower) is { } failure)
        {
            return failure;
        }

        // Les versions précédentes comptaient aussi les 41 sans code des écrans bleus.
        var formerly = kernelPower.Events.Where(e => !CrashSummary.HasBugcheck(e)).ToList();

        // Tous les arrêts viennent d'un appui long : la cause est connue, l'explication et le conseil la suivent.
        var onlyForced = shutdowns.Count > 0 && shutdowns.TrueForAll(IsForced);
        return new Finding
        {
            Id = id,
            Title = title,
            Category = CrashCategory,
            Status = shutdowns.Count == 0 ? FindingStatus.Ok : isolated ? FindingStatus.Info : FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = DescribeShutdowns(shutdowns),
            FormerCurrent = shutdowns.Count > 0 && formerly.Count > shutdowns.Count ? DescribeShutdowns(formerly) : null,
            Expected = T("aucun"),
            Explanation = onlyForced
                ? ForcedShutdownExplanation
                : T("Un arrêt brutal, c'est un PC qui s'éteint ou redémarre sans que Windows se ferme normalement (événement Kernel-Power 41). Sans code d'erreur ni appui long noté, "
                    + "Windows n'en donne pas la cause. D'après Microsoft, ce peut être une coupure de courant, une alimentation trop faible "
                    + "ou défaillante, ou un PC figé éteint de force ; Microsoft conseille aussi de vérifier l'overclocking, la mémoire et la surchauffe."),
            Reason = onlyForced
                ? ForcedShutdownReason
                : T("Un arrêt brutal peut faire perdre le travail en cours, et peut venir d'un problème d'alimentation, de chaleur ou de mémoire."),
            Advice = shutdowns.Count == 0
                ? null
                : onlyForced
                ? ForcedShutdownAdvice
                : T("Si le PC s'éteint seul : vérifiez le bloc d'alimentation, la multiprise et les températures. "
                    + "S'il se fige avant l'arrêt : cherchez du côté de l'overclocking ou du profil mémoire (Modules 10 et 15)."),
        };
    }

    private static Finding DetectMemoryTest(SystemLogQuery memory, bool instability)
    {
        const string id = "M02.memory-test";
        var title = T("Test de la mémoire Windows");
        if (SystemLogQuery.FirstFailure(id, title, HardwareCategory, memory) is { } failure)
        {
            return failure;
        }

        var explanation = T("L'outil Diagnostic de mémoire Windows (mdsched.exe) teste la mémoire vive au redémarrage "
            + "et note son résultat dans le journal Système.");
        var latest = memory.Events.OrderByDescending(e => e.TimeCreated).FirstOrDefault();
        if (latest is null)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = HardwareCategory,
                Status = FindingStatus.Info,
                Current = T("aucun test depuis {0} jours", MemoryTestLookbackDays),
                Explanation = explanation,
                Advice = instability
                    ? T("Des signes d'instabilité existent : lancez « Diagnostic de mémoire Windows » (mdsched.exe), qui teste la mémoire au prochain redémarrage.")
                    : null,
            };
        }

        var hasErrors = MemoryErrorIds.Contains(latest.Id);
        return new Finding
        {
            Id = id,
            Title = title,
            Category = HardwareCategory,
            Status = hasErrors ? FindingStatusExtensions.ForDeviation(Severity.High) : FindingStatus.Ok,
            Severity = Severity.High,
            Current = hasErrors
                ? T("erreurs détectées (test du {0})", FormatDate(latest.TimeCreated))
                : T("aucune erreur (test du {0})", FormatDate(latest.TimeCreated)),
            Expected = T("aucune erreur"),
            Explanation = explanation,
            Advice = hasErrors
                ? T("La mémoire vive a renvoyé des erreurs : désactivez le profil XMP/EXPO (Module 10), puis refaites le test. "
                    + "Si les erreurs persistent aux réglages d'origine, une barrette est probablement défaillante.")
                : null,
        };
    }

    private static Finding DetectDiskErrors(SystemLogQuery disk, SystemLogQuery diskFailure, SystemLogQuery ntfs, ICimReader? cim)
    {
        const string id = "M02.disk-errors";
        var title = T("Erreurs de disque dans le journal");
        if (SystemLogQuery.FirstFailure(id, title, DiskCategory, disk, diskFailure, ntfs) is { } failure)
        {
            return failure;
        }

        List<EventRecordInfo> events = [.. diskFailure.Events, .. disk.Events];
        var total = events.Count + ntfs.Events.Count;
        if (total == 0)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = DiskCategory,
                Status = FindingStatus.Ok,
                Severity = Severity.Medium,
                Current = T("aucune en {0} jours", LookbackDays),
                Expected = T("aucune"),
                Explanation = DiskExplanation,
            };
        }

        var kinds = events.GroupBy(e => e.Id).OrderBy(g => g.Key)
            .Select(g => $"{DiskEventLabel(g.Key)} ×{g.Count()}")
            .ToList();
        if (ntfs.Events.Count > 0)
        {
            kinds.Add(T("structure du système de fichiers endommagée (Ntfs 55) ×{0}", ntfs.Events.Count));
        }

        var devices = events
            .Select(DeviceOf)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();
        var current = T("{0} en {1} jours : {2}", CountText(total, disk.Truncated || diskFailure.Truncated || ntfs.Truncated, T("événement"), T("événements")), LookbackDays, string.Join(", ", kinds));
        if (devices.Count > 0)
        {
            current += T(" ; {0} : {1}", devices.Count == 1 ? T("périphérique") : T("périphériques"), string.Join(", ", devices));
        }

        // Une panne que le disque annonce lui-même : rouge, et la sauvegarde d'abord.
        var failing = diskFailure.Events.Count > 0;
        var severity = failing ? Severity.High : Severity.Medium;
        return new Finding
        {
            Id = id,
            Title = title,
            Category = DiskCategory,
            Status = FindingStatusExtensions.ForDeviation(severity),
            Severity = severity,
            Current = current,
            Expected = T("aucune"),
            Explanation = DiskExplanation + CurrentDiskNames(events, cim),
            Advice = (failing
                ? T("Sauvegardez vos données importantes dès maintenant : un disque a annoncé à Windows une panne prochaine. "
                    + "Windows conseille de remplacer ce disque. Le Module 11 montre l'état de chaque disque, mais « sain » n'écarte pas cette annonce. "
                    + "L'outil de diagnostic du fabricant du disque, quand il en propose un, peut le tester en entier.")
                : T("Sauvegardez vos données importantes, puis regardez ce que le Module 11 dit du disque. "
                    + "Sur un disque dur, il ne lit pas les secteurs abîmés : « sain » ne suffit donc pas à écarter un disque fatigué. "
                    + "L'outil de diagnostic du fabricant du disque, quand il en propose un, peut le tester en entier. "
                    + "Un disque externe ou une clé USB mal branchés produisent aussi ces erreurs."))
                + (ntfs.Events.Count > 0 ? T(" Le système de fichiers se vérifie avec la commande chkdsk de Windows.") : string.Empty),
        };
    }

    private static string DiskExplanation => T("Windows note les secteurs illisibles, les lectures relancées et les dommages du système de fichiers. "
        + "Ces erreurs annoncent souvent un disque fatigué ou une connexion défaillante, ce qu'aucune réparation de Windows ne corrige.");

    /// <summary>Nom du périphérique noté par Windows, par exemple « \Device\Harddisk1\DR1 » ; <c>null</c> s'il manque.</summary>
    private static string? DeviceOf(EventRecordInfo e) =>
        e.Data.Values.FirstOrDefault(v => v.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"^\\Device\\Harddisk(\d{1,4})\\", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiskNumber();

    /// <summary>
    /// Modèle des disques que Windows a notés par leur numéro. Ce numéro peut changer d'un démarrage à l'autre : seuls les événements du
    /// démarrage en cours sont rapprochés de la liste des disques. Il peut aussi passer à un autre disque quand un disque externe est
    /// débranché : une phrase le dit après les noms. Sans date de démarrage ou sans liste, aucun nom n'est donné. Écrit dans
    /// l'explication, jamais dans « Constaté », qui sert à reconnaître les constats marqués « voulu ».
    /// </summary>
    private static string CurrentDiskNames(IReadOnlyList<EventRecordInfo> events, ICimReader? cim)
    {
        var numbered = events
            .Select(e => (e.TimeCreated, Match: DiskNumber().Match(DeviceOf(e) ?? string.Empty)))
            .Where(e => e.Match.Success)
            .ToList();
        if (numbered.Count == 0 || cim is null || LastRestart.BootTime(cim) is not { } boot)
        {
            return string.Empty;
        }

        var numbers = numbered.Where(e => e.TimeCreated >= boot).Select(e => e.Match.Groups[1].Value).Distinct(StringComparer.Ordinal).Take(3).ToList();
        if (numbers.Count == 0)
        {
            return string.Empty;
        }

        try
        {
            var models = cim.Query(HardwareHealthModule.DiskQuery, CimScopes.Storage)
                .Select(row => (Number: row.GetString("DeviceId"), Name: row.GetString("FriendlyName")?.Trim()))
                .ToList();
            var names = string.Concat(numbers
                .Select(number => (Number: number, models.Find(m => m.Number == number).Name))
                .Where(d => !string.IsNullOrEmpty(d.Name))
                .Select(d => T(" En ce moment, le disque {0} (Harddisk{0}) est : {1}.", d.Number, d.Name!)));
            return names.Length == 0
                ? names
                : names + T(" Si vous avez débranché un disque externe ou une clé USB depuis l'erreur, ce numéro a pu passer à un autre disque.");
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException or ManagementException or COMException)
        {
            return string.Empty;
        }
    }

    private static Finding DetectStorageResets(SystemLogQuery ahci, SystemLogQuery nvme)
    {
        const string id = "M02.storage-resets";
        var title = T("Réponses trop tardives d'un disque");
        if (SystemLogQuery.FirstFailure(id, title, DiskCategory, ahci, nvme) is { } failure)
        {
            return failure;
        }

        var total = ahci.Events.Count + nvme.Events.Count;
        var sources = new[] { (Name: AhciProvider, ahci.Events.Count), (Name: NvmeProvider, nvme.Events.Count) }
            .Where(s => s.Count > 0)
            .Select(s => $"{s.Name} ×{s.Count}");
        return new Finding
        {
            Id = id,
            Title = title,
            Category = DiskCategory,
            Status = total == 0 ? FindingStatus.Ok : total < StorageResetWarningCount ? FindingStatus.Info : FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = total == 0
                ? T("aucune en {0} jours", LookbackDays)
                : T("{0} en {1} jours : {2}", CountText(total, ahci.Truncated || nvme.Truncated, T("réinitialisation"), T("réinitialisations")), LookbackDays, string.Join(", ", sources)),
            Expected = T("aucune"),
            Explanation = T("Quand un disque ne répond pas à temps, Windows réinitialise sa liaison et le note (événement 129). Le PC peut se figer pendant ce temps. "
                + "Windows note le contrôleur, pas le disque : MAUS ne peut donc pas dire lequel est en cause. "
                + "D'après Microsoft, la cause peut être un stockage surchargé ou un problème de matériel.")
                + " " + T("MAUS ne lit que les pilotes de disque de Windows (storahci et stornvme). Si votre PC utilise celui d'un fabricant, comme Intel RST, ces événements sont notés sous un autre nom et MAUS ne les voit pas."),
            Advice = total == 0
                ? null
                : total < StorageResetWarningCount
                    ? T("Une seule réinitialisation en {0} jours : rien à faire. Si d'autres suivent, MAUS le signalera au prochain audit.", LookbackDays)
                    : T("Sauvegardez vos données importantes, puis vérifiez la santé des disques avec le Module 11. "
                        + "Pour un disque dur, « sain » ne suffit pas à écarter une panne : ce module ne lit pas ses secteurs abîmés. "
                        + "Vérifiez aussi leur branchement, et cherchez chez leur fabricant une mise à jour de leur micrologiciel."),
        };
    }

    private static string DiskEventLabel(int id) => id switch
    {
        7 => T("secteur défectueux (disk 7)"),
        51 => T("erreur pendant une pagination (disk 51)"),
        52 => T("panne annoncée par le disque (disk 52)"),
        153 => T("lecture ou écriture relancée (disk 153)"),
        154 => T("lecture ou écriture échouée, erreur matérielle (disk 154)"),
        _ => $"disk {id}",
    };

    /// <param name="cim"><c>null</c> quand WMI ne répond pas ; de même pour les lectures voisines.</param>
    private Finding DetectDirtyVolume(AuditContext context, ICimReader? cim)
    {
        const string id = "M02.volume-dirty";
        var title = T("État du volume système");
        if (cim is null)
        {
            return Finding.Unknown(id, title, T("Lecture de l'état du volume impossible par WMI."), DiskCategory);
        }

        var driveLetter = SystemRoot.TrimEnd('\\');
        bool? dirty;
        try
        {
            var rows = cim.Query(VolumeQuery(driveLetter));
            dirty = rows.Count > 0 ? rows[0].GetBool("DirtyBitSet") : null;
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, DiskCategory);
        }
        catch (Exception ex) when (ex is DataSourceUnavailableException or ManagementException or COMException)
        {
            return Finding.Unknown(id, title, T("Lecture de l'état du volume impossible par WMI."), DiskCategory);
        }

        if (dirty is null)
        {
            return context.IsElevated
                ? Finding.Unknown(id, title, T("Windows n'a pas indiqué l'état du volume système."), DiskCategory)
                : Finding.AdminRequired(id, title, DiskCategory);
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = DiskCategory,
            Status = dirty.Value ? FindingStatusExtensions.ForDeviation(Severity.Medium) : FindingStatus.Ok,
            Severity = Severity.Medium,
            Current = dirty.Value ? T("{0} marqué comme à vérifier", driveLetter) : T("{0} sain", driveLetter),
            Expected = T("sain"),
            Explanation = T("Windows marque un volume « à vérifier » (dirty bit) quand il détecte une incohérence du système de fichiers "
                + "ou un arrêt brutal pendant une écriture. Une vérification chkdsk est alors lancée au démarrage."),
            Advice = dirty.Value
                ? T("Redémarrez le PC (et non « Arrêter ») pour laisser Windows vérifier le disque.")
                : null,
        };
    }

    internal static Finding DetectPendingReboot(IRegistryReader registry)
    {
        const string id = "M02.pending-reboot";
        const string WindowsUpdate = "Windows Update";
        var title = T("Redémarrage en attente");
        var reasons = new List<string>();
        var denied = 0;

        void Check(Func<bool> probe, string reason)
        {
            try
            {
                if (probe())
                {
                    reasons.Add(reason);
                }
            }
            catch (MausAccessDeniedException)
            {
                denied++;
            }
        }

        Check(() => registry.KeyExists(RegistryHive.LocalMachine, CbsRebootPendingKey), T("installation de composants Windows"));
        Check(() => registry.KeyExists(RegistryHive.LocalMachine, WindowsUpdateRebootKey), WindowsUpdate);
        Check(() => HasPendingRenames(registry), T("fichiers à remplacer au démarrage"));

        if (reasons.Count == 0 && denied > 0)
        {
            return Finding.AdminRequired(id, title, PrerequisiteCategory);
        }

        // « Redémarrer » tout court peut ne plus installer les mises à jour qui attendent, seulement « Mettre à jour et redémarrer » (annoncé
        // par Microsoft le 24/04/2026, blog Windows Insider). La page de Windows Update propose aussi « Redémarrer maintenant ».
        var updates = reasons.Contains(WindowsUpdate);
        return new Finding
        {
            Id = id,
            Title = title,
            Category = PrerequisiteCategory,
            Status = reasons.Count == 0 ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = reasons.Count == 0 ? T("aucun") : T("oui : {0}", string.Join(", ", reasons)),
            Expected = T("aucun"),
            Explanation = T("Tant qu'un redémarrage est en attente, Windows n'a pas fini d'installer des mises à jour ou de remplacer "
                + "des fichiers. Les réparations (DISM, SFC) doivent attendre : elles échoueraient ou donneraient de faux résultats."),
            Advice = reasons.Count == 0 ? null
                : updates ? T("Redémarrez le PC (Démarrer > Marche/Arrêt > « Mettre à jour et redémarrer » si Windows le propose, sinon « Redémarrer », et non « Arrêter »), puis relancez l'audit.")
                : T("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »), puis relancez l'audit."),
            SettingsPage = updates ? WindowsUpdateModule.WindowsUpdatePage : null,
        };
    }

    private static bool HasPendingRenames(IRegistryReader registry) =>
        HasReplacement(registry.GetValue(RegistryHive.LocalMachine, SessionManagerKey, "PendingFileRenameOperations"))
        || HasReplacement(registry.GetValue(RegistryHive.LocalMachine, SessionManagerKey, "PendingFileRenameOperations2"));

    /// <summary>
    /// Les fichiers sont notés deux par deux : l'origine, puis la destination. Une destination vide veut dire « effacer ce fichier au
    /// prochain démarrage » (Microsoft Learn, https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-movefileexw) : un reste
    /// à effacer n'attend rien, seul un fichier à remplacer compte. Une dernière origine sans suite est aussi un effacement.
    /// </summary>
    private static bool HasReplacement(object? value) => value switch
    {
        string[] lines => lines.Where((line, index) => index % 2 == 1 && !string.IsNullOrWhiteSpace(line)).Any(),
        string text => !string.IsNullOrWhiteSpace(text),
        byte[] bytes => bytes.Any(b => b != 0),
        _ => false,
    };

    private Finding DetectFreeSpace(IFileSystemReader files)
    {
        const string id = "M02.disk-space";
        var title = T("Place pour réparer Windows");
        (long FreeBytes, long TotalBytes)? space;
        try
        {
            space = files.GetDriveSpace(SystemRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or MausAccessDeniedException)
        {
            space = null;
        }

        if (space is not { } drive)
        {
            return Finding.Unknown(id, title, T("Lecture de l'espace libre de {0} impossible.", SystemRoot), PrerequisiteCategory);
        }

        var enough = drive.FreeBytes >= MinimumFreeBytes;
        return new Finding
        {
            Id = id,
            Title = title,
            Category = PrerequisiteCategory,
            Status = enough ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = T("{0} libres sur {1} ({2})", FormatGigabytes(drive.FreeBytes), FormatGigabytes(drive.TotalBytes), SystemRoot.TrimEnd('\\')),

            // La place libre bouge sans arrêt : la marque tient tant qu'il en reste plus de la moitié.
            State = new WantedState(SystemRoot.TrimEnd('\\'), drive.FreeBytes, WantedGap.Halved),
            Expected = T("au moins {0} (seuil choisi par MAUS)", FormatGigabytes(MinimumFreeBytes)),
            Explanation = T("Les réparations de Windows (DISM, mises à jour, réinstallation sur place) téléchargent et décompressent "
                + "des fichiers : avec trop peu de place, elles risquent d'échouer. MAUS demande {0} libres, une marge qu'il a choisie lui-même.", FormatGigabytes(MinimumFreeBytes)),
            Advice = enough
                ? null
                : T("Libérez de l'espace : Paramètres > Système > Stockage > Recommandations de nettoyage.") + AdviceTexts.WhatTakesSpace,
            SettingsPage = enough ? null : StorageRecommendationsPage,
        };
    }

    private static Finding DetectReliability(ICimReader? cim, DateTimeOffset now, bool crashesCounted)
    {
        const string id = "M02.reliability-index";
        var title = T("Indice de fiabilité de Windows");
        if (cim is null)
        {
            return Finding.Unknown(id, title, T("L'indice de fiabilité n'est pas disponible sur ce PC."), GeneralCategory);
        }

        IReadOnlyList<CimRow> rows;
        try
        {
            rows = cim.Query(ReliabilityQuery(now));
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, GeneralCategory);
        }
        catch (Exception ex) when (ex is DataSourceUnavailableException or ManagementException or COMException)
        {
            return Finding.Unknown(id, title, T("L'indice de fiabilité n'est pas disponible sur ce PC."), GeneralCategory);
        }

        var latest = rows
            .Select(row => (Time: row.GetDateTime("TimeGenerated"), Index: HealthParsers.ToDouble(row["SystemStabilityIndex"])))
            .Where(sample => sample.Index is not null)
            .OrderByDescending(sample => sample.Time ?? DateTime.MinValue)
            .FirstOrDefault();
        if (latest.Index is not { } index)
        {
            return Finding.Unknown(
                id,
                title,
                T("Windows ne donne aucun indice de fiabilité pour les {0} derniers jours.", ReliabilityLookbackDays),
                GeneralCategory);
        }

        var good = index >= MinimumStabilityIndex;

        // Note basse et plantages déjà signalés par un constat voisin : le même sujet ne retire pas deux fois des points.
        var counted = !good && crashesCounted;
        var current = index.ToString("0.0", Culture) + " / 10";
        if (latest.Time is { } time)
        {
            current += T(" (calculé le {0})", FormatDate(time));
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = GeneralCategory,
            Status = good ? FindingStatus.Ok : counted ? FindingStatus.Info : FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = current,

            // La note est recalculée chaque heure : la marque tient tant qu'elle n'a pas perdu un point depuis la note marquée.
            State = double.IsFinite(index) ? new WantedState(string.Empty, index, WantedGap.OnePointLess) : null,
            Expected = T("au moins {0} / 10 (seuil choisi par MAUS)", MinimumStabilityIndex.ToString("0", Culture)),
            Explanation = T("Windows calcule chaque heure une note de stabilité de 1 à 10 à partir des plantages d'applications, "
                + "des erreurs de Windows et des échecs d'installation. Une note basse résume une instabilité récente.")
                + (counted
                    ? T(" Des plantages sont déjà signalés par d'autres constats de ce module : cette note, qui les résume en partie, ne compte pas une seconde fois dans le score.")
                    : string.Empty),
            Advice = good
                ? null
                : T("Ouvrez le Moniteur de fiabilité (tapez « fiabilité » dans Démarrer) pour voir les incidents récents."),
        };
    }

    private static Finding DetectWmi(ICimReader cim)
    {
        const string id = "M02.wmi";
        var title = T("Service WMI (informations système)");
        string? problem;
        try
        {
            problem = cim.Query(WmiProbeQuery).Count > 0 ? null : T("aucune réponse à une requête de base");
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, GeneralCategory);
        }
        catch (Exception ex) when (ex is DataSourceUnavailableException or ManagementException or COMException)
        {
            problem = T("requête de base en échec");
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = GeneralCategory,
            Status = problem is null ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = problem ?? T("répond normalement"),
            Expected = T("répond normalement"),
            Explanation = T("WMI permet à Windows et aux logiciels, dont MAUS, de lire l'état du système et du matériel. "
                + "Un dépôt WMI abîmé fausse les diagnostics et bloque certains outils."),
            Advice = problem is null
                ? null
                : T("Le dépôt WMI se vérifie puis se récupère avec les commandes de Windows winmgmt /verifyrepository et /salvagerepository, en administrateur."),
        };
    }

    private static Finding DetectComponentStore(bool elevated, IImageHealthChecker imageHealth)
    {
        const string id = "M02.component-store";
        var title = T("Fichiers de Windows (magasin des composants)");
        if (!elevated)
        {
            return Finding.AdminRequired(id, title, GeneralCategory);
        }

        ImageHealth health;
        try
        {
            health = imageHealth.Check(ImageHealthTimeout);
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, GeneralCategory);
        }
        catch (DataSourceUnavailableException ex)
        {
            return Finding.Unknown(id, title, T("Vérification DISM impossible : {0}", ex.Message), GeneralCategory);
        }

        var severity = health == ImageHealth.NotRepairable ? Severity.High : Severity.Medium;
        return new Finding
        {
            Id = id,
            Title = title,
            Category = GeneralCategory,
            Status = health == ImageHealth.Healthy ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(severity),
            Severity = severity,
            Current = health switch
            {
                ImageHealth.Healthy => T("aucune altération signalée"),
                ImageHealth.Repairable => T("altération signalée, réparable"),
                _ => T("altération signalée, non réparable par DISM"),
            },
            Expected = T("aucune altération signalée"),
            Explanation = T("Windows garde une copie de référence de ses composants (le dossier WinSxS). Si elle est abîmée, "
                + "des mises à jour échouent et SFC ne peut plus réparer les fichiers système. MAUS lit seulement l'indicateur "
                + "d'altération noté par Windows, comme « DISM /CheckHealth » : c'est rapide, mais ce n'est pas une analyse complète."),
            Advice = health switch
            {
                ImageHealth.Healthy => T("Si Windows plante ou que des mises à jour échouent malgré tout, la réparation DISM puis SFC fait l'analyse complète : "
                    + "page Corrections de MAUS, dans « Autres outils et réglages », « Réparer les fichiers de Windows ».") + AdviceTexts.FromSimpleHome,
                ImageHealth.Repairable => T("Réparez avec les outils officiels de Microsoft : page Corrections de MAUS, dans « Autres outils et réglages », « Réparer les fichiers de Windows » "
                    + "(DISM /RestoreHealth puis SFC /scannow, 10 à 30 minutes, connexion Internet conseillée). Vos fichiers et réglages ne sont pas touchés.") + AdviceTexts.FromSimpleHome,
                _ => T("DISM ne peut pas réparer cette copie : une réinstallation sur place de Windows (elle garde fichiers, "
                    + "applications et réglages) est la solution. Paramètres > Système > Récupération propose de réinstaller la version "
                    + "actuelle de Windows par Windows Update (« Résoudre les problèmes à l'aide de Windows Update », bouton « Réinstaller maintenant », Windows 11 22H2 et plus récent, "
                    + "mise à jour de février 2024 installée) ; sinon, l'Assistant d'installation de Windows 11 sur le site de Microsoft. "
                    + "Sauvegardez d'abord vos fichiers."),
            },

            // Les deux autres cas renvoient à la page Corrections de MAUS, pas aux Paramètres.
            SettingsPage = health == ImageHealth.NotRepairable ? RecoveryPage : null,
        };
    }

    private Finding DetectMinidumps(IFileSystemReader files)
    {
        const string id = "M02.minidumps";
        var title = T("Fichiers de vidage après plantage");
        var folder = Path.Combine(_windowsDirectory, "Minidump");
        IReadOnlyList<string> dumps;
        try
        {
            dumps = files.EnumerateFiles(folder, "*.dmp");
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, CrashCategory);
        }
        catch (IOException)
        {
            return Finding.Unknown(id, title, T("Lecture du dossier {0} impossible.", folder), CrashCategory);
        }

        var newest = dumps.Select(HealthParsers.ParseMinidumpDate).OfType<DateOnly>().DefaultIfEmpty().Max();
        var current = dumps.Count == 0 ? T("aucun") : Plural(dumps.Count, T("fichier"), T("fichiers"));
        if (dumps.Count > 0 && newest != default)
        {
            current += T(" (le plus récent du {0})", newest.ToString("d", Culture));
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = CrashCategory,
            Status = FindingStatus.Info,
            Current = current,
            Explanation = T("À chaque écran bleu, Windows peut enregistrer un petit fichier de vidage (.dmp) dans {0}. "
                + "Il permet d'identifier le pilote ou le composant en cause.", folder),
            Advice = dumps.Count == 0
                ? null
                : T("Conservez ces fichiers si vous demandez de l'aide : ils s'analysent avec WinDbg (Microsoft Store)."),
        };
    }

    private static string DescribeEvents(List<EventRecordInfo> events, bool truncated, string none, string singular, string plural)
    {
        if (events.Count == 0)
        {
            return T("{0} en {1} jours", none, LookbackDays);
        }

        var latest = events.Max(e => e.TimeCreated);
        return T("{0} en {1} jours (dernière le {2})", CountText(events.Count, truncated, singular, plural), LookbackDays, FormatDate(latest));
    }

    private static string CountText(int count, bool truncated, string singular, string plural) =>
        truncated ? T("au moins {0} {1}", count, plural) : Plural(count, singular, plural);

    /// <summary>Nombre suivi d'un mot déjà traduit, accordé selon la langue (« 0 jour » en français, « 0 Tage » en allemand).</summary>
    private static string Plural(int count, string singular, string plural) =>
        $"{count.ToString(CultureInfo.InvariantCulture)} {(IsPlural(count) ? plural : singular)}";

    /// <summary>Date courte dans la langue de MAUS (29/09/2026 en français, 9/29/2026 en anglais), jamais un format figé.</summary>
    private static string FormatDate(DateTime date) => date.ToString("d", Culture);

    /// <summary>Taille en Go dans la langue de MAUS (« 12,5 Go », « 12.5 GB »).</summary>
    private static string FormatGigabytes(long bytes) => T("{0:0.0} Go", bytes / 1024d / 1024 / 1024);

    /// <summary>Écrans bleus des 30 derniers jours, d'après Kernel-Power 41 (code non nul) et WER 1001, 1000 ou 1006 : un par plantage, comme sur la ligne du temps.</summary>
    /// <param name="WithoutCode">Heures des écrans bleus notés par un 1006 et sans code ailleurs ; ils sont dans <paramref name="BlueScreens"/>.</param>
    /// <param name="FormerCount">Nombre écrit par la 0.8.9 pour les mêmes événements ; <c>null</c> s'il y en a qu'elle ne lisait pas (1000 et 1006).</param>
    private sealed record CrashSummary(
        int BlueScreens,
        long? LatestCode,
        DateTime LatestTime,
        IReadOnlyList<(DateTime Time, long Code, string? Parameters)> Recent,
        IReadOnlyList<DateTime> WithoutCode,
        int? FormerCount)
    {
        internal const int RecentShown = 5;

        public static bool HasBugcheck(EventRecordInfo e) =>
            HealthParsers.ParseBugcheckCode(e.Data.GetValueOrDefault("BugcheckCode")) is > 0;

        /// <summary>Les traces d'un même plantage disent un écran bleu : un événement de WER, ou un Kernel-Power 41 avec un code.</summary>
        public static bool IsBlueScreen(List<EventRecordInfo> crash) => crash.Exists(e => WerIds.Contains(e.Id) || HasBugcheck(e));

        /// <param name="traces">Les événements, réunis par plantage (<see cref="Follow.CrashTimelineReader.ByCrash"/>).</param>
        public static CrashSummary From(List<List<EventRecordInfo>> traces)
        {
            var blueScreens = traces.Where(IsBlueScreen).ToList();

            // Pour chaque plantage, le code noté par WER d'abord (1001, puis 1000) : il porte les quatre paramètres.
            var coded = blueScreens
                .Select(crash => crash.OrderBy(e => WerIds.Contains(e.Id) ? Array.IndexOf(WerIds, e.Id) : WerIds.Length)
                    .Select(Coded).OfType<(DateTime Time, long Code, string? Parameters)>().ToList())
                .Where(codes => codes.Count > 0)
                .ToList();
            var latest = coded.SelectMany(codes => codes).OrderByDescending(c => c.Time).FirstOrDefault();
            var recent = coded.Select(codes => codes[0]).OrderByDescending(c => c.Time).Take(RecentShown).ToList();

            var withoutCode = blueScreens
                .Where(crash => !crash.Exists(e => Coded(e) is not null) && crash.TrueForAll(e => e.Id == WerNoDumpId || KernelPowerIds.Contains(e.Id)))
                .Select(crash => crash.Find(e => e.Id == WerNoDumpId)!.TimeCreated)
                .ToList();

            // Ancien décompte : le plus grand des deux, les 41 avec un code ou les événements de WER.
            var events = blueScreens.SelectMany(crash => crash).ToList();
            int? former = events.Exists(e => e.Id is WerPartialDumpId or WerNoDumpId)
                ? null
                : Math.Max(events.Count(HasBugcheck), events.Count(e => WerIds.Contains(e.Id)));
            return new CrashSummary(blueScreens.Count, coded.Count > 0 ? latest.Code : null, latest.Time, recent, withoutCode, former);
        }

        /// <summary>Le code d'arrêt noté par cet événement ; <c>null</c> sans code lisible.</summary>
        private static (DateTime Time, long Code, string? Parameters)? Coded(EventRecordInfo e)
        {
            var noted = WerIds.Contains(e.Id) ? e.Data.GetValueOrDefault("param1") : null;
            return HealthParsers.ParseBugcheckCode(noted ?? e.Data.GetValueOrDefault("BugcheckCode")) is { } code and > 0
                ? (e.TimeCreated, code, noted is null ? null : HealthParsers.ParseBugcheckParameters(noted))
                : null;
        }
    }
}
