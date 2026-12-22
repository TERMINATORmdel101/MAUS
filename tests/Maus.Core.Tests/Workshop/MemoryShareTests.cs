using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

/// <summary>Mémoire presque pleine : ce qui se lance avec Windows, ce qui est installé à côté, et le reste.</summary>
public class MemoryShareTests
{
    private const string Local = @"C:\Users\Bob\AppData\Local\";

    private static readonly SystemFolders Folders = new(@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\ProgramData");

    private static ProcessSample Process(string path, long megabytes = 1024, int session = 1, int pid = 10) =>
        new(pid, Path.GetFileName(path), path, 0, 0, megabytes << 20, 0, null, session, null);

    private static MemoryShare Of(StartupPrograms startup, params ProcessSample[] processes) => MemoryShare.Of(processes, startup, Folders, sessionId: 1);

    [Theory]
    [InlineData(@"C:\Program Files\Outil\outil.exe", @"C:\PROGRAM FILES\Outil\OUTIL.exe", true)]
    [InlineData(Local + @"Discord\Update.exe", Local + @"Discord\app-1.0\Discord.exe", true)]
    [InlineData(@"D:\Outils\un.exe", @"D:\Outils\un.exe", true)]
    [InlineData(@"D:\Outils\un.exe", @"D:\Outils\deux.exe", false)]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe", @"C:\Program Files (x86)\Steam\bin\cef\steamwebhelper.exe", null)]
    [InlineData(@"C:\Program Files\Microsoft Office\root\Office16\ONENOTEM.EXE", @"C:\Program Files\Microsoft Office\root\Office16\EXCEL.EXE", null)]
    [InlineData(Local + @"Discord\Update.exe", Local + @"Discord\outil.exe", null)]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe", @"C:\Program Files (x86)\Steam\steamapps\common\Jeu\jeu.exe", false)]
    [InlineData(@"C:\Program Files\un.exe", @"C:\Program Files\Autre\autre.exe", false)]
    [InlineData(Local + @"Programs\un.exe", Local + @"Programs\Autre\autre.exe", false)]
    [InlineData(@"C:\Users\Bob\Desktop\un.exe", @"C:\Users\Bob\Desktop\deux.exe", false)]
    public void A_program_is_said_started_with_windows_by_its_file_or_its_launcher_only(string launched, string running, bool? linked)
    {
        var share = Of(new([launched], [], Complete: true), Process(running));

        // Sans réponse : le même dossier ne dit pas si la personne a ouvert ce programme elle-même.
        Assert.Equal(linked == true ? 1 : 0, share.WithWindows.Count);
        Assert.Equal(linked is null ? 1 : 0, share.Beside.Count);
        Assert.Equal(linked == false ? 1 : 0, share.Others.Count);
        Assert.Equal(linked is null, Assert.Single(share.Lines).Contains("MAUS ne sait pas", StringComparison.Ordinal));
    }

    [Fact]
    public void A_store_application_is_linked_by_its_package()
    {
        var share = Of(new([], ["Editeur.Appli"], Complete: true),
            Process(@"C:\Program Files\WindowsApps\Editeur.Appli_1.2.3.0_x64__abc\Appli.exe"),
            Process(@"C:\Program Files\WindowsApps\Editeur.AppliPlus_1.2.3.0_x64__abc\Plus.exe"));

        Assert.Equal("Appli.exe", Assert.Single(share.WithWindows).Name);
        Assert.Equal("Plus.exe", Assert.Single(share.Others).Name);
    }

    [Fact]
    public void Windows_services_and_shared_hosts_are_never_said_to_be_opened_by_the_person()
    {
        var share = Of(new([], [], Complete: true),
            Process(@"C:\Windows\explorer.exe"),
            Process(@"C:\Program Files\Service\service.exe", session: 0),
            Process(@"C:\Program Files (x86)\Microsoft\EdgeWebView\msedgewebview2.exe"),
            Process(@"C:\Program Files\Petit\petit.exe", megabytes: 20),
            Process(@"C:\Program Files\Jeu\jeu.exe") with { Path = null });

        Assert.Empty(share.WithWindows);
        Assert.Empty(share.Beside);
        Assert.Empty(share.Others);
        Assert.Empty(share.Lines);
    }

    [Fact]
    public void The_three_biggest_programs_of_each_part_are_named_with_their_total()
    {
        ProcessSample[] processes =
        [
            Process(@"C:\Program Files\A\a.exe", 1024, pid: 1), Process(@"C:\Program Files\A\a.exe", 1024, pid: 2),
            .. Enumerable.Range(1, 4).Select(i => Process($@"C:\Program Files\B{i}\b{i}.exe", 500 * i, pid: 10 + i)),
        ];

        var share = Of(new([@"C:\Program Files\A\a.exe"], [], Complete: true), processes);

        Assert.Equal($"Réglés pour se lancer avec Windows : a.exe ({2.0:0.0} Go en 2 processus).", share.Lines[0]);
        Assert.Equal($"Les autres, sans doute ouverts par vous : b4.exe ({2.0:0.0} Go), b3.exe ({1.5:0.0} Go), b2.exe ({1.0:0.0} Go).", share.Lines[1]);

        // Liste du démarrage lue en partie : MAUS ne laisse pas croire que tout le reste a été ouvert par la personne.
        Assert.EndsWith("l'un d'eux peut s'être lancé tout seul.", (share with { Complete = false }).Lines[1], StringComparison.Ordinal);
    }
}
