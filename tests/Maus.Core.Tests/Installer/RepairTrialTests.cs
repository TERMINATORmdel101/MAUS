using System.Security.AccessControl;
using System.Text.RegularExpressions;
using Maus.Core.Fixes;
using Maus.Core.Localization;
using Maus.Core.Rules;

namespace Maus.Core.Tests.Installer;

/// <summary>
/// L'essai de réparation fait par GitHub (tools/essai-reparation.ps1, travail « reparation » de build-installer.yml). Ce script change des
/// réglages de Windows : aucun de ces essais ne le lance. Ils le lisent, et un seul fait tourner sa boucle « Annuler », devant un faux MAUS.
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
        Assert.Equal("param([string]$Nouvelle, [string]$Ancienne, [string]$Images, [ValidateSet('avec-droits', 'comme-un-pc', 'sans-droits', 'refus', 'disque-formate', 'accidents', 'verdicts')][string]$Mode = 'avec-droits')", lines[0]);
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
    [InlineData("Accueil")]
    [InlineData("Constats")]
    [InlineData("Corrections de cette séance")]
    [InlineData("Annuler cette correction")]
    [InlineData("Chercher un constat")]
    [InlineData("Constaté :")]
    [InlineData("Pare-feu Windows")]
    [InlineData("activé pour tous les réseaux")]
    [InlineData("Écrans bleus (arrêts sur erreur système)")]
    [InlineData("Conforme")]
    [InlineData("Info")]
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
    [InlineData("Aucune correction n'a été appliquée.", "\"Aucune correction n'a été appliquée\"")]
    [InlineData("Aucun point de restauration : il n'a pas pu être créé, et l'utilisateur a choisi de continuer.", "'a choisi de continuer'")]
    [InlineData("Des corrections sont en cours. Si vous fermez MAUS, la correction commencée ira au bout, et les suivantes ne seront peut-être pas faites. Ce qui est fait restera annulable dans l'Historique au prochain lancement, sauf mention contraire.", "'la correction commencée ira au bout, et les suivantes ne seront peut-être pas faites'")]
    [InlineData("MAUS ou le PC s'est arrêté avant la fin des corrections du {0:d} : certaines sont peut-être faites. Dans l'Historique, la liste de vos corrections montre lesquelles, et ce qui s'annule.", "\"s'est arrêté avant la fin des corrections\"")]
    [InlineData("Corrections interrompues : {0:g}", "'^Corrections interrompues'")]
    [InlineData("Les corrections ont été interrompues : {0}. Consultez la page « Historique » pour annuler ce qui a été fait.", "'^Les corrections ont été interrompues'")]
    [InlineData("Corrections du {0:g}, interrompues par l'arrêt de MAUS ou du PC : celles qui ont été faites sont dans la liste.", "'celles qui ont été faites sont dans la liste'")]
    [InlineData("interrompue : à vérifier", "'interrompue : à vérifier$'")]
    [InlineData("interrompue : peut-être appliquée, « Annuler cette correction » vérifie", "interrompue : peut-être appliquée\"")]
    [InlineData("coupé pour : {0}", "'^coupé pour : ")]
    [InlineData("réseau public (café, hôtel)", " réseau public \\(café, hôtel\\)")]
    [InlineData(" (réglage imposé à Windows)", " \\(réglage imposé à Windows\\)$'")]
    [InlineData("aucun en {0} jours", "'^aucun en \\d+ jours$'")]
    [InlineData("Windows n'a de traces dans son journal Système que depuis le {0} : rien ne peut en être dit pour les jours d'avant.", "\"Windows n'a de traces dans son journal Système que depuis le ")]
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

        // Les points de restauration n'existent que là : Windows Server n'en a pas, et la question « Protection du système coupée » n'y vient pas.
        Assert.Contains("\n            machine: windows-11-arm\n            mode: accidents\n", trial, StringComparison.Ordinal);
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

        // Mot pour mot : mise en commentaire, ou avec un nom de variable faux, cette suite ne rendrait plus rien.
        Assert.Contains("\n    if ($rootRights) {\n        $left = try { Get-RootRights } catch { $_.Exception.Message }\n        try { Set-RootRights $rootRights } catch { Add-Ecart $_.Exception.Message }\n", script[script.IndexOf("\nfinally {\n", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    /// <summary>
    /// À la fin, une stratégie ou un effet visuel resté changé compte toujours, même si MAUS ne l'a pas noté. Ce que Windows a changé tout seul
    /// sur ces machines, le 26/12/2026, est seulement dit.
    /// </summary>
    [Fact]
    public void A_policy_or_a_visual_effect_left_changed_always_counts()
    {
        var counted = new Regex(AlwaysCounted().Match(File.ReadAllText(Script)).Groups[1].Value, RegexOptions.IgnoreCase);
        string[] others =
        [
            @"HKCU\Control Panel\Desktop\UserPreferencesMask",
            @"HKCU\Software\Policies\Microsoft\Windows\Explorer\DisableSearchBoxSuggestions",
            @"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection\AllowTelemetry",
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\PromptOnSecureDesktop",
        ];
        string[] byWindows =
        [
            @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore\LastIndex",
            @"HKLM\SYSTEM\CurrentControlSet\Services\BITS\Start",
            @"HKLM\SYSTEM\CurrentControlSet\Services\WinDefend\ImagePath",
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\Subscriptions\338387\ContentId",
        ];

        Assert.All(EmbeddedCatalog.LoadRegistryRules("m06-visual-rules.json").Select(r => $@"{r.Hive}\{r.Path}\{r.Name}").Concat(others), name => Assert.Matches(counted, name));
        Assert.All(byWindows, name => Assert.DoesNotMatch(counted, name));
    }

    /// <summary>
    /// La vraie boucle « Annuler » de l'Historique, devant un faux MAUS et une fausse horloge. MAUS pose sa question aussitôt, ignore un clic,
    /// les ignore tous, oublie une demande faite pendant son travail, ou la garde et pose sa question de lui-même, à n'importe quel dixième de
    /// seconde entre 2 et 30 s. S'il promet de la garder, un seul clic suffit, et une promesse non tenue arrête l'essai de GitHub. Rien de vrai
    /// n'est touché : une commande de cette boucle qui n'a pas son double ici arrête l'essai.
    /// </summary>
    [Fact]
    public async Task The_trial_sees_the_question_whenever_it_opens_and_tells_the_lost_clicks()
    {
        const string Fakes = """
            Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
            $kinds = [pscustomobject]@{}
            function Get-Session { @{ id = 'a' } }
            function Get-Name($Item) { $Item }
            function Save-Screen { }
            function Show-Engine { }
            function Wait-Undone { }
            function Open-History { }
            function Write-Host { }
            function Start-Sleep($Seconds) { $script:now += $Seconds }
            function Wait-For($What, $Seconds, $Look) {
                $end = $script:now + $Seconds
                while ($script:now -lt $end) { if ($found = & $Look) { return $found }; Start-Sleep 0.7 }
                throw "pas vu : $What"
            }
            # Un regard dure 0,4 s, et ne voit que ce qui était là à son début.
            function Test-Asked { $script:now -ge $script:asked }
            function Find-Question { $open = Test-Asked; Start-Sleep 0.4; if ($open) { 'question' } }
            function Find-Button { if (-not (Find-Question)) { 'Annuler cette séance' } }
            function Find-Item {
                $said = if ($script:now -ge $script:busy) { 'Annulation :' } elseif ($script:promises) { "Annulation en cours : attendez qu'elle soit finie avant d'en lancer une autre. Votre dernière demande est gardée : MAUS vous posera la question dès la fin, si vous restez sur cette page." } else { 'Annulation en cours : attendez' }
                [pscustomobject]@{ Said = $said } | Add-Member ScriptMethod GetCurrentPattern { @{ Current = @{ Value = $this.Said } } } -PassThru
            }
            function Push-Button($Button) {
                if ($Button -eq 'question') { throw 'clic sur la question' }
                if ($Button -ne 'Annuler cette séance') { return }
                if (Test-Asked) { throw [System.Windows.Automation.ElementNotEnabledException]::new() }
                $script:clicks++
                if ($script:clicks -le $script:deaf -or ($script:forgets -and $script:now -lt $script:busy)) { return }
                $script:asked = [math]::Max($script:now, $script:busy) + 0.5
            }
            function Test-Undo($Busy, $Deaf, $Forgets, $Promises) {
                $script:promises = $Promises; $script:now = 0; $script:asked = [double]::MaxValue; $script:clicks = 0; $script:busy = $Busy; $script:deaf = $Deaf; $script:forgets = $Forgets
                $script:notes = [Collections.Generic.List[string]]::new()
                try { Undo-FromHistory 'a'; "$($script:clicks) clic(s), $($script:notes.Count) note(s)" } catch { $_.Exception.Message }
            }
            $loop = [Management.Automation.Language.Parser]::ParseFile($file, [ref]$null, [ref]$null).Find({ $args[0].Name -eq 'Undo-FromHistory' }, $true)
            $loop.FindAll({ $args[0] -is [Management.Automation.Language.CommandAst] }, $true) | ForEach-Object { $_.GetCommandName() } |
                Where-Object { $_ -notlike '*-Object' -and -not (Test-Path "function:$_") } | ForEach-Object { "sans double : $_"; exit }
            . ([scriptblock]::Create($loop.Extent.Text))
            Test-Undo 0 0 $false
            Test-Undo 0 1 $false
            Test-Undo 0 99 $false
            Test-Undo 8 0 $true
            "$(@(20..300 | ForEach-Object { Test-Undo ($_ / 10) 0 $false } | Where-Object { $_ -notlike '*, 0 note(s)' }).Count) échec(s)"
            "$(@(20..300 | ForEach-Object { Test-Undo ($_ / 10) 0 $false $true } | Where-Object { $_ -ne '1 clic(s), 0 note(s)' }).Count) échec(s) d'une promesse tenue"
            Test-Undo 8 0 $true $true
            """;

        var (_, lines) = await InstallationTrialTests.RunAsync($"$file = {InstallationTrialTests.Quoted(Script)}\n{Fakes}");

        Assert.Equal(["1 clic(s), 0 note(s)", "2 clic(s), 1 note(s)", "« Annuler cette séance » : 3 clics, dont 3 perdus, et MAUS n'a jamais posé sa question", "2 clic(s), 0 note(s)", "0 échec(s)", "0 échec(s) d'une promesse tenue", "pas vu : question gardée, posée par MAUS sans autre clic"], lines);
    }

    /// <summary>La promesse attendue par l'essai est bien celle de MAUS : si la phrase changeait, l'essai recliquerait sans rien dire.</summary>
    [Fact]
    public void The_promise_awaited_by_the_trial_is_the_one_maus_makes()
    {
        var promise = AwaitedPromise().Match(File.ReadAllText(Script)).Groups[1].Value;

        Assert.NotEmpty(promise);
        Assert.Contains($"\"{promise} : MAUS vous posera la question", File.ReadAllText(Repository("src", "Maus.Core", "Localization", "i18n", "en.json")), StringComparison.Ordinal);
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

    [GeneratedRegex(@"-in \$written -or \$name -match '([^']+)'")]
    private static partial Regex AlwaysCounted();

    [GeneratedRegex(@"\$said -match '(Votre [^']+)'")]
    private static partial Regex AwaitedPromise();
}
