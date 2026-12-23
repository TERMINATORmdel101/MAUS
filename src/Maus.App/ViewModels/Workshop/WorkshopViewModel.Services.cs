using Maus.Core.Platform;
using Maus.Core.Reporting;
using Maus.Core.Workshop;

namespace Maus.App.ViewModels.Workshop;

/// <summary>
/// Atelier, onglet Processus : les services d'un « svchost.exe » choisi, et de celui que nomme le diagnostic de lenteur. Lus par la fenêtre,
/// sans droits et hors de son fil ; une lecture ratée ne montre rien.
/// </summary>
public sealed partial class WorkshopViewModel
{
    /// <summary>Un hôte de services peut en lancer ou en arrêter : relu au plus à ce rythme, choisi par MAUS.</summary>
    private static readonly TimeSpan ServicesPeriod = TimeSpan.FromSeconds(30);

    private IReadOnlyDictionary<(int Pid, DateTime? Start), string> _serviceLines = new Dictionary<(int Pid, DateTime? Start), string>();
    private long? _servicesAskedAt;

    /// <summary>Début de la lecture qui a donné la dernière liste des processus.</summary>
    private DateTimeOffset _processesListedAt;

    /// <summary>Services de chaque « svchost.exe » ; remplaçable pour les tests.</summary>
    internal Func<IReadOnlyDictionary<int, HostedServices>> ReadHostedServices { get; init; } = () => ServiceHosts.Read(new WmiCimReader());

    /// <summary>Une ligne courte ; vide si le processus choisi n'est pas un hôte de services, ou si ses services n'ont pas pu être lus.</summary>
    public string SelectedProcessServices =>
        SelectedProcess is { } chosen && _serviceLines.TryGetValue((chosen.Pid, chosen.Sample.StartTime), out var line) ? ShownText.WithSignsKept(line)! : string.Empty;

    /// <summary>Un « svchost.exe » est choisi : ses services sont lus, puis relus tant qu'il le reste.</summary>
    private async Task ReadServicesOfSelectedAsync()
    {
        if (SelectedProcess?.Sample is not { } chosen || !ServiceHosts.IsHost(chosen, SystemFolders.Current)
            || (_servicesAskedAt is { } last && Environment.TickCount64 - last < ServicesPeriod.TotalMilliseconds))
        {
            return;
        }

        _servicesAskedAt = Environment.TickCount64;
        _serviceLines = await ReadServiceLinesAsync(_lastProcesses, _processesListedAt);
        ForgetGoneServices();
        OnPropertyChanged(nameof(SelectedProcessServices));
    }

    /// <summary>Un processus parti perd sa ligne : un autre peut reprendre son numéro.</summary>
    private void ForgetGoneServices()
    {
        if (_serviceLines.Count > 0)
        {
            var folders = SystemFolders.Current;
            var alive = _lastProcesses.Where(p => ServiceHosts.IsHost(p, folders)).Select(p => (p.Pid, p.StartTime)).ToHashSet();
            _serviceLines = _serviceLines.Where(l => alive.Contains(l.Key)).ToDictionary();
        }
    }

    /// <summary>Vide si aucun hôte de services n'est dans la liste, ou si Windows n'a pas répondu.</summary>
    private async Task<IReadOnlyDictionary<(int Pid, DateTime? Start), string>> ReadServiceLinesAsync(IReadOnlyList<ProcessSample> processes, DateTimeOffset listedAt)
    {
        var folders = SystemFolders.Current;
        try
        {
            if (processes.Any(p => ServiceHosts.IsHost(p, folders)))
            {
                return await Task.Run(() => ServiceHosts.Lines(processes, listedAt, ReadHostedServices(), folders));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("services des hôtes non lus (" + ex.GetType().Name + ")");
        }

        return new Dictionary<(int Pid, DateTime? Start), string>();
    }

    /// <summary>Pour le diagnostic : sa fin n'attend pas un Windows lent.</summary>
    private async Task<IReadOnlyDictionary<(int Pid, DateTime? Start), string>?> ReadServiceLinesWithinAsync(IReadOnlyList<ProcessSample> processes, DateTimeOffset listedAt, TimeSpan limit)
    {
        try
        {
            return await ReadServiceLinesAsync(processes, listedAt).WaitAsync(limit);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }
}
