using Maus.Core.Fixes;
using Maus.Core.Simple;

namespace Maus.Core.Tests.Simple;

[Collection("LanguageSwitch")]
public class SimpleVerdictTests
{
    private static Finding Found(string id, FindingStatus status, Severity severity = Severity.Medium, bool fixable = false, string? explanation = null) => new()
    {
        Id = id,
        Title = "Titre " + id,
        Status = status,
        Severity = severity,
        Fixable = fixable,
        Explanation = explanation ?? "Ce réglage ralentit le PC. Détail plus long qui ne sert pas ici.",
    };

    private static PlannedChange Change(string id, string? findingId = null, bool recommended = true, bool advanced = false) => new()
    {
        Id = id,
        ModuleId = id[..3],
        FindingId = findingId,
        Title = "t",
        Description = "d",
        Recommended = recommended,
        Advanced = advanced,
        Writes = [],
    };

    private static ModuleResult Module(string id, params Finding[] findings) => new(id, id, findings, TimeSpan.Zero);

    [Fact]
    public void A_card_line_says_what_MAUS_will_do_or_else_the_state_found_and_the_state_aimed_at()
    {
        // Le titre d'un constat nomme seulement le réglage (« Identifiant de publicité ») : seul sous « À optimiser », il ne dit ni l'état constaté ni l'état visé.
        var finding = Found("M04.advertising-id", FindingStatus.Improvable, fixable: true) with { Title = "Identifiant de publicité", Current = "activé", Expected = "désactivé" };
        var cut = Change("M04.advertising-id") with { Title = "Couper l'identifiant de publicité" };

        // Avant l'autorisation, aucune correction n'est préparée : le titre du constat reste, avec l'état constaté et l'état visé.
        var before = Assert.Single(SimpleVerdict.From([Module("M04", finding)], null).Optimize);
        Assert.Equal("Identifiant de publicité", before.Heading);
        Assert.Equal("Constaté : activé\nAttendu : désactivé", before.State);

        // Avec la correction préparée : la ligne dit l'action, et l'état n'a plus à lever de doute.
        var after = Assert.Single(SimpleVerdict.From([Module("M04", finding)], [cut]).Optimize);
        Assert.Equal("Couper l'identifiant de publicité", after.Heading);
        Assert.Null(after.State);
        Assert.Equal("Identifiant de publicité", after.Title);

        // Deux corrections pour un constat : aucune ne résume la ligne, le titre du constat reste, avec l'état.
        var both = Assert.Single(SimpleVerdict.From([Module("M04", finding)], [cut, Change("M04.other", findingId: "M04.advertising-id")]).Optimize);
        Assert.Equal("Identifiant de publicité", both.Heading);
        Assert.NotNull(both.State);

        // Une règle de catalogue sans titre de correction reprend le conseil du constat : ce n'est pas une action, le titre du constat reste.
        var advised = finding with { Advice = "Couper « … » dans Paramètres > Confidentialité." };
        var asAdvice = Assert.Single(SimpleVerdict.From([Module("M04", advised)], [cut with { Title = advised.Advice! }]).Optimize);
        Assert.Equal("Identifiant de publicité", asAdvice.Heading);
        Assert.NotNull(asAdvice.State);

        // Un constat sans état constaté ni visé : pas de ligne d'état inventée.
        var bare = Assert.Single(SimpleVerdict.From([Module("M01", Found("M01.a", FindingStatus.Improvable, fixable: true))], null).Optimize);
        Assert.Equal("Titre M01.a", bare.Heading);
        Assert.Null(bare.State);
    }

    [Fact]
    public void Before_the_rights_the_refresh_rate_trial_is_not_promised_as_an_automatic_fix()
    {
        // « Corrigeable » d'un écran sous sa fréquence maximale sert à l'essai de l'Atelier : le Plan n'a aucune correction à proposer.
        var verdict = SimpleVerdict.From([Module("M14", Found("M14.refresh.display-1", FindingStatus.Improvable, fixable: true), Found("M14.other", FindingStatus.Improvable, fixable: true))], null);

        Assert.Equal(["M14.other"], verdict.Optimize.Select(l => l.FindingId));
        Assert.Equal(["M14.refresh.display-1"], verdict.DoItYourself.Select(l => l.FindingId));
    }

    [Fact]
    public void Each_finding_goes_into_one_family_by_status_and_automatic_fix()
    {
        var results = new[]
        {
            Module("M01", Found("M01.problem", FindingStatus.Problem), Found("M01.warning", FindingStatus.Warning), Found("M01.ok", FindingStatus.Ok)),
            Module("M02", Found("M02.better", FindingStatus.Improvable), Found("M02.manual", FindingStatus.Problem), Found("M02.info", FindingStatus.Info), Found("M02.unknown", FindingStatus.Unknown)),
        };
        var changes = new[] { Change("M01.problem"), Change("M01.warning"), Change("M02.better") };

        var verdict = SimpleVerdict.From(results, changes);

        Assert.Equal(["M01.problem", "M01.warning"], verdict.Repair.Select(l => l.FindingId));
        Assert.Equal(["M02.better"], verdict.Optimize.Select(l => l.FindingId));
        Assert.Equal(["M02.manual"], verdict.DoItYourself.Select(l => l.FindingId));
        Assert.Empty(verdict.DoItYourself[0].Changes);
        Assert.Equal(1, verdict.FineCount);
        Assert.Equal(1, verdict.NotCheckedCount);
        Assert.All(verdict.Repair, l => Assert.Equal(SimpleFamily.Repair, l.Family));
        Assert.Equal("M02", verdict.Optimize[0].ModuleId);
    }

