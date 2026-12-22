using Maus.Core.Engine;
using Maus.Core.Fixes;
using Maus.Core.Localization;
using Maus.Core.Modules.M01Audit;
using Maus.Core.Modules.M04Privacy;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Modules.M07GameBar;
using Maus.Core.Modules.M08Bios;
using Maus.Core.Modules.M11Health;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Modules.M17Devices;
using Maus.Core.Modules.M20Software;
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
        Assert.True(changed.IsChoice);
        Assert.Contains("M06.transparency", changedPlan);
    });

    [Fact]
    public Task English_marks_on_disabled_still_hold() => InLanguageAsync("en", async () =>
    {
        var secureBoot = new FakeRegistry().Set(RegistryHive.LocalMachine, BiosModule.SecureBootStateKey, "UEFISecureBootEnabled", 0);
        Assert.Equal(FindingStatus.Warning, (await AuditAsync(new BiosModule(new NoFirmware(), Modules.M08Bios.FakeStartupMode.Uefi), secureBoot, "M08.secure-boot", "disabled", "en")).Finding.AcknowledgedFrom);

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

    /// <summary>
    /// Seule, l'ancienne clé de stratégie coupe aussi le réseau public : les marques posées sur les textes d'avant, qui ne citaient que le réseau
    /// privé (0.8.8 puis 0.8.8.1), valent pour cette situation et pour elle seule. Dès que le réseau public est coupé d'une autre façon, elles tombent.
    /// </summary>
    [Theory]
    [InlineData("fr", "coupé pour : réseau privé (maison) (réglage imposé à Windows)", "coupé pour : réseau d'entreprise (domaine), réseau privé (maison) (réglage imposé à Windows)", "coupé sur le(s) profil(s) : privé (par une stratégie)", "coupé sur le(s) profil(s) : domaine, privé (par une stratégie)")]
    [InlineData("en", "off for: private network (home) (setting imposed on Windows)", "off for: company network (domain), private network (home) (setting imposed on Windows)", "off for profile(s): private (by a policy)", "off for profile(s): domain, private (by a policy)")]
    [InlineData("es", "desactivado para: red privada (casa) (ajuste impuesto a Windows)", "desactivado para: red de empresa (dominio), red privada (casa) (ajuste impuesto a Windows)", "desactivado en el/los perfil(es): privado (por una directiva)", "desactivado en el/los perfil(es): dominio, privado (por una directiva)")]
    [InlineData("de", "deaktiviert für: privates Netzwerk (Zuhause) (für Windows erzwungene Einstellung)", "deaktiviert für: Firmennetzwerk (Domäne), privates Netzwerk (Zuhause) (für Windows erzwungene Einstellung)", "deaktiviert in Profil(en): privat (durch eine Richtlinie)", "deaktiviert in Profil(en): Domäne, privat (durch eine Richtlinie)")]
    [InlineData("pt-BR", "desativado para: rede privada (casa) (configuração imposta ao Windows)", "desativado para: rede corporativa (domínio), rede privada (casa) (configuração imposta ao Windows)", "desativado no(s) perfil(is): privado (por uma política)", "desativado no(s) perfil(is): domínio, privado (por uma política)")]
    public Task Marks_on_the_firewall_texts_naming_only_the_private_network_hold_for_the_old_key_alone_and_fall_with_the_public_network(
        string language, string privateOnly, string withDomain, string privateOnly088, string withDomain088) => InLanguageAsync(language, async () =>
    {
        const string Id = "M01.firewall";
        const string Policies = @"SOFTWARE\Policies\Microsoft\WindowsFirewall\";
        FakeRegistry Registry(params string[] profiles)
        {
            var registry = new FakeRegistry();
            foreach (var profile in profiles)
            {
                registry.Set(RegistryHive.LocalMachine, Policies + profile, "EnableFirewall", 0);
            }

            return registry;
        }

        FakeCim Cim(string domain, string @public) => new FakeCim().Answer(RiskyChangesAuditModule.FirewallProfileQuery, CimScopes.StandardCimv2,
            Modules.M01Audit.M01Pc.Profile("Domain", domain == "off" ? (ushort)0 : (ushort)1), Modules.M01Audit.M01Pc.Profile("Private", 1), Modules.M01Audit.M01Pc.Profile("Public", @public == "off" ? (ushort)0 : (ushort)1));

        // L'ancienne clé seule : la marque du texte de la 0.8.8.1 et celle du texte de la 0.8.8 tiennent, et la correction reste proposée.
        foreach (var mark in new[] { privateOnly, privateOnly088 })
        {
            var (alone, plan) = await AuditAsync(new RiskyChangesAuditModule(), Registry("StandardProfile"), Id, mark, language);
            Assert.NotNull(alone.AcknowledgedFrom);
            Assert.DoesNotContain(Id, plan);
        }

        foreach (var mark in new[] { withDomain, withDomain088 })
        {
            Assert.NotNull((await AuditAsync(new RiskyChangesAuditModule(), Registry("StandardProfile"), Id, mark, language, Cim("off", "on"))).Finding.AcknowledgedFrom);
        }

        // La clé du réseau privé, seule, dit la même chose que ces marques.
        Assert.NotNull((await AuditAsync(new RiskyChangesAuditModule(), Registry("PrivateProfile"), Id, privateOnly, language)).Finding.AcknowledgedFrom);

        // Le réseau public coupé de plus, par sa clé ou à la main : ce n'est plus la situation marquée, l'alerte revient.
        foreach (var mark in new[] { privateOnly, privateOnly088, withDomain, withDomain088 })
        {
            Assert.Null((await AuditAsync(new RiskyChangesAuditModule(), Registry("PrivateProfile", "PublicProfile"), Id, mark, language)).Finding.AcknowledgedFrom);
            Assert.Null((await AuditAsync(new RiskyChangesAuditModule(), Registry("PrivateProfile"), Id, mark, language, Cim("on", "off"))).Finding.AcknowledgedFrom);
            Assert.Null((await AuditAsync(new RiskyChangesAuditModule(), Registry("StandardProfile"), Id, mark, language, Cim("on", "off"))).Finding.AcknowledgedFrom);
            Assert.Null((await AuditAsync(new RiskyChangesAuditModule(), Registry("StandardProfile", "PublicProfile"), Id, mark, language)).Finding.AcknowledgedFrom);
        }

        // Le réseau public coupé seul n'est pas la situation marquée.
        Assert.Null((await AuditAsync(new RiskyChangesAuditModule(), Registry("PublicProfile"), Id, privateOnly, language)).Finding.AcknowledgedFrom);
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

    /// <summary>Le compte s'écrivait « tâche(s) » : la marque vaut toujours pour les mêmes tâches, et pour elles seules.</summary>
    [Theory]
    [InlineData("fr", "1 tâche(s) à vérifier : Vendeur\\Maj (maj.exe)")]
    [InlineData("en", "1 task(s) to check: Vendeur\\Maj (maj.exe)")]
    [InlineData("es", "1 tarea(s) que comprobar: Vendeur\\Maj (maj.exe)")]
    [InlineData("de", "1 Aufgabe(n) zu prüfen: Vendeur\\Maj (maj.exe)")]
    [InlineData("pt-BR", "1 tarefa(s) a verificar: Vendeur\\Maj (maj.exe)")]
    public Task A_mark_on_the_former_count_of_tasks_still_holds(string language, string former) => InLanguageAsync(language, async () =>
    {
        static Dictionary<string, object?> Task(string name) => new()
        {
            ["TaskPath"] = @"\Vendeur\",
            ["TaskName"] = name,
            ["State"] = 3u,
            ["Triggers"] = Array.Empty<CimRow>(),
            ["Actions"] = new[] { new CimRow(new Dictionary<string, object?> { ["Execute"] = $@"C:\Users\Bob\AppData\Local\Temp\{name.ToLowerInvariant()}.exe" }) },
        };
        async Task<Finding> Read(params string[] names) => (await AuditAsync(
            new StartupAppsModule(new Modules.M12Startup.FakeStartupEnvironment()),
            new FakeRegistry(),
            StartupAppsModule.SuspiciousTasksId,
            former,
            language,
            new FakeCim().Answer(StartupAppsModule.TasksQuery, StartupAppsModule.TaskSchedulerScope, [.. names.Select(Task)]))).Finding;

        Assert.DoesNotContain("(s)", (await Read("Maj")).Current, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Warning, (await Read("Maj")).AcknowledgedFrom);
        Assert.Null((await Read("Maj", "Autre")).AcknowledgedFrom);
    });

    [Theory]
    [InlineData("fr", "2 logiciel(s) : ")]
    [InlineData("en", "2 program(s): ")]
    [InlineData("es", "2 programa(s): ")]
    [InlineData("de", "2 Programm(e): ")]
    [InlineData("pt-BR", "2 programa(s): ")]
    public Task A_mark_on_the_former_count_of_programs_still_holds(string language, string start) => InLanguageAsync(language, async () =>
    {
        const string Folder = @"C:\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_1.24.0.0_x64__8wekyb3d8bbwe";
        var packages = new FakePackages();
        packages.Packages.Add(new InstalledPackage("Microsoft.DesktopAppInstaller", "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe", "1.24.0.0", "CN=Microsoft", Folder));
        var context = TestContext.Create(
            commands: new FakeCommands().Answer($@"{Folder}\winget.exe {string.Join(' ', Winget.ListArguments)}", Modules.M20Software.WingetParserTests.French),
            packages: packages,
            files: new FakeFiles().AddFile(Folder + @"\winget.exe", string.Empty),
            elevated: false);

        var finding = Assert.Single(await new SoftwareUpdatesModule(@"C:\Program Files").DetectAsync(context, CancellationToken.None));

        Assert.DoesNotContain("(s)", finding.Current, StringComparison.Ordinal);
        var ending = finding.Current![(finding.Current!.IndexOf(": ", StringComparison.Ordinal) + 2)..];
        Assert.NotNull(Marked(finding.Id, start + ending, language).AcknowledgementFor(finding));
        Assert.Null(Marked(finding.Id, start + "Git", language).AcknowledgementFor(finding));
    });

    /// <summary>La 0.8.8.1 ne mettait pas ces quatre logiciels en tête de liste : la marque posée sur son texte vaut toujours pour la même liste, et pour elle seule.</summary>
    [Theory]
    [InlineData("Mozilla Thunderbird", "Mozilla.Thunderbird")]
    [InlineData("NanaZip", "M2Team.NanaZip")]
    [InlineData("PeaZip", "Giorgiotani.Peazip")]
    [InlineData("PotPlayer", "Daum.PotPlayer")]
    public async Task A_mark_on_the_former_order_of_programs_still_holds(string name, string package)
    {
        const string Folder = @"C:\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_1.24.0.0_x64__8wekyb3d8bbwe";
        async Task<Finding> Read(string available)
        {
            string Row(string app, string id, string from, string to) => $"{app,-35}{id,-22}{from,-10}{to,-11}winget\r\n";
            var list = Row("Nom", "ID", "Version", "Disponible").Replace("winget", "Source", StringComparison.Ordinal) + new string('-', 86) + "\r\n"
                + Row("Audacity", "Audacity.Audacity", "3.5.1", "3.6.0")
                + Row("Mozilla Firefox", "Mozilla.Firefox", "129.0", "130.0")
                + Row(name, package, "1.0", available)
                + "3 mises à niveau disponibles.\r\n";
            var packages = new FakePackages();
            packages.Packages.Add(new InstalledPackage("Microsoft.DesktopAppInstaller", "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe", "1.24.0.0", "CN=Microsoft", Folder));
            var context = TestContext.Create(
                commands: new FakeCommands().Answer($@"{Folder}\winget.exe {string.Join(' ', Winget.ListArguments)}", list),
                packages: packages,
                files: new FakeFiles().AddFile(Folder + @"\winget.exe", string.Empty),
                elevated: false);
            return Assert.Single(await new SoftwareUpdatesModule(@"C:\Program Files").DetectAsync(context, CancellationToken.None));
        }

        var finding = await Read("2.0");
        var marked = Marked(finding.Id, $"3 logiciel(s) : Mozilla Firefox (129.0 → 130.0), Audacity (3.5.1 → 3.6.0), {name} (1.0 → 2.0)", "fr");

        Assert.Equal($"3 logiciels : Mozilla Firefox (129.0 → 130.0), {name} (1.0 → 2.0), Audacity (3.5.1 → 3.6.0)", finding.Current);
        Assert.NotNull(marked.AcknowledgementFor(finding));
        Assert.Null(marked.AcknowledgementFor(await Read("2.1")));
    }

    /// <summary>Le compte des programmes non signés s'écrivait « programme(s) non signé(s) » : la marque vaut toujours pour les mêmes programmes, et pour eux seuls.</summary>
    [Theory]
    [InlineData("fr", "1 programme(s) non signé(s) : ", "1 programme non signé : ")]
    [InlineData("en", "1 unsigned program(s): ", "1 unsigned program: ")]
    [InlineData("es", "1 programa(s) sin firmar: ", "1 programa sin firmar: ")]
    [InlineData("de", "Nicht signierte Programme (1): ", "1 nicht signiertes Programm: ")]
    [InlineData("pt-BR", "1 programa(s) não assinado(s): ", "1 programa não assinado: ")]
    public Task A_mark_on_the_former_count_of_unsigned_programs_still_holds(string language, string former, string now) => InLanguageAsync(language, async () =>
    {
        const string Steam = @"C:\Program Files (x86)\Steam\steam.exe";
        const string Tool = @"C:\Outils\outil.exe";
        var pc = new Modules.M01Audit.M01Pc();
        pc.Signatures.Statuses[Steam] = SignatureStatus.Unsigned;
        pc.Signatures.Statuses[Tool] = SignatureStatus.Unsigned;
        var marked = Marked("M01.unsigned-startup", former + $"Steam ({Steam})", language);

        var same = await pc.RunAsync("M01.unsigned-startup");
        Assert.Equal(now + $"Steam ({Steam})", same.Current);
        Assert.NotNull(marked.AcknowledgementFor(same));
        var renewed = UserPreferences.Default.Acknowledge(same, DateTimeOffset.UnixEpoch);

        pc.Files.AddFile(Tool);
        pc.Registry.Set(RegistryHive.CurrentUser, Modules.M01Audit.M01Pc.HkcuRun, "Outil", Tool);
        var more = await pc.RunAsync("M01.unsigned-startup");
        Assert.Null(marked.AcknowledgementFor(more));
        Assert.Null(renewed.AcknowledgementFor(more));
        Assert.DoesNotContain("(s)", more.Current, StringComparison.Ordinal);

        // Une marque posée depuis garde les entrées, pas leur texte : elle vaut dans toutes les langues.
        await InLanguageAsync(language == "de" ? "en" : "de", async () =>
        {
            pc.Registry.Set(RegistryHive.CurrentUser, Modules.M01Audit.M01Pc.HkcuRun, "Outil", null);
            Assert.NotNull(renewed.AcknowledgementFor(await pc.RunAsync("M01.unsigned-startup")));
        });
    });

    /// <summary>« version Windows » nommait le numéro que Windows donne au pilote : même pilote, même date (ou la veille), la marque vaut toujours.</summary>
    [Theory]
    [InlineData("fr", "535.98 (version Windows {0}), du 01/06/2023", "535.98 (numéro du pilote dans Windows : {0}), du 01/06/2023")]
    [InlineData("en", "535.98 (Windows version {0}), from 6/1/2023", "535.98 (driver number in Windows: {0}), from 6/1/2023")]
    [InlineData("es", "535.98 (versión de Windows {0}), del 1/6/2023", "535.98 (número del controlador en Windows: {0}), del 1/6/2023")]
    [InlineData("de", "535.98 (Windows-Version {0}), vom 01.06.2023", "535.98 (Treibernummer in Windows: {0}), vom 01.06.2023")]
    [InlineData("pt-BR", "535.98 (versão Windows {0}), de 01/06/2023", "535.98 (número do driver no Windows: {0}), de 01/06/2023")]
    public Task A_mark_on_the_former_name_of_the_driver_number_still_holds(string language, string former, string now) => InLanguageAsync(language, () =>
    {
        const string Installed = "31.0.15.3598";
        string With(string text, string number) => text.Replace("{0}", number, StringComparison.Ordinal);
        Assert.Contains(Texts.T(" (numéro du pilote dans Windows : {0})", Installed), With(now, Installed), StringComparison.Ordinal);
        var finding = new Finding { Id = "M09.driver.nvidia", Title = "t", Status = FindingStatus.Improvable, Current = With(now, Installed), Explanation = "e" };

        Assert.NotNull(Marked(finding.Id, With(former, Installed), language).AcknowledgementFor(finding));
        Assert.Null(Marked(finding.Id, With(former, "31.0.15.3599"), language).AcknowledgementFor(finding));

        // Date écrite la veille par une version plus ancienne : les deux différences ensemble.
        Assert.NotNull(Marked(finding.Id, With(former, Installed), language).AcknowledgementFor(finding with { Current = "autre jour", FormerCurrent = finding.Current }));
        return Task.CompletedTask;
    });

    /// <summary>Le type de disque s'écrivait en français dans toutes les langues.</summary>
    [Theory]
    [InlineData("fr", "SSD NVMe")]
    [InlineData("en", "NVMe SSD")]
    [InlineData("es", "SSD NVMe")]
    [InlineData("de", "NVMe-SSD")]
    [InlineData("pt-BR", "SSD NVMe")]
    public Task A_mark_on_the_French_name_of_a_disk_still_holds(string language, string label) => InLanguageAsync(language, async () =>
    {
        Task<(Finding Finding, IReadOnlyList<string> Plan)> Read(string mark, ushort health = 1) => AuditAsync(
            new HardwareHealthModule(new NoNvme()),
            new FakeRegistry(),
            "M11.disk-0-health",
            mark,
            language,
            new FakeCim().Answer(HardwareHealthModule.DiskQuery, CimScopes.Storage, new Dictionary<string, object?>
            {
                ["DeviceId"] = "0", ["FriendlyName"] = "Disque", ["MediaType"] = (ushort)4, ["BusType"] = (ushort)17, ["HealthStatus"] = health, ["Size"] = 500_107_862_016UL, ["SpindleSpeed"] = 0u,
            }));

        var current = (await Read("-")).Finding.Current!;
        Assert.Contains($" · {label} · ", current, StringComparison.Ordinal);

        var former = current.Replace(label, "SSD NVMe", StringComparison.Ordinal);
        Assert.NotNull((await Read(former)).Finding.AcknowledgedFrom);
        Assert.Null((await Read(former, health: 2)).Finding.AcknowledgedFrom);
    });

    private sealed class NoNvme : INvmeHealthReader
    {
        public NvmeHealthLog? Read(int diskNumber) => null;
    }

    /// <summary>Code 44 d'un appareil, dont le sens s'écrivait avec le texte général.</summary>
    [Theory]
    [InlineData("fr", "code 44 : erreur signalée par Windows")]
    [InlineData("en", "code 44: error reported by Windows")]
    [InlineData("es", "código 44: error indicado por Windows")]
    [InlineData("de", "Code 44: von Windows gemeldeter Fehler")]
    [InlineData("pt-BR", "código 44: erro relatado pelo Windows")]
    public Task A_mark_on_a_device_shut_down_by_a_program_still_holds(string language, string former) => InLanguageAsync(language, async () =>
    {
        const string PnpId = @"USB\VID_0781&PID_5581\1";
        var id = DeviceFindingId.Of(PnpId);
        Task<(Finding Finding, IReadOnlyList<string> Plan)> Read(long code) => AuditAsync(
            new DevicesModule(),
            new FakeRegistry(),
            id,
            former,
            language,
            new FakeCim().Answer(DevicesModule.ProblemQuery, new Dictionary<string, object?>
            {
                ["Name"] = "Webcam", ["PNPDeviceID"] = PnpId, ["PNPClass"] = "Camera", ["ConfigManagerErrorCode"] = (uint)code, ["Present"] = true,
            }));

        var finding = (await Read(44)).Finding;
        Assert.NotEqual(former, finding.Current);
        Assert.Equal(FindingStatus.Warning, finding.AcknowledgedFrom);

        // Un autre code est une autre situation.
        Assert.Null((await Read(10)).Finding.AcknowledgedFrom);
    });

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
