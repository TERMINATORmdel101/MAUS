using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Reporting;

namespace Maus.Core.Tests.Reporting;

public class HelpSummaryTests
{
    private static readonly PrivacyFilter Privacy = new("Alex", "DESKTOP-ALEX42", @"C:\Users\Alex");

    private static AuditReport Report(params Finding[] findings) => new(
        new DateTimeOffset(2026, 9, 25, 14, 0, 0, TimeSpan.FromHours(2)),
        "0.2.0",
        new WindowsInfo("Windows 11 Pro", "Professional", "24H2", 26100, 2033),
        new HardwareProfile
        {
            FormFactor = FormFactor.Desktop,
            BoardManufacturer = "ASUSTeK COMPUTER INC.",
            BoardProduct = "ROG STRIX B650-A GAMING WIFI",
            Cpu = new CpuInfo("AMD Ryzen 7 7800X3D 8-Core Processor", HardwareVendor.Amd, 8, 16),
            Gpus = [new GpuInfo("NVIDIA GeForce RTX 4070", HardwareVendor.Nvidia, "32.0.15.6094", new DateTime(2026, 9, 12), "PCI\\VEN_10DE", false)],
        },
        true,
        [new ModuleResult("MXX", "Test", findings, TimeSpan.FromSeconds(1))]);

    private static Finding F(string id, FindingStatus status, string? current = null, Severity severity = Severity.Medium) =>
        new() { Id = id, Title = "Titre " + id, Status = status, Severity = severity, Current = current, Explanation = "e" };

