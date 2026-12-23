using Maus.Core.Fixes;
using Maus.Core.Follow;
using Maus.Core.Reporting;

namespace Maus.Core.Tests.Follow;

public sealed class WindowsUndidTests
{
    private static readonly DateTimeOffset Applied = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Audited = Applied.AddDays(2);

    private static JournalEntry Entry(string id, EntryState state = EntryState.Applied, string? note = null, string hive = "HKLM") => new()
    {
        ChangeId = id,
        ModuleId = "M06",
        ChangeTitle = "Corriger " + id,
        Key = SettingKey.Registry(hive, @"Software\Essai", id),
        State = state,
        EffectNote = note,
    };

    private static JournalSession Session(DateTimeOffset at, string? sid, params JournalEntry[] entries) => new()
    {
        Id = at.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        CreatedAt = at,
        UserSid = sid,
        Entries = [.. entries],
    };

    private static JournalSession Session(params JournalEntry[] entries) => Session(Applied, null, entries);

    private static AuditSnapshot Audit(params (string Id, FindingStatus Status)[] findings) =>
        new(Audited, "26200.1000", 80, [.. findings.Select(f => new SnapshotFinding(f.Id, "M06", "Titre", f.Status))]);

    private static PlannedChange Change(string id, string? finding = null, params SettingKey[] writes) => new()
    {
        Id = id,
        ModuleId = "M06",
        FindingId = finding,
        Title = "Corriger " + id,
        Description = "Essai",
        Writes = [.. writes.Select(key => new SettingWrite(key, null))],
    };

    private static IReadOnlyList<PlannedChange> Plan(params string[] ids) => [.. ids.Select(id => Change(id, null, Entry(id).Key))];

    private static FixHold One(FixHoldReport report) => Assert.Single(report.Fixes);

    [Fact]
    public void No_session_gives_an_empty_report_that_does_not_crash()
    {
        var report = WindowsUndid.Compare([], null, null, null, null);

        Assert.Empty(report.Fixes);
        Assert.Null(report.CheckedAt);
        Assert.False(report.BuildChanged);
    }

    [Fact]
    public void Only_what_is_still_applied_is_listed()
    {
        var report = WindowsUndid.Compare([Session(Entry("a"), Entry("b", EntryState.Reverted), Entry("c", EntryState.Failed), Entry("d", EntryState.RevertSkipped))], Audit(("a", FindingStatus.Ok)), null, null, null);

        Assert.Equal("a", One(report).ChangeId);
    }

    [Fact]
    public void Without_an_audit_nothing_is_called_in_place()
    {
        var fix = One(WindowsUndid.Compare([Session(Entry("a"))], null, null, null, "26200.1000"));

        Assert.Equal(FixHoldState.NotChecked, fix.State);
        Assert.Equal(NotCheckedReason.NoAudit, fix.Reason);
    }

    [Theory]
    [InlineData(FindingStatus.Ok, FixHoldState.InPlace)]
    [InlineData(FindingStatus.Info, FixHoldState.InPlace)]
    [InlineData(FindingStatus.Improvable, FixHoldState.NotInPlace)]
    [InlineData(FindingStatus.Warning, FixHoldState.NotInPlace)]
    [InlineData(FindingStatus.Problem, FixHoldState.NotInPlace)]
    [InlineData(FindingStatus.Unknown, FixHoldState.NotChecked)]
    public void The_kept_audit_answers_when_there_is_no_plan(FindingStatus status, FixHoldState expected)
    {
        var fix = One(WindowsUndid.Compare([Session(Entry("a"))], Audit(("a", status)), null, null, null));

        Assert.Equal(expected, fix.State);
    }

