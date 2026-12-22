using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;

namespace Maus.App.Pages.Tests;

/// <summary>
/// Ce que l'œil rate dans une page déjà mesurée et placée : texte coupé, texte raccourci, ligne vide, mot coupé en deux. Ce sont des
/// remarques à regarder sur l'image, pas des erreurs certaines : aucun essai n'échoue à cause d'elles.
/// </summary>
internal static class PageChecks
{
    public const string Cut = "texte coupé";
    public const string Shortened = "raccourci SANS info-bulle";
    public const string ShortenedWithTip = "raccourci (info-bulle présente)";
    public const string Empty = "ligne vide";
    public const string BrokenWord = "mot coupé en deux";
    public const string LonelySign = "signe seul en début ou en fin de ligne";

    /// <summary>Écart de mesure toléré, en points.</summary>
    private const double Margin = 1;

    /// <summary>Les remarques de la page, dans l'ordre où elle se lit.</summary>
    public static IReadOnlyList<(string Kind, string Detail)> Of(FrameworkElement page)
    {
        List<(string, string)> remarks = [];
        var before = string.Empty;
        foreach (var text in Shown<TextBlock>(page).Where(t => t.ActualHeight > 0 && !IsIcon(t)))
        {
            var value = new TextRange(text.ContentStart, text.ContentEnd).Text.Trim();
            if (value.Length == 0)
            {
                // Un bouton sans texte montre une icône ; une ligne très basse sert de marge.
                if (text.ActualHeight > 8 && !text.Inlines.Any(i => i is InlineUIContainer) && !Ancestors(text).OfType<ButtonBase>().Any())
                {
                    remarks.Add((Empty, $"{SourceOf(text)}, après « {before} »"));
                }

                continue;
            }

            before = Short(value);
            if (CutBy(text, page) is { } cut)
            {
                remarks.Add((Cut, $"« {Short(value)} » ({cut})"));
            }

            if (text.TextTrimming != TextTrimming.None && text.TextWrapping == TextWrapping.NoWrap && WidthWanted(text) is var wanted && wanted > text.ActualWidth + Margin)
            {
                var hasTip = Ancestors(text).Prepend(text).Take(9).Any(e => ToolTipService.GetToolTip(e) is not null);
                remarks.Add((hasTip ? ShortenedWithTip : Shortened, $"« {Short(value)} » ({text.ActualWidth:0} points sur {wanted:0})"));
            }

            if (text.TextWrapping != TextWrapping.NoWrap && text.ActualHeight > text.FontSize * 2)
            {
                remarks.AddRange(BadBreaks(text));
            }
        }

        return remarks;
    }

    /// <summary>Les textes que la page montre, champs à remplir compris.</summary>
    public static IEnumerable<string> TextsOf(FrameworkElement page) =>
        Shown<FrameworkElement>(page).Select(e => e switch
        {
            TextBlock text => new TextRange(text.ContentStart, text.ContentEnd).Text,
            TextBox box => box.Text,
            _ => string.Empty,
        }).Where(t => t.Length > 0);

    /// <summary>
    /// Les éléments affichés de la page. Rien n'est jamais à l'écran ici, donc <c>IsVisible</c> est toujours faux : c'est
    /// <c>Visibility</c> qui compte, sur l'élément et sur tout ce qui le contient.
    /// </summary>
    private static IEnumerable<T> Shown<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { Visibility: not Visibility.Visible } or UIElement { Opacity: 0 })
            {
                continue;
            }

            if (child is T found)
            {
                yield return found;
            }

            foreach (var inner in Shown<T>(child))
            {
                yield return inner;
            }
        }
    }

    /// <summary>Par quoi le texte est coupé ; <c>null</c> s'il est entier. Une zone ou une liste qui défile ne coupe pas : on peut y descendre.</summary>
    private static string? CutBy(TextBlock text, FrameworkElement page)
    {
        var bounds = new Rect(text.RenderSize);
        foreach (var frame in Ancestors(text).Prepend(text).OfType<FrameworkElement>().TakeWhile(f => f != page && f is not IScrollInfo { ScrollOwner: not null }))
        {
            if (LayoutInformation.GetLayoutClip(frame)?.Bounds is not { } clip)
            {
                continue;
            }

            var inside = frame == text ? bounds : text.TransformToAncestor(frame).TransformBounds(bounds);
            if (clip.Left > inside.Left + Margin || clip.Top > inside.Top + Margin || clip.Right < inside.Right - Margin || clip.Bottom < inside.Bottom - Margin)
            {
                return $"visible jusqu'à {clip.Right:0} x {clip.Bottom:0}, texte jusqu'à {inside.Right:0} x {inside.Bottom:0}";
            }
        }

        return null;
    }

    /// <summary>Les retours à la ligne qui se voient : au milieu d'un mot, juste après « , ou juste avant un signe.</summary>
    private static List<(string Kind, string Detail)> BadBreaks(TextBlock text)
    {
        List<(string, string)> found = [];
        double? line = null;
        var before = string.Empty;
        for (var at = text.ContentStart; at is not null && at.CompareTo(text.ContentEnd) < 0; at = at.GetNextContextPosition(LogicalDirection.Forward))
        {
            if (at.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.Text)
            {
                // Un retour à la ligne écrit dans la page est voulu.
                line = at.GetAdjacentElement(LogicalDirection.Forward) is LineBreak ? null : line;
                continue;
            }

            var run = at.GetTextInRun(LogicalDirection.Forward);
            for (var i = 0; i < run.Length; i++)
            {
                var top = at.GetPositionAtOffset(i)!.GetCharacterRect(LogicalDirection.Forward).Top;
                if (line is { } previous && top > previous + 4 && before.Length > 0 && run[i] is not '\n' and not '\r' && before[^1] is not '\n')
                {
                    var around = "« " + Short(before) + "|" + Short(run[i..Math.Min(run.Length, i + 14)]) + " »";
                    if (!char.IsWhiteSpace(before[^1]) && !char.IsWhiteSpace(run[i]) && before[^1] is not '-' and not '/' and not '\u00AD' and not '\u200B' and not '\u2011')
                    {
                        found.Add((BrokenWord, around));
                    }
                    else if (before.TrimEnd().EndsWith('«') || run[i] is ':' or ';' or '?' or '!' or '»' or '%')
                    {
                        found.Add((LonelySign, around));
                    }
                }

                line = top;
                before = before.Length > 22 ? before[^22..] + run[i] : before + run[i];
            }
        }

        return found;
    }

    private static double WidthWanted(TextBlock text)
    {
        var whole = new TextBlock { Text = new TextRange(text.ContentStart, text.ContentEnd).Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight, FontStyle = text.FontStyle };
        whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return whole.DesiredSize.Width;
    }

    private static bool IsIcon(TextBlock text) => text.FontFamily.Source.Contains("Icon", StringComparison.OrdinalIgnoreCase) || text.FontFamily.Source.Contains("MDL2", StringComparison.OrdinalIgnoreCase);

    private static string SourceOf(TextBlock text) =>
        BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path?.Path is { Length: > 0 } path ? "{" + path + "}" : text.Name.Length > 0 ? text.Name : "texte sans nom";

    private static string Short(string value) => (value.Length > 90 ? value[..90] + "…" : value).Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", " / ", StringComparison.Ordinal);

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject child)
    {
        for (var parent = VisualTreeHelper.GetParent(child); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            yield return parent;
        }
    }
}
