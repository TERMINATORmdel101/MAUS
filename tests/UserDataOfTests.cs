using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Maus.Core.Platform;

namespace Maus.Tests;

/// <summary>
/// Avant le premier test de ce programme, les données de MAUS (suivi, carnet, températures, journaux) partent dans un dossier
/// temporaire, retiré à la fin. Un test qui oublie de donner son magasin n'écrit donc jamais dans le suivi de la personne qui
/// lance les tests : une vraie courbe de températures en a reçu plus de cent, inventées.
/// Au même moment, la carte graphique de ce PC est refusée à tous les tests : un essai qui voudrait s'en servir échoue et dit quoi
/// faire. Ceux qui dessinent passent par le rendu logiciel de Windows (WARP), le même sur tous les PC.
/// </summary>
internal static class UserDataOfTests
{
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255", Justification = "Aucun autre moment ne précède tous les tests.")]
    internal static void Redirect()
    {
        GraphicsCardAccess.Refuse();
        var folder = Directory.CreateTempSubdirectory("maus-donnees-").FullName;
        UserData.UseFolder(folder);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Fichier encore ouvert : il reste dans le dossier temporaire de Windows.
            }
        };
    }
}
