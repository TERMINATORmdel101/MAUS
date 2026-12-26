using System.IO;
using Maus.App.Appearance;
using Maus.App.ViewModels;
using Maus.Core;
using Maus.Core.Engine.Broker;
using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Simple;

namespace Maus.App.Tests;

/// <summary>« Réparer » en un bouton (lot K) : droits, audit, choix, feuille cochée ; rien n'est appliqué sans confirmation.</summary>
public sealed class SimpleRepairTests
{
    private sealed class Rights
    {
        public bool Open { get; set; }

        public int Asked { get; set; }
    }

    private static TestBench Bench(Rights rights, bool elevatedAudit = true)
    {
        var bench = new TestBench();
        bench.Results.Add(new("M06", "Effets visuels",
        [
            TestBench.Finding("M06.panne", FindingStatus.Problem),
            TestBench.Finding("M06.veille", FindingStatus.Warning),
            TestBench.Finding("M06.mieux", FindingStatus.Improvable),
            TestBench.Finding("M06.expert", FindingStatus.Problem),
            TestBench.Finding("M06.voulu", FindingStatus.Ok) with { AcknowledgedFrom = FindingStatus.Problem },
            TestBench.Finding("M06.ok", FindingStatus.Ok),
        ], TimeSpan.Zero));
        bench.Plan.AddRange(
        [
            TestBench.Change("M06.panne"),
            TestBench.Change("M06.veille.service") with { FindingId = "M06.veille" },
            TestBench.Change("M06.mieux"),
            TestBench.Change("M06.expert", advanced: true),
            TestBench.Change("M06.voulu"),
            TestBench.Change("M06.libre"),
        ]);
        bench.Snapshot = bench.Snapshot with { IsElevated = elevatedAudit };
        bench.ViewModel.HasRepairRights = () => rights.Open;
        bench.ViewModel.OpenRepairRights = () =>
        {
            rights.Asked++;
            return Task.FromResult(rights.Open);
        };
        return bench;
    }

    /// <summary>Comme sur un vrai PC : une correction appliquée rend son constat conforme pour l'audit qui suit.</summary>
    private static void Heal(TestBench bench, IEnumerable<string> changes)
    {
        var healed = bench.Plan.Where(c => changes.Contains(c.Id)).Select(c => c.FindingId ?? c.Id).ToHashSet(StringComparer.Ordinal);
        bench.Results[0] = bench.Results[0] with
        {
            Findings = [.. bench.Results[0].Findings.Select(f => healed.Contains(f.Id) ? f with { Status = FindingStatus.Ok } : f)],
        };
    }

    private static List<string> Ids(TestBench bench) => [.. bench.ViewModel.SimpleRepairChoices.Select(c => c.Change.Id)];

    private static int Count(TestBench bench, string call) => bench.Fake.Calls.Count(c => c == call);

    [Fact]
    public void Repair_proposes_the_recommended_fixes_of_problems_and_warnings_all_checked_and_applies_nothing() => UiThread.Run(async () =>
    {
        var rights = new Rights { Open = true };
        using var bench = Bench(rights);
        await bench.ViewModel.RunAuditAsync();

        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));

