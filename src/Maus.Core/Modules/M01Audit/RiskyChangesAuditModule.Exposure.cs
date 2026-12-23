using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M01Audit;

/// <summary>
/// Portes laissées ouvertes (souvent par un ancien dépannage) : Bureau à distance, ancien protocole de partage SMB 1, session
/// ouverte automatiquement. Lecture seule. Sources : Microsoft Learn, « fDenyTSConnections » (Terminal Services), « Policy CSP -
/// RemoteDesktopServices » (le réglage du PC ne compte que si la stratégie n'est pas configurée), <c>TerminalServer.admx</c> de
/// Windows, stratégie TS_DISABLE_CONNECTIONS (0 = connexions permises, 1 = refusées), « Detect,
/// enable, and disable SMBv1 » (fonctionnalité SMB1Protocol), « Turn on automatic logon in Windows » (mot de passe en clair).
/// </summary>
public sealed partial class RiskyChangesAuditModule
{
    private const string TerminalServerKey = @"SYSTEM\CurrentControlSet\Control\Terminal Server";

    private const string TerminalServicesPolicyKey = @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services";

    /// <summary>Page « Bureau à distance » des Paramètres (Microsoft Learn, « Launch Windows Settings »).</summary>
    internal const string RemoteDesktopPage = "ms-settings:remotedesktop";

    /// <summary>État 1 de <c>Win32_OptionalFeature.InstallState</c> : fonctionnalité activée.</summary>
    private const int FeatureEnabled = 1;
    private const int FeatureDisabled = 2;
    private const int FeatureAbsent = 3;

    internal const string Smb1Query = CimQueries.OptionalFeatures;

    private static Check RemoteDesktopCheck => new("M01.remote-desktop", T("Bureau à distance"), NetworkCategory, Severity.Medium, SettingsPage: RemoteDesktopPage);

    private static Check Smb1Check => new("M01.smb1", T("Ancien protocole de partage SMB 1"), NetworkCategory, Severity.Medium);

    private static Check AutoLogonCheck => new("M01.auto-logon", T("Ouverture de session automatique"), NetworkCategory, Severity.Medium);

    private static Finding DetectRemoteDesktop(IRegistryReader registry, bool managed, bool homeEdition)
    {
        var explanation = T("Le Bureau à distance permet de prendre la main sur ce PC depuis un autre ordinateur. C'est utile si vous vous en servez ; sinon, c'est une porte d'entrée de plus.");
        var expected = T("fermé, sauf si vous vous en servez");
        var policy = registry.GetDword(Hklm, TerminalServicesPolicyKey, "fDenyTSConnections");
        var local = registry.GetDword(Hklm, TerminalServerKey, "fDenyTSConnections");
        if (homeEdition && (policy == 0 || local == 0))
        {
            // Windows Famille ne reçoit pas de connexion Bureau à distance et sa page des Paramètres n'a pas d'interrupteur :
            // la valeur seule ne dit pas si le PC est joignable, et le conseil habituel n'aurait rien à couper.
            return RemoteDesktopCheck.Unknown(T("La valeur du registre dit « ouvert », mais Windows Famille ne propose pas le Bureau à distance (pas d'interrupteur dans les Paramètres) : MAUS ne peut pas dire si un autre outil le rend accessible."));
        }

        // La stratégie passe avant l'interrupteur des Paramètres.
        var deny = policy ?? local;
        if (deny is null)
        {
            // Valeur absente ou d'un autre type : rien ne dit l'état réel, ni « fermé » ni « ouvert ».
            return RemoteDesktopCheck.Unknown(T("Valeur fDenyTSConnections absente ou illisible : MAUS ne peut pas dire si le Bureau à distance est ouvert."));
        }

        if (deny != 0)
        {
            return RemoteDesktopCheck.Compliant(T("fermé"), expected, explanation);
        }

        // Interrupteur ouvert lui aussi : le texte reste « ouvert », pour qu'une marque « voulu » déjà posée tienne.
        var current = local == 0 ? T("ouvert") : T("ouvert par une stratégie");
        if (managed)
        {
            return RemoteDesktopCheck.Neutral(current, expected, T("Sur un PC géré, il est souvent ouvert par l'entreprise."));
        }

        // Ouvert par une stratégie : pas de bouton vers les Paramètres, leur interrupteur n'y changerait rien.
        return policy == 0
            ? RemoteDesktopCheck.Deviation(current, expected, explanation, T("Une stratégie l'autorise, et elle passe avant l'interrupteur des Paramètres : le couper ne suffit pas. Si vous ne vous servez pas du Bureau à distance, ouvrez gpedit.msc et mettez sur « Non configuré » la stratégie des services Bureau à distance qui autorise les utilisateurs à se connecter à distance. " +
                "Si elle y est déjà, supprimez la valeur « fDenyTSConnections » dans HKEY_LOCAL_MACHINE\\SOFTWARE\\Policies\\Microsoft\\Windows NT\\Terminal Services, avec l'Éditeur du Registre ouvert en tant qu'administrateur. Vérifiez ensuite que l'interrupteur est coupé.")) with { SettingsPage = null }
            : RemoteDesktopCheck.Deviation(current, expected, explanation, T("Si vous ne vous en servez pas, coupez-le dans Paramètres > Système > Bureau à distance."));
    }

