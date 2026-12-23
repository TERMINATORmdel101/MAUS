using System.Globalization;
using Maus.Core.Fixes;
using Maus.Core.Modules.M01Audit;
using Maus.Core.Platform;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M19Backup;

/// <summary>
/// Module 19 — Sauvegardes : « si le disque lâche demain, perdez-vous vos fichiers ? ». Protection du système et points de
/// restauration, outils de réparation de Windows, sauvegarde des dossiers par OneDrive, Historique des fichiers, logiciels de sauvegarde installés. Lecture seule.
/// </summary>
public sealed class BackupModule : IAuditModule
{
    internal const string RestorePointsQuery = "SELECT SequenceNumber, CreationTime FROM SystemRestore";
    internal const string ShellFolders = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
    internal const string OneDriveAccounts = @"Software\Microsoft\OneDrive\Accounts";
    internal const int RecentRestorePointDays = 30;

    /// <summary>
    /// Page « Système > Informations système » des Paramètres (Microsoft Learn, « Launch Windows Settings ») : elle porte le lien
    /// « Protection du système » cité par le conseil. La fenêtre de la protection du système elle-même n'a pas d'adresse ms-settings.
    /// </summary>
    internal const string AboutPage = "ms-settings:about";

    /// <summary>
    /// Logiciels de sauvegarde reconnus dans la liste des programmes installés : nom montré, puis nom donné par l'éditeur (fiches
    /// winget de Veeam, d'Acronis, d'AOMEI et d'EaseUS ; aide d'Acronis pour True Image ; copie publiée de la clé Uninstall pour
    /// Macrium). Liste courte choisie par MAUS. Le nom doit être entier, suivi au plus d'une édition ou d'une version : « AOMEI Partition Assistant » n'est pas une
    /// sauvegarde. Les synchronisations (Google Drive, Dropbox) n'y sont pas : un fichier supprimé ou abîmé l'est aussi en ligne.
    /// </summary>
    private static readonly (string Label, string Name)[] BackupSoftware =
    [
        ("Veeam Agent", "Veeam Agent for Microsoft Windows"),
        ("Macrium Reflect", "Macrium Reflect"),
        ("Acronis True Image", "Acronis True Image"),
        ("Acronis Cyber Protect", "Acronis Cyber Protect"),
        ("AOMEI Backupper", "AOMEI Backupper"),
        ("EaseUS Todo Backup", "EaseUS Todo Backup"),
    ];

    /// <summary>Suites de nom qui désignent un autre produit : composant fourni à d'autres PC, prise en main à distance.</summary>
    private static readonly string[] OtherProducts = ["Redistributable", "Connect"];

    private static string Category => T("Sauvegardes");

    public string Id => "M19";

    public string Title => T("Sauvegardes");

    public int Order => 190;

