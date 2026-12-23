using static Maus.Core.Localization.Texts;

namespace Maus.Core.Fixes;

/// <summary>
/// Phrases communes aux conseils : un conseil dit en français simple ce que la personne obtient ; le nom technique reste dans
/// l'explication, pour un technicien.
/// </summary>
public static class AdviceTexts
{
    /// <summary>
    /// Ajoute au conseil d'un écart que MAUS peut faire le changement (ou <paramref name="note"/>, quand il faut en dire plus). À
    /// n'appeler que pour un contrôle dont l'étape Plan propose toujours une correction. Rien n'est promis là où MAUS ne corrige
    /// rien : PC géré, ou gestion illisible (<see cref="FixEngine.GetBlockingReason"/>). Un audit sans droits administrateur ne prépare
    /// aucune correction : le conseil dit alors ce qui manque. La partie du constat qui vaut pour tout le PC
    /// (<see cref="Finding.WithoutProfile"/>) le dit de la même façon.
    /// </summary>
    /// <param name="withoutRights">À donner avec <paramref name="note"/> : la même chose, pour un audit sans droits administrateur.</param>
    public static Finding OfferFix(this Finding finding, AuditContext context, string? note = null, string? withoutRights = null) =>
        finding.WithoutProfile is { } forWholePc
            ? Offer(finding, context, note, withoutRights) with { WithoutProfile = Offer(forWholePc, context, note, withoutRights) }
            : Offer(finding, context, note, withoutRights);

    private static Finding Offer(Finding finding, AuditContext context, string? note, string? withoutRights) =>
        finding.Advice is { } advice
        && (finding.Fixable || finding.Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem)
            ? finding with { Advice = advice + OfferText(context, note, withoutRights) }
            : finding;

    /// <summary>MAUS corrige-t-il sur ce PC ? Non s'il est géré, ni si sa gestion n'a pas pu être lue.</summary>
    public static bool FixesThisPc(AuditContext context) => context.Hardware is { IsManaged: false, ManagementUnknown: false };

    /// <summary>La phrase d'<see cref="OfferFix"/>, seule : pour un conseil qui se compose autrement, ou pour une simple information.</summary>
    /// <param name="withoutRights">Phrase d'un audit sans droits administrateur, quand MAUS ne ferait qu'une partie de ce que dit le conseil.</param>
    public static string OfferText(AuditContext context, string? note = null, string? withoutRights = null) =>
        !FixesThisPc(context) ? string.Empty
        : context.IsElevated ? note ?? T(" MAUS peut faire ce changement pour vous.")
        : withoutRights ?? T(" MAUS peut faire ce changement pour vous, une fois l'audit relancé avec les droits administrateur.");

    /// <summary>
    /// Suite d'une phrase qui nomme la page Corrections : sur l'accueil simple, la barre qui y mène est d'abord cachée. Le conseil se lit
    /// aussi dans la liste « À faire vous-même », où seul « Voir tout le détail » la fait revenir.
    /// </summary>
    public static string FromSimpleHome => T(" Sur l'accueil simple, cliquez d'abord sur « Plus d'outils » ou sur « Voir tout le détail », selon le bouton affiché.");

    /// <summary>Place qui manque : l'outil de MAUS qui montre ce qui la prend (Atelier, Stockage).</summary>
    public static string WhatTakesSpace => T(" Pour voir ce qui prend la place : page Atelier de MAUS, onglet Stockage.") + FromSimpleHome;

    /// <summary>Où faire un choix qui guide les corrections (profil Game Bar, alimentation du portable). Même règle : rien là où MAUS ne corrige pas.</summary>
    public static string WhereToChoose(AuditContext context) =>
        !FixesThisPc(context) ? string.Empty
        : (context.IsElevated
            ? T(" Ce choix se fait à tout moment sur la page Corrections de MAUS, dans « Autres outils et réglages ».")
            : T(" Ce choix se fait sur la page Corrections de MAUS, une fois l'audit relancé avec les droits administrateur.")) + FromSimpleHome;

    /// <summary>Les noms des valeurs lues, pour un technicien : une phrase que <see cref="SplitRegistry"/> sait mettre à part.</summary>
    public static string InRegistry(params string[] names) => T(" Dans le Registre de Windows : {0}.", string.Join(", ", names));

    /// <summary>
    /// L'explication, et à part ses phrases de <see cref="InRegistry"/> (null sans elles) : la page Constats les range sous « Détails
    /// techniques ». Ce qui les suit (PC géré, autre compte) reste avec l'explication.
    /// </summary>
    public static (string Explanation, string? Registry) SplitRegistry(string explanation)
    {
        ArgumentNullException.ThrowIfNull(explanation);
        const string Names = "\0";
        var start = InRegistry(Names).Split(Names)[0];
        var registry = string.Empty;
        for (var at = explanation.IndexOf(start, StringComparison.Ordinal); at > 0; at = explanation.IndexOf(start, at, StringComparison.Ordinal))
        {
            // Aucun nom de valeur ne contient un point suivi d'une espace : c'est la fin de la phrase.
            var stop = explanation.IndexOf(". ", at, StringComparison.Ordinal);
            var end = stop < 0 ? explanation.Length : stop + 1;
            registry += explanation[at..end];
            explanation = explanation[..at] + explanation[end..];
        }

        return (explanation, registry.Length == 0 ? null : registry.TrimStart());
    }

    /// <summary>Marche à suivre pour un réglage que Windows ne change que par une commande. Les guillemets montrent où chacune finit.</summary>
    public static string AdminCommands(params string[] commands) =>
        T(" Dans le menu Démarrer, tapez « cmd », choisissez « Exécuter en tant qu'administrateur », puis tapez ce qui est entre guillemets, une commande à la fois : {0}.", string.Join(ListSeparator, commands.Select(c => T("« {0} »", c))));
}
