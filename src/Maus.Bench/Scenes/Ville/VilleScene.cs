using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using Maus.Bench.Gpu;
using static Maus.Core.Localization.Texts;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Benchmark 2.0, scène de la ville : une ville sous la pluie, la nuit. Notée ou en démonstration selon la suite
/// (<see cref="Maus.Core.Workshop.Benchmark.BenchmarkSuite"/>), ou seule par « --scene ville ». Assemble les modules, la route par passes et le fil du processeur.
/// Répartition des fichiers et règles : PLAN.md.
/// </summary>
internal sealed class VilleScene : BenchScene
{
    public const string SceneId = "ville";

    private readonly List<IVilleModule> _modules = [];
    private readonly ManualResetEventSlim _loaded = new();
    private VilleMaterialBank? _bank;
    private VilleTargets? _targets;
    private VilleRoute? _route;
    private VilleMirrorChain? _mirrorChain;
    private VilleWaterFields? _water;
    private VilleCpuThread? _cpu;
    private Mutex? _captureTurn;
    private double _lastTime;

    public override string Id => SceneId;

    public override string Title => T("Ville sous la pluie");

    public override string Subtitle => T("Reflets : la nuit, les enseignes se reflètent sur le sol mouillé et dans les vitrines");

    public override bool HasOverlay => true;

    public override IReadOnlyList<string> Files => VilleScans.Files;

    /// <summary>
    /// Capture seulement : chaque image attend le pas exact du processeur. Jamais pendant une mesure, où le rendu n'attend rien.
    /// MAUS_VILLE_SANS=attente l'enlève pour le chronomètre : les images ne sont alors plus reproductibles.
    /// </summary>
    internal bool WaitForCpu { get; init; } = VilleDevelopment.IsCapture && !VilleDevelopment.IsRemoved("attente");

    /// <summary>Fait passer le programme devant les autres, jusqu'à la libération de ce qu'il rend. Un essai met le sien : le rang de la série ne bouge pas.</summary>
    internal Func<IDisposable?> GoAhead { get; init; } = VilleLoadRank.Raise;

    public override void Load(SceneContext context)
    {
        _captureTurn = VilleDevelopment.TakeCaptureTurn();
        using var ahead = GoAhead();
        var layout = VilleLayout.Create(context.Light);
        _targets = new VilleTargets(context.Device, context.Size, context.Light);
        var load = new VilleLoad(context, layout, _targets);

        // Le plus long se calcule à côté, dès maintenant : les textures et l'état établi de l'eau. Les modules se chargent pendant ce temps.
        _bank = VilleMaterialBank.Acquire(load);
        if (!VilleDevelopment.IsRemoved("processeur"))
        {
            _cpu = StartCpu(context.Light);
        }

        // Ordre d'appel à l'intérieur de chaque passe : lumières, ruelle, reflets, atmosphère ; puis eau au sol, objectif, pluie, film. Tous les
        // modules de PLAN.md sont là : aucun n'a à toucher ce tableau, la route les trouve d'après les interfaces qu'ils portent.
        var rain = new VilleRain();
        IVilleModule[] all =
        [
            new VilleStreet(), new VilleBuildings(), new VilleProps(), new VilleDebris(), new VilleSigns(),
            new VilleLighting(), new VilleAlley(), new VilleReflections(), new VilleAtmosphere(),
            rain.Water, new VilleLensBlur(), rain, new VilleLensFilm(),
        ];
        foreach (var module in all)
        {
            if (VilleDevelopment.IsRemoved(module.Name))
            {
                module.Dispose();
                continue;
            }

            module.Load(load);
            _modules.Add(module);
            _bank.Send(all: false);
        }

        _mirrorChain = new VilleMirrorChain(load);
        _water = new VilleWaterFields(load);
        _route = new VilleRoute(new VilleFrame(context, layout, _targets), _modules, _mirrorChain, _water);
        _bank.Send(all: true);

        // Les pas du processeur ne partent qu'ici : le chargement n'entre pas dans son bilan. On attend son premier résultat.
        _loaded.Set();
        _cpu?.AcquireAfterJump(0.0);

        if (VilleDevelopment.IsCapture && !WaitForCpu)
        {
            Console.WriteLine("ville : capture sans attente du processeur, pour le chronomètre seulement : images non reproductibles");
        }
    }

