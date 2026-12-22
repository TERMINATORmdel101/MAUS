using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Gouttes;

/// <summary>Dernier état publié par le processeur. Un exemplaire par tampon de l'échange : jamais lu pendant qu'il s'écrit.</summary>
internal sealed class GouttesCpuFrame
{
    /// <summary>Impacts publiés au plus : ceux que la caméra peut voir, du plus récent au plus ancien.</summary>
    public const int MaxImpacts = 160;

    /// <summary>Impacts envoyés à la carte au plus pour une image : les plus proches de la caméra.</summary>
    public const int ShownImpacts = 24;

    /// <summary>Sans processeur : eau plate, vitre nue.</summary>
    public static readonly GouttesCpuFrame Empty = new(0);

    public GouttesCpuFrame(int waterSize)
    {
        Water = new uint[waterSize * waterSize / 2];
        if (waterSize > 0)
        {
            var glass = new GouttesGlass();
            Cells = new uint[glass.CellsU * glass.CellsV * GouttesGlass.Slots];
            Wipe = new uint[glass.WipeU * glass.WipeV];
        }
        else
        {
            Cells = new uint[1];
            Wipe = new uint[1];
        }
    }

    public uint[] Water { get; }

    public float MinHeight { get; set; }

    public float MaxHeight { get; set; }

    public Vector4[] Impacts { get; } = new Vector4[2 * MaxImpacts];

    public int ImpactCount { get; set; }

    public Vector4[] Drops { get; } = new Vector4[2 * GouttesGlass.MaxRecords];

    public int DropCount { get; set; }

    public uint[] Cells { get; }

    public uint[] Wipe { get; }

    /// <summary>Pas simulé que l'état montre ; -1 avant le premier.</summary>
    public long Tick { get; set; } = -1;

    public bool HasData => Tick >= 0 && Water.Length > 0;

    /// <summary>Numéro de publication : l'envoi à la carte ne se refait que pour un état neuf.</summary>
    public long Sequence { get; set; }
}

/// <summary>
/// Fil du processeur des gouttes : avance l'eau (équation des ondes, sur plusieurs fils par <see cref="VilleCpuPool"/>) et la vitre
/// (un fil) au rythme du temps de la scène, sans jamais faire attendre le rendu, qui reprend le dernier état par l'échange sans verrou de
/// la ville (<see cref="VilleCpuExchange{T}"/>). Au-delà d'une seconde de retard, la simulation saute (eau rejouée sur 0,4 s physique,
/// vitre depuis le début) au lieu de rattraper. Même conduite que le fil du trou noir.
/// </summary>
internal sealed class GouttesCpuThread : IDisposable
{
    public const double WaitTimeoutSeconds = 30.0;

    private const long MaxLagTicks = GouttesRain.TicksPerSecond;
    private const int MaxStepsAtOnce = 3;

    private readonly GouttesWater _water;
    private readonly GouttesGlass _glass = new();
    private readonly VilleCpuLoad _load = new();
    private readonly VilleCpuPool _pool;
    private readonly VilleCpuExchange<GouttesCpuFrame> _output;
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private readonly RainImpact[] _scratch = new RainImpact[8];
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
    private double _stepMaxMs;
    private long _startStamp;
    private long _endStamp;
    private ulong _checksum;
    private int _impactsMax;
    private float _lowest;
    private float _highest;

