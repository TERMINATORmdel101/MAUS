using Maus.Core.Hardware;
using Maus.Core.Modules.M05Power;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M05Power;

public class PowerFixTests
{
    private const string SessionPower = @"SYSTEM\CurrentControlSet\Control\Session Manager\Power";

    private static readonly HardwareProfile Laptop = new()
    {
        FormFactor = FormFactor.Laptop,
        HasBattery = true,
        Cpu = new CpuInfo("AMD Ryzen 7 5800H with Radeon Graphics", HardwareVendor.Amd, 8, 16),
    };

    private static readonly HardwareProfile Desktop = new()
    {
        FormFactor = FormFactor.Desktop,
        Cpu = new CpuInfo("Intel(R) Core(TM) i7-8700K CPU @ 3.70GHz", HardwareVendor.Intel, 6, 12),
    };

    private static FakeRegistry RegistryWithHighPerformance() =>
        new FakeRegistry().Set(RegistryHive.LocalMachine, $@"{PowerModule.SchemesKey}\{PowerSchemes.HighPerformance:D}", "FriendlyName", "Haute performance");

    [Fact]
    public async Task Laptop_returns_to_balanced_and_fast_startup_is_disabled_then_restored()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, SessionPower, "HiberbootEnabled", 1);
        var platform = new FakePowerPlatform
        {
            ActiveScheme = PowerSchemes.HighPerformance,
            Capabilities = FakePowerPlatform.Caps(hiberFile: true),
        };
        var audit = TestContext.Create(registry, hardware: Laptop);

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new PowerModule(platform), audit, registry, power: platform);

        var scheme = plan.Single(c => c.Id == "M05.power-plan");
        Assert.True(scheme.Recommended);
        Assert.Equal(PowerSchemes.Balanced.ToString("D"), scheme.Writes.Single().Value!.Data);

        // Proposé, jamais coché d'avance : l'allumage peut en être ralenti. Le gain ne promet pas de vitesse.
        var fastStartup = plan.Single(c => c.Id == "M05.fast-startup");
        Assert.Equal((false, true), (fastStartup.Recommended, fastStartup.IsChoice));
        Assert.EndsWith("À choisir seulement si vous préférez un démarrage complet à chaque allumage.", fastStartup.Description, StringComparison.Ordinal);
        Assert.Equal("Démarrages plus propres, sans gain de vitesse.", fastStartup.Gain);
        Assert.Equal("L'allumage peut être un peu plus lent.", fastStartup.Risk);
        Assert.Equal(PowerSchemes.HighPerformance, platform.ActiveScheme);
    }

    [Fact]
    public async Task Custom_plan_that_may_come_from_the_manufacturer_is_offered_but_not_preselected()
    {
        // Copie renommée par le fabricant : MAUS ne sait pas ce qu'elle règle, il propose d'en changer sans pré-cocher.
        var custom = new Guid("0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0");
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, $@"{PowerModule.SchemesKey}\{custom:D}", "FriendlyName", "Mode du fabricant");
        var platform = new FakePowerPlatform { ActiveScheme = custom };
        var audit = TestContext.Create(registry, hardware: Laptop);
        var module = new PowerModule(platform);

        var findings = await module.DetectAsync(audit, CancellationToken.None);
        var finding = findings.Single(f => f.Id == "M05.power-plan");
        Assert.Contains("fabricant du PC", finding.Explanation, StringComparison.Ordinal);

        var scheme = module.Plan(audit, findings).Single(c => c.Id == "M05.power-plan");
        Assert.False(scheme.Recommended);
        Assert.Equal(PowerSchemes.Balanced.ToString("D"), scheme.Writes.Single().Value!.Data);
        Assert.Contains("MAUS propose d'en changer", finding.Explanation, StringComparison.Ordinal);

        // PC géré, ou mode imposé par une stratégie : MAUS ne propose rien, l'explication ne parle pas d'un choix qui n'existe pas.
        var managed = TestContext.Create(registry, hardware: Laptop with { IsManaged = true });
        var policy = TestContext.Create(
            new FakeRegistry()
                .Set(RegistryHive.LocalMachine, $@"{PowerModule.SchemesKey}\{custom:D}", "FriendlyName", "Mode du fabricant")
                .Set(RegistryHive.LocalMachine, PowerModule.PowerPolicyKey, "ActivePowerScheme", custom.ToString("D")),
            hardware: Laptop);
        foreach (var context in new[] { managed, policy })
        {
            var locked = (await module.DetectAsync(context, CancellationToken.None)).Single(f => f.Id == "M05.power-plan");
            Assert.Contains("fabricant du PC", locked.Explanation, StringComparison.Ordinal);
            Assert.DoesNotContain("MAUS propose d'en changer", locked.Explanation, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("high", Maus.Core.Preferences.LaptopPowerChoice.NotChosen, false)]
    [InlineData("high", Maus.Core.Preferences.LaptopPowerChoice.Battery, true)]
    [InlineData("saver", Maus.Core.Preferences.LaptopPowerChoice.NotChosen, false)]
    [InlineData("saver", Maus.Core.Preferences.LaptopPowerChoice.Battery, true)]
    public async Task Laptop_in_a_set_mode_with_a_manufacturer_utility_is_not_preselected_unless_the_person_chose(string mode, Maus.Core.Preferences.LaptopPowerChoice choice, bool preselected)
    {
        // MAUS écrit ne pas écraser les réglages de ces utilitaires : sans choix de la personne, le passage à « Utilisation normale » est proposé, pas coché.
        var platform = new FakePowerPlatform { ActiveScheme = mode == "high" ? PowerSchemes.HighPerformance : PowerSchemes.PowerSaver };
        var audit = TestContext.Create(hardware: Laptop, packages: new FakePackages().Add("B9ECED6F.ArmouryCrate"))
            .WithPreferences(Maus.Core.Preferences.UserPreferences.Default with { LaptopPower = choice });
        var module = new PowerModule(platform);

        var findings = await module.DetectAsync(audit, CancellationToken.None);
        var scheme = module.Plan(audit, findings).Single(c => c.Id == "M05.power-plan");

        Assert.Equal(preselected, scheme.Recommended);
        Assert.Equal(PowerSchemes.Balanced.ToString("D"), scheme.Writes.Single().Value!.Data);
        Assert.Equal(preselected, findings.Single(f => f.Id == "M05.power-plan").Fixable);
    }

    [Fact]
    public async Task Desktop_high_performance_is_offered_but_not_preselected()
    {
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };
        var audit = TestContext.Create(RegistryWithHighPerformance(), hardware: Desktop);
        var module = new PowerModule(platform);

        var findings = await module.DetectAsync(audit, CancellationToken.None);
        var plan = module.Plan(audit, findings);

        var scheme = plan.Single(c => c.Id == "M05.power-plan");
        Assert.Equal((false, true), (scheme.Recommended, scheme.IsChoice));
        Assert.Equal(findings.Single(f => f.Id == scheme.Id).Explanation, scheme.Description);
        Assert.Equal(PowerModule.FasterModeNote, scheme.Risk);
        Assert.Equal(PowerSchemes.HighPerformance.ToString("D"), scheme.Writes.Single().Value!.Data);
    }

    /// <summary>L'économiseur d'énergie actif est dit par le constat ; la correction, qui n'y touche pas, reste décrite comme sans lui.</summary>
    [Fact]
    public async Task A_fix_is_not_described_by_the_energy_saver_it_leaves_as_it_is()
    {
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };
        var audit = TestContext.Create(RegistryWithHighPerformance(), hardware: Desktop);
        var module = new PowerModule(platform);
        var usual = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None)).Single(c => c.Id == "M05.power-plan");

        platform.EnergySaverOn = true;
        var findings = await module.DetectAsync(audit, CancellationToken.None);

        Assert.StartsWith("L'économiseur d'énergie de Windows est actif", findings.Single(f => f.Id == "M05.power-plan").Explanation, StringComparison.Ordinal);
        Assert.Equal(usual.Description, module.Plan(audit, findings).Single(c => c.Id == "M05.power-plan").Description);
    }

    /// <summary>Fixe tel que Windows le règle : aucun point perdu, rien de coché, et les deux corrections choisies se font puis s'annulent.</summary>
    [Fact]
    public async Task A_new_desktop_loses_no_point_for_its_power_settings_and_both_fixes_can_be_undone()
    {
        var registry = RegistryWithHighPerformance().Set(RegistryHive.LocalMachine, SessionPower, "HiberbootEnabled", 1);
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, Capabilities = FakePowerPlatform.Caps(hiberFile: true) };
        var audit = TestContext.Create(registry, hardware: Desktop);
        var engine = new Maus.Core.Engine.AuditEngine([new PowerModule(platform)]);

        var results = await engine.RunAsync(audit);
        Assert.Equal(100, Maus.Core.Reporting.HealthScore.Compute(results));
        Assert.Equal(["M05.fast-startup", "M05.power-plan"], results.SelectMany(r => r.Findings).Where(f => f.IsChoice).Select(f => f.Id).Order(StringComparer.Ordinal));
        var offered = Maus.Core.Fixes.FixEngine.Plan(engine, results, audit);
        var verdict = Maus.Core.Simple.SimpleVerdict.From(results, offered);
        Assert.Empty(verdict.Optimize);
        Assert.Empty(verdict.DoItYourself);

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new PowerModule(platform), audit, registry, power: platform);
        Assert.Equal(2, plan.Count);
        Assert.All(plan, c => Assert.Equal((false, true), (c.Recommended, c.IsChoice)));
        Assert.Equal(PowerSchemes.Balanced, platform.ActiveScheme);
    }

    /// <summary>Marques « voulu » posées quand MAUS comptait ces réglages comme des optimisations.</summary>
    [Theory]
    [InlineData("M05.power-plan", "Utilisation normale (mode Équilibré)")]
    [InlineData("M05.fast-startup", "activé")]
    public async Task An_earlier_mark_still_holds_and_its_fix_is_not_offered(string id, string text)
    {
        var registry = RegistryWithHighPerformance().Set(RegistryHive.LocalMachine, SessionPower, "HiberbootEnabled", 1);
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, Capabilities = FakePowerPlatform.Caps(hiberFile: true) };
        var mark = new Maus.Core.Preferences.Acknowledgement(id, text, new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero), "fr", null);
        var audit = TestContext.Create(registry, hardware: Desktop)
            .WithPreferences(Maus.Core.Preferences.UserPreferences.Default with { Acknowledged = [mark] });
        var engine = new Maus.Core.Engine.AuditEngine([new PowerModule(platform)]);

        var results = await engine.RunAsync(audit);

        Assert.Equal(FindingStatus.Improvable, results.Single().Findings.Single(f => f.Id == id).AcknowledgedFrom);
        var plan = Maus.Core.Fixes.FixEngine.Plan(engine, results, audit);
        Assert.DoesNotContain(plan, c => c.Id == id);
        Assert.Single(plan);
    }

    [Fact]
    public async Task Leaving_power_saver_says_what_a_faster_mode_costs()
    {
        // Sans « Haute performance » : la correction vise « Utilisation normale », et la feuille montre ce « À savoir ».
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.PowerSaver };
        var audit = TestContext.Create(hardware: Desktop);
        var module = new PowerModule(platform);

        async Task<Maus.Core.Fixes.PlannedChange> SchemeAsync() =>
            module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None)).Single(c => c.Id == "M05.power-plan");
        Assert.Equal(PowerModule.FasterModeNote, (await SchemeAsync()).Risk);

        // Un portable en « Haute performance » revient à un mode moins rapide : rien de tel à dire.
        platform.ActiveScheme = PowerSchemes.HighPerformance;
        audit = TestContext.Create(hardware: Laptop);
        Assert.Null((await SchemeAsync()).Risk);
    }

    [Fact]
    public async Task Desktop_without_high_performance_is_not_offered_a_scheme_it_cannot_use()
    {
        // Mode supprimé : ni dans le registre, et le mode actif est déjà la cible de repli.
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };
        var audit = TestContext.Create(hardware: Desktop);
        var module = new PowerModule(platform);

        Assert.DoesNotContain(module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None)), c => c.Id == "M05.power-plan");

        // Autre mode actif : retour à « Utilisation normale », jamais vers le mode absent.
        platform.ActiveScheme = PowerSchemes.PowerSaver;
        var scheme = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None)).Single(c => c.Id == "M05.power-plan");
        Assert.Equal(PowerSchemes.Balanced.ToString("D"), scheme.Writes.Single().Value!.Data);
    }

    [Fact]
    public async Task Powercfg_list_wins_over_the_registry_key()
    {
        // Clé présente, mais mode absent de la liste : le constat le dit, la correction ne le propose pas.
        var commands = new FakeCommands().Answer("powercfg /list", "Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced) *\n");
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };
        var audit = TestContext.Create(RegistryWithHighPerformance(), commands: commands, hardware: Desktop);
        var module = new PowerModule(platform);

        Assert.DoesNotContain(module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None)), c => c.Id == "M05.power-plan");
    }

    [Fact]
    public async Task Missing_scheme_fails_cleanly_and_keeps_the_current_one()
    {
        var registry = RegistryWithHighPerformance();
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced };
        platform.InstalledSchemes.Remove(PowerSchemes.HighPerformance);
        var audit = TestContext.Create(registry, hardware: Desktop);
        var module = new PowerModule(platform);
        var plan = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None));

        var engine = new Maus.Core.Fixes.FixEngine(TestFixContext.Create(audit, registry, power: platform));
        var result = engine.Apply(plan.Where(c => c.Id == "M05.power-plan").ToList(), new Maus.Core.Fixes.ApplyOptions());

        Assert.Equal(Maus.Core.Fixes.ChangeStatus.Failed, result.Changes.Single().Status);
        Assert.Equal(PowerSchemes.Balanced, platform.ActiveScheme);
    }
}