    public override SceneState Evaluate(double time)
    {
        var state = new SceneState(VilleCamera.At(time), VilleLook.GradeAt(time))
        {
            NearPlane = VilleCamera.NearPlane,
            FarPlane = VilleCamera.FarPlane,
        };
        return state;
    }

    public override void Render(SceneContext context)
    {
        var frame = context.Frame;
        _cpu?.SetInput(frame.Time, frame.CameraPos);

        // Le chargement a attendu le premier résultat (t = 0) : ni Prepare ni Reset n'entrent dans la mesure, où le temps ne saute jamais.
        var jumped = frame.Time < _lastTime || frame.Time - _lastTime > VilleCpuThread.MaxLag;
        _lastTime = frame.Time;
        var cpu = _cpu is null ? VilleCpuFrame.Empty
            : WaitForCpu ? _cpu.AcquireExact(frame.Time)
            : jumped ? _cpu.AcquireAfterJump(frame.Time)
            : _cpu.Acquire();
        var shared = new VilleShared(
            VilleWeather.At(frame.Time),
            new Vector4(VilleLayout.RoadHalfWidth, VilleLayout.SidewalkHeight, VilleLayout.SidewalkWidth, VilleLayout.FacadeX),
            new Vector4(cpu.ImpactCount, (float)cpu.SimulationTime, cpu.HasFields ? 1f : 0f, 0f),
            VilleWaterSpec.WaterWindow,
            VilleWaterSpec.RippleWindow(cpu.RippleCenter),
            default,
            default,
            default,
            default,
            default);
        _route!.Render(frame, shared, cpu);
    }

    public override void RenderOverlay(SceneContext context, ITexture target) => _route!.Overlay(target);

