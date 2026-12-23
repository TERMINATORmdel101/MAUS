using System.Buffers.Binary;
using System.Text;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Platform;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M12Startup;

public class StartupAppsModuleTests
{
    private const string Run = StartupAppsModule.RunPath;
    private const string RunOnce = StartupAppsModule.RunOncePath;
    private const string Approved = StartupAppsModule.ApprovedPath;
    private const string SteamExe = @"C:\Program Files (x86)\Steam\steam.exe";
    private const string DiscordExe = @"C:\Users\Bob\AppData\Local\Discord\Update.exe";

    private static readonly DateTime DisabledOn = new(2026, 9, 14, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Module_metadata_follows_the_spec()
    {
        var module = new StartupAppsModule();

        Assert.Equal("M12", module.Id);
        Assert.Equal("Applications au démarrage", module.Title);
        Assert.Equal(120, module.Order);
    }

    [Fact]
    public async Task Enabled_game_launcher_can_be_disabled_without_problem()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "Steam", $"\"{SteamExe}\" -silent");
        var files = new FakeFiles().AddFile(SteamExe).SetVersionInfo(SteamExe, "Valve Corporation", "Steam");

        var findings = await Detect(registry: registry, files: files);

        var steam = findings.Single(f => f.Id == "M12.hkcu-run-steam");
        Assert.Equal(FindingStatus.Improvable, steam.Status);
        Assert.Equal(Severity.Low, steam.Severity);
        Assert.Equal("Lanceurs de jeux", steam.Category);
        Assert.Equal("Steam (lanceur de jeux)", steam.Title);
        Assert.Equal("activé · Valve Corporation", steam.Current);
        Assert.True(steam.Enabled);
        Assert.Equal("désactivé", steam.Expected);
        Assert.True(steam.Fixable);
        Assert.Contains("mises à jour des jeux", steam.Explanation, StringComparison.Ordinal);

