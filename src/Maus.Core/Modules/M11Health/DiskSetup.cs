using System.Globalization;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M11Health;

/// <summary>
/// Disques internes que Windows voit et que l'Explorateur ne montre pas : non initialisés, hors connexion, sans volume, sans lettre,
/// ou avec les seules partitions de démarrage ou de récupération.
/// Une information, jamais un écart : ce peut être voulu. Lecture seule, sans droits administrateur.
/// Sources, lues le 22/12/2026 : https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-disk et
/// https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-partition (valeurs),
/// https://learn.microsoft.com/en-us/windows-server/storage/disk-management/initialize-new-disks (un disque neuf n'apparaît pas dans
/// l'Explorateur ; l'initialiser efface tout).
/// </summary>
internal static class DiskSetup
{
    internal const string FindingId = "M11.disk-setup";

    internal const string DiskQuery = "SELECT Number, FriendlyName, PartitionStyle, IsOffline, OfflineReason, NumberOfPartitions, Size, BusType, IsBoot FROM MSFT_Disk";
    internal const string PartitionQuery = "SELECT DiskNumber, DriveLetter, GptType, MbrType, IsHidden, IsSystem, AccessPaths FROM MSFT_Partition";

    /// <summary>Bus d'un disque interne : ATA, RAID, SAS, SATA, NVMe. Ni USB, ni carte mémoire, ni Espaces de stockage.</summary>
    private static readonly long[] InternalBuses = [3, 8, 10, 11, 17];

    /// <summary>Disque virtuel rangé dans un fichier : signalé seulement s'il n'est pas initialisé, car un programme en ouvre souvent un sans lettre.</summary>
    private const long FileBackedVirtualBus = 15;

    private const string MicrosoftReserved = "e3c9e316-0b5c-4db8-817d-f92df00215ae";
    private const string BasicData = "ebd0a0a2-b9e5-4433-87c0-68b6b72699c7";

    /// <summary>Partition de démarrage EFI et partition de récupération : elles n'ont normalement pas de lettre.</summary>
    private static readonly string[] SystemPartitions = ["c12a7328-f81f-11d2-ba4b-00a0c93ec93b", "de94bba4-06d1-4d40-a16a-bfd50179d6ac"];

    /// <summary>Types MBR que Windows affiche : FAT12, FAT16, Huge, IFS, FAT32.</summary>
    private static readonly long[] WindowsMbrTypes = [1, 4, 6, 7, 12];

    /// <summary>Partition étendue MBR : elle ne fait que contenir des volumes (PARTITION_EXTENDED et PARTITION_XINT13_EXTENDED, winioctl.h du SDK Windows 10.0.26100).</summary>
    private static readonly long[] MbrContainerTypes = [5, 15];

    private enum Setup
    {
        /// <summary>
        /// Rien à en dire : le disque a une lettre, ou une disposition que MAUS ne reconnaît pas ou ne sait pas expliquer (autre système,
        /// disque dynamique, partition de données cachée, partition étendue sans volume lu).
        /// </summary>
        Nothing,
        NotRead,
        NotInitialized,
        NoVolume,
        NoLetter,
        StartupOnly,
        Offline,
        OfflineSameIdentifier,
        OfflineWriteFailures,
    }

    private enum PartitionKind
    {
        Unrecognized,
        Reserved,
        Startup,
        Hidden,
        Container,
        Ordinary,
        Reachable,
    }

    /// <summary>Le constat, ou <c>null</c> quand tous les disques lus n'appellent aucune explication.</summary>
    public static Finding? Detect(ICimReader cim)
    {
        var category = T("Stockage");
        var title = T("Disques que l'Explorateur ne montre pas");
        List<(CimRow Disk, Setup Setup)> disks;
        try
        {
            var rows = cim.Query(DiskQuery, CimScopes.Storage);
            if (rows.Count == 0)
            {
                return Finding.Unknown(FindingId, title, T("Windows n'a pas donné la liste des disques."), category);
            }

            var partitions = new Lazy<ILookup<long?, CimRow>?>(() => ReadPartitions(cim));
            disks = [.. rows.OrderBy(row => row.GetInt64("Number")).Select(row => (row, SetupOf(row, partitions)))];
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(FindingId, title, category);
        }
        catch (DataSourceUnavailableException)
        {
            return Finding.Unknown(FindingId, title, T("Windows n'a pas donné la liste des disques."), category);
        }

        var shown = disks.Where(d => d.Setup is not (Setup.Nothing or Setup.NotRead)).ToList();
        if (shown.Count == 0)
        {
            return disks.Any(d => d.Setup == Setup.NotRead)
                ? Finding.Unknown(FindingId, title, T("Windows n'a pas donné l'état ou les partitions d'un disque interne."), category)
                : null;
        }

        return new Finding
        {
            Id = FindingId,
            Title = title,
            Category = category,
            Status = FindingStatus.Info,
            Current = string.Join(" · ", shown.Select(d => Describe(d.Disk, d.Setup))),
            Explanation = T("Un disque interne peut être vu par Windows sans apparaître dans l'Explorateur : un disque neuf doit d'abord être préparé, un autre peut être hors connexion ou sans lettre. "
                + "Cela ne dit pas s'il est en bon état, ni s'il contient des fichiers. Ce peut être voulu, par exemple pour un autre système ou un disque chiffré par un autre logiciel. "
                + "MAUS ne prépare aucun disque, et ne montre ici que ceux que Windows voit.")
                + (disks.Any(d => d.Setup == Setup.NotRead) ? " " + T("Windows n'a pas donné l'état ou les partitions d'un disque interne.") : string.Empty),
            Advice = Advice([.. shown.Select(d => d.Setup)]),
        };
    }

