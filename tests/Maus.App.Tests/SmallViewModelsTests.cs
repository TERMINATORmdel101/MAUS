using Maus.App.ViewModels;
using Maus.App.ViewModels.Workshop;
using Maus.App.Views;
using Maus.Core;
using Maus.Core.Fixes;
using Maus.Core.Platform;
using Maus.Tests;

namespace Maus.App.Tests;

public sealed class SmallViewModelsTests
{
    [Fact]
    public void An_unfinished_core_test_only_blames_the_setting_after_a_restart()
    {
        var started = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        var trace = new Maus.Core.Workshop.CoreTestCheckpoint(started, 3, 0, 8);

        Assert.Null(WorkshopViewModel.DescribeCrash(null, null));
        Assert.Contains("sans que le PC redémarre", WorkshopViewModel.DescribeCrash(trace, restarted: false), StringComparison.Ordinal);
        Assert.Contains("le PC a gelé ou redémarré", WorkshopViewModel.DescribeCrash(trace, restarted: true), StringComparison.Ordinal);
        Assert.Contains("Curve Optimizer", WorkshopViewModel.DescribeCrash(trace, restarted: true), StringComparison.Ordinal);

        // Rien ne dit si le PC a redémarré : ni l'un ni l'autre n'est affirmé, et le conseil reste au conditionnel.
        var unsure = WorkshopViewModel.DescribeCrash(trace, restarted: null);
        Assert.Contains("MAUS ne peut pas dire si le PC a redémarré", unsure, StringComparison.Ordinal);
        Assert.Contains("S'il a gelé ou redémarré pendant ce test", unsure, StringComparison.Ordinal);
        Assert.DoesNotContain("Cela ne dit rien de vos réglages", unsure, StringComparison.Ordinal);
    }

    private static Maus.Core.Fixes.JournalSession SessionWith(params Maus.Core.Fixes.EntryState[] states) => new()
    {
        Id = "s",
        CreatedAt = DateTimeOffset.Now,
        Entries =
        [
            .. states.Select((state, i) => new Maus.Core.Fixes.JournalEntry
            {
                ChangeId = "M06." + i,
                ModuleId = "M06",
                ChangeTitle = "Correction " + i,
                Key = Maus.Core.Fixes.SettingKey.Registry("HKCU", @"Software\Essai", "Valeur" + i),
                State = state,
                EffectNote = "effet après redémarrage",
            }),
        ],
    };

    [Fact]
    public void An_interrupted_session_says_so_and_counts_the_value_to_check()
    {
        var row = new SessionViewModel(SessionWith(Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Pending), (_, _) => Task.CompletedTask);

        Assert.Contains("interrompue", row.Session.StateFor(null), StringComparison.Ordinal);
        Assert.Contains("interrompue", row.Header, StringComparison.Ordinal);
        Assert.StartsWith("2 valeurs en place, 1 à vérifier ·", row.Summary, StringComparison.Ordinal);
        Assert.True(row.CanRevert);

        var plain = new SessionViewModel(SessionWith(Maus.Core.Fixes.EntryState.Applied), (_, _) => Task.CompletedTask);
        Assert.Equal("annulable", plain.Session.StateFor(null));
        Assert.EndsWith("  ·  annulable", plain.Header, StringComparison.Ordinal);
        Assert.DoesNotContain("vérifier", plain.Summary, StringComparison.Ordinal);
    }

    /// <summary>L'en-tête ne garde que les comptes qui disent quelque chose ; sans aucun, il en reste un.</summary>
    [Fact]
    public void A_session_header_leaves_out_the_counts_at_zero()
    {
        static string Summary(params Maus.Core.Fixes.EntryState[] states) => new SessionViewModel(SessionWith(states), (_, _) => Task.CompletedTask).Summary;

        Assert.StartsWith("1 valeur en place ·", Summary(Maus.Core.Fixes.EntryState.Applied), StringComparison.Ordinal);
        Assert.StartsWith("1 valeur restaurée ·", Summary(Maus.Core.Fixes.EntryState.Reverted), StringComparison.Ordinal);
        Assert.StartsWith("2 valeurs restaurées ·", Summary(Maus.Core.Fixes.EntryState.Reverted, Maus.Core.Fixes.EntryState.Reverted), StringComparison.Ordinal);
        Assert.StartsWith("1 valeur modifiée depuis ·", Summary(Maus.Core.Fixes.EntryState.RevertSkipped), StringComparison.Ordinal);
        Assert.StartsWith("1 à vérifier ·", Summary(Maus.Core.Fixes.EntryState.Pending), StringComparison.Ordinal);
        Assert.StartsWith("0 valeur en place ·", Summary(), StringComparison.Ordinal);
    }

    /// <summary>« Sans effet » ne s'efface que pour une correction en place dont le constat est conforme ; une autre note reste toujours.</summary>
    [Fact]
    public void A_no_effect_note_goes_only_for_a_fix_in_place_whose_finding_is_right()
    {
        const string NoEffect = "Écrit, mais Windows n'en tient pas compte pour l'instant (un autre réglage ou une application le remplace peut-être). Vous pouvez l'annuler depuis l'Historique.";
        var session = SessionWith(Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied);
        foreach (var entry in session.Entries.Take(3))
        {
            entry.EffectNote = NoEffect;
        }

        var row = new SessionViewModel(
            session,
            (_, _) => Task.CompletedTask,
            comeBack: new HashSet<string>(StringComparer.Ordinal) { "M06.1" },
            notChecked: new HashSet<string>(StringComparer.Ordinal) { "M06.2" },
            isConform: id => id != "M06.3");

        Assert.Equal([null, NoEffect, NoEffect, "effet après redémarrage"], row.Changes.Select(c => c.Note));

        // Sans audit à consulter, la note reste.
        Assert.All(new SessionViewModel(session, (_, _) => Task.CompletedTask).Changes.Take(3), c => Assert.Equal(NoEffect, c.Note));
    }

