using System.Globalization;
using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Modules.M01Audit;
using Maus.Core.Modules.M04Privacy;
using Maus.Core.Modules.M05Power;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Modules.M07GameBar;
using Maus.Core.Modules.M09Gpu;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Modules.M13Security;
using Maus.Core.Platform;
using Maus.Core.Tests.Modules.M01Audit;
using Maus.Core.Tests.Modules.M05Power;
using Maus.Core.Tests.Modules.M08Bios;
using Maus.Core.Tests.Modules.M09Gpu;
using Maus.Core.Tests.Modules.M12Startup;
using Microsoft.Win32;
using static Maus.Core.Modules.M04Privacy.PrivacyKeys;

namespace Maus.Core.Tests.Simple;

/// <summary>
/// PC simulés du lot K7 (« corrigeable » sans droits contre corrections du Plan) : chaque scénario donne un module corrigeable
/// et un contexte d'audit. Ils couvrent les écarts trouvés entre les deux pendant la préparation de la 0.8.8,
/// avec et sans droits administrateur. Chaque module corrigeable a au moins un scénario. <c>PublishedCurrentTextsTests</c> relit aussi
/// leurs textes « Constaté » : un scénario existant ne se renomme pas et ne change pas ; pour un autre cas, en ajouter un.
/// </summary>
internal static class FixableScenarios
{
    private const RegistryHive Hklm = RegistryHive.LocalMachine;
    private const RegistryHive Hkcu = RegistryHive.CurrentUser;
    private const string RealtimePolicy = @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection";
    private const string FirewallPolicy = @"SOFTWARE\Policies\Microsoft\WindowsFirewall\";
    private const string WowIfeo = @"SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
    private const string SteamExe = @"C:\Program Files (x86)\Steam\steam.exe";
    private const string DiscordExe = @"C:\Users\x\AppData\Local\Discord\app-1.0\Discord.exe";

