using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.Views;

/// <summary>Test de l'écran : couleurs unies pour repérer les pixels morts, dégradé pour voir les défauts. La couleur ne change qu'au clic.</summary>
public sealed class ScreenTestWindow : Window
{
    private static readonly Brush[] Patterns =
    [
        Brushes.Black, Brushes.White, Brushes.Red, Brushes.Lime, Brushes.Blue, Brushes.Gray,
        new LinearGradientBrush(Colors.Black, Colors.White, 0),
    ];

    private readonly TextBlock _hint;
    private int _index;

    public ScreenTestWindow()
    {
        Title = T("Test de l'écran");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        Background = Patterns[0];
        if (Application.Current?.MainWindow is { IsVisible: true } main)
        {
            Left = main.Left;
            Top = main.Top;
        }

        WindowState = WindowState.Maximized;
        _hint = new TextBlock
        {
            Text = T("Cherchez les points d'une autre couleur. Clic ou espace : couleur suivante. Échap : quitter."),
            Foreground = Brushes.White,
            Background = Brushes.DimGray,
            Padding = new Thickness(14, 8, 14, 8),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 40),
        };
        Content = _hint;
        MouseDown += (_, _) => Next();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
            else
            {
                Next();
            }
        };
    }

    private void Next()
    {
        if (++_index >= Patterns.Length)
        {
            Close();
            return;
        }

        Background = Patterns[_index];
        _hint.Visibility = Visibility.Collapsed;
    }
}

/// <summary>
/// Test du clavier et de la souris. Seulement dans cette fenêtre, au premier plan, et rien n'est enregistré : les touches s'affichent,
/// puis tout disparaît à la fermeture. Fn est le plus souvent gérée par le clavier lui-même, et Windows garde ses raccourcis (Ctrl + Alt
/// + Suppr) : ils n'arrivent pas à la fenêtre, et le texte le dit. Le rythme de la souris vient de Raw Input, limité à la souris et à cette fenêtre.
/// </summary>
public sealed class InputTestWindow : Window
{
    private const int WmInput = 0x00FF;

    private readonly WrapPanel _keys = new() { Margin = new Thickness(0, 8, 0, 16) };
    private readonly HashSet<(int ScanCode, Key Key)> _seen = [];
    private readonly TextBlock _mouse = new() { TextWrapping = TextWrapping.Wrap };
    private readonly MouseRate _rate = new();
    private readonly ClickBounce _bounce = new();
    private readonly int[] _buttons = new int[5];
    private int _wheel;
    private int _shownRate = -1;

    public InputTestWindow()
    {
        Title = T("Test du clavier et de la souris");
        Width = 640;
        Height = 460;
        Owner = Application.Current?.MainWindow is { IsVisible: true } main ? main : null;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = T("Appuyez sur chaque touche : elle s'affiche si elle répond. En général, la touche Fn et les raccourcis réservés à Windows (Ctrl + Alt + Suppr, par exemple) ne s'affichent pas ici, même s'ils fonctionnent. Bougez la souris vite, cliquez, tournez la molette. Rien n'est enregistré."), TextWrapping = TextWrapping.Wrap });

        // Tab et Échap sont des touches testées comme les autres : la sortie au clavier se dit.
        panel.Children.Add(new TextBlock { Text = T("Pour fermer cette fenêtre au clavier : Alt + F4."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(_keys);
        panel.Children.Add(_mouse);
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(this);
            source.AddHook(OnMessage);
            RawMouse.Listen(new WindowInteropHelper(this).Handle);
        };
        Closed += (_, _) => RawMouse.Stop();
        PreviewKeyDown += OnKey;
        PreviewKeyUp += OnKeyUp;
        PreviewMouseDown += OnButton;
        PreviewMouseWheel += (_, _) =>
        {
            _wheel++;
            ShowMouse();
        };
        ShowMouse();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = ShownKey(e.Key, e.SystemKey);
        if (e.Key == Key.System && key == Key.F4)
        {
            // Alt + F4 ferme la fenêtre, comme partout.
            return;
        }

        // Traitée ici : sinon, après Alt ou F10, Windows attend un menu et garde la touche suivante pour lui.
        e.Handled = true;
        ShowKey(key);
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        var key = ShownKey(e.Key, e.SystemKey);
        e.Handled = e.Key == Key.System;
        if (key == Key.Snapshot)
        {
            // Pour Impr. écran, Windows n'envoie en général que le relâchement.
            ShowKey(key);
        }
    }

    /// <summary>Alt et F10 arrivent comme touches « système » : la vraie touche est à côté.</summary>
    internal static Key ShownKey(Key key, Key systemKey) => key == Key.System ? systemKey : key;

    /// <summary>Nom de la touche selon Windows, sinon celui de WPF.</summary>
    internal static string KeyName(Key key, int scanCode) => KeyNames.Read(scanCode) ?? key.ToString();

    /// <summary>Compteur d'un bouton : gauche, droit, milieu, puis les deux boutons de côté.</summary>
    internal static int CounterOf(MouseButton button) => button switch
    {
        MouseButton.Left => 0,
        MouseButton.Right => 1,
        MouseButton.Middle => 2,
        MouseButton.XButton1 => 3,
        _ => 4,
    };

    private void ShowKey(Key key)
    {
        // Une touche se reconnaît à son code : les deux touches Entrée portent le même nom dans WPF.
        var scanCode = KeyNames.ScanCode(ComponentDispatcher.CurrentKeyboardMessage.lParam);
        if (_seen.Add((scanCode, scanCode == 0 ? key : Key.None)))
        {
            var name = new TextBlock { Text = KeyName(key, scanCode) };
            name.SetResourceReference(TextBlock.ForegroundProperty, "OnAccentText");
            var chip = new Border { Margin = new Thickness(0, 4, 6, 0), Padding = new Thickness(8, 2, 8, 2), CornerRadius = new CornerRadius(6), Child = name };
            chip.SetResourceReference(Border.BackgroundProperty, "MausAccentStrong");
            _keys.Children.Add(chip);
        }
    }

    private void OnButton(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            _bounce.Add(Environment.TickCount64);
        }

        _buttons[CounterOf(e.ChangedButton)]++;
        ShowMouse();
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmInput)
        {
            _rate.Add(Environment.TickCount64);
            if (_rate.Best != _shownRate)
            {
                _shownRate = _rate.Best;
                ShowMouse();
            }
        }

        return 0;
    }

    /// <summary>Rythme de la souris : rien n'est annoncé tant qu'elle n'a pas bougé.</summary>
    internal static string RateText(int best) => best > 0
        ? T("Souris : elle envoie sa position jusqu'à {0} fois par seconde.", best)
        : T("Souris : bougez-la vite pour mesurer son rythme.");

    private void ShowMouse() => _mouse.Text =
        RateText(_rate.Best) + "\n"
        + T("Clics : gauche {0}, droit {1}, milieu {2}, boutons de côté {3} et {4}. Molette : {5}.", _buttons[0], _buttons[1], _buttons[2], _buttons[3], _buttons[4], _wheel) + "\n"
        + T("Doubles clics involontaires : {0} (deux clics en moins de {1} ms, seuil choisi par MAUS).", _bounce.Count, ClickBounce.LimitMilliseconds);
}
