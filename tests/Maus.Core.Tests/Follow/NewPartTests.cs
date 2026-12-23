using Maus.Core.Follow;
using Maus.Core.Hardware;
using Maus.Core.Modules.M14Display;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Follow;

public sealed class NewPartTests : IDisposable
{
    private static readonly DateTimeOffset Day1 = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Day2 = Day1.AddDays(1);
    private static readonly DateTimeOffset Day3 = Day1.AddDays(2);

    private readonly string _folder = Directory.CreateTempSubdirectory("maus-part-").FullName;

    private string FilePath => Path.Combine(_folder, "hardware-card.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static HardwarePart Screen(string name) => new(PartKind.Screen, name, name);

    private static HardwarePart Disk(string name) => new(PartKind.Disk, name, name, 1L << 40);

    [Fact]
    public void The_first_reading_creates_the_card_and_announces_nothing()
    {
        var card = PartsCard.Apply(null, [Screen("A"), Disk("D")], Day1)!;

        Assert.Empty(card.Changes);
        Assert.Equal(2, card.Parts.Count);
        Assert.Equal(Day1, card.CreatedAt);
        Assert.Contains(PartKind.Memory, card.UnreadKinds);
        Assert.Empty(NewPartView.Build(card, [], null));
    }

    [Fact]
    public void Nothing_read_and_no_card_stays_no_card() => Assert.Null(PartsCard.Apply(null, [], Day1));

    [Fact]
    public void A_new_part_is_announced_with_its_date()
    {
        var card = PartsCard.Apply(PartsCard.Apply(null, [Screen("A")], Day1), [Screen("A"), Screen("B")], Day2)!;

        var change = Assert.Single(card.Changes);
        Assert.Equal((PartChangeKind.Added, "B", Day2), (change.Change, change.Name, change.At));
    }

    [Fact]
    public void An_empty_reading_is_not_a_removal()
    {
        var first = PartsCard.Apply(null, [Screen("A"), Disk("D")], Day1);

        var card = PartsCard.Apply(PartsCard.Apply(first, [], Day2), [Disk("D")], Day3)!;

        Assert.Empty(card.Changes);
        Assert.Contains(card.Parts, p => p.Name == "A" && p.MissingSince is null);
        Assert.Equal([PartKind.Screen, PartKind.Memory, PartKind.Graphics], card.UnreadKinds);
    }

    [Fact]
    public void The_first_reading_of_a_kind_announces_nothing_even_on_an_old_card()
    {
        var card = PartsCard.Apply(PartsCard.Apply(null, [Screen("A")], Day1), [Screen("A"), Disk("D")], Day2)!;

        Assert.Empty(card.Changes);
    }

    [Fact]
    public void A_part_missing_once_is_not_announced_and_twice_is_dated_from_the_first_time()
    {
        var first = PartsCard.Apply(null, [Screen("A"), Screen("B")], Day1);

        var once = PartsCard.Apply(first, [Screen("A")], Day2)!;
        Assert.Empty(once.Changes);

        var twice = PartsCard.Apply(once, [Screen("A")], Day3)!;
        var change = Assert.Single(twice.Changes);
        Assert.Equal((PartChangeKind.NoLongerSeen, Day2), (change.Change, change.At));

        var view = Assert.Single(NewPartView.Build(twice, [], null));
        Assert.False(view.NeedsAudit);
        Assert.Contains("n'est pas un problème", view.When, StringComparison.Ordinal);

        // Un écran encore manquant n'est pas annoncé une seconde fois.
        Assert.Single(PartsCard.Apply(twice, [Screen("A")], Day3.AddDays(1))!.Changes);
    }

    [Fact]
    public void Two_readings_a_few_seconds_apart_do_not_confirm_a_missing_part()
    {
        // Écran éteint : audit puis fiche du PC, ou deux clics sur « Relire mon matériel ». Il doit avoir le temps de revenir.
        var first = PartsCard.Apply(null, [Screen("A"), Screen("B")], Day1);
        var once = PartsCard.Apply(first, [Screen("A")], Day2);
        var soon = PartsCard.Apply(once, [Screen("A")], Day2.AddSeconds(5))!;

        Assert.Empty(soon.Changes);
        Assert.Equal(1, soon.Parts.Single(p => p.Key == "B").MissedReadings);

        // Un jour après la première lecture où il manquait : confirmé, daté de cette première lecture.
        var later = PartsCard.Apply(soon, [Screen("A")], Day3)!;
        var change = Assert.Single(later.Changes);
        Assert.Equal((PartChangeKind.NoLongerSeen, Day2), (change.Change, change.At));
    }

    [Fact]
    public void A_new_part_is_dated_between_the_previous_reading_and_the_one_that_saw_it()
    {
        // MAUS pas ouvert pendant des mois : « peu avant » serait faux, seul l'intervalle entre les deux lectures est su.
        var monthsLater = Day1.AddMonths(6);
        var card = PartsCard.Apply(PartsCard.Apply(null, [Screen("A")], Day1), [Screen("A"), Screen("B")], monthsLater)!;

        var change = Assert.Single(card.Changes);
        Assert.Equal(Day1, change.ReadBefore);
        var when = Assert.Single(NewPartView.Build(card, [], null)).When;
        Assert.Contains(Day1.ToLocalTime().ToString("d", Maus.Core.Localization.Texts.Culture), when, StringComparison.Ordinal);
        Assert.Contains(monthsLater.ToLocalTime().ToString("d", Maus.Core.Localization.Texts.Culture), when, StringComparison.Ordinal);
        Assert.DoesNotContain("peu avant", when, StringComparison.Ordinal);

        // Fiche d'une version plus ancienne, sans lecture précédente : MAUS ne prétend rien savoir.
        var old = card with { Changes = [change with { ReadBefore = null }] };
        Assert.Contains("ne sait pas quand", Assert.Single(NewPartView.Build(old, [], null)).When, StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_part_after_a_reading_that_could_not_read_its_kind_has_no_known_start()
    {
        var card = PartsCard.Apply(null, [Screen("A"), Disk("D")], Day1);
        card = PartsCard.Apply(card, [Screen("A")], Day2);
        card = PartsCard.Apply(card, [Screen("A"), Disk("D"), Disk("E")], Day3)!;

        Assert.Null(Assert.Single(card.Changes).ReadBefore);
    }

    [Fact]
    public void A_part_that_comes_back_is_neither_new_nor_missing()
    {
        var card = PartsCard.Apply(null, [Screen("A"), Screen("B")], Day1);
        card = PartsCard.Apply(card, [Screen("A")], Day2);
        card = PartsCard.Apply(card, [Screen("A")], Day3);
        Assert.Single(card!.Changes);

        card = PartsCard.Apply(card, [Screen("A"), Screen("B")], Day3.AddDays(1))!;

        Assert.Empty(card.Changes);
        Assert.All(card.Parts, p => Assert.Null(p.MissingSince));
    }

    [Fact]
    public void A_twin_screen_switched_off_is_announced_at_the_second_reading_and_going_back_cancels_it()
    {
        // Le second écran est peut-être seulement éteint : rien d'annoncé, et la fiche garde ses deux écrans.
        var card = PartsCard.Apply(null, [Screen("A"), Screen("A")], Day1);
        card = PartsCard.Apply(card, [Screen("A")], Day2)!;
        card = PartsCard.Apply(card, [Screen("A")], Day2.AddMinutes(5))!;
        Assert.Empty(card.Changes);
        var kept = Assert.Single(card.Parts);
        Assert.Equal(2, kept.Count);
        Assert.Equal(Day2, kept.LowerSince);
        Assert.Null(kept.MissingSince);

        // Rallumé : tout est oublié.
        var back = PartsCard.Apply(card, [Screen("A"), Screen("A")], Day3)!;
        Assert.Empty(back.Changes);
        Assert.Null(Assert.Single(back.Parts).LowerSince);

        // Encore éteint un jour après : annoncé, à la date de la première lecture où il manquait.
        card = PartsCard.Apply(card, [Screen("A")], Day3)!;
        var change = Assert.Single(card.Changes);
        Assert.Equal((PartChangeKind.CountChanged, 2, 1, Day2), (change.Change, change.CountBefore!.Value, change.CountNow!.Value, change.At));
        Assert.Null(change.ReadBefore);
        Assert.Equal(1, Assert.Single(card.Parts).Count);
        Assert.Null(card.Parts[0].LowerSince);

        Assert.Empty(PartsCard.Apply(card, [Screen("A"), Screen("A")], Day3.AddDays(1))!.Changes);
    }

    [Fact]
    public void One_more_screen_and_one_fewer_memory_stick_are_announced_at_once()
    {
        var more = Assert.Single(PartsCard.Apply(PartsCard.Apply(null, [Screen("A")], Day1), [Screen("A"), Screen("A")], Day2)!.Changes);
        Assert.Equal((1, 2), (more.CountBefore!.Value, more.CountNow!.Value));

        // Une barrette ne s'éteint pas toute seule : en moins, elle est peut-être en panne.
        var stick = new HardwarePart(PartKind.Memory, "M", "M", 8L << 30);
        var fewer = Assert.Single(PartsCard.Apply(PartsCard.Apply(null, [stick, stick], Day1), [stick], Day2)!.Changes);
        Assert.Equal((2, 1, Day2), (fewer.CountBefore!.Value, fewer.CountNow!.Value, fewer.At));
    }

    [Fact]
    public void The_waiting_date_of_a_twin_screen_is_kept_and_an_older_file_still_reads()
    {
        var store = new PartsCardStore(FilePath);
        store.Update([Screen("A"), Screen("A")], Day1);
        store.Update([Screen("A")], Day2);
        Assert.Equal(Day2, Assert.Single(store.Load()!.Parts).LowerSince);

        var older = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(FilePath), ",\\s*\"LowerSince\":\\s*\"[^\"]*\"", string.Empty);
        Assert.DoesNotContain("LowerSince", older, StringComparison.Ordinal);
        File.WriteAllText(FilePath, older);
        Assert.Equal(2, Assert.Single(store.Load()!.Parts).Count);
    }

    [Fact]
    public void The_card_stays_bounded()
    {
        var card = PartsCard.Apply(null, [Screen("A")], Day1);
        for (var i = 0; i < 100; i++)
        {
            var at = Day1.AddDays(3 * (i + 1));
            card = PartsCard.Apply(card, [Screen("A"), Screen($"E{i}")], at);
            card = PartsCard.Apply(card, [Screen("A")], at.AddMinutes(1));
            card = PartsCard.Apply(card, [Screen("A")], at.AddDays(1).AddMinutes(1));
        }

        Assert.True(card!.Parts.Count <= PartsCard.MaxParts);
        Assert.True(card.Changes.Count <= PartsCard.MaxChanges);
        Assert.Contains(card.Parts, p => p.Name == "A");

        var longName = new string('x', 500);
        Assert.Equal(120, PartsCard.Apply(null, [Screen(longName)], Day1)!.Parts[0].Name.Length);
    }

    [Fact]
    public void A_graphics_driver_maus_could_not_judge_is_not_said_to_be_fine()
    {
        var driver = new PartCheck("M09.driver.0", "M09", "Pilote : GT 710", FindingStatus.Info, "456.71, du 30/09/2020");

        Assert.Equal("Pilote : GT 710 : 456.71, du 30/09/2020. Pour information : le détail est dans les constats de l'audit.", NewPartView.Line(driver));
        Assert.Equal("Pilote : GT 710 : pour information, le détail est dans les constats de l'audit.", NewPartView.Line(driver with { Current = null }));
        Assert.EndsWith("456.71, du 30/09/2020. Rien à signaler.", NewPartView.Line(driver with { Status = FindingStatus.Ok }), StringComparison.Ordinal);
    }

    [Fact]
    public void Advice_only_comes_from_existing_findings_read_after_the_change()
    {
        var checks = new List<PartCheck>
        {
            new("M14.refresh.display-1", "M14", "Fréquence d'actualisation : ZX27", FindingStatus.Improvable, "60 Hz", "165 Hz (maximum en 2560×1440)"),
            new("M14.refresh.display-2", "M14", "Fréquence d'actualisation : QW32", FindingStatus.Ok, "144 Hz"),
            new("M14.hdr.display-1", "M14", "HDR : ZX27", FindingStatus.Warning),
            new("M10.xmp", "M10", "Vitesse de la mémoire (XMP / EXPO)", FindingStatus.Improvable, "4800 MT/s"),
            new("M09.driver.0", "M09", "Version du pilote : RTX", FindingStatus.Ok, "560"),
            new("M09.basic-display-driver", "M09", "Pilote de base", FindingStatus.Ok),
            new("M11.disk-1-health", "M11", "Santé du disque SN850", FindingStatus.Unknown),
            new("M11.disk-2-health", "M11", "Santé du disque QVO", FindingStatus.Ok),
        };

        var screen = Assert.Single(NewPartView.Select(PartKind.Screen, "ZX27", checks));
        Assert.Equal("M14.refresh.display-1", screen.Id);
        Assert.Equal("M10.xmp", Assert.Single(NewPartView.Select(PartKind.Memory, "X", checks)).Id);
        Assert.Equal("M09.driver.0", Assert.Single(NewPartView.Select(PartKind.Graphics, "RTX", checks)).Id);
        Assert.Equal("M11.disk-1-health", Assert.Single(NewPartView.Select(PartKind.Disk, "SN850", checks)).Id);

        var card = PartsCard.Apply(PartsCard.Apply(null, [Screen("QW32")], Day1), [Screen("QW32"), Screen("ZX27")], Day2);

        // Un audit plus ancien que le changement ne dit rien de la nouvelle pièce.
        var before = Assert.Single(NewPartView.Build(card, checks, Day1));
        Assert.True(before.NeedsAudit);
        Assert.Empty(before.Checks);

        var after = Assert.Single(NewPartView.Build(card, checks, Day2));
        Assert.False(after.NeedsAudit);
        Assert.Contains("60 Hz", Assert.Single(after.Checks), StringComparison.Ordinal);
        Assert.Contains("165 Hz", after.Checks[0], StringComparison.Ordinal);
    }

    [Fact]
    public void A_screen_the_audit_did_not_name_never_shows_the_result_of_another_one()
    {
        var checks = new List<PartCheck> { new("M14.refresh.display-1", "M14", "Fréquence d'actualisation : ZX27", FindingStatus.Improvable, "60 Hz") };

        Assert.Empty(NewPartView.Select(PartKind.Screen, "QW32", checks));
    }

    [Fact]
    public void A_screen_whose_name_begins_another_one_only_shows_its_own_result()
    {
        var checks = new List<PartCheck>
        {
            new("M14.refresh.display-1", "M14", "Fréquence d'actualisation : ZX27+", FindingStatus.Improvable, "60 Hz"),
            new("M14.refresh.display-2", "M14", "Fréquence d'actualisation : zx27 ", FindingStatus.Ok, "144 Hz"),
        };

        Assert.Equal("M14.refresh.display-2", Assert.Single(NewPartView.Select(PartKind.Screen, "ZX27", checks)).Id);
        Assert.Equal("M14.refresh.display-1", Assert.Single(NewPartView.Select(PartKind.Screen, "ZX27+", checks)).Id);
        Assert.Empty(NewPartView.Select(PartKind.Screen, string.Empty, checks));
    }

    /// <summary>Même règle pour une carte graphique et un disque : chacun ne montre que ce qui porte son nom entier.</summary>
    [Fact]
    public void A_card_or_a_disk_whose_name_begins_another_one_only_shows_its_own_results()
    {
        var checks = new List<PartCheck>
        {
            new("M09.driver.0", "M09", "Version du pilote : NVIDIA GeForce RTX 4070 Ti", FindingStatus.Warning, "560"),
            new("M09.driver.1", "M09", "Pilote : NVIDIA GeForce RTX 4070", FindingStatus.Info, "560"),
            new("M11.disk-0-health", "M11", "Santé du disque SSD 990 PRO", FindingStatus.Ok),
            new("M11.disk-0-nvme", "M11", "Journal de santé NVMe : SSD 990 PRO", FindingStatus.Ok),
            new("M11.disk-0-reliability", "M11", "Erreurs et température du disque SSD 990 PRO", FindingStatus.Ok),
            new("M11.disk-1-health", "M11", "Santé du disque SSD 990", FindingStatus.Problem),
            new("M11.disk-1-reliability", "M11", "Usure, erreurs et température du disque SSD 990", FindingStatus.Problem),
            new("M11.trim", "M11", "TRIM pour les SSD", FindingStatus.Ok),
        };

        IEnumerable<string> Shown(PartKind kind, string name) => NewPartView.Select(kind, name, checks).Select(c => c.Id);
        Assert.Equal(["M09.driver.1"], Shown(PartKind.Graphics, "NVIDIA GeForce RTX 4070"));
        Assert.Equal(["M09.driver.0"], Shown(PartKind.Graphics, "NVIDIA GeForce RTX 4070 Ti"));
        Assert.Equal(["M11.disk-1-health", "M11.disk-1-reliability", "M11.trim"], Shown(PartKind.Disk, "SSD 990"));
        Assert.Equal(["M11.disk-0-health", "M11.disk-0-nvme", "M11.disk-0-reliability", "M11.trim"], Shown(PartKind.Disk, "SSD 990 PRO"));
    }

    /// <summary>Un disque neuf absent de l'Explorateur : la carte reprend le constat qui dit pourquoi, en information et non en « rien à signaler ».</summary>
    [Fact]
    public void A_new_disk_shows_why_the_explorer_may_not_list_it()
    {
        var setup = new PartCheck("M11.disk-setup", "M11", "Disques que l'Explorateur ne montre pas", FindingStatus.Info,
            "Disque neuf (1 000 Go, disque 1 dans Gestion des disques) : non initialisé, ou contenu que Windows ne reconnaît pas");
        var checks = new List<PartCheck> { setup, new("M10.xmp", "M10", "Profil XMP", FindingStatus.Ok) };

        Assert.Equal(["M11.disk-setup"], NewPartView.Select(PartKind.Disk, "Disque neuf", checks).Select(c => c.Id));
        Assert.DoesNotContain(NewPartView.Select(PartKind.Memory, "Barrette", checks), c => c.Id == "M11.disk-setup");
        Assert.Equal(
            "Disques que l'Explorateur ne montre pas : Disque neuf (1 000 Go, disque 1 dans Gestion des disques) : non initialisé, ou contenu que Windows ne reconnaît pas. Pour information : le détail est dans les constats de l'audit.",
            NewPartView.Line(setup));
        Assert.Equal("Disques que l'Explorateur ne montre pas : non lu à cet audit. Lecture refusée.", NewPartView.Line(setup with { Status = FindingStatus.Unknown, Current = null, Reason = "Lecture refusée." }));
    }

    /// <summary>Un disque lu en partie montre ce qui a été lu et ce qui manque : ce n'est ni « non lu », ni une panne annoncée.</summary>
    [Fact]
    public void A_check_read_in_part_shows_its_values_and_its_real_reason()
    {
        var finding = new Finding
        {
            Id = "M11.disk-0-reliability", Title = "Erreurs et température du disque X", Status = FindingStatus.Unknown, Current = "35 °C · erreurs de lecture : non lues",
            Explanation = "Explication générale.", Reason = "MAUS ne peut pas dire s'il va bien.",
        };

        string LineOf(Finding read) => NewPartView.Line(Assert.Single(PartCheck.From([new ModuleResult("M11", "M11", [read], TimeSpan.Zero)])));

        Assert.Equal("Erreurs et température du disque X : 35 °C · erreurs de lecture : non lues. MAUS ne peut pas dire s'il va bien.", LineOf(finding));
        Assert.Equal("Erreurs et température du disque X : non lu à cet audit. Lecture refusée.", LineOf(Finding.Unknown(finding.Id, finding.Title, "Lecture refusée.")));
    }

    /// <summary>Un audit gardé ne dit plus si rien n'a été lu ou seulement une partie : la phrase est vraie dans les deux cas.</summary>
    [Theory]
    [InlineData("35 °C · erreurs de lecture : non lues")]
    [InlineData(null)]
    public void From_a_kept_audit_an_undetermined_check_is_neither_called_unread_nor_blamed_on_rights(string? current)
    {
        var finding = new Finding { Id = "M11.disk-0-reliability", Title = "Erreurs et température du disque X", Status = FindingStatus.Unknown, Current = current, Explanation = "Explication générale." };
        var store = new AuditSnapshotStore(Path.Combine(Path.GetDirectoryName(FilePath)!, "audits.json"));
        store.Add(AuditSnapshot.From([new ModuleResult("M11", "M11", [finding], TimeSpan.Zero)], "26300", Day2));

        var line = NewPartView.Line(Assert.Single(PartCheck.From(Assert.Single(store.Load()))));

        Assert.Equal("Erreurs et température du disque X : lors de cet audit, MAUS n'a pas pu conclure. Refaites un audit pour voir le détail.", line);
    }

    /// <summary>Le constat des disques absents de l'Explorateur les nomme tous : un autre disque neuf ne montre la ligne que si elle le nomme.</summary>
    [Fact]
    public void A_new_disk_shows_the_explorer_line_only_when_it_names_that_disk()
    {
        var setup = new PartCheck("M11.disk-setup", "M11", "Disques que l'Explorateur ne montre pas", FindingStatus.Info,
            "Ancien système (500 Go, disque 2 dans Gestion des disques) : aucune lettre de lecteur");

        Assert.Empty(NewPartView.Select(PartKind.Disk, "Disque neuf", [setup]));
        Assert.Single(NewPartView.Select(PartKind.Disk, "ANCIEN SYSTÈME", [setup]));

        // Les deux disques nommés : la ligne vaut pour chacun.
        var both = setup with { Current = setup.Current + " · Disque neuf (1 000 Go, disque 1 dans Gestion des disques) : non initialisé, ou contenu que Windows ne reconnaît pas" };
        Assert.Single(NewPartView.Select(PartKind.Disk, "Disque neuf", [both]));

        // Valeur non gardée (audit gardé) ou disque non lu : la ligne reste, sans qu'on sache lequel elle nomme.
        Assert.Single(NewPartView.Select(PartKind.Disk, "Disque neuf", [setup with { Current = null }]));
        Assert.Single(NewPartView.Select(PartKind.Disk, "Disque neuf", [setup with { Status = FindingStatus.Unknown }]));
    }

    /// <summary>Deux disques du même nom : leur numéro suit le nom dans le titre, et la pièce montre les deux.</summary>
    [Fact]
    public void Disks_told_apart_by_their_number_are_still_recognised_by_their_name()
    {
        var checks = new List<PartCheck>
        {
            new("M11.disk-0-health", "M11", "Santé du disque SSD 990 (disque 0, lecteur C:)", FindingStatus.Ok),
            new("M11.disk-1-health", "M11", "Santé du disque SSD 990 (disque 1 dans Gestion des disques)", FindingStatus.Problem),
            new("M11.disk-2-health", "M11", "Santé du disque SSD 990 PRO", FindingStatus.Ok),
        };

        Assert.Equal(["M11.disk-0-health", "M11.disk-1-health"], NewPartView.Select(PartKind.Disk, "SSD 990", checks).Select(c => c.Id));
        Assert.Equal(["M11.disk-2-health"], NewPartView.Select(PartKind.Disk, "SSD 990 PRO", checks).Select(c => c.Id));
        Assert.Empty(NewPartView.Select(PartKind.Disk, string.Empty, checks));
    }

    [Fact]
    public void A_part_added_then_gone_keeps_its_date_without_advice_or_button()
    {
        var checks = new List<PartCheck> { new("M14.refresh.display-1", "M14", "Fréquence d'actualisation : ZX27", FindingStatus.Improvable, "60 Hz") };
        var card = PartsCard.Apply(PartsCard.Apply(null, [Screen("QW32")], Day1), [Screen("QW32"), Screen("ZX27")], Day2);
        card = PartsCard.Apply(card, [Screen("QW32")], Day2.AddDays(5));

        // Une seule lecture sans lui ne prouve rien : il est peut-être éteint.
        Assert.NotEmpty(NewPartView.Build(card, checks, Day2.AddDays(5)).Single(c => c.Title.StartsWith("Nouvel écran", StringComparison.Ordinal)).Guide);

        card = PartsCard.Apply(card, [Screen("QW32")], Day2.AddDays(10));
        var changes = NewPartView.Build(card, checks, Day2.AddDays(10));

        Assert.Contains(changes, c => c.Title == "Écran qui n'est plus détecté : ZX27" && c.When.StartsWith("N'est plus détecté depuis", StringComparison.Ordinal));
        var added = changes.Single(c => c.Title == "Nouvel écran : ZX27");
        Assert.StartsWith("Relevé le", added.When, StringComparison.Ordinal);
        Assert.Empty(added.Guide);
        Assert.Empty(added.Checks);
        Assert.False(added.NeedsAudit);
        Assert.Null(added.ModuleId);
    }

    [Fact]
    public void A_memory_module_no_longer_seen_is_not_said_to_be_switched_off()
    {
        HardwarePart Stick(string key) => new(PartKind.Memory, key, key, 8L << 30);
        var card = PartsCard.Apply(null, [Stick("A"), Stick("B")], Day1);
        card = PartsCard.Apply(PartsCard.Apply(card, [Stick("A")], Day2), [Stick("A")], Day2.AddDays(5));

        var gone = Assert.Single(NewPartView.Build(card, [], null));

        Assert.Equal("Mémoire qui n'est plus détectée : B (8 Go)", gone.Title);
        Assert.StartsWith("MAUS ne détecte plus cette pièce depuis", gone.When, StringComparison.Ordinal);
        Assert.DoesNotContain("éteint", gone.When, StringComparison.Ordinal);
    }

    [Fact]
    public void The_memory_guide_says_the_profile_is_set_in_the_bios_and_not_by_maus()
    {
        var memory = new HardwarePart(PartKind.Memory, "K", "Corsair K", 16L << 30);
        var card = PartsCard.Apply(PartsCard.Apply(null, [new HardwarePart(PartKind.Memory, "J", "J", 16L << 30)], Day1), [memory], Day2);

        var added = NewPartView.Build(card, [], null).Single(c => c.Title.Contains("Corsair", StringComparison.Ordinal));

        Assert.Contains("(16 Go)", added.Title, StringComparison.Ordinal);
        Assert.Contains("BIOS", added.Guide, StringComparison.Ordinal);
        Assert.Contains("MAUS ne le fait pas", added.Guide, StringComparison.Ordinal);
    }

    [Fact]
    public void A_stick_without_a_reference_is_still_named_and_its_key_ignores_the_language()
    {
        var unnamed = new MemoryModuleInfo("A1", 8L << 30, null, null, null, null, null, null, null, null);
        var part = Assert.Single(PartsReader.Build([unnamed], [], [], []));

        Assert.Equal(string.Empty, part.Name);
        Assert.DoesNotContain("barrette", part.Key, StringComparison.OrdinalIgnoreCase);

        var card = PartsCard.Apply(PartsCard.Apply(null, [new HardwarePart(PartKind.Memory, "J", "J", 8L << 30)], Day1), [part], Day2);
        Assert.Contains(NewPartView.Build(card, [], null), c => c.Title.Contains("barrette de 8 Go", StringComparison.Ordinal));
    }

    [Fact]
    public void Removable_disks_and_unnamed_disks_are_not_parts()
    {
        var parts = PartsReader.Build([], [], [
            new DiskIdentity("Samsung 990", "NVMe", "SSD", 1L << 40, null, null, null, null),
            new DiskIdentity("Clé USB", "USB", null, 1L << 33, null, null, null, null, ComesAndGoes: true),
            new DiskIdentity("?", null, null, null, null, null, null, null),
        ], []);

        Assert.Equal("Samsung 990", Assert.Single(parts).Name);
    }

    [Fact]
    public void A_card_on_the_basic_driver_is_not_read_as_a_new_card()
    {
        static GpuInfo Gpu(string name, string? inf = null) => new(name, HardwareVendor.Nvidia, null, null, @"PCI\VEN_10DE&DEV_2204&SUBSYS_1&REV_A1\4&ABC", false, inf);

        Assert.Empty(PartsReader.Build([], [Gpu("Microsoft Basic Display Adapter")], [], []));
        Assert.Empty(PartsReader.Build([], [Gpu("Anything", "display.inf")], [], []));

        // Le pilote renomme la carte : c'est la même.
        var card = PartsCard.Apply(null, PartsReader.Build([], [Gpu("RTX 3090")], [], []), Day1);
        var renamed = PartsCard.Apply(card, PartsReader.Build([], [Gpu("NVIDIA GeForce RTX 3090")], [], []), Day2)!;
        Assert.Empty(renamed.Changes);
        Assert.Equal("NVIDIA GeForce RTX 3090", Assert.Single(renamed.Parts).Name);
        Assert.Equal("VEN_10DE&DEV_2204", renamed.Parts[0].Key);
    }

    [Fact]
    public void A_failed_or_denied_reading_gives_no_part_and_nothing_asks_for_a_serial_number()
    {
        var cim = new FakeCim().Throw(HardwareInventoryReader.MemoryQuery, new MausAccessDeniedException("non"));

        Assert.Empty(PartsReader.Read(cim, new Displays(null)));
        Assert.DoesNotContain("Serial", HardwareInventoryReader.MemoryQuery, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Serial", HardwareInventoryReader.DiskQuery, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Screens_keep_their_model_name_and_virtual_ones_are_ignored()
    {
        var parts = PartsReader.Read(new FakeCim(), new Displays([
            new DisplayPath { MonitorName = " DELL U2720Q ", Output = OutputTechnology.Hdmi },
            new DisplayPath { MonitorName = "Virtuel", Output = OutputTechnology.IndirectVirtual },
            new DisplayPath { MonitorName = string.Empty, Output = OutputTechnology.Hdmi },
        ]));

        Assert.Equal("DELL U2720Q", Assert.Single(parts).Name);
    }

    [Fact]
    public void The_store_round_trips_and_keeps_a_single_card()
    {
        var store = new PartsCardStore(FilePath);
        Assert.Null(store.Load());

        store.Update([Screen("A")], Day1);
        var card = store.Update([Screen("A"), Screen("B")], Day2)!;

        Assert.Single(card.Changes);
        var read = new PartsCardStore(FilePath).Load()!;
        Assert.Equal(card.UpdatedAt, read.UpdatedAt);
        Assert.Equal("B", Assert.Single(read.Changes).Name);
        Assert.Equal(PartChangeKind.Added, read.Changes[0].Change);
        Assert.Contains("\"Added\"", File.ReadAllText(FilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void A_clock_set_back_does_not_lose_the_latest_reading()
    {
        var store = new PartsCardStore(FilePath);
        store.Update([Screen("A")], Day2);
        store.Update([Screen("A"), Screen("B")], Day1);

        Assert.Equal(2, store.Load()!.Parts.Count);
    }

    [Theory]
    [InlineData("pas du json")]
    [InlineData("[{}]")]
    [InlineData("[{\"CreatedAt\":\"2026-10-01T12:00:00+00:00\",\"UpdatedAt\":\"2026-10-01T12:00:00+00:00\",\"Parts\":[{\"Kind\":\"Screen\",\"Count\":0}],\"Changes\":[],\"UnreadKinds\":[]}]")]
    public void A_damaged_file_shows_nothing_and_the_card_starts_again_without_announcing(string content)
    {
        File.WriteAllText(FilePath, content);
        var store = new PartsCardStore(FilePath, _ => { });

        Assert.Null(store.Load());

        var card = store.Update([Screen("A")], Day1)!;
        Assert.Empty(card.Changes);
        Assert.Single(Directory.GetFiles(_folder), f => f != FilePath);
    }

    [Fact]
    public void A_card_held_for_a_moment_is_never_replaced_by_a_fresh_one()
    {
        new PartsCardStore(FilePath).Update([Screen("A")], Day1);
        new PartsCardStore(FilePath).Update([Screen("A"), Screen("B")], Day2);

        // Le fichier est tenu (un antivirus, par exemple) pendant toute une lecture, puis rendu juste après : une fiche neuve,
        // faite d'une lecture ratée, ne doit jamais prendre la place de la vraie ni effacer le changement déjà relevé.
        using var held = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None);
        var waits = 0;
        var store = new PartsCardStore(FilePath, _ =>
        {
            if (++waits > AtomicFile.RetryDelays.Count)
            {
                held.Dispose();
            }
        });

        var refused = Record.Exception(() => store.Update([Screen("A"), Screen("B"), Screen("C")], Day3));
        held.Dispose();

        Assert.IsType<IOException>(refused);
        var kept = new PartsCardStore(FilePath).Load()!;
        Assert.Equal("B", Assert.Single(kept.Changes).Name);
        Assert.Equal(2, kept.Parts.Count);
    }

    [Fact]
    public void An_old_kept_audit_only_gives_titles_and_states()
    {
        var snapshot = new AuditSnapshot(Day2, "26300", 80, [new SnapshotFinding("M10.xmp", "M10", "Vitesse de la mémoire (XMP / EXPO)", FindingStatus.Improvable)]);
        var card = PartsCard.Apply(PartsCard.Apply(null, [new HardwarePart(PartKind.Memory, "J", "J")], Day1), [new HardwarePart(PartKind.Memory, "J", "J"), new HardwarePart(PartKind.Memory, "K", "K")], Day2);

        var view = Assert.Single(NewPartView.Build(card, PartCheck.From(snapshot).ToList(), snapshot.At));

        Assert.Equal("À voir : Vitesse de la mémoire (XMP / EXPO).", Assert.Single(view.Checks));
    }

    private sealed class Displays(IReadOnlyList<DisplayPath>? paths) : IDisplayConfigReader
    {
        public IReadOnlyList<DisplayPath>? ReadActivePaths() => paths;
    }
}
