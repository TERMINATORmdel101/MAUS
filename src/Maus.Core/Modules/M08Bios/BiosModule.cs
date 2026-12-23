using System.Diagnostics.Eventing.Reader;
using System.Text;
using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Workshop;
using Microsoft.Win32;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M08Bios;

/// <summary>
/// Module 8 — BIOS. Identifie la carte mère et l'âge du BIOS, vérifie le microcode Intel 0x12F et le déploiement
/// des certificats Secure Boot 2023, puis indique la page officielle du fabricant. Ne télécharge ni ne flashe rien.
/// </summary>
public sealed class BiosModule : IAuditModule
{
    internal const string BiosQuery = "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS";
    internal const string BoardQuery = "SELECT Manufacturer, Product, Version FROM Win32_BaseBoard";
    internal const string BitLockerQuery = "SELECT DeviceID, DriveLetter, ProtectionStatus, VolumeType FROM Win32_EncryptableVolume";
    private const string BitLockerId = "M08.bitlocker";
    private const string SecureBootId = "M08.secure-boot";
    internal const string CpuKey = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0";
    internal const string SecureBootStateKey = @"SYSTEM\CurrentControlSet\Control\SecureBoot\State";
    internal const string ServicingKey = @"SYSTEM\CurrentControlSet\Control\SecureBoot\Servicing";
    internal const string TpmWmiProvider = "Microsoft-Windows-TPM-WMI";
    internal const uint RequiredMicrocode = 0x12F;

    /// <summary>
    /// Événements du fournisseur Microsoft-Windows-TPM-WMI, d'après les textes que ce fournisseur publie (relus le 25/11/2026 sur
    /// Windows 11, build 26300) : 1808 = clés et autorités de certification Secure Boot mises à jour ; 1801 = certificats disponibles
    /// mais « pas encore appliqués au microprogramme » (une attente, pas une erreur) ; 1795 = le microprogramme a renvoyé une erreur ;
    /// 1796 = la mise à jour n'a pas pu écrire une variable Secure Boot ; 1802 = mise à jour « bloquée en raison d'un problème de
    /// microprogramme connu », avec la consigne de vérifier auprès du fournisseur s'il existe une mise à jour du microprogramme ;
    /// 1803 = aucune clé KEK signée par la clé de plateforme, avec la consigne de vérifier auprès du fabricant de l'appareil.
    /// </summary>
    internal const int SecureBootUpdated = 1808;

    /// <summary>Certificats disponibles, pas encore appliqués au microprogramme : une attente (voir <see cref="SecureBootUpdated"/>).</summary>
    internal const int SecureBootPending = 1801;

    /// <summary>Échecs de la mise à jour (voir <see cref="SecureBootUpdated"/>) : 1795, 1796, 1802, 1803.</summary>
    internal static readonly int[] SecureBootFailures = [1795, 1796, SecureBootKnownIssue, 1803];

    /// <summary>Mise à jour bloquée par un problème connu du microprogramme (voir <see cref="SecureBootUpdated"/>).</summary>
    internal const int SecureBootKnownIssue = 1802;

    /// <summary>
    /// Windows n'a pas appliqué une mise à jour de Secure Boot, car elle ferait passer BitLocker en récupération : ni un échec du
    /// microprogramme, ni une affaire de BIOS (KB5016061, <see cref="SecureBootEventsUrl"/>, lue le 22/12/2026).
    /// </summary>
    internal const int SecureBootBitLocker = 1032;

    /// <summary>Un redémarrage est nécessaire avant d'appliquer une mise à jour de Secure Boot (même page que <see cref="SecureBootBitLocker"/>).</summary>
    internal const int SecureBootRestart = 1800;

    /// <summary>Événements de Secure Boot expliqués par Microsoft ; pour 1032, la suspension de BitLocker pendant deux redémarrages.</summary>
    internal const string SecureBootEventsUrl = "https://support.microsoft.com/help/5016061";

    /// <summary>Page Windows Update des Paramètres (Microsoft Learn, « Launch Windows Settings »).</summary>
    internal const string WindowsUpdatePage = "ms-settings:windowsupdate";

    private const string IntelAdvisoryUrl = "https://www.intel.com/content/www/us/en/support/articles/000102331/processors.html";
    private static string UpdateCategory => T("Mise à jour du BIOS");
    private static string CertificatesCategory => T("Certificats Secure Boot 2023");
    private static string PreparationCategory => T("Avant la mise à jour");
    internal const int EventWindowDays = 180;
    internal const int OldBiosDays = 365;

    /// <summary>Message affiché avant toute mise à jour du BIOS.</summary>
    internal static string UpdateWarning => T("La mise à jour du BIOS est une opération manuelle et sensible. Téléchargez-le uniquement sur le site du fabricant " +
        "et suivez ses vidéos officielles. Branchez un portable sur secteur et ne coupez jamais l'alimentation : la carte mère " +
        "pourrait devenir inutilisable. Notez d'abord votre clé BitLocker. Vos réglages BIOS, dont XMP/EXPO, peuvent revenir " +
        "aux valeurs par défaut. Bon à savoir : MAUS n'installe aucun BIOS, c'est vous qui lancez la mise à jour avec l'outil " +
        "du fabricant. Une erreur pendant l'opération peut provoquer une panne ou une perte de données, et certains fabricants " +
        "limitent leur garantie dans ce cas.");

    private readonly IFirmwareVariableReader _firmware;
    private readonly IFirmwareTypeSource _startupMode;

    public BiosModule()
        : this(new WindowsFirmwareVariableReader())
    {
    }

    /// <param name="firmware">Lecture des variables du microprogramme.</param>
    /// <param name="startupMode">Mode de démarrage ; par défaut, celui de Windows.</param>
    internal BiosModule(IFirmwareVariableReader firmware, IFirmwareTypeSource? startupMode = null)
    {
        _firmware = firmware;
        _startupMode = startupMode ?? new Win32FirmwareTypeSource();
    }

    public string Id => "M08";

    public string Title => "BIOS";

    public int Order => 80;

    public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var bios = QueryAll(context.Cim, BiosQuery, CimScopes.Default);
        var board = QueryAll(context.Cim, BoardQuery, CimScopes.Default);
        var boardRow = board.Rows.Count > 0 ? board.Rows[0] : null;
        var target = BiosVendorDirectory.Resolve(
            context.Hardware.Manufacturer,
            context.Hardware.Model,
            context.Hardware.IsLaptop,
            boardRow?.GetString("Manufacturer")?.Trim() ?? context.Hardware.BoardManufacturer,
            boardRow?.GetString("Product")?.Trim() ?? context.Hardware.BoardProduct);

