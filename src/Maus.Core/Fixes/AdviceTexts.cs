using static Maus.Core.Localization.Texts;

namespace Maus.Core.Fixes;

/// <summary>
/// Phrases communes aux conseils : un conseil dit en français simple ce que la personne obtient ; le nom technique reste dans
/// l'explication, pour un technicien.
/// </summary>
internal static class AdviceTexts
{
    /// <summary>
    /// Ajoute au conseil d'un écart que MAUS peut faire le changement (ou <paramref name="note"/>, quand il faut en dire plus). À
    /// n'appeler que pour un contrôle dont l'étape Plan propose toujours une correction. Rien n'est promis là où MAUS ne corrige
    /// rien : PC géré, ou gestion illisible (<see cref="FixEngine.GetBlockingReason"/>). Un audit sans droits administrateur ne prépare
    /// aucune correction : le conseil dit alors ce qui manque.
    /// </summary>
    public static Finding OfferFix(this Finding finding, AuditContext context, string? note = null) =>
        finding.Advice is { } advice
        && (finding.Fixable || finding.Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem)
        && context.Hardware is { IsManaged: false, ManagementUnknown: false }
            ? finding with
            {
                Advice = advice + (context.IsElevated
                    ? note ?? T(" MAUS peut faire ce changement pour vous.")
                    : T(" MAUS peut faire ce changement pour vous, une fois l'audit relancé avec les droits administrateur.")),
            }
            : finding;

    /// <summary>Fin d'explication : les noms des valeurs lues, pour un technicien.</summary>
    public static string InRegistry(params string[] names) => T(" Dans le Registre de Windows : {0}.", string.Join(", ", names));

    /// <summary>Marche à suivre pour un réglage que Windows ne change que par une commande. Les guillemets montrent où chacune finit.</summary>
    public static string AdminCommands(params string[] commands) =>
        T(" Dans le menu Démarrer, tapez « cmd », choisissez « Exécuter en tant qu'administrateur », puis tapez ce qui est entre guillemets, une commande à la fois : {0}.", string.Join(ListSeparator, commands.Select(c => T("« {0} »", c))));
}
