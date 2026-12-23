using System.Globalization;
using System.Text;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M02Repair;

/// <summary>
/// Réparation officielle des fichiers de Windows, lancée directement par le moteur, sans cmd.exe : <c>DISM /RestoreHealth</c>
/// (répare la copie de référence à partir de Windows Update) puis <c>SFC /scannow</c> (remplace les fichiers système abîmés),
/// dans l'ordre conseillé par Microsoft. Lancée seulement par l'utilisateur, jamais par l'audit.
/// </summary>
public static class RepairConsole
{
    private static readonly string[] DismArguments = ["/Online", "/Cleanup-Image", "/RestoreHealth"];
    private static readonly string[] SfcArguments = ["/scannow"];

    public static string Intro => T("Réparation des fichiers de Windows par les outils de Microsoft : DISM puis SFC. Cela prend souvent 10 à 30 minutes. Vous pouvez fermer cette fenêtre : la réparation continue, et « Revoir l'avancement », dans Corrections, la rouvre. D'ici la fin, n'éteignez pas le PC et ne quittez pas MAUS.");

    private static string Finished => T("Réparation de Windows : les outils ont fini. Voici leurs derniers messages.");

    private static string RestartThenAudit => T("Redémarrez le PC (Démarrer > Marche/Arrêt > Redémarrer, et non « Arrêter »), puis relancez l'audit.");

    /// <param name="run">Lance un outil de System32 : nom du fichier, arguments, encodage de sa sortie, qui reçoit ses lignes ; rend son code de sortie.</param>
    /// <param name="line">Reçoit le texte à afficher.</param>
    /// <returns>Le résultat à afficher, avec les mots de fin de chaque outil : il se lit seul, hors de la fenêtre de suivi. SFC est lancé même si DISM échoue, comme avant.</returns>
    public static async Task<string> RunAsync(Func<string, IReadOnlyList<string>, Encoding, Action<string>, Task<int>> run, Action<string> line)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(line);

        line(Intro);
        var dismWords = new LastWords(line);
        var dism = await run("Dism.exe", DismArguments, ReadOnlyCommandRunner.ToolOutputEncoding, dismWords.Add).ConfigureAwait(false);

        // SFC écrit en UTF-16 quand sa sortie ne va pas à une console, contrairement aux autres outils.
        // Microsoft ne documente pas son code de sortie : seul ce qu'il écrit compte.
        var sfcWords = new LastWords(line);
        await run("sfc.exe", SfcArguments, Encoding.Unicode, sfcWords.Add).ConfigureAwait(false);
        return string.Join(Environment.NewLine,
        [
            Finished,
            Describe("DISM", dismWords) + (dism == 0 ? string.Empty : " " + T("DISM a fini avec le code {0}.", ExitCode(dism))),
            Describe("SFC", sfcWords),
            RestartThenAudit,
        ]);
    }

    /// <summary>Le résultat de <see cref="RunAsync"/> sans ce qui ne vaut que sur le moment : il se relit des jours plus tard, le PC déjà redémarré.</summary>
    public static string ToolMessages(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return string.Join('\n', message.ReplaceLineEndings("\n").Split('\n').Where(l => l != Finished && l != RestartThenAudit));
    }

    /// <summary>Un code négatif est un code d'erreur de Windows, que tout le monde écrit et cherche en « 0x… » ; les autres se disent tels quels.</summary>
    private static string ExitCode(int code) => code < 0 ? M03Updates.UpdateParsers.FormatCode(code) : code.ToString(CultureInfo.InvariantCulture);

    private static string Describe(string tool, LastWords words) =>
        words.Text is { Length: > 0 } text ? T("{0} : {1}", tool, text) : T("{0} n'a écrit aucun message à la fin.", tool);

    /// <summary>Texte affiché par <c>echo</c> : caractères spéciaux de cmd neutralisés, variables et guillemets retirés.</summary>
    internal static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            switch (c)
            {
                case '^' or '&' or '|' or '<' or '>' or '(' or ')':
                    escaped.Append('^').Append(c);
                    break;
                case '%' or '!':
                    break;
                case '"':
                    escaped.Append('\'');
                    break;
                case '\r' or '\n':
                    escaped.Append(' ');
                    break;
                default:
                    escaped.Append(c);
                    break;
            }
        }

        return escaped.ToString();
    }
}
