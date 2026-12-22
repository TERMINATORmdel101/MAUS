using System.Runtime.CompilerServices;
using System.Text;

namespace Maus.Core.Tests.Published;

/// <summary>
/// Listes de ce que les versions publiées ont déjà donné aux utilisateurs (textes « Constaté », identifiants), rangées dans ce dossier.
/// Une marque « voulu » s'appuie sur eux : une ligne publiée ne se retire jamais. Les lignes nouvelles s'ajoutent par
/// <see cref="Command"/>, que les messages d'échec redonnent.
/// </summary>
internal static class PublishedList
{
    /// <summary>À lancer dans PowerShell, à la racine du dépôt. Elle ajoute les lignes manquantes et n'en retire aucune.</summary>
    public const string Command =
        "$env:MAUS_NOTER_PUBLIES='1'; dotnet test tests/Maus.Core.Tests --filter \"FullyQualifiedName~Maus.Core.Tests.Published\"; $env:MAUS_NOTER_PUBLIES=$null";

    /// <summary>Vrai pendant <see cref="Command"/> : les lignes manquantes sont écrites au lieu de faire échouer le test.</summary>
    public static bool Noting => Environment.GetEnvironmentVariable("MAUS_NOTER_PUBLIES") == "1";

    /// <summary>Dossier <c>src</c> du dépôt.</summary>
    public static string SourceFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "src"));

    /// <summary>Lignes du fichier, sans les commentaires (« # ») ni les lignes vides.</summary>
    public static IReadOnlyList<string> Read(string file) =>
        [.. File.ReadAllLines(PathOf(file)).Where(line => line.Length > 0 && line[0] != '#')];

    /// <summary>Le contenu exact d'un fichier écrit par une version publiée (journal des corrections) : il ne se modifie jamais.</summary>
    public static string ReadText(string file) => File.ReadAllText(PathOf(file));

    /// <summary>Réécrit le fichier : ses commentaires, puis les lignes données, triées.</summary>
    public static void Write(string file, IEnumerable<string> lines)
    {
        var path = PathOf(file);
        var comments = File.ReadAllLines(path).Where(line => line.StartsWith('#'));
        File.WriteAllLines(path, comments.Concat(lines.Order(StringComparer.Ordinal)), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static string PathOf(string file, [CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, file);
}
