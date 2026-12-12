using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Maus.App.Controls;

/// <summary>
/// Fond de l'accueil simple : quatre lumières douces aux couleurs du logo, derrière les cartes translucides (demande du porteur
/// du 12/12/2026 : de la nuance, de la transparence, de l'animation). Elles dérivent très lentement, chacune sur une petite boucle
/// fermée. Économe : quatre dégradés, aucune image, aucun flou ; la dérive s'arrête dès que le fond ne se voit plus, que la
/// fenêtre n'est plus active ou que les animations sont coupées, et ne démarre pas sans carte graphique. Rien en contraste élevé.
/// </summary>
public sealed class Aura : FrameworkElement
{
    /// <summary>Avancement de la dérive, de 0 à 1, en boucle.</summary>
    private static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(
        "Phase", typeof(double), typeof(Aura), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnPhaseChanged));

    /// <summary>Suit le thème : les lumières n'ont pas la même force en clair et en sombre.</summary>
    private static readonly DependencyProperty ThemeProbeProperty = DependencyProperty.Register(
        "ThemeProbe", typeof(Brush), typeof(Aura), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Durée d'une boucle complète : assez lente pour ne jamais attirer l'œil.</summary>
    internal static readonly TimeSpan Loop = TimeSpan.FromSeconds(60);

    private static readonly Light[] Lights =
    [
        // Le rouge à gauche et le bleu à droite : au constat, ils tombent derrière « À réparer » et « À optimiser ».
        new(Palette.RedColor, -310, Bottom: false, 380, 250, 36, 22, 0.0),
        new(Palette.BlueColor, 320, Bottom: false, 360, 230, -30, 26, 1.7),
        new(Palette.GoldColor, -300, Bottom: true, 360, 230, 32, -24, 3.1),
        new(Palette.GreenColor, 310, Bottom: true, 380, 250, -34, -20, 4.6),
    ];

    private static readonly Brush[] OnDark = Brushes(0.5);

    private static readonly Brush[] OnLight = Brushes(0.42);

    private AnimationClock? _drift;

    public Aura()
    {
        IsHitTestVisible = false;
        SetResourceReference(ThemeProbeProperty, "ApplicationBackgroundBrush");
        Loaded += OnLoaded;
    }

    /// <summary>Nombre de lumières.</summary>
    internal static int Count => Lights.Length;

    /// <summary>
    /// Place d'une lumière pour une taille de fond et un avancement donnés. Chaque lumière tient tout entière dans le fond, dérive
    /// comprise : elle s'éteint avant le bord, qui ne se voit donc jamais, même quand la page coupe ce qui dépasse.
    /// </summary>
    internal static (Point Center, double RadiusX, double RadiusY) Place(int light, Size size, double phase)
    {
        var spec = Lights[light];
        var turn = phase * 2 * Math.PI;
        var radiusX = Math.Min(spec.RadiusX, size.Width * 0.34);
        var radiusY = Math.Min(spec.RadiusY, size.Height * 0.3);
        var reachX = Math.Min(Math.Abs(spec.DriftX), size.Width * 0.04);
        var reachY = Math.Min(Math.Abs(spec.DriftY), size.Height * 0.04);
        var away = Math.Max(0, Math.Min(Math.Abs(spec.X), (size.Width / 2) - radiusX - reachX));
        var restX = (size.Width / 2) + (Math.Sign(spec.X) * away);
        var restY = spec.Bottom ? size.Height - radiusY - reachY : radiusY + reachY;
        var center = new Point(
            restX + (Math.Sign(spec.DriftX) * reachX * Math.Sin(turn + spec.Turn)),
            restY + (Math.Sign(spec.DriftY) * reachY * Math.Sin((2 * turn) + spec.Turn)));
        return (center, radiusX, radiusY);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (ActualWidth < 1 || ActualHeight < 1 || SystemParameters.HighContrast)
        {
            return;
        }

        var size = new Size(ActualWidth, ActualHeight);
        var phase = (double)GetValue(PhaseProperty);
        var brushes = Appearance.AppearanceManager.IsDark ? OnDark : OnLight;
        for (var i = 0; i < Lights.Length; i++)
        {
            var (center, radiusX, radiusY) = Place(i, size, phase);
            drawingContext.DrawEllipse(brushes[i], null, center, radiusX, radiusY);
        }
    }

    private static Brush[] Brushes(double strength) => [.. Lights.Select(light => Glow(light.Color, strength))];

    /// <summary>Pleine au centre, éteinte au bord : la lumière n'a pas de contour.</summary>
    private static RadialGradientBrush Glow(Color color, double strength)
    {
        Color At(double share) => Color.FromArgb((byte)Math.Round(255 * strength * share), color.R, color.G, color.B);
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new GradientStop(At(1), 0));
        brush.GradientStops.Add(new GradientStop(At(0.5), 0.45));
        brush.GradientStops.Add(new GradientStop(At(0), 1));
        brush.Freeze();
        return brush;
    }

    /// <summary>Les animations viennent d'être coupées (Paramètres de MAUS ou de Windows) : la dérive s'arrête d'elle-même.</summary>
    private static void OnPhaseChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (!Appearance.Motion.IsEnabled)
        {
            ((Aura)element)._drift?.Controller?.Pause();
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;

        // Sans carte graphique (bureau à distance, machine virtuelle), les grands dégradés coûtent du processeur : fond immobile.
        if (Window.GetWindow(this) is not { } window || RenderCapability.Tier >> 16 < 2)
        {
            return;
        }

        var drift = new DoubleAnimation(0, 1, new Duration(Loop)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(drift, 12);
        var clock = drift.CreateClock();
        _drift = clock;
        ApplyAnimationClock(PhaseProperty, clock);

        void Update()
        {
            if (Appearance.Motion.IsEnabled && IsVisible && window.IsActive && window.WindowState != WindowState.Minimized)
            {
                clock.Controller?.Resume();
            }
            else
            {
                clock.Controller?.Pause();
            }
        }

        window.Activated += (_, _) => Update();
        window.Deactivated += (_, _) => Update();
        window.StateChanged += (_, _) => Update();
        IsVisibleChanged += (_, _) => Update();
        Update();
    }

    /// <summary>Une lumière : sa couleur, sa place par rapport au milieu, sa taille, et sa petite boucle.</summary>
    private readonly record struct Light(Color Color, double X, bool Bottom, double RadiusX, double RadiusY, double DriftX, double DriftY, double Turn);
}
