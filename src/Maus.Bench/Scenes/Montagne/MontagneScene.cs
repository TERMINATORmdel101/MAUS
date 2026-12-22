using System.Numerics;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Montagne.Cpu;
using Maus.Bench.Scenes.Ville;
using static Maus.Core.Localization.Texts;

namespace Maus.Bench.Scenes.Montagne;

/// <summary>
/// Benchmark 2.0, scène de la montagne : l'aube en haute montagne, 96 s. Notée ou en démonstration selon la suite
/// (<see cref="Maus.Core.Workshop.Benchmark.BenchmarkSuite"/>), ou seule par « --scene montagne ». Lent survol d'une vallée sur un relief réel, de la nuit bleue au lever : les sommets s'allument en
/// rose-orange, la lumière descend, la mer de nuages des vallées (fil du processeur) se dissout. Une image : envoi de l'air du processeur,
/// marche plein écran (relief, forêt placée arbre par arbre par le processeur au chargement, ombres longues, nuages et neige soufflée
/// en volume, ciel et air calculés), anticrénelage commun, puis flou du lointain. Répartition et règles : PLAN.md.
/// </summary>
internal sealed class MontagneScene : BenchScene
{
    public const string SceneId = "montagne";

    public const float NearPlane = 1f;
    public const float FarPlane = 150000f;

    // Survol de la vallée vers le massif, à 500 m environ au-dessus des crêtes proches (vérifié par MontagneSceneTests).
    internal static readonly CameraPath Path = new(
        (0, new CameraPose(new Vector3(-9355f, 5080f, -10064f), new Vector3(8000f, 5420f, 9500f), 42f)),
        (32, new CameraPose(new Vector3(-8340f, 5140f, -8830f), new Vector3(8600f, 5470f, 9250f), 42f, -0.6f)),
        (64, new CameraPose(new Vector3(-7330f, 5300f, -7590f), new Vector3(9200f, 5520f, 8900f), 41f, -0.9f)),
        (96, new CameraPose(new Vector3(-6315f, 5560f, -6349f), new Vector3(9800f, 5560f, 8500f), 40f, -0.4f)));

    /// <summary>Bandes de la carte du sol : son calcul unique est rendu à la carte par morceaux.</summary>
    private const int GroundBands = 6;

    private List<ITexture> _images = [];
    private ITexture? _relief;
    private ITexture? _distance;
    private ITexture? _half;
    private ITexture? _ambient;
    private IPipeline? _ambientPass;
    private ITexture? _ground;
    private IPipeline? _groundPass;
    private bool _groundReady;
    private IBuffer? _air;
    private ITexture? _forestPages;
    private ITexture? _forestCover;
    private IBuffer? _forestBuckets;
    private IBuffer? _forestRefs;
    private IBuffer? _forestTrees;
    private IBuffer? _forestBase;
    private IComputePipeline? _forestBasePass;
    private int _forestCount;
    private bool _hasForest;
    private IPipeline? _main;
    private IPipeline? _blur;
    private IPipeline? _compose;
    private MontagneCpuThread? _cpu;
    private Mutex? _captureTurn;
    private bool _light;
    private bool _hasAir;
    private double _airTime;

    public override string Id => SceneId;

    public override string Title => T("Aube en montagne");

    public override string Subtitle => T("Relief : les altitudes réelles d'un massif de l'Himalaya, avec neige, forêt et nuages");

    public override bool HasOverlay => !MontagneDevelopment.IsRemoved("objectif");

    /// <summary>Capture seulement : chaque image attend le pas exact du processeur (MAUS_MONTAGNE_SANS=attente l'enlève, pour le chronomètre).</summary>
    internal bool WaitForCpu { get; init; } = VilleDevelopment.IsCapture && !MontagneDevelopment.IsRemoved("attente");

    public override IReadOnlyList<string> Files => [MontagneRelief.FileName, .. MontagneImages.Files.Select(file => "Montagne/" + file)];

