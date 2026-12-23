using System.Text.Json;
using Maus.Core.Modules.M02Repair;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Follow;

/// <summary>Une réparation de Windows (DISM puis SFC) menée jusqu'au bout par MAUS.</summary>
/// <param name="At">Fin des outils.</param>
/// <param name="Text">Leurs derniers messages, une ligne par outil : MAUS n'en tire aucun verdict.</param>
public sealed record RepairRun(DateTimeOffset At, string Text);

/// <summary>
/// Les dernières réparations de Windows, dans le profil de l'utilisateur (<c>windows-repairs.json</c>) : le résultat reste lisible après
/// le redémarrage que la réparation demande. Écrites seulement par la fenêtre, avec les mêmes règles d'écriture sûre que les autres
/// historiques. Le moteur ne les lit jamais.
/// </summary>
/// <param name="path">Fichier des réparations.</param>
/// <param name="wait">Attente entre deux tentatives de lecture (remplaçable pour les tests).</param>
public sealed class RepairRunStore(string path, Action<TimeSpan>? wait = null)
{
    /// <summary>Réparations gardées au plus.</summary>
    public const int MostRuns = 3;

    /// <summary>Longueur d'une ligne, en caractères : les outils y mettent quelques phrases et l'emplacement de leur journal.</summary>
    public const int LongestLine = 1500;

    /// <summary>Lignes d'une réparation : une par outil, et de la marge.</summary>
    public const int MostLines = 4;

    private static readonly JsonSerializerOptions Options = new();

    private readonly JsonHistoryFile<RepairRun> _file = new(
        path,
        Options,
        MostRuns,
        r => r.At,
        _ => T("L'historique des réparations de Windows ({0}) est momentanément illisible : il n'est pas réécrit, pour ne rien perdre.", path),
        wait,
        kept: Kept,
        clean: Clean);

    public static RepairRunStore CreateDefault() =>
        new(Path.Combine(UserData.Folder, "windows-repairs.json"));

    /// <summary>Faux si le fichier existe mais n'a pas pu être relu (illisible ou abîmé) ; un fichier absent rend vrai et rien.</summary>
    public bool TryLoad(out IReadOnlyList<RepairRun> runs) => _file.TryLoad(out runs);

    /// <summary>Réparations, de la plus ancienne à la plus récente ; vide si le fichier est absent ou illisible.</summary>
    public IReadOnlyList<RepairRun> Load() => _file.Load();

    /// <summary>
    /// La réparation telle qu'elle se garde : ce que les outils ont écrit, sans les phrases de MAUS qui ne valent que sur le moment
    /// (« Redémarrez le PC… »), noms du compte et du PC masqués ; <c>null</c> s'il n'en reste rien.
    /// </summary>
    public static RepairRun? From(string message, DateTimeOffset at, PrivacyFilter privacy)
    {
        ArgumentNullException.ThrowIfNull(privacy);
        return Clean(new RepairRun(at, privacy.Mask(RepairConsole.ToolMessages(message))));
    }

    /// <summary>Garde cette réparation ; rend celles qui sont gardées, de la plus ancienne à la plus récente.</summary>
    /// <exception cref="IOException">Fichier momentanément illisible (laissé intact), verrou tenu par une écriture bloquée ou écriture impossible.</exception>
    /// <exception cref="UnauthorizedAccessException">Écriture refusée.</exception>
    public IReadOnlyList<RepairRun> Add(RepairRun run) => [.. _file.Add(run).TakeLast(MostRuns)];

    /// <summary>
    /// Les plus récentes. Une date à venir n'est pas montrée : elle est gardée à part (l'horloge du PC peut être en retard), sans prendre
    /// la place d'une vraie.
    /// </summary>
    private static IEnumerable<RepairRun> Kept(IReadOnlyList<RepairRun> sorted) =>
        sorted.Where(r => StoredValues.IsPastDate(r.At)).TakeLast(MostRuns)
            .Concat(sorted.Where(r => !StoredValues.IsPastDate(r.At)).TakeLast(MostRuns))
            .OrderBy(r => r.At);

    /// <summary>Fichier modifiable par un programme du même compte : une réparation impossible n'est pas montrée, une trop longue est raccourcie.</summary>
    private static RepairRun? Clean(RepairRun run)
    {
        if (run.Text is null || !StoredValues.IsPastDate(run.At))
        {
            return null;
        }

        var lines = run.Text.Split('\n').Select(l => StoredValues.Text(l, LongestLine).Trim()).Where(l => l.Length > 0).Take(MostLines);
        var text = string.Join('\n', lines);
        return text.Length == 0 ? null : run with { Text = text };
    }
}
