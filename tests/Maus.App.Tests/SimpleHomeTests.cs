using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Simple;

namespace Maus.App.Tests;

/// <summary>L'écran simple : chaque étape rendue hors écran avec un modèle rempli à la main, ses textes et ses boutons liés.</summary>
public sealed class SimpleHomeTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private static readonly string[] StepLabels = ["Windows et ses mises à jour", "Le démarrage", "Les disques", "La sécurité", "Le matériel"];

    private static readonly string[] StepStates = ["Fait", "Fait", "En cours", "À venir", "À venir"];

    private static readonly bool[] AllChecked = [true, true, true];

    private static readonly string[] KeptTitles = ["Optimisation 1", "Optimisation 3"];

    private static readonly string[] AllTitles = ["Optimisation 1", "Optimisation 2", "Optimisation 3"];

    private static SimpleRow Row(string title) => new(title, "Parce que " + title, undoable: true);

    /// <summary>Un constat rangé par SimpleVerdict, comme après un test sans droits (indication « corrigeable » des constats).</summary>
    private static SimpleVerdict Verdict(int repair, int optimize, int doItYourself = 2, int ok = 40, FindingStatus doItYourselfStatus = FindingStatus.Improvable)
    {
        var findings = new List<Finding>();
        findings.AddRange(Enumerable.Range(1, repair).Select(i => TestBench.Finding("M06.r" + i, FindingStatus.Problem) with { Title = "Réparation " + i }));
        findings.AddRange(Enumerable.Range(1, optimize).Select(i => TestBench.Finding("M06.o" + i) with { Title = "Optimisation " + i }));
        findings.AddRange(Enumerable.Range(1, doItYourself).Select(i =>
            TestBench.Finding("M06.d" + i, doItYourselfStatus, fixable: false) with { Title = "À la main " + i, Advice = "Faites ceci " + i }));
        findings.AddRange(Enumerable.Range(1, ok).Select(i => TestBench.Finding("M06.ok" + i, FindingStatus.Ok)));
        return SimpleVerdict.From([new ModuleResult("M06", "Effets visuels", findings, TimeSpan.Zero)], null);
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
        model.ShowResults(Verdict(repair, optimize, doItYourself, ok), "Score : 72 sur 100.", Day, estimated);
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
        Assert.Contains("Le reste de MAUS est juste là : corrections une par une, tests du matériel, benchmark, suivi de votre PC.", texts);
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

        // La barre est revenue : il n'y a plus rien à proposer.
        model.MoreToolsShown = true;
        Assert.False(model.ShowGoFurther);
        (texts, _) = Render(model);
        Assert.DoesNotContain("Envie d'aller plus loin ?", texts);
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
        model.ReportProgress(2, 45);

        var (texts, buttons) = Render(model);

        Assert.Contains("MAUS regarde votre PC…", texts);
        foreach (var label in StepLabels)
        {
            Assert.Contains(label, texts);
        }

        Assert.Contains("Le test ne change aucun réglage.", texts);
        Assert.Same(model.StopTestCommand, buttons.Single(b => Equals(b.Content, "Arrêter")).Command);
        Assert.DoesNotContain("Tester mon PC", buttons.Select(b => b.Content));
        // Le pictogramme dit l'état, pas seulement une couleur : fait, en cours, à venir.
        Assert.True(model.CheckSteps[1].IsDone);
        Assert.True(model.CheckSteps[2].IsCurrent);
        Assert.Equal(3, model.CheckSteps.Select(s => s.Icon).Distinct().Count());
        Assert.Equal(StepStates, model.CheckSteps.Select(s => s.StateText));
        Assert.Equal("Les disques : En cours", model.CheckSteps[2].ToString());
        Assert.Equal(45, model.Progress);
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

        Assert.Equal("5 choses à réparer, 4 à optimiser", model.Verdict);
        Assert.Contains(model.Verdict, texts);
        Assert.Contains("Le reste va bien : 40 points vérifiés.", texts);
        Assert.Contains("Score : 72 sur 100.", texts);

        // Le compte tombe juste : 5 sur la première carte ; 2 sur la seconde et 2 dans la bande, soit les 4 du titre.
        Assert.Contains("À réparer (5)", texts);
        Assert.Contains("Déjà dans le total du haut : 2 à optimiser.", texts);
        Assert.Contains("Ce qui ne va pas", texts);
        Assert.Contains("À optimiser (2)", texts);
        Assert.Contains("Ça marche, mais ça peut aller un peu mieux", texts);
        Assert.Contains("Réparation 3", texts);
        Assert.DoesNotContain("Réparation 4", texts);
        Assert.Contains("… et 2 autres", texts);
        Assert.Contains("Optimisation 2", texts);
        Assert.Same(model.RepairCommand, buttons.Single(b => Equals(b.Content, "Réparer (5)")).Command);
        Assert.Same(model.OptimizeCommand, buttons.Single(b => Equals(b.Content, "Optimiser (2)")).Command);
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
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Réparer (3)"));
        return Task.CompletedTask;
    });

    [Fact]
    public void A_healthy_pc_says_so_and_hides_the_empty_cards() => UiThread.Run(() =>
    {
        var model = WithResults(repair: 0, optimize: 0, doItYourself: 0, ok: 1);

        var (texts, buttons) = Render(model);

        Assert.Contains("Votre PC va bien : rien à réparer.", texts);
        Assert.Contains("Le reste va bien : 1 point vérifié.", texts);
        Assert.DoesNotContain(texts, t => t.StartsWith("À réparer", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, t => t.StartsWith("À optimiser", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, t => t.StartsWith("Déjà dans le total", StringComparison.Ordinal));
        Assert.DoesNotContain(SimpleHomeViewModel.PermissionText, texts);
        Assert.DoesNotContain(buttons, b => b.Content is string text && text.Contains("à faire vous-même", StringComparison.Ordinal));
        Assert.Contains(buttons, b => Equals(b.Content, "Voir tout le détail"));
        return Task.CompletedTask;
    });

    [Fact]
    public void A_problem_left_to_the_user_never_says_the_pc_is_fine() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();
        model.ShowResults(Verdict(repair: 0, optimize: 0, doItYourself: 1, ok: 10, doItYourselfStatus: FindingStatus.Problem), string.Empty, Day, estimated: false);

        var (texts, buttons) = Render(model);

        Assert.Equal("1 chose à réparer", model.Verdict);
        Assert.DoesNotContain("Votre PC va bien : rien à réparer.", texts);
        Assert.NotEqual(new SimpleHomeViewModel().VerdictIcon, model.VerdictIcon);
        Assert.Contains(buttons, b => Equals(b.Content, "1 chose à faire vous-même"));
        Assert.False(model.HasScore);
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

        Assert.Contains(texts, t => t.StartsWith("Constaté : valeur lue", StringComparison.Ordinal) && t.EndsWith("Pourquoi", StringComparison.Ordinal));
        Assert.Contains("Pourquoi", texts);

        // L'encadré se lit avant le conseil ; les adresses sont réduites au nom du site, chacune avec son bouton.
        var callout = texts.IndexOf("À lire avant. Clé : learn.microsoft.com");
        var advice = texts.IndexOf("Voyez la page officielle : www.example.com.");
        Assert.InRange(callout, 0, advice - 1);
        Assert.Single(buttons, b => Equals(b.Content, "Ouvrir dans Windows"));
        Assert.Equal(2, buttons.Count(b => Equals(b.Content, "Ouvrir la page web")));
        Assert.Equal("https://www.example.com/aide/page", model.DoItYourselfLines[0].Link!.AbsoluteUri);
        Assert.Equal("https://learn.microsoft.com/cle", model.DoItYourselfLines[0].CalloutLink!.AbsoluteUri);
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Voir la correction"));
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
        Assert.Contains("Optimiser 3 choses", texts);
        Assert.Contains("Avant, MAUS essaie de créer un point de restauration de Windows et vous prévient s'il n'y arrive pas. Ce qui est marqué « annulable » peut être défait ensuite.", texts);
        Assert.Contains("annulable", texts);
        Assert.Equal(AllChecked, Checks);
        Assert.Equal(AllTitles, model.ConfirmLines.Select(l => l.Title));
        Assert.Same(model.NotNowCommand, buttons.Single(b => Equals(b.Content, "Pas maintenant")).Command);
        var confirm = buttons.Single(b => Equals(b.Content, "Optimiser maintenant"));
        Assert.Same(model.ConfirmCommand, confirm.Command);

        // Décocher une ligne la retire, et le titre suit.
        model.ConfirmLines[1].IsChecked = false;
        Assert.Equal("Optimiser 2 choses", model.ConfirmTitle);
        confirm.Command.Execute(null);
        Assert.NotNull(applied);
        Assert.Equal(SimpleFamily.Optimize, applied!.Value.Family);
        Assert.Equal(KeptTitles, applied.Value.Titles);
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
                    new SimpleRow("Réparation 1", "Parce que", undoable: true, warning: "Attention à ceci.", effect: "effet après redémarrage du PC", risk: "À savoir : ceci."),
                    new SimpleRow("Réparation 2", "Parce que", undoable: true),
                ],
                policyNotice: "Avis sur les stratégies.");
            return Task.CompletedTask;
        };

        model.RepairCommand.Execute(null);
        var (texts, _) = Render(model);

        // Ce qu'elle peut faire perdre, l'avertissement de la correction, le moment de son effet, l'avis sur les stratégies de Windows et le rappel légal.
        Assert.Contains("À savoir : ceci.", texts);
        Assert.Contains("Attention à ceci.", texts);
        Assert.Contains("effet après redémarrage du PC", texts);
        Assert.Contains("Avis sur les stratégies.", texts);
        Assert.Contains(SimpleHomeViewModel.ChangeReminderText, texts);
        Assert.StartsWith("Rappel : MAUS est fourni sans garantie.", SimpleHomeViewModel.ChangeReminderText, StringComparison.Ordinal);

        // Un lecteur d'écran entend la même chose sous le titre de la ligne.
        Assert.Equal("Parce que À savoir : ceci. Attention à ceci. effet après redémarrage du PC", model.ConfirmLines[0].Help);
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
        Assert.Equal("Réparer 2 choses", model.ConfirmTitle);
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

        model.ShowDone(SimpleFamily.Repair, 2, 0, canUndo: true);
        var (texts, buttons) = Render(model);
        Assert.Contains("C'est fait", texts);
        Assert.Contains("2 réparations faites.", texts);
        Assert.True(model.IsDoneGood);
        Assert.True(model.ShowConfetti);
        Assert.DoesNotContain("nouveau contrôle", model.DoneText, StringComparison.Ordinal);
        Assert.Same(model.RetestCommand, buttons.Single(b => Equals(b.Content, "Refaire le test")).Command);
        Assert.Same(model.UndoCommand, buttons.Single(b => Equals(b.Content, "Annuler ces réparations")).Command);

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
        Assert.Contains(buttons, b => Equals(b.Content, "Annuler ces optimisations"));

        // Rien n'a pu être fait : rien à annuler.
        model.ShowDone(SimpleFamily.Repair, 0, 2, canUndo: true);
        (texts, buttons) = Render(model);
        Assert.Contains("C'est terminé", texts);
        Assert.Contains("2 réparations n'ont pas pu être faites.", texts);
        Assert.False(model.IsDoneGood);
        Assert.DoesNotContain(buttons, b => Equals(b.Content, "Annuler ces réparations"));
        return Task.CompletedTask;
    });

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
    public void The_last_test_date_is_given_once_known() => UiThread.Run(() =>
    {
        var model = new SimpleHomeViewModel();
        Assert.Equal("Dernier test : jamais", model.LastTestText);

        model.LastTest = Day;
        Assert.Equal("Dernier test : " + Day.LocalDateTime.ToString("g", Maus.Core.Localization.Texts.Culture), model.LastTestText);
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
                </ContentControl.Resources>
            """
            + screen[screen.IndexOf("<UserControl", StringComparison.Ordinal)..]
            + "</ContentControl>");
    }
}
