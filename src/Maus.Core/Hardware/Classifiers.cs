using System.Text.RegularExpressions;

namespace Maus.Core.Hardware;

public static partial class CpuClassifier
{
    public static HardwareVendor VendorOf(string? manufacturer, string? name)
    {
        var text = $"{manufacturer} {name}";
        if (text.Contains("Intel", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareVendor.Intel;
        }

        return text.Contains("AMD", StringComparison.OrdinalIgnoreCase) || text.Contains("Ryzen", StringComparison.OrdinalIgnoreCase)
            ? HardwareVendor.Amd
            : HardwareVendor.Other;
    }

    /// <summary>
    /// 7900X3D, 7950X3D, 9900X3D, 9950X3D, et le portable 9955HX3D : 16 cœurs et 128 Mo de cache L3 comme le 9950X3D (fiche AMD du
    /// 9955HX3D), donc un seul étage de V-Cache sur ses deux CCD. Le 9950X3D2 en porte sur les deux CCD et n'est pas concerné.
    /// Le portable 7945HX3D aussi : deux CCD, 128 Mo de L3, les 64 Mo de V-Cache sur un seul CCD (fiche Notebookcheck du processeur).
    /// </summary>
    public static bool IsAsymmetricDualCcdX3D(string? name) =>
        name is not null && AsymmetricDualCcdX3DPattern().IsMatch(name);

    /// <summary>
    /// Core i7 ou i9 13xxx ou 14xxx de bureau (suffixes K, KF, KS, F, T ou aucun), et Core i5 en K ou KF : ceux de l'alerte d'Intel sur
    /// l'instabilité. Les puces mobiles (H, HX, U, P) sont exclues.
    /// </summary>
    public static bool IsIntelRaptorLakeDesktop(string? name) =>
        name is not null && RaptorLakeDesktopPattern().IsMatch(name);

    /// <summary>
    /// Core i5 13xxx ou 14xxx de bureau sans K (suffixes F, T ou aucun) : Intel range « Intel Core 13th and 14th Gen i5 (non-K) &amp; i3
    /// desktop processors » parmi les processeurs non touchés (communauté Intel, message 1627440 du 30/08/2024, lu le 22/12/2026).
    /// </summary>
    public static bool IsIntelRaptorLakeI5NonK(string? name) =>
        name is not null && RaptorLakeI5NonKPattern().IsMatch(name);

    [GeneratedRegex(@"\b(7900X3D|7950X3D|9900X3D|9950X3D|7945HX3D|9955HX3D)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AsymmetricDualCcdX3DPattern();

    [GeneratedRegex(@"\b(i[79]-1[34]\d{3}(K|KF|KS|F|T)?|i5-1[34]\d{3}KF?)\b(?![A-Z])", RegexOptions.IgnoreCase)]
    private static partial Regex RaptorLakeDesktopPattern();

    [GeneratedRegex(@"\bi5-1[34]\d{3}[FT]?\b(?![A-Z])", RegexOptions.IgnoreCase)]
    private static partial Regex RaptorLakeI5NonKPattern();
}

public static class GpuClassifier
{
    public static HardwareVendor VendorOf(string? pnpDeviceId, string? name)
    {
        var id = pnpDeviceId ?? string.Empty;
        if (id.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareVendor.Nvidia;
        }

        if (id.Contains("VEN_1002", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareVendor.Amd;
        }

        if (id.Contains("VEN_8086", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareVendor.Intel;
        }

        var text = name ?? string.Empty;
        if (text.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || text.Contains("GeForce", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareVendor.Nvidia;
        }

        if (text.Contains("Radeon", StringComparison.OrdinalIgnoreCase) || text.Contains("AMD", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareVendor.Amd;
        }

        return text.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? HardwareVendor.Intel : HardwareVendor.Other;
    }

    /// <summary>
    /// Estimation par le nom : iGPU Intel (sauf Arc A et B dédiées ; les Arc B370 et B390 sont les puces intégrées de Panther Lake, table
    /// devices_base.inl d'intel/compute-runtime, identifiants B080 à B083, lue le 22/12/2026), « Radeon Graphics » sans numéro de modèle chez AMD
    /// (la Radeon VII et la Radeon Pro VII sont des cartes dédiées). « Radeon RX Vega » tout court est le nom des Vega 56 et 64, et
    /// « Radeon HD 7900 Series » celui des HD 7900 (liste amdgpu.ids du projet Mesa, 687F et 6798 à 679B ; mêmes noms sous Windows dans la
    /// base de pilotes de Treexy, lues le 22/12/2026). Les puces intégrées portent un numéro après « Vega » (« Vega 8 Graphics »).
    /// Même liste pour les HD 7700, 7800 et 8500 à 8900, les R5, R7 et R9 « M » des portables, les FirePro W et S et la Vega Frontier
    /// Edition. Un D ou un G après le numéro (HD 8670D, HD 8650G) désigne une puce intégrée (fiches Notebookcheck, lues le 22/12/2026).
    /// La RX Vega M a ses 4 Go de mémoire à elle, à côté de la puce Intel intégrée (fiche Intel du i7-8809G et TechRadar, lues le 22/12/2026).
    /// Même liste amdgpu.ids pour les Radeon 530, 540 et 550, les Radeon Pro 465, 580X et 5600M, les Radeon Pro Vega 16, 20 et 56, la R9 Fury,
    /// les Radeon E8860 et E9xxx, et « Radeon RX Vega (mobile / OEM) » ; pci.ids pour les Radeon Pro Vega 48, 64 et 64X (lu le 22/12/2026).
    /// amdgpu.ids nomme aussi les puces intégrées aux noms voisins : 610M, 660M, 680M, 740M à 780M, 820M à 890M, 8040S à 8060S, « E1 Graphics ».
    /// « Radeon 610 », « 620 » ou « 630 » sans M, noms de cartes dédiées dans pci.ids, ne sont pas reconnus : trop proches de 610M.
    /// Liste entière relue le 22/12/2026 : « 500 Series », 6550S, 7700M et 7800M, RX et Pro « Series », « RX Graphics », Pro Duo, SSG, V et
    /// « WX Series », et « FirePro V (FireGL V) » n'y nomment que des cartes dédiées. Laissés tels quels : « Vega 12 » (trop proche de Vega 11),
    /// « R7 Series / HD 9000 Series » (trop proche de R7 Graphics), les Instinct (calcul, sans écran) et les noms sans gamme.
    /// </summary>
    public static bool IsLikelyIntegrated(HardwareVendor vendor, string? name)
    {
        var text = name ?? string.Empty;
        return vendor switch
        {
            HardwareVendor.Nvidia => false,
            HardwareVendor.Intel => !Regex.IsMatch(text, @"Arc(\(TM\))?\s+(Pro\s+)?(A|B(?!3[79]0\b))\d{2,3}", RegexOptions.IgnoreCase),
            HardwareVendor.Amd => !Regex.IsMatch(text, @"\b(RX|R[579]|Pro\s+WX?)\s*\d|\b(RX|Pro\s+WX)\s+Series\b|\bRX\s+Graphics\b|\bR[579]\s+(M\d|Fury\b)|\bRX\s+Vega(\s+(56|64)\b|\s*\(|\s*$)|\bVega\s+(M\s+G[HL]|Frontier)\b" +
                @"|\bHD\s*(7[789]|8[5-9])\d0(?![DG])|\bFirePro\s+([WS]\d|V\s*\()" +
                @"|\bRadeon\s*(\(TM\)|™)?\s+((Pro\s+)?VII|5[345]0X?|500\s+Series|6550S|7[78]00M|E(8860|9\d{3})|Pro\s+(\d{3,4}[MX]?|Vega\s+(16|20|48|56|64X?)|V\d{3,4}\w*|Duo|SSG|Series))\b", RegexOptions.IgnoreCase),
            _ => false,
        };
    }
}

public static class VirtualMachineClassifier
{
    /// <summary>
    /// D'après <c>Win32_ComputerSystem</c> : « Microsoft Corporation / Virtual Machine » (Hyper-V), VMware, VirtualBox (« innotek GmbH »), QEMU, KVM.
    /// Pas le bit « hyperviseur » de CPUID : il est aussi levé sur un vrai PC dès que Hyper-V ou la sécurité par virtualisation tourne.
    /// </summary>
    public static bool IsVirtual(string? manufacturer, string? model)
    {
        var maker = manufacturer ?? string.Empty;
        var product = model ?? string.Empty;
        return (maker.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) && product.Contains("Virtual Machine", StringComparison.OrdinalIgnoreCase))
            || maker.Contains("innotek", StringComparison.OrdinalIgnoreCase)
            || VirtualPlatforms.Any(name =>
                maker.Contains(name, StringComparison.OrdinalIgnoreCase) || product.Contains(name, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] VirtualPlatforms = ["VMware", "VirtualBox", "QEMU", "KVM"];
}

public static class FormFactorClassifier
{
    /// <summary>Types de châssis SMBIOS correspondant à un portable ou une tablette.</summary>
    private static readonly HashSet<long> PortableChassis = [8, 9, 10, 11, 14, 30, 31, 32];

    /// <summary>Portable si au moins deux indices sur trois concordent : châssis, <c>PCSystemTypeEx</c>, batterie.</summary>
    public static FormFactor Classify(IReadOnlyList<long> chassisTypes, long? pcSystemTypeEx, bool hasBattery)
    {
        ArgumentNullException.ThrowIfNull(chassisTypes);

        var chassisPortable = chassisTypes.Any(PortableChassis.Contains);
        var systemTypePortable = pcSystemTypeEx is 2 or 8;
        var votes = (chassisPortable ? 1 : 0) + (systemTypePortable ? 1 : 0) + (hasBattery ? 1 : 0);

        if (votes >= 2)
        {
            return FormFactor.Laptop;
        }

        return chassisTypes.Count > 0 || pcSystemTypeEx is not null ? FormFactor.Desktop : FormFactor.Unknown;
    }
}
