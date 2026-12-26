using Maus.Core.Hardware;
using Maus.Core.Modules.M09Gpu;

namespace Maus.Core.Tests.Modules.M09Gpu;

public class GpuParsersTests
{
    [Theory]
    [InlineData("32.0.16.1714", "617.14")]
    [InlineData("31.0.15.3598", "535.98")]
    [InlineData("32.0.15.8157", "581.57")]
    [InlineData("30.0.14.7141", "471.41")]
    [InlineData("32.0.16.0905", "609.05")]
    [InlineData("32.0.16.905", "609.05")]
    public void Nvidia_marketing_version_uses_the_last_five_digits(string windows, string expected) =>
        Assert.Equal(expected, GpuParsers.NvidiaMarketingVersion(windows));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("32.0.16")]
    [InlineData("a.b.c.d")]
    [InlineData("32.0.x.1714")]
    public void Nvidia_marketing_version_rejects_malformed_input(string? windows) =>
        Assert.Null(GpuParsers.NvidiaMarketingVersion(windows));

    [Theory]
    [InlineData("617.14", 617, 14)]
    [InlineData("Adrenalin 26.9.1", 26, 9)]
    [InlineData("32.0.101.9033", 32, 0)]
    public void Parse_version_finds_the_numeric_part(string text, int major, int minor)
    {
        var version = GpuParsers.ParseVersion(text);

        Assert.NotNull(version);
        Assert.Equal(major, version.Major);
        Assert.Equal(minor, version.Minor);
    }

    [Fact]
    public void Parse_version_returns_null_without_digits() => Assert.Null(GpuParsers.ParseVersion("N/A"));

    [Fact]
    public void Nvidia_smi_query_is_parsed_per_card()
    {
        var gpus = GpuParsers.ParseNvidiaSmiQuery("00000000:01:00.0, 617.14, NVIDIA GeForce RTX 2080 Ti\r\n00000000:0A:00.0, 617.14, NVIDIA GeForce RTX 4070\r\n\r\nNVIDIA-SMI has failed");

        Assert.Equal(2, gpus.Count);
        Assert.Equal(1, gpus[0].BusNumber);
        Assert.Equal("617.14", gpus[0].DriverVersion);
        Assert.Equal(10, gpus[1].BusNumber);
    }

    [Fact]
    public void Nvidia_bar1_total_is_read_for_each_card_and_ignores_framebuffer_total()
    {
        const string output = """
            ==============NVSMI LOG==============

            Timestamp                                              : Fri Sep 25 13:23:23 2026
            Driver Version                                         : 617.14
            Attached GPUs                                          : 2
            GPU 00000000:01:00.0
                FB Memory Usage
                    Total                                          : 11264 MiB
                    Reserved                                       : 237 MiB
                    Used                                           : 1849 MiB
                    Free                                           : 9179 MiB
                BAR1 Memory Usage
                    Total                                          : 256 MiB
                    Used                                           : 2 MiB
                    Free                                           : 254 MiB
                Conf Compute Protected Memory Usage
                    Total                                          : N/A
            GPU 00000000:02:00.0
                FB Memory Usage
                    Total                                          : 12282 MiB
                BAR1 Memory Usage
                    Total                                          : 16 GiB
            """;

        var bars = GpuParsers.ParseNvidiaBar1(output);

        Assert.Equal(2, bars.Count);
        Assert.Equal(new NvidiaBar1(1, 256), bars[0]);
        Assert.Equal(new NvidiaBar1(2, 16384), bars[1]);
    }

    [Fact]
    public void Nvidia_bar1_output_without_bar_section_is_empty() =>
        Assert.Empty(GpuParsers.ParseNvidiaBar1("NVIDIA-SMI has failed because it couldn't communicate with the NVIDIA driver."));

    [Theory]
    [InlineData("00000000:01:00.0", 1)]
    [InlineData("0000:2B:00.0", 0x2B)]
    [InlineData("01:00.0", 1)]
    public void Bus_number_is_read_in_hexadecimal(string busId, int expected) =>
        Assert.Equal(expected, GpuParsers.ParseBusNumber(busId));

    [Theory]
    [InlineData(null)]
    [InlineData("garbage")]
    public void Bus_number_is_null_when_malformed(string? busId) => Assert.Null(GpuParsers.ParseBusNumber(busId));

    [Theory]
    [InlineData(1L, "Gen1 (2,5 GT/s)")]
    [InlineData(3L, "Gen3 (8 GT/s)")]
    [InlineData(4L, "Gen4 (16 GT/s)")]
    [InlineData(9L, "code de vitesse 9")]
    [InlineData(null, "vitesse inconnue")]
    public void Pcie_generation_is_named(long? speed, string expected) => Assert.Equal(expected, GpuParsers.PcieGeneration(speed));

    [Fact]
    public void Nvidia_pcie_widths_are_read_per_card_and_unknown_values_are_null()
    {
        var links = GpuParsers.ParseNvidiaPcie("00000000:01:00.0, 8, 8\r\n00000000:02:00.0, [N/A], 16\r\ngarbage\r\n");

        Assert.Equal(2, links.Count);
        Assert.Equal(new NvidiaPcieLink(1, 8, 8), links[0]);
        Assert.Equal(new NvidiaPcieLink(2, null, 16), links[1]);
    }

    [Fact]
    public void Wql_literals_are_escaped() =>
        Assert.Equal(@"PCI\\VEN_10DE&DEV_1E04\\4&F71F481\'X", GpuParsers.EscapeWql(@"PCI\VEN_10DE&DEV_1E04\4&F71F481'X"));

    [Theory]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA GeForce RTX 2080 Ti", "nvidia-game-ready")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA GeForce GTX 1660 SUPER", "nvidia-game-ready")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA RTX Spark N1X", "nvidia-game-ready")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA TITAN RTX", "nvidia-game-ready")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA TITAN Xp", "nvidia-r580-legacy")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA GeForce GTX 1080 Ti", "nvidia-r580-legacy")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA GeForce GTX 970", "nvidia-r580-legacy")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA Quadro P2000", "nvidia-r580-quadro")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA Quadro M1200", "nvidia-r580-quadro")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA Quadro GP100", "nvidia-r580-quadro")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA Quadro GV100", "nvidia-r580-quadro")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA Quadro T1000", "nvidia-game-ready")]
    [InlineData(HardwareVendor.Amd, "Radeon RX 580 Series", "amd-polaris-vega")]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX 5700 XT", "amd-adrenalin-rdna1-2")]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX 6800 XT", "amd-adrenalin-rdna1-2")]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX 7900 XTX", "amd-adrenalin")]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX 9070 XT", "amd-adrenalin")]
    [InlineData(HardwareVendor.Intel, "Intel(R) Arc(TM) A770 Graphics", "intel-arc")]
    [InlineData(HardwareVendor.Intel, "Intel(R) Iris(R) Xe Graphics", "intel-11-14")]
    [InlineData(HardwareVendor.Intel, "Intel(R) UHD Graphics 770", "intel-11-14")]
    [InlineData(HardwareVendor.Intel, "Intel(R) UHD Graphics 630", "intel-7-10")]
    public void Catalog_finds_the_driver_branch(HardwareVendor vendor, string name, string expected) =>
        Assert.Equal(expected, GpuDriverCatalog.Default.FindBranch(vendor, name)?.Id);

    [Theory]
    [InlineData("46D3")] // N250, Core 3 N350 et N355.
    [InlineData("46D4")] // N150.
    [InlineData("A7AA")] // Raptor Lake-P.
    [InlineData("A7AB")] // Raptor Lake-P.
    [InlineData("A7AC")] // Core 5 120U.
    [InlineData("A7AD")] // Core 3 100U.
    public void Same_name_different_family_is_sorted_by_the_pci_identifier(string device)
    {
        const string name = "Intel(R) Graphics";
        var catalog = GpuDriverCatalog.Default;

        Assert.Equal("intel-11-14", catalog.FindBranch(HardwareVendor.Intel, name, $@"PCI\VEN_8086&DEV_{device}&SUBSYS_00000000&REV_00\3&11583659&0&10")?.Id);
        Assert.Equal("intel-arc", catalog.FindBranch(HardwareVendor.Intel, name, @"PCI\VEN_8086&DEV_7D55&SUBSYS_00000000&REV_08\3&11583659&0&10")?.Id);
        Assert.Equal("intel-arc", catalog.FindBranch(HardwareVendor.Intel, name)?.Id);
        Assert.Null(catalog.FindBranch(HardwareVendor.Nvidia, name, $@"PCI\VEN_10DE&DEV_{device}"));
    }

    [Theory]
    [InlineData("46D0")] // N200, i3-N300 et i3-N305.
    [InlineData("46D1")] // N100.
    [InlineData("46D2")] // N95.
    [InlineData("9A60")] // Tiger Lake.
    [InlineData("9A68")] // Tiger Lake.
    [InlineData("9A70")] // Tiger Lake.
    [InlineData("9A78")] // Tiger Lake.
    [InlineData("4688")] // Alder Lake et Raptor Lake, S et HX.
    [InlineData("468A")] // Alder Lake et Raptor Lake, S et HX.
    [InlineData("468B")] // Alder Lake et Raptor Lake, S et HX.
    [InlineData("A788")] // Alder Lake et Raptor Lake, S et HX.
    [InlineData("A78A")] // Alder Lake et Raptor Lake, S et HX.
    [InlineData("A78B")] // Alder Lake et Raptor Lake, S et HX.
    [InlineData("4626")] // Alder Lake et Raptor Lake, H, P et U.
    [InlineData("4628")] // Alder Lake et Raptor Lake, H, P et U.
    [InlineData("462A")] // Alder Lake et Raptor Lake, H, P et U.
    [InlineData("46A3")] // Alder Lake et Raptor Lake, H, P et U.
    [InlineData("46B3")] // Alder Lake et Raptor Lake, H, P et U.
    [InlineData("46C3")] // Alder Lake et Raptor Lake, H, P et U.
    [InlineData("A720")] // Alder Lake et Raptor Lake, H, P et U.
    [InlineData("A721")] // Alder Lake et Raptor Lake, H, P et U.
    [InlineData("A7A8")] // Alder Lake et Raptor Lake, H, P et U.
    [InlineData("A7A9")] // Alder Lake et Raptor Lake, H, P et U.
    [InlineData("9A40")] // Iris Xe, 11e génération, affichée « UHD Graphics » avec une mémoire en simple canal.
    [InlineData("9A49")] // Iris Xe, 11e génération.
    [InlineData("46A6")] // Iris Xe, 12e génération.
    [InlineData("46A8")] // Iris Xe, 12e génération.
    [InlineData("46AA")] // Iris Xe, 12e génération.
    [InlineData("A7A0")] // Iris Xe, 13e génération.
    [InlineData("A7A1")] // Iris Xe, 13e génération.
    public void Uhd_graphics_without_a_number_is_sorted_by_the_pci_identifier(string device)
    {
        const string name = "Intel(R) UHD Graphics";
        var catalog = GpuDriverCatalog.Default;

        Assert.Equal("intel-11-14", catalog.FindBranch(HardwareVendor.Intel, name, $@"PCI\VEN_8086&DEV_{device}&SUBSYS_00000000&REV_00\3&11583659&0&10")?.Id);
        Assert.Null(catalog.FindBranch(HardwareVendor.Intel, name));

        // Comet Lake, 10e génération, même nom : une puce absente de la liste reste sans branche.
        Assert.Null(catalog.FindBranch(HardwareVendor.Intel, name, @"PCI\VEN_8086&DEV_9B41&SUBSYS_00000000&REV_02\3&11583659&0&10"));
    }

    [Theory]
    [InlineData("13C0")] // Ryzen 9000 de bureau.
    [InlineData("164E")] // Ryzen 7000 de bureau.
    [InlineData("1506")] // Radeon 610M des portables.
    [InlineData("1681")] // Radeon 660M et 680M.
    public void Radeon_graphics_without_a_number_is_sorted_by_the_pci_identifier(string device)
    {
        const string name = "AMD Radeon(TM) Graphics";
        var catalog = GpuDriverCatalog.Default;

        Assert.Equal("amd-adrenalin-rdna1-2", catalog.FindBranch(HardwareVendor.Amd, name, $@"PCI\VEN_1002&DEV_{device}&SUBSYS_00000000&REV_C1\4&1&0&0041")?.Id);
        Assert.Null(catalog.FindBranch(HardwareVendor.Amd, name));

        // Même nom, puce Vega : absente de la liste, elle reste sans branche.
        Assert.Null(catalog.FindBranch(HardwareVendor.Amd, name, @"PCI\VEN_1002&DEV_1638&SUBSYS_00000000&REV_C1\4&1&0&0041"));
    }

    [Theory]
    [InlineData(HardwareVendor.Intel, "Intel(R) HD Graphics 500", "intel-7-10")]
    [InlineData(HardwareVendor.Intel, "Intel(R) HD Graphics 505", "intel-7-10")]
    [InlineData(HardwareVendor.Intel, "Intel(R) HD Graphics 620", "intel-7-10")]
    [InlineData(HardwareVendor.Intel, "Intel(R) Iris(R) Plus Graphics 655", "intel-7-10")]
    [InlineData(HardwareVendor.Intel, "Intel(R) HD Graphics 520", null)]
    [InlineData(HardwareVendor.Intel, "Intel(R) HD Graphics 530", null)]
    [InlineData(HardwareVendor.Intel, "Intel(R) HD Graphics 5500", null)]
    [InlineData(HardwareVendor.Intel, "Intel(R) HD Graphics 6000", null)]
    [InlineData(HardwareVendor.Intel, "Intel(R) Iris(R) Graphics 6100", null)]
    [InlineData(HardwareVendor.Intel, "Intel(R) Iris(R) Pro Graphics 580", null)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX 5300", "amd-adrenalin-rdna1-2")]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX 5300M", "amd-adrenalin-rdna1-2")]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX 6300M", "amd-adrenalin-rdna1-2")]
    [InlineData(HardwareVendor.Amd, "AMD Radeon(TM) 820M", "amd-adrenalin")]
    [InlineData(HardwareVendor.Amd, "AMD Radeon(TM) 890M Graphics", "amd-adrenalin")]
    [InlineData(HardwareVendor.Amd, "AMD Radeon(TM) 8060S Graphics", "amd-adrenalin")]
    [InlineData(HardwareVendor.Amd, "AMD Radeon(TM) 8065S Graphics", "amd-adrenalin")]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX 7400", null)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX 6300", "amd-adrenalin-rdna1-2")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA RTX A2000", null)]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA GeForce 920M", null)]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA GeForce 920MX", "nvidia-r580-legacy")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA GeForce 930M", "nvidia-r580-legacy")]
    [InlineData(HardwareVendor.Nvidia, "NVIDIA GeForce 940MX", "nvidia-r580-legacy")]
    public void A_branch_only_takes_the_cards_its_driver_supports(HardwareVendor vendor, string name, string? expected) =>
        Assert.Equal(expected, GpuDriverCatalog.Default.FindBranch(vendor, name)?.Id);

    [Fact]
    public void Catalog_flags_resizable_bar_and_frame_generation_capable_cards()
    {
        var catalog = GpuDriverCatalog.Default;

        Assert.True(catalog.IsResizableBarCapable(HardwareVendor.Nvidia, "NVIDIA GeForce RTX 3080"));
        Assert.False(catalog.IsResizableBarCapable(HardwareVendor.Nvidia, "NVIDIA GeForce RTX 2080 Ti"));
        Assert.True(catalog.IsResizableBarCapable(HardwareVendor.Intel, "Intel(R) Arc(TM) B580 Graphics"));
        Assert.True(catalog.NeedsHagsForFrameGeneration("NVIDIA GeForce RTX 5090"));
        Assert.False(catalog.NeedsHagsForFrameGeneration("NVIDIA GeForce RTX 3090"));
        Assert.StartsWith("https://", catalog.DownloadUrlFor(HardwareVendor.Amd), StringComparison.Ordinal);
        Assert.True(catalog.CheckedOn >= new DateOnly(2026, 9, 1));
    }
}
