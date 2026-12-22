using System.Diagnostics;
using System.Globalization;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.TrouNoir;

/// <summary>Dernière grille publiée par le processeur. Un exemplaire par tampon de l'échange : jamais lu pendant qu'il s'écrit.</summary>
internal sealed class TrouNoirCpuFrame(int cells)
{
    /// <summary>Sans processeur : pas de grille, le disque garde sa seule turbulence calculée par la carte.</summary>
    public static readonly TrouNoirCpuFrame Empty = new(0);

    /// <summary>Deux mots par case de <see cref="TrouNoirGrid"/>.</summary>
    public uint[] Cells { get; } = new uint[cells * 2];

    /// <summary>Pas simulé que la grille montre ; -1 avant le premier.</summary>
    public long Tick { get; set; } = -1;

    public double SimulationTime => Tick / (double)TrouNoirDiskSim.TicksPerSecond;

    public bool HasGrid => Tick >= 0 && Cells.Length > 0;

    /// <summary>Numéro de publication : l'envoi à la carte ne se refait que pour une grille neuve.</summary>
    public long Sequence { get; set; }
}

/// <summary>
/// Fil du processeur du trou noir : avance la simulation du disque au rythme du temps de la scène, sans jamais faire attendre le rendu,
/// qui reprend la dernière grille par l'échange sans verrou de la ville (<see cref="VilleCpuExchange{T}"/>). Le calcul à plusieurs fils
/// passe par <see cref="VilleCpuPool"/> : tous les cœurs sauf deux. Au-delà d'une seconde de retard, la simulation saute au lieu de rattraper.
/// </summary>
internal sealed class TrouNoirCpuThread : IDisposable
{
    /// <summary>Attente au plus d'une capture pour son pas exact, et de l'arrêt.</summary>
    public const double WaitTimeoutSeconds = 20.0;

    private const long MaxLagTicks = TrouNoirDiskSim.TicksPerSecond;
    private const int MaxStepsAtOnce = 4;

    private readonly TrouNoirDiskSim _sim;
    private readonly VilleCpuLoad _load = new();
    private readonly VilleCpuPool _pool;
    private readonly VilleCpuExchange<TrouNoirCpuFrame> _output;
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private long _inputBits;
    private volatile bool _stop;
    private volatile string? _failure;
    private bool _stopped;
    private long _sequence;
    private long _units;
    private long _steps;
    private long _resets;
    private long _behindMax;
    private long _late;
    private double _publishMaxMs;
    private double _resetMaxMs;
    private long _startStamp;
    private long _endStamp;
    private ulong _checksum;
    private float _meanHeat;

