namespace Maus.Core.Platform;

/// <summary>
/// Les essais automatiques ne font jamais travailler la carte graphique du PC qui les lance : ils la refusent dès le départ
/// (tests/UserDataOfTests.cs), et tout code qui crée un périphérique Direct3D sur une vraie carte passe par ici. Un essai qui
/// oublie de demander le rendu logiciel de Windows échoue donc, au lieu de dessiner sur la carte. Dans MAUS, rien n'est refusé.
/// </summary>
public static class GraphicsCardAccess
{
    private static volatile bool s_refused;

    /// <summary>Tests seulement, et sans retour possible.</summary>
    internal static void Refuse() => s_refused = true;

    /// <summary>À appeler avant de créer un périphérique sur une vraie carte.</summary>
    public static void ThrowIfRefused()
    {
        if (s_refused)
        {
            throw new NotSupportedException("Un essai automatique ne se sert jamais de la vraie carte graphique : demander le rendu logiciel de Windows (Warp.Device dans Maus.Core.Tests), ou donner une fausse carte.");
        }
    }
}
