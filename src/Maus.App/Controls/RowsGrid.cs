using System.Windows;
using System.Windows.Controls;

namespace Maus.App.Controls;

/// <summary>
/// Colonnes égales, comme <see cref="System.Windows.Controls.Primitives.UniformGrid"/>, mais chaque rangée ne prend que la hauteur
/// de sa case la plus haute : une carte longue n'étire que ses voisines.
/// </summary>
public sealed class RowsGrid : Panel
{
    public int Columns { get; set; } = 2;

    protected override Size MeasureOverride(Size availableSize)
    {
        var cell = new Size(availableSize.Width / Columns, double.PositiveInfinity);
        double width = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(cell);
            width = Math.Max(width, child.DesiredSize.Width);
        }

        double height = 0;
        for (var start = 0; start < InternalChildren.Count; start += Columns)
        {
            height += RowHeight(start);
        }

        return new Size(width * Columns, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = finalSize.Width / Columns;
        double top = 0;
        for (var start = 0; start < InternalChildren.Count; start += Columns)
        {
            var height = RowHeight(start);
            for (var i = start; i < Math.Min(start + Columns, InternalChildren.Count); i++)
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
        for (var i = start; i < Math.Min(start + Columns, InternalChildren.Count); i++)
        {
            height = Math.Max(height, InternalChildren[i].DesiredSize.Height);
        }

        return height;
    }
}