    public override void Load(SceneContext context)
    {
        // Une capture à la fois sur la machine : même verrou que la ville et le désert.
        _captureTurn = VilleDevelopment.TakeCaptureTurn();
        _light = context.Light;
        var device = context.Device;
        _relief = MontagneRelief.Instance.CreateTexture(device);
        _images = MontagneImages.Load(device, context.Light ? 1 : 0);

        LoadForest(context);

        var size = context.Size;
        _distance = device.CreateTexture(TextureDesc.Target(size.Width, size.Height, PixelFormat.R32Float, "Montagne : distance"));
        _half = device.CreateTexture(TextureDesc.Target(Math.Max(1, size.Width / 2), Math.Max(1, size.Height / 2), PixelFormat.Rgba16Float, "Montagne : demi-image"));
        _ambient = device.CreateTexture(TextureDesc.Target(1, 1, PixelFormat.Rgba16Float, "Montagne : lumière du ciel"));
        // Carte du sol : trois parts de la taille du relief côte à côte (douze champs lents des matières), calculée une fois par la carte.
        _ground = device.CreateTexture(TextureDesc.Target(3 * MontagneRelief.Size, MontagneRelief.Size, PixelFormat.Rgba8Unorm, "Montagne : carte du sol"));
        _groundReady = false;
        _air = device.CreateBuffer(new BufferDesc(MontagneAir.Grid * MontagneAir.Grid * 16L, BufferUsage.Structured, 16, "Montagne : air des vallées"));

        var vs = context.Shaders.Get("common.hlsli", "FullscreenVS", "vs_5_0");
        _main = device.CreatePipeline(new GraphicsPipelineDesc(
            "Montagne : relief, air et ciel", vs, context.Shaders.Get("montagne.hlsl", "MountainPS", "ps_5_0", context.Defines), [],
            BlendMode.Opaque, DepthMode.None, CullMode.None, [PixelFormat.Rgba16Float, PixelFormat.Rg16Float, PixelFormat.R32Float]));
        _ambientPass = device.CreatePipeline(PostProcess.Fullscreen(
            "Montagne : lumière du ciel", vs, context.Shaders.Get("montagne.hlsl", "AmbientPS", "ps_5_0", context.Defines), PixelFormat.Rgba16Float, BlendMode.Opaque));
        _groundPass = device.CreatePipeline(PostProcess.Fullscreen(
            "Montagne : carte du sol", vs, context.Shaders.Get("montagne.hlsl", "GroundBakePS", "ps_5_0", context.Defines), PixelFormat.Rgba8Unorm, BlendMode.Opaque));
        _blur = device.CreatePipeline(PostProcess.Fullscreen(
            "Montagne : flou du lointain, réduction", vs, context.Shaders.Get("montagne_lens.hlsl", "ReducePS", "ps_5_0", context.Defines), PixelFormat.Rgba16Float, BlendMode.Opaque));
        _compose = device.CreatePipeline(PostProcess.Fullscreen(
            "Montagne : flou du lointain, pose", vs, context.Shaders.Get("montagne_lens.hlsl", "ComposePS", "ps_5_0", context.Defines), PixelFormat.Rgba16Float, BlendMode.AlphaBlend));

        // Le fil part en dernier : le chargement n'entre pas dans sa charge. Il attend son premier résultat (t = 0).
        if (!MontagneDevelopment.IsRemoved("processeur"))
        {
            _cpu = new MontagneCpuThread(VilleCpuThread.DefaultWorkers(context.Light));
            _cpu.SetInput(0.0, exact: true);
            _cpu.Start();
            _cpu.AcquireExact(0.0, out _);
        }
    }

    public override SceneState Evaluate(double time)
    {
        var camera = Path.Evaluate(PathTime(time, Path));
        var wind = MontagneSky.Wind(time);
        return new SceneState(camera, GradeAt(time))
        {
            NearPlane = NearPlane,
            FarPlane = FarPlane,
            SunDirection = MontagneSky.SunDirection(time),
            SunColor = new Vector3(20f),
            Params0 = new Vector4((float)time, MontagneSky.SunElevationDegrees(time) * MathF.PI / 180f, 0f, 0f),
            Params1 = new Vector4(wind, MontagneSky.Heating(time), 0f),
        };
    }

    /// <summary>Étalonnage : exposition qui suit la lumière (nuit bleue lisible, puis aube), grain du film, contraste doux.</summary>
    internal static ColorGrade GradeAt(double time)
    {
        var x = Math.Clamp((float)time / 96f, 0f, 1f);
        var exposure = MathF.Exp(MathF.Log(9f) + ((MathF.Log(1.6f) - MathF.Log(9f)) * MathF.Pow(x, 0.8f)));
        return new ColorGrade
        {
            Exposure = exposure,
            BloomIntensity = 0.35f,
            BloomThreshold = 1.4f,
            Vignette = 0.32f,
            Grain = 0.02f,
            Aberration = 0.003f,
            Saturation = 1.04f,
            Contrast = 1.06f,
            Lift = new Vector3(0.002f, 0.003f, 0.006f),
            Sharpen = 0.2f,
        };
    }

