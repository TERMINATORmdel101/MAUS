using System.Text.RegularExpressions;

namespace Maus.Core.Preferences;

/// <summary>
/// Textes « Constaté » écrits autrement par une version précédente de MAUS, pour la même situation. Une marque « voulu » posée sur
/// l'ancien texte vaut toujours pour le nouveau. Seulement des paires exactes, dans une langue : une paire trop large cacherait un
/// vrai changement. Une nouvelle paire s'ajoute avec son test (<c>FormerCurrentTextsTests</c>) ; une ancienne ne se retire pas.
/// </summary>
internal static class FormerCurrentTexts
{
    private static readonly (string Language, Regex Former, string Now)[] Changes =
    [
        // 0.8.8.1 : valeur absente du registre et règle non respectée (RegistryRuleEvaluator).
        ("fr", Exact("absente"), "réglage de Windows par défaut"),
        ("en", Exact("missing"), "Windows default setting"),
        ("es", Exact("ausente"), "ajuste predeterminado de Windows"),
        ("de", Exact("nicht vorhanden"), "Windows-Standardeinstellung"),
        ("pt-BR", Exact("ausente"), "configuração padrão do Windows"),

        // 0.8.8.1, anglais : « désactivé », seul ou après le nom d'un service (« SysMain: disabled; WSearch: disabled »).
        ("en", new Regex("(?<=^|: )disabled(?=$|; )", RegexOptions.CultureInvariant), "off"),

        // 0.8.8.1, espagnol : interrupteur jamais réglé, et groupe d'interrupteurs dont une partie est activée.
        ("es", new Regex(@"^(activad[oa]s?) \(predeterminado\)$", RegexOptions.CultureInvariant), "$1 (por defecto)"),
        ("es", new Regex(@"^activas \(([0-9]+) de ([0-9]+)\)$", RegexOptions.CultureInvariant), "activadas ($1 de $2)"),

        // Après 0.8.8.1 : le numéro du pilote graphique vu par Windows, écrit jusque-là « version Windows » (GpuDriverModule).
        ("fr", DriverNumber("version Windows"), "(numéro du pilote dans Windows : $1)"),
        ("en", DriverNumber("Windows version"), "(driver number in Windows: $1)"),
        ("es", DriverNumber("versión de Windows"), "(número del controlador en Windows: $1)"),
        ("de", DriverNumber("Windows-Version"), "(Treibernummer in Windows: $1)"),
        ("pt-BR", DriverNumber("versão Windows"), "(número do driver no Windows: $1)"),

        // 0.8.8, pare-feu coupé par une stratégie pour le seul réseau privé (seul, ou avec le réseau d'entreprise) : le même constat, écrit comme
        // depuis la 0.8.8.1. Les réseaux cités restent les mêmes, rien d'autre n'est rapproché (M01.firewall).
        ("fr", Exact("coupé sur le(s) profil(s) : privé (par une stratégie)"), "coupé pour : réseau privé (maison) (réglage imposé à Windows)"),
        ("fr", Exact("coupé sur le(s) profil(s) : domaine, privé (par une stratégie)"), "coupé pour : réseau d'entreprise (domaine), réseau privé (maison) (réglage imposé à Windows)"),
        ("en", Exact("off for profile(s): private (by a policy)"), "off for: private network (home) (setting imposed on Windows)"),
        ("en", Exact("off for profile(s): domain, private (by a policy)"), "off for: company network (domain), private network (home) (setting imposed on Windows)"),
        ("es", Exact("desactivado en el/los perfil(es): privado (por una directiva)"), "desactivado para: red privada (casa) (ajuste impuesto a Windows)"),
        ("es", Exact("desactivado en el/los perfil(es): dominio, privado (por una directiva)"), "desactivado para: red de empresa (dominio), red privada (casa) (ajuste impuesto a Windows)"),
        ("de", Exact("deaktiviert in Profil(en): privat (durch eine Richtlinie)"), "deaktiviert für: privates Netzwerk (Zuhause) (für Windows erzwungene Einstellung)"),
        ("de", Exact("deaktiviert in Profil(en): Domäne, privat (durch eine Richtlinie)"), "deaktiviert für: Firmennetzwerk (Domäne), privates Netzwerk (Zuhause) (für Windows erzwungene Einstellung)"),
        ("pt-BR", Exact("desativado no(s) perfil(is): privado (por uma política)"), "desativado para: rede privada (casa) (configuração imposta ao Windows)"),
        ("pt-BR", Exact("desativado no(s) perfil(is): domínio, privado (por uma política)"), "desativado para: rede corporativa (domínio), rede privada (casa) (configuração imposta ao Windows)"),
    ];

    /// <summary>
    /// Vrai si le texte de la marque, une fois récrit comme aujourd'hui, est celui du constat, mot pour mot. Une marque posée dans une
    /// autre langue que celle de MAUS ne se compare pas (voir <see cref="UserPreferences.AcknowledgementFor"/>).
    /// </summary>
    public static bool Match(Acknowledgement mark, string? current)
    {
        var language = Localization.Texts.Language;
        return mark.Current is { } former && current is not null
            && string.Equals(mark.Language ?? language, language, StringComparison.Ordinal)
            && Changes.Any(change => change.Language == language && change.Former.IsMatch(former)
                && string.Equals(change.Former.Replace(former, change.Now), current, StringComparison.Ordinal));
    }

    private static Regex DriverNumber(string label) => new(@"(?<=^\S.* )\(" + Regex.Escape(label) + @" ([0-9.]+)\)", RegexOptions.CultureInvariant);

    private static Regex Exact(string text) => new("^" + Regex.Escape(text) + "$", RegexOptions.CultureInvariant);
}
