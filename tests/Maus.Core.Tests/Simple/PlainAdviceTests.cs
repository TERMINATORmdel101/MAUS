using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Localization;
using Maus.Core.Modules.M02Repair;
using Maus.Core.Modules.M04Privacy;
using Maus.Core.Modules.M05Power;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Modules.M07GameBar;
using Maus.Core.Modules.M09Gpu;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Modules.M13Security;
using Maus.Core.Modules.M19Backup;
using Maus.Core.Modules.M20Software;
using Maus.Core.Platform;
using Maus.Core.Simple;
using Maus.Core.Tests.Localization;
using Maus.Core.Tests.Modules.M01Audit;
using Maus.Core.Tests.Modules.M05Power;
using Maus.Core.Tests.Modules.M12Startup;
using Microsoft.Win32;

namespace Maus.Core.Tests.Simple;

/// <summary>
/// Un conseil dit en français simple ce que la personne obtient. Le nom technique reste ailleurs sur la carte, pour un technicien, et
/// MAUS n'annonce qu'il peut faire le changement que là où il a une correction à proposer.
/// </summary>
public class PlainAdviceTests
{
    private const string Offer = "MAUS peut faire ce changement pour vous.";
    private const string PolicyOffer = "Retirer ce réglage : MAUS peut le faire pour vous.";
    private const RegistryHive Hklm = RegistryHive.LocalMachine;

    public static TheoryData<string> Scenarios => [.. FixableScenarios.All.Keys];

    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task Advice_never_names_the_values_the_fix_writes_and_offers_only_a_real_fix(string scenario)
    {
        var (module, context) = FixableScenarios.All[scenario]();
        var findings = await module.DetectAsync(context, CancellationToken.None);
        var plan = module.Plan(context, findings);

        foreach (var finding in findings.Where(f => f.Advice is not null))
        {
            var changes = plan.Where(c => (c.FindingId ?? c.Id) == finding.Id).ToList();
            foreach (var name in changes.SelectMany(c => c.Writes).Select(w => w.Key.Name).OfType<string>().Where(n => n.Length > 5))
            {
                Assert.DoesNotContain(name, finding.Advice, StringComparison.Ordinal);
            }

            Assert.False((finding.Advice!.Contains(Offer, StringComparison.Ordinal) || finding.Advice.Contains(PolicyOffer, StringComparison.Ordinal)) && changes.Count == 0, $"{finding.Id} : aucune correction derrière ce conseil.");
        }
    }