        var findings = new List<Finding> { DetectBiosAge(bios, target, context) };
        if (DetectMicrocode(context, target) is { } microcode)
        {
            findings.Add(microcode);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var startupMode = _startupMode.Read();
        var (secureBootFinding, secureBootEnabled) = DetectSecureBoot(context.Registry, startupMode);
        var servicing = ReadServicing(context.Registry);
        var (servicingEvents, waitsForBitLocker) = DetectServicingEvents(context, secureBootEnabled, servicing.IsPaused, target);
        findings.Add(DetectCertificateStatus(servicing, secureBootEnabled, waitsForBitLocker || servicing.StoppedByBitLocker, target));
        findings.Add(DetectFirmwareError(servicing, secureBootEnabled, target));
        findings.Add(servicingEvents);
        if (DetectDefaultKeys(context, servicing, target) is { } defaultKeys)
        {
            findings.Add(defaultKeys);
        }

        findings.Add(DetectBootManager(servicing));

        cancellationToken.ThrowIfCancellationRequested();
        var bitLocker = BitLockerState.Read(context.Cim, context.IsElevated);

        // Secure Boot à réactiver : même encadré que pour une mise à jour du BIOS, avec une introduction qui parle de ce réglage.
        findings.Add(secureBootEnabled == false && secureBootFinding.Status != FindingStatus.Info
            ? secureBootFinding with { Callout = bitLocker.BiosSettingCallout(context.Hardware.IsVirtualMachine) }
            : secureBootFinding);
        findings.Add(DetectBitLocker(bitLocker));
        findings.Add(DetectBoard(board, boardRow, target));
        if (context.Hardware.IsVirtualMachine)
        {
            // Pas de BIOS à mettre à jour ici : l'encadré d'avant une mise à jour n'a pas lieu d'être, celui de Secure Boot reste.
            // Le constat BitLocker garde le sien : d'autres conseils (DEP, pilotes signés) y renvoient pour la suspension.
            return Task.FromResult<IReadOnlyList<Finding>>([.. findings.Select(f => InVirtualMachine(f, startupMode, PageAdvice(target)))
                .Select(f => f.Id == BitLockerId ? f with { Callout = bitLocker.VirtualMachineCallout } : f)]);
        }

        findings.Add(DescribeUpdateMethod(context, target));

        // L'encadré va dans le constat BitLocker et partout où MAUS parle de mettre à jour le BIOS. Celui de l'attente BitLocker (événement 1032) reste.
        var callout = bitLocker.BiosUpdateCallout;
        var warning = UpdateWarning;
        var page = PageAdvice(target);
        bool LeadsToAnUpdate(Finding f) => f.Id == BitLockerId
            || f.Advice?.Contains(warning, StringComparison.Ordinal) == true
            || (f.Callout is null
                && f.Id is "M08.ca2023-status" or "M08.ca2023-error" or "M08.secure-boot-events"
                && f.Advice?.Contains(page, StringComparison.Ordinal) == true);
        return Task.FromResult<IReadOnlyList<Finding>>([.. findings.Select(f => LeadsToAnUpdate(f) ? f with { Callout = callout } : f)]);
    }

    /// <summary>
    /// Machine virtuelle : ni carte mère, ni page de fabricant, ni BIOS à mettre à jour ici. Les états et les textes « Constaté » ne changent
    /// pas, sauf l'âge du BIOS, qui n'est plus qu'une information.
    /// </summary>
    /// <param name="pageAdvice">Renvoi vers le fabricant, à retirer de tous les conseils du module.</param>
    private static Finding InVirtualMachine(Finding finding, int? startupMode, string pageAdvice) => finding.Id switch
    {
        "M08.bios-age" when finding.Status is FindingStatus.Ok or FindingStatus.Info => finding with
        {
            Status = FindingStatus.Info,
            Severity = Severity.Info,
            Expected = null,
            Explanation = T("Ce PC est une machine virtuelle : son BIOS est simulé par le logiciel de virtualisation, son âge ne dit rien du matériel réel."),
            Advice = null,
        },
        "M08.bios-age" => finding with { Advice = null },
        "M08.board" => finding with
        {
            Title = T("Carte mère"),
            Explanation = T("Ce PC est une machine virtuelle : ce modèle est celui que le logiciel de virtualisation annonce, il n'y a pas de BIOS à télécharger."),
            Advice = null,
        },
        SecureBootId when finding.Status == FindingStatus.Warning => finding with
        {
            Advice = StartupMode.BeforeChanging(startupMode) + " " + StartupMode.InVirtualMachine,
        },

        // Secure Boot n'est une information qu'en mode hérité.
        SecureBootId when finding.Status == FindingStatus.Info => finding with { Advice = StartupMode.LegacyAdvice(isVirtualMachine: true) },
        _ when finding.Advice?.Contains(pageAdvice, StringComparison.Ordinal) != true => finding,
        "M08.intel-microcode" => finding with
        {
            Advice = T("Ce PC est une machine virtuelle : le microcode se met à jour sur le PC qui l'héberge. Lancez MAUS sur ce PC pour le vérifier."),
        },
        "M08.dbdefault" => finding with
        {
            Advice = T("Ne restaurez pas les clés Secure Boot par défaut dans les paramètres de cette machine virtuelle : Windows pourrait ne plus démarrer."),
        },
        _ => finding with
        {
            Advice = T("Ce PC est une machine virtuelle : son micrologiciel est fourni par le logiciel de virtualisation. Installez les mises à jour de Windows dans cette machine virtuelle, " +
                "et gardez le logiciel de virtualisation à jour sur le PC qui l'héberge. Ne désactivez pas Secure Boot."),
        },
    };

