namespace Maus.Core.Workshop.Memory;

/// <summary>Famille d'un timing, comme les classent les passionnés d'overclocking mémoire.</summary>
public enum TimingGroup
{
    Primary,
    Secondary,
    Tertiary,
}

/// <summary>
/// Un timing mémoire : en cycles d'horloge (ce que le BIOS affiche) et, quand c'est parlant, en nanosecondes.
/// <paramref name="Derived"/> : calculé à partir d'autres timings lus (le contrôleur n'a pas de registre pour lui).
/// </summary>
public sealed record MemoryTiming(string Key, TimingGroup Group, int? Clocks, double? Nanoseconds = null, bool Derived = false);

public enum ProfileKind
{
    /// <summary>Profil standard JEDEC (celui que la carte mère utilise sans réglage).</summary>
    Jedec,

    /// <summary>Profil Intel XMP (2.0 en DDR4, 3.0 en DDR5).</summary>
    Xmp,

    /// <summary>Profil AMD EXPO (DDR5).</summary>
    Expo,
}

/// <summary>Un profil de la puce SPD : fréquence, timings et tensions annoncés par le fabricant de la barrette.</summary>
public sealed record SpdProfile(
    ProfileKind Kind,
    int Number,
    string? Version,
    string? Name,
    int SpeedMts,
    double TckNs,
    IReadOnlyList<MemoryTiming> Timings,
    double? Vdd,
    double? Vddq,
    double? Vpp)
{
    private static readonly string[] SummaryKeys = ["tCL", "tRCD", "tRP", "tRAS"];

    /// <summary>Somme de contrôle du profil (XMP 3.0 et EXPO) ; <c>null</c> quand le format n'en prévoit pas.</summary>
    public bool? ChecksumOk { get; init; }

    /// <summary>Valeurs de CL que le profil autorise (XMP 3.0) ; vide quand le format n'en donne pas la liste.</summary>
    public IReadOnlyList<int> AllowedCas { get; init; } = [];

    /// <summary>Latence réelle d'accès en nanosecondes (CL × durée d'un cycle) : le bon moyen de comparer deux kits.</summary>
    public double? TrueLatencyNs => Timings.FirstOrDefault(t => t.Key == "tCL")?.Clocks is { } cl ? cl * 2000.0 / SpeedMts : null;

    /// <summary>« CL-tRCD-tRP-tRAS », par exemple « 30-38-38-96 ».</summary>
    public string Summary => string.Join('-', SummaryKeys
        .Select(key => Timings.FirstOrDefault(t => t.Key == key)?.Clocks?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"));
}

/// <summary>
/// Contenu brut d'une puce SPD, lu par le pilote PawnIO, avec les noms de fabricants résolus par la bibliothèque de lecture.
/// <paramref name="FirstPageOnly"/> : seule la première page a pu être lue (DDR5, protection d'écriture du BIOS).
/// </summary>
public sealed record SpdImage(int Slot, byte[] Bytes, string? ModuleManufacturer = null, string? DramManufacturer = null, bool FirstPageOnly = false);

/// <summary>Une tension réglée. <paramref name="OrVolts"/> : l'autre sens possible du code lu, quand rien ne permet de trancher.</summary>
public sealed record SupplyRail(double Volts, double? OrVolts = null);

/// <summary>Tensions que le circuit d'alimentation d'une barrette DDR5 (PMIC) a pour consigne : puces, entrées-sorties, lignes de mots.</summary>
public sealed record ModuleSupply(SupplyRail Vdd, SupplyRail Vddq, SupplyRail Vpp);

/// <summary>Ce qui change d'une lecture à l'autre dans une barrette : sa température et ses tensions.</summary>
public sealed record ModuleState(double? TemperatureC, ModuleSupply? Supply);

/// <summary>Tout ce que la puce SPD d'une barrette dit d'elle-même.</summary>
public sealed record SpdModule
{
    public required int Slot { get; init; }

    /// <summary>« DDR4 » ou « DDR5 ».</summary>
    public required string MemoryType { get; init; }

    /// <summary>UDIMM, SO-DIMM, RDIMM, CUDIMM…</summary>
    public required string ModuleType { get; init; }

    public long CapacityBytes { get; init; }

    public int Ranks { get; init; }

    /// <summary>Largeur des puces (x4, x8, x16).</summary>
    public int DeviceWidth { get; init; }

    public int DieDensityGbit { get; init; }

    public int BankGroups { get; init; }

    public int BanksPerGroup { get; init; }

    public int RowBits { get; init; }

    public int ColumnBits { get; init; }

    /// <summary>Sous-canaux par barrette (2 en DDR5).</summary>
    public int SubChannels { get; init; } = 1;

    public bool Ecc { get; init; }

    public string PartNumber { get; init; } = string.Empty;

    public string? ModuleManufacturer { get; init; }

    public string? DramManufacturer { get; init; }

    public int? DramStepping { get; init; }

    public int? ManufacturedYear { get; init; }

    public int? ManufacturedWeek { get; init; }

    public string SpdRevision { get; init; } = string.Empty;

    /// <summary>Seul le début de la puce a pu être lu : capacité, rangs, référence et profils XMP ou EXPO sont inconnus.</summary>
    public bool FirstPageOnly { get; init; }

    /// <summary>Capacité à afficher.</summary>
    public string CapacityText => FirstPageOnly
        ? Localization.Texts.T("capacité inconnue")
        : Localization.Texts.T("{0:0.#} Go", CapacityBytes / (1024.0 * 1024 * 1024));

    /// <summary>Somme de contrôle de la zone de base : faux = lecture abîmée ou SPD modifiée, les valeurs sont alors douteuses.</summary>
    public bool ChecksumOk { get; init; }

    public bool HasThermalSensor { get; init; }

    /// <summary>Température au moment de la lecture, en °C ; <c>null</c> si elle n'a pas été lue (DDR5 seulement).</summary>
    public double? TemperatureC { get; init; }

    /// <summary>Tensions réglées dans le circuit d'alimentation de la barrette ; <c>null</c> si elles n'ont pas été lues (PMIC5100 seulement).</summary>
    public ModuleSupply? Supply { get; init; }

    /// <summary>Circuit d'alimentation embarqué (DDR5), par exemple « PMIC5100 ».</summary>
    public string? Pmic { get; init; }

    /// <summary>JEDEC d'abord, puis XMP et EXPO.</summary>
    public IReadOnlyList<SpdProfile> Profiles { get; init; } = [];

    /// <summary>Organisation lisible, par exemple « 2 rangs, puces x8 de 16 Gbit ».</summary>
    public string Organization => FirstPageOnly
        ? Localization.Texts.T("puces x{0} de {1} Gbit", DeviceWidth, DieDensityGbit)
        : Localization.Texts.T("{0} rang(s), puces x{1} de {2} Gbit", Ranks, DeviceWidth, DieDensityGbit);
}