        // L'essentiel d'abord ; la source et la commande sont à la fin.
        Assert.True(steam.Explanation.IndexOf("Source : ", StringComparison.Ordinal) > steam.Explanation.IndexOf("vous perdez", StringComparison.Ordinal), steam.Explanation);
        Assert.StartsWith("En le désactivant, vous perdez : les mises à jour des jeux", Maus.Core.Simple.SimpleVerdict.WhyOf(steam), StringComparison.Ordinal);
        Assert.Null(steam.SettingsPage);
        Assert.Contains("1 à désactiver sans problème", findings.Single(f => f.Id == "M12.summary").Current, StringComparison.Ordinal);
        Assert.Equal("ms-settings:startupapps", findings.Single(f => f.Id == "M12.summary").SettingsPage);
        Assert.Equal(FindingStatus.Improvable, findings[0].Status);
    }

    /// <summary>« Pourquoi mon PC est lent ? » : ce qui se lance à chaque ouverture de session, et dont on peut se passer.</summary>
    [Fact]
    public async Task The_programs_started_with_Windows_are_listed_for_the_slowness_answer()
    {
        const string orphan = @"C:\Program Files\Parti\parti.exe";
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, Run, "Steam", $"\"{SteamExe}\" -silent")
            .Set(RegistryHive.CurrentUser, Run, "Discord", $"\"{DiscordExe}\" --processStart Discord.exe")
            .Set(RegistryHive.CurrentUser, $@"{Approved}\Run", "Discord", DisabledValue(0x03, DisabledOn))
            .Set(RegistryHive.CurrentUser, Run, "Parti", $"\"{orphan}\"")
            .Set(RegistryHive.CurrentUser, RunOnce, "Suite", @"C:\Suite\suite.exe")
            .Set(RegistryHive.CurrentUser, $@"{StartupAppsModule.StoreTasksPath}\Editeur.Appli_abc\Demarrage", "State", 2);
        var files = new FakeFiles().AddFile(SteamExe).SetVersionInfo(SteamExe, "Valve Corporation", "Steam").AddFile(DiscordExe);
        var module = new StartupAppsModule(new FakeStartupEnvironment());

        var programs = module.ReadPrograms(registry, files, new FakePackages());

        Assert.Equal([SteamExe, orphan], programs.Paths.OrderByDescending(p => p.Contains("Steam", StringComparison.Ordinal)));
        Assert.Equal(["Editeur.Appli"], programs.Packages);
        Assert.True(programs.Complete);

        // Une entrée dont le programme est parti ne ralentit rien ; une entrée « voulue » n'est pas reprise.
        var findings = await Detect(registry: registry, files: files);
        var steam = findings.Single(f => f.Id == "M12.hkcu-run-steam");
        Assert.Equal(FindingStatus.Improvable, findings.Single(f => f.Id == "M12.hkcu-run-parti").Status);
        Assert.Equal([steam], findings.Where(StartupAppsModule.LaunchesSomethingOptional));
        Assert.False(StartupAppsModule.LaunchesSomethingOptional(steam with { Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Improvable }));

        // Même décompte que le résumé, sauf l'entrée du programme parti, qui n'est pas à couper pour aller plus vite.
        var summary = findings.Single(f => f.Id == StartupAppsModule.SummaryId).Current!;
        Assert.Contains(", dont 2 à désactiver", summary, StringComparison.Ordinal);
        Assert.Equal(summary.Replace(", dont 2 à", ", dont 1 à", StringComparison.Ordinal), StartupAppsModule.CountLaunches(findings));
    }

    [Fact]
    public async Task Entry_disabled_in_startup_approved_is_compliant_and_shows_the_date()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, Run, "Steam", $"\"{SteamExe}\" -silent")
            .Set(RegistryHive.CurrentUser, $@"{Approved}\Run", "Steam", DisabledValue(0x03, DisabledOn));
        var files = new FakeFiles().AddFile(SteamExe).SetVersionInfo(SteamExe, "Valve Corporation");

        var findings = await Detect(registry: registry, files: files);

        var steam = findings.Single(f => f.Id == "M12.hkcu-run-steam");
        Assert.Equal(FindingStatus.Ok, steam.Status);
        Assert.StartsWith($"désactivé le {DisabledOn.ToLocalTime():dd/MM/yyyy}", steam.Current, StringComparison.Ordinal);
        Assert.False(steam.Fixable);
        Assert.False(steam.Enabled);
        Assert.StartsWith("0 lancement actif sur 1,", findings.Single(f => f.Id == "M12.summary").Current, StringComparison.Ordinal);
    }

    /// <summary>Programme lancé par une stratégie : montré, jamais corrigé ni renvoyé vers la liste de démarrage, qui ne le désactive pas.</summary>
    [Theory]
    [InlineData(RegistryHive.LocalMachine, "hklm-policy", false)]
    [InlineData(RegistryHive.CurrentUser, "hkcu-policy", false)]
    [InlineData(RegistryHive.LocalMachine, "hklm-policy", true)]
    public async Task A_program_launched_by_a_policy_is_shown_and_never_changed(RegistryHive hive, string source, bool managed)
    {
        var registry = new FakeRegistry().Set(hive, StartupAppsModule.PolicyRunPath, "1", $"\"{SteamExe}\" -silent");
        var files = new FakeFiles().AddFile(SteamExe).SetVersionInfo(SteamExe, "Valve Corporation", "Steam");
        var context = TestContext.Create(registry, files: files, hardware: new Maus.Core.Hardware.HardwareProfile { FormFactor = Maus.Core.Hardware.FormFactor.Desktop, IsManaged = managed });
        var module = new StartupAppsModule(new FakeStartupEnvironment());

        var findings = await module.DetectAsync(context, CancellationToken.None);

        var steam = findings.Single(f => f.Id == $"M12.{source}-1");
        Assert.Equal(FindingStatus.Info, steam.Status);
        Assert.Equal("Steam (lanceur de jeux)", steam.Title);
        Assert.Equal("activé · Valve Corporation", steam.Current);
        Assert.False(steam.Fixable);
        Assert.Null(steam.SettingsPage);
        Assert.Equal(hive == RegistryHive.CurrentUser, steam.ReadInProfile);
        Assert.Contains("imposés par une stratégie", steam.Explanation, StringComparison.Ordinal);
        Assert.StartsWith("Affichage seul : une stratégie de Windows lance ce programme", steam.Advice, StringComparison.Ordinal);
        Assert.Contains(managed ? "un choix de l'organisation" : "gpedit.msc", steam.Advice, StringComparison.Ordinal);
        Assert.StartsWith("1 lancement actif sur 1, dont 0 à désactiver", findings.Single(f => f.Id == "M12.summary").Current, StringComparison.Ordinal);
        Assert.Empty(module.Plan(context, findings));
    }

    [Fact]
    public async Task A_suspicious_program_launched_by_a_policy_is_still_reported()
    {
        const string program = @"C:\Users\Bob\AppData\Local\Temp\outil.exe";
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, StartupAppsModule.PolicyRunPath, "1", program);

        var entry = (await Detect(registry: registry, files: new FakeFiles().AddFile(program))).Single(f => f.Id == "M12.hklm-policy-1");

        Assert.Equal(FindingStatus.Warning, entry.Status);
        Assert.Equal("outil.exe (non répertorié)", entry.Title);
        Assert.StartsWith("Lancez une analyse complète avec Microsoft Defender", entry.Advice, StringComparison.Ordinal);
        Assert.Contains("une stratégie de Windows lance ce programme", entry.Advice, StringComparison.Ordinal);
        Assert.Null(entry.SettingsPage);
    }

    [Fact]
    public async Task Machine_and_32_bit_entries_use_their_own_approval_keys()
    {
        const string securityExe = @"C:\Windows\System32\SecurityHealthSystray.exe";
        const string realtekExe = @"C:\Program Files\Realtek\Audio\HDA\RtkAudUService64.exe";
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, Run, "SecurityHealth", @"%windir%\system32\SecurityHealthSystray.exe")
            .Set(RegistryHive.LocalMachine, StartupAppsModule.Wow64RunPath, "RtkAudUService", $"\"{realtekExe}\" -background")
            .Set(RegistryHive.LocalMachine, $@"{Approved}\Run32", "RtkAudUService", new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
        var files = new FakeFiles()
            .AddFile(securityExe).SetVersionInfo(securityExe, "Microsoft Corporation")
            .AddFile(realtekExe).SetVersionInfo(realtekExe, "Realtek Semiconductor");

        var findings = await Detect(registry: registry, files: files);

        var security = findings.Single(f => f.Id == "M12.hklm-run-securityhealth");
        Assert.Equal(FindingStatus.Ok, security.Status);
        Assert.Equal("Sécurité", security.Category);
        Assert.False(security.Fixable);
        var realtek = findings.Single(f => f.Id == "M12.hklm-run32-rtkauduservice");
        Assert.Equal(FindingStatus.Ok, realtek.Status);
        Assert.Equal("Pilotes et système", realtek.Category);
    }

    [Fact]
    public async Task Cloud_and_messaging_are_left_to_the_user()
    {
        const string oneDrive = @"C:\Users\Bob\AppData\Local\Microsoft\OneDrive\OneDrive.exe";
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, Run, "OneDrive", $"\"{oneDrive}\" /background")
            .Set(RegistryHive.CurrentUser, Run, "Discord", $"{DiscordExe} --processStart Discord.exe");
        var files = new FakeFiles()
            .AddFile(oneDrive).SetVersionInfo(oneDrive, "Microsoft Corporation")
            .AddFile(DiscordExe).SetVersionInfo(DiscordExe, "Discord Inc.");

        var findings = await Detect(registry: registry, files: files);

        var cloud = findings.Single(f => f.Id == "M12.hkcu-run-onedrive");
        Assert.Equal(FindingStatus.Info, cloud.Status);
        Assert.False(cloud.Fixable);
        Assert.Contains("risque de perdre", cloud.Explanation, StringComparison.Ordinal);
        var discord = findings.Single(f => f.Id == "M12.hkcu-run-discord");
        Assert.Equal(FindingStatus.Info, discord.Status);
        Assert.Equal("Messagerie", discord.Category);
        Assert.True(discord.Fixable);
    }

    [Fact]
    public async Task A_recognized_antivirus_is_kept_and_never_offered()
    {
        const string exe = @"C:\Program Files\McAfee.com\Agent\mcagent.exe";
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, Run, "mcui_exe", $"\"{exe}\" /runkey");
        var files = new FakeFiles().AddFile(exe).SetVersionInfo(exe, "McAfee, LLC");

        var entry = (await Detect(registry: registry, files: files)).Single(f => f.Id == "M12.hklm-run-mcui-exe");

        Assert.Equal(FindingStatus.Ok, entry.Status);
        Assert.Equal("McAfee (sécurité)", entry.Title);
        Assert.False(entry.Fixable);
    }

    [Fact]
    public async Task An_anti_cheat_depends_on_use_and_is_never_called_a_disabled_protection()
    {
        const string exe = @"C:\Program Files\Riot Vanguard\vgtray.exe";
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, Run, "Riot Vanguard", $"\"{exe}\"");
        var files = new FakeFiles().AddFile(exe).SetVersionInfo(exe, "Riot Games, Inc.");

        var enabled = (await Detect(registry: registry, files: files)).Single(f => f.Id == "M12.hklm-run-riot-vanguard");
        registry.Set(RegistryHive.LocalMachine, $@"{Approved}\Run", "Riot Vanguard", DisabledValue(0x03, DisabledOn));
        var disabled = (await Detect(registry: registry, files: files)).Single(f => f.Id == "M12.hklm-run-riot-vanguard");

        Assert.Equal(FindingStatus.Info, enabled.Status);
        Assert.Equal("selon votre usage", enabled.Expected);
        Assert.Equal(FindingStatus.Ok, disabled.Status);
        Assert.Null(disabled.Advice);
    }

    [Fact]
    public async Task A_remote_control_tool_is_explained_without_being_preselected()
    {
        const string exe = @"C:\Program Files (x86)\AnyDesk\AnyDesk.exe";
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, Run, "AnyDesk", $"\"{exe}\" --control");
        var files = new FakeFiles().AddFile(exe).SetVersionInfo(exe, "AnyDesk Software GmbH");
        var context = TestContext.Create(registry: registry, files: files, elevated: false);
        var module = new StartupAppsModule(new FakeStartupEnvironment());

        var findings = await module.DetectAsync(context, CancellationToken.None);
        var entry = findings.Single(f => f.Id == "M12.hklm-run-anydesk");

        Assert.Equal(FindingStatus.Info, entry.Status);
        Assert.Equal("AnyDesk (prise en main à distance)", entry.Title);
        Assert.Equal("Prise en main à distance", entry.Category);
        Assert.Equal("activé · AnyDesk Software GmbH", entry.Current);
        Assert.Contains("C'est normal si vous l'avez installé", entry.Advice, StringComparison.Ordinal);
        Assert.False(module.Plan(context, findings).Single(c => c.Id == entry.Id).Recommended);
    }

    [Fact]
    public async Task Unknown_entry_is_neutral_and_shows_the_publisher()
    {
        const string exe = @"C:\Program Files\Contoso\agent.exe";
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "ContosoAgent", $"\"{exe}\"");
        var files = new FakeFiles().AddFile(exe).SetVersionInfo(exe, "Contoso Ltd", "Contoso Agent");

        var findings = await Detect(registry: registry, files: files);

        var entry = findings.Single(f => f.Id == "M12.hkcu-run-contosoagent");
        Assert.Equal(FindingStatus.Info, entry.Status);
        Assert.Equal("Contoso Agent (non répertorié)", entry.Title);
        Assert.Equal("Inconnu", entry.Category);
        Assert.Equal("activé · Contoso Ltd", entry.Current);
        Assert.Contains("ne figure pas dans le catalogue", entry.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Entry_pointing_to_a_deleted_program_is_improvable()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "OldTool", @"""C:\Program Files\OldTool\old.exe"" /tray");

        var findings = await Detect(registry: registry, files: new FakeFiles().AddFile(@"C:\Windows\explorer.exe"));

        var entry = findings.Single(f => f.Id == "M12.hkcu-run-oldtool");
        Assert.Equal(FindingStatus.Improvable, entry.Status);
        Assert.Contains("n'existe plus", entry.Explanation, StringComparison.Ordinal);
        Assert.StartsWith("Le programme visé n'existe plus", Maus.Core.Simple.SimpleVerdict.WhyOf(entry), StringComparison.Ordinal);
        Assert.Equal("activé · programme introuvable", entry.Current);
        Assert.Equal("ms-settings:startupapps", entry.SettingsPage);
        Assert.DoesNotContain("ne figure pas dans le catalogue", entry.Explanation, StringComparison.Ordinal);
    }

    /// <summary>L'extension dit où finit le chemin : un tiret dans un nom de dossier, ou un commutateur après elle, n'y change rien.</summary>
    [Theory]
    [InlineData(@"C:\Program Files\Outil - Pro\outil.exe /tray")]
    [InlineData(@"C:\Program Files\Outil\outil.exe --ouvre autre.exe")]
    public async Task An_unquoted_path_that_ends_with_its_extension_is_surely_gone(string command)
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "Outil", command);

        var entry = (await Detect(registry: registry, files: new FakeFiles().AddFile(@"C:\Windows\explorer.exe"))).Single(f => f.Id == "M12.hkcu-run-outil");

        Assert.Equal("activé · programme introuvable", entry.Current);
    }

    [Fact]
    public async Task A_known_entry_whose_program_is_gone_does_not_say_what_would_be_lost()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "Steam", $"\"{SteamExe}\" -silent");

        var steam = (await Detect(registry: registry, files: new FakeFiles().AddFile(@"C:\Windows\explorer.exe"))).Single(f => f.Id == "M12.hkcu-run-steam");

        Assert.Equal("Steam (lanceur de jeux)", steam.Title);
        Assert.Equal(FindingStatus.Improvable, steam.Status);
        Assert.Contains("n'existe plus", steam.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("vous perdez", steam.Explanation, StringComparison.Ordinal);
    }

    /// <summary>
    /// Commande sans guillemets ni extension : rien ne dit où finit le chemin, donc rien ne prouve que le programme manque, même quand un
    /// argument finit par une extension de programme.
    /// </summary>
    [Theory]
    [InlineData("Outil", @"C:\Program Files\Outil\lance /tray", "Outil (non répertorié)")]
    [InlineData("Steam", @"C:\Program Files (x86)\Steam\steam -silent", "Steam (lanceur de jeux)")]
    [InlineData("Outil", @"C:\Program Files\Outil\lance --ouvre outil.exe", "Outil (non répertorié)")]
    [InlineData("Outil", @"C:\Program Files\Outil\lance /ouvre outil.exe", "Outil (non répertorié)")]
    public async Task A_program_whose_absence_is_not_sure_is_left_to_the_user_and_the_marks_hold(string name, string command, string title)
    {
        var context = TestContext.Create(
            registry: new FakeRegistry().Set(RegistryHive.CurrentUser, Run, name, command),
            files: new FakeFiles().AddFile(@"C:\Windows\explorer.exe"),
            elevated: false);
        var module = new StartupAppsModule(new FakeStartupEnvironment());

        var findings = await module.DetectAsync(context, CancellationToken.None);
        var entry = findings.Single(f => f.Id.StartsWith("M12.hkcu-run-", StringComparison.Ordinal));

        Assert.Equal(title, entry.Title);
        Assert.Equal(FindingStatus.Info, entry.Status);
        Assert.Equal("à vous de décider", entry.Expected);
        Assert.Equal("activé · programme non vérifié", entry.Current);
        Assert.Contains("pas sûr d'avoir bien lu son chemin", entry.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("n'existe plus", entry.Explanation, StringComparison.Ordinal);
        Assert.False(Assert.Single(module.Plan(context, findings)).Recommended);

        // Une marque « voulu » posée sur l'ancien texte vaut toujours, mais pas pour un programme que MAUS a lu.
        var marked = Maus.Core.Preferences.UserPreferences.Default.Acknowledge(
            entry with { Current = "activé · programme introuvable", FormerCurrent = null }, DateTimeOffset.UnixEpoch);
        Assert.NotNull(marked.AcknowledgementFor(entry));
        Assert.Null(marked.AcknowledgementFor(entry with { Current = "activé · éditeur inconnu", FormerCurrent = null }));
    }

    [Theory]
    [InlineData(@"C:\Users\Bob\AppData\Local\Temp\x1.exe", "dossier temporaire")]
    [InlineData(@"wscript.exe //B C:\Users\Bob\AppData\Roaming\run.vbs", "hôte de scripts")]
    [InlineData(@"powershell.exe -WindowStyle Hidden -File C:\Users\Bob\a.ps1", "PowerShell")]
    [InlineData("wscript /x exemple.com", "hôte de scripts")]
    [InlineData(@"powershell -w hidden -File C:\Outil\outil.cmd", "PowerShell")]
    [InlineData(@"C:\Users\Bob\AppData\Roaming\qzxkwvbtrp.exe", "nom aléatoire")]
    public async Task Suspicious_entries_are_warnings(string command, string reason)
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "Updater", command);

        var findings = await Detect(registry: registry);

        var entry = findings.Single(f => f.Id == "M12.hkcu-run-updater");
        Assert.Equal(FindingStatus.Warning, entry.Status);
        Assert.Equal(Severity.Medium, entry.Severity);
        Assert.Equal("Suspect", entry.Category);
        Assert.Contains(reason, entry.Explanation, StringComparison.Ordinal);

        // « À faire vous-même » dit le motif, pas la source de l'entrée.
        var why = Maus.Core.Simple.SimpleVerdict.WhyOf(entry);
        Assert.StartsWith("Signal d'alerte : ", why, StringComparison.Ordinal);
        Assert.Contains(reason, why, StringComparison.Ordinal);
        Assert.Contains("Module 1", entry.Advice, StringComparison.Ordinal);
        Assert.Equal("ms-settings:startupapps", entry.SettingsPage);
        Assert.False(entry.Fixable);
        Assert.Same(entry, findings[0]);
        Assert.Contains("1 suspect", findings.Single(f => f.Id == "M12.summary").Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Suspicious_entry_already_disabled_is_only_information()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, Run, "Updater", @"C:\Users\Bob\AppData\Local\Temp\x1.exe")
            .Set(RegistryHive.CurrentUser, $@"{Approved}\Run", "Updater", DisabledValue(0x03, DisabledOn));

        var findings = await Detect(registry: registry);

        Assert.Equal(FindingStatus.Info, findings.Single(f => f.Id == "M12.hkcu-run-updater").Status);
    }

    [Fact]
    public async Task Run_once_entries_are_display_only()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, RunOnce, "Setup", @"C:\Windows\System32\cleanup.exe /quiet");

        var findings = await Detect(registry: registry);

        var entry = findings.Single(f => f.Id == "M12.hklm-runonce-setup");
        Assert.Equal(FindingStatus.Info, entry.Status);
        Assert.StartsWith("exécution unique", entry.Current, StringComparison.Ordinal);
        Assert.False(entry.Fixable);
    }

    [Fact]
    public async Task Run_once_entries_of_32_bit_programs_get_the_same_treatment()
    {
        const string command = @"C:\Windows\SysWOW64\cleanup.exe /quiet";
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, RunOnce, "Setup", command)
            .Set(RegistryHive.LocalMachine, StartupAppsModule.Wow64RunOncePath, "Setup", command);
        var context = TestContext.Create(registry: registry, files: new FakeFiles(), elevated: false);
        var module = new StartupAppsModule(new FakeStartupEnvironment());

        var findings = await module.DetectAsync(context, CancellationToken.None);

        var native = findings.Single(f => f.Id == "M12.hklm-runonce-setup");
        var entry = findings.Single(f => f.Id == "M12.hklm-runonce32-setup");
        Assert.Equal((native.Title, native.Status, native.Current, native.Advice, native.Fixable), (entry.Title, entry.Status, entry.Current, entry.Advice, entry.Fixable));
        Assert.Contains(@"programmes 32 bits lancés une seule fois, pour tout le PC (WOW6432Node\RunOnce)", entry.Explanation, StringComparison.Ordinal);
        Assert.Empty(module.Plan(context, findings));
        Assert.StartsWith("0 lancement actif sur 2,", findings.Single(f => f.Id == "M12.summary").Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Startup_folder_shortcuts_are_resolved_and_use_the_folder_approval()
    {
        var shortcut = FakeStartupEnvironment.UserFolder + @"\Discord.lnk";
        var environment = new FakeStartupEnvironment { CommonStartupFolder = null };
        environment.Shortcuts[shortcut] = DiscordExe;
        var files = new FakeFiles()
            .AddFile(shortcut)
            .AddFile(FakeStartupEnvironment.UserFolder + @"\desktop.ini")
            .AddFile(DiscordExe).SetVersionInfo(DiscordExe, "Discord Inc.");
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, $@"{Approved}\StartupFolder", "Discord.lnk", DisabledValue(0x03, DisabledOn));

        var findings = await Detect(registry: registry, files: files, environment: environment);

        var entry = findings.Single(f => f.Id == "M12.user-folder-discord-lnk");
        Assert.Equal(FindingStatus.Ok, entry.Status);
        Assert.Equal("Messagerie", entry.Category);
        Assert.Contains(DiscordExe, entry.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(findings, f => f.Id.Contains("desktop", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Windows_store_apps_show_the_name_that_windows_shows()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, $@"{StartupAppsModule.StoreTasksPath}\Microsoft.YourPhone_8wekyb3d8bbwe\YourPhone.Start", "State", 2)
            .Set(RegistryHive.CurrentUser, $@"{StartupAppsModule.StoreTasksPath}\MicrosoftWindows.CrossDevice_cw5n1h2txyewy\CrossDevice.Start", "State", 2);

        var entries = (await Detect(registry: registry)).Where(f => f.Id.StartsWith("M12.store-", StringComparison.Ordinal)).ToList();

        Assert.Equal(["Appareils mobiles (application de Windows)", "Mobile connecté (application de Windows)"], entries.Select(e => e.Title).Order(StringComparer.Ordinal));
        Assert.All(entries, e => Assert.Equal(FindingStatus.Info, e.Status));
        Assert.Contains(entries, e => e.Id == "M12.store-microsoft-yourphone-yourphone-start");
    }

    [Fact]
    public async Task Store_startup_tasks_are_matched_by_package()
    {
        const string family = "SpotifyAB.SpotifyMusic_zpdnekdrzrea0";
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, $@"{StartupAppsModule.StoreTasksPath}\{family}\Spotify", "State", 2)
            .Set(RegistryHive.CurrentUser, $@"{StartupAppsModule.StoreTasksPath}\Microsoft.WindowsTerminal_8wekyb3d8bbwe\StartTerminalOnLoginTask", "State", 1);
        var packages = new FakePackages();
        packages.Packages.Add(new InstalledPackage("SpotifyAB.SpotifyMusic", family, "1.2.3.0", "CN=5E8FC25E-3D06-4CF3-9D34-8C9D7C5A1C3B"));

        var findings = await Detect(registry: registry, packages: packages);

        var spotify = findings.Single(f => f.Id.StartsWith("M12.store-spotifyab", StringComparison.Ordinal));
        Assert.Equal(FindingStatus.Improvable, spotify.Status);
        Assert.Equal("activé · application du Store", spotify.Current);
        Assert.False(spotify.Fixable);
        Assert.EndsWith("Réglage : Paramètres > Applications > Démarrage.", spotify.Advice, StringComparison.Ordinal);
        Assert.Equal("ms-settings:startupapps", spotify.SettingsPage);
        var terminal = findings.Single(f => f.Id.StartsWith("M12.store-microsoft-windowsterminal", StringComparison.Ordinal));
        Assert.Equal(FindingStatus.Ok, terminal.Status);
        Assert.Null(terminal.SettingsPage);
    }

    [Fact]
    public async Task An_unreadable_app_inventory_keeps_everything_else()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, Run, "Steam", $"\"{SteamExe}\" -silent")
            .Set(RegistryHive.CurrentUser, $@"{StartupAppsModule.StoreTasksPath}\SpotifyAB.SpotifyMusic_zpdnekdrzrea0\Spotify", "State", 2);

        var findings = await Detect(registry: registry, packages: new ThrowingPackages(new DataSourceUnavailableException("illisible")));

        Assert.Contains(findings, f => f.Id == "M12.summary");
        Assert.Contains(findings, f => f.Id == "M12.boot-time");
        Assert.Contains(findings, f => f.Id == "M12.logon-tasks");
        Assert.Contains(findings, f => f.Id == "M12.third-party-services");
        Assert.Contains(findings, f => f.Id == "M12.hkcu-run-steam");

        // L'application du Store reste reconnue grâce au nom de paquet lu dans le registre.
        Assert.StartsWith("Spotify", findings.Single(f => f.Id.StartsWith("M12.store-spotifyab", StringComparison.Ordinal)).Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Access_denied_source_is_reported_as_unknown_not_as_a_problem()
    {
        var registry = new FakeRegistry().Deny(RegistryHive.LocalMachine, Run);

        var findings = await Detect(registry: registry);

        var source = findings.Single(f => f.Id == "M12.source-hklm-run");
        Assert.Equal(FindingStatus.Unknown, source.Status);
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning);
    }

    /// <summary>Seul un refus de Windows parle des droits : une erreur de lecture du dossier est dite telle quelle.</summary>
    [Theory]
    [InlineData("M12.source-user-folder", FakeStartupEnvironment.UserFolder)]
    [InlineData("M12.source-common-folder", FakeStartupEnvironment.CommonFolder)]
    public async Task A_startup_folder_read_error_is_not_called_a_refusal(string id, string folder)
    {
        var failed = (await Detect(files: new FakeFiles().FailFolder(folder, new IOException("erreur du disque")), elevated: true)).Single(f => f.Id == id);
        Assert.Equal(FindingStatus.Unknown, failed.Status);
        Assert.Equal("Lecture impossible : erreur du disque", failed.Explanation);
        Assert.False(failed.AsksForRights);

        var refused = (await Detect(files: new FakeFiles().FailFolder(folder, new MausAccessDeniedException("refusé")))).Single(f => f.Id == id);
        Assert.Equal(FindingStatus.Unknown, refused.Status);
        Assert.True(refused.AsksForRights);
    }

    [Fact]
    public async Task Boot_time_comes_from_event_100_with_slow_apps_from_event_101()
    {
        var logs = new FakeEventLogs()
            .Add(StartupAppsModule.PerformanceLog, "Microsoft-Windows-Diagnostics-Performance", 100, new DateTime(2026, 9, 20, 8, 0, 0),
                new Dictionary<string, string> { ["BootTime"] = "45300", ["MainPathBootTime"] = "20100" })
            .Add(StartupAppsModule.PerformanceLog, "Microsoft-Windows-Diagnostics-Performance", 100, new DateTime(2026, 9, 1, 8, 0, 0),
                new Dictionary<string, string> { ["BootTime"] = "90000" })
            .Add(StartupAppsModule.PerformanceLog, "Microsoft-Windows-Diagnostics-Performance", 101, new DateTime(2026, 9, 20, 8, 0, 0),
                new Dictionary<string, string> { ["Name"] = "steam.exe", ["FriendlyName"] = "Steam", ["DegradationTime"] = "3200" })
            .Add(StartupAppsModule.PerformanceLog, "Microsoft-Windows-Diagnostics-Performance", 102, new DateTime(2026, 9, 20, 8, 0, 0),
                new Dictionary<string, string> { ["Name"] = "xyz.sys", ["FriendlyName"] = "Pilote XYZ", ["DegradationTime"] = "1500" })
            .Add(StartupAppsModule.PerformanceLog, "Microsoft-Windows-Diagnostics-Performance", 108, new DateTime(2026, 9, 20, 8, 0, 0),
                new Dictionary<string, string> { ["DegradationTime"] = "900" });

        var findings = await Detect(eventLogs: logs);

        var boot = findings.Single(f => f.Id == "M12.boot-time");
        Assert.Equal(FindingStatus.Info, boot.Status);
        Assert.Equal("45,3 s, le 20/09/2026", boot.Current);
        Assert.Contains("20,1 s avant l'affichage du bureau", boot.Explanation, StringComparison.Ordinal);
        Assert.Contains("programme Steam (+3,2 s), pilote Pilote XYZ (+1,5 s), stratégies de l'utilisateur (+0,9 s)", boot.Explanation, StringComparison.Ordinal);
        Assert.Contains("Derniers démarrages : 45,3 s le 20/09/2026, 90,0 s le 01/09/2026", boot.Explanation, StringComparison.Ordinal);

        // Le carnet de santé reçoit chaque démarrage avec sa date, sans dépendre de la langue.
        var dated = Maus.Core.Follow.HealthLog.FromAudit([new ModuleResult("M12", "M12", findings, TimeSpan.Zero)], [], DateTimeOffset.Now, weekly: false, elevated: true)!.Boots!;
        Assert.Equal([90d, 45.3], dated.Select(b => b.Seconds));
        Assert.Equal(new DateOnly(2026, 9, 20), DateOnly.FromDateTime(dated[1].At.LocalDateTime));
    }

    [Fact]
    public async Task Boot_time_is_unknown_when_the_log_is_protected_or_empty()
    {
        var denied = await Detect(eventLogs: new FakeEventLogs().Deny(StartupAppsModule.PerformanceLog));
        var empty = await Detect();

        Assert.Equal(FindingStatus.Unknown, denied.Single(f => f.Id == "M12.boot-time").Status);
        Assert.Contains("administrateur", denied.Single(f => f.Id == "M12.boot-time").Explanation, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Unknown, empty.Single(f => f.Id == "M12.boot-time").Status);
    }

    [Fact]
    public async Task Third_party_logon_tasks_are_listed()
    {
        var cim = new FakeCim().Answer(StartupAppsModule.TasksQuery, StartupAppsModule.TaskSchedulerScope,
            TaskRow(@"\", "MSIAfterburner", 3, [LogonTrigger()], @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe", "/s"),
            TaskRow(@"\Microsoft\Windows\Shell\", "CreateObjectTask", 3, [LogonTrigger()], "explorer.exe"),
            TaskRow(@"\", "DisabledTool", 1, [LogonTrigger()], @"C:\Tools\tool.exe"),
            TaskRow(@"\", "SessionUnlock", 3, [SessionTrigger()], @"C:\Tools\unlock.exe"),
            TaskRow(@"\Vendor\", "DisabledTrigger", 3, [LogonTrigger(enabled: false)], @"C:\Tools\off.exe"));

        var findings = await Detect(cim: cim);

        var tasks = findings.Single(f => f.Id == "M12.logon-tasks");
        Assert.Equal(FindingStatus.Info, tasks.Status);
        Assert.Equal("1 tâche", tasks.Current);
        Assert.StartsWith("Tâches trouvées : ", tasks.Explanation, StringComparison.Ordinal);
        Assert.StartsWith("Certains programmes se lancent par le Planificateur", Maus.Core.Simple.SimpleVerdict.WhyOf(tasks), StringComparison.Ordinal);
        Assert.Contains(@"MSIAfterburner (C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe /s)", tasks.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateObjectTask", tasks.Explanation, StringComparison.Ordinal);
        Assert.True(tasks.Fixable);

        // Le résumé de l'audit garde le nom, jamais la commande.
        Assert.Equal(new FollowedItem("MSIAfterburner"), Assert.Single(tasks.Followed!));
    }

    [Fact]
    public async Task No_logon_task_is_compliant_and_unavailable_scheduler_is_unknown()
    {
        var windowsOnly = Tasks(TaskRow(@"\Microsoft\Windows\Exemple\", "Interne", 3, [LogonTrigger()], @"C:\Windows\System32\interne.exe"));
        var none = await Detect(cim: windowsOnly, elevated: true);
        var partial = (await Detect(cim: windowsOnly)).Single(f => f.Id == "M12.logon-tasks");
        var empty = (await Detect(elevated: true)).Single(f => f.Id == "M12.logon-tasks");
        var denied = await Detect(cim: new FakeCim().Throw(StartupAppsModule.TasksQuery, new MausAccessDeniedException("refusé"), StartupAppsModule.TaskSchedulerScope));
        var missing = await Detect(cim: new FakeCim().Throw(StartupAppsModule.TasksQuery, new DataSourceUnavailableException("absent"), StartupAppsModule.TaskSchedulerScope));

        Assert.Equal((FindingStatus.Ok, "aucune tâche tierce"), (none.Single(f => f.Id == "M12.logon-tasks").Status, none.Single(f => f.Id == "M12.logon-tasks").Current));

        // Sans droits, une tâche d'un autre compte peut manquer. Une liste vide n'a pas été lue : elle ne se compare pas à l'audit d'avant.
        Assert.Equal((FindingStatus.Info, "aucune tâche tierce parmi celles lues"), (partial.Status, partial.Current));
        Assert.Equal((FindingStatus.Unknown, null), (empty.Status, empty.Current));
        Assert.Null(empty.Followed);
        Assert.Equal(FindingStatus.Unknown, denied.Single(f => f.Id == "M12.logon-tasks").Status);
        Assert.Equal(FindingStatus.Unknown, missing.Single(f => f.Id == "M12.logon-tasks").Status);
        Assert.Empty(none.Single(f => f.Id == "M12.logon-tasks").Followed!);
        Assert.Null(denied.Single(f => f.Id == "M12.logon-tasks").Followed);
        Assert.Null(missing.Single(f => f.Id == "M12.logon-tasks").Followed);
    }

    [Fact]
    public async Task A_task_out_of_the_ordinary_is_a_warning_whatever_its_trigger()
    {
        var cim = Tasks(
            TaskRow(@"\Vendeur\", "Maj", 3, [TimeTrigger()], @"C:\Users\Bob\AppData\Local\Temp\maj.exe", "/quiet"),
            TaskRow(@"\", "Copie-S-1-5-21-1111-2222-1001", 3, [], "wscript", "copie.vbs"),
            TaskRow(@"\", "Sauvegarde", 3, [TimeTrigger()], "powershell.exe", @"-File C:\Scripts\backup.ps1"),
            TaskRow(@"\", "Coupee", 1, [TimeTrigger()], @"C:\Users\Bob\AppData\Local\Temp\autre.exe"),
            TaskRow(@"\Microsoft\Windows\Exemple\", "Interne", 3, [TimeTrigger()], @"C:\Windows\Temp\interne.exe"));

        var findings = await Detect(cim: cim);

        var tasks = findings.Single(f => f.Id == StartupAppsModule.SuspiciousTasksId);
        Assert.Equal(FindingStatus.Warning, tasks.Status);
        Assert.Equal(Severity.Medium, tasks.Severity);
        Assert.False(tasks.Fixable);
        Assert.Equal(@"2 tâches à vérifier : Copie-… (wscript) ; Vendeur\Maj (maj.exe)", tasks.Current);
        Assert.Contains(@"Vendeur\Maj (C:\Users\Bob\AppData\Local\Temp\maj.exe /quiet) : le programme est lancé depuis un dossier temporaire", tasks.Explanation, StringComparison.Ordinal);
        Assert.True(tasks.ExplanationHasPcData);

        // Ce qui a été trouvé d'abord, sans l'identifiant de compte ; l'accueil simple garde l'explication générale.
        Assert.StartsWith("À vérifier : Copie-… (", tasks.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("S-1-5-21", tasks.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("À vérifier", Maus.Core.Simple.SimpleVerdict.WhyOf(tasks), StringComparison.Ordinal);

        // La liste suivie des tâches d'ouverture de session ne change pas.
        var logon = findings.Single(f => f.Id == "M12.logon-tasks");
        Assert.Equal("aucune tâche tierce parmi celles lues", logon.Current);
        Assert.Empty(logon.Followed!);
        Assert.Null(tasks.Followed);
    }

    [Fact]
    public async Task Ordinary_tasks_are_compliant_only_when_the_whole_list_was_read()
    {
        var cim = Tasks(TaskRow(@"\", "Sauvegarde", 3, [TimeTrigger()], @"C:\Program Files\Vendeur\copie.exe", @"--journal C:\Temp\copie.log"));

        var full = (await Detect(cim: cim, elevated: true)).Single(f => f.Id == StartupAppsModule.SuspiciousTasksId);
        var partial = (await Detect(cim: cim)).Single(f => f.Id == StartupAppsModule.SuspiciousTasksId);
        var empty = (await Detect(elevated: true)).Single(f => f.Id == StartupAppsModule.SuspiciousTasksId);
        var denied = (await Detect(cim: new FakeCim().Throw(StartupAppsModule.TasksQuery, new MausAccessDeniedException("refusé"), StartupAppsModule.TaskSchedulerScope))).Single(f => f.Id == StartupAppsModule.SuspiciousTasksId);

        Assert.Equal(FindingStatus.Ok, full.Status);
        Assert.Equal("aucune tâche à vérifier (1 lue)", full.Current);
        Assert.Equal(FindingStatus.Info, partial.Status);
        Assert.Equal(FindingStatus.Unknown, empty.Status);
        Assert.Equal(FindingStatus.Unknown, denied.Status);

        // Seulement des tâches de Windows : la liste a bien été lue.
        var windowsOnly = Tasks(TaskRow(@"\Microsoft\Windows\Exemple\", "Interne", 3, [TimeTrigger()], @"C:\Windows\System32\interne.exe"));
        var own = (await Detect(cim: windowsOnly, elevated: true)).Single(f => f.Id == StartupAppsModule.SuspiciousTasksId);
        Assert.Equal((FindingStatus.Ok, "aucune tâche activée en dehors de celles de Windows"), (own.Status, own.Current));

        // Sans droits, une tâche d'un autre compte peut manquer : seul ce qui a été lu est dit.
        var ownPartial = (await Detect(cim: windowsOnly)).Single(f => f.Id == StartupAppsModule.SuspiciousTasksId);
        Assert.Equal((FindingStatus.Info, "aucune tâche lue en dehors de celles de Windows"), (ownPartial.Status, ownPartial.Current));
    }

    [Theory]
    [InlineData(@"C:\Outils\app.exe", @"--journal C:\Temp\app.log", false)]
    [InlineData("cmd.exe", @"/c del C:\Windows\Temp\*.exe", false)]
    [InlineData("cmd.exe", @"/c C:\Windows\Temp\copie.cmd /auto", true)]
    [InlineData(@"C:\Outils\app.exe", "\"C:\\Temp\\outil.exe\"", true)]
    [InlineData("powershell.exe", "-File \"C:\\Temp\\ma copie.ps1\"", true)]
    [InlineData("cmd.exe", "/c \"C:\\Temp\\Outil neuf\\copie.cmd\"", true)]
    [InlineData("powershell.exe", "-Command \"& 'C:\\Temp\\ma copie.ps1'\"", true)]
    [InlineData(@"C:\Outils\app.exe", "--journal \"C:\\Temp\\mon outil.log\" \"C:\\Outils\\mon outil.exe\"", false)]
    [InlineData(@"C:\Outils\app.exe", "\"C:\\Outils\\a\" --journal C:\\Temp\\app.log \"C:\\Outils\\mon outil.exe\"", false)]
    [InlineData(@"C:\Windows\Temp\app.exe", "", true)]
    public void A_temporary_folder_in_task_arguments_counts_only_for_a_program(string executable, string arguments, bool suspicious) =>
        Assert.Equal(suspicious, StartupParsers.TaskSuspicionReason(executable, arguments, "Contoso") is not null);

    [Fact]
    public async Task A_random_name_without_a_readable_file_does_not_make_a_task_suspicious()
    {
        const string exe = @"C:\Users\Bob\AppData\Roaming\qzxkwvbtrp.exe";
        var cim = Tasks(TaskRow(@"\", "Outil", 3, [TimeTrigger()], exe));

        var unread = (await Detect(cim: cim)).Single(f => f.Id == StartupAppsModule.SuspiciousTasksId);
        var present = (await Detect(cim: cim, files: new FakeFiles().AddFile(exe))).Single(f => f.Id == StartupAppsModule.SuspiciousTasksId);
        var published = (await Detect(cim: cim, files: new FakeFiles().AddFile(exe).SetVersionInfo(exe, "Contoso"))).Single(f => f.Id == StartupAppsModule.SuspiciousTasksId);

        Assert.Equal(FindingStatus.Info, unread.Status);
        Assert.Equal(FindingStatus.Warning, present.Status);
        Assert.Equal(FindingStatus.Info, published.Status);
    }

    [Fact]
    public async Task Only_non_microsoft_auto_services_are_counted()
    {
        const string vendorExe = @"C:\Program Files\Vendor\svc.exe";
        const string unsignedExe = @"C:\Program Files\Other\agent.exe";
        const string microsoftExe = @"C:\Program Files\Microsoft Office\ClickToRun.exe";
        var cim = new FakeCim().Answer(StartupAppsModule.ServicesQuery,
            Row(("Name", "Netman"), ("DisplayName", "Connexions réseau"), ("PathName", @"C:\WINDOWS\System32\svchost.exe -k LocalSystemNetworkRestricted -p")),
            Row(("Name", "VendorSvc"), ("DisplayName", "Vendor Service"), ("PathName", $"\"{vendorExe}\" -service")),
            Row(("Name", "OtherSvc"), ("DisplayName", "Other Agent"), ("PathName", unsignedExe)),
            Row(("Name", "ClickToRunSvc"), ("DisplayName", "Microsoft Office Click-to-Run"), ("PathName", $"\"{microsoftExe}\" /service")),
            Row(("Name", "Empty"), ("PathName", null)));
        var files = new FakeFiles()
            .SetVersionInfo(vendorExe, "Vendor Inc.")
            .SetVersionInfo(microsoftExe, "Microsoft Corporation");

        var findings = await Detect(cim: cim, files: files);

        var services = findings.Single(f => f.Id == "M12.third-party-services");
        Assert.Equal(FindingStatus.Info, services.Status);
        Assert.Equal("2 services tiers en démarrage automatique", services.Current);
        Assert.Contains("Vendor Service (Vendor Inc.)", services.Explanation, StringComparison.Ordinal);
        Assert.Contains("Other Agent", services.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("Click-to-Run", services.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("distance", services.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_remote_control_service_is_named_even_in_a_long_list()
    {
        const string remote = @"C:\Program Files\TeamViewer\TeamViewer_Service.exe";
        var vendors = Enumerable.Range(1, 14)
            .Select(i => Row(("Name", $"Agent{i}"), ("DisplayName", $"Agent {i}"), ("PathName", $@"C:\Program Files\Vendor\agent{i}.exe")));
        var cim = new FakeCim().Answer(StartupAppsModule.ServicesQuery,
            [.. vendors, Row(("Name", "TeamViewer"), ("DisplayName", "TeamViewer"), ("PathName", $"\"{remote}\""))]);

        var services = (await Detect(cim: cim, files: new FakeFiles().SetVersionInfo(remote, "TeamViewer Germany GmbH"))).Single(f => f.Id == "M12.third-party-services");

        Assert.Equal(FindingStatus.Info, services.Status);
        Assert.Equal("15 services tiers en démarrage automatique", services.Current);
        Assert.Contains("Prise en main à distance : TeamViewer. Permet à quelqu'un", services.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Services_query_denied_is_unknown()
    {
        var cim = new FakeCim().Throw(StartupAppsModule.ServicesQuery, new MausAccessDeniedException("refusé"));

        var findings = await Detect(cim: cim);

        Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M12.third-party-services").Status);
    }

    /// <summary>Windows a toujours des services automatiques : une liste vide n'est pas « 0 service tiers ».</summary>
    [Fact]
    public async Task An_empty_list_of_services_is_unknown()
    {
        var silent = (await Detect()).Single(f => f.Id == "M12.third-party-services");
        var windowsOnly = (await Detect(cim: new FakeCim().Answer(StartupAppsModule.ServicesQuery,
            Row(("Name", "Dhcp"), ("DisplayName", "Client DHCP"), ("PathName", @"C:\WINDOWS\System32\svchost.exe -k LocalServiceNetworkRestricted -p"))))).Single(f => f.Id == "M12.third-party-services");

        Assert.Equal((FindingStatus.Unknown, null), (silent.Status, silent.Current));
        Assert.Equal((FindingStatus.Info, "0 service tiers en démarrage automatique"), (windowsOnly.Status, windowsOnly.Current));
    }

    [Fact]
    public async Task Empty_pc_gives_a_summary_and_no_deviation()
    {
        var findings = await Detect();

        Assert.Equal("0 lancement actif sur 0, dont 0 à désactiver sans problème", findings.Single(f => f.Id == "M12.summary").Current);
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable);
        Assert.Equal(findings.Count, findings.Select(f => f.Id).Distinct().Count());
    }

    [Fact]
    public async Task Duplicate_names_get_unique_ids()
    {
        const string exe = @"C:\Program Files\Contoso\agent.exe";
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, Run, "Agent", exe)
            .Set(RegistryHive.CurrentUser, Run, "Agent!", exe);
        var files = new FakeFiles().AddFile(exe).SetVersionInfo(exe, "Contoso Ltd");

        var findings = await Detect(registry: registry, files: files);

        Assert.Contains(findings, f => f.Id == "M12.hkcu-run-agent");
        Assert.Contains(findings, f => f.Id == "M12.hkcu-run-agent-2");
    }

    // --- Analyseurs ---

    [Fact]
    public void Approval_value_is_parsed_like_the_task_manager()
    {
        Assert.True(StartupParsers.ParseApproval(null).Enabled);
        Assert.True(StartupParsers.ParseApproval([]).Enabled);
        Assert.True(StartupParsers.ParseApproval([0x02, 0, 0, 0]).Enabled);
        Assert.True(StartupParsers.ParseApproval([0x06, 0, 0, 0]).Enabled);

        var disabled = StartupParsers.ParseApproval(DisabledValue(0x03, DisabledOn));
        Assert.False(disabled.Enabled);
        Assert.Equal(DisabledOn, disabled.DisabledOnUtc);

        var shortValue = StartupParsers.ParseApproval([0x03, 0, 0, 0]);
        Assert.False(shortValue.Enabled);
        Assert.Null(shortValue.DisabledOnUtc);

        var zeroDate = StartupParsers.ParseApproval([0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        Assert.False(zeroDate.Enabled);
        Assert.Null(zeroDate.DisabledOnUtc);
    }

    [Theory]
    [InlineData(@"""C:\Program Files\App\app.exe"" -x --y", @"C:\Program Files\App\app.exe", "-x --y")]
    [InlineData(@"C:\Program Files\App\app.exe -minimized", @"C:\Program Files\App\app.exe", "-minimized")]
    [InlineData(@"rundll32.exe C:\x.dll,Entry", "rundll32.exe", @"C:\x.dll,Entry")]
    [InlineData(@"""C:\App\app.exe", @"C:\App\app.exe", "")]
    [InlineData("tool /quiet", "tool", "/quiet")]
    [InlineData("outil https://exemple.com", "outil", "https://exemple.com")]
    [InlineData(@"outil C:\Outil\autre.exe /x", "outil", @"C:\Outil\autre.exe /x")]
    [InlineData("Battle.net Launcher.exe /x", "Battle.net Launcher.exe", "/x")]
    [InlineData("   ", "", "")]
    public void Command_lines_are_split_into_program_and_arguments(string command, string executable, string arguments)
    {
        var (exe, args) = StartupParsers.SplitCommand(command);

        Assert.Equal(executable, exe);
        Assert.Equal(arguments, args);
    }

    [Theory]
    [InlineData(@"C:\Program Files\App\lanceur /min", @"C:\Program Files\App\lanceur.exe", "/min")]
    [InlineData(@"C:\Program Files\Node.js Tools\x.exe -a", @"C:\Program Files\Node.js Tools\x.exe", "-a")]
    [InlineData(@"C:\Autre\absent.exe -a", @"C:\Autre\absent.exe", "-a")]
    public void Unquoted_commands_are_cut_like_windows_does(string command, string executable, string arguments)
    {
        var existing = new[] { @"C:\Program Files\App\lanceur.exe", @"C:\Program Files\Node.js Tools\x.exe" };

        var (exe, args) = StartupParsers.SplitCommand(command, existing.Contains);

        Assert.Equal(executable, exe);
        Assert.Equal(arguments, args);
    }

    [Fact]
    public void Unquoted_network_commands_are_never_probed()
    {
        var (exe, _) = StartupParsers.SplitCommand(@"\\nas\outils\app.exe -a", _ => throw new InvalidOperationException("sondé"));

        Assert.Equal(@"\\nas\outils\app.exe", exe);
    }

    [Theory]
    [InlineData(@"""C:\Program Files\Outil\outil"" /tray", @"C:\Program Files\Outil\outil.exe", "/tray")]
    [InlineData(@"""C:\Program Files\Outil\absent"" /tray", @"C:\Program Files\Outil\absent", "/tray")]
    [InlineData(@"""C:\Program Files\Outil\outil.exe"" /tray", @"C:\Program Files\Outil\outil.exe", "/tray")]
    public void Quoted_commands_without_extension_get_exe_like_windows_does(string command, string executable, string arguments)
    {
        var existing = new[] { @"C:\Program Files\Outil\outil.exe" };

        var (exe, args) = StartupParsers.SplitCommand(command, existing.Contains);

        Assert.Equal(executable, exe);
        Assert.Equal(arguments, args);
    }

    [Fact]
    public void Quoted_network_commands_are_never_probed()
    {
        var (exe, _) = StartupParsers.SplitCommand(@"""\\nas\outils\app"" -a", _ => throw new InvalidOperationException("sondé"));

        Assert.Equal(@"\\nas\outils\app", exe);
    }

    [Fact]
    public async Task A_quoted_command_without_exe_is_not_taken_for_a_deleted_program()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "Outil", @"""C:\Program Files\Outil\outil"" /tray");
        var files = new FakeFiles().AddFile(@"C:\Windows\explorer.exe").AddFile(@"C:\Program Files\Outil\outil.exe");

        var entry = (await Detect(registry: registry, files: files)).Single(f => f.Id == "M12.hkcu-run-outil");

        Assert.DoesNotContain("introuvable", entry.Current, StringComparison.Ordinal);
        Assert.DoesNotContain("n'existe plus", entry.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_program_on_an_absent_drive_is_not_an_orphan()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "Outil", @"""D:\Outils\app.exe""");

        var entry = (await Detect(registry: registry, files: new FakeFiles().AddFile(@"C:\Windows\explorer.exe"))).Single(f => f.Id == "M12.hkcu-run-outil");

        Assert.DoesNotContain("introuvable", entry.Current, StringComparison.Ordinal);
        Assert.NotEqual(FindingStatus.Improvable, entry.Status);
    }

    [Fact]
    public async Task A_path_windows_refuses_to_read_is_not_an_orphan()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "Outil", @"""C:\Refuse\app.exe""");
        var files = new FakeFiles().AddFile(@"C:\Windows\explorer.exe").Refuse(@"C:\Refuse\app.exe");

        var entry = (await Detect(registry: registry, files: files)).Single(f => f.Id == "M12.hkcu-run-outil");

        Assert.DoesNotContain("introuvable", entry.Current, StringComparison.Ordinal);
        Assert.Contains("n'a pas pu vérifier", entry.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_command_read_on_the_pc_is_shown_as_it_is_and_never_becomes_a_link()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "Outil", @"""C:\Outils\app.exe"" --update https://exemple.test/charge");

        var entry = (await Detect(registry: registry, files: new FakeFiles().AddFile(@"C:\Windows\explorer.exe").AddFile(@"C:\Outils\app.exe"))).Single(f => f.Id == "M12.hkcu-run-outil");

        Assert.True(entry.ExplanationHasPcData);
        Assert.Contains("https://exemple.test/charge", entry.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void The_real_reader_tells_a_present_file_from_an_absent_one()
    {
        IFileSystemReader files = new LocalFileSystemReader();
        var missing = Path.Combine(Path.GetTempPath(), "maus-tests-" + Guid.NewGuid().ToString("N"), "app.exe");
        var file = Path.GetTempFileName();
        try
        {
            Assert.True(files.IsFilePresent(file));
            Assert.False(files.IsFilePresent(missing));
            Assert.False(files.IsFilePresent(Path.GetTempPath()));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task A_reassuring_name_outside_protected_folders_is_not_trusted()
    {
        const string fake = @"C:\Users\Bob\AppData\Local\SecurityHealthSystray.exe";
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "SecurityHealth", $"\"{fake}\"");
        var files = new FakeFiles().AddFile(fake).SetVersionInfo(fake, "Microsoft Corporation");

        var entry = (await Detect(registry: registry, files: files)).Single(f => f.Id == "M12.hkcu-run-securityhealth");

        Assert.Contains("non répertorié", entry.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_document_in_the_startup_folder_is_not_taken_for_a_known_program()
    {
        const string file = FakeStartupEnvironment.CommonFolder + @"\README.txt";

        var entry = (await Detect(files: new FakeFiles().AddFile(file))).Single(f => f.Id == "M12.common-folder-readme-txt");

        Assert.Equal(FindingStatus.Info, entry.Status);
        Assert.Equal("README.txt (non répertorié)", entry.Title);
    }

    [Fact]
    public async Task A_cloud_name_without_a_publisher_is_not_recognized_and_can_be_disabled()
    {
        const string exe = @"C:\Users\Bob\AppData\Roaming\svc\svc.exe";
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "OneDriveUpdate", $"\"{exe}\"");
        var context = TestContext.Create(registry: registry, files: new FakeFiles().AddFile(exe), elevated: false);
        var module = new StartupAppsModule(new FakeStartupEnvironment());

        var findings = await module.DetectAsync(context, CancellationToken.None);
        var change = module.Plan(context, findings).Single(c => c.Id == "M12.hkcu-run-onedriveupdate");

        var entry = findings.Single(f => f.Id == "M12.hkcu-run-onedriveupdate");
        Assert.Equal(FindingStatus.Info, entry.Status);
        Assert.Equal("OneDriveUpdate (non répertorié)", entry.Title);
        Assert.Equal("activé · éditeur inconnu", entry.Current);
        Assert.True(entry.Fixable);
        Assert.False(change.Recommended);
        Assert.DoesNotContain("Vous perdez", change.Description, StringComparison.Ordinal);
    }

    /// <summary>Gestionnaires de mots de passe et VPN : au choix de la personne, reconnus aussi dans son profil, sans conseil de les réactiver.</summary>
    [Theory]
    [InlineData("Bitwarden", @"C:\Users\Bob\AppData\Local\Programs\Bitwarden\Bitwarden.exe", "Bitwarden Inc.", "Bitwarden (mots de passe ou VPN)")]
    [InlineData("KeePass", @"C:\Program Files\KeePass Password Safe 2\KeePass.exe", "Dominik Reichl", "KeePass (mots de passe ou VPN)")]
    [InlineData("NordVPN", @"C:\Program Files\NordVPN\NordVPN.exe", "NordVPN", "NordVPN (mots de passe ou VPN)")]
    [InlineData("KeePass", @"C:\Users\Bob\AppData\Local\k\KeePass.exe", null, "KeePass (non répertorié)")]
    public async Task Password_managers_and_vpns_are_left_to_the_user(string name, string exe, string? company, string title)
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, name, $"\"{exe}\"");
        var files = new FakeFiles().AddFile(exe).SetVersionInfo(exe, company);
        var context = TestContext.Create(registry: registry, files: files, elevated: false);
        var module = new StartupAppsModule(new FakeStartupEnvironment());
        var id = "M12.hkcu-run-" + name.ToLowerInvariant();

        var findings = await module.DetectAsync(context, CancellationToken.None);
        var change = module.Plan(context, findings).Single(c => c.Id == id);
        registry.Set(RegistryHive.CurrentUser, $@"{Approved}\Run", name, DisabledValue(0x03, DisabledOn));
        var disabled = (await Detect(registry: registry, files: files)).Single(f => f.Id == id);

        var enabled = findings.Single(f => f.Id == id);
        Assert.Equal(title, enabled.Title);
        Assert.Equal((FindingStatus.Info, true), (enabled.Status, enabled.Fixable));
        Assert.DoesNotContain("protection", enabled.Explanation + enabled.Advice, StringComparison.Ordinal);

        // La confirmation du moteur est toujours posée, et rien n'est coché d'avance.
        Assert.False(change.Recommended);
        Assert.Contains("logiciel de sécurité", change.EngineQuestion, StringComparison.Ordinal);

        Assert.Equal((FindingStatus.Ok, null), (disabled.Status, disabled.Advice));
    }

    /// <summary>Lecteurs d'écran, loupes, dictée : la perte est dite, rien n'est coché d'avance, et un nom sans éditeur n'est pas reconnu.</summary>
    [Theory]
    [InlineData("nvda", @"C:\Program Files\NVDA\nvda.exe", "NV Access", "NVDA")]
    [InlineData("JAWS", @"C:\Program Files\Freedom Scientific\JAWS\2025\jfw.exe", "Freedom Scientific", "JAWS")]
    [InlineData("ZoomText", @"C:\Program Files\Freedom Scientific\ZoomText\2025\Zt.exe", "Freedom Scientific", "ZoomText")]
    [InlineData("ZoomTextFusion", @"C:\Program Files\Freedom Scientific\ZoomText\2025\Zt.exe", "Freedom Scientific", "Fusion")]
    [InlineData("Lancement", @"C:\Program Files (x86)\Dolphin\SnovaSuite\Snova.exe", "Dolphin Computer Access", "SuperNova")]
    [InlineData("Lancement", @"C:\Program Files (x86)\Nuance\NaturallySpeaking15\Program\natspeak.exe", "Nuance Communications", "Dragon")]
    [InlineData("Lancement", @"C:\Program Files (x86)\Texthelp\Read And Write 12\ReadAndWrite.exe", "Texthelp", "Read&Write")]
    [InlineData("Lancement", @"C:\Program Files (x86)\Druide\Antidote 9\Application\Bin64\AgentAntidote.exe", "Druide informatique inc.", "Antidote")]
    [InlineData("Lancement", @"C:\Program Files\Druide\Connectix 11\Application\Bin64\AgentConnectix.exe", "Druide informatique inc.", "Antidote")]
    [InlineData("Lancement", @"C:\Users\Bob\AppData\Local\Grammarly\DesktopIntegrations\Grammarly.Desktop.exe", "Grammarly", "Grammarly")]
    [InlineData("nvda", @"C:\Users\Bob\AppData\Local\x\nvda.exe", null, null)]
    public async Task An_aid_to_see_read_or_write_says_what_is_lost_and_is_never_preselected(string name, string exe, string? company, string? known)
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, name, $"\"{exe}\"");
        var files = new FakeFiles().AddFile(exe).SetVersionInfo(exe, company);
        var context = TestContext.Create(registry: registry, files: files, elevated: false);
        var module = new StartupAppsModule(new FakeStartupEnvironment());
        var id = "M12.hkcu-run-" + name.ToLowerInvariant();

        var findings = await module.DetectAsync(context, CancellationToken.None);
        var entry = findings.Single(f => f.Id == id);
        var change = module.Plan(context, findings).Single(c => c.Id == id);

        Assert.Equal(FindingStatus.Info, entry.Status);
        Assert.False(change.Recommended);
        if (known is null)
        {
            // La correction dit la même chose que le constat : ce programme n'est pas reconnu.
            Assert.Equal(name + " (non répertorié)", entry.Title);
            Assert.DoesNotContain("perdez", entry.Explanation, StringComparison.Ordinal);
            Assert.DoesNotContain("Vous perdez", change.Description, StringComparison.Ordinal);
            return;
        }

        Assert.Equal(known + " (aide pour voir, lire ou écrire)", entry.Title);
        Assert.Equal("Aides pour voir, lire et écrire", entry.Category);
        Assert.Contains("vous perdez : la lecture de l'écran", entry.Explanation, StringComparison.Ordinal);
        Assert.Contains("À garder si quelqu'un s'en sert", entry.Advice, StringComparison.Ordinal);
        Assert.Contains("Vous perdez : la lecture de l'écran", change.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_disabled_antivirus_is_still_asked_to_be_turned_on_again()
    {
        const string exe = @"C:\Program Files\Avast Software\Avast\AvastUI.exe";
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, Run, "AvastUI.exe", $"\"{exe}\" /gui")
            .Set(RegistryHive.LocalMachine, $@"{Approved}\Run", "AvastUI.exe", DisabledValue(0x03, DisabledOn));
        var files = new FakeFiles().AddFile(exe).SetVersionInfo(exe, "Avast Software");

        var entry = (await Detect(registry: registry, files: files)).Single(f => f.Id == "M12.hklm-run-avastui-exe");

        Assert.Contains("réactivez-la", entry.Advice, StringComparison.Ordinal);
    }

    /// <summary>Edge et Chrome se règlent dans le navigateur ; les autres navigateurs se coupent comme n'importe quel programme, au choix.</summary>
    [Theory]
    [InlineData("MicrosoftEdgeAutoLaunch_0A1B2C3D", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", "Microsoft Corporation", "Microsoft Edge (Boost de démarrage) (navigateur)", false)]
    [InlineData("Opera Browser Assistant", @"C:\Users\Bob\AppData\Local\Programs\Opera\assistant\browser_assistant.exe", "Opera Software", "Opera (navigateur)", true)]
    [InlineData("Mozilla-Firefox-71AE18FE3142402B", @"C:\Program Files\Mozilla Firefox\firefox.exe", "Mozilla Corporation", "Mozilla Firefox (navigateur)", true)]
    [InlineData("BraveAutoLaunch_0A1B2C3D", @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", "Brave Software, Inc.", "Brave (navigateur)", true)]
    public async Task Each_browser_gets_an_advice_that_can_be_followed(string name, string exe, string company, string title, bool offered)
    {
        var context = TestContext.Create(
            registry: new FakeRegistry().Set(RegistryHive.CurrentUser, Run, name, $"\"{exe}\" -os-autostart"),
            files: new FakeFiles().AddFile(exe).SetVersionInfo(exe, company));
        var module = new StartupAppsModule(new FakeStartupEnvironment());

        var findings = await module.DetectAsync(context, CancellationToken.None);
        var plan = module.Plan(context, findings);

        var entry = findings.Single(f => f.Id.StartsWith("M12.hkcu-run-", StringComparison.Ordinal));
        Assert.Equal(title, entry.Title);
        Assert.Equal(offered, entry.Fixable);
        Assert.Equal(!offered, entry.Advice!.Contains("Boost de démarrage", StringComparison.Ordinal));
        if (offered)
        {
            Assert.False(Assert.Single(plan).Recommended);
        }
        else
        {
            Assert.Empty(plan);
        }
    }

    /// <summary>L'outil de mise à jour de Brave n'est pas le navigateur : ni son nom, ni son conseil, ni ce qu'on perd en le coupant.</summary>
    [Fact]
    public async Task The_updater_of_a_browser_is_not_called_the_browser()
    {
        const string exe = @"C:\Users\Bob\AppData\Local\BraveSoftware\Update\BraveUpdate.exe";
        var context = TestContext.Create(
            registry: new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "BraveSoftware Update", $"\"{exe}\" /c"),
            files: new FakeFiles().AddFile(exe).SetVersionInfo(exe, "BraveSoftware Inc."));
        var module = new StartupAppsModule(new FakeStartupEnvironment());

        var findings = await module.DetectAsync(context, CancellationToken.None);
        var change = Assert.Single(module.Plan(context, findings));

        var entry = findings.Single(f => f.Id == "M12.hkcu-run-bravesoftware-update");
        Assert.Equal("BraveSoftware Update (non répertorié)", entry.Title);
        Assert.DoesNotContain("navigateur", entry.Explanation + entry.Advice + change.Description, StringComparison.Ordinal);
        Assert.False(change.Recommended);
    }

    [Fact]
    public async Task A_cloud_program_windows_refuses_to_read_keeps_its_name_and_is_not_offered()
    {
        const string exe = @"C:\Users\Bob\AppData\Local\Microsoft\OneDrive\OneDrive.exe";
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "OneDrive", $"\"{exe}\" /background");

        var entry = (await Detect(registry: registry, files: new FakeFiles().Refuse(exe))).Single(f => f.Id == "M12.hkcu-run-onedrive");

        Assert.Equal(FindingStatus.Info, entry.Status);
        Assert.Equal("OneDrive (cloud et sauvegarde)", entry.Title);
        Assert.False(entry.Fixable);
        Assert.Contains("n'a pas pu vérifier", entry.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_diagnostic_tool_of_an_antivirus_vendor_is_not_called_a_protection()
    {
        const string exe = @"C:\Program Files\McAfee Security Scan\SSScheduler.exe";
        const string name = "McAfee Security Scan Plus";
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, Run, name, $"\"{exe}\"");
        var files = new FakeFiles().AddFile(exe).SetVersionInfo(exe, "McAfee, LLC");

        var enabled = (await Detect(registry: registry, files: files)).Single(f => f.Id == "M12.hklm-run-mcafee-security-scan-plus");
        registry.Set(RegistryHive.LocalMachine, $@"{Approved}\Run", name, DisabledValue(0x03, DisabledOn));
        var disabled = (await Detect(registry: registry, files: files)).Single(f => f.Id == "M12.hklm-run-mcafee-security-scan-plus");

        Assert.Equal("à vous de décider", enabled.Expected);
        Assert.Equal(FindingStatus.Ok, disabled.Status);
        Assert.Null(disabled.Advice);
    }

    [Fact]
    public async Task Hidden_powershell_in_shortcut_arguments_is_suspicious()
    {
        const string shortcut = FakeStartupEnvironment.UserFolder + @"\a.lnk";
        var environment = new FakeStartupEnvironment();
        environment.Shortcuts[shortcut] = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe";
        environment.ShortcutArguments[shortcut] = "-w hidden -enc SQBFAFgA";

        var finding = (await Detect(files: new FakeFiles().AddFile(shortcut), environment: environment)).Single(f => f.Id.StartsWith("M12.user-folder-", StringComparison.Ordinal));

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.Contains("-enc SQBFAFgA", finding.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unreadable_shortcut_says_maus_cannot_judge_it()
    {
        const string shortcut = FakeStartupEnvironment.UserFolder + @"\a.lnk";

        var finding = (await Detect(files: new FakeFiles().AddFile(shortcut))).Single(f => f.Id.StartsWith("M12.user-folder-", StringComparison.Ordinal));

        Assert.Contains("ne peut pas juger", finding.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public void Shortcut_arguments_are_read_after_the_other_strings()
    {
        const uint hasWorkingDir = 0x10, hasArguments = 0x20, isUnicode = 0x80;
        var data = new List<byte>(new byte[0x4C]);
        BitConverter.TryWriteBytes(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(data), 0x4C);
        BitConverter.TryWriteBytes(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(data)[0x14..], hasWorkingDir | hasArguments | isUnicode);
        foreach (var text in new[] { @"C:\Dossier", "-w hidden" })
        {
            data.AddRange(BitConverter.GetBytes((ushort)text.Length));
            data.AddRange(Encoding.Unicode.GetBytes(text));
        }

        Assert.Equal("-w hidden", StartupParsers.ParseShortcut(data.ToArray())?.Arguments);

        // Compteur qui dépasse la fin du fichier : aucun argument, pas d'exception.
        Assert.Equal(string.Empty, StartupParsers.ParseShortcut(data.Take(data.Count - 4).ToArray())?.Arguments);
    }

    [Theory]
    [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301.exe", true)]
    [InlineData("a7f3c9e1b2d4f6a8.exe", true)]
    [InlineData("x9k2p7q4m1.exe", true)]
    [InlineData("qzxkwvbtrp.exe", true)]
    [InlineData("OneDrive.exe", false)]
    [InlineData("Discord.exe", false)]
    [InlineData("updater.exe", false)]
    [InlineData("gjagent.exe", false)]
    public void Random_looking_names_are_detected(string fileName, bool expected)
    {
        Assert.Equal(expected, StartupParsers.LooksRandom(fileName));
    }

    [Theory]
    [InlineData(@"C:\Program Files\App\app.exe", "", "Contoso", false)]
    [InlineData(@"C:\Users\Bob\AppData\Local\Temp\a.exe", "", "Contoso", true)]
    [InlineData("mshta.exe", "http://x", null, true)]
    [InlineData("wscript", "a", null, true)]
    [InlineData("outil", "a", null, false)]
    [InlineData("powershell.exe", "-enc SQBFAFgA", null, true)]
    [InlineData("powershell", "-w hidden", null, true)]
    [InlineData("powershell.exe", @"-File C:\Scripts\backup.ps1", null, false)]
    [InlineData("powershell.exe", @"-Command Get-Date | Out-File D:\journal.txt -Encoding utf8", null, false)]
    [InlineData("powershell.exe", @"-Command Get-Date | Out-File D:\a.txt -Width 120", null, false)]
    [InlineData("powershell.exe", @"-File D:\copie.ps1 -Environment maison", null, false)]
    [InlineData("powershell.exe", "-e QQBCAEMA", null, true)]
    [InlineData("powershell.exe", "-ec QQBCAEMA", null, true)]
    [InlineData("powershell.exe", "-en QQBCAEMA", null, true)]
    [InlineData("powershell.exe", "-enc QQBCAEMA", null, true)]
    [InlineData("powershell.exe", "-enco QQBCAEMA", null, true)]
    [InlineData("powershell.exe", "-encod QQBCAEMA", null, true)]
    [InlineData("powershell.exe", "-encode QQBCAEMA", null, true)]
    [InlineData("powershell.exe", "-encoded QQBCAEMA", null, true)]
    [InlineData("powershell.exe", "-EncodedCommand QQBCAEMA", null, true)]
    [InlineData("powershell.exe", "-w 1", null, true)]
    [InlineData("powershell.exe", "-win hidden", null, true)]
    [InlineData("powershell.exe", "-WindowStyle Hidden", null, true)]
    [InlineData(@"C:\Users\Bob\Documents\start.vbs", "", null, true)]
    [InlineData(@"C:\Users\Bob\AppData\Roaming\qzxkwvbtrp.exe", "", "Contoso", false)]
    public void Suspicion_rules_follow_the_spec(string executable, string arguments, string? company, bool suspicious)
    {
        Assert.Equal(suspicious, StartupParsers.SuspicionReason(executable, arguments, company) is not null);
    }

    [Fact]
    public void Shortcut_target_is_read_from_ansi_link_info()
    {
        var data = Shortcut(@"C:\Program Files\Steam\steam.exe", unicodePath: null, withIdList: true);

        Assert.Equal(@"C:\Program Files\Steam\steam.exe", StartupParsers.ParseShortcut(data)?.Target);
    }

    [Fact]
    public void Shortcut_target_prefers_the_unicode_path()
    {
        var data = Shortcut(@"C:\Prog?\app.exe", unicodePath: @"C:\Progé\app.exe", withIdList: false);

        Assert.Equal(@"C:\Progé\app.exe", StartupParsers.ParseShortcut(data)?.Target);
    }

    [Fact]
    public void Shortcut_without_local_path_or_invalid_is_null()
    {
        var header = new byte[0x4C];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x4C);

        Assert.Null(StartupParsers.ParseShortcut(header)?.Target);
        Assert.Null(StartupParsers.ParseShortcut([1, 2, 3]));
        Assert.Null(StartupParsers.ParseShortcut(new byte[0x4C])?.Target);
    }

    [Theory]
    [InlineData("CN=Intel Corporation, O=Intel Corporation, L=Santa Clara, C=US", "Intel Corporation")]
    [InlineData("CN=\"Spotify AB\", O=Spotify AB", "Spotify AB")]
    [InlineData("CN=EB51A5DA-0E72-4863-82E4-EA21C1F8DFE3", null)]
    [InlineData("Contoso", "Contoso")]
    [InlineData("  ", null)]
    public void Package_publisher_is_shortened(string publisher, string? expected)
    {
        Assert.Equal(expected, StartupParsers.PublisherName(publisher));
    }

    [Theory]
    [InlineData("Steam", "steam")]
    [InlineData("com.squirrel.Teams.Teams", "com-squirrel-teams-teams")]
    [InlineData("  !!  ", "x")]
    [InlineData("Écran d'accueil", "cran-d-accueil")]
    public void Slugs_are_lowercase_and_dashed(string value, string expected)
    {
        Assert.Equal(expected, StartupParsers.Slug(value));
    }

    [Fact]
    public void Event_durations_are_converted_to_seconds()
    {
        var data = new Dictionary<string, string> { ["BootTime"] = "45300", ["Bad"] = "abc", ["Negative"] = "-5" };

        Assert.Equal(45.3, StartupParsers.ParseMilliseconds(data, "BootTime"));
        Assert.Null(StartupParsers.ParseMilliseconds(data, "Bad"));
        Assert.Null(StartupParsers.ParseMilliseconds(data, "Negative"));
        Assert.Null(StartupParsers.ParseMilliseconds(data, "Missing"));
    }

    [Fact]
    public void Logon_task_parser_reads_command_and_path()
    {
        var task = new CimRow(TaskRow(@"\Vendor\", "Tray", 4, [LogonTrigger()], @"C:\Vendor\tray.exe", null));

        var info = StartupParsers.ParseLogonTask(task);

        Assert.NotNull(info);
        Assert.Equal(@"Vendor\Tray", info.Name);
        Assert.Equal(@"C:\Vendor\tray.exe", info.Command);
    }

    [Fact]
    public void Catalog_is_consistent_and_matches_known_apps()
    {
        var catalog = StartupCatalog.LoadEmbedded();

        Assert.Equal(15, catalog.Families.Count);
        Assert.All(catalog.Apps, app => Assert.Contains(catalog.Families, f => f.Id == app.Family));
        Assert.All(catalog.Families, f => Assert.False(string.IsNullOrWhiteSpace(f.Loses)));

        // « Vous perdez : … » se complète par un nom, pas par une phrase entière.
        Assert.All(catalog.Families, f => Assert.DoesNotMatch(
            @"\b(est|sont|arrivent|s'ouvre|s'arrêtent|attendent|se fait)\b",
            f.Loses.Split([" : ", " ; ", " tant que "], StringSplitOptions.None)[0]));
        Assert.Equal("security", catalog.Match("SecurityHealth", "SecurityHealthSystray.exe", null)?.Family.Id);
        Assert.Equal("games", catalog.Match("Launcher", "EpicGamesLauncher.exe", null)?.Family.Id);
        Assert.Equal("media", catalog.Match("x", null, "SpotifyAB.SpotifyMusic")?.Family.Id);
        Assert.Null(catalog.Match("ContosoAgent", "agent.exe", null));
        Assert.Equal("security", catalog.Match("McAfee", null, null)?.Family.Id);
        Assert.Equal("security", catalog.Match("mcui_exe", null, null)?.Family.Id);
        Assert.Null(catalog.Match("McAfee Security Scan Plus", "SSScheduler.exe", null));
        Assert.Equal("security", catalog.Match("x", "Avira.Systray.exe", null)?.Family.Id);
        Assert.Equal("security", catalog.Match("Avira SystrayStartTrigger", null, null)?.Family.Id);
        Assert.Null(catalog.Match("Avira Exemple", "exemple.exe", null));
        Assert.Equal("anticheat", catalog.Match("Riot Vanguard", "vgtray.exe", null)?.Family.Id);
        Assert.Equal("Microsoft Teams", catalog.Match("com.squirrel.Teams.Teams", "Update.exe", null)?.App.Name);

        // Noms courts comparés en entier : d'autres noms les contiennent.
        Assert.Equal("EA app", catalog.Match("EADM", "EADesktop.exe", null)?.App.Name);
        Assert.Equal("EA app", catalog.Match("origin", null, null)?.App.Name);
        Assert.Equal("EA app", catalog.Match("x", "Origin.exe", null)?.App.Name);
        Assert.Null(catalog.Match("README", "README.txt", null));
        Assert.Null(catalog.Match("ThreadManager", "threads.exe", null));
        Assert.Null(catalog.Match("Origin Pro", "originpro.exe", null));
    }

    // --- Outils de test ---

    private static async Task<IReadOnlyList<Finding>> Detect(
        FakeRegistry? registry = null,
        FakeFiles? files = null,
        FakeCim? cim = null,
        FakeEventLogs? eventLogs = null,
        IPackageInventory? packages = null,
        FakeStartupEnvironment? environment = null,
        bool elevated = false)
    {
        var context = TestContext.Create(registry: registry, cim: cim, files: files, eventLogs: eventLogs, elevated: elevated) with { Packages = packages ?? new FakePackages() };
        var module = new StartupAppsModule(environment ?? new FakeStartupEnvironment());
        return await module.DetectAsync(context, CancellationToken.None);
    }

    private sealed class ThrowingPackages(Exception exception) : IPackageInventory
    {
        public IReadOnlyList<InstalledPackage> GetUserPackages() => throw exception;
    }

    private static byte[] DisabledValue(byte flag, DateTime utc)
    {
        var value = new byte[12];
        value[0] = flag;
        BinaryPrimitives.WriteInt64LittleEndian(value.AsSpan(4), utc.ToFileTimeUtc());
        return value;
    }

    private static Dictionary<string, object?> Row(params (string Name, object? Value)[] values) =>
        values.ToDictionary(v => v.Name, v => v.Value);

    private static CimRow LogonTrigger(bool enabled = true) =>
        new(Row(("Enabled", enabled), ("Delay", null), ("UserId", "Bob"), ("Id", null)));

    private static CimRow TimeTrigger() =>
        new(Row(("Enabled", true), ("StartBoundary", "2026-01-01T03:00:00"), ("Id", null)));

    private static FakeCim Tasks(params Dictionary<string, object?>[] tasks) =>
        new FakeCim().Answer(StartupAppsModule.TasksQuery, StartupAppsModule.TaskSchedulerScope, tasks);

    private static CimRow SessionTrigger() =>
        new(Row(("Enabled", true), ("Delay", null), ("UserId", "Bob"), ("StateChange", 8u)));

    private static Dictionary<string, object?> TaskRow(string path, string name, int state, CimRow[] triggers, string execute, string? arguments = null) =>
        Row(
            ("TaskPath", path),
            ("TaskName", name),
            ("State", (uint)state),
            ("Triggers", triggers),
            ("Actions", new[] { new CimRow(Row(("Execute", execute), ("Arguments", arguments), ("WorkingDirectory", null))) }));

    /// <summary>Raccourci .lnk minimal (en-tête, liste d'identifiants facultative, LinkInfo avec chemin local).</summary>
    private static byte[] Shortcut(string ansiPath, string? unicodePath, bool withIdList)
    {
        var header = new byte[0x4C];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x4C);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x14), withIdList ? 0x3u : 0x2u);
        byte[] idList = withIdList ? [4, 0, 0xAA, 0xBB, 0xCC, 0xDD] : [];

        var headerSize = unicodePath is null ? 0x1C : 0x24;
        var ansi = Encoding.Latin1.GetBytes(ansiPath + "\0");
        var unicode = unicodePath is null ? [] : Encoding.Unicode.GetBytes(unicodePath + "\0");
        var baseOffset = headerSize;
        var suffixOffset = baseOffset + ansi.Length;
        var unicodeOffset = suffixOffset + 1;
        var unicodeSuffixOffset = unicodeOffset + unicode.Length;
        var size = unicodePath is null ? suffixOffset + 1 : unicodeSuffixOffset + 2;

        var info = new byte[size];
        BinaryPrimitives.WriteUInt32LittleEndian(info, (uint)size);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(4), (uint)headerSize);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(16), (uint)baseOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(24), (uint)suffixOffset);
        ansi.CopyTo(info, baseOffset);
        if (unicodePath is not null)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(28), (uint)unicodeOffset);
            BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(32), (uint)unicodeSuffixOffset);
            unicode.CopyTo(info, unicodeOffset);
        }

        return [.. header, .. idList, .. info];
    }
}
