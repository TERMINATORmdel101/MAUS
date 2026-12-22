using System.Diagnostics;
using Maus.Core.Engine;
using Maus.Core.Engine.Broker;
using Maus.Core.Platform;

namespace Maus.App.Tests;

/// <summary>
/// Le vrai MAUS.exe, lancé directement en mode moteur comme le ferait un autre programme, et la décision prise avant la
/// demande d'autorisation de Windows quand MAUS est dans un dossier que tout le monde peut modifier. Seuls ses
/// refus sont essayés, et il n'ouvre jamais de fenêtre. Il a les droits de qui lance les tests : aucun dans une session
/// normale ; dans une session administrateur (GitHub), les deux arrêts par sécurité préparent aussi le vrai dossier
/// %ProgramData%\MAUS\logs, comme tout démarrage du moteur. Un moteur qui sort avec le code 10 est allé jusqu'au contrôle de son interface : Windows lui a donc donné ses protections indispensables sur ce
/// PC, sinon il serait sorti avant, avec le code 11 (<see cref="ProcessHardening.RefusedExitCode"/>).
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

    [Fact]
    public void The_exit_code_of_a_start_refused_for_a_missing_protection_is_none_of_the_others()
    {
        int[] codes = [0, 1, 2, 3, EngineServer.SecurityStopExitCode, ProcessHardening.RefusedExitCode];

        Assert.Equal(codes.Length, codes.Distinct().Count());
    }

    [Fact]
    public void An_engine_that_did_not_start_for_a_missing_protection_gets_its_own_message()
    {
        var refused = EngineLauncher.EarlyExitMessage(ProcessHardening.RefusedExitCode);

        Assert.Equal(
            "Windows n'a pas mis en place une protection dont le moteur administrateur de MAUS a besoin. Par sécurité, le moteur n'a pas démarré : MAUS reste en mode limité.",
            refused);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(EngineServer.SecurityStopExitCode)]
    public void Any_other_early_exit_keeps_the_general_message(int? exitCode) =>
        Assert.Equal("Le moteur de MAUS s'est arrêté dès son lancement : MAUS reste en mode limité.", EngineLauncher.EarlyExitMessage(exitCode));

    private static Task<string> FirstAnswer(Func<CancellationToken, Task<string>> ask, Func<bool> hasExited, int? exitCode = null, CancellationToken cancellationToken = default) =>
        EngineLauncher.AnswerUntilExitAsync(ask, hasExited, () => exitCode, TimeSpan.FromMilliseconds(10), cancellationToken).WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);

    private static async Task<string> NeverAnswers(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return "jamais";
    }

    [Fact]
    public async Task The_first_answer_of_the_engine_is_waited_for_as_long_as_it_runs()
    {
        var looks = 0;
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.Equal("prêt", await FirstAnswer(_ => answer.Task, () =>
        {
            if (++looks == 5)
            {
                answer.SetResult("prêt");
            }

            return false;
        }));
    }

    [Fact]
    public async Task An_engine_that_stops_before_its_first_answer_is_not_waited_for()
    {
        var refused = await Assert.ThrowsAsync<EngineException>(() => FirstAnswer(NeverAnswers, () => true, ProcessHardening.RefusedExitCode));

        Assert.Equal(EngineLauncher.EarlyExitMessage(ProcessHardening.RefusedExitCode), refused.Message);
    }

    [Fact]
    public async Task An_answer_already_there_counts_even_if_the_engine_has_just_stopped() =>
        Assert.Equal("prêt", await FirstAnswer(_ => Task.FromResult("prêt"), () => true, 0));

    [Fact]
    public async Task An_error_of_a_running_engine_and_an_abandoned_request_keep_their_own_reason()
    {
        var error = await Assert.ThrowsAsync<EngineException>(() => FirstAnswer(_ => Task.FromException<string>(new EngineException("sa raison")), () => false));
        Assert.Equal("sa raison", error.Message);

        using var request = new CancellationTokenSource();
        var waiting = FirstAnswer(NeverAnswers, () => request.IsCancellationRequested, 0, request.Token);
        await request.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    [Fact]
    public void The_simple_home_says_why_rights_did_not_open_when_maus_knows_it()
    {
        // Raison inconnue, ou simple « Non » à la demande de Windows : la phrase courte.
        const string Short = "Les droits n'ont pas été ouverts : rien n'a été changé.";
        Assert.Equal(Short, EngineLauncher.RightsNotOpenedReport(null));
        Assert.Equal(Short, EngineLauncher.RightsNotOpenedReport(new InvalidOperationException("détail technique")));
        Assert.Equal(Short, EngineLauncher.RightsNotOpenedReport(new EngineDeclinedException(EngineDeclinedException.DefaultMessage, new System.ComponentModel.Win32Exception(1223))));

        foreach (var code in new int?[] { ProcessHardening.RefusedExitCode, EngineServer.SecurityStopExitCode, null })
        {
            var reason = EngineLauncher.EarlyExitMessage(code);
            Assert.Equal(reason + " Rien n'a été changé.", EngineLauncher.RightsNotOpenedReport(new EngineException(reason)));
        }

        // MAUS hors d'un dossier protégé et « Non » à sa question : le conseil d'installation est gardé.
        Assert.Equal("Installez MAUS. Rien n'a été changé.", EngineLauncher.RightsNotOpenedReport(new EngineDeclinedException("Installez MAUS.")));
        Assert.Equal("Sans point. Rien n'a été changé.", EngineLauncher.RightsNotOpenedReport(new EngineException("Sans point")));
    }

    /// <summary>MAUS lancé « en tant qu'administrateur » sans une protection indispensable : il dit pourquoi il se ferme, et comment l'ouvrir.</summary>
    [Fact]
    public void A_window_started_as_administrator_without_a_required_protection_says_how_to_open_maus()
    {
        var text = Ui.ElevatedWindowRefused;

        Assert.StartsWith("Windows n'a pas mis en place une protection dont MAUS a besoin pour travailler avec les droits administrateur.", text, StringComparison.Ordinal);
        Assert.Contains(TestBench.Shown("ouvrez-le normalement (sans « Exécuter en tant qu'administrateur »)"), text, StringComparison.Ordinal);
        Assert.EndsWith("il fonctionnera en mode limité.", text, StringComparison.Ordinal);
    }
}
