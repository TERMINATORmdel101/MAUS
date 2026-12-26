using Maus.App.Appearance;
using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Reporting;
using Maus.Core.Simple;
using Maus.Tests;

namespace Maus.App.Tests;

/// <summary>
/// « C'est fait, vérifiez » sur « À faire vous-même » : le module du point est relu avec les droits du test dont vient la liste, sans
/// rien demander à Windows, et « C'est réglé » n'est dit que sur un vrai « conforme ».
/// </summary>
public sealed class RecheckTests
{
    private const string Title = "À la main";

    private static Finding ByHand(string id = "M06.main", FindingStatus status = FindingStatus.Problem) =>
        TestBench.Finding(id, status, fixable: false) with { Title = Title, Severity = Severity.High };

    private static ModuleResult Module(params Finding[] findings) => new("M06", "Effets visuels", findings, TimeSpan.Zero);

    private static TestBench Bench(bool elevated, params Finding[] findings)
    {
        var bench = new TestBench();
        bench.Results.Add(Module(findings));
        bench.Snapshot = bench.Snapshot with { IsElevated = elevated };
        return bench;
    }

    /// <summary>Accueil simple affiché : les préférences d'affichage sont communes à tous les essais.</summary>
    private static void OnSimpleHome(Func<Task> test) => UiThread.Run(async () =>
    {
        var before = AppearanceManager.Current;
        AppearanceManager.Apply(before with { TechnicianMode = false, RestartPendingSince = null });
        try
        {
            await test();
        }
        finally
        {
            AppearanceManager.Apply(before);
        }
    });

    /// <summary>Ce qui passe par le moteur, hors lecture de la tâche de la semaine : elle ne demande jamais d'autorisation.</summary>
    private static List<string> Asked(TestBench bench) => [.. bench.Fake.Calls.Where(c => c != nameof(IMausEngine.GetScheduleAsync))];

    /// <summary>Clique « C'est fait, vérifiez » sur la ligne, et attend la fin de la relecture.</summary>
    private static async Task<SimpleHomeViewModel> ClickAsync(TestBench bench)
    {
        var home = bench.ViewModel.SimpleHome;
        var command = home.DoItYourselfLines.Single(l => l.Title == Title).RecheckCommand!;
        command.Execute(null);
        for (var i = 0; i < 300 && !command.CanExecute(null); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(command.CanExecute(null));
        return home;
    }

    private static void SetRead(TestBench bench, params Finding[] findings) => bench.Fake.Answers["RunModuleAsync"] = _ => Module(findings);

    [Fact]
    public void A_point_read_conforming_again_is_settled_and_leaves_the_list() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand(), ByHand("M06.autre") with { Title = "Une autre" });
        await bench.ViewModel.RunAuditAsync();
        Assert.Equal(2, bench.ViewModel.SimpleHome.DoItYourselfLines.Count);
        bench.Fake.Calls.Clear();
        SetRead(bench, ByHand() with { Status = FindingStatus.Ok, Current = "valeur voulue" }, ByHand("M06.autre") with { Title = "Une autre" });

        var home = await ClickAsync(bench);

