using Maus.Core.Modules.M02Repair;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Follow;

/// <summary>Où chercher d'abord : une piste tirée de ce que Windows a noté, jamais une preuve.</summary>
public enum CrashFamily
{
    /// <summary>Code illisible, ou que MAUS ne connaît pas : rien n'est deviné.</summary>
    Unknown,
    Memory,
    Driver,
    Graphics,
    Disk,
    WindowsFiles,

    /// <summary>Processeur, chaleur, réglages du BIOS.</summary>
    Hardware,

    /// <summary>Windows a noté le bouton d'alimentation, sans écran bleu ou avec le code réservé à l'appui long.</summary>
    PowerButton,

    /// <summary>Sans écran bleu ni bouton noté : courant, alimentation, chaleur, PC figé.</summary>
    PowerOrHeat,
}

/// <summary>L'endroit de MAUS qui aide pour la première chose à faire. L'interface sait l'ouvrir.</summary>
public enum CrashTool
{
    /// <summary>Carte « Mon PC a planté » de la page Suivi.</summary>
    CrashTimeline,

    /// <summary>Atelier, onglet Tests, tuile Mémoire vive.</summary>
    MemoryTest,

    /// <summary>Atelier, onglet Pilotes.</summary>
    Drivers,

    /// <summary>Constats de la santé des disques (Module 11) : jamais un test de vitesse, qui ferait travailler un disque peut-être abîmé.</summary>
    DiskHealth,

    /// <summary>« Réparer les fichiers de Windows », avec sa confirmation.</summary>
    RepairWindows,

    /// <summary>Atelier, onglet En direct : jamais un test qui pousse le PC à fond juste après un plantage.</summary>
    Temperatures,
}

/// <summary>
/// Le dernier écran bleu ou arrêt brutal noté par Windows : quoi, quand, où chercher d'abord et par quoi commencer. Il n'entre ni dans
/// l'audit ni dans le score.
/// </summary>
/// <param name="When">Heure locale à laquelle Windows l'a noté, au redémarrage.</param>
/// <param name="Kind">Écran bleu, bouton d'alimentation ou arrêt non expliqué.</param>
/// <param name="StopCode">Code d'arrêt d'un écran bleu, s'il a pu être lu.</param>
public sealed record LastCrash(DateTime When, CrashTimelineKind Kind, long? StopCode = null)
{
    /// <summary>À montrer avec toute piste.</summary>
    public static string Caution => T("C'est une piste, pas une preuve.");

    public CrashFamily Family => Kind switch
    {
        CrashTimelineKind.PowerButton => CrashFamily.PowerButton,
        CrashTimelineKind.UnexpectedShutdown => CrashFamily.PowerOrHeat,
        _ => FamiliesOf(StopCode).First,
    };

    /// <summary>Seconde cause que la page de Microsoft cite pour ce code ; <c>null</c> sinon.</summary>
    public CrashFamily? OtherFamily => Kind == CrashTimelineKind.BlueScreen ? FamiliesOf(StopCode).Other : null;

    public string Title => Kind switch
    {
        CrashTimelineKind.PowerButton => T("Votre PC a été éteint avec le bouton d'alimentation"),
        CrashTimelineKind.UnexpectedShutdown => T("Votre PC s'est arrêté sans que Windows se ferme"),
        _ => T("Votre PC a eu un écran bleu"),
    };

    public string WhenText => T("Windows l'a noté le {0}, au redémarrage suivant.", When.ToString("g", Culture));

    /// <summary>Le code à donner à un réparateur ; <c>null</c> sans écran bleu.</summary>
    public string? CodeText => Kind != CrashTimelineKind.BlueScreen
        ? null
        : StopCode is { } code ? T("Code d'arrêt {0}", HealthParsers.DescribeBugcheckInFull(code)) : T("Code d'arrêt illisible");

