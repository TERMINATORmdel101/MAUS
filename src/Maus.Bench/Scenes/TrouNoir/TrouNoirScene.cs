using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.TrouNoir;

/// <summary>
/// Benchmark 2.0, scène du trou noir : un trou noir et son disque d'accrétion. Hors de la passe normale, seulement par « --scene trounoir » :
/// ni score, ni référence, ni texte traduit pour l'instant. La carte suit, pixel par pixel, la lumière courbée par la gravité
/// (géodésiques de Schwarzschild) à travers un disque en volume ; le processeur simule à part le gaz du disque, qui en nourrit la
/// densité. Répartition des fichiers et règles : PLAN.md.
/// </summary>
internal sealed class TrouNoirScene : BenchScene
{
    public const string SceneId = "trounoir";

    private IPipeline? _pipeline;
    private IBuffer? _grid;
    private IBuffer? _spectrum;
    private ITexture? _noise;
    private TrouNoirLensFilm? _film;
    private TrouNoirCpuThread? _cpu;
    private Mutex? _captureTurn;
    private TrouNoirGrid _gridSpec;
    private TrouNoirSettings _settings;
    private long _uploaded = -1;

    public override string Id => SceneId;

    // Volontairement sans traduction : la scène reste hors de l'interface, donc hors des fichiers de traduction.
    public override string Title => "Trou noir";

    public override string Subtitle => "Benchmark 2.0 : essai hors de la passe normale";

    public override bool HasOverlay => _film is not null;

    /// <summary>Capture seulement : chaque image attend le pas exact du processeur. Jamais pendant une mesure, où le rendu n'attend rien.</summary>
    internal bool WaitForCpu { get; init; } = VilleDevelopment.IsCapture && !TrouNoirDevelopment.IsRemoved("attente");

