using Maus.Core.Engine;
using Maus.Core.Fixes;
using Maus.Core.Localization;
using Maus.Core.Modules.M01Audit;
using Maus.Core.Modules.M04Privacy;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Modules.M07GameBar;
using Maus.Core.Modules.M08Bios;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Rules;
using Maus.Core.Tests.Localization;
using Microsoft.Win32;

namespace Maus.Core.Tests.Preferences;

/// <summary>Une marque « voulu » posée sur un texte « Constaté » d'une version précédente vaut toujours pour la même situation, et pour elle seule.</summary>
[Collection(nameof(LanguageSwitch))]
public sealed class FormerCurrentTextsTests
{
    private const string GameBarKey = @"Software\Microsoft\GameBar";
    private static readonly string[] CoreServices = ["CryptSvc", "TrustedInstaller", "Audiosrv", "WSearch", "WinDefend", "mpssvc", "UCPD"];
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private sealed class NoFirmware : IFirmwareVariableReader
    {
        public byte[]? Read(string name, string vendorGuid) => null;
    }

    private static UserPreferences Marked(string id, string former, string? language) =>
        UserPreferences.Default with { Acknowledged = [new Acknowledgement(id, former, DateTimeOffset.UnixEpoch, language)] };

    /// <summary>Audit d'un module avec une marque posée par une version précédente, puis le plan qui en découle.</summary>
    private static async Task<(Finding Finding, IReadOnlyList<string> Plan)> AuditAsync(IAuditModule module, FakeRegistry registry, string id, string former, string? language, FakeCim? cim = null)
    {
        var context = TestContext.Create(registry, cim).WithPreferences(Marked(id, former, language));
        var engine = new AuditEngine([module]);
        var results = await engine.RunAsync(context);
        return (results.Single().Findings.Single(f => f.Id == id), [.. FixEngine.Plan(engine, results, context).Select(c => c.Id)]);
    }

    private static async Task InLanguageAsync(string language, Func<Task> check)
    {
        try
        {
            Texts.Use(language);
            await check();
        }
        finally
        {
            Texts.Use("fr");
        }
    }

