using System.ComponentModel;
using System.Runtime.CompilerServices;
using Maus.Core.Platform;

namespace Maus.Core.Tests.Platform;

/// <summary>
/// « Redémarrer le PC ». Aucun essai n'appelle <c>RunAsync</c> sur la vraie version : le lancement est toujours donné par l'essai, et
/// l'outil de Windows n'est jamais exécuté.
/// </summary>
public class PcRestartTests
{
    private readonly List<(string Tool, IReadOnlyList<string> Arguments)> _calls = [];

    private PcRestart For(string? program, int code = 0, string? words = null) => new(program, (tool, arguments, line) =>
    {
        _calls.Add((tool, arguments));
        if (words is not null)
        {
            line(words);
        }

        return Task.FromResult(code);
    });

    /// <summary>La garde : la vraie version lit elle-même le programme en cours, qui n'est pas MAUS.exe pendant un essai.</summary>
    [Fact]
    public void The_real_restart_refuses_the_program_that_runs_the_tests()
    {
        Assert.NotNull(Environment.ProcessPath);
        Assert.False(new PcRestart().IsAllowed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"C:\Essai\testhost.exe")]
    [InlineData(@"C:\Essai\MAUS.exe\dotnet.exe")]
    [InlineData(@"C:\Essai\MAUS")]
    [InlineData(@"C:\Essai\pas-MAUS.exe")]
    public async Task Another_program_never_restarts_the_pc(string? program)
    {
        var result = await For(program).RunAsync();

        Assert.False(result.Started);
        Assert.Empty(_calls);
        Assert.Contains("rien n'a été fait", result.Message, StringComparison.Ordinal);
        Assert.Contains("Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »", result.Message, StringComparison.Ordinal);
    }

    /// <summary>Le délai vaut exactement 0 : plus grand, il ferait fermer les programmes de force, comme « /f ».</summary>
    [Fact]
    public async Task Windows_is_asked_to_restart_without_closing_programs_by_force()
    {
        var result = await For(@"C:\Program Files\MAUS\MAUS.exe").RunAsync();

        Assert.True(result.Started);
        var (tool, arguments) = Assert.Single(_calls);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), tool, ignoreCase: true);
        Assert.Equal(["/r", "/t", "0"], arguments);
        Assert.Contains("Redémarrage demandé", result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Accès refusé.(5)", "Accès refusé.(5)")]
    [InlineData(null, "shutdown n'a écrit aucun message")]
    public async Task A_refusal_says_the_words_of_windows_and_the_way_to_do_it(string? words, string said)
    {
        var result = await For("MAUS.exe", code: 5, words).RunAsync();

        Assert.False(result.Started);
        Assert.StartsWith("Le PC n'a pas pu être redémarré : " + said, result.Message, StringComparison.Ordinal);
        Assert.Contains("Démarrer > Marche/Arrêt > Redémarrer", result.Message, StringComparison.Ordinal);
    }

    /// <summary>L'outil absent, ou bloqué par une règle du PC : une phrase, jamais un plantage.</summary>
    [Fact]
    public async Task A_tool_that_cannot_start_is_said_too()
    {
        var result = await new PcRestart("MAUS.exe", (_, _, _) => throw new Win32Exception(1260)).RunAsync();

        Assert.False(result.Started);
        Assert.Contains("règle de ce PC", result.Message, StringComparison.Ordinal);
    }

    /// <summary>Un seul endroit connaît l'outil de Windows, et seule la fenêtre s'en sert : ni le moteur administrateur, ni la ligne de commande.</summary>
    [Fact]
    public void Only_the_window_restarts_the_pc()
    {
        Assert.Equal(["Maus.Core/Platform/PcRestart.cs"], SourcesWith("shutdown.exe"));
        Assert.Equal(["Maus.App/ViewModels/MainViewModel.Fixes.cs"], SourcesWith("new PcRestart("));
    }

    private static IEnumerable<string> SourcesWith(string text, [CallerFilePath] string here = "")
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src"));
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(file => (Name: Path.GetRelativePath(root, file).Replace('\\', '/'), File: file))
            .Where(f => !f.Name.Contains("/obj/", StringComparison.Ordinal) && !f.Name.Contains("/bin/", StringComparison.Ordinal)
                && File.ReadAllText(f.File).Contains(text, StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Name);
    }
}