        Assert.Equal(["RunModuleAsync"], Asked(bench));
        Assert.Equal(TestBench.Shown("C'est réglé : « À la main » est maintenant comme MAUS l'attend."), home.Notice);
        Assert.Equal(["M06.autre"], home.DoItYourselfLines.Select(l => ((SimpleLine)l.Tag!).FindingId));
        Assert.True(bench.ViewModel.IsLimitedAudit);
    });

    [Fact]
    public void The_same_value_is_said_again_and_the_point_stays() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand());
        await bench.ViewModel.RunAuditAsync();
        SetRead(bench, ByHand());

        var home = await ClickAsync(bench);

        Assert.Equal(TestBench.Shown("MAUS voit encore la même chose pour « À la main » : valeur lue"), home.Notice);
        Assert.Single(home.DoItYourselfLines);
    });

    [Fact]
    public void Another_value_is_said_to_be_different_from_before() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand());
        await bench.ViewModel.RunAuditAsync();
        SetRead(bench, ByHand() with { Current = "autre valeur" });

        var home = await ClickAsync(bench);

        Assert.Equal(TestBench.Shown("MAUS voit encore un écart pour « À la main », différent de tout à l'heure : autre valeur"), home.Notice);
        Assert.Equal(TestBench.Shown("Constaté : autre valeur"), home.UrgentLines.Single().Why.Split('\n')[0].Trim());
    });

    /// <summary>
    /// La place libre est jugée par deux modules, et une seule ligne se voit : sans relire l'autre, son constat prendrait la place de la ligne
    /// réglée avec la valeur du test.
    /// </summary>
    [Theory]
    [InlineData("M02.disk-space", "M02", "M11.free-space", "M11", true)]
    [InlineData("M19.recovery-environment", "M19", "M01.modified-image", "M01", true)]
    [InlineData("M02.disk-space", "M02", "M06.autre", "M06", false)]
    public void The_other_module_that_speaks_of_the_same_thing_is_read_again(string id, string module, string otherId, string otherModule, bool readToo) => OnSimpleHome(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new(module, module, [ByHand(id)], TimeSpan.Zero));
        bench.Results.Add(new(otherModule, otherModule, [ByHand(otherId) with { Title = "L'autre", Severity = Severity.Medium }], TimeSpan.Zero));
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Answers["RunModuleAsync"] = args => new ModuleResult((string)args[0]!, "relu",
            [ByHand((string)args[0]! == module ? id : otherId) with { Status = FindingStatus.Ok, Current = "valeur voulue" }], TimeSpan.Zero);

        var home = await ClickAsync(bench);

        Assert.StartsWith(TestBench.Shown("C'est réglé"), home.Notice, StringComparison.Ordinal);
        Assert.Equal(readToo ? 2 : 1, bench.Fake.Calls.Count(c => c == "RunModuleAsync"));
        Assert.Equal(readToo ? [] : [otherId], home.DoItYourselfLines.Select(l => ((SimpleLine)l.Tag!).FindingId));
    });

    /// <summary>La pause des mises à jour fait relire aussi le module 3, qui interroge Windows Update : l'attente est dite, comme pendant un test.</summary>
    [Theory]
    [InlineData("M01", "M01.wu-pause", "M03", "M03.automatic-updates")]
    [InlineData("M03", "M03.automatic-updates", "M01", "M01.wu-pause")]
    public void Waiting_for_windows_update_is_said_while_reading_again(string module, string id, string otherModule, string otherId) => OnSimpleHome(async () =>
    {
        using var bench = new TestBench();
        bench.Results.Add(new(module, module, [ByHand(id)], TimeSpan.Zero));
        bench.Results.Add(new(otherModule, otherModule, [ByHand(otherId) with { Title = "L'autre", Severity = Severity.Medium }], TimeSpan.Zero));
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        await bench.ViewModel.RunAuditAsync();
        var said = new List<(string Module, bool Waits)>();
        bench.Fake.Answers["RunModuleAsync"] = args =>
        {
            said.Add(((string)args[0]!, bench.ViewModel.SimpleHome.Notice!.Contains(SimpleHomeViewModel.WindowsUpdateWaitText, StringComparison.Ordinal)));
            return new ModuleResult((string)args[0]!, "relu", [], TimeSpan.Zero);
        };

        var home = await ClickAsync(bench);

        Assert.Equal([(module, module == "M03"), (otherModule, otherModule == "M03")], said);
        Assert.DoesNotContain(SimpleHomeViewModel.WindowsUpdateWaitText, home.Notice, StringComparison.Ordinal);
    });

    /// <summary>Le second module échoue : son résultat du test reste à l'écran, et la réponse porte sur la ligne, qui a été relue.</summary>
    [Fact]
    public void A_second_module_that_fails_keeps_what_the_test_said() => OnSimpleHome(async () =>
    {
        using var bench = SharedSubject(elevated: true);
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Calls.Clear();
        bench.Fake.Answers["RunModuleAsync"] = args => (string)args[0]! == "M02"
            ? SharedReading("M02", f => f with { Status = FindingStatus.Ok })
            : new ModuleResult((string)args[0]!, "en échec", [], TimeSpan.Zero, "délai dépassé");

        var home = await ClickAsync(bench);

        Assert.Equal(["RunModuleAsync", "RunModuleAsync", "PlanAsync"], Asked(bench));
        Assert.StartsWith(TestBench.Shown("C'est réglé"), home.Notice, StringComparison.Ordinal);
        Assert.Equal(["M11.free-space"], home.DoItYourselfLines.Select(l => ((SimpleLine)l.Tag!).FindingId));
    });

    /// <summary>Encore un écart dans les deux modules : la ligne garde son titre et montre la valeur relue, jamais celle du test.</summary>
    [Fact]
    public void A_shared_subject_still_wrong_shows_the_value_just_read() => OnSimpleHome(async () =>
    {
        using var bench = SharedSubject(elevated: false);
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Answers["RunModuleAsync"] = args => SharedReading((string)args[0]!, f => f with { Current = "autre valeur" });

        var home = await ClickAsync(bench);

        Assert.StartsWith(TestBench.Shown("MAUS voit encore un écart pour « À la main », différent de tout à l'heure : autre valeur"), home.Notice, StringComparison.Ordinal);
        Assert.Equal(2, bench.Fake.Calls.Count(c => c == "RunModuleAsync"));
        Assert.Equal(Title, Assert.Single(home.DoItYourselfLines).Title);
        Assert.Contains("autre valeur", home.UrgentLines.Single().Why, StringComparison.Ordinal);
        Assert.DoesNotContain("valeur lue", home.UrgentLines.Single().Why, StringComparison.Ordinal);
    });

    /// <summary>
    /// Les droits du test se referment pendant la première lecture : le second module n'est pas relu, les corrections ne sont pas préparées de
    /// nouveau, et Windows n'est pas redemandé pour une lecture que la personne n'a pas demandée elle-même.
    /// </summary>
    [Fact]
    public void Rights_closed_during_the_reading_are_never_asked_again() => OnSimpleHome(async () =>
    {
        using var bench = SharedSubject(elevated: true);
        var (started, closed) = (0, false);
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ =>
        {
            started++;
            return Task.FromResult(new ElevatedEngineSession(bench.Engine, () => closed));
        });
        EngineHost.Current = onDemand;
        await onDemand.EnsureElevatedAsync(CancellationToken.None);
        await onDemand.RunAuditAsync(null, CancellationToken.None);
        await bench.ViewModel.RunAuditAsync();
        Assert.False(bench.ViewModel.IsLimitedAudit);
        Assert.False(onDemand.WillAuditBeforeFixing);
        bench.Fake.Calls.Clear();
        bench.Fake.Answers["RunModuleAsync"] = args =>
        {
            closed = true;
            return SharedReading((string)args[0]!, f => f with { Status = FindingStatus.Ok });
        };

        var home = await ClickAsync(bench);

        Assert.Equal(1, started);
        Assert.Equal(["RunModuleAsync"], Asked(bench));
        Assert.StartsWith(TestBench.Shown("C'est réglé"), home.Notice, StringComparison.Ordinal);
    });

    /// <summary>La place libre, jugée par deux modules : une seule ligne se voit, celle du plus grave.</summary>
    private static TestBench SharedSubject(bool elevated)
    {
        var bench = new TestBench();
        bench.Results.AddRange([SharedReading("M02", f => f), SharedReading("M11", f => f)]);
        bench.Snapshot = bench.Snapshot with { IsElevated = elevated };
        return bench;
    }

    private static ModuleResult SharedReading(string module, Func<Finding, Finding> read) => new(module, module,
        [read(module == "M02" ? ByHand("M02.disk-space") : ByHand("M11.free-space") with { Title = "L'autre", Severity = Severity.Medium })], TimeSpan.Zero);

    /// <summary>Un résultat indéterminé ne dit rien du point : les résultats du test ne bougent pas.</summary>
    [Fact]
    public void An_undetermined_reading_changes_nothing() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand());
        await bench.ViewModel.RunAuditAsync();
        var score = bench.ViewModel.Score;
        SetRead(bench, ByHand() with { Status = FindingStatus.Unknown, Current = null, Explanation = "Lecture impossible ce jour-là." });

        var home = await ClickAsync(bench);

        Assert.StartsWith(TestBench.Shown("« À la main » n'a pas pu être relu. "), home.Notice, StringComparison.Ordinal);
        Assert.Single(home.DoItYourselfLines);
        Assert.Equal(score, bench.ViewModel.Score);
    });

    /// <summary>
    /// Un point devenu une simple information a été lu avec succès : l'ancien constat ne reste pas affiché, et MAUS dit la valeur lue sans dire
    /// que tout est réglé.
    /// </summary>
    [Fact]
    public void A_point_that_became_information_leaves_the_list_and_is_said_without_saying_settled() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand(), ByHand("M06.autre") with { Title = "Une autre" });
        await bench.ViewModel.RunAuditAsync();
        SetRead(bench, ByHand() with { Status = FindingStatus.Info, Current = "sauvegarde détectée" }, ByHand("M06.autre") with { Title = "Une autre" });

        var home = await ClickAsync(bench);

        Assert.Equal(TestBench.Shown("MAUS ne voit plus d'écart pour « À la main » (sauvegarde détectée). Il ne peut pas dire que tout est réglé."), home.Notice);
        Assert.Equal(["M06.autre"], home.DoItYourselfLines.Select(l => ((SimpleLine)l.Tag!).FindingId));
    });

    /// <summary>Un constat qui n'existe que tant que le défaut est là : lu sans erreur, il n'y est plus. La ligne part, sans « réglé ».</summary>
    [Fact]
    public void A_point_that_the_new_reading_no_longer_reports_leaves_the_list_without_being_called_settled() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand(), ByHand("M06.autre") with { Title = "Une autre" });
        await bench.ViewModel.RunAuditAsync();
        SetRead(bench, ByHand("M06.autre") with { Title = "Une autre" });

        var home = await ClickAsync(bench);

        Assert.Equal(TestBench.Shown("MAUS ne voit plus « À la main » dans la nouvelle lecture."), home.Notice);
        Assert.Equal(["M06.autre"], home.DoItYourselfLines.Select(l => ((SimpleLine)l.Tag!).FindingId));
    });

    /// <summary>Un appareil réparé : son constat disparaît, et le résumé relu « conforme » permet de dire « réglé ».</summary>
    [Fact]
    public void A_device_that_works_again_is_settled_when_the_summary_reads_conforming() => OnSimpleHome(async () =>
    {
        var device = TestBench.Finding("M17.device.pci-1a2b", FindingStatus.Warning, fixable: false) with { Title = Title, Severity = Severity.Medium };
        using var bench = Bench(elevated: false, device);
        await bench.ViewModel.RunAuditAsync();
        SetRead(bench, TestBench.Finding("M17.devices", FindingStatus.Ok, fixable: false));

        var home = await ClickAsync(bench);

        Assert.Equal(TestBench.Shown("C'est réglé : « À la main » est maintenant comme MAUS l'attend."), home.Notice);
        Assert.Empty(home.DoItYourselfLines);
    });

    /// <summary>Le point n'a pas pu être relu : MAUS le dit, et les résultats du test restent tels quels.</summary>
    [Fact]
    public void A_module_that_fails_is_never_called_settled() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand());
        await bench.ViewModel.RunAuditAsync();

        bench.Fake.Answers["RunModuleAsync"] = _ => new ModuleResult("M06", "Effets visuels", [], TimeSpan.Zero, "Délai dépassé (30 s).");
        var home = await ClickAsync(bench);
        Assert.Equal(TestBench.Shown("« À la main » n'a pas pu être relu. Délai dépassé (30 s)."), home.Notice);

        bench.Fake.Answers["RunModuleAsync"] = _ => new EngineUnavailableException("canal fermé");
        await ClickAsync(bench);
        Assert.StartsWith(TestBench.Shown("« À la main » n'a pas pu être relu. La relecture a échoué"), home.Notice, StringComparison.Ordinal);

        bench.Fake.Answers["RunModuleAsync"] = _ => null;
        await ClickAsync(bench);
        Assert.Contains("pas pu relancer", home.Notice, StringComparison.Ordinal);
        Assert.Single(home.DoItYourselfLines);
    });

    /// <summary>Après un test avec les droits, le moteur lit : la liste des corrections suit, comme après un choix de la personne.</summary>
    [Fact]
    public void After_a_test_with_rights_the_engine_reads_again_and_the_fixes_follow() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: true, ByHand());
        await bench.ViewModel.RunAuditAsync();
        Assert.False(bench.ViewModel.IsLimitedAudit);
        bench.Fake.Calls.Clear();
        SetRead(bench, ByHand() with { Status = FindingStatus.Ok });

        var home = await ClickAsync(bench);

        Assert.Equal(["RunModuleAsync", "PlanAsync"], Asked(bench));
        Assert.StartsWith(TestBench.Shown("C'est réglé"), home.Notice, StringComparison.Ordinal);
        Assert.Empty(home.DoItYourselfLines);
    });

    /// <summary>
    /// Un redémarrage en attente : dit, sans conclure, seulement quand l'écart reste. Il est relu au moment de répondre : le test n'en
    /// montrait aucun, et c'est le geste de la personne qui l'a mis en attente.
    /// </summary>
    [Fact]
    public void A_pending_restart_is_read_when_answering_and_added_to_a_difference_that_remains() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand());
        await bench.ViewModel.RunAuditAsync();
        SetRead(bench, ByHand());

        var home = await ClickAsync(bench);
        Assert.DoesNotContain("redémarrage", home.Notice, StringComparison.Ordinal);

        bench.RestartPending = true;
        await ClickAsync(bench);
        Assert.EndsWith(TestBench.Shown("Windows attendait un redémarrage : le changement ne compte peut-être qu'après."), home.Notice, StringComparison.Ordinal);

        // Réglé : le redémarrage n'est pas mentionné.
        SetRead(bench, ByHand() with { Status = FindingStatus.Ok });
        await ClickAsync(bench);
        Assert.DoesNotContain("redémarrage", home.Notice, StringComparison.Ordinal);
    });

    /// <summary>
    /// Le bouton « Redémarrer le PC » va avec cette phrase : dans le bandeau sur « À faire vous-même », en bas du constat. Il part avec la
    /// réponse suivante, un nouveau test ou des corrections ; le rappel, lui, ne parle que de ce que MAUS a fait.
    /// </summary>
    [Fact]
    public void The_restart_button_comes_and_goes_with_the_sentence_that_speaks_of_it() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand());
        await bench.ViewModel.RunAuditAsync();
        SetRead(bench, ByHand());
        var home = bench.ViewModel.SimpleHome;
        var told = new List<string?>();
        home.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        async Task AnswerAsync(bool pending)
        {
            home.DoItYourselfCommand.Execute(null);
            bench.RestartPending = pending;
            told.Clear();
            await ClickAsync(bench);
            AssertButton(shown: pending);
            Assert.Equal(pending, home.Notice!.Contains("redémarrage", StringComparison.Ordinal));
        }

        void AssertButton(bool shown)
        {
            Assert.Equal((shown, shown), (home.MustRestartPc, home.ShowRestartPcInNotice));
            Assert.Null(home.RestartNote);
        }

        await AnswerAsync(pending: false);
        await AnswerAsync(pending: true);
        Assert.Contains(nameof(home.MustRestartPc), told);
        Assert.Contains(nameof(home.ShowRestartPcInNotice), told);

        // Sur le constat, le bouton du bas suffit.
        told.Clear();
        home.BackCommand.Execute(null);
        Assert.Equal((true, false), (home.MustRestartPc, home.ShowRestartPcInNotice));
        Assert.Contains(nameof(home.ShowRestartPcInNotice), told);

        await AnswerAsync(pending: false);
        await AnswerAsync(pending: true);
        home.BeginTest(canStop: true);
        Assert.False(home.MustRestartPc);
        await AnswerAsync(pending: true);
        home.BeginWork("Corrections en cours");
        Assert.False(home.MustRestartPc);
    });

    /// <summary>Un ancien plantage ne se règle pas : aucun bouton, ni sur la page, ni dans le bloc rouge.</summary>
    [Fact]
    public void A_dated_fact_gets_no_button() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand("M02.bluescreens"), ByHand("M06.main"));
        await bench.ViewModel.RunAuditAsync();

        var home = bench.ViewModel.SimpleHome;

        Assert.Equal(2, home.DoItYourselfLines.Count);
        Assert.All(home.DoItYourselfLines.Where(l => ((SimpleLine)l.Tag!).FindingId == "M02.bluescreens"), l => Assert.False(l.HasRecheck));
        Assert.All(home.DoItYourselfLines.Where(l => ((SimpleLine)l.Tag!).FindingId == "M06.main"), l => Assert.True(l.HasRecheck));
        Assert.All(home.UrgentLines.Where(l => ((SimpleLine)l.Tag!).FindingId == "M02.bluescreens"), l => Assert.False(l.HasRecheck));
    });

    /// <summary>
    /// Test sans droits : la relecture se fait dans ce processus, sans droits, même si le moteur administrateur tourne ; il n'est jamais lancé
    /// pour elle. Deux sortes de lectures ne se mêlent pas dans un même test.
    /// </summary>
    [Fact]
    public void A_test_without_rights_is_read_again_without_rights_and_never_starts_the_engine() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand());
        var started = 0;
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ =>
        {
            started++;
            throw new EngineDeclinedException("autorisation demandée");
        });
        EngineHost.Current = onDemand;
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Calls.Clear();
        SetRead(bench, ByHand() with { Status = FindingStatus.Ok });

        var home = await ClickAsync(bench);

        Assert.Equal(0, started);
        Assert.False(onDemand.IsElevatedRunning);
        Assert.Equal(["RunModuleAsync"], Asked(bench));
        Assert.StartsWith(TestBench.Shown("C'est réglé"), home.Notice, StringComparison.Ordinal);
    });

    /// <summary>Droits refermés depuis un test avec les droits : relire sans eux mêlerait deux sortes de lectures, et avec eux demanderait Windows. MAUS le dit.</summary>
    [Fact]
    public void Rights_closed_since_a_test_with_rights_are_said_not_asked_again() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: true, ByHand());
        var started = 0;
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ =>
        {
            started++;
            throw new EngineDeclinedException("autorisation demandée");
        });
        EngineHost.Current = onDemand;
        bench.ViewModel.CanReadJournalSilently = () => false;
        await bench.ViewModel.RunAuditAsync();
        Assert.True(bench.ViewModel.IsLimitedAudit);
        bench.Fake.Calls.Clear();
        SetRead(bench, ByHand() with { Status = FindingStatus.Ok });

        var home = await ClickAsync(bench);

        Assert.Equal(0, started);
        Assert.Empty(Asked(bench));
        Assert.StartsWith(TestBench.Shown("« À la main » n'a pas pu être relu. Les droits administrateur du test sont refermés"), home.Notice, StringComparison.Ordinal);
        Assert.Single(home.DoItYourselfLines);

        // Le moteur arrêté depuis un test avec les droits, sans que le test ait été refermé : même réponse, même silence envers Windows.
        bench.ViewModel.CanReadJournalSilently = () => true;
        await bench.ViewModel.RunAuditAsync();
        Assert.False(bench.ViewModel.IsLimitedAudit);
        bench.Fake.Calls.Clear();

        await ClickAsync(bench);

        Assert.Equal(0, started);
        Assert.Empty(Asked(bench));
        Assert.Contains("Les droits administrateur du test sont refermés", home.Notice, StringComparison.Ordinal);
    });

    /// <summary>Rouverts depuis le test, sans nouveau test : MAUS ne dit pas « refermés » à une personne qui vient de les ouvrir, et ne relance rien.</summary>
    [Fact]
    public void Rights_opened_again_without_a_new_test_are_not_called_closed() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: true, ByHand());
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ => Task.FromResult(new ElevatedEngineSession(bench.Engine, () => false)));
        EngineHost.Current = onDemand;
        await bench.ViewModel.RunAuditAsync();
        await onDemand.EnsureElevatedAsync(CancellationToken.None);
        bench.Fake.Calls.Clear();
        SetRead(bench, ByHand() with { Status = FindingStatus.Ok });

        var home = await ClickAsync(bench);

        Assert.DoesNotContain("RunModuleAsync", Asked(bench));
        Assert.Contains("ont été rouverts depuis le test", home.Notice, StringComparison.Ordinal);
        Assert.DoesNotContain("refermés", home.Notice, StringComparison.Ordinal);
    });

    /// <summary>
    /// L'avis du journal (une correction restée à moitié) garde sa place : la réponse s'écrit à sa suite, et la suivante prend la place de la
    /// précédente. L'avis réglé s'en va, la réponse reste.
    /// </summary>
    [Fact]
    public void The_answer_comes_after_the_journal_warning_and_replaces_only_the_former_answer() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: true, ByHand());
        bench.Sessions.Add(new()
        {
            Id = "coupée",
            CreatedAt = DateTimeOffset.Now.AddDays(-1),
            Entries = [new JournalEntry { ChangeId = "M06.autre", ModuleId = "M06", ChangeTitle = "Une correction", Key = SettingKey.Registry("HKLM", @"SOFTWARE\Essai", "Valeur"), State = EntryState.Pending }],
        });
        await bench.ViewModel.RunAuditAsync();
        var warning = bench.ViewModel.JournalAlert;
        Assert.NotNull(warning);
        SetRead(bench, ByHand());

        var home = await ClickAsync(bench);
        var same = TestBench.Shown("MAUS voit encore la même chose pour « À la main » : valeur lue");
        Assert.Equal(warning + Environment.NewLine + same, home.Notice);

        SetRead(bench, ByHand() with { Current = "autre valeur" });
        await ClickAsync(bench);
        Assert.StartsWith(warning + Environment.NewLine, home.Notice, StringComparison.Ordinal);
        Assert.EndsWith("autre valeur", home.Notice, StringComparison.Ordinal);
        Assert.DoesNotContain(same, home.Notice, StringComparison.Ordinal);

        bench.Sessions[0].Entries[0].State = EntryState.Failed;
        bench.ViewModel.RefreshJournalCommand.Execute(null);
        for (var i = 0; i < 200 && bench.ViewModel.JournalAlert is not null; i++)
        {
            await Task.Delay(10);
        }

        Assert.StartsWith(TestBench.Shown("MAUS voit encore un écart"), home.Notice, StringComparison.Ordinal);
    });

    /// <summary>Le point relu est ensuite marqué « voulu » : il quitte la liste, et le bandeau ne parle plus de lui.</summary>
    [Fact]
    public void A_point_marked_as_wanted_takes_its_answer_away() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: true, ByHand());
        await bench.ViewModel.RunAuditAsync();
        SetRead(bench, ByHand());
        var home = await ClickAsync(bench);
        Assert.StartsWith(TestBench.Shown("MAUS voit encore la même chose"), home.Notice, StringComparison.Ordinal);

        SetRead(bench, ByHand() with { Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Problem });
        await ((IFindingActions)bench.ViewModel).AcknowledgeAsync("M06", ByHand(), true);

        Assert.Empty(home.DoItYourselfLines);
        Assert.Null(home.Notice);
    });

    /// <summary>« Voir le constat » ouvre la page Constats sur le module de la ligne ; rien n'est relu ni appliqué.</summary>
    [Fact]
    public void A_line_leads_to_its_module_on_the_findings_page() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand());
        await bench.ViewModel.RunAuditAsync();
        bench.Fake.Calls.Clear();

        bench.ViewModel.SimpleHome.DoItYourselfLines.Single().SeeFindingCommand!.Execute(null);

        Assert.Equal(MainViewModel.TabFindings, bench.ViewModel.SelectedTab);
        Assert.Equal("M06", bench.ViewModel.SelectedModule?.Id);
        Assert.Empty(Asked(bench));
    });

    /// <summary>Un nouveau test démarré pendant la relecture parle à sa place : la réponse d'avant ne vient pas la couvrir.</summary>
    [Fact]
    public void A_new_test_started_during_the_reading_speaks_instead() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: false, ByHand());
        await bench.ViewModel.RunAuditAsync();
        var gate = new TaskCompletionSource<ModuleResult?>();
        bench.Fake.Answers["RunModuleAsync"] = _ => gate.Task;
        var command = bench.ViewModel.SimpleHome.DoItYourselfLines.Single().RecheckCommand!;
        command.Execute(null);

        await bench.ViewModel.RunAuditAsync();
        gate.SetResult(Module(ByHand() with { Status = FindingStatus.Ok }));
        for (var i = 0; i < 300 && !command.CanExecute(null); i++)
        {
            await Task.Delay(10);
        }

        var home = bench.ViewModel.SimpleHome;
        Assert.DoesNotContain("C'est réglé", home.Notice ?? string.Empty, StringComparison.Ordinal);
        Assert.Single(home.DoItYourselfLines);
    });

    /// <summary>
    /// Après un test avec les droits, les corrections sont préparées de nouveau : un nouveau test terminé pendant cette attente parle à sa
    /// place, la réponse d'avant ne vient pas la couvrir.
    /// </summary>
    [Fact]
    public void A_new_test_finished_while_the_fixes_are_prepared_again_speaks_instead() => OnSimpleHome(async () =>
    {
        using var bench = Bench(elevated: true, ByHand());
        await bench.ViewModel.RunAuditAsync();
        var gate = new TaskCompletionSource<IReadOnlyList<PlannedChange>>();
        var held = false;
        bench.Fake.Answers["PlanAsync"] = _ =>
        {
            if (held)
            {
                return (IReadOnlyList<PlannedChange>)bench.Plan;
            }

            held = true;
            return gate.Task;
        };
        SetRead(bench, ByHand() with { Status = FindingStatus.Ok });
        var command = bench.ViewModel.SimpleHome.DoItYourselfLines.Single().RecheckCommand!;
        command.Execute(null);
        for (var i = 0; i < 300 && !held; i++)
        {
            await Task.Delay(10);
        }

        Assert.True(held);
        await bench.ViewModel.RunAuditAsync();
        gate.SetResult(bench.Plan);
        for (var i = 0; i < 300 && !command.CanExecute(null); i++)
        {
            await Task.Delay(10);
        }

        Assert.DoesNotContain("C'est réglé", bench.ViewModel.SimpleHome.Notice ?? string.Empty, StringComparison.Ordinal);
    });
}
