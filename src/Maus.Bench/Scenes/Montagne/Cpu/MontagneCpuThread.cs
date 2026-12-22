using System.Diagnostics;
using System.Numerics;

namespace Maus.Bench.Scenes.Montagne.Cpu;

/// <summary>
/// Fil du processeur de la montagne : fait avancer <see cref="MontagneAir"/> jusqu'au temps demandé par le rendu et publie le résultat
/// en triple tampon. Le rendu ne l'attend jamais pendant une mesure (il prend le dernier résultat) ; sous --capture seulement, il attend
/// le pas exact de l'image, pour des images reproductibles.
/// </summary>
internal sealed class MontagneCpuThread : IDisposable
{
    /// <summary>Retard au-delà duquel le fil rattrape à pas doublés (mesure seulement : la capture attend toujours le pas exact).</summary>
    public const double MaxLag = 1.0;

    private readonly MontagneAir _air;
    private readonly Action<MontagneAir, float> _advance;
    private readonly Thread _thread;
    private readonly object _gate = new();
    private readonly ManualResetEventSlim _wake = new(false);
    private Vector4[] _back = new Vector4[MontagneAir.Grid * MontagneAir.Grid];
    private Vector4[] _front = new Vector4[MontagneAir.Grid * MontagneAir.Grid];
    private Vector4[] _reading = new Vector4[MontagneAir.Grid * MontagneAir.Grid];
    private long _frontStep = -1;
    private long _readingStep = -1;
    private bool _fresh;
    private double _target;
    private bool _exact;
    private volatile bool _stop;
    private volatile string? _failure;
    private long _stepsDone;
    private long _ticksBusy;
    private long _publishes;
    private readonly Stopwatch _life = new();

    /// <param name="workers">Fils de calcul de l'air.</param>
    /// <param name="advance">Un pas de l'air ; remplacé dans les essais seulement.</param>
    public MontagneCpuThread(int workers, Action<MontagneAir, float>? advance = null)
    {
        _advance = advance ?? ((air, dt) => air.Advance(dt));
        _air = new MontagneAir(MontagneRelief.Instance, workers);
        Workers = workers;
        _thread = new Thread(Run) { IsBackground = true, Name = "MAUS montagne : air des vallées", Priority = ThreadPriority.BelowNormal };
    }

    public int Workers { get; }

    public void Start()
    {
        _life.Start();
        _thread.Start();
    }

    /// <summary>Temps de la scène que le rendu va dessiner ; <paramref name="exact"/> : la capture attendra ce pas précis.</summary>
    public void SetInput(double time, bool exact)
    {
        lock (_gate)
        {
            _target = Math.Max(0.0, time);
            _exact = exact;
        }

        _wake.Set();
    }

    /// <summary>Dernier résultat publié, sans attente ; nul tant que rien n'est prêt.</summary>
    public Vector4[]? Acquire(out double time)
    {
        lock (_gate)
        {
            if (_fresh)
            {
                (_reading, _front) = (_front, _reading);
                _readingStep = _frontStep;
                _fresh = false;
            }

            time = _readingStep * (double)MontagneAir.Step;
            return _readingStep < 0 ? null : _reading;
        }
    }

    /// <summary>Capture seulement : attend le pas de <paramref name="time"/> (au plus 60 s, et plus du tout si le fil est arrêté), puis le prend.</summary>
    public Vector4[]? AcquireExact(double time, out double published)
    {
        var step = StepOf(time);
        var limit = Stopwatch.StartNew();
        while (true)
        {
            // Lu avant le résultat : le dernier envoi d'un fil qui s'arrête n'est pas manqué.
            var last = !_thread.IsAlive || limit.Elapsed > TimeSpan.FromSeconds(60);
            lock (_gate)
            {
                if ((_fresh && _frontStep == step) || (!_fresh && _readingStep == step))
                {
                    break;
                }
            }

            if (last)
            {
                Console.WriteLine("montagne : image partie sans son pas exact, à recapturer");
                break;
            }

            Thread.Sleep(1);
        }

        return Acquire(out published);
    }

    public static long StepOf(double time) => (long)Math.Floor((time / MontagneAir.Step) + 1e-6);

    /// <summary>Arrête le fil et décrit sa charge (jamais mêlée à la mesure de la carte).</summary>
    public string Stop()
    {
        _stop = true;
        _wake.Set();
        _thread.Join(5000);
        var seconds = _life.Elapsed.TotalSeconds;
        var busy = TimeSpan.FromTicks(_ticksBusy).TotalSeconds;
        var cells = _stepsDone * (double)MontagneAir.Grid * MontagneAir.Grid;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"montagne : processeur, {_stepsDone} pas de l'air des vallées ({MontagneAir.Grid} × {MontagneAir.Grid} cases, {Workers} fils), {_publishes} envois, occupé {busy:0.0} s sur {seconds:0.0} s, {cells / Math.Max(busy, 1e-3) / 1e6:0} M cases/s, temps atteint {_air.Steps * MontagneAir.Step:0.00} s{(_failure is null ? string.Empty : ", panne : " + _failure)}");
    }

    private void Run()
    {
        try
        {
            Loop();
        }
        catch (Exception ex)
        {
            // Quelle que soit la panne, le rendu continue avec le dernier résultat ; elle est dite dans le bilan.
            _failure = ex.Message;
        }
    }

    private void Loop()
    {
        while (!_stop)
        {
            double target;
            bool exact;
            lock (_gate)
            {
                target = _target;
                exact = _exact;
            }

            var goal = StepOf(target);
            if (goal < _air.Steps)
            {
                // Retour en arrière (capture) : l'air repart du matin.
                _air.Reset();
            }

            if (_air.Steps < goal || _frontStep != _air.Steps)
            {
                var start = Stopwatch.GetTimestamp();
                var behind = (goal - _air.Steps) * (double)MontagneAir.Step;
                var batch = 0;
                while (_air.Steps < goal && batch < 8 && !_stop)
                {
                    // Pendant une mesure, un fil en retard rattrape à pas doublés (sans effet sur une capture, qui attend le pas exact).
                    var dt = !exact && behind > MaxLag && goal - _air.Steps >= 2 ? 2 : 1;
                    _advance(_air, MontagneAir.Step * dt);

                    _stepsDone += dt;
                    batch++;
                }

                if (!exact || _air.Steps == goal)
                {
                    _air.Publish(_back);
                    lock (_gate)
                    {
                        (_back, _front) = (_front, _back);
                        _frontStep = _air.Steps;
                        _fresh = true;
                    }

                    _publishes++;
                }

                _ticksBusy += Stopwatch.GetElapsedTime(start).Ticks;
                continue;
            }

            _wake.Wait(4);
            _wake.Reset();
        }
    }

    public void Dispose()
    {
        if (!_stop)
        {
            Stop();
        }

        _wake.Dispose();
    }
}
