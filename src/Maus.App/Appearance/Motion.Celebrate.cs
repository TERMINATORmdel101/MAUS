using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Maus.App.Appearance;

/// <summary>Un confetti de la petite fête : d'où il part, quand, combien de temps il tombe, jusqu'où, et de combien il tourne.</summary>
internal readonly record struct ConfettiPiece(double X, TimeSpan Delay, TimeSpan Fall, double Drop, double Drift, double Turn, int Ink, bool Square);

/// <summary>Petite fête de la carte « MAUS a 3 mois » (demande du porteur, 25/11/2026).</summary>
public static partial class Motion
{
    /// <summary>Durée de la fête, dernier confetti compris : 2 secondes au plus.</summary>
    internal static readonly TimeSpan CelebrationLength = TimeSpan.FromMilliseconds(1700);

    private const int ConfettiCount = 18;

    /// <summary>Opacité la plus forte d'un confetti : il apparaît et s'efface en douceur, sans éclat.</summary>
    internal const double ConfettiOpacity = 0.85;

    /// <summary>Temps d'apparition d'un confetti, de transparent à <see cref="ConfettiOpacity"/>.</summary>
    internal static readonly TimeSpan ConfettiFadeIn = TimeSpan.FromMilliseconds(250);

    /// <summary>Les encres des quatre couleurs du logo et du lilas : lisibles en thème clair comme en thème sombre.</summary>
    private static readonly string[] ConfettiInks = ["PastelBlueInk", "PastelRoseInk", "PastelMintInk", "PastelSandInk", "PastelLilacInk"];

    /// <summary>Quand la valeur passe à vrai, des confettis tombent une fois sur le cadre (un <see cref="Canvas"/> posé sur la carte).</summary>
    public static readonly DependencyProperty CelebrateWhenProperty = DependencyProperty.RegisterAttached(
        "CelebrateWhen", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnCelebrateWhenChanged));

    public static bool GetCelebrateWhen(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(CelebrateWhenProperty);
    }

    public static void SetCelebrateWhen(DependencyObject element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(CelebrateWhenProperty, value);
    }

    private static void OnCelebrateWhenChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not Canvas canvas)
        {
            return;
        }

        if (e.NewValue is not true)
        {
            canvas.Children.Clear();
            return;
        }

        // La carte vient d'apparaître : elle n'a sa taille qu'après la mise en page.
        canvas.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Celebrate(canvas));
    }

    /// <summary>
    /// Des confettis tombent doucement sur la carte puis s'effacent, en moins de 2 secondes : ni clignotement, ni éclair, ni son, et
    /// rien qui intercepte la souris. Rien du tout si les animations sont coupées (Paramètres de MAUS ou de Windows) ou si la carte
    /// ne se voit pas.
    /// </summary>
    internal static void Celebrate(Canvas canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        canvas.Children.Clear();
        if (!IsEnabled || !canvas.IsVisible || canvas.ActualWidth < 1 || canvas.ActualHeight < 1)
        {
            return;
        }

        foreach (var plan in ConfettiPlan(canvas.ActualWidth, canvas.ActualHeight))
        {
            var size = plan.Square ? (Width: 6.0, Height: 6.0) : (Width: 8.0, Height: 4.0);
            var piece = new Rectangle
            {
                Width = size.Width,
                Height = size.Height,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Fill = canvas.TryFindResource(ConfettiInks[plan.Ink]) as Brush ?? Brushes.Gray,
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 0.5),
            };
            var turn = new RotateTransform();
            var move = new TranslateTransform(0, -size.Height);
            piece.RenderTransform = new TransformGroup { Children = { turn, move } };
            Canvas.SetLeft(piece, plan.X - (size.Width / 2));
            Canvas.SetTop(piece, 0);
            canvas.Children.Add(piece);

            var fall = new Duration(plan.Fall);
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-size.Height, plan.Drop, fall) { BeginTime = plan.Delay, EasingFunction = Ease });
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, plan.Drift, fall) { BeginTime = plan.Delay });
            turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, plan.Turn, fall) { BeginTime = plan.Delay });

            // Apparition et effacement progressifs : l'opacité ne fait jamais de saut.
            var fade = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(plan.Delay)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(ConfettiOpacity, KeyTime.FromTimeSpan(plan.Delay + ConfettiFadeIn)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(ConfettiOpacity, KeyTime.FromTimeSpan(plan.Delay + (plan.Fall * 0.6))));
            fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(plan.Delay + plan.Fall), Ease));
            fade.Completed += (_, _) => canvas.Children.Remove(piece);
            piece.BeginAnimation(UIElement.OpacityProperty, fade);
        }
    }

    /// <summary>
    /// Places et trajets des confettis, fixes et répartis sur la largeur : rien d'aléatoire, la fête est la même à chaque fois. Chacun
    /// part dans les 300 premières millisecondes et a fini avant <see cref="CelebrationLength"/>.
    /// </summary>
    internal static IReadOnlyList<ConfettiPiece> ConfettiPlan(double width, double height)
    {
        var pieces = new List<ConfettiPiece>(ConfettiCount);
        for (var i = 0; i < ConfettiCount; i++)
        {
            var side = i % 2 == 0 ? 1 : -1;
            pieces.Add(new(
                X: width * (i + 0.5) / ConfettiCount,
                Delay: TimeSpan.FromMilliseconds(i * 37 % 300),
                Fall: TimeSpan.FromMilliseconds(1100 + (i * 53 % 300)),
                Drop: Math.Min(height, 140) * (0.55 + (i % 4 * 0.12)),
                Drift: side * (6 + (i % 7)),
                Turn: side * (90 + (i * 20 % 180)),
                Ink: i % ConfettiInks.Length,
                Square: i % 3 == 0));
        }

        return pieces;
    }
}
