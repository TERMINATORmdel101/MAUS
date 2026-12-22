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

    protected override Size MeasureOverride(Size availableSize)
    {
        _shown = MinItemWidth > 0 && double.IsFinite(availableSize.Width) ? Math.Clamp((int)(availableSize.Width / MinItemWidth), 1, Columns) : Columns;
        var cell = new Size(availableSize.Width / _shown, double.PositiveInfinity);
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

        return new Size(width * _shown, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = finalSize.Width / _shown;
        double top = 0;
        for (var start = 0; start < InternalChildren.Count; start += _shown)
        {
            var height = RowHeight(start);
            for (var i = start; i < Math.Min(start + _shown, InternalChildren.Count); i++)
            {
                InternalChildren[i].Arrange(new Rect((i - start) * width, top, width, height));
            }

            top += height;
        }

        return finalSize;
    }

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
