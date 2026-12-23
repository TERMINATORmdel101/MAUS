using Maus.Core.Modules.M17Devices;
using Maus.Core.Platform;

namespace Maus.Core.Tests.Modules.M17Devices;

public class DevicesModuleTests
{
    private static Dictionary<string, object?> Device(string name, string pnpClass, long code, bool present = true) => new()
    {
        ["Name"] = name,
        ["PNPDeviceID"] = $@"PCI\VEN_{name.Length:X4}\{name}",
        ["PNPClass"] = pnpClass,
        ["ConfigManagerErrorCode"] = (uint)code,
        ["Present"] = present,
    };

    private static Task<IReadOnlyList<Finding>> Detect(FakeCim cim, FakeEventLogs? logs = null, bool elevated = true, WindowsInfo? windows = null) =>
        new DevicesModule().DetectAsync(TestContext.Create(cim: cim, eventLogs: logs, elevated: elevated, windows: windows), CancellationToken.None);

    [Fact]
    public async Task No_device_in_error_is_compliant()
    {
        var findings = await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery));

        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M17.devices").Status);
        Assert.DoesNotContain(findings, f => f.IsDeviation);
    }

    [Fact]
    public async Task A_device_without_driver_is_explained()
    {
        var findings = await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery, Device("Lecteur de cartes", "SDHost", 28)));

        Assert.Equal(FindingStatus.Info, findings.Single(f => f.Id == "M17.devices").Status);
        var device = findings.Single(f => f.Id.StartsWith("M17.device.", StringComparison.Ordinal));
        Assert.Contains("code 28", device.Current, StringComparison.Ordinal);
        Assert.Contains("Windows Update", device.Advice, StringComparison.Ordinal);
        Assert.Equal("ms-settings:windowsupdate-optionalupdates", device.SettingsPage);
    }

    /// <summary>
    /// 0.8.7.1 : la fin de l'identifiant de Windows est le numéro de série d'un appareil USB, ou l'adresse d'un appareil Bluetooth ;
    /// l'identifiant du constat, repris dans « Demander de l'aide », le CSV et le JSON, ne la contient plus.
    /// </summary>
    [Theory]
    [InlineData(@"USB\VID_0781&PID_5581\4C530001234567890123", "4c530001234567890123", "M17.device.usb.")]
    [InlineData(@"BTHENUM\DEV_A1B2C3D4E5F6\7&1A2B3C4D&0&BLUETOOTHDEVICE_A1B2C3D4E5F6", "a1b2c3d4e5f6", "M17.device.bthenum.")]
    public async Task A_device_finding_id_never_carries_the_serial_number_or_address(string pnpId, string secret, string prefix)
    {
        var device = Device("Clé USB", "USB", 10);
        device["PNPDeviceID"] = pnpId;

        var findings = await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery, device));

        var id = findings.Single(f => f.Id.StartsWith("M17.device.", StringComparison.Ordinal)).Id;
        Assert.StartsWith(prefix, id, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, id, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(pnpId.Split('\\')[^1], id, StringComparison.OrdinalIgnoreCase);

        // Stable d'un audit à l'autre, et l'identifiant d'avant la 0.8.7.1 (gardé par une marque « voulu ») mène au même.
        Assert.Equal(id, DeviceFindingId.Of(pnpId));
        Assert.Equal(id, DeviceFindingId.Upgrade("M17.device." + FindingSlug.Of(pnpId, 60)));
        Assert.Equal(id, DeviceFindingId.Upgrade(id));
        Assert.Equal("M17.devices", DeviceFindingId.Upgrade("M17.devices"));
        Assert.Equal("M05.fast-startup", DeviceFindingId.Upgrade("M05.fast-startup"));
    }

    [Theory]
    [InlineData(@"PCI\VEN_8086&DEV_A0A3&SUBSYS_00000000&REV_20\3&11583659&0&A8", @"PCI\VEN_8086&DEV_A0A3", "3&11583659")]
    [InlineData(@"USB\VID_0781&PID_5581\4C530001234567890123", @"USB\VID_0781&PID_5581", "4C530001234567890123")]
    [InlineData(@"usb\vid_0781&pid_5581&mi_00\6&1a2b3c4d&0&0000", @"USB\VID_0781&PID_5581", "1a2b3c4d")]
    public async Task The_component_reference_is_given_without_the_rest_of_the_identifier(string pnpId, string reference, string rest)
    {
        var device = Device("Périphérique PCI", string.Empty, 28);
        device["PNPDeviceID"] = pnpId;

        var finding = (await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery, device))).Single(f => f.Id.StartsWith("M17.device.", StringComparison.Ordinal));

        Assert.Contains("« " + reference + " »", finding.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(rest, finding.Explanation, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("code 28 : aucun pilote installé", finding.Current);
    }

    /// <summary>Fabricant USB 0000 : l'appareil n'a pas pu se présenter, ce code ne désigne aucun composant.</summary>
    [Fact]
    public async Task An_unidentified_usb_device_has_no_component_reference()
    {
        var device = Device("Périphérique USB inconnu (échec de demande de descripteur de périphérique)", "USB", 43);
        device["PNPDeviceID"] = @"USB\VID_0000&PID_0002\5&1A2B3C4D&0&3";

        var finding = (await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery, device))).Single(f => f.Id.StartsWith("M17.device.", StringComparison.Ordinal));

        Assert.DoesNotContain("Référence du composant", finding.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("VID_0000", finding.Explanation, StringComparison.Ordinal);
    }

    /// <summary>L'identifiant d'un appareil Bluetooth porte son adresse, parfois dès son deuxième morceau : rien n'en est montré.</summary>
    [Theory]
    [InlineData(@"BTHENUM\DEV_A1B2C3D4E5F6\7&1A2B3C4D&0&BLUETOOTHDEVICE_A1B2C3D4E5F6")]
    [InlineData(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&0001000A_PID&0001\7&1A2B3C4D&0&A1B2C3D4E5F6_C00000000")]
    [InlineData(@"BTHLE\DEV_A1B2C3D4E5F6\7&1A2B3C4D&0&A1B2C3D4E5F6")]
    [InlineData(@"BTHLEDEVICE\{00001812-0000-1000-8000-00805F9B34FB}_DEV_VID&02045E_PID&0B13_REV&0509_A1B2C3D4E5F6\8&1A2B3C4D&0&0029")]
    [InlineData(@"HID\{00001812-0000-1000-8000-00805F9B34FB}_DEV_VID&02045E_PID&0B13_REV&0509_A1B2C3D4E5F6&IG_00\9&1A2B3C4D&0&0000")]
    [InlineData(@"PCI\VEN_8086&DEV_A1B2C3D4E5F6\3&0")]
    public async Task A_bluetooth_address_is_never_shown(string pnpId)
    {
        var device = Device("Manette", "HIDClass", 10);
        device["PNPDeviceID"] = pnpId;

        var finding = (await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery, device))).Single(f => f.Id.StartsWith("M17.device.", StringComparison.Ordinal));

        Assert.Null(DevicesModule.ModelReference(pnpId));
        Assert.DoesNotContain("A1B2C3D4E5F6", string.Join(' ', finding.Id, finding.Title, finding.Current, finding.Explanation, finding.Advice), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Référence du composant", finding.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_devices_with_the_same_fingerprint_keep_two_findings() =>
        Assert.Equal([DeviceFindingId.Of("a"), DeviceFindingId.Of("a") + ".2", DeviceFindingId.Of("b")], DeviceFindingId.ForEach(["a", "a", "b"]));

    [Fact]
    public async Task The_name_of_a_device_is_marked_as_read_on_the_pc()
    {
        var findings = await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery, Device("Lecteur de cartes", "SDHost", 28)));

        Assert.True(findings.Single(f => f.Id.StartsWith("M17.device.", StringComparison.Ordinal)).ExplanationHasPcData);
    }

    [Fact]
    public async Task A_stopped_graphics_card_is_a_problem()
    {
        var findings = await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery, Device("GeForce", "Display", 43)));

        var device = findings.Single(f => f.Id.StartsWith("M17.device.", StringComparison.Ordinal));
        Assert.Equal(FindingStatus.Problem, device.Status);
        Assert.Null(device.SettingsPage);
    }

    [Fact]
    public async Task Unplugged_and_disabled_devices_are_not_failures()
    {
        var cim = new FakeCim().Answer(DevicesModule.ProblemQuery,
            Device("Clé USB", "USB", 45),
            Device("Ancienne souris", "Mouse", 10, present: false),
            Device("Bluetooth", "Bluetooth", 22),
            Device("Carte réseau", "Net", 14));

        var findings = await Detect(cim);

        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M17.devices").Status);
        Assert.Equal(FindingStatus.Info, findings.Single(f => f.Id == "M17.disabled").Status);
        Assert.DoesNotContain(findings, f => f.Id.StartsWith("M17.device.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unreadable_list_is_unknown_never_a_problem()
    {
        var findings = await Detect(new FakeCim().Throw(DevicesModule.ProblemQuery, new DataSourceUnavailableException("absent")));

        Assert.All(findings, f => Assert.Equal(FindingStatus.Unknown, f.Status));
        Assert.Contains(findings, f => f.Id == "M17.devices");
    }

    [Theory]
    [InlineData(28)]
    [InlineData(43)]
    [InlineData(44)]
    [InlineData(52)]
    [InlineData(999)]
    public void Every_code_has_a_meaning_and_an_advice(long code)
    {
        var (meaning, advice, _) = DevicesModule.Explain(code);

        Assert.False(string.IsNullOrWhiteSpace(meaning));
        Assert.False(string.IsNullOrWhiteSpace(advice));
    }

    /// <summary>Le module « BIOS » parle de la mise à jour du BIOS, pas de l'activation d'un appareil : le renvoi suit la mise à jour.</summary>
    [Fact]
    public void Missing_resources_point_to_the_bios_module_for_its_update() =>
        Assert.Contains("mettez le BIOS à jour (Module 8)", DevicesModule.Explain(12).Advice, StringComparison.Ordinal);

    /// <summary>Code 44 : Microsoft conseille de redémarrer.</summary>
    [Fact]
    public async Task A_device_shut_down_by_a_program_asks_for_a_restart()
    {
        var finding = (await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery, Device("Webcam", "Camera", 44)))).Single(f => f.Id.StartsWith("M17.device.", StringComparison.Ordinal));

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.Equal("code 44 : arrêté par une application ou un service", finding.Current);
        Assert.StartsWith("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »).", finding.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_code_keeps_the_general_text()
    {
        var finding = (await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery, Device("Webcam", "Camera", 999)))).Single(f => f.Id.StartsWith("M17.device.", StringComparison.Ordinal));

        Assert.Equal("code 999 : erreur signalée par Windows", finding.Current);
        Assert.Null(finding.FormerCurrent);
    }

    [Fact]
    public async Task Unsigned_drivers_are_reported_as_information_with_the_device_names()
    {
        var cim = new FakeCim()
            .Answer(DevicesModule.ProblemQuery, Device("Lecteur de cartes", "SDHost", 28))
            .Answer(Maus.Core.Workshop.DriverInventoryReader.DriverQuery,
                new Dictionary<string, object?> { ["DeviceName"] = "Manette maison", ["DeviceClass"] = "HIDClass", ["DeviceID"] = @"USB\VID_1234&PID_0001\1", ["IsSigned"] = false },
                new Dictionary<string, object?> { ["DeviceName"] = "Realtek(R) Audio", ["DeviceClass"] = "MEDIA", ["DeviceID"] = @"HDAUDIO\FUNC_01\1", ["IsSigned"] = true });

        var findings = await Detect(cim);

        var unsigned = findings.Single(f => f.Id == "M17.unsigned-drivers");
        Assert.Equal(FindingStatus.Info, unsigned.Status);
        Assert.Equal("1 sur 2 : Manette maison", unsigned.Current);
        Assert.Contains("Voir les pilotes non signés", unsigned.Advice, StringComparison.Ordinal);
        Assert.Equal(["Manette maison", "Realtek(R) Audio"], unsigned.Followed!.Select(d => d.Name));

        // Le résumé des périphériques en erreur ouvre la page des mises à jour facultatives de Windows.
        Assert.Equal("ms-settings:windowsupdate-optionalupdates", findings.Single(f => f.Id == "M17.devices").SettingsPage);
    }

    [Fact]
    public async Task All_signed_drivers_are_compliant_and_an_unreadable_list_adds_nothing()
    {
        var signed = new FakeCim()
            .Answer(DevicesModule.ProblemQuery)
            .Answer(Maus.Core.Workshop.DriverInventoryReader.DriverQuery,
                new Dictionary<string, object?> { ["DeviceName"] = "Realtek(R) Audio", ["DeviceClass"] = "MEDIA", ["DeviceID"] = @"HDAUDIO\FUNC_01\1", ["IsSigned"] = true });

        Assert.Equal(FindingStatus.Ok, (await Detect(signed)).Single(f => f.Id == "M17.unsigned-drivers").Status);
        Assert.DoesNotContain(await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery)), f => f.Id == "M17.unsigned-drivers");
    }

    private const string Evaluation = "{784C4414-79F4-4C32-A6A5-F0FB42A51D0D}";
    private const string Enforcement = "{8F9CB695-5D48-48D6-A329-7202B44607E3}";

    private static DateTime Day(int day, int hour = 8) => new(2026, 9, day, hour, 0, 0, DateTimeKind.Local);

    private static FakeEventLogs PolicyEvent(FakeEventLogs logs, int id, string? policy, string file, DateTime when)
    {
        var data = new Dictionary<string, string> { ["File Name"] = @"\Device\HarddiskVolume3\Windows\System32\drivers\" + file, ["PolicyID"] = "10.0.0.0" };
        if (policy is not null)
        {
            data["PolicyGUID"] = policy;
        }

        return logs.Add(DevicesModule.CodeIntegrityLog, "Microsoft-Windows-CodeIntegrity", id, when, data);
    }

    private static async Task<Finding> DriverPolicy(FakeEventLogs logs, DateTime? boot = null, bool elevated = true)
    {
        var cim = new FakeCim().Answer(DevicesModule.ProblemQuery);
        if (boot is { } started)
        {
            cim.Answer(Maus.Core.Workshop.LastRestart.BootQuery, new Dictionary<string, object?> { ["LastBootUpTime"] = started });
        }

        return (await Detect(cim, logs, elevated)).Single(f => f.Id == "M17.driver-policy");
    }

    /// <summary>L'identifiant de la règle est reconnu quelle que soit son écriture : casse, accolades.</summary>
    [Theory]
    [InlineData(Enforcement)]
    [InlineData("8f9cb695-5d48-48d6-a329-7202b44607e3")]
    public async Task A_blocked_driver_is_named_by_its_file_alone(string policy)
    {
        var logs = PolicyEvent(PolicyEvent(new FakeEventLogs { Oldest = Day(1) }, 3077, policy, "graveur.sys", Day(20)), 3077, policy, "GRAVEUR.SYS", Day(22));

        var finding = await DriverPolicy(logs);

        Assert.Equal((FindingStatus.Warning, Severity.Medium), (finding.Status, finding.Severity));
        Assert.Equal("Windows a bloqué : graveur.sys", finding.Current, ignoreCase: true);
        Assert.Contains("bloqué le 22/09/2026.", finding.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("20/09/2026", finding.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("HarddiskVolume", finding.Explanation, StringComparison.Ordinal);
        Assert.True(finding.ExplanationHasPcData);
        Assert.False(finding.Fixable);
        Assert.Equal("ms-settings:windowsupdate-optionalupdates", finding.SettingsPage);
    }

    [Fact]
    public async Task A_driver_only_observed_is_a_small_point_and_a_blocked_one_comes_first()
    {
        var observed = PolicyEvent(new FakeEventLogs { Oldest = Day(1) }, 3076, Evaluation, "ancien.sys", Day(21));

        var finding = await DriverPolicy(observed);

        Assert.Equal((FindingStatus.Improvable, Severity.Low), (finding.Status, finding.Severity));
        Assert.Equal("Windows pourrait bloquer : ancien.sys", finding.Current);
        Assert.Contains("ancien.sys : encore accepté le 21/09/2026.", finding.Explanation, StringComparison.Ordinal);

        // Observé, puis bloqué : une seule ligne, la date du blocage.
        PolicyEvent(PolicyEvent(observed, 3077, Enforcement, "ancien.sys", Day(20)), 3076, Evaluation, "autre.sys", Day(22));
        var both = await DriverPolicy(observed);
        Assert.Equal(FindingStatus.Warning, both.Status);
        Assert.Equal("Windows a bloqué : ancien.sys ; Windows pourrait bloquer : autre.sys", both.Current);
        Assert.EndsWith("ancien.sys : bloqué le 20/09/2026. autre.sys : encore accepté le 22/09/2026.", both.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Une autre règle de Windows écrit les mêmes numéros, parfois par centaines : elle est écartée sans cacher les bons événements.</summary>
    [Fact]
    public async Task Another_policy_is_ignored_and_does_not_hide_the_right_events()
    {
        var logs = new FakeEventLogs { Oldest = Day(1) };
        for (var i = 0; i < 300; i++)
        {
            PolicyEvent(logs, 3077, "{11111111-2222-3333-4444-555555555555}", $"autre{i}.dll", Day(23).AddMinutes(i));
        }

        PolicyEvent(logs, 3077, null, "sans-regle.sys", Day(23));
        var none = await DriverPolicy(logs, boot: Day(2));
        Assert.Equal((FindingStatus.Info, "aucun refus noté depuis le 02/09/2026"), (none.Status, none.Current));

        PolicyEvent(logs, 3077, Enforcement, "graveur.sys", Day(20));
        Assert.Equal("Windows a bloqué : graveur.sys", (await DriverPolicy(logs)).Current);
    }

    /// <summary>Rien trouvé : une information datée, jamais « conforme ». Sans trace du dernier démarrage, le constat le dit.</summary>
    [Theory]
    [InlineData(10, 12, "aucun refus noté depuis le 12/09/2026", false)]
    [InlineData(23, 12, "vérifié seulement depuis le 23/09/2026", true)]
    [InlineData(23, null, "aucun refus noté depuis le 23/09/2026", false)]
    public async Task Nothing_found_is_a_dated_information(int oldest, int? boot, string current, bool partial)
    {
        var finding = await DriverPolicy(new FakeEventLogs { Oldest = Day(oldest) }, boot is { } day ? Day(day) : null);

        Assert.Equal((FindingStatus.Info, current, null), (finding.Status, finding.Current, finding.Advice));
        Assert.Equal(partial, finding.Explanation.Contains("dernier démarrage", StringComparison.Ordinal));
    }

    /// <summary>Liste pleine d'événements d'une autre règle : rien n'est dit de ce qui précède le dernier événement lu.</summary>
    [Fact]
    public async Task A_full_list_only_speaks_from_the_last_event_read()
    {
        var logs = new FakeEventLogs { Oldest = Day(1) };
        for (var i = 0; i <= DevicesModule.MaxDriverPolicyEvents; i++)
        {
            PolicyEvent(logs, 3077, "{11111111-2222-3333-4444-555555555555}", "autre.dll", Day(20).AddMinutes(i));
        }

        Assert.Equal("aucun refus noté depuis le 20/09/2026", (await DriverPolicy(logs)).Current);
        Assert.Equal("vérifié seulement depuis le 20/09/2026", (await DriverPolicy(logs, boot: Day(2))).Current);
    }

    /// <summary>Un refus d'avant le dernier redémarrage ne compte plus ; un refus noté depuis compte, même après plus de trente jours.</summary>
    [Fact]
    public async Task Only_refusals_since_the_last_restart_count()
    {
        var logs = PolicyEvent(new FakeEventLogs { Oldest = Day(1) }, 3077, Enforcement, "graveur.sys", Day(20));

        var before = await DriverPolicy(logs, boot: Day(19));
        Assert.Equal("Windows a bloqué : graveur.sys", before.Current);
        Assert.EndsWith("Choisissez ensuite « Redémarrer », puis refaites un audit.", before.Advice, StringComparison.Ordinal);
        Assert.Equal((FindingStatus.Info, "aucun refus noté depuis le 21/09/2026"), await StatusAndCurrent(logs, Day(21)));

        // L'heure du PC a pu être corrigée juste après le démarrage : un refus noté quelques minutes « avant » lui compte encore.
        Assert.Equal((FindingStatus.Warning, "Windows a bloqué : graveur.sys"), await StatusAndCurrent(logs, Day(20).AddMinutes(5)));

        var boot = new DateTime(2026, 7, 10, 8, 0, 0, DateTimeKind.Local);
        var longSession = PolicyEvent(new FakeEventLogs { Oldest = boot.AddDays(-5) }, 3077, Enforcement, "graveur.sys", boot.AddMinutes(1));
        Assert.Equal((FindingStatus.Warning, "Windows a bloqué : graveur.sys"), await StatusAndCurrent(longSession, boot));

        static async Task<(FindingStatus Status, string? Current)> StatusAndCurrent(FakeEventLogs events, DateTime start) =>
            await DriverPolicy(events, start) is var finding ? (finding.Status, finding.Current) : default;
    }

    /// <summary>Avant Windows 11 24H2, la règle n'existe pas : MAUS n'en dit rien.</summary>
    [Theory]
    [InlineData("23H2", 22631, false)]
    [InlineData("24H2", 26100, true)]
    public async Task The_policy_is_only_described_where_windows_has_it(string version, int build, bool described)
    {
        var windows = new WindowsInfo("Windows 11 Pro", "Professional", version, build, 1000);
        var logs = new FakeEventLogs { Oldest = Day(1) };

        Assert.Equal(described, (await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery), logs, windows: windows)).Any(f => f.Id == "M17.driver-policy"));
        Assert.Equal(described, (await Detect(new FakeCim().Throw(DevicesModule.ProblemQuery, new DataSourceUnavailableException("absent")), logs, windows: windows)).Any(f => f.Id == "M17.driver-policy"));
    }

    /// <summary>Date du redémarrage inconnue : trente jours de journal, et le conseil dit que la ligne peut rester.</summary>
    [Fact]
    public async Task Without_a_restart_date_the_log_is_read_over_thirty_days_only()
    {
        var recent = PolicyEvent(new FakeEventLogs { Oldest = Day(1) }, 3077, Enforcement, "graveur.sys", Day(20));
        Assert.EndsWith("Cette ligne peut rester jusqu'à 30 jours après la mise à jour.", (await DriverPolicy(recent)).Advice, StringComparison.Ordinal);

        var logs = PolicyEvent(new FakeEventLogs { Oldest = new DateTime(2026, 1, 5) }, 3077, Enforcement, "graveur.sys", new DateTime(2026, 8, 1));

        Assert.Equal("aucun refus noté depuis le 25/08/2026", (await DriverPolicy(logs)).Current);
    }

    /// <summary>Journal vide ou refusé : « indéterminé ». Une liste des appareils illisible n'enlève pas ce constat.</summary>
    [Fact]
    public async Task An_empty_or_refused_log_is_undetermined()
    {
        Assert.Equal(FindingStatus.Unknown, (await DriverPolicy(new FakeEventLogs())).Status);
        Assert.Equal(FindingStatus.Unknown, (await DriverPolicy(new FakeEventLogs().Deny(DevicesModule.CodeIntegrityLog), elevated: false)).Status);

        var unread = await Detect(new FakeCim().Throw(DevicesModule.ProblemQuery, new DataSourceUnavailableException("absent")), new FakeEventLogs { Oldest = Day(1) });
        Assert.Equal(["M17.devices", "M17.driver-policy"], unread.Select(f => f.Id));
    }
}
