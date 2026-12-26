using System.Security.AccessControl;
using System.Text.RegularExpressions;
using Maus.Core.Fixes;
using Maus.Core.Localization;

namespace Maus.Core.Tests.Installer;

/// <summary>
/// L'essai de réparation fait par GitHub (tools/essai-reparation.ps1, travail « reparation » de build-installer.yml). Ce script change des
/// réglages de Windows : aucun de ces essais ne le lance, ils le lisent.
/// </summary>
public sealed partial class RepairTrialTests
{
    private static string Script => Path.Combine(InstallationTrialTests.Root(), "tools", "essai-reparation.ps1");

    private static string Repository(params string[] path) => Path.Combine([InstallationTrialTests.Root(), .. path]);

    /// <summary>Sur le PC de quelqu'un, il s'arrête avant de rien faire. C'est regardé dans le texte, jamais essayé.</summary>
    [Fact]
    public void Outside_github_the_script_stops_at_its_first_line()
    {
        var lines = File.ReadLines(Script).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').Take(3).ToList();

        // Mot pour mot : une valeur par défaut calculée tournerait avant la garde.
        Assert.Equal("param([string]$Nouvelle, [string]$Ancienne, [string]$Images, [ValidateSet('avec-droits', 'comme-un-pc', 'sans-droits', 'refus', 'disque-formate')][string]$Mode = 'avec-droits')", lines[0]);
        Assert.Equal("$ErrorActionPreference = 'Stop'", lines[1]);
        Assert.Equal("if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Cet essai change des réglages de Windows : il ne tourne que sur une machine jetable de GitHub.' }", lines[2]);
    }

    /// <summary>Une faute de frappe se voit ici, pas sur GitHub vingt minutes plus tard. Le script est relu par PowerShell, sans être lancé.</summary>
    [Fact]
    public async Task The_script_has_no_syntax_error()
    {
        var (_, lines) = await InstallationTrialTests.RunAsync(
            $"$errors = $null; $null = [Management.Automation.Language.Parser]::ParseFile({InstallationTrialTests.Quoted(Script)}, [ref]$null, [ref]$errors); \"fautes : $($errors.Count)\"; $errors | ForEach-Object {{ $_.Message }}");

        Assert.Equal(["fautes : 0"], lines);
    }

    /// <summary>
    /// Les textes que l'essai cherche à l'écran. L'un d'eux change dans MAUS : le changer aussi dans le script, puis ici. Le script garde
    /// l'ancien à côté du nouveau tant qu'une version publiée qui le montre est encore essayée.
    /// </summary>
    [Theory]
    [InlineData("Continuer")]
    [InlineData("Tester mon PC")]
    [InlineData("Refaire le test")]
    [InlineData("Voir tout le détail")]
    [InlineData("Réparer")]
    [InlineData("Optimiser")]
    [InlineData("Appliquer les corrections ?")]
    [InlineData("Protection du système coupée")]
    [InlineData("Point de restauration impossible")]
    [InlineData("C'est fait")]
    [InlineData("C'est terminé")]
    [InlineData("Voir ce qu'il reste")]
    [InlineData("Plus d'outils")]
    [InlineData("Historique")]
    [InlineData("Voir l'Historique")]
    [InlineData("Voir mes corrections")]
    [InlineData("Annuler cette séance")]
    [InlineData("Annuler ?")]
    [InlineData("Oui")]
    [InlineData("Non")]
    [InlineData("Résultat de la dernière annulation")]
    [InlineData("Désactiver les Widgets")]
    [InlineData("annulation sensible")]
    public void The_trial_looks_for_texts_that_maus_shows(string text)
    {
        Assert.Contains(text, SearchedTexts(), StringComparison.Ordinal);
        Assert.Contains(text, Texts.Load("en").Keys);
    }

    /// <summary>Ce que le script compose lui-même, ou n'écrit qu'en partie.</summary>
    [Theory]
    [InlineData("Réparer maintenant", "$Family maintenant")]
    [InlineData("Optimiser maintenant", "$Family maintenant")]
    [InlineData("Faire {0} réparation", "Faire \\d+ ${noun}s?")]
    [InlineData("Faire {0} optimisations", "Faire \\d+ ${noun}s?")]
    [InlineData("Annuler cette réparation", "Annuler (cette|ces) (réparation|optimisation)s?")]
    [InlineData("Annuler ces optimisations", "Annuler (cette|ces) (réparation|optimisation)s?")]
    [InlineData("MAUS (administrateur) : {0}", "MAUS \\(administrateur\\) : ")]
    [InlineData("J'ai lu ces avertissements et j'utilise MAUS sous ma responsabilité.", "J.ai lu ces avertissements")]
    [InlineData("Annulation en cours : attendez qu'elle soit finie avant d'en lancer une autre.", "en cours : attendez")]
    [InlineData("Windows bloque cette action, à cause d'une règle de ce PC. Que faire : essayez depuis un compte administrateur, ou demandez à la personne qui gère ce PC.", "règle de ce PC")]
    [InlineData("Fermer MAUS ?", "^Fermer MAUS")]
    [InlineData("Écrit, mais sans effet sur votre édition : Windows Famille ignore cette stratégie. Vous pouvez l'annuler depuis l'Historique.", "'^Écrit, mais'")]
    [InlineData("Écrit, mais Windows n'en tient pas compte pour l'instant (un autre réglage ou une application le remplace peut-être). Vous pouvez l'annuler depuis l'Historique.", "'^Écrit, mais'")]
    public void The_trial_follows_the_wording_of_maus(string shown, string searched)
    {
        Assert.Contains(searched, SearchedTexts(), StringComparison.Ordinal);
        Assert.Contains(shown, Texts.Load("en").Keys);
    }

