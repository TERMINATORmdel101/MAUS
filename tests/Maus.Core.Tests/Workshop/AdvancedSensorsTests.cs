using Maus.Core.Workshop;
using Microsoft.Win32;

namespace Maus.Core.Tests.Workshop;

public class AdvancedSensorsTests
{
    private static HardwareReading Cpu(string name, ReadingKind kind, double value) => new("AMD Ryzen 7 7800X3D", ReadingGroup.Cpu, name, kind, value);

    private sealed class FixedBasic : ISensorSource
    {
        public bool Disposed { get; private set; }

        public SensorSnapshot Sample() => new() { At = DateTimeOffset.Now, CpuPercent = 12 };

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeAdvanced(Func<IReadOnlyList<HardwareReading>> read) : IAdvancedSensors
    {
        public IReadOnlyList<HardwareReading> Read() => read();

        public void Dispose()
        {
        }
    }

    [Fact]
    public void Amd_names_give_temperature_power_and_voltage()
    {
        IReadOnlyList<HardwareReading> readings =
        [
            Cpu("Core #1", ReadingKind.Temperature, 60),
            Cpu("Core (Tctl/Tdie)", ReadingKind.Temperature, 71.5),
            Cpu("Package", ReadingKind.Power, 88),
            Cpu("Core #1 VID", ReadingKind.Voltage, 1.25),
            Cpu("Core (SVI3 TFN)", ReadingKind.Voltage, 1.18),
            new("Nuvoton NCT6799D", ReadingGroup.Motherboard, "CPU Core", ReadingKind.Voltage, 1.3),
        ];

        Assert.Equal(71.5, AdvancedReadings.CpuTemperature(readings));
        Assert.Equal(88, AdvancedReadings.CpuPower(readings));
        Assert.Equal(1.18, AdvancedReadings.CpuVoltage(readings));
    }

    [Fact]
    public void Intel_package_and_highest_vid_are_used_as_fallbacks()
    {
        IReadOnlyList<HardwareReading> readings =
        [
            Cpu("CPU Core #1", ReadingKind.Temperature, 55),
            Cpu("CPU Package", ReadingKind.Temperature, 64),
            Cpu("CPU Core #1 VID", ReadingKind.Voltage, 1.1),
            Cpu("CPU Core #2 VID", ReadingKind.Voltage, 1.2),
        ];

        Assert.Equal(64, AdvancedReadings.CpuTemperature(readings));
        Assert.Equal(1.2, AdvancedReadings.CpuVoltage(readings));
        Assert.Null(AdvancedReadings.CpuPower(readings));
        Assert.Null(AdvancedReadings.CpuTemperature([]));
    }

    [Fact]
    public void Combined_source_adds_driver_readings_and_survives_a_failing_driver()
    {
        using var ok = new CombinedSensorSource(new FixedBasic(), new FakeAdvanced(() => [Cpu("Core (Tctl/Tdie)", ReadingKind.Temperature, 70)]));
        var snapshot = ok.Sample();
        Assert.Equal(70, snapshot.CpuTemperatureC);
        Assert.Equal(12, snapshot.CpuPercent);
        Assert.Single(snapshot.Readings);

        using var broken = new CombinedSensorSource(new FixedBasic(), new FakeAdvanced(() => throw new InvalidOperationException("pilote retiré")));
        var fallback = broken.Sample();
        Assert.Null(fallback.CpuTemperatureC);
        Assert.Equal(12, fallback.CpuPercent);
    }

    [Theory]
    [InlineData(80, null)]
    [InlineData(93, AlarmLevel.Attention)]
    [InlineData(95, AlarmLevel.Attention)]
    [InlineData(101, AlarmLevel.Danger)]
    public void Cpu_at_its_limit_is_attention_beyond_it_danger(double temperature, AlarmLevel? expected)
    {
        var alarms = SensorAlarms.Check(new SensorSnapshot { At = DateTimeOffset.Now, CpuTemperatureC = temperature }, cpuMaxC: 95);

        Assert.Equal(expected, alarms.Select(a => (AlarmLevel?)a.Level).FirstOrDefault());
    }

    [Fact]
    public void PawnIo_state_is_read_from_installed_programs()
    {
        Assert.False(PawnIo.State(new FakeRegistry()).Installed);

        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, PawnIo.UninstallKey, "DisplayVersion", "2.2.0");
        Assert.Equal((true, "2.2.0"), PawnIo.State(registry));
    }

    [Fact]
    public void PawnIo_is_installed_and_removed_by_winget_in_a_visible_window()
    {
        const string winget = @"C:\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_1.24_x64__8wekyb3d8bbwe\winget.exe";

        Assert.Contains($"\"{winget}\" install --id namazso.PawnIO --exact --source winget", PawnIo.InstallConsoleArguments(winget), StringComparison.Ordinal);
        Assert.Contains($"\"{winget}\" uninstall --id namazso.PawnIO --exact --source winget", PawnIo.UninstallConsoleArguments(winget), StringComparison.Ordinal);
        Assert.StartsWith("/s /k \"", PawnIo.InstallConsoleArguments(winget), StringComparison.Ordinal);
    }

