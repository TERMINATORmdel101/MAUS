using System.Numerics;
using System.Runtime.InteropServices;
using Maus.Bench.Gpu;

namespace Maus.Bench.Scenes.Ville;

/// <summary>
/// Reflets (passe 6) : le sol mouillé d'après l'image symétrique, et les vitres d'après l'image elle-même. Dans l'ordre :
/// l'image éclairée, à la taille de l'image du sol (<see cref="VilleTargets.MirrorSize"/>, pleine résolution hors mode léger) ; quatre
/// traînées de plus en plus longues, à la même taille, tirées de l'image du sol au niveau 0 (la réduction de la route éteint les tubes
/// fins) ; le reflet du sol, net dans une flaque calme, en longue traînée
/// verticale sur le bitume mouillé, faible et sans forme sur le bitume humide, déformé par les rides, avec le Fresnel exact de l'eau ;
/// puis les vitres et les murs ruisselants, par une marche dans l'image. Les deux reflets ajoutent leur mouvement à celui de la surface.
/// Enfin le reflet des petites sources vives, calculé source par source : vasques des lampadaires et feux des voitures.
/// Dans l'image du sol, elles tiennent dans moins d'un pixel et clignotent, et le ciel recouvre les feux.
/// Hors mode léger, l'image du sol déborde du cadre à gauche, à droite et en bas (<see cref="MirrorGuard"/>) : le bas de l'image et
/// les vitres du bord y lisent ce qui est juste hors champ, au lieu de s'arrêter net.
/// Règles : « Le sol mouillé » dans PLAN.md. Pas de lancer de rayons : pas de reflet de reflet.
/// </summary>
internal sealed class VilleReflections : IVilleModule, IVilleCompute, IVilleResolve, IVilleRayTracer
{
    /// <summary>
    /// Écart type de chaque traînée, en pixels d'une demi-image : un rapport de 3 d'un niveau au suivant (lu par <c>MirrorAt</c>). En pleine
    /// résolution, le double en pixels : même longueur à l'écran.
    /// </summary>
    internal static readonly float[] StreakSigmas = [2f, 6f, 18f, 54f];

    /// <summary>
    /// Part de la luminance vraie d'une vasque gardée dans son reflet : choix d'image, sur capture. Entière, la traînée blanche des
    /// lampadaires (environ 800) couvre celles des néons, qui font la rue.
    /// </summary>
    internal const float LampReflectionShare = 0.35f;

    /// <summary>
    /// Bord de garde de l'image dans le sol, en part du cadre : de chaque côté, puis en bas. Une traînée du bas de l'image lit sous le
    /// cadre, une vitre du bord lit à côté ; sans ce bord, l'une et l'autre s'arrêtaient net. Pas de bord en haut : le sol et les vitres
    /// n'y lisent rien (au-dessus de l'horizon, la caméra symétrique voit sous la rue). Hors mode léger.
    /// </summary>
    internal const float GuardSide = 0.05f;

    internal const float GuardBottom = 0.125f;

    /// <summary>
    /// Largeur la plus grande d'une traînée, rapportée à sa longueur, hors mode léger : un huitième (table de PLAN.md, « bitume mouillé »).
    /// Le sinus du regard sur le sol (0,2 à 0,35 au bas de l'image) faisait des enseignes proches de larges taches.
    /// </summary>
    internal const float AcrossLimit = 0.125f;

