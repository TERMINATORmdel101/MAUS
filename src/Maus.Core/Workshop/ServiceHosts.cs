using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Les services que porte un « svchost.exe », et le lancement de ce processus : son numéro a pu servir à un autre avant lui.</summary>
public sealed record HostedServices(DateTime HostStarted, IReadOnlyList<string> Names);

/// <summary>
/// Quels services de Windows font tourner chaque « svchost.exe ». Windows le dit sans droits administrateur : <c>Win32_Service.ProcessId</c>
/// et <c>Win32_Process.CreationDate</c> (Microsoft Learn). Lecture seule. Au moindre doute sur le processus, rien n'est dit.
/// </summary>
public static class ServiceHosts
{
    internal const string ServicesQuery = "SELECT ProcessId, Name, DisplayName FROM Win32_Service WHERE ProcessId > 0";
    internal const string HostsQuery = "SELECT ProcessId, CreationDate FROM Win32_Process WHERE Name = 'svchost.exe'";

    /// <summary>Noms écrits au plus ; un de plus est écrit aussi, plutôt que « … et 1 autres ». Choix de MAUS, pour tenir en une ligne courte.</summary>
    private const int MostNames = 3;

    /// <summary>Deux lectures de la même heure de lancement ne s'arrondissent pas pareil (CIM : la microseconde).</summary>
    private static readonly TimeSpan SameStart = TimeSpan.FromMilliseconds(10);

    /// <summary>Vrai hôte de services : ce nom, sauf si son fichier n'est pas à la place d'un composant de Windows.</summary>
    public static bool IsHost(ProcessSample process, SystemFolders folders)
    {
        ArgumentNullException.ThrowIfNull(process);
        return (string.Equals(process.Name, "svchost.exe", StringComparison.OrdinalIgnoreCase) || string.Equals(process.Name, "svchost", StringComparison.OrdinalIgnoreCase))
            && !ProcessRules.IsMisplacedWindowsName(process, folders, ProcessCatalog.Default);
    }

    /// <summary>
    /// Les services de chaque « svchost.exe », par numéro de processus. Les processus sont lus après les services : celui qui est encore là,
    /// et lancé avant la lecture des services, portait bien ce numéro à ce moment-là. Les autres sont laissés de côté.
    /// </summary>
    public static IReadOnlyDictionary<int, HostedServices> Read(ICimReader cim, Func<DateTimeOffset>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(cim);

        var asked = (clock ?? (() => DateTimeOffset.UtcNow))().UtcDateTime;
        var names = cim.Query(ServicesQuery)
            .Select(row => (Pid: row.GetInt64("ProcessId"), Name: row.GetString("DisplayName") is { Length: > 0 } shown ? shown : row.GetString("Name")))
            .Where(s => s is { Pid: > 0, Name.Length: > 0 })
            .ToLookup(s => (int)s.Pid!.Value, s => s.Name!);
        var hosts = new Dictionary<int, HostedServices>();
        foreach (var row in cim.Query(HostsQuery))
        {
            if (row.GetInt64("ProcessId") is { } pid && row.GetDateTime("CreationDate")?.ToUniversalTime() is { } started && started < asked && names.Contains((int)pid))
            {
                hosts[(int)pid] = new(started, [.. names[(int)pid].Order(StringComparer.CurrentCultureIgnoreCase)]);
            }
        }

        return hosts;
    }

    /// <summary>
    /// Une ligne par hôte de services de cette liste, sous son numéro et son heure de lancement. Un processus dont ce n'est pas l'heure de
    /// lancement, ou lancé après la liste, n'y est pas : c'est un autre, qui a repris le numéro.
    /// </summary>
    /// <param name="processes">Liste lue avant <paramref name="hosts"/>.</param>
    /// <param name="listedAt">Début de la lecture de cette liste.</param>
    public static IReadOnlyDictionary<(int Pid, DateTime? Start), string> Lines(IReadOnlyList<ProcessSample> processes, DateTimeOffset listedAt, IReadOnlyDictionary<int, HostedServices> hosts, SystemFolders folders)
    {
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(hosts);

        var lines = new Dictionary<(int Pid, DateTime? Start), string>();
        foreach (var process in processes)
        {
            // Sans droits administrateur, Windows ne donne pas l'heure de lancement de chaque processus de la liste : le numéro était déjà
            // à cet hôte s'il a été lancé avant elle.
            if (hosts.TryGetValue(process.Pid, out var host) && IsHost(process, folders) && host.HostStarted < listedAt.UtcDateTime
                && (process.StartTime is not { } start || (start.ToUniversalTime() - host.HostStarted).Duration() < SameStart))
            {
                lines[(process.Pid, process.StartTime)] = Line(host.Names);
            }
        }

        return lines;
    }

    private static string Line(IReadOnlyList<string> names) => names.Count == 1
        ? T("Service : {0}", names[0])
        : T("Services : {0}", names.Count <= MostNames + 1
            ? string.Join(", ", names)
            : string.Join(", ", names.Take(MostNames)) + " " + T("… et {0} autres", names.Count - MostNames));
}
