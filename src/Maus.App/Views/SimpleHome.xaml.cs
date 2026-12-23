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
/// place : à chaque étape, le focus clavier va sur son premier bouton, ou sur son titre quand ce bouton est loin en bas (sinon il serait perdu
/// avec le bouton qui disparaît), puis le lecteur d'écran dit en une seule annonce où l'on en est (<see cref="SimpleHomeViewModel.StepAnnouncement"/>), avec la phrase d'information.
/// </summary>
public partial class SimpleHome : UserControl
{
    private SimpleHomeViewModel? _model;

    /// <summary>Ce qui a changé depuis la dernière annonce : plusieurs changements de suite n'en font qu'une.</summary>
    private bool _stepChanged;
    private bool _noticeChanged;
    private bool _detailChanged;
    private bool _waitingChanged;

    /// <summary>L'étape ou ses lignes ont changé pendant que la personne était sur une autre page (annulation depuis l'Historique…).</summary>
    private bool _changedWhileHidden;

    public SimpleHome()
    {
        InitializeComponent();
        Say = text => Announcer.Say(this, text);
        DataContextChanged += OnDataContextChanged;
        IsVisibleChanged += OnShown;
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

    /// <summary>Un écran qui a changé pendant l'absence se lit depuis son début ; s'il est le même, la page reste où elle était.</summary>
    private void OnShown(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true || !_changedWhileHidden)
        {
            return;
        }

        _changedWhileHidden = false;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            BringIntoView(new Rect(0, 0, 1, 1));
            if (IsKeyboardFocusWithin)
            {
                FocusCurrentStep();
            }
        });
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsVisible || _model is null)
        {
            _changedWhileHidden |= e.PropertyName is nameof(SimpleHomeViewModel.Step) or nameof(SimpleHomeViewModel.ListsRefilled);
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
            if (_model.HasNotice)
            {
                // La réponse d'un bouton du bas s'écrit tout en haut : la page y revient. Avant le focus, qui a le dernier mot quand l'étape change aussi.
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => NoticePanel.BringIntoView());
            }
        }
        else if (e.PropertyName == nameof(SimpleHomeViewModel.ListsRefilled) && _model.Step is SimpleStep.Results or SimpleStep.DoItYourself)
        {
            // Les lignes ont été refaites sur place (« C'est fait, vérifiez ») : le bouton qui avait le clavier n'existe plus, le clavier revient au titre.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusCurrentStep);
        }
        else if (e.PropertyName == nameof(SimpleHomeViewModel.WorkingDetail))
        {
            AnnounceLater(ref _detailChanged);
        }
        else if (e.PropertyName == nameof(SimpleHomeViewModel.WaitingText))
        {
            AnnounceLater(ref _waitingChanged);
        }
    }

    /// <summary>Après le focus : sinon le nom du bouton couperait la phrase.</summary>
    private void AnnounceLater(ref bool changed)
    {
        var waiting = _stepChanged || _noticeChanged || _detailChanged || _waitingChanged;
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
            _stepChanged ? _model.StepAnnouncement : _detailChanged ? _model.WorkingDetail : null,
            _waitingChanged ? _model.WaitingText : null);
        _stepChanged = _noticeChanged = _detailChanged = _waitingChanged = false;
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

        // Le constat : son premier bouton est celui d'un point rouge (il ouvre une page de Windows ou du web, et une touche Entrée de trop
        // l'ouvrirait), ou sinon au bas d'une carte, et la page défilerait jusqu'à lui en cachant le verdict.
        if (_model.Step == SimpleStep.Results)
        {
            VerdictHeading.Focus();
            return;
        }

        FrameworkElement panel = _model.Step switch
        {
            SimpleStep.Testing => TestingPanel,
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
