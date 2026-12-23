using Maus.Core.Fixes;
using Maus.Core.Modules.M08Bios;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M01Audit;

/// <summary>Catégorie « Démarrage » : DEP, signature des pilotes, réglages d'horloge, démarrage sécurisé.</summary>
public sealed partial class RiskyChangesAuditModule
{
    private static string BootCategory => T("Démarrage");
    private const string ControlKey = @"SYSTEM\CurrentControlSet\Control";
    private const string SecureBootStateKey = @"SYSTEM\CurrentControlSet\Control\SecureBoot\State";

    private static Check DepCheck => new("M01.dep", T("Prévention de l'exécution des données (DEP)"), BootCategory, Severity.Critical);

    private static Check DriverSigningCheck => new("M01.driver-signing", T("Vérification de la signature des pilotes"), BootCategory, Severity.Critical);

    private static Check TimerCheck => new("M01.boot-timer", T("Réglages d'horloge au démarrage"), BootCategory, Severity.Medium);

    private static Check SecureBootCheck => new("M01.secure-boot", T("Démarrage sécurisé (Secure Boot)"), BootCategory, Severity.Medium);

    /// <summary>Éléments BCD posés par les « optimiseurs » de latence.</summary>
    private static (string Element, string Label)[] TimerTweaks =>
    [
        ("useplatformclock", T("horloge HPET forcée (useplatformclock)")),
        ("useplatformtick", T("tick de plateforme forcé (useplatformtick)")),
        ("disabledynamictick", T("tick dynamique désactivé (disabledynamictick)")),
    ];

    internal const string DepQuery = "SELECT DataExecutionPrevention_SupportPolicy FROM Win32_OperatingSystem";

    private static Finding DetectDep(ICimReader cim, IReadOnlyDictionary<string, string>? bcd)
    {
        var explanation = T("La DEP empêche d'exécuter du code placé dans des zones de mémoire réservées aux données : c'est une barrière de base contre l'exploitation des failles. " +
            "La couper n'apporte aucun gain de performance.");
        var expected = T("OptIn (défaut) ou plus strict");
        var policy = FirstRow(cim.Query(DepQuery))?.GetInt64("DataExecutionPrevention_SupportPolicy");
        string? nx = null;
        _ = bcd?.TryGetValue("nx", out nx);
        var alwaysOff = policy == 0 || string.Equals(nx, "AlwaysOff", StringComparison.OrdinalIgnoreCase);

        if (alwaysOff)
        {
            // Réglage déjà remis (OptIn, OptOut ou AlwaysOn) alors que le démarrage en cours est encore sans DEP : il ne reste qu'à redémarrer.
            var restored = DepOnModes.Contains(nx, StringComparer.OrdinalIgnoreCase);
            return DepCheck.Deviation(
                T("toujours désactivée (AlwaysOff)"),
                expected,
                explanation,
                restored ? RestartOnly : T("Remettre cette protection.") + " " + SuspendBitLockerFirst + BootCommands("bcdedit /set {current} nx OptIn"));
        }

        return policy is null && nx is null
            ? DepCheck.Unknown(T("Réglage de la DEP illisible."))
            : DepCheck.Compliant(DepLabel(policy, nx), expected, explanation);
    }

    /// <summary>Valeurs de <c>nx</c> qui gardent la DEP active (Microsoft Learn, « BCDEdit /set »).</summary>
    private static readonly string[] DepOnModes = ["OptIn", "OptOut", "AlwaysOn"];

    /// <summary>
    /// <c>nx</c>, <c>testsigning</c> et <c>nointegritychecks</c> font partie des réglages de démarrage que BitLocker contrôle par défaut
    /// (Microsoft Learn, « BCD settings and BitLocker ») : les changer peut faire demander la clé de récupération au redémarrage. Les
    /// réglages d'horloge n'en font pas partie.
    /// </summary>
    private static string SuspendBitLockerFirst => T("Si BitLocker chiffre le disque de Windows, suspendez-le d'abord (voir Module 8).");

    /// <summary>
    /// Déjà remis : un seul geste reste. Court exprès : le cadre rouge de l'accueil ne montre que les phrases entières qui tiennent dans
    /// 240 signes, et celle-ci est la seule qui compte.
    /// </summary>
    private static string RestartOnly => SuspendBitLockerFirst + T(" Le réglage est déjà remis pour le prochain démarrage : il ne reste qu'à redémarrer le PC (et non « Arrêter »).");

    /// <summary>Un réglage de démarrage ne se change que par une commande : la marche à suivre, à la suite du conseil.</summary>
    private static string BootCommands(params string[] commands) => AdviceTexts.AdminCommands(commands) + T(" Redémarrez ensuite le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »).");

    private static string DepLabel(long? policy, string? nx) => policy switch
    {
        1 => T("toujours activée (AlwaysOn)"),
        2 => T("activée pour Windows et les programmes compatibles (OptIn)"),
        3 => T("activée pour tous les programmes sauf exceptions (OptOut)"),
        _ => nx ?? T("inconnue"),
    };

