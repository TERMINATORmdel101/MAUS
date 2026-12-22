using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Maus.Core.Tests.Installer;

/// <summary>
/// Ce que les MAUS déjà installés ouvrent dans le dépôt, et ce que MAUS livre avec ses notices : un fichier renommé, ou un module
/// remplacé sans que la liste des notices suive, se voit ici avant la publication.
/// </summary>
public sealed partial class PublicationFilesTests
{
    private const string DoNotRename = "Ne pas renommer : des versions installées ouvrent cette adresse.";

    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    private static string Read(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>
    /// Les boutons de MAUS, du Store et du site d'aide ouvrent ces fichiers à une adresse fixe : <c>blob/main/…</c> pour un document,
    /// <c>template=…</c> pour un modèle de signalement. Les rangements du dépôt ne les déplacent pas.
    /// </summary>
    [Fact]
    public void Files_opened_by_installed_versions_are_still_there()
    {
        var opened = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [nameof(ProjectLinks.SecurityDesign)] = FileOf(ProjectLinks.SecurityDesign),
            [nameof(ProjectLinks.HardwareReport)] = FileOf(ProjectLinks.HardwareReport),
            [nameof(ProjectLinks.NewIssue)] = FileOf(ProjectLinks.NewIssue),
            // Adresses lues par le Store (politique de confidentialité) et par le site d'aide.
            ["PRIVACY"] = "PRIVACY",
            ["SECURITY.md"] = "SECURITY.md",
        };

        Assert.Equal("docs/store-security-design.md", opened[nameof(ProjectLinks.SecurityDesign)]);
        Assert.Equal(".github/ISSUE_TEMPLATE/compatibilite.md", opened[nameof(ProjectLinks.HardwareReport)]);
        Assert.Equal(".github/ISSUE_TEMPLATE/probleme.md", opened[nameof(ProjectLinks.NewIssue)]);
        foreach (var (what, file) in opened)
        {
            Assert.True(File.Exists(Path.Combine(Root(), file.Replace('/', Path.DirectorySeparatorChar))), $"{file} manque ({what}). {DoNotRename}");
        }
    }

    /// <summary>Le message qui suit « Sur GitHub (compte nécessaire) » dit de coller le résumé sous un titre : le modèle l'a encore, et le message le cite.</summary>
    [Fact]
    public void The_problem_template_keeps_the_title_the_paste_message_names()
    {
        const string title = "Résumé copié par MAUS";

        Assert.True(Read(".github/ISSUE_TEMPLATE/probleme.md").Contains(title, StringComparison.Ordinal),
            $"Le modèle probleme.md n'a plus le titre « {title} » : le message de MAUS dit de coller le résumé dessous. {DoNotRename}");
        Assert.True(Read("src/Maus.App/Ui.cs").Contains($"« {title} »", StringComparison.Ordinal),
            $"Le message de MAUS ne cite plus le titre « {title} » du modèle probleme.md.");
    }

    /// <summary>
    /// Le modèle de ticket dit à la personne quel bouton presser : il porte le nom que MAUS affiche, pas un ancien.
    /// </summary>
    [Fact]
    public void The_problem_template_names_the_button_that_MAUS_shows()
    {
        var ui = Read("src/Maus.App/Ui.cs");
        string Label(string property) => Regex.Match(ui, $@"public static string {property} => T\(""([^""]+)""\);").Groups[1].Value;
        var gitHub = Label("ReportOnGitHub");
        Assert.NotEmpty(gitHub);

        var template = Read(".github/ISSUE_TEMPLATE/probleme.md");
        Assert.Contains($"« {gitHub} »", template, StringComparison.Ordinal);
        Assert.DoesNotContain("Signaler sur GitHub", template, StringComparison.Ordinal);
        Assert.DoesNotContain("Report on GitHub", template, StringComparison.Ordinal);
        Assert.Contains("\"On GitHub (account required)\"", template, StringComparison.Ordinal);
    }

