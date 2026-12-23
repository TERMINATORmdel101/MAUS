using System.Diagnostics.CodeAnalysis;
using System.Management;
using System.Runtime.InteropServices;
using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Platform;
using Maus.Core.Rules;
using Maus.Core.Workshop;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M01Audit;

/// <summary>
/// Module 1 — Audit des modifications risquées. Compare le PC au catalogue condensé des contrôles
/// (Defender, défenses, Windows Update, réseau, composants, démarrage, persistance, système) et repère
/// les traces typiques des scripts de « debloat », des « optimiseurs » et des logiciels malveillants.
/// Lecture seule : aucune valeur n'est écrite, aucune commande qui modifie le système n'est lancée.
/// </summary>
public sealed partial class RiskyChangesAuditModule : IAuditModule
{
    private const RegistryHive Hklm = RegistryHive.LocalMachine;
    private const RegistryHive Hkcu = RegistryHive.CurrentUser;
    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services\";

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(20);

    private static readonly Lazy<IReadOnlyList<RegistryRule>> Rules = new(() => EmbeddedCatalog.LoadRegistryRules("m01-audit-rules.json"));

    private readonly ISignatureVerifier _signatures;
    private readonly string _windowsDirectory;
    private readonly IWinHttpProxyReader _proxy;
    private readonly IStartupEnvironment _startup;
    private readonly IFirmwareTypeSource _startupMode;

    public RiskyChangesAuditModule()
        : this(new WinTrustSignatureVerifier(), Environment.GetFolderPath(Environment.SpecialFolder.Windows))
    {
    }

    internal RiskyChangesAuditModule(ISignatureVerifier signatures, string windowsDirectory, IWinHttpProxyReader? proxy = null, IStartupEnvironment? startup = null, IFirmwareTypeSource? startupMode = null)
    {
        _proxy = proxy ?? new WinHttpProxyReader();
        _startup = startup ?? new WindowsStartupEnvironment();
        _startupMode = startupMode ?? new Win32FirmwareTypeSource();
        _signatures = signatures;
        _windowsDirectory = windowsDirectory.TrimEnd('\\');
    }

    public string Id => "M01";

    public string Title => T("Audit des modifications risquées");

    public int Order => 10;

    public TimeSpan Timeout => TimeSpan.FromSeconds(90);

    public async Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var managed = context.Hardware.IsManaged;
        var findings = new List<Finding>();
        if (managed)
        {
            findings.Add(ManagedFinding());
        }

        // Sources partagées par plusieurs contrôles : lues une seule fois.
        var antivirus = ReadSecurityProducts(context.Cim, "AntiVirusProduct");
        var firewalls = ReadSecurityProducts(context.Cim, "FirewallProduct");
        var defender = CimQueryResult.Run(context.Cim, DefenderStatusQuery, CimScopes.Defender);
        var bcd = context.IsElevated
            ? BcdEditParser.Parse(await RunAsync(context, "bcdedit.exe", ["/enum", "{current}"], cancellationToken).ConfigureAwait(false))
            : null;
        var winRe = await ReadRecoveryEnvironmentAsync(context, cancellationToken).ConfigureAwait(false);
        if (bcd is { Count: 0 })
        {
            bcd = null;
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Defender
        findings.Add(Guard(RealtimeCheck, () => DetectRealtimeProtection(context, defender, antivirus)));
        findings.Add(DefenderPolicy(context));
        findings.Add(Guard(TamperCheck, () => DetectTamperProtection(defender, antivirus)));
        if (DetectDefenderParts(context.Cim, defender, antivirus, managed) is { } parts)
        {
            findings.Add(parts);
        }

        findings.Add(Guard(ExclusionsCheck, () => DetectExclusions(context, defender, antivirus)));

        // Défenses
        findings.Add(Catalog("M01.smartscreen", context));
        findings.Add(Catalog("M01.uac", context));
        findings.Add(Guard(UacPromptCheck, () => DetectUacPrompt(context.Registry, context.Windows)).OfferFix(context));
        findings.Add(Guard(FirewallCheck, () => DetectFirewall(context, firewalls)));

        // Windows Update
        findings.Add(Guard(UpdateServicesCheck, () => DetectUpdateServices(context)));
        findings.Add(Catalog("M01.wu-auto-update", context));
        findings.Add(Guard(WsusCheck, () => DetectWsus(context.Registry, managed)).OfferFix(context));
        findings.Add(Guard(PauseCheck, () => DetectUpdatePause(context)).OfferFix(context));
        findings.Add(Guard(TargetVersionCheck, () => DetectTargetVersion(context)));
        findings.Add(Guard(UpdateTasksCheck, () => DetectUpdateTasks(context)));

        cancellationToken.ThrowIfCancellationRequested();

        // Réseau
        Finding? redirects = null;
        findings.Add(Guard(HostsCheck, () => DetectHosts(context, out redirects)));
        if (redirects is not null)
        {
            findings.Add(redirects);
        }

        findings.Add(Guard(ProxyCheck, () => DetectProxy(context.Registry, _proxy.Read(), managed)));
        findings.Add(Guard(RemoteDesktopCheck, () => DetectRemoteDesktop(context.Registry, managed, context.Windows.IsHomeEdition)));
        findings.Add(Guard(Smb1Check, () => DetectSmb1(context.Cim)));
        findings.Add(Guard(AutoLogonCheck, () => DetectAutoLogon(context.Registry)));

        // Composants
        findings.Add(Guard(CoreServicesCheck, () => DetectCoreServices(context, antivirus)));
        findings.Add(Guard(AppsCheck, () => DetectSystemApps(context)));
        findings.Add(Guard(WebViewCheck, () => DetectWebView(context.Registry)));
        findings.Add(Guard(PageFileCheck, () => DetectPageFile(context.Cim)));

        // Démarrage
        findings.Add(Guard(DepCheck, () => DetectDep(context.Cim, bcd)));
        findings.Add(Guard(DriverSigningCheck, () => DetectDriverSigning(context.Registry, bcd, context.IsElevated)));
        findings.Add(Guard(TimerCheck, () => DetectTimerTweaks(bcd, context.IsElevated)));
        findings.Add(Guard(SecureBootCheck, () => DetectSecureBoot(context.Registry, _startupMode.Read(), context.Hardware.IsVirtualMachine)));

        cancellationToken.ThrowIfCancellationRequested();

        // Persistance
        findings.Add(Guard(IfeoCheck, () => DetectIfeoDebuggers(context.Registry)).OfferFix(context));
        findings.Add(Guard(WinlogonCheck, () => DetectWinlogon(context.Registry)).OfferFix(context));
        findings.Add(Guard(AppInitCheck, () => DetectAppInit(context.Registry)).OfferFix(context));
        findings.Add(Guard(StartupCheck, () => DetectUnsignedStartup(context)));

        // Système
        findings.Add(Guard(ModifiedImageCheck, () => DetectModifiedImage(context, winRe)));
        findings.Add(Guard(ActivationCheck, () => DetectActivation(context)));
        findings.Add(Guard(ResidualPoliciesCheck, () => DetectResidualPolicies(context.Registry, managed)));
        findings.Add(Guard(ForcedExtensionsCheck, () => DetectForcedExtensions(context.Registry, managed)));

        return findings;
    }

