using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Maus.App.Appearance;
using Maus.App.Controls;
using Maus.Core;

namespace Maus.App.Views;

/// <summary>Couleur du voyant selon le verdict, prise dans le logo : vert, bleu, or, rouge ; gris pour l'information et l'indéterminé.</summary>
/// <summary>Barre d'un test : rien à l'écran tant que le test n'a pas avancé.</summary>
public sealed class PositiveToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double and > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Moitié d'une hauteur : un bloc qui grandit laisse toujours l'autre moitié de la page au reste.</summary>
public sealed class HalfConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double and > 0 and var height ? height / 2 : double.PositiveInfinity;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        FindingStatus.Ok => Palette.Green,
        FindingStatus.Improvable => Palette.Blue,
        FindingStatus.Warning => Palette.Gold,
        FindingStatus.Problem => Palette.Red,
        _ => Palette.Grey,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Couleur d'un score de santé : vert au-dessus de 75, or au-dessus de 50, rouge en dessous.</summary>
public sealed class ScoreToBrushConverter : IValueConverter
{
    /// <param name="parameter"><c>Ink</c> : couleur d'un texte, encre foncée du thème ; l'or et le vert du logo ne se lisent pas sur fond clair.</param>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (value, parameter) switch
    {
        (int and >= 75, "Ink") => Appearance.Pastel.Ink(Appearance.Tone.Mint),
        (int and >= 50, "Ink") => Appearance.Pastel.Ink(Appearance.Tone.Sand),
        (int and >= 0, "Ink") => Appearance.Pastel.Ink(Appearance.Tone.Rose),
        (int and >= 75, _) => Palette.Green,
        (int and >= 50, _) => Palette.Gold,
        (int and >= 0, _) => Palette.Red,
        _ => ThemeText(),
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    /// <summary>Pas encore de score : couleur du texte du thème (blanc en thème sombre), pas un gris qui passerait pour un verdict.</summary>
    internal static Brush ThemeText() =>
        System.Windows.Application.Current?.TryFindResource("TextFillColorPrimaryBrush") as Brush ?? Palette.Grey;
}

/// <summary>
/// Couleur d'une lettre de MAUS (M bleu, A rouge, U vert, S or), comme sur le logo ; les tuiles des composants de l'atelier
/// reprennent les mêmes couleurs (P processeur, C carte mère, R mémoire, G carte graphique, D disque, B batterie).
/// </summary>
public sealed class LetterToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (value as string) switch
    {
        "M" or "P" or "W" => Palette.Blue,
        "A" or "G" or "E" => Palette.Red,
        "U" or "R" or "B" or "N" => Palette.Green,
        "S" or "C" => Palette.Gold,
        _ => (Brush)Palette.Grey,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Pastille « confiance » d'un processus, fond et encre de la même teinte : verte pour Windows et les programmes installés, dorée pour un emplacement inhabituel.</summary>
public sealed class TrustToBrushConverter : IValueConverter
{
    /// <param name="parameter"><c>Ink</c> : couleur du texte de la pastille ; sinon, son fond.</param>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var ink = parameter is "Ink";
        if (System.Windows.SystemParameters.HighContrast)
        {
            // Contraste élevé : fond et texte de la pastille viennent de la même paire de Windows ; le verdict reste écrit dans le texte.
            return ink ? System.Windows.SystemColors.HighlightTextBrush : System.Windows.SystemColors.HighlightBrush;
        }

        var tone = value switch
        {
            Maus.Core.Workshop.ProcessTrust.Windows or Maus.Core.Workshop.ProcessTrust.Installed => Tone.Mint,
            Maus.Core.Workshop.ProcessTrust.UserFolder => Tone.Blue,
            Maus.Core.Workshop.ProcessTrust.Unusual => Tone.Sand,
            _ => Tone.Grey,
        };
        return ink ? Pastel.Ink(tone) : Pastel.Fill(tone);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Pinceau pastel d'une teinte : fond (par défaut), contour (<c>ConverterParameter=Stroke</c>) ou encre (<c>Ink</c>). La valeur
/// est une <see cref="Tone"/>, un verdict (<see cref="FindingStatus"/>) ou une lettre de MAUS. Les pinceaux suivent le thème à chaud.
/// </summary>
public sealed class PastelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var tone = value switch
        {
            Tone t => t,
            FindingStatus status => Pastel.OfStatus(status),
            string letter => Pastel.OfLetter(letter),
            SolidColorBrush brush => OfLogoColor(brush.Color),
            _ => Tone.Grey,
        };
        return (parameter as string) switch
        {
            "Stroke" => Pastel.Stroke(tone),
            "Ink" => Pastel.Ink(tone),
            _ => Pastel.Fill(tone),
        };
    }

    /// <summary>Teinte pastel d'une couleur du logo (courbes des mesures en direct) ; gris pour toute autre couleur.</summary>
    private static Tone OfLogoColor(Color color) =>
        color == Palette.BlueColor ? Tone.Blue
        : color == Palette.RedColor ? Tone.Rose
        : color == Palette.GreenColor ? Tone.Mint
        : color == Palette.GoldColor ? Tone.Sand
        : Tone.Grey;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
