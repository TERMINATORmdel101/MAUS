using Maus.Core.Preferences;

namespace Maus.App;

/// <summary>
/// Choix « mode limité ou toutes les fonctionnalités » à l'ouverture (dans l'écran d'ouverture, puis dans la fenêtre qui
/// suit l'accueil) : réservé au mode technicien depuis la 0.8.8. En mode simple, MAUS s'ouvre sans droits et sans fenêtre
/// d'autorisation de Windows ; l'autorisation n'est demandée qu'au moment de réparer, ou de vérifier le reste. Les avertissements du premier
/// lancement, eux, restent dans les deux modes.
/// </summary>
internal static class OpeningOffer
{
    /// <param name="preferences">Choix enregistrés, lus à l'ouverture.</param>
    /// <param name="canElevate">Le moteur à la demande existe : MAUS tourne sans droits et peut en demander.</param>
    /// <returns><c>true</c> s'il faut proposer le choix du mode à l'ouverture.</returns>
    public static bool ShouldOfferModes(UserPreferences preferences, bool canElevate) =>
        canElevate && preferences.TechnicianMode && preferences.OfferAllFeatures;
}
