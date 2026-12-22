using System.Xml.Linq;
using System.Globalization;
using System.Security;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Engine;

/// <summary>Ce que le Planificateur dit de la tâche existante.</summary>
/// <param name="Enabled">Faux : la tâche existe, mais elle est désactivée dans le Planificateur et ne se lance plus.</param>
public sealed record ExistingTask(DayOfWeek? Day, string? Command, string? Arguments, string? Author, string? UserId, string? RunLevel = null, bool Enabled = true);

/// <summary>
/// Audit automatique chaque semaine, activé seulement par l'utilisateur : une tâche du Planificateur de tâches lance MAUS
/// sans fenêtre (<c>--scheduled-audit</c>), en priorité basse et sans droits ; MAUS se signale selon le choix de l'utilisateur (par défaut : seulement un problème rouge).
/// Aucune donnée n'est envoyée ; la tâche se retire en un clic.
/// </summary>
public static class ScheduledAudit
{
    public const string TaskName = @"MAUS\WeeklyAudit";
    public const string Argument = "--scheduled-audit";
    private const string TaskAuthor = "MAUS";

    /// <summary>Durée au-delà de laquelle Windows arrête la tâche (<c>ExecutionTimeLimit</c> de <see cref="TaskXml"/>) : un audit commencé avant n'est plus en cours.</summary>
    public static readonly TimeSpan LongestRun = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Sans droits administrateur (0.8.6) : l'environnement d'une tâche vient du profil, modifiable sans droits, et .NET le lit
    /// avant le premier code de MAUS. Une tâche à droits élevés, lancée sans invite, serait une porte ouverte.
    /// </summary>
    internal const string RunLevel = "LeastPrivilege";

