using System.Text.RegularExpressions;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Relevé brut d'un processus : compteurs cumulés, convertis en taux par <see cref="ProcessMonitor"/>.</summary>
public sealed record RawProcess(
    int Pid,
    string Name,
    string? Path,
    TimeSpan? CpuTime,
    long WorkingSetBytes,
    long PrivateBytes,
    ulong? IoBytes,
    int SessionId,
    DateTime? StartTime);

/// <summary>Un processus à un instant donné, tel que l'affiche l'atelier.</summary>
public sealed record ProcessSample(
    int Pid,
    string Name,
    string? Path,
    double CpuPercent,
    long WorkingSetBytes,
    long PrivateBytes,
    double IoBytesPerSecond,
    double? GpuPercent,
    int SessionId,
    DateTime? StartTime);

public interface IProcessSource
{
    IReadOnlyList<RawProcess> Read();

    /// <summary>Utilisation du GPU par processus (compteurs « GPU Engine »), en %.</summary>
    IReadOnlyDictionary<int, double> GpuPercentByPid();
}

/// <summary>Calcule l'utilisation processeur et disque de chaque processus entre deux relevés.</summary>
public sealed class ProcessMonitor(IProcessSource source, int logicalProcessors, Func<DateTimeOffset>? clock = null)
{
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);
    private Dictionary<(int Pid, DateTime? Start), RawProcess> _previous = [];
    private DateTimeOffset? _previousAt;

    public IReadOnlyList<ProcessSample> Sample()
    {
        var now = _clock();
        var current = source.Read();
        var gpu = source.GpuPercentByPid();
        var elapsed = _previousAt is { } before ? (now - before).TotalSeconds : 0;

        var samples = current.Select(process =>
        {
            double cpu = 0;
            double disk = 0;
            if (elapsed > 0 && _previous.TryGetValue((process.Pid, process.StartTime), out var old))
            {
                if (process.CpuTime is { } cpuNow && old.CpuTime is { } cpuBefore)
                {
                    cpu = Math.Clamp((cpuNow - cpuBefore).TotalSeconds / (elapsed * Math.Max(1, logicalProcessors)) * 100, 0, 100);
                }

                if (process.IoBytes is { } ioNow && old.IoBytes is { } ioBefore && ioNow >= ioBefore)
                {
                    disk = (ioNow - ioBefore) / elapsed;
                }
            }

            return new ProcessSample(process.Pid, process.Name, process.Path, cpu, process.WorkingSetBytes, process.PrivateBytes, disk,
                gpu.TryGetValue(process.Pid, out var g) ? Math.Min(100, g) : null, process.SessionId, process.StartTime);
        }).ToList();

        _previous = current.GroupBy(p => (p.Pid, p.StartTime)).ToDictionary(g => g.Key, g => g.First());
        _previousAt = now;
        return samples;
    }
}

/// <summary>Degré de confiance d'un processus d'après son emplacement (la signature numérique se vérifie à la demande).</summary>
public enum ProcessTrust
{
    Windows,
    Installed,
    UserFolder,
    Unusual,

    /// <summary>Emplacement lu, mais ni celui de Windows, ni un dossier d'installation habituel, ni un dossier à surveiller.</summary>
    Elsewhere,

    /// <summary>Emplacement non lu.</summary>
    Unknown,
}

/// <summary>Emplacements de référence (injectés pour les tests).</summary>
public sealed record SystemFolders(string Windows, string ProgramFiles, string ProgramFilesX86, string ProgramData)
{
    public static SystemFolders Current { get; } = new(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Maus.Core.Platform.SystemPaths.ProgramData);
}

