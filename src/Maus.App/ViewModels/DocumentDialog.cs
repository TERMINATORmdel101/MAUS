using Microsoft.Win32;

namespace Maus.App.ViewModels;

/// <summary>
/// Fenêtre d'enregistrement des documents (rapport, contrôle technique, dossier du PC, tableau CSV) : elle s'ouvre dans « Documents » la
/// première fois, puis dans le dernier dossier choisi (une clé USB, par exemple).
/// </summary>
internal static class DocumentDialog
{
    /// <summary>
    /// Sous ce numéro, Windows retient le dernier dossier de ces fenêtres à part de celui des autres (image à partager…). Tiré au hasard,
    /// à ne pas changer : le dossier retenu serait oublié.
    /// </summary>
    private static readonly Guid Remembered = new("92d013b5-9800-409f-b0f6-5703c31ec732");

    /// <summary>L'emplacement choisi ; <c>null</c> si l'utilisateur renonce.</summary>
    public static string? Ask(string suggested, string extension, string filter)
    {
        var dialog = Create(suggested, extension, filter);
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    internal static SaveFileDialog Create(string suggested, string extension, string filter) => new()
    {
        FileName = suggested,
        DefaultExt = extension,
        Filter = filter,

        // Jamais InitialDirectory, qui ramènerait chaque fois dans « Documents ».
        DefaultDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        ClientGuid = Remembered,
    };
}
