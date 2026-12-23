using System.Text.RegularExpressions;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M17Devices;

/// <summary>
/// Module 17 — Périphériques et pilotes : les appareils que le Gestionnaire de périphériques marque d'un point d'exclamation,
/// avec leur code d'erreur expliqué et la marche à suivre, et les pilotes que Windows refuse. Lecture seule ; MAUS n'installe aucun pilote.
/// </summary>
public sealed partial class DevicesModule : IAuditModule
{
    internal const string ProblemQuery =
        "SELECT Name, PNPDeviceID, PNPClass, ConfigManagerErrorCode, Present FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0";

    /// <summary>Codes sans intérêt : appareil débranché, retiré en toute sécurité, arrêt de Windows en cours.</summary>
    internal static readonly HashSet<long> Ignored = [45, 46, 47];

    /// <summary>Codes qui ne sont pas des pannes : redémarrage attendu, appareil en attente ou en cours de réinitialisation, débogueur.</summary>
    internal static readonly HashSet<long> Transient = [14, 51, 53, 54];

    private static string Category => T("Périphériques");

    /// <summary>Page « Mises à jour facultatives » de Windows Update, où Windows propose des pilotes.</summary>
    private const string OptionalUpdatesPage = "ms-settings:windowsupdate-optionalupdates";

    public string Id => "M17";

    public string Title => T("Périphériques et pilotes");

    public int Order => 170;

    public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        Finding[] driverPolicy = context.Windows.Build is > 0 and < DriverPolicyBuild
            ? []
            : [Finding.Guard(DriverPolicyId, DriverPolicyTitle, Category, () => DetectDriverPolicy(context))];
        IReadOnlyList<CimRow> rows;
        try
        {
            rows = context.Cim.Query(ProblemQuery);
        }
        catch (MausAccessDeniedException)
        {
            return Result([Finding.AdminRequired("M17.devices", T("Périphériques en erreur"), Category), .. driverPolicy]);
        }
        catch (DataSourceUnavailableException ex)
        {
            return Result([Finding.Unknown("M17.devices", T("Périphériques en erreur"), T("La liste des périphériques n'a pas pu être lue : {0}", ex.Message), Category), .. driverPolicy]);
        }

        var devices = rows
            .Select(r => new Device(r.GetString("Name")?.Trim() ?? T("périphérique sans nom"), r.GetString("PNPDeviceID") ?? string.Empty, r.GetString("PNPClass") ?? string.Empty, r.GetInt64("ConfigManagerErrorCode") ?? 0, r.GetBool("Present") ?? true))
            .Where(d => d.Present && d.Code != 0 && !Ignored.Contains(d.Code))
            .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var failing = devices.Where(d => d.Code != 22 && !Transient.Contains(d.Code)).ToList();
        var disabled = devices.Where(d => d.Code == 22).ToList();
        var waiting = devices.Where(d => Transient.Contains(d.Code)).ToList();

        var findings = new List<Finding> { Summary(failing, disabled, waiting) };
        findings.AddRange(DeviceFindingId.ForEach(failing.Select(d => d.PnpId.Length > 0 ? d.PnpId : d.Name).ToList()).Zip(failing, (id, device) => Describe(device, id)));
        if (UnsignedDrivers(context.Cim) is { } unsigned)
        {
            findings.Add(unsigned);
        }

        findings.AddRange(driverPolicy);

        if (disabled.Count > 0)
        {
            findings.Add(new Finding
            {
                Id = "M17.disabled",
                Title = T("Périphériques désactivés"),
                Category = Category,
                Status = FindingStatus.Info,
                Current = string.Join(", ", disabled.Select(d => d.Name)),
                Explanation = T("Ces appareils ont été désactivés dans le Gestionnaire de périphériques, par vous, par un outil ou par le fabricant. Ce n'est pas une panne ; certains outils d'« optimisation » désactivent ainsi des appareils utiles (Bluetooth, webcam, lecteur de cartes)."),
                Advice = T("Si l'un d'eux vous manque : Gestionnaire de périphériques (clic droit sur Démarrer), clic droit sur l'appareil, « Activer le périphérique »."),
            });
        }