    public TrouNoirCpuThread(bool light, int workers)
    {
        _sim = new TrouNoirDiskSim(light);
        var cells = _sim.Grid.Cells;
        _output = new VilleCpuExchange<TrouNoirCpuFrame>(new(cells), new(cells), new(cells));
        _pool = new VilleCpuPool(workers, _load);
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "Trou noir : processeur",
            Priority = ThreadPriority.BelowNormal,
        };
    }

    public TrouNoirGrid Grid => _sim.Grid;

    public int Particles => _sim.Count;

    /// <summary>Tous les cœurs logiques sauf deux, laissés au rendu et à Windows ; quatre au plus en mode léger.</summary>
    public static int DefaultWorkers(bool light) => VilleCpuThread.DefaultWorkers(light);

    public static long TickOf(double time) => (long)Math.Floor((time * TrouNoirDiskSim.TicksPerSecond) + 1e-6);

    public void Start()
    {
        _startStamp = Stopwatch.GetTimestamp();
        _thread.Start();
    }

    /// <summary>Temps de la scène de l'image en cours : sans verrou, le fil s'y règle.</summary>
    public void SetInput(double time)
    {
        Interlocked.Exchange(ref _inputBits, BitConverter.DoubleToInt64Bits(time));
        _wake.Set();
    }

    /// <summary>La dernière grille publiée, sans attente : pendant la mesure.</summary>
    public TrouNoirCpuFrame Acquire() => _output.Acquire(out _);

    /// <summary>Capture seulement : attend la grille du pas exact de <paramref name="time"/>, pour des images reproductibles.</summary>
    public TrouNoirCpuFrame AcquireExact(double time)
    {
        var target = TickOf(time);
        var deadline = Stopwatch.GetTimestamp() + (long)(WaitTimeoutSeconds * Stopwatch.Frequency);
        while (true)
        {
            var frame = _output.Acquire(out _);
            if (frame.Tick == target || !_thread.IsAlive || Stopwatch.GetTimestamp() > deadline)
            {
                if (frame.Tick != target)
                {
                    Console.WriteLine("trounoir : image partie sans son pas exact, à recapturer");
                }

                return frame;
            }

            Thread.Sleep(1);
        }
    }

    /// <summary>Arrête le fil et rend son bilan, à part de la mesure de la carte.</summary>
    public string Stop()
    {
        if (!_stopped)
        {
            _stopped = true;
            _stop = true;
            _wake.Set();
            if (_thread.IsAlive && !_thread.Join(TimeSpan.FromSeconds(WaitTimeoutSeconds)))
            {
                _failure ??= "le fil ne s'est pas arrêté à temps";
            }

            _pool.Dispose();
            _wake.Dispose();
        }

        var seconds = Math.Max((_endStamp - _startStamp) / (double)Stopwatch.Frequency, 1e-6);
        var cpu = _load.Report().CpuSeconds;
        return string.Create(CultureInfo.InvariantCulture, $"trounoir : processeur, {_sim.Count} particules du disque sur {_pool.Workers} fils, {_steps} pas ({_steps / seconds:0} par seconde, {TrouNoirDiskSim.TicksPerSecond} visés), {_units / seconds / 1e6:0.0} millions de particules-pas par seconde, {cpu:0.0} s de processeur, {_resets} sauts, retard au plus {_behindMax} pas, {_late} sauts faute d'avoir suivi, publication au plus {_publishMaxMs:0.0} ms, saut au plus {_resetMaxMs:0} ms, chauffage moyen {_meanHeat:0.00}, contrôle {_checksum:X16}{(_failure is null ? string.Empty : ", panne : " + _failure)}");
    }

    public void Dispose() => Stop();

    private double InputTime => BitConverter.Int64BitsToDouble(Interlocked.Read(ref _inputBits));

    private void Run()
    {
        try
        {
            _sim.Prepare(_pool);
            var tick = long.MinValue;
            while (!_stop)
            {
                var target = TickOf(InputTime);
                if (tick == long.MinValue || target < tick || target - tick > MaxLagTicks)
                {
                    if (tick != long.MinValue && target > tick)
                    {
                        _late++;
                    }

                    var watch = Stopwatch.StartNew();
                    _units += _sim.Reset(target);
                    tick = target;
                    _resets++;
                    _resetMaxMs = Math.Max(_resetMaxMs, watch.Elapsed.TotalMilliseconds);
                    Publish(tick);
                    continue;
                }

                if (target > tick)
                {
                    var steps = Math.Min(target - tick, MaxStepsAtOnce);
                    for (var k = 0; k < steps && !_stop; k++)
                    {
                        _units += _sim.Advance(++tick);
                        _steps++;
                    }

                    _behindMax = Math.Max(_behindMax, TickOf(InputTime) - tick);
                    Publish(tick);
                    continue;
                }

                _wake.WaitOne(4);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or OutOfMemoryException or TimeoutException)
        {
            // Le rendu continue avec la dernière grille ; la panne est dite dans le bilan.
            _failure = ex.Message;
        }
        finally
        {
            _checksum = _sim.Checksum();
            _meanHeat = _sim.MeanHeat();
            _endStamp = Stopwatch.GetTimestamp();
            _load.AddCpuTicks(VilleCpuClock.CurrentThreadTicks());
        }
    }

    private void Publish(long tick)
    {
        var watch = Stopwatch.StartNew();
        var frame = _output.Writer;
        _units += _sim.Publish(frame.Cells);
        frame.Tick = tick;
        frame.Sequence = ++_sequence;
        _output.Publish();
        _publishMaxMs = Math.Max(_publishMaxMs, watch.Elapsed.TotalMilliseconds);
    }
}
