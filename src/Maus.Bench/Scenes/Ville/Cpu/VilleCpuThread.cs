using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>Ce que le travail sait de la caméra à un pas : sa place et sa direction. Ne vient que du temps, sauf caméra imposée (--camera).</summary>
internal readonly record struct VilleCpuView(Vector3 Position, Vector3 Forward)
{
    public static VilleCpuView Of(CameraPose pose) => new(pose.Position, pose.Target - pose.Position);

    /// <summary>Le point du sol à cette distance devant la caméra.</summary>
    public Vector3 Ahead(float distance)
    {
        var flat = new Vector3(Forward.X, 0f, Forward.Z);
        var length = flat.Length();
        return Position + ((length > 1e-3f ? flat / length : Vector3.UnitZ) * distance);
    }
}

/// <summary>
/// Le travail du processeur, tenu à l'écart du rendu, en trois parties séparées (voir PLAN.md, « Le processeur ») :
/// la partie fixe (<see cref="Advance"/>), identique sur tous les PC, qui nourrit le sol ; la charge de mesure (<see cref="Surplus"/>), vrai
/// calcul sans aucun effet sur l'image ; l'écriture du résultat (<see cref="Publish"/>), qui réécrit tout l'exemplaire. Mêmes pas donnent
/// même résultat, quel que soit le nombre de fils et le surplus intercalé.
/// </summary>
internal interface IVilleCpuWorkload
{
    /// <summary>Une fois, sur le fil du processeur : réserve tout, calcule l'état établi. Mode léger : partie fixe seule.</summary>
    void Prepare(VilleLayout layout, VilleCpuPool pool, bool light);

    /// <summary>Saut dans le temps : se ramène à l'état établi, justes aussitôt flaques et ondulations. Doit rester nettement sous la seconde.</summary>
    void Reset(long tick, VilleCpuView view);

    /// <summary>Un pas de 1/120 s, le numéro <paramref name="tick"/>. N'alloue rien. Ne lit jamais l'état du surplus.</summary>
    /// <returns>Unités de travail faites (nombre comparable d'un PC à l'autre).</returns>
    long Advance(long tick, VilleCpuView view);

    /// <summary>Une tranche de charge de mesure, courte : le fil relit le temps entre deux. N'alloue rien. Ne touche rien de ce que lisent les deux autres.</summary>
    /// <returns>Unités de travail faites ; 0 s'il n'y a pas de surplus (mode léger).</returns>
    long Surplus();

    /// <summary>Total de contrôle du surplus : prouve le calcul, et dépend seulement du nombre de tranches faites.</summary>
    ulong SurplusChecksum { get; }

    /// <summary>Réécrit tout <paramref name="output"/> d'après l'état du pas <paramref name="tick"/>. N'alloue rien.</summary>
    /// <returns>Unités de travail faites.</returns>
    long Publish(long tick, VilleCpuFrame output);
}

/// <summary>
/// Fil du processeur : tourne à part et sans s'arrêter (priorité abaissée), publie ses résultats par échange de tampons.
/// Le rendu ne l'attend jamais pendant la mesure : ses deux seuls appels, <see cref="SetInput"/> et <see cref="Acquire"/>, se font sans
/// verrou. Une panne du travail est notée dans le bilan ; le rendu continue avec le dernier résultat.
/// </summary>
internal sealed class VilleCpuThread : IDisposable
{
    public const int TicksPerSecond = 120;
    public const float FixedStep = 1f / TicksPerSecond;

    /// <summary>Au-delà de cet écart avec le temps de la scène, la simulation saute au lieu de rattraper.</summary>
    public const double MaxLag = 1.0;

    /// <summary>Attente au plus, au chargement et après un saut du temps : une panne du travail ne doit pas figer la scène.</summary>
    public const double WaitTimeoutSeconds = 20.0;

    /// <summary>Durée au plus d'un pas : au-delà, le travail est noté en panne et le rendu garde le dernier résultat.</summary>
    public const double DefaultStepLimitSeconds = 5.0;

