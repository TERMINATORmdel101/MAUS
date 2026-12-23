using Maus.Core.Hardware;
using Maus.Core.Modules.M16Workshop;
using Maus.Core.Platform;
using Maus.Core.Tests.Workshop;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Modules.M16Workshop;

public class WorkshopModuleTests
{
    private static Dictionary<string, object?> Dimm(uint millivolts, uint type = 34) => new()
    {
        ["DeviceLocator"] = "DIMM_A2", ["Capacity"] = 17179869184L, ["SMBIOSMemoryType"] = type, ["ConfiguredVoltage"] = millivolts,
    };

    private static Task<IReadOnlyList<Finding>> Run(FakeCim cim, HardwareProfile? hardware = null, params NvidiaGpuState[] nvidia) =>
        new WorkshopModule(new FakeCpuId(), new FakeNvml(nvidia)).DetectAsync(TestContext.Create(cim: cim, hardware: hardware), CancellationToken.None);

    [Theory]
    [InlineData(1350u, FindingStatus.Info)]
    [InlineData(1450u, FindingStatus.Warning)]
    [InlineData(1550u, FindingStatus.Warning)]
    public async Task Ddr5_voltage_is_classified_against_the_published_limit_only(uint millivolts, FindingStatus expected)
    {
        var findings = await Run(new FakeCim().Answer(HardwareInventoryReader.MemoryQuery, Dimm(millivolts)));

        var voltage = findings.Single(f => f.Id == "M16.memory-voltage");
        Assert.Equal(expected, voltage.Status);
        Assert.Contains("DDR5", voltage.Current, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1450u, FindingStatus.Info)]
    [InlineData(1480u, FindingStatus.Warning)]
    [InlineData(1550u, FindingStatus.Problem)]
    public async Task Ddr4_voltage_follows_the_jedec_absolute_maximum(uint millivolts, FindingStatus expected)
    {
        var findings = await Run(new FakeCim().Answer(HardwareInventoryReader.MemoryQuery, Dimm(millivolts, type: 26)));

        Assert.Equal(expected, findings.Single(f => f.Id == "M16.memory-voltage").Status);
    }

    [Fact]
    public async Task Ddr4_at_xmp_voltage_is_only_an_information()
    {
        var findings = await Run(new FakeCim().Answer(HardwareInventoryReader.MemoryQuery, Dimm(1350, type: 26)));

        var voltage = findings.Single(f => f.Id == "M16.memory-voltage");
        Assert.Equal(FindingStatus.Info, voltage.Status);
        Assert.Contains("DDR4", voltage.Current, StringComparison.Ordinal);
        Assert.Contains("déclarée par le BIOS", voltage.Explanation, StringComparison.Ordinal);
        Assert.Contains("ne la mesure pas", voltage.Explanation, StringComparison.Ordinal);
        Assert.Null(voltage.Advice);
    }

