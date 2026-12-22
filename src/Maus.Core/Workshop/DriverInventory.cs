using System.Text.RegularExpressions;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Familles de périphériques, dans l'ordre d'affichage de la liste des pilotes.</summary>
public enum DriverGroup
{
    Graphics,
    Monitor,
    Audio,
    Network,
    Bluetooth,
    Storage,
    Usb,
    Input,
    Camera,
    Chipset,
    Other,
}

/// <summary>Pilote installé pour un périphérique, tel que Windows le décrit (<c>Win32_PnPSignedDriver</c>).</summary>
/// <param name="InstanceId">Identifiant d'instance du périphérique (<c>PCI\VEN_…\…</c>), utilisé par <c>pnputil</c>.</param>
/// <param name="InfName">Paquet du pilote : <c>oem12.inf</c> pour un pilote tiers, <c>display.inf</c> pour un pilote de Windows.</param>
public sealed partial record DriverEntry(
    string Device,
    string? Class,
    DriverGroup Group,
    string InstanceId,
    string? Version,
    DateTime? Date,
    string? Provider,
    string? Manufacturer,
    string? InfName,
    bool? IsSigned,
    string? Signer)
{
    /// <summary>Pilote ajouté au magasin de pilotes (<c>oem#.inf</c>) : sauvegardable et supprimable par <c>pnputil</c>.</summary>
    public bool IsThirdPartyPackage => InfName is not null && OemInf().IsMatch(InfName);

    /// <summary>
    /// Affichage créé par un logiciel (casque, bureau à distance…), pas une carte : Windows le range pourtant parmi les cartes
    /// graphiques. Une vraie carte n'est pas toujours sur le bus PCI (puce ARM, adaptateur USB) : seuls ROOT et SWD désignent un logiciel.
    /// </summary>
    public bool IsVirtualDisplay => Group == DriverGroup.Graphics
        && (InstanceId.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) || InstanceId.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"\Aoem\d{1,5}\.inf\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    internal static partial Regex OemInf();
}

/// <summary>
/// Liste complète des pilotes installés, en lecture seule, par la classe WMI <c>Win32_PnPSignedDriver</c> : périphérique,
/// famille, version, date, éditeur, paquet (.inf) et signature. Aucun pilote n'est chargé, rien n'est modifié.
/// </summary>
public static class DriverInventoryReader
{
    internal const string DriverQuery =
        "SELECT DeviceName, FriendlyName, DeviceClass, DeviceID, DriverVersion, DriverProviderName, Manufacturer, InfName, IsSigned, Signer FROM Win32_PnPSignedDriver";

    /// <param name="dates">Dates du Gestionnaire de périphériques (<see cref="CfgMgrDriverDateSource"/>) ; sans elle, pas de date :
    /// celle de <c>Win32_PnPSignedDriver</c> inverse parfois le jour et le mois.</param>
    public static IReadOnlyList<DriverEntry> Read(ICimReader cim, IDriverDateSource? dates = null)
    {
        ArgumentNullException.ThrowIfNull(cim);

        IReadOnlyList<CimRow> rows;
        try
        {
            rows = cim.Query(DriverQuery);
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            return [];
        }

        return rows
            .Select(row =>
            {
                var name = Clean(row.GetString("FriendlyName")) ?? Clean(row.GetString("DeviceName"));
                var id = Clean(row.GetString("DeviceID"));
                if (name is null || id is null)
                {
                    return null;
                }

                var cls = Clean(row.GetString("DeviceClass"));
                return new DriverEntry(
                    name,
                    cls,
                    GroupOf(cls),
                    id,
                    Clean(row.GetString("DriverVersion")),
                    dates?.DriverDate(id),
                    Clean(row.GetString("DriverProviderName")),
                    Clean(row.GetString("Manufacturer")),
                    Clean(row.GetString("InfName")),
                    row.GetBool("IsSigned"),
                    Clean(row.GetString("Signer")));
            })
            .OfType<DriverEntry>()
            .DistinctBy(d => d.InstanceId, StringComparer.OrdinalIgnoreCase)
            .OrderBy(d => d.Group)
            .ThenBy(d => d.IsVirtualDisplay)
            .ThenBy(d => d.Device, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Famille d'après la classe de périphérique de Windows (noms des classes d'installation, en majuscules chez WMI).</summary>
    public static DriverGroup GroupOf(string? deviceClass) => deviceClass?.ToUpperInvariant() switch
    {
        "DISPLAY" => DriverGroup.Graphics,
        "MONITOR" => DriverGroup.Monitor,
        "MEDIA" or "AUDIOENDPOINT" => DriverGroup.Audio,
        "NET" or "NETSERVICE" or "NETTRANS" or "NETCLIENT" => DriverGroup.Network,
        "BLUETOOTH" => DriverGroup.Bluetooth,
        "HDC" or "SCSIADAPTER" or "DISKDRIVE" or "VOLUME" or "STORAGEVOLUME" or "CDROM" or "SDHOST" => DriverGroup.Storage,
        "USB" or "USBDEVICE" => DriverGroup.Usb,
        "HIDCLASS" or "KEYBOARD" or "MOUSE" => DriverGroup.Input,
        "CAMERA" or "IMAGE" => DriverGroup.Camera,
        "SYSTEM" or "PROCESSOR" or "FIRMWARE" or "SECURITYDEVICES" => DriverGroup.Chipset,
        _ => DriverGroup.Other,
    };

    /// <summary>Famille affichée d'un pilote : un écran virtuel n'est pas rangé avec les cartes graphiques.</summary>
    public static string FamilyName(DriverEntry driver)
    {
        ArgumentNullException.ThrowIfNull(driver);
        return driver.IsVirtualDisplay ? T("Écrans virtuels") : GroupName(driver.Group);
    }

    public static string GroupName(DriverGroup group) => group switch
    {
        DriverGroup.Graphics => T("Cartes graphiques"),
        DriverGroup.Monitor => T("Écrans"),
        DriverGroup.Audio => T("Son"),
        DriverGroup.Network => T("Réseau"),
        DriverGroup.Bluetooth => "Bluetooth",
        DriverGroup.Storage => T("Stockage"),
        DriverGroup.Usb => "USB",
        DriverGroup.Input => T("Clavier, souris et manettes"),
        DriverGroup.Camera => T("Caméras"),
        DriverGroup.Chipset => T("Chipset, processeur et système"),
        _ => T("Autres"),
    };

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}

/// <summary>Âge des pilotes, sans seuil « trop vieux » (aucune source n'en donne un) : l'âge est montré tel quel.</summary>
public static class DriverAge
{
    /// <summary>
    /// Date donnée volontairement aux pilotes livrés avec Windows (sortie de Windows Vista) pour que les pilotes des fabricants
    /// gardent la priorité : elle ne dit rien de leur âge réel (Raymond Chen, Microsoft, « The Old New Thing », 08/02/2017).
    /// </summary>
    public static DateTime WindowsConventionalDate { get; } = new(2006, 6, 21);

