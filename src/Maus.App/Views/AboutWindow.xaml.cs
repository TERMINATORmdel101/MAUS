using System.IO;
using System.Reflection;
using System.Windows;
using Maus.Core.Engine;
using Maus.Core.Fixes;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.App.Views;

/// <summary>Une ligne de « Vérifier mon installation » : le verdict est écrit, pas seulement suggéré par une couleur.</summary>
public sealed record InstallationRow(string Heading, string Detail)
{
    public override string ToString() => Heading;

    /// <summary>Empreintes des bibliothèques, écrites dans MAUS.dll à la compilation (voir Maus.App.csproj).</summary>
    internal static Dictionary<string, string> ExpectedLibraries()
    {
        const string prefix = "Sha256.";
        return typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(a => a.Key.StartsWith(prefix, StringComparison.Ordinal) && a.Value is not null)
            .ToDictionary(a => a.Key[prefix.Length..], a => a.Value!, StringComparer.Ordinal);
    }

    internal static List<InstallationRow> Build(string executable, IInstallationProbe probe)
    {
        var lines = InstallationCheck.Run(executable, ScheduledAudit.ProtectedRoots(), ExpectedLibraries(), FileJournalStore.DefaultDirectory, probe);
        List<InstallationRow> rows = [.. lines.Select(line => new InstallationRow(line.Verdict switch
        {
            InstallationVerdict.Ok => T("Conforme : {0}", line.Title),
            InstallationVerdict.Warning => T("À vérifier : {0}", line.Title),
            _ => T("Information : {0}", line.Title),
        }, line.Detail))];
        rows.Add(new InstallationRow(T("Limite de ce contrôle"), InstallationCheck.Limit));
        return rows;
    }
}

/// <summary>
/// « À propos » : le logo, la version, qui a fait MAUS, la licence, la confidentialité, les avertissements et les
/// composants tiers, avec l'accès aux licences livrées, à la page du projet et au signalement d'un problème.
/// </summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        Controls.ScreenFit.Apply(this);
        Controls.OwnedWindow.Apply(this);
        Controls.DialogLayer.Apply(this);
        NewVersionButton.Visibility = OffersNewVersionPage(TaskSchedulerClient.Executable) ? Visibility.Visible : Visibility.Collapsed;
        StoreReviewButton.Visibility = OffersStoreReview(TaskSchedulerClient.Executable) ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => Appearance.Motion.Enter(Page, offset: 12);
    }

    /// <summary>
    /// « Y a-t-il une nouvelle version ? » : seulement hors du Microsoft Store. Installé par le Store (dossier de son paquet),
    /// MAUS reçoit ses mises à jour du Store lui-même, et le bouton ne ferait qu'ouvrir une page inutile.
    /// </summary>
    internal static bool OffersNewVersionPage(string executable) => !ScheduledAudit.IsInStoreFolder(executable);

    /// <summary>« Donner un avis sur le Store » : seulement dans la version du Store, l'inverse de « Y a-t-il une nouvelle version ? ».</summary>
    internal static bool OffersStoreReview(string executable) => ScheduledAudit.IsInStoreFolder(executable);

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnProject(object sender, RoutedEventArgs e) => ShellLauncher.OpenUrl(Maus.Core.ProjectLinks.Repository);

    private void OnLatestRelease(object sender, RoutedEventArgs e) => ShellLauncher.OpenUrl(Maus.Core.ProjectLinks.LatestRelease);

    private void OnStoreReview(object sender, RoutedEventArgs e) => ShellLauncher.OpenStoreReview();

    private void OnReport(object sender, RoutedEventArgs e) => ShellLauncher.OpenUrl(Maus.Core.ProjectLinks.NewIssue);

    private void OnSecurity(object sender, RoutedEventArgs e) => ShellLauncher.OpenUrl(Maus.Core.ProjectLinks.SecurityDesign);

    private void OnCheckInstallation(object sender, RoutedEventArgs e)
    {
        InstallationResults.ItemsSource = InstallationRow.Build(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MAUS.exe"), new WindowsInstallationProbe());
        InstallationResults.Visibility = Visibility.Visible;
    }

    private void OnUserFolder(object sender, RoutedEventArgs e) => ShowData(UserData.Folder);

    private void OnSharedFolder(object sender, RoutedEventArgs e) => ShowData(SystemPaths.MausData);

    /// <summary>L'Explorateur, sur le dossier donné, sélectionné dans son dossier parent ; remplaçable pour les tests.</summary>
    internal Action<string> ShowInFolder { get; init; } = ShellLauncher.ShowInFolder;

    /// <summary>Remplaçable pour les tests.</summary>
    internal Func<string, bool> FolderExists { get; init; } = Directory.Exists;

    /// <summary>
    /// Montre le dossier sans l'ouvrir : <c>%ProgramData%\MAUS</c> est réservé aux administrateurs, et l'Explorateur proposerait d'en changer
    /// les droits. Un dossier que MAUS n'a pas encore créé (jamais de droits administrateur, par exemple) : le bouton répond au lieu de ne rien faire.
    /// </summary>
    private void ShowData(string folder)
    {
        if (FolderExists(folder))
        {
            ShowInFolder(folder);
        }
        else
        {
            QuestionWindow.Inform("MAUS", T("Ce dossier n'existe pas sur ce PC : MAUS n'y a rien gardé."), QuestionTone.Information);
        }
    }

    /// <summary>Dossier des licences livré avec MAUS (licence, composants tiers, LGPL-2.1, marque).</summary>
    private void OnLicenses(object sender, RoutedEventArgs e) => ShellLauncher.OpenFolder(Path.Combine(AppContext.BaseDirectory, "licenses"));
}
