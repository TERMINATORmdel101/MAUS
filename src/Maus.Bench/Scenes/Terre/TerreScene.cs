using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;
using Maus.Bench.Scenes.Ville;
using static Maus.Core.Localization.Texts;

namespace Maus.Bench.Scenes.Terre;

/// <summary>
/// Benchmark 2.0 : la Terre vue de l'orbite basse, du jour à la nuit puis à l'aube. Notée ou en démonstration selon la suite
/// (<see cref="Maus.Core.Workshop.Benchmark.BenchmarkSuite"/>), ou seule par « --scene terre ». La carte calcule, pixel par pixel et plusieurs
/// rayons par pixel, la diffusion de la lumière dans l'atmosphère (Rayleigh, Mie, ozone), les nuages en volume avec leurs ombres
/// au sol, le reflet du soleil sur la mer, le relief, les lumières des villes, la lueur de l'air et les éclairs. Le processeur
/// simule à part le vent qui pousse les nuages, les orages et leurs éclairs. Répartition des fichiers et règles : PLAN.md.
/// </summary>
internal sealed class TerreScene : BenchScene
{
    public const string SceneId = "terre";

    /// <summary>Prolongation de la carte du vent au plus, en pas du vent : au-delà (processeur débordé), les nuages attendent.</summary>
    internal const float MaxAhead = 3f;

    private IPipeline? _pipeline;
    private IPipeline? _flowPipeline;
    private ITexture? _surface;
    private ITexture? _relief;
    private ITexture? _lights;
    private ITexture? _clouds;
    private ITexture? _detail;
    private ITexture? _transmittance;
    private ITexture? _flow;
    private ITexture? _storms;
    private IBuffer? _flowCells;
    private IBuffer? _flowBefore;
    private IBuffer? _flashes;
    private TerreLensFilm? _film;
    private TerreCpuThread? _cpu;
    private Mutex? _captureTurn;
    private TerreSettings _settings;
    private int _gridWidth;
    private int _gridHeight;
    private long _uploaded = -1;
    private double _flowTime = double.NaN;
    private double _flowBeforeTime = double.NaN;

    public override string Id => SceneId;

    public override string Title => T("La Terre vue de l'orbite");

    public override string Subtitle => T("Atmosphère : la lumière traverse l'air et les nuages, calculée rayon par rayon");

    public override bool HasOverlay => _film is not null;

    /// <summary>Capture seulement : chaque image attend le pas exact du processeur. Jamais pendant une mesure, où le rendu n'attend rien.</summary>
    internal bool WaitForCpu { get; init; } = VilleDevelopment.IsCapture && !TerreDevelopment.IsRemoved("attente");

    public override IReadOnlyList<string> Files => [TerreTextures.Surface, TerreTextures.Relief, TerreTextures.Lights, TerreTextures.Clouds];

