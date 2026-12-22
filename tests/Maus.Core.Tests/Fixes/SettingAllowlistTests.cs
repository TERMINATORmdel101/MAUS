using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Maus.Core.Fixes;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Rules;
using Microsoft.Win32;

namespace Maus.Core.Tests.Fixes;

/// <summary>Liste blanche des réglages (0.8.6) : les catalogues et les clés écrites par le code passent, tout le reste est refusé.</summary>
public partial class SettingAllowlistTests
{
    private static SettingKey Key(string hive, string path, string name) => SettingKey.Registry(hive, path, name);

    [Theory]
    [InlineData("m01-audit-rules.json")]
    [InlineData("m04-privacy-rules.json")]
    [InlineData("m06-visual-rules.json")]
    public void Every_registry_rule_of_the_catalogs_is_allowed(string catalog)
    {
        var rules = EmbeddedCatalog.LoadRegistryRules(catalog);

        Assert.NotEmpty(rules);
        Assert.All(rules, rule => Assert.True(SettingAllowlist.Allows(Key(rule.Hive, rule.Path, rule.Name)), $"{rule.Hive}\\{rule.Path}\\{rule.Name}"));

        // Toutes les écritures d'une correction, valeurs supprimées en même temps comprises.
        Assert.All(rules.Where(rule => rule.Fix is not null).SelectMany(rule => rule.Fix!.ToWrites(rule)), write => Assert.True(SettingAllowlist.Allows(write.Key), write.Key.Describe()));
    }

    [Fact]
    public void Windows_update_pause_key_is_allowed() =>
        Assert.True(SettingAllowlist.Allows(Key("HKLM", @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "PauseUpdatesExpiryTime")));