    /// <summary>
    /// Date de fondation d'Intel, donnée volontairement aux fichiers de son « Chipset Device Software » pour qu'ils passent après
    /// tout autre pilote (Intel, article 000095169, « Why Is There a Date of 1968 in the Intel Chipset Device Software Utility? »).
    /// </summary>
    public static DateTime IntelConventionalDate { get; } = new(1968, 7, 18);

    /// <summary>Le 01/01/1970, début du compteur de temps des programmes : un paquet qui ne donne pas de vraie date, chez n'importe quel éditeur.</summary>
    public static DateTime NoRealDate { get; } = new(1970, 1, 1);

    /// <summary>Date de convention (Microsoft 2006, Intel 1968, ou pas de vraie date) : elle ne dit rien de l'âge réel du pilote.</summary>
    public static bool HasConventionalDate(DriverEntry driver)
    {
        ArgumentNullException.ThrowIfNull(driver);
        return ConventionOf(driver) is not null;
    }

    /// <summary>Âge lisible (« 3 ans », « 8 mois », « 1 mois », « moins d'un mois »), ou la mention d'une date de convention.</summary>
    public static string Describe(DriverEntry driver, DateTime today)
    {
        ArgumentNullException.ThrowIfNull(driver);

        if (driver.Date is not { } date)
        {
            return "—";
        }

        if (ConventionOf(driver) is { } convention)
        {
            return convention;
        }

        var months = ((today.Year - date.Year) * 12) + today.Month - date.Month - (today.Day < date.Day ? 1 : 0);
        return months switch
        {
            < 1 => T("moins d'un mois"),
            1 => T("1 mois"),
            < 12 => T("{0} mois", months),
            < 24 => T("1 an"),
            _ => T("{0} ans", months / 12),
        };
    }

    /// <summary>Pilote de fabricant (hors Microsoft, hors date de convention) le plus ancien, ou <c>null</c>.</summary>
    public static DriverEntry? OldestVendorDriver(IEnumerable<DriverEntry> drivers) =>
        drivers.Where(d => d.Date is not null && !Mentions(d, "Microsoft") && !HasConventionalDate(d)).MinBy(d => d.Date);

    public static int UnsignedCount(IEnumerable<DriverEntry> drivers) => drivers.Count(d => d.IsSigned == false);

    private static string? ConventionOf(DriverEntry driver) => driver.Date?.Date switch
    {
        { } day when day == WindowsConventionalDate && Mentions(driver, "Microsoft") => T("date de convention de Windows"),
        { } day when day == IntelConventionalDate && Mentions(driver, "Intel") => T("date de convention d'Intel"),
        { } day when day == NoRealDate => T("pas de vraie date"),
        _ => null,
    };

    private static bool Mentions(DriverEntry driver, string vendor) =>
        (driver.Provider ?? string.Empty).Contains(vendor, StringComparison.OrdinalIgnoreCase)
        || (driver.Manufacturer ?? string.Empty).Contains(vendor, StringComparison.OrdinalIgnoreCase);
}
