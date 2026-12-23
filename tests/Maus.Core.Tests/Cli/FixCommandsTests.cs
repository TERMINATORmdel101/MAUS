using Maus.Cli;
using Maus.Core.Engine;
using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Modules.M06Visual;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using Microsoft.Win32;

namespace Maus.Core.Tests.Cli;

/// <summary>Les tests qui remplacent l'entrée de la console ne tournent jamais en même temps : elle est commune à tout le processus.</summary>
[CollectionDefinition(nameof(ConsoleInput), DisableParallelization = true)]
public sealed class ConsoleInput;

/// <summary>
/// La ligne de commande applique et annule de vraies corrections : ses codes de sortie sont son interface pour un script, et
/// sa confirmation est la seule protection de celui qui la lance.
/// </summary>
[Collection(nameof(ConsoleInput))]
public sealed class FixCommandsTests
{
    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string ValueName = "ShowTaskViewButton";

    /// <summary>Filtre qui ne connaît ni compte ni PC : seules les règles générales s'appliquent.</summary>
    private static readonly PrivacyFilter NoNames = new(null, null, null);

    private static PlannedChange Change() => new()
    {
        Id = "M06.taskview",
        ModuleId = "M06",
        Title = "Masquer la vue des tâches",
        Description = "Explication",
        Writes = [new SettingWrite(SettingKey.Registry("HKCU", Advanced, ValueName), SettingValue.Dword(0))],
    };