    /// <summary>Le mode des effets visuels n'est une simple information que si sa valeur a été remise.</summary>
    [Fact]
    public void The_visual_effects_mode_given_as_information_is_no_longer_in_place()
    {
        const string id = "M06.visualfx-mode";

        Assert.Equal(FixHoldState.NotInPlace, One(WindowsUndid.Compare([Session(Entry(id))], Audit((id, FindingStatus.Info)), null, null, null)).State);
        Assert.Equal(FixHoldState.NotInPlace, One(WindowsUndid.Compare([Session(Entry(id))], Audit((id, FindingStatus.Info)), Plan(), null, null)).State);
        Assert.Equal(FixHoldState.InPlace, One(WindowsUndid.Compare([Session(Entry(id))], Audit((id, FindingStatus.Ok)), null, null, null)).State);
    }

    /// <summary>Depuis Windows 24H2, l'audit ne juge plus ces stratégies : « en place » demanderait de les avoir jugées.</summary>
    [Theory]
    [InlineData("26200.1000", FixHoldState.NotChecked, NotCheckedReason.ValueNotRead)]
    [InlineData("26100.1", FixHoldState.NotChecked, NotCheckedReason.ValueNotRead)]
    [InlineData("22631.1", FixHoldState.InPlace, NotCheckedReason.None)]
    [InlineData("", FixHoldState.InPlace, NotCheckedReason.None)]
    public void The_activity_history_is_only_called_in_place_where_the_audit_judges_it(string build, FixHoldState state, NotCheckedReason reason)
    {
        const string id = "M04.activity-history";
        var audit = Audit((id, FindingStatus.Info)) with { Build = build };

        foreach (var plan in new[] { null, Plan() })
        {
            var fix = One(WindowsUndid.Compare([Session(Entry(id))], audit, plan, null, null));
            Assert.Equal((state, reason), (fix.State, fix.Reason));
        }
    }

    [Fact]
    public void A_fix_proposed_again_is_no_longer_in_place_even_without_its_finding()
    {
        var fix = One(WindowsUndid.Compare([Session(Entry("a"))], Audit(("autre", FindingStatus.Ok)), Plan("a"), null, null));

        Assert.Equal(FixHoldState.NotInPlace, fix.State);
    }

    /// <summary>
    /// Un constat, deux corrections : tout le PC et le profil. L'écart qui reste vient de l'autre correction ; une valeur de celle-ci à
    /// récrire, même rangée ailleurs, n'est plus en place ; et sans plan, l'écart ne dit pas laquelle est en cause.
    /// </summary>
    [Fact]
    public void A_deviation_explained_by_another_fix_of_the_same_finding_leaves_this_one_in_place()
    {
        const string id = "M01.winlogon";
        var forWholePc = Entry(id);
        var inProfile = Entry(id, hive: "HKCU");
        var audit = Audit((id, FindingStatus.Problem));
        IReadOnlyList<PlannedChange> other = [Change(id + ".profile", id, inProfile.Key)];

        Assert.Equal(FixHoldState.InPlace, One(WindowsUndid.Compare([Session(forWholePc)], audit, other, null, null)).State);
        Assert.Equal(FixHoldState.NotInPlace, One(WindowsUndid.Compare([Session(forWholePc, inProfile)], audit, other, null, null)).State);
        Assert.Equal(FixHoldState.NotInPlace, One(WindowsUndid.Compare([Session(forWholePc)], audit, Plan(id), null, null)).State);

        // Plus rien à écrire pour ce constat encore en écart : la valeur n'en est peut-être pas la raison, l'audit ne le dit pas.
        var nothingToWrite = One(WindowsUndid.Compare([Session(forWholePc)], audit, Plan(), null, null));
        Assert.Equal((FixHoldState.NotChecked, NotCheckedReason.NotSaidByAudit), (nothingToWrite.State, nothingToWrite.Reason));

        var withoutPlan = One(WindowsUndid.Compare([Session(forWholePc)], audit, null, null, null));
        Assert.Equal((FixHoldState.NotChecked, NotCheckedReason.NeedsNewAudit), (withoutPlan.State, withoutPlan.Reason));
    }

