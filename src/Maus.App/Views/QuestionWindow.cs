using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Maus.App.Appearance;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.Views;

/// <summary>Ton d'un message : son icône et sa teinte.</summary>
public enum QuestionTone
{
    Information,
    Question,
    Warning,
    Error,
}

/// <summary>
/// Messages et questions aux couleurs de MAUS (demande du porteur du 1/11/2026). Échap et la fermeture de la fenêtre valent toujours
/// « non » ; le bouton principal est la réponse par défaut, celle qui répond à Entrée. Sans ressources utilisables (tout début de
/// l'application, erreur grave), le message de Windows reste la solution de repli : un avertissement doit toujours pouvoir s'afficher.
/// </summary>
public sealed partial class QuestionWindow : Window
{
    internal QuestionWindow(string title, IReadOnlyList<string> paragraphs, string? question, QuestionTone tone, string yes, string? no, bool yesIsDefault)
    {
        // WPF prend la première fenêtre créée pour la fenêtre principale : la fermer arrêterait MAUS.
        if (ReferenceEquals(Application.Current?.MainWindow, this))
        {
            Application.Current!.MainWindow = null;
        }

        Title = title;
        Width = 540;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        var owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && !ReferenceEquals(w, this)) ?? Application.Current?.MainWindow;
        if (owner is { IsVisible: true } && !ReferenceEquals(owner, this))
        {
            Owner = owner;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        Controls.DialogLayer.Apply(this);
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        AutomationProperties.SetName(this, title);
        AutomationProperties.SetHelpText(this, string.Join(" ", paragraphs));

        var body = new StackPanel();
        foreach (var paragraph in paragraphs)
        {
            body.Children.Add(new TextBlock { Text = ShownText.WithSignsKept(paragraph), TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 0, 0, 10) });
        }