        Assert.Equal(["M06.panne", "M06.veille.service"], Ids(bench));
        Assert.All(bench.ViewModel.SimpleRepairChoices, c => Assert.True(c.IsSelected));
        Assert.Equal("Pourquoi", bench.ViewModel.SimpleRepairChoices[1].Why);
        Assert.True(bench.ViewModel.IsSimpleRepairConfirming);
        Assert.True(bench.ViewModel.CanConfirmSimpleRepair);
        Assert.Equal("Faire 2 réparations", bench.ViewModel.SimpleRepairTitle);
        Assert.Equal("Réparer maintenant", bench.ViewModel.SimpleRepairGoLabel);
        Assert.Equal(0, rights.Asked);
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));
        Assert.Empty(bench.Questions);
    });

    /// <summary>Un point peut demander plusieurs corrections : la carte compte les points, son bouton annonce le nombre de la feuille qu'il ouvre.</summary>
    [Fact]
    public void The_button_of_a_card_gives_the_number_of_the_sheet_it_opens() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Plan.Add(TestBench.Change("M06.veille.autre") with { FindingId = "M06.veille" });
        bench.Plan.Add(TestBench.Change("M06.mieux.autre") with { FindingId = "M06.mieux" });
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;

        Assert.Equal("À réparer (2)", home.RepairHeading);
        Assert.Equal("Faire 3 réparations", home.RepairButtonText);
        await home.Prepare!(SimpleFamily.Repair);
        Assert.Equal(home.RepairButtonText, home.ConfirmTitle);
        Assert.Equal(3, home.ConfirmLines.Count);

        Assert.Equal("À optimiser (1)", home.OptimizeHeading);
        Assert.Equal("Faire 2 optimisations", home.OptimizeButtonText);
        home.NotNowCommand.Execute(null);
        await home.Prepare!(SimpleFamily.Optimize);
        Assert.Equal(home.OptimizeButtonText, home.ConfirmTitle);
    });

    /// <summary>La carte compte des points, la feuille des corrections : la feuille l'explique quand les deux nombres diffèrent, d'après son contenu à l'ouverture.</summary>
    [Fact]
    public void The_sheet_explains_a_number_of_fixes_larger_than_the_number_of_items() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Plan.Add(TestBench.Change("M06.veille.autre") with { FindingId = "M06.veille" });
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;

        await home.Prepare!(SimpleFamily.Repair);
        Assert.Equal((2, 3), (home.RepairLines.Count, home.ConfirmLines.Count));
        Assert.True(home.HasSeveralFixesPerPoint);
        home.ConfirmLines[0].IsChecked = false;
        Assert.Equal(2, home.ConfirmCheckedCount);
        Assert.True(home.HasSeveralFixesPerPoint);

        home.NotNowCommand.Execute(null);
        await home.Prepare!(SimpleFamily.Optimize);
        Assert.Equal((1, 1), (home.OptimizeLines.Count, home.ConfirmLines.Count));
        Assert.False(home.HasSeveralFixesPerPoint);
    });

    /// <summary>Plusieurs corrections pour un même point : chaque ligne dit ce que fait la sienne, au lieu de répéter la raison du point.</summary>
    [Fact]
    public void Several_fixes_for_one_item_each_say_what_they_do() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Plan[bench.Plan.FindIndex(c => c.Id == "M06.veille.service")] = TestBench.Change("M06.veille.service") with { FindingId = "M06.veille", Description = "Remet le premier service en marche." };
        bench.Plan.Add(TestBench.Change("M06.veille.autre") with { FindingId = "M06.veille", Description = "Remet le second service en marche." });
        await bench.ViewModel.RunAuditAsync();

        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));

        string Why(string id) => bench.ViewModel.SimpleRepairChoices.Single(c => c.Change.Id == id).Why;
        Assert.Equal("Pourquoi", Why("M06.panne"));
        Assert.Equal("Remet le premier service en marche.", Why("M06.veille.service"));
        Assert.Equal("Remet le second service en marche.", Why("M06.veille.autre"));
    });

    /// <summary>Test sans droits : la mention tient sur sa ligne, avec le mot de l'écran, et aucun nombre de corrections n'est annoncé.</summary>
    [Fact]
    public void A_test_without_rights_is_said_partial_on_its_own_line() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights(), elevatedAudit: false);
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;

        var lines = home.ScoreText.Split(Environment.NewLine);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Score : ", lines[0], StringComparison.Ordinal);
        Assert.Equal("Test partiel.", lines[1]);
        Assert.Equal("Réparer", home.RepairButtonText);
        Assert.Equal("Optimiser", home.OptimizeButtonText);
    });

    [Fact]
    public void Optimize_proposes_only_the_optimizations() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        await bench.ViewModel.RunAuditAsync();

        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Optimize));

        Assert.Equal(["M06.mieux"], Ids(bench));
        Assert.Equal("Faire 1 optimisation", bench.ViewModel.SimpleRepairTitle);
        Assert.Equal("Optimiser maintenant", bench.ViewModel.SimpleRepairGoLabel);
    });

    /// <summary>Une correction qui en accompagne d'autres : visible et décochable, jamais appliquée seule.</summary>
    [Fact]
    public void A_following_fix_is_on_the_sheet_and_never_goes_alone() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Results[0] = bench.Results[0] with { Findings = [.. bench.Results[0].Findings, TestBench.Finding("M06.suite", FindingStatus.Info)] };
        bench.Plan.Add(TestBench.Change("M06.suite") with { Follows = ["M06.mieux"] });
        List<IReadOnlyList<string>> applied = [];
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            applied.Add([.. (IReadOnlyList<string>)args[0]!]);
            return new ApplyResult(null, [.. applied[^1].Select(id => new ChangeOutcome(id, id, ChangeStatus.Applied, "fait"))], null);
        };
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;

        await home.Prepare!(SimpleFamily.Optimize);
        Assert.Equal(["M06.mieux", "M06.suite"], Ids(bench));
        Assert.All(home.ConfirmLines, l => Assert.True(l.IsChecked));

        // L'effet décoché emporte la correction qui le suit ; cochée seule à la main, elle ne compte pas.
        var (effect, following) = (home.ConfirmLines[0], home.ConfirmLines[1]);
        effect.IsChecked = false;
        Assert.False(following.IsChecked);
        following.IsChecked = true;
        Assert.False(home.CanConfirm);
        effect.IsChecked = true;
        Assert.Equal(2, home.ConfirmCheckedCount);

        // Décochée à la main, elle reste décochée et ne part pas.
        following.IsChecked = false;
        Assert.Equal(1, home.ConfirmCheckedCount);
        await home.Apply!(SimpleFamily.Optimize, [.. home.ConfirmLines.Where(l => l.IsChecked)]);
        Assert.Equal(["M06.mieux"], Assert.Single(applied));

        // Réparer autre chose ne l'amène pas.
        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));
        Assert.DoesNotContain("M06.suite", Ids(bench));
    });

    /// <summary>« Corriger » sur cette seule correction cocherait une case qui ne part jamais seule : le constat n'a pas ce bouton.</summary>
    [Fact]
    public void A_following_fix_gives_no_fix_button_to_its_finding() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Plan.Add(TestBench.Change("M06.suite") with { Follows = ["M06.mieux"] });
        await bench.ViewModel.RunAuditAsync();
        IFindingActions actions = bench.ViewModel;

        Assert.False(actions.CanFix(TestBench.Finding("M06.suite", FindingStatus.Info)));
        Assert.True(actions.CanFix(TestBench.Finding("M06.mieux", FindingStatus.Improvable)));
    });

    [Fact]
    public void In_the_corrections_tab_a_following_fix_goes_with_the_others_only() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Plan.Add(TestBench.Change("M06.suite") with { Follows = ["M06.mieux", "M06.panne"] });
        IReadOnlyList<string>? applied = null;
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            applied = [.. (IReadOnlyList<string>)args[0]!];
            return new ApplyResult(null, [.. applied.Select(id => new ChangeOutcome(id, id, ChangeStatus.Applied, "fait"))], null);
        };
        await bench.ViewModel.RunAuditAsync();
        ChangeViewModel Tab(string id) => bench.ViewModel.Changes.Single(c => c.Change.Id == id);

        Assert.True(Tab("M06.suite").IsSelected);
        Tab("M06.mieux").IsSelected = false;
        Assert.True(Tab("M06.suite").IsSelected);
        Tab("M06.panne").IsSelected = false;
        Assert.False(Tab("M06.suite").IsSelected);
        Tab("M06.panne").IsSelected = true;
        Assert.True(Tab("M06.suite").IsSelected);

        foreach (var change in bench.ViewModel.Changes)
        {
            change.IsSelected = change.Change.Id is "M06.suite" or "M06.veille.service";
        }

        Assert.Equal(1, bench.ViewModel.SelectedCount);
        await bench.ViewModel.ApplyAsync();
        Assert.Equal(["M06.veille.service"], applied);
    });

    [Fact]
    public void Without_rights_it_opens_them_then_audits_again_before_proposing() => UiThread.Run(async () =>
    {
        var rights = new Rights();
        using var bench = Bench(rights, elevatedAudit: false);
        await bench.ViewModel.RunAuditAsync();
        Assert.True(bench.ViewModel.IsLimitedAudit);
        Assert.Empty(bench.ViewModel.Changes);

        bench.ViewModel.OpenRepairRights = () =>
        {
            rights.Asked++;
            rights.Open = true;
            bench.Snapshot = bench.Snapshot with { IsElevated = true };
            return Task.FromResult(true);
        };

        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));

        Assert.Equal(1, rights.Asked);
        Assert.Equal(2, Count(bench, nameof(IMausEngine.RunAuditAsync)));
        Assert.False(bench.ViewModel.IsLimitedAudit);
        Assert.Equal(["M06.panne", "M06.veille.service"], Ids(bench));
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));
    });

    /// <summary>
    /// Une réparation annoncée sans les droits, que le test complet ne propose plus : l'accueil dit pourquoi, point par point, au lieu de laisser
    /// croire que MAUS n'arrive pas à l'appliquer (signalement du 26/12/2026).
    /// </summary>
    [Fact]
    public void A_repair_announced_before_the_rights_and_gone_after_them_is_explained_on_the_home() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights(), elevatedAudit: false);
        var home = bench.ViewModel.SimpleHome;
        await home.StartTest!();
        Assert.Equal(["Titre de M06.panne", "Titre de M06.expert", "Titre de M06.veille"], home.RepairLines.Select(l => l.Title));

        bench.ViewModel.OpenRepairRights = () =>
        {
            bench.Snapshot = bench.Snapshot with { IsElevated = true };
            bench.Results[0] = bench.Results[0] with
            {
                Findings = [.. bench.Results[0].Findings.Select(f => f.Id switch
                {
                    "M06.panne" => f with { Status = FindingStatus.Info, Fixable = false },
                    "M06.veille" => f with { Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Warning, Fixable = false },
                    _ => f,
                })],
            };
            return Task.FromResult(true);
        };
        await home.Prepare!(SimpleFamily.Repair);

        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "MAUS n'a rien à réparer seul pour l'instant.",
                "La première liste était une estimation. Voici ce que dit le test fait avec votre autorisation :",
                "• Titre de M06.panne : rien à changer.",
                "• Titre de M06.expert : à voir par vous-même.",
                "• Titre de M06.veille : marqué « voulu » par vous."),
            home.Notice);
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));

        // Redemandé avec les droits déjà là : rien n'avait été annoncé, la phrase reste courte.
        bench.ViewModel.HasRepairRights = () => true;
        await home.Prepare!(SimpleFamily.Repair);
        Assert.Equal("MAUS n'a rien à réparer seul pour l'instant.", home.Notice);
    });

    [Fact]
    public void An_audit_started_alone_by_the_new_rights_is_awaited_not_doubled() => UiThread.Run(async () =>
    {
        var rights = new Rights();
        using var bench = Bench(rights, elevatedAudit: false);
        await bench.ViewModel.RunAuditAsync();
        Task<bool>? auto = null;
        bench.ViewModel.OpenRepairRights = () =>
        {
            rights.Open = true;
            bench.Snapshot = bench.Snapshot with { IsElevated = true };

            // Comme « auditer dès que les droits sont là » : un audit part seul.
            auto = bench.ViewModel.RunAuditAsync();
            return Task.FromResult(true);
        };

        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));

        Assert.True(await auto!);
        Assert.Equal(2, Count(bench, nameof(IMausEngine.RunAuditAsync)));
        Assert.Equal(["M06.panne", "M06.veille.service"], Ids(bench));
    });

    [Fact]
    public void A_wanted_finding_stays_out_of_both_families_whatever_its_status() => UiThread.Run(() =>
    {
        var wanted = TestBench.Finding("M06.voulu", FindingStatus.Problem) with { AcknowledgedFrom = FindingStatus.Problem };
        var info = TestBench.Finding("M06.info", FindingStatus.Info);
        var unknown = TestBench.Finding("M06.gris", FindingStatus.Unknown);
        ModuleResult[] results = [new("M06", "Effets visuels", [wanted, info, unknown], TimeSpan.Zero)];

        // Le tri vient de SimpleVerdict (le même que l'écran simple) : un constat voulu, une information ou un indéterminé n'entre dans aucune famille.
        var verdict = SimpleVerdict.From(results, []);
        Assert.Empty(verdict.Repair);
        Assert.Empty(verdict.Optimize);
        Assert.Empty(verdict.DoItYourself);
        return Task.CompletedTask;
    });

    /// <summary>Un point mis de côté ne compte plus nulle part : le constat rappelle qu'il existe. Sans marque, aucune phrase.</summary>
    [Fact]
    public void The_simple_home_recalls_the_points_marked_as_wanted_after_a_test_with_rights() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        await bench.ViewModel.RunAuditAsync();
        Assert.Equal("1 constat marqué « voulu » ne compte pas dans ce score.", bench.ViewModel.SimpleHome.WantedNote);
        Assert.False(bench.ViewModel.IsScorePartial);

        bench.Results[0] = bench.Results[0] with { Findings = [.. bench.Results[0].Findings.Where(f => f.AcknowledgedFrom is null)] };
        await bench.ViewModel.RunAuditAsync();
        Assert.Null(bench.ViewModel.SimpleHome.WantedNote);
    });

    [Fact]
    public void A_family_without_automatic_fix_opens_no_sheet_and_says_maus_cannot_do_it_alone() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Plan.RemoveAll(c => c.Id == "M06.mieux");
        await bench.ViewModel.RunAuditAsync();

        Assert.False(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Optimize));

        Assert.False(bench.ViewModel.IsSimpleRepairConfirming);
        Assert.Empty(bench.ViewModel.SimpleRepairChoices);
        Assert.Equal("MAUS n'a rien à optimiser seul pour l'instant.", bench.ViewModel.SimpleRepairReport);
    });

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void On_a_pc_where_maus_applies_no_fix_the_simple_home_promises_nothing_and_asks_no_rights(bool managed, bool elevatedAudit) => UiThread.Run(async () =>
    {
        // PC géré par une organisation, ou gestion illisible : le moteur refuse toute correction, droits ou non.
        var rights = new Rights { Open = elevatedAudit };
        using var bench = Bench(rights, elevatedAudit);
        bench.Snapshot = bench.Snapshot with
        {
            Hardware = new HardwareProfile { FormFactor = FormFactor.Desktop, IsManaged = managed, ManagementUnknown = !managed },
            BlockingReason = "Aucune correction sur ce PC.",
        };
        await bench.ViewModel.RunAuditAsync();

        // Le constat : ni « Réparer » ni « Optimiser », tout est « à faire vous-même », et la raison est dite.
        var home = bench.ViewModel.SimpleHome;
        Assert.False(home.HasRepair);
        Assert.False(home.HasOptimize);
        Assert.False(home.ShowFixActions);
        Assert.False(home.ShowEstimateNote);
        Assert.Equal(4, home.DoItYourselfLines.Count);
        Assert.Equal("Aucune correction sur ce PC.", home.Notice);

        // Même appelée directement, la réparation ne demande aucun droit et ne refait aucun test.
        Assert.False(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));
        Assert.Equal(0, rights.Asked);
        Assert.Equal(1, Count(bench, nameof(IMausEngine.RunAuditAsync)));
        Assert.Empty(bench.ViewModel.SimpleRepairChoices);
        Assert.Equal("Aucune correction sur ce PC.", bench.ViewModel.SimpleRepairReport);
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));
    });

    [Fact]
    public void Refused_rights_change_nothing_and_say_so() => UiThread.Run(async () =>
    {
        var rights = new Rights();
        using var bench = Bench(rights, elevatedAudit: false);
        await bench.ViewModel.RunAuditAsync();

        Assert.False(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));

        Assert.Equal(1, rights.Asked);
        Assert.Equal(1, Count(bench, nameof(IMausEngine.RunAuditAsync)));
        Assert.Empty(bench.ViewModel.SimpleRepairChoices);
        Assert.False(bench.ViewModel.IsSimpleRepairConfirming);
        Assert.Contains("rien n'a été changé", bench.ViewModel.SimpleRepairReport, StringComparison.Ordinal);
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));
    });

    [Fact]
    public void Rights_that_could_not_open_say_why_on_the_simple_home() => UiThread.Run(async () =>
    {
        // Les droits par le vrai chemin : le moteur à la demande, dont le lancement échoue.
        using var bench = new TestBench();
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        bench.Results.Add(new("M06", "Effets visuels", [TestBench.Finding("M06.panne", FindingStatus.Problem)], TimeSpan.Zero));
        await bench.ViewModel.RunAuditAsync();
        using var onDemand = new OnDemandMausEngine(bench.Engine, _ =>
            Task.FromException<ElevatedEngineSession>(new EngineException("Le moteur de MAUS n'a pas démarré : un autre programme le bloque.")));
        EngineHost.Current = onDemand;
        bench.ViewModel.HasRepairRights = () => false;
        var home = bench.ViewModel.SimpleHome;

        await home.Prepare!(SimpleFamily.Repair);

        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.Equal("Le moteur de MAUS n'a pas démarré : un autre programme le bloque. Rien n'a été changé.", home.Notice);
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));
    });

    [Fact]
    public void Confirming_applies_only_the_checked_fixes_through_the_usual_path_with_a_restore_point() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        List<string>? applied = null;
        ApplyOptions? options = null;
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            applied = [.. (IReadOnlyList<string>)args[0]!];
            options = (ApplyOptions)args[1]!;
            Heal(bench, applied);
            return new ApplyResult(null, [.. applied.Select(id => new ChangeOutcome(id, id, ChangeStatus.Applied, "fait"))], null);
        };
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.Changes.Single(c => c.Change.Id == "M06.mieux").IsSelected = true;
        bench.ViewModel.CreateRestorePoint = false;

        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));
        bench.ViewModel.SimpleRepairChoices.Single(c => c.Change.Id == "M06.veille.service").IsSelected = false;
        Assert.Equal("Faire 1 réparation", bench.ViewModel.SimpleRepairTitle);
        await bench.ViewModel.ApplySimpleRepairAsync();

        Assert.Equal(["M06.panne"], applied);
        Assert.True(options!.CreateRestorePoint);

        // La feuille cochée est la seule confirmation : la fenêtre habituelle n'est pas montrée une seconde fois.
        Assert.DoesNotContain(bench.Questions, q => q.Title == "Appliquer les corrections ?");
        Assert.Equal(1, bench.ViewModel.SimpleRepairDoneCount);
        Assert.Equal("1 réparation faite.", bench.ViewModel.SimpleRepairReport);
        Assert.Empty(bench.ViewModel.SimpleRepairChoices);
        Assert.False(bench.ViewModel.IsSimpleRepairConfirming);

        // Les choix de l'onglet Corrections redeviennent ceux de l'utilisateur.
        Assert.False(bench.ViewModel.CreateRestorePoint);
        Assert.True(bench.ViewModel.Changes.Single(c => c.Change.Id == "M06.mieux").IsSelected);
    });

    [Fact]
    public void A_chosen_fix_the_engine_no_longer_offers_is_counted_apart() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Fake.Answers["ApplyAsync"] = _ =>
        {
            Heal(bench, ["M06.panne"]);
            return new ApplyResult(null, [new ChangeOutcome("M06.panne", "M06.panne", ChangeStatus.Applied, "fait")], null);
        };
        await bench.ViewModel.RunAuditAsync();
        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));
        Assert.Equal(2, bench.ViewModel.SimpleRepairSelectedCount);

        await bench.ViewModel.ApplySimpleRepairAsync();

        Assert.Equal(1, bench.ViewModel.SimpleRepairDoneCount);
        Assert.Equal(0, bench.ViewModel.SimpleRepairFailedCount);
        Assert.Equal("1 réparation faite." + Environment.NewLine + "1 correction n'a pas été appliquée : le nouveau contrôle ne la propose plus.", bench.ViewModel.SimpleRepairReport);
    });

    [Fact]
    public void Without_an_open_sheet_with_something_checked_nothing_is_applied() => UiThread.Run(async () =>
    {
        // La feuille cochée est la seule confirmation : sans elle, rien ne part.
        using var bench = Bench(new Rights { Open = true });
        await bench.ViewModel.RunAuditAsync();
        var before = bench.ViewModel.Changes.Select(c => c.IsSelected).ToList();

        // Aucune feuille ouverte.
        await bench.ViewModel.ApplySimpleRepairAsync();
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));

        // Feuille ouverte, tout décoché.
        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));
        foreach (var choice in bench.ViewModel.SimpleRepairChoices)
        {
            choice.IsSelected = false;
        }

        Assert.False(bench.ViewModel.CanConfirmSimpleRepair);
        await bench.ViewModel.ApplySimpleRepairAsync();
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));

        // Feuille refermée par « Pas maintenant ».
        bench.ViewModel.CancelSimpleRepairCommand.Execute(null);
        await bench.ViewModel.ApplySimpleRepairAsync();
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));
        Assert.Equal(before, bench.ViewModel.Changes.Select(c => c.IsSelected));
    });

    [Fact]
    public void The_corrections_tab_keeps_its_own_confirmation_and_the_sheet_adds_no_second_one() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Fake.Answers["ApplyAsync"] = args =>
            new ApplyResult(null, [.. ((IReadOnlyList<string>)args[0]!).Select(id => new ChangeOutcome(id, id, ChangeStatus.Applied, "fait"))], null);
        await bench.ViewModel.RunAuditAsync();

        // Onglet Corrections : sa fenêtre « Appliquer les corrections ? » reste, et la refuser n'applique rien.
        bench.Answer = (_, _) => false;
        foreach (var change in bench.ViewModel.Changes)
        {
            change.IsSelected = change.Change.Id == "M06.panne";
        }

        await bench.ViewModel.ApplyAsync();
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));
        Assert.Equal(1, bench.Questions.Count(q => q.Title == "Appliquer les corrections ?"));

        // Accueil simple : la feuille cochée vient d'être confirmée, aucune fenêtre de plus n'est montrée.
        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));
        await bench.ViewModel.ApplySimpleRepairAsync();
        Assert.Equal(1, Count(bench, nameof(IMausEngine.ApplyAsync)));
        Assert.Equal(1, bench.Questions.Count(q => q.Title == "Appliquer les corrections ?"));
    });

    [Fact]
    public void The_sheet_of_the_simple_home_says_the_warning_and_the_effect_of_each_fix() => UiThread.Run(async () =>
    {
        // La feuille remplace la fenêtre habituelle : ce que celle-ci disait (« À lire avant de continuer », moment de l'effet) y est.
        using var bench = Bench(new Rights { Open = true });
        var index = bench.Plan.FindIndex(c => c.Id == "M06.panne");
        bench.Plan[index] = TestBench.Change("M06.panne", warning: "L'écran clignote un instant.") with { Effect = ChangeEffect.Restart };
        bench.Fake.Answers["ApplyAsync"] = args =>
            new ApplyResult(null, [.. ((IReadOnlyList<string>)args[0]!).Select(id => new ChangeOutcome(id, id, ChangeStatus.Applied, "fait"))], null);
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;

        await home.Prepare!(SimpleFamily.Repair);

        Assert.Equal(SimpleStep.Confirm, home.Step);
        var warned = home.ConfirmLines.Single(l => l.Title == "Corriger M06.panne");
        Assert.Equal("L'écran clignote un instant.", warned.Warning);
        Assert.Equal("Effet après redémarrage du PC.", warned.Effect);
        Assert.Null(home.ConfirmLines.Single(l => l.Title != "Corriger M06.panne").Warning);
        Assert.Contains("L'écran clignote un instant.", warned.Help, StringComparison.Ordinal);
        var plain = home.ConfirmLines.Single(l => l.Title == "Corriger M06.veille.service");
        Assert.False(plain.HasWarning);
        Assert.False(plain.HasEffect);
        Assert.False(home.HasConfirmPolicyNotice);

        // « Réparer maintenant » : les lignes cochées partent, sans seconde fenêtre.
        await home.Apply!(SimpleFamily.Repair, [.. home.ConfirmLines]);
        Assert.Equal(1, Count(bench, nameof(IMausEngine.ApplyAsync)));
        Assert.DoesNotContain(bench.Questions, q => q.Title == "Appliquer les corrections ?");
        Assert.Equal(SimpleStep.Done, home.Step);
    });

    /// <summary>Avant d'appliquer, la carte, la feuille et la fenêtre disent le même moment, sans demander de savoir redémarrer l'Explorateur.</summary>
    [Fact]
    public void The_sheet_and_the_window_say_when_a_fix_takes_effect_with_the_words_of_its_card() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Plan[bench.Plan.FindIndex(c => c.Id == "M06.panne")] = TestBench.Change("M06.panne") with { Effect = ChangeEffect.ExplorerRestart };
        bench.Plan[bench.Plan.FindIndex(c => c.Id == "M06.veille.service")] = TestBench.Change("M06.veille.service") with { FindingId = "M06.veille", Effect = ChangeEffect.SignOut };
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;

        await home.Prepare!(SimpleFamily.Repair);
        Assert.Equal(2, home.ConfirmLines.Count);
        Assert.All(home.ConfirmLines, l => Assert.Equal("Effet à la prochaine ouverture de session.", l.Effect));
        home.NotNowCommand.Execute(null);

        bench.Answer = (_, _) => false;
        foreach (var change in bench.ViewModel.Changes)
        {
            change.IsSelected = change.Change.Id is "M06.panne" or "M06.veille.service";
        }

        await bench.ViewModel.ApplyAsync();
        var message = bench.Questions.Single(q => q.Title == "Appliquer les corrections ?").Message;
        Assert.Equal(2, message.Split("Effet à la prochaine ouverture de session").Length);
        Assert.DoesNotContain("Explorateur", message, StringComparison.Ordinal);
    });

    [Fact]
    public void Each_line_of_the_sheet_says_why_and_what_the_fix_can_cost() => UiThread.Run(async () =>
    {
        const string slower = "L'allumage peut être un peu plus lent.";
        SettingWrite[] policy = [new(SettingKey.Registry("HKLM", @"SOFTWARE\Policies\Exemple", "Valeur"), SettingValue.Dword(1))];
        using var bench = Bench(new Rights { Open = true });
        bench.Results.Add(new("M04", "Vie privée", [TestBench.Finding("M04.strategie", FindingStatus.Problem)], TimeSpan.Zero));
        bench.Plan[bench.Plan.FindIndex(c => c.Id == "M06.panne")] = TestBench.Change("M06.panne") with { Risk = slower };
        bench.Plan[bench.Plan.FindIndex(c => c.Id == "M06.veille.service")] = TestBench.Change("M06.veille.service") with
        {
            FindingId = "M06.veille", Writes = policy, Risk = PlannedChange.WithPolicyRisk("L'historique disparaît.", setsPolicy: true),
        };
        bench.Plan.Add(TestBench.Change("M04.strategie") with { Writes = policy, Risk = PlannedChange.WithPolicyRisk(null, setsPolicy: true) });
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;

        await home.Prepare!(SimpleFamily.Repair);

        var line = home.ConfirmLines.Single(l => l.Title == "Corriger M06.panne");
        Assert.Equal("Pourquoi", line.Why);
        Assert.Equal(TestBench.Shown("À savoir : " + slower), line.Risk);
        Assert.Contains(slower, line.Help, StringComparison.Ordinal);

        // L'avis sur les stratégies de Windows est donné une fois, en bas de la feuille : une ligne ne garde que son risque propre.
        Assert.Equal(TestBench.Shown("À savoir : L'historique disparaît."), home.ConfirmLines.Single(l => l.Title == "Corriger M06.veille.service").Risk);
        Assert.False(home.ConfirmLines.Single(l => l.Title == "Corriger M04.strategie").HasRisk);
        Assert.True(home.HasConfirmPolicyNotice);
    });

    /// <summary>Le gain écrit dans la correction arrive sur sa ligne, dans les deux feuilles. Il s'ajoute au reste : ni le risque, ni l'avertissement ne perdent un mot.</summary>
    [Fact]
    public void Each_line_of_the_sheet_says_what_the_fix_brings() => UiThread.Run(async () =>
    {
        const string privacy = "Plus de confidentialité, sans gain de vitesse.";
        const string updates = "Les correctifs peuvent de nouveau s'installer.";
        using var bench = Bench(new Rights { Open = true });
        bench.Plan[bench.Plan.FindIndex(c => c.Id == "M06.mieux")] = TestBench.Change("M06.mieux", warning: "L'écran clignote un instant.") with
        {
            Gain = privacy, Risk = "L'historique disparaît.", Effect = ChangeEffect.Restart,
        };
        bench.Plan[bench.Plan.FindIndex(c => c.Id == "M06.panne")] = TestBench.Change("M06.panne") with { Gain = updates };
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;

        await home.Prepare!(SimpleFamily.Optimize);
        var line = Assert.Single(home.ConfirmLines);
        Assert.Equal(TestBench.Shown("Gain : " + privacy), line.Gain);
        Assert.Equal(TestBench.Shown("À savoir : L'historique disparaît."), line.Risk);
        Assert.Equal("L'écran clignote un instant.", line.Warning);
        Assert.Equal(TestBench.Shown($"Pourquoi Gain : {privacy} À savoir : L'historique disparaît. L'écran clignote un instant. Effet après redémarrage du PC."), line.Help);

        // « Réparer » ouvre la même feuille ; une correction sans gain écrit n'en montre pas.
        home.NotNowCommand.Execute(null);
        await home.Prepare!(SimpleFamily.Repair);
        Assert.Equal(TestBench.Shown("Gain : " + updates), home.ConfirmLines.Single(l => l.Title == "Corriger M06.panne").Gain);
        Assert.False(home.ConfirmLines.Single(l => l.Title == "Corriger M06.veille.service").HasGain);
    });

    [Fact]
    public void See_the_fix_shows_that_one_alone_checked_and_applies_nothing() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;
        Assert.True(bench.ViewModel.SelectedCount > 1);

        home.DoItYourselfLines.Single(l => l.Title == "Titre de M06.expert").SeeFixCommand!.Execute(null);

        Assert.Equal(MainViewModel.TabFixes, bench.ViewModel.SelectedTab);
        Assert.Equal(["M06.expert"], bench.ViewModel.Changes.Where(c => c.IsSelected).Select(c => c.Change.Id));
        Assert.EndsWith("Les autres corrections ont été décochées.", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));
        Assert.Empty(bench.Questions);

        // La feuille de l'accueil simple garde son propre choix.
        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));
        Assert.Equal(["M06.panne", "M06.veille.service"], Ids(bench));
    });

    [Fact]
    public void Not_now_closes_the_sheet_without_applying() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        await bench.ViewModel.RunAuditAsync();
        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));

        bench.ViewModel.CancelSimpleRepairCommand.Execute(null);

        Assert.False(bench.ViewModel.IsSimpleRepairConfirming);
        Assert.Empty(bench.ViewModel.SimpleRepairChoices);
        Assert.False(bench.ViewModel.CanConfirmSimpleRepair);
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));
    });

    /// <summary>Le moteur d'essai répond ce que le test a prévu pour chaque correction, et garde la séance dans son journal.</summary>
    private static void Answer(TestBench bench, Func<string, ChangeOutcome> outcome, bool heal = true)
    {
        var count = 0;
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            var ids = (IReadOnlyList<string>)args[0]!;
            var outcomes = ids.Select(outcome).ToList();
            var done = outcomes.Where(o => o.Status == ChangeStatus.Applied).Select(o => o.ChangeId).ToList();
            var effects = outcomes.ToDictionary(o => o.ChangeId, o => o.Effect, StringComparer.Ordinal);
            var session = new JournalSession { Id = "s" + ++count, CreatedAt = DateTimeOffset.Now };
            session.Entries.AddRange(done.Select(id => new JournalEntry
            {
                ChangeId = id,
                ModuleId = "M06",
                ChangeTitle = "Corriger " + id,
                Key = SettingKey.Registry("HKCU", @"Software\Essai", id),
                Before = SettingValue.Dword(1),
                After = SettingValue.Dword(0),
                State = EntryState.Applied,
                Effect = effects[id],
            }));
            bench.Sessions.Add(session);
            if (heal)
            {
                Heal(bench, done);
            }

            return new ApplyResult(session, outcomes, null);
        };
    }

    private static ChangeOutcome Done(string id, ChangeEffect effect = ChangeEffect.Immediate) => new(id, "Corriger " + id, ChangeStatus.Applied, "fait", effect);

    /// <summary>« Réparer » ou « Optimiser », puis le bouton de la feuille, tout coché.</summary>
    private static async Task<SimpleHomeViewModel> FixAsync(TestBench bench, SimpleFamily family)
    {
        if (!bench.ViewModel.HasAudit)
        {
            await bench.ViewModel.RunAuditAsync();
        }

        var home = bench.ViewModel.SimpleHome;
        await home.Prepare!(family);
        Assert.Equal(SimpleStep.Confirm, home.Step);
        await home.Apply!(family, [.. home.ConfirmLines]);
        return home;
    }

    /// <summary>Accueil simple affiché, et rappel de redémarrage d'essai : les préférences d'affichage sont communes à tous les essais.</summary>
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

    [Fact]
    public void A_fix_without_effect_is_named_with_its_reason_and_never_celebrated() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Plan.RemoveAll(c => c.Id == "M06.veille.service");
        Answer(bench, id => Done(id), heal: false);

        var home = await FixAsync(bench, SimpleFamily.Repair);

        Assert.Equal(SimpleStep.Done, home.Step);
        Assert.False(home.ShowConfetti);
        Assert.Equal("C'est terminé", home.DoneTitle);
        Assert.Equal(0, home.DoneCount);
        Assert.StartsWith("Corriger M06.panne : Écrit, mais Windows n'en tient pas compte", Assert.Single(home.DoneDetails), StringComparison.Ordinal);

        // La valeur est écrite : elle s'annule.
        Assert.True(home.CanUndo);
    });

    [Fact]
    public void A_failed_or_impossible_fix_is_counted_and_named_with_its_reason() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => id == "M06.panne"
            ? new ChangeOutcome(id, "Corriger " + id, ChangeStatus.Failed, "Écriture refusée : valeurs d'origine remises.")
            : new ChangeOutcome(id, "Corriger " + id, ChangeStatus.Skipped, "Valeur d'origine illisible : rien n'a été modifié.", NotAllowed: true));

        var home = await FixAsync(bench, SimpleFamily.Repair);

        Assert.Equal(SimpleStep.Done, home.Step);
        Assert.Equal("2 réparations n'ont pas pu être faites.", home.FailedText);
        Assert.Equal(["Corriger M06.panne : Écriture refusée : valeurs d'origine remises.", "Corriger M06.veille.service : Valeur d'origine illisible : rien n'a été modifié."], home.DoneDetails);
        Assert.False(home.ShowConfetti);
        Assert.False(home.CanUndo);
    });

    [Fact]
    public void Fixes_already_in_place_say_so_on_the_results() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => new ChangeOutcome(id, "Corriger " + id, ChangeStatus.Skipped, "Déjà en place : rien à modifier."));

        var home = await FixAsync(bench, SimpleFamily.Repair);

        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.Contains("Corriger M06.panne : Déjà en place : rien à modifier.", home.Notice, StringComparison.Ordinal);
        Assert.Contains("Corriger M06.veille.service : Déjà en place : rien à modifier.", home.Notice, StringComparison.Ordinal);
    });

    /// <summary>L'écran de fin nomme ce qui a été changé, avec le critère du nombre : ni en échec, ni sans effet, ni déjà en place.</summary>
    [Fact]
    public void The_end_names_each_repair_done_with_the_same_criterion_as_its_count() => OnSimpleHome(async () =>
    {
        // Déjà en place : ni comptée, ni nommée.
        using (var bench = Bench(new Rights { Open = true }))
        {
            Answer(bench, id => id == "M06.panne" ? Done(id) : new ChangeOutcome(id, "Corriger " + id, ChangeStatus.Skipped, "Déjà en place : rien à modifier."));
            var home = await FixAsync(bench, SimpleFamily.Repair);
            Assert.Equal(SimpleStep.Done, home.Step);
            Assert.Equal(1, home.DoneCount);
            Assert.Equal(["Corriger M06.panne"], home.DoneChanged);
            Assert.Equal("Ce que MAUS a changé (1)", home.DoneChangedHeading);
            Assert.Empty(home.DoneDetails);
        }

        // Une réussie, une en échec : l'échec reste dit dans son encadré, la réussie dans la liste.
        using (var bench = Bench(new Rights { Open = true }))
        {
            Answer(bench, id => id == "M06.panne"
                ? new ChangeOutcome(id, "Corriger " + id, ChangeStatus.Failed, "Écriture refusée : valeurs d'origine remises.")
                : Done(id));
            var home = await FixAsync(bench, SimpleFamily.Repair);
            Assert.Equal(["Corriger M06.veille.service"], home.DoneChanged);
            Assert.Equal(home.DoneCount, home.DoneChanged.Count);
            Assert.Equal(["Corriger M06.panne : Écriture refusée : valeurs d'origine remises."], home.DoneDetails);
        }

        // Écrite mais sans effet d'après le nouvel audit : dite dans l'encadré, jamais dans la liste. L'autre n'est pas relue : elle y est, sans dire « vérifiée ».
        using (var bench = Bench(new Rights { Open = true }))
        {
            Answer(bench, id => Done(id), heal: false);
            var home = await FixAsync(bench, SimpleFamily.Repair);
            Assert.Equal(["Corriger M06.veille.service"], home.DoneChanged);
            Assert.Equal(home.DoneCount, home.DoneChanged.Count);
            Assert.StartsWith("Corriger M06.panne : Écrit, mais Windows n'en tient pas compte", Assert.Single(home.DoneDetails), StringComparison.Ordinal);
        }
    });

    [Fact]
    public void The_end_lists_every_repair_done_and_folds_the_list_beyond_five() => OnSimpleHome(async () =>
    {
        using (var bench = Bench(new Rights { Open = true }))
        {
            Answer(bench, id => Done(id));
            var home = await FixAsync(bench, SimpleFamily.Repair);
            Assert.Equal(["Corriger M06.panne", "Corriger M06.veille.service"], home.DoneChanged);
            Assert.True(home.DoneChangedOpen);
        }

        using (var bench = Bench(new Rights { Open = true }))
        {
            foreach (var i in Enumerable.Range(1, 5))
            {
                bench.Plan.Add(TestBench.Change("M06.panne" + i) with { FindingId = "M06.panne" });
            }

            Answer(bench, id => Done(id));
            var home = await FixAsync(bench, SimpleFamily.Repair);
            Assert.Equal(7, home.DoneCount);
            Assert.Equal(7, home.DoneChanged.Count);
            Assert.False(home.DoneChangedOpen);
        }
    });

    /// <summary>Le lendemain, l'accueil rappelle la date des dernières corrections tant que le journal, relu en entier, en propose une à annuler.</summary>
    [Fact]
    public void The_home_finds_the_last_fixes_again_until_nothing_can_be_undone() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Assert.Null(bench.Store.Load().LastFixAt);
        Assert.Null(bench.Reopen().SimpleHome.LastFix);
        Answer(bench, id => Done(id));
        var before = DateTimeOffset.Now;

        var home = await FixAsync(bench, SimpleFamily.Repair);

        // Gardée avec les choix d'affichage : MAUS fermé puis rouvert la retrouve, sans droits et sans relire le journal.
        var kept = bench.Store.Load().LastFixAt;
        Assert.InRange(kept!.Value, before, DateTimeOffset.Now);
        Assert.Equal(kept, home.LastFix);
        var next = bench.Reopen().SimpleHome;
        Assert.Equal(kept, next.LastFix);
        Assert.True(next.ShowLastFix);
        Assert.StartsWith("Dernières corrections : ", next.LastFixText, StringComparison.Ordinal);

        // Tout est annulé, mais le journal n'a pas été relu en entier, ou pas du tout : la date reste.
        var session = Assert.Single(bench.Sessions);
        session.Entries.ForEach(e => e.State = EntryState.Reverted);
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing(bench.Sessions, 1);
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);
        Assert.Equal(kept, bench.Store.Load().LastFixAt);
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("occupé");
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);
        Assert.Equal(kept, bench.Store.Load().LastFixAt);

        // Lu en entier, la séance annulée ne donne plus sa date : celle d'une autre séance, encore à annuler, la remplace.
        var other = new JournalSession { Id = "autre", CreatedAt = DateTimeOffset.Now };
        other.Entries.Add(new JournalEntry
        {
            ChangeId = "M06.autre",
            ModuleId = "M06",
            ChangeTitle = "Corriger M06.autre",
            Key = SettingKey.Registry("HKCU", @"Software\Essai", "autre"),
            Before = SettingValue.Dword(1),
            After = SettingValue.Dword(0),
            State = EntryState.Applied,
        });
        bench.Sessions.Add(other);
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing(bench.Sessions, 0);
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);
        Assert.Equal(other.CreatedAt, bench.Store.Load().LastFixAt);

        // Lu en entier, plus rien à annuler : la ligne disparaît, ici et à la prochaine ouverture.
        other.Entries.ForEach(e => e.State = EntryState.Reverted);
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);
        Assert.Null(bench.Store.Load().LastFixAt);
        Assert.Null(home.LastFix);
        Assert.False(home.ShowLastFix);
        Assert.Null(bench.Reopen().SimpleHome.LastFix);
    });

    [Fact]
    public void Undoing_everything_from_the_end_clears_the_date_of_the_last_fixes() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        bench.Fake.Answers["RevertAsync"] = args =>
        {
            var session = bench.Sessions.Single(s => s.Id == (string)args[0]!);
            session.Entries.ForEach(e => e.State = EntryState.Reverted);
            return new RevertResult(session, [.. session.Entries.Select(e => new RevertOutcome(e.ChangeId, e.ChangeTitle, "réglage", RevertStatus.Reverted, "Valeur d'origine remise."))]);
        };
        var home = await FixAsync(bench, SimpleFamily.Repair);
        Assert.NotNull(bench.Store.Load().LastFixAt);

        await home.Undo!();

        Assert.Null(bench.Store.Load().LastFixAt);
        Assert.Null(home.LastFix);
        Assert.Null(bench.Reopen().SimpleHome.LastFix);
    });

    /// <summary>Une date de corrections ne vient que de corrections écrites : un refus, un échec ou « déjà en place » n'en laissent pas.</summary>
    [Fact]
    public void Nothing_written_leaves_no_date_of_fixes() => OnSimpleHome(async () =>
    {
        using (var bench = Bench(new Rights { Open = true }))
        {
            Answer(bench, id => new ChangeOutcome(id, "Corriger " + id, ChangeStatus.Failed, "Écriture refusée : valeurs d'origine remises."));
            await FixAsync(bench, SimpleFamily.Repair);
            Assert.Null(bench.Store.Load().LastFixAt);
        }

        using (var bench = Bench(new Rights { Open = true }))
        {
            Answer(bench, id => new ChangeOutcome(id, "Corriger " + id, ChangeStatus.Skipped, "Déjà en place : rien à modifier."));
            await FixAsync(bench, SimpleFamily.Repair);
            Assert.Null(bench.Store.Load().LastFixAt);
            Assert.Null(bench.Reopen().SimpleHome.LastFix);
        }
    });

    private static JournalSession SessionWith(string id, DateTimeOffset at, params EntryState[] states)
    {
        var session = new JournalSession { Id = id, CreatedAt = at };
        session.Entries.AddRange(states.Select((state, i) => new JournalEntry
        {
            ChangeId = "M06.essai" + i,
            ModuleId = "M06",
            ChangeTitle = "Corriger M06.essai" + i,
            Key = SettingKey.Registry("HKCU", @"Software\Essai", id + i),
            Before = SettingValue.Dword(1),
            After = SettingValue.Dword(0),
            State = state,
        }));
        return session;
    }

    /// <summary>Le moteur s'arrête pendant les corrections : les premières sont écrites et notées, l'accueil les retrouve le lendemain, même sans journal lisible.</summary>
    [Fact]
    public void Fixes_cut_short_by_the_engine_still_leave_their_date() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Fake.Answers["ApplyAsync"] = _ =>
        {
            bench.Sessions.Add(SessionWith("s1", DateTimeOffset.Now, EntryState.Applied));
            return new IOException("moteur arrêté");
        };
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("moteur arrêté");
        var before = DateTimeOffset.Now;

        await FixAsync(bench, SimpleFamily.Repair);

        Assert.InRange(bench.Store.Load().LastFixAt!.Value, before, DateTimeOffset.Now);
        Assert.NotNull(bench.Reopen().SimpleHome.LastFix);
    });

    /// <summary>Refusée avant d'arriver au moteur : aucune séance, aucune date.</summary>
    [Fact]
    public void Fixes_never_sent_to_the_engine_leave_no_date() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Fake.Answers["ApplyAsync"] = _ => new Maus.Core.Engine.Broker.EngineUnavailableException("moteur arrêté");

        await FixAsync(bench, SimpleFamily.Repair);

        Assert.Null(bench.Store.Load().LastFixAt);
        Assert.Null(bench.Reopen().SimpleHome.LastFix);
    });

    /// <summary>Une seule correction échoue et son retour arrière aussi : la valeur est peut-être encore en place, le journal la propose, la date aussi.</summary>
    [Fact]
    public void A_failed_rollback_still_leaves_the_date_of_the_fixes() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            var session = SessionWith("s1", DateTimeOffset.Now, EntryState.RollbackFailed);
            bench.Sessions.Add(session);
            return new ApplyResult(session, [.. ((IReadOnlyList<string>)args[0]!).Select(id => new ChangeOutcome(id, "Corriger " + id, ChangeStatus.Failed, "Écriture refusée."))], null);
        };

        await FixAsync(bench, SimpleFamily.Repair);

        Assert.NotNull(bench.Store.Load().LastFixAt);
        Assert.NotNull(bench.Reopen().SimpleHome.LastFix);
    });

    /// <summary>Corrections faites avec une version qui ne notait pas la date : le journal, lu, la redonne ; une lecture partielle ne remplace pas une date déjà là.</summary>
    [Fact]
    public void The_journal_gives_back_the_date_of_fixes_made_before_it_was_kept() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        var early = DateTimeOffset.Now.AddDays(-9);
        var recent = DateTimeOffset.Now.AddDays(-2);
        bench.Sessions.Add(SessionWith("ancienne", early, EntryState.Applied));
        bench.Sessions.Add(SessionWith("recente", recent, EntryState.Applied));
        bench.Sessions.Add(SessionWith("annulee", DateTimeOffset.Now.AddDays(-1), EntryState.Reverted));
        Assert.Null(bench.Store.Load().LastFixAt);

        // Lecture partielle, aucune date gardée : celle de la séance annulable la plus récente.
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing(bench.Sessions, 1);
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);
        Assert.Equal(recent, bench.Store.Load().LastFixAt);
        Assert.Equal(recent, bench.Reopen().SimpleHome.LastFix);

        // Lecture partielle, une date déjà gardée : elle reste.
        bench.Store.Save(bench.Store.Load() with { LastFixAt = early });
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);
        Assert.Equal(early, bench.Store.Load().LastFixAt);

        // Lecture complète : la date de la séance annulable la plus récente.
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing(bench.Sessions, 0);
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);
        Assert.Equal(recent, bench.Store.Load().LastFixAt);
    });

    /// <summary>Séance du 20 annulée, séance du 1er encore à annuler : l'accueil dit le 1er, pas une séance que l'Historique montre déjà annulée.</summary>
    [Fact]
    public void The_date_is_not_that_of_a_session_already_undone() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        var older = DateTimeOffset.Now.AddDays(-20);
        var newer = DateTimeOffset.Now.AddDays(-2);
        bench.Sessions.Add(SessionWith("premiere", older, EntryState.Applied));
        bench.Sessions.Add(SessionWith("seconde", newer, EntryState.Applied));
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);
        Assert.Equal(newer, bench.Store.Load().LastFixAt);

        bench.Sessions.Single(s => s.Id == "seconde").Entries.ForEach(e => e.State = EntryState.Reverted);
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);

        Assert.Equal(older, bench.Store.Load().LastFixAt);
        Assert.Equal(older, bench.ViewModel.SimpleHome.LastFix);
        Assert.Equal(older, bench.Reopen().SimpleHome.LastFix);
    });

    /// <summary>MAUS fermé (question acceptée) pendant que le moteur écrit : la date est posée avant de quitter. Fermé à tout autre moment, rien n'est posé.</summary>
    [Fact]
    public void Closing_while_the_engine_writes_keeps_the_date_of_the_fixes() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        var place = new Maus.Core.Preferences.WindowPlacement(10, 10, 800, 600, false);
        bench.ViewModel.RememberView(place);
        Assert.Null(bench.Store.Load().LastFixAt);

        DateTimeOffset? whileWriting = null;
        Answer(bench, id => Done(id));
        var answer = bench.Fake.Answers["ApplyAsync"];
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            bench.ViewModel.RememberView(place);
            whileWriting = bench.Store.Load().LastFixAt;
            return answer(args);
        };

        await FixAsync(bench, SimpleFamily.Repair);

        Assert.NotNull(whileWriting);
    });

    private const string CutShort = "s'est arrêté avant la fin des corrections";

    /// <summary>
    /// MAUS tué, ou PC éteint, pendant que le moteur écrit : la réponse n'arrive jamais. L'ouverture suivante le dit sans droits, avec le chemin
    /// vers l'Historique ; le journal, relu en entier, remplace cet avis par ce qu'il sait, puis plus rien n'en parle.
    /// </summary>
    [Fact]
    public void Fixes_cut_by_a_crash_are_told_at_the_next_opening_until_the_journal_is_read() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Assert.Null(bench.Store.Load().FixStartedAt);
        MainViewModel? next = null;
        Answer(bench, id => Done(id));
        var answer = bench.Fake.Answers["ApplyAsync"];
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            next = bench.Reopen();
            return answer(args);
        };
        var before = DateTimeOffset.Now;
        await FixAsync(bench, SimpleFamily.Repair);

        // La fenêtre rouverte pendant l'écriture n'a rien lu encore : elle lit la note telle qu'une coupure l'aurait laissée.
        Assert.Null(bench.Store.Load().FixStartedAt);
        bench.Store.Save(bench.Store.Load() with { FixStartedAt = before, LastFixAt = null });
        var home = next!.SimpleHome;
        Assert.Contains(CutShort, home.Notice, StringComparison.Ordinal);
        Assert.Contains(before.LocalDateTime.ToString("d", Maus.Core.Localization.Texts.Culture), home.Notice, StringComparison.Ordinal);
        Assert.Equal(next.JournalAlert, home.Notice);
        Assert.Equal(next.JournalAlert, next.StatusText);
        Assert.True(home.ShowLastFix);
        Assert.StartsWith("Corrections interrompues : ", home.LastFixText, StringComparison.Ordinal);

        // Journal pas lu : l'avis et la note restent.
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("occupé");
        await next.RefreshJournalAsync(withoutAsking: true);
        Assert.Contains(CutShort, home.Notice, StringComparison.Ordinal);
        Assert.Equal(before, bench.Store.Load().FixStartedAt);

        // Lu en entier : la correction coupée est nommée, et l'ouverture suivante ne parle plus que de ce qui s'annule.
        var session = SessionWith("coupee", before, EntryState.Applied, EntryState.Pending);
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([session], 0);
        await next.RefreshJournalAsync(withoutAsking: true);
        Assert.Contains("a été interrompue : « Corriger M06.essai1 »", home.Notice, StringComparison.Ordinal);
        Assert.DoesNotContain(CutShort, home.Notice, StringComparison.Ordinal);
        Assert.Equal(next.JournalAlert, next.StatusText);
        Assert.Contains("celles qui ont été faites sont dans la liste", next.JournalSummary, StringComparison.Ordinal);
        Assert.StartsWith("Dernières corrections : ", home.LastFixText, StringComparison.Ordinal);
        Assert.Null(bench.Store.Load().FixStartedAt);
        var later = bench.Reopen();
        Assert.Null(later.SimpleHome.Notice);
        Assert.Equal(before, later.SimpleHome.LastFix);
    });

    /// <summary>
    /// Rien d'interrompu dans le journal, une fois lu : l'avis s'en va de partout, et l'Historique répond, y compris quand aucune correction n'a
    /// été faite. Une vieille séance illisible pour de bon ne le fait pas revenir à chaque ouverture : c'est peut-être la séance coupée, et la
    /// réponse le dit.
    /// </summary>
    [Theory]
    [InlineData(true, 0, "celles qui ont été faites sont dans la liste")]
    [InlineData(true, 1, "celles qui ont été faites sont dans la liste")]
    [InlineData(false, 0, "le journal n'en a noté aucune")]
    [InlineData(false, 1, "aucune n'est dans la liste, mais une partie du journal n'a pas pu être lue")]
    public void Once_read_the_history_answers_and_the_notice_leaves_every_page(bool written, int unreadable, string answer) => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        var cut = DateTimeOffset.Now.AddHours(-1);
        bench.Store.Save(bench.Store.Load() with { FixStartedAt = cut });
        List<JournalSession> sessions = [SessionWith("ancienne", cut.AddDays(-3), EntryState.Applied)];
        if (written)
        {
            sessions.Insert(0, SessionWith("coupee", cut.AddSeconds(40), EntryState.Applied));
        }

        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing(sessions, unreadable);
        var next = bench.Reopen();
        Assert.Contains(CutShort, next.SimpleHome.Notice, StringComparison.Ordinal);

        await next.RefreshJournalAsync(withoutAsking: true);

        Assert.Null(next.JournalAlert);
        Assert.Null(next.SimpleHome.Notice);
        Assert.StartsWith("Dernières corrections : ", next.SimpleHome.LastFixText, StringComparison.Ordinal);
        Assert.DoesNotContain(CutShort, next.StatusText, StringComparison.Ordinal);
        Assert.Contains(answer, next.StatusText, StringComparison.Ordinal);
        Assert.Contains(answer, next.JournalSummary, StringComparison.Ordinal);
        Assert.Null(bench.Store.Load().FixStartedAt);
        Assert.Null(bench.Reopen().SimpleHome.Notice);
    });

    /// <summary>« Actualiser » : la séance illisible un instant se lit, et la réponse suit. Une lecture ratée ne répond rien, au-dessus d'une liste vide.</summary>
    [Fact]
    public void The_answer_about_a_cut_follows_every_reading_of_the_journal() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        var cut = DateTimeOffset.Now.AddHours(-1);
        bench.Store.Save(bench.Store.Load() with { FixStartedAt = cut });
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([], 1);
        var next = bench.Reopen();
        Assert.Contains(CutShort, next.SimpleHome.Notice, StringComparison.Ordinal);
        await next.RefreshJournalAsync(withoutAsking: true);
        Assert.Contains("aucune n'est dans la liste", next.JournalSummary, StringComparison.Ordinal);

        bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("occupé");
        await next.RefreshJournalAsync(withoutAsking: true);
        Assert.Contains("n'a pas pu être lu", next.JournalSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("interrompues", next.JournalSummary, StringComparison.Ordinal);

        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([SessionWith("coupee", cut.AddSeconds(40), EntryState.Applied)], 0);
        await next.RefreshJournalAsync(withoutAsking: true);
        foreach (var text in new[] { next.JournalSummary, next.StatusText })
        {
            Assert.Contains("celles qui ont été faites sont dans la liste", text, StringComparison.Ordinal);
            Assert.DoesNotContain("aucune n'est dans la liste", text, StringComparison.Ordinal);
        }
    });

    /// <summary>Rien noté de la coupure : la séance d'un autre compte, ou la réparation suivante de cette fenêtre, ne passe pas pour elle.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_a_session_of_the_cut_answers_for_it(bool otherAccount) => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        var cut = DateTimeOffset.Now.AddHours(-1);
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("occupé");
        bench.Store.Save(bench.Store.Load() with { FixStartedAt = cut });
        if (otherAccount)
        {
            bench.Sessions.Add(new JournalSession { Id = "autre", CreatedAt = cut.AddMinutes(5), UserSid = "S-1-5-21-1-2-3-1001" });
        }
        else
        {
            Answer(bench, id => Done(id));
            var answer = bench.Fake.Answers["ApplyAsync"];
            bench.Fake.Answers["ApplyAsync"] = args =>
            {
                bench.Sessions.Add(SessionWith("suivante", DateTimeOffset.Now, EntryState.Applied));
                return answer(args);
            };
            await FixAsync(bench, SimpleFamily.Repair);
            Assert.Equal(cut, bench.Store.Load().FixStartedAt);
        }

        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing(bench.Sessions, 0);
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);

        Assert.NotEmpty(bench.ViewModel.Sessions);
        Assert.Contains("le journal n'en a noté aucune", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        Assert.Null(bench.Store.Load().FixStartedAt);
    });

    /// <summary>
    /// Le PC s'éteint : Windows peut arrêter le moteur avant la fenêtre, et personne ne lit son compte rendu. La note reste, l'ouverture suivante le
    /// dit. Dans la même fenêtre, qui l'a déjà dit, le journal relu suffit à l'effacer.
    /// </summary>
    [Fact]
    public void An_engine_stopped_without_an_answer_leaves_the_note_until_the_journal_is_read() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        var place = new Maus.Core.Preferences.WindowPlacement(10, 10, 800, 600, false);
        bench.Fake.Answers["ApplyAsync"] = _ => new IOException("moteur arrêté");
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("moteur arrêté");

        await FixAsync(bench, SimpleFamily.Repair);
        bench.ViewModel.RememberView(place);

        Assert.StartsWith("Corrections interrompues : ", bench.ViewModel.SimpleHome.LastFixText, StringComparison.Ordinal);
        var next = bench.Reopen();
        Assert.Contains(CutShort, next.SimpleHome.Notice, StringComparison.Ordinal);
        Assert.StartsWith("Corrections interrompues : ", next.SimpleHome.LastFixText, StringComparison.Ordinal);

        // Rien d'écrit : ni avis, ni date de corrections qui n'ont pas eu lieu, même après la fermeture.
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([], 0);
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);
        bench.ViewModel.RememberView(place);
        Assert.DoesNotContain("interrompues", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        Assert.False(bench.ViewModel.SimpleHome.ShowLastFix);
        Assert.Null(bench.Reopen().SimpleHome.Notice);
        Assert.False(bench.Reopen().SimpleHome.ShowLastFix);
    });

    /// <summary>Corrections finies, mais leur note reste sur le disque (fichier occupé) : cette fenêtre ne les dit pas coupées, et la fermeture l'efface.</summary>
    [Fact]
    public void Finished_fixes_are_never_told_cut_when_their_note_cannot_be_erased() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        var store = new BusyStore();
        store.Save(bench.Store.Load());
        var window = bench.Reopen(preferences: store);
        await window.RunAuditAsync();
        foreach (var change in window.Changes)
        {
            change.IsSelected = change.Change.Id == "M06.panne";
        }

        Answer(bench, id => Done(id));
        var answer = bench.Fake.Answers["ApplyAsync"];
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            store.Busy = true;
            bench.Sessions.Add(SessionWith("faite", DateTimeOffset.Now, EntryState.Applied));
            return answer(args);
        };
        await window.ApplyAsync();

        Assert.NotNull(store.Load().FixStartedAt);
        Assert.NotEmpty(window.Sessions);
        Assert.DoesNotContain("interrompues", window.JournalSummary, StringComparison.Ordinal);
        Assert.Null(window.JournalAlert);

        store.Busy = false;
        window.RememberView(new Maus.Core.Preferences.WindowPlacement(10, 10, 800, 600, false));
        Assert.Null(store.Load().FixStartedAt);
        Assert.Null(bench.Reopen(preferences: store).SimpleHome.Notice);
    });

    private sealed class BusyStore : Maus.Core.Preferences.IPreferencesStore
    {
        private Maus.Core.Preferences.UserPreferences _value = Maus.Core.Preferences.UserPreferences.Default;

        public bool Busy { get; set; }

        public Maus.Core.Preferences.UserPreferences Load() => _value;

        public void Save(Maus.Core.Preferences.UserPreferences preferences) => _value = Busy ? throw new IOException("occupé") : preferences;
    }

    /// <summary>
    /// Une correction interrompue, puis annulée : MAUS ne redemande pas de l'annuler parce qu'une autre séance, vieille, reste illisible.
    /// </summary>
    [Fact]
    public void An_interrupted_fix_once_undone_is_not_asked_for_again_because_of_an_unreadable_session() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        var at = DateTimeOffset.Now.AddHours(-1);
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([SessionWith("coupee", at, EntryState.Applied, EntryState.Pending)], 1);
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);
        Assert.Contains("a été interrompue : « Corriger M06.essai1 »", bench.ViewModel.JournalAlert, StringComparison.Ordinal);

        // Absente de cette lecture : c'est peut-être elle, la séance illisible.
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([], 2);
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);
        Assert.NotNull(bench.ViewModel.JournalAlert);

        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing([SessionWith("coupee", at, EntryState.Applied, EntryState.Reverted)], 1);
        await bench.ViewModel.RefreshJournalAsync(withoutAsking: true);
        Assert.Null(bench.ViewModel.JournalAlert);
    });

    /// <summary>La note est sur le disque avant la première écriture, et la réponse du moteur l'efface, bonne ou mauvaise : la fenêtre la dit elle-même.</summary>
    [Theory]
    [InlineData("faites")]
    [InlineData("bloquées")]
    [InlineData("refusées")]
    [InlineData("jamais envoyées")]
    [InlineData("moteur arrêté")]
    public void The_start_of_the_fixes_is_noted_before_writing_and_forgotten_with_the_answer(string end) => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        var answer = bench.Fake.Answers["ApplyAsync"];
        DateTimeOffset? whileWriting = null;
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            whileWriting = bench.Store.Load().FixStartedAt;
            return end switch
            {
                "faites" => answer(args),
                "bloquées" => new ApplyResult(null, [], null, "Windows est en cours de mise à jour."),
                "refusées" => new Maus.Core.Engine.Broker.EngineDeclinedException("refusé"),
                "jamais envoyées" => new Maus.Core.Engine.Broker.EngineUnavailableException("moteur absent"),
                _ => new IOException("moteur arrêté"),
            };
        };
        var before = DateTimeOffset.Now;

        await FixAsync(bench, SimpleFamily.Repair);

        Assert.InRange(whileWriting!.Value, before, DateTimeOffset.Now);
        Assert.DoesNotContain("interrompues", bench.ViewModel.JournalSummary, StringComparison.Ordinal);
        Assert.Null(bench.Store.Load().FixStartedAt);
        Assert.Null(bench.Reopen().SimpleHome.Notice);
    });

    /// <summary>
    /// Une coupure d'avant, et une réparation refusée : l'Historique n'a toujours rien montré, la note reste. Une réparation faite relit le
    /// journal : la note s'en va avec l'avis.
    /// </summary>
    [Fact]
    public void An_earlier_cut_is_only_forgotten_once_the_journal_was_read() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        var cut = DateTimeOffset.Now.AddDays(-1);
        bench.Fake.Answers["BrowseJournalAsync"] = _ => new IOException("occupé");
        bench.Store.Save(bench.Store.Load() with { FixStartedAt = cut });
        DateTimeOffset? whileWriting = null;
        bench.Fake.Answers["ApplyAsync"] = _ =>
        {
            whileWriting = bench.Store.Load().FixStartedAt;
            return new Maus.Core.Engine.Broker.EngineDeclinedException("refusé");
        };

        await FixAsync(bench, SimpleFamily.Repair);

        Assert.Equal(cut, whileWriting);
        Assert.Equal(cut, bench.Store.Load().FixStartedAt);
        Assert.Contains(CutShort, bench.Reopen().SimpleHome.Notice, StringComparison.Ordinal);

        bench.Fake.Answers["BrowseJournalAsync"] = _ => new JournalListing(bench.Sessions, 0);
        Answer(bench, id => Done(id));
        await FixAsync(bench, SimpleFamily.Repair);

        Assert.Null(bench.Store.Load().FixStartedAt);
        Assert.Null(bench.Reopen().SimpleHome.Notice);
    });

    /// <summary>MAUS fermé pendant les corrections (question acceptée) : la fermeture ne retire pas la note, l'ouverture suivante dit la même chose.</summary>
    [Fact]
    public void Closing_during_the_fixes_leaves_the_note_for_the_next_opening() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        string? notice = null;
        Answer(bench, id => Done(id));
        var answer = bench.Fake.Answers["ApplyAsync"];
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            bench.ViewModel.RememberView(new Maus.Core.Preferences.WindowPlacement(10, 10, 800, 600, false));
            notice = bench.Reopen().SimpleHome.Notice;
            return answer(args);
        };

        await FixAsync(bench, SimpleFamily.Repair);

        Assert.Contains(CutShort, notice, StringComparison.Ordinal);
    });

    /// <summary>
    /// Une question du moteur (constat « voulu ») retient l'enregistrement des choix jusqu'à deux minutes : les corrections partent quand même, et
    /// leur note, écrite en retard, ne fait pas passer pour coupées des corrections finies.
    /// </summary>
    [Fact]
    public void A_choice_waiting_for_its_answer_does_not_hold_up_the_fixes() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        var window = bench.Reopen(fixNoteWait: TimeSpan.FromMilliseconds(20));
        await window.RunAuditAsync();
        foreach (var change in window.Changes)
        {
            change.IsSelected = change.Change.Id == "M06.panne";
        }

        using var held = new ManualResetEventSlim();
        using var answered = new ManualResetEventSlim();
        var asked = Task.Run(() => Maus.Core.Preferences.PreferencesStoreExtensions.Update(bench.Store, p =>
        {
            held.Set();
            answered.Wait(TimeSpan.FromSeconds(20));
            return p;
        }));
        held.Wait(TimeSpan.FromSeconds(20));
        Answer(bench, id => Done(id));
        var answer = bench.Fake.Answers["ApplyAsync"];
        bool? sentMeanwhile = null;
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            sentMeanwhile = !answered.IsSet && bench.Store.Load().FixStartedAt is null;
            answered.Set();
            return answer(args);
        };

        await window.ApplyAsync();
        await asked;
        await window.FixNotes;

        Assert.True(sentMeanwhile);
        Assert.Null(bench.Store.Load().FixStartedAt);
        Assert.Null(window.JournalAlert);
        Assert.Null(bench.Reopen().SimpleHome.Notice);
    });

    /// <summary>Sans droits, le journal ne se lit pas : un test, arrêté, refusé ou fini, ne fait pas oublier l'avis de l'ouverture.</summary>
    [Theory]
    [InlineData("fini", "Audit sans droits administrateur terminé")]
    [InlineData("arrêté", "Test arrêté : rien n'a été changé.")]
    [InlineData("refusé", "refusé")]
    [InlineData("échoué", "échoué")]
    public void A_test_without_rights_does_not_hide_the_notice_of_a_cut(string end, string words) => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = false }, elevatedAudit: false);
        bench.Store.Save(bench.Store.Load() with { FixStartedAt = DateTimeOffset.Now.AddDays(-2) });
        MainViewModel? testing = null;
        if (end != "fini")
        {
            bench.Fake.Answers["RunAuditAsync"] = _ =>
            {
                // Essais lancés en administrateur, comme sur GitHub : un test ne s'arrête pas en route, il échoue.
                if (end == "arrêté" && !testing!.CanStopAudit)
                {
                    words = "L'audit a échoué";
                }

                testing!.StopAudit();
                return end switch
                {
                    "arrêté" => new OperationCanceledException(),
                    "refusé" => new Maus.Core.Engine.Broker.EngineDeclinedException("refusé"),
                    _ => new IOException("échoué"),
                };
            };
        }

        var simple = testing = bench.Reopen();
        Assert.Contains(CutShort, simple.SimpleHome.Notice, StringComparison.Ordinal);
        await simple.TestAndSayFailureAsync();
        Assert.Contains(CutShort, simple.SimpleHome.Notice, StringComparison.Ordinal);
        Assert.Equal(end != "fini", simple.SimpleHome.Notice!.Contains(words, StringComparison.Ordinal));

        // La même fenêtre, passée ensuite à l'affichage complet, n'a plus que la phrase d'état : l'avis y est.
        Assert.Equal(2, simple.StatusText.Split(CutShort).Length);

        // Affichage complet, ou une autre page : la phrase d'état porte les deux, une seule fois chacune.
        var full = testing = bench.Reopen();
        full.RestoreView(bench.Store.Load());
        full.SelectedTab = MainViewModel.TabFindings;
        await full.RunAuditAsync();
        Assert.Equal(2, full.StatusText.Split(CutShort).Length);
        Assert.Contains(words, full.StatusText, StringComparison.Ordinal);
    });

    /// <summary>Un fichier des choix abîmé a son propre avis à l'ouverture : celui de la coupure s'y ajoute, dans les deux affichages.</summary>
    [Fact]
    public void The_notice_of_a_cut_and_that_of_the_choices_are_both_told() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        var store = new DamagedStore(bench.Store.Load() with { FixStartedAt = DateTimeOffset.Now.AddDays(-2) });
        EngineHost.Preferences = store;
        var next = bench.Reopen(preferences: store);
        EngineHost.Preferences = bench.Store;
        next.RestoreView(store.Load());

        foreach (var text in new[] { next.StatusText, next.SimpleHome.Notice })
        {
            Assert.Contains(CutShort, text, StringComparison.Ordinal);
            Assert.Contains(store.Notice, text, StringComparison.Ordinal);
        }

        await next.RefreshJournalAsync(withoutAsking: true);
        Assert.DoesNotContain(CutShort, next.StatusText, StringComparison.Ordinal);
        Assert.Contains(store.Notice, next.StatusText, StringComparison.Ordinal);
        Assert.Equal(store.Notice, next.SimpleHome.Notice);
    });

    private sealed class DamagedStore(Maus.Core.Preferences.UserPreferences value) : Maus.Core.Preferences.IPreferencesStore
    {
        private Maus.Core.Preferences.UserPreferences _value = value;

        public string Notice => "Fichier des choix abîmé.";

        public Maus.Core.Preferences.UserPreferences Load() => _value;

        public void Save(Maus.Core.Preferences.UserPreferences preferences) => _value = preferences;
    }

    /// <summary>Le fichier est modifiable : une date à venir ne dit rien. Et en affichage complet, l'avis est dans la phrase d'état.</summary>
    [Fact]
    public void The_note_of_a_cut_is_checked_and_also_told_without_the_simple_home() => OnSimpleHome(async () =>
    {
        await Task.CompletedTask;
        using var bench = Bench(new Rights { Open = true });
        bench.Store.Save(bench.Store.Load() with { FixStartedAt = DateTimeOffset.Now.AddYears(1) });
        Assert.Null(bench.Reopen().SimpleHome.Notice);
        Assert.False(bench.Reopen().SimpleHome.ShowLastFix);

        bench.Store.Save(bench.Store.Load() with { FixStartedAt = DateTimeOffset.Now.AddDays(-2) });
        var next = bench.Reopen();
        next.RestoreView(bench.Store.Load());
        Assert.Contains(CutShort, next.StatusText, StringComparison.Ordinal);
        Assert.Equal(next.JournalAlert, next.StatusText);
    });

    /// <summary>Corrections faites depuis l'onglet Corrections : la date est gardée aussi, ce n'est pas propre à l'accueil simple.</summary>
    [Fact]
    public void Fixes_applied_from_the_fixes_page_note_the_date_too() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        await bench.ViewModel.RunAuditAsync();
        foreach (var change in bench.ViewModel.Changes)
        {
            change.IsSelected = change.Change.Id == "M06.panne";
        }

        await bench.ViewModel.ApplyAsync();

        Assert.NotNull(bench.Store.Load().LastFixAt);
        Assert.NotNull(bench.Reopen().SimpleHome.LastFix);
    });

    [Fact]
    public void The_history_button_of_the_home_opens_the_history_page() => OnSimpleHome(() =>
    {
        using var bench = Bench(new Rights { Open = true });
        Assert.NotEqual(MainViewModel.TabHistory, bench.ViewModel.SelectedTab);

        bench.ViewModel.SimpleHome.SeeHistoryCommand.Execute(null);

        Assert.Equal(MainViewModel.TabHistory, bench.ViewModel.SelectedTab);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(ChangeEffect.Restart, "Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour que toutes les corrections prennent effet.")]
    [InlineData(ChangeEffect.SignOut, "Fermez puis rouvrez votre session pour que toutes les corrections prennent effet.")]
    public void The_end_says_what_the_fixes_still_need_and_so_do_the_results(ChangeEffect effect, string text) => OnSimpleHome(async () =>
    {
        var expected = TestBench.Shown(text);
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id, id == "M06.panne" ? effect : ChangeEffect.Immediate));

        var home = await FixAsync(bench, SimpleFamily.Repair);

        Assert.Equal(expected, home.DoneEffectText);
        Assert.False(home.ShowRestartExplorer);
        Assert.True(home.ShowConfetti);
        Assert.Empty(home.DoneDetails);

        // Une réponse passagère (rapport enregistré) ne prend pas la place de ce qu'il reste à faire.
        bench.ReportPath = Path.Combine(bench.Folder, "rapport.html");
        await home.SaveReport!();
        Assert.StartsWith("Rapport enregistré", home.Notice, StringComparison.Ordinal);

        home.SeeRemainingCommand.Execute(null);
        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.Equal(expected, home.Notice);

        // Le bandeau demande déjà ce redémarrage ; sans lui, le rappel prend la suite.
        Assert.False(home.ShowRestartNote);
        home.Notice = null;
        Assert.Equal(effect == ChangeEffect.Restart, home.ShowRestartNote);
    });

    /// <summary>« Réparer » puis « Optimiser » : la seconde séance, à effet immédiat, ne fait pas oublier ce que la première attend.</summary>
    [Theory]
    [InlineData(ChangeEffect.Restart, "Redémarrez le PC")]
    [InlineData(ChangeEffect.SignOut, "Fermez puis rouvrez votre session")]
    [InlineData(ChangeEffect.ExplorerRestart, "Certaines corrections seront visibles après redémarrage de l'Explorateur")]
    public void A_second_session_still_asks_for_what_the_first_one_needs(ChangeEffect first, string expected) => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id, id == "M06.panne" ? first : ChangeEffect.Immediate));

        await FixAsync(bench, SimpleFamily.Repair);
        var home = await FixAsync(bench, SimpleFamily.Optimize);

        Assert.Equal(1, home.DoneCount);
        Assert.Equal(first, home.DoneEffect);
        Assert.StartsWith(expected, home.DoneEffectText, StringComparison.Ordinal);
        Assert.Equal(first == ChangeEffect.ExplorerRestart, home.ShowRestartExplorer);

        home.SeeRemainingCommand.Execute(null);
        Assert.StartsWith(expected, home.Notice, StringComparison.Ordinal);
        Assert.Equal(first == ChangeEffect.ExplorerRestart, home.MustRestartExplorer);
    });

    [Fact]
    public void A_session_undone_no_longer_asks_to_sign_out() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id, id == "M06.panne" ? ChangeEffect.SignOut : ChangeEffect.Immediate));
        await FixAsync(bench, SimpleFamily.Repair);
        bench.Sessions[0].Entries.ForEach(e => e.State = EntryState.Reverted);

        var home = await FixAsync(bench, SimpleFamily.Optimize);

        Assert.Equal(ChangeEffect.Immediate, home.DoneEffect);
    });

    /// <summary>
    /// Deux points que MAUS répare et un qu'il laisse au choix : le titre avant l'autorisation, après, puis après la réparation, où « Voir ce
    /// qu'il reste » donne le même nombre que la page Constats, sans laisser croire que la réparation a échoué.
    /// </summary>
    [Fact]
    public void The_headline_follows_the_repair_from_the_estimate_to_what_is_left() => OnSimpleHome(async () =>
    {
        var rights = new Rights { Open = true };
        using var bench = Bench(rights, elevatedAudit: false);
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;
        Assert.Equal("3 points à voir, MAUS devrait pouvoir les réparer", home.Verdict);
        Assert.True(home.IsVerdictRed);

        bench.Snapshot = bench.Snapshot with { IsElevated = true };
        await bench.ViewModel.RunAuditAsync();
        Assert.Equal("3 points à voir, MAUS peut en réparer 2", home.Verdict);
        Assert.Equal("À traiter d'abord (3 points à voir, 1 à optimiser)", bench.ViewModel.PriorityTitle);

        Answer(bench, id => Done(id));
        await FixAsync(bench, SimpleFamily.Repair);
        Assert.Equal("2 réparations faites.", home.DoneText);

        home.SeeRemainingCommand.Execute(null);
        Assert.Equal("1 point à voir par vous-même", home.Verdict);
        Assert.Equal("À traiter d'abord (1 point à voir, 1 à optimiser)", bench.ViewModel.PriorityTitle);
        Assert.False(home.HasRepair);
    });

    /// <summary>L'Explorateur redémarré depuis le constat : le bandeau et le bouton ne le demandent plus.</summary>
    [Fact]
    public void Restarting_the_explorer_from_the_results_ends_the_reminder() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id, ChangeEffect.ExplorerRestart));
        var home = await FixAsync(bench, SimpleFamily.Repair);
        home.SeeRemainingCommand.Execute(null);
        Assert.True(home.MustRestartExplorer);
        var reminder = home.Notice;
        Assert.NotNull(reminder);

        await home.RestartExplorer!();

        Assert.False(home.MustRestartExplorer);
        Assert.True(home.HasNotice);
        Assert.NotEqual(reminder, home.Notice);
    });

    [Fact]
    public void What_is_left_shows_the_journal_warning_and_the_restart_together() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id, ChangeEffect.Restart));
        bench.Sessions.Add(Interrupted());

        var home = await FixAsync(bench, SimpleFamily.Repair);
        Assert.NotNull(bench.ViewModel.JournalAlert);
        Assert.Equal(bench.ViewModel.JournalAlert, home.Notice);

        home.SeeRemainingCommand.Execute(null);
        Assert.Equal(bench.ViewModel.JournalAlert + Environment.NewLine + home.DoneEffectText, home.Notice);
    });

    /// <summary>PC géré par une organisation : pourquoi rien n'est proposé, et la correction restée à moitié, les deux se lisent.</summary>
    [Fact]
    public void On_a_managed_pc_the_journal_warning_comes_with_the_reason() => OnSimpleHome(async () =>
    {
        const string reason = "Aucune correction sur ce PC.";
        using var bench = Bench(new Rights { Open = true });
        bench.Snapshot = bench.Snapshot with { Hardware = new HardwareProfile { FormFactor = FormFactor.Desktop, IsManaged = true }, BlockingReason = reason };
        bench.Sessions.Add(Interrupted());
        var home = bench.ViewModel.SimpleHome;

        await home.StartTest!();

        Assert.NotNull(bench.ViewModel.JournalAlert);
        Assert.Equal(bench.ViewModel.JournalAlert + Environment.NewLine + reason, home.Notice);

        // Réglé dans l'Historique : l'avis part, la raison reste.
        bench.Sessions[0].Entries[0].State = EntryState.Failed;
        bench.ViewModel.RefreshJournalCommand.Execute(null);
        for (var i = 0; i < 200 && bench.ViewModel.JournalAlert is not null; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(reason, home.Notice);
    });

    private static JournalSession Interrupted() => new()
    {
        Id = "coupée",
        CreatedAt = DateTimeOffset.Now.AddDays(-1),
        Entries =
        [
            new JournalEntry { ChangeId = "M06.coupee", ModuleId = "M06", ChangeTitle = "Une correction", Key = SettingKey.Registry("HKLM", @"SOFTWARE\Essai", "Valeur"), State = EntryState.Pending },
        ],
    };

    [Fact]
    public void Restarting_the_explorer_from_the_end_asks_first_answers_there_and_is_no_longer_offered() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id, ChangeEffect.ExplorerRestart));
        var home = await FixAsync(bench, SimpleFamily.Repair);
        Assert.True(home.ShowRestartExplorer);

        // Question refusée : rien ne bouge.
        bench.Answer = (_, _) => false;
        await home.RestartExplorer!();
        Assert.Equal(0, bench.Shell.Stops);
        Assert.True(home.ShowRestartExplorer);
        Assert.Null(home.Notice);

        bench.Answer = (_, _) => true;
        await home.RestartExplorer!();
        Assert.Equal(1, bench.Shell.Stops);
        Assert.True(home.HasNotice);
        Assert.False(home.ShowRestartExplorer);
        Assert.False(home.HasDoneEffect);
        Assert.Equal(SimpleStep.Done, home.Step);
    });

    [Fact]
    public void A_policy_whose_effect_cannot_be_read_on_windows_home_keeps_the_check_mark() => OnSimpleHome(async () =>
    {
        SettingWrite[] policy = [new(SettingKey.Registry("HKLM", @"SOFTWARE\Policies\Exemple", "Valeur"), SettingValue.Dword(1))];
        using var bench = Bench(new Rights { Open = true });
        bench.Snapshot = bench.Snapshot with { Windows = bench.Snapshot.Windows with { ProductName = "Windows 11 Famille", EditionId = "Core" } };
        bench.Plan.RemoveAll(c => c.Id == "M06.veille.service");
        bench.Plan[0] = TestBench.Change("M06.panne") with { Writes = policy };
        Answer(bench, id =>
        {
            // Posée sur Windows Famille, la stratégie devient une simple information.
            bench.Results[0] = bench.Results[0] with { Findings = [.. bench.Results[0].Findings.Select(f => f.Id == id ? f with { Status = FindingStatus.Info } : f)] };
            return Done(id);
        }, heal: false);

        var home = await FixAsync(bench, SimpleFamily.Repair);

        Assert.Contains("[Non vérifié]", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.True(home.ShowConfetti);
        Assert.Empty(home.DoneDetails);
    });

    [Fact]
    public void Without_a_verification_audit_the_end_says_so_and_offers_the_test_first() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        var apply = bench.Fake.Answers["ApplyAsync"];
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            bench.Fake.Answers["RunAuditAsync"] = _ => new InvalidOperationException("audit en échec");
            return apply(args);
        };

        var home = await FixAsync(bench, SimpleFamily.Repair);

        Assert.Equal(SimpleStep.Done, home.Step);
        Assert.StartsWith("L'audit de vérification a échoué", Assert.Single(home.DoneDetails), StringComparison.Ordinal);
        Assert.False(home.ShowConfetti);
        Assert.False(home.CanSeeRemaining);
        Assert.True(home.MustRetest);
    });

    [Fact]
    public void What_is_left_shows_at_once_without_another_test_and_can_still_be_undone() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        var home = await FixAsync(bench, SimpleFamily.Repair);
        var audits = Count(bench, nameof(IMausEngine.RunAuditAsync));
        Assert.True(home.CanSeeRemaining);

        home.SeeRemainingCommand.Execute(null);

        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.Empty(home.RepairLines);
        Assert.Single(home.OptimizeLines);
        Assert.Equal(audits, Count(bench, nameof(IMausEngine.RunAuditAsync)));
        Assert.True(home.CanUndo);
        Assert.Equal("Annuler les dernières réparations", home.UndoLastText);
    });

    [Fact]
    public void Refusing_to_undo_stays_on_the_end_and_accepting_goes_back_to_the_results() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        bench.Fake.Answers["RevertAsync"] = args =>
        {
            var session = bench.Sessions.Single(s => s.Id == (string)args[0]!);
            session.Entries.ForEach(e => e.State = EntryState.Reverted);
            return new RevertResult(session, [.. session.Entries.Select(e => new RevertOutcome(e.ChangeId, e.ChangeTitle, "réglage", RevertStatus.Reverted, "Valeur d'origine remise."))]);
        };
        var home = await FixAsync(bench, SimpleFamily.Repair);
        Assert.True(home.CanUndo);
        List<SimpleStep> steps = [];
        home.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(home.Step))
            {
                steps.Add(home.Step);
            }
        };

        // L'écran ne bouge pas : les confettis ne repartent pas non plus.
        bench.Answer = (_, _) => false;
        await home.Undo!();
        Assert.Equal(SimpleStep.Done, home.Step);
        Assert.Empty(steps);
        Assert.True(home.CanUndo);
        Assert.Equal(0, Count(bench, nameof(IMausEngine.RevertAsync)));

        bench.Answer = (_, _) => true;
        await home.Undo!();
        Assert.Equal(1, Count(bench, nameof(IMausEngine.RevertAsync)));
        Assert.Equal(SimpleStep.Working, steps[0]);
        Assert.Equal(SimpleStep.Results, home.Step);

        // Une phrase dans le bandeau ; une ligne par réglage dans l'Historique.
        var lines = home.Notice!.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("2 réglages remis. Le détail est dans « Plus d'outils », puis « Historique ».", lines[0]);
        Assert.StartsWith("Un redémarrage du PC", Assert.Single(lines.Skip(1)), StringComparison.Ordinal);
        Assert.Contains("Valeur d'origine remise.", bench.ViewModel.FixReport, StringComparison.Ordinal);
        Assert.False(home.CanUndo);
    });

    [Fact]
    public void The_undo_sentence_counts_each_outcome_and_keeps_what_must_still_be_known() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        bench.ViewModel.SimpleHome.MoreToolsCommand.Execute(null);
        bench.ViewModel.SelectedTab = 0;
        bench.Fake.Answers["RevertAsync"] = args =>
        {
            bench.Fake.Answers["RunAuditAsync"] = _ => new InvalidOperationException("audit en échec");
            var session = bench.Sessions.Single(s => s.Id == (string)args[0]!);
            RevertOutcome Of(string name, RevertStatus status, ChangeEffect effect = ChangeEffect.Immediate) => new(name, name, "réglage " + name, status, "message " + name, effect);
            return new RevertResult(session,
            [
                Of("a", RevertStatus.Reverted, ChangeEffect.SignOut), Of("b", RevertStatus.Reverted), Of("c", RevertStatus.ChangedSince),
                Of("d", RevertStatus.WrongAccount), Of("e", RevertStatus.Skipped), Of("f", RevertStatus.Failed),
            ], "Arrêt avant la fin.");
        };
        var home = await FixAsync(bench, SimpleFamily.Repair);

        await home.Undo!();

        var lines = home.Notice!.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("2 réglages remis, 1 réglage déjà à sa valeur d'origine, 2 réglages laissés tels quels, 1 réglage n'a pas pu être remis. Le détail est dans « Historique ».", lines[0]);
        Assert.Equal("Arrêt avant la fin.", lines[1]);
        Assert.Equal("Fermez puis rouvrez votre session pour que l'annulation prenne tout son effet.", lines[2]);
        Assert.StartsWith("L'audit de vérification a échoué", lines[3], StringComparison.Ordinal);
        Assert.Equal(4, lines.Length);
        Assert.Contains("message f", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    [Fact]
    public void An_undo_that_could_not_start_says_why() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        bench.Fake.Answers["RevertAsync"] = _ => new EngineDeclinedException("Autorisation refusée : rien n'a été annulé.");
        var home = await FixAsync(bench, SimpleFamily.Repair);

        // Deux fois de suite : la seconde réponse, identique, garde sa raison.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await home.Undo!();
            Assert.Equal("Autorisation refusée : rien n'a été annulé.", home.Notice);
        }
    });

    /// <summary>« Redémarrer le PC », refusé sur une autre page pendant la vérification : l'accueil recopie la réponse du moteur, pas ce refus passager.</summary>
    [Fact]
    public void A_restart_refused_during_the_check_does_not_stay_on_the_home() => OnSimpleHome(async () =>
    {
        const string Refused = "Attendez la fin de l'opération en cours pour redémarrer le PC.";
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        bench.Fake.Answers["RevertAsync"] = args => new RevertResult(bench.Sessions.Single(s => s.Id == (string)args[0]!), [], "Vous avez répondu Non : rien n'a été annulé.");
        var home = await FixAsync(bench, SimpleFamily.Repair);
        var audit = bench.Fake.Answers["RunAuditAsync"];
        bench.Fake.Answers["RunAuditAsync"] = args =>
        {
            // L'écran montre alors l'Historique, où le bouton est aussi.
            bench.ViewModel.SelectedTab = MainViewModel.TabHistory;
            bench.ViewModel.RestartPcCommand.Execute(null);
            Assert.StartsWith(Refused, bench.ViewModel.FixReport, StringComparison.Ordinal);
            return audit(args);
        };

        await home.Undo!();

        Assert.Equal("Vous avez répondu Non : rien n'a été annulé.", home.Notice);
        Assert.Empty(bench.PcRestarts);
        for (var i = 0; i < 300 && bench.ViewModel.FixReport.Contains(Refused, StringComparison.Ordinal); i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal("Vous avez répondu Non : rien n'a été annulé.", bench.ViewModel.FixReport);
    });

    [Fact]
    public void While_it_works_the_screen_says_each_step() => OnSimpleHome(async () =>
    {
        var rights = new Rights();
        using var bench = Bench(rights, elevatedAudit: false);
        bench.ViewModel.OpenRepairRights = () =>
        {
            rights.Open = true;
            bench.Snapshot = bench.Snapshot with { IsElevated = true };
            return Task.FromResult(true);
        };
        Answer(bench, id => Done(id));
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;
        List<string> said = [];
        home.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(home.WorkingDetail) && home.WorkingDetail is { } detail)
            {
                said.Add(detail);
            }
        };

        await FixAsync(bench, SimpleFamily.Repair);

        Assert.Equal(
        [
            "Windows demande votre autorisation…",
            "MAUS refait le test avec l'autorisation : environ une minute.",
            "Corrections en cours… (la création du point de restauration peut prendre une minute)",
            "Corrections faites. Vérification par un nouvel audit…",
        ], said);

        // Le même travail demandé depuis l'onglet Corrections n'écrit rien sur l'accueil simple.
        said.Clear();
        await bench.ViewModel.ApplyAsync();
        Assert.Empty(said);

        // Droits déjà ouverts : Windows ne demande rien, MAUS ne l'annonce pas.
        await home.Prepare!(SimpleFamily.Optimize);
        Assert.DoesNotContain("Windows demande votre autorisation…", said);
    });

    [Fact]
    public void Only_windows_update_left_is_said_during_the_test_and_during_a_repair() => OnSimpleHome(async () =>
    {
        const string Again = "MAUS refait le test avec l'autorisation : environ une minute.";
        var rights = new Rights { Open = true };
        using var bench = Bench(rights, elevatedAudit: false);
        var home = bench.ViewModel.SimpleHome;
        List<(SimpleStep Step, string? Detail, string? Waiting)> seen = [];
        var fails = false;
        async Task<AuditRun> AuditAsync(IProgress<ModuleResult> progress)
        {
            async Task ReportAsync(IEnumerable<string> ids)
            {
                foreach (var id in ids)
                {
                    progress.Report(bench.Results.Find(r => r.ModuleId == id) ?? new(id, id, [], TimeSpan.Zero));
                }

                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                seen.Add((home.Step, home.WorkingDetail, home.WaitingText));
            }

            await ReportAsync(bench.ViewModel.Modules.Select(m => m.Id).Where(id => id != "M03").ToList());
            if (fails)
            {
                throw new IOException("essai");
            }

            await ReportAsync(["M03"]);
            return new AuditRun(bench.Snapshot, [.. bench.Results]);
        }

        bench.Fake.Answers["RunAuditAsync"] = args => AuditAsync((IProgress<ModuleResult>)args[0]!);
        await home.StartTest!();
        Assert.Equal([(SimpleStep.Testing, null, SimpleHomeViewModel.WindowsUpdateWaitText), (SimpleStep.Testing, null, null)], seen);
        Assert.Null(home.WaitingText);

        // « Réparer » refait le test : ce que MAUS fait reste écrit pendant l'attente.
        seen.Clear();
        bench.Snapshot = bench.Snapshot with { IsElevated = true };
        await home.Prepare!(SimpleFamily.Repair);
        Assert.Equal([(SimpleStep.Working, Again, SimpleHomeViewModel.WindowsUpdateWaitText), (SimpleStep.Working, Again, null)], seen);
        Assert.Null(home.WaitingText);

        // Test qui échoue pendant l'attente : la phrase s'en va avec lui.
        fails = true;
        await home.StartTest!();
        Assert.Equal(SimpleHomeViewModel.WindowsUpdateWaitText, seen[^1].Waiting);
        Assert.Null(home.WaitingText);
    });

    /// <summary>PC déjà bien réglé, testé sans droits : il reste un point à lire, et rien à corriger.</summary>
    private static TestBench Unread(Rights rights, Func<TestBench, bool> open)
    {
        var bench = new TestBench();
        bench.Results.Add(new("M02", "Fichiers de Windows", [TestBench.Finding("M02.ok", FindingStatus.Ok), TestBench.Finding("M02.gris", FindingStatus.Unknown)], TimeSpan.Zero));
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        bench.ViewModel.HasRepairRights = () => rights.Open;
        bench.ViewModel.OpenRepairRights = () =>
        {
            rights.Asked++;
            rights.Open = open(bench);
            return Task.FromResult(rights.Open);
        };
        return bench;
    }

    [Fact]
    public void Checking_the_rest_opens_the_rights_tests_again_and_applies_nothing() => OnSimpleHome(async () =>
    {
        var rights = new Rights();
        using var bench = Unread(rights, b =>
        {
            b.Snapshot = b.Snapshot with { IsElevated = true };
            b.Results[0] = b.Results[0] with { Findings = [TestBench.Finding("M02.ok", FindingStatus.Ok), TestBench.Finding("M02.gris", FindingStatus.Ok)] };
            return true;
        });
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;
        Assert.True(home.ShowCheckRest);

        await home.CheckRest!();

        Assert.Equal(1, rights.Asked);
        Assert.Equal(2, Count(bench, nameof(IMausEngine.RunAuditAsync)));
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));
        Assert.Empty(bench.Questions);
        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.Equal("Votre PC va bien : rien à réparer.", home.Verdict);
        Assert.False(home.ShowCheckRest);
        Assert.Null(home.Notice);
    });

    [Fact]
    public void Refusing_to_check_the_rest_keeps_the_results_and_says_so() => OnSimpleHome(async () =>
    {
        var rights = new Rights();
        using var bench = Unread(rights, _ => false);
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;

        await home.CheckRest!();

        Assert.Equal(1, Count(bench, nameof(IMausEngine.RunAuditAsync)));
        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.Equal("Rien à réparer dans ce que MAUS a pu vérifier.", home.Verdict);
        Assert.True(home.ShowCheckRest);
        Assert.Contains("rien n'a été changé", home.Notice, StringComparison.Ordinal);
    });

    [Fact]
    public void On_a_managed_pc_checking_the_rest_is_not_offered_and_asks_no_rights() => OnSimpleHome(async () =>
    {
        var rights = new Rights();
        using var bench = Unread(rights, _ => true);
        bench.Snapshot = bench.Snapshot with { Hardware = new HardwareProfile { FormFactor = FormFactor.Desktop, IsManaged = true }, BlockingReason = "Aucune correction sur ce PC." };
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;
        Assert.False(home.ShowCheckRest);

        await home.CheckRest!();

        Assert.Equal(0, rights.Asked);
        Assert.Equal(1, Count(bench, nameof(IMausEngine.RunAuditAsync)));
        Assert.Equal("Aucune correction sur ce PC.", home.Notice);
    });

    [Fact]
    public void Rights_from_another_account_are_explained_on_the_sheet_and_when_nothing_is_left() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Snapshot = bench.Snapshot with { ElevatedAsAnotherUser = true };
        var home = bench.ViewModel.SimpleHome;

        // Dès la fin d'un test fait avec ces droits.
        await home.StartTest!();
        Assert.Contains("autre compte administrateur", home.Notice, StringComparison.Ordinal);

        await home.Prepare!(SimpleFamily.Optimize);
        Assert.Equal(SimpleStep.Confirm, home.Step);
        Assert.True(home.HasConfirmAccountNotice);
        Assert.Contains("autre compte administrateur", home.ConfirmAccountNotice, StringComparison.Ordinal);

        // Plus rien à faire : « rien à optimiser » ne vient pas sans sa raison.
        bench.Plan.RemoveAll(c => c.Id == "M06.mieux");
        await bench.ViewModel.RunAuditAsync();
        await home.Prepare!(SimpleFamily.Optimize);
        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.Equal("MAUS n'a rien à optimiser seul pour l'instant." + Environment.NewLine + bench.ViewModel.OtherAccountNotice, home.Notice);

        // Le compte habituel : aucune de ces explications.
        using var usual = Bench(new Rights { Open = true });
        await usual.ViewModel.SimpleHome.StartTest!();
        Assert.Null(usual.ViewModel.SimpleHome.Notice);
        await usual.ViewModel.SimpleHome.Prepare!(SimpleFamily.Optimize);
        Assert.False(usual.ViewModel.SimpleHome.HasConfirmAccountNotice);
    });

    [Fact]
    public void The_report_covers_every_session_from_the_audit_before_the_first_one() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        await FixAsync(bench, SimpleFamily.Repair);
        var home = await FixAsync(bench, SimpleFamily.Optimize);
        Assert.Equal(SimpleStep.Done, home.Step);

        // Rien n'est écrit sans emplacement choisi.
        await home.SaveReport!();
        Assert.Null(home.Notice);

        bench.ReportPath = Path.Combine(bench.Folder, "rapport.html");
        await home.SaveReport!();

        var html = await TestBench.ReportWordsAsync(bench.ReportPath);
        Assert.Contains("Rapport avant/après MAUS", html, StringComparison.Ordinal);
        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>Corriger M06.mieux</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>Titre de M06.panne</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>Titre de M06.mieux</td>", html, StringComparison.Ordinal);
        Assert.StartsWith("Rapport enregistré", home.Notice, StringComparison.Ordinal);
        Assert.Equal(SimpleStep.Done, home.Step);

        // Un test sans droits ne se compare pas à l'audit d'avant ; après un nouveau test complet, l'avant/après est de retour.
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        await bench.ViewModel.RunAuditAsync();
        await home.SaveReport!();
        Assert.DoesNotContain("Rapport avant/après MAUS", await TestBench.ReportWordsAsync(bench.ReportPath), StringComparison.Ordinal);
        bench.Snapshot = bench.Snapshot with { IsElevated = true };
        await bench.ViewModel.RunAuditAsync();
        await home.SaveReport!();
        Assert.Contains("<td>Corriger M06.panne</td>", await TestBench.ReportWordsAsync(bench.ReportPath), StringComparison.Ordinal);
    });

    /// <summary>Le document remis après une visite réunit les tests et les corrections ; sans audit de vérification, il ne compare rien.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_technical_check_also_tells_the_fixes_made(bool readAgain) => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        if (!readAgain)
        {
            var apply = bench.Fake.Answers["ApplyAsync"];
            bench.Fake.Answers["ApplyAsync"] = args =>
            {
                bench.Fake.Answers["RunAuditAsync"] = _ => new InvalidOperationException("audit en échec");
                return apply(args);
            };
        }

        await FixAsync(bench, SimpleFamily.Repair);
        var workshop = bench.ViewModel.Workshop;
        workshop.FullCheckLines.Add("Processeur : ligne d'essai");
        workshop.FullCheckAt = new DateTimeOffset(2026, 9, 25, 9, 30, 0, TimeSpan.Zero);
        var html = await SaveCheckAsync(bench);
        Assert.Contains("<h1>Contrôle technique du PC</h1>", html, StringComparison.Ordinal);
        Assert.Contains("ligne d&#39;essai", html, StringComparison.Ordinal);
        Assert.Contains("Tests faits le ", html, StringComparison.Ordinal);
        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
        Assert.Contains("Comment annuler", html, StringComparison.Ordinal);
        Assert.Equal(readAgain, html.Contains("Ce qui a changé", StringComparison.Ordinal));
        Assert.Equal(!readAgain, html.Contains("Le score et les constats de ce document", StringComparison.Ordinal));
    });

    /// <summary>Un audit sans droits après les corrections ne les efface pas du contrôle technique ; il ne se compare pas à l'audit d'avant.</summary>
    [Fact]
    public void The_technical_check_keeps_the_fixes_after_an_audit_without_rights() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        await FixAsync(bench, SimpleFamily.Repair);
        await FixAsync(bench, SimpleFamily.Optimize);
        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        await bench.ViewModel.RunAuditAsync();
        Assert.True(bench.ViewModel.IsLimitedAudit);
        bench.ViewModel.Workshop.FullCheckLines.Add("Processeur : ligne d'essai");

        var html = await SaveCheckAsync(bench);

        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>Corriger M06.mieux</td>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Ce qui a changé", html, StringComparison.Ordinal);
    });

    /// <summary>Changement de langue après « Tout tester » et des corrections : le contrôle technique réunit encore les deux, sans rien refaire.</summary>
    [Fact]
    public void Another_language_keeps_what_the_technical_check_brings_together() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id, ChangeEffect.SignOut));
        await FixAsync(bench, SimpleFamily.Repair);
        bench.ViewModel.Workshop.FullCheckLines.Add("Processeur : ligne d'essai");
        bench.ViewModel.Workshop.FullCheckAt = new DateTimeOffset(2026, 9, 25, 9, 30, 0, TimeSpan.Zero);

        string? path = Path.Combine(bench.Folder, "controle.html");
        var next = new MainViewModel(new AuditHistories(new(Path.Combine(bench.Folder, "h.json")), new(Path.Combine(bench.Folder, "m.json")), new(Path.Combine(bench.Folder, "s.json"))))
        {
            Engine = bench.Engine,
            PreferencesStore = bench.Store,
            Confirm = (_, _) => true,
            PickCheckReportPath = _ => path,
        };
        next.KeepMoreToolsOf(bench.ViewModel);
        Assert.Contains("gardent leur texte d'origine", next.Workshop.CheckHint, StringComparison.Ordinal);
        Assert.True(await next.RunAuditAsync(forLanguage: true));

        next.SaveCheckReportCommand.Execute(null);
        await WaitUntilAsync(() => next.Workshop.CheckHint.StartsWith("Rapport enregistré", StringComparison.Ordinal));
        var html = await File.ReadAllTextAsync(path);
        Assert.Contains("ligne d&#39;essai", html, StringComparison.Ordinal);
        Assert.Contains("Tests faits le ", html, StringComparison.Ordinal);
        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
        Assert.Contains("Ce qui a changé", html, StringComparison.Ordinal);

        // La fermeture de session que les corrections attendent n'est pas oubliée non plus.
        var pending = typeof(MainViewModel).GetMethod("PendingEffect", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Equal(ChangeEffect.SignOut, pending.Invoke(next, [ChangeEffect.Immediate]));

        // Rien à reprendre : aucune phrase en plus.
        var empty = bench.Reopen();
        empty.KeepMoreToolsOf(bench.Reopen());
        Assert.False(empty.Workshop.HasCheckHint);
        Assert.Empty(empty.Workshop.FullCheckLines);
    });

    /// <summary>
    /// Droits refermés avant le changement de langue : son audit se fait sans eux, et le rapport donne encore les corrections, sans rien
    /// comparer. Un audit sans droits demandé par la personne, lui, ne montre que lui-même.
    /// </summary>
    [Fact]
    public void Another_language_without_rights_keeps_the_fixes_in_the_report() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        await FixAsync(bench, SimpleFamily.Repair);
        bench.Snapshot = bench.Snapshot with { IsElevated = false };

        var path = string.Empty;
        MainViewModel Open() => new(new AuditHistories(new(Path.Combine(bench.Folder, "h.json")), new(Path.Combine(bench.Folder, "m.json")), new(Path.Combine(bench.Folder, "s.json"))))
        {
            Engine = bench.Engine,
            PreferencesStore = bench.Store,
            Confirm = (_, _) => true,
            PickReportPath = _ => path,
        };
        async Task<string> SaveAsync(MainViewModel model, string name)
        {
            path = Path.Combine(bench.Folder, name);
            model.SaveReportCommand.Execute(null);
            await WaitUntilAsync(() => (model.StatusText ?? string.Empty).Contains(name, StringComparison.Ordinal));
            return await File.ReadAllTextAsync(path);
        }

        var next = Open();
        next.KeepMoreToolsOf(bench.ViewModel);
        Assert.True(await next.RunAuditAsync(forLanguage: true));
        Assert.True(next.IsLimitedAudit);
        var html = await SaveAsync(next, "rapport-1.html");
        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Ce qui a changé", html, StringComparison.Ordinal);

        // Une seconde langue : toujours là.
        var last = Open();
        last.KeepMoreToolsOf(next);
        Assert.True(await last.RunAuditAsync(forLanguage: true));
        Assert.Contains("<td>Corriger M06.panne</td>", await SaveAsync(last, "rapport-2.html"), StringComparison.Ordinal);

        Assert.True(await last.RunAuditAsync());
        Assert.DoesNotContain("<td>Corriger M06.panne</td>", await SaveAsync(last, "rapport-3.html"), StringComparison.Ordinal);
    });

    private static async Task WaitUntilAsync(Func<bool> done)
    {
        for (var wait = 0; wait < 300 && !done(); wait++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    private static async Task<string> SaveCheckAsync(TestBench bench)
    {
        bench.CheckReportPath = Path.Combine(bench.Folder, "controle.html");
        bench.ViewModel.SaveCheckReportCommand.Execute(null);
        for (var wait = 0; wait < 200 && !bench.ViewModel.SaveCheckReportCommand.CanExecute(null); wait++)
        {
            await Task.Delay(10);
        }

        return await TestBench.ReportWordsAsync(bench.CheckReportPath);
    }

    /// <summary>L'audit d'après les corrections a échoué : le rapport reste possible, dit que rien n'a été relu et ne compare rien.</summary>
    [Fact]
    public void After_a_failed_verification_the_report_says_so_until_the_next_audit() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        var apply = bench.Fake.Answers["ApplyAsync"];
        var audit = bench.Fake.Answers["RunAuditAsync"];
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            bench.Fake.Answers["RunAuditAsync"] = _ => new InvalidOperationException("audit en échec");
            return apply(args);
        };
        await FixAsync(bench, SimpleFamily.Repair);
        bench.ReportPath = Path.Combine(bench.Folder, "rapport.html");

        var html = await SaveAsync(bench);

        Assert.Contains("a pas eu lieu. Le score et les constats", html, StringComparison.Ordinal);
        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
        Assert.Contains("Comment annuler", html, StringComparison.Ordinal);
        Assert.DoesNotContain("--revert", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Rapport avant/après MAUS", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Aucun verdict", html, StringComparison.Ordinal);

        // Un nouvel audit réussi : l'avant/après est de retour, sans cette phrase.
        bench.Fake.Answers["RunAuditAsync"] = audit;
        await bench.ViewModel.RunAuditAsync();
        html = await SaveAsync(bench);
        Assert.Contains("Rapport avant/après MAUS", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Le score et les constats de ce document", html, StringComparison.Ordinal);

        // Une annulation dont la vérification échoue : même phrase.
        bench.Fake.Answers["RevertAsync"] = _ => new RevertResult(null, []);
        bench.Fake.Answers["RunAuditAsync"] = _ => new InvalidOperationException("audit en échec");
        await bench.ViewModel.RevertEverythingAsync();
        html = await SaveAsync(bench);
        Assert.Contains("Le score et les constats de ce document", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Rapport avant/après MAUS", html, StringComparison.Ordinal);
    });

    /// <summary>Droits refermés pendant les corrections : la vérification sans droits voit moins de choses, elle ne se compare pas.</summary>
    [Fact]
    public void A_verification_without_rights_is_not_compared_with_the_audit_before() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        var apply = bench.Fake.Answers["ApplyAsync"];
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            bench.Snapshot = bench.Snapshot with { IsElevated = false };
            return apply(args);
        };
        await FixAsync(bench, SimpleFamily.Repair);
        bench.ReportPath = Path.Combine(bench.Folder, "rapport.html");

        var html = await SaveAsync(bench);

        Assert.Contains("<td>Corriger M06.panne</td>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Rapport avant/après MAUS", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Le score et les constats de ce document", html, StringComparison.Ordinal);
    });

    /// <summary>JSON et CSV viennent du même bouton : ils disent la même chose, et la réponse à l'écran aussi.</summary>
    [Theory]
    [InlineData("constats.json")]
    [InlineData("constats.csv")]
    public void The_saved_findings_also_say_that_nothing_was_read_again(string name) => OnSimpleHome(async () =>
    {
        const string note = "Le score et les constats de ce document";
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        await bench.ViewModel.RunAuditAsync();
        bench.ReportPath = Path.Combine(bench.Folder, name);
        Assert.DoesNotContain(note, await SaveAsync(bench), StringComparison.Ordinal);
        Assert.DoesNotContain(note, bench.ViewModel.StatusText, StringComparison.Ordinal);

        var apply = bench.Fake.Answers["ApplyAsync"];
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            bench.Fake.Answers["RunAuditAsync"] = _ => new InvalidOperationException("audit en échec");
            return apply(args);
        };
        await bench.ViewModel.ApplyAsync();

        Assert.Contains(note, await SaveAsync(bench), StringComparison.Ordinal);
        Assert.StartsWith("Constats enregistrés", bench.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains(note, bench.ViewModel.StatusText, StringComparison.Ordinal);
    });

    /// <summary>Des corrections coupées en route n'ont pas d'audit de vérification : le rapport dit que rien n'a été relu.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Fixes_cut_short_are_not_read_again(bool mayHaveWritten) => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Fake.Answers["ApplyAsync"] = _ => mayHaveWritten ? new EngineException("moteur arrêté") : new EngineDeclinedException("refusé");
        await bench.ViewModel.RunAuditAsync();
        await bench.ViewModel.ApplyAsync();
        bench.ReportPath = Path.Combine(bench.Folder, "rapport.html");

        // Le compte rendu le dit aussi, sauf après un refus immédiat : rien n'a été écrit.
        Assert.Equal(mayHaveWritten, bench.ViewModel.FixReport.Contains("Aucun nouvel audit n'a eu lieu", StringComparison.Ordinal));
        Assert.Equal(mayHaveWritten, (await SaveAsync(bench)).Contains("Le score et les constats de ce document", StringComparison.Ordinal));
        await bench.ViewModel.RunAuditAsync();
        Assert.DoesNotContain("Le score et les constats de ce document", await SaveAsync(bench), StringComparison.Ordinal);
    });

    /// <summary>« Tout annuler » arrêté après une première séance : ce qui a été remis n'a pas été relu.</summary>
    [Fact]
    public void An_undo_stopped_after_a_first_session_is_not_read_again() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        await FixAsync(bench, SimpleFamily.Repair);
        await FixAsync(bench, SimpleFamily.Optimize);
        bench.ReportPath = Path.Combine(bench.Folder, "rapport.html");
        Assert.Contains("Rapport avant/après MAUS", await SaveAsync(bench), StringComparison.Ordinal);

        var asked = 0;
        bench.Fake.Answers["RevertAsync"] = _ => ++asked == 1
            ? new RevertResult(null, [new RevertOutcome("M06.mieux", "Corriger M06.mieux", "réglage", RevertStatus.Reverted, "Valeur d'origine remise.")])
            : new EngineDeclinedException("refusé");
        await bench.ViewModel.RevertEverythingAsync();

        Assert.Equal(2, asked);
        Assert.Contains("Aucun nouvel audit n'a eu lieu : les constats affichés sont encore ceux d'avant.", TestBench.Shown(bench.ViewModel.FixReport).Replace('\u00A0', ' '), StringComparison.Ordinal);
        var html = await SaveAsync(bench);
        Assert.Contains("Le score et les constats de ce document", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Rapport avant/après MAUS", html, StringComparison.Ordinal);
    });

    private static async Task<string> SaveAsync(TestBench bench)
    {
        await bench.ViewModel.SimpleHome.SaveReport!();
        return await TestBench.ReportWordsAsync(bench.ReportPath!);
    }

    /// <summary>Une séance qui n'a rien écrit n'est pas dans le journal : le rapport dit ce qui n'a pas pu être fait, sans proposer de l'annuler.</summary>
    [Fact]
    public void The_report_names_what_could_not_be_done_and_offers_no_undo_for_it() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => id == "M06.mieux" ? Done(id) : new ChangeOutcome(id, "Corriger " + id, ChangeStatus.Skipped, "Valeur illisible.", NotAllowed: true));
        await FixAsync(bench, SimpleFamily.Repair);
        var home = await FixAsync(bench, SimpleFamily.Optimize);
        bench.ReportPath = Path.Combine(bench.Folder, "rapport.html");

        await home.SaveReport!();

        var html = await TestBench.ReportWordsAsync(bench.ReportPath);
        Assert.Contains("<td>Corriger M06.panne</td><td>Valeur illisible.</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>Corriger M06.mieux</td>", html, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "Comment annuler"));
    });

    /// <summary>Le test se fait, mais les corrections ne peuvent pas être préparées : la raison est dite, et « Réparer » refait le test.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Fixes_that_could_not_be_prepared_are_never_called_nothing_to_repair(bool byRepair) => OnSimpleHome(async () =>
    {
        var rights = new Rights();
        using var bench = Bench(rights, elevatedAudit: false);
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;
        rights.Open = true;
        bench.Snapshot = bench.Snapshot with { IsElevated = true };
        var plan = bench.Fake.Answers["PlanAsync"];
        bench.Fake.Answers["PlanAsync"] = _ => new EngineException("panne");

        await (byRepair ? home.Prepare!(SimpleFamily.Repair) : home.StartTest!());

        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.StartsWith("L'audit a échoué", home.Notice, StringComparison.Ordinal);
        Assert.DoesNotContain("rien à réparer", home.Notice, StringComparison.Ordinal);
        Assert.NotEmpty(home.RepairLines);
        Assert.True(home.IsEstimate);

        bench.Fake.Answers["PlanAsync"] = plan;
        var audits = Count(bench, nameof(IMausEngine.RunAuditAsync));
        await home.Prepare!(SimpleFamily.Repair);

        Assert.Equal(audits + 1, Count(bench, nameof(IMausEngine.RunAuditAsync)));
        Assert.Equal(SimpleStep.Confirm, home.Step);
        Assert.Equal(["M06.panne", "M06.veille.service"], Ids(bench));
        Assert.False(home.IsEstimate);
    });

    /// <summary>La même panne, accueil complet et page Corrections : rien n'y dit que tout est en ordre, et l'écran est prévenu.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fixes_that_could_not_be_prepared_are_said_on_the_full_home_and_the_fixes_page(bool afterLimitedAudit) => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true }, elevatedAudit: !afterLimitedAudit);
        if (afterLimitedAudit)
        {
            await bench.ViewModel.RunAuditAsync();
            bench.Snapshot = bench.Snapshot with { IsElevated = true };
        }

        var plan = bench.Fake.Answers["PlanAsync"];
        bench.Fake.Answers["PlanAsync"] = _ => new EngineException("panne");
        string? shown = null;
        bench.ViewModel.PropertyChanged += (_, e) => shown = e.PropertyName == nameof(MainViewModel.ChangesSummary) ? bench.ViewModel.ChangesSummary : shown;

        Assert.True(await bench.ViewModel.RunAuditAsync());
        bench.ViewModel.SelectedTab = MainViewModel.TabFindings;

        const string Missing = "MAUS n'a pas pu préparer les corrections après cet audit : relancez l'audit pour avoir leur liste à jour.";
        Assert.Equal(0, bench.ViewModel.JourneyStep);
        Assert.Equal("Les corrections n'ont pas pu être préparées", bench.ViewModel.NextStepTitle);
        Assert.Equal(Missing, bench.ViewModel.NextStepText);
        Assert.Equal(TestBench.Shown(Missing), bench.ViewModel.ChangesSummary);
        Assert.Equal(bench.ViewModel.ChangesSummary, shown);
        Assert.Equal(Tone.Grey, bench.ViewModel.NextStepTone);

        bench.Fake.Answers["PlanAsync"] = plan;
        await bench.ViewModel.RunAuditAsync();
        Assert.Contains("6 corrections proposées", bench.ViewModel.ChangesSummary, StringComparison.Ordinal);
    });

    [Fact]
    public void The_score_follows_the_new_findings_even_without_prepared_fixes() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        await bench.ViewModel.RunAuditAsync();
        var before = bench.ViewModel.Score;
        Heal(bench, ["M06.panne", "M06.veille.service"]);
        bench.Fake.Answers["PlanAsync"] = _ => new EngineException("panne");

        Assert.True(await bench.ViewModel.RunAuditAsync());

        Assert.True(bench.ViewModel.Score > before);
    });

    /// <summary>Un travail lancé d'une autre page, tenu en attente : des corrections, ou une annulation.</summary>
    private static (Task Work, Action End) BusyElsewhere(TestBench bench, bool undo)
    {
        if (undo)
        {
            var reverted = new TaskCompletionSource<RevertResult>();
            bench.Fake.Answers["RevertAsync"] = _ => reverted.Task;
            return (bench.ViewModel.RevertEverythingAsync(), () => reverted.SetResult(new RevertResult(null, [])));
        }

        var applied = new TaskCompletionSource<ApplyResult>();
        bench.Fake.Answers["ApplyAsync"] = _ => applied.Task;
        return (bench.ViewModel.ApplyAsync(), () => applied.SetResult(new ApplyResult(null, [], null)));
    }

    private const string HomeIsBusy = "Une opération est en cours : attendez sa fin.";

    /// <summary>Une feuille confirmée pendant un travail lancé d'une autre page : elle reste ouverte, et aucune séance d'avant ne passe pour la sienne.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_sheet_confirmed_during_another_work_waits_and_shows_no_older_success(bool undo) => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        await FixAsync(bench, SimpleFamily.Repair);
        var home = bench.ViewModel.SimpleHome;
        await home.Prepare!(SimpleFamily.Optimize);
        var (work, end) = BusyElsewhere(bench, undo);
        var applies = Count(bench, nameof(IMausEngine.ApplyAsync));

        await home.Apply!(SimpleFamily.Optimize, [.. home.ConfirmLines]);

        Assert.Equal(SimpleStep.Confirm, home.Step);
        Assert.Equal(HomeIsBusy, home.Notice);
        Assert.Equal(applies, Count(bench, nameof(IMausEngine.ApplyAsync)));
        Assert.True(bench.ViewModel.CanConfirmSimpleRepair);

        // La même feuille, confirmée par sa commande : la raison est dite aussi, et rien de la séance d'avant ne reste.
        await bench.ViewModel.ApplySimpleRepairAsync();
        Assert.StartsWith("Une autre opération est en cours", bench.ViewModel.SimpleRepairReport, StringComparison.Ordinal);
        Assert.Equal(0, bench.ViewModel.SimpleRepairDoneCount);
        Assert.True(bench.ViewModel.CanConfirmSimpleRepair);
        Assert.Equal(applies, Count(bench, nameof(IMausEngine.ApplyAsync)));

        end();
        await work;
        Assert.False(home.HasStepNotice);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_buttons_of_the_home_answer_during_another_work(bool undo) => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        var home = await FixAsync(bench, SimpleFamily.Repair);
        home.SeeRemainingCommand.Execute(null);
        var (work, end) = BusyElsewhere(bench, undo);
        var audits = Count(bench, nameof(IMausEngine.RunAuditAsync));

        foreach (var click in new[] { home.StartTest!, home.CheckRest!, () => home.Prepare!(SimpleFamily.Optimize) })
        {
            home.EndStepNotice();
            await click();
            Assert.Equal(HomeIsBusy, home.Notice);
            Assert.Equal(SimpleStep.Results, home.Step);
        }

        Assert.Equal(audits, Count(bench, nameof(IMausEngine.RunAuditAsync)));

        end();
        await work;
        for (var i = 0; i < 300 && home.HasStepNotice; i++)
        {
            await Task.Delay(10);
        }

        Assert.False(home.HasStepNotice);
    });

    /// <summary>Des corrections qui finissent sans audit de vérification : les autres pages ne gardent pas une phrase qui n'est plus vraie.</summary>
    [Fact]
    public void The_answer_of_a_busy_home_stays_on_the_home() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;
        var before = bench.ViewModel.StatusText;
        var applied = new TaskCompletionSource<ApplyResult>();
        bench.Fake.Answers["ApplyAsync"] = _ => applied.Task;
        var work = bench.ViewModel.ApplyAsync();

        await home.StartTest!();
        Assert.Equal(HomeIsBusy, home.Notice);

        applied.SetResult(new ApplyResult(null, [], null, "Rien n'a été appliqué."));
        await work;
        for (var i = 0; i < 300 && home.HasStepNotice; i++)
        {
            await Task.Delay(10);
        }

        Assert.False(home.HasStepNotice);
        Assert.Equal(before, bench.ViewModel.StatusText);
    });

    /// <summary>Aucune sortie sans raison : feuille fermée, ou corrections que MAUS ne propose plus.</summary>
    [Fact]
    public void A_confirmation_that_applies_nothing_says_why() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        await FixAsync(bench, SimpleFamily.Repair);
        Assert.Equal(2, bench.ViewModel.SimpleRepairDoneCount);

        await bench.ViewModel.ApplySimpleRepairAsync();
        Assert.Equal("Aucune correction n'est cochée : rien n'a été changé.", bench.ViewModel.SimpleRepairReport);
        Assert.Equal(0, bench.ViewModel.SimpleRepairDoneCount);

        var home = bench.ViewModel.SimpleHome;
        await home.Prepare!(SimpleFamily.Optimize);
        bench.ViewModel.Changes.Clear();
        await home.Apply!(SimpleFamily.Optimize, [.. home.ConfirmLines]);
        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.Equal("1 correction n'a pas été appliquée : le nouveau contrôle ne la propose plus.", home.Notice);
    });

    /// <summary>Une correction disparue de la liste entre la feuille et sa confirmation est dite à l'écran de fin, sans changer le reste du compte.</summary>
    [Fact]
    public void A_line_of_the_sheet_that_is_no_longer_offered_is_said_at_the_end() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;
        await home.Prepare!(SimpleFamily.Repair);
        Assert.Equal(2, home.ConfirmLines.Count);
        bench.ViewModel.Changes.Remove(bench.ViewModel.Changes.Single(c => c.Change.Id == "M06.veille.service"));

        await home.Apply!(SimpleFamily.Repair, [.. home.ConfirmLines]);

        const string Said = "1 correction n'a pas été appliquée : le nouveau contrôle ne la propose plus.";
        Assert.Equal(SimpleStep.Done, home.Step);
        Assert.Equal("1 réparation faite." + Environment.NewLine + Said, home.DoneText);
        Assert.Equal(home.DoneText, bench.ViewModel.SimpleRepairReport);
        Assert.Equal(0, home.FailedCount);
    });

    /// <summary>Rien de fait : la raison des corrections tentées reste dite, même quand une autre ligne de la feuille a disparu.</summary>
    [Fact]
    public void A_missing_line_never_hides_the_reason_of_another_one() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => new ChangeOutcome(id, "Corriger " + id, ChangeStatus.Skipped, "Déjà en place."), heal: false);
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;
        await home.Prepare!(SimpleFamily.Repair);
        bench.ViewModel.Changes.Remove(bench.ViewModel.Changes.Single(c => c.Change.Id == "M06.veille.service"));

        await home.Apply!(SimpleFamily.Repair, [.. home.ConfirmLines]);

        Assert.Contains("Corriger M06.panne : Déjà en place.", bench.ViewModel.SimpleRepairReport, StringComparison.Ordinal);
        Assert.Contains("1 correction n'a pas été appliquée", bench.ViewModel.SimpleRepairReport, StringComparison.Ordinal);
    });

    [Fact]
    public void The_same_refusal_twice_is_said_twice() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Fake.Answers["ApplyAsync"] = _ => new EngineDeclinedException("Autorisation refusée : rien n'a été changé ici.");

        for (var i = 0; i < 2; i++)
        {
            var home = await FixAsync(bench, SimpleFamily.Repair);
            Assert.Equal("Autorisation refusée : rien n'a été changé ici.", home.Notice);
        }
    });

    /// <summary>Changement de langue juste après : ce qui s'annule encore et ce qui attend l'Explorateur restent proposés.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Another_language_keeps_what_the_last_fixes_still_offer(bool withFixes) => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id, ChangeEffect.ExplorerRestart));
        if (withFixes)
        {
            await FixAsync(bench, SimpleFamily.Optimize);
        }

        var next = bench.Reopen();
        next.KeepMoreToolsOf(bench.ViewModel);
        await next.RunAuditAsync(forLanguage: true);

        Assert.Equal(SimpleStep.Results, next.SimpleHome.Step);
        Assert.Equal(withFixes, next.SimpleHome.CanUndo);
        Assert.Equal(withFixes, next.SimpleHome.MustRestartExplorer);
        if (withFixes)
        {
            Assert.Equal("Annuler les dernières optimisations", next.SimpleHome.UndoLastText);
        }
    });

    /// <summary>Séance annulée, puis changement de langue : l'audit relancé sans droits ne relit pas le journal, et rien n'est à annuler.</summary>
    [Fact]
    public void Another_language_does_not_offer_again_an_undo_already_made() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        Answer(bench, id => Done(id));
        var home = await FixAsync(bench, SimpleFamily.Repair);
        Assert.True(home.CanUndo);

        // Comme le vrai journal : la séance relue n'est plus le même objet que celle du compte rendu.
        bench.Fake.Answers["RevertAsync"] = _ =>
        {
            var undone = new JournalSession { Id = "s1", CreatedAt = DateTimeOffset.Now };
            undone.Entries.AddRange(bench.Sessions.Single(s => s.Id == "s1").Entries.Select(e =>
                new JournalEntry { ChangeId = e.ChangeId, ModuleId = e.ModuleId, ChangeTitle = e.ChangeTitle, Key = e.Key, State = EntryState.Reverted }));
            bench.Sessions.RemoveAll(s => s.Id == "s1");
            bench.Sessions.Add(undone);
            return new RevertResult(null, []);
        };
        await home.Undo!();
        Assert.False(home.CanUndo);

        bench.Snapshot = bench.Snapshot with { IsElevated = false };
        var next = bench.Reopen();
        next.KeepMoreToolsOf(bench.ViewModel);
        await next.RunAuditAsync(forLanguage: true);

        Assert.Empty(next.Sessions);
        Assert.False(next.SimpleHome.CanUndo);
    });

    /// <summary>« Lancer l'audit dès que les droits sont accordés » : pendant une annulation, son audit de vérification en tient lieu.</summary>
    [Fact]
    public void The_audit_of_the_new_rights_does_not_start_during_an_undo() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true }, elevatedAudit: false);
        var session = new JournalSession { Id = "s", CreatedAt = DateTimeOffset.Now };
        session.Entries.Add(new JournalEntry { ChangeId = "M06.a", ModuleId = "M06", ChangeTitle = "Corriger M06.a", Key = SettingKey.Registry("HKLM", @"Software\Essai", "a"), State = EntryState.Applied });
        bench.Sessions.Add(session);
        await bench.ViewModel.RunAuditAsync();
        await bench.ViewModel.ShowWindowsUndidAsync();
        Assert.True(bench.ViewModel.CanAuditAfterRights);
        bool? during = null;
        bench.Fake.Answers["RevertAsync"] = _ =>
        {
            during = bench.ViewModel.CanAuditAfterRights;
            return new RevertResult(null, []);
        };

        await bench.ViewModel.RevertEverythingAsync();

        Assert.False(during);
        Assert.True(bench.ViewModel.CanAuditAfterRights);
        Assert.DoesNotContain("L'audit de vérification a échoué", bench.ViewModel.FixReport, StringComparison.Ordinal);
    });

    /// <summary>Les cases remises après la réparation simple suivent le réglage : une autre correction qui a pris le même identifiant n'est pas cochée.</summary>
    [Fact]
    public void After_a_simple_repair_a_checkbox_does_not_move_to_another_setting() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        bench.Plan.RemoveAll(c => c.Id == "M06.libre");
        bench.Plan.Add(TestBench.Change("M06.libre", recommended: false));
        bench.Plan.Add(TestBench.Change("M06.autre", recommended: false));
        await bench.ViewModel.RunAuditAsync();
        foreach (var change in bench.ViewModel.Changes.Where(c => c.Change.Id is "M06.libre" or "M06.autre"))
        {
            change.IsSelected = true;
        }

        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            bench.Plan.RemoveAll(c => c.Id == "M06.libre");
            bench.Plan.Add(TestBench.Change("M06.libre", recommended: false) with { Writes = [new SettingWrite(TestBench.Key("ailleurs"), SettingValue.Dword(0))] });
            return new ApplyResult(null, [.. ((IReadOnlyList<string>)args[0]!).Select(id => new ChangeOutcome(id, id, ChangeStatus.Applied, "fait"))], null);
        };
        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));
        await bench.ViewModel.ApplySimpleRepairAsync();

        Assert.False(bench.ViewModel.Changes.Single(c => c.Change.Id == "M06.libre").IsSelected);
        Assert.True(bench.ViewModel.Changes.Single(c => c.Change.Id == "M06.autre").IsSelected);
    });

    /// <summary>L'audit lancé seul à l'ouverture des droits échoue : l'accueil simple dit pourquoi, au lieu de remontrer le constat sans un mot.</summary>
    [Fact]
    public void An_audit_started_by_the_new_rights_says_its_failure_on_the_home() => OnSimpleHome(async () =>
    {
        using var bench = Bench(new Rights { Open = true }, elevatedAudit: false);
        await bench.ViewModel.RunAuditAsync();
        var home = bench.ViewModel.SimpleHome;
        bench.Fake.Answers["RunAuditAsync"] = _ => new InvalidOperationException("essai");

        await bench.ViewModel.TestAndSayFailureAsync();

        Assert.Equal(SimpleStep.Results, home.Step);
        Assert.StartsWith("L'audit a échoué", home.Notice, StringComparison.Ordinal);
    });
}
