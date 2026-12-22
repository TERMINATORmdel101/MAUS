using System.Text.Json.Serialization;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Hardware;

public enum FormFactor
{
    Unknown,
    Desktop,
    Laptop,
}

public enum HardwareVendor
{
    Other,
    Intel,
    Amd,
    Nvidia,
}

public sealed record CpuInfo(
    string Name,
    HardwareVendor Vendor,
    int Cores,
    int LogicalProcessors)
{
    public static CpuInfo Unknown { get; } = new(string.Empty, HardwareVendor.Other, 0, 0);

    /// <summary>Nom à afficher : le profil garde une chaîne vide quand Windows ne donne pas le nom.</summary>
    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? T("Inconnu") : Name;

    /// <summary>Ryzen X3D à deux CCD dont un seul porte le V-Cache (placement des jeux par la Game Bar, voir Modules 5 et 7).</summary>
    public bool IsAsymmetricDualCcdX3D => CpuClassifier.IsAsymmetricDualCcdX3D(Name);

    /// <summary>Core i7, i9, ou i5 en K ou KF, de bureau de 13e ou 14e génération (microcode 0x12F requis, voir Module 8).</summary>
    public bool IsIntelRaptorLakeDesktop => CpuClassifier.IsIntelRaptorLakeDesktop(Name);

    /// <summary>Core i5 sans K de bureau de 13e ou 14e génération : non touché par cette instabilité, d'après Intel.</summary>
    public bool IsIntelRaptorLakeI5NonK => CpuClassifier.IsIntelRaptorLakeI5NonK(Name);
}

public sealed record GpuInfo(
    string Name,
    HardwareVendor Vendor,
    string? DriverVersion,
    DateTime? DriverDate,
    string PnpDeviceId,
    bool IsIntegrated,
    string? InfFilename = null);

/// <summary>Profil matériel commun, calculé une fois et partagé par tous les modules.</summary>
public sealed record HardwareProfile
{
    public FormFactor FormFactor { get; init; }

    public bool HasBattery { get; init; }

    public string Manufacturer { get; init; } = string.Empty;

    public string Model { get; init; } = string.Empty;

    public string BoardManufacturer { get; init; } = string.Empty;

    public string BoardProduct { get; init; } = string.Empty;

    public CpuInfo Cpu { get; init; } = CpuInfo.Unknown;

    public IReadOnlyList<GpuInfo> Gpus { get; init; } = [];

    /// <summary>PC joint à un domaine ou inscrit dans une gestion MDM : les corrections y sont bloquées.</summary>
    public bool IsManaged { get; init; }

    /// <summary>
    /// Domaine ou inscription MDM illisibles, sans preuve de gestion : on ne sait pas si le PC est géré. Les corrections y sont
    /// bloquées comme sur un PC géré, le reste (audit, lectures) continue. Faux dès qu'une preuve de gestion est lue.
    /// </summary>
    public bool ManagementUnknown { get; init; }

    public bool IsLaptop => FormFactor == FormFactor.Laptop;

    /// <summary>Machine virtuelle reconnue au fabricant et au modèle annoncés.</summary>
    [JsonIgnore]
    public bool IsVirtualMachine => VirtualMachineClassifier.IsVirtual(Manufacturer, Model);

    public bool HasDedicatedGpu => Gpus.Any(g => !g.IsIntegrated);
}