    /// <summary>Une lecture refusée ne cache pas les disques que <c>MSFT_Disk</c> suffit à décrire.</summary>
    private static ILookup<long?, CimRow>? ReadPartitions(ICimReader cim)
    {
        try
        {
            return cim.Query(PartitionQuery, CimScopes.Storage).ToLookup(row => row.GetInt64("DiskNumber"));
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            return null;
        }
    }

    private static Setup SetupOf(CimRow disk, Lazy<ILookup<long?, CimRow>?> partitions)
    {
        var bus = disk.GetInt64("BusType");
        var virtualDisk = bus == FileBackedVirtualBus;
        if (!(virtualDisk || InternalBuses.Contains(bus ?? 0)) || disk.GetInt64("Size") is not > 0 || disk.GetBool("IsBoot") == true)
        {
            return Setup.Nothing;
        }

        if (disk.GetInt64("Number") is not { } number || disk.GetBool("IsOffline") is not { } offline)
        {
            return Setup.NotRead;
        }

        // Hors connexion, Windows ne lit pas la table des partitions : ce cas passe avant les autres.
        if (offline)
        {
            return virtualDisk ? Setup.Nothing : OfflineSetup(disk.GetInt64("OfflineReason"));
        }

        if (disk.GetInt64("PartitionStyle") is not { } style || disk.GetInt64("NumberOfPartitions") is not { } count)
        {
            return Setup.NotRead;
        }

        // PartitionStyle 0 ne veut dire que « inconnu » : il faut aussi qu'aucune partition ne soit comptée.
        if (style == 0 && count == 0)
        {
            return Setup.NotInitialized;
        }

        if (virtualDisk)
        {
            return Setup.Nothing;
        }

        if (count == 0)
        {
            return Setup.NoVolume;
        }

        if (partitions.Value is not { } read || read[number].Count() < count)
        {
            return Setup.NotRead;
        }

        var kinds = read[number].Select(KindOf).ToHashSet();
        return kinds.Contains(PartitionKind.Reachable) || kinds.Contains(PartitionKind.Unrecognized) ? Setup.Nothing
            : kinds.Contains(PartitionKind.Ordinary) ? Setup.NoLetter
            : kinds.SetEquals([PartitionKind.Reserved]) ? Setup.NoVolume
            : kinds.Contains(PartitionKind.Startup) && kinds.IsSubsetOf([PartitionKind.Startup, PartitionKind.Reserved]) ? Setup.StartupOnly
            : Setup.Nothing;
    }

    /// <summary>Valeurs de <c>MSFT_Disk.OfflineReason</c>. Accès multiples (2) et instantané (3) : état normal, rien à en dire.</summary>
    private static Setup OfflineSetup(long? reason) => reason switch
    {
        2 or 3 => Setup.Nothing,
        4 => Setup.OfflineSameIdentifier,
        6 => Setup.OfflineWriteFailures,
        _ => Setup.Offline,
    };

