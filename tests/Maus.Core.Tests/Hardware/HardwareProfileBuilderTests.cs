using Maus.Core.Hardware;
using Maus.Core.Platform;
using Microsoft.Win32;

namespace Maus.Core.Tests.Hardware;

public class HardwareProfileBuilderTests
{
    private const string Enrollments = @"SOFTWARE\Microsoft\Enrollments";

    [Fact]
    public void Built_in_windows_enrollments_do_not_make_the_pc_managed()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, $@"{Enrollments}\E17005D5-A50E-4E57-BE94-1D4FA69C6F93", "ProviderID", "Local Authority")
            .Set(RegistryHive.LocalMachine, $@"{Enrollments}\8345CBE6-CEFC-462A-8219-78F3FC0377C1", "ProviderID", "Deploy Authority")
            .Set(RegistryHive.LocalMachine, $@"{Enrollments}\C429BE2D-071B-4E13-B616-4141C334ECDF", "ProviderID", "Cloud Authority");

        Assert.False(HardwareProfileBuilder.HasOrganizationEnrollment(registry));
        Assert.False(HardwareProfileBuilder.Build(new FakeCim(), registry).IsManaged);
    }

    [Fact]
    public void Real_mdm_enrollment_is_recognised()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, $@"{Enrollments}\E17005D5-A50E-4E57-BE94-1D4FA69C6F93", "ProviderID", "Local Authority")
            .Set(RegistryHive.LocalMachine, $@"{Enrollments}\0A1B2C3D-0000-0000-0000-000000000000", "ProviderID", "MS DM Server");

        Assert.True(HardwareProfileBuilder.HasOrganizationEnrollment(registry));
        Assert.True(HardwareProfileBuilder.Build(new FakeCim(), registry).IsManaged);
    }

    [Fact]
    public void Unreadable_enrollments_make_the_management_unknown_not_absent()
    {
        var registry = new FakeRegistry().Deny(RegistryHive.LocalMachine, Enrollments);

        Assert.Null(HardwareProfileBuilder.HasOrganizationEnrollment(registry));

        var profile = HardwareProfileBuilder.Build(NotInDomain(), registry);
        Assert.False(profile.IsManaged);
        Assert.True(profile.ManagementUnknown);
    }

    [Fact]
    public void Unreadable_wmi_makes_the_management_unknown_not_absent()
    {
        var profile = HardwareProfileBuilder.Build(new FakeCim(), new FakeRegistry());

        Assert.False(profile.IsManaged);
        Assert.True(profile.ManagementUnknown);
    }

    [Fact]
    public void One_unreadable_enrollment_is_unknown_but_a_real_one_is_still_a_proof()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, $@"{Enrollments}\A", "ProviderID", "Local Authority")
            .Deny(RegistryHive.LocalMachine, $@"{Enrollments}\A");
        Assert.Null(HardwareProfileBuilder.HasOrganizationEnrollment(registry));

        registry.Set(RegistryHive.LocalMachine, $@"{Enrollments}\B", "ProviderID", "MS DM Server");
        var profile = HardwareProfileBuilder.Build(NotInDomain(), registry);
        Assert.True(profile.IsManaged);
        Assert.False(profile.ManagementUnknown);
    }

    [Fact]
    public void A_normal_pc_read_correctly_is_neither_managed_nor_unknown()
    {
        var withBuiltIn = new FakeRegistry().Set(RegistryHive.LocalMachine, $@"{Enrollments}\E17005D5-A50E-4E57-BE94-1D4FA69C6F93", "ProviderID", "Local Authority");

        foreach (var registry in new[] { withBuiltIn, new FakeRegistry() })
        {
            var profile = HardwareProfileBuilder.Build(NotInDomain(), registry);
            Assert.False(profile.IsManaged);
            Assert.False(profile.ManagementUnknown);
        }
    }

    private static FakeCim NotInDomain() => new FakeCim().Answer(
        HardwareProfileBuilder.ComputerSystemQuery,
        new Dictionary<string, object?> { ["PartOfDomain"] = false, ["PCSystemTypeEx"] = 1L });

    [Fact]
    public void Domain_member_is_managed()
    {
        var cim = new FakeCim().Answer(
            HardwareProfileBuilder.ComputerSystemQuery,
            new Dictionary<string, object?> { ["PartOfDomain"] = true, ["PCSystemTypeEx"] = 1L });

        Assert.True(HardwareProfileBuilder.Build(cim, new FakeRegistry()).IsManaged);
    }

    /// <summary>Ce que Windows répond sur un portable, avec les types qu'il donne : une faute dans un nom de colonne en ferait un PC de bureau.</summary>
    [Fact]
    public void A_laptop_is_recognised_from_what_windows_answers()
    {
        var cim = Pc(chassis: [10], systemType: 2, battery: true);

        var profile = HardwareProfileBuilder.Build(cim, new FakeRegistry());

        Assert.Empty(cim.Unanswered);
        Assert.Equal((FormFactor.Laptop, true), (profile.FormFactor, profile.HasBattery));
        Assert.Equal(("LENOVO", "82JQ", "LENOVO", "LNVNB161216"), (profile.Manufacturer, profile.Model, profile.BoardManufacturer, profile.BoardProduct));
        Assert.Equal(new CpuInfo("AMD Ryzen 7 5800H with Radeon Graphics", HardwareVendor.Amd, 8, 16), profile.Cpu);
        Assert.Equal("NVIDIA GeForce RTX 3060 Laptop GPU", Assert.Single(profile.Gpus).Name);
        Assert.False(profile.ManagementUnknown);
    }

    /// <summary>Deux indices sur trois suffisent ; un seul, comme l'onduleur USB d'un PC fixe que Windows prend pour une batterie, ne suffit pas.</summary>
    [Theory]
    [InlineData(10, 1, true, FormFactor.Laptop)]
    [InlineData(3, 2, true, FormFactor.Laptop)]
    [InlineData(31, 2, false, FormFactor.Laptop)]
    [InlineData(3, 1, true, FormFactor.Desktop)]
    [InlineData(3, 1, false, FormFactor.Desktop)]
    public void Two_clues_out_of_three_make_a_laptop(int chassis, int systemType, bool battery, FormFactor expected) =>
        Assert.Equal(expected, HardwareProfileBuilder.Build(Pc([(ushort)chassis], (ushort)systemType, battery), new FakeRegistry()).FormFactor);

    [Fact]
    public void Nothing_readable_gives_an_unknown_pc_not_a_desktop()
    {
        var cim = new FakeCim();
        HardwareProfileBuilder.Build(cim, new FakeRegistry());
        foreach (var question in cim.Received.ToList())
        {
            cim.Throw(question, new MausAccessDeniedException("essai"));
        }

        var profile = HardwareProfileBuilder.Build(cim, new FakeRegistry());

        Assert.Equal((FormFactor.Unknown, false, true), (profile.FormFactor, profile.HasBattery, profile.ManagementUnknown));
        Assert.Equal(CpuInfo.Unknown, profile.Cpu);
        Assert.Empty(profile.Gpus);
    }

    // Les questions en toutes lettres, pas les constantes du code : une faute dans un nom de colonne y resterait sans réponse.
    private static FakeCim Pc(ushort[] chassis, ushort systemType, bool battery) => new FakeCim()
        .Answer("SELECT Manufacturer, Model, PCSystemTypeEx, PartOfDomain FROM Win32_ComputerSystem",
            new Dictionary<string, object?> { ["Manufacturer"] = "LENOVO ", ["Model"] = "82JQ", ["PCSystemTypeEx"] = systemType, ["PartOfDomain"] = false })
        .Answer("SELECT ChassisTypes FROM Win32_SystemEnclosure", new Dictionary<string, object?> { ["ChassisTypes"] = chassis })
        .Answer("SELECT Manufacturer, Product FROM Win32_BaseBoard", new Dictionary<string, object?> { ["Manufacturer"] = "LENOVO", ["Product"] = "LNVNB161216" })
        .Answer("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor",
            new Dictionary<string, object?> { ["Name"] = "AMD Ryzen 7 5800H with Radeon Graphics ", ["Manufacturer"] = "AuthenticAMD", ["NumberOfCores"] = 8U, ["NumberOfLogicalProcessors"] = 16U })
        .Answer("SELECT Name, PNPDeviceID, DriverVersion, DriverDate, InfFilename FROM Win32_VideoController",
            new Dictionary<string, object?> { ["Name"] = "NVIDIA GeForce RTX 3060 Laptop GPU", ["PNPDeviceID"] = @"PCI\VEN_10DE&DEV_2520&SUBSYS_00000000&REV_A1\0" })
        .Answer("SELECT DeviceID FROM Win32_Battery", battery ? [new Dictionary<string, object?> { ["DeviceID"] = "essai" }] : []);
}
