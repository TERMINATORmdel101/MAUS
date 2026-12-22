using Maus.Core.Fixes;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M01Audit;

public class RiskyChangesFixTests
{
    private const RegistryHive Hklm = RegistryHive.LocalMachine;

    /// <summary>PC passé par un script de « debloat » : tout ce que MAUS sait remettre par le registre.</summary>
    private static M01Pc Debloated()
    {
        var pc = new M01Pc();
        pc.Services["wuauserv"] = 4;
        pc.Services["CryptSvc"] = 4;
        pc.Registry
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware", 1)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", 0)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\System", "ShellSmartScreenLevel", "Warn")
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "NoAutoUpdate", 1)
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "UseWUServer", 1)
            .Set(Hklm, M01Pc.WuPolicy, "WUServer", "http://127.0.0.1:8530")
            .Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersion", 1)
            .Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersionInfo", "23H2")
            .Set(Hklm, M01Pc.UacKey, "EnableLUA", 0)
            .Set(Hklm, M01Pc.UacKey, "ConsentPromptBehaviorAdmin", 0)
            .Set(Hklm, M01Pc.Winlogon, "Shell", "explorer.exe, C:\\ProgramData\\x\\evil.exe")
            .Set(Hklm, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", 0)
            .Set(Hklm, M01Pc.AppInit, "AppInit_DLLs", "C:\\ProgramData\\x\\evil.dll")
            .Set(Hklm, M01Pc.AppInit, "LoadAppInit_DLLs", 1)
            .Set(Hklm, M01Pc.Ifeo + @"\taskmgr.exe", "Debugger", "C:\\Tools\\procexp.exe")
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\WindowsFirewall\PublicProfile", "EnableFirewall", 0);
        return pc;
    }

    private static readonly string[] OtherServices = ["UsoSvc", "WaaSMedicSvc", "BITS", "TrustedInstaller", "Audiosrv", "WSearch", "WinDefend", "mpssvc"];

    private static async Task<IReadOnlyList<PlannedChange>> PlanAsync(M01Pc pc)
    {
        var audit = pc.CreateContext();
        return pc.Module.Plan(audit, await pc.Module.DetectAsync(audit, CancellationToken.None));
    }

    /// <summary>Un titre se comprend sans connaître Windows : le nom du service est dans la description, celui de la valeur dans « Plus de détails ».</summary>
    [Fact]
    public async Task Titles_are_in_plain_words_and_each_fix_says_its_own_gain()
    {
        var pc = Debloated();
        foreach (var name in OtherServices)
        {
            pc.Services[name] = 4;
        }

        var plan = await PlanAsync(pc);
        var services = plan.Where(c => c.FindingId is "M01.wu-services" or "M01.core-services").ToList();

        Assert.Equal(10, services.Count);
        Assert.Equal(10, services.Select(c => c.Title).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("Réactiver un service de Windows : Windows Update", plan.Single(c => c.Id == "M01.wu-services.wuauserv").Title);
        Assert.All(services, c =>
        {
            var name = c.Id[(c.Id.LastIndexOf('.') + 1)..];
            Assert.StartsWith("Réactiver un service de Windows : ", c.Title, StringComparison.Ordinal);
            Assert.DoesNotContain(name, c.Title, StringComparison.Ordinal);
            Assert.Contains(name, c.Description, StringComparison.Ordinal);
        });
        Assert.Equal("Réactiver la demande d'autorisation de Windows (UAC)", plan.Single(c => c.Id == "M01.uac").Title);
        Assert.StartsWith("Rétablir Microsoft Defender", plan.Single(c => c.Id == "M01.defender-policy").Title, StringComparison.Ordinal);
        Assert.All(plan.SelectMany(c => c.Writes.Select(w => (c.Title, w.Key.Name))), x => Assert.DoesNotContain(x.Name!, x.Title, StringComparison.Ordinal));

        Assert.All(plan, c => Assert.False(string.IsNullOrWhiteSpace(c.Gain), c.Id));
        Assert.All(plan.Where(c => c.Gain!.Contains("mises à jour", StringComparison.Ordinal)),
            c => Assert.True(c.Id.StartsWith("M01.wu-", StringComparison.Ordinal) || c.Id == "M01.core-services.TrustedInstaller", c.Id));
    }

    /// <summary>Des valeurs présentes mais inactives ne bloquaient rien : la correction n'annonce pas la fin d'un blocage.</summary>
    [Fact]
    public async Task Inactive_update_values_are_leftovers_and_the_fix_says_so()
    {
        const string Leftover = "Il ne reste plus de trace de ce blocage.";
        var inactive = new M01Pc();
        inactive.Registry
            .Set(Hklm, M01Pc.WuPolicy, "WUServer", "http://127.0.0.1:8530")
            .Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersionInfo", "24H2");
        var active = new M01Pc();
        active.Registry
            .Set(Hklm, M01Pc.WuPolicy, "WUServer", "http://127.0.0.1:8530")
            .Set(Hklm, M01Pc.WuPolicy + @"\AU", "UseWUServer", 1)
            .Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersionInfo", "24H2")
            .Set(Hklm, M01Pc.WuPolicy, "TargetReleaseVersion", 1);

        var leftovers = await PlanAsync(inactive);
        var blocks = await PlanAsync(active);

        Assert.Equal(["M01.wu-server", "M01.wu-target-version"], leftovers.Select(c => c.Id).Order(StringComparer.Ordinal));
        Assert.All(leftovers, c => Assert.Equal(Leftover, c.Gain));
        Assert.All(leftovers, c => Assert.EndsWith("Seules, elles sont inactives.", c.Description, StringComparison.Ordinal));
        Assert.Equal("Les mises à jour ne dépendent plus de ce serveur.", blocks.Single(c => c.Id == "M01.wu-server").Gain);
        Assert.Equal("Les nouvelles versions de Windows peuvent de nouveau s'installer.", blocks.Single(c => c.Id == "M01.wu-target-version").Gain);

        // Les écritures ne changent pas : seuls les mots suivent ce qui a été lu.
        foreach (var change in leftovers)
        {
            Assert.Equal(blocks.Single(c => c.Id == change.Id).Writes, change.Writes);
        }
    }

    /// <summary>Durée de pause allongée sans pause en cours : les mises à jour n'étaient pas retenues, la correction ne dit pas le contraire.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("2026-01-01T10:00:00Z", false)]
    [InlineData("2026-10-04T10:00:00Z", true)]
    public async Task The_pause_fix_speaks_of_held_updates_only_during_a_pause(string? expiry, bool paused)
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, M01Pc.UxSettings, "FlightSettingsMaxPauseDays", 7300);
        if (expiry is not null)
        {
            pc.Registry.Set(Hklm, M01Pc.UxSettings, "PauseUpdatesExpiryTime", expiry);
        }

        var change = Assert.Single(await PlanAsync(pc));

        Assert.Equal(paused ? "Les correctifs de sécurité ne sont plus retenus par cette pause." : "Une pause des mises à jour ne peut plus dépasser la durée prévue par Windows.", change.Gain);
        Assert.Equal(paused, change.Title == "Reprendre les mises à jour");
        Assert.Equal(paused, change.Description.Contains("pause en cours", StringComparison.Ordinal));
    }

    /// <summary>La valeur peut être présente sans rien couper : ni le gain ni le titre ne disent alors qu'elle coupait Defender.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task The_defender_fixes_stay_true_whatever_the_value_read(int value)
    {
        var pc = new M01Pc();
        pc.Registry
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware", value)
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", value);
        pc.Cim.Answer(Maus.Core.Modules.M01Audit.RiskyChangesAuditModule.DefenderStatusQuery, Maus.Core.Platform.CimScopes.Defender,
            new Dictionary<string, object?> { ["RealTimeProtectionEnabled"] = false, ["IsTamperProtected"] = true });

        var plan = await PlanAsync(pc);

        // À 0, la stratégie demande de laisser Defender allumé : il n'y a rien à retirer.
        var realtime = plan.Single(c => c.Id == "M01.defender-realtime");
        var policy = plan.Where(c => c.Id == "M01.defender-policy").ToList();
        Assert.Equal(value, policy.Count);
        Assert.All([realtime, .. policy], c =>
        {
            Assert.EndsWith("se règle dans Sécurité Windows.", c.Gain, StringComparison.Ordinal);
            Assert.DoesNotContain("coupe", c.Gain, StringComparison.Ordinal);
        });
        Assert.Equal(value == 1, realtime.Title.Contains("coupe", StringComparison.Ordinal));
    }

    /// <summary>La stratégie demande de couper la protection, mais Defender la dit active : le titre suit ce que l'audit a lu.</summary>
    [Theory]
    [InlineData(true, "Supprimer la stratégie qui règle la protection en temps réel")]
    [InlineData(false, "Supprimer la stratégie qui coupe la protection en temps réel")]
    [InlineData(null, "Supprimer la stratégie qui coupe la protection en temps réel")]
    public async Task The_realtime_fix_says_cut_only_when_the_protection_is_cut(bool? active, string title)
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", 1);
        pc.Cim.Answer(Maus.Core.Modules.M01Audit.RiskyChangesAuditModule.DefenderStatusQuery, Maus.Core.Platform.CimScopes.Defender,
            new Dictionary<string, object?> { ["RealTimeProtectionEnabled"] = active, ["IsTamperProtected"] = true });

        Assert.Equal(title, (await PlanAsync(pc)).Single(c => c.Id == "M01.defender-realtime").Title);
    }

    /// <summary>Les deux corrections de l'UAC emploient le même mot.</summary>
    [Fact]
    public async Task Both_uac_fixes_speak_of_the_same_prompt()
    {
        var plan = await PlanAsync(Debloated());

        Assert.All([plan.Single(c => c.Id == "M01.uac"), plan.Single(c => c.Id == "M01.uac-prompt")],
            c => Assert.Contains("demande d'autorisation de Windows (UAC)", c.Title, StringComparison.Ordinal));
    }

    /// <summary>L'UAC et sa demande coupés tous les deux : remettre l'UAC seul ne fait rien demander, et sa correction le dit, avec le nom de l'autre.</summary>
    [Theory]
    [InlineData(0, false, true)]
    [InlineData(5, false, false)]
    [InlineData(0, true, false)] // l'autre correction n'est plus proposée : la citer enverrait chercher ce qui n'est pas là
    public async Task The_uac_fix_says_when_the_prompt_needs_its_own_fix(int consent, bool wanted, bool said)
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, M01Pc.UacKey, "EnableLUA", 0).Set(Hklm, M01Pc.UacKey, "ConsentPromptBehaviorAdmin", consent);
        var audit = pc.CreateContext();
        var findings = await pc.Module.DetectAsync(audit, CancellationToken.None);
        if (wanted)
        {
            findings = [.. findings.Select(f => f.Id == "M01.uac-prompt" ? f with { Status = FindingStatus.Info, AcknowledgedFrom = f.Status } : f)];
        }

        var plan = pc.Module.Plan(audit, findings);
        var uac = plan.Single(c => c.Id == "M01.uac");

        Assert.Equal(said, plan.Any(c => c.Id == "M01.uac-prompt"));
        Assert.Equal(said, uac.Risk is not null);
        if (said)
        {
            Assert.Contains("« " + plan.Single(c => c.Id == "M01.uac-prompt").Title + " »", uac.Risk, StringComparison.Ordinal);

            // Cette phrase se lit aussi sur la feuille de l'accueil simple : elle dit comment arriver à la page Corrections.
            Assert.EndsWith(AdviceTexts.FromSimpleHome, uac.Risk, StringComparison.Ordinal);
        }

        // Vrai dans tous les cas : le gain ne promet pas une demande.
        Assert.Equal("Les programmes que vous ouvrez ne reçoivent plus d'emblée les droits administrateur.", uac.Gain);
    }

    /// <summary>La Protection de l'administrateur demande toujours un accord : l'UAC remis, Windows demande, et la correction ne dit pas le contraire.</summary>
    [Theory]
    [InlineData(9278, 2, false)]
    [InlineData(9278, 1, true)]
    [InlineData(9277, 2, true)] // ce Windows n'a pas encore cette protection : le choix ne compte pas
    public async Task The_uac_fix_does_not_say_windows_stays_silent_with_administrator_protection(int revision, int mode, bool said)
    {
        var pc = new M01Pc { Windows = new Maus.Core.Platform.WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, revision) };
        pc.Registry
            .Set(Hklm, M01Pc.UacKey, "EnableLUA", 0)
            .Set(Hklm, M01Pc.UacKey, "ConsentPromptBehaviorAdmin", 0)
            .Set(Hklm, M01Pc.UacKey, "TypeOfAdminApprovalMode", mode);

        var plan = await PlanAsync(pc);

        Assert.Contains(plan, c => c.Id == "M01.uac-prompt");
        Assert.Equal(said, plan.Single(c => c.Id == "M01.uac").Risk is not null);
    }

    /// <summary>« Profil » désigne déjà les choix en un clic de la page Corrections, et « stratégie » s'explique là où elle est retirée.</summary>
    [Fact]
    public async Task The_firewall_fix_explains_what_a_policy_is()
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, @"SOFTWARE\Policies\Microsoft\WindowsFirewall\PublicProfile", "EnableFirewall", 0);

        var description = (await PlanAsync(pc)).Single(c => c.Id == "M01.firewall").Description;

        Assert.StartsWith("Une stratégie est un réglage imposé à Windows.", description, StringComparison.Ordinal);
        Assert.DoesNotContain("profil", description, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Un programme que l'écran de connexion peut ouvrir a son propre avertissement, sans l'exemple du Gestionnaire des tâches.</summary>
    [Theory]
    [InlineData("sethc.exe", true, "sethc.exe (touches rémanentes) est")]
    [InlineData("Utilman.exe", true, "Utilman.exe est")]
    [InlineData("taskmgr.exe", false, "taskmgr.exe (Gestionnaire des tâches) est")]
    public async Task A_replaced_sign_in_program_has_a_firmer_warning(string program, bool signIn, string description)
    {
        var pc = new M01Pc();
        pc.Registry.Set(Hklm, M01Pc.Ifeo + @"\" + program, "Debugger", @"C:\Tools\other.exe");

        var change = Assert.Single(await PlanAsync(pc));

        Assert.False(change.Recommended);
        Assert.Equal(description + @" actuellement remplacé par : C:\Tools\other.exe", change.Description);
        Assert.Equal(signIn, change.Warning!.Contains("écran de connexion", StringComparison.Ordinal));
        Assert.Equal(signIn, change.Warning.Contains("analyse antivirus complète", StringComparison.Ordinal));
        Assert.Equal(!signIn, change.Warning.Contains("Gestionnaire des tâches", StringComparison.Ordinal));
    }

    /// <summary>Ouverture de session et fichier chargé partout : la carte montre ce qui a été trouvé, dans la correction qui le retire.</summary>
    [Fact]
    public async Task The_fix_shows_what_was_found_on_this_pc()
    {
        var pc = new M01Pc();
        pc.Registry
            .Set(Hklm, M01Pc.Winlogon, "Shell", @"explorer.exe, C:\Tools\one.exe")
            .Set(RegistryHive.CurrentUser, M01Pc.Winlogon, "Shell", @"C:\Tools\two.exe")
            .Set(Hklm, M01Pc.AppInit, "AppInit_DLLs", @"C:\Tools\three.dll");

        var plan = await PlanAsync(pc);

        Assert.EndsWith(@"Trouvé sur ce PC : explorer.exe, C:\Tools\one.exe", plan.Single(c => c.Id == "M01.winlogon").Description, StringComparison.Ordinal);
        Assert.EndsWith(@"Trouvé sur ce PC : C:\Tools\two.exe", plan.Single(c => c.Id == "M01.winlogon.profile").Description, StringComparison.Ordinal);
        Assert.EndsWith(@"Trouvé sur ce PC : C:\Tools\three.dll", plan.Single(c => c.Id == "M01.appinit").Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_kind_of_fix_round_trips_and_only_writes_allowed_keys()
    {
        const string Wow = @"SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion";
        var pc = Debloated();
        foreach (var name in OtherServices)
        {
            pc.Services[name] = 4;
        }

        pc.Registry
            .Set(Hklm, M01Pc.UxSettings, "PauseUpdatesExpiryTime", "2046-01-01T00:00:00Z")
            .Set(Hklm, @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", 1)
            .Set(RegistryHive.CurrentUser, M01Pc.Winlogon, "Shell", @"C:\ProgramData\x\evil.exe")
            .Set(Hklm, M01Pc.Winlogon, "Userinit", @"C:\Windows\system32\userinit.exe,C:\ProgramData\x\evil.exe,")
            .Set(Hklm, Wow + @"\Windows", "AppInit_DLLs", @"C:\ProgramData\x\evil32.dll")
            .Set(Hklm, Wow + @"\Windows", "LoadAppInit_DLLs", 1)
            .Set(Hklm, M01Pc.Ifeo + @"\sethc.exe", "Debugger", @"C:\x\cmd.exe")
            .Set(Hklm, Wow + @"\Image File Execution Options\sethc.exe", "Debugger", @"C:\x\cmd.exe");
        var audit = pc.CreateContext();

        var (plan, _) = await Maus.Core.Tests.Fixes.RoundTrip.AssertAsync(pc.Module, audit, pc.Registry);

        // Le même programme détourné sous les deux clés ne donne qu'une correction, qui les remet toutes les deux.
        Assert.Equal(2, plan.Single(c => c.Id == "M01.ifeo-debugger.sethc.exe").Writes.Count);
        Assert.Contains(plan, c => c.Id == "M01.wu-pause");
        Assert.Contains(plan, c => c.Id == "M01.defender-realtime");

        // Tout le PC d'un côté, le profil de l'autre : même constat, même avertissement, même effet.
        var forWholePc = plan.Single(c => c.Id == "M01.winlogon");
        var inProfile = plan.Single(c => c.Id == "M01.winlogon.profile");
        Assert.Equal(["Shell", "Userinit"], forWholePc.Writes.Select(w => w.Key.Name));
        Assert.False(forWholePc.IsUserScoped);
        Assert.Equal("Shell", Assert.Single(inProfile.Writes).Key.Name);
        Assert.True(inProfile.IsUserScoped);
        Assert.Equal("M01.winlogon", inProfile.FindingId);
        Assert.Equal((forWholePc.Warning, forWholePc.Effect, forWholePc.Recommended), (inProfile.Warning, inProfile.Effect, inProfile.Recommended));
        Assert.DoesNotContain(plan, c => c.IsUserScoped && c.Writes.Any(w => !w.Key.IsUserScoped));
        Assert.All(OtherServices, name => Assert.Contains(plan, c => c.Id.EndsWith("." + name, StringComparison.Ordinal)));
        Assert.All(plan.SelectMany(c => c.Writes), w => Assert.True(SettingAllowlist.Allows(w.Key), w.Key.Describe()));
    }

    [Fact]
    public async Task No_fix_ever_targets_ucpd()
    {
        var pc = new M01Pc();
        pc.Services["UCPD"] = 4;
        var audit = pc.CreateContext();

        var plan = pc.Module.Plan(audit, await pc.Module.DetectAsync(audit, CancellationToken.None));

        Assert.DoesNotContain(plan.SelectMany(c => c.Writes), w => (w.Key.Path ?? string.Empty).Contains("UCPD", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Debloated_pc_round_trip_returns_to_the_initial_state()
    {
        var pc = Debloated();
        var audit = pc.CreateContext();

        var (plan, _) = await Maus.Core.Tests.Fixes.RoundTrip.AssertAsync(pc.Module, audit, pc.Registry);

        Assert.Contains(plan, c => c.Id == "M01.wu-services.wuauserv" && c.FindingId == "M01.wu-services");
        Assert.Contains(plan, c => c.Id == "M01.core-services.CryptSvc");
        Assert.Equal(2, plan.Single(c => c.Id == "M01.smartscreen").Writes.Count);
        Assert.True(plan.Single(c => c.Id == "M01.uac").Recommended);
        Assert.False(plan.Single(c => c.Id == "M01.defender-policy").Recommended);
        Assert.False(plan.Single(c => c.Id == "M01.ifeo-debugger.taskmgr.exe").Recommended);
        Assert.Equal(ChangeEffect.Restart, plan.Single(c => c.Id == "M01.uac").Effect);
    }

    [Fact]
    public async Task Policy_deletions_warn_when_a_local_policy_file_exists()
    {
        var pc = Debloated();
        pc.Files.AddFile(@"C:\Windows\System32\GroupPolicy\Machine\Registry.pol");
        var audit = pc.CreateContext();

        var plan = pc.Module.Plan(audit, await pc.Module.DetectAsync(audit, CancellationToken.None));

        Assert.Contains("Registry.pol", plan.Single(c => c.Id == "M01.wu-server").Risk, StringComparison.Ordinal);
        Assert.Null(plan.Single(c => c.Id == "M01.uac-prompt").Risk);
    }

    [Fact]
    public async Task Clean_pc_gets_no_change()
    {
        var pc = new M01Pc();
        var audit = pc.CreateContext();

        Assert.Empty(pc.Module.Plan(audit, await pc.Module.DetectAsync(audit, CancellationToken.None)));
    }
}
