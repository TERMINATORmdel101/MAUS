using System.Numerics;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Benchmark 2.0, scène n° 8 : une ville sous la pluie, la nuit. Hors de la passe normale, seulement par « --scene ville » :
/// ni score, ni référence, ni texte traduit pour l'instant. Assemble les modules, la route par passes et le fil du processeur.
/// Répartition des fichiers et règles : PLAN.md.
/// </summary>
internal sealed class VilleScene : BenchScene
{
    public const string SceneId = "ville";

    private readonly List<IVilleModule> _modules = [];
    private VilleTargets? _targets;
    private VilleRoute? _route;
    private VilleMirrorChain? _mirrorChain;
    private VilleWaterFields? _water;
    private VilleCpuThread? _cpu;
    private Mutex? _captureTurn;
    private double _lastTime;

    public override string Id => SceneId;

    // Volontairement sans traduction : la scène reste hors de l'interface, donc hors des fichiers de traduction.
    public override string Title => "Ville sous la pluie";

    public override string Subtitle => "Benchmark 2.0 : essai hors de la passe normale";

    public override bool HasOverlay => true;

    /// <summary>
    /// Capture seulement : chaque image attend le pas exact du processeur. Jamais pendant une mesure, où le rendu n'attend rien.
    /// MAUS_VILLE_SANS=attente l'enlève pour le chronomètre : les images ne sont alors plus reproductibles.
    /// </summary>
    internal bool WaitForCpu { get; init; } = VilleDevelopment.IsCapture && !VilleDevelopment.IsRemoved("attente");

    public override void Load(SceneContext context)
    {
        _captureTurn = VilleDevelopment.TakeCaptureTurn();
        var layout = VilleLayout.Create(context.Light);
        _targets = new VilleTargets(context.Device, context.Size, context.Light);
        var load = new VilleLoad(context, layout, _targets);

        // Ordre d'appel à l'intérieur de chaque passe : lumières, ruelle, reflets, atmosphère ; puis objectif, pluie, film. Tous les modules
        // de PLAN.md sont là : aucun n'a à toucher ce tableau, la route les trouve d'après les interfaces qu'ils portent.
        IVilleModule[] all =
        [
            new VilleStreet(), new VilleBuildings(), new VilleProps(), new VilleSigns(),
            new VilleLighting(), new VilleAlley(), new VilleReflections(), new VilleAtmosphere(),
            new VilleLensBlur(), new VilleRain(), new VilleLensFilm(),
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
        }

        _mirrorChain = new VilleMirrorChain(load);
        _water = new VilleWaterFields(load);
        _route = new VilleRoute(new VilleFrame(context, layout, _targets), _modules, _mirrorChain, _water);

        // Le fil du processeur part en dernier : le chargement n'entre pas dans sa charge mesurée.
        if (!VilleDevelopment.IsRemoved("processeur"))
        {
            _cpu = StartCpu(layout, context.Light);
        }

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

    /// <summary>Lance le fil et attend son premier résultat. Sans assez de mémoire, le sol reste sur son repli : l'image ne s'arrête pas.</summary>
    private static VilleCpuThread? StartCpu(VilleLayout layout, bool light)
    {
        try
        {
            var cpu = new VilleCpuThread(new VilleCpuWorkload(), layout, VilleCpuThread.DefaultWorkers(light), light, surplus: !VilleDevelopment.IsRemoved("charge"));
            cpu.SetInput(0.0, VilleCamera.At(0.0).Position);
            cpu.Start();
            cpu.AcquireAfterJump(0.0);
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
            // Le fil s'arrête avant de libérer quoi que ce soit ; sa charge est annoncée à part, jamais mêlée à la mesure de la carte.
            if (_cpu is { } cpu)
            {
                Console.WriteLine(cpu.Stop().Describe());
                cpu.Dispose();
            }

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
            _targets?.Dispose();

            // Rendu en dernier, sur le fil qui l'a pris : celui de la capture, qui charge et libère la scène.
            _captureTurn?.ReleaseMutex();
            _captureTurn?.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Réglage d'essai : MAUS_VILLE_SANS=pluie,brume enlève ces modules, pour mesurer le coût de chacun ; charge et attente : voir PLAN.md. Sans effet sur rien d'autre.</summary>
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