    /// <summary>Durée visée d'une tranche de surplus : un pas. Le pas fixe attend la fin de la tranche ; au-delà, le bilan le compte.</summary>
    public const double SurplusSliceTargetMilliseconds = 1000.0 / TicksPerSecond;

    /// <summary>Durée au plus d'une tranche : au-delà, la charge de mesure s'arrête et la partie fixe continue, le sol ne doit pas en souffrir.</summary>
    public const double SurplusSliceLimitSeconds = MaxLag;

    private const int MaxStepsAtOnce = 8;
    private const long MaxLagTicks = (long)(MaxLag * TicksPerSecond);
    private const double PrepareLimitSeconds = 60.0;
    private const int StopWaitMilliseconds = 10_000;

    private readonly IVilleCpuWorkload _workload;
    private readonly VilleLayout _layout;
    private readonly bool _light;
    private readonly double _stepLimitSeconds;
    private readonly bool _surplus;
    private readonly VilleCpuLoad _load = new();
    private readonly VilleCpuPool _pool;
    private readonly VilleCpuExchange<VilleCpuFrame> _output = new(new(), new(), new());
    private readonly VilleCpuExchange<VilleCpuInput> _input = new(new(), new(), new());
    private readonly Thread _thread;
    private volatile bool _stop;
    private bool _stopped;
    private bool _started;
    private bool _surplusStopped;
    private long _sequence;
    private ulong _surplusChecksum;

