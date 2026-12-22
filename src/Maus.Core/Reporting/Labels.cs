using static Maus.Core.Localization.Texts;

namespace Maus.Core.Reporting;

/// <summary>Libellés français affichés à l'utilisateur.</summary>
public static class Labels
{
    public static string Of(FindingStatus status) => status switch
    {
        FindingStatus.Ok => T("Conforme"),
        FindingStatus.Info => T("Info"),
        FindingStatus.Improvable => T("Optimisation possible"),
        FindingStatus.Warning => T("À surveiller"),
        FindingStatus.Problem => T("Problème"),
        _ => T("Indéterminé"),
    };

    /// <summary>État d'un constat ; marqué « voulu », il dit aussi ce qu'il était : le même texte à l'écran et dans les rapports.</summary>
    public static string Of(Finding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding.AcknowledgedFrom is { } was ? T("Voulu (était : {0})", Of(was)) : Of(finding.Status);
    }

    /// <summary>
    /// Ce qui a été vu, puis ce qui est attendu, une valeur par ligne : la comparaison se lit même quand le constat est long. Vide sans
    /// valeur lue. La même phrase à l'écran, sur l'accueil simple et dans le rapport.
    /// </summary>
    public static string FoundAndExpected(Finding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding switch
        {
            { Current: null } => string.Empty,
            { Expected: null } => T("Constaté : {0}", finding.Current),
            _ => T("Constaté : {0}", finding.Current) + "\n" + T("Attendu : {0}", finding.Expected),
        };
    }

    /// <summary>État d'une écriture du journal, en quelques mots.</summary>
    public static string Of(Fixes.EntryState state) => state switch
    {
        Fixes.EntryState.Applied => T("en place"),
        Fixes.EntryState.Reverted => T("annulée"),
        Fixes.EntryState.RevertSkipped => T("modifiée depuis"),
        Fixes.EntryState.Failed => T("échec, origine remise"),
        Fixes.EntryState.Pending => T("interrompue : peut-être appliquée, « Annuler cette correction » vérifie"),
        Fixes.EntryState.RollbackFailed => T("retour arrière raté"),
        _ => state.ToString(),
    };

    public static string Of(Hardware.FormFactor formFactor) => formFactor switch
    {
        Hardware.FormFactor.Desktop => T("PC fixe"),
        Hardware.FormFactor.Laptop => T("PC portable"),
        _ => T("Type de PC inconnu"),
    };

    public static string Of(Fixes.ChangeEffect effect) => effect switch
    {
        Fixes.ChangeEffect.ExplorerRestart => T("effet complet après redémarrage de l'Explorateur"),
        Fixes.ChangeEffect.SignOut => T("effet à la prochaine ouverture de session"),
        Fixes.ChangeEffect.Restart => T("effet après redémarrage du PC"),
        _ => T("effet immédiat"),
    };

    public static string Of(Fixes.ChangeStatus status) => status switch
    {
        Fixes.ChangeStatus.Applied => T("Appliqué"),
        Fixes.ChangeStatus.Skipped => T("Ignoré"),
        _ => T("Échec"),
    };

    public static string Of(Fixes.RevertStatus status) => status switch
    {
        Fixes.RevertStatus.Reverted => T("Restauré"),
        Fixes.RevertStatus.ChangedSince => T("Modifié depuis"),
        Fixes.RevertStatus.Skipped => T("Déjà en place"),
        Fixes.RevertStatus.WrongAccount => T("Ignoré"),
        _ => T("Échec"),
    };
}
