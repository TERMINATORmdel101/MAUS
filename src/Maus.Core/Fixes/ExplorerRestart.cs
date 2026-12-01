using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Fixes;

public sealed record ExplorerRestartResult(bool Succeeded, string Message);

/// <summary>Pourquoi l'Explorateur est redémarré : le message de fin n'affirme pas la même chose.</summary>
public enum ExplorerRestartReason
{
    /// <summary>Après des corrections de la barre des tâches : elles prennent effet.</summary>
    Fixes,

    /// <summary>« La barre des tâches ne répond plus » (0.8.7.2) : rien ne prouve que le souci est réglé.</summary>
    Unresponsive,
}

/// <summary>
/// Redémarrage de l'Explorateur, pour que les corrections de la barre des tâches prennent effet, ou quand la barre des tâches ne
/// répond plus. MAUS arrête l'Explorateur de la session et laisse Windows le relancer (comme après un plantage), puis vérifie qu'il
/// est revenu. Tout se fait dans la fenêtre de MAUS : ce n'est pas une opération du moteur administrateur.
/// </summary>
public sealed class ExplorerRestart(IShellProcesses shell, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    private static string Manual => T("Pour le relancer vous-même : Ctrl+Maj+Échap, puis « Exécuter une nouvelle tâche », tapez explorer et validez. Ou fermez puis rouvrez votre session.");

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    public static string Warning =>
        T("La barre des tâches et le Bureau vont disparaître quelques secondes, et les fenêtres de dossiers ouvertes seront fermées. " +
        "Vos documents et applications ne sont pas touchés.");

    /// <summary>Limite dite avant un redémarrage demandé parce que la barre des tâches ne répond plus.</summary>
    public static string NoProof =>
        T("le retour de la barre des tâches ne prouve pas que le souci est réglé. Le Gestionnaire des tâches (Ctrl+Maj+Échap) permet aussi de redémarrer l'Explorateur.");

    public async Task<ExplorerRestartResult> RunAsync(ExplorerRestartReason reason = ExplorerRestartReason.Fixes, CancellationToken cancellationToken = default)
    {
        if (!shell.AutoRestartEnabled())
        {
            return new(false, reason == ExplorerRestartReason.Fixes
                ? T("Windows est réglé pour ne pas relancer l'Explorateur automatiquement (AutoRestartShell = 0) : MAUS ne l'arrête pas. " +
                    "Fermez puis rouvrez votre session pour appliquer les corrections.")
                : T("Windows est réglé pour ne pas relancer l'Explorateur automatiquement (AutoRestartShell = 0) : MAUS ne l'arrête pas. " +
                    "Fermez puis rouvrez votre session."));
        }

        if (shell.Count() == 0)
        {
            return new(false, T("L'Explorateur ne tourne pas dans cette session. ") + Manual);
        }

        try
        {
            shell.StopShell();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException or NotSupportedException)
        {
            // Refus de Windows : rien n'est forcé, la personne garde la main.
            return new(false, T("L'Explorateur n'a pas pu être arrêté : {0}", Diagnostics.ErrorText.For(ex)) + " " + Manual);
        }

        for (var waited = TimeSpan.Zero; waited < TimeSpan.FromSeconds(15); waited += TimeSpan.FromMilliseconds(500))
        {
            await _delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
            if (shell.Count() > 0)
            {
                return new(true, reason == ExplorerRestartReason.Fixes
                    ? T("L'Explorateur a redémarré : les corrections de la barre des tâches sont appliquées.")
                    : T("L'Explorateur a redémarré. Son retour ne prouve pas que le souci est réglé : si la barre des tâches ne répond plus de nouveau, ce redémarrage n'en a pas supprimé la cause."));
            }
        }

        return new(false, T("L'Explorateur n'est pas revenu tout seul. ") + Manual);
    }
}
