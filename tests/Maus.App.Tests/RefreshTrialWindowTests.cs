using Maus.App.Views;
using Maus.Core.Modules.M14Display;
using Maus.Core.Preferences;

namespace Maus.App.Tests;

/// <summary>
/// Essai de fréquence d'un écran : tout ce qui n'est pas « Garder » ramène l'ancien réglage. Aucun écran n'est touché : l'écriture et les
/// fenêtres sont remplacées.
/// </summary>
public sealed class RefreshTrialWindowTests
{
    private const string Try = "essai 144";
    private const string Keep = "garder 144";
    private const string Restore = "revenir";

    private static readonly RefreshTarget Target = new(@"\\.\DISPLAY1", "Écran d'essai", 1920, 1080, 60, 144);

    private sealed class FakeWriter : IDisplayModeWriter
    {
        public DisplayChange TryResult { get; init; } = DisplayChange.Applied;

        public DisplayChange KeepResult { get; init; } = DisplayChange.Applied;

        public DisplayChange RestoreResult { get; init; } = DisplayChange.Applied;

        public List<string> Calls { get; } = [];

        public DisplayChange TryMode(string sourceName, int width, int height, int hz) => Note($"essai {hz}", TryResult);

        public DisplayChange Keep(string sourceName, int width, int height, int hz) => Note($"garder {hz}", KeepResult);

        public DisplayChange RestoreSaved(string sourceName) => Note("revenir", RestoreResult);

        private DisplayChange Note(string call, DisplayChange result)
        {
            Calls.Add(call);
            return result;
        }
    }

    private readonly List<KeptRefreshRate> _kept = [];

    private string? Run(FakeWriter writer, RefreshTrialWindow.Answer answer) => RefreshTrialWindow.Run(Target, writer, (_, _) => true, _ => answer, _kept.Add);

    [Fact]
    public void A_no_changes_nothing_and_needs_no_other_window()
    {
        var writer = new FakeWriter();
        var shown = false;

        Assert.Null(RefreshTrialWindow.Run(Target, writer, (_, _) => false, _ =>
        {
            shown = true;
            return RefreshTrialWindow.Answer.Keep;
        }, _kept.Add));

        Assert.Empty(writer.Calls);
        Assert.False(shown);
        Assert.Empty(_kept);
    }

    [Fact]
    public void Going_back_on_request_is_not_repeated_in_a_message()
    {
        var writer = new FakeWriter();

        Assert.Null(Run(writer, RefreshTrialWindow.Answer.Back));

        Assert.Equal([Try, Restore], writer.Calls);
        Assert.Empty(_kept);
    }

    [Fact]
    public void Without_an_answer_the_old_rate_comes_back_and_it_is_said()
    {
        var writer = new FakeWriter();

        Assert.Equal("Retour à 60 Hz : rien n'a été enregistré.", Run(writer, RefreshTrialWindow.Answer.None));

        Assert.Equal([Try, Restore], writer.Calls);
        Assert.Empty(_kept);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_failed_return_is_always_said(bool asked)
    {
        var message = Run(new FakeWriter { RestoreResult = DisplayChange.Failed }, asked ? RefreshTrialWindow.Answer.Back : RefreshTrialWindow.Answer.None);

        Assert.StartsWith("Windows n'a pas pu revenir à 60 Hz tout de suite.", message, StringComparison.Ordinal);
        Assert.Contains("redémarrage", message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_during_the_trial_brings_the_old_rate_back()
    {
        var writer = new FakeWriter();

        Assert.Throws<InvalidOperationException>(() =>
            RefreshTrialWindow.Run(Target, writer, (_, _) => true, _ => throw new InvalidOperationException("essai"), _kept.Add));

        Assert.Equal([Try, Restore], writer.Calls);
        Assert.Empty(_kept);
    }

    [Fact]
    public void Only_keep_keeps_the_rate_and_notes_it_for_the_history()
    {
        var writer = new FakeWriter();

        Assert.StartsWith("Écran d'essai reste à 144 Hz.", Run(writer, RefreshTrialWindow.Answer.Keep), StringComparison.Ordinal);

        Assert.Equal([Try, Keep], writer.Calls);
        var entry = Assert.Single(_kept);
        Assert.Equal((Target.SourceName, 60, 144), (entry.SourceName, entry.FromHz, entry.ToHz));
    }

    [Fact]
    public void A_refused_keep_comes_back_and_is_never_noted()
    {
        var writer = new FakeWriter { KeepResult = DisplayChange.Failed };

        Assert.Equal(RefreshRateTrial.Describe(DisplayChange.Failed), Run(writer, RefreshTrialWindow.Answer.Keep));

        Assert.Equal([Try, Keep, Restore], writer.Calls);
        Assert.Empty(_kept);
    }

    [Fact]
    public void A_refused_trial_opens_no_window()
    {
        var writer = new FakeWriter { TryResult = DisplayChange.Refused };

        var message = RefreshTrialWindow.Run(Target, writer, (_, _) => true, _ => throw new InvalidOperationException("fenêtre ouverte"), _kept.Add);

        Assert.Equal(RefreshRateTrial.Describe(DisplayChange.Refused), message);
        Assert.Equal([Try], writer.Calls);
    }

    [Theory]
    [InlineData(0, 15)]
    [InlineData(0.4, 15)]
    [InlineData(14.2, 1)]
    [InlineData(15, 0)]
    [InlineData(40, -25)]
    public void The_countdown_ends_with_the_delay(double elapsed, int left)
    {
        var start = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

        Assert.Equal(left, RefreshTrialWindow.SecondsLeft(start + RefreshRateTrial.ConfirmDelay, start.AddSeconds(elapsed)));
    }
}
