using Maus.Core.Fixes;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M01Audit;

/// <summary>Catégorie « Défenses » : invite de l'UAC et pare-feu (SmartScreen et EnableLUA sont dans le catalogue JSON).</summary>
public sealed partial class RiskyChangesAuditModule
{
    private static string DefensesCategory => T("Défenses");
    private const string UacKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
    private const string FirewallPolicyKey = @"SOFTWARE\Policies\Microsoft\WindowsFirewall\";
    internal const string FirewallProfileQuery = "SELECT Name, Enabled FROM MSFT_NetFirewallProfile";

    private static Check UacPromptCheck => new("M01.uac-prompt", T("Demande d'autorisation de Windows (UAC)"), DefensesCategory, Severity.High, Fixable: true);

    private static Check FirewallCheck => new("M01.firewall", T("Pare-feu Windows"), DefensesCategory, Severity.Critical, Fixable: true, SettingsPage: WindowsSecurityPage);

    /// <summary>Codes de profil, tels que les donne MSFT_NetFirewallProfile en majuscules : le libellé ne se calcule qu'à l'affichage.</summary>
    private const string DomainProfile = "DOMAIN";
    private const string PrivateProfile = "PRIVATE";
    private const string PublicProfile = "PUBLIC";

    /// <summary>
    /// Clés de stratégie, et le réseau sous lequel le constat les cite. « StandardProfile », l'ancienne clé, est citée sous le réseau privé,
    /// et sous le réseau public quand elle est seule (<see cref="StandardProfileAlone"/>) ; les réseaux où Windows l'applique quand elle
    /// allume le pare-feu sont dits dans <see cref="FirewallOnByPolicy"/>.
    /// </summary>
    private static readonly (string Key, string Profile)[] FirewallPolicyProfiles =
    [
        ("DomainProfile", DomainProfile),
        ("PrivateProfile", PrivateProfile),
        ("StandardProfile", PrivateProfile),
        ("PublicProfile", PublicProfile),
    ];

    /// <summary>
    /// Cette version de Windows contient-elle la Protection de l'administrateur ? Révisions relevées dans les notes de Microsoft qui l'annoncent :
    /// 26100.9278 et 26200.9278 (KB5120998, et Policy CSP LocalPoliciesSecurityOptions), 28000.3086 (KB5124006). Toutes les révisions
    /// publiques de 26300 (26H2) sont plus récentes. Avant ces révisions, aucune de ces pages n'annonce la fonction.
    /// </summary>
    private static bool HasAdministratorProtection(WindowsInfo windows) => windows.Build switch
    {
        >= 26100 and <= 26300 => windows.Ubr >= 9278,
        28000 => windows.Ubr >= 3086,
        _ => windows.Build > 28000,
    };

    /// <summary>
    /// Protection de l'administrateur choisie, sur un Windows qui la contient : TypeOfAdminApprovalMode vaut 1 (mode classique) ou 2
    /// (protection), et le changement demande un redémarrage. Active, elle remplace ConsentPromptBehaviorAdmin et demande toujours un
    /// accord (Policy CSP LocalPoliciesSecurityOptions, Microsoft Learn). Nom de la valeur relevé sur Windows 11 26H2.
    /// </summary>
    private static bool ChoseAdministratorProtection(IRegistryReader registry, WindowsInfo windows) =>
        HasAdministratorProtection(windows) && registry.GetDword(Hklm, UacKey, "TypeOfAdminApprovalMode") == 2;

