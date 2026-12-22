using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M08Bios;

/// <summary>
/// Mode de démarrage de Windows (<see cref="IFirmwareTypeSource"/>, sans droits administrateur) et ce qu'il change aux conseils qui font
/// toucher au BIOS : Secure Boot (Modules 1 et 8) et Resizable BAR (Module 9). Une information : MAUS ne change ni le BIOS ni BitLocker.
/// </summary>
/// <remarks>
/// Un Windows installé en mode hérité ne démarre plus quand le BIOS passe en UEFI ; le disque se convertit d'abord avec MBR2GPT :
/// https://learn.microsoft.com/windows/security/hardware-security/tpm/tpm-recommendations
/// La prochaine mise à jour annuelle demandera l'UEFI, les versions actuelles restent corrigées, un guide de conversion est annoncé (KB5143468) :
/// https://support.microsoft.com/servicing/os/windows/docs/2026/12/kb5143468-legacy-bios-boot-support-removal-from-future-windows-releases
/// https://learn.microsoft.com/windows/whats-new/deprecated-features
/// Réglages de démarrage et clé BitLocker : https://learn.microsoft.com/windows/security/operating-system-security/data-protection/bitlocker/faq
/// Pages lues le 22/12/2026.
/// </remarks>
internal static class StartupMode
{
    // Valeurs FIRMWARE_TYPE (winnt.h) : 1 = FirmwareTypeBios, 2 = FirmwareTypeUefi. Toute autre valeur : mode non connu.
    internal const int Legacy = 1;
    internal const int Uefi = 2;

    public static string LegacyCurrent => T("sans objet : PC démarré en mode BIOS hérité (CSM)");

    public static string LegacyExplanation => T("Secure Boot n'existe qu'en mode UEFI, et Windows a démarré ici en mode BIOS hérité (CSM). Ce Windows fonctionne et continue de recevoir ses correctifs ; " +
        "Microsoft annonce que la prochaine version annuelle de Windows 11 demandera le mode UEFI.");

    /// <param name="isVirtualMachine">Le mode de démarrage y est un réglage de la machine virtuelle : ni BIOS à ouvrir, ni CSM à couper.</param>
    public static string LegacyAdvice(bool isVirtualMachine) => isVirtualMachine
        ? T("Ne passez pas cette machine virtuelle en mode UEFI sans préparation : ce Windows ne démarrerait plus, jusqu'à ce que vous remettiez le réglage d'avant. " +
        "Il faudrait d'abord sauvegarder vos fichiers, puis convertir le disque avec l'outil MBR2GPT de Microsoft. " +
        "Microsoft annonce un guide avant la prochaine version annuelle de Windows 11.")
        : T("Ne désactivez pas le CSM seul dans le BIOS : ce Windows ne démarrerait plus, jusqu'à ce que vous le remettiez. " +
        "Il faudrait d'abord sauvegarder vos fichiers, puis convertir le disque avec l'outil MBR2GPT de Microsoft. " +
        "Microsoft annonce un guide avant la prochaine version annuelle de Windows 11.");

    public static string IfItNoLongerStarts => T("Si le PC ne démarre plus, remettez le réglage d'avant dans le BIOS.");

    /// <summary>Machine virtuelle : le réglage n'est ni dans un BIOS ni sur une carte mère.</summary>
    public static string InVirtualMachine => T("Secure Boot se règle dans les paramètres de cette machine virtuelle, sur le PC qui l'héberge.");

    /// <summary>À lire avant de changer un réglage de démarrage du BIOS, quand Windows n'a pas démarré en mode hérité.</summary>
    public static string BeforeChanging(int? mode)
    {
        var key = T("Notez d'abord votre clé de récupération BitLocker : Windows peut la demander après ce changement.");
        return mode == Uefi
            ? key
            : T("Vérifiez dans Informations système (msinfo32) que « Mode BIOS » indique UEFI ; sinon, ne changez rien, car Windows ne démarrerait plus.") + " " + key;
    }
}
