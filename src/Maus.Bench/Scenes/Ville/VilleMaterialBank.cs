using System.Runtime.CompilerServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Textures communes des matériaux (ville_materials.hlsli), aux registres t2 à t7. Fabriquées une seule fois par chargement de la
/// scène, quel que soit le nombre de modules qui s'en servent : chaque module appelle <see cref="Acquire"/> dans son Load,
/// <see cref="Bind"/> avant de dessiner, et <see cref="Dispose"/> à sa libération. Mémoire vidéo : environ 1 Go, dont 715 Mo pour les photos
/// (<see cref="VilleScans"/>) ; 75 Mo en mode léger. Leur contenu se calcule à côté pendant que les modules se chargent : la scène l'envoie au
/// fur et à mesure (<see cref="Send"/>), et attend le reste à la fin de son chargement.
/// </summary>
internal sealed class VilleMaterialBank : IDisposable
{
    private const int FirstSlot = 2;

    /// <summary>Calculs tenus en mémoire à la fois : une photo y prend une centaine de Mo.</summary>
    private const int Together = 6;

    private static readonly ConditionalWeakTable<VilleLayout, VilleMaterialBank> Banks = [];
    private readonly IGpuDevice _device;
    private readonly VilleLoadQueue _queue = new(Together);
    private readonly ITexture[] _textures;
    private int _users;

    private VilleMaterialBank(IGpuDevice device, bool light)
    {
        _device = device;
        try
        {
            _textures = Fill(light);
        }
        catch
        {
            // Une texture refusée, une photo absente : personne ne recevra cette banque, donc personne ne l'arrêtera.
            Stop();
            throw;
        }
    }

    /// <summary>Crée les textures, vides, et confie leur calcul à la file.</summary>
    private ITexture[] Fill(bool light)
    {
        var fine = light ? 1024 : 2048;
        var coarse = light ? 512 : 1024;

        // La plus longue d'abord : elle occupe les cœurs que les autres laissent.
        var damage = Bake(VilleGroundShape.MapColumns(light), VilleGroundShape.MapRows(light), "Ville : dégâts du sol", VilleMaterialBake.Damage);
        var cracks = Bake(fine, fine, "Ville : fissures", (size, _, loops) => VilleMaterialBake.Cracks(size, loops));
        var concrete = Bake(coarse, coarse, "Ville : béton", (size, _, loops) => VilleMaterialBake.Concrete(size, loops));
        var street = Bake(light ? 512 : 1024, light ? 4096 : 16384, "Ville : plan de la rue", VilleMaterialBake.Street);
        var (scanColor, scanShape) = VilleScans.Load(_device, light, _queue);
        return [cracks, damage, concrete, scanColor, scanShape, street];
    }

    /// <summary>La banque de ce chargement : fabriquée au premier appel, partagée ensuite.</summary>
    public static VilleMaterialBank Acquire(VilleLoad load)
    {
        var bank = Banks.GetValue(load.Layout, _ => new VilleMaterialBank(load.Device, load.Light));
        bank._users++;
        return bank;
    }

    /// <summary>Envoie à la carte ce qui est calculé ; <paramref name="all"/> : attend le reste.</summary>
    public void Send(bool all) => _queue.Send(all);

    /// <summary>À appeler dans chaque passe qui dessine avec les matériaux : la route vide les registres après chaque passe.</summary>
    public void Bind(ICommandList commands)
    {
        // Rien à faire ici quand la scène a fini son chargement. Un module chargé seul n'a personne pour finir le sien.
        _queue.Send(all: true);
        for (var i = 0; i < _textures.Length; i++)
        {
            commands.SetTexture(FirstSlot + i, _textures[i]);
        }
    }

    /// <summary>La scène s'en va : ce qui se calcule encore, si son chargement a échoué, s'arrête avant de libérer quoi que ce soit.</summary>
    public void Stop() => _queue.Dispose();

    /// <summary>Le dernier module à partir libère les textures.</summary>
    public void Dispose()
    {
        _users--;
        if (_users == 0)
        {
            Stop();
            foreach (var texture in _textures)
            {
                texture.Dispose();
            }
        }
    }

    private ITexture Bake(int width, int height, string name, Func<int, int, ParallelOptions, byte[]> pixels)
    {
        var texture = _device.CreateTexture(TextureDesc.Image(width, height, PixelFormat.Rgba8Unorm, name, 1 + int.Log2(Math.Max(width, height))));
        _queue.Add(loops =>
        {
            var levels = ImageAssets.MipChain(pixels(width, height, loops), width, height, ImageRole.Data, loops);
            return () =>
            {
                for (var i = 0; i < levels.Count; i++)
                {
                    _device.UploadTexture(texture, i, levels[i].Pixels, levels[i].Width * 4);
                }
            };
        });
        return texture;
    }
}

