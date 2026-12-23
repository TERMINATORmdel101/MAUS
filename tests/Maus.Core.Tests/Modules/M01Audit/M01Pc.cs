using Maus.Core.Hardware;
using Maus.Core.Modules.M01Audit;
using Maus.Core.Platform;
using Maus.Core.Tests.Modules.M12Startup;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M01Audit;

/// <summary>Signatures simulées : « signé » par défaut, sauf chemins déclarés autrement.</summary>
internal sealed class FakeSignatureVerifier : ISignatureVerifier
{
    public Dictionary<string, SignatureStatus> Statuses { get; } = new(StringComparer.OrdinalIgnoreCase);

    public SignatureStatus Verify(string path) => Statuses.GetValueOrDefault(path, SignatureStatus.Signed);
}

/// <summary>
/// PC de test « propre » (Windows 11 25H2 non modifié, administrateur) que chaque test altère pour simuler une modification risquée.
/// Les services sont écrits dans le registre au lancement : un service retiré du dictionnaire n'a pas de clé.
/// </summary>
internal sealed class M01Pc
{
    public const string WindowsDirectory = @"C:\Windows";
    public const string Hosts = @"C:\Windows\System32\drivers\etc\hosts";
    public const string WuPolicy = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    public const string UxSettings = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
    public const string UacKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
    public const string Winlogon = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
    public const string Ifeo = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
    public const string AppInit = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows";
    public const string HklmRun = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    public const string HkcuRun = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string InternetSettings = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    public const string WebView2 = @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
    public const string Edge = @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}";
    public const string Policies = @"SOFTWARE\Policies\Microsoft";
    public static readonly string AntivirusQuery = RiskyChangesAuditModule.SecurityProductQuery("AntiVirusProduct");
    public static readonly string FirewallProductQuery = RiskyChangesAuditModule.SecurityProductQuery("FirewallProduct");
    public const string ComputerSystemQuery = RiskyChangesAuditModule.AutomaticPageFileQuery;
    public const string PageFileQuery = RiskyChangesAuditModule.PageFileQuery;
    public const string DepQuery = RiskyChangesAuditModule.DepQuery;

    public const string ReAgentEnabledFr =
        "\r\nInformations de configuration de l'environnement de récupération Windows (Windows RE) et de réinitialisation du système :\r\n\r\n" +
        "    État de Windows RE :       Enabled\r\n    Emplacement de Windows RE :       \\\\?\\GLOBALROOT\\device\\harddisk0\\partition4\\Recovery\\WindowsRE\r\n\r\n" +
        "REAGENTC.EXE : opération réussie.\r\n";
    public const string BcdCurrent =
        "\r\nWindows Boot Loader\r\n-------------------\r\nidentifier              {current}\r\ndevice                  partition=C:\r\n" +
        "path                    \\WINDOWS\\system32\\winload.efi\r\ndescription             Windows 11\r\nlocale                  fr-FR\r\n" +
        "osdevice                partition=C:\r\nsystemroot              \\WINDOWS\r\nnx                      OptIn\r\nbootmenupolicy          Standard\r\n";

    private const RegistryHive Hklm = RegistryHive.LocalMachine;
    private const RegistryHive Hkcu = RegistryHive.CurrentUser;

    public M01Pc()
    {
        Registry
            .Set(Hklm, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", 1)
            .Set(Hklm, @"SYSTEM\CurrentControlSet\Control", "SystemStartOptions", " NOEXECUTE=OPTIN  NOVGA")
            .Set(Hklm, WebView2, "pv", "140.0.3485.54")
            .Set(Hklm, Edge, "pv", "140.0.3485.54")
            .Set(Hklm, Winlogon, "Shell", "explorer.exe")
            .Set(Hklm, Winlogon, "Userinit", @"C:\Windows\system32\userinit.exe,")
            .Set(Hklm, AppInit, "AppInit_DLLs", string.Empty)
            .Set(Hklm, AppInit, "LoadAppInit_DLLs", 0)
            .Set(Hklm, UacKey, "EnableLUA", 1)
            .Set(Hklm, UacKey, "ConsentPromptBehaviorAdmin", 5)
            .Set(Hklm, UacKey, "PromptOnSecureDesktop", 1)
            .Set(Hklm, Policies + @"\TPM", "OSManagedAuthLevel", 5)
            .Set(Hklm, Policies + @"\Windows NT\Terminal Services\Client", "fEnableUsbBlockDeviceBySetupClass", 1)
            .Set(Hklm, Ifeo + @"\notepad.exe", "MitigationOptions", 0)
            .Set(Hklm, HklmRun, "SecurityHealth", @"C:\Windows\System32\SecurityHealthSystray.exe")
            .Set(Hkcu, HkcuRun, "Steam", "\"C:\\Program Files (x86)\\Steam\\steam.exe\" -silent")
            .Set(Hkcu, InternetSettings, "ProxyEnable", 0)
            .Set(Hklm, @"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections", 1);

        Cim
            .Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?>
            {
                ["RealTimeProtectionEnabled"] = true,
                ["IsTamperProtected"] = true,
            })
            .Answer(RiskyChangesAuditModule.DefenderPreferenceQuery, CimScopes.Defender, new Dictionary<string, object?>
            {
                ["ExclusionPath"] = null,
                ["ExclusionExtension"] = null,
                ["ExclusionProcess"] = null,
            })
            .Answer(AntivirusQuery, CimScopes.SecurityCenter2, Product("Windows Defender", 397568u))
            .Answer(RiskyChangesAuditModule.FirewallProfileQuery, CimScopes.StandardCimv2, Profile("Domain", 1), Profile("Private", 1), Profile("Public", 1))
            .Answer(ComputerSystemQuery, new Dictionary<string, object?> { ["AutomaticManagedPagefile"] = true })
            .Answer(DepQuery, new Dictionary<string, object?> { ["DataExecutionPrevention_SupportPolicy"] = 2u })
            .Answer(RiskyChangesAuditModule.ActivationQuery, License("Retail", 1))
            .Answer(RiskyChangesAuditModule.Smb1Query, new Dictionary<string, object?> { ["Name"] = "SMB1Protocol", ["InstallState"] = 2u });

        Commands
            .Answer("bcdedit.exe /enum {current}", BcdCurrent)
            .Answer("reagentc.exe /info", ReAgentEnabledFr);

        Files
            .AddFile(Hosts, "# Copyright (c) 1993-2009 Microsoft Corp.\r\n#\r\n#      102.54.94.97     rhino.acme.com          # source server\r\n# 127.0.0.1       localhost\r\n")
            .AddFile(@"C:\Windows\System32\SecurityHealthSystray.exe")
            .AddFile(@"C:\Program Files (x86)\Steam\steam.exe");

        SetUpdateTasks(("Schedule Scan", true), ("Schedule Scan Static Task", true), ("Reboot_Battery", false), ("USO_UxBroker", true));
    }

    public Dictionary<string, int> Services { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wuauserv"] = 3,
        ["UsoSvc"] = 2,
        ["WaaSMedicSvc"] = 3,
        ["BITS"] = 3,
        ["CryptSvc"] = 2,
        ["TrustedInstaller"] = 3,
        ["Audiosrv"] = 2,
        ["WSearch"] = 2,
        ["WinDefend"] = 2,
        ["mpssvc"] = 2,
        ["UCPD"] = 1,
    };

    public FakeRegistry Registry { get; } = new();

    public FakeCim Cim { get; } = new();

    public FakeCommands Commands { get; } = new();

    public FakeFiles Files { get; } = new();

    public FakePackages Packages { get; } = new FakePackages()
        .Add("Microsoft.WindowsStore")
        .Add("Microsoft.SecHealthUI")
        .Add("Microsoft.DesktopAppInstaller")
        .Add("Microsoft.WindowsCalculator");

    public FakeSignatureVerifier Signatures { get; } = new();

    public bool Elevated { get; set; } = true;

    public bool HardwareManaged { get; set; }

    public string Manufacturer { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    /// <summary>1 = BIOS hérité, 2 = UEFI, <c>null</c> = illisible.</summary>
    public int? StartupMode { get; set; } = 2;

    /// <summary>La gestion du PC (domaine, inscription) n'a pas pu être lue.</summary>
    public bool ManagementUnknown { get; set; }

    public WindowsInfo Windows { get; set; } = new("Windows 11 Pro", "Professional", "25H2", 26200, 6584);

    public DateTimeOffset Now { get; } = new(2026, 9, 24, 12, 0, 0, TimeSpan.FromHours(2));

    /// <summary>Tâches du dossier UpdateOrchestrator ; aucune : le dossier paraît vide.</summary>
    public void SetUpdateTasks(params (string Name, bool Enabled)[] tasks) =>
        Cim.Answer(
            RiskyChangesAuditModule.UpdateTasksQuery,
            CimScopes.TaskScheduler,
            [.. tasks.Select(task => new Dictionary<string, object?> { ["TaskName"] = task.Name, ["State"] = task.Enabled ? 3L : 1L })]);

    public static Dictionary<string, object?> Product(string name, uint state) => new() { ["displayName"] = name, ["productState"] = state };

    public static Dictionary<string, object?> Profile(string name, ushort enabled) => new() { ["Name"] = name, ["Enabled"] = enabled };

    public static Dictionary<string, object?> License(string channel, uint status, string? kms = null) => new()
    {
        ["Name"] = "Windows(R), Professional edition",
        ["ProductKeyChannel"] = channel,
        ["KeyManagementServiceMachine"] = kms,
        ["DiscoveredKeyManagementServiceMachineName"] = null,
        ["LicenseStatus"] = status,
    };

    internal FakeWinHttpProxy Proxy { get; } = new();

    internal FakeStartupEnvironment Startup { get; init; } = new();

    public RiskyChangesAuditModule Module => new(Signatures, WindowsDirectory, Proxy, Startup, new M08Bios.FakeStartupMode(StartupMode));

    public async Task<IReadOnlyList<Finding>> RunAsync() => await Module.DetectAsync(CreateContext(), CancellationToken.None);

    /// <summary>Écrit les services dans le registre, puis construit le contexte d'audit.</summary>
    public AuditContext CreateContext()
    {
        foreach (var (name, start) in Services)
        {
            Registry.Set(Hklm, @"SYSTEM\CurrentControlSet\Services\" + name, "Start", start);
        }

        return TestContext.Create(
            Registry,
            Cim,
            Commands,
            hardware: new HardwareProfile { FormFactor = FormFactor.Desktop, Manufacturer = Manufacturer, Model = Model, IsManaged = HardwareManaged, ManagementUnknown = ManagementUnknown },
            windows: Windows,
            elevated: Elevated,
            now: Now,
            packages: Packages,
            files: Files);
    }

    public async Task<Finding> RunAsync(string id) => (await RunAsync()).Single(f => f.Id == id);
}

internal sealed class FakeWinHttpProxy : IWinHttpProxyReader
{
    public WinHttpProxy Value { get; set; } = new(WinHttpProxyKind.Direct);

    public WinHttpProxy Read() => Value;
}
