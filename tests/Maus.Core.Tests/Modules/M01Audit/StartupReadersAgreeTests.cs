using Maus.Core.Modules.M01Audit;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Platform;
using Maus.Core.Tests.Modules.M12Startup;
using Microsoft.Win32;

namespace Maus.Core.Tests.Modules.M01Audit;

/// <summary>
/// Les Modules 1 et 12 lisent les mêmes entrées de démarrage : devant le même PC, ils doivent parler du même programme, et ni l'un ni
/// l'autre n'ouvre un partage réseau.
/// </summary>
public sealed class StartupReadersAgreeTests
{
    private const string Publisher = "Éditeur d'essai";
    private const string Entry = "Essai";
    private const string FolderFile = FakeStartupEnvironment.UserFolder + @"\Essai";

    private static async Task<(Finding Signature, IReadOnlyList<Finding> Startup)> ReadAsync(M01Pc pc)
    {
        var context = pc.CreateContext();
        var signature = (await pc.Module.DetectAsync(context, CancellationToken.None)).Single(f => f.Id == "M01.unsigned-startup");
        return (signature, await new StartupAppsModule(pc.Startup).DetectAsync(context, CancellationToken.None));
    }

    /// <summary>Le programme existe : le Module 1 le nomme, le Module 12 lit son éditeur, qui n'est inscrit que sur ce fichier.</summary>
    [Theory]
    [InlineData(@"C:\Outils divers\outil.exe /tray", @"C:\Outils divers\outil.exe", RegistryHive.LocalMachine)]
    [InlineData(@"C:\Outils divers\outil.exe /tray", @"C:\Outils divers\outil.exe", RegistryHive.CurrentUser)]
    [InlineData(@"""C:\Outils divers\outil"" /tray", @"C:\Outils divers\outil.exe", RegistryHive.LocalMachine)]
    [InlineData(@"%SystemRoot%\outil.exe /tray", @"C:\Windows\outil.exe", RegistryHive.LocalMachine)]
    public async Task Both_modules_name_the_same_program(string command, string program, RegistryHive hive)
    {
        var pc = new M01Pc();
        pc.Registry.Set(hive, hive == RegistryHive.LocalMachine ? M01Pc.HklmRun : M01Pc.HkcuRun, Entry, command);
        pc.Files.AddFile(program).SetVersionInfo(program, Publisher);
        pc.Signatures.Statuses[program] = SignatureStatus.Unsigned;

        var (signature, startup) = await ReadAsync(pc);
        var entry = startup.Single(f => f.Id.EndsWith("-run-essai", StringComparison.Ordinal));

        Assert.Equal($"1 programme non signé : {Entry} ({program})", signature.Current, ignoreCase: true);
        Assert.Equal($"activé · {Publisher}", entry.Current);

        // Une entrée du profil ne dit rien des autres comptes, dans les deux modules.
        Assert.Equal(hive == RegistryHive.CurrentUser, entry.ReadInProfile);
        Assert.Equal(hive == RegistryHive.CurrentUser, signature.WithoutProfile is null);
    }

    [Fact]
    public async Task Both_modules_say_when_the_program_is_gone()
    {
        var pc = new M01Pc();
        pc.Registry.Set(RegistryHive.LocalMachine, M01Pc.HklmRun, Entry, @"""C:\Outils\absent.exe""");

        var (signature, startup) = await ReadAsync(pc);

        Assert.Equal($"1 entrée sans programme : {Entry}", signature.Current);
        Assert.Equal("activé · programme introuvable", startup.Single(f => f.Id == "M12.hklm-run-essai").Current);
    }

    /// <summary>Un nom sans dossier se cherche dans Windows : le Module 1 le trouve, le Module 12 ne le dit pas absent.</summary>
    [Fact]
    public async Task A_name_without_folder_found_by_one_module_is_not_called_gone_by_the_other()
    {
        var pc = new M01Pc();
        pc.Registry.Set(RegistryHive.LocalMachine, M01Pc.HklmRun, Entry, "outil.exe /tray");
        pc.Files.AddFile(@"C:\Windows\outil.exe");
        pc.Signatures.Statuses[@"C:\Windows\outil.exe"] = SignatureStatus.Unsigned;

        var (signature, startup) = await ReadAsync(pc);

        Assert.Equal($@"1 programme non signé : {Entry} (C:\Windows\outil.exe)", signature.Current);
        Assert.DoesNotContain("introuvable", startup.Single(f => f.Id == "M12.hklm-run-essai").Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Neither_module_judges_a_shortcut_that_cannot_be_read()
    {
        var pc = new M01Pc();
        pc.Files.AddFile(FolderFile + ".lnk");

        var (signature, startup) = await ReadAsync(pc);
        var entry = startup.Single(f => f.Id.StartsWith("M12.user-folder-", StringComparison.Ordinal));

        Assert.Equal(FindingStatus.Info, signature.Status);
        Assert.Contains("1 non vérifié : Essai.lnk", signature.Current, StringComparison.Ordinal);
        Assert.Equal(FindingStatus.Info, entry.Status);
        Assert.StartsWith("MAUS ne peut pas juger ce raccourci", entry.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Both_modules_name_a_script_of_the_startup_folder()
    {
        const string script = FolderFile + ".cmd";
        var pc = new M01Pc();
        pc.Files.AddFile(script);
        pc.Signatures.Statuses[script] = SignatureStatus.Unsigned;

        var (signature, startup) = await ReadAsync(pc);

        Assert.Equal($"1 programme non signé : Essai.cmd ({script})", signature.Current);
        var entry = startup.Single(f => f.Id.StartsWith("M12.user-folder-", StringComparison.Ordinal));
        Assert.Contains(script, entry.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("introuvable", entry.Current, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Neither_module_opens_a_network_path()
    {
        var pc = new M01Pc();
        pc.Registry.Set(RegistryHive.LocalMachine, M01Pc.HklmRun, Entry, @"""\\serveur\partage\outil.exe""");

        var (signature, startup) = await ReadAsync(pc);

        Assert.Contains(@"\\serveur\partage\outil.exe", signature.Current, StringComparison.Ordinal);
        var entry = startup.Single(f => f.Id == "M12.hklm-run-essai");
        Assert.Contains(@"\\serveur\partage\outil.exe", entry.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("introuvable", entry.Current, StringComparison.Ordinal);
        Assert.DoesNotContain(pc.Files.Asked, path => path.StartsWith(@"\\", StringComparison.Ordinal));
    }

    /// <summary>Dossier Démarrage redirigé sur un partage : aucun des deux ne le parcourt, et les deux le disent.</summary>
    [Fact]
    public async Task Neither_module_opens_a_startup_folder_on_the_network()
    {
        const string folder = @"\\serveur\profils\Startup";
        var pc = new M01Pc { Startup = new FakeStartupEnvironment { UserStartupFolder = folder } };
        pc.Files.AddFile(folder + @"\outil.exe");

        var (signature, startup) = await ReadAsync(pc);

        Assert.Contains($"1 non vérifié : {folder}", signature.Current, StringComparison.Ordinal);
        var source = startup.Single(f => f.Id == "M12.source-user-folder");
        Assert.Equal(FindingStatus.Unknown, source.Status);
        Assert.Contains("partage réseau", source.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(pc.Files.Asked, path => path.StartsWith(@"\\", StringComparison.Ordinal));
    }
}
