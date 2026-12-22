using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;

namespace Maus.Bench.Scenes.Gouttes;

/// <summary>
/// Benchmark 2.0, scène des gouttes : gouttes d'eau en très gros plan, objectif macro. Hors de la passe normale, seulement par « --scene gouttes » :
/// ni score, ni référence, ni texte traduit pour l'instant. La carte suit la lumière pixel par pixel à travers l'eau et le verre, avec
/// plusieurs rayons par pixel tirés sur la pupille (le fond) ; l'eau posée sur la vitre est une couche à part : carte de hauteur refaite à
/// chaque état neuf du processeur, suivie par huit rayons par pixel, floutée selon la distance du verre puis posée sur le fond. Le processeur simule la
/// surface de l'eau (équation des ondes) et les gouttes de la vitre (croissance, fusion, glissade). Répartition des fichiers : PLAN.md.
/// </summary>
internal sealed class GouttesScene : BenchScene
{
    public const string SceneId = "gouttes";

    /// <summary>Flous du lointain précalculé (rad), les mêmes que EnvBlur dans gouttes_scene.hlsl. Les quatre premiers sont cuits
    /// exactement ; les deux derniers, pour la brume de la vitre, par moyenne du niveau précédent sur un disque.</summary>
    private static readonly float[] EnvironmentBlur = [0.0016f, 0.005f, 0.013f, 0.03f, 0.08f, 0.2f];

    /// <summary>Registres des niveaux du lointain (t7 à t10, puis t12 et t13 ; t11 est pris par les boîtes des impacts).</summary>
    private static readonly int[] EnvironmentSlots = [7, 8, 9, 10, 12, 13];

    /// <summary>Texels par côté d'une tuile des maxima de la carte de l'eau sur la vitre.</summary>
    private const int TopTile = 16;

    /// <summary>Niveaux réduits de la couche de la vitre, pour son flou.</summary>
    private const int LayerMips = 7;

    private IPipeline? _pipeline;
    private IPipeline? _unpack;
    private IPipeline? _boxesPipeline;
    private ITexture? _boxes;
    private ITexture? _traced;
    private IPipeline? _composite;
    private IPipeline? _heightPipeline;
    private IPipeline? _topPipeline;
    private IPipeline? _glassPipeline;
    private IPipeline? _layerDown;
    private ITexture? _height;
    private ITexture? _top;
    private ITexture? _layer;
    private GouttesGlassWindow? _window;
    private float _glassTexel;
    private float _aspect;
    private long _heightFor = long.MinValue;
    private readonly ITexture?[] _environment = new ITexture?[6];
    private ITexture? _waterA;
    private ITexture? _waterB;
    private IBuffer? _waterRaw;
    private IBuffer? _impacts;
    private IBuffer? _drops;
    private IBuffer? _cells;
    private IBuffer? _wipe;
    private GouttesLensFilm? _film;
    private GouttesCpuThread? _cpu;
    private Mutex? _captureTurn;
    private GouttesSettings _settings;
    private GouttesGlass? _glassShape;
    private int _waterSize;
    private long _uploaded = -1;
    private GouttesCpuFrame _last = GouttesCpuFrame.Empty;

    public override string Id => SceneId;

    // Volontairement sans traduction : la scène reste hors de l'interface, donc hors des fichiers de traduction.
    public override string Title => "Gouttes d'eau";

    public override string Subtitle => "Benchmark 2.0 : essai hors de la passe normale";

    public override bool HasOverlay => _film is not null;

    /// <summary>Capture seulement : chaque image attend le pas exact du processeur. Jamais pendant une mesure, où le rendu n'attend rien.</summary>
    internal bool WaitForCpu { get; init; } = VilleDevelopment.IsCapture && !GouttesDevelopment.IsRemoved("attente");

