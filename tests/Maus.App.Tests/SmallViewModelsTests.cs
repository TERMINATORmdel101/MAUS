using Maus.App.ViewModels;
using Maus.App.ViewModels.Workshop;
using Maus.App.Views;
using Maus.Core;
using Maus.Core.Platform;

namespace Maus.App.Tests;

public sealed class SmallViewModelsTests
{
    [Fact]
    public void An_unfinished_core_test_only_blames_the_setting_after_a_restart()
    {
        var started = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        var trace = new Maus.Core.Workshop.CoreTestCheckpoint(started, 3, 0, 8);

        Assert.Null(WorkshopViewModel.DescribeCrash(null, started));
        Assert.Contains("sans que le PC redémarre", WorkshopViewModel.DescribeCrash(trace, started.AddHours(-1)), StringComparison.Ordinal);
        Assert.Contains("le PC a gelé ou redémarré", WorkshopViewModel.DescribeCrash(trace, started.AddHours(1)), StringComparison.Ordinal);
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

        Assert.Contains("interrompue", row.Session.StateLabel, StringComparison.Ordinal);
        Assert.Contains("interrompue", row.Header, StringComparison.Ordinal);
        Assert.StartsWith("2 valeurs en place, 0 restaurée, 1 à vérifier", row.Summary, StringComparison.Ordinal);
        Assert.True(row.CanRevert);

        var plain = new SessionViewModel(SessionWith(Maus.Core.Fixes.EntryState.Applied), (_, _) => Task.CompletedTask);
        Assert.Equal("active", plain.Session.StateLabel);
        Assert.DoesNotContain("vérifier", plain.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void An_undone_fix_no_longer_carries_the_note_about_its_effect()
    {
        var rows = new SessionViewModel(SessionWith(Maus.Core.Fixes.EntryState.Applied, Maus.Core.Fixes.EntryState.Reverted), (_, _) => Task.CompletedTask).Changes;

        Assert.True(rows[0].HasNote);
        Assert.False(rows[1].HasNote);
    }

    [Fact]
    public void The_usb_test_never_promises_that_existing_files_are_safe_and_asks_about_them()
    {
        var (emptyTitle, empty) = WorkshopViewModel.UsbConfirmation(@"E:\", 1L << 30, existing: 0, leftovers: 1);
        var (fullTitle, full) = WorkshopViewModel.UsbConfirmation(@"E:\", 1L << 30, existing: 3, leftovers: 0);
        var (_, unread) = WorkshopViewModel.UsbConfirmation(@"E:\", 1L << 30, existing: -1, leftovers: 0);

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

        var (noVerdict, noVerdictText) = WorkshopViewModel.CombinedVerdict(cpuGood, untested);
        Assert.Equal(TestOutcome.None, noVerdict);
        Assert.Contains("n'a pas pu être testée (Direct3D refuse)", noVerdictText, StringComparison.Ordinal);
        Assert.DoesNotContain("Aucune erreur", noVerdictText, StringComparison.Ordinal);

        var (cpuProblem, cpuProblemText) = WorkshopViewModel.CombinedVerdict(cpuBad, untested);
        Assert.Equal(TestOutcome.Problem, cpuProblem);
        Assert.Contains("processeur avec erreurs, mémoire vidéo non testée", cpuProblemText, StringComparison.Ordinal);

        Assert.Equal(TestOutcome.Good, WorkshopViewModel.CombinedVerdict(cpuGood, verified).Outcome);
        var (partly, partlyText) = WorkshopViewModel.CombinedVerdict(cpuGood, partial);
        Assert.Equal(TestOutcome.None, partly);
        Assert.Contains("refusé de continuer 1 fois", partlyText, StringComparison.Ordinal);
        Assert.Equal(TestOutcome.Stopped, WorkshopViewModel.CombinedVerdict(cpuGood with { Aborted = true, AbortReason = "trop chaud" }, verified).Outcome);
    }

    [Fact]
    public void The_usb_test_gives_a_verdict_when_the_drive_answers_with_an_error()
    {
        const long Planned = 4L << 20;
        var refused = WorkshopViewModel.UsbVerdict(new(2L << 20, 2L << 20, false) { WriteFailed = true }, Planned);
        var unreadable = WorkshopViewModel.UsbVerdict(new(Planned, 1L << 20, false) { ReadFailed = true, LeftFiles = 2 }, Planned);
        var good = WorkshopViewModel.UsbVerdict(new(Planned, Planned, false), Planned);
        var stopped = WorkshopViewModel.UsbVerdict(new(1L << 20, 0, true), Planned);

        Assert.Equal(TestOutcome.Problem, refused.Outcome);
        Assert.Contains("refusé d'écrire", refused.Text, StringComparison.Ordinal);
        Assert.Contains("retirée pendant le test", refused.Text, StringComparison.Ordinal);
        Assert.Equal(TestOutcome.Problem, unreadable.Outcome);
        Assert.Contains("erreur à la relecture", unreadable.Text, StringComparison.Ordinal);
        Assert.Contains("2 fichier(s) MAUS-capacite", unreadable.Text, StringComparison.Ordinal);
        Assert.Equal(TestOutcome.Good, good.Outcome);
        Assert.Equal(TestOutcome.Stopped, stopped.Outcome);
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

    private static Maus.Core.Workshop.ProcessSample Process(int pid, double cpu, DateTime start, string? path = null) =>
        new(pid, "p" + pid.ToString(System.Globalization.CultureInfo.InvariantCulture), path, cpu, 0, 1048576, 0, null, 1, start);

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

        Assert.Equal("Constaté : valeur lue   ·   Attendu : valeur attendue", view.Values);
        Assert.Contains("M11.x", view.Identity, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_a_deviation_is_introduced_by_why_it_matters()
    {
        Assert.True(View(TestBench.Finding("M11.x", FindingStatus.Warning)).ShowWhy);
        Assert.False(View(TestBench.Finding("M11.x", FindingStatus.Ok)).ShowWhy);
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
            Assert.Equal(5, settings.ZoomOptions.Count);
        }
        finally
        {
            Maus.App.Appearance.AppearanceManager.SetZoom(1);
        }

        return Task.CompletedTask;
    });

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
        var main = Read("MainWindow.xaml");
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
