using System.Runtime.InteropServices;
using Maus.Core.Platform;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

/// <summary>« Je n'ai plus de place » : cinq lignes fixes, ce qu'on perd avant la taille, aucun total, rien de supprimé par MAUS.</summary>
public sealed class SpacePlanTests
{
    private const string Profile = @"X:\Users\personne";

    private static string Size(long bytes) => bytes + " o";

    private static SpaceNode Folder(string path, string name, long bytes, bool unread = false) => new() { Path = path, Name = name, Bytes = bytes, Online = unread };

    /// <summary>Un lecteur X: avec le dossier Téléchargements de la personne.</summary>
    private static SpaceReport Analysis(long downloads = 5000, bool unread = false, IReadOnlyList<SpaceFile>? largest = null)
    {
        var root = Folder(@"X:\", "X:", 100_000);
        var users = Folder(@"X:\Users", "Users", 50_000);
        var person = Folder(Profile, "personne", 40_000);
        person.Folders.Add(Folder(Profile + @"\Downloads", "Downloads", downloads, unread));
        users.Folders.Add(person);
        root.Folders.Add(users);
        return new SpaceReport(root, largest ?? [], 10, 5, 0, TimeSpan.FromSeconds(1));
    }

    private static IReadOnlyList<SpaceLine> Build(RecycleBinContent? bin = null, SpaceReport? analysis = null, bool read = true, bool scanning = false) =>
        SpacePlan.Build(bin, read, analysis, scanning, Profile, Size);

    [Fact]
    public void There_are_five_fixed_lines_from_the_simplest_to_the_most_delicate()
    {
        var lines = Build(new RecycleBinContent(1000, 3), Analysis());

        Assert.Equal(
            new SpaceAction?[] { SpaceAction.OpenRecycleBin, SpaceAction.OpenDownloads, SpaceAction.OpenCleanupPage, null, SpaceAction.OpenInstalledApps },
            lines.Select(l => l.Action));
        Assert.Equal(["Corbeille", "Téléchargements", "Fichiers temporaires et ancienne version de Windows", "Les plus gros fichiers de votre dossier personnel", "Programmes installés"], lines.Select(l => l.Title));
        Assert.DoesNotContain(lines, l => l.Title.Contains("OneDrive", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_line_says_what_is_lost_and_leaves_the_size_to_its_own_sentence()
    {
        foreach (var line in Build())
        {
            Assert.StartsWith("Ce que vous perdez :", line.Loss, StringComparison.Ordinal);
            Assert.DoesNotContain("Ce que vous perdez", line.Size, StringComparison.Ordinal);
        }
    }

    /// <summary>Aucune action ne supprime : la liste est fermée, et chaque bouton ouvre un endroit ou lance l'analyse.</summary>
    [Fact]
    public void No_action_deletes_anything()
    {
        Assert.Equal(["OpenRecycleBin", "OpenDownloads", "OpenCleanupPage", "Analyze", "OpenInstalledApps"], Enum.GetNames<SpaceAction>());
        Assert.All(Build(), l => Assert.DoesNotContain("Supprimer", l.Button, StringComparison.OrdinalIgnoreCase));
        Assert.All(Build(), l => Assert.DoesNotContain("Vider", l.Button, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void No_total_is_promised()
    {
        var lines = Build(new RecycleBinContent(1000, 3), Analysis(largest: [new SpaceFile(Profile + @"\a.iso", "a.iso", 9000)]));

        Assert.All(lines, l => Assert.DoesNotContain("total", l.Size + l.Loss, StringComparison.OrdinalIgnoreCase));
        Assert.All(lines, l => Assert.DoesNotContain("gagn", l.Size + l.Loss, StringComparison.OrdinalIgnoreCase));
        Assert.All(lines, l => Assert.DoesNotContain("libérerez", l.Size + l.Loss, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_pages_opened_in_windows_are_ones_the_launcher_accepts()
    {
        Assert.True(SettingsPages.IsValid(SpacePlan.CleanupPage));
        Assert.True(SettingsPages.IsValid(SpacePlan.InstalledAppsPage));
    }

    [Fact]
    public void The_recycle_bin_size_comes_from_windows_and_an_unread_one_is_never_zero()
    {
        Assert.Equal("Taille : 1000 o.", Build(new RecycleBinContent(1000, 3))[0].Size);
        Assert.Equal("La Corbeille est vide.", Build(new RecycleBinContent(0, 0))[0].Size);
        var unread = Build(null)[0].Size;
        Assert.Equal("Taille : Windows ne l'a pas donnée.", unread);
        Assert.DoesNotContain("0", unread, StringComparison.Ordinal);
    }

    /// <summary>Tant que Windows n'a pas été interrogé, la ligne ne dit pas qu'il n'a pas répondu.</summary>
    [Fact]
    public void A_recycle_bin_not_asked_yet_is_not_reported_as_unanswered()
    {
        Assert.Equal("Taille : pas encore lue.", Build(null, read: false)[0].Size);
        Assert.Equal("Taille : 1000 o.", Build(new RecycleBinContent(1000, 3), read: false)[0].Size);
    }

    [Fact]
    public void Downloads_are_sized_only_from_the_analysis_and_only_when_counted()
    {
        Assert.Equal("Taille : pas encore comptée. Le bouton « Analyser », en haut de la page, la compte.", Build()[1].Size);
        Assert.Equal("Taille : 5000 o.", Build(analysis: Analysis(5000))[1].Size);
        Assert.Contains("non comptée", Build(analysis: Analysis(unread: true))[1].Size, StringComparison.Ordinal);

        // Autre lecteur, ou dossier déplacé : jamais une taille inventée.
        var elsewhere = new SpaceReport(Folder(@"Y:\", "Y:", 10), [], 1, 1, 0, TimeSpan.Zero);
        Assert.Equal("Taille : ce dossier n'est pas dans l'analyse.", Build(analysis: elsewhere)[1].Size);
        Assert.Equal("Taille : ce dossier n'est pas dans l'analyse.", SpacePlan.Build(null, true, Analysis(), false, null, Size)[1].Size);
    }

    /// <summary>L'arbre est réduit avant d'arriver : un dossier lu et compté, mais petit, n'y est plus. La ligne ne dit pas qu'il n'a pas été lu.</summary>
    [Theory]
    [InlineData(0L)]
    [InlineData(10L)]
    [InlineData(1000L)]
    public void A_small_downloads_folder_dropped_from_the_reduced_tree_is_said_to_be_small(long bytes)
    {
        var analysis = Analysis(downloads: bytes);
        SpaceAnalyzer.Compact(analysis.Root, SpaceAnalyzer.MaxChannelEntries);
        Assert.Null(SpacePlan.FindFolder(analysis.Root, Profile + @"\Downloads"));

        var line = Build(analysis: analysis)[1].Size;

        Assert.Equal("Taille : trop petite pour figurer dans l'analyse, ou dossier absent de cet endroit.", line);
        Assert.DoesNotContain("pas dans l'analyse", line, StringComparison.Ordinal);
    }

    [Fact]
    public void A_downloads_folder_below_an_unread_folder_is_not_counted_rather_than_small()
    {
        var root = Folder(@"X:\", "X:", 100);
        var users = Folder(@"X:\Users", "Users", 0, unread: true);
        root.Folders.Add(users);

        Assert.Contains("non comptée", Build(analysis: new SpaceReport(root, [], 1, 1, 0, TimeSpan.Zero))[1].Size, StringComparison.Ordinal);
    }

    /// <summary>Pendant l'analyse : aucun bouton qui ne ferait rien, et les lignes le disent.</summary>
    [Fact]
    public void While_a_scan_runs_the_lines_say_so_and_offer_no_scan_button()
    {
        var lines = Build(scanning: true);

        Assert.Null(lines[3].Action);
        Assert.Equal(string.Empty, lines[3].Button);
        Assert.Equal("Taille : analyse en cours.", lines[3].Size);
        Assert.Equal("Taille : analyse en cours.", lines[1].Size);
        Assert.Equal(SpaceAction.Analyze, Build()[3].Action);
    }

    [Fact]
    public void The_largest_files_wait_for_an_analysis_then_keep_the_personal_ones_only()
    {
        var before = Build()[3];
        Assert.Equal(SpaceAction.Analyze, before.Action);
        Assert.Empty(before.Files);

        SpaceFile[] files =
        [
            new(@"X:\hiberfil.sys", "hiberfil.sys", 90_000),
            new(Profile + @"\Videos\a.mkv", "a.mkv", 8000),
            new(Profile + @"\Videos\b.mkv", "b.mkv", 9000),
            new(@"X:\Users\autre\c.mkv", "c.mkv", 7000),
            new(Profile + @"2\d.mkv", "d.mkv", 6000),
            .. Enumerable.Range(1, 6).Select(i => new SpaceFile(Profile + $@"\e{i}.bin", $"e{i}.bin", 100 * i)),
        ];
        var after = Build(analysis: Analysis(largest: files))[3];

        Assert.Null(after.Action);
        Assert.Equal(string.Empty, after.Button);
        Assert.Equal(["b.mkv", "a.mkv", "e6.bin", "e5.bin", "e4.bin"], after.Files.Select(f => f.Name));
    }

    /// <summary>Un fichier d'application rangé dans AppData (boîte aux lettres, disque virtuel) n'est pas proposé : rien ne dit à la personne de le supprimer.</summary>
    [Fact]
    public void Application_data_is_not_offered_among_the_personal_large_files()
    {
        SpaceFile[] files =
        [
            new(Profile + @"\AppData\Local\app\boite.dat", "boite.dat", 90_000),
            new(Profile + @"\appdata\Roaming\disque.vhdx", "disque.vhdx", 80_000),
            new(Profile + @"\AppDataAutre\film.mkv", "film.mkv", 7000),
            new(Profile + @"\Videos\a.mkv", "a.mkv", 8000),
        ];

        var line = Build(analysis: Analysis(largest: files))[3];

        Assert.Equal(["a.mkv", "film.mkv"], line.Files.Select(f => f.Name));
        Assert.Contains("AppData", line.Loss, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_personal_large_file_the_line_says_so()
    {
        var none = Build(analysis: Analysis(largest: [new SpaceFile(@"X:\pagefile.sys", "pagefile.sys", 1 << 30)]))[3];

        Assert.Empty(none.Files);
        Assert.Contains("Aucun des plus gros fichiers", none.Size, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"X:\Users\personne\Downloads", true)]
    [InlineData(@"x:\users\PERSONNE\downloads\", true)]
    [InlineData(@"X:\", true)]
    [InlineData(@"X:\Users\personne\Absent", false)]
    [InlineData(@"Y:\Users", false)]
    public void A_folder_is_found_in_the_tree_whatever_the_case(string path, bool found) =>
        Assert.Equal(found, SpacePlan.FindFolder(Analysis().Root, path) is not null);

    /// <summary>
    /// <c>SHQUERYRBINFO</c> en 64 bits : 24 octets, <c>i64Size</c> au décalage 8 et <c>i64NumItems</c> au décalage 16 (<c>shellapi.h</c> ne
    /// compacte la structure que dans un programme 32 bits). Un autre décalage ferait lire de mauvais octets, ou écrire après la structure.
    /// </summary>
    [Fact]
    public void The_recycle_bin_structure_has_the_layout_windows_writes_in_64_bits()
    {
        Assert.Equal(24, Marshal.SizeOf<RecycleBin.QueryInfo>());
        Assert.Equal(0, (int)Marshal.OffsetOf<RecycleBin.QueryInfo>(nameof(RecycleBin.QueryInfo.Size)));
        Assert.Equal(8, (int)Marshal.OffsetOf<RecycleBin.QueryInfo>(nameof(RecycleBin.QueryInfo.Bytes)));
        Assert.Equal(16, (int)Marshal.OffsetOf<RecycleBin.QueryInfo>(nameof(RecycleBin.QueryInfo.Items)));
    }

    /// <summary>Windows répond toujours pour la Corbeille, vide ou non : une réponse absente serait une structure refusée.</summary>
    [Fact]
    public void Windows_gives_a_recycle_bin_size()
    {
        var bin = RecycleBin.Read();

        Assert.NotNull(bin);
        Assert.True(bin is { Bytes: >= 0, Items: >= 0 });

        // Une Corbeille sans élément n'a pas d'octets : la taille et le nombre viennent bien chacun de leur champ.
        Assert.True(bin.Items > 0 || bin.Bytes == 0);
    }
}
