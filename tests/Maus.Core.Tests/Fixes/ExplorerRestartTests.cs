using Maus.Core.Fixes;
using Maus.Core.Platform;

namespace Maus.Core.Tests.Fixes;

public class ExplorerRestartTests
{
    private sealed class FakeShell(bool autoRestart = true, bool comesBack = true) : IShellProcesses
    {
        private int _count = 1;

        public int Stops { get; private set; }

        public bool AutoRestartEnabled() => autoRestart;

        public int Count() => _count;

        public void StopShell()
        {
            Stops++;
            _count = comesBack ? 1 : 0;
        }
    }

    private static Task NoWait(TimeSpan delay, CancellationToken token) => Task.CompletedTask;

    [Fact]
    public async Task Explorer_is_stopped_and_its_return_is_verified()
    {
        var shell = new FakeShell();

        var result = await new ExplorerRestart(shell, NoWait).RunAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(1, shell.Stops);
    }

    [Fact]
    public async Task Explorer_is_never_stopped_when_windows_would_not_restart_it()
    {
        var shell = new FakeShell(autoRestart: false);

        var result = await new ExplorerRestart(shell, NoWait).RunAsync();

        Assert.False(result.Succeeded);
        Assert.Equal(0, shell.Stops);
    }

    /// <summary>0.8.7.2 : redémarré parce que la barre des tâches ne répondait plus, l'Explorateur revient sans que MAUS dise le souci réglé.</summary>
    [Fact]
    public async Task A_restart_for_a_stuck_taskbar_promises_nothing_and_speaks_of_no_fix()
    {
        var shell = new FakeShell();

        var result = await new ExplorerRestart(shell, NoWait).RunAsync(ExplorerRestartReason.Unresponsive);

        Assert.True(result.Succeeded);
        Assert.Equal(1, shell.Stops);
        Assert.Contains("ne prouve pas que le souci est réglé", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("corrections", result.Message, StringComparison.Ordinal);
        Assert.Contains("ne prouve pas que le souci est réglé", ExplorerRestart.NoProof, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stuck_taskbar_is_not_touched_when_windows_would_not_restart_explorer()
    {
        var shell = new FakeShell(autoRestart: false);

        var result = await new ExplorerRestart(shell, NoWait).RunAsync(ExplorerRestartReason.Unresponsive);

        Assert.False(result.Succeeded);
        Assert.Equal(0, shell.Stops);
        Assert.DoesNotContain("corrections", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_from_windows_is_said_with_the_manual_way_and_never_thrown()
    {
        var result = await new ExplorerRestart(new RefusingShell(), NoWait).RunAsync(ExplorerRestartReason.Unresponsive);

        Assert.False(result.Succeeded);
        Assert.Contains("n'a pas pu être arrêté", result.Message, StringComparison.Ordinal);
        Assert.Contains("Ctrl+Maj+Échap", result.Message, StringComparison.Ordinal);
    }

    private sealed class RefusingShell : IShellProcesses
    {
        public bool AutoRestartEnabled() => true;

        public int Count() => 1;

        public void StopShell() => throw new System.ComponentModel.Win32Exception(5);
    }

    [Fact]
    public async Task Missing_return_gives_manual_instructions()
    {
        var result = await new ExplorerRestart(new FakeShell(comesBack: false), NoWait).RunAsync();

        Assert.False(result.Succeeded);
        Assert.Contains("Ctrl+Maj+Échap", result.Message, StringComparison.Ordinal);
    }
}
