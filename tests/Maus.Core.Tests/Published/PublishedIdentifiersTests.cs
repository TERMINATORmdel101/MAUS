using System.Text.RegularExpressions;
using Maus.Core.Follow;
using Maus.Core.Modules.M12Startup;

namespace Maus.Core.Tests.Published;

/// <summary>
/// L'identifiant d'un constat (« M11.free-space ») est recopié hors des modules (score, résumé, accueil, suivi) et gardé chez les
/// utilisateurs (marques « voulu », historique) : le renommer casse les deux sans aucune erreur. Ces essais lisent le code ; la partie
/// calculée d'un identifiant ($"M11.disk-{…}-health") y est notée « * ».
/// </summary>
public sealed partial class PublishedIdentifiersTests
{
    private const string FileName = "identifiants-publies.txt";

    private const string NeverRename = "Un identifiant publié ne se renomme pas : il porte aussi les marques « voulu » et l'historique des utilisateurs.";

    /// <summary>Identifiants écrits dans les modules et les catalogues.</summary>
    private static HashSet<string> Produced()
    {
        var core = Path.Combine(PublishedList.SourceFolder(), "Maus.Core");
        var ids = Identifiers(Path.Combine(core, "Modules"), "*.cs").Concat(Identifiers(Path.Combine(core, "Catalog"), "*.json"))
            .Select(id => id.Id)

            // Programmes au démarrage : la source est calculée elle aussi (« M12.hkcu-run-… »).
            .Where(id => id != "M12.*-*")
            .Concat(StartupAppsModule.EntrySourceIds.Select(source => $"M12.{source}-*"))
            .ToHashSet(StringComparer.Ordinal);

        // Seul identifiant écrit hors des modules : le Module 17 le prend dans WhatChanged.
        Assert.Contains("WhatChanged.DriversFindingId", File.ReadAllText(Path.Combine(core, "Modules", "M17Devices", "DevicesModule.cs")), StringComparison.Ordinal);
        ids.Add(WhatChanged.DriversFindingId);
        return ids;
    }

    private static IEnumerable<(string Id, string File)> Identifiers(string folder, string pattern) =>
        from file in Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories)
        from line in File.ReadLines(file)
        where !line.TrimStart().StartsWith("//", StringComparison.Ordinal)
        from Match match in Identifier().Matches(line)
        let id = Computed().Replace(match.Groups["id"].Value, "*")
        select (match.Groups["end"].Value == "{" || id[^1] is '.' or '-' ? id.TrimEnd('*') + "*" : id, Path.GetFileName(file));

    /// <summary>Le nom cité est celui d'un constat, ou son début (« M11.disk » pour « M11.disk-*-health »).</summary>
    private static bool Exists(string cited, IEnumerable<string> produced)
    {
        var start = cited.Split('*')[0];
        return produced.Any(id => id == cited
            || (id.StartsWith(start, StringComparison.Ordinal) && (cited.Contains('*') || id[start.Length] is '.' or '-'))
            || (id.Contains('*') && Regex.IsMatch(cited, "^" + Regex.Escape(id).Replace("\\*", ".+", StringComparison.Ordinal) + "$")));
    }

    [Fact]
    public void Every_finding_named_outside_the_modules_exists()
    {
        var source = PublishedList.SourceFolder();
        var modules = Path.Combine(source, "Maus.Core", "Modules");
        var cited = Directory.EnumerateDirectories(source)
            .SelectMany(Directory.EnumerateDirectories)
            .Where(folder => folder != modules && Path.GetFileName(folder) is not ("obj" or "bin"))
            .SelectMany(folder => Identifiers(folder, "*.cs"))
            .ToList();
        Assert.True(cited.Select(id => id.Id).Distinct().Count() >= 40, "Moins de 40 identifiants lus hors des modules : la lecture du code dans cet essai ne marche plus.");

        var produced = Produced();
        var orphans = cited.Where(id => !Exists(id.Id, produced)).Distinct().Select(id => $"{id.Id} ({id.File})").ToList();
        Assert.True(
            orphans.Count == 0,
            "Constats cités hors des modules, mais qu'aucun module ni catalogue ne produit : la ligne, le score ou le suivi qui les attend resterait vide sans erreur. Corriger le nom cité, ou "
            + $"remettre l'ancien nom dans le module s'il vient de changer. {NeverRename}\n" + string.Join("\n", orphans));
    }

    [Fact]
    public void No_published_identifier_disappears()
    {
        var published = PublishedList.Read(FileName);
        Assert.NotEmpty(published);

        var gone = published.Except(Produced()).ToList();
        Assert.True(
            gone.Count == 0,
            $"Identifiants publiés (tests/Maus.Core.Tests/Published/{FileName}) que le code n'écrit plus. {NeverRename} Remettre l'ancien nom ; si le contrôle est vraiment retiré ou refait, "
            + "demander à l'auteur, et prévoir la reprise des marques avant de retirer la ligne.\n" + string.Join("\n", gone));
    }

    [Fact]
    public void Every_identifier_of_the_code_is_in_the_published_list()
    {
        var published = PublishedList.Read(FileName);
        var added = Produced().Except(published).Order(StringComparer.Ordinal).ToList();
        if (PublishedList.Noting)
        {
            PublishedList.Write(FileName, published.Concat(added));
            return;
        }

        Assert.True(
            added.Count == 0,
            $"Identifiants nouveaux, absents de tests/Maus.Core.Tests/Published/{FileName}. Vérifier leur nom (il ne changera plus une fois publié), puis lancer, à la racine du dépôt : "
            + $"{PublishedList.Command}\n" + string.Join("\n", added));
    }

    [GeneratedRegex("""\"(?<id>M(?:0[1-9]|1\d|20)\.(?:[^"{}\s]|\{[^{}"]*\})*)(?<end>["{])""")]
    private static partial Regex Identifier();

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Computed();
}
