using Maus.Core.Modules.M06Visual;
using Maus.Core.Platform;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules;

public class VisualEffectsModuleTests
{
    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private static FakePackages WithWidgets() => new FakePackages().Add("MicrosoftWindows.Client.WebExperience");

    [Fact]
    public void Declarations_read_on_the_pc_never_lead_outside_what_maus_expects()
    {
        const string Root = VisualEffectDefaults.Root;
        var known = new Dictionary<uint, (uint Set, bool UiParam)> { [SpiGet.MenuAnimation] = (SpiSet.MenuAnimation, false) };
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, Root + @"\Run", "Type", "checkbox").Set(RegistryHive.LocalMachine, Root + @"\Run", "DefaultValue", 1)
            .Set(RegistryHive.LocalMachine, Root + @"\Run", "RegPath", @"Software\Microsoft\Windows\CurrentVersion\Run")
            .Set(RegistryHive.LocalMachine, Root + @"\Run", "ValueName", "Updater").Set(RegistryHive.LocalMachine, Root + @"\Run", "CheckedValue", 1)
            .Set(RegistryHive.LocalMachine, Root + @"\Machine", "Type", "checkbox").Set(RegistryHive.LocalMachine, Root + @"\Machine", "DefaultValue", 1)
            .Set(RegistryHive.LocalMachine, Root + @"\Machine", "HKeyRoot", unchecked((int)0x80000002))
            .Set(RegistryHive.LocalMachine, Root + @"\Machine", "RegPath", Advanced)
            .Set(RegistryHive.LocalMachine, Root + @"\Machine", "ValueName", "Hidden").Set(RegistryHive.LocalMachine, Root + @"\Machine", "CheckedValue", 1)
            .Set(RegistryHive.LocalMachine, Root + @"\Spi", "Type", "checkbox").Set(RegistryHive.LocalMachine, Root + @"\Spi", "DefaultValue", 1)
            .Set(RegistryHive.LocalMachine, Root + @"\Spi", "SPIActionGet", (int)SpiGet.MenuAnimation)
            .Set(RegistryHive.LocalMachine, Root + @"\Spi", "SPIActionSet", 0x2001)
            .Set(RegistryHive.LocalMachine, Root + @"\Sure", "Type", "checkbox").Set(RegistryHive.LocalMachine, Root + @"\Sure", "DefaultValue", 1)
            .Set(RegistryHive.LocalMachine, Root + @"\Sure", "SPIActionGet", (int)SpiGet.MenuAnimation)
            .Set(RegistryHive.LocalMachine, Root + @"\Sure", "SPIActionSet", (int)SpiSet.MenuAnimation);

        var effects = VisualEffectDefaults.Read(registry, known);

