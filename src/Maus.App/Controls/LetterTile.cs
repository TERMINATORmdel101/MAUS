using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Maus.App.Controls;

/// <summary>Tuile de lettre rivetée, à la manière du logo (lettre ou icône blanche sur plaque de couleur, deux rivets dorés).</summary>
public sealed class LetterTile : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(LetterTile), new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(LetterTile), new FrameworkPropertyMetadata(Palette.Blue, FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Brush Fill
    {
        get => (Brush)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);

        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0)
        {
            return;
        }

        var rect = new Rect((ActualWidth - size) / 2, (ActualHeight - size) / 2, size, size);
        drawingContext.DrawRoundedRectangle(Fill, null, rect, size * 0.18, size * 0.18);
        var rivet = Math.Max(1.2, size * 0.06);
        drawingContext.DrawEllipse(Palette.Rivet, null, new Point(rect.Left + (size * 0.17), rect.Top + (size * 0.17)), rivet, rivet);
        drawingContext.DrawEllipse(Palette.Rivet, null, new Point(rect.Right - (size * 0.17), rect.Top + (size * 0.17)), rivet, rivet);

        // Les icônes de Windows sont rangées dans la zone privée d'Unicode, dans leur propre police.
        var icon = Text is [>= '\uE000' and <= '\uF8FF'];
        var text = new FormattedText(Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily(icon ? "Segoe Fluent Icons, Segoe MDL2 Assets" : "Segoe UI"), FontStyles.Normal, icon ? FontWeights.Normal : FontWeights.Black, FontStretches.Normal),
            size * 0.55, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawingContext.DrawText(text, new Point(rect.Left + ((size - text.Width) / 2), rect.Top + ((size - text.Height) / 2)));
    }
}