    private static Finding DetectUacPrompt(IRegistryReader registry, WindowsInfo windows)
    {
        var explanation = T("Quand un programme demande les droits administrateur, l'UAC affiche une fenêtre de confirmation sur un bureau sécurisé (écran assombri), " +
            "qu'aucun autre programme ne peut valider à votre place.");
        var expected = T("confirmation sur bureau sécurisé (écran assombri)");
        var advice = T("Remettre le curseur de l'UAC sur le niveau par défaut : tapez « UAC » dans le menu Démarrer pour l'ouvrir.");
        var names = AdviceTexts.InRegistry("ConsentPromptBehaviorAdmin", "PromptOnSecureDesktop");
        var consent = registry.GetDword(Hklm, UacKey, "ConsentPromptBehaviorAdmin");
        var secureDesktop = registry.GetDword(Hklm, UacKey, "PromptOnSecureDesktop");
        var current = T("{0} ; bureau sécurisé : {1}", ConsentLabel(consent), (secureDesktop == 0 ? T("non") : T("oui")));

        // Protection de l'administrateur choisie : rien ne dit si le PC a redémarré depuis, l'écart devient donc une information, jamais un
        // vert. EnableLUA à 0 coupe l'UAC tout entier : le cas reste jugé plus bas.
        if ((consent == 0 || secureDesktop == 0)
            && ChoseAdministratorProtection(registry, windows)
            && registry.GetDword(Hklm, UacKey, "EnableLUA") != 0)
        {
            return UacPromptCheck.Neutral(
                T("Protection de l'administrateur choisie"),
                null,
                T("Quand la « Protection de l'administrateur » de Windows est active, Windows vous demande votre accord à chaque fois et ignore l'ancien réglage de l'UAC. Elle ne prend effet qu'après un redémarrage : d'ici là, l'ancien réglage s'applique encore.")
                    + AdviceTexts.InRegistry("TypeOfAdminApprovalMode", "ConsentPromptBehaviorAdmin", "PromptOnSecureDesktop"),
                T("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») si vous ne l'avez pas fait depuis que cette protection a été choisie."));
        }

        if (consent == 0)
        {
            return UacPromptCheck.Deviation(
                current,
                expected,
                T("Les programmes obtiennent les droits administrateur sans rien vous demander : un logiciel malveillant peut modifier Windows en silence. ") + explanation + names,
                advice);
        }

        // UAC coupé : aucune demande ne s'affiche, quels que soient ces deux réglages. L'explication est celle de M01.uac.
        var rule = Rules.Value.Single(r => r.Id == "M01.uac");
        var uacOff = registry.GetDword(Hklm, UacKey, "EnableLUA") == 0 ? T(rule.Explanation) : null;
        if (secureDesktop == 0)
        {
            return UacPromptCheck.Deviation(
                current,
                expected,
                (uacOff is null
                    ? T("La fenêtre de confirmation s'affiche sans assombrir l'écran : un programme malveillant déjà présent pourrait la valider à votre place. ")
                    : uacOff + " ") + explanation + names,
                advice,
                Severity.Medium);
        }

        // Ces deux réglages sont bons : l'écart est déjà signalé par M01.uac.
        if (uacOff is not null)
        {
            return UacPromptCheck.Neutral(ConsentLabel(0), expected, uacOff);
        }

        return UacPromptCheck.Compliant(current, expected, explanation);
    }

    private static string ConsentLabel(int? consent) => consent switch
    {
        0 => T("élévation sans aucune demande"),
        1 => T("mot de passe demandé (bureau sécurisé)"),
        2 => T("confirmation à chaque changement"),
        3 => T("mot de passe demandé"),
        4 => T("confirmation demandée"),
        null or 5 => T("confirmation pour les programmes (défaut)"),
        _ => T("réglage inconnu"),
    };

