using System.Runtime.ExceptionServices;
using Maus.Core.Workshop;

namespace Maus.Bench.Gpu.D3D12;

/// <summary>
/// Crée des pipelines sur plusieurs fils pendant que la scène finit de se charger. La toute première fois sur un PC, le pilote traduit chaque
/// programme pendant sa création, plus d'une seconde pour les plus gros de la ville : l'un après l'autre, ils doublaient le chargement.
/// Les plus gros partent d'abord, sinon le dernier ferait attendre seul. Les fils s'arrêtent dès que plus rien n'attend : aucun ne vit pendant
/// une mesure.
/// </summary>
/// <typeparam name="T">Le pipeline du pilote ; un objet quelconque dans les essais, qui n'ont pas besoin de carte.</typeparam>
internal sealed class D3D12PipelineBuilds<T> : IDisposable
    where T : class, IDisposable
{
    /// <summary>
    /// Mémoire que le pilote prend pour traduire un octet de programme, au plus : 134 à 222 relevés avec un pilote NVIDIA (69 Mo pour les
    /// immeubles de la ville, 321 Mo pour ses six programmes de rayons à la fois).
    /// </summary>
    internal const int MemoryPerByte = 256;

    private const int MaxThreads = 16;

    private readonly object _lock = new();
    private readonly int _threads;
    private readonly long _memory;

    /// <summary>Ce qui attend un fil, du plus gros au plus petit.</summary>
    private readonly List<Build> _waiting = [];

    /// <summary>Tout ce qui a été demandé depuis le dernier <see cref="Finish"/>, dans l'ordre : la première erreur est celle qui serait sortie seule.</summary>
    private readonly List<Build> _asked = [];
    private int _running;
    private long _used;

    /// <param name="threads">Préparations en même temps, au plus.</param>
    /// <param name="memory">Mémoire qu'elles se partagent (octets). Seule, une préparation passe toujours, si grosse soit-elle.</param>
    public D3D12PipelineBuilds(int threads, long memory)
    {
        _threads = Math.Max(1, threads);
        _memory = memory;
    }

    /// <summary>D'après ce PC : tous les cœurs sauf celui du chargement, et un seizième de la mémoire que Windows peut encore donner.</summary>
    public static D3D12PipelineBuilds<T> ForThisPc()
    {
        var (threads, memory) = Limits(Environment.ProcessorCount, WindowsSensorSource.AvailableCommitBytes());
        return new D3D12PipelineBuilds<T>(threads, memory);
    }

    internal static (int Threads, long Memory) Limits(int processors, long? available) =>
        (Math.Clamp(processors - 1, 1, MaxThreads), (available ?? 0) / 16);

    /// <summary>Confie une création à un autre fil. Son résultat se demande à <see cref="Build.Result"/> ; sinon <see cref="Finish"/> l'attend.</summary>
    /// <param name="size">Taille du programme (octets).</param>
    /// <param name="create">Appelée une seule fois, sur n'importe quel fil.</param>
    public Build Start(int size, Func<T> create)
    {
        var build = new Build(this, size, create);
        lock (_lock)
        {
            _asked.Add(build);
            var smaller = _waiting.FindIndex(b => b.Memory < build.Memory);
            _waiting.Insert(smaller < 0 ? _waiting.Count : smaller, build);
            Hire();
        }

        return build;
    }

    /// <summary>Une création faite tout de suite, sur ce fil : son erreur sort d'ici.</summary>
    public Build Now(int size, Func<T> create)
    {
        var build = new Build(this, size, create);
        _ = build.Result;
        return build;
    }

    /// <summary>Attend que tout soit prêt, en y travaillant aussi. Rend la première erreur, dans l'ordre des demandes ; elle ne ressort pas la fois d'après.</summary>
    public ExceptionDispatchInfo? Finish()
    {
        while (true)
        {
            Build? build;
            lock (_lock)
            {
                while ((build = Take()) is null && _running > 0)
                {
                    Monitor.Wait(_lock);
                }

                if (build is null)
                {
                    var failure = _asked.Find(b => b.Failure is not null && !b.Released)?.Failure;
                    _asked.Clear();
                    return failure;
                }
            }

            Work(build);
        }
    }

    /// <summary>
    /// Renonce à ce qui attend encore et laisse finir ce qui est commencé. Une création abandonnée se fait quand même si quelqu'un demande son
    /// résultat.
    /// </summary>
    public void Stop()
    {
        lock (_lock)
        {
            _waiting.Clear();
            _asked.Clear();
            while (_running > 0)
            {
                Monitor.Wait(_lock);
            }
        }
    }

    /// <summary>À appeler avant de libérer la carte : un fil du pilote s'en sert encore tant qu'une création n'est pas finie.</summary>
    public void Dispose() => Stop();

    /// <summary>Sous le verrou : un fil de plus par création qui attend, dans les limites.</summary>
    private void Hire()
    {
        while (Take() is { } build)
        {
            try
            {
                // .NET attend ici qu'un fil neuf ait démarré. Il passe devant les autres jusque-là : la scène n'attend pas qu'un cœur se libère.
                new Thread(() => Begun(build)) { IsBackground = true, Name = "MAUS benchmark : pipelines", Priority = ThreadPriority.AboveNormal }.Start();
            }
            catch (OutOfMemoryException)
            {
                // Pas de place pour un fil de plus : un autre la prendra en finissant la sienne, ou celui qui attend tout.
                _running--;
                _used -= build.Memory;
                build.Running = false;
                _waiting.Insert(0, build);
                return;
            }
        }
    }

    private void Begun(Build build)
    {
        Thread.CurrentThread.Priority = ThreadPriority.Normal;
        Work(build);
    }

    /// <summary>Une création déjà prise, puis les suivantes tant qu'il y en a.</summary>
    private void Work(Build build)
    {
        for (var next = build; next is not null;)
        {
            next = Create(next, more: true);
        }
    }

    /// <summary>Sous le verrou : retire de l'attente la plus grosse création qui tient dans les limites.</summary>
    private Build? Take()
    {
        var index = _running >= _threads ? -1 : _waiting.FindIndex(b => _running == 0 || _used + b.Memory <= _memory);
        if (index < 0)
        {
            return null;
        }

        var build = _waiting[index];
        _waiting.RemoveAt(index);
        Begin(build);
        return build;
    }

    private void Begin(Build build)
    {
        build.Running = true;
        _running++;
        _used += build.Memory;
    }

    /// <summary>Fait une création déjà comptée par <see cref="Begin"/> et réveille ceux qui l'attendent ; <paramref name="more"/> : prend la suivante.</summary>
    private Build? Create(Build build, bool more)
    {
        T? result = null;
        ExceptionDispatchInfo? failure = null;
        try
        {
            result = build.Create();
        }
        catch (Exception ex)
        {
            // Rien ne sort d'un fil auxiliaire : l'erreur repart, telle quelle, par celui qui attend le résultat.
            failure = ExceptionDispatchInfo.Capture(ex);
        }

        lock (_lock)
        {
            build.End(result, failure);
            _running--;
            _used -= build.Memory;
            var next = more ? Take() : null;
            Hire();
            Monitor.PulseAll(_lock);
            return next;
        }
    }

    private T Wait(Build build)
    {
        var mine = false;
        lock (_lock)
        {
            while (build.Running)
            {
                Monitor.Wait(_lock);
            }

            ObjectDisposedException.ThrowIf(build.Released, build);
            if (!build.IsDone)
            {
                _waiting.Remove(build);
                Begin(build);
                mine = true;
            }
        }

        if (mine)
        {
            Create(build, more: false);
        }

        build.Failure?.Throw();
        return build.Ready!;
    }

    /// <summary>Une création : en attente, en cours, puis finie (prête ou ratée). Son état ne change que sous le verrou de l'ensemble.</summary>
    internal sealed class Build(D3D12PipelineBuilds<T> owner, int size, Func<T> create)
    {
        private Func<T>? _create = create;
        private volatile T? _ready;

        public long Memory { get; } = (long)size * MemoryPerByte;

        public bool Running { get; set; }

        public bool Released { get; private set; }

        public ExceptionDispatchInfo? Failure { get; private set; }

        public bool IsDone => _create is null;

        public T? Ready => _ready;

        /// <summary>Le pipeline, attendu s'il le faut, ou son erreur. Une fois prêt, une simple lecture : le rendu l'appelle à chaque dessin.</summary>
        public T Result => _ready ?? owner.Wait(this);

        /// <summary>N'en a plus besoin : pas commencée, elle ne se fait pas ; en cours, son résultat est libéré dès qu'il arrive.</summary>
        /// <param name="retire">Reçoit un pipeline déjà prêt, que la carte lit peut-être encore.</param>
        public void Release(Action<T> retire)
        {
            lock (owner._lock)
            {
                if (Released)
                {
                    return;
                }

                Released = true;
                owner._waiting.Remove(this);
            }

            if (_ready is { } ready)
            {
                retire(ready);
            }
        }

        internal T Create() => _create!();

        internal void End(T? result, ExceptionDispatchInfo? failure)
        {
            _create = null;
            Running = false;
            Failure = failure;
            if (Released)
            {
                result?.Dispose();
            }
            else
            {
                _ready = result;
            }
        }
    }
}