    /// <param name="workload">Le travail.</param>
    /// <param name="layout">Le plan de la ville.</param>
    /// <param name="workers">Fils de calcul.</param>
    /// <param name="light">Mode léger.</param>
    /// <param name="stepLimitSeconds">Durée au plus d'un pas.</param>
    /// <param name="surplus">Faux : la partie fixe seule, sans charge de mesure (essai MAUS_VILLE_SANS=charge). L'image n'en dépend pas.</param>
    public VilleCpuThread(IVilleCpuWorkload workload, VilleLayout layout, int workers, bool light = false, double stepLimitSeconds = DefaultStepLimitSeconds, bool surplus = true)
    {
        _workload = workload;
        _layout = layout;
        _light = light;
        _stepLimitSeconds = stepLimitSeconds;
        _surplus = surplus;
        _pool = new VilleCpuPool(workers, _load);
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "Ville : processeur",
            Priority = ThreadPriority.BelowNormal,
        };
    }

    /// <summary>Faux une fois le travail fini, ou tombé en panne.</summary>
    public bool IsWorking => _thread.IsAlive;

    /// <summary>Tous les cœurs logiques sauf deux, laissés au rendu et à Windows.</summary>
    public static int DefaultWorkers(bool light) => Math.Clamp(Environment.ProcessorCount - 2, 1, light ? 4 : 64);

    /// <summary>Numéro du pas à un temps donné.</summary>
    public static long TickOf(double time) => (long)Math.Floor((time * TicksPerSecond) + 1e-6);

    /// <summary>Images de capture parties sans le résultat de leur pas exact : à recapturer, jamais à juger.</summary>
    public int ExactMisses { get; private set; }

    public void Start()
    {
        _load.Begin(_pool.Workers);
        _started = true;
        _thread.Start();
    }

    /// <summary>Appelé par le rendu à chaque image : le temps visé et la caméra. Sans attente.</summary>
    public void SetInput(double time, Vector3 camera)
    {
        var input = _input.Writer;
        input.Time = time;
        input.Camera = camera;
        _input.Publish();
    }

    /// <summary>Appelé par le rendu à chaque image : le dernier résultat complet. Sans attente ; sa durée est notée dans le bilan.</summary>
    public VilleCpuFrame Acquire()
    {
        var start = Stopwatch.GetTimestamp();
        var frame = _output.Acquire(out var isNew);
        _load.NoteAcquire(isNew, Stopwatch.GetTimestamp() - start);
        return frame;
    }

    /// <summary>
    /// Attente permise au chargement et quand le temps de la scène vient de sauter : jamais pendant la mesure, où le temps est continu.
    /// Sans elle, une capture rapide montrerait les flaques d'un autre instant, ou le repli. Bornée, et notée à part dans le bilan.
    /// </summary>
    public VilleCpuFrame AcquireAfterJump(double time)
    {
        var frame = Wait(candidate => IsNear(candidate, time));
        if (!IsNear(frame, time))
        {
            var cause = _thread.IsAlive ? "attente dépassée" : "fil du processeur arrêté";
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"ville : pas de résultat du processeur à t = {time:0.###} s ({cause}) : le sol reste sur le dernier résultat ou sur son repli"));
        }

        return frame;
    }

    /// <summary>Capture seulement : attend le résultat du pas exact de ce temps. Mêmes images d'un lancement à l'autre.</summary>
    public VilleCpuFrame AcquireExact(double time)
    {
        var tick = TickOf(time);
        var frame = Wait(candidate => candidate.HasFields && candidate.SimulationTick == tick);
        if (!frame.HasFields || frame.SimulationTick != tick)
        {
            ExactMisses++;
            var cause = _thread.IsAlive ? "attente dépassée" : "fil du processeur arrêté";
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"ville : image à t = {time:0.###} s partie sans son pas exact (pas {frame.SimulationTick} au lieu de {tick}, {cause}) : à recapturer, ne pas la juger"));
        }

        return frame;
    }

    /// <summary>Arrête le fil (une seule fois) et rend le bilan de sa charge.</summary>
    public VilleCpuReport Stop()
    {
        if (!_stopped)
        {
            _stopped = true;
            _stop = true;
            _pool.Cancel();
            if (_started && !_thread.Join(StopWaitMilliseconds))
            {
                // Un calcul qui ne rend pas la main : ses fils sont en arrière-plan et partiront avec le processus.
                _load.NoteFailure("le travail ne s'arrête pas");
                _load.End();
                return _load.Report();
            }

            _pool.Dispose();
            _load.End();
        }

        return _load.Report();
    }

    public void Dispose() => Stop();

    private static bool IsNear(VilleCpuFrame frame, double time) => frame.HasFields && Math.Abs(frame.SimulationTime - time) <= MaxLag;

    private VilleCpuFrame Wait(Func<VilleCpuFrame, bool> ready)
    {
        var start = Stopwatch.GetTimestamp();
        var spin = default(SpinWait);
        while (true)
        {
            var frame = _output.Acquire(out _);
            if (ready(frame) || !_thread.IsAlive || Stopwatch.GetElapsedTime(start).TotalSeconds > WaitTimeoutSeconds)
            {
                _load.NoteJumpWait(Stopwatch.GetTimestamp() - start);
                return frame;
            }

            spin.SpinOnce();
        }
    }

    private void Run()
    {
        try
        {
            _pool.LimitSeconds = PrepareLimitSeconds;
            _workload.Prepare(_layout, _pool, _light);
            _surplusChecksum = _workload.SurplusChecksum;
            _pool.LimitSeconds = _stepLimitSeconds;
            _load.BeginMeasure();
            Loop();
        }
        catch (OutOfMemoryException)
        {
            _load.NoteFailure("mémoire insuffisante : le sol reste sur son repli");
        }
        catch (Exception ex)
        {
            // Une panne du travail ne doit jamais faire tomber le rendu : elle part dans le bilan.
            _load.NoteFailure(ex.Message);
        }
        finally
        {
            _load.NoteSurplusChecksum(_surplusChecksum);
            _load.AddCpuTicks(VilleCpuClock.CurrentThreadTicks());
        }
    }

    private void Loop()
    {
        var tick = 0L;
        var target = 0L;
        var lastTime = double.NaN;
        Vector3? imposed = null;
        while (!_stop)
        {
            var input = _input.Acquire(out var isNew);
            if (isNew)
            {
                var first = double.IsNaN(lastTime);

                // Un vrai saut : la scène a changé d'instant (première image, plan de capture). Il ne dit rien de la vitesse du processeur.
                var jumped = first || input.Time < lastTime || input.Time - lastTime > MaxLag;
                lastTime = input.Time;
                target = TickOf(input.Time);
                imposed = VilleCamera.IsOnPath(input.Camera, input.Time) ? null : input.Camera;
                if (jumped)
                {
                    _load.NoteJump(!first);
                    tick = target;
                    ResetTo(tick, imposed);
                    continue;
                }
            }

            if (double.IsNaN(lastTime))
            {
                Thread.Sleep(1);
                continue;
            }

            var behind = target - tick;
            _load.NoteBehind(behind);
            if (behind > MaxLagTicks)
            {
                // Le processeur n'a pas suivi : autre chose qu'un saut, compté à part, car c'est lui qu'on annonce trop lent.
                _load.NoteLate();
                tick = target;
                ResetTo(tick, imposed);
            }
            else if (behind > 0)
            {
                tick = AdvanceTo(tick, tick + Math.Min(behind, MaxStepsAtOnce), imposed);
            }
            else
            {
                if (SurplusSlice() == 0)
                {
                    Thread.Sleep(1);
                }
            }
        }
    }

    /// <summary>
    /// Une tranche de charge de mesure. Une tranche coupée par l'arrêt n'est ni comptée ni reprise dans le total de contrôle : le total du
    /// bilan reste celui des tranches comptées, et n'importe qui peut le rejouer.
    /// </summary>
    private long SurplusSlice()
    {
        if (!_surplus || _surplusStopped)
        {
            return 0;
        }

        var start = Stopwatch.GetTimestamp();
        var units = _workload.Surplus();
        var ticks = Stopwatch.GetTimestamp() - start;
        if (_pool.IsCanceled)
        {
            return 0;
        }

        _surplusChecksum = _workload.SurplusChecksum;
        _load.NoteSurplus(units, ticks);
        if (ticks / (double)Stopwatch.Frequency > SurplusSliceLimitSeconds)
        {
            _surplusStopped = true;
            _load.NoteSurplusStopped();
        }

        return units;
    }

    private void ResetTo(long tick, Vector3? imposed)
    {
        var start = Stopwatch.GetTimestamp();
        _workload.Reset(tick, ViewAt(tick, imposed));
        _load.NoteReset(Stopwatch.GetTimestamp() - start);
        Publish(tick);
    }

    /// <summary>Avance pas par pas jusqu'à <paramref name="last"/>, publie une fois ; un résultat n'existe que si le pas a avancé ou après un saut.</summary>
    private long AdvanceTo(long tick, long last, Vector3? imposed)
    {
        var steps = last - tick;
        var units = 0L;
        while (tick < last && !_stop)
        {
            var start = Stopwatch.GetTimestamp();
            tick++;
            units += _workload.Advance(tick, ViewAt(tick, imposed));
            if (Stopwatch.GetElapsedTime(start).TotalSeconds > _stepLimitSeconds)
            {
                throw new TimeoutException("un pas a dépassé sa durée maximale");
            }
        }

        _load.NoteSteps(units, steps);
        Publish(tick);
        return tick;
    }

    private void Publish(long tick)
    {
        var output = _output.Writer;
        _load.NoteSteps(_workload.Publish(tick, output), 0);
        output.SimulationTick = tick;
        output.SimulationTime = tick / (double)TicksPerSecond;
        output.Sequence = ++_sequence;
        _output.Publish();
    }

    private static VilleCpuView ViewAt(long tick, Vector3? imposed) => imposed is { } camera
        ? new VilleCpuView(camera, Vector3.UnitZ)
        : VilleCpuView.Of(VilleCamera.At(tick / (double)TicksPerSecond));
}