    private static Finding DetectFirewall(AuditContext context, IReadOnlyList<SecurityProduct>? firewalls)
    {
        var explanation = T("Le pare-feu filtre les connexions entrantes : il empêche un autre appareil du réseau (Wi-Fi public, box, PC infecté) " +
            "de joindre directement les services de votre PC.");
        var expected = T("activé pour tous les réseaux");

        var off = new SortedSet<string>(StringComparer.Ordinal);
        var offByPolicy = new SortedSet<string>(StringComparer.Ordinal);

        // Une stratégie à 0 garde toujours l'alerte, même dans l'ancienne clé quand Windows l'ignore : la prudence est voulue, et la
        // correction retire cette valeur.
        foreach (var (key, profile) in FirewallPolicyProfiles)
        {
            if (context.Registry.GetDword(Hklm, FirewallPolicyKey + key, "EnableFirewall") == 0)
            {
                off.Add(profile);
                offByPolicy.Add(profile);
            }
        }

        var byPolicy = offByPolicy.Count > 0;
        var onByPolicy = FirewallOnByPolicy(context);

        var profiles = CimQueryResult.Run(context.Cim, FirewallProfileQuery, CimScopes.StandardCimv2);
        foreach (var row in profiles.Rows ?? [])
        {
            // Enabled vaut 0 (non), 1 (oui) ou 2 (non configuré, donc actif par défaut). C'est le réglage local : une stratégie l'emporte.
            var name = row.GetString("Name")?.Trim().ToUpperInvariant() ?? string.Empty;
            if (row.GetBool("Enabled") == false && !onByPolicy.Contains(name))
            {
                off.Add(name);
            }
        }

        // Les réseaux cités par les versions précédentes, pour reconnaître leurs marques « voulu » (FormerCurrent).
        var formerOff = off.ToList();

        // Seule, l'ancienne clé coupe aussi le réseau public ([MS-GPFAS]) : le constat le dit.
        var publicAdded = false;
        if (StandardProfileAlone(context))
        {
            publicAdded = off.Add(PublicProfile);
            offByPolicy.Add(PublicProfile);
        }

        if (off.Count == 0)
        {
            if (profiles.Rows is not { Count: > 0 })
            {
                return profiles.AccessDenied ? FirewallCheck.AdminRequired() : FirewallCheck.Unknown(T("État du pare-feu illisible sur ce PC."));
            }

            return FirewallCheck.Compliant(expected, expected, explanation);
        }

        var current = T("coupé pour : {0}", string.Join(", ", off.Select(FirewallNetworkLabel))) + (byPolicy ? T(" (réglage imposé à Windows)") : string.Empty);

        // Texte de la 0.8.8 : les marques « voulu » posées dessus valent toujours. Quand l'ancienne clé coupe le réseau public sans que rien
        // d'autre ne le coupe, c'est le texte de la 0.8.8.1, qui ne citait pas ce réseau : une marque ne vaut alors que pour cette
        // situation, et tombe si le réseau public est coupé d'une autre façon (les marques de la 0.8.8 y sont rapprochées par FormerCurrentTexts).
        var former = publicAdded
            ? T("coupé pour : {0}", string.Join(", ", formerOff.Select(FirewallNetworkLabel))) + T(" (réglage imposé à Windows)")
            : T("coupé sur le(s) profil(s) : {0}{1}", string.Join(", ", formerOff.Select(FirewallProfileLabel)), (byPolicy ? T(" (par une stratégie)") : string.Empty));
        if (SecurityProduct.ActiveThirdParty(firewalls) is { } thirdParty)
        {
            return FirewallCheck.Neutral(
                T("{0} ; {1} actif", current, thirdParty.Name),
                expected,
                T("Un autre pare-feu ({0}) protège ce PC : le pare-feu Windows peut alors être coupé. C'est un fonctionnement normal.", thirdParty.Name));
        }

        // PC géré dont chaque profil coupé l'est par une stratégie : un choix de l'organisation, dit comme tel. Un profil coupé hors
        // stratégie reste signalé.
        if (context.Hardware.IsManaged && off.SetEquals(offByPolicy))
        {
            return FirewallCheck.Neutral(current, expected, explanation + " " + ManagedPolicyNote, ManagedPolicyAdvice);
        }

        if (byPolicy)
        {
            explanation += T(" Il est coupé par une stratégie, un réglage imposé à Windows (EnableFirewall = 0).");
        }

        // MAUS ne sait retirer que la stratégie : le conseil n'annonce une correction que dans ce cas.
        var advice = byPolicy
            ? PolicyRemovalAdvice(context)
            : T("Réactiver le pare-feu pour tous les réseaux dans Sécurité Windows > Pare-feu et protection du réseau.");

        // Gestion illisible : cette suite ne vaut que pour un réseau coupé hors stratégie, que la personne peut réactiver elle-même.
        if (byPolicy && !context.Hardware.IsManaged && (!context.Hardware.ManagementUnknown || !off.IsSubsetOf(offByPolicy)))
        {
            advice += " " + T("Si le pare-feu reste coupé ensuite, réactivez-le dans Sécurité Windows > Pare-feu et protection du réseau.");
        }

        // Le profil « domaine » ne sert que sur un réseau d'entreprise : coupé seul sur un PC personnel, le risque est limité.
        var onlyDomain = off.Count == 1 && off.Contains(DomainProfile);
        var deviation = onlyDomain && !context.Hardware.IsManaged
            ? FirewallCheck.Deviation(current, expected, T("Le profil « domaine » ne sert que sur un réseau d'entreprise, mais sa désactivation trahit souvent un script de « nettoyage ». ") + explanation, advice, Severity.Medium)
            : FirewallCheck.Deviation(current, expected, explanation, advice);

        // L'étape Plan ne fait que supprimer les stratégies EnableFirewall = 0 : un profil coupé hors stratégie se réactive dans
        // Sécurité Windows, MAUS ne le répare pas seul.
        return deviation with { Fixable = deviation.Fixable && byPolicy, FormerCurrent = former };
    }

