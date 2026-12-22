namespace Maus.Core;

/// <summary>Adresses du projet sur GitHub (dépôt du porteur). MAUS ne fait que les ouvrir dans le navigateur, à la demande.</summary>
public static class ProjectLinks
{
    public static Uri Repository { get; } = new("https://github.com/TERMINATORmdel101/MAUS");

    /// <summary>Site d'aide du porteur du projet (aussi « site web » et « assistance » de la fiche du Microsoft Store).</summary>
    public static Uri SecurityDesign { get; } = new("https://github.com/TERMINATORmdel101/MAUS/blob/main/docs/store-security-design.md");

    /// <summary>Comparaison avec un autre outil, avec le modèle du dépôt (.github/ISSUE_TEMPLATE/compatibilite.md).</summary>
    public static Uri HardwareReport { get; } = new("https://github.com/TERMINATORmdel101/MAUS/issues/new?template=compatibilite.md");

    /// <summary>Dernière version publiée : MAUS ne vérifie rien tout seul, l'utilisateur regarde dans son navigateur.</summary>
    public static Uri LatestRelease { get; } = new("https://github.com/TERMINATORmdel101/MAUS/releases/latest");

    public static Uri HelpSite { get; } = new("https://sites.google.com/view/maus-help/accueil");

    /// <summary>Identifiant de MAUS sur le Microsoft Store.</summary>
    public const string StoreId = "9NXNPZX2LFQF";

    /// <summary>Page de MAUS sur le Microsoft Store (celle du README).</summary>
    public static Uri StorePage { get; } = new("https://apps.microsoft.com/detail/" + StoreId);

    /// <summary>
    /// Page « écrire un avis » de MAUS dans l'application Microsoft Store. Adresse documentée par Microsoft :
    /// https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-store-app (« ms-windows-store://review/?ProductId=… »).
    /// Ouverte seulement par le bouton de « À propos » de la version du Store, jamais d'elle-même.
    /// </summary>
    public static Uri StoreReview { get; } = new("ms-windows-store://review/?ProductId=" + StoreId);

    /// <summary>La même adresse sans « https:// », écrite en texte sur l'image à partager (0.8.8) : aucun lien, aucun code à scanner.</summary>
    public static string StorePageShort => StorePage.Host + StorePage.AbsolutePath;

    /// <summary>Nouveau signalement, avec le modèle « Signaler un problème » du dépôt (.github/ISSUE_TEMPLATE/probleme.md).</summary>
    public static Uri NewIssue { get; } = new("https://github.com/TERMINATORmdel101/MAUS/issues/new?template=probleme.md");
}
