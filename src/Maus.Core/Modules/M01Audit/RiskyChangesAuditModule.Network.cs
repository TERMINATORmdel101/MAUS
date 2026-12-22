using System.Net;
using System.Security.Cryptography;
using System.Text;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M01Audit;

/// <summary>Catégorie « Réseau » : fichier hosts et proxy.</summary>
public sealed partial class RiskyChangesAuditModule
{
    private static string NetworkCategory => T("Réseau");
    private const string InternetSettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    /// <summary>Page « Proxy » des Paramètres (Microsoft Learn, « Launch Windows Settings ») : proxy de l'utilisateur et script de configuration.</summary>
    internal const string ProxyPage = "ms-settings:network-proxy";

    private static Check HostsCheck => new("M01.hosts", T("Fichier hosts"), NetworkCategory, Severity.High);

    private static Check HostsRedirectsCheck => new("M01.hosts-redirects", T("Sites redirigés par le fichier hosts"), NetworkCategory, Severity.Medium);

    private static Check ProxyCheck => new("M01.proxy", T("Proxy"), NetworkCategory, Severity.High, SettingsPage: ProxyPage);

    /// <summary>
    /// <paramref name="redirects"/> : constat à part, seulement si le fichier envoie d'autres sites vers une adresse publique. Celui
    /// des lignes visant Microsoft garde ainsi sa valeur, et une marque « voulu » posée sur l'un ne couvre pas l'autre.
    /// </summary>
    private Finding DetectHosts(AuditContext context, out Finding? redirects)
    {
        redirects = null;
        var explanation = T("Le fichier hosts force l'adresse de certains sites. Des lignes qui détournent des domaines de Microsoft bloquent Windows Update, " +
            "l'activation, le Microsoft Store ou le test de connexion à Internet.");
        var expected = T("aucune ligne visant Microsoft");
        var path = Path.Combine(_windowsDirectory, @"System32\drivers\etc\hosts");

        // Présence impossible à lire : la lecture qui suit est refusée à son tour, et le constat est « indéterminé ».
        if (context.Files.IsFilePresent(path) == false)
        {
            return HostsCheck.Compliant(T("fichier absent (Windows fonctionne sans)"), expected, explanation);
        }

        var content = context.Files.ReadAllText(path);
        redirects = DescribeHostsRedirects(HostsFileParser.FindPublicRedirects(content));
        var entries = HostsFileParser.FindMicrosoftEntries(content);
        if (entries.Count == 0)
        {
            return HostsCheck.Compliant(expected, expected, explanation);
        }

        var hosts = entries.Select(e => e.HostName).Distinct(StringComparer.OrdinalIgnoreCase);
        return HostsCheck.Deviation(
            T("{0} : {1}", Plural(entries.Count, T("{0} ligne visant Microsoft"), T("{0} lignes visant Microsoft")), Join(hosts)),
            expected,
            explanation,
            T("Retirez seulement les lignes qui visent des domaines de Microsoft, après avoir gardé une copie du fichier ; laissez les autres lignes intactes."));
    }

    /// <summary>
    /// Les noms des sites peuvent dire ce que fait l'utilisateur : à l'écran seulement, jamais dans un rapport. L'identifiant porte
    /// une empreinte courte des sites et de leurs adresses : une marque « voulu » vaut pour ces lignes-là, pas pour d'autres.
    /// </summary>
    private static Finding? DescribeHostsRedirects(IReadOnlyList<HostsEntry> entries)
    {
        var sites = entries.DistinctBy(e => e.HostName, StringComparer.OrdinalIgnoreCase).ToList();
        if (sites.Count == 0)
        {
            return null;
        }

        return (HostsRedirectsCheck with { Id = HostsRedirectsCheck.Id + "." + RedirectsFingerprint(entries) }).Deviation(
            Plural(sites.Count, T("{0} site envoyé vers une adresse Internet imposée"), T("{0} sites envoyés vers une adresse Internet imposée")),
            T("aucun"),
            T("Le fichier hosts impose l'adresse de certains sites, à la place de celle que donne Internet. Un développeur, une entreprise ou un logiciel le fait parfois exprès. " +
            "Un logiciel malveillant peut aussi s'en servir pour ouvrir un autre site que celui demandé."),
            T("Ouvrez le fichier hosts (dossier C:\\Windows\\System32\\drivers\\etc) avec le Bloc-notes et vérifiez que vous reconnaissez ces sites. Sinon : n'y saisissez aucun mot de passe, " +
            "faites analyser le PC par votre antivirus, puis retirez ces lignes après avoir gardé une copie du fichier. " +
            "Pour pouvoir enregistrer, ouvrez le Bloc-notes avec un clic droit > « Exécuter en tant qu'administrateur ». MAUS ne modifie pas ce fichier.")) with
        {
            ScreenOnlyNote = T("Sites concernés (affichés à l'écran seulement, jamais dans les rapports) : {0}", Join(sites.Select(s => $"{s.HostName} → {s.Address}"), max: 10)),
        };
    }