    private static readonly string[] WholeDrive = [@"C:\"];

    private static readonly string[] AllServices = ["wuauserv", "UsoSvc", "WaaSMedicSvc", "BITS", "CryptSvc", "TrustedInstaller", "Audiosrv", "WSearch", "WinDefend", "mpssvc"];

    /// <summary>Relevé du plan : identifiants, constat relié, pré-cochage, option avancée, effet, question du moteur et écritures.</summary>
    public static string Dump(IEnumerable<PlannedChange> plan) => string.Join("\n", plan.Select(c =>
        string.Create(CultureInfo.InvariantCulture,
            $"{c.Id} | {c.FindingId ?? "-"} | {c.ModuleId} | R={c.Recommended} A={c.Advanced} | {c.Effect} | Q={(c.EngineQuestion is null ? 0 : 1)} | ")
        + string.Join(" ; ", c.Writes.Select(w => w.Key.Describe() + "=" + (w.Value is null ? "(supprimée)" : $"{w.Value.Kind}:{w.Value.Data}")))));

    // ----- Module 1 -----

    private static (IFixableModule, AuditContext) M01(M01Pc pc) => (pc.Module, pc.CreateContext());

    /// <summary>PC passé par un script de « debloat » : tout ce que le Module 1 sait remettre, en gravité Critique quand c'est possible.</summary>
    private static M01Pc Debloated(bool elevated = true)
    {
        var pc = new M01Pc { Elevated = elevated };
        foreach (var name in AllServices)
        {
            pc.Services[name] = 4;
        }

        pc.Registry
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware", 1)
            .Set(Hklm, RealtimePolicy, "DisableRealtimeMonitoring", 1)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", 0)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\System", "ShellSmartScreenLevel", "Warn")
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "NoAutoUpdate", 1)
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "UseWUServer", 1)
            .Set(Hklm, M01Pc.WuPolicy, "WUServer", "http://127.0.0.1:8530")
            .Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersion", 1)
            .Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersionInfo", "23H2")
            .Set(Hklm, M01Pc.UxSettings, "PauseUpdatesExpiryTime", "2046-01-01T00:00:00Z")
            .Set(Hklm, M01Pc.UacKey, "EnableLUA", 0)
            .Set(Hklm, M01Pc.UacKey, "ConsentPromptBehaviorAdmin", 0)
            .Set(Hklm, M01Pc.Winlogon, "Shell", @"explorer.exe, C:\ProgramData\x\evil.exe")
            .Set(Hkcu, M01Pc.Winlogon, "Shell", @"C:\ProgramData\x\evil.exe")
            .Set(Hklm, M01Pc.Winlogon, "Userinit", @"C:\Windows\system32\userinit.exe,C:\ProgramData\x\evil.exe,")
            .Set(Hklm, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", 0)
            .Set(Hklm, M01Pc.AppInit, "AppInit_DLLs", @"C:\ProgramData\x\evil.dll")
            .Set(Hklm, M01Pc.AppInit, "LoadAppInit_DLLs", 1)
            .Set(Hklm, M01Pc.Ifeo + @"\taskmgr.exe", "Debugger", @"C:\Tools\procexp.exe")
            .Set(Hklm, M01Pc.Ifeo + @"\sethc.exe", "Debugger", @"C:\x\cmd.exe")
            .Set(Hklm, WowIfeo + @"\sethc.exe", "Debugger", @"C:\x\cmd.exe")
            .Set(Hklm, FirewallPolicy + "PublicProfile", "EnableFirewall", 0);
        pc.Cim.Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?>
        {
            ["RealTimeProtectionEnabled"] = false,
            ["IsTamperProtected"] = false,
        });
        return pc;
    }

    /// <summary>Écarts atténués (Moyen, Faible) ou jamais Critiques (Élevé) : la correction existe, sans être pré-cochée.</summary>
    private static M01Pc MediumDeviations()
    {
        var pc = new M01Pc { Elevated = false };
        pc.Services["WSearch"] = 4;
        pc.Registry
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware", 1)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", 0)
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "NoAutoUpdate", 1)
            .Set(Hklm, RealtimePolicy, "DisableRealtimeMonitoring", 1)
            .Set(Hklm, M01Pc.UacKey, "PromptOnSecureDesktop", 0)
            .Set(Hklm, FirewallPolicy + "DomainProfile", "EnableFirewall", 0)
            .Set(Hklm, M01Pc.WuPolicy, "WUServer", "http://wsus.example")
            .Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersionInfo", "23H2")
            .Set(Hklm, M01Pc.AppInit, "AppInit_DLLs", @"C:\ProgramData\x\old.dll")
            .Set(Hklm, M01Pc.UxSettings, "FlightSettingsMaxPauseDays", 3650)
            .Set(Hklm, M01Pc.Ifeo + @"\taskmgr.exe", "Debugger", @"C:\Tools\procexp.exe");
        return pc;
    }

    /// <summary>Écarts que l'étape Plan ne sait pas écrire : pas de stratégie à supprimer, service absent, contrôles sans correction.</summary>
    private static M01Pc NothingToWrite(bool elevated)
    {
        var pc = new M01Pc { Elevated = elevated };
        pc.Services.Remove("BITS");
        pc.Services["UCPD"] = 4;
        pc.Registry.Set(Hklm, @"SYSTEM\CurrentControlSet\Control", "SystemStartOptions", " NOEXECUTE=OPTIN  TESTSIGNING");
        pc.Cim
            .Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?>
            {
                ["RealTimeProtectionEnabled"] = false,
                ["IsTamperProtected"] = true,
            })
            .Answer(RiskyChangesAuditModule.DefenderPreferenceQuery, CimScopes.Defender, new Dictionary<string, object?>
            {
                ["ExclusionPath"] = WholeDrive,
                ["ExclusionExtension"] = null,
                ["ExclusionProcess"] = null,
            })
            .Answer(RiskyChangesAuditModule.FirewallProfileQuery, CimScopes.StandardCimv2, M01Pc.Profile("Domain", 1), M01Pc.Profile("Private", 1), M01Pc.Profile("Public", 0))
            .Answer(M01Pc.ComputerSystemQuery, new Dictionary<string, object?> { ["AutomaticManagedPagefile"] = false })
            .Answer(M01Pc.PageFileQuery, new Dictionary<string, object?> { ["Name"] = @"C:\pagefile.sys", ["InitialSize"] = 16u, ["MaximumSize"] = 256u })
            .Answer(M01Pc.DepQuery, new Dictionary<string, object?> { ["DataExecutionPrevention_SupportPolicy"] = 0u });
        pc.Commands.Answer("bcdedit.exe /enum {current}", M01Pc.BcdCurrent + "useplatformclock        Yes\r\n");
        pc.Files.AddFile(M01Pc.Hosts, "127.0.0.1 localhost\r\n0.0.0.0 update.microsoft.com\r\n");
        pc.SetUpdateTasks(("Schedule Scan", false), ("Schedule Scan Static Task", false));
        return pc;
    }

    /// <summary>Protection en temps réel coupée sans la stratégie qui la coupe, mais valeur DisableRealtimeMonitoring présente.</summary>
    private static M01Pc RealtimeOffWithPolicyValue(int value)
    {
        var pc = new M01Pc { Elevated = false };
        pc.Registry.Set(Hklm, RealtimePolicy, "DisableRealtimeMonitoring", value);
        pc.Cim.Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?>
        {
            ["RealTimeProtectionEnabled"] = false,
            ["IsTamperProtected"] = true,
        });
        return pc;
    }

    /// <summary>État de Defender illisible et aucun antivirus actif d'après le Centre de sécurité.</summary>
    private static M01Pc NoActiveAntivirus(int? policyValue)
    {
        var pc = new M01Pc { Elevated = false };
        if (policyValue is { } value)
        {
            pc.Registry.Set(Hklm, RealtimePolicy, "DisableRealtimeMonitoring", value);
        }

        pc.Cim
            .Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender)
            .Answer(M01Pc.AntivirusQuery, CimScopes.SecurityCenter2, M01Pc.Product("Windows Defender", 393472u));
        return pc;
    }

    /// <summary>PC géré par une organisation, avec les mêmes traces que le PC « débloqué ».</summary>
    private static M01Pc Managed()
    {
        var pc = Debloated(elevated: false);
        pc.HardwareManaged = true;
        return pc;
    }

    // ----- Module 4 -----

    private static readonly WindowsInfo Pro = new("Windows 11 Pro", "Professional", "25H2", 26200, 1000);
    private static readonly WindowsInfo Home = new("Windows 11 Famille", "Core", "25H2", 26200, 1000);
    private static readonly WindowsInfo Enterprise = new("Windows 11 Entreprise", "Enterprise", "25H2", 26200, 1000);

    /// <summary>Installation neuve de Windows 11 : diagnostic facultatif, tout activé par défaut, optimisation de la distribution au mode donné.</summary>
    private static (IFixableModule, AuditContext) M04(WindowsInfo windows, byte deliveryMode)
    {
        var registry = new FakeRegistry()
            .Set(Hklm, DataCollectionState, "AllowTelemetry", 3)
            .Set(Hkcu, PrivacyUser, "TailoredExperiencesWithDiagnosticDataEnabled", 1)
            .Set(Hkcu, AdvertisingUser, "Enabled", 1)
            .Set(Hkcu, @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 0)
            .Set(Hkcu, @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 0)
            .Set(Hkcu, ContentDelivery, "SubscribedContent-338389Enabled", 1)
            .Set(Hkcu, ContentDelivery, "SilentInstalledAppsEnabled", 1);
        var cim = new FakeCim()
            .Answer(DiagTrackQuery, Row(("Name", "DiagTrack"), ("StartMode", "Auto"), ("State", "Running")))
            .Answer(CeipTasksQuery, TaskSchedulerScope, CeipTask("Consolidator"), CeipTask("UsbCeip"))
            .Answer(DeliveryOptimizationQuery, DeliveryOptimizationScope, Row(("DownloadMode", deliveryMode), ("DownloadModeProvider", 99)));
        return (new PrivacyModule(), TestContext.Create(registry, cim, windows: windows, elevated: false, packages: new FakePackages().Add(CopilotPackage)));
    }

    private static Dictionary<string, object?> Row(params (string Name, object? Value)[] values) => values.ToDictionary(v => v.Name, v => v.Value);

    private static Dictionary<string, object?> CeipTask(string name) =>
        Row(("TaskName", name), ("TaskPath", @"\Microsoft\Windows\Customer Experience Improvement Program\"), ("State", 3));

    // ----- Module 5 -----

    private static readonly Guid Custom = new("0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0");

    private const string FrenchList =
        "GUID du mode de gestion de l’alimentation : 381b4222-f694-41f0-9685-ff5bb260df2e  (Utilisation normale) *\r\n" +
        "GUID du mode de gestion de l’alimentation : 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (Haute performance)\r\n" +
        "GUID du mode de gestion de l’alimentation : a1841308-3541-4fab-bc81-f71556f20b4a  (Économie d'énergie)\r\n";

    private const string BalancedOnlyList = "Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced) *\n";

    private static readonly HardwareProfile Desktop = new()
    {
        FormFactor = FormFactor.Desktop,
        Cpu = new CpuInfo("Intel(R) Core(TM) i7-8700K CPU @ 3.70GHz", HardwareVendor.Intel, 6, 12),
    };

    private static readonly HardwareProfile X3D = new()
    {
        FormFactor = FormFactor.Desktop,
        Cpu = new CpuInfo("AMD Ryzen 9 7950X3D 16-Core Processor", HardwareVendor.Amd, 16, 32),
    };

    private static readonly HardwareProfile Hybrid = new()
    {
        FormFactor = FormFactor.Desktop,
        Cpu = new CpuInfo("13th Gen Intel(R) Core(TM) i7-13700K", HardwareVendor.Intel, 16, 24),
    };

    private static readonly HardwareProfile Laptop = new()
    {
        FormFactor = FormFactor.Laptop,
        HasBattery = true,
        Cpu = new CpuInfo("AMD Ryzen 7 5800H with Radeon Graphics", HardwareVendor.Amd, 8, 16),
    };

    private static (IFixableModule, AuditContext) M05(
        HardwareProfile hardware,
        Guid? active,
        bool highPerformance = false,
        bool policy = false,
        string? powercfg = null,
        bool modernStandby = false,
        Guid? registryScheme = null,
        bool failing = false,
        bool hiberboot = false,
        int efficiencyClasses = 1)
    {
        var registry = new FakeRegistry();
        if (highPerformance)
        {
            registry.Set(Hklm, $@"{PowerModule.SchemesKey}\{PowerSchemes.HighPerformance:D}", "FriendlyName", "Haute performance");
        }

        if (active == Custom)
        {
            registry.Set(Hklm, $@"{PowerModule.SchemesKey}\{Custom:D}", "FriendlyName", "Mode du fabricant");
        }

        if (policy)
        {
            registry.Set(Hklm, PowerModule.PowerPolicyKey, "ActivePowerScheme", PowerSchemes.Balanced.ToString("D"));
        }

        if (registryScheme is { } scheme)
        {
            registry.Set(Hklm, PowerModule.SchemesKey, "ActivePowerScheme", scheme.ToString("D"));
        }

        if (hiberboot)
        {
            registry.Set(Hklm, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 1);
        }

        var commands = new FakeCommands();
        if (powercfg is not null)
        {
            commands.Answer("powercfg /list", powercfg);
        }

        var platform = new FakePowerPlatform
        {
            ActiveScheme = active,
            Capabilities = FakePowerPlatform.Caps(aoAc: modernStandby, hiberFile: hiberboot),
            EfficiencyClasses = efficiencyClasses,
            Failure = failing ? new DllNotFoundException("powrprof.dll") : null,
        };
        return (new PowerModule(platform), TestContext.Create(registry, commands: commands, hardware: hardware, elevated: false));
    }

    // ----- Module 6 -----

    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private static readonly uint[] DecorativeEffects =
    [
        SpiGet.ClientAreaAnimation, SpiGet.MenuAnimation, SpiGet.TooltipAnimation, SpiGet.SelectionFade, SpiGet.CursorShadow,
        SpiGet.DropShadow, SpiGet.ComboBoxAnimation, SpiGet.ListBoxSmoothScrolling,
    ];

    /// <summary>
    /// Effets visuels. <paramref name="value"/> : <c>null</c>, valeurs du registre absentes (installation neuve) ; 1, tout affiché ; 0, tout
    /// réglé comme MAUS le conseille. <paramref name="keptOff"/> : les effets que MAUS conserve sont coupés aussi.
    /// </summary>
    private static (IFixableModule, AuditContext) M06(int? value, bool elevated, bool home = false, bool keptOff = false)
    {
        var registry = new FakeRegistry();
        if (value is { } set)
        {
            registry
                .Set(Hkcu, Advanced, "ShowTaskViewButton", set)
                .Set(Hkcu, Advanced, "TaskbarAnimations", set)
                .Set(Hkcu, Advanced, "ListviewShadow", set)
                .Set(Hkcu, Advanced, "TaskbarDa", set)
                .Set(Hkcu, Advanced, "IconsOnly", keptOff ? 1 : 0)
                .Set(Hkcu, Advanced, "ListviewAlphaSelect", keptOff ? 0 : 1)
                .Set(Hkcu, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", set)
                .Set(Hkcu, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", set == 0 ? 3 : 0)
                .Set(Hkcu, @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", set)
                .Set(Hkcu, @"Software\Microsoft\Windows\DWM", "AlwaysHibernateThumbnails", set);
        }

        var parameters = new FakeSystemParameters { MinimizeAnimation = value != 0 };
        parameters.Values[SpiGet.DragFullWindows] = !keptOff;
        parameters.Values[SpiGet.FontSmoothing] = !keptOff;
        foreach (var effect in DecorativeEffects)
        {
            parameters.Values[effect] = value != 0;
        }

        return (new VisualEffectsModule(), TestContext.Create(
            registry, parameters: parameters, windows: home ? Home : Pro, elevated: elevated, packages: new FakePackages().Add("MicrosoftWindows.Client.WebExperience")));
    }

    // ----- Module 7 -----

    /// <summary>Game Bar installée ; <paramref name="deviating"/> : enregistrement en arrière-plan actif, Mode Jeu coupé et enregistrement interdit par stratégie.</summary>
    private static (IFixableModule, AuditContext) M07(HardwareProfile hardware, bool xboxApp, bool deviating, bool elevated)
    {
        var registry = new FakeRegistry()
            .Set(Hkcu, GameBarKeys.GameDvrUser, "HistoricalCaptureEnabled", deviating ? 1 : 0)
            .Set(Hkcu, GameBarKeys.GameDvrUser, "AppCaptureEnabled", deviating ? 1 : 0)
            .Set(Hkcu, GameBarKeys.GameConfigStore, "GameDVR_Enabled", deviating ? 1 : 0)
            .Set(Hkcu, GameBarKeys.GameBarUser, "UseNexusForGameBarEnabled", deviating ? 1 : 0)
            .Set(Hkcu, GameBarKeys.GameBarUser, "AutoGameModeEnabled", deviating ? 0 : 1);
        if (deviating)
        {
            registry.Set(Hklm, GameBarKeys.GameDvrPolicy, "AllowGameDVR", 0);
        }

        var packages = new FakePackages().Add(GameBarKeys.GameBarPackage);
        if (xboxApp)
        {
            packages.Add(GameBarKeys.XboxAppPackage);
        }

        return (new GameBarModule(), TestContext.Create(registry, hardware: hardware, elevated: elevated, packages: packages));
    }

    // ----- Module 9 -----

    /// <summary>Liste figée, propre à ces scénarios : la mise à jour mensuelle de <c>m09-gpu-drivers.json</c> n'y touche pas.</summary>
    private static readonly GpuDriverCatalog Drivers = new()
    {
        CheckedOn = new DateOnly(2026, 9, 20),
        Branches =
        [
            new GpuDriverBranch
            {
                Id = "nvidia-game-ready",
                Vendor = HardwareVendor.Nvidia,
                Label = "GeForce Game Ready",
                NamePattern = @"GeForce\s+RTX",
                Scheme = DriverVersionScheme.NvidiaMarketing,
                LatestVersion = "621.47",
                ReleasedOn = new DateOnly(2026, 9, 18),
                DownloadUrl = "https://www.nvidia.com/fr-fr/drivers/",
            },
        ],
        FrameGenerationPattern = @"RTX\s*(40[5-9]0|50[5-9]0)",
    };

    /// <summary>Carte RTX 4070 (DLSS Frame Generation demande HAGS), pilote à jour, installation automatique des pilotes au réglage de Windows.</summary>
    private static (IFixableModule, AuditContext) M09(bool hags, bool elevated, bool home = false)
    {
        var hardware = new HardwareProfile
        {
            FormFactor = FormFactor.Desktop,
            Gpus = [new GpuInfo("NVIDIA GeForce RTX 4070", HardwareVendor.Nvidia, "32.0.16.2147", new DateTime(2026, 9, 17), @"PCI\VEN_10DE&DEV_2786&SUBSYS_00000000&REV_A1\4&1&0&0008", IsIntegrated: false, "oem157.inf")],
        };
        var registry = new FakeRegistry().Set(Hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching", "SearchOrderConfig", 1);
        var scheduling = new GpuDriverModuleTests.FakeScheduling(new GpuSchedulingInfo(0x10DE, 0x2786, Supported: true, Enabled: hags));
        return (new GpuDriverModule(scheduling, Drivers, new FakeStartupMode(2), new GpuDriverModuleTests.FakeMemory(null)), TestContext.Create(registry, hardware: hardware, windows: home ? Home : Pro, elevated: elevated));
    }

    // ----- Module 13 -----

    /// <summary>Intégrité de la mémoire en cours d'exécution ou non ; protections du processeur et liste des pilotes vulnérables, telles que Windows les met ou coupées.</summary>
    private static (IFixableModule, AuditContext) M13(bool mitigationsOff, bool blocklistOff, bool memoryIntegrity, bool elevated)
    {
        var registry = new FakeRegistry();
        if (mitigationsOff)
        {
            registry
                .Set(Hklm, SecurityTradeoffModule.MemoryManagementKey, "FeatureSettingsOverride", 3)
                .Set(Hklm, SecurityTradeoffModule.MemoryManagementKey, "FeatureSettingsOverrideMask", 3);
        }

        if (blocklistOff)
        {
            registry.Set(Hklm, SecurityTradeoffModule.CodeIntegrityConfigKey, "VulnerableDriverBlocklistEnable", 0);
        }

        uint[] services = memoryIntegrity ? [2] : [];
        uint[] available = [1, 2, 3, 5, 7];
        var cim = new FakeCim().Answer(SecurityTradeoffModule.DeviceGuardQuery, CimScopes.DeviceGuard, Row(
            ("VirtualizationBasedSecurityStatus", memoryIntegrity ? 2u : 0u),
            ("SecurityServicesRunning", services),
            ("SecurityServicesConfigured", services),
            ("AvailableSecurityProperties", available)));
        return (new SecurityTradeoffModule(), TestContext.Create(registry, cim, elevated: elevated));
    }

    // ----- Module 12 -----

    /// <summary>Entrées de démarrage ordinaires, orpheline, au nom dangereux (caractère de contrôle, plus de 255 caractères), et tâches d'ouverture de session.</summary>
    private static (IFixableModule, AuditContext) M12()
    {
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        var registry = new FakeRegistry()
            .Set(Hkcu, run, "Steam", $"\"{SteamExe}\" -silent")
            .Set(Hkcu, run, "Discord", $"\"{DiscordExe}\" --start-minimized")
            .Set(Hkcu, run, "OldTool", @"""C:\Tools\old\oldtool.exe"" /tray")
            .Set(Hkcu, run, "Steam\u0007", $"\"{SteamExe}\" -silent")
            .Set(Hkcu, run, new string('S', 300), $"\"{SteamExe}\" -silent");
        var files = new FakeFiles()
            .AddFile(SteamExe).SetVersionInfo(SteamExe, "Valve Corporation", "Steam")
            .AddFile(DiscordExe).SetVersionInfo(DiscordExe, "Discord Inc.", "Discord");
        var cim = new FakeCim().Answer(StartupAppsModule.TasksQuery, StartupAppsModule.TaskSchedulerScope,
            LogonTask(@"\", "MSIAfterburner", @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe"),
            LogonTask(@"\Vendor\", "Tray Helper", @"C:\Vendor\tray.exe"));
        return (new StartupAppsModule(new FakeStartupEnvironment()), TestContext.Create(registry, cim, files: files, elevated: false));
    }

    private static Dictionary<string, object?> LogonTask(string path, string name, string exe) => new()
    {
        ["TaskPath"] = path,
        ["TaskName"] = name,
        ["State"] = 3u,
        ["Triggers"] = new[] { new CimRow(new Dictionary<string, object?> { ["Enabled"] = true, ["UserId"] = "Bob" }) },
        ["Actions"] = new[] { new CimRow(new Dictionary<string, object?> { ["Execute"] = exe, ["Arguments"] = null }) },
    };

    /// <summary>Nom du scénario, puis fabrique du module et du contexte (neufs à chaque appel).</summary>
    public static IReadOnlyDictionary<string, Func<(IFixableModule Module, AuditContext Context)>> All { get; } =
        new Dictionary<string, Func<(IFixableModule, AuditContext)>>(StringComparer.Ordinal)
        {
            ["m01-propre"] = () => M01(new M01Pc()),
            ["m01-debloque"] = () => M01(Debloated()),
            ["m01-debloque-sans-droits"] = () => M01(Debloated(elevated: false)),
            ["m01-ecarts-moyens-sans-droits"] = () => M01(MediumDeviations()),
            ["m01-rien-a-ecrire"] = () => M01(NothingToWrite(elevated: true)),
            ["m01-rien-a-ecrire-sans-droits"] = () => M01(NothingToWrite(elevated: false)),
            ["m01-temps-reel-coupe-valeur-0-sans-droits"] = () => M01(RealtimeOffWithPolicyValue(0)),
            ["m01-aucun-antivirus-sans-droits"] = () => M01(NoActiveAntivirus(policyValue: null)),
            ["m01-aucun-antivirus-valeur-0-sans-droits"] = () => M01(NoActiveAntivirus(policyValue: 0)),
            ["m01-pc-gere"] = () => M01(Managed()),
            ["m04-pro-neuf-mode1-sans-droits"] = () => M04(Pro, deliveryMode: 1),
            ["m04-pro-mode3-sans-droits"] = () => M04(Pro, deliveryMode: 3),
            ["m04-pro-mode100-sans-droits"] = () => M04(Pro, deliveryMode: 100),
            ["m04-famille-mode3-sans-droits"] = () => M04(Home, deliveryMode: 3),
            ["m04-famille-mode1-sans-droits"] = () => M04(Home, deliveryMode: 1),
            ["m04-entreprise-mode3-sans-droits"] = () => M04(Enterprise, deliveryMode: 3),
            ["m05-fixe-normal-sans-haute"] = () => M05(Desktop, PowerSchemes.Balanced),
            ["m05-fixe-normal-avec-haute"] = () => M05(Desktop, PowerSchemes.Balanced, highPerformance: true),
            ["m05-fixe-economie-sans-haute"] = () => M05(Desktop, PowerSchemes.PowerSaver),
            ["m05-fixe-economie-avec-haute"] = () => M05(Desktop, PowerSchemes.PowerSaver, highPerformance: true),
            ["m05-fixe-perso-avec-haute"] = () => M05(Desktop, Custom, highPerformance: true),
            ["m05-fixe-perso-sans-haute"] = () => M05(Desktop, Custom),
            ["m05-fixe-economie-strategie"] = () => M05(Desktop, PowerSchemes.PowerSaver, policy: true),
            ["m05-fixe-normal-avec-haute-strategie"] = () => M05(Desktop, PowerSchemes.Balanced, highPerformance: true, policy: true),
            ["m05-fixe-liste-avec-haute"] = () => M05(Desktop, PowerSchemes.Balanced, powercfg: FrenchList),
            ["m05-fixe-liste-sans-haute-economie"] = () => M05(Desktop, PowerSchemes.PowerSaver, highPerformance: true, powercfg: BalancedOnlyList),
            ["m05-fixe-veille-moderne-economie"] = () => M05(Desktop, PowerSchemes.PowerSaver, powercfg: BalancedOnlyList, modernStandby: true),
            ["m05-fixe-api-en-panne"] = () => M05(Desktop, null, registryScheme: PowerSchemes.PowerSaver, failing: true),
            ["m05-portable-haute"] = () => M05(Laptop, PowerSchemes.HighPerformance, hiberboot: true),
            ["m05-portable-perso"] = () => M05(Laptop, Custom),
            ["m05-portable-economie-strategie"] = () => M05(Laptop, PowerSchemes.PowerSaver, policy: true),
            ["m05-x3d-haute"] = () => M05(X3D, PowerSchemes.HighPerformance),
            ["m05-hybride-economie"] = () => M05(Hybrid, PowerSchemes.PowerSaver, efficiencyClasses: 2),
            ["m05-fixe-processeur-inconnu"] = () => M05(new HardwareProfile { FormFactor = FormFactor.Desktop }, PowerSchemes.PowerSaver),
            ["m05-forme-inconnue"] = () => M05(new HardwareProfile { FormFactor = FormFactor.Unknown, Cpu = Desktop.Cpu }, PowerSchemes.PowerSaver),
            ["m06-regle"] = () => M06(value: 0, elevated: true),
            ["m06-tout-affiche"] = () => M06(value: 1, elevated: true),
            ["m06-tout-affiche-sans-droits"] = () => M06(value: 1, elevated: false),
            ["m06-neuf-sans-droits"] = () => M06(value: null, elevated: false),
            ["m06-famille-sans-droits"] = () => M06(value: 1, elevated: false, home: true),
            ["m06-effets-conserves-coupes-sans-droits"] = () => M06(value: 0, elevated: false, keptOff: true),
            ["m07-sans-xbox-regle"] = () => M07(Desktop, xboxApp: false, deviating: false, elevated: true),
            ["m07-sans-xbox-ecarts"] = () => M07(Desktop, xboxApp: false, deviating: true, elevated: true),
            ["m07-sans-xbox-ecarts-sans-droits"] = () => M07(Desktop, xboxApp: false, deviating: true, elevated: false),
            ["m07-xbox-regle"] = () => M07(Desktop, xboxApp: true, deviating: false, elevated: true),
            ["m07-xbox-ecarts"] = () => M07(Desktop, xboxApp: true, deviating: true, elevated: true),
            ["m07-xbox-ecarts-sans-droits"] = () => M07(Desktop, xboxApp: true, deviating: true, elevated: false),
            ["m07-x3d-regle"] = () => M07(X3D, xboxApp: false, deviating: false, elevated: true),
            ["m07-x3d-ecarts"] = () => M07(X3D, xboxApp: false, deviating: true, elevated: true),
            ["m07-x3d-ecarts-sans-droits"] = () => M07(X3D, xboxApp: false, deviating: true, elevated: false),
            ["m09-hags-active"] = () => M09(hags: true, elevated: true),
            ["m09-hags-coupee"] = () => M09(hags: false, elevated: true),
            ["m09-hags-coupee-sans-droits"] = () => M09(hags: false, elevated: false),
            ["m09-hags-coupee-famille"] = () => M09(hags: false, elevated: true, home: true),
            ["m09-hags-coupee-famille-sans-droits"] = () => M09(hags: false, elevated: false, home: true),
            ["m12-demarrage-sans-droits"] = () => M12(),
            ["m13-propre"] = () => M13(mitigationsOff: false, blocklistOff: false, memoryIntegrity: true, elevated: true),
            ["m13-protections-coupees"] = () => M13(mitigationsOff: true, blocklistOff: true, memoryIntegrity: false, elevated: true),
            ["m13-protections-coupees-sans-droits"] = () => M13(mitigationsOff: true, blocklistOff: true, memoryIntegrity: false, elevated: false),
            ["m13-liste-des-pilotes-coupee-sans-droits"] = () => M13(mitigationsOff: false, blocklistOff: true, memoryIntegrity: true, elevated: false),
        };
}