    public override void Load(SceneContext context)
    {
        _captureTurn = VilleDevelopment.TakeCaptureTurn();
        _settings = TerreSettings.For(context.Light);
        var device = context.Device;
        var vs = context.Shaders.Get("common.hlsli", "FullscreenVS", "vs_5_0");
        _pipeline = device.CreatePipeline(new GraphicsPipelineDesc(
            "Terre : orbite",
            vs,
            context.Shaders.Get("terre_orbit.hlsl", "TerrePS", "ps_5_0", context.Defines),
            [],
            BlendMode.Opaque,
            DepthMode.None,
            CullMode.None,
            [PixelFormat.Rgba16Float, PixelFormat.Rg16Float]));
        _flowPipeline = device.CreatePipeline(new GraphicsPipelineDesc(
            "Terre : carte du vent",
            vs,
            context.Shaders.Get("terre_orbit.hlsl", "TerreFlowPS", "ps_5_0", context.Defines),
            [],
            BlendMode.Opaque,
            DepthMode.None,
            CullMode.None,
            [PixelFormat.Rg32Float, PixelFormat.Rg16Float]));

        var skip = context.Light ? 2 : 0;
        _surface = TerreTextures.LoadColor(device, TerreTextures.Surface, skip);
        _relief = TerreTextures.LoadGrayTexture(device, TerreTextures.Relief, skip);
        _lights = TerreTextures.LoadGrayTexture(device, TerreTextures.Lights, context.Light ? 1 : 0);
        _clouds = TerreTextures.LoadGrayTexture(device, TerreTextures.Clouds, 0);
        _detail = TerreTextures.CreateDetail(device);
        _transmittance = TerreAtmosphere.CreateLut(device);
        _flashes = device.CreateBuffer(new BufferDesc(TerreWeather.MaxFlashes * 2 * 16L, BufferUsage.Structured, 16, "Terre : éclairs"));
        if (!TerreDevelopment.IsRemoved("film"))
        {
            _film = new TerreLensFilm(context, TerreLook.Film);
        }

        // Le fil du processeur part en dernier : le chargement n'entre pas dans sa charge.
        if (!TerreDevelopment.IsRemoved("processeur"))
        {
            _cpu = new TerreCpuThread(context.Light, VilleCpuThread.DefaultWorkers(context.Light), capture: WaitForCpu || VilleDevelopment.IsCapture);
            _gridWidth = _cpu.GridWidth;
            _gridHeight = _cpu.GridHeight;
            _cpu.SetInput(0.0);
            _cpu.Start();
            _cpu.AcquireExact(0.0);
        }
        else
        {
            _gridWidth = 4;
            _gridHeight = 2;
        }

        const int cellBytes = TerreWeather.CellWords * sizeof(uint);
        _flowCells = device.CreateBuffer(new BufferDesc(_gridWidth * _gridHeight * (long)cellBytes, BufferUsage.Structured, cellBytes, "Terre : vent et orages"));
        _flowBefore = device.CreateBuffer(new BufferDesc(_gridWidth * _gridHeight * (long)cellBytes, BufferUsage.Structured, cellBytes, "Terre : vent et orages, carte d'avant"));
        _flow = device.CreateTexture(TextureDesc.Target(_gridWidth, _gridHeight, PixelFormat.Rg32Float, "Terre : carte du vent"));
        _storms = device.CreateTexture(TextureDesc.Target(_gridWidth, _gridHeight, PixelFormat.Rg16Float, "Terre : carte des orages"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"terre : {_settings.Rays} rayons par pixel, {_settings.AirSamples} pas d'air, {_settings.CloudSteps} pas de nuages au plus, vent {_gridWidth} × {_gridHeight}"));
    }

    public override SceneState Evaluate(double time) => new(TerreCamera.At(time), TerreLook.GradeAt(time))
    {
        // Pas d'anticrénelage temporel : les éclairs et les nuages qui défilent laisseraient des traînées ; les rayons par pixel
        // le remplacent.
        Temporal = false,
        NearPlane = TerreCamera.NearPlane,
        FarPlane = TerreCamera.FarPlane,
        SunDirection = TerreCamera.SunDirection(time),
        SunColor = Vector3.One,
    };

    public override void Render(SceneContext context)
    {
        var frame = context.Frame;
        var cmd = context.Commands;
        _cpu?.SetInput(frame.Time);
        var cpu = _cpu is null ? TerreCpuFrame.Empty : WaitForCpu ? _cpu.AcquireExact(frame.Time) : _cpu.Acquire();
        if (cpu.HasFlow && cpu.FlowVersion != _uploaded)
        {
            (_flowCells, _flowBefore) = (_flowBefore, _flowCells);
            (_flowTime, _flowBeforeTime) = (cpu.FlowTime, _flowTime);
            cmd.UpdateBuffer<uint>(_flowCells!, cpu.Cells);
            _uploaded = cpu.FlowVersion;
        }

        if (cpu.FlashCount > 0)
        {
            cmd.UpdateBuffer<Vector4>(_flashes!, cpu.Flashes.AsSpan(0, cpu.FlashCount * 2));
        }

        var pixelAngle = 2f / (frame.Proj.M22 * context.Size.Height);
        var constants = new TerreConstants(
            new Vector4(TerreAtmosphere.GroundRadius, TerreAtmosphere.TopRadius, TerreClouds.Base, TerreClouds.MaxTop),
            new Vector4(_settings.AirSamples, _settings.CloudSteps, _settings.Rays, TerreClouds.Extinction),
            TerreAtmosphere.Rayleigh,
            TerreAtmosphere.Mie,
            TerreAtmosphere.Ozone with { W = TerreLook.SunIrradiance },
            new Vector4(cpu.HasFlow ? 1f : 0f, cpu.FlashCount, pixelAngle, frame.Time),
            new Vector4(TerreLook.NightLights, TerreLook.Airglow, TerreLook.Stars, TerreLook.Lightning),
            new Vector4(_gridWidth, _gridHeight, TerreLook.ReliefKm, TerreTextures.SeaBelow / 255f),
            new Vector4(TerreCamera.MoonDirection, TerreDevelopment.IsRemoved("lune") ? 0f : TerreLook.Moonlight),
            new Vector4(FlowAhead(frame.Time, _flowTime, _flowBeforeTime), 0f, 0f, 0f));

        // Carte du vent à l'instant de l'image : des tampons du processeur vers deux textures, lues ensuite avec filtrage par la passe principale.
        if (cpu.HasFlow)
        {
            cmd.SetRenderTargets([_flow!, _storms!], null);
            cmd.SetPipeline(_flowPipeline!);
            cmd.SetConstants(1, constants);
            cmd.SetBuffer(7, _flowCells);
            cmd.SetBuffer(9, _flowBefore);
            cmd.Draw(3);
            cmd.SetBuffer(7, null);
            cmd.SetBuffer(9, null);
        }

        cmd.SetRenderTargets([context.Post.HdrColor, context.Post.Velocity], null);
        cmd.SetPipeline(_pipeline!);
        cmd.SetConstants(1, constants);
        cmd.SetTexture(0, _surface);
        cmd.SetTexture(1, _relief);
        cmd.SetTexture(2, _lights);
        cmd.SetTexture(3, _clouds);
        cmd.SetTexture(4, _detail);
        cmd.SetTexture(5, _transmittance);
        cmd.SetTexture(6, _flow);
        cmd.SetTexture(10, _storms);
        cmd.SetBuffer(8, _flashes);
        context.DrawFullscreenInBands(_settings.Bands);
        for (var slot = 0; slot <= 6; slot++)
        {
            cmd.SetTexture(slot, null);
        }

        cmd.SetTexture(10, null);
        cmd.SetBuffer(8, null);
    }

