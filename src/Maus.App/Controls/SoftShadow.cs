using System.Windows;
using System.Windows.Media;

namespace Maus.App.Controls;

/// <summary>
/// Ombre douce d'une carte translucide. Elle n'est dessinée qu'autour de la carte, jamais dessous : une ombre vue à travers le
/// verre le ternirait. Portée vers le bas, comme une carte posée un peu au-dessus de la page. Sans flou : des contours de plus en
/// plus clairs, dessinés une seule fois. Rien en contraste élevé.
/// </summary>
public sealed class SoftShadow : FrameworkElement
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(SoftShadow), new FrameworkPropertyMetadata(22.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Suit le thème : l'ombre est plus forte en sombre, où elle se voit moins.</summary>
    private static readonly DependencyProperty ThemeProbeProperty = DependencyProperty.Register(
        "ThemeProbe", typeof(Brush), typeof(SoftShadow), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Étendue de l'ombre, du plus sombre au transparent.</summary>
    internal const double Spread = 26;

    /// <summary>Décalage vers le bas.</summary>
    internal const double Fall = 10;

    private const int Rings = 13;

    private static readonly Pen[] OnDark = Pens(0.6);

    private static readonly Pen[] OnLight = Pens(0.22);

    public SoftShadow()
    {
        IsHitTestVisible = false;
        SetResourceReference(ThemeProbeProperty, "ApplicationBackgroundBrush");
    }

    /// <summary>Arrondi des coins de la carte.</summary>
    public double Radius
    {
        get => (double)GetValue(RadiusProperty);
        set => SetValue(RadiusProperty, value);
    }

    /// <summary>Force de l'ombre à une distance du bord de la carte décalée, de 1 (collée) à 0 (au bout de l'étendue).</summary>
    internal static double Falloff(double distance)
    {
        var far = Math.Clamp((distance + (Spread / 2)) / Spread, 0, 1);
        return (1 - far) * (1 - far);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (ActualWidth < 1 || ActualHeight < 1 || SystemParameters.HighContrast)
        {
            return;
        }

        var card = new Rect(0, 0, ActualWidth, ActualHeight);
        var around = new CombinedGeometry(
            GeometryCombineMode.Exclude,
            new RectangleGeometry(Rect.Inflate(card, 2 * Spread, (2 * Spread) + Fall)),
            new RectangleGeometry(card, Radius, Radius));
        around.Freeze();

        var pens = Appearance.AppearanceManager.IsDark ? OnDark : OnLight;
        var step = Spread / Rings;
        drawingContext.PushClip(around);
        for (var i = 0; i < Rings; i++)
        {
            var distance = (-Spread / 2) + ((i + 0.5) * step);
            var ring = Rect.Inflate(card, distance, distance);
            ring.Offset(0, Fall);
            var corner = Math.Max(0, Radius + distance);
            drawingContext.DrawRoundedRectangle(null, pens[i], ring, corner, corner);
        }

        drawingContext.Pop();
    }

    private static Pen[] Pens(double strength)
    {
        var step = Spread / Rings;
        var pens = new Pen[Rings];
        for (var i = 0; i < Rings; i++)
        {
            var distance = (-Spread / 2) + ((i + 0.5) * step);
            var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * strength * Falloff(distance)), 0, 0, 0));
            brush.Freeze();
            pens[i] = new Pen(brush, step + 0.75);
            pens[i].Freeze();
        }

        return pens;
    }
}