public static partial class ProcessRules
{
    /// <summary>Processus vitaux : les arrêter provoque un écran bleu ou coupe la session. MAUS refuse toujours.</summary>
    private static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "System Idle Process", "Registry", "Memory Compression", "Secure System",
        "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe", "lsaiso.exe",
        "svchost.exe", "fontdrvhost.exe", "dwm.exe", "MsMpEng.exe", "NisSrv.exe", "SecurityHealthService.exe",
    };

    /// <summary>
    /// Dossiers de Windows où un utilisateur sans droits administrateur peut écrire, donc déposer un programme. Liste publiée
    /// par Oddvar Moe (« UltimateAppLockerByPassList », dossier « Generic-AppLockerbypasses », github.com/api0cradle), relevée
    /// le 12/10/2026 ; vérifiée par AccessChk sur Windows 10 et 11 dans cette liste.
    /// </summary>
    private static readonly string[] UserWritableWindowsFolders =
    [
        "Tasks", "Temp", "tracing", @"Registration\CRMLog",
        @"System32\FxsTmp", @"System32\com\dmp", @"System32\Microsoft\Crypto\RSA\MachineKeys",
        @"System32\spool\PRINTERS", @"System32\spool\SERVERS", @"System32\spool\drivers\color", @"System32\Tasks",
        @"SysWOW64\FxsTmp", @"SysWOW64\com\dmp", @"SysWOW64\Tasks",
    ];

    public static bool IsCritical(string name) => Critical.Contains(name) || Critical.Contains(name + ".exe");

    /// <summary>Session Windows de MAUS : celle des programmes de la personne devant l'écran.</summary>
    public static int CurrentSessionId { get; } = ReadSessionId();

    private static int ReadSessionId()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        return self.SessionId;
    }

    /// <summary>
    /// Processus vital : un nom de la liste, à l'emplacement de Windows ou de Defender (ou illisible : un processus protégé ne
    /// dit pas son chemin). Un « svchost.exe » posé dans un dossier temporaire n'en est pas un : c'est même à lui qu'on veut
    /// pouvoir toucher.
    /// </summary>
    private static bool IsVital(ProcessSample process, SystemFolders folders) =>
        process.Pid is 0 or 4
        || (IsCritical(process.Name) && (process.Path is not { Length: > 0 } || TrustOf(process, folders) is ProcessTrust.Windows or ProcessTrust.Installed));

    public static ProcessTrust TrustOf(ProcessSample process, SystemFolders folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(process);

        if (process.Path is not { Length: > 0 } path)
        {
            return IsCritical(process.Name) ? ProcessTrust.Windows : ProcessTrust.Unknown;
        }

        // Sous-dossiers de Windows modifiables par un simple utilisateur (C:\Windows\Temp, Tasks, tracing…) : un programme
        // y est posé sans droits administrateur, ce n'est pas un composant de Windows.
        if (UserWritableWindowsFolders.Any(sub => Under(path, folders.Windows + @"\" + sub)))
        {
            return ProcessTrust.Unusual;
        }

        if (Under(path, folders.Windows))
        {
            return ProcessTrust.Windows;
        }

        if (Under(path, folders.ProgramFiles) || Under(path, folders.ProgramFilesX86) || Under(path, folders.ProgramData + @"\Microsoft\Windows Defender"))
        {
            return ProcessTrust.Installed;
        }

        if (UnusualFolder().IsMatch(path))
        {
            return ProcessTrust.Unusual;
        }

        return path.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase) ? ProcessTrust.UserFolder : ProcessTrust.Elsewhere;
    }

    /// <summary>Composants de Windows et de Defender rangés dans la famille « Sécurité » du catalogue, avec les anti-triche.</summary>
    private static readonly HashSet<string> WindowsSecurityNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "lsass.exe", "MsMpEng.exe", "NisSrv.exe", "SecurityHealthService.exe", "SecurityHealthSystray.exe", "smartscreen.exe", "MpDefenderCoreService.exe",
        "DefenderAiPlatformHost.exe", "DefenderSessionHelper.exe",
    };

    /// <summary>
    /// Le programme porte le nom d'un composant de Windows ou de Defender, mais son fichier est rangé ailleurs. Il faut un chemin
    /// complet : un processus protégé ou sans fichier (System, Registry) ne dit pas le sien, et rien n'est alors affirmé.
    /// </summary>
    public static bool IsMisplacedWindowsName(ProcessSample process, SystemFolders folders, ProcessCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(catalog);

        return process.Path is { Length: > 0 } path && Path.IsPathFullyQualified(path)
            && catalog.Find(process.Name) is { } known
            && (known.Category == "Windows" || known.Names.Any(WindowsSecurityNames.Contains))
            && TrustOf(process, folders) is not (ProcessTrust.Windows or ProcessTrust.Installed);
    }

    public static string Describe(ProcessTrust trust) => trust switch
    {
        ProcessTrust.Windows => T("Composant de Windows"),
        ProcessTrust.Installed => T("Programme installé"),
        ProcessTrust.UserFolder => T("Programme installé pour votre compte"),
        ProcessTrust.Unusual => T("Emplacement inhabituel : à vérifier"),
        ProcessTrust.Elsewhere => T("Autre emplacement"),
        _ => T("Emplacement non lu"),
    };

    /// <summary>
    /// Éditeur écrit dans le fichier du programme (CompanyName), à l'identique : n'importe quel fichier peut en porter un, ce n'est pas
    /// une signature. Un fichier introuvable, protégé ou sur le réseau est dit « non lu », jamais « sans éditeur ».
    /// </summary>
    public static string DeclaredPublisher(string? path, Maus.Core.Platform.IFileSystemReader files)
    {
        ArgumentNullException.ThrowIfNull(files);
        try
        {
            if (path is not { Length: > 0 } || !Path.IsPathFullyQualified(path) || Maus.Core.Platform.FinalPath.IsRemote(path) || files.IsFilePresent(path) != true)
            {
                return T("non lu");
            }

            if (files.GetVersionInfo(path).Company is { } company && !string.IsNullOrWhiteSpace(company))
            {
                return Fixes.SensitiveSettings.Shown(company.Trim());
            }

            // Windows rend un éditeur vide aussi quand le contenu est refusé : il faut l'avoir ouvert pour dire « non renseigné ».
            return files.CanReadContent(path) ? T("non renseigné") : T("non lu");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or Maus.Core.Platform.MausAccessDeniedException)
        {
            return T("non lu");
        }
    }

    /// <summary>Peut-on proposer d'arrêter ce processus ? Sinon, la raison, en clair.</summary>
    /// <param name="session">Session de MAUS : un service (session 0) ou le programme d'une autre session ne s'arrête pas ici.</param>
    /// <param name="folders">Dossiers de Windows ; par défaut ceux de ce PC.</param>
    public static (bool Allowed, string? Reason) CanTerminate(ProcessSample process, int ownPid, int? session = null, SystemFolders? folders = null)
    {
        ArgumentNullException.ThrowIfNull(process);

        if (process.Pid == ownPid)
        {
            return (false, T("C'est MAUS lui-même."));
        }

        if (IsVital(process, folders ?? SystemFolders.Current))
        {
            return (false, T("Processus vital de Windows : l'arrêter provoquerait un écran bleu ou fermerait votre session."));
        }

        if (session is { } own && process.SessionId != own)
        {
            return (false, T("Ce processus est un service de Windows ou appartient à une autre session : MAUS ne l'arrête pas."));
        }

        return (true, null);
    }

    private static bool Under(string path, string folder) =>
        folder.Length > 0 && path.StartsWith(folder.TrimEnd('\\') + @"\", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\\(Temp|Downloads|Téléchargements|Descargas)\\|\\AppData\\Local\\Temp\\|\\Users\\Public\\", RegexOptions.IgnoreCase)]
    private static partial Regex UnusualFolder();
}

