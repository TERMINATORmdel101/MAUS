using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Reporting;

namespace Maus.Core.Tests.Reporting;

public class HtmlReportTests
{
    private static readonly WindowsInfo Windows = new("Windows 11 Famille", "Core", "25H2", 26200, 1000);

    /// <summary>Filtre qui ne connaît ni compte ni PC : seules les règles générales s'appliquent.</summary>
    private static readonly PrivacyFilter NoNames = new(null, null, null);

    /// <summary>Le rapport, avec des espaces ordinaires : ces essais comparent ses mots, pas ses fins de ligne.</summary>
    private static string Words(HtmlReportInput input) => HtmlReport.Build(input).Replace('\u00A0', ' ');

    private static AuditReport Report(FindingStatus taskView, string current) => new(
        new DateTimeOffset(2026, 9, 25, 14, 0, 0, TimeSpan.FromHours(2)),
        "0.2.0",
        Windows,
        new HardwareProfile
        {
            FormFactor = FormFactor.Laptop,
            Cpu = new CpuInfo("AMD Ryzen 7 5800H", HardwareVendor.Amd, 8, 16),
            Model = "Numéro-secret-123",
        },
        true,
        [
            new ModuleResult("M06", "Interface et effets visuels",
            [
                new Finding { Id = "M06.taskview", Title = "Bouton Vue des tâches", Status = taskView, Current = current, Expected = "masqué (0)", Explanation = "Explication <script>alert(1)</script>" },
                new Finding { Id = "M06.peek", Title = "Peek", Status = FindingStatus.Ok, Explanation = "e" },
            ], TimeSpan.FromSeconds(1)),
        ]);

