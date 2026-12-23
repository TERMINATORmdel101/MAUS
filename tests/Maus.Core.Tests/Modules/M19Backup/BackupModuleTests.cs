using Maus.Core.Hardware;
using Maus.Core.Modules.M19Backup;
using Maus.Core.Platform;
using Maus.Core.Tests.Modules.M01Audit;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M19Backup;

public class BackupModuleTests
{
    private const string SppClients = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SPP\Clients";
    private const string RestoreClient = "{09F7EDC5-294E-4180-AF6A-FB0E6A0E9513}";

    private static readonly string[] SystemDrive = ["C:"];

    private static FakeRegistry ProtectionOn() => new FakeRegistry().Set(RegistryHive.LocalMachine, SppClients, RestoreClient, SystemDrive);

    private static FakeCim Points(params string[] dates) =>
        new FakeCim().Answer(BackupModule.RestorePointsQuery, CimScopes.SystemRestore,
            dates.Select((d, i) => new Dictionary<string, object?> { ["SequenceNumber"] = (uint)i, ["CreationTime"] = d }).ToArray());

    private static async Task<Finding> Get(string id, FakeRegistry registry, FakeCim? cim = null, FakeFiles? files = null) =>
        (await new BackupModule().DetectAsync(TestContext.Create(registry: registry, cim: cim, files: files), CancellationToken.None)).Single(f => f.Id == id);

    [Fact]
    public async Task Protection_with_a_recent_point_is_compliant()
    {
        var finding = await Get("M19.restore-points", ProtectionOn(), Points("20260920100000.000000-000"));

        Assert.Equal(FindingStatus.Ok, finding.Status);
        Assert.Contains("1 point", finding.Current, StringComparison.Ordinal);
        Assert.Null(finding.SettingsPage);

        // Le point de restauration se décoche : il est proposé, pas garanti.
        Assert.Contains("MAUS en propose un avant ses corrections.", finding.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Protection_without_any_point_opens_the_about_page()
    {
        var finding = await Get("M19.restore-points", ProtectionOn(), Points());

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Contains("Protection du système", finding.Advice, StringComparison.Ordinal);
        Assert.Equal("ms-settings:about", finding.SettingsPage);
    }

    /// <summary>Des points existent sans date lisible : ils ne sont pas dits absents, et en créer un n'est pas conseillé.</summary>
    [Theory]
    [InlineData(1, "activée sur C: · 1 point, date illisible")]
    [InlineData(2, "activée sur C: · 2 points, dates illisibles")]
    public async Task Points_without_a_readable_date_are_still_counted(int count, string current)
    {
        var finding = await Get("M19.restore-points", ProtectionOn(), Points([.. Enumerable.Repeat("?", count)]));

        Assert.Equal((FindingStatus.Info, current, null, null), (finding.Status, finding.Current, finding.Advice, finding.SettingsPage));
    }

    /// <summary>Liste non lue : les droits administrateur ne sont cités que pour un refus, et s'ils manquent.</summary>
    [Theory]
    [InlineData(true, false, "activée sur C: · liste des points illisible sans droits administrateur")]
    [InlineData(true, true, "activée sur C: · liste des points illisible")]
    [InlineData(false, false, "activée sur C: · liste des points illisible")]
    [InlineData(false, true, "activée sur C: · liste des points illisible")]
    public async Task An_unread_list_of_points_speaks_of_rights_only_when_they_are_missing(bool refused, bool elevated, string current)
    {
        Exception failure = refused ? new MausAccessDeniedException("refusé") : new DataSourceUnavailableException("absent");
        var cim = new FakeCim().Throw(BackupModule.RestorePointsQuery, failure, CimScopes.SystemRestore);
        var context = TestContext.Create(registry: ProtectionOn(), cim: cim, elevated: elevated);

        var finding = (await new BackupModule().DetectAsync(context, CancellationToken.None)).Single(f => f.Id == "M19.restore-points");

        Assert.Equal((FindingStatus.Info, current, null), (finding.Status, finding.Current, finding.Advice));
    }

    [Fact]
    public async Task Disabled_protection_is_a_warning()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, SppClients, RestoreClient, Array.Empty<string>());

        var finding = await Get("M19.restore-points", registry);

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.Equal("ms-settings:about", finding.SettingsPage);
    }