/// <summary>
/// Aide au calcul à plusieurs fils, sans allocation par appel. Le fil appelant participe. Les lignes de travail sont prises une
/// à une : un cœur rapide en fait plus qu'un cœur lent.
/// </summary>
internal sealed class VilleCpuPool : IDisposable
{
    private readonly VilleCpuLoad _load;
    private readonly Thread[] _helpers;
    private readonly Barrier? _start;
    private readonly Barrier? _done;
    private Action<int>? _body;
    private int _items;
    private int _next;
    private long _deadline;
    private volatile bool _stop;
    private volatile bool _cancel;
    private volatile Exception? _failure;

    public VilleCpuPool(int workers, VilleCpuLoad load)
    {
        _load = load;
        Workers = Math.Max(1, workers);
        _helpers = new Thread[Workers - 1];
        if (Workers == 1)
        {
            return;
        }

        _start = new Barrier(Workers);
        _done = new Barrier(Workers);
        for (var i = 0; i < _helpers.Length; i++)
        {
            _helpers[i] = new Thread(Helper)
            {
                IsBackground = true,
                Name = "Ville : processeur " + (i + 1),
                Priority = ThreadPriority.BelowNormal,
            };
            _helpers[i].Start();
        }
    }

    /// <summary>Nombre de fils de calcul, appelant compris.</summary>
    public int Workers { get; }