        // Seule la déclaration conforme passe : ni une clé Run, ni une autre ruche, ni un code d'écriture inconnu.
        Assert.Equal("Sure", Assert.Single(effects).Name);
    }

    [Fact]
    public async Task Widgets_not_installed_are_not_reported_as_active()
    {
        var findings = await new VisualEffectsModule().DetectAsync(TestContext.Create(packages: new FakePackages()), CancellationToken.None);

        var widgets = findings.Single(f => f.Id == "M06.widgets");
        Assert.Equal(FindingStatus.Ok, widgets.Status);
        Assert.Equal("non installés", widgets.Current);
        Assert.False(widgets.Fixable);
    }

    [Fact]
    public async Task Default_windows_settings_are_left_to_the_user()
    {
        var parameters = new FakeSystemParameters { MinimizeAnimation = true };
        foreach (var action in new[] { SpiGet.DragFullWindows, SpiGet.FontSmoothing, SpiGet.ClientAreaAnimation, SpiGet.MenuAnimation, SpiGet.DropShadow })
        {
            parameters.Values[action] = true;
        }

        var findings = await new VisualEffectsModule().DetectAsync(TestContext.Create(parameters: parameters, packages: WithWidgets()), CancellationToken.None);

        Assert.All(findings.Where(f => f.Id is "M06.taskview" or "M06.widgets" or "M06.minimize-animation" or "M06.menu-animation"), f => Assert.True(f.IsChoice, f.Id));
        Assert.Equal("ms-settings:taskbar", findings.Single(f => f.Id == "M06.widgets").SettingsPage);
        Assert.Null(findings.Single(f => f.Id == "M06.minimize-animation").SettingsPage);
        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M06.keep.fonts").Status);
        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M06.keep.thumbnails").Status);
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable);
    }

    /// <summary>Les navigateurs et d'autres logiciels suivent ce seul réglage : la correction le dit, les autres n'ont rien à dire.</summary>
    [Fact]
    public async Task Turning_off_window_animations_says_that_sites_and_other_programs_follow()
    {
        var parameters = new FakeSystemParameters { MinimizeAnimation = true };
        foreach (var action in new[] { SpiGet.ClientAreaAnimation, SpiGet.MenuAnimation, SpiGet.CursorShadow })
        {
            parameters.Values[action] = true;
        }

        var context = TestContext.Create(parameters: parameters);
        var module = new VisualEffectsModule();
        var plan = module.Plan(context, await module.DetectAsync(context, CancellationToken.None));

        var animations = plan.Single(c => c.Id == "M06.client-animation");
        Assert.False(animations.Recommended);
        Assert.Contains("sites web", animations.Risk, StringComparison.Ordinal);
        Assert.Contains("MAUS", animations.Risk, StringComparison.Ordinal);
        Assert.All(plan.Where(c => c.Id is "M06.menu-animation" or "M06.cursor-shadow" or "M06.minimize-animation"), c => Assert.Null(c.Risk));
    }

    [Fact]
    public async Task Tuned_settings_are_compliant()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton", 0)
            .Set(RegistryHive.CurrentUser, Advanced, "TaskbarAnimations", 0)
            .Set(RegistryHive.CurrentUser, Advanced, "ListviewShadow", 0)
            .Set(RegistryHive.CurrentUser, Advanced, "TaskbarDa", 0)
            .Set(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0)
            .Set(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 3)
            .Set(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0);
        var parameters = new FakeSystemParameters { MinimizeAnimation = false };
        parameters.Values[SpiGet.DragFullWindows] = true;
        parameters.Values[SpiGet.FontSmoothing] = true;
        foreach (var action in new[] { SpiGet.ClientAreaAnimation, SpiGet.MenuAnimation, SpiGet.TooltipAnimation, SpiGet.SelectionFade, SpiGet.CursorShadow, SpiGet.DropShadow, SpiGet.ComboBoxAnimation, SpiGet.ListBoxSmoothScrolling })
        {
            parameters.Values[action] = false;
        }

        var findings = await new VisualEffectsModule().DetectAsync(TestContext.Create(registry, parameters: parameters), CancellationToken.None);

        Assert.All(findings, f => Assert.Equal(FindingStatus.Ok, f.Status));
    }

    [Fact]
    public async Task Widgets_policy_alone_is_enough()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0);

        var findings = await new VisualEffectsModule().DetectAsync(TestContext.Create(registry), CancellationToken.None);

        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M06.widgets").Status);
        Assert.Null(findings.Single(f => f.Id == "M06.widgets").SettingsPage);
    }
}

public class VisualEffectsFixTests
{
    private static FakeSystemParameters WindowsDefaults()
    {
        var parameters = new FakeSystemParameters { MinimizeAnimation = true };
        foreach (var action in new[] { SpiGet.DragFullWindows, SpiGet.FontSmoothing, SpiGet.ClientAreaAnimation, SpiGet.MenuAnimation, SpiGet.TooltipAnimation, SpiGet.SelectionFade, SpiGet.DropShadow, SpiGet.ComboBoxAnimation, SpiGet.ListBoxSmoothScrolling })
        {
            parameters.Values[action] = true;
        }

        parameters.Values[SpiGet.CursorShadow] = false;
        return parameters;
    }