    [Fact]
    public void Intel_limit_is_read_from_the_chip()
    {
        IReadOnlyList<HardwareReading> readings =
        [
            Cpu("CPU Core #1", ReadingKind.Temperature, 62),
            Cpu("CPU Core #1 Distance to TjMax", ReadingKind.Temperature, 43),
            Cpu("CPU Package", ReadingKind.Temperature, 64),
        ];

        Assert.Equal(105, AdvancedReadings.CpuTjMax(readings));
        Assert.Equal(64, AdvancedReadings.CpuTemperature(readings));
        Assert.Null(AdvancedReadings.CpuTjMax([Cpu("Core (Tctl/Tdie)", ReadingKind.Temperature, 70)]));
    }

    [Fact]
    public void Unknown_limit_raises_no_invented_alarm_but_the_chip_limit_wins()
    {
        var hot = new SensorSnapshot { At = DateTimeOffset.Now, CpuTemperatureC = 99 };

        Assert.Empty(SensorAlarms.Check(hot));
        Assert.Equal(AlarmLevel.Attention, SensorAlarms.Check(hot with { CpuTjMaxC = 100 }, cpuMaxC: 89).Single().Level);
    }

    [Theory]
    [InlineData("AMD Ryzen 7 9800X3D 8-Core Processor", 95)]
    [InlineData("AMD Ryzen 9 9950X3D 16-Core Processor", 95)]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", 89)]
    [InlineData("AMD Ryzen 9 7950X 16-Core Processor", 95)]
    [InlineData("AMD Ryzen 5 5600X 6-Core Processor", 95)]
    [InlineData("AMD Ryzen 7 5800X3D 8-Core Processor", 90)]
    [InlineData("Intel(R) Core(TM) Ultra 9 285K", 105)]
    [InlineData("AMD Ryzen 9 5900X 12-Core Processor", 90)]
    [InlineData("AMD Ryzen 5 5600 6-Core Processor", 90)]
    [InlineData("AMD Ryzen 7 5700X 8-Core Processor", 90)]
    [InlineData("AMD Ryzen 7 5700X3D 8-Core Processor", 90)]
    [InlineData("AMD Ryzen 7 5800XT 8-Core Processor", 90)]
    [InlineData("AMD Ryzen 5 5600G with Radeon Graphics", 95)]
    [InlineData("AMD Ryzen 5 5600XT 6-Core Processor", 95)]
    [InlineData("AMD Ryzen 7 5700G with Radeon Graphics", 95)]
    [InlineData("AMD Ryzen 7 5700 8-Core Processor", 95)]
    [InlineData("AMD Ryzen 5 4500 6-Core Processor", 95)]
    [InlineData("AMD Ryzen 5 3600 6-Core Processor", 95)]
    [InlineData("AMD Ryzen 9 3900X 12-Core Processor", 95)]
    [InlineData("AMD Ryzen 5 2600 Six-Core Processor", 95)]
    [InlineData("AMD Ryzen 7 2700X Eight-Core Processor", 85)]
    [InlineData("AMD Ryzen 5 7500F 6-Core Processor", 95)]
    [InlineData("AMD Ryzen 5 7600X3D 6-Core Processor", 89)]
    [InlineData("AMD Ryzen 7 8700G w/ Radeon 780M Graphics", 95)]
    [InlineData("AMD Ryzen 5 8400F 6-Core Processor", 95)]
    [InlineData("AMD Ryzen 7 9850X3D 8-Core Processor", 95)]
    [InlineData("AMD Ryzen 9 9950X3D2 16-Core Processor", 95)]
    [InlineData("AMD Ryzen 3 3300X 4-Core Processor", null)]
    [InlineData("AMD Ryzen 7 1700X Eight-Core Processor", null)]
    [InlineData("AMD Ryzen 7 5800H with Radeon Graphics", null)]
    [InlineData("AMD Ryzen 5 5500U with Radeon Graphics", null)]
    [InlineData("AMD Ryzen 7 5700U with Radeon Graphics", null)]
    [InlineData("AMD Ryzen 9 7945HX3D 16-Core Processor", null)]
    [InlineData("AMD Ryzen 9 9955HX 16-Core Processor", null)]
    [InlineData("AMD Ryzen AI 9 HX 370 w/ Radeon 890M", null)]
    [InlineData("13th Gen Intel(R) Core(TM) i9-13900K", null)]
    [InlineData("AMD Ryzen 7 7840HS w/ Radeon 780M Graphics", null)]
    public void Only_verified_models_have_a_catalog_limit(string cpu, int? expected) =>
        Assert.Equal(expected, SafetyLimits.Load().ForCpu(cpu)?.MaxC);