    /// <summary>Durée au plus d'un appel à <see cref="Run"/> : au-delà, il s'arrête entre deux lignes et le travail est noté en panne.</summary>
    public double LimitSeconds { get; set; } = VilleCpuThread.DefaultStepLimitSeconds;

    /// <summary>Vrai dès que l'arrêt est demandé : un calcul rendu depuis peut avoir abandonné des lignes.</summary>
    public bool IsCanceled => _cancel;

    /// <summary>Appelle <paramref name="body"/> pour chaque numéro de 0 à <paramref name="items"/> - 1, et attend la fin de tous.</summary>
    /// <param name="items">Nombre de lignes.</param>
    /// <param name="body">Délégué gardé par l'appelant d'un pas à l'autre (rien à allouer).</param>
    public void Run(int items, Action<int> body)
    {
        _body = body;
        _items = items;
        _next = -1;
        _deadline = Stopwatch.GetTimestamp() + (long)(LimitSeconds * Stopwatch.Frequency);
        if (_start is null)
        {
            Work();
        }
        else
        {
            _start.SignalAndWait();
            Work();
            _done!.SignalAndWait();
        }

        if (_failure is { } failure)
        {
            throw new InvalidOperationException("Panne du travail du processeur : " + failure.Message, failure);
        }
    }

    /// <summary>L'arrêt est demandé : les lignes en attente sont abandonnées, chaque fil rend la main après celle qu'il calcule.</summary>
    public void Cancel() => _cancel = true;

    public void Dispose()
    {
        _stop = true;
        if (_start is not null)
        {
            _start.SignalAndWait();
            foreach (var helper in _helpers)
            {
                helper.Join();
            }

            _start.Dispose();
            _done!.Dispose();
        }
    }

    private void Work()
    {
        try
        {
            var body = _body!;
            for (var i = Interlocked.Increment(ref _next); i < _items && !_cancel; i = Interlocked.Increment(ref _next))
            {
                body(i);
                if (Stopwatch.GetTimestamp() > _deadline)
                {
                    throw new TimeoutException("un calcul a dépassé sa durée maximale");
                }
            }
        }
        catch (Exception ex)
        {
            // Rien ne doit sortir d'un fil auxiliaire : la panne, même de mémoire, repart par l'appelant.
            _failure = ex;
        }
    }

    private void Helper()
    {
        while (true)
        {
            _start!.SignalAndWait();
            if (_stop)
            {
                break;
            }

            Work();
            _done!.SignalAndWait();
        }

        _load.AddCpuTicks(VilleCpuClock.CurrentThreadTicks());
    }
}