    public override void Render(SceneContext context)
    {
        var cmd = context.Commands;
        var frame = context.Frame;
        if (_cpu is { } cpu)
        {
            cpu.SetInput(frame.Time, WaitForCpu);
            var data = WaitForCpu ? cpu.AcquireExact(frame.Time, out _airTime) : cpu.Acquire(out _airTime);
            if (data is not null)
            {
                cmd.UpdateBuffer<Vector4>(_air!, data);
                _hasAir = true;
            }
        }

        // Pas de la marche : relief, ombre vers le soleil, air, ciel ; moitié environ en mode léger.
        var c = frame;
        c.Params0 = c.Params0 with { Z = _hasForest ? 1f : 0f, W = _hasAir ? 1f : 0f };
        c.Params1 = c.Params1 with { W = (float)_airTime };
        c.Params2 = _light ? new Vector4(150f, 20f, 14f, 10f) : new Vector4(300f, 36f, 28f, 20f);
        c.Params3 = new Vector4(MontagneAir.Grid, MontagneAir.CellMeters, MontagneRelief.HalfExtent, MontagneRelief.Cell);
        cmd.SetConstants(0, c);

        // Carte du sol : elle ne dépend que du relief, une seule fois suffit. Par bandes : sa troisième part marche dans le relief
        // (ombre d'une journée, neige en amont), et une carte lente ne doit pas rester sans répondre le temps du calcul entier.
        if (!_groundReady)
        {
            cmd.SetRenderTarget(_ground!);
            cmd.SetViewport(0, 0, _ground!.Desc.Width, _ground.Desc.Height);
            cmd.SetPipeline(_groundPass!);
            cmd.SetTexture(0, _relief);
            for (var i = 0; i < GroundBands; i++)
            {
                cmd.SetScissor(0, _ground.Desc.Height * i / GroundBands, _ground.Desc.Width, _ground.Desc.Height * (i + 1) / GroundBands);
                cmd.Draw(3);
                cmd.Flush();
            }

            _groundReady = true;
        }

        // Pied de chaque arbre sur le relief affiné vu de cette caméra : une fois par arbre, relu par la traversée de la forêt.
        if (_hasForest)
        {
            cmd.SetComputePipeline(_forestBasePass!);
            cmd.SetTexture(0, _relief);
            cmd.SetBuffer(12, _forestTrees);
            cmd.SetStorageBuffer(0, _forestBase);
            cmd.Dispatch((_forestCount + 63) / 64, 1, 1);
            cmd.SetStorageBuffer(0, null);
        }

        // Lumière du ciel : la même pour tous les pixels, calculée une fois.
        cmd.SetRenderTarget(_ambient!);
        cmd.SetViewport(0, 0, 1, 1);
        cmd.SetScissor(0, 0, 1, 1);
        cmd.SetPipeline(_ambientPass!);
        cmd.Draw(3);

        cmd.SetRenderTargets([context.Post.HdrColor, context.Post.Velocity, _distance!], null);
        cmd.SetViewport(0, 0, context.Size.Width, context.Size.Height);
        cmd.SetPipeline(_main!);
        cmd.SetTexture(0, _relief);
        for (var i = 0; i < _images.Count; i++)
        {
            cmd.SetTexture(1 + i, _images[i]);
        }

        cmd.SetBuffer(7, _air);
        cmd.SetTexture(8, _ambient);
        cmd.SetTexture(9, _forestPages);
        cmd.SetBuffer(10, _forestBuckets);
        cmd.SetBuffer(11, _forestRefs);
        cmd.SetBuffer(12, _forestTrees);
        cmd.SetTexture(13, _forestCover);
        cmd.SetBuffer(14, _forestBase);
        cmd.SetTexture(15, _ground);
        context.DrawFullscreenInBands(_light ? 6 : 12);
        cmd.SetBuffer(7, null);
        cmd.SetTexture(8, null);
        cmd.SetTexture(9, null);
        cmd.SetBuffer(10, null);
        cmd.SetBuffer(11, null);
        cmd.SetBuffer(12, null);
        cmd.SetTexture(13, null);
        cmd.SetBuffer(14, null);
        cmd.SetTexture(15, null);
    }

    /// <summary>Flou du lointain : demi-image floutée, posée d'après la distance, plus forte au loin.</summary>
    public override void RenderOverlay(SceneContext context, ITexture target)
    {
        var cmd = context.Commands;
        cmd.SetConstants(0, context.Frame);
        cmd.SetRenderTarget(_half!);
        cmd.SetViewport(0, 0, _half!.Desc.Width, _half.Desc.Height);
        cmd.SetScissor(0, 0, _half.Desc.Width, _half.Desc.Height);
        cmd.SetPipeline(_blur!);
        cmd.SetTexture(0, target);
        cmd.Draw(3);
        cmd.SetTexture(0, null);

        cmd.SetRenderTarget(target);
        cmd.SetViewport(0, 0, context.Size.Width, context.Size.Height);
        cmd.SetScissor(0, 0, context.Size.Width, context.Size.Height);
        cmd.SetPipeline(_compose!);
        cmd.SetTexture(0, _half);
        cmd.SetTexture(1, _distance);
        cmd.Draw(3);
        cmd.SetTexture(0, null);
        cmd.SetTexture(1, null);
    }