    /// <summary>
    /// Empreinte des couples site et adresse, la même quel que soit l'ordre des lignes. De 16 bits seulement, comme celle des appareils
    /// (<c>DeviceFindingId</c>) : elle sort dans les rapports et ne doit pas permettre de retrouver un site.
    /// </summary>
    private static string RedirectsFingerprint(IReadOnlyList<HostsEntry> entries)
    {
        var pairs = entries
            .Select(e => e.HostName.TrimEnd('.').ToUpperInvariant() + " " + (IPAddress.TryParse(e.Address, out var address) ? address.ToString() : e.Address))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', pairs))).AsSpan(0, 2));
    }

    private static Finding DetectProxy(IRegistryReader registry, WinHttpProxy system, bool managed)
    {
        var server = registry.GetDword(Hkcu, InternetSettingsKey, "ProxyEnable") == 1 ? registry.GetString(Hkcu, InternetSettingsKey, "ProxyServer") : null;
        var script = registry.GetString(Hkcu, InternetSettingsKey, "AutoConfigURL");
        var inProfile = IsSet(server) || IsSet(script);
        var inWindows = system.Kind == WinHttpProxyKind.Proxy;
        return DescribeProxy(server, script, system, managed) with
        {
            // Le proxy système (WinHTTP) vaut pour tout le PC : trouvé, il reste signalé, quel que soit le profil lu.
            ReadInProfile = inProfile || !inWindows,
            WithoutProfile = inProfile && inWindows ? DescribeProxy(null, null, system, managed) : null,
        };
    }

    /// <param name="server">Proxy en service dans le profil ; <c>null</c> sinon.</param>
    /// <param name="script">Script de configuration du profil ; <c>null</c> sinon.</param>
    private static Finding DescribeProxy(string? server, string? script, WinHttpProxy system, bool managed)
    {
        var explanation = T("Un proxy fait passer votre navigation par un autre ordinateur, qui peut la lire ou la modifier. " +
            "Il est parfois installé par un logiciel publicitaire ou malveillant, parfois par un outil de filtrage, un VPN ou une entreprise.");
        var expected = T("accès direct");

        var found = new List<string>();
        if (IsSet(server))
        {
            found.Add(T("proxy de l'utilisateur : {0}", server));
        }

        if (IsSet(script))
        {
            found.Add(T("script de configuration : {0}", script));
        }

        if (system.Kind == WinHttpProxyKind.Proxy)
        {
            found.Add(T("proxy système (WinHTTP) : {0}", system.Server));
        }

        if (found.Count > 0)
        {
            if (managed)
            {
                return ProxyCheck.Neutral(Join(found), expected, T("Sur un PC géré, un proxy est souvent imposé par l'organisation pour filtrer ou sécuriser l'accès à Internet."));
            }

            var deviation = ProxyCheck.Deviation(
                Join(found),
                expected,
                explanation,
                T("Si vous n'avez pas installé vous-même ce proxy (VPN, contrôle parental, outil de développement…), " +
                "le désactiver dans Paramètres > Réseau et Internet > Proxy. MAUS ne touche pas au proxy système (WinHTTP) : il se retire par la commande netsh winhttp reset proxy, en administrateur."));

            // La page Proxy des Paramètres montre le proxy de l'utilisateur et le script, jamais le proxy système (WinHTTP) :
            // pas de bouton quand celui-ci est le seul trouvé.
            var userLevel = IsSet(server) || IsSet(script);
            return userLevel ? deviation : deviation with { SettingsPage = null };
        }

        return system.Kind == WinHttpProxyKind.Unknown
            ? ProxyCheck.Unknown(T("Aucun proxy pour l'utilisateur, mais le proxy système (WinHTTP) n'a pas pu être lu."))
            : ProxyCheck.Compliant(expected, expected, explanation);
    }
}
