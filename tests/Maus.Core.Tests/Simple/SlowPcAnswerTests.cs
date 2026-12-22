using Maus.Core.Modules.M11Health;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Simple;
using Maus.Core.Workshop;

namespace Maus.Core.Tests.Simple;

/// <summary>« Pourquoi mon PC est lent ? » : ce que le test a vu, puis une seule action.</summary>
public class SlowPcAnswerTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 22, 14, 5, 0, TimeSpan.Zero);

    private static Finding Of(string id, FindingStatus status, string current = "valeur lue") =>
        new() { Id = id, Title = "Titre de " + id, Status = status, Current = current, Explanation = "Pourquoi" };

    private static readonly Finding GoodDisk = Of("M11.disk-0-health", FindingStatus.Ok) with { MeasuredItem = "Disque A" };
    private static readonly Finding Counters = Of("M11.disk-0-reliability", FindingStatus.Ok) with { MeasuredItem = "Disque A", Measures = Errors(0) };
    private static readonly Finding BadDisk = GoodDisk with { Status = FindingStatus.Problem, Severity = Severity.Critical };
    private static readonly Finding LowSpace = Of(HardwareHealthModule.FreeSpaceId, FindingStatus.Warning, "12 Go libres sur 237 Go (5 %)");
    private static readonly Finding HardDisk = Of(HardwareHealthModule.SystemDiskId, FindingStatus.Warning);
    private static readonly Finding Boot = Of(StartupAppsModule.BootTimeId, FindingStatus.Info, "45,2 s, le 20/12/2026");
    private static readonly Finding Summary = Of(StartupAppsModule.SummaryId, FindingStatus.Info, "5 lancements actifs sur 9");
    private static readonly Finding Launcher = Of("M12.hkcu-run-lanceur", FindingStatus.Improvable) with { Enabled = true };

    private static SlowPcAnswer Seen(params Finding[] findings) => SlowPcAnswer.From([new ModuleResult("M11", "Santé", findings, TimeSpan.Zero)], At)!;

    private static Dictionary<string, double> Errors(double count) => new() { [MeasureHistory.Errors] = count };

    private static SlownessCause Measured(SlownessKind? kind) => new("Cause", "Explication", null, 90) { Kind = kind };

    private static Finding Wanted(Finding finding) => finding with { Status = FindingStatus.Info, AcknowledgedFrom = finding.Status };

    [Fact]
    public void Each_subject_seen_by_the_test_gets_one_sentence_that_never_claims_a_cause()
    {
        var seen = Seen(Launcher, Summary, Boot, HardDisk, LowSpace, BadDisk, Counters);

        Assert.Contains(At.ToString("g", Core.Localization.Texts.Culture), seen.Title, StringComparison.Ordinal);
        Assert.Equal(4, seen.Lines.Count);
        Assert.Contains("Disque A", seen.Lines[0], StringComparison.Ordinal);
        Assert.Contains("12 Go libres sur 237 Go (5 %)", seen.Lines[1], StringComparison.Ordinal);
        Assert.Contains("disque dur", seen.Lines[2], StringComparison.Ordinal);
        Assert.Contains("45,2 s", seen.Lines[3], StringComparison.Ordinal);
        Assert.Contains("1 lancement actif sur 1, dont 1 à désactiver", seen.Lines[3], StringComparison.Ordinal);
        Assert.All(seen.Lines, line => Assert.Matches("peut expliquer|peuvent expliquer", line));
        Assert.DoesNotContain(seen.Lines, line => line.Contains("à cause", StringComparison.Ordinal));
    }

    /// <summary>Les constats sont retrouvés par leur nom : l'audit complet d'un PC inventé dit si un module en change un.</summary>
    [Fact]
    public async Task Every_subject_is_found_in_the_findings_of_the_real_modules()
    {
        var healthy = SlowPcAnswer.From((await PcImaginaire.Sain().AuditAsync()).Results, At)!;
        Assert.Contains("Rien à signaler pour : l'état des disques, la place libre, le type du disque de Windows.", healthy.Lines);
        Assert.StartsWith("Dernier démarrage mesuré par Windows : ", healthy.Lines[0], StringComparison.Ordinal);
        Assert.Contains("Programmes lancés avec Windows : ", healthy.Lines[0], StringComparison.Ordinal);
        Assert.DoesNotContain(healthy.Lines, line => line.StartsWith("Pas lu", StringComparison.Ordinal));

        var damaged = SlowPcAnswer.From((await PcImaginaire.AbimeSansDroits().AuditAsync()).Results, At)!;
        // Sans droits, les compteurs de Windows sont refusés, mais le journal de ce SSD NVMe a été lu : ses erreurs sont connues.
        Assert.Contains("Pas lu par ce test : la durée du démarrage.", damaged.Lines);
        Assert.StartsWith("Regardez les programmes lancés avec Windows", SlowPcAnswer.FirstStep(damaged, [])!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_point_marked_as_wanted_is_not_brought_back()
    {
        var seen = Seen(Wanted(Launcher), Summary with { Current = "1 lancement actif sur 1, dont 1 à désactiver sans problème" }, Boot, Wanted(HardDisk), Wanted(LowSpace), Wanted(BadDisk), Counters);

        // Ni repris, ni rangé parmi ce qui va : MAUS n'en dit rien, comme ailleurs. Le décompte ne le dit plus « à désactiver ».
        var line = Assert.Single(seen.Lines);
        Assert.DoesNotContain("expliquer", line, StringComparison.Ordinal);
        Assert.Contains("1 lancement actif sur 1, dont 0 à désactiver", line, StringComparison.Ordinal);
        Assert.Null(SlowPcAnswer.FirstStep(seen, []));
    }

    [Fact]
    public void What_is_fine_and_what_was_not_read_are_said_apart()
    {
        var seen = Seen(GoodDisk, Counters, Of(HardwareHealthModule.FreeSpaceId, FindingStatus.Ok), Of(HardwareHealthModule.SystemDiskId, FindingStatus.Unknown), Summary);

        Assert.Equal("Rien à signaler pour : l'état des disques, la place libre.", seen.Lines[^2]);
        Assert.Equal("Pas lu par ce test : le type du disque de Windows, la durée du démarrage.", seen.Lines[^1]);
        Assert.Null(SlowPcAnswer.FirstStep(seen, [Measured(null)]));

        // Un module non choisi ou en erreur : rien n'est inventé.
        Assert.StartsWith("Pas lu par ce test : l'état des disques, la place libre, ", Assert.Single(Seen().Lines), StringComparison.Ordinal);
        Assert.Null(SlowPcAnswer.From([], null));
    }

    [Fact]
    public void One_action_comes_first_in_the_announced_order()
    {
        Finding[] all = [Counters, Launcher, Summary, Boot, HardDisk, LowSpace, BadDisk];
        SlownessCause[] measured = [Measured(SlownessKind.Cpu), Measured(SlownessKind.Memory)];
        string? Step(int without, params SlownessCause[] causes) => SlowPcAnswer.FirstStep(Seen(all[..^without]), causes)?.Text;

        Assert.StartsWith("Copiez d'abord vos fichiers importants", Step(0, measured), StringComparison.Ordinal);
        Assert.Contains("la mémoire vive est presque pleine", Step(1, measured), StringComparison.Ordinal);
        Assert.Contains("occupe le processeur", Step(1, Measured(SlownessKind.Cpu)), StringComparison.Ordinal);
        Assert.StartsWith("Libérez de la place", Step(1), StringComparison.Ordinal);
        Assert.Contains("SSD", Step(2), StringComparison.Ordinal);
        Assert.StartsWith("Regardez les programmes lancés avec Windows", Step(3), StringComparison.Ordinal);
        Assert.Null(SlowPcAnswer.FirstStep(null, [Measured(null)]));
        Assert.Contains("choisi par MAUS", SlowPcAnswer.OrderNote, StringComparison.Ordinal);
    }

    /// <summary>Une usure, une température ou un dispositif annexe d'un SSD : dit, sans passer pour un disque qui lâche.</summary>
    [Theory]
    [InlineData("M11.disk-0-health", FindingStatus.Warning, Severity.Medium, 0, true, true)]
    [InlineData("M11.disk-0-reliability", FindingStatus.Problem, Severity.High, 3, true, true)]
    [InlineData("M11.disk-0-reliability", FindingStatus.Warning, Severity.Medium, 0, false, false)]
    [InlineData("M11.disk-0-nvme", FindingStatus.Problem, Severity.Critical, 0, true, true)]
    [InlineData("M11.disk-0-nvme", FindingStatus.Problem, Severity.High, 0, false, false)]
    [InlineData("M11.disk-0-nvme", FindingStatus.Warning, Severity.Medium, 0, false, false)]
    [InlineData("M11.disk-0-nvme", FindingStatus.Warning, Severity.Medium, 3, false, true)]
    public void Only_a_failing_disk_puts_the_files_first(string id, FindingStatus status, Severity severity, double errors, bool first, bool badState)
    {
        var seen = Seen(GoodDisk with { Id = "M11.disk-1-health" }, Of(id, status) with { Severity = severity, MeasuredItem = "Disque B", Measures = Errors(errors) });

        Assert.Contains("Disque B", seen.Lines[0], StringComparison.Ordinal);
        Assert.Equal(badState, seen.Lines[0].Contains("mauvais état", StringComparison.Ordinal));
        Assert.Equal(!badState, seen.Lines[0].Contains("point à surveiller", StringComparison.Ordinal));
        Assert.Equal(first, SlowPcAnswer.FirstStep(seen, []) is not null);
        Assert.DoesNotContain(seen.Lines, line => line.StartsWith("Rien à signaler", StringComparison.Ordinal));
    }

    /// <summary>Compteurs refusés, absents ou sans nombre d'erreurs : l'avis de Windows seul ne passe pas pour un contrôle complet.</summary>
    [Theory]
    [InlineData("M11.disk-reliability", FindingStatus.Unknown)]
    [InlineData("M11.disk-0-reliability", FindingStatus.Unknown)]
    [InlineData("M11.disk-0-reliability", FindingStatus.Ok)]
    public void Unread_error_counters_are_said_even_when_windows_calls_the_disk_healthy(string id, FindingStatus status)
    {
        var seen = Seen(GoodDisk, Of(id, status) with { MeasuredItem = "Disque A" });

        Assert.Contains("Rien à signaler pour : l'état des disques selon Windows.", seen.Lines);
        Assert.StartsWith("Pas lu par ce test : les compteurs d'erreurs de disque (Disque A), ", seen.Lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Two_disks_of_the_same_model_are_told_apart_and_each_is_named_once()
    {
        Finding Disk(int number, string suffix, FindingStatus status) => Of($"M11.disk-{number}-{suffix}", status) with
        {
            Severity = Severity.Critical, MeasuredItem = "Modèle X", MeasuredLabel = $"Modèle X (disque {number})", Measures = Errors(0),
        };

        var one = Seen(Disk(0, "health", FindingStatus.Ok), Disk(1, "health", FindingStatus.Problem), Disk(1, "nvme", FindingStatus.Problem));
        Assert.EndsWith("un disque en mauvais état (Modèle X (disque 1)).", SlowPcAnswer.FirstStep(one, [])!.Text, StringComparison.Ordinal);

        var both = Seen(Disk(0, "health", FindingStatus.Problem), Disk(1, "health", FindingStatus.Problem));
        Assert.Contains("(Modèle X (disque 0), Modèle X (disque 1))", SlowPcAnswer.FirstStep(both, [])!.Text, StringComparison.Ordinal);
    }

    /// <summary>Droits donnés sous un autre compte : les programmes de la session de la personne n'ont pas été lus, et c'est dit.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Startup_programs_of_another_account_are_said_unread(bool someForWholePc)
    {
        var mine = Launcher with { ReadInProfile = true };
        var wholePc = Launcher with { Id = "M12.hklm-run-outil", Status = FindingStatus.Info };
        var summary = Summary with { ReadInProfile = true, WithoutProfile = someForWholePc ? Summary : null };
        var result = new ModuleResult("M12", "Démarrage", someForWholePc ? [summary, mine, wholePc] : [summary, mine], TimeSpan.Zero);

        var seen = SlowPcAnswer.From(Core.Fixes.FixEngine.SetAsideProfileOfAnotherAccount([result], []), At)!;

        Assert.EndsWith(someForWholePc ? "les programmes lancés avec votre session." : "les programmes lancés avec Windows.", seen.Lines[^1], StringComparison.Ordinal);
        Assert.Equal(someForWholePc, seen.Lines[0] == "Programmes lancés avec Windows pour tous les comptes : 1 lancement actif sur 1, dont 0 à désactiver sans problème.");
        Assert.Equal(someForWholePc ? 2 : 1, seen.Lines.Count);
    }

    /// <summary>Une source du démarrage que Windows n'a pas laissé lire : le décompte du reste est donné, et il est dit qu'une partie manque.</summary>
    [Theory]
    [InlineData("M12.source-hklm-run", FindingStatus.Unknown, false, true)]
    [InlineData("M12.source-store", FindingStatus.Unknown, false, true)]
    [InlineData("M12.source-user-folder", FindingStatus.Unknown, true, false)]
    [InlineData("M12.hklm-run-outil", FindingStatus.Unknown, false, false)]
    [InlineData("M12.source-hklm-run", FindingStatus.Info, false, false)]
    public void A_startup_source_that_could_not_be_read_is_said_missing_from_the_count(string id, FindingStatus status, bool wanted, bool said)
    {
        var source = Of(id, status) with { AcknowledgedFrom = wanted ? FindingStatus.Unknown : null };

        var seen = Seen(Boot, Summary, Launcher, source);

        Assert.Equal(said, seen.Lines.Any(line => line.StartsWith("Pas lu par ce test : ", StringComparison.Ordinal) && line.Contains("une partie des programmes lancés avec Windows", StringComparison.Ordinal)));
        Assert.Contains(seen.Lines, line => line.Contains("Programmes lancés avec Windows : ", StringComparison.Ordinal));
    }
}
