using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Maus.App.ViewModels;

namespace Maus.App.Views;

/// <summary>
/// L'écran simple de MAUS (mode simple, <c>IsHomeSimple</c>). DataContext : <see cref="SimpleHomeViewModel"/>. L'écran change d'étape sur
/// place : à chaque étape, le focus clavier va sur son premier bouton (sinon il serait perdu avec le bouton qui disparaît), et la phrase
/// d'information est annoncée au lecteur d'écran.
/// </summary>
public partial class SimpleHome : UserControl
{
    private SimpleHomeViewModel? _model;

    public SimpleHome()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
        }

        _model = e.NewValue as SimpleHomeViewModel;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelChanged;
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsVisible || _model is null)
        {
            return;
        }

        if (e.PropertyName == nameof(SimpleHomeViewModel.Step))
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusCurrentStep);
        }
        else if (e.PropertyName == nameof(SimpleHomeViewModel.Notice) && _model.HasNotice)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Announce(NoticeText));
        }
    }

    private void FocusCurrentStep()
    {
        if (_model is null || !IsVisible)
        {
            return;
        }

        FrameworkElement panel = _model.Step switch
        {
            SimpleStep.Testing => TestingPanel,
            SimpleStep.Results => ResultsPanel,
            SimpleStep.Confirm => ConfirmPanel,
            SimpleStep.Working => WorkingPanel,
            SimpleStep.Done => DonePanel,
            SimpleStep.DoItYourself => DoItYourselfPanel,
            _ => ReadyPanel,
        };

        // Pas de bouton dans l'étape (travail en cours) : son titre est annoncé à la place.
        if (FirstButton(panel) is { } button)
        {
            button.Focus();
        }
        else if (_model.Step == SimpleStep.Working)
        {
            Announce(WorkingTitle);
        }
    }

    /// <summary>Le premier bouton visible et actif de l'étape (ou sa première case à cocher), dans l'ordre de l'arbre.</summary>
    private static Control? FirstButton(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ButtonBase { IsVisible: true, IsEnabled: true } button)
            {
                return button;
            }

            if (FirstButton(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static void Announce(FrameworkElement element)
    {
        var peer = UIElementAutomationPeer.FromElement(element) ?? UIElementAutomationPeer.CreatePeerForElement(element);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
