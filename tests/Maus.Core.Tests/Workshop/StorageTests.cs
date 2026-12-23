using Maus.Core.Platform;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Workshop;

public sealed class StorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "maus-space-" + Guid.NewGuid().ToString("N"));

    public StorageTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Make(string relative, long bytes)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        stream.SetLength(bytes);
        return path;
    }

    [Fact]
    public void Sizes_add_up_and_big_files_stand_out()
    {
        Make(Path.Combine("videos", "film.mkv"), 3 << 20);
        Make(Path.Combine("videos", "extras", "bonus.mkv"), 2 << 20);
        for (var i = 0; i < 5; i++)
        {
            Make(Path.Combine("documents", $"note{i}.txt"), 1000);
        }

        var report = SpaceAnalyzer.Scan(_root);

        // Le profil d'un autre compte n'est jamais lu : compté comme illisible, ses fichiers n'apparaissent nulle part.
        var skipped = SpaceAnalyzer.Scan(_root, skip: [Path.Combine(_root, "videos")]);
        Assert.Equal(5000, skipped.Root.Bytes);
        Assert.Equal(1, skipped.Inaccessible);
        Assert.DoesNotContain(skipped.Largest, f => f.Name.EndsWith(".mkv", StringComparison.Ordinal));
        Assert.True(SpaceAnalyzer.IsUnder(Path.Combine(_root, "videos", "extras"), [Path.Combine(_root, "videos")]));
        Assert.False(SpaceAnalyzer.IsUnder(Path.Combine(_root, "videos2"), [Path.Combine(_root, "videos")]));

        Assert.Equal((3L << 20) + (2L << 20) + 5000, report.Root.Bytes);
        Assert.Equal(7, report.Files);
        Assert.Equal("videos", report.Root.Folders[0].Name);
        Assert.Equal("film.mkv", report.Largest[0].Name);
        Assert.Equal("bonus.mkv", report.Largest[1].Name);
        var documents = report.Root.Folders.Single(f => f.Name == "documents");
        Assert.Empty(documents.BigFiles);
        Assert.Equal(5, documents.OtherFiles);
        Assert.Equal(5000, documents.OtherBytes);
        Assert.Same(report.Root, documents.Parent);
    }

    [Fact]
    public void Very_deep_folders_stop_at_the_depth_limit_instead_of_crashing()
    {
        var deep = _root;
        for (var i = 0; i < SpaceAnalyzer.MaxDepth + 20; i++)
        {
            deep = Path.Combine(deep, "d");
        }

        Directory.CreateDirectory(deep);
        File.WriteAllBytes(Path.Combine(deep, "fond.bin"), new byte[10]);

        var report = SpaceAnalyzer.Scan(_root);

        Assert.Equal(1, report.Inaccessible);
        Assert.Equal(0, report.Files);
    }

    /// <summary>Une jonction : l'autre dossier, ailleurs sur le disque, n'est ni suivi ni compté.</summary>
    private void Junction(string link, string target)
    {
        using var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", "mklink", "/J", Path.Combine(_root, link), target])
        { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        mklink.WaitForExit();
        Assert.Equal(0, mklink.ExitCode);
    }

    [Fact]
    public void A_junction_or_a_link_is_neither_followed_nor_counted()
    {
        Make(Path.Combine("ici", "note.bin"), 1000);
        var elsewhere = Path.Combine(Path.GetTempPath(), "maus-space-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(elsewhere);
        try
        {
            File.WriteAllBytes(Path.Combine(elsewhere, "gros.bin"), new byte[5 << 20]);
            Junction("jonction", elsewhere);
            try
            {
                File.CreateSymbolicLink(Path.Combine(_root, "lien.bin"), Path.Combine(elsewhere, "gros.bin"));
            }
            catch (IOException)
            {
                // Windows réserve la création d'un lien symbolique aux administrateurs et au mode développeur : la jonction suffit alors.
            }

            var report = SpaceAnalyzer.Scan(_root);

            Assert.Equal(1000, report.Root.Bytes);
            Assert.Equal(1, report.Files);
            Assert.Equal(0, report.Inaccessible);
            Assert.Equal("ici", Assert.Single(report.Root.Folders).Name);
        }
        finally
        {
            Directory.Delete(Path.Combine(_root, "jonction"));
            Directory.Delete(elsewhere, recursive: true);
        }
    }

    [Fact]
    public void A_file_marked_offline_counts_for_the_space_it_really_takes()
    {
        var path = Path.Combine(_root, "garde.bin");
        File.WriteAllBytes(path, new byte[3 << 20]);
        File.SetAttributes(path, FileAttributes.Offline);

        Assert.Equal(3L << 20, SpaceAnalyzer.Scan(_root).Root.Bytes);
    }

    /// <summary>Réponses choisies pour les dossiers et les fichiers d'une liste ; le disque répond pour les autres.</summary>
    private sealed class FakeProbe : IFileProbe
    {
        private readonly FileProbe _real = new();

        public Dictionary<string, (FileAttributes Attributes, uint Tag)?> Folders { get; } = [];

        public long? OnDisk { get; init; }

        public (FileAttributes Attributes, uint Tag)? Read(string path) =>
            Folders.TryGetValue(Path.GetFileName(path), out var answer) ? answer : _real.Read(path);

        public long? BytesOnDisk(string path) => OnDisk;
    }

    private const FileAttributes ReparseFolder = FileAttributes.Directory | FileAttributes.ReparsePoint;
    private const FileAttributes OnOpen = (FileAttributes)0x40000;
    private const FileAttributes OnDataAccess = (FileAttributes)0x400000;

    [Fact]
    public void A_synchronized_folder_kept_on_the_pc_is_counted_and_one_kept_online_is_reported()
    {
        Make(Path.Combine("OneDrive", "Photos", "vacances.bin"), 5 << 20);
        Make(Path.Combine("EnLigne", "a.bin"), 2 << 20);
        Make(Path.Combine("Inconnu", "b.bin"), 2 << 20);
        Make(Path.Combine("Devenu un lien", "c.bin"), 2 << 20);
        var probe = new FakeProbe
        {
            Folders =
            {
                ["OneDrive"] = (ReparseFolder, 0x9000601A),
                ["Photos"] = (ReparseFolder, 0x9000601A),
                ["EnLigne"] = (ReparseFolder | OnDataAccess, 0x9000601A),
                ["Inconnu"] = (ReparseFolder, 0x9000001C),
                ["Devenu un lien"] = (ReparseFolder, 0xA0000003),
            },
        };

        var report = SpaceAnalyzer.Scan(_root, probe);

        Assert.Equal(5L << 20, report.Root.Bytes);
        Assert.Equal(1, report.Files);
        Assert.Equal(2, report.Online);
        Assert.Equal(0, report.Inaccessible);
        Assert.Equal(["EnLigne", "Inconnu"], report.Root.Folders.Where(f => f.Online).Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(report.Root.Folders, f => f.Name == "Devenu un lien");

        // Le regroupement avant le passage par le canal garde les dossiers non comptés à la vue.
        SpaceAnalyzer.Compact(report.Root, 1);
        Assert.Equal(2, report.Root.Folders.Count(f => f.Online));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_unread_folder_stays_in_sight_even_deep_under_an_empty_one(bool online)
    {
        Directory.CreateDirectory(Path.Combine(_root, "vide", "vide aussi"));
        var root = SpaceAnalyzer.Scan(_root).Root;
        SpaceNode Child(SpaceNode parent, string name)
        {
            var child = new SpaceNode { Path = Path.Combine(parent.Path, name), Name = name };
            parent.Folders.Add(child);
            return child;
        }

        var unread = Child(Child(Child(root, "OneDrive"), "Photos"), "2025");
        unread.Online = online;
        unread.Inaccessible = !online;

        // Deux fois, comme pour un arbre reçu du moteur.
        SpaceAnalyzer.Compact(root, 100);
        SpaceAnalyzer.Compact(root, 100);

        Assert.Same(unread, Assert.Single(Assert.Single(Assert.Single(root.Folders).Folders).Folders));
    }

    [Theory]
    [InlineData(FileAttributes.Directory, FileAttributes.Directory, 0u, nameof(SpaceAnalyzer.FolderKind.Local))]
    [InlineData(ReparseFolder, ReparseFolder, 0xA000000Cu, nameof(SpaceAnalyzer.FolderKind.Link))]
    [InlineData(ReparseFolder, ReparseFolder, 0xA0000003u, nameof(SpaceAnalyzer.FolderKind.Link))]
    [InlineData(FileAttributes.Directory, ReparseFolder, 0xA0000003u, nameof(SpaceAnalyzer.FolderKind.Link))]
    [InlineData(ReparseFolder, ReparseFolder, 0x9000001Au, nameof(SpaceAnalyzer.FolderKind.Local))]
    [InlineData(ReparseFolder, ReparseFolder, 0x9000F01Au, nameof(SpaceAnalyzer.FolderKind.Local))]
    [InlineData(ReparseFolder, ReparseFolder, 0x9000001Cu, nameof(SpaceAnalyzer.FolderKind.Online))]
    [InlineData(ReparseFolder, ReparseFolder, 0x80000018u, nameof(SpaceAnalyzer.FolderKind.Online))]
    [InlineData(ReparseFolder, ReparseFolder | OnDataAccess, 0x9000001Au, nameof(SpaceAnalyzer.FolderKind.Online))]
    [InlineData(ReparseFolder | OnDataAccess, ReparseFolder, 0x9000001Au, nameof(SpaceAnalyzer.FolderKind.Online))]
    [InlineData(ReparseFolder | OnOpen, ReparseFolder, 0x9000001Au, nameof(SpaceAnalyzer.FolderKind.Online))]
    [InlineData(FileAttributes.Directory, FileAttributes.Directory | OnOpen, 0u, nameof(SpaceAnalyzer.FolderKind.Local))]
    public void Only_a_local_folder_or_a_synchronized_one_kept_on_the_pc_is_entered(FileAttributes listed, FileAttributes now, uint tag, string expected) =>
        Assert.Equal(expected, SpaceAnalyzer.KindOf(listed, (now, tag)).ToString());

    [Fact]
    public void A_folder_whose_tag_cannot_be_read_is_not_entered_unless_it_is_an_ordinary_one()
    {
        Assert.Equal(SpaceAnalyzer.FolderKind.Online, SpaceAnalyzer.KindOf(ReparseFolder, null));
        Assert.Equal(SpaceAnalyzer.FolderKind.Local, SpaceAnalyzer.KindOf(FileAttributes.Directory, null));
    }

    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(1L << 20, 1L << 20)]
    [InlineData(null, 0L)]
    public void An_online_only_file_counts_for_what_the_disk_holds_never_for_its_announced_size(long? onDisk, long expected)
    {
        var path = Make("film.bin", 40 << 20);
        File.SetAttributes(path, FileAttributes.Offline);

        var report = SpaceAnalyzer.Scan(_root, new FakeProbe { OnDisk = onDisk });

        Assert.Equal(expected, report.Root.Bytes);
        Assert.Equal(1, report.Files);
        Assert.Equal(FileAttributes.Offline, File.GetAttributes(path));
    }

    [Fact]
    public void Windows_gives_the_tag_of_a_junction_without_following_it()
    {
        Directory.CreateDirectory(Path.Combine(_root, "cible"));
        Junction("jonction", Path.Combine(_root, "cible"));

        var link = new FileProbe().Read(Path.Combine(_root, "jonction"));
        var folder = new FileProbe().Read(Path.Combine(_root, "cible"));

        Assert.Equal(0xA0000003u, link?.Tag);
        Assert.Equal(0u, folder?.Tag);
        Assert.Null(new FileProbe().Read(Path.Combine(_root, "absent")));
        Assert.Null(new FileProbe().BytesOnDisk(Path.Combine(_root, "absent")));
        Directory.Delete(Path.Combine(_root, "jonction"));
    }

    [Fact]
    public void The_space_used_is_read_for_a_whole_drive_only()
    {
        Assert.Null(SpaceAnalyzer.Scan(_root).Used);
        Assert.True(SpaceAnalyzer.UsedOn(Path.GetPathRoot(_root)!) > 0);
    }

    [Theory]
    [InlineData(500L, 200L, 300L)]
    [InlineData(100L, 400L, null)]
    [InlineData(100L, 100L, null)]
    [InlineData(100L, -1L, null)]
    public void Two_sizes_that_do_not_go_together_give_no_space_used(long total, long free, long? expected) =>
        Assert.Equal(expected, SpaceAnalyzer.UsedOf(total, free));

    [Fact]
    public void Windows_gives_the_size_of_the_whole_drive()
    {
        var drive = new DriveInfo(Path.GetPathRoot(_root)!);

        var space = FileProbe.VolumeSpace(drive.Name);

        // Au moins la taille donnée à ce compte, qui peut avoir un quota.
        Assert.True(space?.Total >= drive.TotalSize);
        Assert.InRange(space!.Value.Free, 1, space.Value.Total);
        Assert.Null(FileProbe.VolumeSpace(@"?:\"));
    }

    private const string AccessStore = @"C:\ProgramData\Microsoft\Windows\CapabilityAccessManager";

    private static SpaceReport Measured(long usedGigabytes, string? store = AccessStore) =>
        new(new SpaceNode { Path = @"C:\", Name = "C:", Bytes = 100L << 30 }, [], 10, 5, 1, TimeSpan.Zero, Used: usedGigabytes << 30, UnreadStore: store);

    [Fact]
    public void An_unread_access_store_is_named_only_with_a_large_gap()
    {
        var note = SpaceHints.GapNote(Measured(180), 26300, 1);

        Assert.Contains(AccessStore, note, StringComparison.Ordinal);
        Assert.Contains("peut être l'une des causes", note, StringComparison.Ordinal);
        Assert.Contains("points de restauration", note, StringComparison.Ordinal);
        Assert.Contains("Ne supprimez rien", note, StringComparison.Ordinal);
        Assert.NotNull(SpaceHints.GapNote(Measured(120), 26300, 1));
        Assert.Null(SpaceHints.GapNote(Measured(119), 26300, 1));
        Assert.Null(SpaceHints.GapNote(Measured(100), 26100, 1));
        Assert.Null(SpaceHints.GapNote(Measured(90), 26100, 1));
        Assert.Null(SpaceHints.GapNote(Measured(500, store: null), 26100, 1));
        Assert.Null(SpaceHints.GapNote(Measured(500) with { Used = null }, 26100, 1));
    }

    [Theory]
    [InlineData(26100, 8736, true)]
    [InlineData(26200, 8736, true)]
    [InlineData(26100, 8737, false)]
    [InlineData(26200, 8737, false)]
    [InlineData(26300, 1, false)]
    [InlineData(22631, 1, false)]
    [InlineData(26100, 0, false)]
    [InlineData(0, 0, false)]
    public void A_missing_update_is_mentioned_only_for_the_versions_it_concerns(int build, int revision, bool expected) =>
        Assert.Equal(expected, SpaceHints.GapNote(Measured(180), build, revision)!.Contains("Il manque à ce PC une mise à jour", StringComparison.Ordinal));

    [Fact]
    public void An_access_store_that_refuses_to_be_read_is_noted_by_the_scan()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "ProgramData", "Microsoft", "Windows", "CapabilityAccessManager"));

        Assert.Null(SpaceAnalyzer.Scan(_root).UnreadStore);
        WhileRefused(folder, () => Assert.Equal(folder.FullName, SpaceAnalyzer.Scan(_root).UnreadStore));
    }

    [Fact]
    public void A_folder_that_refuses_to_be_read_is_counted_as_unreadable()
    {
        Make(Path.Combine("ferme", "a.bin"), 2 << 20);
        Make("b.bin", 1000);

        WhileRefused(new DirectoryInfo(Path.Combine(_root, "ferme")), () =>
        {
            var report = SpaceAnalyzer.Scan(_root);

            Assert.Equal(1000, report.Root.Bytes);
            Assert.Equal(1, report.Inaccessible);
            Assert.True(Assert.Single(report.Root.Folders).Inaccessible);
        });
    }

    /// <summary>Refuse la lecture du dossier le temps de l'essai, puis la rend.</summary>
    private static void WhileRefused(DirectoryInfo folder, Action check)
    {
        var rights = folder.GetAccessControl();
        var refusal = new System.Security.AccessControl.FileSystemAccessRule(
            System.Security.Principal.WindowsIdentity.GetCurrent().User!, System.Security.AccessControl.FileSystemRights.ListDirectory, System.Security.AccessControl.AccessControlType.Deny);
        rights.AddAccessRule(refusal);
        folder.SetAccessControl(rights);
        try
        {
            check();
        }
        finally
        {
            rights.RemoveAccessRule(refusal);
            folder.SetAccessControl(rights);
        }
    }

    [Theory]
    [InlineData(@"C:\Windows", true)]
    [InlineData("C:/Windows", true)]
    [InlineData(@"D:\", true)]
    [InlineData(@"\\serveur\partage", false)]
    [InlineData("//serveur/partage", false)]
    [InlineData(@"\/serveur/partage", false)]
    [InlineData(@"/\serveur\partage", false)]
    [InlineData(@"\\?\C:\Windows", false)]
    [InlineData("//?/C:/Windows", false)]
    [InlineData(@"\\.\C:\Windows", false)]
    [InlineData("//./C:/Windows", false)]
    [InlineData(@"\??\C:\Windows", false)]
    [InlineData(@"\Windows", false)]
    [InlineData("C:Windows", false)]
    [InlineData("Windows", false)]
    public void Only_a_local_folder_can_be_scanned(string root, bool accepted) =>
        Assert.Equal(accepted, SpaceAnalyzer.IsLocalRoot(root));

    [Fact]
    public void Scanning_can_be_stopped()
    {
        Make("a.bin", 10);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => SpaceAnalyzer.Scan(_root, cancellationToken: cancellation.Token));
    }

    [Theory]
    [InlineData(@"C:\hiberfil.sys", "Veille prolongée")]
    [InlineData(@"C:\Windows\WinSxS", "Magasin des composants")]
    [InlineData(@"C:\Users\Alex\AppData\Local\Temp", "temporaires")]
    [InlineData(@"C:\Windows.old", "Ancienne version")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows\CapabilityAccessManager", "Ne rien y supprimer")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows\CapabilityAccessManager\CapabilityAccessManager.db-wal", "autorisations d'accès")]
    public void Well_known_space_eaters_are_explained(string path, string expected)
    {
        Assert.Contains(expected, SpaceHints.Describe(path)!.Text, StringComparison.Ordinal);
    }

    /// <summary>La consigne se lit avant l'explication : ne pas toucher, Windows s'en occupe, ou à la personne de voir.</summary>
    [Theory]
    [InlineData(@"C:\Windows\WinSxS", "Ne pas toucher.")]
    [InlineData(@"C:\Windows\Installer", "Ne pas toucher.")]
    [InlineData(@"C:\Windows\System32\DriverStore", "Ne pas toucher.")]
    [InlineData(@"C:\System Volume Information", "Ne pas toucher.")]
    [InlineData(@"C:\pagefile.sys", "Ne pas toucher.")]
    [InlineData(@"C:\swapfile.sys", "Ne pas toucher.")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows\CapabilityAccessManager", "Ne pas toucher.")]
    [InlineData(@"C:\Windows\SoftwareDistribution", "Windows s'en occupe.")]
    [InlineData(@"C:\Windows.old", "Windows s'en occupe.")]
    [InlineData(@"C:\Windows\Temp", "Windows s'en occupe.")]
    [InlineData(@"C:\$Recycle.Bin", "À vous de voir.")]
    [InlineData(@"C:\Users\Alex\Downloads", "À vous de voir.")]
    [InlineData(@"D:\SteamLibrary", "À vous de voir.")]
    [InlineData(@"D:\XboxGames", "À vous de voir.")]
    [InlineData(@"C:\Users\Alex\OneDrive", "À vous de voir.")]
    [InlineData(@"C:\hiberfil.sys", "À vous de voir.")]
    [InlineData(@"C:\Users\Alex\AppData\Local\Google\Chrome\User Data\OptGuideOnDeviceModel", "À vous de voir.")]
    [InlineData(@"C:\Users\Alex\AppData\Local\Google\Chrome\User Data\OptGuideOnDeviceModel\1.0\weights.bin", "À vous de voir.")]
    public void Each_known_place_says_first_who_takes_care_of_it(string path, string expected)
    {
        var hint = SpaceHints.Describe(path)!;

        Assert.Equal(expected + " " + hint.Text, hint.ToString());
    }

    /// <summary>La page dit ailleurs de lire ce que Windows propose avant de cocher : ces textes ne promettent rien d'autre.</summary>
    [Theory]
    [InlineData(@"C:\Windows\Temp")]
    [InlineData(@"C:\Windows\WinSxS")]
    [InlineData(@"C:\Windows\SoftwareDistribution")]
    [InlineData(@"C:\Windows.old")]
    public void What_windows_can_clean_is_explained_without_a_promise(string path) =>
        Assert.DoesNotContain("sans risque", SpaceHints.Describe(path)!.Text, StringComparison.Ordinal);

    [Fact]
    public void Ordinary_folders_get_no_hint()
    {
        Assert.Null(SpaceHints.Describe(@"C:\Users\Alex\Musique"));
        Assert.Null(SpaceHints.Describe(@"D:\Copie\CapabilityAccessManager"));
        Assert.Null(SpaceHints.Describe(@"D:\Copie\WinSxS"));
        Assert.Null(SpaceHints.Describe(@"D:\Copie\OptGuideOnDeviceModel"));
        Assert.Null(SpaceHints.Describe(@"D:\Modeles\weights.bin"));
    }

    /// <summary>Windows n'entretient pas une copie : le même nom ailleurs ne reçoit ni consigne, ni explication.</summary>
    [Theory]
    [InlineData(@"D:\Copie\Windows.old")]
    [InlineData(@"D:\Copie\SoftwareDistribution")]
    [InlineData(@"D:\Ancien PC\Windows\SoftwareDistribution")]
    [InlineData(@"D:\Copie\DriverStore")]
    [InlineData(@"D:\Ancien PC\Windows\System32\DriverStore")]
    [InlineData(@"D:\Copie\System Volume Information")]
    [InlineData(@"D:\Copie\$Recycle.Bin")]
    [InlineData(@"D:\Copie\pagefile.sys")]
    [InlineData(@"D:\Copie\swapfile.sys")]
    [InlineData(@"D:\Copie\hiberfil.sys")]
    [InlineData(@"D:\Ancien PC\Windows\WinSxS")]
    [InlineData(@"D:\Ancien PC\Windows\Installer")]
    [InlineData(@"D:\Ancien PC\Windows\Temp")]
    [InlineData(@"D:\Ancien PC\Users\Alex\AppData\Local\Temp")]
    [InlineData(@"D:\Ancien PC\ProgramData\Microsoft\Windows\CapabilityAccessManager")]
    [InlineData(@"C:\Users\Alex\AppData\Local\Microsoft\OneDrive")]
    public void The_same_name_elsewhere_gets_no_hint(string path) =>
        Assert.Null(SpaceHints.Describe(path));

    [Fact]
    public void A_very_deep_tree_goes_through_the_engine_channel()
    {
        var root = new SpaceNode { Path = @"C:\", Name = "C:", Bytes = 8L << 30, Files = 80 };
        var parent = root;
        for (var i = 0; i < 80; i++)
        {
            var child = new SpaceNode { Path = parent.Path + @"\d", Name = "d", Bytes = 8L << 30, Files = 80 };
            parent.Folders.Add(child);
            parent = child;
        }

        SpaceAnalyzer.Compact(root, SpaceAnalyzer.MaxChannelEntries);

        var element = Maus.Core.Engine.Broker.EngineProtocol.ToElement(new SpaceReport(root, [], 80, 81, 0, TimeSpan.Zero));
        Assert.Equal(System.Text.Json.JsonValueKind.Object, element.ValueKind);
    }

    [Fact]
    public void Recycle_bins_of_other_accounts_and_old_profiles_are_set_apart()
    {
        Directory.CreateDirectory(Path.Combine(_root, "$Recycle.Bin", "S-1-5-21-1"));
        Directory.CreateDirectory(Path.Combine(_root, "$Recycle.Bin", "S-1-5-21-2"));

        var folders = SpaceAnalyzer.OtherAccountFolders(_root, "S-1-5-21-1");

        Assert.Contains(Path.Combine(_root, "Windows.old", "Users"), folders);
        Assert.Contains(Path.Combine(_root, "$Recycle.Bin", "S-1-5-21-2"), folders);
        Assert.DoesNotContain(Path.Combine(_root, "$Recycle.Bin", "S-1-5-21-1"), folders);
    }

    [Fact]
    public void A_whole_drive_fits_in_one_message_of_the_engine_and_keeps_its_sizes()
    {
        var root = new SpaceNode { Path = @"C:\", Name = "C:" };
        for (var i = 0; i < 200_000; i++)
        {
            var folder = new SpaceNode { Path = $@"C:\Dossier\Sous-dossier éloigné\{i:D6}", Name = $"{i:D6}", Bytes = 1 + (i * 200L), Files = 2 };
            if (i % 4 == 0)
            {
                folder.BigFiles.Add(new SpaceFile(folder.Path + @"\gros.bin", "gros.bin", folder.Bytes));
            }

            root.Folders.Add(folder);
            root.Bytes += folder.Bytes;
            root.Files += folder.Files;
        }

        root.Folders.Add(new SpaceNode { Path = @"C:\Illisible", Name = "Illisible", Inaccessible = true });
        var bytes = root.Bytes;
        SpaceAnalyzer.Compact(root, SpaceAnalyzer.MaxChannelEntries);

        Assert.True(root.Folders.Count + root.Folders.Sum(f => f.BigFiles.Count) <= SpaceAnalyzer.MaxChannelEntries);
        Assert.Contains(root.Folders, f => f.Inaccessible);
        Assert.Equal(bytes, root.OtherBytes + root.Folders.Sum(f => f.Bytes));
        var report = new SpaceReport(root, [], root.Files, 200_001, 1, TimeSpan.FromMinutes(1));
        var message = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new Maus.Core.Engine.Broker.EngineResponse("result", Maus.Core.Engine.Broker.EngineProtocol.ToElement(report)), Maus.Core.Engine.Broker.EngineProtocol.Json);
        Assert.True(message.Length < Maus.Core.Engine.Broker.EngineProtocol.MaxMessageBytes, $"{message.Length} octets");
    }

    [Fact]
    public void Disk_speed_test_positions_go_past_two_gigabytes() =>
        Assert.Equal(1L << 31, DiskSpeedTest.BlockOffset(2048));

    [Fact]
    public async Task Disk_speed_test_measures_and_cleans_up()
    {
        var result = await DiskSpeedTest.RunAsync(_root, 8L << 20, TimeSpan.FromMilliseconds(200), null, CancellationToken.None);

        Assert.False(result.Aborted);
        Assert.True(result.WriteMegabytesPerSecond > 0);
        Assert.True(result.ReadMegabytesPerSecond > 0);
        Assert.True(result.RandomReadsPerSecond > 0);
        Assert.Empty(Directory.GetFiles(_root, "MAUS-test-*"));
    }

    [Fact]
    public async Task Disk_test_stopped_before_the_start_is_interrupted_not_an_exception()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        var result = await DiskSpeedTest.RunAsync(_root, 8L << 20, TimeSpan.FromMilliseconds(200), null, stop.Token);

        Assert.True(result.Aborted);
    }
}
