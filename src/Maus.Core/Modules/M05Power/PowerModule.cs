using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M05Power;

/// <summary>
/// Module 5 — Alimentation. Compare le mode de gestion actif et les modes d'alimentation (secteur, batterie)
/// au réglage proposé pour le profil du PC : fixe, fixe Ryzen X3D à deux CCD, fixe Intel hybride ou portable.
/// Vérifie aussi le démarrage rapide, la veille moderne et les utilitaires constructeur. Le démarrage rapide, « Utilisation normale » sur un
/// fixe ordinaire et le mode qu'un utilitaire constructeur peut avoir réglé sont laissés au choix (<see cref="Finding.IsChoice"/>).
/// L'économiseur d'énergie de Windows actif sur un PC branché est dit, sans en faire un défaut.
/// </summary>
public sealed class PowerModule : Fixes.IFixableModule
{
    internal const string SchemesKey = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
    internal const string PowerKey = @"SYSTEM\CurrentControlSet\Control\Power";
    internal const string SessionPowerKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Power";
    internal const string PowerPolicyKey = @"SOFTWARE\Policies\Microsoft\Power\PowerSettings";
    internal const string X3DServiceQuery = "SELECT Name, State FROM Win32_Service WHERE Name = 'amd3dvcacheSvc'";

    /// <summary>
    /// Page d'alimentation des Paramètres (« Power &amp; sleep », Microsoft Learn « Launch Windows Settings ») : là où se choisit le mode d'alimentation.
    /// Le mode de gestion et le démarrage rapide se règlent dans le Panneau de configuration, qui n'a pas d'adresse ms-settings.
    /// </summary>
    internal const string PowerSettingsPage = "ms-settings:powersleep";

    /// <summary>
    /// Chemin de cette page, dont Windows 11 change le nom selon que le PC a une batterie ou non. Relevé le 22/12/2026 : textes de Windows 11
    /// en français, support.microsoft.com (« Power settings in Windows 11 ») et elevenforum.com (« Change Power Mode in Windows 11 »).
    /// </summary>
    internal static string PowerSettingsPath(HardwareProfile hardware) => hardware.HasBattery || hardware.FormFactor == FormFactor.Laptop
        ? T("Paramètres > Système > Batterie et alimentation")
        : T("Paramètres > Système > Marche/Arrêt");

    private static string PlanCategory => T("Mode de gestion");
    private static string ModeCategory => T("Mode d'alimentation");
    private static string StartupCategory => T("Démarrage et veille");
    private static string HardwareCategory => T("Matériel et utilitaires");

    /// <summary>Dite partout où MAUS propose un mode plus rapide (décision du porteur du 22/12/2026 : l'honnêteté d'abord).</summary>
    public static string FasterModeNote => T("Le PC peut consommer un peu plus, et vous ne remarquerez peut-être aucune différence.");

    /// <summary>Mesure interne du constat M05.power-plan : 1 si powercfg liste « Haute performance », 0 sinon.</summary>
    private const string HighPerformanceListedMeasure = "high-performance-listed";

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan EffectiveModeTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Windows 11 24H2 : la première version qui a <see cref="EnergySaver.Status"/>, et dont l'économiseur se règle pour rester actif sur un PC
    /// branché (Microsoft Learn, « Energy Saver », lu le 26/12/2026). Avant elle, l'économiseur de batterie s'arrête dès que le PC est branché
    /// (« EnergySaverStatus Enum »), mais une stratégie peut lui fixer un seuil sur secteur (EnergySaverBatteryThresholdPluggedIn, « Power Policy
    /// CSP ») : le mode effectif, lu de toute façon, le dit alors.
    /// </summary>
    private const int EnergySaverBuild = 26100;

    private readonly IPowerPlatform _platform;

    public PowerModule()
        : this(new Win32PowerPlatform())
    {
    }

    internal PowerModule(IPowerPlatform platform)
    {
        _platform = platform;
    }

    /// <summary>Profil qui décide du réglage proposé.</summary>
    internal enum PowerProfile
    {
        Unknown,
        Desktop,
        DesktopX3D,
        DesktopHybrid,
        DesktopModernStandby,
        Laptop,
    }

    public string Id => "M05";

    public string Title => T("Alimentation");

    public int Order => 50;

    public async Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var registry = context.Registry;
        var listed = await ReadSchemeListAsync(context.Commands, cancellationToken).ConfigureAwait(false);
        var powerPage = PowerSettingsPath(context.Hardware);
        var capabilities = CallPlatform(_platform.GetCapabilities);
        var efficiencyClasses = CallPlatform(() => _platform.GetEfficiencyClassCount());
        var isIntelHybrid = context.Hardware.Cpu.Vendor == HardwareVendor.Intel && efficiencyClasses > 1;
        var profile = DetermineProfile(context.Hardware, isIntelHybrid, capabilities, listed);
        // Un choix de portable resté enregistré ne compte pas sur un PC fixe.
        var laptopChoice = profile == PowerProfile.Laptop ? context.Preferences.LaptopPower : LaptopPowerChoice.NotChosen;

        // Portable Ryzen X3D à deux CCD sans choix de la personne : MAUS ne conseille aucun mode sur secteur, comme sur un fixe.
        var noAdviceOnAc = profile == PowerProfile.Laptop && context.Hardware.Cpu.IsAsymmetricDualCcdX3D && laptopChoice == LaptopPowerChoice.NotChosen;
        var plan = ReadActivePlan(registry, listed);
        var highPerformanceMissing = IsHighPerformanceMissing(capabilities, listed) && plan?.Kind is not (SchemeKind.HighPerformance or SchemeKind.UltimatePerformance);
        var overlays = ReadOverlays(registry);
        var effectiveMode = await ReadEffectiveModeAsync(cancellationToken).ConfigureAwait(false);

        var oemUtilities = OemPowerUtilities.Detect(context);
        var planFinding = EvaluatePlan(plan, profile, laptopChoice, context.Hardware.Cpu.IsAsymmetricDualCcdX3D, overlays, HasPlanPolicy(registry), !string.IsNullOrWhiteSpace(context.Hardware.Cpu.Name), HighPerformanceAvailable(registry, listed), highPerformanceMissing, powerPage, AdviceTexts.FixesThisPc(context));
        if (planFinding.Fixable && !planFinding.IsChoice)
        {
            // Lot K7 : sans droits, l'accueil simple range le constat d'après Fixable ; il ne dit « corrigeable » que si le Plan
            // pré-coche sa correction. Laissé au choix, il n'est pas sur l'accueil, et sa correction est toujours proposée.
            planFinding = planFinding with { Fixable = PlanPreselectsFix(context.Hardware, isIntelHybrid, capabilities, listed, registry, context.Preferences.LaptopPower, oemUtilities.Count > 0) };
        }

        // L'économiseur d'énergie est dit par le constat du mode sur secteur, ou par celui du mode de gestion quand le premier n'existe pas (fixe
        // ordinaire). Un autre mode qu'« Utilisation normale », s'il est à changer, garde sa raison : l'accueil simple la montre avec sa correction.
        var energySaverOnAc = IsEnergySaverOnAc(context.Windows, effectiveMode);
        var hasAcMode = plan?.Kind == SchemeKind.Balanced && profile is PowerProfile.Laptop or PowerProfile.DesktopX3D or PowerProfile.DesktopHybrid or PowerProfile.DesktopModernStandby;
        if (energySaverOnAc && !hasAcMode && (plan?.Kind == SchemeKind.Balanced || !planFinding.IsDeviation))
        {
            planFinding = WithEnergySaver(planFinding, powerPage);
        }

