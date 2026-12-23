using System.Runtime.InteropServices;
using Maus.Core.Platform;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M12Startup;

/// <summary>
/// Module 12 — Applications au démarrage. Liste ce qui se lance à l'ouverture de session (registre Run et RunOnce, clés des stratégies,
/// dossiers Démarrage, tâches des applications du Store), classe chaque entrée par famille grâce au catalogue
/// <c>m12-startup-catalog.json</c> et signale les entrées suspectes. Ajoute la durée du dernier démarrage,
/// les tâches planifiées lancées à l'ouverture de session, les tâches qui sortent de l'ordinaire et les services tiers automatiques.
/// </summary>
public sealed class StartupAppsModule : Fixes.IFixableModule
{
    internal const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string RunOncePath = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    internal const string Wow64RunPath = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    internal const string Wow64RunOncePath = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce";

    /// <summary>
    /// Programmes qu'une stratégie lance à l'ouverture de session (« Exécuter ces programmes à l'ouverture de session utilisateur »), sous les
    /// deux ruches : https://learn.microsoft.com/windows/client-management/mdm/policy-csp-admx-logon (Run_1 et Run_2), clé lue dans Logon.admx.
    /// </summary>
    internal const string PolicyRunPath = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer\Run";

    internal const string ApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";
    internal const string StoreTasksPath = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
    internal const string ServicesQuery = "SELECT Name, DisplayName, PathName, StartMode FROM Win32_Service WHERE StartMode = 'Auto'";
    internal const string PerformanceLog = "Microsoft-Windows-Diagnostics-Performance/Operational";
    internal const string TaskSchedulerScope = CimScopes.TaskScheduler;
    internal const string TasksQuery = "SELECT TaskName, TaskPath, State, Settings, Triggers, Actions FROM MSFT_ScheduledTask";

    /// <summary>Tâches à vérifier : un constat à part, pour que la liste suivie des tâches d'ouverture de session ne change pas.</summary>
    internal const string SuspiciousTasksId = "M12.suspicious-tasks";

    /// <summary>Constats que « Pourquoi mon PC est lent ? » reprend (<see cref="Simple.SlowPcAnswer"/>).</summary>
    internal const string SummaryId = "M12.summary";
    internal const string BootTimeId = "M12.boot-time";

    /// <summary>Début de l'identifiant d'un constat « Lecture : … » : une source du démarrage n'a pas pu être lue (« M12.source-hkcu-run », « M12.source-store »).</summary>
    internal const string SourceUnreadPrefix = "M12.source-";

    private static string SummaryCategory => T("Vue d'ensemble");
    private static string UnknownCategory => T("Inconnu");
    private static string SuspiciousCategory => T("Suspect");
    private static string MeasureCategory => T("Mesure du démarrage");
    private static string OtherSourcesCategory => T("Autres lancements automatiques");
    private static string SettingsAdvice => T("Réglage : Paramètres > Applications > Démarrage.");

    /// <summary>Page « Applications > Démarrage » des Paramètres (Microsoft Learn, « Launch Windows Settings »).</summary>
    internal const string StartupAppsPage = "ms-settings:startupapps";

    private static readonly Lazy<StartupCatalog> Catalog = new(StartupCatalog.LoadEmbedded);

    private static RegistrySource[] RegistrySources =>     [
        new("hkcu-run", T("registre de l'utilisateur (Run)"), RegistryHive.CurrentUser, RunPath, "Run"),
        new("hklm-run", T("registre de la machine (Run)"), RegistryHive.LocalMachine, RunPath, "Run"),
        new("hklm-run32", T("registre de la machine, programmes 32 bits (WOW6432Node\\Run)"), RegistryHive.LocalMachine, Wow64RunPath, "Run32"),
        new("hkcu-runonce", T("programmes lancés une seule fois, pour ce compte (RunOnce)"), RegistryHive.CurrentUser, RunOncePath, null),
        new("hklm-runonce", T("programmes lancés une seule fois, pour tout le PC (RunOnce)"), RegistryHive.LocalMachine, RunOncePath, null),
        new("hklm-runonce32", T("programmes 32 bits lancés une seule fois, pour tout le PC (WOW6432Node\\RunOnce)"), RegistryHive.LocalMachine, Wow64RunOncePath, null),
        new("hkcu-policy", T("programmes imposés par une stratégie, pour ce compte (Policies\\Explorer\\Run)"), RegistryHive.CurrentUser, PolicyRunPath, null) { ByPolicy = true },
        new("hklm-policy", T("programmes imposés par une stratégie, pour tout le PC (Policies\\Explorer\\Run)"), RegistryHive.LocalMachine, PolicyRunPath, null) { ByPolicy = true },
    ];

    /// <summary>Sources des entrées de démarrage : l'identifiant d'une entrée commence par « M12.&lt;source&gt;- » (« M12.hkcu-run-… »).</summary>
    internal static IReadOnlyList<string> EntrySourceIds { get; } = [.. RegistrySources.Select(s => s.Id), "user-folder", "common-folder", "store"];

    /// <summary>Le nom affiché d'une source d'entrées de démarrage ; <c>null</c> si elle n'est pas connue.</summary>
    internal static string? SourceLabelOf(string sourceId) => Array.Find(RegistrySources, s => s.Id == sourceId)?.Label ?? sourceId switch
    {
        "user-folder" => T("dossier Démarrage de l'utilisateur"),
        "common-folder" => T("dossier Démarrage commun"),
        "store" => T("tâche de démarrage d'une application du Store"),
        _ => null,
    };

    private readonly IStartupEnvironment _environment;

    public StartupAppsModule()
        : this(new WindowsStartupEnvironment())
    {
    }

    internal StartupAppsModule(IStartupEnvironment environment)
    {
        _environment = environment;
    }

    public string Id => "M12";

    public string Title => T("Applications au démarrage");

    public int Order => 120;

    public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var findings = new List<Finding>();
        var entries = CollectEntries(context.Registry, context.Files, context.Packages, findings);
        cancellationToken.ThrowIfCancellationRequested();

        var windowsDirectory = _environment.Expand("%SystemRoot%").TrimEnd('\\');
        var used = new HashSet<string>(StringComparer.Ordinal);
        var entryFindings = entries.Select(e => Describe(context.Files, e, windowsDirectory, used, context.Hardware.IsManaged)).ToList();

        findings.Add(Summary(context, entries, entryFindings) with { ReadInProfile = true, WithoutProfile = SummaryForWholePc(context, entries, entryFindings) });
        findings.AddRange(entryFindings);
        findings.Add(DetectBootTime(context));
        findings.AddRange(DetectTasks(context));
        findings.Add(DetectThirdPartyServices(context, windowsDirectory));