    /// <summary>
    /// Un constat encore en écart sans correction dans le plan : ni « en place », ni « n'est plus en place ». Marqué « voulu », c'est la marque
    /// qui l'explique. Sans plan, ou si une correction de ce constat est proposée, la réponse ne change pas.
    /// </summary>
    [Fact]
    public void A_deviation_the_plan_has_nothing_for_does_not_say_whether_the_fix_holds()
    {
        const string id = "M01.firewall";
        var audit = Audit((id, FindingStatus.Problem));
        (FixHoldState, NotCheckedReason) Judged(AuditSnapshot audit, IReadOnlyList<PlannedChange>? plan) =>
            One(WindowsUndid.Compare([Session(Entry(id))], audit, plan, null, null)) is var fix ? (fix.State, fix.Reason) : default;

        Assert.Equal((FixHoldState.NotChecked, NotCheckedReason.NotSaidByAudit), Judged(audit, Plan("autre")));
        Assert.Equal((FixHoldState.NotChecked, NotCheckedReason.MarkedWanted), Judged(audit with { Findings = [audit.Findings[0] with { Acknowledged = true }] }, Plan()));
        Assert.Equal((FixHoldState.NotInPlace, NotCheckedReason.None), Judged(audit, Plan(id)));
        Assert.Equal((FixHoldState.NotInPlace, NotCheckedReason.None), Judged(audit, null));

        // Réglage laissé au choix : une information seulement quand la valeur n'est plus celle de MAUS.
        var choice = Audit((id, FindingStatus.Info));
        Assert.Equal((FixHoldState.NotInPlace, NotCheckedReason.None), Judged(choice with { Findings = [choice.Findings[0] with { IsChoice = true }] }, Plan()));
    }

    /// <summary>La liste des constats partagés suit les plans des modules : aucun constat de ce genre n'y manque.</summary>
    [Fact]
    public async Task Every_finding_shared_with_a_fix_of_its_own_name_is_listed()
    {
        var shared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var scenario in Simple.FixableScenarios.All.Values)
        {
            var (module, context) = scenario();
            var plan = module.Plan(context, await module.DetectAsync(context, CancellationToken.None));
            shared.UnionWith(plan.Select(c => c.FindingId).OfType<string>().Where(id => plan.Any(c => c.Id == id)));
        }