    [Theory]
    [InlineData("fr", "absente")]
    [InlineData("en", "missing")]
    [InlineData("es", "ausente")]
    [InlineData("de", "nicht vorhanden")]
    [InlineData("pt-BR", "ausente")]
    public Task A_mark_on_a_missing_value_still_holds_and_gets_no_correction(string language, string former) => InLanguageAsync(language, async () =>
    {
        var (finding, plan) = await AuditAsync(new VisualEffectsModule(), new FakeRegistry(), "M06.transparency", former, language);

        Assert.Equal(FindingStatus.Improvable, finding.AcknowledgedFrom);
        Assert.DoesNotContain("M06.transparency", plan);

        // Le réglage a été posé depuis : ce n'est plus la situation marquée.
        var (changed, changedPlan) = await AuditAsync(
            new VisualEffectsModule(), new FakeRegistry().Set(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency", 1), "M06.transparency", former, language);
        Assert.Null(changed.AcknowledgedFrom);
        Assert.Equal(FindingStatus.Improvable, changed.Status);
        Assert.Contains("M06.transparency", changedPlan);
    });

    [Fact]
    public Task English_marks_on_disabled_still_hold() => InLanguageAsync("en", async () =>
    {
        var secureBoot = new FakeRegistry().Set(RegistryHive.LocalMachine, BiosModule.SecureBootStateKey, "UEFISecureBootEnabled", 0);
        Assert.Equal(FindingStatus.Warning, (await AuditAsync(new BiosModule(new NoFirmware()), secureBoot, "M08.secure-boot", "disabled", "en")).Finding.AcknowledgedFrom);

        var gameMode = new FakeRegistry().Set(RegistryHive.CurrentUser, GameBarKey, "AutoGameModeEnabled", 0);
        Assert.NotNull((await AuditAsync(new GameBarModule(), gameMode, "M07.game-mode", "disabled", "en")).Finding.AcknowledgedFrom);
        Assert.Null((await AuditAsync(new GameBarModule(), gameMode, "M07.game-mode", "enabled", "en")).Finding.AcknowledgedFrom);
    });

    [Fact]
    public Task An_English_mark_on_a_list_of_services_holds_for_the_same_services_only() => InLanguageAsync("en", async () =>
    {
        const string Id = "M01.core-services";
        FakeRegistry Services(params string[] disabled)
        {
            var registry = new FakeRegistry();
            foreach (var name in CoreServices)
            {
                registry.Set(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\" + name, "Start", disabled.Contains(name) ? 4 : 2);
            }

            return registry;
        }

        const string Former = "Audiosrv: disabled; WSearch: disabled";
        var (same, _) = await AuditAsync(new RiskyChangesAuditModule(), Services("Audiosrv", "WSearch"), Id, Former, "en");
        Assert.NotNull(same.AcknowledgedFrom);

        var (more, _) = await AuditAsync(new RiskyChangesAuditModule(), Services("Audiosrv", "WSearch", "mpssvc"), Id, Former, "en");
        Assert.Null(more.AcknowledgedFrom);
    });

    [Fact]
    public Task Spanish_marks_on_switches_never_set_still_hold() => InLanguageAsync("es", async () =>
    {
        var none = new FakeRegistry();
        Assert.Equal(FindingStatus.Improvable, (await AuditAsync(new PrivacyModule(), none, "M04.advertising-id", "activado (predeterminado)", "es")).Finding.AcknowledgedFrom);
        Assert.Equal(FindingStatus.Improvable, (await AuditAsync(new PrivacyModule(), none, "M04.tailored-experiences", "activadas (predeterminado)", "es")).Finding.AcknowledgedFrom);

        var on = new FakeRegistry().Set(RegistryHive.CurrentUser, PrivacyKeys.AdvertisingUser, "Enabled", 1);
        Assert.Null((await AuditAsync(new PrivacyModule(), on, "M04.advertising-id", "activado (predeterminado)", "es")).Finding.AcknowledgedFrom);
    });

    [Fact]
    public Task A_Spanish_mark_on_a_group_of_switches_holds_for_the_same_count_only() => InLanguageAsync("es", async () =>
    {
        const string Id = "M04.settings-suggestions";
        var current = (await AuditAsync(new PrivacyModule(), new FakeRegistry(), Id, "-", "es")).Finding.Current!;
        Assert.StartsWith("activadas (3 de 3)", current, StringComparison.Ordinal);

        Assert.NotNull((await AuditAsync(new PrivacyModule(), new FakeRegistry(), Id, "activas (3 de 3)", "es")).Finding.AcknowledgedFrom);
        Assert.Null((await AuditAsync(new PrivacyModule(), new FakeRegistry(), Id, "activas (2 de 3)", "es")).Finding.AcknowledgedFrom);
    });

    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    public Task A_mark_on_a_raw_value_still_holds_until_the_value_changes(string language) => InLanguageAsync(language, async () =>
    {
        const string Id = "M06.taskview";
        const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        FakeRegistry With(int value) => new FakeRegistry().Set(RegistryHive.CurrentUser, Advanced, "ShowTaskViewButton", value);

        var (same, plan) = await AuditAsync(new VisualEffectsModule(), With(1), Id, "1", language);
        Assert.Equal(FindingStatus.Improvable, same.AcknowledgedFrom);
        Assert.DoesNotContain(Id, plan);

        var (changed, changedPlan) = await AuditAsync(new VisualEffectsModule(), With(2), Id, "1", language);
        Assert.Null(changed.AcknowledgedFrom);
        Assert.Contains(Id, changedPlan);
    });

    /// <summary>Le mot qui dit la valeur s'accorde dans chaque langue ; une marque posée quand la valeur était écrite en chiffre vaut toujours.</summary>
    [Theory]
    [InlineData("fr", "m06-visual-rules.json", "M06.thumbnail-cache", "miniatures conservées")]
    [InlineData("fr", "m04-privacy-rules.json", "M04.online-speech", "reconnaissance activée")]
    [InlineData("fr", "m04-privacy-rules.json", "M04.language-list", "liste non transmise")]
    [InlineData("en", "m06-visual-rules.json", "M06.thumbnail-cache", "thumbnails saved")]
    [InlineData("en", "m04-privacy-rules.json", "M04.online-speech", "recognition on")]
    [InlineData("en", "m04-privacy-rules.json", "M04.language-list", "list not shared")]
    [InlineData("es", "m06-visual-rules.json", "M06.thumbnail-cache", "miniaturas conservadas")]
    [InlineData("es", "m04-privacy-rules.json", "M04.online-speech", "reconocimiento activado")]
    [InlineData("es", "m04-privacy-rules.json", "M04.language-list", "lista no transmitida")]
    [InlineData("de", "m06-visual-rules.json", "M06.thumbnail-cache", "Miniaturansichten gespeichert")]
    [InlineData("de", "m04-privacy-rules.json", "M04.online-speech", "Erkennung aktiviert")]
    [InlineData("de", "m04-privacy-rules.json", "M04.language-list", "Liste nicht übermittelt")]
    [InlineData("pt-BR", "m06-visual-rules.json", "M06.thumbnail-cache", "miniaturas salvas")]
    [InlineData("pt-BR", "m04-privacy-rules.json", "M04.online-speech", "reconhecimento ativado")]
    [InlineData("pt-BR", "m04-privacy-rules.json", "M04.language-list", "lista não compartilhada")]
    public Task A_value_that_names_its_subject_keeps_the_marks_on_the_raw_value(string language, string catalog, string id, string expected) => InLanguageAsync(language, () =>
    {
        var rule = EmbeddedCatalog.LoadRegistryRules(catalog).Single(r => r.Id == id);
        Finding Read(int value) => RegistryRuleEvaluator.Evaluate(rule, new FakeRegistry().Set(rule.ParsedHive, rule.Path, rule.Name, value));

        Assert.Equal(expected, Read(1).Current);
        Assert.NotNull(Marked(id, "1", language).AcknowledgementFor(Read(1)));
        Assert.Null(Marked(id, "1", language).AcknowledgementFor(Read(0)));
        return Task.CompletedTask;
    });

    [Fact]
    public async Task A_new_mark_on_a_value_said_in_plain_words_holds_in_every_language_and_falls_with_the_value()
    {
        var rule = EmbeddedCatalog.LoadRegistryRules("m06-visual-rules.json").Single(r => r.Id == "M06.transparency");
        Finding Read(int value) => RegistryRuleEvaluator.Evaluate(rule, new FakeRegistry().Set(rule.ParsedHive, rule.Path, rule.Name, value));
        var marked = UserPreferences.Default.Acknowledge(Read(1), DateTimeOffset.UnixEpoch);

        await InLanguageAsync("de", () =>
        {
            Assert.NotNull(marked.AcknowledgementFor(Read(1)));
            Assert.Null(marked.AcknowledgementFor(Read(2)));
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("fr", "coupée par une stratégie (DisableRealtimeMonitoring = 1)", "coupé sur le(s) profil(s) : public (par une stratégie)")]
    [InlineData("en", "turned off by a policy (DisableRealtimeMonitoring = 1)", "off for profile(s): public (by a policy)")]
    [InlineData("es", "desactivada por una directiva (DisableRealtimeMonitoring = 1)", "desactivado en el/los perfil(es): público (por una directiva)")]
    [InlineData("de", "durch eine Richtlinie deaktiviert (DisableRealtimeMonitoring = 1)", "deaktiviert in Profil(en): öffentlich (durch eine Richtlinie)")]
    [InlineData("pt-BR", "desativada por uma política (DisableRealtimeMonitoring = 1)", "desativado no(s) perfil(is): público (por uma política)")]
    public Task Marks_on_the_former_defender_and_firewall_texts_still_hold(string language, string realtime, string firewall) => InLanguageAsync(language, async () =>
    {
        const string Policies = @"SOFTWARE\Policies\Microsoft\";
        FakeRegistry Registry(params string[] profiles)
        {
            var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, Policies + @"Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", 1);
            foreach (var profile in profiles)
            {
                registry.Set(RegistryHive.LocalMachine, Policies + @"WindowsFirewall\" + profile, "EnableFirewall", 0);
            }

            return registry;
        }

        Assert.NotNull((await AuditAsync(new RiskyChangesAuditModule(), Registry(), "M01.defender-realtime", realtime, language)).Finding.AcknowledgedFrom);
        Assert.NotNull((await AuditAsync(new RiskyChangesAuditModule(), Registry("PublicProfile"), "M01.firewall", firewall, language)).Finding.AcknowledgedFrom);

        // Un réseau de plus sans pare-feu : ce n'est plus la situation marquée.
        Assert.Null((await AuditAsync(new RiskyChangesAuditModule(), Registry("PublicProfile", "PrivateProfile"), "M01.firewall", firewall, language)).Finding.AcknowledgedFrom);
    });

    [Theory]
    [InlineData("fr", "stratégie présente, mais protection active d'après Defender")]
    [InlineData("en", "policy present, but protection active according to Defender")]
    [InlineData("es", "directiva presente, pero protección activa según Defender")]
    [InlineData("de", "Richtlinie vorhanden, aber Schutz laut Defender aktiv")]
    [InlineData("pt-BR", "política presente, mas proteção ativa segundo o Defender")]
    public Task A_mark_on_the_former_text_of_an_active_protection_with_a_policy_still_holds(string language, string former) => InLanguageAsync(language, async () =>
    {
        const string Id = "M01.defender-realtime";
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", 1);
        FakeCim Defender(bool active) => new FakeCim().Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender,
            new Dictionary<string, object?> { ["RealTimeProtectionEnabled"] = active, ["IsTamperProtected"] = true });

        Assert.Equal(FindingStatus.Warning, (await AuditAsync(new RiskyChangesAuditModule(), registry, Id, former, language, Defender(true))).Finding.AcknowledgedFrom);

        // Protection coupée pour de bon : ce n'est plus la situation marquée.
        Assert.Null((await AuditAsync(new RiskyChangesAuditModule(), registry, Id, former, language, Defender(false))).Finding.AcknowledgedFrom);
    });

    [Fact]
    public void A_mark_on_the_former_text_of_a_partly_cut_activity_history_still_holds()
    {
        const string Id = "M04.activity-history";
        var windows = new WindowsInfo("Windows 11 Pro", "Professional", "23H2", 22631, 1000);
        Finding Read(string name) => PrivacyRegistryChecks.ActivityHistory(new FakeRegistry().Set(RegistryHive.LocalMachine, PrivacyKeys.SystemPolicy, name, 0), windows);
        var marked = Marked(Id, "EnableActivityFeed = 0, PublishUserActivities = absente, UploadUserActivities = absente", "fr");

        Assert.NotNull(marked.AcknowledgementFor(Read("EnableActivityFeed")));
        Assert.Null(marked.AcknowledgementFor(Read("UploadUserActivities")));

        // Même phrase affichée pour les deux, mais pas la même situation.
        var renewed = UserPreferences.Default.Acknowledge(Read("EnableActivityFeed"), DateTimeOffset.UnixEpoch);
        Assert.NotNull(renewed.AcknowledgementFor(Read("EnableActivityFeed")));
        Assert.Null(renewed.AcknowledgementFor(Read("UploadUserActivities")));
    }

    /// <summary>Le même mot existe en espagnol et en portugais : une marque reste liée à la langue où elle a été posée.</summary>
    [Fact]
    public Task A_mark_of_another_language_is_not_taken_over() => InLanguageAsync("pt-BR", async () =>
    {
        var (finding, plan) = await AuditAsync(new VisualEffectsModule(), new FakeRegistry(), "M06.transparency", "ausente", "es");

        Assert.Null(finding.AcknowledgedFrom);
        Assert.Contains("M06.transparency", plan);
    });

    [Theory]
    [InlineData("en", "disabled by policy", "off by policy")]
    [InlineData("en", "disabled", "on")]
    [InlineData("en", "WSearch: disabled", "off")]
    [InlineData("fr", "absente", "absent")]
    [InlineData("fr", "disabled", "off")]
    [InlineData("es", "activado (predeterminado)", "activadas (por defecto)")]
    [InlineData("es", "desactivado (predeterminado)", "desactivado (por defecto)")]
    public Task Other_texts_are_never_brought_together(string language, string former, string now) => InLanguageAsync(language, () =>
    {
        var finding = new Finding { Id = "M99.x", Title = "t", Status = FindingStatus.Problem, Current = now, Explanation = "e" };

        Assert.Null(Marked("M99.x", former, language).AcknowledgementFor(finding));
        return Task.CompletedTask;
    });
}
