using System.Windows.Controls;

namespace Maus.App.Views;

/// <summary>L'écran simple de MAUS (mode simple, <c>IsHomeSimple</c>). DataContext : <see cref="ViewModels.SimpleHomeViewModel"/>.</summary>
public partial class SimpleHome : UserControl
{
    public SimpleHome()
    {
        InitializeComponent();
    }
}
