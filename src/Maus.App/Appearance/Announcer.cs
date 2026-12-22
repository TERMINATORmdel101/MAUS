using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace Maus.App.Appearance;

/// <summary>
/// Ce que le lecteur d'écran dit de lui-même, sans que la personne ait à le chercher : la fin d'un travail, l'étape où l'on arrive. Une
/// seule phrase à la fois. Rien ne se voit ni ne change à l'écran, et sans lecteur d'écran il ne se passe rien.
/// </summary>
public static class Announcer
{
    private const string Activity = "MAUS";

    /// <summary>La phrase à dire quand elle change ; vide : rien.</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Announcer), new PropertyMetadata(string.Empty, OnTextChanged));

    public static string GetText(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (string)element.GetValue(TextProperty);
    }

    public static void SetText(DependencyObject element, string value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(TextProperty, value);
    }

    /// <summary>Fait dire <paramref name="text"/> ; une phrase plus récente remplace celle qui n'a pas encore été dite.</summary>
    public static void Say(UIElement element, string text)
    {
        ArgumentNullException.ThrowIfNull(element);

        var peer = UIElementAutomationPeer.FromElement(element) ?? UIElementAutomationPeer.CreatePeerForElement(element);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, Activity);
    }

    /// <summary>
    /// Plusieurs phrases en une seule annonce : chacune finit par un point, sans retour à la ligne. Les absentes sont laissées de côté.
    /// </summary>
    public static string Join(params string?[] sentences) => string.Join(" ", sentences
        .Where(s => !string.IsNullOrWhiteSpace(s))
        .Select(s => s!.ReplaceLineEndings(" ").Trim())
        .Select(s => s[^1] is '.' or '!' or '?' or '…' or ')' ? s : s + "."));

    private static void OnTextChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is UIElement target && e.NewValue is string { Length: > 0 } text)
        {
            Say(target, text);
        }
    }
}