        var findings = new List<Finding>
        {
            // Mesure interne pour l'étape Plan : ce que powercfg a listé, absente si powercfg n'a pas répondu.
            listed is null
                ? planFinding
                : planFinding with { Measures = new Dictionary<string, double> { [HighPerformanceListedMeasure] = listed.Any(s => s.Guid == PowerSchemes.HighPerformance) ? 1 : 0 } },
        };
        if (hasAcMode)
        {
            var acMode = EvaluateAcMode(overlays, profile, noAdviceOnAc, context.Preferences.LaptopPower, oemUtilities, powerPage);
            findings.Add(energySaverOnAc ? WithEnergySaver(acMode, powerPage) : acMode);
            if (profile == PowerProfile.Laptop)
            {
                findings.Add(EvaluateDcMode(overlays, context.Preferences.LaptopPower, oemUtilities, powerPage));
            }
        }

        findings.Add(EvaluateFastStartup(registry, capabilities));
        if (context.Hardware.Cpu.IsAsymmetricDualCcdX3D)
        {
            findings.Add(EvaluateX3DOptimizer(context.Cim, registry));
        }

        findings.Add(DescribeOemUtilities(oemUtilities, laptopChoice));
        findings.Add(DescribeEffectiveMode(effectiveMode));
        findings.Add(DescribeModernStandby(capabilities));
        findings.Add(WakeReport.Detect(context, CallPlatform(_platform.GetWakeArmedDevices), StartupCategory, modernStandby: capabilities?.AoAc));
        if (isIntelHybrid)
        {
            // Sur un portable, le mode attendu est toujours « Utilisation normale » (EvaluatePlan) : l'autre n'est pas cité.
            findings.Add(DescribeHybridCpu(context.Hardware.Cpu, highPerformanceMissing || profile == PowerProfile.Laptop, laptopChoice));
        }

        if (profile == PowerProfile.Laptop)
        {
            findings.Add(DescribeLaptopChoice(context.Preferences.LaptopPower, context.Hardware.Cpu.IsAsymmetricDualCcdX3D, context));
        }

