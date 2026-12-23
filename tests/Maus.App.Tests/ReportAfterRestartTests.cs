using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Fixes;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using Maus.Tests;

namespace Maus.App.Tests;

/// <summary>
/// Une correction demande un redémarrage : MAUS se ferme, se rouvre, et le rapport garde les corrections du jour et la comparaison avec l'audit
/// d'avant elles. Il peut être remis à quelqu'un d'autre : rien d'un autre compte n'y entre, et ce qui ne se compare pas n'y est pas comparé.
/// </summary>
public sealed class ReportAfterRestartTests
{
    private const string ScoreBefore = "/100</span></div><div class=\"was\">avant : ";

    private static readonly string Me = SessionUser.Sid()!;

    /// <summary>Un moment d'aujourd'hui, déjà passé : 0 est minuit, 1 est maintenant. Juste aussi pour un essai lancé juste après minuit.</summary>
    private static DateTimeOffset Today(double part)
    {
        var now = DateTimeOffset.Now;
        return new DateTimeOffset(now.LocalDateTime.Date).Add((now - new DateTimeOffset(now.LocalDateTime.Date)) * part);
    }

    private static ModuleResult Module(FindingStatus broken) => new("M06", "Effets visuels",
        [TestBench.Finding("M06.panne", broken), TestBench.Finding("M06.mieux", FindingStatus.Improvable)], TimeSpan.Zero);

    /// <summary>L'audit d'avant les corrections, tel que MAUS l'a gardé : un constat rouge.</summary>
    private static AuditSnapshot Before(double part = 0.2) => AuditSnapshot.From([Module(FindingStatus.Problem)], "26200.1000", Today(part));

    private static JournalSession Session(string id, double part, string change, string? account) => new()
    {
        Id = id,
        CreatedAt = Today(part),
        UserSid = account,
        Entries =
        {
            new JournalEntry
            {
                ChangeId = change,
                ModuleId = "M06",
                ChangeTitle = "Corriger " + change,
                Key = TestBench.Key(change),
                Before = SettingValue.Dword(1),
                After = SettingValue.Dword(0),
                State = EntryState.Applied,
                AppliedAt = Today(part),
                EffectNote = "Écrit, mais sans effet ici.",
            },
        },
    };

    /// <summary>MAUS vient d'être rouvert : la correction du constat rouge est au journal, l'audit d'avant est gardé, et le PC est réparé.</summary>
    private static TestBench Reopened(params AuditSnapshot[] kept)
    {
        var bench = new TestBench(kept);
        bench.Results.Add(Module(FindingStatus.Ok));
        bench.Plan.Add(TestBench.Change("M06.mieux"));
        bench.Sessions.Add(Session("matin", 0.5, "M06.panne", Me));
        bench.ReportPath = Path.Combine(bench.Folder, "rapport.html");
        bench.Fake.Answers["ApplyAsync"] = _ =>
        {
            var session = Session("maintenant", 1, "M06.mieux", Me);
            bench.Sessions.Insert(0, session);
            return new ApplyResult(session, [new ChangeOutcome("M06.mieux", "Corriger M06.mieux", ChangeStatus.Applied, "fait")], null);
        };
        return bench;
    }

    private static async Task<string> SaveAsync(TestBench bench)
    {
        bench.ViewModel.SaveReportCommand.Execute(null);
        await UntilAsync(() => bench.ViewModel.SaveReportCommand.CanExecute(null));
        return await TestBench.ReportWordsAsync(bench.ReportPath!);
    }

