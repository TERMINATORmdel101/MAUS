using System.Text.Json;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Follow;

/// <summary>Une note écrite par l'utilisateur dans le carnet de santé (« dépoussiéré », « pâte thermique changée »…). MAUS ne la vérifie pas.</summary>
/// <param name="Id">Identifiant de la note, pour la retrouver et la supprimer.</param>
/// <param name="At">Jour où elle a été écrite.</param>
public sealed record HealthNote(string Id, DateTimeOffset At, string Text);

/// <summary>Une note est vide, ou le carnet en a déjà le plus qu'il garde.</summary>
public sealed class HealthNoteRefusedException(string message) : Exception(message);

/// <summary>
/// Les notes du carnet, dans le profil de l'utilisateur (<c>health-notes.json</c>, à côté du carnet) : écrites seulement par la
/// fenêtre, à la demande de l'utilisateur, avec les mêmes règles d'écriture sûre que les autres historiques. Rien n'est envoyé, et
/// aucune note n'entre dans un rapport, une copie ou « Demander de l'aide » : une note peut contenir des données personnelles.
/// </summary>
/// <param name="path">Fichier des notes.</param>
/// <param name="wait">Attente entre deux tentatives de lecture (remplaçable pour les tests).</param>
public sealed class HealthNoteStore(string path, Action<TimeSpan>? wait = null)
{
    /// <summary>Longueur d'une note, en caractères : une ligne de carnet, pas un document.</summary>
    public const int LongestNote = 200;

    /// <summary>Notes gardées au plus. Au-delà, une nouvelle note est refusée plutôt que d'en effacer une sans le dire.</summary>
    public const int MostNotes = 200;

    private const int LongestId = 64;

    private static readonly JsonSerializerOptions Options = new();

    private readonly JsonHistoryFile<HealthNote> _file = new(
        path,
        Options,
        MostNotes,
        n => n.At,
        _ => T("Les notes du carnet ({0}) sont momentanément illisibles : elles ne sont pas réécrites, pour ne rien perdre.", path),
        wait,
        clean: Clean);

    public static HealthNoteStore CreateDefault() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MAUS", "health-notes.json"));

    /// <summary>Faux si le fichier existe mais n'a pas pu être relu (illisible ou abîmé) ; un fichier absent rend vrai et rien.</summary>
    public bool TryLoad(out IReadOnlyList<HealthNote> notes) => _file.TryLoad(out notes);

    /// <summary>Notes, de la plus ancienne à la plus récente ; vide si le fichier est absent ou illisible.</summary>
    public IReadOnlyList<HealthNote> Load() => _file.Load();

    /// <summary>Note ce texte à cette date ; rend la note telle qu'elle est gardée (sans retour à la ligne, raccourcie à <see cref="LongestNote"/>).</summary>
    /// <exception cref="HealthNoteRefusedException">Texte vide, ou déjà <see cref="MostNotes"/> notes.</exception>
    /// <exception cref="IOException">Fichier momentanément illisible (laissé intact), verrou tenu par une écriture bloquée ou écriture impossible.</exception>
    /// <exception cref="UnauthorizedAccessException">Écriture refusée.</exception>
    public HealthNote Add(string text, DateTimeOffset at)
    {
        var clean = Tidy(text);
        if (clean.Length == 0)
        {
            throw new HealthNoteRefusedException(T("La note est vide : écrivez quelques mots avant de l'ajouter."));
        }

        // Fichier abîmé : l'ajout en garde une copie à côté et repart de cette note, comme les autres historiques. Fichier
        // momentanément illisible : l'ajout le dit, sans rien réécrire.
        if (_file.TryReadAll(out var all) && all.Count >= MostNotes)
        {
            throw new HealthNoteRefusedException(T("Le carnet garde au plus {0} notes : supprimez-en une pour en ajouter une autre.", MostNotes));
        }

        var note = new HealthNote(Guid.NewGuid().ToString("N"), at, clean);
        _file.Add(note);
        return note;
    }

    /// <summary>Supprime une note ; rend faux si elle n'était plus là.</summary>
    /// <exception cref="IOException">Fichier illisible ou abîmé (laissé intact) ou écriture impossible.</exception>
    /// <exception cref="UnauthorizedAccessException">Écriture refusée.</exception>
    public bool Remove(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        var before = Load().Count(n => n.Id == id);
        var after = _file.Remove(n => n.Id == id).Count(n => n.Id == id);
        return before > after;
    }

    /// <summary>Le texte d'une note sur une seule ligne, sans espaces en trop ni caractère caché, et borné.</summary>
    internal static string Tidy(string? text) =>
        StoredValues.Text(string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), LongestNote).Trim();

    /// <summary>Fichier modifiable par un programme du même compte : une note impossible n'est pas montrée.</summary>
    private static HealthNote? Clean(HealthNote note)
    {
        if (note.Id is null || note.Text is null || !StoredValues.IsPastDate(note.At))
        {
            return null;
        }

        var text = Tidy(note.Text);
        return text.Length == 0 ? null : note with { Id = StoredValues.Text(note.Id, LongestId), Text = text };
    }
}