    [Theory]
    [InlineData("AMD Ryzen 9 9900X3D 12-Core Processor", true)]
    [InlineData("AMD Ryzen 7 9800X3D 8-Core Processor", true)]
    [InlineData("AMD Ryzen 9 7950X 16-Core Processor", true)]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", true)]
    [InlineData("AMD Ryzen 7 5800X3D 8-Core Processor", true)]
    [InlineData("AMD Ryzen 7 5800X 8-Core Processor", true)]
    [InlineData("AMD Ryzen 9 5950X 16-Core Processor", true)]
    [InlineData("AMD Ryzen 5 5600X 6-Core Processor", true)]
    [InlineData("Intel(R) Core(TM) Ultra 9 285K", false)]
    public void Ryzen_models_are_known_to_hold_their_limit_with_the_source_that_says_so(string cpu, bool held)
    {
        var limit = SafetyLimits.Load().ForCpu(cpu);

        Assert.NotNull(limit);
        Assert.Equal(held, limit.HeldAtLimit);
        if (held)
        {
            Assert.Contains("en pleine charge", limit.Source, StringComparison.Ordinal);
        }
    }

    /// <summary>Un Ryzen ralentit à sa limite : une limite sans cette règle ne pourrait ni arrêter un test ni prévenir.</summary>
    [Fact]
    public void Every_Ryzen_limit_of_the_catalog_carries_the_held_at_limit_rule() =>
        Assert.All(SafetyLimits.Load().CpuMaxTemperature.Where(l => l.Pattern.Contains("Ryzen", StringComparison.Ordinal)), l => Assert.True(l.HeldAtLimit, l.Pattern));

    /// <summary>
    /// « Conçu par AMD pour monter jusqu'à sa limite » : les Ryzen 7000 sans 3D V-Cache (guide des testeurs d'AMD) et les Ryzen 5000
    /// nommés par Robert Hallock, d'AMD. Aucune source ne le dit des X3D ni des Ryzen 9000 : MAUS ne l'affirme pas pour eux.
    /// </summary>
    [Theory]
    [InlineData("AMD Ryzen 5 5600X 6-Core Processor", true)]
    [InlineData("AMD Ryzen 7 5800X 8-Core Processor", true)]
    [InlineData("AMD Ryzen 9 5900X 12-Core Processor", true)]
    [InlineData("AMD Ryzen 9 5950X 16-Core Processor", true)]
    [InlineData("AMD Ryzen 7 5800X3D 8-Core Processor", false)]
    [InlineData("AMD Ryzen 9 7950X 16-Core Processor", true)]
    [InlineData("AMD Ryzen 5 7600X 6-Core Processor", true)]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", false)]
    [InlineData("AMD Ryzen 9 9900X3D 12-Core Processor", false)]
    [InlineData("AMD Ryzen 9 9950X 16-Core Processor", false)]
    public void Only_models_named_by_AMD_are_said_designed_to_reach_their_limit(string cpu, bool byDesign)
    {
        var limit = SafetyLimits.Load().ForCpu(cpu);

        Assert.NotNull(limit);
        Assert.True(limit.HeldAtLimit);
        Assert.Equal(byDesign, limit.HeldByDesign);
        if (byDesign)
        {
            Assert.Matches("guide des testeurs d'AMD|Robert Hallock, AMD", limit.Source);
        }
        else
        {
            Assert.Contains("Aucune", limit.Source, StringComparison.Ordinal);
        }
    }

    /// <summary>Deux motifs qui prennent le même processeur : le premier gagnerait sans que personne ne le voie.</summary>
    [Fact]
    public void A_processor_matches_a_single_limit_of_the_catalog()
    {
        string[] ryzen =
        [
            "3 2200G", "7 2700X", "5 3600", "5 3600XT", "9 3950X", "3 4100", "5 4600G", "5 5500", "5 5500GT", "5 5500X3D", "5 5600", "5 5600X", "5 5600X3D", "7 5700X",
            "7 5700X3D", "7 5800X", "7 5800X3D", "7 5800XT", "9 5900X", "9 5900XT", "9 5950X", "5 7500F", "5 7600", "5 7600X3D", "7 7700X3D", "7 7800X3D", "9 7950X", "5 8600G",
            "5 9500F", "5 9600X", "7 9700F", "7 9800X3D", "7 9850X3D", "9 9950X", "9 9950X3D", "9 9950X3D2", "AI 7 450G",
        ];
        Assert.All(ryzen, model => Assert.Single(SafetyLimits.Load().CpuMaxTemperature,
            l => System.Text.RegularExpressions.Regex.IsMatch($"AMD Ryzen {model} 8-Core Processor", l.Pattern)));
    }
}