    /// <summary>
    /// La description et « À savoir » suivent la même règle : le nom reste dans « Plus de détails », qui montre chaque valeur écrite. Le
    /// Module 12 est à part : la valeur y porte le nom du programme.
    /// </summary>
    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task Description_and_risk_of_a_fix_never_name_the_values_it_writes(string scenario)
    {
        var (module, context) = FixableScenarios.All[scenario]();
        var plan = module.Plan(context, await module.DetectAsync(context, CancellationToken.None));

        foreach (var change in plan.Where(c => c.ModuleId != "M12"))
        {
            foreach (var name in change.Writes.Select(w => w.Key.Name).OfType<string>().Where(n => n.Length > 5))
            {
                Assert.DoesNotContain(name, change.Description + " " + change.Risk, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// « Réparer » et « Optimiser » n'ouvrent qu'une feuille, la seule confirmation : chaque correction qui peut y être dit ce qu'elle
    /// apporte. « Gain : » est écrit devant, là comme sur la page Corrections : le texte ne répète ni ce mot, ni les deux-points.
    /// </summary>
    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task A_fix_of_the_confirmation_sheet_says_what_it_brings(string scenario)
    {
        var (module, context) = FixableScenarios.All[scenario]();

        // Le profil de jeu choisi par la personne amène sur la feuille des corrections qui restent sinon au choix.
        foreach (var game in new int?[] { null, 1, 2, 3 })
        {
            var choosing = context.WithPreferences(context.Preferences with { GameBarProfile = game });
            var plan = module.Plan(choosing, await module.DetectAsync(choosing, CancellationToken.None));

            Assert.All(plan.Where(FixProfile.Recommended.Selects), c => Assert.False(string.IsNullOrWhiteSpace(c.Gain), $"{c.Id} : aucun gain écrit."));
            Assert.All(plan.Where(c => c.Gain is not null), c => Assert.False(
                c.Gain!.StartsWith("Gain", StringComparison.OrdinalIgnoreCase) || c.Gain.Contains(" : ", StringComparison.Ordinal), $"{c.Id} se lirait « Gain : {c.Gain} »"));
        }
    }

    [Theory]
    [InlineData("M01.defender-policy", "DisableAntiSpyware")]
    [InlineData("M01.smartscreen", "EnableSmartScreen, ShellSmartScreenLevel")]
    [InlineData("M01.wu-auto-update", "NoAutoUpdate")]
    [InlineData("M01.wu-target-version", "TargetReleaseVersion, TargetReleaseVersionInfo, ProductVersion")]
    public async Task The_first_sentence_about_an_imposed_setting_says_who_can_remove_it(string id, string names)
    {
        var (module, context) = FixableScenarios.All["m01-debloque"]();

        var finding = (await module.DetectAsync(context, CancellationToken.None)).Single(f => f.Id == id);
        var withoutRights = (await module.DetectAsync(context with { IsElevated = false }, CancellationToken.None)).Single(f => f.Id == id);

        // La carte de l'accueil simple ne montre que cette phrase.
        Assert.Equal(PolicyOffer, Maus.Core.Simple.SimpleVerdict.FirstSentence(finding.Advice!));
        Assert.EndsWith("une fois l'audit relancé avec les droits administrateur.", Maus.Core.Simple.SimpleVerdict.FirstSentence(withoutRights.Advice!), StringComparison.Ordinal);
        Assert.Contains(" Une fois ce réglage retiré, ", finding.Advice, StringComparison.Ordinal);
        Assert.Contains(names, finding.Explanation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("M01.uac", "EnableLUA")]
    [InlineData("M01.uac-prompt", "ConsentPromptBehaviorAdmin, PromptOnSecureDesktop")]
    [InlineData("M01.wu-server", "WUServer, WUStatusServer, DoNotConnectToWindowsUpdateInternetLocations, UseWUServer")]
    [InlineData("M01.wu-pause", "PauseUpdatesExpiryTime")]
    [InlineData("M01.ifeo-debugger", "Debugger")]
    [InlineData("M01.winlogon", "Userinit")]
    [InlineData("M01.appinit", "AppInit_DLLs")]
    public async Task Module_1_offers_the_fix_and_keeps_the_technical_name_in_the_explanation(string id, string names)
    {
        var (module, context) = FixableScenarios.All["m01-debloque"]();

        var finding = (await module.DetectAsync(context, CancellationToken.None)).Single(f => f.Id == id);

        Assert.EndsWith(" " + Offer, finding.Advice, StringComparison.Ordinal);
        Assert.Contains(names, finding.Explanation, StringComparison.Ordinal);
    }

    /// <summary>PC géré, ou gestion illisible : MAUS n'y corrige rien, aucun conseil ne le laisse croire.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task No_advice_offers_a_fix_where_maus_changes_nothing(bool managed, bool unknown)
    {
        var pc = new M01Pc { HardwareManaged = managed, ManagementUnknown = unknown };
        pc.Registry
            .Set(Hklm, M01Pc.UacKey, "EnableLUA", 0)
            .Set(Hklm, M01Pc.UacKey, "PromptOnSecureDesktop", 0)
            .Set(Hklm, M01Pc.AppInit, "AppInit_DLLs", @"C:\ProgramData\x\old.dll")
            .Set(Hklm, M01Pc.UxSettings, "FlightSettingsMaxPauseDays", 3650);

        var findings = await pc.RunAsync();

        Assert.Equal(FindingStatus.Problem, findings.Single(f => f.Id == "M01.uac").Status);
        Assert.StartsWith("Réactiver l'UAC", findings.Single(f => f.Id == "M01.uac").Advice, StringComparison.Ordinal);
        Assert.DoesNotContain(findings, f => f.Advice?.Contains(Offer, StringComparison.Ordinal) == true);
    }

    /// <summary>Même règle pour chaque module qui corrige, sur des PC qui ont tous quelque chose à corriger.</summary>
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    public async Task No_module_promises_a_fix_where_maus_changes_nothing(bool managed, bool unknown, bool elevated)
    {
        foreach (var (id, advice) in await AdvicesAsync(hardware => hardware with { IsManaged = managed, ManagementUnknown = unknown }, elevated))
        {
            Assert.False(advice.Contains("MAUS peut", StringComparison.Ordinal) || advice.Contains("MAUS pourra", StringComparison.Ordinal) || advice.Contains("Corrections", StringComparison.Ordinal), $"{id} : {advice}");
        }
    }

    /// <summary>
    /// Sur un PC que MAUS corrige : sans droits, chaque conseil qui annonce une correction dit qu'ils manquent ; et la page Corrections n'est
    /// jamais nommée sans le chemin depuis l'accueil simple.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_advice_that_offers_a_fix_says_how_to_reach_it(bool elevated)
    {
        var advices = await AdvicesAsync(hardware => hardware, elevated);

        foreach (var (id, advice) in advices.Concat(await ToolAdvicesAsync()))
        {
            Assert.True(!advice.Contains("Corrections", StringComparison.Ordinal) || advice.Contains("Sur l'accueil simple, cliquez d'abord sur « Plus d'outils » ou sur « Voir tout le détail », selon le bouton affiché.", StringComparison.Ordinal), $"{id} : {advice}");
        }

        foreach (var id in new[] { "M01.firewall", "M05.laptop-choice", "M06.windows-defaults", "M07.profile", "M07.x3d-vcache", "M09.windows-update-drivers", "M12.summary", "M12.logon-tasks", "M19.restore-points" })
        {
            var offers = advices.Where(a => a.Id == id && (a.Advice.Contains("MAUS peut", StringComparison.Ordinal) || a.Advice.Contains("Corrections", StringComparison.Ordinal))).ToList();
            Assert.NotEmpty(offers);
            Assert.All(offers, a => Assert.Equal(!elevated, a.Advice.Contains("une fois l'audit relancé avec les droits administrateur", StringComparison.Ordinal)));
        }
    }

    /// <summary>Rien à désactiver parmi les programmes au démarrage : le conseil dit où regarder, sans proposer l'aide de MAUS.</summary>
    [Fact]
    public async Task The_startup_summary_offers_nothing_when_there_is_nothing_to_turn_off()
    {
        var findings = await new StartupAppsModule(new FakeStartupEnvironment()).DetectAsync(TestContext.Create(), CancellationToken.None);

        Assert.EndsWith("tout se réactive en un clic.", findings.Single(f => f.Id == "M12.summary").Advice, StringComparison.Ordinal);
    }

    /// <summary>Conseils de tous les PC simulés, y compris la partie d'un constat qui vaut pour tout le PC.</summary>
    private static async Task<List<(string Id, string Advice)>> AdvicesAsync(Func<HardwareProfile, HardwareProfile> change, bool elevated)
    {
        const string effect = VisualEffectDefaults.Root + @"\TaskbarAnimations";
        const string taskbar = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        var visual = new FakeRegistry()
            .Set(Hklm, effect, "Type", "checkbox")
            .Set(Hklm, effect, "DefaultValue", 1)
            .Set(Hklm, effect, "RegPath", taskbar)
            .Set(Hklm, effect, "ValueName", "TaskbarAnimations")
            .Set(Hklm, effect, "CheckedValue", 1)
            .Set(RegistryHive.CurrentUser, taskbar, "TaskbarAnimations", 0);
        var x3d = new HardwareProfile { FormFactor = FormFactor.Desktop, Cpu = new CpuInfo("AMD Ryzen 9 7950X3D 16-Core Processor", HardwareVendor.Amd, 16, 32) };
        var laptop = new HardwareProfile { FormFactor = FormFactor.Laptop, HasBattery = true, Cpu = new CpuInfo("AMD Ryzen 7 5800H with Radeon Graphics", HardwareVendor.Amd, 8, 16) };
        AuditContext Choosing(AuditContext context, Maus.Core.Preferences.LaptopPowerChoice power = default, int? game = null) =>
            context.WithPreferences(Maus.Core.Preferences.UserPreferences.Default with { LaptopPower = power, GameBarProfile = game });

        List<(IAuditModule Module, AuditContext Context)> pcs =
        [
            .. FixableScenarios.All.Values.Select(scenario => scenario()).Select(s => ((IAuditModule)s.Module, s.Context)),
            (new PowerModule(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, Capabilities = FakePowerPlatform.Caps() }), TestContext.Create(hardware: laptop)),
            (new PowerModule(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, Capabilities = FakePowerPlatform.Caps() }), Choosing(TestContext.Create(hardware: laptop), Maus.Core.Preferences.LaptopPowerChoice.Battery)),
            (new VisualEffectsModule(), TestContext.Create(visual)),
            (new GameBarModule(), TestContext.Create(new FakeRegistry().Set(Hklm, GameBarKeys.GameDvrPolicy, "AllowGameDVR", 0), hardware: x3d)),
            (new GameBarModule(), Choosing(TestContext.Create(hardware: x3d), game: 1)),
            (new GameBarModule(), TestContext.Create()),
            (new GpuDriverModule(new Modules.M09Gpu.GpuDriverModuleTests.FakeScheduling()), TestContext.Create()),
            (new BackupModule(), TestContext.Create(new FakeRegistry().Set(Hklm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SPP\Clients", "{09F7EDC5-294E-4180-AF6A-FB0E6A0E9513}", Array.Empty<string>()))),
            (new PrivacyModule(), TestContext.Create(cim: new FakeCim().Answer(PrivacyKeys.RecallQuery, new Dictionary<string, object?> { ["Name"] = "Recall", ["InstallState"] = 1u }))),
            (new SecurityTradeoffModule(), TestContext.Create(new FakeRegistry()
                .Set(Hklm, SecurityTradeoffModule.MemoryManagementKey, "FeatureSettingsOverride", 3)
                .Set(Hklm, SecurityTradeoffModule.MemoryManagementKey, "FeatureSettingsOverrideMask", 3))),
        ];

        var advices = new List<(string Id, string Advice)>();
        foreach (var (module, context) in pcs)
        {
            var findings = await module.DetectAsync(context with { Hardware = change(context.Hardware), IsElevated = elevated }, CancellationToken.None);
            advices.AddRange(findings.SelectMany(f => new[] { f, f.WithoutProfile }).Where(f => f?.Advice is not null).Select(f => (f!.Id, f.Advice!)));
        }

        return advices;
    }

    /// <summary>Conseils qui mènent à un outil de MAUS (réparation de Windows, mise à jour des logiciels) : il reste disponible sur un PC géré.</summary>
    private static async Task<List<(string Id, string Advice)>> ToolAdvicesAsync()
    {
        const string winget = @"C:\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_1.24.0.0_x64__8wekyb3d8bbwe";
        var packages = new FakePackages();
        packages.Packages.Add(new Maus.Core.Platform.InstalledPackage("Microsoft.DesktopAppInstaller", "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe", "1.24.0.0", "CN=Microsoft", winget));
        var software = TestContext.Create(
            commands: new FakeCommands().Answer($@"{winget}\winget.exe {string.Join(' ', Winget.ListArguments)}", Modules.M20Software.WingetParserTests.French),
            packages: packages,
            files: new FakeFiles().AddFile(winget + @"\winget.exe", string.Empty),
            elevated: false);
        List<Finding> findings =
        [
            .. await new WindowsHealthModule(@"C:\Windows", new Modules.M02Repair.FakeImageHealth(ImageHealth.Healthy)).DetectAsync(TestContext.Create(), CancellationToken.None),
            .. await new WindowsHealthModule(@"C:\Windows", new Modules.M02Repair.FakeImageHealth(ImageHealth.Repairable)).DetectAsync(TestContext.Create(), CancellationToken.None),
            .. await new SoftwareUpdatesModule(@"C:\Program Files").DetectAsync(software, CancellationToken.None),
        ];

        var tools = findings.Where(f => f.Id is "M02.component-store" or "M20.software-updates").Select(f => (f.Id, Advice: f.Advice ?? string.Empty)).ToList();
        Assert.Equal(3, tools.Count);
        Assert.All(tools, t => Assert.Contains("age Corrections de MAUS, dans « Autres outils et réglages »", t.Advice, StringComparison.Ordinal));
        return tools;
    }

    /// <summary>Un audit sans droits administrateur ne prépare aucune correction : le conseil dit ce qui manque, sans promettre un bouton.</summary>
    [Fact]
    public async Task Without_rights_the_advice_says_what_is_missing()
    {
        const string Later = "MAUS peut faire ce changement pour vous, une fois l'audit relancé avec les droits administrateur.";
        var pc = new M01Pc { Elevated = false };
        pc.Registry.Set(Hklm, M01Pc.UacKey, "EnableLUA", 0);
        var recall = TestContext.Create(
            cim: new FakeCim().Answer(PrivacyKeys.RecallQuery, new Dictionary<string, object?> { ["Name"] = "Recall", ["InstallState"] = 1u }),
            elevated: false);

        IReadOnlyList<Finding> findings = [.. await pc.RunAsync(), .. await new PrivacyModule().DetectAsync(recall, CancellationToken.None)];

        Assert.DoesNotContain(findings, f => f.Advice?.Contains(Offer, StringComparison.Ordinal) == true);
        Assert.EndsWith(" " + Later, findings.Single(f => f.Id == "M01.uac").Advice, StringComparison.Ordinal);
    }

    /// <summary>Quand le conseil en dit plus que « MAUS peut le faire », l'audit sans droits dit la même chose, et ce qui manque en plus.</summary>
    [Fact]
    public async Task Without_rights_the_advice_keeps_what_it_says_with_rights()
    {
        const string Missing = ", une fois l'audit relancé avec les droits administrateur";
        async Task<List<Finding>> Read(bool elevated)
        {
            var privacy = TestContext.Create(
                cim: new FakeCim().Answer(PrivacyKeys.RecallQuery, new Dictionary<string, object?> { ["Name"] = "Recall", ["InstallState"] = 1u }),
                elevated: elevated);
            var startup = TestContext.Create(
                registry: new FakeRegistry().Set(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Steam", @"C:\Steam\steam.exe"),
                cim: new FakeCim().Answer(StartupAppsModule.TasksQuery, StartupAppsModule.TaskSchedulerScope, new Dictionary<string, object?>
                {
                    ["TaskPath"] = @"\Exemple\",
                    ["TaskName"] = "Maj",
                    ["State"] = 3u,
                    ["Triggers"] = new[] { new CimRow(new Dictionary<string, object?> { ["Enabled"] = true, ["Delay"] = null, ["UserId"] = "Bob", ["Id"] = null }) },
                    ["Actions"] = new[] { new CimRow(new Dictionary<string, object?> { ["Execute"] = @"C:\Exemple\maj.exe" }) },
                }),
                elevated: elevated);
            return
            [
                .. await new PrivacyModule().DetectAsync(privacy, CancellationToken.None),
                .. await new StartupAppsModule(new FakeStartupEnvironment()).DetectAsync(startup, CancellationToken.None),
            ];
        }

        var with = await Read(elevated: true);
        var without = await Read(elevated: false);

        foreach (var id in new[] { "M04.web-search", "M04.recall", "M12.summary", "M12.logon-tasks" })
        {
            var advice = without.Single(f => f.Id == id).Advice!;
            Assert.Contains(Missing, advice, StringComparison.Ordinal);
            Assert.Equal(with.Single(f => f.Id == id).Advice, advice.Replace(Missing, string.Empty, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Boot_settings_give_the_commands_of_what_was_found_only()
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, @"SYSTEM\CurrentControlSet\Control", "SystemStartOptions", " NOEXECUTE=OPTIN  TESTSIGNING");
        pc.Commands.Answer("bcdedit.exe /enum {current}", M01Pc.BcdCurrent + "testsigning             Yes\r\nuseplatformclock        Yes\r\n");

        var findings = await pc.RunAsync();

        var signing = findings.Single(f => f.Id == "M01.driver-signing").Advice;
        Assert.Contains("suspendez-le d'abord", signing, StringComparison.Ordinal);
        Assert.Contains(" : « bcdedit /deletevalue testsigning ».", signing, StringComparison.Ordinal);
        Assert.DoesNotContain("nointegritychecks", signing, StringComparison.Ordinal);
        var timer = findings.Single(f => f.Id == "M01.boot-timer").Advice;
        Assert.Contains(" : « bcdedit /deletevalue useplatformclock ».", timer, StringComparison.Ordinal);
        Assert.DoesNotContain("BitLocker", timer, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("AlwaysOff", true)] // Encore coupée au prochain démarrage.
    [InlineData("OptIn", false)] // Déjà remise : il ne reste qu'à redémarrer.
    public async Task Memory_execution_protection_gives_the_command_only_while_it_is_needed(string nx, bool command)
    {
        var pc = new M01Pc();
        pc.Cim.Answer(M01Pc.DepQuery, new Dictionary<string, object?> { ["DataExecutionPrevention_SupportPolicy"] = 0u });
        pc.Commands.Answer("bcdedit.exe /enum {current}", M01Pc.BcdCurrent.Replace("OptIn", nx, StringComparison.Ordinal));

        var dep = await pc.RunAsync("M01.dep");

        Assert.Equal(FindingStatus.Problem, dep.Status);
        Assert.Contains("Si BitLocker chiffre le disque de Windows, suspendez-le d'abord", dep.Advice, StringComparison.Ordinal);
        Assert.Equal(command, dep.Advice!.Contains("« bcdedit /set {current} nx OptIn »", StringComparison.Ordinal));
        Assert.Equal(!command, dep.Advice.Contains("il ne reste qu'à redémarrer", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, "", false)] // Élément déjà retiré : la commande échouerait.
    [InlineData(true, "testsigning             Tak\r\n", true)] // Valeur non reconnue : l'élément est encore là.
    [InlineData(false, "", true)] // Sans droits, la configuration ne se lit pas.
    public async Task Driver_signing_gives_the_command_only_while_it_is_needed(bool elevated, string line, bool command)
    {
        var pc = new M01Pc { Elevated = elevated };
        pc.Registry.Set(Hklm, @"SYSTEM\CurrentControlSet\Control", "SystemStartOptions", " NOEXECUTE=OPTIN  TESTSIGNING");
        pc.Commands.Answer("bcdedit.exe /enum {current}", M01Pc.BcdCurrent + line);

        var signing = await pc.RunAsync("M01.driver-signing");

        Assert.Equal(FindingStatus.Problem, signing.Status);
        Assert.Equal(command, signing.Advice!.Contains("« bcdedit /deletevalue testsigning »", StringComparison.Ordinal));
        Assert.Equal(!command, signing.Advice.Contains("il ne reste qu'à redémarrer", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Game_recording_policy_says_what_removing_it_gives(bool managed, bool offered)
    {
        var registry = new FakeRegistry().Set(Hklm, GameBarKeys.GameDvrPolicy, "AllowGameDVR", 0);
        var x3d = new CpuInfo("AMD Ryzen 9 7950X3D 16-Core Processor", HardwareVendor.Amd, 16, 32);
        var context = TestContext.Create(
            registry,
            hardware: new HardwareProfile { FormFactor = FormFactor.Desktop, Cpu = x3d, IsManaged = managed },
            packages: new FakePackages().Add("Microsoft.XboxGamingOverlay"));

        var finding = (await new GameBarModule().DetectAsync(context, CancellationToken.None)).Single(f => f.Id == "M07.gamedvr-policy");

        Assert.StartsWith("Retirer ce blocage", finding.Advice, StringComparison.Ordinal);
        Assert.Equal(offered, finding.Advice!.EndsWith(Offer, StringComparison.Ordinal));
        Assert.Contains("AllowGameDVR", finding.Explanation, StringComparison.Ordinal);
        Assert.Contains("« Active ou désactive Enregistrement et diffusion de jeux Windows »", finding.Explanation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Processor_protections_keep_their_registry_names_in_the_explanation(bool unknown, bool offered)
    {
        var registry = new FakeRegistry()
            .Set(Hklm, SecurityTradeoffModule.MemoryManagementKey, "FeatureSettingsOverride", 3)
            .Set(Hklm, SecurityTradeoffModule.MemoryManagementKey, "FeatureSettingsOverrideMask", 3);
        var context = TestContext.Create(registry, hardware: new HardwareProfile { FormFactor = FormFactor.Desktop, ManagementUnknown = unknown });

        var finding = (await new SecurityTradeoffModule().DetectAsync(context, CancellationToken.None)).Single(f => f.Id == "M13.cpu-mitigations");

        Assert.DoesNotContain("FeatureSettings", finding.Advice, StringComparison.Ordinal);
        Assert.Equal(offered, finding.Advice!.EndsWith(Offer, StringComparison.Ordinal));
        Assert.Contains(@"HKLM\" + SecurityTradeoffModule.MemoryManagementKey + ", FeatureSettingsOverride, FeatureSettingsOverrideMask", finding.Explanation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Professional", false, true)]
    [InlineData("Professional", true, false)]
    [InlineData("Core", false, false)]
    public async Task Recall_advice_warns_about_the_snapshots_when_maus_can_block_them(string edition, bool managed, bool offered)
    {
        var context = TestContext.Create(
            cim: new FakeCim().Answer(PrivacyKeys.RecallQuery, new Dictionary<string, object?> { ["Name"] = "Recall", ["InstallState"] = 1u }),
            hardware: new HardwareProfile { FormFactor = FormFactor.Laptop, IsManaged = managed },
            windows: new Maus.Core.Platform.WindowsInfo("Windows 11", edition, "25H2", 26200, 1000));

        var recall = (await new PrivacyModule().DetectAsync(context, CancellationToken.None)).Single(f => f.Id == "M04.recall");

        Assert.Contains("Paramètres > Confidentialité et sécurité > Retrouver et instantanés", recall.Advice, StringComparison.Ordinal);
        Assert.Equal(offered, recall.Advice!.Contains("supprime les instantanés déjà enregistrés", StringComparison.Ordinal));
        Assert.Equal(edition != "Core", recall.Explanation.Contains("DisableAIDataAnalysis", StringComparison.Ordinal));
    }
}

/// <summary>Protection déjà remise, ancien démarrage encore en cours : le cadre rouge de l'accueil montre le seul geste qui reste.</summary>
[Collection(nameof(LanguageSwitch))]
public sealed class RestartOnlyAdviceTests : IDisposable
{
    public void Dispose() => Texts.Use("fr");

    /// <summary>L'accueil ne garde que les phrases entières qui tiennent dans sa borne : celle qui dit de redémarrer doit y être, dans les cinq langues.</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("de")]
    [InlineData("pt-BR")]
    public async Task The_home_page_shows_the_only_gesture_left(string language)
    {
        Texts.Use(language);
        var dep = new M01Pc();
        dep.Cim.Answer(M01Pc.DepQuery, new Dictionary<string, object?> { ["DataExecutionPrevention_SupportPolicy"] = 0u });
        dep.Commands.Answer("bcdedit.exe /enum {current}", M01Pc.BcdCurrent);
        var signing = new M01Pc();
        signing.Registry.Set(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "SystemStartOptions", " NOEXECUTE=OPTIN  TESTSIGNING");
        signing.Commands.Answer("bcdedit.exe /enum {current}", M01Pc.BcdCurrent);
        var restart = Texts.T(" Le réglage est déjà remis pour le prochain démarrage : il ne reste qu'à redémarrer le PC (et non « Arrêter »).");

        foreach (var finding in new[] { await dep.RunAsync("M01.dep"), await signing.RunAsync("M01.driver-signing") })
        {
            Assert.Equal(FindingStatus.Problem, finding.Status);
            Assert.EndsWith(restart, SimpleVerdict.FirstSentences(finding.Advice!), StringComparison.Ordinal);
        }
    }
}
