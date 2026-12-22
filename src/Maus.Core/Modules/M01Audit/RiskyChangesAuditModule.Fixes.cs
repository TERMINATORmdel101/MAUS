using Maus.Core.Fixes;
using Maus.Core.Platform;
using Maus.Core.Rules;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M01Audit;

/// <summary>
/// Étape Plan du Module 1 : retour aux valeurs par défaut de Windows, pour les contrôles qui passent par le registre.
/// Règle des stratégies : restaurer = supprimer la valeur, jamais écrire la valeur « activée ».
/// Les constats Critique sont pré-cochés, les autres restent au choix de l'utilisateur.
/// Defender (exclusions), pare-feu local, BCD, fichier hosts, proxy WinHTTP, tâches et fichier d'échange arrivent dans une étape suivante.
/// </summary>
public sealed partial class RiskyChangesAuditModule : IFixableModule
{
    private const string LocalPolicyFile = @"System32\GroupPolicy\Machine\Registry.pol";

    /// <summary>Type de démarrage d'origine des services surveillés (build 26200 observée ; UCPD n'est jamais touché).</summary>
    private static readonly Dictionary<string, int> DefaultServiceStart = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wuauserv"] = 3,
        ["UsoSvc"] = 2,
        ["WaaSMedicSvc"] = 3,
        ["BITS"] = 3,
        ["CryptSvc"] = 2,
        ["TrustedInstaller"] = 3,
        ["Audiosrv"] = 2,
        ["WSearch"] = 2,
        ["WinDefend"] = 2,
        ["mpssvc"] = 2,
    };

    private static readonly string[] PauseValues =
    [
        "FlightSettingsMaxPauseDays", "PauseUpdatesExpiryTime", "PauseUpdatesStartTime",
        "PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime",
    ];

    /// <summary>
    /// Programmes que la personne peut ouvrir avant l'ouverture de session (MITRE ATT&amp;CK, T1546.008 « Accessibility Features »).
    /// </summary>
    private static readonly HashSet<string> SignInScreenPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "sethc.exe", "utilman.exe", "osk.exe", "Magnify.exe", "Narrator.exe", "DisplaySwitch.exe", "AtBroker.exe",
    };

    /// <summary>Nom courant d'un outil d'accessibilité (même source), et du Gestionnaire des tâches ; <c>null</c> si le nom du fichier est seul connu.</summary>
    private static string? AccessibilityToolName(string program) => program.ToUpperInvariant() switch
    {
        "SETHC.EXE" => T("touches rémanentes"),
        "OSK.EXE" => T("clavier visuel"),
        "MAGNIFY.EXE" => T("Loupe"),
        "NARRATOR.EXE" => T("Narrateur"),
        "TASKMGR.EXE" => T("Gestionnaire des tâches"),
        _ => null,
    };

    /// <summary>
    /// Rôle d'un service, en français courant, et ce que rend sa réactivation. D'après le nom et la description que Windows lui donne
    /// (Services) et « Security guidelines for system services in Windows Server 2016 » (Microsoft Learn) ; WaaSMedicSvc, absent de
    /// cette page : « Enable remediation and protection of Windows Update components » (How-To Geek, « What Is WaaSMedic Agent Exe »).
    /// </summary>
    private static (string Role, string Gain) DescribeService(string name) => name switch
    {
        "wuauserv" => ("Windows Update", UpdateServiceGain),
        "UsoSvc" => (T("orchestrateur des mises à jour"), UpdateServiceGain),
        "WaaSMedicSvc" => (T("réparation de Windows Update"), UpdateServiceGain),
        "BITS" => (T("téléchargements en arrière-plan"), UpdateServiceGain),
        "CryptSvc" => (T("vérification des signatures"), T("Windows peut de nouveau vérifier la signature de ses fichiers.")),
        "TrustedInstaller" => (T("installation des composants de Windows"), T("Windows peut de nouveau installer ses composants et ses mises à jour.")),
        "Audiosrv" => (T("son"), T("Le son peut de nouveau fonctionner.")),
        "WSearch" => (T("recherche"), T("Windows peut de nouveau préparer la recherche dans vos fichiers.")),
        "WinDefend" => (T("antivirus Microsoft Defender"), T("L'antivirus de Windows peut de nouveau démarrer.")),
        "mpssvc" => (T("pare-feu"), T("Le pare-feu de Windows peut de nouveau démarrer.")),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    private static string UpdateServiceGain => T("Une cause de blocage des mises à jour en moins.");

    /// <summary>Début des descriptions qui retirent une stratégie : ce qu'est une stratégie, et ce que la retirer change.</summary>
    private static string PolicyRemovalText => T("Une stratégie est un réglage imposé à Windows. La retirer rend la main à Sécurité Windows.");

    /// <summary>Windows protège ce réglage : l'écriture peut échouer, et le moteur défait alors la correction entière.</summary>
    private static string ProtectedSettingRisk =>
        T("Windows protège ce réglage et peut refuser le changement, même avec les droits administrateur. Dans ce cas, MAUS vous le dit et ce réglage reste comme il était.");

    /// <summary>Services dont Windows protège le démarrage : le conseil et la correction disent tous deux que le changement peut être refusé.</summary>
    internal static bool IsProtectedService(string name) => name is "WinDefend" or "mpssvc" or "WaaSMedicSvc";

    /// <summary>Réserve d'un conseil qui offre de réactiver un de ces services.</summary>
    internal static string WindowsMayRefuse(string services) => T(" Pour {0}, Windows peut refuser le changement.", services);

    /// <summary>Fin d'une description : ce qui a été lu, sans le nom de la valeur, que « Plus de détails » donne déjà.</summary>
    private static string FoundOnThisPc(IEnumerable<string> values) => T(" Trouvé sur ce PC : {0}", Join(values));

    public IReadOnlyList<PlannedChange> Plan(AuditContext context, IReadOnlyList<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(findings);

        var policyFileNote = HasLocalPolicyFile(context)
            ? T("Une stratégie locale (Registry.pol) existe sur ce PC : si elle contient ce réglage, Windows peut le réécrire. MAUS le verra au prochain audit.")
            : null;
        var plan = new PlanBuilder(Id, findings, policyFileNote);
        var registry = context.Registry;

        // L'UAC et sa demande coupés tous les deux : remettre l'UAC seul ne fait rien demander. La demande a sa propre correction, au choix.
        // La Protection de l'administrateur, une fois l'UAC remis, demande toujours un accord : la phrase serait fausse.
        var promptNote = plan.Deviates("M01.uac-prompt", out _) && registry.GetDword(Hklm, UacKey, "ConsentPromptBehaviorAdmin") == 0
                && !ChoseAdministratorProtection(registry, context.Windows)
            ? T("Sur ce PC, la demande elle-même est aussi coupée : faites aussi la correction « {0} », dans la page Corrections, sinon Windows ne vous demandera toujours rien.", T("Remettre la demande d'autorisation de Windows (UAC) par défaut"))
                + AdviceTexts.FromSimpleHome
            : null;

        // Règles du catalogue (stratégies Defender, SmartScreen, mises à jour automatiques, UAC).
        foreach (var change in RegistryRulePlanner.Plan(Id, Rules.Value, findings))
        {
            var finding = plan.Finding(change.Id);
            plan.Changes.Add(change with
            {
                Recommended = finding.Severity == Severity.Critical,
                Risk = change.Risk ?? (change.Id == "M01.uac" ? promptNote : change.Writes.All(w => w.Value is null) ? policyFileNote : null),
            });
        }

        PlanProtections(plan, registry);
        PlanUpdates(plan, context);
        PlanServices(plan, registry);
        PlanWinlogon(plan, registry);
        PlanAppInit(plan, registry);
        PlanDebuggers(plan, registry);
        return plan.Changes;
    }

    /// <summary>Protection en temps réel, confirmation de l'UAC, pare-feu.</summary>
    private static void PlanProtections(PlanBuilder plan, IRegistryReader registry)
    {
        if (plan.Deviates("M01.defender-realtime", out var realtime) && Read(registry, RealtimePolicyKey, "DisableRealtimeMonitoring") is not null)
        {
            // La valeur peut être là sans rien couper (0, ou 1 alors que Defender se dit actif : constat Moyen) : le titre ne dit « coupe » que
            // si l'audit a vu la protection coupée par elle, et le gain vaut dans tous les cas.
            plan.Add(realtime,
                realtime.Severity == Severity.Critical && registry.GetDword(Hklm, RealtimePolicyKey, "DisableRealtimeMonitoring") == 1
                    ? T("Supprimer la stratégie qui coupe la protection en temps réel")
                    : T("Supprimer la stratégie qui règle la protection en temps réel"),
                PolicyRemovalText + " " + T("Si la protection reste coupée ensuite, réactivez-la dans Sécurité Windows > Protection contre les virus et menaces."),
                T("Ce réglage imposé ne vise plus la protection en temps réel, qui se règle dans Sécurité Windows."),
                [Delete(RealtimePolicyKey, "DisableRealtimeMonitoring")],
                risk: ProtectedSettingRisk);
        }

        if (plan.Deviates("M01.uac-prompt", out var uacPrompt))
        {
            plan.Add(uacPrompt, T("Remettre la demande d'autorisation de Windows (UAC) par défaut"),
                T("Windows assombrit de nouveau l'écran et vous demande votre accord avant qu'un programme modifie le PC."),
                T("La demande s'affiche à l'écart des autres programmes."),
                // Un réglage plus strict que le niveau par défaut reste en place : seule une confirmation coupée est remise.
                registry.GetDword(Microsoft.Win32.RegistryHive.LocalMachine, UacKey, "ConsentPromptBehaviorAdmin") == 0
                    ? new[] { Set(UacKey, "ConsentPromptBehaviorAdmin", 5), Set(UacKey, "PromptOnSecureDesktop", 1) }
                    : new[] { Set(UacKey, "PromptOnSecureDesktop", 1) });
        }

        if (plan.Deviates("M01.firewall", out var firewall))
        {
            plan.Add(firewall, T("Supprimer les stratégies qui coupent le pare-feu"),
                PolicyRemovalText + " " + T("Si le pare-feu reste coupé ensuite, réactivez-le dans Sécurité Windows > Pare-feu et protection du réseau."),
                T("Ce réglage ne coupe plus le pare-feu de Windows."),
                FirewallPolicyProfiles.Select(p => p.Key).Distinct(StringComparer.Ordinal)
                    .Where(key => registry.GetDword(Microsoft.Win32.RegistryHive.LocalMachine, FirewallPolicyKey + key, "EnableFirewall") == 0)
                    .Select(key => Delete(FirewallPolicyKey + key, "EnableFirewall")),
                effect: ChangeEffect.Restart);
        }
    }

    /// <summary>
    /// Serveur de mises à jour imposé, version figée, pause. Des valeurs présentes mais inactives ne bloquaient rien : la correction le
    /// dit, comme le constat.
    /// </summary>
    private static void PlanUpdates(PlanBuilder plan, AuditContext context)
    {
        var registry = context.Registry;

        // PC géré : une adresse vide ou celle de ce PC est signalée, mais c'est au service informatique de la changer.
        if (!context.Hardware.IsManaged && plan.Deviates("M01.wu-server", out var wsus))
        {
            var (title, description, gain) = registry.GetDword(Hklm, WuAuPolicyKey, "UseWUServer") == 1
                ? (T("Revenir aux serveurs de mises à jour de Microsoft"),
                    T("Retire le réglage qui impose un autre serveur de mises à jour que ceux de Microsoft. Windows cherche alors ses mises à jour directement chez Microsoft."),
                    T("Les mises à jour ne dépendent plus de ce serveur."))
                : (T("Retirer les restes d'un autre serveur de mises à jour"),
                    T("Retire des valeurs laissées par un réglage qui imposait un autre serveur de mises à jour que ceux de Microsoft. Seules, elles sont inactives."),
                    LeftoverGain);
            plan.Add(wsus, title, description, gain,
                [
                    Delete(WuPolicyKey, "WUServer"), Delete(WuPolicyKey, "WUStatusServer"),
                    Delete(WuPolicyKey, "DoNotConnectToWindowsUpdateInternetLocations"), Delete(WuAuPolicyKey, "UseWUServer"),
                ]);
        }

        if (plan.Deviates("M01.wu-target-version", out var target))
        {
            var (title, description, gain) = registry.GetDword(Hklm, WuPolicyKey, "TargetReleaseVersion") == 1
                ? (T("Ne plus figer la version de Windows"),
                    T("Windows suit de nouveau les versions prises en charge."),
                    T("Les nouvelles versions de Windows peuvent de nouveau s'installer."))
                : (T("Retirer les restes d'un blocage de la version de Windows"),
                    T("Retire des valeurs laissées par un réglage qui figeait la version de Windows. Seules, elles sont inactives."),
                    LeftoverGain);
            plan.Add(target, title, description, gain,
                [Delete(WuPolicyKey, "TargetReleaseVersion"), Delete(WuPolicyKey, "TargetReleaseVersionInfo"), Delete(WuPolicyKey, "ProductVersion")]);
        }

        if (plan.Deviates("M01.wu-pause", out var pause))
        {
            // Sans date de fin à venir, rien n'est en pause : seule la durée permise a été allongée.
            var (title, description, gain) = LatestPauseEnd(ReadPauseEnds(registry)) > context.Now
                ? (T("Reprendre les mises à jour"),
                    T("Supprime la pause en cours et la durée de pause allongée."),
                    T("Les correctifs de sécurité ne sont plus retenus par cette pause."))
                : (T("Remettre la durée de pause prévue par Windows"),
                    T("Supprime la durée de pause allongée, et les dates de pause qui restent."),
                    T("Une pause des mises à jour ne peut plus dépasser la durée prévue par Windows."));
            plan.Add(pause, title, description, gain,
                PauseValues.Select(name => Delete(WuUxSettingsKey, name)));
        }
    }

    private static string LeftoverGain => T("Il ne reste plus de trace de ce blocage.");

    /// <summary>Services de mise à jour et services essentiels désactivés.</summary>
    private static void PlanServices(PlanBuilder plan, IRegistryReader registry)
    {
        foreach (var (check, names) in new[] { ("M01.wu-services", UpdateServices), ("M01.core-services", CoreServices) })
        {
            if (!plan.Deviates(check, out var services))
            {
                continue;
            }

            foreach (var name in names)
            {
                var state = ServiceStart.Read(registry, name);
                if (state.IsDisabled && DefaultServiceStart.TryGetValue(name, out var start))
                {
                    var (role, gain) = DescribeService(name);
                    plan.Add(services, T("Réactiver un service de Windows : {0}", role),
                        T("Le service {0} est désactivé. MAUS lui rend son réglage de démarrage d'origine : Windows pourra de nouveau s'en servir.", name),
                        gain,
                        [Set(@"SYSTEM\CurrentControlSet\Services\" + name, "Start", start)],
                        id: $"{check}.{name}",
                        effect: ChangeEffect.Restart,
                        risk: IsProtectedService(name) ? ProtectedSettingRisk : null);
                }
            }
        }
    }

    /// <summary>
    /// Shell et Userinit détournés à l'ouverture de session. Deux corrections, car une correction qui écrit dans le profil est écartée en
    /// entier quand MAUS tourne sous un autre compte (<see cref="PlannedChange.IsUserScoped"/>) : celle de tout le PC reste alors proposée.
    /// </summary>
    private void PlanWinlogon(PlanBuilder plan, IRegistryReader registry)
    {
        if (plan.Deviates("M01.winlogon", out var winlogon))
        {
            var writes = new List<SettingWrite>();
            var found = new List<string>();
            var shell = registry.GetString(Microsoft.Win32.RegistryHive.LocalMachine, WinlogonKey, "Shell");
            if (IsSet(shell) && !IsDefaultWinlogonEntry(shell, "explorer.exe", _windowsDirectory, _windowsDirectory))
            {
                writes.Add(new SettingWrite(SettingKey.Registry("HKLM", WinlogonKey, "Shell"), SettingValue.Text("explorer.exe")));
                found.Add(shell);
            }

            var userinit = registry.GetString(Microsoft.Win32.RegistryHive.LocalMachine, WinlogonKey, "Userinit");
            if (IsSet(userinit) && !IsDefaultWinlogonEntry(userinit, "userinit.exe", _windowsDirectory + @"\System32", _windowsDirectory))
            {
                writes.Add(new SettingWrite(SettingKey.Registry("HKLM", WinlogonKey, "Userinit"), SettingValue.Text(_windowsDirectory + @"\system32\userinit.exe,")));
                found.Add(userinit);
            }

            var warning = T("Lancez aussi une analyse antivirus complète : un programme ajouté à cet endroit est souvent malveillant.");
            var gain = T("Ce réglage ne lance plus le programme trouvé à l'ouverture de session.");
            plan.Add(winlogon, T("Remettre l'ouverture de session d'origine de Windows, pour tout le PC"),
                T("Remet les programmes d'ouverture de session de Windows prévus pour tous les comptes. Un programme réglé dans un profil n'est pas touché.") + FoundOnThisPc(found),
                gain,
                writes, effect: ChangeEffect.SignOut,
                warning: warning);

            var userShell = registry.GetString(Microsoft.Win32.RegistryHive.CurrentUser, WinlogonKey, "Shell");
            if (IsSet(userShell) && !IsDefaultWinlogonEntry(userShell, "explorer.exe", _windowsDirectory, _windowsDirectory))
            {
                plan.Add(winlogon, T("Remettre l'ouverture de session d'origine de Windows, dans votre profil"),
                    T("Retire le programme réglé dans votre profil : à l'ouverture de votre session, Windows lance de nouveau celui prévu pour tous les comptes, normalement le Bureau.") + FoundOnThisPc([userShell]),
                    gain,
                    [new SettingWrite(SettingKey.Registry("HKCU", WinlogonKey, "Shell"), null)],
                    id: "M01.winlogon.profile",
                    effect: ChangeEffect.SignOut,
                    warning: warning);
            }
        }
    }

    /// <summary>Bibliothèques injectées dans tous les programmes (AppInit_DLLs).</summary>
    private static void PlanAppInit(PlanBuilder plan, IRegistryReader registry)
    {
        if (plan.Deviates("M01.appinit", out var appInit))
        {
            var writes = new List<SettingWrite>();
            var found = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in AppInitKeys)
            {
                var files = registry.GetString(Microsoft.Win32.RegistryHive.LocalMachine, key, "AppInit_DLLs");
                if (!IsSet(files))
                {
                    continue;
                }

                found.Add(files.Trim());
                writes.Add(new SettingWrite(SettingKey.Registry("HKLM", key, "AppInit_DLLs"), SettingValue.Text(string.Empty)));
                writes.Add(Set(key, "LoadAppInit_DLLs", 0));
            }

            plan.Add(appInit, T("Empêcher un fichier ajouté de se charger dans presque tous les programmes"),
                T("Vide la liste des fichiers que Windows peut charger dans presque tous les programmes qui s'ouvrent. Ce mécanisme ancien sert surtout aux logiciels malveillants et publicitaires.") + FoundOnThisPc(found),
                T("Cette liste ne peut plus rien charger dans les programmes que vous ouvrez."),
                writes,
                effect: ChangeEffect.Restart,
                warning: T("Lancez aussi une analyse antivirus complète."));
        }
    }

    /// <summary>Programmes détournés par un « débogueur » (Image File Execution Options).</summary>
    private static void PlanDebuggers(PlanBuilder plan, IRegistryReader registry)
    {
        if (plan.Deviates("M01.ifeo-debugger", out var ifeo))
        {
            foreach (var root in IfeoKeys)
            {
                foreach (var program in SafeSubKeys(registry, root))
                {
                    var path = $@"{root}\{program}";
                    string? debugger;
                    try
                    {
                        debugger = registry.GetString(Microsoft.Win32.RegistryHive.LocalMachine, path, "Debugger");
                    }
                    catch (MausAccessDeniedException)
                    {
                        continue;
                    }

                    // Même programme sous les deux clés (64 et 32 bits) : une seule correction, tout est remis ou rien.
                    var sameProgram = plan.Changes.FindIndex(c => c.Id == $"M01.ifeo-debugger.{program.ToLowerInvariant()}");
                    if (IsSet(debugger) && sameProgram >= 0)
                    {
                        plan.Changes[sameProgram] = plan.Changes[sameProgram] with { Writes = [.. plan.Changes[sameProgram].Writes, Delete(path, "Debugger")] };
                    }
                    else if (IsSet(debugger))
                    {
                        plan.Add(ifeo, T("Supprimer le détournement de {0}", program),
                            T("{0} est actuellement remplacé par : {1}", AccessibilityToolName(program) is { } tool ? T("{0} ({1})", program, tool) : program, debugger),
                            T("Windows ouvre de nouveau {0}, et non le programme mis à sa place.", program),
                            [Delete(path, "Debugger")],
                            id: $"M01.ifeo-debugger.{program.ToLowerInvariant()}",
                            warning: SignInScreenPrograms.Contains(program)
                                ? T("Windows peut ouvrir ce programme dès l'écran de connexion, avant toute ouverture de session : un autre programme mis à sa place s'y ouvre aussi. Si ce remplacement ne vient pas de vous, retirez-le et lancez une analyse antivirus complète.")
                                : T("Vérifiez d'abord : certains outils légitimes (Process Explorer qui remplace le Gestionnaire des tâches) utilisent ce mécanisme."));
                        plan.Changes[^1] = plan.Changes[^1] with { Recommended = false };
                    }
                }
            }
        }
    }

    /// <summary>Constats du dernier audit et corrections déjà prévues, partagés par les étapes de <see cref="Plan"/>.</summary>
    private sealed class PlanBuilder(string moduleId, IReadOnlyList<Finding> findings, string? policyFileNote)
    {
        private readonly Dictionary<string, Finding> _byId = findings.ToDictionary(f => f.Id, StringComparer.Ordinal);

        public List<PlannedChange> Changes { get; } = [];

        public Finding Finding(string id) => _byId[id];

        /// <summary>
        /// Le constat existe et s'écarte de la valeur attendue. <see cref="Finding.Fixable"/> n'est plus lu (lot K7) : il dit seulement
        /// si la correction est pré-cochée. Ce verrou n'écartait rien : chaque contrôle appelé ici est déclaré corrigeable, et tous ses
        /// écarts l'étaient ; une simple information (PC géré, marque « voulu ») ou un constat indéterminé n'est pas un écart.
        /// </summary>
        public bool Deviates(string id, out Finding finding) =>
            _byId.TryGetValue(id, out finding!) && finding.Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem;

        /// <param name="gain">Vrai pour cette correction seule : pas de gain commun à toutes.</param>
        public void Add(Finding finding, string title, string description, string gain, IEnumerable<SettingWrite> writes, string? id = null, ChangeEffect effect = ChangeEffect.Immediate, string? risk = null, string? warning = null)
        {
            var list = writes.ToList();
            if (list.Count == 0)
            {
                return;
            }

            var isPolicy = list.Any(w => w.Value is null && (w.Key.Path ?? string.Empty).Contains(@"\Policies\", StringComparison.OrdinalIgnoreCase));
            Changes.Add(new PlannedChange
            {
                Id = id ?? finding.Id,
                FindingId = id is null ? null : finding.Id,
                ModuleId = moduleId,
                Title = title,
                Description = description,
                Category = finding.Category,
                Gain = gain,
                Risk = risk ?? (isPolicy ? policyFileNote : null),
                Warning = warning,
                Effect = effect,
                Recommended = finding.Severity == Severity.Critical,
                Writes = list,
            });
        }
    }

    private bool HasLocalPolicyFile(AuditContext context) => context.Files.FileExists(_windowsDirectory + @"\" + LocalPolicyFile);

    private static IReadOnlyList<string> SafeSubKeys(IRegistryReader registry, string path) =>
        RegistryReaderExtensions.OrNull(() => registry.GetSubKeyNames(Microsoft.Win32.RegistryHive.LocalMachine, path)) ?? [];

    private static object? Read(IRegistryReader registry, string path, string name) =>
        RegistryReaderExtensions.OrNull(() => registry.GetValue(Microsoft.Win32.RegistryHive.LocalMachine, path, name));

    private static SettingWrite Delete(string path, string name) => new(SettingKey.Registry("HKLM", path, name), null);

    private static SettingWrite Set(string path, string name, int value) => new(SettingKey.Registry("HKLM", path, name), SettingValue.Dword(value));
}