        return Result([.. findings]);
    }

    /// <summary>
    /// Pilotes sans signature numérique reconnue (<c>Win32_PnPSignedDriver.IsSigned</c>). La signature permet à Windows de
    /// vérifier l'intégrité du paquet et l'identité de son éditeur (Microsoft Learn, « Driver Signing ») ; son absence n'est pas
    /// une panne, d'où une simple information. <c>null</c> si la liste des pilotes est illisible.
    /// </summary>
    private static Finding? UnsignedDrivers(ICimReader cim)
    {
        var drivers = Workshop.DriverInventoryReader.Read(cim);
        if (drivers.Count == 0)
        {
            return null;
        }

        var unsigned = drivers.Where(d => d.IsSigned == false).ToList();
        return new Finding
        {
            Id = Follow.WhatChanged.DriversFindingId,
            Title = T("Pilotes sans signature numérique"),
            Category = Category,
            Status = unsigned.Count == 0 ? FindingStatus.Ok : FindingStatus.Info,
            Current = unsigned.Count == 0
                ? T("aucun, sur {0} pilotes", drivers.Count)
                : T("{0} sur {1} : {2}", unsigned.Count, drivers.Count, string.Join(", ", unsigned.Take(8).Select(d => d.Device))),
            Expected = T("aucun"),
            Explanation = T("La signature numérique d'un pilote permet à Windows de vérifier qui l'a publié et qu'il n'a pas été modifié. "
                + "Un pilote sans signature n'est pas forcément en panne, mais son origine n'est pas garantie."),
            Advice = unsigned.Count == 0
                ? null
                : T("Vérifiez qu'ils viennent bien du fabricant de l'appareil (Atelier > Pilotes, bouton « Voir les pilotes non signés ») ; sinon, réinstallez le pilote depuis le site du fabricant."),
            Followed = Follow.WhatChanged.KeptDrivers(drivers),
        };
    }

    private static Task<IReadOnlyList<Finding>> Result(params Finding[] findings) => Task.FromResult<IReadOnlyList<Finding>>(findings);

    private static Finding Summary(List<Device> failing, List<Device> disabled, List<Device> waiting) => new()
    {
        Id = "M17.devices",
        Title = T("Périphériques en erreur"),
        Category = Category,
        // Le résumé informe : chaque appareil en panne porte déjà sa gravité dans son propre constat.
        Status = failing.Count == 0 ? FindingStatus.Ok : FindingStatus.Info,
        Severity = Severity.Medium,
        Current = failing.Count == 0
            ? T("aucun périphérique en erreur")
            : T("{0} périphérique(s) en erreur", failing.Count),
        Expected = T("aucun périphérique en erreur"),
        Explanation = T("Un périphérique en erreur (point d'exclamation dans le Gestionnaire de périphériques) ne fonctionne pas, ou mal : son, Wi-Fi, Bluetooth, webcam, ports USB, lecteur de cartes… Chaque appareil est détaillé ci-dessous avec son code d'erreur expliqué.")
            + (waiting.Count > 0 ? " " + T("En attente d'un redémarrage ou d'une réinitialisation : {0}.", string.Join(", ", waiting.Select(d => d.Name))) : string.Empty)
            + (disabled.Count > 0 ? " " + Plural(disabled.Count, T("{0} appareil désactivé, listé à part."), T("{0} appareils désactivés, listés à part.")) : string.Empty),
        Advice = failing.Count == 0 ? null : T("Préférez Windows Update (Paramètres > Windows Update > Options avancées > Mises à jour facultatives) ou le site du fabricant du PC. Évitez les logiciels « de mise à jour de pilotes » : ils installent parfois des pilotes inadaptés."),
        SettingsPage = failing.Count == 0 ? null : OptionalUpdatesPage,
    };

    private static Finding Describe(Device device, string id)
    {
        var (meaning, advice, settingsPage) = Explain(device.Code);
        var critical = device.Class is "Display" or "SCSIAdapter" or "HDC" && device.Code is 10 or 28 or 31 or 39 or 43;
        var severity = critical ? Severity.High : Severity.Medium;
        return new Finding
        {
            Id = id,
            Title = T("Périphérique en erreur : {0}", device.Name),
            Category = Category,
            Status = FindingStatusExtensions.ForDeviation(severity),
            Severity = severity,
            Current = T("code {0} : {1}", device.Code, meaning),

            // Le code 44 s'écrivait autrefois avec le texte général : une marque « voulu » posée sur ce texte tient toujours.
            FormerCurrent = device.Code == 44 ? T("code {0} : {1}", device.Code, T("erreur signalée par Windows")) : null,
            Expected = T("fonctionne normalement"),
            Explanation = T("Windows signale ce code d'erreur pour l'appareil « {0} » ({1}).", device.Name, ClassLabel(device.Class))
                + (critical ? " " + T("C'est un composant essentiel : sans lui, l'affichage ou les disques peuvent fonctionner en mode dégradé.") : string.Empty)
                + (ModelReference(device.PnpId) is { } reference ? " " + T("Référence du composant : « {0} ». Elle aide à trouver le bon pilote.", reference) : string.Empty),
            ExplanationHasPcData = true,
            Advice = advice,
            SettingsPage = settingsPage,
        };
    }

    /// <summary>
    /// Fabricant et modèle du composant, relus dans l'identifiant de Windows (Microsoft Learn, « Identifiers for PCI Devices » et
    /// « Standard USB Identifiers » : quatre chiffres hexadécimaux chacun). La référence est recomposée à partir de ces deux codes,
    /// sans recopier un morceau de l'identifiant : la suite peut être un numéro de série et, pour un appareil Bluetooth
    /// (BTHENUM, BTHLE, HID), une adresse. Tout autre bus : <c>null</c>. De même pour le fabricant USB 0000 : Windows donne ce code
    /// à un appareil qui n'a pas pu se présenter (Microsoft, blog USB, « Why is my USB device not detected or comes up as unknown
    /// device »), il ne désigne aucun composant.
    /// </summary>
    internal static string? ModelReference(string pnpId)
    {
        if (PciModel().Match(pnpId) is { Success: true } pci)
        {
            return $@"PCI\VEN_{pci.Groups[1].Value}&DEV_{pci.Groups[2].Value}".ToUpperInvariant();
        }

        return UsbModel().Match(pnpId) is { Success: true } usb && usb.Groups[1].Value != "0000"
            ? $@"USB\VID_{usb.Groups[1].Value}&PID_{usb.Groups[2].Value}".ToUpperInvariant()
            : null;
    }

    [GeneratedRegex(@"\APCI\\VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})(?![0-9A-Z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PciModel();

    [GeneratedRegex(@"\AUSB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})(?![0-9A-Z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UsbModel();

    /// <summary>
    /// Sens du code d'erreur, marche à suivre (codes documentés par Microsoft pour le Gestionnaire de périphériques) et page
    /// des Paramètres quand la marche à suivre y renvoie.
    /// </summary>
    internal static (string Meaning, string Advice, string? SettingsPage) Explain(long code) => code switch
    {
        1 or 19 or 40 => (T("configuration du pilote incomplète ou abîmée"),
            T("Désinstallez le périphérique (clic droit > Désinstaller l'appareil) puis redémarrez (et non « Arrêter ») : Windows le réinstalle tout seul. Sinon, installez le pilote du fabricant."), null),
        3 => (T("pilote endommagé, ou mémoire insuffisante"), T("Fermez des applications, redémarrez (et non « Arrêter »), puis réinstallez le pilote si l'erreur revient."), null),
        10 => (T("le périphérique ne peut pas démarrer"),
            T("Débranchez et rebranchez l'appareil (autre port USB si possible), redémarrez (et non « Arrêter »), puis mettez à jour ou réinstallez son pilote."), null),
        12 or 16 or 29 or 33 or 34 or 35 or 36 => (T("ressources matérielles introuvables ou désactivées dans le BIOS"),
            T("Vérifiez que l'appareil est activé dans le BIOS et mettez le BIOS à jour (Module 8) ; retirez les cartes d'extension inutilisées."), null),
        18 or 39 or 41 => (T("pilote absent, endommagé ou incompatible"),
            T("Réinstallez le pilote : désinstallez l'appareil (en cochant la suppression du pilote si proposée), redémarrez (et non « Arrêter »), puis installez le pilote du fabricant."), null),
        21 => (T("Windows est en train de supprimer ce périphérique"), T("Attendez quelques secondes puis redémarrez si l'erreur reste affichée."), null),
        24 or 42 => (T("périphérique absent, en double ou mal installé"), T("Débranchez-le, redémarrez (et non « Arrêter »), puis rebranchez-le. S'il est intégré au PC, installez le pilote de puce (chipset) du fabricant."), null),
        28 => (T("aucun pilote installé"),
            T("Cherchez le pilote dans Windows Update (Options avancées > Mises à jour facultatives), puis sur le site du fabricant du PC ou de la carte mère."), OptionalUpdatesPage),
        31 or 37 or 38 => (T("Windows ne peut pas charger le pilote"), T("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »). Si l'erreur reste, réinstallez le pilote du fabricant."), null),
        32 => (T("pilote ou service désactivé"), T("Un outil a probablement désactivé le service de ce pilote. Réinstallez le pilote, ou restaurez le point de restauration d'avant le réglage."), null),
        43 => (T("Windows a arrêté ce périphérique car il a signalé des problèmes"),
            T("Débranchez-le et rebranchez-le, mettez son pilote à jour. Pour une carte graphique : pilote propre (Module 9), vérifiez son alimentation et sa température ; si l'erreur persiste, la carte peut être défaillante."), null),
        44 => (T("arrêté par une application ou un service"), T("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »). Si l'erreur revient, mettez à jour le pilote depuis le site du fabricant."), null),
        48 => (T("pilote bloqué car il pose des problèmes connus"), T("Installez une version récente du pilote depuis le site du fabricant : Windows bloque les anciennes versions connues pour poser problème."), null),
        49 => (T("registre système trop volumineux"), T("Désinstallez les périphériques qui ne sont plus utilisés (menu Affichage > Afficher les périphériques cachés), puis redémarrez (et non « Arrêter »)."), null),
        52 => (T("signature numérique du pilote invérifiable"),
            T("Installez un pilote signé depuis le site du fabricant ; un pilote non signé peut aussi être bloqué par Secure Boot ou l'intégrité de la mémoire (Module 13)."), null),
        _ => (T("erreur signalée par Windows"), T("Ouvrez le Gestionnaire de périphériques, double-cliquez sur l'appareil pour lire l'erreur, puis mettez à jour ou réinstallez son pilote."), null),
    };

    private static string ClassLabel(string pnpClass) => pnpClass switch
    {
        "Display" => T("carte graphique"),
        "Net" => T("réseau"),
        "Bluetooth" => "Bluetooth",
        "MEDIA" or "AudioEndpoint" => T("son"),
        "USB" or "USBDevice" => "USB",
        "Camera" or "Image" => T("caméra"),
        "HIDClass" or "Keyboard" or "Mouse" => T("clavier, souris ou manette"),
        "SCSIAdapter" or "HDC" or "DiskDrive" => T("stockage"),
        "Printer" or "PrintQueue" => T("imprimante"),
        "Biometric" => T("biométrie"),
        "System" => T("système"),
        "" => T("type inconnu"),
        _ => pnpClass,
    };

    private sealed record Device(string Name, string PnpId, string Class, long Code, bool Present);
}

/// <summary>
/// Identifiant du constat d'un appareil en erreur (0.8.7.1) : le bus lu au début de l'identifiant de Windows (« usb », « pci »,
/// « bthenum »…) et une empreinte courte. Jusqu'à la 0.8.7, il reprenait l'identifiant de Windows entier, dont la fin est le numéro
/// de série d'un appareil USB ou l'adresse d'un appareil Bluetooth : ils sortaient avec lui dans « Demander de l'aide », le CSV et
/// le JSON. L'empreinte, de 16 bits seulement, ne permet pas de les retrouver ; elle est calculée sur l'ancien identifiant, ce qui
/// permet de reprendre les marques « voulu » posées avant (<see cref="Upgrade"/>).
/// </summary>
internal static class DeviceFindingId
{
    public const string Prefix = "M17.device.";

    /// <summary>Identifiants des appareils, dans l'ordre reçu ; deux empreintes égales sur ce PC sont départagées par « .2 », « .3 »…</summary>
    public static IReadOnlyList<string> ForEach(IReadOnlyList<string> pnpIdsOrNames)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        return [.. pnpIdsOrNames.Select(value =>
        {
            var id = Of(value);
            seen[id] = seen.TryGetValue(id, out var count) ? count + 1 : 1;
            return seen[id] == 1 ? id : id + "." + seen[id].ToString(System.Globalization.CultureInfo.InvariantCulture);
        })];
    }

    /// <summary>Identifiant d'un appareil, d'après son identifiant de Windows (ou son nom, s'il n'en a pas).</summary>
    public static string Of(string pnpIdOrName) => FromLegacy(FindingSlug.Of(pnpIdOrName, 60));

    /// <summary>
    /// Marque « voulu » posée avant la 0.8.7.1 : l'ancien identifiant (sans point après le préfixe, l'ancien calcul n'en produisant
    /// jamais) devient le nouveau. Tout autre identifiant reste tel quel.
    /// </summary>
    public static string Upgrade(string findingId)
    {
        ArgumentNullException.ThrowIfNull(findingId);
        return findingId.StartsWith(Prefix, StringComparison.Ordinal) && findingId.Length > Prefix.Length && !findingId.AsSpan(Prefix.Length).Contains('.')
            ? FromLegacy(findingId[Prefix.Length..])
            : findingId;
    }

    private static string FromLegacy(string legacy)
    {
        var bus = legacy.Split('-')[0];
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(legacy));
        return Prefix + (bus.Length > 16 ? bus[..16] : bus) + "." + Convert.ToHexStringLower(hash.AsSpan(0, 2));
    }
}