    /// <summary>
    /// Un contrôle qui ne peut rien lire ne dit jamais « conforme » : le dossier des fiches d'avant manque, ou une fiche en manque,
    /// et le script répond INDÉTERMINÉ (code 2), pas « rien n'a changé » (code 0). Le script est lancé pour de bon, sur des fiches
    /// fabriquées ici, sans réseau.
    /// </summary>
    [Fact]
    public void The_winget_check_never_says_nothing_changed_when_it_compared_nothing()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var version = Regex.Match(Read("Directory.Build.props"), "<Version>([^<]+)</Version>").Groups[1].Value.Trim();
        var iss = Read("installer/MAUS.iss");
        var appId = Regex.Match(iss, @"(?m)^AppId=\{\{([0-9A-Fa-f-]{36})\}?\s*$").Groups[1].Value.ToUpperInvariant();
        var minimum = Regex.Match(iss, @"(?m)^MinVersion=(\d+\.\d+\.\d+)\s*$").Groups[1].Value;
        var help = Regex.Match(Read("src/Maus.Core/ProjectLinks.cs"), "HelpSite \\{ get; \\} = new\\(\"([^\"]+)\"\\)").Groups[1].Value;
        Assert.NotEmpty(appId);
        Assert.NotEmpty(minimum);
        Assert.NotEmpty(help);

        const string id = "TERMINATORmdel101.MAUS";
        var installer = $"MAUS-{version}-installation.exe";
        var notes = $"https://github.com/TERMINATORmdel101/MAUS/releases/tag/{version}";
        var hash = new string('A', 64);
        var work = Path.Combine(Path.GetTempPath(), "maus-fiches-" + Guid.NewGuid().ToString("N"));
        try
        {
            var current = Path.Combine(work, "fiches");
            var previous = Path.Combine(work, "avant");
            var files = Path.Combine(work, "fichiers");
            Directory.CreateDirectory(current);
            Directory.CreateDirectory(files);
            File.WriteAllText(Path.Combine(files, installer + ".sha256"), $"{hash}  {installer}\n");
            var manifests = new Dictionary<string, string>
            {
                [id + ".yaml"] = $"PackageIdentifier: {id}\nPackageVersion: {version}\nManifestVersion: 1.6.0\n",
                [id + ".installer.yaml"] = $"PackageIdentifier: {id}\nPackageVersion: {version}\nMinimumOSVersion: {minimum}\nInstallerUrl: https://github.com/TERMINATORmdel101/MAUS/releases/download/{version}/{installer}\nInstallerSha256: {hash}\nProductCode: '{{{appId}}}_is1'\nReleaseDate: 2026-12-25\nManifestVersion: 1.6.0\n",
                [id + ".locale.en-US.yaml"] = $"PackageIdentifier: {id}\nPackageVersion: {version}\nPublisherSupportUrl: {help}\nReleaseNotesUrl: {notes}\nManifestVersion: 1.6.0\n",
                [id + ".locale.fr-FR.yaml"] = $"PackageIdentifier: {id}\nPackageVersion: {version}\nReleaseNotesUrl: {notes}\nManifestVersion: 1.6.0\n",
            };
            foreach (var (name, text) in manifests)
            {
                File.WriteAllText(Path.Combine(current, name), text);
            }

            int Run(params string[] extra)
            {
                var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(Root(), "tools", "fiches-winget.ps1"),
                    "-Fiches", current, "-Version", version, "-Dossier", files, "-Date", "2026-12-25" }.Concat(extra))
                {
                    start.ArgumentList.Add(argument);
                }