    /// <summary>Ce qui a pu se passer, à montrer avec <see cref="Caution"/>.</summary>
    public string Cause
    {
        get
        {
            var first = Family switch
            {
                CrashFamily.Memory => T("Ce code oriente d'abord vers la mémoire vive."),
                CrashFamily.Driver => T("Ce code oriente d'abord vers un pilote, le programme qui fait marcher un appareil du PC."),
                CrashFamily.Graphics => T("Ce code oriente d'abord vers la carte graphique ou son pilote."),
                CrashFamily.Disk => T("Ce code oriente d'abord vers un disque : fichiers abîmés, partie illisible ou câble mal branché."),
                CrashFamily.WindowsFiles => T("Une partie essentielle de Windows s'est arrêtée. Des fichiers de Windows abîmés sont une cause possible."),
                CrashFamily.Hardware => T("Ce code oriente d'abord vers le matériel : processeur, chaleur ou réglages du BIOS (overclocking, tension)."),
                CrashFamily.PowerButton => T("Windows a noté que le bouton d'alimentation a servi, comme après un appui long. On le fait en général quand le PC est figé."),
                CrashFamily.PowerOrHeat => T("Windows n'en a pas noté la cause. Ce peut être une coupure de courant, une batterie vide, l'alimentation, la chaleur, ou un PC figé éteint avec le bouton."),
                _ => StopCode is null
                    ? T("Le code de cet écran bleu n'a pas pu être lu : MAUS ne devine pas la cause.")
                    : T("MAUS ne connaît pas ce code : il ne devine pas la cause."),
            };
            var other = OtherFamily switch
            {
                CrashFamily.Memory => T("La mémoire vive peut aussi être en cause."),
                CrashFamily.Driver => T("Un pilote peut aussi être en cause."),
                CrashFamily.Disk => T("Un disque abîmé peut aussi être en cause."),
                CrashFamily.Hardware => T("Un autre composant du PC peut aussi être en cause."),
                _ => null,
            };
            return other is null ? first : first + " " + other;
        }
    }

    /// <summary>La première chose à faire. <see cref="Tool"/> y mène.</summary>
    public string FirstStep => Family switch
    {
        CrashFamily.Memory => T("Commencez par tester la mémoire vive. Un test sans erreur ne suffit pas à l'écarter."),
        CrashFamily.Driver => T("Si vous avez ajouté un appareil ou un pilote peu avant, commencez par lui : mettez son pilote à jour, ou retirez-le."),
        CrashFamily.Graphics => T("Regardez d'abord si le pilote de votre carte graphique est à jour."),
        // La page de 0x7B conseille de défaire un réglage du BIOS changé depuis peu, comme le mode du contrôleur de disque.
        CrashFamily.Disk when StopCode == 0x7B => T("Sauvegardez d'abord vos fichiers importants sur un autre appareil. Si vous avez changé un réglage du BIOS depuis peu, remettez l'ancien. Sinon, regardez l'état de vos disques."),
        CrashFamily.Disk => T("Sauvegardez d'abord vos fichiers importants sur un autre appareil. Regardez ensuite l'état de vos disques."),
        CrashFamily.WindowsFiles => T("Commencez par réparer les fichiers de Windows, avec les outils de Microsoft."),
        CrashFamily.Hardware => T("Si vous avez changé des réglages du BIOS (overclocking, tension), revenez à ceux d'origine. Vérifiez aussi que les ventilateurs tournent."),
        CrashFamily.PowerButton => T("Si vous l'avez éteint exprès, il n'y a sans doute rien à réparer. S'il était figé et que cela revient, regardez ce qui s'est passé avant."),
        CrashFamily.PowerOrHeat => T("Après une coupure de courant, il n'y a sans doute rien à réparer. Sinon, vérifiez les branchements et la multiprise, puis les températures."),
        _ => T("Cherchez ce qui a changé juste avant : un appareil, un pilote, un programme ou une mise à jour."),
    };

    public CrashTool Tool => Family switch
    {
        CrashFamily.Memory => CrashTool.MemoryTest,
        CrashFamily.Driver or CrashFamily.Graphics => CrashTool.Drivers,
        CrashFamily.Disk => CrashTool.DiskHealth,
        CrashFamily.WindowsFiles => CrashTool.RepairWindows,
        CrashFamily.Hardware or CrashFamily.PowerOrHeat => CrashTool.Temperatures,
        _ => CrashTool.CrashTimeline,
    };

    /// <summary>Texte du bouton qui ouvre <see cref="Tool"/>.</summary>
    public string ToolLabel => Tool switch
    {
        CrashTool.MemoryTest => T("Ouvrir le test de la mémoire vive"),
        CrashTool.Drivers => T("Voir mes pilotes"),
        CrashTool.DiskHealth => T("Voir l'état de mes disques"),
        CrashTool.RepairWindows => T("Réparer les fichiers de Windows"),
        CrashTool.Temperatures => T("Voir les températures"),
        _ => T("Voir les 30 derniers jours"),
    };

