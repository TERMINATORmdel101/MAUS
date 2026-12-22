using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Desert;

/// <summary>
/// Fil du processeur du désert : tourne à part, sans s'arrêter (priorité abaissée), publie ses résultats par échange de trois tampons.
/// Le rendu ne l'attend jamais pendant la mesure (<see cref="SetInput"/> et <see cref="Acquire"/> sans verrou). Même logique que
/// <see cref="VilleCpuThread"/>, dont il reprend le calcul à plusieurs fils (<see cref="VilleCpuPool"/>), l'échange
/// (<see cref="VilleCpuExchange{T}"/>) et le bilan (<see cref="VilleCpuLoad"/>) ; il n'a pas de charge de mesure : tout son calcul sert l'image.
/// Une version commune aux deux scènes (type du résultat en paramètre) est à faire à la mise en commun : voir PLAN.md.
/// </summary>
internal sealed class DesertCpuThread : IDisposable
{
    public const int TicksPerSecond = DesertSand.TicksPerSecond;

    /// <summary>Au-delà de cet écart avec le temps de la scène, la simulation saute au lieu de rattraper.</summary>
    public const double MaxLag = 1.0;

    public const double WaitTimeoutSeconds = 20.0;

    private const double StepLimitSeconds = 5.0;
    private const double PrepareLimitSeconds = 60.0;
    private const int MaxStepsAtOnce = 6;
    private const long MaxLagTicks = (long)(MaxLag * TicksPerSecond);
    private const int StopWaitMilliseconds = 10_000;

    private readonly DesertSand _sand = new();
    private readonly bool _light;
    private readonly VilleCpuLoad _load = new();
    private readonly VilleCpuPool _pool;
    private readonly VilleCpuExchange<DesertCpuFrame> _output = new(new(), new(), new());
    private readonly VilleCpuExchange<Input> _input = new(new(), new(), new());
    private readonly Thread _thread;
    private volatile bool _stop;
    private bool _stopped;
    private bool _started;
    private long _sequence;