        if (question is not null)
        {
            body.Children.Add(new TextBlock { Text = ShownText.WithSignsKept(question), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) });
        }

        var text = new DockPanel();
        var heading = new TextBlock { Text = ShownText.WithSignsKept(title), FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(heading, Dock.Top);
        text.Children.Add(heading);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        text.Children.Add(buttons);
        if (tone == QuestionTone.Error)
        {
            AddCopy(text, buttons, string.Join(Environment.NewLine + Environment.NewLine, [title, .. paragraphs]).ReplaceLineEndings());
        }

        text.Children.Add(new ScrollViewer { Content = body, MaxHeight = Controls.ScreenFit.TextHeight(440), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        Button main;
        var accept = new Button { Content = yes, Style = TryFindResource(no is null || yesIsDefault ? "PrimaryButton" : "SoftButton") as Style };
        accept.Click += (_, _) => DialogResult = true;
        if (no is null)
        {
            accept.IsDefault = accept.IsCancel = true;
            main = accept;
            buttons.Children.Add(accept);
        }
        else
        {
            var decline = new Button { Content = no, IsCancel = true, Margin = new Thickness(8, 0, 0, 0), Style = TryFindResource(yesIsDefault ? "SoftButton" : "PrimaryButton") as Style };
            main = yesIsDefault ? accept : decline;
            main.IsDefault = true;
            buttons.Children.Add(accept);
            buttons.Children.Add(decline);
        }

        var (glyphCode, tint) = tone switch
        {
            QuestionTone.Warning => ("", "PastelSand"),
            QuestionTone.Error => ("", "PastelRose"),
            QuestionTone.Question => ("", "PastelBlue"),
            _ => ("", "PastelBlue"),
        };
        var glyph = new TextBlock
        {
            Text = glyphCode,
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 22,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        glyph.SetResourceReference(TextBlock.ForegroundProperty, tint + "Ink");
        var badge = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top, Child = glyph };
        badge.SetResourceReference(Border.BackgroundProperty, tint);
        DockPanel.SetDock(badge, Dock.Left);
        var layout = new DockPanel { Margin = new Thickness(22, 20, 22, 18) };
        layout.Children.Add(badge);
        layout.Children.Add(text);

        var card = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Child = layout };
        card.SetResourceReference(Border.BackgroundProperty, "ApplicationBackgroundBrush");
        card.SetResourceReference(Border.BorderBrushProperty, tint + "Stroke");
        var shadow = new Border { CornerRadius = new CornerRadius(14), Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Direction = 270, Opacity = 0.4 } };
        shadow.SetResourceReference(Border.BackgroundProperty, "ApplicationBackgroundBrush");
        var root = new Grid { Margin = new Thickness(18) };
        root.Children.Add(shadow);
        root.Children.Add(card);
        Content = root;

        MouseLeftButtonDown += OnDrag;
        Loaded += (_, _) =>
        {
            main.Focus();
            Motion.Enter(root, offset: 12);
        };
    }

    /// <summary>La copie du texte d'une erreur, noms du PC et de la personne masqués ; remplacée dans les essais, qui ne touchent pas au presse-papiers.</summary>
    internal Func<string, bool> Copy { get; init; } = text => ClipboardText.TryCopy(text);

    /// <summary>« Copier le texte » et Ctrl + C, pour demander de l'aide sans recopier l'erreur à la main. La fenêtre reste ouverte.</summary>
    private void AddCopy(DockPanel text, StackPanel buttons, string message)
    {
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Right, Style = TryFindResource("MutedStatusLine") as Style };
        DockPanel.SetDock(status, Dock.Bottom);
        text.Children.Add(status);
        var copy = new Button { Content = Ui.CopyText, Margin = new Thickness(0, 0, 8, 0), Style = TryFindResource("SoftButton") as Style };
        buttons.Children.Add(copy);
        copy.Click += (_, _) => CopyNow();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => CopyNow()));

        void CopyNow()
        {
            status.Text = Copy(message) ? Ui.Copied : ClipboardText.Busy;
            Announcer.Say(status, status.Text);
        }
    }

    /// <summary>Question : <c>true</c> seulement si l'utilisateur a choisi « oui ».</summary>
    public static bool Ask(string title, string message, QuestionTone tone, bool yesIsDefault = false) =>
        Show(title, Paragraphs(message), null, tone, T("Oui"), T("Non"), yesIsDefault);

    /// <summary>Question avec ses propres boutons ; « non » est la réponse par défaut.</summary>
    public static bool Ask(string title, IReadOnlyList<string> paragraphs, string question, string yes, string no) =>
        Show(title, paragraphs, question, QuestionTone.Warning, yes, no, yesIsDefault: false);

    /// <summary>Simple message, avec un seul bouton.</summary>
    public static void Inform(string title, string message, QuestionTone tone) =>
        Show(title, Paragraphs(message), null, tone, T("OK"), null, yesIsDefault: true);

    /// <summary>Message d'attente, qui se ferme seul quand elle est finie ; son bouton y renonce.</summary>
    /// <param name="keepWaiting">Regardé quatre fois par seconde, sur le fil de la fenêtre.</param>
    /// <returns><c>false</c> si la personne a renoncé à attendre.</returns>
    public static bool WaitWhile(string title, string message, string giveUp, Func<bool> keepWaiting)
    {
        ArgumentNullException.ThrowIfNull(keepWaiting);

        bool WaitWithoutWindow()
        {
            while (keepWaiting())
            {
                Thread.Sleep(WaitStep);
            }

            return true;
        }

        if (Application.Current is not { } application || application.TryFindResource("PastelSand") is null)
        {
            return WaitWithoutWindow();
        }

        var mode = application.ShutdownMode;
        if (!Allowed(() => application.ShutdownMode = ShutdownMode.OnExplicitShutdown))
        {
            return false;
        }

        try
        {
            return new QuestionWindow(title, Paragraphs(message), null, QuestionTone.Information, giveUp, null, yesIsDefault: true).ShowWhile(keepWaiting);
        }
        catch (Exception ex) when (ex is XamlParseException or InvalidOperationException or ResourceReferenceKeyNotFoundException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("message d'attente impossible à afficher (" + ex.GetType().Name + ")");
            return WaitWithoutWindow();
        }
        finally
        {
            Allowed(() => application.ShutdownMode = mode);
        }
    }

    private static readonly TimeSpan WaitStep = TimeSpan.FromMilliseconds(250);

    private bool ShowWhile(Func<bool> keepWaiting)
    {
        var finished = false;
        var timer = new DispatcherTimer { Interval = WaitStep };
        timer.Tick += (_, _) =>
        {
            if (!keepWaiting())
            {
                finished = true;
                timer.Stop();
                Close();
            }
        };
        timer.Start();
        try
        {
            ShowDialog();
        }
        finally
        {
            timer.Stop();
        }

        return finished;
    }

    /// <summary>Le texte, coupé à chaque ligne vide.</summary>
    internal static IReadOnlyList<string> Paragraphs(string message) =>
        BlankLine().Split(message.Trim()).Where(p => p.Length > 0).ToList();

    private static bool Show(string title, IReadOnlyList<string> paragraphs, string? question, QuestionTone tone, string yes, string? no, bool yesIsDefault)
    {
        var application = Application.Current;
        if (application is null || (application.Dispatcher.CheckAccess() && application.TryFindResource("PastelSand") is null))
        {
            return Fallback(title, paragraphs, question, tone, no is not null, yesIsDefault);
        }

        if (!application.Dispatcher.CheckAccess())
        {
            return application.Dispatcher.Invoke(() => Show(title, paragraphs, question, tone, yes, no, yesIsDefault));
        }

        // La fermeture de ce message ne doit jamais arrêter MAUS, même s'il est la seule fenêtre ouverte.
        var mode = application.ShutdownMode;
        if (!Allowed(() => application.ShutdownMode = ShutdownMode.OnExplicitShutdown))
        {
            return false;
        }

        try
        {
            return new QuestionWindow(title, paragraphs, question, tone, yes, no, yesIsDefault).ShowDialog() == true;
        }
        catch (Exception ex) when (ex is XamlParseException or InvalidOperationException or ResourceReferenceKeyNotFoundException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("message de MAUS impossible à afficher (" + ex.GetType().Name + ")");
            return Fallback(title, paragraphs, question, tone, no is not null, yesIsDefault);
        }
        finally
        {
            Allowed(() => application.ShutdownMode = mode);
        }
    }

    /// <summary>
    /// WPF refuse par une exception de changer <see cref="Application.ShutdownMode"/> quand l'application s'arrête déjà (Windows
    /// qui s'éteint, erreur grave) : plus personne ne peut répondre, la réponse est « non ».
    /// </summary>
    internal static bool Allowed(Action changeShutdownMode)
    {
        try
        {
            changeShutdownMode();
            return true;
        }
        catch (InvalidOperationException)
        {
            Maus.Core.Diagnostics.Breadcrumbs.Add("message de MAUS : l'application s'arrête déjà");
            return false;
        }
    }

    /// <summary>
    /// Essais automatiques : reçoit le titre et le texte à la place du message de Windows. Elle ne rend rien, exprès : la réponse
    /// reste « non », et aucun essai ne peut accepter une question par ici.
    /// </summary>
    internal static Action<string, string>? FallbackForTests { get; set; }

    private static bool Fallback(string title, IReadOnlyList<string> paragraphs, string? question, QuestionTone tone, bool isQuestion, bool yesIsDefault)
    {
        var text = string.Join(Environment.NewLine + Environment.NewLine, question is null ? paragraphs : [.. paragraphs, question]);
        if (FallbackForTests is { } note)
        {
            note(title, text);
            return false;
        }

        var image = tone switch
        {
            QuestionTone.Warning or QuestionTone.Error => MessageBoxImage.Warning,
            QuestionTone.Question => MessageBoxImage.Question,
            _ => MessageBoxImage.Information,
        };
        return isQuestion
            ? MessageBox.Show(text, title, MessageBoxButton.YesNo, image, yesIsDefault ? MessageBoxResult.Yes : MessageBoxResult.No) == MessageBoxResult.Yes
            : MessageBox.Show(text, title, MessageBoxButton.OK, image) == MessageBoxResult.OK;
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    [GeneratedRegex(@"(?:\r?\n){2,}", RegexOptions.CultureInvariant)]
    private static partial Regex BlankLine();
}