    /// <summary>
    /// De combien prolonger la dernière carte du vent jusqu'à l'instant de l'image, en écarts entre les deux dernières. Rien avec une
    /// seule carte, ni après un saut du temps : l'écart ne dirait plus où vont les nuages.
    /// </summary>
    internal static float FlowAhead(double time, double latest, double before)
    {
        var step = latest - before;
        return step is > 0.0 and <= 1.0 ? (float)Math.Clamp((time - latest) / step, 0.0, MaxAhead) : 0f;
    }

    public override void RenderOverlay(SceneContext context, ITexture target)
    {
        if (_film is not null)
        {
            _film.Look = TerreLook.FilmAt(context.Frame.Time);
            _film.Draw(context.Commands, target);
        }
    }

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
            _flowPipeline?.Dispose();
            _surface?.Dispose();
            _relief?.Dispose();
            _lights?.Dispose();
            _clouds?.Dispose();
            _detail?.Dispose();
            _transmittance?.Dispose();
            _flow?.Dispose();
            _storms?.Dispose();
            _flowCells?.Dispose();
            _flowBefore?.Dispose();
            _flashes?.Dispose();
            _film?.Dispose();
            _captureTurn?.ReleaseMutex();
            _captureTurn?.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Constantes de la Terre (registre b1), dans l'ordre du cbuffer TerreConstants de terre_common.hlsli.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct TerreConstants(
    Vector4 Planet,
    Vector4 March,
    Vector4 Rayleigh,
    Vector4 Mie,
    Vector4 Ozone,
    Vector4 Weather,
    Vector4 Glow,
    Vector4 Grid,
    Vector4 Moon,
    Vector4 Wind);

/// <summary>Couche de nuages (km) et extinction (par km au plus dense).</summary>
internal static class TerreClouds
{
    public const float Base = 1.2f;
    public const float MaxTop = 16f;
    public const float Extinction = 4.5f;
}

/// <summary>
/// Travail de la carte par pixel : rayons par pixel, pas de la marche dans l'air et dans les nuages. Mode léger : un rayon, moins de
/// pas. MAUS_TERRE_RAYONS=n impose le nombre de rayons (essais de budget seulement).
/// </summary>
internal readonly record struct TerreSettings(int Rays, int AirSamples, int CloudSteps, int Bands)
{
    public static TerreSettings For(bool light)
    {
        var settings = light ? new TerreSettings(1, 16, 24, 8) : new TerreSettings(5, 64, 96, 16);
        return int.TryParse(Environment.GetEnvironmentVariable("MAUS_TERRE_RAYONS"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rays) && rays is > 0 and <= 16
            ? settings with { Rays = rays }
            : settings;
    }
}

/// <summary>
/// Réglage d'essai : MAUS_TERRE_SANS=processeur,film,lune enlève ces parties ; « attente » : capture sans attente du pas exact.
/// </summary>
internal static class TerreDevelopment
{
    private static readonly HashSet<string> Removed = new(
        (Environment.GetEnvironmentVariable("MAUS_TERRE_SANS") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    public static bool IsRemoved(string name) => Removed.Contains(name);
}