    /// <summary>
    /// Le dernier plantage des <see cref="CrashTimeline.Days"/> derniers jours, lu dans les mêmes événements que la ligne du temps, sans
    /// droits de plus. <c>null</c> s'il n'y en a pas, et dès qu'une des lectures échoue : un journal lu à moitié ferait prendre un écran bleu
    /// pour une coupure. À lire hors du fil de la fenêtre.
    /// </summary>
    public static LastCrash? Read(IEventLogReader logs, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(logs);

        var local = now.LocalDateTime;
        var (crashes, queries) = CrashTimelineReader.ReadCrashes(logs, local.AddDays(-CrashTimeline.Days));
        if (!Array.TrueForAll(queries, q => q.Succeeded))
        {
            return null;
        }

        // Noté par une horloge en avance : rien ne dit quand il a eu lieu.
        return crashes.Where(c => c.When <= local).MaxBy(c => c.When) is { } last ? new LastCrash(last.When, last.Kind, last.StopCode) : null;
    }

    /// <summary>
    /// Où mène la page de Microsoft de chaque code (cause, ou conseils quand elle n'en donne pas), puis une autre cause qu'elle cite aussi.
    /// Les codes sont ceux que <see cref="HealthParsers.BugcheckName"/> nomme : un code ajouté là-bas l'est ici aussi. Pages relues le 22/12/2026
    /// (0x19, 0x7B, 0x9C, 0x10E et 0x1C8 : le 23/12/2026), toutes sous
    /// https://learn.microsoft.com/windows-hardware/drivers/debugger/ (le nom de la page suit chaque code). La piste de l'audit
    /// (<see cref="HealthParsers.BugcheckHint"/>) parle du même écran bleu : les deux ne doivent pas se contredire.
    /// </summary>
    private static (CrashFamily First, CrashFamily? Other) FamiliesOf(long? code) => code switch
    {
        0x1A => (CrashFamily.Memory, CrashFamily.Driver), // bug-check-0x1a--memory-management
        0x50 => (CrashFamily.Memory, CrashFamily.Driver), // bug-check-0x50--page-fault-in-nonpaged-area
        0x7F or 0x1000007F => (CrashFamily.Memory, CrashFamily.Hardware), // bug-check-0x7f--unexpected-kernel-mode-trap, bug-check-0x1000007f--unexpected-kernel-mode-trap-m
        0x12B => (CrashFamily.Memory, CrashFamily.Driver), // bug-check-0x12b---faulty-hardware-corrupted-page

        // La page cite aussi un matériel défaillant ; l'audit nomme la mémoire vive, qui en fait partie.
        0x0A => (CrashFamily.Driver, CrashFamily.Hardware), // bug-check-0xa--irql-not-less-or-equal
        0x19 => (CrashFamily.Driver, CrashFamily.Memory), // bug-check-0x19--bad-pool-header
        0x1E => (CrashFamily.Driver, CrashFamily.Hardware), // bug-check-0x1e--kmode-exception-not-handled
        0x3B => (CrashFamily.Driver, null), // bug-check-0x3b--system-service-exception
        0x7E or 0x1000007E => (CrashFamily.Driver, CrashFamily.Hardware), // bug-check-0x7e--system-thread-exception-not-handled, bug-check-0x1000007e--system-thread-exception-not-handled-m
        0x8E or 0x1000008E => (CrashFamily.Driver, CrashFamily.Hardware), // bug-check-0x8e--kernel-mode-exception-not-handled, bug-check-0x1000008e--kernel-mode-exception-not-handled-m
        0x9F => (CrashFamily.Driver, null), // bug-check-0x9f--driver-power-state-failure
        0xC2 => (CrashFamily.Driver, CrashFamily.Memory), // bug-check-0xc2--bad-pool-caller
        0xC5 => (CrashFamily.Driver, null), // bug-check-0xc5--driver-corrupted-expool
        0xD1 => (CrashFamily.Driver, null), // bug-check-0xd1--driver-irql-not-less-or-equal
        0x133 => (CrashFamily.Driver, null), // bug-check-0x133-dpc-watchdog-violation

        // La page accuse un pilote, puis conseille de retirer un matériel ajouté depuis peu ; elle ne nomme pas la mémoire vive, que l'audit cite.
        0x139 => (CrashFamily.Driver, CrashFamily.Hardware), // bug-check-0x139--kernel-security-check-failure

        // La page ne donne pas de cause : elle conseille de chercher l'appareil ou le pilote fautif, puis de tester la mémoire.
        0x154 => (CrashFamily.Driver, CrashFamily.Memory), // bug-check-0x154--unexpected-store-exception

        0xEA or 0x100000EA => (CrashFamily.Graphics, null), // bug-check-0xea--thread-stuck-in-device-driver, bug-check-0x100000ea--thread-stuck-in-device-driver-m
        0x10E => (CrashFamily.Graphics, null), // bug-check-0x10e---video-memory-management-internal
        0x116 => (CrashFamily.Graphics, null), // bug-check-0x116---video-tdr-failure
        0x117 => (CrashFamily.Graphics, null), // bug-check-0x117---video-tdr-timeout-detected
        0x119 => (CrashFamily.Graphics, null), // bug-check-0x119---video-scheduler-internal-error

        0x24 => (CrashFamily.Disk, null), // bug-check-0x24--ntfs-file-system
        0x77 => (CrashFamily.Disk, CrashFamily.Memory), // bug-check-0x77--kernel-stack-inpage-error
        0x7A => (CrashFamily.Disk, CrashFamily.Memory), // bug-check-0x7a--kernel-data-inpage-error
        0x7B => (CrashFamily.Disk, CrashFamily.Driver), // bug-check-0x7b--inaccessible-boot-device

        // La page ne donne pas de cause. Parmi ses conseils, l'audit et cette carte gardent les deux mêmes : les fichiers de Windows et un
        // disque abîmé. Elle conseille aussi de revoir un appareil ou un pilote ajouté depuis peu.
        0xEF => (CrashFamily.WindowsFiles, CrashFamily.Disk), // bug-check-0xef--critical-process-died

        0x9C => (CrashFamily.Hardware, CrashFamily.Memory), // bug-check-0x9c--machine-check-exception, qui renvoie à celle de 0x124
        0x101 => (CrashFamily.Hardware, null), // bug-check-0x101---clock-watchdog-timeout
        0x124 => (CrashFamily.Hardware, CrashFamily.Memory), // bug-check-0x124---whea-uncorrectable-error

        // Écran d'arrêt voulu par Windows quand le bouton d'alimentation reste appuyé : le code ne dit rien de plus.
        0x1C8 => (CrashFamily.PowerButton, null), // bug-check-0x1c8--manually-initiated-power-button-hold

        _ => (CrashFamily.Unknown, null),
    };
}