public class LaptopPowerChoiceTests
{
    private static readonly HardwareProfile Laptop = new()
    {
        FormFactor = FormFactor.Laptop,
        HasBattery = true,
        Cpu = new CpuInfo("AMD Ryzen 7 5800H with Radeon Graphics", HardwareVendor.Amd, 8, 16),
    };

    private static async Task<IReadOnlyList<Finding>> Detect(Maus.Core.Preferences.LaptopPowerChoice choice, string ac, string dc)
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayAcPowerScheme", ac)
            .Set(RegistryHive.LocalMachine, PowerModule.SchemesKey, "ActiveOverlayDcPowerScheme", dc);
        var platform = new FakePowerPlatform { ActiveScheme = PowerSchemes.Balanced, Capabilities = FakePowerPlatform.Caps() };
        var audit = TestContext.Create(registry, hardware: Laptop)
            .WithPreferences(Maus.Core.Preferences.UserPreferences.Default with { LaptopPower = choice });
        return await new PowerModule(platform).DetectAsync(audit, CancellationToken.None);
    }

    [Fact]
    public async Task Default_proposal_is_performance_on_ac_and_balanced_on_battery()
    {
        var findings = await Detect(Maus.Core.Preferences.LaptopPowerChoice.NotChosen, PowerSchemes.OverlayBestPerformance.ToString(), Guid.Empty.ToString());

        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M05.power-mode-ac").Status);
        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M05.power-mode-dc").Status);
        Assert.Contains("pas encore choisi", findings.Single(f => f.Id == "M05.laptop-choice").Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Battery_choice_expects_economy_modes()
    {
        var findings = await Detect(Maus.Core.Preferences.LaptopPowerChoice.Battery, PowerSchemes.OverlayBestPerformance.ToString(), Guid.Empty.ToString());

        Assert.Equal(FindingStatus.Improvable, findings.Single(f => f.Id == "M05.power-mode-ac").Status);
        Assert.Equal(FindingStatus.Improvable, findings.Single(f => f.Id == "M05.power-mode-dc").Status);
        Assert.Contains("autonomie", findings.Single(f => f.Id == "M05.power-mode-dc").Expected, StringComparison.Ordinal);
    }

    /// <summary>L'adresse de la page sert au bouton « Ouvrir dans Windows » ; le conseil donne le chemin à suivre, pas l'adresse.</summary>
    [Theory]
    [InlineData(Maus.Core.Preferences.LaptopPowerChoice.NotChosen)]
    [InlineData(Maus.Core.Preferences.LaptopPowerChoice.PerformanceEverywhere)]
    [InlineData(Maus.Core.Preferences.LaptopPowerChoice.Battery)]
    public async Task Advice_gives_the_path_and_the_button_keeps_the_page(Maus.Core.Preferences.LaptopPowerChoice choice)
    {
        // « Performances accrues » : aucun des trois choix ne l'attend, les deux constats sont donc en écart.
        var better = PowerSchemes.OverlayBetterPerformance.ToString();
        var findings = await Detect(choice, better, better);

        foreach (var id in new[] { "M05.power-mode-ac", "M05.power-mode-dc" })
        {
            var mode = findings.Single(f => f.Id == id);
            Assert.Contains("Paramètres > Système > Batterie et alimentation", mode.Advice, StringComparison.Ordinal);
            Assert.Equal(PowerModule.PowerSettingsPage, mode.SettingsPage);
        }

        Assert.DoesNotContain(findings, f => (f.Explanation + f.Advice).Contains("ms-settings:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Performance_everywhere_expects_best_performance_on_battery()
    {
        var findings = await Detect(Maus.Core.Preferences.LaptopPowerChoice.PerformanceEverywhere, PowerSchemes.OverlayBestPerformance.ToString(), PowerSchemes.OverlayBestPerformance.ToString());

        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M05.power-mode-dc").Status);
        Assert.EndsWith(PowerModule.FasterModeNote, findings.Single(f => f.Id == "M05.power-mode-dc").Explanation, StringComparison.Ordinal);
        Assert.Equal("performance partout", findings.Single(f => f.Id == "M05.laptop-choice").Current);
    }
}
