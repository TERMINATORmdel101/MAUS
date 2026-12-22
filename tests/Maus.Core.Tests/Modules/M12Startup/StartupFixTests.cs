using Maus.Core.Modules.M12Startup;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M12Startup;

public class StartupFixTests
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";
    private const string SteamExe = @"C:\Program Files (x86)\Steam\steam.exe";
    private const string DiscordExe = @"C:\Users\x\AppData\Local\Discord\app-1.0\Discord.exe";

    [Fact]
    public async Task Entries_are_disabled_like_task_manager_and_restored()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, Run, "Steam", $"\"{SteamExe}\" -silent")
            .Set(RegistryHive.CurrentUser, Run, "Discord", $"\"{DiscordExe}\" --start-minimized");
        var files = new FakeFiles()
            .AddFile(SteamExe).SetVersionInfo(SteamExe, "Valve Corporation", "Steam")
            .AddFile(DiscordExe).SetVersionInfo(DiscordExe, "Discord Inc.", "Discord");
        var audit = TestContext.Create(registry, files: files);

        var (plan, applied) = await Fixes.RoundTrip.AssertAsync(new StartupAppsModule(new FakeStartupEnvironment()), audit, registry);

        var steam = plan.Single(c => c.Id == "M12.hkcu-run-steam");
        Assert.True(steam.Recommended);
        Assert.False(plan.Single(c => c.Id == "M12.hkcu-run-discord").Recommended);
        var write = steam.Writes.Single();
        Assert.Equal($@"HKCU\{Approved}\Run\Steam", write.Key.Describe());
        var bytes = (byte[])write.Value!.ToRegistryObject();
        Assert.Equal(12, bytes.Length);
        Assert.Equal(0x03, bytes[0]);

        // La valeur Run n'est jamais touchée.
        Assert.DoesNotContain(registry.Writes, w => w.Contains(@"\Run\Steam", StringComparison.Ordinal) && !w.Contains("StartupApproved", StringComparison.Ordinal));
        Assert.Equal($"\"{SteamExe}\" -silent", registry.GetValue(RegistryHive.CurrentUser, Run, "Steam"));
        Assert.Null(registry.GetValue(RegistryHive.CurrentUser, $@"{Approved}\Run", "Steam"));
        Assert.Equal(2, applied.AppliedCount);
    }

    /// <summary>EA app se lance par l'un ou l'autre de ces fichiers, sous la même valeur Run.</summary>
    [Theory]
    [InlineData("EADesktop.exe")]
    [InlineData("EALauncher.exe")]
    public async Task Ea_app_is_known_by_each_of_its_files(string file)
    {
        var exe = @"C:\Program Files\Electronic Arts\EA Desktop\EA Desktop\" + file;
        var audit = TestContext.Create(
            new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "EADM", $"\"{exe}\" -silent"),
            files: new FakeFiles().AddFile(exe).SetVersionInfo(exe, "Electronic Arts", "EA app"));
        var module = new StartupAppsModule(new FakeStartupEnvironment());

        var findings = await module.DetectAsync(audit, CancellationToken.None);
        var change = Assert.Single(module.Plan(audit, findings));

        var entry = findings.Single(f => f.Id == change.Id);
        Assert.Equal(("EA app (lanceur de jeux)", FindingStatus.Improvable), (entry.Title, entry.Status));
        Assert.True(change.Recommended);
    }

    /// <summary>Le nom d'un logiciel connu ne suffit pas à cocher d'avance : c'est le fichier lancé qui dit de quel programme il s'agit.</summary>
    [Theory]
    [InlineData("Sauvegarde Steam.cmd", null, "Sauvegarde Steam.cmd (non répertorié)", false)]
    [InlineData("Sauvegarde Steam.lnk", null, "Sauvegarde Steam.lnk (non répertorié)", false)]
    [InlineData("Steam.lnk", @"C:\Outils\outil.exe", "Steam.lnk (non répertorié)", false)]
    [InlineData("Mon jeu.lnk", SteamExe, "Steam (lanceur de jeux)", true)]
    public async Task Another_program_named_after_a_known_one_is_left_to_the_user(string file, string? target, string title, bool recommended)
    {
        var path = FakeStartupEnvironment.UserFolder + "\\" + file;
        var environment = new FakeStartupEnvironment();
        var files = new FakeFiles().AddFile(path);
        if (target is not null)
        {
            environment.Shortcuts[path] = target;
            files.AddFile(target);
        }

        var audit = TestContext.Create(new FakeRegistry(), files: files);
        var module = new StartupAppsModule(environment);
        var findings = await module.DetectAsync(audit, CancellationToken.None);
        var change = Assert.Single(module.Plan(audit, findings));

        var entry = findings.Single(f => f.Id == change.Id);
        Assert.Equal(title, entry.Title);
        Assert.Equal(recommended ? FindingStatus.Improvable : FindingStatus.Info, entry.Status);
        Assert.Equal(recommended, change.Recommended);
        Assert.Equal(recommended, change.Description.Contains("Vous perdez", StringComparison.Ordinal));
    }

    /// <summary>Un disque débranché ne prouve pas que le programme a disparu : là aussi, seul le fichier visé dit de quel programme il s'agit.</summary>
    [Theory]
    [InlineData(@"E:\Sauvegardes\copie.cmd", true, "Sauvegarde Steam.lnk (non répertorié)", false)]
    [InlineData(@"E:\Sauvegardes\copie.cmd", false, "Sauvegarde Steam (non répertorié)", false)]
    [InlineData(@"E:\Mes sauvegardes\copie /tout", false, "Sauvegarde Steam (non répertorié)", false)]
    [InlineData(@"E:\Jeux\Steam\steam.exe", true, "Steam (lanceur de jeux)", true)]
    [InlineData(@"E:\Jeux\Steam\steam.exe", false, "Steam (lanceur de jeux)", true)]
    public async Task A_program_on_an_unplugged_disk_is_known_only_by_its_file(string target, bool shortcut, string title, bool recommended)
    {
        const string link = FakeStartupEnvironment.UserFolder + @"\Sauvegarde Steam.lnk";
        var environment = new FakeStartupEnvironment();
        var registry = new FakeRegistry();
        var files = new FakeFiles().AddFile(@"C:\Windows\explorer.exe");
        if (shortcut)
        {
            environment.Shortcuts[link] = target;
            files.AddFile(link);
        }
        else
        {
            registry.Set(RegistryHive.CurrentUser, Run, "Sauvegarde Steam", target);
        }

        var audit = TestContext.Create(registry, files: files);
        var module = new StartupAppsModule(environment);
        var findings = await module.DetectAsync(audit, CancellationToken.None);
        var change = Assert.Single(module.Plan(audit, findings));

        var entry = findings.Single(f => f.Id == change.Id);
        Assert.Equal(title, entry.Title);
        Assert.Equal(recommended ? FindingStatus.Improvable : FindingStatus.Info, entry.Status);
        Assert.Equal(recommended, change.Recommended);
        Assert.Equal(recommended, change.Description.Contains("Vous perdez", StringComparison.Ordinal));
        Assert.DoesNotContain("n'existe plus", entry.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_question_for_security_software_says_when_its_program_is_gone()
    {
        const string exe = @"C:\Program Files\Avast Software\Avast\AvastUI.exe";
        async Task<Maus.Core.Fixes.PlannedChange> PlanFor(FakeFiles files, string command = $"\"{exe}\" /gui")
        {
            var audit = TestContext.Create(new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "AvastUI.exe", command), files: files);
            var module = new StartupAppsModule(new FakeStartupEnvironment());
            return Assert.Single(module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None)));
        }

        // Dossier présent, programme absent : la confirmation reste, sans parler d'une protection qui n'est plus là.
        var gone = await PlanFor(new FakeFiles().AddFile(@"C:\Windows\explorer.exe"));
        Assert.True(gone.Recommended);
        Assert.Contains("n'est plus à l'endroit indiqué", gone.EngineQuestion, StringComparison.Ordinal);
        Assert.DoesNotContain("protéger", gone.EngineQuestion, StringComparison.Ordinal);
        Assert.DoesNotContain("Vous perdez", gone.Description, StringComparison.Ordinal);
        Assert.Contains("n'existe plus sur le disque", gone.Description, StringComparison.Ordinal);
        Assert.Contains("sans gain de vitesse", gone.Gain, StringComparison.Ordinal);

        // Programme inconnu de MAUS : pré-coché seulement s'il n'existe plus, et la description dit pourquoi et ce qui serait perdu.
        const string unknown = @"C:\Program Files\Contoso\outil.exe";
        var orphan = await PlanFor(new FakeFiles().AddFile(@"C:\Windows\explorer.exe"), $"\"{unknown}\"");
        Assert.True(orphan.Recommended);
        Assert.Contains("la désactiver ne vous fait rien perdre", orphan.Description, StringComparison.Ordinal);

        // Lecture refusée : rien ne prouve l'absence, la mise en garde ne change pas.
        var unread = await PlanFor(new FakeFiles().AddFile(@"C:\Windows\explorer.exe").Refuse(exe));
        Assert.Contains("il peut ne plus vous protéger", unread.EngineQuestion, StringComparison.Ordinal);
        Assert.Contains("Vous perdez", unread.Description, StringComparison.Ordinal);

        // Commande sans guillemets ni extension, ou chemin refusé : MAUS ne sait pas quel programme est lancé, la mise en garde ne change pas.
        const string bare = @"C:\Program Files\Avast Software\Avast\AvastUI";
        foreach (var uncertain in new[]
        {
            await PlanFor(new FakeFiles().AddFile(@"C:\Windows\explorer.exe").Refuse(exe), $"{bare} /gui"),
            await PlanFor(new FakeFiles().AddFile(@"C:\Windows\explorer.exe").Refuse(exe), $"\"{bare}\" /gui"),
            await PlanFor(new FakeFiles().AddFile(@"C:\Windows\explorer.exe"), $"{bare} /gui"),
        })
        {
            Assert.Contains("il peut ne plus vous protéger", uncertain.EngineQuestion, StringComparison.Ordinal);
            Assert.Contains("Vous perdez", uncertain.Description, StringComparison.Ordinal);
        }

        // Sans guillemets, mais l'extension dit où finit le chemin : l'absence est sûre.
        var plain = await PlanFor(new FakeFiles().AddFile(@"C:\Windows\explorer.exe"), $"{exe} /gui");
        Assert.Contains("n'est plus à l'endroit indiqué", plain.EngineQuestion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_driver_name_outside_the_protected_folders_says_nothing_of_what_is_lost()
    {
        // Le constat dit « non répertorié » : la correction de la même entrée ne parle pas du pilote dont elle porte le nom.
        const string exe = @"D:\Audio\RtkAudUService64.exe";
        var audit = TestContext.Create(
            new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "RtkAudUService", $"\"{exe}\""),
            files: new FakeFiles().AddFile(exe).SetVersionInfo(exe, "Realtek Semiconductor"));
        var module = new StartupAppsModule(new FakeStartupEnvironment());

        var findings = await module.DetectAsync(audit, CancellationToken.None);
        var change = Assert.Single(module.Plan(audit, findings));

        Assert.Contains("non répertorié", findings.Single(f => f.Id == change.Id).Title, StringComparison.Ordinal);
        Assert.DoesNotContain("Vous perdez", change.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_question_for_a_security_task_says_when_its_program_is_gone()
    {
        const string exe = @"C:\Program Files\Avast Software\Avast\AvastUI.exe";
        const string gone = "n'est plus à l'endroit indiqué";
        const string mayProtect = "il peut ne plus vous protéger";
        static FakeFiles Windows() => new FakeFiles().AddFile(@"C:\Windows\explorer.exe");
        static async Task<string?> QuestionFor(FakeFiles files, params string[] programs)
        {
            var row = new Dictionary<string, object?>
            {
                ["TaskPath"] = @"\",
                ["TaskName"] = "AvastUI.exe",
                ["State"] = 3u,
                ["Triggers"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Enabled"] = true, ["UserId"] = "Bob" }) },
                ["Actions"] = programs.Select(p => new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Execute"] = p, ["Arguments"] = "/gui" })).ToArray(),
            };
            var audit = TestContext.Create(cim: new FakeCim().Answer(StartupAppsModule.TasksQuery, StartupAppsModule.TaskSchedulerScope, row), files: files);
            var module = new StartupAppsModule(new FakeStartupEnvironment());
            var change = Assert.Single(module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None)));
            Assert.False(change.Recommended);
            return change.EngineQuestion;
        }

        // La confirmation reste, sans parler d'une protection qui n'est plus là.
        Assert.Contains(gone, await QuestionFor(Windows(), exe), StringComparison.Ordinal);
        Assert.Contains(gone, await QuestionFor(Windows(), $"\"{exe}\""), StringComparison.Ordinal);

        // Programme présent, lecture refusée, chemin sans extension, variable, disque absent ou seconde action : la mise en garde ne change pas.
        Assert.Contains(mayProtect, await QuestionFor(Windows().AddFile(exe), exe), StringComparison.Ordinal);
        Assert.Contains(mayProtect, await QuestionFor(Windows().Refuse(exe), exe), StringComparison.Ordinal);
        Assert.Contains(mayProtect, await QuestionFor(Windows(), exe[..^4]), StringComparison.Ordinal);
        Assert.Contains(mayProtect, await QuestionFor(Windows(), $"{exe[..^4]} --ouvre autre.exe"), StringComparison.Ordinal);
        Assert.Contains(mayProtect, await QuestionFor(Windows(), @"%LOCALAPPDATA%\Avast\AvastUI.exe"), StringComparison.Ordinal);
        Assert.Contains(mayProtect, await QuestionFor(Windows(), @"D:\Avast\AvastUI.exe"), StringComparison.Ordinal);
        Assert.Contains(mayProtect, await QuestionFor(Windows(), exe, @"C:\Program Files\Avast Software\Avast\autre.exe"), StringComparison.Ordinal);
    }

    /// <summary>
    /// Nom d'entrée ou de tâche absent du catalogue, programme introuvable là où la commande le dit : si l'un des programmes possibles est un
    /// logiciel de sécurité, sa question est posée. Un programme trouvé sur le disque est jugé seul, et un argument n'est pas un programme.
    /// </summary>
    [Theory]
    [InlineData(@"C:\Program Files\Avast Software\Avast\AvastUI /gui", null, true)]
    [InlineData(@"C:\Program Files\Avast Software\Avast\AvastUI", null, true)]
    [InlineData(@"%ProgramFiles%\Avast Software\Avast\AvastUI /gui", null, true)]
    [InlineData(@"C:\Program Files\Mullvad VPN\Mullvad VPN --quiet", null, true)]
    [InlineData("\"C:\\Program Files\\Avast Software\\Avast\\AvastUI\" /gui", null, true)]
    [InlineData("AvastUI /gui", null, true)]
    [InlineData(@"C:\Program Files\Avast Software\Avast\AvastUI /gui", @"C:\Program Files\Avast Software\Avast\AvastUI.exe", true)]
    [InlineData(@"C:\Program Files\Editeur\Un outil /gui", null, false)]
    [InlineData(@"C:\Outils\copie.exe C:\Avast\AvastUI.exe", null, false)]
    [InlineData(@"C:\Outils\copie C:\Avast\AvastUI", @"C:\Outils\copie.exe", false)]
    [InlineData("copie C:\\Avast\\AvastUI.exe", null, false)]
    public async Task Security_software_is_recognised_on_every_path_a_command_can_mean(string command, string? present, bool asked)
    {
        var row = new Dictionary<string, object?>
        {
            ["TaskPath"] = @"\",
            ["TaskName"] = "Ouverture",
            ["State"] = 3u,
            ["Triggers"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Enabled"] = true, ["UserId"] = "Bob" }) },
            ["Actions"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Execute"] = command, ["Arguments"] = null }) },
        };
        var files = new FakeFiles().AddFile(@"C:\Windows\explorer.exe");
        if (present is not null)
        {
            files.AddFile(present);
        }

        var audit = TestContext.Create(
            new FakeRegistry().Set(RegistryHive.CurrentUser, Run, "Ouverture", command),
            new FakeCim().Answer(StartupAppsModule.TasksQuery, StartupAppsModule.TaskSchedulerScope, row),
            files: files);
        var module = new StartupAppsModule(new FakeStartupEnvironment());

        var plan = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None));

        foreach (var id in new[] { "M12.hkcu-run-ouverture", "M12.logon-task-ouverture" })
        {
            Assert.Equal((id, asked), (id, plan.Single(c => c.Id == id).EngineQuestion?.Contains("logiciel de sécurité", StringComparison.Ordinal) == true));
        }
    }

    /// <summary>
    /// Le nom d'une tâche peut finir par l'identifiant du compte : le titre, gardé dans le journal, ne le porte pas, et la tâche désactivée est
    /// bien la vraie. La confirmation dit le nom entier quand deux tâches ne diffèrent que par lui.
    /// </summary>
    [Theory]
    [InlineData("S-1-5-21-111-222-333-1001", "S-1-5-21-111-222-333-1002")]
    [InlineData("S-1-12-1-111-222-333-444", "S-1-12-1-111-222-333-555")]
    public async Task A_task_named_after_an_account_shows_its_name_without_it_unless_two_would_look_the_same(string mine, string theirs)
    {
        static Dictionary<string, object?> Row(string name) => new()
        {
            ["TaskPath"] = @"\",
            ["TaskName"] = name,
            ["State"] = 3u,
            ["Triggers"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Enabled"] = true, ["UserId"] = "Bob" }) },
            ["Actions"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Execute"] = @"C:\Avast\AvastUI.exe", ["Arguments"] = null }) },
        };
        async Task<IReadOnlyList<Maus.Core.Fixes.PlannedChange>> PlanFor(params string[] names)
        {
            var cim = new FakeCim().Answer(StartupAppsModule.TasksQuery, StartupAppsModule.TaskSchedulerScope, [.. names.Select(Row)]);
            var audit = TestContext.Create(new FakeRegistry(), cim: cim, files: new FakeFiles().AddFile(@"C:\Avast\AvastUI.exe"));
            var module = new StartupAppsModule(new FakeStartupEnvironment());
            return module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None));
        }

        var alone = Assert.Single(await PlanFor("Outil-" + mine));
        Assert.Contains("Outil-…", alone.Title, StringComparison.Ordinal);
        Assert.Contains("Outil-…", alone.EngineQuestion, StringComparison.Ordinal);
        Assert.DoesNotContain("S-1-", alone.Title + alone.EngineQuestion, StringComparison.Ordinal);
        Assert.Contains(mine, alone.Writes.Single().Key.Describe(), StringComparison.Ordinal);

        var both = await PlanFor("Outil-" + mine, "Outil-" + theirs);
        Assert.Equal(2, both.Count);
        Assert.All(both, c => Assert.DoesNotContain("S-1-", c.Title, StringComparison.Ordinal));
        Assert.Contains(mine, both[0].EngineQuestion, StringComparison.Ordinal);
        Assert.Contains(theirs, both[1].EngineQuestion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Third_party_logon_tasks_are_disabled_one_by_one_never_windows_ones_and_reenabled_on_revert()
    {
        static Dictionary<string, object?> Task(string path, string name, string exe) => new()
        {
            ["TaskPath"] = path,
            ["TaskName"] = name,
            ["State"] = 3u,
            ["Triggers"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Enabled"] = true, ["UserId"] = "Bob" }) },
            ["Actions"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Execute"] = exe, ["Arguments"] = null }) },
        };

        var afterburner = Task(@"\", "MSIAfterburner", @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe");
        var vendor = Task(@"\Vendor\", "Tray Helper", @"C:\Vendor\tray.exe");
        var windows = Task(@"\Microsoft\Windows\Shell\", "CreateObjectTask", "explorer.exe");
        var cim = new FakeCim().Answer(StartupAppsModule.TasksQuery, StartupAppsModule.TaskSchedulerScope, afterburner, vendor, windows);
        var tasks = new FakeScheduledTasks(afterburner, vendor, windows);
        var registry = new FakeRegistry();
        var audit = TestContext.Create(registry, cim: cim);

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new StartupAppsModule(new FakeStartupEnvironment()), audit, registry, tasks: tasks);

        var helper = Assert.Single(plan, c => c.Id.StartsWith("M12.logon-task-vendor-tray-helper-", StringComparison.Ordinal));
        Assert.Equal(["M12.logon-task-msiafterburner", helper.Id], plan.Select(c => c.Id).Order(StringComparer.Ordinal));
        Assert.All(plan, c => Assert.False(c.Recommended));
        Assert.All(plan, c => Assert.Equal("M12.logon-tasks", c.FindingId));
        Assert.DoesNotContain(tasks.Calls, c => c.Path.StartsWith(@"\Microsoft\", StringComparison.Ordinal));
        Assert.Contains((@"\Vendor\", "Tray Helper", false), tasks.Calls);
        Assert.Contains((@"\Vendor\", "Tray Helper", true), tasks.Calls);
        Assert.Equal(@"Tâche planifiée \Vendor\Tray Helper", helper.Writes.Single().Key.Describe());
    }

    private static Dictionary<string, object?> LogonTask(string path, string name) => new()
    {
        ["TaskPath"] = path,
        ["TaskName"] = name,
        ["State"] = 3u,
        ["Triggers"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Enabled"] = true, ["UserId"] = "Bob" }) },
        ["Actions"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Execute"] = @"C:\Vendor\tray.exe", ["Arguments"] = null }) },
    };

    private static async Task<IReadOnlyList<Maus.Core.Fixes.PlannedChange>> PlanTasks(params Dictionary<string, object?>[] rows)
    {
        var audit = TestContext.Create(new FakeRegistry(), cim: new FakeCim().Answer(StartupAppsModule.TasksQuery, StartupAppsModule.TaskSchedulerScope, rows));
        var module = new StartupAppsModule(new FakeStartupEnvironment());
        return module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None));
    }

    /// <summary>L'identifiant d'une tâche ne dépend que de son dossier et de son nom : ni de l'ordre, ni de la présence d'une autre.</summary>
    [Theory]
    [InlineData(@"\Suite A\", "Mise à jour", @"\Suite-A\", "Mise à jour")]
    [InlineData(@"\Suite\", "Agent", @"\", "Suite-Agent")]
    [InlineData(@"\", "Suite Agent", @"\", "Suite-Agent")]
    [InlineData(@"\Suite d'un éditeur dont le nom est bien trop long\Un\", "Agent", @"\Suite d'un éditeur dont le nom est bien trop long\Deux\", "Agent")]
    public async Task Two_tasks_never_share_an_identifier(string path, string name, string otherPath, string otherName)
    {
        string IdOf(IEnumerable<Maus.Core.Fixes.PlannedChange> plan, string taskPath, string taskName) =>
            plan.Single(c => c.Writes.Single().Key.Describe().EndsWith(" " + taskPath + taskName, StringComparison.Ordinal)).Id;

        var alone = Assert.Single(await PlanTasks(LogonTask(path, name))).Id;
        var otherAlone = Assert.Single(await PlanTasks(LogonTask(otherPath, otherName))).Id;
        Assert.NotEqual(alone, otherAlone);

        foreach (var plan in new[] { await PlanTasks(LogonTask(path, name), LogonTask(otherPath, otherName)), await PlanTasks(LogonTask(otherPath, otherName), LogonTask(path, name)) })
        {
            Assert.Equal(2, plan.Count);
            Assert.Equal((alone, otherAlone), (IdOf(plan, path, name), IdOf(plan, otherPath, otherName)));
        }
    }

    [Fact]
    public async Task A_task_listed_twice_is_offered_once()
    {
        var change = Assert.Single(await PlanTasks(LogonTask(@"\Suite\", "Agent"), LogonTask(@"\SUITE\", "agent")));
        Assert.Single(change.Writes);
    }

    /// <summary>Une correction notée par une version précédente, sous son ancien identifiant, reste reconnue : la tâche fait foi.</summary>
    [Fact]
    public async Task A_task_fix_noted_under_an_older_identifier_is_still_recognised()
    {
        var change = Assert.Single(await PlanTasks(LogonTask(@"\Suite A\", "Agent")));
        var write = change.Writes.Single();
        Maus.Core.Fixes.JournalEntry Noted(Maus.Core.Fixes.SettingKey key) => new()
        {
            ChangeId = "M12.logon-task-suite-a-agent",
            ModuleId = change.ModuleId,
            ChangeTitle = change.Title,
            Key = key,
            Before = Maus.Core.Fixes.SettingValue.Bool(true),
            After = write.Value,
            State = Maus.Core.Fixes.EntryState.Applied,
        };
        var twin = Assert.Single(await PlanTasks(LogonTask(@"\Suite-A\", "Agent"))).Writes.Single().Key;

        Assert.True(Maus.Core.Follow.WindowsUndid.WouldRewrite(change, Noted(write.Key)));
        Assert.False(Maus.Core.Follow.WindowsUndid.WouldRewrite(change, Noted(twin)));
    }

    /// <summary>
    /// Le programme lancé à l'ouverture de session tourne encore : Windows laisse alors « State » à 4 (en cours) même après la
    /// désactivation. La relecture se fait sur l'interrupteur, sinon la correction serait défaite à chaque fois.
    /// </summary>
    [Fact]
    public async Task A_logon_task_whose_program_still_runs_is_disabled_and_enabled_again_through_its_switch()
    {
        var afterburner = new Dictionary<string, object?>
        {
            ["TaskPath"] = @"\",
            ["TaskName"] = "MSIAfterburner",
            ["State"] = 4u,
            ["Settings"] = new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Enabled"] = true }),
            ["Triggers"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Enabled"] = true, ["UserId"] = "Bob" }) },
            ["Actions"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Execute"] = @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe", ["Arguments"] = null }) },
        };
        var cim = new FakeCim().Answer(StartupAppsModule.TasksQuery, StartupAppsModule.TaskSchedulerScope, afterburner);
        var tasks = new FakeScheduledTasks(afterburner);
        var registry = new FakeRegistry();

        var (plan, applied) = await Fixes.RoundTrip.AssertAsync(new StartupAppsModule(new FakeStartupEnvironment()), TestContext.Create(registry, cim: cim), registry, tasks: tasks);

        Assert.Equal("M12.logon-task-msiafterburner", Assert.Single(plan).Id);
        Assert.Equal(1, applied.AppliedCount);
        Assert.Equal([(@"\", "MSIAfterburner", false), (@"\", "MSIAfterburner", true)], tasks.Calls);
        Assert.Equal(4u, afterburner["State"]);
    }

    [Fact]
    public void A_task_is_enabled_according_to_its_switch_and_its_state_only_when_the_switch_is_unreadable()
    {
        static Maus.Core.Platform.CimRow Row(object state, bool? enabled) => new(new Dictionary<string, object?>
        {
            ["State"] = state,
            ["Settings"] = enabled is null ? null : new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Enabled"] = enabled }),
        });

        Assert.False(Maus.Core.Fixes.WindowsScheduledTaskAccessor.IsEnabled(Row(4u, enabled: false)));
        Assert.True(Maus.Core.Fixes.WindowsScheduledTaskAccessor.IsEnabled(Row(4u, enabled: true)));
        Assert.False(Maus.Core.Fixes.WindowsScheduledTaskAccessor.IsEnabled(Row(1u, enabled: null)));
        Assert.True(Maus.Core.Fixes.WindowsScheduledTaskAccessor.IsEnabled(Row(3u, enabled: null)));
        Assert.Null(StartupParsers.ParseLogonTask(new Maus.Core.Platform.CimRow(new Dictionary<string, object?>
        {
            ["TaskPath"] = @"\",
            ["TaskName"] = "Outil",
            ["State"] = 4u,
            ["Settings"] = new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Enabled"] = false }),
            ["Triggers"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Enabled"] = true, ["UserId"] = "Bob" }) },
            ["Actions"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Execute"] = @"C:\Outil\outil.exe", ["Arguments"] = null }) },
        })));
    }

    [Fact]
    public void Task_names_are_escaped_for_wql()
    {
        Assert.Equal(@"\\Vendor\\", Maus.Core.Fixes.WindowsScheduledTaskAccessor.Escape(@"\Vendor\"));
        Assert.Equal(@"l\'outil", Maus.Core.Fixes.WindowsScheduledTaskAccessor.Escape("l'outil"));
        Assert.Equal(@"\Vendor\Tray", Maus.Core.Fixes.WindowsScheduledTaskAccessor.FullName(@"\Vendor\", "Tray"));
        Assert.Equal(@"\Tray", Maus.Core.Fixes.WindowsScheduledTaskAccessor.FullName(@"\", "Tray"));
    }
}
