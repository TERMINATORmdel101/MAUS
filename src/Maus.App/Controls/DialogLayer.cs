using System.Windows;
using Maus.App.Views;

namespace Maus.App.Controls;

/// <summary>
/// Fenêtres qui bloquent MAUS jusqu'à la réponse. Une fenêtre « toujours au premier plan », la surveillance par exemple, couvre toute
/// fenêtre ordinaire, même active, et ne peut plus être déplacée pendant la question : celle-ci passe alors devant elle, avec ses boutons.
/// </summary>
internal static class DialogLayer
{
    /// <summary>À appeler avant l'affichage. Sans fenêtre au premier plan, rien ne change : la question ne couvre pas les autres logiciels.</summary>
    public static void Apply(Window dialog)
    {
        if (Application.Current is { } application && MustStayAbove(application.Windows.OfType<Window>().Where(w => w.IsVisible && !ReferenceEquals(w, dialog))))
        {
            dialog.Topmost = true;
        }
    }

    /// <param name="shown">Fenêtres affichées. Le compteur d'images par seconde ne compte pas : petit, dans un coin, il laisse passer les clics.</param>
    internal static bool MustStayAbove(IEnumerable<Window> shown) => shown.Any(w => w.Topmost && w is not FpsOverlayWindow);
}
