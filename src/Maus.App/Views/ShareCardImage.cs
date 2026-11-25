using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Maus.App.Controls;
using Maus.Core.Reporting;

namespace Maus.App.Views;

/// <summary>
/// L'image à partager (0.8.8), dessinée hors écran avec <see cref="RenderTargetBitmap"/> : aucune fenêtre, aucun réseau, aucune
/// bibliothèque, et seulement les textes de <see cref="ShareCardContent.ImageTexts"/>. Ses couleurs sont fixées ici (pas les pinceaux
/// du thème de la fenêtre) : l'image est la même partout où elle est collée, en clair ou en sombre selon l'apparence de MAUS.
/// </summary>
public static class ShareCardImage
{
    private static readonly FontFamily Font = new("Segoe UI Variable Display, Segoe UI");

    /// <summary>Couleurs d'une apparence : fond (dégradé), cadre du score, texte, texte discret, filets, titre du score.</summary>
    private sealed record Look(Color Top, Color Bottom, Color Panel, Color PanelEdge, Color Text, Color Muted, Color Line, Color Accent);

    private static readonly Look Dark = new(
        Color.FromRgb(0x14, 0x16, 0x1C), Color.FromRgb(0x1E, 0x22, 0x2D), Color.FromRgb(0x24, 0x28, 0x34), Color.FromRgb(0x33, 0x38, 0x47),
        Color.FromRgb(0xF3, 0xF4, 0xF6), Color.FromRgb(0xA9, 0xAF, 0xBC), Color.FromRgb(0x34, 0x39, 0x48), Color.FromRgb(0xFF, 0x7A, 0x8C));

