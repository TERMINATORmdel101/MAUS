using System.Globalization;
using System.Text.RegularExpressions;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M02Repair;

/// <summary>Lecture des données brutes des journaux et des fichiers de vidage, sans accès au système.</summary>
internal static partial class HealthParsers
{
    /// <summary>
    /// Codes d'arrêt fréquents : nom officiel (référence des codes d'arrêt de Microsoft) et piste à suivre pour un non-spécialiste.
    /// Propriété calculée : les pistes sont traduites dans la langue du moment.
    /// </summary>
    /// <remarks>
    /// Le nom de ces codes figure dans le texte « Constaté » des écrans bleus : un code ajouté va dans <see cref="OtherBugchecks"/>,
    /// pour que les constats marqués « voulu » restent reconnus.
    /// </remarks>
    private static Dictionary<long, (string Name, string Hint)> KnownBugchecks => new()
    {
        [0x0A] = ("IRQL_NOT_LESS_OR_EQUAL", T("souvent un pilote ou la mémoire vive")),
        [0x1A] = ("MEMORY_MANAGEMENT", T("souvent la mémoire vive : profil XMP/EXPO ou barrette défaillante (Module 10)")),
        [0x3B] = ("SYSTEM_SERVICE_EXCEPTION", T("souvent un pilote")),
        [0x50] = ("PAGE_FAULT_IN_NONPAGED_AREA", T("souvent la mémoire vive (Module 10) ou un pilote")),
        [0x7E] = ("SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", T("souvent un pilote")),
        [0x9F] = ("DRIVER_POWER_STATE_FAILURE", T("un pilote qui gère mal la mise en veille")),
        [0xD1] = ("DRIVER_IRQL_NOT_LESS_OR_EQUAL", T("un pilote défaillant")),
        [0xEF] = ("CRITICAL_PROCESS_DIED", T("fichiers système ou disque abîmés : la réparation DISM puis SFC est indiquée")),
        [0x101] = ("CLOCK_WATCHDOG_TIMEOUT", T("processeur bloqué, souvent un overclocking ou un undervolting instable (Module 15)")),
        [0x116] = ("VIDEO_TDR_FAILURE", T("pilote ou carte graphique (Module 9)")),
        [0x117] = ("VIDEO_TDR_TIMEOUT_DETECTED", T("pilote ou carte graphique (Module 9)")),
        [0x124] = ("WHEA_UNCORRECTABLE_ERROR", T("erreur matérielle : overclocking, tension ou température (Module 15)")),
        [0x133] = ("DPC_WATCHDOG_VIOLATION", T("souvent le pilote ou le micrologiciel du disque SSD")),
        [0x139] = ("KERNEL_SECURITY_CHECK_FAILURE", T("souvent un pilote ou la mémoire vive")),
    };

    /// <summary>
    /// Autres codes, nommés dans la piste et l'explication seulement. Chaque piste résume la page de Microsoft consacrée à ce code
    /// (https://learn.microsoft.com/windows-hardware/drivers/debugger/bug-check-code-reference2), relue le 22/12/2026 ;
    /// le 23/12/2026 pour 0x19, 0x7B, 0x9C, 0x10E et 0x1C8. 0xF4 et 0x113 restent dehors : lues ce jour-là, leurs pages ne donnent ni cause ni
    /// conseil à suivre.
    /// </summary>
    private static Dictionary<long, (string Name, string Hint)> OtherBugchecks => new()
    {
        [0x19] = ("BAD_POOL_HEADER", T("souvent un pilote ou la mémoire vive")),
        [0x1E] = ("KMODE_EXCEPTION_NOT_HANDLED", T("un pilote, ou un problème de matériel, de mémoire vive ou de BIOS")),
        [0x24] = ("NTFS_FILE_SYSTEM", T("un disque ou un système de fichiers abîmé : sauvegardez d'abord vos fichiers, puis vérifiez le disque (Module 11 ; pour un disque dur, « sain » ne suffit pas à écarter une panne)")),
        [0x77] = ("KERNEL_STACK_INPAGE_ERROR", T("un disque, son câble ou la mémoire vive : sauvegardez d'abord vos fichiers, puis vérifiez le disque (Module 11 ; pour un disque dur, « sain » ne suffit pas à écarter une panne) et la mémoire (Module 10)")),
        [0x7A] = ("KERNEL_DATA_INPAGE_ERROR", T("un disque, son câble ou la mémoire vive : sauvegardez d'abord vos fichiers, puis vérifiez le disque (Module 11 ; pour un disque dur, « sain » ne suffit pas à écarter une panne) et la mémoire (Module 10)")),
        [0x7B] = ("INACCESSIBLE_BOOT_DEVICE", T("un disque, son pilote ou un réglage du BIOS changé depuis peu (remettez alors l'ancien) : sauvegardez d'abord vos fichiers, puis vérifiez le disque (Module 11 ; pour un disque dur, « sain » ne suffit pas à écarter une panne)")),
        [0x7F] = ("UNEXPECTED_KERNEL_MODE_TRAP", T("du matériel défaillant, surtout la mémoire vive (Module 10), ou un overclocking (Module 15)")),
        [0x8E] = ("KERNEL_MODE_EXCEPTION_NOT_HANDLED", T("un pilote, ou un problème de matériel, de mémoire vive ou de BIOS")),

        // Sa page renvoie à 0x124, qui le remplace dans presque tous les cas : même piste.
        [0x9C] = ("MACHINE_CHECK_EXCEPTION", T("erreur matérielle : overclocking, tension ou température (Module 15)")),
        [0xC2] = ("BAD_POOL_CALLER", T("souvent un pilote ou la mémoire vive")),
        [0xC5] = ("DRIVER_CORRUPTED_EXPOOL", T("un pilote défaillant")),
        [0xEA] = ("THREAD_STUCK_IN_DEVICE_DRIVER", T("pilote ou carte graphique (Module 9)")),
        [0x10E] = ("VIDEO_MEMORY_MANAGEMENT_INTERNAL", T("pilote ou carte graphique (Module 9)")),
        [0x119] = ("VIDEO_SCHEDULER_INTERNAL_ERROR", T("pilote ou carte graphique (Module 9)")),
        [0x12B] = ("FAULTY_HARDWARE_CORRUPTED_PAGE", T("la mémoire vive, à tester en premier (Module 10) ; un pilote ou un autre matériel peut aussi être en cause")),
        [0x154] = ("UNEXPECTED_STORE_EXCEPTION", T("un pilote, la mémoire vive ou des fichiers de Windows abîmés")),
        [0x1C8] = ("MANUALLY_INITIATED_POWER_BUTTON_HOLD", T("le bouton d'alimentation a été gardé appuyé ; on le fait en général quand le PC est figé")),
    };

