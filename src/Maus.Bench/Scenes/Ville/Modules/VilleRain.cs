using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;
using Maus.Bench.Render;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Pluie : gouttes calculées par la carte d'après le temps seul, éclairées par les vraies sources selon l'angle de vue, nettes à la mise
/// au point et floues près de l'objectif ; voiles en profondeur ; éclaboussures sur tout ce qui regarde le ciel ; gouttes et rideaux d'eau
/// qui tombent des stores, des balcons, des enseignes et des corniches ; ronds de pluie dans l'eau des trous et des flaques, pétillement du
/// sol, filets sur les façades. L'eau est un miroir que les ondulations du processeur bercent (ville_water.hlsli) ; ses ronds sont posés ici,
/// après l'anticrénelage, qui les effaçait (WaterRings). Les couronnes viennent des impacts tirés par la carte et, près de la caméra, de
/// ceux que publie le processeur (<see cref="VilleCpuFrame"/>) ; sans lui, l'image reste juste. L'eau au sol passe avant l'objectif
/// (<see cref="Water"/>), tout ce qui tombe après lui.
/// </summary>
internal sealed class VilleRain : IVilleModule, IVilleCompute, IVilleOverlay
{
    private const int DropStride = 48;
    private const int HitStride = 16;
    private const int BlurLevels = 4;
    private const float HitLife = 0.68f;

    // Durée de vie supposée d'un impact publié : VilleCpuFrame ne donne que l'âge, de 0 à 1.
    private const float CpuImpactLife = 0.35f;

    // Demi-pose pour la pluie : la longueur d'une strie est le chemin de la goutte pendant la pose de la caméra (1/48 s), 15 à 20 cm à
    // la vitesse limite. Plus longue, la pluie fait des aiguilles qui rayent l'image.
    private const float HalfPose = VilleCamera.Shutter / 2f;

    // Pétillement du sol sous l'averse (ville_rain_ground.hlsl, ImpactFizz) : part du reflet que l'eau renvoie déjà à cet endroit.
    private const float FizzStrength = 1.2f;

    // Rideaux d'eau : 3 × 8 cases par rideau (ville_rain_curtain.hlsl), effacés au-delà de cette distance (m).
    private const int CurtainCells = 24;
    private const float CurtainReach = 40f;