    private static Finding DetectSmb1(ICimReader cim)
    {
        var explanation = T("SMB 1 est un ancien protocole de partage de fichiers, que Microsoft déconseille et n'active plus par défaut : il n'a pas les protections des versions récentes. Seuls de très vieux appareils (NAS, imprimantes) en ont encore besoin.");
        var expected = T("désactivé");
        var feature = cim.QueryNeverEmpty(Smb1Query).FirstOrDefault(row => string.Equals(row.GetString("Name"), "SMB1Protocol", StringComparison.OrdinalIgnoreCase));
        var state = feature?.GetInt64("InstallState");

        // Pas dans la liste : ce composant n'existe pas dans cette édition de Windows. Une ligne sans état connu, elle, ne prouve rien
        // (1 activé, 2 désactivé, 3 absent, 4 inconnu : https://learn.microsoft.com/windows/win32/cimwin32prov/win32-optionalfeature).
        if (feature is not null && state is not (FeatureEnabled or FeatureDisabled or FeatureAbsent))
        {
            return Smb1Check.Unknown(T("L'état de SMB 1 n'a pas pu être déterminé."));
        }

        return state == FeatureEnabled
            ? Smb1Check.Deviation(T("activé"), expected, explanation, T("Sauf si un vieil appareil en a besoin, décochez « Support de partage de fichiers SMB 1.0/CIFS » dans « Activer ou désactiver des fonctionnalités Windows »."))
            : Smb1Check.Compliant(expected, expected, explanation);
    }

    private static Finding DetectAutoLogon(IRegistryReader registry)
    {
        var explanation = T("Windows peut ouvrir une session tout seul au démarrage, sans demander de mot de passe : quiconque allume le PC arrive sur le Bureau. Quand le mot de passe est gardé pour cela dans le registre, il y est écrit en clair.");
        var expected = T("mot de passe demandé");

        // Le mot de passe n'est jamais lu pour être affiché : seule sa présence compte.
        var passwordStored = IsSet(registry.GetString(Hklm, WinlogonKey, "DefaultPassword"));
        if (registry.GetString(Hklm, WinlogonKey, "AutoAdminLogon") != "1")
        {
            // Pas de correction automatique : le journal qui permet d'annuler garderait une copie du mot de passe.
            return passwordStored
                ? AutoLogonCheck.Deviation(
                    T("mot de passe en clair resté dans le registre"),
                    T("aucun mot de passe gardé dans le registre"),
                    T("La session ne s'ouvre plus toute seule, mais le mot de passe enregistré pour cela est resté dans le registre, écrit en clair : les autres utilisateurs de ce PC peuvent le lire."),
                    T("Il faut un compte administrateur. Tapez « regedit » dans le menu Démarrer, choisissez « Exécuter en tant qu'administrateur », ouvrez HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon, puis supprimez la valeur « DefaultPassword », et elle seule. Si ce mot de passe sert encore, changez-le."),
                    Severity.High)
                : AutoLogonCheck.Compliant(expected, expected, explanation);
        }

        var advice = T("Si ce n'est pas vous qui l'avez voulu, coupez-le : tapez « netplwiz » dans le menu Démarrer, puis cochez « Les utilisateurs doivent entrer un nom d'utilisateur et un mot de passe ».")

            // Windows cache parfois cette case quand la connexion est réservée à Windows Hello ; le libellé de cette option change selon les versions.
            + " " + T("Si cette case n'apparaît pas : dans Paramètres > Comptes > Options de connexion, essayez de couper l'option qui autorise uniquement la connexion à Windows Hello, puis rouvrez « netplwiz ». Vous pourrez remettre cette option ensuite.");
        return passwordStored
            ? AutoLogonCheck.Deviation(T("session automatique, mot de passe en clair dans le registre"), expected, explanation, advice, Severity.High)
            : AutoLogonCheck.Deviation(T("session automatique"), expected, explanation, advice);
    }
}
