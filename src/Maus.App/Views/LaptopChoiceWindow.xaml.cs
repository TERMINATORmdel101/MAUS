using System.Windows;
using System.Windows.Automation;
using Maus.Core.Preferences;

namespace Maus.App.Views;

/// <summary>
/// Question posée au premier lancement sur un portable (décision du projet) ; la proposition recommandée est pré-cochée, sauf sur un
/// processeur pour lequel MAUS ne recommande aucun mode sur secteur : la personne choisit alors elle-même.
/// </summary>
public partial class LaptopChoiceWindow : Window
{
    public LaptopChoiceWindow()
        : this(noAdviceOnAc: false)
    {
    }

    /// <param name="noAdviceOnAc">Ryzen X3D à deux groupes de cœurs : rien n'est coché ni dit « recommandé », et « Valider » attend un choix.</param>
    public LaptopChoiceWindow(bool noAdviceOnAc)
    {
        InitializeComponent();
        Controls.ScreenFit.Apply(this);
        Controls.DialogLayer.Apply(this);
        if (noAdviceOnAc)
        {
            Performance.IsChecked = false;
            PerformanceTitle.Text = Ui.LaptopPerformanceUnadvised;
            AutomationProperties.SetName(Performance, Ui.LaptopPerformanceUnadvised);
            Validate.IsEnabled = false;
            foreach (var answer in new[] { Performance, Everywhere, Battery })
            {
                answer.Checked += (_, _) => Validate.IsEnabled = true;
            }
        }
    }

    public LaptopPowerChoice Choice { get; private set; } = LaptopPowerChoice.Performance;

    private void OnValidate(object sender, RoutedEventArgs e)
    {
        Choice = Everywhere.IsChecked == true
            ? LaptopPowerChoice.PerformanceEverywhere
            : Battery.IsChecked == true ? LaptopPowerChoice.Battery : LaptopPowerChoice.Performance;
        DialogResult = true;
    }
}
