using Maus.Core.Modules.M11Health;
using Maus.Core.Platform;

namespace Maus.Core.Tests.Modules.M11Health;

/// <summary>Disques internes que Windows voit et que l'Explorateur ne montre pas (<see cref="DiskSetup"/>). Aucun vrai disque n'est lu.</summary>
public sealed class DiskSetupTests
{
    private const string BasicData = "{ebd0a0a2-b9e5-4433-87c0-68b6b72699c7}";
    private const string Reserved = "{e3c9e316-0b5c-4db8-817d-f92df00215ae}";
    private const string Efi = "{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}";
    private const string Recovery = "{de94bba4-06d1-4d40-a16a-bfd50179d6ac}";
    private const string Linux = "{0fc63daf-8483-4772-8e79-3d69d8477de4}";
    private const string Dynamic = "{af9b60a0-1431-4f62-bc68-3311714a69ad}";
    private const string VolumeName = @"\\?\Volume{00000000-0000-0000-0000-000000000001}\";

    [Theory]
    [InlineData(17)]
    [InlineData(11)]
    [InlineData(15)]
    public void A_disk_that_was_never_initialized_is_explained(int bus)
    {
        var finding = Detect([System(), Disk(style: 0, partitions: 0, bus: bus)]);

        Assert.Equal("M11.disk-setup", finding!.Id);
        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Equal("Disque Essai (1863,0 Go, disque 1 dans Gestion des disques) : non initialisé, ou contenu que Windows ne reconnaît pas", finding.Current);
        Assert.Contains("il faut y créer un volume", finding.Advice, StringComparison.Ordinal);

        // La fenêtre d'initialisation peut s'ouvrir d'elle-même : le geste sûr est dit avant la marche à suivre d'un disque neuf.
        var cancel = finding.Advice!.IndexOf("cliquez sur Annuler", StringComparison.Ordinal);
        Assert.InRange(cancel, finding.Advice.IndexOf("Gestion des disques", StringComparison.Ordinal), finding.Advice.IndexOf("disque neuf", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1, " : hors connexion", false, false)]
    [InlineData(0, " : hors connexion", false, false)]
    [InlineData(4, " : hors connexion, même identifiant qu'un autre disque", true, false)]
    [InlineData(6, " : hors connexion après des échecs d'écriture", false, true)]
    public void An_offline_disk_is_said_offline_and_never_new(int reason, string expected, bool copy, bool damaged)
    {
        // Hors connexion, Windows ne lit pas les partitions : le disque ne doit pas passer pour un disque à préparer.
        var finding = Detect([System(), Disk(style: 0, partitions: 0, offline: true, reason: reason)])!;

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.EndsWith(expected, finding.Current, StringComparison.Ordinal);
        Assert.Contains("sans l'initialiser", finding.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("disque neuf", finding.Advice, StringComparison.Ordinal);
        Assert.Equal(copy, finding.Advice!.Contains("clonage", StringComparison.Ordinal));
        Assert.Equal(damaged, finding.Advice.Contains("abîmé", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void A_disk_offline_by_design_is_not_mentioned(int reason) => Assert.Null(Detect([System(), Disk(offline: true, reason: reason)]));

    [Fact]
    public void An_initialized_disk_without_a_volume_is_explained()
    {
        Assert.EndsWith(" : aucun volume créé", Detect([Disk(partitions: 0)])!.Current, StringComparison.Ordinal);
        Assert.EndsWith(" : aucun volume créé", Detect([Disk(partitions: 1)], Partition(Reserved, hidden: true))!.Current, StringComparison.Ordinal);
    }

    [Fact]
    public void A_disk_without_a_drive_letter_is_explained()
    {
        var gpt = Detect([Disk(partitions: 2)], Partition(Reserved, hidden: true), Partition(BasicData, paths: VolumeName))!;

        Assert.Equal(FindingStatus.Info, gpt.Status);
        Assert.EndsWith(" : aucune lettre de lecteur", gpt.Current, StringComparison.Ordinal);
        Assert.Contains("sans rien formater", gpt.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("disque neuf", gpt.Advice, StringComparison.Ordinal);
        Assert.DoesNotContain("Annuler", gpt.Advice, StringComparison.Ordinal);
        Assert.EndsWith(" : aucune lettre de lecteur", Detect([Disk(style: 1, partitions: 1)], Partition(null, mbr: 7))!.Current, StringComparison.Ordinal);
        Assert.EndsWith(" : aucune lettre de lecteur", Detect([Disk(style: 1, partitions: 2)], Partition(null, mbr: 7, system: true), Partition(null, mbr: 7))!.Current, StringComparison.Ordinal);
    }

    /// <summary>Une partition étendue ne fait que contenir des volumes : elle ne cache pas un volume sans lettre, et seule elle ne dit rien.</summary>
    [Theory]
    [InlineData(5)]
    [InlineData(15)]
    public void An_extended_partition_does_not_hide_a_volume_without_a_letter(int extended)
    {
        Assert.EndsWith(" : aucune lettre de lecteur", Detect([Disk(style: 1, partitions: 2)], Partition(null, mbr: extended), Partition(null, mbr: 7))!.Current, StringComparison.Ordinal);
        Assert.Null(Detect([Disk(style: 1, partitions: 2)], Partition(null, mbr: extended), Partition(null, mbr: 7, letter: 'D')));
        Assert.Null(Detect([Disk(style: 1, partitions: 2)], Partition(null, mbr: extended), Partition(null, mbr: 131)));
        Assert.Null(Detect([Disk(style: 1, partitions: 1)], Partition(null, mbr: extended)));
    }

    [Fact]
    public void A_disk_with_only_startup_or_recovery_partitions_is_explained_without_inviting_to_prepare_it()
    {
        Finding[] findings =
        [
            Detect([Disk(partitions: 1)], Partition(Efi, hidden: true))!,
            Detect([Disk(partitions: 3)], Partition(Efi, hidden: true), Partition(Reserved, hidden: true), Partition(Recovery, hidden: true))!,
            Detect([Disk(style: 1, partitions: 1)], Partition(null, mbr: 7, system: true))!,
        ];

        Assert.All(findings, finding =>
        {
            Assert.Equal(FindingStatus.Info, finding.Status);
            Assert.EndsWith(" : seulement des partitions de démarrage ou de récupération", finding.Current, StringComparison.Ordinal);
            Assert.Contains("ne les effacez pas", finding.Advice, StringComparison.Ordinal);
            Assert.DoesNotContain("disque neuf", finding.Advice, StringComparison.Ordinal);
            Assert.DoesNotContain("recevoir une lettre", finding.Advice, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Disks_with_a_letter_a_folder_or_another_layout_are_not_mentioned()
    {
        Assert.Null(Detect([Disk(partitions: 2)], Partition(BasicData), Partition(BasicData, letter: 'D')));
        Assert.Null(Detect([Disk(partitions: 1)], Partition(BasicData, paths: @"D:\Photos\")));
        Assert.Null(Detect([Disk(partitions: 2)], Partition(BasicData), Partition(Linux)));
        Assert.Null(Detect([Disk(partitions: 1)], Partition(Dynamic)));
        Assert.Null(Detect([Disk(partitions: 1)], Partition(BasicData, hidden: true)));
        Assert.Null(Detect([Disk(partitions: 2)], Partition(Efi, hidden: true), Partition(BasicData, hidden: true)));
        Assert.Null(Detect([Disk(partitions: 2)], Partition(Efi, hidden: true), Partition(BasicData, letter: 'D')));
        Assert.Null(Detect([Disk(style: 1, partitions: 1)], Partition(null, mbr: 131)));
    }

    /// <summary>USB, carte SD, Espaces de stockage, bus inconnu, lecteur sans carte, disque virtuel déjà préparé : rien à en dire.</summary>
    [Fact]
    public void Only_internal_disks_are_looked_at()
    {
        int[] buses = [0, 1, 7, 9, 12, 13, 14, 16];
        Assert.All(buses, bus => Assert.Null(Detect([System(), Disk(style: 0, partitions: 0, bus: bus)])));
        Assert.Null(Detect([System(), Disk(style: 0, partitions: 0, size: 0)]));
        Assert.Null(Detect([System(), Disk(partitions: 1, bus: 15)], Partition(BasicData)));
        Assert.Null(Detect([System(), Disk(offline: true, reason: 1, bus: 15)]));
    }

    [Fact]
    public void The_warning_about_erasing_comes_before_the_way_in_windows_and_nothing_is_called_empty()
    {
        Dictionary<string, object?>[] disks =
        [
            System(), Disk(style: 0, partitions: 0), Disk(partitions: 0, number: 2), Disk(partitions: 1, number: 3),
            Disk(offline: true, reason: 1, number: 4), Disk(offline: true, reason: 4, number: 5), Disk(offline: true, reason: 6, number: 6),
            Disk(partitions: 1, number: 7),
        ];
        var finding = Detect(disks, Partition(BasicData, number: 3), Partition(Efi, hidden: true, number: 7))!;

        Assert.Equal(7, finding.Current!.Split(" · ").Length);
        Assert.StartsWith("Attention : initialiser ou formater un disque efface tout", finding.Advice, StringComparison.Ordinal);
        Assert.True(finding.Advice!.IndexOf("efface tout", StringComparison.Ordinal) < finding.Advice.IndexOf("Gestion des disques", StringComparison.Ordinal));
        Assert.DoesNotContain("vide", finding.Title + finding.Current + finding.Explanation + finding.Advice, StringComparison.OrdinalIgnoreCase);
        Assert.False(finding.Fixable);

        foreach (var disk in disks.Skip(1))
        {
            Assert.StartsWith("Attention : initialiser", Detect([disk], Partition(BasicData, number: 3), Partition(Efi, hidden: true, number: 7))!.Advice, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void What_cannot_be_read_is_unknown()
    {
        MausAccessDeniedException refused = new("refusé");
        Assert.Equal(FindingStatus.Unknown, DiskSetup.Detect(new FakeCim().Throw(DiskSetup.DiskQuery, refused, CimScopes.Storage))!.Status);
        Assert.Equal(FindingStatus.Unknown, DiskSetup.Detect(new FakeCim().Throw(DiskSetup.DiskQuery, new DataSourceUnavailableException("absent"), CimScopes.Storage))!.Status);
        Assert.Equal(FindingStatus.Unknown, Detect([])!.Status);

        // Partitions absentes, ou moins nombreuses que le compte de Windows.
        Assert.Equal(FindingStatus.Unknown, Detect([Disk(partitions: 2)], Partition(BasicData))!.Status);
        Assert.Equal(FindingStatus.Unknown, DiskSetup.Detect(Cim(Disk(partitions: 1)).Throw(DiskSetup.PartitionQuery, refused, CimScopes.Storage))!.Status);

        foreach (var missing in new[] { "Number", "IsOffline", "PartitionStyle", "NumberOfPartitions" })
        {
            var disk = Disk(style: 0, partitions: 0);
            disk[missing] = null;
            Assert.Equal(FindingStatus.Unknown, Detect([disk])!.Status);
        }
    }

    /// <summary>Un disque non initialisé se dit même quand les partitions d'un autre n'ont pas pu être lues, et cette lecture manquante se dit aussi.</summary>
    [Fact]
    public void Unread_partitions_do_not_hide_another_disk()
    {
        var cim = Cim(Disk(partitions: 1), Disk(style: 0, partitions: 0, number: 2)).Throw(DiskSetup.PartitionQuery, new MausAccessDeniedException("refusé"), CimScopes.Storage);

        var finding = DiskSetup.Detect(cim)!;

        Assert.Equal(FindingStatus.Info, finding.Status);
        Assert.Contains("disque 2 dans Gestion des disques", finding.Current, StringComparison.Ordinal);
        Assert.DoesNotContain("disque 1", finding.Current, StringComparison.Ordinal);
        const string Missing = "Windows n'a pas donné l'état ou les partitions d'un disque interne.";
        Assert.EndsWith(" " + Missing, finding.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(Missing, Detect([Disk(style: 0, partitions: 0)])!.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Un seul disque, celui de Windows : aucune lecture des partitions en plus.</summary>
    [Fact]
    public void The_windows_disk_alone_adds_nothing()
    {
        var cim = Cim(System());

        Assert.Null(DiskSetup.Detect(cim));
        Assert.DoesNotContain(DiskSetup.PartitionQuery, cim.Received);
    }

    private static Finding? Detect(Dictionary<string, object?>[] disks, params Dictionary<string, object?>[] partitions) =>
        DiskSetup.Detect(Cim(disks).Answer(DiskSetup.PartitionQuery, CimScopes.Storage, partitions));

    private static FakeCim Cim(params Dictionary<string, object?>[] disks) => new FakeCim().Answer(DiskSetup.DiskQuery, CimScopes.Storage, disks);

    private static Dictionary<string, object?> System() => Disk(partitions: 4, number: 0, boot: true);

    private static Dictionary<string, object?> Disk(int style = 2, int partitions = 1, bool offline = false, int reason = 0, int bus = 11, long size = 2_000_398_934_016, int number = 1, bool boot = false) => new()
    {
        ["Number"] = (uint)number,
        ["FriendlyName"] = "Disque Essai",
        ["PartitionStyle"] = (ushort)style,
        ["IsOffline"] = offline,
        ["OfflineReason"] = (ushort)reason,
        ["NumberOfPartitions"] = (uint)partitions,
        ["Size"] = (ulong)size,
        ["BusType"] = (ushort)bus,
        ["IsBoot"] = boot,
    };

    private static Dictionary<string, object?> Partition(string? gpt, char letter = '\0', bool hidden = false, int? mbr = null, string? paths = null, int number = 1, bool system = false) => new()
    {
        ["DiskNumber"] = (uint)number,
        ["DriveLetter"] = letter,
        ["GptType"] = gpt,
        ["MbrType"] = mbr is { } type ? (ushort)type : null,
        ["IsHidden"] = hidden,
        ["IsSystem"] = system,
        ["AccessPaths"] = paths is null ? null : new[] { paths },
    };
}
