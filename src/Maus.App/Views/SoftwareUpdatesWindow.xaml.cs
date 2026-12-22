using System.Windows;
using Maus.App.ViewModels;
using Maus.Core.Modules.M20Software;
using static Maus.Core.Localization.Texts;

namespace Maus.App.Views;

/// <summary>Un logiciel à cocher : coché d'avance dès que winget sait le viser.</summary>
public sealed class SoftwareChoice(SoftwareUpdate update) : ObservableObject
{
    private bool _isChecked = update.CanTarget;

    public override string ToString() => Title;

    public SoftwareUpdate Update { get; } = update;

    public bool CanUpdate => Update.CanTarget;

    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value && CanUpdate);
    }

    public string Title => Update.Name;

    public string Detail => Update.IsMaus
        ? T("{0} → {1} · c'est MAUS lui-même : il ne peut pas se mettre à jour pendant qu'il est ouvert. Dans « À propos de MAUS », « Y a-t-il une nouvelle version ? » ouvre la page où la télécharger. Fermez ensuite MAUS avant de l'installer.", Update.Version, Update.Available)
        : !Update.CanTarget
        ? T("{0} → {1} · identifiant tronqué par winget : à mettre à jour depuis le logiciel lui-même", Update.Version, Update.Available)
        : SoftwareUpdatesModule.IsExposed(Update)
            ? T("{0} → {1} · prioritaire : ouvre des pages ou des fichiers venus d'Internet", Update.Version, Update.Available)
            : T("{0} → {1}", Update.Version, Update.Available);
}

/// <summary>
/// La liste à cocher, les logiciels les plus exposés (navigateurs, PDF, compression…) en tête : le bouton dit combien sont cochés, et
/// reste grisé s'il n'y en a aucun.
/// </summary>
public sealed class SoftwareSelection : ObservableObject
{
    public SoftwareSelection(IEnumerable<SoftwareUpdate> updates)
    {
        Choices = updates
            .OrderByDescending(SoftwareUpdatesModule.IsExposed)
            .ThenBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(u => new SoftwareChoice(u))
            .ToList();
        foreach (var choice in Choices)
        {
            choice.PropertyChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(HasCheckedSoftware));
                OnPropertyChanged(nameof(UpdateLabel));
            };
        }
    }

    public IReadOnlyList<SoftwareChoice> Choices { get; }

    public IReadOnlyList<SoftwareUpdate> Selected => [.. Choices.Where(c => c.IsChecked).Select(c => c.Update)];

    public bool HasCheckedSoftware => Choices.Any(c => c.IsChecked);

    public string UpdateLabel => T("Mettre à jour la sélection ({0})", Choices.Count(c => c.IsChecked));

    /// <summary>Coche ou décoche tout ; un logiciel que winget ne sait pas viser reste décoché.</summary>
    public void CheckAll(bool value)
    {
        foreach (var choice in Choices)
        {
            choice.IsChecked = value;
        }
    }
}

/// <summary>Choix des logiciels à mettre à jour par winget ; rien n'est lancé sans validation.</summary>
public partial class SoftwareUpdatesWindow : Window
{
    private readonly SoftwareSelection _selection;

    public SoftwareUpdatesWindow(IEnumerable<SoftwareUpdate> updates)
    {
        InitializeComponent();
        Controls.ScreenFit.Apply(this);
        Controls.OwnedWindow.Apply(this);
        Controls.DialogLayer.Apply(this);
        _selection = new SoftwareSelection(updates);
        DataContext = _selection;
    }

    public IReadOnlyList<SoftwareUpdate> Selected { get; private set; } = [];

    private void OnCheckAll(object sender, RoutedEventArgs e) => _selection.CheckAll(true);

    private void OnUncheckAll(object sender, RoutedEventArgs e) => _selection.CheckAll(false);

    private void OnValidate(object sender, RoutedEventArgs e)
    {
        Selected = _selection.Selected;
        DialogResult = true;
    }
}
