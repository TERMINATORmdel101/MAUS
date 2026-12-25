using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Terre;

/// <summary>Dernier état publié par le processeur. Un exemplaire par tampon de l'échange : jamais lu pendant qu'il s'écrit.</summary>
internal sealed class TerreCpuFrame(int cells)
{
    /// <summary>Sans processeur : nuages immobiles, ni orages ni éclairs.</summary>
    public static readonly TerreCpuFrame Empty = new(0);

    /// <summary>Trois mots par case de la carte du vent (voir <see cref="TerreWeather.Publish"/>).</summary>
    public uint[] Cells { get; } = new uint[cells * TerreWeather.CellWords];

    /// <summary>Version de la carte contenue dans <see cref="Cells"/> ; -1 avant la première.</summary>
    public long FlowVersion { get; set; } = -1;

    /// <summary>Éclairs : deux float4 chacun (position et intensité ; rayon et teinte).</summary>
    public Vector4[] Flashes { get; } = new Vector4[TerreWeather.MaxFlashes * 2];

    public int FlashCount { get; set; }

    /// <summary>Pas simulé que l'état montre ; -1 avant le premier.</summary>
    public long Tick { get; set; } = -1;

    /// <summary>Instant de la carte du vent contenue dans <see cref="Cells"/> (s).</summary>
    public double FlowTime => TerreWeather.FlowTime(Tick);

    public bool HasFlow => FlowVersion >= 0 && Cells.Length > 0;
}

/// <summary>
/// Fil du processeur de la Terre : avance le vent, les orages et les éclairs au rythme du temps de la scène, sans jamais faire
/// attendre le rendu, qui reprend le dernier état par l'échange sans verrou de la ville (<see cref="VilleCpuExchange{T}"/>). Le
/// calcul à plusieurs fils passe par <see cref="VilleCpuPool"/> : tous les cœurs sauf deux. Pendant la mesure, un retard se
/// rattrape par paquets de pas, publiés un à un : repartir de zéro peut durer plus que le retard lui-même. Seule une capture, qui
/// attend son pas exact, saute d'un instant à l'autre.
/// </summary>
internal sealed class TerreCpuThread : IDisposable
{
    public const double WaitTimeoutSeconds = 20.0;

    /// <summary>Pas faits au plus entre deux publications : un retard se voit fondre au lieu de figer l'image.</summary>
    public const int MaxStepsAtOnce = 12;

    private const long MaxLagTicks = TerreWeather.TicksPerSecond;

    private readonly ITerreWeather _weather;
    private readonly bool _capture;
    private readonly VilleCpuLoad _load = new();
    private readonly VilleCpuPool _pool;
    private readonly VilleCpuExchange<TerreCpuFrame> _output;
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private long _inputBits;
    private volatile bool _stop;
    private volatile string? _failure;
    private bool _stopped;
    private long _units;
    private long _steps;
    private long _resets;
    private long _late;
    private bool _isLate;
    private long _behindMax;
    private long _flashesSeen;
    private double _publishMaxMs;
    private double _resetMaxMs;
    private long _startStamp;
    private long _endStamp;
    private ulong _checksum;
    private float _maxDrift;

    /// <param name="light">Mode léger : carte du vent réduite.</param>
    /// <param name="workers">Fils de calcul, celui-ci compris.</param>
    /// <param name="capture">Capture d'images : un saut en avant repart de zéro. Jamais pendant une mesure.</param>
    public TerreCpuThread(bool light, int workers, bool capture)
        : this(new TerreWeather(light), workers, capture)
    {
    }

