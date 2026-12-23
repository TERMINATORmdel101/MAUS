using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using Maus.Core.Platform;

namespace Maus.Tests;

/// <summary>
/// Avant le premier test de ce programme, les données de MAUS (suivi, carnet, températures, journaux) partent dans un dossier
/// temporaire, retiré à la fin. Un test qui oublie de donner son magasin n'écrit donc jamais dans le suivi de la personne qui
/// lance les tests : une vraie courbe de températures en a reçu plus de cent, inventées.
/// Au même moment, la carte graphique de ce PC est refusée à tous les tests : un essai qui voudrait s'en servir échoue et dit quoi
/// faire. Ceux qui dessinent passent par le rendu logiciel de Windows (WARP), le même sur tous les PC.
/// <para>
/// <c>MAUS_ESSAIS_CULTURE</c> (« en-US », par exemple) joue les tests avec ce réglage régional : les machines de GitHub sont en anglais, et un
/// test qui attend une date écrite selon le réglage du PC y tombe (la 0.8.9 en a eu deux). <c>tools/verifier.ps1</c> joue les deux.
/// </para>
/// </summary>
internal static class UserDataOfTests
{
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255", Justification = "Aucun autre moment ne précède tous les tests.")]
    internal static void Redirect()
    {
        if (Environment.GetEnvironmentVariable("MAUS_ESSAIS_CULTURE") is { Length: > 0 } name)
        {
            var culture = CultureInfo.GetCultureInfo(name);
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, culture);
            (CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture) = (culture, culture);
        }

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