    /// <summary>Ce que le dernier audit n'a pas contrôlé se dit « faite » : la correction a eu lieu, rien ne dit qu'elle tient encore.</summary>
    [Fact]
    public void A_fix_the_audit_did_not_check_is_not_said_to_be_in_place()
    {
        var row = new SessionViewModel(
            SessionWith(Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied),
            (_, _) => Task.CompletedTask,
            comeBack: new HashSet<string>(StringComparer.Ordinal) { "M06.2" },
            notChecked: new HashSet<string>(StringComparer.Ordinal) { "M06.1", "M06.2" });

        Assert.Equal(["en place", "faite", "n'est plus en place"], row.Changes.Select(c => c.State));
        Assert.StartsWith("1 correction n'est plus en place, 1 autre valeur en place, 1 valeur écrite ·", row.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void An_undone_fix_no_longer_carries_the_note_about_its_effect()
    {
        var rows = new SessionViewModel(SessionWith(Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Reverted), (_, _) => Task.CompletedTask).Changes;

        Assert.True(rows[0].HasNote);
        Assert.False(rows[1].HasNote);
    }

    private sealed class NoFindingActions : IFindingActions
    {
        public Task AcknowledgeAsync(string moduleId, Finding finding, bool acknowledge) => Task.CompletedTask;

        public void SetModuleAudited(string moduleId, bool audited)
        {
        }

        public bool CanFix(Finding finding) => true;

        public void Fix(Finding finding)
        {
        }
    }

    /// <summary>Vingt cartes donnent vingt fois « C'est voulu » : chaque bouton répété dit à un lecteur d'écran de quel constat il s'agit.</summary>
    [Fact]
    public void The_buttons_of_a_finding_say_which_finding_they_are_about()
    {
        var card = new FindingViewModel(TestBench.Finding("M06.essai"), "M06", new NoFindingActions());

        Assert.Equal("Corriger : Titre de M06.essai", card.FixName);
        Assert.Equal("C'est voulu : Titre de M06.essai", card.AcknowledgeName);
        Assert.Equal("Signaler de nouveau : Titre de M06.essai", card.UnacknowledgeName);
        Assert.Equal("Ouvrir la page web : Titre de M06.essai", card.OpenLinkName);
        Assert.Equal("Ouvrir dans Windows : Titre de M06.essai", card.OpenSettingsPageName);
        Assert.Equal("Essayer la fréquence maximale : Titre de M06.essai", card.TryRefreshName);
    }

    private sealed class Screens(params Maus.Core.Modules.M14Display.DisplayPath[] paths) : Maus.Core.Modules.M14Display.IDisplayConfigReader
    {
        public IReadOnlyList<Maus.Core.Modules.M14Display.DisplayPath>? ReadActivePaths() => paths;
    }

    /// <summary>
    /// « Essayer la fréquence maximale » mettrait une fréquence fixe à la place de « Dynamique », que l'Historique ne sait pas remettre : le bouton
    /// manque sur la carte de cet écran, à son maximum ou non, et reste sur celle d'un écran ordinaire.
    /// </summary>
    [Fact]
    public async Task The_card_of_a_dynamic_screen_does_not_offer_the_trial()
    {
        static Maus.Core.Modules.M14Display.DisplayPath At60(Maus.Core.Modules.M14Display.DynamicRefresh? dynamic) => new()
        {
            MonitorName = "Écran d'essai",
            SourceName = @"\\.\DISPLAY1",
            Width = 2560,
            Height = 1440,
            RefreshHz = 60,
            Dynamic = dynamic,
            Modes = [new(2560, 1440, 60), new(2560, 1440, 165)],
        };
        var module = new Maus.Core.Modules.M14Display.DisplayModule(new Screens(At60(new(60, 165)), At60(new(60, 120)), At60(null)));

        var findings = await module.DetectAsync(Maus.Core.Tests.TestContext.Create(), CancellationToken.None);

        var cards = findings.Where(f => f.Id.StartsWith("M14.refresh.", StringComparison.Ordinal)).Select(f => new FindingViewModel(f, "M14", new NoFindingActions()));
        Assert.Equal([false, false, true], cards.Select(c => c.CanTryRefresh));
    }

    /// <summary>Dans l'Historique, « Annuler » se répète pour chaque correction : le nom dit laquelle, et de quelle séance.</summary>
    [Fact]
    public void The_undo_buttons_of_the_history_say_what_they_undo()
    {
        var session = SessionWith(Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied);
        var row = new SessionViewModel(session, (_, _) => Task.CompletedTask);

        Assert.Equal("Annuler cette séance : " + row.When, row.RevertName);
        Assert.Equal("Corrections de cette séance : " + row.When, row.ChangesName);
        Assert.Equal(2, row.Changes.Select(c => c.RevertName).Distinct(StringComparer.Ordinal).Count());
        Assert.All(row.Changes, c =>
        {
            Assert.StartsWith("Annuler cette correction : " + c.Title, c.RevertName, StringComparison.Ordinal);
            Assert.Contains(row.When, c.RevertName, StringComparison.Ordinal);
            Assert.Equal(c.RevertName.Replace("Annuler cette correction", "Détails techniques", StringComparison.Ordinal), c.DetailsName);
        });

        var kept = new KeptRefreshRow("Écran : 60 → 144 Hz", "Revenir à 60 Hz", new AsyncCommand(() => { }));
        Assert.Equal("Revenir à 60 Hz : Écran : 60 → 144 Hz", kept.UndoName);
    }

    [Fact]
    public void The_buttons_of_a_line_of_the_space_analysis_say_which_folder_they_are_about()
    {
        var line = new SpaceEntryViewModel("Vidéos", @"C:\Essai\Vidéos", 1024, 4096, true, null, null);

        Assert.Equal("Ouvrir : Vidéos", line.OpenName);
        Assert.Equal("Emplacement : Vidéos", line.ShowName);
    }

    /// <summary>« Annulée » dès qu'il ne reste plus rien à rendre : une valeur jamais écrite ne fait pas d'une correction une annulation partielle.</summary>
    [Theory]
    [InlineData("annulée", Maus.Core.Fixes.EntryState.Reverted, Maus.Core.Fixes.EntryState.Failed)]
    [InlineData("annulée", Maus.Core.Fixes.EntryState.Reverted, Maus.Core.Fixes.EntryState.Reverted)]
    [InlineData("échec, origine remise", Maus.Core.Fixes.EntryState.Failed, Maus.Core.Fixes.EntryState.Failed)]
    [InlineData("en partie annulée", Maus.Core.Fixes.EntryState.Reverted, Maus.Core.Fixes.EntryState.Applied)]
    [InlineData("en partie annulée", Maus.Core.Fixes.EntryState.Reverted, Maus.Core.Fixes.EntryState.RevertSkipped)]
    public void A_fix_with_nothing_left_to_give_back_is_said_undone(string expected, Maus.Core.Fixes.EntryState first, Maus.Core.Fixes.EntryState second)
    {
        var session = new Maus.Core.Fixes.JournalSession
        {
            Id = "s",
            CreatedAt = DateTimeOffset.Now,
            Entries =
            [
                .. new[] { first, second }.Select((state, i) => new Maus.Core.Fixes.JournalEntry
                {
                    ChangeId = "M06.a",
                    ModuleId = "M06",
                    ChangeTitle = "Correction",
                    Key = Maus.Core.Fixes.SettingKey.Registry("HKCU", @"Software\Essai", "Valeur" + i),
                    State = state,
                }),
            ],
        };

        Assert.Equal(expected, new SessionViewModel(session, (_, _) => Task.CompletedTask).Changes.Single().State);
    }

    /// <summary>« Effet après redémarrage » disparaît une fois le PC redémarré ; toute autre note reste, et le journal n'est pas touché.</summary>
    [Fact]
    public void A_note_that_waits_for_a_restart_goes_away_once_the_pc_has_restarted()
    {
        var written = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        const string Restart = "Appliqué : effet après redémarrage du PC.";
        const string SignOut = "Appliqué : effet à la prochaine ouverture de session.";
        SessionChangeViewModel Row(string note, DateTimeOffset? boot, DateTimeOffset? opened, DateTimeOffset? applied = null)
        {
            var session = new Maus.Core.Fixes.JournalSession
            {
                Id = "s",
                CreatedAt = written,
                Entries =
                [
                    new()
                    {
                        ChangeId = "M06.a",
                        ModuleId = "M06",
                        ChangeTitle = "Correction",
                        Key = Maus.Core.Fixes.SettingKey.Registry("HKCU", @"Software\Essai", "Valeur"),
                        State = Maus.Core.Fixes.EntryState.Applied,
                        AppliedAt = applied,
                        EffectNote = note,
                    },
                ],
            };
            var row = new SessionViewModel(session, (_, _) => Task.CompletedTask, lastBoot: boot, sessionOpened: opened).Changes.Single();
            _ = row.Note;
            Assert.Equal(note, session.Entries[0].EffectNote);
            return row;
        }

        var (before, after) = (written.AddHours(-1), written.AddHours(1));
        Assert.True(Row(Restart, before, before).HasNote);
        Assert.False(Row(Restart, after, after).HasNote);

        // Arrêt avec démarrage rapide : nouvelle session, mais pas de vrai redémarrage.
        Assert.Equal(Restart, Row(Restart, before, after).Note);
        Assert.False(Row(SignOut, before, after).HasNote);
        Assert.True(Row(SignOut, before, before).HasNote);

        // Démarrage calculé plus récent, mais session ouverte avant la correction : c'est l'horloge qui a changé, pas le PC.
        Assert.Equal(Restart, Row(Restart, after, before).Note);
        Assert.Equal(SignOut, Row(SignOut, after, before).Note);

        // Dates inconnues, valeur écrite depuis le démarrage, ou note qui n'attend rien : elle reste.
        Assert.True(Row(Restart, null, null).HasNote);
        Assert.True(Row(Restart, after, null).HasNote);
        Assert.True(Row(SignOut, after, null).HasNote);
        Assert.True(Row(Restart, after, after, applied: after.AddMinutes(5)).HasNote);
        Assert.Equal("Écrit, mais sans effet.", Row("Écrit, mais sans effet.", after, after).Note);
    }

    [Theory]
    [InlineData(Maus.Core.Workshop.TestTrace.Cpu, "Processeur")]
    [InlineData(Maus.Core.Workshop.TestTrace.Ram, "Mémoire vive")]
    [InlineData(Maus.Core.Workshop.TestTrace.Vram, "Mémoire vidéo")]
    [InlineData(Maus.Core.Workshop.TestTrace.Cooling, "Refroidissement")]
    [InlineData(Maus.Core.Workshop.TestTrace.Combined, "Charge combinée")]
    [InlineData(Maus.Core.Workshop.TestTrace.Disk, "Disque")]
    [InlineData(Maus.Core.Workshop.TestTrace.Usb, "Clé USB")]
    public void A_restart_during_a_test_names_that_test_and_keeps_the_core_advice_for_the_core_tests(string test, string name)
    {
        var started = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        var trace = new Maus.Core.Workshop.CoreTestCheckpoint(started, -1, 0, 0, Test: test);

        var restarted = WorkshopViewModel.DescribeCrash(trace, restarted: true);
        Assert.Contains("Le dernier test (" + name, restarted, StringComparison.Ordinal);
        Assert.Contains("le PC a gelé ou redémarré", restarted, StringComparison.Ordinal);
        Assert.Contains("Si le courant a été coupé", restarted, StringComparison.Ordinal);
        Assert.DoesNotContain("Curve Optimizer", restarted, StringComparison.Ordinal);
        Assert.Contains("sans que le PC redémarre", WorkshopViewModel.DescribeCrash(trace, restarted: false), StringComparison.Ordinal);
    }

    [Fact]
    public void The_banner_title_only_says_frozen_after_a_restart()
    {
        var started = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        var trace = new Maus.Core.Workshop.CoreTestCheckpoint(started, 3, 0, 8);

        Assert.Equal("Le PC a gelé pendant le dernier test", WorkshopViewModel.CrashTitleOf(restarted: true));
        Assert.Equal("MAUS s'est fermé pendant le dernier test", WorkshopViewModel.CrashTitleOf(restarted: false));
        Assert.Equal("Le dernier test ne s'est pas terminé", WorkshopViewModel.CrashTitleOf(restarted: null));

        // Un test que cette version ne connaît pas : aucune explication plutôt qu'une fausse.
        Assert.Null(WorkshopViewModel.DescribeCrash(trace with { Test = "inconnu" }, restarted: true));
    }

    private sealed class MemoryCheckpoint : Maus.Core.Workshop.ICoreTestCheckpoint
    {
        public Maus.Core.Workshop.CoreTestCheckpoint? Current { get; private set; }

        public Maus.Core.Workshop.CoreTestCheckpoint? Load() => Current;

        public void Save(Maus.Core.Workshop.CoreTestCheckpoint state) => Current = state;

        public void Clear() => Current = null;
    }

    private static Task Call(WorkshopViewModel workshop, string method, params object?[] arguments) =>
        (Task)typeof(WorkshopViewModel).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(workshop, arguments)!;

    [Fact]
    public void A_test_starts_with_an_empty_panel_and_leaves_no_trace_once_finished() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var checkpoint = new MemoryCheckpoint();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Checkpoint = checkpoint };
        workshop.Stop(); // aucune mesure du vrai PC pendant ce test
        using var cancellation = new CancellationTokenSource();
        void Set(string name, object value) => typeof(WorkshopViewModel).GetProperty(name)!.SetValue(workshop, value);

        // Résultat d'un test précédent.
        Set(nameof(workshop.CpuStatus), "Stable");
        Set(nameof(workshop.CpuProgress), 100.0);
        Assert.Equal("Stable", workshop.ActiveStatus);
        Set(nameof(workshop.CrashNotice), "Le dernier test s'est arrêté brutalement.");

        await Call(workshop, "StartTestAsync", cancellation, Maus.Core.Workshop.TestTrace.Ram, false);
        Assert.Equal("Test en cours…", workshop.ActiveStatus);
        Assert.Equal(0, workshop.ActiveProgress);
        Assert.Equal(Maus.Core.Workshop.TestTrace.Ram, checkpoint.Current?.Test);
        Assert.False(workshop.HasCrashNotice);

        // Le programme complet montre lui aussi son avancement dans le panneau.
        Set(nameof(workshop.CurveStatus), "Phase 1/2");
        Set(nameof(workshop.CurveProgress), 12.0);
        Assert.Equal("Phase 1/2", workshop.ActiveStatus);
        Assert.Equal(12, workshop.ActiveProgress);

        await Call(workshop, "StopTestAsync");
        Assert.Null(checkpoint.Current);
        Assert.False(workshop.IsTesting);
    });

    [Fact]
    public void The_end_of_a_test_is_said_in_one_sentence_and_a_series_waits_for_its_own() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        List<string> said = [];
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Checkpoint = new MemoryCheckpoint(), TestEnded = said.Add };
        workshop.Stop(); // aucune mesure du vrai PC pendant ce test
        using var cancellation = new CancellationTokenSource();
        async Task RunTest()
        {
            await Call(workshop, "StartTestAsync", cancellation, Maus.Core.Workshop.TestTrace.Cpu, false);
            typeof(WorkshopViewModel).GetProperty(nameof(workshop.CpuStatus))!.SetValue(workshop, "12 s · 3 tours vérifiés");
            typeof(WorkshopViewModel).GetProperty(nameof(workshop.CpuStatus))!.SetValue(workshop, "Stable : aucune erreur de calcul en 60 s. Score : 12,0 tours par seconde.");
            Assert.Empty(said);
            await Call(workshop, "StopTestAsync");
        }

        await RunTest();
        Assert.Equal(["Stable : aucune erreur de calcul en 60 s."], said);

        // Bilan complet : chaque test ne s'annonce pas, la conclusion de la série le fera.
        said.Clear();
        typeof(WorkshopViewModel).GetMethod("SetSeriesConfirmed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(workshop, [true]);
        await RunTest();
        Assert.Empty(said);
    });

    [Theory]
    [InlineData(TestOutcome.Problem, "Aucune erreur de calcul. Mais Windows a noté 1 erreur PCI Express.")]
    [InlineData(TestOutcome.Incomplete, "Aucune erreur de calcul. Le journal de Windows n'a pas pu être lu.")]
    [InlineData(TestOutcome.Stopped, "Arrêté avant la fin. 2 erreurs avaient été vues.")]
    public void A_result_that_is_not_good_is_said_in_full(TestOutcome outcome, string text) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        List<string> said = [];
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Checkpoint = new MemoryCheckpoint(), TestEnded = said.Add };
        workshop.Stop(); // aucune mesure du vrai PC pendant ce test
        using var cancellation = new CancellationTokenSource();

        await Call(workshop, "StartTestAsync", cancellation, Maus.Core.Workshop.TestTrace.Cpu, false);
        typeof(WorkshopViewModel).GetProperty(nameof(workshop.CpuStatus))!.SetValue(workshop, text);
        typeof(WorkshopViewModel).GetMethod("Report", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(workshop, [outcome, false]);
        await Call(workshop, "StopTestAsync");

        Assert.Equal([text], said);
    });

    /// <summary>Les opérations longues qui ne sont pas des tests : une annonce à la fin de chacune, avec le résultat ou la raison de l'échec.</summary>
    [Fact]
    public void The_end_of_a_long_operation_is_said_once_with_its_result_or_its_reason() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        List<string> said = [];
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { TestEnded = said.Add, Pinger = new FakePinger(), ReadGateway = () => null };
        workshop.Stop(); // aucune mesure du vrai PC pendant ce test
        async Task<string> End(string method)
        {
            said.Clear();
            await Call(workshop, method);
            return Assert.Single(said);
        }

        // Pilotes.
        bench.Fake.Answers["ReadDriversAsync"] = _ => new Maus.Core.Engine.Broker.DriversReading(
            [new("Carte de test", null, Maus.Core.Workshop.DriverGroup.Other, "PCI\\TEST", "1.0", null, "Test", "Test", "oem1.inf", true, "Test")], new Maus.Core.Hardware.HardwareProfile());
        var drivers = await End("LoadDriversAsync");
        Assert.StartsWith(workshop.DriversSummary, drivers, StringComparison.Ordinal);
        Assert.StartsWith("1 pilote · tous signés", drivers, StringComparison.Ordinal);
        bench.Fake.Answers["ReadDriversAsync"] = _ => new TimeoutException("essai");
        Assert.StartsWith("La lecture des pilotes a échoué", await End("LoadDriversAsync"), StringComparison.Ordinal);

        // Latence : le pilote en tête, sans le conseil général.
        bench.Fake.Answers["MeasureLatencyAsync"] = _ => new Maus.Core.Workshop.DriverLatencyResult(TimeSpan.FromSeconds(30), 12,
            [new("premier.sys", 3, 400, 900), new("second.sys", 2, 100, 150)], 0);
        var latency = await End("RunLatencyAsync");
        Assert.Contains("premier.sys : jusqu'à 400 µs", latency, StringComparison.Ordinal);
        Assert.DoesNotContain("second.sys", latency, StringComparison.Ordinal);
        Assert.DoesNotContain("•", latency, StringComparison.Ordinal);
        Assert.Contains("second.sys", workshop.LatencyStatus, StringComparison.Ordinal);
        bench.Fake.Answers["MeasureLatencyAsync"] = _ => new Maus.Core.Engine.Broker.EngineException("trace refusée.");
        Assert.Contains("trace refusée", await End("RunLatencyAsync"), StringComparison.Ordinal);

        // Espace disque : le résultat sans le conseil, puis la raison d'un échec.
        Assert.False(workshop.HasCurrentFolder);
        workshop.Drive = new TestOption<string>("X:", @"X:\");
        bench.Fake.Answers["ScanSpaceAsync"] = _ => new Maus.Core.Workshop.SpaceReport(new() { Path = @"X:\", Name = "X:" }, [], 12, 3, 1, TimeSpan.FromSeconds(2));
        Assert.Equal("12 fichiers dans 3 dossiers, analysés en 2 s. 1 dossier(s) illisible(s) ou réservé(s) à un autre compte, non comptés.", await End("ScanAsync"));
        Assert.Contains("MAUS ne supprime rien", workshop.ScanStatus, StringComparison.Ordinal);
        Assert.True(workshop.HasCurrentFolder);
        bench.Fake.Answers["ScanSpaceAsync"] = _ => new Maus.Core.Engine.Broker.EngineException("essai.");
        Assert.StartsWith("L'analyse n'a pas pu aboutir", await End("ScanAsync"), StringComparison.Ordinal);
        Assert.False(workshop.HasCurrentFolder);

        // Connexion, arrêtée en route.
        said.Clear();
        var net = Call(workshop, "RunNetTestAsync");
        await Task.Delay(400);
        workshop.StopNetTestCommand.Execute(null);
        await net;
        Assert.StartsWith("Test arrêté : résultats partiels. Trop peu de mesures pour conclure", Assert.Single(said), StringComparison.Ordinal);

        // Benchmark refusé.
        bench.Fake.Answers["RunBenchmarkAsync"] = _ => new Maus.Core.Engine.Broker.EngineException("essai.");
        Assert.StartsWith("Le benchmark n'a pas pu démarrer", await End("RunBenchmarkAsync"), StringComparison.Ordinal);
    });

    private static Maus.Core.Workshop.SpaceNode SpaceFolder(string name, long bytes, bool unreadable = false, bool online = false) =>
        new() { Path = @"X:\" + name, Name = name, Bytes = bytes, Inaccessible = unreadable, Online = online };

    [Fact]
    public void A_long_folder_ends_with_the_sum_of_what_is_not_shown() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { ReadDrives = () => [] };
        workshop.Stop();
        workshop.Drive = new TestOption<string>("X:", @"X:\");

        async Task<IReadOnlyList<SpaceEntryViewModel>> Rows(int folders, long smallFiles, int unread = 0)
        {
            var root = new Maus.Core.Workshop.SpaceNode { Path = @"X:\", Name = "X:", OtherBytes = smallFiles, OtherFiles = smallFiles > 0 ? 12 : 0 };
            root.Folders.AddRange(Enumerable.Range(1, folders).Select(i => SpaceFolder($"d{i}", (1L << 20) + i)));
            root.Folders.AddRange(Enumerable.Range(1, unread).Select(i => SpaceFolder($"ferme{i}", 0, unreadable: true)));
            root.Bytes = smallFiles + root.Folders.Sum(f => f.Bytes);
            bench.Fake.Answers["ScanSpaceAsync"] = _ => new Maus.Core.Workshop.SpaceReport(root, [], 12, 3, 0, TimeSpan.FromSeconds(2));
            await Call(workshop, "ScanAsync");
            Assert.Equal(root.Bytes, workshop.SpaceEntries.Sum(e => e.Bytes));
            return [.. workshop.SpaceEntries];
        }

        var rows = await Rows(250, 0);
        Assert.Equal(201, rows.Count);
        Assert.Equal("d250", rows[0].Name);
        Assert.Equal("50 autres éléments, plus petits", rows[^1].Name);
        Assert.False(rows[^1].CanOpen);

        // Les petits fichiers gardent leur ligne, à son rang : en dernier avant le résumé, ou en tête s'ils pèsent le plus.
        rows = await Rows(250, 10);
        Assert.Equal("12 petits fichiers", rows[^2].Name);
        Assert.Equal("50 autres éléments, plus petits", rows[^1].Name);
        Assert.Equal("12 petits fichiers", (await Rows(250, 1L << 30))[0].Name);

        Assert.Equal(201, (await Rows(201, 0)).Count(e => e.CanOpen));
        Assert.Equal(200, (await Rows(200, 0)).Count);

        // Un dossier non lu a une taille inconnue : il reste montré, jamais rangé parmi les plus petits.
        rows = await Rows(250, 10, unread: 1);
        Assert.Equal("ferme1 (illisible)", rows[^2].Name);
        Assert.Equal("50 autres éléments, plus petits", rows[^1].Name);
        rows = await Rows(250, 0, unread: 230);
        Assert.Equal(200, rows.Count(e => e.Name.EndsWith("(illisible)", StringComparison.Ordinal)));
        Assert.Equal("30 autres dossiers non comptés", rows[^2].Name);
        Assert.Equal("50 autres éléments, plus petits", rows[^1].Name);
    });

    [Fact]
    public void A_scan_says_what_it_did_not_count() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { ReadDrives = () => [] };
        workshop.Stop();
        workshop.Drive = new TestOption<string>("X:", @"X:\");
        var root = new Maus.Core.Workshop.SpaceNode { Path = @"X:\", Name = "X:", Bytes = 100L << 30, OtherBytes = 100L << 30, OtherFiles = 12 };
        root.Folders.AddRange([SpaceFolder("ferme", 0, unreadable: true), SpaceFolder("nuage", 0, online: true)]);
        const string store = @"X:\ProgramData\Microsoft\Windows\CapabilityAccessManager";
        bench.Fake.Answers["ScanSpaceAsync"] = _ => new Maus.Core.Workshop.SpaceReport(root, [], 12, 3, 1, TimeSpan.FromSeconds(2), Online: 1, Used: 150L << 30, UnreadStore: store);

        await Call(workshop, "ScanAsync");

        Assert.Contains("1 dossier(s) synchronisé(s) non compté(s)", workshop.ScanStatus, StringComparison.Ordinal);
        Assert.Contains("Compté : 100 Go. Occupé selon Windows : 150 Go. Ces deux chiffres ne coïncident jamais exactement", workshop.ScanStatus, StringComparison.Ordinal);
        Assert.Contains(store, workshop.ScanStatus, StringComparison.Ordinal);
        Assert.Contains("MAUS ne supprime rien", workshop.ScanStatus, StringComparison.Ordinal);
        Assert.Contains(workshop.SpaceEntries, e => e.Name == "nuage (synchronisé, non compté)");
        Assert.Contains(workshop.SpaceEntries, e => e.Name == "ferme (illisible)");
    });

    /// <summary>
    /// Au repos ou en jeu, la température la plus haute d'une ouverture ne se compare pas : MAUS ne la note plus. Un fichier qui en
    /// contient se relit, garde toutes ses lignes et ne montre que les courbes des disques et de la batterie.
    /// </summary>
    [Fact]
    public void The_highest_temperatures_have_no_curve_and_an_older_file_is_still_read() => UiThread.Run(() =>
    {
        var path = Path.Combine(Maus.Core.Platform.UserData.Folder, "measures-history.json");
        var before = File.Exists(path) ? File.ReadAllBytes(path) : null;
        const string older = """
            [
              { "Kind": "measure:cpu:temperature", "Score": 88, "Stable": true, "At": "2026-11-20T18:00:00+01:00", "Detail": "Processeur : température maximale" },
              { "Kind": "measure:gpu:temperature", "Score": 45, "Stable": true, "At": "2026-11-20T18:00:00+01:00", "Detail": "Carte graphique : température maximale" },
              { "Kind": "measure:gpu:temperature", "Score": 71, "Stable": true, "At": "2026-11-21T18:00:00+01:00", "Detail": "Carte graphique : température maximale", "Item": "Carte A" },
              { "Kind": "measure:M11.disk-0-nvme:temperature", "Score": 41, "Stable": true, "At": "2026-11-21T18:00:00+01:00", "Detail": "Santé : SSD A (température)", "Item": "SSD A" },
              { "Kind": "measure:M11.disk-0-nvme:wear", "Score": 3, "Stable": true, "At": "2026-11-21T18:00:00+01:00", "Detail": "Santé : SSD A (usure)", "Item": "SSD A" }
            ]
            """;
        try
        {
            File.WriteAllText(path, older);
            using var bench = new TestBench();
            using (var workshop = new WorkshopViewModel((_, _) => true, bench.Store))
            {
                _ = Call(workshop, "LoadScoreHistory");
                Assert.Equal(["Santé : SSD A (température)", "Santé : SSD A (usure)"],
                    workshop.ScoreKinds.Where(k => k.Value.StartsWith(Maus.Core.Workshop.MeasureHistory.Prefix, StringComparison.Ordinal)).Select(k => k.Label));
                workshop.Live.Add(new Maus.Core.Workshop.SensorSnapshot
                {
                    At = DateTimeOffset.Now,
                    CpuTemperatureC = 92,
                    Gpus = [new Maus.Core.Workshop.GpuSensor("Carte A", null, 80, null, null, null, null, null, null, null)],
                });
            }

            Assert.Equal(older, File.ReadAllText(path));
            Assert.Equal(5, Maus.Core.Workshop.BenchmarkHistory.CreateMeasures().Load().Count);
        }
        finally
        {
            File.Delete(path);
            if (before is not null)
            {
                File.WriteAllBytes(path, before);
            }
        }

        return Task.CompletedTask;
    });

    private sealed class FakePinger : Maus.Core.Workshop.IPinger
    {
        public Task<double?> PingAsync(System.Net.IPAddress address, TimeSpan timeout, CancellationToken cancellationToken) => Task.FromResult<double?>(12);
    }

    [Fact]
    public void A_benchmark_only_says_the_scores_of_a_run_that_just_ended()
    {
        var start = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var run = new Maus.Core.Workshop.Benchmark.BenchmarkReport { Date = start.AddMinutes(10), Completed = true, OverallScore = 950, GpuScore = 900, CpuScore = 0 };

        Assert.Equal("Benchmark terminé. Score combiné : 950. Carte graphique : 900.", WorkshopViewModel.BenchmarkEnd(run, start));
        Assert.Equal("Benchmark arrêté avant la fin.", WorkshopViewModel.BenchmarkEnd(run with { Completed = false }, start));

        // Fermé avant le premier test mesuré : rien de neuf, donc jamais « terminé ».
        Assert.Equal("Le benchmark s'est fermé sans nouveau résultat enregistré.", WorkshopViewModel.BenchmarkEnd(run with { Date = start.AddDays(-1) }, start));
        Assert.Equal("Le benchmark s'est fermé sans nouveau résultat enregistré.", WorkshopViewModel.BenchmarkEnd(null, start));
    }

    [Fact]
    public void A_core_program_is_only_good_when_everything_was_checked()
    {
        var stable = new Maus.Core.Workshop.CoreVerdict(0, 10, 0, false, true);
        var good = new Maus.Core.Workshop.CurveProgramResult([stable], 100, 0, false, 5, TimeSpan.FromHours(1), false, null, 0);

        Assert.Equal(TestOutcome.Good, WorkshopViewModel.CurveVerdict(good));
        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.CurveVerdict(good, pciExpress: 1));
        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.CurveVerdict(good with { Cores = [stable with { Errors = 1 }] }));
        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.CurveVerdict(good with { TransientFroze = true }));
        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.CurveVerdict(good with { WheaEvents = 2 }));
        Assert.Equal(TestOutcome.Stopped, WorkshopViewModel.CurveVerdict(good with { Aborted = true }));
        Assert.Equal(TestOutcome.Incomplete, WorkshopViewModel.CurveVerdict(good with { WheaEvents = null }));
        Assert.Equal(TestOutcome.Incomplete, WorkshopViewModel.CurveVerdict(good with { Cores = [stable with { Rounds = 0 }] }));
        Assert.Equal(TestOutcome.Incomplete, WorkshopViewModel.CurveVerdict(good with { Bursts = 0 }));

        var cores = new Maus.Core.Workshop.CoreCycleResult([stable], TimeSpan.FromMinutes(5), false, null, 0);
        Assert.Equal(TestOutcome.Good, WorkshopViewModel.CoreCycleVerdict(cores));
        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.CoreCycleVerdict(cores, pciExpress: 1));
        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.CoreCycleVerdict(cores with { Cores = [stable with { Froze = true }] }));
        Assert.Equal(TestOutcome.Stopped, WorkshopViewModel.CoreCycleVerdict(cores with { Aborted = true }));
        Assert.Equal(TestOutcome.Incomplete, WorkshopViewModel.CoreCycleVerdict(cores with { WheaEvents = null }));
    }

    /// <summary>La pastille de chaque cœur donne sa teinte ; le fond et le texte en viennent, dans les deux thèmes.</summary>
    [Fact]
    public void Each_core_chip_takes_the_tone_of_its_verdict() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Checkpoint = new MemoryCheckpoint() };
        Maus.Core.Workshop.CoreVerdict[] cores = [new(0, 10, 0, false, true), new(1, 10, 2, false, true), new(2, 10, 0, true, true), new(3, 0, 0, false, true)];
        Func<int, string> name = i => "Cœur " + i;
        void Show(int errors) => typeof(WorkshopViewModel).GetMethod("ShowCurveResult", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(workshop, [new Maus.Core.Workshop.CurveProgramResult(cores, 100, errors, false, 5, TimeSpan.FromHours(1), false, null, 0), null, name]);

        Show(errors: 0);
        Assert.Equal([Appearance.Tone.Mint, Appearance.Tone.Rose, Appearance.Tone.Rose, Appearance.Tone.Grey, Appearance.Tone.Mint], workshop.CoreChips.Select(c => c.Tone));

        workshop.CoreChips.Clear();
        Show(errors: 3);
        Assert.Equal(Appearance.Tone.Rose, workshop.CoreChips[^1].Tone);
        return Task.CompletedTask;
    });

    /// <summary>Journal matériel illisible : le texte ne dit pas « réussi » à côté d'un signe d'attention.</summary>
    [Fact]
    public void A_core_program_without_the_hardware_log_is_not_called_a_success() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Checkpoint = new MemoryCheckpoint() };
        var good = new Maus.Core.Workshop.CurveProgramResult([new(0, 10, 0, false, true)], 100, 0, false, 5, TimeSpan.FromHours(1), false, null, 0);
        string Shown(Maus.Core.Workshop.CurveProgramResult result, int pciExpress = 0, int memory = 0)
        {
            Func<int, string> name = i => "Cœur " + i;
            typeof(WorkshopViewModel).GetMethod("ShowCurveResult", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(workshop, [result, result.WheaEvents is { } events ? new Maus.Core.Workshop.WheaCount(events, pciExpress, memory) : null, name]);
            return workshop.CurveStatus;
        }

        Assert.StartsWith("Programme complet réussi", Shown(good), StringComparison.Ordinal);

        var unread = Shown(good with { WheaEvents = null });
        Assert.DoesNotContain("réussi", unread, StringComparison.Ordinal);
        Assert.Contains("n'a pas pu être lu", unread, StringComparison.Ordinal);

        var link = Shown(good, pciExpress: 2);
        Assert.DoesNotContain("réussi", link, StringComparison.Ordinal);
        Assert.Contains("2 erreur(s) matérielle(s) sur la liaison PCI Express", link, StringComparison.Ordinal);

        // Erreurs de la mémoire vive seulement : la mémoire est nommée, et le réglage des cœurs n'est pas mis en cause.
        var ram = Shown(good with { WheaEvents = 2 }, memory: 2);
        Assert.DoesNotContain("réussi", ram, StringComparison.Ordinal);
        Assert.Contains("2 erreur(s) de la mémoire vive", ram, StringComparison.Ordinal);
        Assert.DoesNotContain("processeur", ram, StringComparison.Ordinal);
        Assert.DoesNotContain("Curve Optimizer", ram, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void Hardware_errors_name_the_part_to_check()
    {
        Assert.Empty(WorkshopViewModel.HardwareErrorsNote(null));
        Assert.Empty(WorkshopViewModel.HardwareErrorsNote(new(0, 0)));

        var memory = WorkshopViewModel.HardwareErrorsNote(new(3, 0, Memory: 3));
        Assert.StartsWith(" 3 erreur(s) de la mémoire vive", memory, StringComparison.Ordinal);
        Assert.Contains("XMP", memory, StringComparison.Ordinal);
        Assert.DoesNotContain("processeur", memory, StringComparison.Ordinal);

        var all = WorkshopViewModel.HardwareErrorsNote(new(3, 4, Memory: 1));
        Assert.Contains("2 erreur(s) matérielle(s) WHEA", all, StringComparison.Ordinal);
        Assert.Contains("le processeur est à la limite", all, StringComparison.Ordinal);
        Assert.Contains("1 erreur(s) de la mémoire vive", all, StringComparison.Ordinal);
        Assert.Contains("4 erreur(s) matérielle(s) sur la liaison PCI Express", all, StringComparison.Ordinal);
    }

    [Fact]
    public void The_core_by_core_test_blames_the_memory_for_memory_errors() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        Maus.Core.Workshop.WheaCount? hardware = new(2, 0, Memory: 2);
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ReadHardwareErrors = _ => hardware,
            RunCoreCycle = (_, _, _, _, _, read, _) =>
                Task.FromResult(new Maus.Core.Workshop.CoreCycleResult([new(0, 10, 0, false, true)], TimeSpan.FromMinutes(5), false, null, read!(DateTimeOffset.Now))),
        };

        await Call(workshop, "CoreTestAsync", workshop.CoreDurations[0], true);
        Assert.Contains("2 erreur(s) de la mémoire vive", workshop.CoreStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("processeur", workshop.CoreStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("Curve Optimizer", workshop.CoreStatus, StringComparison.Ordinal);
        Assert.False(workshop.OutcomeGood);
        Assert.False(workshop.OutcomeNeutral);

        hardware = new(2, 0);
        await Call(workshop, "CoreTestAsync", workshop.CoreDurations[0], true);
        Assert.Contains("le processeur est à la limite", workshop.CoreStatus, StringComparison.Ordinal);
        Assert.Contains("Remontez légèrement le Curve Optimizer", workshop.CoreStatus, StringComparison.Ordinal);
    });

    [Fact]
    public void The_processor_test_counts_the_hardware_errors_noted_by_windows()
    {
        var clean = new Maus.Core.Workshop.CpuTestResult(8, TimeSpan.FromMinutes(1), 6000, 0, false, null);

        var (good, goodText) = WorkshopViewModel.CpuVerdict(clean, new(0, 0));
        Assert.Equal(TestOutcome.Good, good);
        Assert.StartsWith("Stable", goodText, StringComparison.Ordinal);

        var (processor, processorText) = WorkshopViewModel.CpuVerdict(clean, new(2, 0));
        Assert.Equal(TestOutcome.Problem, processor);
        Assert.DoesNotContain("Stable", processorText, StringComparison.Ordinal);
        Assert.Contains("le processeur est à la limite", processorText, StringComparison.Ordinal);
        Assert.Contains("réglages d'origine du BIOS", processorText, StringComparison.Ordinal);

        var (memory, memoryText) = WorkshopViewModel.CpuVerdict(clean, new(1, 0, Memory: 1));
        Assert.Equal(TestOutcome.Problem, memory);
        Assert.Contains("1 erreur(s) de la mémoire vive", memoryText, StringComparison.Ordinal);
        Assert.DoesNotContain("processeur", memoryText, StringComparison.Ordinal);

        var (link, linkText) = WorkshopViewModel.CpuVerdict(clean, new(0, 1));
        Assert.Equal(TestOutcome.Problem, link);
        Assert.Contains("liaison PCI Express", linkText, StringComparison.Ordinal);
        Assert.DoesNotContain("processeur", linkText, StringComparison.Ordinal);

        // Journal illisible : aucune fausse alerte, pas de coche verte non plus, et le score reste affiché.
        var (unread, unreadText) = WorkshopViewModel.CpuVerdict(clean, null);
        Assert.Equal(TestOutcome.Incomplete, unread);
        Assert.Contains("n'a pas pu être lu", unreadText, StringComparison.Ordinal);
        Assert.Contains("Score", unreadText, StringComparison.Ordinal);

        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.CpuVerdict(clean with { Errors = 1 }, null).Outcome);
        Assert.Equal(TestOutcome.Incomplete, WorkshopViewModel.CpuVerdict(clean with { Rounds = 0 }, new(0, 0)).Outcome);
        var (stopped, stoppedText) = WorkshopViewModel.CpuVerdict(clean with { Aborted = true, AbortReason = "essai" }, new(1, 0));
        Assert.Equal(TestOutcome.Stopped, stopped);
        Assert.Contains("le processeur est à la limite", stoppedText, StringComparison.Ordinal);
    }

    /// <summary>Un test qui échoue ou ne vérifie rien se voit aussi en haut de la page, avec sa raison ; un problème déjà trouvé reste.</summary>
    [Fact]
    public void A_test_that_fails_shows_its_reason_at_the_top_of_the_page() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Checkpoint = new MemoryCheckpoint() };
        workshop.Stop(); // aucune mesure pendant ce test
        var card = string.Empty;
        Action<string> status = text => card = text;
        Func<CancellationToken, Task> fails = _ => throw new IOException("essai");

        for (var i = 0; i < 2; i++)
        {
            await Call(workshop, "RunGuardedTestAsync", Maus.Core.Workshop.TestTrace.Ram, status, fails, null, null, false);
            Assert.StartsWith("Le test n'a pas pu se dérouler", card, StringComparison.Ordinal);
            Assert.True(workshop.HasOutcome);
            Assert.False(workshop.OutcomeGood);
            Assert.True(workshop.OutcomeNeutral);
            Assert.Equal(card, workshop.OutcomeText);
        }

        var report = typeof(WorkshopViewModel).GetMethod("Report", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Func<CancellationToken, Task> failsLate = _ =>
        {
            report.Invoke(workshop, [TestOutcome.Problem, false]);
            throw new IOException("essai");
        };
        await Call(workshop, "RunGuardedTestAsync", Maus.Core.Workshop.TestTrace.Ram, status, failsLate, null, null, false);
        Assert.False(workshop.OutcomeNeutral);

        // Arrêté avant toute erreur : neutre. Arrêté après une erreur : elle compte.
        report.Invoke(workshop, [TestOutcome.Stopped, false]);
        Assert.True(workshop.OutcomeNeutral);
        report.Invoke(workshop, [TestOutcome.Stopped, true]);
        Assert.False(workshop.OutcomeNeutral);
    });

    /// <summary>Sans température lisible, le test de refroidissement le dit tout de suite : ni question, ni attente.</summary>
    [Fact]
    public void The_cooling_test_says_at_once_that_it_cannot_measure() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var rights = true;
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading() with { State = new(!rights, null, rights, null, false, null) };
        var questions = 0;
        using var workshop = new WorkshopViewModel((_, _) =>
        {
            questions++;
            return false;
        }, bench.Store) { Checkpoint = new MemoryCheckpoint() };

        await Call(workshop, "RunCoolingTestAsync");
        Assert.Equal(0, questions);
        Assert.Contains("ce test ne peut rien mesurer", workshop.CoolingStatus, StringComparison.Ordinal);
        Assert.Contains("sur ce PC", workshop.CoolingStatus, StringComparison.Ordinal);
        Assert.True(workshop.IsIdle);

        // Pilote installé, mais droits manquants : la raison n'est pas l'absence du pilote, et le chemin est donné.
        rights = false;
        await Call(workshop, "RunCoolingTestAsync");
        Assert.Equal(0, questions);
        Assert.Contains("en ce moment", workshop.CoolingStatus, StringComparison.Ordinal);
        Assert.Contains("mode limité", workshop.CoolingStatus, StringComparison.Ordinal);
        Assert.Contains("Toutes les fonctionnalités", workshop.CoolingStatus, StringComparison.Ordinal);

        // Température lue : la question est posée.
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading() is var reading ? reading with { Snapshot = reading.Snapshot with { CpuTemperatureC = 45 } } : null!;
        await Call(workshop, "RunCoolingTestAsync");
        Assert.Equal(1, questions);
        Assert.Empty(workshop.CoolingStatus);

        // Question refusée : le résultat d'un test précédent reste dans la carte.
        typeof(WorkshopViewModel).GetProperty(nameof(workshop.CoolingStatus))!.SetValue(workshop, "Résultat d'avant");
        await Call(workshop, "RunCoolingTestAsync");
        Assert.Equal(2, questions);
        Assert.Equal("Résultat d'avant", workshop.CoolingStatus);
    });

    /// <summary>Pilote qui s'ouvre encore, première mesure lente : l'attente se compte après elle, et la question est posée.</summary>
    [Fact]
    public void The_cooling_test_waits_for_a_temperature_that_comes_late() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var readings = 0;
        bench.Fake.Answers["SampleSensorsAsync"] = _ =>
        {
            readings++;
            if (readings == 1)
            {
                Thread.Sleep(600);
            }

            var reading = Reading();
            return reading with
            {
                Snapshot = reading.Snapshot with { CpuTemperatureC = readings > 1 ? 45 : null },
                State = new(true, null, true, null, false, null),
            };
        };
        var questions = 0;
        using var workshop = new WorkshopViewModel((_, _) =>
        {
            questions++;
            return false;
        }, bench.Store) { Checkpoint = new MemoryCheckpoint(), CoolingWait = TimeSpan.FromMilliseconds(500) };

        await Call(workshop, "RunCoolingTestAsync");
        Assert.Equal(2, readings);
        Assert.Equal(1, questions);
        Assert.Empty(workshop.CoolingStatus);
    });

    /// <summary>Réussite, problème et test sans conclusion ont chacun leur dessin, même sans la couleur.</summary>
    [Fact]
    public void The_three_marks_have_different_shapes() => UiThread.Run(() =>
    {
        static string Shape(bool good, bool neutral)
        {
            var mark = new Maus.App.Controls.DoneMark { Good = good, Neutral = neutral };
            mark.Measure(new System.Windows.Size(34, 34));
            mark.Arrange(new System.Windows.Rect(0, 0, 34, 34));
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap(34, 34, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(mark);
            var pixels = new byte[34 * 34 * 4];
            image.CopyPixels(pixels, 34 * 4, 0);
            return string.Concat(Enumerable.Range(0, 34 * 34).Select(i => pixels[(i * 4) + 3] > 128 ? '#' : '.'));
        }

        var shapes = new[] { Shape(good: true, neutral: false), Shape(good: false, neutral: false), Shape(good: false, neutral: true) };
        Assert.Equal(3, shapes.Distinct().Count());
        Assert.All(shapes, s => Assert.Contains('#', s));
        return Task.CompletedTask;
    });

    /// <summary>Entre deux étapes du bilan complet : les boutons restent éteints, et les lecteurs attendent la fin.</summary>
    [Fact]
    public void Nothing_else_starts_between_two_steps_of_the_full_check() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        var reads = 0;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            GpuProvider = new FakeCards(), // jamais la vraie carte
            ReadDrives = () =>
            {
                Interlocked.Increment(ref reads);
                return [];
            },
        };
        void Series(bool value) => typeof(WorkshopViewModel).GetMethod("SetSeriesConfirmed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(workshop, [value]);

        Series(true);
        Assert.False(workshop.IsIdle);
        workshop.IsActive = true;
        workshop.Section = WorkshopViewModel.SectionTests;
        await Call(workshop, "RefreshActivityAsync");
        Assert.Equal(0, reads);

        Series(false);
        Assert.True(workshop.IsIdle);
        await Call(workshop, "RefreshActivityAsync");
        Assert.True(reads > 0);
    });

    /// <summary>Le diagnostic dit ce qu'il n'a pas pu mesurer, et ne nomme aucun programme d'après une liste d'avant lui.</summary>
    [Fact]
    public void A_diagnosis_with_failed_readings_says_so_and_does_not_reassure() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var calls = 0;
        bench.Fake.Answers["SampleSensorsAsync"] = _ => ++calls > 2 ? new TimeoutException("essai") : Reading();
        List<string> said = [];
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { DiagnosisStep = TimeSpan.FromMilliseconds(50), TestEnded = said.Add };

        await Call(workshop, "DiagnoseAsync");

        Assert.DoesNotContain(workshop.ProcessList.Causes, c => c.Title.Contains("Aucune surcharge", StringComparison.Ordinal));
        Assert.Contains("Mesures ratées", workshop.DiagnosisStatus, StringComparison.Ordinal);
        Assert.Contains("MAUS n'a pu mesurer que", workshop.DiagnosisStatus, StringComparison.Ordinal);

        // Le lecteur d'écran l'entend une seule fois, avec les causes et sans les seuils.
        var end = Assert.Single(said);
        Assert.StartsWith("Diagnostic terminé", end, StringComparison.Ordinal);
        Assert.Contains("MAUS n'a pu mesurer que", end, StringComparison.Ordinal);
        Assert.All(workshop.ProcessList.Causes, c => Assert.Contains(c.Title, end, StringComparison.Ordinal));
        Assert.DoesNotContain("Seuils de ce diagnostic", end, StringComparison.Ordinal);
    });

    /// <summary>Pendant la minute, ce que le dernier test a vu se lit déjà ; l'action à faire en premier vient avec les causes.</summary>
    [Fact]
    public void A_diagnosis_recalls_the_last_test_while_it_measures_then_gives_one_action() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        const long gigabyte = 1L << 30;
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading() is var reading
            ? reading with { Snapshot = reading.Snapshot with { MemoryUsedBytes = 95 * gigabyte, MemoryTotalBytes = 100 * gigabyte } } : null;
        Maus.Core.Workshop.RawProcess Program(int pid, string path) =>
            new(pid, Path.GetFileName(path), path, TimeSpan.FromSeconds(1), 2 * gigabyte, 2 * gigabyte, 0, Maus.Core.Workshop.ProcessRules.CurrentSessionId, new DateTime(2026, 1, 3));
        bench.Fake.Answers["ReadProcessesAsync"] = _ => new Maus.Core.Engine.Broker.ProcessReading([Program(21, @"D:\Essai\auto.exe"), Program(22, @"D:\Autre\ouvert.exe")], new Dictionary<int, double>());
        var space = TestBench.Finding("M11.free-space", FindingStatus.Warning);
        var seen = Maus.Core.Simple.SlowPcAnswer.From([new ModuleResult("M11", "Santé", [space], TimeSpan.Zero)], DateTimeOffset.Now);
        List<string> said = [];
        List<string> opened = [];
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            DiagnosisStep = TimeSpan.FromMilliseconds(30),
            TestEnded = said.Add,
            TestSeen = () => seen,
            OpenModuleFindings = opened.Add,
            ReadStartupPrograms = () => new([@"D:\Essai\auto.exe"], [], Complete: true),
        };
        Assert.False(workshop.HasTestSeen);

        var diagnosis = Call(workshop, "DiagnoseAsync");
        await Until(() => workshop.DiagnosisStatus.StartsWith("Mesure en cours", StringComparison.Ordinal));
        Assert.Contains("valeur lue", workshop.TestSeenText, StringComparison.Ordinal);
        Assert.StartsWith("Ce que le test a vu (test du ", workshop.TestSeenTitle, StringComparison.Ordinal);
        Assert.False(workshop.HasFirstStep);
        await diagnosis;

        // La mémoire, mesurée, passe avant la place libre ; rien d'autre à ouvrir : la liste est sur cette page.
        Assert.Contains("la mémoire vive est presque pleine", workshop.FirstStepText, StringComparison.Ordinal);
        Assert.False(workshop.HasFirstStepModule);
        Assert.Contains(workshop.FirstStepText, Assert.Single(said), StringComparison.Ordinal);
        var memory = Assert.Single(workshop.ProcessList.Causes);
        var parts = memory.Programs.Split(Environment.NewLine);
        Assert.Contains("auto.exe", parts[0], StringComparison.Ordinal);
        Assert.Contains("ouvert.exe", parts[1], StringComparison.Ordinal);
        memory.OpenStartup!.Execute(null);
        Assert.Equal(["M12"], opened);

        // Liste du démarrage illisible : la cause reste, sans ce détail. Sans surcharge, l'action vient du test. Sans test, l'écran le dit.
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        await Call(workshop, "DiagnoseAsync");
        Assert.StartsWith("Libérez de la place", workshop.FirstStepText, StringComparison.Ordinal);
        workshop.OpenFirstStepCommand!.Execute(null);
        Assert.Equal(["M12", "M11"], opened);
        workshop.ShowTestSeen(null);
        Assert.StartsWith("Pas encore de test", workshop.TestSeenText, StringComparison.Ordinal);
        Assert.False(workshop.HasTestSeenTitle);
    });

    /// <summary>Une première lecture en échec finit le diagnostic : la page le dit, et le bouton peut resservir.</summary>
    [Fact]
    public void A_diagnosis_whose_first_reading_fails_ends_and_says_so() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => new TimeoutException("essai");
        List<string> said = [];
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { DiagnosisStep = TimeSpan.FromMilliseconds(1), TestEnded = said.Add };
        var failures = 0;
        workshop.SampleFailed += (_, _) =>
        {
            if (++failures == 1)
            {
                throw new InvalidOperationException("lecture");
            }
        };

        await Call(workshop, "DiagnoseAsync");

        Assert.False(workshop.IsDiagnosing);
        Assert.StartsWith("Le diagnostic n'a pas pu aboutir", workshop.DiagnosisStatus, StringComparison.Ordinal);
        Assert.StartsWith("Le diagnostic n'a pas pu aboutir", Assert.Single(said), StringComparison.Ordinal);
    });

    /// <summary>À deux mesures par seconde, une minute compte 120 mesures : le début pèse autant que la fin.</summary>
    [Fact]
    public void A_diagnosis_judges_the_whole_minute_even_with_two_readings_per_second() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        double load = 0;
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading(load);
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { DiagnosisStep = TimeSpan.FromMilliseconds(100) };

        var diagnosis = Call(workshop, "DiagnoseAsync");
        await Until(() => workshop.DiagnosisStatus.StartsWith("Mesure en cours", StringComparison.Ordinal));
        for (var i = 0; i < 120; i++)
        {
            load = i < 30 ? 100 : 65;
            await Call(workshop, "SampleLiveAsync");
        }

        Assert.False(diagnosis.IsCompleted);
        await diagnosis;

        // 74 % en moyenne sur la minute ; 65 % sur les 90 dernières mesures, celles que garde l'historique affiché.
        Assert.Equal(90, workshop.Live.Samples.Count);
        Assert.Contains(workshop.ProcessList.Causes, c => c.Title.StartsWith("Le processeur est très occupé", StringComparison.Ordinal));
    });

    /// <summary>Un programme qui occupe un cœur pendant toute la mesure est nommé, d'après tous les relevés et pas le dernier seulement.</summary>
    [Fact]
    public void A_diagnosis_names_a_program_that_never_leaves_its_core() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var ended = false;
        bench.Fake.Answers["ReadProcessesAsync"] = _ => new Maus.Core.Engine.Broker.ProcessReading(
            ended ? [] : [new(21, "bloque.exe", @"D:\Essai\bloque.exe", clock.Elapsed * 3, 1 << 20, 1 << 20, 0, Maus.Core.Workshop.ProcessRules.CurrentSessionId, new DateTime(2026, 1, 3))],
            new Dictionary<int, double>());
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { DiagnosisStep = TimeSpan.FromMilliseconds(50) };

        var diagnosis = Call(workshop, "DiagnoseAsync");
        await Until(() => workshop.DiagnosisStatus.StartsWith("Mesure en cours", StringComparison.Ordinal));
        for (var i = 0; i < 30; i++)
        {
            await Task.Delay(20);
            await Call(workshop, "SampleProcessesAsync");
        }

        ended = true;
        await Call(workshop, "SampleProcessesAsync");
        Assert.False(diagnosis.IsCompleted);
        await diagnosis;

        var cause = Assert.Single(workshop.ProcessList.Causes);
        Assert.Equal("Un programme occupe le processeur presque sans arrêt : bloque.exe", cause.Title);
        Assert.False(cause.HasModule);
        Assert.False(workshop.HasFirstStep);
    });

    private static System.Windows.Threading.DispatcherTimer Timer(WorkshopViewModel workshop, string field) =>
        (System.Windows.Threading.DispatcherTimer)typeof(WorkshopViewModel).GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(workshop)!;

    /// <summary>Une lecture ratée de la liste des processus n'arrête pas les suivantes, et son message part avec la première qui réussit.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_failed_process_list_is_read_again(bool diagnosing) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["ReadProcessesAsync"] = _ => new TimeoutException("essai");
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store);
        var timer = Timer(workshop, "_processTimer");
        typeof(WorkshopViewModel).GetProperty(nameof(workshop.IsDiagnosing))!.SetValue(workshop, diagnosing);

        timer.Start();
        await Call(workshop, "SampleProcessesAsync");
        Assert.True(timer.IsEnabled);
        Assert.StartsWith("La liste des processus n'a pas pu être lue", workshop.DiagnosisStatus, StringComparison.Ordinal);

        bench.Fake.Answers["ReadProcessesAsync"] = _ => new Maus.Core.Engine.Broker.ProcessReading([], new Dictionary<int, double>());
        await Call(workshop, "SampleProcessesAsync");
        Assert.Empty(workshop.DiagnosisStatus);

        // Un autre message, écrit entre l'échec et la réussite, reste.
        bench.Fake.Answers["ReadProcessesAsync"] = _ => new TimeoutException("essai");
        await Call(workshop, "SampleProcessesAsync");
        typeof(WorkshopViewModel).GetProperty(nameof(workshop.DiagnosisStatus))!.SetValue(workshop, "« jeu.exe » a été arrêté.");
        bench.Fake.Answers["ReadProcessesAsync"] = _ => new Maus.Core.Engine.Broker.ProcessReading([], new Dictionary<int, double>());
        await Call(workshop, "SampleProcessesAsync");
        Assert.Equal("« jeu.exe » a été arrêté.", workshop.DiagnosisStatus);

        // Déjà à l'écran avant l'échec, il revient avec la lecture réussie, même après plusieurs échecs de suite.
        for (var failure = 0; failure < 3; failure++)
        {
            var error = failure < 2 ? "essai" : "autre essai";
            bench.Fake.Answers["ReadProcessesAsync"] = _ => new TimeoutException(error);
            await Call(workshop, "SampleProcessesAsync");
            Assert.StartsWith("La liste des processus n'a pas pu être lue", workshop.DiagnosisStatus, StringComparison.Ordinal);
        }

        bench.Fake.Answers["ReadProcessesAsync"] = _ => new Maus.Core.Engine.Broker.ProcessReading([], new Dictionary<int, double>());
        await Call(workshop, "SampleProcessesAsync");
        Assert.Equal("« jeu.exe » a été arrêté.", workshop.DiagnosisStatus);
    });

    /// <summary>La page « En direct » seule : une mesure ratée efface les valeurs, qui reviennent d'elles-mêmes à la suivante.</summary>
    [Fact]
    public void The_live_page_clears_its_values_when_a_reading_fails_and_tries_again() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var broken = false;
        bench.Fake.Answers["SampleSensorsAsync"] = _ => broken
            ? new TimeoutException("essai")
            : Reading() is var reading ? reading with
            {
                Snapshot = reading.Snapshot with
                {
                    CpuTemperatureC = 60,
                    CpuTjMaxC = 100,
                    Readings = [new("Processeur", Maus.Core.Workshop.ReadingGroup.Cpu, "CPU Package", Maus.Core.Workshop.ReadingKind.Temperature, 60)],
                },
            } : null;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Section = WorkshopViewModel.SectionLive };
        workshop.IsActive = true;
        await Until(() => workshop.Live.HasReadings);
        Assert.Equal("60 °C", workshop.Live.CpuTemperature.Value);
        Assert.True(workshop.Live.CpuTemperature.HasGauge);

        broken = true;
        await Until(() => workshop.Live.Alarms.Any(a => a.Contains("MAUS réessaie", StringComparison.Ordinal)));
        Assert.All(workshop.Live.Metrics, m => Assert.Equal(("—", string.Empty, false), (m.Value, m.Detail, m.HasGauge)));
        Assert.False(workshop.Live.HasReadings);
        Assert.False(workshop.Live.HasSensorAlarms);
        Assert.NotEmpty(workshop.Live.Samples);
        Assert.True(Timer(workshop, "_liveTimer").IsEnabled);

        broken = false;
        await Until(() => workshop.Live.CpuTemperature.Value == "60 °C");
        Assert.True(workshop.Live.HasReadings);
        Assert.Empty(workshop.Live.Alarms);
    });

    [Fact]
    public void A_minimized_window_only_stops_the_measures_of_the_pages() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        bench.Fake.Answers["ReadProcessesAsync"] = _ => new Maus.Core.Engine.Broker.ProcessReading([], new Dictionary<int, double>());
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Section = WorkshopViewModel.SectionLive };
        var (live, processes) = (Timer(workshop, "_liveTimer"), Timer(workshop, "_processTimer"));
        workshop.IsActive = true;
        Assert.True(live.IsEnabled);

        workshop.IsWindowMinimized = true;
        Assert.False(live.IsEnabled);

        // La fenêtre de surveillance et un relevé continuent.
        workshop.IsMonitorOpen = true;
        Assert.True(live.IsEnabled);
        workshop.IsMonitorOpen = false;
        Assert.False(live.IsEnabled);
        workshop.StartSessionCommand.Execute(null);
        await Until(() => workshop.IsRecording);
        Assert.True(live.IsEnabled);
        workshop.StopSessionCommand.Execute(null);
        await Until(() => !workshop.IsRecording);
        Assert.False(live.IsEnabled);

        workshop.IsWindowMinimized = false;
        Assert.True(live.IsEnabled);

        workshop.Section = WorkshopViewModel.SectionProcesses;
        Assert.True(processes.IsEnabled);
        workshop.IsWindowMinimized = true;
        Assert.False(processes.IsEnabled);

        // Un diagnostic lit les deux.
        typeof(WorkshopViewModel).GetProperty(nameof(workshop.IsDiagnosing))!.SetValue(workshop, true);
        await Call(workshop, "RefreshActivityAsync");
        Assert.True(live.IsEnabled && processes.IsEnabled);
    });

    /// <summary>La première mesure peut durer : ce qui change pendant ce temps décide de la suite, pas ce qui était affiché avant elle.</summary>
    [Theory]
    [InlineData("ouverte", true)]
    [InlineData("quittée", false)]
    [InlineData("réduite", false)]
    [InlineData("autre page", false)]
    public void The_process_page_follows_what_is_shown_after_a_slow_first_measure(string change, bool expected) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var first = new TaskCompletionSource<Maus.Core.Engine.Broker.SensorReading>(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Fake.Answers["SampleSensorsAsync"] = _ => first.Task;
        bench.Fake.Answers["ReadProcessesAsync"] = _ => new Maus.Core.Engine.Broker.ProcessReading([], new Dictionary<int, double>());
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Section = WorkshopViewModel.SectionLive };
        var processes = Timer(workshop, "_processTimer");
        if (expected)
        {
            workshop.IsMonitorOpen = true;
        }
        else
        {
            workshop.IsActive = true;
        }

        await Until(() => bench.Fake.Calls.Contains("SampleSensorsAsync"));
        workshop.Section = WorkshopViewModel.SectionProcesses;
        workshop.IsActive = true;
        Assert.True(processes.IsEnabled);
        switch (change)
        {
            case "quittée":
                workshop.IsActive = false;
                break;
            case "réduite":
                workshop.IsWindowMinimized = true;
                break;
            case "autre page":
                workshop.Section = WorkshopViewModel.SectionLive;
                break;
        }

        Assert.Equal(expected, processes.IsEnabled);
        Assert.Empty(workshop.Live.Samples);

        first.SetResult(Reading());
        await Until(() => workshop.Live.Samples.Count > 0);
        Assert.Equal(expected, processes.IsEnabled);
    });

    /// <summary>Une fiche qui n'a pas pu être lue se relit en revenant sur sa page, pas chaque fois que la fenêtre est réduite ou rouverte.</summary>
    [Fact]
    public void Minimizing_the_window_does_not_read_a_failed_page_again() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["ReadInventoryAsync"] = _ => new TimeoutException("essai");
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Section = WorkshopViewModel.SectionPc };
        int Reads() => bench.Fake.Calls.Count(c => c == "ReadInventoryAsync");
        workshop.IsActive = true;
        await Until(() => workshop.InventoryStatus.StartsWith("La lecture du matériel a échoué", StringComparison.Ordinal));
        Assert.Equal(1, Reads());

        workshop.IsWindowMinimized = true;
        workshop.IsWindowMinimized = false;
        Assert.Equal(1, Reads());

        workshop.IsActive = false;
        workshop.IsActive = true;
        Assert.Equal(2, Reads());
    });

    /// <summary>L'arrêt de sécurité d'un test ne dépend pas de la fenêtre affichée : réduite, MAUS mesure encore et arrête la charge.</summary>
    [Fact]
    public void A_test_still_stops_on_heat_when_the_window_is_minimized() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var hot = false;
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading() is var reading
            ? reading with { Snapshot = reading.Snapshot with { CpuTemperatureC = hot ? 110 : 50, CpuTjMaxC = 100 } }
            : null;
        string? reason = null;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ScoreHistory = new Maus.Core.Workshop.BenchmarkHistory(Path.Combine(bench.Folder, "scores.json")),
            ReadHardwareErrors = _ => new(0, 0),
            RunCpuLoad = async (_, _, abort, cancellation) =>
            {
                hot = true;
                while ((reason = abort!()) is null)
                {
                    await Task.Delay(10, cancellation);
                }

                return new(8, TimeSpan.FromSeconds(3), 10, 0, true, reason);
            },
        };
        workshop.IsWindowMinimized = true;

        workshop.StartCpuTestCommand.Execute(null);
        await Until(() => workshop.IsTesting);
        await Until(() => reason is not null && !workshop.IsTesting);

        Assert.True(workshop.IsWindowMinimized);
        Assert.Contains("110 °C", reason, StringComparison.Ordinal);
        Assert.StartsWith("Test interrompu", workshop.CpuStatus, StringComparison.Ordinal);
        Assert.False(Timer(workshop, "_liveTimer").IsEnabled);
    });

    [Fact]
    public void A_benchmark_a_space_scan_and_a_latency_measure_wait_for_each_other() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { ReadDrives = () => [], Checkpoint = new MemoryCheckpoint() };
        workshop.Stop(); // aucune mesure du vrai PC pendant ce test
        workshop.Drive = new TestOption<string>("X:", @"X:\");
        async Task During(string property, Func<Task> check)
        {
            typeof(WorkshopViewModel).GetProperty(property)!.SetValue(workshop, true);
            await check();
            typeof(WorkshopViewModel).GetProperty(property)!.SetValue(workshop, false);
        }

        // La mesure de latence n'a pas de bouton d'arrêt : sa phrase n'en parle pas.
        foreach (var (busy, refusal) in new[]
        {
            (nameof(workshop.IsScanning), "Une analyse ou une mesure est en cours et fausserait le score : attendez sa fin ou arrêtez-la."),
            (nameof(workshop.IsLatencyRunning), "Une mesure de latence est en cours et fausserait le score : attendez sa fin."),
        })
        {
            typeof(WorkshopViewModel).GetProperty(nameof(workshop.BenchmarkStatus))!.SetValue(workshop, string.Empty);
            await During(busy, async () =>
            {
                await Call(workshop, "RunBenchmarkAsync");
                Assert.Equal(refusal, workshop.BenchmarkStatus);
                Assert.False(workshop.IsBenchmarkRunning);
            });
        }

        foreach (var busy in new[] { nameof(workshop.IsBenchmarkRunning), nameof(workshop.IsTesting) })
        {
            typeof(WorkshopViewModel).GetProperty(nameof(workshop.ScanStatus))!.SetValue(workshop, string.Empty);
            typeof(WorkshopViewModel).GetProperty(nameof(workshop.LatencyStatus))!.SetValue(workshop, string.Empty);
            await During(busy, async () =>
            {
                await Call(workshop, "ScanAsync");
                Assert.Equal("Un test, un benchmark ou une mesure est en cours : attendez la fin, ou arrêtez le test.", workshop.ScanStatus);
                await Call(workshop, "RunLatencyAsync");
                Assert.Equal("Un test, un benchmark ou une mesure est en cours : attendez la fin, ou arrêtez le test.", workshop.LatencyStatus);
            });
        }

        // La mesure de latence retient aussi les tests : leur charge la fausserait. Leurs boutons deviennent gris, et le redeviennent actifs.
        var told = new List<bool>();
        workshop.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(workshop.IsIdle))
            {
                told.Add(workshop.IsIdle);
            }
        };
        Assert.True(workshop.IsIdle);
        await During(nameof(workshop.IsLatencyRunning), async () =>
        {
            Assert.False(workshop.IsIdle);
            await Call(workshop, "RunVramTestAsync");
            await Call(workshop, "RunRamTestAsync");
            Assert.False(workshop.IsTesting);
            await Call(workshop, "ScanAsync");
            Assert.Equal("Un test, un benchmark ou une mesure est en cours : attendez la fin, ou arrêtez le test.", workshop.ScanStatus);
        });
        Assert.Equal([false, true], told);

        Assert.DoesNotContain(bench.Fake.Calls, c => c is "RunBenchmarkAsync" or "ScanSpaceAsync" or "MeasureLatencyAsync");
    });

    /// <summary>La fenêtre de PawnIO qui ne s'ouvre pas dit pourquoi, au lieu d'une ligne effacée par la mesure suivante.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_pawnio_window_that_does_not_open_says_why(bool install) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        List<string> told = [];
        List<bool> asked = [];
        var opens = false;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            OpenPawnIoConsole = wanted =>
            {
                asked.Add(wanted);
                return opens ? new(true) : new(false, "winget est absent.");
            },
            TellPawnIoRefusal = told.Add,
        };

        await Call(workshop, "RunPawnIoConsoleAsync", install);
        Assert.Equal(["winget est absent."], told);

        opens = true;
        await Call(workshop, "RunPawnIoConsoleAsync", install);
        Assert.Single(told);
        Assert.Equal([install, install], asked);
    });

    [Fact]
    public void The_sheet_of_a_process_gives_the_total_of_its_program() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var start = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc);
        Maus.Core.Workshop.RawProcess Raw(int pid, string name, long megabytes) => new(pid, name, @"C:\Outils\" + name, TimeSpan.Zero, 0, megabytes << 20, 0, 1, start);
        bench.Fake.Answers["ReadProcessesAsync"] = _ => new Maus.Core.Engine.Broker.ProcessReading(
            [Raw(1, "a.exe", 300), Raw(2, "a.exe", 200), Raw(3, "b.exe", 100), Raw(4, "svchost.exe", 50), Raw(5, "svchost.exe", 40)], new Dictionary<int, double>());
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store);
        await Call(workshop, "SampleProcessesAsync");
        string Total(int pid)
        {
            workshop.SelectedProcess = workshop.ProcessList.Rows.Single(r => r.Pid == pid);
            Assert.Equal(workshop.SelectedProcessTotal.Length > 0, workshop.HasSelectedProcessTotal);
            return workshop.SelectedProcessTotal;
        }

        Assert.StartsWith("2 processus", Total(2), StringComparison.Ordinal);
        Assert.Contains("mémoire : 500", Total(1), StringComparison.Ordinal);
        Assert.Empty(Total(3));
        Assert.Empty(Total(4));
    });

    /// <summary>Un « svchost.exe » choisi donne ses services ; une lecture ratée, un autre programme ou un numéro repris ne montrent rien.</summary>
    [Fact]
    public void The_sheet_of_a_service_host_names_its_services() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var start = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc);
        var host = Path.Combine(Maus.Core.Workshop.SystemFolders.Current.Windows, "System32", "svchost.exe");
        List<Maus.Core.Workshop.RawProcess> list = [new(4, "svchost.exe", host, TimeSpan.Zero, 0, 0, 0, 0, start), new(5, "a.exe", @"C:\Outils\a.exe", TimeSpan.Zero, 0, 0, 0, 1, start)];
        bench.Fake.Answers["ReadProcessesAsync"] = _ => new Maus.Core.Engine.Broker.ProcessReading([.. list], new Dictionary<int, double>());
        var reads = 0;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            ReadHostedServices = () =>
            {
                Interlocked.Increment(ref reads);
                return new Dictionary<int, Maus.Core.Workshop.HostedServices> { [4] = new(start, ["Service d'essai"]) };
            },
        };
        await Call(workshop, "SampleProcessesAsync");
        workshop.SelectedProcess = workshop.ProcessList.Rows.Single(r => r.Pid == 5);
        Assert.Equal((string.Empty, 0), (workshop.SelectedProcessServices, reads));

        workshop.SelectedProcess = workshop.ProcessList.Rows.Single(r => r.Pid == 4);
        await Until(() => workshop.SelectedProcessServices.Length > 0);
        Assert.Equal(TestBench.Shown("Service : Service d'essai"), TestBench.Shown(workshop.SelectedProcessServices));

        // La liste relue garde la ligne sans interroger Windows de nouveau.
        await Call(workshop, "SampleProcessesAsync");
        Assert.NotEmpty(workshop.SelectedProcessServices);
        Assert.Equal(1, reads);

        // Le numéro est repris par un autre processus : la ligne ne passe pas au nouveau.
        list[0] = list[0] with { StartTime = start.AddMinutes(5) };
        await Call(workshop, "SampleProcessesAsync");
        workshop.SelectedProcess = workshop.ProcessList.Rows.Single(r => r.Pid == 4);
        Assert.Empty(workshop.SelectedProcessServices);
    });

    [Fact]
    public void Services_that_cannot_be_read_leave_the_sheet_as_it_was() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["ReadProcessesAsync"] = _ => new Maus.Core.Engine.Broker.ProcessReading(
            [new(4, "svchost.exe", null, null, 0, 0, null, 0, null)], new Dictionary<int, double>());
        var reads = 0;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            ReadHostedServices = () =>
            {
                Interlocked.Increment(ref reads);
                throw new InvalidOperationException("essai");
            },
        };
        await Call(workshop, "SampleProcessesAsync");
        workshop.SelectedProcess = workshop.ProcessList.Rows.Single();

        await Until(() => reads == 1);
        await Task.Delay(30);
        Assert.Empty(workshop.SelectedProcessServices);
        Assert.Contains("Hôte de services", workshop.SelectedProcess.What, StringComparison.Ordinal);
    });

    [Fact]
    public void The_cooling_test_gives_no_green_mark_on_errors_or_at_the_limit()
    {
        var cpu = new Maus.Core.Workshop.CpuTestResult(8, TimeSpan.FromMinutes(5), 1000, 0, false, null);
        var at = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        Maus.Core.Follow.HealthLogEntry Before(string? load, bool? limit) => new(at) { Cooling = new(30, 40, 70, 20, Load: load, AtLimit: limit) };
        var comparable = Before(Maus.Core.Follow.HealthLogCooling.AutomaticLoad, false);

        var (good, goodText) = WorkshopViewModel.CoolingVerdict(new(40, 70, 20), cpu, 95, comparable, new(0, 0));
        Assert.Equal(TestOutcome.Good, good);
        Assert.Contains("La dernière fois", goodText, StringComparison.Ordinal);
        Assert.DoesNotContain("ne connaît pas la limite", goodText, StringComparison.Ordinal);

        var (errors, errorsText) = WorkshopViewModel.CoolingVerdict(new(40, 70, 20), cpu with { Errors = 3 }, 95, comparable, new(0, 0));
        Assert.Equal(TestOutcome.Problem, errors);
        Assert.Contains("3 erreur(s) de calcul", errorsText, StringComparison.Ordinal);

        var (limit, limitText) = WorkshopViewModel.CoolingVerdict(new(50, 94, 20), cpu, 95, comparable, new(0, 0));
        Assert.Equal(TestOutcome.Incomplete, limit);
        Assert.Contains("94 °C sur 95 °C", limitText, StringComparison.Ordinal);
        Assert.DoesNotContain("La dernière fois", limitText, StringComparison.Ordinal);

        // Test d'avant à la limite, ou noté sans ce détail : pas de comparaison, et c'est dit.
        foreach (var before in new[] { Before(Maus.Core.Follow.HealthLogCooling.AutomaticLoad, true), Before(null, null) })
        {
            var (outcome, text) = WorkshopViewModel.CoolingVerdict(new(40, 70, 20), cpu, 95, before, new(0, 0));
            Assert.Equal(TestOutcome.Good, outcome);
            Assert.DoesNotContain("La dernière fois", text, StringComparison.Ordinal);
            Assert.Contains("ne se compare pas à celui-ci", text, StringComparison.Ordinal);
        }

        // Limite inconnue au test d'avant, connue depuis : son pic est jugé avec elle.
        Maus.Core.Follow.HealthLogEntry Unjudged(double peak) => new(at) { Cooling = new(peak - 50, 50, peak, 20, Load: Maus.Core.Follow.HealthLogCooling.AutomaticLoad) };
        Assert.Contains("ne se compare pas à celui-ci", WorkshopViewModel.CoolingVerdict(new(40, 88, 20), cpu, 95, Unjudged(95), new(0, 0)).Text, StringComparison.Ordinal);
        Assert.Contains("La dernière fois", WorkshopViewModel.CoolingVerdict(new(40, 88, 20), cpu, 95, Unjudged(80), new(0, 0)).Text, StringComparison.Ordinal);

        // Limite inconnue : le dire.
        Assert.Contains("ne connaît pas la limite", WorkshopViewModel.CoolingVerdict(new(40, 95, null), cpu, null, null, new(0, 0)).Text, StringComparison.Ordinal);
    }

    /// <summary>« Pas revenu au calme » demande une température lue jusqu'au bout ; sinon la durée est inconnue, et le verdict ne change pas.</summary>
    [Fact]
    public void The_cooling_test_does_not_judge_a_return_to_calm_it_could_not_read()
    {
        var cpu = new Maus.Core.Workshop.CpuTestResult(8, TimeSpan.FromMinutes(5), 1000, 0, false, null);

        var (outcome, unread) = WorkshopViewModel.CoolingVerdict(new(40, 70, null), cpu, 95, null, new(0, 0), calmRead: false);
        Assert.Equal(TestOutcome.Good, outcome);
        Assert.Contains("n'a plus été lue pendant le retour au calme", unread, StringComparison.Ordinal);
        Assert.DoesNotContain("Pas revenu au calme", unread, StringComparison.Ordinal);

        var (_, read) = WorkshopViewModel.CoolingVerdict(new(40, 70, null), cpu, 95, null, new(0, 0), calmRead: true);
        Assert.Contains("Pas revenu au calme en 2 minutes.", read, StringComparison.Ordinal);
        Assert.DoesNotContain("n'a plus été lue", read, StringComparison.Ordinal);

        // Déjà revenu au calme : la suite n'a pas à être lue.
        Assert.Contains("Revenu au calme en 20 s.", WorkshopViewModel.CoolingVerdict(new(40, 70, 20), cpu, 95, null, new(0, 0), calmRead: false).Text, StringComparison.Ordinal);
    }

    /// <summary>Une mesure ancienne ne compte pas comme la température du retour au calme.</summary>
    [Theory]
    [InlineData(0, "Pas revenu au calme en 2 minutes.")]
    [InlineData(60, "n'a plus été lue pendant le retour au calme")]
    public void The_cooling_test_ignores_an_old_reading_after_the_load(int age, string expected) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var degrees = 45;
        var stopped = false;
        bench.Fake.Answers["SampleSensorsAsync"] = _ => stopped ? new TimeoutException("essai")
            : Reading() is var reading ? reading with { Snapshot = reading.Snapshot with { At = DateTimeOffset.Now.AddSeconds(-age), CpuTemperatureC = degrees } } : null!;
        WorkshopViewModel? shown = null;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            CoolingRest = TimeSpan.FromMilliseconds(500),
            CoolingCalm = TimeSpan.FromSeconds(3),
            ReadHardwareErrors = _ => new(0, 0),
            RunCpuLoad = async (options, _, _, _) =>
            {
                // La charge fait monter la température, puis les mesures s'arrêtent.
                degrees = 80;
                await UntilRead(shown!, 80);
                stopped = true;
                return new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 100, 0, false, null);
            },
        };
        shown = workshop;

        await Call(workshop, "RunCoolingTestAsync");
        Assert.Contains("pic à 80 °C", workshop.CoolingStatus, StringComparison.Ordinal);
        Assert.Contains(expected, workshop.CoolingStatus, StringComparison.Ordinal);
    });

    /// <summary>Mesure jusqu'à lire cette température : une mesure demandée pendant une autre ne compte pas.</summary>
    private static async Task UntilRead(WorkshopViewModel workshop, double degrees)
    {
        do
        {
            await Task.Delay(50);
            await Call(workshop, "SampleLiveAsync");
        }
        while (workshop.Live.Samples.LastOrDefault()?.CpuTemperatureC != degrees);
    }

    /// <summary>Lecture coupée cinq secondes, puis reprise au calme : la durée n'est donnée que si la coupure est plus courte que la limite.</summary>
    [Theory]
    [InlineData(15, "Revenu au calme en")]
    [InlineData(3, "n'a plus été lue pendant le retour au calme")]
    public void The_cooling_test_gives_no_duration_when_the_calm_is_found_after_a_gap(int grace, string expected) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var degrees = 45;
        var stopped = false;
        var back = long.MaxValue;
        bench.Fake.Answers["SampleSensorsAsync"] = _ => stopped && DateTime.UtcNow.Ticks < Volatile.Read(ref back) ? new TimeoutException("essai")
            : Reading() is var reading ? reading with { Snapshot = reading.Snapshot with { At = DateTimeOffset.Now, CpuTemperatureC = degrees } } : null!;
        WorkshopViewModel? shown = null;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            CoolingRest = TimeSpan.FromMilliseconds(500),
            CoolingCalm = TimeSpan.FromSeconds(30),
            CoolingGrace = TimeSpan.FromSeconds(grace),
            ReadHardwareErrors = _ => new(0, 0),
            RunCpuLoad = async (options, _, _, _) =>
            {
                degrees = 80;
                await UntilRead(shown!, 80);
                stopped = true;
                return new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 100, 0, false, null);
            },
        };
        shown = workshop;
        workshop.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(workshop.CoolingStatus) && workshop.CoolingStatus == "Retour au calme…")
            {
                degrees = 45;
                Volatile.Write(ref back, DateTime.UtcNow.AddSeconds(5).Ticks);
            }
        };

        await Call(workshop, "RunCoolingTestAsync");
        Assert.Contains("pic à 80 °C", workshop.CoolingStatus, StringComparison.Ordinal);
        Assert.Contains(expected, workshop.CoolingStatus, StringComparison.Ordinal);
        Assert.Equal(grace == 15, workshop.CoolingStatus.Contains("Revenu au calme en", StringComparison.Ordinal));
        Assert.DoesNotContain("Pas revenu au calme", workshop.CoolingStatus, StringComparison.Ordinal);
    });

    [Fact]
    public void The_cooling_test_counts_the_hardware_errors_noted_by_windows()
    {
        var cpu = new Maus.Core.Workshop.CpuTestResult(8, TimeSpan.FromMinutes(5), 1000, 0, false, null);
        (TestOutcome Outcome, string Text) Verdict(Maus.Core.Workshop.WheaCount? count, double peak = 70, int errors = 0) =>
            WorkshopViewModel.CoolingVerdict(new(40, peak, 20), cpu with { Errors = errors }, 95, null, count);

        Assert.Equal(TestOutcome.Good, Verdict(new(0, 0)).Outcome);

        var (processor, processorText) = Verdict(new(2, 0));
        Assert.Equal(TestOutcome.Problem, processor);
        Assert.Contains("le processeur est à la limite", processorText, StringComparison.Ordinal);
        Assert.Contains("réglages d'origine du BIOS", processorText, StringComparison.Ordinal);
        Assert.Contains("pic à 70 °C", processorText, StringComparison.Ordinal);

        var (memory, memoryText) = Verdict(new(1, 0, Memory: 1));
        Assert.Equal(TestOutcome.Problem, memory);
        Assert.Contains("1 erreur(s) de la mémoire vive", memoryText, StringComparison.Ordinal);
        Assert.DoesNotContain("processeur", memoryText, StringComparison.Ordinal);

        var (link, linkText) = Verdict(new(0, 1), peak: 94);
        Assert.Equal(TestOutcome.Problem, link);
        Assert.Contains("liaison PCI Express", linkText, StringComparison.Ordinal);

        // Journal illisible : ni coche verte ni fausse alerte, et la mesure reste affichée, même à la limite de température.
        foreach (var peak in new[] { 70.0, 94.0 })
        {
            var (unread, unreadText) = Verdict(null, peak);
            Assert.Equal(TestOutcome.Incomplete, unread);
            Assert.Contains("n'a pas pu être lu", unreadText, StringComparison.Ordinal);
            Assert.StartsWith("Au repos", unreadText, StringComparison.Ordinal);
        }

        var (both, bothText) = Verdict(new(1, 0), errors: 3);
        Assert.Equal(TestOutcome.Problem, both);
        Assert.StartsWith("INSTABLE", bothText, StringComparison.Ordinal);
        Assert.Contains("1 erreur(s) matérielle(s) WHEA", bothText, StringComparison.Ordinal);
    }

    /// <summary>Le journal est lu une seule fois par test, depuis son début, et l'erreur n'est annoncée qu'une fois.</summary>
    [Fact]
    public void The_cooling_test_reads_the_hardware_log_once() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading() is var reading ? reading with { Snapshot = reading.Snapshot with { CpuTemperatureC = 45 } } : null!;
        Maus.Core.Workshop.WheaCount? hardware = new(1, 0);
        var reads = 0;
        var aborted = true;
        var loadStarted = DateTimeOffset.MaxValue;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            CoolingRest = TimeSpan.FromMilliseconds(500),
            ReadHardwareErrors = since =>
            {
                Assert.True(since <= loadStarted);
                reads++;
                return hardware;
            },
            RunCpuLoad = (options, progress, _, _) =>
            {
                loadStarted = DateTimeOffset.Now;
                progress!.Report(new(options.Duration, 10, 0));
                return Task.FromResult(new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 100, 0, aborted, aborted ? "essai" : null));
            },
        };

        // Arrêté : l'erreur notée par Windows reste annoncée.
        await Call(workshop, "RunCoolingTestAsync");
        Assert.Equal(1, reads);
        Assert.StartsWith("Test interrompu : essai", workshop.CoolingStatus, StringComparison.Ordinal);
        Assert.Equal(2, workshop.CoolingStatus.Split("erreur(s) matérielle(s) WHEA").Length);
        Assert.False(workshop.OutcomeGood);
        Assert.False(workshop.OutcomeNeutral);

        // Charge finie sans température lue : pas de résultat, mais l'erreur est un problème.
        aborted = false;
        await Call(workshop, "RunCoolingTestAsync");
        Assert.Equal(2, reads);
        Assert.Equal(2, workshop.CoolingStatus.Split("erreur(s) matérielle(s) WHEA").Length);
        Assert.EndsWith("pas de résultat.", workshop.CoolingStatus, StringComparison.Ordinal);
        Assert.False(workshop.OutcomeNeutral);

        hardware = new(0, 0);
        await Call(workshop, "RunCoolingTestAsync");
        Assert.Equal("MAUS n'a pas pu lire la température pendant la charge : pas de résultat.", workshop.CoolingStatus);
        Assert.True(workshop.OutcomeNeutral);

        // L'avancée se voit dans l'anneau du haut, pas dans la barre du test du processeur, qui n'a pas eu lieu.
        await Until(() => workshop.ActiveProgress == 100);
        Assert.Equal(0, workshop.CpuProgress);
    });

    [Fact]
    public void Drives_are_read_again_at_each_visit_and_the_chosen_one_stays() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var free = 10L << 30;
        var networkAsked = false;
        var drives = new List<WorkshopViewModel.DriveProbe>
        {
            new(@"C:\", DriveType.Fixed, () => (free, 100L << 30)),
            new(@"N:\", DriveType.Network, () =>
            {
                networkAsked = true;
                return null;
            }),
            new(@"X:\", DriveType.Removable, () => throw new IOException("ne répond pas")),
        };
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { ReadDrives = () => [.. drives] };

        workshop.Section = WorkshopViewModel.SectionStorage;
        workshop.IsActive = true;
        await Until(() => workshop.Drives.Count == 1);

        // Un disque externe et une clé sont branchés, la place libre a changé : la visite suivante les montre.
        workshop.IsActive = false;
        free = 5L << 30;
        drives.Insert(0, new(@"A:\", DriveType.Fixed, () => (1L << 30, 2L << 30)));
        drives.Add(new(@"U:\", DriveType.Removable, () => (1L << 30, 2L << 30)));
        workshop.IsActive = true;
        await Until(() => workshop.Drives.Count == 2);

        Assert.Equal(@"C:\", workshop.Drive?.Value);
        Assert.Contains("5 Go", workshop.Drive?.Label, StringComparison.Ordinal);
        Assert.Equal([@"U:\"], workshop.RemovableDrives.Select(d => d.Value));
        Assert.Equal(@"U:\", workshop.RemovableDrive?.Value);
        Assert.False(networkAsked);
    });

    [Fact]
    public void A_usb_stick_removed_before_the_test_is_said_without_any_question() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var questions = 0;
        var absent = Enumerable.Range('D', 'Z' - 'D' + 1).Select(c => (char)c + @":\").First(root => !DriveInfo.GetDrives().Any(d => d.Name == root));
        var drives = new List<WorkshopViewModel.DriveProbe>();
        using var workshop = new WorkshopViewModel((_, _) =>
        {
            questions++;
            return false;
        }, bench.Store)
        { ReadDrives = () => [.. drives] };

        workshop.StartUsbCommand.Execute(null);
        await Until(() => workshop.UsbStatus.Length > 0 && workshop.IsIdle);
        Assert.StartsWith("Branchez une clé USB", workshop.UsbStatus, StringComparison.Ordinal);

        // Branchée depuis, mais plus là quand MAUS lit sa place.
        drives.Add(new(absent, DriveType.Removable, () => (1L << 30, 2L << 30)));
        workshop.StartUsbCommand.Execute(null);
        await Until(() => workshop.UsbStatus.StartsWith("Ce support ne répond plus", StringComparison.Ordinal) && workshop.IsIdle);
        Assert.Equal(absent, workshop.RemovableDrive?.Value);

        // Une autre clé à la place : elle n'est pas testée sans un nouveau clic.
        drives[0] = new(Path.GetPathRoot(Path.GetTempPath())!, DriveType.Removable, () => (1L << 30, 2L << 30));
        workshop.StartUsbCommand.Execute(null);
        await Until(() => workshop.RemovableDrive?.Value != absent && workshop.IsIdle);
        Assert.StartsWith("Ce support ne répond plus", workshop.UsbStatus, StringComparison.Ordinal);
        Assert.Equal(0, questions);
    });

    [Fact]
    public void The_usb_test_never_promises_that_existing_files_are_safe_and_asks_about_them()
    {
        var (emptyTitle, empty) = WorkshopViewModel.UsbConfirmation(@"E:\", 1L << 30, 1L << 30, existing: 0, leftovers: 1);
        var (fullTitle, full) = WorkshopViewModel.UsbConfirmation(@"E:\", 1L << 30, 8L << 30, existing: 3, leftovers: 0);
        var (_, unread) = WorkshopViewModel.UsbConfirmation(@"E:\", 1L << 30, 1L << 30, existing: -1, leftovers: 0);

        foreach (var text in new[] { empty, full, unread, Ui.UsbTestIntro })
        {
            Assert.DoesNotContain("ne sont pas touchés", text, StringComparison.Ordinal);
            Assert.Contains("contrefaite", text, StringComparison.Ordinal);
        }

        Assert.Contains("laissés par un test interrompu", empty, StringComparison.Ordinal);
        Assert.DoesNotContain("contient des fichiers", emptyTitle, StringComparison.Ordinal);
        Assert.Contains("contient des fichiers", fullTitle, StringComparison.Ordinal);
        Assert.Contains("3 fichier(s)", full, StringComparison.Ordinal);
        Assert.Contains("n'a pas pu lire", unread, StringComparison.Ordinal);

        // Seule une partie du volume est libre : la question dit d'avance que le test ne prouvera pas la capacité.
        Assert.Contains("Ce volume annonce 8 Go", full, StringComparison.Ordinal);
        Assert.DoesNotContain("Ce volume annonce", empty, StringComparison.Ordinal);
    }

    [Fact]
    public void The_combined_load_never_counts_untested_video_memory_as_a_success_or_an_error()
    {
        var cpuGood = new Maus.Core.Workshop.CpuTestResult(8, TimeSpan.FromMinutes(5), 1000, 0, false, null);
        var cpuBad = cpuGood with { Errors = 2 };
        var refused = new Maus.Core.Workshop.VramTestResult("Carte de test", 0, 0, null, TimeSpan.Zero, true, "Direct3D refuse", false);
        var complete = new Maus.Core.Workshop.VramTestResult("Carte de test", 1L << 30, 0, 10, TimeSpan.FromSeconds(3), false, null, false);

        var untested = new Maus.Core.Workshop.CombinedVramTally();
        untested.Add(refused, stopping: false);
        untested.Add(refused, stopping: false);
        var verified = new Maus.Core.Workshop.CombinedVramTally();
        verified.Add(complete, stopping: false);
        var partial = new Maus.Core.Workshop.CombinedVramTally();
        partial.Add(complete, stopping: false);
        partial.Add(refused, stopping: false);

        var (noVerdict, noVerdictText) = WorkshopViewModel.CombinedVerdict(cpuGood, untested, new(0, 0));
        Assert.Equal(TestOutcome.Incomplete, noVerdict);
        Assert.Contains("n'a pas pu être testée (Direct3D refuse)", noVerdictText, StringComparison.Ordinal);
        Assert.DoesNotContain("Aucune erreur", noVerdictText, StringComparison.Ordinal);

        var (cpuProblem, cpuProblemText) = WorkshopViewModel.CombinedVerdict(cpuBad, untested, new(0, 0));
        Assert.Equal(TestOutcome.Problem, cpuProblem);
        Assert.Contains("processeur avec erreurs, mémoire vidéo non testée", cpuProblemText, StringComparison.Ordinal);

        // La réussite dit aussi ce que la carte graphique n'a pas fait.
        var (good, goodText) = WorkshopViewModel.CombinedVerdict(cpuGood, verified, new(0, 0));
        Assert.Equal(TestOutcome.Good, good);
        Assert.Equal("Aucune erreur en 5 minutes de charge combinée. La carte graphique n'a fait que des copies de mémoire : pour l'éprouver, lancez aussi le benchmark.", goodText);
        var (partly, partlyText) = WorkshopViewModel.CombinedVerdict(cpuGood, partial, new(0, 0));
        Assert.Equal(TestOutcome.Incomplete, partly);
        Assert.Contains("refusé de continuer 1 fois", partlyText, StringComparison.Ordinal);
        Assert.Equal(TestOutcome.Stopped, WorkshopViewModel.CombinedVerdict(cpuGood with { Aborted = true, AbortReason = "trop chaud" }, verified, new(0, 0)).Outcome);
        Assert.Contains("2 erreur(s) trouvée(s) avant l'arrêt", WorkshopViewModel.CombinedVerdict(cpuBad with { Aborted = true, AbortReason = "trop chaud" }, verified, new(0, 0)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_combined_load_counts_the_hardware_errors_noted_by_windows()
    {
        var cpu = new Maus.Core.Workshop.CpuTestResult(8, TimeSpan.FromMinutes(5), 1000, 0, false, null);
        var refused = new Maus.Core.Workshop.VramTestResult("Carte de test", 0, 0, null, TimeSpan.Zero, true, "Direct3D refuse", false);
        var complete = new Maus.Core.Workshop.VramTestResult("Carte de test", 1L << 30, 0, 10, TimeSpan.FromSeconds(3), false, null, false);
        var untested = new Maus.Core.Workshop.CombinedVramTally();
        untested.Add(refused, stopping: false);
        var verified = new Maus.Core.Workshop.CombinedVramTally();
        verified.Add(complete, stopping: false);
        var partial = new Maus.Core.Workshop.CombinedVramTally();
        partial.Add(complete, stopping: false);
        partial.Add(refused, stopping: false);

        foreach (var memory in new[] { untested, verified, partial })
        {
            var (processor, processorText) = WorkshopViewModel.CombinedVerdict(cpu, memory, new(2, 0));
            Assert.Equal(TestOutcome.Problem, processor);
            Assert.StartsWith("Aucune erreur de calcul du processeur", processorText, StringComparison.Ordinal);
            Assert.Contains("le processeur est à la limite", processorText, StringComparison.Ordinal);
            Assert.Contains("réglages d'origine du BIOS", processorText, StringComparison.Ordinal);
            Assert.Equal(memory == untested, processorText.Contains("n'a pas pu être testée", StringComparison.Ordinal));

            var (link, linkText) = WorkshopViewModel.CombinedVerdict(cpu, memory, new(0, 1));
            Assert.Equal(TestOutcome.Problem, link);
            Assert.Contains("liaison PCI Express", linkText, StringComparison.Ordinal);

            // Journal illisible : ni coche verte ni fausse alerte.
            var (unread, unreadText) = WorkshopViewModel.CombinedVerdict(cpu, memory, null);
            Assert.Equal(TestOutcome.Incomplete, unread);
            Assert.Contains("n'a pas pu être lu ", unreadText, StringComparison.Ordinal);
        }

        var (ram, ramText) = WorkshopViewModel.CombinedVerdict(cpu, verified, new(1, 0, Memory: 1));
        Assert.Equal(TestOutcome.Problem, ram);
        Assert.Contains("1 erreur(s) de la mémoire vive", ramText, StringComparison.Ordinal);
        Assert.DoesNotContain("réglages d'origine du BIOS", ramText, StringComparison.Ordinal);

        var (stopped, stoppedText) = WorkshopViewModel.CombinedVerdict(cpu with { Aborted = true, AbortReason = "essai" }, verified, new(1, 0));
        Assert.Equal(TestOutcome.Stopped, stopped);
        Assert.Contains("le processeur est à la limite", stoppedText, StringComparison.Ordinal);
    }

    [Fact]
    public void A_combined_load_where_the_processor_verified_nothing_is_incomplete()
    {
        var nothing = new Maus.Core.Workshop.CpuTestResult(8, TimeSpan.FromMinutes(5), 0, 0, false, null);
        var complete = new Maus.Core.Workshop.VramTestResult("Carte de test", 1L << 30, 0, 10, TimeSpan.FromSeconds(3), false, null, false);
        var refused = new Maus.Core.Workshop.VramTestResult("Carte de test", 0, 0, null, TimeSpan.Zero, true, "Direct3D refuse", false);
        Maus.Core.Workshop.CombinedVramTally Memory(Maus.Core.Workshop.VramTestResult round)
        {
            var tally = new Maus.Core.Workshop.CombinedVramTally();
            tally.Add(round, stopping: false);
            return tally;
        }

        foreach (var (round, said) in new[] { (complete, "Mémoire vidéo : sans erreur."), (refused, "Mémoire vidéo : non testée (Direct3D refuse).") })
        {
            var (outcome, text) = WorkshopViewModel.CombinedVerdict(nothing, Memory(round), new(0, 0));
            Assert.Equal(TestOutcome.Incomplete, outcome);
            Assert.StartsWith("Le processeur n'a vérifié aucun calcul", text, StringComparison.Ordinal);
            Assert.Contains(said, text, StringComparison.Ordinal);
            Assert.DoesNotContain("avec erreurs", text, StringComparison.Ordinal);
        }

        // La carte a refusé de continuer après un passage complet : dit, avec le nombre et la raison.
        var partial = Memory(complete);
        partial.Add(refused, stopping: false);
        var (partly, partlyText) = WorkshopViewModel.CombinedVerdict(nothing, partial, new(0, 0));
        Assert.Equal(TestOutcome.Incomplete, partly);
        Assert.StartsWith("Le processeur n'a vérifié aucun calcul", partlyText, StringComparison.Ordinal);
        Assert.Contains("la carte graphique a refusé de continuer 1 fois (Direct3D refuse)", partlyText, StringComparison.Ordinal);

        // Ce qui a vraiment été vu reste un problème : la mémoire vidéo en erreur, ou une erreur matérielle notée par Windows.
        var (vram, vramText) = WorkshopViewModel.CombinedVerdict(nothing, Memory(complete with { Errors = 1 }), new(0, 0));
        Assert.Equal(TestOutcome.Problem, vram);
        Assert.Contains("processeur non vérifié, mémoire vidéo avec erreurs", vramText, StringComparison.Ordinal);
        var (noted, notedText) = WorkshopViewModel.CombinedVerdict(nothing, Memory(complete), new(2, 0));
        Assert.Equal(TestOutcome.Problem, noted);
        Assert.Contains("le processeur est à la limite", notedText, StringComparison.Ordinal);
        Assert.DoesNotContain("Aucune erreur", notedText, StringComparison.Ordinal);

        var (unread, unreadText) = WorkshopViewModel.CombinedVerdict(nothing, Memory(complete), null);
        Assert.Equal(TestOutcome.Incomplete, unread);
        Assert.Contains("n'a pas pu être lu ", unreadText, StringComparison.Ordinal);
    }

    /// <summary>La charge combinée lit le journal une seule fois, et l'erreur notée par Windows se voit en haut de la page.</summary>
    [Fact]
    public void The_combined_load_reads_the_hardware_log_once() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        var reads = 0;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            GpuProvider = new FakeCards(), // jamais la vraie carte
            ReadHardwareErrors = _ =>
            {
                reads++;
                return new(1, 0);
            },
            RunCpuLoad = (options, _, _, _) => Task.FromResult(new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 100, 0, false, null)),
        };
        workshop.VramAdapter = new("Carte d'essai", new(99, "Carte d'essai", 4L << 30));

        await Call(workshop, "RunCombinedTestAsync");
        Assert.Equal(1, reads);
        Assert.Equal(2, workshop.CombinedStatus.Split("erreur(s) matérielle(s) WHEA").Length);
        Assert.True(workshop.HasOutcome);
        Assert.False(workshop.OutcomeGood);
        Assert.False(workshop.OutcomeNeutral);
    });

    /// <summary>La charge combinée avance dans l'anneau du haut, jamais dans la barre du test du processeur, qui n'a pas eu lieu.</summary>
    [Fact]
    public void The_combined_load_leaves_the_bar_of_the_processor_test_alone() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            GpuProvider = new FakeCards(), // jamais la vraie carte
            ReadHardwareErrors = _ => new(0, 0),
            RunCpuLoad = (options, progress, _, _) =>
            {
                progress!.Report(new(options.Duration / 2, 10, 0));
                return Task.FromResult(new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 100, 0, false, null));
            },
        };
        workshop.VramAdapter = new("Carte d'essai", new(99, "Carte d'essai", 4L << 30));

        await Call(workshop, "RunCombinedTestAsync");
        await Until(() => workshop.ActiveProgress == 50);
        Assert.Equal(0, workshop.CpuProgress);
    });

    [Fact]
    public void The_full_check_is_only_good_when_every_test_gave_a_good_result()
    {
        const TestOutcome Good = TestOutcome.Good;

        Assert.Equal((Good, "Bilan terminé : aucun problème trouvé."), WorkshopViewModel.SeriesVerdict([Good, Good, Good, Good], new(0, 0)));

        // Pas de carte graphique dédiée : le test est sans objet, le bilan est complet.
        Assert.Equal(Good, WorkshopViewModel.SeriesVerdict([Good, Good, null, Good], new(0, 0)).Outcome);

        foreach (var silent in new[] { TestOutcome.None, TestOutcome.Incomplete })
        {
            var (outcome, text) = WorkshopViewModel.SeriesVerdict([Good, silent, Good, Good], new(0, 0));
            Assert.Equal(TestOutcome.Incomplete, outcome);
            Assert.StartsWith("Bilan incomplet", text, StringComparison.Ordinal);
            Assert.Contains("1 test(s) sans résultat", text, StringComparison.Ordinal);
        }

        var (unread, unreadText) = WorkshopViewModel.SeriesVerdict([Good, Good, Good, Good], null);
        Assert.Equal(TestOutcome.Incomplete, unread);
        Assert.Contains("n'a pas pu être lu", unreadText, StringComparison.Ordinal);

        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.SeriesVerdict([Good, Good, Good, Good], new(2, 0)).Outcome);
        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.SeriesVerdict([Good, Good, Good, Good], new(0, 1)).Outcome);
        var (problem, problemText) = WorkshopViewModel.SeriesVerdict([Good, TestOutcome.Problem, TestOutcome.Incomplete, Good], new(0, 0));
        Assert.Equal(TestOutcome.Problem, problem);
        Assert.Contains("a trouvé un problème", problemText, StringComparison.Ordinal);
        Assert.Contains("1 test(s) sans résultat", problemText, StringComparison.Ordinal);
    }

    /// <summary>« Tout tester » arrêté en route : ce qui a déjà été trouvé reste annoncé, en haut et dans les lignes du bilan.</summary>
    [Fact]
    public void A_stopped_full_check_keeps_what_it_already_found() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading() is var reading
            ? reading with { Snapshot = reading.Snapshot with { MemoryTotalBytes = 16L << 30, MemoryUsedBytes = 4L << 30 } }
            : null!;
        var errors = 0;
        var stop = true;
        Maus.Core.Workshop.WheaCount? hardware = new(0, 0);
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ScoreHistory = new Maus.Core.Workshop.BenchmarkHistory(Path.Combine(bench.Folder, "scores.json")),
            ReadDrives = () => [], // jamais les vrais disques
            GpuProvider = new FakeCards(), // jamais la vraie carte
            ReadHardwareErrors = _ => hardware,
            RunCpuLoad = (options, _, _, _) => Task.FromResult(new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 100, errors, false, null)),
            RunMemoryLoad = (options, _, _, _) => Task.FromResult(new Maus.Core.Workshop.MemoryTestResult(options.Bytes, 0, 10, 80, TimeSpan.FromSeconds(1), stop)),
        };

        // Rien trouvé avant l'arrêt : ni réussite ni problème, et le journal a été lu. L'heure du bilan est notée, même arrêté.
        Assert.Null(workshop.FullCheckAt);
        List<string> steps = [];
        workshop.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(workshop.SeriesStep))
            {
                steps.Add(workshop.SeriesStep);
            }
        };
        await Call(workshop, "RunFullCheckAsync");

        // Arrêté à la deuxième étape : le panneau a dit où il en était, puis plus rien.
        Assert.Equal(["Étape 1 sur 4 · Processeur", "Étape 2 sur 4 · Mémoire vive", ""], steps);
        Assert.False(workshop.HasSeriesStep);
        Assert.NotNull(workshop.FullCheckAt);
        Assert.True(workshop.OutcomeNeutral);
        Assert.Equal("Test interrompu.", workshop.OutcomeText);
        Assert.Equal(3, workshop.FullCheckLines.Count);
        Assert.Contains("pendant le bilan : aucune.", workshop.FullCheckLines[^1], StringComparison.Ordinal);

        // Processeur en erreur, puis mémoire arrêtée.
        errors = 3;
        await Call(workshop, "RunFullCheckAsync");
        Assert.True(workshop.HasOutcome);
        Assert.False(workshop.OutcomeNeutral);
        Assert.False(workshop.OutcomeGood);
        Assert.StartsWith("Test interrompu.", workshop.OutcomeText, StringComparison.Ordinal);
        Assert.Contains("un test du bilan a trouvé un problème", workshop.OutcomeText, StringComparison.Ordinal);

        // Erreur notée par Windows seulement.
        errors = 0;
        hardware = new(1, 0);
        await Call(workshop, "RunFullCheckAsync");
        Assert.False(workshop.OutcomeNeutral);
        Assert.Contains("le processeur est à la limite", workshop.OutcomeText, StringComparison.Ordinal);
        Assert.DoesNotContain("un test du bilan a trouvé", workshop.OutcomeText, StringComparison.Ordinal);
        Assert.Contains(workshop.FullCheckLines, l => l.Contains("pendant le bilan : 1.", StringComparison.Ordinal));

        // Journal illisible : c'est écrit, sans fausse alerte.
        hardware = null;
        await Call(workshop, "RunFullCheckAsync");
        Assert.True(workshop.OutcomeNeutral);
        Assert.Contains("journal illisible", workshop.FullCheckLines[^1], StringComparison.Ordinal);

        // Mené au bout, avec des erreurs de la mémoire vive : elle est nommée, avec son conseil.
        stop = false;
        hardware = new(2, 0, Memory: 2);
        await Call(workshop, "RunFullCheckAsync");
        Assert.False(workshop.OutcomeNeutral);
        Assert.StartsWith("Dont erreurs de la mémoire vive : 2.", workshop.FullCheckLines[^1], StringComparison.Ordinal);
        Assert.Contains("XMP", workshop.FullCheckLines[^1], StringComparison.Ordinal);

        // Aucune carte à tester, aucun disque qui réponde : la ligne de chaque test dit pourquoi il n'a pas eu lieu.
        Assert.Contains(workshop.FullCheckLines, l => l.StartsWith("Mémoire vidéo : Aucune carte graphique avec de la mémoire dédiée", StringComparison.Ordinal));
        Assert.Contains(workshop.FullCheckLines, l => l.StartsWith("Disque : Aucun disque n'a répondu", StringComparison.Ordinal));
    });

    /// <summary>Changement de langue : la fin d'un test, une mesure et l'analyse de l'espace disque passent à la nouvelle fenêtre ; ce qui n'a rien donné garde sa phrase d'accueil.</summary>
    [Fact]
    public void Another_language_keeps_the_results_of_the_tests() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        WorkshopViewModel Open() => new((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ScoreHistory = new Maus.Core.Workshop.BenchmarkHistory(Path.Combine(bench.Folder, "scores.json")),
            ReadDrives = () => [],
            ReadHardwareErrors = _ => new(0, 0),
            RunCpuLoad = (options, _, _, _) => Task.FromResult(new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 100, 3, false, null)),
        };
        using var left = Open();
        using var untouched = Open();
        untouched.KeepResultsOf(left);
        Assert.False(untouched.HasOutcome);
        Assert.False(untouched.HasCheckHint);
        Assert.False(untouched.HasCurrentFolder);

        left.StartCpuTestCommand.Execute(null);
        for (var wait = 0; wait < 300 && !(left.HasOutcome && left.IsIdle); wait++)
        {
            await Task.Delay(10);
        }

        Assert.True(left.HasOutcome);
        bench.Fake.Answers["MeasureLatencyAsync"] = _ => new Maus.Core.Workshop.DriverLatencyResult(TimeSpan.FromSeconds(30), 12, [new("premier.sys", 3, 400, 900)], 0);
        await Call(left, "RunLatencyAsync");
        var root = new Maus.Core.Workshop.SpaceNode { Path = @"X:\", Name = "X:", Bytes = 200L << 30 };
        var child = new Maus.Core.Workshop.SpaceNode { Path = @"X:\dossier", Name = "dossier", Bytes = 150L << 30, Parent = root };
        root.Folders.Add(child);
        left.Drive = new TestOption<string>("X:", @"X:\");
        bench.Fake.Answers["ScanSpaceAsync"] = _ => new Maus.Core.Workshop.SpaceReport(root, [new(@"X:\dossier\gros.bin", "gros.bin", 100L << 30)], 12, 3, 0, TimeSpan.FromSeconds(2));
        await Call(left, "ScanAsync");
        left.SpaceEntries.Single(e => e.Name == "dossier").OpenCommand.Execute(null);

        using var next = Open();
        next.KeepResultsOf(left);

        Assert.True(next.HasOutcome);
        Assert.False(next.OutcomeGood);
        Assert.False(next.OutcomeNeutral);
        Assert.Equal(left.OutcomeText, next.OutcomeText);
        Assert.Equal(left.CpuStatus, next.CpuStatus);
        Assert.Contains("premier.sys", next.LatencyStatus, StringComparison.Ordinal);
        Assert.True(next.HasCheckHint);
        Assert.Equal(left.ScanStatus, next.ScanStatus);
        Assert.Equal(left.CurrentPath, next.CurrentPath);
        Assert.True(next.CanGoUp);
        Assert.Equal(0.5, Assert.Single(next.LargestFiles).Share);
    });

    /// <summary>La nouvelle fenêtre lit la liste des cartes en s'ouvrant : le résultat repris du test de la mémoire vidéo reste, jusqu'au test suivant.</summary>
    [Fact]
    public void Another_language_keeps_the_video_memory_result_when_the_cards_are_read() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        Maus.Core.Workshop.GpuAdapterInfo card = new(0, "Carte d'essai", 4L << 30);
        Func<IReadOnlyList<Maus.Core.Workshop.GpuAdapterInfo>> answer = () => [card];
        WorkshopViewModel Open() => new((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ReadDrives = () => [], // jamais les vrais disques
            GpuProvider = new FakeCards(() => answer()),
        };
        async Task ShowTestsAsync(WorkshopViewModel workshop)
        {
            workshop.Section = WorkshopViewModel.SectionTests;
            workshop.IsActive = true;
            await Call(workshop, "RefreshActivityAsync");
            await Call(workshop, "LoadGpuAdaptersAsync");
        }

        using var left = Open();
        await Call(left, "RunVramTestAsync");
        var result = left.VramStatus;
        Assert.Contains("carte d'essai", result, StringComparison.Ordinal);

        using var next = Open();
        next.KeepResultsOf(left);
        await ShowTestsAsync(next);
        Assert.Equal("Carte d'essai", next.VramAdapter?.Value.Name);
        Assert.Equal(result, next.VramStatus);

        // Lecture ratée : le résultat reste aussi. Un test demandé dit, lui, pourquoi il n'a pas lieu ; puis la page redevient ordinaire.
        answer = () => throw new InvalidOperationException("essai");
        using var last = Open();
        last.KeepResultsOf(next);
        await ShowTestsAsync(last);
        Assert.Null(last.VramAdapter);
        Assert.Equal(result, last.VramStatus);
        await Call(last, "RunCombinedTestAsync");
        Assert.StartsWith("Direct3D ne répond pas", last.CombinedStatus, StringComparison.Ordinal);
        Assert.NotEqual(result, last.CombinedStatus);
        Assert.Equal(result, last.VramStatus);
        await Call(last, "RunVramTestAsync");
        Assert.Equal(last.CombinedStatus, last.VramStatus);
        answer = () => [card];
        await Call(last, "LoadGpuAdaptersAsync");
        Assert.Empty(last.VramStatus);

        // Sans test, rien à garder : la phrase d'une lecture ratée part avec la lecture suivante.
        using var untested = Open();
        answer = () => throw new InvalidOperationException("essai");
        await Call(untested, "LoadGpuAdaptersAsync");
        Assert.NotEmpty(untested.VramStatus);
        answer = () => [card];
        using var reopened = Open();
        reopened.KeepResultsOf(untested);
        await ShowTestsAsync(reopened);
        Assert.Empty(reopened.VramStatus);
    });

    /// <summary>Bilan lancé avant que les disques aient répondu : ils sont lus d'abord, la question vient après, et rien d'autre ne part.</summary>
    [Fact]
    public void The_full_check_reads_the_drives_before_its_question() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        List<string?> drivesAtTheQuestion = [];
        WorkshopViewModel? asked = null;
        var idleWhileReading = true;
        using var workshop = new WorkshopViewModel((_, _) =>
        {
            drivesAtTheQuestion.Add(asked!.Drive?.Value);
            return false;
        }, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ReadDrives = () =>
            {
                idleWhileReading = asked!.IsIdle;
                return [new(@"X:\", DriveType.Fixed, () => (1L << 30, 2L << 30))];
            },
        };
        asked = workshop;

        await Call(workshop, "RunFullCheckAsync");
        Assert.Equal([@"X:\"], drivesAtTheQuestion);
        Assert.False(idleWhileReading);
        Assert.True(workshop.IsIdle);
        Assert.Empty(workshop.FullCheckLines);
        Assert.Null(workshop.FullCheckAt);
    });

    /// <summary>Test du disque lancé avant que les disques aient répondu : ils sont relus au clic, et s'il n'y en a aucun, l'écran le dit.</summary>
    [Fact]
    public void The_disk_test_reads_the_drives_again_and_says_when_none_answers() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var questions = 0;
        var drives = new List<WorkshopViewModel.DriveProbe>();
        using var workshop = new WorkshopViewModel((_, _) =>
        {
            questions++;
            return false; // jamais le vrai test : il écrirait 1 Go
        }, bench.Store)
        { ReadDrives = () => [.. drives] };

        await Call(workshop, "RunDiskTestAsync");
        Assert.StartsWith("Aucun disque n'a répondu", workshop.DiskStatus, StringComparison.Ordinal);
        Assert.Equal(0, questions);
        Assert.True(workshop.IsIdle);

        // Une lettre absente de ce PC : rien n'est lu, et la raison est écrite.
        var absent = Enumerable.Range('D', 'Z' - 'D' + 1).Select(c => (char)c + @":\").First(root => !DriveInfo.GetDrives().Any(d => d.Name == root));
        drives.Add(new(absent, DriveType.Fixed, () => (1L << 30, 2L << 30)));
        await Call(workshop, "RunDiskTestAsync");
        Assert.Equal(absent, workshop.Drive?.Value);
        Assert.StartsWith("Le test n'a pas pu se dérouler", workshop.DiskStatus, StringComparison.Ordinal);
        Assert.Equal(0, questions);
        Assert.True(workshop.IsIdle);
    });

    /// <summary>Cartes graphiques d'essai : la vraie carte n'est ni lue ni ouverte.</summary>
    private sealed class FakeCards(Func<IReadOnlyList<Maus.Core.Workshop.GpuAdapterInfo>>? read = null, Func<long?>? available = null) : Maus.Core.Workshop.IGpuMemoryProvider
    {
        public long? AvailableBytes(Maus.Core.Workshop.GpuAdapterInfo adapter) => available?.Invoke();

        public IReadOnlyList<Maus.Core.Workshop.GpuAdapterInfo> Adapters() => read?.Invoke() ?? [];

        public Maus.Core.Workshop.IGpuMemory Open(Maus.Core.Workshop.GpuAdapterInfo adapter) => throw new Maus.Core.Workshop.GpuMemoryException("carte d'essai");
    }

    /// <summary>Lecture des cartes ratée une fois : la liste revient au passage suivant sur la page, jamais pendant un test.</summary>
    [Fact]
    public void A_failed_card_list_is_read_again_at_the_next_visit() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        var reads = 0;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ReadDrives = () => [], // jamais les vrais disques
            GpuProvider = new FakeCards(() => Interlocked.Increment(ref reads) == 1 ? throw new InvalidOperationException("essai") : [new(0, "Carte d'essai", 4L << 30)]),
        };
        workshop.Section = WorkshopViewModel.SectionTests;
        workshop.IsActive = true;
        await Until(() => workshop.VramStatus.StartsWith("Direct3D ne répond pas", StringComparison.Ordinal));
        Assert.Equal(1, reads);

        // Un test tourne : la lecture attend sa fin, rien ne retarde ses mesures.
        using var cancellation = new CancellationTokenSource();
        await Call(workshop, "StartTestAsync", cancellation, Maus.Core.Workshop.TestTrace.Cpu, false);
        Assert.Equal(1, reads);
        await Call(workshop, "StopTestAsync");
        await Until(() => workshop.VramAdapter is not null);
        Assert.Equal(2, reads);
        Assert.Empty(workshop.VramStatus);

        await Call(workshop, "RefreshActivityAsync");
        Assert.Equal(2, reads);
    });

    /// <summary>Page Tests ouverte pendant un benchmark : ses listes attendent la fin, puis se remplissent seules.</summary>
    [Fact]
    public void The_lists_of_the_tests_page_are_read_when_a_benchmark_ends() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var cards = 0;
        var drives = 0;
        WorkshopViewModel? shown = null;
        (int Cards, int Drives) during = (-1, -1);
        bench.Fake.Answers["RunBenchmarkAsync"] = _ =>
        {
            shown!.Section = WorkshopViewModel.SectionTests;
            shown.IsActive = true;
            during = (cards, drives);
            return new Maus.Core.Engine.Broker.EngineException("essai.");
        };
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ReadDrives = () =>
            {
                Interlocked.Increment(ref drives);
                return [];
            },
            GpuProvider = new FakeCards(() =>
            {
                Interlocked.Increment(ref cards);
                return [new(0, "Carte d'essai", 4L << 30)];
            }),
        };
        shown = workshop;

        await Call(workshop, "RunBenchmarkAsync");
        Assert.Equal((0, 0), during);
        Assert.True(workshop.IsIdle);
        await Until(() => workshop.VramAdapter is not null && Volatile.Read(ref drives) > 0);
        Assert.Equal(1, cards);
    });

    /// <summary>Mémoire vidéo libre illisible : le test se prépare sans elle, comme quand elle n'est pas connue.</summary>
    [Fact]
    public void An_unreadable_free_video_memory_does_not_stop_the_test() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        var questions = 0;
        using var workshop = new WorkshopViewModel((_, _) =>
        {
            questions++;
            return false;
        }, bench.Store)
        { GpuProvider = new FakeCards(available: () => throw new InvalidOperationException("essai")) };
        workshop.VramAdapter = new("Carte d'essai", new(99, "Carte d'essai", 4L << 30));

        await Call(workshop, "RunVramTestAsync");
        await Call(workshop, "RunCombinedTestAsync");
        Assert.Equal(2, questions);
    });

    /// <summary>Le test de la mémoire vidéo, la charge combinée et le bilan complet disent quand la chaleur de la carte graphique ne peut pas les arrêter.</summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData(90, false)]
    public void The_confirmations_say_when_the_card_gives_no_threshold(int? threshold, bool said) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading() is var reading
            ? reading with { Snapshot = reading.Snapshot with { Gpus = [new("Carte d'essai", 10, 50, null, null, null, null, null, null, threshold)] } }
            : null!;
        var questions = new List<string>();
        using var workshop = new WorkshopViewModel((_, text) =>
        {
            questions.Add(text);
            return false;
        }, bench.Store)
        { GpuProvider = new FakeCards(), ReadDrives = () => [] };
        workshop.VramAdapter = new("Carte d'essai", new(99, "Carte d'essai", 4L << 30));

        // La mémoire vidéo d'abord, sans aucune mesure avant : le test prend la sienne avant de poser sa question.
        await Call(workshop, "RunVramTestAsync");
        await Call(workshop, "RunCombinedTestAsync");
        await Call(workshop, "RunFullCheckAsync");
        Assert.Equal(3, questions.Count);
        Assert.All(questions, q => Assert.Equal(said, q.Contains("seuil de température pour la carte graphique", StringComparison.Ordinal)));
        Assert.All(questions.Skip(1), q => Assert.Contains("s'arrête tout seul si une température devient trop haute", q, StringComparison.Ordinal));
    });

    /// <summary>PC à deux cartes, dont une seule donne son seuil : la question du test de la mémoire vidéo juge la carte choisie.</summary>
    [Theory]
    [InlineData("Carte au seuil lu", false)]
    [InlineData("Carte sans seuil", true)]
    public void The_video_memory_question_judges_the_chosen_card(string chosen, bool said) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading() is var reading
            ? reading with
            {
                Snapshot = reading.Snapshot with
                {
                    Gpus =
                    [
                        new("Carte au seuil lu", 10, 50, null, null, null, null, null, null, 90),
                        new("Carte sans seuil", 10, 50, null, null, null, null, null, null, null),
                    ],
                },
            }
            : null!;
        var questions = new List<string>();
        using var workshop = new WorkshopViewModel((_, text) =>
        {
            questions.Add(text);
            return false;
        }, bench.Store)
        { GpuProvider = new FakeCards() };
        workshop.VramAdapter = new(chosen, new(99, chosen, 4L << 30));

        await Call(workshop, "RunVramTestAsync");
        Assert.Equal(said, Assert.Single(questions).Contains("seuil de température pour la carte graphique", StringComparison.Ordinal));
    });

    [Fact]
    public void The_video_memory_test_reads_the_cards_again_and_says_when_none_answers() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var questions = 0;
        var reads = 0;
        using var release = new ManualResetEventSlim(initialState: true);
        Func<IReadOnlyList<Maus.Core.Workshop.GpuAdapterInfo>> answer = () => throw new InvalidOperationException("essai");
        using var workshop = new WorkshopViewModel((_, _) =>
        {
            questions++;
            return false;
        }, bench.Store)
        {
            GpuProvider = new FakeCards(() =>
            {
                Interlocked.Increment(ref reads);
                release.Wait(TimeSpan.FromSeconds(5));
                return answer();
            }),
        };

        await Call(workshop, "RunVramTestAsync");
        Assert.StartsWith("Direct3D ne répond pas", workshop.VramStatus, StringComparison.Ordinal);
        Assert.Equal(0, questions);
        Assert.True(workshop.IsIdle);

        answer = () => [new(0, "Puce intégrée d'essai", 128L << 20)];
        await Call(workshop, "RunVramTestAsync");
        Assert.StartsWith("Aucune carte graphique avec de la mémoire dédiée", workshop.VramStatus, StringComparison.Ordinal);
        Assert.Equal(0, questions);

        // La page lit déjà la liste : le test attend cette lecture, puis pose sa question.
        answer = () => [new(0, "Carte d'essai", 4L << 30)];
        reads = 0;
        release.Reset();
        var page = Call(workshop, "LoadGpuAdaptersAsync");
        var test = Call(workshop, "RunVramTestAsync");
        Assert.False(workshop.IsIdle);
        release.Set();
        await Task.WhenAll(page, test);
        Assert.Equal(1, reads);
        Assert.Equal(1, questions);
        Assert.Equal("Carte d'essai", workshop.VramAdapter?.Value.Name);
        Assert.True(workshop.IsIdle);
    });

    /// <summary>Charge combinée : la liste des cartes est relue au clic, et « aucune carte » n'est écrit que si elle a été lue.</summary>
    [Fact]
    public void The_combined_load_reads_the_cards_again_and_says_when_none_answers() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        var questions = 0;
        Func<IReadOnlyList<Maus.Core.Workshop.GpuAdapterInfo>> answer = () => throw new InvalidOperationException("essai");
        using var workshop = new WorkshopViewModel((_, _) =>
        {
            questions++;
            return false; // jamais la vraie charge
        }, bench.Store)
        { Checkpoint = new MemoryCheckpoint(), GpuProvider = new FakeCards(() => answer()) };

        await Call(workshop, "RunCombinedTestAsync");
        Assert.StartsWith("Direct3D ne répond pas", workshop.CombinedStatus, StringComparison.Ordinal);
        Assert.Equal(workshop.VramStatus, workshop.CombinedStatus);
        Assert.Equal(0, questions);
        Assert.True(workshop.IsIdle);

        answer = () => [new(0, "Puce intégrée d'essai", 128L << 20)];
        await Call(workshop, "RunCombinedTestAsync");
        Assert.Equal("Aucune carte graphique testable sur ce PC.", workshop.CombinedStatus);
        Assert.Equal(0, questions);

        answer = () => [new(0, "Carte d'essai", 4L << 30)];
        await Call(workshop, "RunCombinedTestAsync");
        Assert.Equal("Carte d'essai", workshop.VramAdapter?.Value.Name);
        Assert.Equal(1, questions);
        Assert.True(workshop.IsIdle);
    });

    /// <summary>L'analyse de l'espace et un test ne tournent jamais ensemble : le débit gardé dans la courbe serait faux.</summary>
    [Fact]
    public void The_disk_test_and_the_space_scan_wait_for_each_other() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var questions = 0;
        var history = new Maus.Core.Workshop.BenchmarkHistory(Path.Combine(bench.Folder, "scores.json"));
        using var workshop = new WorkshopViewModel((_, _) =>
        {
            questions++;
            return false;
        }, bench.Store)
        { ReadDrives = () => [], ScoreHistory = history, Checkpoint = new MemoryCheckpoint() };
        workshop.Stop(); // aucune mesure du vrai PC pendant ce test
        workshop.Drive = new TestOption<string>("X:", @"X:\");
        var scan = new TaskCompletionSource<Maus.Core.Workshop.SpaceReport>();
        bench.Fake.Answers["ScanSpaceAsync"] = _ => scan.Task;

        var scanning = Call(workshop, "ScanAsync");
        Assert.True(workshop.IsScanning);
        await Call(workshop, "RunDiskTestAsync");
        Assert.StartsWith("L'analyse du disque est en cours", workshop.DiskStatus, StringComparison.Ordinal);
        Assert.Equal(0, questions);
        Assert.Empty(history.Load());
        scan.SetResult(new(new() { Path = @"X:\", Name = "X:" }, [], 12, 3, 0, TimeSpan.FromSeconds(2)));
        await scanning;

        bench.Fake.Calls.Clear();
        using var cancellation = new CancellationTokenSource();
        await Call(workshop, "StartTestAsync", cancellation, Maus.Core.Workshop.TestTrace.Disk, false);
        await Call(workshop, "ScanAsync");
        Assert.StartsWith("Un test, un benchmark ou une mesure est en cours", workshop.ScanStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("ScanSpaceAsync", bench.Fake.Calls);
        await Call(workshop, "StopTestAsync");

        // Un bilan complet entre deux étapes, puis un test qui se prépare : aucun test ne tourne, l'analyse attend quand même.
        async Task ScanWaits(string state)
        {
            void Set(bool value) => typeof(WorkshopViewModel).GetMethod(state, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(workshop, [value]);
            typeof(WorkshopViewModel).GetProperty(nameof(workshop.ScanStatus))!.SetValue(workshop, string.Empty);
            Set(true);
            Assert.False(workshop.IsTesting);
            await Call(workshop, "ScanAsync");
            Assert.StartsWith("Un test, un benchmark ou une mesure est en cours", workshop.ScanStatus, StringComparison.Ordinal);
            Assert.DoesNotContain("ScanSpaceAsync", bench.Fake.Calls);
            Set(false);
        }

        await ScanWaits("SetSeriesConfirmed");
        await ScanWaits("SetPreparing");

        await Call(workshop, "ScanAsync");
        Assert.Contains("ScanSpaceAsync", bench.Fake.Calls);
    });

    /// <summary>La charge combinée surveille aussi la température de la carte graphique ; le test du processeur seul, non.</summary>
    [Fact]
    public void Only_the_combined_load_also_watches_the_graphics_card() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Checkpoint = new MemoryCheckpoint() };
        workshop.Stop(); // aucune mesure du vrai PC pendant ce test
        using var cancellation = new CancellationTokenSource();
        async Task<object?> WatchesTheCard(string test)
        {
            const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            await Call(workshop, "StartTestAsync", cancellation, test, false);
            var watchdog = typeof(WorkshopViewModel).GetField("_watchdog", Hidden)!.GetValue(workshop)!;
            var watched = watchdog.GetType().GetField("_graphicsToo", Hidden)!.GetValue(watchdog);
            await Call(workshop, "StopTestAsync");
            return watched;
        }

        Assert.Equal(true, await WatchesTheCard(Maus.Core.Workshop.TestTrace.Combined));
        Assert.Equal(false, await WatchesTheCard(Maus.Core.Workshop.TestTrace.Cpu));
    });

    /// <summary>Le test de la mémoire vive lancé seul lit aussi le journal de Windows, avec les règles du test du processeur.</summary>
    [Fact]
    public void The_memory_test_counts_the_hardware_errors_noted_by_windows() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading() is var reading
            ? reading with { Snapshot = reading.Snapshot with { MemoryTotalBytes = 16L << 30, MemoryUsedBytes = 4L << 30 } }
            : null!;
        var history = new Maus.Core.Workshop.BenchmarkHistory(Path.Combine(bench.Folder, "scores.json"));
        Maus.Core.Workshop.WheaCount? hardware = new(2, 0, Memory: 2);
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ScoreHistory = history,
            ReadHardwareErrors = _ => hardware,
            RunMemoryLoad = (options, _, _, _) => Task.FromResult(new Maus.Core.Workshop.MemoryTestResult(options.Bytes, 0, 10, 80, TimeSpan.FromSeconds(1), false)),
        };

        await Call(workshop, "RunRamTestAsync");
        Assert.False(workshop.OutcomeGood);
        Assert.False(workshop.OutcomeNeutral);
        Assert.StartsWith("Toutes les valeurs relues", workshop.RamStatus, StringComparison.Ordinal);
        Assert.Contains("2 erreur(s) de la mémoire vive", workshop.RamStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("processeur", workshop.RamStatus, StringComparison.Ordinal);
        Assert.False(Assert.Single(history.Load()).Stable);

        hardware = new(0, 0);
        await Call(workshop, "RunRamTestAsync");
        Assert.True(workshop.OutcomeGood);
        Assert.StartsWith("Aucune erreur sur", workshop.RamStatus, StringComparison.Ordinal);
        Assert.EndsWith("teste toute la mémoire.)", workshop.RamStatus, StringComparison.Ordinal);
        Assert.True(history.Load()[^1].Stable);

        // Journal illisible : ni réussite ni problème.
        hardware = null;
        await Call(workshop, "RunRamTestAsync");
        Assert.True(workshop.OutcomeNeutral);
        Assert.Contains("n'a pas pu être lu", workshop.RamStatus, StringComparison.Ordinal);
    });

    [Fact]
    public void The_memory_verdict_keeps_every_error_it_knows()
    {
        var clean = new Maus.Core.Workshop.MemoryTestResult(1L << 30, 0, 10, 80, TimeSpan.FromSeconds(1), false);

        var (stopped, stoppedText) = WorkshopViewModel.MemoryVerdict(clean with { Aborted = true, Errors = 3 }, new(1, 0, Memory: 1));
        Assert.Equal(TestOutcome.Stopped, stopped);
        Assert.StartsWith("Test interrompu. 3 erreur(s) trouvée(s) avant l'arrêt", stoppedText, StringComparison.Ordinal);
        Assert.Contains("1 erreur(s) de la mémoire vive", stoppedText, StringComparison.Ordinal);
        Assert.Equal("Test interrompu.", WorkshopViewModel.MemoryVerdict(clean with { Aborted = true }, null).Text);

        Assert.Equal(TestOutcome.Incomplete, WorkshopViewModel.MemoryVerdict(clean with { TestedBytes = 0 }, new(0, 0)).Outcome);
        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.MemoryVerdict(clean with { TestedBytes = 0 }, new(1, 0)).Outcome);
        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.MemoryVerdict(clean with { Errors = 1 }, null).Outcome);

        var (processor, processorText) = WorkshopViewModel.MemoryVerdict(clean, new(1, 0));
        Assert.Equal(TestOutcome.Problem, processor);
        Assert.Contains("le processeur est à la limite", processorText, StringComparison.Ordinal);
        Assert.Contains("réglages d'origine du BIOS", processorText, StringComparison.Ordinal);

        // Plusieurs passages : leur nombre et leur durée, ou le passage qui a trouvé l'erreur.
        var hours = clean with { Passes = 57, Duration = TimeSpan.FromMinutes(61) };
        Assert.StartsWith("Aucune erreur sur 1,0 Go, en 57 passages et 1 h 01 min.", WorkshopViewModel.MemoryVerdict(hours, new(0, 0)).Text, StringComparison.Ordinal);
        Assert.Contains("apparues au passage 57, après 1 h 01 min", WorkshopViewModel.MemoryVerdict(hours with { Errors = 2 }, new(0, 0)).Text, StringComparison.Ordinal);
        Assert.Equal("Test interrompu. 57 passages complets sans erreur avant l'arrêt.", WorkshopViewModel.MemoryVerdict(hours with { Aborted = true }, null).Text);

        // Windows a noté des erreurs pendant ces passages : « sans erreur » ferait passer à côté.
        var noted = WorkshopViewModel.MemoryVerdict(hours with { Aborted = true }, new(3, 0, Memory: 3)).Text;
        Assert.DoesNotContain("sans erreur", noted, StringComparison.Ordinal);
        Assert.Contains("3 erreur(s) de la mémoire vive", noted, StringComparison.Ordinal);
    }

    /// <summary>
    /// Test de plusieurs heures (mode technicien) : ce qu'il a de particulier est dit avant, le bilan complet garde un seul passage, et
    /// couper le mode technicien le retire, puisque son choix n'est plus à l'écran.
    /// </summary>
    [Fact]
    public void A_memory_test_of_several_hours_is_announced_and_never_starts_by_surprise() => UiThread.Run(async () =>
    {
        var saved = Appearance.AppearanceManager.Current;
        try
        {
            Appearance.AppearanceManager.Remember(saved with { TechnicianMode = true });
            using var bench = new TestBench();
            bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading() is var reading
                ? reading with { Snapshot = reading.Snapshot with { MemoryTotalBytes = 16L << 30, MemoryUsedBytes = 4L << 30 } }
                : null!;
            List<string> asked = [];
            List<TimeSpan> durations = [];
            var battery = false;
            Action during = () => { };
            using var workshop = new WorkshopViewModel((_, text) => { asked.Add(text); return true; }, bench.Store)
            {
                ReadBattery = () => new(true, false, 80), // un onduleur aussi se dit « batterie »
                HasOwnBattery = () => battery,
                Checkpoint = new MemoryCheckpoint(),
                ScoreHistory = new Maus.Core.Workshop.BenchmarkHistory(Path.Combine(bench.Folder, "scores.json")),
                ReadDrives = () => [], // jamais les vrais disques
                GpuProvider = new FakeCards(), // jamais la vraie carte
                ReadHardwareErrors = _ => new(0, 0),
                RunCpuLoad = (options, _, _, _) => Task.FromResult(new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 100, 0, false, null)),
                RunMemoryLoad = (options, _, _, _) =>
                {
                    durations.Add(options.Duration);
                    during();
                    return Task.FromResult(new Maus.Core.Workshop.MemoryTestResult(options.Bytes, 0, 10, 80, options.Duration, false) { Passes = options.Duration > TimeSpan.Zero ? 57 : 1 });
                },
            };

            await Call(workshop, "RunRamTestAsync");
            Assert.DoesNotContain("Durée choisie", Assert.Single(asked), StringComparison.Ordinal);

            workshop.RamDuration = workshop.RamDurations[1];
            await Call(workshop, "RunRamTestAsync");
            Assert.Contains("Durée choisie : 1 heure, puis", asked[^1], StringComparison.Ordinal);
            Assert.DoesNotContain("PC portable", asked[^1], StringComparison.Ordinal);
            Assert.Contains("Go, en 57 passages et 1 h 00 min.", workshop.RamStatus, StringComparison.Ordinal);

            await Call(workshop, "RunFullCheckAsync");
            Assert.Equal([TimeSpan.Zero, TimeSpan.FromHours(1), TimeSpan.Zero], durations);
            Assert.Equal(TimeSpan.FromHours(1), workshop.RamDuration.Value);

            // Sur un portable, l'écran fermé ou la batterie arrêterait le test : c'est dit avant de le lancer.
            battery = true;
            await Call(workshop, "RunRamTestAsync");
            Assert.Contains("ne fermez pas l'écran", asked[^1], StringComparison.Ordinal);

            // Mode technicien coupé pendant le bilan complet : la durée n'est plus à l'écran, elle ne doit pas revenir à la fin.
            during = () =>
            {
                Appearance.AppearanceManager.Remember(saved with { TechnicianMode = false });
                workshop.ApplyTechnicianMode();
            };
            await Call(workshop, "RunFullCheckAsync");
            Assert.Equal(TimeSpan.Zero, workshop.RamDuration.Value);

            Assert.Contains("ne laisse presque pas de mémoire libre", WorkshopViewModel.LongRamNotice("8 heures", everything: true), StringComparison.Ordinal);
            Assert.DoesNotContain("mémoire libre", WorkshopViewModel.LongRamNotice("8 heures", everything: false), StringComparison.Ordinal);
        }
        finally
        {
            Appearance.AppearanceManager.Remember(saved);
        }
    });

    /// <summary>Débit non mesuré : le verdict reste, le texte le dit, et aucun score de 0 n'entre dans l'historique.</summary>
    [Fact]
    public void A_memory_test_without_a_speed_keeps_its_verdict_and_no_score() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading() is var reading
            ? reading with { Snapshot = reading.Snapshot with { MemoryTotalBytes = 16L << 30, MemoryUsedBytes = 4L << 30 } }
            : null!;
        var history = new Maus.Core.Workshop.BenchmarkHistory(Path.Combine(bench.Folder, "scores.json"));
        double? speed = null;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ScoreHistory = history,
            ReadHardwareErrors = _ => new(0, 0),
            RunMemoryLoad = (options, _, _, _) => Task.FromResult(new Maus.Core.Workshop.MemoryTestResult(options.Bytes, 0, speed, speed * 8, TimeSpan.FromSeconds(1), false)),
        };

        await Call(workshop, "RunRamTestAsync");
        Assert.True(workshop.OutcomeGood);
        Assert.Contains("n'ont pas pu être mesurés", workshop.RamStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("Débit de copie", workshop.RamStatus, StringComparison.Ordinal);
        Assert.Empty(history.Load());

        // Mesuré : le texte dit aussi comment, pour ne pas le comparer au chiffre d'un autre outil.
        speed = 10;
        await Call(workshop, "RunRamTestAsync");
        Assert.Contains("un seul cœur, comptée une fois", workshop.RamStatus, StringComparison.Ordinal);
        Assert.Equal(10, Assert.Single(history.Load()).Score);
    });

    /// <summary>Test cœur par cœur arrêté : un cœur déjà trouvé instable, en erreur ou figé, est nommé.</summary>
    [Theory]
    [InlineData(3, false, true)]
    [InlineData(0, true, true)]
    [InlineData(0, false, false)]
    public void A_stopped_core_test_names_the_cores_it_already_found(int errors, bool froze, bool failed) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ReadHardwareErrors = _ => new(0, 0),
            RunCoreCycle = (_, _, _, _, _, _, _) =>
                Task.FromResult(new Maus.Core.Workshop.CoreCycleResult([new(0, 10, errors, froze, true)], TimeSpan.FromMinutes(5), true, "essai", 0)),
        };

        await Call(workshop, "CoreTestAsync", workshop.CoreDurations[0], true);
        Assert.StartsWith("Test interrompu : essai", workshop.OutcomeText, StringComparison.Ordinal);
        Assert.Equal(failed, workshop.OutcomeText.Contains("trouvé(s) avant l'arrêt : " + Assert.Single(workshop.CoreChips).Text.Split(" · ")[0], StringComparison.Ordinal));
        Assert.Equal(failed, workshop.OutcomeText.Contains("instable", StringComparison.Ordinal));
        Assert.Equal(!failed, workshop.OutcomeNeutral);
    });

    /// <summary>Un test qui échoue ne laisse aucune charge derrière lui : plus rien ne la surveillerait.</summary>
    [Fact]
    public void A_test_that_fails_stops_the_load_it_started() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Checkpoint = new MemoryCheckpoint() };
        workshop.Stop(); // aucune mesure pendant ce test
        var stopped = false;
        var card = string.Empty;
        Action<string> status = text => card = text;
        Func<CancellationToken, Task> body = token =>
        {
            token.Register(() => stopped = true);
            throw new InvalidOperationException("essai");
        };

        await Call(workshop, "RunGuardedTestAsync", Maus.Core.Workshop.TestTrace.Combined, status, body, null, null, false);
        Assert.True(stopped);
        Assert.StartsWith("Le test n'a pas pu se dérouler", card, StringComparison.Ordinal);
        Assert.True(workshop.IsIdle);
    });

    /// <summary>Test long : la seconde partie part tout de suite après la première, sans attendre qu'un disque endormi réponde.</summary>
    [Fact]
    public void The_second_part_of_the_long_test_does_not_wait_for_the_drives() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        using var release = new ManualResetEventSlim();
        var (slow, reading, answered, startedBeforeTheDrives) = (false, false, false, false);
        WorkshopViewModel? shown = null;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ScoreHistory = new Maus.Core.Workshop.BenchmarkHistory(Path.Combine(bench.Folder, "scores.json")),
            ReadHardwareErrors = _ => new(0, 0),
            GpuProvider = new FakeCards(), // jamais la vraie carte
            ReadDrives = () =>
            {
                if (Volatile.Read(ref slow))
                {
                    Volatile.Write(ref reading, true);
                    release.Wait(TimeSpan.FromSeconds(3));
                    Volatile.Write(ref answered, true);
                }

                return [];
            },
            RunCpuLoad = (options, _, _, _) =>
            {
                // La page est quittée puis rouverte pendant la première partie : les lecteurs seront relus après elle.
                Volatile.Write(ref slow, true);
                shown!.IsActive = false;
                shown.IsActive = true;
                return Task.FromResult(new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 100, 0, false, null));
            },
            RunCoreCycle = async (_, _, _, _, _, _, _) =>
            {
                await Until(() => Volatile.Read(ref reading));
                startedBeforeTheDrives = !Volatile.Read(ref answered);
                release.Set();
                return new Maus.Core.Workshop.CoreCycleResult([new(0, 10, 0, false, true)], TimeSpan.FromMinutes(5), false, null, 0);
            },
        };
        shown = workshop;
        workshop.CpuLong = true;
        workshop.Section = WorkshopViewModel.SectionTests;
        workshop.IsActive = true;
        await Call(workshop, "RefreshActivityAsync");

        await Call(workshop, "RunCpuLevelAsync");
        Assert.True(startedBeforeTheDrives);
        Assert.StartsWith("Tous les cœurs ont tenu", workshop.CoreStatus, StringComparison.Ordinal);
    });

    /// <summary>Le PC a dormi pendant la mesure de la batterie : elle ne vaut plus rien. Une petite pause ne compte pas.</summary>
    [Fact]
    public void A_sleep_during_the_battery_measure_is_seen()
    {
        var before = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        Assert.False(WorkshopViewModel.SleptBetween(before, before.AddSeconds(5)));
        Assert.False(WorkshopViewModel.SleptBetween(before, before.AddSeconds(30)));
        Assert.True(WorkshopViewModel.SleptBetween(before, before.AddHours(2)));
    }

    /// <summary>Une veille pendant la mesure l'arrête et le dit ; sans veille, elle va au bout et donne l'autonomie.</summary>
    [Theory]
    [InlineData(true, "Le PC s'est mis en veille : mesure arrêtée. Relancez-la.")]
    [InlineData(false, "80 % → 75 % en 10 minutes.")]
    public void The_battery_measure_stops_when_the_pc_slept(bool sleeps, string expected) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        List<string> said = [];
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var pauses = 0;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            ReadBattery = () => new(true, true, pauses == 0 ? 80 : 75),
            BatteryClock = () => now,
            BatteryPause = (pause, _) =>
            {
                now += ++pauses == 3 && sleeps ? TimeSpan.FromHours(2) : pause;
                return Task.CompletedTask;
            },
            TestEnded = said.Add,
        };
        workshop.Stop(); // aucune mesure du vrai PC pendant ce test

        await Call(workshop, "MeasureBatteryAsync");

        Assert.StartsWith(expected, workshop.BatteryStatus, StringComparison.Ordinal);
        Assert.Equal(sleeps ? 3 : 120, pauses);
        Assert.False(workshop.IsBatteryMeasuring);
        Assert.StartsWith(expected, Assert.Single(said), StringComparison.Ordinal);
    });

    /// <summary>L'autonomie est une fourchette en heures entières : la charge n'est connue qu'au pour cent près.</summary>
    [Theory]
    [InlineData(80, 76, "entre 2 et 5 h, au même rythme.")]
    [InlineData(80, 79, "plus de 6 h, au même rythme. La baisse est trop faible pour être plus précis.")]
    [InlineData(20, 10, "moins de 1 h, au même rythme.")]
    [InlineData(6, 5, "La batterie n'a pas assez baissé en 10 minutes pour estimer l'autonomie.")]
    [InlineData(80, 80, "La batterie n'a pas assez baissé en 10 minutes pour estimer l'autonomie.")]
    public void The_battery_life_is_given_as_a_range(int first, int last, string expected) =>
        Assert.EndsWith(expected, WorkshopViewModel.BatteryText(first, last, TimeSpan.FromMinutes(10)), StringComparison.Ordinal);

    /// <summary>Un test pendant lequel Windows a noté une erreur du processeur ou de la mémoire ne sert pas de référence aux suivants.</summary>
    [Fact]
    public void A_score_with_a_hardware_error_is_not_kept_as_stable() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        var history = new Maus.Core.Workshop.BenchmarkHistory(Path.Combine(bench.Folder, "scores.json"));
        Maus.Core.Workshop.WheaCount? hardware = null;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ScoreHistory = history,
            ReadDrives = () => [], // jamais les vrais disques
            GpuProvider = new FakeCards(), // jamais la vraie carte
            ReadHardwareErrors = _ => hardware,
            RunCpuLoad = (options, _, _, _) => Task.FromResult(new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 6000, 0, false, null)),
        };
        workshop.CpuQuick = true;

        // Journal illisible, aucune erreur, liaison PCI Express seulement, processeur, mémoire vive ; puis « Tout tester ».
        foreach (var count in new Maus.Core.Workshop.WheaCount?[] { null, new(0, 0), new(0, 1), new(1, 0), new(1, 0, Memory: 1) })
        {
            hardware = count;
            await Call(workshop, "RunCpuLevelAsync");
        }

        await Call(workshop, "RunFullCheckAsync");
        Assert.Equal([true, true, true, false, false, false], history.Load().Select(e => e.Stable));
    });

    [Fact]
    public void A_card_that_refuses_the_test_does_not_end_the_full_check()
    {
        // Le bilan ne s'arrête que sur « Stopped » : l'utilisateur ou la sécurité.
        var refused = new Maus.Core.Workshop.VramTestResult("Carte de test", 0, 0, null, TimeSpan.Zero, true, "Direct3D refuse", false) { Refused = true };

        Assert.Equal(TestOutcome.Incomplete, WorkshopViewModel.VramOutcome(refused));
        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.VramOutcome(refused with { Errors = 3 }));
        Assert.Equal(TestOutcome.Stopped, WorkshopViewModel.VramOutcome(refused with { Refused = false }));
        Assert.Equal(TestOutcome.Incomplete, WorkshopViewModel.VramOutcome(new("Carte de test", 0, 0, null, TimeSpan.Zero, false, null, false)));
        Assert.Equal(TestOutcome.Good, WorkshopViewModel.VramOutcome(new("Carte de test", 1L << 30, 0, 10, TimeSpan.FromSeconds(3), false, null, false)));
    }

    private static Maus.Core.Engine.Broker.SensorReading Reading(double cpu = 10, params Maus.Core.Workshop.DiskActivity[] disks) =>
        new(new() { At = DateTimeOffset.Now, CpuPercent = cpu, DiskActivePercent = disks.Length == 0 ? 5 : disks.Max(d => d.ActivePercent), Disks = disks },
            new(false, null, false, null, false, null));

    /// <summary>Le test long : une seule question, qui porte tous les avertissements, et la durée choisie reste celle de l'utilisateur.</summary>
    [Fact]
    public void The_long_processor_test_asks_once_for_its_two_parts() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        var questions = new List<string>();
        var durations = new List<TimeSpan>();
        var steps = new List<string>();
        WorkshopViewModel? asked = null;
        var coreTests = 0;
        var errors = 0;
        Maus.Core.Workshop.WheaCount? hardware = new(0, 0);
        var accept = true;
        using var workshop = new WorkshopViewModel((_, text) =>
        {
            questions.Add(text);
            return accept;
        }, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ScoreHistory = new Maus.Core.Workshop.BenchmarkHistory(Path.Combine(bench.Folder, "scores.json")),
            ReadHardwareErrors = _ => hardware,
            RunCpuLoad = (options, _, _, _) =>
            {
                durations.Add(options.Duration);
                steps.Add(asked!.SeriesStep);
                return Task.FromResult(new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 100, errors, false, null));
            },
            RunCoreCycle = (_, _, _, _, _, _, _) =>
            {
                coreTests++;
                steps.Add(asked!.SeriesStep);
                return Task.FromResult(new Maus.Core.Workshop.CoreCycleResult([new(0, 10, 0, false, true)], TimeSpan.FromMinutes(5), false, null, 0));
            },
        };
        asked = workshop;
        workshop.CpuLong = true;
        workshop.CoreDuration = workshop.CoreDurations[2];

        // Refusé : rien ne part, et aucune autre question ne suit.
        accept = false;
        await Call(workshop, "RunCpuLevelAsync");
        Assert.Single(questions);
        Assert.Empty(durations);

        questions.Clear();
        accept = true;
        await Call(workshop, "RunCpuLevelAsync");
        Assert.Equal(["Étape 1 sur 2 · Processeur", "Étape 2 sur 2 · Cœur par cœur"], steps);
        Assert.False(workshop.HasSeriesStep);
        var question = Assert.Single(questions);
        Assert.Contains("15 minutes", question, StringComparison.Ordinal);
        Assert.Contains("un par un", question, StringComparison.Ordinal);
        Assert.Contains("5 minutes", question, StringComparison.Ordinal);
        Assert.Contains("Si le PC gèle ou redémarre", question, StringComparison.Ordinal);
        Assert.Contains("Enregistrez votre travail avant de commencer.", question, StringComparison.Ordinal);
        Assert.Contains("température dangereuse", question, StringComparison.Ordinal);
        Assert.Contains(Maus.Core.Legal.Disclaimer.TestReminder, question, StringComparison.Ordinal);
        Assert.Equal([TimeSpan.FromMinutes(15)], durations);
        Assert.Equal(1, coreTests);
        Assert.Same(workshop.CoreDurations[2], workshop.CoreDuration);

        // Première partie en erreur : la seconde ne part pas.
        errors = 1;
        await Call(workshop, "RunCpuLevelAsync");
        Assert.Equal(1, coreTests);

        // Erreur matérielle notée par Windows pendant la première partie : pareil, et ce n'est pas une réussite.
        errors = 0;
        hardware = new(1, 0);
        await Call(workshop, "RunCpuLevelAsync");
        Assert.Equal(1, coreTests);
        Assert.True(workshop.HasOutcome);
        Assert.False(workshop.OutcomeGood);
        Assert.False(workshop.OutcomeNeutral);
        Assert.Equal(workshop.CpuStatus, workshop.OutcomeText);

        // Journal illisible : aucune erreur trouvée, la seconde partie annoncée a bien lieu.
        hardware = null;
        await Call(workshop, "RunCpuLevelAsync");
        Assert.Equal(2, coreTests);
    });

    /// <summary>Un score n'est rapproché que d'un test de même durée et de même alimentation ; sinon, l'écran dit pourquoi.</summary>
    [Fact]
    public void A_processor_score_is_kept_with_its_duration_and_power() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var history = new Maus.Core.Workshop.BenchmarkHistory(Path.Combine(bench.Folder, "scores.json"));
        var unplugged = false;
        var changing = false;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ScoreHistory = history,
            ReadHardwareErrors = _ => new(0, 0),
            ReadBattery = () => new(true, changing ? unplugged = !unplugged : unplugged, 80),
            RunCpuLoad = (options, _, _, _) => Task.FromResult(new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 6000, 0, false, null)),
        };
        workshop.CpuQuick = true;
        Assert.False(workshop.HasScoreCurve);
        await Call(workshop, "RunCpuLevelAsync");
        Assert.DoesNotContain("omparaison", workshop.CpuStatus, StringComparison.Ordinal);

        // Un seul résultat ne fait pas une courbe : sa place n'est gardée qu'à partir du deuxième.
        Assert.Single(workshop.ScoreSeries);
        Assert.False(workshop.HasScoreCurve);
        List<string?> changed = [];
        workshop.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        await Call(workshop, "RunCpuLevelAsync");
        Assert.True(workshop.HasScoreCurve);
        Assert.Contains(nameof(workshop.HasScoreCurve), changed);
        Assert.Contains("% par rapport à vos mesures précédentes", workshop.CpuStatus, StringComparison.Ordinal);

        unplugged = true;
        await Call(workshop, "RunCpuLevelAsync");
        Assert.Contains("Pas de comparaison", workshop.CpuStatus, StringComparison.Ordinal);
        Assert.Equal([false, false, true], history.Load().Select(e => e.OnBattery));
        Assert.All(history.Load(), e => Assert.Equal(TimeSpan.FromMinutes(1), e.Duration));
        Assert.EndsWith("1 min · sur batterie", workshop.ScoreLines[0], StringComparison.Ordinal);

        // Chargeur branché ou débranché pendant le test : c'est cette raison qui est donnée.
        changing = true;
        await Call(workshop, "RunCpuLevelAsync");
        Assert.Null(history.Load()[^1].OnBattery);
        Assert.Contains("a changé pendant ce test", workshop.CpuStatus, StringComparison.Ordinal);
        Assert.Contains("a changé pendant ce test", workshop.ScoreTrend, StringComparison.Ordinal);
    });

    /// <summary>Une mesure ratée n'arrête pas l'enregistrement d'une partie, et il finit à l'heure même si plus rien ne répond.</summary>
    [Fact]
    public void A_session_recording_survives_a_failed_reading_and_ends_on_time() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var calls = 0;
        var broken = false;
        bench.Fake.Answers["SampleSensorsAsync"] = _ => ++calls == 2 || broken ? new TimeoutException("essai") : Reading();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store);
        var missed = false;
        workshop.PropertyChanged += (_, e) => missed |= e.PropertyName == nameof(workshop.SessionStatus) && workshop.SessionStatus.Contains("La dernière mesure a échoué", StringComparison.Ordinal);

        workshop.StartSessionCommand.Execute(null);
        await Until(() => workshop.SessionStatus.Contains(", 2 mesures", StringComparison.Ordinal));
        Assert.True(missed);
        Assert.True(workshop.IsRecording);

        broken = true;
        typeof(WorkshopViewModel).GetField("_recordLimit", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(workshop, TimeSpan.FromMilliseconds(1));
        await Until(() => !workshop.IsRecording);
        Assert.Contains("des mesures ont échoué", workshop.SessionStatus, StringComparison.Ordinal);
    });

    /// <summary>Un relevé relancé juste après l'arrêt du précédent attend la fin de ses images : leur ligne n'est jamais dans son bilan.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_new_recording_waits_for_the_frames_of_the_previous_one(bool fails) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => new TaskCompletionSource<Maus.Core.Engine.Broker.SensorReading>().Task;
        bench.Fake.Answers["ReadFramesAsync"] = _ => new Maus.Core.Engine.Broker.FrameReading(null, true);
        var frames = new TaskCompletionSource<Maus.Core.Workshop.FrameSummary?>();
        bench.Fake.Answers["StopFramesAsync"] = _ => frames.Task;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store);

        workshop.StartSessionCommand.Execute(null);
        await Until(() => workshop.IsRecording);

        // Comme avec toutes les fonctionnalités : ce relevé compte aussi les images.
        typeof(WorkshopViewModel).GetField("_frameCapture", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(workshop, true);
        workshop.StopSessionCommand.Execute(null);
        await Until(() => bench.Fake.Calls.Contains("StopFramesAsync"));

        workshop.StartSessionCommand.Execute(null);
        await Task.Delay(50);
        Assert.False(workshop.IsRecording);

        if (fails)
        {
            frames.SetException(new TimeoutException("essai"));
        }
        else
        {
            frames.SetResult(null);
        }

        await Until(() => workshop.IsRecording);
        await Task.Delay(50);
        Assert.Empty(workshop.SessionSummary);
        workshop.StopSessionCommand.Execute(null);
    });

    /// <summary>Bilan d'une partie dont les images ont été mesurées : une seule réponse à « qu'est-ce qui limite ».</summary>
    [Theory]
    [InlineData(0.98, 100, 60, "C'est elle qui limite", "Limité par le processeur")]
    [InlineData(0.5, 50, 99, "Elle attend souvent", "Limité par la carte graphique")]
    public void A_session_summary_never_gives_two_opposite_limits(double gpuBusy, double core, double card, string kept, string removed) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => new TaskCompletionSource<Maus.Core.Engine.Broker.SensorReading>().Task;
        bench.Fake.Answers["ReadFramesAsync"] = _ => new Maus.Core.Engine.Broker.FrameReading(null, false);
        var frames = new TaskCompletionSource<Maus.Core.Workshop.FrameSummary?>();
        bench.Fake.Answers["StopFramesAsync"] = _ => frames.Task;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store);
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

        workshop.StartSessionCommand.Execute(null);
        await Until(() => workshop.IsRecording);
        typeof(WorkshopViewModel).GetField("_frameCapture", Hidden)!.SetValue(workshop, true);
        var recording = (Maus.Core.Workshop.SessionRecording)typeof(WorkshopViewModel).GetField("_recording", Hidden)!.GetValue(workshop)!;
        for (var i = 0; i < 60; i++)
        {
            recording.Add(new() { At = DateTimeOffset.Now, CpuPercent = 30, CorePercents = [core], Gpus = [new("Carte d'essai", card, 60, null, null, null, null, null, null, null)] });
        }

        workshop.StopSessionCommand.Execute(null);
        await Until(() => workshop.HasSessionSummary);

        // En attendant les images, l'avis tiré des charges est le seul : il reste.
        Assert.Contains(removed, workshop.SessionSummary, StringComparison.Ordinal);
        frames.SetResult(new("jeu.exe", 5000, 90, 20, 25, gpuBusy, 0));
        await Until(() => workshop.SessionSummary.Contains("jeu.exe", StringComparison.Ordinal));
        Assert.Contains(kept, workshop.SessionSummary, StringComparison.Ordinal);
        Assert.DoesNotContain(removed, workshop.SessionSummary, StringComparison.Ordinal);
        Assert.Contains("Seuils de ce bilan", workshop.SessionSummary, StringComparison.Ordinal);
        Assert.Contains("Bornes de ce conseil", workshop.SessionSummary, StringComparison.Ordinal);
    });

    /// <summary>« Jamais une température figée présentée comme actuelle » : la fenêtre de surveillance le dit et efface ses valeurs.</summary>
    [Fact]
    public void The_monitor_clears_its_values_when_a_reading_fails() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var broken = false;
        bench.Fake.Answers["SampleSensorsAsync"] = _ => broken ? new TimeoutException("essai") : Reading();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store);
        using var monitor = new MonitorViewModel(workshop);
        workshop.IsMonitorOpen = true;
        await Until(() => monitor.Groups.Count > 0);
        Assert.Contains(monitor.Groups.SelectMany(g => g.Rows), r => r.Value != "—");

        broken = true;
        await Until(() => monitor.Status.Contains("MAUS réessaie", StringComparison.Ordinal));
        Assert.All(monitor.Groups.SelectMany(g => g.Rows), r => Assert.Equal("—", r.Value));
        Assert.DoesNotContain(workshop.Live.Alarms, a => a.Contains("le test s'arrêtera", StringComparison.Ordinal));

        broken = false;
        await Until(() => monitor.Groups.SelectMany(g => g.Rows).Any(r => r.Value != "—"));
        Assert.DoesNotContain("MAUS réessaie", monitor.Status, StringComparison.Ordinal);
    });

    /// <summary>Seul un relevé lancé à la main vaut une question à la fermeture : celui d'un test repart avec lui.</summary>
    [Fact]
    public void Only_a_recording_started_by_hand_is_worth_a_question() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Checkpoint = new MemoryCheckpoint() };
        workshop.Stop(); // aucune mesure pendant ce test
        using var monitor = new MonitorViewModel(workshop);
        using var cancellation = new CancellationTokenSource();

        await Call(workshop, "StartTestAsync", cancellation, Maus.Core.Workshop.TestTrace.Ram, false);
        Assert.True(monitor.IsRecording);
        Assert.False(monitor.IsRecordingByHand);
        await Call(workshop, "StopTestAsync");
        await Until(() => !monitor.IsRecording);

        monitor.StartRecordingCommand.Execute(null);
        Assert.True(monitor.IsRecordingByHand);
    });

    /// <summary>Journaux d'essai : les vrais ne sont pas lus.</summary>
    private sealed class FakeLogs(int correctedErrors = 0, Action? reading = null) : IEventLogReader
    {
        public IReadOnlyList<EventRecordInfo> Query(string logName, string? provider, IReadOnlyCollection<int> eventIds, DateTime since, int maxEvents = 200, bool includeMessage = false) => [];

        public IReadOnlyList<EventRecordInfo> ReadNew(EventLogCursor cursor, EventSelector selector)
        {
            reading?.Invoke();
            return cursor.LogName != "System" ? []
                : [.. Enumerable.Range(0, correctedErrors).Select(_ => new EventRecordInfo(17, "Microsoft-Windows-WHEA-Logger", DateTime.Now, new Dictionary<string, string>()))];
        }
    }

    /// <summary>Le bilan complet et le test long ont chacun un seul relevé, du premier test au dernier ; le bilan compte toutes les erreurs.</summary>
    [Theory]
    [InlineData("RunFullCheckAsync")]
    [InlineData("RunCpuLevelAsync")]
    public void A_series_of_tests_has_a_single_recording(string series) => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading() is var reading
            ? reading with { Snapshot = reading.Snapshot with { MemoryTotalBytes = 16L << 30, MemoryUsedBytes = 4L << 30 } }
            : null!;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            Checkpoint = new MemoryCheckpoint(),
            ScoreHistory = new Maus.Core.Workshop.BenchmarkHistory(Path.Combine(bench.Folder, "scores.json")),
            ReadDrives = () => [], // jamais les vrais disques
            GpuProvider = new FakeCards(), // jamais la vraie carte
            ReadHardwareErrors = _ => new(0, 0),
            RunCpuLoad = (options, _, _, _) => Task.FromResult(new Maus.Core.Workshop.CpuTestResult(1, options.Duration, 100, 0, false, null)),
            RunMemoryLoad = (options, _, _, _) => Task.FromResult(new Maus.Core.Workshop.MemoryTestResult(options.Bytes, 0, 10, 80, TimeSpan.FromSeconds(1), false)),
            RunCoreCycle = (_, _, _, _, _, _, _) =>
                Task.FromResult(new Maus.Core.Workshop.CoreCycleResult([new(0, 10, 0, false, true)], TimeSpan.FromMinutes(5), false, null, 0)),
        };
        workshop.CpuLong = true;
        using var monitor = new MonitorViewModel(workshop, new FakeLogs(correctedErrors: 250));
        var tests = 0;
        List<bool> recordings = [];
        workshop.PropertyChanged += (_, e) => tests += e.PropertyName == nameof(workshop.IsTesting) && workshop.IsTesting ? 1 : 0;
        monitor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(monitor.IsRecording))
            {
                recordings.Add(monitor.IsRecording);
            }
        };

        await Call(workshop, series);
        Assert.Equal(2, tests);
        await Until(() => monitor.HasRecordingSummary);
        Assert.Equal([true, false], recordings);
        Assert.False(workshop.IsTestRunning);
        Assert.StartsWith("Relevé terminé", monitor.RecordingStatus, StringComparison.Ordinal);
        Assert.Contains("250 erreur(s) matérielle(s)", monitor.RecordingSummary, StringComparison.Ordinal);
    });

    /// <summary>Fenêtre ouverte pendant un test : le relevé part tout de suite, et s'arrête avec le test.</summary>
    [Fact]
    public void A_monitor_opened_during_a_test_starts_its_recording() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => Reading();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Checkpoint = new MemoryCheckpoint() };
        using var cancellation = new CancellationTokenSource();
        await Call(workshop, "StartTestAsync", cancellation, Maus.Core.Workshop.TestTrace.Ram, false);
        using var monitor = new MonitorViewModel(workshop, new FakeLogs());

        // Tant que les journaux ne sont pas lus : le gris de l'indéterminé.
        Assert.Same(Controls.Palette.Grey, monitor.HardwareBrush);
        Assert.Same(Controls.Palette.Grey, monitor.WindowsBrush);
        Assert.False(monitor.IsRecording);

        await monitor.StartAsync();
        Assert.True(monitor.IsRecording);
        Assert.False(monitor.IsRecordingByHand);

        await Call(workshop, "StopTestAsync");
        await Until(() => monitor.HasRecordingSummary);
        Assert.False(monitor.IsRecording);
    });

    /// <summary>Un relevé commence pendant que le bilan du précédent se prépare : l'écran parle du nouveau, sans bilan d'un autre.</summary>
    [Fact]
    public void A_late_summary_never_replaces_the_next_recording() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using var release = new ManualResetEventSlim();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store) { Checkpoint = new MemoryCheckpoint() };
        workshop.Stop(); // aucune mesure pendant ce test
        using var monitor = new MonitorViewModel(workshop, new FakeLogs(reading: () => release.Wait(TimeSpan.FromSeconds(5))));

        monitor.StartRecordingCommand.Execute(null);
        var stopping = (Task)typeof(MonitorViewModel).GetMethod("StopRecordingAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(monitor, null)!;
        Assert.False(monitor.IsRecording);
        Assert.True(monitor.IsFinishingRecording);
        typeof(MonitorViewModel).GetMethod("StartRecording", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(monitor, [false]);
        release.Set();
        await stopping;

        Assert.False(monitor.IsFinishingRecording);
        Assert.True(monitor.IsRecording);
        Assert.False(monitor.HasRecordingSummary);
        Assert.Equal("Relevé en cours…", monitor.RecordingStatus);
    });

    /// <summary>Benchmark en cours : les boutons « Démarrer » sont éteints, et le disent.</summary>
    [Fact]
    public void A_running_benchmark_turns_the_start_buttons_off() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store);
        var said = 0;
        workshop.PropertyChanged += (_, e) => said += e.PropertyName == nameof(workshop.IsIdle) ? 1 : 0;
        void Running(bool value) => typeof(WorkshopViewModel).GetProperty(nameof(workshop.IsBenchmarkRunning))!.SetValue(workshop, value);

        Assert.True(workshop.IsIdle);
        Running(true);
        Assert.False(workshop.IsIdle);
        Running(false);
        Assert.True(workshop.IsIdle);
        Assert.Equal(2, said);
        Assert.Contains("un benchmark", Maus.App.Appearance.WhyDisabled.Reason(nameof(workshop.IsIdle)), StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    /// <summary>« Lire la mémoire » : l'écran dit que MAUS lit dès le début, même si la tension de la carte mère se fait attendre.</summary>
    [Fact]
    public void Reading_the_memory_is_said_before_the_voltage_arrives() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var board = new TaskCompletionSource<Maus.Core.Engine.Broker.SensorReading>();
        bench.Fake.Answers["SampleSensorsAsync"] = _ => board.Task;
        bench.Fake.Answers["ReadMemoryDetailsAsync"] = _ => new TimeoutException("essai");
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store);

        var reading = Call(workshop, "ReadMemoryWithDriverAsync");
        Assert.True(workshop.IsReadingMemory);
        Assert.StartsWith("Lecture en cours", workshop.MemoryStatus, StringComparison.Ordinal);

        board.SetException(new TimeoutException("essai"));
        await reading;
        Assert.False(workshop.IsReadingMemory);
        Assert.StartsWith("La lecture a échoué", workshop.MemoryStatus, StringComparison.Ordinal);
    });

    [Fact]
    public void The_live_disk_tile_names_the_busiest_disk_when_there_are_several()
    {
        var live = new LiveViewModel();
        live.Add(Reading(10, new Maus.Core.Workshop.DiskActivity("0 C:", 100), new Maus.Core.Workshop.DiskActivity("1 D:", 0)).Snapshot);
        Assert.Equal("100 %", live.Disk.Value);
        Assert.StartsWith("lecture ", live.Disk.Detail, StringComparison.Ordinal);
        Assert.EndsWith(" · le plus occupé : C:", live.Disk.Detail, StringComparison.Ordinal);

        live.Add(Reading(10, new Maus.Core.Workshop.DiskActivity("0 C:", 100)).Snapshot);
        Assert.DoesNotContain("le plus occupé", live.Disk.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void The_keyboard_test_shows_every_key_with_the_name_windows_gives_it()
    {
        Assert.Equal(System.Windows.Input.Key.F10, InputTestWindow.ShownKey(System.Windows.Input.Key.System, System.Windows.Input.Key.F10));
        Assert.Equal(System.Windows.Input.Key.LeftAlt, InputTestWindow.ShownKey(System.Windows.Input.Key.System, System.Windows.Input.Key.LeftAlt));
        Assert.Equal(System.Windows.Input.Key.A, InputTestWindow.ShownKey(System.Windows.Input.Key.A, System.Windows.Input.Key.None));

        // Code 0x1C : Entrée ; la même, étendue, sur le pavé numérique.
        var enter = Maus.Core.Workshop.KeyNames.ScanCode(0x001C0001);
        var numericEnter = Maus.Core.Workshop.KeyNames.ScanCode(0x011C0001);
        Assert.NotEqual(enter, numericEnter);
        Assert.NotEqual("Return", InputTestWindow.KeyName(System.Windows.Input.Key.Return, enter));
        Assert.NotEqual(InputTestWindow.KeyName(System.Windows.Input.Key.Return, enter), InputTestWindow.KeyName(System.Windows.Input.Key.Return, numericEnter));

        // Sans code de touche, le nom de WPF reste.
        Assert.Equal("F10", InputTestWindow.KeyName(System.Windows.Input.Key.F10, 0));
    }

    [Fact]
    public void The_texts_about_the_rights_and_the_fixes_promise_nothing_too_wide()
    {
        Assert.Contains("peuvent être annulées, sauf mention contraire", Ui.Tagline, StringComparison.Ordinal);
        Assert.Contains("peut être annulée, sauf mention contraire", Ui.AboutMadeBy, StringComparison.Ordinal);
        Assert.Contains("peuvent être annulées, sauf mention contraire", MainViewModel.VerificationFailedText, StringComparison.Ordinal);

        // Un outil gris peut attendre un audit et non les droits.
        Assert.Contains("certaines options grisées", Ui.LimitedModeBanner, StringComparison.Ordinal);
        Assert.Contains("Certaines options grisées", Ui.TipLimitedMode, StringComparison.Ordinal);

        // L'offre de droits et l'accueil simple disent la même chose de la fenêtre qui va s'ouvrir.
        Assert.StartsWith("La fenêtre de Windows affichera", Views.ElevationOfferWindow.UnsignedText, StringComparison.Ordinal);
        Assert.EndsWith(Views.ElevationOfferWindow.UnsignedText, Views.ElevationOfferWindow.FullTextHere, StringComparison.Ordinal);
    }

    [Fact]
    public void The_keyboard_test_says_which_keys_never_reach_the_window() => UiThread.Run(() =>
    {
        var window = new InputTestWindow();
        var content = (System.Windows.Controls.Panel)((System.Windows.Controls.ScrollViewer)window.Content).Content;
        var intro = ((System.Windows.Controls.TextBlock)content.Children[0]).Text;

        Assert.Contains("Fn", intro, StringComparison.Ordinal);
        Assert.Contains("réservés à Windows", intro, StringComparison.Ordinal);
        Assert.Contains("même s'ils fonctionnent", intro, StringComparison.Ordinal);

        // Tab et Échap s'affichent comme les autres touches : la façon de sortir est écrite juste dessous.
        Assert.Equal("Pour fermer cette fenêtre au clavier : Alt + F4.", ((System.Windows.Controls.TextBlock)content.Children[1]).Text);
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public void The_mouse_rate_is_given_only_once_the_mouse_has_moved()
    {
        Assert.Equal("Souris : bougez-la vite pour mesurer son rythme.", InputTestWindow.RateText(0));
        Assert.Equal("Souris : elle envoie sa position jusqu'à 125 fois par seconde.", InputTestWindow.RateText(125));
    }

    [Fact]
    public void The_mouse_test_counts_its_five_buttons_apart() =>
        Assert.Equal([0, 1, 2, 3, 4], new[]
        {
            System.Windows.Input.MouseButton.Left, System.Windows.Input.MouseButton.Right, System.Windows.Input.MouseButton.Middle,
            System.Windows.Input.MouseButton.XButton1, System.Windows.Input.MouseButton.XButton2,
        }.Select(InputTestWindow.CounterOf));

    [Fact]
    public void Software_updates_can_all_be_unchecked_and_the_button_follows()
    {
        var selection = new SoftwareSelection(
        [
            new("Lecteur vidéo", "Exemple.Lecteur", "1.0", "1.1"),
            new("Traitement de texte", "Exemple.Texte", "2.0", "2.1"),
            new("Nom coupé", "Exemple.Nom…", "3.0", "3.1"),
        ]);
        var told = new List<string?>();
        selection.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        // Tout reste coché d'avance, sauf ce que winget ne sait pas viser.
        Assert.Equal(2, selection.Selected.Count);
        Assert.Equal("Mettre à jour la sélection (2)", selection.UpdateLabel);

        var seen = 0;
        selection.Choices[0].PropertyChanged += (_, e) => seen += e.PropertyName == nameof(SoftwareChoice.IsChecked) ? 1 : 0;
        selection.CheckAll(false);
        Assert.Equal(1, seen);
        Assert.Empty(selection.Selected);
        Assert.False(selection.HasCheckedSoftware);
        Assert.Contains(nameof(SoftwareSelection.HasCheckedSoftware), told);
        Assert.Contains(nameof(SoftwareSelection.UpdateLabel), told);

        selection.CheckAll(true);
        Assert.Equal(2, selection.Selected.Count);
    }

    [Fact]
    public void Maus_in_the_list_of_updates_says_where_its_new_version_is()
    {
        var maus = new SoftwareChoice(new("MAUS", "terminatormdel101.maus", "1.0", "1.1"));
        Assert.False(maus.CanUpdate);
        Assert.False(maus.IsChecked);
        Assert.StartsWith("1.0 → 1.1 · c'est MAUS lui-même", maus.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("tronqué", maus.Detail, StringComparison.Ordinal);
        Assert.Contains(TestBench.Shown("« " + Ui.AboutTitle + " »"), TestBench.Shown(maus.Detail), StringComparison.Ordinal);
        Assert.Contains(TestBench.Shown("« " + Ui.CheckNewVersion + " »"), TestBench.Shown(maus.Detail), StringComparison.Ordinal);

        var cut = new SoftwareChoice(new("Nom coupé", "Exemple.Nom…", "3.0", "3.1"));
        Assert.False(cut.CanUpdate);
        Assert.Contains("identifiant tronqué par winget", cut.Detail, StringComparison.Ordinal);

        // Une seule infobulle pour les deux cas : elle renvoie à la raison écrite sous le nom, sans en donner une autre.
        var tooltip = Maus.App.Appearance.WhyDisabled.Reason(nameof(SoftwareChoice.CanUpdate));
        Assert.Contains("sous son nom", tooltip, StringComparison.Ordinal);
        Assert.DoesNotContain("winget", tooltip, StringComparison.Ordinal);
    }

    [Fact]
    public void The_help_of_a_fix_gives_what_its_card_shows()
    {
        var row = new ChangeViewModel(TestBench.Change("M06.a", warning: "Avertissement") with { Risk = "Risque" });
        Assert.Equal(string.Join(" ", row.Description, row.Risk, row.Warning), row.Help);

        var told = new List<string?>();
        row.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        row.AppliedOn = DateTimeOffset.Now;
        Assert.EndsWith(row.ComeBackNote, row.Help, StringComparison.Ordinal);
        Assert.Contains(nameof(ChangeViewModel.Help), told);

        Assert.Equal("Explication", new ChangeViewModel(TestBench.Change("M06.b")).Help);
    }

    /// <summary>10,5 points sur le papier, et un long texte tient sur plusieurs pages A4.</summary>
    [Fact]
    public void The_printed_page_is_large_enough_to_read() => UiThread.Run(() =>
    {
        var document = ReportPrinter.Layout(string.Join(Environment.NewLine, Enumerable.Repeat("Une ligne du dossier, assez longue pour passer à la suivante sur une page de papier ordinaire, sans rien perdre au bout.", 120)), 794, 1123);
        Assert.Equal(10.5, document.FontSize * 72 / 96);

        var pages = ((System.Windows.Documents.IDocumentPaginatorSource)document).DocumentPaginator;
        pages.ComputePageCount();
        Assert.InRange(pages.PageCount, 2, 8);
        Assert.Equal(794, pages.GetPage(0).Size.Width);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_copy_with_nothing_to_copy_says_so() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store);
        workshop.CopyDriversCommand.Execute(null);
        workshop.CopyInventoryCommand.Execute(null);
        workshop.OpenCurrentFolderCommand.Execute(null);

        Assert.StartsWith("Rien à copier", workshop.DriversStatus, StringComparison.Ordinal);
        Assert.StartsWith("Rien à copier", workshop.InventoryStatus, StringComparison.Ordinal);
        Assert.StartsWith("Aucun dossier à ouvrir", workshop.ScanStatus, StringComparison.Ordinal);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_driver_list_that_could_not_be_read_is_not_called_pending() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        var pending = new TaskCompletionSource<Maus.Core.Engine.Broker.DriversReading>();
        bench.Fake.Answers["ReadDriversAsync"] = _ => pending.Task;
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store);

        workshop.RefreshDriversCommand.Execute(null);
        workshop.CopyDriversCommand.Execute(null);
        Assert.Contains("pas encore lue", workshop.DriversStatus, StringComparison.Ordinal);

        pending.SetException(new TimeoutException("essai"));
        await Until(() => !workshop.IsReadingDrivers);
        workshop.CopyDriversCommand.Execute(null);
        Assert.Contains("n'a pas pu être lue", workshop.DriversStatus, StringComparison.Ordinal);
    });

    /// <summary>Un écran virtuel vient après les cartes et porte son nom ; les codes restent en mode technicien, sauf « non signé ».</summary>
    [Fact]
    public void The_driver_cards_put_the_real_card_first_and_keep_the_codes_apart() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["ReadDriversAsync"] = _ => new Maus.Core.Engine.Broker.DriversReading(
            [
                new("Affichage d'essai", "DISPLAY", Maus.Core.Workshop.DriverGroup.Graphics, @"ROOT\DISPLAY\0000", "1.0", null, "Test", "Test", "oem2.inf", false, null),
                new("Carte d'essai", "DISPLAY", Maus.Core.Workshop.DriverGroup.Graphics, @"PCI\ESSAI", "1.0", new DateTime(2017, 7, 20), "Test", "Test", "oem1.inf", true, "Test"),
            ],
            new Maus.Core.Hardware.HardwareProfile());
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store);
        await Call(workshop, "LoadDriversAsync");

        Assert.Equal(["Carte d'essai", "Affichage d'essai (écran virtuel, créé par un logiciel)"], workshop.GraphicsDrivers.Select(d => d.Title));
        Assert.Equal(["Écrans virtuels", "Cartes graphiques"], workshop.DriverRows.Select(r => r.Group));
        Assert.Equal(["Version du pilote", "Date du pilote", "Éditeur"], workshop.GraphicsDrivers[0].Lines.Select(l => l.Label));
        Assert.Equal(["Fabricant", "Paquet du pilote", "Signature", "Identifiant du périphérique"], workshop.GraphicsDrivers[0].TechnicianLines.Select(l => l.Label));
        Assert.Contains(workshop.GraphicsDrivers[1].Lines, l => l is { Label: "Signature", Value: "non signé" });
        Assert.StartsWith("2 pilotes · ", workshop.DriversSummary, StringComparison.Ordinal);
        Assert.EndsWith("l'âge seul n'est pas un défaut", workshop.DriversSummary, StringComparison.Ordinal);
    });

    /// <summary>Autorisation refusée pendant le point de restauration : rien n'est supprimé, et la page ne reste pas sur « en cours ».</summary>
    [Fact]
    public void A_refused_restore_point_leaves_the_driver_and_says_so() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        bench.Fake.Answers["CreateDriverRestorePointAsync"] = _ => new Maus.Core.Engine.Broker.EngineDeclinedException("essai");
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store);
        var gpu = new Maus.Core.Workshop.DriverEntry("Carte d'essai", "DISPLAY", Maus.Core.Workshop.DriverGroup.Graphics, @"PCI\ESSAI", "1.0", null, "Test", "Test", "oem1.inf", true, "Test");

        await Assert.ThrowsAsync<Maus.Core.Engine.Broker.EngineDeclinedException>(() => Call(workshop, "RunGraphicsDriverActionAsync", Maus.Core.Workshop.GraphicsDriverAction.Remove, gpu));
        Assert.Equal("Suppression annulée : aucun pilote n'a été touché.", workshop.DriversStatus);
        Assert.False(workshop.IsCreatingRestorePoint);
        Assert.DoesNotContain("RunToolAsync", bench.Fake.Calls);
    });

    private sealed class FakeWifi : Maus.Core.Modules.M18Network.IWifiSource
    {
        public Maus.Core.Modules.M18Network.WifiReading Read() => new(new(80, 100, 100, 8, 36), [], false);
    }

    private static async Task Until(Func<bool> done)
    {
        for (var wait = 0; wait < 500 && !done(); wait++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    [Fact]
    public void The_wifi_walk_and_the_battery_measure_can_be_stopped() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        List<string> said = [];
        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            WifiSignal = new FakeWifi(),
            ReadGateway = () => null,
            ReadBattery = () => new(true, true, 80),
            TestEnded = said.Add,
        };

        // Le bouton « Arrêter » répond pendant la mesure, puis « Démarrer » revient.
        Assert.False(workshop.HasWifiCurve);
        workshop.StartWifiWalkCommand.Execute(null);
        workshop.StartBatteryCommand.Execute(null);
        await Until(() => workshop.WifiSeries.Length > 0);
        Assert.Equal(workshop.WifiSeries.Length > 1, workshop.HasWifiCurve);
        Assert.True(workshop.IsWifiWalking);
        Assert.True(workshop.IsBatteryMeasuring);
        Assert.True(workshop.StopWifiWalkCommand.CanExecute(null));
        Assert.True(workshop.StopBatteryCommand.CanExecute(null));

        workshop.StopWifiWalkCommand.Execute(null);
        workshop.StopBatteryCommand.Execute(null);
        await Until(() => workshop.IsNotWifiWalking && workshop.IsNotBatteryMeasuring);
        Assert.Equal("Balade terminée.", workshop.WifiWalkStatus);
        Assert.Equal("Mesure arrêtée.", workshop.BatteryStatus);
        Assert.Equal(["Mesure arrêtée."], said);
        Assert.True(workshop.StartWifiWalkCommand.CanExecute(null));

        // Fenêtre fermée ou langue changée : rien ne continue derrière.
        workshop.StartWifiWalkCommand.Execute(null);
        workshop.StartBatteryCommand.Execute(null);
        await Until(() => workshop.IsWifiWalking && workshop.IsBatteryMeasuring);
        workshop.Stop();
        await Until(() => workshop.IsNotWifiWalking && workshop.IsNotBatteryMeasuring);
        Assert.Equal("Balade terminée.", workshop.WifiWalkStatus);
    });

    [Fact]
    public void A_forgotten_wifi_walk_ends_by_itself_and_says_so() => UiThread.Run(async () =>
    {
        using var bench = new TestBench();
        using (var usual = new WorkshopViewModel((_, _) => true, bench.Store))
        {
            Assert.Equal(TimeSpan.FromMinutes(15), usual.WifiWalkLimit);
        }

        using var workshop = new WorkshopViewModel((_, _) => true, bench.Store)
        {
            WifiSignal = new FakeWifi(),
            ReadGateway = () => null,
            WifiWalkLimit = TimeSpan.FromMilliseconds(300),
        };

        workshop.StartWifiWalkCommand.Execute(null);
        await Until(() => workshop.WifiSeries.Length > 0);
        await Until(() => workshop.IsNotWifiWalking);
        Assert.StartsWith("Balade terminée au bout de", workshop.WifiWalkStatus, StringComparison.Ordinal);
    });

    /// <summary>Deux gestes différents portent deux noms : l'audit de l'accueil ne change rien, les tests font chauffer le PC.</summary>
    [Fact]
    public void The_hardware_tests_do_not_share_the_name_of_the_home_button()
    {
        Assert.Equal("Tester mon PC", SimpleHomeViewModel.TestButtonText);
        Assert.Equal("Tester le matériel", Ui.TestPcTitle);
    }

    [Fact]
    public void The_usb_test_gives_a_verdict_when_the_drive_answers_with_an_error()
    {
        const long Planned = 4L << 20;
        var refused = WorkshopViewModel.UsbVerdict(new(2L << 20, 2L << 20, false) { WriteFailed = true }, Planned, Planned);
        var unreadable = WorkshopViewModel.UsbVerdict(new(Planned, 1L << 20, false) { ReadFailed = true, LeftFiles = 2 }, Planned, Planned);
        var good = WorkshopViewModel.UsbVerdict(new(Planned, Planned, false), Planned, Planned);
        var stopped = WorkshopViewModel.UsbVerdict(new(1L << 20, 0, true), Planned, Planned);

        Assert.Equal(TestOutcome.Problem, refused.Outcome);
        Assert.Contains("refusé d'écrire", refused.Text, StringComparison.Ordinal);
        Assert.Contains("retirée pendant le test", refused.Text, StringComparison.Ordinal);
        Assert.Equal(TestOutcome.Problem, unreadable.Outcome);
        Assert.Contains("erreur à la relecture", unreadable.Text, StringComparison.Ordinal);
        Assert.Contains("2 fichier(s) MAUS-capacite", unreadable.Text, StringComparison.Ordinal);
        Assert.Equal(TestOutcome.Good, good.Outcome);
        Assert.Equal(TestOutcome.Stopped, stopped.Outcome);
    }

    /// <summary>La relecture s'arrête à la première différence : la suite n'a pas été relue, et la phrase le dit.</summary>
    [Fact]
    public void The_usb_test_only_reports_what_it_has_read_back()
    {
        var (outcome, text) = WorkshopViewModel.UsbVerdict(new(2L << 30, 0, false) { WriteFailed = true }, 4L << 30, 4L << 30);

        Assert.Equal(TestOutcome.Problem, outcome);
        Assert.Contains("une donnée fausse après 0 ", text, StringComparison.Ordinal);
        Assert.Contains("sur 2 Go écrits", text, StringComparison.Ordinal);
        Assert.Contains("n'a pas relu la suite", text, StringComparison.Ordinal);
        Assert.DoesNotContain("seuls", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_partly_tested_usb_stick_is_never_called_verified()
    {
        const long Tested = 2L << 30;

        var partly = WorkshopViewModel.UsbVerdict(new(Tested, Tested, false), Tested, 64L << 30);
        Assert.Equal(TestOutcome.Incomplete, partly.Outcome);
        Assert.StartsWith("2 Go testés sur 64 Go", partly.Text, StringComparison.Ordinal);
        Assert.Contains("seuil qu'il a choisi", partly.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Capacité vérifiée", partly.Text, StringComparison.Ordinal);

        // Une erreur reste un problème, quelle que soit la part testée ; une clé vide garde sa coche.
        Assert.Equal(TestOutcome.Problem, WorkshopViewModel.UsbVerdict(new(Tested, 1L << 30, false), Tested, 64L << 30).Outcome);
        Assert.Equal(TestOutcome.Good, WorkshopViewModel.UsbVerdict(new(62L << 30, 62L << 30, false), 62L << 30, 64L << 30).Outcome);
    }

    private sealed class NoActions : IFindingActions
    {
        public Task AcknowledgeAsync(string moduleId, Finding finding, bool acknowledge) => Task.CompletedTask;

        public bool CanFix(Finding finding) => false;

        public void Fix(Finding finding)
        {
        }

        public void SetModuleAudited(string moduleId, bool audited)
        {
        }
    }

    private static FindingViewModel View(Finding finding) => new(finding, "M11", new NoActions());

    [Theory]
    [InlineData(null, false, "Simple information, rien à faire.")]
    [InlineData("Un conseil.", false, "Simple information, avec un conseil à lire.")]
    [InlineData("Marqué « voulu ».", true, "Simple information, rien à faire.")]
    public void An_information_with_advice_does_not_say_there_is_nothing_to_do(string? advice, bool wanted, string help) =>
        Assert.Equal(help, View(new Finding
        {
            Id = "M08.bios-age",
            Title = "t",
            Status = FindingStatus.Info,
            Explanation = "e",
            Advice = advice,
            AcknowledgedFrom = wanted ? FindingStatus.Improvable : null,
        }).StatusHelp);

    private static Maus.Core.Workshop.ProcessSample Process(int pid, double cpu, DateTime start, string? path = null) =>
        new(pid, "p" + pid.ToString(System.Globalization.CultureInfo.InvariantCulture), path, cpu, 0, 1048576, 0, null, 1, start);

    /// <summary>Une barre trop courte ne serait qu'un point à côté du chiffre : sous 10 %, le chiffre suffit.</summary>
    [Theory]
    [InlineData(3.2, 0)]
    [InlineData(50, 30)]
    [InlineData(150, 60)]
    public void The_processor_bar_of_a_process_is_never_a_dot(double cpu, double width) =>
        Assert.Equal(width, new ProcessRowViewModel(Process(1, cpu, default), Maus.Core.Workshop.ProcessCatalog.Default, Maus.Core.Workshop.SystemFolders.Current).CpuBar);

    [Fact]
    public void A_process_read_again_keeps_its_row_and_only_its_values_change()
    {
        var state = new Maus.App.ViewModels.Workshop.ProcessListState();
        var (catalog, folders) = (Maus.Core.Workshop.ProcessCatalog.Default, Maus.Core.Workshop.SystemFolders.Current);
        var start = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc);
        state.Show([Process(1, 10, start), Process(2, 5, start), Process(3, 1, start)], catalog, folders);
        var (one, two) = (state.Rows[0], state.Rows[1]);
        var changed = new List<string?>();
        one.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var cleared = false;
        state.Rows.CollectionChanged += (_, e) => cleared |= e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset;

        // Le 2 passe devant, le 3 disparaît, un 4 arrive, et le PID 1 reste le même processus.
        state.Show([Process(2, 50, start), Process(1, 20, start), Process(4, 1, start)], catalog, folders);

        Assert.False(cleared);
        Assert.Equal([2, 1, 4], state.Rows.Select(r => r.Pid));
        Assert.Same(two, state.Rows[0]);
        Assert.Same(one, state.Rows[1]);
        Assert.Contains(nameof(one.Cpu), changed);
        Assert.DoesNotContain(nameof(one.Memory), changed);
    }

    [Fact]
    public void The_explanation_of_a_process_follows_its_path_when_it_arrives_late()
    {
        var state = new Maus.App.ViewModels.Workshop.ProcessListState();
        var (catalog, folders) = (Maus.Core.Workshop.ProcessCatalog.Default, Maus.Core.Workshop.SystemFolders.Current);
        var process = Process(1, 10, new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc)) with { Name = "svchost.exe" };
        state.Show([process], catalog, folders);
        var row = state.Rows.Single();
        Assert.Contains("Hôte de services", row.What, StringComparison.Ordinal);
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        state.Show([process with { Path = @"C:\Users\x\AppData\Roaming\svchost.exe" }], catalog, folders);

        Assert.Same(row, state.Rows.Single());
        Assert.Contains("votre antivirus", row.What, StringComparison.Ordinal);
        Assert.Contains(nameof(row.What), changed);
        Assert.Contains(nameof(row.Category), changed);
        Assert.Contains(nameof(row.Publisher), changed);
    }

    [Theory]
    [InlineData(0, 100, 120, true)]
    [InlineData(0, 100, -120, false)]
    [InlineData(100, 100, -120, true)]
    [InlineData(100, 100, 120, false)]
    [InlineData(50, 100, 120, false)]
    public void The_wheel_passes_to_the_page_only_at_the_edge_of_a_list(double offset, double scrollable, int delta, bool expected) =>
        Assert.Equal(expected, Maus.App.Controls.WheelChain.IsAtEdge(offset, scrollable, delta));

    [Fact]
    public void An_idle_stop_is_explained_in_the_limited_banner() =>
        Assert.Contains("15 minutes", Maus.App.ViewModels.ElevationState.WithClosedNote("Mode limité."), StringComparison.Ordinal);

    [Theory]
    [InlineData(false, true, false, false, 0, true)] // arrêt normal que personne n'a demandé
    [InlineData(false, true, false, true, 0, false)] // « Refermer les droits »
    [InlineData(false, true, false, false, 3, false)] // autre arrêt : sa propre explication, ou aucune
    [InlineData(false, true, false, false, null, false)] // code inconnu
    [InlineData(false, false, false, false, 0, false)] // les droits n'étaient pas ouverts
    [InlineData(true, false, false, false, 0, true)] // déjà dit : la phrase reste
    [InlineData(true, false, true, false, 0, false)] // droits rouverts
    [InlineData(false, true, true, false, 0, false)]
    public void The_banner_says_the_rights_closed_alone_only_when_they_did(bool before, bool wasFull, bool isFull, bool closeAsked, int? exitCode, bool expected) =>
        Assert.Equal(expected, Maus.App.ViewModels.ElevationState.ClosedAlone(before, wasFull, isFull, closeAsked, exitCode));

    [Fact]
    public void A_copy_outside_the_store_warns_about_the_unknown_publisher()
    {
        Assert.True(Maus.App.Views.ElevationOfferWindow.IsUnsignedCopy(@"C:\Program Files\MAUS\MAUS.exe"));
        Assert.False(Maus.App.Views.ElevationOfferWindow.IsUnsignedCopy(@"C:\Program Files\WindowsApps\MAUS_1\MAUS.exe"));
    }

    [Fact]
    public void The_opening_screen_promises_no_more_than_the_fixes_keep() =>
        Assert.DoesNotContain("toujours annulables", Maus.App.Views.ElevationOfferWindow.FullText, StringComparison.Ordinal);

    [Fact]
    public void Never_asking_again_says_that_maus_will_open_in_limited_mode() => UiThread.Run(() =>
    {
        var box = Maus.App.Views.ElevationOfferWindow.DontAskBox();

        Assert.Contains("mode limité", System.Windows.Automation.AutomationProperties.GetName(box), StringComparison.Ordinal);
        Assert.Equal(System.Windows.TextWrapping.Wrap, Assert.IsType<System.Windows.Controls.TextBlock>(box.Content).TextWrapping);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_reused_pid_is_another_process_and_gets_a_new_row()
    {
        var state = new Maus.App.ViewModels.Workshop.ProcessListState();
        var (catalog, folders) = (Maus.Core.Workshop.ProcessCatalog.Default, Maus.Core.Workshop.SystemFolders.Current);
        var start = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc);
        state.Show([Process(1, 10, start)], catalog, folders);
        var first = state.Rows[0];

        state.Show([Process(1, 10, start.AddMinutes(5))], catalog, folders);

        Assert.Single(state.Rows);
        Assert.NotSame(first, state.Rows[0]);
    }

    [Fact]
    public void A_finding_shows_the_value_read_and_the_expected_one()
    {
        var view = View(TestBench.Finding("M11.x"));

        Assert.Equal(("valeur lue", "valeur attendue"), (view.Found, view.Expected));
        Assert.True(view.HasExpected);
        Assert.False(view.IsFoundCut);
        Assert.Equal(TestBench.Shown("Constaté : valeur lue\nAttendu : valeur attendue"), view.Values);
        Assert.Contains("M11.x", view.Identity, StringComparison.Ordinal);

        var alone = View(TestBench.Finding("M11.x") with { Expected = null });
        Assert.False(alone.HasExpected);
        Assert.Equal(TestBench.Shown("Constaté : valeur lue"), alone.Values);
        Assert.False(View(TestBench.Finding("M11.x") with { Current = null }).HasValues);
    }

    /// <summary>Une longue liste ne remplit pas la carte : son début sous le titre, le texte entier sous « Détails techniques ».</summary>
    [Fact]
    public void A_long_value_is_cut_under_the_title_and_whole_in_the_details()
    {
        var list = string.Join(", ", Enumerable.Range(1, 60).Select(i => "Logiciel" + i));
        var view = View(TestBench.Finding("M20.x") with { Current = list });

        Assert.True(view.IsFoundCut);
        Assert.InRange(view.Found.Length, 200, 300);
        Assert.EndsWith("…", view.Found, StringComparison.Ordinal);
        Assert.StartsWith(view.Found[..^1] + ",", list, StringComparison.Ordinal);
        Assert.Contains(list, view.Values, StringComparison.Ordinal);

        // Un texte sans espace se coupe aussi, sans séparer les deux moitiés d'un signe.
        var path = View(TestBench.Finding("M20.x") with { Current = new string('a', 298) + "\U0001F600" + new string('b', 40) });
        Assert.Equal(new string('a', 298) + "…", path.Found);
    }

    /// <summary>La pastille d'une correction dit d'abord le choix conseillé, puis le nom du module qui a vu le problème ; son code ne reste que dans l'infobulle et les titres de groupe.</summary>
    [Fact]
    public void A_change_names_its_module_without_its_code()
    {
        var row = new ChangeViewModel(TestBench.Change("M06.a"));

        Assert.Equal(TestBench.Shown("Recommandé  ·  signalé par : Interface et effets visuels"), row.Badges);
        Assert.DoesNotContain("M06", row.Badges, StringComparison.Ordinal);

        // L'Explorateur redémarre avec la session : la carte le dit avec des mots connus.
        var explorer = new ChangeViewModel(TestBench.Change("M06.b") with { Effect = Maus.Core.Fixes.ChangeEffect.ExplorerRestart });
        Assert.Contains("  ·  effet à la prochaine ouverture de session  ·  ", explorer.Badges, StringComparison.Ordinal);
        Assert.DoesNotContain("Explorateur", explorer.Badges, StringComparison.Ordinal);
    }

    /// <summary>Texte d'accueil des points de restauration : droits ouverts, il ne renvoie pas à un bouton qui n'est plus à l'écran.</summary>
    [Fact]
    public void The_restore_points_card_only_asks_for_rights_that_are_missing() => UiThread.Run(() =>
    {
        Assert.Contains("« Toutes les fonctionnalités »", MainViewModel.RestorePointsIntro(full: false), StringComparison.Ordinal);
        Assert.DoesNotContain("Toutes les fonctionnalités", MainViewModel.RestorePointsIntro(full: true), StringComparison.Ordinal);
        Assert.Contains("« Afficher les points » les liste.", MainViewModel.RestorePointsIntro(full: true), StringComparison.Ordinal);

        // L'outil de Windows remet tout le PC à une date passée : pour une correction de MAUS, la carte renvoie à la liste de la page.
        Assert.EndsWith("utilisez plutôt « " + Ui.ShowMyFixes + " ».", MainViewModel.RestorePointsIntro(full: false), StringComparison.Ordinal);
        Assert.EndsWith("utilisez plutôt la liste des corrections, sur cette même page.", MainViewModel.RestorePointsIntro(full: true), StringComparison.Ordinal);

        using var bench = new TestBench();
        Assert.Equal(TestBench.Shown(MainViewModel.RestorePointsIntro(ElevationState.Current.IsFull)), bench.ViewModel.RestorePointsText);
        return Task.CompletedTask;
    });

    /// <summary>L'en-tête compte ce que le dernier plan propose de nouveau comme les lignes le disent : des corrections, pas des valeurs.</summary>
    [Fact]
    public void A_session_counts_apart_the_fixes_that_are_no_longer_in_place()
    {
        string Summary(params string[] comeBack) => new SessionViewModel(
            SessionWith(Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Reverted),
            (_, _) => Task.CompletedTask,
            comeBack: comeBack.ToHashSet(StringComparer.Ordinal)).Summary;

        Assert.StartsWith("3 valeurs en place, 1 valeur restaurée ·", Summary(), StringComparison.Ordinal);
        Assert.StartsWith("1 correction n'est plus en place, 2 autres valeurs en place, 1 valeur restaurée ·", Summary("M06.0"), StringComparison.Ordinal);
        Assert.StartsWith("3 corrections ne sont plus en place, 1 valeur restaurée ·", Summary("M06.0", "M06.1", "M06.2"), StringComparison.Ordinal);

        // Une valeur déjà annulée n'est pas comptée deux fois.
        Assert.StartsWith("3 valeurs en place, 1 valeur restaurée ·", Summary("M06.3"), StringComparison.Ordinal);

        // Une correction de trois valeurs compte pour une : l'audit ne dit pas lesquelles sont revenues.
        var three = SessionWith(Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied);
        var one = new SessionViewModel(
            new Maus.Core.Fixes.JournalSession
            {
                Id = "s",
                CreatedAt = three.CreatedAt,
                Entries = [.. three.Entries.Select(e => new Maus.Core.Fixes.JournalEntry { ChangeId = "M06.0", ModuleId = "M06", ChangeTitle = "Correction", Key = e.Key, State = e.State })],
            },
            (_, _) => Task.CompletedTask,
            comeBack: new HashSet<string>(StringComparer.Ordinal) { "M06.0" });
        Assert.StartsWith("1 correction n'est plus en place ·", one.Summary, StringComparison.Ordinal);
    }

    /// <summary>Le titre d'une séance ne dit pas « annulable » au-dessus d'une ligne qui dit que plus rien n'est en place. Ce qui reste à vérifier passe avant.</summary>
    [Theory]
    [InlineData("annulable", new[] { Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied }, new string[0])]
    [InlineData("annulable", new[] { Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied }, new[] { "M06.0" })]
    [InlineData("n'est plus en place", new[] { Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Applied }, new[] { "M06.0", "M06.1" })]
    [InlineData("n'est plus en place", new[] { Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Reverted }, new[] { "M06.0", "M06.1" })]
    [InlineData("n'est plus en place", new[] { Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.RevertSkipped }, new[] { "M06.0" })]
    [InlineData("modifiée depuis", new[] { Maus.Core.Fixes.EntryState.RevertSkipped }, new[] { "M06.0" })]
    [InlineData("interrompue : à vérifier", new[] { Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Pending }, new[] { "M06.0", "M06.1" })]
    [InlineData("à reprendre : un retour arrière a échoué", new[] { Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.RollbackFailed }, new[] { "M06.0", "M06.1" })]
    public void The_title_of_a_session_agrees_with_the_last_audit(string state, Maus.Core.Fixes.EntryState[] entries, string[] comeBack) =>
        Assert.EndsWith("  ·  " + state, new SessionViewModel(SessionWith(entries), (_, _) => Task.CompletedTask, comeBack: comeBack.ToHashSet(StringComparer.Ordinal)).Header, StringComparison.Ordinal);

    [Fact]
    public void A_copied_text_keeps_ordinary_spaces() => Assert.Equal("Usure : 12 %", ClipboardText.Plain(TestBench.Shown("Usure : 12 %")));

    [Fact]
    public void Only_a_deviation_is_introduced_by_why_it_matters()
    {
        Assert.True(View(TestBench.Finding("M11.x", FindingStatus.Warning)).ShowWhy);
        Assert.False(View(TestBench.Finding("M11.x", FindingStatus.Ok)).ShowWhy);
    }

    [Fact]
    public void The_names_read_in_the_registry_are_kept_for_the_technical_details()
    {
        var named = View(TestBench.Finding("M11.x") with { Explanation = "Windows se met à jour seul." + AdviceTexts.InRegistry("Un", "Deux") });
        Assert.Equal("Windows se met à jour seul.", named.Explanation);
        Assert.True(named.HasRegistryNote);
        Assert.Equal(TestBench.Shown("Dans le Registre de Windows : Un, Deux."), named.RegistryNote);

        // Une phrase écrite après ces noms (PC géré, autre compte) s'adresse à tout le monde : elle reste dans l'explication.
        var followed = View(TestBench.Finding("M11.x") with { Explanation = "Lu ici." + AdviceTexts.InRegistry("Un") + " Voyez avec votre organisation." + AdviceTexts.InRegistry("Deux") });
        Assert.Equal("Lu ici. Voyez avec votre organisation.", followed.Explanation);
        Assert.Equal(TestBench.Shown("Dans le Registre de Windows : Un. Dans le Registre de Windows : Deux."), followed.RegistryNote);

        var plain = View(TestBench.Finding("M11.x") with { Explanation = "Windows se met à jour seul." });
        Assert.Equal("Windows se met à jour seul.", plain.Explanation);
        Assert.False(plain.HasRegistryNote);

        // Un texte lu sur le PC reste entier, même s'il contient ces mots.
        var read = View(TestBench.Finding("M11.x") with { Explanation = "Lu ici." + AdviceTexts.InRegistry("Un"), ExplanationHasPcData = true });
        Assert.EndsWith("Un.", read.Explanation, StringComparison.Ordinal);
        Assert.False(read.HasRegistryNote);
    }

    [Fact]
    public void A_threshold_shows_its_source_or_says_it_was_chosen()
    {
        var sourced = View(TestBench.Finding("M11.free-space"));
        Assert.True(sourced.HasThresholdNote);
        Assert.Contains("Microsoft Learn", sourced.ThresholdNote, StringComparison.Ordinal);

        Assert.Contains("choisie par MAUS", View(TestBench.Finding("M18.wifi")).ThresholdNote, StringComparison.Ordinal);
        Assert.False(View(TestBench.Finding("M11.x")).HasThresholdNote);
    }

    [Fact]
    public void A_web_address_is_shortened_in_the_text_and_kept_for_the_button()
    {
        var view = View(TestBench.Finding("M11.x") with { Advice = "Voir https://learn.microsoft.com/fr-fr/windows/page-tres-longue" });

        Assert.True(view.HasLink);
        Assert.Equal("https://learn.microsoft.com/fr-fr/windows/page-tres-longue", view.Link!.ToString());
        Assert.DoesNotContain("page-tres-longue", view.Advice, StringComparison.Ordinal);
    }

    /// <summary>Un numéro KB cité par un constat sur les mises à jour : un bouton par numéro, avec ce numéro dans son nom.</summary>
    [Fact]
    public void A_kb_number_in_an_update_finding_offers_the_page_of_microsoft()
    {
        var view = View(TestBench.Finding("M03.failed-updates") with { Current = "Mise à jour (KB5127648) : 3 échecs, Autre (KB5135566) : 1 échec" });

        Assert.True(view.HasUpdatePages);
        Assert.Equal(["Lire la page de Microsoft (KB5127648)", "Lire la page de Microsoft (KB5135566)"], view.UpdatePages.Select(p => p.Label));
        Assert.Equal("https://support.microsoft.com/help/5127648", view.UpdatePages[0].Address.AbsoluteUri);
        Assert.False(View(TestBench.Finding("M03.failed-updates") with { Current = "aucun échec" }).HasUpdatePages);
        Assert.False(View(TestBench.Finding("M17.x") with { Current = "Appareil KB5127648" }).HasUpdatePages);
        Assert.Contains("ne sait pas si votre problème y figure", Ui.MicrosoftPagesNote, StringComparison.Ordinal);
    }

    [Fact]
    public void An_address_in_an_explanation_never_gives_a_link() =>
        Assert.False(View(TestBench.Finding("M17.x") with { Explanation = "Appareil https://exemple.test/page en erreur." }).HasLink);

    [Fact]
    public void A_text_read_on_the_pc_stays_exact_and_gives_no_link()
    {
        const string Text = "Commande : app.exe --update https://exemple.test/charge.";
        var view = View(TestBench.Finding("M12.x") with { Explanation = Text, ExplanationHasPcData = true });

        Assert.Equal(Text, view.Explanation);
        Assert.False(view.HasLink);

        // Le conseil vient de MAUS : son lien reste proposé.
        Assert.True(View(TestBench.Finding("M12.x") with { Explanation = Text, ExplanationHasPcData = true, Advice = "Voir https://learn.microsoft.com/page" }).HasLink);
    }

    [Fact]
    public void A_recommended_change_starts_checked_and_an_advanced_one_never_does()
    {
        Assert.True(new ChangeViewModel(TestBench.Change("a")).IsSelected);
        Assert.False(new ChangeViewModel(TestBench.Change("b", recommended: false)).IsSelected);
        Assert.False(new ChangeViewModel(TestBench.Change("c", advanced: true)).IsSelected);
    }

    [Fact]
    public void Each_workshop_entry_comes_back_to_its_last_section() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var workshop = bench.ViewModel.Workshop;

        workshop.Section = WorkshopViewModel.SectionDrivers;
        Assert.Equal(WorkshopViewModel.GroupPc, workshop.Group);
        Assert.True(workshop.ShowPcSections);
        Assert.False(workshop.ShowLiveSections);

        workshop.Group = WorkshopViewModel.GroupLive;
        Assert.Equal(WorkshopViewModel.SectionLive, workshop.Section);
        Assert.True(workshop.ShowLiveSections);
        workshop.Section = WorkshopViewModel.SectionProcesses;

        workshop.Group = WorkshopViewModel.GroupTests;
        Assert.Equal(WorkshopViewModel.SectionTests, workshop.Section);
        Assert.False(workshop.ShowPcSections);
        Assert.False(workshop.ShowLiveSections);

        workshop.Group = WorkshopViewModel.GroupPc;
        Assert.Equal(WorkshopViewModel.SectionDrivers, workshop.Section);

        workshop.Group = WorkshopViewModel.GroupLive;
        Assert.Equal(WorkshopViewModel.SectionProcesses, workshop.Section);
        return Task.CompletedTask;
    });

    [Fact]
    public void A_size_set_with_the_mouse_wheel_stays_visible_in_the_settings() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        Maus.App.Appearance.AppearanceManager.SetZoom(1.05);
        try
        {
            var settings = new SettingsViewModel(bench.Store);

            Assert.Equal(1.05, settings.Zoom.Value);
            Assert.Contains("105 %", settings.Zoom.Label, StringComparison.Ordinal);
            Assert.Equal(6, settings.ZoomOptions.Count);
        }
        finally
        {
            Maus.App.Appearance.AppearanceManager.SetZoom(1);
        }

        return Task.CompletedTask;
    });

    [Fact]
    public void The_largest_size_the_window_accepts_is_in_the_list_not_a_custom_one() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        Maus.App.Appearance.AppearanceManager.SetZoom(1.5);
        try
        {
            var settings = new SettingsViewModel(bench.Store);

            Assert.Equal(1.5, settings.Zoom.Value);
            Assert.Contains("150 %", settings.Zoom.Label, StringComparison.Ordinal);
            Assert.Equal(5, settings.ZoomOptions.Count);
        }
        finally
        {
            Maus.App.Appearance.AppearanceManager.SetZoom(1);
        }

        return Task.CompletedTask;
    });

    /// <summary>Paramètres restés ouverts, taille changée à la molette dans l'autre fenêtre : la liste suit, et revenir à « Normal » marche.</summary>
    [Fact]
    public void The_open_settings_follow_a_size_set_with_the_mouse_wheel() => UiThread.Run(() =>
    {
        using var bench = new TestBench();
        var before = Maus.App.Appearance.AppearanceManager.Current;
        Maus.App.Appearance.AppearanceManager.SetZoom(1);
        try
        {
            var settings = new SettingsViewModel(bench.Store);
            List<string?> changed = [];
            settings.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            settings.RefreshZoom();
            Assert.Empty(changed);

            Maus.App.Appearance.AppearanceManager.SetZoom(1.05);
            settings.RefreshZoom();
            Assert.Equal([nameof(settings.ZoomOptions), nameof(settings.Zoom)], changed);
            Assert.Equal(1.05, settings.Zoom.Value);
            Assert.Contains(settings.Zoom, settings.ZoomOptions);
            Assert.Equal(1.05, Maus.App.Appearance.AppearanceManager.Current.UiZoom);

            settings.Zoom = settings.ZoomOptions.Single(o => o.Value == 1);
            Assert.Equal(1, Maus.App.Appearance.AppearanceManager.Current.UiZoom);
        }
        finally
        {
            Maus.App.Appearance.AppearanceManager.Apply(before);
        }

        return Task.CompletedTask;
    });

    /// <summary>Relancer MAUS ramène la fenêtre dont le titre commence par « MAUS » et un numéro : chaque langue garde cette forme.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("de")]
    [InlineData("pt-BR")]
    public void The_main_window_is_known_by_its_title_in_every_language(string language)
    {
        const string Title = "MAUS {0} — Audit et corrections de Windows";
        var version = Maus.Core.AppVersion.Display;
        Assert.Equal(Title.Replace("{0}", version, StringComparison.Ordinal), Ui.WindowTitle);
        Assert.True(Maus.Core.Platform.SingleInstance.IsMainTitle(Ui.WindowTitle));

        var translations = Maus.Core.Localization.Texts.Load(language);
        Assert.True(Maus.Core.Platform.SingleInstance.IsMainTitle(translations[Title].Replace("{0}", version, StringComparison.Ordinal)));
        Assert.False(Maus.Core.Platform.SingleInstance.IsMainTitle(translations["Surveillance — MAUS"]));
    }

    [Fact]
    public void The_hashes_kept_at_compile_time_are_those_of_the_libraries()
    {
        var expected = InstallationRow.ExpectedLibraries();
        var probe = new WindowsInstallationProbe();

        Assert.Equal(["Maus.Bench", "Maus.Core"], expected.Keys.Order(StringComparer.Ordinal));
        foreach (var library in expected)
        {
            Assert.Equal(probe.HashOf(Path.Combine(AppContext.BaseDirectory, library.Key + ".dll")), library.Value, ignoreCase: true);
        }
    }

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Editeur.MAUS_0.8.7.0_x64__6c0b8wp3bzq1y\MAUS.exe", false)]
    [InlineData(@"C:\Program Files\MAUS\MAUS.exe", true)]
    public void The_new_version_page_is_not_offered_to_a_store_installation(string executable, bool offered) =>
        Assert.Equal(offered, AboutWindow.OffersNewVersionPage(executable));

    /// <summary>« Donner un avis sur le Store » : l'inverse exact de « Y a-t-il une nouvelle version ? ».</summary>
    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Editeur.MAUS_0.8.7.0_x64__6c0b8wp3bzq1y\MAUS.exe", true)]
    [InlineData(@"C:\Program Files\MAUS\MAUS.exe", false)]
    public void The_store_review_button_is_only_offered_to_a_store_installation(string executable, bool offered)
    {
        Assert.Equal(offered, AboutWindow.OffersStoreReview(executable));
        Assert.NotEqual(AboutWindow.OffersNewVersionPage(executable), AboutWindow.OffersStoreReview(executable));
    }

    [Fact]
    public void Each_way_to_write_opens_its_exact_address()
    {
        Assert.Equal("ms-windows-store://review/?ProductId=9NXNPZX2LFQF", Maus.Core.ProjectLinks.StoreReview.AbsoluteUri);
        Assert.Equal("https://sites.google.com/view/maus-help/accueil", HelpSummaryWindow.HelpSiteDoor.AbsoluteUri);
        Assert.Equal("https://github.com/TERMINATORmdel101/MAUS/issues/new?template=probleme.md", HelpSummaryWindow.GitHubDoor.AbsoluteUri);

        // Chaque bouton est relié à sa seule porte, et aucune adresse e-mail n'est écrite dans le programme.
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Maus.slnx")))
        {
            folder = Path.GetDirectoryName(folder)!;
        }

        string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { folder, "src" }.Concat(parts).ToArray()));

        // Le corps d'une méthode : du début de sa ligne jusqu'à l'accolade fermante de même retrait.
        static string Body(string code, string signature)
        {
            var from = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(from >= 0, $"{signature} manque.");
            var to = code.IndexOf("\n    }", from, StringComparison.Ordinal);
            Assert.True(to > from, $"{signature} : fin introuvable.");
            return code[from..to];
        }

        // L'élément <Button …/> qui porte ce texte.
        static string ButtonOf(string xaml, string content)
        {
            var at = xaml.IndexOf(content, StringComparison.Ordinal);
            Assert.True(at >= 0, $"{content} manque.");
            var from = xaml.LastIndexOf("<Button", at, StringComparison.Ordinal);
            var to = xaml.IndexOf("/>", at, StringComparison.Ordinal);
            Assert.True(from >= 0 && to > at, $"{content} : bouton introuvable.");
            return xaml[from..to];
        }

        var help = Read("Maus.App", "Views", "HelpSummaryWindow.xaml");
        var helpCode = Read("Maus.App", "Views", "HelpSummaryWindow.xaml.cs");
        var email = Body(helpCode, "private void OnEmail");
        var gitHub = Body(helpCode, "private void OnGitHub");
        Assert.Contains("ShellLauncher.OpenUrl(HelpSiteDoor)", email, StringComparison.Ordinal);
        Assert.DoesNotContain("GitHubDoor", email, StringComparison.Ordinal);
        Assert.Contains("ShellLauncher.OpenUrl(GitHubDoor)", gitHub, StringComparison.Ordinal);
        Assert.DoesNotContain("HelpSiteDoor", gitHub, StringComparison.Ordinal);
        Assert.Contains("Click=\"OnEmail\"", ButtonOf(help, "Content=\"{x:Static app:Ui.ReportByEmail}\""), StringComparison.Ordinal);
        Assert.Contains("Click=\"OnGitHub\"", ButtonOf(help, "Content=\"{x:Static app:Ui.ReportOnGitHub}\""), StringComparison.Ordinal);

        var about = Read("Maus.App", "Views", "AboutWindow.xaml");
        var aboutCode = Read("Maus.App", "Views", "AboutWindow.xaml.cs");
        Assert.Contains("OpenStoreReview()", Body(aboutCode, "private void OnStoreReview"), StringComparison.Ordinal);
        Assert.Contains("Click=\"OnStoreReview\"", ButtonOf(about, "Content=\"{x:Static app:Ui.StoreReview}\""), StringComparison.Ordinal);
        // Le bouton n'est montré que si l'installation vient du Store : sans cette ligne, il serait toujours visible.
        Assert.Contains("StoreReviewButton.Visibility = OffersStoreReview(TaskSchedulerClient.Executable) ? Visibility.Visible : Visibility.Collapsed;", aboutCode, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"StoreReviewButton\"", ButtonOf(about, "Content=\"{x:Static app:Ui.StoreReview}\""), StringComparison.Ordinal);

        // Aucune adresse e-mail, ni lien « mailto: », dans les sources de l'interface ni dans les adresses du projet.
        var mailAddress = new System.Text.RegularExpressions.Regex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+\.[A-Za-z]{2,}");
        var sources = Directory.EnumerateFiles(Path.Combine(folder, "src", "Maus.App"), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Append(Path.Combine(folder, "src", "Maus.Core", "ProjectLinks.cs"));
        foreach (var file in sources)
        {
            var text = File.ReadAllText(file);
            Assert.False(text.Contains("mailto:", StringComparison.OrdinalIgnoreCase), $"{Path.GetFileName(file)} contient un lien mailto:.");
            Assert.False(mailAddress.IsMatch(text), $"{Path.GetFileName(file)} contient une adresse e-mail.");
        }
    }

    /// <summary>Quatre boutons sur une ligne ne tiennent pas à la largeur minimale : la seconde ligne ne touche pas la première.</summary>
    [Fact]
    public void The_help_buttons_keep_a_gap_when_they_wrap()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Maus.slnx")))
        {
            folder = Path.GetDirectoryName(folder)!;
        }

        var xaml = File.ReadAllText(Path.Combine(folder, "src", "Maus.App", "Views", "HelpSummaryWindow.xaml"));
        var wrap = xaml[xaml.IndexOf("<WrapPanel", StringComparison.Ordinal)..xaml.IndexOf("</WrapPanel>", StringComparison.Ordinal)];
        var buttons = wrap.Split("<Button", StringSplitOptions.RemoveEmptyEntries).Skip(1).ToList();
        Assert.Equal(4, buttons.Count);
        foreach (var button in buttons)
        {
            var margin = System.Text.RegularExpressions.Regex.Match(button, "Margin=\"[^\",]*,[^\",]*,[^\",]*,(?<bottom>[^\",]*)\"");
            Assert.True(margin.Success && margin.Groups["bottom"].Value != "0", $"Un bouton n'a pas de marge sous lui : {button.Trim()[..60]}");
        }
    }

    /// <summary>Un seul bouton, dans « À propos » : aucune fenêtre, carte d'accueil ni rappel ne demande jamais un avis.</summary>
    [Fact]
    public void The_store_review_is_never_asked_for_by_anything_but_its_button()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Maus.slnx")))
        {
            folder = Path.GetDirectoryName(folder)!;
        }

        var users = Directory.EnumerateFiles(Path.Combine(folder, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("OpenStoreReview", StringComparison.Ordinal) || File.ReadAllText(f).Contains("StoreReview", StringComparison.Ordinal))
            .Select(f => Path.GetFileName(f))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(["AboutWindow.xaml", "AboutWindow.xaml.cs", "ProjectLinks.cs", "ShellLauncher.cs", "Ui.cs"], users);
    }

    /// <summary>0.8.7 : une seule porte par chose, sans retirer la chose elle-même.</summary>
    [Fact]
    public void Duplicate_doors_are_gone_and_one_door_stays()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Maus.slnx")))
        {
            folder = Path.GetDirectoryName(folder)!;
        }

        string Read(string file) => File.ReadAllText(Path.Combine(folder, "src", "Maus.App", file));
        static int Count(string text, string part) => text.Split(part).Length - 1;
        var main = MainWindowPages.Text();
        var settings = Read(Path.Combine("Views", "SettingsWindow.xaml"));

        // Fenêtre de surveillance : le bouton rond et la carte de sécurité des Tests ; un seul « toujours au premier plan ».
        Assert.Equal(2, Count(main, "Command=\"{Binding OpenMonitorCommand}\""));
        Assert.DoesNotContain("OpenMonitorCommand", settings, StringComparison.Ordinal);
        Assert.DoesNotContain("Ui.MonitorOnTop}", settings, StringComparison.Ordinal);
        Assert.Equal(1, Count(Read(Path.Combine("Views", "MonitorWindow.xaml")), "Content=\"{x:Static app:Ui.MonitorOnTop}\""));

        // Aide : le site d'aide reste sur le bouton rond ; le résumé garde « Copier le texte ».
        Assert.Equal(1, Count(main, "Command=\"{Binding OpenHelpSiteCommand}\""));
        Assert.DoesNotContain("Ui.HelpSite}", Read(Path.Combine("Views", "AboutWindow.xaml")), StringComparison.Ordinal);
        var help = Read(Path.Combine("Views", "HelpSummaryWindow.xaml"));
        Assert.DoesNotContain("Markdown", help, StringComparison.Ordinal);
        Assert.Contains("Ui.CopyText}", help, StringComparison.Ordinal);
        Assert.Contains("les numéros de série quand il les reconnaît", Ui.HelpIntro, StringComparison.Ordinal);
        Assert.DoesNotContain("aucun numéro de série", Ui.HelpIntro, StringComparison.Ordinal);

        // Accueil simple : plus de ligne de boutons des familles ; « Pourquoi mon PC est lent ? » n'a plus qu'une carte (accueil complet).
        Assert.Equal(1, Count(main, "Command=\"{Binding SlowPcCommand}\""));
        Assert.DoesNotContain("CompactLabel", main, StringComparison.Ordinal);
    }

    [Fact]
    public void The_installation_check_ends_with_its_limit()
    {
        var rows = InstallationRow.Build(Path.Combine(AppContext.BaseDirectory, "MAUS.exe"), new WindowsInstallationProbe());

        Assert.Contains(rows, r => r.Heading.StartsWith("Conforme : Bibliothèques", StringComparison.Ordinal));
        Assert.Contains("pas une preuve absolue", rows[^1].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_button_is_disabled_while_its_action_runs() => UiThread.Run(async () =>
    {
        var finish = new TaskCompletionSource();
        var command = new AsyncCommand(() => finish.Task);
        var changes = 0;
        command.CanExecuteChanged += (_, _) => changes++;

        command.Execute(null);

        Assert.False(command.CanExecute(null));
        finish.SetResult();
        await Task.Yield();
        Assert.True(command.CanExecute(null));
        Assert.Equal(2, changes);
    });

    [Theory]
    [InlineData("Un seul paragraphe.", 1)]
    [InlineData("Premier.\n\nDeuxième.", 2)]
    [InlineData("Premier.\r\n\r\nDeuxième.\n\n\nTroisième.\n", 3)]
    [InlineData("Une ligne\nla suivante.", 1)]
    public void A_message_is_cut_at_each_blank_line(string message, int expected) =>
        Assert.Equal(expected, Maus.App.Views.QuestionWindow.Paragraphs(message).Count);
}
