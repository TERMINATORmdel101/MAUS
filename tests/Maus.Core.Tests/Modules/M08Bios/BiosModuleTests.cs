using System.Text;
using Maus.Core.Hardware;
using Maus.Core.Modules.M08Bios;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M08Bios;

public class BiosModuleTests
{
    private const string MsiBoard = "Micro-Star International Co., Ltd.";

    private static readonly HardwareProfile MsiDesktop = new()
    {
        FormFactor = FormFactor.Desktop,
        Manufacturer = MsiBoard,
        Model = "MS-7B17",
        BoardManufacturer = MsiBoard,
        BoardProduct = "MPG Z390 GAMING PRO CARBON (MS-7B17)",
        Cpu = new CpuInfo("Intel(R) Core(TM) i7-8700K CPU @ 3.70GHz", HardwareVendor.Intel, 6, 12),
    };

    private static readonly HardwareProfile RaptorLake = MsiDesktop with
    {
        Cpu = new CpuInfo("13th Gen Intel(R) Core(TM) i9-13900K", HardwareVendor.Intel, 24, 32),
    };

    [Fact]
    public async Task Compliant_pc_reports_ok_for_certificates_and_microcode()
    {
        var context = Context(RaptorLake, biosDate: new DateTime(2026, 5, 2), microcode: [0x2F, 0x01, 0x00, 0x00]);

        var findings = await new BiosModule(new FakeFirmware(Encoding.ASCII.GetBytes("xx Windows UEFI CA 2023 xx"))).DetectAsync(context, CancellationToken.None);

        Assert.Equal(FindingStatus.Ok, Single(findings, "M08.bios-age").Status);
        Assert.Equal(FindingStatus.Ok, Single(findings, "M08.intel-microcode").Status);
        Assert.Equal(FindingStatus.Ok, Single(findings, "M08.secure-boot").Status);
        Assert.Equal(FindingStatus.Ok, Single(findings, "M08.ca2023-status").Status);
        Assert.Equal(FindingStatus.Ok, Single(findings, "M08.ca2023-error").Status);
        Assert.Equal(FindingStatus.Ok, Single(findings, "M08.secure-boot-events").Status);
        Assert.Equal(FindingStatus.Ok, Single(findings, "M08.dbdefault").Status);
        Assert.Equal(FindingStatus.Ok, Single(findings, "M08.boot-manager-2023").Status);
        Assert.Null(Single(findings, "M08.ca2023-status").SettingsPage);
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable);
    }

    [Fact]
    public async Task Old_bios_is_an_information_with_vendor_page_and_warning()
    {
        var findings = await Detect(Context(MsiDesktop, biosDate: new DateTime(2024, 6, 7)));

        var age = Single(findings, "M08.bios-age");
        Assert.Equal(FindingStatus.Info, age.Status);
        Assert.Null(age.Expected);
        Assert.Contains("simple information", age.Explanation);
        Assert.Contains(BiosModule.UpdateWarning, age.Advice);
        Assert.Contains("1.D0", age.Current);
        Assert.Contains("07/06/2024", age.Current);
        Assert.Contains("2 ans et 3 mois", age.Current);
        Assert.Contains("https://www.msi.com/search/MPG%20Z390%20GAMING%20PRO%20CARBON", age.Advice);
        Assert.Contains("ne coupez jamais l'alimentation", age.Advice);
        Assert.DoesNotContain("décline", age.Advice);
    }

    [Fact]
    public async Task Missing_release_date_is_unknown()
    {
        var cim = BaseCim(biosDate: null);

        var findings = await Detect(Context(MsiDesktop, cim: cim));

        Assert.Equal(FindingStatus.Unknown, Single(findings, "M08.bios-age").Status);
    }

    [Fact]
    public async Task Denied_wmi_gives_admin_required_not_problem()
    {
        var cim = new FakeCim()
            .Throw(BiosModule.BiosQuery, new MausAccessDeniedException("refusé"))
            .Throw(BiosModule.BoardQuery, new MausAccessDeniedException("refusé"))
            .Throw(BiosModule.BitLockerQuery, new MausAccessDeniedException("refusé"), CimScopes.BitLocker);
        var registry = new FakeRegistry()
            .Deny(RegistryHive.LocalMachine, BiosModule.SecureBootStateKey)
            .Deny(RegistryHive.LocalMachine, BiosModule.ServicingKey)
            .Deny(RegistryHive.LocalMachine, BiosModule.CpuKey);
        var events = new FakeEventLogs().Deny("System");
        var context = TestContext.Create(registry, cim, hardware: new HardwareProfile(), eventLogs: events, elevated: false);

        var findings = await Detect(context);

        Assert.Equal(FindingStatus.Unknown, Single(findings, "M08.bios-age").Status);
        Assert.Equal(FindingStatus.Unknown, Single(findings, "M08.secure-boot").Status);
        Assert.Equal(FindingStatus.Unknown, Single(findings, "M08.ca2023-status").Status);
        Assert.Equal(FindingStatus.Unknown, Single(findings, "M08.secure-boot-events").Status);
        Assert.Equal(FindingStatus.Unknown, Single(findings, "M08.bitlocker").Status);
        Assert.Equal(FindingStatus.Unknown, Single(findings, "M08.board").Status);
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning);
    }

    [Fact]
    public async Task Raptor_lake_with_old_microcode_is_a_problem()
    {
        var findings = await Detect(Context(RaptorLake, microcode: [0x1D, 0x01, 0x00, 0x00]));

        var microcode = Single(findings, "M08.intel-microcode");
        Assert.Equal(FindingStatus.Problem, microcode.Status);
        Assert.Equal(Severity.High, microcode.Severity);
        Assert.Equal("0x11D", microcode.Current);
        Assert.Contains("000102331", microcode.Advice);
    }

    [Fact]
    public async Task Raptor_lake_of_model_191_is_not_compared_to_0x12F()
    {
        var registry = Registry().Set(RegistryHive.LocalMachine, BiosModule.CpuKey, "Identifier", "Intel64 Family 6 Model 191 Stepping 5");

        var findings = await Detect(Context(RaptorLake, registry: registry, microcode: [0x3E, 0x00, 0x00, 0x00]));

        Assert.DoesNotContain(findings, f => f.Id == "M08.intel-microcode");
        var microcode = Single(findings, "M08.microcode");
        Assert.Equal(FindingStatus.Info, microcode.Status);
        Assert.Equal("0x3E", microcode.Current);
    }

    [Fact]
    public async Task Raptor_lake_of_model_183_stays_compared_to_0x12F()
    {
        var registry = Registry().Set(RegistryHive.LocalMachine, BiosModule.CpuKey, "Identifier", "Intel64 Family 6 Model 183 Stepping 1");

        var findings = await Detect(Context(RaptorLake, registry: registry, microcode: [0x3E, 0x00, 0x00, 0x00]));

        Assert.Equal(FindingStatus.Problem, Single(findings, "M08.intel-microcode").Status);
    }

    /// <summary>Core i5 sans K : non touchés d'après Intel, quel que soit le modèle que Windows annonce. Ni rouge, ni doute.</summary>
    [Theory]
    [InlineData("13th Gen Intel(R) Core(TM) i5-13400F", 183)]
    [InlineData("13th Gen Intel(R) Core(TM) i5-13400F", 191)]
    [InlineData("14th Gen Intel(R) Core(TM) i5-14500", 183)]
    public async Task Raptor_lake_i5_without_k_reads_an_information(string name, int model)
    {
        var registry = Registry().Set(RegistryHive.LocalMachine, BiosModule.CpuKey, "Identifier", $"Intel64 Family 6 Model {model} Stepping 1");
        var hardware = MsiDesktop with { Cpu = new CpuInfo(name, HardwareVendor.Intel, 10, 16) };

        var findings = await Detect(Context(hardware, registry: registry, microcode: [0x1D, 0x01, 0x00, 0x00]));

        Assert.DoesNotContain(findings, f => f.Id == "M08.intel-microcode");
        var microcode = Single(findings, "M08.microcode");
        Assert.Equal((FindingStatus.Info, "0x11D"), (microcode.Status, microcode.Current));
        Assert.Contains("les Core i5 de bureau sans K", microcode.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("MAUS ne peut pas dire", microcode.Explanation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("14th Gen Intel(R) Core(TM) i5-14600KF")]
    [InlineData("13th Gen Intel(R) Core(TM) i7-13700")]
    [InlineData("14th Gen Intel(R) Core(TM) i9-14900T")]
    public async Task Raptor_lake_concerned_by_intel_stays_a_problem(string name)
    {
        var hardware = MsiDesktop with { Cpu = new CpuInfo(name, HardwareVendor.Intel, 16, 24) };

        var findings = await Detect(Context(hardware, microcode: [0x1D, 0x01, 0x00, 0x00]));

        Assert.Equal(FindingStatus.Problem, Single(findings, "M08.intel-microcode").Status);
    }

    [Fact]
    public async Task Raptor_lake_with_windows_loaded_microcode_but_old_bios_is_improvable()
    {
        var context = Context(RaptorLake, microcode: [0x2F, 0x01, 0x00, 0x00], previousMicrocode: [0x04, 0x01, 0x00, 0x00]);

        var findings = await Detect(context);

        var microcode = Single(findings, "M08.intel-microcode");
        Assert.Equal(FindingStatus.Improvable, microcode.Status);
        Assert.Contains("0x104", microcode.Current);
    }

    [Fact]
    public async Task Raptor_lake_microcode_missing_or_denied_is_unknown()
    {
        var missing = await Detect(Context(RaptorLake, microcode: null));
        Assert.Equal(FindingStatus.Unknown, Single(missing, "M08.intel-microcode").Status);

        var registry = Registry().Deny(RegistryHive.LocalMachine, BiosModule.CpuKey);
        var denied = await Detect(Context(RaptorLake, registry: registry));
        Assert.Equal(FindingStatus.Unknown, Single(denied, "M08.intel-microcode").Status);
    }

    [Fact]
    public async Task Other_cpu_only_shows_microcode_revision()
    {
        var findings = await Detect(Context(MsiDesktop, microcode: [0xF0, 0x00, 0x00, 0x00]));

        Assert.DoesNotContain(findings, f => f.Id == "M08.intel-microcode");
        var info = Single(findings, "M08.microcode");
        Assert.Equal(FindingStatus.Info, info.Status);
        Assert.Equal("0xF0", info.Current);
    }

    [Fact]
    public async Task Certificates_not_deployed_is_a_warning()
    {
        var registry = Registry(status: "InProgress", capable: 1, error: 0x80070015);
        var events = new FakeEventLogs()
            .Add("System", BiosModule.TpmWmiProvider, 1808, new DateTime(2026, 6, 1))
            .Add("System", BiosModule.TpmWmiProvider, 1801, new DateTime(2026, 9, 20));

        var findings = await Detect(Context(MsiDesktop, registry: registry, events: events));

        Assert.Equal(FindingStatus.Warning, Single(findings, "M08.ca2023-status").Status);
        Assert.Equal("en cours (InProgress)", Single(findings, "M08.ca2023-status").Current);
        Assert.Equal("ms-settings:windowsupdate", Single(findings, "M08.ca2023-status").SettingsPage);
        Assert.Null(Single(findings, "M08.ca2023-error").SettingsPage);
        Assert.Equal(FindingStatus.Warning, Single(findings, "M08.ca2023-error").Status);
        Assert.Equal("code 0x80070015", Single(findings, "M08.ca2023-error").Current);
        // 1801 = certificats en attente d'être appliqués : une information, sans conseil de BIOS.
        var journal = Single(findings, "M08.secure-boot-events");
        Assert.Equal(FindingStatus.Info, journal.Status);
        Assert.Contains("1801", journal.Current);
        Assert.DoesNotContain("BIOS", journal.Advice, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Info, Single(findings, "M08.boot-manager-2023").Status);
        Assert.DoesNotContain(findings, f => f.Id == "M08.dbdefault");
    }

    [Theory]
    [InlineData(1795, "erreur renvoyée par le firmware", "dernier BIOS")]
    [InlineData(1796, "variable Secure Boot", "dernier BIOS")]
    [InlineData(1802, "problème connu du firmware", "fabricant de l'appareil")]
    [InlineData(1803, "clé KEK", "fabricant de l'appareil")]
    public async Task Secure_boot_failure_events_are_a_warning_with_firmware_advice(int eventId, string what, string advice)
    {
        // L'échec reste signalé même si un 1801 (attente) a suivi : aucune réussite (1808) ne l'a effacé.
        var events = new FakeEventLogs()
            .Add("System", BiosModule.TpmWmiProvider, 1808, new DateTime(2026, 6, 1))
            .Add("System", BiosModule.TpmWmiProvider, eventId, new DateTime(2026, 9, 10))
            .Add("System", BiosModule.TpmWmiProvider, 1801, new DateTime(2026, 9, 20));

        var findings = await Detect(Context(MsiDesktop, registry: Registry(status: "InProgress", capable: 1), events: events));

        var journal = Single(findings, "M08.secure-boot-events");
        Assert.Equal(FindingStatus.Warning, journal.Status);
        Assert.StartsWith("événement " + eventId.ToString(System.Globalization.CultureInfo.InvariantCulture), journal.Current, StringComparison.Ordinal);
        Assert.Contains(what, journal.Current, StringComparison.Ordinal);
        Assert.Contains(advice, journal.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_device_key_ends_with_what_remains_to_be_done()
    {
        var events = new FakeEventLogs().Add("System", BiosModule.TpmWmiProvider, 1803, new DateTime(2026, 9, 10));

        var findings = await Detect(Context(MsiDesktop, registry: Registry(status: "InProgress", capable: 1), events: events));

        Assert.EndsWith(NothingElse, Single(findings, "M08.secure-boot-events").Advice, StringComparison.Ordinal);
    }

    private const string NothingElse = "Si le fabricant ne propose rien, vous ne pouvez rien faire de plus. Ne désactivez pas Secure Boot.";

    /// <summary>Windows attend un geste de la personne (1032 : BitLocker ; 1800 : redémarrage) : une information, sans conseil de BIOS.</summary>
    [Theory]
    [InlineData(1032, "BitLocker", "https://support.microsoft.com/help/5016061")]
    [InlineData(1800, "redémarrage nécessaire", "Redémarrez (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »), puis relancez l'audit.")]
    public async Task Waiting_events_say_what_windows_waits_for(int eventId, string what, string advice)
    {
        // Le PC a démarré avant tous ces événements.
        async Task<Finding> Journal(FakeEventLogs events) => Single(await WithBoot(events, new DateTime(2026, 9, 1)), "M08.secure-boot-events");

        // Seul, après une réussite ou un échec, ou suivi d'une simple attente (1801) : c'est lui qui dit quoi faire.
        foreach (var events in new[] { Events((eventId, 10)), Events((1808, 5), (eventId, 10)), Events((1796, 5), (eventId, 10)), Events((eventId, 10), (1801, 12)) })
        {
            var waiting = await Journal(events);
            Assert.Equal(FindingStatus.Info, waiting.Status);
            Assert.Contains($"événement {eventId} (", waiting.Current, StringComparison.Ordinal);
            Assert.Contains(what, waiting.Current, StringComparison.Ordinal);
            Assert.Contains(advice, waiting.Advice, StringComparison.Ordinal);
            Assert.DoesNotContain("BIOS", waiting.Advice, StringComparison.Ordinal);
            Assert.DoesNotContain("manage-bde", waiting.Advice, StringComparison.OrdinalIgnoreCase);
            Assert.False(waiting.Fixable);
        }

        // Suivi d'une réussite : oublié. Suivi d'un échec : l'échec d'abord.
        Assert.Equal(FindingStatus.Ok, (await Journal(Events((eventId, 10), (1808, 12)))).Status);
        Assert.Contains("événement 1796", (await Journal(Events((eventId, 10), (1796, 12)))).Current, StringComparison.Ordinal);
    }

    /// <summary>« Aucun événement depuis 180 jours » : l'explication dit depuis quand le journal garde des traces, s'il est plus court.</summary>
    [Fact]
    public async Task No_secure_boot_event_says_how_far_back_the_log_goes()
    {
        async Task<Finding> From(DateTime? oldest) => Single(await Detect(Context(MsiDesktop, events: new FakeEventLogs { Oldest = oldest })), "M08.secure-boot-events");

        var unknown = await From(null);
        var recent = await From(new DateTime(2026, 9, 1));

        Assert.StartsWith("aucun événement", recent.Current, StringComparison.Ordinal);
        Assert.Equal((unknown.Status, unknown.Current), (recent.Status, recent.Current));
        Assert.EndsWith("que depuis le 01/09/2026 : rien ne peut en être dit pour les jours d'avant.", recent.Explanation, StringComparison.Ordinal);
        Assert.Equal(unknown.Explanation, (await From(new DateTime(2025, 1, 1))).Explanation);
    }

    private static FakeEventLogs Events(params (int Id, int Day)[] events) =>
        events.Aggregate(new FakeEventLogs(), (logs, e) => logs.Add("System", BiosModule.TpmWmiProvider, e.Id, new DateTime(2026, 9, e.Day)));

    /// <summary>Certificats en cours, avec ces événements et cette date du dernier démarrage de Windows (<c>null</c> : non lue).</summary>
    private static Task<IReadOnlyList<Finding>> WithBoot(FakeEventLogs events, DateTime? boot)
    {
        var cim = BaseCim(new DateTime(2024, 6, 7));
        if (boot is not null)
        {
            cim.Answer(Maus.Core.Workshop.LastRestart.BootQuery, new Dictionary<string, object?> { ["LastBootUpTime"] = boot });
        }

        return Detect(Context(MsiDesktop, registry: Registry(status: "InProgress", capable: 1), cim: cim, events: events));
    }

    /// <summary>Un redémarrage lève l'attente de 1800 : la ligne passe à la suite, sans redemander un redémarrage déjà fait.</summary>
    [Fact]
    public async Task Restart_wait_ends_with_the_restart()
    {
        var restarted = new DateTime(2026, 9, 11);
        async Task<Finding> Journal(DateTime? boot, params (int Id, int Day)[] events) => Single(await WithBoot(Events(events), boot), "M08.secure-boot-events");

        var pending = await Journal(restarted, (1800, 10), (1801, 12));
        Assert.StartsWith("événement 1801", pending.Current, StringComparison.Ordinal);
        Assert.Equal(BiosModule.WindowsUpdatePage, pending.SettingsPage);

        Assert.StartsWith("événement 1032", (await Journal(restarted, (1032, 9), (1800, 10))).Current, StringComparison.Ordinal);
        Assert.StartsWith("événement 1796", (await Journal(restarted, (1796, 9), (1800, 10))).Current, StringComparison.Ordinal);
        Assert.StartsWith("événement 1800", (await Journal(restarted, (1800, 10), (1800, 12))).Current, StringComparison.Ordinal);

        // Aucun autre événement : le journal n'est pas vide, et le redémarrage est fait.
        var alone = await Journal(restarted, (1800, 10));
        Assert.Equal(FindingStatus.Info, alone.Status);
        Assert.StartsWith("événement 1800", alone.Current, StringComparison.Ordinal);
        Assert.StartsWith("Ce PC a redémarré depuis cet événement", alone.Advice, StringComparison.Ordinal);
        Assert.Equal(BiosModule.WindowsUpdatePage, alone.SettingsPage);

        // Date de démarrage non lue : MAUS n'affirme rien, et un échec déjà noté reste devant.
        Assert.Contains("Si vous n'avez pas redémarré depuis le 10/09/2026", (await Journal(null, (1800, 10))).Advice, StringComparison.Ordinal);
        Assert.StartsWith("événement 1796", (await Journal(null, (1796, 9), (1800, 10))).Current, StringComparison.Ordinal);
    }

    /// <summary>À l'écran, le bouton du conseil ouvre sa première adresse : la marche à suivre. L'aide sur la clé a son propre bouton, dans l'encadré.</summary>
    [Fact]
    public async Task Bitlocker_wait_opens_the_steps_and_the_key_help_separately()
    {
        var registry = Registry(status: "InProgress", capable: 1, error: 0x80070015).Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "UEFICA2023ErrorEvent", 1032);
        var findings = await Detect(Context(MsiDesktop, registry: registry, events: Events((1032, 10))));

        foreach (var id in new[] { "M08.ca2023-status", "M08.ca2023-error", "M08.secure-boot-events" })
        {
            var finding = Single(findings, id);
            Assert.Equal(BiosModule.SecureBootEventsUrl, LinkText.FirstLink(finding.Advice)?.OriginalString);
            Assert.Equal(BitLockerState.RecoveryKeyHelpUrl, LinkText.FirstLink(finding.Callout)?.OriginalString);
        }
    }

    [Fact]
    public async Task Bitlocker_wait_newer_than_a_failure_replaces_the_bios_advice()
    {
        var findings = await WithBoot(Events((1796, 5), (1032, 10)), boot: null);

        Assert.StartsWith("événement 1032", Single(findings, "M08.secure-boot-events").Current, StringComparison.Ordinal);
        Assert.DoesNotContain("BIOS", Single(findings, "M08.ca2023-status").Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bitlocker_wait_replaces_the_bios_advice_of_the_certificates()
    {
        // D'après le journal.
        var events = new FakeEventLogs().Add("System", BiosModule.TpmWmiProvider, 1032, new DateTime(2026, 9, 10));
        var fromLog = Single(await Detect(Context(MsiDesktop, registry: Registry(status: "InProgress", capable: 1), events: events)), "M08.ca2023-status");
        Assert.Equal(FindingStatus.Warning, fromLog.Status);
        Assert.Contains(BiosModule.SecureBootEventsUrl, fromLog.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("BIOS", fromLog.Advice, StringComparison.Ordinal);

        // D'après l'événement que Windows associe au code d'erreur.
        var registry = Registry(status: "InProgress", capable: 1, error: 0x80070015).Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "UEFICA2023ErrorEvent", 1032);
        var fromRegistry = await Detect(Context(MsiDesktop, registry: registry, events: new FakeEventLogs()));
        foreach (var id in new[] { "M08.ca2023-status", "M08.ca2023-error" })
        {
            Assert.Equal(fromLog.Advice, Single(fromRegistry, id).Advice);
        }

        // Un autre événement garde le conseil du BIOS.
        registry.Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "UEFICA2023ErrorEvent", 1796);
        Assert.Contains("dernier BIOS", Single(await Detect(Context(MsiDesktop, registry: registry, events: new FakeEventLogs())), "M08.ca2023-error").Advice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("de")]
    [InlineData("pt-BR")]
    public async Task Unfinished_certificates_first_say_that_the_pc_still_starts(string language)
    {
        const string effect = "Votre PC continue de démarrer et de recevoir ses mises à jour ; sans les certificats de 2023, il ne reçoit plus les nouvelles protections du démarrage.";
        if (language != "fr")
        {
            // Phrase entière sur l'accueil simple, qui s'arrête à 240 caractères.
            var translated = Maus.Core.Localization.Texts.Load(language)[effect];
            Assert.Equal(translated, Maus.Core.Simple.SimpleVerdict.FirstSentence(translated));
            return;
        }

        foreach (var status in new[] { "NotStarted", "InProgress" })
        {
            var finding = Single(await Detect(Context(MsiDesktop, registry: Registry(status: status, capable: 0))), "M08.ca2023-status");
            Assert.Equal(FindingStatus.Warning, finding.Status);
            Assert.Equal(effect, Maus.Core.Simple.SimpleVerdict.WhyOf(finding));
            Assert.StartsWith(effect + " Les certificats Microsoft de 2011", finding.Explanation, StringComparison.Ordinal);
            Assert.EndsWith(NothingElse, finding.Advice, StringComparison.Ordinal);
        }

        var updated = Single(await Detect(Context(MsiDesktop)), "M08.ca2023-status");
        Assert.Null(updated.Reason);
        Assert.DoesNotContain(effect, updated.Explanation, StringComparison.Ordinal);
        var off = Single(await Detect(Context(MsiDesktop, registry: Registry(secureBoot: 0, status: "NotStarted"))), "M08.ca2023-status");
        Assert.DoesNotContain(effect, off.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Avis de Microsoft sur le modèle de PC : seuls les débuts connus changent le conseil ; l'état « Constaté » reste le même.</summary>
    [Theory]
    [InlineData("Temporarily Paused", FindingStatus.Info, "il reprendra seul")]
    [InlineData(" temporarily paused ", FindingStatus.Info, "il reprendra seul")]
    [InlineData("Not Supported – Known Limitation", FindingStatus.Warning, "Demandez au fabricant")]
    [InlineData("Under Observation - More Data Needed", FindingStatus.Warning, "pas encore assez de données")]
    [InlineData("No Data Observed - Action Required", FindingStatus.Warning, "dernier BIOS")]
    [InlineData("High Confidence", FindingStatus.Warning, "dernier BIOS")]
    [InlineData("Something Else", FindingStatus.Warning, "dernier BIOS")]
    [InlineData(null, FindingStatus.Warning, "dernier BIOS")]
    public async Task Certificate_advice_follows_what_microsoft_says_of_the_model(string? confidence, FindingStatus status, string advice)
    {
        var registry = Registry(status: "InProgress", capable: 1);
        if (confidence is not null)
        {
            registry.Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "ConfidenceLevel", confidence);
        }

        var finding = Single(await Detect(Context(MsiDesktop, registry: registry, events: new FakeEventLogs())), "M08.ca2023-status");

        Assert.Equal((status, "en cours (InProgress)"), (finding.Status, finding.Current));
        Assert.Contains(advice, finding.Advice, StringComparison.Ordinal);
        Assert.Equal(advice == "dernier BIOS", finding.Advice!.Contains("dernier BIOS", StringComparison.Ordinal));
        Assert.Equal(status == FindingStatus.Info, finding.Advice!.Contains("Le fabricant peut aussi proposer une mise à jour du BIOS", StringComparison.Ordinal));

        // Certificats déjà en place : cet avis ne change rien.
        registry.Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "UEFICA2023Status", "Updated");
        Assert.Equal(FindingStatus.Ok, Single(await Detect(Context(MsiDesktop, registry: registry)), "M08.ca2023-status").Status);
    }

    /// <summary>Déploiement mis en pause par Microsoft : l'événement 1802 en donne la raison, les trois lignes sont des informations. Tout autre échec reste orange.</summary>
    [Theory]
    [InlineData("Temporarily Paused", 1802, FindingStatus.Info, FindingStatus.Info)]
    [InlineData("Temporarily Paused", 1795, FindingStatus.Info, FindingStatus.Warning)]
    [InlineData("Temporarily Paused", 1796, FindingStatus.Info, FindingStatus.Warning)]
    [InlineData("Temporarily Paused", 1803, FindingStatus.Info, FindingStatus.Warning)]
    [InlineData("High Confidence", 1802, FindingStatus.Warning, FindingStatus.Warning)]
    public async Task A_known_issue_is_informative_only_while_microsoft_pauses_the_rollout(string confidence, int eventId, FindingStatus certificates, FindingStatus failure)
    {
        var registry = Registry(status: "InProgress", capable: 1, error: 0x80070015)
            .Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "UEFICA2023ErrorEvent", eventId)
            .Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "ConfidenceLevel", confidence);

        var findings = await Detect(Context(MsiDesktop, registry: registry, events: Events((eventId, 10))));

        Assert.Equal(certificates, Single(findings, "M08.ca2023-status").Status);
        Assert.Equal((failure, "code 0x80070015"), (Single(findings, "M08.ca2023-error").Status, Single(findings, "M08.ca2023-error").Current));
        var journal = Single(findings, "M08.secure-boot-events");
        Assert.Equal(failure, journal.Status);
        Assert.StartsWith($"événement {eventId} (", journal.Current, StringComparison.Ordinal);

        var ids = new[] { "M08.ca2023-status", "M08.ca2023-error", "M08.secure-boot-events" };
        var verdict = Maus.Core.Simple.SimpleVerdict.From([new ModuleResult("M08", "BIOS", findings, TimeSpan.Zero, null)], null);
        Assert.Equal(failure != FindingStatus.Info, verdict.Repair.Concat(verdict.DoItYourself).Any(l => ids.Contains(l.FindingId)));
    }

    [Fact]
    public async Task Failure_older_than_the_last_success_is_forgotten()
    {
        var events = new FakeEventLogs()
            .Add("System", BiosModule.TpmWmiProvider, 1802, new DateTime(2026, 6, 1))
            .Add("System", BiosModule.TpmWmiProvider, 1808, new DateTime(2026, 9, 20));

        var findings = await Detect(Context(MsiDesktop, events: events));

        Assert.Equal(FindingStatus.Ok, Single(findings, "M08.secure-boot-events").Status);
    }

    [Fact]
    public async Task Missing_certificate_status_is_unknown_when_secure_boot_is_on()
    {
        var findings = await Detect(Context(MsiDesktop, registry: Registry(status: null)));

        Assert.Equal(FindingStatus.Unknown, Single(findings, "M08.ca2023-status").Status);
    }

    [Fact]
    public async Task Secure_boot_off_is_a_warning_and_certificates_become_informative()
    {
        var registry = Registry(secureBoot: 0, status: "NotStarted", capable: 0);
        var events = new FakeEventLogs().Add("System", BiosModule.TpmWmiProvider, 1795, new DateTime(2026, 9, 1));

        var findings = await Detect(Context(MsiDesktop, registry: registry, events: events));

        Assert.Equal(FindingStatus.Warning, Single(findings, "M08.secure-boot").Status);
        Assert.Equal(("désactivé", "activé"), (Single(findings, "M08.secure-boot").Current, Single(findings, "M08.secure-boot").Expected));
        Assert.Equal(FindingStatus.Info, Single(findings, "M08.ca2023-status").Status);
        Assert.Equal(FindingStatus.Info, Single(findings, "M08.secure-boot-events").Status);
    }

    [Fact]
    public async Task Secure_boot_value_absent_is_unknown()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, BiosModule.CpuKey, "Update Revision", new byte[] { 0xF0, 0, 0, 0 });

        var findings = await Detect(Context(MsiDesktop, registry: registry));

        Assert.Equal(FindingStatus.Unknown, Single(findings, "M08.secure-boot").Status);
        Assert.Equal(FindingStatus.Info, Single(findings, "M08.ca2023-status").Status);
    }

    /// <summary>Mode BIOS hérité : ni conseil de couper le CSM, ni conseil d'activer Secure Boot ; une ancienne marque « voulu » tient toujours.</summary>
    [Theory]
    [InlineData(0, "désactivé")]
    [InlineData(null, "non renseigné")]
    public async Task Secure_boot_does_not_apply_to_a_pc_started_in_legacy_mode(int? value, string former)
    {
        var secureBoot = Single(await Detect(Context(MsiDesktop, registry: Registry(secureBoot: value), cim: Volume(1, 1)), startupMode: 1), "M08.secure-boot");

        Assert.Equal((FindingStatus.Info, "sans objet : PC démarré en mode BIOS hérité (CSM)"), (secureBoot.Status, secureBoot.Current));
        Assert.Contains("fonctionne et continue de recevoir ses correctifs", secureBoot.Explanation, StringComparison.Ordinal);
        Assert.Contains("la prochaine version annuelle de Windows 11 demandera le mode UEFI", secureBoot.Explanation, StringComparison.Ordinal);
        Assert.StartsWith("Ne désactivez pas le CSM seul", secureBoot.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("se réactive", secureBoot.Advice, StringComparison.Ordinal);
        Assert.Null(secureBoot.Callout);
        Assert.NotNull((Maus.Core.Preferences.UserPreferences.Default with { Acknowledged = [new("M08.secure-boot", former, DateTimeOffset.UnixEpoch, "fr")] }).AcknowledgementFor(secureBoot));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(null)]
    public async Task Secure_boot_off_is_guided_with_the_key_first_and_the_way_back(int? mode)
    {
        var secureBoot = Single(await Detect(Context(MsiDesktop, registry: Registry(secureBoot: 0), cim: Volume(1, 1)), mode), "M08.secure-boot");

        Assert.Equal((FindingStatus.Warning, "désactivé"), (secureBoot.Status, secureBoot.Current));
        Assert.Contains("Notez d'abord votre clé de récupération BitLocker", secureBoot.Advice, StringComparison.Ordinal);
        Assert.Contains("CSM désactivé", secureBoot.Advice, StringComparison.Ordinal);
        Assert.EndsWith("remettez le réglage d'avant dans le BIOS.", secureBoot.Advice, StringComparison.Ordinal);
        Assert.Equal(mode is null, secureBoot.Advice!.StartsWith("Vérifiez dans Informations système", StringComparison.Ordinal));
        Assert.StartsWith("À faire avant de changer ce réglage du BIOS.", secureBoot.Callout, StringComparison.Ordinal);
        Assert.DoesNotContain("mettre à jour le BIOS", secureBoot.Callout, StringComparison.Ordinal);
        Assert.Contains("la suspension de BitLocker peut être absente", secureBoot.Callout, StringComparison.Ordinal);
        Assert.DoesNotContain("allégé, ce réglage", secureBoot.Callout, StringComparison.Ordinal);

        var clear = Single(await Detect(Context(MsiDesktop, registry: Registry(secureBoot: 0), cim: Volume(0, 0, 0)), mode), "M08.secure-boot");
        Assert.Null(clear.Callout);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(null, true)]
    public async Task Secure_boot_not_published_only_mentions_legacy_mode_when_it_is_possible(int? mode, bool legacyIsPossible)
    {
        var secureBoot = Single(await Detect(Context(MsiDesktop, registry: Registry(secureBoot: null)), mode), "M08.secure-boot");

        Assert.Equal((FindingStatus.Unknown, "non renseigné"), (secureBoot.Status, secureBoot.Current));
        Assert.Equal(legacyIsPossible, secureBoot.Explanation.Contains("BIOS hérité", StringComparison.Ordinal));
    }

    [Fact]
    public async Task No_servicing_events_is_neutral()
    {
        var findings = await Detect(Context(MsiDesktop, events: new FakeEventLogs()));

        Assert.Equal(FindingStatus.Info, Single(findings, "M08.secure-boot-events").Status);
    }

    [Fact]
    public async Task Default_keys_without_2023_certificate_are_a_warning()
    {
        var context = Context(MsiDesktop);

        var findings = await new BiosModule(new FakeFirmware(Encoding.ASCII.GetBytes("Microsoft Corporation UEFI CA 2011"))).DetectAsync(context, CancellationToken.None);

        var keys = Single(findings, "M08.dbdefault");
        Assert.Equal(FindingStatus.Warning, keys.Status);
        Assert.Contains("Ne restaurez pas", keys.Advice);
    }

    [Fact]
    public async Task Default_keys_need_admin_or_published_variable()
    {
        var notElevated = await Detect(Context(MsiDesktop, elevated: false));
        Assert.Equal(FindingStatus.Unknown, Single(notElevated, "M08.dbdefault").Status);

        var absent = await new BiosModule(new FakeFirmware((byte[]?)null)).DetectAsync(Context(MsiDesktop), CancellationToken.None);
        Assert.Equal(FindingStatus.Unknown, Single(absent, "M08.dbdefault").Status);

        var denied = await new BiosModule(new FakeFirmware(new MausAccessDeniedException("refusé"))).DetectAsync(Context(MsiDesktop), CancellationToken.None);
        Assert.Equal(FindingStatus.Unknown, Single(denied, "M08.dbdefault").Status);

        var legacy = await new BiosModule(new FakeFirmware(new DataSourceUnavailableException("BIOS hérité"))).DetectAsync(Context(MsiDesktop), CancellationToken.None);
        Assert.Equal(FindingStatus.Unknown, Single(legacy, "M08.dbdefault").Status);
    }

    private const string VolumeId = @"\\?\Volume{11111111-2222-3333-4444-555555555555}\";
    private const string KeyId = "{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}";
    private const string KeyIdShown = "AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE";

    /// <summary>Disque système avec BitLocker, tel que Windows le décrit ; <paramref name="pin"/> : un protecteur TPM + PIN existe.</summary>
    private static FakeCim Volume(uint protection, uint conversion, uint percent = 100, bool pin = false, string[]? recovery = null, FakeCim? cim = null)
    {
        var query = BitLockerState.VolumeQuery(VolumeId);
        return (cim ?? BaseCim(new DateTime(2026, 5, 1)))
            .Answer(BiosModule.BitLockerQuery, CimScopes.BitLocker,
                new Dictionary<string, object?> { ["DeviceID"] = @"\\?\Volume{other}\", ["DriveLetter"] = "D:", ["ProtectionStatus"] = 0u, ["VolumeType"] = 1u },
                new Dictionary<string, object?> { ["DeviceID"] = VolumeId, ["DriveLetter"] = "C:", ["ProtectionStatus"] = protection, ["VolumeType"] = 0u })
            .AnswerMethod(query, BitLockerState.ConversionMethod,
                new Dictionary<string, object?> { ["ConversionStatus"] = conversion, ["EncryptionPercentage"] = percent, ["ReturnValue"] = 0u },
                CimScopes.BitLocker)
            .AnswerMethod(query, BitLockerState.ProtectorsMethod, parameters => new Dictionary<string, object?>
            {
                ["ReturnValue"] = 0u,
                ["VolumeKeyProtectorID"] = (uint)parameters!["KeyProtectorType"]! switch
                {
                    3 => recovery ?? [KeyId],
                    4 when pin => ["{99999999-0000-0000-0000-000000000000}"],
                    _ => Array.Empty<string>(),
                },
            }, CimScopes.BitLocker);
    }

    private static string AllTexts(Finding finding) =>
        string.Join(' ', finding.Current, finding.Explanation, finding.Advice, finding.Callout, finding.SideNote, finding.ScreenOnlyNote);

    [Fact]
    public async Task Bitlocker_active_says_a_key_exists_and_never_that_it_is_saved()
    {
        var findings = await Detect(Context(MsiDesktop, cim: Volume(1, 1)));

        var bitlocker = Single(findings, "M08.bitlocker");
        Assert.Equal(FindingStatus.Info, bitlocker.Status);
        Assert.Equal("disque chiffré, protection active", bitlocker.Current);
        Assert.Contains("Une clé de récupération existe", bitlocker.Advice);
        Assert.Contains("vérifiez que vous l'avez", bitlocker.Advice);
        Assert.Contains(BitLockerState.RecoveryKeyHelpUrl, bitlocker.Advice);
        Assert.Contains(KeyIdShown, bitlocker.ScreenOnlyNote);
        Assert.DoesNotContain(KeyIdShown, bitlocker.Advice);
        Assert.DoesNotContain("sauvegardée", AllTexts(bitlocker), StringComparison.OrdinalIgnoreCase);
        Assert.False(bitlocker.Fixable);
    }

    [Fact]
    public async Task Bitlocker_only_calls_the_documented_reads_and_never_a_method_that_reads_the_key()
    {
        var cim = Volume(1, 1);

        await Detect(Context(MsiDesktop, cim: cim));

        Assert.Equal(
            new[] { BitLockerState.ConversionMethod, BitLockerState.ProtectorsMethod },
            cim.InvokedMethods.Distinct().Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(2u, 37u, "partiellement chiffré (37 %), chiffrement en cours")]
    [InlineData(3u, 37u, "partiellement chiffré (37 %), déchiffrement en cours")]
    [InlineData(4u, 37u, "partiellement chiffré (37 %), chiffrement en pause")]
    [InlineData(5u, 37u, "partiellement chiffré (37 %), déchiffrement en pause")]
    [InlineData(1u, 100u, "disque chiffré, protection non active")]
    [InlineData(0u, 0u, "disque non chiffré")]
    public async Task Bitlocker_protection_off_tells_how_much_of_the_disk_is_encrypted(uint conversion, uint percent, string expected)
    {
        var findings = await Detect(Context(MsiDesktop, cim: Volume(0, conversion, percent)));

        Assert.Equal(expected, Single(findings, "M08.bitlocker").Current);
    }

    [Fact]
    public async Task Bitlocker_conversion_unread_does_not_claim_the_disk_is_clear()
    {
        var cim = BaseCim(new DateTime(2026, 5, 1))
            .Answer(BiosModule.BitLockerQuery, CimScopes.BitLocker, new Dictionary<string, object?> { ["DeviceID"] = VolumeId, ["DriveLetter"] = "C:", ["ProtectionStatus"] = 0u });

        var bitlocker = Single(await Detect(Context(MsiDesktop, cim: cim)), "M08.bitlocker");

        Assert.Contains("partiellement chiffré", bitlocker.Current);
        Assert.Null(bitlocker.ScreenOnlyNote);
    }

    [Fact]
    public async Task Bitlocker_without_recovery_password_says_so_without_inventing_a_key()
    {
        var bitlocker = Single(await Detect(Context(MsiDesktop, cim: Volume(1, 1, recovery: []))), "M08.bitlocker");

        Assert.Contains("aucune clé de récupération", bitlocker.Advice);
        Assert.DoesNotContain("Une clé de récupération existe", bitlocker.Advice);
        Assert.Null(bitlocker.ScreenOnlyNote);
    }

    [Fact]
    public async Task Bitlocker_callout_when_active_on_every_finding_that_talks_about_updating_the_bios()
    {
        var cim = Volume(1, 1, cim: BaseCim(new DateTime(2024, 6, 7)));

        var findings = await Detect(Context(MsiDesktop, biosDate: new DateTime(2024, 6, 7), cim: cim));

        foreach (var id in new[] { "M08.bitlocker", "M08.bios-age", "M08.update-method" })
        {
            var callout = Single(findings, id).Callout;
            Assert.Contains("BitLocker est actif", callout);
            Assert.Contains(BitLockerState.RecoveryKeyHelpUrl, callout);
            Assert.Contains("manage-bde -protectors -disable C: -rc 2", callout);
            Assert.Contains("MAUS ne suspend rien lui-même et ne touche pas au BIOS.", callout);
            Assert.Contains("Sur un Windows modifié ou allégé, ce réglage peut être absent ou se comporter autrement : gardez d'abord votre clé.", callout);
            Assert.DoesNotContain("TPM + PIN", callout);
        }

        Assert.Null(Single(findings, "M08.board").Callout);
        Assert.DoesNotContain(findings, f => f.Fixable && f.Id == "M08.bitlocker");
    }

    /// <summary>« Installez le dernier BIOS du fabricant », sur les lignes des certificats : la personne doit d'abord avoir sa clé BitLocker.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Temporarily Paused")]
    [InlineData("Not Supported – Known Limitation")]
    public async Task Bitlocker_callout_is_also_on_the_certificate_lines_that_lead_to_a_bios_update(string? confidence)
    {
        FakeRegistry Pc()
        {
            var registry = Registry(status: "InProgress", capable: 1, error: 0x80070015).Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "UEFICA2023ErrorEvent", 1796);
            return confidence is null ? registry : registry.Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "ConfidenceLevel", confidence);
        }

        var findings = await Detect(Context(MsiDesktop, registry: Pc(), cim: Volume(1, 1), events: Events((1796, 10))));

        foreach (var id in new[] { "M08.ca2023-status", "M08.ca2023-error", "M08.secure-boot-events" })
        {
            Assert.Contains("fabricant", Single(findings, id).Advice, StringComparison.Ordinal);
            Assert.Contains("BitLocker est actif", Single(findings, id).Callout, StringComparison.Ordinal);
        }

        Assert.Null(Single(findings, "M08.board").Callout);

        // BitLocker inactif : rien à noter avant.
        var off = await Detect(Context(MsiDesktop, registry: Pc(), cim: Volume(0, 0, 0), events: Events((1796, 10))));
        Assert.DoesNotContain(off, f => f.Callout is not null);

        // Certificats en attente, sans échec : aucun BIOS à installer sur la ligne du journal.
        var pending = await Detect(Context(MsiDesktop, registry: Registry(), cim: Volume(1, 1), events: Events((1801, 10))));
        Assert.Null(Single(pending, "M08.secure-boot-events").Callout);
    }

    [Fact]
    public async Task Bitlocker_callout_is_stronger_with_a_tpm_and_pin_protector()
    {
        var callout = Single(await Detect(Context(MsiDesktop, cim: Volume(1, 1, pin: true))), "M08.bitlocker").Callout;

        Assert.Contains("À faire absolument", callout);
        Assert.Contains("TPM + PIN", callout);
    }

    [Fact]
    public async Task Bitlocker_callout_absent_when_inactive()
    {
        var off = await Detect(Context(MsiDesktop, biosDate: new DateTime(2024, 6, 7), cim: Volume(0, 0, 0, cim: BaseCim(new DateTime(2024, 6, 7)))));
        Assert.DoesNotContain(off, f => f.Callout is not null);
        Assert.Null(Single(off, "M08.bitlocker").SideNote);
        Assert.Null(Single(off, "M08.bitlocker").Advice);

        var cim = BaseCim(new DateTime(2026, 5, 1))
            .Throw(BiosModule.BitLockerQuery, new DataSourceUnavailableException("absent") { IsAbsent = true }, CimScopes.BitLocker);
        var unavailable = await Detect(Context(MsiDesktop, cim: cim));
        Assert.Equal("non disponible sur ce PC", Single(unavailable, "M08.bitlocker").Current);
        Assert.DoesNotContain(unavailable, f => f.Callout is not null);
    }

    [Fact]
    public async Task Bitlocker_is_not_read_when_windows_does_not_answer_and_keeps_the_callout()
    {
        // Délai, service WMI arrêté, fournisseur en panne : rien ne dit que BitLocker est absent.
        var cim = BaseCim(new DateTime(2026, 5, 1))
            .Throw(BiosModule.BitLockerQuery, new DataSourceUnavailableException("délai dépassé"), CimScopes.BitLocker);

        var findings = await Detect(Context(MsiDesktop, cim: cim));

        var bitlocker = Single(findings, "M08.bitlocker");
        Assert.Equal(FindingStatus.Unknown, bitlocker.Status);
        Assert.Equal("non lu : Windows ne répond pas", bitlocker.Current);
        Assert.Contains("n'a pas pu lire l'état de BitLocker", bitlocker.Callout);
        Assert.Contains($"manage-bde -protectors -disable {BitLockerState.SystemDrive} -rc 2", bitlocker.Callout);
        Assert.NotNull(Single(findings, "M08.update-method").Callout);
        Assert.Null(bitlocker.SideNote);
    }

    [Fact]
    public async Task Bitlocker_is_not_asked_without_rights_and_says_the_same()
    {
        // Windows réserve cette lecture aux administrateurs : le constat est celui d'un refus, sans l'attendre.
        FakeCim Refusing() => BaseCim(new DateTime(2026, 5, 1))
            .Throw(BiosModule.BitLockerQuery, new MausAccessDeniedException("refusé"), CimScopes.BitLocker);
        var asked = Refusing();
        var notAsked = Refusing();

        var refused = Single(await Detect(Context(MsiDesktop, cim: asked)), "M08.bitlocker");
        var limited = Single(await Detect(Context(MsiDesktop, cim: notAsked, elevated: false)), "M08.bitlocker");

        Assert.Contains(BiosModule.BitLockerQuery, asked.Received);
        Assert.DoesNotContain(notAsked.Received, q => q.Contains("Win32_EncryptableVolume", StringComparison.Ordinal));
        Assert.Empty(notAsked.InvokedMethods);
        Assert.Equal(FindingStatus.Unknown, limited.Status);
        Assert.Contains("administrateur", limited.Explanation, StringComparison.Ordinal);
        Assert.Contains("n'a pas pu lire l'état de BitLocker", limited.Callout);
        Assert.Equivalent(refused, limited, strict: true);
    }

    [Fact]
    public async Task Bitlocker_encrypted_disk_with_an_unknown_protection_state_does_not_say_inactive()
    {
        var bitlocker = Single(await Detect(Context(MsiDesktop, cim: Volume(2, 1))), "M08.bitlocker");

        Assert.Equal("disque chiffré, état de la protection non lu", bitlocker.Current);
        Assert.Contains("n'a pas pu lire l'état de BitLocker", bitlocker.Callout);
    }

    [Theory]
    [InlineData("D:", "D:")]
    [InlineData("e:", "E:")]
    [InlineData("C:\\", "C:")]
    [InlineData("", "C:")]
    [InlineData(null, "C:")]
    public void Bitlocker_drive_letter_is_checked_before_it_reaches_the_command(string? letter, string expected) =>
        Assert.Equal(expected, BitLockerState.ValidDrive(letter));

    [Fact]
    public void Bitlocker_default_drive_is_the_system_drive()
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory)!;

        Assert.Equal(root[..2].ToUpperInvariant(), BitLockerState.SystemDrive);
    }

    [Fact]
    public async Task Bitlocker_callout_stays_general_when_the_state_could_not_be_read()
    {
        var cim = BaseCim(new DateTime(2026, 5, 1))
            .Throw(BiosModule.BitLockerQuery, new MausAccessDeniedException("refusé"), CimScopes.BitLocker);

        var findings = await Detect(Context(MsiDesktop, cim: cim));

        var bitlocker = Single(findings, "M08.bitlocker");
        Assert.Equal(FindingStatus.Unknown, bitlocker.Status);
        Assert.Contains("droits administrateur", bitlocker.Explanation);
        Assert.Contains("n'a pas pu lire l'état de BitLocker", bitlocker.Callout);
        Assert.Contains("S'il est actif", bitlocker.Callout);
        Assert.DoesNotContain("BitLocker est actif sur ce disque", bitlocker.Callout);
        Assert.NotNull(Single(findings, "M08.update-method").Callout);
        Assert.Null(bitlocker.SideNote);
        Assert.Null(bitlocker.ScreenOnlyNote);
    }

    [Fact]
    public async Task Bitlocker_choice_note_informs_without_acting()
    {
        var bitlocker = Single(await Detect(Context(MsiDesktop, cim: Volume(1, 1))), "M08.bitlocker");

        Assert.Contains("c'est votre choix", bitlocker.SideNote);
        Assert.Contains("MAUS ne désactive rien lui-même", bitlocker.SideNote);
        Assert.Contains("quelqu'un qui emporte le PC ou le disque lit les fichiers", bitlocker.SideNote);
        Assert.Contains("déconseillé sur un portable", bitlocker.SideNote);
        Assert.Contains("c'est long et le PC doit rester allumé", bitlocker.SideNote);
        Assert.Contains(BitLockerState.DisableProcedureUrl, bitlocker.SideNote);
        Assert.DoesNotMatch(@"\d\s*%", bitlocker.SideNote);
        Assert.False(bitlocker.Fixable);
        Assert.Equal(FindingStatus.Info, bitlocker.Status);
    }

    [Fact]
    public async Task Bitlocker_key_identifier_stays_out_of_every_export_but_reaches_the_screen()
    {
        var findings = await Detect(Context(MsiDesktop, cim: Volume(1, 1)));
        var module = new ModuleResult("M08", "BIOS", findings, TimeSpan.Zero);
        var report = AuditReport.Create(Context(MsiDesktop), [module]);
        var privacy = new PrivacyFilter(null, null, null);
        var text = new StringWriter();

        TextReport.Write(report, text, useColor: false, privacy);

        Assert.DoesNotContain(KeyIdShown, text.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(KeyIdShown, report.ToJson(privacy), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(KeyIdShown, FindingsCsv.Build(report, privacy, System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(KeyIdShown, HtmlReport.Build(new HtmlReportInput { After = report, Privacy = privacy }), StringComparison.OrdinalIgnoreCase);

        // Le moteur la transmet bien à l'interface : le masquage ne vaut que pour les fichiers.
        var bitlocker = Single(findings, "M08.bitlocker");
        var sent = Maus.Core.Engine.Broker.EngineProtocol.FromElement<Finding>(Maus.Core.Engine.Broker.EngineProtocol.ToElement(bitlocker));
        Assert.Contains(KeyIdShown, sent!.ScreenOnlyNote);
    }

    [Fact]
    public async Task Bitlocker_suspend_step_reaches_every_readable_report_but_never_the_key_identifier()
    {
        var findings = await Detect(Context(MsiDesktop, cim: Volume(1, 1)));
        var module = new ModuleResult("M08", "BIOS", findings, TimeSpan.Zero);
        var report = AuditReport.Create(Context(MsiDesktop), [module]);
        var privacy = new PrivacyFilter(null, null, null);
        var text = new StringWriter();
        TextReport.Write(report, text, useColor: false, privacy);
        var html = HtmlReport.Build(new HtmlReportInput { After = report, Privacy = privacy });
        var csv = FindingsCsv.Build(report, privacy, System.Globalization.CultureInfo.InvariantCulture);

        foreach (var written in new[] { text.ToString(), html, csv })
        {
            Assert.Contains("manage-bde -protectors -disable C: -rc 2", written, StringComparison.Ordinal);
            Assert.Contains("MAUS ne suspend rien lui-m", written, StringComparison.Ordinal);
            Assert.Contains(BitLockerState.DisableProcedureUrl, written, StringComparison.Ordinal);
            Assert.DoesNotContain(KeyIdShown, written, StringComparison.OrdinalIgnoreCase);
        }

        // Une ligne par constat dans le tableau : l'encadré reste dans la cellule du conseil.
        Assert.Equal(report.Modules.Sum(m => m.Findings.Count) + 1, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public async Task Board_finding_names_model_revision_and_tools_without_serial()
    {
        var findings = await Detect(Context(MsiDesktop));

        var board = Single(findings, "M08.board");
        Assert.Equal(FindingStatus.Info, board.Status);
        Assert.Equal("MSI MPG Z390 GAMING PRO CARBON (MS-7B17), révision 1.0", board.Current);
        Assert.DoesNotContain("SERIAL-123", string.Join(' ', findings.Select(f => $"{f.Current} {f.Advice}")));
        var method = Single(findings, "M08.update-method");
        Assert.Contains("M-Flash", method.Current);
        Assert.Contains("Flash BIOS Button", method.Current);
        Assert.DoesNotContain("fTPM", method.Advice);
        Assert.Contains("la virtualisation (Module 16), VBS (Module 13) et Secure Boot (Module 1)", method.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Branded_amd_laptop_points_to_oem_tool_and_ftpm_warning()
    {
        var laptop = new HardwareProfile
        {
            FormFactor = FormFactor.Laptop,
            Manufacturer = "LENOVO",
            Model = "21K5",
            Cpu = new CpuInfo("AMD Ryzen 7 7840U", HardwareVendor.Amd, 8, 16),
        };
        var cim = BaseCim(new DateTime(2026, 1, 1), boardManufacturer: "LENOVO", boardProduct: "21K5CTO1WW");

        var findings = await Detect(Context(laptop, cim: cim));

        var method = Single(findings, "M08.update-method");
        Assert.Equal("Lenovo Vantage", method.Current);
        Assert.Contains("fTPM", method.Advice);
        Assert.Contains("https://pcsupport.lenovo.com/", Single(findings, "M08.board").Advice);
    }

    /// <summary>Machine virtuelle : ni carte mère, ni page de fabricant, ni BIOS à mettre à jour ici. Les textes « Constaté » ne changent pas.</summary>
    [Theory]
    [InlineData("Microsoft Corporation", "Virtual Machine", true)]
    [InlineData("VMware, Inc.", "VMware20,1", true)]
    [InlineData("VMware, Inc.", "VMware20,1", false)]
    public async Task A_virtual_machine_is_not_sent_to_a_board_manufacturer(string maker, string model, bool elevated)
    {
        var virtualPc = RaptorLake with { Manufacturer = maker, Model = model, BoardManufacturer = maker, BoardProduct = model };
        FakeRegistry Pc() => Registry(status: "NotStarted", error: 0x80070005);
        var events = new FakeEventLogs().Add("System", BiosModule.TpmWmiProvider, 1795, new DateTime(2026, 9, 1));
        Task<IReadOnlyList<Finding>> Run(HardwareProfile hardware, FakeRegistry registry) =>
            new BiosModule(new FakeFirmware(Encoding.ASCII.GetBytes("autre")), new FakeStartupMode(2)).DetectAsync(
                Context(hardware, registry: registry, events: events, microcode: [0x1D, 0x01, 0x00, 0x00], cim: BaseCim(new DateTime(2024, 6, 7), maker, model), elevated: elevated), CancellationToken.None);

        var findings = await Run(virtualPc, Pc());
        var real = await Run(virtualPc with { Manufacturer = MsiBoard, Model = "MS-7B17" }, Pc());

        Assert.DoesNotContain(findings, f => f.Id == "M08.update-method");
        Assert.All(findings, f => Assert.DoesNotContain("site officiel du fabricant", f.Advice ?? string.Empty, StringComparison.Ordinal));
        Assert.All(findings, f => Assert.DoesNotContain("Page officielle", f.Advice ?? string.Empty, StringComparison.Ordinal));
        Assert.All(findings, f => Assert.DoesNotContain("dernier BIOS", f.Advice ?? string.Empty, StringComparison.Ordinal));
        // Ce PC inventé ne répond pas pour BitLocker : le rappel de noter sa clé reste, avec ou sans droits administrateur.
        Assert.All(findings, f => Assert.Equal(f.Id == "M08.bitlocker", f.Callout is not null));
        Assert.Null(Single(findings, "M08.board").Advice);
        Assert.DoesNotContain("fabricant", Single(findings, "M08.board").Title, StringComparison.Ordinal);

        var age = Single(findings, "M08.bios-age");
        Assert.Equal((FindingStatus.Info, null), (age.Status, age.Advice));
        Assert.Contains("machine virtuelle", age.Explanation, StringComparison.Ordinal);
        Assert.Contains("PC qui l'héberge", Single(findings, "M08.intel-microcode").Advice, StringComparison.Ordinal);
        if (elevated)
        {
            Assert.Contains("Ne restaurez pas", Single(findings, "M08.dbdefault").Advice, StringComparison.Ordinal);
        }

        foreach (var id in new[] { "M08.ca2023-status", "M08.ca2023-error", "M08.secure-boot-events" })
        {
            Assert.Contains("logiciel de virtualisation à jour", Single(findings, id).Advice, StringComparison.Ordinal);
            Assert.Contains("Ne désactivez pas Secure Boot", Single(findings, id).Advice, StringComparison.Ordinal);
        }

        foreach (var finding in findings)
        {
            var same = Single(real, finding.Id);
            Assert.Equal((finding.Id, same.Current, same.Status), (finding.Id, finding.Current, finding.Status));
        }
    }

    /// <summary>Déploiement en pause : sur un vrai PC, la page du fabricant ; dans une machine virtuelle, ni fabricant ni BIOS.</summary>
    [Fact]
    public async Task A_paused_rollout_names_the_manufacturer_only_on_a_real_pc()
    {
        async Task<Finding> Certificates(string maker, string model)
        {
            var pc = MsiDesktop with { Manufacturer = maker, Model = model, BoardManufacturer = maker, BoardProduct = model };
            var registry = Registry(status: "InProgress", capable: 1).Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "ConfidenceLevel", "Temporarily Paused");
            return Single(await Detect(Context(pc, registry: registry, cim: Volume(1, 1, cim: BaseCim(new DateTime(2024, 6, 7), maker, model)))), "M08.ca2023-status");
        }

        var real = await Certificates(MsiBoard, "MS-7B17");
        var guest = await Certificates("Microsoft Corporation", "Virtual Machine");

        Assert.Equal((FindingStatus.Info, FindingStatus.Info), (real.Status, guest.Status));
        Assert.Contains("il reprendra seul", real.Advice, StringComparison.Ordinal);
        Assert.Contains("Page officielle", real.Advice, StringComparison.Ordinal);
        Assert.Contains("logiciel de virtualisation à jour", guest.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("fabricant", guest.Advice, StringComparison.Ordinal);
        Assert.Null(guest.Callout);
    }

    /// <summary>D'autres conseils demandent de suspendre BitLocker et renvoient à ce constat : il l'explique aussi dans une machine virtuelle.</summary>
    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(0, 0, false)]
    public async Task A_virtual_machine_with_bitlocker_on_is_told_how_to_suspend_it(uint protection, uint conversion, bool told)
    {
        const string Maker = "Microsoft Corporation";
        const string Model = "Virtual Machine";
        var pc = MsiDesktop with { Manufacturer = Maker, Model = Model, BoardManufacturer = Maker, BoardProduct = Model };

        var callout = Single(await Detect(Context(pc, cim: Volume(protection, conversion, cim: BaseCim(new DateTime(2024, 6, 7), Maker, Model)))), "M08.bitlocker").Callout;

        Assert.Equal(told, callout is not null);
        if (told)
        {
            Assert.Contains("manage-bde -protectors -disable", callout, StringComparison.Ordinal);
            Assert.DoesNotContain("BIOS", callout, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Microsoft Corporation", "Virtual Machine", true)]
    [InlineData("VMware, Inc.", "VMware20,1", true)]
    [InlineData("Microsoft Corporation", "Surface Laptop 7", false)]
    public async Task Secure_boot_is_changed_where_the_pc_keeps_it(string maker, string model, bool isVirtual)
    {
        var pc = MsiDesktop with { Manufacturer = maker, Model = model, BoardManufacturer = maker, BoardProduct = model };

        var findings = await Detect(Context(pc, registry: Registry(secureBoot: 0), cim: BaseCim(new DateTime(2024, 6, 7), maker, model), elevated: false));

        var secureBoot = Single(findings, "M08.secure-boot");
        Assert.Equal((FindingStatus.Warning, "désactivé", "activé"), (secureBoot.Status, secureBoot.Current, secureBoot.Expected));
        Assert.Equal(isVirtual, secureBoot.Advice!.Contains("paramètres de cette machine virtuelle", StringComparison.Ordinal));
        Assert.Equal(!isVirtual, secureBoot.Advice.Contains("se réactive dans le BIOS", StringComparison.Ordinal));

        // La mise en garde sur la clé BitLocker reste dans les deux cas.
        Assert.Contains("clé de récupération BitLocker", secureBoot.Advice, StringComparison.Ordinal);

        // L'encadré garde ses étapes et nomme l'endroit du réglage ; celui d'avant une mise à jour du BIOS n'est que pour un vrai PC.
        Assert.StartsWith(isVirtual ? "À faire avant de changer ce réglage de la machine virtuelle." : "À faire avant de changer ce réglage du BIOS.", secureBoot.Callout, StringComparison.Ordinal);
        Assert.Contains("notez votre clé de récupération", secureBoot.Callout, StringComparison.Ordinal);
        Assert.Contains("manage-bde -protectors -disable", secureBoot.Callout, StringComparison.Ordinal);
        Assert.Equal(!isVirtual, secureBoot.Callout!.Contains("BIOS", StringComparison.Ordinal));
        Assert.StartsWith(
            isVirtual ? "À faire avant de changer un réglage de démarrage de Windows ou de cette machine virtuelle." : "À faire avant de mettre à jour le BIOS.",
            Single(findings, "M08.bitlocker").Callout,
            StringComparison.Ordinal);

        // Mode hérité : le même avertissement, là où le mode se règle.
        var legacy = Single(await Detect(Context(pc, registry: Registry(secureBoot: 0), cim: BaseCim(new DateTime(2024, 6, 7), maker, model)), startupMode: 1), "M08.secure-boot");
        Assert.Equal((FindingStatus.Info, "sans objet : PC démarré en mode BIOS hérité (CSM)"), (legacy.Status, legacy.Current));
        Assert.Equal(isVirtual, legacy.Advice!.StartsWith("Ne passez pas cette machine virtuelle en mode UEFI sans préparation", StringComparison.Ordinal));
        Assert.Equal(!isVirtual, legacy.Advice.Contains("dans le BIOS", StringComparison.Ordinal));

        // Un vrai Surface garde l'âge de son BIOS, sa page et la méthode de mise à jour.
        Assert.Equal(!isVirtual, Single(findings, "M08.bios-age").Advice?.Contains(BiosModule.UpdateWarning, StringComparison.Ordinal) == true);
        Assert.Equal(!isVirtual, Single(findings, "M08.board").Advice is not null);
        Assert.Equal(!isVirtual, findings.Any(f => f.Id == "M08.update-method"));
    }

    private static Task<IReadOnlyList<Finding>> Detect(AuditContext context, int? startupMode = 2) =>
        new BiosModule(new FakeFirmware(Encoding.ASCII.GetBytes("Windows UEFI CA 2023")), new FakeStartupMode(startupMode)).DetectAsync(context, CancellationToken.None);

    private static Finding Single(IReadOnlyList<Finding> findings, string id) => findings.Single(f => f.Id == id);

    /// <summary>L'âge du BIOS change tous les mois sans que rien n'ait changé : la marque suit la version et la date.</summary>
    [Fact]
    public async Task A_mark_on_the_bios_age_holds_as_time_goes_by_and_ends_with_another_bios()
    {
        async Task<Finding> AgeAsync(DateTime date, int monthsLater, int offset = 2) => Single(await Detect(Context(MsiDesktop, biosDate: date) with
        {
            Now = new DateTimeOffset(2026, 9, 24, 12, 0, 0, TimeSpan.FromHours(offset)).AddMonths(monthsLater),
            TimeZone = TimeZoneInfo.CreateCustomTimeZone("essai" + offset, TimeSpan.FromHours(offset), "essai", "essai"),
        }), "M08.bios-age");
        var date = new DateTime(2024, 6, 7);
        var marked = await AgeAsync(date, 0);
        var preferences = Maus.Core.Preferences.UserPreferences.Default.Acknowledge(marked, DateTimeOffset.UnixEpoch);
        var later = await AgeAsync(date, 2);

        Assert.NotEqual(marked.Current, later.Current);
        Assert.NotNull(preferences.AcknowledgementFor(later));
        Assert.Null(preferences.AcknowledgementFor(await AgeAsync(new DateTime(2024, 8, 1), 0)));

        // Marque d'une version précédente, posée à l'ouest de Greenwich : elle portait la veille.
        var old = Maus.Core.Preferences.UserPreferences.Default with { Acknowledged = [new("M08.bios-age", "version 1.D0, du 06/06/2024 (2 ans et 3 mois)", DateTimeOffset.UnixEpoch, "fr")] };
        var west = await AgeAsync(date, 0, offset: -3);
        Assert.Contains("07/06/2024", west.Current, StringComparison.Ordinal);
        Assert.NotNull(old.AcknowledgementFor(west));
        Assert.Null(old.AcknowledgementFor(await AgeAsync(date, 0)));
    }

    private static AuditContext Context(
        HardwareProfile hardware,
        DateTime? biosDate = null,
        byte[]? microcode = null,
        byte[]? previousMicrocode = null,
        FakeRegistry? registry = null,
        FakeCim? cim = null,
        FakeEventLogs? events = null,
        bool elevated = true)
    {
        registry ??= Registry();
        if (microcode is not null)
        {
            registry.Set(RegistryHive.LocalMachine, BiosModule.CpuKey, "Update Revision", microcode);
            registry.Set(RegistryHive.LocalMachine, BiosModule.CpuKey, "Previous Update Revision", previousMicrocode ?? microcode);
        }

        events ??= new FakeEventLogs().Add("System", BiosModule.TpmWmiProvider, 1808, new DateTime(2026, 9, 22));
        return TestContext.Create(registry, cim ?? BaseCim(biosDate ?? new DateTime(2024, 6, 7)), hardware: hardware, eventLogs: events, elevated: elevated);
    }

    private static FakeRegistry Registry(int? secureBoot = 1, string? status = "Updated", int? capable = 2, uint? error = null)
    {
        var registry = new FakeRegistry();
        if (secureBoot is not null)
        {
            registry.Set(RegistryHive.LocalMachine, BiosModule.SecureBootStateKey, "UEFISecureBootEnabled", secureBoot.Value);
        }

        if (status is not null)
        {
            registry.Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "UEFICA2023Status", status);
        }

        if (capable is not null)
        {
            registry.Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "WindowsUEFICA2023Capable", capable.Value);
        }

        if (error is not null)
        {
            registry.Set(RegistryHive.LocalMachine, BiosModule.ServicingKey, "UEFICA2023Error", unchecked((int)error.Value));
        }

        return registry;
    }

    private static FakeCim BaseCim(DateTime? biosDate, string boardManufacturer = MsiBoard, string boardProduct = "MPG Z390 GAMING PRO CARBON (MS-7B17)") =>
        new FakeCim()
            .Answer(BiosModule.BiosQuery, new Dictionary<string, object?>
            {
                ["Manufacturer"] = "American Megatrends Inc.",
                ["SMBIOSBIOSVersion"] = "1.D0",
                ["ReleaseDate"] = biosDate,
                ["SerialNumber"] = "SERIAL-123",
            })
            .Answer(BiosModule.BoardQuery, new Dictionary<string, object?>
            {
                ["Manufacturer"] = boardManufacturer,
                ["Product"] = boardProduct,
                ["Version"] = "1.0",
                ["SerialNumber"] = "SERIAL-123",
            });

    private sealed class FakeFirmware : IFirmwareVariableReader
    {
        private readonly byte[]? _value;
        private readonly Exception? _exception;

        public FakeFirmware(byte[]? value)
        {
            _value = value;
        }

        public FakeFirmware(Exception exception)
        {
            _exception = exception;
        }

        public byte[]? Read(string name, string vendorGuid)
        {
            Assert.Equal(FirmwareVariables.DbDefault, name);
            return _exception is null ? _value : throw _exception;
        }
    }
}
