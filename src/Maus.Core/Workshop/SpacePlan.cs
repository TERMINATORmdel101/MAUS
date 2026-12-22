using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Ce que le bouton d'une ligne de « Par où commencer ? » ouvre ; aucun ne supprime quoi que ce soit.</summary>
public enum SpaceAction
{
    /// <summary>La Corbeille, dans l'Explorateur : la personne la vide, ou en retire un fichier, elle-même.</summary>
    OpenRecycleBin,

    /// <summary>Le dossier Téléchargements, dans l'Explorateur.</summary>
    OpenDownloads,

    /// <summary>La page de nettoyage de Windows : <see cref="SpacePlan.CleanupPage"/>.</summary>
    OpenCleanupPage,

    /// <summary>L'analyse de l'espace, déjà proposée par le bouton « Analyser » en haut de la même page.</summary>
    Analyze,

    /// <summary>La page des applications installées de Windows : <see cref="SpacePlan.InstalledAppsPage"/>.</summary>
    OpenInstalledApps,
}

/// <summary>
/// Une ligne de « Par où commencer ? ». <paramref name="Loss"/> (ce qu'on perd) se lit avant <paramref name="Size"/>.
/// <paramref name="Action"/> est <c>null</c> quand la ligne n'a rien à ouvrir.
/// </summary>
public sealed record SpaceLine(string Title, string Loss, string Size, SpaceAction? Action, string Button, IReadOnlyList<SpaceFile> Files);

/// <summary>
/// « Je n'ai plus de place » : cinq endroits fixes, du plus simple au plus délicat, à partir de la Corbeille lue par Windows et de la
/// dernière analyse de l'espace. Calcul pur, lecture seule : MAUS ne supprime rien, chaque ligne mène à l'endroit où la personne décide.
/// Aucun total n'est donné : les tailles se recoupent (un gros fichier peut se trouver dans Téléchargements) et rien ne dit ce que
/// Windows rendrait vraiment.
/// </summary>
public static class SpacePlan
{
    /// <summary>Paramètres > Système > Stockage > Recommandations de nettoyage (Microsoft Learn, « Launch Windows Settings »).</summary>
    public const string CleanupPage = "ms-settings:storagerecommendations";

    /// <summary>Paramètres > Applications > Applications installées (même source).</summary>
    public const string InstalledAppsPage = "ms-settings:appsfeatures";

    /// <summary>Nombre de gros fichiers montrés : le choix de MAUS, pour une liste qui se lit d'un coup d'œil.</summary>
    public const int LargestShown = 5;

    /// <param name="recycleBin"><c>null</c> : Windows n'a pas répondu, ou la Corbeille n'a pas encore été demandée (<paramref name="recycleBinRead"/>).</param>
    /// <param name="recycleBinRead">Vrai une fois que Windows a été interrogé au moins une fois.</param>
    /// <param name="analysis"><c>null</c> : aucune analyse faite depuis l'ouverture de la fenêtre.</param>
    /// <param name="scanning">Une analyse est en cours : ses lignes le disent, sans bouton qui ne ferait rien.</param>
    /// <param name="profile">Dossier de la personne ; <c>null</c> s'il est inconnu.</param>
    /// <param name="size">Écrit une taille pour l'écran.</param>
    public static IReadOnlyList<SpaceLine> Build(RecycleBinContent? recycleBin, bool recycleBinRead, SpaceReport? analysis, bool scanning, string? profile, Func<long, string> size)
    {
        ArgumentNullException.ThrowIfNull(size);
        return
        [
            RecycleBinLine(recycleBin, recycleBinRead, size),
            DownloadsLine(analysis, scanning, profile, size),
            new(T("Fichiers temporaires et ancienne version de Windows"),
                T("Ce que vous perdez : si vous supprimez l'ancienne version de Windows, vous ne pouvez plus y revenir. Lisez ce que Windows propose avant de cocher."),
                T("Taille : donnée par la page de Windows."), SpaceAction.OpenCleanupPage, T("Ouvrir la page de nettoyage de Windows"), []),
            LargestLine(analysis, scanning, profile, size),
            new(T("Programmes installés"),
                T("Ce que vous perdez : le programme et, parfois, ses données ou ses réglages. Pour le retrouver, il faut le réinstaller."),
                T("Taille : donnée par la page de Windows, programme par programme."), SpaceAction.OpenInstalledApps, T("Ouvrir la page des applications de Windows"), []),
        ];
    }

    private static SpaceLine RecycleBinLine(RecycleBinContent? recycleBin, bool read, Func<long, string> size) => new(
        T("Corbeille"),
        T("Ce que vous perdez : les fichiers déjà supprimés qui s'y trouvent. Une fois la Corbeille vidée, ils ne reviennent pas."),
        recycleBin switch
        {
            null when !read => T("Taille : pas encore lue."),
            null => T("Taille : Windows ne l'a pas donnée."),
            { Items: 0 } => T("La Corbeille est vide."),
            { } found => T("Taille : {0}.", size(found.Bytes)),
        },
        SpaceAction.OpenRecycleBin, T("Ouvrir la Corbeille"), []);

