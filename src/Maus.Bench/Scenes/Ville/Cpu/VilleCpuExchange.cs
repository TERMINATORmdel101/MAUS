namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Échange de trois tampons entre un seul écrivain et un seul lecteur, sans verrou ni attente pour aucun des deux : l'écrivain
/// remplit le sien puis l'échange contre le tampon commun ; le lecteur fait de même s'il y a du neuf, et sinon garde le sien.
/// Le lecteur a donc toujours un résultat complet, à une seule instruction atomique du plus récent.
/// </summary>
internal sealed class VilleCpuExchange<T>
    where T : class
{
    private const int Fresh = 4;
    private const int SlotMask = 3;
    private readonly T[] _slots;
    private int _writer;
    private int _reader = 1;
    private int _shared = 2;

    public VilleCpuExchange(T first, T second, T third)
    {
        _slots = [first, second, third];
    }

    /// <summary>Tampon de l'écrivain : à lui seul jusqu'à <see cref="Publish"/>.</summary>
    public T Writer => _slots[_writer];

    /// <summary>Met à disposition le tampon de l'écrivain, qui en reçoit un autre.</summary>
    public void Publish() => _writer = Interlocked.Exchange(ref _shared, _writer | Fresh) & SlotMask;

    /// <summary>Tampon du lecteur, le plus récent publié : à lui seul jusqu'à l'appel suivant.</summary>
    /// <param name="isNew">Faux si rien n'a été publié depuis l'appel précédent.</param>
    public T Acquire(out bool isNew)
    {
        isNew = (Volatile.Read(ref _shared) & Fresh) != 0;
        if (isNew)
        {
            _reader = Interlocked.Exchange(ref _shared, _reader) & SlotMask;
        }

        return _slots[_reader];
    }
}