    private static PartitionKind KindOf(CimRow partition)
    {
        // Un dossier monté est aussi un accès ; « \\?\Volume{…}\ » n'est que le nom interne du volume.
        if (HealthParsers.DriveLetterOf(partition["DriveLetter"]) is not null
            || (partition["AccessPaths"] is IEnumerable<string> paths && paths.Any(p => !p.StartsWith(@"\\?\", StringComparison.Ordinal))))
        {
            return PartitionKind.Reachable;
        }

        var gpt = partition.GetString("GptType")?.Trim('{', '}');
        bool Is(string type) => string.Equals(gpt, type, StringComparison.OrdinalIgnoreCase);
        if (Is(MicrosoftReserved))
        {
            return PartitionKind.Reserved;
        }

        if (SystemPartitions.Any(Is))
        {
            return PartitionKind.Startup;
        }

        var mbr = partition.GetInt64("MbrType") ?? 0;
        if (MbrContainerTypes.Contains(mbr))
        {
            return PartitionKind.Container;
        }

        if (!Is(BasicData) && !WindowsMbrTypes.Contains(mbr))
        {
            return PartitionKind.Unrecognized;
        }

        // « Réservé au système » d'un disque MBR : un type ordinaire, que seul IsSystem distingue.
        return partition.GetBool("IsSystem") == true ? PartitionKind.Startup
            : partition.GetBool("IsHidden") == true ? PartitionKind.Hidden
            : PartitionKind.Ordinary;
    }

    private static string Describe(CimRow disk, Setup setup) => T("{0} ({1}, disque {2} dans Gestion des disques) : {3}",
        disk.GetString("FriendlyName")?.Trim() is { Length: > 0 } name ? name : T("sans nom"),
        HealthParsers.FormatGigabytes(disk.GetInt64("Size") ?? 0),
        disk.GetInt64("Number")?.ToString(CultureInfo.InvariantCulture),
        setup switch
        {
            Setup.NotInitialized => T("non initialisé, ou contenu que Windows ne reconnaît pas"),
            Setup.NoVolume => T("aucun volume créé"),
            Setup.NoLetter => T("aucune lettre de lecteur"),
            Setup.StartupOnly => T("seulement des partitions de démarrage ou de récupération"),
            Setup.OfflineSameIdentifier => T("hors connexion, même identifiant qu'un autre disque"),
            Setup.OfflineWriteFailures => T("hors connexion après des échecs d'écriture"),
            _ => T("hors connexion"),
        });

    /// <summary>L'avertissement passe toujours avant le chemin de Windows.</summary>
    private static string Advice(HashSet<Setup> setups)
    {
        var advice = T("Attention : initialiser ou formater un disque efface tout ce qu'il contient. S'il a déjà servi, ne faites ni l'un ni l'autre : récupérez d'abord vos fichiers.")
            + T(" Pour voir ce disque dans Windows : clic droit sur le bouton Démarrer, puis Gestion des disques.");
        if (setups.Contains(Setup.NotInitialized))
        {
            // La fenêtre d'initialisation peut s'ouvrir d'elle-même avec la Gestion des disques :
            // https://learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-server-2008-R2-and-2008/cc771486(v=ws.10) (lu le 22/12/2026).
            advice += T(" Si Windows propose d'initialiser le disque dès l'ouverture de cette fenêtre et que ce disque a déjà servi, cliquez sur Annuler.");
        }

        if (setups.Contains(Setup.NotInitialized) || setups.Contains(Setup.NoVolume))
        {
            advice += T(" Un disque neuf s'y initialise si ce n'est pas fait, puis il faut y créer un volume et lui donner une lettre.");
        }

        if (setups.Contains(Setup.NoLetter))
        {
            advice += T(" Un disque déjà préparé peut y recevoir une lettre, sans rien formater. Si elle a été retirée exprès, ne changez rien. Si Windows propose de formater, refusez tant que vos fichiers comptent.");
        }

        if (setups.Contains(Setup.StartupOnly))
        {
            advice += T(" Des partitions de démarrage ou de récupération peuvent servir à un Windows installé sur un autre disque : ne les effacez pas.");
        }

        if (setups.Contains(Setup.Offline) || setups.Contains(Setup.OfflineSameIdentifier) || setups.Contains(Setup.OfflineWriteFailures))
        {
            advice += T(" Un disque hors connexion peut y être remis en ligne par un clic droit sur son numéro, sans l'initialiser. S'il a été mis hors connexion exprès, laissez-le ainsi.");
        }

        if (setups.Contains(Setup.OfflineSameIdentifier))
        {
            // https://learn.microsoft.com/en-us/archive/blogs/markrussinovich/fixing-disk-signature-collisions (lu le 22/12/2026).
            advice += T(" Un disque qui a le même identifiant qu'un autre peut en être la copie (clonage). Le remettre en ligne change cet identifiant : un Windows copié dessus peut alors ne plus démarrer.");
        }

        if (setups.Contains(Setup.OfflineWriteFailures))
        {
            advice += T(" Après des échecs d'écriture, le disque est peut-être abîmé : s'il revient en ligne, copiez d'abord vos fichiers ailleurs.");
        }

        return advice;
    }
}
