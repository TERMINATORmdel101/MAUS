using System.IO.Pipes;
using System.Text.Json;
using Maus.Core.Engine;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Modules.M01Audit;
using Maus.Core.Modules.M04Privacy;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Modules.M07GameBar;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Modules.M14Display;
using Maus.Core.Modules.M19Backup;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Microsoft.Win32;

namespace Maus.Core.Tests.Engine;

/// <summary>
/// Canal privé entre l'interface et le moteur (0.8.0) : vrai serveur, vrai client, vrai canal nommé, moteur local branché
/// sur un registre simulé et le module M06 (effets visuels, corrigeable).
/// </summary>
public sealed class EngineBrokerTests
{
    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private static (LocalMausEngine Engine, FakeRegistry Registry, InMemoryJournalStore Journal) Local()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton", 1);
        var parameters = new FakeSystemParameters { MinimizeAnimation = true };
        parameters.Values[SpiGet.MenuAnimation] = true;
        var journal = new InMemoryJournalStore();
        var audit = TestContext.Create(registry, parameters: parameters, elevated: true);
        var engine = new LocalMausEngine(
            new AuditEngine([new VisualEffectsModule()]),
            () => audit,
            context => TestFixContext.Create(context, registry, parameters, journal, new FakeSystemRestore(), new FakeNotifier(), false),
            new MemoryPreferences(),
            journal);
        return (engine, registry, journal);
    }

    private static async Task<T> WithServer<T>(IMausEngine engine, Func<RemoteMausEngine, Task<T>> use, int? clientProcessId = null, EngineKey? clientKey = null)
    {
        var name = "MAUS-essai-" + Guid.NewGuid().ToString("N");
        var key = EngineKey.Create();
        using var stop = new CancellationTokenSource();
        var server = new EngineServer(engine, name, clientProcessId ?? Environment.ProcessId, key.Fingerprint())
        {
            // Un autre processus désigné exprès : l'essai porte alors sur la connexion, pas sur l'identité du programme.
            IdentifyClient = clientProcessId is null ? EngineClientIdentity.Check : _ => new ClientCheck(ClientIdentity.SameProgram),
        }.RunAsync(stop.Token);
        try
        {
            return await use(new RemoteMausEngine(name, Environment.ProcessId, clientKey ?? key));
        }
        finally
        {
            await stop.CancelAsync();
            await server;
        }
    }

    [Fact]
    public async Task Audit_plan_apply_and_revert_go_through_the_channel()
    {
        var (local, registry, _) = Local();
        using var _ = local;
        var progressed = new List<string>();

        await WithServer(local, async remote =>
        {
            var ping = await remote.PingAsync(CancellationToken.None);
            Assert.Equal(Environment.ProcessId, ping.ProcessId);

            var run = await remote.RunAuditAsync(new SyncProgress<ModuleResult>(r => progressed.Add(r.ModuleId)), CancellationToken.None);
            Assert.Equal(["M06"], progressed);
            Assert.Contains(run.Results.Single().Findings, f => f.Id == "M06.taskview" && f.IsChoice);

            var plan = await remote.PlanAsync(CancellationToken.None);
            Assert.True(plan.Single(c => c.Id == "M06.taskview").IsChoice);

            var applied = await remote.ApplyAsync(["M06.taskview"], new ApplyOptions { CreateRestorePoint = false }, CancellationToken.None);
            Assert.Equal(ChangeStatus.Applied, applied.Changes.Single().Status);
            Assert.Equal(0, registry.GetDword(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton"));

            var listing = await remote.BrowseJournalAsync(CancellationToken.None);
            var reverted = await remote.RevertAsync(listing.Sessions.Single().Id, null, false, CancellationToken.None);
            Assert.Contains(reverted.Entries, e => e.Status == RevertStatus.Reverted);
            Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton"));
            return true;
        });
    }

    /// <summary>Une tâche choisie, puis désactivée par un autre programme avant la correction : sa voisine presque du même nom n'est pas touchée.</summary>
    [Fact]
    public async Task A_task_already_disabled_elsewhere_never_passes_its_fix_to_another_task()
    {
        static Dictionary<string, object?> Row(string path) => new()
        {
            ["TaskPath"] = path,
            ["TaskName"] = "Agent",
            ["State"] = 3u,
            ["Triggers"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Enabled"] = true, ["UserId"] = "Bob" }) },
            ["Actions"] = new[] { new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Execute"] = @"C:\Vendor\tray.exe", ["Arguments"] = null }) },
        };
        Dictionary<string, object?>[] rows = [Row(@"\Suite A\"), Row(@"\Suite-A\")];
        var registry = new FakeRegistry();
        var tasks = new FakeScheduledTasks(rows);
        var journal = new InMemoryJournalStore();
        var audit = TestContext.Create(registry, cim: new FakeCim().Answer(Maus.Core.Modules.M12Startup.StartupAppsModule.TasksQuery, Maus.Core.Modules.M12Startup.StartupAppsModule.TaskSchedulerScope, rows), elevated: true);
        using var engine = new LocalMausEngine(
            new AuditEngine([new Maus.Core.Modules.M12Startup.StartupAppsModule(new Modules.M12Startup.FakeStartupEnvironment())]),
            () => audit,
            context => TestFixContext.Create(context, registry, journal: journal, tasks: tasks),
            new MemoryPreferences(),
            journal);
        await engine.RunAuditAsync(null, CancellationToken.None);
        var chosen = (await engine.PlanAsync(CancellationToken.None)).Single(c => c.Writes.Single().Key.Describe().Contains(@"\Suite A\", StringComparison.Ordinal));
        rows[0]["State"] = 1L;

        await engine.ApplyAsync([chosen.Id], new ApplyOptions { CreateRestorePoint = false }, CancellationToken.None);

        Assert.DoesNotContain(tasks.Calls, c => c.Path == @"\Suite-A\");
        Assert.Equal(3u, rows[1]["State"]);
    }

    /// <summary>
    /// Moteur sous un autre compte administrateur (compte standard élevé avec le mot de passe d'un autre) : les constats lus dans
    /// le profil de ce compte sont gris, jamais présentés comme ceux de l'utilisateur, dès leur arrivée ; aucune correction de
    /// profil n'est proposée ; une correction commune au PC (stratégie des Widgets) reste proposée et s'applique.
    /// </summary>
    [Fact]
    public async Task Under_another_account_profile_findings_are_set_aside_and_machine_fixes_stay()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton", 1);
        var parameters = new FakeSystemParameters { MinimizeAnimation = true };
        var journal = new InMemoryJournalStore();
        var audit = TestContext.Create(registry, parameters: parameters, elevated: true, packages: new FakePackages().Add("MicrosoftWindows.Client.WebExperience"));
        using var engine = new LocalMausEngine(
            new AuditEngine([new VisualEffectsModule()]),
            () => audit,
            context => TestFixContext.Create(context, registry, parameters, journal, new FakeSystemRestore(), new FakeNotifier(), elevatedAsAnotherUser: true),
            new MemoryPreferences(),
            journal);
        var progressed = new List<ModuleResult>();

        var run = await engine.RunAuditAsync(new SyncProgress<ModuleResult>(progressed.Add), CancellationToken.None);

        Assert.True(run.Snapshot.ElevatedAsAnotherUser);
        foreach (var findings in new[] { run.Results.Single().Findings, progressed.Single().Findings })
        {
            var taskView = findings.Single(f => f.Id == "M06.taskview");
            Assert.Equal(FindingStatus.Unknown, taskView.Status);
            Assert.False(taskView.Fixable);
            Assert.False(taskView.IsChoice);
            Assert.Null(taskView.Current);
            Assert.Contains("pas dans le vôtre", taskView.Explanation, StringComparison.Ordinal);
            Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M06.minimize-animation").Status);
            Assert.True(findings.Single(f => f.Id == "M06.widgets").IsChoice);
        }

        // Rien n'est préparé d'après un constat gris, avant même que les corrections de profil soient écartées.
        var prepared = FixEngine.Plan(new AuditEngine([new VisualEffectsModule()]), run.Results, audit).Select(c => c.Id).ToList();
        Assert.Contains("M06.widgets", prepared);
        Assert.DoesNotContain("M06.taskview", prepared);
        Assert.DoesNotContain("M06.minimize-animation", prepared);

        var plan = await engine.PlanAsync(CancellationToken.None);
        Assert.DoesNotContain(plan, c => c.IsUserScoped);
        Assert.Contains(plan, c => c.Id == "M06.widgets");

        var applied = await engine.ApplyAsync(["M06.widgets"], new ApplyOptions { CreateRestorePoint = false }, CancellationToken.None);
        Assert.Equal(ChangeStatus.Applied, applied.Changes.Single().Status);
        Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton"));
    }

    /// <summary>
    /// Même cas, pour les constats de profil que MAUS ne corrige pas : sauvegarde des fichiers, proxy, options graphiques. Un réglage déjà
    /// correct dans cet autre profil n'est pas compté comme conforme non plus. Le proxy système vaut pour tout le PC : il reste signalé.
    /// </summary>
    [Theory]
    [InlineData(false, false, FindingStatus.Unknown)]
    [InlineData(true, false, FindingStatus.Unknown)]
    [InlineData(false, true, FindingStatus.Problem)]
    [InlineData(true, true, FindingStatus.Problem)]
    public async Task Under_another_account_profile_findings_without_a_fix_are_set_aside_too(bool profileProxy, bool systemProxy, FindingStatus expected)
    {
        var pc = new Modules.M01Audit.M01Pc();
        pc.Registry.Set(RegistryHive.CurrentUser, Modules.M01Audit.M01Pc.InternetSettings, "ProxyServer", "127.0.0.1:8080")
            .Set(RegistryHive.CurrentUser, Modules.M01Audit.M01Pc.InternetSettings, "ProxyEnable", profileProxy ? 1 : 0)
            .Set(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton", 0);
        pc.Proxy.Value = systemProxy ? new WinHttpProxy(WinHttpProxyKind.Proxy, "10.0.0.1:3128") : new WinHttpProxy(WinHttpProxyKind.Direct);
        var audit = pc.CreateContext();
        var journal = new InMemoryJournalStore();

        async Task<IReadOnlyList<Finding>> RunAsync(bool another)
        {
            using var engine = new LocalMausEngine(
                new AuditEngine([pc.Module, new VisualEffectsModule(), new DisplayModule(), new BackupModule()]),
                () => audit,
                context => TestFixContext.Create(context, pc.Registry, journal: journal, elevatedAsAnotherUser: another),
                new MemoryPreferences(),
                journal);
            var run = await engine.RunAuditAsync(null, CancellationToken.None);
            return [.. run.Results.SelectMany(r => r.Findings)];
        }

        var own = await RunAsync(another: false);
        Assert.Equal(FindingStatus.Warning, own.Single(f => f.Id == "M19.personal-files").Status);
        Assert.Equal(profileProxy || systemProxy ? FindingStatus.Problem : FindingStatus.Ok, own.Single(f => f.Id == "M01.proxy").Status);
        Assert.Equal(FindingStatus.Ok, own.Single(f => f.Id == "M06.taskview").Status);

        var other = await RunAsync(another: true);
        foreach (var id in new[] { "M19.personal-files", "M14.windows-graphics-settings", "M06.taskview", "M01.winlogon", "M01.unsigned-startup" })
        {
            var finding = other.Single(f => f.Id == id);
            Assert.Equal(FindingStatus.Unknown, finding.Status);
            Assert.Null(finding.Current);
            Assert.Contains("pas dans le vôtre", finding.Explanation, StringComparison.Ordinal);
        }

        // Ce que le PC entier a de réglé reste jugé, sans rien reprendre de l'autre profil.
        Assert.Equal(own.Single(f => f.Id == "M19.restore-points").Status, other.Single(f => f.Id == "M19.restore-points").Status);
        var proxy = other.Single(f => f.Id == "M01.proxy");
        Assert.Equal(expected, proxy.Status);
        Assert.DoesNotContain("127.0.0.1", proxy.Current ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(systemProxy, proxy.Current?.Contains("10.0.0.1:3128", StringComparison.Ordinal) == true);
    }

    /// <summary>Ce qui se lance pour tout le PC et le logiciel de sauvegarde installé pour tous restent dits, sans rien prendre du profil.</summary>
    [Fact]
    public async Task Under_another_account_what_the_whole_pc_starts_is_still_reported()
    {
        const string backup = Maus.Core.Platform.InstalledPrograms.UninstallPath + @"\{logiciel}";
        var pc = new Modules.M01Audit.M01Pc();
        pc.Registry.Set(RegistryHive.LocalMachine, Modules.M01Audit.M01Pc.Winlogon, "Shell", "explorer.exe, commun.exe")
            .Set(RegistryHive.CurrentUser, Modules.M01Audit.M01Pc.Winlogon, "Shell", "profil.exe")
            .Set(RegistryHive.LocalMachine, Modules.M01Audit.M01Pc.HklmRun, "Commun", @"C:\Outils\commun.exe")
            .Set(RegistryHive.CurrentUser, Modules.M01Audit.M01Pc.HkcuRun, "Profil", @"C:\Outils\profil.exe")
            .Set(RegistryHive.LocalMachine, backup, "DisplayName", "Macrium Reflect Free Edition");
        pc.Files.AddFile(@"C:\Outils\commun.exe").AddFile(@"C:\Outils\profil.exe");
        pc.Signatures.Statuses[@"C:\Outils\commun.exe"] = Maus.Core.Modules.M01Audit.SignatureStatus.Unsigned;
        pc.Signatures.Statuses[@"C:\Outils\profil.exe"] = Maus.Core.Modules.M01Audit.SignatureStatus.Unsigned;
        var audit = pc.CreateContext();
        var journal = new InMemoryJournalStore();

        async Task<Dictionary<string, Finding>> RunAsync(bool another)
        {
            using var engine = new LocalMausEngine(
                new AuditEngine([pc.Module, new BackupModule()]),
                () => audit,
                context => TestFixContext.Create(context, pc.Registry, journal: journal, elevatedAsAnotherUser: another),
                new MemoryPreferences(),
                journal);
            var run = await engine.RunAuditAsync(null, CancellationToken.None);
            return run.Results.SelectMany(r => r.Findings).ToDictionary(f => f.Id, StringComparer.Ordinal);
        }

        var own = await RunAsync(another: false);
        Assert.Contains("profil.exe", own["M01.winlogon"].Current, StringComparison.Ordinal);
        Assert.StartsWith("2 programmes non signés", own["M01.unsigned-startup"].Current, StringComparison.Ordinal);

        var other = await RunAsync(another: true);
        Assert.Equal(FindingStatus.Problem, other["M01.winlogon"].Status);
        Assert.Equal("Shell = explorer.exe, commun.exe", other["M01.winlogon"].Current);
        Assert.StartsWith("1 programme non signé : Commun", other["M01.unsigned-startup"].Current, StringComparison.Ordinal);
        Assert.DoesNotContain("Profil", other["M01.unsigned-startup"].Current, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Info, other["M19.personal-files"].Status);
        Assert.Contains("Macrium Reflect", other["M19.personal-files"].Current, StringComparison.Ordinal);
    }

    /// <summary>Ouverture de session changée pour tout le PC et dans le profil : la correction de tout le PC reste proposée, sans toucher au profil.</summary>
    [Fact]
    public async Task Under_another_account_the_whole_pc_part_of_the_sign_in_fix_stays_and_applies()
    {
        const string winlogon = Modules.M01Audit.M01Pc.Winlogon;
        var pc = new Modules.M01Audit.M01Pc();
        pc.Registry.Set(RegistryHive.LocalMachine, winlogon, "Shell", "explorer.exe, commun.exe")
            .Set(RegistryHive.CurrentUser, winlogon, "Shell", "profil.exe");
        var audit = pc.CreateContext();

        using (var own = EngineFor(audit, pc.Registry, another: false, pc.Module))
        {
            await own.RunAuditAsync(null, CancellationToken.None);
            var both = (await own.PlanAsync(CancellationToken.None)).Where(c => (c.FindingId ?? c.Id) == "M01.winlogon").Select(c => c.Id);
            Assert.Equal(["M01.winlogon", "M01.winlogon.profile"], both);
        }

        using var engine = EngineFor(audit, pc.Registry, another: true, pc.Module);
        var run = await engine.RunAuditAsync(null, CancellationToken.None);
        var finding = run.Results.Single().Findings.Single(f => f.Id == "M01.winlogon");
        Assert.Equal(FindingStatus.Problem, finding.Status);
        Assert.Contains("MAUS peut faire ce changement pour vous.", finding.Advice, StringComparison.Ordinal);

        var plan = await engine.PlanAsync(CancellationToken.None);
        Assert.Equal("M01.winlogon", plan.Single(c => (c.FindingId ?? c.Id) == "M01.winlogon").Id);
        var applied = await engine.ApplyAsync(["M01.winlogon"], new ApplyOptions { CreateRestorePoint = false }, CancellationToken.None);
        Assert.Equal(ChangeStatus.Applied, applied.Changes.Single().Status);
        Assert.Equal("explorer.exe", pc.Registry.GetString(RegistryHive.LocalMachine, winlogon, "Shell"));
        Assert.Equal("profil.exe", pc.Registry.GetString(RegistryHive.CurrentUser, winlogon, "Shell"));

        // Le constat devient gris, car il dépend aussi du profil de l'autre compte : la correction attend l'ouverture de session.
        var after = await engine.RunAuditAsync(null, CancellationToken.None);
        Assert.Equal(FindingStatus.Unknown, after.Results.Single().Findings.Single(f => f.Id == "M01.winlogon").Status);
        var verified = FixVerification.CompareWithAudit(plan, applied, after.Results, audit.Windows).Single();
        Assert.Equal((EffectCheck.PendingRestart, "Appliqué : effet à la prochaine ouverture de session."), (verified.Check, verified.Message));
    }

    /// <summary>Ouverture de session remise pour tout le PC, encore changée dans le profil : la première correction est toujours en place.</summary>
    [Fact]
    public async Task The_sign_in_fix_of_the_whole_pc_stays_in_place_while_only_the_profile_deviates()
    {
        const string winlogon = Modules.M01Audit.M01Pc.Winlogon;
        var pc = new Modules.M01Audit.M01Pc();
        pc.Registry.Set(RegistryHive.LocalMachine, winlogon, "Shell", "explorer.exe, commun.exe")
            .Set(RegistryHive.CurrentUser, winlogon, "Shell", "profil.exe");
        using var engine = EngineFor(pc.CreateContext(), pc.Registry, another: false, pc.Module);
        await engine.RunAuditAsync(null, CancellationToken.None);
        var applied = await engine.ApplyAsync(["M01.winlogon"], new ApplyOptions { CreateRestorePoint = false }, CancellationToken.None);

        var after = await engine.RunAuditAsync(null, CancellationToken.None);
        var plan = await engine.PlanAsync(CancellationToken.None);
        var audited = applied.Session!.Entries.Max(e => e.AppliedAt ?? applied.Session.CreatedAt).AddMinutes(1);
        var snapshot = new Maus.Core.Reporting.AuditSnapshot(audited, "26200.1000", 80,
            [.. after.Results.SelectMany(r => r.Findings.Select(f => new Maus.Core.Reporting.SnapshotFinding(f.Id, r.ModuleId, f.Title, f.Status)))]);

        Assert.Equal(FindingStatus.Problem, after.Results.Single().Findings.Single(f => f.Id == "M01.winlogon").Status);
        var fix = Assert.Single(Maus.Core.Follow.WindowsUndid.Compare([applied.Session], snapshot, plan, null, null).Fixes);
        Assert.Equal(("M01.winlogon", Maus.Core.Follow.FixHoldState.InPlace), (fix.ChangeId, fix.State));
    }

    /// <summary>
    /// Confidentialité, effets visuels et Game Bar : un réglage conforme ou sans correction, lu dans le profil d'un autre compte, n'est pas
    /// jugé. Pour son propre compte, rien ne change.
    /// </summary>
    [Fact]
    public async Task Under_another_account_a_correct_setting_of_its_profile_is_not_judged()
    {
        const RegistryHive user = RegistryHive.CurrentUser;
        var registry = new FakeRegistry()
            .Set(user, PrivacyKeys.SiufRules, "NumberOfSIUFInPeriod", 0)
            .Set(user, PrivacyKeys.PrivacyUser, "TailoredExperiencesWithDiagnosticDataEnabled", 0)
            .Set(user, PrivacyKeys.AdvertisingUser, "Enabled", 0)
            .Set(user, PrivacyKeys.ExplorerAdvanced, "Start_IrisRecommendations", 5)
            .Set(user, PrivacyKeys.SearchUser, "BingSearchEnabled", 0)
            .Set(user, PrivacyKeys.SearchSettingsUser, "IsDynamicSearchBoxEnabled", 0)
            .Set(user, Advanced, "TaskbarDa", 0)
            .Set(user, GameBarKeys.GameBarUser, "UseNexusForGameBarEnabled", 0)
            .Set(user, GameBarKeys.GameConfigStore, "GameDVR_Enabled", 0)
            .Set(user, GameBarKeys.GameDvrUser, "AppCaptureEnabled", 0);
        foreach (var name in PrivacyRegistryChecks.SettingsSuggestionValues.Concat(PrivacyRegistryChecks.TipsAndSilentAppsValues).Concat(PrivacyRegistryChecks.LockScreenTipsValues))
        {
            registry.Set(user, PrivacyKeys.ContentDelivery, name, 0);
        }

        var parameters = new FakeSystemParameters { MinimizeAnimation = false };
        parameters.Values[SpiGet.MenuAnimation] = false;
        var audit = TestContext.Create(registry, parameters: parameters, packages: new FakePackages()
            .Add("MicrosoftWindows.Client.WebExperience").Add(GameBarKeys.GameBarPackage));

        var own = await FindingsAsync(audit, registry, another: false, new PrivacyModule(), new VisualEffectsModule(), new GameBarModule());
        var other = await FindingsAsync(audit, registry, another: true, new PrivacyModule(), new VisualEffectsModule(), new GameBarModule());

        foreach (var id in new[]
        {
            "M04.feedback-frequency", "M04.tailored-experiences", "M04.advertising-id", "M04.settings-suggestions", "M04.tips-silent-apps",
            "M04.lockscreen-tips", "M04.start-recommendations", "M04.web-search", "M04.search-highlights", "M04.copilot",
            "M06.widgets", "M06.minimize-animation", "M06.menu-animation",
            "M07.background-recording", "M07.game-mode", "M07.gamebar-package", "M07.captures", "M07.controller-button", "M07.profile",
        })
        {
            Assert.True(own[id].Status is FindingStatus.Ok or FindingStatus.Info, $"{id} : {own[id].Status}");
            Assert.NotNull(own[id].Current);
            Assert.True(other[id].Status == FindingStatus.Unknown, $"{id} : {other[id].Status}");
            Assert.Null(other[id].Current);
            Assert.Contains("pas dans le vôtre", other[id].Explanation, StringComparison.Ordinal);
        }

        // Lus pour tout le PC : les mêmes constats dans les deux cas.
        foreach (var id in new[] { "M04.diagnostic-data", "M04.diagnostic-logs", "M04.activity-history", "M04.recall", "M04.error-reporting", "M07.gamedvr-policy" })
        {
            Assert.Equal((own[id].Status, own[id].Current, own[id].Explanation), (other[id].Status, other[id].Current, other[id].Explanation));
        }
    }

    /// <summary>Une stratégie posée pour tout le PC décide pour tous les comptes : le constat reste jugé.</summary>
    [Fact]
    public async Task Under_another_account_a_policy_for_the_whole_pc_is_still_judged()
    {
        const RegistryHive machine = RegistryHive.LocalMachine;
        var registry = new FakeRegistry()
            .Set(machine, PrivacyKeys.DataCollectionPolicy, "DoNotShowFeedbackNotifications", 1)
            .Set(machine, PrivacyKeys.AdvertisingPolicy, "DisabledByGroupPolicy", 1)
            .Set(machine, PrivacyKeys.ExplorerPolicy, "HideRecommendedSection", 1)
            .Set(machine, PrivacyKeys.ExplorerPolicy, "DisableSearchBoxSuggestions", 1)
            .Set(machine, PrivacyKeys.SearchPolicy, "EnableDynamicContentInWSB", 0)
            .Set(machine, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0);
        var audit = TestContext.Create(registry);

        var own = await FindingsAsync(audit, registry, another: false, new PrivacyModule(), new VisualEffectsModule());
        var other = await FindingsAsync(audit, registry, another: true, new PrivacyModule(), new VisualEffectsModule());

        foreach (var id in new[] { "M04.feedback-frequency", "M04.advertising-id", "M04.start-recommendations", "M04.search-highlights" })
        {
            Assert.Equal(FindingStatus.Ok, own[id].Status);
            Assert.Equal((own[id].Status, own[id].Current), (other[id].Status, other[id].Current));
        }

        // Stratégie dont l'effet n'est pas garanti : la même information pour tous les comptes.
        Assert.Equal(FindingStatus.Info, own["M04.web-search"].Status);
        Assert.Equal((own["M04.web-search"].Status, own["M04.web-search"].Current), (other["M04.web-search"].Status, other["M04.web-search"].Current));

        // Le paquet manque dans le seul compte lu : la stratégie, elle, coupe les Widgets pour tous.
        Assert.Equal((FindingStatus.Ok, "non installés"), (own["M06.widgets"].Status, own["M06.widgets"].Current));
        Assert.Equal((FindingStatus.Ok, "désactivés"), (other["M06.widgets"].Status, other["M06.widgets"].Current));
    }

    /// <summary>Sur Famille, MAUS ne pose pas la stratégie des Widgets : le bouton lu dans le profil d'un autre compte ne dit rien du vôtre.</summary>
    [Fact]
    public async Task Under_another_account_widgets_without_a_fix_for_the_whole_pc_are_set_aside()
    {
        var registry = new FakeRegistry();
        var audit = TestContext.Create(registry, windows: new WindowsInfo("Windows 11 Famille", "Core", "25H2", 26200, 1000),
            packages: new FakePackages().Add("MicrosoftWindows.Client.WebExperience"));

        Assert.True((await FindingsAsync(audit, registry, another: false, new VisualEffectsModule()))["M06.widgets"].IsChoice);
        Assert.Equal(FindingStatus.Unknown, (await FindingsAsync(audit, registry, another: true, new VisualEffectsModule()))["M06.widgets"].Status);
    }

    /// <summary>Widgets actifs dans le profil lu, sans stratégie : sous un autre compte, seul l'état de tout le PC est dit, et une marque « voulu » vaut toujours.</summary>
    [Fact]
    public async Task Under_another_account_widgets_say_only_what_is_known_for_the_whole_pc()
    {
        var registry = new FakeRegistry();
        var audit = TestContext.Create(registry, packages: new FakePackages().Add("MicrosoftWindows.Client.WebExperience"));

        var own = (await FindingsAsync(audit, registry, another: false, new VisualEffectsModule()))["M06.widgets"];
        var other = (await FindingsAsync(audit, registry, another: true, new VisualEffectsModule()))["M06.widgets"];
        Assert.Equal((true, "actifs", true), (own.IsChoice, own.Current, own.Fixable));
        Assert.DoesNotContain("autre compte", own.Explanation, StringComparison.Ordinal);
        Assert.Equal((true, "non coupés pour tout le PC", true), (other.IsChoice, other.Current, other.Fixable));
        Assert.Contains("il n'a pas lu le bouton des Widgets de votre profil", other.Explanation, StringComparison.Ordinal);

        var marked = audit.WithPreferences(Maus.Core.Preferences.UserPreferences.Default.Acknowledge(own, DateTimeOffset.UnixEpoch));
        foreach (var another in new[] { false, true })
        {
            var finding = (await FindingsAsync(marked, registry, another, new VisualEffectsModule()))["M06.widgets"];
            Assert.Equal((FindingStatus.Info, (FindingStatus?)FindingStatus.Improvable), (finding.Status, finding.AcknowledgedFrom));
        }
    }

    /// <summary>Instantanés de Recall bloqués dans le seul profil lu : pour les autres comptes, Recall est installé et son blocage reste proposé.</summary>
    [Fact]
    public async Task Under_another_account_recall_blocked_in_that_profile_only_is_described_for_the_whole_pc()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, PrivacyKeys.WindowsAiPolicy, "DisableAIDataAnalysis", 1);
        var cim = new FakeCim().Answer(PrivacyKeys.RecallQuery, new Dictionary<string, object?> { ["Name"] = "Recall", ["InstallState"] = PrivacySystemChecks.FeatureEnabled });
        var audit = TestContext.Create(registry, cim);

        Assert.Equal(FindingStatus.Ok, (await FindingsAsync(audit, registry, another: false, new PrivacyModule()))["M04.recall"].Status);

        using var engine = EngineFor(audit, registry, another: true, new PrivacyModule());
        var run = await engine.RunAuditAsync(null, CancellationToken.None);
        var recall = run.Results.Single().Findings.Single(f => f.Id == "M04.recall");
        Assert.Equal((FindingStatus.Info, "installé, activation au choix"), (recall.Status, recall.Current));
        Assert.Contains("MAUS peut aussi le faire pour vous", recall.Advice, StringComparison.Ordinal);
        Assert.Contains(await engine.PlanAsync(CancellationToken.None), c => c.Id == "M04.recall" && !c.Recommended);
    }

    /// <summary>Profil de jeu : ce qui dépend des applications du compte est mis à part ; le processeur et le choix de l'utilisateur valent pour tout le PC.</summary>
    [Fact]
    public async Task Under_another_account_the_gaming_profile_keeps_only_what_the_whole_pc_says()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, GameBarKeys.GameDvrPolicy, "AllowGameDVR", 0);
        var packages = new FakePackages().Add(GameBarKeys.XboxAppPackage);
        var audit = TestContext.Create(registry, packages: packages);

        Assert.Equal(FindingStatus.Improvable, (await FindingsAsync(audit, registry, another: false, new GameBarModule()))["M07.gamedvr-policy"].Status);
        var other = await FindingsAsync(audit, registry, another: true, new GameBarModule());
        Assert.Equal((FindingStatus.Info, "enregistrement interdit (0)"), (other["M07.gamedvr-policy"].Status, other["M07.gamedvr-policy"].Current));
        Assert.Equal(FindingStatus.Unknown, other["M07.profile"].Status);

        // Aucune app Xbox dans l'autre compte : le verrou de tout le PC, prévu pour qui ne s'en sert pas, n'est pas proposé d'après lui.
        var free = new FakeRegistry();
        var noXbox = TestContext.Create(free, packages: new FakePackages().Add(GameBarKeys.GameBarPackage));
        foreach (var another in new[] { false, true })
        {
            using var engine = EngineFor(noXbox, free, another, new GameBarModule());
            await engine.RunAuditAsync(null, CancellationToken.None);
            Assert.Equal(!another, (await engine.PlanAsync(CancellationToken.None)).Any(c => c.Id == "M07.gamedvr-policy"));
        }

        var x3d = TestContext.Create(registry, packages: packages, hardware: new HardwareProfile
        {
            FormFactor = FormFactor.Desktop,
            Cpu = new CpuInfo("AMD Ryzen 9 7950X3D 16-Core Processor", HardwareVendor.Amd, 16, 32),
        });
        var onX3D = await FindingsAsync(x3d, registry, another: true, new GameBarModule());
        Assert.Equal("Profil 3 : Ryzen X3D à deux CCD", onX3D["M07.profile"].Current);
        Assert.EndsWith("; Game Bar : inconnue ; Mode Jeu : inconnu", onX3D["M07.x3d-vcache"].Current, StringComparison.Ordinal);
        Assert.StartsWith("Recommandé : garder la Game Bar", onX3D["M07.x3d-vcache"].Advice, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Warning, onX3D["M07.gamedvr-policy"].Status);
    }

    /// <summary>Programmes au démarrage : ceux du profil de l'autre compte ne sont pas jugés ; ceux de tout le PC restent jugés et comptés.</summary>
    [Fact]
    public async Task Under_another_account_startup_programs_of_its_profile_are_set_aside()
    {
        const string app = @"C:\Outils\app.exe";
        const string family = StartupAppsModule.StoreTasksPath + @"\Editeur.App_8wekyb3d8bbwe\Demarrage";
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, StartupAppsModule.RunPath, "Profil", app)
            .Set(RegistryHive.CurrentUser, StartupAppsModule.RunOncePath, "Unique", app)
            .Set(RegistryHive.CurrentUser, StartupAppsModule.ApprovedPath + @"\Run", "Profil", new byte[] { 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })
            .Set(RegistryHive.CurrentUser, family, "State", 2)
            .Set(RegistryHive.LocalMachine, StartupAppsModule.RunPath, "Commun", app);
        var files = new FakeFiles().AddFile(app).SetVersionInfo(app, "Éditeur");
        var audit = TestContext.Create(registry, files: files);
        var module = new StartupAppsModule(new Modules.M12Startup.FakeStartupEnvironment());
        var fromProfile = new[] { "M12.hkcu-run-", "M12.hkcu-runonce-", "M12.store-" };

        var own = await FindingsAsync(audit, registry, another: false, module);
        Assert.StartsWith("2 lancements actifs sur 4,", own["M12.summary"].Current, StringComparison.Ordinal);
        Assert.DoesNotContain("autre compte", own["M12.summary"].Explanation, StringComparison.Ordinal);
        Assert.All(fromProfile, prefix => Assert.NotNull(own.Values.Single(f => f.Id.StartsWith(prefix, StringComparison.Ordinal)).Current));

        var other = await FindingsAsync(audit, registry, another: true, module);
        Assert.StartsWith("1 lancement actif sur 1,", other["M12.summary"].Current, StringComparison.Ordinal);
        Assert.Contains("MAUS tourne sous un autre compte", other["M12.summary"].Explanation, StringComparison.Ordinal);
        Assert.All(fromProfile, prefix => Assert.Equal(FindingStatus.Unknown, other.Values.Single(f => f.Id.StartsWith(prefix, StringComparison.Ordinal)).Status));
        Assert.Equal(own["M12.hklm-run-commun"].Current, other["M12.hklm-run-commun"].Current);

        // Rien pour tout le PC : il n'y a rien à compter.
        var empty = TestContext.Create(files: files);
        Assert.Equal(FindingStatus.Unknown, (await FindingsAsync(empty, new FakeRegistry(), another: true, module))["M12.summary"].Status);
    }

    private static LocalMausEngine EngineFor(AuditContext audit, FakeRegistry registry, bool another, params IAuditModule[] modules)
    {
        var journal = new InMemoryJournalStore();
        return new LocalMausEngine(
            new AuditEngine(modules),
            () => audit,
            context => TestFixContext.Create(context, registry, journal: journal, elevatedAsAnotherUser: another),
            new MemoryPreferences(),
            journal);
    }

    private static async Task<Dictionary<string, Finding>> FindingsAsync(AuditContext audit, FakeRegistry registry, bool another, params IAuditModule[] modules)
    {
        using var engine = EngineFor(audit, registry, another, modules);
        var run = await engine.RunAuditAsync(null, CancellationToken.None);
        Assert.All(run.Results, r => Assert.Null(r.Error));
        return run.Results.SelectMany(r => r.Findings).ToDictionary(f => f.Id, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Unknown_changes_are_ignored_and_bad_identifiers_or_operations_are_refused()
    {
        var (local, registry, _) = Local();
        using var _ = local;

        await WithServer(local, async remote =>
        {
            await remote.RunAuditAsync(null, CancellationToken.None);

            // Le moteur reprend les corrections dans son propre plan : un identifiant qu'il ne propose pas n'écrit rien.
            var applied = await remote.ApplyAsync(["M06.inventee"], new ApplyOptions { CreateRestorePoint = false }, CancellationToken.None);
            Assert.Empty(applied.Changes);
            Assert.Contains("ne propose plus celles que vous avez choisies", applied.BlockedReason, StringComparison.Ordinal);
            Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton"));

            await Assert.ThrowsAsync<EngineException>(() => remote.LoadSessionAsync(@"..\..\Windows\win.ini", CancellationToken.None));
            return true;
        });
    }

    [Fact]
    public async Task Preferences_are_read_and_saved_by_the_engine()
    {
        var (local, _, _) = Local();
        using var _ = local;

        await WithServer(local, async remote =>
        {
            var store = new EnginePreferencesStore(remote);
            store.Update(p => p with { GameBarProfile = 2 });
            Assert.Equal(2, store.Load().GameBarProfile);
            return true;
        });
    }

    [Fact]
    public async Task A_connection_from_another_process_is_refused()
    {
        var (local, _, _) = Local();
        using var _ = local;

        // Le moteur attend un autre processus que celui des tests : il ferme la connexion sans répondre.
        await WithServer(local, async remote =>
        {
            await Assert.ThrowsAsync<EngineException>(() => remote.PingAsync(CancellationToken.None));
            return true;
        }, clientProcessId: 4);
    }

    [Fact]
    public async Task The_client_refuses_a_channel_held_by_another_process()
    {
        var (local, _, _) = Local();
        using var _ = local;
        var name = "MAUS-essai-" + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource();
        var key = EngineKey.Create();
        var server = new EngineServer(local, name, Environment.ProcessId, key.Fingerprint()).RunAsync(stop.Token);

        // L'interface attend le moteur qu'elle a lancé (autre identifiant) : elle ne se sert pas de ce canal.
        var remote = new RemoteMausEngine(name, serverProcessId: 4, key);
        await Assert.ThrowsAsync<EngineException>(() => remote.PingAsync(CancellationToken.None));

        await stop.CancelAsync();
        await server;
    }

    [Fact]
    public async Task A_client_without_the_engine_key_is_refused()
    {
        var (local, _, _) = Local();
        using var _ = local;

        // Bon processus, mauvaise clé : son empreinte n'est pas celle que le moteur a reçue à son lancement.
        await WithServer(local, async remote =>
        {
            await Assert.ThrowsAsync<EngineException>(() => remote.PingAsync(CancellationToken.None));
            return true;
        }, clientKey: EngineKey.Create());
    }

    [Fact]
    public async Task The_engine_accepts_only_the_key_whose_fingerprint_it_received_at_launch()
    {
        var (local, _, _) = Local();
        using var _ = local;
        var name = "MAUS-essai-" + Guid.NewGuid().ToString("N");
        var key = EngineKey.Create();
        using var stop = new CancellationTokenSource();
        var server = new EngineServer(local, name, Environment.ProcessId, key.Fingerprint()).RunAsync(stop.Token);
        try
        {
            var ping = key.SignRequest(JsonSerializer.SerializeToUtf8Bytes(new EngineRequest("ping", "fr", Sequence: 1), EngineProtocol.Json));

            // Avant la présentation de la clé, même une demande bien signée est refusée.
            Assert.Null(await RawCallAsync(name, ping));

            // Une autre clé que celle de l'empreinte reçue au lancement est refusée ; la bonne est acceptée.
            Assert.Null(await RawCallAsync(name, EngineKey.Create().Introduction()));
            var welcome = await RawCallAsync(name, key.Introduction());
            Assert.NotNull(welcome);
            Assert.True(key.VerifyResponse(0, welcome));
            Assert.NotNull(await RawCallAsync(name, ping));
        }
        finally
        {
            await stop.CancelAsync();
            await server;
        }
    }

    [Fact]
    public async Task A_replayed_or_modified_request_is_refused_and_answers_are_bound_to_their_request()
    {
        var (local, _, _) = Local();
        using var _ = local;
        var name = "MAUS-essai-" + Guid.NewGuid().ToString("N");
        var key = EngineKey.Create();
        using var stop = new CancellationTokenSource();
        var server = new EngineServer(local, name, Environment.ProcessId, key.Fingerprint()).RunAsync(stop.Token);
        try
        {
            Assert.NotNull(await RawCallAsync(name, key.Introduction()));
            var ping = key.SignRequest(JsonSerializer.SerializeToUtf8Bytes(new EngineRequest("ping", "fr", Sequence: 1), EngineProtocol.Json));

            // Première fois : servie, et la réponse est signée pour la demande n° 1 seulement.
            var answer = await RawCallAsync(name, ping);
            Assert.NotNull(answer);
            Assert.True(key.VerifyResponse(1, answer));
            Assert.False(key.VerifyResponse(2, answer));

            // Même message renvoyé tel quel : refusé sans réponse.
            Assert.Null(await RawCallAsync(name, ping));

            // Texte modifié après la signature (autre numéro) : refusé sans réponse.
            var modified = ping with { Body = JsonSerializer.SerializeToUtf8Bytes(new EngineRequest("ping", "fr", Sequence: 2), EngineProtocol.Json) };
            Assert.NotEqual(ping.Body, modified.Body);
            Assert.Null(await RawCallAsync(name, modified));

            // Nouveau numéro, bien signé : servi (deux refus seulement, sous le seuil d'arrêt par sécurité).
            var next = key.SignRequest(JsonSerializer.SerializeToUtf8Bytes(new EngineRequest("ping", "fr", Sequence: 2), EngineProtocol.Json));
            Assert.NotNull(await RawCallAsync(name, next));
        }
        finally
        {
            await stop.CancelAsync();
            await server;
        }
    }

    [Fact]
    public async Task After_three_refused_connections_the_engine_stops_by_itself_and_says_why()
    {
        var (local, _, _) = Local();
        using var _ = local;
        var name = "MAUS-essai-" + Guid.NewGuid().ToString("N");
        var key = EngineKey.Create();

        // Le moteur attend un autre processus que celui des tests : chaque connexion est refusée. L'identité du programme
        // désigné est tenue pour bonne, pour que l'essai porte sur les connexions.
        var engine = new EngineServer(local, name, clientProcessId: 4, key.Fingerprint()) { IdentifyClient = _ => new ClientCheck(ClientIdentity.SameProgram) };
        var server = engine.RunAsync(CancellationToken.None);
        for (var attempt = 1; attempt <= EngineServer.MaxRefusals; attempt++)
        {
            Assert.False(engine.StoppedForSecurity);
            Assert.Null(await RawCallAsync(name, key.Introduction()));
        }

        var stopped = await Task.WhenAny(server, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(server, stopped);
        Assert.True(engine.StoppedForSecurity);
    }

    /// <summary>Envoie un message brut au moteur et lit sa première réponse, ou <c>null</c> s'il ferme sans répondre.</summary>
    private static async Task<SignedMessage?> RawCallAsync(string name, SignedMessage message)
    {
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        try
        {
            await EngineProtocol.WriteAsync(pipe, message, CancellationToken.None);
            return await EngineProtocol.ReadAsync(pipe, CancellationToken.None);
        }
        catch (IOException)
        {
            // Le moteur a déjà fermé la connexion (refus avant même de lire) : aucune réponse.
            return null;
        }
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private sealed class MemoryPreferences : IPreferencesStore
    {
        private UserPreferences _value = UserPreferences.Default;

        public UserPreferences Load() => _value;

        public void Save(UserPreferences preferences) => _value = preferences;
    }
}