/// <summary>
/// Calculs d'un chargement, menés à côté du fil du rendu. Chacun rend l'envoi à la carte qui lui reste à faire : seul le fil du rendu a le droit de
/// lui parler, et il le fait quand il en a le temps. Au plus <c>together</c> calculs à la fois, ceux qui attendent leur envoi compris : même si le
/// rendu tarde, la mémoire reste bornée. Tout s'appelle sur le fil du rendu.
/// Ces calculs ont leurs propres fils, au dernier rang : ils prennent les cœurs que le chargement laisse, et jamais les fils que les boucles des
/// modules partagent. Ce rang ne va pas sans <see cref="VilleLoadRank"/>, qui les garde à égalité avec les autres programmes. Un calcul reçoit de
/// quoi garder ses propres boucles sur ces fils, et les arrêter si la scène est quittée.
/// </summary>
internal sealed class VilleLoadQueue : TaskScheduler, IDisposable
{
    /// <summary>Au-delà, ils ne font que ralentir le fil du rendu : mesuré sur un processeur à 24 cœurs logiques.</summary>
    private const int MaxThreads = 16;

    private readonly int _together;
    private readonly Queue<Func<ParallelOptions, Action>> _waiting = [];
    private readonly List<Task<Action>> _started = [];
    private readonly CancellationTokenSource _left = new();
    private readonly ParallelOptions _loops;
    private readonly Thread[] _threads;

    /// <summary>Ce que les fils ont à faire ; sert aussi de verrou.</summary>
    private readonly Queue<Task> _tasks = [];
    private bool _closed;

    public VilleLoadQueue(int together)
    {
        _together = together;
        _loops = new ParallelOptions { TaskScheduler = this, CancellationToken = _left.Token };
        _threads = new Thread[Math.Min(Environment.ProcessorCount, MaxThreads)];
        try
        {
            for (var i = 0; i < _threads.Length; i++)
            {
                // .NET attend ici qu'un fil neuf ait démarré : il ne passe au dernier rang qu'ensuite.
                _threads[i] = new Thread(Serve) { IsBackground = true, Name = "Ville : textures", Priority = ThreadPriority.AboveNormal };
                _threads[i].Start();
            }
        }
        catch
        {
            Close();
            throw;
        }
    }

    public override int MaximumConcurrencyLevel => _threads.Length;

    /// <summary>Faux une fois tous les fils partis.</summary>
    internal bool IsWorking => Array.Exists(_threads, thread => thread.IsAlive);

    /// <summary>Ajoute un calcul, et le lance s'il y a de la place.</summary>
    public void Add(Func<ParallelOptions, Action> work)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        _waiting.Enqueue(work);
        Launch();
    }

    /// <summary>
    /// Fait les envois prêts, et lance la suite ; <paramref name="all"/> : jusqu'au dernier, en attendant les calculs. L'erreur d'un calcul ressort
    /// ici, telle qu'il l'a donnée.
    /// </summary>
    public void Send(bool all)
    {
        while (_started.Count > 0)
        {
            var ready = _started.FindIndex(work => work.IsCompleted);
            if (ready < 0)
            {
                if (!all)
                {
                    return;
                }

                Hurry();
                ready = Task.WaitAny([.. _started]);
            }

            _started[ready].GetAwaiter().GetResult()();
            _started.RemoveAt(ready);
            Launch();
        }

        if (all && !_closed)
        {
            Close();
        }
    }

    /// <summary>Une scène quittée en route : ce qui n'est pas commencé est oublié, ce qui calcule s'arrête. Au retour, plus rien ne tourne.</summary>
    public void Dispose()
    {
        if (_left.IsCancellationRequested)
        {
            return;
        }

        _waiting.Clear();
        _left.Cancel();
        if (_started.Count > 0)
        {
            Hurry();
            Task ended = Task.WhenAll(_started);
            ended.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
            _started.Clear();
        }

        Close();
        _left.Dispose();
    }

    protected override void QueueTask(Task task)
    {
        lock (_tasks)
        {
            _tasks.Enqueue(task);
            Monitor.Pulse(_tasks);
        }
    }

    /// <summary>Un de nos fils qui attend une boucle la fait lui-même : ils peuvent tous attendre à la fois sans se bloquer.</summary>
    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) =>
        Array.IndexOf(_threads, Thread.CurrentThread) >= 0 && TryExecuteTask(task);

    protected override IEnumerable<Task> GetScheduledTasks()
    {
        lock (_tasks)
        {
            return [.. _tasks];
        }
    }

    /// <summary>
    /// Le rendu n'a plus qu'à attendre : les calculs reprennent le rang de tout le monde, sinon un autre programme passerait devant. Seulement tant
    /// qu'il reste un calcul : les fils sont alors encore là.
    /// </summary>
    private void Hurry()
    {
        foreach (var thread in _threads)
        {
            thread.Priority = ThreadPriority.Normal;
        }
    }

    private void Close()
    {
        lock (_tasks)
        {
            _closed = true;
            Monitor.PulseAll(_tasks);
        }
    }

    private void Serve()
    {
        Thread.CurrentThread.Priority = ThreadPriority.Lowest;
        while (true)
        {
            Task task;
            lock (_tasks)
            {
                while (_tasks.Count == 0)
                {
                    if (_closed)
                    {
                        return;
                    }

                    Monitor.Wait(_tasks);
                }

                task = _tasks.Dequeue();
            }

            TryExecuteTask(task);
        }
    }

    private void Launch()
    {
        while (_waiting.Count > 0 && _started.Count < _together)
        {
            var work = _waiting.Dequeue();
            _started.Add(Task.Factory.StartNew(() => work(_loops), _left.Token, TaskCreationOptions.None, this));
        }
    }
}
