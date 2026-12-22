using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Desert;

/// <summary>
/// Benchmark 2.0, scène du désert : désert et tempête de sable, 96 s. Hors de la passe normale, seulement par « --scene desert » : ni score,
/// ni référence, ni texte traduit pour l'instant. Route d'une image : voiles du processeur vers la carte, sol et ciel (marche sur les
/// dunes), air (poussière, mur de sable, voiles), puis l'anticrénelage commun ; objectif, grains devant l'objectif, film ; halo et image
/// finale communs. Répartition des fichiers et règles : PLAN.md.
/// </summary>
internal sealed class DesertScene : BenchScene
{
    public const string SceneId = "desert";

    private readonly List<IDesertModule> _modules = [];
    private DesertTargets? _targets;
    private DesertFrame? _frame;
    private DesertGround? _ground;
    private DesertAir? _air;
    private DesertLens? _lens;
    private DesertGrains? _grains;
    private DesertFilm? _film;
    private DesertCpuThread? _cpu;
    private Mutex? _captureTurn;
    private double _lastTime = double.NaN;

    public override string Id => SceneId;

    // Volontairement sans traduction : la scène reste hors de l'interface, donc hors des fichiers de traduction.
    public override string Title => "Désert et tempête de sable";

    public override string Subtitle => "Benchmark 2.0 : essai hors de la passe normale";

    public override bool HasOverlay => true;

    /// <summary>Capture seulement : chaque image attend le pas exact du processeur (MAUS_DESERT_SANS=attente l'enlève, pour le chronomètre).</summary>
    internal bool WaitForCpu { get; init; } = VilleDevelopment.IsCapture && !DesertDevelopment.IsRemoved("attente");

    public override void Load(SceneContext context)
    {
        // Une capture à la fois sur la machine, ville ou désert : même verrou que la ville (VilleDevelopment.TakeCaptureTurn).
        _captureTurn = VilleDevelopment.TakeCaptureTurn();
        _targets = new DesertTargets(context.Device, context.Size);
        var load = new DesertLoad(context, _targets);
        _ground = Add(new DesertGround(), load);
        _air = Add(new DesertAir(), load);
        _lens = Add(new DesertLens(), load);
        _grains = Add(new DesertGrains(), load);
        _film = Add(new DesertFilm(DesertLook.Film), load);
        _frame = new DesertFrame(context, _targets);

        // Le fil du processeur part en dernier : le chargement n'entre pas dans sa charge.
        if (!DesertDevelopment.IsRemoved("processeur"))
        {
            _cpu = StartCpu(context.Light);
        }
    }

    public override SceneState Evaluate(double time)
    {
        var (p0, p1, p2) = DesertStorm.Constants(time);
        return new SceneState(DesertCamera.At(time), DesertLook.GradeAt(time))
        {
            NearPlane = DesertCamera.NearPlane,
            FarPlane = DesertCamera.FarPlane,
            SunDirection = DesertStorm.SunDirection,
            SunColor = DesertStorm.SunColor,
            Params0 = p0,
            Params1 = p1,
            Params2 = p2,
        };
    }

    public override void Render(SceneContext context)
    {
        var frame = _frame!;
        var time = context.Frame.Time;
        _cpu?.SetInput(time, context.Frame.CameraPos);
        var jumped = double.IsNaN(_lastTime) || time < _lastTime || time - _lastTime > DesertCpuThread.MaxLag;
        _lastTime = time;
        frame.Jumped = jumped;
        frame.Cpu = _cpu is null ? DesertCpuFrame.Empty
            : WaitForCpu ? _cpu.AcquireExact(time)
            : jumped ? _cpu.AcquireAfterJump(time)
            : _cpu.Acquire();

        var cpu = frame.Cpu;
        frame.Shared = new DesertShared(
            new Vector4(cpu.VeilOrigin, 1f / DesertCpuFrame.VeilCell, cpu.HasFields ? 1f : 0f),
            new Vector4(DesertCpuFrame.VeilWidth, DesertCpuFrame.VeilLength, 1f / cpu.VeilReference, cpu.GrainCount),
            default,
            default,
            default,
            default);
        context.Commands.SetConstants(1, frame.Shared);
        _air?.SendVeils(frame);
        _ground?.Draw(frame);
        _air?.Draw(frame);
    }

    public override void RenderOverlay(SceneContext context, ITexture target)
    {
        var frame = _frame!;
        context.Commands.SetConstants(0, context.Frame);
        _lens?.Draw(frame, target);
        _grains?.Draw(frame, target);
        _film?.Draw(frame, target);
    }

    private T? Add<T>(T module, DesertLoad load)
        where T : class, IDesertModule
    {
        if (DesertDevelopment.IsRemoved(module.Name))
        {
            module.Dispose();
            return null;
        }

        module.Load(load);
        _modules.Add(module);
        return module;
    }

    /// <summary>Lance le fil et attend son premier résultat. Sans assez de mémoire, les voiles restent ceux de la carte : l'image ne s'arrête pas.</summary>
    private static DesertCpuThread? StartCpu(bool light)
    {
        try
        {
            var cpu = new DesertCpuThread(VilleCpuThread.DefaultWorkers(light), light);
            cpu.SetInput(0.0, DesertCamera.At(0.0).Position);
            cpu.Start();
            cpu.AcquireAfterJump(0.0);
            return cpu;
        }
        catch (OutOfMemoryException)
        {
            Console.WriteLine("désert : mémoire insuffisante pour le processeur, voiles calculés par la carte seule");
            return null;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_cpu is { } cpu)
            {
                Console.WriteLine(cpu.Describe(cpu.Stop()));
                cpu.Dispose();
            }

            foreach (var module in _modules)
            {
                module.Dispose();
            }

            _targets?.Dispose();
            _captureTurn?.ReleaseMutex();
            _captureTurn?.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Réglage d'essai : MAUS_DESERT_SANS=air,grains enlève ces modules, pour mesurer le coût de chacun. Noms : sol, air, flou, grains, film, processeur, attente.</summary>
internal static class DesertDevelopment
{
    private static readonly HashSet<string> Removed = new(
        (Environment.GetEnvironmentVariable("MAUS_DESERT_SANS") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    public static bool IsRemoved(string name) => Removed.Contains(name);
}
