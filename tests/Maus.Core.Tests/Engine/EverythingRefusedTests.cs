using Maus.Core.Engine;
using Maus.Core.Hardware;
using Maus.Core.Modules.M01Audit;
using Maus.Core.Modules.M02Repair;
using Maus.Core.Modules.M03Updates;
using Maus.Core.Modules.M04Privacy;
using Maus.Core.Modules.M05Power;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Modules.M07GameBar;
using Maus.Core.Modules.M08Bios;
using Maus.Core.Modules.M09Gpu;
using Maus.Core.Modules.M10Memory;
using Maus.Core.Modules.M11Health;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Modules.M13Security;
using Maus.Core.Modules.M14Display;
using Maus.Core.Modules.M15Overclocking;
using Maus.Core.Modules.M16Workshop;
using Maus.Core.Modules.M17Devices;
using Maus.Core.Modules.M18Network;
using Maus.Core.Modules.M19Backup;
using Maus.Core.Modules.M20Software;
using Maus.Core.Platform;
using Maus.Core.Tests.Modules.M05Power;
using Maus.Core.Tests.Modules.M08Bios;
using Maus.Core.Tests.Modules.M09Gpu;
using Maus.Core.Tests.Modules.M12Startup;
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

    private static List<IAuditModule> Modules(Func<Exception> failure)
    {
        var broken = new Broken(failure);
        var startupMode = new FakeStartupMode(null);
        return
        [
            new RiskyChangesAuditModule(broken, @"C:\Windows", broken, new FakeStartupEnvironment(), startupMode),
            new WindowsHealthModule(@"C:\Windows", imageHealth: null),
            new WindowsUpdateModule(broken, TimeSpan.FromSeconds(5)),
            new PrivacyModule(),
            new PowerModule(new FakePowerPlatform { Failure = new DllNotFoundException("powrprof.dll") }),
            new VisualEffectsModule(),
            new GameBarModule(),
            new BiosModule(broken, startupMode),
            new GpuDriverModule(new GpuDriverModuleTests.FakeScheduling(null), startupMode: startupMode),
            new MemoryModule(),
            new HardwareHealthModule(broken),
            new StartupAppsModule(new FakeStartupEnvironment()),
            new SecurityTradeoffModule(),
            new DisplayModule(broken),
            new OverclockingModule(),
            new WorkshopModule(broken, broken),
            new DevicesModule(),
            new NetworkModule(broken),
            new BackupModule(),
            new SoftwareUpdatesModule(@"C:\Program Files"),
        ];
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
        var modules = Modules(Failure);
        Assert.Equal(AuditEngine.CreateWithBuiltInModules().Modules.Select(m => m.Id), modules.Select(m => m.Id));

        var wrong = new List<string>();
        foreach (var module in modules)
        {
            try
            {
                var findings = await module.DetectAsync(context, CancellationToken.None);
                wrong.AddRange(findings
                    .Where(f => f.Status is not (FindingStatus.Unknown or FindingStatus.Info) && !Justified.ContainsKey(f.Id))
                    .Select(f => $"{f.Id} : {f.Status}, « {f.Current} »"));
            }
            catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
            {
                wrong.Add($"{module.Id} : le module entier s'arrête ({ex.GetType().Name})");
            }
        }

        Assert.True(
            wrong.Count == 0,
            "Windows a refusé toutes les lectures, et pourtant MAUS annonce un verdict. Une lecture impossible donne « indéterminé » (Finding.Unknown ou Finding.AdminRequired) : corriger le "
            + "contrôle dans src/Maus.Core/Modules. Un verdict qui ne dépend d'aucune lecture refusée (matériel ou version de Windows donnés par l'essai) s'ajoute à Justified, dans ce fichier, "
            + "avec sa raison ; en cas de doute, demander à l'auteur.\n" + string.Join("\n", wrong));
    }
}
