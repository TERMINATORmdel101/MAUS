using Maus.Core.Localization;
using Maus.Core.Reporting;

namespace Maus.Core.Tests.Localization;

/// <summary>Titres des audits gardés : montrés dans la langue d'aujourd'hui, sans rien perdre de ce qui est écrit.</summary>
[Collection(nameof(LanguageSwitch))]
public sealed class KeptTitlesTests : IDisposable
{
    private static readonly DateTimeOffset Day = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "maus-titles-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_folder, "audit-snapshots.json");

    public void Dispose()
    {
        Texts.Use("fr");
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static Finding Read(string id, string title) => new() { Id = id, Title = title, Status = FindingStatus.Ok, Explanation = "x" };

    private static IEnumerable<string> TitlesOf(AuditSnapshot snapshot) => snapshot.Findings.Select(f => f.Title);

    /// <summary>Un fichier écrit par la 0.8.8.1, en allemand : ni langue notée, ni titre français.</summary>
    private void WriteGermanFileOf0881()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, """
            [{"At":"2026-12-19T09:00:00+00:00","Build":"26200.1","Score":80,"Findings":[
              {"Id":"M01.a","ModuleId":"M01","Title":"Echtzeitschutz des Virenschutzprogramms","Status":"Problem","Acknowledged":false,"Enabled":null,"Item":null},
              {"Id":"M11.disk-0-health","ModuleId":"M11","Title":"Zustand von Datentr\u00E4ger SN850","Status":"Warning","Acknowledged":true,"Enabled":null,"Item":"SN850"},
              {"Id":"M01.b","ModuleId":"M01","Title":"Ein alter Titel","Status":"Ok","Acknowledged":false,"Enabled":null,"Item":null},
              {"Id":"M12.hkcu-run-x","ModuleId":"M12","Title":"Echtzeitschutz des Virenschutzprogramms","Status":"Info","Acknowledged":false,"Enabled":true,"Item":null}],
              "IsPartial":false,"Weekly":false,"MausVersion":"0.8.8.1","Tasks":[{"Name":"Adobe","Version":null}],"Drivers":[{"Name":"Carte","Version":"1.0"}],"OtherAccount":false}]
            """);
    }

    [Theory]
    [InlineData("fr", "Protection en temps réel de l'antivirus", "Santé du disque SN850")]
    [InlineData("es", "Protección en tiempo real del antivirus", "Salud del disco SN850")]
    [InlineData("de", "Echtzeitschutz des Virenschutzprogramms", "Zustand von Datenträger SN850")]
    public void A_file_of_the_previous_version_reads_whole_in_the_language_of_today(string language, string protection, string disk)
    {
        WriteGermanFileOf0881();
        Texts.Use(language);

        var read = Assert.Single(new AuditSnapshotStore(FilePath).Load());

        // Un titre que MAUS ne connaît pas, et le nom d'un programme, restent tels quels.
        Assert.Equal([protection, disk, "Ein alter Titel", "Echtzeitschutz des Virenschutzprogramms"], TitlesOf(read));
        Assert.Equal((80, "26200.1", "0.8.8.1"), (read.Score, read.Build, read.MausVersion));
        Assert.Equal([FindingStatus.Problem, FindingStatus.Warning, FindingStatus.Ok, FindingStatus.Info], read.Findings.Select(f => f.Status));
        Assert.True(read.Findings[1].Acknowledged);
        Assert.Equal("SN850", read.Findings[1].Item);
        Assert.True(read.Findings[3].Enabled);
        Assert.Equal("Adobe", Assert.Single(read.Tasks!).Name);
        Assert.Equal("1.0", Assert.Single(read.Drivers!).Version);
    }

    [Fact]
    public void A_text_kept_with_its_language_reads_in_the_one_of_today()
    {
        Texts.Use("es");
        Assert.Equal("Protección en tiempo real del antivirus", KeptTitles.InTodaysLanguage("Echtzeitschutz des Virenschutzprogramms", "de"));
        Assert.Equal("Salud del disco SN850", KeptTitles.InTodaysLanguage("Santé du disque SN850", "fr"));
        Assert.Equal("Ein alter Titel", KeptTitles.InTodaysLanguage("Ein alter Titel", "de"));
        Assert.Equal("Echtzeitschutz des Virenschutzprogramms", KeptTitles.InTodaysLanguage("Echtzeitschutz des Virenschutzprogramms", "es"));
    }

    [Fact]
    public void A_new_audit_never_rewrites_the_titles_of_the_older_ones()
    {
        WriteGermanFileOf0881();
        Texts.Use("en");
        var store = new AuditSnapshotStore(FilePath);

        var shown = store.Add(AuditSnapshot.From([new ModuleResult("M01", "m", [Read("M01.a", Texts.T("Protection en temps réel de l'antivirus"))], TimeSpan.Zero)], "26200.1", Day));

        Assert.All(shown, s => Assert.Equal("Antivirus real-time protection", s.Findings[0].Title));
        Texts.Use("de");
        Assert.All(store.Load(), s => Assert.Equal("Echtzeitschutz des Virenschutzprogramms", s.Findings[0].Title));
        Assert.Contains("Ein alter Titel", File.ReadAllText(FilePath), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("de")]
    [InlineData("pt-BR")]
    public void A_new_audit_follows_the_language_chosen_later(string audited)
    {
        Texts.Use(audited);
        var store = new AuditSnapshotStore(FilePath);
        store.Add(AuditSnapshot.From(
            [
                new ModuleResult("M01", "m", [Read("M01.a", Texts.T("Protection en temps réel de l'antivirus")), Read("M14.refresh.display-1", Texts.T("Fréquence d'actualisation : {0}", "ZX27"))], TimeSpan.Zero),
                new ModuleResult("M12", "m", [Read("M12.hkcu-run-x", "ZX27")], TimeSpan.Zero),
            ],
            "26200.1",
            Day));

        foreach (var (language, _) in Texts.Languages)
        {
            Texts.Use(language);
            Assert.Equal([Texts.T("Protection en temps réel de l'antivirus"), Texts.T("Fréquence d'actualisation : {0}", "ZX27"), "ZX27"], TitlesOf(Assert.Single(store.Load())));
        }
    }

    [Fact]
    public void A_french_audit_writes_nothing_twice()
    {
        var store = new AuditSnapshotStore(FilePath);
        store.Add(AuditSnapshot.From([new ModuleResult("M01", "m", [Read("M01.a", "Protection en temps réel de l'antivirus")], TimeSpan.Zero)], "26200.1", Day));

        Assert.DoesNotContain("\"French\"", File.ReadAllText(FilePath), StringComparison.Ordinal);
        Assert.Equal("fr", Assert.Single(store.Load()).Language);
    }

    /// <summary>Chaque titre à nom de la liste est un texte de MAUS, et se retrouve depuis les quatre traductions.</summary>
    [Fact]
    public void Every_title_with_a_name_is_found_again_in_every_language()
    {
        foreach (var (language, _) in Texts.Languages)
        {
            Texts.Use(language);
            Assert.All(KeptTitles.WithName, title =>
            {
                Assert.True(language == "fr" || Texts.Load(language).ContainsKey(title), title);
                var shown = Texts.T(title, "ZX27");
                Assert.Equal(title.Replace("{0}", "ZX27", StringComparison.Ordinal), KeptTitles.FrenchOf(shown, language));
                Assert.Equal(shown, KeptTitles.Translate(title.Replace("{0}", "ZX27", StringComparison.Ordinal)));
            });
        }
    }

    /// <summary>Un écran qui ne donne pas son nom : ce que MAUS écrit à la place suit la langue avec le reste du titre.</summary>
    [Fact]
    public void A_text_written_in_place_of_a_name_follows_the_language_too()
    {
        string[] instead = ["écran intégré", "écran 2", "GPU inconnu", "périphérique sans nom", "sans nom"];
        static string Shown(string text) => text == "écran 2" ? Texts.T("écran {0}", 2) : Texts.T(text);
        foreach (var (audited, _) in Texts.Languages)
        {
            foreach (var text in instead)
            {
                Texts.Use(audited);
                var french = KeptTitles.FrenchOf(Texts.T("Fréquence d'actualisation : {0}", Shown(text)), audited);
                Assert.Equal("Fréquence d'actualisation : " + text, french);
                foreach (var (today, _) in Texts.Languages)
                {
                    Texts.Use(today);
                    Assert.Equal(Texts.T("Fréquence d'actualisation : {0}", Shown(text)), KeptTitles.Translate(french!));
                }
            }
        }
    }

    /// <summary>Un vrai nom qui ressemble à ces textes reste celui de l'appareil.</summary>
    [Theory]
    [InlineData("écran 2K")]
    [InlineData("écran intégré Pro")]
    [InlineData("écran ")]
    public void A_real_name_is_never_translated(string name)
    {
        Texts.Use("de");

        Assert.Equal(Texts.T("Fréquence d'actualisation : {0}", name), KeptTitles.Translate("Fréquence d'actualisation : " + name));
    }

    /// <summary>Le numéro d'un module se nomme dans la langue du jour ; un fichier plus ancien garde des titres, retrouvés comme les autres.</summary>
    [Fact]
    public void Modules_a_weekly_audit_could_not_check_are_named_in_the_language_of_today()
    {
        var at = Day.AddDays(-7);
        Texts.Use("de");
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, System.Text.Json.JsonSerializer.Serialize(new[] { new WeeklyAttempt(at, [Texts.T("Réparation de Windows"), "BIOS", "Ein alter Titel"], at.AddMinutes(4)) }));
        var attempts = new WeeklyAttempts(FilePath);
        attempts.Finish(Day, Day.AddMinutes(4), ["M02", "M08", "M99"]);

        Assert.Contains("\"M02\"", File.ReadAllText(FilePath), StringComparison.Ordinal);
        foreach (var (language, _) in Texts.Languages)
        {
            Texts.Use(language);
            var kept = attempts.Load();
            Assert.Equal([Texts.T("Réparation de Windows"), "BIOS", "Ein alter Titel"], kept[0].Unchecked);
            Assert.Equal([Texts.T("Réparation de Windows"), "BIOS", "M99"], kept[1].Unchecked);
        }
    }

    /// <summary>Le journal garde les titres de la langue du jour de la correction : le Suivi et le rapport les montrent dans celle d'aujourd'hui.</summary>
    [Fact]
    public void A_fix_made_in_another_language_is_named_in_the_language_of_today()
    {
        static Maus.Core.Fixes.JournalEntry Applied(string id, string title) => new()
        {
            ChangeId = id,
            ModuleId = "M12", // la carte « Avant / après » ne montre que ce qui peut toucher au démarrage
            ChangeTitle = title,
            Key = Maus.Core.Fixes.SettingKey.Registry("HKLM", @"Software\Essai", id),
            State = Maus.Core.Fixes.EntryState.Applied,
            AppliedAt = Day,
        };

        Texts.Use("de");
        var session = new Maus.Core.Fixes.JournalSession { Id = "s", CreatedAt = Day, Entries = [Applied("a", Texts.T("Couper l'historique des activités")), Applied("b", "Ein alter Titel")] };

        foreach (var (language, _) in Texts.Languages)
        {
            Texts.Use(language);
            var titles = Maus.Core.Follow.WindowsUndid.Compare([session], null, null, null, null).Fixes.ToDictionary(f => f.ChangeId, f => f.Title);
            Assert.Equal(Texts.T("Couper l'historique des activités"), titles["a"]);
            Assert.Equal("Ein alter Titel", titles["b"]);

            var shown = Texts.T("Couper l'historique des activités") + ", Ein alter Titel";
            Assert.EndsWith(shown, Assert.Single(Maus.Core.Follow.BeforeAfter.Build([session], []).Rows).Title, StringComparison.Ordinal);
            var timeline = Maus.Core.Follow.CrashTimelineReader.Read(new FakeEventLogs(), new FakeCim(), new Maus.Core.Follow.CrashTimelineJournal([session]), Day.AddDays(1));
            Assert.EndsWith(shown, Assert.Single(timeline.Lines).What, StringComparison.Ordinal);
            var report = new AuditReport(Day, "0.0", new Maus.Core.Platform.WindowsInfo("Windows 11", "Core", "25H2", 26200, 1000), new Maus.Core.Hardware.HardwareProfile(), true, []);
            var html = HtmlReport.Build(new HtmlReportInput { After = report, Session = session, Privacy = new PrivacyFilter(null, null, null) });
            Assert.Contains("<td>" + Texts.T("Couper l'historique des activités") + "</td>", System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Titles_that_are_not_from_maus_have_no_language()
    {
        Assert.Null(KeptTitles.LanguageOf(["zzz", "yyy"]));
        Assert.Null(KeptTitles.LanguageOf([]));
        Assert.Null(KeptTitles.FrenchOf("zzz", "de"));
    }
}
