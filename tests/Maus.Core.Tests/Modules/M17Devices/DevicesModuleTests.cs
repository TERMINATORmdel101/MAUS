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

    private static Task<IReadOnlyList<Finding>> Detect(FakeCim cim) =>
        new DevicesModule().DetectAsync(TestContext.Create(cim: cim), CancellationToken.None);

    [Fact]
    public async Task No_device_in_error_is_compliant()
    {
        var findings = await Detect(new FakeCim().Answer(DevicesModule.ProblemQuery));

        var summary = Assert.Single(findings);
        Assert.Equal(FindingStatus.Ok, summary.Status);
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

        Assert.Equal(FindingStatus.Unknown, Assert.Single(findings).Status);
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
        Assert.StartsWith("Redémarrez le PC.", finding.Advice, StringComparison.Ordinal);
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
}