    [Theory]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Services\wuauserv", "Start")]
    [InlineData("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\taskmgr.exe", "Debugger")]
    [InlineData("HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\taskmgr.exe", "Debugger")]
    [InlineData("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", "Userinit")]
    [InlineData("HKCU", @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon", "Shell")]
    [InlineData("HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Windows", "LoadAppInit_DLLs")]
    [InlineData("HKLM", @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring")]
    [InlineData("HKLM", @"SOFTWARE\Policies\Microsoft\WindowsFirewall\PublicProfile", "EnableFirewall")]
    [InlineData("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate")]
    [InlineData("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate")]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverrideMask")]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Control\CI\Config", "VulnerableDriverBlocklistEnable")]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled")]
    [InlineData("HKLM", @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests")]
    [InlineData("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR")]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode")]
    [InlineData("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching", "SearchOrderConfig")]
    [InlineData("HKLM", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", "OneDrive")]
    [InlineData("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder", "Discord.lnk")]
    [InlineData("HKCU", @"System\GameConfigStore", "GameDVR_Enabled")]
    [InlineData("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled")]
    [InlineData("HKCU", @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338389Enabled")]
    [InlineData("hklm", @"software\policies\microsoft\windows\datacollection", "allowtelemetry")]
    public void Keys_written_by_the_code_are_allowed(string hive, string path, string name) =>
        Assert.True(SettingAllowlist.Allows(Key(hive, path, name)));

    [Fact]
    public void Restore_point_frequency_key_is_allowed() => Assert.True(SettingAllowlist.Allows(RestorePointCreator.FrequencyKey));

    private const string DocumentAdvice =
        "Une correction qui écrit une nouvelle valeur demande les deux : sa règle dans src/Maus.Core/Fixes/SettingAllowlist.cs et sa ligne au §3.1 de docs/store-security-design.md "
        + "(en anglais, lu par Microsoft). Si le pouvoir de MAUS change, demander à l'auteur avant. Écarts :\n";

    /// <summary>Le §3.1 du document de sécurité, de son titre à celui du §3.2.</summary>
    private static string RegistrySection([CallerFilePath] string here = "")
    {
        var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "docs", "store-security-design.md"));
        var document = File.ReadAllText(path).ReplaceLineEndings("\n");
        var start = document.IndexOf("### 3.1", StringComparison.Ordinal);
        var end = document.IndexOf("### 3.2", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "docs/store-security-design.md n'a plus ses titres « ### 3.1 » et « ### 3.2 » : adapter RegistrySection dans ce test.");
        return document[start..end];
    }

    /// <summary>Chaque clé, avec sa ruche, chaque sous-clé et chaque nom permis, et chaque effet visuel, sont dans le document.</summary>
    [Fact]
    public void The_security_document_names_everything_maus_can_write()
    {
        var section = RegistrySection();
        var missing = new List<string>();
        foreach (var entry in SettingAllowlist.Registry)
        {
            var where = LinesNaming(section, entry);
            if (where.Count == 0)
            {
                missing.Add($@"{entry.Hive}\{entry.Path}");
                continue;
            }

            missing.AddRange((entry.Names ?? []).Concat(entry.Children ?? [])
                .Where(name => !where.Any(line => Regex.IsMatch(line, $@"\b{Regex.Escape(name)}\b", RegexOptions.IgnoreCase)))
                .Select(name => $@"{entry.Hive}\{entry.Path} : {name}"));
        }

        missing.AddRange(VisualEffectsModule.SpiSetters.Values
            .Select(setter => $"0x{setter.Set:X4}")
            .Where(code => !section.Contains(code, StringComparison.OrdinalIgnoreCase))
            .Select(code => $"effet visuel {code} (VisualEffectsModule.SpiSetters)"));

        Assert.True(missing.Count == 0, "Le §3.1 de docs/store-security-design.md ne nomme pas tout ce que MAUS peut écrire. " + DocumentAdvice + string.Join("\n", missing));
    }

    /// <summary>Dans l'autre sens : chaque valeur des tableaux M01, M13 et M04 du document est permise par le code.</summary>
    [Fact]
    public void Every_value_in_the_tables_of_the_security_document_is_allowed()
    {
        var refused = new List<string>();
        var read = 0;
        foreach (var title in new[] { "**M01", "**M13", "**M04" })
        {
            var table = RegistrySection().Split('\n').SkipWhile(line => !line.StartsWith(title, StringComparison.Ordinal)).Skip(1)
                .TakeWhile(line => !line.StartsWith("**", StringComparison.Ordinal));
            foreach (var row in table.Select(line => TableRow().Match(line)).Where(row => row.Success))
            {
                read++;
                var hive = row.Groups["hive"].Success ? row.Groups["hive"].Value : "HKLM";
                var paths = Expand(row.Groups["key"].Value);
                if (row.Groups["copy"].Success)
                {
                    paths = [.. paths, .. paths.Select(path => path.Replace(@"SOFTWARE\", @"SOFTWARE\WOW6432Node\", StringComparison.Ordinal))];
                }

                var names = ValueName().Matches(row.Groups["values"].Value).Select(name => name.Groups[1].Value).ToList();
                refused.AddRange(names.Count == 0 ? [$"{row.Value} : aucun nom de valeur lu"] : []);
                refused.AddRange(from path in paths from name in names where !SettingAllowlist.Allows(Key(hive, path, name)) select $@"{hive}\{path} : {name}");
            }
        }

        Assert.True(read >= 25, $"Seulement {read} lignes lues dans les tableaux M01, M13 et M04 du §3.1 de docs/store-security-design.md : leur mise en page a changé, adapter TableRow dans ce test.");
        Assert.True(refused.Count == 0, "Le §3.1 de docs/store-security-design.md annonce des valeurs que le code refuse. " + DocumentAdvice + string.Join("\n", refused));
    }

    /// <summary>Une clé n'est nommée ni par une de ses sous-clés, ni par la même clé de l'autre ruche : l'élargir demande une ligne dans le document.</summary>
    [Theory]
    [InlineData("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", null, false, true)]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", false, true)]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Services", "Start", true, true)]
    [InlineData("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Themes", null, false, false)]
    [InlineData("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Themes", null, true, false)]
    [InlineData("HKLM", @"SOFTWARE\Policies\Microsoft", null, false, false)]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", null, false, false)]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Services", "Start", false, false)]
    [InlineData("HKLM", @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", null, false, false)]
    [InlineData("HKCU", @"System\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", false, false)]
    [InlineData("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", false, false)]
    public void The_security_document_names_a_key_only_by_its_own_path_and_hive(string hive, string path, string? name, bool directChildrenOnly, bool named) =>
        Assert.Equal(named, LinesNaming(RegistrySection(), new SettingAllowlist.Entry(hive, path, name is null ? null : [name], directChildrenOnly)).Count > 0);

    /// <summary>
    /// Les lignes de liste ou de tableau du §3.1 qui nomment cette clé, dans cette ruche : la clé entière (« …\Windows » n'est ni
    /// « …\WindowsUpdate » ni « …\Windows NT »), suivie au plus d'un nom de valeur permis, ou de ses sous-clés (« \&lt;name&gt; »,
    /// « \{A, B} » ou une sous-clé permise) quand seules les sous-clés le sont.
    /// </summary>
    private static List<string> LinesNaming(string section, SettingAllowlist.Entry entry)
    {
        // Le document écrit la vue 32 bits d'une clé « and the `WOW6432Node` copy », sur la ligne de la clé.
        const string wow = @"SOFTWARE\WOW6432Node\";
        var copy = entry.Path.StartsWith(wow, StringComparison.OrdinalIgnoreCase);
        var path = copy ? @"SOFTWARE\" + entry.Path[wow.Length..] : entry.Path;

        var ends = ((entry.DirectChildrenOnly ? entry.Children : entry.Names) ?? []).Select(name => $@"\\{Regex.Escape(name)}`")
            .Append(entry.DirectChildrenOnly ? @"\\[<{]" : "`");
        var key = new Regex($@"(?:(?<hive>HKLM|HKCU) )?`{Regex.Escape(path)}(?:{string.Join('|', ends)})", RegexOptions.IgnoreCase);

        var found = new List<string>();
        var title = string.Empty;
        foreach (var line in section.Split('\n'))
        {
            if (line.StartsWith("**", StringComparison.Ordinal))
            {
                title = line;
            }
            else if (line.StartsWith('|') || line.StartsWith('-'))
            {
                // La ruche est écrite devant la clé, à défaut ailleurs sur la ligne (« under HKCU or HKLM »), à défaut dans le titre du tableau.
                var inHive = key.Matches(line).Any(match => match.Groups["hive"].Success
                    ? match.Groups["hive"].Value == entry.Hive
                    : (Hive().IsMatch(line) ? line : title).Contains(entry.Hive, StringComparison.Ordinal));
                if (inHive && (!copy || line.Contains("`WOW6432Node` copy", StringComparison.Ordinal)))
                {
                    found.Add(line);
                }
            }
        }

        return found;
    }

    [GeneratedRegex("HKLM|HKCU")]
    private static partial Regex Hive();

    /// <summary>« A\{B, C} » donne « A\B » et « A\C » ; une partie variable reçoit un exemple permis.</summary>
    private static List<string> Expand(string key)
    {
        var path = key.Replace(@"Services\<name>", @"Services\wuauserv", StringComparison.Ordinal).Replace("<exe>", "x.exe", StringComparison.Ordinal);
        var open = path.IndexOf('{', StringComparison.Ordinal);
        return open < 0 ? [path] : [.. path[(open + 1)..path.IndexOf('}', StringComparison.Ordinal)].Split(", ").Select(child => path[..open] + child)];
    }

    /// <summary>Une ligne de tableau : ruche facultative, clé, copie 32 bits facultative, valeurs.</summary>
    [GeneratedRegex(@"^\| (?:(?<hive>HKLM|HKCU) )?`(?<key>S[^`]+|C[^`]+)`(?<copy> and the `WOW6432Node` copy)? \| (?<values>.+) \|$")]
    private static partial Regex TableRow();

    /// <summary>Un nom de valeur entre accents graves ; une donnée écrite (« = `explorer.exe` ») et un chemin n'en sont pas.</summary>
    [GeneratedRegex(@"(?<!= )`([A-Za-z][\w-]*)`")]
    private static partial Regex ValueName();

    /// <summary>Toutes les valeurs des stratégies de la machine que le §3.1 du document de sécurité nomme, et elles seules.</summary>
    [Theory]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\System", "ShellSmartScreenLevel")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "WUServer")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "WUStatusServer")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "DoNotConnectToWindowsUpdateInternetLocations")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "TargetReleaseVersion")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "TargetReleaseVersionInfo")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ProductVersion")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "UseWUServer")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate")]
    [InlineData(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "FlightSettingsMaxPauseDays")]
    [InlineData(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "PauseUpdatesExpiryTime")]
    [InlineData(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "PauseUpdatesStartTime")]
    [InlineData(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "PauseFeatureUpdatesStartTime")]
    [InlineData(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "PauseFeatureUpdatesEndTime")]
    [InlineData(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "PauseQualityUpdatesStartTime")]
    [InlineData(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "PauseQualityUpdatesEndTime")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "LimitDiagnosticLogCollection")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "LimitDumpCollection")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DoNotShowFeedbackNotifications")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "EnableDynamicContentInWSB")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis")]
    public void Each_machine_policy_value_named_in_the_security_document_is_allowed(string path, string name) =>
        Assert.True(SettingAllowlist.Allows(Key("HKLM", path, name)));

    /// <summary>Sous ces mêmes clés, toute autre valeur et toute autre sous-clé sont refusées (les exclusions de Defender, par exemple).</summary>
    [Theory]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableRoutinelyTakingAction")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows Defender\Exclusions\Paths", @"C:\")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows Defender\Exclusions", "DisableRealtimeMonitoring")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableBehaviorMonitoring")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection\X", "DisableRealtimeMonitoring")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableScripts")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\System\Scripts", "EnableSmartScreen")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "AcceptTrustedPublisherCerts")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "AUOptions")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "WUServer")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\Autre", "NoAutoUpdate")]
    [InlineData(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "ActiveHoursStart")]
    [InlineData(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings\X", "PauseUpdatesExpiryTime")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "X")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection\Test\A", "AllowTelemetry")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "Enabled")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DOCacheHost")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "TurnOffWindowsCopilot")]
    public void Any_other_value_or_subkey_of_a_machine_policy_key_is_refused(string path, string name) =>
        Assert.False(SettingAllowlist.Allows(Key("HKLM", path, name)));

    [Theory]
    [InlineData("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Updater")]
    [InlineData("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", "Updater")]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Services\wuauserv", "ImagePath")]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Services", "Start")]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Services\wuauserv\Parameters", "Start")]
    [InlineData("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\taskmgr.exe", "UseFilter")]
    [InlineData("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\a\b", "Debugger")]
    [InlineData("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", "Notify")]
    [InlineData("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon\GPExtensions", "Shell")]
    [InlineData("HKLM", @"SOFTWARE\Policies\Microsoft\WindowsFirewall", "EnableFirewall")]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Scheduler", "HwSchMode")]
    [InlineData("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "DisableTaskMgr")]
    [InlineData("HKLM", @"SOFTWARE\Policies\Microsoft\Windows Defender Security Center", "Enabled")]
    [InlineData("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\AdvancedX", "Hidden")]
    [InlineData("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved", "Run")]
    [InlineData("HKCU", @"System\GameConfigStore\Children\x", "GameDVR_Enabled")]
    [InlineData("HKLM", @"SAM\SAM", "C")]
    [InlineData("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "ClearPageFileAtShutdown")]
    [InlineData("HKU", @"S-1-5-18\Software", "X")]
    [InlineData("HKLM", "", "X")]
    public void Any_other_key_is_refused(string hive, string path, string name) =>
        Assert.False(SettingAllowlist.Allows(Key(hive, path, name)));

    [Fact]
    public void Accessor_refuses_to_write_or_delete_outside_the_list_and_leaves_the_registry_untouched()
    {
        var registry = new FakeRegistry().Set(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Updater", "x.exe");
        var parameters = new FakeSystemParameters();
        var accessor = new SettingsAccessor(registry, registry, parameters, parameters);
        var key = Key("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Updater");

        Assert.Throws<InvalidOperationException>(() => accessor.Write(key, SettingValue.Text("y.exe")));
        Assert.Throws<InvalidOperationException>(() => accessor.Write(key, null));
        Assert.Throws<InvalidOperationException>(() => accessor.RemoveContainerIfEmpty(key));

        Assert.Equal("x.exe", registry.GetValue(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Updater"));
        Assert.Equal("x.exe", accessor.Read(key)?.Data);
    }

    [Fact]
    public void Accessor_writes_a_listed_key()
    {
        var registry = new FakeRegistry();
        var parameters = new FakeSystemParameters();
        var accessor = new SettingsAccessor(registry, registry, parameters, parameters);
        var key = Key("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode");

        accessor.Write(key, SettingValue.Dword(2));

        Assert.Equal(2, registry.GetValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode"));
    }

    [Theory]
    [InlineData(@"\", "Updater", true)]
    [InlineData(@"\Vendor\", "Updater", true)]
    [InlineData(@"\Microsoft\Windows\WindowsUpdate", "Scheduled Start", false)]
    [InlineData(@"Microsoft\", "x", false)]
    [InlineData(@"\", "", false)]
    public void Windows_own_tasks_are_never_touched(string path, string name, bool allowed) =>
        Assert.Equal(allowed, SettingAllowlist.Allows(SettingKey.ScheduledTask(path, name)));

    [Fact]
    public void Kinds_without_a_location_are_declared_and_allowed()
    {
        Assert.True(SettingAllowlist.Allows(SettingKey.ActivePowerScheme));
        Assert.True(SettingAllowlist.Allows(SettingKey.MinimizeAnimation));
        Assert.True(SettingAllowlist.Allows(SettingKey.Spi(0x0026, 0x0025)));
    }

    /// <summary>
    /// Un type ajouté à <see cref="SettingKind"/> fait échouer ce test : il faut alors décider de sa règle dans
    /// <see cref="SettingAllowlist.Allows"/> (et le document de sécurité du Store), puis l'ajouter ici.
    /// </summary>
    [Fact]
    public void Every_kind_of_setting_has_a_declared_rule()
    {
        SettingKind[] declared =
        [
            SettingKind.Registry,
            SettingKind.SystemParameter,
            SettingKind.MinimizeAnimation,
            SettingKind.ActivePowerScheme,
            SettingKind.ScheduledTask,
        ];

        Assert.Equal(declared.Order(), Enum.GetValues<SettingKind>().Order());
    }

    [Fact]
    public void A_kind_without_a_declared_rule_is_refused_before_any_write()
    {
        var registry = new FakeRegistry();
        var parameters = new FakeSystemParameters();
        var accessor = new SettingsAccessor(registry, registry, parameters, parameters);
        var unknown = new SettingKey { Kind = (SettingKind)int.MaxValue };

        Assert.False(SettingAllowlist.Allows(unknown));
        Assert.Throws<InvalidOperationException>(() => SettingAllowlist.Require(unknown));
        Assert.Throws<InvalidOperationException>(() => accessor.Write(unknown, SettingValue.Bool(true)));
        Assert.Throws<InvalidOperationException>(() => accessor.RemoveContainerIfEmpty(unknown));
    }
}