    // Réglage d'essai, comme MAUS_VILLE_SANS : MAUS_VILLE_PLUIE_SANS=stries,voiles,rideaux,couronnes,gouttelettes,anneaux,ruissellement
    // retire une partie de la pluie, pour voir ce que chacune met à l'image. Sans effet sur rien d'autre.
    private static readonly HashSet<string> Removed = new(
        (Environment.GetEnvironmentVariable("MAUS_VILLE_PLUIE_SANS") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    private readonly ITexture[] _blur = new ITexture[BlurLevels];
    private int _drops;
    private int _nearDrops;
    private int _midDrops;
    private int _drips;
    private int _hits;
    private int _nearHits;
    private int _alleyLights;
    private int _curtains;
    private Vector2 _windTravel;
    private Vector2 _cameraVelocity;
    private IBuffer? _dropBuffer;
    private IBuffer? _hitBuffer;
    private IBuffer? _dripBuffer;
    private IBuffer? _impacts;
    private IBuffer? _alleyBuffer;
    private IBuffer? _curtainBuffer;
    private ITexture? _airLight;
    private ITexture? _shelter;
    private ITexture? _streakTile;
    private ITexture? _drizzleTile;
    private ITexture? _flowTile;
    private ITexture? _sceneCopy;
    private IComputePipeline? _simulate;
    private IComputePipeline? _simulateHits;
    private IPipeline? _streaks;
    private IPipeline? _crowns;
    private IPipeline? _spatter;
    private IPipeline? _curtain;
    private IPipeline? _rings;
    private IPipeline? _runoff;
    private IPipeline? _down;
    private IPipeline? _veil;
    private IPipeline? _veilUp;

    public VilleRain() => Water = new GroundWater(this);

    public string Name => "pluie";

    /// <summary>
    /// L'eau au sol et sur les murs, à ranger avant l'objectif : il la floute avec ce qui la porte. Dessinée après lui, elle s'arrêtait net au
    /// contour d'un poteau proche, au milieu de son bord doux.
    /// </summary>
    public IVilleModule Water { get; }

    public void Load(VilleLoad load)
    {
        var device = load.Device;
        var light = load.Light;
        // Groupes moyen (6,5 à 33 m) et lointain (26 à 100 m) : assez de gouttes pour que les cônes des lampadaires et l'air devant les
        // enseignes se remplissent d'une vraie pluie, une à une, et non d'un seul voile. Le groupe proche, réglé à part, ne change pas.
        _nearDrops = light ? 1_500 : 4_500;
        _midDrops = light ? 14_000 : 224_000;
        _drops = _nearDrops + _midDrops + (light ? 12_000 : 168_000);

        // Impacts tirés : ceux du carré devant la caméra (1 à 15 m, posés sur ce qu'ils touchent), puis ceux des bandes de la rue et de
        // la ruelle, en nombre fixe.
        _nearHits = light ? 3_500 : 40_000;
        _hits = _nearHits + (light ? 4_000 : 16_000);

        // Bords d'où l'eau tombe : gouttes jusqu'au sol, à la suite de celles des enseignes et des lampadaires, et rideaux d'eau. Sous
        // les mêmes pièces, à l'abri, il ne pleut pas.
        var overhangs = VilleRainAssets.CreateOverhangs(load.Layout, light);
        var edges = VilleRainAssets.CreateEdges(overhangs);
        _shelter = VilleRainAssets.CreateShelter(device, overhangs);
        Vector4[] drips = [.. VilleRainAssets.CreateDripSources(load.Layout, light), .. VilleRainAssets.CreateEdgeDrips(edges, light), .. VilleRainAssets.CreateChosenDripSources(load.Layout, light)];
        _drips = drips.Length;
        var curtains = VilleRainAssets.CreateCurtains(edges);
        _curtains = curtains.Length / 3;
        _curtainBuffer = device.CreateBuffer(new BufferDesc(Math.Max(1, curtains.Length) * 16L, BufferUsage.Structured, 16, "Ville : rideaux d'eau"), MemoryMarshal.AsBytes(curtains.AsSpan()));
        var alley = VilleRainAssets.CreateAlleyLights();
        _alleyLights = alley.Length / 2;
        _alleyBuffer = device.CreateBuffer(new BufferDesc(Math.Max(2, alley.Length) * 16L, BufferUsage.Structured, 32, "Ville : lumières de la ruelle pour la pluie"), MemoryMarshal.AsBytes(alley.AsSpan()));
        var dripBytes = MemoryMarshal.AsBytes(drips.AsSpan());
        _dripBuffer = device.CreateBuffer(new BufferDesc(drips.Length * 16L, BufferUsage.Structured, 16, "Ville : filets"), dripBytes);
        _dropBuffer = device.CreateBuffer(new BufferDesc((_drops + _drips) * (long)DropStride, BufferUsage.Structured | BufferUsage.Storage, DropStride, "Ville : gouttes"));
        _hitBuffer = device.CreateBuffer(new BufferDesc((_hits + _drips) * (long)HitStride, BufferUsage.Structured | BufferUsage.Storage, HitStride, "Ville : impacts tirés"));
        _impacts = device.CreateBuffer(new BufferDesc(VilleCpuFrame.MaxImpacts * (long)HitStride, BufferUsage.Structured, HitStride, "Ville : impacts"));

        _airLight = VilleRainAssets.CreateAirLight(device, load.Layout);
        _streakTile = VilleRainAssets.CreateStreakTile(device);
        _drizzleTile = VilleRainAssets.CreateDrizzleTile(device);
        _flowTile = VilleRainAssets.CreateFlowTile(device);

        var size = load.Targets.Size;
        _sceneCopy = device.CreateTexture(TextureDesc.Target(size.Width, size.Height, PixelFormat.Rgba16Float, "Ville : image avant la pluie"));
        var width = load.Targets.HalfSize.Width;
        var height = load.Targets.HalfSize.Height;
        for (var i = 0; i < BlurLevels; i++)
        {
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
            _blur[i] = device.CreateTexture(TextureDesc.Target(width, height, PixelFormat.Rgba16Float, "Ville : flou pour la pluie " + i));
        }

        _simulate = device.CreateComputePipeline(load.Shader("ville_rain.hlsl", "SimulateCS", "cs_5_0"));
        _simulateHits = device.CreateComputePipeline(load.Shader("ville_rain.hlsl", "SimulateHitsCS", "cs_5_0"));
        _streaks = device.CreatePipeline(VilleLoad.Overlay("Ville : stries", load.Shader("ville_rain.hlsl", "StreakVS", "vs_5_0"), load.Shader("ville_rain.hlsl", "StreakPS", "ps_5_0"), [], BlendMode.Premultiplied));
        _crowns = device.CreatePipeline(VilleLoad.Overlay("Ville : couronnes", load.Shader("ville_rain.hlsl", "CrownVS", "vs_5_0"), load.Shader("ville_rain.hlsl", "CrownPS", "ps_5_0"), [], BlendMode.Additive));
        _spatter = device.CreatePipeline(VilleLoad.Overlay("Ville : gouttelettes", load.Shader("ville_rain.hlsl", "SpatterVS", "vs_5_0"), load.Shader("ville_rain.hlsl", "SpatterPS", "ps_5_0"), [], BlendMode.Additive));
        _curtain = device.CreatePipeline(VilleLoad.Overlay("Ville : rideaux d'eau", load.Shader("ville_rain_curtain.hlsl", "CurtainVS", "vs_5_0"), load.Shader("ville_rain_curtain.hlsl", "CurtainPS", "ps_5_0"), [], BlendMode.Premultiplied));

        // Ces passes lisent la profondeur au lieu de la tester : aucune profondeur attachée.
        _rings = device.CreatePipeline(PostProcess.Fullscreen("Ville : anneaux", load.Shader("ville_rain_ground.hlsl", "RingVS", "vs_5_0"), load.Shader("ville_rain_ground.hlsl", "RingPS", "ps_5_0"), PixelFormat.Rgba16Float, BlendMode.Premultiplied));
        _runoff = device.CreatePipeline(load.Resolve("Ville : ruissellement", load.Shader("ville_rain_ground.hlsl", "RunoffPS", "ps_5_0"), BlendMode.Premultiplied));
        _down = device.CreatePipeline(load.Resolve("Ville : réduction pour la pluie", load.Shader("ville_rain_veil.hlsl", "DownPS", "ps_5_0"), BlendMode.Opaque));
        _veil = device.CreatePipeline(load.Resolve("Ville : voiles de pluie", load.Shader("ville_rain_veil.hlsl", "VeilPS", "ps_5_0"), BlendMode.Opaque));
        _veilUp = device.CreatePipeline(load.Resolve("Ville : voiles à l'image", load.Shader("ville_rain_veil.hlsl", "VeilUpPS", "ps_5_0"), BlendMode.Additive));
    }

    public void Compute(VilleFrame frame)
    {
        var cpu = frame.Cpu;
        if (cpu.ImpactCount > 0)
        {
            frame.Commands.UpdateBuffer<VilleImpact>(_impacts!, cpu.Impacts.AsSpan(0, cpu.ImpactCount));
        }

        var time = frame.Constants.Time;
        _windTravel = WindTravel(time);
        _cameraVelocity = CameraVelocity(time);
    }

    private void DrawWater(VilleFrame frame, ITexture target)
    {
        var cmd = frame.Commands;
        var depth = frame.Post.Depth;

        // Gouttes et impacts, ici et non en passe 1 : les lumières de la rue sont posées (t9 à t11), et la profondeur dit où la pluie
        // touche. Aucune profondeur attachée pendant qu'on la lit.
        cmd.SetRenderTarget(target);
        frame.SetModuleConstants(
            new Vector4(_drops, _nearDrops, _nearDrops + _midDrops, _drips),
            new Vector4(_windTravel.X, _windTravel.Y, _cameraVelocity.X, _cameraVelocity.Y),
            new Vector4(_hits, _alleyLights, HalfPose, _nearHits),
            new Vector4(VilleLayout.FacadeX, VilleAlley.XEnd, VilleAlley.ZMin, VilleAlley.ZMax));
        cmd.SetBuffer(2, _dripBuffer);
        cmd.SetTexture(3, _shelter);
        cmd.SetBuffer(5, _alleyBuffer);
        cmd.SetTexture(6, frame.Targets.Normal);
        cmd.SetTexture(8, depth);
        cmd.SetComputePipeline(_simulate!);
        cmd.SetStorageBuffer(0, _dropBuffer);
        cmd.Dispatch((_drops + _drips + 255) / 256, 1, 1);
        cmd.SetComputePipeline(_simulateHits!);
        cmd.SetStorageBuffer(0, _hitBuffer);
        cmd.Dispatch((_hits + _drips + 255) / 256, 1, 1);
        cmd.SetStorageBuffer(0, null);
        cmd.SetBuffer(2, null);
        cmd.SetTexture(3, null);
        cmd.SetTexture(6, null);

        // L'image avant la pluie et ses versions floues : l'eau les déforme, les gouttes les reprennent.
        cmd.CopyTexture(_sceneCopy!, target);
        Reduce(frame);

        // L'eau au sol et sur les murs : avant les gouttes, qui passent devant.
        cmd.SetRenderTarget(target);
        cmd.SetTexture(1, _blur[3]);
        cmd.SetTexture(2, _blur[1]);
        cmd.SetTexture(3, _sceneCopy);
        cmd.SetTexture(4, frame.Targets.Albedo);
        cmd.SetTexture(5, frame.Targets.Normal);
        cmd.SetTexture(6, _flowTile);
        cmd.SetTexture(7, _streakTile);
        cmd.SetTexture(8, depth);
        cmd.SetTexture(0, _shelter);
        cmd.SetPipeline(_runoff!);
        frame.SetModuleConstants(new Vector4(1f, FizzStrength, Removed.Contains("anneaux") ? 0f : 1f, 0f));
        if (!Removed.Contains("ruissellement"))
        {
            cmd.Draw(3);
        }

        // Anneaux des filets qui tombent des bords, là où chaque goutte touche l'eau.
        if (!Removed.Contains("anneaux"))
        {
            cmd.SetPipeline(_rings!);
            cmd.SetBuffer(0, _hitBuffer);
            frame.SetModuleConstants(new Vector4(_hits, 1.1f, 0f, 0f));
            cmd.Draw(6, _drips);
        }

        cmd.SetBuffer(0, null);
        cmd.SetBuffer(5, null);
    }

    /// <summary>Tout ce qui tombe, après l'objectif : la pluie se floute elle-même. Elle se sert des versions floues prises par l'eau.</summary>
    public void DrawOverlay(VilleFrame frame, ITexture target)
    {
        var cmd = frame.Commands;
        var depth = frame.Post.Depth;
        var cpuHits = frame.Cpu.ImpactCount;

        // Voiles en demi-résolution, puis ajoutés à l'image.
        var half = frame.Targets.HalfB;
        cmd.SetRenderTarget(half);
        cmd.SetPipeline(_veil!);
        cmd.SetTexture(1, _blur[3]);
        cmd.SetTexture(2, _airLight);
        cmd.SetTexture(6, _flowTile);
        cmd.SetTexture(7, _drizzleTile);
        cmd.SetTexture(8, depth);
        frame.SetModuleConstants(new Vector4(Removed.Contains("voiles") ? 0f : frame.Shared.Weather.X, 0f, 0f, 0f), new Vector4(_windTravel.X, _windTravel.Y, frame.Shared.Weather.Z, frame.Shared.Weather.W), Lens(frame));
        cmd.Draw(3);

        cmd.SetRenderTarget(target);
        cmd.SetPipeline(_veilUp!);
        cmd.SetTexture(0, half);
        cmd.SetTexture(8, null);
        cmd.Draw(3);

        // Stries, couronnes et gouttelettes : la carte teste la profondeur, plus aucun shader ne doit la lire.
        cmd.SetTexture(0, null);
        cmd.SetTexture(1, null);
        cmd.SetTexture(2, null);
        cmd.SetTexture(6, null);
        cmd.SetRenderTarget(target, depth);
        cmd.SetBuffer(5, _alleyBuffer);
        cmd.SetTexture(4, _blur[3]);
        cmd.SetTexture(7, _blur[1]);
        if (_curtains > 0 && !Removed.Contains("rideaux"))
        {
            cmd.SetBuffer(0, _curtainBuffer);
            cmd.SetPipeline(_curtain!);
            frame.SetModuleConstants(new Vector4(HalfPose, _alleyLights, 1f, CurtainReach));
            cmd.Draw(6 * CurtainCells, _curtains);
        }

        cmd.SetBuffer(0, _dropBuffer);
        cmd.SetBuffer(1, _hitBuffer);
        if (!Removed.Contains("stries"))
        {
            cmd.SetPipeline(_streaks!);
            frame.SetModuleConstants(Lens(frame));
            cmd.Draw(6, _drops + _drips);
        }

        var crowns = !Removed.Contains("couronnes");
        var spatter = !Removed.Contains("gouttelettes");
        var splash = new Vector4(0f, 0f, HalfPose, 0f);
        frame.SetModuleConstants(new Vector4(HitLife, 1f, _hits, _alleyLights), default, splash);
        // Le canal mouillé dit où est l'eau : les couronnes de la pluie s'y effacent, des ronds les remplacent.
        cmd.SetTexture(6, frame.Targets.Normal);
        if (crowns)
        {
            cmd.SetPipeline(_crowns!);
            cmd.Draw(6, _hits + _drips);
        }

        if (spatter)
        {
            cmd.SetPipeline(_spatter!);
            cmd.Draw(6, _nearHits * 2);
        }

        if (cpuHits > 0 && (crowns || spatter))
        {
            cmd.SetBuffer(1, _impacts);
            frame.SetModuleConstants(new Vector4(CpuImpactLife, 1f, 0f, _alleyLights), default, splash);
            if (crowns)
            {
                cmd.SetPipeline(_crowns!);
                cmd.Draw(6, cpuHits);
            }

            if (spatter)
            {
                cmd.SetPipeline(_spatter!);
                cmd.Draw(6, cpuHits * 2);
            }
        }

        // Pas de gouttes sur l'objectif : mise au point sur la rue, une vraie goutte posée sur le verre ne serait qu'une tache floue,
        // et des perles nettes contredisent les stries de la pose. Rien ne reste posé.
        cmd.SetBuffer(0, null);
        cmd.SetBuffer(1, null);
        cmd.SetBuffer(5, null);
        cmd.SetTexture(4, null);
        cmd.SetTexture(6, null);
        cmd.SetTexture(7, null);
    }

    public void Dispose()
    {
        _dropBuffer?.Dispose();
        _hitBuffer?.Dispose();
        _dripBuffer?.Dispose();
        _impacts?.Dispose();
        _alleyBuffer?.Dispose();
        _curtainBuffer?.Dispose();
        _airLight?.Dispose();
        _shelter?.Dispose();
        _streakTile?.Dispose();
        _drizzleTile?.Dispose();
        _flowTile?.Dispose();
        _sceneCopy?.Dispose();
        foreach (var texture in _blur)
        {
            texture?.Dispose();
        }

        _simulate?.Dispose();
        _simulateHits?.Dispose();
        _streaks?.Dispose();
        _crowns?.Dispose();
        _spatter?.Dispose();
        _curtain?.Dispose();
        _rings?.Dispose();
        _runoff?.Dispose();
        _down?.Dispose();
        _veil?.Dispose();
        _veilUp?.Dispose();
    }

    /// <summary>
    /// Objectif, comme <see cref="VilleLensBlur"/> : mise au point et diamètre du cercle de confusion à l'infini, en pixels de l'image.
    /// La pluie est dessinée après son flou : elle se floute elle-même. Caméra imposée : image nette.
    /// </summary>
    private static Vector4 Lens(VilleFrame frame)
    {
        var c = frame.Constants;
        if (!VilleCamera.IsOnPath(c.CameraPos, c.Time))
        {
            return new Vector4(10f, 0f, 0f, 0f);
        }

        var size = frame.Targets.Size;
        var pose = VilleCamera.At(c.Time);
        var focal = VilleCamera.SensorHeight / (2f * MathF.Tan(pose.FovYDegrees * MathF.PI / 360f));
        var opening = focal / VilleCamera.Aperture;
        var focus = MathF.Max(VilleCamera.FocusAt(c.Time), focal * 4f);
        var sensorWidth = VilleCamera.SensorHeight * size.Width / size.Height;
        return new Vector4(focus, opening * focal / (focus - focal) / sensorWidth * size.Width, 0f, 0f);
    }

    /// <summary>
    /// Copie réduite par étapes : demi-image, puis quatre niveaux à soi. Leur alpha sert à l'eau des trous : part d'eau dormante du sol dans les
    /// deux premiers, point le plus sombre des alentours dans les deux derniers.
    /// </summary>
    private void Reduce(VilleFrame frame)
    {
        var cmd = frame.Commands;
        var half = frame.Targets.HalfA;
        cmd.SetPipeline(_down!);
        cmd.SetTexture(4, frame.Targets.Albedo);
        cmd.SetTexture(5, frame.Targets.Normal);
        ReduceInto(frame, half, _sceneCopy!, 0f);
        ReduceInto(frame, _blur[0], half, 1f);
        ReduceInto(frame, _blur[1], _blur[0], 0f);
        ReduceInto(frame, _blur[2], _blur[1], 2f);
        ReduceInto(frame, _blur[3], _blur[2], 3f);

        cmd.SetTexture(0, null);
    }

    private static void ReduceInto(VilleFrame frame, ITexture destination, ITexture source, float alpha)
    {
        var cmd = frame.Commands;
        cmd.SetRenderTarget(destination);
        cmd.SetTexture(0, source);
        frame.SetModuleConstants(new Vector4(1f / source.Desc.Width, 1f / source.Desc.Height, alpha, 0f));
        cmd.Draw(3);
    }

    /// <summary>
    /// Chemin parcouru avec le vent depuis le début de la scène (méthode de Simpson) : multiplier le vent du moment par le temps ferait
    /// sauter toute la pluie à chaque rafale. Ne dépend que du temps.
    /// </summary>
    internal static Vector2 WindTravel(float time)
    {
        const float step = 0.25f;
        var count = (int)(time / step) & ~1;
        var sum = Vector2.Zero;

        // Avant la première demi-seconde, rien à sommer : le vent du moment suffit.
        for (var i = 0; count > 0 && i <= count; i++)
        {
            var weather = VilleWeather.At(i * step);
            var factor = i == 0 || i == count ? 1f : (i % 2 == 1 ? 4f : 2f);
            sum += new Vector2(weather.Z, weather.W) * factor;
        }

        var travelled = sum * (step / 3f);
        var rest = time - (count * step);
        var last = VilleWeather.At(time);
        return travelled + (new Vector2(last.Z, last.W) * rest);
    }

    /// <summary>Vitesse de la caméra dans le plan du sol, d'après son trajet : elle allonge et penche les stries les plus proches.</summary>
    private static Vector2 CameraVelocity(float time)
    {
        const float span = 0.1f;
        var a = VilleCamera.At(Math.Max(0f, time - span)).Position;
        var b = VilleCamera.At(time + span).Position;
        var delta = (b - a) / (2f * span);
        return new Vector2(delta.X, delta.Z);
    }

    /// <summary>Le premier temps de la pluie, rangé avant l'objectif. Tout lui vient de <see cref="VilleRain"/>, qui charge et libère.</summary>
    private sealed class GroundWater(VilleRain rain) : IVilleModule, IVilleOverlay
    {
        public string Name => rain.Name;

        public void Load(VilleLoad load)
        {
        }

        public void DrawOverlay(VilleFrame frame, ITexture target) => rain.DrawWater(frame, target);

        public void Dispose()
        {
        }
    }
}