    // Réglage d'essai, comme MAUS_VILLE_SANS : MAUS_VILLE_REFLETS_SANS=garde,affinage retire le bord de garde de l'image dans le sol, ou
    // l'affinage des traînées en travers, pour voir et chronométrer ce que chacun apporte.
    private static readonly HashSet<string> Removed = new(
        (Environment.GetEnvironmentVariable("MAUS_VILLE_REFLETS_SANS") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    private readonly ITexture?[] _streaks = new ITexture?[StreakSigmas.Length];
    private ITexture? _lit;
    private float _streakScale = 1f;
    private Vector2 _across = new(1f, 0f);
    private IPipeline? _copy;
    private IPipeline? _streak;
    private IPipeline? _ground;
    private IPipeline? _glass;
    private IPipeline? _lamps;
    private IBuffer? _lampBuffer;
    private VilleCarLamp[] _lampData = [];
    private readonly VilleCarLamp[] _beamData = new VilleCarLamp[VilleTraffic.MaxBeams];
    private readonly bool _withLamps = !VilleDevelopment.IsRemoved("lumieres");
    private int _fixedCount;
    private int _lampCount;
    private VilleLoad? _load;
    private VilleRayReflections? _rays;

    public string Name => "reflets";

    public void SetRayScene(VilleRayScene scene) => _rays = new VilleRayReflections(_load!, scene);

    public void Load(VilleLoad load)
    {
        _load = load;
        var device = load.Device;
        var size = load.Targets.MirrorSize;
        var frame = load.Targets.MirrorFrame;
        _streakScale = (float)frame.Height / load.Targets.HalfSize.Height;
        _across = load.Light || Removed.Contains("affinage") ? new Vector2(1f, 0f) : new Vector2(AcrossLimit, 1f);
        _lit = device.CreateTexture(TextureDesc.Target(frame.Width, frame.Height, PixelFormat.Rgba16Float, "Ville : reflets, image éclairée"));
        for (var i = 0; i < _streaks.Length; i++)
        {
            _streaks[i] = device.CreateTexture(TextureDesc.Target(size.Width, size.Height, PixelFormat.Rgba16Float, $"Ville : traînée {i + 1}"));
        }

        _copy = device.CreatePipeline(load.Resolve("Ville : reflets, image éclairée", load.Shader("ville_reflections_streak.hlsl", "CopyPS", "ps_5_0"), BlendMode.Opaque));
        _streak = device.CreatePipeline(load.Resolve("Ville : reflets, traînée", load.Shader("ville_reflections_streak.hlsl", "StreakPS", "ps_5_0"), BlendMode.Opaque));
        _ground = device.CreatePipeline(load.ResolveWithVelocity("Ville : reflets du sol", load.Shader("ville_reflections.hlsl", "GroundPS", "ps_5_0")));
        _glass = device.CreatePipeline(load.ResolveWithVelocity("Ville : reflets des vitres", load.Shader("ville_reflections_glass.hlsl", "GlassPS", "ps_5_0")));
        _lamps = device.CreatePipeline(new GraphicsPipelineDesc(
            "Ville : reflets des feux", load.Shader("ville_reflections_lamps.hlsl", "LampVS", "vs_5_0"), load.Shader("ville_reflections_lamps.hlsl", "LampPS", "ps_5_0"),
            [], BlendMode.Additive, DepthMode.None, CullMode.None, [PixelFormat.Rgba16Float]));

        // Vasques au début du tampon, une fois pour toutes ; les feux des voitures après elles, à chaque image.
        var fixedSources = _withLamps ? LampSources(load.Layout, load.Light) : [];
        _fixedCount = fixedSources.Length;
        _lampData = new VilleCarLamp[_fixedCount + VilleTraffic.MaxLamps];
        fixedSources.CopyTo(_lampData, 0);
        _lampBuffer = device.CreateBuffer(
            new BufferDesc(_lampData.Length * (long)VilleCarLamp.Stride, BufferUsage.Structured, VilleCarLamp.Stride, "Ville : sources reflétées"),
            MemoryMarshal.AsBytes(_lampData.AsSpan()));
    }

    /// <summary>Bord de garde de l'image dans le sol, en pixels de cette image : de chaque côté, puis en bas (<see cref="VilleTargets"/>).</summary>
    internal static (int Side, int Bottom) MirrorGuard(RenderSize frame) => Removed.Contains("garde")
        ? (0, 0)
        : ((int)MathF.Round(frame.Width * GuardSide), (int)MathF.Round(frame.Height * GuardBottom));

    public void Compute(VilleFrame frame)
    {
        // Passe 1, avant l'image dans le sol : sa caméra prend le bord de garde que VilleTargets lui a réservé.
        frame.MirrorConstants = frame.Targets.GuardMirror(frame.MirrorConstants);

        // Les mêmes feux que VilleLighting, d'après le temps seul ; les faisceaux des phares ne se reflètent pas.
        var cars = _withLamps ? VilleTraffic.Fill(frame.Constants.Time, _lampData.AsSpan(_fixedCount), _beamData, out _) : 0;
        _lampCount = _fixedCount + cars;
        if (cars > 0)
        {
            frame.Commands.UpdateBuffer<VilleCarLamp>(_lampBuffer!, _lampData.AsSpan(_fixedCount, cars), _fixedCount * VilleCarLamp.Stride);
        }
    }

    /// <summary>
    /// Vasque de chaque lampadaire, tournée vers le bas : 0,62 × 0,28 m (<c>VilleProps</c>), à la place de sa lumière. Sa luminance part de
    /// la source qui éclaire la rue (<see cref="VilleLightList"/>), répartie sur sa surface (la vasque dessinée garde 34, un compromis
    /// pour le halo) ; le facteur 6 / π garde l'énergie d'une boîte rendue par une tache de Gauss. Puis <see cref="LampReflectionShare"/>.
    /// </summary>
    internal static VilleCarLamp[] LampSources(VilleLayout layout, bool light)
    {
        const float HalfWidth = 0.31f;
        const float HalfDepth = 0.14f;
        const float Area = 4f * HalfWidth * HalfDepth;
        const float Luminance = 6f / MathF.PI / Area * LampReflectionShare;
        var lamps = new List<VilleCarLamp>();
        foreach (var source in VilleLightList.Create(layout, light).Lights)
        {
            if (source.Kind.X == VilleLightKind.Lamp)
            {
                var color = new Vector3(source.Color.X, source.Color.Y, source.Color.Z) * Luminance;
                var position = new Vector3(source.PositionRadius.X, source.PositionRadius.Y, source.PositionRadius.Z);
                lamps.Add(new VilleCarLamp(new Vector4(position, HalfWidth), new Vector4(color, 2f), new Vector4(0f, -1f, 0f, HalfDepth)));
            }
        }

        return [.. lamps];
    }

    public void Resolve(VilleFrame frame)
    {
        var cmd = frame.Commands;
        var targets = frame.Targets;
        var post = frame.Post;
        var size = targets.MirrorSize;
        var mirrorSize = new Vector4(size.Width, size.Height, 1f / size.Width, 1f / size.Height);
        var scale = _streakScale;
        var window = targets.MirrorWindow;

        // L'image éclairée, avant tout reflet : la vitre ne montre pas le reflet du sol, et le mouvement sait la part du reflet.
        cmd.SetRenderTarget(_lit!);
        cmd.SetPipeline(_copy!);
        frame.SetModuleConstants(mirrorSize);
        cmd.SetTexture(0, post.HdrColor);
        cmd.Draw(3);

        // Traînées : chaque niveau ajoute ce qu'il faut au précédent pour atteindre son écart type.
        cmd.SetPipeline(_streak!);
        cmd.SetTexture(1, _lit);
        var previous = 0f;
        for (var i = 0; i < _streaks.Length; i++)
        {
            var sigma = StreakSigmas[i] * scale;
            cmd.SetTexture(0, i == 0 ? targets.Mirror : _streaks[i - 1]);
            cmd.SetRenderTarget(_streaks[i]);
            frame.SetModuleConstants(mirrorSize, new Vector4(MathF.Sqrt((sigma * sigma) - (previous * previous)), i == 0 ? 1f : 0f, _across.X, _across.Y), window);
            cmd.Draw(3);
            previous = sigma;
        }

        cmd.SetTexture(0, null);
        cmd.SetTexture(1, null);

        // Le sol, puis les vitres : dans l'image HDR et dans le mouvement, en ajout.
        cmd.SetRenderTargets([post.HdrColor, post.Velocity], null);
        cmd.SetPipeline(_ground!);
        frame.SetModuleConstants(mirrorSize, new Vector4(StreakSigmas[0], StreakSigmas[1], StreakSigmas[2], StreakSigmas[3]) * scale, window);
        cmd.SetTexture(0, targets.Albedo);
        cmd.SetTexture(1, targets.Normal);
        cmd.SetTexture(2, targets.Mirror);
        cmd.SetTexture(3, targets.MirrorDepth);
        for (var i = 0; i < _streaks.Length; i++)
        {
            cmd.SetTexture(4 + i, _streaks[i]);
        }

        cmd.SetTexture(8, post.Depth);
        frame.Context.DrawFullscreenInBands(2);

        cmd.SetPipeline(_glass!);
        cmd.SetTexture(2, _lit);
        cmd.SetTexture(3, targets.Mirror);
        cmd.SetTexture(4, targets.MirrorDepth);
        for (var slot = 5; slot < 8; slot++)
        {
            cmd.SetTexture(slot, null);
        }

        frame.Context.DrawFullscreenInBands(2);

        // Vasques et feux : une tache par source, dans l'image HDR seule (le mouvement reste celui du sol).
        if (_lampCount > 0)
        {
            cmd.SetRenderTarget(post.HdrColor);
            cmd.SetPipeline(_lamps!);
            frame.SetModuleConstants();
            for (var slot = 2; slot < 8; slot++)
            {
                cmd.SetTexture(slot, null);
            }

            cmd.SetBuffer(2, _lampBuffer);
            cmd.Draw(6, _lampCount);
            cmd.SetBuffer(2, null);
        }

        _rays?.Resolve(frame);
    }

    public void Dispose()
    {
        foreach (var texture in _streaks)
        {
            texture?.Dispose();
        }

        _lit?.Dispose();
        _copy?.Dispose();
        _streak?.Dispose();
        _ground?.Dispose();
        _glass?.Dispose();
        _lamps?.Dispose();
        _lampBuffer?.Dispose();
        _rays?.Dispose();
    }
}
