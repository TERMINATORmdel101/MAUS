using Maus.Core.Hardware;
using Maus.Core.Modules.M07GameBar;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M07GameBar;

public class GameBarFixTests
{
    private const string GameDvr = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    private const string GameBar = @"Software\Microsoft\GameBar";
    private const string Policy = @"SOFTWARE\Policies\Microsoft\Windows\GameDVR";

    [Fact]
    public async Task Profile_1_round_trip_returns_to_the_initial_state()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.CurrentUser, GameDvr, "HistoricalCaptureEnabled", 1)
            .Set(RegistryHive.CurrentUser, GameBar, "AutoGameModeEnabled", 0);
        var audit = TestContext.Create(registry, packages: new FakePackages().Add("Microsoft.XboxGamingOverlay"));

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new GameBarModule(), audit, registry);

        Assert.Contains(plan, c => c.Id == "M07.captures");
        Assert.Contains(plan, c => c.Id == "M07.controller-button");
        var lockChange = plan.Single(c => c.Id == "M07.gamedvr-policy");
        Assert.True(lockChange.Advanced);
        Assert.False(lockChange.Recommended);
    }

    [Fact]
    public async Task Xbox_app_users_keep_captures_and_controller_button()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, GameDvr, "HistoricalCaptureEnabled", 1);
        var audit = TestContext.Create(registry, packages: new FakePackages().Add("Microsoft.XboxGamingOverlay").Add("Microsoft.GamingApp"));
        var module = new GameBarModule();

        var plan = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None));

        Assert.Equal(["M07.background-recording"], plan.Select(c => c.Id));
    }

    [Fact]
    public async Task X3D_removes_the_blocking_policy_and_never_offers_the_lock()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, Policy, "AllowGameDVR", 0)
            .Set(RegistryHive.CurrentUser, GameBar, "AutoGameModeEnabled", 0);
        var hardware = new HardwareProfile
        {
            FormFactor = FormFactor.Desktop,
            Cpu = new CpuInfo("AMD Ryzen 9 7950X3D 16-Core Processor", HardwareVendor.Amd, 16, 32),
        };
        var audit = TestContext.Create(registry, hardware: hardware, packages: new FakePackages().Add("Microsoft.XboxGamingOverlay"));

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new GameBarModule(), audit, registry);

        var removal = plan.Single(c => c.Id == "M07.gamedvr-policy");
        Assert.Null(removal.Writes.Single().Value);
        Assert.Contains(plan, c => c.Id == "M07.game-mode");
    }
}

public class GameBarLockRemovalTests
{
    [Fact]
    public async Task Xbox_app_profile_offers_to_remove_the_recording_lock()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, GameBarKeys.GameDvrPolicy, "AllowGameDVR", 0);
        var audit = TestContext.Create(registry, packages: new FakePackages().Add(GameBarKeys.GameBarPackage).Add(GameBarKeys.XboxAppPackage));
        var module = new GameBarModule();

        var removal = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None)).Single(c => c.Id == "M07.gamedvr-policy");

        Assert.Null(removal.Writes.Single().Value);
    }
}

public class GameBarProfileChoiceTests
{
    private static readonly HardwareProfile X3D = new()
    {
        FormFactor = FormFactor.Desktop,
        Cpu = new CpuInfo("AMD Ryzen 9 7950X3D 16-Core Processor", HardwareVendor.Amd, 16, 32),
    };

    [Fact]
    public async Task User_choice_overrides_the_detected_profile()
    {
        var registry = new FakeRegistry();
        var packages = new FakePackages().Add("Microsoft.XboxGamingOverlay").Add("Microsoft.GamingApp");
        var audit = TestContext.Create(registry, packages: packages)
            .WithPreferences(Maus.Core.Preferences.UserPreferences.Default with { GameBarProfile = 1 });
        var module = new GameBarModule();

        var findings = await module.DetectAsync(audit, CancellationToken.None);
        var plan = module.Plan(audit, findings);

        var profile = findings.Single(f => f.Id == "M07.profile");
        Assert.Equal("Profil de jeu choisi par vous", profile.Title);
        Assert.StartsWith("Profil 1", profile.Current, StringComparison.Ordinal);
        Assert.Contains(plan, c => c.Id == "M07.captures");
        Assert.Contains(plan, c => c.Id == "M07.controller-button");
    }

    [Fact]
    public async Task X3D_owner_can_refuse_profile_3_with_a_warning()
    {
        var audit = TestContext.Create(hardware: X3D, packages: new FakePackages().Add("Microsoft.XboxGamingOverlay"))
            .WithPreferences(Maus.Core.Preferences.UserPreferences.Default with { GameBarProfile = 1 });
        var module = new GameBarModule();

        var findings = await module.DetectAsync(audit, CancellationToken.None);
        var plan = module.Plan(audit, findings);

        Assert.StartsWith("Vous avez choisi un autre profil que celui conseillé pour ce processeur", findings.Single(f => f.Id == "M07.x3d-vcache").Advice, StringComparison.Ordinal);
        Assert.NotNull(plan.Single(c => c.Id == "M07.gamedvr-policy").Warning);
    }

    /// <summary>Un numéro de profil ne se comprend que dans la liste de choix : le nom du profil, « Constaté », est le seul à le porter.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public async Task A_profile_is_said_in_words_never_by_its_number(int choice, bool x3d)
    {
        var audit = TestContext.Create(hardware: x3d ? X3D : null, packages: new FakePackages().Add("Microsoft.XboxGamingOverlay"))
            .WithPreferences(Maus.Core.Preferences.UserPreferences.Default with { GameBarProfile = choice });
        var module = new GameBarModule();
        var findings = await module.DetectAsync(audit, CancellationToken.None);

        var texts = findings.SelectMany(f => new[] { f.Title, f.Expected, f.Explanation, f.Advice })
            .Concat(module.Plan(audit, findings).SelectMany(c => new[] { c.Title, c.Description, c.Risk, c.Warning }));

        Assert.All(texts, text => Assert.DoesNotMatch("(?i)profil [0-9]", text ?? string.Empty));
        Assert.StartsWith($"Profil {choice} : ", findings.Single(f => f.Id == "M07.profile").Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_choice_the_detected_profile_is_used()
    {
        var audit = TestContext.Create(hardware: X3D, packages: new FakePackages().Add("Microsoft.XboxGamingOverlay"));

        var findings = await new GameBarModule().DetectAsync(audit, CancellationToken.None);

        Assert.Equal("Profil de jeu proposé", findings.Single(f => f.Id == "M07.profile").Title);
        Assert.StartsWith("Profil 3", findings.Single(f => f.Id == "M07.profile").Current, StringComparison.Ordinal);
    }
}