        // Les constats les plus graves d'abord ; l'ordre de lecture est conservé à gravité égale.
        return Task.FromResult<IReadOnlyList<Finding>>(findings.OrderByDescending(f => f.Status.Rank()).ToList());
    }

    /// <summary>
    /// Étape Plan : désactivation comme le Gestionnaire des tâches (valeur binaire <c>StartupApproved</c> : 03 puis la date),
    /// sans jamais supprimer la valeur Run. Familles « sans problème » et entrées orphelines pré-cochées, le reste au choix.
    /// </summary>
    public IReadOnlyList<Fixes.PlannedChange> Plan(AuditContext context, IReadOnlyList<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(context);

        var byId = findings.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var entries = CollectEntries(context.Registry, context.Files, context.Packages, []);
        var windowsDirectory = _environment.Expand("%SystemRoot%").TrimEnd('\\');
        var used = new HashSet<string>(StringComparer.Ordinal);
        var disabled = new byte[12];
        disabled[0] = 0x03;
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(disabled.AsSpan(4), context.Now.ToFileTime());

        var changes = new List<Fixes.PlannedChange>();
        foreach (var entry in entries)
        {
            var described = Describe(context.Files, entry, windowsDirectory, used, context.Hardware.IsManaged, out var recognized);
            if (entry.ApprovalKey is null || !entry.Approval.Enabled || entry.RunOnce || !IsSafeValueName(entry.Name)
                || !byId.TryGetValue(described.Id, out var finding) || !finding.Fixable || finding.Status == FindingStatus.Ok)
            {
                continue;
            }

            var match = Catalog.Value.Match(entry.MatchName, entry.Executable is null ? null : StartupParsers.FileNameOf(entry.Executable), entry.PackageName);
            var absent = IsOrphan(context.Files, entry.Executable, windowsDirectory);
            var orphan = absent && !entry.ProgramUncertain;
            match = match is { } named && IsAnotherProgram(named, entry, absent) ? null : match;

            // Une aide que le constat dit « non répertoriée » : la correction ne dit pas ce que ce programme ferait perdre.
            match = match is { } aid && IsAid(aid.Family) && recognized is null ? null : match;
            changes.Add(new Fixes.PlannedChange
            {
                Id = finding.Id,
                ModuleId = Id,
                Title = T("Ne plus lancer au démarrage : {0}", finding.Title),
                // Programme effacé : pré-cochée même si MAUS ne connaît pas ce programme, la correction dit donc pourquoi, et ce qui serait perdu.
                Description = orphan
                    ? T("Le programme que cette entrée devait lancer n'existe plus sur le disque : elle ne lance plus rien, et la désactiver ne vous fait rien perdre.")
                    : T("Le programme ne se lance plus tout seul à l'ouverture de session, comme avec « Désactiver » dans le Gestionnaire des tâches. Rien n'est désinstallé : vous pouvez toujours l'ouvrir vous-même.") +
                      // Un service cloud ou un pilote reconnu ne se désactive pas ici : à cet endroit, l'entrée n'en porte que le nom.
                      // Un logiciel de sécurité garde sa mise en garde, même mal reconnu.
                      (match is { Family.Advice: not (StartupAdvice.KeepIfUsed or StartupAdvice.Keep) } known ? T(" Vous perdez : {0}.", T(known.Family.Loses)) : string.Empty),
                Category = finding.Category,
                Gain = orphan
                    ? T("Liste de démarrage plus claire, sans gain de vitesse.")
                    : T("Ouverture de session plus rapide, moins de mémoire occupée en arrière-plan."),
                Recommended = finding.Status == FindingStatus.Improvable,
                EngineQuestion = !IsSecuritySoftware(match) && !LaunchesSecuritySoftware(context.Files, entry.Command) ? null
                    : orphan ? T("Ne plus lancer au démarrage : {0} ? Cette entrée porte le nom d'un logiciel de sécurité, mais le programme qu'elle doit lancer n'est plus à l'endroit indiqué : elle ne lance plus rien.", Fixes.SensitiveSettings.Shown(finding.Title))
                    : T("Ne plus lancer au démarrage : {0} ? C'est un logiciel de sécurité : il peut ne plus vous protéger dès l'ouverture de session.", Fixes.SensitiveSettings.Shown(finding.Title)),
                Writes =
                [
                    new Fixes.SettingWrite(
                        Fixes.SettingKey.Registry(entry.ApprovalHive == RegistryHive.LocalMachine ? "HKLM" : "HKCU", $@"{ApprovedPath}\{entry.ApprovalKey}", entry.Name),
                        Fixes.SettingValue.Binary(disabled)),
                ],
            });
        }

        changes.AddRange(PlanLogonTasks(context, windowsDirectory, byId));
        return changes;
    }

    /// <summary>
    /// Une correction par tâche tierce lancée à l'ouverture de session : la désactiver (jamais la supprimer), comme la case
    /// « Désactiver » du Planificateur de tâches. Jamais pré-cochée : MAUS ne sait pas à quoi sert la tâche (souvent une mise à jour).
    /// </summary>
    private List<Fixes.PlannedChange> PlanLogonTasks(AuditContext context, string windowsDirectory, Dictionary<string, Finding> byId)
    {
        const string findingId = "M12.logon-tasks";
        if (!byId.TryGetValue(findingId, out var finding) || !finding.Fixable)
        {
            return [];
        }

        IReadOnlyList<CimRow> rows;
        try
        {
            rows = context.Cim.Query(TasksQuery, TaskSchedulerScope);
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            return [];
        }

        // L'interface ne donne au moteur que l'identifiant, et le moteur relit les tâches : il doit désigner la même des deux côtés. Deux
        // tâches différentes sous un même identifiant ne se distinguent pas : aucune n'est proposée.
        var tasks = rows.Select(StartupParsers.ParseLogonTask)
            .OfType<LogonTaskInfo>()
            .Where(t => t.TaskName.Length > 0 && IsSafeValueName(t.TaskName) && t.TaskPath.Length <= 1024 && !t.TaskPath.Any(char.IsControl))
            .GroupBy(StartupParsers.LogonTaskId, StringComparer.Ordinal)
            .Where(same => same.DistinctBy(t => Fixes.WindowsScheduledTaskAccessor.FullName(t.TaskPath, t.TaskName), StringComparer.OrdinalIgnoreCase).Count() == 1)
            .Select(same => same.First())
            .ToList();
        var sameShownName = tasks.CountBy(t => WithoutAccountId(t.Name), StringComparer.OrdinalIgnoreCase).Where(n => n.Value > 1).Select(n => n.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // La confirmation du moteur ne laisse aucun doute sur la tâche : son nom entier, si deux tâches ne diffèrent que par le compte.
        string InQuestion(LogonTaskInfo task) => Fixes.SensitiveSettings.Shown(WithoutAccountId(task.Name) is var shown && sameShownName.Contains(shown) ? task.Name : shown);
        return tasks
            .Select(t => new Fixes.PlannedChange
            {
                Id = StartupParsers.LogonTaskId(t),
                ModuleId = "M12",
                FindingId = findingId,
                Title = T("Désactiver la tâche planifiée : {0}", WithoutAccountId(t.Name)),
                Description = T("Désactive la tâche dans le Planificateur de tâches, sans la supprimer : elle ne se lance plus à l'ouverture de session.")
                    + Environment.NewLine + T("Commande lancée : {0}", t.Command ?? T("action non exécutable")),
                Gain = T("Ouverture de session un peu plus rapide, un programme de moins en arrière-plan."),
                Risk = T("Si la tâche sert aux mises à jour automatiques d'un logiciel, celui-ci ne se mettra plus à jour seul."),
                Category = finding.Category,
                Effect = Fixes.ChangeEffect.SignOut,
                Recommended = false,
                EngineQuestion = !IsSecuritySoftware(Catalog.Value.Match(t.Name, t.Command is null ? null : StartupParsers.FileNameOf(StartupParsers.SplitCommand(t.Command).Executable), null)) && !LaunchesSecuritySoftware(context.Files, t.Command) ? null
                    : IsProgramGone(context.Files, t, windowsDirectory) ? T("Désactiver la tâche planifiée : {0} ? Elle porte le nom d'un logiciel de sécurité, mais le programme qu'elle doit lancer n'est plus à l'endroit indiqué : elle ne lance plus rien.", InQuestion(t))
                    : T("Désactiver la tâche planifiée : {0} ? Elle appartient à un logiciel de sécurité : il peut ne plus vous protéger dès l'ouverture de session.", InQuestion(t)),
                Writes = [new Fixes.SettingWrite(Fixes.SettingKey.ScheduledTask(t.TaskPath, t.TaskName), Fixes.SettingValue.Bool(false))],
            })
            .ToList();
    }

    /// <summary>
    /// Même règle que pour une entrée de démarrage. Une tâche peut aussi avoir plusieurs actions, ou tourner sous un autre compte, pour qui
    /// une variable (%LOCALAPPDATA%) désigne un autre dossier : dans ces cas, l'absence n'est pas sûre.
    /// </summary>
    private bool IsProgramGone(IFileSystemReader files, LogonTaskInfo task, string windowsDirectory)
    {
        if (!task.SingleAction || task.Command is not { } command || command.Contains('%', StringComparison.Ordinal))
        {
            return false;
        }

        var (executable, _, uncertain) = ReadProgram(files, command);
        return !uncertain && IsOrphan(files, executable, windowsDirectory);
    }

    /// <summary>
    /// Protection, gestionnaire de mots de passe ou VPN : la même confirmation. Le nom seul suffit ici : au pire, la confirmation du moteur
    /// est posée pour un programme qui imite ce nom.
    /// </summary>
    private static bool IsSecuritySoftware((StartupApp App, StartupFamily Family)? match) =>
        match is { } known && (known.Family.Id.Equals("security", StringComparison.OrdinalIgnoreCase) || IsPrivacySoftware(known.Family));

    /// <summary>Gestionnaires de mots de passe et VPN : on les ouvre quand on en a besoin, MAUS ne demande donc pas de les réactiver.</summary>
    private static bool IsPrivacySoftware(StartupFamily family) => family.Id.Equals("privacy", StringComparison.OrdinalIgnoreCase);

    /// <summary>Aide pour voir, lire et écrire : lecteur d'écran, loupe, dictée, correcteur.</summary>
    private static bool IsAid(StartupFamily family) => family.Id.Equals("aids", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Même question quand seul le programme est connu, et pas le nom de l'entrée ou de la tâche. Programme trouvé sur le disque : c'est lui
    /// qui compte. Sinon, chaque programme que la commande peut désigner est comparé au catalogue : au pire, la confirmation est posée pour rien.
    /// </summary>
    private bool LaunchesSecuritySoftware(IFileSystemReader files, string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        var (executable, _, _) = ReadProgram(files, command);
        var names = IsLocalPath(executable) && SafeExists(files, executable) == true
            ? [StartupParsers.FileNameOf(executable)]
            : StartupParsers.PossibleProgramNames(_environment.Expand(command));
        return names.Any(name => IsSecuritySoftware(Catalog.Value.Match(string.Empty, name, null)));
    }

    /// <summary>
    /// Cette entrée lance un programme dont on peut se passer : ni « à garder », ni un programme effacé, qui ne se lance plus.
    /// L'identifiant commence par la source ; voir <see cref="Verdict"/> pour la page des Paramètres d'une entrée orpheline.
    /// </summary>
    internal static bool LaunchesSomethingOptional(Finding entry) =>
        entry is { Enabled: true, Status: FindingStatus.Improvable, AcknowledgedFrom: null }
        && (entry.SettingsPage is null || entry.Id.StartsWith("M12.store-", StringComparison.Ordinal));

    /// <summary>
    /// Le décompte du résumé, refait d'après les constats : un programme marqué « voulu » ou effacé n'est plus dit « à désactiver ». Les
    /// entrées lues dans le profil d'un autre compte n'y sont pas.
    /// </summary>
    internal static string CountLaunches(IEnumerable<Finding> findings)
    {
        var entries = findings.Where(f => f.Enabled is not null && f.Status != FindingStatus.Unknown).ToList();
        var once = RegistrySources.Where(s => s is { ApprovedKey: null, ByPolicy: false }).Select(s => $"M12.{s.Id}-").ToList();
        return CountText(
            entries.Count(f => f.Enabled == true && !once.Exists(source => f.Id.StartsWith(source, StringComparison.Ordinal))),
            entries.Count,
            entries.Count(LaunchesSomethingOptional),
            entries.Count(f => f.Status == FindingStatus.Warning));
    }

    private static string CountText(int active, int total, int optional, int suspicious)
    {
        var text = T("{0} sur {1}, dont {2} à désactiver sans problème", Plural(active, T("{0} lancement actif"), T("{0} lancements actifs")), total, optional);
        return suspicious > 0 ? text + Plural(suspicious, T(" et {0} suspect"), T(" et {0} suspects")) : text;
    }

    /// <summary>
    /// Programmes réglés pour se lancer à chaque ouverture de session, lus maintenant et sans rien modifier. Les tâches planifiées et
    /// les services n'en font pas partie.
    /// </summary>
    public Workshop.StartupPrograms ReadPrograms(IRegistryReader registry, IFileSystemReader files, IPackageInventory packages)
    {
        var unread = new List<Finding>();
        var active = CollectEntries(registry, files, packages, unread).Where(e => e.Approval.Enabled && !e.RunOnce).ToList();
        return new(
            [.. active.Select(e => e.Executable).OfType<string>().Where(IsLocalPath)],
            [.. active.Select(e => e.PackageName).OfType<string>()],
            Complete: unread.Count == 0 && !active.Exists(e => e.UnreadableShortcut || e.ProgramUncertain));
    }

    private List<StartupEntry> CollectEntries(IRegistryReader registry, IFileSystemReader files, IPackageInventory packages, List<Finding> findings)
    {
        var entries = new List<StartupEntry>();
        foreach (var source in RegistrySources)
        {
            ReadRegistrySource(registry, files, source, entries, findings);
        }

        ReadFolderSource(registry, files, "user-folder", T("dossier Démarrage de l'utilisateur"), _environment.UserStartupFolder, RegistryHive.CurrentUser, entries, findings);
        ReadFolderSource(registry, files, "common-folder", T("dossier Démarrage commun"), _environment.CommonStartupFolder, RegistryHive.LocalMachine, entries, findings);
        ReadStoreTasks(registry, packages, entries, findings);
        return entries;
    }

    /// <summary>
    /// Le nom de valeur écrit sous StartupApproved est celui de l'entrée Run, lu sur le système : un nom démesuré ou contenant
    /// des caractères de contrôle est signalé mais jamais corrigé.
    /// </summary>
    private static bool IsSafeValueName(string name) => name.Length <= 255 && !name.Any(char.IsControl);

    private void ReadRegistrySource(IRegistryReader registry, IFileSystemReader files, RegistrySource source, List<StartupEntry> entries, List<Finding> findings)
    {
        try
        {
            foreach (var name in registry.GetValueNames(source.Hive, source.Path))
            {
                var command = registry.GetString(source.Hive, source.Path, name);
                if (name.Length == 0 || string.IsNullOrWhiteSpace(command))
                {
                    continue;
                }

                var approval = source.ApprovedKey is null
                    ? new ApprovalState(true, null)
                    : StartupParsers.ParseApproval(ReadApproval(registry, source.Hive, source.ApprovedKey, name));
                var (executable, arguments, uncertain) = ReadProgram(files, command);
                entries.Add(new StartupEntry(source.Id, source.Label, name, name, command, executable, arguments, approval, source is { ApprovedKey: null, ByPolicy: false }, null, null)
                {
                    ApprovalHive = source.Hive,
                    ApprovalKey = source.ApprovedKey,
                    InProfile = source.Hive == RegistryHive.CurrentUser,
                    ProgramUncertain = uncertain,
                    ByPolicy = source.ByPolicy,
                });
            }
        }
        catch (MausAccessDeniedException)
        {
            findings.Add(Finding.AdminRequired($"M12.source-{source.Id}", T("Lecture : {0}", source.Label), OtherSourcesCategory));
        }
    }

    /// <summary>Programme et arguments d'une commande, et si MAUS peut s'être trompé de programme (<see cref="StartupEntry.ProgramUncertain"/>).</summary>
    private (string Executable, string Arguments, bool Uncertain) ReadProgram(IFileSystemReader files, string command)
    {
        var expanded = _environment.Expand(command);
        var refused = false;
        var (executable, arguments) = StartupParsers.SplitCommand(expanded, path =>
        {
            var present = SafeExists(files, path);
            refused |= present is null;
            return present == true;
        });
        return (executable, arguments, refused || StartupParsers.IsAmbiguous(expanded, executable));
    }

    /// <summary>Valeur <c>StartupApproved</c> d'une entrée, lue aussi par le Module 1 ; <c>null</c> si elle est absente ou illisible (entrée active).</summary>
    internal static byte[]? ReadApproval(IRegistryReader registry, RegistryHive hive, string approvedKey, string name) =>
        RegistryReaderExtensions.OrNull(() => registry.GetBinary(hive, $@"{ApprovedPath}\{approvedKey}", name));

    private void ReadFolderSource(IRegistryReader registry, IFileSystemReader reader, string id, string label, string? folder, RegistryHive approvalHive, List<StartupEntry> entries, List<Finding> findings)
    {
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }

        // Dossier redirigé sur un partage réseau : jamais parcouru, comme dans le Module 1 ; l'audit n'ouvre aucune connexion pour le lire.
        if (FinalPath.IsRemote(folder))
        {
            findings.Add(Finding.Unknown($"M12.source-{id}", T("Lecture : {0}", label),
                T("Ce dossier est sur un partage réseau : MAUS ne l'ouvre pas. Il ne sait donc pas ce qui se lance depuis ce dossier à l'ouverture de session."), OtherSourcesCategory));
            return;
        }

        IReadOnlyList<string> files;
        try
        {
            files = reader.EnumerateFiles(folder);
        }
        catch (MausAccessDeniedException)
        {
            findings.Add(Finding.AdminRequired($"M12.source-{id}", T("Lecture : {0}", label), OtherSourcesCategory));
            return;
        }
        catch (IOException ex)
        {
            findings.Add(Finding.Unknown($"M12.source-{id}", T("Lecture : {0}", label), T("Lecture impossible : {0}", ex.Message), OtherSourcesCategory));
            return;
        }

        foreach (var file in files)
        {
            var fileName = StartupParsers.FileNameOf(file);
            if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var isShortcut = fileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
            var shortcut = isShortcut ? _environment.ResolveShortcut(file) : null;
            var target = isShortcut ? shortcut?.Target : file;
            var arguments = shortcut?.Arguments ?? string.Empty;
            var approval = StartupParsers.ParseApproval(ReadApproval(registry, approvalHive, "StartupFolder", fileName));
            var command = isShortcut ? $"{file} → {target ?? T("cible non lisible")}{(arguments.Length > 0 ? " " + arguments : string.Empty)}" : file;
            entries.Add(new StartupEntry(id, label, fileName, Path.GetFileNameWithoutExtension(fileName), command, target, arguments, approval, false, null, null)
            {
                ApprovalHive = approvalHive,
                ApprovalKey = "StartupFolder",
                InProfile = approvalHive == RegistryHive.CurrentUser,
                UnreadableShortcut = isShortcut && target is null,
            });
        }
    }

    /// <summary>Tâches StartupTask des applications du Store : état 2 (activé) ou 4 (activé par stratégie), sinon désactivé.</summary>
    private static void ReadStoreTasks(IRegistryReader registry, IPackageInventory inventory, List<StartupEntry> entries, List<Finding> findings)
    {
        IReadOnlyList<InstalledPackage> packages;
        try
        {
            packages = inventory.GetUserPackages();
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException or COMException or UnauthorizedAccessException)
        {
            packages = [];
        }

        try
        {
            foreach (var familyName in registry.GetSubKeyNames(RegistryHive.CurrentUser, StoreTasksPath))
            {
                var familyPath = $@"{StoreTasksPath}\{familyName}";
                foreach (var taskId in registry.GetSubKeyNames(RegistryHive.CurrentUser, familyPath))
                {
                    var state = registry.GetDword(RegistryHive.CurrentUser, $@"{familyPath}\{taskId}", "State");
                    if (state is null)
                    {
                        continue;
                    }

                    var package = packages.FirstOrDefault(p => p.FamilyName.Equals(familyName, StringComparison.OrdinalIgnoreCase));
                    var packageName = package?.Name ?? familyName.Split('_')[0];
                    var approval = new ApprovalState(state is 2 or 4, null);
                    entries.Add(new StartupEntry(
                        "store", T("tâche de démarrage d'une application du Store"), taskId, taskId, $"{packageName} ({taskId})",
                        null, string.Empty, approval, false, packageName, package is null ? null : StartupParsers.PublisherName(package.Publisher))
                    {
                        InProfile = true,
                    });
                }
            }
        }
        catch (MausAccessDeniedException)
        {
            findings.Add(Finding.AdminRequired("M12.source-store", T("Lecture des applications du Store lancées au démarrage"), OtherSourcesCategory));
        }
    }

    private static Finding Describe(IFileSystemReader files, StartupEntry entry, string windowsDirectory, HashSet<string> usedIds, bool isManaged) =>
        Describe(files, entry, windowsDirectory, usedIds, isManaged, out _);

    /// <param name="recognized">Famille du logiciel reconnu, celle que dit le constat ; <c>null</c> pour « non répertorié ».</param>
    private static Finding Describe(IFileSystemReader files, StartupEntry entry, string windowsDirectory, HashSet<string> usedIds, bool isManaged, out StartupFamily? recognized)
    {
        var executable = string.IsNullOrWhiteSpace(entry.Executable) ? null : entry.Executable;
        var fileName = executable is null ? null : StartupParsers.FileNameOf(executable);
        var isLocalPath = IsLocalPath(executable);
        bool? found = isLocalPath ? SafeExists(files, executable!) : null;
        var (company, product, _) = found == true ? SafeVersionInfo(files, executable!) : (null, null, null);
        company = string.IsNullOrWhiteSpace(company) ? entry.Publisher : company.Trim();

        var match = Catalog.Value.Match(entry.MatchName, fileName, entry.PackageName);

        // Nom rassurant : pour les familles « à garder », le nom seul ne suffit pas, n'importe quel programme peut le porter.
        if (match is { Family.Advice: StartupAdvice.Keep or StartupAdvice.AlwaysKeep }
            && (string.IsNullOrWhiteSpace(company) || (entry.PackageName is null && !IsInProtectedFolder(executable, windowsDirectory))))
        {
            match = null;
        }

        // Service cloud (« à garder si utilisé »), gestionnaire de mots de passe, VPN ou aide pour voir, lire et écrire : il s'installe aussi
        // dans le profil, son dossier ne dit rien ; un fichier absent ou lu sans éditeur n'est pas reconnu. Si Windows a refusé la lecture,
        // MAUS n'en sait rien : le nom reste, sans case pour couper un service cloud.
        var unread = isLocalPath && found is null;
        if (match is { } personal && (personal.Family.Advice == StartupAdvice.KeepIfUsed || IsPrivacySoftware(personal.Family) || IsAid(personal.Family)) && entry.PackageName is null && string.IsNullOrWhiteSpace(company) && !unread)
        {
            match = null;
        }

        var absent = IsOrphan(files, executable, windowsDirectory);
        if (match is { } named && IsAnotherProgram(named, entry, absent))
        {
            match = null;
        }

        recognized = match?.Family;
        var suspicion = executable is null ? null : StartupParsers.SuspicionReason(executable, entry.Arguments, company);

        var orphan = absent && !entry.ProgramUncertain;
        var uncertain = absent && entry.ProgramUncertain;
        var displayName = match is { } catalogued
            ? T(catalogued.App.Name)
            : string.IsNullOrWhiteSpace(product) ? entry.PackageName ?? (entry.ByPolicy ? fileName : null) ?? entry.Name : product.Trim();

        var id = UniqueId($"M12.{entry.SourceId}-{StartupParsers.Slug(entry.PackageName is null ? entry.Name : $"{entry.PackageName}-{entry.Name}")}", usedIds);
        var enabled = entry.Approval.Enabled;
        var isStore = entry.SourceId == "store";
        var state = entry.RunOnce
            ? T("exécution unique au prochain démarrage")
            : enabled
                ? T("activé")
                : entry.Approval.DisabledOnUtc is { } date
                    ? T("désactivé le {0}", date.ToLocalTime().ToString("d", Culture))
                    : T("désactivé");
        // Programme effacé : son éditeur ne peut plus être lu, et c'est le fait utile à montrer (l'entrée ne lance plus rien).
        var publisher = orphan ? T("programme introuvable")
            : uncertain ? T("programme non vérifié")
            : company ?? (isStore ? T("application du Store") : executable is null ? null : T("éditeur inconnu"));

        // L'essentiel d'abord ; la source et la commande, pour un technicien, à la fin.
        var facts = T("Source : {0}. Commande : {1}.", entry.SourceLabel, entry.Command);
        var explanation = string.Empty;
        string? reason = null;
        if (match is { } known)
        {
            // Une entrée qui ne lance plus rien ne fait rien perdre.
            reason = orphan ? null : T(" En le désactivant, vous perdez : {0}.", T(known.Family.Loses));
            explanation += reason;
        }
        else if (!orphan)
        {
            explanation += T(" Cette entrée ne figure pas dans le catalogue de MAUS : vérifiez l'éditeur et le chemin avant de décider.");
        }

        var (status, severity, expected, advice, fixable, category, settingsPage) =
            Verdict(entry, uncertain ? null : match?.Family, suspicion, orphan, enabled, isStore, isManaged);
        if (suspicion is not null)
        {
            reason = T(" Signal d'alerte : {0}.", suspicion);
            explanation += reason;
        }

        if (entry.UnreadableShortcut)
        {
            advice = T("MAUS ne peut pas juger ce raccourci : sa cible n'est pas lisible. Regardez ce qu'il lance dans ses propriétés (clic droit sur le fichier). ") + advice;
        }

        if (orphan)
        {
            var gone = T(" Le programme visé n'existe plus sur le disque : l'entrée ne sert plus à rien.");
            explanation += gone;

            // Le signal d'alerte reste la raison, comme il reste le verdict.
            reason = suspicion is null ? gone : reason;
        }
        else if (uncertain)
        {
            var unsure = T(" MAUS n'a pas trouvé le programme visé, mais il n'est pas sûr d'avoir bien lu son chemin : l'entrée peut encore servir.");
            explanation += unsure;
            reason = suspicion is null ? unsure : reason;
        }
        else if (unread)
        {
            explanation += T(" MAUS n'a pas pu vérifier si le programme visé existe encore : Windows a refusé de lire son chemin.");
        }

        var title = match is { } m
            ? $"{T(m.App.Name)} ({T(m.Family.Item)})"
            : T("{0} (non répertorié)", displayName);

        return new Finding
        {
            Id = id,
            Title = title,
            Category = category ?? Optional(match?.Family.Label) ?? UnknownCategory,
            Status = status,
            Severity = severity,
            Current = publisher is null ? state : $"{state} · {publisher}",

            // Ce programme était autrefois dit introuvable : une marque « voulu » posée sur ce texte tient toujours.
            FormerCurrent = uncertain ? $"{state} · {T("programme introuvable")}" : null,
            Expected = expected,
            Explanation = $"{explanation} {facts}".TrimStart(),
            Reason = reason?.Trim(),
            ExplanationHasPcData = true,
            Advice = advice,
            SettingsPage = settingsPage,

            // Lot K7 : le Plan écarte un nom de valeur trop long ou à caractère de contrôle ; MAUS ne le désactive donc pas seul.
            Fixable = fixable && IsSafeValueName(entry.Name),
            Enabled = enabled,
            ReadInProfile = entry.InProfile,
        };
    }

    /// <summary>
    /// Familles « à désactiver », cochées d'avance : le nom ne suffit pas non plus, « Sauvegarde Steam.cmd » n'est pas Steam. Seul un fichier
    /// du catalogue, ou une application du Store, est ce logiciel. Un programme lu absent garde le nom de son entrée ; un disque débranché ne
    /// prouve pas cette absence.
    /// </summary>
    /// <param name="absent">Le programme est lu absent sur un lecteur présent (<see cref="IsOrphan"/>).</param>
    private static bool IsAnotherProgram((StartupApp App, StartupFamily Family) match, StartupEntry entry, bool absent) =>
        match.Family.Advice == StartupAdvice.Disable && entry.PackageName is null && !absent
        && !match.App.Executables.Contains(StartupParsers.FileNameOf(entry.Executable ?? string.Empty), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Verdict d'une entrée. La page des Paramètres n'est renseignée que lorsque le conseil y renvoie (texte <see cref="SettingsAdvice"/>) :
    /// entrée orpheline, protection désactivée, tâche d'une application du Store.
    /// </summary>
    private static (FindingStatus Status, Severity Severity, string? Expected, string? Advice, bool Fixable, string? Category, string? SettingsPage) Verdict(
        StartupEntry entry, StartupFamily? family, string? suspicion, bool orphan, bool enabled, bool isStore, bool isManaged)
    {
        var storeAdvice = isStore ? " " + SettingsAdvice : string.Empty;
        var storePage = isStore ? StartupAppsPage : null;

        // Une stratégie se retire là où elle a été posée : ni bouton, ni page de Windows, ni correction. Le signal d'alerte reste dit.
        if (entry.ByPolicy)
        {
            var policyAdvice = isManaged
                ? T("Affichage seul : une stratégie de Windows lance ce programme. Sur un PC géré, c'est normalement un choix de l'organisation : voyez avec son service informatique.")
                : T("Affichage seul : une stratégie de Windows lance ce programme, et MAUS ne la retire pas. Si vous ne l'avez pas voulue, retirez-la avec l'outil qui l'a posée ou, sur Windows Pro et plus, dans l'Éditeur de stratégie de groupe (tapez « gpedit.msc » dans le menu Démarrer).");
            return suspicion is null
                ? (FindingStatus.Info, Severity.Info, null, policyAdvice, false, null, null)
                : (FindingStatusExtensions.ForDeviation(Severity.Medium), Severity.Medium, T("vérifié par une analyse antivirus"),
                    T("Lancez une analyse complète avec Microsoft Defender (voir Module 1).") + " " + policyAdvice, false, SuspiciousCategory, null);
        }
        if (suspicion is not null)
        {
            var advice = T("Lancez une analyse complète avec Microsoft Defender (voir Module 1). En cas de doute, désactivez l'entrée et ne lancez pas ce programme.");
            return enabled
                ? (FindingStatusExtensions.ForDeviation(Severity.Medium), Severity.Medium, T("vérifié par une analyse antivirus"), advice, false, SuspiciousCategory, StartupAppsPage)
                : (FindingStatus.Info, Severity.Medium, T("vérifié par une analyse antivirus"), T("L'entrée est déjà désactivée. ") + advice, false, SuspiciousCategory, null);
        }

        if (entry.RunOnce)
        {
            return (FindingStatus.Info, Severity.Info, null,
                T("Affichage seul : cette commande s'exécutera une seule fois, puis Windows l'effacera."), false, null, null);
        }

        if (!enabled)
        {
            return family?.Advice == StartupAdvice.AlwaysKeep
                ? (FindingStatus.Info, Severity.Info, T("activé"), T("Cette protection est désactivée au démarrage : réactivez-la. ") + SettingsAdvice, false, null, StartupAppsPage)
                : (FindingStatus.Ok, Severity.Low, T("désactivé si inutile"), null, false, null, null);
        }

        if (orphan)
        {
            return (FindingStatus.Improvable, Severity.Low, T("désactivé (programme absent)"),
                T("Désactivez cette entrée : elle ne lance plus rien. ") + SettingsAdvice, !isStore, null, StartupAppsPage);
        }

        if (family is null)
        {
            return (FindingStatus.Info, Severity.Info, T("à vous de décider"),
                T("Si vous ne connaissez pas ce programme, recherchez son éditeur avant de le désactiver.") + storeAdvice, !isStore, null, storePage);
        }

        return family.Advice switch
        {
            StartupAdvice.Disable => (FindingStatus.Improvable, Severity.Low, T("désactivé"), T(family.Recommendation) + storeAdvice, !isStore, null, storePage),
            StartupAdvice.BrowserSettings => (FindingStatus.Improvable, Severity.Low, T("désactivé dans le navigateur"), T(family.Recommendation), false, null, null),
            StartupAdvice.DependsOnUse => (FindingStatus.Info, Severity.Info, T("selon votre usage"), T(family.Recommendation) + storeAdvice, !isStore, null, storePage),
            StartupAdvice.KeepIfUsed => (FindingStatus.Info, Severity.Info, T("activé si vous utilisez ce service"), T(family.Recommendation), false, null, null),
            _ => (FindingStatus.Ok, Severity.Info, T("activé"), T(family.Recommendation), false, null, null),
        };
    }

    private static Finding Summary(AuditContext context, List<StartupEntry> entries, List<Finding> entryFindings)
    {
        var active = entries.Count(e => e.Approval.Enabled && !e.RunOnce);
        var improvable = entryFindings.Count(f => f.Status == FindingStatus.Improvable);
        var suspicious = entryFindings.Count(f => f.Status == FindingStatus.Warning);
        return new Finding
        {
            Id = SummaryId,
            Title = T("Programmes lancés à l'ouverture de session"),
            Category = SummaryCategory,
            Status = FindingStatus.Info,
            Current = CountText(active, entries.Count, improvable, suspicious),
            Explanation = T("Chaque application lancée au démarrage retarde l'ouverture de session, occupe de la mémoire et parfois le processeur "
                + "en arrière-plan. Au-delà des réglages Windows, c'est ici que se gagne la performance au quotidien, surtout avec 8 Go de "
                + "mémoire ou un disque dur. Désactiver une entrée ne désinstalle rien : l'application se lance toujours quand vous l'ouvrez. "
                + "MAUS indique l'éditeur et le chemin de chaque programme ; les programmes non signés sont signalés par le Module 1."),
            Advice = T("Pour désactiver une entrée : Paramètres > Applications > Démarrage, ou Gestionnaire des tâches > Applications de démarrage. "
                + "Rien n'est supprimé et tout se réactive en un clic.")
                + (entryFindings.Any(f => f.Fixable)
                    ? Fixes.AdviceTexts.OfferText(
                        context,
                        T(" MAUS peut aussi le faire pour vous, sur la page Corrections : ce qui se désactive sans problème y est coché d'avance.") + Fixes.AdviceTexts.FromSimpleHome,
                        withoutRights: T(" MAUS peut aussi le faire pour vous, sur la page Corrections, une fois l'audit relancé avec les droits administrateur : ce qui se désactive sans problème y est coché d'avance.") + Fixes.AdviceTexts.FromSimpleHome)
                    : string.Empty),
            SettingsPage = StartupAppsPage,
        };
    }

    /// <summary>Le même décompte, limité à ce qui se lance pour tous les comptes ; <c>null</c> s'il n'y a rien.</summary>
    private static Finding? SummaryForWholePc(AuditContext context, List<StartupEntry> entries, List<Finding> entryFindings)
    {
        var forWholePc = entries.Where(e => !e.InProfile).ToList();
        if (forWholePc.Count == 0)
        {
            return null;
        }

        var summary = Summary(context, forWholePc, entryFindings.Where(f => !f.ReadInProfile).ToList());
        return summary with
        {
            Explanation = summary.Explanation + T(" Seuls les programmes lancés pour tous les comptes de ce PC sont comptés ici, pas ceux de votre profil : MAUS tourne sous un autre compte."),
        };
    }

    /// <summary>Événement 100 (durée du démarrage) et 101 (application qui ralentit le démarrage) du journal Diagnostics-Performance.</summary>
    private static Finding DetectBootTime(AuditContext context)
    {
        const string id = BootTimeId;
        var title = T("Durée du dernier démarrage mesurée par Windows");
        IReadOnlyList<EventRecordInfo> events;
        try
        {
            events = context.EventLogs.Query(PerformanceLog, null, [100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110], context.Now.DateTime.AddDays(-60), maxEvents: 400);
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, MeasureCategory);
        }
        catch (DataSourceUnavailableException)
        {
            return Finding.Unknown(id, title, T("Le journal des performances de démarrage est absent sur ce PC."), MeasureCategory);
        }

        var boot = events.Where(e => e.Id == 100).OrderByDescending(e => e.TimeCreated).FirstOrDefault();
        var seconds = boot is null ? null : StartupParsers.ParseMilliseconds(boot.Data, "BootTime");
        if (boot is null || seconds is null)
        {
            return Finding.Unknown(id, title,
                T("Aucune mesure de démarrage enregistrée ces 60 derniers jours. Avec le démarrage rapide actif, Windows en enregistre rarement (voir Module 5)."),
                MeasureCategory);
        }

        var explanation = T("Durée mesurée par Windows entre l'allumage et un bureau utilisable. C'est la référence pour juger le gain "
            + "après avoir désactivé des applications au démarrage. Avec le démarrage rapide actif, la mesure n'est prise qu'après un vrai "
            + "redémarrage et peut être faussée (voir Module 5).");
        if (StartupParsers.ParseMilliseconds(boot.Data, "MainPathBootTime") is { } mainPath)
        {
            explanation += T(" Dont {0} s avant l'affichage du bureau.", mainPath.ToString("0.0", Culture));
            if (StartupParsers.ParseMilliseconds(boot.Data, "BootPostBootTime") is { } postBoot)
            {
                explanation += T(" Puis {0} s après l'affichage du bureau, le temps que les programmes du démarrage se lancent.", postBoot.ToString("0.0", Culture));
            }
        }

        // Historique : les derniers démarrages mesurés, pour voir si la durée augmente avec le temps.
        var history = events.Where(e => e.Id == 100)
            .OrderByDescending(e => e.TimeCreated)
            .Select(e => (e.TimeCreated, Seconds: StartupParsers.ParseMilliseconds(e.Data, "BootTime")))
            .Where(b => b.Seconds is > 0)
            .Take(5)
            .ToList();
        if (history.Count > 1)
        {
            explanation += T(" Derniers démarrages : {0}.",
                string.Join(", ", history.Select(b => T("{0} s le {1}", b.Seconds!.Value.ToString("0.0", Culture), b.TimeCreated.ToString("d", Culture)))));
        }

        // Ce que Windows signale lui-même comme ayant ralenti le démarrage (événements 101 à 110 du même journal ;
        // sens des numéros : eventlogxp.com, « Windows boot performance diagnostics » ; noms des champs relevés le 27/10/2026).
        var slow = events
            .Where(e => e.Id is >= 101 and <= 110)
            .Select(e => (Label: SlowdownLabel(e), Delay: StartupParsers.ParseMilliseconds(e.Data, "DegradationTime")))
            .Where(a => a.Label is not null && a.Delay is > 0)
            .GroupBy(a => a.Label!, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Label: g.Key, Delay: g.Max(a => a.Delay!.Value)))
            .OrderByDescending(a => a.Delay)
            .Take(5)
            .ToList();
        if (slow.Count > 0)
        {
            explanation += T(" Signalé par Windows comme ayant ralenti le démarrage (ces 60 derniers jours) : ")
                + string.Join(", ", slow.Select(a => $"{a.Label} (+{a.Delay.ToString("0.0", Culture)} s)")) + ".";
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = MeasureCategory,
            Status = FindingStatus.Info,
            Current = T("{0} s, le {1}", seconds.Value.ToString("0.0", Culture), boot.TimeCreated.ToString("d", Culture)),
            Explanation = explanation,
            Advice = T("Désactivez les entrées inutiles, puis redémarrez (et non « Arrêter »). Chaque audit fait dans la fenêtre de MAUS note cette durée : après quelques démarrages, comparez les mesures dans le carnet de santé, page Suivi."),
            Measures = Follow.HealthLog.BootMeasures(events.Where(e => e.Id == 100)
                .Select(e => (e.TimeCreated, StartupParsers.ParseMilliseconds(e.Data, "BootTime")))),
        };
    }

    /// <summary>
    /// Ce qui a ralenti un démarrage, d'après l'événement : son nom (programme, pilote, service, périphérique) précédé de sa
    /// nature, ou la seule nature pour les étapes de Windows (stratégies, optimisations, gestionnaire de session).
    /// </summary>
    private static string? SlowdownLabel(EventRecordInfo record)
    {
        var name = record.Data.GetValueOrDefault("FriendlyName") is { Length: > 0 } friendly ? friendly : record.Data.GetValueOrDefault("Name");
        string? Named(string kind) => string.IsNullOrWhiteSpace(name) ? null : T("{0} {1}", kind, name);
        return record.Id switch
        {
            101 => Named(T("programme")),
            102 => Named(T("pilote")),
            103 => Named(T("service")),
            109 => Named(T("périphérique")),
            104 => T("démarrage du cœur de Windows"),
            105 or 106 => T("préchargement des programmes par Windows"),
            107 => T("stratégies de l'ordinateur"),
            108 => T("stratégies de l'utilisateur"),
            110 => T("gestionnaire de session de Windows"),
            _ => null,
        };
    }

    private static string LogonTasksTitle => T("Tâches planifiées lancées à l'ouverture de session");

    private static string TaskCommandsTitle => T("Commandes lancées par les tâches planifiées");

    /// <summary>Les deux constats sur les tâches planifiées (MSFT_ScheduledTask), lues une seule fois.</summary>
    private Finding[] DetectTasks(AuditContext context)
    {
        try
        {
            // Windows a toujours ses propres tâches : une liste entièrement vide n'a pas été lue.
            var rows = context.Cim.QueryNeverEmpty(TasksQuery, TaskSchedulerScope);
            return [DetectLogonTasks(context, rows), DetectSuspiciousTasks(context, rows)];
        }
        catch (MausAccessDeniedException)
        {
            return [Finding.AdminRequired(Follow.WhatChanged.TasksFindingId, LogonTasksTitle, OtherSourcesCategory), Finding.AdminRequired(SuspiciousTasksId, TaskCommandsTitle, OtherSourcesCategory)];
        }
        catch (DataSourceUnavailableException)
        {
            var reason = T("La liste des tâches planifiées est indisponible sur ce PC.");
            return [Finding.Unknown(Follow.WhatChanged.TasksFindingId, LogonTasksTitle, reason, OtherSourcesCategory), Finding.Unknown(SuspiciousTasksId, TaskCommandsTitle, reason, OtherSourcesCategory)];
        }
    }

    /// <summary>
    /// Toutes les tâches activées hors dossier \Microsoft\, quel que soit leur déclencheur, passées au même contrôle que les entrées de
    /// démarrage. Affichage seul, orange au plus : un technicien crée aussi des tâches de ce genre.
    /// </summary>
    private Finding DetectSuspiciousTasks(AuditContext context, IReadOnlyList<CimRow> rows)
    {
        var tasks = rows.Select(StartupParsers.ParseTaskActions).OfType<TaskActionsInfo>().OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var names = new List<string>();
        var details = new List<string>();
        foreach (var task in tasks)
        {
            foreach (var action in task.Actions)
            {
                var executable = _environment.Expand(action.Executable);
                var arguments = _environment.Expand(action.Arguments);
                if (StartupParsers.TaskSuspicionReason(executable, arguments, TaskPublisher(context.Files, executable)) is { } reason)
                {
                    // Le résumé d'audit garde « Constaté » : le nom, sans identifiant de compte, et le fichier lancé, jamais la commande entière.
                    var name = WithoutAccountId(task.Name);
                    names.Add($"{name} ({StartupParsers.FileNameOf(executable)})");
                    details.Add($"{name} ({$"{action.Executable} {action.Arguments}".Trim()}) : {reason}");
                    break;
                }
            }
        }

        var explanation = T("Le Planificateur de tâches peut lancer un programme à l'ouverture de session, à heure fixe ou à un autre moment. MAUS regarde "
            + "toutes les tâches activées, sauf celles de Windows (dossier Microsoft), et signale ce qui sort de l'ordinaire : programme rangé dans "
            + "un dossier temporaire, script .vbs, .js ou .ps1 ouvert directement ou par l'hôte de scripts de Windows, commande PowerShell "
            + "cachée, nom qui semble tiré au hasard. Un fichier .bat ou .cmd ne suffit pas à signaler une tâche. Une tâche signalée n'est pas "
            + "forcément dangereuse. Ce contrôle ne remplace pas un antivirus ; sans droits administrateur, les tâches d'autres comptes peuvent manquer.");
        if (names.Count == 0)
        {
            return new Finding
            {
                Id = SuspiciousTasksId,
                Title = TaskCommandsTitle,
                Category = OtherSourcesCategory,

                // Sans droits, la liste est partielle : rien vu ne veut pas dire conforme, et le texte ne parle que de ce qui a été lu.
                Status = context.IsElevated ? FindingStatus.Ok : FindingStatus.Info,
                Current = tasks.Count == 0 && context.IsElevated ? T("aucune tâche activée en dehors de celles de Windows")
                    : tasks.Count == 0 ? T("aucune tâche lue en dehors de celles de Windows")
                    : Plural(tasks.Count, T("aucune tâche à vérifier ({0} lue)"), T("aucune tâche à vérifier ({0} lues)")),
                Expected = T("aucune tâche à vérifier"),
                Explanation = explanation,
            };
        }

        var found = string.Join(ListSeparator, names);
        return new Finding
        {
            Id = SuspiciousTasksId,
            Title = TaskCommandsTitle,
            Category = OtherSourcesCategory,
            Status = FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = T("{0} : {1}", Plural(names.Count, T("{0} tâche à vérifier"), T("{0} tâches à vérifier")), found),

            // Le compte s'écrivait « tâche(s) » : une marque « voulu » posée sur ce texte tient toujours.
            FormerCurrent = T("{0} tâche(s) à vérifier : {1}", names.Count, found),
            Expected = T("aucune tâche à vérifier"),

            // Ce qui a été trouvé d'abord ; l'accueil simple garde l'explication générale.
            Explanation = T(" À vérifier : {0}.", string.Join(ListSeparator, details)).TrimStart() + " " + explanation,
            Reason = explanation,
            ExplanationHasPcData = true,
            Advice = T("Vérifiez que vous reconnaissez chaque tâche. Si elle est voulue, cliquez sur « C'est voulu » sous ce constat, sur la page Constats de MAUS. En cas de doute, "
                + "lancez une analyse antivirus complète et désactivez la tâche dans le Planificateur de tâches, sans la supprimer."),
        };
    }

    /// <summary>Nom d'une tâche tel qu'il s'affiche : sans l'identifiant de compte que certaines portent à la fin.</summary>
    private static string WithoutAccountId(string taskName) => Follow.WhatChanged.KeptTasks([taskName])![0].Name;

    /// <summary>Éditeur du fichier lancé par une tâche ; « ? » si le fichier n'a pas pu être lu, car MAUS ne sait alors pas s'il en a un.</summary>
    private static string? TaskPublisher(IFileSystemReader files, string executable) =>
        Path.IsPathFullyQualified(executable) && !FinalPath.IsRemote(executable) && SafeExists(files, executable) == true
            ? SafeVersionInfo(files, executable).Company
            : "?";

    /// <summary>Tâches planifiées hors dossier \Microsoft\, activées et lancées à l'ouverture de session (MSFT_ScheduledTask).</summary>
    private static Finding DetectLogonTasks(AuditContext context, IReadOnlyList<CimRow> rows)
    {
        var tasks = rows.Select(StartupParsers.ParseLogonTask).OfType<LogonTaskInfo>().ToList();
        var explanation = T("Certains programmes se lancent par le Planificateur de tâches plutôt que par la liste de démarrage : ils n'apparaissent "
            + "pas dans le Gestionnaire des tâches. Les tâches de Windows (dossier Microsoft) sont exclues ; sans droits administrateur, "
            + "les tâches d'autres comptes peuvent manquer.");
        var found = tasks.Select(t => $"{WithoutAccountId(t.Name)} ({t.Command ?? T("action non exécutable")})").ToList();

        return new Finding
        {
            Id = Follow.WhatChanged.TasksFindingId,
            Title = LogonTasksTitle,
            Category = OtherSourcesCategory,

            // Sans droits, la liste est partielle : rien vu ne veut pas dire conforme, et le texte ne parle que de ce qui a été lu.
            Status = found.Count == 0 && context.IsElevated ? FindingStatus.Ok : FindingStatus.Info,
            Current = found.Count == 0 && context.IsElevated ? T("aucune tâche tierce")
                : found.Count == 0 ? T("aucune tâche tierce parmi celles lues")
                : Plural(found.Count, T("{0} tâche"), T("{0} tâches")),
            Explanation = found.Count == 0 ? explanation : T(" Tâches trouvées : ").TrimStart() + string.Join(ListSeparator, found) + ". " + explanation,
            Reason = explanation,
            Advice = found.Count == 0 ? null : T("Si une de ces tâches ne vous sert pas, désactivez-la dans le Planificateur de tâches, sans la supprimer.")
                + Fixes.AdviceTexts.OfferText(
                    context,
                    T(" MAUS peut aussi le faire pour vous, une tâche à la fois ; « Annuler cette correction » la réactive."),
                    withoutRights: T(" MAUS peut aussi le faire pour vous, une tâche à la fois, une fois l'audit relancé avec les droits administrateur ; « Annuler cette correction » la réactive.")),
            Fixable = found.Count > 0,
            Followed = Follow.WhatChanged.KeptTasks(tasks.Select(t => t.Name)),
        };
    }

    /// <summary>Services en démarrage automatique dont l'éditeur n'est pas Microsoft (affichage seul).</summary>
    private Finding DetectThirdPartyServices(AuditContext context, string windowsDirectory)
    {
        const string id = "M12.third-party-services";
        var title = T("Services tiers démarrant avec Windows");
        IReadOnlyList<CimRow> rows;
        try
        {
            rows = context.Cim.QueryNeverEmpty(ServicesQuery);
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, OtherSourcesCategory);
        }
        catch (DataSourceUnavailableException)
        {
            return Finding.Unknown(id, title, T("La liste des services est indisponible."), OtherSourcesCategory);
        }

        var services = new List<string>();
        var remote = new List<string>();
        var remoteAdvice = string.Empty;
        var companies = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var (executable, _) = StartupParsers.SplitCommand(_environment.Expand(row.GetString("PathName") ?? string.Empty));
            if (executable.Length == 0)
            {
                continue;
            }

            if (!companies.TryGetValue(executable, out var company))
            {
                company = Path.IsPathFullyQualified(executable) ? SafeVersionInfo(context.Files, executable).Company?.Trim() : null;
                companies[executable] = company;
            }

            var isMicrosoft = string.IsNullOrEmpty(company)
                ? IsUnder(executable, windowsDirectory) || !Path.IsPathFullyQualified(executable)
                : company.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);
            if (!isMicrosoft)
            {
                var name = row.GetString("DisplayName") is { Length: > 0 } display ? display : row.GetString("Name") ?? "?";
                services.Add(string.IsNullOrEmpty(company) ? name : $"{name} ({company})");

                // Souvent, un tel outil ne démarre que par un service : même phrase que pour une entrée de démarrage, et le nom toujours visible.
                if (Catalog.Value.Match(name, StartupParsers.FileNameOf(executable), null) is { Family.Id: "remote-control" } known)
                {
                    remote.Add(name);
                    remoteAdvice = " " + T(known.Family.Recommendation);
                }
            }
        }

        const int shown = 12;
        var list = string.Join(", ", services.Order(StringComparer.CurrentCultureIgnoreCase).Take(shown));
        return new Finding
        {
            Id = id,
            Title = title,
            Category = OtherSourcesCategory,
            Status = FindingStatus.Info,
            Current = Plural(services.Count, T("{0} service tiers en démarrage automatique"), T("{0} services tiers en démarrage automatique")),
            Explanation = T("Services installés par d'autres éditeurs que Microsoft (pilotes, antivirus, outils de mise à jour, anti-triche) : "
                + "ils démarrent avec Windows, avant même l'ouverture de session.")
                + (services.Count == 0 ? string.Empty : $" {list}{(services.Count > shown ? T(", et {0} autre(s)", services.Count - shown) : string.Empty)}.")
                + (remote.Count == 0 ? string.Empty : T(" Prise en main à distance : {0}.", string.Join(ListSeparator, remote)) + remoteAdvice),
            Advice = T("Affichage seul : ne désactivez pas un service sans savoir à quoi il sert. MAUS ne les modifiera pas."),
        };
    }

    private static bool IsLocalPath([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? executable) =>
        executable is not null && Path.IsPathFullyQualified(executable) && !FinalPath.IsRemote(executable);

    /// <summary>Orphelin seulement si le fichier est lu absent sur un lecteur présent : erreur de lecture ou disque débranché ne prouvent rien.</summary>
    private static bool IsOrphan(IFileSystemReader files, string? executable, string windowsDirectory) =>
        IsLocalPath(executable) && SafeExists(files, executable) == false && !IsUnder(executable, windowsDirectory) && SafeRootExists(files, executable);

    /// <summary>Le fichier existe-t-il ? <c>null</c> si la lecture a échoué : ce n'est pas une absence.</summary>
    private static bool? SafeExists(IFileSystemReader files, string path)
    {
        try
        {
            return files.IsFilePresent(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or MausAccessDeniedException)
        {
            return null;
        }
    }

    private static bool SafeRootExists(IFileSystemReader files, string path)
    {
        try
        {
            return Path.GetPathRoot(path) is { Length: > 0 } root && files.DirectoryExists(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or MausAccessDeniedException)
        {
            return false;
        }
    }

    /// <summary>Sous le dossier Windows ou Program Files, où écrire demande les droits administrateur ; chemin normalisé, « .. » ne compte pas.</summary>
    private static bool IsInProtectedFolder(string? path, string windowsDirectory)
    {
        if (path is null || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        try
        {
            var full = Path.GetFullPath(path);
            return IsUnder(full, windowsDirectory)
                || IsUnder(full, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
                || IsUnder(full, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static (string? Company, string? Product, string? Version) SafeVersionInfo(IFileSystemReader files, string path)
    {
        try
        {
            return files.GetVersionInfo(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or MausAccessDeniedException)
        {
            return (null, null, null);
        }
    }

    private static bool IsUnder(string path, string directory) =>
        directory.Length > 0 && path.StartsWith(directory + "\\", StringComparison.OrdinalIgnoreCase);

    private static string UniqueId(string id, HashSet<string> used)
    {
        var candidate = id;
        for (var i = 2; !used.Add(candidate); i++)
        {
            candidate = $"{id}-{i}";
        }

        return candidate;
    }

    private sealed record RegistrySource(string Id, string Label, RegistryHive Hive, string Path, string? ApprovedKey)
    {
        /// <summary>Clé d'une stratégie : ses entrées se lancent à chaque fois et ne se désactivent pas dans la liste de démarrage.</summary>
        public bool ByPolicy { get; init; }
    }

    /// <summary>Une entrée de démarrage, quelle que soit sa source.</summary>
    private sealed record StartupEntry(
        string SourceId,
        string SourceLabel,
        string Name,
        string MatchName,
        string Command,
        string? Executable,
        string Arguments,
        ApprovalState Approval,
        bool RunOnce,
        string? PackageName,
        string? Publisher)
    {
        /// <summary>Ruche et sous-clé <c>StartupApproved</c> qui portent l'état ; <c>null</c> si l'entrée ne se désactive pas ainsi (Store, RunOnce, stratégie).</summary>
        public RegistryHive ApprovalHive { get; init; }

        public string? ApprovalKey { get; init; }

        /// <summary>Entrée propre au profil du compte lu : elle ne dit rien des autres comptes du PC.</summary>
        public bool InProfile { get; init; }

        /// <summary>Raccourci dont la cible n'a pas pu être lue : MAUS ne peut pas dire ce qu'il lance.</summary>
        public bool UnreadableShortcut { get; init; }

        /// <summary>
        /// Commande sans guillemets que rien ne permet de découper sûrement, ou chemin que Windows a refusé de lire : si le programme retenu
        /// est absent, cela ne prouve pas que celui de l'entrée l'est.
        /// </summary>
        public bool ProgramUncertain { get; init; }

        /// <summary>Lancée par une stratégie de Windows : affichage seul, MAUS ne la retire pas.</summary>
        public bool ByPolicy { get; init; }
    }
}
