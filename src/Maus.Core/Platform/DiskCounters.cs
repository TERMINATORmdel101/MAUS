namespace Maus.Core.Platform;

/// <summary>
/// Compteurs que Windows tient pour un disque (<c>MSFT_StorageReliabilityCounter</c>, qui en donne le sens et les unités :
/// https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-storagereliabilitycounter). Une valeur que le disque ne donne pas
/// est <c>null</c>, y compris quand Windows écrit 0 ou le plus grand nombre à sa place.
/// </summary>
/// <param name="WearPercent">Part usée d'un SSD, 100 = limite estimée. Certains SSD comptent à l'envers, donc toujours dite avec cette réserve.
/// Jamais pour un disque dur, ni quand Windows écrit 0 : ce 0 veut souvent dire « non mesurée ».</param>
/// <param name="TemperatureMax">Limite de fonctionnement donnée par le fabricant, et non la plus haute température atteinte.</param>
internal sealed record DiskCounters(long? WearPercent, long? Temperature, long? TemperatureMax, long? ReadErrors, long? SlowestReadMs, long? PowerOnHours)
{
    /// <summary>Un disque lent ne doit pas priver l'audit de tout le reste : passé ce temps, les disques suivants ne sont pas demandés.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>Aucune mesure du disque lui-même : un temps de réponse seul est compté par Windows (clés USB, certains SSD SATA).</summary>
    public bool IsEmpty => WearPercent is null && Temperature is null && ReadErrors is null && PowerOnHours is null;

    /// <param name="hdd">Disque à plateaux : son usure n'existe pas, même écrite 0 %.</param>
    /// <param name="nvme">Demandé seulement quand son journal de santé ne se lit pas. Des pilotes rendent alors 60 °C, aucun maximum et 0 % d'usure pour un
    /// SSD qui dit autre chose lui-même (github.com/mammadow/predator-helper/pull/24, github.com/forderud/BatterySimulator/issues/9) : sans maximum, sa température n'est pas retenue.</param>
    public static DiskCounters From(CimRow row, bool hdd, bool nvme)
    {
        ArgumentNullException.ThrowIfNull(row);
        long? Read(string name, long unset, bool zeroIsRead = false) => row.GetInt64(name) is { } value && value < unset && (value > 0 || (value == 0 && zeroIsRead)) ? value : null;
        var limit = Read("TemperatureMax", byte.MaxValue);
        return new DiskCounters(
            hdd ? null : Read("Wear", byte.MaxValue),
            nvme && limit is null ? null : Read("Temperature", byte.MaxValue),
            limit,
            Read("ReadErrorsUncorrected", uint.MaxValue, zeroIsRead: true),
            Read("ReadLatencyMax", uint.MaxValue),
            Read("PowerOnHours", uint.MaxValue));
    }

    /// <summary>
    /// Les compteurs des disques demandés, par <c>DeviceId</c> ; un disque absent n'en a pas donné. La liste de tous les compteurs revient
    /// vide et sans erreur, même en administrateur (mesuré le 23/12/2026 ; pareil sous Windows Server 2025, voir windows_exporter,
    /// docs/collector.wmi.md) : seul un refus y répond. Il faut donc partir de chaque disque, comme Get-StorageReliabilityCounter ; cette
    /// question-là, sans droits administrateur, répond « rien » au lieu de refuser.
    /// </summary>
    /// <param name="listQuery">La question sur tous les compteurs, avec les colonnes voulues.</param>
    /// <param name="disks">Numéro et <c>MSFT_PhysicalDisk.ObjectId</c> des disques.</param>
    /// <exception cref="MausAccessDeniedException">Droits administrateur nécessaires.</exception>
    /// <exception cref="DataSourceUnavailableException">Compteurs absents de ce Windows.</exception>
    public static Dictionary<string, CimRow> Read(ICimReader cim, string listQuery, IEnumerable<(string DeviceId, string? ObjectId)> disks, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(cim);
        ArgumentNullException.ThrowIfNull(disks);
        clock ??= TimeProvider.System;
        var start = clock.GetTimestamp();
        var read = cim.Query(listQuery, CimScopes.Storage).GroupBy(r => r.GetString("DeviceId") ?? string.Empty, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var (id, objectId) in disks)
        {
            if (!string.IsNullOrEmpty(objectId) && !read.ContainsKey(id) && clock.GetElapsedTime(start) < Patience
                && cim.QueryOrEmpty(Query(objectId), CimScopes.Storage).FirstOrNull() is { } row)
            {
                read[id] = row;
            }
        }

        return read;
    }

    internal static string Query(string diskObjectId) =>
        "ASSOCIATORS OF {MSFT_PhysicalDisk.ObjectId=\"" + diskObjectId.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) +
        "\"} WHERE ResultClass = MSFT_StorageReliabilityCounter";
}
