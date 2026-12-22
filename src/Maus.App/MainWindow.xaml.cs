using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Maus.App.Appearance;
using Maus.Core.Diagnostics;
using static Maus.Core.Localization.Texts;

namespace Maus.App;

public partial class MainWindow : Window
{
    private const double ZoomStep = ZoomKeys.Step;

    private readonly ScaleTransform _zoom = new(1, 1);

    private void OnBenchmarkDetail(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string kind } && DataContext is ViewModels.MainViewModel { Workshop: { } workshop } && workshop.BenchmarkDetailOf(kind) is { } detail)
        {
            BenchmarkOverlay.ShowDetail(detail);
        }
    }

    private void OnBenchmarkPicture(object sender, RoutedEventArgs e)
    {
        var workshop = (DataContext as ViewModels.MainViewModel)?.Workshop;
        workshop?.ClearBenchmarkImageStatus();
        BenchmarkOverlay.ShowPicture(workshop?.BenchmarkFullImage() ?? BenchmarkPicture.Source);
    }

    public MainWindow()
    {
        InitializeComponent();
        Controls.ScreenFit.Apply(this);
        ((FrameworkElement)Content).LayoutTransform = _zoom;
        ShowZoom();
        AppearanceManager.Changed += OnAppearanceChanged;
        Closed += (_, _) =>
        {
            AppearanceManager.Changed -= OnAppearanceChanged;
            (DataContext as ViewModels.MainViewModel)?.Shutdown();
        };
        SourceInitialized += (_, _) => RestorePlacement();

        // « Ouvrir MAUS » de l'alerte de la semaine ramène cette fenêtre si elle est déjà ouverte : elle montre alors ce que l'alerte annonce.
        Activated += (_, _) =>
        {
            if (DataContext is ViewModels.MainViewModel model)
            {
                model.RefreshWeeklyAuditAsync().Forget("accueil : audit de la semaine");
                model.Workshop.RefreshRecycleBinAsync().Forget("atelier : Corbeille");
            }
        };
        Loaded += (_, _) =>
        {
            // D'abord : MAUS peut s'ouvrir déjà réduit, et la dernière page rouverte ne mesure alors rien.
            TellIfMinimized();
            (DataContext as ViewModels.MainViewModel)?.RestoreView(Maus.App.Appearance.AppearanceManager.Current);
        };
        StateChanged += (_, _) => TellIfMinimized();
    }

    /// <summary>Fenêtre réduite : l'atelier ne mesure plus pour une page que personne ne voit.</summary>
    private void TellIfMinimized()
    {
        if (DataContext is ViewModels.MainViewModel { Workshop: { } workshop })
        {
            workshop.IsWindowMinimized = WindowState == WindowState.Minimized;
        }
    }

    private void OnAppearanceChanged(object? sender, EventArgs e) => ShowZoom();

    private void ShowZoom() => _zoom.ScaleX = _zoom.ScaleY = AppearanceManager.Current.UiZoomUsed;

    /// <summary>Ctrl + molette : plus grand ou plus petit (enregistré à la fermeture, avec la place de la fenêtre).</summary>
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        base.OnPreviewMouseWheel(e);
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            SetZoom(AppearanceManager.Current.UiZoomUsed + (e.Delta > 0 ? ZoomStep : -ZoomStep));
            e.Handled = true;
        }
    }

    /// <summary>Ctrl + 0 : taille normale. Ctrl avec « + » ou « - » : un cran de plus ou de moins (voir <see cref="ZoomKeys"/>).</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        base.OnPreviewKeyDown(e);
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.D0 or Key.NumPad0)
        {
            SetZoom(1);
            e.Handled = true;
        }
        else if (ZoomKeys.StepFor(e.Key, Keyboard.Modifiers) is var step and not 0)
        {
            SetZoom(AppearanceManager.Current.UiZoomUsed + step);
            e.Handled = true;
        }
    }

    internal void SetZoom(double zoom)
    {
        AppearanceManager.SetZoom(Math.Round(zoom / ZoomStep) * ZoomStep);
        ShowZoom();
        (DataContext as ViewModels.MainViewModel)?.RefreshOpenSettingsZoom();
    }

    /// <summary>Remet la fenêtre à sa dernière place, si elle reste visible (écran débranché, fichier modifié à la main) ; voir <see cref="Controls.ScreenFit.Reopen"/>.</summary>
    private void RestorePlacement()
    {
        if (Maus.App.Appearance.AppearanceManager.Current.MainWindow is not { } saved
            || !double.IsFinite(saved.Left) || !double.IsFinite(saved.Top) || !double.IsFinite(saved.Width) || !double.IsFinite(saved.Height))
        {
            return;
        }

        var inside = saved.Left >= SystemParameters.VirtualScreenLeft
            && saved.Top >= SystemParameters.VirtualScreenTop
            && saved.Left + 100 <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
            && saved.Top + 100 <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;

        // Le rectangle englobant a des trous quand les écrans sont de tailles différentes : le titre doit être sur un vrai écran.
        var scale = VisualTreeHelper.GetDpi(this);
        var title = Controls.ScreenFit.TitlePoint(saved);
        var place = Controls.ScreenFit.Reopen(
            saved,
            inside && Maus.Core.Platform.ScreenLocator.IsOnAScreen((int)(title.X * scale.DpiScaleX), (int)(title.Y * scale.DpiScaleY)),
            new Size(Math.Max(MinWidth, 640), Math.Max(MinHeight, 480)),
            SystemParameters.WorkArea,
            new Size(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight),
            new Size(SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight));
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = place.Left;
        Top = place.Top;
        Width = place.Width;
        Height = place.Height;
        if (saved.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    /// <summary>
    /// Fermer pendant une opération longue demande d'abord (<see cref="ViewModels.MainViewModel.ClosingQuestions"/>). Pas de
    /// refus pur et simple : une écriture bloquée ne doit pas rendre MAUS impossible à fermer.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (DataContext is ViewModels.MainViewModel busy
            && busy.ClosingQuestions(App.WindowsIsEnding).Any(question => !Views.QuestionWindow.Ask(T("Fermer MAUS ?"), question, Views.QuestionTone.Warning)))
        {
            e.Cancel = true;
        }

        if (!e.Cancel && DataContext is ViewModels.MainViewModel view)
        {
            view.RememberView(CurrentPlacement());
        }

        base.OnClosing(e);
    }

    /// <summary>Place et taille actuelles de la fenêtre.</summary>
    internal Maus.Core.Preferences.WindowPlacement CurrentPlacement()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        return new Maus.Core.Preferences.WindowPlacement(bounds.Left, bounds.Top, bounds.Width, bounds.Height, WindowState == WindowState.Maximized);
    }
}