    /// <summary>
    /// L'autre restauration de Windows 11 est citée que la protection soit activée ou non, sans jamais dire si elle est active. Ni l'état
    /// ni « Constaté » n'en dépendent.
    /// </summary>
    [Theory]
    [InlineData(true, FindingStatus.Ok, "activée sur C: · 1 point, du 20/09/2026")]
    [InlineData(false, FindingStatus.Warning, "désactivée sur C:")]
    public async Task The_other_windows_restore_is_described_without_guessing_its_state(bool on, FindingStatus status, string current)
    {
        var registry = on ? ProtectionOn() : new FakeRegistry().Set(RegistryHive.LocalMachine, SppClients, RestoreClient, Array.Empty<string>());

        var finding = await Get("M19.restore-points", registry, Points("20260920100000.000000-000"));

        Assert.Equal((status, current), (finding.Status, finding.Current));
        Assert.Contains("un moment des trois derniers jours", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("la clé BitLocker", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("MAUS ne lit pas si cette restauration est active.", finding.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("impossible", finding.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Lecture refusée : sans droits, le constat dit qu'il faut les droits administrateur ; avec les droits, qu'elle a échoué.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Refused_protection_state_asks_for_administrator_rights_only_without_them(bool elevated)
    {
        var context = TestContext.Create(registry: ProtectionOn().Deny(RegistryHive.LocalMachine, SppClients), elevated: elevated);

        var finding = (await new BackupModule().DetectAsync(context, CancellationToken.None)).Single(f => f.Id == "M19.restore-points");

        Assert.Equal(FindingStatus.Unknown, finding.Status);
        Assert.Equal(!elevated, finding.Explanation == Finding.AdminRequired(finding.Id, finding.Title).Explanation);
        Assert.Equal(elevated, finding.Explanation!.Contains("n'a pas pu être lu", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Documents_in_onedrive_are_not_green_and_both_retention_periods_are_given()
    {
        var registry = ProtectionOn()
            .Set(RegistryHive.CurrentUser, BackupModule.ShellFolders, "Personal", @"C:\Users\Alex\OneDrive\Documents")
            .Set(RegistryHive.CurrentUser, BackupModule.OneDriveAccounts + @"\Personal", "UserEmail", "a@exemple.fr");

        var finding = await Get("M19.personal-files", registry);

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Contains("OneDrive (Documents)", finding.Current, StringComparison.Ordinal);
        Assert.Contains("non lue", finding.Current, StringComparison.Ordinal);
        Assert.Contains("30 jours avec un compte personnel", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("93 jours avec un compte professionnel ou scolaire", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("synchronisation", finding.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_backup_is_reported_with_the_intentional_option()
    {
        var registry = ProtectionOn().Set(RegistryHive.CurrentUser, BackupModule.ShellFolders, "Personal", @"%USERPROFILE%\Documents");

        var finding = await Get("M19.personal-files", registry);

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.Contains("voulu", finding.Advice, StringComparison.Ordinal);
        Assert.Null(finding.SettingsPage);
    }

    [Fact]
    public async Task File_history_alone_is_reported_without_being_called_a_working_backup()
    {
        var config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "FileHistory", "Configuration", "Config1.xml");

        var finding = await Get("M19.personal-files", ProtectionOn(), files: new FakeFiles().AddFile(config));

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Contains("non vérifié", finding.Current, StringComparison.Ordinal);
        Assert.Contains("dernière copie", finding.Advice, StringComparison.Ordinal);
    }

    private static FakeRegistry ProgramsRefused() => ProtectionOn()
        .Deny(RegistryHive.LocalMachine, InstalledPrograms.UninstallPath)
        .Deny(RegistryHive.LocalMachine, InstalledPrograms.Wow64UninstallPath)
        .Deny(RegistryHive.CurrentUser, InstalledPrograms.UninstallPath);

    /// <summary>Seule la liste des programmes installés est refusée : « indéterminé », ni « aucune sauvegarde » ni « tout va bien ».</summary>
    [Fact]
    public async Task Refused_list_of_programs_is_undetermined()
    {
        var finding = await Get("M19.personal-files", ProgramsRefused());

        Assert.Equal(FindingStatus.Unknown, finding.Status);
        Assert.Null(finding.Current);
        Assert.Contains("la liste des programmes installés", finding.Explanation, StringComparison.Ordinal);
        Assert.True(finding.ReadInProfile);
    }

    /// <summary>Une autre sauvegarde trouvée se dit toujours, même sans la liste des programmes.</summary>
    [Fact]
    public async Task Refused_list_of_programs_does_not_hide_another_backup()
    {
        var registry = ProgramsRefused()
            .Set(RegistryHive.CurrentUser, BackupModule.ShellFolders, "Personal", @"C:\Users\Alex\OneDrive\Documents")
            .Set(RegistryHive.CurrentUser, BackupModule.OneDriveAccounts + @"\Personal", "UserEmail", "a@exemple.fr");

        var finding = await Get("M19.personal-files", registry);

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Contains("OneDrive (Documents)", finding.Current, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Veeam Agent for Microsoft Windows", "Veeam Agent")]
    [InlineData("Macrium Reflect Free Edition", "Macrium Reflect")]
    [InlineData("Acronis True Image", "Acronis True Image")]
    [InlineData("Acronis Cyber Protect Home Office", "Acronis Cyber Protect")]
    [InlineData("AOMEI Backupper Standard", "AOMEI Backupper")]
    [InlineData("EaseUS Todo Backup Free 14.1", "EaseUS Todo Backup")]
    public async Task Installed_backup_software_is_an_information_never_green(string displayName, string shown)
    {
        var finding = await Get("M19.personal-files", ProtectionOn().Set(RegistryHive.LocalMachine, InstalledPrograms.UninstallPath + @"\{logiciel}", "DisplayName", displayName));

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Equal($"logiciel de sauvegarde installé ({shown}), date de la dernière copie non lue", finding.Current);
        Assert.Contains("vérifiez la date de la dernière copie", finding.Advice, StringComparison.Ordinal);
    }

    /// <summary>Une synchronisation, un outil de partitions ou un composant du même éditeur ne sont pas une sauvegarde : la valeur constatée reste la même.</summary>
    [Theory]
    [InlineData("Google Drive")]
    [InlineData("Dropbox")]
    [InlineData("AOMEI Partition Assistant 10.12.2")]
    [InlineData("EaseUS Partition Master")]
    [InlineData("Acronis Cyber Protect Connect")]
    [InlineData("Veeam Agent for Microsoft Windows Redistributable")]
    [InlineData("Macrium Reflector")]
    public async Task Other_software_does_not_count_as_a_backup(string displayName)
    {
        var finding = await Get("M19.personal-files", ProtectionOn().Set(RegistryHive.LocalMachine, InstalledPrograms.UninstallPath + @"\{logiciel}", "DisplayName", displayName));

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.Equal("aucune sauvegarde automatique détectée", finding.Current);
    }

    private static async Task<Finding> Recovery(FakeCommands commands, bool elevated = true, bool managed = false)
    {
        var context = TestContext.Create(registry: ProtectionOn(), commands: commands, elevated: elevated, hardware: new HardwareProfile { FormFactor = FormFactor.Desktop, IsManaged = managed });
        return (await new BackupModule().DetectAsync(context, CancellationToken.None)).Single(f => f.Id == "M19.recovery-environment");
    }

    [Fact]
    public async Task Recovery_tools_turned_on_are_compliant_without_any_promise()
    {
        var finding = await Recovery(new FakeCommands().Answer("reagentc.exe /info", M01Pc.ReAgentEnabledFr));

        Assert.Equal((FindingStatus.Ok, "activé", null), (finding.Status, finding.Current, finding.Advice));
        Assert.Contains("sans garantie", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("Paramètres > Système > Récupération", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("la clé BitLocker ailleurs que sur ce PC", finding.Explanation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "reagentc /enable")]
    [InlineData(true, "service informatique")]
    public async Task Recovery_tools_turned_off_are_a_warning(bool managed, string advice)
    {
        var finding = await Recovery(new FakeCommands().Answer("reagentc.exe /info", "Windows RE status:         Disabled\r\n"), managed: managed);

        Assert.Equal((FindingStatus.Warning, Severity.Medium, "désactivé"), (finding.Status, finding.Severity, finding.Current));
        Assert.StartsWith("Si Windows ne démarre plus, il ne pourra pas ouvrir ses outils de réparation.", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains(advice, finding.Advice, StringComparison.Ordinal);
        Assert.False(finding.Fixable);
    }

    /// <summary>Réponse illisible, commande sans réponse, droits absents : « indéterminé », et la commande n'est pas lancée sans droits.</summary>
    [Fact]
    public async Task Unread_recovery_tools_are_undetermined()
    {
        Assert.Contains("n'a pas pu être lu", (await Recovery(new FakeCommands().Answer("reagentc.exe /info", "?"))).Explanation, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Unknown, (await Recovery(new FakeCommands())).Status);

        var commands = new FakeCommands();
        var limited = await Recovery(commands, elevated: false);
        Assert.Equal(Finding.AdminRequired(limited.Id, limited.Title).Explanation, limited.Explanation);
        Assert.Empty(commands.Unanswered);
    }
}
