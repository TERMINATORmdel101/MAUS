using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M12Startup;

/// <summary>État lu dans une valeur binaire <c>StartupApproved</c>.</summary>
internal sealed record ApprovalState(bool Enabled, DateTime? DisabledOnUtc);

/// <summary>Tâche planifiée tierce lancée à l'ouverture de session : chemin dans la bibliothèque et commande.</summary>
internal sealed record LogonTaskInfo(string Name, string? Command, string TaskPath = @"\", string TaskName = "")
{
    /// <summary>La tâche ne fait rien d'autre que lancer <see cref="Command"/>.</summary>
    public bool SingleAction { get; init; }
}

/// <summary>Tâche planifiée tierce activée, quel que soit son déclencheur, et chaque programme qu'elle lance avec ses arguments.</summary>
internal sealed record TaskActionsInfo(string Name, IReadOnlyList<(string Executable, string Arguments)> Actions);

/// <summary>Ce qu'un raccourci .lnk lance : chemin local (<c>null</c> s'il n'y en a pas : application du Store, réseau) et arguments.</summary>
internal sealed record ShortcutInfo(string? Target, string Arguments);

/// <summary>Analyses sans accès au système utilisées par le module 12.</summary>
internal static partial class StartupParsers
{
    private static readonly string[] ScriptHosts = ["wscript.exe", "cscript.exe", "mshta.exe"];
    private static readonly string[] ScriptExtensions = [".vbs", ".vbe", ".js", ".jse", ".ps1", ".hta", ".wsf"];
    private static readonly string[] PowerShellHosts = ["powershell.exe", "pwsh.exe"];

    /// <summary>Une ligne de commande de Windows compte au plus 32 767 caractères, mais une entrée de démarrage reste bien plus courte.</summary>
    private const int MaxCommandLength = 4096;
    private const int MaxCommandCuts = 32;

    /// <summary>
    /// Valeur <c>StartupApproved</c> : premier octet 02 ou 06 = activé, autre valeur = désactivé ;
    /// octets 4 à 11 = date de désactivation (FILETIME). Valeur absente = activé.
    /// </summary>
    public static ApprovalState ParseApproval(byte[]? value)
    {
        if (value is not { Length: > 0 })
        {
            return new ApprovalState(true, null);
        }

        var enabled = value[0] is 0x02 or 0x06;
        DateTime? disabledOn = null;
        if (!enabled && value.Length >= 12)
        {
            var fileTime = BinaryPrimitives.ReadInt64LittleEndian(value.AsSpan(4, 8));
            if (fileTime > 0 && fileTime < DateTime.MaxValue.ToFileTimeUtc())
            {
                disabledOn = DateTime.FromFileTimeUtc(fileTime);
            }
        }

        return new ApprovalState(enabled, disabledOn);
    }

    /// <summary>
    /// Sépare une ligne de commande en exécutable et arguments, avec ou sans guillemets :
    /// <c>"C:\A B\app.exe" -x</c>, <c>C:\A B\app.exe -x</c> ou <c>rundll32.exe x.dll,Entry</c>. Un nom nu sans extension
    /// (<c>outil C:\A\b.exe</c>) s'arrête au premier espace, comme dans le Module 1 : ce qui suit, ce sont ses arguments.
    /// </summary>
    public static (string Executable, string Arguments) SplitCommand(string? command)
    {
        var text = command?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return (string.Empty, string.Empty);
        }

        if (text[0] == '"')
        {
            var end = text.IndexOf('"', 1);
            return end < 0
                ? (text.Trim('"'), string.Empty)
                : (text[1..end], text[(end + 1)..].Trim());
        }

        var space = text.IndexOf(' ', StringComparison.Ordinal);
        var bareName = StartsWithBareName(text, space);

        // Texte que tout programme peut écrire dans le registre : la regex ne reçoit qu'une longueur raisonnable.
        var match = !bareName && text.Length <= MaxCommandLength ? UnquotedExecutable().Match(text) : Match.Empty;
        if (match.Success)
        {
            return (match.Groups["exe"].Value, match.Groups["args"].Value.TrimStart(',', ' ').Trim());
        }

        return space < 0 ? (text, string.Empty) : (text[..space], text[(space + 1)..].Trim());
    }

    private static bool StartsWithBareName(string text, int space) =>
        space > 0 && text.IndexOfAny(['\\', '/', ':'], 0, space) < 0 && Path.GetExtension(text[..space]).Length == 0;

    /// <summary>
    /// Même découpage, mais une commande locale sans guillemets est d'abord essayée comme le fait Windows : coupe à chaque espace, en
    /// partant de la plus courte, avec « .exe » ajouté à un nom sans extension (Microsoft Learn, CreateProcess, lpApplicationName) ;
    /// le premier fichier existant l'emporte. Rien n'existe, ou chemin réseau jamais sondé : découpage ordinaire.
    /// Entre guillemets, un nom sans extension reçoit aussi « .exe » s'il existe : Windows lance <c>outil.exe</c> pour <c>"C:\Outil\outil" /tray</c>.
    /// </summary>
    public static (string Executable, string Arguments) SplitCommand(string? command, Func<string, bool> fileExists)
    {
        var text = command?.Trim() ?? string.Empty;
        if (text.Length is > 0 and <= MaxCommandLength && text[0] == '"')
        {
            var (quoted, rest) = SplitCommand(text);
            var withExe = quoted + ".exe";
            return Path.GetExtension(quoted).Length == 0 && !quoted.EndsWith('.') && Path.IsPathFullyQualified(quoted) && !FinalPath.IsRemote(quoted) && fileExists(withExe)
                ? (withExe, rest)
                : (quoted, rest);
        }

        if (text.Length is > 0 and <= MaxCommandLength && text[0] != '"' && Path.IsPathFullyQualified(text) && !FinalPath.IsRemote(text))
        {
            var cuts = 0;
            for (var end = text.IndexOf(' ', StringComparison.Ordinal); cuts < MaxCommandCuts; end = text.IndexOf(' ', end + 1), cuts++)
            {
                var stop = end < 0 ? text.Length : end;
                var candidate = text[..stop];
                candidate = Path.GetExtension(candidate).Length == 0 ? candidate + ".exe" : candidate;
                if (fileExists(candidate))
                {
                    return (candidate, text[stop..].TrimStart(',', ' ').Trim());
                }

                if (end < 0)
                {
                    break;
                }
            }
        }

        return SplitCommand(command);
    }

    /// <summary>
    /// Vrai si la commande, sans guillemets et avec des espaces, a été coupée sans extension de programme reconnue : l'exécutable retenu peut
    /// n'être que le début du chemin (« C:\Program »). Vrai aussi si l'exécutable retenu contient un commutateur (« C:\Outil\lance --ouvre
    /// outil.exe ») : l'extension reconnue peut être celle d'un argument. À n'utiliser que si cet exécutable est absent.
    /// </summary>
    public static bool IsAmbiguous(string? command, string executable)
    {
        var text = command?.Trim() ?? string.Empty;
        return text.Length > 0 && text[0] != '"' && text.Contains(' ', StringComparison.Ordinal)
            && (text.Length > MaxCommandLength || !UnquotedExecutable().IsMatch(executable) || SwitchInPath().IsMatch(executable));
    }

    /// <summary>
    /// Noms de tous les programmes qu'une commande peut désigner, sans lire le disque : avec et sans « .exe » ajouté. Sans guillemets, une
    /// coupe à chaque espace, comme le fait Windows (<see cref="SplitCommand(string?, Func{string, bool})"/>), jusqu'à la première
    /// extension de programme : ce qui suit, ce sont des arguments.
    /// </summary>
    public static IReadOnlyList<string> PossibleProgramNames(string? command)
    {
        var text = command?.Trim() ?? string.Empty;
        var names = new List<string>();
        if (text.Length == 0)
        {
            return names;
        }

        text = text.Length <= MaxCommandLength ? text : text[..MaxCommandLength];
        if (text[0] == '"' || StartsWithBareName(text, text.IndexOf(' ', StringComparison.Ordinal)))
        {
            Add(SplitCommand(text).Executable);
            return names;
        }

        var end = UnquotedExecutable().Match(text) is { Success: true } known ? known.Groups["exe"].Length : text.Length;
        for (var space = text.IndexOf(' ', 0, end); space >= 0; space = text.IndexOf(' ', space + 1, end - space - 1))
        {
            Add(text[..space]);
        }

        Add(text[..end]);
        return names;

        void Add(string path)
        {
            names.Add(FileNameOf(path));
            names.Add(FileNameOf(path) + ".exe");
        }
    }

    /// <summary>Nom de fichier d'un chemin, sans lever d'exception sur les caractères invalides.</summary>
    public static string FileNameOf(string path)
    {
        var index = path.LastIndexOfAny(['\\', '/']);
        return index < 0 ? path : path[(index + 1)..];
    }

    /// <summary>Nom qui ressemble à un tirage aléatoire (GUID, suite hexadécimale, lettres et chiffres mêlés, sans voyelles).</summary>
    public static bool LooksRandom(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        if (GuidLike().IsMatch(stem))
        {
            return true;
        }

        if (stem.Length < 8 || !stem.All(char.IsAsciiLetterOrDigit))
        {
            return false;
        }

        if (stem.Length >= 12 && stem.All(char.IsAsciiHexDigit) && stem.Any(char.IsAsciiDigit))
        {
            return true;
        }

        var letters = stem.Count(char.IsAsciiLetter);
        var digits = stem.Length - letters;
        var vowels = stem.Count(c => "aeiouyAEIOUY".Contains(c, StringComparison.Ordinal));
        var switches = 0;
        for (var i = 1; i < stem.Length; i++)
        {
            if (char.IsAsciiDigit(stem[i]) != char.IsAsciiDigit(stem[i - 1]))
            {
                switches++;
            }
        }

        return (digits >= 3 && switches >= 4) || (letters >= 7 && vowels * 10 < letters);
    }

    /// <summary>
    /// Raison pour laquelle une entrée de démarrage paraît suspecte, ou <c>null</c> : dossier temporaire,
    /// script lancé par l'hôte de scripts, PowerShell caché ou encodé, nom aléatoire sans éditeur sous AppData.
    /// </summary>
    public static string? SuspicionReason(string executable, string arguments, string? company)
    {
        var path = executable.Replace('/', '\\');
        var fileName = FileNameOf(path);
        var all = $"{path} {arguments}";

        // Un nom nu se lance sans son extension : Windows ajoute « .exe » (Microsoft Learn, CreateProcess, lpApplicationName).
        if (fileName == path && Path.GetExtension(fileName).Length == 0)
        {
            fileName += ".exe";
        }

        if (TempFolder().IsMatch(all))
        {
            return T("le programme est lancé depuis un dossier temporaire, emplacement habituel des logiciels malveillants");
        }

        if (ScriptHosts.Contains(fileName, StringComparer.OrdinalIgnoreCase))
        {
            return T("un script est lancé en arrière-plan par l'hôte de scripts de Windows");
        }

        if (PowerShellHosts.Contains(fileName, StringComparer.OrdinalIgnoreCase) && HiddenPowerShell().IsMatch(arguments))
        {
            return T("une commande PowerShell est lancée cachée ou encodée");
        }

        if (ScriptExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
        {
            return T("un script (.vbs, .js, .ps1…) est lancé directement");
        }

        if (string.IsNullOrWhiteSpace(company)
            && path.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase)
            && LooksRandom(fileName))
        {
            return T("un programme au nom aléatoire, sans éditeur, est lancé depuis le dossier AppData");
        }

        return null;
    }

    /// <summary>
    /// Même contrôle pour l'action d'une tâche planifiée. Une tâche de nettoyage ou un journal cite souvent un dossier temporaire dans
    /// ses arguments : là, seul un programme ou un script rangé dans ce dossier compte, espaces compris si son chemin est entre guillemets.
    /// </summary>
    public static string? TaskSuspicionReason(string executable, string arguments, string? company) =>
        SuspicionReason(executable, TempProgram().IsMatch(arguments) || QuotedTempProgram().IsMatch(arguments) ? arguments : TempFolder().Replace(arguments, "_"), company);

    /// <summary>
    /// Raccourci .lnk (format MS-SHLLINK) : en-tête, liste d'identifiants, LinkInfo, puis chaînes StringData. Renvoie <c>null</c>
    /// si l'en-tête n'est pas celui d'un raccourci ; une partie absente ou tronquée laisse la cible nulle ou les arguments vides.
    /// </summary>
    public static ShortcutInfo? ParseShortcut(ReadOnlySpan<byte> data)
    {
        const int headerSize = 0x4C;
        const uint hasLinkTargetIdList = 0x1;
        const uint hasLinkInfo = 0x2;

        if (data.Length < headerSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != headerSize)
        {
            return null;
        }

        var flags = BinaryPrimitives.ReadUInt32LittleEndian(data[0x14..]);
        var offset = headerSize;
        if ((flags & hasLinkTargetIdList) != 0)
        {
            if (data.Length < offset + 2)
            {
                return new ShortcutInfo(null, string.Empty);
            }

            offset += 2 + BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
        }

        string? target = null;
        if ((flags & hasLinkInfo) != 0)
        {
            if (data.Length < offset + 4)
            {
                return new ShortcutInfo(null, string.Empty);
            }

            var size = BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
            if (size < 0x1C || size > data.Length - offset)
            {
                return new ShortcutInfo(null, string.Empty);
            }

            target = ParseLinkInfo(data.Slice(offset, (int)size));
            offset += (int)size;
        }

        return new ShortcutInfo(target, ParseShortcutArguments(data, offset, flags));
    }

    /// <summary>
    /// Chaînes StringData, dans l'ordre du format : nom, chemin relatif, dossier de travail, arguments, chacune précédée de son
    /// nombre de caractères sur 2 octets (IsUnicode : 2 octets par caractère, sinon page ANSI du système).
    /// </summary>
    private static string ParseShortcutArguments(ReadOnlySpan<byte> data, int offset, uint flags)
    {
        const uint hasArguments = 0x20;
        const uint isUnicode = 0x80;
        var charSize = (flags & isUnicode) != 0 ? 2 : 1;
        foreach (var field in new uint[] { 0x4, 0x8, 0x10, hasArguments })
        {
            if ((flags & field) == 0)
            {
                continue;
            }

            if (offset < 0 || offset > data.Length - 2)
            {
                return string.Empty;
            }

            var bytes = BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]) * charSize;
            offset += 2;
            if (bytes > data.Length - offset)
            {
                return string.Empty;
            }

            if (field == hasArguments)
            {
                var text = data.Slice(offset, bytes);
                return (charSize == 2 ? Encoding.Unicode.GetString(text) : OemEncoding.Ansi.GetString(text)).Trim();
            }

            offset += bytes;
        }

        return string.Empty;
    }

    /// <summary><c>LocalBasePath</c> de la structure LinkInfo, suivi de <c>CommonPathSuffix</c> ; <c>null</c> sans chemin local.</summary>
    private static string? ParseLinkInfo(ReadOnlySpan<byte> linkInfo)
    {
        const uint volumeIdAndLocalBasePath = 0x1;
        var linkInfoHeaderSize = BinaryPrimitives.ReadUInt32LittleEndian(linkInfo[4..]);
        var linkInfoFlags = BinaryPrimitives.ReadUInt32LittleEndian(linkInfo[8..]);
        if ((linkInfoFlags & volumeIdAndLocalBasePath) == 0)
        {
            return null;
        }

        var localBasePathOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(linkInfo[16..]);
        var commonPathSuffixOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(linkInfo[24..]);
        string? basePath = null;
        string? suffix = null;
        if (linkInfoHeaderSize >= 0x24 && linkInfo.Length >= 0x24)
        {
            var unicodeBase = (int)BinaryPrimitives.ReadUInt32LittleEndian(linkInfo[28..]);
            var unicodeSuffix = (int)BinaryPrimitives.ReadUInt32LittleEndian(linkInfo[32..]);
            basePath = unicodeBase > 0 ? ReadUnicodeString(linkInfo, unicodeBase) : null;
            suffix = unicodeSuffix > 0 ? ReadUnicodeString(linkInfo, unicodeSuffix) : null;
        }

        basePath ??= ReadAnsiString(linkInfo, localBasePathOffset);
        suffix ??= ReadAnsiString(linkInfo, commonPathSuffixOffset);
        if (string.IsNullOrEmpty(basePath))
        {
            return null;
        }

        return string.IsNullOrEmpty(suffix) ? basePath : Path.Combine(basePath, suffix);
    }

    /// <summary>
    /// Instance <c>MSFT_ScheduledTask</c> : renvoie la tâche si elle est hors dossier <c>\Microsoft\</c>, activée (interrupteur
    /// <c>Settings.Enabled</c>, pas l'état d'exécution : <see cref="Fixes.WindowsScheduledTaskAccessor.IsEnabled(CimRow)"/>)
    /// et porte un déclencheur d'ouverture de session actif, sinon <c>null</c>. Les propriétés système (classe) n'étant pas lues,
    /// un déclencheur d'ouverture de session (<c>MSFT_TaskLogonTrigger</c>) se reconnaît à sa propriété <c>UserId</c>,
    /// sans la propriété <c>StateChange</c> propre au déclencheur de changement de session.
    /// </summary>
    public static LogonTaskInfo? ParseLogonTask(CimRow task)
    {
        var path = task.GetString("TaskPath") ?? @"\";
        if (!IsEnabledThirdPartyTask(task, path))
        {
            return null;
        }

        var atLogon = task.GetRows("Triggers").Any(t =>
            t.Names.Contains("UserId", StringComparer.OrdinalIgnoreCase)
            && !t.Names.Contains("StateChange", StringComparer.OrdinalIgnoreCase)
            && t.GetBool("Enabled") != false);
        if (!atLogon)
        {
            return null;
        }

        var exec = task.GetRows("Actions").FirstOrDefault(a => !string.IsNullOrWhiteSpace(a.GetString("Execute")));
        var command = exec?.GetString("Execute")?.Trim();
        var arguments = exec?.GetString("Arguments")?.Trim();
        if (!string.IsNullOrEmpty(command) && !string.IsNullOrEmpty(arguments))
        {
            command = $"{command} {arguments}";
        }

        var taskName = task.GetString("TaskName") ?? string.Empty;
        var name = $"{path}{taskName}".TrimStart('\\');
        return new LogonTaskInfo(name, string.IsNullOrEmpty(command) ? null : command, path, taskName) { SingleAction = task.GetRows("Actions").Count == 1 };
    }

    /// <summary>Instance <c>MSFT_ScheduledTask</c> : programmes lancés par une tâche activée hors dossier <c>\Microsoft\</c>, sinon <c>null</c>.</summary>
    public static TaskActionsInfo? ParseTaskActions(CimRow task)
    {
        var path = task.GetString("TaskPath") ?? @"\";
        return IsEnabledThirdPartyTask(task, path)
            ? new TaskActionsInfo(
                $"{path}{task.GetString("TaskName")}".TrimStart('\\'),
                [.. task.GetRows("Actions")
                    .Select(a => (Executable: a.GetString("Execute")?.Trim().Trim('"') ?? string.Empty, Arguments: a.GetString("Arguments")?.Trim() ?? string.Empty))
                    .Where(a => a.Executable.Length > 0)])
            : null;
    }

    private static bool IsEnabledThirdPartyTask(CimRow task, string path) =>
        !path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) && Fixes.WindowsScheduledTaskAccessor.IsEnabled(task);

    /// <summary>
    /// « CN=Intel Corporation, O=…, C=US » devient « Intel Corporation ». Un éditeur réduit à un identifiant (GUID)
    /// n'apprend rien à l'utilisateur : <c>null</c>.
    /// </summary>
    public static string? PublisherName(string? publisher)
    {
        if (string.IsNullOrWhiteSpace(publisher))
        {
            return null;
        }

        var name = publisher.Trim();
        foreach (var part in publisher.Split(','))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
            {
                name = trimmed[3..].Trim('"', ' ');
                break;
            }
        }

        return name.Length == 0 || GuidLike().IsMatch(name) ? null : name;
    }

    /// <summary>Durée en millisecondes lue dans un champ d'événement, affichée en secondes.</summary>
    public static double? ParseMilliseconds(IReadOnlyDictionary<string, string> data, string name) =>
        data.TryGetValue(name, out var text) && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) && ms >= 0
            ? ms / 1000d
            : null;

    /// <summary>Identifiant lisible pour un constat : minuscules, chiffres et tirets.</summary>
    public static string Slug(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(c);
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        var slug = builder.ToString().Trim('-');
        if (slug.Length > 48)
        {
            slug = slug[..48].TrimEnd('-');
        }

        return slug.Length == 0 ? "x" : slug;
    }

    /// <summary>
    /// Identifiant de la correction d'une tâche planifiée. Il ne dépend que d'elle, jamais des autres tâches ni de l'ordre dans lequel
    /// Windows les donne : il ne peut pas passer à une autre. Un nom hors de tout dossier et écrit en entier suffit ; sinon (dossier,
    /// espace, accent, nom long), une empreinte du dossier et du nom le complète.
    /// </summary>
    public static string LogonTaskId(LogonTaskInfo task)
    {
        ArgumentNullException.ThrowIfNull(task);
        var slug = Slug(task.Name);
        var id = "M12.logon-task-" + slug;
        if (task.TaskPath == @"\" && string.Equals(slug, task.TaskName, StringComparison.OrdinalIgnoreCase))
        {
            return id;
        }

        // Windows ne distingue pas les majuscules dans le nom d'une tâche.
        var name = Fixes.WindowsScheduledTaskAccessor.FullName(task.TaskPath, task.TaskName).ToUpperInvariant();
        return id + "-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..12];
    }

    private static string? ReadUnicodeString(ReadOnlySpan<byte> data, int offset)
    {
        if (offset <= 0 || offset >= data.Length)
        {
            return null;
        }

        var span = data[offset..];
        var length = 0;
        while (length + 1 < span.Length && (span[length] != 0 || span[length + 1] != 0))
        {
            length += 2;
        }

        return Encoding.Unicode.GetString(span[..length]);
    }

    private static string? ReadAnsiString(ReadOnlySpan<byte> data, int offset)
    {
        if (offset <= 0 || offset >= data.Length)
        {
            return null;
        }

        var span = data[offset..];
        var end = span.IndexOf((byte)0);
        return OemEncoding.Ansi.GetString(end < 0 ? span : span[..end]);
    }

    [GeneratedRegex(@"^(?<exe>.+?\.(?:exe|com|bat|cmd|vbs|vbe|js|jse|wsf|ps1|hta|scr|lnk))(?=[\s,]|$)(?<args>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex UnquotedExecutable();

    [GeneratedRegex(@"\s(?:--?|/)\w")]
    private static partial Regex SwitchInPath();

    [GeneratedRegex(@"^\{?[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\}?$", RegexOptions.IgnoreCase)]
    private static partial Regex GuidLike();

    [GeneratedRegex(@"\\(?:Temp|Tmp)\\", RegexOptions.IgnoreCase)]
    private static partial Regex TempFolder();

    [GeneratedRegex(@"\\(?:Temp|Tmp)\\[^\s""|<>*?]{1,260}\.(?:exe|com|bat|cmd|scr|dll|vbs|vbe|js|jse|ps1|hta|wsf)(?=$|[\s"",'])", RegexOptions.IgnoreCase)]
    private static partial Regex TempProgram();

    [GeneratedRegex(@"([""'])(?:[a-z]:)?\\(?:(?:(?!\1)[^""|<>*?:])*\\)?(?:Temp|Tmp)\\(?:(?!\1)[^""|<>*?:]){1,260}\.(?:exe|com|bat|cmd|scr|dll|vbs|vbe|js|jse|ps1|hta|wsf)(?=\1)", RegexOptions.IgnoreCase)]
    private static partial Regex QuotedTempProgram();

    [GeneratedRegex(@"(?:^|\s)[-/](?:w(?:i|in[a-z]*)?\s+(?:h|1)|e(?:c|n|nc|nco|ncod|ncode|ncoded[a-z]*)?\s)", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenPowerShell();
}
