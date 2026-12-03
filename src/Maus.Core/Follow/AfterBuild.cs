using static Maus.Core.Localization.Texts;

namespace Maus.Core.Follow;

/// <summary>Une ligne du bilan après montage : ce que dit un constat existant, et le module où le lire.</summary>
/// <param name="ToCheck">Le constat demande d'agir (bleu, orange ou rouge dans l'audit).</param>
public sealed record AfterBuildLine(string FindingId, string ModuleId, string Text, bool ToCheck);

/// <summary>
/// « Bilan après montage » (0.8.7.2) : réunit, sur une seule carte, des constats que l'audit fait déjà mais qui sont noyés dans la
/// liste. Aucune mesure nouvelle, aucun seuil nouveau : chaque ligne reprend le verdict de son constat, et MAUS ne connaît ni la qualité du
/// câble ni le maximum de la carte mère.
/// </summary>
public static class AfterBuildReview
{
    /// <summary>
    /// Les constats retenus, dans l'ordre de la carte : des réglages qui restent souvent à leur valeur de départ après un montage ou un
    /// changement de pièce. Un identifiant terminé par un point vaut pour chaque écran ou chaque carte graphique.
    /// <list type="bullet">
    /// <item><c>M14.adapter.</c> : écran branché sur une sortie de la carte mère alors qu'une carte graphique dédiée est là.</item>
    /// <item><c>M14.refresh.</c> : écran sous la plus haute fréquence qu'il propose (un écran neuf reste souvent à 60 Hz).</item>
    /// <item><c>M10.xmp</c> : mémoire à sa vitesse standard, sans son profil XMP ou EXPO.</item>
    /// <item><c>M10.dual-channel</c> : barrettes en simple canal.</item>
    /// <item><c>M09.basic-display-driver</c> : carte graphique encore sur le pilote de base de Windows.</item>
    /// <item><c>M09.pcie-link.</c> : carte graphique reliée avec moins de lignes PCIe que ce qu'elle peut avoir.</item>
    /// <item><c>M09.resizable-bar.</c> : Resizable BAR inactif sur une carte qui le gère.</item>
    /// </list>
    /// </summary>
    internal static readonly string[] Findings =
        ["M14.adapter.", "M14.refresh.", "M10.xmp", "M10.dual-channel", "M09.basic-display-driver", "M09.pcie-link.", "M09.resizable-bar."];

    /// <summary>Les lignes du bilan : d'abord ce qui est à voir, puis le reste, chacun dans l'ordre de la carte.</summary>
    public static IReadOnlyList<AfterBuildLine> Build(IEnumerable<PartCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        return
        [
            .. checks
                .Select(c => (Check: c, Rank: Rank(c.Id)))
                .Where(x => x.Rank >= 0)
                .OrderBy(x => ToCheck(x.Check) ? 0 : 1)
                .ThenBy(x => x.Rank)
                .Select(x => new AfterBuildLine(x.Check.Id, x.Check.ModuleId, Line(x.Check), ToCheck(x.Check))),
        ];
    }

    /// <summary>À voir : un constat qui demande d'agir et que l'utilisateur n'a pas marqué « voulu » (un audit gardé garde l'état d'origine).</summary>
    private static bool ToCheck(PartCheck check) => !check.Acknowledged && NewPartView.NeedsAction(check);

    /// <summary>Place du constat dans la carte ; -1 s'il n'en fait pas partie.</summary>
    private static int Rank(string id)
    {
        for (var i = 0; i < Findings.Length; i++)
        {
            var wanted = Findings[i];
            if (wanted.EndsWith('.') ? id.StartsWith(wanted, StringComparison.Ordinal) && id.Length > wanted.Length : id == wanted)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Le verdict du constat, comme sur la carte « J'ai changé une pièce » ; un constat marqué « voulu » le reste.</summary>
    private static string Line(PartCheck check)
    {
        if (!check.Acknowledged)
        {
            return NewPartView.Line(check);
        }

        return check.Current is { Length: > 0 } current
            ? T("{0} : marqué « voulu » par vous ({1}).", check.Title, current)
            : T("{0} : marqué « voulu » par vous.", check.Title);
    }
}
