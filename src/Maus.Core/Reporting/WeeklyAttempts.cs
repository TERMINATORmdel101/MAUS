using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Reporting;

/// <summary>Un audit de la semaine commencé, et pas allé au bout.</summary>
/// <param name="At">Début de l'audit.</param>
/// <param name="Unchecked">Titres des modules non vérifiés ; <c>null</c> : l'audit n'a pas fini (PC éteint, erreur), ou il est encore en cours.</param>
/// <param name="EndedAt">Fin de l'audit ; <c>null</c> s'il n'a pas fini.</param>
public sealed record WeeklyAttempt(DateTimeOffset At, IReadOnlyList<string>? Unchecked = null, DateTimeOffset? EndedAt = null);

/// <summary>
/// Trace des audits de la semaine qui ne sont pas allés au bout : notée au début, retirée si tout a été lu. Un résumé incomplet
/// n'est pas gardé avec les autres (<see cref="AuditSnapshot.ForWeeklyAudit"/>) : comparé, il cacherait une nouveauté, et il
/// prendrait la place d'un audit complet. Cette trace n'a donc ni constat ni score. Elle ne sert qu'à la page Suivi, aucune décision
/// n'en dépend, et une erreur d'écriture n'empêche jamais l'audit.
/// </summary>
public sealed class WeeklyAttempts(string path, Action<TimeSpan>? wait = null)
{
    /// <summary>L'audit en cours compris.</summary>
    private const int Keep = 5;

    private const int MostModules = 40;

    private const int LongestTitle = 200;

    private readonly JsonHistoryFile<WeeklyAttempt> _file = new(
        path,
        System.Text.Json.JsonSerializerOptions.Default,
        Keep,
        a => a.At,
        _ => T("Les audits gardés ({0}) sont momentanément illisibles : ils ne sont pas réécrits, pour ne rien perdre.", path),
        wait,
        clean: a => !StoredValues.IsPastDate(a.At) ? null : a with
        {
            EndedAt = a.EndedAt is { } end && end >= a.At && StoredValues.IsPastDate(end) ? end : null,
            Unchecked = a.Unchecked?.Where(title => !string.IsNullOrWhiteSpace(title)).Take(MostModules).Select(title => StoredValues.Text(title, LongestTitle)).ToList(),
        });

    public static WeeklyAttempts CreateDefault() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MAUS", "weekly-attempts.json"));

    /// <summary>Du plus ancien au plus récent ; vide si le fichier est absent ou illisible.</summary>
    public IReadOnlyList<WeeklyAttempt> Load() => _file.Load();

    /// <summary>L'audit commence : s'il est coupé, cette ligne reste.</summary>
    public void Start(DateTimeOffset at) => Write(() => _file.Add(new WeeklyAttempt(at)));

    /// <summary>L'audit commencé à <paramref name="at"/> a fini : rien à garder si tout a été lu, sinon les modules non vérifiés et l'heure de fin.</summary>
    public void Finish(DateTimeOffset at, DateTimeOffset endedAt, IReadOnlyList<string> uncheckedModules)
    {
        ArgumentNullException.ThrowIfNull(uncheckedModules);
        Write(() =>
        {
            _file.Remove(a => a.At == at);
            if (uncheckedModules.Count > 0)
            {
                _file.Add(new WeeklyAttempt(at, uncheckedModules, endedAt));
            }
        });
    }

    private static void Write(Action write)
    {
        try
        {
            write();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Breadcrumbs.Add("audit de la semaine : passage non noté (" + ex.GetType().Name + ")");
        }
    }
}
