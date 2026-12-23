using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

/// <summary>Les services que porte un « svchost.exe » : nommés quand le processus est bien le même, passés sous silence sinon.</summary>
public class ServiceHostsTests
{
    private static readonly SystemFolders Folders = new(@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\ProgramData");
    private static readonly DateTime Started = new(2026, 9, 25, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTimeOffset Listed = new(2026, 9, 25, 9, 0, 0, TimeSpan.Zero);

    private static ProcessSample Host(string? path = @"C:\Windows\System32\svchost.exe", DateTime? start = null, string name = "svchost.exe") =>
        new(100, name, path, 80, 0, 0, 0, null, 0, start);

    private static string? Line(ProcessSample process, params string[] names) =>
        ServiceHosts.Lines([process], Listed, new Dictionary<int, HostedServices> { [100] = new(Started, names) }, Folders).GetValueOrDefault((process.Pid, process.StartTime));

    private static Dictionary<string, object?> Service(int pid, string? shown, string name = "essai") => new() { ["ProcessId"] = (uint)pid, ["DisplayName"] = shown, ["Name"] = name };

    private static Dictionary<string, object?> Process(int pid, DateTime? start) => new() { ["ProcessId"] = (uint)pid, ["CreationDate"] = start };

    [Fact]
    public void The_line_is_short_and_agrees_with_the_number_of_services()
    {
        Assert.Equal("Service : A", Line(Host(start: Started), "A"));
        Assert.Equal("Services : A, B, C, D", Line(Host(start: Started), "A", "B", "C", "D"));
        Assert.Equal("Services : A, B, C … et 2 autres", Line(Host(start: Started), "A", "B", "C", "D", "E"));
    }

    [Fact]
    public void Only_the_host_that_windows_described_gets_the_names()
    {
        // Heure de lancement non lue, faute de droits : le processus était déjà là avant la liste.
        Assert.NotNull(Line(Host(path: null), "A"));
        Assert.NotNull(Line(Host(start: Started.AddTicks(7)), "A"));

        // Même numéro, autre lancement ; hôte lancé après la liste ; faux « svchost.exe » ; autre programme.
        Assert.Null(Line(Host(start: Started.AddMinutes(5)), "A"));
        Assert.Empty(ServiceHosts.Lines([Host(path: null)], new DateTimeOffset(Started.AddMinutes(-1)), new Dictionary<int, HostedServices> { [100] = new(Started, ["A"]) }, Folders));
        Assert.Null(Line(Host(@"C:\Users\x\AppData\Local\svchost.exe", Started), "A"));
        Assert.Null(Line(Host(@"C:\Program Files\Essai\service.exe", Started, "service.exe"), "A"));
    }

    [Fact]
    public void Windows_is_asked_twice_and_a_process_newer_than_the_question_is_left_out()
    {
        var cim = new FakeCim()
            .Answer(ServiceHosts.ServicesQuery, Service(100, "Windows Update"), Service(100, null, "bits"), Service(200, "Autre"), Service(300, "Sans processus"))
            .Answer(ServiceHosts.HostsQuery, Process(100, Started), Process(200, Listed.UtcDateTime.AddSeconds(1)), Process(400, Started), Process(500, null));

        var hosts = ServiceHosts.Read(cim, () => Listed);

        var only = Assert.Single(hosts);
        Assert.Equal(100, only.Key);
        Assert.Equal(["bits", "Windows Update"], only.Value.Names);
        Assert.Equal(Started, only.Value.HostStarted);
        Assert.Equal([ServiceHosts.ServicesQuery, ServiceHosts.HostsQuery], cim.Received);
    }

    /// <summary>Le diagnostic de lenteur nomme les services de l'hôte qu'il désigne ; non lus, sa phrase ne change pas.</summary>
    [Fact]
    public void The_slowness_answer_names_the_services_of_the_busiest_host()
    {
        SensorSnapshot[] samples = [new() { At = Listed, CpuPercent = 90, DiskActivePercent = 10 }];
        var host = Host(start: Started);
        string Explain(IReadOnlyDictionary<(int Pid, DateTime? Start), string>? services) =>
            Assert.Single(SlownessDiagnosis.Analyze(samples, [host], ProcessCatalog.Default, folders: Folders, services: services)).Explanation;

        Assert.EndsWith("Il est normal d'en voir des dizaines.", Explain(null), StringComparison.Ordinal);
        Assert.EndsWith("Il est normal d'en voir des dizaines. Service : Windows Update.", Explain(new Dictionary<(int Pid, DateTime? Start), string> { [(100, Started)] = "Service : Windows Update" }), StringComparison.Ordinal);

        // Rien de surchargé, mais un cœur occupé toute la minute par cet hôte : ses services sont nommés aussi.
        var steady = host with { CpuPercent = 6.25 };
        IReadOnlyList<ProcessSample>[] minute = [.. Enumerable.Repeat<IReadOnlyList<ProcessSample>>([steady], 30)];
        var cause = Assert.Single(SlownessDiagnosis.Analyze([new() { At = Listed, CpuPercent = 5, DiskActivePercent = 5 }], [steady], ProcessCatalog.Default, folders: Folders,
            processReadings: minute, logicalProcessors: 16, services: new Dictionary<(int Pid, DateTime? Start), string> { [(100, Started)] = "Service : Windows Update" }));
        Assert.Contains("svchost.exe", cause.Title, StringComparison.Ordinal);
        Assert.Contains("des dizaines. Service : Windows Update. Dans au moins trois relevés sur quatre", cause.Explanation, StringComparison.Ordinal);
    }
}
