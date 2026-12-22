using System.ComponentModel;
using System.Windows;
using Maus.App.Appearance;
using Maus.App.ViewModels.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.Views;

/// <summary>Fenêtre de surveillance indépendante, placée en haut à droite de l'écran, à garder ouverte pendant un test ou un jeu.</summary>
public partial class MonitorWindow : Window
{
    private readonly MonitorViewModel _model;

    /// <summary>MAUS se ferme : la question a déjà été posée par la fenêtre principale.</summary>
    private bool _withoutAsking;

    public MonitorWindow(MonitorViewModel model, bool onTop, Action<bool> onTopChanged)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        Measures.ItemsSource = model.Groups;
        Topmost = onTop;
        var area = SystemParameters.WorkArea;
        Left = Math.Max(area.Left, area.Right - Width - 16);
        Top = area.Top + 16;
        Height = Math.Min(Height, area.Height - 32);

        var topmost = DependencyPropertyDescriptor.FromProperty(TopmostProperty, typeof(Window));
        EventHandler onTopHandler = (_, _) => onTopChanged(Topmost);
        // La case « Toujours au premier plan » de cette fenêtre est le seul endroit où ce choix se règle (0.8.7) : il est retenu.
        topmost.AddValueChanged(this, onTopHandler);
        Loaded += async (_, _) =>
        {
            Motion.Enter(Page, offset: 16);
            try
            {
                await _model.StartAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // La fenêtre reste ouverte : une lecture ratée ne doit pas arrêter MAUS.
                Maus.Core.Diagnostics.CrashLog.Write(ex, "fenêtre de surveillance");
            }
        };
        Closed += (_, _) =>
        {
            topmost.RemoveValueChanged(this, onTopHandler);
            _model.Dispose();
        };
    }

    internal bool IsRecordingByHand => _model.IsRecordingByHand;

    internal bool IsFinishingRecording => _model.IsFinishingRecording;

    internal bool HasRecordingSummary => _model.HasRecordingSummary;

    internal void CloseWithoutAsking()
    {
        _withoutAsking = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (IsRecordingByHand && !_withoutAsking && !App.WindowsIsEnding
            && !QuestionWindow.Ask(T("Fermer la surveillance ?"), T("Un relevé est en cours. Si vous fermez cette fenêtre, il s'arrêtera et vous n'aurez pas son bilan. Fermer quand même ?"), QuestionTone.Warning))
        {
            e.Cancel = true;
        }

        base.OnClosing(e);
    }
}
