using System.IO.MemoryMappedFiles;
using System.Text.Json;

namespace Maus.Core.Platform;

/// <summary>
/// Historique dans un fichier JSON du profil (scores, audits gardés, passes du benchmark), à l'abri de <see cref="AtomicFile"/> :
/// il n'est réécrit qu'à partir de ce qui a vraiment été lu. Un fichier momentanément illisible n'est pas touché, un fichier
/// abîmé est copié à côté avant d'être remplacé.
/// </summary>
/// <param name="path">Chemin du fichier.</param>
/// <param name="options">Options de lecture et d'écriture du JSON.</param>
/// <param name="keep">Nombre d'entrées gardées (les plus récentes).</param>
/// <param name="orderBy">Date d'une entrée : le fichier reste trié du plus ancien au plus récent.</param>
/// <param name="unreadable">Message de l'erreur levée quand le fichier est momentanément illisible.</param>
/// <param name="wait">Attente entre deux tentatives de lecture (remplaçable pour les tests).</param>
/// <param name="isValid">JSON valide mais vidé de son contenu : faux, et le fichier est traité comme abîmé.</param>
/// <param name="kept">Choix des entrées gardées, à la place de <c>keep</c>, parmi toutes les entrées triées.</param>
/// <param name="clean">Ce qui est montré d'une entrée relue ; <c>null</c> : elle n'est pas montrée. Le fichier garde l'entrée telle quelle, une horloge remise à l'heure peut la rendre valable.</param>
/// <param name="gateWait">Attente du verrou sans qu'aucune écriture n'y passe avant de renoncer (remplaçable pour les tests).</param>
public sealed class JsonHistoryFile<T>(
    string path,
    JsonSerializerOptions options,
    int keep,
    Func<T, DateTimeOffset> orderBy,
    Func<Exception?, string> unreadable,
    Action<TimeSpan>? wait = null,
    Func<List<T>, bool>? isValid = null,
    Func<IReadOnlyList<T>, IEnumerable<T>>? kept = null,
    Func<T, T?>? clean = null,
    TimeSpan? gateWait = null)
    where T : class
{
    /// <summary>
    /// Attente du verrou sans qu'aucune écriture n'y passe : au-delà, celle qui le tient est bloquée et l'écriture est refusée.
    /// Tant que les écritures passent l'une après l'autre, même nombreuses sur un PC lent, l'attente continue.
    /// </summary>
    private static readonly TimeSpan GateWait = TimeSpan.FromSeconds(5);

    /// <summary>Entrées gardées, de la plus ancienne à la plus récente ; vide si le fichier est absent ou illisible.</summary>
    public IReadOnlyList<T> Load() => TryLoad(out var entries) ? entries : [];

    /// <summary>
    /// Rend faux si le fichier n'a pas vraiment été lu (illisible ou abîmé) : l'absence d'une entrée n'y prouve rien. Un fichier
    /// absent rend vrai et une liste vide.
    /// </summary>
    public bool TryLoad(out IReadOnlyList<T> entries)
    {
        var read = TryReadAll(out var all);
        entries = Shown(all);
        return read;
    }

    /// <summary>Comme <see cref="TryLoad"/>, mais toutes les entrées du fichier, dans son ordre : celles qui ne sont pas montrées existent quand même.</summary>
    public bool TryReadAll(out IReadOnlyList<T> entries)
    {
        var read = AtomicFile.ReadText(path, wait: wait);
        entries = [];
        if (read.State == StoredFileState.Absent)
        {
            return true;
        }

        if (read.State == StoredFileState.Read && Parse(read.Text!) is { } parsed)
        {
            entries = parsed;
            return true;
        }

        return false;
    }

    /// <summary>Un fichier retouché peut être dans le désordre ou sans fin : ce qui est montré reste trié et borné comme ce que MAUS écrit.</summary>
    private List<T> Shown(IEnumerable<T> all)
    {
        var sorted = (clean is null ? all : all.Select(clean).OfType<T>()).OrderBy(orderBy).ToList();
        return [.. kept?.Invoke(sorted) ?? sorted.TakeLast(keep)];
    }

    /// <summary>
    /// Ajoute une entrée ; rend les entrées gardées. Lire, ajouter et réécrire se fait d'un seul tenant, y compris face à un autre
    /// processus de MAUS (audit de la semaine) : deux écritures au même instant ne s'effacent pas.
    /// </summary>
    /// <exception cref="IOException">Fichier momentanément illisible (laissé intact), verrou tenu par une écriture bloquée ou écriture impossible.</exception>
    /// <exception cref="UnauthorizedAccessException">Écriture refusée.</exception>
    public IReadOnlyList<T> Add(T entry) => Locked(() => AddNow(_ => entry));

    /// <summary>
    /// Comme <see cref="Add(T)"/>, mais l'entrée est faite d'après les entrées relues sous le même verrou (aucune si le fichier est
    /// abîmé) : une lecture ratée juste avant ne peut pas faire écrire une entrée partie de rien par-dessus les vraies. <c>null</c> :
    /// rien n'est écrit, les entrées gardées sont rendues telles quelles.
    /// </summary>
    /// <exception cref="IOException">Fichier momentanément illisible (laissé intact), verrou tenu par une écriture bloquée ou écriture impossible.</exception>
    /// <exception cref="UnauthorizedAccessException">Écriture refusée.</exception>
    public IReadOnlyList<T> Add(Func<IReadOnlyList<T>, T?> make)
    {
        ArgumentNullException.ThrowIfNull(make);
        return Locked(() => AddNow(make));
    }

    /// <summary>
    /// Retire les entrées choisies parmi celles qui sont montrées (une entrée que <c>clean</c> cache ne peut pas être choisie, elle
    /// reste) ; rend les entrées gardées. Même verrou et même écriture sûre qu'un ajout. Un fichier absent ne change pas ; un fichier
    /// illisible ou abîmé n'est jamais réécrit : rien n'y est retiré.
    /// </summary>
    /// <exception cref="IOException">Fichier illisible ou abîmé (laissé intact), verrou tenu par une écriture bloquée ou écriture impossible.</exception>
    /// <exception cref="UnauthorizedAccessException">Écriture refusée.</exception>
    public IReadOnlyList<T> Remove(Func<T, bool> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        bool Chosen(T entry) => (clean is null ? entry : clean(entry)) is { } shown && match(shown);
        return Locked(() => RewriteNow(e => Chosen(e) ? null : e));
    }

    /// <summary>
    /// Change des entrées déjà écrites, reçues telles que le fichier les garde ; rend les entrées gardées. <paramref name="edit"/> rend la
    /// même entrée quand elle ne change pas, et ne touche pas à sa date. Même verrou, même écriture sûre et mêmes refus que
    /// <see cref="Remove"/>.
    /// </summary>
    /// <exception cref="IOException">Fichier illisible ou abîmé (laissé intact), verrou tenu par une écriture bloquée ou écriture impossible.</exception>
    /// <exception cref="UnauthorizedAccessException">Écriture refusée.</exception>
    public IReadOnlyList<T> Edit(Func<T, T> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        return Locked(() => RewriteNow(edit));
    }

    /// <summary>Lire, changer et réécrire d'un seul tenant, y compris face à un autre processus de MAUS.</summary>
    private List<T> Locked(Func<List<T>> write)
    {
        using var gate = OpenGate();
        if (gate is null)
        {
            return write();
        }

        using var passages = GatePassages.Open(GateName(path));
        if (!Enter(gate, passages))
        {
            throw new IOException(unreadable(null));
        }

        try
        {
            return write();
        }
        finally
        {
            passages?.CountOne();
            gate.ReleaseMutex();
        }
    }

    /// <summary>Nom du verrou d'un fichier : son nom seul, pour qu'un même fichier n'ait jamais deux verrous, quelle que soit la façon d'écrire son chemin.</summary>
    private static string GateName(string path) => @"Local\MAUS.Historique." + Path.GetFileName(path);

    /// <summary>Verrou partagé par les processus de cette session ; <c>null</c> s'il ne s'ouvre pas (créé par un processus administrateur) : on écrit comme avant.</summary>
    private Mutex? OpenGate()
    {
        try
        {
            return new Mutex(false, GateName(path));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Attend le verrou. Les écritures passent l'une après l'autre : sur un PC lent, la dernière d'une file peut attendre bien plus
    /// que <see cref="GateWait"/> sans que rien ne soit bloqué. L'écriture n'est donc refusée qu'après une attente entière sans
    /// aucun passage, ou sans compteur pour le savoir (version plus ancienne de MAUS, compteur inaccessible) : comme avant.
    /// </summary>
    private bool Enter(Mutex gate, GatePassages? passages)
    {
        var seen = passages?.Count;
        try
        {
            while (!gate.WaitOne(gateWait ?? GateWait))
            {
                var now = passages?.Count;
                if (now is null || now == seen)
                {
                    return false;
                }

                seen = now;
            }

            return true;
        }
        catch (AbandonedMutexException)
        {
            // Le processus qui le tenait est mort : chaque écriture du fichier reste atomique, le verrou est à nous.
            return true;
        }
    }

    private List<T> AddNow(Func<IReadOnlyList<T>, T?> make)
    {
        var read = AtomicFile.ReadText(path, wait: wait);
        if (read.State == StoredFileState.Unavailable)
        {
            throw new IOException(unreadable(read.Error), read.Error);
        }

        IReadOnlyList<T> existing = [];
        var damaged = false;
        if (read.State == StoredFileState.Read)
        {
            if (Parse(read.Text!) is { } parsed)
            {
                existing = parsed;
            }
            else
            {
                damaged = true;
            }
        }

        if (make(Shown(existing)) is not { } entry)
        {
            return Shown(existing);
        }

        if (damaged)
        {
            // Abîmé : une copie reste à côté, l'historique repart de cette entrée.
            AtomicFile.KeepCopy(path, DateTime.Now);
        }

        var all = existing.Append(entry).OrderBy(orderBy).ToList();
        var updated = (kept?.Invoke(all) ?? all.TakeLast(keep)).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(updated, options));

        // L'entrée qui vient d'être écrite reste la même : l'appelant peut la retrouver dans la liste.
        return clean is null ? updated : [.. updated.Select(e => ReferenceEquals(e, entry) ? e : clean(e)).OfType<T>()];
    }

    /// <param name="edit">L'entrée à garder à cette place ; <c>null</c> : elle est retirée.</param>
    private List<T> RewriteNow(Func<T, T?> edit)
    {
        var read = AtomicFile.ReadText(path, wait: wait);
        if (read.State == StoredFileState.Absent)
        {
            return [];
        }

        if (read.State != StoredFileState.Read || Parse(read.Text!) is not { } existing)
        {
            throw new IOException(unreadable(read.Error), read.Error);
        }

        var updated = existing.Select(edit).OfType<T>().ToList();
        if (!updated.SequenceEqual(existing, ReferenceEqualityComparer.Instance))
        {
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(updated, options));
        }

        return Shown(updated);
    }

    /// <summary>JSON invalide, ou contenu refusé par <c>isValid</c> : <c>null</c>.</summary>
    private List<T>? Parse(string text)
    {
        try
        {
            var list = JsonSerializer.Deserialize<List<T>>(text, options);
            if (list is null || isValid?.Invoke(list) == false)
            {
                return null;
            }

            list.RemoveAll(e => e is null);
            return list;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Nombre d'écritures passées par le verrou d'un historique, partagé comme lui par les processus de la session : tant qu'il
/// change, la file d'attente avance. Seule l'écriture qui tient le verrou l'augmente, juste avant de le rendre.
/// </summary>
internal sealed class GatePassages : IDisposable
{
    private readonly MemoryMappedFile _shared;
    private readonly MemoryMappedViewAccessor _view;

    private GatePassages(MemoryMappedFile shared)
    {
        _shared = shared;
        _view = shared.CreateViewAccessor(0, sizeof(long));
    }

    /// <summary>Compteur du verrou <paramref name="gateName"/> ; <c>null</c> s'il ne s'ouvre pas (créé par un processus administrateur).</summary>
    public static GatePassages? Open(string gateName)
    {
        MemoryMappedFile? shared = null;
        try
        {
            shared = MemoryMappedFile.CreateOrOpen(gateName + ".Passages", sizeof(long));
            var passages = new GatePassages(shared);
            shared = null;
            return passages;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            return null;
        }
        finally
        {
            shared?.Dispose();
        }
    }

    public long Count => _view.ReadInt64(0);

    /// <summary>Compte une écriture : à n'appeler qu'en tenant le verrou, seul à écrire ce nombre.</summary>
    public void CountOne() => _view.Write(0, Count + 1);

    public void Dispose()
    {
        _view.Dispose();
        _shared.Dispose();
    }
}