    [Fact]
    public void A_change_is_linked_to_its_finding_by_finding_id_and_duplicates_are_listed_once()
    {
        var results = new[] { Module("M02", Found("M02.services", FindingStatus.Warning), Found("M02.other", FindingStatus.Problem)) };
        var changes = new[] { Change("M02.services.a", "M02.services"), Change("M02.services.b", "M02.services"), Change("M02.other") };

        var verdict = SimpleVerdict.From(results, changes);

        Assert.Equal(["M02.other", "M02.services"], verdict.Repair.Select(l => l.FindingId));
        Assert.Equal(["M02.services.a", "M02.services.b"], verdict.Repair[1].Changes.Select(c => c.Id));
        Assert.Equal(["M02.other", "M02.services.a", "M02.services.b"], verdict.RepairChanges.Select(c => c.Id));
        Assert.Empty(verdict.OptimizeChanges);
    }

    [Fact]
    public void Advanced_or_not_recommended_fixes_are_never_automatic()
    {
        var results = new[] { Module("M04", Found("M04.advanced", FindingStatus.Warning), Found("M04.optional", FindingStatus.Improvable), Found("M04.mixed", FindingStatus.Warning)) };
        var changes = new[]
        {
            Change("M04.advanced", recommended: false, advanced: true),
            Change("M04.optional", recommended: false),
            Change("M04.mixed.safe", "M04.mixed"),
            Change("M04.mixed.advanced", "M04.mixed", advanced: true),
        };

        var verdict = SimpleVerdict.From(results, changes);

        Assert.Equal(["M04.advanced", "M04.optional"], verdict.DoItYourself.Select(l => l.FindingId));
        Assert.All(verdict.DoItYourself, l => Assert.True(l.HasOtherFix));
        Assert.Equal(["M04.mixed.safe"], verdict.RepairChanges.Select(c => c.Id));
        Assert.True(verdict.Repair.Single().HasOtherFix);
        Assert.Empty(verdict.Optimize);
    }

    [Fact]
    public void Wanted_findings_and_modules_not_chosen_count_nowhere_and_a_module_error_is_not_checked()
    {
        var wanted = Found("M01.wanted", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Problem };
        var results = new[]
        {
            Module("M01", wanted, Found("M01.ok", FindingStatus.Ok)),
            new ModuleResult("M03", "M03", [Found("M03.problem", FindingStatus.Problem)], TimeSpan.Zero, "pas choisi", NotChosen: true),
            new ModuleResult("M05", "M05", [], TimeSpan.Zero, "panne"),
        };

        var verdict = SimpleVerdict.From(results, [Change("M01.wanted")]);

        Assert.Empty(verdict.Repair);
        Assert.Empty(verdict.DoItYourself);
        Assert.Equal(1, verdict.FineCount);
        Assert.Equal(1, verdict.NotCheckedCount);
        Assert.Equal(0, verdict.ToRepairCount);
    }

    [Fact]
    public void Two_findings_with_the_same_id_both_count_so_no_problem_is_hidden()
    {
        var results = new[] { Module("M08", Found("M08.disk", FindingStatus.Ok), Found("M08.disk", FindingStatus.Problem)) };

        var verdict = SimpleVerdict.From(results, []);

        Assert.Equal(1, verdict.FineCount);
        Assert.Equal(FindingStatus.Problem, verdict.DoItYourself.Single().Status);
        Assert.Equal(1, verdict.ToRepairCount);
    }

    [Fact]
    public void One_subject_seen_by_two_modules_is_one_thing_to_repair()
    {
        // Secure Boot coupé, lu par M01 et par M08 : une seule cause, une seule ligne, comme dans l'onglet Constats.
        var verdict = SimpleVerdict.From([Module("M01", Found("M01.secure-boot", FindingStatus.Warning)), Module("M08", Found("M08.secure-boot", FindingStatus.Warning))], []);
        Assert.Equal("1 point à voir par vous-même", verdict.Headline);
        Assert.Single(verdict.DoItYourself);

        // Certificats 2023, lus trois fois par M08 : la ligne la plus grave reste, à côté d'un autre problème.
        verdict = SimpleVerdict.From(
            [Module("M08", Found("M08.ca2023-status", FindingStatus.Improvable, Severity.Low), Found("M08.ca2023-error", FindingStatus.Warning), Found("M08.secure-boot-events", FindingStatus.Improvable, Severity.Low), Found("M08.dbdefault", FindingStatus.Warning))],
            []);
        Assert.Equal(["M08.ca2023-error", "M08.dbdefault"], verdict.DoItYourself.Select(l => l.FindingId));
        Assert.Equal(2, verdict.ToRepairCount);
    }

