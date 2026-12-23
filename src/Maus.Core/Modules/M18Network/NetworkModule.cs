using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M18Network;

/// <summary>
/// Module 18 — Réseau : vitesse réellement négociée par le câble Ethernet, qualité et norme du Wi-Fi. Lecture seule, rien
/// n'est envoyé sur Internet. Un câble abîmé ou de mauvaise catégorie bloque souvent le lien à 100 Mb/s au lieu de 1 000.
/// </summary>
public sealed class NetworkModule : IAuditModule
{
    internal const string AdaptersQuery =
        "SELECT Name, InterfaceDescription, MediaConnectState, ReceiveLinkSpeed, NdisPhysicalMedium, HardwareInterface FROM MSFT_NetAdapter";

    /// <summary>
    /// Seconde source, demandée seulement si la première est vide. Elle compte aussi les cartes internes de Windows (« WAN Miniport »…), que
    /// MSFT_NetAdapter ne montre pas (constaté sous Windows 11 26H2) ; <c>PhysicalAdapter</c> dit si la carte est physique :
    /// https://learn.microsoft.com/windows/win32/cimwin32prov/win32-networkadapter
    /// </summary>
    internal const string PhysicalAdaptersQuery = "SELECT PhysicalAdapter FROM Win32_NetworkAdapter";

    private const long Ethernet = 14;
    private const long Wireless = 9;
    internal const long Gigabit = 1_000_000_000;
    internal const long VerySlowLink = 10_000_000;
    internal const int WeakSignalPercent = 50;

    private readonly IWifiSource _wifi;

    public NetworkModule()
        : this(new WindowsWifiSource())
    {
    }

    internal NetworkModule(IWifiSource wifi) => _wifi = wifi;

    private static string Category => T("Réseau");

    public string Id => "M18";

    public string Title => T("Réseau");

    public int Order => 180;

    public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        IReadOnlyList<CimRow> adapters;
        try
        {
            adapters = context.Cim.Query(AdaptersQuery, CimScopes.StandardCimv2);

            // Un PC sans carte réseau, ou dont le pilote manque, donne une liste vide à juste titre : l'autre source le confirme ou non.
            if (adapters.Count == 0 && context.Cim.QueryNeverEmpty(PhysicalAdaptersQuery).Any(a => a.GetBool("PhysicalAdapter") != false))
            {
                return Result(Finding.Unknown("M18.connection", T("Connexion réseau"), T("Windows connaît une carte réseau sur ce PC, mais ne donne pas son état : MAUS ne peut pas dire si elle est connectée."), Category));
            }
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            return Result(Finding.Unknown("M18.connection", T("Connexion réseau"), T("La liste des cartes réseau n'a pas pu être lue : {0}", ex.Message), Category));
        }

        var connected = adapters
            .Where(a => a.GetInt64("MediaConnectState") == 1 && a.GetBool("HardwareInterface") != false)
            .ToList();
        var findings = new List<Finding>();
        foreach (var adapter in connected.Where(a => a.GetInt64("NdisPhysicalMedium") == Ethernet))
        {
            findings.Add(DescribeEthernet(adapter));
        }

        if (connected.Any(a => a.GetInt64("NdisPhysicalMedium") == Wireless))
        {
            findings.Add(DescribeWifi(connected.First(a => a.GetInt64("NdisPhysicalMedium") == Wireless)));
        }

        if (findings.Count == 0 && connected.Count > 0)
        {
            findings.Add(new Finding
            {
                Id = "M18.connection",
                Title = T("Connexion réseau"),
                Category = Category,
                Status = FindingStatus.Info,
                Current = T("connecté par une autre liaison ({0})", string.Join(", ", connected.Select(a => a.GetString("Name") ?? a.GetString("InterfaceDescription") ?? "?"))),
                Explanation = T("Une carte réseau est connectée, mais Windows ne la donne ni comme Ethernet ni comme Wi-Fi (réseau mobile, Bluetooth, partage d'un téléphone ou type non déclaré) : MAUS ne juge pas cette liaison."),
            });
        }

        if (findings.Count == 0)
        {
            findings.Add(new Finding
            {
                Id = "M18.connection",
                Title = T("Connexion réseau"),
                Category = Category,
                Status = FindingStatus.Info,
                Current = T("aucune carte réseau physique connectée"),
                Explanation = T("Aucun câble Ethernet ni Wi-Fi n'est connecté en ce moment (ou seulement des cartes virtuelles, VPN par exemple) : rien à vérifier."),
            });
        }

