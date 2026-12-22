using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Maus.Core.Engine.Broker;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.App.Views;

/// <summary>
/// Ce qu'écrit un outil de Windows lancé par le moteur (DISM, SFC, pnputil), au fur et à mesure, avec son avancement (0.8.6) : le
/// moteur n'ouvre plus de fenêtre de commande. Elle s'ouvre à la première ligne, donc jamais si l'autorisation ou la confirmation
/// a été refusée. La fermer laisse l'outil finir ; pour un outil long, elle est seulement cachée et peut revenir.
/// </summary>
public sealed class ToolWindow : Window
{
    private static int s_running;

    private readonly TextBox _text;
    private readonly ProgressBar _bar;
    private readonly Action<ToolWindow?>? _hidden;
    private bool _working = true;
    private bool _isHidden;
    private int _lastPercentLine = -1;

    internal ToolWindow(string title, Action<ToolWindow?>? hidden = null)
    {
        _hidden = hidden;
        Title = title;
        Width = 720;
        Height = 480;
        MinWidth = 420;
        MinHeight = 280;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Owner = Application.Current?.MainWindow is { IsVisible: true } main ? main : null;
        SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        _bar = new ProgressBar { Height = 10, IsIndeterminate = true, Margin = new Thickness(0, 0, 0, 12), Minimum = 0, Maximum = 100 };
        AutomationProperties.SetName(_bar, T("Avancement"));
        _text = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
        };
        AutomationProperties.SetName(_text, title);

        var close = new Button { Content = T("Fermer"), IsCancel = true, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        close.SetResourceReference(StyleProperty, "SoftButton");
        close.Click += (_, _) => Close();
        var panel = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(_bar, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        panel.Children.Add(_bar);
        panel.Children.Add(close);
        panel.Children.Add(_text);
        Content = panel;
    }

    /// <summary>Un outil travaille encore : fermer MAUS arrêterait la suite de la tâche.</summary>
    public static bool IsRunning => Volatile.Read(ref s_running) > 0;

    /// <param name="hidden">
    /// Pour un outil long : reçoit la fenêtre quand elle est cachée avant la fin (à rouvrir par <see cref="Reopen"/>), puis <c>null</c>
    /// quand elle revient ou que l'outil a fini. Sans lui, « Fermer » ferme vraiment la fenêtre.
    /// </param>
    public static async Task<ToolOutcome> RunAsync(string title, Func<IProgress<string>, Task<ToolOutcome>> run, Action<ToolWindow?>? hidden = null)
    {
        ArgumentNullException.ThrowIfNull(run);

        ToolWindow? window = null;
        var progress = new Progress<string>(line =>
        {
            if (window is null)
            {
                window = new ToolWindow(title, hidden);
                window.Show();
            }

            window.Add(line);
        });
        Interlocked.Increment(ref s_running);
        try
        {
            var outcome = await run(progress);
            window?.Finish(outcome.Message, completed: outcome.Ran);
            return outcome;
        }
        catch
        {
            window?.Finish(T("L'outil s'est arrêté avant la fin."), completed: false);
            throw;
        }
        finally
        {
            Interlocked.Decrement(ref s_running);
        }
    }

    /// <summary>Ramène devant la fenêtre cachée pendant le travail de l'outil.</summary>
    public void Reopen()
    {
        _isHidden = false;
        if (WindowState == WindowState.Minimized)
        {
            // Réduite puis fermée depuis la barre des tâches : elle reviendrait réduite.
            WindowState = WindowState.Normal;
        }

        Show();
        Activate();
        _hidden?.Invoke(null);
    }

    /// <summary>
    /// « Fermer » (ou Échap) avant la fin cache la fenêtre si elle peut revenir. Quand MAUS lui-même se ferme, WPF ne tient pas compte de ce refus :
    /// elle se ferme pour de bon.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        base.OnClosing(e);
        if (_working && _hidden is not null && !e.Cancel)
        {
            e.Cancel = true;
            _isHidden = true;
            Hide();
            _hidden(this);
        }
    }

    internal void Add(string line)
    {
        // Une ligne de pourcentage remplace la précédente : DISM et SFC en écrivent des centaines.
        if (SystemTool.Percent(line) is { } value)
        {
            _bar.IsIndeterminate = false;
            _bar.Value = value;
            if (_lastPercentLine >= 0)
            {
                _text.Text = _text.Text[.._lastPercentLine];
            }

            _lastPercentLine = _text.Text.Length;
        }
        else
        {
            _lastPercentLine = -1;
        }

        _text.AppendText(line + Environment.NewLine);
        _text.ScrollToEnd();
    }

    /// <param name="completed">L'outil est allé au bout : sinon, la barre reste où elle en était.</param>
    internal void Finish(string? message, bool completed)
    {
        _working = false;
        _bar.IsIndeterminate = false;
        if (completed)
        {
            _bar.Value = _bar.Maximum;
        }

        _lastPercentLine = -1;
        _text.AppendText(Environment.NewLine + message + Environment.NewLine + T("Vous pouvez fermer cette fenêtre.") + Environment.NewLine);
        _text.ScrollToEnd();
        if (_isHidden)
        {
            // Restée cachée jusqu'au bout : le résultat est dans l'onglet qui a lancé l'outil.
            _hidden?.Invoke(null);
            Close();
        }
    }
}