    public override void Load(SceneContext context)
    {
        // Même tour que la ville : une seule capture lourde à la fois sur la machine.
        _captureTurn = VilleDevelopment.TakeCaptureTurn();
        _settings = TrouNoirSettings.For(context.Light);
        _gridSpec = TrouNoirGrid.For(context.Light);
        var device = context.Device;
        _pipeline = device.CreatePipeline(new GraphicsPipelineDesc(
            "Trou noir : géodésiques",
            context.Shaders.Get("common.hlsli", "FullscreenVS", "vs_5_0"),
            context.Shaders.Get("trounoir_geodesic.hlsl", "TrouNoirPS", "ps_5_0", context.Defines),
            [],
            BlendMode.Opaque,
            DepthMode.None,
            CullMode.None,
            [PixelFormat.Rgba16Float, PixelFormat.Rg16Float]));
        _grid = device.CreateBuffer(new BufferDesc(_gridSpec.Cells * 8L, BufferUsage.Structured, 8, "Trou noir : grille du disque"));
        var spectrum = TrouNoirSpectrum.Build();
        _spectrum = device.CreateBuffer(new BufferDesc(spectrum.Length * 16L, BufferUsage.Structured, 16, "Trou noir : corps noir"), MemoryMarshal.AsBytes(spectrum.AsSpan()));
        _noise = TrouNoirNoise.Create(device);
        if (!TrouNoirDevelopment.IsRemoved("film"))
        {
            _film = new TrouNoirLensFilm(context, TrouNoirLook.Film);
        }

        // Le fil du processeur part en dernier : le chargement n'entre pas dans sa charge.
        if (!TrouNoirDevelopment.IsRemoved("processeur"))
        {
            _cpu = new TrouNoirCpuThread(context.Light, TrouNoirCpuThread.DefaultWorkers(context.Light));
            _cpu.SetInput(0.0);
            _cpu.Start();
            _cpu.AcquireExact(0.0);
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"trounoir : {_settings.Rays} rayons par pixel, {_settings.MaxSteps} pas au plus, grille {_gridSpec.Rings} × {_gridSpec.Sectors}, {_cpu?.Particles ?? 0} particules"));
    }

    public override SceneState Evaluate(double time) => new(TrouNoirCamera.At(time), TrouNoirLook.GradeAt(time))
    {
        // Pas d'anticrénelage temporel : le mouvement d'un point vu à travers la lentille n'a pas de formule simple ; les rayons
        // par pixel le remplacent.
        Temporal = false,
        NearPlane = TrouNoirCamera.NearPlane,
        FarPlane = TrouNoirCamera.FarPlane,
    };

    public override void Render(SceneContext context)
    {
        var frame = context.Frame;
        var cmd = context.Commands;
        _cpu?.SetInput(frame.Time);
        var cpu = _cpu is null ? TrouNoirCpuFrame.Empty : WaitForCpu ? _cpu.AcquireExact(frame.Time) : _cpu.Acquire();
        if (cpu.HasGrid && cpu.Sequence != _uploaded)
        {
            cmd.UpdateBuffer<uint>(_grid!, cpu.Cells);
            _uploaded = cpu.Sequence;
        }

        var cameraRadius = frame.CameraPos.Length();
        var pixelAngle = 2f / (frame.Proj.M22 * context.Size.Height);
        var constants = new TrouNoirConstants(
            new Vector4(TrouNoirDisk.InnerEdge, TrouNoirDisk.OuterEdge, TrouNoirDisk.Aspect, TrouNoirDisk.Gm),
            TrouNoirLook.Disk,
            new Vector4(_settings.FarStep, _settings.DiskStep, _settings.MaxSteps, _settings.Rays),
            new Vector4(_gridSpec.Rings, _gridSpec.Sectors, TrouNoirGrid.LogMin, 1f / TrouNoirGrid.LogSpan),
            new Vector4(cpu.HasGrid ? (float)Math.Max(0.0, frame.Time - cpu.SimulationTime) : 0f, cpu.HasGrid ? 1f : 0f, MathF.Max(80f, 2f * cameraRadius), pixelAngle),
            TrouNoirLook.Sky with { W = frame.Time * 0.0006f },
            new Vector4(TrouNoirSpectrum.LogMin, 1f / TrouNoirSpectrum.LogSpan, TrouNoirSpectrum.Entries, 0f),
            new Vector4(2f, 600f / TrouNoirNoise.Size, TrouNoirNoise.Levels, TrouNoirNoise.Size));

        cmd.SetRenderTargets([context.Post.HdrColor, context.Post.Velocity], null);
        cmd.SetPipeline(_pipeline!);
        cmd.SetConstants(1, constants);
        cmd.SetBuffer(0, _grid);
        cmd.SetBuffer(1, _spectrum);
        cmd.SetTexture(2, _noise);
        context.DrawFullscreenInBands(_settings.Bands);
        cmd.SetBuffer(0, null);
        cmd.SetBuffer(1, null);
        cmd.SetTexture(2, null);
    }

    public override void RenderOverlay(SceneContext context, ITexture target) => _film?.Draw(context.Commands, target);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Le fil s'arrête avant tout le reste ; son bilan est annoncé à part, jamais mêlé à la mesure de la carte.
            if (_cpu is { } cpu)
            {
                Console.WriteLine(cpu.Stop());
                cpu.Dispose();
            }

            _pipeline?.Dispose();
            _grid?.Dispose();
            _spectrum?.Dispose();
            _noise?.Dispose();
            _film?.Dispose();
            _captureTurn?.ReleaseMutex();
            _captureTurn?.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Constantes du trou noir (registre b1), dans l'ordre du cbuffer TrouNoirConstants de trounoir_common.hlsli.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct TrouNoirConstants(
    Vector4 DiskShape,
    Vector4 DiskLight,
    Vector4 March,
    Vector4 GridInfo,
    Vector4 SimInfo,
    Vector4 SkyInfo,
    Vector4 SpectrumInfo,
    Vector4 NoiseInfo);

/// <summary>
/// Travail de la carte par pixel : rayons par pixel, pas de la marche, pas au plus. Mode léger : un rayon, des pas plus longs.
/// MAUS_TROUNOIR_RAYONS=n impose le nombre de rayons (essais de budget seulement).
/// </summary>
internal readonly record struct TrouNoirSettings(int Rays, float FarStep, float DiskStep, int MaxSteps, int Bands)
{
    public static TrouNoirSettings For(bool light)
    {
        var settings = light ? new TrouNoirSettings(1, 0.12f, 0.6f, 350, 8) : new TrouNoirSettings(4, 0.07f, 0.3f, 900, 16);
        return int.TryParse(Environment.GetEnvironmentVariable("MAUS_TROUNOIR_RAYONS"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rays) && rays is > 0 and <= 16
            ? settings with { Rays = rays }
            : settings;
    }
}

/// <summary>Réglage d'essai : MAUS_TROUNOIR_SANS=processeur,film enlève ces parties ; « attente » : capture sans attente du pas exact.</summary>
internal static class TrouNoirDevelopment
{
    private static readonly HashSet<string> Removed = new(
        (Environment.GetEnvironmentVariable("MAUS_TROUNOIR_SANS") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    public static bool IsRemoved(string name) => Removed.Contains(name);
}
