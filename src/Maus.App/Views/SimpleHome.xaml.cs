using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Maus.App.Appearance;
using Maus.App.ViewModels;

namespace Maus.App.Views;

/// <summary>
/// L'écran simple de MAUS (mode simple, <c>IsHomeSimple</c>). DataContext : <see cref="SimpleHomeViewModel"/>. L'écran change d'étape sur
/// place : à chaque étape, le focus clavier va sur son premier bouton (sinon il serait perdu avec le bouton qui disparaît), puis le lecteur
/// d'écran dit en une seule annonce où l'on en est (<see cref="SimpleHomeViewModel.StepAnnouncement"/>), avec la phrase d'information.
/// </summary>
public partial class SimpleHome : UserControl
{
    private SimpleHomeViewModel? _model;

    /// <summary>Ce qui a changé depuis la dernière annonce : plusieurs changements de suite n'en font qu'une.</summary>
    private bool _stepChanged;
    private bool _noticeChanged;
    private bool _detailChanged;

    public SimpleHome()
    {
        InitializeComponent();
        Say = text => Announcer.Say(this, text);
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>Fait dire une phrase au lecteur d'écran (remplacé dans les tests).</summary>
    internal Action<string> Say { get; set; }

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
            AnnounceLater(ref _stepChanged);
        }
        else if (e.PropertyName == nameof(SimpleHomeViewModel.Notice))
        {
            AnnounceLater(ref _noticeChanged);
        }
        else if (e.PropertyName == nameof(SimpleHomeViewModel.WorkingDetail))
        {
            AnnounceLater(ref _detailChanged);
        }
    }

    /// <summary>Après le focus : sinon le nom du bouton couperait la phrase.</summary>
    private void AnnounceLater(ref bool changed)
    {
        var waiting = _stepChanged || _noticeChanged || _detailChanged;
        changed = true;
        if (!waiting)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, AnnounceChanges);
        }
    }

    private void AnnounceChanges()
    {
        var text = _model is null || !IsVisible ? string.Empty : Announcer.Join(
            _noticeChanged ? _model.Notice : null,
            _stepChanged ? _model.StepAnnouncement : _detailChanged ? _model.WorkingDetail : null);
        _stepChanged = _noticeChanged = _detailChanged = false;
        if (text.Length > 0)
        {
            Say(text);
        }
    }

    private void FocusCurrentStep()
    {
        if (_model is null || !IsVisible)
        {
            return;
        }

        // « À faire vous-même » : ses premiers boutons ouvrent une page de Windows ou du web, et une touche Entrée de trop l'ouvrirait. Le
        // clavier part du titre, en haut de la page : « Retour » est tout en bas, et la page défilerait jusqu'à lui.
        if (_model.Step == SimpleStep.DoItYourself)
        {
            DoItYourselfHeading.Focus();
            return;
        }

        FrameworkElement panel = _model.Step switch
        {
            SimpleStep.Testing => TestingPanel,
            SimpleStep.Results => ResultsPanel,
            SimpleStep.Confirm => ConfirmPanel,
            SimpleStep.Working => WorkingPanel,
            SimpleStep.Done => DonePanel,
            _ => ReadyPanel,
        };

        FirstButton(panel)?.Focus();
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
}
