using System.Security.AccessControl;
using System.Security.Principal;
using Maus.Core.Diagnostics;
using Maus.Core.Fixes;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Platform;

[CollectionDefinition(nameof(ProcessEnvironment), DisableParallelization = true)]
public sealed class ProcessEnvironment;

/// <summary>Ces tests changent l'environnement du processus : ils tournent seuls, et remettent tout en place.</summary>
[Collection(nameof(ProcessEnvironment))]
public sealed class SystemPathsTests : IDisposable
{
    private static readonly string[] Names = ["SystemDrive", "SystemRoot", "windir", "ProgramData", "ALLUSERSPROFILE", "TEMP", "TMP"];

    private readonly Dictionary<string, string?> _saved = Names.ToDictionary(name => name, Environment.GetEnvironmentVariable);
    private readonly string _elsewhere = Path.Combine(Path.GetTempPath(), "maus-env-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        foreach (var (name, value) in _saved)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, recursive: true);
        }
    }

    private void MoveEnvironment()
    {
        Directory.CreateDirectory(Path.Combine(_elsewhere, "ProgramData"));
        foreach (var name in new[] { "SystemDrive", "SystemRoot", "windir" })
        {
            Environment.SetEnvironmentVariable(name, _elsewhere);
        }

        Environment.SetEnvironmentVariable("ProgramData", Path.Combine(_elsewhere, "ProgramData"));
        Environment.SetEnvironmentVariable("ALLUSERSPROFILE", Path.Combine(_elsewhere, "ProgramData"));
    }

    [Fact]
    public void Every_reserved_folder_ignores_the_environment_of_the_process()
    {
        var root = SystemPaths.ProgramData;
        var windows = SystemPaths.WindowsFolder;

        MoveEnvironment();

        Assert.Equal(root, SystemPaths.ProgramData);
        Assert.Equal(windows, SystemPaths.WindowsFolder);
        foreach (var folder in new[]
        {
            FileJournalStore.DefaultDirectory,
            FilePreferencesStore.DefaultDirectory,
            CrashLog.ProtectedFolder,
            GraphicsDriverActions.BackupRoot,
        })
        {
            Assert.True(SystemPaths.IsUnder(folder, root + @"\MAUS"), folder);
        }
    }

    [Fact]
    public void A_folder_outside_the_expected_root_is_refused_and_left_alone()
    {
        MoveEnvironment();
        var folder = Path.Combine(_elsewhere, "ProgramData", "MAUS", "journal");

        Assert.Throws<JournalUnsafeException>(() => new WindowsDirectoryProtector().EnsureProtected(folder));

        Assert.False(Directory.Exists(Path.Combine(_elsewhere, "ProgramData", "MAUS")));
    }

    [Fact]
    public void Resetting_the_environment_gives_the_system_values_back()
    {
        var expected = SystemPaths.SystemVariables();
        MoveEnvironment();
        Environment.SetEnvironmentVariable("TEMP", _elsewhere);
        Environment.SetEnvironmentVariable("TMP", _elsewhere);

        SystemPaths.ResetEnvironment();

        foreach (var name in Names)
        {
            Assert.Equal(expected[name], Environment.GetEnvironmentVariable(name));
        }

        Assert.Equal(SystemPaths.WindowsFolder, Environment.GetEnvironmentVariable("SystemRoot"));
        Assert.Equal(SystemPaths.ProgramData, Environment.GetEnvironmentVariable("ProgramData"));
    }

    [Theory]
    [InlineData(@"%SystemDrive%\ProgramData", @"D:\ProgramData")]
    [InlineData(@"%systemdrive%\ProgramData\", @"D:\ProgramData")]
    [InlineData(@"E:\Donnees", @"E:\Donnees")]
    [InlineData(null, @"D:\ProgramData")]
    [InlineData("", @"D:\ProgramData")]
    [InlineData(@"%ALLUSERSPROFILE%", @"D:\ProgramData")]
    [InlineData(@"%USERPROFILE%\ProgramData", @"D:\ProgramData")]
    [InlineData(@"\\serveur\partage", @"D:\ProgramData")]
    [InlineData(@"relatif\ProgramData", @"D:\ProgramData")]
    [InlineData(@"D:\a\..\ProgramData", @"D:\ProgramData")]
    public void The_raw_machine_value_gives_the_root_with_no_variable_but_the_system_drive(string? raw, string expected) =>
        Assert.Equal(expected, SystemPaths.ProgramDataFrom(raw, @"D:\Windows"));

    [Theory]
    [InlineData(@"%SystemRoot%\TEMP", @"D:\Windows\TEMP")]
    [InlineData(@"%USERPROFILE%\Temp", @"D:\Windows\Temp")]
    public void The_machine_temporary_folder_comes_from_the_machine(string raw, string expected) =>
        Assert.Equal(expected, SystemPaths.TempFrom(raw, @"D:\Windows"));

    private static DirectorySecurity Folder(string sddl)
    {
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(sddl);
        return security;
    }

    // Droits d'origine relevés tels quels sur Windows 11 : ceux de C:\ (le droit « LC » des utilisateurs authentifiés est celui de
    // créer un dossier à la racine) et ceux de C:\ProgramData. Le propriétaire varie selon l'installation de Windows.
    private const string RootRights = "D:PAI(A;;LC;;;AU)(A;OICIIO;SDGXGWGR;;;AU)(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)(A;;0x1000a1;;;S-1-15-3-65536-1888954469-739942743-1668119174-2468466756-4239452838-1296943325-355587736-700089176)";
    private const string ProgramDataRights = "D:PAI(A;OICIIO;GA;;;CO)(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)(A;CI;DCLCRPCR;;;BU)";
    private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    [Theory]
    [InlineData("O:" + TrustedInstaller + "G:" + TrustedInstaller + RootRights)]
    [InlineData("O:SYG:SY" + RootRights)]
    [InlineData("O:BAG:SY" + RootRights)]
    [InlineData("O:SYG:SY" + ProgramDataRights)]
    [InlineData("O:BAG:SY" + ProgramDataRights)]
    [InlineData("O:" + TrustedInstaller + "G:SY" + ProgramDataRights)]
    public void An_ancestor_with_the_rights_of_windows_is_accepted(string sddl) =>
        Assert.True(WindowsDirectoryProtector.IsSafeAncestor(Folder(sddl)));

    [Theory]
    [InlineData("O:BUD:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)")]
    [InlineData("O:SYD:(A;OICI;FA;;;SY)(A;OICI;FA;;;BU)")]
    [InlineData("O:SYD:(A;OICI;FA;;;SY)(A;OICI;0x1301bf;;;AU)")]
    [InlineData("O:SYD:(A;OICI;FA;;;SY)(A;;0x40;;;BU)")]
    [InlineData("O:SYD:(A;OICI;FA;;;SY)(A;;0x40000;;;BU)")]
    [InlineData("O:SYD:(A;OICI;FA;;;SY)(A;;0x80000;;;BU)")]
    public void An_ancestor_that_another_account_controls_is_refused(string sddl) =>
        Assert.False(WindowsDirectoryProtector.IsSafeAncestor(Folder(sddl)));

    // Ce qu'un formatage laisse à la racine d'un lecteur, et que certains PC ont gardé sur C:\ : « Modification » (0x1301bf) pour les
    // utilisateurs authentifiés. Elle contient « Supprimer », sans effet sur une racine, qui ne se déplace pas et ne se supprime pas.
    private const string FormattedRights = "D:(A;;FA;;;BA)(A;OICIIO;GA;;;BA)(A;;FA;;;SY)(A;OICIIO;GA;;;SY)(A;;0x1301bf;;;AU)(A;OICIIO;SDGXGWGR;;;AU)(A;;0x1200a9;;;BU)(A;OICIIO;GXGR;;;BU)";

    [Theory]
    [InlineData("O:BAG:SY" + FormattedRights)]
    [InlineData("O:SYG:SY" + FormattedRights)]
    [InlineData("O:" + TrustedInstaller + "G:SY" + FormattedRights)]
    [InlineData("O:BAG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1301bf;;;BU)")]
    [InlineData("O:SYG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;;SD;;;WD)")]
    [InlineData("O:" + TrustedInstaller + "G:" + TrustedInstaller + RootRights)]
    public void The_right_to_delete_a_drive_root_gives_nothing_and_does_not_block_maus(string sddl) =>
        Assert.True(WindowsDirectoryProtector.IsSafeAncestor(Folder(sddl), isWindowsDriveRoot: true));

    [Theory]
    [InlineData("O:BAG:SY" + FormattedRights)]
    [InlineData("O:SYG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;;SD;;;WD)")]
    public void The_same_right_stays_refused_on_any_other_folder(string sddl) =>
        Assert.False(WindowsDirectoryProtector.IsSafeAncestor(Folder(sddl), isWindowsDriveRoot: false));

    [Theory]
    [InlineData("O:BUG:SYD:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)", "S-1-5-32-545")]
    [InlineData("O:S-1-5-21-1-2-3-1001G:SYD:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)", "S-1-5-21-1-2-3-1001")]
    [InlineData("O:BAG:SYD:(A;OICI;FA;;;SY)(A;OICI;FA;;;WD)", "S-1-1-0")]
    [InlineData("O:BAG:SYD:(A;OICI;FA;;;SY)(A;;GA;;;AU)", "S-1-5-11")]
    [InlineData("O:BAG:SYD:(A;OICI;FA;;;SY)(A;;0x1301ff;;;AU)", "S-1-5-11")]
    [InlineData("O:BAG:SYD:(A;OICI;FA;;;SY)(A;;0x40;;;AU)", "S-1-5-11")]
    [InlineData("O:BAG:SYD:(A;OICI;FA;;;SY)(A;;0x40000;;;AU)", "S-1-5-11")]
    [InlineData("O:BAG:SYD:(A;OICI;FA;;;SY)(A;;0x80000;;;AU)", "S-1-5-11")]
    public void A_drive_root_that_another_account_controls_stays_refused_and_the_account_is_named(string sddl, string account)
    {
        Assert.False(WindowsDirectoryProtector.IsSafeAncestor(Folder(sddl), isWindowsDriveRoot: true));
        Assert.Equal([account], WindowsDirectoryProtector.OthersInControl(Folder(sddl), isWindowsDriveRoot: true).Select(other => other.Value));
    }

    /// <summary>« Supprimer » n'est sans effet que sur la racine du disque de Windows : sur tout autre dossier, il permet de le déplacer.</summary>
    [Fact]
    public void Only_the_root_of_the_windows_drive_is_treated_as_one()
    {
        var root = SystemPaths.SystemDrive + @"\";

        Assert.Equal(root, Path.GetPathRoot(SystemPaths.ProgramData), ignoreCase: true);
        Assert.True(WindowsDirectoryProtector.IsWindowsDriveRoot(root));
        Assert.True(WindowsDirectoryProtector.IsWindowsDriveRoot(root.ToLowerInvariant()));
        var otherDrive = root.StartsWith("D", StringComparison.OrdinalIgnoreCase) ? @"E:\" : @"D:\";
        foreach (var folder in new[] { otherDrive, SystemPaths.ProgramData, Path.Combine(SystemPaths.ProgramData, "MAUS"), SystemPaths.SystemDrive, @"\\serveur\partage", "" })
        {
            Assert.False(WindowsDirectoryProtector.IsWindowsDriveRoot(folder), folder);
        }
    }

    [Fact]
    public void Each_account_is_named_once_and_the_owner_first() =>
        Assert.Equal(["S-1-5-32-545", "S-1-1-0"], WindowsDirectoryProtector
            .OthersInControl(Folder("O:BUG:SYD:(A;OICI;FA;;;SY)(A;OICI;FA;;;WD)(A;;0x40;;;WD)(A;OICI;FA;;;BU)"), isWindowsDriveRoot: true).Select(other => other.Value));

    [Fact]
    public void The_refusal_names_the_accounts_and_says_how_to_unblock_the_windows_drive()
    {
        var rights = Folder("O:S-1-5-21-1-2-3-1001G:SYD:(A;OICI;FA;;;SY)(A;OICI;FA;;;S-1-5-21-1-2-3-1002)");

        var drive = WindowsDirectoryProtector.RefusalOf(@"C:\", rights, isWindowsDriveRoot: true);
        Assert.Contains("S-1-5-21-1-2-3-1001 (propriétaire), S-1-5-21-1-2-3-1002.", drive, StringComparison.Ordinal);
        Assert.Contains("« Modification » au lieu de « Contrôle total »", drive, StringComparison.Ordinal);

        // Le geste ne vaut que pour le disque : ailleurs, les droits d'origine sont différents.
        var folder = WindowsDirectoryProtector.RefusalOf(@"C:\ProgramData", rights, isWindowsDriveRoot: false);
        Assert.Contains("S-1-5-21-1-2-3-1001 (propriétaire), S-1-5-21-1-2-3-1002.", folder, StringComparison.Ordinal);
        Assert.DoesNotContain("Comment faire", folder, StringComparison.Ordinal);

        Assert.Null(WindowsDirectoryProtector.RefusalOf(@"C:\", Folder("O:BAG:SY" + FormattedRights), isWindowsDriveRoot: true));
    }

    /// <summary>Le geste conseillé débloque vraiment MAUS : « Administrateurs » propriétaire, « Modification » pour les comptes en cause.</summary>
    [Fact]
    public void The_advised_gesture_really_unblocks_maus() =>
        Assert.True(WindowsDirectoryProtector.IsSafeAncestor(
            Folder("O:BAG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1301bf;;;WD)(A;OICI;0x1301bf;;;S-1-5-21-1-2-3-1002)"), isWindowsDriveRoot: true));

    [Fact]
    public void An_account_without_a_name_on_this_pc_is_shown_by_its_identifier()
    {
        Assert.Equal("S-1-5-21-1-2-3-1001", WindowsDirectoryProtector.NameOf(new SecurityIdentifier("S-1-5-21-1-2-3-1001")));
        Assert.DoesNotContain("S-1-", WindowsDirectoryProtector.NameOf(new SecurityIdentifier(WellKnownSidType.WorldSid, null)), StringComparison.Ordinal);
    }

    private static FileSecurity FileRights(string sddl)
    {
        var security = new FileSecurity();
        security.SetSecurityDescriptorSddlForm(sddl);
        return security;
    }

    // Tel que le laisse une version précédente dans le dossier protégé : droits hérités du dossier, propriétaire Administrateurs.
    private const string WrittenByMaus = "O:BAD:AI(A;ID;FA;;;SY)(A;ID;FA;;;BA)";

    [Theory]
    [InlineData(WrittenByMaus)]
    [InlineData("O:SYD:(A;;FA;;;SY)(A;;FA;;;BA)")]
    [InlineData("O:BAD:(A;;FA;;;SY)(A;;FA;;;BA)(A;;FR;;;BU)")]
    public void A_file_with_correct_rights_stays_trusted(string sddl) =>
        Assert.True(WindowsDirectoryProtector.IsTrustedFile(FileRights(sddl), 1));

    [Theory]
    [InlineData("O:BUD:(A;;FA;;;SY)(A;;FA;;;BA)")]
    [InlineData("O:BAD:(A;;FA;;;SY)(A;;FA;;;BA)(A;;FW;;;BU)")]
    [InlineData("O:BAD:(A;;FA;;;SY)(A;;FA;;;BA)(A;;0x2;;;AU)")]
    [InlineData("O:BAD:(A;;FA;;;SY)(A;;FA;;;BA)(A;;0x10000;;;WD)")]
    [InlineData("O:BAD:(A;;FA;;;SY)(A;;FA;;;BA)(A;;FA;;;S-1-5-21-1-2-3-1001)")]
    public void A_file_another_account_can_write_is_not_trusted(string sddl) =>
        Assert.False(WindowsDirectoryProtector.IsTrustedFile(FileRights(sddl), 1));

    [Fact]
    public void A_file_with_a_second_name_is_not_trusted() =>
        Assert.False(WindowsDirectoryProtector.IsTrustedFile(FileRights(WrittenByMaus), 2));

    [Fact]
    public void The_number_of_names_of_a_file_is_read_from_the_disk()
    {
        Directory.CreateDirectory(_elsewhere);
        var first = Path.Combine(_elsewhere, "a.json");
        var second = Path.Combine(_elsewhere, "b.json");
        File.WriteAllText(first, "{}");

        Assert.Equal(1u, AtomicFile.LinkCount(first));

        using var link = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c mklink /H \"{second}\" \"{first}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        link.WaitForExit();

        Assert.Equal(2u, AtomicFile.LinkCount(first));
    }
}