    [Fact]
    public void A_finding_with_its_own_cause_keeps_its_line_next_to_the_repair_of_the_same_subject()
    {
        // Longue pause, que MAUS lève : le Module 3 ne dit rien de plus, une seule ligne.
        var pause = Found("M01.wu-pause", FindingStatus.Problem, Severity.High, fixable: true);
        var automatic = Found("M03.automatic-updates", FindingStatus.Warning);
        var verdict = SimpleVerdict.From([Module("M01", pause), Module("M03", automatic)], [Change("M01.wu-pause")]);
        Assert.Equal(["M01.wu-pause"], verdict.Repair.Select(l => l.FindingId));
        Assert.Empty(verdict.DoItYourself);

        // Et, en plus, une stratégie que lui seul signale : lever la pause n'y change rien, la personne doit le savoir.
        ModuleResult[] both = [Module("M01", pause), Module("M03", automatic with { HasOwnCause = true })];
        foreach (var changes in new PlannedChange[]?[] { [Change("M01.wu-pause")], null })
        {
            verdict = SimpleVerdict.From(both, changes);
            Assert.Equal(["M01.wu-pause"], verdict.Repair.Select(l => l.FindingId));
            Assert.Equal(["M03.automatic-updates"], verdict.DoItYourself.Select(l => l.FindingId));
            Assert.Equal(2, verdict.ToRepairCount);
        }
    }

    [Fact]
    public void Automatic_updates_blocked_by_a_policy_are_one_line_the_one_maus_can_fix()
    {
        // La même valeur lue par le Module 1, qui la corrige, et par le Module 3 : avec ou sans corrections préparées, une seule ligne.
        var policy = Found("M01.wu-auto-update", FindingStatus.Problem, Severity.High, fixable: true);
        var automatic = Found("M03.automatic-updates", FindingStatus.Warning);
        foreach (var changes in new PlannedChange[]?[] { [Change("M01.wu-auto-update")], null })
        {
            var verdict = SimpleVerdict.From([Module("M01", policy, Found("M01.wu-pause", FindingStatus.Ok)), Module("M03", automatic)], changes);
            Assert.Equal(["M01.wu-auto-update"], verdict.Repair.Select(l => l.FindingId));
            Assert.Empty(verdict.DoItYourself);
        }

        // Avec une longue pause : deux réglages que MAUS corrige, donc deux lignes, celles du Module 1, dans un ordre ou dans l'autre.
        var pause = Found("M01.wu-pause", FindingStatus.Problem, Severity.High, fixable: true);
        PlannedChange[] both = [Change("M01.wu-pause"), Change("M01.wu-auto-update")];
        foreach (var results in new ModuleResult[][] { [Module("M01", policy, pause), Module("M03", automatic)], [Module("M03", automatic), Module("M01", pause, policy)] })
        {
            var verdict = SimpleVerdict.From(results, both);
            Assert.Equal(["M01.wu-auto-update", "M01.wu-pause"], verdict.Repair.Select(l => l.FindingId).Order(StringComparer.Ordinal));
            Assert.Empty(verdict.DoItYourself);
        }

        // Seul le constat du Module 3 (Module 1 non choisi, ou constat marqué « voulu ») : il est montré.
        var wanted = policy with { Status = FindingStatus.Info, AcknowledgedFrom = FindingStatus.Problem };
        Assert.Equal(["M03.automatic-updates"], SimpleVerdict.From([Module("M01", wanted), Module("M03", automatic)], []).DoItYourself.Select(l => l.FindingId));
    }

