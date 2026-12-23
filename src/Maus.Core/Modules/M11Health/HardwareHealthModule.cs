using System.Globalization;
using Maus.Core.Fixes;
using Maus.Core.Platform;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M11Health;

/// <summary>
/// Module 11 — Santé du matériel. En V0.1, lecture passive uniquement : santé et usure des disques, TRIM,
/// espace libre, type du disque système, débit mémoire théorique et bridage signalé par le firmware.
/// Les tests actifs (processeur, mémoire, mémoire vidéo, disque) sont dans l'Atelier (Workshop).
/// </summary>
public sealed class HardwareHealthModule : IAuditModule
{
    internal const string DiskQuery = "SELECT DeviceId, ObjectId, FriendlyName, MediaType, BusType, HealthStatus, Size, SpindleSpeed FROM MSFT_PhysicalDisk";
    internal const string ReliabilityQuery = "SELECT DeviceId, Wear, Temperature, TemperatureMax, ReadErrorsUncorrected, ReadLatencyMax, PowerOnHours FROM MSFT_StorageReliabilityCounter";
    internal const string PartitionQuery = "SELECT DiskNumber, DriveLetter FROM MSFT_Partition";
    internal const string MemoryQuery = "SELECT Capacity, ConfiguredClockSpeed, Speed, DeviceLocator, BankLabel, SMBIOSMemoryType FROM Win32_PhysicalMemory";
    internal const string ProcessorPowerProvider = "Microsoft-Windows-Kernel-Processor-Power";

    private static string StorageCategory => T("Stockage");
    private static string MemoryCategory => T("Mémoire");
    private static string ProcessorCategory => T("Processeur");
    private static string BenchmarkCategory => T("Mini-benchmark");

    /// <summary>Usure d'un SSD à partir de laquelle MAUS en dit un mot : une information seulement (seuil maison, annoncé par ThresholdNotes).</summary>
    internal const int WearNoticePercent = 80;

    internal const double FreeSpaceWarningRatio = 0.15;

    /// <summary>Constats que « Pourquoi mon PC est lent ? » reprend (<see cref="Simple.SlowPcAnswer"/>).</summary>
    internal const string SystemDiskId = "M11.system-disk";
    internal const string FreeSpaceId = "M11.free-space";

    /// <summary>Lecture la plus lente au-delà de laquelle MAUS en dit un mot : une information seulement. Valeur donnée par Microsoft pour
    /// <c>ReadLatencyMax</c> : au-delà, cela « peut indiquer un problème » du disque ou de son contrôleur (lu le 22/12/2026,
    /// https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-storagereliabilitycounter).</summary>
    internal const long ReadLatencyProblemMs = 10_000;
    internal const int FirmwareThrottlingEventId = 37;
    internal const int FirmwareThrottlingDays = 30;

    /// <summary>Page « Recommandations de nettoyage » du Stockage (Microsoft Learn, « Launch Windows Settings »).</summary>
    internal const string CleanupRecommendationsPage = "ms-settings:storagerecommendations";

    internal static readonly string[] TrimArguments = ["behavior", "query", "DisableDeleteNotify"];

    /// <summary>Bus NVMe dans <c>MSFT_PhysicalDisk.BusType</c>.</summary>
    private const long NvmeBus = 17;

    /// <summary>RAID et Espaces de stockage, même source.</summary>
    private const long RaidBus = 8;
    private const long StorageSpacesBus = 16;

    /// <summary>Alerte NVMe « sauvegarde de la mémoire volatile en panne », dans la situation gardée par une marque « voulu ».</summary>
    private const string BackupCode = "backup";

    private readonly INvmeHealthReader _nvme;
    private readonly TimeProvider? _clock;

    public HardwareHealthModule()
        : this(new WindowsNvmeHealthReader())
    {
    }

    /// <param name="nvme">Journal de santé des SSD NVMe.</param>
    /// <param name="clock">Horloge du temps laissé aux disques ; par défaut, celle du PC.</param>
    internal HardwareHealthModule(INvmeHealthReader nvme, TimeProvider? clock = null)
    {
        _nvme = nvme;
        _clock = clock;
    }

    public string Id => "M11";

    public string Title => T("Santé du matériel");

    public int Order => 110;

    public async Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var findings = new List<Finding>();
        var systemLetter = SystemDriveLetter(context.Registry);

        var disks = ReadDisks(context.Cim, findings);
        if (disks is not null)
        {
            findings.Add(DetectSystemDisk(context.Cim, disks, systemLetter));
            findings.AddRange(disks.Select(DetectDiskHealth));
            // Un SSD NVMe dont le journal de santé a été lu n'a pas besoin des compteurs de Windows : le journal en dit plus, et l'usure n'a
            // ainsi qu'un verdict, celui du disque.
            var nvme = disks.Where(d => d.BusType == NvmeBus).Select(d => (Disk: d, Finding: DetectNvmeHealth(d))).Where(x => x.Finding is not null).ToList();
            var counted = disks.Except(nvme.Select(x => x.Disk)).ToList();
            if (counted.Count > 0)
            {
                findings.AddRange(DetectReliability(context.Cim, counted));
            }

            findings.AddRange(nvme.Select(x => x.Finding!));
            if (DiskSetup.Detect(context.Cim) is { } setup)
            {
                findings.Add(setup);
            }
        }

