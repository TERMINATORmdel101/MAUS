using System.Windows;
using System.Windows.Controls;

namespace Maus.App.Views;

/// <summary>Fenêtre de dialogue écrite en C# : taille, position, ressources du thème et propriétaire communs ; elle tient dans l'écran.</summary>
public abstract class MausDialog : Window
{
    protected MausDialog(string title, double width)
    {
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Owner = Application.Current?.MainWindow is { IsVisible: true } main ? main : null;
        Controls.DialogLayer.Apply(this);
        SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
    }

    /// <summary>
    /// Contenu de la fenêtre. Sur un petit écran, ou un affichage agrandi, <paramref name="reading"/> défile ; ce qui le suit (les boutons, une
    /// ligne d'état) reste toujours à l'écran : sans cela, une réponse pouvait se trouver sous le bas de l'écran, hors d'atteinte.
    /// </summary>
    protected void Fill(double margin, UIElement[] reading, params UIElement[] always)
    {
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(always);

        var bottom = new StackPanel();
        foreach (var element in always)
        {
            bottom.Children.Add(element);
        }

        var body = new StackPanel();
        foreach (var element in reading)
        {
            body.Children.Add(element);
        }

        var panel = new DockPanel { Margin = new Thickness(margin) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        panel.Children.Add(bottom);
        panel.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = panel;
        Controls.ScreenFit.Apply(this);
    }

    /// <summary>Rangée de boutons, alignée à droite.</summary>
    protected static StackPanel ButtonRow(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var button in buttons)
        {
            row.Children.Add(button);
        }

        return row;
    }
}