    /// <summary>Le script sans ses commentaires, qui citent souvent les mêmes textes ; « \? » y redevient « ? ».</summary>
    private static string SearchedTexts() => string.Join('\n', File.ReadLines(Script).Where(l => !l.TrimStart().StartsWith('#'))).Replace("\\?", "?", StringComparison.Ordinal);

    [Theory]
    [InlineData("TestButton")]
    [InlineData("StopButton")]
    [InlineData("VerdictHeading")]
    public void The_trial_finds_the_marks_of_the_simple_home(string mark)
    {
        Assert.Contains($"'{mark}'", File.ReadAllText(Script), StringComparison.Ordinal);
        Assert.Contains($"x:Name=\"{mark}\"", File.ReadAllText(Repository("src", "Maus.App", "Views", "SimpleHome.xaml")), StringComparison.Ordinal);
    }

    /// <summary>Le travail de GitHub ne demande que des essais que le script connaît, et l'empreinte de chaque version publiée y est écrite.</summary>
    [Fact]
    public void The_workflow_asks_for_known_trials_and_checks_every_published_version()
    {
        var workflow = File.ReadAllText(Repository(".github", "workflows", "build-installer.yml")).ReplaceLineEndings("\n");
        var trial = workflow[workflow.IndexOf("\n  reparation:\n", StringComparison.Ordinal)..];

        Assert.Contains("\n    permissions:\n      contents: read\n    steps:\n", trial, StringComparison.Ordinal);
        var known = KnownModes().Match(File.ReadAllText(Script)).Groups[1].Captures.Select(c => c.Value).ToList();
        var asked = AskedMode().Matches(trial).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.Equal(known.Order(StringComparer.Ordinal), asked);

        var olds = OldVersion().Matches(trial).Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(olds);
        Assert.All(olds, old => Assert.Matches($"'{Regex.Escape(old)}' = '[0-9A-F]{{64}}'", trial));
        Assert.Equal(Folder().Count(trial), Folder().Matches(trial).Select(m => m.Value).Distinct().Count());

        // L'empreinte écrite est vraiment comparée, et le script reçoit le mode et l'ancienne version.
        Assert.Contains("\n          if (-not $hashes[$env:ANCIENNE] -or $hash -ne $hashes[$env:ANCIENNE]) { throw ", trial, StringComparison.Ordinal);
        Assert.Contains("\n          MODE: ${{ matrix.mode }}\n", trial, StringComparison.Ordinal);
        Assert.Contains("\n          ./tools/essai-reparation.ps1 -Nouvelle artifacts/nouvelle -Ancienne $old -Images artifacts/images -Mode $env:MODE\n", trial, StringComparison.Ordinal);
        Assert.Contains("\n            machine: windows-11-arm\n            mode: disque-formate\n", trial, StringComparison.Ordinal);
    }

    /// <summary>
    /// « disque-formate » : la racine du disque reçoit, avant l'installation, des droits que MAUS n'accepte que là, et que la 0.9.0 refusait
    /// partout. Ceux d'origine reviennent même après un échec.
    /// </summary>
    [Fact]
    public void The_formatted_disk_gets_the_rights_that_maus_used_to_refuse_and_gives_them_back()
    {
        var script = File.ReadAllText(Script).ReplaceLineEndings("\n");
        var root = new DirectorySecurity();
        root.SetSecurityDescriptorSddlForm("O:BAG:SY" + FormattedRights().Match(script).Groups[1].Value);

        Assert.True(WindowsDirectoryProtector.IsSafeAncestor(root, isWindowsDriveRoot: true));
        Assert.False(WindowsDirectoryProtector.IsSafeAncestor(root));
        Assert.Contains("\ntry {\n    if ($Mode -eq 'disque-formate') { $rootRights = Get-RootRights; Set-RootRights $formattedRights }\n", script, StringComparison.Ordinal);
        Assert.Contains("Set-RootRights $rootRights", script[script.IndexOf("\nfinally {\n", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\[ValidateSet\((?:'([\w-]+)'(?:, )?)+\)\]")]
    private static partial Regex KnownModes();

    [GeneratedRegex(@"\n            mode: ([\w-]+)")]
    private static partial Regex AskedMode();

    [GeneratedRegex(@"\n            ancienne: ([\d.]+)")]
    private static partial Regex OldVersion();

    [GeneratedRegex(@"\n            dossier: [\w-]+")]
    private static partial Regex Folder();

    [GeneratedRegex(@"\n\$formattedRights = '([^']+)'")]
    private static partial Regex FormattedRights();
}
