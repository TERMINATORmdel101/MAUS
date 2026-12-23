using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Modules.M08Bios;
using Maus.Core.Modules.M17Devices;
using Maus.Core.Platform;
using Maus.Core.Workshop;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M09Gpu;

/// <summary>
/// Module 9 — Pilotes carte graphique. Compare le pilote de chaque GPU à la dernière version officielle connue
/// et contrôle trois réglages bridants : HAGS, Resizable BAR et largeur du lien PCIe. Ne télécharge rien.
/// </summary>
public sealed partial class GpuDriverModule : Fixes.IFixableModule
{
    private static string DriverCategory => T("Pilote");
    private static string SettingsCategory => T("Réglages de la carte graphique");
    private const string UpdateCategory = "Windows Update";
    private const string GraphicsDriversKey = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    private const string WindowsUpdatePolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string DriverSearchingKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching";

    /// <summary>
    /// Page « Paramètres graphiques par défaut » (Système > Écran > Graphiques), où se trouve HAGS
    /// (Microsoft Learn, « Launch Windows Settings » : <c>ms-settings:display-advancedgraphics-default</c>).
    /// </summary>
    internal const string DefaultGraphicsSettingsPage = "ms-settings:display-advancedgraphics-default";

    internal static readonly string[] NvidiaSmiQueryArguments = ["--query-gpu=pci.bus_id,driver_version,name", "--format=csv,noheader"];
    internal static readonly string[] NvidiaSmiMemoryArguments = ["-q", "-d", "MEMORY"];

    // Requête à part : un champ inconnu d'un ancien nvidia-smi ferait échouer toute la ligne, version du pilote comprise.
    internal static readonly string[] NvidiaSmiPcieArguments = ["--query-gpu=pci.bus_id,pcie.link.width.current,pcie.link.width.max", "--format=csv,noheader"];

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(15);

    private readonly IGpuSchedulingReader _scheduling;
    private readonly GpuDriverCatalog _catalog;
    private readonly IFirmwareTypeSource _startupMode;
    private readonly IDeviceMemorySource _memory;

    public GpuDriverModule()
        : this(new D3dkmtGpuSchedulingReader())
    {
    }

    /// <param name="scheduling">Lecture de HAGS.</param>
    /// <param name="catalog">Liste des pilotes ; par défaut, celle livrée avec MAUS.</param>
    /// <param name="startupMode">Mode de démarrage ; par défaut, celui de Windows.</param>
    /// <param name="memory">Fenêtres mémoire des cartes (Resizable BAR) ; par défaut, celles de Windows.</param>
    internal GpuDriverModule(IGpuSchedulingReader scheduling, GpuDriverCatalog? catalog = null, IFirmwareTypeSource? startupMode = null, IDeviceMemorySource? memory = null)
    {
        _scheduling = scheduling;
        _catalog = catalog ?? GpuDriverCatalog.Default;
        _startupMode = startupMode ?? new Win32FirmwareTypeSource();
        _memory = memory ?? new CfgMgrDeviceMemorySource();
    }

    public string Id => "M09";

    public string Title => T("Pilotes carte graphique");

    public int Order => 90;

    public async Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var catalog = _catalog;
        var gpus = ReadGpus(context);
        var findings = new List<Finding>();

        // Machine virtuelle : une carte qui n'est ni NVIDIA, ni AMD, ni Intel est l'affichage simulé (VMware et VirtualBox la présentent sur le
        // bus PCI, https://pci-ids.ucw.cz : 15AD:0405, 80EE:BEEF). Une vraie carte confiée à la machine virtuelle garde ses contrôles.
        var simulated = context.Hardware.IsVirtualMachine ? gpus.RemoveAll(g => g.Vendor == HardwareVendor.Other) : 0;
        if (gpus.Count == 0 && context.Hardware.IsVirtualMachine && (simulated > 0 || HasDisplayOutsidePci(context.Cim)))
        {
            // Sans bus PCI : Hyper-V, génération 2, celle que demande Windows 11, avec un affichage logiciel.
            // https://learn.microsoft.com/windows-server/virtualization/hyper-v/plan/should-i-create-a-generation-1-or-2-virtual-machine-in-hyper-v
            findings.Add(new Finding
            {
                Id = "M09.gpu",
                Title = T("Carte graphique détectée"),
                Category = DriverCategory,
                Status = FindingStatus.Info,
                Current = T("carte graphique virtuelle : pilote de fabricant sans objet"),
                Explanation = T("Ce PC est une machine virtuelle : son affichage est simulé par le logiciel de virtualisation, il n'y a pas de pilote NVIDIA, AMD ou Intel à contrôler ici."),
            });
        }
        else if (gpus.Count == 0)
        {
            findings.Add(Finding.Unknown(
                "M09.gpu",
                T("Carte graphique détectée"),
                T("Aucune carte graphique PCI n'a été trouvée par WMI : impossible de contrôler son pilote."),
                DriverCategory));
        }
        else
        {
            findings.Add(DetectBasicDriver(context.Cim, gpus, catalog));

            var withDriver = gpus.Where(g => !g.IsBasicDriver).ToList();
            var smi = withDriver.Any(g => g.Vendor == HardwareVendor.Nvidia)
                ? await ReadNvidiaSmiAsync(context.Commands, cancellationToken).ConfigureAwait(false)
                : NvidiaSmiData.Empty;

            findings.AddRange(withDriver.Select(gpu => DetectDriverVersion(context, catalog, gpu, gpus, smi)));
            findings.AddRange(withDriver.Where(g => !g.IsIntegrated).Select(gpu => OnVirtualMachine(DetectPcieLink(gpu, withDriver, smi, context.Hardware.IsLaptop), context.Hardware.IsVirtualMachine)));
            findings.Add(DetectHags(context.Registry, catalog, withDriver));
            var startupMode = _startupMode.Read();

            // Mode hérité : ce constat a déjà son propre conseil pour une machine virtuelle (StartupMode.LegacyAdvice).
            findings.AddRange(withDriver.Where(g => !g.IsIntegrated).Select(gpu => OnVirtualMachine(DetectResizableBar(context, catalog, gpu, gpus, smi, startupMode), context.Hardware.IsVirtualMachine && startupMode != StartupMode.Legacy)));
        }

