using Maus.Core.Hardware;

namespace Maus.Core.Tests.Hardware;

public sealed class IntegratedGpuTests
{
    [Theory]
    [InlineData(HardwareVendor.Intel, "Intel(R) Arc(TM) A770 Graphics", false)]
    [InlineData(HardwareVendor.Intel, "Intel(R) Arc(TM) Pro A60", false)]
    [InlineData(HardwareVendor.Intel, "Intel(R) Arc(TM) B580 Graphics", false)]
    [InlineData(HardwareVendor.Intel, "Intel(R) Arc(TM) B570 Graphics", false)]
    [InlineData(HardwareVendor.Intel, "Intel(R) Arc(TM) A370M Graphics", false)]
    [InlineData(HardwareVendor.Intel, "Intel(R) Arc(TM) B390 GPU", true)]
    [InlineData(HardwareVendor.Intel, "Intel(R) Arc(TM) B370 GPU", true)]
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
    [InlineData(HardwareVendor.Amd, "AMD Radeon 530 Series", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 540", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 540X Series", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 550 Series", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 550X Series", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon(TM) 530", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon Pro 465", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon Pro 580X", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon Pro 5600M", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon Pro Vega 16", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon Pro Vega 20", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon Pro Vega 56", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon R9 Fury Series", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon RX Vega (mobile / OEM)", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon E8860", false)]
    [InlineData(HardwareVendor.Amd, "AMD Embedded Radeon E9170 Series", false)]
    [InlineData(HardwareVendor.Amd, "AMD Embedded Radeon E9171", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon E9260 Graphics", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon E9560 / E9565 Graphics", false)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 610M", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon(TM) 610M", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 660M", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 680M", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon(TM) 680M", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 740M Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 760M Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 780M Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 820M Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 840M Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 860M Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 880M Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 890M Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 8040S Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 8050S Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon 8060S Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon E1 Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon R5E Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon Vega 10 Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Radeon Vega 11 Graphics", true)]
    [InlineData(HardwareVendor.Amd, "AMD Ryzen Embedded V1605B with Radeon Vega Gfx", true)]
    public void A_dedicated_card_is_not_taken_for_an_integrated_one(HardwareVendor vendor, string name, bool integrated) =>
        Assert.Equal(integrated, GpuClassifier.IsLikelyIntegrated(vendor, name));

    // Tous les noms de la liste amdgpu.ids du projet Mesa (https://gitlab.freedesktop.org/mesa/libdrm, data/amdgpu.ids), lue le 22/12/2026,
    // triés d'après leur identifiant de puce : 13xx à 1Axx et 98xx sont des processeurs avec partie graphique, 6xxx et 7xxx des cartes.

    private const string DedicatedNames = """
        AMD Embedded Radeon E9170 Series; AMD Embedded Radeon E9171; AMD FirePro S7100X; AMD FirePro S7150; AMD FirePro S9300 x2; AMD FirePro W2100;
        AMD FirePro W4100; AMD FirePro W5100; AMD FirePro W600; AMD FirePro W7000; AMD FirePro W7100; AMD FirePro W8000; AMD FirePro W9000;
        AMD Radeon 500 Series; AMD Radeon 530 Series; AMD Radeon 540; AMD Radeon 540 Series; AMD Radeon 540X Series; AMD Radeon 550 Series;
        AMD Radeon 550X Series; AMD Radeon 6550S; AMD Radeon 7700M Series; AMD Radeon 7800M Series; AMD Radeon AI Pro R9600D;
        AMD Radeon AI Pro R9700; AMD Radeon AI Pro R9700S; AMD Radeon E8860; AMD Radeon E9260 Graphics; AMD Radeon E9390 Graphics; AMD Radeon E9550;
        AMD Radeon E9560 / E9565 Graphics; AMD Radeon FirePro W8100; AMD Radeon FirePro W9100; AMD Radeon HD 7700 Series; AMD Radeon HD 7700M Series;
        AMD Radeon HD 7800 Series; AMD Radeon HD 7800M Series; AMD Radeon HD 7900 Series; AMD Radeon HD 7970M; AMD Radeon HD 8500M;
        AMD Radeon HD 8500M / 8700M; AMD Radeon HD 8500M Series; AMD Radeon HD 8600 / 8700M; AMD Radeon HD 8600M Series; AMD Radeon HD 8790M;
        AMD Radeon HD 8800M Series; AMD Radeon HD 8950; AMD Radeon HD 8970M; AMD Radeon Pro 465; AMD Radeon Pro 5600M; AMD Radeon Pro 580X;
        AMD Radeon Pro Duo; AMD Radeon Pro SSG; AMD Radeon Pro Series; AMD Radeon Pro V320; AMD Radeon Pro V340; AMD Radeon Pro V340 MxGPU;
        AMD Radeon Pro V340L MxGPU; AMD Radeon Pro V520; AMD Radeon Pro V5300X; AMD Radeon Pro V540; AMD Radeon Pro V620; AMD Radeon Pro V620 MxGPU;
        AMD Radeon Pro V710; AMD Radeon Pro V710 MxGPU; AMD Radeon Pro V7300X; AMD Radeon Pro V7300X / V7350x2; AMD Radeon Pro V7350x2;
        AMD Radeon Pro VII; AMD Radeon Pro Vega 16; AMD Radeon Pro Vega 20; AMD Radeon Pro Vega 56; AMD Radeon Pro W5500; AMD Radeon Pro W5500M;
        AMD Radeon Pro W5700; AMD Radeon Pro W6300; AMD Radeon Pro W6300M; AMD Radeon Pro W6400; AMD Radeon Pro W6500M; AMD Radeon Pro W6600;
        AMD Radeon Pro W6600M; AMD Radeon Pro W6800; AMD Radeon Pro W7400; AMD Radeon Pro W7500; AMD Radeon Pro W7600; AMD Radeon Pro W7700;
        AMD Radeon Pro W7800; AMD Radeon Pro W7800 48GB; AMD Radeon Pro W7900; AMD Radeon Pro W7900 Dual Slot; AMD Radeon Pro W7900D;
        AMD Radeon Pro WX 2100; AMD Radeon Pro WX 2100 Series; AMD Radeon Pro WX 3100; AMD Radeon Pro WX 3200 Series; AMD Radeon Pro WX 4100;
        AMD Radeon Pro WX 5100 Graphics; AMD Radeon Pro WX 7100 Graphics; AMD Radeon Pro WX 8200; AMD Radeon Pro WX 9100; AMD Radeon Pro WX Series;
        AMD Radeon R5 340; AMD Radeon R5 M200 Series; AMD Radeon R5 M230 Series; AMD Radeon R5 M240; AMD Radeon R5 M255; AMD Radeon R5 M315;
        AMD Radeon R5 M320; AMD Radeon R5 M330; AMD Radeon R5 M335; AMD Radeon R5 M435; AMD Radeon R5 M445 Series; AMD Radeon R5 M465 Series;
        AMD Radeon R7 200 Series; AMD Radeon R7 240 Series; AMD Radeon R7 350; AMD Radeon R7 360 Series; AMD Radeon R7 370 Series;
        AMD Radeon R7 M260; AMD Radeon R7 M260 Series; AMD Radeon R7 M265; AMD Radeon R7 M265 Series; AMD Radeon R7 M340; AMD Radeon R7 M350;
        AMD Radeon R7 M360; AMD Radeon R7 M370; AMD Radeon R7 M380; AMD Radeon R9 200 / HD 7900 Series; AMD Radeon R9 200 Series;
        AMD Radeon R9 370 Series; AMD Radeon R9 380 Series; AMD Radeon R9 390 Series; AMD Radeon R9 Fury Series; AMD Radeon R9 M200X Series;
        AMD Radeon R9 M275X; AMD Radeon R9 M280X; AMD Radeon R9 M290X; AMD Radeon R9 M360; AMD Radeon R9 M370X; AMD Radeon R9 M375;
        AMD Radeon R9 M375X; AMD Radeon R9 M380; AMD Radeon R9 M385; AMD Radeon R9 M390X; AMD Radeon R9 M395X; AMD Radeon RX 460 Graphics;
        AMD Radeon RX 470 Graphics; AMD Radeon RX 470 Series; AMD Radeon RX 480 Graphics; AMD Radeon RX 5300; AMD Radeon RX 5300M;
        AMD Radeon RX 550 / 550 Series; AMD Radeon RX 550 Series; AMD Radeon RX 5500; AMD Radeon RX 5500 XT; AMD Radeon RX 5500M;
        AMD Radeon RX 5500XTB; AMD Radeon RX 560 Series; AMD Radeon RX 5600 OEM; AMD Radeon RX 5600 XT; AMD Radeon RX 5600M; AMD Radeon RX 560X;
        AMD Radeon RX 570 Series; AMD Radeon RX 5700; AMD Radeon RX 5700 XT; AMD Radeon RX 5700 XT 50th Anniversary; AMD Radeon RX 5700B;
        AMD Radeon RX 5700M; AMD Radeon RX 5700XTB; AMD Radeon RX 580 2048SP; AMD Radeon RX 580 Series; AMD Radeon RX 590 GME;
        AMD Radeon RX 590 Series; AMD Radeon RX 6300; AMD Radeon RX 6300M; AMD Radeon RX 640; AMD Radeon RX 6400; AMD Radeon RX 6450M;
        AMD Radeon RX 6500 XT; AMD Radeon RX 6500M; AMD Radeon RX 6550M; AMD Radeon RX 6600; AMD Radeon RX 6600 LE; AMD Radeon RX 6600 XT;
        AMD Radeon RX 6600M; AMD Radeon RX 6600S; AMD Radeon RX 6650 XT; AMD Radeon RX 6650M; AMD Radeon RX 6650M XT; AMD Radeon RX 6700;
        AMD Radeon RX 6700 XT; AMD Radeon RX 6700M; AMD Radeon RX 6700S; AMD Radeon RX 6750 GRE 10GB; AMD Radeon RX 6750 GRE 12GB;
        AMD Radeon RX 6750 XT; AMD Radeon RX 6800; AMD Radeon RX 6800 XT; AMD Radeon RX 6800M; AMD Radeon RX 6800S; AMD Radeon RX 6900 XT;
        AMD Radeon RX 6950 XT; AMD Radeon RX 7300; AMD Radeon RX 7400; AMD Radeon RX 7600; AMD Radeon RX 7600 XT; AMD Radeon RX 7600M;
        AMD Radeon RX 7600M XT; AMD Radeon RX 7600S; AMD Radeon RX 7650 GRE; AMD Radeon RX 7700; AMD Radeon RX 7700 XT; AMD Radeon RX 7700S;
        AMD Radeon RX 7800 XT; AMD Radeon RX 7800M; AMD Radeon RX 7900 GRE; AMD Radeon RX 7900 XT; AMD Radeon RX 7900 XTX; AMD Radeon RX 7900M;
        AMD Radeon RX 9050; AMD Radeon RX 9050 4GB; AMD Radeon RX 9060; AMD Radeon RX 9060 XT; AMD Radeon RX 9060 XT LP; AMD Radeon RX 9070;
        AMD Radeon RX 9070 GRE; AMD Radeon RX 9070 XT; AMD Radeon RX Graphics; AMD Radeon RX Series; AMD Radeon RX Vega;
        AMD Radeon RX Vega (engineering / OEM final); AMD Radeon RX Vega (mobile / OEM); AMD Radeon RX Vega M GH Graphics;
        AMD Radeon RX Vega M GL Graphics; AMD Radeon VII; AMD Radeon Vega Frontier Edition; ATI FirePro V (FireGL V) Graphics Adapter;
        ATI FirePro W5000
        """;

    private const string IntegratedNames = """
        AMD Custom GPU 0405; AMD Custom GPU 0932; AMD Radeon 610M; AMD Radeon 660M; AMD Radeon 680M; AMD Radeon 740M Graphics;
        AMD Radeon 760M Graphics; AMD Radeon 780M Graphics; AMD Radeon 8040S Graphics; AMD Radeon 8050S Graphics; AMD Radeon 8060S Graphics;
        AMD Radeon 820M Graphics; AMD Radeon 840M Graphics; AMD Radeon 860M Graphics; AMD Radeon 880M Graphics; AMD Radeon 890M Graphics;
        AMD Radeon E1 Graphics; AMD Radeon HD 8180; AMD Radeon HD 8200 / R3 Series; AMD Radeon HD 8200 / R3 series; AMD Radeon HD 8210;
        AMD Radeon HD 8210E; AMD Radeon HD 8250; AMD Radeon HD 8280E; AMD Radeon HD 8330; AMD Radeon HD 8330E; AMD Radeon HD 8400 / R3 Series;
        AMD Radeon HD 8400E; AMD Radeon R1E Graphics; AMD Radeon R2 Graphics; AMD Radeon R2E Graphics; AMD Radeon R3 Graphics;
        AMD Radeon R3E Graphics; AMD Radeon R4 Graphics; AMD Radeon R4E Graphics; AMD Radeon R5 Graphics; AMD Radeon R5E Graphics;
        AMD Radeon R6 Graphics; AMD Radeon R6E Graphics; AMD Radeon R7 Graphics; AMD Radeon R7E Graphics; AMD Radeon RX Vega 8 Graphics WS;
        AMD Radeon Vega 1 Graphics; AMD Radeon Vega 10 Graphics; AMD Radeon Vega 11 Graphics; AMD Radeon Vega 3 / 10 Graphics;
        AMD Radeon Vega 3 Graphics; AMD Radeon Vega 6 Graphics; AMD Radeon Vega 8 Graphics; AMD Ryzen Embedded R1102G with Radeon Vega Gfx;
        AMD Ryzen Embedded R1305G with Radeon Vega Gfx; AMD Ryzen Embedded R1505G with Radeon Vega Gfx;
        AMD Ryzen Embedded R1606G with Radeon Vega Gfx; AMD Ryzen Embedded V1202B with Radeon Vega Gfx;
        AMD Ryzen Embedded V1605B with Radeon Vega Gfx; AMD Ryzen Embedded V1756B with Radeon Vega Gfx;
        AMD Ryzen Embedded V1807B with Radeon Vega Gfx
        """;

    /// <summary>Noms de cartes laissés parmi les puces intégrées : voisins d'un nom de puce intégrée, ou rien dans le nom ne le dit.</summary>
    private const string NamesLeftAsTheyWere = """
        AMD Instinct MI100; AMD Instinct MI210; AMD Instinct MI210 VF; AMD Instinct MI250X; AMD Instinct MI250X / MI250; AMD Instinct MI300A;
        AMD Instinct MI300X; AMD Instinct MI300X HF; AMD Instinct MI300X VF; AMD Instinct MI308X; AMD Instinct MI308X HF; AMD Instinct MI325X;
        AMD Instinct MI325X VF; AMD Instinct MI350P; AMD Instinct MI350P VF; AMD Instinct MI350X; AMD Instinct MI350X VF; AMD Instinct MI355X;
        AMD Instinct MI355X VF; AMD Instinct MI60 / MI50; AMD Radeon Instinct MI25; AMD Radeon Instinct MI25 MxGPU; AMD Radeon Instinct MI25x2;
        AMD Radeon Instinct MI25x2 MxGPU; AMD Radeon R7 Series / HD 9000 Series; AMD Radeon RX P30PH; AMD Radeon V340 / Instinct MI25 MxGPU;
        AMD Radeon Vega 12; AMD Steam Machine; AMD TDC-235
        """;

    [Theory]
    [InlineData(DedicatedNames, false)]
    [InlineData(IntegratedNames, true)]
    [InlineData(NamesLeftAsTheyWere, true)]
    public void Every_name_of_the_public_amd_list_is_sorted(string names, bool integrated)
    {
        var wrong = names.Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(name => new[] { name, name.Replace("Radeon ", "Radeon(TM) ", StringComparison.Ordinal) })
            .Where(name => GpuClassifier.IsLikelyIntegrated(HardwareVendor.Amd, name) != integrated);

        Assert.Empty(wrong);
    }
}