    [Fact]
    public void The_fixes_made_before_the_restart_are_in_the_report_and_compared_with_the_audit_before_them() => UiThread.Run(async () =>
    {
        using var bench = Reopened(Before());
        await bench.ViewModel.RunAuditAsync();

        var html = await SaveAsync(bench);

        Assert.Contains("Rapport avant/après MAUS", html, StringComparison.Ordinal);
        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>Titre de M06.panne</td>", html, StringComparison.Ordinal);
        Assert.Contains(ScoreBefore + Before().Score + "/100</div>", html, StringComparison.Ordinal);

        // Ce que MAUS avait noté de l'effet de cette correction reste dit.
        Assert.Contains("Écrit, mais sans effet ici.", html, StringComparison.Ordinal);
        Assert.Contains("Comment annuler", html, StringComparison.Ordinal);
        Assert.StartsWith("Rapport enregistré", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("manquent peut-être", bench.ViewModel.StatusText, StringComparison.Ordinal);
    });

    [Fact]
    public void A_fix_before_the_restart_and_one_after_are_both_there_in_order() => UiThread.Run(async () =>
    {
        using var bench = Reopened(Before());
        await bench.ViewModel.RunAuditAsync();
        await bench.ViewModel.ApplyAsync();

        var html = await SaveAsync(bench);

        var first = html.IndexOf("<td>Corriger M06.panne</td>", StringComparison.Ordinal);
        var second = html.IndexOf("<td>Corriger M06.mieux</td>", StringComparison.Ordinal);
        Assert.True(first > 0 && second > first, "Les deux corrections doivent être dans le rapport, dans l'ordre.");
        Assert.Equal(first, html.LastIndexOf("<td>Corriger M06.panne</td>", StringComparison.Ordinal));
        Assert.Equal(second, html.LastIndexOf("<td>Corriger M06.mieux</td>", StringComparison.Ordinal));

        // Comparé à l'audit d'avant la première : celui de cette fenêtre a déjà la première correction.
        Assert.Contains("<td>Titre de M06.panne</td>", html, StringComparison.Ordinal);
    });

    /// <summary>Le journal est commun au PC : ni la séance d'un autre compte, ni celle dont le compte n'est pas connu, ni celle d'un autre jour.</summary>
    [Theory]
    [InlineData("S-1-5-21-1-9999", 0)]
    [InlineData(null, 0)]
    [InlineData("moi", -1)]
    public void Only_the_fixes_of_the_day_made_by_this_account_are_added(string? account, int days) => UiThread.Run(async () =>
    {
        using var bench = Reopened(Before());
        var session = Session("ailleurs", 0.4, "M06.ailleurs", account == "moi" ? Me : account);
        bench.Sessions.Add(new JournalSession { Id = session.Id, CreatedAt = session.CreatedAt.AddDays(days), UserSid = session.UserSid, Entries = session.Entries });
        await bench.ViewModel.RunAuditAsync();

        var html = await SaveAsync(bench);

        Assert.DoesNotContain("M06.ailleurs", html, StringComparison.Ordinal);
        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
    });

    /// <summary>Les corrections y sont, mais sans audit d'avant qui se compare vraiment, il n'y a pas de comparaison.</summary>
    [Theory]
    [InlineData("aucun")]
    [InlineData("la veille")]
    [InlineData("après la correction")]
    [InlineData("de la semaine")]
    [InlineData("partiel")]
    [InlineData("autre compte")]
    [InlineData("autre version")]
    public void Without_a_full_audit_of_the_same_day_nothing_is_compared(string kept) => UiThread.Run(async () =>
    {
        var before = Before();
        AuditSnapshot[] found = kept switch
        {
            "la veille" => [before with { At = before.At.AddDays(-1) }],
            "après la correction" => [Before(0.7)],
            "de la semaine" => [before with { Weekly = true }],
            "partiel" => [before with { IsPartial = true }],
            "autre compte" => [before with { OtherAccount = true }],
            "autre version" => [before with { MausVersion = "0.0.1" }],
            _ => [],
        };
        using var bench = Reopened(found);
        await bench.ViewModel.RunAuditAsync();

        var html = await SaveAsync(bench);

        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
        Assert.Contains("Rapport d&#39;audit MAUS", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Ce qui a changé", html, StringComparison.Ordinal);
        Assert.DoesNotContain("avant : ", html, StringComparison.Ordinal);
    });

    /// <summary>Après le redémarrage, le premier test se fait sans droits : rien n'est demandé à Windows, et la réponse dit ce qui manque peut-être.</summary>
    [Fact]
    public void An_audit_without_rights_says_that_fixes_may_be_missing_and_asks_nothing() => UiThread.Run(async () =>
    {
        using var bench = Reopened(Before());
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Calls.Clear();

        var html = await SaveAsync(bench);

        Assert.Empty(bench.Fake.Calls);
        Assert.DoesNotContain("Corriger M06.panne", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Ce qui a changé", html, StringComparison.Ordinal);
        Assert.StartsWith("Rapport enregistré", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains("Des corrections faites aujourd'hui manquent peut-être", bench.ViewModel.StatusText, StringComparison.Ordinal);

        // Aucun audit complet aujourd'hui : rien ne laisse penser à des corrections.
        using var quiet = Reopened();
        quiet.Snapshot = bench.Snapshot;
        await quiet.ViewModel.RunAuditAsync();
        await SaveAsync(quiet);
        Assert.DoesNotContain("manquent peut-être", quiet.ViewModel.StatusText, StringComparison.Ordinal);
    });

    /// <summary>Un journal illisible ne passe pas pour un journal vide.</summary>
    [Fact]
    public void An_unreadable_journal_is_said_with_the_report() => UiThread.Run(async () =>
    {
        using var bench = Reopened(Before());
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("occupé");
        await bench.ViewModel.RunAuditAsync();

        await SaveAsync(bench);

        Assert.StartsWith("Rapport enregistré", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains("Le journal des corrections n'a pas pu être lu", bench.ViewModel.StatusText, StringComparison.Ordinal);
    });

    /// <summary>La réponse invite à réessayer : l'enregistrement suivant relit le journal, sans nouvel audit.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Saving_again_reads_a_journal_that_was_not_fully_read(bool partly) => UiThread.Run(async () =>
    {
        using var bench = Reopened(Before());
        var busy = true;
        bench.Fake.Answers["BrowseJournalAsync"] = _ => !busy ? new JournalListing(bench.Sessions, 0) : partly ? new JournalListing([], 1) : new IOException("occupé");
        await bench.ViewModel.RunAuditAsync();
        Assert.DoesNotContain("Corriger M06.panne", await SaveAsync(bench), StringComparison.Ordinal);
        Assert.Contains("pas pu être lu", bench.ViewModel.StatusText, StringComparison.Ordinal);

        busy = false;
        var html = await SaveAsync(bench);

        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
        Assert.Contains("Ce qui a changé", html, StringComparison.Ordinal);
        Assert.DoesNotContain("pas pu être lu", bench.ViewModel.StatusText, StringComparison.Ordinal);
    });

    /// <summary>Une séance illisible est peut-être plus ancienne que celles lues : l'audit d'avant la première n'est pas connu, rien n'est comparé.</summary>
    [Fact]
    public void A_partly_read_journal_gives_its_fixes_without_comparison() => UiThread.Run(async () =>
    {
        using var bench = Reopened(Before());
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing(bench.Sessions, 1);
        await bench.ViewModel.RunAuditAsync();

        var html = await SaveAsync(bench);

        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Ce qui a changé", html, StringComparison.Ordinal);
        Assert.DoesNotContain("avant : ", html, StringComparison.Ordinal);
        Assert.Contains("n'ont pas pu être lues", bench.ViewModel.StatusText, StringComparison.Ordinal);
    });

    /// <summary>Droits refermés ensuite : ce qui n'a pas pu être lu est peut-être une correction ; un journal lu en entier et vide n'en cache pas.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_audit_without_rights_does_not_take_an_unread_journal_for_an_empty_one(bool unreadable) => UiThread.Run(async () =>
    {
        using var bench = Reopened(Before());
        bench.Sessions.Clear();
        if (unreadable)
        {
            bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("occupé");
        }

        await bench.ViewModel.RunAuditAsync();
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        await bench.ViewModel.RunAuditAsync();

        await SaveAsync(bench);

        Assert.Equal(unreadable, bench.ViewModel.StatusText.Contains("Des corrections faites aujourd'hui manquent peut-être", StringComparison.Ordinal));
    });

    /// <summary>L'ancien réglage est revenu après le redémarrage : le rapport le dit comme l'Historique, sans écrire « Appliqué » seul.</summary>
    [Fact]
    public void A_fix_that_is_no_longer_in_place_is_said_so() => UiThread.Run(async () =>
    {
        using var bench = Reopened(Before());
        bench.Results[0] = Module(FindingStatus.Problem);
        bench.Plan.Add(TestBench.Change("M06.panne"));
        await bench.ViewModel.RunAuditAsync();
        Assert.Contains("n'est plus en place", bench.ViewModel.Sessions[0].Header, StringComparison.Ordinal);

        var html = System.Net.WebUtility.HtmlDecode(await SaveAsync(bench));

        Assert.Contains("<td>Corriger M06.panne</td><td>Appliquée, mais le contrôle du ", html, StringComparison.Ordinal);
        Assert.Contains("ne la voit pas en place", html, StringComparison.Ordinal);
        Assert.Contains("Noté au moment de la correction : Écrit, mais sans effet ici.", html, StringComparison.Ordinal);
    });

    /// <summary>La personne l'a défaite elle-même depuis une autre séance : ni Windows ni un programme n'y sont pour rien.</summary>
    [Fact]
    public void A_fix_undone_from_another_session_is_said_undone() => UiThread.Run(async () =>
    {
        using var bench = Reopened(Before());
        bench.Results[0] = Module(FindingStatus.Problem);
        bench.Plan.Add(TestBench.Change("M06.panne"));
        var again = Session("encore", 0.6, "M06.panne", Me);
        again.Entries[0].State = EntryState.Reverted;
        again.Entries[0].RevertedAt = Today(0.8);
        bench.Sessions.Insert(0, again);
        await bench.ViewModel.RunAuditAsync();

        var html = await SaveAsync(bench);

        Assert.Equal(2, html.Split("<td>Corriger M06.panne</td><td>Annulé depuis</td>").Length - 1);
        Assert.DoesNotContain("ne la voit pas en place", html, StringComparison.Ordinal);
    });

    /// <summary>« Sans effet » était vrai le matin : l'audit d'après le redémarrage trouve le constat conforme, ou non.</summary>
    [Theory]
    [InlineData(FindingStatus.Ok, false)]
    [InlineData(FindingStatus.Unknown, true)]
    public void A_no_effect_note_goes_when_the_audit_finds_the_setting_right(FindingStatus found, bool kept) => UiThread.Run(async () =>
    {
        const string Note = "Écrit, mais Windows n'en tient pas compte pour l'instant (un autre réglage ou une application le remplace peut-être). Vous pouvez l'annuler depuis l'Historique.";
        using var bench = Reopened(Before());
        bench.Sessions[0].Entries[0].EffectNote = Note;
        bench.Results[0] = Module(found);
        await bench.ViewModel.RunAuditAsync();

        var html = System.Net.WebUtility.HtmlDecode(await SaveAsync(bench));

        Assert.Contains($"<td>Corriger M06.panne</td><td>{(kept ? Note : "Appliqué")}</td>", html, StringComparison.Ordinal);
    });

    /// <summary>L'Historique dit comme le rapport : « sans effet » ne vaut plus quand le dernier audit trouve le constat conforme.</summary>
    [Theory]
    [InlineData(FindingStatus.Ok, false)]
    [InlineData(FindingStatus.Unknown, true)]
    public void The_history_drops_a_no_effect_note_when_the_audit_finds_the_setting_right(FindingStatus found, bool kept) => UiThread.Run(async () =>
    {
        const string Note = "Écrit, mais Windows n'en tient pas compte pour l'instant (un autre réglage ou une application le remplace peut-être). Vous pouvez l'annuler depuis l'Historique.";
        using var bench = Reopened(Before());
        bench.Sessions[0].Entries[0].EffectNote = Note;
        bench.Results[0] = Module(found);
        await bench.ViewModel.RunAuditAsync();
        await SaveAsync(bench);

        var row = Assert.Single(bench.ViewModel.Sessions, s => s.Session.Id == "matin").Changes.Single();

        Assert.Equal(kept, row.HasNote);
        Assert.Equal(kept ? Note : null, row.Note);
        Assert.Equal(Note, bench.Sessions[0].Entries[0].EffectNote);
    });

    /// <summary>« Afficher dans le dossier » ouvre le document qui vient d'être enregistré, quel que soit son format, et part avec l'audit suivant.</summary>
    [Theory]
    [InlineData("rapport.html")]
    [InlineData("constats.csv")]
    [InlineData("constats.json")]
    public void The_saved_document_can_be_shown_in_its_folder(string name) => UiThread.Run(async () =>
    {
        using var bench = Reopened();
        await bench.ViewModel.RunAuditAsync();
        Assert.False(bench.ViewModel.HasSavedReport);
        bench.ReportPath = Path.Combine(bench.Folder, name);
        await SaveAsync(bench);

        Assert.True(bench.ViewModel.HasSavedReport);
        bench.ViewModel.ShowSavedReportCommand.Execute(null);
        Assert.Equal([bench.ReportPath], bench.ShownInFolder);

        // L'utilisateur renonce : le document d'avant est toujours là. Écriture impossible : il n'y a rien à montrer.
        bench.ReportPath = null;
        bench.ViewModel.SaveReportCommand.Execute(null);
        Assert.True(bench.ViewModel.HasSavedReport);
        bench.ReportPath = Path.Combine(bench.Folder, "absent", name);
        bench.ViewModel.SaveReportCommand.Execute(null);
        await UntilAsync(() => bench.ViewModel.SaveReportCommand.CanExecute(null));
        Assert.StartsWith("Le rapport n'a pas pu être enregistré", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.False(bench.ViewModel.HasSavedReport);

        bench.ReportPath = Path.Combine(bench.Folder, name);
        await SaveAsync(bench);
        await bench.ViewModel.RunAuditAsync();
        Assert.False(bench.ViewModel.HasSavedReport);
    });

    /// <summary>Sans redémarrage non plus, le score d'avant les corrections est sous l'anneau ; un audit sans correction n'en a pas.</summary>
    [Fact]
    public void The_score_before_the_fixes_is_in_the_report() => UiThread.Run(async () =>
    {
        using var bench = Reopened();
        bench.Sessions.Clear();
        await bench.ViewModel.RunAuditAsync();
        Assert.DoesNotContain("avant : ", await SaveAsync(bench), StringComparison.Ordinal);
        var before = bench.ViewModel.Score;

        // L'effet de la correction se voit à l'audit suivant.
        var apply = bench.Fake.Answers["ApplyAsync"];
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            bench.Results[0] = Module(FindingStatus.Ok) with { Findings = [TestBench.Finding("M06.panne", FindingStatus.Ok), TestBench.Finding("M06.mieux", FindingStatus.Ok)] };
            return apply(args);
        };
        await bench.ViewModel.ApplyAsync();

        var html = await SaveAsync(bench);

        Assert.True(bench.ViewModel.Score > before);
        Assert.Contains($"<b>{bench.ViewModel.Score}</b>{ScoreBefore}{before}/100</div>", html, StringComparison.Ordinal);
    });

    /// <summary>Déplacé ou renommé depuis : son dossier s'ouvre. Dossier absent aussi (clé débranchée) : le bouton part et la phrase le dit.</summary>
    [Fact]
    public void A_document_that_moved_is_never_a_silent_click() => UiThread.Run(async () =>
    {
        using var bench = Reopened();
        await bench.ViewModel.RunAuditAsync();
        var folder = Directory.CreateDirectory(Path.Combine(bench.Folder, "cle")).FullName;
        bench.ReportPath = Path.Combine(folder, "rapport.html");
        await SaveAsync(bench);
        bench.CheckReportPath = Path.Combine(folder, "controle.html");
        bench.ViewModel.Workshop.FullCheckLines.Add("Processeur : stable");
        bench.ViewModel.SaveCheckReportCommand.Execute(null);
        await UntilAsync(() => bench.ViewModel.SaveCheckReportCommand.CanExecute(null));

        File.Delete(bench.ReportPath);
        File.Delete(bench.CheckReportPath);
        bench.ViewModel.ShowSavedReportCommand.Execute(null);
        bench.ViewModel.ShowSavedCheckCommand.Execute(null);
        Assert.Equal([folder, folder], bench.OpenedFolders);
        Assert.True(bench.ViewModel.HasSavedReport);

        Directory.Delete(folder);
        bench.ViewModel.ShowSavedReportCommand.Execute(null);
        bench.ViewModel.ShowSavedCheckCommand.Execute(null);
        Assert.False(bench.ViewModel.HasSavedReport);
        Assert.False(bench.ViewModel.Workshop.HasSavedCheck);
        Assert.Contains("ne retrouve plus le dossier", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains("ne retrouve plus le dossier", bench.ViewModel.Workshop.CheckHint, StringComparison.Ordinal);
        Assert.Equal(2, bench.OpenedFolders.Count);
        Assert.Empty(bench.ShownInFolder);
    });

    /// <summary>
    /// MAUS lancé « en tant qu'administrateur » : aucun bouton à côté d'un rapport ou d'un contrôle technique enregistré, l'emplacement reste écrit.
    /// </summary>
    [Fact]
    public void With_administrator_rights_a_saved_document_has_no_folder_button() => UiThread.Run(async () =>
    {
        var look = Maus.App.Appearance.AppearanceManager.Current;
        Maus.App.Appearance.AppearanceManager.Apply(look with { TechnicianMode = false });
        try
        {
            using var bench = Reopened();
            bench.ViewModel.CanShowInFolder = false;
            await bench.ViewModel.RunAuditAsync();
            await bench.ViewModel.SimpleHome.SaveReport!();
            bench.CheckReportPath = Path.Combine(bench.Folder, "controle.html");
            bench.ViewModel.Workshop.FullCheckLines.Add("Processeur : stable");
            bench.ViewModel.SaveCheckReportCommand.Execute(null);
            await UntilAsync(() => bench.ViewModel.SaveCheckReportCommand.CanExecute(null));

            Assert.Contains(bench.ReportPath!, bench.ViewModel.SimpleHome.Notice, StringComparison.Ordinal);
            Assert.Contains(bench.CheckReportPath, bench.ViewModel.Workshop.CheckHint, StringComparison.Ordinal);
            Assert.False(bench.ViewModel.HasSavedReport);
            Assert.False(bench.ViewModel.SimpleHome.HasSavedReport);
            Assert.False(bench.ViewModel.Workshop.HasSavedCheck);
            bench.ViewModel.ShowSavedReportCommand.Execute(null);
            bench.ViewModel.ShowSavedCheckCommand.Execute(null);
            Assert.Empty(bench.ShownInFolder);
        }
        finally
        {
            Maus.App.Appearance.AppearanceManager.Apply(look);
        }
    });

    /// <summary>Le contrôle technique donne aussi les corrections d'avant la réouverture, et son bouton part avec sa réponse.</summary>
    [Fact]
    public void The_technical_check_has_the_fixes_of_the_day_and_its_folder_button() => UiThread.Run(async () =>
    {
        using var bench = Reopened(Before());
        await bench.ViewModel.RunAuditAsync();
        bench.CheckReportPath = Path.Combine(bench.Folder, "controle.html");
        bench.ViewModel.Workshop.FullCheckLines.Add("Processeur : stable");
        bench.ViewModel.SaveCheckReportCommand.Execute(null);
        await UntilAsync(() => bench.ViewModel.SaveCheckReportCommand.CanExecute(null));

        var html = await TestBench.ReportWordsAsync(bench.CheckReportPath);
        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
        Assert.Contains("Ce qui a changé", html, StringComparison.Ordinal);
        Assert.True(bench.ViewModel.Workshop.HasSavedCheck);
        Assert.False(bench.ViewModel.HasSavedReport);
        bench.ViewModel.ShowSavedCheckCommand.Execute(null);
        Assert.Equal([bench.CheckReportPath], bench.ShownInFolder);

        bench.CheckReportPath = null;
        bench.ViewModel.SaveCheckReportCommand.Execute(null);
        Assert.False(bench.ViewModel.Workshop.HasSavedCheck);
    });

    /// <summary>Sur l'accueil simple, le bouton est dans le bandeau qui dit où est le rapport : il part avec cette phrase.</summary>
    [Fact]
    public void On_the_simple_home_the_button_goes_with_the_answer() => UiThread.Run(async () =>
    {
        var look = Maus.App.Appearance.AppearanceManager.Current;
        Maus.App.Appearance.AppearanceManager.Apply(look with { TechnicianMode = false });
        try
        {
            using var bench = Reopened();
            await bench.ViewModel.RunAuditAsync();
            var home = bench.ViewModel.SimpleHome;
            await home.SaveReport!();
            Assert.StartsWith("Rapport enregistré", home.Notice, StringComparison.Ordinal);
            Assert.True(home.HasSavedReport);
            home.ShowSavedReportCommand.Execute(null);
            Assert.Equal([bench.ReportPath!], bench.ShownInFolder);

            // Une phrase de passage le cache, puis rend la place aux deux.
            home.SayDuringStep("Attendez la fin.");
            Assert.False(home.HasSavedReport);
            home.EndStepNotice();
            Assert.True(home.HasSavedReport);

            home.Notice = "Une autre réponse.";
            Assert.False(home.HasSavedReport);
        }
        finally
        {
            Maus.App.Appearance.AppearanceManager.Apply(look);
        }
    });

    /// <summary>Le bouton est aux quatre endroits où un document s'enregistre, et seulement quand il y a quelque chose à montrer.</summary>
    [Fact]
    public void The_folder_button_is_next_to_every_save_button()
    {
        var window = MainWindowPages.Text();

        Assert.Equal(2, window.Split("Command=\"{Binding ShowSavedReportCommand}\"").Length - 1);
        Assert.Equal(2, window.Split("{Binding HasSavedReport, Converter={StaticResource BoolToVisibility}}").Length - 1);
        Assert.Contains("Command=\"{Binding ShowSavedCheckCommand}\"", window, StringComparison.Ordinal);
        Assert.Contains("{Binding Workshop.HasSavedCheck, Converter={StaticResource BoolToVisibility}}", window, StringComparison.Ordinal);
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        for (var wait = 0; wait < 200 && !done(); wait++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }
}
