using Maus.Core.Hardware;
using Maus.Core.Modules.M04Privacy;
using Maus.Core.Modules.M07GameBar;
using Maus.Core.Modules.M13Security;
using Maus.Core.Tests.Modules.M01Audit;
using Microsoft.Win32;

namespace Maus.Core.Tests.Simple;

/// <summary>
/// Un conseil dit en français simple ce que la personne obtient. Le nom technique reste ailleurs sur la carte, pour un technicien, et
/// MAUS n'annonce qu'il peut faire le changement que là où il a une correction à proposer.
/// </summary>
public class PlainAdviceTests
{
    private const string Offer = "MAUS peut faire ce changement pour vous.";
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

            Assert.False(finding.Advice!.Contains(Offer, StringComparison.Ordinal) && changes.Count == 0, $"{finding.Id} : aucune correction derrière ce conseil.");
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

    [Theory]
    [InlineData("M01.defender-policy", "DisableAntiSpyware")]
    [InlineData("M01.smartscreen", "EnableSmartScreen, ShellSmartScreenLevel")]
    [InlineData("M01.uac", "EnableLUA")]
    [InlineData("M01.uac-prompt", "ConsentPromptBehaviorAdmin, PromptOnSecureDesktop")]
    [InlineData("M01.wu-auto-update", "NoAutoUpdate")]
    [InlineData("M01.wu-server", "WUServer, WUStatusServer, DoNotConnectToWindowsUpdateInternetLocations, UseWUServer")]
    [InlineData("M01.wu-pause", "PauseUpdatesExpiryTime")]
    [InlineData("M01.wu-target-version", "TargetReleaseVersion, TargetReleaseVersionInfo, ProductVersion")]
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
        foreach (var id in new[] { "M01.uac", "M04.recall", "M04.web-search" })
        {
            Assert.EndsWith(" " + Later, findings.Single(f => f.Id == id).Advice, StringComparison.Ordinal);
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
        Assert.Contains("AllowGameDVR", finding.Title, StringComparison.Ordinal);
        Assert.Contains("« Active ou désactive l'enregistrement et la diffusion de jeux Windows »", finding.Explanation, StringComparison.Ordinal);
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

        Assert.Contains("Paramètres > Confidentialité et sécurité > Recall et instantanés", recall.Advice, StringComparison.Ordinal);
        Assert.Equal(offered, recall.Advice!.Contains("supprime les instantanés déjà enregistrés", StringComparison.Ordinal));
        Assert.Equal(edition != "Core", recall.Explanation.Contains("DisableAIDataAnalysis", StringComparison.Ordinal));
    }
}
