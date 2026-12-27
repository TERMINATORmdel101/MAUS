namespace Maus.Core.Workshop.Memory;

/// <summary>
/// Capteur de température d'une barrette DDR5, dans le concentrateur SPD (JEDEC SPD5118). Registres et calcul : ZenStates-Core
/// (Spd5118Registers.cs), relevé le 27/12/2026. Lectures seulement : MAUS ne touche ni aux alertes ni aux limites du capteur.
/// </summary>
internal static class SpdHubTemperature
{
    private const byte TypeHigh = 0;
    private const byte TypeLow = 1;
    private const byte Capability = 5;
    private const byte SensorConfiguration = 26;
    private const byte Low = 49;
    private const byte High = 50;

    /// <summary>La puce se présente comme un concentrateur SPD DDR5 (registres MR0 et MR1).</summary>
    public static bool IsHub(Func<byte, int> read) => read(TypeHigh) == 0x51 && read(TypeLow) == 0x18;

    /// <summary>
    /// °C, par pas de 0,25 ; <c>null</c> si la puce n'est pas un concentrateur DDR5, n'a pas de capteur, l'a arrêté, ne répond pas ou donne une
    /// valeur impossible. <paramref name="read"/> rend l'octet d'un registre, ou un nombre négatif en cas d'échec.
    /// </summary>
    public static double? Read(Func<byte, int> read)
    {
        if (!IsHub(read)
            || read(Capability) is not (>= 0 and var capability) || (capability & 0x02) == 0
            || read(SensorConfiguration) is not (>= 0 and var configuration) || (configuration & 0x01) != 0)
        {
            return null;
        }

        // La valeur tient sur deux octets, lus l'un après l'autre : si le premier change entre-temps, elle est relue une fois.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var (high, low) = (read(High), read(Low));
            if (high is < 0 or > 0xFF || low is < 0 or > 0xFF)
            {
                return null;
            }

            if (read(High) == high)
            {
                return ToCelsius((high << 8) | low);
            }
        }

        return null;
    }

    /// <summary>Bits 12 à 2 : un nombre signé de quarts de degré.</summary>
    internal static double? ToCelsius(int raw)
    {
        var quarters = (raw >> 2) & 0x7FF;
        var celsius = (quarters >= 0x400 ? quarters - 0x800 : quarters) * 0.25;
        return celsius is >= -40 and <= 125 ? celsius : null;
    }
}