        findings.Add(DetectWindowsUpdateDrivers(context));
        findings.Add(DetectDeviceInstallationSettings(context));
        return findings;
    }

    /// <summary>
    /// Vraie carte confiée à une machine virtuelle : ni BIOS ni slot à régler ici. Un écart devient une information, et le conseil de
    /// matériel d'une information est remplacé aussi ; l'état « Constaté » ne change pas, et les autres verdicts restent tels quels.
    /// </summary>
    private static Finding OnVirtualMachine(Finding finding, bool isVirtualMachine) => isVirtualMachine && finding is { Status: FindingStatus.Improvable or FindingStatus.Info, Advice: not null }
        ? finding with
        {
            Status = FindingStatus.Info,
            Severity = Severity.Info,
            Advice = T("Ce PC est une machine virtuelle : cela se règle sur le PC qui l'héberge, il n'y a rien à faire ici."),
        }
        : finding;

    /// <summary>Windows donne une carte graphique, et aucune sur le bus PCI. Faux si la lecture échoue : rien n'est alors affirmé.</summary>
    private static bool HasDisplayOutsidePci(ICimReader cim) =>
        cim.QueryOrEmpty(HardwareProfileBuilder.VideoControllerQuery) is { Count: > 0 } rows
        && rows.All(row => row.GetString("PNPDeviceID") is { Length: > 0 } id && !id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase));

    private static List<GpuDevice> ReadGpus(AuditContext context)
    {
        var slugs = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<GpuDevice>();
        foreach (var info in context.Hardware.Gpus)
        {
            var baseSlug = info.Vendor == HardwareVendor.Other ? "gpu" : info.Vendor.ToString().ToLowerInvariant();
            var index = slugs[baseSlug] = slugs.GetValueOrDefault(baseSlug) + 1;
            result.Add(new GpuDevice(
                info,
                index == 1 ? baseSlug : $"{baseSlug}-{index}",
                ReadDeviceProperties(context.Cim, info.PnpDeviceId)));
        }

        return result;
    }

    // ----- Pilote de base Microsoft -----

    /// <summary>
    /// Appareils du bus PCI, avec leur classe et leur état. Jamais vide là où elle est posée : une carte graphique PCI est déjà connue.
    /// Une carte sans pilote n'a pas de <c>PNPClass</c> ; sa classe PCI, elle, est toujours dans <c>CompatibleID</c>.
    /// </summary>
    internal const string PciDevicesQuery = "SELECT PNPDeviceID, CompatibleID, ConfigManagerErrorCode, Present FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'PCI%'";

    /// <summary>
    /// Début de <c>PCI\CC_c(2)s(2)</c>, classe 03 : carte graphique.
    /// https://learn.microsoft.com/en-us/windows-hardware/drivers/install/identifiers-for-pci-devices ; https://admin.pci-ids.ucw.cz/read/PD/03
    /// </summary>
    private const string DisplayClassId = @"PCI\CC_03";

    /// <summary>
    /// Avant d'écrire que chaque carte graphique a le pilote de son fabricant : aucune ne doit être en erreur ou sans pilote dans la liste des
    /// périphériques, avec les mêmes codes que le Module 17. <c>null</c> : aucune ne l'est ; sinon, le constat « indéterminé » à rendre.
    /// </summary>
    private static Finding? CardWithoutWorkingDriver(ICimReader cim, string id, string title)
    {
        IReadOnlyList<CimRow> devices;
        try
        {
            devices = cim.QueryNeverEmpty(PciDevicesQuery);
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, DriverCategory);
        }
        catch (DataSourceUnavailableException ex)
        {
            return Finding.Unknown(id, title, T("La liste des périphériques n'a pas pu être lue : {0}", ex.Message), DriverCategory);
        }

        // 22 : désactivée dans le Gestionnaire de périphériques, un choix et non une panne.
        return devices.Any(d => d.GetStringArray("CompatibleID").Any(c => c.StartsWith(DisplayClassId, StringComparison.OrdinalIgnoreCase))
                && (d.GetBool("Present") ?? true)
                && d.GetInt64("ConfigManagerErrorCode") is { } code and not 0 and not 22
                && !DevicesModule.Ignored.Contains(code) && !DevicesModule.Transient.Contains(code))
            ? Finding.Unknown(id, title, T("Windows signale une carte graphique en erreur ou sans pilote (voir Module 17) : MAUS ne peut pas dire que chaque carte graphique utilise le pilote de son fabricant."), DriverCategory)
            : null;
    }

    private static Finding DetectBasicDriver(ICimReader cim, IReadOnlyList<GpuDevice> gpus, GpuDriverCatalog catalog)
    {
        const string id = "M09.basic-display-driver";
        var title = T("Pilote du fabricant");
        var basic = gpus.FirstOrDefault(g => g.IsBasicDriver);
        if (basic is null && CardWithoutWorkingDriver(cim, id, title) is { } notSure)
        {
            return notSure;
        }

        if (basic is null)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = DriverCategory,
                Status = FindingStatus.Ok,
                Severity = Severity.High,
                Current = string.Join(", ", gpus.Select(g => g.Name)),
                Expected = T("pilote du fabricant (NVIDIA, AMD ou Intel)"),
                Explanation = T("Chaque carte graphique utilise le pilote de son fabricant, indispensable à l'accélération 3D, aux jeux et aux hautes fréquences d'écran."),
            };
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = DriverCategory,
            // Une autre carte a son pilote : le PC reste accéléré, l'écart est moins grave.
            Status = FindingStatusExtensions.ForDeviation(gpus.Any(g => !g.IsBasicDriver) ? Severity.Medium : Severity.High),
            Severity = gpus.Any(g => !g.IsBasicDriver) ? Severity.Medium : Severity.High,
            Current = gpus.Any(g => !g.IsBasicDriver)
                ? T("{0} : carte graphique de base Microsoft, une autre carte a son pilote", basic.Name)
                : T("carte graphique de base Microsoft (carte {0} sans son pilote)", VendorLabel(basic.Vendor)),
            Expected = T("pilote du fabricant (NVIDIA, AMD ou Intel)"),
            Explanation = T("La carte graphique fonctionne avec le pilote de secours de Windows : pas d'accélération 3D, jeux inutilisables, " +
                          "fréquence et résolution de l'écran souvent limitées."),
            Advice = T("Installez le pilote officiel depuis {0} ou l'application officielle du fabricant. " +
                     "Si le pilote refuse de s'installer ou si l'écran reste noir, DDU (téléchargé uniquement sur wagnardsoft.com), " +
                     "lancé en mode sans échec et réseau coupé, permet de repartir de zéro.", catalog.DownloadUrlFor(basic.Vendor)),
        };
    }

    // ----- Version du pilote -----

    private static Finding DetectDriverVersion(AuditContext context, GpuDriverCatalog catalog, GpuDevice gpu, IReadOnlyList<GpuDevice> all, NvidiaSmiData smi)
    {
        var id = $"M09.driver.{gpu.Slug}";
        var branch = catalog.FindBranch(gpu.Vendor, gpu.Name, gpu.Info.PnpDeviceId);
        var versions = ResolveVersions(context.Registry, gpu, all, smi, branch);
        var date = gpu.Info.DriverDate;
        var comparison = versions.Installed is not null && versions.Latest is not null ? versions.Installed.CompareTo(versions.Latest) : (int?)null;

        // « À jour » n'est écrit qu'après une vraie comparaison avec la dernière version connue ; sinon, un titre neutre.
        var title = comparison is null ? T("Pilote : {0}", gpu.Name) : T("Version du pilote : {0}", gpu.Name);
        if (versions.InstalledLabel is null && date is null)
        {
            return Finding.Unknown(id, title, T("Version et date du pilote illisibles dans WMI."), DriverCategory);
        }

        var ageDays = date is null ? (int?)null : (int)(context.Now.Date - date.Value.Date).TotalDays;
        var gapDays = date is null || branch is null ? (int?)null : branch.ReleasedOn.DayNumber - DateOnly.FromDateTime(date.Value).DayNumber;
        var old = ageDays > catalog.MaxDriverAgeDays || gapDays > catalog.SignificantGapDays;
        // Catalogue trop ancien : une version plus récente a pu sortir depuis, MAUS ne peut pas affirmer « à jour ».
        var staleCatalog = (DateOnly.FromDateTime(context.Now.Date).DayNumber - catalog.CheckedOn.DayNumber) > catalog.CatalogMaxAgeDays;

        // Sans comparaison, seul l'âge est jugé : ancien = optimisation si MAUS connaît une version plus récente, sinon simple
        // information (la carte n'en reçoit peut-être plus) ; récent = simple information (jamais « à jour ») ; date illisible =
        // indéterminé, rien n'a été jugé.
        var oldWithoutReference = comparison is null && branch is null && ageDays > catalog.MaxDriverAgeDays;
        var status = comparison switch
        {
            >= 0 when staleCatalog => FindingStatus.Info,
            >= 0 => FindingStatus.Ok,
            < 0 when old => FindingStatusExtensions.ForDeviation(Severity.Low),
            < 0 => FindingStatus.Info,
            null when oldWithoutReference => FindingStatus.Info,
            null when ageDays > catalog.MaxDriverAgeDays => FindingStatusExtensions.ForDeviation(Severity.Low),
            null when ageDays is null => FindingStatus.Unknown,
            null => FindingStatus.Info,
        };

        var current = versions.InstalledLabel ?? T("version illisible");
        if (versions.WindowsVersion is { } windowsVersion && !string.Equals(windowsVersion, versions.InstalledLabel, StringComparison.Ordinal))
        {
            current += T(" (numéro du pilote dans Windows : {0})", windowsVersion);
        }

        string? formerCurrent = null;
        if (date is not null)
        {
            formerCurrent = current + T(", du {0}", FormatDate(CimDateTime.FormerDay(date.Value, context.TimeZone)));
            current += T(", du {0}", FormatDate(date.Value));
        }

        var downloadUrl = branch?.DownloadUrl ?? catalog.DownloadUrlFor(gpu.Vendor);
        var expected = branch is null
            ? T("pilote de moins de {0} mois", catalog.MaxDriverAgeDays / 30)
            : T("{0} ou plus récent ({1}, publié le {2})", versions.LatestLabel, T(branch.Label), FormatDate(branch.ReleasedOn));

        var explanation = branch is null
            ? T("MAUS ne connaît pas la dernière version pour cette carte : il juge seulement l'âge du pilote (plus de {0} mois = ancien).", catalog.MaxDriverAgeDays / 30)
            : comparison is null
                ? T("MAUS connaît la dernière version pour cette carte, mais n'a pas pu la comparer à la version installée : il juge seulement l'âge du pilote (plus de {0} mois = ancien).", catalog.MaxDriverAgeDays / 30)
                : T("MAUS compare le pilote installé à la dernière version officielle connue (catalogue vérifié le {0}).", FormatDate(catalog.CheckedOn));
        if (comparison is null && ageDays is null)
        {
            explanation += " " + T("La date du pilote est illisible : MAUS ne peut pas dire s'il est récent.");
        }
        else if (oldWithoutReference)
        {
            explanation += " " + T("Ce pilote est ancien, mais MAUS ne sait pas s'il en existe un plus récent : certaines cartes n'en reçoivent plus.");
        }
        else if (comparison is null && status == FindingStatus.Info)
        {
            explanation += " " + T("Ce pilote est récent, mais MAUS ne peut pas dire si c'est la dernière version : vérifiez sur la page officielle du fabricant.");
        }

        explanation += T(" Un pilote plus récent n'améliore les performances que dans certains jeux récents, mais il corrige aussi des bugs et des failles.");
        if (branch?.Note is { } note)
        {
            explanation += " " + T(note);
        }

        if (staleCatalog && comparison >= 0)
        {
            explanation += " " + T("Le catalogue de MAUS date du {0} : une version plus récente a pu sortir depuis. Vérifiez sur la page officielle du fabricant.", FormatDate(catalog.CheckedOn));
        }

        string? advice = null;
        if (status != FindingStatus.Ok)
        {
            advice = T("Téléchargez-le uniquement sur le site officiel ({0}) ou via l'application officielle du fabricant. " +
                     "N'utilisez DDU qu'en cas de problème : écran noir, plantages, passage de NVIDIA à AMD. " +
                     "Pour revenir en arrière : Gestionnaire de périphériques, onglet Pilote, « Restaurer le pilote ».", downloadUrl);
            if (context.Hardware.IsLaptop)
            {
                advice += T(" Sur un portable, passez d'abord par l'outil ou le site du fabricant du PC s'il impose ses propres pilotes.");
            }
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = DriverCategory,
            Status = status,
            Severity = Severity.Low,
            Current = current,
            FormerCurrent = formerCurrent,
            Expected = expected,
            Explanation = explanation,
            Advice = advice,
        };
    }

    private static DriverVersions ResolveVersions(IRegistryReader registry, GpuDevice gpu, IReadOnlyList<GpuDevice> all, NvidiaSmiData smi, GpuDriverBranch? branch)
    {
        var windowsVersion = gpu.Info.DriverVersion?.Trim();
        switch (gpu.Vendor)
        {
            case HardwareVendor.Nvidia:
            {
                var marketing = MatchNvidia(gpu, all, smi.Gpus, g => g.BusNumber)?.DriverVersion ?? GpuParsers.NvidiaMarketingVersion(windowsVersion);
                var latest = branch?.Scheme == DriverVersionScheme.NvidiaMarketing ? branch.LatestVersion : null;
                return new DriverVersions(marketing ?? windowsVersion, GpuParsers.ParseVersion(marketing), latest, GpuParsers.ParseVersion(latest), windowsVersion);
            }

            case HardwareVendor.Amd:
            {
                var software = ReadDriverKeyString(registry, gpu, "RadeonSoftwareVersion");
                if (software is not null && branch?.Scheme == DriverVersionScheme.AmdSoftware)
                {
                    return new DriverVersions(software, GpuParsers.ParseVersion(software), branch.LatestVersion, GpuParsers.ParseVersion(branch.LatestVersion), windowsVersion);
                }

                var latestDriver = branch?.LatestDriverVersion;
                return new DriverVersions(software ?? windowsVersion, latestDriver is null ? null : GpuParsers.ParseVersion(windowsVersion), latestDriver ?? branch?.LatestVersion, GpuParsers.ParseVersion(latestDriver), windowsVersion);
            }

            default:
            {
                var latest = branch?.LatestDriverVersion ?? branch?.LatestVersion;
                return new DriverVersions(windowsVersion, GpuParsers.ParseVersion(windowsVersion), latest, GpuParsers.ParseVersion(latest), windowsVersion);
            }
        }
    }

    // ----- Lien PCIe -----

    /// <summary>
    /// Largeur du lien PCIe de la carte graphique. Windows donne la largeur actuelle et le maximum <em>de la carte</em>
    /// (<c>DEVPKEY_PciDevice_*LinkWidth</c>) mais pas celui du slot ou du processeur : le port racine ne publie pas ces
    /// propriétés (constaté le 28/09/2026 sur le PC du porteur). Une largeur plus petite que le maximum de la carte n'est donc
    /// pas forcément une panne : portable câblé avec moins de lignes, slot ou processeur limités, lien réduit au repos.
    /// Sur NVIDIA, <c>nvidia-smi</c> donne le maximum permis par la carte <em>et</em> le système, qui sert alors de référence.
    /// </summary>
    private static Finding DetectPcieLink(GpuDevice gpu, IReadOnlyList<GpuDevice> all, NvidiaSmiData smi, bool laptop)
    {
        var id = $"M09.pcie-link.{gpu.Slug}";
        var title = T("Largeur du lien PCIe : {0}", gpu.Name);
        static int? Width(long? value) => value is > 0 and <= 32 ? (int)value : null;

        var nvidia = gpu.Vendor == HardwareVendor.Nvidia ? MatchNvidia(gpu, all, smi.Pcie, l => l.BusNumber) : null;
        var width = Width(gpu.GetProperty("DEVPKEY_PciDevice_CurrentLinkWidth")) ?? nvidia?.Width;
        var cardMax = Width(gpu.GetProperty("DEVPKEY_PciDevice_MaxLinkWidth"));
        var systemMax = nvidia?.SystemMaxWidth;
        if (width is null || (cardMax ?? systemMax) is not { } expected)
        {
            return Finding.Unknown(id, title, laptop
                ? T("Largeur du lien PCIe illisible. Sur un portable, la carte graphique dédiée peut être en veille quand elle ne sert pas : relancez l'audit pendant un jeu pour la lire.")
                : T("Largeur du lien PCIe illisible pour cette carte."), SettingsCategory);
        }

        // Référence : ce que la carte ET le PC permettent quand nvidia-smi le dit, sinon le maximum de la carte seule.
        expected = systemMax ?? expected;
        var speed = GpuParsers.PcieGeneration(gpu.GetProperty("DEVPKEY_PciDevice_CurrentLinkSpeed"));
        var maxSpeed = GpuParsers.PcieGeneration(gpu.GetProperty("DEVPKEY_PciDevice_MaxLinkSpeed"));
        var narrow = width < expected;
        var limitedBySystem = systemMax is { } system && cardMax is { } card && system < card;
        var external = IsExternal(gpu);

        FindingStatus status;
        string? advice;
        if (external)
        {
            status = FindingStatus.Info;
            advice = T("Carte graphique dans un boîtier externe (Thunderbolt ou USB4) : le lien passe par le câble et sa largeur ne se juge pas comme celle d'un slot.");
        }
        else if (!narrow)
        {
            status = limitedBySystem ? FindingStatus.Info : FindingStatus.Ok;
            advice = !limitedBySystem
                ? null
                : laptop
                    ? T("La carte peut aller jusqu'à x{0}, mais ce portable la relie en x{1} : c'est un choix de conception du fabricant, pas une panne. Rien à régler.", cardMax, systemMax)
                    : T("La carte peut aller jusqu'à x{0}, mais son slot ou le processeur la limitent à x{1}. Si la carte mère a un autre slot x16 relié au processeur (voir son manuel), la carte y aurait toutes ses lignes.", cardMax, systemMax);
        }
        else if (laptop)
        {
            // Portable : jamais de conseil de démontage ; lignes câblées par le fabricant, lien réduit au repos.
            status = FindingStatus.Info;
            advice = T("Sur un portable, le fabricant relie souvent la carte graphique avec moins de lignes que son maximum, et le lien peut se réduire quand la carte ne travaille pas. Ce n'est pas une panne et il n'y a rien à démonter. Pour en avoir le cœur net, regardez la largeur pendant un jeu (GPU-Z, champ « Bus Interface »).");
        }
        else if (gpu.Vendor == HardwareVendor.Amd)
        {
            // Sur les Radeon récentes, la valeur lue peut être celle du commutateur PCIe interne à la carte (à confirmer).
            status = FindingStatus.Info;
            advice = T("Sur les Radeon, cette valeur peut venir du commutateur interne de la carte : confirmez avec GPU-Z (onglet Bus Interface) avant de démonter quoi que ce soit.");
        }
        else
        {
            // Mesure prise au repos, à confirmer pendant un jeu : optimisation (bleu), gravité faible, comme la couleur le montre.
            status = FindingStatusExtensions.ForDeviation(Severity.Low);
            advice = T("D'abord, regardez la largeur pendant un jeu ou un test graphique (GPU-Z, champ « Bus Interface ») : le lien peut se réduire au repos. " +
                       "Si elle reste plus petite : certains processeurs et slots secondaires n'offrent que x8 ou x4, et un SSD M.2 peut partager les lignes (voir le manuel de la carte mère). " +
                       "Sinon, PC éteint et débranché, vérifiez que la carte est bien enfoncée dans le slot principal (le plus proche du processeur).");
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = SettingsCategory,
            Status = status,
            Severity = Severity.Low,
            Current = T("x{0}, {1} au moment de l'audit", width, speed),
            Expected = systemMax is not null
                ? T("x{0} (maximum annoncé par nvidia-smi)", expected)
                : T("x{0} (vitesse maximale de la carte : {1})", expected, maxSpeed),
            Explanation = T("La carte graphique échange avec le processeur par des lignes PCIe. Windows donne le maximum de la carte, pas celui du slot, du processeur " +
                          "ou du câblage d'un portable : une largeur plus petite peut donc être normale (portable, slot x8 ou x4, lignes partagées avec un SSD M.2) " +
                          "ou trahir une carte mal enfoncée. La vitesse (Gen) baisse au repos pour économiser l'énergie : seule la largeur est jugée ici."),
            Advice = advice,
        };
    }

    /// <summary>Carte reliée par un câble Thunderbolt ou USB4 : son lien et sa fenêtre mémoire ne se jugent pas comme ceux d'un slot.</summary>
    private static bool IsExternal(GpuDevice gpu) => gpu.GetFlag("DEVPKEY_PciDevice_IsTunneledDevice") == true;

    // ----- HAGS -----

    private Finding DetectHags(IRegistryReader registry, GpuDriverCatalog catalog, IReadOnlyList<GpuDevice> gpus)
    {
        const string id = "M09.hags";
        var title = T("Planification GPU accélérée par le matériel (HAGS)");
        var target = gpus
            .OrderByDescending(g => catalog.NeedsHagsForFrameGeneration(g.Name))
            .ThenBy(g => g.IsIntegrated)
            .FirstOrDefault();
        if (target is null)
        {
            return Finding.Unknown(id, title, T("Aucune carte graphique n'a de pilote du fabricant : HAGS ne s'applique pas."), SettingsCategory);
        }

        int? mode;
        try
        {
            mode = registry.GetDword(RegistryHive.LocalMachine, GraphicsDriversKey, "HwSchMode");
        }
        catch (MausAccessDeniedException)
        {
            mode = null;
        }

        var ids = PciIds(target.Info.PnpDeviceId);
        var kernel = _scheduling.Read()?.FirstOrDefault(a => ids is not null && a.VendorId == ids.Value.Vendor && a.DeviceId == ids.Value.Device);
        var needsFrameGeneration = catalog.NeedsHagsForFrameGeneration(target.Name);
        var explanation = T("HAGS laisse la carte graphique gérer elle-même sa file de travail. Elle est indispensable à DLSS Frame Generation " +
                                   "(RTX 40 et suivantes) et active par défaut sous Windows 11 sur les cartes compatibles. Ailleurs, le gain attendu est faible.");

        if (kernel is { Supported: false })
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = SettingsCategory,
                Status = FindingStatus.Info,
                Current = T("non prise en charge par {0} ou son pilote", target.Name),
                Explanation = explanation,
            };
        }

        bool? enabled = kernel is not null ? kernel.Enabled : mode switch
        {
            2 => true,
            1 => false,
            _ => null,
        };
        if (enabled is null)
        {
            return Finding.Unknown(id, title, T("État réel de HAGS illisible et valeur HwSchMode absente : Windows et le pilote appliquent leur choix par défaut."), SettingsCategory);
        }

        if (kernel is { Enabled: false } && mode == 2)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = SettingsCategory,
                Status = FindingStatus.Info,
                Current = T("activation demandée (HwSchMode = 2), effective au prochain redémarrage"),
                Expected = needsFrameGeneration ? T("activée (requise pour DLSS Frame Generation)") : T("au choix : gain faible sur cette carte"),
                Explanation = explanation,
                Advice = T("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour que HAGS s'active."),
            };
        }

        var source = kernel is not null ? string.Empty : T(" (valeur HwSchMode = {0})", mode);
        var status = enabled.Value
            ? FindingStatus.Ok
            : needsFrameGeneration ? FindingStatusExtensions.ForDeviation(Severity.Low) : FindingStatus.Info;

        return new Finding
        {
            Id = id,
            Title = title,
            Category = SettingsCategory,
            Status = status,
            Severity = Severity.Low,
            Current = (enabled.Value ? T("activée") : T("désactivée")) + source,
            Expected = needsFrameGeneration ? T("activée (requise pour DLSS Frame Generation)") : T("au choix : gain faible sur cette carte"),
            Explanation = explanation,
            Advice = enabled.Value
                ? null
                : T("Paramètres > Système > Écran > Graphiques > « Modifier les paramètres graphiques par défaut », puis redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »)."),
            SettingsPage = enabled.Value ? null : DefaultGraphicsSettingsPage,
            Fixable = !enabled.Value && needsFrameGeneration,
        };
    }

    // ----- Resizable BAR -----

    /// <summary>Taille classique de la fenêtre mémoire sans Resizable BAR ; au-delà, MAUS le déduit actif (annoncé par ThresholdNotes).</summary>
    internal const int ResizableBarMinMiB = 256;

    private Finding DetectResizableBar(AuditContext context, GpuDriverCatalog catalog, GpuDevice gpu, IReadOnlyList<GpuDevice> all, NvidiaSmiData smi, int? startupMode)
    {
        var id = $"M09.resizable-bar.{gpu.Slug}";
        var title = $"Resizable BAR : {gpu.Name}";
        var capable = catalog.IsResizableBarCapable(gpu.Vendor, gpu.Name);
        var explanation = T("Resizable BAR (Smart Access Memory chez AMD) permet au processeur d'accéder à toute la mémoire de la carte graphique d'un coup. " +
                                   "Le gain dépend des jeux, avec parfois une légère baisse : le benchmark de l'Atelier, lancé avant puis après, le mesure sur votre PC. Intel le requiert pour des performances optimales sur Arc.");

        long? barMiB = null;
        if (gpu.Vendor == HardwareVendor.Nvidia)
        {
            barMiB = MatchNvidia(gpu, all, smi.Bar1, b => b.BusNumber)?.TotalMiB;
        }

        // Sans Resizable BAR, une carte récente donne une fenêtre de 256 Mio sur sa mémoire, plus grande que ses autres fenêtres.
        barMiB ??= _memory.LargestWindow(gpu.Info.PnpDeviceId) / (1024 * 1024);

        if (!capable)
        {
            // La liste du catalogue ne contient que des cartes compatibles connues : une carte absente (plus récente, ou oubliée)
            // n'est pas pour autant incompatible.
            return new Finding
            {
                Id = id,
                Title = title,
                Category = SettingsCategory,
                Status = FindingStatus.Info,
                Current = barMiB is > ResizableBarMinMiB ? T("actif (fenêtre de {0} Mio)", barMiB) : T("carte absente de la liste de MAUS : MAUS ne sait pas si elle le prend en charge"),
                Explanation = explanation,
            };
        }

        if (barMiB is null)
        {
            return Finding.Unknown(id, title, T("Taille de la fenêtre mémoire de la carte illisible."), SettingsCategory);
        }

        var active = barMiB > ResizableBarMinMiB;
        var vram = ReadVramMiB(context.Registry, gpu);
        var laptop = context.Hardware.IsLaptop;
        var external = IsExternal(gpu);

        // Mode BIOS hérité : couper le CSM empêcherait ce Windows de démarrer (voir StartupMode ; ASUS dit de même pour Resizable BAR,
        // https://www.asus.com/jp/support/FAQ/1046107/). Le constat informe, sans réglage à faire.
        var legacy = startupMode == StartupMode.Legacy;

        // Conditions en plus du BIOS : page de NVIDIA lue le 22/12/2026, sans citer de génération de processeur (sa liste date de 2021).
        // https://www.nvidia.com/en-gb/geforce/news/geforce-rtx-30-series-resizable-bar-support.md
        return new Finding
        {
            Id = id,
            Title = title,
            Category = SettingsCategory,
            Status = active ? FindingStatus.Ok : laptop || legacy || external ? FindingStatus.Info : FindingStatusExtensions.ForDeviation(Severity.Low),
            Severity = Severity.Low,
            Current = active ? T("actif (fenêtre de {0} Mio)", barMiB) : T("inactif (fenêtre de {0} Mio)", barMiB),
            Expected = vram is null ? T("actif") : T("actif (fenêtre proche de la mémoire de la carte, {0} Mio)", vram),
            Explanation = explanation,
            Advice = active
                ? null
                : external
                    ? T("Carte graphique dans un boîtier externe (Thunderbolt ou USB4) : par le câble, Resizable BAR peut rester inactif même quand le BIOS le permet. Ce n'est pas une panne.")
                : legacy
                    ? T("Resizable BAR demande le mode UEFI, et Windows a démarré ici en mode BIOS hérité (CSM).") + " " + StartupMode.LegacyAdvice(context.Hardware.IsVirtualMachine)
                : laptop
                    ? T("Sur un portable, ce réglage dépend du fabricant : s'il n'apparaît pas dans le BIOS, il n'y a rien à régler.")
                    : StartupMode.BeforeChanging(startupMode) + " " + T("Resizable BAR s'active dans le BIOS : « Above 4G Decoding » et « Re-Size BAR Support » activés, CSM désactivé (démarrage UEFI). " +
                      "Ces réglages sont guidés, jamais appliqués par MAUS.") +
                      " " + T("Il faut aussi un processeur et une carte mère compatibles, et certaines GeForce RTX 30 demandent une mise à jour du logiciel interne de la carte par son fabricant : " +
                      "si les réglages sont déjà faits et que cette ligne ne change pas, il n'y a rien d'autre à régler dans le BIOS.") +
                      " " + StartupMode.IfItNoLongerStarts,
        };
    }

    // ----- Windows Update -----

    private static Finding DetectWindowsUpdateDrivers(AuditContext context)
    {
        const string id = "M09.windows-update-drivers";
        var title = T("Pilotes installés par Windows Update");
        int? value;
        try
        {
            value = context.Registry.GetDword(RegistryHive.LocalMachine, WindowsUpdatePolicyKey, "ExcludeWUDriversInQualityUpdate");
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, UpdateCategory);
        }

        var home = context.Windows.IsHomeEdition;
        var excluded = value == 1 && !home;
        return new Finding
        {
            Id = id,
            Title = title,
            Category = UpdateCategory,
            Status = FindingStatus.Info,
            Current = excluded
                ? T("exclus (stratégie ExcludeWUDriversInQualityUpdate)")
                : value == 1 ? T("stratégie présente mais sans effet sur l'édition Famille") : T("autorisés (réglage par défaut)"),
            Expected = T("au choix de l'utilisateur (autorisés par défaut)"),
            Explanation = T("Windows Update peut remplacer un pilote graphique installé à la main par une autre version. " +
                          "La stratégie ExcludeWUDriversInQualityUpdate (Pro, Entreprise et Éducation) exclut tous les pilotes de Windows Update : " +
                          "elle bloque donc aussi ceux de vos autres périphériques."),
            Advice = excluded
                ? T("Mettez vous-même à jour les pilotes de vos périphériques (carte graphique, Wi-Fi, audio, chipset) : voir aussi les Modules 3 et 17.")
                : home
                    ? T("Sur l'édition Famille, seul le réglage « Paramètres d'installation de périphérique » limite les pilotes automatiques.")
                    : T("Si Windows Update remplace votre pilote graphique, une stratégie de Windows peut l'empêcher d'installer des pilotes, pour tous les périphériques à la fois.") + AdviceTexts.OfferText(context),
            Fixable = !home,
        };
    }

    private static Finding DetectDeviceInstallationSettings(AuditContext context)
    {
        const string id = "M09.device-installation-settings";
        var title = T("Téléchargement automatique des pilotes de périphériques");
        int? value;
        try
        {
            value = context.Registry.GetDword(RegistryHive.LocalMachine, DriverSearchingKey, "SearchOrderConfig");
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, UpdateCategory);
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = UpdateCategory,
            Status = FindingStatus.Info,
            Current = value == 0 ? T("désactivé (SearchOrderConfig = 0)") : T("activé (réglage par défaut)"),
            Expected = T("au choix de l'utilisateur"),
            Explanation = T("Le réglage « Paramètres d'installation de périphérique » (Panneau de configuration > Système) laisse Windows télécharger " +
                          "les applications et pilotes des fabricants. Son effet sur les pilotes graphiques n'est que partiel."),
            Fixable = context.Windows.IsHomeEdition,
        };
    }

    // ----- Lectures -----

    private static async Task<NvidiaSmiData> ReadNvidiaSmiAsync(ICommandRunner commands, CancellationToken cancellationToken)
    {
        // Délai dépassé : nvidia-smi est bloqué, les appels suivants attendraient autant ; les valeurs ont toutes un repli.
        var query = await RunAsync(commands, NvidiaSmiQueryArguments, cancellationToken).ConfigureAwait(false);
        if (query.TimedOut)
        {
            return NvidiaSmiData.Empty;
        }

        var memory = await RunAsync(commands, NvidiaSmiMemoryArguments, cancellationToken).ConfigureAwait(false);
        var pcie = memory.TimedOut ? default : await RunAsync(commands, NvidiaSmiPcieArguments, cancellationToken).ConfigureAwait(false);
        return new NvidiaSmiData(
            query.Output is null ? [] : GpuParsers.ParseNvidiaSmiQuery(query.Output),
            memory.Output is null ? [] : GpuParsers.ParseNvidiaBar1(memory.Output),
            pcie.Output is null ? [] : GpuParsers.ParseNvidiaPcie(pcie.Output));
    }

    private static async Task<(string? Output, bool TimedOut)> RunAsync(ICommandRunner commands, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        try
        {
            var result = await commands.RunAsync("nvidia-smi", arguments, CommandTimeout, cancellationToken).ConfigureAwait(false);
            return (result is { TimedOut: false, ExitCode: 0 } ? result.StandardOutput : null, result.TimedOut);
        }
        catch (Exception ex) when (ex is DataSourceUnavailableException or InvalidOperationException or MausAccessDeniedException)
        {
            return (null, false);
        }
    }

    /// <summary>Correspondance entre une carte NVIDIA et une ligne de nvidia-smi : par numéro de bus, sinon s'il n'y en a qu'une de chaque.</summary>
    private static T? MatchNvidia<T>(GpuDevice gpu, IReadOnlyList<GpuDevice> all, IReadOnlyList<T> entries, Func<T, int?> busOf)
        where T : class
    {
        if (gpu.BusNumber is { } bus && entries.FirstOrDefault(e => busOf(e) == bus) is { } byBus)
        {
            return byBus;
        }

        return entries.Count == 1 && all.Count(g => g.Vendor == HardwareVendor.Nvidia) == 1 ? entries[0] : null;
    }

    internal static string DeviceQuery(string pnpDeviceId) =>
        $"SELECT * FROM Win32_PnPEntity WHERE PNPDeviceID = '{GpuParsers.EscapeWql(pnpDeviceId)}'";

    private static Dictionary<string, CimRow> ReadDeviceProperties(ICimReader cim, string pnpDeviceId)
    {
        var properties = new Dictionary<string, CimRow>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(pnpDeviceId))
        {
            return properties;
        }

        try
        {
            // Sans liste de clés, la méthode renvoie toutes les propriétés : une clé inconnue ferait échouer tout l'appel.
            var output = cim.InvokeMethod(DeviceQuery(pnpDeviceId), "GetDeviceProperties");
            foreach (var row in output?.GetRows("deviceProperties") ?? [])
            {
                if (row.GetString("KeyName") is { } key)
                {
                    properties.TryAdd(key, row);
                }
            }
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            // Propriétés indisponibles : les contrôles concernés passent en « indéterminé ».
        }

        return properties;
    }

    private static long? ReadVramMiB(IRegistryReader registry, GpuDevice gpu)
    {
        if (gpu.DriverKey is not { } key)
        {
            return null;
        }

        try
        {
            return registry.GetValue(RegistryHive.LocalMachine, key, "HardwareInformation.qwMemorySize") switch
            {
                long bytes when bytes > 0 => bytes / (1024 * 1024),
                int bytes when bytes > 0 => bytes / (1024 * 1024),
                _ => null,
            };
        }
        catch (MausAccessDeniedException)
        {
            return null;
        }
    }

    private static string? ReadDriverKeyString(IRegistryReader registry, GpuDevice gpu, string name)
    {
        if (gpu.DriverKey is not { } key)
        {
            return null;
        }

        return RegistryReaderExtensions.OrNull(() => registry.GetString(RegistryHive.LocalMachine, key, name)?.Trim() is { Length: > 0 } value ? value : null);
    }

    private static bool IsReadFailure(Exception ex) =>
        ex is MausAccessDeniedException or DataSourceUnavailableException or ManagementException or COMException or UnauthorizedAccessException;

    private static (int Vendor, int Device)? PciIds(string pnpDeviceId)
    {
        var match = PciIdPattern().Match(pnpDeviceId);
        return match.Success
            ? (int.Parse(match.Groups["ven"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture), int.Parse(match.Groups["dev"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
            : null;
    }

    private static string VendorLabel(HardwareVendor vendor) => vendor switch
    {
        HardwareVendor.Nvidia => "NVIDIA",
        HardwareVendor.Amd => "AMD",
        HardwareVendor.Intel => "Intel",
        _ => T("graphique"),
    };

    /// <summary>Date courte dans la langue de MAUS (24/09/2026 en français, 9/24/2026 en anglais), jamais un format figé.</summary>
    private static string FormatDate(DateTime date) => date.ToString("d", Culture);

    /// <inheritdoc cref="FormatDate(DateTime)"/>
    private static string FormatDate(DateOnly date) => date.ToString("d", Culture);

    [GeneratedRegex(@"VEN_(?<ven>[0-9A-F]{4})&DEV_(?<dev>[0-9A-F]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex PciIdPattern();

    private sealed record DriverVersions(string? InstalledLabel, Version? Installed, string? LatestLabel, Version? Latest, string? WindowsVersion);

    private sealed record NvidiaSmiData(IReadOnlyList<NvidiaSmiGpu> Gpus, IReadOnlyList<NvidiaBar1> Bar1, IReadOnlyList<NvidiaPcieLink> Pcie)
    {
        public static NvidiaSmiData Empty { get; } = new([], [], []);
    }

    /// <summary>Carte graphique PCI enrichie des détails WMI et des propriétés de périphérique.</summary>
    private sealed record GpuDevice(GpuInfo Info, string Slug, IReadOnlyDictionary<string, CimRow> Properties)
    {
        public string Name => Info.Name;

        public HardwareVendor Vendor => Info.Vendor;

        public bool IsIntegrated => Info.IsIntegrated;

        /// <summary>Carte graphique de base Microsoft : pilote de secours <c>display.inf</c>, nom traduit selon la langue.</summary>
        public bool IsBasicDriver =>
            string.Equals(Info.InfFilename, "display.inf", StringComparison.OrdinalIgnoreCase) ||
            Name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase) ||
            Name.Contains("de base Microsoft", StringComparison.OrdinalIgnoreCase);

        public int? BusNumber => GetProperty("DEVPKEY_Device_BusNumber") is { } bus ? (int)bus : null;

        /// <summary>Clé du pilote sous <c>Control\Class</c>, d'après <c>DEVPKEY_Device_Driver</c>.</summary>
        public string? DriverKey =>
            Properties.TryGetValue("DEVPKEY_Device_Driver", out var row) && row.GetString("Data") is { Length: > 0 } driver
                ? $@"SYSTEM\CurrentControlSet\Control\Class\{driver}"
                : null;

        public long? GetProperty(string key) => Properties.TryGetValue(key, out var row) ? row.GetInt64("Data") : null;

        public bool? GetFlag(string key) => Properties.TryGetValue(key, out var row) ? row.GetBool("Data") : null;
    }
}
