using System.Net;
using System.Net.Sockets;

namespace Maus.Core.Modules.M01Audit;

/// <summary>Lecture de <c>bcdedit /enum {current}</c> : un élément par ligne, nom puis valeur (noms non traduits, valeurs parfois traduites).</summary>
internal static class BcdEditParser
{
    private static readonly string[] YesWords = ["Yes", "Oui", "Ja", "Sí", "Si", "Sì", "Sim", "On", "True"];

    /// <summary>Éléments de la première entrée, ou dictionnaire vide si la sortie est illisible.</summary>
    public static IReadOnlyDictionary<string, string> Parse(string? output)
    {
        var elements = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(output))
        {
            return elements;
        }

        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('-'))
            {
                continue;
            }

            var separator = line.IndexOfAny([' ', '\t']);
            if (separator <= 0)
            {
                continue;
            }

            var name = line[..separator];
            var value = line[separator..].Trim();
            if (value.Length > 0)
            {
                elements.TryAdd(name, value);
            }
        }

        // Une sortie sans aucun élément connu est un message d'erreur, pas une entrée de démarrage.
        return elements.ContainsKey("path") || elements.ContainsKey("osdevice") || elements.ContainsKey("nx") || elements.ContainsKey("description")
            ? elements
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>« Non » dans les langues dont la sortie de bcdedit est connue (même liste de langues que <see cref="YesWords"/>).</summary>
    private static readonly string[] NoWords = ["No", "Non", "Nein", "Não", "Nao", "Off", "False"];

    public static bool IsYes(IReadOnlyDictionary<string, string> elements, string name) =>
        elements.TryGetValue(name, out var value) && YesWords.Any(word => value.Equals(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Élément absent ou « non » : faux ; « oui » : vrai ; présent avec une valeur qui n'est ni l'un ni l'autre dans les langues
    /// connues (Windows dans une autre langue, où bcdedit traduit la valeur) : <c>null</c>, à ne jamais lire comme « non ».
    /// </summary>
    public static bool? ReadFlag(IReadOnlyDictionary<string, string> elements, string name)
    {
        if (!elements.TryGetValue(name, out var value))
        {
            return false;
        }

        if (YesWords.Any(word => value.Equals(word, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return NoWords.Any(word => value.Equals(word, StringComparison.OrdinalIgnoreCase)) ? false : null;
    }
}

internal enum WinHttpProxyKind
{
    Unknown,
    Direct,
    Proxy,
}

internal sealed record WinHttpProxy(WinHttpProxyKind Kind, string? Server = null);

/// <summary>Adresse d'un serveur de mises à jour (<c>WUServer</c>), lue telle qu'elle est écrite : aucun nom n'est demandé au réseau.</summary>
internal static class UpdateServerAddress
{
    /// <summary>L'adresse est celle du PC lui-même : « localhost », 127.x.x.x, ::1, ou 0.0.0.0 (« :: »), qui n'est l'adresse d'aucun serveur.</summary>
    public static bool IsThisPc(string address)
    {
        var text = address.Trim();
        if (IPAddress.TryParse(text, out var alone))
        {
            return IsThisPc(alone);
        }

        if (!Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "http://" + text, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host.TrimEnd('.');
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out var ip) && IsThisPc(ip));
    }

    /// <summary>Il ne reste rien une fois retirés « http:// » ou « https:// », le port et les barres : l'adresse ne nomme aucun serveur.</summary>
    public static bool NamesNoServer(string address)
    {
        var text = address.Trim();
        foreach (var scheme in (string[])["http:", "https:"])
        {
            if (text.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
            {
                text = text[scheme.Length..];
                break;
            }
        }

        if (text.StartsWith("//", StringComparison.Ordinal))
        {
            text = text[2..];
        }

        var end = text.IndexOf('/', StringComparison.Ordinal);
        var host = end < 0 ? text : text[..end];
        return host.Length == 0 || (host[0] == ':' && host[1..].All(char.IsAsciiDigit));
    }

    private static bool IsThisPc(IPAddress address) => IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any);
}

/// <summary>Lecture de <c>reagentc /info</c> : état de l'environnement de récupération (WinRE).</summary>
internal static class ReAgentInfoParser
{
    /// <summary>Vrai si WinRE est activé, faux s'il est désactivé, <c>null</c> si la sortie est illisible.</summary>
    public static bool? ParseEnabled(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        foreach (var rawLine in output.Split('\n'))
        {
            var separator = rawLine.IndexOf(':', StringComparison.Ordinal);
            if (separator <= 0 || !rawLine[..separator].Contains("Windows RE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = rawLine[(separator + 1)..].Trim().ToLowerInvariant();
            if (value.StartsWith("enabled", StringComparison.Ordinal) || value.StartsWith("activ", StringComparison.Ordinal))
            {
                return true;
            }

            if (value.StartsWith("disabled", StringComparison.Ordinal) || (value.StartsWith('d') && value.Contains("sactiv", StringComparison.Ordinal)))
            {
                return false;
            }
        }

        return null;
    }
}

internal sealed record HostsEntry(string Address, string HostName);

/// <summary>Lecture du fichier hosts : lignes actives qui redirigent un domaine Microsoft, ou un autre site vers une adresse publique.</summary>
internal static class HostsFileParser
{
    private static readonly string[] MicrosoftDomains =
    [
        "microsoft.com", "windowsupdate.com", "live.com", "msftconnecttest.com", "msftncsi.com", "windows.com", "microsoftonline.com",
    ];

    /// <summary>
    /// Adresses IPv4 qui ne mènent pas à un site d'Internet : ce PC, le réseau de la maison ou de l'entreprise, les blocs réservés
    /// (IANA, « IPv4 Special-Purpose Address Registry », « Globally Reachable » = False) et la multidiffusion, de 224 à 239 (IANA,
    /// « IPv4 Address Space Registry »).
    /// </summary>
    private static readonly IPNetwork[] NotPublicIPv4 =
    [
        IPNetwork.Parse("0.0.0.0/8"), IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("100.64.0.0/10"), IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("169.254.0.0/16"), IPNetwork.Parse("172.16.0.0/12"), IPNetwork.Parse("192.0.0.0/24"), IPNetwork.Parse("192.0.2.0/24"),
        IPNetwork.Parse("192.168.0.0/16"), IPNetwork.Parse("198.18.0.0/15"), IPNetwork.Parse("198.51.100.0/24"), IPNetwork.Parse("203.0.113.0/24"),
        IPNetwork.Parse("224.0.0.0/4"), IPNetwork.Parse("240.0.0.0/4"),
    ];

    /// <summary>Seul bloc IPv6 des adresses publiques (IANA, « Internet Protocol Version 6 Address Space », « Global Unicast »).</summary>
    private static readonly IPNetwork PublicIPv6 = IPNetwork.Parse("2000::/3");

    /// <summary>Adresses d'exemple, prises dans ce bloc (IANA, « IPv6 Special-Purpose Address Registry », « Documentation »).</summary>
    private static readonly IPNetwork[] DocumentationIPv6 = [IPNetwork.Parse("2001:db8::/32"), IPNetwork.Parse("3fff::/20")];

    public static IReadOnlyList<HostsEntry> Parse(string? content)
    {
        var entries = new List<HostsEntry>();
        if (string.IsNullOrEmpty(content))
        {
            return entries;
        }

        foreach (var rawLine in content.Split('\n'))
        {
            var comment = rawLine.IndexOf('#', StringComparison.Ordinal);
            var line = (comment >= 0 ? rawLine[..comment] : rawLine).Trim();
            var tokens = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            for (var i = 1; i < tokens.Length; i++)
            {
                entries.Add(new HostsEntry(tokens[0], tokens[i]));
            }
        }

        return entries;
    }

    public static IReadOnlyList<HostsEntry> FindMicrosoftEntries(string? content) =>
        Parse(content).Where(entry => IsMicrosoftDomain(entry.HostName)).ToList();

    /// <summary>
    /// Lignes qui envoient un site vers une adresse publique, sauf celles qui visent Microsoft, jugées à part. Une adresse de ce PC ou
    /// du réseau local (listes contre la publicité, serveur de la maison) n'en fait pas partie ; une adresse illisible non plus.
    /// </summary>
    public static IReadOnlyList<HostsEntry> FindPublicRedirects(string? content) =>
        Parse(content).Where(entry => IsPublicAddress(entry.Address) && !IsMicrosoftDomain(entry.HostName)).ToList();

    public static bool IsPublicAddress(string text)
    {
        if (!IPAddress.TryParse(text, out var address))
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily == AddressFamily.InterNetwork
            ? !NotPublicIPv4.Any(network => network.Contains(address))
            : PublicIPv6.Contains(address) && !DocumentationIPv6.Any(network => network.Contains(address));
    }

    public static bool IsMicrosoftDomain(string hostName)
    {
        var host = hostName.Trim().TrimEnd('.');
        return MicrosoftDomains.Any(domain =>
            host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Extraction de l'exécutable d'une ligne de commande des clés Run et RunOnce.</summary>
internal static class StartupCommandParser
{
    public static string? ExtractExecutable(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        var text = command.Trim();
        if (text[0] == '"')
        {
            var end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : null;
        }

        // Chemin non protégé par des guillemets, espaces compris : on coupe après « .exe », sauf après un nom nu, car un « .exe »
        // plus loin est alors dans ses arguments (« rundll32 C:\Outil\outil.exe »).
        var exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        var bareName = space > 0 && space < exe && text.IndexOfAny(['\\', '/', ':'], 0, space) < 0;
        if (exe > 0 && !bareName)
        {
            return text[..(exe + 4)];
        }

        return space > 0 ? text[..space] : text;
    }

    /// <summary>La commande donne-t-elle des arguments au programme trouvé par <see cref="ExtractExecutable"/> ?</summary>
    public static bool HasArguments(string? command)
    {
        if (ExtractExecutable(command) is not { } executable)
        {
            return false;
        }

        var text = command!.Trim();
        return text[(text[0] == '"' ? executable.Length + 2 : executable.Length)..].Trim().Length > 0;
    }

    /// <summary>
    /// Sans guillemets ni « .exe », un chemin qui contient des espaces est ambigu (« C:\Program Files\Outil\lance.cmd /auto ») :
    /// chaque découpage possible aux espaces, du plus court au plus long, comme Windows les essaie. Liste vide si la commande
    /// n'est pas ambiguë.
    /// </summary>
    public static IReadOnlyList<string> UnquotedCandidates(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return [];
        }

        var text = command.Trim();
        if (text[0] == '"' || text.Contains(".exe", StringComparison.OrdinalIgnoreCase) || !text.Contains(' ', StringComparison.Ordinal))
        {
            return [];
        }

        var candidates = new List<string>();
        for (var space = text.IndexOf(' ', StringComparison.Ordinal); space > 0; space = text.IndexOf(' ', space + 1))
        {
            candidates.Add(text[..space]);
        }

        candidates.Add(text);
        return candidates;
    }
}

/// <summary>État d'un produit déclaré dans le Centre de sécurité Windows (<c>root\SecurityCenter2</c>).</summary>
internal sealed record SecurityProduct(string Name, long State)
{
    /// <summary>Bits 12 à 15 de <c>productState</c> : 1 = actif, 0 = coupé, 2 = en veille, 3 = expiré.</summary>
    public bool IsActive => (State & 0xF000) == 0x1000;

    public bool IsMicrosoft =>
        Name.Contains("Windows Defender", StringComparison.OrdinalIgnoreCase) ||
        Name.Contains("Microsoft Defender", StringComparison.OrdinalIgnoreCase) ||
        Name.Contains("Pare-feu Windows", StringComparison.OrdinalIgnoreCase) ||
        Name.Contains("Windows Firewall", StringComparison.OrdinalIgnoreCase);

    public static SecurityProduct? ActiveThirdParty(IReadOnlyList<SecurityProduct>? products) =>
        products?.FirstOrDefault(p => p.IsActive && !p.IsMicrosoft);
}
