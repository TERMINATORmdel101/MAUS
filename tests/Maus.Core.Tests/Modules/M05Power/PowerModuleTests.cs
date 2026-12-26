using System.Buffers.Binary;
using System.Text.Json;
using Maus.Core.Hardware;
using Maus.Core.Modules.M05Power;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M05Power;

public class PowerModuleTests
{
    private const string FasterModeNote = "Le PC peut consommer un peu plus, et vous ne remarquerez peut-être aucune différence.";

    private const string EnergySaverNote = "L'économiseur d'énergie de Windows est actif alors que le PC est branché : il réduit la consommation, au prix d'un peu de vitesse.";

    private const string UltimateCopy = "c2b44dfa-c4f8-45f2-9568-379082a805d4";

    private const string FrenchList =
        "Modes de gestion de l’alimentation existants (* Actif)\r\n" +
        "-----------------------------------\r\n" +
        "GUID du mode de gestion de l’alimentation : 381b4222-f694-41f0-9685-ff5bb260df2e  (Utilisation normale)\r\n" +
        "GUID du mode de gestion de l’alimentation : 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (Haute performance)\r\n" +
        "GUID du mode de gestion de l’alimentation : a1841308-3541-4fab-bc81-f71556f20b4a  (Économie d'énergie)\r\n" +
        "GUID du mode de gestion de l’alimentation : c2b44dfa-c4f8-45f2-9568-379082a805d4  (Performances optimales) *\r\n";

    private const string EnglishBalancedOnlyList =
        "Existing Power Schemes (* Active)\n" +
        "-----------------------------------\n" +
        "Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced) *\n";

    private static readonly HardwareProfile Desktop = new()
    {
        FormFactor = FormFactor.Desktop,
        Cpu = new CpuInfo("Intel(R) Core(TM) i7-8700K CPU @ 3.70GHz", HardwareVendor.Intel, 6, 12),
    };

    private static readonly HardwareProfile X3DDesktop = new()
    {
        FormFactor = FormFactor.Desktop,
        Cpu = new CpuInfo("AMD Ryzen 9 7950X3D 16-Core Processor", HardwareVendor.Amd, 16, 32),
    };

    private static readonly HardwareProfile HybridDesktop = new()
    {
        FormFactor = FormFactor.Desktop,
        Cpu = new CpuInfo("13th Gen Intel(R) Core(TM) i7-13700K", HardwareVendor.Intel, 16, 24),
    };

    private static readonly HardwareProfile Laptop = new()
    {
        FormFactor = FormFactor.Laptop,
        HasBattery = true,
        Cpu = new CpuInfo("AMD Ryzen 7 5800H with Radeon Graphics", HardwareVendor.Amd, 8, 16),
    };

    [Fact]
    public async Task Desktop_on_high_performance_is_compliant()
    {
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance };

        var findings = await Run(platform);