    [Fact]
    public void Summary_gives_the_configuration_and_the_points_to_fix_first()
    {
        var text = HelpSummary.Build(Report(
            F("M10.capacity", FindingStatus.Info, "32 Go au total (2 × 16 Go), DDR5"),
            F("M02.warn", FindingStatus.Warning, "3 écrans bleus"),
            F("M02.bad", FindingStatus.Problem, "disque en fin de vie", Severity.High),
            F("M06.opt", FindingStatus.Improvable),
            F("M06.ok", FindingStatus.Ok)), Privacy);

        Assert.Contains("Windows 11 Pro 24H2 (build 26100.2033)", text, StringComparison.Ordinal);
        Assert.Contains("ROG STRIX B650-A GAMING WIFI", text, StringComparison.Ordinal);
        Assert.Contains("AMD Ryzen 7 7800X3D 8-Core Processor (8 cœurs, 16 threads)", text, StringComparison.Ordinal);
        Assert.Contains("32 Go au total (2 × 16 Go), DDR5", text, StringComparison.Ordinal);
        Assert.Contains("NVIDIA GeForce RTX 4070 (pilote 32.0.15.6094", text, StringComparison.Ordinal);
        Assert.Contains("- [PROBLÈME] Titre M02.bad : disque en fin de vie (M02.bad)", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("M02.bad", StringComparison.Ordinal) < text.IndexOf("M02.warn", StringComparison.Ordinal));
        Assert.Contains("1 optimisation(s) possible(s)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("M06.ok", text, StringComparison.Ordinal);
    }

    /// <summary>Le seul écran d'arrêt vient du bouton d'alimentation : la personne qui aide le lit, au lieu d'un « écran bleu » sans cause.</summary>
    [Theory]
    [InlineData("cause connue", FindingStatus.Info, true)]
    [InlineData(null, FindingStatus.Info, false)]
    [InlineData(null, FindingStatus.Ok, false)]
    public void Summary_tells_a_stop_screen_that_the_audit_explains(string? reason, FindingStatus status, bool said)
    {
        var text = HelpSummary.Build(Report(
            F("M02.recent-events", FindingStatus.Info, "écrans bleus : 1"),
            F("M02.bluescreens", status, "1 écran bleu en 30 jours, dernier le 05/01/2026 : code 0x000001C8") with { Reason = reason }), Privacy);

        Assert.Contains("écrans bleus : 1", text, StringComparison.Ordinal);
        Assert.Equal(said, text.Contains("code 0x000001C8 (M02.bluescreens)" + Environment.NewLine + "  cause connue", StringComparison.Ordinal));
        Assert.Equal(said, text.Contains("0x000001C8", StringComparison.Ordinal));
    }

    /// <summary>Un sujet vu par deux modules n'est compté qu'une fois, comme sur l'accueil : ni deux optimisations, ni une de plus à côté d'un point à surveiller.</summary>
    [Theory]
    [InlineData(FindingStatus.Improvable, "1 optimisation(s) possible(s)")]
    [InlineData(FindingStatus.Warning, null)]
    public void Summary_counts_an_improvement_once_per_subject(FindingStatus other, string? expected)
    {
        var text = HelpSummary.Build(Report(F("M01.secure-boot", other), F("M08.secure-boot", FindingStatus.Improvable)), Privacy);

        if (expected is null)
        {
            Assert.DoesNotContain("optimisation(s) possible(s)", text, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }
    }

    /// <summary>Le type du disque et la place libre, jamais le modèle ; une lecture impossible n'écrit rien à la place.</summary>
    [Fact]
    public void Configuration_gives_the_type_of_the_windows_disk_and_its_free_space()
    {
        var type = F("M11.system-disk", FindingStatus.Ok, "SSD NVMe (Modèle 500)") with { ShortCurrent = "SSD NVMe" };
        var space = F("M11.free-space", FindingStatus.Ok, "125 Go libres sur 465 Go (26 %)");
        string Lines(params Finding[] findings) => string.Join('|', HelpSummary.Build(Report(findings), Privacy).Split(Environment.NewLine).Where(l => l.Contains("Disque de Windows", StringComparison.Ordinal)));

        Assert.Equal("- Disque de Windows : SSD NVMe, 125 Go libres sur 465 Go (26 %)", Lines(type, space));
        Assert.Equal("- Disque de Windows : 125 Go libres sur 465 Go (26 %)", Lines(type with { Status = FindingStatus.Unknown }, space));
        Assert.Equal("- Disque de Windows : SSD NVMe", Lines(type, space with { Status = FindingStatus.Unknown }));
        Assert.Equal("- Disque de Windows : SSD NVMe, 125 Go libres sur 465 Go (C:)", Lines(type, F("M02.disk-space", FindingStatus.Ok, "125 Go libres sur 465 Go (C:)")));
        Assert.Empty(Lines(type with { Status = FindingStatus.Unknown }));
    }

    [Fact]
    public void Unread_controls_of_an_audit_with_rights_are_said_next_to_the_score()
    {
        var text = HelpSummary.Build(Report(F("M11.a", FindingStatus.Unknown), F("M11.b", FindingStatus.Unknown), F("M06.ok", FindingStatus.Ok)), Privacy);

        Assert.Contains("- 2 contrôles non lus ne comptent pas dans ce score.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("non lu", HelpSummary.Build(Report(F("M06.ok", FindingStatus.Ok)), Privacy), StringComparison.Ordinal);
    }

    [Fact]
    public void Personal_names_paths_and_emails_are_masked()
    {
        var text = HelpSummary.Build(Report(
            F("M19.files", FindingStatus.Warning, @"C:\Users\Alex\OneDrive · alex.dupont@example.com"),
            F("M17.device", FindingStatus.Problem, "iPhone de Alex, DESKTOP-ALEX42")), Privacy);

        Assert.DoesNotContain("Alex", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@example.com", text, StringComparison.Ordinal);
        Assert.Contains(@"%USERPROFILE%\OneDrive", text, StringComparison.Ordinal);
        Assert.Contains("iPhone de [utilisateur], [nom-du-pc]", text, StringComparison.Ordinal);
    }

    /// <summary>Un numéro de série n'est reconnu que s'il est annoncé : la dernière ligne ne promet pas qu'il n'en reste aucun.</summary>
    [Fact]
    public void Last_line_says_what_is_removed_and_asks_to_read_again()
    {
        var text = HelpSummary.Build(Report(F("M17.device", FindingStatus.Problem, "S/N : AB12CD34, clé EF56GH78")), Privacy);

        Assert.DoesNotContain("AB12CD34", text, StringComparison.Ordinal);
        Assert.Contains("EF56GH78", text, StringComparison.Ordinal);
        var last = text.TrimEnd().Split(Environment.NewLine)[^1];
        Assert.Contains("quand MAUS les reconnaît", last, StringComparison.Ordinal);
        Assert.EndsWith("Relisez avant d'envoyer.", last, StringComparison.Ordinal);
    }

    [Fact]
    public void Short_account_names_do_not_erase_ordinary_words()
    {
        var filter = new PrivacyFilter("PC", "PC", null);

        Assert.Equal("PC fixe", filter.Mask("PC fixe"));
        Assert.Equal("Jeannette", new PrivacyFilter("Jean", null, null).Mask("Jeannette"));
    }

    [Fact]
    public void A_subject_seen_by_two_modules_has_one_line_the_most_serious()
    {
        var text = HelpSummary.Build(Report(
            F("M01.secure-boot", FindingStatus.Warning),
            F("M08.secure-boot", FindingStatus.Problem, severity: Severity.High),
            F("M02.warn", FindingStatus.Warning)), Privacy);

        Assert.Contains("(M08.secure-boot)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("(M01.secure-boot)", text, StringComparison.Ordinal);
        Assert.Contains("(M02.warn)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Long_lists_are_cut_and_wanted_changes_are_listed_apart()
    {
        var findings = Enumerable.Range(1, HelpSummary.MaxDetailed + 5)
            .Select(i => F($"M01.w{i:00}", FindingStatus.Warning, new string('x', 300)))
            .Append(F("M04.wanted", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Improvable })
            .ToArray();

        var text = HelpSummary.Build(Report(findings), Privacy);

        Assert.Contains("… et 5 autre(s)", text, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 200), text, StringComparison.Ordinal);
        Assert.Contains("choix de l'utilisateur", text, StringComparison.Ordinal);
        Assert.Contains("Titre M04.wanted (M04.wanted)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Partial_score_is_announced_with_the_modules_that_could_not_be_checked()
    {
        var report = Report(F("M06.ok", FindingStatus.Ok));
        report = report with { Modules = [.. report.Modules, new ModuleResult("M03", "Mises à jour Windows", [], TimeSpan.FromSeconds(180), "Délai dépassé (180 s).")] };

        var text = HelpSummary.Build(report, Privacy);
        Assert.DoesNotContain("n'a pas pu être relu", text, StringComparison.Ordinal);
        Assert.Contains("n'a pas pu être relu", HelpSummary.Build(report, Privacy, notReadAgain: true), StringComparison.Ordinal);

        Assert.Contains("- Score partiel : 1 module n'a pas pu être vérifié (Mises à jour Windows).", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Score partiel", HelpSummary.Build(Report(F("M06.ok", FindingStatus.Ok)), Privacy), StringComparison.Ordinal);
    }

    [Fact]
    public void Clean_pc_says_so()
    {
        var text = HelpSummary.Build(Report(F("M06.ok", FindingStatus.Ok)), Privacy);

        Assert.Contains("Aucun problème ni point à surveiller", text, StringComparison.Ordinal);
    }
}