    /// <summary>
    /// Profils dont une stratégie allume le pare-feu : elle l'emporte sur le réglage local (EnableFirewall, Firewall CSP, Microsoft Learn).
    /// « StandardProfile » vaut pour les réseaux privé et public, et Windows l'ignore dès que la clé de l'un des deux existe ([MS-GPFAS],
    /// Per-Profile Policy Configuration Options). Aucun sur Windows Famille, où l'effet d'une stratégie n'est pas garanti, ni si l'édition
    /// est illisible : l'alerte reste.
    /// </summary>
    private static HashSet<string> FirewallOnByPolicy(AuditContext context)
    {
        var on = new HashSet<string>(StringComparer.Ordinal);
        if (context.Windows.IsHomeEdition || context.Windows.EditionId.Length == 0)
        {
            return on;
        }

        var registry = context.Registry;
        bool IsOn(string key) => registry.GetDword(Hklm, FirewallPolicyKey + key, "EnableFirewall") == 1;
        on.UnionWith(FirewallPolicyProfiles.Where(p => p.Key != "StandardProfile" && IsOn(p.Key)).Select(p => p.Profile));
        if (IsOn("StandardProfile")
            && !registry.KeyExists(Hklm, FirewallPolicyKey + "PrivateProfile")
            && !registry.KeyExists(Hklm, FirewallPolicyKey + "PublicProfile"))
        {
            on.UnionWith([PrivateProfile, PublicProfile]);
        }

        return on;
    }

    /// <summary>
    /// « StandardProfile » coupe le pare-feu des réseaux privé et public, sauf si la clé de l'un des deux existe : Windows l'ignore alors
    /// ([MS-GPFAS], Per-Profile Policy Configuration Options). Dans ce doute, le constat ne cite que le réseau privé, et l'alerte reste.
    /// </summary>
    private static bool StandardProfileAlone(AuditContext context) =>
        context.Registry.GetDword(Hklm, FirewallPolicyKey + "StandardProfile", "EnableFirewall") == 0
        && !context.Registry.KeyExists(Hklm, FirewallPolicyKey + "PrivateProfile")
        && !context.Registry.KeyExists(Hklm, FirewallPolicyKey + "PublicProfile");

    private static string FirewallNetworkLabel(string code) => code switch
    {
        DomainProfile => T("réseau d'entreprise (domaine)"),
        PrivateProfile => T("réseau privé (maison)"),
        PublicProfile => T("réseau public (café, hôtel)"),
        "" => T("inconnu"),
        _ => code,
    };

    private static string FirewallProfileLabel(string code) => code switch
    {
        DomainProfile => T("domaine"),
        PrivateProfile => T("privé"),
        PublicProfile => T("public"),
        "" => T("inconnu"),
        _ => code,
    };
}
