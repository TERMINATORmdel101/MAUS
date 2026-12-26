using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Fixes;
using Maus.Core.Simple;

namespace Maus.App.Tests;

/// <summary>L'écran simple : chaque étape rendue hors écran avec un modèle rempli à la main, ses textes et ses boutons liés.</summary>
public sealed class SimpleHomeTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private static readonly string[] StepLabels = ["Windows et ses mises à jour", "Le démarrage", "Les disques", "La sécurité", "Le matériel"];

    private static readonly string[] StepStates = ["En cours", "Fait", "En cours", "Fait", "Fait"];

    private static readonly bool[] StepsDone = [false, true, false, true, true];

    private static readonly bool[] AllChecked = [true, true, true];

    private static readonly string[] KeptTitles = ["Optimisation 1", "Optimisation 3"];

    private static readonly string[] AllTitles = ["Optimisation 1", "Optimisation 2", "Optimisation 3"];

    private static SimpleRow Row(string title) => new(title, "Parce que " + title, undoable: true);

    /// <summary>
    /// Un constat rangé par SimpleVerdict, comme après un test sans droits (indication « corrigeable » des constats) ; avec
    /// <paramref name="ready"/>, comme après un test avec droits : une correction prête par constat, du même titre.
    /// </summary>
    private static SimpleVerdict Verdict(int repair, int optimize, int doItYourself = 2, int ok = 40, FindingStatus doItYourselfStatus = FindingStatus.Improvable, bool ready = false)
    {
        var findings = new List<Finding>();
        findings.AddRange(Enumerable.Range(1, repair).Select(i => TestBench.Finding("M06.r" + i, FindingStatus.Problem) with { Title = "Réparation " + i }));
        findings.AddRange(Enumerable.Range(1, optimize).Select(i => TestBench.Finding("M06.o" + i) with { Title = "Optimisation " + i }));
        findings.AddRange(Enumerable.Range(1, doItYourself).Select(i =>
            TestBench.Finding("M06.d" + i, doItYourselfStatus, fixable: false) with { Title = "À la main " + i, Advice = "Faites ceci " + i }));
        findings.AddRange(Enumerable.Range(1, ok).Select(i => TestBench.Finding("M06.ok" + i, FindingStatus.Ok)));
        var changes = ready ? findings.Where(f => f.Fixable && f.Status != FindingStatus.Ok).Select(f => TestBench.Change(f.Id) with { Title = f.Title }).ToList() : null;
        return SimpleVerdict.From([new ModuleResult("M06", "Effets visuels", findings, TimeSpan.Zero)], changes);
    }

    [Fact]
    public void A_goal_title_under_To_optimize_comes_with_the_state_found_and_the_state_aimed_at()
    {
        // « Identifiant de publicité » sous « À optimiser », sans rien d'autre, ne dit pas si MAUS veut le couper ou le rallumer.
        var finding = TestBench.Finding("M04.advertising-id") with { Title = "Identifiant de publicité", Current = "activé", Expected = "désactivé" };
        var plain = TestBench.Finding("M04.plain") with { Title = "Sans état", Current = null, Expected = null };
        var model = new SimpleHomeViewModel();
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M04", "Vie privée", [finding, plain], TimeSpan.Zero)], null), string.Empty, Day, estimated: true);

        var row = model.OptimizeLines.Single(r => r.Title == "Identifiant de publicité");
        var lines = row.Why.Split(Environment.NewLine);
        Assert.Equal(2, lines.Length);
        Assert.Contains("activé", lines[0], StringComparison.Ordinal);
        Assert.EndsWith("désactivé", lines[0], StringComparison.Ordinal);
        Assert.Equal(SimpleVerdict.WhyOf(finding), lines[1]);

        // Un constat qui ne donne pas les deux états garde sa seule raison.
        Assert.Equal(SimpleVerdict.WhyOf(plain), model.OptimizeLines.Single(r => r.Title == "Sans état").Why);
    }

    private static SimpleHomeViewModel WithResults(int repair, int optimize, int doItYourself = 2, int ok = 40, bool estimated = false, string? unsigned = null)
    {
        var model = new SimpleHomeViewModel { UnsignedNote = unsigned };
        model.ShowResults(Verdict(repair, optimize, doItYourself, ok, ready: !estimated), "Score : 72 sur 100.", Day, estimated);
        return model;
    }

    /// <summary>« Réparer » ou « Optimiser » ouvre la feuille avec les lignes données (dans MAUS : les corrections préparées avec droits).</summary>
    private static void PrepareWith(SimpleHomeViewModel model, int count)
    {
        model.Prepare = family =>
        {
            var name = family == SimpleFamily.Repair ? "Réparation " : "Optimisation ";
            model.OpenConfirm(family, Enumerable.Range(1, count).Select(i => Row(name + i)));
            return Task.CompletedTask;
        };
    }

    [Fact]
    public void After_a_first_test_the_way_to_the_other_tools_is_an_invitation() => UiThread.Run(() =>
    {
        // Jamais testé : le petit bouton seulement, rien ne détourne de « Tester mon PC ».
        var model = new SimpleHomeViewModel();
        Assert.False(model.ShowGoFurther);
        var (texts, buttons) = Render(model);
        Assert.DoesNotContain("Envie d'aller plus loin ?", texts);
        Assert.Same(model.MoreToolsCommand, buttons.Single(b => Equals(b.Content, "Plus d'outils")).Command);

        // PC déjà testé une fois : l'invitation, et un seul bouton « Plus d'outils », le sien.
        model.LastTest = Day;
        (texts, buttons) = Render(model);
        Assert.Contains("Envie d'aller plus loin ?", texts);
        Assert.Contains("Le reste de MAUS est juste là : réponses à un souci précis, corrections une par une, tests du matériel, benchmark, suivi de votre PC.", texts);
        Assert.Same(model.MoreToolsCommand, buttons.Single(b => Equals(b.Content, "Plus d'outils")).Command);

        // Il reste à réparer : pas d'invitation, le petit bouton reste.
        model.ShowResults(Verdict(2, 1), "Score : 72 sur 100.", Day, estimated: false);
        (texts, buttons) = Render(model);
        Assert.DoesNotContain("Envie d'aller plus loin ?", texts);
        Assert.Single(buttons, b => Equals(b.Content, "Plus d'outils"));

        // MAUS n'a plus rien à faire seul, puis la fin d'une réparation : l'invitation.
        model.ShowResults(Verdict(0, 0), "Score : 96 sur 100.", Day, estimated: false);
        (texts, buttons) = Render(model);
        Assert.Contains("Envie d'aller plus loin ?", texts);
        Assert.Single(buttons, b => Equals(b.Content, "Plus d'outils"));
        model.ShowDone(SimpleFamily.Repair, 3, 0, canUndo: true);
        (texts, buttons) = Render(model);
        Assert.Contains("Envie d'aller plus loin ?", texts);
        Assert.Same(model.MoreToolsCommand, buttons.Single(b => Equals(b.Content, "Plus d'outils")).Command);

        // La barre est revenue : il n'y a plus rien à proposer, ni invitation, ni petit bouton, à aucune étape.
        model.MoreToolsShown = true;
        Assert.False(model.ShowGoFurther);
        foreach (var step in new[] { SimpleStep.Done, SimpleStep.Results, SimpleStep.Ready })
        {
            model.Step = step;
            (texts, buttons) = Render(model);
            Assert.DoesNotContain("Envie d'aller plus loin ?", texts);
            Assert.DoesNotContain(buttons, b => Equals(b.Content, "Plus d'outils"));
            Assert.DoesNotContain(texts, t => t.Contains("« Plus d'outils »", StringComparison.Ordinal));
        }

        Assert.Equal(TestBench.Shown("Vous pourrez encore annuler plus tard, dans « Historique »."), model.UndoLaterText);

        // Un guillemet ne reste jamais seul en bout de ligne.
        Assert.All(
            [model.UndoLaterText, new SimpleHomeViewModel().UndoLaterText, SimpleHomeViewModel.RestorePointText, SimpleHomeViewModel.DoItYourselfWhere, SimpleHomeViewModel.ChangeReminderText],
            text => Assert.Equal(TestBench.Shown(text), text));
        return Task.CompletedTask;
    });

    /// <summary>« Un souci précis ? » : sur l'accueil d'un PC déjà testé, sur le constat et à la fin, même une fois la barre revenue.</summary>
    [Fact]
    public void A_precise_problem_has_its_button_once_the_PC_was_tested() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();
        void AssertButton(bool shown)
        {
            var found = Render(model).Buttons.Where(b => Equals(b.Content, "Un souci précis ?")).ToList();
            Assert.Equal(shown ? 1 : 0, found.Count);
            Assert.All(found, b => Assert.Same(model.SymptomsCommand, b.Command));
        }

        AssertButton(shown: false);
        model.LastTest = Day;
        AssertButton(shown: true);
        model.BeginTest(canStop: true);
        AssertButton(shown: false);
        model.ShowResults(Verdict(2, 1), "Score : 72 sur 100.", Day, estimated: false);
        AssertButton(shown: true);
        model.ShowDone(SimpleFamily.Repair, 3, 0, canUndo: true);
        AssertButton(shown: true);
        model.MoreToolsShown = true;
        AssertButton(shown: true);
        return Task.CompletedTask;
    });

    [Fact]
    public void Before_the_test_one_big_button_starts_it() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();
        var started = 0;
        model.StartTest = () =>
        {
            started++;
            return Task.CompletedTask;
        };

        var (texts, buttons) = Render(model);

        Assert.Contains("Bonjour", texts);
        Assert.Contains("On vérifie votre PC ?", texts);
        Assert.Contains("Environ une minute, sans rien changer.", texts);
        Assert.Contains("Vos résultats restent sur votre PC.", texts);
        Assert.DoesNotContain("Rien n'est envoyé sur Internet.", texts);
        Assert.Contains("Dernier test : jamais", texts);
        Assert.Contains("Plus d'outils", texts);
        Assert.DoesNotContain("MAUS regarde votre PC…", texts);
        var test = buttons.Single(b => Equals(b.Content, "Tester mon PC"));
        Assert.Same(model.StartTestCommand, test.Command);
        Assert.Same(model.MoreToolsCommand, buttons.Single(b => Equals(b.Content, "Plus d'outils")).Command);

        test.Command.Execute(null);
        Assert.Equal(1, started);
        return Task.CompletedTask;
    });

    [Fact]
    public void During_the_test_the_five_steps_say_where_it_is() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();
        model.BeginTest(canStop: true);
        model.ReportProgress(StepsDone, 45);

        var (texts, buttons) = Render(model);

        Assert.Contains("MAUS regarde votre PC…", texts);
        foreach (var label in StepLabels)
        {
            Assert.Contains(label, texts);
        }

        Assert.Contains("Le test ne change aucun réglage.", texts);
        Assert.Same(model.StopTestCommand, buttons.Single(b => Equals(b.Content, "Arrêter")).Command);
        Assert.DoesNotContain("Tester mon PC", buttons.Select(b => b.Content));
        // Le pictogramme dit l'état, pas seulement une couleur : fait ou en cours, étape par étape.
        Assert.True(model.CheckSteps[1].IsDone);
        Assert.True(model.CheckSteps[2].IsCurrent);
        Assert.Equal(2, model.CheckSteps.Select(s => s.Icon).Distinct().Count());
        Assert.Equal(StepStates, model.CheckSteps.Select(s => s.StateText));
        Assert.Equal("Les disques : En cours", model.CheckSteps[2].ToString());
        Assert.Equal(45, model.Progress);

        // Il ne reste qu'une réponse à attendre : la phrase prend la place de l'autre, puis la lui rend.
        model.WaitingText = SimpleHomeViewModel.WindowsUpdateWaitText;
        (texts, _) = Render(model);
        Assert.Contains("MAUS attend la réponse de Windows Update : cela peut prendre jusqu'à trois minutes.", texts);
        Assert.DoesNotContain("Le test ne change aucun réglage.", texts);
        model.BeginTest(canStop: true);
        Assert.Equal("Le test ne change aucun réglage.", model.TestingNote);
        Assert.All(model.CheckSteps, s => Assert.True(s.IsCurrent));
        return Task.CompletedTask;
    });

    [Fact]
    public void A_wait_during_a_work_is_written_under_its_step_and_never_stays_after_it() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();
        model.BeginWork("Réparation en cours…");
        model.WorkingDetail = "Vérification par un nouvel audit…";
        model.WaitingText = SimpleHomeViewModel.WindowsUpdateWaitText;

        var (texts, _) = Render(model);

        Assert.Contains("Vérification par un nouvel audit…", texts);
        Assert.Contains(SimpleHomeViewModel.WindowsUpdateWaitText, texts);

        model.ShowDone(SimpleFamily.Repair, 1, 0, canUndo: true);
        Assert.Null(model.WaitingText);
        model.WaitingText = SimpleHomeViewModel.WindowsUpdateWaitText;
        model.BeginWork("Annulation en cours…");
        Assert.Null(model.WaitingText);
        model.WaitingText = SimpleHomeViewModel.WindowsUpdateWaitText;
        model.ShowResults(Verdict(1, 0), string.Empty, Day, estimated: true);
        Assert.Null(model.WaitingText);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_stop_button_shows_only_when_the_test_can_really_stop() => UiThread.Run(() =>
    {
        // Avec les droits, le test passe par le moteur : l'arrêter au milieu d'un appel n'est pas sûr, le bouton n'est pas proposé.
        var model = new SimpleHomeViewModel();
        model.BeginTest(canStop: false);

        var (_, buttons) = Render(model);

        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Arrêter"));
        model.CanStop = true;
        Assert.True(model.ShowStop);
        model.Reset("Test arrêté : rien n'a été changé.");
        Assert.False(model.ShowStop);
        var (texts, _) = Render(model);
        Assert.Contains("Test arrêté : rien n'a été changé.", texts);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_results_show_two_cards_the_rest_and_the_detail() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 5, optimize: 2);

        var (texts, buttons) = Render(model);

        Assert.Equal("5 points à voir, MAUS peut les réparer", model.Verdict);
        Assert.Contains(model.Verdict, texts);
        Assert.Contains("Le reste va bien : 40 points vérifiés.", texts);
        Assert.Contains("Score : 72 sur 100.", texts);

        // Le compte tombe juste : les 5 du titre sur la première carte ; les 2 de la bande sont des optimisations, en plus.
        Assert.Contains("À réparer (5)", texts);
        Assert.Contains("En plus du total du haut : 2 à optimiser.", texts);
        Assert.Contains("Ce qui ne va pas", texts);
        Assert.Contains("À optimiser (2)", texts);
        Assert.Contains("Ça marche, mais ça peut aller un peu mieux", texts);
        Assert.Contains("Réparation 3", texts);
        Assert.DoesNotContain("Réparation 4", texts);
        Assert.Contains("… et 2 autres", texts);
        Assert.Contains("Optimisation 2", texts);
        Assert.Same(model.RepairCommand, buttons.Single(b => Equals(b.Content, "Faire 5 réparations")).Command);
        Assert.Same(model.OptimizeCommand, buttons.Single(b => Equals(b.Content, "Faire 2 optimisations")).Command);
        Assert.Same(model.DoItYourselfCommand, buttons.Single(b => Equals(b.Content, "2 choses à faire vous-même")).Command);
        Assert.Same(model.SeeDetailsCommand, buttons.Single(b => Equals(b.Content, "Voir tout le détail")).Command);
        Assert.Same(model.RetestCommand, buttons.Single(b => Equals(b.Content, "Refaire le test")).Command);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_windows_prompt_is_announced_before_the_click_with_the_unsigned_note() => UiThread.Run(() =>
    {
        // La demande de Windows vient au clic sur « Réparer », avant la feuille : elle est annoncée sur le constat.
        var model = WithResults(repair: 1, optimize: 0, unsigned: "Éditeur inconnu, voilà pourquoi.");

        var (texts, _) = Render(model);

        Assert.Contains(SimpleHomeViewModel.PermissionText, texts);
        Assert.Contains("Éditeur inconnu, voilà pourquoi.", texts);

        // Droits déjà ouverts : rien à annoncer.
        model.NeedsPermission = false;
        (texts, _) = Render(model);
        Assert.DoesNotContain(SimpleHomeViewModel.PermissionText, texts);
        Assert.DoesNotContain("Éditeur inconnu, voilà pourquoi.", texts);

        // Copie signée (Store) : la phrase d'autorisation, sans la note.
        var signed = WithResults(repair: 1, optimize: 0);
        (texts, _) = Render(signed);
        Assert.Contains(SimpleHomeViewModel.PermissionText, texts);
        Assert.False(signed.ShowUnsignedNote);
        return Task.CompletedTask;
    });

    [Fact]
    public void Before_the_rights_the_cards_say_they_are_an_estimate() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 3, optimize: 2, estimated: true);

        var (texts, buttons) = Render(model);

        Assert.Contains(SimpleHomeViewModel.EstimateText, texts);
        Assert.Contains(buttons, b => Equals(b.Content, "Réparer"));
        Assert.Contains(buttons, b => Equals(b.Content, "Optimiser"));
        Assert.DoesNotContain(buttons, b => b.Content is string text && text.StartsWith("Faire ", StringComparison.Ordinal));
        return Task.CompletedTask;
    });

    [Fact]
    public void A_healthy_pc_says_so_and_hides_the_empty_cards() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 0, optimize: 0, doItYourself: 0, ok: 1);

        var (texts, buttons) = Render(model);

        Assert.Contains("Votre PC va bien : rien à réparer.", texts);
        Assert.Contains("1 point vérifié va bien.", texts);
        Assert.DoesNotContain(texts, t => t.StartsWith("À réparer", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, t => t.StartsWith("À optimiser", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, t => t.StartsWith("Déjà dans le total", StringComparison.Ordinal));
        Assert.DoesNotContain(SimpleHomeViewModel.PermissionText, texts);
        Assert.DoesNotContain(buttons, b => b.Content is string text && text.Contains("à faire vous-même", StringComparison.Ordinal));
        Assert.Contains(buttons, b => Equals(b.Content, "Voir tout le détail"));
        return Task.CompletedTask;
    });

    [Fact]
    public void Points_left_unchecked_by_a_test_without_rights_come_with_a_button_to_check_them() => UiThread.Run(() =>
    {
        static SimpleVerdict Of(params FindingStatus[] statuses) =>
            SimpleVerdict.From([new ModuleResult("M06", "Effets visuels", [.. statuses.Select((s, i) => TestBench.Finding("M06.f" + i, s))], TimeSpan.Zero)], null);

        var model = new SimpleHomeViewModel { UnsignedNote = "Éditeur inconnu, voilà pourquoi." };
        model.ShowResults(Of(FindingStatus.Ok, FindingStatus.Unknown), string.Empty, Day, estimated: true);

        var (texts, buttons) = Render(model);
        Assert.Contains("Rien à réparer dans ce que MAUS a pu vérifier.", texts);
        Assert.DoesNotContain("Votre PC va bien : rien à réparer.", texts);
        Assert.Contains("1 point n'a pas pu être vérifié.", texts);
        Assert.Contains(SimpleHomeViewModel.CheckRestIntro, texts);
        Assert.Contains("Éditeur inconnu, voilà pourquoi.", texts);
        Assert.DoesNotContain(SimpleHomeViewModel.PermissionText, texts);
        Assert.Same(model.CheckRestCommand, buttons.Single(b => Equals(b.Content, "Vérifier aussi ces points")).Command);

        // PC géré par une organisation : aucun droit n'est demandé.
        model.CanAskPermission = false;
        Assert.False(model.ShowCheckRest);
        model.CanAskPermission = true;

        // Une optimisation à faire : « Optimiser » refait déjà le test avec les droits.
        model.ShowResults(Of(FindingStatus.Improvable, FindingStatus.Unknown), string.Empty, Day, estimated: true);
        Assert.False(model.ShowCheckRest);

        // Tout a été lu, ou le test avait déjà les droits : rien de plus à demander.
        model.ShowResults(Of(FindingStatus.Ok), string.Empty, Day, estimated: true);
        Assert.False(model.ShowCheckRest);
        model.ShowResults(Of(FindingStatus.Ok, FindingStatus.Unknown), string.Empty, Day, estimated: false);
        Assert.False(model.ShowCheckRest);
        (_, buttons) = Render(model);
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Vérifier aussi ces points"));
        return Task.CompletedTask;
    });

    [Fact]
    public void A_problem_left_to_the_user_never_says_the_pc_is_fine() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();
        model.ShowResults(Verdict(repair: 0, optimize: 0, doItYourself: 1, ok: 10, doItYourselfStatus: FindingStatus.Problem), string.Empty, Day, estimated: false);

        var (texts, buttons) = Render(model);

        Assert.Equal("1 point à voir par vous-même", model.Verdict);
        Assert.DoesNotContain("Votre PC va bien : rien à réparer.", texts);
        Assert.NotEqual(new SimpleHomeViewModel().VerdictIcon, model.VerdictIcon);
        Assert.Contains(buttons, b => Equals(b.Content, "1 chose à faire vous-même"));
        Assert.False(model.HasScore);
        return Task.CompletedTask;
    });

    /// <summary>Un disque que Windows dit défaillant se lit en haut du constat, pas seulement derrière « 1 chose à faire vous-même ».</summary>
    [Fact]
    public void A_red_problem_left_to_the_user_is_named_before_the_cards() => UiThread.Run(() =>
    {
        var disk = TestBench.Finding("M11.disk", FindingStatus.Problem, fixable: false) with
        {
            Title = "Santé du disque Essai",
            Severity = Severity.Critical,
            Current = "défaillant",
            Expected = "sain",
            Advice = "Sauvegardez immédiatement vos données : Windows considère ce disque comme défaillant. Prévoyez son remplacement.",
        };
        var watch = TestBench.Finding("M11.watch", FindingStatus.Warning, fixable: false) with { Title = "À surveiller seulement" };
        var optimize = TestBench.Finding("M06.o") with { Title = "Optimisation 1" };
        var model = new SimpleHomeViewModel();
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M11", "Santé du matériel", [watch, disk, optimize], TimeSpan.Zero)], null), string.Empty, Day, estimated: false);

        var (texts, buttons) = Render(model);

        var title = texts.IndexOf("Santé du disque Essai");
        Assert.InRange(title, 0, texts.IndexOf("À optimiser (1)") - 1);
        Assert.Equal(TestBench.Shown("Constaté : défaillant\nAttendu : sain"), texts[title + 1]);
        Assert.Equal(TestBench.Shown("Sauvegardez immédiatement vos données : Windows considère ce disque comme défaillant. Prévoyez son remplacement."), texts[title + 2]);
        Assert.DoesNotContain("À surveiller seulement", texts);

        // Nommé en haut, compté une seule fois : le titre et la bande du bas ne changent pas.
        Assert.Equal("2 points à voir par vous-même", model.Verdict);
        Assert.Contains("Déjà dans le total du haut : 2 points à voir.", texts);
        Assert.Contains(buttons, b => Equals(b.Content, "2 choses à faire vous-même"));

        // Sans rien à faire pour MAUS non plus, rien n'invite à passer à autre chose ; le petit bouton reste.
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M11", "Santé du matériel", [disk], TimeSpan.Zero)], null), string.Empty, Day, estimated: false);
        (texts, buttons) = Render(model);
        Assert.Contains("Santé du disque Essai", texts);
        Assert.DoesNotContain("Envie d'aller plus loin ?", texts);
        Assert.Single(buttons, b => Equals(b.Content, "Plus d'outils"));

        // Un test plus tard, le problème n'est plus là : la carte s'en va, l'invitation revient.
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M11", "Santé du matériel", [watch], TimeSpan.Zero)], null), string.Empty, Day, estimated: false);
        (texts, _) = Render(model);
        Assert.False(model.HasUrgent);
        Assert.Contains("Envie d'aller plus loin ?", texts);
        return Task.CompletedTask;
    });

    [Fact]
    public void At_most_three_red_problems_are_named_and_each_one_says_what_maus_knows() => UiThread.Run(() =>
    {
        var bare = TestBench.Finding("M06.nu", FindingStatus.Problem, fixable: false) with { Title = "Sans conseil", Current = null, Severity = Severity.Critical };
        var found = TestBench.Finding("M06.vu", FindingStatus.Problem, fixable: false) with { Title = "Sans attendu", Expected = null, Severity = Severity.High };
        var others = Enumerable.Range(1, 3).Select(i => TestBench.Finding("M06.x" + i, FindingStatus.Problem, fixable: false) with { Title = "Problème " + i });
        var model = new SimpleHomeViewModel();
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Essai", [bare, found, .. others], TimeSpan.Zero)], null), string.Empty, Day, estimated: false);

        Assert.False(model.UrgentLines[0].HasWhy);
        Assert.Equal("Pourquoi", model.UrgentLines[0].Advice);
        Assert.Equal(TestBench.Shown("Constaté : valeur lue"), model.UrgentLines[1].Why);

        var (texts, _) = Render(model);
        Assert.Contains("Problème 1", texts);
        Assert.DoesNotContain("Problème 2", texts);
        Assert.Contains("… et 2 autres", texts);
        return Task.CompletedTask;
    });

    /// <summary>Un problème rouge que MAUS sait corriger au choix de la personne : le bloc du haut le dit, avec son bouton, et ne répète pas le titre de la bande.</summary>
    [Fact]
    public void A_red_problem_with_a_fix_left_to_the_user_says_where_to_find_it() => UiThread.Run(() =>
    {
        var choice = TestBench.Finding("M06.choix", FindingStatus.Problem) with { Title = "Au choix", Advice = "Retirer ce réglage." };
        var alone = TestBench.Finding("M06.seul", FindingStatus.Problem, fixable: false) with { Title = "Sans correction", Advice = "Faites ceci." };
        var model = new SimpleHomeViewModel();
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Essai", [choice, alone], TimeSpan.Zero)], [TestBench.Change("M06.choix", recommended: false)]), string.Empty, Day, estimated: false);

        var (texts, buttons) = Render(model);

        Assert.Equal(TestBench.Shown(SimpleHomeViewModel.FixExistsText), model.UrgentLines.Single(l => l.Title == "Au choix").Advice);
        Assert.DoesNotContain("Pour la voir", model.UrgentLines.Single(l => l.Title == "Au choix").Advice, StringComparison.Ordinal);
        Assert.Equal("Faites ceci.", model.UrgentLines.Single(l => l.Title == "Sans correction").Advice);

        // Le conseil n'est pas là : la raison se lit sous l'état. Sinon, le conseil suffit.
        Assert.Equal(TestBench.Shown("Constaté : valeur lue\nAttendu : valeur attendue" + Environment.NewLine + "Pourquoi"), model.UrgentLines.Single(l => l.Title == "Au choix").Why);
        Assert.DoesNotContain("Pourquoi", model.UrgentLines.Single(l => l.Title == "Sans correction").Why, StringComparison.Ordinal);
        Assert.Single(buttons, b => Equals(b.Content, "2 choses à faire vous-même"));

        // Le bouton est là, dans le bloc rouge, pour le seul point qui a une correction ; son nom dit de quel point il s'agit.
        var seeFix = Assert.Single(buttons, b => Equals(b.Content, "Voir la correction"));
        Assert.Equal("Voir la correction : Au choix", AutomationProperties.GetName(seeFix));
        Assert.Same(model.UrgentLines.Single(l => l.Title == "Au choix").SeeFixCommand, seeFix.Command);
        Assert.Contains("À faire vous-même en priorité", texts);
        Assert.DoesNotContain(SimpleHomeViewModel.DoItYourselfTitle, texts);
        Assert.Contains(SimpleHomeViewModel.DoItYourselfBand, texts);

        // La page garde son titre, et le conseil entier de chaque point.
        model.DoItYourselfCommand.Execute(null);
        (texts, buttons) = Render(model);
        Assert.Contains(SimpleHomeViewModel.DoItYourselfTitle, texts);
        Assert.Contains("Retirer ce réglage.", texts);
        Assert.Contains(SimpleHomeViewModel.DoItYourselfWhere, texts);
        Assert.Single(buttons, b => Equals(b.Content, "Voir la correction"));
        return Task.CompletedTask;
    });

    /// <summary>
    /// Chaque ligne rouge a le bouton de sa page, nommé avec le titre du point ; une ligne sans page n'a aucun bouton vide ; « Voir la
    /// correction » ouvre seulement la page Corrections du point.
    /// </summary>
    [Fact]
    public void Each_red_problem_has_the_button_of_its_page_named_with_its_title() => UiThread.Run(() =>
    {
        var choice = TestBench.Finding("M06.choix", FindingStatus.Problem) with { Title = "Au choix", Severity = Severity.Critical };
        var windows = TestBench.Finding("M06.fenetre", FindingStatus.Problem, fixable: false) with { Title = "Dans Windows", SettingsPage = "ms-settings:display", Severity = Severity.High };
        var web = TestBench.Finding("M06.web", FindingStatus.Problem, fixable: false) with { Title = "Sur le web", Advice = "Lisez la page https://example.org/aide pour la suite." };
        var bare = TestBench.Finding("M06.rien", FindingStatus.Problem, fixable: false) with { Title = "Sans page", Advice = "Faites ceci." };
        var model = new SimpleHomeViewModel();
        Finding? seen = null;
        model.SeeFix = finding =>
        {
            seen = finding;
            return Task.CompletedTask;
        };
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Essai", [choice, windows, web, bare], TimeSpan.Zero)], [TestBench.Change("M06.choix", recommended: false)]), string.Empty, Day, estimated: false);

        var (texts, buttons) = Render(model);
        var names = buttons.Select(b => (Content: b.Content as string, Name: AutomationProperties.GetName(b))).ToList();

        // Trois lignes sont nommées en haut ; chacune a son bouton, aucune n'a un bouton de plus.
        Assert.Equal(3, model.UrgentPreview.Count());
        Assert.Contains(("Voir la correction", "Voir la correction : Au choix"), names);
        Assert.Contains(("Ouvrir dans Windows", "Ouvrir dans Windows : Dans Windows"), names);
        Assert.Contains(("Ouvrir la page web", "Ouvrir la page web : Sur le web"), names);
        Assert.Single(buttons, b => Equals(b.Content, "Voir la correction"));
        Assert.Single(buttons, b => Equals(b.Content, "Ouvrir dans Windows"));
        Assert.Single(buttons, b => Equals(b.Content, "Ouvrir la page web"));

        // Les points sans page n'ont aucune commande à lancer.
        Assert.False(model.UrgentLines.Single(l => l.Title == "Sans page").HasFix);
        Assert.False(model.UrgentLines.Single(l => l.Title == "Sans page").HasSettingsPage);
        Assert.False(model.UrgentLines.Single(l => l.Title == "Sans page").HasLink);

        // Le bouton de la correction mène à la page Corrections du bon constat, sans rien appliquer d'autre.
        model.UrgentLines.Single(l => l.Title == "Au choix").SeeFixCommand!.Execute(null);
        Assert.Same(choice, seen);
        return Task.CompletedTask;
    });

    /// <summary>
    /// Un point rouge qui a un encadré à lire avant d'agir (BitLocker avant une mise à jour du BIOS) n'ouvre ni la page de Windows ni la page
    /// web depuis le bloc du haut, où l'encadré n'est pas montré : son bouton mène à la page « À faire vous-même », où l'encadré précède le conseil.
    /// </summary>
    [Fact]
    public void A_red_problem_with_a_callout_leads_to_the_page_that_shows_it_instead_of_opening_a_page() => UiThread.Run(() =>
    {
        var bios = TestBench.Finding("M08.essai-bios", FindingStatus.Problem, fixable: false) with
        {
            Title = "Mise à jour du BIOS",
            Severity = Severity.High,
            SettingsPage = "ms-settings:windowsupdate",
            Advice = "Mettez à jour le BIOS dès que possible. Page officielle : https://example.org/bios",
            Callout = "À faire avant de mettre à jour le BIOS : notez votre clé BitLocker.",
        };
        var web = TestBench.Finding("M06.web", FindingStatus.Problem, fixable: false) with { Title = "Sur le web", Advice = "Lisez la page https://example.org/aide pour la suite." };
        var model = new SimpleHomeViewModel();
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M08", "Essai", [bios, web], TimeSpan.Zero)], null), string.Empty, Day, estimated: false);

        var (_, buttons) = Render(model);
        var names = buttons.Select(b => (Content: b.Content as string, Name: AutomationProperties.GetName(b))).ToList();

        Assert.Contains(("Lire avant d'agir", "Lire avant d'agir : Mise à jour du BIOS"), names);
        Assert.DoesNotContain(("Ouvrir dans Windows", "Ouvrir dans Windows : Mise à jour du BIOS"), names);
        Assert.DoesNotContain(("Ouvrir la page web", "Ouvrir la page web : Mise à jour du BIOS"), names);

        // Le point sans encadré garde son bouton web, et n'a pas celui-ci.
        Assert.Contains(("Ouvrir la page web", "Ouvrir la page web : Sur le web"), names);
        Assert.Single(buttons, b => Equals(b.Content, "Lire avant d'agir"));

        // Le bouton ouvre la page, où l'encadré précède le conseil ; rien n'y est appliqué.
        model.UrgentLines.Single(l => l.Title == "Mise à jour du BIOS").ReadFirstCommand!.Execute(null);
        Assert.Equal(SimpleStep.DoItYourself, model.Step);
        Assert.True(model.DoItYourselfLines.Single(l => l.Title == "Mise à jour du BIOS").HasCallout);
        return Task.CompletedTask;
    });

    /// <summary>
    /// Le bloc rouge ne montre que les premières phrases du conseil : l'adresse qui n'y est pas ne donne pas un bouton dont le texte
    /// ne dit pas quelle page s'ouvre. Le bouton reste à la page « À faire vous-même », qui montre le conseil entier.
    /// </summary>
    [Fact]
    public void A_red_problem_whose_address_is_in_the_cut_part_of_the_advice_keeps_its_web_button_for_the_page() => UiThread.Run(() =>
    {
        var cut = TestBench.Finding("M02.essai", FindingStatus.Problem, fixable: false) with
        {
            Title = "Écrans bleus répétés",
            Severity = Severity.High,
            Advice = "Revenez aux réglages d'origine " + string.Concat(Enumerable.Repeat("de chaque composant ", 14)) + "avant de continuer. Voir la liste : https://example.org/liste",
        };
        var model = new SimpleHomeViewModel();
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Essai", [cut], TimeSpan.Zero)], null), string.Empty, Day, estimated: false);

        var line = model.UrgentLines.Single();
        Assert.True(line.HasLink);
        Assert.False(line.LinkIsShown);
        Assert.False(line.ShowsWebPageButton);
        Assert.DoesNotContain("example.org", line.Advice, StringComparison.Ordinal);

        var (_, buttons) = Render(model);
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Ouvrir la page web"));

        // Sur la page, le conseil entier est là, avec son bouton.
        Assert.True(model.DoItYourselfLines.Single().HasLink);
        model.DoItYourselfCommand.Execute(null);
        (_, buttons) = Render(model);
        Assert.Single(buttons, b => Equals(b.Content, "Ouvrir la page web"));
        return Task.CompletedTask;
    });

    /// <summary>
    /// « C'est fait, vérifiez » est sur chaque ligne que la personne peut avoir réglée, dans le bloc rouge comme sur la page « À faire vous-même »,
    /// avec le titre du point dans son nom ; un ancien plantage, que rien ne règle, n'en a pas.
    /// </summary>
    [Fact]
    public void Each_point_to_do_by_hand_can_be_checked_again_except_a_dated_fact() => UiThread.Run(() =>
    {
        var byHand = TestBench.Finding("M06.main", FindingStatus.Problem, fixable: false) with { Title = "À la main", SettingsPage = "ms-settings:display", Severity = Severity.High };
        var dated = TestBench.Finding("M02.bluescreens", FindingStatus.Problem, fixable: false) with { Title = "Écrans bleus", Severity = Severity.Critical };
        var orange = TestBench.Finding("M06.orange", FindingStatus.Warning, fixable: false) with { Title = "À surveiller" };
        var model = new SimpleHomeViewModel();
        SimpleLine? asked = null;
        model.Recheck = line =>
        {
            asked = line;
            return Task.CompletedTask;
        };
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Essai", [byHand, dated, orange], TimeSpan.Zero)], null), string.Empty, Day, estimated: false);

        Assert.True(model.UrgentLines.Single(l => l.Title == "À la main").HasRecheck);
        Assert.False(model.UrgentLines.Single(l => l.Title == "Écrans bleus").HasRecheck);
        Assert.Equal("C'est fait, vérifiez : À la main", model.UrgentLines.Single(l => l.Title == "À la main").RecheckName);

        // Dans le bloc rouge : un seul bouton, pour le seul point qui se règle à la main ; il relit ce point, sans rien d'autre.
        var (_, buttons) = Render(model);
        var red = Assert.Single(buttons, b => Equals(b.Content, "C'est fait, vérifiez"));
        Assert.Equal("C'est fait, vérifiez : À la main", AutomationProperties.GetName(red));
        red.Command.Execute(null);
        Assert.Equal("M06.main", asked!.FindingId);
        Assert.Equal("M06", asked.ModuleId);

        // Sur la page : un bouton par ligne qui se relit, jamais sur le fait daté.
        model.DoItYourselfCommand.Execute(null);
        (_, buttons) = Render(model);
        var names = buttons.Where(b => Equals(b.Content, "C'est fait, vérifiez")).Select(AutomationProperties.GetName).Order().ToList();
        Assert.Equal(["C'est fait, vérifiez : À la main", "C'est fait, vérifiez : À surveiller"], names);
        return Task.CompletedTask;
    });

    /// <summary>Une ligne sans aucun bouton mène à son constat ; les autres n'ont pas un bouton de plus, ni le bloc rouge.</summary>
    [Fact]
    public void Only_a_line_without_any_button_leads_to_its_finding() => UiThread.Run(() =>
    {
        static Finding Point(string id, string title) => TestBench.Finding(id, FindingStatus.Problem, fixable: false) with { Title = title, Severity = Severity.High };
        Finding[] findings =
        [
            Point("M02.bluescreens", "Sans bouton"),
            Point("M02.disk-errors", "Page web") with { Advice = "Lisez la page https://example.org/aide pour la suite." },
            Point("M02.minidumps", "Page de Windows") with { SettingsPage = "ms-settings:display" },
            Point("M06.main", "À relire"),
        ];
        var model = new SimpleHomeViewModel();
        List<string> asked = [];
        model.SeeFinding = line =>
        {
            asked.Add(line.ModuleId + " " + line.FindingId);
            return Task.CompletedTask;
        };
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M02", "Essai", findings, TimeSpan.Zero)], null), string.Empty, Day, estimated: false);
        Assert.Equal(4, model.DoItYourselfLines.Count);

        var (_, buttons) = Render(model);
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Voir le constat"));

        model.DoItYourselfCommand.Execute(null);
        (_, buttons) = Render(model);
        var finding = Assert.Single(buttons, b => Equals(b.Content, "Voir le constat"));
        Assert.Equal("Voir le constat : Sans bouton", AutomationProperties.GetName(finding));
        finding.Command.Execute(null);
        Assert.Equal(["M02 M02.bluescreens"], asked);
        return Task.CompletedTask;
    });

    /// <summary>Après un test sans droits, aucune correction n'est préparée : le bloc du haut garde la phrase du conseil qui dit que MAUS peut faire le changement.</summary>
    [Fact]
    public void A_red_problem_keeps_the_sentence_that_offers_the_fix_after_a_test_without_rights() => UiThread.Run(() =>
    {
        const string offer = " MAUS peut faire ce changement pour vous, une fois l'audit relancé avec les droits administrateur.";
        var context = new AuditContext
        {
            Windows = new Maus.Core.Platform.WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 1000),
            Hardware = new Maus.Core.Hardware.HardwareProfile { FormFactor = Maus.Core.Hardware.FormFactor.Desktop },
            Cim = null!,
            Registry = null!,
            Commands = null!,
            IsElevated = false,
        };
        var simple = (TestBench.Finding("M01.court", FindingStatus.Problem, fixable: false) with { Title = "Court", Advice = "Retirer ce réglage, puis refaire le test." }).OfferFix(context);
        var wordy = TestBench.Finding("M01.long", FindingStatus.Problem, fixable: false) with { Title = "Long", Advice = "Retirer ce réglage." + offer + " " + new string('a', 200) + "." };
        var model = new SimpleHomeViewModel();
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M01", "Essai", [simple, wordy], TimeSpan.Zero)], null), string.Empty, Day, estimated: true);

        Assert.Equal("Retirer ce réglage, puis refaire le test." + offer, model.UrgentLines.Single(l => l.Title == "Court").Advice);
        Assert.Equal("Retirer ce réglage." + offer, model.UrgentLines.Single(l => l.Title == "Long").Advice);
        return Task.CompletedTask;
    });

    [Fact]
    public void Do_it_yourself_lists_what_was_seen_and_what_to_do() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 1, optimize: 0, doItYourself: 2);

        model.DoItYourselfCommand.Execute(null);
        var (texts, buttons) = Render(model);

        Assert.Equal(SimpleStep.DoItYourself, model.Step);
        Assert.Contains("À faire vous-même", texts);
        Assert.Contains("À la main 2", texts);
        Assert.Contains("Faites ceci 1", texts);
        Assert.Equal("À la main 1", model.DoItYourselfLines[0].ToString());
        var back = buttons.Single(b => Equals(b.Content, "Retour"));
        back.Command.Execute(null);
        Assert.Equal(SimpleStep.Results, model.Step);
        return Task.CompletedTask;
    });

    [Fact]
    public void Do_it_yourself_shows_the_state_the_callout_and_the_pages_to_open() => UiThread.Run(() =>
    {
        var finding = TestBench.Finding("M06.d", fixable: false) with
        {
            Title = "À la main",
            Advice = "Voyez la page officielle : https://www.example.com/aide/page.",
            SettingsPage = "ms-settings:display",
            Callout = "À lire avant. Clé : https://learn.microsoft.com/cle",
        };
        var plain = TestBench.Finding("M06.e", fixable: false) with { Title = "Sans rien", Current = null, Expected = null };
        var model = new SimpleHomeViewModel();
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M06", "Effets visuels", [finding, plain], TimeSpan.Zero)], []), string.Empty, Day, estimated: false);

        model.DoItYourselfCommand.Execute(null);
        var (texts, buttons) = Render(model);

        Assert.Contains(texts, t => t.StartsWith(TestBench.Shown("Constaté : valeur lue"), StringComparison.Ordinal) && t.EndsWith("Pourquoi", StringComparison.Ordinal));
        Assert.Contains("Pourquoi", texts);

        // L'encadré se lit avant le conseil ; les adresses sont réduites au nom du site, chacune avec son bouton.
        var callout = texts.IndexOf(TestBench.Shown("À lire avant. Clé : learn.microsoft.com"));
        var advice = texts.IndexOf(TestBench.Shown("Voyez la page officielle : www.example.com."));
        Assert.InRange(callout, 0, advice - 1);
        Assert.Single(buttons, b => Equals(b.Content, "Ouvrir dans Windows"));
        Assert.Equal(2, buttons.Count(b => Equals(b.Content, "Ouvrir la page web")));
        Assert.Equal("https://www.example.com/aide/page", model.DoItYourselfLines[0].Link!.AbsoluteUri);
        Assert.Equal("https://learn.microsoft.com/cle", model.DoItYourselfLines[0].CalloutLink!.AbsoluteUri);
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Voir la correction"));
        return Task.CompletedTask;
    });

    [Fact]
    public void Do_it_yourself_offers_the_page_of_microsoft_for_a_kb_number() => UiThread.Run(() =>
    {
        var finding = TestBench.Finding("M03.failed-updates", fixable: false) with { Current = "Mise à jour (KB5127648) : 3 échecs" };
        var model = new SimpleHomeViewModel();
        model.ShowResults(SimpleVerdict.From([new ModuleResult("M03", "Mises à jour", [finding], TimeSpan.Zero)], []), string.Empty, Day, estimated: false);

        model.DoItYourselfCommand.Execute(null);
        var (texts, buttons) = Render(model);

        Assert.Single(buttons, b => Equals(b.Content, "Lire la page de Microsoft (KB5127648)"));
        Assert.Contains(Ui.MicrosoftPagesNote, texts);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_point_with_a_fix_left_to_the_user_offers_to_see_it() => UiThread.Run(() =>
    {
        var finding = TestBench.Finding("M06.choix", FindingStatus.Problem) with { Title = "Au choix" };
        ModuleResult[] results = [new("M06", "Effets visuels", [finding, TestBench.Finding("M06.sans", fixable: false)], TimeSpan.Zero)];
        var changes = new[] { TestBench.Change("M06.choix", recommended: false) };
        var model = new SimpleHomeViewModel();
        Finding? seen = null;
        model.SeeFix = f =>
        {
            seen = f;
            return Task.CompletedTask;
        };
        model.ShowResults(SimpleVerdict.From(results, changes), string.Empty, Day, estimated: false);

        model.DoItYourselfCommand.Execute(null);
        var (texts, buttons) = Render(model);

        Assert.DoesNotContain(texts, t => t.Contains("ne peut pas", StringComparison.Ordinal));
        Assert.Single(texts, SimpleHomeViewModel.FixExistsText);
        buttons.Single(b => Equals(b.Content, "Voir la correction")).Command.Execute(null);
        Assert.Same(finding, seen);

        // PC où MAUS n'applique aucune correction, ou corrections pas encore préparées : rien n'est proposé.
        model.ShowResults(SimpleVerdict.From(results, changes, fixesBlocked: true), string.Empty, Day, estimated: false);
        Assert.All(model.DoItYourselfLines, l => Assert.False(l.HasFix));
        model.ShowResults(SimpleVerdict.From([new("M06", "Effets visuels", [finding with { Fixable = false }], TimeSpan.Zero)], null), string.Empty, Day, estimated: true);
        Assert.False(Assert.Single(model.DoItYourselfLines).HasFix);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_confirmation_sheet_is_checked_in_advance_and_applies_only_what_stays_checked() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 1, optimize: 3);
        PrepareWith(model, 3);
        (SimpleFamily Family, List<string> Titles)? applied = null;
        model.Apply = (family, lines) =>
        {
            applied = (family, lines.Select(l => l.Title).ToList());
            return Task.CompletedTask;
        };

        model.OptimizeCommand.Execute(null);
        Assert.Equal(SimpleStep.Confirm, model.Step);
        Assert.Null(applied);

        model.NotNowCommand.Execute(null);
        Assert.Equal(SimpleStep.Results, model.Step);
        Assert.Null(applied);

        model.OptimizeCommand.Execute(null);
        var (texts, buttons) = Render(model);
        Assert.Contains("Faire 3 optimisations", texts);
        Assert.Contains(TestBench.Shown("Avant, MAUS essaie de créer un point de restauration de Windows et vous prévient s'il n'y arrive pas. Ce qui est marqué « annulable » peut être défait ensuite."), texts);
        Assert.Contains("annulable", texts);
        Assert.Equal(AllChecked, Checks);
        Assert.Equal(AllTitles, model.ConfirmLines.Select(l => l.Title));
        Assert.Same(model.NotNowCommand, buttons.Single(b => Equals(b.Content, "Pas maintenant")).Command);
        var confirm = buttons.Single(b => Equals(b.Content, "Optimiser maintenant"));
        Assert.Same(model.ConfirmCommand, confirm.Command);

        // Décocher une ligne la retire, et le titre suit.
        model.ConfirmLines[1].IsChecked = false;
        Assert.Equal("Faire 2 optimisations", model.ConfirmTitle);
        confirm.Command.Execute(null);
        Assert.NotNull(applied);
        Assert.Equal(SimpleFamily.Optimize, applied!.Value.Family);
        Assert.Equal(KeptTitles, applied.Value.Titles);
        return Task.CompletedTask;
    });

    /// <summary>Ce qu'une ligne de la feuille affiche sous son titre, un lecteur d'écran l'entend aussi, entier et dans le même ordre : le gain vient juste après la raison.</summary>
    [Fact]
    public void The_sheet_line_says_what_the_fix_brings_under_its_reason_and_for_screen_readers() => UiThread.Run(() =>
    {
        const string WarningGlyph = "\uE7BA";
        var model = WithResults(repair: 0, optimize: 2);
        model.Prepare = family =>
        {
            model.OpenConfirm(
                family,
                [
                    new SimpleRow("Optimisation 1", "Parce que", warning: "Attention à ceci.", effect: "Effet après redémarrage du PC.", risk: "À savoir : ceci.", gain: "Gain : plus de confidentialité, sans gain de vitesse."),
                    new SimpleRow("Optimisation 2", "Parce que"),
                ]);
            return Task.CompletedTask;
        };

        model.OptimizeCommand.Execute(null);
        var (texts, _) = Render(model);

        string[] shown = [.. texts.Skip(texts.IndexOf("Optimisation 1") + 1).TakeWhile(t => t != "Optimisation 2").Where(t => t != WarningGlyph)];
        string[] expected = ["Parce que", TestBench.Shown("Gain : plus de confidentialité, sans gain de vitesse."), TestBench.Shown("À savoir : ceci."), "Attention à ceci.", "Effet après redémarrage du PC."];
        Assert.Equal(expected, shown);
        Assert.Equal(string.Join(" ", shown), model.ConfirmLines[0].Help);

        // Sans gain écrit : ni ligne vide à l'écran, ni mot de plus à entendre.
        Assert.False(model.ConfirmLines[1].HasGain);
        Assert.Equal("Parce que", model.ConfirmLines[1].Help);
        Assert.DoesNotContain(texts, string.IsNullOrWhiteSpace);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_sheet_is_the_only_confirmation_so_it_says_what_must_be_read_before() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 2, optimize: 0);
        model.Prepare = family =>
        {
            model.OpenConfirm(
                family,
                [
                    new SimpleRow("Réparation 1", "Parce que", undoable: true, warning: "Attention à ceci.", effect: "Effet après redémarrage du PC.", risk: "À savoir : ceci."),
                    new SimpleRow("Réparation 2", "Parce que", undoable: true),
                ],
                policyNotice: "Avis sur les stratégies.");
            return Task.CompletedTask;
        };

        model.RepairCommand.Execute(null);
        var (texts, _) = Render(model);

        // Ce qu'elle peut faire perdre, l'avertissement de la correction, le moment de son effet, l'avis sur les stratégies de Windows et le rappel légal.
        Assert.Contains(TestBench.Shown("À savoir : ceci."), texts);
        Assert.Contains("Attention à ceci.", texts);
        Assert.Contains("Effet après redémarrage du PC.", texts);
        Assert.Contains("Avis sur les stratégies.", texts);
        Assert.Contains(SimpleHomeViewModel.ChangeReminderText, texts);
        Assert.StartsWith(TestBench.Shown("Rappel : MAUS est fourni sans garantie."), SimpleHomeViewModel.ChangeReminderText, StringComparison.Ordinal);

        // Un lecteur d'écran entend la même chose sous le titre de la ligne.
        Assert.Equal(TestBench.Shown("Parce que À savoir : ceci. Attention à ceci. Effet après redémarrage du PC."), model.ConfirmLines[0].Help);
        Assert.Equal("Parce que", model.ConfirmLines[1].Help);

        // Sans stratégie ni avertissement : le rappel reste, l'avis disparaît.
        model.NotNowCommand.Execute(null);
        PrepareWith(model, 2);
        model.RepairCommand.Execute(null);
        (texts, _) = Render(model);
        Assert.False(model.HasConfirmPolicyNotice);
        Assert.DoesNotContain("Avis sur les stratégies.", texts);
        Assert.DoesNotContain("Attention à ceci.", texts);
        Assert.Contains(SimpleHomeViewModel.ChangeReminderText, texts);
        return Task.CompletedTask;
    });

    [Fact]
    public void Without_a_connected_action_nothing_is_applied_and_nothing_breaks() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 2, optimize: 0);

        // Sans préparation branchée, « Réparer » n'ouvre rien.
        model.RepairCommand.Execute(null);
        Assert.Equal(SimpleStep.Results, model.Step);

        PrepareWith(model, 2);
        model.RepairCommand.Execute(null);
        Assert.Equal("Faire 2 réparations", model.ConfirmTitle);
        foreach (var line in model.ConfirmLines)
        {
            line.IsChecked = false;
        }

        Assert.False(model.CanConfirm);
        var called = false;
        model.Apply = (_, _) =>
        {
            called = true;
            return Task.CompletedTask;
        };
        model.ConfirmCommand.Execute(null);
        Assert.False(called);

        model.Apply = null;
        model.ConfirmLines[0].IsChecked = true;
        model.ConfirmCommand.Execute(null);
        model.StartTestCommand.Execute(null);
        model.UndoCommand.Execute(null);
        Assert.Equal(SimpleStep.Confirm, model.Step);

        // Une famille vide n'ouvre pas de feuille, et une feuille sans ligne non plus.
        model.NotNowCommand.Execute(null);
        model.OptimizeCommand.Execute(null);
        Assert.Equal(SimpleStep.Results, model.Step);
        model.OpenConfirm(SimpleFamily.Repair, []);
        Assert.Equal(SimpleStep.Results, model.Step);
        return Task.CompletedTask;
    });

    [Fact]
    public void Working_and_done_screens_say_what_happened() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 2, optimize: 1);
        model.BeginWork("Réparation en cours…");

        var (working, workingButtons) = Render(model);
        Assert.Contains("Réparation en cours…", working);
        Assert.Empty(workingButtons);

        // L'étape en cours, sous le titre ; elle ne reste pas pour le travail suivant.
        model.WorkingDetail = "Vérification par un nouvel audit";
        (working, _) = Render(model);
        Assert.Contains("Vérification par un nouvel audit", working);
        model.BeginWork("Réparation en cours…");
        Assert.False(model.HasWorkingDetail);

        model.ShowDone(SimpleFamily.Repair, 2, 0, canUndo: true);
        var (texts, buttons) = Render(model);
        Assert.Contains("C'est fait", texts);
        Assert.Contains("2 réparations faites.", texts);
        Assert.True(model.IsDoneGood);
        Assert.True(model.ShowConfetti);
        Assert.DoesNotContain("nouveau contrôle", model.DoneText, StringComparison.Ordinal);
        Assert.Same(model.SeeRemainingCommand, buttons[0].Command);
        Assert.Equal("Voir ce qu'il reste", buttons[0].Content);
        Assert.Same(model.RetestCommand, buttons.Single(b => Equals(b.Content, "Refaire le test")).Command);
        Assert.Same(model.UndoCommand, buttons.Single(b => Equals(b.Content, "Annuler ces réparations")).Command);
        Assert.Same(model.SaveReportCommand, buttons.Single(b => Equals(b.Content, "Enregistrer le rapport (HTML)")).Command);
        Assert.Contains(TestBench.Shown("Vous pourrez encore annuler plus tard : « Plus d'outils », puis « Historique »."), texts);
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Redémarrer l'Explorateur"));

        // L'Explorateur à redémarrer : la phrase et le bouton, sans rien retirer à la réussite.
        model.ShowDone(SimpleFamily.Repair, 2, 0, canUndo: true, effect: ChangeEffect.ExplorerRestart);
        (texts, buttons) = Render(model);
        Assert.Contains("C'est fait", texts);
        Assert.Contains("Certaines corrections seront visibles après redémarrage de l'Explorateur (bouton ci-dessous).", texts);
        Assert.Same(model.RestartExplorerCommand, buttons.Single(b => Equals(b.Content, "Redémarrer l'Explorateur")).Command);

        // Une correction sans effet : nommée avec sa raison, sans coche ni confettis.
        model.ShowDone(SimpleFamily.Repair, 1, 0, canUndo: true, noEffect: 1, details: ["Barre des tâches : écrit, mais sans effet."]);
        (texts, _) = Render(model);
        Assert.Contains("C'est terminé", texts);
        Assert.Contains("Barre des tâches : écrit, mais sans effet.", texts);
        Assert.False(model.IsDoneGood);
        Assert.False(model.ShowConfetti);

        // Vérification impossible : le constat gardé date d'avant les corrections, seul « Refaire le test » est proposé.
        model.ShowDone(SimpleFamily.Repair, 2, 0, canUndo: true, verified: false);
        (texts, buttons) = Render(model);
        Assert.Contains("C'est terminé", texts);
        Assert.Same(model.RetestCommand, buttons[0].Command);
        Assert.Single(buttons, b => Equals(b.Content, "Refaire le test"));
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Voir ce qu'il reste"));

        // Une correction que MAUS ne proposait plus : ni faite, ni en échec, mais dite.
        model.ShowDone(SimpleFamily.Repair, 2, 0, canUndo: true, leftOut: 1);
        Assert.Equal("2 réparations faites." + Environment.NewLine + "1 correction n'a pas été appliquée : le nouveau contrôle ne la propose plus.", model.DoneText);

        // Une correction a échoué : « C'est terminé », et l'échec est dit.
        model.ShowDone(SimpleFamily.Optimize, 1, 1, canUndo: true);
        (texts, buttons) = Render(model);
        Assert.Contains("C'est terminé", texts);
        Assert.DoesNotContain("C'est fait", texts);

        // Jamais de coche verte ni de confettis sur un échec : le dessin de fin passe au point d'exclamation.
        Assert.False(model.IsDoneGood);
        Assert.False(model.ShowConfetti);
        Assert.Contains("1 optimisation faite.", texts);
        Assert.Contains("1 optimisation n'a pas pu être faite.", texts);
        Assert.Contains(buttons, b => Equals(b.Content, "Annuler cette optimisation"));

        // Une seconde, écrite mais sans effet, s'annule avec elle : le bouton le dit.
        model.ShowDone(SimpleFamily.Optimize, 1, 0, canUndo: true, noEffect: 1);
        Assert.Equal("Annuler ces optimisations", model.UndoText);
        model.ShowDone(SimpleFamily.Repair, 1, 0, canUndo: true);
        Assert.Equal("Annuler cette réparation", model.UndoText);

        // Rien n'a pu être fait : rien à annuler.
        model.ShowDone(SimpleFamily.Repair, 0, 2, canUndo: false);
        (texts, buttons) = Render(model);
        Assert.Contains("C'est terminé", texts);
        Assert.Contains("2 réparations n'ont pas pu être faites.", texts);
        Assert.False(model.IsDoneGood);
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Annuler ces réparations"));

        // De retour sur le constat, l'annulation reste proposée tant qu'il y a quelque chose à annuler.
        model.ShowDone(SimpleFamily.Optimize, 1, 0, canUndo: true);
        model.Step = SimpleStep.Results;
        (_, buttons) = Render(model);
        Assert.Same(model.UndoCommand, buttons.Single(b => Equals(b.Content, "Annuler les dernières optimisations")).Command);
        model.CanUndo = false;
        (_, buttons) = Render(model);
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Annuler les dernières optimisations"));
        return Task.CompletedTask;
    });

    /// <summary>Ce qu'un lecteur d'écran dit en arrivant sur chaque étape : le titre et ses nombres, jamais la liste.</summary>
    [Fact]
    public void Each_step_is_said_in_one_sentence_with_its_numbers()
    {
        var model = new SimpleHomeViewModel();
        Assert.Null(model.StepAnnouncement);
        model.BeginTest(canStop: true);
        Assert.Equal("MAUS regarde votre PC…", model.StepAnnouncement);

        model.ShowResults(Verdict(repair: 3, optimize: 2, doItYourself: 0), "Score : 72 sur 100.", Day, estimated: true);

        // Le verdict reçoit le clavier : le lecteur d'écran le lit déjà.
        Assert.Equal("3 points à voir, MAUS devrait pouvoir les réparer", model.Verdict);
        Assert.Null(model.StepAnnouncement);

        model.OpenConfirm(SimpleFamily.Repair, [Row("Une"), Row("Deux")]);
        Assert.Equal("Faire 2 réparations.", model.StepAnnouncement);

        model.BeginWork("Réparation en cours…");
        Assert.Equal("Réparation en cours…", model.StepAnnouncement);
        model.WorkingDetail = "Vérification par un nouvel audit";
        Assert.Equal("Réparation en cours… Vérification par un nouvel audit.", model.StepAnnouncement);

        model.ShowDone(SimpleFamily.Repair, 2, 0, canUndo: true);
        Assert.Equal("C'est fait. 2 réparations faites.", model.StepAnnouncement);

        // Un échec et un redémarrage à faire sont dits ; les lignes de détail se lisent ensuite, à la demande.
        model.ShowDone(SimpleFamily.Repair, 2, 1, canUndo: true, effect: ChangeEffect.Restart, details: ["Barre des tâches : accès refusé."]);
        Assert.Equal(TestBench.Shown("C'est terminé. 2 réparations faites. 1 réparation n'a pas pu être faite. Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour que toutes les corrections prennent effet."), model.StepAnnouncement);

        // Une correction sans effet a son propre nombre, avec ou sans échec à côté.
        model.ShowDone(SimpleFamily.Repair, 1, 0, canUndo: true, noEffect: 1, details: ["Barre des tâches : écrit, mais sans effet."]);
        Assert.Equal("C'est terminé. 1 réparation faite. Attention : 1 correction écrite mais sans effet d'après le nouvel audit (détails ci-dessous).", model.StepAnnouncement);
        model.ShowDone(SimpleFamily.Repair, 1, 2, canUndo: true, noEffect: 1, details: ["Une.", "Deux.", "Trois."]);
        Assert.Equal("C'est terminé. 1 réparation faite. 2 réparations n'ont pas pu être faites. Attention : 1 correction écrite mais sans effet d'après le nouvel audit (détails ci-dessous).", model.StepAnnouncement);

        // Un échec ne cache pas non plus l'audit de vérification qui n'a pas pu se faire.
        model.ShowDone(SimpleFamily.Repair, 1, 1, canUndo: true, verified: false, details: ["Une.", "Deux."]);
        Assert.StartsWith("C'est terminé. 1 réparation faite. 1 réparation n'a pas pu être faite. L'audit de vérification a échoué", model.StepAnnouncement, StringComparison.Ordinal);

        // Le titre de cette page reçoit le clavier : le lecteur d'écran le lit déjà.
        model.Step = SimpleStep.DoItYourself;
        Assert.Null(model.StepAnnouncement);
    }

    [Fact]
    public void Back_on_the_results_a_sentence_says_why() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 1, optimize: 0);
        model.BeginWork("MAUS prépare les réparations…");

        model.BackToResults("Rien n'a été changé.");
        var (texts, _) = Render(model);

        Assert.Equal(SimpleStep.Results, model.Step);
        Assert.Contains("Rien n'a été changé.", texts);

        // Sans constat déjà montré, retour à l'écran de départ.
        var fresh = new SimpleHomeViewModel();
        fresh.BackToResults("Droits refusés.");
        Assert.Equal(SimpleStep.Ready, fresh.Step);
        Assert.True(fresh.HasNotice);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_sentence_for_one_step_leaves_with_it_and_an_answer_stays()
    {
        var model = WithResults(repair: 1, optimize: 0);
        model.SayDuringStep("Attendez la fin.");
        Assert.Equal("Attendez la fin.", model.Notice);
        model.DoItYourselfCommand.Execute(null);
        Assert.Null(model.Notice);

        model.SayDuringStep("Attendez la fin.");
        model.Notice = "Une réponse.";
        model.BackCommand.Execute(null);
        Assert.Equal("Une réponse.", model.Notice);

        // Elle ne remplace que le temps de son étape la phrase qui était là.
        model.SayDuringStep("Attendez la fin.");
        Assert.Equal("Attendez la fin.", model.Notice);
        Assert.Equal("Une réponse.", model.LastingNotice);
        model.DoItYourselfCommand.Execute(null);
        Assert.Equal("Une réponse.", model.Notice);
        model.SayDuringStep("Attendez la fin.");
        model.EndStepNotice();
        Assert.Equal("Une réponse.", model.Notice);
    }

    [Fact]
    public void The_report_is_offered_at_the_end_only_when_the_last_audit_is_the_one_after_the_fixes() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 1, optimize: 0);
        model.ShowDone(SimpleFamily.Repair, 1, 0, canUndo: true);
        Assert.Contains(Render(model).Buttons, b => Equals(b.Content, Ui.SaveReport));

        model.ShowDone(SimpleFamily.Repair, 1, 0, canUndo: true, verified: false);
        Assert.DoesNotContain(Render(model).Buttons, b => Equals(b.Content, Ui.SaveReport));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_results_keep_the_explorer_button_while_fixes_wait_for_it() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 1, optimize: 0);
        Assert.DoesNotContain(Render(model).Buttons, b => Equals(b.Content, Ui.RestartExplorer));

        model.MustRestartExplorer = true;
        Assert.Contains(Render(model).Buttons, b => Equals(b.Content, Ui.RestartExplorer));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_last_test_date_is_given_once_known() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();
        Assert.Equal("Dernier test : jamais", model.LastTestText);

        model.LastTest = Day;
        Assert.Equal("Dernier test : " + Day.LocalDateTime.ToString("g", Maus.Core.Localization.Texts.Culture), model.LastTestText);

        // Le constat dit aussi de quand il date : MAUS peut rester ouvert plusieurs jours.
        var results = WithResults(repair: 1, optimize: 0);
        Assert.Equal(SimpleStep.Results, results.Step);
        Assert.Contains(results.LastTestText, Render(results).Texts);
        Assert.Equal(model.LastTestText, results.LastTestText);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_problems_of_the_weekly_audit_come_before_the_button_and_a_marked_point_is_explained() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel
        {
            WeeklyProblems = ["Antivirus", "Pare-feu", "Disque", "Sauvegarde"],
            WeeklyProblemsTitle = "Dernier audit : audit de la semaine du 07/12/2026 12:00",
        };

        var (texts, buttons) = Render(model);

        Assert.Contains("Dernier audit : audit de la semaine du 07/12/2026 12:00", texts);
        Assert.Contains(SimpleHomeViewModel.WeeklyProblemsIntro, texts);
        Assert.Contains("Antivirus", texts);
        Assert.Contains("Disque", texts);
        Assert.DoesNotContain("Sauvegarde", texts);
        Assert.Contains("… et 1 autre", texts);
        Assert.Contains(buttons, b => Equals(b.Content, "Tester mon PC"));

        // Après un test, son constat prend la place ; la phrase sur les marques « voulu » ne vient que si elle est utile.
        model.ShowResults(Verdict(1, 0), string.Empty, Day, estimated: true);
        (texts, _) = Render(model);
        Assert.DoesNotContain("Antivirus", texts);
        Assert.DoesNotContain("Vos marques", texts);
        model.WantedNote = "Vos marques";
        (texts, _) = Render(model);
        Assert.Contains("Vos marques", texts);

        // Sans rien de l'audit de la semaine : pas de carte.
        (texts, _) = Render(new SimpleHomeViewModel());
        Assert.DoesNotContain(SimpleHomeViewModel.WeeklyProblemsIntro, texts);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_home_gives_the_date_of_the_last_fixes_with_a_way_to_the_history_and_only_there() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();
        var opened = 0;
        model.SeeHistory = () =>
        {
            opened++;
            return Task.CompletedTask;
        };

        // Aucune correction gardée : ni phrase, ni bouton.
        var (texts, buttons) = Render(model);
        Assert.False(model.ShowLastFix);
        Assert.Equal(string.Empty, model.LastFixText);
        Assert.DoesNotContain(texts, t => t.StartsWith("Dernières corrections", StringComparison.Ordinal));
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Voir l'Historique"));

        // La date, et le bouton qui mène à la page où l'on annule : il ne défait rien lui-même.
        model.LastFix = Day;
        var expected = "Dernières corrections : " + Day.LocalDateTime.ToString("g", Maus.Core.Localization.Texts.Culture);
        Assert.Equal(expected, model.LastFixText);
        (texts, buttons) = Render(model);
        Assert.Contains(expected, texts);
        var button = buttons.Single(b => Equals(b.Content, "Voir l'Historique"));
        Assert.Same(model.SeeHistoryCommand, button.Command);
        button.Command.Execute(null);
        Assert.Equal(1, opened);

        // Ni sur le constat, ni sur la fin d'une réparation : seulement sur l'accueil.
        model.ShowResults(Verdict(1, 0), "Score : 72 sur 100.", Day, estimated: false);
        (texts, buttons) = Render(model);
        Assert.DoesNotContain(texts, t => t.StartsWith("Dernières corrections", StringComparison.Ordinal));
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Voir l'Historique"));
        model.ShowDone(SimpleFamily.Repair, 1, 0, canUndo: true);
        Assert.False(model.ShowLastFix);
        model.Reset();
        Assert.True(model.ShowLastFix);

        // Plus rien à annuler : la ligne disparaît.
        model.LastFix = null;
        (texts, buttons) = Render(model);
        Assert.DoesNotContain(texts, t => t.StartsWith("Dernières corrections", StringComparison.Ordinal));
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Voir l'Historique"));
        return Task.CompletedTask;
    });

    /// <summary>Un redémarrage encore attendu se lit sur l'accueil et sur le constat, qui peut ne pas dire l'effet réel ; pas pendant un test.</summary>
    [Fact]
    public void The_home_and_the_results_remind_of_a_restart_still_due() => UiThread.Run(() =>
    {
        const string Note = "Redémarrage à faire";
        var model = new SimpleHomeViewModel();
        Assert.DoesNotContain(Note, Render(model).Texts);

        model.RestartNote = Note;
        Assert.False(model.ShowLastFix);
        Assert.Contains(Note, Render(model).Texts);

        model.BeginTest(canStop: true);
        Assert.DoesNotContain(Note, Render(model).Texts);
        model.ShowResults(Verdict(1, 0), "Score : 72 sur 100.", Day, estimated: false);
        Assert.Contains(Note, Render(model).Texts);

        model.Reset();
        Assert.Contains(Note, Render(model).Texts);
        model.RestartNote = null;
        Assert.DoesNotContain(Note, Render(model).Texts);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_end_lists_what_was_changed_open_up_to_five_lines_and_folded_beyond() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();

        // Rien de changé à nommer : pas de volet.
        model.ShowDone(SimpleFamily.Repair, 0, 1, canUndo: false, details: ["Barre des tâches : accès refusé."]);
        Assert.False(model.HasDoneChanged);
        Assert.Equal(["Barre des tâches : accès refusé."], model.DoneDetails);

        // Jusqu'à cinq lignes : dépliée, sous les échecs qui restent dans leur encadré.
        string[] five = ["Une", "Deux", "Trois", "Quatre", "Cinq"];
        model.ShowDone(SimpleFamily.Repair, 5, 1, canUndo: true, details: ["Barre des tâches : accès refusé."], changed: five);
        Assert.True(model.HasDoneChanged);
        Assert.Equal("Ce que MAUS a changé (5)", model.DoneChangedHeading);
        Assert.Equal(five, model.DoneChanged);
        Assert.True(model.DoneChangedOpen);
        var (texts, _) = Render(model);
        Assert.Contains("Ce que MAUS a changé (5)", texts);
        Assert.All(five, line => Assert.Contains(line, texts));
        Assert.True(texts.IndexOf("Barre des tâches : accès refusé.") < texts.IndexOf("Ce que MAUS a changé (5)"));

        // Au-delà : repliée, avec son titre et son nombre.
        string[] six = [.. five, "Six"];
        model.ShowDone(SimpleFamily.Repair, 6, 0, canUndo: true, changed: six);
        Assert.False(model.DoneChangedOpen);
        (texts, _) = Render(model);
        Assert.Contains("Ce que MAUS a changé (6)", texts);
        Assert.DoesNotContain("Six", texts);

        // Dépliée par la personne.
        model.DoneChangedOpen = true;
        (texts, _) = Render(model);
        Assert.Contains("Six", texts);
        return Task.CompletedTask;
    });

    /// <summary>Les cases visibles du dernier rendu, cochées ou non.</summary>
    private static List<bool> Checks { get; set; } = [];

    /// <summary>Rend l'écran hors écran (Left = -4000) et rend les textes et les boutons visibles.</summary>
    private static (List<string> Texts, List<Button> Buttons) Render(SimpleHomeViewModel model)
    {
        var panel = LoadScreen();
        var window = new Window
        {
            Content = panel,
            DataContext = model,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -4000,
            Width = 900,
            Height = 1400,
        };
        window.Show();
        window.UpdateLayout();
        Checks = Find<CheckBox>(window).Where(b => b.IsVisible).Select(b => b.IsChecked == true).ToList();
        var texts = Find<TextBlock>(window).Where(t => t.IsVisible).Select(t => t.Text).ToList();
        var buttons = Find<Button>(window).Where(b => b.IsVisible).ToList();
        window.Close();
        return (texts, buttons);
    }

    private static IEnumerable<T> Find<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (var inner in Find<T>(child))
            {
                yield return inner;
            }
        }
    }

    /// <summary>
    /// Le XAML de l'écran, lu hors compilation : le thème de l'application n'est là qu'avec le vrai démarrage, jamais lancé ici. Des
    /// styles vides, sous les mêmes noms, enveloppent l'écran (même méthode que pour les cartes de la page Suivi).
    /// </summary>
    private static FrameworkElement LoadScreen()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Maus.slnx")))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        var screen = Regex.Replace(
                File.ReadAllText(Path.Combine(folder.FullName, "src", "Maus.App", "Views", "SimpleHome.xaml"), Encoding.UTF8),
                @"clr-namespace:([\w.]+)""",
                $@"clr-namespace:$1;assembly={typeof(SimpleHomeViewModel).Assembly.GetName().Name}""")
            .Replace("x:Class=\"Maus.App.Views.SimpleHome\"", string.Empty, StringComparison.Ordinal);
        return (FrameworkElement)XamlReader.Parse(
            """
            <ContentControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:sys="clr-namespace:System;assembly=System.Runtime" xmlns:views="clr-namespace:Maus.App.Views;assembly=MAUS">
                <ContentControl.Resources>
                    <BooleanToVisibilityConverter x:Key="BoolToVisibility" />
                    <views:ScoreToBrushConverter x:Key="ScoreToBrush" />
                    <sys:Double x:Key="FontSizeSmall">12</sys:Double>
                    <sys:Double x:Key="FontSizeSectionTitle">20</sys:Double>
                    <sys:Double x:Key="FontSizeLead">15</sys:Double>
                    <sys:Double x:Key="FontSizeCardTitle">16</sys:Double>
                    <Style x:Key="Card" TargetType="Border" />
                    <Style x:Key="SoftCard" TargetType="Border" />
                    <Style x:Key="SoftButton" TargetType="Button" />
                    <Style x:Key="PrimaryButton" TargetType="Button" />
                    <Style x:Key="CardTitle" TargetType="TextBlock" />
                    <Style x:Key="PageTitle" TargetType="TextBlock" />
                    <Style x:Key="Muted" TargetType="TextBlock" />
                    <Style x:Key="QuietExpander" TargetType="Expander" />
                </ContentControl.Resources>
            """
            + screen[screen.IndexOf("<UserControl", StringComparison.Ordinal)..]
            + "</ContentControl>");
    }
}
