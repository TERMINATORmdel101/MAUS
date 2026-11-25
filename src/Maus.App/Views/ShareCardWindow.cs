using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.Views;

/// <summary>
/// Aperçu de l'image à partager (0.8.8) : l'utilisateur voit exactement l'image avant de l'enregistrer en PNG ou de la copier.
/// Le score de santé n'y est que s'il coche la case. MAUS n'envoie rien : l'utilisateur la partage où il veut.
/// </summary>
public sealed class ShareCardWindow : MausDialog
{
    private readonly ShareCardSource _source;
    private readonly bool _dark;
    private readonly Image _preview = new() { Width = 600, Height = 315, Stretch = Stretch.Uniform, Margin = new Thickness(0, 12, 0, 12) };
    private readonly CheckBox _health;
    private readonly TextBlock _notes = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 10, 0, 12) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };

    /// <param name="dark">Apparence sombre de MAUS : l'image prend la même.</param>
    public ShareCardWindow(ShareCardSource source, bool dark)
        : base(T("Image à partager"), 680)
    {
        _source = source;
        _dark = dark;
        RenderOptions.SetBitmapScalingMode(_preview, BitmapScalingMode.HighQuality);
        _notes.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        _health = source.Health is { } kept
            ? new CheckBox { Content = T("Ajouter le score de santé ({0} sur 100, audit du {1:d})", Math.Clamp(kept.Score, 0, 100), kept.At.LocalDateTime), IsChecked = false }
            : new CheckBox { Content = T("Ajouter le score de santé (aucun audit gardé avec un score sur ce PC)"), IsChecked = false, IsEnabled = false };
        _health.ToolTip = T("Le score de santé dit l'état de Windows et de ses réglages selon l'audit de MAUS ; ce n'est pas une mesure de vitesse. Coché, il est écrit sur l'image avec cette explication.");
        _health.Click += (_, _) => Refresh();

        var save = new Button { Content = T("Enregistrer en PNG…"), IsDefault = true, MinWidth = 150, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => Save();
        var copy = new Button { Content = T("Copier l'image"), MinWidth = 130, Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += (_, _) => _status.Text = Picture is { } image && ClipboardText.TryCopyImage(image)
            ? T("Image copiée : collez-la où vous voulez (Discord, forum, message).")
            : ClipboardText.Busy;
        var close = new Button { Content = T("Fermer"), IsCancel = true, MinWidth = 110 };
        close.Click += (_, _) => Close();

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = T("Voici l'image telle qu'elle sera enregistrée ou copiée (1200 × 630 pixels). MAUS n'envoie rien : vous la partagez où vous voulez."), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(_preview);
        panel.Children.Add(_health);
        panel.Children.Add(_notes);
        panel.Children.Add(ButtonRow(save, copy, close));
        panel.Children.Add(_status);
        Content = panel;
        Refresh();
    }

    /// <summary>Ce que montre l'image en ce moment (lu par les tests).</summary>
    internal ShareCardContent Card { get; private set; } = null!;

    /// <summary>L'image en ce moment, telle qu'elle sera enregistrée ou copiée.</summary>
    internal BitmapSource? Picture { get; private set; }

    /// <summary>La case du score de santé (lue et cochée par les tests).</summary>
    internal CheckBox HealthBox => _health;

    /// <summary>Refait l'image : au départ, puis à chaque clic sur la case du score de santé.</summary>
    internal void Refresh()
    {
        Card = ShareCard.Build(_source, PrivacyFilter.ForCurrentUser(), _health.IsChecked == true);
        Picture = ShareCardImage.Render(Card, _dark);
        _preview.Source = Picture;
        AutomationProperties.SetName(_preview, T("Aperçu de l'image à partager"));
        AutomationProperties.SetHelpText(_preview, string.Join(" · ", Card.ImageTexts));
        _notes.Text = string.Join(Environment.NewLine, Card.Notes);
        _status.Text = string.Empty;
    }

    private void Save()
    {
        if (Picture is not { } image)
        {
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = T("MAUS-mon-PC") + ".png",
            DefaultExt = ".png",
            Filter = T("Image PNG") + " (*.png)|*.png",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            File.WriteAllBytes(dialog.FileName, ShareCardImage.Png(image));
            _status.Text = T("Image enregistrée : {0}", dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = T("L'image n'a pas pu être enregistrée : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
        }
    }
}