    internal TerreCpuThread(ITerreWeather weather, int workers, bool capture)
    {
        _weather = weather;
        _capture = capture;
        var cells = _weather.Cells;
        _output = new VilleCpuExchange<TerreCpuFrame>(new(cells), new(cells), new(cells));
        _pool = new VilleCpuPool(workers, _load);
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "Terre : processeur",
            Priority = ThreadPriority.BelowNormal,
        };
    }

    public int GridWidth => _weather.Width;

    public int GridHeight => _weather.Height;

    public static long TickOf(double time) => (long)Math.Floor((time * TerreWeather.TicksPerSecond) + 1e-6);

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

    /// <summary>Le dernier état publié, sans attente : pendant la mesure.</summary>
    public TerreCpuFrame Acquire() => _output.Acquire(out _);

    /// <summary>Capture seulement : attend l'état du pas exact de <paramref name="time"/>, pour des images reproductibles.</summary>
    public TerreCpuFrame AcquireExact(double time)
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
                    Console.WriteLine("terre : image partie sans son pas exact, à recapturer");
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
        return string.Create(CultureInfo.InvariantCulture, $"terre : processeur, vent sur {_weather.Width} × {_weather.Height} cases, {_weather.VortexCount} tourbillons, {_weather.StormCount} orages, sur {_pool.Workers} fils, {_steps} pas ({_steps / seconds:0} par seconde, {TerreWeather.TicksPerSecond} visés), {_units / seconds / 1e6:0.0} millions de cases-tourbillons par seconde, {cpu:0.0} s de processeur, {_resets} sauts, retard au plus {_behindMax} pas, plus d'une seconde de retard {_late} fois, publication au plus {_publishMaxMs:0.0} ms, saut au plus {_resetMaxMs:0} ms, {_flashesSeen} éclairs publiés, nuages poussés de {_maxDrift:0} km au plus, contrôle {_checksum:X16}{(_failure is null ? string.Empty : ", panne : " + _failure)}");
    }

    public void Dispose() => Stop();

    private double InputTime => BitConverter.Int64BitsToDouble(Interlocked.Read(ref _inputBits));

    private void Run()
    {
        try
        {
            _weather.Prepare(_pool);
            var tick = long.MinValue;
            while (!_stop)
            {
                var target = TickOf(InputTime);
                if (tick == long.MinValue || target < tick || (_capture && target - tick > MaxLagTicks))
                {
                    var watch = Stopwatch.StartNew();
                    _units += _weather.Reset(target);
                    tick = target;
                    _resets++;
                    _resetMaxMs = Math.Max(_resetMaxMs, watch.Elapsed.TotalMilliseconds);
                    Publish(tick);
                    continue;
                }

                NoteBehind(target - tick);
                if (target > tick)
                {
                    var steps = Math.Min(target - tick, MaxStepsAtOnce);
                    for (var k = 0; k < steps && !_stop; k++)
                    {
                        _units += _weather.Advance(++tick);
                        _steps++;
                    }

                    Publish(tick);
                    continue;
                }

                _wake.WaitOne(4);
            }
        }
        catch (Exception ex)
        {
            // Quelle que soit la panne, le rendu continue avec le dernier état ; elle est dite dans le bilan.
            _failure = ex.Message;
        }
        finally
        {
            _checksum = _weather.Checksum();
            _maxDrift = _weather.MaxDisplacementKm();
            _endStamp = Stopwatch.GetTimestamp();
            _load.AddCpuTicks(VilleCpuClock.CurrentThreadTicks());
        }
    }

    // Retard le plus grand, et nombre de fois où il a dépassé une seconde (un long retard compte une fois).
    private void NoteBehind(long behind)
    {
        _behindMax = Math.Max(_behindMax, behind);
        var late = behind > MaxLagTicks;
        if (late && !_isLate)
        {
            _late++;
        }

        _isLate = late;
    }

    private void Publish(long tick)
    {
        var watch = Stopwatch.StartNew();
        var frame = _output.Writer;
        var repack = frame.FlowVersion != _weather.FlowVersion;
        _units += _weather.Publish(tick, repack ? frame.Cells : null, frame.Flashes, out var count);
        if (repack)
        {
            frame.FlowVersion = _weather.FlowVersion;
        }

        frame.FlashCount = count;
        frame.Tick = tick;
        _flashesSeen += count;
        _output.Publish();
        _publishMaxMs = Math.Max(_publishMaxMs, watch.Elapsed.TotalMilliseconds);
    }
}
