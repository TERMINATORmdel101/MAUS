using Maus.Core.Engine;
using Maus.Core.Modules.M01Audit;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M01Audit;

public class RiskyChangesAuditModuleTests
{
    private const RegistryHive Hklm = RegistryHive.LocalMachine;
    private const RegistryHive Hkcu = RegistryHive.CurrentUser;

    private const string TerminalServer = @"SYSTEM\CurrentControlSet\Control\Terminal Server";
    private const string TerminalPolicy = @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services";

    private static readonly string[] BroadPaths = [@"C:\", @"D:\Jeux\Steam"];
    private static readonly string[] ExeExtension = [".exe"];
    private static readonly string[] PowerShellProcess = ["powershell.exe"];
    private static readonly string[] GamePath = [@"D:\Jeux\Steam\steamapps"];
    private static readonly string[] ToolProcess = [@"C:\Outils\build.exe"];

    [Fact]
    public void Module_is_discovered_with_its_catalogue_identity()
    {
        var module = AuditEngine.DiscoverModules(typeof(IAuditModule).Assembly).OfType<RiskyChangesAuditModule>().Single();

        Assert.Equal("M01", module.Id);
        Assert.Equal("Audit des modifications risquées", module.Title);
        Assert.Equal(10, module.Order);
        Assert.Equal(TimeSpan.FromSeconds(90), ((IAuditModule)module).Timeout);
    }

    [Fact]
    public async Task Doors_left_open_are_reported_and_the_password_is_never_shown()
    {
        var pc = new M01Pc();
        pc.Registry
            .Set(Hklm, @"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections", 0)
            .Set(Hklm, M01Pc.Winlogon, "AutoAdminLogon", "1")
            .Set(Hklm, M01Pc.Winlogon, "DefaultPassword", "secret-de-test");
        pc.Cim.Answer(RiskyChangesAuditModule.Smb1Query, new Dictionary<string, object?> { ["Name"] = "SMB1Protocol", ["InstallState"] = 1u });

        var findings = await pc.RunAsync();

        var remote = findings.Single(f => f.Id == "M01.remote-desktop");
        Assert.NotEqual(FindingStatus.Ok, remote.Status);
        Assert.Equal(RiskyChangesAuditModule.RemoteDesktopPage, remote.SettingsPage);
        Assert.NotEqual(FindingStatus.Ok, findings.Single(f => f.Id == "M01.smb1").Status);
        var logon = findings.Single(f => f.Id == "M01.auto-logon");
        Assert.NotEqual(FindingStatus.Ok, logon.Status);
        Assert.Equal(Severity.High, logon.Severity);
        Assert.DoesNotContain(findings, f => $"{f.Current} {f.Explanation} {f.Advice}".Contains("secret-de-test", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Remote_desktop_without_value_or_on_home_edition_is_unknown_not_closed_or_open()
    {
        // Valeur absente : ni « fermé » en vert, ni « ouvert ».
        var missing = new M01Pc();
        missing.Registry.Set(Hklm, @"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections", null);
        Assert.Equal(FindingStatus.Unknown, (await missing.RunAsync("M01.remote-desktop")).Status);

        // Windows Famille : pas d'interrupteur dans les Paramètres, donc pas de conseil qui y renvoie.
        var home = new M01Pc { Windows = new WindowsInfo("Windows 11 Famille", "Core", "25H2", 26200, 6584) };
        home.Registry.Set(Hklm, @"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections", 0);
        var remote = await home.RunAsync("M01.remote-desktop");
        Assert.Equal(FindingStatus.Unknown, remote.Status);
        Assert.Null(remote.SettingsPage);
        Assert.Contains("Windows Famille", remote.Explanation, StringComparison.Ordinal);

        // Fermé sur Famille : vert, comme ailleurs.
        Assert.Equal(FindingStatus.Ok, (await new M01Pc { Windows = home.Windows }.RunAsync("M01.remote-desktop")).Status);
    }

    [Theory]
    [InlineData(1, "ouvert par une stratégie")]
    [InlineData(null, "ouvert par une stratégie")]
    [InlineData(0, "ouvert")] // Interrupteur ouvert lui aussi : même texte qu'avant la stratégie, la marque « voulu » tient.
    public async Task Remote_desktop_opened_by_a_policy_is_reported_without_the_settings_button(int? local, string current)
    {
        var pc = new M01Pc();
        pc.Registry
            .Set(Hklm, TerminalServer, "fDenyTSConnections", local)
            .Set(Hklm, TerminalPolicy, "fDenyTSConnections", 0);

        var remote = await pc.RunAsync("M01.remote-desktop");

        Assert.Equal(FindingStatus.Warning, remote.Status);
        Assert.Equal(current, remote.Current);
        Assert.Null(remote.SettingsPage);
        Assert.Contains("stratégie", remote.Advice, StringComparison.Ordinal);
        Assert.Contains("fDenyTSConnections", remote.Advice, StringComparison.Ordinal);
        Assert.Contains(TerminalPolicy, remote.Advice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(null)]
    public async Task Remote_desktop_closed_by_a_policy_is_closed_whatever_the_local_value(int? local)
    {
        var pc = new M01Pc();
        pc.Registry
            .Set(Hklm, TerminalServer, "fDenyTSConnections", local)
            .Set(Hklm, TerminalPolicy, "fDenyTSConnections", 1);

        Assert.Equal(FindingStatus.Ok, (await pc.RunAsync("M01.remote-desktop")).Status);
    }

    [Fact]
    public async Task Remote_desktop_policy_is_information_on_a_managed_pc_and_unknown_on_home_edition()
    {
        var managed = new M01Pc { HardwareManaged = true };
        managed.Registry.Set(Hklm, TerminalPolicy, "fDenyTSConnections", 0);
        Assert.Equal(FindingStatus.Info, (await managed.RunAsync("M01.remote-desktop")).Status);

        // Windows Famille : l'effet d'une stratégie n'y est pas garanti, dans un sens comme dans l'autre.
        foreach (var (local, policy) in new[] { (1, 0), (0, 0), (0, 1) })
        {
            var home = new M01Pc { Windows = new WindowsInfo("Windows 11 Famille", "Core", "25H2", 26200, 6584) };
            home.Registry
                .Set(Hklm, TerminalServer, "fDenyTSConnections", local)
                .Set(Hklm, TerminalPolicy, "fDenyTSConnections", policy);
            Assert.Equal(FindingStatus.Unknown, (await home.RunAsync("M01.remote-desktop")).Status);
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData(null)]
    public async Task Password_left_in_the_registry_is_reported_once_automatic_logon_is_off(string? autoLogon)
    {
        var pc = new M01Pc();
        pc.Registry
            .Set(Hklm, M01Pc.Winlogon, "AutoAdminLogon", autoLogon)
            .Set(Hklm, M01Pc.Winlogon, "DefaultPassword", "secret-de-test");

        var logon = await pc.RunAsync("M01.auto-logon");

        Assert.Equal(FindingStatus.Problem, logon.Status);
        Assert.False(logon.Fixable);
        Assert.Contains("DefaultPassword", logon.Advice, StringComparison.Ordinal);
        Assert.Contains("compte administrateur", logon.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-de-test", $"{logon.Current} {logon.Expected} {logon.Explanation} {logon.Advice}", StringComparison.Ordinal);

        // Valeur vide : aucun mot de passe gardé.
        pc.Registry.Set(Hklm, M01Pc.Winlogon, "DefaultPassword", string.Empty);
        Assert.Equal(FindingStatus.Ok, (await pc.RunAsync("M01.auto-logon")).Status);
    }

    /// <summary>Seule la stratégie est lue : l'attendu parle d'elle, sans laisser croire que la protection devrait être absente.</summary>
    [Theory]
    [InlineData("M01.smartscreen")]
    [InlineData("M01.defender-policy")]
    public async Task A_policy_that_turns_a_protection_off_expects_no_imposed_setting(string id)
    {
        Assert.Equal("aucun réglage imposé", (await new M01Pc().RunAsync(id)).Expected);
    }

    /// <summary>Une protection « désactivée » attend « activée » : les deux valeurs se répondent.</summary>
    [Fact]
    public async Task A_protection_that_is_off_is_expected_on()
    {
        var pc = new M01Pc();
        pc.Cim.Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?> { ["RealTimeProtectionEnabled"] = false, ["IsTamperProtected"] = false });

        var findings = await pc.RunAsync();

        foreach (var id in new[] { "M01.defender-realtime", "M01.defender-tamper" })
        {
            var finding = findings.Single(f => f.Id == id);
            Assert.Equal(("désactivée", "activée"), (finding.Current, finding.Expected));
        }
    }

    [Fact]
    public async Task Clean_windows_is_fully_compliant()
    {
        var findings = await new M01Pc().RunAsync();

        Assert.Equal(35, findings.Count);
        Assert.All(findings, f => Assert.StartsWith("M01.", f.Id, StringComparison.Ordinal));
        Assert.Equal(findings.Count, findings.Select(f => f.Id).Distinct().Count());

        // Extensions imposées : MAUS ne lit qu'une des deux stratégies, d'où une information.
        Assert.All(findings, f => Assert.True(f.Status == (f.Id == "M01.forced-extensions" ? FindingStatus.Info : FindingStatus.Ok), $"{f.Id} : {f.Status} ({f.Current})"));
        Assert.All(findings, f => Assert.False(string.IsNullOrWhiteSpace(f.Explanation)));

        // Rien à corriger : pas de bouton « Ouvrir dans Windows » sur les contrôles qui en ont un en cas d'écart.
        foreach (var id in new[] { "M01.defender-realtime", "M01.defender-tamper", "M01.defender-exclusions", "M01.firewall", "M01.wu-pause", "M01.proxy" })
        {
            Assert.Null(findings.Single(f => f.Id == id).SettingsPage);
        }
    }

    [Fact]
    public async Task Without_admin_rights_protected_sources_are_unknown_and_never_problems()
    {
        var pc = new M01Pc { Elevated = false };
        const string hidden = "N/A: Must be an administrator to view exclusions";
        pc.Cim.Answer(RiskyChangesAuditModule.DefenderPreferenceQuery, CimScopes.Defender, new Dictionary<string, object?>
        {
            ["ExclusionPath"] = new[] { hidden },
            ["ExclusionExtension"] = new[] { hidden },
            ["ExclusionProcess"] = new[] { hidden },
        });
        pc.SetUpdateTasks();
        pc.Registry.Deny(Hklm, M01Pc.Ifeo + @"\MsMpEng.exe").Set(Hklm, M01Pc.Ifeo + @"\MsMpEng.exe", "x", 1);

        var findings = await pc.RunAsync();

        Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M01.defender-exclusions").Status);
        Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M01.wu-tasks").Status);
        Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M01.boot-timer").Status);
        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M01.driver-signing").Status);
        Assert.Contains("WinRE non vérifié", findings.Single(f => f.Id == "M01.modified-image").Current, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M01.modified-image").Status);
        Assert.Contains("protégée", findings.Single(f => f.Id == "M01.ifeo-debugger").Current, StringComparison.Ordinal);
        Assert.DoesNotContain(findings, f => f.Status is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable);
    }

    [Fact]
    public async Task Debloat_script_traces_are_reported_with_their_severity()
    {
        var pc = new M01Pc();
        pc.Registry
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware", 1)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", 1)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", 0)
            .Set(Hklm, M01Pc.UacKey, "EnableLUA", 0)
            .Set(Hklm, M01Pc.UacKey, "ConsentPromptBehaviorAdmin", 0)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\WindowsFirewall\PublicProfile", "EnableFirewall", 0)
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "NoAutoUpdate", 1)
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "UseWUServer", 1)
            .Set(Hklm, M01Pc.WuPolicy, "WUServer", "http://127.0.0.1")
            .Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersion", 1)
            .Set(Hklm, M01Pc.WuPolicy, "ProductVersion", "Windows 11")
            .Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersionInfo", "23H2")
            .Set(Hklm, M01Pc.UxSettings, "PauseUpdatesExpiryTime", "2046-01-01T00:00:00Z")
            .Set(Hkcu, M01Pc.InternetSettings, "ProxyEnable", 1)
            .Set(Hkcu, M01Pc.InternetSettings, "ProxyServer", "127.0.0.1:8080")
            .Set(Hklm, M01Pc.WebView2, "pv", "0.0.0.0")
            .Set(Hklm, @"SYSTEM\CurrentControlSet\Control", "SystemStartOptions", " NOEXECUTE=ALWAYSOFF  TESTSIGNING")
            .Set(Hklm, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", 0)
            .Set(Hklm, M01Pc.Ifeo + @"\MsMpEng.exe", "Debugger", "svchost.exe")
            .Set(Hklm, M01Pc.Winlogon, "Userinit", @"C:\Windows\system32\userinit.exe,C:\Users\Public\evil.exe,")
            .Set(Hklm, M01Pc.AppInit, "AppInit_DLLs", @"C:\ProgramData\hook.dll")
            .Set(Hklm, M01Pc.AppInit, "LoadAppInit_DLLs", 1)
            .Set(Hklm, M01Pc.Policies + @"\Windows\Explorer", "NoControlPanel", 1);
        pc.Services["wuauserv"] = 4;
        pc.Services["WaaSMedicSvc"] = 4;
        pc.Services["Audiosrv"] = 4;
        pc.Cim
            .Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?> { ["RealTimeProtectionEnabled"] = false, ["IsTamperProtected"] = false })
            .Answer(RiskyChangesAuditModule.DefenderPreferenceQuery, CimScopes.Defender, new Dictionary<string, object?>
            {
                ["ExclusionPath"] = BroadPaths,
                ["ExclusionExtension"] = ExeExtension,
                ["ExclusionProcess"] = PowerShellProcess,
            })
            .Answer(M01Pc.ComputerSystemQuery, new Dictionary<string, object?> { ["AutomaticManagedPagefile"] = false })
            .Answer(M01Pc.DepQuery, new Dictionary<string, object?> { ["DataExecutionPrevention_SupportPolicy"] = 0u });
        pc.Commands.Answer("bcdedit.exe /enum {current}", M01Pc.BcdCurrent + "testsigning             Yes\r\nuseplatformclock        Yes\r\ndisabledynamictick      Yes\r\n");
        pc.Files
            .AddFile(M01Pc.Hosts, "127.0.0.1 localhost\r\n0.0.0.0 update.microsoft.com\r\n0.0.0.0 fe2.update.microsoft.com # blocage\r\n0.0.0.0 v10.events.data.microsoft.com\r\n")
            .AddFile(@"C:\Windows\AtlasModules\Tools\x.cmd");
        pc.Packages.Packages.RemoveAll(p => p.Name == "Microsoft.SecHealthUI");
        pc.SetUpdateTasks(("Schedule Scan", false), ("USO_UxBroker", true));
        pc.Signatures.Statuses[@"C:\Program Files (x86)\Steam\steam.exe"] = SignatureStatus.Unsigned;

        var findings = await pc.RunAsync();

        var expected = new Dictionary<string, FindingStatus>
        {
            ["M01.defender-realtime"] = FindingStatus.Problem,
            ["M01.defender-policy"] = FindingStatus.Problem,
            ["M01.defender-tamper"] = FindingStatus.Problem,
            ["M01.defender-exclusions"] = FindingStatus.Problem,
            ["M01.smartscreen"] = FindingStatus.Problem,
            ["M01.uac"] = FindingStatus.Problem,
            ["M01.uac-prompt"] = FindingStatus.Problem,
            ["M01.firewall"] = FindingStatus.Problem,
            ["M01.wu-services"] = FindingStatus.Problem,
            ["M01.wu-auto-update"] = FindingStatus.Problem,
            ["M01.wu-server"] = FindingStatus.Problem,
            ["M01.wu-pause"] = FindingStatus.Problem,
            ["M01.wu-target-version"] = FindingStatus.Problem,
            ["M01.wu-tasks"] = FindingStatus.Warning,
            ["M01.hosts"] = FindingStatus.Problem,
            ["M01.proxy"] = FindingStatus.Problem,
            ["M01.core-services"] = FindingStatus.Problem,
            ["M01.system-apps"] = FindingStatus.Warning,
            ["M01.webview2"] = FindingStatus.Problem,
            ["M01.pagefile"] = FindingStatus.Warning,
            ["M01.dep"] = FindingStatus.Problem,
            ["M01.driver-signing"] = FindingStatus.Problem,
            ["M01.boot-timer"] = FindingStatus.Warning,
            ["M01.secure-boot"] = FindingStatus.Warning,
            ["M01.ifeo-debugger"] = FindingStatus.Problem,
            ["M01.winlogon"] = FindingStatus.Problem,
            ["M01.appinit"] = FindingStatus.Problem,
            ["M01.unsigned-startup"] = FindingStatus.Warning,
            ["M01.modified-image"] = FindingStatus.Problem,
            ["M01.activation"] = FindingStatus.Ok,
            ["M01.residual-policies"] = FindingStatus.Improvable,
        };
        foreach (var (id, status) in expected)
        {
            var finding = findings.Single(f => f.Id == id);
            Assert.True(finding.Status == status, $"{id} : {finding.Status} au lieu de {status} ({finding.Current})");
        }

        Assert.Equal(Severity.Critical, findings.Single(f => f.Id == "M01.defender-realtime").Severity);
        Assert.Equal("coupée par un réglage imposé à Windows", findings.Single(f => f.Id == "M01.defender-realtime").Current);
        Assert.EndsWith("DisableRealtimeMonitoring = 1.", findings.Single(f => f.Id == "M01.defender-realtime").Explanation, StringComparison.Ordinal);

        // L'accueil simple n'affiche que la première phrase : sans nom technique.
        Assert.Equal("Microsoft Defender est coupé par un réglage imposé à Windows.", Maus.Core.Simple.SimpleVerdict.WhyOf(findings.Single(f => f.Id == "M01.defender-realtime")));

        var updates = findings.Single(f => f.Id == "M01.wu-auto-update");
        Assert.Equal(("mises à jour automatiques bloquées", "mises à jour automatiques autorisées (aucun réglage imposé)"), (updates.Current, updates.Expected));
        Assert.Equal("coupé pour : réseau public (café, hôtel) (réglage imposé à Windows)", findings.Single(f => f.Id == "M01.firewall").Current);
        Assert.True(findings.Single(f => f.Id == "M01.defender-realtime").Fixable);
        Assert.False(findings.Single(f => f.Id == "M01.defender-tamper").Fixable);
        var exclusions = findings.Single(f => f.Id == "M01.defender-exclusions").Current!;
        Assert.Contains("powershell.exe", exclusions, StringComparison.Ordinal);
        Assert.DoesNotContain("Steam", exclusions, StringComparison.Ordinal);
        Assert.Contains("127.0.0.1", findings.Single(f => f.Id == "M01.wu-server").Current, StringComparison.Ordinal);
        Assert.Contains("3 lignes", findings.Single(f => f.Id == "M01.hosts").Current, StringComparison.Ordinal);
        Assert.Contains("Audiosrv : désactivé", findings.Single(f => f.Id == "M01.core-services").Current, StringComparison.Ordinal);
        Assert.Contains("evil.exe", findings.Single(f => f.Id == "M01.winlogon").Current, StringComparison.Ordinal);
        Assert.Contains("MsMpEng.exe", findings.Single(f => f.Id == "M01.ifeo-debugger").Current, StringComparison.Ordinal);
        Assert.Contains("Steam", findings.Single(f => f.Id == "M01.unsigned-startup").Current, StringComparison.Ordinal);
        Assert.Contains(@"Windows\Explorer\NoControlPanel", findings.Single(f => f.Id == "M01.residual-policies").Current, StringComparison.Ordinal);
        Assert.Contains("Schedule Scan", findings.Single(f => f.Id == "M01.wu-tasks").Current, StringComparison.Ordinal);
        var timer = findings.Single(f => f.Id == "M01.boot-timer").Current!;
        Assert.Contains("useplatformclock", timer, StringComparison.Ordinal);
        Assert.DoesNotContain("useplatformtick", timer, StringComparison.Ordinal);

        // Bouton « Ouvrir dans Windows » : seulement là où le conseil envoie l'utilisateur dans les Paramètres.
        var pages = new Dictionary<string, string?>
        {
            ["M01.defender-realtime"] = "ms-settings:windowsdefender",
            ["M01.defender-tamper"] = "ms-settings:windowsdefender",
            ["M01.defender-exclusions"] = "ms-settings:windowsdefender",
            ["M01.firewall"] = "ms-settings:windowsdefender",
            ["M01.wu-pause"] = "ms-settings:windowsupdate",
            ["M01.proxy"] = "ms-settings:network-proxy",
            ["M01.defender-policy"] = null,
            ["M01.uac-prompt"] = null,
            ["M01.wu-services"] = null,
            ["M01.wu-server"] = null,
            ["M01.wu-target-version"] = null,
            ["M01.wu-tasks"] = null,
            ["M01.hosts"] = null,
        };
        foreach (var (id, page) in pages)
        {
            Assert.True(findings.Single(f => f.Id == id).SettingsPage == page, $"{id} : {findings.Single(f => f.Id == id).SettingsPage} au lieu de {page}");
        }
    }

    /// <summary>Seule la valeur 1 demande de couper Defender ; la retirer efface la valeur, et une marque « voulu » posée avant tient toujours.</summary>
    [Fact]
    public async Task Defender_policy_is_a_gap_only_when_it_asks_to_turn_defender_off()
    {
        const string key = M01Pc.Policies + @"\Windows Defender";
        var pc = new M01Pc();
        Assert.Equal(FindingStatus.Ok, (await pc.RunAsync("M01.defender-policy")).Status);

        pc.Registry.Set(Hklm, key, "DisableAntiSpyware", 0);
        var on = await pc.RunAsync("M01.defender-policy");
        Assert.Equal((FindingStatus.Ok, "présente, laisse Defender allumé"), (on.Status, on.Current));
        Assert.Contains("laisser Defender allumé", on.Explanation, StringComparison.Ordinal);

        pc.Registry.Set(Hklm, key, "DisableAntiSpyware", 1);
        var off = await pc.RunAsync("M01.defender-policy");
        Assert.Equal((FindingStatus.Problem, Severity.High, "présente"), (off.Status, off.Severity, off.Current));
        Assert.DoesNotContain("laisser Defender allumé", off.Explanation, StringComparison.Ordinal);
        Assert.Equal("Cette stratégie peut servir à couper Microsoft Defender.", Maus.Core.Simple.SimpleVerdict.WhyOf(off));

        // Marques des versions précédentes : avec la valeur lue, puis avec le seul texte affiché, ou la valeur brute.
        var preferences = Maus.Core.Preferences.UserPreferences.Default;
        Assert.NotNull(preferences.Acknowledge(off, DateTimeOffset.UnixEpoch).AcknowledgementFor(off));
        foreach (var text in new[] { "présente", "1" })
        {
            var marked = preferences with { Acknowledged = [new(off.Id, text, DateTimeOffset.UnixEpoch, "fr")] };
            Assert.NotNull(marked.AcknowledgementFor(off));
        }

        var context = pc.CreateContext();
        var change = pc.Module.Plan(context, await pc.Module.DetectAsync(context, CancellationToken.None)).Single(c => c.Id == "M01.defender-policy");
        Assert.Equal((@"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender\DisableAntiSpyware", null), (change.Writes.Single().Key.Describe(), change.Writes.Single().Value));
        await Maus.Core.Tests.Fixes.RoundTrip.AssertAsync(pc.Module, context, pc.Registry);
    }

    private static readonly string[] WholeDrive = [@"C:\"];

    /// <summary>
    /// Antivirus d'une autre marque : les exclusions de Defender ne sont plus jugées, mais une liste trop large reste montrée, avec le
    /// même texte « Constaté ». Defender actif en temps réel, seul, ou à côté d'un antivirus coupé : le constat est celui de toujours.
    /// </summary>
    [Theory]
    [InlineData(266240u, false, FindingStatus.Info)]
    [InlineData(266240u, true, FindingStatus.Problem)]
    [InlineData(262144u, false, FindingStatus.Problem)]
    [InlineData(null, true, FindingStatus.Problem)]
    public async Task Broad_exclusions_are_never_hidden_and_become_information_behind_another_antivirus(uint? otherState, bool realtime, FindingStatus expected)
    {
        var pc = PcWithAntivirus(otherState, realtime);
        pc.Cim.Answer(RiskyChangesAuditModule.DefenderPreferenceQuery, CimScopes.Defender, new Dictionary<string, object?> { ["ExclusionPath"] = WholeDrive });

        var finding = await pc.RunAsync("M01.defender-exclusions");

        Assert.Equal((expected, @"1 exclusion(s) trop large(s) : C:\"), (finding.Status, finding.Current));
        Assert.Equal(expected == FindingStatus.Info, finding.Advice!.StartsWith("Elles ne servent pas tant que ESET Security protège ce PC", StringComparison.Ordinal));

        // Le conseil dit où les retirer, et le bouton y mène, dans les deux cas.
        Assert.Contains("Gérer les paramètres > Exclusions", finding.Advice, StringComparison.Ordinal);
        Assert.Equal(expected == FindingStatus.Info, finding.Advice.Contains("activez l'analyse périodique", StringComparison.Ordinal));
        Assert.Equal(RiskyChangesAuditModule.WindowsSecurityPage, finding.SettingsPage);
    }

    /// <summary>Réglages de Defender absents ou masqués : « sans objet » derrière un autre antivirus, « non lu » sinon.</summary>
    [Theory]
    [InlineData(266240u, false, FindingStatus.Info)]
    [InlineData(266240u, true, FindingStatus.Unknown)]
    [InlineData(262144u, false, FindingStatus.Unknown)]
    [InlineData(null, true, FindingStatus.Unknown)]
    public async Task Unreadable_exclusions_do_not_matter_behind_another_antivirus(uint? otherState, bool realtime, FindingStatus expected)
    {
        var pc = PcWithAntivirus(otherState, realtime);
        foreach (var hidden in new[] { false, true })
        {
            pc.Cim.Answer(RiskyChangesAuditModule.DefenderPreferenceQuery, CimScopes.Defender,
                hidden ? [new Dictionary<string, object?> { ["ExclusionPath"] = HiddenExclusions }] : Array.Empty<Dictionary<string, object?>>());

            var finding = await pc.RunAsync("M01.defender-exclusions");

            Assert.Equal(expected, finding.Status);
            Assert.Equal(expected == FindingStatus.Info ? "sans objet (ESET Security protège ce PC)" : null, finding.Current);
        }
    }

    private static readonly string[] HiddenExclusions = ["N/A: Must be an administrator to view exclusions"];

    private static M01Pc PcWithAntivirus(uint? otherState, bool realtime)
    {
        var pc = new M01Pc();
        var defender = M01Pc.Product("Windows Defender", realtime ? 397568u : 393472u);
        pc.Cim
            .Answer(M01Pc.AntivirusQuery, CimScopes.SecurityCenter2, otherState is { } state ? [defender, M01Pc.Product("ESET Security", state)] : [defender])
            .Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?> { ["RealTimeProtectionEnabled"] = realtime, ["IsTamperProtected"] = true });
        return pc;
    }

    [Fact]
    public async Task Third_party_antivirus_makes_a_passive_defender_normal()
    {
        var pc = new M01Pc();
        pc.Cim
            .Answer(M01Pc.AntivirusQuery, CimScopes.SecurityCenter2, M01Pc.Product("Windows Defender", 393472u), M01Pc.Product("ESET Security", 266240u))
            .Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?> { ["RealTimeProtectionEnabled"] = false, ["IsTamperProtected"] = false });
        pc.Services["WinDefend"] = 4;

        var findings = await pc.RunAsync();

        var realtime = findings.Single(f => f.Id == "M01.defender-realtime");
        Assert.Equal(FindingStatus.Info, realtime.Status);
        Assert.Contains("ESET", realtime.Current, StringComparison.Ordinal);
        Assert.Null(realtime.SettingsPage);
        Assert.Equal(FindingStatus.Info, findings.Single(f => f.Id == "M01.defender-tamper").Status);
        var services = findings.Single(f => f.Id == "M01.core-services");
        Assert.Equal(FindingStatus.Warning, services.Status);
        Assert.Equal(Severity.Medium, services.Severity);
    }

    [Fact]
    public async Task Inactive_third_party_antivirus_does_not_excuse_a_disabled_defender()
    {
        var pc = new M01Pc();
        pc.Cim
            .Answer(M01Pc.AntivirusQuery, CimScopes.SecurityCenter2, M01Pc.Product("Windows Defender", 397568u), M01Pc.Product("Malwarebytes", 393232u))
            .Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?> { ["RealTimeProtectionEnabled"] = false, ["IsTamperProtected"] = true });

        var realtime = await pc.RunAsync("M01.defender-realtime");

        Assert.Equal(FindingStatus.Problem, realtime.Status);
        Assert.Equal("désactivée", realtime.Current);
    }

    [Fact]
    public async Task Unreadable_defender_with_no_active_antivirus_is_critical()
    {
        var pc = new M01Pc();
        pc.Cim
            .Throw(RiskyChangesAuditModule.DefenderStatusQuery, new DataSourceUnavailableException("absent"), CimScopes.Defender)
            .Answer(M01Pc.AntivirusQuery, CimScopes.SecurityCenter2, M01Pc.Product("Windows Defender", 393472u));

        var findings = await pc.RunAsync();

        Assert.Equal(FindingStatus.Problem, findings.Single(f => f.Id == "M01.defender-realtime").Status);
        Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M01.defender-tamper").Status);
    }

    [Fact]
    public async Task Denied_defender_and_security_center_give_admin_required()
    {
        var pc = new M01Pc { Elevated = false };
        pc.Cim
            .Throw(RiskyChangesAuditModule.DefenderStatusQuery, new MausAccessDeniedException("refusé"), CimScopes.Defender)
            .Throw(RiskyChangesAuditModule.DefenderPreferenceQuery, new MausAccessDeniedException("refusé"), CimScopes.Defender)
            .Throw(M01Pc.AntivirusQuery, new MausAccessDeniedException("refusé"), CimScopes.SecurityCenter2);

        var findings = await pc.RunAsync();

        foreach (var id in new[] { "M01.defender-realtime", "M01.defender-tamper", "M01.defender-exclusions" })
        {
            var finding = findings.Single(f => f.Id == id);
            Assert.Equal(FindingStatus.Unknown, finding.Status);
            Assert.Contains("administrateur", finding.Explanation, StringComparison.Ordinal);
        }
    }

    /// <summary>Exclusions refusées ou masquées : les droits administrateur ne sont demandés que s'ils manquent.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Unreadable_exclusions_ask_for_administrator_rights_only_without_them(bool elevated, bool refused)
    {
        var pc = new M01Pc { Elevated = elevated };
        if (refused)
        {
            pc.Cim.Throw(RiskyChangesAuditModule.DefenderPreferenceQuery, new MausAccessDeniedException("refusé"), CimScopes.Defender);
        }
        else
        {
            pc.Cim.Answer(RiskyChangesAuditModule.DefenderPreferenceQuery, CimScopes.Defender, new Dictionary<string, object?>
            {
                ["ExclusionPath"] = HiddenExclusions,
            });
        }

        var finding = await pc.RunAsync("M01.defender-exclusions");

        Assert.Equal(FindingStatus.Unknown, finding.Status);
        Assert.Equal(elevated ? "Réglages de Microsoft Defender illisibles sur ce PC." : Finding.AdminRequired("a", "a").Explanation, finding.Explanation);
    }

    [Fact]
    public async Task Targeted_exclusions_are_information_only()
    {
        var pc = new M01Pc();
        pc.Cim.Answer(RiskyChangesAuditModule.DefenderPreferenceQuery, CimScopes.Defender, new Dictionary<string, object?>
        {
            ["ExclusionPath"] = GamePath,
            ["ExclusionProcess"] = ToolProcess,
        });

        var finding = await pc.RunAsync("M01.defender-exclusions");

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.StartsWith("2 exclusion(s)", finding.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Managed_pc_is_announced_first_and_organisation_settings_become_information()
    {
        var pc = new M01Pc { HardwareManaged = true };
        pc.Registry
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "UseWUServer", 1)
            .Set(Hklm, M01Pc.WuPolicy, "WUServer", "https://wsus.entreprise.local:8531")
            .Set(Hkcu, M01Pc.InternetSettings, "AutoConfigURL", "http://proxy.entreprise.local/proxy.pac")
            .Set(Hklm, M01Pc.Policies + @"\Windows\Explorer", "NoControlPanel", 1);

        var findings = await pc.RunAsync();

        Assert.Equal("M01.managed-pc", findings[0].Id);
        Assert.Equal(FindingStatus.Info, findings[0].Status);
        Assert.Equal(FindingStatus.Info, findings.Single(f => f.Id == "M01.wu-server").Status);
        Assert.Equal(FindingStatus.Info, findings.Single(f => f.Id == "M01.proxy").Status);
        Assert.Null(findings.Single(f => f.Id == "M01.proxy").SettingsPage);
        Assert.Equal(FindingStatus.Info, findings.Single(f => f.Id == "M01.residual-policies").Status);
    }

    [Fact]
    public async Task On_a_managed_pc_policies_set_by_the_organisation_are_information_but_uac_stays_judged()
    {
        var pc = new M01Pc { HardwareManaged = true };
        pc.Registry
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "NoAutoUpdate", 1)
            .Set(Hklm, M01Pc.Policies + @"\Windows\System", "EnableSmartScreen", 0)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\WindowsFirewall\DomainProfile", "EnableFirewall", 0)
            .Set(Hklm, M01Pc.UacKey, "EnableLUA", 0);

        var findings = await pc.RunAsync();

        foreach (var id in new[] { "M01.wu-auto-update", "M01.smartscreen", "M01.firewall" })
        {
            var finding = findings.Single(f => f.Id == id);
            Assert.Equal(FindingStatus.Info, finding.Status);
            Assert.False(finding.Fixable, id);
            Assert.Contains("service informatique", finding.Explanation, StringComparison.Ordinal);
        }

        // UAC coupé hors de la clé des stratégies : un programme peut aussi l'avoir fait, il reste signalé (sans correction sur un PC géré).
        Assert.Equal(FindingStatus.Problem, findings.Single(f => f.Id == "M01.uac").Status);

        // Le même PC, non géré : les mêmes valeurs sont des écarts.
        pc.HardwareManaged = false;
        var personal = await pc.RunAsync();
        Assert.Equal(FindingStatus.Problem, personal.Single(f => f.Id == "M01.wu-auto-update").Status);
        Assert.Equal(FindingStatus.Problem, personal.Single(f => f.Id == "M01.smartscreen").Status);
        Assert.Equal(FindingStatus.Warning, personal.Single(f => f.Id == "M01.firewall").Status);

        // Lot K7 : SmartScreen (Élevé) a une correction, mais non pré-cochée ; seul l'UAC, Critique, est « corrigeable » d'emblée.
        Assert.False(personal.Single(f => f.Id == "M01.smartscreen").Fixable);
        Assert.True(personal.Single(f => f.Id == "M01.uac").Fixable);
    }

    [Fact]
    public async Task On_a_managed_pc_a_firewall_profile_off_outside_policies_stays_flagged()
    {
        var pc = new M01Pc { HardwareManaged = true };
        pc.Registry.Set(Hklm, @"SOFTWARE\Policies\Microsoft\WindowsFirewall\DomainProfile", "EnableFirewall", 0);
        pc.Cim.Answer(RiskyChangesAuditModule.FirewallProfileQuery, CimScopes.StandardCimv2, M01Pc.Profile("Domain", 1), M01Pc.Profile("Private", 0), M01Pc.Profile("Public", 1));

        var finding = await pc.RunAsync("M01.firewall");
        Assert.Equal(FindingStatus.Problem, finding.Status);
        Assert.Equal("Si personne ne l'a voulu, signalez-le au service informatique qui gère ce PC.", finding.Advice);
    }

    [Fact]
    public async Task Unmanaged_pc_with_wsus_leftovers_is_flagged()
    {
        var pc = new M01Pc { HardwareManaged = false };
        pc.Registry
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "UseWUServer", 1)
            .Set(Hklm, M01Pc.WuPolicy, "WUServer", "http://127.0.0.1");

        var findings = await pc.RunAsync();

        Assert.DoesNotContain(findings, f => f.Id == "M01.managed-pc");
        Assert.Equal(FindingStatus.Problem, findings.Single(f => f.Id == "M01.wu-server").Status);
    }

    /// <summary>PC géré : une adresse vide, ou celle de ce PC, n'est pas le serveur que choisirait une organisation.</summary>
    [Theory]
    [InlineData("http://127.0.0.1", 1, FindingStatus.Problem)]
    [InlineData("https://localhost:8531", 1, FindingStatus.Problem)]
    [InlineData("LOCALHOST:8530", 1, FindingStatus.Problem)]
    [InlineData("http://[::1]:8530", 1, FindingStatus.Problem)]
    [InlineData("::1", 1, FindingStatus.Problem)]
    [InlineData("0.0.0.0", 1, FindingStatus.Problem)]
    [InlineData(" ", 1, FindingStatus.Problem)]
    [InlineData(null, 1, FindingStatus.Problem)]
    [InlineData("http://", 1, FindingStatus.Problem)]
    [InlineData("HTTPS://", 1, FindingStatus.Problem)]
    [InlineData("http://:8530", 1, FindingStatus.Problem)]
    [InlineData("http://:8530/", 1, FindingStatus.Problem)]
    [InlineData(":8530", 1, FindingStatus.Problem)]
    [InlineData("http://", null, FindingStatus.Warning)]
    [InlineData("http://127.0.0.1", null, FindingStatus.Warning)]
    [InlineData("https://wsus.entreprise.local:8531", 1, FindingStatus.Info)]
    [InlineData("http://10.0.0.5:8530", 1, FindingStatus.Info)]
    [InlineData("wsus:8530", 1, FindingStatus.Info)]
    [InlineData("http://[2001:db8::5]:8530", 1, FindingStatus.Info)]
    [InlineData("http://localhost.entreprise.local", 1, FindingStatus.Info)]
    [InlineData("https://wsus.entreprise.local:8531", null, FindingStatus.Info)]
    public async Task On_a_managed_pc_only_a_real_update_server_is_the_choice_of_the_organisation(string? server, int? useServer, FindingStatus expected)
    {
        var pc = new M01Pc { HardwareManaged = true };
        if (server is not null)
        {
            pc.Registry.Set(Hklm, M01Pc.WuPolicy, "WUServer", server);
        }

        if (useServer is not null)
        {
            pc.Registry.Set(Hklm, M01Pc.WuPolicy + @"\AU", "UseWUServer", useServer.Value);
        }

        var audit = pc.CreateContext();
        var findings = await pc.Module.DetectAsync(audit, CancellationToken.None);
        var finding = findings.Single(f => f.Id == "M01.wu-server");

        Assert.Equal(expected, finding.Status);
        Assert.False(finding.Fixable);
        Assert.DoesNotContain(pc.Module.Plan(audit, findings), c => c.Id == "M01.wu-server");
        Assert.Equal(expected != FindingStatus.Info, finding.Advice?.StartsWith("Voyez avec votre service informatique", StringComparison.Ordinal) == true);
        Assert.Equal(expected == FindingStatus.Info, finding.Explanation.Contains("est normal : il est choisi", StringComparison.Ordinal));
        Assert.DoesNotContain("MAUS peut", finding.Advice ?? string.Empty, StringComparison.Ordinal);

        // Le même PC, non géré : le même verdict et le même texte « Constaté ».
        if (expected != FindingStatus.Info)
        {
            pc.HardwareManaged = false;
            var personal = await pc.RunAsync("M01.wu-server");
            Assert.Equal((finding.Status, finding.Current), (personal.Status, personal.Current));
        }
    }

    [Theory]
    [InlineData("2026-10-04T10:00:00Z", null, FindingStatus.Info)]
    [InlineData("2027-06-01T10:00:00Z", null, FindingStatus.Problem)]
    [InlineData("2026-01-01T10:00:00Z", null, FindingStatus.Ok)]
    [InlineData("pas une date", null, FindingStatus.Unknown)]
    [InlineData(null, 7300, FindingStatus.Warning)]
    [InlineData(null, 35, FindingStatus.Ok)]
    public async Task Update_pause_is_judged_against_the_five_week_limit(string? expiry, int? maxDays, FindingStatus status)
    {
        var pc = new M01Pc();
        if (expiry is not null)
        {
            pc.Registry.Set(Hklm, M01Pc.UxSettings, "PauseUpdatesExpiryTime", expiry);
        }

        if (maxDays is not null)
        {
            pc.Registry.Set(Hklm, M01Pc.UxSettings, "FlightSettingsMaxPauseDays", maxDays.Value);
        }

        var finding = await pc.RunAsync("M01.wu-pause");

        Assert.Equal(status, finding.Status);
        if (status == FindingStatus.Info)
        {
            // Date courte de la langue de MAUS (français par défaut dans les tests).
            Assert.Equal("en pause jusqu'au 04/10/2026", finding.Current);
        }

        // Pause en cours ou allongée : « Reprendre les mises à jour » se trouve dans Paramètres > Windows Update.
        Assert.Equal(status is FindingStatus.Info or FindingStatus.Problem or FindingStatus.Warning ? "ms-settings:windowsupdate" : null, finding.SettingsPage);
    }

    /// <summary>Une date de fin illisible compte même à côté d'une date passée ; une pause en cours, elle, se lit et se dit.</summary>
    [Theory]
    [InlineData("2026-01-01T10:00:00Z", FindingStatus.Unknown, "Date de fin de pause illisible : pas une date")]
    [InlineData("2026-10-04T10:00:00Z", FindingStatus.Info, "en pause jusqu'au 04/10/2026")]
    public async Task An_unreadable_pause_end_beside_another_one_is_not_forgotten(string other, FindingStatus status, string said)
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, M01Pc.UxSettings, "PauseUpdatesExpiryTime", other);
        pc.Registry.Set(Hklm, M01Pc.UxSettings, "PauseQualityUpdatesEndTime", "pas une date");

        var finding = await pc.RunAsync("M01.wu-pause");

        Assert.Equal(status, finding.Status);
        Assert.Contains(said, $"{finding.Current} {finding.Explanation}", StringComparison.Ordinal);
    }

    /// <summary>
    /// Cinq semaines au plus : information. Jusqu'à six mois : orange. Au-delà : rouge. La durée va du début à la fin de la pause, ou part de
    /// maintenant (24/09/2026 à 10 h UTC) si le début manque, ne se lit pas ou n'est pas encore arrivé. Une durée permise plus longue ne rend jamais rouge.
    /// </summary>
    [Theory]
    [InlineData("2026-09-20T10:00:00Z", "2026-10-25T10:00:00Z", null, FindingStatus.Info)]
    [InlineData("2026-09-20T10:00:00Z", "2026-10-25T11:00:00Z", null, FindingStatus.Info)]
    [InlineData("2026-09-20T10:00:00Z", "2026-10-26T10:00:00Z", null, FindingStatus.Warning)]
    [InlineData("2026-09-20T10:00:00Z", "2027-03-22T10:00:00Z", null, FindingStatus.Warning)]
    [InlineData("2026-09-20T10:00:00Z", "2027-03-23T10:00:00Z", null, FindingStatus.Problem)]
    [InlineData("2026-01-10T10:00:00Z", "2026-09-30T10:00:00Z", null, FindingStatus.Problem)]
    [InlineData(null, "2026-10-29T10:00:00Z", null, FindingStatus.Info)]
    [InlineData(null, "2026-10-30T10:00:00Z", null, FindingStatus.Warning)]
    [InlineData("pas une date", "2027-03-26T10:00:00Z", null, FindingStatus.Warning)]
    [InlineData("pas une date", "2027-03-27T10:00:00Z", null, FindingStatus.Problem)]
    [InlineData("2026-12-01T10:00:00Z", "2027-05-01T10:00:00Z", null, FindingStatus.Problem)]
    [InlineData("2026-09-20T10:00:00Z", "2099-12-31T00:00:00Z", null, FindingStatus.Problem)]
    [InlineData(null, "3000-01-01T00:00:00Z", null, FindingStatus.Problem)]
    [InlineData("2026-09-20T10:00:00Z", "2026-11-20T10:00:00Z", 7300, FindingStatus.Warning)]
    [InlineData("2026-09-20T10:00:00Z", "2099-12-31T00:00:00Z", 7300, FindingStatus.Problem)]
    public async Task The_length_of_a_pause_decides_how_firmly_maus_speaks(string? start, string end, int? maxDays, FindingStatus status)
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, M01Pc.UxSettings, "PauseQualityUpdatesEndTime", end);
        if (start is not null)
        {
            pc.Registry.Set(Hklm, M01Pc.UxSettings, "PauseQualityUpdatesStartTime", start);
        }