    private static readonly Look Light = new(
        Color.FromRgb(0xF4, 0xF5, 0xF8), Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xDD, 0xE1, 0xE8),
        Color.FromRgb(0x1B, 0x1E, 0x24), Color.FromRgb(0x58, 0x5E, 0x6B), Color.FromRgb(0xE1, 0xE4, 0xEA), Palette.RedColor);

    /// <summary>L'image prête à enregistrer ou à copier : 1200 × 630 pixels à 96 points par pouce.</summary>
    public static BitmapSource Render(ShareCardContent content, bool dark)
    {
        var root = Compose(content, dark);
        root.Measure(new Size(ShareCard.Width, ShareCard.Height));
        root.Arrange(new Rect(0, 0, ShareCard.Width, ShareCard.Height));
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap(ShareCard.Width, ShareCard.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Le fichier PNG de l'image.</summary>
    public static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>L'image en éléments WPF, mise en page pour 1200 × 630 (les tests y lisent les textes).</summary>
    public static FrameworkElement Compose(ShareCardContent content, bool dark)
    {
        ArgumentNullException.ThrowIfNull(content);
        var look = dark ? Dark : Light;

        var root = new Grid
        {
            Width = ShareCard.Width,
            Height = ShareCard.Height,
            ClipToBounds = true,
            Background = Frozen(new LinearGradientBrush(look.Top, look.Bottom, 90)),
        };
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
        root.RowDefinitions.Add(new RowDefinition());

        // Les quatre couleurs de M·A·U·S en bandeau.
        var stripe = new UniformGrid { Rows = 1 };
        foreach (var color in new[] { Palette.Blue, Palette.Red, Palette.Green, Palette.Gold })
        {
            stripe.Children.Add(new Border { Background = color });
        }

        root.Children.Add(stripe);

        var page = new DockPanel { Margin = new Thickness(60, 32, 60, 30), LastChildFill = true };
        Grid.SetRow(page, 1);
        root.Children.Add(page);

        page.Children.Add(Header(content, look));
        page.Children.Add(Footer(content, look));
        page.Children.Add(Body(content, look));
        return root;
    }

    private static DockPanel Header(ShareCardContent content, Look look)
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 24) };
        DockPanel.SetDock(header, Dock.Top);
        foreach (var letter in new[] { "M", "A", "U", "S" })
        {
            var tile = new LetterTile { Text = letter, Fill = Brand(letter), Width = 50, Height = 50, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(tile, Dock.Left);
            header.Children.Add(tile);
        }

        header.Children.Add(Text(content.Title, 38, FontWeights.SemiBold, look.Text, new Thickness(16, 0, 0, 0)));
        return header;
    }

    private static DockPanel Footer(ShareCardContent content, Look look)
    {
        var footer = new DockPanel { Margin = new Thickness(0, 20, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        var line = new Border { Height = 1, Background = Frozen(new SolidColorBrush(look.Line)), Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(line, Dock.Top);
        footer.Children.Add(line);
        var address = Text(content.Address, 21, FontWeights.Normal, look.Muted);
        address.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(address, Dock.Right);
        footer.Children.Add(address);
        footer.Children.Add(Text(content.Brand, 24, FontWeights.Bold, look.Text));
        return footer;
    }

    /// <summary>Les pièces à gauche, le score du benchmark à droite ; sans score, les pièces prennent toute la largeur.</summary>
    private static Grid Body(ShareCardContent content, Look look)
    {
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var hasScore = content.Score is not null;
        if (hasScore)
        {
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });
        }

        var width = ShareCard.Width - 120 - (hasScore ? 420 + 40 : 0);
        var parts = new StackPanel { Width = width };
        foreach (var line in content.Hardware)
        {
            parts.Children.Add(Part(line.Letter, line.Label, line.Value, null, look));
        }

        if (content.Health is { } health)
        {
            parts.Children.Add(Part("S", health.Label, health.Value, health.Meaning, look));
        }

        // Un nom très long ne déborde pas : l'ensemble rapetisse un peu, rien n'est coupé.
        body.Children.Add(new Viewbox { Child = parts, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left });

        if (content.Score is { } score)
        {
            var panel = ScorePanel(score, look);
            Grid.SetColumn(panel, 1);
            body.Children.Add(panel);
        }

        return body;
    }

    private static DockPanel Part(string letter, string label, string value, string? meaning, Look look)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var tile = new LetterTile { Text = letter, Fill = Brand(letter), Width = 42, Height = 42, Margin = new Thickness(0, 4, 18, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(tile, Dock.Left);
        row.Children.Add(tile);
        var texts = new StackPanel();
        texts.Children.Add(Text(label, 17, FontWeights.Normal, look.Muted));
        var main = Text(value, 26, FontWeights.SemiBold, look.Text);
        main.TextWrapping = TextWrapping.Wrap;
        texts.Children.Add(main);
        if (meaning is not null)
        {
            var note = Text(meaning, 15, FontWeights.Normal, look.Muted, new Thickness(0, 2, 0, 0));
            note.TextWrapping = TextWrapping.Wrap;
            texts.Children.Add(note);
        }

        row.Children.Add(texts);
        return row;
    }

    private static Border ScorePanel(ShareCardScore score, Look look)
    {
        var stack = new StackPanel();
        stack.Children.Add(Text(score.Title, 18, FontWeights.Bold, look.Accent));
        stack.Children.Add(Text(score.Points, 80, FontWeights.Bold, look.Text, new Thickness(-3, -6, 0, -8)));
        stack.Children.Add(Text(score.Caption, 18, FontWeights.Normal, look.Muted));
        stack.Children.Add(Text(score.Details, 17, FontWeights.Normal, look.Muted, new Thickness(0, 6, 0, 0)));
        if (score.Parts.Count > 0)
        {
            stack.Children.Add(new Border { Height = 1, Background = Frozen(new SolidColorBrush(look.Line)), Margin = new Thickness(0, 18, 0, 12) });
            foreach (var part in score.Parts)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var points = Text(part.Points, 18, FontWeights.SemiBold, look.Text, new Thickness(12, 0, 0, 0));
                DockPanel.SetDock(points, Dock.Right);
                row.Children.Add(points);
                var name = Text(part.Label, 17, FontWeights.Normal, look.Muted);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                row.Children.Add(name);
                stack.Children.Add(row);
            }
        }

        return new Border
        {
            Background = Frozen(new SolidColorBrush(look.Panel)),
            BorderBrush = Frozen(new SolidColorBrush(look.PanelEdge)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(30, 26, 30, 26),
            VerticalAlignment = VerticalAlignment.Center,
            Child = stack,
        };
    }

    private static TextBlock Text(string text, double size, FontWeight weight, Color color, Thickness? margin = null) => new()
    {
        Text = text,
        FontFamily = Font,
        FontSize = size,
        FontWeight = weight,
        Foreground = Frozen(new SolidColorBrush(color)),
        Margin = margin ?? default,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Couleur de la lettre, comme dans « Mon PC » et le logo.</summary>
    private static Brush Brand(string letter) => (Brush)new LetterToBrushConverter().Convert(letter, typeof(Brush), null!, System.Globalization.CultureInfo.InvariantCulture);

    private static T Frozen<T>(T brush)
        where T : Freezable
    {
        brush.Freeze();
        return brush;
    }
}