    public override void Load(SceneContext context)
    {
        // Même tour que la ville : une seule capture lourde à la fois sur la machine.
        _captureTurn = VilleDevelopment.TakeCaptureTurn();
        _settings = GouttesSettings.For(context.Light);
        _glassShape = new GouttesGlass();
        var device = context.Device;
        var vs = context.Shaders.Get("common.hlsli", "FullscreenVS", "vs_5_0");
        _pipeline = device.CreatePipeline(new GraphicsPipelineDesc(
            "Gouttes : lumière dans l'eau",
            vs,
            context.Shaders.Get("gouttes_scene.hlsl", "GouttesPS", "ps_5_0", context.Defines),
            [],
            BlendMode.Opaque,
            DepthMode.None,
            CullMode.None,
            [PixelFormat.Rgba16Float, PixelFormat.Rg16Float]));
        _unpack = device.CreatePipeline(new GraphicsPipelineDesc(
            "Gouttes : grille d'eau",
            vs,
            context.Shaders.Get("gouttes_scene.hlsl", "GouttesUnpackPS", "ps_5_0", context.Defines),
            [],
            BlendMode.Opaque,
            DepthMode.None,
            CullMode.None,
            [PixelFormat.Rgba16Float, PixelFormat.Rgba16Float]));

        _boxesPipeline = device.CreatePipeline(PostProcess.Fullscreen(
            "Gouttes : boîtes des impacts",
            vs,
            context.Shaders.Get("gouttes_scene.hlsl", "GouttesBoxesPS", "ps_5_0", context.Defines),
            PixelFormat.Rgba32Float,
            BlendMode.Opaque));
        _boxes = device.CreateTexture(TextureDesc.Target(4 * GouttesCpuFrame.MaxImpacts, 1, PixelFormat.Rgba32Float, "Gouttes : boîtes des impacts"));

        // Fond tracé (alpha : flou en pixels), puis filtré dans les seules zones floues et composé avec la couche de la vitre.
        _traced = device.CreateTexture(TextureDesc.Target(context.Size.Width, context.Size.Height, PixelFormat.Rgba16Float, "Gouttes : fond tracé"));
        _composite = device.CreatePipeline(PostProcess.Fullscreen(
            "Gouttes : composition",
            vs,
            context.Shaders.Get("gouttes_filter.hlsl", "GouttesCompositePS", "ps_5_0", context.Defines),
            PixelFormat.Rgba16Float,
            BlendMode.Opaque));

        // L'eau posée sur la vitre : carte de hauteur sur la part visible du verre, maxima par tuile, couche de la vitre et ses niveaux.
        _aspect = context.Size.Aspect;
        _window = GouttesGlassWindow.Compute(_aspect);
        _glassTexel = context.Light ? 0.005f : 0.0025f;
        var texelsU = (int)MathF.Ceiling(_window.Width / _glassTexel);
        var texelsV = (int)MathF.Ceiling(_window.Height / _glassTexel);
        _height = device.CreateTexture(TextureDesc.Target(texelsU, texelsV, PixelFormat.R32Float, "Gouttes : eau sur la vitre"));
        _top = device.CreateTexture(TextureDesc.Target((texelsU + TopTile - 1) / TopTile, (texelsV + TopTile - 1) / TopTile, PixelFormat.R32Float, "Gouttes : eau sur la vitre, maxima"));
        _layer = device.CreateTexture(TextureDesc.Target(context.Size.Width, context.Size.Height, PixelFormat.Rgba16Float, "Gouttes : couche de la vitre", LayerMips));
        _heightPipeline = device.CreatePipeline(PostProcess.Fullscreen(
            "Gouttes : eau sur la vitre",
            vs,
            context.Shaders.Get("gouttes_scene.hlsl", "GouttesHeightPS", "ps_5_0", context.Defines),
            PixelFormat.R32Float,
            BlendMode.Opaque));
        _topPipeline = device.CreatePipeline(PostProcess.Fullscreen(
            "Gouttes : eau sur la vitre, maxima",
            vs,
            context.Shaders.Get("gouttes_scene.hlsl", "GouttesTopPS", "ps_5_0", context.Defines),
            PixelFormat.R32Float,
            BlendMode.Opaque));
        _glassPipeline = device.CreatePipeline(PostProcess.Fullscreen(
            "Gouttes : couche de la vitre",
            vs,
            context.Shaders.Get("gouttes_scene.hlsl", "GouttesGlassPS", "ps_5_0", context.Defines),
            PixelFormat.Rgba16Float,
            BlendMode.Opaque));
        _layerDown = device.CreatePipeline(PostProcess.Fullscreen(
            "Gouttes : couche de la vitre, réduction",
            vs,
            context.Shaders.Get("gouttes_filter.hlsl", "GouttesLayerDownPS", "ps_5_0", context.Defines),
            PixelFormat.Rgba16Float,
            BlendMode.Opaque));

        _waterSize = context.Light ? 512 : 1024;
        _waterA = device.CreateTexture(TextureDesc.Target(_waterSize, _waterSize, PixelFormat.Rgba16Float, "Gouttes : hauteur et pente de l'eau"));
        _waterB = device.CreateTexture(TextureDesc.Target(_waterSize, _waterSize, PixelFormat.Rgba16Float, "Gouttes : courbure de l'eau"));
        _waterRaw = device.CreateBuffer(new BufferDesc(_waterSize * (long)_waterSize * 2L, BufferUsage.Structured, 4, "Gouttes : grille d'eau du processeur"));
        _impacts = device.CreateBuffer(new BufferDesc(2L * GouttesCpuFrame.MaxImpacts * 16L, BufferUsage.Structured, 16, "Gouttes : impacts"));
        _drops = device.CreateBuffer(new BufferDesc(2L * GouttesGlass.MaxRecords * 16L, BufferUsage.Structured, 16, "Gouttes : gouttes de la vitre"));
        _cells = device.CreateBuffer(new BufferDesc(_glassShape.CellsU * (long)_glassShape.CellsV * GouttesGlass.Slots * 4L, BufferUsage.Structured, 4, "Gouttes : cases de la vitre"));
        _wipe = device.CreateBuffer(new BufferDesc(_glassShape.WipeU * (long)_glassShape.WipeV * 4L, BufferUsage.Structured, 4, "Gouttes : buée essuyée et film des traînées"));
        var clear = new ColorF(0f, 0f, 0f, 0f);
        context.Commands.Clear(_waterA, clear);
        context.Commands.Clear(_waterB, clear);
        context.Commands.Clear(_boxes, clear);
        context.Commands.Clear(_height, clear);
        context.Commands.Clear(_top, clear);
        for (var mip = 0; mip < LayerMips; mip++)
        {
            context.Commands.Clear(_layer, clear, mip);
        }

        // Vitre vide tant que le processeur n'a rien publié.
        context.Commands.UpdateBuffer<uint>(_cells, new uint[_glassShape.CellsU * _glassShape.CellsV * GouttesGlass.Slots]);
        context.Commands.UpdateBuffer<uint>(_wipe, new uint[_glassShape.WipeU * _glassShape.WipeV]);
        BakeEnvironment(context, vs);
        if (!GouttesDevelopment.IsRemoved("film"))
        {
            _film = new GouttesLensFilm(context, GouttesLook.Film);
        }

        // Le fil du processeur part en dernier : le chargement n'entre pas dans sa charge.
        if (!GouttesDevelopment.IsRemoved("processeur"))
        {
            _cpu = new GouttesCpuThread(context.Light, GouttesCpuThread.DefaultWorkers(context.Light));
            _cpu.SetInput(0.0);
            _cpu.Start();
            _cpu.AcquireExact(0.0);
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"gouttes : {_settings.Rays} rayons par pixel, {_settings.MarchSteps} pas de marche au plus, eau {_waterSize} × {_waterSize}, vitre de {_window.U0:0.0} à {_window.U1:0.0} cm sur {_window.V0:0.0} à {_window.V1:0.0} cm en {texelsU} × {texelsV}, {(_cpu is null ? "sans processeur" : _cpu.Workers + " fils de calcul")}"));
    }

    public override SceneState Evaluate(double time) => new(GouttesCamera.At(time), GouttesLook.GradeAt(time))
    {
        // Pas d'anticrénelage temporel : rien ne suit le mouvement d'un point vu à travers une goutte ; les rayons par pixel le remplacent.
        Temporal = false,
        NearPlane = GouttesCamera.NearPlane,
        FarPlane = GouttesCamera.FarPlane,
        SunDirection = GouttesWorld.SunDirection,
    };

    public override void Render(SceneContext context)
    {
        var frame = context.Frame;
        var cmd = context.Commands;
        _cpu?.SetInput(frame.Time);
        if (_cpu is not null)
        {
            _last = WaitForCpu ? _cpu.AcquireExact(frame.Time) : _cpu.Acquire();
        }

        var cpu = _last;
        var constants = Constants(context, frame.Time, cpu);
        if (cpu.HasData && cpu.Sequence != _uploaded)
        {
            cmd.UpdateBuffer<uint>(_waterRaw!, cpu.Water);
            cmd.UpdateBuffer<uint>(_cells!, cpu.Cells);
            cmd.UpdateBuffer<uint>(_wipe!, cpu.Wipe);
            if (cpu.ImpactCount > 0)
            {
                cmd.UpdateBuffer<Vector4>(_impacts!, cpu.Impacts.AsSpan(0, 2 * cpu.ImpactCount));
            }

            if (cpu.DropCount > 0)
            {
                cmd.UpdateBuffer<Vector4>(_drops!, cpu.Drops.AsSpan(0, 2 * cpu.DropCount));
            }

            _uploaded = cpu.Sequence;

            // Grille dépliée une fois par état neuf : hauteur, pentes, courbures.
            cmd.SetRenderTargets([_waterA!, _waterB!], null);
            cmd.SetPipeline(_unpack!);
            cmd.SetConstants(1, constants);
            cmd.SetBuffer(6, _waterRaw);
            cmd.Draw(3);
            cmd.SetBuffer(6, null);
        }

        // Boîtes des impacts pour la pose de cette image.
        cmd.SetRenderTarget(_boxes!);
        cmd.SetPipeline(_boxesPipeline!);
        cmd.SetConstants(1, constants);
        cmd.SetBuffer(2, _impacts);
        cmd.Draw(3);
        cmd.SetBuffer(2, null);

        // Le fond : tout, sauf l'eau posée sur la vitre.
        cmd.SetRenderTargets([_traced!, context.Post.Velocity], null);
        cmd.SetPipeline(_pipeline!);
        cmd.SetConstants(1, constants);
        cmd.SetTexture(0, _waterA);
        cmd.SetTexture(1, _waterB);
        cmd.SetBuffer(2, _impacts);
        BindEnvironment(cmd);
        cmd.SetTexture(11, _boxes);
        context.DrawFullscreenInBands(_settings.Bands);
        cmd.SetTexture(0, null);
        cmd.SetTexture(1, null);
        cmd.SetBuffer(2, null);
        cmd.SetTexture(11, null);

        if (constants.GlassLook.W > 0.5f)
        {
            // Carte de l'eau sur la vitre, refaite pour chaque état neuf du processeur.
            if (cpu.Sequence != _heightFor)
            {
                _heightFor = cpu.Sequence;
                cmd.SetRenderTarget(_height!);
                cmd.SetPipeline(_heightPipeline!);
                cmd.SetConstants(1, constants);
                cmd.SetBuffer(3, _drops);
                cmd.SetBuffer(4, _cells);
                cmd.SetBuffer(5, _wipe);
                DrawInBands(cmd, _height!.Desc.Width, _height.Desc.Height, 4);
                cmd.SetBuffer(3, null);
                cmd.SetBuffer(4, null);
                cmd.SetBuffer(5, null);

                cmd.SetRenderTarget(_top!);
                cmd.SetPipeline(_topPipeline!);
                cmd.SetConstants(1, constants);
                cmd.SetTexture(14, _height);
                cmd.Draw(3);
                cmd.SetTexture(14, null);
            }

            // Couche de la vitre, puis ses niveaux réduits.
            cmd.SetRenderTarget(_layer!);
            cmd.SetPipeline(_glassPipeline!);
            cmd.SetConstants(1, constants);
            BindEnvironment(cmd);
            cmd.SetTexture(14, _height);
            cmd.SetTexture(15, _top);
            context.DrawFullscreenInBands(4);
            cmd.SetTexture(14, null);
            cmd.SetTexture(15, null);
            for (var mip = 1; mip < LayerMips; mip++)
            {
                cmd.SetRenderTarget(_layer!, null, mip);
                cmd.SetPipeline(_layerDown!);
                cmd.SetTexture(1, _layer, mip - 1);
                cmd.Draw(3);
            }

            cmd.SetTexture(1, null);
        }

        UnbindEnvironment(cmd);
        cmd.SetRenderTarget(context.Post.HdrColor);
        cmd.SetPipeline(_composite!);
        cmd.SetConstants(1, constants);
        cmd.SetTexture(0, _traced);
        cmd.SetTexture(1, _layer);
        cmd.Draw(3);
        cmd.SetTexture(0, null);
        cmd.SetTexture(1, null);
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
            _unpack?.Dispose();
            _boxesPipeline?.Dispose();
            _boxes?.Dispose();
            _traced?.Dispose();
            _composite?.Dispose();
            _heightPipeline?.Dispose();
            _topPipeline?.Dispose();
            _glassPipeline?.Dispose();
            _layerDown?.Dispose();
            _height?.Dispose();
            _top?.Dispose();
            _layer?.Dispose();
            foreach (var level in _environment)
            {
                level?.Dispose();
            }

            _waterA?.Dispose();
            _waterB?.Dispose();
            _waterRaw?.Dispose();
            _impacts?.Dispose();
            _drops?.Dispose();
            _cells?.Dispose();
            _wipe?.Dispose();
            _film?.Dispose();
            _captureTurn?.ReleaseMutex();
            _captureTurn?.Dispose();
        }

        base.Dispose(disposing);
    }

    private static void DrawInBands(ICommandList cmd, int width, int height, int bands)
    {
        for (var i = 0; i < bands; i++)
        {
            cmd.SetScissor(0, height * i / bands, width, height * (i + 1) / bands);
            cmd.Draw(3);
            if (i < bands - 1)
            {
                cmd.Flush();
            }
        }

        cmd.SetScissor(0, 0, width, height);
    }

    private void BindEnvironment(ICommandList cmd)
    {
        for (var level = 0; level < _environment.Length; level++)
        {
            cmd.SetTexture(EnvironmentSlots[level], _environment[level]);
        }
    }

    private static void UnbindEnvironment(ICommandList cmd)
    {
        foreach (var slot in EnvironmentSlots)
        {
            cmd.SetTexture(slot, null);
        }
    }

    /// <summary>
    /// Le lointain ne bouge pas : précalculé une fois, à six flous, pour les reflets et ce que les gouttes réfractent. Les quatre premiers
    /// niveaux sont calculés exactement ; les deux plus flous, par moyenne du niveau précédent sur un disque.
    /// </summary>
    private void BakeEnvironment(SceneContext context, ShaderCode vs)
    {
        using var pipeline = context.Device.CreatePipeline(PostProcess.Fullscreen(
            "Gouttes : lointain",
            vs,
            context.Shaders.Get("gouttes_scene.hlsl", "GouttesEnvPS", "ps_5_0", context.Defines),
            PixelFormat.Rgba16Float,
            BlendMode.Opaque));
        using var blurPipeline = context.Device.CreatePipeline(PostProcess.Fullscreen(
            "Gouttes : lointain, flou large",
            vs,
            context.Shaders.Get("gouttes_scene.hlsl", "GouttesEnvBlurPS", "ps_5_0", context.Defines),
            PixelFormat.Rgba16Float,
            BlendMode.Opaque));
        var cmd = context.Commands;
        var width = context.Light ? 2048 : 4096;
        for (var level = 0; level < _environment.Length; level++)
        {
            // Hauteurs de -1,2 rad (le bassin vu de la vitre, sous l'horizon) à pi / 2, même pas angulaire qu'en azimut.
            var height = (int)MathF.Ceiling(width * 2.7708f / MathF.Tau);
            var texture = context.Device.CreateTexture(TextureDesc.Target(width, height, PixelFormat.Rgba16Float, "Gouttes : lointain " + level));
            _environment[level] = texture;
            var blur = EnvironmentBlur[level];
            var added = level < 4 ? 0f : MathF.Sqrt((blur * blur) - (EnvironmentBlur[level - 1] * EnvironmentBlur[level - 1]));
            var constants = Constants(context, 0f, GouttesCpuFrame.Empty) with
            {
                PixelInfo = new Vector4(MathF.Tau / width, 0f, GouttesLook.RayClamp, context.Light ? 1f : 0f),
                Spare = new Vector4(blur, added, 0f, 0f),
                GlassLook = Vector4.Zero,
            };
            cmd.SetRenderTarget(texture);
            cmd.SetPipeline(level < 4 ? pipeline : blurPipeline);
            cmd.SetConstants(1, constants);
            if (level >= 4)
            {
                cmd.SetTexture(7, _environment[level - 1]);
            }

            cmd.Draw(3);
            cmd.SetTexture(7, null);
            cmd.Flush();

            // Deux niveaux par finesse : un flou large lu dans une carte trop grossière dessine des carrés dans les reflets.
            width = level is 1 or 3 or 4 ? width / 2 : width;
        }
    }

    private GouttesConstants Constants(SceneContext context, float time, GouttesCpuFrame cpu)
    {
        var (focus, aperture) = GouttesCamera.LensAt(time);
        var slow = GouttesWorld.SlowAt(time);
        var physical = (float)GouttesWorld.PhysicalTime(time);
        var pixelAngle = 2f / (context.Frame.Proj.M22 * context.Size.Height);
        var glass = _glassShape!;
        var window = _window!;
        var has = cpu.HasData;
        var texelsU = MathF.Ceiling(window.Width / _glassTexel);
        var texelsV = MathF.Ceiling(window.Height / _glassTexel);
        return new GouttesConstants(
            new Vector4(focus, aperture, GouttesCamera.ShutterSeconds * slow, _settings.Rays),
            new Vector4(physical, slow, _settings.MarchSteps, has ? 1f : 0f),
            new Vector4(GouttesWorld.GridOrigin.X, GouttesWorld.GridOrigin.Y, GouttesWorld.GridSize, _waterSize),
            new Vector4(MathF.Min(has ? cpu.MinHeight : 0f, -0.004f), MathF.Max(has ? cpu.MaxHeight : 0f, 0.004f), GouttesWorld.WaterDepth, has && !GouttesDevelopment.IsRemoved("impacts") ? cpu.ImpactCount : 0),
            new Vector4(GouttesWorld.PanelFootZ, MathF.Sin(GouttesWorld.PanelTilt), MathF.Cos(GouttesWorld.PanelTilt), GouttesWorld.PanelEdgeX),
            new Vector4(GouttesWorld.PanelWidth, GouttesWorld.PanelHeight, GouttesGlass.CellSize, glass.CellsU),
            new Vector4(glass.CellsV, GouttesGlass.Slots, has ? cpu.DropCount : 0, glass.WipeU),
            new Vector4(glass.WipeV, GouttesGlass.WipeTexel, GouttesLook.Mist, physical),
            GouttesLook.SunLight,
            GouttesLook.Sky,
            GouttesLook.Water,
            GouttesLook.Ambient,
            new Vector4(pixelAngle, aperture / focus, GouttesLook.RayClamp, context.Light ? 1f : 0f),
            Vector4.Zero,
            new Vector4(window.U0, window.V0, texelsU * _glassTexel, texelsV * _glassTexel),
            new Vector4(texelsU, texelsV, _glassTexel, TopTile),
            new Vector4(context.Light ? 2f : 4f, GouttesLook.GlassVeil, GouttesLook.Mist, GouttesGlassWindow.VisibleAt(time, _aspect) ? 1f : 0f));
    }
}