    /// <summary>
    /// La forêt du processeur (placée une fois, la même sur tous les PC) envoyée à la carte : pages, cases, numéros, arbres et carte de
    /// couverture avec ses niveaux. MAUS_MONTAGNE_SANS=foret l'éteint (les ressources restent liées, vides de sens pour le shader).
    /// </summary>
    private void LoadForest(SceneContext context)
    {
        var device = context.Device;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var forest = MontagneForest.Instance;
        var placed = watch.Elapsed.TotalSeconds;
        // Table des pages, avec ses bits : arbres dans la page ou une voisine, bloc de pages entièrement vide.
        var side = MontagneForest.PagesPerSide;
        _forestPages = device.CreateTexture(TextureDesc.Image(side, side, PixelFormat.R32Uint, "Montagne : pages de la forêt"));
        device.UploadTexture(_forestPages, 0, MontagneForest.Bytes(forest.PageFlags()), side * 4);
        _forestBuckets = device.CreateBuffer(new BufferDesc(forest.Buckets.Length * 4L, BufferUsage.Structured, 4, "Montagne : cases de la forêt"), MontagneForest.Bytes(forest.Buckets));
        _forestRefs = device.CreateBuffer(new BufferDesc(forest.Refs.Length * 4L, BufferUsage.Structured, 4, "Montagne : arbres par case"), MontagneForest.Bytes(forest.Refs));
        var trees = forest.Trees.Length == 0 ? new uint[4] : forest.Trees;
        _forestTrees = device.CreateBuffer(new BufferDesc(trees.Length * 4L, BufferUsage.Structured, 16, "Montagne : arbres"), MontagneForest.Bytes(trees));
        _forestCount = Math.Max(1, forest.Count);
        _forestBase = device.CreateBuffer(new BufferDesc(_forestCount * 4L, BufferUsage.Structured | BufferUsage.Storage, 4, "Montagne : pied des arbres"));
        _forestBasePass = device.CreateComputePipeline(context.Shaders.Get("montagne.hlsl", "ForestBaseCS", "cs_5_0", context.Defines));
        var levels = forest.CoverLevels();
        _forestCover = device.CreateTexture(TextureDesc.Image(MontagneRelief.Size, MontagneRelief.Size, PixelFormat.Rgba8Unorm, "Montagne : couverture de la forêt", levels.Count));
        for (var i = 0; i < levels.Count; i++)
        {
            device.UploadTexture(_forestCover, i, levels[i].Pixels, levels[i].Side * 4);
        }

        _hasForest = forest.Count > 0 && !MontagneDevelopment.IsRemoved("foret");
        if (VilleDevelopment.IsCapture)
        {
            var megabytes = (forest.Trees.Length + forest.Refs.Length + forest.Buckets.Length) * 4L / 1048576;
            Console.WriteLine($"{SceneId} : forêt de {forest.Count} arbres placée en {placed:0.00} s ({forest.Refs.Length} rangements, {megabytes} Mo)");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_cpu is { } cpu)
            {
                Console.WriteLine(cpu.Stop());
                cpu.Dispose();
            }

            foreach (var image in _images)
            {
                image.Dispose();
            }

            _relief?.Dispose();
            _distance?.Dispose();
            _half?.Dispose();
            _ambient?.Dispose();
            _ambientPass?.Dispose();
            _ground?.Dispose();
            _groundPass?.Dispose();
            _air?.Dispose();
            _forestPages?.Dispose();
            _forestCover?.Dispose();
            _forestBuckets?.Dispose();
            _forestRefs?.Dispose();
            _forestTrees?.Dispose();
            _forestBase?.Dispose();
            _forestBasePass?.Dispose();
            _main?.Dispose();
            _blur?.Dispose();
            _compose?.Dispose();
            _captureTurn?.ReleaseMutex();
            _captureTurn?.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Réglage d'essai : MAUS_MONTAGNE_SANS=objectif,processeur,foret enlève ces parties ; attente : capture sans attente du pas exact (chronomètre).</summary>
internal static class MontagneDevelopment
{
    private static readonly HashSet<string> Removed = new(
        (Environment.GetEnvironmentVariable("MAUS_MONTAGNE_SANS") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    public static bool IsRemoved(string name) => Removed.Contains(name);
}