    private static readonly XNamespace TaskNs = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>La tâche telle que le Planificateur la décrit ; <c>null</c> si sa définition est illisible.</summary>
    public static ExistingTask? ParseTask(string xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var document = XDocument.Parse(xml);
            var day = document.Descendants(TaskNs + "DaysOfWeek").Elements().FirstOrDefault()?.Name.LocalName;
            return new ExistingTask(
                Enum.TryParse<DayOfWeek>(day, out var parsed) && Enum.IsDefined(parsed) ? parsed : null,
                document.Descendants(TaskNs + "Command").FirstOrDefault()?.Value.Trim('"', ' '),
                document.Descendants(TaskNs + "Arguments").FirstOrDefault()?.Value.Trim(),
                document.Descendants(TaskNs + "Author").FirstOrDefault()?.Value.Trim(),
                document.Descendants(TaskNs + "UserId").FirstOrDefault()?.Value.Trim(),
                document.Descendants(TaskNs + "RunLevel").FirstOrDefault()?.Value.Trim(),
                // Celui des réglages de la tâche, pas celui de son déclencheur. Absent : active, comme pour Windows.
                document.Descendants(TaskNs + "Settings").Elements(TaskNs + "Enabled").FirstOrDefault()?.Value.Trim() is not ("false" or "0"));
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    /// <summary>
    /// La tâche est bien celle que MAUS pose : son auteur, son unique argument, et l'un des comptes de cette session. Rien
    /// d'autre n'est recréé : un programme qui aurait glissé sa tâche sous ce nom n'obtient pas une tâche à droits élevés.
    /// </summary>
    public static bool IsMausTask(ExistingTask task, IEnumerable<string?> accounts)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(accounts);
        return task.Author == TaskAuthor && task.Arguments == Argument && task.UserId is { Length: > 0 } user
            && accounts.Contains(user, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// La tâche, unique sur le PC, n'est pas celle de ce compte (un autre compte l'a posée, ou elle ne vient pas de MAUS) : la
    /// remplacer ou la retirer ne se fait pas sans le dire. Une tâche sans compte lisible compte comme étrangère.
    /// </summary>
    public static bool BelongsToSomeoneElse(ExistingTask? task, IEnumerable<string?> accounts) =>
        task is not null && !IsMausTask(task, accounts);

    /// <summary>
    /// Tâche posée par MAUS sous une version précédente, encore élevée : à recréer sans droits. Sans niveau lisible ou déjà sans
    /// droits, rien à faire ; une tâche qui n'est pas celle de MAUS n'est jamais recréée.
    /// </summary>
    public static bool MustDropRights(ExistingTask task, IEnumerable<string?> accounts)
    {
        ArgumentNullException.ThrowIfNull(task);
        return task is { Day: not null, RunLevel: { Length: > 0 } level }
            && !level.Equals(RunLevel, StringComparison.OrdinalIgnoreCase)
            && IsMausTask(task, accounts);
    }

    /// <summary>Ce que l'interface a besoin de savoir de la tâche lue : rien n'est décidé ni recréé ici.</summary>
    /// <param name="isMissing">Le programme de la tâche n'est plus sur le disque (voir <see cref="IsProgramMissing"/>) ; demandé seulement pour la tâche de ce compte.</param>
    public static Broker.ScheduleState StateOf(ExistingTask? task, IReadOnlyList<string?> accounts, Func<string, bool>? isMissing = null) => new(
        task?.Day,
        task?.Command,
        BelongsToSomeoneElse(task, accounts),
        task is not null && MustDropRights(task, accounts),
        task is { Enabled: false },
        task is { Command: { } command } && IsMausTask(task, accounts) && isMissing?.Invoke(command) == true);

    /// <summary>
    /// Vrai seulement si Windows répond que le fichier n'existe pas. Un accès refusé, une erreur de lecture ou un chemin incomplet
    /// ne prouvent rien : faux. Un chemin réseau ou de périphérique n'est jamais ouvert (connexion sortante) : faux.
    /// </summary>
    public static bool IsProgramMissing(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!Workshop.SpaceAnalyzer.IsLocalRoot(path) || Platform.FinalPath.IsOnNetworkDrive(path))
        {
            return false;
        }

        try
        {
            File.GetAttributes(path);
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Définition XML de la tâche (format du Planificateur de tâches, enregistrée par <c>schtasks /Create /XML</c>).</summary>
    /// <param name="executable">Chemin complet de MAUS.exe.</param>
    /// <param name="day">Jour de la semaine.</param>
    /// <param name="userId">Compte qui ouvre la session (la tâche ne tourne que lorsqu'il est connecté).</param>
    /// <param name="now">Date de création (la première exécution suit).</param>
    public static string TaskXml(string executable, DayOfWeek day, string userId, DateTime now)
    {
        var start = now.Date.AddHours(12);
        while (start.DayOfWeek != day || start <= now)
        {
            start = start.AddDays(1);
        }

        string E(string text) => SecurityElement.Escape(text);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Author>{TaskAuthor}</Author>
                <Description>{E(T("Audit hebdomadaire de MAUS, en lecture seule. MAUS se signale selon votre choix (par défaut : seulement s'il trouve un problème rouge). Pour l'arrêter : MAUS, Paramètres, onglet « Comportement »."))}</Description>
              </RegistrationInfo>
              <Triggers>
                <CalendarTrigger>
                  <StartBoundary>{start.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)}</StartBoundary>
                  <Enabled>true</Enabled>
                  <ScheduleByWeek>
                    <DaysOfWeek>
                      <{day} />
                    </DaysOfWeek>
                    <WeeksInterval>1</WeeksInterval>
                  </ScheduleByWeek>
                </CalendarTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{E(userId)}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>{RunLevel}</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <ExecutionTimeLimit>PT30M</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{E(executable)}</Command>
                  <Arguments>{Argument}</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    /// <summary>
    /// Vrai si <paramref name="executable"/> est dans un dossier que seuls les administrateurs peuvent modifier (Program Files,
    /// WindowsApps compris) : un programme sans droits ne peut pas y remplacer MAUS.exe. Sert à la demande des droits
    /// administrateur (le moteur est le même MAUS.exe, lancé avec ces droits).
    /// </summary>
    /// <param name="executable">Chemin complet de MAUS.exe.</param>
    /// <param name="protectedRoots">Dossiers réservés aux administrateurs (voir <see cref="ProtectedRoots"/>).</param>
    public static bool IsInProtectedFolder(string executable, IReadOnlyList<string> protectedRoots)
    {
        ArgumentNullException.ThrowIfNull(executable);
        ArgumentNullException.ThrowIfNull(protectedRoots);

        return Path.IsPathFullyQualified(executable)
            && !executable.Contains("..", StringComparison.Ordinal)
            && protectedRoots.Any(root => root.Length > 0 && executable.StartsWith(root.TrimEnd('\\') + @"\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Vrai si la tâche lance une version précédente du même paquet du Microsoft Store que <paramref name="currentExecutable"/> :
    /// le dossier d'une application du Store contient son numéro de version (« Nom_0.7.5.0_x64__éditeur », sous
    /// Program Files\WindowsApps) et change à chaque mise à jour. MAUS remet alors la tâche sur son nouveau dossier.
    /// </summary>
    public static bool IsOlderStoreFolder(string taskCommand, string currentExecutable)
    {
        ArgumentNullException.ThrowIfNull(currentExecutable);
        ArgumentNullException.ThrowIfNull(taskCommand);

        if (StoreFolder(taskCommand) is not { } previous || StoreFolder(currentExecutable) is not { } current)
        {
            return false;
        }

        return string.Equals(previous.Family, current.Family, StringComparison.OrdinalIgnoreCase)
            && string.Equals(previous.File, current.File, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(previous.Version, current.Version, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Vrai si l'exécutable est rangé dans le dossier d'un paquet du Microsoft Store.</summary>
    public static bool IsInStoreFolder(string executable)
    {
        ArgumentNullException.ThrowIfNull(executable);
        return StoreFolder(executable) is not null;
    }

    /// <summary>Famille du paquet (nom, architecture, éditeur), version et fichier d'un exécutable rangé sous WindowsApps.</summary>
    private static (string Family, string Version, string File)? StoreFolder(string path)
    {
        // Découpé sur « \ » explicitement : les tests tournent aussi sous Linux.
        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || !string.Equals(parts[^3], "WindowsApps", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Nom_Version_Architecture_IdentifiantDeRessource_Éditeur (le nom d'un paquet ne contient jamais « _ »).
        var fields = parts[^2].Split('_');
        return fields.Length == 5 && fields[0].Length > 0 && fields[4].Length > 0
            ? (fields[0] + "_" + fields[2] + "_" + fields[4], fields[1], parts[^1])
            : null;
    }

    /// <summary>Program Files (64 et 32 bits) : modifiables par les seuls administrateurs, WindowsApps compris.</summary>
    public static IReadOnlyList<string> ProtectedRoots() =>
    [
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
    ];

    public static IReadOnlyList<string> CreateArguments(string xmlPath) => ["/Create", "/TN", TaskName, "/XML", xmlPath, "/F"];

    public static IReadOnlyList<string> DeleteArguments() => ["/Delete", "/TN", TaskName, "/F"];

    public static IReadOnlyList<string> QueryArguments() => ["/Query", "/TN", TaskName];

    /// <summary>
    /// Problèmes rouges qui justifient de déranger l'utilisateur (les constats « voulus » n'en font plus partie). Un même sujet vu par
    /// deux modules compte une fois, comme sur la carte que l'alerte ouvre.
    /// </summary>
    public static IReadOnlyList<Finding> WorthNotifying(IEnumerable<ModuleResult> results) =>
        results.SelectMany(r => r.Findings).Where(f => f.Status == FindingStatus.Problem)
            .DistinctBy(f => Reporting.HealthScore.SubjectOf(f.Id) ?? f.Id, StringComparer.Ordinal).ToList();

    /// <summary>
    /// Résumé d'un audit sans problème rouge, pour qui a choisi d'être prévenu à chaque fois. Sans score (le cas normal : la tâche
    /// n'a pas de droits), il dit ce que l'audit a pu lire, et cite les modules en panne seulement s'il y en a.
    /// </summary>
    /// <param name="score">Score complet ; <c>null</c> sans droits administrateur, ou si un module n'a pas pu être vérifié.</param>
    /// <param name="results">Résultats de l'audit, pour citer les modules non vérifiés.</param>
    public static string SummaryText(int? score, IEnumerable<ModuleResult> results)
    {
        if (score is { } value)
        {
            return T("L'audit de la semaine est terminé : score {0} sur 100, aucun problème rouge.", value);
        }

        var failed = UncheckedText([.. Reporting.HealthScore.UncheckedModules(results).Select(m => m.Title)]);
        return failed is null
            ? T("L'audit de la semaine est terminé : aucun problème rouge dans ce qui se lit sans droits administrateur.")
            : T("L'audit de la semaine est terminé : aucun problème rouge dans ce qui a pu être lu.") + Environment.NewLine + failed;
    }

    /// <summary>Phrase qui cite les modules non vérifiés ; <c>null</c> s'il n'y en a pas.</summary>
    internal static string? UncheckedText(IReadOnlyList<string> titles) => titles.Count switch
    {
        0 => null,
        1 => T("1 module n'a pas pu être vérifié : {0}.", titles[0]),
        var count => T("{0} modules n'ont pas pu être vérifiés : {1}.", count, string.Join(", ", titles)),
    };

    /// <summary>
    /// Texte de la notification : combien de problèmes, et les premiers ; puis les modules qui n'ont pas pu être vérifiés
    /// (erreur ou délai dépassé), pour ne pas laisser croire que le reste est en ordre. Un module non vérifié ne suffit pas à
    /// afficher la notification : il ne dit rien de l'état du PC, et la tâche promet de ne déranger que pour un problème rouge.
    /// </summary>
    /// <param name="problems">Problèmes rouges (<see cref="WorthNotifying"/>).</param>
    /// <param name="results">Résultats de l'audit, pour citer les modules non vérifiés ; <c>null</c> = ne pas les citer.</param>
    public static string NotificationText(IReadOnlyList<Finding> problems, IEnumerable<ModuleResult>? results = null)
    {
        ArgumentNullException.ThrowIfNull(problems);

        var text = T("L'audit de la semaine a trouvé {0} problème(s) : {1}{2}", problems.Count,
            string.Join(ListSeparator, problems.Take(3).Select(p => p.Title)), problems.Count > 3 ? "…" : string.Empty);
        var failed = results is null ? null : UncheckedText([.. Reporting.HealthScore.UncheckedModules(results).Select(m => m.Title)]);
        return failed is null ? text : text + Environment.NewLine + failed;
    }
}