    private static Finding DetectBiosAge(CimQuery bios, BiosTarget target, AuditContext context)
    {
        const string id = "M08.bios-age";
        var title = T("Âge du BIOS");
        if (bios.Rows.Count == 0)
        {
            return bios.Denied
                ? Finding.AdminRequired(id, title, UpdateCategory)
                : Finding.Unknown(id, title, T("Informations du BIOS illisibles (Win32_BIOS)."), UpdateCategory);
        }

        var row = bios.Rows[0];
        var version = row.GetString("SMBIOSBIOSVersion")?.Trim();
        var versionText = string.IsNullOrEmpty(version) ? T("version inconnue") : T("version {0}", version);
        var date = row.GetDay("ReleaseDate");
        if (date is null)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = UpdateCategory,
                Status = FindingStatus.Unknown,
                Current = T("{0}, date inconnue", versionText),
                Explanation = T("Le BIOS ne publie pas sa date de sortie : son âge ne peut pas être calculé."),
                Advice = PageAdvice(target),
            };
        }

        double AgeDays(DateTime day) => (context.Now.LocalDateTime.Date - day.Date).TotalDays;
        string Describe(DateTime day) => T("{0}, du {1} ({2})", versionText, FormatDate(day), FormatAge(Math.Max(0, (int)(AgeDays(day) / 30.44))));
        var ageDays = AgeDays(date.Value);
        var old = ageDays > OldBiosDays;
        return new Finding
        {
            Id = id,
            Title = title,
            Category = UpdateCategory,

            // L'âge seul n'est jamais un écart : le microcode et les certificats ont leur propre constat.
            Status = old ? FindingStatus.Info : FindingStatus.Ok,
            Severity = old ? Severity.Info : Severity.Low,
            Current = Describe(date.Value),
            FormerCurrent = Describe(CimDateTime.FormerDay(date.Value, context.TimeZone)),

            // L'âge change tous les mois ; un autre BIOS est une autre situation.
            State = new WantedState((version ?? string.Empty) + "|" + date.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
            Expected = old ? null : T("moins de 12 mois"),
            Explanation = T("Le BIOS est le micrologiciel de la carte mère. Ses mises à jour corrigent surtout la stabilité et la sécurité " +
                "(microcode du processeur, certificats Secure Boot) ; le gain de performances est rarement mesurable.")
                + (old ? T(" Son âge n'est pas un défaut, et MAUS ne sait pas s'il existe une version plus récente : c'est une simple information.") : string.Empty),
            Advice = old ? T("Vérifiez s'il existe une version plus récente. {0} {1}", PageAdvice(target), UpdateWarning) : null,
        };
    }

    /// <summary>
    /// Modèle 191 (0xBF) : ces Core de bureau de 13e et 14e génération suivent leur propre série de microcodes, bien en
    /// dessous de 0x12F ; seul le modèle 183 (0xB7) suit la série 0x12F (notes de version d'Intel, 06-bf-02, 06-bf-05 et 06-b7-01).
    /// </summary>
    internal static bool HasOwnMicrocodeSeries(string? identifier) =>
        identifier?.Contains(" Model 191 ", StringComparison.OrdinalIgnoreCase) == true;

    private static Finding? DetectMicrocode(AuditContext context, BiosTarget target)
    {
        var concerned = context.Hardware.Cpu.IsIntelRaptorLakeDesktop;
        var spared = context.Hardware.Cpu.IsIntelRaptorLakeI5NonK;
        var title = T("Microcode Intel (correction 0x12F)");
        uint? revision;
        uint? previous;
        bool ownSeries;
        try
        {
            revision = MicrocodeRevision.Parse(context.Registry.GetBinary(RegistryHive.LocalMachine, CpuKey, "Update Revision"));
            previous = MicrocodeRevision.Parse(context.Registry.GetBinary(RegistryHive.LocalMachine, CpuKey, "Previous Update Revision"));
            ownSeries = concerned && HasOwnMicrocodeSeries(context.Registry.GetString(RegistryHive.LocalMachine, CpuKey, "Identifier"));
        }
        catch (MausAccessDeniedException)
        {
            return concerned ? Finding.AdminRequired("M08.intel-microcode", title, UpdateCategory) : null;
        }

        if (!concerned || ownSeries)
        {
            return revision is null ? null : new Finding
            {
                Id = "M08.microcode",
                Title = T("Révision du microcode du processeur"),
                Category = UpdateCategory,
                Status = FindingStatus.Info,
                Current = MicrocodeRevision.Format(revision.Value),
                Explanation = spared
                    ? T("Le microcode corrige le fonctionnement interne du processeur ; il est fourni par le BIOS et parfois par Windows. " +
                        "Intel a indiqué en 2024 que les Core i5 de bureau sans K, de 13e et 14e génération, ne sont pas touchés par l'instabilité signalée sur les Core i7, i9 et i5 en K ou KF. " +
                        "Un BIOS à jour reste une bonne chose.")
                    : ownSeries
                    ? T("Ce modèle de processeur suit sa propre numérotation du microcode : le repère 0x12F de l'alerte Intel ne s'y compare pas, et MAUS ne peut pas dire si la correction d'Intel est présente. Gardez le BIOS à jour et les réglages « Intel Default Settings ».")
                    : T("Le microcode corrige le fonctionnement interne du processeur ; il est fourni par le BIOS et parfois par Windows. " +
                        "Votre processeur n'est pas concerné par l'alerte Intel 0x12F (Core i7, i9 et i5 en K ou KF de bureau de 13e et 14e génération)."),
            };
        }

        const string id = "M08.intel-microcode";

        // Garantie prolongée : le tableau d'Intel ne contient ni i5 sans K, ni modèle T.
        // https://www.intel.com/content/www/us/en/support/articles/000024255/processors.html
        var explanation = T("Les Core i7, i9 et i5 en K ou KF de bureau de 13e et 14e génération peuvent se dégrader avec le temps (instabilité croissante). " +
            "Intel demande un BIOS avec le microcode 0x12F ou ultérieur, recommande les réglages « Intel Default Settings » " +
            "et prolonge de deux ans la garantie des modèles qu'il liste.");
        if (revision is null)
        {
            return Finding.Unknown(id, title, T("Révision du microcode illisible dans le registre (Update Revision)."), UpdateCategory);
        }

        if (revision < RequiredMicrocode)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = UpdateCategory,
                Status = FindingStatusExtensions.ForDeviation(Severity.High),
                Severity = Severity.High,
                Current = MicrocodeRevision.Format(revision.Value),
                Expected = T("0x12F ou plus"),
                Explanation = explanation,
                Advice = T("Mettez à jour le BIOS dès que possible. {0} Recommandations d'Intel : {1}. " +
                    "Gardez ensuite les « Intel Default Settings » dans le BIOS. {2}", PageAdvice(target), IntelAdvisoryUrl, UpdateWarning),
            };
        }

        if (previous is not null && previous < RequiredMicrocode)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = UpdateCategory,
                Status = FindingStatusExtensions.ForDeviation(Severity.Low),
                Severity = Severity.Low,
                Current = T("{0} chargé par Windows, {1} fourni par le BIOS", MicrocodeRevision.Format(revision.Value), MicrocodeRevision.Format(previous.Value)),
                Expected = T("0x12F ou plus, fourni par le BIOS"),
                Explanation = explanation + T(" Windows applique un microcode récent au démarrage, mais celui du BIOS semble plus ancien ; MAUS ne peut pas le confirmer."),
                Advice = T("Intel conseille d'installer le microcode par le BIOS. {0} {1}", PageAdvice(target), UpdateWarning),
            };
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = UpdateCategory,
            Status = FindingStatus.Ok,
            Severity = Severity.High,
            Current = MicrocodeRevision.Format(revision.Value),
            Expected = T("0x12F ou plus"),
            Explanation = explanation,
        };
    }

    private static (Finding Finding, bool? Enabled) DetectSecureBoot(IRegistryReader registry, int? startupMode)
    {
        const string id = SecureBootId;
        var title = T("Secure Boot");
        var explanation = T("Secure Boot vérifie la signature de tout ce qui démarre avant Windows. Les certificats 2023 ne servent que s'il est actif.");
        int? value;
        try
        {
            value = registry.GetDword(RegistryHive.LocalMachine, SecureBootStateKey, "UEFISecureBootEnabled");
        }
        catch (MausAccessDeniedException)
        {
            return (Finding.AdminRequired(id, title, CertificatesCategory), null);
        }

        var finding = value switch
        {
            // Secure Boot n'existe pas en mode hérité : rien à activer, et changer le mode seul empêcherait ce Windows de démarrer.
            not 1 when startupMode == StartupMode.Legacy => new Finding
            {
                Id = id,
                Title = title,
                Category = CertificatesCategory,
                Status = FindingStatus.Info,
                Current = StartupMode.LegacyCurrent,
                FormerCurrent = value == 0 ? T("désactivé") : T("non renseigné"),
                Explanation = explanation + " " + StartupMode.LegacyExplanation,
                Advice = StartupMode.LegacyAdvice(isVirtualMachine: false),
            },
            1 => new Finding
            {
                Id = id,
                Title = title,
                Category = CertificatesCategory,
                Status = FindingStatus.Ok,
                Current = T("actif"),
                Expected = T("actif"),
                Explanation = explanation,
            },
            0 => new Finding
            {
                Id = id,
                Title = title,
                Category = CertificatesCategory,
                Status = FindingStatusExtensions.ForDeviation(Severity.Medium),
                Severity = Severity.Medium,
                Current = T("désactivé"),
                Expected = T("activé"),
                Explanation = explanation + T(" Certains jeux en ligne (anti-triche) l'exigent aussi."),
                Advice = StartupMode.BeforeChanging(startupMode) + " " +
                    T("Secure Boot se réactive dans le BIOS (menu Boot ou Security ; le mode UEFI doit être actif et le CSM désactivé). " +
                    "Si un autre système (Linux par exemple) démarre sur ce PC, vérifiez d'abord qu'il est compatible avec Secure Boot.") +
                    " " + StartupMode.IfItNoLongerStarts,
            },
            _ => new Finding
            {
                Id = id,
                Title = title,
                Category = CertificatesCategory,
                Status = FindingStatus.Unknown,
                Current = T("non renseigné"),
                Expected = T("actif"),
                Explanation = startupMode == StartupMode.Uefi
                    ? T("Windows ne publie pas l'état de Secure Boot (valeur UEFISecureBootEnabled absente), alors que ce PC a démarré en mode UEFI : MAUS ne peut pas dire s'il est actif.")
                    : T("Windows ne publie pas l'état de Secure Boot (valeur UEFISecureBootEnabled absente) : " +
                    "PC démarré en mode BIOS hérité (CSM) ou firmware sans Secure Boot."),
            },
        };
        return (finding, value switch { 1 => true, 0 => false, _ => null });
    }

    /// <summary>
    /// Windows attend à cause de BitLocker (événement 1032) : la marche de Microsoft, en information. MAUS ne suspend rien. Une seule
    /// adresse : à l'écran, le bouton du conseil ouvre la première. L'aide sur la clé est dans <see cref="BitLockerWaitCallout"/>.
    /// </summary>
    private static string BitLockerWaitAdvice => T("Windows n'a pas appliqué une mise à jour de Secure Boot : avec le réglage BitLocker actuel, le PC demanderait sa clé de récupération. " +
        "Retrouvez et notez d'abord cette clé. Suivez ensuite les étapes données par Microsoft pour l'événement 1032 : {0}. Elles suspendent BitLocker le temps de deux redémarrages ; vérifiez ensuite que la protection a repris.",
        SecureBootEventsUrl);

    /// <summary>Encadré de <see cref="BitLockerWaitAdvice"/>, avec son propre bouton vers l'aide sur la clé.</summary>
    private static string BitLockerWaitCallout =>
        T("À faire d'abord : retrouvez et notez votre clé de récupération BitLocker. Page de Microsoft pour la retrouver : {0}", BitLockerState.RecoveryKeyHelpUrl);

    /// <summary>Fin des conseils qui renvoient au fabricant : sans sa clé, il n'existe pas de méthode à la main (https://support.microsoft.com/kb/5085046).</summary>
    private static string NothingElseToDo => T("Si le fabricant ne propose rien, vous ne pouvez rien faire de plus. Ne désactivez pas Secure Boot.");

    private static Finding DetectCertificateStatus(ServicingState servicing, bool? secureBootEnabled, bool waitsForBitLocker, BiosTarget target)
    {
        const string id = "M08.ca2023-status";
        var title = T("Certificats Secure Boot 2023");
        var explanation = T("Les certificats Microsoft de 2011 qui valident le démarrage ont expiré en juin 2026 (KEK CA et UEFI CA) ; " +
            "le Windows Production PCA 2011 a expiré le 19 octobre 2026. Windows installe les certificats 2023 dans le firmware ; " +
            "certains PC exigent d'abord un BIOS récent du fabricant.");
        if (servicing.Denied)
        {
            return Finding.AdminRequired(id, title, CertificatesCategory);
        }

        var status = servicing.Status;
        if (status is null)
        {
            return secureBootEnabled == true
                ? Finding.Unknown(id, title, T("Windows n'a pas encore renseigné l'état du déploiement (valeur UEFICA2023Status absente)."), CertificatesCategory)
                : NotApplicable(id, title, T("non renseigné"), explanation);
        }

        if (status.Equals("Updated", StringComparison.OrdinalIgnoreCase))
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = CertificatesCategory,
                Status = FindingStatus.Ok,
                Severity = Severity.Medium,
                Current = T("à jour (Updated)"),
                Expected = T("à jour (Updated)"),
                Explanation = explanation,
            };
        }

        var current = status switch
        {
            _ when status.Equals("NotStarted", StringComparison.OrdinalIgnoreCase) => T("non commencé (NotStarted)"),
            _ when status.Equals("InProgress", StringComparison.OrdinalIgnoreCase) => T("en cours (InProgress)"),
            _ => status,
        };
        if (secureBootEnabled != true)
        {
            return NotApplicable(id, title, current, explanation);
        }

        // Ce que cela change pour la personne, d'après Microsoft (https://support.microsoft.com/help/5062710, lue le 22/12/2026).
        var effect = T("Votre PC continue de démarrer et de recevoir ses mises à jour ; sans les certificats de 2023, il ne reçoit plus les nouvelles protections du démarrage.");
        var finding = new Finding
        {
            Id = id,
            Title = title,
            Category = CertificatesCategory,
            Status = FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = current,
            Expected = T("à jour (Updated)"),
            Explanation = effect + " " + explanation,
            Reason = effect,
            Advice = T("Installez toutes les mises à jour de Windows Update, puis redémarrez deux fois (et non « Arrêter »). Si l'état ne progresse pas, " +
                "installez le dernier BIOS du fabricant. {0} L'état est aussi visible dans Sécurité Windows > Sécurité des appareils.", PageAdvice(target)) + " " + NothingElseToDo,
            SettingsPage = WindowsUpdatePage,
        };

        // En pause : Microsoft écrit « No action is needed », la mise à jour reprendra seule (https://support.microsoft.com/help/5087130).
        // Une mise à jour du micrologiciel peut aussi lever le problème (https://support.microsoft.com/help/5016061, lue le 22/12/2026).
        if (servicing.IsPaused)
        {
            return finding with
            {
                Status = FindingStatus.Info,
                Severity = Severity.Info,
                Advice = T("Microsoft a mis ce déploiement en pause pour ce modèle de PC à cause d'un problème connu ; il reprendra seul. " +
                    "Le fabricant peut aussi proposer une mise à jour du BIOS qui corrige ce problème.") + " " + PageAdvice(target),
                SettingsPage = null,
            };
        }

        if (servicing.ConfidenceIs("Not Supported"))
        {
            return finding with
            {
                Advice = T("D'après Microsoft, Windows ne peut pas installer lui-même ces certificats sur ce modèle de PC, à cause d'une limite de son matériel ou de son micrologiciel. " +
                    "Demandez au fabricant s'il propose une solution. {0}", PageAdvice(target)) + " " + NothingElseToDo,
                SettingsPage = null,
            };
        }

        if (waitsForBitLocker)
        {
            return finding with { Advice = BitLockerWaitAdvice, Callout = BitLockerWaitCallout, SettingsPage = null };
        }

        return servicing.ConfidenceIs("Under Observation")
            ? finding with
            {
                Advice = T("Microsoft n'a pas encore assez de données sur ce modèle de PC pour y installer ces certificats automatiquement. " +
                    "Installez les mises à jour de Windows Update, puis relancez l'audit plus tard."),
            }
            : finding;
    }

    private static Finding DetectFirmwareError(ServicingState servicing, bool? secureBootEnabled, BiosTarget target)
    {
        const string id = "M08.ca2023-error";
        var title = T("Erreurs du firmware pendant la mise à jour des certificats");
        var explanation = T("Windows note ici le code d'erreur renvoyé par le firmware quand il refuse d'enregistrer les certificats 2023.");
        if (servicing.Denied)
        {
            return Finding.AdminRequired(id, title, CertificatesCategory);
        }

        if (servicing.Error is null or 0)
        {
            return new Finding
            {
                Id = id,
                Title = title,
                Category = CertificatesCategory,
                Status = FindingStatus.Ok,
                Severity = Severity.Medium,
                Current = T("aucune"),
                Expected = T("aucune"),
                Explanation = explanation,
            };
        }

        var severity = secureBootEnabled == true && !(servicing.IsPaused && servicing.ErrorEvent == SecureBootKnownIssue) ? Severity.Medium : Severity.Info;
        return new Finding
        {
            Id = id,
            Title = title,
            Category = CertificatesCategory,
            Status = FindingStatusExtensions.ForDeviation(severity),
            Severity = severity,
            Current = $"code 0x{servicing.Error.Value:X8}",
            Expected = T("aucune"),
            Explanation = explanation,
            Advice = servicing.StoppedByBitLocker
                ? BitLockerWaitAdvice
                : T("Consultez le journal Système (source TPM-WMI, événements 1795, 1796 et 1802), puis installez le dernier BIOS du fabricant. ") + PageAdvice(target),
            Callout = servicing.StoppedByBitLocker ? BitLockerWaitCallout : null,
        };
    }

    private static (Finding Finding, bool WaitsForBitLocker) DetectServicingEvents(AuditContext context, bool? secureBootEnabled, bool paused, BiosTarget target)
    {
        const string id = "M08.secure-boot-events";
        var title = T("Journal Système : mise à jour Secure Boot");
        var explanation = T("Windows journalise l'installation des certificats dans le firmware : 1808 quand elle réussit ; 1801 quand les certificats " +
            "attendent d'être appliqués (ce n'est pas une erreur) ; 1795 ou 1796 quand l'écriture échoue ; 1802 quand elle est bloquée par un problème " +
            "connu du firmware ; 1803 quand la clé KEK de l'appareil manque.") +
            " " + T("Il note aussi 1800 quand il attend un redémarrage, et 1032 quand il attend parce que BitLocker demanderait sa clé de récupération.");
        var expected = T("événement 1808, sans échec plus récent (1795, 1796, 1802 ou 1803)");
        IReadOnlyList<EventRecordInfo> events;
        try
        {
            events = context.EventLogs.Query("System", TpmWmiProvider, [SecureBootPending, .. SecureBootFailures, SecureBootUpdated, SecureBootBitLocker, SecureBootRestart], context.Now.AddDays(-EventWindowDays).LocalDateTime);
        }
        catch (MausAccessDeniedException)
        {
            return (Finding.AdminRequired(id, title, CertificatesCategory), false);
        }
        catch (Exception ex) when (ex is DataSourceUnavailableException or EventLogException)
        {
            return (Finding.Unknown(id, title, T("Journal Système illisible."), CertificatesCategory), false);
        }

        var lastSuccess = events.Where(e => e.Id == SecureBootUpdated).OrderByDescending(e => e.TimeCreated).FirstOrDefault();
        bool SinceSuccess(EventRecordInfo e) => lastSuccess is null || e.TimeCreated > lastSuccess.TimeCreated;

        // 1032 ou 1800 : Windows attend un geste de la personne. Un redémarrage lève l'attente de 1800 (KB5016061) : passé ce redémarrage, il ne compte plus.
        var lastRestartNote = events.Where(e => e.Id == SecureBootRestart && SinceSuccess(e)).OrderByDescending(e => e.TimeCreated).FirstOrDefault();
        var boot = lastRestartNote is null ? null : LastRestart.BootTime(context.Cim);
        var waits = events
            .Where(e => SinceSuccess(e) && (e.Id == SecureBootBitLocker || (e.Id == SecureBootRestart && (boot is null || e.TimeCreated > boot))))
            .OrderByDescending(e => e.TimeCreated)
            .ToList();

        // Un échec (1795, 1796, 1802, 1803) plus récent que la dernière réussite : le firmware est en cause, le conseil du BIOS vaut. Une
        // attente plus récente que lui passe devant, sauf un 1800 dont MAUS ne sait pas s'il tient encore (date de démarrage non lue).
        var lastFailure = events.Where(e => SecureBootFailures.Contains(e.Id) && SinceSuccess(e)).OrderByDescending(e => e.TimeCreated).FirstOrDefault();
        if (lastFailure is not null && !waits.Any(w => w.TimeCreated > lastFailure.TimeCreated && (w.Id == SecureBootBitLocker || boot is not null)))
        {
            // Pendant une pause décidée par Microsoft, 1802 en donne la raison (KB5016061) : une information. Tout autre échec reste à signaler.
            var severity = secureBootEnabled == true && !(paused && lastFailure.Id == SecureBootKnownIssue) ? Severity.Medium : Severity.Info;
            var (what, advice) = lastFailure.Id switch
            {
                SecureBootKnownIssue => (T("mise à jour bloquée par un problème connu du firmware"),
                    T("Windows indique que la mise à jour est bloquée par un problème connu du firmware : vérifiez auprès du fabricant de l'appareil s'il existe une mise à jour du BIOS qui le corrige. ")),
                1803 => (T("clé KEK de l'appareil introuvable"),
                    T("Windows ne trouve pas de clé KEK signée pour cet appareil : vérifiez auprès du fabricant de l'appareil que cette clé est bien fournie. ")),
                1796 => (T("échec de l'écriture d'une variable Secure Boot"),
                    T("Installez le dernier BIOS du fabricant, puis laissez Windows Update terminer le déploiement. ")),
                _ => (T("erreur renvoyée par le firmware"),
                    T("Installez le dernier BIOS du fabricant, puis laissez Windows Update terminer le déploiement. ")),
            };
            return (new Finding
            {
                Id = id,
                Title = title,
                Category = CertificatesCategory,
                Status = FindingStatusExtensions.ForDeviation(severity),
                Severity = severity,
                Current = T("événement {0} ({1}) le {2}", lastFailure.Id, what, FormatDate(lastFailure.TimeCreated)),
                Expected = expected,
                Explanation = explanation,
                Advice = advice + PageAdvice(target) + (lastFailure.Id == 1803 ? " " + NothingElseToDo : string.Empty),
            }, false);
        }

        // L'attente la plus récente dit ce qui manque aujourd'hui.
        if (waits is [var lastWait, ..])
        {
            var bitLocker = lastWait.Id == SecureBootBitLocker;
            var date = FormatDate(lastWait.TimeCreated);
            return (new Finding
            {
                Id = id,
                Title = title,
                Category = CertificatesCategory,
                Status = FindingStatus.Info,
                Current = bitLocker
                    ? T("événement 1032 (mise à jour non appliquée : BitLocker demanderait sa clé) le {0}", date)
                    : T("événement 1800 (redémarrage nécessaire) le {0}", date),
                Expected = expected,
                Explanation = explanation,
                Advice = bitLocker
                    ? BitLockerWaitAdvice
                    : boot is null
                    ? T("Windows attendait un redémarrage pour continuer la mise à jour de Secure Boot. Si vous n'avez pas redémarré depuis le {0}, redémarrez (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »), puis relancez l'audit.", date)
                    : T("Windows attend un redémarrage pour continuer la mise à jour de Secure Boot. Redémarrez (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »), puis relancez l'audit."),
                Callout = bitLocker ? BitLockerWaitCallout : null,
            }, bitLocker);
        }

        // 1801 seul : les certificats attendent d'être appliqués. Ce n'est pas une erreur du firmware : pas de conseil de BIOS.
        var lastPending = events.Where(e => e.Id == SecureBootPending && SinceSuccess(e)).OrderByDescending(e => e.TimeCreated).FirstOrDefault();
        if (lastPending is not null)
        {
            return (new Finding
            {
                Id = id,
                Title = title,
                Category = CertificatesCategory,
                Status = FindingStatus.Info,
                Current = T("événement 1801 (certificats en attente d'être appliqués) le {0}", FormatDate(lastPending.TimeCreated)),
                Expected = expected,
                Explanation = explanation,
                Advice = T("Ce n'est pas une erreur : Windows signale que les nouveaux certificats attendent d'être appliqués au firmware. " +
                    "Installez les mises à jour de Windows Update, redémarrez (et non « Arrêter »), puis relancez l'audit."),
                SettingsPage = WindowsUpdatePage,
            }, false);
        }

        if (lastSuccess is not null)
        {
            return (new Finding
            {
                Id = id,
                Title = title,
                Category = CertificatesCategory,
                Status = FindingStatus.Ok,
                Severity = Severity.Medium,
                Current = T("événement 1808 (mise à jour appliquée) le {0}", FormatDate(lastSuccess.TimeCreated)),
                Expected = expected,
                Explanation = explanation,
            }, false);
        }

        // 1800 seul, et le PC a redémarré depuis : rien d'autre à dire que la suite normale.
        if (lastRestartNote is not null)
        {
            return (new Finding
            {
                Id = id,
                Title = title,
                Category = CertificatesCategory,
                Status = FindingStatus.Info,
                Current = T("événement 1800 (redémarrage nécessaire) le {0}", FormatDate(lastRestartNote.TimeCreated)),
                Expected = expected,
                Explanation = explanation,
                Advice = T("Ce PC a redémarré depuis cet événement : Windows peut continuer la mise à jour de Secure Boot. Installez les mises à jour de Windows Update, puis relancez l'audit plus tard."),
                SettingsPage = WindowsUpdatePage,
            }, false);
        }

        // Rien trouvé ne vaut que pour les jours gardés par le journal, souvent plus court que cette période.
        return (M02Repair.SystemLogCoverage.Read(context.EventLogs, context.Now.LocalDateTime).Qualify(new Finding
        {
            Id = id,
            Title = title,
            Category = CertificatesCategory,
            Status = FindingStatus.Info,
            Current = T("aucun événement de mise à jour Secure Boot depuis {0} jours", EventWindowDays),
            Expected = T("événement 1808"),
            Explanation = explanation,
        }, EventWindowDays), false);
    }

    /// <summary>
    /// Si Windows démarre déjà avec le gestionnaire signé 2023, un retour aux clés Secure Boot par défaut du firmware
    /// sans « Windows UEFI CA 2023 » empêcherait le démarrage (constat publié par ASUS).
    /// </summary>
    private Finding? DetectDefaultKeys(AuditContext context, ServicingState servicing, BiosTarget target)
    {
        if (servicing.Capable != 2)
        {
            return null;
        }

        const string id = "M08.dbdefault";
        var title = T("Clés Secure Boot par défaut du firmware");
        var explanation = T("Windows démarre avec le gestionnaire de démarrage signé 2023. Si les clés Secure Boot par défaut du firmware ignorent " +
            "« Windows UEFI CA 2023 », les restaurer dans le BIOS (ou laisser une mise à jour du BIOS le faire) empêcherait le PC de démarrer.");
        if (!context.IsElevated)
        {
            return Finding.AdminRequired(id, title, CertificatesCategory);
        }

        byte[]? dbDefault;
        try
        {
            dbDefault = _firmware.Read(FirmwareVariables.DbDefault, FirmwareVariables.GlobalVariableGuid);
        }
        catch (MausAccessDeniedException)
        {
            return Finding.AdminRequired(id, title, CertificatesCategory);
        }
        catch (DataSourceUnavailableException)
        {
            return Finding.Unknown(id, title, T("Variables du firmware illisibles."), CertificatesCategory);
        }

        if (dbDefault is null)
        {
            return Finding.Unknown(id, title, T("Le firmware ne publie pas ses clés par défaut (variable dbDefault absente)."), CertificatesCategory);
        }

        var contains2023 = Encoding.ASCII.GetString(dbDefault).Contains("Windows UEFI CA 2023", StringComparison.Ordinal);
        return new Finding
        {
            Id = id,
            Title = title,
            Category = CertificatesCategory,
            Status = contains2023 ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(Severity.Medium),
            Severity = Severity.Medium,
            Current = contains2023 ? T("contiennent « Windows UEFI CA 2023 »") : T("sans « Windows UEFI CA 2023 »"),
            Expected = T("contiennent « Windows UEFI CA 2023 »"),
            Explanation = explanation,
            Advice = contains2023
                ? null
                : T("Ne restaurez pas les clés Secure Boot par défaut (« Restore Factory Keys », « Reset to default ») tant que le fabricant " +
                  "n'a pas publié de BIOS intégrant le certificat 2023. {0}", PageAdvice(target)),
        };
    }

    private static Finding DetectBootManager(ServicingState servicing)
    {
        const string id = "M08.boot-manager-2023";
        var title = T("Certificat du gestionnaire de démarrage");
        if (servicing.Denied)
        {
            return Finding.AdminRequired(id, title, CertificatesCategory);
        }

        var current = servicing.Capable switch
        {
            2 => T("certificat 2023 en base DB, démarrage par le gestionnaire signé 2023"),
            1 => T("certificat 2023 en base DB, gestionnaire signé 2011 encore utilisé"),
            0 => T("certificat 2023 absent de la base DB"),
            null => T("non renseigné"),
            var other => T("valeur {0}", other),
        };
        return new Finding
        {
            Id = id,
            Title = title,
            Category = CertificatesCategory,
            Status = servicing.Capable == 2 ? FindingStatus.Ok : FindingStatus.Info,
            Current = current,
            Expected = T("certificat 2023 en base DB, démarrage par le gestionnaire signé 2023"),
            Explanation = T("Indication donnée par Windows « à titre indicatif » (WindowsUEFICA2023Capable) : " +
                "elle montre si le PC démarre déjà avec le gestionnaire de démarrage signé par le certificat Windows UEFI CA 2023."),
        };
    }

    private static Finding DetectBitLocker(BitLockerState state)
    {
        var title = T("BitLocker sur le disque système");
        var explanation = T("BitLocker chiffre les données du disque. Une mise à jour du BIOS change les mesures de démarrage : si BitLocker est actif et non suspendu, " +
            "Windows peut demander la clé de récupération au démarrage suivant.");
        if (state.Denied)
        {
            return Finding.AdminRequired(BitLockerId, title, PreparationCategory);
        }

        if (state.NoAnswer)
        {
            return new Finding
            {
                Id = BitLockerId,
                Title = title,
                Category = PreparationCategory,
                Status = FindingStatus.Unknown,
                Current = T("non lu : Windows ne répond pas"),
                Explanation = explanation,
            };
        }

        if (!state.VolumeFound)
        {
            return new Finding
            {
                Id = BitLockerId,
                Title = title,
                Category = PreparationCategory,
                Status = FindingStatus.Info,
                Current = state.Unavailable ? T("non disponible sur ce PC") : T("aucun volume chiffrable trouvé"),
                Explanation = explanation,
            };
        }

        return new Finding
        {
            Id = BitLockerId,
            Title = title,
            Category = PreparationCategory,
            Status = FindingStatus.Info,
            Current = state.Current,
            Explanation = explanation,
            Advice = state.KeyAdvice,
            ScreenOnlyNote = state.KeyIdentifierNote,
            SideNote = state.ChoiceNote,
        };
    }

    private static Finding DetectBoard(CimQuery board, CimRow? boardRow, BiosTarget target)
    {
        const string id = "M08.board";
        var title = target.IsBrandedPc ? T("PC et page officielle du fabricant") : T("Carte mère et page officielle du fabricant");
        if (boardRow is null && target.Model is null)
        {
            return board.Denied
                ? Finding.AdminRequired(id, title, UpdateCategory)
                : Finding.Unknown(id, title, T("Modèle de la carte mère illisible (Win32_BaseBoard)."), UpdateCategory);
        }

        var revision = boardRow?.GetString("Version")?.Trim();
        var current = target.DisplayName;
        if (target.IsBrandedPc && boardRow?.GetString("Product")?.Trim() is { Length: > 0 } product && !BiosVendorDirectory.IsPlaceholder(product))
        {
            current += T(" (carte mère {0})", product);
        }

        if (!BiosVendorDirectory.IsPlaceholder(revision))
        {
            current += T(", révision {0}", revision);
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = UpdateCategory,
            Status = FindingStatus.Info,
            Current = current,
            Explanation = T("MAUS identifie le modèle pour indiquer la bonne page du fabricant, sans jamais transmettre le numéro de série."),
            Advice = PageAdvice(target),
        };
    }

    private static Finding DescribeUpdateMethod(AuditContext context, BiosTarget target)
    {
        var checks = T("Après la mise à jour, revérifiez XMP/EXPO (Module 10), Resizable BAR (Module 9), la virtualisation (Module 16), VBS (Module 13) " +
            "et Secure Boot (Module 1).");
        if (context.Hardware.Cpu.Vendor == HardwareVendor.Amd)
        {
            checks += T(" Processeur AMD : au redémarrage, le PC peut afficher « fTPM NV corrupted ». Répondre Y réinitialise le fTPM : " +
                "la clé BitLocker sera demandée et le code PIN de connexion Windows devra être recréé.");
        }

        return new Finding
        {
            Id = "M08.update-method",
            Title = T("Mettre à jour le BIOS : méthode conseillée"),
            Category = PreparationCategory,
            Status = FindingStatus.Info,
            Current = target.Tool,
            Explanation = target.IsBrandedPc
                ? T("Sur un PC de marque, l'application officielle du fabricant propose le BIOS adapté au modèle. MAUS ne télécharge ni n'installe aucun BIOS.")
                : T("Sur un PC monté, le BIOS se met à jour depuis son propre outil, avec le fichier téléchargé sur la page de la carte mère. " +
                  "MAUS ne télécharge ni n'installe aucun BIOS."),
            Advice = $"{UpdateWarning} {checks}",
        };
    }

    private static Finding NotApplicable(string id, string title, string current, string explanation) => new()
    {
        Id = id,
        Title = title,
        Category = CertificatesCategory,
        Status = FindingStatus.Info,
        Current = current,
        Expected = T("à jour (Updated)"),
        Explanation = explanation + T(" Secure Boot étant désactivé ou non pris en charge, ce point reste informatif."),
    };

    private static string PageAdvice(BiosTarget target) => target.Url is { } url
        ? T("Page officielle : {0}.", url)
        : T("Cherchez « {0} BIOS » sur le site officiel du fabricant.", target.DisplayName);

    /// <summary>Date courte dans la langue de MAUS (07/06/2024 en français, 6/7/2024 en anglais), jamais un format figé.</summary>
    private static string FormatDate(DateTime date) => date.ToString("d", Culture);

    internal static string FormatAge(int months)
    {
        if (months < 1)
        {
            return T("moins d'un mois");
        }

        // « mois » ne change pas au pluriel en français, mais « month », « mes », « Monat », « mês » oui : un texte à part pour 1.
        if (months == 1)
        {
            return T("1 mois");
        }

        if (months < 12)
        {
            return T("{0} mois", months);
        }

        var years = months / 12;
        var rest = months % 12;
        var yearsText = years == 1 ? T("1 an") : T("{0} ans", years);
        return rest switch
        {
            0 => yearsText,
            1 => T("{0} et 1 mois", yearsText),
            _ => T("{0} et {1} mois", yearsText, rest),
        };
    }

    private static ServicingState ReadServicing(IRegistryReader registry)
    {
        try
        {
            return new ServicingState(
                registry.GetString(RegistryHive.LocalMachine, ServicingKey, "UEFICA2023Status")?.Trim(),
                registry.GetDword(RegistryHive.LocalMachine, ServicingKey, "WindowsUEFICA2023Capable"),
                registry.GetDword(RegistryHive.LocalMachine, ServicingKey, "UEFICA2023Error"),
                registry.GetDword(RegistryHive.LocalMachine, ServicingKey, "UEFICA2023ErrorEvent"),
                registry.GetString(RegistryHive.LocalMachine, ServicingKey, "ConfidenceLevel")?.Trim(),
                Denied: false);
        }
        catch (MausAccessDeniedException)
        {
            return new ServicingState(null, null, null, null, null, Denied: true);
        }
    }

    private static CimQuery QueryAll(ICimReader cim, string wql, string scope)
    {
        try
        {
            return new CimQuery(cim.Query(wql, scope), Denied: false, Unavailable: false);
        }
        catch (MausAccessDeniedException)
        {
            return new CimQuery([], Denied: true, Unavailable: false);
        }
        catch (DataSourceUnavailableException)
        {
            return new CimQuery([], Denied: false, Unavailable: true);
        }
    }

    private sealed record CimQuery(IReadOnlyList<CimRow> Rows, bool Denied, bool Unavailable);

    /// <param name="ErrorEvent">Événement qui explique <paramref name="Error"/> (valeur UEFICA2023ErrorEvent, KB5068202, lue le 22/12/2026).</param>
    /// <param name="Confidence">
    /// Avis de Microsoft sur ce modèle de PC (valeur ConfidenceLevel, même page), jamais affiché. Ses textes et leur sens : champ
    /// BucketConfidenceLevel de KB5016061. Seule valeur vue sur un vrai PC : « High Confidence ». Un texte inconnu de MAUS ne change rien.
    /// </param>
    private sealed record ServicingState(string? Status, int? Capable, int? Error, int? ErrorEvent, string? Confidence, bool Denied)
    {
        public bool StoppedByBitLocker => Error is not (null or 0) && ErrorEvent == SecureBootBitLocker;

        /// <summary>Microsoft a mis le déploiement en pause pour ce modèle de PC, et les certificats ne sont pas encore en place.</summary>
        public bool IsPaused => ConfidenceIs("Temporarily Paused") && !string.Equals(Status, "Updated", StringComparison.OrdinalIgnoreCase);

        /// <summary>Compare le début seulement : le tiret qui précède la suite (« Known Limitation », « More Data Needed ») n'est pas toujours le même.</summary>
        public bool ConfidenceIs(string start) => Confidence?.StartsWith(start, StringComparison.OrdinalIgnoreCase) == true;
    }
}