    private static SpaceLine DownloadsLine(SpaceReport? analysis, bool scanning, string? profile, Func<long, string> size)
    {
        var path = string.IsNullOrEmpty(profile) ? null : profile + @"\Downloads";
        var folder = analysis is null || path is null ? null : FindFolder(analysis.Root, path);
        return new(
            T("Téléchargements"),
            T("Ce que vous perdez : les fichiers que vous supprimez de ce dossier, s'ils n'existent pas ailleurs. Vous seul savez lesquels comptent."),
            analysis is null ? (scanning ? T("Taille : analyse en cours.") : T("Taille : pas encore comptée. Le bouton « Analyser », en haut de la page, la compte."))
            : folder is null ? MissingFolder(analysis.Root, path)
            : folder.IsUnread ? T("Taille : non comptée (dossier synchronisé ou illisible).")
            : T("Taille : {0}.", size(folder.Bytes)),
            SpaceAction.OpenDownloads, T("Ouvrir Téléchargements"), []);
    }

    /// <summary>
    /// Pourquoi le dossier n'est pas dans l'arbre. L'arbre est réduit (<see cref="SpaceAnalyzer.Compact"/>) : un dossier de moins de 1 Mo, ou
    /// plus si le lecteur compte beaucoup d'entrées, n'y figure plus, même lu et compté. Un dossier d'un autre lecteur, ou absent du
    /// chemin, n'y figure pas non plus : MAUS ne peut pas les distinguer, et ne donne aucune taille.
    /// </summary>
    private static string MissingFolder(SpaceNode root, string? path)
    {
        var nearest = path is null ? null : NearestFolder(root, path);
        return nearest is null ? T("Taille : ce dossier n'est pas dans l'analyse.")
            : nearest.IsUnread ? T("Taille : non comptée (dossier synchronisé ou illisible).")
            : T("Taille : trop petite pour figurer dans l'analyse, ou dossier absent de cet endroit.");
    }

    private static SpaceLine LargestLine(SpaceReport? analysis, bool scanning, string? profile, Func<long, string> size)
    {
        var title = T("Les plus gros fichiers de votre dossier personnel");
        var loss = T("Ce que vous perdez : le fichier, s'il n'a pas de copie ailleurs. MAUS ne sait pas à quoi il sert. Les données des applications (dossier AppData) ne sont pas listées.");
        if (analysis is null)
        {
            return scanning
                ? new(title, loss, T("Taille : analyse en cours."), null, string.Empty, [])
                : new(title, loss, T("Taille : pas encore comptée."), SpaceAction.Analyze, T("Analyser le lecteur choisi"), []);
        }

        // Une boîte aux lettres ou un disque virtuel rangé dans AppData appartient à une application : rien ne dit à la personne de le supprimer.
        IReadOnlyList<SpaceFile> files = string.IsNullOrEmpty(profile) ? [] : [.. analysis.Largest
            .Where(f => SpaceAnalyzer.IsUnder(f.Path, [profile]) && !SpaceAnalyzer.IsUnder(f.Path, [profile + @"\AppData"]))
            .OrderByDescending(f => f.Bytes)
            .Take(LargestShown)];
        return new(title, loss, files.Count == 0
            ? T("Aucun des plus gros fichiers du lecteur analysé n'est dans votre dossier personnel.")
            : T("Tailles : celles de chaque fichier ci-dessous."), null, string.Empty, files);
    }

    /// <summary>Le dossier de ce chemin dans l'arbre de l'analyse ; <c>null</c> s'il n'y est pas (autre lecteur, dossier déplacé, arbre réduit).</summary>
    internal static SpaceNode? FindFolder(SpaceNode root, string path) => Find(root, path, exact: true);

    /// <summary>Le dossier le plus proche de ce chemin dans l'arbre, ce dossier compris ; <c>null</c> si le chemin est hors de l'arbre (autre lecteur).</summary>
    internal static SpaceNode? NearestFolder(SpaceNode root, string path) => Find(root, path, exact: false);

    private static SpaceNode? Find(SpaceNode root, string path, bool exact)
    {
        var start = root.Path.Replace('/', '\\').TrimEnd('\\');
        var full = path.Replace('/', '\\').TrimEnd('\\');
        if (full.Equals(start, StringComparison.OrdinalIgnoreCase))
        {
            return root;
        }

        if (!full.StartsWith(start + @"\", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var node = root;
        foreach (var name in full[(start.Length + 1)..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = node.Folders.Find(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (next is null)
            {
                return exact ? null : node;
            }

            node = next;
        }

        return node;
    }
}