/// <summary>Moteurs de recherche proposés ; le choix revient à l'utilisateur.</summary>
public enum SearchEngine
{
    DuckDuckGo,
    Qwant,
    Ecosia,
    Google,
    Bing,
}

/// <summary>Recherche web lancée uniquement par un clic de l'utilisateur : MAUS n'envoie rien de lui-même.</summary>
public static class WebSearch
{
    public static Uri Build(SearchEngine engine, string query)
    {
        var q = Uri.EscapeDataString(query);
        return new Uri(engine switch
        {
            SearchEngine.Qwant => $"https://www.qwant.com/?q={q}",
            SearchEngine.Ecosia => $"https://www.ecosia.org/search?q={q}",
            SearchEngine.Google => $"https://www.google.com/search?q={q}",
            SearchEngine.Bing => $"https://www.bing.com/search?q={q}",
            _ => $"https://duckduckgo.com/?q={q}",
        });
    }

    /// <summary>Requête pour un processus : son nom exact, entre guillemets, et le mot « processus » dans la langue active.</summary>
    public static string ForProcess(string name) => $"\"{name}\" {T("processus Windows")}";

    /// <summary>Requête pour un composant : sa référence exacte et « fiche technique ».</summary>
    public static string ForComponent(string reference) => $"\"{reference}\" {T("fiche technique")}";
}