    /// <summary>L'accueil, la partie « À traiter » du rapport, le score et l'alerte de la semaine comptent les mêmes sujets, dans tous les états possibles.</summary>
    [Fact]
    public void Every_place_counts_the_same_subjects()
    {
        FindingStatus[] states = [FindingStatus.Problem, FindingStatus.Warning, FindingStatus.Improvable, FindingStatus.Info, FindingStatus.Unknown, FindingStatus.Ok];
        static bool Wrong(FindingStatus s) => s is FindingStatus.Problem or FindingStatus.Warning;
        foreach (var pause in states)
        {
            foreach (var policy in states)
            {
                foreach (var automatic in states)
                {
                    foreach (var ownCause in new[] { false, true })
                    {
                        Finding[] findings =
                        [
                            Found("M01.wu-pause", pause),
                            Found("M01.wu-auto-update", policy),
                            Found("M03.automatic-updates", automatic) with { HasOwnCause = ownCause },
                            Found("M11.disk", FindingStatus.Problem),
                            Found("M11.disk", FindingStatus.Problem),
                        ];
                        var state = $"{pause}, {policy}, {automatic}, {ownCause}";
                        ModuleResult[] results = [Module("M01", findings[..2]), Module("M03", findings[2]), Module("M11", findings[3..])];
                        var shown = SimpleVerdict.From(results, []).DoItYourself;
                        var report = Maus.Core.Reporting.HealthScore.OncePerSubject(findings.Where(f => Wrong(f.Status)));

                        Assert.True(shown.Count(l => Wrong(l.Status)) == report.Count, state);
                        Assert.True(shown.Count == Maus.Core.Reporting.HealthScore.OncePerSubject(findings.Where(f => Wrong(f.Status) || f.Status == FindingStatus.Improvable)).Count, state);
                        Assert.True(shown.Count(l => l.Status == FindingStatus.Problem) == Maus.Core.Engine.ScheduledAudit.WorthNotifying(results).Count, state);

                        // Les deux constats du Module 1 ne se remplacent jamais ; celui du Module 3 ne manque que si l'un d'eux est montré.
                        var ids = report.Select(f => f.Id).ToList();
                        Assert.True(!Wrong(pause) || ids.Contains("M01.wu-pause") || (!ownCause && ids.Contains("M03.automatic-updates")), state);
                        Assert.True(!Wrong(policy) || ids.Contains("M01.wu-auto-update") || (!ownCause && ids.Contains("M03.automatic-updates")), state);
                        Assert.True(!(Wrong(pause) && Wrong(policy)) || ids.Count >= 4, state);
                        Assert.True(!Wrong(automatic) || ids.Contains("M03.automatic-updates") || (!ownCause && (Wrong(pause) || Wrong(policy))), state);
                    }
                }
            }
        }
    }

    [Fact]
    public void The_line_kept_for_a_subject_is_the_one_maus_can_fix_but_never_hides_a_problem()
    {
        // Services de Windows Update : M01 sait les réparer, M03 ne fait que les signaler, même plus gravement.
        ModuleResult[] results =
        [
            Module("M01", Found("M01.wu-services", FindingStatus.Warning)),
            Module("M03", Found("M03.update-services", FindingStatus.Problem)),
        ];
        var verdict = SimpleVerdict.From(results, [Change("M01.wu-services.wuauserv", "M01.wu-services")]);
        Assert.Equal(["M01.wu-services"], verdict.Repair.Select(l => l.FindingId));
        Assert.Single(verdict.RepairChanges);
        Assert.Empty(verdict.DoItYourself);

        // Sans correction préparée : la plus grave.
        Assert.Equal(["M03.update-services"], SimpleVerdict.From(results, []).DoItYourself.Select(l => l.FindingId));

        // Une optimisation, même corrigeable, ne prend jamais la place de ce qui ne va pas.
        verdict = SimpleVerdict.From(
            [Module("M01", Found("M01.wu-services", FindingStatus.Improvable)), Module("M03", Found("M03.update-services", FindingStatus.Problem))],
            [Change("M01.wu-services.wuauserv", "M01.wu-services")]);
        Assert.Equal(1, verdict.ToRepairCount);
        Assert.Equal(["M03.update-services"], verdict.DoItYourself.Select(l => l.FindingId));

        // Un constat marqué « voulu » ne cache pas l'autre.
        var wanted = Found("M01.secure-boot", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Warning };
        Assert.Equal(1, SimpleVerdict.From([Module("M01", wanted), Module("M08", Found("M08.secure-boot", FindingStatus.Warning))], []).ToRepairCount);
    }