    /// <summary>
    /// Codes que Microsoft dit identiques au même code sans « 0x1000 » (même sens, mêmes paramètres), avec « _M » à la fin du nom :
    /// pages « Bug Check 0x1000007E », « 0x1000007F », « 0x1000008E » et « 0x100000EA », relues le 22/12/2026.
    /// </summary>
    private static readonly long[] TwinBugchecks = [0x1000007E, 0x1000007F, 0x1000008E, 0x100000EA];

    private static (string Name, string Hint)? FindBugcheck(long code)
    {
        if (TwinBugchecks.Contains(code))
        {
            return FindBugcheck(code & 0xFFFF) is { } twin ? (twin.Name + "_M", twin.Hint) : null;
        }

        return KnownBugchecks.TryGetValue(code, out var known) || OtherBugchecks.TryGetValue(code, out known) ? known : null;
    }

    /// <summary>
    /// Code d'arrêt d'un événement Kernel-Power 41 (<c>BugcheckCode</c>, en décimal) ou WER 1001
    /// (<c>param1</c>, en hexadécimal suivi des paramètres entre parenthèses).
    /// </summary>
    public static long? ParseBugcheckCode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var token = text.Trim().Split([' ', '('], 2, StringSplitOptions.RemoveEmptyEntries)[0];
        if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(token.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex) ? hex : null;
        }

        return long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    /// <summary>Vrai si la valeur (décimale ou hexadécimale) est présente et non nulle, par exemple <c>PowerButtonTimestamp</c>.</summary>
    public static bool IsNonZero(string? text) => ParseBugcheckCode(text) is { } value && value != 0;

    /// <summary>
    /// Code d'arrêt au format de l'écran bleu, par exemple « 0x0000003B (SYSTEM_SERVICE_EXCEPTION) ». Pour le texte « Constaté », qui
    /// ne doit pas changer d'une version de MAUS à l'autre. Ailleurs : <see cref="DescribeBugcheckInFull"/>.
    /// </summary>
    public static string DescribeBugcheck(long code)
    {
        var hex = "0x" + code.ToString("X8", CultureInfo.InvariantCulture);
        return KnownBugchecks.TryGetValue(code, out var known) ? $"{hex} ({known.Name})" : hex;
    }

    /// <summary>Comme <see cref="DescribeBugcheck"/>, avec le nom de tous les codes que MAUS connaît.</summary>
    public static string DescribeBugcheckInFull(long code)
    {
        var hex = "0x" + code.ToString("X8", CultureInfo.InvariantCulture);
        return BugcheckName(code) is { } name ? $"{hex} ({name})" : hex;
    }

    /// <summary>
    /// Les quatre paramètres d'un événement WER 1001 (<c>param1</c> : « 0x0000009f (0x0000000000000003, …) »), réduits
    /// (« 0x3, 0xffffe00012345678, … ») ; <c>null</c> s'ils sont absents.
    /// </summary>
    public static string? ParseBugcheckParameters(string? text)
    {
        var open = text?.IndexOf('(', StringComparison.Ordinal) ?? -1;
        var close = text?.LastIndexOf(')') ?? -1;
        if (text is null || open < 0 || close <= open)
        {
            return null;
        }

        var values = text[(open + 1)..close].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                && ulong.TryParse(p.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
                    ? "0x" + value.ToString("x", CultureInfo.InvariantCulture)
                    : p)
            .ToList();
        return values.Count == 0 ? null : string.Join(", ", values);
    }

    /// <summary>Piste de diagnostic pour un code d'arrêt connu, sinon <c>null</c>.</summary>
    public static string? BugcheckHint(long code) => FindBugcheck(code)?.Hint;

    /// <summary>Nom officiel d'un code d'arrêt connu, sinon <c>null</c>.</summary>
    public static string? BugcheckName(long code) => FindBugcheck(code)?.Name;

    /// <summary>Date d'un minidump d'après son nom Windows (« MMjjaa-nnnn-nn.dmp »), sinon <c>null</c>.</summary>
    public static DateOnly? ParseMinidumpDate(string path)
    {
        var match = MinidumpName().Match(Path.GetFileName(path));
        return match.Success && DateOnly.TryParseExact(match.Groups[1].Value, "MMddyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    /// <summary>Nombre réel quel que soit le type CIM (<c>real32</c>, <c>real64</c>, entier ou chaîne).</summary>
    public static double? ToDouble(object? value) => value switch
    {
        null => null,
        double d => d,
        float f => f,
        decimal m => (double)m,
        int or long or uint or ulong or short or ushort or byte => Convert.ToDouble(value, CultureInfo.InvariantCulture),
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    [GeneratedRegex(@"^(\d{6})-\d+-\d+\.dmp$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MinidumpName();
}