    [Fact]
    public async Task Apply_then_revert_returns_to_the_initial_state()
    {
        var registry = new FakeRegistry()
            .Set(Microsoft.Win32.RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowTaskViewButton", 1)
            .Set(Microsoft.Win32.RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1);
        var parameters = WindowsDefaults();
        var audit = TestContext.Create(registry, parameters: parameters, packages: new FakePackages().Add("MicrosoftWindows.Client.WebExperience"));

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new VisualEffectsModule(), audit, registry, parameters);

        // Mode affiché par « Options de performances » : à part et en dernier, parce que d'autres effets de cette fenêtre sont corrigés.
        Assert.Equal("M06.visualfx-mode", plan[^1].Id);
        Assert.Equal("VisualFXSetting", Assert.Single(plan[^1].Writes).Key.Name);
        Assert.Contains("M06.menu-animation", plan[^1].Follows);
        Assert.DoesNotContain("M06.transparency", plan[^1].Follows);
        var widgets = plan.Single(c => c.Id == "M06.widgets");
        Assert.True(widgets.SetsPolicy);
        Assert.Contains("gérés par votre organisation", widgets.Risk, StringComparison.Ordinal);

        // Windows 11 récent refuse d'écrire cette stratégie : la correction le dit d'abord, aussi là où le rappel des stratégies est retiré.
        Assert.StartsWith("Windows protège ce réglage et peut refuser le changement", widgets.Risk, StringComparison.Ordinal);
        Assert.StartsWith(Maus.Core.Fixes.PlannedChange.ProtectedSettingRisk, widgets.RiskWithoutPolicy(), StringComparison.Ordinal);
        Assert.Contains("ne reviennent pas par Paramètres", widgets.Risk, StringComparison.Ordinal);
        Assert.DoesNotContain("AllowNewsAndInterests", widgets.Risk, StringComparison.Ordinal);
        Assert.DoesNotContain(plan, c => c.Id.StartsWith("M06.keep", StringComparison.Ordinal));
        Assert.Null(registry.GetValue(Microsoft.Win32.RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests"));
    }

    /// <summary>Ce réglage ne change que l'affichage d'une fenêtre de Windows : seul, il n'est ni une optimisation ni une correction.</summary>
    [Fact]
    public async Task The_mode_alone_is_only_information_without_a_correction()
    {
        const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, Advanced, "TaskbarAnimations", 0)
            .Set(RegistryHive.CurrentUser, Advanced, "ListviewShadow", 0)
            .Set(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0);
        var parameters = new FakeSystemParameters { MinimizeAnimation = false };
        parameters.Values[SpiGet.DragFullWindows] = true;
        parameters.Values[SpiGet.FontSmoothing] = true;
        foreach (var action in new[] { SpiGet.ClientAreaAnimation, SpiGet.MenuAnimation, SpiGet.TooltipAnimation, SpiGet.SelectionFade, SpiGet.CursorShadow, SpiGet.DropShadow, SpiGet.ComboBoxAnimation, SpiGet.ListBoxSmoothScrolling })
        {
            parameters.Values[action] = false;
        }

        var audit = TestContext.Create(registry, parameters: parameters);
        var module = new VisualEffectsModule();

        var findings = await module.DetectAsync(audit, CancellationToken.None);
        var mode = findings.Single(f => f.Id == "M06.visualfx-mode");
        Assert.Equal(FindingStatus.Info, mode.Status);
        Assert.False(mode.Fixable);

        // Restent à régler la Vue des tâches et la transparence, qui ne sont pas dans « Options de performances ».
        var plan = module.Plan(audit, findings).Select(c => c.Id).ToList();
        Assert.Contains("M06.transparency", plan);
        Assert.DoesNotContain("M06.visualfx-mode", plan);

        // Une case de cette fenêtre est corrigée : le mode suit, sauf si l'utilisateur l'avait marqué « voulu ».
        registry.Set(RegistryHive.CurrentUser, Advanced, "ListviewShadow", 1);
        findings = await module.DetectAsync(audit, CancellationToken.None);
        Assert.Equal("M06.visualfx-mode", module.Plan(audit, findings)[^1].Id);
        var marked = audit.WithPreferences(Maus.Core.Preferences.UserPreferences.Default with
        {
            Acknowledged = [new("M06.visualfx-mode", "absente", DateTimeOffset.UnixEpoch, "fr")],
        });
        Assert.DoesNotContain(module.Plan(marked, findings), c => c.Id == "M06.visualfx-mode");
    }

    /// <summary>« Optimiser » sur l'accueil simple : le mode suit les effets corrigés, en dernier ; il ne vient jamais seul.</summary>
    [Fact]
    public async Task On_the_simple_home_the_mode_comes_last_with_the_other_effects_of_its_window()
    {
        var module = new VisualEffectsModule();
        var parameters = WindowsDefaults();
        parameters.Values[SpiGet.FontSmoothing] = false;
        var audit = TestContext.Create(parameters: parameters, packages: new FakePackages().Add("MicrosoftWindows.Client.WebExperience"));
        var findings = await module.DetectAsync(audit, CancellationToken.None);
        ModuleResult[] results = [new("M06", module.Title, findings, TimeSpan.Zero)];
        var plan = module.Plan(audit, findings);

        var verdict = Maus.Core.Simple.SimpleVerdict.From(results, plan);
        Assert.Equal(["M06.keep.fonts", "M06.visualfx-mode"], verdict.OptimizeChanges.Select(c => c.Id));
        Assert.DoesNotContain(verdict.Optimize, l => l.FindingId == "M06.visualfx-mode");
        Assert.DoesNotContain(verdict.RepairChanges, c => c.Id == "M06.visualfx-mode");

        // Rien de cette fenêtre à optimiser : ni ligne, ni correction de mode.
        var onlyChoices = findings.Where(f => f.Id != "M06.keep.fonts").ToList();
        var none = Maus.Core.Simple.SimpleVerdict.From([new("M06", module.Title, onlyChoices, TimeSpan.Zero)], module.Plan(audit, onlyChoices));
        Assert.Empty(none.OptimizeChanges);
    }

    [Fact]
    public async Task Drag_and_font_smoothing_use_ui_param_and_are_restored()
    {
        var registry = new FakeRegistry();
        var parameters = WindowsDefaults();
        parameters.Values[SpiGet.FontSmoothing] = false;
        var audit = TestContext.Create(registry, parameters: parameters);
        var module = new VisualEffectsModule();

        var plan = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None));
        var fonts = plan.Single(c => c.Id == "M06.keep.fonts");
        Assert.True(fonts.Writes.Single().Key.SpiUseUiParam);
        Assert.Equal("1", fonts.Writes.Single().Value!.Data);
        Assert.False(plan.Single(c => c.Id == "M06.menu-animation").Writes.Single().Key.SpiUseUiParam);
    }

    [Fact]
    public async Task Windows_defaults_are_read_from_windows_own_declarations_applied_alone_and_reverted()
    {
        const string root = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects";
        const string advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string dsh = @"SOFTWARE\Policies\Microsoft\Dsh";
        var registry = new FakeRegistry();
        void Spi(string name, int defaultValue, uint get, uint set) => registry
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\{name}", "Type", "checkbox")
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\{name}", "DefaultValue", defaultValue)
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\{name}", "SPIActionGet", (int)get)
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\{name}", "SPIActionSet", (int)set);

        Spi("MenuAnimation", 1, SpiGet.MenuAnimation, SpiSet.MenuAnimation);
        Spi("DragFullWindows", 1, SpiGet.DragFullWindows, SpiSet.DragFullWindows);
        Spi("CursorShadow", 0, SpiGet.CursorShadow, SpiSet.CursorShadow);
        Spi("AnimateMinMax", 1, SpiGet.Animation, 0x0049);
        Spi("Unknown", 1, 0x0071, 0x0072);
        registry
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\TaskbarAnimations", "Type", "checkbox")
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\TaskbarAnimations", "DefaultValue", 1)
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\TaskbarAnimations", "HKeyRoot", unchecked((int)0x80000001))
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\TaskbarAnimations", "RegPath", advanced)
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\TaskbarAnimations", "ValueName", "TaskbarAnimations")
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\TaskbarAnimations", "CheckedValue", 1)
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\TaskbarAnimations", "UncheckedValue", 0)
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\ThumbnailsOrIcon", "Type", "checkbox")
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\ThumbnailsOrIcon", "DefaultValue", 1)
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\ThumbnailsOrIcon", "CLSID", "{71E32BAA-73EE-40a1-933C-F166F0192B72}")
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, $@"{root}\DWMEnabled", "DefaultValue", 1)
            .Set(Microsoft.Win32.RegistryHive.CurrentUser, advanced, "TaskbarAnimations", 0)
            .Set(Microsoft.Win32.RegistryHive.LocalMachine, dsh, "AllowNewsAndInterests", 0);
        var parameters = WindowsDefaults();
        parameters.Values[SpiGet.MenuAnimation] = false;
        parameters.MinimizeAnimation = false;
        var audit = TestContext.Create(registry, parameters: parameters);
        var module = new VisualEffectsModule();

        var before = await module.DetectAsync(audit, CancellationToken.None);
        var finding = before.Single(f => f.Id == "M06.windows-defaults");
        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.True(finding.Fixable);
        Assert.Equal("4 réglage(s) différent(s) des valeurs de Windows (5 cases comparées)", finding.Current);

        var change = module.Plan(audit, before).Single(c => c.Id == "M06.windows-defaults");
        Assert.True(change.Advanced);
        Assert.False(change.Recommended);
        Assert.Equal(4, change.Writes.Count);
        Assert.DoesNotContain(change.Writes, w => w.Key.Name == "VisualFXSetting");

        var engine = new Maus.Core.Fixes.FixEngine(TestFixContext.Create(audit, registry, parameters));
        var applied = engine.Apply([change], new Maus.Core.Fixes.ApplyOptions());
        Assert.All(applied.Changes, c => Assert.Equal(Maus.Core.Fixes.ChangeStatus.Applied, c.Status));
        Assert.True(parameters.Values[SpiGet.MenuAnimation]);
        Assert.True(parameters.MinimizeAnimation);
        Assert.Equal(1, registry.GetValue(Microsoft.Win32.RegistryHive.CurrentUser, advanced, "TaskbarAnimations"));
        Assert.Null(registry.GetValue(Microsoft.Win32.RegistryHive.LocalMachine, dsh, "AllowNewsAndInterests"));
        var after = (await module.DetectAsync(audit, CancellationToken.None)).Single(f => f.Id == "M06.windows-defaults");
        Assert.Equal("identiques aux valeurs de Windows (5 cases comparées)", after.Current);
        Assert.False(after.Fixable);

        Assert.True(engine.Revert(applied.Session!.Id).Completed);
        Assert.Equal(
            before.Select(f => (f.Id, f.Status, f.Current)),
            (await module.DetectAsync(audit, CancellationToken.None)).Select(f => (f.Id, f.Status, f.Current)));
    }

    [Fact]
    public async Task Widgets_policy_is_not_proposed_on_home_edition()
    {
        var audit = TestContext.Create(windows: new WindowsInfo("Windows 11 Famille", "Core", "25H2", 26200, 1000));
        var module = new VisualEffectsModule();

        var plan = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None));

        Assert.DoesNotContain(plan, c => c.Id == "M06.widgets");
    }

    [Fact]
    public async Task Findings_with_a_fix_are_marked_fixable()
    {
        var module = new VisualEffectsModule();
        var findings = await module.DetectAsync(TestContext.Create(), CancellationToken.None);

        Assert.True(findings.Single(f => f.Id == "M06.taskview").Fixable);
    }
}