    [Fact]
    public void The_points_left_to_the_user_say_what_they_weigh_in_the_total()
    {
        Finding[] findings = [Found("M01.a", FindingStatus.Problem), Found("M01.b", FindingStatus.Improvable), Found("M01.c", FindingStatus.Improvable), Found("M01.d", FindingStatus.Warning)];
        var verdict = SimpleVerdict.From([Module("M01", findings)], [Change("M01.a"), Change("M01.b")]);

        // Le titre compte ce qui ne va pas, pas les optimisations : la bande les dit en plus.
        Assert.Equal("2 points à voir, MAUS peut en réparer 1", verdict.Headline);
        Assert.Equal("Déjà dans le total du haut : 1 point à voir. En plus : 1 à optimiser.", verdict.DoItYourselfShareText);
        Assert.Equal("Déjà dans le total du haut : 1 point à voir.", SimpleVerdict.From([Module("M01", findings[0], findings[3])], [Change("M01.a")]).DoItYourselfShareText);
        Assert.Equal("En plus du total du haut : 1 à optimiser.", SimpleVerdict.From([Module("M01", findings)], [Change("M01.a"), Change("M01.b"), Change("M01.d")]).DoItYourselfShareText);

        // Rien à faire soi-même, ou un titre sans nombre (« Votre PC va bien ») : rien à expliquer.
        Assert.Null(SimpleVerdict.From([Module("M01", findings[0])], [Change("M01.a")]).DoItYourselfShareText);
        Assert.Null(SimpleVerdict.From([Module("M01", findings[1])], []).DoItYourselfShareText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Where_maus_applies_no_fix_nothing_is_promised(bool withPlan)
    {
        // PC géré par une organisation : avec ou sans corrections préparées, tout ce qui ne va pas est « à faire vous-même ».
        var results = new[] { Module("M05", Found("M05.plan", FindingStatus.Improvable, fixable: true), Found("M05.disk", FindingStatus.Problem, fixable: true), Found("M05.ok", FindingStatus.Ok)) };
        IReadOnlyList<PlannedChange>? changes = withPlan ? [Change("M05.plan"), Change("M05.disk")] : null;

        var verdict = SimpleVerdict.From(results, changes, fixesBlocked: true);

        Assert.Empty(verdict.Repair);
        Assert.Empty(verdict.Optimize);
        Assert.Equal(["M05.disk", "M05.plan"], verdict.DoItYourself.Select(l => l.FindingId).Order(StringComparer.Ordinal));
        Assert.All(verdict.DoItYourself, line => Assert.Empty(line.Changes));

        // Le constat lui-même ne change pas : ce qui ne va pas reste dit.
        Assert.True(verdict.HasSomethingWrong);
        Assert.True(verdict.HasProblem);
        Assert.Equal(SimpleVerdict.From(results, changes).ToRepairCount, verdict.ToRepairCount);
        Assert.Equal("1 point à voir par vous-même", verdict.Headline);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Update_services_read_by_two_modules_are_not_both_repaired_and_left_to_the_user(bool withPlan)
    {
        var repaired = Module("M01", Found("M01.wu-services", FindingStatus.Problem, fixable: true));
        var same = Module("M03", Found("M03.update-services", FindingStatus.Problem), Found("M03.defender-signatures", FindingStatus.Warning));
        PlannedChange[]? plan = withPlan ? [Change("M01.wu-services.wuauserv", findingId: "M01.wu-services")] : null;

        foreach (var results in new[] { new[] { repaired, same }, [same, repaired] })
        {
            var verdict = SimpleVerdict.From(results, plan);

            Assert.Equal(["M01.wu-services"], verdict.Repair.Select(l => l.FindingId));
            Assert.Equal(["M03.defender-signatures"], verdict.DoItYourself.Select(l => l.FindingId));
            Assert.Equal(2, verdict.ToRepairCount);
        }

        // MAUS ne répare pas ces services (constat absent ou « voulu ») : le point reste à faire soi-même.
        var wanted = Module("M01", Found("M01.wu-services", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Problem });
        Assert.Contains(SimpleVerdict.From([same], plan).DoItYourself, l => l.FindingId == "M03.update-services");
        Assert.Contains(SimpleVerdict.From([wanted, same], plan).DoItYourself, l => l.FindingId == "M03.update-services");

        // Aucune correction permise sur ce PC : le sujet reste à faire soi-même, dit une seule fois.
        Assert.Equal(["M01.wu-services", "M03.defender-signatures"], SimpleVerdict.From([repaired, same], plan, fixesBlocked: true).DoItYourself.Select(l => l.FindingId));
    }

    [Fact]
    public void Without_prepared_fixes_the_fixable_mark_is_the_estimate()
    {
        var results = new[] { Module("M05", Found("M05.plan", FindingStatus.Improvable, fixable: true), Found("M05.disk", FindingStatus.Problem)) };

        var verdict = SimpleVerdict.From(results, null);

        Assert.Equal(["M05.plan"], verdict.Optimize.Select(l => l.FindingId));
        Assert.Empty(verdict.Optimize[0].Changes);
        Assert.Equal(["M05.disk"], verdict.DoItYourself.Select(l => l.FindingId));
    }

    [Fact]
    public void Problems_come_before_warnings_then_by_severity()
    {
        var results = new[]
        {
            Module("M01", Found("M01.low", FindingStatus.Warning, Severity.Low), Found("M01.high", FindingStatus.Warning, Severity.High), Found("M01.red", FindingStatus.Problem, Severity.Low)),
        };

        var verdict = SimpleVerdict.From(results, [Change("M01.low"), Change("M01.high"), Change("M01.red")]);

        Assert.Equal(["M01.red", "M01.high", "M01.low"], verdict.Repair.Select(l => l.FindingId));
    }

    [Fact]
    public void Texts_count_with_plural_and_never_say_all_is_well_when_something_is_wrong()
    {
        Assert.Equal("fr", Maus.Core.Localization.Texts.Language);

        var clean = SimpleVerdict.From([Module("M01", Found("M01.ok", FindingStatus.Ok))], []);
        Assert.Equal("Votre PC va bien : rien à réparer.", clean.Headline);
        Assert.Equal("1 point vérifié va bien.", clean.FineText);
        Assert.Null(clean.NotCheckedText);
        Assert.Null(clean.DoItYourselfText);

        var manualOnly = SimpleVerdict.From([Module("M08", Found("M08.disk", FindingStatus.Problem), Found("M08.unknown", FindingStatus.Unknown))], []);
        Assert.Equal("1 point à voir par vous-même", manualOnly.Headline);
        Assert.Equal("1 chose à faire vous-même", manualOnly.DoItYourselfText);
        Assert.Equal("1 point n'a pas pu être vérifié.", manualOnly.NotCheckedText);
        Assert.Null(manualOnly.FineText);

        var busy = SimpleVerdict.From(
            [Module("M01", Found("M01.a", FindingStatus.Problem), Found("M01.b", FindingStatus.Warning), Found("M01.c", FindingStatus.Improvable), Found("M01.d", FindingStatus.Ok), Found("M01.e", FindingStatus.Ok))],
            [Change("M01.a"), Change("M01.b"), Change("M01.c")]);
        Assert.Equal("2 points à voir, MAUS peut les réparer", busy.Headline);
        Assert.Equal("Le reste va bien : 2 points vérifiés.", busy.FineText);

        // Une seule ligne montrée, même une optimisation à faire soi-même : il y a bien un reste.
        var one = SimpleVerdict.From([Module("M01", Found("M01.c", FindingStatus.Improvable), Found("M01.d", FindingStatus.Ok))], []);
        Assert.Equal("Le reste va bien : 1 point vérifié.", one.FineText);
    }

    /// <summary>Le titre : combien de points à voir, et combien MAUS peut en réparer ; avant l'autorisation, la liste n'est qu'une estimation.</summary>
    [Theory]
    [InlineData(0, 0, "Votre PC va bien : rien à réparer.", "Votre PC va bien : rien à réparer.")]
    [InlineData(0, 1, "1 point à voir par vous-même", "1 point à voir par vous-même")]
    [InlineData(0, 3, "3 points à voir par vous-même", "3 points à voir par vous-même")]
    [InlineData(1, 0, "1 point à voir, MAUS devrait pouvoir le réparer", "1 point à voir, MAUS peut le réparer")]
    [InlineData(3, 0, "3 points à voir, MAUS devrait pouvoir les réparer", "3 points à voir, MAUS peut les réparer")]
    [InlineData(1, 5, "6 points à voir, MAUS devrait pouvoir en réparer 1", "6 points à voir, MAUS peut en réparer 1")]
    [InlineData(2, 1, "3 points à voir, MAUS devrait pouvoir en réparer 2", "3 points à voir, MAUS peut en réparer 2")]
    public void The_headline_says_how_many_points_to_look_at_and_how_many_maus_can_repair(int repair, int yourself, string before, string after)
    {
        // Deux optimisations, dont une que MAUS applique : elles ne changent rien au titre.
        Finding[] findings =
        [
            .. Enumerable.Range(1, repair).Select(i => Found("M01.r" + i, i % 2 == 0 ? FindingStatus.Problem : FindingStatus.Warning, fixable: true)),
            .. Enumerable.Range(1, yourself).Select(i => Found("M01.y" + i, i % 2 == 0 ? FindingStatus.Problem : FindingStatus.Warning)),
            Found("M01.better", FindingStatus.Improvable, fixable: true),
            Found("M01.other", FindingStatus.Improvable),
        ];
        ModuleResult[] results = [Module("M01", findings)];
        PlannedChange[] changes = [.. findings.Where(f => f.Fixable).Select(f => Change(f.Id))];

        var estimate = SimpleVerdict.From(results, null);
        Assert.True(estimate.IsEstimate);
        Assert.Equal(before, estimate.Headline);

        var exact = SimpleVerdict.From(results, changes);
        Assert.False(exact.IsEstimate);
        Assert.Equal(after, exact.Headline);

        // PC géré par une entreprise : le même nombre, et MAUS n'y propose aucune réparation, avec ou sans droits.
        var total = repair + yourself;
        var managed = total == 0 ? after : total == 1 ? "1 point à voir par vous-même" : total + " points à voir par vous-même";
        Assert.Equal(managed, SimpleVerdict.From(results, null, fixesBlocked: true).Headline);
        Assert.Equal(managed, SimpleVerdict.From(results, changes, fixesBlocked: true).Headline);
    }

    /// <summary>
    /// Le test sans droits annonçait des réparations et le test complet n'en laisse aucune : MAUS dit ce qu'est devenu chaque point, sinon la
    /// personne croit qu'il n'arrive pas à réparer.
    /// </summary>
    [Fact]
    public void Points_announced_before_the_rights_are_explained_when_nothing_is_left_to_do()
    {
        ModuleResult[] before =
        [
            Module("M01", Found("M01.fine", FindingStatus.Warning, fixable: true), Found("M01.gone", FindingStatus.Warning, fixable: true), Found("M01.wanted", FindingStatus.Problem, fixable: true)),
            Module("M02", Found("M02.unread", FindingStatus.Warning, fixable: true), Found("M02.yours", FindingStatus.Warning, fixable: true), Found("M02.better", FindingStatus.Warning, fixable: true)),
            Module("M03", Found("M03.skipped", FindingStatus.Warning, fixable: true)),
            Module("M04", Found("M04.broken", FindingStatus.Warning, fixable: true)),
        ];
        var announced = SimpleVerdict.From(before, null).LinesOf(SimpleFamily.Repair);
        Assert.Equal(8, announced.Count);
        ModuleResult[] after =
        [
            Module("M01", Found("M01.fine", FindingStatus.Ok), Found("M01.wanted", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Problem }),
            Module("M02", Found("M02.unread", FindingStatus.Unknown), Found("M02.yours", FindingStatus.Warning), Found("M02.better", FindingStatus.Improvable, fixable: true)),
            new ModuleResult("M03", "M03", [], TimeSpan.Zero, "Module non choisi pour cet audit.", NotChosen: true),
            new ModuleResult("M04", "M04", [], TimeSpan.Zero, "panne"),
        ];

        var verdict = SimpleVerdict.From(after, [Change("M02.better")]);
        var lines = verdict.WhyNothingIsLeft(announced, after)!.Split(Environment.NewLine);

        Assert.Equal("La première liste était une estimation. Voici ce que dit le test fait avec votre autorisation :", lines[0]);
        Assert.Equal(
            [
                "• Titre M01.fine : rien à changer.",
                "• Titre M01.gone : rien à changer.",
                "• Titre M01.wanted : marqué « voulu » par vous.",
                "• Titre M02.unread : MAUS n'a pas pu le vérifier.",
                "• Titre M02.yours : à voir par vous-même.",
                "• Titre M03.skipped : dans une partie que vous avez choisi de ne pas tester.",
                "• Titre M04.broken : MAUS n'a pas pu le vérifier.",
            ],
            lines[1..].Order(StringComparer.Ordinal));

        // « M02.better » est passé dans la carte « À optimiser », qui le montre : seul, il ne demande aucune phrase. Rien d'annoncé : rien à dire.
        Assert.Null(verdict.WhyNothingIsLeft([.. announced.Where(l => l.FindingId == "M02.better")], after));
        Assert.Null(verdict.WhyNothingIsLeft([], after));
    }

    /// <summary>Le rond de l'accueil n'est rouge que si un point est rouge, que MAUS le répare seul ou non.</summary>
    [Fact]
    public void Only_a_red_point_makes_the_verdict_a_problem()
    {
        PlannedChange[] fix = [Change("M01.a")];
        Assert.False(SimpleVerdict.From([Module("M01", Found("M01.ok", FindingStatus.Ok), Found("M01.a", FindingStatus.Improvable))], fix).HasProblem);
        var watch = SimpleVerdict.From([Module("M01", Found("M01.a", FindingStatus.Warning), Found("M01.b", FindingStatus.Warning))], fix);
        Assert.True(watch.HasSomethingWrong);
        Assert.False(watch.HasProblem);
        Assert.True(SimpleVerdict.From([Module("M01", Found("M01.a", FindingStatus.Problem), Found("M01.b", FindingStatus.Warning))], fix).HasProblem);
        Assert.True(SimpleVerdict.From([Module("M01", Found("M01.a", FindingStatus.Warning), Found("M01.b", FindingStatus.Problem))], fix).HasProblem);

        // Marqué « voulu » : il ne compte plus.
        Assert.False(SimpleVerdict.From([Module("M01", Found("M01.a", FindingStatus.Info) with { AcknowledgedFrom = FindingStatus.Problem })], fix).HasProblem);

        // Un même sujet, orange pour le Module 1 qui le répare et rouge pour le Module 3 : une seule ligne, et la carte des Constats est rouge.
        var services = SimpleVerdict.From(
            [Module("M01", Found("M01.wu-services", FindingStatus.Warning)), Module("M03", Found("M03.update-services", FindingStatus.Problem))],
            [Change("M01.wu-services")]);
        Assert.Equal("1 point à voir, MAUS peut le réparer", services.Headline);
        Assert.True(services.HasProblem);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_pc_is_fine_only_when_every_point_was_checked(bool elevated)
    {
        var unread = SimpleVerdict.From([Module("M01", Found("M01.ok", FindingStatus.Ok), Found("M01.unknown", FindingStatus.Unknown))], elevated ? [] : null);

        Assert.Equal("Rien à réparer dans ce que MAUS a pu vérifier.", unread.Headline);
        Assert.Equal("1 point vérifié va bien.", unread.FineText);
        Assert.Equal("1 point n'a pas pu être vérifié.", unread.NotCheckedText);
        Assert.False(unread.HasSomethingWrong);

        // Un module en panne n'a rien vérifié non plus ; ce qui ne va pas passe toujours avant.
        var broken = SimpleVerdict.From([Module("M01", Found("M01.a", FindingStatus.Ok), Found("M01.b", FindingStatus.Ok)), Module("M08") with { Error = "Erreur inattendue" }], elevated ? [] : null);
        Assert.Equal("Rien à réparer dans ce que MAUS a pu vérifier.", broken.Headline);
        Assert.Equal("2 points vérifiés vont bien.", broken.FineText);
    }

    /// <summary>Une partie du test non choisie n'est pas un point raté : seulement une raison de ne pas dire que tout le PC va bien.</summary>
    [Fact]
    public void A_module_not_chosen_keeps_the_verdict_to_what_was_checked()
    {
        var notChosen = new ModuleResult("M03", "M03", [], TimeSpan.Zero, "pas choisi", NotChosen: true);

        var verdict = SimpleVerdict.From([Module("M01", Found("M01.a", FindingStatus.Ok), Found("M01.b", FindingStatus.Ok)), notChosen], []);

        Assert.True(verdict.HasNotChosen);
        Assert.Equal("Rien à réparer dans ce que MAUS a vérifié.", verdict.Headline);
        Assert.Equal("2 points vérifiés vont bien.", verdict.FineText);
        Assert.Equal(0, verdict.NotCheckedCount);
        Assert.Null(verdict.NotCheckedText);
        Assert.False(verdict.HasSomethingWrong);

        // Ce qui ne va pas passe toujours avant.
        Assert.Equal("1 point à voir par vous-même", SimpleVerdict.From([Module("M01", Found("M01.c", FindingStatus.Problem)), notChosen], []).Headline);
    }

    [Fact]
    public void Why_is_the_first_sentence_of_the_explanation()
    {
        Assert.Equal("Ce réglage ralentit le PC.", SimpleVerdict.WhyOf(Found("M01.a", FindingStatus.Warning)));
        Assert.Equal("Une seule phrase sans point final", SimpleVerdict.WhyOf(Found("M01.b", FindingStatus.Warning, explanation: "Une seule phrase sans point final")));
        Assert.Equal("Version 2.0 du pilote.", SimpleVerdict.WhyOf(Found("M01.c", FindingStatus.Warning, explanation: "Version 2.0 du pilote. Suite. Encore.")));
        var longWhy = SimpleVerdict.WhyOf(Found("M01.d", FindingStatus.Warning, explanation: new string('a', 400)));
        Assert.Equal(240, longWhy.Length);
        Assert.EndsWith("…", longWhy, StringComparison.Ordinal);
    }

    /// <summary>Une phrase trop longue s'arrête après un mot entier, sans ponctuation ni parenthèse ouverte juste avant « … ».</summary>
    [Theory]
    [InlineData(" protection")]
    [InlineData(", protection")]
    [InlineData(" (protection")]
    [InlineData(" : (protection")]
    [InlineData(" — protection")]
    [InlineData(" «\u00A0protection")]
    public void A_sentence_too_long_stops_after_a_whole_word(string next)
    {
        // La borne de 240 signes tombe dans le mot « protection ».
        var start = new string('a', 110) + " " + new string('b', 112);
        var cut = SimpleVerdict.FirstSentence(start + next + new string('n', 20) + " fin.");

        Assert.Equal(start + "…", cut);
    }

    [Fact]
    public void A_word_that_just_fits_before_the_limit_is_kept()
    {
        var fits = new string('a', 100) + " " + new string('b', 138);

        Assert.Equal(fits + "…", SimpleVerdict.FirstSentence(fits + " suite de la phrase."));
        Assert.Equal(new string('a', 100) + "…", SimpleVerdict.FirstSentence(fits + "b suite de la phrase."));
    }

    /// <summary>Une espace insécable après un point ne finit pas une phrase : l'allemand écrit ainsi ses dates et ses rangs.</summary>
    [Fact]
    public void A_date_written_in_german_does_not_end_the_sentence()
    {
        Assert.Equal("Sie laufen am 19.\u00A0Oktober 2026 ab.", SimpleVerdict.FirstSentence("Sie laufen am 19.\u00A0Oktober 2026 ab. Danach folgt mehr."));

        var german = Maus.Core.Localization.Texts.Load("de");
        string[] starts = ["Les certificats Microsoft de 2011 ", "Les Core i7, i9 et i5 en K ou KF de bureau de 13e et 14e génération peuvent se dégrader "];
        Assert.All(starts, start =>
        {
            var text = german.Single(t => t.Key.StartsWith(start, StringComparison.Ordinal)).Value;
            Assert.DoesNotMatch(@"\d\.$", SimpleVerdict.FirstSentence(text));
        });
    }

    [Fact]
    public void The_first_sentences_stay_whole_and_stop_at_the_limit()
    {
        var filler = new string('a', 209) + ".";
        Assert.Equal("Retirer ce réglage. MAUS peut le faire.", SimpleVerdict.FirstSentences(" Retirer ce réglage. MAUS peut le faire. "));
        Assert.Equal("Retirer ce réglage. " + filler, SimpleVerdict.FirstSentences("Retirer ce réglage. " + filler + " Une phrase de plus."));
        Assert.Equal("Retirer ce réglage.", SimpleVerdict.FirstSentences("Retirer ce réglage. " + filler + filler));
        Assert.Equal(SimpleVerdict.FirstSentence(new string('a', 400)), SimpleVerdict.FirstSentences(new string('a', 400)));
        Assert.Empty(SimpleVerdict.FirstSentences(" "));
    }
}
