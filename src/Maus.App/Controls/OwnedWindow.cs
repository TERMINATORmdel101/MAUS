using System.Windows;
using System.Windows.Interop;

namespace Maus.App.Controls;

/// <summary>
/// Fenêtres posées sur celle de MAUS, sans bouton dans la barre des tâches : réduites, elles sembleraient perdues, et celles qui attendent une
/// réponse laisseraient MAUS bloqué sans rien pour l'expliquer. Elles n'ont donc pas de bouton « Réduire ».
/// </summary>
internal static class OwnedWindow
{
    /// <summary>À appeler avant l'affichage.</summary>
    public static void Apply(Window window) =>
        window.SourceInitialized += (_, _) => Maus.Core.Platform.WindowButtons.RemoveMinimize(new WindowInteropHelper(window).Handle);
}
