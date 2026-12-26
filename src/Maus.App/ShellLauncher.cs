using System.Diagnostics;
using System.IO;

namespace Maus.App;

/// <summary>
/// Ouvre une page web ou un dossier sans les droits administrateur de MAUS : la demande passe par explorer.exe,
/// qui la confie à l'Explorateur déjà ouvert dans la session (non élevé). À vérifier sur chaque version de Windows.
/// </summary>
public static class ShellLauncher
{
    public static void OpenUrl(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);

        if (url.Scheme is not ("https" or "http"))
        {
            return;
        }

        Start($"\"{url.AbsoluteUri}\"");
    }

    /// <summary>
    /// Ouvre la page « écrire un avis » de MAUS dans l'application Microsoft Store. Sans paramètre : l'adresse est fixe
    /// (<see cref="Maus.Core.ProjectLinks.StoreReview"/>), et <see cref="OpenUrl"/> reste limité à http et https.
    /// </summary>
    public static void OpenStoreReview() => Start($"\"{Maus.Core.ProjectLinks.StoreReview.AbsoluteUri}\"");

    /// <summary>Ouvre une page des Paramètres de Windows (adresse « ms-settings: »).</summary>
    public static void OpenSettings(string page)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (Maus.Core.Platform.SettingsPages.IsValid(page))
        {
            Start(page);
        }
    }

    /// <summary>La Corbeille, dans l'Explorateur : MAUS ne la vide pas, la personne le fait elle-même.</summary>
    public static void OpenRecycleBin() => Start("shell:RecycleBinFolder");

    /// <summary>Le dossier Téléchargements de la personne, où qu'il soit, dans l'Explorateur.</summary>
    public static void OpenDownloads() => Start("shell:Downloads");

    /// <summary>
    /// Le Moniteur de fiabilité, dans l'Explorateur : page du Panneau de configuration « Microsoft.ActionCenter » (Microsoft Learn, « Canonical
    /// Names of Control Panel Items »). Pas « perfmon /rel » : ce programme-là s'ouvre avec les droits administrateur.
    /// </summary>
    public static void OpenReliabilityMonitor() => Start(ReliabilityMonitor);

    internal const string ReliabilityMonitor = @"shell:::{BB64F8A7-BEE7-4E1A-AB8D-7D8273F7FDB6}\pageReliabilityView";

    public static void OpenFolder(string path)
    {
        if (Directory.Exists(path))
        {
            Start($"\"{path}\"");
        }
    }

    /// <summary>Ouvre un fichier avec le programme choisi par l'utilisateur (visionneuse d'images…), sans les droits de MAUS.</summary>
    public static void OpenFile(string path)
    {
        if (File.Exists(path))
        {
            Start($"\"{path}\"");
        }
    }

    /// <summary>Montre un fichier ou un dossier choisi dans son dossier ; supprimé ou déplacé depuis, ouvre ce dossier.</summary>
    public static void ShowInFolder(string path)
    {
        if (ShowArguments(path) is { } arguments)
        {
            Start(arguments);
        }
    }

    /// <summary><c>null</c> : ni l'élément ni son dossier ne sont là.</summary>
    internal static string? ShowArguments(string path) =>
        File.Exists(path) || Directory.Exists(path) ? $"/select,\"{path}\""
        : Path.GetDirectoryName(path) is { } folder && Directory.Exists(folder) ? $"\"{folder}\""
        : null;

    private static void Start(string arguments)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(Path.Combine(windows, "explorer.exe"), arguments) { UseShellExecute = false, WorkingDirectory = Maus.Core.Platform.SystemTool.WorkingFolder });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            // Rien à ouvrir : l'Explorateur est absent ou refuse la demande. MAUS ne relance rien avec ses propres droits.
        }
    }
}
