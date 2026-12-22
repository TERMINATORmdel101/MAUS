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
        Assert.Equal("Réparer 2 choses", bench.ViewModel.SimpleRepairTitle);
        Assert.Equal("Réparer maintenant", bench.ViewModel.SimpleRepairGoLabel);
        Assert.Equal(0, rights.Asked);
        Assert.Equal(0, Count(bench, nameof(IMausEngine.ApplyAsync)));
        Assert.Empty(bench.Questions);
    });

    [Fact]
    public void Optimize_proposes_only_the_optimizations() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        await bench.ViewModel.RunAuditAsync();

        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Optimize));

        Assert.Equal(["M06.mieux"], Ids(bench));
        Assert.Equal("Optimiser 1 chose", bench.ViewModel.SimpleRepairTitle);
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
    public void Confirming_applies_only_the_checked_fixes_through_the_usual_path_with_a_restore_point() => UiThread.Run(async () =>
    {
        using var bench = Bench(new Rights { Open = true });
        List<string>? applied = null;
        ApplyOptions? options = null;
        bench.Fake.Answers["ApplyAsync"] = args =>
        {
            applied = [.. (IReadOnlyList<string>)args[0]!];
            options = (ApplyOptions)args[1]!;
            return new ApplyResult(null, [.. applied.Select(id => new ChangeOutcome(id, id, ChangeStatus.Applied, "fait"))], null);
        };
        await bench.ViewModel.RunAuditAsync();
        bench.ViewModel.Changes.Single(c => c.Change.Id == "M06.mieux").IsSelected = true;
        bench.ViewModel.CreateRestorePoint = false;

        Assert.True(await bench.ViewModel.PrepareSimpleRepairAsync(SimpleFamily.Repair));
        bench.ViewModel.SimpleRepairChoices.Single(c => c.Change.Id == "M06.veille.service").IsSelected = false;
        Assert.Equal("Réparer 1 chose", bench.ViewModel.SimpleRepairTitle);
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
        bench.Fake.Answers["ApplyAsync"] = _ => new ApplyResult(null, [new ChangeOutcome("M06.panne", "M06.panne", ChangeStatus.Applied, "fait")], null);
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
        Assert.Equal("effet après redémarrage du PC", warned.Effect);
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
        Assert.Equal("À savoir : " + slower, line.Risk);
        Assert.Contains(slower, line.Help, StringComparison.Ordinal);

        // L'avis sur les stratégies de Windows est donné une fois, en bas de la feuille : une ligne ne garde que son risque propre.
        Assert.Equal("À savoir : L'historique disparaît.", home.ConfirmLines.Single(l => l.Title == "Corriger M06.veille.service").Risk);
        Assert.False(home.ConfirmLines.Single(l => l.Title == "Corriger M04.strategie").HasRisk);
        Assert.True(home.HasConfirmPolicyNotice);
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
}
