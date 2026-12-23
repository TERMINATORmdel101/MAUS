using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Maus.App.Appearance;
using Maus.App.Controls;
using Maus.Core.Preferences;

namespace Maus.App.Tests;

/// <summary>Petits écrans et affichage agrandi : une fenêtre s'ouvre dans la place utile, et une page revient à son compte rendu.</summary>
public sealed class ScreenFitTests
{
    [Theory]
    [InlineData(820, 600, 672, 672, 600)] // 1080p à 150 %
    [InlineData(820, 600, 492, 492, 492)] // 1080p à 200 %
    [InlineData(720, 420, 672, 672, 420)]
    [InlineData(820, 600, 1032, 820, 600)] // grand écran : rien ne change
    public void A_window_opens_within_the_screen_and_can_still_be_enlarged(double height, double minimum, double available, double expected, double expectedMinimum) => UiThread.Run(() =>
    {
        var window = new Window { Width = 620, Height = height, MinWidth = 480, MinHeight = minimum };

        ScreenFit.Apply(window, new Size(1280, available));

        Assert.Equal(expected, window.Height);
        Assert.Equal(expectedMinimum, window.MinHeight);
        Assert.Equal(620, window.Width);
        Assert.Equal(double.PositiveInfinity, window.MaxHeight);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(440, 1032, 440)]
    [InlineData(440, 492, 332)]
    [InlineData(420, 100, 0)]
    public void The_text_of_a_question_leaves_room_for_its_buttons(double wanted, double available, double expected) =>
        Assert.Equal(expected, ScreenFit.TextHeight(wanted, available));

    [Fact]
    public void Each_answer_is_brought_back_on_screen_by_its_beginning_but_not_on_a_hidden_page() => UiThread.Run(async () =>
    {
        var asked = 0;
        var target = Rect.Empty;
        var report = new TextBox { Height = 900 };
        report.RequestBringIntoView += (_, e) =>
        {
            asked++;
            target = e.TargetRect;
        };

        // Page pas affichée (autre onglet) : elle ne bouge pas.
        Motion.SetBringIntoViewOnChange(report, 1);
        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.Equal(0, asked);

        // Page chargée, sans rien montrer à l'écran.
        using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = MessageOnly }) { RootVisual = report };
        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.True(report.IsLoaded);
        Assert.Equal(0, asked);

        Motion.SetBringIntoViewOnChange(report, 2);
        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.Equal(1, asked);

        // Un compte rendu plus haut que la page : c'est son début qui est ramené.
        Assert.Equal(0, target.Top);
        Assert.InRange(target.Height, 1, 300);
    });

    [Fact]
    public void A_page_left_halfway_comes_back_to_its_top_when_asked_while_hidden() => UiThread.Run(async () =>
    {
        var viewer = new ScrollViewer { Content = new Border { Height = 5000 } };
        var host = new Border { Width = 300, Height = 200, Child = viewer };
        using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = MessageOnly }) { RootVisual = host };
        await Dispatcher.Yield(DispatcherPriority.Background);
        viewer.ScrollToVerticalOffset(1200);
        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.Equal(1200, viewer.VerticalOffset);

        // Autre onglet, puis retour sans demande : la position est gardée.
        host.Child = null;
        await Dispatcher.Yield(DispatcherPriority.Background);
        host.Child = viewer;
        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.Equal(1200, viewer.VerticalOffset);

        host.Child = null;
        await Dispatcher.Yield(DispatcherPriority.Background);
        PageScroll.SetTopOnChange(viewer, 1);
        host.Child = viewer;
        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.Equal(0, viewer.VerticalOffset);
    });

    /// <summary>
    /// Un clic sur un onglet donne aussitôt le clavier au premier bouton de sa page, qui demande à être vu : la page ne bouge pas pour
    /// autant. Ce qui est demandé ensuite (une réponse à montrer) la fait défiler comme d'habitude.
    /// </summary>
    [Fact]
    public void Coming_back_to_a_page_does_not_scroll_it_to_its_first_button() => UiThread.Run(async () =>
    {
        var button = new Button { Content = "bas", Height = 40, VerticalAlignment = VerticalAlignment.Bottom };
        var viewer = new ScrollViewer { Content = new Grid { Height = 1000, Children = { button } } };
        PageScroll.SetEnabled(viewer, true);
        var host = new Border { Width = 300, Height = 200 };
        using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = MessageOnly }) { RootVisual = host };
        await Dispatcher.Yield(DispatcherPriority.Background);

        for (var visit = 1; visit <= 2; visit++)
        {
            host.Child = viewer;
            host.UpdateLayout();
            button.BringIntoView();
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.Equal(0, viewer.VerticalOffset);
            host.Child = null;
            await Dispatcher.Yield(DispatcherPriority.Background);
        }

        host.Child = viewer;
        await Dispatcher.Yield(DispatcherPriority.Background);
        button.BringIntoView();
        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.Equal(viewer.ScrollableHeight, viewer.VerticalOffset);
        Assert.True(viewer.ScrollableHeight > 0);
    });

    /// <summary>La même chose par le vrai chemin : un clic sur l'onglet. Sans clavier libre (une autre fenêtre le tient), rien ne défile et rien n'est prouvé.</summary>
    [Fact]
    public void A_click_on_a_tab_leaves_its_page_at_the_top() => UiThread.Run(async () =>
    {
        var button = new Button { Content = "bas", Height = 40, VerticalAlignment = VerticalAlignment.Bottom };
        var viewer = new ScrollViewer { Content = new Grid { Height = 1000, Children = { button } } };
        PageScroll.SetEnabled(viewer, true);
        var second = new TabItem { Header = "deux", Content = viewer };
        var tabs = new TabControl { Width = 300, Height = 200, Items = { new TabItem { Header = "un", Content = new Button { Content = "ailleurs" } }, second } };
        using var page = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = MessageOnly }) { RootVisual = tabs };
        await Dispatcher.Yield(DispatcherPriority.Background);

        second.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        await Dispatcher.Yield(DispatcherPriority.Background);

        Assert.True(second.IsSelected);
        Assert.Equal(0, viewer.VerticalOffset);
    });

    [Fact]
    public void A_window_sized_by_its_content_never_grows_past_the_screen() => UiThread.Run(() =>
    {
        var window = new Window { Width = 640, SizeToContent = SizeToContent.Height, MaxHeight = 760 };

        ScreenFit.Apply(window, new Size(960, 492));

        Assert.Equal(492, window.MaxHeight);
        Assert.Equal(640, window.Width);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(200, 600, 1240, 1920, 1080, 1032, 200, 600)] // elle tient : rien ne bouge
    [InlineData(106, 600, 960, 960, 540, 492, 0, 492)] // 1080p à 200 %, taille gardée d'une ouverture plus haute
    [InlineData(106, 820, 1240, 1280, 720, 672, 0, 672)] // fermée à 100 %, rouverte à 150 %
    [InlineData(40, 600, 960, 911, 512, 464, 0, 464)] // 1366 x 768 à 150 %
    public void A_kept_place_on_the_main_screen_reopens_inside_its_usable_part(double top, double height, double width, double screenWidth, double screenHeight, double usable, double expectedTop, double expectedHeight)
    {
        var area = new Rect(0, 0, screenWidth, usable);
        var screen = new Size(screenWidth, screenHeight);

        foreach (var visible in new[] { true, false })
        {
            var place = ScreenFit.Reopen(new WindowPlacement(340, top, width, height, false), visible, new Size(960, 600), area, screen, screen);

            Assert.True(area.Contains(place), $"{place} sort de {area}.");
            Assert.Equal(expectedHeight, place.Height);
            if (visible)
            {
                Assert.Equal(expectedTop, place.Top);
            }
        }
    }

    [Fact]
    public void A_place_that_is_no_longer_visible_reopens_in_the_centre() =>
        Assert.Equal(new Rect(340, 106, 1240, 820), ScreenFit.Reopen(new WindowPlacement(5000, 5000, 1240, 820, false), visible: false, new Size(960, 600), new Rect(0, 0, 1920, 1032), new Size(1920, 1080), new Size(1920, 1080)));

    [Fact]
    public void A_place_kept_on_another_screen_is_left_alone() =>
        Assert.Equal(new Rect(2000, 50, 1600, 1300), ScreenFit.Reopen(new WindowPlacement(2000, 50, 1600, 1300, false), visible: true, new Size(960, 492), new Rect(0, 0, 960, 492), new Size(960, 540), new Size(4500, 1440)));

    [Theory]
    [InlineData(200, 46, 490, 2.0)] // elle remonte juste assez
    [InlineData(200, 46, 400, null)]
    [InlineData(200, 46, 700, 0.0)] // plus haute que l'écran : au moins son titre
    [InlineData(1500, 46, 700, null)] // autre écran
    [InlineData(double.NaN, double.NaN, 700, null)] // pas encore placée
    public void A_question_that_grows_rises_instead_of_hiding_its_buttons(double left, double top, double height, double? expected) =>
        Assert.Equal(expected, ScreenFit.TopAfterGrowing(left, top, height, new Rect(0, 0, 960, 492)));

    [Fact]
    public void The_message_about_a_covering_window_does_not_push_the_buttons_of_a_long_question() => UiThread.Run(() =>
    {
        var window = new Views.EngineConfirmationWindow("Essai", string.Join(' ', Enumerable.Repeat("Une phrase de la question.", 400)), new Maus.Core.Engine.Broker.EngineConfirmationGate(() => TimeSpan.Zero));
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(520, double.PositiveInfinity));
        var before = content.DesiredSize.Height;

        window.ShowCovered("essai");
        content.Measure(new Size(520, double.PositiveInfinity));

        Assert.True(before > 0);
        Assert.Equal(before, content.DesiredSize.Height);
        return Task.CompletedTask;
    });

    /// <summary>Une question longue se lit au clavier : le texte défile, et ces touches comptent pour le délai de « Oui » comme toutes les autres.</summary>
    [Fact]
    public void Page_keys_scroll_a_long_question_and_answer_nothing() => UiThread.Run(async () =>
    {
        var now = TimeSpan.FromSeconds(100);
        var gate = new Maus.Core.Engine.Broker.EngineConfirmationGate(() => now);
        var window = new Views.EngineConfirmationWindow("Essai", string.Join(' ', Enumerable.Repeat("Une phrase de la question.", 400)), gate);
        var content = (FrameworkElement)window.Content;
        var text = ((DockPanel)content).Children.OfType<ScrollViewer>().Single();

        // Le contenu est chargé dans une page cachée : la question elle-même ne s'affiche jamais.
        window.Content = null;
        (content.Width, content.Height) = (520, 400);
        using var source = new HwndSource(new HwndSourceParameters("essai") { WindowStyle = 0, ParentWindow = MessageOnly }) { RootVisual = content };
        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.True(text.ScrollableHeight > 0);

        async Task Press(Key key)
        {
            var pressed = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            window.RaiseEvent(pressed);
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.True(pressed.Handled);
        }

        // Les touches arrivent bien après l'ouverture : seul leur propre instant peut retarder « Oui ».
        now += TimeSpan.FromSeconds(30);
        await Press(Key.PageDown);
        var after = text.VerticalOffset;
        Assert.True(after > 0);
        await Press(Key.PageDown);
        Assert.True(text.VerticalOffset > after);
        await Press(Key.PageUp);
        Assert.Equal(after, text.VerticalOffset);

        // Boutons actifs depuis longtemps, mais une seconde seulement depuis la touche.
        Assert.Null(gate.Answer);
        Assert.False(text.Focusable);
        now -= TimeSpan.FromSeconds(10);
        gate.Activated();
        now += TimeSpan.FromSeconds(11);
        Assert.True(gate.ButtonsEnabled);
        Assert.False(gate.AcceptsKeyboardYes);
        now += TimeSpan.FromSeconds(1);
        Assert.True(gate.AcceptsKeyboardYes);
    });

    [Fact]
    public void The_question_of_the_engine_says_that_silence_means_no() => UiThread.Run(() =>
    {
        var window = new Views.EngineConfirmationWindow("Essai", "Une question.", new Maus.Core.Engine.Broker.EngineConfirmationGate(() => TimeSpan.Zero));
        var body = (StackPanel)((DockPanel)window.Content).Children.OfType<ScrollViewer>().Single().Content;

        Assert.Contains(body.Children.OfType<TextBlock>(), t => t.Text.EndsWith("Sans réponse au bout de 2 minutes, la réponse est Non.", StringComparison.Ordinal));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_question_of_the_engine_is_never_taller_than_the_screen() => UiThread.Run(() =>
    {
        var window = new Views.EngineConfirmationWindow("Essai", "Une question.", new Maus.Core.Engine.Broker.EngineConfirmationGate(() => TimeSpan.Zero));

        Assert.Equal(SizeToContent.Height, window.SizeToContent);
        Assert.Equal(SystemParameters.WorkArea.Height, window.MaxHeight);
        Assert.True(window.Topmost);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_acceptance_of_the_warnings_wraps_and_keeps_its_name() => UiThread.Run(() =>
    {
        var box = Views.WelcomeWindow.AcceptBox();

        var text = Assert.IsType<TextBlock>(box.Content);
        Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
        Assert.Equal(Maus.Core.Legal.Disclaimer.Acceptance, text.Text);
        Assert.Equal(text.Text, System.Windows.Automation.AutomationProperties.GetName(box));
        Assert.NotEqual(true, box.IsChecked);
        return Task.CompletedTask;
    });

    /// <summary>Parent des fenêtres qui ne reçoivent que des messages (<c>HWND_MESSAGE</c>, winuser.h) : jamais affichées.</summary>
    private static readonly IntPtr MessageOnly = new(-3);
}