    /// <summary>Un kit vendu au-dessus du repère a déjà son profil d'origine : le premier geste est de comparer avec sa fiche.</summary>
    [Theory]
    [InlineData(1450u, 34u, "Comparez cette tension")]
    [InlineData(1480u, 26u, "Comparez cette tension")]
    [InlineData(1550u, 26u, "Revenez au profil XMP/EXPO d'origine")]
    public async Task A_high_voltage_is_compared_with_the_kit_first_and_a_dangerous_one_goes_back(uint millivolts, uint type, string advice)
    {
        var findings = await Run(new FakeCim().Answer(HardwareInventoryReader.MemoryQuery, Dimm(millivolts, type)));

        var voltage = findings.Single(f => f.Id == "M16.memory-voltage");
        Assert.StartsWith(advice, voltage.Advice, StringComparison.Ordinal);
        Assert.EndsWith("lancez le test de la RAM de l'atelier pour vérifier la stabilité.", voltage.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hot_idle_nvidia_card_and_raised_power_limit_are_reported()
    {
        var hardware = new HardwareProfile
        {
            FormFactor = FormFactor.Desktop,
            Gpus = [new GpuInfo("NVIDIA GeForce RTX 4070", HardwareVendor.Nvidia, null, null, @"PCI\VEN_10DE&DEV_2786", false)],
        };
        var state = new NvidiaGpuState
        {
            Name = "NVIDIA GeForce RTX 4070",
            TemperatureC = 82,
            SlowdownTemperatureC = 90,
            ShutdownTemperatureC = 95,
            UtilizationPercent = 3,
            PowerLimitWatts = 240,
            DefaultPowerLimitWatts = 200,
            MaxPowerLimitWatts = 240,
        };

        var findings = await Run(new FakeCim(), hardware, state);

        var temperature = findings.Single(f => f.Id == "M16.gpu-temperature.0");
        Assert.Equal(FindingStatus.Warning, temperature.Status);
        Assert.Contains("90", temperature.Expected, StringComparison.Ordinal);
        var power = findings.Single(f => f.Id == "M16.gpu-power.0");
        Assert.Contains("20", power.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Sans seuil, ou près du seuil sans connaître l'utilisation, rien n'est comparé : jamais « conforme ».</summary>
    [Theory]
    [InlineData(95, null, 3, FindingStatus.Info)]
    [InlineData(45, 90, null, FindingStatus.Ok)]
    [InlineData(82, 90, null, FindingStatus.Info)]
    [InlineData(82, 90, 60, FindingStatus.Ok)]
    public async Task A_temperature_that_cannot_be_compared_is_shown_without_a_verdict(int temperature, int? slowdown, int? utilization, FindingStatus expected)
    {
        var hardware = new HardwareProfile { Gpus = [new GpuInfo("NVIDIA GeForce RTX 4070", HardwareVendor.Nvidia, "1", null, "PCI\\X", IsIntegrated: false)] };
        var state = new NvidiaGpuState { Name = "NVIDIA GeForce RTX 4070", TemperatureC = temperature, SlowdownTemperatureC = slowdown, UtilizationPercent = utilization };

        var finding = (await Run(new FakeCim(), hardware, state)).Single(f => f.Id == "M16.gpu-temperature.0");

        Assert.Equal(expected, finding.Status);
        Assert.Equal(slowdown is null, finding.Explanation == "La carte ne donne pas son seuil de ralentissement : MAUS montre la température sans la juger.");
        Assert.Equal(expected == FindingStatus.Info && slowdown is not null, finding.Explanation.EndsWith("MAUS ne sait pas si elle est au repos.", StringComparison.Ordinal));
        Assert.Null(finding.Advice);
    }

    [Fact]
    public async Task Worn_battery_is_reported_without_an_unsourced_threshold_and_disabled_virtualization_too()
    {
        var cim = new FakeCim()
            .Answer(HardwareInventoryReader.BatteryStaticQuery, CimScopes.Wmi, new Dictionary<string, object?> { ["InstanceName"] = "B0", ["DesignedCapacity"] = 50000u })
            .Answer(HardwareInventoryReader.BatteryFullQuery, CimScopes.Wmi, new Dictionary<string, object?> { ["InstanceName"] = "B0", ["FullChargedCapacity"] = 35000u })
            .Answer(HardwareInventoryReader.BatteryCycleQuery, CimScopes.Wmi, new Dictionary<string, object?> { ["InstanceName"] = "B0", ["CycleCount"] = 412u })
            .Answer(WorkshopModule.VirtualizationQuery, new Dictionary<string, object?> { ["VirtualizationFirmwareEnabled"] = false })
            .Answer(WorkshopModule.HypervisorQuery, new Dictionary<string, object?> { ["HypervisorPresent"] = false });

        var findings = await Run(cim);

        // Aucun seuil d'usure général n'est publié pour les PC : la valeur est donnée, sans orange ni rouge (principe 7).
        var battery = findings.Single(f => f.Id == "M16.battery.0");
        Assert.Equal(FindingStatus.Info, battery.Status);
        Assert.StartsWith("70 % de la capacité d'origine (35000 / 50000 mWh), 412 cycles de charge", battery.Current, StringComparison.Ordinal);
        Assert.Null(battery.Expected);
        var virtualization = findings.Single(f => f.Id == "M16.virtualization");
        Assert.Equal("désactivée dans le BIOS", virtualization.Current);
        Assert.EndsWith("« SVM Mode » (jamais modifié par MAUS).", virtualization.Advice, StringComparison.Ordinal);
        Assert.Equal("13th Gen Intel(R) Core(TM) i7-13700K", findings.Single(f => f.Id == "M16.cpu").Title);
        Assert.Contains("100 °C", findings.Single(f => f.Id == "M16.cpu").Expected, StringComparison.Ordinal);
    }

    /// <summary>Un portable dont la batterie est annoncée sans sa capacité le dit ; un PC fixe (onduleur) ou sans batterie n'a rien à dire.</summary>
    [Theory]
    [InlineData(FormFactor.Laptop, true, "vide", "Windows annonce une batterie, mais sa capacité n'a pas pu être lue.")]
    [InlineData(FormFactor.Laptop, true, "absente", "Windows annonce une batterie, mais sa capacité n'a pas pu être lue.")]
    [InlineData(FormFactor.Laptop, true, "refus", "Lecture impossible sans droits administrateur. Relancez MAUS en tant qu'administrateur.")]
    [InlineData(FormFactor.Laptop, true, "zéro", "Capacités de la batterie illisibles.")]
    [InlineData(FormFactor.Laptop, false, "vide", null)]
    [InlineData(FormFactor.Desktop, true, "vide", null)]
    public async Task A_laptop_battery_that_is_not_described_is_undetermined(FormFactor form, bool battery, string answer, string? expected)
    {
        var cim = answer switch
        {
            "absente" => new FakeCim().Throw(HardwareInventoryReader.BatteryStaticQuery, new DataSourceUnavailableException("sans réponse"), CimScopes.Wmi),
            "refus" => new FakeCim().Throw(HardwareInventoryReader.BatteryStaticQuery, new MausAccessDeniedException("refusé"), CimScopes.Wmi),
            "zéro" => new FakeCim()
                .Answer(HardwareInventoryReader.BatteryStaticQuery, CimScopes.Wmi, new Dictionary<string, object?> { ["InstanceName"] = "B0", ["DesignedCapacity"] = 50000u })
                .Answer(HardwareInventoryReader.BatteryFullQuery, CimScopes.Wmi, new Dictionary<string, object?> { ["InstanceName"] = "B0", ["FullChargedCapacity"] = 0u }),
            _ => new FakeCim(),
        };

        var finding = (await Run(cim, new HardwareProfile { FormFactor = form, HasBattery = battery })).SingleOrDefault(f => f.Id == "M16.battery.0");

        Assert.Equal(expected, finding?.Explanation);
        Assert.Equal(expected is null ? null : FindingStatus.Unknown, finding?.Status);
    }

    /// <summary>Un portable dont Windows ne dit pas s'il a une batterie est « indéterminé » ; s'il répond « aucune » (batterie retirée), rien n'est dit.</summary>
    [Theory]
    [InlineData(FormFactor.Laptop, "absente", "Windows n'a pas répondu : MAUS ne sait pas si ce PC a une batterie.")]
    [InlineData(FormFactor.Laptop, "refus", "Lecture impossible sans droits administrateur. Relancez MAUS en tant qu'administrateur.")]
    [InlineData(FormFactor.Laptop, "présente", "Windows annonce une batterie, mais sa capacité n'a pas pu être lue.")]
    [InlineData(FormFactor.Laptop, "aucune", null)]
    [InlineData(FormFactor.Desktop, "absente", null)]
    public async Task A_laptop_whose_battery_question_gets_no_answer_is_undetermined(FormFactor form, string answer, string? expected)
    {
        var cim = answer switch
        {
            "absente" => new FakeCim().Throw(HardwareProfileBuilder.BatteryQuery, new DataSourceUnavailableException("sans réponse")),
            "refus" => new FakeCim().Throw(HardwareProfileBuilder.BatteryQuery, new MausAccessDeniedException("refusé")),
            "présente" => new FakeCim().Answer(HardwareProfileBuilder.BatteryQuery, new Dictionary<string, object?> { ["DeviceID"] = "B0" }),
            _ => new FakeCim().Answer(HardwareProfileBuilder.BatteryQuery),
        };

        var finding = (await Run(cim, new HardwareProfile { FormFactor = form })).SingleOrDefault(f => f.Id == "M16.battery.0");

        Assert.Equal(expected, finding?.Explanation);
        Assert.Equal(expected is null ? null : FindingStatus.Unknown, finding?.Status);
    }

    [Fact]
    public async Task Hypervisor_means_virtualization_is_on()
    {
        var cim = new FakeCim()
            .Answer(WorkshopModule.VirtualizationQuery, new Dictionary<string, object?> { ["VirtualizationFirmwareEnabled"] = false })
            .Answer(WorkshopModule.HypervisorQuery, new Dictionary<string, object?> { ["HypervisorPresent"] = true });

        var findings = await Run(cim);

        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M16.virtualization").Status);
    }
}