    public async Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var recovery = await RiskyChangesAuditModule.ReadRecoveryEnvironmentAsync(context, cancellationToken).ConfigureAwait(false);
        return
        [
            DetectRestorePoints(context),
            DescribeRecoveryEnvironment(context, recovery),
            Finding.Guard(PersonalFilesId, PersonalFilesTitle, Category, () => DetectPersonalFiles(context)),
        ];
    }

    /// <summary>
    /// La restauration « à un moment donné » de Windows 11. Source : « Point-in-time restore for Windows » (Microsoft Learn, page du
    /// 18/11/2026) : tout le système, fichiers personnels compris, points gardés 72 heures au plus, place partagée avec la Restauration
    /// du système, clé BitLocker demandée si le disque est chiffré. Aucune source documentée ne dit où lire si elle est active : MAUS ne
    /// le devine pas.
    /// </summary>
    private static string PointInTimeNote => T("Les versions récentes de Windows 11 peuvent aussi remettre tout le PC à un moment des trois derniers jours : voir Paramètres > Système > Récupération. Cela remet aussi vos documents dans leur état d'alors, et demande la clé BitLocker si le disque est chiffré. Ce n'est pas une sauvegarde. MAUS ne lit pas si cette restauration est active.");

    private static Finding DetectRestorePoints(AuditContext context)
    {
        const string id = "M19.restore-points";
        var title = T("Protection du système et points de restauration");
        var state = new WmiSystemRestore(context.Registry).GetProtectionState(Maus.Core.Fixes.RestorePointCreator.SystemDrive);
        if (state == ProtectionState.DisabledByPolicy)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = Category,
                Status = FindingStatus.Info,
                Current = T("coupée par une stratégie"),
                Explanation = T("La protection du système est coupée par une stratégie (PC géré ou réglage d'entreprise) : aucun point de restauration n'est possible."),
            };
        }

        DateTime? latest = null;
        var count = 0;
        string? unread = null;
        try
        {
            var rows = context.Cim.Query(RestorePointsQuery, CimScopes.SystemRestore);
            count = rows.Count;
            latest = rows.Select(r => ParseDmtf(r.GetString("CreationTime"))).OfType<DateTime>().DefaultIfEmpty().Max() is { } max && max != default ? max : null;
        }
        catch (MausAccessDeniedException) when (!context.IsElevated)
        {
            unread = T("liste des points illisible sans droits administrateur");
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            unread = T("liste des points illisible");
        }

        var now = context.Now.LocalDateTime;
        var points = unread
            ?? (latest is { } last
                ? count > 1 ? T("{0} points, le plus récent le {1:d}", count, last) : T("{0} point, du {1:d}", count, last)
                : count > 0 ? Plural(count, T("{0} point, date illisible"), T("{0} points, dates illisibles"))
                : T("aucun point de restauration"));
        var noRecentPoint = unread is null && (latest is { } newest ? (now - newest).TotalDays > RecentRestorePointDays : count == 0);
        return state switch
        {
            ProtectionState.Enabled => new Finding
            {
                Id = id,
                Title = title,
                Category = Category,
                Status = latest is { } l && (now - l).TotalDays <= RecentRestorePointDays ? FindingStatus.Ok : FindingStatus.Info,
                Severity = Severity.Low,
                Current = T("activée sur C: · {0}", points),
                Expected = T("activée, avec un point récent"),
                Explanation = T("Un point de restauration permet de revenir à l'état d'avant une mise à jour, un pilote ou un réglage qui pose problème, sans toucher à vos documents. Windows en crée lors des mises à jour importantes, et MAUS en propose un avant ses corrections.")
                    + " " + PointInTimeNote
                    + " " + T("Les deux restaurations partagent la même place sur le disque : quand elle manque, les points les plus anciens partent d'abord, ceux de MAUS compris."),
                Advice = noRecentPoint
                    ? T("Aucun point récent : vous pouvez en créer un maintenant (Paramètres > Système > Informations système > Protection du système > Créer).")
                    : null,
                SettingsPage = noRecentPoint ? AboutPage : null,
            },
            ProtectionState.Disabled => new Finding
            {
                Id = id,
                Title = title,
                Category = Category,
                Status = FindingStatusExtensions.ForDeviation(Severity.Medium),
                Severity = Severity.Medium,
                Current = T("désactivée sur C:"),
                Expected = T("activée"),
                Explanation = T("Sans protection du système, Windows ne crée aucun point de restauration : il devient plus difficile de revenir en arrière après une mise à jour, un pilote ou un réglage qui pose problème. Certains outils d'« optimisation » la coupent pour gagner un peu de place sur le disque.")
                    + " " + PointInTimeNote,
                Advice = T("Activez-la : Paramètres > Système > Informations système > Protection du système > Configurer > Activer, avec 3 à 5 % du disque.")
                    + Fixes.AdviceTexts.OfferText(
                        context,
                        T(" MAUS peut aussi l'activer, avec votre accord, avant sa première correction."),
                        withoutRights: T(" MAUS peut aussi l'activer, avec votre accord, avant sa première correction, une fois l'audit relancé avec les droits administrateur.")),
                SettingsPage = AboutPage,
            },

            // Windows réserve cette lecture aux administrateurs : sans droits, relancer l'audit suffit.
            ProtectionState.Unknown when !context.IsElevated => Finding.AdminRequired(id, title, Category),
            _ => Finding.Unknown(id, title, T("L'état de la protection du système n'a pas pu être lu."), Category),
        };
    }

    internal static string RecoveryEnvironmentTitle => T("Secours si Windows ne démarre plus");

    /// <summary>Que faire quand il est désactivé ; repris par le Module 1.</summary>
    internal static string RecoveryEnvironmentAdvice(bool managed) => managed
        ? T("Si personne ne l'a voulu, signalez-le au service informatique qui gère ce PC.")
        : T("Réactiver l'environnement de récupération (commande « reagentc /enable » en administrateur) ; s'il est introuvable, sauvegardez vos données, puis réparez ou réinstallez Windows avec l'outil officiel de Microsoft.");

    /// <summary>
    /// Environnement de récupération de Windows (WinRE). Sources : Microsoft Learn, « Windows Recovery Environment (Windows RE) » et
    /// « Quick machine recovery » (page du 17/12/2026), qui passe par lui pour chercher une solution dans Windows Update. Activé ne dit
    /// pas qu'une réparation réussira.
    /// </summary>
    private static Finding DescribeRecoveryEnvironment(AuditContext context, bool? enabled)
    {
        const string id = "M19.recovery-environment";
        if (enabled is not { } on)
        {
            return context.IsElevated
                ? Finding.Unknown(id, RecoveryEnvironmentTitle, T("L'état des outils de réparation de Windows n'a pas pu être lu."), Category)
                : Finding.AdminRequired(id, RecoveryEnvironmentTitle, Category);
        }

        var tools = T("Ces outils s'appellent « environnement de récupération » (WinRE). Selon sa version et ses réglages, Windows peut aussi y chercher seul une solution sur Internet : voir Paramètres > Système > Récupération. Si le disque est chiffré, gardez la clé BitLocker ailleurs que sur ce PC.");
        return new Finding
        {
            Id = id,
            Title = RecoveryEnvironmentTitle,
            Category = Category,
            Status = on ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = on ? T("activé") : T("désactivé"),
            Expected = T("activé"),
            Explanation = (on
                ? T("Si Windows ne démarre plus, il peut ouvrir ses outils de réparation, sans garantie qu'ils suffisent.")
                : T("Si Windows ne démarre plus, il ne pourra pas ouvrir ses outils de réparation.")) + " " + tools,
            Advice = on ? null : RecoveryEnvironmentAdvice(context.Hardware.IsManaged),
        };
    }

    private const string PersonalFilesId = "M19.personal-files";

    private static string PersonalFilesTitle => T("Sauvegarde automatique de vos fichiers");

    private static Finding DetectPersonalFiles(AuditContext context)
    {
        var registry = context.Registry;
        var folders = new (string Value, string Label)[] { ("Personal", T("Documents")), ("Desktop", T("Bureau")), ("My Pictures", T("Images")) };
        // Le mot « OneDrive » dans un chemin ne prouve rien sans compte connecté.
        var hasOneDriveAccount = registry.GetSubKeyNames(RegistryHive.CurrentUser, OneDriveAccounts).Any();
        var inOneDrive = folders
            .Where(f => hasOneDriveAccount && registry.GetString(RegistryHive.CurrentUser, ShellFolders, f.Value) is { } path && path.Contains("OneDrive", StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Label)
            .ToList();
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var fileHistory = context.Files.FileExists(Path.Combine(localAppData, "Microsoft", "Windows", "FileHistory", "Configuration", "Config1.xml"));

        // Un logiciel installé pour tout le PC se voit de tous les comptes : le constat limité à lui garde ce sens dans un autre profil.
        var forAllUsers = InstalledBackupSoftware(registry, forAllUsers: true, out _);
        var software = InstalledBackupSoftware(registry, forAllUsers: false, out var readable);
        if (!readable && inOneDrive.Count == 0 && !fileHistory)
        {
            return Finding.Unknown(PersonalFilesId, PersonalFilesTitle, T("MAUS n'a pas pu lire la liste des programmes installés : il ne peut pas dire si un logiciel de sauvegarde est présent."), Category) with { ReadInProfile = true };
        }

        return DescribePersonalFiles(inOneDrive, fileHistory, software) with
        {
            ReadInProfile = true,
            WithoutProfile = forAllUsers.Count > 0 ? DescribePersonalFiles([], false, forAllUsers) : null,
        };
    }

    private static Finding DescribePersonalFiles(List<string> inOneDrive, bool fileHistory, List<string> software)
    {
        var found = new List<string>();
        var checks = new List<string>();
        if (inOneDrive.Count > 0)
        {
            found.Add(T("dossiers dans OneDrive ({0}), date de la dernière copie non lue", string.Join(", ", inOneDrive)));
            checks.Add(T("Vérifiez que la synchronisation est à jour : icône OneDrive de la barre des tâches."));
        }

        if (fileHistory)
        {
            found.Add(T("Historique des fichiers configuré, état non vérifié"));
            checks.Add(T("Vérifiez la date de la dernière copie : Panneau de configuration > Historique des fichiers."));
        }

        if (software.Count > 0)
        {
            found.Add(T("logiciel de sauvegarde installé ({0}), date de la dernière copie non lue", string.Join(", ", software)));
            checks.Add(T("MAUS voit que ce logiciel est installé, pas s'il copie vos fichiers : ouvrez-le, vérifiez la date de la dernière copie et assurez-vous que cette copie est sur un autre disque que celui du PC."));
        }

        // Un dossier dans OneDrive, un logiciel installé ou un fichier de réglages disent qu'un réglage existe, pas qu'une copie se fait encore : jamais vert.
        var detected = found.Count > 0;
        return new Finding
        {
            Id = PersonalFilesId,
            Title = PersonalFilesTitle,
            Category = Category,
            Status = detected ? FindingStatus.Info : FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = detected ? string.Join(" · ", found) : T("aucune sauvegarde automatique détectée"),
            Expected = T("vos documents copiés ailleurs que sur ce disque"),
            Explanation = T("Un disque qui lâche, un vol, une chute ou un rançongiciel, et des années de photos et de documents disparaissent. Une sauvegarde automatique copie vos fichiers ailleurs que sur ce disque.")
                + (inOneDrive.Count > 0
                    ? " " + T("MAUS voit que ces dossiers sont dans OneDrive, pas si la synchronisation est à jour. Un fichier supprimé l'est aussi en ligne ; d'après Microsoft, il se restaure depuis la corbeille de OneDrive pendant 30 jours avec un compte personnel, et 93 jours avec un compte professionnel ou scolaire, sauf si l'administrateur a changé ce réglage.")
                    : string.Empty),
            Advice = detected
                ? string.Join(' ', checks)
                : T("Activez la sauvegarde des dossiers dans OneDrive (5 Go gratuits), ou l'Historique des fichiers sur un disque externe (Panneau de configuration > Historique des fichiers). Si vous utilisez un autre logiciel de sauvegarde, cliquez sur « C'est voulu » sous ce constat, sur la page Constats de MAUS."),
        };
    }

    /// <summary>
    /// Noms des logiciels de sauvegarde installés, sans leur version : la valeur constatée reste la même après une mise à jour.
    /// Liste des programmes illisible : aucun, et <paramref name="readable"/> est faux.
    /// </summary>
    private static List<string> InstalledBackupSoftware(IRegistryReader registry, bool forAllUsers, out bool readable)
    {
        var installed = InstalledPrograms.Read(registry, out readable, forAllUsers).Select(p => p.Name.Trim()).ToList();
        return [.. BackupSoftware.Where(s => installed.Exists(name => IsProduct(name, s.Name))).Select(s => s.Label)];
    }

    private static bool IsProduct(string name, string product) =>
        name.StartsWith(product, StringComparison.OrdinalIgnoreCase)
        && (name.Length == product.Length || name[product.Length] == ' ')
        && !OtherProducts.Any(other => name.AsSpan(product.Length).Contains(other, StringComparison.OrdinalIgnoreCase));

    private static DateTime? ParseDmtf(string? value) =>
        value is { Length: >= 14 } && DateTime.TryParseExact(value[..14], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? date.ToLocalTime()
            : null;
}
