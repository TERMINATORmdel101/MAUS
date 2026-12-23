using System.Windows;
using System.Windows.Controls;

namespace Maus.App.Controls;

/// <summary>
/// Colonnes égales, comme <see cref="System.Windows.Controls.Primitives.UniformGrid"/>, mais chaque rangée ne prend que la hauteur
/// de sa case la plus haute : une carte longue n'étire que ses voisines. Les colonnes sont moins nombreuses quand la place manque
/// (<see cref="MinItemWidth"/>) : texte agrandi, fenêtre étroite.
/// </summary>
public sealed class RowsGrid : Panel
{
    private int _shown = 1;

    public int Columns { get; set; } = 2;

    /// <summary>Largeur en dessous de laquelle une case ne se lit plus ; 0 : toujours toutes les colonnes.</summary>
    public double MinItemWidth { get; set; }

    /// <summary>Largeur au-delà de laquelle les lignes d'une case deviennent trop longues à lire ; le reste de la place est laissé à droite.</summary>
    public double MaxItemWidth { get; set; } = double.PositiveInfinity;

    /// <summary>Vide entre deux colonnes.</summary>
    public double Gap { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        _shown = MinItemWidth > 0 && double.IsFinite(availableSize.Width) ? Math.Clamp((int)((availableSize.Width + Gap) / (MinItemWidth + Gap)), 1, Columns) : Columns;
        var cell = new Size(ItemWidth(availableSize.Width), double.PositiveInfinity);
        double width = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(cell);
            width = Math.Max(width, child.DesiredSize.Width);
        }

        double height = 0;
        for (var start = 0; start < InternalChildren.Count; start += _shown)
        {
            height += RowHeight(start);
        }

        return new Size((width * _shown) + (Gap * (_shown - 1)), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = ItemWidth(finalSize.Width);
        double top = 0;
        for (var start = 0; start < InternalChildren.Count; start += _shown)
        {
            var height = RowHeight(start);
            for (var i = start; i < Math.Min(start + _shown, InternalChildren.Count); i++)
            {
                InternalChildren[i].Arrange(new Rect((i - start) * (width + Gap), top, width, height));
            }

            top += height;
        }

        return finalSize;
    }

    private double ItemWidth(double available) => Math.Min(MaxItemWidth, Math.Max(0, (available - (Gap * (_shown - 1))) / _shown));

    /// <summary>Hauteur de la case la plus haute de la rangée qui commence à cet indice.</summary>
    private double RowHeight(int start)
    {
        double height = 0;
        for (var i = start; i < Math.Min(start + _shown, InternalChildren.Count); i++)
        {
            height = Math.Max(height, InternalChildren[i].DesiredSize.Height);
        }

        return height;
    }
}
