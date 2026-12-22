using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Ce qui est réglé pour se lancer à l'ouverture de session (<see cref="Modules.M12Startup.StartupAppsModule.ReadPrograms"/>).</summary>
/// <param name="Paths">Fichiers lancés, chemin complet.</param>
/// <param name="Packages">Applications du Store, par le nom de leur paquet.</param>
/// <param name="Complete">Toute la liste a été lue. Sinon, un programme absent d'ici peut quand même se lancer tout seul.</param>
public sealed record StartupPrograms(IReadOnlyList<string> Paths, IReadOnlyList<string> Packages, bool Complete);

/// <summary>
/// Mémoire presque pleine : ce qui l'occupe, en trois parts. Un programme n'est rangé dans la première que par son fichier, son paquet ou
/// son lanceur. Le même dossier d'installation ne prouve rien (toute une suite de bureautique y tient) : c'est la deuxième part. Le reste
/// n'est que « sans doute » ouvert par la personne : une tâche planifiée ou un autre programme a pu le lancer.
/// </summary>
/// <param name="WithWindows">Réglés pour se lancer avec Windows, du plus gros au plus petit.</param>
/// <param name="Beside">Installés dans le dossier d'un programme du démarrage : lancés avec lui, ou ouverts par la personne.</param>
/// <param name="Others">Les autres programmes de la session. Windows, les services et les hôtes partagés n'y sont pas.</param>
public sealed record MemoryShare(IReadOnlyList<ProcessGroup> WithWindows, IReadOnlyList<ProcessGroup> Beside, IReadOnlyList<ProcessGroup> Others, bool Complete)
{
    /// <summary>Programmes nommés dans chaque part : de quoi agir, sans remplir l'écran.</summary>
    private const int Named = 3;

    /// <summary>En dessous, la taille s'écrirait « 0,0 Go ».</summary>
    private const long SmallestShown = (long)(0.05 * 1073741824);

    /// <summary>Dossiers réunissant des programmes sans rapport : y être ne dit rien d'une installation commune.</summary>
    private static readonly string[] SharedFolders = [string.Empty, "Programs", "Temp", "Packages", "Common Files", "Microsoft", @"Microsoft\WindowsApps"];

    /// <summary>Un jeu rangé sous le dossier de son lanceur n'est pas lancé avec lui.</summary>
    private static readonly string[] GameLibraries = [@"\steamapps\", @"\Games\"];

    private static readonly string[] ProfileRoots = [@"\AppData\Local\Programs\", @"\AppData\Local\", @"\AppData\Roaming\"];

    /// <summary>
    /// Lanceur de Squirrel.Windows, posé dans le dossier d'une application pour démarrer sa version du moment, rangée à côté
    /// (« Appli\Update.exe » lance « Appli\app-1.0.0\Appli.exe ») :
    /// https://github.com/Squirrel/Squirrel.Windows/blob/develop/docs/using/install-process.md (lu le 22/12/2026).
    /// </summary>
    private const string Launcher = @"\Update.exe";
    private const string LaunchedFolder = @"\app-";

    private enum Link
    {
        None,
        SameFolder,
        Started,
    }

    /// <param name="sessionId">Session de la personne : les services et les autres comptes n'y sont pas.</param>
    public static MemoryShare Of(IEnumerable<ProcessSample> processes, StartupPrograms startup, SystemFolders folders, int sessionId)
    {
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(folders);

        var files = startup.Paths.Select(Normal).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var installs = files.Select(f => InstallFolderOf(f, folders)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var groups = ProcessGroups.Of(processes.Where(p => p.SessionId == sessionId && p.Path is { Length: > 0 }
                && !ProcessGroups.IsSharedHost(p.Name) && ProcessRules.TrustOf(p, folders) != ProcessTrust.Windows))
            .Where(g => g.PrivateBytes >= SmallestShown)
            .OrderByDescending(g => g.PrivateBytes)
            .ToLookup(g => LinkOf(Normal(g.Processes[0].Path!)));
        return new([.. groups[Link.Started]], [.. groups[Link.SameFolder]], [.. groups[Link.None]], startup.Complete);

        Link LinkOf(string path) =>
            files.Contains(path)
            || startup.Packages.Any(name => path.Contains($@"\WindowsApps\{name}_", StringComparison.OrdinalIgnoreCase))
            || files.Any(file => file.EndsWith(Launcher, StringComparison.OrdinalIgnoreCase)
                && path.StartsWith(file[..^Launcher.Length] + LaunchedFolder, StringComparison.OrdinalIgnoreCase))
                ? Link.Started
                : installs.Exists(folder => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                    && !GameLibraries.Any(games => path[(folder.Length - 1)..].Contains(games, StringComparison.OrdinalIgnoreCase)))
                    ? Link.SameFolder
                    : Link.None;
    }

    /// <summary>Les trois parts, une phrase chacune ; vide s'il n'y a rien à nommer.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            var lines = new List<string>();
            if (WithWindows.Count > 0)
            {
                lines.Add(T("Réglés pour se lancer avec Windows : {0}.", Names(WithWindows)));
            }

            if (Beside.Count > 0)
            {
                lines.Add(T("Installés avec un programme du démarrage : {0}. MAUS ne sait pas s'ils se sont lancés avec lui ou si vous les avez ouverts.", Names(Beside)));
            }

            if (Others.Count > 0)
            {
                lines.Add(T("Les autres, sans doute ouverts par vous : {0}.", Names(Others))
                    + (Complete ? string.Empty : T(" MAUS n'a pas pu lire toute la liste du démarrage : l'un d'eux peut s'être lancé tout seul.")));
            }

            return lines;
        }
    }

    private static string Names(IReadOnlyList<ProcessGroup> groups) => string.Join(", ", groups.Take(Named).Select(g => g.Count > 1
        ? T("{0} ({1:0.0} Go en {2} processus)", g.Name, g.PrivateBytes / 1073741824.0, g.Count)
        : T("{0} ({1:0.0} Go)", g.Name, g.PrivateBytes / 1073741824.0)));

    /// <summary>
    /// Le dossier d'installation d'un programme, « \ » final compris ; <c>null</c> hors des dossiers habituels ou s'il est partagé (un
    /// programme posé sur le Bureau ne dit rien de ses voisins).
    /// </summary>
    private static string? InstallFolderOf(string path, SystemFolders folders)
    {
        var folder = path[..(path.LastIndexOf('\\') + 1)];
        foreach (var root in new[] { folders.ProgramFiles, folders.ProgramFilesX86, folders.ProgramData })
        {
            if (root.Length > 0 && folder.StartsWith(root + @"\", StringComparison.OrdinalIgnoreCase))
            {
                return Below(root.Length + 1);
            }
        }

        foreach (var root in ProfileRoots)
        {
            if (folder.IndexOf(root, StringComparison.OrdinalIgnoreCase) is >= 0 and var at)
            {
                return Below(at + root.Length);
            }
        }

        return null;

        string? Below(int start) =>
            SharedFolders.Contains(folder[start..].TrimEnd('\\'), StringComparer.OrdinalIgnoreCase) ? null : folder;
    }

    private static string Normal(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}