    public DesertCpuThread(int workers, bool light)
    {
        _light = light;
        _pool = new VilleCpuPool(workers, _load);
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "Désert : processeur",
            Priority = ThreadPriority.BelowNormal,
        };
    }

    /// <summary>Grains simulés (connus après le premier résultat).</summary>
    public int Grains => _sand.Grains;

    public static long TickOf(double time) => (long)Math.Floor((time * TicksPerSecond) + 1e-6);

    public int ExactMisses { get; private set; }

    public void Start()
    {
        _load.Begin(_pool.Workers);
        _started = true;
        _thread.Start();
    }

    public void SetInput(double time, Vector3 camera)
    {
        var input = _input.Writer;
        input.Time = time;
        input.Camera = camera;
        _input.Publish();
    }

    public DesertCpuFrame Acquire()
    {
        var start = Stopwatch.GetTimestamp();
        var frame = _output.Acquire(out var isNew);
        _load.NoteAcquire(isNew, Stopwatch.GetTimestamp() - start);
        return frame;
    }

    /// <summary>Attente permise au chargement et après un saut du temps, jamais pendant la mesure ; bornée, notée dans le bilan.</summary>
    public DesertCpuFrame AcquireAfterJump(double time)
    {
        var frame = Wait(candidate => candidate.HasFields && Math.Abs(candidate.SimulationTime - time) <= MaxLag);
        if (!frame.HasFields || Math.Abs(frame.SimulationTime - time) > MaxLag)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"désert : pas de résultat du processeur à t = {time:0.###} s : voiles calculés par la carte seule"));
        }

        return frame;
    }

    /// <summary>Capture seulement : attend le résultat du pas exact de ce temps. Mêmes images d'un lancement à l'autre.</summary>
    public DesertCpuFrame AcquireExact(double time)
    {
        var tick = TickOf(time);
        var frame = Wait(candidate => candidate.HasFields && candidate.SimulationTick == tick);
        if (!frame.HasFields || frame.SimulationTick != tick)
        {
            ExactMisses++;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"désert : image à t = {time:0.###} s partie sans son pas exact (pas {frame.SimulationTick} au lieu de {tick}) : à recapturer, ne pas la juger"));
        }

        return frame;
    }

    public VilleCpuReport Stop()
    {
        if (!_stopped)
        {
            _stopped = true;
            _stop = true;
            _pool.Cancel();
            if (_started && !_thread.Join(StopWaitMilliseconds))
            {
                _load.NoteFailure("le travail ne s'arrête pas");
                _load.End();
                return _load.Report();
            }

            _pool.Dispose();
            _load.End();
        }

        return _load.Report();
    }

    /// <summary>Bilan en une ligne : la charge est annoncée à part, jamais mêlée à la mesure de la carte.</summary>
    public string Describe(VilleCpuReport r) => string.Create(
        CultureInfo.InvariantCulture,
        $"désert : processeur à part, {Grains / 1e6:0.00} M grains et le vent, {r.UnitsPerSecond / 1e6:0.0} M unités/s ({r.Steps} pas de 1/{TicksPerSecond} s), retard au pire {r.BehindMaxSteps} pas, {r.Seconds:0.0} s, {r.CpuSeconds:0.0} s de processeur sur {r.Workers} fils ; {r.TimeJumps} sauts du temps, {r.LateSkips} retards, retour à l'état établi au pire {r.ResetMaxMilliseconds:0.0} ms ; rendu : {r.Acquired} reprises dont {r.AcquiredOld} sans neuf, au pire {r.AcquireMaxMicroseconds:0.0} µs ; attente en tout {r.JumpWaitTotalMilliseconds:0.0} ms sur {r.JumpWaits} attentes{(r.Failure is null ? string.Empty : " ; PANNE : " + r.Failure)}");

    public void Dispose() => Stop();

    private DesertCpuFrame Wait(Func<DesertCpuFrame, bool> ready)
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
            _sand.Prepare(_pool, _light);
            _pool.LimitSeconds = StepLimitSeconds;
            _load.BeginMeasure();
            Loop();
        }
        catch (OutOfMemoryException)
        {
            _load.NoteFailure("mémoire insuffisante : voiles calculés par la carte seule");
        }
        catch (Exception ex)
        {
            // Une panne du travail ne doit jamais faire tomber le rendu : elle part dans le bilan.
            _load.NoteFailure(ex.Message);
        }
        finally
        {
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
                var jumped = first || input.Time < lastTime || input.Time - lastTime > MaxLag;
                lastTime = input.Time;
                target = TickOf(input.Time);
                imposed = DesertCamera.IsOnPath(input.Camera, input.Time) ? null : input.Camera;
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
                Thread.Sleep(1);
            }
        }
    }

    private void ResetTo(long tick, Vector3? imposed)
    {
        var start = Stopwatch.GetTimestamp();
        _load.NoteSteps(_sand.Reset(tick, ViewAt(tick, imposed)), 0);
        _load.NoteReset(Stopwatch.GetTimestamp() - start);
        Publish(tick, imposed);
    }

    private long AdvanceTo(long tick, long last, Vector3? imposed)
    {
        var steps = last - tick;
        var units = 0L;
        while (tick < last && !_stop)
        {
            var start = Stopwatch.GetTimestamp();
            tick++;
            units += _sand.Advance(tick, ViewAt(tick, imposed));
            if (Stopwatch.GetElapsedTime(start).TotalSeconds > StepLimitSeconds)
            {
                throw new TimeoutException("un pas a dépassé sa durée maximale");
            }
        }

        _load.NoteSteps(units, steps);
        Publish(tick, imposed);
        return tick;
    }

    private void Publish(long tick, Vector3? imposed)
    {
        var output = _output.Writer;
        _load.NoteSteps(_sand.Publish(tick, ViewAt(tick, imposed), output), 0);
        output.SimulationTick = tick;
        output.SimulationTime = tick / (double)TicksPerSecond;
        output.Sequence = ++_sequence;
        _output.Publish();
    }

    private static VilleCpuView ViewAt(long tick, Vector3? imposed) => imposed is { } camera
        ? new VilleCpuView(camera, Vector3.UnitZ)
        : VilleCpuView.Of(DesertCamera.At(tick / (double)TicksPerSecond));

    /// <summary>Ce que le rendu donne au fil : le temps visé et la caméra.</summary>
    private sealed class Input
    {
        public double Time { get; set; }

        public Vector3 Camera { get; set; }
    }
}