        findings.Add(DescribeProfile(context.Hardware, profile, capabilities));
        return findings;
    }

    /// <summary>
    /// Étape Plan : mode de gestion (API documentée <c>PowerSetActiveScheme</c>) et démarrage rapide.
    /// Les modes secteur et batterie passent par des fonctions non documentées : ils restent guidés vers Paramètres pour l'instant.
    /// Passer un fixe en « Haute performance » augmente la consommation au repos : proposé, jamais pré-coché. Couper le démarrage rapide non plus :
    /// l'allumage peut en être ralenti.
    /// </summary>
    public IReadOnlyList<Fixes.PlannedChange> Plan(AuditContext context, IReadOnlyList<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(context);

        var byId = findings.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var changes = new List<Fixes.PlannedChange>();

        // Lot K7 : ce verrou lisait plan.Fixable, qui valait exactement « à améliorer et pas de stratégie » pour ce constat. Fixable
        // ne dit plus que « correction pré-cochée » : la stratégie est relue ici, par la même fonction que l'audit.
        if (byId.TryGetValue("M05.power-plan", out var plan) && plan.IsDeviation && !HasPlanPolicy(context.Registry))
        {
            var capabilities = CallPlatform(_platform.GetCapabilities);
            var hybrid = context.Hardware.Cpu.Vendor == HardwareVendor.Intel && CallPlatform(() => _platform.GetEfficiencyClassCount()) > 1;
            var profile = DetermineProfile(context.Hardware, hybrid, capabilities, listed: null);
            // La liste de powercfg d'abord, comme le constat ; le registre seulement si elle n'a pas pu être lue.
            var highPerformanceAvailable = plan.Measures?.TryGetValue(HighPerformanceListedMeasure, out var listedValue) == true
                ? listedValue > 0
                : HighPerformanceAvailable(context.Registry, listed: null) == true;
            var target = profile == PowerProfile.Desktop && highPerformanceAvailable
                ? PowerSchemes.HighPerformance
                : PowerSchemes.Balanced;
            var toHighPerformance = target == PowerSchemes.HighPerformance;

            // Mode personnalisé actif (peut-être celui du fabricant du PC) : remplacé seulement si l'utilisateur coche la correction.
            var activeKind = ReadActivePlan(context.Registry, listed: null)?.Kind;
            var fromCustom = activeKind == SchemeKind.Other;

            // Rien à proposer si la cible est déjà le mode actif : la correction n'aurait aucun effet.
            if (CallPlatform(_platform.GetActiveScheme) != target)
            {
                var change = new Fixes.PlannedChange
                {
                    Id = plan.Id,
                    ModuleId = Id,
                    Title = T("Passer au mode de gestion « {0} »", PowerSchemes.Label(toHighPerformance ? SchemeKind.HighPerformance : SchemeKind.Balanced)),
                    // Cette correction ne touche pas à l'économiseur d'énergie : sa phrase reste au constat.
                    Description = plan.Explanation.Replace(EnergySaverNote + " ", string.Empty, StringComparison.Ordinal),
                    Category = PlanCategory,
                    Gain = toHighPerformance
                        ? T("Le processeur reste plus souvent à haute fréquence.")
                        : T("Le mode d'alimentation redevient réglable dans {0}.", PowerSettingsPath(context.Hardware)),
                    Risk = toHighPerformance || activeKind == SchemeKind.PowerSaver ? FasterModeNote : null,
                    Recommended = !toHighPerformance && !fromCustom && !KeepsOemSettings(profile, context.Preferences.LaptopPower, activeKind, () => OemPowerUtilities.Detect(context).Count > 0),
                    Writes = [new Fixes.SettingWrite(Fixes.SettingKey.ActivePowerScheme, Fixes.SettingValue.Text(target.ToString("D")))],
                };

                // L'explication, reprise dans la description, dit déjà que « Utilisation normale » est un bon choix.
                changes.Add(plan.IsChoice ? change.AsChoice(string.Empty) : change);
            }
        }

        if (byId.TryGetValue("M05.fast-startup", out var fastStartup) && fastStartup.Fixable && fastStartup.IsDeviation)
        {
            changes.Add(new Fixes.PlannedChange
            {
                Id = fastStartup.Id,
                ModuleId = Id,
                Title = T("Désactiver le démarrage rapide"),
                Description = T("Le noyau et les pilotes repartent de zéro à chaque allumage ; la veille prolongée n'est pas touchée."),
                Category = StartupCategory,
                Gain = T("Démarrages plus propres, sans gain de vitesse."),
                Risk = T("L'allumage peut être un peu plus lent."),
                Writes = [new Fixes.SettingWrite(Fixes.SettingKey.Registry("HKLM", SessionPowerKey, "HiberbootEnabled"), Fixes.SettingValue.Dword(0))],
            }.AsChoice(T(" À choisir seulement si vous préférez un démarrage complet à chaque allumage.")));
        }

        return changes;
    }

    internal static PowerProfile DetermineProfile(HardwareProfile hardware, bool isIntelHybrid, PowerCapabilities? capabilities, IReadOnlyList<ListedScheme>? listed)
    {
        switch (hardware.FormFactor)
        {
            case FormFactor.Laptop:
                return PowerProfile.Laptop;
            case FormFactor.Unknown:
                return PowerProfile.Unknown;
        }

        if (hardware.Cpu.IsAsymmetricDualCcdX3D)
        {
            return PowerProfile.DesktopX3D;
        }

        if (isIntelHybrid)
        {
            return PowerProfile.DesktopHybrid;
        }

        return IsHighPerformanceMissing(capabilities, listed) ? PowerProfile.DesktopModernStandby : PowerProfile.Desktop;
    }

    /// <summary>
    /// PC en veille moderne dont la liste des modes, bien lue, n'a pas « Haute performance » : ces PC n'acceptent qu'« Utilisation
    /// normale » ou un mode qui en dérive (Microsoft Learn, « Power Policy Settings », lu le 22/12/2026). Liste illisible : <c>false</c>.
    /// </summary>
    private static bool IsHighPerformanceMissing(PowerCapabilities? capabilities, IReadOnlyList<ListedScheme>? listed) =>
        capabilities?.AoAc == true
        && listed?.Any(s => s.Guid == PowerSchemes.HighPerformance || PowerSchemes.Classify(s.Guid, null, s.Name) is SchemeKind.HighPerformance or SchemeKind.UltimatePerformance) == false;

    /// <summary>Mode de gestion actif : API, sinon « * » de <c>powercfg /list</c>, sinon registre.</summary>
    private ActivePlan? ReadActivePlan(IRegistryReader registry, IReadOnlyList<ListedScheme>? listed)
    {
        var guid = CallPlatform(_platform.GetActiveScheme)
            ?? listed?.FirstOrDefault(s => s.IsActive)?.Guid
            ?? (Guid.TryParse(TryRegistry(() => registry.GetString(RegistryHive.LocalMachine, SchemesKey, "ActivePowerScheme")), out var fromRegistry) ? (Guid?)fromRegistry : null);
        if (guid is null)
        {
            return null;
        }

        var listedName = listed?.FirstOrDefault(s => s.Guid == guid)?.Name;
        var friendlyName = TryRegistry(() => registry.GetString(RegistryHive.LocalMachine, $@"{SchemesKey}\{guid.Value:D}", "FriendlyName"));
        var kind = PowerSchemes.Classify(guid.Value, friendlyName, listedName);
        var name = string.IsNullOrWhiteSpace(listedName) ? (kind == SchemeKind.Other ? T("mode personnalisé ({0:D})", guid.Value) : PowerSchemes.Label(kind)) : listedName;
        return new ActivePlan(guid.Value, kind, name);
    }

    private static async Task<IReadOnlyList<ListedScheme>?> ReadSchemeListAsync(ICommandRunner commands, CancellationToken cancellationToken)
    {
        try
        {
            var result = await commands.RunAsync("powercfg", ["/list"], CommandTimeout, cancellationToken).ConfigureAwait(false);
            if (result.TimedOut || result.ExitCode != 0)
            {
                return null;
            }

            var schemes = PowerSchemes.ParseList(result.StandardOutput);
            return schemes.Count > 0 ? schemes : null;
        }
        catch (Exception ex) when (ex is DataSourceUnavailableException or MausAccessDeniedException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Modes d'alimentation choisis dans Paramètres, stockés par Windows 11 sous forme de GUID texte ; absents, ils valent « Équilibré ».</summary>
    internal static OverlayState? ReadOverlays(IRegistryReader registry)
    {
        try
        {
            return new OverlayState(
                ParseOverlay(registry.GetString(RegistryHive.LocalMachine, SchemesKey, "ActiveOverlayAcPowerScheme")),
                ParseOverlay(registry.GetString(RegistryHive.LocalMachine, SchemesKey, "ActiveOverlayDcPowerScheme")));
        }
        catch (MausAccessDeniedException)
        {
            return null;
        }
    }

    private static OverlayValue ParseOverlay(string? raw) => raw switch
    {
        null => new OverlayValue(PowerSchemes.OverlayBalanced, IsDefault: true, IsValid: true),
        _ when Guid.TryParse(raw.Trim(), out var guid) => new OverlayValue(guid, IsDefault: false, IsValid: true),
        _ => new OverlayValue(Guid.Empty, IsDefault: false, IsValid: false),
    };

    private static bool HasPlanPolicy(IRegistryReader registry) =>
        TryRegistry(() => registry.GetString(RegistryHive.LocalMachine, PowerPolicyKey, "ActivePowerScheme")) is { Length: > 0 };

    /// <summary>
    /// Windows propose-t-il « Haute performance » (son identifiant exact, celui que la correction active) ? La liste de powercfg
    /// d'abord, le registre seulement si elle n'a pas pu être lue ; <c>null</c> si aucun des deux n'est lisible. Le constat et la
    /// correction s'appuient sur cette même réponse.
    /// </summary>
    private static bool? HighPerformanceAvailable(IRegistryReader registry, IReadOnlyList<ListedScheme>? listed)
    {
        if (listed is not null)
        {
            return listed.Any(s => s.Guid == PowerSchemes.HighPerformance);
        }

        return TryRegistry(() => registry.KeyExists(RegistryHive.LocalMachine, $@"{SchemesKey}\{PowerSchemes.HighPerformance:D}") ? "1" : "0") switch
        {
            "1" => true,
            "0" => false,
            _ => null,
        };
    }

    /// <summary>
    /// L'étape Plan pré-coche-t-elle sa correction du mode de gestion ? Même calcul que <see cref="Plan"/>, sans rien changer à celle-ci :
    /// même profil (sans la liste de powercfg), même cible, puis correction pré-cochée seulement si la cible est « Utilisation normale »
    /// (« Haute performance » est proposé sans être coché), si elle n'est pas déjà active et si le mode actif n'est pas personnalisé.
    /// </summary>
    private bool PlanPreselectsFix(HardwareProfile hardware, bool isIntelHybrid, PowerCapabilities? capabilities, IReadOnlyList<ListedScheme>? listed, IRegistryReader registry, LaptopPowerChoice laptopChoice, bool hasOemUtility)
    {
        var profile = DetermineProfile(hardware, isIntelHybrid, capabilities, listed: null);

        // Le Plan relit la mesure HighPerformanceListedMeasure, présente seulement quand powercfg a listé les modes.
        var target = profile == PowerProfile.Desktop && HighPerformanceAvailable(registry, listed) == true
            ? PowerSchemes.HighPerformance
            : PowerSchemes.Balanced;

        return target != PowerSchemes.HighPerformance
            && CallPlatform(_platform.GetActiveScheme) != target
            && ReadActivePlan(registry, listed: null)?.Kind is var activeKind
            && activeKind != SchemeKind.Other
            && !KeepsOemSettings(profile, laptopChoice, activeKind, () => hasOemUtility);
    }

    /// <summary>
    /// Portable sans choix de la personne, déjà en « Haute performance », « Performances optimales » ou « Économie d'énergie » avec un
    /// utilitaire du constructeur : MAUS écrit ne pas écraser les réglages de ces utilitaires, le passage à « Utilisation normale » est
    /// proposé sans être pré-coché.
    /// </summary>
    private static bool KeepsOemSettings(PowerProfile profile, LaptopPowerChoice choice, SchemeKind? activeKind, Func<bool> hasOemUtility) =>
        profile == PowerProfile.Laptop
        && choice == LaptopPowerChoice.NotChosen
        && activeKind is SchemeKind.HighPerformance or SchemeKind.UltimatePerformance or SchemeKind.PowerSaver
        && hasOemUtility();

    private static Finding EvaluatePlan(ActivePlan? plan, PowerProfile profile, LaptopPowerChoice laptopChoice, bool twoCoreGroups, OverlayState? overlays, bool imposedByPolicy, bool cpuKnown, bool? highPerformanceAvailable, bool highPerformanceMissing, string powerPage, bool fixesThisPc)
    {
        const string id = "M05.power-plan";
        var title = T("Mode de gestion de l'alimentation");
        if (plan is null)
        {
            return Finding.Unknown(id, title, T("Lecture du mode de gestion actif impossible."), PlanCategory);
        }

        var policyNote = imposedByPolicy
            ? T(" Ce mode est imposé par une stratégie (organisation ou script) : il se change par cette stratégie, pas dans les Options d'alimentation.")
            : string.Empty;
        var current = plan.Name;
        if (plan.Kind == SchemeKind.Balanced && profile is PowerProfile.Desktop && overlays?.Ac is { IsValid: true } ac)
        {
            current += T(" (mode {0})", PowerSchemes.OverlayLabel(ac.Guid));
        }

        if (profile == PowerProfile.Unknown)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = PlanCategory,
                Status = FindingStatus.Info,
                Current = current,
                Explanation = T("MAUS n'a pas pu déterminer si ce PC est fixe ou portable : aucune recommandation n'est faite sur le mode de gestion.") + policyNote,
            };
        }

        // Processeur non identifié sur un fixe : « Haute performance » serait conseillé à l'aveugle, y compris à un Ryzen X3D à deux CCD.
        if (profile == PowerProfile.Desktop && !cpuKnown)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = PlanCategory,
                Status = FindingStatus.Info,
                Current = current,
                Explanation = T("Le processeur n'a pas pu être identifié : MAUS ne fait pas de recommandation sur le mode de gestion, car le bon choix en dépend (sur certains processeurs AMD à deux groupes de cœurs, « Haute performance » est déconseillé).") + policyNote,
            };
        }

        // « Utilisation normale » avec « Meilleures performances » sur secteur vaut « Haute performance » (choix du porteur du 22/12/2026).
        var bestPerformanceMode = plan.Kind == SchemeKind.Balanced && overlays?.Ac is { IsValid: true } acMode && acMode.Guid == PowerSchemes.OverlayBestPerformance;

        // Présence de « Haute performance » illisible : « Utilisation normale » n'est dit ni conforme, ni à changer.
        if (profile == PowerProfile.Desktop && plan.Kind == SchemeKind.Balanced && highPerformanceAvailable is null && !bestPerformanceMode)
        {
            return Finding.Unknown(id, title, T("La liste des modes de gestion de ce PC n'a pas pu être lue : MAUS ne sait pas si « Haute performance » est disponible."), PlanCategory);
        }

        // Mode d'alimentation illisible : c'est peut-être déjà « Meilleures performances ».
        if (profile == PowerProfile.Desktop && plan.Kind == SchemeKind.Balanced && highPerformanceAvailable == true && overlays?.Ac is not { IsValid: true })
        {
            return overlays is null
                ? Finding.AdminRequired(id, title, PlanCategory)
                : Finding.Unknown(id, title, T("Valeur du mode d'alimentation illisible."), PlanCategory);
        }

        // Un mode accepté est toujours cité dans ce qui est attendu.
        var fasterModes = plan.Kind == SchemeKind.UltimatePerformance
            ? T("Haute performance, Performances optimales, ou Utilisation normale avec Meilleures performances")
            : T("Utilisation normale avec Meilleures performances, ou Haute performance");
        var fasterPlanActive = plan.Kind is SchemeKind.HighPerformance or SchemeKind.UltimatePerformance;

        var (compliant, expected, explanation, advice) = profile switch
        {
            PowerProfile.DesktopX3D => (
                plan.Kind == SchemeKind.Balanced,
                T("Utilisation normale"),
                T("MAUS conseille le mode « Utilisation normale » pour placer vos jeux sur les bons cœurs. Votre processeur a deux groupes de cœurs, dont un seul a le V-Cache (plus de mémoire rapide) : ce mode laisse le pilote AMD et la Game Bar mettre l'autre groupe en sommeil pendant un jeu ; « Haute performance » empêche ce tri (voir aussi le Module 7)."),
                T("Revenir au mode « Utilisation normale » (Panneau de configuration > Options d'alimentation). Vous pouvez garder « Haute performance » si vous le préférez, en sachant que vos jeux risquent de tourner sur les cœurs sans V-Cache.")),
            PowerProfile.DesktopHybrid when highPerformanceMissing => (
                plan.Kind == SchemeKind.Balanced,
                T("Utilisation normale avec Meilleures performances"),
                T("Sur un processeur Intel hybride (cœurs P et E), « Utilisation normale » avec le mode « Meilleures performances » laisse Windows répartir les tâches entre les deux types de cœurs."),
                T("Choisir « Utilisation normale » dans les Options d'alimentation, puis le mode « Meilleures performances » dans {0}.", powerPage)),
            PowerProfile.DesktopHybrid => (
                plan.Kind == SchemeKind.Balanced || fasterPlanActive,
                fasterModes,
                T("Sur un processeur Intel hybride (cœurs P et E), « Utilisation normale » avec le mode « Meilleures performances » laisse Windows répartir les tâches entre les deux types de cœurs ; « Haute performance » reste un choix valable. Aucune consigne officielle d'Intel ne tranche."),
                T("Choisir « Utilisation normale » puis le mode « Meilleures performances » dans {0}, ou « Haute performance » dans les Options d'alimentation.", powerPage)),
            PowerProfile.DesktopModernStandby => (
                plan.Kind == SchemeKind.Balanced || fasterPlanActive,
                fasterPlanActive ? fasterModes : T("Utilisation normale avec Meilleures performances"),
                fasterPlanActive
                    ? T("Ce PC utilise la veille moderne : « Utilisation normale » avec le mode « Meilleures performances » lui convient. Le mode actuel reste un choix valable.")
                    : T("Ce PC en veille moderne n'expose pas le mode « Haute performance » : « Utilisation normale » avec le mode « Meilleures performances » est le réglage le plus rapide disponible."),
                T("Choisir « Utilisation normale » dans les Options d'alimentation, puis le mode « Meilleures performances » dans {0}.", powerPage)),
            PowerProfile.Laptop => (
                plan.Kind == SchemeKind.Balanced,
                T("Utilisation normale"),
                laptopChoice switch
                {
                    LaptopPowerChoice.Battery => T("Sur un portable, MAUS propose « Utilisation normale » avec, selon votre choix (autonomie), le mode « Équilibré » sur secteur et « Meilleure efficacité énergétique » sur batterie : moins de chaleur et de bruit sur secteur, un PC un peu moins réactif sur batterie. Ces modes d'alimentation n'existent qu'avec « Utilisation normale » ou un mode qui en dérive."),
                    LaptopPowerChoice.PerformanceEverywhere => T("Sur un portable, MAUS propose « Utilisation normale » avec, selon votre choix (performance partout), le mode « Meilleures performances » sur secteur et sur batterie : plus de chaleur et de bruit, autonomie réduite. Ces modes d'alimentation n'existent qu'avec « Utilisation normale » ou un mode qui en dérive."),
                    _ when twoCoreGroups => T("Sur un portable, MAUS propose « Utilisation normale », avec le mode « Équilibré » sur batterie. Sur secteur, il ne recommande aucun mode : votre processeur a deux groupes de cœurs, et l'intérêt de « Meilleures performances » reste à valider. Ces modes d'alimentation n'existent qu'avec « Utilisation normale » ou un mode qui en dérive."),
                    _ => T("Sur un portable, MAUS propose « Utilisation normale » avec le mode « Meilleures performances » sur secteur et « Équilibré » sur batterie : plus de chaleur et de bruit sur secteur, autonomie préservée sur batterie. Sur secteur, le PC peut consommer un peu plus, et vous ne remarquerez peut-être aucune différence. Ces modes d'alimentation n'existent qu'avec « Utilisation normale » ou un mode qui en dérive."),
                },
                T("Revenir au mode « Utilisation normale » (Panneau de configuration > Options d'alimentation), puis régler le mode d'alimentation dans {0}. Le choix final vous revient.", powerPage)),
            // « Haute performance » absent de la liste de Windows, ou présence illisible : le constat attend ce que la correction sait faire.
            PowerProfile.Desktop when highPerformanceAvailable != true && plan.Kind is not (SchemeKind.HighPerformance or SchemeKind.UltimatePerformance) => (
                plan.Kind == SchemeKind.Balanced,
                T("Utilisation normale"),
                highPerformanceAvailable == false
                    ? T("Sur ce PC fixe, Windows ne propose pas le mode « Haute performance » : MAUS conseille donc « Utilisation normale ».")
                    : T("La liste des modes de gestion de ce PC n'a pas pu être lue : MAUS ne sait pas si « Haute performance » est disponible. Il conseille donc « Utilisation normale »."),
                T("Choisir « Utilisation normale » dans Panneau de configuration > Options d'alimentation.")),
            _ => (
                bestPerformanceMode || fasterPlanActive,
                fasterModes,
                T("Sur un PC fixe, « Utilisation normale » est déjà un bon choix. Si vous le voulez, un mode plus rapide existe : « Haute performance », ou « Utilisation normale » avec le mode « Meilleures performances ». Le processeur reste alors plus souvent à haute fréquence."),
                T("Si vous voulez un mode plus rapide, choisissez « Utilisation normale » puis « Meilleures performances » dans {0}, ou « Haute performance » dans Panneau de configuration > Options d'alimentation (rubrique « Afficher les modes supplémentaires » si besoin).", powerPage)),
        };

        if (plan.Kind == SchemeKind.UltimatePerformance)
        {
            explanation += T(" « Performances optimales » est une option experte : par rapport à « Haute performance », gain négligeable (MAUS ne l'a pas mesuré) et consommation au repos plus élevée.");
        }

        // Mode personnalisé : il peut venir du fabricant du PC ; la correction est proposée sans être pré-cochée (voir Plan), sauf là où
        // MAUS n'en propose aucune : mode imposé, PC géré ou gestion illisible.
        if (plan.Kind == SchemeKind.Other && !compliant)
        {
            explanation += fixesThisPc && !imposedByPolicy
                ? T(" Ce mode personnalisé peut venir du fabricant du PC ou d'un logiciel qui s'en sert : MAUS propose d'en changer, sans le pré-cocher.")
                : T(" Ce mode personnalisé peut venir du fabricant du PC ou d'un logiciel qui s'en sert.");
        }

        // Stratégie qui impose le mode de gestion : l'écart d'« Utilisation normale » ne vient que du mode d'alimentation, qui se choisit à part.
        // Windows le propose dès que ce mode de gestion est actif (Microsoft Learn, « Customize the Windows performance power slider »,
        // « Slider availability », lu le 22/12/2026) ; la page ne parle pas des stratégies, d'où « s'il y est proposé ».
        var onlyPowerMode = plan.Kind == SchemeKind.Balanced;

        // Fixe ordinaire réglé sur le mode le plus économe : c'est lui l'écart, pas « Utilisation normale ».
        var economyMode = profile == PowerProfile.Desktop && !compliant && onlyPowerMode && overlays?.Ac.Guid == PowerSchemes.OverlayBestEfficiency;
        if (economyMode)
        {
            explanation = T("Le mode d'alimentation « Meilleure efficacité énergétique » économise l'énergie et rend ce PC un peu moins réactif.") + " " + explanation;
        }

        var finding = new Finding
        {
            Id = id,
            Title = title,
            Category = PlanCategory,
            Status = compliant ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(Severity.Low),
            Severity = Severity.Low,
            Current = current,
            Expected = expected,
            Explanation = explanation + policyNote,
            Advice = compliant ? null
                : imposedByPolicy && onlyPowerMode ? T("Une stratégie impose ce mode de gestion : il ne se change pas dans les Options d'alimentation. Le mode d'alimentation se choisit à part : si vous voulez un mode plus rapide, prenez « Meilleures performances » dans {0}, s'il y est proposé.", powerPage)
                : imposedByPolicy ? T("Une stratégie impose ce mode : il ne se change pas dans les Options d'alimentation. Si vous voulez en changer, retirez cette stratégie avec l'outil qui l'a posée ou, sur Windows Pro et plus, dans l'Éditeur de stratégie de groupe (tapez « gpedit.msc » dans le menu Démarrer).")
                    + T(" Sur un PC géré par une entreprise ou une école, voyez plutôt avec son service informatique.")
                : advice,
            Fixable = !compliant && !imposedByPolicy,
        };

        // La proposition par défaut du portable le dit déjà dans son explication ; quitter « Économie d'énergie » va toujours vers un mode plus rapide.
        var aboutFasterMode = profile switch
        {
            PowerProfile.Laptop when laptopChoice == LaptopPowerChoice.PerformanceEverywhere => true,
            PowerProfile.Laptop when laptopChoice != LaptopPowerChoice.Battery && !twoCoreGroups => false,
            PowerProfile.DesktopHybrid or PowerProfile.DesktopModernStandby => true,
            PowerProfile.Desktop when highPerformanceAvailable == true || plan.Kind is SchemeKind.HighPerformance or SchemeKind.UltimatePerformance => true,
            _ => plan.Kind == SchemeKind.PowerSaver,
        };

        // Conseil qui ne parle que de la stratégie : aucun mode plus rapide n'y est cité.
        var onlyAboutPolicy = imposedByPolicy && !compliant && !onlyPowerMode;
        finding = aboutFasterMode && !onlyAboutPolicy ? WithFasterModeNote(finding) : finding;

        // Fixe sans « Haute performance » : « Utilisation normale » y est le bon mode de gestion, mais le mode d'alimentation le plus économe
        // n'est pas dit conforme. Une information, sans correction : MAUS n'écrit pas ce mode d'alimentation sur un fixe.
        if (profile == PowerProfile.Desktop && compliant && onlyPowerMode && overlays?.Ac.Guid == PowerSchemes.OverlayBestEfficiency)
        {
            return WithFasterModeNote(finding with
            {
                Status = FindingStatus.Info,
                Severity = Severity.Info,
                Expected = null,
                Explanation = T("Le mode d'alimentation « Meilleure efficacité énergétique » économise l'énergie et rend ce PC un peu moins réactif.") + " " + finding.Explanation,
                Advice = T("Si vous voulez un PC plus réactif, choisissez le mode « Équilibré » dans {0}.", powerPage),
            });
        }

        // Fixe ordinaire en « Utilisation normale » : un bon choix, pas un défaut ; un mode plus rapide reste proposé (décision du porteur du
        // 22/12/2026). « Économie d'énergie », le mode d'alimentation le plus économe et un mode personnalisé restent un écart.
        return profile == PowerProfile.Desktop && !compliant && onlyPowerMode && !economyMode ? finding.AsChoice(finding.Advice) : finding;
    }

    /// <summary>Ajoute <see cref="FasterModeNote"/> au conseil, ou à l'explication s'il n'y a rien à conseiller : une seule fois par constat.</summary>
    private static Finding WithFasterModeNote(Finding finding) => finding.Advice is { } advice
        ? finding with { Advice = advice + " " + FasterModeNote }
        : finding with { Explanation = finding.Explanation + " " + FasterModeNote };

    private static string EnergySaverNote => T("L'économiseur d'énergie de Windows est actif alors que le PC est branché : il réduit la consommation, au prix d'un peu de vitesse.");

    /// <summary>
    /// Dit que l'économiseur d'énergie est actif sur un PC branché. « Conforme » devient une information, jamais un écart : c'est peut-être
    /// voulu. Le conseil déjà donné vient après : tant que l'économiseur est actif, le mode d'alimentation ne se change pas dans Paramètres
    /// (Microsoft Learn, « Energy Saver »). Un mode qui n'a pas pu être lu reste illisible.
    /// </summary>
    private static Finding WithEnergySaver(Finding finding, string powerPage)
    {
        if (finding.Status == FindingStatus.Unknown)
        {
            return finding;
        }

        var advice = T("Rien à faire si c'est votre choix. Sinon, désactivez l'économiseur d'énergie dans {0}.", powerPage);
        finding = finding with
        {
            Explanation = EnergySaverNote + " " + finding.Explanation,
            Advice = finding.Advice is null ? advice : advice + " " + finding.Advice,
            SettingsPage = PowerSettingsPage,
        };
        return finding.Status == FindingStatus.Ok ? finding with { Status = FindingStatus.Info, Severity = Severity.Info, Expected = null } : finding;
    }

    /// <summary>
    /// Mode d'un portable que la personne n'a pas choisi dans MAUS, sur un PC où un utilitaire constructeur peut l'avoir réglé : laissé au choix.
    /// </summary>
    private static Finding LeftToOemUtility(Finding finding, LaptopPowerChoice choice, IReadOnlyList<string> oemUtilities, string powerPage) =>
        finding.IsDeviation && choice == LaptopPowerChoice.NotChosen && oemUtilities.Count > 0
            ? finding.AsChoice(T("Ce n'est pas un défaut : rien à faire si ce mode vous convient. Un utilitaire du constructeur peut aussi le changer : {0}. Pour un autre mode, commencez par lui, puis voyez {1}.", string.Join(", ", oemUtilities), powerPage))
            : finding;

    private static Finding EvaluateAcMode(OverlayState? overlays, PowerProfile profile, bool noAdviceOnAc, LaptopPowerChoice choice, IReadOnlyList<string> oemUtilities, string powerPage)
    {
        const string id = "M05.power-mode-ac";
        var title = T("Mode d'alimentation sur secteur");
        if (overlays is null)
        {
            return Finding.AdminRequired(id, title, ModeCategory);
        }

        if (!overlays.Ac.IsValid)
        {
            return Finding.Unknown(id, title, T("Valeur du mode d'alimentation illisible."), ModeCategory);
        }

        var current = Describe(overlays.Ac);
        if (profile == PowerProfile.DesktopX3D || noAdviceOnAc)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = ModeCategory,
                Status = FindingStatus.Info,
                Current = current,
                Explanation = T("Votre processeur a deux groupes de cœurs : MAUS n'a pas mesuré si « Meilleures performances » apporte quelque chose de plus qu'« Équilibré », et n'en fait pas une recommandation."),
            };
        }

        if (profile == PowerProfile.Laptop && choice == LaptopPowerChoice.Battery)
        {
            var economical = overlays.Ac.Guid == PowerSchemes.OverlayBalanced || overlays.Ac.Guid == PowerSchemes.OverlayBestEfficiency;
            return new Finding
            {
                Id = id,
                Title = title,
                Category = ModeCategory,
                Status = economical ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(Severity.Low),
                Severity = Severity.Low,
                Current = current,
                Expected = T("Équilibré (votre choix : autonomie)"),
                Explanation = T("Vous avez choisi de privilégier l'autonomie et le silence : « Équilibré » sur secteur chauffe moins et fait moins de bruit."),
                Advice = economical ? null : T("Choisir « Équilibré » pour « Branché » dans {0}.", powerPage),
                SettingsPage = economical ? null : PowerSettingsPage,
            };
        }

        var compliant = overlays.Ac.Guid == PowerSchemes.OverlayBestPerformance;
        var finding = new Finding
        {
            Id = id,
            Title = title,
            Category = ModeCategory,
            Status = compliant ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(Severity.Low),
            Severity = Severity.Low,
            Current = current,
            Expected = PowerSchemes.OverlayLabel(PowerSchemes.OverlayBestPerformance) + (profile == PowerProfile.Laptop && choice != LaptopPowerChoice.NotChosen ? T(" (votre choix)") : string.Empty),
            // La première phrase est la seule que montre l'accueil simple : elle dit le choix, pas où il se règle.
            Explanation = T("« Équilibré » est un bon choix aussi ; « Meilleures performances » fait passer la vitesse avant les économies d'énergie quand le PC est branché. Le mode d'alimentation se règle dans {0} et ajuste « Utilisation normale ».", powerPage),
            Advice = compliant ? null : T("Choisir « Meilleures performances » pour « Branché » dans {0}. Plus de chaleur et de bruit sur secteur.", powerPage),
            SettingsPage = compliant ? null : PowerSettingsPage,
        };
        return WithFasterModeNote(profile == PowerProfile.Laptop ? LeftToOemUtility(finding, choice, oemUtilities, powerPage) : finding);
    }

    private static Finding EvaluateDcMode(OverlayState? overlays, LaptopPowerChoice choice, IReadOnlyList<string> oemUtilities, string powerPage)
    {
        const string id = "M05.power-mode-dc";
        var title = T("Mode d'alimentation sur batterie");
        if (overlays is null)
        {
            return Finding.AdminRequired(id, title, ModeCategory);
        }

        if (!overlays.Dc.IsValid)
        {
            return Finding.Unknown(id, title, T("Valeur du mode d'alimentation illisible."), ModeCategory);
        }

        var dc = overlays.Dc.Guid;
        var (compliant, expected, explanation, advice) = choice switch
        {
            LaptopPowerChoice.PerformanceEverywhere => (
                dc == PowerSchemes.OverlayBestPerformance,
                T("Meilleures performances (votre choix : performance partout)"),
                T("Vous avez choisi la performance partout : « Meilleures performances » aussi sur batterie, au prix d'une autonomie réduite et de plus de chaleur."),
                T("Choisir « Meilleures performances » pour « Sur batterie » dans {0}.", powerPage)),
            LaptopPowerChoice.Battery => (
                dc == PowerSchemes.OverlayBestEfficiency,
                T("Meilleure efficacité énergétique (votre choix : autonomie)"),
                T("Vous avez choisi l'autonomie : « Meilleure efficacité énergétique » allonge la durée sur batterie, le PC étant un peu moins réactif."),
                T("Choisir « Meilleure efficacité énergétique » pour « Sur batterie » dans {0}.", powerPage)),
            _ => (
                dc == PowerSchemes.OverlayBalanced || dc == PowerSchemes.OverlayBestEfficiency,
                T("Équilibré (ou Meilleure efficacité énergétique)"),
                T("Sur batterie, « Équilibré » préserve l'autonomie sans trop brider le PC ; « Meilleure efficacité énergétique » est un choix d'économie encore plus poussé, proposé mais jamais imposé."),
                T("Choisir « Équilibré » pour « Sur batterie » dans {0} : le mode actuel réduit l'autonomie et chauffe davantage.", powerPage)),
        };

        var finding = new Finding
        {
            Id = id,
            Title = title,
            Category = ModeCategory,
            Status = compliant ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(Severity.Low),
            Severity = Severity.Low,
            Current = Describe(overlays.Dc),
            Expected = expected,
            Explanation = explanation,
            Advice = compliant ? null : advice,
            SettingsPage = compliant ? null : PowerSettingsPage,
        };
        return choice == LaptopPowerChoice.PerformanceEverywhere ? WithFasterModeNote(finding) : LeftToOemUtility(finding, choice, oemUtilities, powerPage);
    }

    /// <summary>
    /// Décision du projet : sur un portable, l'utilisateur choisit, après le premier audit fait avec les droits administrateur ; MAUS lui propose un
    /// réglage, sauf sur un Ryzen X3D à deux groupes de cœurs.
    /// </summary>
    private static Finding DescribeLaptopChoice(LaptopPowerChoice choice, bool noAdviceOnAc, AuditContext context) => new()
    {
        Id = "M05.laptop-choice",
        Title = T("Votre choix pour l'alimentation du portable"),
        Category = ModeCategory,
        Status = FindingStatus.Info,
        Current = choice switch
        {
            LaptopPowerChoice.Performance => T("performance sur secteur, Équilibré sur batterie"),
            LaptopPowerChoice.PerformanceEverywhere => T("performance partout"),
            LaptopPowerChoice.Battery => T("autonomie"),
            _ when noAdviceOnAc => T("pas encore choisi"),
            _ => T("pas encore choisi (proposition par défaut : performance sur secteur, Équilibré sur batterie)"),
        },
        Expected = T("au choix de l'utilisateur"),
        Explanation = noAdviceOnAc
            ? T("Trois réglages sont possibles : performance sur secteur et Équilibré sur batterie ; performance partout (autonomie réduite) ; " +
                "autonomie (Équilibré sur secteur, Meilleure efficacité énergétique sur batterie). " +
                "Sur secteur, MAUS ne recommande aucun mode : votre processeur a deux groupes de cœurs, et l'intérêt de « Meilleures performances » reste à valider. " +
                "Avec la performance, le PC peut consommer un peu plus, et vous ne remarquerez peut-être aucune différence.")
            : T("Trois réglages sont possibles : performance sur secteur et Équilibré sur batterie (proposé) ; performance partout (autonomie réduite) ; " +
                      "autonomie (Équilibré sur secteur, Meilleure efficacité énergétique sur batterie). " +
                      "Avec la performance, le PC peut consommer un peu plus, et vous ne remarquerez peut-être aucune différence."),
        Advice = Fixes.AdviceTexts.WhereToChoose(context) is { Length: > 0 } where
            ? where.TrimStart() + (choice == LaptopPowerChoice.NotChosen && context.IsElevated ? T(" En ligne de commande : maus --set alimentation=performance|partout|autonomie.") : string.Empty)
            : null,
    };

    /// <summary>
    /// Stratégie « Exiger l'utilisation du démarrage rapide » : le réglage du PC ne compte que si elle est désactivée ou non configurée
    /// (https://learn.microsoft.com/windows/client-management/mdm/policy-csp-admx-wininit). MAUS ne la retire pas.
    /// </summary>
    internal static bool IsFastStartupRequired(IRegistryReader registry) =>
        registry.GetDword(RegistryHive.LocalMachine, M04Privacy.PrivacyKeys.SystemPolicy, "HiberbootEnabled") == 1;

    /// <summary>Le démarrage rapide n'agit que si le fichier de veille prolongée existe, même quand une stratégie le demande.</summary>
    private static Finding EvaluateFastStartup(IRegistryReader registry, PowerCapabilities? capabilities)
    {
        const string id = "M05.fast-startup";
        var title = T("Démarrage rapide de Windows");
        int? hiberboot;
        int? hibernateEnabled;
        bool required;
        try
        {
            required = IsFastStartupRequired(registry);
            hiberboot = registry.GetDword(RegistryHive.LocalMachine, SessionPowerKey, "HiberbootEnabled");
            hibernateEnabled = registry.GetDword(RegistryHive.LocalMachine, PowerKey, "HibernateEnabled");
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, StartupCategory);
        }

        var hibernationAvailable = capabilities?.HiberFilePresent ?? (hibernateEnabled is null ? (bool?)null : hibernateEnabled != 0);
        var enabled = required || hiberboot != 0;
        var effective = enabled && hibernationAvailable != false;
        var current = (enabled, hibernationAvailable) switch
        {
            (false, _) => T("désactivé"),
            (true, false) => T("activé, mais sans effet (veille prolongée désactivée)"),
            (true, true) => hiberboot is null && !required ? T("activé (réglage Windows par défaut)") : T("activé"),
            _ => T("activé (veille prolongée non vérifiée)"),
        };

        var finding = new Finding
        {
            Id = id,
            Title = title,
            Category = StartupCategory,
            Status = effective ? FindingStatusExtensions.ForDeviation(Severity.Low) : FindingStatus.Ok,
            Severity = Severity.Low,
            Current = current,

            // Une marque « voulu » posée avant que MAUS lise la stratégie tient toujours.
            FormerCurrent = required && hiberboot is null ? T("activé (réglage Windows par défaut)") : null,

            // Activé mais sans effet : rien n'est à changer, donc rien n'est « attendu ».
            Expected = enabled ? null : T("désactivé"),
            Explanation = T("Actif, le démarrage rapide recharge à chaque allumage le noyau et les pilotes figés dans le fichier hiberfil.sys : ils ne repartent pas de zéro, et la mesure du temps de démarrage est faussée. Il n'agit que si la veille prolongée est disponible.")
                + (required && !effective ? T(" Une stratégie de ce PC demande le démarrage rapide.") : string.Empty),
            // Le conseil cite lui-même la stratégie : l'accueil simple ne montre que lui et la première phrase de l'explication.
            Advice = !effective ? null
                : required ? T("Une stratégie de ce PC demande le démarrage rapide : il se change par elle, pas dans les Options d'alimentation. MAUS ne propose donc pas de le couper.")
                : T("Ce n'est pas un défaut : rien à faire si votre PC s'allume bien. Désactiver le démarrage rapide ne touche pas à la veille prolongée, et peut rendre l'allumage un peu plus lent."),
            Fixable = effective && !required,
        };

        // Réglage d'usage, pas un défaut (décision du porteur du 22/12/2026). Demandé par une stratégie, il n'est pas dit « au choix ».
        return !effective ? finding
            : required ? finding.AsChoice(finding.Advice) with { Expected = null }
            : finding.AsChoice(finding.Advice);
    }

    private static Finding EvaluateX3DOptimizer(ICimReader cim, IRegistryReader registry)
    {
        const string id = "M05.x3d-optimizer";
        var title = T("Service AMD 3D V-Cache Performance Optimizer");
        IReadOnlyList<CimRow> rows;
        try
        {
            rows = cim.Query(X3DServiceQuery);
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, HardwareCategory);
        }
        catch (DataSourceUnavailableException)
        {
            return Finding.Unknown(id, title, T("Liste des services Windows illisible."), HardwareCategory);
        }

        if (rows.Count == 0 && registry.IsServiceRegistered("amd3dvcacheSvc"))
        {
            return Finding.Unknown(id, title, T("Ce service existe sur ce PC, mais Windows n'a pas donné son état."), HardwareCategory);
        }

        var state = rows.Count > 0 ? rows[0].GetString("State") : null;
        var running = string.Equals(state, "Running", StringComparison.OrdinalIgnoreCase);
        return new Finding
        {
            Id = id,
            Title = title,
            Category = HardwareCategory,
            Status = running ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(Severity.Low),
            Severity = Severity.Low,
            Current = rows.Count == 0 ? T("absent") : running ? T("en cours d'exécution") : T("installé mais arrêté"),
            Expected = T("installé et en cours d'exécution"),
            Explanation = T("Votre processeur a deux groupes de cœurs, dont un seul a le V-Cache (plus de mémoire rapide). Ce service du pilote chipset AMD travaille avec la Game Bar et le mode « Utilisation normale » pour placer les jeux sur ce groupe."),
            Advice = running ? null : T("Installer le dernier pilote chipset AMD depuis le site officiel d'AMD, puis redémarrer (et non « Arrêter »). Le service doit apparaître sous le nom « AMD 3D V-Cache Performance Optimizer Service »."),
        };
    }

    /// <param name="choice">
    /// Rien de choisi (toujours le cas d'un PC fixe) : aucun profil n'est conseillé, comme pour le mode d'alimentation d'un portable, dit « rien à faire » ou
    /// « au choix » sur la même page.
    /// </param>
    private static Finding DescribeOemUtilities(IReadOnlyList<string> utilities, LaptopPowerChoice choice) => new()
    {
        Id = "M05.oem-utility",
        Title = T("Utilitaire constructeur de gestion d'énergie"),
        Category = HardwareCategory,
        Status = FindingStatus.Info,
        Current = utilities.Count > 0 ? string.Join(", ", utilities) : T("aucun détecté"),
        Explanation = T("Les utilitaires des constructeurs (Armoury Crate, Lenovo Vantage, Legion Space, MSI Center, Alienware Command Center, OMEN Gaming Hub) pilotent aussi la puissance du processeur et de la carte graphique, et souvent les ventilateurs. Ils peuvent changer le mode d'alimentation de leur côté."),
        Advice = utilities.Count == 0 ? null : choice switch
        {
            LaptopPowerChoice.NotChosen => T("MAUS n'écrase pas leurs réglages : choisissez dans l'utilitaire le profil qui vous convient."),
            LaptopPowerChoice.Battery => T("MAUS n'écrase pas leurs réglages : choisissez le profil silencieux ou économe (ou équivalent) dans l'utilitaire."),
            _ => T("MAUS n'écrase pas leurs réglages : choisissez le profil « Performance » (ou équivalent) dans l'utilitaire."),
        },
    };

    private async Task<EffectivePowerMode?> ReadEffectiveModeAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _platform.GetEffectivePowerModeAsync(EffectiveModeTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// L'économiseur d'énergie est actif alors que le PC est branché ; sur batterie, il est normal. Avant la 24H2, ou si Windows ne répond pas, le
    /// mode effectif « Économiseur d'énergie » suffit à le dire (« EFFECTIVE_POWER_MODE ») ; ses autres valeurs ne prouvent rien. <c>false</c> aussi
    /// quand la source de courant ou l'économiseur n'a pas pu être lu : les constats restent alors ce qu'ils sont sans lui.
    /// </summary>
    private bool IsEnergySaverOnAc(WindowsInfo windows, EffectivePowerMode? effectiveMode) =>
        CallPlatform(_platform.IsPluggedIn) == true
        && ((windows.Build >= EnergySaverBuild ? CallPlatform(() => _platform.IsEnergySaverOn(EffectiveModeTimeout)) : null)
            ?? effectiveMode == EffectivePowerMode.BatterySaver);

    private static Finding DescribeEffectiveMode(EffectivePowerMode? mode)
    {
        const string id = "M05.effective-mode";
        var title = T("Mode effectif appliqué par Windows");
        return mode is null
            ? Finding.Unknown(id, title, T("Windows n'a pas communiqué le mode effectif."), ModeCategory)
            : new Finding
            {
                Id = id,
                Title = title,
                Category = ModeCategory,
                Status = FindingStatus.Info,
                Current = mode switch
                {
                    EffectivePowerMode.BatterySaver => T("Économiseur d'énergie"),
                    EffectivePowerMode.BetterBattery => T("Meilleure efficacité énergétique"),
                    EffectivePowerMode.Balanced => T("Équilibré"),
                    EffectivePowerMode.HighPerformance => T("Haute performance"),
                    EffectivePowerMode.MaxPerformance => T("Performances maximales"),
                    EffectivePowerMode.GameMode => T("Mode Jeu (un jeu est au premier plan)"),
                    _ => T("Réalité mixte"),
                },
                Explanation = T("C'est le mode réellement appliqué en ce moment, une fois combinés le mode de gestion, le mode d'alimentation, l'économiseur d'énergie et le Mode Jeu."),
            };
    }

    private static Finding DescribeModernStandby(PowerCapabilities? capabilities)
    {
        const string id = "M05.modern-standby";
        var title = T("Veille moderne (S0)");
        return capabilities is null
            ? Finding.Unknown(id, title, T("Lecture des capacités d'alimentation impossible."), StartupCategory)
            : new Finding
            {
                Id = id,
                Title = title,
                Category = StartupCategory,
                Status = FindingStatus.Info,
                Current = capabilities.AoAc ? T("prise en charge") : capabilities.SystemS3 ? T("non prise en charge (veille classique S3)") : T("non prise en charge"),
                Explanation = T("En veille moderne, le PC reste connecté pendant la veille, comme un téléphone. Ces PC n'exposent souvent que le mode « Utilisation normale » : les autres modes de gestion peuvent manquer."),
            };
    }

    private static Finding DescribeHybridCpu(CpuInfo cpu, bool onlyBalanced, LaptopPowerChoice laptopChoice) => new()
    {
        Id = "M05.hybrid-cpu",
        Title = T("Processeur Intel hybride"),
        Category = HardwareCategory,
        Status = FindingStatus.Info,
        Current = T("{0} : cœurs performants (P) et économes (E)", cpu.Name),
        // Autonomie choisie : « Meilleures performances » n'est conseillé ni sur secteur, ni sur batterie.
        Explanation = laptopChoice == LaptopPowerChoice.Battery
            ? T("Windows répartit les tâches entre cœurs P et E avec l'aide d'Intel Thread Director. Aucune consigne officielle d'Intel ne recommande un mode d'alimentation particulier : « Utilisation normale » convient.")
            : onlyBalanced
            ? T("Windows répartit les tâches entre cœurs P et E avec l'aide d'Intel Thread Director. Aucune consigne officielle d'Intel ne recommande un mode d'alimentation particulier : « Utilisation normale » avec « Meilleures performances » convient.")
            : T("Windows répartit les tâches entre cœurs P et E avec l'aide d'Intel Thread Director. Aucune consigne officielle d'Intel ne recommande un mode d'alimentation particulier : « Utilisation normale » avec « Meilleures performances » ou « Haute performance » conviennent tous deux."),
        Advice = T("Microcode du processeur : voir le Module 8."),
    };

    private static Finding DescribeProfile(HardwareProfile hardware, PowerProfile profile, PowerCapabilities? capabilities)
    {
        var current = profile switch
        {
            PowerProfile.Laptop => T("Portable"),
            PowerProfile.Unknown => T("Indéterminé"),
            PowerProfile.DesktopX3D => T("PC fixe, Ryzen X3D à deux CCD"),
            PowerProfile.DesktopHybrid => T("PC fixe, processeur Intel hybride"),
            PowerProfile.DesktopModernStandby => T("PC fixe en veille moderne"),
            _ => T("PC fixe"),
        };
        var explanation = T("MAUS adapte ses propositions d'alimentation au type de PC, reconnu par deux indices sur trois : type de châssis, type de système et présence d'une batterie.");
        if (profile == PowerProfile.DesktopX3D)
        {
            explanation += T(" Ryzen X3D à deux CCD : un processeur AMD à deux groupes de cœurs, dont un seul a le V-Cache (plus de mémoire rapide).");
        }

        var batteryIsUps = capabilities is { UpsPresent: true } or { BatteriesAreShortTerm: true };
        if (hardware.FormFactor == FormFactor.Desktop && (hardware.HasBattery || batteryIsUps))
        {
            explanation += T(" Une batterie est signalée sur ce PC fixe : il s'agit probablement d'un onduleur branché en USB.");
        }

        return new Finding
        {
            Id = "M05.profile",
            Title = T("Type de PC reconnu"),
            Category = HardwareCategory,
            Status = FindingStatus.Info,
            Current = current,
            Explanation = explanation,
        };
    }

    private static string Describe(OverlayValue overlay) =>
        overlay.IsDefault ? T("{0} (réglage par défaut)", PowerSchemes.OverlayLabel(overlay.Guid)) : PowerSchemes.OverlayLabel(overlay.Guid);

    /// <summary>Appel natif protégé : une DLL ou une fonction absente équivaut à une donnée indisponible.</summary>
    private static T? CallPlatform<T>(Func<T?> call)
        where T : struct
    {
        try
        {
            return call();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static T? CallPlatform<T>(Func<T?> call)
        where T : class
    {
        try
        {
            return call();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static string? TryRegistry(Func<string?> read)
    {
        try
        {
            return read();
        }
        catch (MausAccessDeniedException)
        {
            return null;
        }
    }

    internal sealed record ActivePlan(Guid Guid, SchemeKind Kind, string Name);

    internal sealed record OverlayValue(Guid Guid, bool IsDefault, bool IsValid);

    internal sealed record OverlayState(OverlayValue Ac, OverlayValue Dc);
}