        if (maxDays is { } days)
        {
            pc.Registry.Set(Hklm, M01Pc.UxSettings, "FlightSettingsMaxPauseDays", days);
        }

        var context = pc.CreateContext();
        var findings = await pc.Module.DetectAsync(context, CancellationToken.None);
        var pause = findings.Single(f => f.Id == "M01.wu-pause");

        Assert.Equal(status, pause.Status);
        Assert.StartsWith(maxDays is null ? "en pause jusqu'au " : "durée maximale de pause portée à 7300 jours", pause.Current, StringComparison.Ordinal);
        Assert.Equal(status == FindingStatus.Problem, pause.Explanation.StartsWith("Cette pause dépasse six mois, et ce n'est vraiment pas prudent", StringComparison.Ordinal));
        Assert.Equal(status == FindingStatus.Problem, pause.Advice!.StartsWith("Reprenez les mises à jour maintenant", StringComparison.Ordinal));
        Assert.Equal(status == FindingStatus.Warning, pause.Explanation.StartsWith("Ce n'est pas grave en soi, mais cette pause dépasse 5 semaines", StringComparison.Ordinal));

        // La correction existe dès que la pause est signalée, jamais cochée d'avance.
        var change = pc.Module.Plan(context, findings).SingleOrDefault(c => c.Id == "M01.wu-pause");
        Assert.Equal(status == FindingStatus.Info, change is null);
        Assert.NotEqual(true, change?.Recommended);