/// <summary>Ce que MAUS fait du dernier plantage à son ouverture.</summary>
/// <param name="ToShow">À montrer jusqu'à ce que la personne dise l'avoir compris ; <c>null</c> : ne rien dire.</param>
/// <param name="ToNote">À garder tout de suite dans <see cref="Preferences.UserPreferences.LastCrashUnderstood"/> : plantage passé sous silence, qui ne doit pas revenir à l'ouverture suivante.</param>
public sealed record CrashNotice(LastCrash? ToShow, DateTimeOffset? ToNote = null)
{
    /// <summary>À la toute première ouverture de MAUS, un plantage plus ancien n'est pas une nouvelle (durée choisie par MAUS).</summary>
    public const int FirstOpeningDays = 7;

    private static CrashNotice Nothing { get; } = new(ToShow: null);

    /// <param name="last">Ce qu'a rendu <see cref="LastCrash.Read"/>.</param>
    /// <param name="understood"><see cref="Preferences.UserPreferences.LastCrashUnderstood"/>. Une date impossible ou à venir est ignorée : elle cacherait tous les plantages suivants.</param>
    /// <param name="firstOpening">Toute première ouverture de MAUS sur ce compte.</param>
    public static CrashNotice AtOpening(LastCrash? last, DateTimeOffset? understood, bool firstOpening, DateTimeOffset now)
    {
        if (last is null)
        {
            return Nothing;
        }

        var at = DateOf(last);
        var age = now - at;
        if (age < TimeSpan.Zero || age >= TimeSpan.FromDays(CrashTimeline.Days))
        {
            return Nothing;
        }

        if (understood is { } seen && StoredValues.IsPossibleDate(seen) && seen <= now && at <= seen)
        {
            return Nothing;
        }

        return firstOpening && age >= TimeSpan.FromDays(FirstOpeningDays) ? new CrashNotice(null, at) : new CrashNotice(last);
    }

    /// <summary>La date à garder quand la personne dit avoir compris.</summary>
    public static DateTimeOffset DateOf(LastCrash crash)
    {
        ArgumentNullException.ThrowIfNull(crash);
        return new DateTimeOffset(crash.When);
    }
}
