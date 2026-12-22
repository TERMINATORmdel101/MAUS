using System.Windows;
using Maus.Core.Preferences;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Maus.Core.Modules.M14Display;
using static Maus.Core.Localization.Texts;

namespace Maus.App.Views;

/// <summary>
/// Essai de la fréquence maximale d'un écran (Module 14) : confirmation, essai non enregistré, puis « Garder » ou retour
/// automatique à l'ancien réglage après 15 secondes sans réponse (écran noir, fenêtre hors de vue, fermeture).
/// </summary>
public sealed class RefreshTrialWindow : MausDialog
{
    private readonly TextBlock _countdown = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 14), FontWeight = FontWeights.SemiBold };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _deadline;
    private Answer _answer;

    /// <summary>Ce que la personne a répondu pendant l'essai.</summary>
    internal enum Answer
    {
        /// <summary>Délai écoulé, ou fenêtre fermée : aucune réponse.</summary>
        None,

        /// <summary>« Revenir » (ou Échap, ou Entrée).</summary>
        Back,

        /// <summary>« Garder ».</summary>
        Keep,
    }

    private RefreshTrialWindow(RefreshRateTrial trial)
        : base(T("Garder {0} Hz ?", trial.Target.TargetHz), 480)
    {
        var target = trial.Target;
        ShowInTaskbar = false;
        Topmost = true;

        var message = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = T("{0} affiche maintenant {1} Hz (au lieu de {2} Hz). L'image est-elle normale ?", target.Label, target.TargetHz, target.CurrentHz),
        };
        AutomationProperties.SetName(message, message.Text);

        var keep = new Button { Content = T("Garder {0} Hz", target.TargetHz), Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) };
        keep.SetResourceReference(StyleProperty, "PrimaryButton");
        keep.Click += (_, _) =>
        {
            _answer = Answer.Keep;
            Close();
        };
        var back = new Button { Content = T("Revenir à {0} Hz", target.CurrentHz), IsCancel = true, IsDefault = true, Padding = new Thickness(16, 6, 16, 6) };
        back.SetResourceReference(StyleProperty, "SoftButton");
        back.Click += (_, _) =>
        {
            _answer = Answer.Back;
            Close();
        };
        var buttons = ButtonRow(keep, back);

        Fill(24, [message], _countdown, buttons);

        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            _deadline = DateTime.UtcNow + RefreshRateTrial.ConfirmDelay;
            Tick();
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    private void Tick()
    {
        var left = SecondsLeft(_deadline, DateTime.UtcNow);
        if (left <= 0)
        {
            Close();
            return;
        }

        _countdown.Text = T("Sans réponse, l'ancien réglage revient dans {0} s.", left);
        AutomationProperties.SetName(_countdown, _countdown.Text);
    }

    /// <summary>Secondes avant le retour automatique ; zéro ou moins : la fenêtre se ferme, sans « Garder ».</summary>
    internal static int SecondsLeft(DateTime deadline, DateTime now) => (int)Math.Ceiling((deadline - now).TotalSeconds);

    /// <summary>Confirme, essaie, demande de garder ; tout ce qui n'est pas « Garder » ramène l'ancien réglage.</summary>
    /// <returns>Message de bilan à afficher ; <c>null</c> quand la personne a elle-même renoncé et que rien n'est à lui dire.</returns>
    public static string? Run(RefreshTarget target) => Run(
        target,
        new Win32DisplayModeWriter(),
        (title, question) => QuestionWindow.Ask(title, question, QuestionTone.Question),
        trial =>
        {
            var window = new RefreshTrialWindow(trial);
            window.ShowDialog();
            return window._answer;
        },
        Remember);

    /// <param name="writer">Ce qui change le mode de l'écran.</param>
    /// <param name="ask">La question d'avant l'essai (titre, texte).</param>
    /// <param name="show">La fenêtre de l'essai, jusqu'à la réponse ou la fin du délai.</param>
    /// <param name="remember">Note la fréquence gardée, pour l'Historique.</param>
    internal static string? Run(RefreshTarget target, IDisplayModeWriter writer, Func<string, string, bool> ask, Func<RefreshRateTrial, Answer> show, Action<KeptRefreshRate> remember)
    {
        ArgumentNullException.ThrowIfNull(target);
        var question = T("MAUS va passer {0} de {1} Hz à {2} Hz, sans changer la résolution ({3}×{4}). Ce n'est qu'un essai : rien n'est enregistré tant que vous n'avez pas cliqué sur « Garder ».",
                target.Label, target.CurrentHz, target.TargetHz, target.Width, target.Height)
            + Environment.NewLine + Environment.NewLine
            + T("Écran noir ? Ne touchez à rien : l'ancien réglage revient dans {0} secondes.", (int)RefreshRateTrial.ConfirmDelay.TotalSeconds)
            + (target.HdrActive
                ? Environment.NewLine + Environment.NewLine + T("HDR actif : à fréquence plus haute, le câble peut compresser les couleurs (texte qui bave). Relancez l'audit ensuite pour vérifier l'encodage.")
                : string.Empty);
        if (!ask(T("Essayer {0} Hz ?", target.TargetHz), question))
        {
            return null;
        }

        var trial = new RefreshRateTrial(writer, target);
        var started = trial.Start();
        if (started != DisplayChange.Applied)
        {
            return RefreshRateTrial.Describe(started);
        }

        var answer = Answer.None;
        DisplayChange? reverted = null;
        try
        {
            answer = show(trial);
        }
        finally
        {
            // Même si la fenêtre n'a pas pu s'afficher ou s'est fermée sur une erreur : l'écran ne reste jamais sur l'essai.
            if (answer != Answer.Keep)
            {
                reverted = trial.Revert();
            }
        }

        if (answer == Answer.Keep)
        {
            var kept = trial.Keep();
            if (kept != DisplayChange.Applied)
            {
                return RefreshRateTrial.Describe(kept);
            }

            remember(new KeptRefreshRate(target.SourceName, target.Label, target.Width, target.Height, target.CurrentHz, target.TargetHz, DateTimeOffset.Now));
            return T("{0} reste à {1} Hz. Relancez l'audit pour mettre le constat à jour. L'Historique permet de revenir à {2} Hz.", target.Label, target.TargetHz, target.CurrentHz);
        }

        return reverted is null or DisplayChange.Applied
            ? answer == Answer.Back ? null : T("Retour à {0} Hz : rien n'a été enregistré.", target.CurrentHz)
            : T("Windows n'a pas pu revenir à {0} Hz tout de suite. Rien n'a été enregistré : l'ancien réglage reviendra au prochain redémarrage, ou choisissez-le dans Paramètres > Système > Écran > Paramètres avancés de l'écran.", target.CurrentHz);
    }

    /// <summary>Noté pour pouvoir revenir en arrière depuis l'Historique ; un échec ne change rien à l'écran.</summary>
    private static void Remember(KeptRefreshRate entry) => Maus.Core.Diagnostics.BackgroundTasks.Forget(
        Task.Run(() => EngineHost.Preferences.Update(p => p with
        {
            KeptRefreshRates = [.. p.KeptRefreshRates.Where(k => !string.Equals(k.SourceName, entry.SourceName, StringComparison.OrdinalIgnoreCase)), entry],
        })),
        "fréquence d'écran gardée");
}
