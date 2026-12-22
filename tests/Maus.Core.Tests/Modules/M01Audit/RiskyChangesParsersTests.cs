using Maus.Core.Modules.M01Audit;
using Maus.Core.Platform;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M01Audit;

public class RiskyChangesParsersTests
{
    private static readonly string[] ExpectedSplits = [@"C:\Program", @"C:\Program Files\Outil\lance.cmd", @"C:\Program Files\Outil\lance.cmd /auto"];
    private static readonly string[] ExpectedHosts = ["vortex.data.microsoft.com", "settings-win.data.microsoft.com", "download.windowsupdate.com", "login.live.com.", "www.msftconnecttest.com"];
    private static readonly string[] HiddenList = ["N/A: Must be an administrator to view exclusions"];
    private static readonly string[] VisiblePaths = [@"D:\Jeux", " "];
    private static readonly string[] IsoExtension = [".iso"];
    private static readonly string[] ExpectedExclusions = [@"D:\Jeux", "extension .iso"];

    [Fact]
    public void Bcdedit_output_is_parsed_with_localised_values()
    {
        var elements = BcdEditParser.Parse(M01Pc.BcdCurrent + "testsigning             Oui\r\nuseplatformclock        No\r\nnointegritychecks       Yes\r\n");

        Assert.Equal("OptIn", elements["nx"]);
        Assert.True(BcdEditParser.IsYes(elements, "testsigning"));
        Assert.True(BcdEditParser.IsYes(elements, "nointegritychecks"));
        Assert.False(BcdEditParser.IsYes(elements, "useplatformclock"));
        Assert.False(BcdEditParser.IsYes(elements, "disabledynamictick"));

        // Oui, non connu, absent, ou valeur dans une langue inconnue (ici le polonais) : jamais lue comme « non ».
        var polish = BcdEditParser.Parse(M01Pc.BcdCurrent + "useplatformclock        Tak\r\n");
        Assert.True(BcdEditParser.ReadFlag(elements, "testsigning"));
        Assert.False(BcdEditParser.ReadFlag(elements, "useplatformclock"));
        Assert.False(BcdEditParser.ReadFlag(elements, "disabledynamictick"));
        Assert.Null(BcdEditParser.ReadFlag(polish, "useplatformclock"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Le magasin de données de configuration de démarrage n'a pas pu être ouvert.\r\nAccès refusé.\r\n")]
    public void Bcdedit_errors_give_no_elements(string? output) => Assert.Empty(BcdEditParser.Parse(output));

    [Theory]
    [InlineData(M01Pc.ReAgentEnabledFr, true)]
    [InlineData("    Windows RE status:         Enabled\r\n", true)]
    [InlineData("    Windows RE status:         Disabled\r\n", false)]
    [InlineData("    État de Windows RE :       Activé\r\n", true)]
    [InlineData("    État de Windows RE :       Désactivé\r\n", false)]
    [InlineData("REAGENTC.EXE : échec de l'opération. 5\r\n", null)]
    [InlineData(null, null)]
    public void Reagentc_state_is_parsed(string? output, bool? enabled) => Assert.Equal(enabled, ReAgentInfoParser.ParseEnabled(output));

    [Fact]
    public void Hosts_file_keeps_only_active_microsoft_lines()
    {
        const string content =
            "# 127.0.0.1 microsoft.com\r\n" +
            "127.0.0.1 localhost\r\n" +
            "0.0.0.0 vortex.data.microsoft.com settings-win.data.microsoft.com # télémétrie\r\n" +
            "0.0.0.0\tdownload.windowsupdate.com\r\n" +
            "0.0.0.0 notmicrosoft.com\r\n" +
            "0.0.0.0 login.live.com.\r\n" +
            "0.0.0.0 www.msftconnecttest.com\r\n";

        var entries = HostsFileParser.FindMicrosoftEntries(content);

        Assert.Equal(
            ExpectedHosts,
            entries.Select(e => e.HostName));
        Assert.Empty(HostsFileParser.FindMicrosoftEntries(null));
    }

    [Theory]
    [InlineData("185.0.0.1", true)]
    [InlineData("172.32.0.1", true)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("::ffff:185.0.0.1", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.31.0.1", false)]
    [InlineData("192.168.1.10", false)]
    [InlineData("169.254.1.1", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("198.18.0.5", false)]
    [InlineData("203.0.113.7", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:192.168.1.10", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fe80::1%12", false)]
    [InlineData("fd12:3456::1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("2001:db8::1", false)]
    [InlineData("pas-une-adresse", false)]
    public void Only_a_public_address_leads_out_of_the_local_network(string address, bool isPublic) =>
        Assert.Equal(isPublic, HostsFileParser.IsPublicAddress(address));

    [Theory]
    [InlineData("\"C:\\Program Files (x86)\\Steam\\steam.exe\" -silent", @"C:\Program Files (x86)\Steam\steam.exe")]
    [InlineData(@"C:\Program Files\Outil\outil.exe /tray", @"C:\Program Files\Outil\outil.exe")]
    [InlineData(@"C:\Windows\System32\SecurityHealthSystray.exe", @"C:\Windows\System32\SecurityHealthSystray.exe")]
    [InlineData("rundll32 shell32.dll,Control_RunDLL", "rundll32")]
    [InlineData(@"rundll32 C:\Outil\outil.exe", "rundll32")]
    [InlineData("   ", null)]
    [InlineData("\"sans fin", null)]
    public void Startup_command_executable_is_extracted(string command, string? executable) =>
        Assert.Equal(executable, StartupCommandParser.ExtractExecutable(command));

    [Theory]
    [InlineData("wscript a.vbs", true)]
    [InlineData("\"C:\\Program Files\\Outil\\outil.exe\" /tray", true)]
    [InlineData("\"C:\\Program Files\\Outil\\outil.exe\"", false)]
    [InlineData(@"C:\Program Files\Outil\outil.exe", false)]
    [InlineData("wscript", false)]
    [InlineData("\"sans fin", false)]
    [InlineData(null, false)]
    public void Startup_command_arguments_are_told_apart(string? command, bool expected) =>
        Assert.Equal(expected, StartupCommandParser.HasArguments(command));

    [Fact]
    public void Unquoted_path_with_spaces_gives_every_possible_split()
    {
        Assert.Equal(ExpectedSplits, StartupCommandParser.UnquotedCandidates(@"C:\Program Files\Outil\lance.cmd /auto"));

        // Guillemets, « .exe » ou aucun espace : rien d'ambigu.
        Assert.Empty(StartupCommandParser.UnquotedCandidates("\"C:\\Program Files\\Outil\\lance.cmd\" /auto"));
        Assert.Empty(StartupCommandParser.UnquotedCandidates(@"C:\Program Files\Outil\outil.exe /tray"));
        Assert.Empty(StartupCommandParser.UnquotedCandidates(@"C:\Outils\lance.cmd"));
        Assert.Empty(StartupCommandParser.UnquotedCandidates(null));
    }

    [Theory]
    [InlineData(397568L, true)]
    [InlineData(266240L, true)]
    [InlineData(393472L, false)]
    [InlineData(393232L, false)]
    [InlineData(0L, false)]
    public void Security_center_product_state_bits(long state, bool active) =>
        Assert.Equal(active, new SecurityProduct("Produit", state).IsActive);

    [Fact]
    public void Microsoft_products_are_not_third_party()
    {
        var products = new[] { new SecurityProduct("Windows Defender", 397568), new SecurityProduct("Pare-feu Windows", 266256) };

        Assert.Null(SecurityProduct.ActiveThirdParty(products));
        Assert.Null(SecurityProduct.ActiveThirdParty(null));
        Assert.Equal("Bitdefender", SecurityProduct.ActiveThirdParty([.. products, new SecurityProduct("Bitdefender", 266240)])!.Name);
    }

    [Theory]
    [InlineData("Path", @"C:\", true)]
    [InlineData("Path", @"C:\Users", true)]
    [InlineData("Path", @"C:\Users\Alex\Downloads\", true)]
    [InlineData("Path", "%TEMP%", true)]
    [InlineData("Path", @"C:\Users\Alex\AppData\Local\Temp\*", true)]
    [InlineData("Path", @"C:\Program Files", true)]
    [InlineData("Path", @"D:\Jeux\Steam\steamapps", false)]
    [InlineData("Path", @"C:\Users\Alex\source\repos", false)]
    [InlineData("Extension", ".exe", true)]
    [InlineData("Extension", "ps1", true)]
    [InlineData("Extension", "*", true)]
    [InlineData("Extension", "*.*", true)]
    [InlineData("Extension", ".*", true)]
    [InlineData("Extension", "*.exe", true)]
    [InlineData("Extension", ".log", false)]
    [InlineData("Extension", "*.log", false)]
    [InlineData("Process", "powershell.exe", true)]
    [InlineData("Process", @"C:\Windows\System32\cmd.exe", true)]
    [InlineData("Process", @"D:\Jeux\jeu.exe", false)]
    public void Broad_exclusions_follow_the_microsoft_common_mistakes_list(string kind, string value, bool broad) =>
        Assert.Equal(broad, DefenderExclusionClassifier.IsBroad(new DefenderExclusion(Enum.Parse<ExclusionKind>(kind), value)));

    [Fact]
    public void Hidden_exclusions_are_not_mistaken_for_real_ones()
    {
        var hidden = new CimRow(new Dictionary<string, object?> { ["ExclusionPath"] = HiddenList });
        var visible = new CimRow(new Dictionary<string, object?> { ["ExclusionPath"] = VisiblePaths, ["ExclusionExtension"] = IsoExtension });

        Assert.Null(DefenderExclusion.ReadAll(hidden));
        Assert.Equal(ExpectedExclusions, DefenderExclusion.ReadAll(visible)!.Select(e => e.ToString()));
    }

    [Theory]
    [InlineData("explorer.exe", "explorer.exe", @"C:\Windows", true)]
    [InlineData(@"C:\WINDOWS\explorer.exe", "explorer.exe", @"C:\Windows", true)]
    [InlineData("explorer.exe, C:\\Users\\Public\\x.exe", "explorer.exe", @"C:\Windows", false)]
    [InlineData(@"C:\Windows\system32\userinit.exe,", "userinit.exe", @"C:\Windows\System32", true)]
    [InlineData(@"%windir%\system32\userinit.exe", "userinit.exe", @"C:\Windows\System32", true)]
    [InlineData(@"C:\Temp\userinit.exe,", "userinit.exe", @"C:\Windows\System32", false)]
    [InlineData(",", "userinit.exe", @"C:\Windows\System32", false)]
    public void Winlogon_defaults_are_recognised(string value, string fileName, string folder, bool expected) =>
        Assert.Equal(expected, RiskyChangesAuditModule.IsDefaultWinlogonEntry(value, fileName, folder, @"C:\Windows"));

    [Fact]
    public void Service_start_is_read_and_described()
    {
        var registry = new FakeRegistry()
            .Set(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\BITS", "Start", 4)
            .Deny(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Secret");

        var bits = ServiceStart.Read(registry, "BITS");
        var missing = ServiceStart.Read(registry, "wuauserv");
        var denied = ServiceStart.Read(registry, "Secret");

        Assert.True(bits.IsBroken);
        Assert.Equal("BITS : désactivé", bits.Describe());
        Assert.True(missing.IsBroken);
        Assert.Equal("wuauserv : absent", missing.Describe());
        Assert.False(denied.IsBroken);
        Assert.Equal("Secret : illisible", denied.Describe());
    }

    [Fact]
    public void Real_signature_verifier_distinguishes_signed_and_unsigned_files()
    {
        var verifier = new WinTrustSignatureVerifier();
        var notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
        var unsigned = typeof(RiskyChangesParsersTests).Assembly.Location;

        if (File.Exists(notepad))
        {
            Assert.Equal(SignatureStatus.Signed, verifier.Verify(notepad));
        }

        Assert.Equal(SignatureStatus.Unsigned, verifier.Verify(unsigned));
    }
}
