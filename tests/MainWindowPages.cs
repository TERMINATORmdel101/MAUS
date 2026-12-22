using System.Runtime.CompilerServices;

namespace Maus.Tests;

/// <summary>
/// Le dessin de la fenêtre principale, pour les essais qui le lisent comme un texte : <c>MainWindow.xaml</c>, puis les pages qui en
/// seraient sorties (<c>Views/Pages</c>, <c>Views/Shared</c>, <c>Views/Workshop</c>). Un essai qui vérifie une absence regarde ainsi
/// encore une page le jour où elle a son propre fichier. Une page rangée ailleurs : ajouter son dossier à <see cref="Folders"/>.
/// </summary>
internal static class MainWindowPages
{
    private static readonly string[] Folders = ["Pages", "Shared", "Workshop"];

    /// <summary>La fenêtre d'abord, puis les pages par ordre de nom ; un dossier absent est ignoré.</summary>
    public static IReadOnlyList<string> Files(string app) =>
    [
        Path.Combine(app, "MainWindow.xaml"),
        .. Folders.Select(f => Path.Combine(app, "Views", f)).Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateFiles(f, "*.xaml", SearchOption.AllDirectories).Order(StringComparer.Ordinal)),
    ];

    public static IReadOnlyList<string> Files() => Files(AppFolder());

    public static string Text() => string.Join(Environment.NewLine, Files().Select(File.ReadAllText));

    public static string[] Lines() => [.. Files().SelectMany(File.ReadLines)];

    private static string AppFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "src", "Maus.App"));
}