        Assert.Equal(WindowsUndid.SharedFindings.Order(StringComparer.Ordinal), shared.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_fix_with_no_finding_of_its_name_needs_a_plan_to_be_called_in_place()
    {
        var audit = Audit(("autre", FindingStatus.Ok));
        var sessions = new[] { Session(Entry("a")) };

        var withoutPlan = One(WindowsUndid.Compare(sessions, audit, null, null, null));
        var withPlan = One(WindowsUndid.Compare(sessions, audit, Plan(), null, null));

        Assert.Equal(NotCheckedReason.NeedsNewAudit, withoutPlan.Reason);
        Assert.Equal(FixHoldState.InPlace, withPlan.State);
    }

    /// <summary>
    /// Le constat qui donne une correction se retrouve par le nom de celle-ci, dans tous les plans simulés : c'est lui qui dit si elle a été
    /// contrôlée quand elle n'a pas de constat à son nom.
    /// </summary>
    [Fact]
    public async Task The_finding_of_every_fix_is_found_from_its_name()
    {
        var checkedFixes = 0;
        foreach (var scenario in Simple.FixableScenarios.All.Values)
        {
            var (module, context) = scenario();
            var findings = await module.DetectAsync(context, CancellationToken.None);
            var kept = AuditSnapshot.From([new ModuleResult(module.Id, "m", findings, TimeSpan.Zero)], "1", Audited).Findings;
            foreach (var change in module.Plan(context, findings).Where(c => c.FindingId is not null && c.FindingId != c.Id && kept.All(f => f.Id != c.Id)))
            {
                Assert.Equal((change.Id, change.FindingId), (change.Id, WindowsUndid.ParentOf(change.Id, kept)?.Id));
                checkedFixes++;
            }
        }

        Assert.NotEqual(0, checkedFixes);
        Assert.Null(WindowsUndid.ParentOf("M01.wu-servicesX", [new SnapshotFinding("M01.wu-services", "M01", "t", FindingStatus.Ok)]));
    }

    /// <summary>Constat non lu ou marqué « voulu » : le plan ne propose rien, et ce silence ne prouve pas que la correction tient.</summary>
    [Theory]
    [InlineData("M06.groupe.un", "M06.groupe")]
    [InlineData("M12.logon-task-outil", "M12.logon-tasks")]
    public void A_fix_whose_finding_was_not_judged_is_not_called_in_place(string change, string finding)
    {
        FixHold Judged(SnapshotFinding parent) => One(WindowsUndid.Compare([Session(Entry(change))], new AuditSnapshot(Audited, "26200.1000", 80, [parent]), Plan(), null, null));
        var read = new SnapshotFinding(finding, "M06", "Titre", FindingStatus.Ok);

        Assert.Equal(FixHoldState.InPlace, Judged(read).State);
        var unread = Judged(read with { Status = FindingStatus.Unknown });
        Assert.Equal((FixHoldState.NotChecked, NotCheckedReason.ValueNotRead), (unread.State, unread.Reason));

        // Marqué « voulu » : un nouvel audit n'y changerait rien, et ce n'est pas lui qui est conseillé.
        var wanted = Judged(read with { Status = FindingStatus.Improvable, Acknowledged = true });
        Assert.Equal((FixHoldState.NotChecked, NotCheckedReason.MarkedWanted), (wanted.State, wanted.Reason));
    }

    /// <summary>Le même identifiant sur un autre réglage : c'est une autre correction, elle ne dit rien de celle-ci.</summary>
    [Fact]
    public void A_fix_of_the_same_name_that_writes_another_setting_does_not_count_against_this_one()
    {
        const string id = "M12.logon-task-outil";
        IReadOnlyList<PlannedChange> other = [Change(id, "M12.logon-tasks", SettingKey.ScheduledTask(@"\", "Outil-"))];

        Assert.Equal(FixHoldState.InPlace, One(WindowsUndid.Compare([Session(Entry(id))], Audit(("M12.logon-tasks", FindingStatus.Info)), other, null, null)).State);
    }

    /// <summary>Deux tâches au nom très proche : chacune se juge d'après elle-même, quel que soit l'identifiant que porte celle qui est revenue.</summary>
    [Fact]
    public void Two_tasks_with_nearly_the_same_name_are_judged_apart()
    {
        const string id = "M12.logon-task-outil";
        static JournalEntry Off(string change, string task) => new() { ChangeId = change, ModuleId = "M06", ChangeTitle = task, Key = SettingKey.ScheduledTask(@"\", task), After = SettingValue.Bool(false), State = EntryState.Applied };
        static IReadOnlyList<PlannedChange> Back(string task) => [Change(id, "M12.logon-tasks") with { Writes = [new SettingWrite(SettingKey.ScheduledTask(@"\", task), SettingValue.Bool(false))] }];
        var audit = Audit(("M12.logon-tasks", FindingStatus.Info));
        Dictionary<string, FixHoldState> States(IReadOnlyList<PlannedChange> plan, params JournalSession[] sessions) =>
            WindowsUndid.Compare(sessions, audit, plan, null, null).Fixes.ToDictionary(f => f.Title, f => f.State, StringComparer.Ordinal);

        // Désactivées ensemble, la seconde seule revient et prend l'identifiant de la première.
        var both = States(Back("Outil-"), Session(Off(id, "Outil"), Off(id + "-2", "Outil-")));
        Assert.Equal((FixHoldState.InPlace, FixHoldState.NotInPlace), (both["Outil"], both["Outil-"]));

        // L'une après l'autre, sous le même identifiant : la première seule revient.
        JournalSession[] apart = [Session(Applied, null, Off(id, "Outil")), Session(Applied.AddHours(1), null, Off(id, "Outil-"))];
        var first = States(Back("Outil"), apart);
        Assert.Equal((FixHoldState.NotInPlace, FixHoldState.InPlace), (first["Outil"], first["Outil-"]));

        // La même tâche désactivée deux fois, sous deux identifiants, ne compte qu'une fois.
        Assert.Single(WindowsUndid.Compare([Session(Applied, null, Off(id + "-2", "Outil-")), Session(Applied.AddHours(1), null, Off(id, "Outil-"))], audit, Back("Autre"), null, null).Fixes);
    }

    /// <summary>
    /// Le constat signale un écart, ou des tâches, et le plan n'a rien pour lui : la correction n'a peut-être pas pu être préparée. Si le plan a
    /// d'autres corrections de ce module, celui-ci a bien été préparé, et l'écart qui reste est de ceux que MAUS ne corrige pas.
    /// </summary>
    [Fact]
    public void A_fix_whose_finding_has_no_fix_in_the_plan_is_not_called_in_place()
    {
        static FixHold Judged(string change, string finding, FindingStatus status, IReadOnlyList<PlannedChange> plan) =>
            One(WindowsUndid.Compare([Session(Entry(change))], Audit((finding, status)), plan, null, null));

        foreach (var unprepared in new[]
        {
            Judged("M12.logon-task-outil", "M12.logon-tasks", FindingStatus.Info, Plan()),
            Judged("M12.logon-task-outil", "M12.logon-tasks", FindingStatus.Info, Plan("M12.autre")),
            Judged("M06.groupe.un", "M06.groupe", FindingStatus.Problem, Plan()),
        })
        {
            Assert.Equal((FixHoldState.NotChecked, NotCheckedReason.NeedsNewAudit), (unprepared.State, unprepared.Reason));
        }

        Assert.Equal(FixHoldState.InPlace, Judged("M06.groupe.un", "M06.groupe", FindingStatus.Problem, Plan("M06.autre")).State);
        Assert.Equal(FixHoldState.InPlace, Judged("M06.groupe.un", "M06.groupe", FindingStatus.Problem, [Change("M06.groupe.deux", "M06.groupe")]).State);
        Assert.Equal(FixHoldState.InPlace, Judged("M12.logon-task-outil", "M12.logon-tasks", FindingStatus.Ok, Plan()).State);
    }

    /// <summary>Dans un même plan, deux corrections d'un module n'écrivent jamais le même réglage : une valeur à récrire désigne une seule correction.</summary>
    [Fact]
    public async Task No_two_fixes_of_a_module_write_the_same_setting()
    {
        foreach (var scenario in Simple.FixableScenarios.All.Values)
        {
            var (module, context) = scenario();
            var plan = module.Plan(context, await module.DetectAsync(context, CancellationToken.None));
            var settings = plan.SelectMany(c => c.Writes.Select(w => w.Key.Identity).Distinct(StringComparer.Ordinal)).ToList();
            Assert.Equal(settings.Count, settings.Distinct(StringComparer.Ordinal).Count());
        }
    }

    /// <summary>
    /// Annulée par la personne depuis une autre séance : l'Historique ne la dit en place que si un audit fait après cette annulation le montre.
    /// </summary>
    [Fact]
    public void A_fix_undone_from_another_session_is_only_in_place_when_a_later_audit_shows_it()
    {
        static JournalEntry Write(DateTimeOffset? undoneAt = null) => new()
        {
            ChangeId = "a",
            ModuleId = "M06",
            ChangeTitle = "Corriger a",
            Key = Entry("a").Key,
            Before = SettingValue.Dword(1),
            After = SettingValue.Dword(0),
            State = undoneAt is null ? EntryState.Applied : EntryState.Reverted,
            RevertedAt = undoneAt,
        };
        var first = Session(Applied, null, Write());
        JournalSession Undone(DateTimeOffset at) => Session(Applied.AddHours(1), null, Write(at));
        FixHoldState State(AuditSnapshot? audit, DateTimeOffset undoneAt, IReadOnlyList<PlannedChange>? plan = null) =>
            WindowsUndid.BySession([first, Undone(undoneAt)], audit, plan, null)[(first.Id, "a")];
        var before = Audited.AddHours(-1);

        Assert.Equal(FixHoldState.NotInPlace, State(null, before));
        Assert.Equal(FixHoldState.NotInPlace, State(Audit(("a", FindingStatus.Ok)), Audited.AddHours(1)));
        Assert.Equal(FixHoldState.InPlace, State(Audit(("a", FindingStatus.Ok)), before, Plan()));
        Assert.Equal(FixHoldState.NotInPlace, State(Audit(("a", FindingStatus.Improvable)), before, Plan()));
        Assert.Equal(FixHoldState.NotInPlace, State(Audit(("a", FindingStatus.Improvable)), before, Plan("a")));
        Assert.Equal(FixHoldState.NotChecked, State(Audit(("a", FindingStatus.Unknown)), before, Plan()));

        // Refaite depuis : c'est la dernière qui compte.
        var again = Session(Applied.AddHours(30), null, Write());
        Assert.Equal(FixHoldState.InPlace, WindowsUndid.BySession([first, Undone(Applied.AddHours(20)), again], Audit(("a", FindingStatus.Ok)), null, null)[(first.Id, "a")]);
    }

    /// <summary>Le verrou d'enregistrement des jeux, posé un jour puis retiré par la correction inverse : l'Historique ne dit « en place » que celle qui l'est.</summary>
    [Fact]
    public void The_recording_policy_set_then_removed_is_judged_session_by_session()
    {
        const string id = "M07.gamedvr-policy";
        JournalSession Wrote(int hours, SettingValue? before, SettingValue? after) => Session(Applied.AddHours(hours), null, new JournalEntry
        {
            ChangeId = id,
            ModuleId = "M06",
            ChangeTitle = "Verrou",
            Key = Entry(id).Key,
            Before = before,
            After = after,
            State = EntryState.Applied,
        });
        var set = Wrote(0, null, SettingValue.Dword(0));
        var removed = Wrote(1, SettingValue.Dword(0), null);
        (FixHoldState Set, FixHoldState Removed) States(FindingStatus status)
        {
            var states = WindowsUndid.BySession([set, removed], Audit((id, status)), null, null);
            return (states[(set.Id, id)], states[(removed.Id, id)]);
        }

        // Conforme : le verrou n'y est plus. En écart ou simple information : il y est.
        Assert.Equal((FixHoldState.NotInPlace, FixHoldState.InPlace), States(FindingStatus.Ok));
        Assert.Equal((FixHoldState.InPlace, FixHoldState.NotInPlace), States(FindingStatus.Info));

        // Retirée après le dernier audit : il ne dit rien de l'état d'aujourd'hui, ni pour l'une ni pour l'autre.
        var late = Wrote(72, SettingValue.Dword(0), null);
        Assert.All(WindowsUndid.BySession([set, late], Audit((id, FindingStatus.Info)), null, null).Values, state => Assert.Equal(FixHoldState.NotChecked, state));

        // La page Suivi n'a qu'une ligne par correction : la dernière faite.
        Assert.Equal(FixHoldState.InPlace, One(WindowsUndid.Compare([set, removed], Audit((id, FindingStatus.Ok)), null, null, null)).State);

        // Posé de nouveau, puis annulé depuis l'Historique : le verrou n'est plus là, et la première pose non plus.
        var again = Session(Applied.AddHours(2), null, new JournalEntry
        {
            ChangeId = id,
            ModuleId = "M06",
            ChangeTitle = "Verrou",
            Key = Entry(id).Key,
            After = SettingValue.Dword(0),
            State = EntryState.Reverted,
            RevertedAt = Applied.AddHours(3),
        });
        var undone = WindowsUndid.BySession([set, removed, again], Audit((id, FindingStatus.Ok)), null, null);
        Assert.Equal((FixHoldState.NotInPlace, FixHoldState.InPlace), (undone[(set.Id, id)], undone[(removed.Id, id)]));
    }

    /// <summary>Un même réglage écrit par deux corrections, puis annulé par la personne depuis l'une des deux : ni Windows ni un programme ne l'a défait.</summary>
    [Fact]
    public void A_setting_the_person_undid_from_another_session_is_no_longer_listed()
    {
        static JournalEntry Write(string id, int before, int after, EntryState state = EntryState.Applied, string hive = "HKLM") => new()
        {
            ChangeId = id,
            ModuleId = "M06",
            ChangeTitle = "Corriger " + id,
            Key = SettingKey.Registry(hive, @"Software\Essai", "commun"),
            Before = SettingValue.Dword(before),
            After = SettingValue.Dword(after),
            State = state,
            RevertedAt = state == EntryState.Reverted ? Applied.AddDays(1) : null,
        };
        var audit = Audit(("a", FindingStatus.Problem), ("b", FindingStatus.Problem));
        IReadOnlyList<string> Listed(params JournalSession[] sessions) => [.. WindowsUndid.Compare(sessions, audit, null, "S-1-5-21-moi", null).Fixes.Select(f => f.ChangeId)];

        // L'une, puis l'autre : l'ordre des deux séances ne change rien.
        Assert.Empty(Listed(Session(Applied, null, Write("a", 1, 0)), Session(Applied.AddHours(1), null, Write("b", 1, 0, EntryState.Reverted))));
        Assert.Empty(Listed(Session(Applied, null, Write("a", 1, 0, EntryState.Reverted)), Session(Applied.AddHours(1), null, Write("b", 1, 0))));

        // Annuler la seconde a rendu ce que la première avait écrit : la première est toujours là.
        Assert.Equal(["a"], Listed(Session(Applied, null, Write("a", 1, 0)), Session(Applied.AddHours(1), null, Write("b", 0, 2, EntryState.Reverted))));

        // Écrite après l'annulation, ou annulée dans le profil d'un autre compte : rien n'a été défait ici.
        Assert.Equal(["a"], Listed(Session(Applied.AddDays(1).AddHours(1), null, Write("a", 1, 0)), Session(Applied, null, Write("b", 1, 0, EntryState.Reverted))));
        Assert.Equal(["a"], Listed(
            Session(Applied, "S-1-5-21-moi", Write("a", 1, 0, hive: "HKCU")),
            Session(Applied.AddHours(1), "S-1-5-21-autre", Write("b", 1, 0, EntryState.Reverted, "HKCU"))));
    }

    [Fact]
    public void A_module_left_out_of_the_audit_is_not_called_in_place()
    {
        var otherModule = new AuditSnapshot(Audited, "26200.1000", 80, [new SnapshotFinding("x", "M99", "Titre", FindingStatus.Ok)]);

        var fix = One(WindowsUndid.Compare([Session(Entry("a"))], otherModule, Plan(), null, null));

        Assert.Equal(NotCheckedReason.ModuleNotRead, fix.Reason);
    }

    [Fact]
    public void A_fix_written_after_the_audit_has_not_been_checked()
    {
        var late = Session(Audited.AddHours(1), null, Entry("a"));

        var fix = One(WindowsUndid.Compare([late], Audit(("a", FindingStatus.Ok)), Plan("a"), null, null));

        Assert.Equal(NotCheckedReason.AppliedSinceAudit, fix.Reason);
    }

    [Fact]
    public void A_setting_in_another_profile_is_not_judged_from_this_account()
    {
        var theirs = Session(Applied, "S-1-5-21-autre", Entry("a", hive: "HKCU"));

        var fix = One(WindowsUndid.Compare([theirs], Audit(("a", FindingStatus.Improvable)), Plan("a"), "S-1-5-21-moi", null));

        Assert.Equal(NotCheckedReason.OtherAccount, fix.Reason);
    }

    [Fact]
    public void An_audit_made_with_another_account_does_not_judge_a_setting_of_this_profile()
    {
        var mine = Session(Applied, "S-1-5-21-moi", Entry("a", hive: "HKCU"), Entry("b"));
        var audit = Audit(("a", FindingStatus.Ok), ("b", FindingStatus.Ok)) with { OtherAccount = true };

        var report = WindowsUndid.Compare([mine], audit, null, "S-1-5-21-moi", null);

        Assert.Equal(NotCheckedReason.AuditOfOtherAccount, report.Fixes.Single(f => f.ChangeId == "a").Reason);
        Assert.Equal(FixHoldState.InPlace, report.Fixes.Single(f => f.ChangeId == "b").State);
    }

    [Fact]
    public void A_setting_common_to_the_pc_is_judged_whoever_wrote_it()
    {
        var theirs = Session(Applied, "S-1-5-21-autre", Entry("a"));

        var fix = One(WindowsUndid.Compare([theirs], Audit(("a", FindingStatus.Ok)), null, "S-1-5-21-moi", null));

        Assert.Equal(FixHoldState.InPlace, fix.State);
    }

    [Fact]
    public void A_fix_written_twice_counts_once_with_its_latest_date_and_note()
    {
        var first = Session(Applied, null, Entry("a", note: "ancienne note"));
        var second = Session(Applied.AddDays(1), null, Entry("a"));

        var fix = One(WindowsUndid.Compare([first, second], Audit(("a", FindingStatus.Ok)), null, null, null));

        Assert.Equal(Applied.AddDays(1), fix.AppliedOn);
        Assert.Null(fix.EffectNote);
    }

    [Fact]
    public void What_is_no_longer_in_place_comes_first()
    {
        var report = WindowsUndid.Compare([Session(Entry("a"), Entry("b"), Entry("c"))], Audit(("a", FindingStatus.Ok), ("b", FindingStatus.Unknown), ("c", FindingStatus.Problem)), null, null, null);

        Assert.Equal(["c", "b", "a"], report.Fixes.Select(f => f.ChangeId));
        Assert.Equal(1, report.Count(FixHoldState.InPlace));
    }

    [Theory]
    [InlineData("26200.1000", "26200.1000", false, true)]
    [InlineData("26200.1000", "26200.2000", true, true)]
    [InlineData(null, "26200.2000", false, false)]
    [InlineData("", "26200.2000", false, false)]
    [InlineData("26200.1000", null, false, false)]
    public void A_build_change_is_said_only_when_both_are_known(string? audit, string? current, bool changed, bool known)
    {
        var report = new FixHoldReport([], Audited, audit, current);

        Assert.Equal(changed, report.BuildChanged);
        Assert.Equal(known, report.KnowsBothBuilds);
    }

    [Fact]
    public void The_last_audit_is_the_last_one_started_by_hand()
    {
        var byHand = new AuditSnapshot(Audited, "a", 80, []);
        var weekly = new AuditSnapshot(Audited.AddDays(1), "b", AuditSnapshot.NoScore, [], Weekly: true);

        Assert.Same(byHand, WindowsUndid.LastAudit([byHand, weekly]));
        Assert.Null(WindowsUndid.LastAudit([weekly]));
        Assert.Null(WindowsUndid.LastAudit([]));
    }

    [Fact]
    public void A_damaged_snapshot_file_reads_as_no_audit_and_never_as_healthy()
    {
        var folder = Directory.CreateTempSubdirectory("maus-undid-").FullName;
        try
        {
            var path = Path.Combine(folder, "audit-snapshots.json");
            File.WriteAllText(path, "{ pas du json");
            var kept = new AuditSnapshotStore(path, _ => { }).Load();

            var fix = One(WindowsUndid.Compare([Session(Entry("a"))], WindowsUndid.LastAudit(kept), null, null, null));

            Assert.Equal(NotCheckedReason.NoAudit, fix.Reason);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
