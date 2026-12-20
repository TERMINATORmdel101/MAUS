using Maus.Core.Fixes;
using Maus.Core.Rules;
using Microsoft.Win32;

namespace Maus.Core.Tests.Fixes;

/// <summary>Liste blanche des réglages (0.8.6) : les catalogues et les clés écrites par le code passent, tout le reste est refusé.</summary>
public class SettingAllowlistTests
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
