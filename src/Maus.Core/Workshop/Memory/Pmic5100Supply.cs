namespace Maus.Core.Workshop.Memory;

/// <summary>
/// Tensions réglées dans le circuit d'alimentation (PMIC5100, JEDEC JESD301-2) d'une barrette DDR5 ordinaire. Registres et codes : ZenStates-Core
/// (Pmic5100.cs et Pmic5100Richtek.cs), relevé le 27/12/2026. Lectures seulement. ZenTimings montre en plus la tension mesurée : il faut pour
/// cela écrire dans le registre 0x30 du circuit, et MAUS n'y écrit jamais.
/// </summary>
internal static class Pmic5100Supply
{
    private const byte VddCode = 0x21;
    private const byte VddqCode = 0x25;
    private const byte VppCode = 0x27;
    private const byte RegulatorSettings = 0x2B;
    private const byte VendorBank = 0x3C;
    private const byte VendorCode = 0x3D;

    /// <summary>Au-delà, une consigne n'est pas crédible sur un PC : le code a donc son autre sens. Limites choisies par MAUS.</summary>
    private const double HighestVolts = 1.7;
    private const double LowestVolts = 1.0;

    /// <summary><c>null</c> si le circuit ne répond pas ou ne dit pas son fabricant. <paramref name="read"/> rend un octet, ou un nombre négatif.</summary>
    public static ModuleSupply? Read(Func<byte, int> read)
    {
        var (bank, vendor) = (read(VendorBank), read(VendorCode));
        if (bank is < 0 or 0xFF || vendor is <= 0 or 0xFF)
        {
            return null;
        }

        var (vdd, vddq, vpp) = (read(VddCode), read(VddqCode), read(VppCode));
        if (vdd is < 0 or > 0xFF || vddq is < 0 or > 0xFF || vpp is < 0 or > 0xFF)
        {
            return null;
        }

        // Richtek (0x8A, 0x8C) dit lui-même s'il est en mode haute tension ; aucun registre de la norme ne le dit pour les autres.
        bool? highVoltage = bank == 0x8A && vendor == 0x8C && read(RegulatorSettings) is >= 0 and var settings ? (settings & 0x30) != 0 : null;
        return new ModuleSupply(Rail(vdd, highVoltage), Rail(vddq, highVoltage), new SupplyRail(Round(1.5 + ((vpp >> 1) * 0.005))));
    }

    /// <summary>
    /// Un même code a deux sens : celui de la norme (bits 7 à 1, au plus 1,435 V) et celui du mode haute tension des barrettes à overclocker
    /// (l'octet entier). Quand les deux restent possibles, les deux sont rendus.
    /// </summary>
    internal static SupplyRail Rail(int code, bool? highVoltage)
    {
        var (standard, high) = (Round(0.8 + ((code >> 1) * 0.005)), Round(0.8 + (code * 0.005)));
        return highVoltage switch
        {
            true => new SupplyRail(high),
            false => new SupplyRail(standard),
            null when high > HighestVolts => new SupplyRail(standard),
            null when standard < LowestVolts => new SupplyRail(high),
            null => new SupplyRail(standard, high),
        };
    }

    private static double Round(double volts) => Math.Round(volts, 3);
}