        findings.Add(await DetectTrimAsync(context.Commands, disks, cancellationToken).ConfigureAwait(false));
        findings.Add(DetectFreeSpace(context.Files, systemLetter));
        findings.Add(DetectMemoryBandwidth(context.Cim, context.Hardware.Cpu));
        findings.Add(DetectFirmwareThrottling(context));
        findings.Add(BenchmarkNotice());

        // Les constats les plus graves d'abord ; l'ordre de lecture est conservé à gravité égale.
        return findings.OrderByDescending(f => f.Status.Rank()).ToList();
    }

    private static char SystemDriveLetter(IRegistryReader registry)
    {
        try
        {
            var root = registry.GetString(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "SystemRoot");
            return HealthParsers.DriveLetterOf(root) ?? 'C';
        }
        catch (MausAccessDeniedException)
        {
            return 'C';
        }
    }

    private static PhysicalDiskInfo Disk(CimRow row, string name) => new(
        row.GetString("DeviceId") ?? "?",
        name,
        row.GetInt64("MediaType") ?? 0,
        row.GetInt64("BusType") ?? 0,
        row.GetInt64("HealthStatus"),
        row.GetInt64("Size"),
        row.GetInt64("SpindleSpeed"))
    {
        ObjectId = row.GetString("ObjectId"),
    };

    private static List<PhysicalDiskInfo>? ReadDisks(ICimReader cim, List<Finding> findings)
    {
        const string id = "M11.disks";
        var title = T("Santé des disques");
        try
        {
            var disks = cim.Query(DiskQuery, CimScopes.Storage)
                .Select(row => row.GetString("FriendlyName")?.Trim() is { Length: > 0 } name
                    ? Disk(row, name)
                    : Disk(row, T("sans nom")) with { Unnamed = true })
                .OrderBy(d => d.DeviceId, StringComparer.Ordinal)
                .ToList();
            if (disks.Count == 0)
            {
                findings.Add(Finding.Unknown(id, title, T("Aucun disque physique n'a été renvoyé par Windows."), StorageCategory));
                return null;
            }

            return WithMarks(cim, disks);
        }
        catch (MausAccessDeniedException)
        {
            findings.Add(Finding.AdminRequired(id, title, StorageCategory));
        }
        catch (DataSourceUnavailableException)
        {
            findings.Add(Finding.Unknown(id, title, T("L'inventaire des disques (Storage Management) est indisponible sur ce PC."), StorageCategory));
        }

        return null;
    }

    /// <summary>
    /// Deux disques du même nom : leur numéro et leurs lecteurs disent lequel est lequel. Le numéro n'est celui de Gestion des disques et les
    /// lettres ne sont celles du disque que si une partition le confirme ; jamais pour un RAID ou des Espaces de stockage, où Windows montre
    /// un disque réuni.
    /// </summary>
    private static List<PhysicalDiskInfo> WithMarks(ICimReader cim, List<PhysicalDiskInfo> disks)
    {
        var repeated = disks.GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (repeated.Count == 0)
        {
            return disks;
        }

        ILookup<string, char?>? partitions = null;
        try
        {
            partitions = cim.Query(PartitionQuery, CimScopes.Storage)
                .ToLookup(row => row.GetInt64("DiskNumber")?.ToString(CultureInfo.InvariantCulture) ?? string.Empty, row => HealthParsers.DriveLetterOf(row["DriveLetter"]));
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            // Le numéro seul distingue déjà les disques.
        }

        return [.. disks.Select(d => repeated.Contains(d.Name) && d.DeviceId != "?" ? d with { Mark = MarkOf(d, partitions) } : d)];
    }

    private static string MarkOf(PhysicalDiskInfo disk, ILookup<string, char?>? partitions)
    {
        if (disk.BusType is RaidBus or StorageSpacesBus || partitions is null || !partitions.Contains(disk.DeviceId))
        {
            return T("disque {0}", disk.DeviceId);
        }

        var letters = partitions[disk.DeviceId].OfType<char>().Distinct().Order().Select(letter => letter + ":").ToList();
        return letters.Count switch
        {
            0 => T("disque {0} dans Gestion des disques", disk.DeviceId),
            1 => T("disque {0}, lecteur {1}", disk.DeviceId, letters[0]),
            _ => T("disque {0}, lecteurs {1}", disk.DeviceId, string.Join(", ", letters.SkipLast(1)) + T(" et ") + letters[^1]),
        };
    }

    /// <summary>Le disque qui porte la lettre du dossier Windows : sur un disque dur, tout le système ralentit.</summary>
    private static Finding DetectSystemDisk(ICimReader cim, IReadOnlyList<PhysicalDiskInfo> disks, char systemLetter)
    {
        const string id = SystemDiskId;
        var title = T("Type du disque de Windows");
        PhysicalDiskInfo? disk;
        try
        {
            var diskNumber = cim.Query(PartitionQuery, CimScopes.Storage)
                .Where(row => HealthParsers.DriveLetterOf(row["DriveLetter"]) == systemLetter)
                .Select(row => row.GetInt64("DiskNumber"))
                .FirstOrDefault(n => n is not null);
            disk = diskNumber is null
                ? null
                : disks.FirstOrDefault(d => d.DeviceId == diskNumber.Value.ToString(CultureInfo.InvariantCulture));
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, StorageCategory);
        }
        catch (DataSourceUnavailableException)
        {
            disk = null;
        }

        if (disk is null || (!disk.IsHdd && !disk.IsSsd))
        {
            return Finding.Unknown(id, title, T("Impossible de relier le lecteur {0}: à un disque physique de type connu.", systemLetter), StorageCategory);
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = StorageCategory,
            Status = disk.IsHdd ? FindingStatusExtensions.ForDeviation(Severity.Medium) : FindingStatus.Ok,
            Severity = Severity.Medium,
            Current = $"{disk.MediaLabel} ({disk.Name})",
            ShortCurrent = disk.MediaLabel,
            Expected = "SSD",
            Explanation = T("Le lecteur {0}: contient Windows. Sur un disque dur, le démarrage, les mises à jour et l'ouverture des applications "
                + "sont plusieurs fois plus lents que sur un SSD.", systemLetter),
            Advice = disk.IsHdd
                ? T("Passer Windows sur un SSD est l'amélioration la plus visible sur un PC ancien. Un SSD SATA ou NVMe d'entrée de gamme suffit ; "
                    + "le clonage du disque se fait avec l'outil fourni par le fabricant du SSD.")
                : null,
        };
    }

    private static Finding DetectDiskHealth(PhysicalDiskInfo disk)
    {
        var id = $"M11.disk-{Slug(disk.DeviceId)}-health";
        var title = T("Santé du disque {0}", disk.TitleName);
        var size = disk.SizeBytes is > 0 ? $" · {HealthParsers.FormatGigabytes(disk.SizeBytes.Value)}" : string.Empty;
        var bus = disk.MediaLabel.Contains(disk.BusLabel, StringComparison.Ordinal) ? string.Empty : $" ({disk.BusLabel})";
        var (status, label, advice) = disk.HealthStatus switch
        {
            0 when disk.MayBeHdd => (FindingStatus.Ok, T("sain selon Windows (secteurs réalloués et en attente non lus)"), (string?)null),
            0 => (FindingStatus.Ok, T("sain"), null),
            1 => (FindingStatus.Warning, T("avertissement"),
                T("Sauvegardez vos données importantes dès maintenant et surveillez ce disque : Windows y a détecté un début d'anomalie.")),
            2 => (FindingStatus.Problem, T("défaillant"),
                T("Sauvegardez immédiatement vos données : Windows considère ce disque comme défaillant. Prévoyez son remplacement.")),
            _ => (FindingStatus.Unknown, T("état non communiqué"), null),
        };

        var current = $"{label} · {disk.MediaLabel}{bus}{size}";
        return new Finding
        {
            Id = id,
            Title = title,
            Category = StorageCategory,
            Status = status,
            Severity = disk.HealthStatus switch { 1 => Severity.Medium, 2 => Severity.Critical, _ => Severity.High },
            Current = current,

            // Ces trois mots s'écrivaient en français dans toutes les langues : une marque « voulu » posée alors tient toujours.
            FormerCurrent = current.Replace(T("SSD NVMe"), "SSD NVMe", StringComparison.Ordinal).Replace(T("SSD SATA"), "SSD SATA", StringComparison.Ordinal)
                .Replace(T("carte SD"), "carte SD", StringComparison.Ordinal),
            MeasuredItem = disk.MeasuredItem,
            MeasuredLabel = disk.MeasuredLabel,
            Expected = T("sain"),
            Explanation = T("État de santé global que Windows attribue au disque d'après ses propres diagnostics (SMART). "
                + "Un disque en avertissement ou défaillant peut perdre des données à tout moment.")
                + (disk.IsHdd
                    ? T(" Sur un disque dur, MAUS ne lit pas le nombre de secteurs réalloués ou en attente (des zones abîmées que le disque a remplacées ou qu'il surveille) : "
                        + "il peut y en avoir alors que Windows dit encore le disque sain.")
                    : disk.MayBeHdd
                        ? T(" Si c'est un disque dur, MAUS ne lit pas le nombre de secteurs réalloués ou en attente (des zones abîmées que le disque a remplacées ou qu'il surveille) : "
                            + "il peut y en avoir alors que Windows dit encore le disque sain.")
                        : string.Empty),
            Reason = status == FindingStatus.Unknown ? T("Windows ne communique pas l'état de ce disque : MAUS ne peut pas dire s'il va bien.") : null,
            Advice = advice,
        };
    }

    /// <summary>
    /// Journal de santé NVMe, tel que le disque le déclare : avertissements critiques et seuil de réserve viennent du disque
    /// (spécification NVMe, structure NVME_HEALTH_INFO_LOG de Microsoft Learn). MAUS n'ajoute qu'un seuil : une erreur de données non
    /// corrigée est à surveiller (voir ThresholdNotes). Rien si le journal n'est pas accessible (pilote du fabricant, boîtier USB,
    /// RAID) : l'état global du disque reste affiché.
    /// </summary>
    private Finding? DetectNvmeHealth(PhysicalDiskInfo disk)
    {
        if (!int.TryParse(disk.DeviceId, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        NvmeHealthLog? log;
        try
        {
            log = _nvme.Read(number);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            log = null;
        }

        if (log is null)
        {
            return null;
        }

        var alerts = new List<string>();
        var codes = new List<string>();
        if (log.ReadOnly)
        {
            alerts.Add(T("passé en lecture seule"));
            codes.Add("read-only");
        }

        if (log.ReliabilityDegraded)
        {
            alerts.Add(T("fiabilité dégradée"));
            codes.Add("degraded");
        }

        if (log.SpareBelowThreshold || log.AvailableSpare < log.AvailableSpareThreshold)
        {
            alerts.Add(T("réserve sous le seuil du fabricant"));
            codes.Add("spare " + log.AvailableSpare.ToString(CultureInfo.InvariantCulture));
        }

        if (log.BackupDeviceFailed)
        {
            alerts.Add(T("sauvegarde de la mémoire volatile en panne"));
            codes.Add(BackupCode);
        }

        var temperatureOnly = alerts.Count == 0 && log.TemperatureAlert;
        var status = alerts.Count > 0
            ? FindingStatus.Problem
            : temperatureOnly || log.MediaErrors > 0
                ? FindingStatus.Warning
                : log.PercentageUsed >= 100 ? FindingStatus.Info : FindingStatus.Ok;

        var current = T("réserve {0} % (seuil du fabricant {1} %) · usure estimée {2} % · {3} h d'utilisation · {4:0.##} To écrits · {5} erreur(s) de données non corrigée(s)",
            log.AvailableSpare, log.AvailableSpareThreshold, log.PercentageUsed, log.PowerOnHours, log.TerabytesWritten, log.MediaErrors);
        if (alerts.Count > 0)
        {
            current = T("alerte du disque : {0}", string.Join(", ", alerts)) + " · " + current;
        }
        else if (temperatureOnly)
        {
            current = T("alerte de température du disque") + " · " + current;
        }

        var advice = new List<string>();
        if (status == FindingStatus.Problem)
        {
            advice.Add(T("Sauvegardez vos données tout de suite : le disque lui-même signale un état critique. Prévoyez son remplacement (garantie du fabricant)."));
        }
        else
        {
            if (log.MediaErrors > 0)
            {
                advice.Add(T("Des erreurs de données non corrigées ont déjà eu lieu : gardez une sauvegarde à jour et surveillez si ce nombre augmente."));
            }

            if (temperatureOnly)
            {
                advice.Add(T("Le disque signale une température hors de ses seuils : vérifiez sa ventilation (dissipateur de la carte mère, flux d'air du boîtier)."));
            }

            if (advice.Count == 0 && log.PercentageUsed >= 100)
            {
                advice.Add(T("L'endurance garantie par le fabricant est atteinte : ce n'est pas une panne, mais gardez une sauvegarde à jour."));
            }
        }

        // La sauvegarde de la mémoire volatile ne concerne que les SSD qui ont ce dispositif (Microsoft Learn, NVME_HEALTH_INFO_LOG) :
        // sa panne ne dit pas que le disque lui-même lâche.
        var failing = codes.Any(code => code != BackupCode);

        return new Finding
        {
            Id = $"M11.disk-{Slug(disk.DeviceId)}-nvme",
            Title = T("Journal de santé NVMe : {0}", disk.TitleName),
            Category = StorageCategory,
            Status = status,
            Severity = failing ? Severity.Critical : status == FindingStatus.Problem ? Severity.High : Severity.Medium,
            Current = current,

            // Température, heures et quantité écrite bougent à chaque audit ; une alerte ou une erreur de plus est une autre situation.
            // L'alerte de température va et vient : une marque posée avec elle tient encore sans elle, pas l'inverse.
            State = DiskState(disk, [.. codes, "errors " + log.MediaErrors.ToString(CultureInfo.InvariantCulture)]) with { Value = temperatureOnly ? 1 : 0 },
            Measures = ReliabilityMeasures(log.PercentageUsed, log.TemperatureCelsius, (long)Math.Min(log.MediaErrors, long.MaxValue)),
            MeasuredItem = disk.MeasuredItem,
            MeasuredLabel = disk.MeasuredLabel,
            Expected = T("aucune alerte du disque, aucune erreur de données non corrigée, réserve au-dessus du seuil du fabricant"),
            Explanation = T("Un SSD NVMe tient lui-même un journal de santé : réserve de cellules de remplacement, usure estimée par le fabricant, heures d'utilisation, erreurs. "
                + "L'usure estimée peut dépasser 100 % sans que le disque soit en panne : c'est la fin de l'endurance garantie."),
            Advice = advice.Count > 0 ? string.Join(" ", advice) : null,
        };
    }

    private List<Finding> DetectReliability(ICimReader cim, IReadOnlyList<PhysicalDiskInfo> disks)
    {
        const string id = "M11.disk-reliability";
        var title = T("Usure, erreurs et température des disques");
        try
        {
            var rows = DiskCounters.Read(cim, ReliabilityQuery, disks.Select(d => (d.DeviceId, d.ObjectId)), _clock);
            return disks.Select(disk => DetectDiskReliability(disk, rows.GetValueOrDefault(disk.DeviceId))).ToList();
        }
        catch (MausAccessDeniedException)
        {
            return [Finding.AdminRequired(id, title, StorageCategory)];
        }
        catch (DataSourceUnavailableException)
        {
            return [Finding.Unknown(id, title, T("Les compteurs de fiabilité des disques sont indisponibles sur ce PC."), StorageCategory)];
        }
    }

    /// <summary>Le modèle du disque en fait partie : l'identifiant du constat ne dit que sa place.</summary>
    private static WantedState DiskState(PhysicalDiskInfo disk, IReadOnlyList<string> facts) =>
        new((disk.MeasuredItem ?? string.Empty) + "|" + string.Join(", ", facts));

    private static string ReliabilityId(PhysicalDiskInfo disk) => $"M11.disk-{Slug(disk.DeviceId)}-reliability";

    private static Dictionary<string, double>? ReliabilityMeasures(long? wear, long? temperature, long? errors)
    {
        var measures = new Dictionary<string, double>();
        if (wear is { } used)
        {
            measures[Workshop.MeasureHistory.Wear] = used;
        }

        // Zéro erreur lue est une vraie valeur : seul un compteur absent reste vide.
        if (errors is >= 0 and var count)
        {
            measures[Workshop.MeasureHistory.Errors] = count;
        }

        if (temperature is > 0 and var celsius)
        {
            measures[Workshop.MeasureHistory.Temperature] = celsius;
        }

        return measures.Count == 0 ? null : measures;
    }

    private static Finding DetectDiskReliability(PhysicalDiskInfo disk, CimRow? row)
    {
        var id = ReliabilityId(disk);
        var title = disk.IsHdd ? T("Erreurs et température du disque {0}", disk.TitleName) : T("Usure, erreurs et température du disque {0}", disk.TitleName);
        if (row is null)
        {
            return Finding.Unknown(id, title, T("MAUS n'a pas reçu les compteurs de fiabilité de ce disque : cela ne dit rien de son état."), StorageCategory);
        }

        var read = DiskCounters.From(row, disk.IsHdd, disk.BusType == NvmeBus);
        if (read.IsEmpty)
        {
            return Finding.Unknown(id, title, T("Le disque renvoie des compteurs de fiabilité vides."), StorageCategory);
        }

        // « former » : le même constat dans les mots des versions précédentes. Elles donnaient l'usure sans réserve, écrivaient « erreur(s) »
        // et taisaient ce qui n'est pas lu ; une marque « voulu » posée sur leur texte vaut toujours.
        var shown = new List<string>();
        var former = new List<string>();
        var notes = new List<string>();
        void Say(string text, string? before = null)
        {
            shown.Add(text);
            former.Add(before ?? text);
        }

        if (read.WearPercent is { } wear)
        {
            Say(T("usure {0} % selon Windows (certains SSD comptent à l'envers)", wear), T("usure {0} %", wear));

            // 100 devrait dire « limite atteinte », mais des SSD en bon état l'affichent aussi : une information, jamais une alerte.
            if (wear >= WearNoticePercent)
            {
                notes.Add(T("Windows indique {0} % d'usure. Certains SSD comptent à l'envers (100 % = neuf) : vérifiez avec l'outil du fabricant, et gardez une sauvegarde à jour.", wear));
            }
        }

        if (read.Temperature is { } temperature)
        {
            Say(read.TemperatureMax is { } limit ? T("{0} °C (maximum indiqué par le disque : {1} °C)", temperature, limit) : $"{temperature} °C");
            if (temperature > read.TemperatureMax)
            {
                notes.Add(T("La température dépasse le maximum indiqué par le disque ({0} °C) : si elle y reste, vérifiez sa ventilation.", read.TemperatureMax));
            }
        }

        var errorsText = read.ReadErrors switch
        {
            null => null,
            0 => T("aucune erreur de lecture non corrigée"),
            1 => T("1 erreur de lecture non corrigée"),
            { } errors => T("{0} erreurs de lecture non corrigées", errors),
        };
        if (errorsText is not null)
        {
            Say(errorsText, read.ReadErrors > 0 ? T("{0} erreur(s) de lecture non corrigée(s)", read.ReadErrors) : null);
        }

        // La lecture la plus lente depuis la remise à zéro du compteur : seule, elle ne dit pas qu'un disque est en panne.
        if (read.SlowestReadMs is { } slowest)
        {
            Say(T("lecture la plus lente : {0} ms", slowest));
            if (slowest > ReadLatencyProblemMs)
            {
                notes.Add(disk.MayBeHdd
                    ? T("Une lecture a pris plus de {0} secondes. Cela peut venir de la sortie de veille d'un disque dur (le temps de reprendre sa rotation) : seule, cette valeur ne dit pas que le disque est en panne. Surveillez surtout les erreurs de lecture non corrigées.", ReadLatencyProblemMs / 1000)
                    : T("Une lecture a pris plus de {0} secondes : seule, cette valeur ne dit pas que le disque est en panne. Surveillez surtout les erreurs de lecture non corrigées.", ReadLatencyProblemMs / 1000));
            }
        }

        if (read.PowerOnHours is { } hours)
        {
            Say(T("{0} h de fonctionnement", hours));
        }

        // Ce que le disque ne donne pas est dit : une ligne qui n'en parle pas laisserait croire que tout va bien.
        if (read.WearPercent is null && !disk.IsHdd)
        {
            shown.Add(T("usure : non lue"));
        }

        if (errorsText is null)
        {
            shown.Add(T("erreurs de lecture : non lues"));
        }

        // Rouge dès la première : Backblaze prévoit de remplacer un disque dur quand son compteur SMART 187 (lectures non corrigées) dépasse
        // zéro (https://www.backblaze.com/blog/hard-drive-smart-stats/, relu le 23/12/2026). Vert seulement si le compteur est lu, et à zéro ;
        // sans lui, le constat reste indéterminé, même si le disque donne sa température ou ses heures.
        var broken = read.ReadErrors > 0;
        List<string> advice = [];
        if (broken)
        {
            // Le geste d'abord : l'accueil simple ne montre que la première phrase.
            advice.Add(T("Sauvegardez vos données importantes sans attendre et prévoyez le remplacement du disque : {0}.", read.ReadErrors == 1
                ? T("1 erreur de lecture que le disque n'a pas pu corriger")
                : T("{0} erreurs de lecture que le disque n'a pas pu corriger", read.ReadErrors)));
        }

        advice.AddRange(notes);
        return new Finding
        {
            Id = id,
            Title = title,
            Category = StorageCategory,
            Status = broken ? FindingStatusExtensions.ForDeviation(Severity.High)
                : read.ReadErrors is null ? FindingStatus.Unknown
                : notes.Count > 0 ? FindingStatus.Info
                : FindingStatus.Ok,
            Severity = Severity.High,
            Current = string.Join(" · ", shown),
            FormerCurrent = shown.SequenceEqual(former) ? null : string.Join(" · ", former),

            // Une erreur de lecture de plus est une autre situation, pas l'usure, la température ni les heures.
            State = DiskState(disk, ["errors " + (read.ReadErrors ?? 0).ToString(CultureInfo.InvariantCulture)]),
            Measures = ReliabilityMeasures(read.WearPercent, read.Temperature, read.ReadErrors),
            MeasuredItem = disk.MeasuredItem,
            MeasuredLabel = disk.MeasuredLabel,
            Expected = read.ReadErrors is null ? null : T("aucune erreur de lecture non corrigée"),
            Explanation = T("Compteurs que Windows tient pour ce disque. Des erreurs de lecture que le disque n'a pas pu corriger annoncent souvent une panne ; sans elles, un disque peut quand même tomber en panne."),
            Reason = read.ReadErrors is null ? T("Windows ne donne pas le nombre d'erreurs de lecture de ce disque : MAUS ne peut pas dire s'il va bien.") : null,
            Advice = advice.Count > 0 ? string.Join(" ", advice) : null,
        };
    }

    private static async Task<Finding> DetectTrimAsync(ICommandRunner commands, IReadOnlyList<PhysicalDiskInfo>? disks, CancellationToken cancellationToken)
    {
        const string id = "M11.trim";
        var title = T("TRIM pour les SSD");
        CommandResult result;
        try
        {
            result = await commands.RunAsync("fsutil.exe", TrimArguments, TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DataSourceUnavailableException or InvalidOperationException or MausAccessDeniedException)
        {
            return Finding.Unknown(id, title, T("La commande fsutil n'a pas pu être lancée."), StorageCategory);
        }

        var value = result.TimedOut || result.ExitCode != 0 ? null : HealthParsers.ParseNtfsDisableDeleteNotify(result.StandardOutput);
        if (value is not (0 or 1))
        {
            return Finding.Unknown(id, title, T("Réponse de fsutil illisible : état de TRIM inconnu."), StorageCategory);
        }

        var hasSsd = disks?.Any(d => d.IsSsd) == true;
        var enabled = value == 0;
        if (!enabled && !hasSsd && disks?.All(d => d.IsHdd) != true)
        {
            // Un SSD derrière un contrôleur RAID ou dans un boîtier USB n'est pas toujours donné comme tel : ni alerte, ni « sans effet ».
            return Finding.Unknown(
                id,
                title,
                T("TRIM est désactivé (DisableDeleteNotify = 1), mais Windows ne donne pas le type de tous les disques : MAUS ne peut pas dire si ce PC a un SSD.")
                    + " " + T("TRIM indique au SSD quels blocs sont libérés. Sans lui, le SSD ralentit en écriture au fil du temps et s'use plus vite."),
                StorageCategory) with
            {
                Advice = T("Si ce PC a un SSD, réactivez TRIM.") + AdviceTexts.AdminCommands("fsutil behavior set DisableDeleteNotify 0")
                    + T(" Lancez ensuite l'optimisation du SSD : tapez « Défragmenter et optimiser les lecteurs » dans le menu Démarrer."),
            };
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = StorageCategory,
            Status = enabled ? FindingStatus.Ok : hasSsd ? FindingStatusExtensions.ForDeviation(Severity.Medium) : FindingStatus.Info,
            Severity = Severity.Medium,
            Current = enabled ? T("activé (DisableDeleteNotify = 0)") : T("désactivé (DisableDeleteNotify = 1)") + (hasSsd ? string.Empty : T(", sans effet : aucun SSD détecté")),
            Expected = T("activé (DisableDeleteNotify = 0)"),
            Explanation = T("TRIM indique au SSD quels blocs sont libérés. Sans lui, le SSD ralentit en écriture au fil du temps et s'use plus vite."),
            Advice = enabled || !hasSsd
                ? null
                : T("Réactiver TRIM.") + AdviceTexts.AdminCommands("fsutil behavior set DisableDeleteNotify 0")
                    + T(" Lancez ensuite l'optimisation du SSD : tapez « Défragmenter et optimiser les lecteurs » dans le menu Démarrer."),
        };
    }

    private static Finding DetectFreeSpace(IFileSystemReader files, char systemLetter)
    {
        const string id = FreeSpaceId;
        var title = T("Espace libre sur le disque système");
        (long FreeBytes, long TotalBytes)? space;
        try
        {
            space = files.GetDriveSpace($"{systemLetter}:\\");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or MausAccessDeniedException)
        {
            space = null;
        }

        if (space is not { TotalBytes: > 0 } drive)
        {
            return Finding.Unknown(id, title, T("Espace du lecteur {0}: illisible.", systemLetter), StorageCategory);
        }

        var ratio = (double)drive.FreeBytes / drive.TotalBytes;
        var low = ratio < FreeSpaceWarningRatio;
        string Describe(double shown) => T("{0} libres sur {1} ({2})", HealthParsers.FormatGigabytes(drive.FreeBytes), HealthParsers.FormatGigabytes(drive.TotalBytes), shown.ToString("0 %", Culture));
        return new Finding
        {
            Id = id,
            Title = title,
            Category = StorageCategory,
            Status = low ? FindingStatusExtensions.ForDeviation(Severity.Medium) : FindingStatus.Ok,
            Severity = Severity.Medium,

            // Arrondi vers le bas : 14,6 % ne s'écrit pas « 15 % » à côté de « au moins 15 % libres ».
            Current = Describe((double)Math.Floor((decimal)drive.FreeBytes * 100 / drive.TotalBytes) / 100),
            FormerCurrent = Describe(ratio),

            // La place libre bouge sans arrêt : la marque tient tant qu'il en reste plus de la moitié.
            State = new WantedState($"{systemLetter}:", drive.FreeBytes, WantedGap.Halved),
            Measures = Follow.HealthLog.SpaceMeasures(systemLetter, drive.FreeBytes, drive.TotalBytes),
            Expected = T("au moins 15 % libres"),
            Explanation = T("Windows a besoin de place sur {0}: pour ses mises à jour, sa mémoire virtuelle et ses fichiers temporaires. "
                + "Un SSD presque plein ralentit aussi en écriture.", systemLetter),
            Advice = low
                ? T("Libérez de la place : Paramètres > Système > Stockage > Recommandations de nettoyage, puis désinstallez les jeux et applications inutilisés.") + AdviceTexts.WhatTakesSpace
                : null,
            SettingsPage = low ? CleanupRecommendationsPage : null,
        };
    }

    /// <summary>Débit théorique = canaux × vitesse configurée (MT/s) × 8 octets, par exemple 55,5 Go/s pour 2 × 3 467 MT/s.</summary>
    private static Finding DetectMemoryBandwidth(ICimReader cim, Maus.Core.Hardware.CpuInfo cpu)
    {
        const string id = "M11.ram-bandwidth";
        var title = T("Débit mémoire théorique");
        IReadOnlyList<CimRow> modules;
        try
        {
            modules = cim.Query(MemoryQuery);
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, MemoryCategory);
        }
        catch (DataSourceUnavailableException)
        {
            modules = [];
        }

        var speeds = modules
            .Select(m => Maus.Core.Modules.M10Memory.MemorySpeeds.FromRow(m, Maus.Core.Modules.M10Memory.MemorySpeeds.Generation(m.GetInt64("SMBIOSMemoryType"))))
            .Select(s => s.Configured ?? s.Rated)
            .OfType<int>()
            .ToList();
        if (modules.Count == 0 || speeds.Count == 0)
        {
            return Finding.Unknown(id, title, T("Vitesse des barrettes mémoire non communiquée par le BIOS."), MemoryCategory);
        }

        var mts = speeds.Min();
        if (modules.Any(m => Maus.Core.Modules.M10Memory.MemorySpeeds.IsLowPower(m.GetInt64("SMBIOSMemoryType"))))
        {
            // Un canal LPDDR n'a pas la largeur de 64 bits d'une barrette : le calcul ci-dessous donnerait un plafond trop haut.
            return new Finding
            {
                Id = id,
                Title = title,
                Category = MemoryCategory,
                Status = FindingStatus.Info,
                Current = T("non calculé (mémoire soudée, {0} MT/s)", mts),
                Explanation = T("Mémoire LPDDR soudée : ses canaux sont plus étroits que ceux des barrettes et MAUS ne connaît pas leur largeur sur ce PC. Il ne calcule donc pas de débit théorique."),
            };
        }

        var (channels, estimated) = HealthParsers.CountMemoryChannels(
            modules.Select(m => (m.GetString("DeviceLocator"), m.GetString("BankLabel"))).ToList());
        if (Maus.Core.Modules.M10Memory.MemoryModule.HasSingleChannel(cpu))
        {
            // Le BIOS peut nommer deux canaux alors que le processeur n'en a qu'un, comme dans le Module 10.
            (channels, estimated) = (1, false);
        }

        var gigabytesPerSecond = channels * mts * 8 / 1000d;
        var capacity = modules.Sum(m => m.GetInt64("Capacity") ?? 0);
        var type = modules.Select(m => Maus.Core.Modules.M10Memory.MemorySpeeds.TypeName(m.GetInt64("SMBIOSMemoryType"))).FirstOrDefault(t => t is not null);
        var description = Plural(modules.Count, T("{0} barrette"), T("{0} barrettes"))
            + (capacity > 0 ? T(", {0} au total", HealthParsers.FormatGigabytes(capacity)) : string.Empty)
            + (type is null ? string.Empty : $" ({type})");

        return new Finding
        {
            Id = id,
            Title = title,
            Category = MemoryCategory,
            Status = FindingStatus.Info,
            Current = T("{0:0.0} Go/s", gigabytesPerSecond),
            Explanation = T("Calcul : {0}{1} × {2} MT/s × 8 octets. {3}. "
                + "C'est un plafond théorique, pas une mesure. Le test de la mémoire vive de l'Atelier affiche au plus la moitié de ce plafond, et c'est normal : il copie des données, et la mémoire doit lire puis écrire chaque octet copié.", Plural(channels, T("{0} canal"), T("{0} canaux")), (estimated ? T(" (estimation)") : string.Empty), mts, description),
            Advice = T("Nombre de canaux et profil XMP/EXPO : voir Module 10."),
        };
    }

    /// <summary>Événement 37 de Kernel-Processor-Power : le firmware limite la vitesse du processeur.</summary>
    private static Finding DetectFirmwareThrottling(AuditContext context)
    {
        const string id = "M11.firmware-throttling";
        var title = T("Bridage du processeur noté par Windows");
        IReadOnlyList<EventRecordInfo> events;
        try
        {
            events = context.EventLogs.Query("System", ProcessorPowerProvider, [FirmwareThrottlingEventId], context.Now.DateTime.AddDays(-FirmwareThrottlingDays), M02Repair.SystemLogQuery.MaxEvents);
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, ProcessorCategory);
        }
        catch (DataSourceUnavailableException)
        {
            return Finding.Unknown(id, title, T("Journal Système indisponible."), ProcessorCategory);
        }

        var laptop = context.Hardware.IsLaptop;
        var throttled = events.Count > 0;

        // Windows écrit un événement par processeur logique (champs Group et Number de l'événement 37) : une seule limite en écrit autant
        // que le PC a de processeurs logiques. Le compte affiché est celui du processeur logique le plus cité.
        var alerts = events.GroupBy(e => (e.Data.GetValueOrDefault("Group"), e.Data.GetValueOrDefault("Number"))).Select(g => g.Count()).DefaultIfEmpty(0).Max();
        string Describe(int count, bool atLeast) => atLeast
            ? T("au moins {0} alerte(s) en 30 jours, la dernière le {1}", count, events.Max(e => e.TimeCreated).ToString("d", Culture))
            : T("{0} alerte(s) en 30 jours, la dernière le {1}", count, events.Max(e => e.TimeCreated).ToString("d", Culture));
        var finding = new Finding
        {
            Id = id,
            Title = title,
            Category = ProcessorCategory,
            Status = !throttled ? FindingStatus.Ok : laptop ? FindingStatus.Info : FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = throttled
                ? Describe(alerts, atLeast: events.Count >= M02Repair.SystemLogQuery.MaxEvents)
                : T("aucune alerte de bridage notée par Windows en 30 jours"),

            // Jusqu'à la 0.8.8.1 : tous les événements, 100 lus au plus.
            FormerCurrent = throttled ? Describe(Math.Min(events.Count, 100), atLeast: events.Count >= 100) : null,
            State = new WantedState(string.Empty, alerts, WantedGap.Doubled),
            Expected = T("aucune alerte"),
            Explanation = T("Windows note (événement 37 de Kernel-Processor-Power) que le firmware limite la vitesse du processeur, sans en donner la cause : "
                + "surchauffe, limite de puissance ou alimentation insuffisante sont des pistes. Aucune alerte ne prouve pas que le processeur "
                + "n'a jamais ralenti : Windows ne note que ce que le firmware lui signale.")
                + (laptop ? T(" Sur un portable, c'est souvent normal sur batterie ou avec un chargeur peu puissant.") : string.Empty),
            Advice = throttled
                ? T("Vérifiez la ventilation (poussière, pâte thermique), puis le plan d'alimentation (Module 5) et la version du BIOS (Module 8).")
                : null,
        };

        // Journal vidé ou Windows installé depuis peu : même règle que le Module 2.
        return M02Repair.SystemLogCoverage.Read(context.EventLogs, context.Now.LocalDateTime).Qualify(finding, FirmwareThrottlingDays);
    }

    /// <summary>Constat qui renvoie vers les tests de l'Atelier : le contrôle technique, qui en donne les résultats, ne le reprend pas.</summary>
    internal const string TestsNoticeId = "M11.benchmark";

    private static Finding BenchmarkNotice() => new()
    {
        Id = TestsNoticeId,
        Title = T("Tests actifs : dans l'Atelier"),
        Category = BenchmarkCategory,
        Status = FindingStatus.Info,
        Current = T("non lancé (audit seul)"),
        Explanation = T("« Ce test ne rend pas votre PC plus rapide : il vérifie qu'il fonctionne comme prévu. » "
            + "Les tests du processeur, de la mémoire vive et de la mémoire vidéo se lancent depuis l'Atelier (onglet Tests), avec arrêt automatique en cas de surchauffe quand la température et sa limite sont lisibles, "
            + "et leurs résultats sont gardés pour comparer avant et après optimisation. L'audit se limite aux indicateurs passifs ci-dessus. "
            + "La température interne du processeur n'est pas lue par l'audit : l'Atelier peut la lire avec le pilote PawnIO, installé seulement si vous le demandez."),
        Advice = T("En attendant, les causes de lenteur les plus fréquentes sont vérifiées par les Modules 5 (alimentation), 10 (mémoire) et 12 (démarrage)."),
    };

    private static string Slug(string value) => FindingSlug.Of(value);
}