    /// <summary>
    /// Stratégie de Defender. À 0, elle est posée sans rien couper : l'explication le dit seulement alors, pour ne pas contredire le constat
    /// d'un PC où elle demande de le couper.
    /// </summary>
    private static Finding DefenderPolicy(AuditContext context)
    {
        var rule = Rules.Value.Single(r => r.Id == "M01.defender-policy");
        var finding = Catalog(rule.Id, context);
        return finding.Status == FindingStatus.Ok && context.Registry.GetDword(Hklm, rule.Path, rule.Name) == 0
            ? finding with { Explanation = finding.Explanation + " " + T("Avec la valeur 0, la stratégie demande au contraire de laisser Defender allumé.") }
            : finding;
    }

    /// <summary>
    /// Évalue une règle du catalogue JSON ; restaurer une stratégie consiste à supprimer sa valeur. « Corrigeable » seulement si le
    /// constat est Critique : l'étape Plan propose la correction dans tous les cas, mais ne la pré-coche qu'alors. Sur un PC
    /// géré, une valeur posée sous la clé des stratégies (<c>SOFTWARE\Policies</c>, où écrivent les stratégies de groupe et la gestion
    /// à distance) relève de l'organisation : simple information, sans correction (<see cref="OrganisationPolicy"/>). Une valeur hors
    /// de cette clé (<c>EnableLUA</c>, que d'autres outils écrivent aussi) reste jugée, par prudence.
    /// </summary>
    private static Finding Catalog(string id, AuditContext context)
    {
        var rule = Rules.Value.Single(r => r.Id == id);
        var finding = RegistryRuleEvaluator.Evaluate(rule, context.Registry);
        if (finding.Status is not (FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable))
        {
            return finding;
        }

        finding = finding with { Explanation = finding.Explanation + AdviceTexts.InRegistry([rule.Name, .. rule.Fix?.AlsoDelete ?? []]) };
        if (IsPolicyKey(rule.Path) && context.Hardware.IsManaged)
        {
            return OrganisationPolicy(finding);
        }

        // La première phrase du conseil est la seule que montre la carte de l'accueil : pour une stratégie, elle dit déjà qui peut la retirer.
        var advised = IsPolicyKey(rule.Path) ? finding with { Advice = PolicyRemovalAdvice(context) + " " + finding.Advice } : finding.OfferFix(context);
        return advised with { Fixable = finding.Severity == Severity.Critical && rule.Fix is { Advanced: false } fix && fix.ToWrites(rule) is { Count: > 0 } };
    }