        var plan = Get(findings, "M05.power-plan");
        Assert.Equal(FindingStatus.Ok, plan.Status);
        Assert.Equal("Haute performance", plan.Current);
        Assert.False(plan.Fixable);
        Assert.DoesNotContain(findings, f => f.Id is "M05.power-mode-ac" or "M05.power-mode-dc" or "M05.x3d-optimizer" or "M05.hybrid-cpu");
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning);
        Assert.All(findings, f => Assert.StartsWith("M05.", f.Id, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Desktop_with_an_unidentified_processor_gets_no_plan_recommendation()
    {
        // Processeur illisible : ce pourrait être un Ryzen X3D à deux CCD, à qui « Haute performance » est déconseillé.
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };

        var plan = Get(await Run(platform, new HardwareProfile { FormFactor = FormFactor.Desktop }), "M05.power-plan");

        Assert.Equal(FindingStatus.Info, plan.Status);
        Assert.False(plan.Fixable);
        Assert.Contains("processeur n'a pas pu être identifié", plan.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Desktop_on_balanced_is_left_to_choice_and_shows_the_power_mode()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, $@"{PowerModule.SchemesKey}\{PowerSchemes.HighPerformance:D}", "FriendlyName", "Haute performance");
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };

        var findings = await Run(platform, registry: registry);

        var plan = Get(findings, "M05.power-plan");
        Assert.Equal((FindingStatus.Info, true, "au choix de l'utilisateur"), (plan.Status, plan.IsChoice, plan.Expected));
        Assert.StartsWith("Si vous voulez un mode plus rapide", plan.Advice, StringComparison.Ordinal);

        // Sur un fixe, le Plan vise « Haute performance », proposé sans être coché.
        Assert.True(plan.Fixable);
        Assert.Equal("Utilisation normale (mode Équilibré)", plan.Current); // Les marques « voulu » se comparent à ce texte, mot pour mot.
        Assert.Contains("« Utilisation normale » est déjà un bon choix", plan.Explanation, StringComparison.Ordinal);
        Assert.EndsWith(FasterModeNote, plan.Advice, StringComparison.Ordinal);
        Assert.Null(plan.SettingsPage); // Le mode de gestion se choisit dans le Panneau de configuration, sans adresse ms-settings.
        Assert.DoesNotContain(findings, f => f.Id == "M05.power-mode-ac");
    }

    /// <summary>Fixe ordinaire en « Utilisation normale » : au choix, sauf sur le mode d'alimentation le plus économe, qui reste signalé et le dit.</summary>
    [Theory]
    [InlineData("961cc777-2547-4f9d-8174-7d86181b8a7a", false, "Utilisation normale (mode Meilleure efficacité énergétique)")]
    [InlineData("00000000-0000-0000-0000-000000000000", true, "Utilisation normale (mode Équilibré)")]
    [InlineData("3af9b8d9-7c97-431d-ad78-34a8bfea439f", true, null)]
    public async Task Desktop_on_balanced_with_the_most_economical_mode_stays_reported(string mode, bool choice, string? current)
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, $@"{PowerModule.SchemesKey}\{PowerSchemes.HighPerformance:D}", "FriendlyName", "Haute performance")
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", mode);

        var plan = Get(await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, registry: registry), "M05.power-plan");

        Assert.Equal((choice ? FindingStatus.Info : FindingStatus.Improvable, choice), (plan.Status, plan.IsChoice));
        Assert.Equal(!choice, plan.Explanation.StartsWith("Le mode d'alimentation « Meilleure efficacité énergétique » économise l'énergie", StringComparison.Ordinal));
        Assert.StartsWith("Si vous voulez un mode plus rapide", plan.Advice, StringComparison.Ordinal);
        if (current is not null)
        {
            Assert.Equal(current, plan.Current);
        }
    }

    /// <summary>
    /// Fixe sans « Haute performance » : « Utilisation normale » y est le bon mode de gestion, mais pas avec le mode d'alimentation le plus
    /// économe, qui est dit en information. MAUS n'écrit pas ce mode sur un fixe : il ne propose aucune correction.
    /// </summary>
    [Theory]
    [InlineData("961cc777-2547-4f9d-8174-7d86181b8a7a", FindingStatus.Info)]
    [InlineData("00000000-0000-0000-0000-000000000000", FindingStatus.Ok)]
    [InlineData("3af9b8d9-7c97-431d-ad78-34a8bfea439f", FindingStatus.Ok)]
    public async Task Desktop_without_high_performance_is_not_called_conforming_in_the_most_economical_mode(string mode, FindingStatus expected)
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", mode);

        var plan = Get(await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, registry: registry, commands: new FakeCommands().Answer("powercfg /list", EnglishBalancedOnlyList)), "M05.power-plan");

        Assert.Equal((expected, false, false), (plan.Status, plan.IsChoice, plan.Fixable));
        var economical = expected == FindingStatus.Info;
        Assert.Equal(economical ? null : "Utilisation normale", plan.Expected);
        Assert.Equal(economical, plan.Explanation.StartsWith("Le mode d'alimentation « Meilleure efficacité énergétique » économise l'énergie", StringComparison.Ordinal));
        Assert.Equal(economical, plan.Advice?.StartsWith("Si vous voulez un PC plus réactif, choisissez le mode « Équilibré »", StringComparison.Ordinal) == true);
    }

    /// <summary>Windows nomme sa page d'alimentation autrement sur un PC sans batterie.</summary>
    [Theory]
    [InlineData(FormFactor.Desktop, false, "Paramètres > Système > Marche/Arrêt")]
    [InlineData(FormFactor.Desktop, true, "Paramètres > Système > Batterie et alimentation")]
    [InlineData(FormFactor.Laptop, true, "Paramètres > Système > Batterie et alimentation")]
    [InlineData(FormFactor.Laptop, false, "Paramètres > Système > Batterie et alimentation")]
    public async Task Advice_names_the_power_page_as_windows_does(FormFactor formFactor, bool hasBattery, string expected)
    {
        var hardware = HybridDesktop with { FormFactor = formFactor, HasBattery = hasBattery };

        var plan = Get(await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.PowerSaver, EfficiencyClasses = 2 }, hardware), "M05.power-plan");

        Assert.Contains(expected, plan.Advice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Desktop_on_balanced_with_best_performance_is_compliant(bool listReadable)
    {
        var highPerformance = $@"{PowerModule.SchemesKey}\{PowerSchemes.HighPerformance:D}";
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", "ded574b5-45a0-4f42-8737-46345c09c238");
        registry = listReadable
            ? registry.Set(RegistryHive.LocalMachine, highPerformance, "FriendlyName", "Haute performance")
            : registry.Deny(RegistryHive.LocalMachine, highPerformance);
        var audit = TestContext.Create(registry, hardware: Desktop);
        var module = new PowerModule(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced });

        var findings = await module.DetectAsync(audit, CancellationToken.None);

        var plan = Get(findings, "M05.power-plan");
        Assert.Equal(FindingStatus.Ok, plan.Status);
        Assert.Equal("Utilisation normale (mode Meilleures performances)", plan.Current);
        Assert.Null(plan.Advice);
        Assert.False(plan.Fixable);
        Assert.DoesNotContain(module.Plan(audit, findings), c => c.Id == "M05.power-plan");
    }

    [Fact]
    public async Task Desktop_on_balanced_with_an_unreadable_mode_is_unknown()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", "pas un GUID")
            .Set(RegistryHive.LocalMachine, $@"{PowerModule.SchemesKey}\{PowerSchemes.HighPerformance:D}", "FriendlyName", "Haute performance");
        var balanced = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };

        Assert.Equal(FindingStatus.Unknown, Get(await Run(balanced, registry: registry), "M05.power-plan").Status);

        var denied = new FakeRegistry().Deny(RegistryHive.LocalMachine, PowerModule.SchemesKey);
        var commands = new FakeCommands().Answer("powercfg /list", FrenchList);
        Assert.Equal(FindingStatus.Unknown, Get(await Run(balanced, registry: denied, commands: commands), "M05.power-plan").Status);
    }

    [Fact]
    public async Task Every_faster_mode_offered_says_what_it_costs_once()
    {
        static int Notes(Finding finding) =>
            (finding.Explanation + " " + finding.Advice).Split("e PC peut consommer un peu plus, et vous ne remarquerez peut-être aucune différence.").Length - 1;
        var saver = new FakePowerPlatform { ActiveScheme = PowerSchemes.PowerSaver };
        var hybridSaver = new FakePowerPlatform { ActiveScheme = PowerSchemes.PowerSaver, EfficiencyClasses = 2 };

        Assert.Equal(1, Notes(Get(await Run(saver, commands: new FakeCommands().Answer("powercfg /list", FrenchList)), "M05.power-plan")));
        Assert.Equal(1, Notes(Get(await Run(saver, commands: new FakeCommands().Answer("powercfg /list", EnglishBalancedOnlyList)), "M05.power-plan")));
        Assert.Equal(1, Notes(Get(await Run(saver, X3DDesktop), "M05.power-plan")));
        Assert.Equal(1, Notes(Get(await Run(hybridSaver, HybridDesktop), "M05.power-plan")));

        // « Haute performance » vers « Utilisation normale » n'est pas plus rapide : rien à dire.
        Assert.Equal(0, Notes(Get(await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance }, X3DDesktop), "M05.power-plan")));

        var laptop = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, Laptop);
        Assert.Equal(1, Notes(Get(laptop, "M05.power-plan")));
        Assert.Equal(1, Notes(Get(laptop, "M05.power-mode-ac")));
        Assert.Equal(0, Notes(Get(laptop, "M05.power-mode-dc")));
        Assert.Equal(1, Notes(Get(laptop, "M05.laptop-choice")));

        // L'accueil simple ne montre que cette phrase : elle dit que rester en « Équilibré » convient, et ce que fait l'autre mode.
        Assert.Equal(
            "« Équilibré » est un bon choix aussi ; « Meilleures performances » fait passer la vitesse avant les économies d'énergie quand le PC est branché.",
            Maus.Core.Simple.SimpleVerdict.WhyOf(Get(laptop, "M05.power-mode-ac")));
    }

    [Fact]
    public async Task Ultimate_performance_copy_is_recognised_from_its_registry_name()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, $@"{PowerModule.SchemesKey}\{UltimateCopy}", "FriendlyName", @"@%SystemRoot%\system32\powrprof.dll,-19,Ultimate Performance");
        var platform = new FakePowerPlatform { ActiveScheme = new Guid(UltimateCopy) };

        var findings = await Run(platform, registry: registry);

        var plan = Get(findings, "M05.power-plan");
        Assert.Equal(FindingStatus.Ok, plan.Status);
        Assert.Equal("Performances optimales", plan.Current);
        Assert.Contains("option experte", plan.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Active_scheme_falls_back_to_the_powercfg_list()
    {
        var commands = new FakeCommands().Answer("powercfg /list", FrenchList);

        var findings = await Run(new FakePowerPlatform(), commands: commands);

        var plan = Get(findings, "M05.power-plan");
        Assert.Equal(FindingStatus.Ok, plan.Status);
        Assert.Equal("Performances optimales", plan.Current);
    }

    [Fact]
    public async Task Missing_power_api_falls_back_to_the_registry_without_crashing()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActivePowerScheme", "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        var platform = new FakePowerPlatform { Failure = new DllNotFoundException("powrprof.dll") };

        var findings = await Run(platform, registry: registry);

        Assert.Equal(FindingStatus.Ok, Get(findings, "M05.power-plan").Status);
        Assert.Equal(FindingStatus.Unknown, Get(findings, "M05.effective-mode").Status);
        Assert.Equal(FindingStatus.Unknown, Get(findings, "M05.modern-standby").Status);
    }

    [Fact]
    public async Task Unreadable_plan_is_unknown_not_a_problem()
    {
        var registry = new FakeRegistry().Deny(RegistryHive.LocalMachine, PowerModule.SchemesKey);

        var findings = await Run(new FakePowerPlatform(), registry: registry);

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M05.power-plan").Status);
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning);
    }

    [Fact]
    public async Task Plan_imposed_by_policy_is_not_offered_as_a_fix()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, $@"{PowerModule.SchemesKey}\{PowerSchemes.HighPerformance:D}", "FriendlyName", "Haute performance")
            .Set(RegistryHive.LocalMachine, PowerModule.PowerPolicyKey, "ActivePowerScheme", "381b4222-f694-41f0-9685-ff5bb260df2e");
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };

        var findings = await Run(platform, registry: registry);

        var plan = Get(findings, "M05.power-plan");
        Assert.Equal((FindingStatus.Info, true), (plan.Status, plan.IsChoice));
        Assert.False(plan.Fixable);
        Assert.Contains("stratégie", plan.Explanation, StringComparison.Ordinal);

        // « Utilisation normale » est déjà actif : seul le mode d'alimentation reste à choisir, sans toucher à la stratégie.
        Assert.Contains("si vous voulez un mode plus rapide, prenez « Meilleures performances » dans Paramètres > Système > Marche/Arrêt", plan.Advice, StringComparison.Ordinal);
        Assert.Contains("ne se change pas dans les Options d'alimentation", plan.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("gpedit", plan.Advice, StringComparison.Ordinal);
        Assert.EndsWith(FasterModeNote, plan.Advice, StringComparison.Ordinal);

        // Ce choix fait, plus rien n'est à améliorer.
        registry.Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", PowerSchemes.OverlayBestPerformance.ToString("D"));
        Assert.Equal(FindingStatus.Ok, Get(await Run(platform, registry: registry), "M05.power-plan").Status);
    }

    [Fact]
    public async Task Other_plan_imposed_by_policy_only_gets_advice_about_the_policy()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, $@"{PowerModule.SchemesKey}\{PowerSchemes.HighPerformance:D}", "FriendlyName", "Haute performance")
            .Set(RegistryHive.LocalMachine, PowerModule.PowerPolicyKey, "ActivePowerScheme", PowerSchemes.PowerSaver.ToString("D"));

        var plan = Get(await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.PowerSaver }, registry: registry), "M05.power-plan");

        // Le conseil dit la même chose que l'explication : ce mode ne se choisit pas dans les Options d'alimentation.
        Assert.Equal(FindingStatus.Improvable, plan.Status);
        Assert.False(plan.Fixable);
        Assert.StartsWith("Une stratégie impose ce mode : il ne se change pas dans les Options d'alimentation.", plan.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("choisir", plan.Advice, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(FasterModeNote, plan.Advice, StringComparison.Ordinal);
        Assert.EndsWith("service informatique.", plan.Advice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Plan_lock_reads_the_policy_like_the_audit(bool policy)
    {
        // Lot K7 : le verrou du Plan ne lit plus Fixable, mais la stratégie, comme l'audit. Fixe en « Économie d'énergie » sans
        // « Haute performance » : la correction vers « Utilisation normale » est pré-cochée, sauf si une stratégie impose le mode.
        var registry = new FakeRegistry();
        if (policy)
        {
            registry.Set(RegistryHive.LocalMachine, PowerModule.PowerPolicyKey, "ActivePowerScheme", "a1841308-3541-4fab-bc81-f71556f20b4a");
        }

        var module = new PowerModule(new FakePowerPlatform { ActiveScheme = PowerSchemes.PowerSaver });
        var audit = TestContext.Create(registry, hardware: Desktop);
        var findings = await module.DetectAsync(audit, CancellationToken.None);
        var changes = module.Plan(audit, findings).Where(c => c.Id == "M05.power-plan").ToList();

        Assert.Equal(FindingStatus.Improvable, Get(findings, "M05.power-plan").Status);
        Assert.Equal(!policy, Get(findings, "M05.power-plan").Fixable);
        Assert.Equal(policy ? 0 : 1, changes.Count);
        Assert.All(changes, c => Assert.True(c.Recommended && !c.Advanced));
    }

    [Fact]
    public async Task Unknown_form_factor_gives_no_recommendation()
    {
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };

        var findings = await Run(platform, new HardwareProfile { FormFactor = FormFactor.Unknown });

        var plan = Get(findings, "M05.power-plan");
        Assert.Equal(FindingStatus.Info, plan.Status);
        Assert.Equal("Indéterminé", Get(findings, "M05.profile").Current);
    }

    [Fact]
    public async Task X3D_desktop_keeps_balanced_with_the_amd_service_running()
    {
        var cim = new FakeCim().Answer(PowerModule.X3DServiceQuery, new Dictionary<string, object?> { ["Name"] = "amd3dvcacheSvc", ["State"] = "Running" });
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };

        var findings = await Run(platform, X3DDesktop, cim: cim);

        Assert.Equal(FindingStatus.Ok, Get(findings, "M05.power-plan").Status);
        Assert.Equal("Utilisation normale", Get(findings, "M05.power-plan").Expected);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M05.x3d-optimizer").Status);
        Assert.Equal(FindingStatus.Info, Get(findings, "M05.power-mode-ac").Status);
        Assert.DoesNotContain(findings, f => f.Id == "M05.power-mode-dc");
        Assert.Equal("PC fixe, Ryzen X3D à deux CCD", Get(findings, "M05.profile").Current);
        Assert.Contains("un processeur AMD à deux groupes de cœurs", Get(findings, "M05.profile").Explanation, StringComparison.Ordinal);
        Assert.StartsWith("Votre processeur a deux groupes de cœurs : MAUS n'a pas mesuré", Get(findings, "M05.power-mode-ac").Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task X3D_desktop_on_high_performance_without_the_amd_service_is_improvable()
    {
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance };

        var findings = await Run(platform, X3DDesktop);

        var plan = Get(findings, "M05.power-plan");
        Assert.Equal(FindingStatus.Improvable, plan.Status);
        Assert.Contains("Vous pouvez garder", plan.Advice, StringComparison.Ordinal);
        var service = Get(findings, "M05.x3d-optimizer");
        Assert.Equal(FindingStatus.Improvable, service.Status);
        Assert.Equal("absent", service.Current);
    }

    [Theory]
    [InlineData("Stopped", FindingStatus.Improvable, "installé mais arrêté")]
    [InlineData("running", FindingStatus.Ok, "en cours d'exécution")]
    public async Task X3D_service_state_is_reported(string state, FindingStatus expected, string current)
    {
        var cim = new FakeCim().Answer(PowerModule.X3DServiceQuery, new Dictionary<string, object?> { ["Name"] = "amd3dvcacheSvc", ["State"] = state });

        var findings = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, X3DDesktop, cim: cim);

        Assert.Equal(expected, Get(findings, "M05.x3d-optimizer").Status);
        Assert.Equal(current, Get(findings, "M05.x3d-optimizer").Current);
    }

    /// <summary>Service inscrit au registre mais que Windows ne montre pas : il n'est pas dit absent, et rien n'est à installer.</summary>
    [Fact]
    public async Task X3D_service_hidden_by_windows_is_unknown_not_absent()
    {
        var registry = new FakeRegistry().EnsureKey(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\amd3dvcacheSvc");

        var service = Get(await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, X3DDesktop, registry: registry), "M05.x3d-optimizer");

        Assert.Equal((FindingStatus.Unknown, null, null), (service.Status, service.Current, service.Advice));
    }

    [Fact]
    public async Task X3D_service_query_denied_is_admin_required()
    {
        var cim = new FakeCim().Throw(PowerModule.X3DServiceQuery, new MausAccessDeniedException("refusé"));

        var findings = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, X3DDesktop, cim: cim);

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M05.x3d-optimizer").Status);
    }

    [Fact]
    public async Task Laptop_with_recommended_modes_is_compliant()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", "ded574b5-45a0-4f42-8737-46345c09c238");
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, Capabilities = FakePowerPlatform.Caps(aoAc: true, s3: false) };

        var findings = await Run(platform, Laptop, registry);

        Assert.Equal(FindingStatus.Ok, Get(findings, "M05.power-plan").Status);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M05.power-mode-ac").Status);
        Assert.Null(Get(findings, "M05.power-mode-ac").SettingsPage);
        var dc = Get(findings, "M05.power-mode-dc");
        Assert.Equal(FindingStatus.Ok, dc.Status);
        Assert.Null(dc.SettingsPage);
        Assert.Equal("Équilibré (réglage par défaut)", dc.Current);
        Assert.Equal("prise en charge", Get(findings, "M05.modern-standby").Current);
        Assert.Equal("Portable", Get(findings, "M05.profile").Current);
        Assert.Null(Get(findings, "M05.profile").Advice);
    }

    [Fact]
    public async Task Laptop_default_and_battery_draining_modes_are_improvable()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayDcPowerScheme", "ded574b5-45a0-4f42-8737-46345c09c238");
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };

        var findings = await Run(platform, Laptop, registry);

        var ac = Get(findings, "M05.power-mode-ac");
        Assert.Equal(FindingStatus.Improvable, ac.Status);
        Assert.False(ac.Fixable);
        Assert.Equal("Équilibré (réglage par défaut)", ac.Current);
        Assert.Equal("ms-settings:powersleep", ac.SettingsPage);
        var dc = Get(findings, "M05.power-mode-dc");
        Assert.Equal(FindingStatus.Improvable, dc.Status);
        Assert.Equal("Meilleures performances", dc.Current);
        Assert.Equal("ms-settings:powersleep", dc.SettingsPage);
    }

    /// <summary>
    /// Portable avec un utilitaire constructeur, qui peut avoir réglé le mode lui-même : tant que la personne n'a rien choisi dans MAUS, c'est
    /// une information. Son choix, une fois fait et contredit, reste signalé.
    /// </summary>
    [Theory]
    [InlineData(LaptopPowerChoice.NotChosen, true)]
    [InlineData(LaptopPowerChoice.NotChosen, true, "B9ECED6F.ArmouryCrate", "Armoury Crate (ASUS)")]
    [InlineData(LaptopPowerChoice.Performance, false)]
    [InlineData(LaptopPowerChoice.PerformanceEverywhere, false)]
    [InlineData(LaptopPowerChoice.Battery, false)]
    public async Task Laptop_modes_are_left_to_the_manufacturer_utility_until_the_person_chooses(LaptopPowerChoice choice, bool left, string package = "E046963F.LenovoCompanion", string name = "Lenovo Vantage")
    {
        // « Performances accrues » : aucun des choix ne l'attend, les deux constats sont en écart.
        var better = PowerSchemes.OverlayBetterPerformance.ToString("D");
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", better)
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayDcPowerScheme", better);
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };

        var findings = await Run(platform, Laptop, registry, packages: new FakePackages().Add(package), choice: choice);
        var without = await Run(platform, Laptop, registry, choice: choice);

        foreach (var id in new[] { "M05.power-mode-ac", "M05.power-mode-dc" })
        {
            var mode = Get(findings, id);
            Assert.Equal((left ? FindingStatus.Info : FindingStatus.Improvable, left), (mode.Status, mode.IsChoice));
            Assert.Equal(left, mode.Advice!.Contains($"Un utilitaire du constructeur peut aussi le changer : {name}. Pour un autre mode", StringComparison.Ordinal));
            Assert.Contains("Paramètres > Système > Batterie et alimentation", mode.Advice, StringComparison.Ordinal);

            // Sans utilitaire, l'écart est signalé ; « Constaté » est le même texte dans les deux cas.
            Assert.Equal((FindingStatus.Improvable, false, mode.Current), (Get(without, id).Status, Get(without, id).IsChoice, Get(without, id).Current));
        }

        Assert.Equal(left || choice == LaptopPowerChoice.Performance, Get(findings, "M05.power-mode-ac").Advice!.EndsWith(FasterModeNote, StringComparison.Ordinal)
            && !Get(findings, "M05.power-mode-dc").Advice!.EndsWith(FasterModeNote, StringComparison.Ordinal));
    }

    /// <summary>Un mode que MAUS conseille déjà reste conforme, utilitaire constructeur ou non ; un mode illisible reste indéterminé.</summary>
    [Fact]
    public async Task A_manufacturer_utility_changes_neither_a_compliant_nor_an_unreadable_mode()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", PowerSchemes.OverlayBestPerformance.ToString("D"))
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayDcPowerScheme", "???");

        var findings = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, Laptop, registry, packages: new FakePackages().Add("E046963F.LenovoCompanion"));

        Assert.Equal(FindingStatus.Ok, Get(findings, "M05.power-mode-ac").Status);
        Assert.Equal(FindingStatus.Unknown, Get(findings, "M05.power-mode-dc").Status);
    }

    /// <summary>
    /// Économiseur d'énergie de Windows actif sur un PC branché : « Meilleures performances » n'est plus dit conforme. C'est peut-être voulu : une
    /// information, jamais un écart. « Constaté » ne change pas, et aucun autre constat ne bouge.
    /// </summary>
    [Theory]
    [InlineData("Portable", "Batterie et alimentation")]
    [InlineData("PC fixe, processeur Intel hybride", "Marche/Arrêt")]
    [InlineData("PC fixe en veille moderne", "Marche/Arrêt")]
    public async Task Best_performance_on_ac_is_not_called_compliant_while_the_energy_saver_is_on(string pc, string page)
    {
        var hardware = pc switch { "Portable" => Laptop, "PC fixe en veille moderne" => Desktop, _ => HybridDesktop };
        var platform = new FakePowerPlatform
        {
            ActiveScheme = PowerSchemes.Balanced,
            EfficiencyClasses = hardware == HybridDesktop ? 2 : 1,
            Capabilities = FakePowerPlatform.Caps(aoAc: hardware == Desktop, s3: hardware != Desktop),
        };

        var (off, on) = await EnergySaverOffThenOn(platform, hardware, PowerSchemes.OverlayBestPerformance, EnglishBalancedOnlyList);

        var (before, after) = (Get(off, "M05.power-mode-ac"), Get(on, "M05.power-mode-ac"));
        Assert.Equal(pc, Get(on, "M05.profile").Current);
        Assert.Equal((FindingStatus.Ok, "Meilleures performances", "Meilleures performances"), (before.Status, before.Current, before.Expected));
        Assert.Equal((FindingStatus.Info, Severity.Info, "Meilleures performances", null), (after.Status, after.Severity, after.Current, after.Expected));
        Assert.Equal((false, false), (after.IsDeviation, after.Fixable));
        Assert.Equal(EnergySaverNote + " " + before.Explanation, after.Explanation);
        Assert.Equal(EnergySaverNote, Maus.Core.Simple.SimpleVerdict.WhyOf(after));
        Assert.Equal($"Rien à faire si c'est votre choix. Sinon, désactivez l'économiseur d'énergie dans Paramètres > Système > {page}.", after.Advice);
        Assert.Equal("ms-settings:powersleep", after.SettingsPage);
        Assert.Equal(Json(off.Except([before])), Json(on.Except([after])));
    }

    /// <summary>
    /// Les autres verdicts du mode sur secteur restent ce qu'ils étaient. Couper l'économiseur passe avant leur conseil : tant qu'il est actif,
    /// Windows ne laisse pas changer de mode. Une valeur illisible reste illisible.
    /// </summary>
    [Fact]
    public async Task Other_verdicts_on_ac_are_kept_while_the_energy_saver_is_on()
    {
        foreach (var (hardware, package, status, isChoice) in new[]
        {
            (Laptop, "Autre.Application", FindingStatus.Improvable, false),
            (Laptop, "E046963F.LenovoCompanion", FindingStatus.Info, true),
            (X3DDesktop, "Autre.Application", FindingStatus.Info, false),
        })
        {
            var (off, on) = await EnergySaverOffThenOn(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, hardware, PowerSchemes.OverlayBalanced, FrenchList, package);

            var (before, after) = (Get(off, "M05.power-mode-ac"), Get(on, "M05.power-mode-ac"));
            Assert.Equal((status, isChoice), (before.Status, before.IsChoice));
            Assert.Equal((before.Status, before.IsChoice, before.Current, before.Expected), (after.Status, after.IsChoice, after.Current, after.Expected));
            Assert.Equal(EnergySaverNote + " " + before.Explanation, after.Explanation);
            Assert.StartsWith("Rien à faire si c'est votre choix. Sinon, désactivez l'économiseur d'énergie dans Paramètres > Système > ", after.Advice, StringComparison.Ordinal);
            Assert.EndsWith(before.Advice is null ? "." : ". " + before.Advice, after.Advice, StringComparison.Ordinal);
            Assert.Equal(Json(off.Except([before])), Json(on.Except([after])));
        }

        // Le choix « autonomie » était dit conforme : lui aussi devient une information.
        var (battery, saving) = await EnergySaverOffThenOn(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, Laptop, PowerSchemes.OverlayBalanced, FrenchList, choice: LaptopPowerChoice.Battery);
        Assert.Equal((FindingStatus.Ok, FindingStatus.Info), (Get(battery, "M05.power-mode-ac").Status, Get(saving, "M05.power-mode-ac").Status));

        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", "???");
        var unreadable = Get(await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, EnergySaverOn = true }, Laptop, registry), "M05.power-mode-ac");
        Assert.Equal((FindingStatus.Unknown, "Valeur du mode d'alimentation illisible.", null), (unreadable.Status, unreadable.Explanation, unreadable.Advice));
    }

    /// <summary>
    /// Fixe ordinaire : le mode sur secteur n'a pas de constat à lui, celui du mode de gestion le dit à sa place, avec la même règle. Un autre mode
    /// qu'« Utilisation normale », s'il est à changer, garde sa raison : l'étape Plan la reprend pour décrire sa correction.
    /// </summary>
    [Fact]
    public async Task Ordinary_desktop_tells_the_energy_saver_with_its_power_plan()
    {
        foreach (var (scheme, overlay, list, was, becomes) in new[]
        {
            (PowerSchemes.Balanced, PowerSchemes.OverlayBestPerformance, FrenchList, FindingStatus.Ok, FindingStatus.Info),
            (PowerSchemes.HighPerformance, PowerSchemes.OverlayBalanced, FrenchList, FindingStatus.Ok, FindingStatus.Info),
            (PowerSchemes.Balanced, PowerSchemes.OverlayBalanced, EnglishBalancedOnlyList, FindingStatus.Ok, FindingStatus.Info),
            (PowerSchemes.Balanced, PowerSchemes.OverlayBalanced, FrenchList, FindingStatus.Info, FindingStatus.Info),
            (PowerSchemes.Balanced, PowerSchemes.OverlayBestEfficiency, FrenchList, FindingStatus.Improvable, FindingStatus.Improvable),
        })
        {
            var (off, on) = await EnergySaverOffThenOn(new FakePowerPlatform { ActiveScheme = scheme }, Desktop, overlay, list);

            var (before, after) = (Get(off, "M05.power-plan"), Get(on, "M05.power-plan"));
            Assert.Equal((was, was == FindingStatus.Info), (before.Status, before.IsChoice));
            Assert.Equal((becomes, before.IsChoice, before.Current, was == FindingStatus.Ok ? null : before.Expected), (after.Status, after.IsChoice, after.Current, after.Expected));
            Assert.Equal(EnergySaverNote + " " + before.Explanation, after.Explanation);
            Assert.Equal("Rien à faire si c'est votre choix. Sinon, désactivez l'économiseur d'énergie dans Paramètres > Système > Marche/Arrêt." + (before.Advice is null ? null : " " + before.Advice), after.Advice);
            Assert.Equal("ms-settings:powersleep", after.SettingsPage);
            Assert.Equal(Json(off.Except([before])), Json(on.Except([after])));
        }

        var (saver, still) = await EnergySaverOffThenOn(new FakePowerPlatform { ActiveScheme = PowerSchemes.PowerSaver }, Desktop, PowerSchemes.OverlayBalanced, FrenchList);
        Assert.Equal(FindingStatus.Improvable, Get(saver, "M05.power-plan").Status);
        Assert.Equal(Json(saver), Json(still));

        var registry = new FakeRegistry().Deny(RegistryHive.LocalMachine, $@"{PowerModule.SchemesKey}\{PowerSchemes.HighPerformance:D}");
        var unreadable = Get(await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, EnergySaverOn = true }, registry: registry), "M05.power-plan");
        Assert.Equal((FindingStatus.Unknown, null), (unreadable.Status, unreadable.Advice));
        Assert.DoesNotContain("économiseur", unreadable.Explanation, StringComparison.Ordinal);
    }

    /// <summary>
    /// Sur batterie, l'économiseur est normal ; avant la 24H2, il s'arrête quand le PC est branché ; et ce qui n'a pas pu être lu ne prouve
    /// rien. Chaque constat reste alors exactement ce qu'il était.
    /// </summary>
    [Theory]
    [InlineData(false, true, 26200, 0)]
    [InlineData(null, true, 26200, 0)]
    [InlineData(true, true, 22631, 0)]
    [InlineData(true, true, 0, 0)]
    [InlineData(true, null, 26200, 1)]
    [InlineData(true, false, 26200, 1)]
    public async Task Nothing_changes_unless_the_energy_saver_is_known_to_be_on_while_plugged_in(bool? pluggedIn, bool? energySaverOn, int build, int reads)
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", PowerSchemes.OverlayBestPerformance.ToString("D"));
        foreach (var hardware in new[] { Laptop, HybridDesktop, X3DDesktop, Desktop })
        {
            var context = TestContext.Create(registry, hardware: hardware, windows: new WindowsInfo("Windows 11 Pro", "Professional", "Test", build, 1));
            var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, EfficiencyClasses = hardware == HybridDesktop ? 2 : 1 };
            var usual = await new PowerModule(platform).DetectAsync(context, CancellationToken.None);

            var tested = new FakePowerPlatform { ActiveScheme = platform.ActiveScheme, EfficiencyClasses = platform.EfficiencyClasses, PluggedIn = pluggedIn, EnergySaverOn = energySaverOn };
            var findings = await new PowerModule(tested).DetectAsync(context, CancellationToken.None);

            Assert.Equal(Json(usual), Json(findings));
            Assert.Equal(reads, tested.EnergySaverReads);
        }
    }

    /// <summary>
    /// Avant la 24H2, ou quand Windows ne répond pas, le mode effectif dit encore l'économiseur quand il vaut « Économiseur d'énergie » : le mode sur
    /// secteur n'est plus dit conforme à côté. « Meilleure efficacité énergétique » ne prouve rien, et une réponse claire de Windows passe avant.
    /// </summary>
    [Theory]
    [InlineData(22631, true, true, (int)EffectivePowerMode.BatterySaver, 0, true)]
    [InlineData(26200, true, null, (int)EffectivePowerMode.BatterySaver, 1, true)]
    [InlineData(26200, true, false, (int)EffectivePowerMode.BatterySaver, 1, false)]
    [InlineData(22631, false, null, (int)EffectivePowerMode.BatterySaver, 0, false)]
    [InlineData(22631, null, null, (int)EffectivePowerMode.BatterySaver, 0, false)]
    [InlineData(22631, true, null, (int)EffectivePowerMode.BetterBattery, 0, false)]
    [InlineData(26200, true, null, (int)EffectivePowerMode.BetterBattery, 1, false)]
    public async Task The_effective_mode_tells_the_energy_saver_when_windows_gives_no_other_answer(int build, bool? pluggedIn, bool? energySaverOn, int mode, int reads, bool told)
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", PowerSchemes.OverlayBestPerformance.ToString("D"));
        foreach (var hardware in new[] { Laptop, HybridDesktop, Desktop })
        {
            var context = TestContext.Create(registry, hardware: hardware, windows: new WindowsInfo("Windows 11 Pro", "Professional", "Test", build, 1));
            var platform = new FakePowerPlatform
            {
                ActiveScheme = PowerSchemes.Balanced,
                EfficiencyClasses = hardware == HybridDesktop ? 2 : 1,
                EffectiveMode = (EffectivePowerMode)mode,
                PluggedIn = false,
            };
            var onBattery = await new PowerModule(platform).DetectAsync(context, CancellationToken.None);

            (platform.PluggedIn, platform.EnergySaverOn) = (pluggedIn, energySaverOn);
            var findings = await new PowerModule(platform).DetectAsync(context, CancellationToken.None);

            var id = hardware == Desktop ? "M05.power-plan" : "M05.power-mode-ac";
            var (before, after) = (Get(onBattery, id), Get(findings, id));
            Assert.Equal(FindingStatus.Ok, before.Status);
            Assert.Equal(
                (told ? FindingStatus.Info : FindingStatus.Ok, before.Current, told ? EnergySaverNote + " " + before.Explanation : before.Explanation),
                (after.Status, after.Current, after.Explanation));
            Assert.Equal(Json(told ? onBattery.Except([before]) : onBattery), Json(told ? findings.Except([after]) : findings));
            Assert.Equal(reads, platform.EnergySaverReads);
        }
    }

    /// <summary>« Constaté » n'a pas changé : une marque « voulu » posée avant que l'économiseur soit actif vaut toujours.</summary>
    [Theory]
    [InlineData(true, "M05.power-mode-ac", "Équilibré (réglage par défaut)")]
    [InlineData(false, "M05.power-plan", "Utilisation normale (mode Équilibré)")]
    public async Task A_wanted_mark_still_holds_while_the_energy_saver_is_on(bool laptop, string id, string current)
    {
        var marked = UserPreferences.Default with { Acknowledged = [new Acknowledgement(id, current, DateTimeOffset.UnixEpoch, "fr")] };
        var commands = new FakeCommands().Answer("powercfg /list", FrenchList);
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, EnergySaverOn = true };

        var findings = await Run(platform, laptop ? Laptop : Desktop, commands: commands);

        var finding = Get(Acknowledgements.Apply(new ModuleResult("M05", "Alimentation", findings, TimeSpan.Zero), marked).Findings, id);
        Assert.Equal((FindingStatus.Info, FindingStatus.Improvable), (finding.Status, finding.AcknowledgedFrom));
        Assert.StartsWith(EnergySaverNote, finding.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Portable à deux groupes de cœurs X3D : sans choix de la personne, MAUS ne conseille pas de mode sur secteur, comme sur un fixe.</summary>
    [Theory]
    [InlineData("AMD Ryzen 9 9955HX3D 16-Core Processor")]
    [InlineData("AMD Ryzen 9 7945HX3D with Radeon Graphics")]
    public async Task X3D_laptop_gets_the_same_information_as_the_desktop_until_the_person_chooses(string cpu)
    {
        var laptop = Laptop with { Cpu = new CpuInfo(cpu, HardwareVendor.Amd, 16, 32) };
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };

        var ac = Get(await Run(platform, laptop), "M05.power-mode-ac");
        Assert.Equal((FindingStatus.Info, (string?)null, (string?)null), (ac.Status, ac.Advice, ac.Expected));
        Assert.Equal(Get(await Run(platform, X3DDesktop), "M05.power-mode-ac").Explanation, ac.Explanation);
        Assert.Equal("Équilibré (réglage par défaut)", ac.Current);

        Assert.Equal(FindingStatus.Improvable, Get(await Run(platform, laptop, choice: LaptopPowerChoice.Performance), "M05.power-mode-ac").Status);
        Assert.Equal(FindingStatus.Ok, Get(await Run(platform, laptop, choice: LaptopPowerChoice.Battery), "M05.power-mode-ac").Status);
        Assert.Equal(FindingStatus.Improvable, Get(await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance }, laptop), "M05.power-plan").Status);

        // Après un choix non plus, rien n'est dit « proposé » : MAUS ne propose rien à ce processeur sur secteur.
        foreach (var choice in new[] { LaptopPowerChoice.NotChosen, LaptopPowerChoice.Battery, LaptopPowerChoice.Performance })
        {
            var findings = await Run(platform, laptop, choice: choice);
            Assert.DoesNotContain("(proposé)", Get(findings, "M05.laptop-choice").Explanation, StringComparison.Ordinal);
            Assert.DoesNotContain("« Meilleures performances » sur secteur", Get(findings, "M05.power-plan").Explanation, StringComparison.Ordinal);
            Assert.Contains("(proposé)", Get(await Run(platform, Laptop, choice: choice), "M05.laptop-choice").Explanation, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Le même portable, sans choix : aucun constat du module ne propose « Meilleures performances » sur secteur, et « Constaté » n'annonce pas une
    /// proposition que la fenêtre du portable ne fait plus sur ce processeur.
    /// </summary>
    [Fact]
    public async Task X3D_laptop_without_a_choice_is_offered_no_mode_on_ac_anywhere()
    {
        var laptop = Laptop with { Cpu = new CpuInfo("AMD Ryzen 9 9955HX3D 16-Core Processor", HardwareVendor.Amd, 16, 32) };
        var packages = new FakePackages().Add("B9ECED6F.ArmouryCrate");
        string[] offers = ["propose « Meilleures performances »", "« Meilleures performances » sur secteur", "(proposé)", "« Performance »", "Choisir « Meilleures performances »"];
        string[] sameFound = ["M05.power-plan", "M05.oem-utility", "M05.profile"];
        static string Said(Finding finding) => finding.Expected + " " + finding.Explanation + " " + finding.Advice;

        foreach (var scheme in new[] { PowerSchemes.Balanced, PowerSchemes.PowerSaver, PowerSchemes.HighPerformance })
        {
            var platform = new FakePowerPlatform { ActiveScheme = scheme };
            var findings = await Run(platform, laptop, packages: packages);
            Assert.All(findings, f => Assert.DoesNotContain(offers, o => Said(f).Contains(o, StringComparison.Ordinal)));

            Assert.Equal("pas encore choisi", Get(findings, "M05.laptop-choice").Current);

            // Ailleurs, même « Constaté » qu'un autre portable, et les propositions reviennent avec un choix ou un autre processeur.
            var ordinary = await Run(platform, Laptop, packages: packages);
            Assert.All(sameFound, id => Assert.Equal(Get(ordinary, id).Current, Get(findings, id).Current));
            Assert.Contains("proposition par défaut", Get(ordinary, "M05.laptop-choice").Current, StringComparison.Ordinal);
            Assert.Contains(ordinary, f => offers.Any(o => Said(f).Contains(o, StringComparison.Ordinal)));
            Assert.Contains("« Performance »", Get(await Run(platform, laptop, packages: packages, choice: LaptopPowerChoice.Performance), "M05.oem-utility").Advice, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Laptop_battery_saving_mode_is_accepted()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", "ded574b5-45a0-4f42-8737-46345c09c238")
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayDcPowerScheme", "961cc777-2547-4f9d-8174-7d86181b8a7a");

        var findings = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, Laptop, registry);

        Assert.Equal(FindingStatus.Ok, Get(findings, "M05.power-mode-dc").Status);
        Assert.Equal("Meilleure efficacité énergétique", Get(findings, "M05.power-mode-dc").Current);
    }

    [Fact]
    public async Task Laptop_on_high_performance_is_improvable_and_modes_are_not_evaluated()
    {
        var findings = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance }, Laptop);

        Assert.Equal(FindingStatus.Improvable, Get(findings, "M05.power-plan").Status);
        Assert.DoesNotContain(findings, f => f.Id is "M05.power-mode-ac" or "M05.power-mode-dc");
    }

    [Fact]
    public async Task Unreadable_overlays_are_admin_required()
    {
        var registry = new FakeRegistry().Deny(RegistryHive.LocalMachine, PowerModule.SchemesKey);

        var findings = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, Laptop, registry);

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M05.power-mode-ac").Status);
        Assert.Equal(FindingStatus.Unknown, Get(findings, "M05.power-mode-dc").Status);
    }

    [Fact]
    public async Task Garbled_overlay_value_is_unknown()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", "pas un GUID");

        var findings = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, Laptop, registry);

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M05.power-mode-ac").Status);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M05.power-mode-dc").Status);
    }

    [Fact]
    public async Task Modern_standby_desktop_without_high_performance_accepts_balanced()
    {
        var commands = new FakeCommands().Answer("powercfg /list", EnglishBalancedOnlyList);
        var platform = new FakePowerPlatform { Capabilities = FakePowerPlatform.Caps(aoAc: true, s3: false) };

        var findings = await Run(platform, commands: commands);

        Assert.Equal(FindingStatus.Ok, Get(findings, "M05.power-plan").Status);
        Assert.Equal("Balanced", Get(findings, "M05.power-plan").Current);
        Assert.Equal(FindingStatus.Improvable, Get(findings, "M05.power-mode-ac").Status);
        Assert.Equal("PC fixe en veille moderne", Get(findings, "M05.profile").Current);
    }

    [Fact]
    public async Task Desktop_without_high_performance_expects_what_the_fix_can_do()
    {
        // Fixe sans veille moderne dont Windows ne propose qu'« Utilisation normale », réglé sur « Économie d'énergie ».
        var commands = new FakeCommands().Answer("powercfg /list", EnglishBalancedOnlyList);
        var audit = TestContext.Create(commands: commands, hardware: Desktop);

        var before = new PowerModule(new FakePowerPlatform { ActiveScheme = PowerSchemes.PowerSaver });
        var findings = await before.DetectAsync(audit, CancellationToken.None);
        var change = before.Plan(audit, findings).Single(c => c.Id == "M05.power-plan");
        Assert.Equal(FindingStatus.Improvable, Get(findings, "M05.power-plan").Status);
        Assert.Equal("Utilisation normale", Get(findings, "M05.power-plan").Expected);
        Assert.True(change.Recommended);

        // La correction appliquée, le nouvel audit la confirme et n'a plus rien à proposer.
        var after = new PowerModule(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced });
        findings = await after.DetectAsync(audit, CancellationToken.None);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M05.power-plan").Status);
        Assert.Null(Get(findings, "M05.power-plan").Advice);
        Assert.DoesNotContain(after.Plan(audit, findings), c => c.Id == "M05.power-plan");

        var applied = new Maus.Core.Fixes.ApplyResult(null, [new(change.Id, change.Title, Maus.Core.Fixes.ChangeStatus.Applied, "ok", change.Effect)], null);
        var verified = Maus.Core.Fixes.FixVerification.CompareWithAudit([change], applied, [new ModuleResult("M05", "Alimentation", findings, TimeSpan.Zero)], audit.Windows);
        Assert.Equal(Maus.Core.Fixes.EffectCheck.Confirmed, Assert.Single(verified).Check);
    }

    [Fact]
    public async Task Desktop_with_only_a_copy_of_ultimate_performance_accepts_balanced()
    {
        var commands = new FakeCommands().Answer("powercfg /list", EnglishBalancedOnlyList + $"Power Scheme GUID: {UltimateCopy}  (Ultimate Performance)\n");

        var balanced = Get(await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, commands: commands), "M05.power-plan");
        var ultimate = Get(await Run(new FakePowerPlatform { ActiveScheme = new Guid(UltimateCopy) }, commands: commands), "M05.power-plan");

        Assert.Equal(FindingStatus.Ok, balanced.Status);
        Assert.Equal(FindingStatus.Ok, ultimate.Status);
        Assert.Contains("Performances optimales", ultimate.Expected, StringComparison.Ordinal); // Un mode accepté est cité dans ce qui est attendu.
        Assert.DoesNotContain("Performances optimales", balanced.Expected, StringComparison.Ordinal);
    }

    /// <summary>Un mode accepté est cité dans ce qui est attendu, et l'explication ne le dit pas absent.</summary>
    [Theory]
    [InlineData(true, false, "Haute performance")]
    [InlineData(true, true, "Performances optimales")]
    [InlineData(false, false, "Haute performance")]
    [InlineData(false, true, "Performances optimales")]
    public async Task Accepted_faster_plan_is_named_in_what_is_expected(bool hybrid, bool ultimate, string name)
    {
        // Veille moderne : le mode actif n'est pas celui que powercfg a listé.
        var commands = new FakeCommands().Answer("powercfg /list", EnglishBalancedOnlyList);
        var platform = new FakePowerPlatform
        {
            ActiveScheme = ultimate ? PowerSchemes.UltimatePerformance : PowerSchemes.HighPerformance,
            EfficiencyClasses = hybrid ? 2 : 1,
            Capabilities = FakePowerPlatform.Caps(aoAc: !hybrid, s3: hybrid),
        };

        var findings = await Run(platform, hybrid ? HybridDesktop : Desktop, commands: commands);

        var plan = Get(findings, "M05.power-plan");
        Assert.Equal(hybrid ? "PC fixe, processeur Intel hybride" : "PC fixe en veille moderne", Get(findings, "M05.profile").Current);
        Assert.Equal(FindingStatus.Ok, plan.Status);
        Assert.Contains(name, plan.Expected, StringComparison.Ordinal);
        Assert.DoesNotContain("n'expose pas", plan.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Balanced_is_unknown_when_the_list_of_plans_cannot_be_read()
    {
        var registry = new FakeRegistry().Deny(RegistryHive.LocalMachine, $@"{PowerModule.SchemesKey}\{PowerSchemes.HighPerformance:D}");

        var plan = Get(await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced }, registry: registry), "M05.power-plan");

        Assert.Equal(FindingStatus.Unknown, plan.Status);
    }

    [Fact]
    public async Task Power_saver_with_an_unreadable_list_of_plans_expects_what_the_fix_can_do()
    {
        var registry = new FakeRegistry().Deny(RegistryHive.LocalMachine, $@"{PowerModule.SchemesKey}\{PowerSchemes.HighPerformance:D}");
        var audit = TestContext.Create(registry, hardware: Desktop);
        var module = new PowerModule(new FakePowerPlatform { ActiveScheme = PowerSchemes.PowerSaver });

        var findings = await module.DetectAsync(audit, CancellationToken.None);

        var plan = Get(findings, "M05.power-plan");
        Assert.Equal(FindingStatus.Improvable, plan.Status);
        Assert.Equal("Utilisation normale", plan.Expected);
        Assert.Contains("n'a pas pu être lue", plan.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("ne propose pas", plan.Explanation, StringComparison.Ordinal);
        Assert.Contains("« Utilisation normale »", module.Plan(audit, findings).Single(c => c.Id == "M05.power-plan").Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Intel_hybrid_desktop_is_described_and_balanced_is_accepted()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", "ded574b5-45a0-4f42-8737-46345c09c238");
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, EfficiencyClasses = 2 };

        var findings = await Run(platform, HybridDesktop, registry);

        Assert.Equal(FindingStatus.Ok, Get(findings, "M05.power-plan").Status);
        Assert.Equal(FindingStatus.Ok, Get(findings, "M05.power-mode-ac").Status);
        Assert.Equal(FindingStatus.Info, Get(findings, "M05.hybrid-cpu").Status);
        Assert.Equal("PC fixe, processeur Intel hybride", Get(findings, "M05.profile").Current);
    }

    /// <summary>
    /// Veille moderne et « Haute performance » absente d'une liste bien lue : le mode n'est pas cité. La seule absence dans la liste, ou
    /// une liste illisible, ne suffit pas.
    /// </summary>
    [Theory]
    [InlineData(true, EnglishBalancedOnlyList, false)]
    [InlineData(true, FrenchList, true)]
    [InlineData(false, EnglishBalancedOnlyList, true)]
    [InlineData(true, null, true)]
    public async Task High_performance_is_not_mentioned_to_a_hybrid_pc_in_modern_standby_that_lacks_it(bool modernStandby, string? list, bool mentioned)
    {
        var commands = list is null ? new FakeCommands() : new FakeCommands().Answer("powercfg /list", list);
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.PowerSaver, EfficiencyClasses = 2, Capabilities = FakePowerPlatform.Caps(aoAc: modernStandby, s3: !modernStandby) };

        var findings = await Run(platform, HybridDesktop, commands: commands);

        var plan = Get(findings, "M05.power-plan");
        Assert.Equal(FindingStatus.Improvable, plan.Status);
        Assert.Equal("PC fixe, processeur Intel hybride", Get(findings, "M05.profile").Current);
        Assert.All(
            new[] { plan.Expected, plan.Explanation, plan.Advice, Get(findings, "M05.hybrid-cpu").Explanation },
            text => Assert.Equal(mentioned, text!.Contains("Haute performance", StringComparison.Ordinal)));
        Assert.Contains("« Utilisation normale »", plan.Advice, StringComparison.Ordinal);
    }

    /// <summary>Sur un portable, seule « Utilisation normale » est attendue : la page ne dit pas que l'autre mode convient aussi.</summary>
    [Fact]
    public async Task High_performance_is_not_said_to_suit_a_hybrid_laptop_told_to_leave_it()
    {
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance, EfficiencyClasses = 2 };

        var findings = await Run(platform, HybridDesktop with { FormFactor = FormFactor.Laptop, HasBattery = true }, commands: new FakeCommands().Answer("powercfg /list", FrenchList));

        Assert.Equal(FindingStatus.Improvable, Get(findings, "M05.power-plan").Status);
        var hybrid = Get(findings, "M05.hybrid-cpu").Explanation;
        Assert.DoesNotContain("Haute performance", hybrid, StringComparison.Ordinal);
        Assert.Contains("« Utilisation normale »", hybrid, StringComparison.Ordinal);
    }

    /// <summary>Portable : les explications citent les modes du choix enregistré, comme les constats « sur secteur » et « sur batterie ».</summary>
    [Theory]
    [InlineData(LaptopPowerChoice.NotChosen, "« Meilleures performances » sur secteur et « Équilibré » sur batterie")]
    [InlineData(LaptopPowerChoice.Performance, "« Meilleures performances » sur secteur et « Équilibré » sur batterie")]
    [InlineData(LaptopPowerChoice.PerformanceEverywhere, "« Meilleures performances » sur secteur et sur batterie")]
    [InlineData(LaptopPowerChoice.Battery, "« Équilibré » sur secteur et « Meilleure efficacité énergétique » sur batterie")]
    public async Task Laptop_explanations_follow_the_choice_already_made(LaptopPowerChoice choice, string modes)
    {
        var laptop = HybridDesktop with { FormFactor = FormFactor.Laptop, HasBattery = true };
        foreach (var scheme in new[] { PowerSchemes.Balanced, PowerSchemes.HighPerformance })
        {
            var findings = await Run(new FakePowerPlatform { ActiveScheme = scheme, EfficiencyClasses = 2 }, laptop, commands: new FakeCommands().Answer("powercfg /list", FrenchList), choice: choice);

            var plan = Get(findings, "M05.power-plan");
            Assert.Equal(scheme == PowerSchemes.Balanced ? FindingStatus.Ok : FindingStatus.Improvable, plan.Status);
            Assert.Contains(modes, plan.Explanation, StringComparison.Ordinal);
            var battery = choice == LaptopPowerChoice.Battery;
            Assert.Equal(!battery, plan.Explanation.Contains("« Meilleures performances »", StringComparison.Ordinal));
            Assert.Equal(!battery, (plan.Explanation + plan.Advice).Contains("consommer un peu plus", StringComparison.Ordinal));
            var hybrid = Get(findings, "M05.hybrid-cpu").Explanation;
            Assert.Equal(!battery, hybrid.Contains("« Meilleures performances »", StringComparison.Ordinal));
            Assert.Contains("« Utilisation normale »", hybrid, StringComparison.Ordinal);
        }
    }

    /// <summary>PC fixe : un choix de portable resté enregistré ne change aucune explication.</summary>
    [Fact]
    public async Task A_laptop_choice_left_on_a_desktop_changes_no_explanation()
    {
        var commands = new FakeCommands().Answer("powercfg /list", FrenchList);
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, EfficiencyClasses = 2 };

        var expected = await Run(platform, HybridDesktop, commands: commands);
        var findings = await Run(platform, HybridDesktop, commands: commands, choice: LaptopPowerChoice.Battery);

        Assert.Equal(expected.Select(f => (f.Id, f.Explanation, f.Advice)), findings.Select(f => (f.Id, f.Explanation, f.Advice)));
    }

    /// <summary>Ce qui reste un écart : « Économie d'énergie » ou un mode personnalisé sur un fixe, et « Utilisation normale » n'y est un choix que sur un fixe ordinaire.</summary>
    [Fact]
    public async Task Only_balanced_on_an_ordinary_desktop_is_left_to_choice()
    {
        var listed = new FakeCommands().Answer("powercfg /list", FrenchList);
        async Task<Finding> PlanOf(Guid scheme, HardwareProfile hardware, int classes = 1) =>
            Get(await Run(new FakePowerPlatform { ActiveScheme = scheme, EfficiencyClasses = classes }, hardware, commands: listed), "M05.power-plan");

        Assert.True((await PlanOf(PowerSchemes.Balanced, Desktop)).IsChoice);
        foreach (var plan in new[]
        {
            await PlanOf(PowerSchemes.PowerSaver, Desktop),
            await PlanOf(new Guid("0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0"), Desktop),
            await PlanOf(PowerSchemes.HighPerformance, X3DDesktop),
            await PlanOf(PowerSchemes.PowerSaver, HybridDesktop, classes: 2),
            await PlanOf(PowerSchemes.HighPerformance, Laptop),
        })
        {
            Assert.Equal((FindingStatus.Improvable, false), (plan.Status, plan.IsChoice));
        }

        // Processeur Intel hybride et veille moderne : « Équilibré » sur secteur garde son verdict.
        var hybrid = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, EfficiencyClasses = 2 }, HybridDesktop, commands: listed, packages: new FakePackages().Add("B9ECED6F.ArmouryCrate"));
        Assert.Equal((FindingStatus.Improvable, false), (Get(hybrid, "M05.power-mode-ac").Status, Get(hybrid, "M05.power-mode-ac").IsChoice));
        var standby = await Run(
            new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, Capabilities = FakePowerPlatform.Caps(aoAc: true, s3: false) }, Desktop,
            commands: new FakeCommands().Answer("powercfg /list", EnglishBalancedOnlyList));
        Assert.Equal((FindingStatus.Improvable, false), (Get(standby, "M05.power-mode-ac").Status, Get(standby, "M05.power-mode-ac").IsChoice));
    }

    [Fact]
    public async Task Fast_startup_with_hibernation_is_left_to_choice()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, PowerModule.SessionPowerKey, "HiberbootEnabled", 1);
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance, Capabilities = FakePowerPlatform.Caps(hiberFile: true) };

        var findings = await Run(platform, registry: registry);

        var fastStartup = Get(findings, "M05.fast-startup");
        Assert.Equal((FindingStatus.Info, true, "au choix de l'utilisateur"), (fastStartup.Status, fastStartup.IsChoice, fastStartup.Expected));
        Assert.True(fastStartup.Fixable);
        Assert.StartsWith("Ce n'est pas un défaut", fastStartup.Advice, StringComparison.Ordinal);
        Assert.Equal("activé", fastStartup.Current);
        Assert.Contains("plus lent", fastStartup.Advice, StringComparison.Ordinal);
        Assert.Null(fastStartup.SettingsPage);
    }

    [Fact]
    public async Task Fast_startup_without_hibernation_has_no_effect()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, PowerModule.SessionPowerKey, "HiberbootEnabled", 1);

        var findings = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance }, registry: registry);

        var fastStartup = Get(findings, "M05.fast-startup");
        Assert.Equal(FindingStatus.Ok, fastStartup.Status);
        Assert.Contains("sans effet", fastStartup.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fast_startup_uses_the_registry_when_capabilities_are_missing()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, PowerModule.PowerKey, "HibernateEnabled", 1);
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance, Capabilities = null };

        var findings = await Run(platform, registry: registry);

        var fastStartup = Get(findings, "M05.fast-startup");
        Assert.True(fastStartup.IsChoice);
        Assert.Equal("activé (réglage Windows par défaut)", fastStartup.Current);
    }

    [Fact]
    public async Task Fast_startup_disabled_is_compliant_and_denied_is_unknown()
    {
        var disabled = new FakeRegistry().Set(RegistryHive.LocalMachine, PowerModule.SessionPowerKey, "HiberbootEnabled", 0);
        var denied = new FakeRegistry().Deny(RegistryHive.LocalMachine, PowerModule.SessionPowerKey);
        var policyDenied = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, PowerModule.SessionPowerKey, "HiberbootEnabled", 0)
            .Deny(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System");
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance, Capabilities = FakePowerPlatform.Caps(hiberFile: true) };

        Assert.Equal(FindingStatus.Ok, Get(await Run(platform, registry: disabled), "M05.fast-startup").Status);
        Assert.Equal(FindingStatus.Unknown, Get(await Run(platform, registry: denied), "M05.fast-startup").Status);
        Assert.Equal(FindingStatus.Unknown, Get(await Run(platform, registry: policyDenied), "M05.fast-startup").Status);
    }

    /// <summary>La stratégie « Exiger l'utilisation du démarrage rapide » passe devant le réglage du PC ; MAUS le dit et n'écrit rien.</summary>
    [Theory]
    [InlineData(1, 0, true, "activé", false, true)]
    [InlineData(1, 1, true, "activé", false, true)]
    [InlineData(1, null, true, "activé", false, true)]
    [InlineData(1, 0, false, "activé, mais sans effet (veille prolongée désactivée)", false, false)]
    [InlineData(0, 0, true, "désactivé", false, false)]
    [InlineData(0, 1, true, "activé", true, true)]
    [InlineData(null, 0, true, "désactivé", false, false)]
    public async Task Fast_startup_required_by_a_policy_is_never_called_off(int? policy, int? local, bool hibernation, string current, bool fixable, bool deviates)
    {
        var registry = new FakeRegistry();
        if (policy is { } required)
        {
            registry.Set(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "HiberbootEnabled", required);
        }

        if (local is { } setting)
        {
            registry.Set(RegistryHive.LocalMachine, PowerModule.SessionPowerKey, "HiberbootEnabled", setting);
        }

        var context = TestContext.Create(registry);
        var module = new PowerModule(new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance, Capabilities = FakePowerPlatform.Caps(hiberFile: hibernation) });
        var findings = await module.DetectAsync(context, CancellationToken.None);

        var fastStartup = Get(findings, "M05.fast-startup");
        Assert.Equal((current, fixable), (fastStartup.Current, fastStartup.Fixable));
        Assert.Equal((deviates ? FindingStatus.Info : FindingStatus.Ok, deviates), (fastStartup.Status, fastStartup.IsChoice));

        // « Activé, mais sans effet » est conforme : rien d'« attendu » ne vient le contredire.
        Assert.Equal(current == "désactivé" ? "désactivé" : fixable ? "au choix de l'utilisateur" : null, fastStartup.Expected);

        // La stratégie est citée une fois : dans le conseil, que l'accueil simple montre seul, ou dans l'explication s'il n'y a pas de conseil.
        const string cited = "Une stratégie de ce PC demande le démarrage rapide";
        Assert.Equal(policy == 1 && deviates, fastStartup.Advice?.StartsWith(cited, StringComparison.Ordinal) == true);
        Assert.Equal(policy == 1 && !deviates, fastStartup.Explanation.Contains(cited, StringComparison.Ordinal));
        Assert.Equal(fixable, module.Plan(context, findings).Any(c => c.Id == "M05.fast-startup"));
        Assert.Equal(deviates, fastStartup.Advice is not null);
        Assert.Equal(policy == 1 && local is null ? "activé (réglage Windows par défaut)" : null, fastStartup.FormerCurrent);
    }

    [Fact]
    public async Task Oem_utilities_are_found_by_package_service_or_installed_program()
    {
        var packages = new FakePackages().Add("B9ECED6F.ArmouryCrate");
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, $@"{OemPowerUtilities.ServicesKey}\AWCCService", "Start", 2)
            .Set(RegistryHive.LocalMachine, $@"{OemPowerUtilities.UninstallKey}\{{0F4F0C8A-0000-4E1B-A1F5-000000000000}}", "DisplayName", "OMEN Gaming Hub");

        var findings = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance }, registry: registry, packages: packages);

        var oem = Get(findings, "M05.oem-utility");
        Assert.Equal(FindingStatus.Info, oem.Status);
        Assert.Equal("Armoury Crate (ASUS), Alienware Command Center (Dell), OMEN Gaming Hub (HP)", oem.Current);
        Assert.NotNull(oem.Advice);
    }

    /// <summary>
    /// Le conseil suit le choix déjà fait ; sans choix, il n'en fait pas à la place de la personne, comme pour le mode d'alimentation. Sur un PC
    /// fixe, un choix de portable resté enregistré ne compte pas.
    /// </summary>
    [Theory]
    [InlineData(true, LaptopPowerChoice.NotChosen, "choisissez dans l'utilitaire le profil qui vous convient.")]
    [InlineData(true, LaptopPowerChoice.Performance, "choisissez le profil « Performance » (ou équivalent)")]
    [InlineData(true, LaptopPowerChoice.PerformanceEverywhere, "choisissez le profil « Performance » (ou équivalent)")]
    [InlineData(true, LaptopPowerChoice.Battery, "choisissez le profil silencieux ou économe (ou équivalent)")]
    [InlineData(false, LaptopPowerChoice.Battery, "choisissez dans l'utilitaire le profil qui vous convient.")]
    public async Task Oem_and_profile_advice_follow_the_choice_already_made(bool laptop, LaptopPowerChoice choice, string advised)
    {
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };

        var findings = await Run(platform, laptop ? Laptop : Desktop, packages: new FakePackages().Add("B9ECED6F.ArmouryCrate"), choice: choice);

        Assert.Contains(advised, Get(findings, "M05.oem-utility").Advice, StringComparison.Ordinal);

        // Le type de PC n'annonce aucune question : « Votre choix pour l'alimentation du portable » dit où et quand choisir.
        Assert.Null(Get(findings, "M05.profile").Advice);
    }

    /// <summary>PC fixe, Ryzen X3D à deux groupes de cœurs ou non : l'utilitaire du fabricant n'est pas conseillé autrement que le mode d'alimentation.</summary>
    [Fact]
    public async Task A_desktop_is_left_free_to_choose_the_profile_of_the_oem_utility()
    {
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };
        var packages = new FakePackages().Add("B9ECED6F.ArmouryCrate");

        foreach (var desktop in new[] { X3DDesktop, Desktop })
        {
            var oem = Get(await Run(platform, desktop, packages: packages), "M05.oem-utility");

            Assert.Equal("Armoury Crate (ASUS)", oem.Current);
            Assert.Equal("MAUS n'écrase pas leurs réglages : choisissez dans l'utilitaire le profil qui vous convient.", oem.Advice);
        }
    }

    [Fact]
    public async Task No_oem_utility_is_reported_as_such()
    {
        var registry = new FakeRegistry().Deny(RegistryHive.LocalMachine, OemPowerUtilities.UninstallKey);

        var findings = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance }, registry: registry);

        Assert.Equal("aucun détecté", Get(findings, "M05.oem-utility").Current);
        Assert.Null(Get(findings, "M05.oem-utility").Advice);
    }

    [Theory]
    [InlineData((int)EffectivePowerMode.GameMode, "Mode Jeu (un jeu est au premier plan)")]
    [InlineData((int)EffectivePowerMode.MaxPerformance, "Performances maximales")]
    [InlineData((int)EffectivePowerMode.BetterBattery, "Meilleure efficacité énergétique")]
    public async Task Effective_mode_is_described(int mode, string expected)
    {
        var findings = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance, EffectiveMode = (EffectivePowerMode)mode });

        Assert.Equal(expected, Get(findings, "M05.effective-mode").Current);
        Assert.Equal(FindingStatus.Info, Get(findings, "M05.effective-mode").Status);
    }

    [Fact]
    public async Task Ups_battery_on_a_desktop_is_explained()
    {
        var hardware = Desktop with { HasBattery = true };
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.HighPerformance, Capabilities = FakePowerPlatform.Caps(ups: true) };

        var findings = await Run(platform, hardware);

        Assert.Contains("onduleur", Get(findings, "M05.profile").Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Scheme_list_is_parsed_in_french_and_english()
    {
        var french = PowerSchemes.ParseList(FrenchList);
        Assert.Equal(4, french.Count);
        Assert.Equal("Économie d'énergie", french[2].Name);
        Assert.Equal(new Guid(UltimateCopy), french.Single(s => s.IsActive).Guid);
        Assert.Equal("Performances optimales", french[3].Name);

        var english = PowerSchemes.ParseList(EnglishBalancedOnlyList);
        Assert.Equal(new ListedScheme(PowerSchemes.Balanced, "Balanced", true), Assert.Single(english));

        Assert.Empty(PowerSchemes.ParseList("Erreur : accès refusé"));
    }

    [Theory]
    [InlineData("381b4222-f694-41f0-9685-ff5bb260df2e", null, null, "Balanced")]
    [InlineData("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", null, null, "HighPerformance")]
    [InlineData("a1841308-3541-4fab-bc81-f71556f20b4a", null, null, "PowerSaver")]
    [InlineData("e9a42b02-d5df-448d-aa00-03f14749eb61", null, null, "UltimatePerformance")]
    [InlineData(UltimateCopy, @"@%SystemRoot%\system32\powrprof.dll,-19,Ultimate Performance", "Mon mode", "UltimatePerformance")]
    [InlineData(UltimateCopy, @"@C:\WINDOWS\system32\powrprof.dll,-13,High performance", null, "HighPerformance")]
    [InlineData(UltimateCopy, @"@%SystemRoot%\system32\powrprof.dll,-15,Balanced", null, "Balanced")]
    [InlineData(UltimateCopy, null, "Haute performance", "HighPerformance")]
    [InlineData(UltimateCopy, null, "Performances optimales", "UltimatePerformance")]
    [InlineData(UltimateCopy, "Mon mode jeu", null, "Other")]
    [InlineData(UltimateCopy, null, null, "Other")]
    public void Schemes_are_classified(string scheme, string? registryName, string? displayName, string expected) =>
        Assert.Equal(Enum.Parse<SchemeKind>(expected), PowerSchemes.Classify(new Guid(scheme), registryName, displayName));

    [Fact]
    public void Overlay_labels_match_windows_settings()
    {
        Assert.Equal("Équilibré", PowerSchemes.OverlayLabel(Guid.Empty));
        Assert.Equal("Meilleures performances", PowerSchemes.OverlayLabel(PowerSchemes.OverlayBestPerformance));
        Assert.Equal("Meilleure efficacité énergétique", PowerSchemes.OverlayLabel(PowerSchemes.OverlayBestEfficiency));
        Assert.StartsWith("mode inconnu", PowerSchemes.OverlayLabel(PowerSchemes.HighPerformance), StringComparison.Ordinal);
    }

    [Fact]
    public void Power_capabilities_are_read_at_their_native_offsets()
    {
        var buffer = new byte[PowerCapabilities.NativeSize];
        buffer[5] = 1;
        buffer[8] = 1;
        buffer[20] = 1;
        buffer[30] = 1;

        var capabilities = PowerCapabilities.Parse(buffer);

        Assert.Equal(new PowerCapabilities(true, true, false, true, false), capabilities);
        Assert.Null(PowerCapabilities.Parse(new byte[16]));
    }

    /// <summary>
    /// Seules les trois valeurs documentées disent quelque chose. Un autre réglage (ici l'ancien économiseur de batterie), une autre taille ou une
    /// structure coupée ne disent rien.
    /// </summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, null)]
    [InlineData(-1, null)]
    public void Energy_saver_status_is_read_from_the_native_setting(int value, bool? expected)
    {
        const string energySaver = "550e8400-e29b-41d4-a716-446655440000";

        Assert.Equal(expected, EnergySaver.Parse(Setting(energySaver, 4, value)));
        Assert.Null(EnergySaver.Parse(Setting("e00958c0-c213-4ace-ac77-fecced2eeea5", 4, value)));
        Assert.Null(EnergySaver.Parse(Setting(energySaver, 1, value)));
        Assert.Null(EnergySaver.Parse(Setting(energySaver, 4, value).AsSpan(0, 20)));
        Assert.Null(EnergySaver.Parse([]));

        static byte[] Setting(string id, int size, int value)
        {
            var buffer = new byte[24];
            new Guid(id).TryWriteBytes(buffer);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(16), size);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(20), value);
            return buffer;
        }
    }

    /// <summary>
    /// Lecture du vrai Windows : un Windows 11 à partir de la 24H2 répond dès l'abonnement. Une version plus ancienne, ou un serveur (GitHub
    /// Actions), peut se taire : rien n'est alors levé.
    /// </summary>
    [Fact]
    public void Windows_says_if_its_energy_saver_is_on_without_administrator_rights()
    {
        var windows = WindowsInfo.Read(new WindowsRegistryReader());

        var on = new Win32PowerPlatform().IsEnergySaverOn(TimeSpan.FromSeconds(5));

        Assert.True(on is not null || windows.Build < 26100 || windows.EditionId.StartsWith("Server", StringComparison.Ordinal));
    }

    [Fact]
    public void Efficiency_classes_are_counted_per_core()
    {
        Assert.Equal(1, ProcessorTopology.CountEfficiencyClasses(Topology((0, 0), (0, 0), (0, 0))));
        Assert.Equal(2, ProcessorTopology.CountEfficiencyClasses(Topology((0, 1), (0, 1), (0, 0))));

        // Une autre relation (cache, par exemple) n'est pas un cœur et n'est pas comptée.
        Assert.Equal(1, ProcessorTopology.CountEfficiencyClasses(Topology((0, 0), (2, 5))));
        Assert.Equal(0, ProcessorTopology.CountEfficiencyClasses([]));
    }

    [Fact]
    public void Profile_follows_form_factor_and_cpu()
    {
        var listed = PowerSchemes.ParseList(FrenchList);
        var modernStandby = FakePowerPlatform.Caps(aoAc: true);

        Assert.Equal(PowerModule.PowerProfile.Laptop, PowerModule.DetermineProfile(Laptop, false, null, null));
        Assert.Equal(PowerModule.PowerProfile.DesktopX3D, PowerModule.DetermineProfile(X3DDesktop, false, null, null));
        Assert.Equal(PowerModule.PowerProfile.DesktopHybrid, PowerModule.DetermineProfile(HybridDesktop, true, null, null));
        Assert.Equal(PowerModule.PowerProfile.Desktop, PowerModule.DetermineProfile(Desktop, false, modernStandby, listed));
        Assert.Equal(PowerModule.PowerProfile.Desktop, PowerModule.DetermineProfile(Desktop, false, modernStandby, null));
        Assert.Equal(PowerModule.PowerProfile.Unknown, PowerModule.DetermineProfile(new HardwareProfile(), false, null, null));
    }

    [Fact]
    public void Module_identity_matches_the_specification()
    {
        var module = new PowerModule(new FakePowerPlatform());

        Assert.Equal("M05", module.Id);
        Assert.Equal("Alimentation", module.Title);
        Assert.Equal(50, module.Order);
    }

    [Theory]
    [InlineData(true, "non comptés en veille moderne")]
    [InlineData(false, "0 réveil(s) ces 30 derniers jours")]
    public async Task Wakes_are_counted_only_with_classic_sleep(bool modernStandby, string expected)
    {
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, Capabilities = FakePowerPlatform.Caps(aoAc: modernStandby, s3: !modernStandby) };

        Assert.Equal(expected, Get(await Run(platform), WakeReport.Id).Current);
    }

    /// <summary>Type de veille non lu et aucun réveil noté : « 0 réveil » n'est pas affirmé, comme le constat voisin sur la veille moderne.</summary>
    [Fact]
    public async Task Wakes_are_not_said_zero_when_the_kind_of_sleep_is_unknown()
    {
        var findings = await Run(new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, Capabilities = null });

        Assert.Equal(FindingStatus.Unknown, Get(findings, "M05.modern-standby").Status);
        Assert.Equal((FindingStatus.Unknown, null), (Get(findings, WakeReport.Id).Status, Get(findings, WakeReport.Id).Current));
    }

    private static Task<IReadOnlyList<Finding>> Run(
        FakePowerPlatform platform,
        HardwareProfile? hardware = null,
        FakeRegistry? registry = null,
        FakeCommands? commands = null,
        FakeCim? cim = null,
        FakePackages? packages = null,
        LaptopPowerChoice choice = LaptopPowerChoice.NotChosen) =>
        new PowerModule(platform).DetectAsync(
            TestContext.Create(registry, cim, commands, hardware: hardware ?? Desktop, packages: packages).WithPreferences(UserPreferences.Default with { LaptopPower = choice }),
            CancellationToken.None);

    /// <summary>Les constats du même PC branché, économiseur d'énergie éteint puis actif.</summary>
    private static async Task<(IReadOnlyList<Finding> Off, IReadOnlyList<Finding> On)> EnergySaverOffThenOn(
        FakePowerPlatform platform, HardwareProfile hardware, Guid acMode, string list, string package = "Autre.Application", LaptopPowerChoice choice = LaptopPowerChoice.NotChosen)
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", acMode.ToString("D"));
        var commands = new FakeCommands().Answer("powercfg /list", list);
        var packages = new FakePackages().Add(package);
        var off = await Run(platform, hardware, registry, commands, packages: packages, choice: choice);
        platform.EnergySaverOn = true;
        return (off, await Run(platform, hardware, registry, commands, packages: packages, choice: choice));
    }

    private static string Json(IEnumerable<Finding> findings) => JsonSerializer.Serialize(findings);

    private static Finding Get(IReadOnlyList<Finding> findings, string id) => findings.Single(f => f.Id == id);

    /// <summary>Tampon SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX : entrées de 48 octets (relation, classe d'efficacité).</summary>
    private static byte[] Topology(params (int Relationship, byte EfficiencyClass)[] entries)
    {
        const int size = 48;
        var buffer = new byte[entries.Length * size];
        for (var i = 0; i < entries.Length; i++)
        {
            var offset = i * size;
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset), entries[i].Relationship);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset + 4), size);
            buffer[offset + 9] = entries[i].EfficiencyClass;
        }

        return buffer;
    }
}