    /// <summary>
    /// À l'écran et sur papier, un guillemet ou un deux-points reste avec son mot, et un titre avec ce qui le suit. Un chemin du registre,
    /// lui, se recopie : il est écrit mot pour mot.
    /// </summary>
    [Fact]
    public void Signs_and_titles_stay_with_what_they_announce_but_a_path_is_written_as_it_is()
    {
        var session = new JournalSession
        {
            Id = "s1",
            CreatedAt = DateTimeOffset.Now,
            Entries =
            {
                new JournalEntry
                {
                    ChangeId = "M06.taskview",
                    ModuleId = "M06",
                    ChangeTitle = "Masquer le bouton « Vue des tâches »",
                    Key = SettingKey.Registry("HKCU", @"Software\Jeu : suite", "Bouton"),
                    Before = SettingValue.Dword(1),
                    After = SettingValue.Dword(0),
                    State = EntryState.Applied,
                },
            },
        };

        var html = HtmlReport.Build(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Improvable, "bouton « visible » : 10 %"), Session = session });

        Assert.Contains("bouton «\u00A0visible\u00A0»\u00A0: 10\u00A0%", html, StringComparison.Ordinal);
        Assert.Contains("Masquer le bouton «\u00A0Vue des tâches\u00A0»", html, StringComparison.Ordinal);
        Assert.Contains(@"Software\Jeu : suite", html, StringComparison.Ordinal);
        Assert.Contains("h2,summary{break-after:avoid}", html, StringComparison.Ordinal);
    }

    /// <summary>Un chemin de fichier n'a pas d'espace : sans ces règles, il sort de sa carte sur le papier et élargit toute la page sur un téléphone.</summary>
    [Fact]
    public void A_very_long_path_breaks_inside_its_card_and_its_cell()
    {
        var html = HtmlReport.Build(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Improvable, @"C:\Windows\System32\DriverStore\FileRepository\exemple.inf_amd64_0123456789abcdef\Exemple64.exe") });

        Assert.Contains("margin:12px 0;overflow-wrap:anywhere}", html, StringComparison.Ordinal);
        Assert.Contains("td+td{min-width:6.5em;overflow-wrap:anywhere}", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Before_after_report_lists_changes_and_how_to_undo_them()
    {
        var session = new JournalSession
        {
            Id = "20260925-120000-abcdef",
            CreatedAt = DateTimeOffset.Now,
            RestorePoint = new RestorePointInfo(42, "MAUS", null),
            Entries =
            {
                new JournalEntry
                {
                    ChangeId = "M06.taskview",
                    ModuleId = "M06",
                    ChangeTitle = "Masquer le bouton Vue des tâches",
                    Key = SettingKey.Registry("HKCU", @"Software\X", "ShowTaskViewButton"),
                    Before = SettingValue.Dword(1),
                    After = SettingValue.Dword(0),
                    State = EntryState.Applied,
                },
            },
        };

        var html = Words(new HtmlReportInput
        {
            Privacy = NoNames,
            Before = Report(FindingStatus.Improvable, "1"),
            After = Report(FindingStatus.Ok, "0"),
            Session = session,
            FromCommandLine = true,
        });

        Assert.StartsWith("<!DOCTYPE html>", html, StringComparison.Ordinal);
        Assert.Contains("Rapport avant/après MAUS", html, StringComparison.Ordinal);
        Assert.Contains("Ce qui a changé", html, StringComparison.Ordinal);
        Assert.Contains("maus --revert 20260925-120000-abcdef", html, StringComparison.Ordinal);
        Assert.Contains("point n° 42", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Numéro-secret-123", html, StringComparison.Ordinal);

        // Aucun lien vers l'extérieur ; le logo encodé (base64) est retiré avant, ses lettres pourraient former « http ».
        var withoutLogo = System.Text.RegularExpressions.Regex.Replace(html, "data:image/jpeg;base64,[A-Za-z0-9+/=]+", "data:");
        Assert.DoesNotContain("http", withoutLogo, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Ce que MAUS a lancé en plus des corrections : dans l'ordre des heures, avec les mots des outils, et rien si la liste est vide.</summary>
    [Fact]
    public void Other_actions_are_listed_by_time_with_the_words_of_the_tools()
    {
        const string Title = "Actions lancées avec MAUS, hors corrections";
        var at = new DateTimeOffset(2026, 9, 25, 9, 0, 0, TimeSpan.Zero);
        var input = new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0") };

        var html = Words(input with { VisitActions = [new(at.AddHours(1), "Deuxième", "résultat non connu"), new(at, "Première", "DISM : <réussi>\nSFC : fini")] });

        Assert.Contains(Title, html, StringComparison.Ordinal);
        Assert.Contains("<td>Première</td><td>DISM : &lt;réussi&gt;<br>SFC : fini</td>", html, StringComparison.Ordinal);
        Assert.Contains("mises à jour de logiciels lancées depuis le jour de l'audit. MAUS ne garde pas la liste de ces mises à jour après sa fermeture.", System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        Assert.True(html.IndexOf("Première", StringComparison.Ordinal) < html.IndexOf("Deuxième", StringComparison.Ordinal));
        Assert.DoesNotContain(Title, Words(input), StringComparison.Ordinal);

        // Après les corrections, dont elle se distingue par son titre.
        var entry = new JournalEntry { ChangeId = "M06.taskview", ModuleId = "M06", ChangeTitle = "Masquer", Key = SettingKey.Registry("HKCU", @"Software\X", "ShowTaskViewButton"), Before = SettingValue.Dword(1), After = SettingValue.Dword(0), State = EntryState.Applied };
        var session = new JournalSession { Id = "20260925-120000-abcdef", CreatedAt = at, Entries = { entry } };
        var both = Words(input with { Session = session, VisitActions = [new(at, "Première", "fini")] });
        Assert.True(both.IndexOf("Corrections faites", StringComparison.Ordinal) < both.IndexOf(Title, StringComparison.Ordinal));
    }

    /// <summary>Une action finie après l'audit : ses constats peuvent encore la conseiller, et le document le dit une fois, sans perdre la comparaison.</summary>
    [Theory]
    [InlineData(-60, -30, false)]
    [InlineData(-60, 30, true)]
    [InlineData(30, 60, true)]
    public void An_action_after_the_audit_says_that_the_findings_are_older(int first, int last, bool older)
    {
        const string Note = "Les constats de ce document datent d&#39;avant la dernière action de cette liste.";
        var after = Report(FindingStatus.Ok, "0");
        var input = new HtmlReportInput
        {
            Privacy = NoNames,
            Before = Report(FindingStatus.Improvable, "1"),
            After = after,
            VisitActions = [new(after.CreatedAt.AddMinutes(last), "Deuxième", "fini"), new(after.CreatedAt.AddMinutes(first), "Première", "fini")],
        };

        var html = Words(input);

        Assert.Equal(older ? 2 : 1, html.Split(Note).Length);
        Assert.Contains("Ce qui a changé", html, StringComparison.Ordinal);

        // Déjà dit en tête du document quand rien n'a été relu depuis les corrections.
        Assert.DoesNotContain(Note, Words(input with { NotReadAgain = true }), StringComparison.Ordinal);
    }

    /// <summary>Le dossier d'un autre compte en fin de valeur : son nom est masqué, « Attendu » garde sa ligne.</summary>
    [Fact]
    public void A_masked_folder_leaves_the_expected_value_on_its_line()
    {
        var html = Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Problem, @"1 exclusion : C:\Users\Bob") });

        Assert.Contains(@"\Users\[compte]<br>Attendu : masqué (0)", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Bob", html, StringComparison.Ordinal);
    }

    /// <summary>Sans nouvel audit, l'« après » est encore l'audit d'avant : le rapport le dit et ne compare rien.</summary>
    [Fact]
    public void A_report_without_a_verification_audit_says_so_and_compares_nothing()
    {
        var old = Report(FindingStatus.Improvable, "1");

        var html = Words(new HtmlReportInput { Privacy = NoNames, Before = old, After = old, NotReadAgain = true });

        Assert.Contains("n&#39;a pas pu être relu", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("a pas pu être relu", StringComparison.Ordinal) < html.IndexOf("santé du PC", StringComparison.Ordinal));
        Assert.Contains("Rapport d&#39;audit MAUS", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Ce qui a changé", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Aucun verdict", html, StringComparison.Ordinal);
        Assert.DoesNotContain("avant : ", html, StringComparison.Ordinal);
        Assert.DoesNotContain("a pas pu être relu", Words(new HtmlReportInput { Privacy = NoNames, Before = old, After = old }), StringComparison.Ordinal);
    }

    [Fact]
    public void Several_sessions_each_have_their_part_in_order_with_their_time()
    {
        static JournalSession Session(string id, int hour, string title) => new()
        {
            Id = id,
            CreatedAt = new DateTimeOffset(2026, 9, 25, hour, 0, 0, TimeSpan.Zero),
            Entries = { new JournalEntry { ChangeId = title, ModuleId = "M06", ChangeTitle = title, Key = SettingKey.Registry("HKCU", @"Software\X", title), State = EntryState.Applied } },
        };
        var (first, second) = (Session("s1", 10, "Première"), Session("s2", 11, "Seconde"));

        var html = Words(new HtmlReportInput
        {
            Privacy = NoNames,
            Before = Report(FindingStatus.Improvable, "1"),
            After = Report(FindingStatus.Ok, "0"),
            EarlierSessions = [new(first, [new(new("Première", "Première", ChangeStatus.Applied, "fait"), EffectCheck.Confirmed, "Relue une fois")])],
            Session = second,
            FromCommandLine = true,
        });

        foreach (var session in new[] { first, second })
        {
            Assert.Contains("<h2>Corrections faites · " + session.CreatedAt.ToLocalTime().ToString("g", Maus.Core.Localization.Texts.Culture) + "</h2>", html, StringComparison.Ordinal);
            Assert.Contains("maus --revert " + session.Id, html, StringComparison.Ordinal);
        }

        Assert.Contains("Relue une fois", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("<td>Première</td>", StringComparison.Ordinal) < html.IndexOf("<td>Seconde</td>", StringComparison.Ordinal));

        // Une seule séance : son titre reste simple.
        Assert.Contains("<h2>Corrections faites</h2>", Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0"), Session = second }), StringComparison.Ordinal);
    }

    [Fact]
    public void A_fix_that_wrote_nothing_has_its_line_and_its_reason_but_no_undo()
    {
        static VerifiedOutcome Refused(string id) => new(new(id, "Titre " + id, ChangeStatus.Skipped, "Valeur illisible.", NotAllowed: true), EffectCheck.NotChecked, "Valeur illisible.");
        var empty = new JournalSession { Id = "vide", CreatedAt = DateTimeOffset.Now };
        var mixed = new JournalSession
        {
            Id = "mixte",
            CreatedAt = DateTimeOffset.Now,
            Entries = { new JournalEntry { ChangeId = "faite", ModuleId = "M06", ChangeTitle = "Faite", Key = SettingKey.Registry("HKCU", @"Software\X", "faite"), State = EntryState.Applied } },
        };

        var nothing = Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0"), Session = empty, Outcomes = [Refused("a")] });
        Assert.Contains("<h2>Corrections non faites</h2>", nothing, StringComparison.Ordinal);
        Assert.Contains("<td>Titre a</td><td>Valeur illisible.</td>", nothing, StringComparison.Ordinal);
        Assert.DoesNotContain("Comment annuler", nothing, StringComparison.Ordinal);
        Assert.DoesNotContain("réinstallez-le", nothing, StringComparison.Ordinal);
        Assert.DoesNotContain("--revert", nothing, StringComparison.Ordinal);

        var both = Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0"), Session = mixed, Outcomes = [Refused("b")], FromCommandLine = true });
        Assert.Contains("<td>Faite</td>", both, StringComparison.Ordinal);
        Assert.Contains("<td>Titre b</td><td>Valeur illisible.</td>", both, StringComparison.Ordinal);
        Assert.Contains("maus --revert mixte", both, StringComparison.Ordinal);

        // L'outil en ligne de commande n'est pas livré avec MAUS : le rapport de la fenêtre n'en parle pas.
        var fromTheWindow = Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0"), Session = mixed, EarlierSessions = [new(mixed, [])] });
        Assert.Contains("« Historique »", fromTheWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("--revert", fromTheWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("ligne de commande", fromTheWindow, StringComparison.Ordinal);

        // Rien d'écrit et rien à en dire : aucune partie vide.
        Assert.DoesNotContain("<h2>Corrections", Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0"), Session = empty }), StringComparison.Ordinal);
    }

    /// <summary>Le rapport peut être le seul papier laissé au propriétaire du PC : le chemin jusqu'au bouton, et quoi faire sans MAUS.</summary>
    [Theory]
    [InlineData("fr", "« ", " »")]
    [InlineData("en", "\"", "\"")]
    [InlineData("es", "«", "»")]
    [InlineData("de", "„", "“")]
    [InlineData("pt-BR", "“", "”")]
    public void How_to_undo_names_each_button_in_order_and_says_what_to_do_without_maus(string language, string open, string close)
    {
        const string InMaus = "Dans MAUS : « Plus d'outils » > « Historique » > « Toutes les fonctionnalités », puis « Annuler cette séance » ou, pour une seule correction, ouvrez « Corrections de cette séance », puis « Annuler cette correction ». Si l'un des premiers boutons n'est pas affiché, passez au suivant. L'accord d'un administrateur de ce PC sera demandé.";
        const string WithoutMaus = "Si MAUS n'est plus installé : réinstallez-le (Microsoft Store, ou page de MAUS sur GitHub), puis suivez le même chemin. Il relit le journal de ses corrections, si le dossier {0} n'a pas été supprimé.";
        var session = new JournalSession
        {
            Id = "s",
            CreatedAt = DateTimeOffset.Now,
            Entries = { new JournalEntry { ChangeId = "a", ModuleId = "M06", ChangeTitle = "Faite", Key = SettingKey.Registry("HKCU", @"Software\X", "a"), State = EntryState.Applied } },
        };
        if (language == "fr")
        {
            var html = System.Net.WebUtility.HtmlDecode(Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0"), Session = session }));
            Assert.Contains(InMaus, html, StringComparison.Ordinal);
            Assert.Contains(WithoutMaus.Replace("{0}", @"%ProgramData%\MAUS", StringComparison.Ordinal), html, StringComparison.Ordinal);
        }

        var translations = Maus.Core.Localization.Texts.Load(language);
        var path = language == "fr" ? InMaus : translations[InMaus];
        var previous = -1;
        foreach (var button in (string[])["Plus d'outils", "Historique", "Toutes les fonctionnalités", "Annuler cette séance", "Corrections de cette séance", "Annuler cette correction"])
        {
            var position = path.IndexOf(open + (language == "fr" ? button : translations[button]) + close, StringComparison.Ordinal);
            Assert.True(position > previous, $"{language} : « {button} » absent ou mal placé.");
            previous = position;
        }
    }

    /// <summary>
    /// Le mot d'une étiquette se lit sur son fond teinté à 14 %, posé sur une carte ou, pour « À traiter », sur le fond de la page. Au moins
    /// 4,5 (WCAG 1.4.3, niveau AA). Le papier reprend les couleurs claires, sur du blanc.
    /// </summary>
    [Fact]
    public void Every_status_word_is_readable_in_light_and_dark()
    {
        var html = Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0") });
        Assert.Contains("background:color-mix(in srgb,var(--c) 14%,transparent)", html, StringComparison.Ordinal);
        var themes = System.Text.RegularExpressions.Regex.Matches(html, @":root\{(--bg:[^}]+)\}");
        Assert.Equal(3, themes.Count);
        Assert.Contains("--bg:#fff", themes[2].Value, StringComparison.Ordinal);
        foreach (var theme in themes.Select(m => m.Groups[1].Value))
        {
            // La dernière valeur écrite l'emporte, comme dans une feuille de style.
            Maus.Core.Preferences.Rgb Color(string name)
            {
                var hex = System.Text.RegularExpressions.Regex.Matches(theme, $"--{name}:#([0-9a-f]+)").Last().Groups[1].Value;
                return Maus.Core.Preferences.Rgb.Parse(hex.Length == 3 ? string.Concat(hex.Select(c => $"{c}{c}")) : hex);
            }

            foreach (var (name, behind) in ((string, string)[])[("ok", "card"), ("info", "card"), ("improvable", "card"), ("warning", "card"), ("problem", "card"), ("unknown", "card"), ("warning", "bg"), ("problem", "bg")])
            {
                var (word, back) = (Color(name), Color(behind));
                var contrast = word.ContrastWith(back.Mix(word, 0.14));
                Assert.True(contrast >= 4.5, $"{name} sur {behind} : {contrast:0.00} ({theme})");
            }
        }
    }

    [Fact]
    public void Findings_that_appear_or_disappear_are_listed_like_on_the_comparison_screen()
    {
        static ModuleResult Module(params Finding[] findings) => new("M06", "Interface et effets visuels", findings, TimeSpan.FromSeconds(1));
        var gone = new Finding { Id = "M06.parti", Title = "Constat disparu", Status = FindingStatus.Warning, Current = "avant", Explanation = "e" };
        var added = new Finding { Id = "M06.nouveau", Title = "Constat apparu", Status = FindingStatus.Problem, Current = "après", Explanation = "e" };

        var html = Words(new HtmlReportInput
        {
            Privacy = NoNames,
            Before = Report(FindingStatus.Ok, "0") with { Modules = [Module(gone)] },
            After = Report(FindingStatus.Ok, "0") with { Modules = [Module(added)] },
            Session = new JournalSession { Id = "20260925-120000-abcdef", CreatedAt = DateTimeOffset.Now },
        });

        Assert.Contains("Constat disparu", html, StringComparison.Ordinal);
        Assert.Contains("Constat apparu", html, StringComparison.Ordinal);
        Assert.Contains("Absent de cet audit", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Simple_audit_report_has_no_before_after_sections()
    {
        var html = Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Improvable, "1") });

        Assert.Contains("Rapport d&#39;audit MAUS", html, StringComparison.Ordinal);
        // Le logo est dans la page elle-même : le rapport reste un seul fichier, lisible hors connexion.
        Assert.Contains("<img class=\"logo\" alt=\"MAUS\" src=\"data:image/jpeg;base64,/9j/", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Ce qui a changé", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Corrections faites", html, StringComparison.Ordinal);
    }

    /// <summary>Le contrôle technique donne les résultats des tests : il ne dit pas en même temps qu'ils n'ont pas été lancés.</summary>
    [Fact]
    public void The_technical_check_does_not_say_that_no_test_was_run()
    {
        var notice = new Finding { Id = Maus.Core.Modules.M11Health.HardwareHealthModule.TestsNoticeId, Title = "Tests actifs : dans l'Atelier", Status = FindingStatus.Info, Current = "non lancé (audit seul)", Explanation = "e" };
        var disk = new Finding { Id = "M11.trim", Title = "TRIM", Status = FindingStatus.Ok, Explanation = "e" };
        var report = Report(FindingStatus.Ok, "0") with { Modules = [new("M11", "Santé du matériel", [disk, notice], TimeSpan.FromSeconds(1))] };

        Assert.Contains("non lancé (audit seul)", Words(new HtmlReportInput { Privacy = NoNames, After = report }), StringComparison.Ordinal);

        var check = Words(new HtmlReportInput { Privacy = NoNames, After = report, TestLines = ["Processeur : stable"] });
        Assert.Contains("Processeur : stable", check, StringComparison.Ordinal);
        Assert.Contains("TRIM", check, StringComparison.Ordinal);
        Assert.DoesNotContain("non lancé", check, StringComparison.Ordinal);
    }

    /// <summary>Le contrôle technique dit aussi ce qui a été corrigé ; le constat « tests non lancés » retiré n'est pas un changement du PC.</summary>
    [Fact]
    public void The_technical_check_also_gives_the_fixes_and_what_they_changed()
    {
        var notice = new Finding { Id = Maus.Core.Modules.M11Health.HardwareHealthModule.TestsNoticeId, Title = "Tests actifs : dans l'Atelier", Status = FindingStatus.Info, Current = "non lancé (audit seul)", Explanation = "e" };
        AuditReport With(FindingStatus taskView, string current) => Report(taskView, current) is var report
            ? report with { Modules = [.. report.Modules, new("M11", "Santé du matériel", [notice], TimeSpan.FromSeconds(1))] }
            : null!;
        var session = new JournalSession
        {
            Id = "s1",
            CreatedAt = DateTimeOffset.Now,
            Entries = { new JournalEntry { ChangeId = "M06.taskview", ModuleId = "M06", ChangeTitle = "Masquer le bouton", Key = SettingKey.Registry("HKCU", @"Software\X", "a"), State = EntryState.Applied } },
        };

        var html = Words(new HtmlReportInput
        {
            Privacy = NoNames,
            Before = With(FindingStatus.Improvable, "1"),
            After = With(FindingStatus.Ok, "0"),
            Session = session,
            TestLines = ["Processeur : stable"],
        });

        Assert.Contains("<h1>Contrôle technique du PC</h1>", html, StringComparison.Ordinal);
        Assert.Contains("Processeur : stable", html, StringComparison.Ordinal);
        Assert.Contains("<td>Masquer le bouton</td>", html, StringComparison.Ordinal);
        Assert.Contains("Ce qui a changé", html, StringComparison.Ordinal);
        Assert.Contains("<td>Bouton Vue des tâches</td>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Tests actifs", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Absent de cet audit", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_technical_check_says_when_the_tests_were_made()
    {
        var at = new DateTimeOffset(2026, 9, 25, 9, 30, 0, TimeSpan.Zero);
        var check = new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0"), TestLines = ["Processeur : stable"] };

        Assert.Contains("<p class=\"was\">Tests faits le " + at.ToLocalTime().ToString("g", Maus.Core.Localization.Texts.Culture) + ".</p>", Words(check with { TestsAt = at }), StringComparison.Ordinal);
        Assert.DoesNotContain("Tests faits le", Words(check), StringComparison.Ordinal);
        Assert.DoesNotContain("Tests faits le", Words(check with { TestLines = [], TestsAt = at }), StringComparison.Ordinal);
    }

    [Fact]
    public void Partial_score_is_announced_next_to_the_score()
    {
        var report = Report(FindingStatus.Ok, "0");
        report = report with { Modules = [.. report.Modules, new ModuleResult("M03", "Mises à jour Windows", [], TimeSpan.FromSeconds(180), "Délai dépassé (180 s).")] };

        var html = Words(new HtmlReportInput { Privacy = NoNames, After = report });

        Assert.Contains("<p class=\"err\">Score partiel : 1 module n&#39;a pas pu être vérifié (Mises à jour Windows).", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Score partiel", Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0") }), StringComparison.Ordinal);
    }

    [Fact]
    public void Unread_controls_of_an_audit_with_rights_are_said_under_the_score()
    {
        var html = Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Unknown, "?") });

        Assert.Contains("<p class=\"was\">1 contrôle non lu ne compte pas dans ce score.</p>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("non lu ne compte", Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0") }), StringComparison.Ordinal);
    }

    [Fact]
    public void Report_masks_the_user_name_and_pc_name_in_every_text()
    {
        // Exemple réel : une exclusion Defender trop large recopiée dans « Constaté ».
        var report = Report(FindingStatus.Improvable, @"C:\Users\Jean\Downloads ; poste BUREAU-42");

        var html = Words(new HtmlReportInput { After = report, Privacy = new PrivacyFilter("Jean", "BUREAU-42", @"C:\Users\Jean") });

        Assert.DoesNotContain("Jean", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"%USERPROFILE%\Downloads", html, StringComparison.Ordinal);
        Assert.Contains("[nom-du-pc]", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_wanted_finding_says_what_it_was_and_the_score_says_it_does_not_count()
    {
        var report = Report(FindingStatus.Ok, "0") with
        {
            Modules =
            [
                new ModuleResult("M04", "Protection",
                    [new Finding { Id = "M04.a", Title = "Réglage choisi", Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Problem, Explanation = "e" }], TimeSpan.Zero),
            ],
        };

        var html = Words(new HtmlReportInput { Privacy = NoNames, After = report });

        Assert.Contains("<span class=\"tag\">Voulu (était : Problème)</span>", html, StringComparison.Ordinal);
        Assert.Contains("<p class=\"was\">1 constat marqué « voulu » ne compte pas dans ce score.</p>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("À traiter", html, StringComparison.Ordinal);
        Assert.DoesNotContain("ne compte pas dans ce score", Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0") }), StringComparison.Ordinal);
    }

    /// <summary>Un changement que la personne a marqué « voulu » reste montré, et le rapport dit que c'est son choix.</summary>
    [Fact]
    public void A_change_marked_as_wanted_says_so_in_the_table()
    {
        const string Mark = "Marqué « voulu » par vous.";
        AuditReport With(FindingStatus status, FindingStatus? wantedFrom) => Report(FindingStatus.Ok, "0") with
        {
            Modules = [new ModuleResult("M04", "Protection", [new Finding { Id = "M04.a", Title = "Réglage choisi", Status = status, AcknowledgedFrom = wantedFrom, Explanation = "e" }], TimeSpan.Zero)],
        };

        string Changes(AuditReport before, AuditReport after)
        {
            var html = Words(new HtmlReportInput { Privacy = NoNames, Before = before, After = after });
            var start = html.IndexOf("Ce qui a changé", StringComparison.Ordinal);
            return html[start..html.IndexOf("</section>", start, StringComparison.Ordinal)];
        }

        var good = With(FindingStatus.Ok, null);
        var worse = With(FindingStatus.Problem, null);
        var wanted = With(FindingStatus.Info, FindingStatus.Problem);

        Assert.Contains("<td>Réglage choisi " + Mark + "</td>", Changes(good, wanted), StringComparison.Ordinal);
        Assert.Contains("<td>Réglage choisi</td>", Changes(good, worse), StringComparison.Ordinal);
        Assert.DoesNotContain(Mark, Changes(wanted, good), StringComparison.Ordinal);
    }

    [Fact]
    public void The_header_gives_the_memory_and_never_the_model_of_the_pc()
    {
        var report = Report(FindingStatus.Ok, "0") with
        {
            Modules =
            [
                new ModuleResult("M08", "BIOS", [new Finding { Id = "M08.board", Title = "PC", Status = FindingStatus.Info, Current = "Modèle d'essai", Explanation = "e" }], TimeSpan.Zero),
                new ModuleResult("M10", "Mémoire", [new Finding { Id = "M10.capacity", Title = "Quantité", Status = FindingStatus.Info, Current = "16 Go au total", Explanation = "e" }], TimeSpan.Zero),
            ],
        };

        var html = Words(new HtmlReportInput { Privacy = NoNames, After = report });

        var header = html[..html.IndexOf("En résumé", StringComparison.Ordinal)];
        Assert.Contains("<p>Mémoire : 16 Go au total</p>", header, StringComparison.Ordinal);
        Assert.DoesNotContain("Modèle d&#39;essai", header, StringComparison.Ordinal);
        Assert.DoesNotContain("Numéro-secret-123", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_value_found_and_the_expected_one_each_have_their_line()
    {
        var found = new Finding { Id = "M12.x", Title = "Titre", Status = FindingStatus.Warning, Current = "2 tâches <a>", Expected = "aucune tâche", Explanation = "e" };
        string Html(Finding finding) => Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0") with { Modules = [new ModuleResult("M12", "Démarrage", [finding], TimeSpan.Zero)] } });

        Assert.Contains("<div class=\"val\">Constaté : 2 tâches &lt;a&gt;<br>Attendu : aucune tâche</div>", Html(found), StringComparison.Ordinal);
        Assert.Contains("<div class=\"val\">Constaté : 2 tâches &lt;a&gt;</div>", Html(found with { Expected = null }), StringComparison.Ordinal);
    }

    [Fact]
    public void What_needs_attention_comes_first_red_then_orange_once_per_subject()
    {
        static Finding Found(string id, FindingStatus status) => new()
        {
            Id = id, Title = "Titre " + id, Status = status, Current = "Valeur " + id, Advice = "Conseil " + id, Callout = "Avant " + id, Explanation = "e",
        };
        var report = Report(FindingStatus.Ok, "0") with
        {
            Modules =
            [
                new ModuleResult("M01", "Sécurité", [Found("M01.secure-boot", FindingStatus.Warning), Found("M01.bleu", FindingStatus.Improvable)], TimeSpan.Zero),
                new ModuleResult("M08", "BIOS", [Found("M08.secure-boot", FindingStatus.Problem), Found("M08.orange", FindingStatus.Warning)], TimeSpan.Zero),
            ],
        };

        var html = Words(new HtmlReportInput { Privacy = NoNames, After = report });

        var start = html.IndexOf("<h2>À traiter</h2>", StringComparison.Ordinal);
        Assert.True(start > html.IndexOf("En résumé", StringComparison.Ordinal));
        var todo = html[start..html.IndexOf("Constats détaillés", StringComparison.Ordinal)];
        var red = todo.IndexOf("Titre M08.secure-boot", StringComparison.Ordinal);
        Assert.True(red > 0 && red < todo.IndexOf("Titre M08.orange", StringComparison.Ordinal));
        Assert.Contains("Constaté : Valeur M08.orange", todo, StringComparison.Ordinal);
        Assert.Contains("→ Conseil M08.orange", todo, StringComparison.Ordinal);
        Assert.Contains("Avant M08.orange", todo, StringComparison.Ordinal);
        Assert.DoesNotContain("M01.secure-boot", todo, StringComparison.Ordinal);
        Assert.DoesNotContain("M01.bleu", todo, StringComparison.Ordinal);
    }

    [Fact]
    public void What_needs_attention_shows_a_subject_of_several_groups_only_once()
    {
        static Finding Found(string id, FindingStatus status) => new() { Id = id, Title = "Titre " + id, Status = status, Explanation = "e" };
        var report = Report(FindingStatus.Ok, "0") with
        {
            Modules =
            [
                new ModuleResult("M01", "Sécurité", [Found("M01.wu-auto-update", FindingStatus.Problem)], TimeSpan.Zero),
                new ModuleResult("M03", "Mises à jour", [Found("M03.automatic-updates", FindingStatus.Warning)], TimeSpan.Zero),
            ],
        };

        var html = Words(new HtmlReportInput { Privacy = NoNames, After = report });

        var todo = html[html.IndexOf("<h2>À traiter</h2>", StringComparison.Ordinal)..html.IndexOf("Constats détaillés", StringComparison.Ordinal)];
        Assert.Contains("Titre M01.wu-auto-update", todo, StringComparison.Ordinal);
        Assert.DoesNotContain("M03.automatic-updates", todo, StringComparison.Ordinal);
        Assert.Equal("M01.wu-auto-update", Assert.Single(HealthScore.Explain(report.Modules).Lines).FindingId);
    }

    /// <summary>Les nombres en tête du rapport disent la même chose que la liste « À traiter », juste dessous ; chaque contrôle non lu compte.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void The_counts_on_top_count_a_subject_once_like_the_list_below(bool ownCause, int red)
    {
        static Finding Found(string id, FindingStatus status) => new() { Id = id, Title = "Titre " + id, Status = status, Explanation = "e" };
        var report = Report(FindingStatus.Ok, "0") with
        {
            Modules =
            [
                new ModuleResult("M01", "Sécurité", [Found("M01.wu-auto-update", FindingStatus.Problem), Found("M01.secure-boot", FindingStatus.Unknown)], TimeSpan.Zero),
                new ModuleResult("M02", "Santé de Windows", [Found("M02.disk-space", FindingStatus.Warning)], TimeSpan.Zero),
                new ModuleResult("M03", "Mises à jour", [Found("M03.automatic-updates", FindingStatus.Problem) with { HasOwnCause = ownCause }], TimeSpan.Zero),
                new ModuleResult("M08", "BIOS", [Found("M08.secure-boot", FindingStatus.Unknown)], TimeSpan.Zero),
                new ModuleResult("M11", "Matériel", [Found("M11.free-space", FindingStatus.Warning)], TimeSpan.Zero),
            ],
        };

        var html = Words(new HtmlReportInput { Privacy = NoNames, Before = report, After = report });

        string Card(FindingStatus status, int count) => $"<div class=\"n\">{count}</div><div>{Labels.Of(status)}</div><div class=\"was\">avant : {count}</div>";
        Assert.Contains(Card(FindingStatus.Problem, red), html, StringComparison.Ordinal);
        Assert.Contains(Card(FindingStatus.Warning, 1), html, StringComparison.Ordinal);
        Assert.Contains(Card(FindingStatus.Unknown, 2), html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_footer_asks_to_read_the_report_before_sending_it()
    {
        var html = Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0") });

        Assert.Contains("un nom donné à un appareil peut rester : relisez avant d&#39;envoyer.", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_score_fills_a_ring_and_each_module_shows_its_counts()
    {
        var html = Words(new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Problem, "0") });

        Assert.Matches(@"<div class=""ring s-\w+"" style=""--p:\d+""><span><b>\d+</b>/100</span></div>", html);

        // Le mot est écrit, pas seulement la couleur ; et chaque constat est un titre, pour passer de l'un à l'autre avec un lecteur d'écran.
        Assert.Contains("<span class=\"counts\"><span class=\"tag s-problem\">Problème : 1</span></span>", html, StringComparison.Ordinal);
        Assert.Contains("<h3 class=\"t\">Bouton Vue des tâches</h3>", html, StringComparison.Ordinal);
    }

    /// <summary>L'audit d'avant tel que MAUS l'a gardé : la même version, à la même heure.</summary>
    private static AuditSnapshot Kept(AuditReport report) => AuditSnapshot.From(report.Modules, string.Empty, report.CreatedAt) with { MausVersion = report.MausVersion };

    /// <summary>MAUS rouvert après un redémarrage : le résumé gardé donne les mêmes comptes, le même score d'avant et les mêmes changements d'état.</summary>
    [Fact]
    public void The_kept_audit_compares_like_the_audit_before()
    {
        var before = Report(FindingStatus.Problem, "1");
        before = before with
        {
            Modules =
            [
                .. before.Modules,
                new ModuleResult("M08", "BIOS",
                [
                    new Finding { Id = "M08.secure-boot", Title = "Secure Boot", Status = FindingStatus.Warning, Explanation = "e" },
                    new Finding { Id = "M08.tpm", Title = "TPM", Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Problem, Explanation = "e" },
                ], TimeSpan.Zero),
                new ModuleResult("M01", "Modifications risquées", [new Finding { Id = "M01.secure-boot", Title = "Secure Boot", Status = FindingStatus.Warning, Explanation = "e" }], TimeSpan.Zero),
            ],
        };
        var input = new HtmlReportInput { Privacy = NoNames, After = before with { Modules = [Report(FindingStatus.Ok, "0").Modules[0], .. before.Modules.Skip(1)] } };

        static List<string> Was(string html) => [.. System.Text.RegularExpressions.Regex.Matches(html, "avant : [^<]+").Select(m => m.Value)];
        var live = Words(input with { Before = before });
        var kept = Words(input with { BeforeSnapshot = System.Text.Json.JsonSerializer.Deserialize<AuditSnapshot>(System.Text.Json.JsonSerializer.Serialize(Kept(before))) });

        Assert.Equal([$"avant : {HealthScore.Compute(before.Modules)}/100", "avant : 1", "avant : 1", "avant : 0", "avant : 0"], Was(live));
        Assert.Equal(Was(live), Was(kept));
        Assert.Contains("Rapport avant/après MAUS", kept, StringComparison.Ordinal);
        Assert.Contains("<td>Bouton Vue des tâches</td><td><span class=\"tag s-problem\">", kept, StringComparison.Ordinal);

        // Audit de vérification manqué : le résumé gardé ne se compare pas plus que l'audit.
        Assert.Empty(Was(Words(input with { BeforeSnapshot = Kept(before), NotReadAgain = true })));
    }

    /// <summary>
    /// Un module vérifié dans un seul des deux audits manque au compte de l'autre : aucun « avant : N ». Un contrôle seul non lu, ou un module
    /// décoché dans les deux, ne les retire pas.
    /// </summary>
    [Fact]
    public void The_counts_before_are_only_shown_between_two_audits_that_read_the_same_modules()
    {
        var full = Report(FindingStatus.Problem, "1");
        var partial = full with { Modules = [new ModuleResult("M06", "Interface et effets visuels", [], TimeSpan.Zero, "Délai dépassé (180 s).")] };
        var oneUnread = full with { Modules = [.. full.Modules, new ModuleResult("M08", "BIOS", [new Finding { Id = "M08.tpm", Title = "TPM", Status = FindingStatus.Unknown, Explanation = "e" }], TimeSpan.Zero)] };
        static int Was(HtmlReportInput input) => System.Text.RegularExpressions.Regex.Count(Words(input), "avant : [0-9]+<");
        HtmlReportInput Input(AuditReport before, AuditReport after) => new() { Privacy = NoNames, Before = before, After = after };

        Assert.Equal(4, Was(Input(full, full)));
        Assert.Equal(4, Was(Input(full, oneUnread)));
        Assert.Equal(0, Was(Input(full, partial)));
        Assert.Equal(0, Was(Input(partial, full)));
        Assert.Equal(0, Was(new() { Privacy = NoNames, BeforeSnapshot = Kept(partial), After = full }));
        Assert.Contains("Ce qui a changé", Words(Input(full, partial)), StringComparison.Ordinal);

        AuditReport Unchosen(string id) => full with { Modules = [.. oneUnread.Modules.Where(m => m.ModuleId != id), new ModuleResult(id, "m", [], TimeSpan.Zero, "Module non choisi pour cet audit.", NotChosen: true)] };
        Assert.Equal(4, Was(Input(Unchosen("M03"), Unchosen("M03"))));
        Assert.Equal(4, Was(new() { Privacy = NoNames, BeforeSnapshot = Kept(Unchosen("M03")), After = Unchosen("M03") }));
        Assert.Equal(0, Was(Input(Unchosen("M06"), Unchosen("M08"))));
        Assert.Equal(0, Was(Input(oneUnread, Unchosen("M08"))));
    }

    /// <summary>« Ce qui a changé » ne compte pas un verdict qui suit un choix fait dans MAUS entre les deux audits.</summary>
    [Fact]
    public void A_choice_made_between_the_two_audits_is_not_a_change_of_the_pc()
    {
        AuditReport With(FindingStatus status, int? profile) => AuditReport.Create(
            TestContext.Create().WithPreferences(Maus.Core.Preferences.UserPreferences.Default with { GameBarProfile = profile }),
            [new ModuleResult("M07", "Xbox Game Bar", [new Finding { Id = "M07.captures", Title = "Captures de jeu", Status = status, Explanation = "e" }], TimeSpan.Zero)]);
        string Html(int? before) => Words(new HtmlReportInput { Privacy = NoNames, Before = With(FindingStatus.Info, before), After = With(FindingStatus.Improvable, 1) });

        // Le compte des optimisations n'est plus le même : la page le dit, au lieu d'écrire qu'aucun verdict n'a changé.
        Assert.Contains("Aucun changement relevé sur le PC.", Html(null), StringComparison.Ordinal);
        Assert.DoesNotContain("Aucun verdict n&#39;a changé", Html(null), StringComparison.Ordinal);
        Assert.Contains("<td>Captures de jeu</td>", Html(1), StringComparison.Ordinal);

        // Le score a suivi ce choix : celui d'avant ne s'écrit pas dessous.
        const string Ring = "/100</span></div><div class=\"was\">avant : ";
        Assert.DoesNotContain(Ring, Html(null), StringComparison.Ordinal);
        Assert.Contains(Ring, Html(1), StringComparison.Ordinal);

        // Un choix différent qui ne change aucun verdict : la phrase habituelle.
        var same = Words(new HtmlReportInput { Privacy = NoNames, Before = With(FindingStatus.Ok, null), After = With(FindingStatus.Ok, 1) });
        Assert.Contains("Aucun verdict n&#39;a changé", same, StringComparison.Ordinal);
        Assert.Contains(Ring, same, StringComparison.Ordinal);
    }

    /// <summary>Un refus de pilote que Windows ne montre plus n'est pas dit réglé, mais la page ne dit pas non plus que rien n'a changé.</summary>
    [Fact]
    public void A_driver_refusal_that_is_no_longer_seen_is_named()
    {
        AuditReport With(FindingStatus status) => Report(FindingStatus.Ok, "0") with
        {
            Modules = [new ModuleResult("M17", "Pilotes", [new Finding { Id = "M17.driver-policy", Title = "Pilotes refusés par Windows", Status = status, Explanation = "e" }], TimeSpan.Zero)],
        };

        var html = System.Net.WebUtility.HtmlDecode(Words(new HtmlReportInput { Privacy = NoNames, Before = With(FindingStatus.Warning), After = With(FindingStatus.Info) }));

        Assert.Contains("Aucun autre verdict n'a changé entre les deux audits. « Pilotes refusés par Windows » a changé d'état", html, StringComparison.Ordinal);
    }

    /// <summary>Deux scores qui ne mesurent pas la même chose ne se mettent pas l'un sous l'autre ; sans audit d'avant, la page ne change pas.</summary>
    [Theory]
    [InlineData("rien", true)]
    [InlineData("sans droits", false)]
    [InlineData("partiel", false)]
    [InlineData("contrôle non lu", false)]
    [InlineData("marque posée", false)]
    [InlineData("autre version", false)]
    public void The_score_before_is_under_the_ring_only_when_both_scores_compare(string difference, bool shown)
    {
        const string Ring = "/100</span></div><div class=\"was\">avant : ";
        var before = Report(FindingStatus.Problem, "1");
        AuditReport With(Finding finding) => before with { Modules = [.. before.Modules, new ModuleResult("M08", "BIOS", [finding], TimeSpan.Zero)] };
        var unread = new Finding { Id = "M08.tpm", Title = "TPM", Status = FindingStatus.Unknown, Explanation = "e" };
        before = difference switch
        {
            "sans droits" => before with { IsElevated = false },
            "partiel" => before with { Modules = [.. before.Modules, new ModuleResult("M03", "Mises à jour Windows", [], TimeSpan.Zero, "Délai dépassé (180 s).")] },
            "contrôle non lu" => With(unread),
            "marque posée" => With(unread with { Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Problem }),
            "autre version" => before with { MausVersion = "0.1.0" },
            _ => before,
        };
        var input = new HtmlReportInput { Privacy = NoNames, After = Report(FindingStatus.Ok, "0") };

        Assert.Equal(shown, Words(input with { Before = before }).Contains(Ring, StringComparison.Ordinal));
        Assert.DoesNotContain("avant : ", Words(input), StringComparison.Ordinal);
        Assert.DoesNotContain("text-align:center\">", Words(input), StringComparison.Ordinal);
        Assert.Contains("/100</span></div><div class=\"verdict\">", Words(input), StringComparison.Ordinal);
    }
}
