using System.Windows;
using Maus.Core.Preferences;

namespace Maus.App.Controls;

/// <summary>
/// Fenêtres qui tiennent dans la place utile de l'écran (sans la barre des tâches). À appeler avant l'affichage : WPF centre la
/// fenêtre d'après la taille qu'elle a à ce moment-là. Seule la taille d'ouverture est réglée, sans maximum définitif : cette
/// mesure ne connaît que l'écran principal, et la fenêtre peut être agrandie sur un autre.
/// </summary>
internal static class ScreenFit
{
    /// <summary>Place gardée autour du texte d'une question : marges, titre et boutons.</summary>
    internal const double QuestionFrame = 160;

    public static void Apply(Window window) => Apply(window, SystemParameters.WorkArea.Size);

    internal static void Apply(Window window, Size area)
    {
        (window.Width, window.MinWidth) = WindowPlacement.FitOpening(window.Width, window.MinWidth, area.Width);
        if (window.SizeToContent is SizeToContent.Height or SizeToContent.WidthAndHeight)
        {
            // Réglée sur son contenu et pas redimensionnable : seul un maximum la retient.
            window.MaxHeight = Math.Min(window.MaxHeight, area.Height);
            return;
        }

        (window.Height, window.MinHeight) = WindowPlacement.FitOpening(window.Height, window.MinHeight, area.Height);
    }

    /// <summary>
    /// Place où rouvrir la fenêtre principale. Sur l'écran principal, elle tient tout entière dans la place utile, même si
    /// l'affichage a été agrandi depuis ; une place qui n'est plus visible est remplacée par le centre. Sur un autre écran, dont la
    /// place utile n'est pas connue ici, seul le bureau entier la limite.
    /// </summary>
    /// <param name="saved">Place et taille à la dernière fermeture.</param>
    /// <param name="visible">Cette place est encore sur un écran.</param>
    /// <param name="minimum">Taille minimale habituelle ; elle cède sur un écran principal plus petit.</param>
    /// <param name="area">Place utile de l'écran principal, sans la barre des tâches.</param>
    /// <param name="primary">Écran principal entier.</param>
    /// <param name="desktop">Tous les écrans réunis.</param>
    internal static Rect Reopen(WindowPlacement saved, bool visible, Size minimum, Rect area, Size primary, Size desktop)
    {
        if (visible && !new Rect(primary).Contains(TitlePoint(saved)))
        {
            return new Rect(saved.Left, saved.Top, WindowPlacement.FitSize(saved.Width, minimum.Width, desktop.Width), WindowPlacement.FitSize(saved.Height, minimum.Height, desktop.Height));
        }

        var width = WindowPlacement.FitSize(saved.Width, Math.Min(minimum.Width, area.Width), area.Width);
        var height = WindowPlacement.FitSize(saved.Height, Math.Min(minimum.Height, area.Height), area.Height);
        return new Rect(
            Inside(visible ? saved.Left : area.Left + ((area.Width - width) / 2), width, area.Left, area.Right),
            Inside(visible ? saved.Top : area.Top + ((area.Height - height) / 2), height, area.Top, area.Bottom),
            width,
            height);
    }

    /// <summary>Point de la barre de titre qui dit sur quel écran se trouve la fenêtre.</summary>
    internal static Point TitlePoint(WindowPlacement saved) => new(saved.Left + 100, saved.Top + 16);

    /// <summary>
    /// Fenêtre réglée sur son contenu : si elle grandit une fois ouverte, elle remonte, et ses boutons restent à l'écran. Écran
    /// principal seulement, le seul dont la place utile est connue ici.
    /// </summary>
    public static void RiseWhenGrowing(Window window) => window.SizeChanged += (_, e) =>
    {
        if (TopAfterGrowing(window.Left, window.Top, e.NewSize.Height, SystemParameters.WorkArea) is { } top)
        {
            window.Top = top;
        }
    };

    /// <summary>Nouvelle position du haut ; <c>null</c> si la fenêtre n'a pas à bouger (elle tient, est ailleurs, ou n'est pas encore placée).</summary>
    internal static double? TopAfterGrowing(double left, double top, double height, Rect area) =>
        area.Contains(left, top) && top + height > area.Bottom ? Inside(top, height, area.Top, area.Bottom) : null;

    private static double Inside(double start, double size, double from, double to) => Math.Max(from, Math.Min(start, to - size));

    /// <summary>Hauteur du texte d'une question avant qu'il défile : ses boutons restent à l'écran.</summary>
    public static double TextHeight(double wanted) => TextHeight(wanted, SystemParameters.WorkArea.Height);

    internal static double TextHeight(double wanted, double available) => Math.Min(wanted, Math.Max(0, available - QuestionFrame));
}
