using System.Windows;

namespace Maus.App.Views;

/// <summary>
/// Aperçu modifiable du résumé pour demander de l'aide : l'utilisateur voit exactement ce qu'il partagera,
/// complète la ligne « Mon problème », puis copie. MAUS n'envoie rien lui-même.
/// </summary>
public partial class HelpSummaryWindow : Window
{
    public HelpSummaryWindow(string summary, string anonymization)
    {
        InitializeComponent();
        Controls.ScreenFit.Apply(this);
        Controls.OwnedWindow.Apply(this);
        Controls.DialogLayer.Apply(this);
        Summary.Text = summary;
        Anonymization.Text = anonymization;
        Loaded += (_, _) =>
        {
            // Curseur placé à la fin de la première ligne, prêt pour décrire le problème.
            var firstLineEnd = summary.IndexOf('\n', StringComparison.Ordinal);
            Summary.Focus();
            Summary.CaretIndex = firstLineEnd > 0 ? firstLineEnd - (summary[firstLineEnd - 1] == '\r' ? 1 : 0) : 0;
        };
    }

    private void OnCopy(object sender, RoutedEventArgs e) => CopyStatus.Text = Copy() ? Ui.Copied : Ui.CopyFailed;

    /// <summary>
    /// Signalement sur GitHub : le résumé relu par l'utilisateur est copié, puis la page « nouveau signalement » du dépôt
    /// s'ouvre dans le navigateur, où il le colle. Rien ne passe par l'adresse de la page, et MAUS n'envoie rien lui-même.
    /// </summary>
    private void OnGitHub(object sender, RoutedEventArgs e)
    {
        var copied = Copy();
        ShellLauncher.OpenUrl(GitHubDoor);
        CopyStatus.Text = copied ? Ui.GitHubPaste : Ui.CopyFailed;
    }

    /// <summary>
    /// Sans compte : le résumé relu par l'utilisateur est copié, puis le site d'aide du projet s'ouvre dans le navigateur,
    /// où se trouve l'adresse e-mail. Cette adresse n'est pas dans MAUS, qui n'envoie rien lui-même.
    /// </summary>
    private void OnEmail(object sender, RoutedEventArgs e)
    {
        var copied = Copy();
        ShellLauncher.OpenUrl(HelpSiteDoor);
        CopyStatus.Text = copied ? Ui.EmailPaste : Ui.EmailCopyFailed;
    }

    /// <summary>Adresse ouverte par « Par e-mail, sans compte ».</summary>
    internal static Uri HelpSiteDoor => Maus.Core.ProjectLinks.HelpSite;

    /// <summary>Adresse ouverte par « Sur GitHub (compte nécessaire) ».</summary>
    internal static Uri GitHubDoor => Maus.Core.ProjectLinks.NewIssue;

    private bool Copy() => Copy(Summary.Text);

    /// <summary>Déjà anonymisé et relu : ce qui part est exactement ce que l'utilisateur voit.</summary>
    private static bool Copy(string text) => ClipboardText.TryCopy(text, mask: false);
}
