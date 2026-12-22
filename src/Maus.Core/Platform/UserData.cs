namespace Maus.Core.Platform;

/// <summary>
/// Dossier où MAUS garde, sans droits administrateur, ce qui appartient à la personne : <c>%LOCALAPPDATA%\MAUS</c> (suivi, choix
/// d'affichage, fiches, journaux d'un processus sans droits). Une seule adresse pour tout le programme : les tests la remplacent
/// d'un coup, et aucun d'eux ne peut écrire dans le suivi du PC qui les lance.
/// </summary>
public static class UserData
{
    private static string? s_folder;

    public static string Folder => s_folder ?? DefaultFolder;

    internal static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MAUS");

    /// <summary>Tests seulement. Détourner la variable <c>LOCALAPPDATA</c> ne suffit pas : Windows rend parfois le vrai profil.</summary>
    internal static void UseFolder(string folder) => s_folder = folder;
}
