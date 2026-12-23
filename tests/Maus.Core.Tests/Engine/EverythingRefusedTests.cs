using Maus.Core.Engine;
using Maus.Core.Hardware;
using Maus.Core.Modules.M01Audit;
using Maus.Core.Modules.M03Updates;
using Maus.Core.Modules.M08Bios;
using Maus.Core.Modules.M09Gpu;
using Maus.Core.Modules.M11Health;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Modules.M14Display;
using Maus.Core.Modules.M18Network;
using Maus.Core.Platform;
using Maus.Core.Simple;
using Maus.Core.Tests.Modules.M05Power;
using Maus.Core.Tests.Modules.M08Bios;
using Maus.Core.Tests.Modules.M09Gpu;
using Maus.Core.Tests.Modules.M12Startup;
using Maus.Core.Tests.Simple;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Engine;

/// <summary>
/// La règle la plus importante de MAUS : une chose non lue n'est jamais annoncée bonne, ni mauvaise. Les vingt modules tournent sur un
/// PC où Windows refuse toutes les lectures ; aucun ne lit la vraie machine (lecteurs internes en panne eux aussi).
/// </summary>
public sealed class EverythingRefusedTests
{
    /// <summary>Les verdicts qui ne dépendent d'aucune lecture refusée, chacun avec sa raison.</summary>
    private static readonly Dictionary<string, string> Justified = new(StringComparer.Ordinal)
    {
        ["M02.wmi"] = "ce contrôle vérifie justement si WMI répond",
        ["M03.windows-support"] = "la fin des correctifs se lit dans la liste livrée, d'après la version de Windows donnée par l'essai",
    };

    /// <summary>Lecteurs internes des modules, tous en panne comme le seraient les vrais (méthodes décrites dans leurs interfaces).</summary>
    private sealed class Broken(Func<Exception> failure) : ISignatureVerifier, IWinHttpProxyReader, IWindowsUpdateAgent, IFirmwareVariableReader, INvmeHealthReader, IDisplayConfigReader, ICpuIdSource, INvmlSource, IWifiSource
    {
        public bool IsSupported => false;

        public SignatureStatus Verify(string path) => SignatureStatus.Unknown;

        WinHttpProxy IWinHttpProxyReader.Read() => new(WinHttpProxyKind.Unknown);

        public AutomaticUpdatesResults? GetAutomaticUpdatesResults() => null;

        public IReadOnlyList<UpdateHistoryEntry>? GetHistory(int maxEntries) => null;

        public Task<IReadOnlyList<PendingUpdate>> SearchAsync(string criteria, bool online, TimeSpan timeout, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("recherche abandonnée");

        public byte[]? Read(string name, string vendorGuid) => throw failure();

        public NvmeHealthLog? Read(int diskNumber) => null;

        public IReadOnlyList<DisplayPath>? ReadActivePaths() => null;

        public CpuIdRegisters Query(uint leaf, uint subleaf = 0) => default;

        IReadOnlyList<NvidiaGpuState>? INvmlSource.Read() => null;

        WifiReading IWifiSource.Read() => WifiReading.None;
    }

    private static IReadOnlyList<IAuditModule> Modules(Func<Exception> failure)
    {
        var broken = new Broken(failure);
        return new ModuleReaders
        {
            Signatures = broken,
            Proxy = broken,
            Startup = new FakeStartupEnvironment(),
            StartupMode = new FakeStartupMode(null),
            ImageHealth = null,
            Updates = broken,
            Lifecycle = null,
            Power = new FakePowerPlatform { Failure = new DllNotFoundException("powrprof.dll") },
            Firmware = broken,
            Scheduling = new GpuDriverModuleTests.FakeScheduling(null),
            Drivers = null,
            Memory = new GpuDriverModuleTests.FakeMemory(null),
            Nvme = broken,
            Displays = broken,
            CpuId = broken,
            Nvml = broken,
            Wifi = broken,
        }.CreateModules();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Nothing_is_called_good_or_bad_when_windows_refuses_every_read(bool accessDenied, bool elevated)
    {
        Exception Failure() => accessDenied ? new MausAccessDeniedException("refusé") : new DataSourceUnavailableException("sans réponse");
        var windows = new RefusingWindows(Failure);
        var context = new AuditContext
        {
            Registry = windows,
            Cim = windows,
            Commands = windows,
            SystemParameters = windows,
            EventLogs = windows,
            Packages = windows,
            Files = windows,
            Windows = new WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 1000),
            Hardware = HardwareProfileBuilder.Build(windows, windows),
            IsElevated = elevated,
            Now = new DateTimeOffset(2026, 9, 24, 12, 0, 0, TimeSpan.FromHours(2)),
        };
        var results = await new AuditEngine(Modules(Failure)).RunAsync(context, maxParallelism: 1);
        List<string> wrong =
        [
            .. results.Where(r => r.Error is not null).Select(r => $"{r.ModuleId} : le module entier s'arrête ({r.Error})"),
            .. results.SelectMany(r => r.Findings)
                .Where(f => f.Status is not (FindingStatus.Unknown or FindingStatus.Info) && !Justified.ContainsKey(f.Id))
                .Select(f => $"{f.Id} : {f.Status}, « {f.Current} »"),
        ];

        Assert.True(
            wrong.Count == 0,
            "Windows a refusé toutes les lectures, et pourtant MAUS annonce un verdict. Une lecture impossible donne « indéterminé » (Finding.Unknown ou Finding.AdminRequired) : corriger le "
            + "contrôle dans src/Maus.Core/Modules. Un verdict qui ne dépend d'aucune lecture refusée (matériel ou version de Windows donnés par l'essai) s'ajoute à Justified, dans ce fichier, "
            + "avec sa raison ; en cas de doute, demander à l'auteur.\n" + string.Join("\n", wrong));

        // L'accueil non plus : rien de vu n'est pas « tout va bien ».
        var home = SimpleVerdict.From(results, changes: null);
        Assert.True(home.NotCheckedCount > 0);

        // Sans réponse de WMI, le seul constat à réparer est justement celui-là (M02.wmi, voir Justified).
        Assert.Equal(accessDenied ? "Rien à réparer dans ce que MAUS a pu vérifier." : "1 point à voir par vous-même", home.Headline);
    }
}