        // Le Module 3 lit les mêmes valeurs : même couleur, même raison, et le sujet ne compte qu'une fois.
        var automatic = (await M03Updates.WindowsUpdateModuleTests.Detect(registry: pc.Registry, now: pc.Now)).Single(f => f.Id == "M03.automatic-updates");
        Assert.Equal((pause.Status, pause.Severity), (automatic.Status, automatic.Severity));
        Assert.Equal(pause.SettingsPage, automatic.SettingsPage);
        if (status == FindingStatus.Info)
        {
            Assert.Equal((pause.Explanation, pause.Advice), (automatic.Explanation, automatic.Advice));
        }
        else
        {
            Assert.Equal(Maus.Core.Simple.SimpleVerdict.WhyOf(pause), Maus.Core.Simple.SimpleVerdict.WhyOf(automatic));
        }

        var score = Maus.Core.Reporting.HealthScore.Compute([new("M01", "Audit", [pause], TimeSpan.Zero), new("M03", "Mises à jour", [automatic], TimeSpan.Zero)]);
        Assert.Equal(Maus.Core.Reporting.HealthScore.Compute([new("M01", "Audit", [pause], TimeSpan.Zero)]), score);
        Assert.Equal(status == FindingStatus.Info, score == 100);
    }

    /// <summary>PC géré : rouge dès que la pause ou la durée permise dépasse cinq semaines, avec les mêmes mots qu'avant.</summary>
    [Theory]
    [InlineData("2026-10-20T10:00:00Z", null, FindingStatus.Info)]
    [InlineData("2026-11-20T10:00:00Z", null, FindingStatus.Problem)]
    [InlineData("2099-12-31T00:00:00Z", null, FindingStatus.Problem)]
    [InlineData(null, 7300, FindingStatus.Problem)]
    public async Task On_a_managed_pc_the_pause_keeps_its_own_rule(string? end, int? maxDays, FindingStatus status)
    {
        var pc = new M01Pc { HardwareManaged = true };
        if (end is not null)
        {
            pc.Registry.Set(Hklm, M01Pc.UxSettings, "PauseUpdatesStartTime", "2026-01-10T10:00:00Z").Set(Hklm, M01Pc.UxSettings, "PauseUpdatesExpiryTime", end);
        }

        if (maxDays is { } days)
        {
            pc.Registry.Set(Hklm, M01Pc.UxSettings, "FlightSettingsMaxPauseDays", days);
        }

        var finding = await pc.RunAsync("M01.wu-pause");

        Assert.Equal(status, finding.Status);
        Assert.DoesNotContain("Cette pause", finding.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("maintenant", finding.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Residual_update_server_values_without_activation_are_a_warning()
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, M01Pc.WuPolicy, "DoNotConnectToWindowsUpdateInternetLocations", 1);

        var audit = pc.CreateContext();
        var findings = await pc.Module.DetectAsync(audit, CancellationToken.None);
        var finding = findings.Single(f => f.Id == "M01.wu-server");

        Assert.Equal(FindingStatus.Warning, finding.Status);

        // Lot K7 : la correction reste proposée, non pré-cochée (écart Moyen) ; le constat n'est donc pas « corrigeable » d'emblée.
        Assert.False(finding.Fixable);
        Assert.False(pc.Module.Plan(audit, findings).Single(c => c.Id == "M01.wu-server").Recommended);

        // Le conseil ne parle d'un serveur imposé que s'il l'est.
        Assert.StartsWith("Retirer ces restes d'un ancien réglage", finding.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("serveur imposé", finding.Advice, StringComparison.Ordinal);
        pc.Registry.Set(Hklm, M01Pc.WuPolicy + @"\AU", "UseWUServer", 1);
        Assert.StartsWith("Retirer ce serveur imposé", (await pc.RunAsync("M01.wu-server")).Advice, StringComparison.Ordinal);
    }

    /// <summary>
    /// Durée de pause allongée : « Reprendre les mises à jour » seulement si une pause de plus de cinq semaines est en cours. Pour une pause plus
    /// courte (ici dix jours), le Module 3 dit que Windows reprendra seul : le conseil ne parle alors que de la durée permise. Un PC géré garde sa règle.
    /// </summary>
    [Theory]
    [InlineData(null, false, false)]
    [InlineData("2026-01-01T10:00:00Z", false, false)]
    [InlineData("pas une date", false, false)]
    [InlineData("2026-10-04T10:00:00Z", false, false)]
    [InlineData("2026-12-04T10:00:00Z", false, true)]
    [InlineData("2026-10-04T10:00:00Z", true, true)]
    public async Task With_a_longer_limit_the_advice_speaks_of_resuming_only_a_long_pause(string? expiry, bool managed, bool resume)
    {
        var pc = new M01Pc { HardwareManaged = managed };
        pc.Registry.Set(Hklm, M01Pc.UxSettings, "FlightSettingsMaxPauseDays", 7300);
        if (expiry is not null)
        {
            pc.Registry.Set(Hklm, M01Pc.UxSettings, "PauseUpdatesExpiryTime", expiry);
        }

        var finding = await pc.RunAsync("M01.wu-pause");

        Assert.Equal((managed ? FindingStatus.Problem : FindingStatus.Warning, "durée maximale de pause portée à 7300 jours"), (finding.Status, finding.Current));
        Assert.StartsWith(resume ? "Reprendre les mises à jour" : "Remettre la durée de pause prévue par Windows", finding.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Inactive_target_version_values_are_an_optimisation()
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersionInfo", "24H2");

        var finding = await pc.RunAsync("M01.wu-target-version");

        Assert.Equal(FindingStatus.Improvable, finding.Status);
        Assert.Contains("24H2", finding.Current, StringComparison.Ordinal);
        Assert.Contains("60 jours après, si le PC est compatible", finding.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_tasks_all_disabled_or_unreadable()
    {
        var disabled = new M01Pc();
        disabled.SetUpdateTasks(("Report policies", false), ("USO_UxBroker", false));
        Assert.Equal(FindingStatus.Warning, (await disabled.RunAsync("M01.wu-tasks")).Status);

        var elevatedEmpty = new M01Pc();
        elevatedEmpty.SetUpdateTasks();
        elevatedEmpty.Cim.Answer(RiskyChangesAuditModule.AllTasksQuery, CimScopes.TaskScheduler, new Dictionary<string, object?> { ["TaskName"] = "ScheduledDefrag" });
        Assert.Equal((FindingStatus.Warning, "aucune tâche trouvée"), await StateAsync(elevatedEmpty));

        // Aucune tâche nulle part : Windows n'a pas répondu, rien ne dit que ce dossier est vide.
        var silent = new M01Pc();
        silent.SetUpdateTasks();
        Assert.Equal((FindingStatus.Unknown, null), await StateAsync(silent));

        var denied = new M01Pc();
        denied.Cim.Throw(RiskyChangesAuditModule.UpdateTasksQuery, new MausAccessDeniedException("refusé"), CimScopes.TaskScheduler);
        Assert.Equal(FindingStatus.Unknown, (await denied.RunAsync("M01.wu-tasks")).Status);

        var missing = new M01Pc();
        missing.Cim.Throw(RiskyChangesAuditModule.UpdateTasksQuery, new DataSourceUnavailableException("absent"), CimScopes.TaskScheduler);
        Assert.Equal(FindingStatus.Unknown, (await missing.RunAsync("M01.wu-tasks")).Status);
    }

    private static async Task<(FindingStatus Status, string? Current)> StateAsync(M01Pc pc)
    {
        var finding = await pc.RunAsync("M01.wu-tasks");
        return (finding.Status, finding.Current);
    }

    /// <summary>Sans droits, la liste peut être partielle : seule une tâche de recherche lue désactivée permet de conclure.</summary>
    [Fact]
    public async Task Update_tasks_read_without_rights_are_never_called_good()
    {
        var active = new M01Pc { Elevated = false };
        Assert.Equal((FindingStatus.Unknown, null), await StateAsync(active));

        var others = new M01Pc { Elevated = false };
        others.SetUpdateTasks(("Report policies", false));
        Assert.Equal((FindingStatus.Unknown, null), await StateAsync(others));

        var scan = new M01Pc { Elevated = false };
        scan.SetUpdateTasks(("Schedule Scan", false), ("USO_UxBroker", true));
        Assert.Equal((FindingStatus.Warning, "désactivée(s) : Schedule Scan"), await StateAsync(scan));
        Assert.Null((await scan.RunAsync("M01.wu-tasks")).FormerCurrent);
    }

    /// <summary>« Toutes désactivées » demande la liste entière, donc les droits ; une marque « voulu » posée sur ce texte vaut toujours.</summary>
    [Theory]
    [InlineData(true, "1 tâche(s), toutes désactivées", null)]
    [InlineData(false, "désactivée(s) : Schedule Scan", "1 tâche(s), toutes désactivées")]
    public async Task All_update_tasks_are_called_disabled_only_with_rights(bool elevated, string current, string? former)
    {
        var pc = new M01Pc { Elevated = elevated };
        pc.SetUpdateTasks(("Schedule Scan", false));

        var finding = await pc.RunAsync("M01.wu-tasks");

        Assert.Equal((FindingStatus.Warning, current, former), (finding.Status, finding.Current, finding.FormerCurrent));
        var marked = UserPreferences.Default.Acknowledge(finding with { Current = "1 tâche(s), toutes désactivées", FormerCurrent = null }, DateTimeOffset.UnixEpoch);
        Assert.NotNull(marked.AcknowledgementFor(finding));
    }

    [Fact]
    public async Task Firewall_nuances()
    {
        var domainOnly = new M01Pc();
        domainOnly.Cim.Answer(RiskyChangesAuditModule.FirewallProfileQuery, CimScopes.StandardCimv2, M01Pc.Profile("Domain", 0), M01Pc.Profile("Private", 1), M01Pc.Profile("Public", 2));
        var finding = await domainOnly.RunAsync("M01.firewall");
        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.Contains("domaine", finding.Current, StringComparison.Ordinal);

        var thirdParty = new M01Pc();
        thirdParty.Cim
            .Answer(RiskyChangesAuditModule.FirewallProfileQuery, CimScopes.StandardCimv2, M01Pc.Profile("Domain", 0), M01Pc.Profile("Private", 0), M01Pc.Profile("Public", 0))
            .Answer(M01Pc.FirewallProductQuery, CimScopes.SecurityCenter2, M01Pc.Product("Norton Firewall", 266256u));
        Assert.Equal(FindingStatus.Info, (await thirdParty.RunAsync("M01.firewall")).Status);

        var unreadable = new M01Pc();
        unreadable.Cim.Throw(RiskyChangesAuditModule.FirewallProfileQuery, new MausAccessDeniedException("refusé"), CimScopes.StandardCimv2);
        Assert.Equal(FindingStatus.Unknown, (await unreadable.RunAsync("M01.firewall")).Status);

        var policy = new M01Pc();
        policy.Cim.Throw(RiskyChangesAuditModule.FirewallProfileQuery, new MausAccessDeniedException("refusé"), CimScopes.StandardCimv2);
        policy.Registry.Set(Hklm, @"SOFTWARE\Policies\Microsoft\WindowsFirewall\StandardProfile", "EnableFirewall", 0);
        var byPolicy = await policy.RunAsync("M01.firewall");
        Assert.Equal(FindingStatus.Problem, byPolicy.Status);
        Assert.Contains("réglage imposé", byPolicy.Current, StringComparison.Ordinal);
        Assert.Contains("EnableFirewall = 0", byPolicy.Explanation, StringComparison.Ordinal);
    }

    /// <summary>
    /// Une stratégie qui allume le pare-feu l'emporte sur le réglage local (Firewall CSP) ; tout autre réseau coupé reste signalé.
    /// « + » : allumé par la stratégie, « - » : coupé par la stratégie, « = » : clé présente sans EnableFirewall.
    /// </summary>
    [Theory]
    [InlineData("Public", "PublicProfile+", null)]
    [InlineData("Domain Private Public", "DomainProfile+ PrivateProfile+ PublicProfile+", null)]
    [InlineData("Private Public", "PublicProfile+", "coupé pour : réseau privé (maison)")]
    [InlineData("Domain", "PublicProfile+", "coupé pour : réseau d'entreprise (domaine)")]
    [InlineData("Public", "PublicProfile-", "coupé pour : réseau public (café, hôtel) (réglage imposé à Windows)")]
    [InlineData("", "PublicProfile-", "coupé pour : réseau public (café, hôtel) (réglage imposé à Windows)")]
    [InlineData("Private", "PrivateProfile+ StandardProfile-", "coupé pour : réseau privé (maison) (réglage imposé à Windows)")] // Prudence voulue : une ancienne clé à 0 garde l'alerte, même quand Windows l'ignore.
    [InlineData("", "PrivateProfile+ StandardProfile-", "coupé pour : réseau privé (maison) (réglage imposé à Windows)")] // De même, réglage local allumé.
    [InlineData("Private", "PrivateProfile- StandardProfile+", "coupé pour : réseau privé (maison) (réglage imposé à Windows)")]
    [InlineData("Private Public", "StandardProfile+", null)] // Ancienne clé seule : elle vaut pour les réseaux privé et public.
    [InlineData("Domain", "StandardProfile+", "coupé pour : réseau d'entreprise (domaine)")]
    [InlineData("Private", "StandardProfile+ PublicProfile+", "coupé pour : réseau privé (maison)")] // Ancienne clé ignorée par Windows.
    [InlineData("Public", "StandardProfile+ PrivateProfile=", "coupé pour : réseau public (café, hôtel)")]
    [InlineData("", "StandardProfile-", "coupé pour : réseau privé (maison), réseau public (café, hôtel) (réglage imposé à Windows)")] // Ancienne clé seule : elle coupe les réseaux privé et public.
    [InlineData("Public", "StandardProfile-", "coupé pour : réseau privé (maison), réseau public (café, hôtel) (réglage imposé à Windows)")]
    [InlineData("Domain", "StandardProfile-", "coupé pour : réseau d'entreprise (domaine), réseau privé (maison), réseau public (café, hôtel) (réglage imposé à Windows)")]
    [InlineData("", "StandardProfile- PublicProfile=", "coupé pour : réseau privé (maison) (réglage imposé à Windows)")] // Une clé d'un des deux réseaux existe : Windows ignore l'ancienne, le doute garde l'alerte.
    public async Task A_policy_that_turns_the_firewall_on_wins_over_the_local_setting(string offLocally, string policies, string? expected)
    {
        var pc = FirewallPc(offLocally, policies);

        var findings = await pc.RunAsync();
        var finding = findings.Single(f => f.Id == "M01.firewall");

        Assert.Equal(expected ?? "activé pour tous les réseaux", finding.Current);
        Assert.Equal(expected is null, finding.Status == FindingStatus.Ok);

        // La correction ne retire que les stratégies qui coupent le pare-feu, jamais celles qui l'allument.
        var removed = pc.Module.Plan(pc.CreateContext(), findings).Where(c => c.Id == "M01.firewall").SelectMany(c => c.Writes).Select(w => w.Key.Path!.Split('\\')[^1]);
        Assert.Equal(policies.Split(' ').Where(p => p.EndsWith('-')).Select(p => p[..^1]), removed);
    }

    /// <summary>L'effet des stratégies n'est pas garanti sur Windows Famille, ni connu si l'édition est illisible : l'alerte reste.</summary>
    [Theory]
    [InlineData("Core")]
    [InlineData("CoreSingleLanguage")]
    [InlineData("")]
    public async Task On_windows_home_a_firewall_off_locally_stays_flagged_despite_a_policy(string edition)
    {
        var pc = FirewallPc("Public", "PublicProfile+");
        pc.Windows = pc.Windows with { EditionId = edition };

        var finding = await pc.RunAsync("M01.firewall");

        Assert.Equal(FindingStatus.Problem, finding.Status);
        Assert.Equal("coupé pour : réseau public (café, hôtel)", finding.Current);
    }

    /// <summary>Réglage local illisible : une stratégie qui allume le pare-feu d'un réseau ne suffit pas à dire « conforme ».</summary>
    [Fact]
    public async Task An_unreadable_firewall_stays_unknown_despite_a_policy()
    {
        var pc = FirewallPc(string.Empty, "PublicProfile+");
        pc.Cim.Throw(RiskyChangesAuditModule.FirewallProfileQuery, new MausAccessDeniedException("refusé"), CimScopes.StandardCimv2);

        Assert.Equal(FindingStatus.Unknown, (await pc.RunAsync("M01.firewall")).Status);
    }

    private static M01Pc FirewallPc(string offLocally, string policies)
    {
        var pc = new M01Pc();
        Dictionary<string, object?> Local(string name) => M01Pc.Profile(name, (ushort)(offLocally.Contains(name, StringComparison.Ordinal) ? 0 : 1));
        pc.Cim.Answer(RiskyChangesAuditModule.FirewallProfileQuery, CimScopes.StandardCimv2, Local("Domain"), Local("Private"), Local("Public"));
        foreach (var policy in policies.Split(' '))
        {
            var path = @"SOFTWARE\Policies\Microsoft\WindowsFirewall\" + policy[..^1];
            pc.Registry.EnsureKey(Hklm, path);
            if (policy[^1] != '=')
            {
                pc.Registry.Set(Hklm, path, "EnableFirewall", policy[^1] == '+' ? 1 : 0);
            }
        }

        return pc;
    }

    [Fact]
    public async Task Uac_prompt_without_secure_desktop_is_a_warning()
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, M01Pc.UacKey, "PromptOnSecureDesktop", 0);

        var finding = await pc.RunAsync("M01.uac-prompt");

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.Equal(Severity.Medium, finding.Severity);
    }

    /// <summary>
    /// Protection administrateur choisie (2) : l'ancien réglage ne décide plus après un redémarrage. L'écart devient une information, sans
    /// correction et sans vert. Mode classique (1), UAC coupé ou réglages par défaut : rien ne change.
    /// </summary>
    [Theory]
    [InlineData(2, 1, 0, 1, FindingStatus.Info)]
    [InlineData(2, 1, 5, 0, FindingStatus.Info)]
    [InlineData(2, null, 0, 1, FindingStatus.Info)]
    [InlineData(2, 0, 0, 1, FindingStatus.Problem)]
    [InlineData(1, 1, 0, 1, FindingStatus.Problem)]
    [InlineData(null, 1, 0, 1, FindingStatus.Problem)]
    [InlineData(2, 1, 5, 1, FindingStatus.Ok)]
    public async Task Administrator_protection_turns_an_old_uac_setting_into_information(int? mode, int? lua, int consent, int desktop, FindingStatus expected)
    {
        var pc = new M01Pc { Windows = new WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 9278) };
        pc.Registry
            .Set(Hklm, M01Pc.UacKey, "ConsentPromptBehaviorAdmin", consent)
            .Set(Hklm, M01Pc.UacKey, "PromptOnSecureDesktop", desktop)
            .Set(Hklm, M01Pc.UacKey, "TypeOfAdminApprovalMode", mode)
            .Set(Hklm, M01Pc.UacKey, "EnableLUA", lua);

        var context = pc.CreateContext();
        var findings = await pc.Module.DetectAsync(context, CancellationToken.None);
        var finding = findings.Single(f => f.Id == "M01.uac-prompt");

        Assert.Equal(expected, finding.Status);
        Assert.Equal(expected == FindingStatus.Info, finding.Current == "Protection de l'administrateur choisie");
        Assert.Equal(expected == FindingStatus.Problem, pc.Module.Plan(context, findings).Any(c => c.Id == "M01.uac-prompt"));
        if (expected == FindingStatus.Info)
        {
            Assert.Contains("ne prend effet qu'après un redémarrage", finding.Explanation, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Une version de Windows qui n'a pas la Protection administrateur ne tient pas compte de ce choix : l'écart et sa correction restent.
    /// </summary>
    [Theory]
    [InlineData(22631, 9999, false)]
    [InlineData(26100, 9277, false)]
    [InlineData(26100, 9278, true)]
    [InlineData(26200, 9277, false)]
    [InlineData(26200, 9278, true)]
    [InlineData(26300, 9457, true)]
    [InlineData(28000, 3085, false)]
    [InlineData(28000, 3086, true)]
    [InlineData(28100, 1, true)]
    public async Task Administrator_protection_only_counts_on_a_windows_version_that_has_it(int build, int revision, bool available)
    {
        var pc = new M01Pc { Windows = new WindowsInfo("Windows 11 Pro", "Professional", "essai", build, revision) };
        pc.Registry
            .Set(Hklm, M01Pc.UacKey, "ConsentPromptBehaviorAdmin", 0)
            .Set(Hklm, M01Pc.UacKey, "TypeOfAdminApprovalMode", 2);

        var context = pc.CreateContext();
        var findings = await pc.Module.DetectAsync(context, CancellationToken.None);

        Assert.Equal(available ? FindingStatus.Info : FindingStatus.Problem, findings.Single(f => f.Id == "M01.uac-prompt").Status);
        Assert.Equal(!available, pc.Module.Plan(context, findings).Any(c => c.Id == "M01.uac-prompt"));
    }

    /// <summary>UAC coupé : la carte de la demande ne dit pas qu'elle s'affiche encore, et l'écart n'est signalé qu'une fois.</summary>
    [Fact]
    public async Task Uac_prompt_is_never_said_shown_while_uac_is_off()
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, M01Pc.UacKey, "EnableLUA", 0);
        var context = pc.CreateContext();

        var findings = await pc.Module.DetectAsync(context, CancellationToken.None);
        var uac = findings.Single(f => f.Id == "M01.uac");
        var prompt = findings.Single(f => f.Id == "M01.uac-prompt");
        Assert.Equal(FindingStatus.Problem, uac.Status);
        Assert.Equal(FindingStatus.Info, prompt.Status);
        Assert.Equal("élévation sans aucune demande", prompt.Current);
        Assert.StartsWith(prompt.Explanation, uac.Explanation, StringComparison.Ordinal);

        var (plan, _) = await Maus.Core.Tests.Fixes.RoundTrip.AssertAsync(pc.Module, context, pc.Registry);
        Assert.Equal("M01.uac", Assert.Single(plan).Id);
        pc.Registry.Set(Hklm, M01Pc.UacKey, "EnableLUA", 1);
        Assert.Equal(FindingStatus.Ok, (await pc.RunAsync("M01.uac-prompt")).Status);

        // Demande coupée elle aussi : elle reste un écart à part entière.
        pc.Registry.Set(Hklm, M01Pc.UacKey, "EnableLUA", 0).Set(Hklm, M01Pc.UacKey, "ConsentPromptBehaviorAdmin", 0);
        Assert.Equal(FindingStatus.Problem, (await pc.RunAsync("M01.uac-prompt")).Status);

        // Bureau sécurisé coupé lui aussi : l'écart et son texte « Constaté » restent, l'explication ne parle plus d'une fenêtre qui s'affiche.
        pc.Registry.Set(Hklm, M01Pc.UacKey, "ConsentPromptBehaviorAdmin", 5).Set(Hklm, M01Pc.UacKey, "PromptOnSecureDesktop", 0);
        var desktopOff = await pc.RunAsync("M01.uac-prompt");
        Assert.Equal(FindingStatus.Warning, desktopOff.Status);
        Assert.Equal("confirmation pour les programmes (défaut) ; bureau sécurisé : non", desktopOff.Current);
        Assert.StartsWith(prompt.Explanation!, desktopOff.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("s'affiche sans assombrir", desktopOff.Explanation, StringComparison.Ordinal);

        pc.Registry.Set(Hklm, M01Pc.UacKey, "EnableLUA", 1);
        Assert.StartsWith("La fenêtre de confirmation s'affiche sans assombrir l'écran", (await pc.RunAsync("M01.uac-prompt")).Explanation, StringComparison.Ordinal);
    }

    /// <summary>Les applications sont celles du compte qui fait tourner MAUS : le constat ne juge pas la personne sur un autre compte.</summary>
    [Theory]
    [InlineData(true, FindingStatus.Ok)]
    [InlineData(false, FindingStatus.Warning)]
    public async Task System_apps_of_another_account_are_not_judged(bool store, FindingStatus status)
    {
        var pc = new M01Pc();
        if (!store)
        {
            pc.Packages.Packages.RemoveAll(p => p.Name == "Microsoft.WindowsStore");
        }

        var finding = await pc.RunAsync("M01.system-apps");
        Assert.Equal(status, finding.Status);
        Assert.True(finding.ReadInProfile);

        var result = new ModuleResult("M01", "t", [finding], TimeSpan.Zero);
        var aside = Assert.Single(Assert.Single(Maus.Core.Fixes.FixEngine.SetAsideProfileOfAnotherAccount([result], [])).Findings);
        Assert.Equal(FindingStatus.Unknown, aside.Status);
        Assert.Null(aside.Current);
    }

    [Fact]
    public async Task Service_start_types_only_flag_disabled_or_missing_services()
    {
        var search = new M01Pc();
        search.Services["WSearch"] = 4;
        search.Services["TrustedInstaller"] = 2;
        search.Services.Remove("UCPD");
        var core = await search.RunAsync("M01.core-services");
        Assert.Equal(FindingStatus.Warning, core.Status);
        Assert.Equal("WSearch : désactivé", core.Current);

        var missing = new M01Pc();
        missing.Services.Remove("TrustedInstaller");
        Assert.Equal(FindingStatus.Problem, (await missing.RunAsync("M01.core-services")).Status);

        var denied = new M01Pc();
        foreach (var name in new[] { "wuauserv", "UsoSvc", "WaaSMedicSvc", "BITS" })
        {
            denied.Registry.Deny(Hklm, @"SYSTEM\CurrentControlSet\Services\" + name);
        }

        Assert.Equal(FindingStatus.Unknown, (await denied.RunAsync("M01.wu-services")).Status);
    }

    [Fact]
    public async Task Page_file_settings()
    {
        var manual = new M01Pc();
        manual.Cim
            .Answer(M01Pc.ComputerSystemQuery, new Dictionary<string, object?> { ["AutomaticManagedPagefile"] = false })
            .Answer(M01Pc.PageFileQuery, new Dictionary<string, object?> { ["Name"] = @"C:\pagefile.sys", ["InitialSize"] = 4096u, ["MaximumSize"] = 8192u });
        var finding = await manual.RunAsync("M01.pagefile");
        Assert.Equal(FindingStatus.Improvable, finding.Status);
        Assert.Contains("4096 à 8192 Mo", finding.Current, StringComparison.Ordinal);

        var tiny = new M01Pc();
        tiny.Cim
            .Answer(M01Pc.ComputerSystemQuery, new Dictionary<string, object?> { ["AutomaticManagedPagefile"] = false })
            .Answer(M01Pc.PageFileQuery, new Dictionary<string, object?> { ["Name"] = @"C:\pagefile.sys", ["InitialSize"] = 16u, ["MaximumSize"] = 256u });
        Assert.Equal(FindingStatus.Warning, (await tiny.RunAsync("M01.pagefile")).Status);

        var systemSized = new M01Pc();
        systemSized.Cim
            .Answer(M01Pc.ComputerSystemQuery, new Dictionary<string, object?> { ["AutomaticManagedPagefile"] = false })
            .Answer(M01Pc.PageFileQuery, new Dictionary<string, object?> { ["Name"] = @"D:\pagefile.sys", ["InitialSize"] = 0u, ["MaximumSize"] = 0u });
        Assert.Equal(FindingStatus.Ok, (await systemSized.RunAsync("M01.pagefile")).Status);

        var unreadable = new M01Pc();
        unreadable.Cim.Answer(M01Pc.ComputerSystemQuery);
        Assert.Equal(FindingStatus.Unknown, (await unreadable.RunAsync("M01.pagefile")).Status);
    }

    [Fact]
    public async Task Startup_entries_without_program_are_an_optimisation()
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Ancien", @"C:\Program Files\Ancien\ancien.exe /tray");

        var finding = await pc.RunAsync("M01.unsigned-startup");

        Assert.Equal(FindingStatus.Improvable, finding.Status);
        Assert.Contains("Ancien", finding.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unquoted_startup_path_with_spaces_is_resolved_or_said_unrecognized()
    {
        // Sans guillemets ni « .exe » : le script existe, il est jugé comme tel (pas « C:\Program », qui n'existe pas).
        const string script = @"C:\Program Files\Outil\lance.cmd";
        var found = new M01Pc();
        found.Registry.Set(Hkcu, M01Pc.HkcuRun, "Sauvegarde", script + " /auto");
        found.Files.AddFile(script);
        found.Signatures.Statuses[script] = SignatureStatus.Unsigned;
        var resolved = await found.RunAsync("M01.unsigned-startup");
        Assert.Equal(FindingStatus.Warning, resolved.Status);
        Assert.Contains(script, resolved.Current, StringComparison.Ordinal);
        Assert.DoesNotContain("sans programme", resolved.Current, StringComparison.Ordinal);

        // Aucun découpage n'existe : ni « programme qui n'existe plus », ni « sans danger », mais « chemin non reconnu ».
        var missing = new M01Pc();
        missing.Registry.Set(Hkcu, M01Pc.HkcuRun, "Sauvegarde", script + " /auto");
        var unknown = await missing.RunAsync("M01.unsigned-startup");
        Assert.Equal(FindingStatus.Info, unknown.Status);
        Assert.Contains("1 chemin non reconnu : Sauvegarde", unknown.Current, StringComparison.Ordinal);
        Assert.DoesNotContain("sans danger", unknown.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Windows lance outil.exe pour un chemin écrit sans « .exe » : c'est ce programme qui est jugé, comme dans le Module 12.</summary>
    [Theory]
    [InlineData("\"C:\\Program Files\\Outil\\outil\" /tray")]
    [InlineData(@"C:\Program Files\Outil\outil /tray")]
    public async Task A_startup_path_written_without_its_extension_is_the_program_that_windows_starts(string command)
    {
        const string tool = @"C:\Program Files\Outil\outil.exe";
        async Task<Finding> Run(bool present, SignatureStatus status = SignatureStatus.Signed)
        {
            var pc = new M01Pc();
            pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Outil", command);
            pc.Signatures.Statuses[tool] = status;
            if (present)
            {
                pc.Files.AddFile(tool);
            }

            return await pc.RunAsync("M01.unsigned-startup");
        }

        Assert.Equal("3 programmes, tous signés", (await Run(present: true)).Current);
        Assert.Equal($"1 programme non signé : Outil ({tool})", (await Run(present: true, SignatureStatus.Unsigned)).Current);

        // Absent : entre guillemets, le chemin est sûr ; sans guillemets, MAUS ne sait pas où il finit.
        Assert.Equal(command[0] == '"' ? "1 entrée sans programme : Outil" : $"2 signés, 1 chemin non reconnu : Outil ({command})", (await Run(present: false)).Current);
    }

    [Theory]
    [InlineData("outil.cmd", @"C:\Windows\System32\outil.cmd")]
    [InlineData("outil.cmd /x", @"C:\Windows\outil.cmd")]
    [InlineData("outil.v2", @"C:\Windows\System32\outil.v2.exe")]
    public async Task A_startup_name_that_has_the_extension_of_a_program_is_looked_for_as_written(string command, string file)
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Outil", command);
        pc.Files.AddFile(file);
        pc.Signatures.Statuses[file] = SignatureStatus.Unsigned;

        Assert.Equal($"1 programme non signé : Outil ({file})", (await pc.RunAsync("M01.unsigned-startup")).Current);
    }

    [Theory]
    [InlineData("\"C:\\Windows\\System32\\wscript\" a.vbs")]
    [InlineData("wscript a.vbs")]
    [InlineData("wscript.exe a.vbs")]
    [InlineData(@"rundll32 C:\Outil\outil.exe")]
    public async Task An_interpreter_started_with_arguments_is_examined_whatever_the_length_of_its_command(string command)
    {
        var pc = new M01Pc();
        pc.Files.AddFile(@"C:\Windows\System32\wscript.exe").AddFile(@"C:\Windows\System32\rundll32.exe");
        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Outil", command);

        var finding = await pc.RunAsync("M01.unsigned-startup");

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.Contains($"Outil (lancé par un interpréteur : {command})", finding.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Programs_of_the_startup_folders_are_checked_like_the_run_keys()
    {
        const string tool = M12Startup.FakeStartupEnvironment.UserFolder + @"\outil.exe";
        const string script = M12Startup.FakeStartupEnvironment.CommonFolder + @"\copie.cmd";
        const string screenSaver = M12Startup.FakeStartupEnvironment.UserFolder + @"\veille.scr";
        const string oldTool = M12Startup.FakeStartupEnvironment.UserFolder + @"\ancien.com";
        const string shortcut = M12Startup.FakeStartupEnvironment.CommonFolder + @"\Vendeur.lnk";
        const string target = @"C:\Program Files\Vendeur\vendeur.exe";
        var pc = new M01Pc();
        pc.Files.AddFile(tool).AddFile(script).AddFile(screenSaver).AddFile(oldTool).AddFile(shortcut).AddFile(target);
        pc.Startup.Shortcuts[shortcut] = target;

        Assert.Equal("7 programmes, tous signés", (await pc.RunAsync("M01.unsigned-startup")).Current);

        pc.Signatures.Statuses[tool] = SignatureStatus.Unsigned;
        pc.Signatures.Statuses[script] = SignatureStatus.Unsigned;
        pc.Signatures.Statuses[target] = SignatureStatus.Unsigned;
        var finding = await pc.RunAsync("M01.unsigned-startup");

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.Contains($"outil.exe ({tool})", finding.Current, StringComparison.Ordinal);
        Assert.Contains($"copie.cmd ({script})", finding.Current, StringComparison.Ordinal);
        Assert.Contains($"Vendeur.lnk ({target})", finding.Current, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"\outil.vbs", null)]
    [InlineData(@"\outil.hta", null)]
    [InlineData(@"\Outil.lnk", @"C:\Outils\outil.js")]
    public async Task Scripts_of_the_startup_folders_are_checked_like_programs(string name, string? target)
    {
        var file = M12Startup.FakeStartupEnvironment.UserFolder + name;
        var script = target ?? file;
        async Task<Finding> Run(SignatureStatus status)
        {
            var pc = new M01Pc();
            pc.Files.AddFile(file).AddFile(script);
            pc.Signatures.Statuses[script] = status;
            if (target is not null)
            {
                pc.Startup.Shortcuts[file] = target;
            }

            return await pc.RunAsync("M01.unsigned-startup");
        }

        var unsigned = await Run(SignatureStatus.Unsigned);
        Assert.Equal(FindingStatus.Warning, unsigned.Status);
        Assert.Equal($"1 programme non signé : {name[1..]} ({script})", unsigned.Current);

        // Signature que Windows ne sait pas juger pour ce format : ni « tous signés », ni « non signé ».
        var unknown = await Run(SignatureStatus.Unknown);
        Assert.Equal(FindingStatus.Info, unknown.Status);
        Assert.Equal($"2 signés, 1 non vérifié : {name[1..]} ({script})", unknown.Current);
    }

    [Fact]
    public async Task A_startup_command_without_a_folder_is_looked_for_in_the_windows_folder_and_never_called_missing()
    {
        const string tool = @"C:\Windows\outil.exe";
        async Task<Finding> Run(string command, bool present)
        {
            var pc = new M01Pc();
            pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Outil", command);
            pc.Signatures.Statuses[tool] = SignatureStatus.Unsigned;
            if (present)
            {
                pc.Files.AddFile(tool);
            }

            return await pc.RunAsync("M01.unsigned-startup");
        }

        foreach (var command in new[] { "outil.exe", "outil", "outil.exe /x", "outil /x" })
        {
            var found = await Run(command, present: true);
            Assert.Equal(FindingStatus.Warning, found.Status);
            Assert.Equal($"1 programme non signé : Outil ({tool})", found.Current);

            var missing = await Run(command, present: false);
            Assert.Equal(FindingStatus.Info, missing.Status);
            Assert.Equal($"2 signés, 1 chemin non reconnu : Outil ({command})", missing.Current);
            Assert.DoesNotContain("sans danger", missing.Explanation, StringComparison.Ordinal);
            Assert.DoesNotContain("n'existe plus", missing.Explanation, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(@"\\nas\outils\app.exe /x", @"\\nas\outils\app.exe")]
    [InlineData(@"\\nas\outils\app.cmd", @"\\nas\outils\app.cmd")]
    [InlineData("\"\\\\nas\\outils\\app\" /x", @"\\nas\outils\app")]
    [InlineData(@"\\nas\mes outils\app.cmd /x", @"\\nas\mes outils\app.cmd")]
    [InlineData(@"\\nas\v1.2 outils\app.cmd /x", @"\\nas\v1.2 outils\app.cmd")]
    [InlineData(@"\\nas\mes outils\app.py /x", @"\\nas\mes outils\app.py")]
    public async Task A_startup_program_on_a_network_share_is_reported_without_any_disk_access(string command, string shown)
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Outil", command);
        var files = new WatchedFiles(pc.Files);

        var finding = (await pc.Module.DetectAsync(pc.CreateContext() with { Files = files }, CancellationToken.None)).Single(f => f.Id == "M01.unsigned-startup");

        Assert.Equal($"1 programme non signé : Outil ({shown})", finding.Current);
        Assert.DoesNotContain(files.Asked, path => path.StartsWith(@"\\", StringComparison.Ordinal));
    }

    private sealed class WatchedFiles(FakeFiles files) : IFileSystemReader
    {
        public List<string> Asked { get; } = [];

        public bool FileExists(string path) => files.FileExists(Seen(path));

        public bool? IsFilePresent(string path) => files.IsFilePresent(Seen(path));

        public bool DirectoryExists(string path) => files.DirectoryExists(Seen(path));

        public string ReadAllText(string path) => files.ReadAllText(Seen(path));

        public IReadOnlyList<string> EnumerateFiles(string directory, string searchPattern = "*") => files.EnumerateFiles(Seen(directory), searchPattern);

        public (string? Company, string? Product, string? Version) GetVersionInfo(string path) => files.GetVersionInfo(Seen(path));

        public (long FreeBytes, long TotalBytes)? GetDriveSpace(string root) => files.GetDriveSpace(Seen(root));

        private string Seen(string path)
        {
            Asked.Add(path);
            return path;
        }
    }

    [Fact]
    public async Task Documents_of_the_startup_folders_are_not_programs()
    {
        const string shortcut = M12Startup.FakeStartupEnvironment.UserFolder + @"\Consigne.lnk";
        var pc = new M01Pc();
        pc.Files
            .AddFile(M12Startup.FakeStartupEnvironment.UserFolder + @"\desktop.ini")
            .AddFile(M12Startup.FakeStartupEnvironment.CommonFolder + @"\README.txt")
            .AddFile(M12Startup.FakeStartupEnvironment.CommonFolder + @"\outil.ps1")
            .AddFile(shortcut);
        pc.Startup.Shortcuts[shortcut] = @"C:\Documents\consigne.pdf";

        var finding = await pc.RunAsync("M01.unsigned-startup");

        Assert.Equal(FindingStatus.Ok, finding.Status);
        Assert.Equal("2 programmes, tous signés", finding.Current);
    }

    [Fact]
    public async Task A_startup_shortcut_is_judged_by_what_it_launches_and_never_called_signed_when_unreadable()
    {
        const string shortcut = M12Startup.FakeStartupEnvironment.UserFolder + @"\Outil.lnk";
        async Task<Finding> Run(string? target, string arguments = "")
        {
            var pc = new M01Pc();
            pc.Files.AddFile(shortcut).AddFile(@"C:\Windows\System32\cmd.exe");
            if (target is not null)
            {
                pc.Startup.Shortcuts[shortcut] = target;
                pc.Startup.ShortcutArguments[shortcut] = arguments;
            }

            return await pc.RunAsync("M01.unsigned-startup");
        }

        var unreadable = await Run(target: null);
        Assert.Equal(FindingStatus.Info, unreadable.Status);
        Assert.Equal("2 signés, 1 non vérifié : Outil.lnk", unreadable.Current);

        var interpreter = await Run(@"C:\Windows\System32\cmd.exe", @"/c C:\Outils\copie.cmd");
        Assert.Equal(FindingStatus.Warning, interpreter.Status);
        Assert.Contains(@"Outil.lnk (lancé par un interpréteur : C:\Windows\System32\cmd.exe /c C:\Outils\copie.cmd)", interpreter.Current, StringComparison.Ordinal);

        var network = await Run(@"\\nas\outils\app.exe");
        Assert.Equal(FindingStatus.Warning, network.Status);
        Assert.Contains(@"Outil.lnk (\\nas\outils\app.exe)", network.Current, StringComparison.Ordinal);

        var gone = await Run(@"C:\Outils\absent.exe");
        Assert.Equal(FindingStatus.Improvable, gone.Status);
        Assert.Contains("Outil.lnk", gone.Current, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"C:\Refuse\app.exe")]
    [InlineData(@"D:\Outils\app.exe")]
    public async Task A_startup_program_that_could_not_be_looked_for_is_not_called_missing(string target)
    {
        const string shortcut = M12Startup.FakeStartupEnvironment.UserFolder + @"\Outil.lnk";
        var pc = new M01Pc();
        pc.Files.AddFile(shortcut).Refuse(@"C:\Refuse\app.exe");
        pc.Startup.Shortcuts[shortcut] = target;
        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Outil", $"\"{target}\" /x");

        var finding = await pc.RunAsync("M01.unsigned-startup");

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Equal($"2 signés, 2 non vérifiés : Outil ({target}) ; Outil.lnk ({target})", finding.Current);
        Assert.DoesNotContain("n'existe plus", finding.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unread_startup_folder_never_gives_all_signed()
    {
        async Task<Finding> Run(Exception error, string folder)
        {
            var pc = new M01Pc();
            var context = pc.CreateContext() with { Files = new UnreadableFolder(pc.Files, folder, error) };
            var module = new RiskyChangesAuditModule(pc.Signatures, M01Pc.WindowsDirectory, pc.Proxy, new M12Startup.FakeStartupEnvironment { UserStartupFolder = folder });
            return (await module.DetectAsync(context, CancellationToken.None)).Single(f => f.Id == "M01.unsigned-startup");
        }

        Assert.Equal(FindingStatus.Unknown, (await Run(new MausAccessDeniedException("refusé"), M12Startup.FakeStartupEnvironment.UserFolder)).Status);
        Assert.Equal(FindingStatus.Unknown, (await Run(new IOException("illisible"), M12Startup.FakeStartupEnvironment.UserFolder)).Status);

        // Dossier redirigé sur un partage : il n'est pas parcouru (sinon la lecture ci-dessous lèverait une erreur).
        var redirected = await Run(new InvalidOperationException("parcouru"), @"\\serveur\profil\Startup");
        Assert.Equal(FindingStatus.Info, redirected.Status);
        Assert.Contains(@"\\serveur\profil\Startup", redirected.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_disabled_startup_entry_is_quoted_but_no_longer_counted()
    {
        const string approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";
        const string steam = @"C:\Program Files (x86)\Steam\steam.exe";
        const string tool = @"C:\Outils\outil.exe";
        const string old = @"C:\Outils\ancien.exe";
        const string script = M12Startup.FakeStartupEnvironment.CommonFolder + @"\copie.cmd";
        byte[] off = [0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        var pc = new M01Pc();
        pc.Files.AddFile(tool).AddFile(old).AddFile(script);
        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Outil", tool)
            .Set(Hklm, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Ancien", old);
        foreach (var file in new[] { steam, tool, old, script })
        {
            pc.Signatures.Statuses[file] = SignatureStatus.Unsigned;
        }

        var before = await pc.RunAsync("M01.unsigned-startup");
        Assert.StartsWith("4 programmes non signés : ", before.Current, StringComparison.Ordinal);
        Assert.Null(before.FormerCurrent);
        var marked = Maus.Core.Preferences.UserPreferences.Default.Acknowledge(before, DateTimeOffset.UnixEpoch);

        // Trois entrées désactivées, chacune dans la sous-clé que lit aussi le Module 12.
        pc.Registry.Set(Hkcu, approved + @"\Run", "Outil", off)
            .Set(Hklm, approved + @"\Run32", "Ancien", off)
            .Set(Hklm, approved + @"\StartupFolder", "copie.cmd", off);
        var partly = await pc.RunAsync("M01.unsigned-startup");
        Assert.Equal(FindingStatus.Warning, partly.Status);
        Assert.StartsWith($"1 programme non signé : Steam ({steam}) ; 3 entrées désactivées, non comptées : ", partly.Current, StringComparison.Ordinal);
        Assert.Contains($"Outil ({tool})", partly.Current, StringComparison.Ordinal);
        Assert.NotNull(marked.AcknowledgementFor(partly));

        // Un programme de plus n'est pas la situation marquée.
        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Autre", tool);
        Assert.Null(marked.AcknowledgementFor(await pc.RunAsync("M01.unsigned-startup")));
        pc.Registry.Set(Hkcu, approved + @"\Run", "Autre", off);

        // Une entrée citée comme désactivée le jour de la marque se relance : elle est de nouveau signalée.
        var partlyMarked = Maus.Core.Preferences.UserPreferences.Default.Acknowledge(partly, DateTimeOffset.UnixEpoch);
        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Autre", null).Set(Hkcu, approved + @"\Run", "Autre", null).Set(Hkcu, approved + @"\Run", "Outil", null);
        Assert.Null(partlyMarked.AcknowledgementFor(await pc.RunAsync("M01.unsigned-startup")));
        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Autre", tool).Set(Hkcu, approved + @"\Run", "Autre", off).Set(Hkcu, approved + @"\Run", "Outil", off);

        // Plus rien d'actif à signaler : conforme, et les entrées désactivées restent citées.
        pc.Registry.Set(Hkcu, approved + @"\Run", "Steam", off);
        var none = await pc.RunAsync("M01.unsigned-startup");
        Assert.Equal(FindingStatus.Ok, none.Status);
        Assert.Contains("5 entrées désactivées, non comptées : ", none.Current, StringComparison.Ordinal);
        Assert.Contains("ne se lancent plus", none.Explanation, StringComparison.Ordinal);
    }

    /// <summary>
    /// Une marque « voulu » posée avec la 0.8.8.1 tient tant qu'aucun autre programme non signé ne se lance, même quand le constat cite une
    /// entrée de plus ou dit mieux ce que MAUS sait d'une entrée.
    /// </summary>
    [Theory]
    [InlineData("raccourci illisible", null, true)]
    [InlineData("raccourci sans programme", null, true)]
    [InlineData("raccourci désactivé", null, true)]
    [InlineData("raccourci actif", null, false)]
    [InlineData("script actif", null, false)]
    [InlineData("script actif, signature inconnue", null, false)]
    [InlineData("script désactivé, signature inconnue", null, true)]
    [InlineData("raccourci vers un script, signature inconnue", null, false)]
    [InlineData("raccourci vers un script d'un disque débranché", null, true)]
    [InlineData("nom seul introuvable", "Outil", true)]
    [InlineData("nom seul signé", "Outil", true)]
    [InlineData("nom seul non signé", "Outil", false)]
    [InlineData("nom seul non signé et désactivé", "Outil", true)]
    [InlineData("chemin sans extension, signé", "Outil", true)]
    [InlineData("chemin sans extension, non signé", "Outil", false)]
    [InlineData("script nommé, signé", "Outil", true)]
    [InlineData("disque débranché", "Outil", true)]
    public async Task A_mark_of_the_previous_version_holds_until_another_unsigned_program_starts(string situation, string? orphan, bool holds)
    {
        const string steam = @"C:\Program Files (x86)\Steam\steam.exe";
        const string shortcut = M12Startup.FakeStartupEnvironment.UserFolder + @"\Appli.lnk";
        const string target = @"C:\Outils\appli.exe";
        const string tool = @"C:\Windows\outil.exe";
        const string approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";
        byte[] off = [0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        var pc = new M01Pc();
        foreach (var file in new[] { steam, target, tool, M12Startup.FakeStartupEnvironment.UserFolder + @"\outil.vbs" })
        {
            pc.Signatures.Statuses[file] = SignatureStatus.Unsigned;
        }

        if (situation.StartsWith("chemin sans extension", StringComparison.Ordinal) || situation.StartsWith("script nommé", StringComparison.Ordinal))
        {
            var program = situation.StartsWith("chemin", StringComparison.Ordinal) ? @"C:\Program Files\Outil\outil.exe" : @"C:\Windows\System32\outil.cmd";
            pc.Files.AddFile(program);
            pc.Signatures.Statuses[program] = situation.EndsWith("non signé", StringComparison.Ordinal) ? SignatureStatus.Unsigned : SignatureStatus.Signed;
            pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Outil", situation.StartsWith("chemin", StringComparison.Ordinal) ? "\"C:\\Program Files\\Outil\\outil\" /tray" : "outil.cmd");
        }
        else if (situation.Contains("script", StringComparison.Ordinal))
        {
            // Windows ne sait pas juger la signature de ce format : le script se lance quand même.
            var script = M12Startup.FakeStartupEnvironment.UserFolder + (situation == "script actif" ? @"\outil.vbs" : @"\outil.hta");
            if (situation.StartsWith("raccourci", StringComparison.Ordinal))
            {
                script = situation.EndsWith("débranché", StringComparison.Ordinal) ? @"X:\outil.hta" : @"C:\Outils\outil.hta";
                pc.Files.AddFile(shortcut);
                pc.Startup.Shortcuts[shortcut] = script;
            }

            if (!situation.EndsWith("débranché", StringComparison.Ordinal))
            {
                pc.Files.AddFile(script);
            }

            if (situation.EndsWith("signature inconnue", StringComparison.Ordinal))
            {
                pc.Signatures.Statuses[script] = SignatureStatus.Unknown;
            }

            if (situation.StartsWith("script désactivé", StringComparison.Ordinal))
            {
                pc.Registry.Set(Hkcu, approved + @"\StartupFolder", "outil.hta", off);
            }
        }
        else if (situation.StartsWith("raccourci", StringComparison.Ordinal))
        {
            pc.Files.AddFile(shortcut);
            if (situation != "raccourci illisible")
            {
                pc.Startup.Shortcuts[shortcut] = target;
            }

            if (situation is "raccourci désactivé" or "raccourci actif")
            {
                pc.Files.AddFile(target);
            }

            if (situation == "raccourci désactivé")
            {
                pc.Registry.Set(Hkcu, approved + @"\StartupFolder", "Appli.lnk", off);
            }
        }
        else
        {
            pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Outil", situation == "disque débranché" ? @"X:\outil.exe" : "outil.exe");
            if (situation != "nom seul introuvable")
            {
                pc.Files.AddFile(tool);
            }

            if (situation == "nom seul signé")
            {
                pc.Signatures.Statuses[tool] = SignatureStatus.Signed;
            }

            if (situation.EndsWith("désactivé", StringComparison.Ordinal))
            {
                pc.Registry.Set(Hkcu, approved + @"\Run", "Outil", off);
            }
        }

        var former = $"1 programme(s) non signé(s) : Steam ({steam})" + (orphan is null ? string.Empty : $" ; 1 entrée(s) sans programme : {orphan}");
        var marked = Maus.Core.Preferences.UserPreferences.Default with
        {
            Acknowledged = [new Maus.Core.Preferences.Acknowledgement("M01.unsigned-startup", former, DateTimeOffset.UnixEpoch, "fr")],
        };

        Assert.Equal(holds, marked.AcknowledgementFor(await pc.RunAsync("M01.unsigned-startup")) is not null);
    }

    /// <summary>Les comptes s'écrivaient « entrée(s) », « signature(s) »… : une marque posée sur chacun de ces textes tient toujours, et tombe dès qu'une entrée change.</summary>
    [Theory]
    [InlineData("non signé", "1 programme(s) non signé(s) : Steam (C:\\Program Files (x86)\\Steam\\steam.exe) ; 1 entrée(s) sans programme : Ancien ; 1 signature(s) non vérifiée(s) : Copie (C:\\Outils\\copie.exe) ; 1 chemin(s) non reconnu(s) : Lance (C:\\Mes outils\\lance /x)")]
    [InlineData("sans programme", "1 entrée(s) sans programme : Ancien ; 1 signature(s) non vérifiée(s) : Copie (C:\\Outils\\copie.exe) ; 1 chemin(s) non reconnu(s) : Lance (C:\\Mes outils\\lance /x)")]
    [InlineData("non vérifié", "2 signé(s), 1 non vérifié(s) : Copie (C:\\Outils\\copie.exe) ; 1 chemin(s) non reconnu(s) : Lance (C:\\Mes outils\\lance /x)")]
    [InlineData("non reconnu", "2 signé(s), 1 chemin(s) non reconnu(s) : Lance (C:\\Mes outils\\lance /x)")]
    public async Task Marks_on_the_former_startup_counts_hold(string situation, string former)
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Lance", @"C:\Mes outils\lance /x");
        if (situation != "non reconnu")
        {
            pc.Files.AddFile(@"C:\Outils\copie.exe");
            pc.Signatures.Statuses[@"C:\Outils\copie.exe"] = SignatureStatus.Unknown;
            pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Copie", @"C:\Outils\copie.exe");
        }

        if (situation is "non signé" or "sans programme")
        {
            pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Ancien", @"C:\Outils\ancien.exe");
        }

        if (situation == "non signé")
        {
            pc.Signatures.Statuses[@"C:\Program Files (x86)\Steam\steam.exe"] = SignatureStatus.Unsigned;
        }

        var marked = Maus.Core.Preferences.UserPreferences.Default with
        {
            Acknowledged = [new Maus.Core.Preferences.Acknowledgement("M01.unsigned-startup", former, DateTimeOffset.UnixEpoch, "fr")],
        };
        var finding = await pc.RunAsync("M01.unsigned-startup");

        Assert.DoesNotContain("(s)", finding.Current, StringComparison.Ordinal);
        Assert.NotNull(marked.AcknowledgementFor(finding));

        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Lance", @"C:\Mes outils\autre /x");
        Assert.Null(marked.AcknowledgementFor(await pc.RunAsync("M01.unsigned-startup")));
    }

    [Fact]
    public async Task A_mark_on_the_startup_programs_falls_when_an_entry_is_added()
    {
        const string shortcut = M12Startup.FakeStartupEnvironment.UserFolder + @"\Appli.lnk";
        var pc = new M01Pc();
        pc.Signatures.Statuses[@"C:\Program Files (x86)\Steam\steam.exe"] = SignatureStatus.Unsigned;
        var marked = Maus.Core.Preferences.UserPreferences.Default.Acknowledge(await pc.RunAsync("M01.unsigned-startup"), DateTimeOffset.UnixEpoch);
        Assert.NotNull(marked.AcknowledgementFor(await pc.RunAsync("M01.unsigned-startup")));

        pc.Files.AddFile(shortcut);

        Assert.Null(marked.AcknowledgementFor(await pc.RunAsync("M01.unsigned-startup")));
    }

    [Fact]
    public async Task A_startup_entry_whose_state_is_unreadable_still_counts()
    {
        const string approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        var pc = new M01Pc();
        pc.Signatures.Statuses[@"C:\Program Files (x86)\Steam\steam.exe"] = SignatureStatus.Unsigned;
        pc.Registry.Set(Hkcu, approved, "Steam", new byte[] { 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }).Deny(Hkcu, approved);

        var finding = await pc.RunAsync("M01.unsigned-startup");

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.DoesNotContain("désactivée", finding.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unread_startup_key_is_named_and_never_gives_all_signed()
    {
        var pc = new M01Pc();
        pc.Registry.Deny(Hklm, M01Pc.HklmRun);

        var clean = await pc.RunAsync("M01.unsigned-startup");
        Assert.Equal(FindingStatus.Unknown, clean.Status);
        Assert.Contains("registre de la machine (Run)", clean.Explanation, StringComparison.Ordinal);

        // Un programme à signaler le reste, avec le même « Constaté » : seule l'explication dit ce qui manque.
        pc.Signatures.Statuses[@"C:\Program Files (x86)\Steam\steam.exe"] = SignatureStatus.Unsigned;
        var unsigned = await pc.RunAsync("M01.unsigned-startup");
        Assert.Equal(FindingStatus.Warning, unsigned.Status);
        Assert.Equal(@"1 programme non signé : Steam (C:\Program Files (x86)\Steam\steam.exe)", unsigned.Current);
        Assert.Contains("registre de la machine (Run)", unsigned.Explanation, StringComparison.Ordinal);
    }

    private sealed class UnreadableFolder(FakeFiles files, string folder, Exception error) : IFileSystemReader
    {
        public bool FileExists(string path) => files.FileExists(path);

        public bool? IsFilePresent(string path) => files.IsFilePresent(path);

        public bool DirectoryExists(string path) => files.DirectoryExists(path);

        public string ReadAllText(string path) => files.ReadAllText(path);

        public IReadOnlyList<string> EnumerateFiles(string directory, string searchPattern = "*") =>
            directory == folder ? throw error : files.EnumerateFiles(directory, searchPattern);

        public (string? Company, string? Product, string? Version) GetVersionInfo(string path) => files.GetVersionInfo(path);

        public (long FreeBytes, long TotalBytes)? GetDriveSpace(string root) => files.GetDriveSpace(root);
    }

    [Fact]
    public async Task Startup_program_with_an_unverifiable_signature_is_not_called_signed()
    {
        // Signature au résultat inconnu (par exemple certificat expiré) : ni « tous signés » ni « non signé ».
        var pc = new M01Pc();
        pc.Signatures.Statuses[@"C:\Program Files (x86)\Steam\steam.exe"] = SignatureStatus.Unknown;

        var finding = await pc.RunAsync("M01.unsigned-startup");

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.StartsWith("1 signé, 1 non vérifié : Steam", finding.Current, StringComparison.Ordinal);
        Assert.DoesNotContain("tous signés", finding.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Modified_image_clues()
    {
        var winRe = new M01Pc();
        winRe.Commands.Answer("reagentc.exe /info", "Windows RE status:         Disabled\r\nWindows RE location:\r\n");
        var single = await winRe.RunAsync("M01.modified-image");

        // Le Module 19 juge ce point : ici, une information qui y renvoie, avec le même texte « Constaté ».
        Assert.Equal((FindingStatus.Info, "indice isolé : environnement de récupération (WinRE) désactivé"), (single.Status, single.Current));
        // La marche à suivre reste lisible ici : le Module 19 peut ne pas être choisi pour cet audit.
        Assert.StartsWith("Voir « Secours si Windows ne démarre plus » (Module 19). Réactiver l'environnement de récupération", single.Advice, StringComparison.Ordinal);

        winRe.HardwareManaged = true;
        Assert.EndsWith("signalez-le au service informatique qui gère ce PC.", (await winRe.RunAsync("M01.modified-image")).Advice, StringComparison.Ordinal);

        // Avec un autre indice, il compte toujours.
        var twoClues = new M01Pc();
        twoClues.Commands.Answer("reagentc.exe /info", "Windows RE status:         Disabled\r\nWindows RE location:\r\n");
        twoClues.Services.Remove("WaaSMedicSvc");
        var both = await twoClues.RunAsync("M01.modified-image");
        Assert.Equal(FindingStatus.Problem, both.Status);
        Assert.Contains("(WinRE) désactivé", both.Current, StringComparison.Ordinal);

        var tiny11 = new M01Pc();
        tiny11.Services.Remove("WinDefend");
        tiny11.Services.Remove("wuauserv");
        var stripped = await tiny11.RunAsync("M01.modified-image");
        Assert.Equal(FindingStatus.Problem, stripped.Status);
        Assert.Equal("service de l'antivirus (WinDefend) supprimé ; service Windows Update supprimé", stripped.Current);

        // Des services absents n'en disent pas l'origine : un script les retire aussi. MAUS ne l'affirme pas.
        Assert.DoesNotContain("provient d'une image modifiée", stripped.Explanation, StringComparison.Ordinal);
        Assert.Contains("ou après un script d'optimisation", stripped.Explanation, StringComparison.Ordinal);
        Assert.StartsWith("Si vous avez utilisé un script ou un outil d'optimisation, annulez d'abord ses réglages.", stripped.Advice, StringComparison.Ordinal);

        // Le dossier propre à une image connue, lui, suffit.
        var known = new M01Pc();
        known.Files.AddFile(@"C:\Windows\AtlasModules\Tools\x.cmd");
        var named = await known.RunAsync("M01.modified-image");
        Assert.Equal(FindingStatus.Problem, named.Status);
        Assert.StartsWith("Ce Windows provient d'une image modifiée.", named.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Environnement de récupération non lu : jamais « conforme », et un indice vu ailleurs garde son verdict.</summary>
    [Theory]
    [InlineData(true, false, FindingStatus.Unknown)]
    [InlineData(false, false, FindingStatus.Unknown)]
    [InlineData(true, true, FindingStatus.Warning)]
    [InlineData(false, true, FindingStatus.Warning)]
    public async Task An_image_is_not_compliant_while_the_recovery_environment_is_unread(bool elevated, bool clue, FindingStatus expected)
    {
        var pc = new M01Pc { Elevated = elevated };
        pc.Commands.Answer("reagentc.exe /info", "?");
        if (clue)
        {
            pc.Services.Remove("WaaSMedicSvc");
        }

        var finding = await pc.RunAsync("M01.modified-image");

        Assert.Equal(expected, finding.Status);
        Assert.Contains("MAUS cherche un faisceau d'indices", finding.Explanation, StringComparison.Ordinal);
        Assert.Equal(!elevated && !clue, finding.Explanation.Contains("sans droits administrateur", StringComparison.Ordinal));
        Assert.Equal(!clue, finding.Current!.StartsWith("aucun indice (WinRE", StringComparison.Ordinal));
    }

    /// <summary>1 activé, 2 désactivé, 3 absent, 4 inconnu ; composant hors de la liste : il n'existe pas dans cette édition ; liste vide : pas de réponse.</summary>
    [Theory]
    [InlineData(1, FindingStatus.Warning)]
    [InlineData(2, FindingStatus.Ok)]
    [InlineData(3, FindingStatus.Ok)]
    [InlineData(4, FindingStatus.Unknown)]
    [InlineData(null, FindingStatus.Unknown)]
    public async Task Smb1_is_compliant_only_when_windows_says_so(int? state, FindingStatus expected)
    {
        var pc = new M01Pc();
        pc.Cim.Answer(RiskyChangesAuditModule.Smb1Query, new Dictionary<string, object?> { ["Name"] = "SMB1Protocol", ["InstallState"] = state is { } value ? (uint)value : null });
        Assert.Equal(expected, (await pc.RunAsync("M01.smb1")).Status);

        pc.Cim.Answer(RiskyChangesAuditModule.Smb1Query, new Dictionary<string, object?> { ["Name"] = "TFTP", ["InstallState"] = 2u });
        Assert.Equal(FindingStatus.Ok, (await pc.RunAsync("M01.smb1")).Status);

        pc.Cim.Answer(RiskyChangesAuditModule.Smb1Query);
        Assert.Equal(FindingStatus.Unknown, (await pc.RunAsync("M01.smb1")).Status);
    }

    /// <summary>Le conseil offre de réactiver ce que MAUS sait réactiver, et rien d'autre : ni un service absent, ni UCPD.</summary>
    [Theory]
    [InlineData("M01.wu-services", "BITS", 4, true, false, " MAUS peut aussi réactiver ceux qui sont désactivés.")]
    [InlineData("M01.core-services", "Audiosrv", 4, false, false, " MAUS peut aussi réactiver ceux qui sont désactivés, une fois l'audit relancé avec les droits administrateur.")]
    [InlineData("M01.core-services", "Audiosrv", 4, true, true, "")]
    [InlineData("M01.core-services", "Audiosrv", null, true, false, "")]
    [InlineData("M01.core-services", "UCPD", 4, true, false, "")]
    [InlineData("M01.wu-services", "WaaSMedicSvc", 4, true, false, " MAUS peut aussi réactiver ceux qui sont désactivés. Pour WaaSMedicSvc, Windows peut refuser le changement.")]
    [InlineData("M01.core-services", "mpssvc", 4, false, false, " MAUS peut aussi réactiver ceux qui sont désactivés, une fois l'audit relancé avec les droits administrateur. Pour mpssvc, Windows peut refuser le changement.")]
    [InlineData("M01.core-services", "WinDefend", 4, true, true, "")]
    public async Task The_services_advice_offers_only_what_maus_can_turn_back_on(string id, string service, int? start, bool elevated, bool managed, string offer)
    {
        var pc = new M01Pc { Elevated = elevated, HardwareManaged = managed };
        if (start is { } value)
        {
            pc.Services[service] = value;
        }
        else
        {
            pc.Services.Remove(service);
        }

        Assert.EndsWith("selon le service)." + offer, (await pc.RunAsync(id)).Advice, StringComparison.Ordinal);
    }

    /// <summary>Le « Constaté » donne les noms internes des services : l'explication dit à quoi chacun correspond, et le conseil les relie par « et ».</summary>
    [Fact]
    public async Task Service_names_are_explained_and_joined_in_a_sentence()
    {
        var pc = new M01Pc();
        pc.Services["WinDefend"] = 4;
        pc.Services["mpssvc"] = 4;

        Assert.EndsWith(" Pour WinDefend et mpssvc, Windows peut refuser le changement.", (await pc.RunAsync("M01.core-services")).Advice, StringComparison.Ordinal);
        var explanation = (await pc.RunAsync("M01.wu-services")).Explanation;
        Assert.Contains("Windows Update (wuauserv), orchestrateur des mises à jour (UsoSvc)", explanation, StringComparison.Ordinal);
        Assert.Contains("(WaaSMedicSvc), téléchargements en arrière-plan (BITS)", explanation, StringComparison.Ordinal);
    }

    /// <summary>L'accueil simple ne montre qu'une phrase : elle dit ce qui se passe, sans nom de valeur ni de clé.</summary>
    [Theory]
    [InlineData("M01.winlogon", "Un programme ajouté à ceux que Windows lance")]
    [InlineData("M01.appinit", "Un fichier se charge dans presque tous les programmes")]
    [InlineData("M01.ifeo-debugger", "Un autre programme s'ouvre à la place")]
    public async Task What_starts_by_itself_is_told_without_technical_names(string id, string start)
    {
        var pc = new M01Pc();
        pc.Registry
            .Set(Hklm, M01Pc.Winlogon, "Shell", @"explorer.exe, C:\Outils\un.exe")
            .Set(Hklm, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", 0)
            .Set(Hklm, M01Pc.AppInit, "AppInit_DLLs", @"C:\Outils\deux.dll")
            .Set(Hklm, M01Pc.AppInit, "LoadAppInit_DLLs", 1)
            .Set(Hklm, M01Pc.Ifeo + @"\taskmgr.exe", "Debugger", @"C:\Outils\trois.exe");

        var why = Maus.Core.Simple.SimpleVerdict.WhyOf(await pc.RunAsync(id));

        Assert.StartsWith(start, why, StringComparison.Ordinal);
        Assert.EndsWith(".", why, StringComparison.Ordinal);
        Assert.DoesNotMatch("Shell|Userinit|AppInit|Image File", why);
    }

    [Fact]
    public async Task With_ucpd_the_services_advice_says_that_maus_leaves_it_alone()
    {
        var pc = new M01Pc();
        pc.Services["Audiosrv"] = 4;
        pc.Services["UCPD"] = 4;

        Assert.EndsWith(" MAUS peut aussi réactiver ceux qui sont désactivés. Il ne touche pas à UCPD.", (await pc.RunAsync("M01.core-services")).Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Automatic_logon_says_what_to_do_when_the_box_is_missing()
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, M01Pc.Winlogon, "AutoAdminLogon", "1");

        var advice = (await pc.RunAsync("M01.auto-logon")).Advice;

        Assert.StartsWith("Si ce n'est pas vous qui l'avez voulu, coupez-le : tapez « netplwiz »", advice, StringComparison.Ordinal);
        Assert.Contains("Si cette case n'apparaît pas", advice, StringComparison.Ordinal);
        Assert.Contains("Windows Hello", advice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_program_launched_by_a_policy_is_checked_like_the_others(bool managed)
    {
        const string program = @"C:\Outils\outil.exe";
        var pc = new M01Pc { HardwareManaged = managed };
        pc.Files.AddFile(program);
        pc.Registry.Set(Hklm, Maus.Core.Modules.M12Startup.StartupAppsModule.PolicyRunPath, "1", $"\"{program}\"");
        Assert.Equal(FindingStatus.Ok, (await pc.RunAsync("M01.unsigned-startup")).Status);

        pc.Signatures.Statuses[program] = SignatureStatus.Unsigned;
        var finding = await pc.RunAsync("M01.unsigned-startup");

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.Equal($"1 programme non signé : 1 ({program})", finding.Current);
        Assert.Contains($"Lancé par une stratégie de Windows : 1 ({program}).", finding.Explanation, StringComparison.Ordinal);
        Assert.Equal(managed, finding.Explanation.Contains("un choix de l'organisation", StringComparison.Ordinal));
        Assert.NotEqual(managed, finding.Explanation.Contains("il faut retirer la stratégie", StringComparison.Ordinal));
        Assert.NotNull(finding.WithoutProfile);

        // Une stratégie ne se retire ni dans la liste de démarrage ni dans le Module 12 : le conseil dit où aller.
        var where = managed ? "service informatique" : "gpedit.msc";
        Assert.StartsWith("Vérifier que vous reconnaissez chaque programme listé ; sinon, lancer une analyse antivirus. Programme imposé", finding.Advice, StringComparison.Ordinal);
        Assert.Contains(where, finding.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("Module 12", finding.Advice, StringComparison.Ordinal);

        // Une marque plus ancienne ne connaît pas cet emplacement : elle ne couvre pas ce programme.
        Assert.Null(finding.FormerCurrent);

        // Avec un programme non signé d'une autre source, le conseil habituel reste, complété pour la stratégie.
        const string other = @"C:\Outils\autre.exe";
        pc.Files.AddFile(other);
        pc.Signatures.Statuses[other] = SignatureStatus.Unsigned;
        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Autre", other);
        var mixed = await pc.RunAsync("M01.unsigned-startup");
        Assert.StartsWith("Vérifier que vous reconnaissez chaque programme listé ; sinon, le désactiver (voir Module 12)", mixed.Advice, StringComparison.Ordinal);
        Assert.Contains(where, mixed.Advice, StringComparison.Ordinal);
        pc.Registry.Set(Hkcu, M01Pc.HkcuRun, "Autre", null);

        // Programme absent, puis nom seul introuvable : même règle.
        foreach (var (command, start) in new[]
        {
            (@"C:\Outils\absent.exe", "Programme imposé par une stratégie"),
            ("introuvable.exe", "Vérifier que vous reconnaissez ces entrées (voir Module 12) ; sinon, lancer une analyse antivirus. Programme imposé"),
        })
        {
            pc.Registry.Set(Hklm, Maus.Core.Modules.M12Startup.StartupAppsModule.PolicyRunPath, "1", command);
            var advice = (await pc.RunAsync("M01.unsigned-startup")).Advice;
            Assert.StartsWith(start, advice, StringComparison.Ordinal);
            Assert.Contains(where, advice, StringComparison.Ordinal);
            Assert.DoesNotContain("désactiver", advice, StringComparison.Ordinal);
        }
    }

    /// <summary>Une marque plus ancienne ne cite pas les programmes imposés par une stratégie : elle tombe si l'un d'eux n'est pas vérifié, et tient s'il est signé.</summary>
    [Theory]
    [InlineData(@"C:\Outils\lance.cmd", false, false)]
    [InlineData("introuvable.exe", null, false)]
    [InlineData(@"C:\Outils\lance.cmd", true, true)]
    public async Task A_mark_of_the_previous_version_does_not_cover_an_unverified_policy_program(string command, bool? verified, bool holds)
    {
        const string steam = @"C:\Program Files (x86)\Steam\steam.exe";
        var pc = new M01Pc();
        pc.Signatures.Statuses[steam] = SignatureStatus.Unsigned;
        var marked = Maus.Core.Preferences.UserPreferences.Default with
        {
            Acknowledged = [new Maus.Core.Preferences.Acknowledgement("M01.unsigned-startup", $"1 programme(s) non signé(s) : Steam ({steam})", DateTimeOffset.UnixEpoch, "fr")],
        };
        Assert.NotNull(marked.AcknowledgementFor(await pc.RunAsync("M01.unsigned-startup")));

        pc.Registry.Set(Hklm, Maus.Core.Modules.M12Startup.StartupAppsModule.PolicyRunPath, "1", command);
        if (verified is { } known)
        {
            pc.Files.AddFile(command);
            pc.Signatures.Statuses[command] = known ? SignatureStatus.Signed : SignatureStatus.Unknown;
        }

        var finding = await pc.RunAsync("M01.unsigned-startup");
        Assert.Equal(holds, marked.AcknowledgementFor(finding) is not null);
        Assert.Equal(holds, finding.FormerCurrent is not null);
    }

    [Fact]
    public async Task A_policy_of_the_profile_only_concerns_this_account()
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hkcu, Maus.Core.Modules.M12Startup.StartupAppsModule.PolicyRunPath, "1", @"C:\Outils\absent.exe");

        var finding = await pc.RunAsync("M01.unsigned-startup");

        Assert.Equal(@"1 entrée sans programme : 1 (C:\Outils\absent.exe)", finding.Current);
        Assert.True(finding.ReadInProfile);
        Assert.Null(finding.WithoutProfile);
    }

    [Theory]
    [InlineData("Volume:GVLK", 1u, "kms.example.net", "Professional", FindingStatus.Info)]
    [InlineData("Volume:GVLK", 1u, null, "Enterprise", FindingStatus.Ok)]
    [InlineData("OEM:DM", 1u, null, "Core", FindingStatus.Ok)]
    [InlineData("Retail", 5u, null, "Professional", FindingStatus.Info)]
    public async Task Activation_channel_is_reported_neutrally(string channel, uint status, string? kms, string edition, FindingStatus expected)
    {
        var pc = new M01Pc { Windows = new WindowsInfo("Windows 11", edition, "25H2", 26200, 6584) };
        pc.Cim.Answer(RiskyChangesAuditModule.ActivationQuery, M01Pc.License(channel, status, kms));

        var finding = await pc.RunAsync("M01.activation");

        Assert.Equal(expected, finding.Status);
        Assert.NotEqual(FindingStatus.Problem, finding.Status);
        Assert.Contains("ne modifie jamais", finding.Explanation, StringComparison.Ordinal);
        // MAUS ne sait rien du serveur KMS (employeur, école…) : aucun jugement sur lui.
        Assert.DoesNotContain("officiel", finding.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_licensing_data_is_unknown()
    {
        var pc = new M01Pc();
        pc.Cim.Answer(RiskyChangesAuditModule.ActivationQuery);

        Assert.Equal(FindingStatus.Unknown, (await pc.RunAsync("M01.activation")).Status);
    }

    [Fact]
    public async Task Winlogon_accepts_environment_variables_and_flags_user_shell()
    {
        var variables = new M01Pc();
        variables.Registry.Set(Hklm, M01Pc.Winlogon, "Userinit", @"%SystemRoot%\system32\userinit.exe");
        Assert.Equal(FindingStatus.Ok, (await variables.RunAsync("M01.winlogon")).Status);

        var userShell = new M01Pc();
        userShell.Registry.Set(Hkcu, M01Pc.Winlogon, "Shell", @"C:\Users\Public\shell.exe");
        Assert.Equal(FindingStatus.Problem, (await userShell.RunAsync("M01.winlogon")).Status);
    }

    [Fact]
    public async Task Inactive_appinit_list_is_an_optimisation()
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, M01Pc.AppInit, "AppInit_DLLs", @"C:\Anciens\hook.dll");

        Assert.Equal(FindingStatus.Improvable, (await pc.RunAsync("M01.appinit")).Status);
    }

    /// <summary>Démarrage sécurisé actif : Windows ne charge pas ces bibliothèques. Éteint, absent ou illisible : MAUS ne le suppose pas.</summary>
    [Theory]
    [InlineData("1", FindingStatus.Improvable, @"liste présente mais inactive : C:\Outils\hook.dll")]
    [InlineData("0", FindingStatus.Problem, @"chargées : C:\Outils\hook.dll")]
    [InlineData("absent", FindingStatus.Problem, @"chargées : C:\Outils\hook.dll")]
    [InlineData("refusé", FindingStatus.Problem, @"chargées : C:\Outils\hook.dll")]
    public async Task Secure_boot_keeps_windows_from_loading_the_appinit_list(string secureBoot, FindingStatus expected, string current)
    {
        const string state = @"SYSTEM\CurrentControlSet\Control\SecureBoot\State";
        var pc = new M01Pc();
        pc.Registry
            .Set(Hklm, M01Pc.AppInit, "AppInit_DLLs", @"C:\Outils\hook.dll")
            .Set(Hklm, M01Pc.AppInit, "LoadAppInit_DLLs", 1);
        pc.Registry.Set(Hklm, state, "UEFISecureBootEnabled", secureBoot switch { "1" => 1, "0" => 0, _ => "?" });
        if (secureBoot == "refusé")
        {
            pc.Registry.Deny(Hklm, state);
        }

        var finding = await pc.RunAsync("M01.appinit");

        Assert.Equal(expected, finding.Status);
        Assert.Equal(current, finding.Current);

        // La marque posée sur l'ancien texte tient toujours, et la correction reste proposée.
        Assert.Equal(secureBoot == "1" ? @"chargées : C:\Outils\hook.dll" : null, finding.FormerCurrent);
        var audit = pc.CreateContext();
        Assert.Contains(pc.Module.Plan(audit, await pc.Module.DetectAsync(audit, CancellationToken.None)), c => c.Id == "M01.appinit");
    }

    [Fact]
    public async Task System_proxy_is_read_from_winhttp_and_unreadable_is_unknown()
    {
        var pc = new M01Pc();
        pc.Proxy.Value = new WinHttpProxy(WinHttpProxyKind.Proxy, "10.0.0.1:3128");
        var proxy = await pc.RunAsync("M01.proxy");
        Assert.Equal(FindingStatus.Problem, proxy.Status);
        Assert.Contains("10.0.0.1:3128", proxy.Current, StringComparison.Ordinal);

        // Le proxy système (WinHTTP) n'apparaît pas dans Paramètres > Proxy : pas de bouton.
        Assert.Null(proxy.SettingsPage);

        var unreadable = new M01Pc();
        unreadable.Proxy.Value = new WinHttpProxy(WinHttpProxyKind.Unknown);
        Assert.Equal(FindingStatus.Unknown, (await unreadable.RunAsync("M01.proxy")).Status);
    }

    [Fact]
    public void The_real_winhttp_proxy_reads_without_rights() =>
        Assert.NotEqual(WinHttpProxyKind.Unknown, new WinHttpProxyReader().Read().Kind);

    [Fact]
    public async Task A_site_sent_to_a_public_address_by_the_hosts_file_is_a_warning_with_its_name_on_screen_only()
    {
        var pc = new M01Pc();
        pc.Files.AddFile(M01Pc.Hosts, "127.0.0.1 localhost\r\n0.0.0.0 ads.example.com\r\n185.0.0.1 www.mabanque.fr\r\n");

        var findings = await pc.RunAsync();

        var finding = Redirects(findings)!;
        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.False(finding.Fixable);
        Assert.Equal("1 site envoyé vers une adresse Internet imposée", finding.Current);
        Assert.Contains("www.mabanque.fr → 185.0.0.1", finding.ScreenOnlyNote, StringComparison.Ordinal);
        Assert.DoesNotContain("ads.example.com", finding.ScreenOnlyNote, StringComparison.Ordinal);
        Assert.DoesNotContain("mabanque", string.Join(' ', finding.Id, finding.Title, finding.Current, finding.Expected, finding.Explanation, finding.Advice), StringComparison.Ordinal);
        Assert.Contains("administrateur", finding.Advice, StringComparison.Ordinal);

        // Le constat des lignes visant Microsoft ne change pas.
        var hosts = findings.Single(f => f.Id == "M01.hosts");
        Assert.Equal(FindingStatus.Ok, hosts.Status);
        Assert.Equal("aucune ligne visant Microsoft", hosts.Current);
    }

    /// <summary>Une marque « voulu » déjà posée sur les lignes visant Microsoft reste valable, et ne cache pas un autre site redirigé.</summary>
    [Fact]
    public async Task Microsoft_lines_and_other_redirected_sites_are_two_findings()
    {
        var pc = new M01Pc();
        pc.Files.AddFile(M01Pc.Hosts, "0.0.0.0 update.microsoft.com\r\n185.0.0.1 www.live.com\r\n185.0.0.1 www.mabanque.fr mabanque.fr\r\n");

        var findings = await pc.RunAsync();

        Assert.Equal(FindingStatus.Problem, findings.Single(f => f.Id == "M01.hosts").Status);
        Assert.Equal("2 lignes visant Microsoft : update.microsoft.com ; www.live.com", findings.Single(f => f.Id == "M01.hosts").Current);
        Assert.Equal("2 sites envoyés vers une adresse Internet imposée", Redirects(findings)!.Current);
    }

    private static Finding? Redirects(IEnumerable<Finding> findings) =>
        findings.SingleOrDefault(f => f.Id.StartsWith("M01.hosts-redirects", StringComparison.Ordinal));

    [Theory]
    [InlineData("185.0.0.1 www.exemple.fr", true)]
    [InlineData("# autre commentaire\r\n185.0.0.1   WWW.exemple.fr", true)]
    [InlineData("185.0.0.1 www.autre.fr", false)]
    [InlineData("185.0.0.2 www.exemple.fr", false)]
    public async Task A_wanted_mark_on_redirected_sites_holds_for_the_same_sites_and_addresses(string later, bool holds)
    {
        var first = new M01Pc();
        first.Files.AddFile(M01Pc.Hosts, "185.0.0.1 www.exemple.fr\r\n");
        var preferences = Maus.Core.Preferences.UserPreferences.Default.Acknowledge(Redirects(await first.RunAsync())!, DateTimeOffset.UtcNow);

        var second = new M01Pc();
        second.Files.AddFile(M01Pc.Hosts, later + "\r\n");
        var finding = Redirects(await second.RunAsync())!;

        Assert.Equal("1 site envoyé vers une adresse Internet imposée", finding.Current);
        Assert.Equal(holds, preferences.AcknowledgementFor(finding) is not null);
    }

    [Fact]
    public async Task The_order_of_the_redirected_sites_does_not_change_the_finding()
    {
        var first = new M01Pc();
        first.Files.AddFile(M01Pc.Hosts, "185.0.0.1 a.exemple.fr\r\n185.0.0.2 b.exemple.fr\r\n");
        var second = new M01Pc();
        second.Files.AddFile(M01Pc.Hosts, "185.0.0.2 b.exemple.fr\r\n185.0.0.1 a.exemple.fr\r\n");

        Assert.Equal(Redirects(await first.RunAsync())!.Id, Redirects(await second.RunAsync())!.Id);
    }

    [Theory]
    [InlineData("0.0.0.0 ads.example.com\r\n127.0.0.1 localhost\r\n")]
    [InlineData("192.168.1.10 nas.maison\r\nfd12:3456::1 nas.maison\r\n# 185.0.0.1 www.exemple.fr\r\n")]
    public async Task Blocked_sites_and_local_addresses_in_the_hosts_file_raise_no_alert(string content)
    {
        var pc = new M01Pc();
        pc.Files.AddFile(M01Pc.Hosts, content);

        Assert.Null(Redirects(await pc.RunAsync()));
    }

    private static Dictionary<string, object?> DefenderParts(string? mode, bool realtime = true, bool? behavior = true, bool? downloads = true, bool? access = true) => new()
    {
        ["AMRunningMode"] = mode,
        ["RealTimeProtectionEnabled"] = realtime,
        ["BehaviorMonitorEnabled"] = behavior,
        ["IoavProtectionEnabled"] = downloads,
        ["OnAccessProtectionEnabled"] = access,
    };

    [Fact]
    public async Task A_stopped_part_of_an_active_defender_is_a_warning_that_names_it()
    {
        var pc = new M01Pc();
        pc.Cim.Answer(RiskyChangesAuditModule.DefenderPartsQuery, CimScopes.Defender, DefenderParts("Normal", behavior: false, downloads: false));

        var findings = await pc.RunAsync();

        var finding = findings.Single(f => f.Id == "M01.defender-parts");
        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.False(finding.Fixable);
        Assert.Equal("à l'arrêt : surveillance du comportement des programmes ; analyse des fichiers téléchargés et des pièces jointes", finding.Current);
        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M01.defender-realtime").Status);
    }

    /// <summary>Le nom de la stratégie reste dans l'explication ; la valeur constatée, la première phrase et le conseil s'en passent.</summary>
    [Theory]
    [InlineData(true, FindingStatus.Warning, "active, mais un réglage imposé à Windows demande de la couper", "Un réglage imposé à Windows demande de couper la protection en temps réel, mais Microsoft Defender indique qu'elle reste active.")]
    [InlineData(false, FindingStatus.Problem, "coupée par un réglage imposé à Windows", "Microsoft Defender est coupé par un réglage imposé à Windows.")]
    public async Task A_policy_against_realtime_protection_is_said_in_plain_words(bool active, FindingStatus status, string current, string why)
    {
        const string Policy = "DisableRealtimeMonitoring";
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", Policy, 1);
        pc.Cim.Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?> { ["RealTimeProtectionEnabled"] = active, ["IsTamperProtected"] = true });

        var findings = await pc.RunAsync();
        var finding = findings.Single(f => f.Id == "M01.defender-realtime");

        Assert.Equal((status, current), (finding.Status, finding.Current));
        Assert.Equal(why, Maus.Core.Simple.SimpleVerdict.WhyOf(finding));
        Assert.EndsWith(Policy + " = 1.", finding.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(Policy, finding.Advice, StringComparison.Ordinal);
        Assert.Equal("Retirer ce réglage : MAUS peut le faire pour vous. Sur un PC géré par une entreprise ou une école, voyez plutôt avec son service informatique."
            + (active ? string.Empty : " Si la protection reste coupée ensuite, réactivez-la dans Sécurité Windows > Protection contre les virus et menaces."), finding.Advice);
        Assert.Contains(pc.Module.Plan(pc.CreateContext(), findings), c => c.Id == "M01.defender-realtime");
    }

    /// <summary>MAUS ne corrige rien sur un PC géré : le conseil n'annonce pas de correction. Le constat, lui, reste le même.</summary>
    [Theory]
    [InlineData(true, FindingStatus.Warning, "active, mais un réglage imposé à Windows demande de la couper")]
    [InlineData(false, FindingStatus.Problem, "coupée par un réglage imposé à Windows")]
    public async Task On_a_managed_pc_the_realtime_policy_advice_points_to_the_it_department(bool active, FindingStatus status, string current)
    {
        var pc = new M01Pc { HardwareManaged = true };
        pc.Registry.Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", 1);
        pc.Cim.Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?> { ["RealTimeProtectionEnabled"] = active, ["IsTamperProtected"] = true });

        var finding = await pc.RunAsync("M01.defender-realtime");

        Assert.Equal((status, current), (finding.Status, finding.Current));
        Assert.DoesNotContain("MAUS peut", finding.Advice, StringComparison.Ordinal);
        Assert.Equal("Si personne ne l'a voulu, signalez-le au service informatique qui gère ce PC.", finding.Advice);
        Assert.DoesNotContain("retirer ce réglage", finding.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Gestion du PC illisible : MAUS n'y corrige rien non plus, le conseil le dit au lieu d'annoncer une correction.</summary>
    [Theory]
    [InlineData("M01.defender-realtime", true)]
    [InlineData("M01.defender-realtime", false)]
    [InlineData("M01.firewall", true)]
    public async Task When_the_management_of_the_pc_is_unknown_no_fix_is_announced(string id, bool active)
    {
        var pc = new M01Pc { ManagementUnknown = true };
        pc.Registry
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", 1)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\WindowsFirewall\PublicProfile", "EnableFirewall", 0);
        pc.Cim.Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?> { ["RealTimeProtectionEnabled"] = active, ["IsTamperProtected"] = true });

        var finding = await pc.RunAsync(id);

        Assert.True(finding.Status is FindingStatus.Warning or FindingStatus.Problem);
        Assert.StartsWith("MAUS n'a pas pu lire si ce PC est géré", finding.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("MAUS peut", finding.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("retirer ce réglage", finding.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Gestion illisible : le réseau coupé hors stratégie se réactive dans Windows, le conseil dit où.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public async Task A_network_turned_off_by_hand_keeps_its_way_back_when_the_management_is_unknown(ushort publicNetwork, bool shown)
    {
        var pc = new M01Pc { ManagementUnknown = true };
        pc.Registry.Set(Hklm, @"SOFTWARE\Policies\Microsoft\WindowsFirewall\DomainProfile", "EnableFirewall", 0);
        pc.Cim.Answer(RiskyChangesAuditModule.FirewallProfileQuery, CimScopes.StandardCimv2, M01Pc.Profile("Domain", 0), M01Pc.Profile("Private", 1), M01Pc.Profile("Public", publicNetwork));

        var finding = await pc.RunAsync("M01.firewall");

        Assert.StartsWith("MAUS n'a pas pu lire si ce PC est géré", finding.Advice, StringComparison.Ordinal);
        Assert.Equal(shown, finding.Advice!.EndsWith("réactivez-le dans Sécurité Windows > Pare-feu et protection du réseau.", StringComparison.Ordinal));
        Assert.DoesNotContain("MAUS peut", finding.Advice, StringComparison.Ordinal);
    }

    /// <summary>Le conseil du pare-feu se passe du nom technique et n'annonce une correction que si MAUS en a une à proposer.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_firewall_advice_is_said_in_plain_words(bool policy)
    {
        var pc = new M01Pc();
        pc.Cim.Answer(RiskyChangesAuditModule.FirewallProfileQuery, CimScopes.StandardCimv2, M01Pc.Profile("Domain", 1), M01Pc.Profile("Private", 1), M01Pc.Profile("Public", 0));
        if (policy)
        {
            pc.Registry.Set(Hklm, @"SOFTWARE\Policies\Microsoft\WindowsFirewall\PublicProfile", "EnableFirewall", 0);
        }

        var findings = await pc.RunAsync();
        var finding = findings.Single(f => f.Id == "M01.firewall");

        Assert.Equal(FindingStatus.Problem, finding.Status);
        Assert.DoesNotContain("EnableFirewall", finding.Advice, StringComparison.Ordinal);
        Assert.Contains("Sécurité Windows > Pare-feu et protection du réseau", finding.Advice, StringComparison.Ordinal);
        Assert.Equal(policy, finding.Advice!.Contains("Retirer ce réglage : MAUS peut le faire pour vous.", StringComparison.Ordinal));
        Assert.Equal(policy, pc.Module.Plan(pc.CreateContext(), findings).Any(c => c.Id == "M01.firewall"));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)] // Déjà active : ne pas conseiller de l'activer.
    [InlineData(false, true, false)] // PC géré : le réglage relève du service informatique.
    public async Task The_advice_for_a_stopped_part_fits_this_pc(bool tamperProtected, bool managed, bool activate)
    {
        var pc = new M01Pc { HardwareManaged = managed };
        pc.Cim
            .Answer(RiskyChangesAuditModule.DefenderStatusQuery, CimScopes.Defender, new Dictionary<string, object?> { ["RealTimeProtectionEnabled"] = true, ["IsTamperProtected"] = tamperProtected })
            .Answer(RiskyChangesAuditModule.DefenderPartsQuery, CimScopes.Defender, DefenderParts("Normal", access: false));

        var finding = await pc.RunAsync("M01.defender-parts");

        Assert.Equal(FindingStatus.Warning, finding.Status);
        Assert.Equal(activate, finding.Advice!.Contains("Activez « Protection contre les falsifications »", StringComparison.Ordinal));
        Assert.Equal(managed, finding.Advice.Contains("service informatique", StringComparison.Ordinal));
        Assert.Contains("Redémarrez le PC", finding.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Defender_parts_are_not_judged_when_defender_steps_back_or_cannot_be_read()
    {
        var silent = new[]
        {
            DefenderParts("Normal"),
            DefenderParts("Normal", behavior: null, downloads: null, access: null),
            DefenderParts("Normal", realtime: false, behavior: false, downloads: false, access: false),
            DefenderParts("Passive Mode", behavior: false, downloads: false, access: false),
            DefenderParts("EDR Block Mode", behavior: false),
            DefenderParts(null, behavior: false),
        };
        foreach (var row in silent)
        {
            var pc = new M01Pc();
            pc.Cim.Answer(RiskyChangesAuditModule.DefenderPartsQuery, CimScopes.Defender, row);
            Assert.DoesNotContain(await pc.RunAsync(), f => f.Id == "M01.defender-parts");
        }

        // Un autre antivirus est en marche : l'état des protections de Defender n'est pas un problème.
        var other = new M01Pc();
        other.Cim
            .Answer(M01Pc.AntivirusQuery, CimScopes.SecurityCenter2, M01Pc.Product("Windows Defender", 393472u), M01Pc.Product("ESET Security", 266240u))
            .Answer(RiskyChangesAuditModule.DefenderPartsQuery, CimScopes.Defender, DefenderParts("Normal", behavior: false));
        Assert.DoesNotContain(await other.RunAsync(), f => f.Id == "M01.defender-parts");

        // Requête refusée ou propriété inconnue : l'état principal reste lu.
        var unreadable = new M01Pc();
        unreadable.Cim.Throw(RiskyChangesAuditModule.DefenderPartsQuery, new DataSourceUnavailableException("absent"), CimScopes.Defender);
        var findings = await unreadable.RunAsync();
        Assert.DoesNotContain(findings, f => f.Id == "M01.defender-parts");
        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M01.defender-realtime").Status);
    }

    [Fact]
    public async Task Hosts_file_without_microsoft_lines_or_absent_is_compliant()
    {
        var pc = new M01Pc();
        pc.Files.AddFile(M01Pc.Hosts, "127.0.0.1 localhost\r\n0.0.0.0 ads.example.com\r\n# 0.0.0.0 microsoft.com\r\n");
        Assert.Equal(FindingStatus.Ok, (await pc.RunAsync("M01.hosts")).Status);

        var context = TestContext.Create(files: new FakeFiles());
        var findings = await new RiskyChangesAuditModule(new FakeSignatureVerifier(), M01Pc.WindowsDirectory, startup: new M12Startup.FakeStartupEnvironment()).DetectAsync(context, CancellationToken.None);
        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M01.hosts").Status);
    }

    [Fact]
    public async Task WebView2_and_edge_presence()
    {
        var noEdge = new M01Pc();
        noEdge.Registry.Set(Hklm, M01Pc.Edge, "pv", null);
        Assert.Equal(FindingStatus.Info, (await noEdge.RunAsync("M01.webview2")).Status);

        var userWebView = new M01Pc();
        userWebView.Registry
            .Set(Hklm, M01Pc.WebView2, "pv", null)
            .Set(Hkcu, @"Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}", "pv", "139.0.1.0");
        Assert.Equal(FindingStatus.Ok, (await userWebView.RunAsync("M01.webview2")).Status);
    }

    [Fact]
    public async Task Empty_package_inventory_is_unknown()
    {
        var pc = new M01Pc();
        pc.Packages.Packages.Clear();

        Assert.Equal(FindingStatus.Unknown, (await pc.RunAsync("M01.system-apps")).Status);
    }

    /// <summary>En mode BIOS hérité, activer Secure Boot n'est pas possible tel quel : une information, sans conseil de réglage.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(null)]
    public async Task Secure_boot_advice_follows_the_startup_mode(int? mode)
    {
        foreach (int? value in new int?[] { 0, null })
        {
            var pc = new M01Pc { StartupMode = mode };
            pc.Registry.Set(Hklm, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", value);
            var finding = await pc.RunAsync("M01.secure-boot");

            if (mode == 1)
            {
                Assert.Equal(FindingStatus.Info, finding.Status);
                Assert.Equal("sans objet : PC démarré en mode BIOS hérité (CSM)", finding.Current);
                Assert.Equal(value == 0 ? "désactivé" : null, finding.FormerCurrent);
                Assert.Contains("continue de recevoir ses correctifs", finding.Explanation, StringComparison.Ordinal);
                Assert.StartsWith("Ne désactivez pas le CSM", finding.Advice, StringComparison.Ordinal);
                Assert.DoesNotContain("Activez « Secure Boot »", finding.Advice, StringComparison.Ordinal);
            }
            else if (value == 0)
            {
                Assert.Equal((FindingStatus.Warning, "désactivé"), (finding.Status, finding.Current));
                Assert.Contains("Notez d'abord votre clé de récupération BitLocker", finding.Advice, StringComparison.Ordinal);
                Assert.Contains("Activez « Secure Boot »", finding.Advice, StringComparison.Ordinal);
                Assert.Contains("remettez le réglage d'avant", finding.Advice, StringComparison.Ordinal);
                Assert.Equal(mode is null, finding.Advice!.Contains("Informations système", StringComparison.Ordinal));
                Assert.Contains("demande un PC capable de l'utiliser", finding.Explanation, StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal(FindingStatus.Unknown, finding.Status);
                Assert.Equal(mode is null, finding.Explanation.Contains("BIOS hérité", StringComparison.Ordinal));
            }
        }
    }

    [Theory]
    [InlineData("Microsoft Corporation", "Virtual Machine", true)]
    [InlineData("Microsoft Corporation", "Surface Laptop 7", false)]
    public async Task Secure_boot_of_a_virtual_machine_is_not_sent_to_a_motherboard(string maker, string model, bool isVirtual)
    {
        var pc = new M01Pc { StartupMode = 2, Manufacturer = maker, Model = model };
        pc.Registry.Set(Hklm, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", 0);

        var finding = await pc.RunAsync("M01.secure-boot");

        Assert.Equal((FindingStatus.Warning, "désactivé"), (finding.Status, finding.Current));
        Assert.Contains("Notez d'abord votre clé de récupération BitLocker", finding.Advice, StringComparison.Ordinal);
        Assert.Equal(isVirtual, finding.Advice!.Contains("paramètres de cette machine virtuelle", StringComparison.Ordinal));
        Assert.Equal(!isVirtual, finding.Advice.Contains("carte mère", StringComparison.Ordinal));

        pc.StartupMode = 1;
        var legacy = await pc.RunAsync("M01.secure-boot");
        Assert.Equal((FindingStatus.Info, isVirtual), (legacy.Status, legacy.Advice!.Contains("cette machine virtuelle", StringComparison.Ordinal)));
        Assert.Equal(!isVirtual, legacy.Advice.Contains("dans le BIOS", StringComparison.Ordinal));
        Assert.Contains("MBR2GPT", legacy.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Boot_configuration_failures_and_legacy_boot()
    {
        var failed = new M01Pc();
        failed.Commands.Answer("bcdedit.exe /enum {current}", "Accès refusé.", exitCode: 1);
        failed.Registry.Set(Hklm, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", null);
        var findings = await failed.RunAsync();
        Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M01.boot-timer").Status);
        Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M01.secure-boot").Status);
        Assert.Equal(FindingStatus.Ok, findings.Single(f => f.Id == "M01.dep").Status);

        // Ni bcdedit ni le registre, avec les droits : Windows n'a rien refusé, et relancer MAUS en administrateur ne changerait rien.
        failed.Registry.Set(Hklm, @"SYSTEM\CurrentControlSet\Control", "SystemStartOptions", null);
        foreach (var id in new[] { "M01.driver-signing", "M01.boot-timer" })
        {
            var unread = await failed.RunAsync(id);
            Assert.Equal((FindingStatus.Unknown, "Configuration de démarrage illisible (bcdedit)."), (unread.Status, unread.Explanation));
        }

        var nx = new M01Pc();
        nx.Commands.Answer("bcdedit.exe /enum {current}", M01Pc.BcdCurrent.Replace("OptIn", "AlwaysOff", StringComparison.Ordinal) + "nointegritychecks       Oui\r\n");
        var boot = await nx.RunAsync();
        Assert.Equal(FindingStatus.Problem, boot.Single(f => f.Id == "M01.dep").Status);
        Assert.Contains("nointegritychecks", boot.Single(f => f.Id == "M01.driver-signing").Current, StringComparison.Ordinal);

        // Valeur traduite dans une langue inconnue de MAUS : indéterminé, pas « valeurs par défaut » en vert.
        var polish = new M01Pc();
        polish.Commands.Answer("bcdedit.exe /enum {current}", M01Pc.BcdCurrent + "useplatformclock        Tak\r\n");
        var timer = await polish.RunAsync("M01.boot-timer");
        Assert.Equal(FindingStatus.Unknown, timer.Status);
        Assert.Contains("useplatformclock", timer.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Denied_policy_keys_give_admin_required_without_failing_the_module()
    {
        var pc = new M01Pc();
        pc.Registry.Deny(Hklm, M01Pc.WuPolicy).Deny(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\System");

        var findings = await pc.RunAsync();

        Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M01.wu-server").Status);
        Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M01.wu-target-version").Status);
        Assert.Equal(FindingStatus.Unknown, findings.Single(f => f.Id == "M01.smartscreen").Status);
        Assert.Equal(35, findings.Count);
    }

    [Fact]
    public async Task Residual_policies_to_review_are_all_listed()
    {
        var pc = new M01Pc();
        var names = Enumerable.Range(1, 23).Select(i => $"Reglage{i:00}").ToList();
        foreach (var name in names)
        {
            pc.Registry.Set(Hklm, M01Pc.Policies + @"\Windows\Explorer", name, 1);
        }

        var finding = await pc.RunAsync("M01.residual-policies");

        Assert.All(names, name => Assert.Contains(@"Windows\Explorer\" + name, finding.Explanation, StringComparison.Ordinal));
        Assert.True(finding.ExplanationHasPcData);

        // « Constaté » garde les cinq premières : les marques « voulu » le comparent mot pour mot.
        Assert.StartsWith("23 valeur(s) : ", finding.Current, StringComparison.Ordinal);
        Assert.EndsWith("et 18 autre(s)", finding.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Accepted_policies_are_not_residual()
    {
        var pc = new M01Pc();
        pc.Registry
            .Set(Hklm, M01Pc.Policies + @"\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1)
            .Set(Hklm, M01Pc.Policies + @"\Dsh", "AllowNewsAndInterests", 0)
            .Set(Hklm, M01Pc.Policies + @"\Windows\System", "EnableSmartScreen", 1)
            .Set(Hklm, M01Pc.Policies + @"\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1);

        Assert.Equal(FindingStatus.Ok, (await pc.RunAsync("M01.residual-policies")).Status);
        Assert.True(RiskyChangesAuditModule.IsAcceptedPolicy(@"Edge\HideFirstRunExperience"));
        Assert.False(RiskyChangesAuditModule.IsAcceptedPolicy(@"Windows\System\DisableCMD"));
        Assert.False(RiskyChangesAuditModule.IsAcceptedPolicy(@"EdgeUpdateX\Foo"));
    }

    private const string ChromeForced = @"SOFTWARE\Policies\Google\Chrome\ExtensionInstallForcelist";
    private const string EdgeForced = M01Pc.Policies + @"\Edge\ExtensionInstallForcelist";
    private const string FirstExtension = "abcdefghijklmnopabcdefghijklmnop";
    private const string SecondExtension = "bcdefghijklmnopabcdefghijklmnopa";

    [Fact]
    public async Task Extensions_forced_on_a_browser_are_counted_and_identified()
    {
        var pc = new M01Pc();
        pc.Registry
            .Set(Hklm, ChromeForced, "1", FirstExtension + ";https://exemple.test/crx")
            .Set(Hklm, ChromeForced, "2", SecondExtension)
            .Set(Hklm, EdgeForced, "1", FirstExtension);

        var finding = await pc.RunAsync("M01.forced-extensions");

        Assert.Equal((FindingStatus.Improvable, Severity.Low, false), (finding.Status, finding.Severity, finding.Fixable));
        Assert.Equal("Google Chrome : 2 ; Microsoft Edge : 1", finding.Current);
        Assert.Contains($"Identifiants : Google Chrome : {FirstExtension}, {SecondExtension} ; Microsoft Edge : {FirstExtension}.", finding.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("exemple.test", finding.Explanation, StringComparison.Ordinal);

        // Une marque « voulu » porte sur ces extensions-là, pas sur leur nombre.
        var marked = UserPreferences.Default.Acknowledge(finding, DateTimeOffset.UnixEpoch);
        Assert.NotNull(marked.AcknowledgementFor(await pc.RunAsync("M01.forced-extensions")));
        pc.Registry.Set(Hklm, EdgeForced, "1", SecondExtension);
        Assert.Null(marked.AcknowledgementFor(await pc.RunAsync("M01.forced-extensions")));

        Assert.Contains("le navigateur ne les a pas installées", finding.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("pas reconnu", finding.Explanation, StringComparison.Ordinal);

        // Les stratégies d'Edge et de Chrome ne sont pas comptées une seconde fois.
        Assert.Equal(FindingStatus.Ok, (await pc.RunAsync("M01.residual-policies")).Status);
    }

    /// <summary>Rien dans la liste : une information qui dit la limite de la lecture. Valeurs inconnues ou clé refusée : « indéterminé ».</summary>
    [Fact]
    public async Task No_forced_extension_is_an_information_and_an_unread_list_is_undetermined()
    {
        var none = await new M01Pc().RunAsync("M01.forced-extensions");
        Assert.Equal((FindingStatus.Info, "aucune dans la liste ExtensionInstallForcelist"), (none.Status, none.Current));
        Assert.Contains("une extension imposée autrement ne se voit pas ici", none.Explanation, StringComparison.Ordinal);

        var unknown = new M01Pc();
        unknown.Registry.Set(Hklm, ChromeForced, "1", "?");
        Assert.Equal(FindingStatus.Unknown, (await unknown.RunAsync("M01.forced-extensions")).Status);

        var denied = new M01Pc();
        denied.Registry.Deny(Hklm, ChromeForced);
        Assert.Equal(FindingStatus.Unknown, (await denied.RunAsync("M01.forced-extensions")).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_unknown_value_next_to_a_forced_extension_is_said_and_not_counted(bool managed)
    {
        var pc = new M01Pc { HardwareManaged = managed };
        pc.Registry.Set(Hklm, ChromeForced, "1", FirstExtension).Set(Hklm, ChromeForced, "2", "?");

        var finding = await pc.RunAsync("M01.forced-extensions");

        Assert.Equal("Google Chrome : 1", finding.Current);
        Assert.EndsWith("MAUS n'a pas reconnu certaines valeurs de cette liste : elles ne sont pas comptées.", finding.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task On_a_managed_pc_forced_extensions_are_an_information()
    {
        var pc = new M01Pc { HardwareManaged = true };
        pc.Registry.Set(Hklm, EdgeForced, "1", FirstExtension);

        var finding = await pc.RunAsync("M01.forced-extensions");

        Assert.Equal((FindingStatus.Info, "Microsoft Edge : 1", null), (finding.Status, finding.Current, finding.Advice));
    }
}
