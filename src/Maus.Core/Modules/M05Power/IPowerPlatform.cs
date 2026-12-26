using System.Buffers.Binary;

namespace Maus.Core.Modules.M05Power;

/// <summary>Accès en lecture seule aux API d'alimentation de Windows (powrprof.dll, kernel32.dll). Aucune fonction « Set » n'est exposée.</summary>
internal interface IPowerPlatform
{
    /// <summary>GUID du mode de gestion actif (<c>PowerGetActiveScheme</c>), ou <c>null</c> si l'appel échoue.</summary>
    Guid? GetActiveScheme();

    /// <summary>Capacités d'alimentation (<c>CallNtPowerInformation(SystemPowerCapabilities)</c>), ou <c>null</c> si l'appel échoue.</summary>
    PowerCapabilities? GetCapabilities();

    /// <summary>
    /// Mode effectif signalé par <c>PowerRegisterForEffectivePowerModeNotifications</c> (Mode Jeu compris),
    /// ou <c>null</c> si l'API est indisponible ou ne répond pas à temps.
    /// </summary>
    Task<EffectivePowerMode?> GetEffectivePowerModeAsync(TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>Le PC est-il branché (<c>GetSystemPowerStatus</c>) ? Un PC sans batterie l'est toujours ; <c>null</c> si Windows ne le dit pas.</summary>
    bool? IsPluggedIn();

    /// <summary>
    /// L'économiseur d'énergie est-il actif (<see cref="EnergySaver"/>) ? <c>null</c> si Windows ne répond pas à temps, ou pas clairement. À ne
    /// demander qu'à partir de la 24H2 : un réglage que Windows ne connaît pas est accepté, puis reste sans réponse (constaté, pas documenté).
    /// </summary>
    bool? IsEnergySaverOn(TimeSpan timeout);

    /// <summary>Nombre de classes d'efficacité distinctes parmi les cœurs ; plus d'une signale un processeur hybride. <c>null</c> si l'appel échoue.</summary>
    int? GetEfficiencyClassCount();

    /// <summary>
    /// Noms des appareils présents que Windows laisse réveiller le PC (<c>DevicePowerEnumDevices</c>, la liste de
    /// « powercfg /devicequery wake_armed » : mêmes noms, et sans droits administrateur), ou <c>null</c> si l'appel échoue.
    /// </summary>
    IReadOnlyList<string>? GetWakeArmedDevices();
}

/// <summary>Valeurs de <c>EFFECTIVE_POWER_MODE</c> (version 2 de l'API).</summary>
internal enum EffectivePowerMode
{
    BatterySaver = 0,
    BetterBattery = 1,
    Balanced = 2,
    HighPerformance = 3,
    MaxPerformance = 4,
    GameMode = 5,
    MixedReality = 6,
}

/// <summary>
/// Le réglage qui dit si l'économiseur d'énergie de Windows 11 24H2 et plus est actif (Microsoft Learn, « Power Setting GUIDs » et « What's new
/// in Windows 11, version 24H2 », lus le 26/12/2026). Deux autres lectures ne suffisent pas : <c>SystemStatusFlag</c> (« SYSTEM_POWER_STATUS »)
/// ne parle que de l'ancien économiseur de batterie, et le mode effectif donne la même valeur à l'économiseur standard et à « Meilleure
/// efficacité énergétique » (« EFFECTIVE_POWER_MODE »).
/// </summary>
internal static class EnergySaver
{
    /// <summary><c>GUID_ENERGY_SAVER_STATUS</c> (winnt.h).</summary>
    public static readonly Guid Status = new("550e8400-e29b-41d4-a716-446655440000");

    /// <summary>
    /// Lit un <c>POWERBROADCAST_SETTING</c> (winuser.h) : réglage à +0, taille à +16, valeur à +20. Valeurs d'<c>ENERGY_SAVER_STATUS</c> (winnt.h) :
    /// 0 éteint, 1 standard (économiser si l'effet sur l'usage est minime), 2 économies maximales (partout où c'est possible). Toute autre
    /// réponse ne dit rien : <c>null</c>.
    /// </summary>
    public static bool? Parse(ReadOnlySpan<byte> setting) =>
        setting.Length != 24 || new Guid(setting[..16]) != Status || BinaryPrimitives.ReadUInt32LittleEndian(setting[16..]) != sizeof(uint)
            ? null
            : BinaryPrimitives.ReadUInt32LittleEndian(setting[20..]) switch
            {
                0 => false,
                1 or 2 => true,
                _ => null,
            };
}

/// <summary>Champs utiles de <c>SYSTEM_POWER_CAPABILITIES</c>.</summary>
internal sealed record PowerCapabilities(
    bool SystemS3,
    bool HiberFilePresent,
    bool UpsPresent,
    bool AoAc,
    bool BatteriesAreShortTerm)
{
    /// <summary>Taille de <c>SYSTEM_POWER_CAPABILITIES</c> en octets.</summary>
    public const int NativeSize = 76;

    /// <summary>
    /// Lit la structure native octet par octet (winnt.h, Windows 10 et plus) :
    /// SystemS3 5, HiberFilePresent 8, UpsPresent 12, AoAc 20, BatteriesAreShortTerm 31.
    /// </summary>
    public static PowerCapabilities? Parse(ReadOnlySpan<byte> buffer) =>
        buffer.Length < 32
            ? null
            : new PowerCapabilities(
                SystemS3: buffer[5] != 0,
                HiberFilePresent: buffer[8] != 0,
                UpsPresent: buffer[12] != 0,
                AoAc: buffer[20] != 0,
                BatteriesAreShortTerm: buffer[31] != 0);
}

internal static class ProcessorTopology
{
    private const int RelationProcessorCore = 0;

    /// <summary>
    /// Compte les classes d'efficacité distinctes dans un tampon <c>SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX</c>
    /// (Relationship à +0, Size à +4, puis <c>PROCESSOR_RELATIONSHIP</c> : Flags à +8, EfficiencyClass à +9).
    /// </summary>
    public static int CountEfficiencyClasses(ReadOnlySpan<byte> buffer)
    {
        var classes = new HashSet<byte>();
        var offset = 0;
        while (offset + 10 <= buffer.Length)
        {
            var relationship = BinaryPrimitives.ReadInt32LittleEndian(buffer[offset..]);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(buffer[(offset + 4)..]);
            if (relationship == RelationProcessorCore)
            {
                classes.Add(buffer[offset + 9]);
            }

            if (size == 0 || size > buffer.Length - offset)
            {
                break;
            }

            offset += (int)size;
        }

        return classes.Count;
    }
}