/// <summary>Constantes des gouttes (registre b1), dans l'ordre du cbuffer GouttesConstants de gouttes_constants.hlsli.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GouttesConstants(
    Vector4 Lens,
    Vector4 Clock,
    Vector4 Grid,
    Vector4 GridRange,
    Vector4 Panel,
    Vector4 PanelSize,
    Vector4 PanelGrid,
    Vector4 Mist,
    Vector4 SunLight,
    Vector4 Sky,
    Vector4 WaterLook,
    Vector4 Ambient,
    Vector4 PixelInfo,
    Vector4 Spare,
    Vector4 GlassBox,
    Vector4 GlassTexels,
    Vector4 GlassLook);

/// <summary>
/// Travail de la carte par pixel : rayons par pixel (pupille, pose), pas de marche au plus par segment, bandes contre le TDR. Mode léger :
/// deux rayons, marche plus courte. MAUS_GOUTTES_RAYONS=n impose le nombre de rayons (essais de budget seulement).
/// </summary>
internal readonly record struct GouttesSettings(int Rays, int MarchSteps, int Bands)
{
    public static GouttesSettings For(bool light)
    {
        var settings = light ? new GouttesSettings(2, 72, 8) : new GouttesSettings(4, 100, 16);
        return int.TryParse(Environment.GetEnvironmentVariable("MAUS_GOUTTES_RAYONS"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rays) && rays is > 0 and <= 32
            ? settings with { Rays = rays }
            : settings;
    }
}

/// <summary>Réglage d'essai : MAUS_GOUTTES_SANS=processeur,film,impacts enlève ces parties ; « attente » : capture sans attente du pas exact.</summary>
internal static class GouttesDevelopment
{
    private static readonly HashSet<string> Removed = new(
        (Environment.GetEnvironmentVariable("MAUS_GOUTTES_SANS") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    public static bool IsRemoved(string name) => Removed.Contains(name);
}
