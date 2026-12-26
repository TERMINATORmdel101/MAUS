using System.Windows;
using System.Windows.Input;
using Maus.App.Appearance;
using Maus.App.ViewModels.Workshop;
using Maus.App.Views;
using Maus.Core.Diagnostics;
using Maus.Core.Fixes;
using Maus.Core.Preferences;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Fenêtres annexes : paramètres (bouton engrenage) et fenêtre de surveillance indépendante.</summary>
public sealed partial class MainViewModel
{
    private ICommand? _openSettings;
    private ICommand? _openMonitor;
    private SettingsWindow? _settingsWindow;
    private MonitorWindow? _monitorWindow;

    public ICommand OpenSettingsCommand => _openSettings ??= new AsyncCommand(() =>
    {
        OpenSettings();
    });

    public ICommand OpenMonitorCommand => _openMonitor ??= new AsyncCommand(() =>
    {
        OpenMonitor();
    });

    /// <summary>« À propos » : logo, version, licence, confidentialité, avertissements, composants et signalement.</summary>
    private ICommand? _openHelpSite;

    /// <summary>Site d'aide de MAUS, dans le navigateur (sans les droits administrateur).</summary>
    public ICommand OpenHelpSiteCommand => _openHelpSite ??= new AsyncCommand(() =>
    {
        ShellLauncher.OpenUrl(Maus.Core.ProjectLinks.HelpSite);
    });

    public ICommand OpenAboutCommand => _openAbout ??= new AsyncCommand(() =>
    {
        new AboutWindow { Owner = Application.Current?.MainWindow }.ShowDialog();
    });

    private ICommand? _openAbout;

    /// <summary>Ouvre les paramètres, ou les ramène devant s'ils sont déjà ouverts.</summary>
    public void OpenSettings()
    {
        if (_settingsWindow is { } open)
        {
            if (open.WindowState == WindowState.Minimized)
            {
                open.WindowState = WindowState.Normal;
            }

            open.Activate();
            return;
        }

        var window = new SettingsWindow(new SettingsViewModel(PreferencesStore) { Weekly = this }) { Owner = Application.Current?.MainWindow };
        window.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow = window;
        window.Show();
        LoadWeeklySettingsAsync().Forget("paramètres : audit de la semaine", ex => ScheduleResult = T("L'état de l'audit automatique n'a pas pu être lu : {0}", ErrorText.For(ex)));
    }

    /// <summary>La taille vient de changer dans la fenêtre principale : les Paramètres ouverts la montrent, même s'ils sont restés la fenêtre active.</summary>
    internal void RefreshOpenSettingsZoom() => (_settingsWindow?.DataContext as SettingsViewModel)?.RefreshZoom();

    /// <summary>Ouvre la fenêtre de surveillance (une seule à la fois), qui partage les mesures de l'atelier.</summary>
    public void OpenMonitor()
    {
        if (_monitorWindow is { } open)
        {
            if (open.WindowState == WindowState.Minimized)
            {
                open.WindowState = WindowState.Normal;
            }

            open.Activate();
            return;
        }

        var window = new MonitorWindow(new MonitorViewModel(Workshop), AppearanceManager.Current.MonitorOnTop, SaveMonitorOnTop);
        window.Closed += (_, _) => _monitorWindow = null;
        _monitorWindow = window;
        window.Show();
    }

    /// <summary>Ferme les fenêtres annexes (fermeture de la fenêtre principale, changement de langue).</summary>
    private void CloseSideWindows()
    {
        _settingsWindow?.Close();
        _monitorWindow?.CloseWithoutAsking();
    }

    /// <summary>
    /// Questions à poser avant de fermer MAUS, dans l'ordre ; aucune si rien ne tourne, ni quand Windows s'arrête (il n'attend
    /// pas la réponse). Chacune est décidée au moment où elle arrive : l'opération a pu finir pendant la précédente.
    /// </summary>
    internal IEnumerable<string> ClosingQuestions(bool windowsIsEnding)
    {
        if (windowsIsEnding)
        {
            yield break;
        }

        if (IsWriting)
        {
            var state = _onlyVerifying
                ? T("MAUS a fini d'écrire et vérifie le résultat par un nouvel audit. Si vous fermez maintenant, rien n'est perdu, mais vous ne verrez pas cette vérification.")
                : IsApplying
                    ? T("Des corrections sont en cours. Si vous fermez MAUS, la correction commencée ira au bout, et les suivantes ne seront peut-être pas faites. Ce qui est fait restera annulable dans l'Historique au prochain lancement, sauf mention contraire.")
                    : T("Une annulation est en cours. Si vous fermez MAUS, ce qui est commencé ira au bout. S'il reste quelque chose à annuler, l'Historique le proposera au prochain lancement.");
            var kept = _keptRevert is null ? null : T("Votre dernière demande d'annulation, gardée pour la fin, sera oubliée : elle n'annulera rien.");
            yield return string.Join(Environment.NewLine + Environment.NewLine, new[] { state, kept, T("Fermer quand même ?") }.OfType<string>());
        }

        if (ToolWindow.IsRunning)
        {
            yield return T("Un outil de Windows travaille encore (réparation ou pilote). Si vous fermez MAUS, la suite ne sera pas lancée et son résultat ne s'affichera plus. Seule exception : le retrait puis la redétection d'une carte graphique iront au bout. Fermer quand même ?");
        }

        if (IsCreatingRestorePoint || Workshop.IsCreatingRestorePoint)
        {
            yield return T("Un point de restauration est en cours de création. Si vous fermez MAUS, vous ne saurez pas s'il a réussi. Fermer quand même ?");
        }

        // Il tourne dans sa propre fenêtre et continue sans MAUS, qui ne serait plus là pour garder son résultat.
        if (Workshop.IsBenchmarkRunning)
        {
            yield return T("Un benchmark est en cours. Si vous fermez MAUS, il continuera dans sa fenêtre, mais son résultat peut être perdu. Pour l'arrêter, appuyez sur Échap dans sa fenêtre. Fermer quand même ?");
        }

        // Pas la balade Wi-Fi : elle n'a pas de bilan. Ni la fin du relevé de la surveillance : il suit aussi chaque test, sans qu'on l'ait demandé.
        if (Workshop.IsTestRunning || Workshop.IsPreparingRecording || Workshop.IsRecording || Workshop.IsFinishingRecording || _monitorWindow is { IsRecordingByHand: true }
            || Workshop.IsBatteryMeasuring || Workshop.IsNetTesting || Workshop.IsScanning || Workshop.IsDiagnosing || Workshop.IsLatencyRunning)
        {
            yield return T("Un test, une analyse ou un relevé de mesures est en cours. Si vous fermez MAUS, ce travail s'arrêtera et vous n'aurez pas son bilan. Fermer quand même ?");
        }
    }

    private void SaveMonitorOnTop(bool onTop)
    {
        if (AppearanceManager.Current.MonitorOnTop == onTop)
        {
            return;
        }

        AppearanceManager.Apply(AppearanceManager.Current with { MonitorOnTop = onTop });
        Task.Run(() =>
        {
            try
            {
                PreferencesStore.Update(p => p with { MonitorOnTop = onTop });
            }
            catch (Exception ex) when (ex is JournalUnsafeException or System.IO.IOException or UnauthorizedAccessException)
            {
                // Le choix vaut pour cette ouverture de MAUS.
            }
        }).Forget("surveillance : choix « au premier plan »", ReportChoiceError);
    }
}
