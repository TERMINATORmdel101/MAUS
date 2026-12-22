using Maus.Core.Hardware;

namespace Maus.Core.Tests.Hardware;

public sealed class IntegratedGpuTests
{
    [Theory]
    [InlineData(HardwareVendor.Intel, "Intel(R) Arc(TM) A770 Graphics", false)]
    [InlineData(HardwareVendor.Intel, "Intel(R) Arc(TM) Pro A60", false)]
    [InlineData(HardwareVendor.Intel, "Intel(R) Arc(TM) B580 Graphics", false)]
    [InlineData(HardwareVendor.Intel, "Intel(R) UHD Graphics 630", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX 7800 XT", false)]
    [InlineData(HardwareVendor.Amd, "Radeon Pro WX 7100", false)]
    [InlineData(HardwareVendor.Amd, "Radeon RX Vega 56", false)]
    [InlineData(HardwareVendor.Amd, "Radeon RX Vega 64", false)]
    [InlineData(HardwareVendor.Amd, "Radeon RX Vega", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX Vega", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon HD 7900 Series", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon R9 200 / HD 7900 Series", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon HD 7970M", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon HD 7800 Series", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon HD 7700 Series", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon HD 7700M Series", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon HD 8600 / 8700M", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon HD 8970M", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon R7 M265 Series", false)]
    [InlineData(HardwareVendor.Amd, "AMD FirePro W5100", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon Vega Frontier Edition", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX Vega M GH Graphics", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX Vega M GL Graphics", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon VII", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon HD 8670D", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon HD 8650G", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon HD 8400 / R3 Series", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon R7 Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon Vega 3 / 10 Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon(TM) VII", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon Pro VII", false)]
    [InlineData(HardwareVendor.Amd, "Radeon RX Vega 11 Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon(TM) RX Vega 11 Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX Vega 8 Graphics WS", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon(TM) Vega 8 Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon HD 8330", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon HD 7660D", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon(TM) Graphics", true)]
    public void A_dedicated_card_is_not_taken_for_an_integrated_one(HardwareVendor vendor, string name, bool integrated) =>
        Assert.Equal(integrated, GpuClassifier.IsLikelyIntegrated(vendor, name));
}