    /// <summary>Clé où Windows range les stratégies (de groupe, ou posées par une gestion à distance).</summary>
    private static bool IsPolicyKey(string path) => path.StartsWith(@"SOFTWARE\Policies\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Sur un PC géré, ce qu'impose une stratégie est d'abord un choix du service informatique : le constat le dit, sans couleur.</summary>
    private static string ManagedPolicyNote => T("Sur ce PC géré, ce réglage est posé par une stratégie : il relève du service informatique de votre organisation.");

    private static string ManagedPolicyAdvice => T("Si personne ne l'a voulu, signalez-le au service informatique qui gère ce PC.");

    /// <summary>
    /// Conseil pour un réglage imposé que MAUS sait retirer. La correction n'est annoncée que là où MAUS corrige : ni sur un PC
    /// géré, ni quand la gestion du PC n'a pas pu être lue (<see cref="AdviceTexts.OfferText"/>).
    /// </summary>
    internal static string PolicyRemovalAdvice(AuditContext context) => context.Hardware switch
    {
        { IsManaged: true } => ManagedPolicyAdvice,
        { ManagementUnknown: true } => T("MAUS n'a pas pu lire si ce PC est géré par une entreprise ou une école : par prudence, il n'y corrige rien. S'il est géré, voyez avec son service informatique. Sinon, redémarrez le PC, puis relancez l'audit."),
        _ => (context.IsElevated
            ? T("Retirer ce réglage : MAUS peut le faire pour vous.")
            : T("Retirer ce réglage : MAUS peut le faire pour vous, une fois l'audit relancé avec les droits administrateur.")) + T(" Sur un PC géré par une entreprise ou une école, voyez plutôt avec son service informatique."),
    };

    /// <summary>
    /// <c>M01.wu-auto-update</c> est marqué « voulu » : sa correction n'est plus proposée. Le Module 3, qui signale le même sujet, ne
    /// l'annonce alors plus.
    /// </summary>
    internal static bool IsBlockedInstallationWanted(AuditContext context) => context.Preferences.AcknowledgementFor(Catalog("M01.wu-auto-update", context)) is not null;

    /// <summary>La même question pour <c>M01.wu-services</c>.</summary>
    internal static bool AreUpdateServicesWanted(AuditContext context) => context.Preferences.AcknowledgementFor(DetectUpdateServices(context)) is not null;

    /// <summary>Écart dû à une stratégie, sur un PC géré : information, sans correction ni page des Paramètres.</summary>
    private static Finding OrganisationPolicy(Finding finding) => finding with
    {
        Status = FindingStatus.Info,
        Severity = Severity.Info,
        Explanation = finding.Explanation + " " + ManagedPolicyNote,
        Advice = ManagedPolicyAdvice,
        SettingsPage = null,
        Fixable = false,
    };

    /// <summary>Un contrôle qui échoue ne doit jamais faire échouer le module : droits manquants ou source absente donnent « indéterminé ».</summary>
    private static Finding Guard(Check check, Func<Finding> detect) => Finding.Guard(check.Id, check.Title, check.Category, detect);

    /// <summary>Environnement de récupération activé ou non ; <c>null</c> sans droits administrateur, ou si la réponse est illisible. Lu aussi par le Module 19.</summary>
    internal static async Task<bool?> ReadRecoveryEnvironmentAsync(AuditContext context, CancellationToken cancellationToken) => context.IsElevated
        ? ReAgentInfoParser.ParseEnabled(await RunAsync(context, "reagentc.exe", ["/info"], cancellationToken).ConfigureAwait(false))
        : null;

    private static async Task<string?> RunAsync(AuditContext context, string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        try
        {
            var result = await context.Commands.RunAsync(executable, arguments, CommandTimeout, cancellationToken).ConfigureAwait(false);
            return result is { TimedOut: false, ExitCode: 0 } ? result.StandardOutput : null;
        }
        catch (DataSourceUnavailableException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static List<SecurityProduct>? ReadSecurityProducts(ICimReader cim, string className)
    {
        var result = CimQueryResult.Run(cim, SecurityProductQuery(className), CimScopes.SecurityCenter2);
        return result.Rows?
            .Select(row => new SecurityProduct(row.GetString("displayName") ?? T("Produit inconnu"), row.GetInt64("productState") ?? 0))
            .ToList();
    }

    internal static string SecurityProductQuery(string className) => $"SELECT displayName, productState FROM {className}";

    private static string Join(IEnumerable<string> items, int max = 5)
    {
        var list = items.ToList();
        var shown = string.Join(ListSeparator, list.Take(max));
        return list.Count > max ? T("{0} ; et {1} autre(s)", shown, list.Count - max) : shown;
    }

    private static bool IsSet([NotNullWhen(true)] string? value) => !string.IsNullOrWhiteSpace(value);

    private static CimRow? FirstRow(IReadOnlyList<CimRow> rows) => rows.FirstOrNull();
}
