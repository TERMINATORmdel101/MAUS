using Maus.Core.Modules.M04Privacy;
using Maus.Core.Platform;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M04Privacy;

public class PrivacyFixTests
{
    private static FakeRegistry WindowsDefaults() => new FakeRegistry()
        .Set(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry", 3)
        .Set(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Config", "DODownloadMode", 3)
        .Set(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1);

    [Fact]
    public async Task Pro_edition_round_trip_returns_to_the_initial_state()
    {
        var registry = WindowsDefaults();
        var audit = TestContext.Create(registry);

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new PrivacyModule(), audit, registry);

        Assert.Contains(plan, c => c.Id == "M04.advertising-id" && c.Writes.Count == 2);
        Assert.Contains(plan, c => c.Id == "M04.language-list");
        Assert.False(plan.Single(c => c.Id == "M04.web-search").Recommended);
        Assert.Equal("1", plan.Single(c => c.Id == "M04.diagnostic-data").Writes.Single().Value!.Data);
    }

    /// <summary>Chaque correction dit son gain, sans promettre de vitesse ; le nom de la valeur reste dans « Plus de détails ».</summary>
    [Fact]
    public async Task Every_fix_says_its_gain_without_promising_speed()
    {
        var registry = WindowsDefaults();
        var cim = new FakeCim().Answer(PrivacyKeys.RecallQuery, new Dictionary<string, object?> { ["Name"] = "Recall", ["InstallState"] = 1u });
        var audit = TestContext.Create(registry, cim);

        var plan = new PrivacyModule().Plan(audit, await new PrivacyModule().DetectAsync(audit, CancellationToken.None));

        Assert.All(plan, c => Assert.True(c.Gain is { } gain && (gain.Contains("sans gain de vitesse", StringComparison.Ordinal) || gain.StartsWith("Aucun gain de vitesse", StringComparison.Ordinal)), $"{c.Id} : {c.Gain}"));
        Assert.StartsWith("Si les données facultatives sont activées, ", plan.Single(c => c.Id == "M04.diagnostic-logs").Gain, StringComparison.Ordinal);
        Assert.Equal("Moins d'interruptions, sans gain de vitesse.", plan.Single(c => c.Id == "M04.feedback-frequency").Gain);
        Assert.All(plan, c => Assert.All(c.Writes, w => Assert.DoesNotContain(w.Key.Name!, c.Title, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Home_edition_round_trip_returns_to_the_initial_state_and_warns_about_the_policies()
    {
        var registry = WindowsDefaults();
        // 23H2 : la dernière version où l'historique des activités a une correction.
        var audit = TestContext.Create(registry, windows: new WindowsInfo("Windows 11 Famille", "Core", "23H2", 22631, 1000));

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new PrivacyModule(), audit, registry);

        Assert.Contains(plan, c => c.Id == "M04.activity-history");
        Assert.All(plan.Where(c => c.Id is "M04.diagnostic-data" or "M04.web-search" or "M04.activity-history"),
            c => Assert.Contains("n'est pas garanti", c.Description, StringComparison.Ordinal));
        Assert.Contains(plan, c => c.Id == "M04.diagnostic-data");
    }

    [Fact]
    public async Task Enterprise_edition_round_trip_returns_to_the_initial_state()
    {
        var registry = WindowsDefaults();
        var audit = TestContext.Create(registry, windows: new WindowsInfo("Windows 11 Entreprise", "Enterprise", "25H2", 26200, 1000));

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new PrivacyModule(), audit, registry);

        Assert.DoesNotContain("n'est pas garanti", plan.Single(c => c.Id == "M04.diagnostic-data").Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Recall_snapshots_are_blocked_by_policy_with_a_warning_and_restored_by_deleting_it()
    {
        var registry = WindowsDefaults();
        var cim = new FakeCim().Answer(PrivacyKeys.RecallQuery, new Dictionary<string, object?> { ["Name"] = "Recall", ["InstallState"] = 1u });
        var audit = TestContext.Create(registry, cim);

        var (plan, _) = await Fixes.RoundTrip.AssertAsync(new PrivacyModule(), audit, registry);

        var recall = plan.Single(c => c.Id == "M04.recall");
        Assert.False(recall.Recommended);
        Assert.Contains("supprimés", recall.Warning, StringComparison.Ordinal);
        Assert.Equal(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI\DisableAIDataAnalysis", recall.Writes.Single().Key.Describe());
        Assert.Null(registry.GetValue(RegistryHive.LocalMachine, PrivacyKeys.WindowsAiPolicy, "DisableAIDataAnalysis"));
    }

    [Fact]
    public async Task Home_edition_gets_no_policy_only_changes()
    {
        var registry = WindowsDefaults();
        var audit = TestContext.Create(registry, windows: new WindowsInfo("Windows 11 Famille", "Core", "25H2", 26200, 1000));
        var module = new PrivacyModule();

        var plan = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None));

        Assert.DoesNotContain(plan, c => c.Id is "M04.diagnostic-logs" or "M04.delivery-optimization" or "M04.recall");
        Assert.Single(plan.Single(c => c.Id == "M04.advertising-id").Writes);
    }

    /// <summary>
    /// Une stratégie posée fait dire à Paramètres « géré par votre organisation » et grise l'interrupteur : chaque correction qui
    /// en pose une le dit avant d'appliquer, y compris sur Famille ; celles qui n'en posent pas ne le disent pas.
    /// </summary>
    [Theory]
    [InlineData("Professional", "Windows 11 Pro")]
    [InlineData("Core", "Windows 11 Famille")]
    public async Task Every_change_that_sets_a_policy_says_what_settings_will_show(string edition, string name)
    {
        var audit = TestContext.Create(WindowsDefaults(), windows: new WindowsInfo(name, edition, "23H2", 22631, 1000));
        var module = new PrivacyModule();

        var plan = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None));

        Assert.Contains(plan, c => c.SetsPolicy && c.Recommended);
        Assert.All(plan.Where(c => c.SetsPolicy), c => Assert.Contains("gérés par votre organisation", c.Risk, StringComparison.Ordinal));
        Assert.All(plan.Where(c => !c.SetsPolicy), c => Assert.DoesNotContain("organisation", c.Risk ?? string.Empty, StringComparison.Ordinal));
        Assert.Contains("Windows Insider", plan.Single(c => c.Id == "M04.diagnostic-data").Risk, StringComparison.Ordinal);
        Assert.Contains("gérés par votre organisation", plan.Single(c => c.Id == "M04.activity-history").Risk, StringComparison.Ordinal);
    }

    [Fact]
    public void Removing_a_policy_or_writing_outside_policies_is_not_setting_a_policy()
    {
        static Maus.Core.Fixes.PlannedChange With(params Maus.Core.Fixes.SettingWrite[] writes) => new() { Id = "x", ModuleId = "M04", Title = "t", Description = "d", Writes = writes };
        var policy = Maus.Core.Fixes.SettingKey.Registry("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed");
        var plain = Maus.Core.Fixes.SettingKey.Registry("HKCU", @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled");

        Assert.True(With(new Maus.Core.Fixes.SettingWrite(policy, Maus.Core.Fixes.SettingValue.Dword(0))).SetsPolicy);
        Assert.False(With(new Maus.Core.Fixes.SettingWrite(policy, null)).SetsPolicy);
        Assert.False(With(new Maus.Core.Fixes.SettingWrite(plain, Maus.Core.Fixes.SettingValue.Dword(0))).SetsPolicy);

        // Les réglages de l'UAC sont rangés sous « Policies » sans être une stratégie posée : ce sont ceux de son curseur.
        var uac = Maus.Core.Fixes.SettingKey.Registry("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA");
        Assert.False(With(new Maus.Core.Fixes.SettingWrite(uac, Maus.Core.Fixes.SettingValue.Dword(1))).SetsPolicy);
        Assert.True(With(new Maus.Core.Fixes.SettingWrite(uac, Maus.Core.Fixes.SettingValue.Dword(1)), new Maus.Core.Fixes.SettingWrite(policy, Maus.Core.Fixes.SettingValue.Dword(0))).SetsPolicy);
        Assert.Null(Maus.Core.Fixes.PlannedChange.WithPolicyRisk(null, setsPolicy: false));
        Assert.StartsWith("Risque.", Maus.Core.Fixes.PlannedChange.WithPolicyRisk("Risque.", setsPolicy: true), StringComparison.Ordinal);

        // Le risque propre d'une correction se relit seul, là où l'avis général sur les stratégies est déjà donné.
        foreach (var risk in new[] { null, "Risque." })
        {
            var change = new Maus.Core.Fixes.PlannedChange { Id = "M04.x", ModuleId = "M04", Title = "x", Description = "x", Writes = [], Risk = Maus.Core.Fixes.PlannedChange.WithPolicyRisk(risk, setsPolicy: true) };
            Assert.Equal(risk, change.RiskWithoutPolicy());
            Assert.Equal(risk, (change with { Risk = risk }).RiskWithoutPolicy());
        }

        // Le rappel donné avant d'appliquer : rien sans stratégie, au singulier pour une seule correction.
        var sets = With(new Maus.Core.Fixes.SettingWrite(policy, Maus.Core.Fixes.SettingValue.Dword(0)));
        var none = With(new Maus.Core.Fixes.SettingWrite(plain, Maus.Core.Fixes.SettingValue.Dword(0)));
        Assert.Null(Maus.Core.Fixes.PlannedChange.PolicyNoticeFor([none]));
        Assert.Equal(Maus.Core.Fixes.PlannedChange.PolicyRisk, Maus.Core.Fixes.PlannedChange.PolicyNoticeFor([sets]));
        Assert.Equal(Maus.Core.Fixes.PlannedChange.PolicyNotice, Maus.Core.Fixes.PlannedChange.PolicyNoticeFor([sets, none]));
    }

    /// <summary>La correction de la recherche web relit la valeur qu'elle vient d'écrire : ce n'est jamais dit « confirmé », et elle n'est pas proposée deux fois.</summary>
    [Theory]
    [InlineData("Professional", "Windows 11 Pro")]
    [InlineData("Core", "Windows 11 Famille")]
    public async Task The_web_search_fix_is_never_said_confirmed(string edition, string name)
    {
        var registry = WindowsDefaults();
        var audit = TestContext.Create(registry, windows: new WindowsInfo(name, edition, "25H2", 26200, 1000));
        var module = new PrivacyModule();
        var plan = module.Plan(audit, await module.DetectAsync(audit, CancellationToken.None));
        var engine = new Maus.Core.Fixes.FixEngine(TestFixContext.Create(audit, registry));

        var applied = engine.Apply(plan, new Maus.Core.Fixes.ApplyOptions { CreateRestorePoint = false });
        var after = await module.DetectAsync(audit, CancellationToken.None);
        var verified = Maus.Core.Fixes.FixVerification.CompareWithAudit(plan, applied, [new ModuleResult("M04", "t", after, TimeSpan.Zero)], audit.Windows);

        var webSearch = verified.Single(v => v.Outcome.ChangeId == "M04.web-search");
        Assert.Equal(Maus.Core.Fixes.EffectCheck.NotChecked, webSearch.Check);
        Assert.StartsWith("Réglage enregistré ; Microsoft n'en garantit pas l'effet et MAUS ne peut pas le vérifier.", webSearch.Message, StringComparison.Ordinal);
        Assert.Equal(Maus.Core.Fixes.EffectCheck.Confirmed, verified.Single(v => v.Outcome.ChangeId == "M04.start-recommendations").Check);
        Assert.DoesNotContain(module.Plan(audit, after), c => c.Id == "M04.web-search");
    }

    /// <summary>Contrôle intelligent des applications actif (1) ou en évaluation (2) : la limite reste proposée, sans être cochée d'avance.</summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public async Task Diagnostic_data_is_not_preselected_while_smart_app_control_is_in_use(int? state, bool preselected)
    {
        var registry = WindowsDefaults();
        if (state is { } value)
        {
            registry.Set(RegistryHive.LocalMachine, PrivacyKeys.SmartAppControlKey, PrivacyKeys.SmartAppControlValue, value);
        }

        var audit = TestContext.Create(registry);
        var module = new PrivacyModule();
        var findings = await module.DetectAsync(audit, CancellationToken.None);

        var finding = findings.Single(f => f.Id == "M04.diagnostic-data");
        var change = module.Plan(audit, findings).Single(c => c.Id == "M04.diagnostic-data");
        Assert.Equal((FindingStatus.Improvable, preselected), (finding.Status, finding.Fixable));
        Assert.Equal(preselected, change.Recommended);
        Assert.StartsWith("Désactiver « Envoyer des données", finding.Advice, StringComparison.Ordinal);
        Assert.Contains("le Contrôle intelligent des applications de Windows peut rester éteint", finding.Advice, StringComparison.Ordinal);
        Assert.StartsWith("D'après Microsoft, le Contrôle intelligent des applications de Windows peut rester éteint", change.Risk, StringComparison.Ordinal);
        Assert.Equal(!preselected, finding.Advice!.Contains("Diagnostics et commentaires. MAUS peut faire ce changement pour vous. D'après Microsoft", StringComparison.Ordinal));
        Assert.EndsWith("peut demander de réinitialiser le PC.", finding.Advice, StringComparison.Ordinal);
    }

    /// <summary>Valeur illisible : le constat et sa correction restent ceux d'un PC où elle est absente.</summary>
    [Fact]
    public async Task An_unreadable_smart_app_control_state_changes_nothing()
    {
        var registry = WindowsDefaults().Deny(RegistryHive.LocalMachine, PrivacyKeys.SmartAppControlKey);
        var audit = TestContext.Create(registry);

        var finding = (await new PrivacyModule().DetectAsync(audit, CancellationToken.None)).Single(f => f.Id == "M04.diagnostic-data");

        Assert.Equal((FindingStatus.Improvable, true), (finding.Status, finding.Fixable));
    }

    [Fact]
    public async Task Level_zero_is_offered_but_not_preselected_on_enterprise()
    {
        var registry = WindowsDefaults();
        var audit = TestContext.Create(registry, windows: new WindowsInfo("Windows 11 Entreprise", "Enterprise", "25H2", 26200, 1000));
        var module = new PrivacyModule();

        var findings = await module.DetectAsync(audit, CancellationToken.None);
        var diagnostic = module.Plan(audit, findings).Single(c => c.Id == "M04.diagnostic-data");

        // L'offre suit le changement dont elle parle, avant la note sur le Contrôle intelligent des applications.
        Assert.Contains("pas une obligation. MAUS peut faire ce changement pour vous. D'après Microsoft", findings.Single(f => f.Id == "M04.diagnostic-data").Advice, StringComparison.Ordinal);
        Assert.Equal("0", diagnostic.Writes.Single().Value!.Data);
        Assert.False(diagnostic.Recommended);
        Assert.Contains("Contrôle intelligent des applications", diagnostic.Risk, StringComparison.Ordinal);
    }
}
