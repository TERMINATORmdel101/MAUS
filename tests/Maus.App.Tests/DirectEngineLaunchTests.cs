using System.Diagnostics;
using Maus.Core.Engine;
using Maus.Core.Engine.Broker;

namespace Maus.App.Tests;

/// <summary>
/// Le vrai MAUS.exe, lancé directement en mode moteur comme le ferait un autre programme, et la décision prise avant la
/// demande d'autorisation de Windows quand MAUS est dans un dossier que tout le monde peut modifier. Ici le moteur n'a
/// pas les droits administrateur : seuls ses refus sont essayés, et il n'ouvre jamais de fenêtre.
/// </summary>
public sealed class DirectEngineLaunchTests
{
    private static readonly string Exe = Path.Combine(AppContext.BaseDirectory, "MAUS.exe");
    private static readonly string Fingerprint = new('a', 2 * EngineKey.Size);

    private static string NewPipeName() => "MAUS-" + Guid.NewGuid().ToString("N");

    private static bool PipeExists(string name) => File.Exists(@"\\.\pipe\" + name);

    /// <returns>Le code de sortie du moteur, ou <c>null</c> s'il tourne encore après une minute (il est alors arrêté).</returns>
    private static async Task<int?> RunEngineAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(App.EngineArgument);
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        // Jamais de boîte de dialogue du lanceur de .NET sur l'écran de qui lance les tests.
        start.Environment["DOTNET_DISABLE_GUI_ERRORS"] = "1";
        using var engine = Process.Start(start)!;
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        try
        {
            await engine.WaitForExitAsync(limit.Token);
            return engine.ExitCode;
        }
        catch (OperationCanceledException)
        {
            engine.Kill();
            return null;
        }
    }

    private static Process StartAnotherProgram() =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 90 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;

    [Fact]
    public async Task An_engine_started_with_the_wrong_number_of_arguments_exits_at_once()
    {
        Assert.Equal(2, await RunEngineAsync());
        Assert.Equal(2, await RunEngineAsync(NewPipeName(), "4"));
        Assert.Equal(2, await RunEngineAsync(NewPipeName(), "4", Fingerprint, "un-de-trop"));
    }

    [Theory]
    [InlineData("MAUS-essai", "4", null)]
    [InlineData(null, "quatre", null)]
    [InlineData(null, "-4", null)]
    [InlineData(null, "4", "pas-une-empreinte")]
    public async Task An_engine_started_with_a_malformed_argument_exits_at_once(string? pipe, string pid, string? fingerprint)
    {
        var name = pipe ?? NewPipeName();

        Assert.Equal(2, await RunEngineAsync(name, pid, fingerprint ?? Fingerprint));
        Assert.False(PipeExists(name));
    }

    [Fact]
    public async Task An_engine_started_for_another_program_stops_for_security_and_opens_no_channel()
    {
        using var other = StartAnotherProgram();
        try
        {
            var name = NewPipeName();

            Assert.Equal(EngineServer.SecurityStopExitCode, await RunEngineAsync(name, other.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), Fingerprint));
            Assert.False(PipeExists(name));
        }
        finally
        {
            other.Kill();
        }
    }

    [Fact]
    public async Task An_engine_started_for_a_process_that_does_not_exist_stops_for_security()
    {
        var name = NewPipeName();

        Assert.Equal(EngineServer.SecurityStopExitCode, await RunEngineAsync(name, "2147483644", Fingerprint));
        Assert.False(PipeExists(name));
    }

    [Fact]
    public void From_a_folder_anyone_can_modify_rights_are_asked_only_after_the_user_agrees()
    {
        // Un vrai dossier, où ce test écrit sans droits administrateur : le cas d'un MAUS copié dans Téléchargements.
        var folder = Directory.CreateTempSubdirectory("maus-essai-").FullName;
        try
        {
            var exe = Path.Combine(folder, "MAUS.exe");
            File.WriteAllBytes(exe, [0x4D, 0x5A]);
            var roots = ScheduledAudit.ProtectedRoots();
            var asked = new List<string>();

            Assert.False(EngineLauncher.MayAskForRights(exe, roots, path => { asked.Add(path); return false; }));
            Assert.True(EngineLauncher.MayAskForRights(exe, roots, path => { asked.Add(path); return true; }));

            Assert.Equal([exe, exe], asked);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void From_program_files_rights_are_asked_without_another_question()
    {
        var roots = ScheduledAudit.ProtectedRoots();
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MAUS", "MAUS.exe");
        var store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps", "MAUS_0.8.8.0_x64__abcdefgh", "MAUS.exe");

        Assert.True(EngineLauncher.MayAskForRights(installed, roots, _ => throw new InvalidOperationException("question posée à tort")));
        Assert.True(EngineLauncher.MayAskForRights(store, roots, _ => throw new InvalidOperationException("question posée à tort")));
    }

    [Fact]
    public void A_path_that_only_passes_through_program_files_is_not_protected()
    {
        var roots = ScheduledAudit.ProtectedRoots();
        var disguised = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "..", "Users", "Public", "MAUS.exe");
        var asked = 0;

        Assert.False(EngineLauncher.MayAskForRights(disguised, roots, _ => { asked++; return false; }));
        Assert.Equal(1, asked);
    }
}