    /// <summary>Lance la préparation du travail du processeur. Sans assez de mémoire, le sol reste sur son repli : l'image ne s'arrête pas.</summary>
    private VilleCpuThread? StartCpu(bool light)
    {
        try
        {
            var cpu = new VilleCpuThread(new HeldWorkload(new VilleCpuWorkload(), _loaded), VilleCpuThread.DefaultWorkers(light));
            cpu.SetInput(0.0, VilleCamera.At(0.0).Position);
            cpu.Start();
            return cpu;
        }
        catch (OutOfMemoryException)
        {
            Console.WriteLine("ville : mémoire insuffisante pour le processeur, le sol reste sur son repli");
            return null;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Ses fils ont encore besoin d'un cœur pour s'arrêter.
            using var ahead = GoAhead();

            // Un chargement interrompu calcule peut-être encore.
            _bank?.Stop();

            // Le fil s'arrête avant de libérer quoi que ce soit ; son bilan est annoncé à part, jamais mêlé à la mesure de la carte.
            _loaded.Set();
            if (_cpu is { } cpu)
            {
                Console.WriteLine(cpu.Stop().Describe());
                cpu.Dispose();
            }

            _loaded.Dispose();

            if (_route is { } route)
            {
                Console.WriteLine($"ville : {route.ShadowViewsDrawn} vues d'ombre dessinées");
            }

            foreach (var module in _modules)
            {
                module.Dispose();
            }

            _mirrorChain?.Dispose();
            _water?.Dispose();
            _bank?.Dispose();
            _targets?.Dispose();

            // Rendu en dernier, sur le fil qui l'a pris : celui de la capture, qui charge et libère la scène.
            _captureTurn?.ReleaseMutex();
            _captureTurn?.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Le travail du processeur, préparé pendant le chargement, puis retenu jusqu'à sa fin.</summary>
    internal sealed class HeldWorkload(IVilleCpuWorkload work, ManualResetEventSlim loaded) : IVilleCpuWorkload
    {
        public void Prepare(VilleCpuPool pool)
        {
            work.Prepare(pool);
            loaded.Wait();
        }

        public void Reset(long tick, VilleCpuView view) => work.Reset(tick, view);

        public long Advance(long tick, VilleCpuView view) => work.Advance(tick, view);

        public long Publish(long tick, VilleCpuFrame output) => work.Publish(tick, output);
    }
}

/// <summary>
/// Le programme un cran au-dessus des autres, le temps d'un chargement ou d'un départ. Le ramasse-miettes arrête tous nos fils avant de travailler ;
/// or ceux qui calculent à un rang réduit n'ont plus un seul cœur quand un autre programme les prend tous, et il attendait alors des secondes à chaque
/// passage (quatre cœurs pris sur quatre : 135 s de chargement, contre 7 ainsi). En partant, c'est la scène qui les attendait, jusqu'à dix secondes.
/// Un cran plus haut, notre dernier rang vaut celui des autres programmes.
/// </summary>
internal sealed class VilleLoadRank : IDisposable
{
    private readonly Action<ProcessPriorityClass> _change;

    private VilleLoadRank(Action<ProcessPriorityClass> change) => _change = change;

    public static IDisposable? Raise() => Raise(
        () =>
        {
            using var program = Process.GetCurrentProcess();
            return program.PriorityClass;
        },
        rank =>
        {
            using var program = Process.GetCurrentProcess();
            program.PriorityClass = rank;
        });

    /// <summary>Rien si le programme n'est pas au rang de tout le monde : quelqu'un l'a choisi, comme pour les captures, et il reste.</summary>
    internal static IDisposable? Raise(Func<ProcessPriorityClass> read, Action<ProcessPriorityClass> change)
    {
        try
        {
            if (read() != ProcessPriorityClass.Normal)
            {
                return null;
            }

            change(ProcessPriorityClass.AboveNormal);
            return new VilleLoadRank(change);
        }
        catch (Win32Exception)
        {
            // Refusé par Windows : le chargement se fait au rang de tout le monde.
            return null;
        }
    }

    public void Dispose()
    {
        try
        {
            _change(ProcessPriorityClass.Normal);
        }
        catch (Win32Exception)
        {
            // Le rang s'en ira avec le programme.
        }
    }
}

/// <summary>Réglage d'essai : MAUS_VILLE_SANS=pluie,brume enlève ces modules, pour mesurer le coût de chacun ; attente : voir PLAN.md. Sans effet sur rien d'autre.</summary>
internal static class VilleDevelopment
{
    private const string CaptureTurnName = @"Local\MAUS-ville-capture";
    private static readonly TimeSpan CaptureTurnWait = TimeSpan.FromMinutes(10);

    private static readonly HashSet<string> Removed = new(
        (Environment.GetEnvironmentVariable("MAUS_VILLE_SANS") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Vrai sous --capture : le fichier du programme reste intact, seule la ville s'en sert.</summary>
    public static bool IsCapture { get; } = Environment.GetCommandLineArgs().Contains("--capture", StringComparer.OrdinalIgnoreCase);

    public static bool IsRemoved(string name) => Removed.Contains(name);

    /// <summary>
    /// Sous --capture : une seule capture de la ville à la fois sur la machine, car chacune prend la carte et tous les cœurs sauf deux (voir PLAN.md).
    /// Windows rend le verrou si le programme tombe. Rendu nul hors capture, ou si le tour ne vient pas : la capture part alors quand même, et le dit.
    /// </summary>
    public static Mutex? TakeCaptureTurn()
    {
        if (!IsCapture)
        {
            return null;
        }

        var turn = new Mutex(false, CaptureTurnName);
        try
        {
            if (turn.WaitOne(0))
            {
                return turn;
            }

            Console.WriteLine("ville : une autre capture tourne, attente de son tour");
            if (turn.WaitOne(CaptureTurnWait))
            {
                return turn;
            }
        }
        catch (AbandonedMutexException)
        {
            // La capture d'avant est tombée : le verrou est à nous.
            return turn;
        }

        turn.Dispose();
        Console.WriteLine("ville : tour non obtenu, capture lancée à côté d'une autre : temps affichés sans valeur");
        return null;
    }
}
