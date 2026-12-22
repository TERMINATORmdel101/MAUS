using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Maus.App.ViewModels;
using Maus.Core.Diagnostics;

namespace Maus.App.Views.Follow;

/// <summary>Carte « Avant et après » de la page « Suivi » : relit le journal et le carnet quand elle s'affiche, sans rien mesurer ni demander.</summary>
public partial class BeforeAfterPanel : UserControl
{
    public BeforeAfterPanel()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibleChanged;
        Loaded += (_, _) => ElevationState.Current.PropertyChanged += OnElevationChanged;
        Unloaded += (_, _) => ElevationState.Current.PropertyChanged -= OnElevationChanged;
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            Refresh();
        }
    }

    /// <summary>Droits ouverts ou refermés pendant que la carte est affichée : le journal devient lisible, ou ne l'est plus.</summary>
    private void OnElevationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ElevationState.IsFull) && IsVisible)
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.RefreshBeforeAfterAsync().Forget("avant et après : lecture");
        }
    }
}
