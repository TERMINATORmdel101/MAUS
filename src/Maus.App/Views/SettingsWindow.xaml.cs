using System.Windows;
using Maus.App.Appearance;
using Maus.App.ViewModels;

namespace Maus.App.Views;

/// <summary>Paramètres de MAUS (apparence, animations, fréquence des mesures, fenêtre de surveillance).</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel model)
    {
        InitializeComponent();
        Controls.ScreenFit.Apply(this);
        Controls.OwnedWindow.Apply(this);
        DataContext = model;

        // La fenêtre principale prévient aussi à chaque changement (voir MainViewModel.RefreshOpenSettingsZoom) : Windows envoie la molette à la
        // fenêtre sous le pointeur, même si celle-ci reste active.
        Activated += (_, _) => model.RefreshZoom();
        Loaded += (_, _) => Motion.Enter(Page, offset: 16);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>Relire les avertissements acceptés au premier lancement (lecture seule).</summary>
    private void OnDisclaimer(object sender, RoutedEventArgs e) => new DisclaimerWindow() { Owner = this }.ShowDialog();
}