                using var process = Process.Start(start)!;
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                Assert.True(process.WaitForExit(120_000), "fiches-winget.ps1 ne finit pas.");
                Task.WaitAll(output, error);
                return process.ExitCode;
            }

            Assert.Equal(0, Run());

            // Le dossier d'avant manque ou est mal tapé : rien n'est comparé, le script ne conclut pas.
            Assert.Equal(2, Run("-Precedente", Path.Combine(work, "mal-tape")));

            // Les quatre fiches d'avant, identiques : comparées, rien d'autre n'a changé.
            Directory.CreateDirectory(previous);
            foreach (var name in manifests.Keys)
            {
                File.Copy(Path.Combine(current, name), Path.Combine(previous, name));
            }

            Assert.Equal(0, Run("-Precedente", previous));

            // Une fiche d'avant manque : les trois autres sont comparées, mais le script ne dit pas « rien n'a changé ».
            File.Delete(Path.Combine(previous, id + ".locale.fr-FR.yaml"));
            Assert.Equal(2, Run("-Precedente", previous));
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    /// <summary>
    /// Le contrôle d'une page publiée : un téléchargement coupé, un jeton refusé ou l'absence de git ne sont ni « absent », ni un refus
    /// de provenance, ni une erreur brute : ils finissent INDÉTERMINÉ. Lu dans le script, faute de pouvoir couper le réseau ici.
    /// </summary>
    [Fact]
    public void The_publication_check_ends_undetermined_when_it_cannot_read()
    {
        var script = Read("tools/verifier-publication.ps1");

        // Chaque téléchargement a son try/catch, et un fichier qui n'est pas venu n'est pas compté « absent ».
        Assert.Contains("try { Invoke-WebRequest", script, StringComparison.Ordinal);
        Assert.Contains("n'a pas pu être téléchargé", script, StringComparison.Ordinal);
        Assert.Contains("if ($notDownloaded.ContainsKey($name)) { continue }", script, StringComparison.Ordinal);

        // Un jeton dans l'environnement ne dispense pas de « gh auth status » ; l'échec de gh n'est un ÉCHEC que s'il parle d'attestation.
        Assert.DoesNotContain("[bool]$env:GH_TOKEN", script, StringComparison.Ordinal);
        Assert.Contains("(Invoke-Program 'gh' @('auth', 'status')).Code -eq 0", script, StringComparison.Ordinal);
        Assert.Contains("gh attestation verify n'a pas pu conclure", script, StringComparison.Ordinal);
        Assert.DoesNotContain("if ($verify.Code -ne 0) { Add-Result 'ECHEC'", script, StringComparison.Ordinal);

        // git absent : le commit n'est pas lu, le script continue.
        Assert.Contains("Get-Command git", script, StringComparison.Ordinal);
    }

    /// <summary>Les cinq modules PawnIO livrés dans MAUS sont ceux que THIRD-PARTY-NOTICES.md nomme, avec la même empreinte SHA-256.</summary>
    [Fact]
    public void The_pawnio_modules_shipped_match_the_notices()
    {
        var rows = NoticeRow().Matches(Read("THIRD-PARTY-NOTICES.md"))
            .ToDictionary(m => m.Groups["name"].Value, m => m.Groups["hash"].Value, StringComparer.Ordinal);
        var assembly = typeof(ProjectLinks).Assembly;
        const string prefix = "Maus.Core.PawnIo.";
        var shipped = assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(name => name[prefix.Length..], name => Hash(assembly, name), StringComparer.Ordinal);

        Assert.NotEmpty(rows);
        Assert.Equal(rows.Keys.Order(StringComparer.Ordinal), shipped.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, hash) in shipped)
        {
            Assert.True(rows[name] == hash,
                $"{name} : l'empreinte livrée est {hash}, THIRD-PARTY-NOTICES.md écrit {rows[name]}. Changer un module PawnIO demande l'accord de l'auteur, puis les notices et docs/store-security-design.md.");
        }
    }

    /// <summary>Le fichier du dépôt qu'une adresse du projet désigne.</summary>
    private static string FileOf(Uri address)
    {
        const string repository = "/TERMINATORmdel101/MAUS/";
        Assert.Equal("github.com", address.Host);
        Assert.StartsWith(repository, address.AbsolutePath, StringComparison.Ordinal);
        var path = address.AbsolutePath[repository.Length..];
        if (path.StartsWith("blob/main/", StringComparison.Ordinal))
        {
            return path["blob/main/".Length..];
        }

        var template = Regex.Match(address.Query, @"(?:^|[?&])template=([^&]+)");
        Assert.True(path == "issues/new" && template.Success, $"{address} : ni un fichier du dépôt (blob/main/…), ni un modèle de ticket (template=…). {DoNotRename}");
        return ".github/ISSUE_TEMPLATE/" + template.Groups[1].Value;
    }

    private static string Hash(Assembly assembly, string resource)
    {
        using var stream = assembly.GetManifestResourceStream(resource)!;
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>Une ligne du tableau des modules : le nom du fichier, puis l'empreinte écrite entre apostrophes inversées.</summary>
    [GeneratedRegex(@"^\| `(?<name>[A-Za-z0-9]+\.bin)` \|[^\r\n]*\| `(?<hash>[0-9a-f]{64})` \|\s*$", RegexOptions.Multiline)]
    private static partial Regex NoticeRow();
}
