using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Maus.App.Views;

/// <summary>Impression du rapport par la boîte de dialogue de Windows, qui propose aussi « Microsoft Print to PDF ».</summary>
internal static class ReportPrinter
{
    /// <summary>Renvoie <c>false</c> si l'utilisateur renonce.</summary>
    public static bool Print(string text)
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true)
        {
            return false;
        }

        var document = Layout(text, dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
        dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, "MAUS");
        return true;
    }

    /// <summary>Les tailles de WPF sont en 1/96 de pouce : 14 fait 10,5 points sur le papier.</summary>
    internal static FlowDocument Layout(string text, double width, double height) => new(new Paragraph(new Run(text)))
    {
        FontFamily = new FontFamily("Segoe UI"),
        FontSize = 14,
        Foreground = Brushes.Black,
        Background = Brushes.White,
        PageWidth = width,
        PageHeight = height,
        PagePadding = new Thickness(48),
        ColumnWidth = width,
    };
}
