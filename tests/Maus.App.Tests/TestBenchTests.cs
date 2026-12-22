using System.Windows.Threading;
using Maus.App.ViewModels;
using Maus.App.Views;
using Maus.Core.Diagnostics;
using Maus.Tests;

namespace Maus.App.Tests;

/// <summary>Le banc d'essai lui-même : une erreur de MAUS fait échouer l'essai avec sa raison, sans ouvrir de fenêtre ni arrêter les autres.</summary>
public sealed class TestBenchTests
{
    /// <summary>Un essai qui ouvre une vraie fenêtre la fait dessiner par le processeur, jamais par la carte graphique du PC.</summary>
    [Fact]
    public void The_windows_of_the_tests_never_use_the_graphics_card() => UiThread.Run(() =>
    {
        Assert.Equal(System.Windows.Interop.RenderMode.SoftwareOnly, System.Windows.Media.RenderOptions.ProcessRenderMode);
        return Task.CompletedTask;
    });

    [Fact]
    public void An_error_in_the_action_of_a_button_fails_the_test_with_its_reason()
    {
        var failure = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => UiThread.Run(async () =>
        {
            using var bench = new TestBench();
            new AsyncCommand(() => throw new InvalidOperationException("panne de l'essai")).Execute(null);
            await Task.Yield();
        }));

        Assert.Contains("panne de l'essai", failure.Message, StringComparison.Ordinal);

        // L'endroit du code aussi : le journal est lu avant que l'essai n'efface son dossier.
        Assert.Contains(nameof(An_error_in_the_action_of_a_button_fails_the_test_with_its_reason), failure.Message, StringComparison.Ordinal);
        Assert.Contains("bench.Fake.Answers", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_test_that_lasts_too_long_opens_no_window_later_and_says_nothing_to_the_next_one()
    {
        var gate = new TaskCompletionSource();
        var answer = new TaskCompletionSource<bool>();

        var failure = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => UiThread.Run(
            async () =>
            {
                await gate.Task;
                answer.SetResult(QuestionWindow.Ask("Titre", "Trop tard ?", QuestionTone.Question, yesIsDefault: true));
            },
            TimeSpan.FromMilliseconds(50)));
        Assert.Contains("n'a pas fini dans le temps prévu", failure.Message, StringComparison.Ordinal);

        // Vérifié avant de laisser repartir l'essai trop long : sans ce crochet, sa question s'ouvrirait vraiment.
        Assert.NotNull(QuestionWindow.FallbackForTests);
        UiThread.Run(async () =>
        {
            gate.SetResult();
            Assert.False(await answer.Task);
            Assert.Empty(UiThread.Messages);
        });
    }

    [Fact]
    public void Two_errors_of_the_same_second_are_both_read_and_a_message_shows_its_own()
    {
        var folder = Directory.CreateTempSubdirectory("maus-journal-").FullName;
        try
        {
            var second = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local);
            var log = CrashLog.Write(folder, new InvalidOperationException("première panne"), "essai", second)!;
            Assert.Equal(log, CrashLog.Write(folder, new InvalidOperationException("seconde panne"), "essai", second));

            var errors = UiThread.ErrorsInLog(log);
            Assert.Equal(2, errors.Count);
            Assert.Contains("première panne", errors[0], StringComparison.Ordinal);
            Assert.Contains("seconde panne", errors[1], StringComparison.Ordinal);
            Assert.All(errors, e => Assert.DoesNotContain("Dernières actions", e, StringComparison.Ordinal));

            UiThread.Run(() =>
            {
                QuestionWindow.Inform("Titre", "Détails enregistrés dans :\n" + log, QuestionTone.Error);
                var message = Assert.Single(UiThread.Messages);
                UiThread.Messages.Clear();
                Assert.Contains("seconde panne", message, StringComparison.Ordinal);
                Assert.DoesNotContain("première panne", message, StringComparison.Ordinal);
                return Task.CompletedTask;
            });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void An_error_thrown_later_on_the_thread_of_the_window_fails_only_this_test()
    {
        var finished = false;

        var failure = Assert.Throws<InvalidOperationException>(() => UiThread.Run(async () =>
        {
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => throw new InvalidOperationException("panne du fil")));
            await Dispatcher.Yield(DispatcherPriority.Background);
            finished = true;
        }));

        Assert.Equal("panne du fil", failure.Message);
        Assert.True(finished, "l'essai doit aller au bout, pour remettre en place ce qu'il a changé");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_question_asked_during_a_test_is_noted_and_never_answered_yes(bool yesIsDefault) => UiThread.Run(() =>
    {
        Assert.False(QuestionWindow.Ask("Titre", "Continuer ?", QuestionTone.Question, yesIsDefault));
        Assert.Equal(["Titre : Continuer ?"], UiThread.Messages);
        UiThread.Messages.Clear();
        return Task.CompletedTask;
    });

    [Fact]
    public void A_page_moved_out_of_the_main_window_is_still_read()
    {
        var app = Directory.CreateTempSubdirectory("maus-pages-").FullName;
        try
        {
            string[] files = ["MainWindow.xaml", Path.Combine("Views", "Pages", "A.xaml"), Path.Combine("Views", "Pages", "B.xaml"), Path.Combine("Views", "Workshop", "A.xaml")];
            foreach (var file in files.Append(Path.Combine("Views", "Autre.xaml")).Reverse())
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(app, file))!);
                File.WriteAllText(Path.Combine(app, file), string.Empty);
            }

            Assert.Equal(files, MainWindowPages.Files(app).Select(f => Path.GetRelativePath(app, f)));
        }
        finally
        {
            Directory.Delete(app, recursive: true);
        }
    }
}
