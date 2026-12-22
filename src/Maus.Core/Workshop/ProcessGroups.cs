namespace Maus.Core.Workshop;

/// <summary>Les processus d'un même programme et ce qu'ils prennent ensemble.</summary>
public sealed record ProcessGroup(string Name, IReadOnlyList<ProcessSample> Processes)
{
    public int Count => Processes.Count;

    /// <summary>Chaque part est arrondie à la mesure : leur somme ne dépasse pas le processeur entier.</summary>
    public double CpuPercent => Math.Min(100, Processes.Sum(p => p.CpuPercent));

    public long PrivateBytes => Processes.Sum(p => p.PrivateBytes);

    public double IoBytesPerSecond => Processes.Sum(p => p.IoBytesPerSecond);
}

/// <summary>Réunit les processus d'un même programme : un navigateur en ouvre des dizaines, et chacun semble petit.</summary>
public static class ProcessGroups
{
    /// <summary>
    /// Hôtes partagés : le même fichier sert à des travaux ou à des programmes sans rapport (services de Windows, WebView2 dans plusieurs
    /// applications, scripts). Leur somme désignerait un faux coupable : chacun de leurs processus reste seul. Liste écrite par MAUS.
    /// </summary>
    private static readonly HashSet<string> SharedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "svchost.exe", "dllhost.exe", "conhost.exe", "RuntimeBroker.exe", "rundll32.exe",
        "msedgewebview2.exe",
        "dotnet.exe", "java.exe", "javaw.exe", "python.exe", "pythonw.exe", "node.exe", "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe",
        "WmiPrvSE.exe",
    };

    /// <summary>Un groupe par chemin ; à défaut de chemin lu, par nom. Deux programmes du même nom à deux endroits restent deux programmes.</summary>
    public static IReadOnlyList<ProcessGroup> Of(IEnumerable<ProcessSample> processes)
    {
        ArgumentNullException.ThrowIfNull(processes);

        return [.. processes
            .GroupBy(p => IsSharedHost(p.Name)
                ? (Program: p.Name, p.Pid, p.StartTime)
                : (Program: (p.Path is { Length: > 0 } path ? path : p.Name).ToUpperInvariant(), Pid: -1, StartTime: null))
            .Select(g => new ProcessGroup(g.First().Name, [.. g]))];
    }

    internal static bool IsSharedHost(string name) => SharedHosts.Contains(name) || SharedHosts.Contains(name + ".exe");
}
