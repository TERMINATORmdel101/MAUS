using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Maus.Core.Diagnostics;
using Maus.Core.Localization;

namespace Maus.Core.Tests.Installer;

/// <summary>
/// L'essai d'installation fait par GitHub (tools/essai-installation.ps1, travail « essai » de build-installer.yml) : seulement ce
/// qui décide. Rien n'est installé, aucun MAUS n'est ouvert : le script est chargé dans PowerShell pour ses fonctions, sans sa suite.
/// </summary>
public sealed partial class InstallationTrialTests : IDisposable
{
    private static readonly string PowerShell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

    private readonly string _folder = Directory.CreateTempSubdirectory("maus-essai-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    internal static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    private static string Script => Path.Combine(Root(), "tools", "essai-installation.ps1");

    internal static string Quoted(string text) => "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <summary>Ce que PowerShell écrit, ligne par ligne, et son code de sortie. « modules » : le PSModulePath hérité, pour l'essayer.</summary>
    internal static async Task<(int Code, string[] Lines)> RunAsync(string command, string? modules = null)
    {
        var start = new ProcessStartInfo(PowerShell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", "[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false; " + command })
        {
            start.ArgumentList.Add(argument);
        }

        if (modules is not null)
        {
            start.Environment["PSModulePath"] = modules;
        }

        // Même lancés par GitHub, ces essais n'installent rien.
        start.Environment.Remove("RUNNER_ENVIRONMENT");
        // Sans cette variable, PowerShell 5.1 reprend ses propres dossiers de modules.
        start.Environment.Remove("PSModulePath");
        using var shell = Process.Start(start)!;
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            var output = await shell.StandardOutput.ReadToEndAsync(limit.Token);
            await shell.WaitForExitAsync(limit.Token);
            return (shell.ExitCode, output.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries));
        }
        catch (OperationCanceledException)
        {
            shell.Kill();
            throw;
        }
    }

    /// <summary>Le résultat des fonctions du script ; une erreur donne une ligne « refusé ».</summary>
    private static async Task<string[]> DecideAsync(params string[] commands) =>
        (await RunAsync($". {Quoted(Script)}; " + string.Join("; ", commands.Select(c => $"try {{ {c} }} catch {{ 'refusé' }}")))).Lines;

    /// <summary>
    /// Le titre attendu est lu dans WelcomeWindow.cs et ses traductions. Titre changé exprès : changer aussi cette liste et
    /// l'essai de la fenêtre de bienvenue (PagesTests). Titre écrit autrement dans le code : adapter Get-WelcomeTitle.
    /// </summary>
    [Fact]
    public async Task The_expected_title_is_the_one_of_the_welcome_window_in_every_language()
    {
        string[] languages = [.. Texts.Languages.Select(l => l.Code)];
        const string French = "Bienvenue dans MAUS";

        var titles = await DecideAsync([.. languages.Select(l => $"Get-WelcomeTitle {Quoted(Root())} {Quoted(l)}")]);

        Assert.Equal(languages.Select(l => l == "fr" ? French : Texts.Load(l)[French]), titles);
        Assert.Equal(languages.Length, titles.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task A_title_that_cannot_be_read_stops_the_trial()
    {
        var window = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, @"src\Maus.App\Views")).FullName, "WelcomeWindow.cs");
        var english = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, @"src\Maus.Core\Localization\i18n")).FullName, "en.json");
        var read = $"Get-WelcomeTitle {Quoted(_folder)} 'en'";

        await File.WriteAllTextAsync(window, "        Title = Ui.Welcome;\r\n");
        await File.WriteAllTextAsync(english, "{\r\n  \"Bonjour\": \"Say \\\"hello\\\"\"\r\n}\r\n");
        Assert.Equal(["refusé"], await DecideAsync(read));

        await File.WriteAllTextAsync(window, "        Title = T(\"Bonsoir\");\r\n");
        Assert.Equal(["refusé"], await DecideAsync(read));

        await File.WriteAllTextAsync(window, "        Title = T(\"Bonjour\");\r\n");
        Assert.Equal(["Say \"hello\""], await DecideAsync(read));
    }

    [Fact]
    public async Task The_language_of_the_machine_is_chosen_as_maus_does()
    {
        string[] windows = ["fr", "en", "es", "de", "pt", "it", "ja", "iv"];

        Assert.Equal(windows.Select(Texts.FromLanguage), await DecideAsync([.. windows.Select(w => $"Get-MausLanguage {Quoted(w)}")]));
    }

    [Fact]
    public async Task Only_the_exact_title_is_recognised()
    {
        string[] others = ["", "MAUS", "MAUS — erreur", "Welcome to MAUS 1", "welcome to MAUS", "Bienvenue dans MAUS", Maus.Core.Legal.Disclaimer.Title];

        var answers = await DecideAsync(["Test-Title 'Welcome to MAUS' 'Welcome to MAUS'", "Test-Title '' ''", .. others.Select(o => $"Test-Title {Quoted(o)} 'Welcome to MAUS'")]);

        Assert.Equal(["True", "False", .. others.Select(_ => "False")], answers);
    }

    [Fact]
    public async Task An_error_noted_by_maus_is_found_in_either_folder()
    {
        var empty = Directory.CreateDirectory(Path.Combine(_folder, "vide")).FullName;
        await File.WriteAllTextAsync(Path.Combine(empty, "autre.txt"), "rien");
        var absent = Path.Combine(_folder, "absent");
        var noted = CrashLog.Write(Path.Combine(_folder, "logs"), new InvalidOperationException("essai"), "essai", new DateTime(2027, 1, 2, 3, 4, 5))!;
        Assert.NotNull(noted);

        var answers = await DecideAsync(
            "Get-LogFolder",
            $"@(Get-ErrorFile {Quoted(empty)}, {Quoted(absent)}).Count",
            $"Get-ErrorFile {Quoted(empty)}, {Quoted(absent)}, {Quoted(Path.GetDirectoryName(noted)!)}");

        var user = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MAUS", "logs");
        Assert.Equal([CrashLog.ProtectedFolder, user, "0", noted], answers);
    }

    [Fact]
    public async Task A_process_that_ended_is_no_longer_running() =>
        Assert.Equal(["True", "False", "False"], await DecideAsync(
            "Test-Running ([pscustomobject]@{ HasExited = $false })", "Test-Running ([pscustomobject]@{ HasExited = $true })", "Test-Running $null"));

    /// <summary>Les deux pannes à provoquer sur GitHub : MAUS s'arrête tout de suite, ou reste ouvert sur une boîte d'erreur.</summary>
    [Fact]
    public async Task A_missing_file_and_an_error_box_both_fail()
    {
        const string Expected = "Welcome to MAUS";

        Assert.Empty(await DecideAsync($"Get-Problem $true $null '{Expected}' '{Expected}' @()"));
        Assert.Equal(["MAUS s'est arrêté tout seul (code -1)."], await DecideAsync($"Get-Problem $false -1 '' '{Expected}' @()"));
        Assert.Equal(["L'écran de bienvenue n'est pas là. Attendu : « Welcome to MAUS ». Vu : fenêtre « MAUS »."], await DecideAsync($"Get-Problem $true $null 'MAUS' '{Expected}' @()"));
        Assert.Equal(["L'écran de bienvenue n'est pas là. Attendu : « Welcome to MAUS ». Vu : aucune fenêtre."], await DecideAsync($"Get-Problem $true $null '' '{Expected}' @()"));
        Assert.Equal(["MAUS a noté une erreur : erreur-1.txt, erreur-2.txt."], await DecideAsync($"Get-Problem $true $null '{Expected}' '{Expected}' @('C:\\a\\erreur-1.txt', 'C:\\b\\erreur-2.txt')"));
    }

    /// <summary>GitHub lance ces essais depuis PowerShell 7, dont les modules ne se chargent pas tous dans la version 5.1.</summary>
    [Fact]
    public async Task Modules_of_another_powershell_are_not_used()
    {
        var modules = Path.Combine(_folder, "Modules");
        var other = Directory.CreateDirectory(Path.Combine(modules, "Microsoft.PowerShell.Utility")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(other, "Microsoft.PowerShell.Utility.psd1"),
            "@{ ModuleVersion = '7.0.0.0'; PowerShellVersion = '7.0'; CmdletsToExport = 'New-Object', 'ConvertFrom-Json' }");

        var (_, lines) = await RunAsync("try { ConvertFrom-Json '\"lu\"' } catch { 'refusé' }", modules);

        Assert.Equal(["lu"], lines);
    }

    [Fact]
    public async Task Outside_github_the_script_refuses_before_doing_anything()
    {
        var (code, lines) = await RunAsync($"try {{ & {Quoted(Script)} -Dossier {Quoted(_folder)} }} catch {{ $_.Exception.Message; exit 1 }}");

        Assert.Equal(1, code);
        Assert.Equal(["Cet essai installe et retire MAUS : il ne tourne que sur une machine jetable de GitHub."], lines);
    }

    [Fact]
    public async Task The_trial_only_reads_the_repository_and_offers_the_failures_the_script_knows()
    {
        var workflow = (await File.ReadAllTextAsync(Path.Combine(Root(), ".github", "workflows", "build-installer.yml"))).ReplaceLineEndings("\n");
        var trial = workflow[workflow.IndexOf("\n  essai:\n", StringComparison.Ordinal)..];

        Assert.Contains("\n    needs: installateur\n", trial, StringComparison.Ordinal);
        Assert.Contains("\n    permissions:\n      contents: read\n    steps:\n", trial, StringComparison.Ordinal);
        Assert.DoesNotContain("secrets", trial, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", trial, StringComparison.OrdinalIgnoreCase);

        var failures = FailureChoices().Match(workflow).Groups[1].Captures.Select(c => c.Value).ToList();
        Assert.Equal(["aucune", "fichier-manquant", "boite-erreur"], failures);
        Assert.Equal(["Maus.Core.dll", "hostfxr.dll", "refusé"], await DecideAsync([.. failures.Append("").Append("autre").Select(f => $"Get-RemovedFile {Quoted(f)}")]));
    }

    /// <summary>Une étiquette comme « v7 » peut changer de contenu ; l'empreinte du commit, non.</summary>
    [Fact]
    public void Every_github_action_is_pinned_by_its_commit()
    {
        var used = Directory.EnumerateFiles(Path.Combine(Root(), ".github", "workflows"), "*.yml")
            .SelectMany(file => ActionUsed().Matches(File.ReadAllText(file)).Select(m => $"{Path.GetFileName(file)} : {m.Groups[1].Value}"))
            .ToList();

        Assert.NotEmpty(used);
        Assert.All(used, line => Assert.Matches("@[0-9a-f]{40} # v[0-9.]+$", line));
    }

    [GeneratedRegex(@"^\s*(?:- )?uses:\s*([^\r\n]*?)\s*$", RegexOptions.Multiline)]
    private static partial Regex ActionUsed();

    [GeneratedRegex(@"\n        options:\n(?:          - ([\w-]+)\n)+")]
    private static partial Regex FailureChoices();
}