        return Result([.. findings]);
    }

    private static Task<IReadOnlyList<Finding>> Result(params Finding[] findings) => Task.FromResult<IReadOnlyList<Finding>>(findings);

    private static Finding DescribeEthernet(CimRow adapter)
    {
        var name = adapter.GetString("Name") ?? "Ethernet";
        var speed = adapter.GetInt64("ReceiveLinkSpeed") ?? 0;
        var slow = speed is > 0 and < Gigabit;
        var severity = speed is > 0 and <= VerySlowLink ? Severity.Medium : Severity.Low;
        return new Finding
        {
            Id = "M18.ethernet." + Slug(name),
            Title = T("Câble Ethernet : vitesse du lien ({0})", name),
            Category = Category,
            Status = speed == 0 ? FindingStatus.Unknown : slow ? FindingStatusExtensions.ForDeviation(severity) : FindingStatus.Ok,
            Severity = severity,
            Current = speed == 0 ? T("vitesse non communiquée") : Rate(speed),
            Expected = T("1 Gb/s ou plus (carte gigabit)"),
            Explanation = T("C'est la vitesse négociée entre la carte réseau et la box ou le commutateur. Presque toutes les cartes depuis 2010 montent à 1 Gb/s : un lien à 100 Mb/s vient souvent d'un câble abîmé ou de catégorie trop ancienne (4 fils au lieu de 8), d'une prise mal enfoncée, d'un port limité ou d'une vitesse imposée dans les propriétés avancées de la carte. Cela ne gêne que si votre connexion Internet dépasse 100 Mb/s, ou pour les copies entre PC.")
                + (adapter.GetString("InterfaceDescription") is { } description ? " " + T("Carte : {0}.", description) : string.Empty),
            Advice = slow ? T("Essayez un autre câble (catégorie 5e ou 6, les plus courants aujourd'hui), enfoncez bien les deux prises, puis essayez un autre port de la box. Le lien se renégocie tout seul, sauf si une vitesse est imposée à la carte réseau. Si rien ne change, regardez dans les propriétés avancées de cette carte : le réglage habituel est la négociation automatique.") : null,
        };
    }

    private Finding DescribeWifi(CimRow adapter)
    {
        var name = adapter.GetString("Name") ?? "Wi-Fi";
        var reading = _wifi.Read();
        var link = reading.Link;
        var speed = adapter.GetInt64("ReceiveLinkSpeed") ?? 0;
        if (link is null)
        {
            return new Finding
            {
                Id = "M18.wifi",
                Title = T("Qualité du Wi-Fi"),
                Category = Category,
                Status = FindingStatus.Info,
                Current = speed > 0 ? T("connecté à {0}", Rate(speed)) : T("connecté"),
                Explanation = reading.LocationDenied
                    ? T("Windows refuse le détail du Wi-Fi (signal, canal, réseaux voisins) aux applications qui n'ont pas l'accès à la position précise : "
                        + "le nom des réseaux visibles suffit à situer un PC. MAUS ne s'en sert pas pour vous localiser et n'envoie rien.")
                    : T("Le détail du signal Wi-Fi n'a pas pu être lu (service de configuration automatique WLAN arrêté ?)."),
                Advice = reading.LocationDenied
                    ? T("Pour voir le détail : Paramètres > Confidentialité et sécurité > Localisation, autorisez les applications de bureau, puis relancez l'audit.")
                    : null,
                SettingsPage = reading.LocationDenied ? "ms-settings:privacy-location" : null,
            };
        }

        var weak = link.SignalPercent < WeakSignalPercent;
        var old = link.PhyType is > 0 and < 7;
        var details = new List<string> { T("signal {0} %", link.SignalPercent) };
        if (link.Standard is { } standard)
        {
            details.Add(standard);
        }

        if (link.Band is { } band)
        {
            details.Add(BandLabel(band));
        }

        details.Add(T("{0} Mb/s", Math.Max(link.ReceiveMbps, link.TransmitMbps)));
        var advice = new List<string>();
        if (weak)
        {
            advice.Add(T("Signal faible : rapprochez-vous de la box, évitez les murs épais et les meubles métalliques, ou ajoutez un répéteur ou un système mesh."));
        }

        if (link.Band == WifiChannels.Band24)
        {
            advice.Add(T("Vous êtes en 2,4 GHz : si la box le propose, la bande 5 GHz est plus rapide et moins encombrée à courte distance."));
        }

        // La norme lue est celle de la liaison : une vieille box limite une carte récente autant que l'inverse.
        if (old)
        {
            advice.Add(T("Liaison en norme Wi-Fi ancienne : cela peut venir de la carte Wi-Fi du PC ou de la box. Le Wi-Fi 6 n'est utilisé que si les deux le gèrent : vérifiez la box avant d'acheter une carte ou une clé Wi-Fi 6."));
        }

        return new Finding
        {
            Id = "M18.wifi",
            Title = T("Qualité du Wi-Fi ({0})", name),
            Category = Category,
            Status = weak || old ? FindingStatusExtensions.ForDeviation(Severity.Low) : FindingStatus.Ok,
            Severity = Severity.Low,
            Current = string.Join(" · ", details),

            // Signal et débit bougent à chaque audit. Clé enregistrée avec les marques « voulu » : ne plus la changer, et n'y mettre ni
            // texte traduit, ni nom de réseau, ni canal, ni bande.
            State = weak || old ? new WantedState((weak ? "faible" : "bon") + "|" + (old ? "ancienne" : "recente"), link.SignalPercent, WantedGap.Halved) : null,
            Expected = (weak, old) switch
            {
                (true, true) => T("signal de 50 % ou plus, en Wi-Fi 4 ou plus récent"),
                (false, true) => T("Wi-Fi 4 ou plus récent"),
                _ => T("signal de 50 % ou plus"),
            },
            Reason = old ? T("La liaison utilise une norme Wi-Fi ancienne, plus lente.") : null,
            Explanation = T("Un signal faible fait chuter le débit et monter la latence (le « ping » en jeu). Pour jouer en ligne, un câble Ethernet reste plus stable que le meilleur Wi-Fi.")
                + DescribeNearby(link, reading.Nearby),
            Advice = advice.Count == 0 ? null : string.Join(" ", advice),
        };
    }

    /// <summary>
    /// Points d'accès voisins vus par la carte (liste en cache de Windows), par bande et canal, sans leur nom (vie privée des voisins).
    /// Aucun jugement d'encombrement : aucun seuil publié ne dit à partir de combien de voisins un canal est « encombré ».
    /// </summary>
    private static string DescribeNearby(WifiLink link, IReadOnlyList<WifiAccessPoint> nearby)
    {
        if (nearby.Count == 0)
        {
            return string.Empty;
        }

        var byChannel = nearby.Where(p => p.Channel is not null && p.Band is not null)
            .GroupBy(p => (Band: p.Band!, Channel: p.Channel!.Value))
            .OrderBy(g => g.Key.Band, StringComparer.Ordinal).ThenBy(g => g.Key.Channel)
            .GroupBy(g => g.Key.Band)
            .Select(band => T("{0} : {1}", BandLabel(band.Key), string.Join(", ", band.Select(g => T("canal {0} ({1})", g.Key.Channel, g.Count())))))
            .ToList();
        var text = T(" Autres points d'accès visibles : {0}.", nearby.Count);
        if (link.Channel is { } channel && link.Band is { } band)
        {
            var same = nearby.Count(p => p.Channel == channel && p.Band == band);
            text += T(" Sur votre canal ({0}, {1}) : {2}.", channel, BandLabel(band), same);
        }

        return byChannel.Count == 0 ? text : text + T(" Par canal : {0}.", string.Join(ListSeparator, byChannel));
    }

    private static string Rate(long bitsPerSecond) => bitsPerSecond >= Gigabit
        ? T("{0:0.#} Gb/s", bitsPerSecond / 1e9)
        : T("{0:0} Mb/s", bitsPerSecond / 1e6);

    /// <summary>Seul « 2,4 GHz » change selon la langue (virgule ou point) ; « 5 GHz » et « 6 GHz » s'écrivent partout pareil.</summary>
    private static string BandLabel(string band) => band == WifiChannels.Band24 ? T("2,4 GHz") : band;

    private static string Slug(string value) => FindingSlug.Of(value);
}