    private static (FixContext Context, FakeRegistry Registry, FakeSystemRestore Restore) Setup(bool elevated = true, bool managed = false)
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Advanced, ValueName, 1);
        var audit = TestContext.Create(registry, elevated: elevated, hardware: new HardwareProfile { FormFactor = FormFactor.Desktop, IsManaged = managed });
        var restore = new FakeSystemRestore();
        return (TestFixContext.Create(audit, registry, restore: restore), registry, restore);
    }

    /// <summary>Répond à la question posée sur la console, le temps de l'appel.</summary>
    private static T WithAnswer<T>(string? answer, Func<T> run)
    {
        var input = Console.In;
        Console.SetIn(new StringReader(answer is null ? string.Empty : answer + Environment.NewLine));
        try
        {
            return run();
        }
        finally
        {
            Console.SetIn(input);
        }
    }

    /// <summary>Console ouverte avec un autre compte : comme dans la fenêtre, le profil lu n'est ni jugé ni corrigé ; ce qui vaut pour tout le PC reste.</summary>
    [Fact]
    public async Task Under_another_account_the_command_line_sets_its_profile_aside_too()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Advanced, ValueName, 1);
        var context = TestContext.Create(registry, packages: new FakePackages().Add("MicrosoftWindows.Client.WebExperience"));
        var engine = new AuditEngine([new VisualEffectsModule()]);
        var results = await engine.RunAsync(context);
        Assert.Contains(FixCommands.Plan(engine, results, context, anotherAccount: false), c => c.Id == "M06.taskview");

        var shown = FixCommands.SetAside(engine, results, context);
        var plan = FixCommands.Plan(engine, shown, context, anotherAccount: true);

        var taskView = shown.Single().Findings.Single(f => f.Id == "M06.taskview");
        Assert.Equal((FindingStatus.Unknown, (string?)null), (taskView.Status, taskView.Current));
        Assert.Equal(["M06.widgets"], plan.Select(c => c.Id));

        // Une correction de profil demandée par son nom : mise de côté, pas « déjà conforme ».
        var output = new StringWriter();
        FixCommands.PrintNotProposed(["m06.taskview", "M06.widgets", "M12.hkcu-run-exemple"], plan, shown, anotherAccount: true, output);
        Assert.Equal(
            ["Réglages de votre profil mis de côté : Windows a donné les droits administrateur à MAUS sous un autre compte que le vôtre.",
             "Mis de côté : m06.taskview (réglage du profil).",
             "Non proposé : M12.hkcu-run-exemple. Si c'est un réglage de votre profil, MAUS ne peut pas le voir depuis un autre compte administrateur."],
            output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));

        // Rien à mettre de côté dans ce qui a été lu : le profil de la personne n'a pas été vu pour autant.
        var nothingRead = new StringWriter();
        FixCommands.PrintNotProposed([], [], [], anotherAccount: true, nothingRead);
        Assert.StartsWith("Réglages de votre profil mis de côté", nothingRead.ToString(), StringComparison.Ordinal);

        // Sans autre compte, rien n'est dit du profil.
        var usual = new StringWriter();
        FixCommands.PrintNotProposed(["M99.autre"], FixCommands.Plan(engine, results, context, anotherAccount: false), results, anotherAccount: false, usual);
        Assert.Equal("Ignoré : M99.autre (déjà conforme, ou identifiant inconnu)." + Environment.NewLine, usual.ToString());
    }

    [Fact]
    public void A_change_already_in_place_is_not_an_error_for_a_script()
    {
        var (context, registry, _) = Setup();
        registry.Set(RegistryHive.CurrentUser, Advanced, ValueName, 0);

        var (code, result) = FixCommands.Apply(context, [Change()], new ApplyOptions { CreateRestorePoint = false }, assumeYes: true, new StringWriter());

        Assert.Equal(ChangeStatus.Skipped, result!.Changes.Single().Status);
        Assert.False(result.Changes.Single().NotAllowed);
        Assert.Equal(0, code);
    }

    [Fact]
    public void A_refused_change_gives_the_error_code()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Advanced, ValueName, 1);
        var audit = TestContext.Create(registry, elevated: true, hardware: new HardwareProfile { FormFactor = FormFactor.Desktop });
        var refused = TestFixContext.Create(audit, registry, elevatedAsAnotherUser: true);

        var (code, result) = FixCommands.Apply(refused, [Change()], new ApplyOptions { CreateRestorePoint = false }, assumeYes: true, new StringWriter());

        Assert.Equal(ChangeStatus.Skipped, result!.Changes.Single().Status);
        Assert.True(result.Changes.Single().NotAllowed);
        Assert.Equal(2, code);
    }

    [Fact]
    public void Undoing_without_rights_is_refused_before_the_question()
    {
        var (context, _, _) = Setup(elevated: false);
        var output = new StringWriter();

        // Aucune réponse prévue : la question ne doit pas être posée.
        Assert.Equal(3, WithAnswer(null, () => FixCommands.Revert(context, "seance", null, force: false, assumeYes: false, output)));
        Assert.Contains("droits administrateur", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Annulé", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_shows_each_change_with_its_warning_its_risk_and_what_it_writes()
    {
        var output = new StringWriter();

        FixCommands.PrintPlan([Change() with { Recommended = true, Warning = "Lisez ceci", Risk = "Risque connu", Effect = ChangeEffect.Restart }], output, NoNames);

        var text = output.ToString();
        Assert.Contains("M06.taskview", text, StringComparison.Ordinal);
        Assert.Contains("[recommandé]", text, StringComparison.Ordinal);
        Assert.Contains("ATTENTION : Lisez ceci", text, StringComparison.Ordinal);
        Assert.Contains("Risque : Risque connu", text, StringComparison.Ordinal);
        Assert.Contains(ValueName, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_aligns_a_description_of_several_lines()
    {
        var output = new StringWriter();

        FixCommands.PrintPlan([Change() with { Description = "Première ligne" + Environment.NewLine + "Seconde ligne" }], output, NoNames);

        Assert.Contains($"      Première ligne{Environment.NewLine}      Seconde ligne{Environment.NewLine}", output.ToString(), StringComparison.Ordinal);
    }

    /// <summary>L'aperçu montre la même mise en garde que <c>--apply</c>, masquée comme le reste de l'aperçu.</summary>
    [Fact]
    public void Plan_shows_the_question_of_the_engine()
    {
        var output = new StringWriter();

        FixCommands.PrintPlan([Change() with { EngineQuestion = "Logiciel de sécurité d'Alex : lisez ceci." }], output, new PrivacyFilter("Alex", null, null));

        Assert.Contains("ATTENTION : Logiciel de sécurité d'[utilisateur] : lisez ceci.", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_masks_the_profile_and_the_sid_but_never_the_identifier_that_apply_expects()
    {
        const string Sid = "S-1-5-21-111111111-222222222-333333333-1001";
        const string Id = "M12.task-s-1-5-21-111111111";
        var output = new StringWriter();
        var change = Change() with
        {
            Id = Id,
            Title = $"Désactiver la tâche : Mise à jour {Sid}",
            Description = @"Lance C:\Users\Alex\AppData\outil.exe",
            Writes = [new SettingWrite(SettingKey.ScheduledTask(@"\", $"Mise à jour {Sid}"), null)],
        };

        FixCommands.PrintPlan([change], output, new PrivacyFilter("Alex", "PC-1", @"C:\Users\Alex"));

        var text = output.ToString();
        Assert.Contains(Id, text, StringComparison.Ordinal);
        Assert.DoesNotContain(Sid, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Alex", text, StringComparison.Ordinal);
        Assert.Contains(@"%USERPROFILE%\AppData\outil.exe", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_tells_apart_two_changes_with_the_same_title()
    {
        const string Path = @"Software\Microsoft\Windows\CurrentVersion\Run";
        var output = new StringWriter();

        FixCommands.PrintPlan(
            [
                Change() with { Id = "M12.discord", Title = "Discord", Writes = [new SettingWrite(SettingKey.Registry("HKCU", Path, "Discord"), null)] },
                Change() with { Id = "M12.canary", Title = "Discord", Writes = [new SettingWrite(SettingKey.Registry("HKCU", Path, "DiscordCanary"), null)] },
                Change() with { Id = "M12.seul", Title = "Steam", Writes = [new SettingWrite(SettingKey.Registry("HKCU", Path, "Steam"), null)] },
            ],
            output,
            NoNames);

        var text = output.ToString();
        Assert.Contains("Discord (Discord)", text, StringComparison.Ordinal);
        Assert.Contains("Discord (DiscordCanary)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Steam (", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_falls_back_on_the_identifier_when_the_written_names_do_not_differ()
    {
        var output = new StringWriter();

        FixCommands.PrintPlan([Change() with { Id = "M06.a" }, Change() with { Id = "M06.b" }], output, NoNames);

        Assert.Contains($"{Change().Title} (M06.a)", output.ToString(), StringComparison.Ordinal);
        Assert.Contains($"{Change().Title} (M06.b)", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Advanced_changes_are_labelled_as_such()
    {
        var output = new StringWriter();

        FixCommands.PrintPlan([Change() with { Recommended = true, Advanced = true }], output, NoNames);

        Assert.Contains("[avancé]", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_plan_says_so()
    {
        var output = new StringWriter();

        FixCommands.PrintPlan([], output, NoNames);

        Assert.Contains("Aucune correction", output.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Without_rights_or_on_a_managed_pc_nothing_is_written(bool elevated, bool managed)
    {
        var (context, registry, _) = Setup(elevated, managed);
        var output = new StringWriter();

        var (code, result) = FixCommands.Apply(context, [Change()], new ApplyOptions(), assumeYes: true, output);

        Assert.Equal(3, code);
        Assert.Null(result);
        Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, ValueName));
    }

    [Fact]
    public void An_empty_selection_writes_nothing_and_is_an_error_for_a_script()
    {
        var (context, _, _) = Setup();

        var (code, result) = FixCommands.Apply(context, [], new ApplyOptions(), assumeYes: true, new StringWriter());

        Assert.Equal(1, code);
        Assert.Null(result);
    }

    [Theory]
    [InlineData("n")]
    [InlineData("non")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_but_yes_writes_nothing(string? answer)
    {
        var (context, registry, _) = Setup();
        var output = new StringWriter();

        var (code, result) = WithAnswer(answer, () => FixCommands.Apply(context, [Change()], new ApplyOptions(), assumeYes: false, output));

        Assert.Equal(1, code);
        Assert.Null(result);
        Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, ValueName));
        Assert.Contains("rien n'a été modifié", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Yes_writes_and_gives_the_command_to_undo()
    {
        var (context, registry, _) = Setup();
        var output = new StringWriter();

        var (code, result) = WithAnswer("oui", () => FixCommands.Apply(context, [Change()], new ApplyOptions(), assumeYes: false, output));

        Assert.Equal(0, code);
        Assert.Equal(0, registry.GetDword(RegistryHive.CurrentUser, Advanced, ValueName));
        Assert.Contains("maus --revert " + result!.Session!.Id, output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Disabled_system_protection_stops_everything_and_names_both_ways_out()
    {
        var (context, registry, restore) = Setup();
        restore.Protection = ProtectionState.Disabled;
        var output = new StringWriter();

        var (code, result) = FixCommands.Apply(context, [Change()], new ApplyOptions(), assumeYes: true, output);

        Assert.Equal(3, code);
        Assert.True(result!.Blocked);
        Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, ValueName));
        Assert.Contains("--enable-protection", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("--without-restore-point", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_failed_change_is_an_error_for_a_script()
    {
        var (context, registry, _) = Setup();
        registry.DenyWrite(RegistryHive.CurrentUser, Advanced);

        var (code, _) = FixCommands.Apply(context, [Change()], new ApplyOptions(), assumeYes: true, new StringWriter());

        Assert.Equal(2, code);
    }

    [Fact]
    public void A_question_of_the_engine_is_written_before_the_answer_and_adds_no_question()
    {
        const string Notice = "C'est un logiciel de sécurité : lisez ceci.";
        var (context, registry, _) = Setup();
        var output = new StringWriter();

        Assert.Equal(1, WithAnswer("n", () => FixCommands.Apply(context, [Change() with { EngineQuestion = Notice }], new ApplyOptions(), assumeYes: false, output)).ExitCode);
        Assert.Contains(Notice, output.ToString(), StringComparison.Ordinal);
        Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, ValueName));

        // Avec --yes, le texte reste écrit et rien n'est demandé de plus.
        output = new StringWriter();
        Assert.Equal(0, WithAnswer(null, () => FixCommands.Apply(context, [Change() with { EngineQuestion = Notice }], new ApplyOptions(), assumeYes: true, output)).ExitCode);
        Assert.Contains(Notice, output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Fixes_undone_after_a_journal_failure_are_listed()
    {
        var registry = new FakeRegistry().Set(RegistryHive.CurrentUser, Advanced, ValueName, 1);
        var audit = TestContext.Create(registry, elevated: true, hardware: new HardwareProfile { FormFactor = FormFactor.Desktop });
        var journal = new InMemoryJournalStore { FailsFrom = (2, new IOException("disque plein")) };
        var output = new StringWriter();

        var (code, _) = FixCommands.Apply(TestFixContext.Create(audit, registry, journal: journal), [Change()], new ApplyOptions(), assumeYes: true, output);

        Assert.Equal(3, code);
        Assert.Contains($"{Change().Title} : Le journal ne peut plus être écrit : valeurs d'origine remises.", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Revert_of_an_unknown_session_is_refused()
    {
        var (context, _, _) = Setup();

        Assert.Equal(3, FixCommands.Revert(context, "inconnue", null, force: false, assumeYes: true, new StringWriter()));
    }

    [Fact]
    public void Revert_puts_the_original_value_back_only_after_yes()
    {
        var (context, registry, _) = Setup();
        var (_, result) = FixCommands.Apply(context, [Change()], new ApplyOptions(), assumeYes: true, new StringWriter());
        var session = result!.Session!.Id;

        Assert.Equal(1, WithAnswer("n", () => FixCommands.Revert(context, session, null, force: false, assumeYes: false, new StringWriter())));
        Assert.Equal(0, registry.GetDword(RegistryHive.CurrentUser, Advanced, ValueName));

        Assert.Equal(0, WithAnswer("o", () => FixCommands.Revert(context, session, null, force: false, assumeYes: false, new StringWriter())));
        Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, ValueName));
    }

    [Fact]
    public void A_value_changed_since_is_left_alone_unless_forced()
    {
        var (context, registry, _) = Setup();
        var (_, result) = FixCommands.Apply(context, [Change()], new ApplyOptions(), assumeYes: true, new StringWriter());
        var session = result!.Session!.Id;
        registry.Set(RegistryHive.CurrentUser, Advanced, ValueName, 5);
        var output = new StringWriter();

        FixCommands.Revert(context, session, null, force: false, assumeYes: true, output);

        Assert.Equal(5, registry.GetDword(RegistryHive.CurrentUser, Advanced, ValueName));
        Assert.Contains("--force", output.ToString(), StringComparison.Ordinal);

        FixCommands.Revert(context, session, null, force: true, assumeYes: true, new StringWriter());

        Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, ValueName));
    }

    [Fact]
    public void Journal_lists_sessions_and_says_when_it_is_empty()
    {
        var (context, _, _) = Setup();
        var empty = new StringWriter();
        Assert.Equal(0, FixCommands.PrintJournal(context.Journal, empty));
        Assert.Contains("Aucune séance dans le journal", empty.ToString(), StringComparison.Ordinal);

        var (_, result) = FixCommands.Apply(context, [Change()], new ApplyOptions(), assumeYes: true, new StringWriter());
        var output = new StringWriter();

        Assert.Equal(0, FixCommands.PrintJournal(context.Journal, output));
        Assert.Contains(result!.Session!.Id, output.ToString(), StringComparison.Ordinal);
        Assert.Contains("M06.taskview", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("  annulable  (", output.ToString(), StringComparison.Ordinal);

        // Un réglage du profil d'un autre compte ne s'annule pas d'ici : la ligne le dit une fois, à la place de « annulable ».
        var session = result.Session!;
        context.Journal.Save(new JournalSession { Id = session.Id, CreatedAt = session.CreatedAt, UserSid = "S-1-5-21-1", Entries = session.Entries });
        var theirs = new StringWriter();
        Assert.Equal(0, FixCommands.PrintJournal(context.Journal, theirs, "S-1-5-21-2"));
        Assert.DoesNotContain("annulable", theirs.ToString(), StringComparison.Ordinal);
        Assert.Equal(2, theirs.ToString().Split("faite par un autre compte").Length);
    }

    [Theory]
    [InlineData(ChangeEffect.Restart, true)]
    [InlineData(ChangeEffect.SignOut, false)]
    public void Apply_says_to_restart_and_not_to_shut_down(ChangeEffect effect, bool said)
    {
        var (context, _, _) = Setup();
        var output = new StringWriter();

        FixCommands.Apply(context, [Change() with { Effect = effect }], new ApplyOptions(), assumeYes: true, output);

        Assert.Equal(said, output.ToString().Contains("Redémarrer, et non « Arrêter »", StringComparison.Ordinal));
    }

    /// <summary>La même règle que l'Historique : une attente finie, ou une valeur annulée, n'a plus sa note.</summary>
    [Fact]
    public void Journal_no_longer_shows_a_wait_that_is_over()
    {
        const string Restart = "Appliqué : effet après redémarrage du PC.";
        var (context, _, _) = Setup();
        var (_, result) = FixCommands.Apply(context, [Change() with { Effect = ChangeEffect.Restart }], new ApplyOptions(), assumeYes: true, new StringWriter());
        var session = context.Journal.Load(result!.Session!.Id)!;
        session.Entries.Single().EffectNote = Restart;
        context.Journal.Save(session);
        var written = session.Entries.Single().AppliedAt!.Value;
        var (before, after) = (written.AddHours(-1), written.AddHours(1));
        string Printed(DateTimeOffset? lastBoot, DateTimeOffset? opened, string? account = null)
        {
            var output = new StringWriter();
            Assert.Equal(0, FixCommands.PrintJournal(context.Journal, output, account, lastBoot, opened));
            return output.ToString();
        }

        Assert.Contains(Restart, Printed(before, before), StringComparison.Ordinal);
        Assert.Contains(Restart, Printed(null, null), StringComparison.Ordinal);
        Assert.DoesNotContain(Restart, Printed(after, after), StringComparison.Ordinal);

        // Réglage du profil d'un autre compte : l'ouverture de cette session-ci ne dit rien de la sienne.
        const string Explorer = "Appliqué : effet complet après redémarrage de l'Explorateur.";
        session.Entries.Single().EffectNote = Explorer;
        var theirs = new JournalSession { Id = session.Id, CreatedAt = session.CreatedAt, UserSid = "S-1-5-21-1", Entries = session.Entries };
        context.Journal.Save(theirs);
        Assert.DoesNotContain(Explorer, Printed(after, after, "S-1-5-21-1"), StringComparison.Ordinal);
        Assert.Contains(Explorer, Printed(after, after, "S-1-5-21-2"), StringComparison.Ordinal);
        session.Entries.Single().EffectNote = Restart;

        session.Entries.Single().State = EntryState.Reverted;
        context.Journal.Save(session);
        Assert.DoesNotContain(Restart, Printed(before, before), StringComparison.Ordinal);
        Assert.Equal(Restart, context.Journal.Load(session.Id)!.Entries.Single().EffectNote);
    }

    private sealed class LeftOutJournal : IJournalStore
    {
        public void Save(JournalSession session)
        {
        }

        public JournalSession? Load(string id) => null;

        public IReadOnlyList<JournalSession> List() => [];

        public JournalListing Browse() => new([], 0, Untrusted: 2);
    }

    [Fact]
    public void Journal_says_which_sessions_are_left_aside()
    {
        var output = new StringWriter();

        Assert.Equal(0, FixCommands.PrintJournal(new LeftOutJournal(), output));

        Assert.Contains("2 séances laissées de côté", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("rien modifié", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Undoing_a_fix_that_needed_a_restart_says_so()
    {
        // L'horloge de l'essai est antérieure au dernier démarrage de ce PC.
        var (context, _, _) = Setup();
        var (_, result) = FixCommands.Apply(context, [Change() with { Effect = ChangeEffect.Restart }], new ApplyOptions(), assumeYes: true, new StringWriter());
        var output = new StringWriter();

        FixCommands.Revert(context, result!.Session!.Id, null, force: false, assumeYes: true, output);

        Assert.Contains("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ») pour que l'annulation prenne tout son effet.", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Verification_says_when_a_change_had_no_effect()
    {
        var applied = new ChangeOutcome("M06.taskview", "Titre", ChangeStatus.Applied, "fait");
        var failed = new ChangeOutcome("M06.autre", "Autre", ChangeStatus.Failed, "échec");
        var output = new StringWriter();

        FixCommands.PrintVerification([new(applied, EffectCheck.NoEffect, "toujours pareil"), new(failed, EffectCheck.NoEffect, "pas appliquée")], output);

        Assert.Contains("[SANS EFFET] Titre : toujours pareil", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("pas appliquée", output.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Ctrl+C pendant le point de restauration : rien n'est écrit, chaque correction dit qu'elle n'a pas été faite.</summary>
    [Fact]
    public async Task A_stop_before_the_first_fix_writes_nothing_and_says_so()
    {
        var (context, registry, restore) = Setup();
        using var stop = new CancellationTokenSource();
        restore.FrequencyProbe = () =>
        {
            stop.Cancel();
            return null;
        };
        var (output, errors) = (new StringWriter(), new StringWriter());

        var code = await FixCommands.ApplyAndVerifyAsync(context, [Change()], new ApplyOptions(), assumeYes: true, [], NoNewContext, NoAudit, htmlPath: null, output, errors, stop.Token);

        Assert.Equal(CliHelp.StoppedExitCode, code);
        Assert.Equal(1, registry.GetDword(RegistryHive.CurrentUser, Advanced, ValueName));
        Assert.Contains("Arrêt demandé avant cette correction", output.ToString(), StringComparison.Ordinal);
        Assert.Empty(context.Journal.List());
    }

    /// <summary>Ctrl+C pendant la vérification : les corrections restent faites et non vérifiées, avec leur code de sortie et leur rapport.</summary>
    [Fact]
    public async Task A_stop_during_the_verification_keeps_the_fixes_their_code_and_the_report()
    {
        var folder = Directory.CreateTempSubdirectory("maus-cli-").FullName;
        try
        {
            var (context, registry, _) = Setup();
            var path = Path.Combine(folder, "rapport.html");
            var (output, errors) = (new StringWriter(), new StringWriter());

            // L'audit d'avant dit encore l'écart : comparée à lui, la correction passerait pour « sans effet ».
            var code = await FixCommands.ApplyAndVerifyAsync(context, [Change()], new ApplyOptions(), assumeYes: true, StillOn, () => context.Audit, _ => throw new OperationCanceledException(), path, output, errors, CancellationToken.None);

            Assert.Equal(0, code);
            Assert.Equal(0, registry.GetDword(RegistryHive.CurrentUser, Advanced, ValueName));
            Assert.DoesNotContain("SANS EFFET", output.ToString(), StringComparison.Ordinal);
            Assert.Contains("La vérification a été arrêtée : relancez maus --plan pour voir l'état actuel.", errors.ToString(), StringComparison.Ordinal);
            var entry = Assert.Single(Assert.Single(context.Journal.List()).Entries);
            Assert.Equal((EntryState.Applied, (string?)null), (entry.State, entry.EffectNote));
            Assert.Contains("class=\"err\"", File.ReadAllText(path), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Vérification menée au bout : le constat du nouvel audit est comparé, et le journal le garde.</summary>
    [Fact]
    public async Task The_verification_reads_the_pc_again_after_the_fixes()
    {
        var (context, _, _) = Setup();
        var (output, errors) = (new StringWriter(), new StringWriter());
        var fresh = TestContext.Create();
        AuditContext? read = null;

        var code = await FixCommands.ApplyAndVerifyAsync(context, [Change()], new ApplyOptions(), assumeYes: true, [], () => fresh, audited =>
        {
            read = audited;
            return Task.FromResult(StillOn);
        }, htmlPath: null, output, errors, CancellationToken.None);

        Assert.Equal(0, code);
        Assert.Same(fresh, read);
        Assert.Contains("SANS EFFET", output.ToString(), StringComparison.Ordinal);
        Assert.Empty(errors.ToString());
        Assert.NotNull(Assert.Single(Assert.Single(context.Journal.List()).Entries).EffectNote);
    }

    /// <summary>Un audit qui voit toujours l'écart que <see cref="Change"/> corrige.</summary>
    private static IReadOnlyList<ModuleResult> StillOn =>
        [new("M06", "Effets visuels", [new Finding { Id = "M06.taskview", Title = "t", Status = FindingStatus.Improvable, Explanation = "x" }], TimeSpan.Zero)];

    private static AuditContext NoNewContext() => throw new InvalidOperationException("rien d'appliqué : rien à relire");

    private static Task<IReadOnlyList<ModuleResult>> NoAudit(AuditContext context) => throw new InvalidOperationException("rien d'appliqué : rien à relire");

    [Theory]
    [InlineData("o", true)]
    [InlineData("oui", true)]
    [InlineData("OUI", true)]
    [InlineData(" oui ", true)]
    [InlineData("y", true)]
    [InlineData("yes", true)]
    [InlineData("s", true)]
    [InlineData("si", true)]
    [InlineData("sí", true)]
    [InlineData("j", true)]
    [InlineData("Ja", true)]
    [InlineData("sim", true)]
    [InlineData("n", false)]
    [InlineData("nein", false)]
    [InlineData("não", false)]
    [InlineData("non", false)]
    [InlineData("ok", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_clear_yes_confirms(string? answer, bool confirmed) =>
        Assert.Equal(confirmed, WithAnswer(answer, () => FixCommands.Confirm("Question ? ")));
}
