using System.ComponentModel;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Platform;

/// <param name="Started">Windows a accepté : il ferme les programmes, puis redémarre.</param>
/// <param name="Message">Ce que la personne lit ; après un refus, avec la phrase de Windows.</param>
public sealed record PcRestartResult(bool Started, string Message);

/// <summary>
/// « Redémarrer le PC » (1.0.0) : l'outil shutdown de Windows, lancé par la fenêtre de MAUS avec les droits de la personne. Ce n'est pas
/// une opération du moteur administrateur. Windows ferme les programmes comme d'habitude, sans rien forcer.
/// </summary>
public sealed class PcRestart
{
    /// <summary>
    /// Exactement 0 : avec un délai plus grand, shutdown ajoute de lui-même « /f », qui ferme les programmes de force (Microsoft Learn,
    /// « shutdown »).
    /// </summary>
    internal static readonly IReadOnlyList<string> Arguments = ["/r", "/t", "0"];

    private readonly string? _program;
    private readonly Func<string, IReadOnlyList<string>, Action<string>, Task<int>> _run;

    /// <summary>La vraie version. Elle lit elle-même quel programme la lance : un essai ne peut pas passer pour MAUS.</summary>
    public PcRestart()
        : this(Environment.ProcessPath, (tool, arguments, line) => SystemTool.RunAsync(tool, arguments, OemEncoding.Current, line, CancellationToken.None))
    {
    }

    /// <summary>Pour les essais : le programme en cours et le lancement sont donnés ensemble, donc rien n'est lancé.</summary>
    internal PcRestart(string? program, Func<string, IReadOnlyList<string>, Action<string>, Task<int>> run) => (_program, _run) = (program, run);

    /// <summary>MAUS lui-même, et aucun autre programme : un essai ne redémarre jamais le PC.</summary>
    internal bool IsAllowed => string.Equals(Path.GetFileName(_program), "MAUS.exe", StringComparison.OrdinalIgnoreCase);

    public static string Warning =>
        T("Enregistrez d'abord vos documents : Windows va fermer tous les programmes ouverts, MAUS compris, puis redémarrer le PC. " +
        "Si un programme a un travail non enregistré, Windows peut vous demander quoi en faire.");

    private static string Manual => T("Pour le faire vous-même : Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter ».");

    public async Task<PcRestartResult> RunAsync()
    {
        if (!IsAllowed)
        {
            return new(false, T("Par sécurité, MAUS ne redémarre le PC que si son fichier s'appelle MAUS.exe : rien n'a été fait.") + " " + Manual);
        }

        var words = new LastWords(_ => { });
        try
        {
            if (await _run(SystemTool.PathOf("shutdown.exe"), Arguments, words.Add).ConfigureAwait(false) == 0)
            {
                return new(true, T("Redémarrage demandé : Windows ferme les programmes, puis redémarre le PC."));
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return Refused(Diagnostics.ErrorText.For(ex));
        }

        return Refused(words.Text is { Length: > 0 } text ? text : T("{0} n'a écrit aucun message à la fin.", "shutdown"));
    }

    private static PcRestartResult Refused(string reason) => new(false, T("Le PC n'a pas pu être redémarré : {0}", reason) + " " + Manual);
}