    public GouttesCpuThread(bool light, int workers)
    {
        _water = new GouttesWater(light);
        var size = _water.Size;
        _output = new VilleCpuExchange<GouttesCpuFrame>(new(size), new(size), new(size));
        _pool = new VilleCpuPool(workers, _load);
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "Gouttes : processeur",
            Priority = ThreadPriority.BelowNormal,
        };
    }

    public int WaterSize => _water.Size;

    public int Workers => _pool.Workers;

    /// <summary>Tous les cœurs logiques sauf deux, laissés au rendu et à Windows ; quatre au plus en mode léger.</summary>
    public static int DefaultWorkers(bool light) => VilleCpuThread.DefaultWorkers(light);

    public static long TickOf(double time) => (long)Math.Floor((time * GouttesRain.TicksPerSecond) + 1e-6);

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
    public GouttesCpuFrame Acquire() => _output.Acquire(out _);

    /// <summary>Capture seulement : attend l'état du pas exact de <paramref name="time"/>, pour des images reproductibles.</summary>
    public GouttesCpuFrame AcquireExact(double time)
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
                    Console.WriteLine("gouttes : image partie sans son pas exact, à recapturer");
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
        return string.Create(CultureInfo.InvariantCulture, $"gouttes : processeur, eau {_water.Size} × {_water.Size} sur {_pool.Workers} fils, {_steps} pas ({_steps / seconds:0} par seconde, {GouttesRain.TicksPerSecond} visés), {_units / seconds / 1e6:0} millions de cases par seconde, {cpu:0.0} s de processeur ({cpu / seconds:0.0} cœurs en moyenne), pas au plus {_stepMaxMs:0.0} ms, {_resets} sauts, retard au plus {_behindMax} pas, {_late} sauts faute d'avoir suivi, saut au plus {_resetMaxMs:0} ms, publication au plus {_publishMaxMs:0.0} ms, vitre {_glass.Count} gouttes dont {_glass.Sliding} qui glissent, {_glass.Merges} fusions, impacts montrés au plus {_impactsMax}, eau de {_lowest * 10f:0.00} à {_highest * 10f:0.00} mm, contrôle {_checksum:X16}{(_failure is null ? string.Empty : ", panne : " + _failure)}");
    }

    public void Dispose() => Stop();

    private double InputTime => BitConverter.Int64BitsToDouble(Interlocked.Read(ref _inputBits));

    private void Run()
    {
        try
        {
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
                    _units += _glass.Reset(target);
                    _units += _water.Reset(target, _pool);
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
                        var watch = Stopwatch.StartNew();
                        tick++;
                        _units += _glass.Advance(tick);
                        _units += _water.Advance(tick, _pool);
                        _steps++;
                        _stepMaxMs = Math.Max(_stepMaxMs, watch.Elapsed.TotalMilliseconds);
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
            // Le rendu continue avec le dernier état ; la panne est dite dans le bilan.
            _failure = ex.Message;
        }
        finally
        {
            _checksum = _water.Checksum() ^ _glass.Checksum();
            _endStamp = Stopwatch.GetTimestamp();
            _load.AddCpuTicks(VilleCpuClock.CurrentThreadTicks());
        }
    }

    private void Publish(long tick)
    {
        var watch = Stopwatch.StartNew();
        var frame = _output.Writer;
        _units += _water.Publish(frame.Water, _pool, out var min, out var max);
        frame.MinHeight = min;
        frame.MaxHeight = max;
        _lowest = Math.Min(_lowest, min);
        _highest = Math.Max(_highest, max);
        frame.DropCount = _glass.Publish(frame.Drops, frame.Cells, frame.Wipe);
        frame.ImpactCount = GatherImpacts(tick, frame.Impacts);
        _impactsMax = Math.Max(_impactsMax, frame.ImpactCount);
        frame.Tick = tick;
        frame.Sequence = ++_sequence;
        _output.Publish();
        _publishMaxMs = Math.Max(_publishMaxMs, watch.Elapsed.TotalMilliseconds);
    }

    /// <summary>Impacts encore vivants ou sur le point de tomber, et dans le champ (élargi) de la caméra à cet instant.</summary>
    private int GatherImpacts(long tick, Vector4[] output)
    {
        var now = GouttesRain.PhysicalTimeOf(tick);
        var scene = GouttesRain.SceneTimeOf(tick);
        var pose = GouttesCamera.At(scene);
        var forward = Vector3.Normalize(pose.Target - pose.Position);
        var tanY = MathF.Tan(pose.FovYDegrees * MathF.PI / 360f) * 1.25f;
        var tanX = tanY * 1.9f;
        var count = 0;
        for (var k = tick + GouttesRain.TicksPerSecond; k >= tick - GouttesWater.LookBack && count < GouttesCpuFrame.ShownImpacts; k--)
        {
            var n = GouttesRain.ImpactsOf(k, _scratch);
            for (var i = 0; i < n && count < GouttesCpuFrame.ShownImpacts; i++)
            {
                var impact = _scratch[i];
                // Vivant : en chute, ou tant que sa forme ou ses gouttelettes se voient.
                var age = now - impact.Time;
                var life = impact.OnPanel ? 0.0 : Math.Max(GouttesImpact.JetEnd, GouttesImpact.JetLanding(impact.Radius)) + 0.02;
                if (age < -0.045 || age > life)
                {
                    continue;
                }

                // Dans le champ, à une marge près (éclats, jet, chute) ; les reflets ne lisent que le lointain.
                var margin = (impact.Radius * 12f) + 1.5f;
                var centre = impact.Point + new Vector3(0f, 1f, 0f) - pose.Position;
                var z = Vector3.Dot(centre, forward);
                if (z > 22f)
                {
                    // Plus loin, un impact tient en quelques pixels flous : ses anneaux dans la grille suffisent.
                    continue;
                }

                var side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, forward));
                var up = Vector3.Cross(forward, side);
                if (z < -margin || MathF.Abs(Vector3.Dot(centre, side)) > (MathF.Max(z, 0f) * tanX) + margin || MathF.Abs(Vector3.Dot(centre, up)) > (MathF.Max(z, 0f) * tanY) + margin)
                {
                    continue;
                }

                output[2 * count] = new Vector4(impact.Point, (float)impact.Time);
                output[(2 * count) + 1] = new Vector4(impact.Radius, impact.OnPanel ? 1f : 0f, impact.Seed, impact.FallSpeed);
                count++;
            }
        }

        return count;
    }
}