    private static Finding DetectDriverSigning(IRegistryReader registry, IReadOnlyDictionary<string, string>? bcd, bool elevated)
    {
        var explanation = T("Windows n'accepte normalement que des pilotes signés. Le mode test ou la désactivation des contrôles d'intégrité laissent charger n'importe quel pilote, " +
            "y compris un pilote malveillant qui aurait tous les droits sur le PC. Plusieurs anti-triche refusent aussi de lancer les jeux dans ce mode.");
        var expected = T("signature exigée");

        // SystemStartOptions (lisible sans droits) reflète le démarrage en cours ; bcdedit (administrateur) le prochain.
        var options = registry.GetString(Hklm, ControlKey, "SystemStartOptions");
        var tokens = new HashSet<string>(
            (options ?? string.Empty).Split([' ', '/'], StringSplitOptions.RemoveEmptyEntries),
            StringComparer.OrdinalIgnoreCase);
        if (bcd is null && options is null)
        {
            // Avec les droits, Windows n'a rien refusé : il n'a pas répondu.
            return elevated
                ? DriverSigningCheck.Unknown(T("Configuration de démarrage illisible (bcdedit)."))
                : DriverSigningCheck.AdminRequired();
        }

        // Élément encore actif dans ce démarrage, mais déjà retiré de la configuration : sa commande échouerait, il suffit de redémarrer.
        var issues = new List<string>();
        var commands = new List<string>();
        if (tokens.Contains("TESTSIGNING") || (bcd is not null && BcdEditParser.IsYes(bcd, "testsigning")))
        {
            issues.Add(T("mode test (testsigning)"));
            AddCommand("testsigning");
        }

        if (tokens.Contains("DISABLE_INTEGRITY_CHECKS") || (bcd is not null && BcdEditParser.IsYes(bcd, "nointegritychecks")))
        {
            issues.Add(T("contrôles d'intégrité désactivés (nointegritychecks)"));
            AddCommand("nointegritychecks");
        }

        return issues.Count == 0
            ? DriverSigningCheck.Compliant(expected, expected, explanation)
            : DriverSigningCheck.Deviation(
                Join(issues),
                expected,
                explanation,
                commands.Count == 0 ? RestartOnly : T("Remettre cette vérification.") + " " + SuspendBitLockerFirst + BootCommands([.. commands]));

        void AddCommand(string element)
        {
            if (bcd is null || BcdEditParser.ReadFlag(bcd, element) != false)
            {
                commands.Add("bcdedit /deletevalue " + element);
            }
        }
    }

    private static Finding DetectTimerTweaks(IReadOnlyDictionary<string, string>? bcd, bool elevated)
    {
        var explanation = T("Des « optimiseurs » forcent l'horloge matérielle HPET ou désactivent le « tick » dynamique pour gagner en réactivité. " +
            "Sur un PC récent, ces réglages augmentent plutôt la latence et la consommation, et font baisser les performances dans les jeux.");
        var expected = T("valeurs par défaut (non définies)");
        if (bcd is null)
        {
            return elevated
                ? TimerCheck.Unknown(T("Configuration de démarrage illisible (bcdedit)."))
                : TimerCheck.AdminRequired();
        }

        var flags = TimerTweaks.Select(t => (t.Element, t.Label, Value: BcdEditParser.ReadFlag(bcd, t.Element))).ToList();
        var tweaks = flags.Where(f => f.Value == true).ToList();
        var unrecognized = flags.Where(f => f.Value is null).Select(f => f.Label).ToList();
        if (tweaks.Count == 0 && unrecognized.Count > 0)
        {
            // Valeur traduite dans une langue que MAUS ne connaît pas : ni « par défaut » en vert, ni écart.
            return TimerCheck.Unknown(T("Valeur non reconnue dans la sortie de bcdedit pour : {0}. MAUS ne peut pas dire si ce réglage est actif.", Join(unrecognized)));
        }

        return tweaks.Count == 0
            ? TimerCheck.Compliant(expected, expected, explanation)
            : TimerCheck.Deviation(
                Join(tweaks.Select(f => f.Label)),
                expected,
                explanation,
                T("Revenir aux réglages d'horloge de Windows.") + BootCommands([.. tweaks.Select(f => "bcdedit /deletevalue " + f.Element)]));
    }

    // Windows 11 demande un PC « Secure Boot capable », pas Secure Boot activé : https://learn.microsoft.com/windows/whats-new/windows-11-requirements
    private static Finding DetectSecureBoot(IRegistryReader registry, int? startupMode, bool isVirtualMachine)
    {
        var explanation = T("Le démarrage sécurisé vérifie qu'un chargeur signé se lance à l'allumage : il bloque les « bootkits », des logiciels malveillants qui s'installent avant Windows. " +
            "Windows 11 demande un PC capable de l'utiliser, et plusieurs jeux protégés par un anti-triche exigent qu'il soit activé.");
        var value = registry.GetDword(Hklm, SecureBootStateKey, "UEFISecureBootEnabled");
        return value switch
        {
            not 1 when startupMode == StartupMode.Legacy =>
                SecureBootCheck.Neutral(StartupMode.LegacyCurrent, null, explanation + " " + StartupMode.LegacyExplanation, StartupMode.LegacyAdvice(isVirtualMachine))
                    with { FormerCurrent = value == 0 ? T("désactivé") : null },
            1 => SecureBootCheck.Compliant(T("activé"), T("activé"), explanation),
            0 => SecureBootCheck.Deviation(
                T("désactivé"),
                T("activé"),
                explanation,
                StartupMode.BeforeChanging(startupMode) + " " + (isVirtualMachine
                    ? StartupMode.InVirtualMachine
                    : T("Activez « Secure Boot » dans les réglages du BIOS/UEFI de la carte mère (voir Module 8) ; MAUS ne peut pas le faire depuis Windows.") + " " + StartupMode.IfItNoLongerStarts)),
            _ when startupMode == StartupMode.Uefi => SecureBootCheck.Unknown(T("État du démarrage sécurisé illisible.")),
            _ => SecureBootCheck.Unknown(T("État du démarrage sécurisé illisible (PC démarré en mode BIOS hérité ?).")),
        };
    }
}
